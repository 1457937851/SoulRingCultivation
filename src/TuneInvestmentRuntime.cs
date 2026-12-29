using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace DouluoDalu
{
    // 单 C2：精调（魂力投入）宿主侧接入 —— **唯一读写口**（解析缓存 / 有效值 / 条件闸 / 迁移清理）。
    //
    // 职责边界：
    //   · 算术一律在 Core（TuneInvestmentRules）：本文件不写任何 ×0.005 / ×0.01 公式，只做取数、缓存、闸门与落盘；
    //   · 两段投入（2026-12-07 修订）：每条技能存「伤害段 / CD 段」两个整数，读写口按段分开；
    //     伤害段上限走 Core.MaxDamageInvestment（= 追平 ∩ 魂力上限），CD 段上限固定 Core.MaxCooldownInvestment（50）；
    //   · 持久化：单键 SoulSaveCodec.KeyTune（`skillId:dmg:cd,skillId:dmg:cd`），随玩家存档同层；
    //     **旧单段格式 `skillId:value` 由 Core.ParseTable 兼容读作「全部计入伤害段」**；
    //   · 被动禁调：Type=passive 与 真身（Type=truebody）一律不参与精调（投入恒 0，写入口直接拒绝）；
    //     真身为啥也排掉：真身伤害不走技能算伤通道（TrueBodyInput 自有一套），给它开精调等于收魂力不生效；
    //   · 迁移：技能 id 已不在已学列表 ⇒ 该条丢弃（孤儿清理）。读侧**另外**再过滤一遍，双保险：
    //     任一入口漏调 prune 也不会让脏条目生效（只是留一行存档垃圾，下次 prune 收掉）。
    //
    // 联机口径（如实）：精调表与 dd_skills / dd_rings 同一层（玩家存档自定义数据），伤害由**施法者本机**用
    //   自己的表结算（与单 B 环系数同一条路径：SkillSystem.SkillYearMultiplier → CombatDamageApplier），
    //   因此两端看到同一玩家的伤害值；这是沿用现有单一真源，不新开同步通道（新键 = 换包边界，见方案 §7）。
    public static class TuneInvestmentRuntime
    {
        // 解析缓存：以 (TuneTable 原文, LearnedSkills 原文) 为键。两张原文任一变化 ⇒ 重建。
        // 为什么缓存：伤害路径每个目标每次命中都问一次投入；LearnedSkills 解析是 CSV 拆串，不能进热路径。
        private sealed class TuneCache
        {
            public string Raw;
            public string Skills;
            public Dictionary<string, TuneEntry> Map;
            // 写 CD 收口点按 skill.Order 找回本技（SetCooldown 只有 slot/order 信息）
            public Dictionary<int, LearnedSkill> ByOrder;
        }

        private static readonly ConditionalWeakTable<SoulState, TuneCache> s_cache =
            new ConditionalWeakTable<SoulState, TuneCache>();

        // ---------------- 读 ----------------

        /// <summary>有效投入表（已按「已学 + 可精调」过滤；键 = SkillId，值 = 存储的两段档位）。热路径走缓存。</summary>
        public static Dictionary<string, TuneEntry> Entries(SoulState soul)
        {
            if (soul == null) return EmptyTable;
            return GetCache(soul).Map;
        }

        private static readonly Dictionary<string, TuneEntry> EmptyTable = new Dictionary<string, TuneEntry>(StringComparer.Ordinal);

        private static TuneCache GetCache(SoulState soul)
        {
            string raw = soul.TuneTable ?? "";
            string skills = soul.LearnedSkills ?? "";
            TuneCache cache;
            if (s_cache.TryGetValue(soul, out cache)
                && string.Equals(cache.Raw, raw, StringComparison.Ordinal)
                && string.Equals(cache.Skills, skills, StringComparison.Ordinal))
            {
                return cache;
            }
            TuneCache built = Build(raw, skills);
            if (cache != null)
            {
                cache.Raw = built.Raw;
                cache.Skills = built.Skills;
                cache.Map = built.Map;
                cache.ByOrder = built.ByOrder;
                return cache;
            }
            s_cache.Add(soul, built);
            return built;
        }

        private static TuneCache Build(string raw, string skills)
        {
            var parsed = TuneInvestmentRules.ParseTable(raw);
            var map = new Dictionary<string, TuneEntry>(StringComparer.Ordinal);
            var byOrder = new Dictionary<int, LearnedSkill>();
            var learned = SkillSystem.ParseLearned(skills);
            for (int i = 0; i < learned.Count; i++)
            {
                LearnedSkill skill = learned[i];
                if (!IsTunable(skill)) continue;
                byOrder[skill.Order] = skill;
                TuneEntry entry = TuneInvestmentRules.Get(parsed, skill.SkillId);
                if (!entry.IsEmpty) map[skill.SkillId] = entry;
            }
            return new TuneCache { Raw = raw, Skills = skills, Map = map, ByOrder = byOrder };
        }

        /// <summary>该条技能记录是否允许精调：主动技可调；被动与真身一律不可调。</summary>
        public static bool IsTunable(LearnedSkill skill)
        {
            if (skill == null) return false;
            if (string.IsNullOrEmpty(skill.SkillId)) return false;
            if (SkillIdFormat.IsPassiveType(skill.Type)) return false;
            if (string.Equals(skill.Type, SkillSlotRules.TrueBodyType, StringComparison.Ordinal)) return false;
            return true;
        }

        /// <summary>
        /// 存储档位（两段，不做上限再钳制；全零 = 无投入），已按「已学 + 可精调」过滤 —— 供 UI/探针看「存档里真有的档位」。
        /// 要看**未过滤的原文**（含孤儿/脏条目）请直接用 TuneInvestmentRules.ParseTable(soul.TuneTable)。
        /// </summary>
        public static TuneEntry StoredEntry(SoulState soul, string skillId)
        {
            return TuneInvestmentRules.Get(Entries(soul), skillId);
        }

        /// <summary>
        /// 有效档位（**消费侧唯一读口**）：存储值再按「当前环年份 + 当前魂力上限」钳一次（伤害段），
        /// CD 段按 Core 固定上限（50）钳。为什么要再钳：魂力上限会随魂骨/灵肴/被动变动，
        /// 上限掉了以后旧档位不该继续超配生效。
        /// </summary>
        public static TuneEntry EntryOf(SoulState soul, LearnedSkill skill)
        {
            if (soul == null || !IsTunable(skill)) return default(TuneEntry);
            TuneEntry stored = TuneInvestmentRules.Get(Entries(soul), skill.SkillId);
            if (stored.IsEmpty) return default(TuneEntry);
            return new TuneEntry(
                TuneInvestmentRules.ClampDamageInvestment(stored.Damage, RingYearOf(soul, skill), soul.SpiritMax),
                TuneInvestmentRules.ClampCooldownInvestment(stored.Cooldown));
        }

        /// <summary>有效伤害段投入（0 = 无投入）。消费点：CombatDamageApplier 的伤害倍率。</summary>
        public static int DamageInvestmentOf(SoulState soul, LearnedSkill skill)
        {
            return EntryOf(soul, skill).Damage;
        }

        /// <summary>有效 CD 段投入（0 = 无投入，上限 50）。消费点：SoulState.SetCooldown 的 CD 倍率。</summary>
        public static int CooldownInvestmentOf(SoulState soul, LearnedSkill skill)
        {
            return EntryOf(soul, skill).Cooldown;
        }

        /// <summary>两段之和（状态行「已投入」/ 单发魂力加价量的口径单源，UI 禁自己相加）。</summary>
        public static int TotalInvestmentOf(SoulState soul, LearnedSkill skill)
        {
            return EntryOf(soul, skill).Total;
        }

        /// <summary>该技所在魂环年份（单源 SkillSystem.EffectiveRingYear，含旧档回退口径）。</summary>
        public static int RingYearOf(SoulState soul, LearnedSkill skill)
        {
            return SkillSystem.EffectiveRingYear(soul, skill);
        }

        /// <summary>该技当前的伤害段上限（整数魂力）。UI/探针/命令共用，禁各自再算一份。</summary>
        public static int MaxDamageInvestable(SoulState soul, LearnedSkill skill)
        {
            if (soul == null || !IsTunable(skill)) return 0;
            return TuneInvestmentRules.MaxDamageInvestment(RingYearOf(soul, skill), soul.SpiritMax);
        }

        /// <summary>该技当前的 CD 段上限（固定 50；不可精调技 ⇒ 0）。UI/探针/命令共用。</summary>
        public static int MaxCooldownInvestable(SoulState soul, LearnedSkill skill)
        {
            if (soul == null || !IsTunable(skill)) return 0;
            return TuneInvestmentRules.MaxCooldownInvestment;
        }

        /// <summary>伤害倍率（伤害段未投入 ⇒ 1f，逐位不变）。消费点：CombatDamageApplier 算完环系数之后。</summary>
        public static float DamageMultiplier(SoulState soul, LearnedSkill skill)
        {
            return TuneInvestmentRules.DamageMultiplier(DamageInvestmentOf(soul, skill));
        }

        // ---------------- 效果段类型（P1：面板/命令/治疗闸共用的唯一取类口） ----------------

        /// <summary>
        /// 本次施放的「精调档主技」（**唯一取技口**）：优先 <see cref="SkillExecutionContext.Skill" />；
        /// 为空时回落按 <c>plan.SkillId</c> 在已学列表里查。
        /// <para>为什么需要回退：<c>CombatPatches.ExecuteAttackPayload</c> 构造的 ctx 只给了 Soul / Plan，
        /// <c>ctx.Skill</c> 为 null（那一处自身用 SkillSystem.FindLearnedByOrder(soul, used.Order) 反查，本片不动它）；
        /// 而赋能携带的回复载荷（W03_A09a / W07_A08a / W21_A09a 等赋能型治疗）走的正是这条 ctx。
        /// 不回退就是「面板写着治疗量 +30%、实际恒 1f」——面板与实际分叉。</para>
        /// <para>回落只用 plan.SkillId（主定义 id，旁表计划同样带它），绝不猜 Order / Slot。</para>
        /// </summary>
        public static LearnedSkill TuneSkillOf(SkillExecutionContext ctx)
        {
            if (ctx == null) return null;
            if (ctx.Skill != null) return ctx.Skill;
            if (ctx.Soul == null || ctx.Plan == null) return null;
            return FindLearned(ctx.Soul, ctx.Plan.SkillId);
        }

        /// <summary>
        /// 该技的效果段类型（数据面单源 = Core <see cref="TuneInvestmentRules.ClassifyForTune(SkillPrimitivePlan)" />）。
        /// <para>为什么走执行计划而不是定义：LearnedSkill 拿不到 SkillDefV3（要先走 SkillDefinitionLookup 全库深拷贝），
        /// 而 SkillPrimitiveRunner 本来就缓存着按技能 id 编译好的计划（面板已经为了基础 CD/魂力读过一次）。</para>
        /// <para>取不到计划（未定义的自定义 id / 加载失败）⇒ <see cref="TuneSkillKind.Unsupported" />：
        /// 不认识的技能不放大效果段，面板给「暂不支持」提示。</para>
        /// </summary>
        public static TuneSkillKind KindOf(LearnedSkill skill)
        {
            if (skill == null) return TuneSkillKind.Unsupported;
            SkillPrimitivePlan plan;
            if (!SkillPrimitiveRunner.TryGetPlan(skill, out plan)) return TuneSkillKind.Unsupported;
            return TuneInvestmentRules.ClassifyForTune(plan);
        }

        /// <summary>
        /// 位移预览：<paramref name="beforeMeters" /> = 精调前（环系数后，= 今日行为）、
        /// <paramref name="afterMeters" /> = 精调后。两数都走与运行时同一个 Core 函数
        /// （<see cref="TraversalRules.ScaleDashDistance(float, float, float)" />，含 6 米地板）⇒ 面板不重算。
        /// 取不到计划 ⇒ false（面板只显示百分比，绝不猜一个距离）。
        /// </summary>
        public static bool TryDashDistancePreview(SoulState soul, LearnedSkill skill, out float beforeMeters, out float afterMeters)
        {
            beforeMeters = 0f;
            afterMeters = 0f;
            if (soul == null || skill == null) return false;
            SkillPrimitivePlan plan;
            if (!SkillPrimitiveRunner.TryGetPlan(skill, out plan) || plan == null) return false;

            float baseMeters = TraversalRules.ResolveMaxDistance(plan.Delivery.DashDistance);
            float ringCoefficient = SkillSystem.SkillYearMultiplier(soul, skill);
            beforeMeters = TraversalRules.ScaleDashDistance(baseMeters, ringCoefficient);
            afterMeters = TraversalRules.ScaleDashDistance(baseMeters, ringCoefficient, DamageMultiplier(soul, skill));
            return true;
        }

        /// <summary>
        /// 治疗预览：<paramref name="beforeAmount" /> = 未投入的单次回复量、<paramref name="afterAmount" /> = 精调后。
        /// 基础量取 <see cref="TuneInvestmentRules.BaseHealAmount" />（只算 amount 分量），放大走
        /// <see cref="TuneInvestmentRules.ScaleEffectAmount" />（与 ExecuteHealResource 同一个乘区）。
        /// 没写 amount（纯 ratio 型回复 / 赋能旁表里的回复）⇒ false，面板只显示百分比。
        /// </summary>
        public static bool TryHealAmountPreview(SoulState soul, LearnedSkill skill, out float beforeAmount, out float afterAmount)
        {
            beforeAmount = 0f;
            afterAmount = 0f;
            if (soul == null || skill == null) return false;
            SkillPrimitivePlan plan;
            if (!SkillPrimitiveRunner.TryGetPlan(skill, out plan) || plan == null) return false;

            float baseAmount = TuneInvestmentRules.BaseHealAmount(plan);
            if (baseAmount <= 0f) return false;
            beforeAmount = baseAmount;
            afterAmount = TuneInvestmentRules.ScaleEffectAmount(baseAmount, DamageInvestmentOf(soul, skill));
            return true;
        }

        /// <summary>CD 倍率（CD 段未投入 ⇒ 1f，逐位不变）。写 CD 收口点：SoulState.SetCooldown（按 skill.Order 取）。</summary>
        public static float CooldownMultiplier(SoulState soul, LearnedSkill skill)
        {
            return TuneInvestmentRules.CooldownMultiplier(CooldownInvestmentOf(soul, skill));
        }

        /// <summary>
        /// 按技能序号（= 魂技 Order，也是 Cooldowns 字典键）取 CD 倍率 —— 给 <see cref="SoulState.SetCooldown"/> 用。
        /// 为什么不用 LearnedSkill 入参：SetCooldown 是既有签名的唯一写 CD 点（三处源码锁锚定它的调用点原文），
        /// 那里只有 slot/order；乘区收口在它内部才既不漏乘也不双算。
        /// </summary>
        public static float CooldownMultiplierOfOrder(SoulState soul, int order)
        {
            if (soul == null) return 1f;
            LearnedSkill skill;
            if (!GetCache(soul).ByOrder.TryGetValue(order, out skill)) return 1f;
            return TuneInvestmentRules.CooldownMultiplier(CooldownInvestmentOf(soul, skill));
        }

        /// <summary>单发魂力消耗（基础值 + 两段之和；两段都 0 ⇒ 原样返回 baseCost）。</summary>
        public static float CostOf(SoulState soul, LearnedSkill skill, float baseCost)
        {
            TuneEntry entry = EntryOf(soul, skill);
            return TuneInvestmentRules.EffectiveCost(baseCost, entry.Damage, entry.Cooldown);
        }

        /// <summary>
        /// 精调后的 CD 秒数（基础 CD × CD 段倍率）。UI 显示「5.0秒(0.50倍)」用——乘区在宿主侧算一次，
        /// 面板只拿结果（UI 禁自己乘倍率）。CD 段未投入 ⇒ 恰好原样返回 baseCooldownSeconds。
        /// </summary>
        public static float CooldownSecondsOf(SoulState soul, LearnedSkill skill, float baseCooldownSeconds)
        {
            int investment = CooldownInvestmentOf(soul, skill);
            if (investment <= 0) return baseCooldownSeconds;
            return baseCooldownSeconds * TuneInvestmentRules.CooldownMultiplier(investment);
        }

        /// <summary>
        /// 给已解析的账单加精调价（消费点：SkillSystem.CastSkill 的 Resolve 之后一行）。
        /// 两段都未投入 ⇒ **原样返回入参账单**（同一 struct 值，逐位不变）；只动魂力维，体力/生命/物品维不动
        /// —— 精调是「魂力换强度」，不该抬高其它三种消耗。投入部分不吃 spirit_cost_pct 折扣（折扣已在 Resolve 前生效）。
        /// </summary>
        public static SkillCostBundle WithInvestment(SoulState soul, LearnedSkill skill, SkillCostBundle baseBundle)
        {
            TuneEntry entry = EntryOf(soul, skill);
            if (entry.IsEmpty) return baseBundle;
            float spirit = TuneInvestmentRules.EffectiveCost(baseBundle.Spirit, entry.Damage, entry.Cooldown);
            return new SkillCostBundle(spirit, baseBundle.Stamina, baseBundle.Hp, baseBundle.ItemPrefab, baseBundle.ItemCount);
        }

        // ---------------- 修改条件闸（脱战 + Rested + 契合度 100%） ----------------

        /// <summary>
        /// 三条门槛全满足才允许改精调：脱战（复用 PassiveRuntime 与被动脱战 tick 同一条判据）/ Rested / 契合度 100%。
        /// 任一不满足 ⇒ false + 人话原因（调用方原样回显，不另拼文案）。
        /// </summary>
        public static bool CanModify(SoulState soul, Player player, out string reason)
        {
            reason = null;
            if (soul == null) { reason = "没有魂力状态"; return false; }
            if (soul.IsReadOnly) { reason = "只读保护模式：当前存档版本过高，无法调整精调"; return false; }
            if (!soul.IsAwakened) { reason = "尚未觉醒武魂"; return false; }
            if (soul.Mastery + 1e-3f < TuneInvestmentRules.FullMastery)
            {
                reason = "契合度未满 " + TuneInvestmentRules.FullMastery.ToString("0", CultureInfo.InvariantCulture)
                    + "%（当前 " + soul.Mastery.ToString("0.#", CultureInfo.InvariantCulture) + "%）";
                return false;
            }
            if (!PassiveRuntime.IsOutOfCombat(player, soul))
            {
                reason = "战斗中（脱战 " + PassiveOutOfCombatRules.DefaultCooldownSeconds.ToString("0", CultureInfo.InvariantCulture)
                    + " 秒且附近无警戒敌人后才能调整）";
                return false;
            }
            if (!IsRested(player)) { reason = "需要处于休息状态（Rested）"; return false; }
            return true;
        }

        /// <summary>玩家身上是否有原版 Rested 状态（名字口径单源 Core：TuneInvestmentRules.IsRestedStatusName）。</summary>
        public static bool IsRested(Player player)
        {
            if (player == null) return false;
            try
            {
                var seman = player.GetSEMan();
                if (seman == null) return false;
                // ① 逐条按资产名/m_name 匹配（容忍 (Clone) 后缀）
                var effects = seman.GetStatusEffects();
                for (int i = 0; i < effects.Count; i++)
                {
                    var se = effects[i];
                    if (se == null) continue;
                    if (TuneInvestmentRules.IsRestedStatusName(se.name)) return true;
                    if (TuneInvestmentRules.IsRestedStatusName(se.m_name)) return true;
                }
                // ② 兜底：SEMan 的哈希查询口径（比的是 m_name 的稳定哈希）
                for (int i = 0; i < TuneInvestmentRules.RestedStatusNames.Length; i++)
                {
                    if (seman.HaveStatusEffect(TuneInvestmentRules.RestedStatusNames[i].GetStableHashCode())) return true;
                }
                return false;
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[Tune] 读取状态效果失败：" + e.Message);
                return false;
            }
        }

        // ---------------- 写 ----------------

        /// <summary>
        /// 设置某技能的**伤害段**（唯一写口之一）。顺序：已学 → 可精调 → 三门槛 → 钳制 → 落盘。
        /// CD 段原值不变（读原文保留，不被本调用隐式归零）。返回 false 时 <paramref name="message" /> 带人话原因。
        /// </summary>
        public static bool TrySetDamage(SoulState soul, Player player, string skillId, int value, out string message)
        {
            return TryWrite(soul, player, skillId, value, null, out message);
        }

        /// <summary>
        /// 设置某技能的**CD 段**（唯一写口之一）。上限固定 Core.MaxCooldownInvestment（50）。
        /// 伤害段原值不变。返回 false 时 <paramref name="message" /> 带人话原因。
        /// </summary>
        public static bool TrySetCooldown(SoulState soul, Player player, string skillId, int value, out string message)
        {
            return TryWrite(soul, player, skillId, null, value, out message);
        }

        /// <summary>两段一起归零（清条目）——面板【全部归零】与调试命令共用，同样走三门槛与落盘。</summary>
        public static bool TryReset(SoulState soul, Player player, string skillId, out string message)
        {
            return TryWrite(soul, player, skillId, 0, 0, out message);
        }

        /// <summary>
        /// 写口共享实现：<paramref name="damage" /> / <paramref name="cooldown" /> 为 null 的段保持存储原值，
        /// 非 null 的段按 Core 钳制后写入。两段都 ≤ 0 ⇒ 条目删除（= 无投入）。
        /// 钳制与内存转字符串均转调 Core（本文件不写第二份 min/floor），落盘只写 SoulSaveCodec.KeyTune 那一行。
        /// </summary>
        private static bool TryWrite(SoulState soul, Player player, string skillId, int? damage, int? cooldown, out string message)
        {
            message = null;
            if (soul == null) { message = "没有魂力状态"; return false; }
            string id = (skillId ?? "").Trim();
            if (id.Length == 0) { message = "缺少魂技 id"; return false; }

            LearnedSkill skill = FindLearned(soul, id);
            if (skill == null) { message = "未学习该魂技：" + id; return false; }
            if (!IsTunable(skill))
            {
                message = "该魂技不参与精调（被动/真身）：" + id;
                return false;
            }

            string reason;
            if (!CanModify(soul, player, out reason)) { message = reason; return false; }

            int ringYear = RingYearOf(soul, skill);
            var table = TuneInvestmentRules.ParseTable(soul.TuneTable);
            // 存储侧原值（不过滤、不再钳）：只改本次请求的段，另一段原值保留（含超限旧值，读侧仍会收口）。
            TuneEntry stored = TuneInvestmentRules.Get(table, id);
            int maxDamage = TuneInvestmentRules.MaxDamageInvestment(ringYear, soul.SpiritMax);

            int nextDamage = stored.Damage;
            bool clampNotice = false;
            if (damage.HasValue)
            {
                nextDamage = TuneInvestmentRules.ClampDamageInvestment(damage.Value, ringYear, soul.SpiritMax);
                if (nextDamage != damage.Value) clampNotice = true;
            }
            int nextCooldown = stored.Cooldown;
            if (cooldown.HasValue)
            {
                nextCooldown = TuneInvestmentRules.ClampCooldownInvestment(cooldown.Value);
                if (nextCooldown != cooldown.Value) clampNotice = true;
            }

            if (nextDamage > 0 || nextCooldown > 0) table[id] = new TuneEntry(nextDamage, nextCooldown);
            else table.Remove(id);
            soul.TuneTable = TuneInvestmentRules.FormatTable(table);
            soul.Save();

            message = "精调「" + skill.DisplayName + "」"
                + "伤害段 " + nextDamage.ToString(CultureInfo.InvariantCulture)
                + "/" + maxDamage.ToString(CultureInfo.InvariantCulture)
                + " · CD 段 " + nextCooldown.ToString(CultureInfo.InvariantCulture)
                + "/" + TuneInvestmentRules.MaxCooldownInvestment.ToString(CultureInfo.InvariantCulture)
                + "｜伤害 ×" + TuneInvestmentRules.DamageMultiplier(nextDamage).ToString("0.###", CultureInfo.InvariantCulture)
                + "｜CD ×" + TuneInvestmentRules.CooldownMultiplier(nextCooldown).ToString("0.###", CultureInfo.InvariantCulture)
                + "｜单发魂力 = 基础 + " + (nextDamage + nextCooldown).ToString(CultureInfo.InvariantCulture) + " 点";
            if (clampNotice)
            {
                message += "（请求值超出上限/低于 0，已按规则钳制）";
            }
            return true;
        }

        /// <summary>按 SkillId 在已学列表里找记录（找不到返回 null）。</summary>
        public static LearnedSkill FindLearned(SoulState soul, string skillId)
        {
            if (soul == null || string.IsNullOrEmpty(skillId)) return null;
            var learned = SkillSystem.ParseLearned(soul.LearnedSkills);
            for (int i = 0; i < learned.Count; i++)
            {
                if (learned[i] != null && string.Equals(learned[i].SkillId, skillId, StringComparison.Ordinal)) return learned[i];
            }
            return null;
        }

        // ---------------- 迁移：孤儿清理 ----------------

        /// <summary>
        /// 丢掉「技能已不在已学列表（或已不可精调）」的条目，返回被丢弃的条数。
        /// 只改内存字段（soul.TuneTable），不落盘 —— 调用方决定何时 Save（读档/吸环/换魂/洗练各有自己的落盘点）。
        /// </summary>
        public static int PruneOrphans(SoulState soul)
        {
            if (soul == null || soul.IsReadOnly) return 0;
            var table = TuneInvestmentRules.ParseTable(soul.TuneTable);
            if (table.Count == 0) return 0;

            var learned = SkillSystem.ParseLearned(soul.LearnedSkills);
            var keep = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < learned.Count; i++)
            {
                if (IsTunable(learned[i])) keep.Add(learned[i].SkillId);
            }

            var orphans = new List<string>();
            foreach (KeyValuePair<string, TuneEntry> kv in table)
            {
                if (!keep.Contains(kv.Key)) orphans.Add(kv.Key);
            }
            if (orphans.Count == 0) return 0;

            for (int i = 0; i < orphans.Count; i++) table.Remove(orphans[i]);
            soul.TuneTable = TuneInvestmentRules.FormatTable(table);
            if (DouluoPlugin.Log != null)
            {
                DouluoPlugin.Log.LogInfo("[Tune] 清理 " + orphans.Count + " 条孤儿精调档位（技能已不在已学列表）："
                    + string.Join(",", orphans.ToArray()));
            }
            return orphans.Count;
        }

        /// <summary>清理并立刻落盘（读档路径用；无改动不写盘，避免读档多一次保存）。</summary>
        public static void PruneOrphansAndSave(SoulState soul)
        {
            if (soul == null || soul.IsReadOnly) return;
            if (PruneOrphans(soul) > 0) soul.Save();
        }
    }
}
