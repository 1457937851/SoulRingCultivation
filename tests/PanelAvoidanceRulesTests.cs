using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // M6 工单 09：AnimBrowser / SoundBrowser 面板避让原版背包窗口的纯几何规则离线锁定。
    // 覆盖：背包在下/在右/放不下钳回取重叠最小/缩放 0.4 与 1.3 决策差异/背包不重叠归位/非法输入回退。
    // 坐标约定：左上原点、x 向右、y 向下（与面板左上锚点摆位口径一致）。
    public sealed class PanelAvoidanceRulesTests
    {
        private static PanelAvoidanceRules.Rect R(float left, float top, float w, float h)
        {
            return new PanelAvoidanceRules.Rect(left, top, w, h);
        }

        private static PanelAvoidanceRules.Point P(float x, float y)
        {
            return new PanelAvoidanceRules.Point(x, y);
        }

        private static PanelAvoidanceRules.Point Avoid(
            PanelAvoidanceRules.Rect inv, float pw, float ph, float sw, float sh, float dx, float dy)
        {
            return PanelAvoidanceRules.AvoidOverlap(inv, pw, ph, sw, sh, P(dx, dy));
        }

        private const float Def = PanelAvoidanceRules.DefaultLeft; // = DefaultTop = 10
        private const float Gap = PanelAvoidanceRules.Gap;          // = 8

        // ---------- 背包在下（下方放得下） ----------

        [Fact]
        public void AvoidOverlap_BackpackBelow_MovesBelowKeepsX()
        {
            // 背包 x12..700, y10..332（右上 700/下 332）；面板默认 (10,10) 470×400 与其重叠
            // 下方放得下：belowTop = 332 + 8 = 340，x 保持 10
            var result = Avoid(R(12f, 10f, 688f, 322f), 470f, 400f, 1920f, 1080f, Def, Def);
            Assert.Equal(10f, result.X, 3);
            Assert.Equal(332f + Gap, result.Y, 3);
        }

        [Fact]
        public void AvoidOverlap_BackpackBelow_PreferredEvenWhenRightWouldNotFit()
        {
            // 背包极宽（右缘 1512），右侧根本放不下；下方放得下时仍优先下侧（x 保持 10）
            var result = Avoid(R(12f, 10f, 1500f, 322f), 470f, 400f, 1920f, 1080f, Def, Def);
            Assert.Equal(10f, result.X, 3);
            Assert.Equal(332f + Gap, result.Y, 3);
        }

        // ---------- 背包在右（下方放不下） ----------

        [Fact]
        public void AvoidOverlap_BackpackRight_WhenBelowDoesNotFit()
        {
            // 背包极高（下缘 1070）：belowTop=1078，面板底 1478 超 1080 → 下方放不下
            // 右缘 700+8=708，面板 [708..1178]×[10..410] 放得下 → 挪右侧，y 保持 10
            var result = Avoid(R(12f, 10f, 688f, 1060f), 470f, 400f, 1920f, 1080f, Def, Def);
            Assert.Equal(700f + Gap, result.X, 3);
            Assert.Equal(10f, result.Y, 3);
        }

        // ---------- 都放不下：钳回屏幕并取重叠最小 ----------

        [Fact]
        public void AvoidOverlap_NeitherFits_ClampsAndPicksMinOverlap()
        {
            // 小屏 800×600：下方(10,608)与右侧(708,10)都出屏 → 钳回
            //   下侧钳 (10,200) 面板 [10..480]×[200..600] 与背包重叠 468×400=187200
            //   右侧钳 (330,10) 面板 [330..800]×[10..410] 与背包重叠 370×400=148000
            // 右侧重叠更小 → 取右侧
            var result = Avoid(R(12f, 10f, 688f, 590f), 470f, 400f, 800f, 600f, Def, Def);
            Assert.Equal(330f, result.X, 3);
            Assert.Equal(10f, result.Y, 3);
        }

        // ---------- 缩放 0.4 / 1.3 决策差异（实际占屏尺寸影响是否需避让） ----------

        [Fact]
        public void AvoidOverlap_ScaledPanel_04StaysAnd13Moves()
        {
            // 背包窄带 x480..580, y10..332
            var inv = R(480f, 10f, 100f, 322f);
            // 缩放 0.4：188×160 → [10..198]×[10..170] 与背包无重叠 → 保持默认 (10,10)
            var small = Avoid(inv, 188f, 160f, 1920f, 1080f, Def, Def);
            Assert.Equal(10f, small.X, 3);
            Assert.Equal(10f, small.Y, 3);
            // 缩放 1.3：611×520 → [10..621]×[10..530] 与背包重叠 → 下方放得下，挪到 (10,340)
            var big = Avoid(inv, 611f, 520f, 1920f, 1080f, Def, Def);
            Assert.Equal(10f, big.X, 3);
            Assert.Equal(332f + Gap, big.Y, 3);
        }

        [Fact]
        public void AvoidOverlap_Scale04_StillMovesBelow_WhenOverlappingWideBackpack()
        {
            // 背包很宽（右缘 700），即便缩放 0.4 的小面板（188×160）也重叠 → 仍挪下方 (10,340)
            var result = Avoid(R(12f, 10f, 688f, 322f), 188f, 160f, 1920f, 1080f, Def, Def);
            Assert.Equal(10f, result.X, 3);
            Assert.Equal(332f + Gap, result.Y, 3);
        }

        // ---------- 不重叠 → 归位默认 ----------

        [Fact]
        public void AvoidOverlap_NoOverlap_ReturnsDefault()
        {
            // 背包在右下角，远离左上默认位 → 保持 (10,10)（对应背包关闭/不遮挡时归位左上角）
            var result = Avoid(R(1200f, 700f, 400f, 300f), 470f, 400f, 1920f, 1080f, Def, Def);
            Assert.Equal(10f, result.X, 3);
            Assert.Equal(10f, result.Y, 3);
        }

        // ---------- 非法输入回退默认 ----------

        [Fact]
        public void AvoidOverlap_NonFiniteOrInvalid_FallsBackToDefault()
        {
            var inv = R(12f, 10f, 688f, 322f);
            Assert.Equal(10f, PanelAvoidanceRules.AvoidOverlap(inv, 470f, 400f, float.NaN, 1080f, P(Def, Def)).X, 3);
            Assert.Equal(10f, PanelAvoidanceRules.AvoidOverlap(inv, 470f, 400f, 0f, 1080f, P(Def, Def)).Y, 3);
            Assert.Equal(10f, PanelAvoidanceRules.AvoidOverlap(inv, float.NaN, 400f, 1920f, 1080f, P(Def, Def)).X, 3);
            Assert.Equal(10f, PanelAvoidanceRules.AvoidOverlap(R(float.NaN, 10f, 688f, 322f), 470f, 400f, 1920f, 1080f, P(Def, Def)).Y, 3);
        }

        // ---------- 宿主实测输入（m_player 真实矩形） ----------

        [Fact]
        public void AvoidOverlap_HostMeasuredPlayerRect_MovesBelow()
        {
            // m_player 实测屏幕矩形 x40..610, y40..327（r2b-calib-log 实测）；面板 470×400 →
            // 默认位 (10,10) 与其重叠，落背包下方 top = 40 + 287 + 8 = 335
            var result = Avoid(R(40f, 40f, 570f, 287f), 470f, 400f, 1920f, 1080f, Def, Def);
            Assert.Equal(10f, result.X, 3);
            Assert.Equal(335f, result.Y, 3);
        }

        // ---------- 平局取下侧 ----------

        [Fact]
        public void AvoidOverlap_NeitherFits_TieGoesBelow()
        {
            // 正方形对称场景：下/右侧钳回后与背包重叠面积相等（均 62000）→ 平局取下侧
            var result = Avoid(R(100f, 100f, 700f, 700f), 400f, 400f, 1000f, 1000f, Def, Def);
            Assert.Equal(10f, result.X, 3);
            Assert.Equal(600f, result.Y, 3);
        }

        // ---------- defaultPos 非法回退 ----------

        [Fact]
        public void AvoidOverlap_InvalidDefaultPos_ReturnsInputDefaultPos()
        {
            var inv = R(12f, 10f, 688f, 322f);
            var result = PanelAvoidanceRules.AvoidOverlap(inv, 470f, 400f, 1920f, 1080f, P(float.NaN, 10f));
            Assert.True(float.IsNaN(result.X));
            Assert.Equal(10f, result.Y, 3);
        }

        // ---------- 面板大于屏幕的降级 ----------

        [Fact]
        public void AvoidOverlap_PanelLargerThanScreen_ClampsToOrigin()
        {
            // 面板 2000×1500 大于屏幕 1920×1080：下方/右侧均放不下，钳回时 maxX/maxY 均为 0 → (0,0)
            var result = Avoid(R(12f, 10f, 688f, 322f), 2000f, 1500f, 1920f, 1080f, Def, Def);
            Assert.Equal(0f, result.X, 3);
            Assert.Equal(0f, result.Y, 3);
        }

        // ---------- 常量口径锁定 ----------

        [Fact]
        public void Constants_MatchAnchorContract()
        {
            // 默认位 (10,10) 左上原点；anchoredPosition = (10,-10)；缝距 8
            Assert.Equal(10f, PanelAvoidanceRules.DefaultLeft, 3);
            Assert.Equal(10f, PanelAvoidanceRules.DefaultTop, 3);
            Assert.Equal(8f, PanelAvoidanceRules.Gap, 3);
        }
    }
}
