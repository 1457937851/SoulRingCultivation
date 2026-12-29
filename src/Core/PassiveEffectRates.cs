using System;
using System.Collections.Generic;
using System.Globalization;

namespace DouluoDalu
{
    /// <summary>被动效果的计价类（与主动 <c>SkillIntegralRates</c> 的「percent / flat」同语义）。</summary>
    public enum PassivePricingKind
    {
        /// <summary>百分比类（-pct）。</summary>
        Percent,
        /// <summary>定值类（点 / 点每秒）。</summary>
        Flat,
        /// <summary>不单独计价（无槽位的弃用键；当前 36 键全部有价）。</summary>
        Unpriced
    }

    /// <summary>一条被动效果费率（单源表的一行）。</summary>
    public sealed class PassiveEffectRate
    {
        public PassiveEffectRate(string wire, PassiveSlot slot, PassivePricingKind pricing, float ratePerUnit,
                                 float doseMaxBuiltin, float strengthEquiv, string note)
        {
            Wire = wire ?? "";
            Slot = slot;
            Pricing = pricing;
            RatePerUnit = ratePerUnit;
            DoseMaxBuiltin = doseMaxBuiltin;
            StrengthEquiv = strengthEquiv;
            Note = note ?? "";
        }

        /// <summary>规范 wire 键（`attack_pct` 不单列 —— 它与 `damage_pct` 同槽，经 <see cref="PassiveSlotKeys"/> 别名继承）。</summary>
        public string Wire { get; }
        /// <summary>槽位（**费率/帽/scope 判据全按槽位单源**，wire 别名自动继承）。</summary>
        public PassiveSlot Slot { get; }
        public PassivePricingKind Pricing { get; }
        /// <summary>费率：分 / 单位（α=1.00 等伤等效归一化，见 `rate_table_35.md`）。</summary>
        public float RatePerUnit { get; }
        /// <summary>**内置最大用量**（内置 504 该槽实测最大值）：只作说明/校准锚，不参与计价。</summary>
        public float DoseMaxBuiltin { get; }
        /// <summary>内置满值的等效分（= RatePerUnit × DoseMaxBuiltin，α=1.00 校准达成零负分的锚点）。</summary>
        public float StrengthEquiv { get; }
        public string Note { get; }
    }

    /// <summary>
    /// 被动效果**计耗分**费率单源（规格 passive-balance §6「丙」，2026-12-10）。
    ///
    /// <para>**为什么要有这张表**：被动原本是免费容器（H8），可放性只靠「技能位数量」自然约束；一旦允许
    /// 工坊自定义被动，「全效果满值堆」就是白送强度。本表把每条被动属性行折算成等效耗分，进
    /// <see cref="SkillForgeIntegralRules.Estimate"/> 的 <c>EffectCost</c> 分量，与主动共用同一套额度。</para>
    ///
    /// <para>**费率口径（α=1.00，等伤等效归一化）**：取 `rate_table_35.md` 的「费率(分/单位)」列；
    /// 校准目标 = 内置 504 条在「基础分 20 / 正常年份基数 3.4」额度下**逐行零负分**
    /// （最小裕量 +10.568 含模式折扣 / +4.237 保守），因此费率**只许动一次校准结果**，禁单方面加价。
    /// 分数用分数形式书写（`5f / 6f` 而非 `0.8333f`），与校准脚本的 `equiv ÷ max` 逐位同源。</para>
    ///
    /// <para>**三条硬纪律**：① 只按**槽位**登记（<see cref="PassiveSlotKeys.IsScopeModifierWireKey"/> /
    /// `TryGetDeclaredCap` 同一张键→槽表），`attack_pct` 与 `damage_pct` 同槽 ⇒ 同费率，**禁手写第二份别名表**
    /// （否则 `attack_pct=20` 等于免费拿 `damage_pct` 的效果——审察漏洞 1）；② 弃用键（无槽位）⇒ 费率 0；
    /// ③ 本表**不乘**真身 ×2 / 年份 ×1.6（那是运行期乘区，与主动同侧）。</para>
    /// </summary>
    public static class PassiveEffectRates
    {
        // ============================================================================================
        // cfg 覆盖层（批 3b）：**只覆盖费率值，不覆盖表**
        //   宿主 SkillGovernanceConfig.BindPassiveRates 按 PassiveEffectRates.All 逐行建键（键名 = 行 Wire，
        //   缺省 = 行 RatePerUnit），另加一个全局系数 α 键。这里只留两个委托注入点 + Core 侧脏值收敛，
        //   保证「单源表 + cfg 覆盖」永远长不出第二套费率表（禁在 cfg 层重列一遍费率）。
        // ============================================================================================

        /// <summary>α 缺省（= 1.00 校准值；cfg 未绑定/脏值回落此值）。</summary>
        public const float DefaultAlpha = 1f;

