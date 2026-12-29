using System;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// M8-28 C03 xUnit 契约：forge 卡片流（横向 ScrollRect）挂上滚轮兜底 <see cref="DdWheelScrollFeeder"/>。
    ///
    /// **可测边界（如实声明）**：`tests/DouluoDalu.Tests.csproj` 只引用 `src/Core/DouluoDalu.Core.csproj`，
    /// 插件层依赖 UnityEngine/BepInEx，测试进程内无法加载 → 无法 new ScrollRect、无法真的滚一格。所以分两层锁：
    ///   · **纯核心规则**（`DdWheelScrollRules`，src/Core）→ 直接调用真类做行为断言（横向单轴也消费、宽度差换算方向）；
    ///   · **插件层接线**（`SkillForgePanel.BuildHorizontalScroll` / `DdWheelScrollFeeder`）→ 走仓库既有「源码锁」范式
    ///     （同 SkillForgePanelViewportEmptyStateTests.ReadSource）：读原文断言挂载点存在、挂在 ScrollRect 自身 GameObject、
    ///     横向分支仍用宽度差（23#Bug3 不回归）、两个纵向工厂的挂载点零回归。
    /// **纯渲染不可测部分（明说未覆盖）**：端内滚一格卡片流是否真的位移、是否与参数面板纵向滚轮互抢、
    /// 手感（像素/格）——这些只能在端内看，留回归清单。
    /// </summary>
    public sealed class SkillCardFlowWheelScrollTests
    {
        // ---------------- ① 纯核心：横向单轴也属「可消费」，且宽度差换算方向正确 ----------------

        [Theory]
        [InlineData(1f)]
        [InlineData(-1f)]
        public void ShouldConsumeWheel_HorizontalOnly_IsConsumable(float wheelDelta)
        {
            // 卡片流是 horizontal=true / vertical=false 的单轴 ScrollRect；旧规则若只认 vertical，
            // 挂了 feeder 也不会滚（本断言即 C03「横轴也是合法消费方」）。
            Assert.True(DdWheelScrollRules.ShouldConsumeWheel(true, false, true, wheelDelta));
        }

        [Fact]
        public void WheelToNormalizedDelta_HorizontalWidthDifference_GivesSignedDelta()
        {
            // 横向可滚距离 = content.rect.width - viewport.rect.width（23#Bug3 口径，见 DdWheelScrollFeeder）。
            // 3 张卡 128 + 间距 18 → 内容宽约 420，view 宽 320 → 可滚 100px；sensitivity 24×6=144 → 一格 ≈ 1.44（clamp 到 1）。
            const float scrollableWidth = 100f;
            const float sensitivityPerNotch = 144f;

            float up = DdWheelScrollRules.WheelToNormalizedDelta(1f, sensitivityPerNotch, scrollableWidth);
            float down = DdWheelScrollRules.WheelToNormalizedDelta(-1f, sensitivityPerNotch, scrollableWidth);

            Assert.Equal(1.44f, up, 3);
            Assert.Equal(-1.44f, down, 3);
            Assert.True(up > 0f, "向上滚必须增加 horizontalNormalizedPosition（0=最左/尾部口径）");
            // 装得下（可滚宽度 ≤ 0）时不得产生增量，否则卡片不足一屏也会被"滚出边界"
            Assert.Equal(0f, DdWheelScrollRules.WheelToNormalizedDelta(1f, sensitivityPerNotch, 0f));
            Assert.Equal(0f, DdWheelScrollRules.WheelToNormalizedDelta(1f, sensitivityPerNotch, -3f));
        }

        [Fact]
        public void ClampNormalized_HorizontalStaysInRange()
        {
            // 单格口径：每次只加「一格」的增量并 clamp 到 [0,1]，不做动量累加。
            Assert.Equal(1f, DdWheelScrollRules.ClampNormalized(0.9f, 1.44f));
            Assert.Equal(0f, DdWheelScrollRules.ClampNormalized(0.1f, -1.44f));
            Assert.Equal(0.5f, DdWheelScrollRules.ClampNormalized(0.5f, 0f));
        }

        // ---------------- ② 接线：卡片流横向 ScrollRect 挂 feeder ----------------

        [Fact]
        public void BuildHorizontalScroll_AttachesWheelFeeder_OnScrollRectGameObject()
        {
            string body = ExtractMethodBody(PanelSource(),
                "private static ScrollRect BuildHorizontalScroll(Transform parent, string name, Vector2 pos, Vector2 size, out RectTransform contentOut)");

            // 挂在 ScrollRect 自身 GameObject（box），不是 content/viewport 子节点 —— feeder 用 RequireComponent(ScrollRect)
            Assert.Contains("box.gameObject.AddComponent<DdWheelScrollFeeder>();", body, StringComparison.Ordinal);
            Assert.DoesNotContain("content.gameObject.AddComponent<DdWheelScrollFeeder>", body, StringComparison.Ordinal);

            // 零回归：卡片流仍是「横向单轴」（27 轮封板布局：横向卡片 + 底部横向滚动条）
            Assert.Contains("scroll.horizontal = true;", body, StringComparison.Ordinal);
            Assert.Contains("scroll.vertical = false;", body, StringComparison.Ordinal);
        }

        [Fact]
        public void BuildHorizontalScroll_FeederAddedAfterScrollRectConfigured()
        {
            // feeder 在 Awake 里 GetComponent<ScrollRect>()、之后每帧惰性解析 viewport/content；
            // 挂载点必须在本方法内、且晚于 scroll 组件与 viewport/content 的赋值，否则会拿到半配置状态。
            string body = ExtractMethodBody(PanelSource(),
                "private static ScrollRect BuildHorizontalScroll(Transform parent, string name, Vector2 pos, Vector2 size, out RectTransform contentOut)");

            int scrollComp = body.IndexOf("AddComponent<ScrollRect>()", StringComparison.Ordinal);
            int viewportWired = body.IndexOf("scroll.viewport = viewport;", StringComparison.Ordinal);
            int contentWired = body.IndexOf("scroll.content = content;", StringComparison.Ordinal);
            int feeder = body.IndexOf("AddComponent<DdWheelScrollFeeder>()", StringComparison.Ordinal);

            Assert.True(scrollComp >= 0 && viewportWired > scrollComp && contentWired > scrollComp, "ScrollRect / viewport / content 接线顺序异常");
            Assert.True(feeder > contentWired, "feeder 必须在 viewport/content 接线之后挂载");
        }

        [Fact]
        public void WheelFeeder_MountPoints_AreExactlyThree_VerticalTwoPlusHorizontalOne()
        {
            // 覆盖点清单（本单终态）：NewVerticalScrollView + NativeScrollBox（两个纵向工厂，M8-20b 既有）
            // + SkillForgePanel.BuildHorizontalScroll（本单新增横向）。多一处少一处都应被本锁抓到。
            int total = CountOccurrences(AllPluginSources(), "AddComponent<DdWheelScrollFeeder>()");
            Assert.Equal(3, total);

            string kit = ReadSource("DdUiKit.cs");
            Assert.Equal(2, CountOccurrences(kit, "AddComponent<DdWheelScrollFeeder>()"));
            Assert.Contains("scroll.vertical = true;", kit, StringComparison.Ordinal);

            string panel = PanelSource();
            Assert.Equal(1, CountOccurrences(panel, "AddComponent<DdWheelScrollFeeder>()"));
        }

        // ---------------- ③ feeder 内部：横向走宽度差（23#Bug3 不回归）+ 指针门 + 单格口径 ----------------

        [Fact]
        public void Feeder_HorizontalBranch_UsesWidthDifference_NotHeight()
        {
            string feeder = ReadSource("DdWheelScrollFeeder.cs");
            Assert.Contains("_scrollRect.content.rect.width - _viewport.rect.width", feeder, StringComparison.Ordinal);
            Assert.Contains("_scrollRect.horizontalNormalizedPosition = DdWheelScrollRules.ClampNormalized(", feeder, StringComparison.Ordinal);
        }

        [Fact]
        public void Feeder_PollsWheelOncePerUpdate_AndGatesByPointerInside()
        {
            // 单格口径：每帧只读一次滚轮增量（不缓存、不清零、不做连发/动量），且先过 ShouldConsumeWheel（指针在框内 + 轴启用）。
            string feeder = ReadSource("DdWheelScrollFeeder.cs");
            Assert.Equal(1, CountOccurrences(feeder, "NormalizeWheelDelta("));
            Assert.Contains("DdWheelScrollRules.ShouldConsumeWheel(pointerInside, _scrollRect.vertical, _scrollRect.horizontal, wheelDelta)", feeder, StringComparison.Ordinal);
            Assert.Contains("RectTransformUtility.RectangleContainsScreenPoint(_viewport, Input.mousePosition, _camera)", feeder, StringComparison.Ordinal);
            // 每次只加一格增量后立即 clamp，无累加字段
            Assert.Equal(2, CountOccurrences(feeder, "DdWheelScrollRules.ClampNormalized("));
        }

        // ---------------- 源码锁辅助 ----------------

        private static string PanelSource()
        {
            return ReadSource("SkillForgePanel.cs");
        }

        private static string ReadSource(string fileName)
        {
            string path = Path.Combine(RepoRoot(), "src", fileName);
            Assert.True(File.Exists(path), "找不到源文件：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        /// <summary>插件层 src/*.cs（不含子目录 Core）拼接，用于「全仓只有 N 处挂载」类断言。</summary>
        private static string AllPluginSources()
        {
            var sb = new StringBuilder();
            string dir = Path.Combine(RepoRoot(), "src");
            foreach (string file in Directory.GetFiles(dir, "*.cs"))
            {
                sb.Append(new UTF8Encoding(false).GetString(File.ReadAllBytes(file)));
                sb.Append('\n');
            }
            return sb.ToString();
        }

        private static string ExtractMethodBody(string src, string signature)
        {
            // 单源实现见 tests/SourceLockKit.cs（花括号配对跳过字符串/注释/char 字面量）
            return SourceLockKit.ExtractMethodBody(src, signature);
        }

        private static int CountOccurrences(string haystack, string needle)
        {
            int count = 0;
            int from = 0;
            while (true)
            {
                int at = haystack.IndexOf(needle, from, StringComparison.Ordinal);
                if (at < 0) return count;
                count++;
                from = at + needle.Length;
            }
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
