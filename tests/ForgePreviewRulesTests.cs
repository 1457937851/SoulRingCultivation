using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// M8-22 工坊预览角色纯核心契约：预览克隆渲染过滤 / 动画路由 / 排序箭头置灰 alpha / 强制启用渲染器。
    /// 覆盖 22 单「克隆过滤/路由/置灰」三可测部分（回填走 SkillForgeEditingTests 既有前缀 GetValue 契约）。
    /// </summary>
    public sealed class ForgePreviewRulesTests
    {
        [Fact]
        public void IncludeRendererForPreview_SkipsParticleAndInactive()
        {
            // 粒子系统渲染器：一律剔除（预览相机只看实体网格）
            Assert.False(ForgePreviewRules.IncludeRendererForPreview(true, true));
            Assert.False(ForgePreviewRules.IncludeRendererForPreview(true, false));
            // 未激活子树剔除；激活实体纳入
            Assert.False(ForgePreviewRules.IncludeRendererForPreview(false, false));
            Assert.True(ForgePreviewRules.IncludeRendererForPreview(false, true));
        }

        [Fact]
        public void RouteAnim_CloneAlivePrefersClone_ElsePlayer()
        {
            Assert.Equal(ForgeAnimRoute.Clone, ForgePreviewRules.RouteAnim(true));
            Assert.Equal(ForgeAnimRoute.Player, ForgePreviewRules.RouteAnim(false));
        }

        [Fact]
        public void MoveArrowAlpha_DisabledDropsToFortyPercent()
        {
            Assert.Equal(1f, ForgePreviewRules.MoveArrowAlpha(true));
            Assert.Equal(ForgePreviewRules.MoveArrowDisabledAlpha, ForgePreviewRules.MoveArrowAlpha(false));
            Assert.Equal(0.4f, ForgePreviewRules.MoveArrowDisabledAlpha);
        }

        [Fact]
        public void ForcePreviewRendererEnabled_AlwaysTrue()
        {
            // 真身 HidePlayerVisuals 会关玩家 Visual，预览克隆须恒定启用（锁「预览永显」契约）
            Assert.True(ForgePreviewRules.ForcePreviewRendererEnabled());
        }

        [Fact]
        public void ClampPreviewPitch_ClampsToSixtyDegrees()
        {
            // A4：垂直俯仰双向限 ±60°，防翻过头看不到地面基准
            Assert.Equal(0f, ForgePreviewRules.ClampPreviewPitch(0f));
            Assert.Equal(60f, ForgePreviewRules.ClampPreviewPitch(90f));
            Assert.Equal(-60f, ForgePreviewRules.ClampPreviewPitch(-90f));
            Assert.Equal(30f, ForgePreviewRules.ClampPreviewPitch(30f));
            Assert.Equal(60f, ForgePreviewRules.ClampPreviewPitch(ForgePreviewRules.MaxPreviewPitchDeg));
            Assert.Equal(0f, ForgePreviewRules.ClampPreviewPitch(float.NaN));
        }

        [Fact]
        public void WrapPreviewYaw_WrapsToZeroTo360()
        {
            // A4：水平环绕 [0,360)，负角与超 360 正确环绕
            Assert.Equal(0f, ForgePreviewRules.WrapPreviewYaw(0f));
            Assert.Equal(90f, ForgePreviewRules.WrapPreviewYaw(90f));
            Assert.Equal(270f, ForgePreviewRules.WrapPreviewYaw(-90f));
            Assert.Equal(10f, ForgePreviewRules.WrapPreviewYaw(370f));
            Assert.Equal(350f, ForgePreviewRules.WrapPreviewYaw(-10f));
            Assert.Equal(0f, ForgePreviewRules.WrapPreviewYaw(float.NaN));
        }

        [Fact]
        public void StepYaw_StepsByThirtyDegrees()
        {
            // A4：< > 按钮单步旋转 30°，环绕到 [0,360)
            Assert.Equal(30f, ForgePreviewRules.StepYaw(0f, 1));
            Assert.Equal(330f, ForgePreviewRules.StepYaw(0f, -1));
            Assert.Equal(0f, ForgePreviewRules.StepYaw(330f, 1));
            Assert.Equal(180f, ForgePreviewRules.StepYaw(150f, 1));
            Assert.Equal(120f, ForgePreviewRules.StepYaw(150f, -1));
        }

        [Fact]
        public void ShouldStripPreviewLodGroup_AlwaysTrue()
        {
            // A2：预览克隆恒移除 LODGroup（防 Valheim fade 走 LODGroup.localReferencePoint cull 连带）
            Assert.True(ForgePreviewRules.ShouldStripPreviewLodGroup());
        }

        [Fact]
        public void SuppressAnimFor_OnlyLocalPlayerWhenOn()
        {
            // A3：试放动画精准抑制——仅本地玩家，远程玩家编排不受误伤
            Assert.True(ForgePreviewRules.SuppressAnimFor(true, true));
            Assert.False(ForgePreviewRules.SuppressAnimFor(true, false));
            Assert.False(ForgePreviewRules.SuppressAnimFor(false, true));
            Assert.False(ForgePreviewRules.SuppressAnimFor(false, false));
        }

        [Fact]
        public void ShouldFallbackToPlayer_SuppressedNeverFallsBack()
        {
            // A3：试放抑制态禁止回落真玩家（克隆缺失/不可播也不打本体）；非抑制态保留退化回落
            Assert.False(ForgePreviewRules.ShouldFallbackToPlayer(true));
            Assert.True(ForgePreviewRules.ShouldFallbackToPlayer(false));
        }

        [Fact]
        public void ShouldTouchLocalBody_SuppressedSkipsBody()
        {
            // 27c → 27g：试放抑制态跳过本体一切状态写点（位移/锁移动/无敌/挂账等）；非抑制态（正式施放/远程）照常作用本体，对靶伤害/击飞/治疗保留
            Assert.False(ForgePreviewRules.ShouldTouchLocalBody(true));
            Assert.True(ForgePreviewRules.ShouldTouchLocalBody(false));
        }
    }
}