        /// <summary>
        /// cfg 费率覆盖解析器（宿主 <c>SkillGovernanceConfig.BindPassiveRates</c> 注入）：
        /// 入参 = **规范 wire**（<see cref="PassiveEffectRate.Wire"/>，即费率行的键），返回 null = 用表值。
        /// **只覆盖值，不覆盖表**：覆盖不到的行一律回落 <see cref="PassiveEffectRate.RatePerUnit"/>。
        /// </summary>
        public static Func<string, float?> RateOverrideResolver;

        /// <summary>α 解析器（宿主注入；未注入 ⇒ <see cref="DefaultAlpha"/> = 1.00 校准值）。</summary>
        public static Func<float> AlphaResolver;

        /// <summary>α 现读值（脏值回落 <see cref="DefaultAlpha"/>；全局倍率可大可小，但不许归零白送）。</summary>
        public static float Alpha
        {
            get
            {
                Func<float> resolver = AlphaResolver;
                if (resolver == null) return DefaultAlpha;
                float a = resolver();
                return IsUsableRate(a) ? a : DefaultAlpha;
            }
        }

        // ============================================================================================
        // 触发折扣（模式权重；2026-12-23 尘拍板：按触发机制的真实生效面细化分档 + 条件细化）
        //   合法 mode×trigger 全集定义；未列组合缺省 1.0 保守收费，禁哑 0。
        //   旧 5 档（常驻 1.0 / 条件型 0.5 / 背刺 0.35 / 事件 0.5 / 光环 0.6）→ 新表：
        //     常驻(none)/真身激活(true_body_active) 1.00；脱战 0.50；背刺 0.35；
        //     友军光环 0.60（include_self=0 再 ×0.75 ⇒ 0.45）；
        //     hp_below 按 hp_pct 分档（≤30 ⇒ 0.30 / ≤40 ⇒ 0.40 / ≤50 ⇒ 0.45 / >50或缺省 ⇒ 0.50）；
        //     on_hit 0.50；on_hit_taken 0.45；on_kill 0.40；on_block 0.35；on_dodge 0.30。
        // ============================================================================================

        /// <summary>常驻（none）与真身期常驻（true_body_active）：全额。</summary>
        public const float WeightPermanent = 1f;
        /// <summary>脱战（out_of_combat）与 hp_below 缺省/超阈值档（>50% 或缺省）：0.50。</summary>
        public const float WeightConditional = 0.5f;
        /// <summary>hp_below 按 hp_pct 分档：≤30 → 0.30；≤40 → 0.40；≤50 → 0.45（>50/缺省回落 <see cref="WeightConditional"/>）。</summary>
        public const float WeightHpBelow30 = 0.30f;
        public const float WeightHpBelow40 = 0.40f;
        public const float WeightHpBelow50 = 0.45f;
        /// <summary>背击：需要站位条件，命中面窄 → 0.35。</summary>
        public const float WeightBackstab = 0.35f;
        /// <summary>友军光环：受益面是队友，按 0.60 计。</summary>
        public const float WeightAllyAura = 0.6f;
        /// <summary>友军光环不含自己（passive_condition.include_self=0）再 ×0.75 ⇒ 0.45。</summary>
        public const float WeightAllyAuraExcludeSelfFactor = 0.75f;
        /// <summary>命中时（on_hit）：离散事件 0.50。</summary>
        public const float WeightEvent = 0.5f;
        /// <summary>受伤时（on_hit_taken）：0.45。</summary>
        public const float WeightOnHitTaken = 0.45f;
        /// <summary>击杀时（on_kill）：0.40。</summary>
        public const float WeightOnKill = 0.40f;
        /// <summary>格挡时（on_block）：0.35。</summary>
        public const float WeightOnBlock = 0.35f;
        /// <summary>翻滚时（on_dodge）：0.30。</summary>
        public const float WeightOnDodge = 0.30f;
        /// <summary>未登记组合的缺省权重（保守：按全额收费，**禁**回落 0 变成免费）。</summary>
        public const float WeightDefault = 1f;

        /// <summary>
        /// 触发折扣：**按 trigger 分档**（`mode` 形参保留给「同一 trigger 在不同 mode 下语义不同」的将来分档）。
        /// 不带条件容器（无 hp_pct / include_self ⇒ 二者均走「缺省」档）。
        /// </summary>
        public static float ModeWeight(PassiveMode mode, PassiveTrigger trigger)
        {
            return ModeWeight(mode, trigger, null);
        }

