using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace DouluoDalu
{
    public delegate bool SkillSpecialHandlerCallback(SkillExecutionContext context);

    public sealed class SkillExecutionContext
    {
        public Player Caster;
        public SoulState Soul;
        public SkillPrimitivePlan Plan;
        public LearnedSkill Skill;
        public ResolvedSkill Resolved;
        public PassiveScopeModifier ScopeModifier;
        public SkillTargetSelection Selection;
        public Vector3 Origin;
        public Vector3 Forward;
        public Vector3 AimPoint;
        /// <summary>
        /// G1 地图远程选点（null = 本发技能不吃地图点）。施放时由
        /// <see cref="SkillTargetProvider.ResolveMapPoint"/> 填（已按「技能声明 map_point=1 且确有选点」门控），
        /// 引导期重查与波次选敌直接复用本字段，保证「一发技能只解析一次地图点」。
        /// </summary>
        public Vector3? MapPoint;
        public float RadiusMultiplier = 1f;
        public float ControlDurationMultiplier = 1f;
        /// <summary>
        /// M1-b（B4 方案①）：本次施放的真单位召唤质量倍率（1f = 中性）。
        /// 只由主施放链（本类 <see cref="Execute"/> 构造 ctx 处）按「本技所在魂环」求值写入；
        /// 关闭载荷（off_payloads）直构 ctx 不经过本处 ⇒ 恒 1f —— 规格 §1.3 显式「off_payloads 不吃质量」。
        /// </summary>
        public float SummonQualityMult = 1f;
        public float StaggerMultiplier = 1f;
        public int EffectiveSlot = 1;
        public string DisplayName = "";
        public string Element = "";
        /// <summary>
        /// 片 B6-c（D2）：本次投送产出的 HitData 一律显式标**远程命中**（`m_ranged = true`）。
        /// <para>为什么：受击投送的目标是**攻击者**——PvE 下是怪，PvP 下是敌对玩家。对敌对玩家出伤时，
        /// 对方的 `PassiveRuntime.TriggerReflectOnHitTaken` 只反**近战**命中（`if (hit.m_ranged) return;`），
        /// 若我们的投送标 m_ranged=false，对方反伤会打回来→我们的受击链再跑一次（多计划/多层级时就是反击回环）；
        /// 与反射伤害自身恒定 `m_ranged=true`（阻断后继链式反伤）同一口径。</para>
        /// <para>默认 false = 其它所有投送路径逐位不变；唯一写入点 = `SkillReactiveDelivery.BuildContext`。</para>
        /// </summary>
        public bool MarkHitsAsRanged;

        /// <summary>
        /// M8-10：本次施放处于引导期时「已引导秒数」（非引导恒 0）。
        /// 效果块级 `scaleByChannel` 曲线的横坐标，引导每 tick/释放前由通道写入；0 ⇒ 曲线倍数 1 = 旧行为。
        /// </summary>
        public float ChannelSeconds;
        /// <summary>
        /// M8-10：本次施放首扣的魂力（引导技在 <see cref="SkillSystem.CastSkill"/> 里扣的前置费）。
        /// 打断退费比例的基数之一（另加引导期逐 tick drain），非引导技不使用。
        /// </summary>
        public float CastSpiritSpent;
        /// <summary>
        /// G41 层 2（12 单 d 片）：本地演出 vfx 预设覆盖（schema §6 S8/§7.2）。
        /// "" = 不覆盖（旧行为）；P2-7 起主计划 = def.VfxPreset，真身态变体施放时由 Execute 从 plan.VfxPreset 透传，
        /// <see cref="SoulSkillFx.SpawnPresentationVfx"/> 优先取它（表现行 row.VfxPreset 之前）。
        /// </summary>
        public string PresVfxOverride = "";
        /// <summary>
        /// m10 龙母演出对齐波：机制层指定的原版**投射物造型**（`projectile` 弹道的模型）。
        /// "" = 不覆写（旧行为，主计划恒 ""）；<see cref="DdPrimitiveProjectile"/> 选造型时
        /// CSV `prefab` 优先、其次本字段、两者都没有才程序化回退。
        /// 真身 S04 冰晶弹幕由 <see cref="BossMechanicRuntime"/> 的 DdVolleyFan 从
        /// <see cref="BossVolleyFanProfile.ProjectilePrefab"/> 透传（值已在表构造期过白名单归一）。
        /// </summary>
        public string ProjectilePrefabOverride = "";
        /// <summary>
        /// M8-10（预置片记债②）：`extras.icd`（= 定义层 `icd` / 被动触发间隔）递进到运行时的承接位。
        /// 主动施放侧只承接不消费（触发间隔的消费方是被动/反应表，归 11/13 单）。
        /// </summary>
        public float TriggerIcd;
        /// <summary>
        /// M8-10（G42 同技多段）：本次施放**实际执行**处在第几段（1 起；单段技恒 1）。
        /// 段号推进/超时重置（原 SkillCastStateRuntime.AdvanceSegment / PeekNextSegment）已随 R2 段机制删：
        /// 效果块恒单段 ⇒ 本字段恒 1，保留只为探针/HUD 回显口径。
        /// legacy 退役批·R2：G42 多段机制（含段间参数覆盖注册表）已整链删除 ⇒ 本字段恒 1，仅作历史承接位保留。
        /// </summary>
        public int SegmentIndex = 1;

        /// <summary>
        /// m8-s07-meteor 片 3（地图选点传送）：本次施放被「落点类拒绝」整发作废 ⇒ 调用方（`SkillSystem.CastSkill`）
        /// **退回魂力且不写冷却**。
        /// <para><b>两个生产者</b>：① 地图选点路径（`destination_mode=to_marked_point`）的落点拒绝；
        /// ② B 波 B4 作物系统——批量种植/简易种植的**前置拒绝**（没选中作物 / 选到建材 / 一颗种子都没有 /
        /// 原版整地件缺失），这一发真的什么都没发生，口径与落点拒绝完全一致。
        /// 其余技能/其余目的地语义恒 false ⇒ 「撞墙也扣」的历史口径零变更。</para>
        /// 为什么用 ctx 字段而不是返回值多一档：`SkillPrimitiveRunner.Execute` 的 bool 语义是
        /// 「这条投送形态有没有被处理，而不是「本体有没有位移」，改它要动 25 个原语的返回值链（风险远大于收益）；
        /// ctx 本来就是本次施放的唯一事实载体（out 出参），调用方已能拿到。
        /// </summary>
        public bool RefundOnReject;

        /// <summary>本次落点类拒绝的原因（仅 <see cref="RefundOnReject"/> 为真时有意义；探针/日志用）。</summary>
        public SkillCastFailure RejectReason = SkillCastFailure.NoMapPoint;

        /// <summary>
        /// G18 改造槽（W3-2）：**本执行批**的施法者/环境乘区（1 = 中性）。
        /// 每批由 <see cref="SkillPayloadExecutor.ExecutePayloads"/> 入口评估一次写入（引导脉冲自然刷新）；
        /// 默认 1f ⇒ 未经 ExecutePayloads 的路径逐位零变化。
        /// 唯一折入点 = payloadScale 尾部（`damageScaleMultiplier * channelMul * ctx.CasterModifierFactor`），
        /// 只做乘法、宿主不新增任何总钳（总乘区上下限由 SkillModifierRules 与逐目标乘区互锁完成）。
        /// </summary>
        public float CasterModifierFactor = 1f;

        /// <summary>
        /// W2b-6 / B5（G31 `passive_link`）：本发是否吃到「联动媒介」——**施放开始那一刻取的快照布尔**
        /// （施法者身上挂着旁表登记的媒介 SE ⇒ true），整发不变。
        /// 填入口唯一：本类构造时调 <see cref="PassiveLinkRuntime.HasActiveMarker"/>（不实时重查 SEMan）；
        /// 消费口唯一：<see cref="SkillSystem.CastSkill"/> 在施放成功后用**同一字段**决定是否一次性消耗媒介
        /// （快照与消耗同源，防「评估时读到、消耗时读不到」的双读漂移）。
        /// G18 读它决定 `linked_buff` 标签是否成立（宿主折入点 = `SkillModifierRuntime.CaptureCasterTags` 的
        /// <see cref="SkillModifierTagMask.WithLinkedBuff"/>，W2b-6 已接线）。
        /// </summary>
        public bool LinkedBuffActive;

        /// <summary>
        /// melee-empower-qi S2：本次命中是否来自原版**投射物**（弓/弩/法杖/投掷矛命中恒 true）。
        /// `launch_projectile` 的第一道闸用它（spec §3.2.5）：远程命中只吃附伤、不发剑气。
        /// 缺省 false ⇒ 非赋能语境（无命中事实）与既有施放路径**逐位不变**（范式 = <see cref="CasterModifierFactor"/> 缺省 1f）。
        /// 填入口（S3 已接线）= 赋能命中钩子把 <c>hit.m_ranged</c> 透传进来（`CombatPatches.ExecuteAttackPayload`）。
        /// </summary>
        public bool HitWasRanged;

        /// <summary>
        /// melee-empower-qi S2：本次命中事件内**已发射**的 launch 弹体数（限流计数位，spec §3.1.7）。
        /// **S3 作用域裁决**：语义 = 一次**命中事件**（一次 `Character.Damage` Postfix）内所有 launch 赋能
        /// **共享**的总发射数帽（`MaxLaunchesPerHit`），不是每个赋能各 4。清零点 = 赋能钩子入口（只那一处）；
        /// 通用语境（非赋能载体计划）由 `SkillLaunchProjectileRuntime` 按 launch 块重置（无「命中事件」概念）。
        /// 缺省 0 ⇒ 既有调用点零变化（无人读此字段）。
        /// </summary>
        public int LaunchesThisHit;


        /// <summary>
        /// melee-qi 切片 C（spec §8.6）：本批的 launch 限流计数是否**由外部事件共享**。
        /// true ⇒ `SkillLaunchProjectileRuntime` **跳过**「按 launch 块重置 <see cref="LaunchesThisHit"/>」那一句，
        /// 计数由钩子入口清零一次、多条窗口 ref 传递累加 ⇒ 一次 Stop 事件的**总帽**才是 4（不是每块/每窗口各 4）。
        /// 缺省 false ⇒ 既有语境（empower 命中 / 通用施放）逐位不变（作用域语义可推翻，spec §13-R5）。
        /// **本体仍是 <see cref="LaunchesThisHit"/>**：本字段只切作用域，不造第二套限流。
        /// </summary>
        public bool LaunchCountShared;

        /// <summary>
        /// S5b（2026-12-17）：挥砍触发（trigger_point=on_swing_end）的 `Attack.Stop` 钩子把**本次 Stop 的
        /// Attack 实例**放进 ctx ⇒ `SkillLaunchProjectileRuntime.ResolveAutoWire` 走实例级入口
        /// <see cref="MeleeActionTracker.TryReadInstance"/>（不依赖 `Humanoid.m_currentAttack` 归空时序）。
        /// 缺省 null ⇒ 既有全部调用点（命中赋能 / 通用施放）逐位走 `TryReadLive`（S5a 行为零漂移）。
        /// </summary>
        public Attack AttackInstance;

        private readonly List<Character> _actualHits = new List<Character>();

        /// <summary>
        /// 真实命中受体（去重）——试放回显用。区别于 <see cref="Selection"/> 预选（施放前的候选快照，
        /// 不随实际对靶伤害更新），本清单只在「瞬间伤害 + DoT 施加」真正打到目标时记录
        /// （<see cref="SkillPayloadExecutor.ExecuteDamage"/> / ExecuteDot / 砸震与引爆兑底伤害）。
        /// 治疗 / 召唤 / 护盾 / 增益挂账等非伤害受体不计入；DoT 逐跳 tick 不重复计。
        /// Self 目标不会把施法者计入（<see cref="SkillTargetSnapshot.IsHostileEnemy"/> 对自身恒 false）。
        /// </summary>
        public IReadOnlyList<Character> ActualHits { get { return _actualHits; } }

        /// <summary>记录一个真实命中受体（去重；同一次技能对同一目标多次伤害只计一次）。</summary>
        public void RecordActualHit(Character c)
        {
            if (c == null) return;
            for (int i = 0; i < _actualHits.Count; i++)
            {
                if (_actualHits[i] == c) return;
            }
            // legacy 退役批·R2：G24 连招窗口机制删除 ⇒ on_hit 开窗挂钩点随之移除（命中记录仍保留给 G36/统计消费者）。
            _actualHits.Add(c);
        }
    }

    /// <summary>
    /// M2 通用主动魂技原语执行引擎（25 原语 + 6 扩展钩子注册表）。
    /// 支持 8 种 <see cref="SkillTargeting"/>、8 种 <see cref="SkillDelivery"/>、
    /// 10 种 <see cref="SkillPayloadKind"/> 与 6 个 <see cref="SkillSpecialHandler"/> 钩子挂载。
    /// （模块组装化批 B5b：战斗 4 值已硬退役，钩子由 10 收口到 6。）
    /// </summary>
    public static class SkillPrimitiveRunner
    {
        private sealed class FlagEntry
        {
            public float Value;
            public float ExpireAt;
        }

        private static readonly Dictionary<SkillSpecialHandler, SkillSpecialHandlerCallback> s_specialHandlers =
            new Dictionary<SkillSpecialHandler, SkillSpecialHandlerCallback>();

        private static readonly Dictionary<string, SkillPrimitivePlan> s_plansBySkillId =
            new Dictionary<string, SkillPrimitivePlan>(StringComparer.OrdinalIgnoreCase);

        private static readonly Dictionary<string, SkillPrimitivePlan> s_plansByWuhunName =
            new Dictionary<string, SkillPrimitivePlan>(StringComparer.Ordinal);

        private static readonly ConditionalWeakTable<SoulState, Dictionary<string, FlagEntry>> s_flagsBySoul =
            new ConditionalWeakTable<SoulState, Dictionary<string, FlagEntry>>();

        private static bool s_autoCsvChecked;

        // ---------------- 6 扩展钩子注册表（供工单 05 / 06 挂载；B5b 战斗 4 值硬退役后剩 6 个） ----------------

        public static void RegisterSpecialHandler(SkillSpecialHandler handler, SkillSpecialHandlerCallback callback)
        {
            if (handler == SkillSpecialHandler.None) return;
            if (callback == null)
            {
                s_specialHandlers.Remove(handler);
                return;
            }
            s_specialHandlers[handler] = callback;
        }

        public static bool UnregisterSpecialHandler(SkillSpecialHandler handler)
        {
            return s_specialHandlers.Remove(handler);
        }

        public static bool IsSpecialHandlerRegistered(SkillSpecialHandler handler)
        {
            return handler != SkillSpecialHandler.None && s_specialHandlers.ContainsKey(handler);
        }

        public static void ClearSpecialHandlers()
        {
            s_specialHandlers.Clear();
        }

        public static bool TryInvokeSpecialHandler(SkillSpecialHandler handler, SkillExecutionContext ctx, out bool handledByHook)
        {
            handledByHook = false;
            if (handler == SkillSpecialHandler.None) return false;
            SkillSpecialHandlerCallback cb;
            if (!s_specialHandlers.TryGetValue(handler, out cb) || cb == null) return false;

            try
            {
                handledByHook = cb(ctx);
                return true;
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[PrimitiveRunner] special_handler '" + SkillV2Enums.ToWire(handler) + "' failed: " + e.Message);
                }
                return false;
            }
        }

        // ---------------- V2 主动技计划注册表（共存期：仅当定义已加载时才接管） ----------------

        public static bool HasDefinitions
        {
            get
            {
                EnsureOptionalCsvLoaded();
                return s_plansBySkillId.Count > 0;
            }
        }

        public static void RegisterDefinitions(IEnumerable<ActiveSkillRowV2> rows)
        {
            s_plansBySkillId.Clear();
            s_plansByWuhunName.Clear();
            s_autoCsvChecked = true;
            if (rows == null) return;

            foreach (ActiveSkillRowV2 row in rows)
            {
                if (row == null || string.IsNullOrEmpty(row.SkillId)) continue;
                SkillPrimitivePlan plan;
                string err;
                if (!SkillPrimitivePlan.TryCompile(row, out plan, out err))
                {
                    if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[PrimitiveRunner] compile failed: " + err);
                    continue;
                }
                s_plansBySkillId[plan.SkillId.Trim()] = plan;
                if (!string.IsNullOrEmpty(plan.WuhunId) && !string.IsNullOrEmpty(plan.NameBase))
                {
                    s_plansByWuhunName[plan.WuhunId.Trim() + "|" + plan.NameBase.Trim()] = plan;
                }
            }
        }

        public static void ClearDefinitions()
        {
            s_plansBySkillId.Clear();
            s_plansByWuhunName.Clear();
            s_autoCsvChecked = true;
        }

        public static bool TryLoadDefinitionsFromCsv(string csvText, string fileName, out IList<string> errors)
        {
            var errList = new List<string>();
            errors = errList;
            var rows = SkillCsvV2Parser.ParseActiveCsv(
                csvText,
                string.IsNullOrEmpty(fileName) ? "active_skill_defs.csv" : fileName,
                errList);
            if (errList.Count > 0 || rows.Count == 0) return false;
            // 波 0 · S3（规格 §4.4 ④ / F48）：**第二注册入口同滤** —— 本方法是 `EnsureOptionalCsvLoaded`
            // （计划表为空时的自动装 CSV 早退路径）的唯一落点，不走 SkillSystem.EnsureLoaded；
            // 漏这里就会在「读档时 CSV 解析失败 → 后续任何 TryGetPlan 触发自动装」时把退役行复活。
            rows = SkillBaselineRetirementRules.FilterRetired(rows, out _);
            RegisterDefinitions(rows);
            return true;
        }

        public static bool TryGetPlan(string skillId, out SkillPrimitivePlan plan)
        {
            EnsureOptionalCsvLoaded();
            return TryGetPlanCore(skillId, out plan);
        }

        /// <summary>
        /// 计划查询的唯一实现（基线表 → 自定义旁表 两层）：两个 TryGetPlan 重载都走这里，
        /// 避免「存在两处各自拼 id 查表」那种同语义两套写法。基线优先 ⇒ 万一 id 撞名，基线行为零变化。
        /// </summary>
        private static bool TryGetPlanCore(string skillId, out SkillPrimitivePlan plan)
        {
            plan = null;
            if (string.IsNullOrEmpty(skillId)) return false;
            string trimmed = skillId.Trim();
            if (s_plansBySkillId.TryGetValue(trimmed, out plan)) return true;
            string normalized = SkillIdFormat.Normalize(trimmed);
            if (normalized.Length > 0 && !string.Equals(normalized, trimmed, StringComparison.Ordinal)
                && s_plansBySkillId.TryGetValue(normalized, out plan))
            {
                return true;
            }
            // M8-12b1 G1：基线表查不到 → 自定义计划旁表（基线表里永远没有自定义 id，不会盖掉基线技）
            return SkillCustomPlanRegistry.TryGet(trimmed, out plan);
        }

        // ---------------- 12b1：自定义定义执行计划（G1） ----------------

        // 计划拒收诊断去重（同一条坏定义不刷屏）与“上次已报过的条数”（防每次授予都刷一行 info）
        private static readonly HashSet<string> s_loggedPlanDiagnostics = new HashSet<string>(StringComparer.Ordinal);
        private static int s_lastLoggedCustomPlanCount = -1;

        /// <summary>
        /// 12b1 G1：把自定义定义库降型出来的行注册成执行计划（**不清基线表**：基线 505 只装基线）。
        /// 由定义库加载点调用（每次传全量），因此先清自定义旁表再装：定义库删掉的技不能靠旧计划继续放，
        /// 与抽签池同一批 rows ⇒「抽得到 / 放得出 / 读档还在」三者同源。
        /// 撞名（与基线 id 或同批重复）与编译失败逐条出人话诊断，绝不静默丢。
        /// </summary>
        public static int RegisterAdditionalPlans(IEnumerable<ActiveSkillRowV2> rows, IEnumerable<SkillRuntimeExtras> extras = null)
        {
            EnsureOptionalCsvLoaded();
            // 全量重建：只清自定义旁表（基线表不动）
            SkillCustomPlanRegistry.Clear();
            if (rows == null) return 0;
            var diagnostics = new List<string>();
            // M8-12c（P1-1）：extras 与 rows 同序传入（缺省 null = 旧行为），4 参 TryCompile 把 G44 slot_replace 等接进计划
            int applied = SkillCustomPlanRegistry.Register(rows, s_plansBySkillId.Keys, diagnostics, extras);
            for (int i = 0; i < diagnostics.Count; i++) LogPlanDiagnostic(diagnostics[i]);
            if (applied > 0 && SkillCustomPlanRegistry.Count != s_lastLoggedCustomPlanCount)
            {
                s_lastLoggedCustomPlanCount = SkillCustomPlanRegistry.Count;
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogInfo("[PrimitiveRunner] 自定义执行计划已注册 " + applied + " 条（自定义表共 "
                        + SkillCustomPlanRegistry.Count + " 条；基线表 " + s_plansBySkillId.Count + " 条不动）");
                }
            }
            return applied;
        }

        /// <summary>定义库被清空（服主删光自定义定义）时政掉自定义计划；基线表不受影响。</summary>
        public static void ClearAdditionalPlans()
        {
            SkillCustomPlanRegistry.Clear();
            s_lastLoggedCustomPlanCount = 0;
        }

        private static void LogPlanDiagnostic(string message)
        {
            if (string.IsNullOrEmpty(message)) return;
            if (!s_loggedPlanDiagnostics.Add(message)) return;
            if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[PrimitiveRunner] " + message);
        }

        public static bool TryGetPlan(LearnedSkill skill, out SkillPrimitivePlan plan)
        {
            EnsureOptionalCsvLoaded();
            plan = null;
            if (skill == null) return false;
            // 12b1：自定义计划在旁表里，基线表为空也要继续查（基线表与旁表各自单源，此处只负责按优先级问一遍）
            if (!string.IsNullOrEmpty(skill.SkillId) && TryGetPlanCore(skill.SkillId, out plan)) return true;
            if (!string.IsNullOrEmpty(skill.WuhunId) && !string.IsNullOrEmpty(skill.Name))
            {
                string key = skill.WuhunId.Trim() + "|" + skill.Name.Trim();
                if (s_plansByWuhunName.TryGetValue(key, out plan)) return true;
            }
            string builtId = SkillIdFormat.Build(skill.WuhunId, skill.Type, skill.Slot);
            if (builtId.Length > 0 && s_plansBySkillId.TryGetValue(builtId, out plan)) return true;
            if (SkillSystem.Catalog != null && SkillSystem.Catalog.WuhunCount > 0)
            {
                var resolved = SkillSystem.Catalog.Resolve(skill.ToRecord());
                if (resolved != null && !resolved.IsFallback && !string.IsNullOrEmpty(resolved.SkillId))
                {
                    string norm = SkillIdFormat.Normalize(resolved.SkillId);
                    if (norm.Length > 0 && s_plansBySkillId.TryGetValue(norm, out plan)) return true;
                }
            }
            return false;
        }

        private static void EnsureOptionalCsvLoaded()
        {
            if (s_autoCsvChecked) return;
            s_autoCsvChecked = true;
            try
            {
                string path = DataPaths.DataFile("active_skill_defs.csv");
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return;
                byte[] bytes = File.ReadAllBytes(path);
                string text;
                string decodeErr;
                if (!SkillCsvV2Parser.TryDecodeUtf8(bytes, "active_skill_defs.csv", out text, out decodeErr))
                {
                    if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[PrimitiveRunner] " + decodeErr);
                    return;
                }
                IList<string> errors;
                if (!TryLoadDefinitionsFromCsv(text, "active_skill_defs.csv", out errors))
                {
                    if (DouluoPlugin.Log != null)
                    {
                        DouluoPlugin.Log.LogWarning("[PrimitiveRunner] active_skill_defs.csv parse failed: "
                            + (errors.Count > 0 ? errors[0] : "empty"));
                    }
                    return;
                }
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogInfo("[PrimitiveRunner] loaded V2 active plans: " + s_plansBySkillId.Count);
                }
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[PrimitiveRunner] auto load active V2 csv failed: " + e.Message);
                }
            }
        }

        // ---------------- 冷却/标记存储（`set_cooldown_or_flag`） ----------------

        public static void SetFlag(SoulState soul, string flag, float value, float ttlSeconds)
        {
            if (soul == null || string.IsNullOrEmpty(flag)) return;
            Dictionary<string, FlagEntry> map = s_flagsBySoul.GetOrCreateValue(soul);
            float expire = ttlSeconds > 0f ? (Time.time + ttlSeconds) : float.PositiveInfinity;
            map[flag.Trim()] = new FlagEntry { Value = value, ExpireAt = expire };
        }

        public static bool TryConsumeFlag(SoulState soul, string flag, out float value)
        {
            value = 0f;
            if (soul == null || string.IsNullOrEmpty(flag)) return false;
            Dictionary<string, FlagEntry> map;
            if (!s_flagsBySoul.TryGetValue(soul, out map)) return false;
            string key = flag.Trim();
            FlagEntry entry;
            if (!map.TryGetValue(key, out entry) || entry == null) return false;
            map.Remove(key);
            if (!float.IsPositiveInfinity(entry.ExpireAt) && Time.time >= entry.ExpireAt) return false;
            value = entry.Value;
            return true;
        }

        /// <summary>
        /// 只读旗标查询（P2 波 · 片 2 · P2-1 首个消费者：隐形态发布器每拍问一次「本地还持着 dd_stealth 吗」）。
        /// 与 <see cref="TryConsumeFlag"/> 的区别：不删条目、不返回值，只看「存在且未过期」。
        /// 过期条目留在表里（SetFlag 不清理） ⇒ 这里必须自查 ExpireAt，否则隐形会变成永久。
        /// </summary>
        public static bool PeekFlag(SoulState soul, string flag)
        {
            if (soul == null || string.IsNullOrEmpty(flag)) return false;
            Dictionary<string, FlagEntry> map;
            if (!s_flagsBySoul.TryGetValue(soul, out map)) return false;
            FlagEntry entry;
            if (!map.TryGetValue(flag.Trim(), out entry) || entry == null) return false;
            if (!float.IsPositiveInfinity(entry.ExpireAt) && Time.time >= entry.ExpireAt) return false;
            return true;
        }

        public static void ClearFlags(SoulState soul)
        {
            if (soul == null) return;
            Dictionary<string, FlagEntry> map;
            if (s_flagsBySoul.TryGetValue(soul, out map)) map.Clear();
        }

        /// <summary>
        /// 按**单个 flag 名**清除（片 4c-3 / 六审 B21）。
        /// <para>为什么需要它：关域 / 钩子条目结束的清理链必须只清**本技载荷声明的** flag，
        /// 无差别 <see cref="ClearFlags"/> 会误伤同时开着的其它技的瞬态门（如 smoke / stealth）。</para>
        /// <para>旗标语义本就是「读后即删」（<see cref="TryConsumeFlag"/>）：真正还被写在这张表里的 flag
        /// 只可能是「写了但无人消费」的残留，清它零副作用。</para>
        /// </summary>
        public static void ClearFlag(SoulState soul, string flag)
        {
            if (soul == null || string.IsNullOrEmpty(flag)) return;
            Dictionary<string, FlagEntry> map;
            if (!s_flagsBySoul.TryGetValue(soul, out map)) return;
            map.Remove(flag.Trim());
        }

        public static void ResetOnExitWorld()
        {
            if (SoulState.Local != null) ClearFlags(SoulState.Local);
            // G1：退出世界清掉地图选点，避免把上一局选点带到新世界（未设置时本就是 null，零影响）
            SkillTargetProvider.ResetMapPoint();
            // M8-08：退出世界顺手清掉失败反馈节流状态（新世界第一発失败不因上个世界刚报过而被吞）
            SkillCastFailureFeedback.Reset();
            // M8-11 refine#10 ③ / refine#11 B4：两类 DoT 残留一并清场（新世界零残留，
            // 也不会把上个世界的目标引用带进新世界）。清场单源就在这条退世界链上：
            //   ① 未起跳队列项（DdDeferredDot.ClearAll 内部连物体销毁）；
            //   ② 已经 Apply 到角色身上的 DdPrimitiveDot 组件（ClearAll → ClearAppliedDots 显式拆）。
            DdDeferredDot.ClearAll();
            // W2b-5a / B4（G29 赋能状态机）：赋能态是纯本地内存账本（零 ZDO/RPC），出世界整清——
            // 新世界不得继承上个世界的窗口与剩余次数（与施法态/DoT 残留同一条退世界链）。
            SkillEmpowerRuntime.ClearAll();
            // S5b：挥砍触发窗口同链整清（与赋能账本同构：新世界不得继承上个世界的窗口/剩余次数）。
            SkillSwingTriggerRuntime.ClearAll();
            PatchSwingTriggerStop.ResetOnExitWorld();
            // 片 B6-b（乙案运行期）：受击投送计划同链整清（与赋能态同构：旧计划攥着旧世界/旧定义）。
            // 降级提示的节流账一并清：新世界第一条提示不因上个世界刚报过而被吞。
            SkillReactiveRuntime.ClearAll();
            SkillReactiveDelivery.ResetNotice();
        }

        // ---------------- 唯一原语编排入口 ----------------

        public static bool Execute(
            Player player,
            SoulState soul,
            SkillPrimitivePlan plan,
            LearnedSkill skill = null,
            Vector3? overrideAimPoint = null)
        {
            SkillExecutionContext unused;
            return Execute(player, soul, plan, skill, out unused, overrideAimPoint);
        }

        /// <summary>
        /// 唯一原语编排入口（带上下文出参）。`castSpiritSpent` = **本发已实际扣掉的魂力首扣**，
        /// 必须在调用本方法之前（扣费那一刻）就传进来：引导通道的 `InitFromPlan` 在建通道时就要读它算打断退费基数，
        /// 若等 Execute 返回后再赋值（后置赋值），通道里读到的永远是 0，退费就少掉首扣（refine#3 P0-1）。
        /// </summary>
        public static bool Execute(
            Player player,
            SoulState soul,
            SkillPrimitivePlan plan,
            LearnedSkill skill,
            out SkillExecutionContext outContext,
            Vector3? overrideAimPoint = null,
            float castSpiritSpent = 0f,
            string projectilePrefabOverride = null)
        {
            outContext = null;
            if (player == null || soul == null || plan == null) return false;
            SkillSpecialHooks.EnsureRegistered();

            LearnedSkill effectiveSkill = skill ?? new LearnedSkill
            {
                WuhunId = plan.WuhunId,
                SkillId = plan.SkillId,
                Name = plan.NameBase,
                Type = "active",
                Slot = plan.Slot > 0 ? plan.Slot : 1,
                Order = plan.Slot > 0 ? plan.Slot : 1
            };

            ResolvedSkill resolved = SkillSystem.Resolve(effectiveSkill);
            string displayName = !string.IsNullOrEmpty(plan.NameBase)
                ? (string.IsNullOrEmpty(effectiveSkill.Prefix) ? plan.NameBase : (effectiveSkill.Prefix + plan.NameBase))
                : resolved.DisplayName;

            PassiveScopeModifier scopeMod;
            float radiusMul = ResolveRadiusMul(soul, plan, effectiveSkill, out scopeMod);
            float controlDurMul = Mathf.Max(0.1f, scopeMod.ControlDurationMult);
            float staggerMul = Mathf.Max(0.1f, scopeMod.StaggerMult);

            // G1：本发技能若声明了 map_point=1 且当前有地图选点，就把它作为选敌落点（否则 null ⇒ 旧行为）
            Vector3? mapPoint = SkillTargetProvider.ResolveMapPoint(plan.Targeting);

            SkillTargetSelection selection = SkillTargetProvider.SelectTargets(
                player,
                plan.Targeting,
                radiusMul,
                player.transform.position,
                player.transform.forward,
                overrideAimPoint,
                null,
                mapPoint);

            var ctx = new SkillExecutionContext
            {
                Caster = player,
                Soul = soul,
                Plan = plan,
                Skill = effectiveSkill,
                Resolved = resolved,
                ScopeModifier = scopeMod,
                Selection = selection,
                Origin = player.transform.position,
                Forward = player.transform.forward,
                AimPoint = selection.AimPoint,
                MapPoint = mapPoint,
                RadiusMultiplier = radiusMul,
                ControlDurationMultiplier = controlDurMul,
                StaggerMultiplier = staggerMul,
                EffectiveSlot = effectiveSkill.Slot > 0 ? effectiveSkill.Slot : (plan.Slot > 0 ? plan.Slot : 1),
                DisplayName = displayName,
                // P2 波 · 片 1b · P2-9：抽签元素优先（plan.RolledElement 非空 = 本发抽中，颜色与元素异常同源）；
                // 空串 ⇒ 回落 learnedSkill.Element（词缀元素，旧行为；515 条未标 random_variant 逐位不变）。
                Element = !string.IsNullOrEmpty(plan.RolledElement) ? plan.RolledElement : (effectiveSkill.Element ?? ""),
                TriggerIcd = plan.Extras != null ? plan.Extras.Icd : 0f,
                // M1-b（B4 方案①）：召唤质量倍率主施放链单点求值（仅 summon:unit= 消费；off_payloads 直构 ctx 恒 1f）
                SummonQualityMult = SkillSystem.SummonQualityMultiplier(soul, effectiveSkill),
                // G41 层 2（12 单 d 片）：真身态变体的本地 vfx 覆盖透传（主计划 VfxPreset 恒 "" = 旧行为）
                PresVfxOverride = plan.VfxPreset ?? "",
                // m10 龙母演出对齐波：机制层原版投射物造型覆写（null/"" = 不覆写 = 旧行为）
                ProjectilePrefabOverride = projectilePrefabOverride ?? "",
                // legacy 退役批·R2：G42 segments 机制删除 ⇒ 本发恒单段（段号 1，与删除前单段技逐位一致）。
                SegmentIndex = 1,
                // refine#3 P0-1：首扣由调用方在「扣费那一刻」传入，通道 InitFromPlan 立即可读（不再后置赋值）
                CastSpiritSpent = castSpiritSpent > 0f ? castSpiritSpent : 0f,
                // legacy 退役批·R2：G31 passive_link 机制删除 ⇒ 联动媒介快照恒 false（= 无联动的旧行为）。
                LinkedBuffActive = false
            };
            outContext = ctx;

            // 0) legacy 退役批 R3a2：`suppress_vanilla_ms` / `tempo_*` / `field_tag` / `field_finisher`
            //    机制已删 ⇒ 施法级载荷修饰与领域终结判定两个写点一起消失（顺序与投送无关）。
            // 1) 6 扩展钩子分发：已注册且接管则由钩子独占执行；未注册时给出安全提示并按降级路径兜底
            if (plan.SpecialHandler != SkillSpecialHandler.None)
            {
                bool handledByHook;
                if (TryInvokeSpecialHandler(plan.SpecialHandler, ctx, out handledByHook))
                {
                    if (handledByHook) return true;
                }
                else
                {
                    string handlerWire = SkillV2Enums.ToWire(plan.SpecialHandler);
                    if (DouluoPlugin.Log != null)
                    {
                        DouluoPlugin.Log.LogInfo("[PrimitiveRunner] special_handler '" + handlerWire + "' 未注册（待工单 05/06 挂载），继续执行基础原语/安全提示");
                    }
                    DouluoPlugin.ShowMsg(displayName + "：扩展机制[" + handlerWire + "]暂未装配");
                }
            }

            // 2) 非引导技统一播放表现/音效（引导技由 DdPrimitiveChannel 统一处理）
            // 模块组装化批 B2：判据从「Kind==ChannelHold」改成「IsChannel」——B2 的新编码是 Kind=Projectile + 
            // `delivery_params.channel_hold="1"`，若继续看 Kind 会绕过本守卫（施放瞬播 + 引导循环动画并存 = 双表现）。
            // 只纯表现层，不改任何结算路径。
            if (!plan.Delivery.IsChannel)
            {
                PlayPresentation(ctx);
            }

            Vector3 impactCenter = selection.IsSphereQuery
                ? selection.SphereCenter
                : (plan.Targeting.Kind == SkillTargeting.EnemyCirclePoint ? selection.AimPoint : ctx.Origin);

            // 3) 按 8 种 Delivery 形态编排投送
            //
            // 片 B6-a（乙案）C3：受击投送在**施放期的分派桥**（先于 switch 判定，一桥双轨）。
            // 适配器重写后 4 行出料 Kind=Instant+修饰键；legacy Kind==ReactiveWindow 也 IsReactive=true（M1）
            // ⇒ 两轨都走这里，落 Instant 分支会丢掉 Parry 免伤（静默废技）。
            // 片 B6-b（乙案运行期）：施放期**只开窗**（账本 Parry + 存受击投送计划），**不再执行载荷**——
            // 真正的投送在受击那一刻由 `SkillReactiveDelivery` 用计划执行（目标=攻击者）；
            // 旧写法的 `ExecutePayloads(..., skipDirectDamageForReactive: true)` 已退役（施放时给 self
            // 挂效果 = 与受击投送双份，且 W18 的 stun 在 self 敌我门下恒 0 命中）。
            if (plan.Delivery.IsReactive)
            {
                SkillPayloadExecutor.ApplyReactiveWindow(ctx);
            }
            // 模块组装化批 B2：引导投送在**施放期的分派桥**（同 IsReactive 先例，同样先于 switch）。
            // 为什么要桥：新编码 Kind=Projectile + `channel_hold="1"` —— 直接落 switch 的 Projectile 分支
            // 会变成「施放一次齐射、不引导」（静默废掉引导）。两轨（legacy Kind==ChannelHold /
            // 新修饰键）都走这里，与 switch 内的 ChannelHold 分支共用同一份分派函数（禁写第二份）。
            else if (plan.Delivery.IsChannel)
            {
                DispatchChannel(ctx, soul, player);
            }
            else
            switch (plan.Delivery.Kind)
            {
                case SkillDelivery.Instant:
                    SkillPayloadExecutor.ExecutePayloads(ctx, selection.Characters, impactCenter, 1f);
                    // Slice 13：瞬时范围技能「法阵即闪」（仅本地玩家 + 仅 circle/line/cone；引导/响应/领域不走本分支）
                    InstantRangeVfx.Spawn(ctx, impactCenter);
                    break;

                case SkillDelivery.Projectile:
                    DdPrimitiveProjectile.SpawnVolley(ctx);
                    break;

                case SkillDelivery.ChainJump:
                    DdPrimitiveChain.Execute(ctx);
                    break;

                case SkillDelivery.DashMove:
                    // 模块组装化批 B4（R7/R8）：特殊形态（charge/shadow_dash/swap/ally_guard…）已独立成
                    // `delivery_params.mode`，与 `special_handler` 解耦 ⇒ 形态命中即交给**全 10 模式共享分派器**
                    //（与 `TraversalRuntime.Handle` 同一份 switch，禁第二份）；未命中（普通位移）回落原路径。
                    // 表现不在这里播：本 switch 之前已播（第 2 步），分派器也不播 ⇒ 单播。
                    if (TraversalRuntime.TryDispatchForm(ctx)) break;
                    // M8-08 位移消费入口：读 distance_mode(G15)/destination_mode(G3)；两键缺省时内部原样透传 SkillDashSweep.Execute
                    if (!TraversalRuntime.ExecuteDashMove(ctx)) SkillDashSweep.Execute(ctx);
                    break;

                case SkillDelivery.PersistentZone:
                    DdPersistentZone.Spawn(ctx);
                    break;

                case SkillDelivery.ChannelHold:
                    // legacy 双轨：新编码已由上方 IsChannel 桥包住（Kind=Projectile），
                    // 保留本支只为了 switch 完整性与「legacy 行仍能起引导」可读。
                    DispatchChannel(ctx, soul, player);
                    break;

                case SkillDelivery.ReactiveWindow:
                    // legacy 双轨（不可达：上方 IsReactive 桥已包住 Kind==ReactiveWindow），
                    // 保留分支只为了 switch 完整性与「受击只开窗」语义可读。
                    SkillPayloadExecutor.ApplyReactiveWindow(ctx);
                    break;

                case SkillDelivery.Empower:
                {
                    // W2b-5a / B4（G29 赋能状态机）：本发**不发射载荷**，只把窗口态写进本地账本。
                    // 载荷在「窗口内每次合格攻击」时才由命中钩子（W2b-5b 的 Character.Damage Postfix）携带；
                    // 所以这里**绝不**调 ExecutePayloads —— 施放的语义是「上状态」，不是「打一发」。
                    // 窗口 T / 次数 N / 先到期 / refresh|extend|ignore 全在 Core（SkillEmpowerRules），
                    // 本处只喂三样运行期事实：owner（玩家 instance id）、order（HUD 回溯）、now（Time.time）。
                    int ownerId = player != null ? player.GetInstanceID() : 0;
                    SkillDefEmpowerV3 empowerConfig = plan.Extras != null ? plan.Extras.Empower : null;
                    // 数值配置批 a2（spec §20 E1）：旁表计划是**加载期预编译**的共享实例，不可就地改（必须零写）⇒
                    // 施放期用当前 cfg 帽钳出**新实例**再交账本（未超帽 ⇒ 原实例引用，热路径零分配）。
                    // 随后的命中都读这份已钳的快照 ⇒ 「窗口中途 cfg 改」不影响已开启的这一发（施放期快照口径）。
                    SkillPrimitivePlan attackPayloadPlan = SkillGovernanceRuntimeClamp.ClampPlan(
                        SkillEmpowerPayloadRegistry.PlanOf(ctx.Plan.SkillId), SkillGovernanceConfig.Limits());
                    // S5b（2026-12-17）：按 trigger_point 分流 —— on_hit（缺省）= 既有命中链账本（一字不动）；
                    // on_swing_end = 挥砍窗口账本（Attack.Stop 钩子触发，空砍也触发也扣次）。
                    if (SkillSwingTriggerRules.IsSwingTrigger(empowerConfig))
                    {
                        // 武器过滤缺省 melee_only（老 swing_launch 口径：弓弩/法杖不释放挥砍剑气）；
                        // 作者显式写了 weapon_filter 时按作者意图。
                        WeaponFilterSpec swingFilter = plan.Extras != null && plan.Extras.WeaponFilter != null
                            ? SkillWeaponFilterRules.Resolve(plan.Extras.WeaponFilter)
                            : (WeaponFilterSpec)SkillDefWeaponFilter.MeleeOnly;
                        bool armed = SkillSwingTriggerRuntime.Arm(
                            ownerId,
                            ctx.Plan.SkillId,
                            effectiveSkill.Order,
                            empowerConfig,
                            attackPayloadPlan,
                            swingFilter,
                            Time.time);
                        if (!armed && DouluoPlugin.Log != null)
                        {
                            DouluoPlugin.Log.LogWarning(
                                "[SwingTrigger] 挥砍窗口武装被拒（配置脏 / 双不限 / 无 launch 载荷 / 容量超帽）："
                                + (ctx.Plan.SkillId ?? "?") + "（本发已扣费/进 CD，不会退还；lint 应提前拦掉必然拒武装的配置）");
                        }
                        break;
                    }
                    SkillEmpowerRuntime.Arm(
                        ownerId,
                        ctx.Plan.SkillId,
                        effectiveSkill.Order,   // 与施法态/段账本同口径的技能序号（不是按键槽位）
                        empowerConfig,
                        attackPayloadPlan,
                        SkillWeaponFilterRules.Resolve(plan.Extras != null ? plan.Extras.WeaponFilter : null),
                        Time.time);
                    break;
                }

                default:
                    if (DouluoPlugin.Log != null)
                    {
                        DouluoPlugin.Log.LogWarning("[PrimitiveRunner] unsupported delivery: " + plan.Delivery.Kind);
                    }
                    return false;
            }

            return true;
        }

        private static string ResolvePrimaryTypeForScope(SkillPrimitivePlan plan)
        {
            if (plan == null || plan.Payloads == null) return "damage";
            for (int i = 0; i < plan.Payloads.Count; i++)
            {
                PayloadPlan p = plan.Payloads[i];
                if (p != null && (p.Kind == SkillPayloadKind.Damage || p.Kind == SkillPayloadKind.Dot) && p.HasDamageType)
                {
                    return SkillDamageTypeVocabulary.ToWire(p.DamageType);
                }
            }
            return "damage";
        }

        // ---------------- G1（伤害范围可视化波次）：半径倍率单源 ----------------

        /// <summary>
        /// 半径倍率单源（**结算与瞄准预览共用**）：`ResolvePrimaryTypeForScope(plan)` →
        /// `PassiveRuntime.EvaluateScopeModifier(soul, plan, skill, primaryType)` → `Mathf.Max(0.1f, RadiusMult)`。
        /// 本方法把 scopeMod 一并吐出，调用方不必二次求值（preview 每帧重算也不能多跑一遍被动链）。
        /// <b>禁在预览/几何侧另写第二份 scope 公式</b>（G18 预算与未来被动改动必须一次改全）。
        /// </summary>
        public static float ResolveRadiusMul(SoulState soul, SkillPrimitivePlan plan, LearnedSkill skill, out PassiveScopeModifier scopeMod)
        {
            string primaryType = ResolvePrimaryTypeForScope(plan);
            scopeMod = PassiveRuntime.EvaluateScopeModifier(soul, plan, skill, primaryType);
            return Mathf.Max(0.1f, scopeMod.RadiusMult);
        }

        /// <summary>
        /// G1：瞄准预览（战斗路径）消费的半径倍率——同一链、同一钳制，只丢 scopeMod。
        /// G3 长按瞄准每帧重算时调本方法；G2/G4 几何派生的 mul 也取这里，避免三处各算一套。
        /// </summary>
        public static float PreviewRadiusMul(SoulState soul, SkillPrimitivePlan plan, LearnedSkill skill)
        {
            PassiveScopeModifier ignored;
            return ResolveRadiusMul(soul, plan, skill, out ignored);
        }

        /// <summary>
        /// 模块组装化批 B2：引导投送的**唯一**施放期分派函数。
        /// <para>两轨共用（禁写第二份）：</para>
        /// <para>· legacy `delivery=channel_hold`（`plan.Delivery.Kind == ChannelHold`，无载体、逐脉冲单体直结算）；</para>
        /// <para>· 新编码 `delivery=projectile` + `delivery_params.channel_hold="1"`（`IsChannel` 桥命中，
        /// 载体归作者投送，逐 tick 由 `DdPrimitiveChannel` 派发）。</para>
        /// <para>「按住续引导 / 松手结算」的按键语义不变：正在充能且同一槽 ⇒ 按一下续，否则开新引导。</para>
        /// </summary>
        private static void DispatchChannel(SkillExecutionContext ctx, SoulState soul, Player player)
        {
            int slot = ctx.EffectiveSlot;
            if (SkillProjectiles.IsCharging && SkillProjectiles.CurrentSlot == slot)
            {
                SkillProjectiles.TryPressChannel(soul, player, slot);
            }
            else
            {
                SkillProjectiles.BeginPrimitiveChannel(ctx);
            }
        }

        /// <summary>
        /// 片段调度时长：引导技用真实 `duration`（基线 W01_A02=6s / W02_A09=15s），其余投送形态传 0 让 Core 走缺省。
        /// </summary>
        private static float ClipSecondsFor(SkillExecutionContext ctx)
        {
            if (ctx == null || ctx.Plan == null) return 0f;
            return ctx.Plan.Delivery.Duration > 0f ? ctx.Plan.Delivery.Duration : 0f;
        }

        internal static void PlayPresentation(SkillExecutionContext ctx)
        {
            try
            {
                // M8-03：演出覆盖层优先，缺省回落基线 CSV（单一真源 SoulSkillFx.EffectivePresentation）
                string overlayText = ctx.Soul != null ? ctx.Soul.PresOverlayText : "";
                string sid;
                SkillPresentationRowV2 presRow = SoulSkillFx.EffectivePresentation(ctx, out sid);

                // 赋能施放不播动作（2026-12-07 拍板）：delivery=empower 的施放语义是「上窗口」，
                // 播放攻击动画会被 Valheim 动画事件转成真实攻击（按技能键自动射箭/挥刀）。
                // 只跳过动画段——声音与 VFX 照旧（那是施法反馈，不含攻击事件）。
                //
                // 为什么是「动画段」而不是整个表现层：表现表里 bows 的 `bow_fire` / 锤的 `swing_hammer` 之类
                // 由 SkillChoreography 播到 Animator 上，Valheim 会在攻击帧派发同名动画事件 ⇒ 真实 Attack 流程跑一遍。
                // 于是弹射箭 `bow_fire;delay:0.2;bow_fire` 播两次就真射两箭、治疗箭单次就射一箭——而 empower 的语义是
                // 「窗口武装，玩家自己普攻发射」，施放本身一击都不该产出。
                // 声（SkillSounds）与 VFX（SoulSkillFx）不带动画事件、不产生伤害，吞掉只会让施放静默无反馈 ⇒ 必须留在门外。
                // 取 spec（SkillActionParser.Parse / SkillCustomActions.GetAction）也一并挪进门内：它唯一的消费者是
                // 那三个动画分支，empower 下查了也没人用（少一次按名兜底的表查）。
                bool empowerNoAnim = ctx.Plan.Delivery.Kind == SkillDelivery.Empower;

                if (!empowerNoAnim)
                {
                    // S2 取值链（规格 presentation-fix-spec.md §5.1，判据单源 SkillPresentationResolveRules.ResolveAnimSpec）：
                    // 覆盖层(HasAnim) -> def（显式 none 也是作者意图）-> 表现行 -> 按名兜底（SkillCustomActions）。
                    // 顺序不能反：剥后缀后 presRow 不再为空，行值优先会顶掉 98 条 def 动作（gpower/swing_sledge/emote_point）
                    // 与 32 条 def 显式 none（作者意图）。
                    PresentationOverlayEntry oe = ctx.Soul != null && !string.IsNullOrEmpty(sid)
                        ? ctx.Soul.GetPresOverlayEntry(sid) : null;
                    string animSpec = SkillPresentationResolveRules.ResolveAnimSpec(
                        oe != null && oe.HasAnim,
                        oe != null ? oe.AnimSpec : "",
                        ctx.Resolved != null ? ctx.Resolved.AnimSpec : "",
                        presRow != null ? presRow.AnimSpec : "");

                    DdActionSpec spec = null;
                    if (!string.IsNullOrEmpty(animSpec))
                    {
                        spec = SkillActionParser.Parse(animSpec);
                    }
                    else
                    {
                        spec = SkillCustomActions.GetAction(ctx.Plan.WuhunId, ctx.Plan.NameBase);
                    }

                    if (ctx.Plan.Delivery.Kind == SkillDelivery.DashMove)
                    {
                        // 收口片：dash_move 演出分支改走 8 参重载，一次吃掉 back/hold/seg（此前只读 trig1/trig2/delay/block），
                        // 但 dashForward 保持 0——位移由投送层（TraversalRuntime/SkillDashSweep）负责，编排层不再重复位移。
                        if (spec != null && !spec.ExplicitNone && spec.HasAny)
                        {
                            SkillChoreography.PlayTriggers(
                                ctx.Caster, spec.Trigger1, spec.Trigger2, spec.Delay,
                                0f, spec.Back, spec.BlockSeconds,
                                SkillActionParser.ResolveClipPlan(spec, ClipSecondsFor(ctx)));
                        }
                        else
                        {
                            SkillChoreography.PlayTriggers(ctx.Caster, "dodge", null, 0f, 0f, 0f);
                        }
                        if (DouluoPlugin.Log != null)
                        {
                            DouluoPlugin.Log.LogInfo("[Choreo] " + ctx.Plan.WuhunId + "/" + ctx.Plan.NameBase + " -> dash/"
                                + (spec != null && !spec.ExplicitNone && !string.IsNullOrEmpty(spec.Trigger1) ? spec.Trigger1 : "dodge"));
                        }
                    }
                    else if (spec != null && spec.HasAny)
                    {
                        if (DouluoPlugin.Log != null)
                        {
                            DouluoPlugin.Log.LogInfo("[Choreo] " + ctx.Plan.WuhunId + "/" + ctx.Plan.NameBase + " -> presentation/" + spec.Raw);
                        }
                        if (!spec.ExplicitNone)
                        {
                            // M8-08 DSL 消费：一次吃掉 dash/back/block 与 hold/seg 片段语义（引导技用真实 duration）
                            SkillChoreography.PlayTriggers(ctx.Caster, spec, ClipSecondsFor(ctx));
                        }
                    }
                    else if (ctx.Skill != null)
                    {
                        SkillChoreography.Play(ctx.Caster, ctx.Soul, ctx.Skill, presRow != null ? presRow.EffectText : "");
                    }
                }

                string baseName = ctx.Resolved != null && !string.IsNullOrEmpty(ctx.Resolved.Name) ? ctx.Resolved.Name : ctx.Plan.NameBase;
                SkillSounds.Play(ctx.Soul, ctx.Caster, sid, ctx.Plan.WuhunId, baseName, "", null, overlayText);
                SoulSkillFx.SpawnPresentationVfx(ctx);
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[PrimitiveRunner] presentation failed: " + e.Message);
                }
            }
        }
    }
}
