using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // M5-03 切片 S4：飞行兽真身滑翔的 Core 纯函数锁（TrueBodyInputRules.ShouldGlide + 参数常量）。
    // 权威 = m5-03-recon.md §F + 监工拍板 6。
    // 说明：DdGlideController 的运行时行为（垂直钳/水平加速/落地防抖）属宿主 MonoBehaviour，端内验证；
    //       本文件只锁可纯测的门槛真值表与参数常量。
    public sealed class TrueBodyGlideTests
    {
        // ---------- 参数常量（拍板 6） ----------

        [Fact]
        public void GlideConstants_AsSpecified()
        {
            Assert.Equal(2.2f, TrueBodyInputRules.GlideFallSpeedMps, 3);
            Assert.Equal(8f, TrueBodyInputRules.GlideMaxHoriz, 3);
            Assert.Equal(0.5f, TrueBodyInputRules.GlideFallThresholdMps, 3);
            Assert.Equal(0.5f, TrueBodyInputRules.GlideLandDebounceSeconds, 3);
            Assert.True(TrueBodyInputRules.GlideHorizAccelMps2 > 0f);
        }

        // ---------- 门槛真值表（红线：trueActive 严格必需） ----------

        [Theory]
        [InlineData(false, true, false, false, -5f, false)]
        [InlineData(false, true, false, false, -5f, true)]
        [InlineData(false, true, false, true, -5f, false)]
        [InlineData(false, true, true, false, -5f, false)]
        public void ShouldGlide_RequiresTrueActive(bool trueActive, bool winged, bool swimming,
            bool onGround, float velY, bool inDodge)
        {
            Assert.False(TrueBodyInputRules.ShouldGlide(trueActive, winged, swimming, onGround, velY, inDodge));
        }

        [Fact]
        public void ShouldGlide_RequiresWinged()
        {
            // 真身克隆在挂但非飞行兽 → 永不滑翔
            Assert.False(TrueBodyInputRules.ShouldGlide(true, false, false, false, -5f, false));
        }

        [Theory]
        [InlineData(true, true, true, false, -5f, false)]  // 游泳
        [InlineData(true, true, false, true, -5f, false)]  // 落地
        [InlineData(true, true, false, false, -5f, true)]  // 翻滚
        public void ShouldGlide_RejectsSwimGroundDodge(bool trueActive, bool winged, bool swimming,
            bool onGround, float velY, bool inDodge)
        {
            Assert.False(TrueBodyInputRules.ShouldGlide(trueActive, winged, swimming, onGround, velY, inDodge));
        }

        [Theory]
        [InlineData(-0.51f, true)]   // 下落中（越过 -0.5 阈值）
        [InlineData(-5f, true)]
        [InlineData(-0.5f, false)]   // 恰好阈值不触发（严格 <）
        [InlineData(-0.49f, false)]
        [InlineData(0f, false)]      // 未下落
        [InlineData(2f, false)]      // 上升
        public void ShouldGlide_RequiresFalling(float velY, bool expected)
        {
            Assert.Equal(expected,
                TrueBodyInputRules.ShouldGlide(true, true, false, false, velY, false));
        }

        [Fact]
        public void ShouldGlide_AllFavorable_True()
        {
            Assert.True(TrueBodyInputRules.ShouldGlide(true, true, false, false, -1f, false));
        }
    }
}