        /// <summary>
        /// 触发折扣（带 <c>passive_condition</c> 条件细化）：
        /// <list type="bullet">
        /// <item><c>none</c>（常驻）/ <c>true_body_active</c>：1.00；</item>
        /// <item><c>out_of_combat</c>：0.50；<c>backstab</c>：0.35；</item>
        /// <item><c>ally_aura</c>：0.60；<c>include_self=0</c>（不含自己）再 ×0.75 ⇒ 0.45
        ///（读侧判据委托运行时同一单源 <see cref="AuraPulseRules.ResolveIncludeSelf"/>）；</item>
        /// <item><c>hp_below</c>：按 <c>hp_pct</c> 分档 ≤30 ⇒ 0.30 / ≤40 ⇒ 0.40 / ≤50 ⇒ 0.45 / &gt;50 或缺省 ⇒ 0.50；</item>
        /// <item><c>on_hit</c> 0.50；<c>on_hit_taken</c> 0.45；<c>on_kill</c> 0.40；<c>on_block</c> 0.35；<c>on_dodge</c> 0.30；</item>
        /// <item>未登记组合：1.00（保守全额，禁哑 0）。</item>
        /// </list>
        /// </summary>
        public static float ModeWeight(PassiveMode mode, PassiveTrigger trigger, IReadOnlyDictionary<string, string> condition)
        {
            switch (trigger)
            {
                case PassiveTrigger.None:
                    return WeightPermanent;
                case PassiveTrigger.TrueBodyActive:
                    return WeightPermanent;
                case PassiveTrigger.HpBelow:
                    return HpBelowWeight(condition);
                case PassiveTrigger.OutOfCombat:
                    return WeightConditional;
                case PassiveTrigger.Backstab:
                    return WeightBackstab;
                case PassiveTrigger.OnHit:
                    return WeightEvent;
                case PassiveTrigger.OnHitTaken:
                    return WeightOnHitTaken;
                case PassiveTrigger.OnKill:
                    return WeightOnKill;
                case PassiveTrigger.OnBlock:
                    return WeightOnBlock;
                case PassiveTrigger.OnDodge:
                    return WeightOnDodge;
                case PassiveTrigger.AllyAura:
                    return AllyAuraWeight(condition);
                default:
                    return WeightDefault;
            }
        }

        /// <summary>hp_below 分档：hp_pct ≤30 → 0.30；≤40 → 0.40；≤50 → 0.45；>50 / 缺省 / 脏值 → 0.50（保守）。</summary>
        private static float HpBelowWeight(IReadOnlyDictionary<string, string> condition)
        {
            float hp;
            if (!TryConditionNumber(condition, HpThresholdKey, out hp)) return WeightConditional;
            if (hp <= 30f) return WeightHpBelow30;
            if (hp <= 40f) return WeightHpBelow40;
            if (hp <= 50f) return WeightHpBelow50;
            return WeightConditional;
        }

        /// <summary>
        /// 友军光环：含自己 0.60；<c>include_self=0</c>（不含自己）再 ×0.75 ⇒ 0.45。
        /// 读侧口径与运行时完全同源（<see cref="AuraPulseRules.ResolveIncludeSelf"/>：缺省/&lt;0 = 含自己；0 = 不含）。
        /// </summary>
        private static float AllyAuraWeight(IReadOnlyDictionary<string, string> condition)
        {
            float raw;
            float declared = TryConditionNumber(condition, AuraPulseRules.IncludeSelfKey, out raw) ? raw : -1f;
            bool includeSelf = AuraPulseRules.ResolveIncludeSelf(new[] { declared });
            return includeSelf ? WeightAllyAura : WeightAllyAura * WeightAllyAuraExcludeSelfFactor;
        }

        /// <summary>hp_below 的阈值键名（与运行时 PassiveEngine 读的条件键同名）。</summary>
        private const string HpThresholdKey = "hp_pct";

        private static bool TryConditionNumber(IReadOnlyDictionary<string, string> condition, string key, out float value)
        {
            value = 0f;
            if (condition == null) return false;
            string text;
            if (!condition.TryGetValue(key, out text) || string.IsNullOrEmpty(text)) return false;
            return SkillParamSyntax.TryParseNumber(text, out value);
        }

        /// <summary>
        /// 触发几率系数（**只有会掷点的路径才乘**）：判据单源 <see cref="PassiveDefParamRules.IsChanceConsumed"/>——
        /// 事件型 5 个（on_hit / on_hit_taken / on_kill / on_block / on_dodge）+ 条件型背刺（backstab）消费几率；
        /// 其余 5 个（none / true_body_active / out_of_combat / hp_below / ally_aura）不掷点 ⇒ 恒 1（写了非 100% 也不应当打折，lint 另黄码）。
        /// 值收敛同一 sanitize（<see cref="PassiveRowShape.ChancePct"/>：NaN/±Inf/≤0 → 0；≥1 → 1）。
        /// </summary>
        public static float ChanceWeight(PassiveMode mode, PassiveTrigger trigger, float chance01)
        {
            if (!PassiveDefParamRules.IsChanceConsumed(mode, trigger)) return 1f;
            return PassiveRowShape.ChancePct(chance01) * 0.01f;
        }

        // ============================================================================================
        // 作用域折扣（§6：scope 修饰槽 ×0.6，判据走既有槽级单源）
        // ============================================================================================

        /// <summary>
        /// `scope_tag` 非空时，三个「流派修饰槽」（damage/stagger/knockback）只对该流派生效 ⇒ 打折 0.6。
        /// 判据**只用** <see cref="PassiveSlotKeys.IsScopeModifierSlot"/>（槽级；`attack_pct` 同槽自动覆盖），
        /// 禁手写三键名第二份。
        /// </summary>
        public const float ScopeDiscount = 0.6f;

        // ============================================================================================
        // 费率表（35 槽单源；α=1.00）
        // ============================================================================================

