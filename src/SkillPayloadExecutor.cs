using System;
using System.Collections.Generic;
using UnityEngine;

namespace DouluoDalu
{
    /// <summary>
    /// M8-11：运行时注册覆盖层（**不是** CSRead 路径）。
    ///
    /// 语义参数的正规来源是 <see cref="PayloadPlan.RawParams"/>（编译期从效果块原文承接），
    /// 本类只保留 <see cref="Register"/> 供 12/13 单在「运行时注册自定义魂技、行数据不落 CSV」的路径上
    /// 显式注入效果块参数表。**已删除「按技能 id 回读技能表」的生产路径**：
    /// 那条路径让编辑器直构的 Payloads（不进 CSV 的自定义技能）六键静默失效（闸门 19856 阻断）。
    /// 未注册 = 直接用 plan.RawParams；都不命中 = 旧行为（<see cref="PayloadSemantics.Default"/>）。
    /// </summary>
    internal static class SkillPayloadParamSource
    {
        private static readonly Dictionary<string, List<SkillParamMap>> s_bySkill =
            new Dictionary<string, List<SkillParamMap>>(StringComparer.OrdinalIgnoreCase);

        /// <summary>注册一张技能的全部效果块参数表（序号 = payloads 顺序）；显式覆盖层，换注册即失效缓存。</summary>
        public static void Register(string skillId, IList<SkillParamMap> payloadParams)
        {
            if (string.IsNullOrEmpty(skillId) || payloadParams == null) return;
            var list = new List<SkillParamMap>(payloadParams.Count);
            for (int i = 0; i < payloadParams.Count; i++) list.Add(payloadParams[i] ?? SkillParamMap.Empty);
            s_bySkill[skillId.Trim()] = list;
            PayloadSemanticsCache.Clear();
        }

        /// <summary>取显式注册的第 <paramref name="index"/> 个效果块参数表；未注册返回 null（调用端回落 plan.RawParams）。</summary>
        public static SkillParamMap GetRegistered(string skillId, int index)
        {
            if (string.IsNullOrEmpty(skillId) || index < 0) return null;
            List<SkillParamMap> list;
            if (s_bySkill.TryGetValue(skillId.Trim(), out list) && list != null && index < list.Count)
            {
                return list[index];
            }
            return null;
        }

        /// <summary>清空注册覆盖层（换世界/重编译时调用）。</summary>
        public static void Clear()
        {
            s_bySkill.Clear();
            PayloadSemanticsCache.Clear();
        }
    }

    /// <summary>
    /// M8-11：一个效果块语义参数的解析缓存。**数据源是 <see cref="PayloadPlan.RawParams"/>**（每效果块），
    /// 不再是按技能 id 的全局表 —— 因此编辑器直构的自定义技能与 CSV 技能走同一条路。
    /// 缓存带源引用比对：同一 (技能, 序号) 的 RawParams 变了（改参数/重编译）自动重解析；
    /// 另有 <see cref="Clear"/> 供换世界/换 definition 时显式失效。
    /// 解析失败一律记日志并退回 <see cref="PayloadSemantics.Default"/>（= 旧行为）。
    /// </summary>
    internal static class PayloadSemanticsCache
    {
        private sealed class Entry
        {
            public SkillParamMap Source;
            public PayloadSemantics Semantics;
        }

        private static readonly Dictionary<string, Entry> s_cache =
            new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);

