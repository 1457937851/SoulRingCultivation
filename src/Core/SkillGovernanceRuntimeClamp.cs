using System;

namespace DouluoDalu
{
    // ============================================================================================
    // M8-14 **L3 消费点兜底 · 运行期钳制层**（数值配置批 a2 · spec-forge-ui-integral-2026-12-10 §20 E1/E3/E4）
    //
    // 为什么必须"另立一层"（red line：**禁扩 ClampInPlace、禁内置 def 进 ClampInPlace**）：
    //   <see cref="SkillGovernanceRules.ClampInPlace"/> 是 **L2 载入净化**——只在
    //   <c>SkillRegistrySyncRuntime.LoadServerRegistry</c> 对**自定义库**做就地 mutate（改的是定义对象本身），
    //   内置 1082 条定义从不经过它（否则内置哈希会漂、历史行的表现会被房里改 cfg 悄悄改掉）。
    //   而本次要补的是 **L3 运行期**：cfg 帽**当次施放/当次结算现读**，超帽值**只在本发生效期内被钳**，
    //   定义对象一字不改（零数据改动、零内置哈希漂移）。
    //
    // 逐键注入表（与写门 <c>SkillGovernanceRules.CheckLimits</c> / 净化 <c>ClampOneInPlace</c> 同表同义）：
    //   · dmg_scale      → <see cref="DmgScale"/>（宿主：CombatDamageApplier.ComputeSkillDamage 单点，覆盖
    //                      empower/受击/dot/投射物/召唤全部施放形态——它们最终都走同一个算伤器）；
    //   · hp_threshold   → <see cref="HpThreshold"/>（宿主：SkillPayloadExecutor.ResolveFinisherEvaluation +
    //                      SkillToggleFinisherRegistry（Register 载入期 / Evaluate 施放期两路径））；
    //   · radius（四处） → <see cref="RadiusMeters"/>（宿主：施放期计划钳制 SkillPrimitivePlan.ClampedForGovernance）；
    //   · max_targets / 召唤 count / 投射物 count → <see cref="TargetCount"/> / <see cref="SummonCount"/> /
    //                      <see cref="ProjectileCount"/>（同一施放期计划钳制）。
    //
    // 🔴 三条红线（逐条对应工单）：
    //   ① **不产生第二份算术**：处决线喂进 <see cref="SkillFinisherRules"/> 之前被钳，算术与
    //      <see cref="SkillFinisherRules.DefaultHpThreshold"/> 常量一字不动（钳在 config 构造前）；
    //   ② **boost 豁免（E3）**：钳作用于 **wire/plan 基础值**（加成项之前），加成项乘**钳后**值
    //      ⇒ 花积分买的「范围 +3%/分」不会被治理帽静默削掉（范围超闸豁免保留）；
    //   ③ **可放性非硬闸**：本层只钳数值、绝不拒绝施放（治理帽是 effect clamp，不是 cast deny）。
    //
    // 值域口径：钳值现读 <see cref="SkillGovernanceConfig.Limits"/> 产出的快照（房主锁 cfg；cfg 同步时
    // <c>CoopSyncManager.OnConfigSynced</c> 会重刷 <see cref="SkillGovernanceRules.RuntimeLimits"/>）。
    // 脏值（NaN/±Inf/负）**不在这里判**——上限快照已由 <c>Sanitize</c> 收敛，施放形态合法性归语法层/lint。
    // ============================================================================================

    /// <summary>
    /// 运行期治理钳制的**唯一实现**（纯函数，零 Unity）：所有钳制点都转调本类，禁各消费点各写一份 min()。
    /// </summary>
    public static class SkillGovernanceRuntimeClamp
    {
        /// <summary>上限快照（null ⇒ Core 缺省；缺省 = 拍板出厂值）。</summary>
        private static SkillGovernanceLimitValues Caps(SkillGovernanceLimitValues limits)
        {
            return limits ?? SkillGovernanceLimitValues.Defaults;
        }

        private static bool Finite(float v)
        {
            return !float.IsNaN(v) && !float.IsInfinity(v);
        }

        // ---- dmg_scale ----

        /// <summary>
        /// 伤害倍率钳制（wire/plan 基础值 → ≤ <see cref="SkillGovernanceLimitValues.MaxDmgScale"/>）。
        /// <para>≤ 0 / 脏值原样返回（「0 = 不伤害」是合法作者语义，合法性判据不在这里）；
        /// 只钳上限，绝不改写正常值（内置极值 7.36 &lt; 缺省 10 ⇒ 逐位不变）。</para>
        /// </summary>
        public static float DmgScale(float wire, SkillGovernanceLimitValues limits)
        {
            if (!Finite(wire) || wire <= 0f) return wire;
            float cap = Caps(limits).MaxDmgScale;
            return wire > cap ? cap : wire;
        }

