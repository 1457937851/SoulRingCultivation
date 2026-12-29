using System;

namespace DouluoDalu
{
    // ================================================================================================
    // M8-22 工坊预览角色：纯核心判定（零 Unity），供 PreviewCloneRig / SharedAnimRouter / SkillForgePanel
    // 与 xUnit 共用。三条规则各自锁定一条 22/23 视觉债的契约，避免 UI 层自己 if/else 魔术数。
    // ================================================================================================

    /// <summary>试播/试放动画路由目标（预览克隆存活 → Clone，否则回落真玩家）。</summary>
    public enum ForgeAnimRoute
    {
        Player = 0,
        Clone = 1,
    }

    public static class ForgePreviewRules
    {
        /// <summary>排序箭头置灰 alpha（~40% 可见度，禁用/启用可辨；23 视觉债①）。</summary>
        public const float MoveArrowDisabledAlpha = 0.4f;

        /// <summary>
        /// 预览克隆渲染收集过滤：跳过粒子系统渲染器（预览相机只看实体网格）；未激活子树跳过；
        /// 其余（含角色装备/武器）一律纳入。与 CharPreviewRig.CollectPreviewRenderers 的剔除口径一致。
        /// </summary>
        public static bool IncludeRendererForPreview(bool isParticle, bool isActiveInHierarchy)
        {
            if (isParticle) return false;
            return isActiveInHierarchy;
        }

        /// <summary>试播/试放动画路由：预览克隆存活打克隆体 Animator，否则回落真玩家（PlayOnPlayer）。</summary>
        public static ForgeAnimRoute RouteAnim(bool cloneAlive)
        {
            return cloneAlive ? ForgeAnimRoute.Clone : ForgeAnimRoute.Player;
        }

        /// <summary>排序箭头 alpha：可移动 1.0，不可移动降 ~40%（0.4）。</summary>
        public static float MoveArrowAlpha(bool canMove)
        {
            return canMove ? 1f : MoveArrowDisabledAlpha;
        }

        /// <summary>
        /// 预览克隆强制启用渲染器（真身 HidePlayerVisuals 会把玩家 Visual 关掉，预览克隆须忽略该态恒定启用）。
        /// 恒定 true 锁「预览永显」契约，防将来有人误加条件。
        /// </summary>
        public static bool ForcePreviewRendererEnabled()
        {
            return true;
        }

        /// <summary>预览卡旋转俯仰角上限（度，双向对称，防翻过头看不到地面基准）。A4。</summary>
        public const float MaxPreviewPitchDeg = 60f;

        /// <summary>预览卡旋转俯仰钳制（纯函数，xUnit）：钳到 [-MaxPreviewPitchDeg, MaxPreviewPitchDeg]。</summary>
        public static float ClampPreviewPitch(float pitchDeg)
        {
            if (float.IsNaN(pitchDeg) || float.IsInfinity(pitchDeg)) return 0f;
            return Math.Max(-MaxPreviewPitchDeg, Math.Min(MaxPreviewPitchDeg, pitchDeg));
        }

        /// <summary>预览卡旋转水平角环绕（纯函数，xUnit）：归一到 [0, 360)。</summary>
        public static float WrapPreviewYaw(float yawDeg)
        {
            if (float.IsNaN(yawDeg) || float.IsInfinity(yawDeg)) return 0f;
            float y = yawDeg % 360f;
            if (y < 0f) y += 360f;
            return y;
        }

        /// <summary>预览卡 < > 按钮单步旋转角（度）。A4。</summary>
        public const float RotateStepDeg = 30f;

        /// <summary>预览卡 < > 单步旋转后水平角（纯函数，xUnit）：yaw + dir*30° 后环绕到 [0,360)。</summary>
        public static float StepYaw(float yawDeg, int dir)
        {
            return WrapPreviewYaw(yawDeg + dir * RotateStepDeg);
        }

        /// <summary>A2：预览克隆是否移除 LODGroup（预览相机距离固定不需 LOD，恒移除防 Valheim fade/LOD cull 连带）。</summary>
        public static bool ShouldStripPreviewLodGroup()
        {
            return true;
        }

        /// <summary>A3：试放动画精准抑制判定——仅抑制本地玩家（远程玩家格挡反击/武器编排不受误伤）。</summary>
        public static bool SuppressAnimFor(bool suppressOn, bool isLocalPlayer)
        {
            return suppressOn && isLocalPlayer;
        }

        /// <summary>A3：试放动画回落判定——抑制态（forge 试放）下禁止回落真玩家；非抑制态保留退化回落。复用 SuppressAnimFor 真值表（本地路由恒为本地玩家）防两套口径漂移。纯函数（xUnit）。</summary>
        public static bool ShouldFallbackToPlayer(bool suppressOn)
        {
            return !SuppressAnimFor(suppressOn, true);
        }

        /// <summary>
        /// 27c → 27g：试放本体状态写点门（纯函数）——非抑制态才触碰本地本体（位移/锁移动/无敌/免死封账/减伤/护盾/增益挂账/平砍抑制窗/动画变速均零变化）；
        /// 试放仅保留自我治疗与对靶伤害/击飞/治疗；真值表恒为 !suppressBody。
        /// </summary>
        public static bool ShouldTouchLocalBody(bool suppressBody)
        {
            return !suppressBody;
        }
    }
}
