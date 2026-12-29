using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// HUD 对齐修复源码锁（纯源码锁，不引 Unity/BepInEx）：
    /// 1) Center() 必须同时居中 anchor 与 pivot —— 只居中 anchor 会把 NewBottomLeftImage 建出的
    ///    pivot=(0,0) 矩形左下角钉在父中心（魂力条灰槽右移 38px/上移 8px 的先天缺陷）；
    /// 2) 吸收进度条 fill 的锚点已在父左边缘，anchoredPosition 必须为零向量、且方法体不得再出现
    ///    -210f（半宽双算，填充整体左移 210px）；
    /// 3) 吸收条几何常量单源：BuildAbsorbBar/RefreshAbsorbBar 只引用 AbsorbBarW/AbsorbBarH，
    ///    不得残留裸 420f；
    /// 4) 魂力数值文本条内居中：alignment/anchor/pivot 三处必须同步为 (0.5,0.5)，
    ///    anchoredPosition 固定为 (0,2)（+2px 垂直微调）；右对齐时代的五条语句为反向锁。
    /// 断言前统一先剔除注释（仓库既有教训：注释里写着同样的字样会误命中）；方法体提取失败时
    /// ExtractMethodBody 内部 Assert 显式失败，绝不静默通过（规避花括号截断债造成的假绿）。
    /// </summary>
    public sealed class HudBarAlignLockTests
    {
        private const string HudFile = "DouluoHud.cs";

        // ---------- 1. Center()：anchor 与 pivot 同步居中 ----------

        [Fact]
        public void Center_SetsAnchorAndPivotBothToHalf()
        {
            string hud = StripComments(ReadSource("src", HudFile));
            string body = ExtractMethodBody(hud, "private static void Center(RectTransform rt)");
            Assert.NotEmpty(body);

            Assert.Contains("rt.anchorMin = new Vector2(0.5f, 0.5f);", body);
            Assert.Contains("rt.anchorMax = new Vector2(0.5f, 0.5f);", body);
            // 缺陷本体：漏设 pivot。此处缺失即原生缺陷回归
            Assert.Contains("rt.pivot = new Vector2(0.5f, 0.5f);", body);
            Assert.Contains("rt.anchoredPosition = Vector2.zero;", body);
        }

        [Fact]
        public void Center_CallSitesAreCoveredByPivotFix()
        {
            // Center() 的唯一调用点（魂力条灰槽）拿到的 rect 由 NewBottomLeftImage 建出 pivot=(0,0)，
            // 补 pivot 正好把灰槽摆正；若将来新增调用点，本条锁不拦（新调用点需自行论证 pivot 语义）
            string hud = StripComments(ReadSource("src", HudFile));
            Assert.Equal(1, CountOf(hud, "Center(bg.rectTransform);"));
            Assert.Contains("var bg = DdUiKit.NewBottomLeftImage(holder, \"bg\"", hud);
        }

        // ---------- 2. 吸收条填充：锚点父左边缘 + 零偏移，无 -210f ----------

        [Fact]
        public void BuildAbsorbBar_FillAnchoredAtLeftEdgeWithZeroOffset()
        {
            string hud = StripComments(ReadSource("src", HudFile));
            string body = ExtractMethodBody(hud, "private void BuildAbsorbBar()");
            Assert.NotEmpty(body);

            // 锚点在父左边缘（水平居中高度）
            Assert.Contains("frt.anchorMin = new Vector2(0f, 0.5f);", body);
            Assert.Contains("frt.anchorMax = new Vector2(0f, 0.5f);", body);
            Assert.Contains("frt.pivot = new Vector2(0f, 0.5f);", body);
            // 缺陷本体：-210f 双算半宽。反向锁：方法体不得再出现该值
            Assert.Contains("frt.anchoredPosition = Vector2.zero;", body);
            Assert.DoesNotContain("-210f", body);

            // 顺序锁：锚点先摆好，offset 才有意义（防将来把 anchoredPosition 提到 anchor 赋值之前靠
            // anchor 变化意外吃掉偏移——UI 布局里 anchor 与 offset 同属一次布局量，先后必须固定）
            int anchorAt = body.IndexOf("frt.anchorMin = new Vector2(0f, 0.5f);", StringComparison.Ordinal);
            int offsetAt = body.IndexOf("frt.anchoredPosition = Vector2.zero;", StringComparison.Ordinal);
            Assert.True(anchorAt >= 0 && offsetAt > anchorAt, "fill 必须先设锚点再设零偏移");
        }

        // ---------- 3. 吸收条几何常量单源 ----------

        [Fact]
        public void AbsorbBarGeometry_HasSingleSourceConstants()
        {
            string hud = StripComments(ReadSource("src", HudFile));
            Assert.Contains("private const float AbsorbBarW = 420f;", hud);
            Assert.Contains("private const float AbsorbBarH = 8f;", hud);
        }

        [Fact]
        public void AbsorbBarMethods_UseConstantsInsteadOfBare420()
        {
            string hud = StripComments(ReadSource("src", HudFile));

            string build = ExtractMethodBody(hud, "private void BuildAbsorbBar()");
            string refresh = ExtractMethodBody(hud, "private void RefreshAbsorbBar()");
            Assert.NotEmpty(build);
            Assert.NotEmpty(refresh);

            // 常量必须真被消费（防「抽了没人用」）
            Assert.Contains("new Vector2(AbsorbBarW, 10f)", build);       // 根宽（根高 10f 独立，不复用 AbsorbBarH）
            Assert.Contains("new Vector2(AbsorbBarW, AbsorbBarH)", build); // 轨道
            Assert.Contains("new Vector2(0f, AbsorbBarH)", build);         // 填充初始宽 0 高 H
            Assert.Contains("new Vector2(AbsorbBarW * frac, AbsorbBarH)", refresh);

            // 反向锁：两方法体内不得残留裸 420f（其它无关用途的 8f 不在此断言范围）
            Assert.DoesNotContain("420f", build);
            Assert.DoesNotContain("420f", refresh);
        }

        // ---------- 4. 魂力数值文本：条内居中 + 垂直 +2px ----------

        [Fact]
        public void SpiritValueText_IsCenteredInsideBar()
        {
            string hud = StripComments(ReadSource("src", HudFile));
            string body = ExtractMethodBody(hud, "private void EnsureSpiritBar()");
            Assert.NotEmpty(body);

            // 文本本体水平居中
            Assert.Contains("spiritValueText.alignment = TextAnchor.MiddleCenter;", body);
            // 居中须 anchor 与 pivot 同步：只改 alignment 会得到「居中偏左 4px」（pivot 在右缘）
            Assert.Contains("vrt.anchorMin = new Vector2(0.5f, 0.5f);", body);
            Assert.Contains("vrt.anchorMax = new Vector2(0.5f, 0.5f);", body);
            Assert.Contains("vrt.pivot = new Vector2(0.5f, 0.5f);", body);
            // B 方案垂直微调：+2px 抵消雅黑行盒导致的偏下观感
            Assert.Contains("vrt.anchoredPosition = new Vector2(0f, 2f);", body);

            // 反向锁：右对齐时代的缺陷语句不得复现（vrt 全文件仅此一处块引用，作用域不会误伤）
            Assert.DoesNotContain("spiritValueText.alignment = TextAnchor.MiddleRight;", body);
            Assert.DoesNotContain("vrt.anchorMin = new Vector2(1f, 0.5f);", body);
            Assert.DoesNotContain("vrt.anchorMax = new Vector2(1f, 0.5f);", body);
            Assert.DoesNotContain("vrt.pivot = new Vector2(1f, 0.5f);", body);
            Assert.DoesNotContain("vrt.anchoredPosition = new Vector2(-4f, 0f);", body);

            // 顺序锁：anchor 变化会重解释同一份 anchoredPosition，必须先 anchor 后 offset
            int anchorAt = body.IndexOf("vrt.anchorMin = new Vector2(0.5f, 0.5f);", StringComparison.Ordinal);
            int pivotAt = body.IndexOf("vrt.pivot = new Vector2(0.5f, 0.5f);", StringComparison.Ordinal);
            int offsetAt = body.IndexOf("vrt.anchoredPosition = new Vector2(0f, 2f);", StringComparison.Ordinal);
            Assert.True(anchorAt >= 0 && pivotAt > anchorAt && offsetAt > pivotAt,
                "魂力数值须按 anchor → pivot → anchoredPosition 顺序布局");
        }

        // ---------- 5. 吸收条/魂力条几何不变式（HUD②③）----------

        [Fact]
        public void AbsorbBarRootHeightIsExactlyTwoAboveTrackHeight()
        {
            string hud = StripComments(ReadSource("src", HudFile));
            float trackH = ParseFloatAfter(hud, "private const float AbsorbBarH = ");
            string build = ExtractMethodBody(hud, "private void BuildAbsorbBar()");
            Assert.NotEmpty(build);
            float rootH = ParseFloatAfter(build, "absorbBarRoot.sizeDelta = new Vector2(AbsorbBarW, ");

            // 根高是独立字面量（轨道/填充走 AbsorbBarH），两者差 2px 构成“轨道上下各留 1px”的观感契约。
            // 这条锁不看字面形态、只看**数值关系**：改任一侧不同步另一侧⇒红（字面存在性锁挡不住半改）。
            Assert.Equal(2f, rootH - trackH, 3);
            Assert.True(rootH > trackH, "根高必须高于轨道高（否则轨道顶满根节点、圆角被切）");
        }

        [Fact]
        public void SpiritBarBgUsesHeightConstantsAndFillSitsAtZeroOffset()
        {
            string hud = StripComments(ReadSource("src", HudFile));
            string body = ExtractMethodBody(hud, "private void EnsureSpiritBar()");
            Assert.NotEmpty(body);

            // 容器与底色都是单源常量（禁 76f/16f 散落；改尺寸只改一处）
            Assert.Contains("holder.sizeDelta = new Vector2(SpiritBarW, SpiritBarH);", body);
            Assert.Contains("DdUiKit.NewBottomLeftImage(holder, \"bg\", Vector2.zero, new Vector2(SpiritBarW, SpiritBarH), bgColor)", body);
            Assert.DoesNotContain("76f", body);
            Assert.DoesNotContain("16f", body);

            // 填充：锚在父左中、偏移必须为零——与吸收条同一类“半宽双算”缺陷的反向锁
            Assert.Contains("frt.anchoredPosition = new Vector2(0f, 0f);", body);
            Assert.DoesNotContain("frt.anchoredPosition = new Vector2(-", body);
            Assert.DoesNotContain("-38f", body);   // 旧缺陷值（76/2 半宽双算）不得复活
        }

        // ---------- helpers ----------

        /// <summary>从锚点之后读一个浮点字面量（支持 “10f”/“0.90f”/“-2.5f”），用作数值关系锁。</summary>
        private static float ParseFloatAfter(string text, string anchor)
        {
            int at = text.IndexOf(anchor, StringComparison.Ordinal);
            Assert.True(at >= 0, "找不到锚点：" + anchor);
            int start = at + anchor.Length;
            int end = start;
            while (end < text.Length && (char.IsDigit(text[end]) || text[end] == '.' || text[end] == '-')) end++;
            Assert.True(end > start, "锚点后不是数字字面量：" + anchor);
            return float.Parse(text.Substring(start, end - start), System.Globalization.CultureInfo.InvariantCulture);
        }

        private static int CountOf(string text, string needle)
        {
            int count = 0;
            int at = 0;
            while (true)
            {
                int hit = text.IndexOf(needle, at, StringComparison.Ordinal);
                if (hit < 0) return count;
                count++;
                at = hit + needle.Length;
            }
        }

        /// <summary>剔注释单源委托（tests/SourceLockKit.cs）：注释不进断言靶面，字符串/char 字面量原文保留。</summary>
        private static string StripComments(string text)
        {
            return SourceLockKit.StripComments(text);
        }

        /// <summary>按花括号配平切方法体；签名不存在或花括号不闭合时显式失败（不静默返回空串）。</summary>
        private static string ExtractMethodBody(string text, string signature)
        {
            // 单源实现见 tests/SourceLockKit.cs（花括号配对跳过字符串/注释/char 字面量）
            return SourceLockKit.ExtractMethodBody(text, signature);
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
