using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // G21 削韧处决窗口（finisher_window）W3 · C3-1 片：纯规则层（零 Unity / BepInEx / Harmony）。
    //
    // 语义（设计 E:/tools/dd-backlog/forge-editor-g21-g24-design.md §1.1 / §2.2）：
    //   本技能命中「已破防」目标（原版削韧硬直，或残血）时，把伤害量乘以一个可参数化的处决倍率。
    //   窗口 = 原版硬直窗本身（**零新计时状态**，尘 2026-12-04 拍板最小案），
    //   「处决」是**条件倍率**，不是即死、不解锁载荷、不改控制时长。
    //
    // 本片职责边界（设计 §3.1 单源铁律）：
    //   ① 本文件只回答一个问题：这一次命中，处决因子取多少（multiplier 或中性 1.0f）。
    //   ② **零池聚合 / 零总乘区帽 / 零 caster 互锁** —— 折进哪个池、总帽 3.0、地板 0.2 与
    //      caster↔target 互锁**全部只在** SkillModifierRules（G18 产物，main c6ecfbf 已合入）。
    //      运行时的接法（C3-3）：combinedTargetRaw = g18TargetRaw × 本文件返回的标量因子，
    //      随后由 G18 的 target 池钳制统一收口。本文件**不调用** SkillModifierRules（源码锁钉死）。
    //   ③ 本文件唯一的数值钳制是**本字段自身的值域守卫** [MultiplierMin, MultiplierMax]，
    //      语义等价于 G18 ResolveSlotValue 对单槽值域的钳 [MultiplyMin, MultiplyMax]
    //      —— 它守的是「这个字段允许取什么值」，**不是**池聚合、**不是**总乘区帽。
    //   ④ 判定单源：残血阈值比较**只**转调 SkillGateRules.HpMatches（G39，pct 0..1 或 1..100 自适应），
    //      本文件零第二份血量公式；破防只吃宿主喂进来的布尔（宿主侧 target.IsStaggering()），
    //      本文件不认识 Unity Character / ZDO / RPC。
    //      注意**不得**改用 SkillModifierTag.LowHpMatches：那是 G18 施法者侧固定 30% 的 tag 语义
    //      （设计 §1.3 明写 G18 的 low_hp 是施法者侧），与这里「目标侧 + 可配阈值」不是一回事。
    //   ⑤ 脏值（NaN / ±Inf / ≤0）⇒ 回落中性 1.0f **并计数**，绝不把伤害静默抹成 0 / NaN
    //      （本仓方法学「解析失败禁静默全 0/NaN」）；未配置（null / Enabled=false）/ 未触发
    //      ⇒ 因子**位级** 1.0f（`x * 1.0f == x`）⇒ 505 基线 + 12 自定义定义零漂移。
    //
    // 缺省契约：null（键缺失）或 Enabled=false ⇒ 恒位级 1.0f，零消费 = 旧行为。
    // 基线零漂移：现网零定义带 finisher_window（设计 §0.1 普查），故实装不改变任何既有技能强度。
    // ============================================================================================

    /// <summary>
    /// G21 处决触发维度（wire: staggered / low_hp / either；schema 缺省 = <see cref="Staggered"/>）。
    ///
    /// 落点说明（C3-1 如实登记）：设计 §1.2 建议线名词表落 <c>SkillDefV3Wire</c>（SkillDefV3.cs），
    /// 但 C3-1 片禁碰 SkillDefV3.cs ⇒ 枚举与线名词表**先落在本文件**（全仓唯一一份）。
    /// C3-2 的 <c>SkillDefFinisherWindowV3.Trigger</c> 直接引用本枚举；若需 <c>SkillDefV3Wire.FinisherTriggerNames</c>
    /// 这个符号，**转调** <see cref="SkillFinisherRules.TriggerNames"/>，禁复制第二份词表。
    /// </summary>
    public enum SkillFinisherTrigger
    {
        /// <summary>目标处于原版削韧硬直（宿主读 <c>Character.IsStaggering()</c>）。</summary>
        Staggered = 0,
        /// <summary>目标 HP / MaxHP &lt; <c>hp_threshold</c>（G18 词表无此目标侧 tag，G21 独有）。</summary>
        LowHp = 1,
        /// <summary>以上任一成立。</summary>
        Either = 2
    }

    /// <summary>
    /// G21 处决窗口的**纯数据配置**（不可变；零 Unity 依赖，宿主从定义层搬运）。
    ///
    /// 这是 <c>finisher_window</c> 顶层键在 Core 规则层的投影：C3-2 的 <c>SkillDefFinisherWindowV3</c>
    /// 是 schema 容器（可空 + 编辑器读写），本结构体只承载**求值所需的 4 个字段**，由宿主逐命中构造一次
    /// （也可以在批级构造后复用）。两者是「容器 ↔ 规则入参」关系，不是两套配置。
    ///
    /// <see cref="Disabled"/> / <c>default</c>（Enabled=false）⇒ 求值恒中性 1.0f。
    /// </summary>
    public readonly struct SkillFinisherConfig
    {
        /// <summary>开关；false = 旧行为（零消费）。</summary>
        public readonly bool Enabled;
        /// <summary>触发维度（缺省 staggered）。</summary>
        public readonly SkillFinisherTrigger Trigger;
        /// <summary>残血阈值（比例，0..1；trigger 含 low_hp 时消费；schema 缺省 0.3）。</summary>
        public readonly float HpThreshold;
        /// <summary>处决伤害倍率（值域 [0.5, 3.0]；1.0 = 中性）。</summary>
        public readonly float Multiplier;

        public SkillFinisherConfig(bool enabled, SkillFinisherTrigger trigger, float hpThreshold, float multiplier)
        {
            Enabled = enabled;
            Trigger = trigger;
            HpThreshold = hpThreshold;
            Multiplier = multiplier;
        }

        /// <summary>缺省配置（= 键缺失 / 未启用）：求值恒位级 1.0f。</summary>
        public static SkillFinisherConfig Disabled
        {
            get
            {
                return new SkillFinisherConfig(
                    false, SkillFinisherTrigger.Staggered,
                    SkillFinisherRules.DefaultHpThreshold, SkillFinisherRules.NeutralFactor);
            }
        }
    }

    /// <summary>
    /// 一次处决求值的结果（不可变）：因子 + 触发判定 + 脏值诊断计数。
    /// 与 G18 <c>SkillModifierEvaluation</c> 同形（值 + 计数），区别是本层**没有池、没有帽**，
    /// 只有一个标量因子 —— 池/总帽由宿主折入 <c>SkillModifierRules</c> 后统一裁决。
    /// </summary>
    public readonly struct SkillFinisherEvaluation
    {
        /// <summary>处决因子：触发成立 ⇒ 消毒后的 multiplier；否则**位级** 1.0f（禁返回 0 / NaN）。</summary>
        public readonly float Factor;
        /// <summary>消毒 + 值域钳制后的 multiplier（诊断/预算用；未配置时 = 1.0f）。</summary>
        public readonly float EffectiveMultiplier;
        /// <summary>本次命中是否命中触发条件（注意：倍率恰为 1.0 时也可能为 true，但因子仍位级 1.0f）。</summary>
        public readonly bool TriggerMatched;
        /// <summary>multiplier 是脏值（NaN / ±Inf / ≤0）⇒ 已回落中性 1.0f（lint 红）。</summary>
        public readonly bool DirtyMultiplier;
        /// <summary>
        /// hp_threshold 是脏值（NaN / ±Inf / &lt;0）⇒ 只计数（lint 红），且残血分支**判不成立**
        /// （+Inf 会让「ratio &lt; ∞」恒真 ⇒ 变成无条件免费加成，方向必须保守）。
        /// 计数与 trigger 是否含 low_hp 解耦（定义层问题，同 G18 脏值计数口径）。
        /// </summary>
        public readonly bool DirtyThreshold;
        /// <summary>multiplier 是有限正值但越出 [0.5,3.0] ⇒ 已硬钳到端点（lint 黄，advisory 可保存）。</summary>
        public readonly bool MultiplierClamped;

        public SkillFinisherEvaluation(
            float factor,
            float effectiveMultiplier,
            bool triggerMatched,
            bool dirtyMultiplier,
            bool dirtyThreshold,
            bool multiplierClamped)
        {
            Factor = factor;
            EffectiveMultiplier = effectiveMultiplier;
            TriggerMatched = triggerMatched;
            DirtyMultiplier = dirtyMultiplier;
            DirtyThreshold = dirtyThreshold;
            MultiplierClamped = multiplierClamped;
        }

        /// <summary>中性结果（因子位级 1.0f）：未配置 / 未启用的唯一正确返回值。</summary>
        public static SkillFinisherEvaluation Neutral
        {
            get
            {
                return new SkillFinisherEvaluation(
                    SkillFinisherRules.NeutralFactor, SkillFinisherRules.NeutralFactor,
                    false, false, false, false);
            }
        }

        /// <summary>宿主可短路（不调 Scale）⇒ 基线零漂移。位级判据：中性因子只可能来自 1f 常量。</summary>
        public bool IsNeutral
        {
            get { return Factor == SkillFinisherRules.NeutralFactor; }
        }

        /// <summary>存在脏值槽（lint 红 `finisher_multiplier_dirty` / 阈值红）。</summary>
        public bool HasDirtyValue
        {
            get { return DirtyMultiplier || DirtyThreshold; }
        }

        /// <summary>脏值计数（multiplier + 阈值；供 lint/诊断汇总）。</summary>
        public int DirtyValueCount
        {
            get { return (DirtyMultiplier ? 1 : 0) + (DirtyThreshold ? 1 : 0); }
        }
    }

    /// <summary>
    /// G21 处决窗口纯规则（**全仓唯一的处决因子算术实现**）。
    ///
    /// 运行时（C3-3）、预算（C3-4）、lint（C3-4）、编辑器（C3-5）一律转调本类，禁第二份公式：
    /// 运行时用 <see cref="ResolveFactor"/>（逐目标命中一次），预算用 <see cref="MaxPossibleFactor"/>（数学峰值），
    /// lint/诊断用 <see cref="Evaluate"/> 的计数位；<see cref="WorstCaseFactor"/> 保留原义但**预算禁用**。
    /// </summary>
    public static class SkillFinisherRules
    {
        // ---------------- 字段值域与缺省（单源；改护栏只改这里，禁宿主另写字面量） ----------------

        /// <summary>处决倍率下限（值域守卫，非总乘区帽）。</summary>
        public const float MultiplierMin = 0.5f;
        /// <summary>处决倍率上限（值域守卫，非总乘区帽；总帽 3.0 在 G18 SkillModifierRules）。</summary>
        public const float MultiplierMax = 3f;
        /// <summary>残血阈值缺省（比例；schema 缺省同值）。</summary>
        public const float DefaultHpThreshold = 0.3f;
        /// <summary>
        /// 中性因子 = 1（IEEE 下 `x * 1.0f == x`，基线零漂移的支点）。
        /// **故意不引用** <c>SkillModifierRules.NeutralFactor</c>：本文件对 G18 零代码依赖
        /// （源码锁钉死「不含 SkillModifierRules.」），折入由宿主完成；两处同为 1f 是数学事实，不是耦合点。
        /// </summary>
        public const float NeutralFactor = 1f;

        /// <summary>触发维度线名词表（**单源**；C3-2 的 SkillDefV3Wire 若暴露同名符号请转调本表）。</summary>
        public static readonly IReadOnlyList<string> TriggerNames = new[] { "staggered", "low_hp", "either" };

        /// <summary>枚举 → 线名（未知枚举值抛 <see cref="ArgumentOutOfRangeException"/>，与 SkillDefV3Wire 同款）。</summary>
        public static string TriggerToWire(SkillFinisherTrigger trigger)
        {
            switch (trigger)
            {
                case SkillFinisherTrigger.Staggered: return "staggered";
                case SkillFinisherTrigger.LowHp: return "low_hp";
                case SkillFinisherTrigger.Either: return "either";
                default: throw new ArgumentOutOfRangeException("trigger");
            }
        }

        /// <summary>
        /// trigger 是否在闭集内（C3-4：lint 在调用 <see cref="TriggerToWire"/> 前先问这一句——
        /// 越界枚举会让 TriggerToWire 抛 ArgumentOutOfRange，手改/程序构造的定义会把 LintSingle 炸穿；
        /// 与 G18 <c>SkillModifierRules.ResolveSlotValue(...).KnownOp</c> 的守卫同款）。
        /// </summary>
        public static bool IsKnownTrigger(SkillFinisherTrigger trigger)
        {
            return trigger == SkillFinisherTrigger.Staggered
                || trigger == SkillFinisherTrigger.LowHp
                || trigger == SkillFinisherTrigger.Either;
        }

        /// <summary>线名 → 枚举（去首尾空白 + 小写；未知/空 ⇒ false 且给出缺省 <see cref="SkillFinisherTrigger.Staggered"/>）。</summary>
        public static bool TryParseTrigger(string wire, out SkillFinisherTrigger trigger)
        {
            trigger = SkillFinisherTrigger.Staggered;
            if (wire == null) return false;
            switch (wire.Trim().ToLowerInvariant())
            {
                case "staggered": trigger = SkillFinisherTrigger.Staggered; return true;
                case "low_hp": trigger = SkillFinisherTrigger.LowHp; return true;
                case "either": trigger = SkillFinisherTrigger.Either; return true;
                default: return false;
            }
        }

        /// <summary>
        /// 逐命中求值（运行时主入口，C3-3 逐目标调用）：只算「这一次命中的处决因子」。
        ///
        /// <paramref name="config"/> = null（键缺失）或 Enabled=false ⇒ <see cref="SkillFinisherEvaluation.Neutral"/>（位级 1.0f）；
        /// 否则按 trigger 判目标态：staggered 吃布尔、low_hp 转调 <see cref="SkillGateRules.HpMatches"/>、either 取或。
        ///
        /// <b>性能/正确性口径</b>：trigger 不含 low_hp 时**不**调用 HpMatches（零多余判定）；
        /// 目标血量不可用（NaN/±Inf、MaxHP ≤ 0、HP &lt; 0）时 low_hp 判**不成立**并回落中性
        /// —— 与 HpMatches「max ≤ 0 ⇒ 放行」的门语义故意不同：门的放行是「允许施放」，
        /// 乘区的放行会变成**无条件免费加成**，方向相反，故此处先做输入有效性守卫（非公式，阈值比较仍单源）。
        /// </summary>
        public static SkillFinisherEvaluation Evaluate(
            SkillFinisherConfig? config,
            bool targetStaggered,
            float targetHp,
            float targetMaxHp)
        {
            if (config == null || !config.Value.Enabled) return SkillFinisherEvaluation.Neutral;

            SkillFinisherConfig cfg = config.Value;

            bool dirtyMultiplier;
            bool clampedMultiplier;
            float multiplier = SanitizeMultiplier(cfg.Multiplier, out dirtyMultiplier, out clampedMultiplier);

            // 阈值三态：非有限 ⇒ 脏值且**不可用于比较**（NaN 比较恒 false 尚可，+Inf 会恒真 ⇒ 免费加成）；
            // 负值 ⇒ 脏值但比较天然恒 false。计数与 trigger 解耦（定义层问题，同 G18 脏值计数口径）。
            bool thresholdFinite = !float.IsNaN(cfg.HpThreshold) && !float.IsInfinity(cfg.HpThreshold);
            bool dirtyThreshold = !thresholdFinite || cfg.HpThreshold < 0f;

            bool lowHp = false;
            if (TriggerNeedsHp(cfg.Trigger) && thresholdFinite && IsUsableHp(targetHp, targetMaxHp))
            {
                lowHp = SkillGateRules.HpMatches("lt", cfg.HpThreshold, targetHp, targetMaxHp);
            }

            bool matched;
            switch (cfg.Trigger)
            {
                case SkillFinisherTrigger.LowHp:
                    matched = lowHp;
                    break;
                case SkillFinisherTrigger.Either:
                    matched = targetStaggered || lowHp;
                    break;
                default:
                    // Staggered = schema 缺省；越界枚举值按缺省处理（lint 红由 C3-4 的 CheckEnumValue 兜底）。
                    matched = targetStaggered;
                    break;
            }

            return new SkillFinisherEvaluation(
                matched ? multiplier : NeutralFactor,
                multiplier,
                matched,
                dirtyMultiplier,
                dirtyThreshold,
                clampedMultiplier);
        }

        /// <summary>只要标量因子（宿主/测试便捷入口；与 <see cref="Evaluate"/> 同一实现，禁另写一份）。</summary>
        public static float ResolveFactor(
            SkillFinisherConfig? config,
            bool targetStaggered,
            float targetHp,
            float targetMaxHp)
        {
            return Evaluate(config, targetStaggered, targetHp, targetMaxHp).Factor;
        }

        /// <summary>
        /// 预算用最坏乘区（设计 §4.2 原义：「假设 trigger 成立」，纯由 multiplier 决定，
        /// 不读运行时目标态 ⇒ 预算保持纯 Core 确定性）。未配置 / Enabled=false ⇒ **位级** 1.0f；
        /// 脏 multiplier ⇒ 1.0f（与运行时同一条消毒路径，禁第二份口径）。
        ///
        /// <b>非数学峰值，预算禁用（C3-4 监工裁定）</b>：multiplier &lt; 1 的处决是**减益**，trigger **不成立**时
        /// 伤害反而更高，故本函数的「trigger 视为成立」在 &lt;1 分支**低于**真实峰值（× 0.5 触发反而降伤）。
        /// 预算必须用 <see cref="MaxPossibleFactor"/>（只计放大方向 = 数学上界，与 G18 同哲学）；
        /// 本函数保留原义，仅供「假设触发成立」的诊断/文案/测试对账，**不得**再被预算消费。
        /// </summary>
        public static float WorstCaseFactor(SkillFinisherConfig? config)
        {
            if (config == null || !config.Value.Enabled) return NeutralFactor;

            bool dirty;
            bool clamped;
            return SanitizeMultiplier(config.Value.Multiplier, out dirty, out clamped);
        }

        /// <summary>
        /// 预算用**数学峰值**乘区（C3-4 监工裁定，与 G18 <c>SkillModifierRules.MaxPossibleFactor</c> 同哲学）：
        ///   multiplier ≥ 1 ⇒ 消毒 + 值域钳制后的倍率（落在 [1, 3]）；
        ///   multiplier &lt; 1 ⇒ <see cref="NeutralFactor"/>（减益在「触发不成立」时伤害才是峰值 1.0f）；
        ///   未配置 / Enabled=false / 脏 multiplier（NaN/±Inf/≤0，消毒后回落 1.0f）⇒ 位级 1.0f。
        ///
        /// 只在 [0.5, 3.0] 字段值域内钳制（沿用 <see cref="SanitizeMultiplier"/> 单源），
        /// **不**做池聚合/总帽（那是 G18 的活；预算的总帽由 <c>SkillModifierRules.MaxPossibleFactor</c> 收口）。
        /// 位级支点：未配置 ⇒ 恰好 1.0f ⇒ `x * 1.0f == x` ⇒ 505 基线预算分逐位不变。
        /// </summary>
        public static float MaxPossibleFactor(SkillFinisherConfig? config)
        {
            if (config == null || !config.Value.Enabled) return NeutralFactor;

            bool dirty;
            bool clamped;
            float multiplier = SanitizeMultiplier(config.Value.Multiplier, out dirty, out clamped);
            // 钳制后必落在 [MultiplierMin, MultiplierMax]；<1 的一侧是减益方向，数学峰值取中性。
            return multiplier >= NeutralFactor ? multiplier : NeutralFactor;
        }

        // ---------------- P2-3 斩杀（finisher_window.execute；宿主/lint 共用同一份判据） ----------------

        // 即死的最低代价地板（author 声明的 finisher_window.cost；未付够价 ⇒ lint 红 finisher_execute_cost_low）。
        // 不下推公式：即死没有上界，任何「公式」都是拍脑袋 ⇒ 用声明 + 地板校验是唯一可解释口径。
        public const float ExecuteMinCost = 15f;

        // 致死额倍率：当前 HP × 本值（穿透护盾/抗性后仍必死；不是「再吃一次乘区」）。
        public const float LethalDamageFactor = 50f;

        // 免疫口径：Boss / 精英 / 玩家一律不斩（回落乘率）。玩家豁免顺带保证 death_ward 永不被斩杀绕过。
        public static bool IsExecuteImmune(bool isBoss, bool isElite, bool isPlayer)
        {
            return isBoss || isElite || isPlayer;
        }

        // 是否走即死分支：必须同时「数据声明 execute」+「本次求值命中触发条件」（禁宽松：残血阈值不成立即不斩）。
        public static bool ShouldExecute(bool executeFlag, bool triggerMatched)
        {
            return executeFlag && triggerMatched;
        }

        // 致死额 = 当前 HP × factor。脏输入（NaN/±Inf/≤0/溢出）一律 0 ⇒ 调用方按「不斩杀」处理
        // （方向保守：宁可退回乘率，也不发 0 伤或 Infinity 给原版伤害链）。
        public static float LethalDamage(float targetHealth, float lethalFactor)
        {
            if (float.IsNaN(targetHealth) || float.IsInfinity(targetHealth) || targetHealth <= 0f) return 0f;
            if (float.IsNaN(lethalFactor) || float.IsInfinity(lethalFactor) || lethalFactor <= 0f) return 0f;
            float lethal = targetHealth * lethalFactor;
            if (float.IsNaN(lethal) || float.IsInfinity(lethal) || lethal <= 0f) return 0f;
            return lethal;
        }

        // ============================================================================================
        // 内部实现
        // ============================================================================================

        /// <summary>
        /// multiplier 消毒 + 值域守卫（单源，运行时/预算共用）：
        /// ① NaN / ±Inf / ≤0 ⇒ 中性 1.0f + <c>dirty=true</c>（lint 红，绝不产 0/NaN 伤害）；
        /// ② 有限正值越出 [<see cref="MultiplierMin"/>, <see cref="MultiplierMax"/>] ⇒ 硬钳到端点 +
        ///    <c>clamped=true</c>（lint 黄）。钳的是**字段值域**，不是池/总帽（见文件头 ③）。
        /// </summary>
        private static float SanitizeMultiplier(float value, out bool dirty, out bool clamped)
        {
            dirty = false;
            clamped = false;

            if (float.IsNaN(value) || float.IsInfinity(value) || value <= 0f)
            {
                dirty = true;
                return NeutralFactor;
            }

            if (value < MultiplierMin)
            {
                clamped = true;
                return MultiplierMin;
            }

            if (value > MultiplierMax)
            {
                clamped = true;
                return MultiplierMax;
            }

            return value;
        }

        /// <summary>该触发维度是否需要看目标血量（staggered 不看 ⇒ 零多余 HpMatches 调用）。</summary>
        private static bool TriggerNeedsHp(SkillFinisherTrigger trigger)
        {
            return trigger == SkillFinisherTrigger.LowHp || trigger == SkillFinisherTrigger.Either;
        }

        /// <summary>
        /// 目标血量输入有效性守卫（**不是**判定公式）：有限且 MaxHP &gt; 0、HP ≥ 0 才允许喂给 HpMatches。
        /// 不可用时 low_hp 一律判不成立（乘区方向必须保守，见 <see cref="Evaluate"/> 注释）。
        /// </summary>
        private static bool IsUsableHp(float hp, float maxHp)
        {
            if (float.IsNaN(hp) || float.IsInfinity(hp) || hp < 0f) return false;
            if (float.IsNaN(maxHp) || float.IsInfinity(maxHp) || maxHp <= 0f) return false;
            return true;
        }
    }
}
