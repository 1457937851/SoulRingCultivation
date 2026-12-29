using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    /// <summary>
    /// 一次「免死金牌」触发的载荷计划（C 波 · S2 · C1）：保命之后**回多少血 / 清哪些负面 / 进多久冷却**。
    ///
    /// <para><b>它是快照，不是状态</b>：本结构在 `apply_buff:stat=death_ward` 落账的那一刻算出（作者面的
    /// `on_lethal_*` 三键 → 三个中性数值），此后只被 <c>DeathWardSaveRuntime</c> 读，不再重算。
    /// 血量上限/当前血这类「触发时刻才知道」的量不进来（见 <see cref="DeathWardSaveRules.ComputeHealAmount"/>）。</para>
    ///
    /// <para><b><see cref="HasAny"/> = false 是主约束</b>（规格 G3）：三个键一个都没写（库内 W11_A09a / W06_A09a
    /// 现状就是如此）⇒ 拦截行为逐字节等于今天（保底 1 血 + 既有反爆，不回血、不清负面、不进冷却）。</para>
    /// </summary>
    public readonly struct DeathWardSavePlan
    {
        public DeathWardSavePlan(float healPct, bool hasCleanse, SkillCleanseScope cleanseScope, float cooldownSeconds)
        {
            HealPct = healPct;
            HasCleanse = hasCleanse;
            CleanseScope = cleanseScope;
            CooldownSeconds = cooldownSeconds;
        }

        /// <summary>回血比例（% 上限血，已钳到 [0,100]）。0 = 不回血。</summary>
        public float HealPct { get; }

        /// <summary>是否清负面（<see cref="DeathWardSaveRules.OnLethalCleanseKey"/> 写了 none 或没写 ⇒ false）。</summary>
        public bool HasCleanse { get; }

        /// <summary>清负面的作用域（<see cref="HasCleanse"/> = false 时该值无意义）。</summary>
        public SkillCleanseScope CleanseScope { get; }

        /// <summary>触发后给该技能写的冷却秒数（已钳到 [0,600]）。0 = 不另写冷却。</summary>
        public float CooldownSeconds { get; }

        /// <summary>三键是否有任何一项生效（false ⇒ 整条载荷面 inert，规格 G3）。</summary>
        public bool HasAny
        {
            get { return HealPct > 0f || HasCleanse || CooldownSeconds > 0f; }
        }

        /// <summary>三键全缺省的计划（= 今天的行为）。</summary>
        public static readonly DeathWardSavePlan None = new DeathWardSavePlan(0f, false, SkillCleanseScope.All, 0f);
    }

    /// <summary>
    /// C 波 · S2 · C1（免死金牌）的**纯规则单源**：`on_lethal_*` 三键的钳制、回血量、冷却写入门与清负面词表。
    /// 零 Unity 依赖（core 层），宿主只准转调本类 —— 禁第二份「百分比 → 血量」「词表 → scope」的换算。
    ///
    /// <para><b>键位（载荷域，仅 `apply_buff` 放行）</b>：
    /// <c>on_lethal_heal_pct</c>（数值，% 上限血）/ <c>on_lethal_cleanse</c>（符号，
    /// <c>none</c>/<c>all</c>/<c>custom</c>/<c>vanilla</c>）/ <c>on_lethal_cd_s</c>（数值，秒）。
    /// 三键只服务 <c>apply_buff:stat=death_ward</c> 这一条路（拦截面只认账本 <see cref="StatusStat.DeathWard"/> 条目，
    /// 写别的 stat 由 lint 红 <c>on_lethal_keys_without_death_ward</c> 说清）。</para>
    ///
    /// <para><b>为什么钳制而不拒收</b>（规格 §1.3-1）：这三个数是「保命之后顺手做点什么」的甜面酱，
    /// 写大了的后果是「一次性回满」，不是「技能坏掉」；钳制让作者的定义照常可用（拒收会让整条技能在旧端/新端
    /// 表现分叉）。值域上限见 <see cref="MaxHealPct"/> / <see cref="MaxCooldownSeconds"/>。</para>
    ///
    /// <para><b>清负面词表为什么是四词而不是三词</b>（规格 M6）：`all`/`custom`/`vanilla` 真复用
    /// <see cref="SkillCleanseScope"/>（与 `cleanse:type=` 同一枚举、同一 <c>SkillCleanse.Apply</c>），
    /// 另加一个 <c>none</c> = 不清（缺省）。**禁给枚举加 None 成员**：那会改 `cleanse` 载荷的线上词表
    /// （换包边界），而 <c>none</c> 只是「本键没生效」的显式写法。</para>
    /// </summary>
    public static class DeathWardSaveRules
    {
        /// <summary>`on_lethal_heal_pct`：触发后回血比例（% 最大生命）。</summary>
        public const string OnLethalHealPctKey = "on_lethal_heal_pct";

        /// <summary>`on_lethal_cleanse`：触发后清负面的作用域（本类四词词表）。</summary>
        public const string OnLethalCleanseKey = "on_lethal_cleanse";

        /// <summary>`on_lethal_cd_s`：触发后给该技能写的冷却秒数。</summary>
        public const string OnLethalCooldownKey = "on_lethal_cd_s";

        /// <summary>回血比例上限（%，= 一次性回满）。钳制单源：<see cref="ResolveSavePlan"/> 与语法层共读。</summary>
        public const float MaxHealPct = 100f;

        /// <summary>触发写入的冷却上限（秒，10 分钟）。超过它已不是「触发代价」而是「报废本技」。</summary>
        public const float MaxCooldownSeconds = 600f;

        /// <summary>`on_lethal_cleanse` 的「不清」词（缺省语义）。</summary>
        public const string CleanseNoneWire = "none";

        /// <summary>`on_lethal_cleanse` 的合法词表（四词，顺序即提示顺序）。</summary>
        public static readonly IReadOnlyList<string> CleanseNames = new[] { CleanseNoneWire, "all", "custom", "vanilla" };

        /// <summary>词表提示串（`none, all, custom, vanilla`）。</summary>
        public static string CleanseWireList { get { return SkillVocabularyFormat.Join(CleanseNames); } }

        /// <summary>
        /// 把作者面的三个原值折成一份计划。NaN/负值回落 0，超上限钳到上限（<see cref="MaxHealPct"/> /
        /// <see cref="MaxCooldownSeconds"/>）。<paramref name="cleanseRaw"/> 空/缺省/<c>none</c> ⇒ 不清；
        /// 非法词同样回落「不清」（语法层已先一道硬拒，本处只是第二道防线）。
        /// </summary>
        public static DeathWardSavePlan ResolveSavePlan(float healPctRaw, string cleanseRaw, float cooldownRaw)
        {
            float healPct = ClampRange(healPctRaw, MaxHealPct);
            float cd = ClampRange(cooldownRaw, MaxCooldownSeconds);

            bool hasCleanse;
            SkillCleanseScope scope;
            TryParseCleanse(cleanseRaw, out hasCleanse, out scope);

            return new DeathWardSavePlan(healPct, hasCleanse, scope, cd);
        }

        /// <summary>
        /// 解析 `on_lethal_cleanse` 的四词词表。返回 false = 不是这四个词之一（**不是**「不清」；
        /// 「不清」的正规写法是 <c>none</c> 或干脆不写本键）。
        /// </summary>
        public static bool TryParseCleanse(string raw, out bool hasCleanse, out SkillCleanseScope scope)
        {
            hasCleanse = false;
            scope = SkillCleanseScope.All;
            if (string.IsNullOrWhiteSpace(raw)) return true;   // 没写 / 空值 = 不清（缺省）
            switch (raw.Trim())
            {
                case CleanseNoneWire:
                    return true;
                case "all":
                    hasCleanse = true;
                    scope = SkillCleanseScope.All;
                    return true;
                case "custom":
                    hasCleanse = true;
                    scope = SkillCleanseScope.Custom;
                    return true;
                case "vanilla":
                    hasCleanse = true;
                    scope = SkillCleanseScope.Vanilla;
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>`heal = heal_pct% × 最大生命`。上限血非正/NaN ⇒ 0（没有「按比例」的分母）。</summary>
        public static float ComputeHealAmount(float maxHp, float healPct)
        {
            if (float.IsNaN(maxHp) || maxHp <= 0f) return 0f;
            float pct = ClampRange(healPct, MaxHealPct);
            if (pct <= 0f) return 0f;
            float heal = maxHp * (pct / 100f);
            return float.IsNaN(heal) || heal <= 0f ? 0f : heal;
        }

        /// <summary>
        /// 保命结算后的血量：<c>min(maxHp, hp + heal)</c>（规格 G1）。
        ///
        /// <para><b>为什么必须在原版结算之后算</b>（规格 B1 的核心）：拦截的两条分支里，常见路径只改
        /// <c>hit.m_damage</c>（不调 <c>SetHealth</c>），血要等原版 `ApplyDamage` 扣完才落在 1；提前回血会被
        /// 随后这笔伤害吃掉，且 <c>hp + heal</c> 的触顶钳制也会按「受击前的血」算错
        /// （hp90 / max100 / heal30 ⇒ 得 11 而不是 31）。</para>
        /// </summary>
        public static float ComputeSavedHealth(float hpAfterSettlement, float healAmount, float maxHp)
        {
            float hp = float.IsNaN(hpAfterSettlement) ? 0f : Math.Max(0f, hpAfterSettlement);
            float heal = float.IsNaN(healAmount) ? 0f : Math.Max(0f, healAmount);
            float sum = hp + heal;
            if (float.IsNaN(sum)) sum = hp;
            if (!float.IsNaN(maxHp) && maxHp > 0f && sum > maxHp) sum = maxHp;
            return sum;
        }

        /// <summary>
        /// G4：`on_lethal_cd_s > 0` 但该技能已不在已学列表（换魂/洗技）⇒ **不写冷却**（返回 false），
        /// 由调用方记一条 LogWarning；回血与清负面**不因此中断**。
        /// </summary>
        public static bool ShouldWriteCooldown(float cooldownSeconds, bool skillFound)
        {
            if (float.IsNaN(cooldownSeconds) || cooldownSeconds <= 0f) return false;
            return skillFound;
        }

        /// <summary>
        /// 哪个 stat 的落账会登记触发载荷（= 死志护印）：**stat 名单只准住在 Core**。
        ///
        /// <para>与 `SkillChargeRules.IsLegacyChargeStat` 同一条纪律（锁：`SkillChargeRulesTests.SourceLock_LegacyWhitelistSunkToCore…`
        /// 禁止宿主里出现 `stat == StatusStat.X` 字面量）：宿主 `ApplySingleBuffEntry` 只准问本函数，
        /// 否则「哪些 stat 算护印」会出现第二份口径（将来把护印扩成 seal/ward 两族时，两份口径会分叉）。</para>
        /// </summary>
        public static bool IsSaveTriggeringStat(StatusStat stat)
        {
            return stat == StatusStat.DeathWard;
        }

        private static float ClampRange(float raw, float max)
        {
            if (float.IsNaN(raw) || raw <= 0f) return 0f;
            return raw > max ? max : raw;
        }
    }
}
