using System;

namespace DouluoDalu
{
    // ============================================================================================
    // 伤害范围可视化波次 G4（R3 / D4 落地）：**引导双层诚实指示器**的纯核心规则层。
    // 纯核心：零 Unity / BepInEx / Harmony / Jotunn 引用，xUnit 直接编译断言。
    //
    // D4 口径（规格书 §1 / §5-G4）：
    //   外圈 = **恒真范围边界**（= 真实结算几何，禁乘 progress、禁钳制、禁再乘 mul——几何已含 mul）；
    //   内圈 = **随引导进度成长**（× progress01）。
    //   不做「真实范围随引导成长」的机制（明确不承诺）；玩家手册一句话讲清两者语义。
    //
    // 本文件只放**常量真源 + 纯函数**（进度换算、内外圈 alpha、线带造型常量）：
    // 运行层（src/ChannelRangeVfx.cs）与基类访问器（src/SkillProjectiles.cs 的 DdChannelBase）
    // 都从这里取，禁在渲染层/访问器里再写一份钳制或除法（文档↔常量锁 G5 钉这一条）。
    //
    // 进度口径的两条铁律（规格书 §5-G4 验收「progress 纯函数锁」）：
    //   ① 输出恒在 [0,1]（负 elapsed / 超额 count 都钳进来）；
    //   ② **垃圾输入回 0，绝不谎报满进度**——maxDuration ≤ 0 / NaN / Infinity、elapsed NaN、
    //      maxCount ≤ 0 一律返回 0f。谎报 1.0 会让内圈冒充「已经长满」，那是「所见即所伤」的反面。
    // ============================================================================================

    /// <summary>
    /// 引导指示器的进度换算与视觉常量（G4）。全部为**视觉/只读**口径：
    /// 改这里不影响任何伤害、时长、扣魂或选敌行为。
    /// </summary>
    public static class ChannelRangeRules
    {
        // ---------------- ① 进度（两层指示器的内圈唯一驱动量） ----------------

        /// <summary>进度下界（0 = 刚起手；内圈此时不可见）。</summary>
        public const float MinProgress = 0f;

        /// <summary>进度上界（1 = 内圈长到与外圈重合；不许超过，否则内圈会画出比真实范围更大的假象）。</summary>
        public const float MaxProgress = 1f;

        /// <summary>
        /// 秒数态进度 = elapsed / maxDuration，钳 [0,1]。
        /// maxDuration 非有限或 ≤ 0 ⇒ <b>0</b>（未知时长不等于「已满」）；elapsed 非有限 ⇒ 0。
        /// </summary>
        public static float ProgressFromElapsed(float elapsed, float maxDuration)
        {
            if (!IsFinite(maxDuration) || maxDuration <= 0f) return MinProgress;
            if (!IsFinite(elapsed)) return MinProgress;
            return Clamp01(elapsed / maxDuration);
        }

        /// <summary>
        /// 计数态进度 = count / maxCount，钳 [0,1]（万剑归宗：已聚飞剑 / 上限）。
        /// maxCount ≤ 0 ⇒ <b>0</b>（未配置上限 ≠ 已聚满）。
        /// </summary>
        public static float ProgressFromCount(int count, int maxCount)
        {
            if (maxCount <= 0) return MinProgress;
            if (count <= 0) return MinProgress;
            if (count >= maxCount) return MaxProgress;
            return Clamp01((float)count / maxCount);
        }

        /// <summary>钳到 [0,1]；NaN ⇒ 0（渲染层拿到的 progress 恒可直接相乘）。</summary>
        public static float Clamp01(float value)
        {
            if (float.IsNaN(value)) return MinProgress;
            if (value < MinProgress) return MinProgress;
            if (value > MaxProgress) return MaxProgress;
            return value;
        }

        // ---------------- ② 双层线框的视觉常量 ----------------

        /// <summary>外圈 alpha（真实范围边界：恒定，不呼吸也不随进度变化——越稳定越可信）。</summary>
        public const float OuterAlpha = 0.55f;

        /// <summary>内圈 alpha（成长填充：略高于外圈，读起来像「涨上来的那层」）。</summary>
        public const float InnerAlpha = 0.75f;

        // ---------------- ③ 线带造型常量（已迁出） ----------------
        //
        // 线带网格的 LineYSquash 0.25 / LineCrossHalfSpan 0.38 **不是**本类的领域常量：
        // 它们是「瞄准预览 / 瞬时余留 / 引导指示器」三处同一种线带造型的共用值（G4 只占其中一处）。
        // 2026-12-04 G5 三份合一：真源已迁到 <see cref="AimFeedbackRules.LineYSquash"/> /
        // <see cref="AimFeedbackRules.LineCrossHalfSpan"/>，本类**不再自己存一份**（禁重新加回来——
        // 负向锁 tests/RangeVfxParamsContractTests 扫全仓「const float LineYSquash」只许一份）。

        /// <summary>有限性判定（Core 侧不引 UnityEngine；NaN/Infinity 一律判坏）。</summary>
        public static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }
    }
}