        /// <summary>按「技能 id + 效果块序号 + 该块原文」取语义；原文换了就重解析。</summary>
        public static PayloadSemantics Get(string skillId, int index, SkillParamMap planRawParams)
        {
            SkillParamMap source = SkillPayloadParamSource.GetRegistered(skillId, index) ?? planRawParams ?? SkillParamMap.Empty;

            string key = (string.IsNullOrEmpty(skillId) ? "" : skillId.Trim())
                + "#" + index.ToString(System.Globalization.CultureInfo.InvariantCulture);
            Entry cached;
            if (s_cache.TryGetValue(key, out cached) && cached != null && ReferenceEquals(cached.Source, source))
            {
                return cached.Semantics;
            }

            PayloadSemantics sem;
            string error;
            if (!PayloadSemantics.TryParse(source, out sem, out error))
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[PayloadSemantics] " + skillId + " payload #" + index + ": " + error);
                }
                sem = PayloadSemantics.Default;
            }

            s_cache[key] = new Entry { Source = source, Semantics = sem };
            return sem;
        }

        /// <summary>失效入口（换世界 / 重编译 / 重新注册定义时调用）。</summary>
        public static void Clear()
        {
            s_cache.Clear();
        }

        /// <summary>当前缓存条目数（自检/性能预算用）。</summary>
        public static int Count { get { return s_cache.Count; } }
    }

    /// <summary>
    /// 10 种 <see cref="SkillPayloadKind"/> 效果负载的宿主执行器。
    /// 全部伤害均经 <see cref="SkillHitScope.Enter"/> + <see cref="CombatDamageApplier"/> +
    /// <see cref="CombatDamageApplier.ApplyElementStatus"/> 唯一核心管道。
    /// </summary>
    public static class SkillPayloadExecutor
    {
        /// <summary>
        /// M8-11 refine#4：效果块语义缓存失效入口（换世界 / 重新注册定义 / 编辑器改完参数后调用）。
        /// 缓存本身已做「原文引用比对」自失效，这里是显式兜底，防长会话里旧定义残留。
        /// </summary>
        public static void ClearSemanticsCache()
        {
            PayloadSemanticsCache.Clear();
            // M8-09：实体面参数包缓存与语义缓存同一失效点（编辑器重编/换定义/换世界三处都走这里）
            SkillEntityParamsCache.Clear();
            // melee-empower-qi S2：launch_projectile 的**子伤害计划缓存**同一失效点（S5a 恢复运行期，spec §3.1.4）
            SkillLaunchProjectileRuntime.ClearCache();
        }

        /// <summary>
        /// 按计划执行效果块。
        /// <para>
        /// <b><paramref name="damageOnly"/></b>（m16 S08 起）：只执行 <see cref="SkillPayloadKind.Damage"/> 块，
        /// 其余（dot / 眩晕 / 嘲讽 / buff …）一律跳过。给「机制位借用 CSV 行只想要伤害」的场景用
        /// （原版那些招本身没有任何状态效果，整行执行 = 白送控制，三审 G1）。缺省 false ⇒ 既有调用点零变化。
        /// </para>
        /// </summary>
        public static int ExecutePayloads(
            SkillExecutionContext ctx,
            IReadOnlyList<Character> targets,
            Vector3 impactCenter,
            float damageScaleMultiplier = 1f,
            bool skipDirectDamageForReactive = false,
            bool skipAllyDamageShare = false,
            bool skipBreakTerrain = false,
            bool damageOnly = false,
            // 片 4c-1（Q11/A8）：持续区域三时机分派。缺省 <see cref="SkillPayloadTimingPhase.All"/> = 不过滤
            // （既有全部调用点逐字节零变化：它们本来就没有「每跳」概念）。只有 DdPersistentZone 传
            // OnCast / PerTick / OnEnd 三个具体阶段。判据单源 <see cref="SkillZoneTimingRules.ShouldRun"/>。
            SkillPayloadTimingPhase timing = SkillPayloadTimingPhase.All)
        {
            if (ctx == null || ctx.Caster == null || ctx.Soul == null || ctx.Plan == null) return 0;

            // melee-empower-qi S3 限流作用域裁决（spec §3.1.7）：`SkillExecutionContext.LaunchesThisHit` 的
            // 清零点**不在这里**——赋能命中钩子每次 Postfix 在钩子入口清零一次，一次命中携带的多条 launch
            // 赋能**共享**同一计数（总帽 4，而不是每条各 4）。通用语境（无「命中事件」概念）由
            // SkillLaunchProjectileRuntime 在非载体计划时按 launch 块重置（否则引导类技能会跨脉冲累计到永久停发）。
            // 既有调用点零行为变更：该字段只增不减也只被 launch 块读，缺省 0。

            int affected = 0;
            IReadOnlyList<PayloadPlan> payloads = ctx.Plan.Payloads;
            if (payloads == null || payloads.Count == 0) return 0;

            // G18 改造槽（W3-2）：施法者/环境乘区**每执行批评估一次**（设计 §6.2 #3，payload 循环之前）。
            // 空 modifiers ⇒ 位级 1.0f 且不读任何组件（零开销短路）⇒ payloadScale 尾部乘 1.0f 位级不变，
            // 基线 505 行 + 12 自定义定义零漂移（设计 §6.3）。引导脉冲每脉冲重进本函数 ⇒ channeling 自然刷新。
            // legacy 退役批·R2：G18 改造槽机制删除 ⇒ 乘区恒中性 1.0（空表缺省行为，逐位不变）。
            ctx.CasterModifierFactor = 1f;

            // P2-5（p2-wave-spec §4.3-5 / T5）：本发**目标减益快照**。
            // 时机是硬约束：必须在**第一个效果块之前**取 —— 同一发里若既有 `apply_debuff:slow` 又有带
            // `condition{target_debuff}` 的块，快照靠后就会让本发自己刚挂上的减速满足它自己的条件
            // （顺序依赖的伪行为，变异 M5-2 实测就是这个）。
            // 只在本发真有 target_debuff 块时才建（515 条内置库今天零带条件 ⇒ 纯旧路径、零分配、零行为变化）。
            Dictionary<Character, TargetDebuffState> conditionSnapshot = null;
            if (targets != null && targets.Count > 0 && HasGatedPayload(payloads))
            {
                conditionSnapshot = new Dictionary<Character, TargetDebuffState>(targets.Count);
                for (int t = 0; t < targets.Count; t++)
                {
                    Character tc = targets[t];
                    if (tc == null || conditionSnapshot.ContainsKey(tc)) continue;
                    conditionSnapshot[tc] = DdEnemyDebuffs.Snapshot(tc);
                }
            }

            for (int i = 0; i < payloads.Count; i++)
            {
                PayloadPlan p = payloads[i];
                if (p == null) continue;
                // M8-11：本效果块的 mark 语义（缺省 = 旧行为，零变化）
                PayloadSemantics sem = PayloadSemanticsCache.Get(ctx.Plan.SkillId, i, p.RawParams);
                // 片 4c-1（Q11/A8/B-new-1）：块级时机分派。
                // 缺省 phase=All 时本判据恒真（既有调用点零变化）；持续区域按 Spawn/Tick/OnEnd 三个阶段各跑一次，
                // **缺键态 timing 只在 PerTick 阶段执行**（= A8 保的旧行为「未声明 = 每跳全量」）：
                // 缺键 ≠ 显式 on_cast（B-new-1），误归一会让 W01_A05a/W03_A08a/W06_A06a/W11_A04a/W19_A05a/W21_A08a
                // 这 6 行 7 块从「每跳」静默变成「施放一次」。
                if (!SkillZoneTimingRules.ShouldRun(p.Timing, timing)) continue;

                // m16 S08（三审闸门 G1）：**只消费伤害块**的调用模式。
                // 为什么需要：机制位借用 CSV 行时只想要那一行的 damage 块（几何/演出/控制都被机制档取代），
                // 但整行执行会把 stun / taunt / dot 等副效果一并送出 —— 原版那几招（双横扫/拳震/旋风）
                // **没有任何状态效果**，白送控制是行为 bug（三审 G1）。
                // 为什么用开关而不是重建一份「只有 damage 的计划」：开关仍在同一条载荷管线里执行，
                // 暴击/抗性/护盾/RPC_Damage 全部原版口径不变（重建计划会绕过缓存与语义解析）。
                // 缺省 false = 既有调用点逐字节零变化。
                if (damageOnly && p.Kind != SkillPayloadKind.Damage) continue;

                // M8-10 引导矩阵：效果块级 `scaleByChannel` 曲线（横坐标 = ctx.ChannelSeconds，引导外恒 0）
                // 未配置曲线/非引导 ⇒ 倍数 1 ⇒ 与旧行为逐字节一致；挂到伤害类效果块的倍率上。
                float channelMul = SkillChannelMatrixRules.PayloadScale(ctx.Plan.Extras, i, ctx.ChannelSeconds);
                // G18 改造槽：施法者乘区折入 payloadScale **尾部**（设计 §6.2 #4；只乘法、不新增总钳；
                // factor 恒 1.0f 时 IEEE `x * 1.0f == x` ⇒ 基线逐位相等）。
                float payloadScale = damageScaleMultiplier * channelMul * ctx.CasterModifierFactor;

                // P2-5（规格 §4.3-5 / m6②）：条件的**唯一过滤点**——在 case 级先把 targets 过滤成一份子列表
                // 再传进去（语义等价：条件本来就是逐目标），Execute* 七个内部循环与早退一律不改。
                // 为何不放在循环头：那是整发一刀切，A 中 B 不中会跑错（M5-1 变异的形态）。
                // 无条件 / 非 target_debuff ⇒ 原引用返回，旧行为逐字节不变。
                // 已知限制（如实登记）：不收 targets 的块（break_terrain / set_cooldown_or_flag / summon /
                // launch_projectile / damage_redirect）不经过滤点，条件写在它们上面不会生效（也不报错）——
                // 这些块本就没有「逐目标」语义，给它们加目标条件本来无从判定。
                IReadOnlyList<Character> eff = FilterByCondition(p, targets, conditionSnapshot);

                switch (p.Kind)
                {
                    case SkillPayloadKind.Damage:
                        if (!skipDirectDamageForReactive)
                        {
                            affected += ExecuteDamage(ctx, p, i, eff, impactCenter, payloadScale, sem);
                        }
                        break;

                    case SkillPayloadKind.Dot:
                        affected += ExecuteDot(ctx, p, i, eff, impactCenter, payloadScale, sem);
                        break;

                    case SkillPayloadKind.HealResource:
                        affected += ExecuteHealResource(ctx, p, eff, impactCenter);
                        break;

                    case SkillPayloadKind.ApplyBuff:
                        if (!(skipDirectDamageForReactive && p.HasBuffStat
                            && (p.BuffStat == StatusStat.Parry || p.BuffStat == StatusStat.CounterAttack)))
                        {
                            affected += ExecuteApplyBuff(ctx, p, eff, impactCenter, sem);
                        }
                        break;

                    case SkillPayloadKind.ApplyDebuff:
                        affected += ExecuteApplyDebuff(ctx, p, eff, payloadScale, sem);
                        break;

                    case SkillPayloadKind.Cleanse:
                        affected += ExecuteCleanse(ctx, p, eff, impactCenter, sem);
                        break;

                    case SkillPayloadKind.BreakTerrain:
                        if (!skipBreakTerrain)
                        {
                            affected += ExecuteBreakTerrain(ctx, p, impactCenter);
                        }
                        break;

                    case SkillPayloadKind.SetCooldownOrFlag:
                        affected += ExecuteSetCooldownOrFlag(ctx, p);
                        break;

                    case SkillPayloadKind.AllyDamageShare:
                        if (!skipAllyDamageShare)
                        {
                            affected += ExecuteAllyDamageShare(ctx, p, eff);
                        }
                        break;

                    case SkillPayloadKind.Summon:
                        // M8-09：本地剪影召唤（零 ZDO）。数量/存续/尺寸/排布全部先过 SummonParams 钳制
                        affected += ExecuteSummon(ctx, p, impactCenter);
                        break;

                    case SkillPayloadKind.TeleportTargets:
                        // M8-13c（G3）：他人传送所有者执行 RPC（服务器校验 → 目标 owner 客户端执行）。
                        // 目标集合里的施法者自己在 SkillTeleportRuntime 内跳过（自身位移归 dash_move + destination_mode）。
                        affected += SkillTeleportRuntime.ExecuteTeleportTargets(ctx, p, eff);
                        break;

                    case SkillPayloadKind.LaunchProjectile:
                        // melee-empower-qi S2（S5a 恢复）：从刀锋发射剑气（单入口运行时：远程闸 → 方向码 → 几何 → 限流 → 逐发）。
                        // damageOnly 模式天然跳过本块（上方 `p.Kind != Damage` 分支），机制借用行口径自动一致。
                        affected += SkillLaunchProjectileRuntime.Execute(ctx, p);
                        break;

                    case SkillPayloadKind.DamageRedirect:
                        // C 波 · S4 · C3：只登记「我受伤时分给谁」的本体状态（真正结算在受击链，不在施放链）。
                        // 单写点：全仓只有这一处调 DamageRedirectRuntime.Register（源码锁）。
                        affected += ExecuteDamageRedirect(ctx, p);
                        break;
                }
            }

            return affected;
        }

        /// <summary>
        /// P2-5：本发是否有任何效果块带 <c>target_debuff</c> 条件（决定要不要建快照）。
        /// 判据单源 <see cref="SkillPayloadConditionRules.IsGated"/>（与过滤点同一谓词）。
        /// </summary>
        private static bool HasGatedPayload(IReadOnlyList<PayloadPlan> payloads)
        {
            for (int i = 0; i < payloads.Count; i++)
            {
                PayloadPlan p = payloads[i];
                if (p != null && SkillPayloadConditionRules.IsGated(p.Condition)) return true;
            }
            return false;
        }

        /// <summary>
        /// P2-5：效果块条件的**唯一过滤点**（全仓只有这里调 <see cref="SkillPayloadConditionRules.Matches"/>）。
        /// 返回「本块应当作用的目标子列表」：无条件 / 非 target_debuff ⇒ 原引用返回（旧行为零开销）；
        /// 有条件 ⇒ 逐个对着**本发快照**判定（不重读目标，防本发自己改自己的条件）。
        /// <para>快照里没有的目标（null / 未采到）一律按 <see cref="TargetDebuffState.Unknown"/> 处理 ⇒ 条件不成立。</para>
        /// </summary>
        private static IReadOnlyList<Character> FilterByCondition(
            PayloadPlan p,
            IReadOnlyList<Character> targets,
            Dictionary<Character, TargetDebuffState> snapshot)
        {
            if (p == null || !SkillPayloadConditionRules.IsGated(p.Condition)) return targets;
            if (targets == null || targets.Count == 0) return targets;

            var eff = new List<Character>(targets.Count);
            for (int i = 0; i < targets.Count; i++)
            {
                Character c = targets[i];
                TargetDebuffState state = TargetDebuffState.Unknown;
                if (c != null && snapshot != null) snapshot.TryGetValue(c, out state);
                if (SkillPayloadConditionRules.Matches(p.Condition, state)) eff.Add(c);
            }
            return eff;
        }

        /// <summary>
        /// M8-09：`summon` 效果块的执行端。参数全部从 `PayloadPlan.RawParams` 解析（不另开旁路源）。
        /// m13 起两档分叉（尘裁决：幻影保留为无 unit 的默认，零回归）：
        ///   * `unit=` 命中怪池 → 走 <see cref="SummonUnitRuntime.Spawn"/> 生成**真 AI 单位**
        ///     （友方化 + 自主索敌 + TTL，零掉落/年份墓碑/清扫器全部继承通用链；进实体账本）；
        ///   * 未写 / 写空串 → 原幻影路径 <see cref="BossMechanicRuntime.SpawnSummons"/>（零 ZDO、零 RPC）。
        /// 返回实际生成数量（0 = 未生成）。
        /// </summary>
        private static int ExecuteSummon(SkillExecutionContext ctx, PayloadPlan p, Vector3 impactCenter)
        {
            if (ctx == null || ctx.Caster == null) return 0;

            SummonParams summon;
            string error;
            bool parsed = SummonParams.TryParse(p.RawParams, out summon, out error);
            // 非法 unit 的**唯一**告警在下面（RejectMessage，带「已回落幻影」后果交代）——
            // 这里不重复报，否则同一桩错会打两条相似日志（三审 G7）。
            bool unitIllegal = !summon.HasUnit && !string.IsNullOrEmpty(summon.UnitRaw);
            if (!parsed && !unitIllegal)
            {
                DouluoPlugin.Log.LogWarning("[Summon] payload params invalid: " + error);
            }

            int casterSeed = ctx.Caster != null ? ctx.Caster.GetInstanceID() : 0;
            int skillSeed = !string.IsNullOrEmpty(ctx.Plan.SkillId) ? ctx.Plan.SkillId.GetHashCode() : 0;
            // 兜底来源键单源：SummonUnitRuntime.FallbackSourceKey（禁两处各写一份字面量）
            string sourceKey = !string.IsNullOrEmpty(ctx.Plan.SkillId)
                ? ctx.Plan.SkillId
                : SummonUnitRuntime.FallbackSourceKey;

            // 写了 unit 但写错了：单独说人话（带「已回落幻影」后果交代），不静默、也不整块放弃。
            // 注：TryParse 在 unit 错时**不退回 Default**（count/duration/formation 照常生效，见其注释），
            // 所以这里继续往下走就是尘裁决 ⑦ 的「不整块放弃」。
            if (unitIllegal)
            {
                DouluoPlugin.Log.LogWarning("[Summon] " + SkillSummonUnitCatalog.RejectMessage(summon.UnitRaw)
                    + " (key=" + sourceKey + ")");
            }

            if (summon.HasUnit)
            {
                return SpawnRealSummonUnits(ctx, summon, impactCenter, casterSeed, skillSeed, sourceKey);
            }

            int spawned = BossMechanicRuntime.SpawnSummons(
                ctx.Caster, ctx.Soul, ctx.Plan, summon, impactCenter, casterSeed, skillSeed);
            return spawned;
        }

        /// <summary>
        /// m13：`summon:unit=` 的真单位生成路径（Boss 适配层与工坊共用同一个 <see cref="SummonUnitRuntime"/>）。
        /// 与幻影路径共用同一套排布纯函数（<see cref="SkillEntityLayout"/>）与同源上限
        /// （<see cref="SkillSummonRoster"/> 3~5），所以 `count`/`radius`/`formation` 语义完全一致；
        /// TTL 按来源分域（2026-12-09 待办#20 拆闸）：工坊走 <see cref="SummonParams.EffectiveLifetimeWorkshop"/>（6~30 秒），
        /// Boss 召唤仍走 <see cref="SummonParams.EffectiveLifetime"/>（6~8 秒）。
        /// **两个有意差异**：① `scale` 不消费（缩放原版怪会破碰撞体与动画，lint 已给黄字提示）；
        /// ② `bindTrueBodyWindow: false`（工坊召唤只按 TTL，玩家切魂/收真身不牵连它们；同时也是下游 Configure 的分域信号）。
        /// 零掉落 / 年份墓碑 / 离线清扫都在 <see cref="SummonUnitRuntime.Spawn"/> 体内，与 Boss 召唤同源。
        /// </summary>
        private static int SpawnRealSummonUnits(
            SkillExecutionContext ctx, SummonParams summon, Vector3 impactCenter,
            int casterSeed, int skillSeed, string sourceKey)
        {
            int spawnCount = summon.EffectiveCount;              // 本次出几只（1~5；写门另钳单技 ≤5）
            int cap = SkillSummonRoster.CapFor(spawnCount);      // 共享登记表上限（3~5）
            float ttl = summon.EffectiveLifetimeWorkshop;        // 工坊尺 6~30（Boss 尺 6~8 的出口仍留给幻影路径）
            IReadOnlyList<DdVec3> offsets = SkillEntityLayout.ComputeOffsets(summon, casterSeed, skillSeed);
            // M1-b（B4 方案①）：召唤质量倍率 —— 主施放链已按「该技所在魂环」求值写入 ctx（SkillPrimitiveRunner.Execute）；
            // cfg 关 / 无技能 / 环年 ≤10 ⇒ 1f（逐位旧行为）。off_payloads 直构 ctx、不写该字段 ⇒ 显式不吃质量（规格 §1.3）。
            float qualityMult = ctx.SummonQualityMult;

            int spawned = 0;
            for (int i = 0; i < offsets.Count; i++)
            {
                DdVec3 off = offsets[i];
                Vector3 pos = BossMechanicRuntime.SnapToGround(impactCenter + new Vector3(off.X, 0f, off.Z));
                DdBossSummonUnit unit = SummonUnitRuntime.Spawn(
                    ctx.Caster, summon.Unit, pos, cap, ttl, sourceKey,
                    bindTrueBodyWindow: false, windowSoul: ctx.Soul, registerInLedger: true,
                    qualityMult: qualityMult);
                if (unit == null) continue;
                spawned++;
                SkillSystem.SpawnVfx("vfx_HitSparks", pos + Vector3.up * 0.9f);
                // 联机表现 C · Wave 2（批 E · P2）：召唤物落点火花远端重建
                RemoteCastFxRuntime.SendPointFx(ctx.Caster, ctx.Plan != null ? ctx.Plan.SkillId : "",
                    SkillFxEventFxKind.FxHitSparks, pos + Vector3.up * 0.9f);
            }

            if (DouluoPlugin.Log != null)
            {
                DouluoPlugin.Log.LogInfo("[Summon] real unit key=" + sourceKey + " unit=" + summon.Unit
                    + " count=" + spawnCount + " cap=" + cap + " spawned=" + spawned
                    + " ttl=" + ttl.ToString("0.#") + " scale=忽略");
            }
            return spawned;
        }

        /// <summary>
        /// 为受击触发的投送**开窗**：写 `StatusStat.Parry` 账本（免伤判据 + 次数）+ 存一份受击投送计划。
        /// <para><b>片 B6-b 账本解耦（防双倍，规格 §4 裁决③）</b>：本方法**不再计算/写入**
        /// `StatusStat.CounterAttack` —— 反击伤害由受击钩子（<see cref="SkillReactiveDelivery"/>）按计划完整投送结算；
        /// 旧路径「折 counterDmg 写账本 + 格挡时 4m 泛型 AoE 打出」整段退役 ⇒ 同一发只结算一次。</para>
        /// <para>`block_stun`（legacy delivery_params 键）仍写账本条目供旧库双轨：v4 四行恒 0
        /// （眩晕已改由 apply_debuff stun 载荷随投送打给攻击者）；退役黄码归 B6-c。</para>
        /// <para>试放抑制（`ShouldTouchLocalBody`）门保留：试放既不写账本也不存计划。</para>
        /// </summary>
        public static void ApplyReactiveWindow(SkillExecutionContext ctx)
        {
            if (ctx == null || ctx.Caster == null || ctx.Soul == null || ctx.Plan == null) return;

            DeliveryPlan d = ctx.Plan.Delivery;
            // 工单 06 切片 C（P5 盾反）：DefenseShield 档真身期 reactive_window 窗口 +1s。
            var tbParrySpec = TrueBodyRules.ParrySpecFor(ctx.Soul.SoulId, ctx.Soul.SoulCategory);
            float parryExt = (tbParrySpec.HasValue && ctx.Soul.TrueBodyUntil > Time.time)
                ? tbParrySpec.Value.WindowExtensionSeconds : 0f;
            // g5：窗口兜底单源在 Core（缺 window 的自定义行不再落 0.2 秒怪窗）；账本与投送计划读**同一个值**。
            float window = SkillReactiveRules.SanitizeWindow(
                SkillReactiveRules.ComputeReactiveWindow(d.ReactiveWindow, parryExt));
            int charges = d.Charges > 0 ? d.Charges : 1;

            string prefix = "skill:" + (string.IsNullOrEmpty(ctx.Plan.SkillId) ? ctx.Plan.NameBase : ctx.Plan.SkillId);
            // C 波 S1（C10）：盾反眩晕秒数（缺省 0 = 不追加条目 = 逐位旧行为）；钳制/脏值口径单源在 Core 规则内
            float blockStun = SkillReactiveRules.EffectiveBlockStunSeconds(d.BlockStun);
            // counterDamage 位固定传 0f：反击已投送接管（防双倍）；签名不改，旧库/真身路径零波及。
            List<StatusRequest> reqs = SkillReactiveRules.BuildRequests(
                prefix, ctx.DisplayName, ctx.Plan.NameBase, window, charges, 0f, blockStun);

            // 27g：试放抑制态跳过格挡/反击自账（防试放后真 combat 状态泄漏）+ **不存受击计划**；
            // 非抑制态照常挂账。
            if (!ForgePreviewRules.ShouldTouchLocalBody(SkillChoreography.SuppressFor(ctx.Caster))) return;

            float now = Time.time;
            for (int i = 0; i < reqs.Count; i++)
            {
                ctx.Soul.Ledger.Apply(reqs[i], now);
            }

            // 片 B6-b：存受击投送计划（镜像赋能态：施放 arm / 受击 trigger / 出世界清场）。
            // 计划里带载体（projectile/zone 则在受击时生成弹体/领域）+ 效果块 + 窗口/次数 + 时机。
            // 积分片 c · A1 收口（受击 reactive 与加成项的兑现关系）：这里存的是**施放期快照**
            // （ctx.Plan 原引用 = SkillSystem 里已过 SkillYearScalingRules.ScaleForYear 的**最终计划**，
            //  SkillSystem.cs:2698 / 空放 fallback :2936 两处）⇒ 加成项倍率**已经**在快照里乘过一次
            // （SkillPrimitivePlan.BoostApplied = true，payload 的 scale/radius/value/… 已是放大后的值）。
            // 受击重放直接执行快照，因此与主施放走的是同一份兑现结果（不是「漏叠 boost」）。
            // 重放时**刻意不再缩放**，三条理由：
            //   ① 幂等位会把第二次缩放原实例挡回（SkillBoostRules.ApplyToPlan 判 BoostApplied），重放再调等于白调；
            //   ② 即便绕过幂等位也只会二次放大——牵制系数在施放期就用「实际环年份 / 设计年份」算过，
            //     受击那一刻没有更真的年份可喂（环年份在窗口内不会变）；
            //   ③ 受击伤害的年份倍率另由 CombatDamageApplier 的 SkillYearMultiplier 单点承担
            //      （本文件 BuildContext 填 Skill 位就是为了它），与计划内 boost 是两个正交乘区。
            // 锁：tests/SkillBoostWiringTests.cs W11（快照承载 + 重放不二次放大 + 拆批承接 + 未吸环不兑现）。
            SkillReactiveRuntime.Arm(
                ctx.Caster.GetInstanceID(),
                ctx.Plan.SkillId,
                ctx.Plan,
                d.HitTiming,
                window,
                charges,
                ctx.EffectiveSlot,
                ctx.Plan.Slot,
                ctx.DisplayName,
                ctx.Element,
                now);
        }

        private static int ExecuteDamage(
            SkillExecutionContext ctx,
            PayloadPlan p,
            int payloadIndex,
            IReadOnlyList<Character> targets,
            Vector3 impactCenter,
            float damageScaleMultiplier,
            PayloadSemantics sem)
        {
            if (targets == null || targets.Count == 0) return 0;

            string primaryType = p.HasDamageType ? SkillDamageTypeVocabulary.ToWire(p.DamageType) : SkillDamageCalculator.UnspecifiedType;
            float coeff = SkillPayloadScaleRules.ComputePayloadCoeff(p.Scale, p.Ratio, damageScaleMultiplier, 1f);
            // 退役批 R3b：`flat` 定值通道已删（v4 零行；W08_A01a/b 已由 R1b 折进 scale）⇒ 早退只看乘区。
            if (coeff <= 0f) return 0;
            // v3.2 第 2 步：`base` 属性源（施放时取玩家当前属性值换掉官方锚点基数；缺省 power 零变化）
            coeff = ApplyStatBaseRatio(ctx, p, coeff);

            // 收口片：效果块自己的下标传给 ComputeSkillDamage，让多 damage/dot 块各取各的组成
            // （未声明 composition 时 payloadIndex 不起作用，仍走旧二分口径）。
            SkillDamageResult dmg = CombatDamageApplier.ComputeSkillDamage(
                ctx.Soul, ctx.Skill, ctx.Plan, coeff, primaryType, payloadIndex: payloadIndex);
            int hits = 0;

            using (SkillHitScope.Enter())
            {
                for (int i = 0; i < targets.Count; i++)
                {
                    Character c = targets[i];
                    if (!SkillTargetSnapshot.IsHostileEnemy(ctx.Caster, c)) continue;

                    // R3a2：`reaction` 键已删 ⇒ 无目标级反应乘区（逐目标伤害 = 块级快照）
                    SkillDamageResult targetDmg = dmg;

                    // G18 改造槽（W3-2）：逐目标乘区（设计 §6.2 #5：反应之后、衰减之前）。
                    // 空表/无匹配 ⇒ 位级 1.0f ⇒ 短路跳过 Scale（零分配，基线逐字节不变）。
                    // G21 C3-3：处决窗口折算成「池外目标因子」一并折入（未配置 ⇒ 位级 1.0f，零漂移）。
                    // P2-3：同一份 eval 同时供斩杀分支读 TriggerMatched（禁二次 Evaluate）。
                    SkillFinisherEvaluation finisher = ResolveFinisherEvaluation(ctx, c);
                    float targetModifier = 1f;
                    if (targetModifier != 1f) targetDmg = targetDmg.Scale(targetModifier);

                    var hit = new HitData();
                    // R3a2：`falloff` 键已删 ⇒ 范围衰减恒 1（SkillDamageFalloff 机制整删）
                    float falloff = 1f;
                    // P2-3 斩杀：声明了 execute + 本次触发成立 + 目标非免疫 ⇒ 致死额（HP×50）替掉本发伤害。
                    // 仍走 c.Damage 原链（保住掉落/击杀归属/经验），绝不 SetHealth(0)；falloff 对致死额恒 1。
                    bool executing = SkillFinisherRules.ShouldExecute(ExecuteDeclared(ctx), finisher.TriggerMatched)
                        && !SkillFinisherRules.IsExecuteImmune(c.IsBoss(), IsEliteTarget(c), c is Player);
                    float lethal = executing ? SkillFinisherRules.LethalDamage(c.GetHealth(), SkillFinisherRules.LethalDamageFactor) : 0f;
                    if (lethal > 0f)
                    {
                        targetDmg = new SkillDamageResult(lethal, primaryType, 0f, "");
                        falloff = 1f;
                    }
                    else
                    {
                        executing = false;
                    }
                    CombatDamageApplier.WriteDamage(hit, targetDmg, falloff);
                    hit.m_point = c.transform.position + Vector3.up * 1.2f;
                    Vector3 dir = c.transform.position - impactCenter;
                    dir.y = 0f;
                    hit.m_dir = dir.sqrMagnitude > 1e-4f ? dir.normalized : ctx.Forward;
                    if (p.HasKnockback)
                    {
                        // 米制换算单源 <see cref="SkillParamRules.KnockbackMetersPerMul"/>（与工坊实时上限文案同一个常量）
                        hit.m_pushForce = p.KnockbackMul > 0f ? SkillParamRules.KnockbackMetersPerMul * p.KnockbackMul : 0f;
                    }
                    hit.m_staggerMultiplier = p.HasStagger ? Mathf.Max(0f, p.StaggerMul) * Mathf.Max(0.1f, ctx.StaggerMultiplier) : 1f;
                    if (executing)
                    {
                        // 斩杀不可挡/不可闪（护盾与抗性由致死额本身穿透）；硬直倍率不参与。
                        hit.m_blockable = false;
                        hit.m_dodgeable = false;
                        hit.m_staggerMultiplier = 1f;
                    }
                    hit.m_hitType = HitData.HitType.PlayerHit;
                    // 片 B6-c（D2）：受击投送产出的命中显式标远程（PvP 反伤回环护栏，单源 = ctx.MarkHitsAsRanged）。
                    // PvE 零影响：反伤钩子只对本地 Player 受击生效（怪不反伤），而受击投送的攻击者不可能是自己；
                    // 其余投送路径本字段恒 false ⇒ m_ranged 保持原版缺省（逐位旧行为）。
                    if (ctx.MarkHitsAsRanged) hit.m_ranged = true;
                    hit.m_skill = Skills.SkillType.ElementalMagic;
                    hit.SetAttacker(ctx.Caster);
                    c.Damage(hit);
                    if (executing)
                    {
                        // 表现：既有原版 prefab（零资产）+ 节流键带技能 id（不同技能同 prefab 不互相压制）。
                        SkillSystem.SpawnVfxScaled("fx_dynamite_explosion", c.transform.position + Vector3.up * 1f, 1f, ctx.Plan.SkillId);
                        // 联机表现 C · Wave 2（批 E · P2）：executing 分支爆炸远端重建
                        RemoteCastFxRuntime.SendPointFx(ctx.Caster, ctx.Plan.SkillId,
                            SkillFxEventFxKind.FxDynamite, c.transform.position + Vector3.up * 1f);
                        // 没打死（抗性/护盾/极端血量）只警告一次，不重试第二发（防重复结算）。
                        if (!c.IsDead()) WarnExecuteMissOnce(c);
                    }
                    // 批 3 · P1-9：削韧**点数**通道（与 `stagger` 倍率正交）。走原版累积器
                    // `Character.AddStaggerDamage`（反射单源 DdStaggerRuntime），达阈值由**原版**触发硬直；
                    // `m_staggerDamageFactor <= 0`（免疫）由原版自带早退 ⇒ 零效果、不报错（规格 T4）。
                    // 放在 Damage 之后：命中已结算，削韧只累加不上伤害（null HitData，取证见 DdStaggerRuntime）。
                    // 联机同步修复批 G-1（方案 S-2）：改走 CoopSyncManager.RouteEnemyStagger（非 owner ⇒ 一条 RPC 交 owner 端
                    // 反射累积；owner / 离线 ⇒ 本地反射，行为同旧）。冲撞/拉拽削韧（TraversalRuntime）本单不动（同族缺口已登记）。
                    if (p.HasStaggerFlat && p.StaggerFlat > 0f && !c.IsDead())
                    {
                        CoopSyncManager.RouteEnemyStagger(c, p.StaggerFlat, hit.m_dir);
                    }
                    ctx.RecordActualHit(c);

                    ApplyElementalStatuses(c, dmg.ElementType, p.HasDamageType ? primaryType : null);
                    if (p.HasStagger && p.StaggerMul >= 1f && !c.IsDead())
                    {
                        TryStaggerTarget(c, hit.m_dir);
                    }
                    hits++;
                }
            }
            return hits;
        }

        private static void TryStaggerTarget(Character target, Vector3 dir)
        {
            if (target == null || target.IsDead()) return;
            try
            {
                Vector3 pushDir = dir.sqrMagnitude > 1e-4f ? dir.normalized : target.transform.forward;
                target.Stagger(pushDir);
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[PayloadExecutor] Stagger failed: " + e.Message);
                }
            }
        }

        /// <summary>
        /// v3.2 第 2 步：`base` 属性源运行时接线——施放时取玩家当前属性值换掉官方锚点基数。
        /// 口径 = 基数比值法：原系数 × (当前属性值 / SkillPower)——乘区链（年份倍率/流派系数/…）
        /// 保持现状不动（乘区链本片零改动）：现网自定义技能已吃到契合度乘区（官方公式 ADR-0007：
        /// 1 + clamp(MasteryPct,0,1) × 0.5，SkillDamageCalculator.TotalBase），设计稿 §5 v3.2 拍板「不吃」——
        /// 摘除契合度归后续单拍板，本片不碰乘区链。
        /// base 缺省/空/词表外/power → 原系数（=现状，零基线漂移）。
        /// 求值单源 <see cref="StatResolver"/>；宿主只喂数据（<see cref="BuildStatSnapshot"/>）不喂公式。
        /// </summary>
        private static float ApplyStatBaseRatio(SkillExecutionContext ctx, PayloadPlan p, float coeff)
        {
            if (ctx == null || ctx.Soul == null || p == null || p.RawParams == null) return coeff;
            string baseWire = p.RawParams.GetRaw(StatSourceVocabulary.ParamKey);
            StatSourceKind kind;
            if (string.IsNullOrEmpty(baseWire) || !StatSourceVocabulary.TryParse(baseWire, out kind)
                || kind == StatSourceKind.Power)
            {
                return coeff;
            }
            float power = SkillDamageCalculator.SkillPower(ctx.Soul.Level, ctx.Soul.RingsAbsorbed);
            if (power <= 0f) return coeff;
            float resolved = StatResolver.Resolve(kind, BuildStatSnapshot(ctx));
            return coeff * (resolved / power);
        }

        /// <summary>
        /// 宿主喂给 <see cref="StatResolver"/> 的当前属性快照（施放瞬间取值；DoT 逐跳沿用施放时
        /// 算好的一份伤害，不逐跳重取——与 ExecuteDot 现有「逐跳沿用」口径一致）。
        /// 取值口径（与 StatCapTable 表值口径同源）：
        ///   护甲 = GetBodyArmor()（含 ArmorFlat/ArmorPct 收口补丁，CombatPatches.cs:463-465）；
        ///   格挡 = 原版格挡通道（当前格挡件 GetBaseBlockPower(m_quality)，副手优先、否则当前武器，
        ///     与原版 GetCurrentBlocker 同口径；**不含格挡技能系数**——与 StatCapTable 表值口径一致，
        ///     技能系数倍率归「极限堆叠压测」）+ BlockValueFlat 账本合计（独立减伤通道）；
        ///   最大/当前生命 = GetMaxHealth()/GetHealth()（含 MaxHpPct/MaxHpFlat 收口）；
        ///   魂力 = SoulState.Spirit（当前魂力）；移速 = MoveSpeedPct 账本合计（百分点通道，
        ///   与 StatCapTable.Speed=20 同口径——本步不引入 m/s，speed 量纲对证归回归窗口）。
        /// </summary>
        private static StatSourceSnapshot BuildStatSnapshot(SkillExecutionContext ctx)
        {
            var snap = new StatSourceSnapshot();
            if (ctx == null) return snap;
            if (ctx.Soul != null)
            {
                snap.Level = ctx.Soul.Level;
                snap.RingsAbsorbed = ctx.Soul.RingsAbsorbed;
                snap.Spirit = ctx.Soul.Spirit;
                snap.Speed = DdBuffs.Get(ctx.Soul, StatusStat.MoveSpeedPct);
            }
            if (ctx.Caster != null)
            {
                snap.Armor = ctx.Caster.GetBodyArmor();
                snap.BlockPower = CurrentBlockPower(ctx.Caster)
                    + (ctx.Soul != null ? DdBuffs.Get(ctx.Soul, StatusStat.BlockValueFlat) : 0f);
                snap.MaxHp = ctx.Caster.GetMaxHealth();
                snap.CurHp = ctx.Caster.GetHealth();
            }
            return snap;
        }

        /// <summary>
        /// 原版格挡通道当前值：副手格挡件优先（与原版 GetCurrentBlocker 同口径），空副手回落当前武器
        /// （空手回落 unarmed，格挡 0）；读 GetBaseBlockPower(m_quality)（质量满级，不含格挡技能系数——
        /// 与 StatCapTable 表值口径一致）。副手读取复用 <see cref="PatchSoulAttackGate.GetLeftItem"/> 反射范式。
        /// </summary>
        private static float CurrentBlockPower(Player caster)
        {
            ItemDrop.ItemData blocker = PatchSoulAttackGate.GetLeftItem(caster);
            if (blocker == null || blocker.m_shared == null)
            {
                blocker = caster.GetCurrentWeapon();
            }
            if (blocker == null || blocker.m_shared == null) return 0f;
            return blocker.GetBaseBlockPower(blocker.m_quality);
        }

        private static int ExecuteDot(
            SkillExecutionContext ctx,
            PayloadPlan p,
            int payloadIndex,
            IReadOnlyList<Character> targets,
            Vector3 impactCenter,
            float damageScaleMultiplier,
            PayloadSemantics sem)
        {
            if (targets == null || targets.Count == 0) return 0;

            string primaryType = p.HasDamageType ? SkillDamageTypeVocabulary.ToWire(p.DamageType) : SkillDamageCalculator.UnspecifiedType;
            float coeff = SkillPayloadScaleRules.ComputePayloadCoeff(
                p.Scale, p.Ratio, damageScaleMultiplier, SkillPayloadScaleRules.DefaultDotTickScale);
            // 退役批 R3b：`flat` 已删（同上，dot 侧同一早退判据）
            if (coeff <= 0f) return 0;
            // v3.2 第 2 步：`base` 属性源（施放时取玩家当前属性值；DoT 逐跳沿用施放时算好的这一份，不逐跳重取）
            coeff = ApplyStatBaseRatio(ctx, p, coeff);

            // 收口片：dot 也按效果块下标取自己的组成（多 damage/dot 块各取各的）
            SkillDamageResult tickDmg = CombatDamageApplier.ComputeSkillDamage(
                ctx.Soul, ctx.Skill, ctx.Plan, coeff, primaryType, payloadIndex: payloadIndex);
            float duration = SkillPayloadScaleRules.EffectiveDotDuration(p.Duration);
            float interval = SkillPayloadScaleRules.EffectiveDotInterval(p.Interval);
            string sourceKey = string.IsNullOrEmpty(ctx.Plan.SkillId) ? ctx.Plan.NameBase : ctx.Plan.SkillId;
            string extraElem = p.HasDamageType ? primaryType : null;

            // R3a2：`first_tick_delay` 键已删 ⇒ 首跳恒为施加后一个 interval（旧行为），无延后、无裁时长。
            float appliedDuration = duration;

            int count = 0;
            for (int i = 0; i < targets.Count; i++)
            {
                Character c = targets[i];
                if (!SkillTargetSnapshot.IsHostileEnemy(ctx.Caster, c)) continue;
                // R3a2：`reaction` / `falloff` / `first_tick_delay` 三键已删 ⇒ 逐目标快照 = 块级 tickDmg，
                // 无目标级反应乘区、无范围衰减、无延后起跳（首跳恒一个 interval）。
                SkillDamageResult perTargetTick = tickDmg;
                // G18 改造槽（W3-2）：逐目标乘区，施加时快照进 DoT（设计 §6.2 #6）。
                // 空表/无匹配 ⇒ 位级 1.0f ⇒ 短路跳过 Scale。
                // G21 C3-3：处决窗口因子折入同一目标池（施加时快照，后续逐跳沿用这一份）。
                float targetModifier = 1f;
                if (targetModifier != 1f) perTargetTick = perTargetTick.Scale(targetModifier);
                DdPrimitiveDot.Apply(c, ctx.Caster, sourceKey, perTargetTick, appliedDuration, interval, extraElem);
                // 27i refine：DoT 施加即命中（受体补记）；逐跳 tick 不重复计（DealDotTick 不记）
                ctx.RecordActualHit(c);
                count++;
            }
            return count;
        }

        /// <summary>
        /// G21 削韧处决窗口（C3-3）：逐目标算「池外目标因子」，交给 G18 目标池折进（原 `SkillModifierRuntime` 随 R2 删）
        /// G18 目标池（设计 §3.1）。**零第二份公式**：硬直只搬布尔、残血/阈值/either、multiplier 消毒与
        /// 值域钳全部在 <see cref="SkillFinisherRules"/>（C3-1 单源）—— 本方法只做三件事：取 Extras、
        /// 构造规则入参、把中性折回 1.0f。
        ///
        /// 未配置（Extras null / <c>finisher_window</c> null）⇒ **位级** 1.0f（不读目标态、不调 Core）
        /// ⇒ 505 基线三路径（damage / dot / debuff-dot）逐字节不变。
        /// 返回的不是最终乘区：它由 G18 目标池折入并吃同一总帽，**调用方禁自己 Scale 它**（否则帽失效）。
        /// </summary>
        private static SkillFinisherEvaluation ResolveFinisherEvaluation(SkillExecutionContext ctx, Character target)
        {
            SkillDefFinisherWindowV3 window = ctx != null && ctx.Plan != null && ctx.Plan.Extras != null
                ? ctx.Plan.Extras.FinisherWindow
                : null;
            if (window == null) return SkillFinisherEvaluation.Neutral;   // 键缺失 / {} ⇒ 旧行为

            // Cost 不进运行时（只给 G28 预算（C3-4）用）——刻意不塞进 SkillFinisherConfig。
            // 数值配置批 a2（spec §20 E1）：**运行期治理钳制**——阈值在构造 SkillFinisherConfig **之前**按该形态
            // 的 cfg 帽钳（钳层单源 SkillGovernanceRuntimeClamp，内置历史超帽行因本次钳在运行期生效）。
            // 🔴 SkillFinisherRules 的算术与 DefaultHpThreshold 常量一字不动：这里只换入参，不碰评估式。
            // 分类取**运行计划侧**单源 SkillFinisherGovernanceRules.ClassifyPlan（H10 闭集；与写门定义侧同函数）。
            float threshold = SkillGovernanceRuntimeClamp.HpThreshold(window.HpThreshold,
                SkillFinisherGovernanceRules.ClassifyPlan(ctx.Plan), SkillGovernanceRules.RuntimeLimits);
            var cfg = new SkillFinisherConfig(window.Enabled, window.Trigger, threshold, window.Multiplier);
            return SkillFinisherRules.Evaluate(
                cfg,
                target.IsStaggering(),      // 原版硬直布尔（与 G18 staggered tag 同一判定源）
                target.GetHealth(),
                target.GetMaxHealth());
        }

        // 中性折回 1.0f 的唯一折点（斩杀分支读同一份 eval 的 TriggerMatched，禁二次 Evaluate）。
        private static float FactorOf(SkillFinisherEvaluation evaluation)
        {
            return evaluation.IsNeutral ? SkillFinisherRules.NeutralFactor : evaluation.Factor;
        }

        private static float ResolveFinisherFactor(SkillExecutionContext ctx, Character target)
        {
            return FactorOf(ResolveFinisherEvaluation(ctx, target));
        }

        // P2-3：本发是否声明了「低于阈值即死」（finisher_window.execute；未配置/旧定义 ⇒ false）。
        private static bool ExecuteDeclared(SkillExecutionContext ctx)
        {
            SkillDefFinisherWindowV3 window = ctx != null && ctx.Plan != null && ctx.Plan.Extras != null
                ? ctx.Plan.Extras.FinisherWindow
                : null;
            return window != null && window.Execute;
        }

        // 精英读法单源（legacy 退役批·R2：G18 tag 捕获删除后改为直接读 DdMonsterInfo，读点仍唯一）。
        private static bool IsEliteTarget(Character target)
        {
            if (target == null) return false;
            DdMonsterInfo info = target.GetComponent<DdMonsterInfo>();
            return info != null && info.Elite;
        }

        private static bool s_executeMissWarned;

        // 致死额没打死（抗性/护盾/极端血量）只警告一次，绝不重试第二发（防重复结算）。
        private static void WarnExecuteMissOnce(Character target)
        {
            if (s_executeMissWarned) return;
            s_executeMissWarned = true;
            if (DouluoPlugin.Log != null)
                DouluoPlugin.Log.LogWarning("[PayloadExecutor] execute 命中后目标未死: " + (target != null ? target.name : "?"));
        }

        private static int ExecuteHealResource(
            SkillExecutionContext ctx,
            PayloadPlan p,
            IReadOnlyList<Character> targets,
            Vector3 impactCenter)
        {
            List<Player> recipients = ResolveFriendlyPlayers(ctx, targets, impactCenter, p.Radius);
            int applied = 0;

            // P1（2026-12-07 尘拍板）：精调效果段对**治疗型**技能的回复量生效（每点 +0.5%，与伤害同一条乘区）。
            //   ① 类型闸口径单源 = Core TuneInvestmentRules.ClassifyForTune（只认「治疗型」= 有 heal_resource
            //      且无伤害族载荷）；混合型（基线唯一条 W05_A03a = 持续域伤害 + 每 tick 回 4）的效果段归伤害
            //      ⇒ 这里恒 1f，避免面板写着「伤害」却把治疗量也一起放大（双倍放大）。
            //   ② 总量口径：本函数结算的是「一次回复」，持续回血/回复区域按 tick 反复调本函数
            //      （heal_resource 自己的 duration 只用于过量转护盾的存续，不参与切分 tick）；倍率是常量
            //      ⇒ Σ(tick × 倍率) = (Σtick) × 倍率，与「先算总量再分 tick」等价。
            //   ③ 未投入 ⇒ 0 ⇒ ScaleEffectAmount 原样返回 add（逐位基线）。
            //   ④ 取技口走 TuneInvestmentRuntime.TuneSkillOf：赋能命中路径的 ctx.Skill 为空，
            //      回退按 plan.SkillId 在已学列表里查，否则赋能型回复永远吃不到精调。
            LearnedSkill tuneSkill = TuneInvestmentRuntime.TuneSkillOf(ctx);
            int effectInvestment = TuneInvestmentRules.ClassifyForTune(ctx.Plan) == TuneSkillKind.Heal
                ? TuneInvestmentRuntime.DamageInvestmentOf(ctx.Soul, tuneSkill)
                : 0;

            for (int i = 0; i < recipients.Count; i++)
            {
                Player ally = recipients[i];
                if (ally == null || ally.IsDead()) continue;

                switch (p.Resource)
                {
                    case SkillResourceKind.Hp:
                    {
                        float maxHp = Mathf.Max(1f, ally.GetMaxHealth());
                        float add = 0f;
                        if (p.Amount > 0f) add += p.Amount;
                        if (p.Ratio > 0f) add += maxHp * p.Ratio;
                        if (add <= 0f) add = maxHp * 0.2f;
                        // P1：先乘效果段倍率，再加血。
                        add = TuneInvestmentRules.ScaleEffectAmount(add, effectInvestment);
                        // R3a2：`overflow` 键机制已删 ⇒ 治疗过量不再转护盾（旧行为，超量部分丢弃）。
                        if (ally == ctx.Caster || ally.IsOwner())
                        {
                            float hpBefore = ally.GetHealth();
                            ally.SetHealth(Mathf.Min(maxHp, hpBefore + add));
                            applied++;
                        }
                        else if (ZRoutedRpc.instance != null)
                        {
                            long peer = CoopSyncManager.PeerIdOf(ally);
                            if (peer != 0L)
                            {
                                float sendRatio = p.Ratio > 0f ? Mathf.Clamp01(p.Ratio) : Mathf.Clamp01(add / maxHp);
                                ZRoutedRpc.instance.InvokeRoutedRPC(peer, "DdHealAlly", sendRatio);
                                applied++;
                            }
                        }
                        break;
                    }
                    case SkillResourceKind.Spirit:
                        if (ally == ctx.Caster)
                        {
                            float maxSp = Mathf.Max(1f, ctx.Soul.SpiritMax);
                            float add = (p.Amount > 0f ? p.Amount : 0f) + (p.Ratio > 0f ? maxSp * p.Ratio : 0f);
                            if (add <= 0f) add = 20f;
                            add = TuneInvestmentRules.ScaleEffectAmount(add, effectInvestment);
                            ctx.Soul.Spirit = Mathf.Min(maxSp, ctx.Soul.Spirit + add);
                            applied++;
                        }
                        break;
                    case SkillResourceKind.Stamina:
                        if (ally == ctx.Caster || ally.IsOwner())
                        {
                            float maxStam = Mathf.Max(1f, ally.GetMaxStamina());
                            float add = (p.Amount > 0f ? p.Amount : 0f) + (p.Ratio > 0f ? maxStam * p.Ratio : 0f);
                            if (add <= 0f) add = 25f;
                            add = TuneInvestmentRules.ScaleEffectAmount(add, effectInvestment);
                            ally.AddStamina(add);
                            applied++;
                        }
                        break;
                }
            }
            return applied;
        }

        private static int ExecuteApplyBuff(
            SkillExecutionContext ctx,
            PayloadPlan p,
            IReadOnlyList<Character> targets,
            Vector3 impactCenter,
            PayloadSemantics sem)
        {
            if (!p.HasBuffStat) return 0;

            // 缺省时长回落：受击窗口行（legacy `Kind==ReactiveWindow` 或新形状 `reactive_window=1`）的 buff 缺 `duration`
            // ⇒ 跟窗口同长（片 B6-c D4/g3：原判据只认 Kind，新形状会落到 ShieldDuration 缺省值 ⇒ 卡上的 buff
            // 比窗口短一大截且作者无感）。判据单源 = DeliveryPlan.IsReactive（与 ⑨ 桥/投送钩子同一字段）。
            float dur = p.Duration > 0f ? p.Duration : (ctx.Plan.Delivery.IsReactive && ctx.Plan.Delivery.ReactiveWindow > 0f ? ctx.Plan.Delivery.ReactiveWindow : SkillEntityParamKeys.DefaultShieldDurationSeconds);
            float val = p.Value != 0f ? p.Value : (p.BuffStat == StatusStat.Parry ? 1f : 10f);
            float val2 = p.Value2;
            int maxStacks = p.MaxStacks > 0 ? p.MaxStacks : 1;
            string sourceId = string.IsNullOrEmpty(ctx.Plan.SkillId) ? ctx.Plan.NameBase : ctx.Plan.SkillId;
            string wireStat = SkillBuffVocabulary.ToWire(p.BuffStat);
            string sourceKey = "skill:" + sourceId + ":" + wireStat;
            string displayName = string.IsNullOrEmpty(ctx.DisplayName) ? wireStat : ctx.DisplayName;
            string sourceKey2 = p.HasBuffStat2 ? ("skill:" + sourceId + ":" + SkillBuffVocabulary.ToWire(p.BuffStat2)) : null;

            List<Player> recipients = ResolveFriendlyPlayers(ctx, targets, impactCenter, p.Radius);
            int count = 0;
            float now = Time.time;
            // M8-09：护盾生命周期参数（refresh/shatter/shatter_radius）；未声明 ⇒ 全缺省 = 旧行为
            // C 波 · S3 · C8：同一遍缓存把闪烁两键也取出来（blink_distance/blink_pierce）——
            // 缓存按 SkillParamMap 引用命中，但每次 Get 都是一次线性查找，同块取两遍纯属浪费。
            SkillEntityParamsBundle entityParams = SkillEntityParamsCache.Get(p.RawParams);
            ShieldParams shield = entityParams.Shield;
            // C 波 · S3 · C8：受击闪烁参数（不含次数；未写两键 = 缺省 4 米 + 可穿怪）。
            BlinkParams blink = entityParams.Blink;
            // C 波 · S2 · C1：免死触发的三键（on_lethal_heal_pct / on_lethal_cleanse / on_lethal_cd_s）——
            // 只在 `stat=death_ward` 真正落账时被登记，其它 stat 拿到也不用（计划恒 None）。
            OnLethalParams onLethal = entityParams.OnLethal;

            // 批 3 · P1-12：开关技 + 作者未写 duration ⇒ 自身条目 ∞（跟随开关存活）。
            // **三段空判是命门（M5）**：非开关技 `Extras.Toggle == null`，`ToConfig(null)` 按契约返回 null，
            // 漏判即每次 apply_buff NRE；宿主只调四参纯函数，禁在这里内联三目。
            SkillDefToggleV3 planToggle = ctx.Plan.Extras != null ? ctx.Plan.Extras.Toggle : null;
            SkillToggleSpec planToggleSpec = planToggle != null ? SkillToggleRules.ToConfig(planToggle) : null;
            bool toggleOpenable = planToggleSpec != null && planToggleSpec.Openable;

            for (int i = 0; i < recipients.Count; i++)
            {
                Player ally = recipients[i];
                if (ally == null || ally.IsDead()) continue;
                // 时长单源：显式 duration 永远胜；只有「开关技 + 自身 + 未写 duration」才转 ∞
                // （友军保留旧缺省：友军账本不在本开关的退出清理链里，∞ 会永久泄漏 —— 规格 T4）。
                float allyDur = SkillToggleRules.BindDurationToToggle(p.HasDuration, toggleOpenable, ally == ctx.Caster, dur);

                bool anyApplied = false;
                string appliedKey = ApplySingleBuffEntry(ctx, ally, p.BuffStat, val, allyDur, maxStacks, p.AttackCharges, displayName, sourceKey, now, sem, shield.RefreshMode, shield.EffectiveShieldMaxCapPct, onLethal);
                // C 波 · S3 · C8（闪身步）：免伤层真正落账之后才登记闪烁规格（层数不在规格里）。
                RegisterBlinkProfile(ctx, ally, p.BuffStat, appliedKey, blink, allyDur, now);
                if (!string.IsNullOrEmpty(appliedKey)) anyApplied = true;
                if (p.HasBuffStat2)
                {
                    string appliedKey2 = ApplySingleBuffEntry(ctx, ally, p.BuffStat2, val2, allyDur, maxStacks, p.AttackCharges, displayName, sourceKey2, now, sem, ShieldRefreshMode.Add, shield.EffectiveShieldMaxCapPct, onLethal);
                    // C 波 · S3 · C8：副属性也能是 hit_immune（同一条目、同一套闪烁参数）
                    RegisterBlinkProfile(ctx, ally, p.BuffStat2, appliedKey2, blink, allyDur, now);
                    if (!string.IsNullOrEmpty(appliedKey2)) anyApplied = true;
                }
                if (anyApplied) count++;
            }
            return count;
        }

        /// <summary>
        /// C 波 · S3 · C8（闪身步）：`stat=hit_immune` 条目真正落账之后，把本效果块的闪烁规格登记到运行时。
        ///
        /// <para>三条不登记的门（均是刻意，不是遗漏）：</para>
        /// <list type="bullet">
        /// <item>**不是 hit_immune** ⇒ 不登记（本键族只服务免伤层；写别的 stat 已在语法层被拒）。</item>
        /// <item>**目标不是本地本体** ⇒ 不登记：闪烁只改本机 transform，给队友的免伤层闪不了（与 B6「次数仅自身」同一边界，
        ///   跨端闪烁归 13 单）。注意：友军免伤层条目仍会通过 `DdApplyAllyBuff` 发出去（本片不动既有 RPC）。</item>
        /// <item>**`appliedKey` 为空** ⇒ 不登记：试放抑制态（`ForgePreviewRules.ShouldTouchLocalBody` 返回 false）与
        ///   未落账两种情形都在这里被吃掉，不会凭空造一份「能闪但没层」的规格。</item>
        /// </list>
        /// </summary>
        private static void RegisterBlinkProfile(
            SkillExecutionContext ctx, Player ally, StatusStat stat, string appliedKey, BlinkParams blink, float duration, float now)
        {
            if (stat != StatusStat.HitImmune) return;
            if (ctx == null || ally == null || ctx.Caster == null) return;
            if (ally != ctx.Caster) return;
            if (string.IsNullOrEmpty(appliedKey)) return;
            BlinkOnHitRuntime.Register(ally, ctx.Soul, appliedKey, blink, duration, now);
        }

        private static string ApplySingleBuffEntry(
            SkillExecutionContext ctx,
            Player ally,
            StatusStat stat,
            float val,
            float dur,
            int maxStacks,
            // M5（P0-7）：本效果块的载荷域 `attack_charges`（0 = 未声明）。
            // **必填无默认值**：漏传就是编译错，而不是「静默退化成旧口径」。
            int attackCharges,
            string displayName,
            string sourceKey,
            float now,
            PayloadSemantics sem,
            ShieldRefreshMode shieldRefresh = ShieldRefreshMode.Add,
            // 批 3 · P1-10：`shield_max_cap` 覆盖% （0 = 未声明 = 不覆盖）。
            // **只有本函数（ExecuteApplyBuff 的 shield_hp 路径）会传 >0**；伤害转盾 / 治疗转盾 / 被动盾
            // 一律不传（B2 降级：转换盾恒吃 archetype 帽）。
            float shieldMaxCapPct = 0f,
            // C 波 · S2 · C1：本效果块的免死触发三键（缺省 null = 未声明 = 不登记）。
            // **只有 `stat=death_ward` 路径消费它**（写别的 stat 由 lint 红 `on_lethal_keys_without_death_ward` 说清）。
            OnLethalParams onLethal = null)
        {
            // M5（P0-7）次数型判定单源（规格 §5.4-4）：
            // ① 作者显式写了 `attack_charges`（>0）⇒ 按次数核销，次数 = 该值；
            // ② 否则只有旧三 stat（counter_attack / next_attack_pct / death_ward）仍按 `max_stacks` 设次数
            //    （名单已下沉 Core `SkillChargeRules.IsLegacyChargeStat`，基线 max_stacks 缺省 1 ⇒ 逐位旧行为）；
            // ③ 其余 stat 不写本键 ⇒ 不是次数条目（恒效/限时，旧行为）。
            bool chargeBased = attackCharges > 0 || SkillChargeRules.IsLegacyChargeStat(stat);
            int charges = chargeBased ? (attackCharges > 0 ? attackCharges : maxStacks) : 0;

            if (ally == ctx.Caster)
            {
                // 27g：试放抑制态跳过本体增益/护盾挂账（目标=本地玩家时；对靶/他人 buff 保留）
                if (!ForgePreviewRules.ShouldTouchLocalBody(SkillChoreography.SuppressFor(ctx.Caster))) return null;
                if (stat == StatusStat.ShieldHP)
                {
                    DdBuffs.ApplyShield(ctx.Soul, ctx.Caster, sourceKey, displayName, val, dur, shieldRefresh, shieldMaxCapPct);
                    return sourceKey;
                }
                var request = new StatusRequest
                {
                    SourceKey = sourceKey,
                    DisplayName = displayName,
                    SourceLabel = ctx.Plan.NameBase,
                    Stat = stat,
                    Value = val,
                    MaxStacks = maxStacks,
                    Duration = dur,
                    Charges = charges
                };
                // R3a2：`stack_mode` 机制已删 ⇒ 恒走账本缺省叠加（层数递增到 max_stacks、数值取大、时长刷新）
                var applied = ctx.Soul.Ledger.Apply(request, now);
                string appliedKey = applied != null ? applied.SourceKey : null;

                // C 波 · S2 · C1（免死金牌）：护印**真正落账之后**才登记触发载荷（规格 §1.3-3 的写入点）。
                // 三条刻意只在这里成立：① 只有本地本体路径（友军走 RPC，载荷面跨端归 13 单）；
                // ② 只有 death_ward（拦截面只认账本 DeathWard 条目）；③ 只有 appliedKey 非空（试放抑制态与
                // 未落账都在上游 return null，不会凭空空造一份「能回血但没护印」的计划）。
                // 注：计划 HasAny=false 时 Register 会**摘掉**本 soul 的旧 profile（同一单槽，防旧技载荷串新护印）。
                if (DeathWardSaveRules.IsSaveTriggeringStat(stat) && onLethal != null && !string.IsNullOrEmpty(appliedKey))
                {
                    DeathWardSaveRuntime.Register(ctx.Soul, ctx.Plan.SkillId,
                        ctx.Skill != null ? ctx.Skill.Order : 0, onLethal.Plan, dur, now);
                }

                if (stat == StatusStat.MoveSpeedPct)
                {
                    StatusRuntimeAdapter.SyncMoveSpeed(ctx.Caster, ctx.Soul);
                }
                else if (stat == StatusStat.AttackSpeedPct)
                {
                    StatusRuntimeAdapter.SyncAnimatorSpeed(ctx.Caster, ctx.Soul);
                }
                return appliedKey;
            }

            long peer = CoopSyncManager.PeerIdOf(ally);
            if (peer != 0L)
            {
                // B6（2026-12-06 已拍板：本批仅自身）：现有 `DdApplyAllyBuff` RPC 签名不带 `Charges`
                // （扩 RPC = 换包边界，归后续单），命中远端时**次数必然丢失**、条目退化为按时长。
                // 一次性 WARN（不要每发刷屏，也不假装它生效了）；作者面提示由 lint 黄 `ally_charges_unsupported` 负责。
                // C 波 · S5 · C5 收窄：**charge-only stat 不再告警** —— 收端已用包内 `maxStacks` 派生 Charges，
                // 队友侧那一层真会生效（判据单源 SkillChargeRules.IsChargeOnlyStat，与收端同一个谓词）。
                if (chargeBased && !SkillChargeRules.IsChargeOnlyStat(stat)) WarnAllyChargesUnsupportedOnce(ctx, stat);
                // 远端账本走现有 RPC（签名不扩）：叠加语义在远端由账本同源合并承担（R3a2 起无 stack_mode）。
                string remoteKey = sourceKey;
                CoopSyncManager.SendApplyAllyBuff(peer, stat, val, dur, maxStacks, displayName, ctx.Plan.NameBase, remoteKey);
                return remoteKey;
            }
            return null;
        }

        private static int ExecuteApplyDebuff(
            SkillExecutionContext ctx,
            PayloadPlan p,
            IReadOnlyList<Character> targets,
            float damageScaleMultiplier,
            PayloadSemantics sem)
        {
            if (!p.HasDebuffKind || targets == null || targets.Count == 0) return 0;

            float baseDur = p.Duration > 0f ? p.Duration : SkillPayloadScaleRules.DefaultDurationForDebuff(p.DebuffKind);
            float dur = baseDur * Mathf.Max(0.1f, ctx.ControlDurationMultiplier);
            int applied = 0;

            string debuffKey = (string.IsNullOrEmpty(ctx.Plan.SkillId) ? ctx.Plan.NameBase : ctx.Plan.SkillId)
                + ":debuff:" + SkillDebuffVocabulary.ToWire(p.DebuffKind);
            float nowDebuff = Time.time;

            // C32 控制递减（W2b-2）：配置每技能只取一次（容器 → 规则入参单源 ConfigOf，禁手抄四参）。
            // 顺序钉死（设计 §5.2）：上面 dur 已含被动乘区（baseDur × Max(0.1, ControlDurationMultiplier)），
            // 逐目标再乘 DR 乘数 ⇒ baseDur × 被动 × DR；递减数学单源在 SkillControlDrRules，本处零第二份。
            SkillControlDrConfig? controlDr = SkillControlDrRules.ConfigOf(
                ctx.Plan != null && ctx.Plan.Extras != null ? ctx.Plan.Extras.ControlDr : null);
            bool controlDrApplies = controlDr.HasValue && SkillControlDrRules.IsControlKind(p.DebuffKind);
            string controlDrSkillKey = string.IsNullOrEmpty(ctx.Plan.SkillId) ? ctx.Plan.NameBase : ctx.Plan.SkillId;

            for (int i = 0; i < targets.Count; i++)
            {
                Character c = targets[i];
                if (!SkillTargetSnapshot.IsHostileEnemy(ctx.Caster, c)) continue;

                // C32 控制递减（W2b-2）：逐目标、逐种类、逐技能记账（决策 B6）。
                // 计数只在「真正要施加」时推进：免疫窗口内的重复施加已在上行 continue（不进 DR 计数）；
                // 免控（n ≥ immune_at）⇒ 本目标本次不施加且**不写账本**（下一发仍停在同一 n）。
                // 顺序：DR 裁决在 BeginMark/Apply 之前（免控目标不领标记、也不吃时长）。
                float targetDur = dur;
                if (controlDrApplies)
                {
                    ZDOID zid = c.GetZDOID();
                    var drKey = new SkillControlDrRuntime.Key(
                        zid.UserID, zid.ID, c.GetInstanceID(), p.DebuffKind, controlDrSkillKey);
                    int drCount;
                    float drLastAt;
                    SkillControlDrRuntime.TryPeek(drKey, out drCount, out drLastAt);
                    SkillControlDrDecision dr = SkillControlDrRules.Apply(dur, controlDr, drCount, nowDebuff - drLastAt);
                    if (dr.Immune)
                    {
                        LogControlDrSkip(ctx, c, p.DebuffKind, dr, "免控");
                        continue;
                    }
                    if (SkillControlDrRuntime.Record(drKey, dr.Count, nowDebuff)) LogControlDrCapacityReset();
                    targetDur = dr.Duration;
                    if (targetDur <= 0f)
                    {
                        // ratio 递减到 0（如 ratio=1 且 n≥2）：不施加 0 秒控制（避免空 SE/空组件）
                        LogControlDrSkip(ctx, c, p.DebuffKind, dr, "时长递减到 0");
                        continue;
                    }
                }
                MarkState markState = BeginMark(c, sem != null ? sem.Mark : null, nowDebuff, p);

                switch (p.DebuffKind)
                {
                    case SkillDebuffKind.Slow:
                    {
                        // D27 item10：slow/vuln/armor_break 时长硬帽 10s（作用于最终值：baseDur×被动×DR 之后；
                        // 钳点与 DdBuffs 尾门同源双保，RPC 收到的是已钳值）。
                        targetDur = SkillControlDurationCaps.ClampSlow(targetDur);
                        float pct = p.Value > 0f ? p.Value : SkillPayloadScaleRules.DefaultSlowPct;
                        DdEnemyDebuffs.ApplySlow(c, pct, targetDur);
                        applied++;
                        break;
                    }
                    case SkillDebuffKind.AttackSlow:
                    {
                        float pct = p.Value > 0f ? p.Value : SkillPayloadScaleRules.DefaultAttackSlowPct;
                        DdEnemyDebuffs.ApplyAttackSlow(c, pct, targetDur);
                        applied++;
                        break;
                    }
                    case SkillDebuffKind.Vulnerable:
                    {
                        dur = SkillControlDurationCaps.ClampVuln(dur);
                        float pct = p.Value > 0f ? p.Value : SkillPayloadScaleRules.DefaultVulnPct;
                        DdEnemyDebuffs.ApplyVulnerability(c, pct, dur);
                        applied++;
                        break;
                    }
                    case SkillDebuffKind.ArmorBreak:
                    {
                        // M2（P0-4）：破甲**不是控制**（SkillControlDrRules.IsControlKind 恒 false）⇒ 不吃 DR 递减，
                        // 与 vuln 分支同口径（本分支 targetDur 与 dur 恒同值，取 dur 保持与易伤分支字面一致）。
                        // 幅度钳制单源 ArmorBreakRules.ClampPct（ApplyArmorBreak 内部），缺省幅度与易伤同档。
                        dur = SkillControlDurationCaps.ClampArmorBreak(dur);
                        float pct = p.Value > 0f ? p.Value : SkillPayloadScaleRules.DefaultVulnPct;
                        DdEnemyDebuffs.ApplyArmorBreak(c, pct, dur);
                        applied++;
                        break;
                    }
                    case SkillDebuffKind.Root:
                    {
                        // 批 3 · S3 · P1-4（本批唯一 RPC+ZDO 项）：value ≥ 100 ⇒ 清零组件（存 100）；
                        // value &lt; 100 ⇒ 退化为 ApplySlow 同通道（不是「新组件按比例缩放」）。
                        // 落点裁决单源 = SkillRootRules.RouteOf（B3③）；时长走已过 DR 的 targetDur（IsControlKind 已注册 Root）。
                        float pct = p.Value > 0f ? p.Value : SkillRootRules.FullRootPct;
                        if (SkillRootRules.RouteOf(pct) == RootRoute.Component)
                        {
                            DdEnemyDebuffs.ApplyRoot(c, SkillRootRules.FullRootPct, targetDur);
                        }
                        else
                        {
                            DdEnemyDebuffs.ApplySlow(c, pct, targetDur);
                        }
                        applied++;
                        break;
                    }
                    case SkillDebuffKind.Stun:
                        if (DdEnemyDebuffs.ApplyStun(c, ctx.Caster, targetDur)) applied++;
                        break;
                    case SkillDebuffKind.Taunt:
                        if (DdEnemyDebuffs.ApplyTaunt(c, ctx.Caster, targetDur)) applied++;
                        break;
                    case SkillDebuffKind.Dot:
                    {
                        // Q15（片 4c-1）：dot 幅度**统一读 scale** —— 与 `kind=dot` 的 ExecuteDot（:770 附近
                        // 同一条 ComputePayloadCoeff + DefaultDotTickScale 兜底）完全同口径。
                        // 删除旧口径对 `value` 的两种读法（≤5 当系数乘投送倍率、>5 当绝对点数），
                        // 消除「同名减益幅度键 dot 上是伤害系数、其它 stat 上是控制幅度」的双义。
                        // 未写 scale ⇒ 回退 SkillPayloadScaleRules.DefaultDotTickScale（0.35），与 dot 块一致。
                        // 副倍率不参与：`apply_debuff` 的 per-kind 白名单不含 ratio（写写侧就拒红）⇒ 恒传 0（= 规则层的 1）。
                        float coeff = SkillPayloadScaleRules.ComputePayloadCoeff(
                            p.Scale, 0f, damageScaleMultiplier, SkillPayloadScaleRules.DefaultDotTickScale);
                        SkillDamageResult dotDmg;
                        if (ctx.Plan.DmgScale > 0f)
                        {
                            dotDmg = CombatDamageApplier.ComputeSkillDamage(ctx.Soul, ctx.Skill, ctx.Plan, coeff, "damage");
                        }
                        else
                        {
                            // 无 dmg_scale 的行：走「技能强度 × 系数」合成（coeff 已含投送倍率 ⇒ 此处不再乘第二次）。
                            float power = SkillDamageCalculator.SkillPower(ctx.Soul.Level, ctx.Soul.RingsAbsorbed);
                            float raw = power * coeff;
                            string elem = ctx.Skill != null ? (ctx.Skill.Element ?? "") : "";
                            float elemBonusPct = DouluoPlugin.CfgElementBonusPct != null ? Mathf.Max(0f, DouluoPlugin.CfgElementBonusPct.Value) : 20f;
                            string normElem = SkillDamageCalculator.NormalizeElementAffix(elem);
                            float elemBonus = normElem.Length > 0 ? raw * (elemBonusPct / 100f) : 0f;
                            dotDmg = new SkillDamageResult(raw, "damage", elemBonus, normElem);
                        }
                        string src = (string.IsNullOrEmpty(ctx.Plan.SkillId) ? ctx.Plan.NameBase : ctx.Plan.SkillId) + ":debuff_dot";
                        // G18 改造槽（W3-2）：debuff-dot 的每跳基数吃目标乘区（设计 §6.2 #7）。
                        // 空表/无匹配 ⇒ 位级 1.0f ⇒ 短路跳过 Scale。
                        // G21 C3-3：处决窗口因子折入同一目标池（施加时快照）。
                        float targetModifier = 1f;
                        SkillDamageResult debuffTick = targetModifier != 1f ? dotDmg.Scale(targetModifier) : dotDmg;
                        DdPrimitiveDot.Apply(c, ctx.Caster, src, debuffTick, dur, 1f, null);
                        applied++;
                        break;
                    }
                }

                applied += AccumulateMark(ctx, c, p, sem != null ? sem.Mark : null, markState, nowDebuff, damageScaleMultiplier);
            }
            return applied;
        }

        private static int ExecuteCleanse(
            SkillExecutionContext ctx,
            PayloadPlan p,
            IReadOnlyList<Character> targets,
            Vector3 impactCenter,
            PayloadSemantics sem)
        {
            List<Player> recipients = ResolveFriendlyPlayers(ctx, targets, impactCenter, p.Radius);
            int total = 0;

            for (int i = 0; i < recipients.Count; i++)
            {
                Player ally = recipients[i];
                if (ally == null || ally.IsDead()) continue;

                if (ally == ctx.Caster || ally.IsOwner())
                {
                    // R3a2：`cleanse_tag` 生产者已删 ⇒ 标签过滤恒 null（按 scope 全清，旧路径）
                    total += SkillCleanse.Apply(ally, p.CleanseScope, p.Count, null);
                }
                else
                {
                    long peer = CoopSyncManager.PeerIdOf(ally);
                    if (peer != 0L)
                    {
                        // 13b1（D2）：标签过滤必须跟着过网；R3a2 后生产者已删 ⇒ 恒 null（与本地同口径）
                        CoopSyncManager.SendCleanseAlly(peer, p.CleanseScope, p.Count, null);
                        total++;
                    }
                }
            }
            return total;
        }

        private static int ExecuteBreakTerrain(SkillExecutionContext ctx, PayloadPlan p, Vector3 impactCenter)
        {
            Vector3 center = ctx.Selection != null && ctx.Selection.IsSphereQuery
                ? ctx.Selection.SphereCenter
                : impactCenter;
            float baseRadius = p.Radius > 0f
                ? p.Radius
                : (ctx.Plan.Targeting.Radius > 0f ? ctx.Plan.Targeting.Radius : 5f);
            float radius = baseRadius * Mathf.Max(0.1f, ctx.RadiusMultiplier);
            float mult = p.HasTerrainMult ? Mathf.Max(0.1f, p.TerrainMult) : 1f;
            float terrainDmg = 5000f * mult;
            // 11 refine#3 G1②：类别掩码必须真的传下去 —— 此前恒走默认 All，
            // 导致 `break_terrain:mask=tree` 解析出来了却没有消费端（解析≠消费）。
            // 缺省（未声明 mask）= All = 旧行为（球内树/石/矿全吃），基线零变化。
            SkillTerrainMask mask = p.HasTerrainMask ? p.TerrainMask : SkillTerrainMask.All;
            return SkillTargetProvider.DamageTerrain(ctx.Caster, center, radius, terrainDmg, p.TypeRaw, mask);
        }

        private static int ExecuteSetCooldownOrFlag(SkillExecutionContext ctx, PayloadPlan p)
        {
            if (string.IsNullOrEmpty(p.FlagRaw)) return 0;

            SkillPrimitiveRunner.SetFlag(ctx.Soul, p.FlagRaw, p.Value, p.Cooldown);

            string flag = p.FlagRaw.Trim();
            // R2-D1/C19：四个冷却字面量不再在本处硬编码 —— 单源 SkillCooldownFlagVocabulary
            // （词表 → lint 值域 → 编辑器下拉 → 本处运行时判定同一张表；以前这里是全仓唯一的「真相」，
            // 于是 flag 拼错既没人拦也没人提示，运行时静默当一个自由标记存进 dd_flag）。
            SkillCooldownFlag cdFlag;
            bool hasCdFlag = SkillCooldownFlagVocabulary.TryParse(flag, out cdFlag);
            bool isSet = hasCdFlag && SkillCooldownFlagVocabulary.IsSet(cdFlag);
            bool isReset = hasCdFlag && SkillCooldownFlagVocabulary.IsReset(cdFlag);

            // M8-10 G37：作用域不是「自己」时走跨技路径（缺省 self ⇒ 下面逐字节旧行为）
            if (p.CdScope != SkillCostRules.CdScope.Self && (isSet || isReset))
            {
                return ApplyCrossSkillCooldown(ctx, p, isSet);
            }

            if (isSet && p.Cooldown >= 0f && ctx.Skill != null)
            {
                ctx.Soul.SetCooldown(ctx.Skill.Order, p.Cooldown);
            }
            else if (isReset && ctx.Skill != null)
            {
                ctx.Soul.Cooldowns.Remove(ctx.Skill.Order);
            }
            return 1;
        }

        /// <summary>
        /// G37 跨技冷却：按槽位 / 流派 / 冷却组标签 / 全部，把 CD 写到（或清掉/增减）其它已学主动技上。
        /// `flag` 决定动作缺省值（set_cd ⇒ Set、reset_cd ⇒ Reset），显式 `cd_op` 优先（可写 add 做增减）。
        /// 存储口径不变：仍写 dd_cd（以 Order 为键），不新增存档键、不发 RPC。
        /// </summary>
        private static int ApplyCrossSkillCooldown(SkillExecutionContext ctx, PayloadPlan p, bool isSet)
        {
            if (ctx == null || ctx.Soul == null || ctx.Skill == null) return 0;
            SkillCostRules.CdOp op = p.CdOp;
            bool explicitOp = p.CdOp != SkillCostRules.CdOp.Set;
            if (!explicitOp) op = isSet ? SkillCostRules.CdOp.Set : SkillCostRules.CdOp.Reset;
            float value = op == SkillCostRules.CdOp.Shift ? p.Value : p.Cooldown;

            List<LearnedSkill> learned = SkillSystem.ParseLearned(ctx.Soul.LearnedSkills);
            int affected = 0;
            for (int i = 0; i < learned.Count; i++)
            {
                LearnedSkill other = learned[i];
                if (other == null || other.Type != "active") continue;

                SkillPrimitivePlan otherPlan;
                SkillPrimitiveRunner.TryGetPlan(other, out otherPlan);
                string school = otherPlan != null ? otherPlan.School : "";
                string group = otherPlan != null && otherPlan.Extras != null ? otherPlan.Extras.CooldownGroup : "";
                if (!SkillCostRules.ScopeMatches(p.CdScope, p.CdScopeValue, ctx.Skill.Order, other.Order, school, group)) continue;

                float newCd = SkillCostRules.ApplyCdOp(op, value, ctx.Soul.GetCooldown(other.Order));
                if (newCd < 0f)
                {
                    ctx.Soul.Cooldowns.Remove(other.Order);
                }
                else
                {
                    // 已是成品秒数（Set 沿用 p.Cooldown 的定义值，Shift 已在剩余上加减），不再二次减 CDR
                    ctx.Soul.SetCooldownAfterCdr(other.Order, newCd);
                }
                affected++;
            }
            return affected > 0 ? affected : 1;
        }

        /// <summary>
        /// C 波 · S4 · C3：`damage_redirect` 效果块的执行端 —— **只登记本体状态**，不造成任何伤害。
        ///
        /// <para>为什么不在施放时打伤害：这句技能的语义是「我受伤时把伤害转出去」（被动式），
        /// 真正结算发生在 <c>CombatPatches.PatchCombatVictimDefense</c> 的受击链里（顺序见规格 §3.3-4）。
        /// 本函数只回答「从今以后我受伤时按什么规格转」。返回 1 = 登记成功（用于施放链的受影响计数）。</para>
        ///
        /// <para><b>生效时长</b>：取投送层 <c>delivery.Duration</c>（同 C14 `ally_damage_share` 的单源先例）。
        /// 五键里没有 `duration`（R3 定稿），所以 `instant` 形态（时长恒 0）⇒ 永久，直到下一次重定向覆盖或退世界。
        /// 开关载体（荆棘领域 / 工坊领域，v4 形态 = persistent_zone + toggle_origin=1，zone.duration=0）同样永久，
        /// 但多了「再按关断 ⇒ <c>DamageRedirectRuntime.ClearFor</c> 按身份摘档案」这条结束路。
        /// 这条口径已登入施工报告「偏差与挂账」。</para>
        /// <para><b>皮肤归属</b>：领域载体自带领域法阵 ⇒ 不另建 <see cref="DdDamageRedirectAura"/>（否则叠两圈）；
        /// 判据单源 <see cref="DamageRedirectRules.ShouldSpawnAura"/>，只影响视觉，不影响档案登记与关断清账。</para>
        /// </summary>
        private static int ExecuteDamageRedirect(SkillExecutionContext ctx, PayloadPlan p)
        {
            if (ctx == null || ctx.Caster == null || ctx.Soul == null || p == null) return 0;
            if (!ForgePreviewRules.ShouldTouchLocalBody(SkillChoreography.SuppressFor(ctx.Caster))) return 0;

            RedirectParams parsed;
            string error;
            if (!RedirectParams.TryParse(p.RawParams, out parsed, out error))
            {
                // 语法层已经硬拒过一道（CheckPayloadExtensions），跳到这里只可能是手改 json/运行期构造；
                // 不静默回落咸默模式：直接报 WARN 并且不登记（作者能看出「没生效」）。
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[Redirect] payload parse failed skill="
                        + (ctx.Plan != null ? ctx.Plan.SkillId : "?") + " : " + error);
                }
                return 0;
            }

            float duration = ctx.Plan != null && ctx.Plan.Delivery != null ? ctx.Plan.Delivery.Duration : 0f;
            // Stage D：元素串单源（ctx.Element 优先，空走 SoulSkillFx.InferElementFromPlan）与魂环年份（外圈色用；
            // ctx.Skill 拿不到时传 0，视觉回退元素色）。半径不加乘：Register 直接存 parsed.RadiusMeters（与 TryRedirect 消费同源）。
            string redirectElement = !string.IsNullOrEmpty(ctx.Element) ? ctx.Element : SoulSkillFx.InferElementFromPlan(ctx.Plan);
            int redirectRingYear = ctx.Skill != null ? SkillSystem.EffectiveRingYear(ctx.Soul, ctx.Skill) : 0;
            // D7（工坊领域改开关型）：登记时带上本技身份——开关关断时只能按它对号摘（单槽语义下
            // 不报身份就会「关本技顺手废掉荆棘领域」）。身份取最终 plan 的 SkillId（与开关账本同一键源）。
            // 皮肤归属：投送形态为 persistent_zone（领域开关载体，自带领域法阵）时不再另建重定向法阵，
            // 否则叠两圈（判据单源 DamageRedirectRules.ShouldSpawnAura）。
            // 档案照登记、照清：只影响皮肤，不影响转伤与开关关断清账。
            bool redirectSpawnAura = DamageRedirectRules.ShouldSpawnAura(
                ctx.Plan != null && ctx.Plan.Delivery != null ? ctx.Plan.Delivery.Kind : SkillDelivery.Instant);
            DamageRedirectRuntime.Register(ctx.Caster, ctx.Soul, parsed, duration, Time.time,
                ctx.Plan != null ? ctx.Plan.SkillId : "", redirectElement, redirectRingYear, redirectSpawnAura);
            return 1;
        }

        private static int ExecuteAllyDamageShare(SkillExecutionContext ctx, PayloadPlan p, IReadOnlyList<Character> targets)
        {
            // 模块组装化批 B5b：`special_handler=ally_damage_share` 已硬退役（注册表不再登记它），
            // 分摊能力的唯一入口就是载荷本身 —— 开侧直调共享处理器（行为与退役前「已注册」分支逐位一致），
            // 处理器逐条拒（如本发无合格同伴）时再落下面的降级守护。
            if (AllyDamageShareRuntime.ExecuteFromPayload(ctx, p))
            {
                return 1;
            }

            // 未装配工单 05 共享处理器时：提供安全的降级守护（全抗 + 轻量护盾）
            float ratio = p.Ratio > 0f ? Mathf.Clamp01(p.Ratio) : 0.3f;
            float dur = ctx.Plan.Delivery.Duration > 0f
                ? ctx.Plan.Delivery.Duration
                : (ctx.Plan.Delivery.ReactiveWindow > 0f ? ctx.Plan.Delivery.ReactiveWindow : 6f);
            float resBonus = Mathf.Clamp(ratio * 50f, 5f, 35f);
            float shieldAmt = Mathf.Max(20f, ctx.Caster.GetMaxHealth() * ratio * 0.25f);
            string sourceBase = "skill:degraded:ally_share:" + (string.IsNullOrEmpty(ctx.Plan.SkillId) ? ctx.Plan.NameBase : ctx.Plan.SkillId);

            List<Player> recipients = ResolveFriendlyPlayers(ctx, targets, ctx.Origin, p.Radius);
            int applied = 0;
            for (int i = 0; i < recipients.Count; i++)
            {
                Player ally = recipients[i];
                if (ally == null || ally.IsDead()) continue;
                if (ally == ctx.Caster)
                {
                    // 27g：试放抑制态跳过降级守护本体挂账（全抗 + 护盾走 DdBuffs.ApplyShield 叶门）；对靶/他人保留
                    if (!ForgePreviewRules.ShouldTouchLocalBody(SkillChoreography.SuppressFor(ctx.Caster))) continue;
                    ctx.Soul.Ledger.Apply(new StatusRequest
                    {
                        SourceKey = sourceBase + ":res",
                        DisplayName = "守护分摊(降级)",
                        SourceLabel = ctx.Plan.NameBase,
                        Stat = StatusStat.ResAllPct,
                        Value = resBonus,
                        Duration = dur
                    }, Time.time);
                    DdBuffs.ApplyShield(ctx.Soul, ctx.Caster, sourceBase + ":shield", "守护护盾(降级)", shieldAmt, dur);
                    applied++;
                }
                else
                {
                    long peer = CoopSyncManager.PeerIdOf(ally);
                    if (peer != 0L)
                    {
                        CoopSyncManager.SendApplyAllyBuff(
                            peer, StatusStat.ResAllPct, resBonus, dur, 1, "守护分摊(降级)", ctx.Plan.NameBase, sourceBase + ":res");
                        applied++;
                    }
                }
            }

            if (DouluoPlugin.Log != null)
            {
                DouluoPlugin.Log.LogInfo("[PrimitiveRunner] ally_damage_share 未注册，已启用降级守护 ratio=" + ratio.ToString("0.00"));
            }
            DouluoPlugin.ShowMsg((string.IsNullOrEmpty(ctx.DisplayName) ? "魂技" : ctx.DisplayName) + "：已启用降级守护（全抗+" + resBonus.ToString("0") + "%）");
            return applied;
        }

        /// <summary>
        /// 友方接收者名单（heal/buff/cleanse/ally_share 四个调用点共用，单源）。
        /// <para><b>片 4c-4 口径</b>（findings §四「友方追加」）：① 半径查询结果先入（payload radius &gt; 0 时）；
        /// ② 选区友方**追加**到尾部（此前只在 payloadRadius==0 且 targeting=allies/self 时才看选区，
        /// 半径查询一旦有值就把选区整份**替换**掉了）；③ 选区扫描不再按 targeting 形态限制；
        /// ④ 名单为空且非 allies 形态时兜底把自己放进名单，并给一次 HUD 提示（同一技能按窗口节流）。</para>
        /// </summary>
        private static List<Player> ResolveFriendlyPlayers(
            SkillExecutionContext ctx,
            IReadOnlyList<Character> targets,
            Vector3 center,
            float payloadRadius)
        {
            var result = new List<Player>();
            if (payloadRadius > 0f)
            {
                SkillTargetSelection sphere = SkillTargetProvider.QuerySphereCharacters(
                    ctx.Caster, center, payloadRadius * Mathf.Max(0.1f, ctx.RadiusMultiplier));
                SkillAllyRecipientRules.AppendDistinct(result, FriendlyPlayersOf(ctx.Caster, sphere.FriendlyCharacters));
            }

            // 选区友方**追加**（不再被 targeting 形态/半径分支挡在门外）
            if (targets != null)
            {
                var selected = new List<Player>();
                for (int i = 0; i < targets.Count; i++)
                {
                    if (targets[i] is Player p && SkillTargetSnapshot.IsFriendlyTarget(ctx.Caster, p)) selected.Add(p);
                }
                SkillAllyRecipientRules.AppendDistinct(result, selected);
            }

            if (result.Count == 0 && ctx.Plan.Targeting.Kind != SkillTargeting.AlliesRadius && ctx.Caster != null && !ctx.Caster.IsDead())
            {
                result.Add(ctx.Caster);
                NotifyFriendlyFallback(ctx);
            }
            return result;
        }

        private static List<Player> FriendlyPlayersOf(Character caster, IReadOnlyList<Character> characters)
        {
            var players = new List<Player>();
            if (characters == null) return players;
            for (int i = 0; i < characters.Count; i++)
            {
                if (characters[i] is Player p && SkillTargetSnapshot.IsFriendlyTarget(caster, p)) players.Add(p);
            }
            return players;
        }

        // 片 4c-4 兜底提示节流（本地化债 C12：硬编码中文提示，与全仓 ShowMsg 同口径；待统一走 Localization）
        private static float s_lastFriendlyFallbackAt = float.NegativeInfinity;
        private static string s_lastFriendlyFallbackSkill = "";

        private static void NotifyFriendlyFallback(SkillExecutionContext ctx)
        {
            float now = Time.time;
            string skillId = ctx.Plan != null
                ? (string.IsNullOrEmpty(ctx.Plan.SkillId) ? ctx.Plan.NameBase : ctx.Plan.SkillId)
                : "";
            if (SkillAllyRecipientRules.ShouldSuppressFallbackNotice(now, s_lastFriendlyFallbackAt, skillId, s_lastFriendlyFallbackSkill)) return;
            s_lastFriendlyFallbackAt = now;
            s_lastFriendlyFallbackSkill = skillId ?? "";
            DouluoPlugin.ShowMsg((string.IsNullOrEmpty(ctx.DisplayName) ? "魂技" : ctx.DisplayName) + "：未找到友方目标，效果只作用于自身");
        }

        internal static void ApplyElementalStatuses(Character target, string skillElement, string explicitPayloadType)
        {
            if (target == null || target.IsDead()) return;
            if (!string.IsNullOrEmpty(skillElement))
            {
                CombatDamageApplier.ApplyElementStatus(target, skillElement);
            }
            if (!string.IsNullOrEmpty(explicitPayloadType)
                && !string.Equals(explicitPayloadType, skillElement, StringComparison.OrdinalIgnoreCase)
                && (explicitPayloadType == "fire" || explicitPayloadType == "frost" || explicitPayloadType == "poison"))
            {
                CombatDamageApplier.ApplyElementStatus(target, explicitPayloadType);
            }
        }

        // ============================================================================================
        // M8-11 语义状态：标记层数（每目标一份，随对象回收；免疫窗口/驱散标签随 R3a2 五键删）
        // ============================================================================================

        private sealed class MarkState
        {
            public int Stacks;
            public float ExpireAt;
        }

        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Character, Dictionary<string, MarkState>> s_marks =
            new System.Runtime.CompilerServices.ConditionalWeakTable<Character, Dictionary<string, MarkState>>();

        // M5（P0-7 / B6）：盟友次数不生效的一次性 WARN 闩（整个会话只说一次，禁每发刷屏）。
        private static bool s_allyChargesWarned;

        /// <summary>
        /// M5（P0-7，B6 已拍板「本批仅自身」）：次数型 buff 命中**远端队友**时，`DdApplyAllyBuff` 的 RPC 签名
        /// 不带 `Charges` ⇒ 队友侧条目退化为按时长（扩 RPC = 换包边界，归后续单）。这里说一次人话（once 闩）；
        /// 作者面提示归 lint 黄 `ally_charges_unsupported`，两处不重复报。
        /// </summary>
        private static void WarnAllyChargesUnsupportedOnce(SkillExecutionContext ctx, StatusStat stat)
        {
            if (s_allyChargesWarned) return;
            s_allyChargesWarned = true;
            if (DouluoPlugin.Log == null) return;
            string skill = (ctx != null && ctx.Plan != null)
                ? (string.IsNullOrEmpty(ctx.Plan.SkillId) ? ctx.Plan.NameBase : ctx.Plan.SkillId)
                : "?";
            DouluoPlugin.Log.LogWarning("[Buff] attack_charges 仅对自身生效：技能「" + skill + "」给队友施加的次数 buff（"
                + SkillBuffVocabulary.ToWire(stat) + "）在队友侧退化为按时长（RPC 不带次数，B6；扩 RPC 归后续单）");
        }

        /// <summary>
        /// C32 控制递减（W2b-2）跳过日志：“本次没施加”必须如实可见（免控 / 时长递减到 0 两种）。
        /// 设计 §5.2「免控 ⇒ 跳过施加（不施加，日志如实）」；只在本端打一行 Info，零同步。
        /// </summary>
        private static void LogControlDrSkip(
            SkillExecutionContext ctx, Character target, SkillDebuffKind kind, SkillControlDrDecision dr, string reason)
        {
            if (DouluoPlugin.Log == null) return;
            string skill = ctx != null && ctx.Plan != null
                ? (string.IsNullOrEmpty(ctx.Plan.SkillId) ? ctx.Plan.NameBase : ctx.Plan.SkillId)
                : "?";
            DouluoPlugin.Log.LogInfo("[ControlDr] " + reason + "：技能=" + skill
                + " 目标=" + (target != null ? target.name : "?")
                + " 种类=" + SkillDebuffVocabulary.ToWire(kind)
                + " 第" + dr.Count + "次 乘数=" + dr.Factor.ToString("0.###")
                + (dr.AnyDirty ? "（配置含脏值，已按中性回落）" : ""));
        }

        /// <summary>C32 控制递减（W2b-2）：账本撞上限被整表清空时的如实警告（递减计数会从第 1 次重新开始）。</summary>
        private static void LogControlDrCapacityReset()
        {
            if (DouluoPlugin.Log == null) return;
            DouluoPlugin.Log.LogWarning("[ControlDr] 账本条目达到上限 " + SkillControlDrRuntime.MaxEntries
                + "，已整表清空（各目标递减计数将从第 1 次重新开始）；请核查是否有异常刷怪/长会话残留");
        }

        /// <summary>标记：取得（或创建）目标身上的标记状态，并按本次 duration 续命。</summary>
        private static MarkState BeginMark(Character target, MarkRuleSpec spec, float now, PayloadPlan p)
        {
            if (target == null || spec == null || string.IsNullOrEmpty(spec.Name)) return null;
            var map = s_marks.GetOrCreateValue(target);
            MarkState state;
            if (!map.TryGetValue(spec.Name, out state) || state == null)
            {
                state = new MarkState();
                map[spec.Name] = state;
            }
            // 顺序契约（refine#2 P0-2）：先判过期清零，再续 ExpireAt ——
            // 反过来写会让过期判定永远为假（TTL 形同死代码）。
            if (MarkRules.IsExpired(state.ExpireAt, now)) state.Stacks = 0;
            float ttl = p != null && p.Duration > 0f ? p.Duration : 10f;
            state.ExpireAt = now + ttl;
            return state;
        }

        /// <summary>标记累积；达到阈值则引爆（返回 1 表示本次产生了引爆伤害）。</summary>
        private static int AccumulateMark(
            SkillExecutionContext ctx,
            Character target,
            PayloadPlan p,
            MarkRuleSpec spec,
            MarkState state,
            float now,
            float damageScaleMultiplier)
        {
            if (target == null || spec == null || state == null) return 0;
            // 过期清零已在 BeginMark（续命之前）完成，这里只做累积（避免 TTL 判定被续命掩盖）
            int newStacks;
            bool detonate;
            MarkRules.TryAccumulate(state.Stacks, spec.StacksPerHit, spec.Threshold, out newStacks, out detonate);
            state.Stacks = newStacks;
            if (!detonate) return 0;

            DetonateMark(ctx, target, p, spec, damageScaleMultiplier);
            return 1;
        }

        private static void DetonateMark(
            SkillExecutionContext ctx,
            Character target,
            PayloadPlan p,
            MarkRuleSpec spec,
            float damageScaleMultiplier)
        {
            if (target == null || target.IsDead() || spec == null) return;
            string primaryType = p != null && p.HasDamageType
                ? SkillDamageTypeVocabulary.ToWire(p.DamageType)
                : "damage";
            float scale = Mathf.Max(0.1f, damageScaleMultiplier);

            SkillDamageResult dmg;
            if (spec.BlastScale > 0f)
            {
                dmg = CombatDamageApplier.ComputeSkillDamage(ctx.Soul, ctx.Skill, ctx.Plan, spec.BlastScale * scale, primaryType);
            }
            else if (spec.BlastFlat > 0f)
            {
                dmg = new SkillDamageResult(spec.BlastFlat * scale, primaryType, 0f, "");
            }
            else
            {
                return; // 未配引爆伤害：只做层数计数（服主可只用层数做条件）
            }

            try
            {
                using (SkillHitScope.Enter())
                {
                    var hit = new HitData();
                    CombatDamageApplier.WriteDamage(hit, dmg);
                    hit.m_point = target.transform.position + Vector3.up * 1.2f;
                    hit.m_dir = ctx.Forward;
                    hit.m_hitType = HitData.HitType.PlayerHit;
                    // 片 B6-c（D2）：引炸也是同一次投送产出的伤害 ⇒ 同口径标远程（与上面主伤害点单源同字段）。
                    if (ctx.MarkHitsAsRanged) hit.m_ranged = true;
                    hit.m_skill = Skills.SkillType.ElementalMagic;
                    hit.SetAttacker(ctx.Caster);
                    target.Damage(hit);
                    ctx.RecordActualHit(target);
                }
                ApplyElementalStatuses(target, dmg.ElementType, p != null && p.HasDamageType ? primaryType : null);
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[PayloadExecutor] mark detonate failed: " + e.Message);
            }
        }
    }

    /// <summary>
    /// M8-11：`first_tick_delay` 的延迟起跳移植层。DoT 组件固定「施加后一个 interval 起跳」，
    /// 故把施加动作本身延后 `delay - interval` 秒（总时长已等量裁剪），首跳因此落在声明时刻。
    /// 只在声明了 `first_tick_delay` 且大于 interval 时创建；缺省路径不产生任何组件（旧行为零变化）。
    /// </summary>
    public sealed class DdDeferredDot : MonoBehaviour
    {
        // refine#10 ③：待起跳队列（纯核心 DeferredDotQueue，同键上限淘汰最老 + 退世界一键清空）。
        // 键 = 「目标实例 id|来源键」：淘汰只动同键最老，绝不残杀别的目标/来源的待起跳项。
        private static readonly DeferredDotQueue<DdDeferredDot> s_pending = new DeferredDotQueue<DdDeferredDot>();

        // 上限淘汰的人话提示节流（「坏值只吵一次」范式，只吵一次不刷屏）
        private static bool s_capWarned;

        private Character _target;
        private Player _attacker;
        private string _sourceKey;
        private SkillDamageResult _tickDamage;
        private float _duration;
        private float _interval;
        private string _element;
        private float _fireAt;

        /// <summary>当前待起跳项数（自检/性能预算用）。</summary>
        public static int PendingCount { get { return s_pending.Count; } }

        /// <summary>
        /// 退世界清场（refine#10 ③，refine#11 B4 补全）：由 <see cref="SkillPrimitiveRunner.ResetOnExitWorld"/>
        /// 统一调用，两层都清：
        ///  1. **未起跳的队列项**（本类持有）——连物体一起销毁；
        ///  2. **已经 Apply 到目标身上的 `DdPrimitiveDot` 组件**（见 <see cref="ClearAppliedDots"/>）——
        ///     它们挂在角色身上、不随队列清空而消失，必须显式拆，否则会带着上个世界的施法者/伤害快照继续跳。
        /// </summary>
        public static void ClearAll()
        {
            // refine#12 新2：跨世界复位「只吵一次」节流（照 SkillCastFailureFeedback.Reset 惯例）——
            // 新世界重新计一次提示机会，否则上个世界的连点告警会把这个世界的同类告警吞掉。
            s_capWarned = false;

            var pending = s_pending.Clear();
            for (int i = 0; i < pending.Count; i++)
            {
                var comp = pending[i];
                if (comp == null) continue;
                UnityEngine.Object.Destroy(comp.gameObject);
            }
            ClearAppliedDots();
        }

        /// <summary>
        /// 拆掉全场所有已 Apply 的 DoT 组件（退世界清场第二层）。返回拆掉的组件数。
        /// 口径：`DdPrimitiveDot` 挂在目标 Character 身上，世界卸载时通常随 ZDO 一起走，
        /// 但「同世界内重载/切场景」与「组件残留」场景不能靠这条兜底，所以这里显式扫一遍。
        /// 不碰 07 的组件本体（只按类型取组件再 Destroy），行为零改变。
        /// </summary>
        public static int ClearAppliedDots()
        {
            int removed = 0;
            try
            {
                var all = Character.GetAllCharacters();
                if (all == null) return 0;
                for (int i = 0; i < all.Count; i++)
                {
                    var c = all[i];
                    if (c == null) continue;
                    var dots = c.GetComponents<DdPrimitiveDot>();
                    if (dots == null) continue;
                    for (int k = 0; k < dots.Length; k++)
                    {
                        if (dots[k] == null) continue;
                        // refine#12 新3：退世界清场必须**当帧**销毁 —— Destroy 只是排队到帧末，
                        // 而世界卸载/切场景会在同一帧把对象一起带走，排队项可能来不及执行（残留到新世界）。
                        // 运行时其它路径（起跳、上限淘汰）仍用 Destroy：帧内安全，且不打断正在遍历的组件列表。
                        UnityEngine.Object.DestroyImmediate(dots[k]);
                        removed++;
                    }
                }
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[DeferredDot] clear applied dots failed: " + e.Message);
            }
            return removed;
        }

        public static void Apply(
            Character target,
            Player attacker,
            string sourceKey,
            SkillDamageResult tickDamage,
            float duration,
            float interval,
            string extraElement,
            float delaySeconds)
        {
            if (target == null || target.IsDead() || duration <= 0f) return;
            try
            {
                var go = new GameObject("dd_deferred_dot");
                var comp = go.AddComponent<DdDeferredDot>();
                comp._target = target;
                comp._attacker = attacker;
                comp._sourceKey = sourceKey;
                comp._tickDamage = tickDamage;
                comp._duration = duration;
                comp._interval = interval;
                comp._element = extraElement;
                comp._fireAt = Time.time + Mathf.Max(0f, delaySeconds);

                // refine#10 ③：同键超上限 → 淘汰最老（照 09 召唤同来源范式，只动同键）
                string key = target.GetInstanceID().ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "|" + (sourceKey ?? "");
                var evicted = s_pending.Enqueue(key, comp, 0);
                if (evicted.Count > 0 && !s_capWarned)
                {
                    // 照「坏值只吵一次」范式：连点/多层 DoT 超上限是用法问题，提示一次即可，不刷屏
                    s_capWarned = true;
                    if (DouluoPlugin.Log != null)
                    {
                        DouluoPlugin.Log.LogWarning("[DeferredDot] 同一目标+来源的待起跳项超过上限 "
                            + DeferredDotRules.DefaultCap + " 个，已淘汰最老的一个（后续同类提示不再重复）");
                    }
                }
                for (int i = 0; i < evicted.Count; i++)
                {
                    if (evicted[i] == null) continue;
                    UnityEngine.Object.Destroy(evicted[i].gameObject);
                }
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[DeferredDot] schedule failed: " + e.Message);
            }
        }

        void Update()
        {
            // refine#10 ③：目标/施法者引用失效（已死/已卸载/退场）→ 提前回收，不白等到点
            if (DeferredDotRules.ShouldRecycleEarly(_target != null, _target != null && !_target.IsDead(), _attacker != null))
            {
                Recycle();
                return;
            }
            if (Time.time < _fireAt) return;

            Character target = _target;
            Player attacker = _attacker;
            string sourceKey = _sourceKey;
            SkillDamageResult tickDamage = _tickDamage;
            float duration = _duration;
            float interval = _interval;
            string element = _element;

            Recycle();
            try
            {
                DdPrimitiveDot.Apply(target, attacker, sourceKey, tickDamage, duration, interval, element);
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[DeferredDot] apply failed: " + e.Message);
            }
        }

        private void Recycle()
        {
            s_pending.Remove(this);
            UnityEngine.Object.Destroy(gameObject);
        }

        void OnDestroy()
        {
            // 兜底：任何路径销毁了物体，队列登记都要跟着走（防悬空引用）
            s_pending.Remove(this);
        }
    }
}
