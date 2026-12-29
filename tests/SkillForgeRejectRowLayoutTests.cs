using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// fix-s2e-redrow 布局锁：左栏拒收红字行多行不叠字 + 列表顶 y 随红行下移。
    /// <para>R6-2 A① 视觉缺陷：R-s2 s2e 红行固定 20f 与列表同 y，DescribeSummary 多行溢出叠字。
    /// 本锁钉死纯函数布局数学（红行预留高度/列表下移/列表底固定/永不叠字）+ 面板单源消费纯函数（禁回固定 20f 叠字写法）。</para>
    /// </summary>
    public sealed class SkillForgeRejectRowLayoutTests
    {
        [Fact]
        public void RedRowHeight_MultiLine_ReservesFullHeight()
        {
            // 多行摘要偏好高 70（约 5 行）⇒ 红行高 = 70 + 2×6 = 82，远大于旧固定 20f（不再溢出）。
            float h = SkillForgeRejectRowLayout.RedRowHeight(70f);
            Assert.Equal(82f, h, 3);
            Assert.True(h > SkillForgeRejectRowLayout.MinRowHeight);
        }

        [Fact]
        public void RedRowHeight_SingleLine_ClampsToMin()
        {
            // 单行偏好高 12 ⇒ 12+12=24 > 20 ⇒ 24；极小偏好高夹到最小高 20。
            Assert.Equal(24f, SkillForgeRejectRowLayout.RedRowHeight(12f), 3);
            Assert.Equal(20f, SkillForgeRejectRowLayout.RedRowHeight(0f), 3);
        }

        [Fact]
        public void ListShift_HasReject_ShiftsByRowHeightPlusGap()
        {
            float shift = SkillForgeRejectRowLayout.ListShift(true, 82f);
            Assert.Equal(86f, shift, 3);   // 82 + 4 gap
            Assert.Equal(0f, SkillForgeRejectRowLayout.ListShift(false, 82f), 3);  // 无拒收不占位
        }

        [Fact]
        public void ListTop_HasReject_MovesDown_NoReject_StaysBase()
        {
            float baseTop = 200f;
            Assert.Equal(286f, SkillForgeRejectRowLayout.ListTop(baseTop, 86f), 3);
            Assert.Equal(baseTop, SkillForgeRejectRowLayout.ListTop(baseTop, 0f), 3);
        }

        [Fact]
        public void ListHeight_HasReject_Shrinks_BottomFixed()
        {
            float baseTop = 200f, baseH = 400f;
            float shift = 86f;
            float top = SkillForgeRejectRowLayout.ListTop(baseTop, shift);
            float h = SkillForgeRejectRowLayout.ListHeight(baseH, shift);
            Assert.Equal(314f, h, 3);                       // 400 − 86
            Assert.True(h < baseH);                          // 高缩
            Assert.Equal(baseTop + baseH, top + h, 3);       // 列表底固定（顶下移=高缩）
        }

        [Fact]
        public void ListHeight_ClampsToMin_WhenRowTooTall()
        {
            // 红行占位超基准高 ⇒ 列表夹最小高 60（仍可用，不消失）。
            Assert.Equal(60f, SkillForgeRejectRowLayout.ListHeight(100f, 200f), 3);
        }

        [Theory]
        [InlineData(20f)]
        [InlineData(40f)]
        [InlineData(82f)]
        [InlineData(120f)]
        public void NoOverlap_HasReject_ListTopBelowRedRowBottom(float redH)
        {
            float baseTop = 200f;
            // 有拒收：列表顶 = 基准顶 + redH + gap ≥ 红行底（基准顶 + redH）+ gap ⇒ 永不叠字。
            Assert.True(SkillForgeRejectRowLayout.NoOverlap(true, baseTop, redH));
            float listTop = SkillForgeRejectRowLayout.ListTop(baseTop, SkillForgeRejectRowLayout.ListShift(true, redH));
            float redBottom = SkillForgeRejectRowLayout.RedRowBottom(baseTop, redH);
            Assert.True(listTop >= redBottom + SkillForgeRejectRowLayout.RowGap);
            Assert.True(SkillForgeRejectRowLayout.NoOverlap(false, baseTop, redH));  // 无拒收红行隐藏不叠字
        }

        [Fact]
        public void SourceLock_PanelConsumesLayoutPureFunctions_NoFixed20fOverlap()
        {
            // 面板 RefreshLibraryRejectRow 必须单源消费纯函数（动态红行高 + 列表下移），
            // 禁回 R-s2 旧写法（红行固定 20f 与列表同 y=listTop 叠字）。
            string src = ReadSource("src", "SkillForgePanel.cs");
            string body = SourceLockKit.ExtractMethodBodyCode(src, "private static void RefreshLibraryRejectRow(");
            Assert.Contains("SkillForgeRejectRowLayout.RedRowHeight(", body);
            Assert.Contains("SkillForgeRejectRowLayout.ListShift(", body);
            Assert.Contains("SkillForgeRejectRowLayout.ListTop(", body);
            Assert.Contains("SkillForgeRejectRowLayout.ListHeight(", body);
            Assert.Contains("GetPreferredValues(", body);                 // 多行真实高来源（TMP 公开 API）
            Assert.Contains("sizeDelta", body);                            // 红行/列表动态尺寸
            // 旧叠字写法不得复活：基准布局字段存在（红行占位由此推算列表下移）。
            Assert.Contains("s_listBaseTop", src);
            Assert.Contains("s_listBaseH", src);
        }

        private static string ReadSource(params string[] relativeParts)
        {
            return File.ReadAllText(Path.Combine(RepoRoot(), Path.Combine(relativeParts)), Encoding.UTF8);
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