        private static readonly PassiveEffectRate[] s_all = BuildAll();
        private static readonly Dictionary<PassiveSlot, PassiveEffectRate> s_bySlot = BuildBySlot();

        /// <summary>全部费率行（声明序）。</summary>
        public static IReadOnlyList<PassiveEffectRate> All { get { return s_all; } }

        private static PassiveEffectRate[] BuildAll()
        {
            // 分/单位 = 等伤等效(内置满值) ÷ 内置最大用量（rate_table_35.md「费率(分/单位)」列，α=1.00）。
            // 分数形式书写 ⇒ 与校准脚本的除法逐位同源（禁写 0.8333 这类近似小数）。
            var list = new List<PassiveEffectRate>(35);

            // ---- percent（百分比）----
            list.Add(E("spirit_regen", 1.5f, 2f, PassivePricingKind.Flat,
                "每秒定值魂力回复（§6 费率 1.5/点）；与主动侧 percent 分母口径不同源，数据缺陷另单"));
            list.Add(E("hp_regen", 4f / 3f, 3f, PassivePricingKind.Flat,
                "每秒定值生命回复（费率 4/3 ≈ 1.3333）"));
            list.Add(E("lifesteal_pct", 13f / 12f, 6f, PassivePricingKind.Percent,
                "吸血（费率 13/12 ≈ 1.0833；内置满值 6% ≈ 6.5 分）"));
            list.Add(E("damage_pct", 1f, 10f, PassivePricingKind.Percent,
                "伤害加成（费率 1.0；`attack_pct` 同槽继承本行，禁另立一行）"));
            list.Add(E("hp_max_pct", 1f, 6f, PassivePricingKind.Percent, "生命上限 %"));
            list.Add(E("res_all_pct", 1f, 5f, PassivePricingKind.Percent, "全抗"));
            list.Add(E("crit_chance_pct", 0.9f, 10f, PassivePricingKind.Percent, "暴击率"));
            list.Add(E("attack_speed_pct", 0.875f, 12f, PassivePricingKind.Percent, "攻击速度（费率 7/8）"));
            list.Add(E("stamina_regen", 5f / 6f, 0.6f, PassivePricingKind.Percent,
                "体力回复**乘率百分比**（消费端 CombatPipeline.ComputeStaminaRegenMultiplier = max(0.1, base+pct/100)，"
                + "手续费率 5/6；不动主动词表的 percent/80 口径）"));
            list.Add(E("cooldown_pct", 5f / 6f, 6f, PassivePricingKind.Percent, "冷却缩减（手续费率 5/6）"));
            list.Add(E("stagger_pct", 0.75f, 6f, PassivePricingKind.Percent, "削韧（scope 修饰槽之一）"));
            list.Add(E("phys_res_pct", 0.7f, 10f, PassivePricingKind.Percent, "物理抗性"));
            list.Add(E("move_speed_pct", 0.5f, 7f, PassivePricingKind.Percent, "移动速度"));
            list.Add(E("stamina_cost_pct", 0.5f, 6f, PassivePricingKind.Percent,
                "体力消耗 %（**负值才是收益**：计费值取 max(0,−value)，见 Cost 的符号语义）"));
            list.Add(E("elem_res_pct", 0.5f, 6f, PassivePricingKind.Percent, "元素抗性（泛）"));
            list.Add(E("block_reduce_pct", 0.5f, 6f, PassivePricingKind.Percent, "格挡减伤 %"));
            list.Add(E("affinity", 0.375f, 8f, PassivePricingKind.Percent, "契合度获取（费率 3/8）"));
            list.Add(E("crit_damage_pct", 0.35f, 10f, PassivePricingKind.Percent, "暴击伤害"));
            list.Add(E("hit_slow_pct", 0.35f, 10f, PassivePricingKind.Percent,
                "对敌命中减速（唯一对敌槽；内置 2 行均 on_hit ⇒ 按事件权重计）"));
            list.Add(E("fire_res_pct", 0.32f, 10f, PassivePricingKind.Percent, "火焰抗性"));
            list.Add(E("frost_res_pct", 0.32f, 10f, PassivePricingKind.Percent, "冰霜抗性"));
            list.Add(E("poison_res_pct", 7f / 22f, 11f, PassivePricingKind.Percent, "毒素抗性（费率 ≈0.3182）"));
            list.Add(E("lightning_res_pct", 19f / 60f, 12f, PassivePricingKind.Percent, "闪电抗性（费率 ≈0.3167）"));
            list.Add(E("armor_pct", 2.5f / 8f, 8f, PassivePricingKind.Percent, "护甲 %（费率 5/16）"));
            list.Add(E("next_attack_pct", 5f / 18f, 18f, PassivePricingKind.Percent, "下次攻击加成（费率 ≈0.2778）"));
            list.Add(E("knockback_pct", 0.25f, 8f, PassivePricingKind.Percent, "击退（scope 修饰槽之一）"));
            list.Add(E("swim_speed_pct", 1f / 12f, 12f, PassivePricingKind.Percent, "游泳速度"));
            list.Add(E("fall_dmg_reduce_pct", 1f / 15f, 15f, PassivePricingKind.Percent, "坠落减伤"));

            // ---- flat（定值）----
            list.Add(E("armor_flat", 0.5f, 3f, PassivePricingKind.Flat, "护甲定值"));
            list.Add(E("hp_max_flat", 0.2f, 15f, PassivePricingKind.Flat, "生命上限定值"));
            list.Add(E("shield_hp", 0.2f, 20f, PassivePricingKind.Flat, "护盾值（盾独立上账，不入时效包）"));
            list.Add(E("spirit_max", 2f / 15f, 15f, PassivePricingKind.Flat, "魂力上限（费率 ≈0.1333）"));
            list.Add(E("stamina_max", 0.1f, 20f, PassivePricingKind.Flat, "体力上限"));
            list.Add(E("block_value", 0.1f, 20f, PassivePricingKind.Flat, "格挡值"));
            list.Add(E("carry_weight", 1f / 30f, 30f, PassivePricingKind.Flat, "负重（费率 ≈0.0333）"));

            return list.ToArray();
        }

