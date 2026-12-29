using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // ForgeStatVocabulary：魂技工坊「重构后五层模型」的**属性总表**（56 条，目标态）
    // 唯一依据 = E:/tools/dd-backlog/skill-rewrite/spec-forge-ui-w2-vocab-2026-12-09.md §2（v1.0 定稿，
    // Q7 尘 2026-12-09 已拍板，分母全定稿）。
    //
    // 真源层级（消第三份手写清单）：
    //   SkillBuffVocabulary(54) / SkillParamRules.EffectKeys(36) = wire 合法性真源（本片不碰一字）；
    //   本表(56) = 注解层唯一真源（中文标签 / 分组 / 暴露范围 / 计价类 / 缺省分母）；
    //   ForgeFieldMetaTable 的 stat 下拉 = **派生**（不许再手写一份）。
    //   测试 V2 锁「56 wire 集 == 两现役词表并集」双向相等。
    //
    // 铁律：
    //   1) 零行为变化：本文件无运行时消费点（面板/积分引擎接入在片 3~5）。
    //   2) 零 catch（Gate b 棘轮：新文件无基线条目，任何空/哑 catch 一条即红）。
    //   3) Wire 只许取现役键（禁造新键）；分母是**缺省值**，cfg 绑定推迟到积分引擎片。
    // ============================================================================================

    /// <summary>属性分组（文档与编辑器分组用；线名与导出 JSON `group` 字段逐字一致）。</summary>
    public enum ForgeStatGroup
    {
        /// <summary>伤害。</summary>
        Damage,

        /// <summary>防御。</summary>
        Defense,

        /// <summary>资源。</summary>
        Resource,

        /// <summary>移动。</summary>
        Movement,

        /// <summary>战斗机制。</summary>
        Combat
    }

    /// <summary>
    /// 计价类别（积分引擎的取值口径；线名与导出 JSON `pricing` 字段逐字一致）。
    /// Percent = 百分比 / Flat = 固定值 / OneShot = 一次性 / Selector = 选择器（无数值）/ Unpriced = 未计价（显式免费 0，仅弃用键保留）。
    /// </summary>
    public enum ForgeStatPricing
    {
        /// <summary>百分比：value × duration ÷ 分母。</summary>
        Percent,

        /// <summary>固定值：value ÷ 分母。</summary>
        Flat,

        /// <summary>一次性：value × 每次分。</summary>
        OneShot,

        /// <summary>选择器：值域是枚举（如转换元素），不参与数值计价。</summary>
        Selector,

        /// <summary>未计价（显式免费 0）。2026-12-26 起仅弃用键 block_stun 保留此档；新属性一律不许落本档。</summary>
        Unpriced
    }

    /// <summary>属性总表的一项（不可变）。</summary>
    public sealed class ForgeStatEntry
    {
        public ForgeStatEntry(
            string wire,
            string label,
            ForgeStatGroup group,
            bool activeExpose,
            bool passiveExpose,
            ForgeStatPricing pricing,
            float? denominator,
            string notes)
        {
            Wire = wire ?? "";
            Label = label ?? "";
            Group = group;
            ActiveExpose = activeExpose;
            PassiveExpose = passiveExpose;
            Pricing = pricing;
            Denominator = denominator;
            Notes = notes;
        }

        /// <summary>现役键（禁造新键；与两现役词表逐字一致）。</summary>
        public string Wire { get; }

        /// <summary>目标态中文（本表为唯一真源，全表唯一）。</summary>
        public string Label { get; }

        /// <summary>分组。</summary>
        public ForgeStatGroup Group { get; }

        /// <summary>进主动效果块下拉（apply_buff.stat / stat2）。</summary>
        public bool ActiveExpose { get; }

        /// <summary>进被动根层下拉（passive effects.stat）。</summary>
        public bool PassiveExpose { get; }

        /// <summary>计价类。</summary>
        public ForgeStatPricing Pricing { get; }

        /// <summary>分母（Percent/Flat）或每次分（OneShot）；Selector / 弃用 Unpriced = null。</summary>
        public float? Denominator { get; }

        /// <summary>合法不暴露原因 / 迁移标记 / 配对关系。</summary>
        public string Notes { get; }

        /// <summary>分组线名（导出 JSON 用；与枚举名小写逐字一致）。</summary>
        public string GroupWire { get { return ForgeStatVocabulary.GroupWire(Group); } }

        /// <summary>计价线名（导出 JSON 用；与枚举名小写逐字一致）。</summary>
        public string PricingWire { get { return ForgeStatVocabulary.PricingWire(Pricing); } }
    }

    /// <summary>属性总表（56 条，声明序 = 导出序 = 文档序）。</summary>
    public static class ForgeStatVocabulary
    {
        /// <summary>全部属性（56 条，声明序：都可用 21 → 仅主动 14 → 仅被动 14 → 合法不暴露 7）。</summary>
        public static IReadOnlyList<ForgeStatEntry> All { get { return s_all; } }

        /// <summary>主动下拉（ActiveExpose，35 条；声明序 = 都可用 21 + 仅主动 14）。</summary>
        public static IReadOnlyList<ForgeStatEntry> ActiveOptions() { return s_active; }

        /// <summary>被动下拉（PassiveExpose，35 条；声明序 = 都可用 21 + 仅被动 14）。</summary>
        public static IReadOnlyList<ForgeStatEntry> PassiveOptions() { return s_passive; }

        /// <summary>
        /// wire → 中文标签（单源查表；未登记键回落 wire 本身）。
        /// <para>被动平衡批 5：工坊面板/文档/schema 都要给被动费率行配中文，禁调用方各自手写映射
        /// （手写必漏 attack_pct 这类别名）。</para>
        /// </summary>
        public static string LabelOf(string wire)
        {
            if (string.IsNullOrEmpty(wire)) return "";
            for (int i = 0; i < s_all.Length; i++)
            {
                if (string.Equals(s_all[i].Wire, wire, StringComparison.Ordinal)) return s_all[i].Label;
            }
            return wire;
        }

        /// <summary>分组 → 线名（单源；禁在调用方另写小写映射）。</summary>
        public static string GroupWire(ForgeStatGroup group)
        {
            switch (group)
            {
                case ForgeStatGroup.Damage: return "damage";
                case ForgeStatGroup.Defense: return "defense";
                case ForgeStatGroup.Resource: return "resource";
                case ForgeStatGroup.Movement: return "movement";
                case ForgeStatGroup.Combat: return "combat";
                default: throw new ArgumentOutOfRangeException("group");
            }
        }

        /// <summary>
        /// 分组 → 中文名（单源；禁在调用方另写一份中文映射）。
        /// <para>数值配置批 b（spec §19 四）：面板「属性分母」区按分组折叠，折叠标题就取这里——
        /// 与 <see cref="GroupWire"/> 同一枚举、同一处，新增分组只改本函数。</para>
        /// </summary>
        public static string GroupLabel(ForgeStatGroup group)
        {
            switch (group)
            {
                case ForgeStatGroup.Damage: return "伤害";
                case ForgeStatGroup.Defense: return "防御";
                case ForgeStatGroup.Resource: return "资源";
                case ForgeStatGroup.Movement: return "移动";
                case ForgeStatGroup.Combat: return "战斗机制";
                default: throw new ArgumentOutOfRangeException("group");
            }
        }

        /// <summary>计价 → 线名（单源；禁在调用方另写小写映射）。</summary>
        public static string PricingWire(ForgeStatPricing pricing)
        {
            switch (pricing)
            {
                case ForgeStatPricing.Percent: return "percent";
                case ForgeStatPricing.Flat: return "flat";
                case ForgeStatPricing.OneShot: return "oneshot";
                case ForgeStatPricing.Selector: return "selector";
                case ForgeStatPricing.Unpriced: return "unpriced";
                default: throw new ArgumentOutOfRangeException("pricing");
            }
        }

        private static readonly ForgeStatEntry[] s_all = BuildAll();
        private static readonly ForgeStatEntry[] s_active = Filter(true);
        private static readonly ForgeStatEntry[] s_passive = Filter(false);

        private static ForgeStatEntry[] Filter(bool active)
        {
            var list = new List<ForgeStatEntry>(35);
            for (int i = 0; i < s_all.Length; i++)
            {
                if (active ? s_all[i].ActiveExpose : s_all[i].PassiveExpose) list.Add(s_all[i]);
            }
            return list.ToArray();
        }

        // ========================================================================================
        // 声明序：都可用 21 → 仅主动 14 → 仅被动 14 → 合法不暴露 7（规格 §2.2 逐行照抄）
        // ========================================================================================

        private static ForgeStatEntry[] BuildAll()
        {
            var list = new List<ForgeStatEntry>(56);

            // ---- 都可用 21（主动 ✓ 被动 ✓）----
            list.Add(S("damage_pct", "伤害 +%", ForgeStatGroup.Damage, true, true, ForgeStatPricing.Percent, 20f));
            list.Add(S("hp_max_pct", "生命上限 +%", ForgeStatGroup.Resource, true, true, ForgeStatPricing.Percent, 20f,
                "Q7 拍板分母 20（生命类与 hp_max_flat 同名歧义由「+%」/「+」后缀消解）"));
            list.Add(S("hp_max_flat", "生命上限 +", ForgeStatGroup.Resource, true, true, ForgeStatPricing.Flat, 200f));
            list.Add(S("res_all_pct", "全抗 +%", ForgeStatGroup.Defense, true, true, ForgeStatPricing.Percent, 16f,
                "2026-12-22 第 3 批增益归一化：分母 40 → 16（全抗按减伤收益更贵）"));
            list.Add(S("phys_res_pct", "物理抗性 +%", ForgeStatGroup.Defense, true, true, ForgeStatPricing.Percent, 16f,
                "2026-12-22 第 3 批增益归一化：分母 40 → 16"));
            list.Add(S("lifesteal_pct", "吸血 +%", ForgeStatGroup.Resource, true, true, ForgeStatPricing.Percent, 5f));
            list.Add(S("crit_chance_pct", "暴击几率 +%", ForgeStatGroup.Damage, true, true, ForgeStatPricing.Percent, 20f,
                "2026-12-22 第 3 批增益归一化：分母 10 → 20（对齐 damage_pct 锚）"));
            list.Add(S("attack_speed_pct", "攻击速度 +%", ForgeStatGroup.Damage, true, true, ForgeStatPricing.Percent, 20f,
                "2026-12-22 第 3 批增益归一化：分母 40 → 20"));
            list.Add(S("move_speed_pct", "移动速度 +%", ForgeStatGroup.Movement, true, true, ForgeStatPricing.Percent, 80f));
            list.Add(S("next_attack_pct", "下次攻击 +%", ForgeStatGroup.Damage, true, true, ForgeStatPricing.Percent, 20f));
            list.Add(S("shield_hp", "护盾值", ForgeStatGroup.Defense, true, true, ForgeStatPricing.Flat, 25f));
            list.Add(S("stamina_max", "体力上限", ForgeStatGroup.Resource, true, true, ForgeStatPricing.Flat, 200f));
            list.Add(S("stamina_regen", "体力回复", ForgeStatGroup.Resource, true, true, ForgeStatPricing.Percent, 80f,
                "设计 §11.3 的 stamina_regen_pct 行映射至此（乘率通道；禁新增 StaminaRegenPct，StatusLedger:52-58）"));
            list.Add(S("stamina_cost_pct", "体力消耗 %", ForgeStatGroup.Resource, true, true, ForgeStatPricing.Percent, 80f));
            list.Add(S("carry_weight", "负重", ForgeStatGroup.Resource, true, true, ForgeStatPricing.Flat, 400f));
            list.Add(S("stagger_pct", "削韧 +%", ForgeStatGroup.Damage, true, true, ForgeStatPricing.Percent, 40f));
            list.Add(S("knockback_pct", "击退 +%", ForgeStatGroup.Damage, true, true, ForgeStatPricing.Percent, 40f,
                "Q7 拍板分母 40"));
            list.Add(S("hp_regen", "生命回复（每秒定值）", ForgeStatGroup.Resource, true, true, ForgeStatPricing.Flat, 200f,
                "Q7 拍板分母 200；每秒定值加法项（DouluoDalu.cs:2478 / DdBuffs.cs:333 单位「/s」），乘率通道是 hp_regen_pct"));
            list.Add(S("armor_flat", "护甲 +", ForgeStatGroup.Defense, true, true, ForgeStatPricing.Flat, 200f));
            list.Add(S("block_value", "格挡值", ForgeStatGroup.Defense, true, true, ForgeStatPricing.Flat, 200f));
            list.Add(S("swim_speed_pct", "游泳速度 +%", ForgeStatGroup.Movement, true, true, ForgeStatPricing.Percent, 80f));

            // ---- 仅主动 14（被动 ✗）----
            list.Add(S("death_ward", "防死", ForgeStatGroup.Combat, true, false, ForgeStatPricing.OneShot, 3f));
            list.Add(S(BlinkOnHitRules.HitImmuneWireName, "闪避", ForgeStatGroup.Combat, true, false, ForgeStatPricing.OneShot, 3f));
            list.Add(S("counter_attack", "反击伤害", ForgeStatGroup.Combat, true, false, ForgeStatPricing.Flat, 100f));
            list.Add(S("parry", "格挡弹反", ForgeStatGroup.Combat, true, false, ForgeStatPricing.OneShot, 1.5f));
            list.Add(S("damage_convert_pct", "元素转换 %", ForgeStatGroup.Damage, true, false, ForgeStatPricing.Percent, 40f,
                "与 damage_convert_type 成对写（净增 0；禁复用 damage_pct）；库内现役 pct 保持 35"));
            list.Add(S("damage_convert_type", "转换元素", ForgeStatGroup.Damage, true, false, ForgeStatPricing.Selector, null,
                "与 damage_convert_pct 成对；值域 0 不转/1 火/2 冰/3 雷/4 毒，单源 ElementConvertRules"));
            list.Add(S("attack_interval_pct", "弩射击间隔 %", ForgeStatGroup.Damage, true, false, ForgeStatPricing.Percent, 80f,
                "仅作用于弩射击间隔（CombatPipeline.ComputeAttackInterval；StatusLedger 词表注「弩射击间隔豁免」）；设计「攻击间隔%」措辞偏宽，取诚实口径"));
            // B24（2026-12-26 尘拍板）：旧标签「受到伤害 +%」把语义说反了——运行期该值是**减伤**
            // （CombatPipeline 乘 `1 − min(pct,cap)/100`；StatusGridFormatter/IconRegistry 叫「减伤」，
            // 与同表「格挡减伤」「反伤 +%」同一读法：正数 = 收益）。只改文案，不改运行期数值逻辑。
            list.Add(S("damage_taken_pct", "减伤 +%", ForgeStatGroup.Defense, true, false, ForgeStatPricing.Percent, 20f));
            list.Add(S("ore_weight_pct", "矿石重量 %", ForgeStatGroup.Resource, true, false, ForgeStatPricing.Percent, 80f));
            list.Add(S("spirit_cost_pct", "魂力消耗 %", ForgeStatGroup.Resource, true, false, ForgeStatPricing.Percent, 80f));
            list.Add(S("life_shield_pct", "生命护盾 %", ForgeStatGroup.Defense, true, false, ForgeStatPricing.Percent, 5f));
            list.Add(S("reflect_pct", "反伤 +%", ForgeStatGroup.Combat, true, false, ForgeStatPricing.Percent, 5f));
            list.Add(S("stamina_regen_flat", "体力直补/秒", ForgeStatGroup.Resource, true, false, ForgeStatPricing.Flat, 400f));
            list.Add(S("attack_stamina_cost_pct", "攻击体力消耗 %", ForgeStatGroup.Resource, true, false, ForgeStatPricing.Percent, 80f));

            // ---- 仅被动 14（主动 ✗；被动自批 3b 起按 PassiveEffectRates 费率计耗分，Q5「免费」已退役；分母列仅登记）----
            list.Add(S("affinity", "契合度获取", ForgeStatGroup.Resource, false, true, ForgeStatPricing.Percent, 80f,
                "设计 §11.3 的 affinity_gain_pct 行映射至此"));
            list.Add(S("cooldown_pct", "冷却缩减", ForgeStatGroup.Resource, false, true, ForgeStatPricing.Percent, 80f,
                "已启用被动专用费率（PassiveEffectRates.Rate，批 3b）；本行分母列仅供登记，被动计价不走分母"));
            list.Add(S("crit_damage_pct", "暴击伤害 +%", ForgeStatGroup.Damage, false, true, ForgeStatPricing.Percent, 20f,
                "已启用被动专用费率（PassiveEffectRates.Rate，批 3b）；本行分母列仅供登记，被动计价不走分母"));
            list.Add(S("elem_res_pct", "元素抗性 +%", ForgeStatGroup.Defense, false, true, ForgeStatPricing.Percent, 40f,
                "已启用被动专用费率（PassiveEffectRates.Rate，批 3b）；本行分母列仅供登记，被动计价不走分母"));
            list.Add(S("fire_res_pct", "火焰抗性 +%", ForgeStatGroup.Defense, false, true, ForgeStatPricing.Percent, 40f,
                "已启用被动专用费率（PassiveEffectRates.Rate，批 3b）；本行分母列仅供登记，被动计价不走分母"));
            list.Add(S("frost_res_pct", "冰霜抗性 +%", ForgeStatGroup.Defense, false, true, ForgeStatPricing.Percent, 40f,
                "已启用被动专用费率（PassiveEffectRates.Rate，批 3b）；本行分母列仅供登记，被动计价不走分母"));
            list.Add(S("lightning_res_pct", "闪电抗性 +%", ForgeStatGroup.Defense, false, true, ForgeStatPricing.Percent, 40f,
                "已启用被动专用费率（PassiveEffectRates.Rate，批 3b）；本行分母列仅供登记，被动计价不走分母"));
            list.Add(S("poison_res_pct", "毒素抗性 +%", ForgeStatGroup.Defense, false, true, ForgeStatPricing.Percent, 40f,
                "已启用被动专用费率（PassiveEffectRates.Rate，批 3b）；本行分母列仅供登记，被动计价不走分母"));
            list.Add(S("spirit_max", "魂力上限", ForgeStatGroup.Resource, false, true, ForgeStatPricing.Flat, 200f,
                "设计 §11.3 的 spirit_max_flat 行映射至此"));
            list.Add(S("spirit_regen", "魂力回复（每秒定值）", ForgeStatGroup.Resource, false, true, ForgeStatPricing.Flat, 200f,
                "Q7 拍板分母 200（与 hp_regen 对称）；每秒定值加法项（DdBuffs.cs:333 单位「/s」），乘率通道是 spirit_regen_pct"));
            list.Add(S("fall_dmg_reduce_pct", "坠落减伤 +%", ForgeStatGroup.Movement, false, true, ForgeStatPricing.Percent, 80f));
            list.Add(S("hit_slow_pct", "命中减速（对敌槽）", ForgeStatGroup.Combat, false, true, ForgeStatPricing.Percent, 40f,
                "被动专用（不在 buff 词表），对敌控制类；已转正正式费率：分母 40（对齐 SkillIntegralRates.DebuffSlowDenominator，同类减速）；被动计价已按 PassiveEffectRates 0.35/单位计费（正=减速敌人才收费），事件触发按模式权重 0.5——本行分母列仅供登记，被动计价不走分母"));
            list.Add(S("armor_pct", "护甲 +%", ForgeStatGroup.Defense, false, true, ForgeStatPricing.Percent, 40f,
                "已启用被动专用费率（PassiveEffectRates.Rate，批 3b）；本行分母列仅供登记，被动计价不走分母"));
            list.Add(S("block_reduce_pct", "格挡减伤 %", ForgeStatGroup.Defense, false, true, ForgeStatPricing.Percent, 40f,
                "设计 §11.3 有值"));

            // ---- 合法不暴露 7（两下拉均 ✗；wire 仍合法，Notes 登记原因）----
            list.Add(S("attack_pct", "攻击加成（伤害同义）", ForgeStatGroup.Damage, false, false, ForgeStatPricing.Percent, 20f,
                "被动合法；与 damage_pct 同槽累加且第二项吃递减（PassiveEngine:125/1216）；已转正正式费率：分母 20（对齐 damage_pct 锚）；库内 0 使用；警告文案现役已有"));
            list.Add(S("hp_regen_pct", "生命回复（比例）", ForgeStatGroup.Resource, false, false, ForgeStatPricing.Percent, 80f,
                "buff 合法；库内 0 使用；设计 §11.3 有分母"));
            list.Add(S("spirit_regen_pct", "魂力回复（比例）", ForgeStatGroup.Resource, false, false, ForgeStatPricing.Percent, 80f,
                "buff 合法；库内 0 使用；设计 §11.3 有分母"));
            list.Add(S("build_cost_scale_pct", "建造消耗 %", ForgeStatGroup.Resource, false, false, ForgeStatPricing.Percent, 80f,
                "buff 合法；生活技能属性（CSV 3 使用 / 库内 0）；工坊战斗定位不暴露"));
            list.Add(S("knockback_immune", "击退免疫", ForgeStatGroup.Combat, false, false, ForgeStatPricing.OneShot, 3f,
                "buff 合法；库内 0 使用；已转正正式费率：一次性 3 分/次（对齐 SkillIntegralRates.OneShotDefenseCostPerUse，与 death_ward / hit_immune 同类）"));
            list.Add(S("damage_taken_flat", "固定减伤", ForgeStatGroup.Defense, false, false, ForgeStatPricing.Flat, 200f,
                "buff 合法；库内 0 使用；已转正正式费率：分母 200（对齐 armor_flat / block_value / hp_max_flat / hp_regen 同类固定值）"));
            list.Add(S(SkillReactiveRules.BlockStunKey, "盾反眩晕（旧）", ForgeStatGroup.Combat, false, false, ForgeStatPricing.Unpriced, null,
                "弃用标记：设计 §24.4 迁 apply_debuff stat=stun（片 3/4）；wire 保留合法（StatusStat 枚举计数锁）；词表现存唯一 Unpriced（显式免费 0）"));

            return list.ToArray();
        }

        private static ForgeStatEntry S(
            string wire,
            string label,
            ForgeStatGroup group,
            bool activeExpose,
            bool passiveExpose,
            ForgeStatPricing pricing,
            float? denominator,
            string notes = null)
        {
            return new ForgeStatEntry(wire, label, group, activeExpose, passiveExpose, pricing, denominator, notes);
        }
    }
}
