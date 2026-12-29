using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // 处决治理帽（积分片 b · C3 安全路径 + H10 群体判定单源）——纯核心层，零 Unity / BepInEx。
    //
    // 尘拍板 I4（spec-forge-ui-integral-2026-12-10 §14 I4 / §15 C3+H10）：
    //   斩杀处决线（hp_threshold）**治理帽按单体/群体差异化**：单体最高 0.3（30%）、群体最高 0.1（10%）、免费档 0。
    //   群体处决线压低（10% vs 30%）抵消多目标「一条命」的强度，**不再另加积分加价**（避免双计，§3 候选甲乙作废）。
    //
    // 🔴 红线（一字不动）：
    //   <see cref="SkillFinisherRules"/> 的**算术**与 <see cref="SkillFinisherRules.DefaultHpThreshold"/> = 0.3f **不动**。
    //   本文件是**另立的治理函数**，只回答「这个定义的处决线帽是多少 / 超没超」，绝不产出第二份血量公式
    //   （单源本身不钳：SkillFinisherRules.Evaluate 与阈值语义零改动；超帽钳制在**另一层**
    //   SkillGovernanceRuntimeClamp.HpThreshold，宿主两条路径现读当前世界 cfg 帽、钳在 config 构造前）。
    //
    // H10 群体判定**单源闭集**（三处共用：写门 SkillGovernanceRules.CheckLimits / 实时红字
    //   SkillForgeLimitRules / 引擎计价 SkillForgeIntegralRules 的处决费率帽）：
    //     · targeting ∈ {enemy_circle_self, enemy_circle_point, enemy_line, enemy_cone, allies_radius} ⇒ 群体
    //     · delivery ∈ {persistent_zone, chain} ⇒ 群体
    //     · delivery = projectile 且 delivery_params.splash_radius > 0 ⇒ 群体
    //     · empower 的 bounce 生效（BounceCount > 0 且 BounceRadius > 0，与 SkillBounceRules 同判据）⇒ 群体
    //     · world_terrain（独特技）⇒ **豁免**（不动它的既有 hp_threshold 语义，独特技归标准分批）
    //     · 其余（self / enemy_front_single / 其它非范围形态）⇒ 单体
    //   self + zone 组合（W05_A02a）因 delivery=persistent_zone 落**群体**（已显式登记归标准分批调整）。
    // ============================================================================================

    /// <summary>处决线治理分类（H10 闭集三值：单体 / 群体 / 独特技豁免）。</summary>
    public enum SkillFinisherAoEClass
    {
        /// <summary>单体（self / enemy_front_single 及其它非范围形态）：帽 0.3。</summary>
        Single = 0,

        /// <summary>群体（范围选目标 / 区域或连锁投送 / 溅射投射物 / 弹射赋能）：帽 0.1。</summary>
        Group = 1,

        /// <summary>独特技豁免（world_terrain：目标几何由 special_handler 内部消费，治理帽不适用）。</summary>
        Exempt = 2,
    }

    /// <summary>
    /// 处决线（hp_threshold）治理帽单源。**只做治理判定**，不参与运行期血量计算（SkillFinisherRules 算术红线）。
    /// </summary>
    public static class SkillFinisherGovernanceRules
    {
        /// <summary>群体处决线帽（10%）。数值拍板常量单源；cfg 侧另见 <see cref="SkillGovernanceLimitValues.MaxFinisherHpThresholdGroup"/>。</summary>
        public const float GroupHpThresholdCap = 0.1f;

        /// <summary>
        /// 免费档处决线帽（0 = 未设处决线，零耗分）。**文书常量**：无生产消费点——免费档语义由
        /// 调用方「threshold ≤ 0 ⇒ 不起处决线」自然成立（不超帽即无需比较本帽），本常量只作口径/测试锚。
        /// </summary>
        public const float FreeHpThresholdCap = 0f;

        /// <summary>
        /// 单体处决线帽的**缺省锚**——引用 <see cref="SkillFinisherRules.DefaultHpThreshold"/>（0.3f 单源，禁造第二个数）。
        /// <para>数值配置批 a1（spec §20 E9）后单体帽已 cfg 化：**生效值请用 <see cref="SingleHpThresholdCapFor"/>**；
        /// 本属性保留两个用途：① 「缺省 == DefaultHpThreshold」单源锁锚（xUnit）；
        /// ② 静态费率文案（<see cref="SkillIntegralRates"/> 表在进程启动时构一次，印的是**缺省静态**值——
        /// spec §19 七「meta ScoreRule 显缺省静态 + 面板显实时 cfg」同口径）。</para>
        /// </summary>
        public static float SingleHpThresholdCap { get { return SkillFinisherRules.DefaultHpThreshold; } }

        /// <summary>
        /// cfg 单体帽生效值（spec §20 E9）：<paramref name="limits"/> 空 ⇒ 缺省锚；
        /// **0 合法**（= 禁用单体制处决线）；负 / NaN / ±Inf ⇒ 回落缺省锚（SanCap 收敛）。
        /// </summary>
        public static float SingleHpThresholdCapFor(SkillGovernanceLimitValues limits)
        {
            if (limits == null) return SingleHpThresholdCap;
            return SanCap(limits.MaxFinisherHpThresholdSingle, SingleHpThresholdCap);
        }

        /// <summary>处决线帽收敛单源（与 <see cref="SkillGovernanceLimitValues.Sanitize"/> 同口径）：0 合法，负/脏值回落缺省。</summary>
        private static float SanCap(float v, float d)
        {
            return float.IsNaN(v) || float.IsInfinity(v) || v < 0f ? d : v;
        }

        /// <summary>
        /// H10 群体判定（闭集，单源）。<paramref name="def"/> 空 ⇒ <see cref="SkillFinisherAoEClass.Single"/>（保守：按最严帽）。
        /// <para>数值配置批 a2（spec §20 E1）：判定下沉到**几何事实** <see cref="ClassifyFacts"/>，
        /// 定义侧（本重载）与运行期计划侧（<see cref="ClassifyPlan"/>）共用同一个闭集——
        /// 禁宿主按定义或计划各写一份分类（那会让写门与运行期钳制在边界形态上分叉）。</para>
        /// </summary>
        public static SkillFinisherAoEClass Classify(SkillDefV3 def)
        {
            if (def == null) return SkillFinisherAoEClass.Single;
            bool bounceActive = def.Delivery == SkillDelivery.Empower && def.Empower != null
                && def.Empower.BounceCount > 0 && def.Empower.BounceRadius > 0f;
            return ClassifyFacts(def.Targeting, def.Delivery, DeliveryFloat(def, SplashRadiusKey), bounceActive);
        }

        /// <summary>
        /// H10 群体判定（**几何事实**重载，闭集单源）：写门/实时红字/计价走定义侧（<see cref="Classify"/>），
        /// 运行期钳制走计划侧（<see cref="ClassifyPlan"/>），两边都转调本函数。
        /// </summary>
        public static SkillFinisherAoEClass ClassifyFacts(SkillTargeting targeting, SkillDelivery delivery,
            float splashRadius, bool bounceActive)
        {
            // ① 独特技豁免（世界地形：目标几何归 special_handler，工坊不可表达）
            if (targeting == SkillTargeting.WorldTerrain) return SkillFinisherAoEClass.Exempt;

            // ② 目标几何范围族 ⇒ 群体
            switch (targeting)
            {
                case SkillTargeting.EnemyCircleSelf:
                case SkillTargeting.EnemyCirclePoint:
                case SkillTargeting.EnemyLine:
                case SkillTargeting.EnemyCone:
                case SkillTargeting.AlliesRadius:
                    return SkillFinisherAoEClass.Group;
            }

            // ③ 投送形态：区域 / 连锁 ⇒ 群体
            if (delivery == SkillDelivery.PersistentZone || delivery == SkillDelivery.ChainJump)
            {
                return SkillFinisherAoEClass.Group;
            }

            // ④ 投射物带溅射 ⇒ 群体
            if (delivery == SkillDelivery.Projectile && splashRadius > 0f)
            {
                return SkillFinisherAoEClass.Group;
            }

            // ⑤ 赋能弹射生效 ⇒ 群体（判据与 SkillBounceRules 同：两键都 > 0 才真的弹）
            if (delivery == SkillDelivery.Empower && bounceActive)
            {
                return SkillFinisherAoEClass.Group;
            }

            return SkillFinisherAoEClass.Single;
        }

        /// <summary>
        /// H10 群体判定（**运行计划侧**，数值配置批 a2 · spec §20 E1）：供运行期钳制取当前 cfg 帽用。
        /// <para>为何不用定义：宿主执行链手里只有 plan（SkillPayloadExecutor 拿不到 SkillDefV3）；
        /// 而 plan 的几何就是**本发真正执行**的几何，比定义更诚实（变体/段覆盖/年份缩放后的形态）。</para>
        /// </summary>
        public static SkillFinisherAoEClass ClassifyPlan(SkillPrimitivePlan plan)
        {
            if (plan == null || plan.Targeting == null || plan.Delivery == null) return SkillFinisherAoEClass.Single;
            SkillDefEmpowerV3 empower = plan.Extras != null ? plan.Extras.Empower : null;
            bool bounceActive = plan.Delivery.Kind == SkillDelivery.Empower && empower != null
                && empower.BounceCount > 0 && empower.BounceRadius > 0f;
            return ClassifyFacts(plan.Targeting.Kind, plan.Delivery.Kind, plan.Delivery.SplashRadius, bounceActive);
        }

        /// <summary>
        /// 该定义的处决线治理帽（群体 / 单体 / 豁免 = 单体帽——豁免语义由调用方先判 <see cref="SkillFinisherAoEClass.Exempt"/>）。
        /// <para>单体帽与群体帽都读 cfg（<see cref="SkillGovernanceLimitValues.MaxFinisherHpThresholdSingle"/> /
        /// <c>MaxFinisherHpThresholdGroup</c>）；<paramref name="limits"/> 空 ⇒ 拍板常量。两档都允许 0（= 禁用该档处决线）。</para>
        /// </summary>
        public static float HpThresholdCap(SkillDefV3 def, SkillGovernanceLimitValues limits)
        {
            return HpThresholdCapFor(Classify(def), limits);
        }

        /// <summary>
        /// 按分类取帽（避开重复分类；写门 / 实时红字 / 引擎计价三处共用）。
        /// <para><b>E8 群体 ≤ 单体约束读 cfg 单体值</b>（spec §20 E8）：比较的两边都是 cfg 生效值（不是常量），
        /// 使「cfg 把单体制抬到 0.9、群体留在 0.1」这类正规配置不被旧常量比较链误伤；
        /// 而「群体设得比单体还宽松」仍被收敛到单体帽。</para>
        /// </summary>
        public static float HpThresholdCapFor(SkillFinisherAoEClass kind, SkillGovernanceLimitValues limits)
        {
            float single = SingleHpThresholdCapFor(limits);
            if (kind != SkillFinisherAoEClass.Group) return single;
            float group = limits != null
                ? SanCap(limits.MaxFinisherHpThresholdGroup, GroupHpThresholdCap)
                : GroupHpThresholdCap;
            // 群体帽永远不得高于单体帽（两边都取 cfg 生效值，防 cfg 把群体抬成「群体更宽松」的荒谬配置）
            return group > single ? single : group;
        }

        /// <summary>
        /// 超帽判定：<paramref name="threshold"/> 是否超过该定义的治理帽。
        /// <para>返回 true = 超帽（<paramref name="cap"/> 为生效帽）。NaN/±Inf/负值不在这里判（脏值单源在 lint 与面板回弹）。</para>
        /// </summary>
        public static bool Exceeds(SkillDefV3 def, float threshold, SkillGovernanceLimitValues limits, out float cap)
        {
            cap = HpThresholdCap(def, limits);
            if (float.IsNaN(threshold) || float.IsInfinity(threshold)) return false;
            if (threshold <= 0f) return false;
            return threshold > cap;
        }

        /// <summary>
        /// 引擎计价帽：处决线耗分按**生效帽封顶**计价（min(实际值, 治理帽)）。
        /// <para>理由：治理帽之上的处决线对自定义定义会被写门拒收（历史内置定义豁免、留黄字诊断），
        /// 计价若按实际值算会给出「守规矩反而更贵」的错激励；按帽封顶 = 超帽部分不计价（也不奖励）。
        /// 唯一副作用（已登记数据债）：群体形态内置行（W05_A02a）按 0.1 计价而非 0.3。</para>
        /// </summary>
        public static float PricedThreshold(SkillDefV3 def, float threshold, SkillGovernanceLimitValues limits)
        {
            if (float.IsNaN(threshold) || float.IsInfinity(threshold) || threshold <= 0f) return 0f;
            float cap = HpThresholdCap(def, limits);
            return threshold > cap ? cap : threshold;
        }

        /// <summary>分类的中文名（诊断/红字拼装单源）。</summary>
        public static string ClassName(SkillFinisherAoEClass kind)
        {
            switch (kind)
            {
                case SkillFinisherAoEClass.Group: return "群体";
                case SkillFinisherAoEClass.Exempt: return "独特技豁免";
                default: return "单体";
            }
        }

        // ---- 读 delivery_params.splash_radius（数值解析单源在 SkillParamSyntax，禁在本文件另写一份） ----

        private const string SplashRadiusKey = "splash_radius";

        private static float DeliveryFloat(SkillDefV3 def, string key)
        {
            if (def == null || def.DeliveryParams == null) return 0f;
            string raw;
            if (!def.DeliveryParams.TryGetValue(key, out raw) || string.IsNullOrEmpty(raw)) return 0f;
            float value;
            if (!SkillParamSyntax.TryParseNumber(raw, out value)) return 0f;
            if (float.IsNaN(value) || float.IsInfinity(value)) return 0f;
            return value;
        }
    }
}