        private static Dictionary<PassiveSlot, PassiveEffectRate> BuildBySlot()
        {
            var map = new Dictionary<PassiveSlot, PassiveEffectRate>();
            for (int i = 0; i < s_all.Length; i++)
            {
                // 同槽只登记一次（alias 由 PassiveSlotKeys 解析，禁在表里出现第二次）
                if (!map.ContainsKey(s_all[i].Slot)) map[s_all[i].Slot] = s_all[i];
            }
            return map;
        }

        private static PassiveEffectRate E(string wire, float rate, float doseMaxBuiltin, PassivePricingKind pricing, string note)
        {
            PassiveSlot slot;
            if (!PassiveSlotKeys.TryResolve(wire, out slot))
            {
                throw new ArgumentException("费率行的 wire 键不在被动键→槽表里：" + wire, "wire");
            }
            return new PassiveEffectRate(wire, slot, pricing, rate, doseMaxBuiltin, rate * doseMaxBuiltin, note);
        }

        /// <summary>
        /// wire 键 → 费率（分/单位）。经 <see cref="PassiveSlotKeys.TryResolve"/> 同一张键→槽表 ⇒
        /// `attack_pct` 自动继承 `damage_pct` 的费率；无槽弃用键返回 0（= 不计价）。
        /// </summary>
        public static float Rate(string wire)
        {
            PassiveSlot slot;
            if (!PassiveSlotKeys.TryResolve(wire, out slot)) return 0f;
            PassiveEffectRate row;
            return s_bySlot.TryGetValue(slot, out row) ? Rate(row) : 0f;
        }

        /// <summary>
        /// 行的**生效费率**（分/单位）= （cfg 覆盖 ?? 表值）× α。
        /// <para>**单源铁律**：cfg 只覆盖「费率值」，**不得另立第二套费率表** —— 覆盖以规范 wire
        /// （<see cref="PassiveEffectRate.Wire"/>）为键，命中不到就回落表值；`attack_pct` 这类同槽别名
        /// 自动继承 `damage_pct` 的覆盖，禁为别名再开一个 cfg 键。</para>
        /// <para>脏值（≤ 0 / NaN / ±Inf）一律回落表值：费率为 0 等于白送强度，宁可变贵不许白送。</para>
        /// </summary>
        public static float Rate(PassiveEffectRate row)
        {
            if (row == null) return 0f;
            float rate = row.RatePerUnit;
            Func<string, float?> resolver = RateOverrideResolver;
            if (resolver != null && !string.IsNullOrEmpty(row.Wire))
            {
                float? over = resolver(row.Wire);
                if (over.HasValue && IsUsableRate(over.Value)) rate = over.Value;
            }
            return rate * Alpha;
        }

        /// <summary>
        /// 表值本身（**不含 cfg 覆盖与 α**）：宿主建 cfg 缺省、文档/审计比对用。
        /// 覆盖只能从这个值出发 —— 任何第二份缺省表都会让「单源」名存实亡。
        /// </summary>
        public static float DefaultRate(string wire)
        {
            PassiveSlot slot;
            if (!PassiveSlotKeys.TryResolve(wire, out slot)) return 0f;
            PassiveEffectRate row;
            return s_bySlot.TryGetValue(slot, out row) ? row.RatePerUnit : 0f;
        }

        private static bool IsUsableRate(float v)
        {
            return float.IsFinite(v) && v > 0f;
        }

        /// <summary>wire 键 → 费率行；无槽弃用键返回 false。</summary>
        public static bool TryGetRate(string wire, out float rate)
        {
            rate = 0f;
            PassiveSlot slot;
            if (!PassiveSlotKeys.TryResolve(wire, out slot)) return false;
            PassiveEffectRate row;
            if (!s_bySlot.TryGetValue(slot, out row)) return false;
            rate = Rate(row);
            return true;
        }