        // ---- 半径（四处共用一张尺：target.radius / delivery.radius / delivery.splash_radius / payload.radius）----

        /// <summary>
        /// 半径钳制（米 → ≤ <see cref="SkillGovernanceLimitValues.MaxRadiusMeters"/>）。
        /// <para>0 = 该几何不适用（原样返回）；只钳上限（内置极值 15 &lt; 缺省 30 ⇒ 逐位不变）。</para>
        /// </summary>
        public static float RadiusMeters(float wire, SkillGovernanceLimitValues limits)
        {
            if (!Finite(wire) || wire <= 0f) return wire;
            float cap = Caps(limits).MaxRadiusMeters;
            return wire > cap ? cap : wire;
        }

        // ---- 计数三键（0 = 不限 / 未声明 ⇒ 原样返回；只钳正数）----

        /// <summary>召唤数量钳制（召唤块 <c>params.count</c>：≤0 原样返回）。</summary>
        public static int SummonCount(int wire, SkillGovernanceLimitValues limits)
        {
            if (wire <= 0) return wire;
            int cap = Caps(limits).MaxSummonsPerSkillCast;
            return wire > cap ? cap : wire;
        }

        /// <summary>投射物数量钳制（<c>delivery.count</c>：≤0 原样返回）。</summary>
        public static int ProjectileCount(int wire, SkillGovernanceLimitValues limits)
        {
            if (wire <= 0) return wire;
            int cap = Caps(limits).MaxProjectilesPerCast;
            return wire > cap ? cap : wire;
        }

        // ---- 处决线（hp_threshold）----

        /// <summary>
        /// 处决线钳制（比例 → ≤ 该形态的 cfg 帽）。**钳在 <see cref="SkillFinisherConfig"/> 构造前**，
        /// 喂给 <see cref="SkillFinisherRules"/> 的算术一字不动。
        /// <para>· <paramref name="kind"/> = <see cref="SkillFinisherAoEClass.Exempt"/>（world_terrain 独特技）
        /// ⇒ **原样返回**（治理帽不适用于豁免形态，内置独特技语义零变化）；</para>
        /// <para>· ≤ 0 / 脏值原样返回（0 = 不起处决线，不是脏值）；帽为 0（= 禁用该档）⇒ 任何 &gt;0 阈值都被钳成 0，
        /// 与「该档禁用」语义一致；</para>
        /// <para>· 帽一律取 <see cref="SkillFinisherGovernanceRules.HpThresholdCapFor"/>（群体 ≤ 单体收敛在那边单源）。</para>
        /// </summary>
        public static float HpThreshold(float wire, SkillFinisherAoEClass kind, SkillGovernanceLimitValues limits)
        {
            if (kind == SkillFinisherAoEClass.Exempt) return wire;
            if (!Finite(wire) || wire <= 0f) return wire;
            float cap = SkillFinisherGovernanceRules.HpThresholdCapFor(kind, Caps(limits));
            return wire > cap ? cap : wire;
        }

        /// <summary>
        /// 该处决线在运行期**实际生效**的阈值（写门/红字/面板提示共用的人话值：超帽则帽值）。
        /// 与 <see cref="HpThreshold"/> 同义，供需要「生效值」语义的消费点直接取用。
        /// </summary>
        public static float EffectiveHpThreshold(float wire, SkillFinisherAoEClass kind, SkillGovernanceLimitValues limits)
        {
            return HpThreshold(wire, kind, limits);
        }

        // ---- 施放期计划钳制（半径四处 + 计数三键；E3：钳在加成项之前）----

        /// <summary>
        /// 计划级钳制入口（null 安全）：转调 <see cref="SkillPrimitivePlan.ClampedForGovernance"/>。
        /// <para>宿主两个调用点：① <c>SkillSystem.CastSkill</c>（主链 + 空放 fallback，均在年份/加成项之前）；
        /// ② <c>SkillPrimitiveRunner</c> 的 empower 武装处（旁表计划加载期预编译 ⇒ 施放期钳出新实例，旁表零写）。</para>
        /// </summary>
        public static SkillPrimitivePlan ClampPlan(SkillPrimitivePlan plan, SkillGovernanceLimitValues limits)
        {
            return plan != null ? plan.ClampedForGovernance(limits) : null;
        }

        // ---- 全局主倍率（E4/E13）----

        /// <summary>
        /// 主倍率读值（宿主算伤器乘区）：≤0 / 脏值 ⇒ 1.0（与 <c>Sanitize</c> 同口径，防御未收敛快照）。
        /// <para><b>引擎不计积分</b>：积分只读额度数值，绝不读本倍率（xUnit 反向锁在积分引擎侧）。</para>
        /// </summary>
        public static float MainSkillDamageMultiplier(SkillGovernanceLimitValues limits)
        {
            float v = Caps(limits).GlobalSkillDamageMultiplier;
            return Finite(v) && v > 0f ? v : 1f;
        }
    }
}
