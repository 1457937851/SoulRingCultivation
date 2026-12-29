using System;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// fix 批 1 · D-13 锁：左栏拒收红行「测量/渲染态一致 + 字色持久」。
    /// <para>三个根因各一锁：① 测量必须显式宽重载且**先设宽再测**（无宽重载 = 单行高 ⇒ redH 少算约 4 行）；
    /// ② 对齐必须 UpperCenter（MiddleCenter 会让溢出上下分裂，首行压 chips）；③ 字色必须走 PinTabLabelColor
    /// （DdTabButton 每次态切换会把 LabelText 重置成 TabGlass 态色 ⇒ 一次性 color 赋值会被刷成米白）。</para>
    /// </summary>
    public sealed class FixBatch1D13LockTests
    {
        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static string Src(params string[] parts)
        {
            return File.ReadAllText(Path.Combine(RepoRoot(), Path.Combine(parts))).Replace("\r\n", "\n");
        }

        private static string Panel()
        {
            return SourceLockKit.StripComments(Src("src", "SkillForgePanel.cs"));
        }

        [Fact]
        public void D13_Measure_UsesExplicitWidth_AndMeasuresAfterWidthIsSet()
        {
            string body = SourceLockKit.ExtractMethodBody(Panel(), "private static void RefreshLibraryRejectRow()");

            // ① 显式宽重载（带宽度参数）必须在；无宽重载（`.text)` 直接闭合）必须绝迹。
            Assert.Contains("GetPreferredValues(s_libraryRejectLabel.text, LeftW, 0f)", body);
            Assert.DoesNotContain("GetPreferredValues(s_libraryRejectLabel.text)", body);

            // ② 先设宽再测（测宽 = 显示宽）：设宽那行必须出现在测量之前。
            int setWidth = body.IndexOf("labelRt.sizeDelta = new Vector2(LeftW", StringComparison.Ordinal);
            int measure = body.IndexOf("GetPreferredValues(", StringComparison.Ordinal);
            Assert.True(setWidth >= 0, "缺少「先设 label 宽」这一步");
            Assert.True(measure > setWidth, "测量必须排在建宽之后（否则测的是旧宽/零宽）");

            // ③ 沿用纯函数重算（禁在面板里另写 redH 公式）。
            Assert.Contains("SkillForgeRejectRowLayout.RedRowHeight(pref)", body);
            Assert.Contains("SkillForgeRejectRowLayout.ListShift(has, redH)", body);
        }

        [Fact]
        public void D13_Overflow_DirectionIsDownwardOnly()
        {
            string body = SourceLockKit.ExtractMethodBody(Panel(), "private static void RefreshLibraryRejectRow()");
            Assert.Contains("s_libraryRejectLabel.alignment = TextAlignmentOptions.Top;", body);
            Assert.DoesNotContain("TextAnchor.MiddleCenter;", body);
        }

        [Fact]
        public void D13_LabelColor_IsPinned_NotOverwrittenByStateTransitions()
        {
            string panel = Panel();
            string body = SourceLockKit.ExtractMethodBody(panel, "private static void RefreshLibraryRejectRow()");
            // 走钉色入口（对所有态切换生效），裸 color 赋值绝迹。
            Assert.Contains("DdUiKit.PinTabLabelColor(s_libraryRejectBtn, DdUiKit.NativePalette.WarnRed);", body);
            Assert.DoesNotContain("s_libraryRejectLabel.color =", body);

            string kit = SourceLockKit.StripComments(Src("src", "DdUiKit.cs"));
            Assert.Contains("public bool PinLabelColor;", kit);
            Assert.Contains("public Color PinnedLabelColor;", kit);
            Assert.Contains("public static void PinTabLabelColor(Button button, Color color)", kit);
            // 态切换处必须给钉色优先（三元），否则回退成「态色覆盖」。
            string cls = SourceLockKit.ExtractMethodBody(kit, "private sealed class DdTabButton : Button");
            Assert.Contains("PinLabelColor ? PinnedLabelColor", cls);
            Assert.Contains("base.DoStateTransition(state, instant);", cls);
        }

        [Fact]
        public void D13_LayoutMath_KeepsRowPadSix_AndNeverOverlaps()
        {
            // 拍板值：RowPad = 6（端内贴边再议 8）；5 行摘要（≈70px）必须算成 82px 且与列表顶不叠。
            Assert.Equal(6f, SkillForgeRejectRowLayout.RowPad, 3);
            float redH = SkillForgeRejectRowLayout.RedRowHeight(70f);
            Assert.Equal(82f, redH, 3);
            Assert.True(SkillForgeRejectRowLayout.NoOverlap(true, 0f, redH));
            Assert.True(SkillForgeRejectRowLayout.ListHeight(400f, SkillForgeRejectRowLayout.ListShift(true, redH)) >= SkillForgeRejectRowLayout.MinListHeight);
        }
    }
}