        /// <summary>槽位 → 费率行（面板/文档按槽取用；未登记 ⇒ false）。</summary>
        public static bool TryGetRow(PassiveSlot slot, out PassiveEffectRate row)
        {
            return s_bySlot.TryGetValue(slot, out row);
        }

        /// <summary>
        /// 计价类 wire（`percent` / `flat` / `unpriced`）：schema 导出 / 文档 / 面板共用一份，禁各写一遍。
        /// <para>与主动 <see cref="SkillIntegralRates"/> 的「percent / flat」同语义。</para>
        /// </summary>
        public static string PricingWire(PassivePricingKind kind)
        {
            switch (kind)
            {
                case PassivePricingKind.Percent: return "percent";
                case PassivePricingKind.Flat: return "flat";
                default: return "unpriced";
            }
        }

        /// <summary>
        /// 玩家说明单源常量（尘拍 2026-12-25 换新说法）：只讲放大规则（魂环年份最高 ×1.6 / 真身被动 ×2），不再写「免费 / 不计分」。
        /// <para>**落点（审察裁决 ⑧）**：①工坊 `effects.stat` / `effects.value` 的元数据 notes；
        /// ②工坊被动编辑面板提示行；③平衡面板被动费率区注记。
        /// **绝不进 <c>SkillForgeDescription.GeneratePassive</c> 尾注**：会被自动描述污染（描述讲效果不讲账单），
        /// 且 P1a/P1b 共 103 处精确串锁会全翻（内置 504 全 `desc_auto=false`）。</para>
        /// </summary>
        public const string PlayerGrowthFreeNote =
            "魂环年份放大：每条被动按教它那枚魂环的年份，最高 ×1.6（+15%/10 倍，封顶 +60%）；真身开启时真身被动 ×2。";

        /// <summary>
        /// 工坊 score 列文案（与 <see cref="ForgeFieldMetaTable"/> 同源，批 3b 接入）：如
        /// 「每 1% −1 分（内置最大 10%；超内置最大 ×2 单价、超 2 倍 ×4 单价）」。未登记键返回空串（调用方自行回落）。
        /// <para>**现读生效费率**（含 cfg 覆盖与 α）：面板/文档看到的数字就是引擎拿去计价的那个数，不允许两套口径。</para>
        /// </summary>
        public static string Text(string wire)
        {
            PassiveSlot slot;
            if (!PassiveSlotKeys.TryResolve(wire, out slot)) return "";
            PassiveEffectRate row;
            if (!s_bySlot.TryGetValue(slot, out row)) return "";
            string unit = PassiveSlotKeys.UnitSuffixLabel(slot);
            return "每 1" + unit + " −" + N(Rate(row)) + " 分（内置最大 " + N(row.DoseMaxBuiltin) + unit
                + "；" + ProgressiveShortText() + "）";
        }

        /// <summary>
        /// 三段累进的短描述（接在「每 1 点 −R 分（内置最大 t）」后；数字现取常量，禁另写一份字面量）。
        /// </summary>
        public static string ProgressiveShortText()
        {
            return "超内置最大 ×" + N(ProgressiveTier2Multiplier) + " 单价、超 " + N(ProgressiveTier2Multiplier)
                   + " 倍 ×" + N(ProgressiveTier3Multiplier) + " 单价";
        }

        private static string N(float v)
        {
            return v.ToString("0.####", CultureInfo.InvariantCulture);
        }

        // ============================================================================================
        // 工坊 score 列文案（批 3b：H8「被动免费」退役）
        //   为什么放这里：旧文案「免费（Q5 拍板，技能位数量天然约束）」是 H8 时代的话术，被动一旦计费
        //   就成了谎；而数字又必须与计价同源（否则手改费率后文案立即过期）。所以文案由本表**现场拼**，
        //   费用例一律走 <see cref="Text(string)"/>（生效费率），表外禁写第二份数字。
        // ============================================================================================

        /// <summary>
        /// 工坊 `effects.stat` 行的 score 列文案（与主动同口径的「每 1 点扣 X 分」式说法；
        /// 2026-12-25 随 P2 三段累进更新说法）。
        /// <para>快照时机：<see cref="ForgeFieldMetaTable"/> 是静态表，文案在**首次访问时**成串 ⇒
        /// 宿主启动时 cfg 已绑定（见 <c>SkillGovernanceConfig.BindPassiveRates</c>），显示的就是当时生效的费率；
        /// cfg 热改后的实时数字看平衡面板（批 5）或直接 <see cref="Text(string)"/>。</para>
        /// </summary>
        public static string StatColumnScoreText()
        {
            return "按属性逐键扣分（费率单源 PassiveEffectRates，与主动同口径「每 1 点扣 X 分」）：如 " + Text("damage_pct")
                + "、" + Text("armor_flat") + "；每行各自扣分、多行累加，与主动共用同一份基础分额度。" + ProgressiveRuleText() + "。"
                + TriggerDiscountText() + "。" + ChanceDiscountText() + "。";
        }

