using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // P2 小机制片 B ②：**开关期处决窗口**（toggle × finisher_window）—— 纯核心层。
    //
    // 要解决的问题（规格原文）：「finisher_window 是定义级常开字段、无开关态」。P2-3 落地的
    // `finisher_window.execute`（低于阈值即死）只在**技能自己那一发**的载荷结算里读（施放期计划快照），
    // 于是「斩马·开关型」这种「开着就一直带斩杀、关掉就停」的写法在库里表达不出来
    // （W05_A02a 此前只能挂一条**零消费者**的惰性旗标 `w05_execute_low_hp` 占位）。
    //
    // 本层的语义（**一条通用规则，不是给某个 id 打补丁**）：
    //   `toggle.enabled = true` 且 `finisher_window.enabled = true` 的定义 ⇒ 该处决窗口**只在开关态期间生效**；
    //   开关关掉 / 魂力打空 / 死亡 / 换魂 / 退世界（既有 G45 六条失效路径）⇒ 窗口同步失效，零额外清场代码。
    //   非开关技（toggle 缺失/关）的定义 ⇒ 本层零消费，finisher_window 仍是 P2-3 的施放期口径（逐位旧行为）。
    //
    // 分工（与 G21/P2-3 单源铁律一致）：
    //   · 触发/倍率/阈值/致伤倍率**全部转调** <see cref="SkillFinisherRules"/>（Evaluate / ShouldExecute /
    //     LethalDamage / IsExecuteImmune）—— 本层零第二份血量公式、零第二份消毒；
    //   · 开关活性**转调** <see cref="SkillToggleRuntime"/>（账本唯一权威）—— 本层不存任何计时/剩余秒；
    //   · 免疫口径（Boss / 精英 / 玩家）由宿主喂三个布尔（Core 不认识 Unity；与 P2-3 同一条
    //     <see cref="SkillFinisherRules.IsExecuteImmune"/>）。
    //
    // 旁表（<see cref="SkillToggleFinisherRegistry"/>）：加载期从**池接受面**全量重建（与变体/空放/段/赋能/
    // 关闭载荷五张旁表同批同口径），skillId → <see cref="SkillFinisherConfig"/>；定义重载即刻作废，
    // 已开着的开关态不会攥着旧窗口继续斩杀（查表 miss ⇒ 中性）。
    //
    // 缺省契约：无 toggle 定义 / 无 finisher_window / 无活跃开关 ⇒ 命中决策 `Active=false` ⇒ 宿主零改动
    // （位级旧行为）。现网唯一登记成员 = W05_A02a（斩马·开关型）。
    // ============================================================================================

    /// <summary>
    /// 一次「开关期处决」判定结果（不可变；宿主只读）。
    /// <see cref="Active"/> = false 时其余字段无意义（倍率中性 1、不斩杀、SkillId 空）。
    /// </summary>
    public readonly struct SkillToggleFinisherHit
    {
        /// <summary>是否有开关期处决窗口参与了本发判定（含「触发了但倍率恰为 1」）。</summary>
        public readonly bool Active;
        /// <summary>本发是否应走即死分支（还要过宿主侧免疫闸：Boss/精英/玩家不斩）。</summary>
        public readonly bool Execute;
        /// <summary>处决倍率（无触发 ⇒ 1.0f，中性）。</summary>
        public readonly float Factor;
        /// <summary>命中的那条开关技 id（诊断/日志用；未命中 ⇒ ""）。</summary>
        public readonly string SkillId;

        public SkillToggleFinisherHit(bool active, bool execute, float factor, string skillId)
        {
            Active = active;
            Execute = execute;
            Factor = factor;
            SkillId = skillId ?? "";
        }

        /// <summary>中性（无开关期处决窗口生效）：宿主应原样放行这一发。</summary>
        public static SkillToggleFinisherHit None
        {
            get { return new SkillToggleFinisherHit(false, false, SkillFinisherRules.NeutralFactor, ""); }
        }
    }

    /// <summary>
    /// 一条开关期处决窗口的**旁表条目**：处决求值入参 + 是否声明即死。
    /// 为何不把 <c>Execute</c> 塞进 <see cref="SkillFinisherConfig"/>：那个结构体的定位是
    /// 「G21 求值所需的 4 个字段」（C3-1 冻结面，P2-3 也按同形读），Execute 在 P2-3 里同样是从**定义层**读
    /// （`SkillPayloadExecutor.ExecuteDeclared`）—— 本结构只是把同一个读点搬到加载期，不另造语义。
    /// </summary>
    public readonly struct SkillToggleFinisherWindow
    {
        /// <summary>处决求值入参（倍率/阈值/触发维；Cost 不进运行时，与 P2-3 同一条）。</summary>
        public readonly SkillFinisherConfig Config;
        /// <summary>定义是否声明「低于阈值即死」（<c>finisher_window.execute</c>，加载期快照）。</summary>
        public readonly bool Execute;

        /// <summary>
        /// 处决线治理分类快照（数值配置批 a2 · spec §20 E1）：载入期 <see cref="SkillFinisherGovernanceRules.Classify"/> 算一次，
        /// 施放期 <see cref="SkillToggleFinisherRules.Evaluate"/> 拿它取当前 cfg 帽重钳阈值——
        /// 房主中途抬/降帽时已开启的开关态也立即可见（不攥载入期的旧帽）。
        /// </summary>
        public readonly SkillFinisherAoEClass Kind;

        public SkillToggleFinisherWindow(SkillFinisherConfig config, bool execute)
            : this(config, execute, SkillFinisherAoEClass.Single)
        {
        }

        public SkillToggleFinisherWindow(SkillFinisherConfig config, bool execute, SkillFinisherAoEClass kind)
        {
            Config = config;
            Execute = execute;
            Kind = kind;
        }
    }

    /// <summary>
    /// 开关期处决窗口旁表：skillId → <see cref="SkillToggleFinisherWindow"/>（只收 toggle ∧ finisher 都启用的定义）。
    /// 加载期全量重建；查询零分配（宿主命中热路径）。
    /// </summary>
    public static class SkillToggleFinisherRegistry
    {
        private static readonly Dictionary<string, SkillToggleFinisherWindow> s_configs =
            new Dictionary<string, SkillToggleFinisherWindow>(StringComparer.Ordinal);

        /// <summary>在册条数（审计/测试）。</summary>
        public static int Count { get { return s_configs.Count; } }

        /// <summary>全清（定义库空/重载失败回落路径用；与其它加载期旁表同链）。</summary>
        public static void Clear()
        {
            s_configs.Clear();
        }

        /// <summary>按 skillId 查开关期处决窗口（未登记 ⇒ false = 本层零消费）。</summary>
        public static bool TryGet(string skillId, out SkillToggleFinisherWindow window)
        {
            window = default(SkillToggleFinisherWindow);
            if (string.IsNullOrEmpty(skillId)) return false;
            return s_configs.TryGetValue(skillId, out window);
        }

        /// <summary>
        /// 加载期全量重建（先清后装）。只收三类同时成立的定义：
        /// ① **载体是开关态**：`toggle` 存在且 `enabled=true`（v3 真 toggle）**或** `delivery=persistent_zone`
        ///    （v4 的 zone 载体：B15 toggle 不重建，开关期由 zone 层承载 —— 四审 B20 拍死的并集接受面
        ///    (toggle∧finisher)∨(finisher∧zone)）；
        /// ② `finisher_window` 存在且 `enabled=true`（处决窗口开着）；
        /// ③ 在 <paramref name="acceptedSkillIds"/> 里（池接受面；null = 不过滤，xUnit 直测用）。
        /// 重复 id 保留第一条（与抽签池/其余旁表同一口径）。返回登记条数。
        /// <para>为何必须取并集：v4 里 toggle 层不再重建 ⇒ 只认 toggle 会让斩马（W05_A02a zone 投送）
        /// 掉登记（B15 过渡期已登记的回归）；而只认 zone 会让 v3 用户库的真 toggle 窗口失效。</para>
        /// </summary>
        public static int Register(
            IEnumerable<SkillDefV3> defs,
            ICollection<string> diagnostics,
            ICollection<string> acceptedSkillIds = null)
        {
            s_configs.Clear();
            if (defs == null) return 0;

            int applied = 0;
            var processed = new HashSet<string>(StringComparer.Ordinal);
            foreach (SkillDefV3 def in defs)
            {
                if (def == null || string.IsNullOrEmpty(def.SkillId)) continue;
                SkillDefToggleV3 toggle = def.Toggle;
                bool toggleCarrier = toggle != null && toggle.Enabled;              // v3 真开关
                bool zoneCarrier = def.Delivery == SkillDelivery.PersistentZone;    // v4 zone 载体（开关期）
                if (!toggleCarrier && !zoneCarrier) continue;                      // 两种载体都没有：本层零消费
                SkillDefFinisherWindowV3 window = def.FinisherWindow;
                if (window == null || !window.Enabled) continue;          // 窗口没开：一条都不登记
                if (acceptedSkillIds != null && !acceptedSkillIds.Contains(def.SkillId)) continue;

                if (!processed.Add(def.SkillId))
                {
                    if (diagnostics != null)
                    {
                        diagnostics.Add("开关期处决窗口[" + def.SkillId + "]：同批重复定义，只收第一条（与抽签池同口径）");
                    }
                    continue;
                }

                s_configs[def.SkillId] = new SkillToggleFinisherWindow(
                    new SkillFinisherConfig(window.Enabled, window.Trigger, window.HpThreshold, window.Multiplier),
                    window.Execute,
                    // 数值配置批 a2（spec §20 E1）：分类快照（单/群/豁免）——载入期算一次，施放期重钳用
                    SkillFinisherGovernanceRules.Classify(def));
                applied++;
            }
            return applied;
        }
    }

    /// <summary>
    /// 开关期处决的**纯决策层**：把「活跃开关快照 + 目标血量/硬直」折算成一次
    /// <see cref="SkillToggleFinisherHit"/>。零状态、零时间源、零 Unity。
    /// </summary>
    public static class SkillToggleFinisherRules
    {
        // 命中热路径的复用缓冲（主线程单发；每次查询先清空）。
        private static readonly List<SkillToggleSnapshot> s_activeScratch =
            new List<SkillToggleSnapshot>(SkillToggleRuntime.MaxStatesPerOwner);

        /// <summary>
        /// 宿主入口（唯一）：查该玩家活跃开关 → 逐条查旁表 → 返回最强一档的处决判定。
        /// 多条同时开且都触发时取**倍率最高**的一条（不叠乘：与 P2-3「处决因子折进 G18 目标池」不同，
        /// 开关期处决是**攻击侧**判定，叠乘会让两个开关变平方收益，明显不是作者的意图）。
        /// </summary>
        public static SkillToggleFinisherHit EvaluateForOwner(
            int ownerId,
            float now,
            float targetHealth,
            float targetMaxHealth,
            bool targetStaggering)
        {
            if (SkillToggleRuntime.Count == 0) return SkillToggleFinisherHit.None;
            int active = SkillToggleRuntime.SnapshotActive(ownerId, s_activeScratch, now);
            if (active <= 0) return SkillToggleFinisherHit.None;
            SkillToggleFinisherHit hit = Evaluate(s_activeScratch, targetHealth, targetMaxHealth, targetStaggering);
            s_activeScratch.Clear();
            return hit;
        }

        /// <summary>
        /// 纯决策（可 xUnit 直测）：对每条活跃开关查旁表；未登记 ⇒ 跳过；触发成立 ⇒ 与当前最优比较
        /// （倍率高者胜，同倍率取快照序靠前者 ⇒ 确定性）。
        /// **不判免疫**：Boss/精英/玩家三布尔在宿主侧，宿主用同一条
        /// <see cref="SkillFinisherRules.IsExecuteImmune"/> 收口（本层只回答「数据上该不该斩」）。
        /// <para>数值配置批 a2（spec §20 E1）：旁表里存的是**定义值**（加载期快照），进评估前用当前 cfg 帽
        /// 重钳阈值 → <see cref="SkillGovernanceRuntimeClamp.HpThreshold"/>（与 P2-3 施放期同一钳层、
        /// 同一分类口径）。房主改帽后已开启的开关态也立即按新帽生效。</para>
        /// </summary>
        public static SkillToggleFinisherHit Evaluate(
            IReadOnlyList<SkillToggleSnapshot> active,
            float targetHealth,
            float targetMaxHealth,
            bool targetStaggering)
        {
            SkillToggleFinisherHit best = SkillToggleFinisherHit.None;
            if (active == null) return best;

            for (int i = 0; i < active.Count; i++)
            {
                SkillToggleFinisherWindow window;
                if (!SkillToggleFinisherRegistry.TryGet(active[i].SkillId, out window)) continue;

                SkillFinisherConfig config = window.Config;
                float threshold = SkillGovernanceRuntimeClamp.HpThreshold(
                    config.HpThreshold, window.Kind, SkillGovernanceRules.RuntimeLimits);
                SkillFinisherConfig gated = threshold == config.HpThreshold
                    ? config
                    : new SkillFinisherConfig(config.Enabled, config.Trigger, threshold, config.Multiplier);

                SkillFinisherEvaluation eval = SkillFinisherRules.Evaluate(
                    gated, targetStaggering, targetHealth, targetMaxHealth);
                if (!eval.TriggerMatched) continue;   // 没触发（阈值不成立/脏输入）= 本条不参与

                float factor = eval.IsNeutral ? SkillFinisherRules.NeutralFactor : eval.Factor;
                if (best.Active && factor <= best.Factor) continue;

                // Execute 只在「数据声明了 execute」时置真（ShouldExecute 单源：声明 ∧ 触发）；
                // 免疫闸留给宿主 —— 与 P2-3 的调用形态逐字对齐。
                best = new SkillToggleFinisherHit(
                    true,
                    SkillFinisherRules.ShouldExecute(window.Execute, eval.TriggerMatched),
                    factor,
                    active[i].SkillId);
            }
            return best;
        }
    }
}
