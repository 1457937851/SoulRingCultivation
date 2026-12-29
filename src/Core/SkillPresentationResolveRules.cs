using System;

namespace DouluoDalu
{
    /// <summary>
    /// 表现行颜色档位（判据输出，不含具体色值）——宿主按结果去取真正的 <c>Color</c>。
    /// 仅为让「四档顺序」这条判据在纯核心层可被 xUnit 逐档钉死，避免顺序漂移只能靠端内肉眼看。
    /// </summary>
    public enum PresentationColorSource
    {
        /// <summary>① 本次施放抽中元素（P2-9 的 <c>plan.RolledElement</c> 非空）⇒ 元素色，严格跟随抽签。</summary>
        RolledElement = 0,
        /// <summary>② 定义侧 <c>def.vfx_color</c>（作者逐技能指定）。</summary>
        Def = 1,
        /// <summary>③ 表现行 <c>vfx_color</c>（1028 行逐技能色调）。</summary>
        Row = 2,
        /// <summary>④ 兜底：属性元素色 / 默认白。</summary>
        Fallback = 3
    }

    /// <summary>
    /// 表现字段取值链的**唯一判据**（规格 presentation-fix-spec.md §5.1 / §5.4 定稿）。
    ///
    /// <para>
    /// 为什么单独立在 Core：这条链有三个宿主消费点（<c>SkillChoreography.Play</c> /
    /// <c>SkillPrimitiveRunner.PlayPresentation</c> / <c>SoulSkillFx.SpawnPresentationVfx</c>），
    /// 各写一份三元判空必然逐渐漂移（本仓库反复踩过：预设名的第二份三元链已被同等理由收口到
    /// <c>SoulSkillFx.ResolvePresetName</c>）。放在纯核心层还能让「档位顺序」被 xUnit 逐档锁死。
    /// </para>
    ///
    /// <para>
    /// 统一口径：**覆盖层 → def → 表现行 → 兜底/推断**。注意 def 的「显式 <c>none</c>」是作者意图
    /// （32 条 <c>def.anim_spec=none</c> + 8 条 S3 待补），故 anim 面判「非空即命中」，绝不跳过 <c>none</c>。
    /// </para>
    /// </summary>
    public static class SkillPresentationResolveRules
    {
        /// <summary><c>vfx_scale</c> 的钳制下界（与 <c>SkillCastVisualRules.MinVfxScale</c> 同源值）。</summary>
        public const float MinVfxScale = 0.5f;

        /// <summary><c>vfx_scale</c> 的钳制上界（与 <c>SkillCastVisualRules.MaxVfxScale</c> 同源值）。</summary>
        public const float MaxVfxScale = 2.5f;

        /// <summary>
        /// 动作串取值：覆盖层（<c>HasAnim</c>）→ def → 表现行 → 空（由调用方兜底默认施法动作）。
        /// <para>
        /// 覆盖层用「独立的 HasAnim 标记」而不是「覆盖值非空」判：覆盖层允许把动作显式覆盖成空串（= 不播放），
        /// 那一刻必须**盖住** def，不能被 def 顶回来。
        /// </para>
        /// </summary>
        public static string ResolveAnimSpec(bool hasOverlayAnim, string overlayAnim, string defAnim, string rowAnim)
        {
            if (hasOverlayAnim) return overlayAnim ?? "";
            if (!string.IsNullOrEmpty(defAnim)) return defAnim;
            return rowAnim ?? "";
        }

        /// <summary>
        /// 颜色四档判据（规格 §5.4 裁决 D3）：抽签元素 → def → 行 → 兜底。
        /// 只回答「取哪一档」，具体色值由宿主解析（元素色映射/十六进制解析都带各自的容错回落）。
        /// </summary>
        public static PresentationColorSource DecideVfxColor(string rolledElement, string defColor, string rowColor)
        {
            if (!string.IsNullOrEmpty(rolledElement)) return PresentationColorSource.RolledElement;
            if (!string.IsNullOrEmpty(defColor)) return PresentationColorSource.Def;
            if (!string.IsNullOrEmpty(rowColor)) return PresentationColorSource.Row;
            return PresentationColorSource.Fallback;
        }

        /// <summary>
        /// 缩放取值：def（仅「作者真的给了非中性值」才算）→ 表现行 → 1。
        /// <para>
        /// ⚠ 为什么 def 档要排除中性值 1.0：<c>SkillDefV3.VfxScale</c> 的**缺省值就是 1f**，且 JSON 序列化
        /// 无条件写 <c>vfx_scale</c>（<c>SkillDefV3Json.cs:98</c>）⇒ 反序列化层分不出「作者写了 1.0」与
        /// 「作者什么也没写」。若把 1.0 当成作者意图，515 条里 506 条的 <c>def.vfx_scale</c> 恒 1f 就会
        /// 把表现行那 0.77~1.05 的逐技能缩放**永久压死**——正是本波要修的那类"字段 100% 失效"。
        /// 取舍：中性值让位给行值；作者要显式覆盖就写 0.5~2.5 里任一非 1.0 的值。
        /// </para>
        /// </summary>
        public static float ResolveVfxScale(float defScale, float rowScale)
        {
            if (IsAuthoredScale(defScale)) return ClampScale(defScale);
            if (rowScale > 0f) return ClampScale(rowScale);
            return 1f;
        }

        /// <summary>def 档是否承载作者意图（&gt;0 且非中性 1.0）。</summary>
        public static bool IsAuthoredScale(float defScale)
        {
            if (float.IsNaN(defScale) || defScale <= 0f) return false;
            return Math.Abs(defScale - 1f) > 0.0001f;
        }

        /// <summary>与 <c>SkillCastVisualRules.ClampScale</c> 同口径（NaN/≤0 ⇒ 1，越界钳到区间端点）。</summary>
        public static float ClampScale(float scale)
        {
            if (float.IsNaN(scale) || scale <= 0f) return 1f;
            if (scale < MinVfxScale) return MinVfxScale;
            if (scale > MaxVfxScale) return MaxVfxScale;
            return scale;
        }
    }
}