        /// <summary>工坊 `effects.value` 行的 score 列文案（「每 1 点扣 X 分」式说法 + 累进 + 触发折扣）。</summary>
        public static string ValueColumnScoreText()
        {
            return "本行扣分 = 数值 × 所属属性每 1 点扣分（费率如 " + Text("damage_pct") + "）× 触发折扣 × 触发几率；"
                + "减益方向（自减伤害 / 增加体力消耗 / 让敌人更快）不计费也不计分。" + ProgressiveRuleText() + "。"
                + TriggerDiscountText() + "。" + ChanceDiscountText() + "。";
        }

        /// <summary>
        /// 三段累进规则说明（工坊 / 平衡面板 / 文档 单源；数字现取本类常量）。
        /// 2026-12-25 尘拍板 P2：阈值 = 该槽内置最大值 t；≤t 按原价 R，t<v≤2t 的超出部分按 2R，v>2t 再往上按 4R。
        /// </summary>
        public static string ProgressiveRuleText()
        {
            return "三段累进计价（阈值 = 该属性内置最大）：≤内置最大按原价 R；超过到 " + N(ProgressiveTier2Multiplier)
                + " 倍内置最大按 " + N(ProgressiveTier2Multiplier) + " 倍单价；再往上按 " + N(ProgressiveTier3Multiplier)
                + " 倍单价（内置 504 条数值全在内置最大内 ⇒ 一律原价）";
        }

        /// <summary>
        /// 触发折扣说明（工坊提示 / 平衡面板注记共用单源；数字现取本类常量，禁另写一份字面量）。
        /// 新口径（2026-12-23 尘拍板）：常驻/真身全额，脱战 50%，背刺 35%，友军光环 60%（不含自己 45%），
        /// 血量阈值按 hp_pct 分档 30/40/45%（≤30/40/50%），命中 50%、受伤 45%、击杀 40%、格挡 35%、翻滚 30%。
        /// </summary>
        public static string TriggerDiscountText()
        {
            return "触发折扣：常驻/真身 " + Pct(WeightPermanent) + "、脱战 " + Pct(WeightConditional) + "、背刺 " + Pct(WeightBackstab)
                + "、光环 " + Pct(WeightAllyAura) + "（不含自己 " + Pct(WeightAllyAura * WeightAllyAuraExcludeSelfFactor) + "）"
                + "、血阈 " + Pct(WeightHpBelow30) + "/" + Pct(WeightHpBelow40) + "/" + Pct(WeightHpBelow50) + "（hp≤30/40/50%）"
                + "、命中 " + Pct(WeightEvent) + "、受伤 " + Pct(WeightOnHitTaken) + "、击杀 " + Pct(WeightOnKill)
                + "、格挡 " + Pct(WeightOnBlock) + "、翻滚 " + Pct(WeightOnDodge);
        }

        /// <summary>工坊 `include_self`（光环也给自己）行的 score 文案：开关不单独计费，但关掉会降光环折扣（数字现取常量）。</summary>
        public static string IncludeSelfScoreText()
        {
            return "免费（开关本身不计费；关 = 光环不含自己 ⇒ 耗分权重 " + Pct(WeightAllyAura) + " → "
                + Pct(WeightAllyAura * WeightAllyAuraExcludeSelfFactor) + "）";
        }

        /// <summary>触发几率说明（只有事件型 / 背刺时掷点；档位串现取 <see cref="PassiveChanceTiers.LabelsText"/>）。</summary>
        public static string ChanceDiscountText()
        {
            return "触发几率只对事件型/背刺生效（五档 " + PassiveChanceTiers.LabelsText + "），按几率再乘：50% 几率 = 再打五折";
        }

        private static string Pct(float ratio)
        {
            return (ratio * 100f).ToString("0.#", CultureInfo.InvariantCulture) + "%";
        }

        // ============================================================================================
        // 计费（PassiveCost）：符号语义 + 模式权重 + scope 折扣
        // ============================================================================================

        /// <summary>
        /// 计费值（**符号语义，审察必修**）：只有「收益方向」的值才收钱。
        /// <list type="bullet">
        /// <item>普通键：`max(0, value)` —— `damage_pct=-10`（自减伤害）是减益，**不付钱也不产分**；</item>
        /// <item>`stamina_cost_pct`：`max(0, -value)` —— 负值 = 省耐（收益）才收，正值 = 增耗（减益）免费；</item>
        /// <item>`hit_slow_pct`：`max(0, value)` —— 负值 = 加速敌人（帮倒忙），免费。</item>
        /// </list>
        /// 禁 `Σ|value|` 对减益收费（那等于「设计缺陷要付钱」，把创作往反方向推）。
        /// </summary>
        public static float BillableValue(PassiveSlot slot, float raw)
        {
            if (!float.IsFinite(raw)) return 0f;
            if (slot == PassiveSlot.StaminaCostPct) return Math.Max(0f, -raw);
            return Math.Max(0f, raw);
        }

        // ============================================================================================
        // 三段累进（P2，2026-12-25 尘拍板）：阈值 = 该槽内置最大值 t（费率行 DoseMaxBuiltin 单源），单价逐段翻
        //   v ≤ t       → v × R
        //   t < v ≤ 2t  → t×R + (v−t)×2R
        //   v > 2t      → t×R + t×2R + (v−2t)×4R
        // 内置 504 条全部 ≤ t ⇒ 内置耗分一分不变（integral.tsv 逐字节不变）。
        // 隔在触发折扣 / 触发几率 / scope 之前只做一次（那三项是整体乘区，不参与分段）。
        // ============================================================================================

        /// <summary>第 2 段单价倍数（t &lt; v ≤ 2t 的超出部分）：2R。</summary>
        public const float ProgressiveTier2Multiplier = 2f;
        /// <summary>第 3 段单价倍数（v &gt; 2t 的部分）：4R。</summary>
        public const float ProgressiveTier3Multiplier = 4f;

        /// <summary>
        /// 三段累进计费（不含触发折扣/几率/scope）：入参 <paramref name="billable"/> = 已经过
        /// <see cref="BillableValue"/> 符号语义的计费值（收益方向 ≥ 0），<paramref name="builtinMax"/> = 该槽内置最大值 t
        /// （<see cref="PassiveEffectRate.DoseMaxBuiltin"/>），<paramref name="rate"/> = 生效单价 R（含 cfg 覆盖×α）。
        /// <para>边界连续：v = t → tR；v = 2t → 3tR；v &gt; 2t → 3tR + (v−2t)×4R。
        /// t ≤ 0 / 非有限（防御，费率表每行恒 &gt; 0）⇒ 退线性 v×R，绝不抛。</para>
        /// </summary>
        public static float ProgressiveCost(float billable, float builtinMax, float rate)
        {
            if (!float.IsFinite(billable) || billable <= 0f) return 0f;
            if (!float.IsFinite(rate) || rate <= 0f) return 0f;
            if (!float.IsFinite(builtinMax) || builtinMax <= 0f) return billable * rate;
            if (billable <= builtinMax) return billable * rate;
            float cost = builtinMax * rate;
            float twoT = builtinMax * ProgressiveTier2Multiplier;
            if (billable <= twoT) return cost + (billable - builtinMax) * rate * ProgressiveTier2Multiplier;
            cost += builtinMax * rate * ProgressiveTier2Multiplier;
            return cost + (billable - twoT) * rate * ProgressiveTier3Multiplier;
        }

        /// <summary>
        /// **被动计耗分**（PassiveCost）：`Σ 累进分数 × 触发折扣 × 触发几率 × 作用域折扣`。
        /// <para>**累进** = <see cref="ProgressiveCost"/>：阈值 = 该槽内置最大值（费率行 `DoseMaxBuiltin` 单源），
        /// ≤t 原价 R / t&lt;v≤2t 超部 2R / &gt;2t 超部 4R。内置 504 条全 ≤ t ⇒ 内置耗分不变。</para>
        /// <para>**触发折扣** = <see cref="ModeWeight(PassiveMode, PassiveTrigger, IReadOnlyDictionary{string, string})"/>（含 hp_pct / include_self 细化）；
        /// **触发几率** = <see cref="ChanceWeight"/>（只有事件型 5 个 + 背刺乘；其余条件路径恒 1）。</para>
        /// <para>**不乘**真身 ×2 / 年份 ×1.6（运行期乘区，与主动同侧）；**不乘**键数系数 f(n)
        /// （f(n) 是写侧值域帽，不是费率；行数越多帽越紧，已由解析层承担）。</para>
        /// <para>解析不了的行（非数字/无槽键）**跳过**：那些行本来就过不了 lint，计价层不重复报错
        /// （禁静默的是「丢弃可用行」，不是「跳过非法行」）。</para>
        /// </summary>
        public static float Cost(SkillDefV3 def)
        {
            if (def == null || def.PassiveEffects == null || def.PassiveEffects.Count == 0) return 0f;

            float weight = ModeWeight(def.PassiveMode, def.PassiveTrigger, def.PassiveCondition)
                           * ChanceWeight(def.PassiveMode, def.PassiveTrigger, def.PassiveChance);
            bool scoped = !string.IsNullOrEmpty(PassiveScopeTags.Normalize(def.ScopeTag));
            float total = 0f;
            foreach (KeyValuePair<string, string> kv in def.PassiveEffects)
            {
                PassiveSlot slot;
                if (!PassiveSlotKeys.TryResolve(kv.Key, out slot)) continue;
                PassiveEffectRate row;
                if (!s_bySlot.TryGetValue(slot, out row)) continue;
                float raw;
                if (!SkillParamSyntax.TryParseNumber(kv.Value, out raw)) continue;
                float billable = BillableValue(slot, raw);
                if (billable <= 0f) continue;
                float scope = scoped && PassiveSlotKeys.IsScopeModifierSlot(slot) ? ScopeDiscount : 1f;
                // 三段累进（P2）：阈值 = 该槽内置最大值（费率行 DoseMaxBuiltin 单源）；单价走 Rate(row)（含 cfg 覆盖与 α）
                float unitCost = ProgressiveCost(billable, row.DoseMaxBuiltin, Rate(row));
                total += unitCost * weight * scope;
            }
            return total;
        }
    }
}
