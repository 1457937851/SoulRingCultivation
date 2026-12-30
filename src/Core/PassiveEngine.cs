using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // 工单 07：结构化被动引擎（纯核心层，零 Unity / BepInEx / Harmony / Jotunn 引用）
    //
    // 权威公式（唯一出处，宿主层与面板预览都只能调用这里）：
    //     最终值 = Base × ArchetypeRules.RingYearMultiplier(RingYear)
    //                    × 多属性类型衰减(typeDiminish^rank)
    //                    × 多词缀衰减(affixDiminish^(AffixCount-1))
    //                    × valueScale
    // 本公式里 **没有任何人物等级项**：被动绝不随人物等级再生长（
    // <see cref="PassiveContext.PlayerLevel"/> 只做回归护栏，不参与任何计算）。
    //
    // 术语口径见 GLOSSARY.md 与 docs/adr/0007。
    // ============================================================================================

    /// <summary>
    /// 被动 `effects` 的真实生效槽位：引擎内部唯一索引。
    /// 与 <see cref="SkillParamRules.EffectKeys"/> 的 wire 键通过 <see cref="PassiveSlotKeys"/> 映射，
    /// 35 个槽位对 37 个 wire 键（`attack_pct` 与 `damage_pct` 同属 <see cref="DamagePct"/>）。
    ///
    /// **作用面铁律**：除末尾的 <see cref="HitSlowPct"/> 外，全部 34 个槽位都是**玩家自身**属性；
    /// 对敌效果只许走 <see cref="HitSlowPct"/>（命中减速），它没有对应的 <see cref="StatusStat"/>，
    /// 因此结构上进不了玩家账本（<see cref="PassiveSlotLedgerMap.TryToStatusStat"/> 恒 false）。
    /// 判据唯一出处 = <see cref="PassiveSlotKeys.IsTargetSide"/>。
    /// </summary>
    public enum PassiveSlot
    {
        /// <summary>最大生命百分比（`hp_max_pct`）。</summary>
        HpMaxPct = 0,
        /// <summary>最大生命固定值（`hp_max_flat`）。</summary>
        HpMaxFlat,
        /// <summary>攻击伤害百分比（`damage_pct` + `attack_pct`）。</summary>
        DamagePct,
        /// <summary>魂力上限（`spirit_max`）。</summary>
        SpiritMax,
        /// <summary>魂力回复速度（`spirit_regen`，独立输出，绝不并入上限）。</summary>
        SpiritRegen,
        /// <summary>生命回复速度（`hp_regen`，每秒）。</summary>
        HpRegen,
        /// <summary>全抗（`res_all_pct`）。</summary>
        ResAllPct,
        /// <summary>物理抗性（`phys_res_pct`）。</summary>
        PhysResPct,
        /// <summary>元素综合抗性（`elem_res_pct`）。</summary>
        ElemResPct,
        /// <summary>火焰抗性（`fire_res_pct`）。</summary>
        FireResPct,
        /// <summary>冰霜抗性（`frost_res_pct`）。</summary>
        FrostResPct,
        /// <summary>闪电抗性（`lightning_res_pct`）。</summary>
        LightningResPct,
        /// <summary>毒素抗性（`poison_res_pct`）。</summary>
        PoisonResPct,
        /// <summary>吸血（`lifesteal_pct`）。</summary>
        LifestealPct,
        /// <summary>暴击率（`crit_chance_pct`）。</summary>
        CritChancePct,
        /// <summary>暴击伤害（`crit_damage_pct`）。</summary>
        CritDamagePct,
        /// <summary>攻击速度（`attack_speed_pct`）。</summary>
        AttackSpeedPct,
        /// <summary>移动速度（`move_speed_pct`）。</summary>
        MoveSpeedPct,
        /// <summary>冷却缩减（`cooldown_pct`，硬封顶 50%）。</summary>
        CooldownPct,
        /// <summary>下一次攻击加成（`next_attack_pct`）。</summary>
        NextAttackPct,
        /// <summary>护盾值（`shield_hp`）。</summary>
        ShieldHp,
        /// <summary>耐力上限（`stamina_max`）。</summary>
        StaminaMax,
        /// <summary>耐力回复（`stamina_regen`）。</summary>
        StaminaRegen,
        /// <summary>耐力消耗百分比（`stamina_cost_pct`，负值 = 省耐）。</summary>
        StaminaCostPct,
        /// <summary>负重（`carry_weight`）。</summary>
        CarryWeight,
        /// <summary>游泳速度（`swim_speed_pct`）。</summary>
        SwimSpeedPct,
        /// <summary>削韧（`stagger_pct`）。</summary>
        StaggerPct,
        /// <summary>击退（`knockback_pct`）。</summary>
        KnockbackPct,
        /// <summary>契合度获取加成（`affinity`）。</summary>
        Affinity,
        /// <summary>固定护甲（`armor_flat`）。</summary>
        ArmorFlat,
        /// <summary>百分比护甲（`armor_pct`）。</summary>
        ArmorPct,
        /// <summary>格挡值（`block_value`）。</summary>
        BlockValue,
        /// <summary>格挡减伤百分比（`block_reduce_pct`）。</summary>
        BlockReducePct,
        /// <summary>坠落减伤百分比（`fall_dmg_reduce_pct`）。</summary>
        FallDmgReducePct,
        /// <summary>
        /// 命中减速（`hit_slow_pct`）：**唯一「作用于命中目标」的槽位**，值 = 给目标挂的移速降低百分点。
        /// 消费面只有一处 —— 宿主 `on_hit` 钩子把它交给既有敌人减益通道（`DdEnemyDebuffs.ApplySlow`，
        /// 时长取该行 `condition.duration`，缺省由宿主回落 4 秒；DR/免疫窗口沿用该通道既有口径）。
        /// 护栏：本槽位**没有** <see cref="StatusStat"/> 映射 ⇒ 常驻汇总、时效增益包、真身光环、
        /// `dd_stats` 读数都不会把它算到玩家身上（历史上 `move_speed_pct` 负值曾被借用作对敌减速，
        /// 两义并存会静默把玩家自己拖慢，本槽位就是那条歧义的唯一去处）。
        /// </summary>
        HitSlowPct
    }

    /// <summary>
    /// `effects` wire 键 ↔ <see cref="PassiveSlot"/> 的唯一映射表（消除第二套口径）。
    /// 白名单本身在 <see cref="SkillParamRules.EffectKeys"/>，这里只做「键 → 槽位」的落地解释。
    /// </summary>
    public static class PassiveSlotKeys
    {
        /// <summary>槽位总数（35，含末尾的对敌槽 <see cref="PassiveSlot.HitSlowPct"/>）。</summary>
        public const int SlotCount = (int)PassiveSlot.HitSlowPct + 1;

        /// <summary>
        /// `attack_pct` 的 wire 名（D-39）：与 `damage_pct` **同槽** <see cref="PassiveSlot.DamagePct"/>，
        /// 两条都写会叠加、后计入者按类型衰减（缺省 0.7）。单源常量=面板条件渲染判据（禁在面板再写魔串）。
        /// </summary>
        public const string AttackPctWire = "attack_pct";

        private static readonly KeyValuePair<string, PassiveSlot>[] s_pairs =
        {
            new KeyValuePair<string, PassiveSlot>("hp_max_pct", PassiveSlot.HpMaxPct),
            new KeyValuePair<string, PassiveSlot>("hp_max_flat", PassiveSlot.HpMaxFlat),
            new KeyValuePair<string, PassiveSlot>("damage_pct", PassiveSlot.DamagePct),
            new KeyValuePair<string, PassiveSlot>("attack_pct", PassiveSlot.DamagePct),
            new KeyValuePair<string, PassiveSlot>("spirit_max", PassiveSlot.SpiritMax),
            new KeyValuePair<string, PassiveSlot>("spirit_regen", PassiveSlot.SpiritRegen),
            new KeyValuePair<string, PassiveSlot>("hp_regen", PassiveSlot.HpRegen),
            new KeyValuePair<string, PassiveSlot>("res_all_pct", PassiveSlot.ResAllPct),
            new KeyValuePair<string, PassiveSlot>("phys_res_pct", PassiveSlot.PhysResPct),
            new KeyValuePair<string, PassiveSlot>("elem_res_pct", PassiveSlot.ElemResPct),
            new KeyValuePair<string, PassiveSlot>("fire_res_pct", PassiveSlot.FireResPct),
            new KeyValuePair<string, PassiveSlot>("frost_res_pct", PassiveSlot.FrostResPct),
            new KeyValuePair<string, PassiveSlot>("lightning_res_pct", PassiveSlot.LightningResPct),
            new KeyValuePair<string, PassiveSlot>("poison_res_pct", PassiveSlot.PoisonResPct),
            new KeyValuePair<string, PassiveSlot>("lifesteal_pct", PassiveSlot.LifestealPct),
            new KeyValuePair<string, PassiveSlot>("crit_chance_pct", PassiveSlot.CritChancePct),
            new KeyValuePair<string, PassiveSlot>("crit_damage_pct", PassiveSlot.CritDamagePct),
            new KeyValuePair<string, PassiveSlot>("attack_speed_pct", PassiveSlot.AttackSpeedPct),
            new KeyValuePair<string, PassiveSlot>("move_speed_pct", PassiveSlot.MoveSpeedPct),
            new KeyValuePair<string, PassiveSlot>("cooldown_pct", PassiveSlot.CooldownPct),
            new KeyValuePair<string, PassiveSlot>("next_attack_pct", PassiveSlot.NextAttackPct),
            new KeyValuePair<string, PassiveSlot>("shield_hp", PassiveSlot.ShieldHp),
            new KeyValuePair<string, PassiveSlot>("stamina_max", PassiveSlot.StaminaMax),
            new KeyValuePair<string, PassiveSlot>("stamina_regen", PassiveSlot.StaminaRegen),
            new KeyValuePair<string, PassiveSlot>("stamina_cost_pct", PassiveSlot.StaminaCostPct),
            new KeyValuePair<string, PassiveSlot>("carry_weight", PassiveSlot.CarryWeight),
            new KeyValuePair<string, PassiveSlot>("swim_speed_pct", PassiveSlot.SwimSpeedPct),
            new KeyValuePair<string, PassiveSlot>("stagger_pct", PassiveSlot.StaggerPct),
            new KeyValuePair<string, PassiveSlot>("knockback_pct", PassiveSlot.KnockbackPct),
            new KeyValuePair<string, PassiveSlot>("affinity", PassiveSlot.Affinity),
            new KeyValuePair<string, PassiveSlot>("armor_flat", PassiveSlot.ArmorFlat),
            new KeyValuePair<string, PassiveSlot>("armor_pct", PassiveSlot.ArmorPct),
            new KeyValuePair<string, PassiveSlot>("block_value", PassiveSlot.BlockValue),
            new KeyValuePair<string, PassiveSlot>("block_reduce_pct", PassiveSlot.BlockReducePct),
            new KeyValuePair<string, PassiveSlot>("fall_dmg_reduce_pct", PassiveSlot.FallDmgReducePct),
            new KeyValuePair<string, PassiveSlot>("hit_slow_pct", PassiveSlot.HitSlowPct)
        };

        private static readonly Dictionary<string, PassiveSlot> s_byWire = BuildByWire();
        private static readonly Dictionary<PassiveSlot, string> s_bySlot = BuildBySlot();

        private static readonly PassiveSlot[] s_resistSlots =
        {
            PassiveSlot.ResAllPct, PassiveSlot.PhysResPct, PassiveSlot.ElemResPct,
            PassiveSlot.FireResPct, PassiveSlot.FrostResPct, PassiveSlot.LightningResPct, PassiveSlot.PoisonResPct
        };

        /// <summary>
        /// 作用于「命中目标」而非玩家自身的槽位集（当前只有 <see cref="PassiveSlot.HitSlowPct"/>）。
        /// 单一真源：宿主事件包遍历、账本桥接与测试都只读这里，禁手写 `slot == HitSlowPct` 第二份判据。
        /// </summary>
        private static readonly PassiveSlot[] s_targetSideSlots = { PassiveSlot.HitSlowPct };

        /// <summary>该槽位的效果落在敌人身上（玩家自身账本不得收取）。</summary>
        public static bool IsTargetSide(PassiveSlot slot)
        {
            for (int i = 0; i < s_targetSideSlots.Length; i++)
            {
                if (s_targetSideSlots[i] == slot) return true;
            }
            return false;
        }

        /// <summary>7 个受抗性上限（60% / 70%）约束的槽位。</summary>
        public static IReadOnlyList<PassiveSlot> ResistSlots { get { return s_resistSlots; } }

        /// <summary>3 个「流派修饰」槽位：非空 `scope_tag` 的条目不会把它们计入常驻汇总，只经 scope 修饰器生效。</summary>
        public static bool IsScopeModifierSlot(PassiveSlot slot)
        {
            return slot == PassiveSlot.DamagePct || slot == PassiveSlot.StaggerPct || slot == PassiveSlot.KnockbackPct;
        }

        /// <summary>
        /// wire 键是否落在三个「流派修饰」槽位（`damage_pct`/`attack_pct` → DamagePct、`stagger_pct`、`knockback_pct`）。
        /// lint 黄 <c>scope_tag_without_modifier_slot</c> 的单源（经 <see cref="TryResolve"/> 同一张键→槽表，禁手写键名第二份）。
        /// </summary>
        public static bool IsScopeModifierWireKey(string wireKey)
        {
            PassiveSlot slot;
            return TryResolve(wireKey, out slot) && IsScopeModifierSlot(slot);
        }

        public static bool IsResistSlot(PassiveSlot slot)
        {
            for (int i = 0; i < s_resistSlots.Length; i++)
            {
                if (s_resistSlots[i] == slot) return true;
            }
            return false;
        }

        /// <summary>
        /// 百分比类槽的写侧基础帽（**单源**；2026-12-25 尘拍板 F2：百分比类一律放开到 100%）。
        /// 实际帽 = 本值 × 键数系数 f(n)（1 键 100 / 2 键 60 / 3 键 50）。
        /// <para>「百分比类」= <see cref="IsPercentPricingSlot"/> 为真的 26 槽（= 单位后缀 `%`，与
        /// <see cref="PassiveEffectRates"/> 费率表的 `PassivePricingKind.Percent` 逐槽等价，由测试锁住）。</para>
        /// </summary>
        public const float PercentDeclaredCapBase = 100f;

        /// <summary>
        /// 定值类槽的写侧基础帽倍率（**单源**；2026-12-25 尘拍板 F2）：定值类基础帽 = 内置最大值 × 本倍数（10）。
        /// 实际帽 = 基础帽 × 键数系数 f(n)（如 carry_weight 30×10=300 ⇒ 2 键 180 / 3 键 150）。
        /// </summary>
        public const float FlatDeclaredCapMultiplier = 10f;

        /// <summary>
        /// 该槽是否「百分比类」计价槽（26 槽）：按单位后缀 `%` 判（单源 = <see cref="UnitSuffixWire"/>；
        /// 与费率表 <see cref="PassivePricingKind.Percent"/> 逐槽等价——由 `PassiveCapDataLocksTests` 锁住）。
        /// 非法枚举值（(PassiveSlot)99）返回 false（交给 DeclaredCapBase 的 default 分支抛）。
        /// </summary>
        public static bool IsPercentPricingSlot(PassiveSlot slot)
        {
            int raw = (int)slot;
            if (raw < 0 || raw >= SlotCount) return false;
            return string.Equals(UnitSuffixWire(slot), "%", StringComparison.Ordinal);
        }

        /// <summary>
        /// 写侧「单键声明值帽」**基础表**（35 槽各一份；唯一出处 —— 禁在别处手写第二份 wire→帽 映射）。
        /// <para>2026-12-25 尘拍板 F2（随 P2 三段累进同批）：不再按「内置最大值 × 统一倍率」逐槽列表，改**两类单源**：</para>
        /// <list type="bullet">
        /// <item>**百分比类 26 槽** → 基础帽恒 <see cref="PercentDeclaredCapBase"/>（100）：放到 100% 上限，
        /// 超额靠累进计价（<see cref="PassiveEffectRates.ProgressiveCost"/>）而非帽拦；</item>
        /// <item>**定值类 9 槽** → 基础帽 = 内置最大值 × <see cref="FlatDeclaredCapMultiplier"/>（10）：
        /// hp_max_flat 150 / spirit_max 150 / spirit_regen 20 / hp_regen 30 / shield_hp 200 / stamina_max 200 /
        /// carry_weight 300 / armor_flat 30 / block_value 200。</item>
        /// </list>
        /// <para>本表按**槽**登记，wire 别名经 <see cref="TryResolve"/> 自动继承：`attack_pct` 与 `damage_pct`
        /// 同属 <see cref="PassiveSlot.DamagePct"/> ⇒ 同一顶帽（100）。键数递减 f(n)（1 / 0.6 / 0.5）乘在基础帽上
        /// （1 键百分比 100 / 2 键 60 / 3 键 50）。</para>
        /// <para>为什么帽不削内置：内置 504 条全 ≤ 内置最大值 ⇒ 百分比类 ≤ 15 ≪ 100；定值类 ≤ 内置最大 ≪ ×10×f(n)
        /// （2 键 6×、3 键 5×）⇒ 数据面零违例（<c>PassiveCapDataLocksTests</c> 逐行锁）。</para>
        /// <para>负值口径：帽**对称**（<c>|value| ≤ 帽</c>）—— `stamina_cost_pct` 这类「负值 = 收益」的键因此自动是
        /// 「向下限 −帽」（百分比类 −100）；减益设计（自减伤害等）同样落在 ±帽 内，不另开第二套值域。</para>
        /// <para>default 分支刻意抛异常而非回落 0：新增槽位忘了登记（既非百分比类也不在定值表）时，任何一次解析都会当场炸在测试里。</para>
        /// </summary>
        public static float DeclaredCapBase(PassiveSlot slot)
        {
            switch (slot)
            {
                // ---- 定值类（9 槽）：内置最大值 × FlatDeclaredCapMultiplier（10）----
                case PassiveSlot.HpMaxFlat: return 15f * FlatDeclaredCapMultiplier;
                case PassiveSlot.SpiritMax: return 15f * FlatDeclaredCapMultiplier;
                case PassiveSlot.SpiritRegen: return 2f * FlatDeclaredCapMultiplier;
                case PassiveSlot.HpRegen: return 3f * FlatDeclaredCapMultiplier;
                case PassiveSlot.ShieldHp: return 20f * FlatDeclaredCapMultiplier;
                case PassiveSlot.StaminaMax: return 20f * FlatDeclaredCapMultiplier;
                case PassiveSlot.CarryWeight: return 30f * FlatDeclaredCapMultiplier;
                case PassiveSlot.ArmorFlat: return 3f * FlatDeclaredCapMultiplier;
                case PassiveSlot.BlockValue: return 20f * FlatDeclaredCapMultiplier;
            }
            // ---- 百分比类（26 槽）：一律 PercentDeclaredCapBase（100）----
            if (IsPercentPricingSlot(slot)) return PercentDeclaredCapBase;
            throw new ArgumentOutOfRangeException("slot", slot, "未登记的被动槽位：写侧帽表必须每槽一份");
        }

        /// <summary>
        /// 写侧帽规则文案（百分比类 / 定值类两族单源）：`PassiveWriteCapRules.CapHint` 与
        /// `SkillV2Enums` 越帽错误串共用，数字现取常量。例：
        /// 「百分比类上限 100 × 键数系数」/「定值类上限 = 内置最大值 × 10 × 键数系数」。
        /// </summary>
        public static string DeclaredCapRuleText(string wireKey)
        {
            PassiveSlot slot;
            if (!TryResolve(wireKey, out slot)) return "写侧上限";
            if (IsPercentPricingSlot(slot))
            {
                return "百分比类上限 " + PercentDeclaredCapBase.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)
                       + " × 键数系数";
            }
            return "定值类上限 = 内置最大值 × " + FlatDeclaredCapMultiplier.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)
                   + " × 键数系数";
        }

        /// <summary>
        /// wire 键 → 写侧基础帽（经 <see cref="TryResolve"/> 同一张键→槽表；`attack_pct` 自动继承 `damage_pct` 的顶帽，
        /// 禁在别处手写第二份别名表）。白名单外的键返回 false（解析层先拦白名单，这里只做防御）。
        /// </summary>
        public static bool TryGetDeclaredCapBase(string wireKey, out float cap)
        {
            cap = 0f;
            PassiveSlot slot;
            if (!TryResolve(wireKey, out slot)) return false;
            cap = DeclaredCapBase(slot);
            return true;
        }

        /// <summary>
        /// **键数系数 f(n)（唯一出处）**：被动属性行越多，每个属性能声明的值越低
        /// —— 1 键 1.0 / 2 键 0.6 / 3 键 0.5（「属性越多帽越低」的落点）。
        /// <para>为什么在**写侧**而不是运行期：运行期 <see cref="PassiveSkillEntry.AffixCount"/> 是
        /// **授予那枚魂环的词缀条数**（<c>Affix.FromCsv</c> 计数，1..7），与 <c>passive_effects</c> 键数无关。
        /// 把 AffixCount 改成键数会让内置 2 键行（今天挂 1 词缀环 ⇒ 词缀系数 1.0）凭空吃 0.7 ⇒ **削内置**（灾难级）。
        /// 帽只是「写侧 raw 声明值」的天花板；运行期 year / type / affix / 真身乘区一个字节不动
        /// （键数维与环词缀维是不同维，不构成同维双罚）。</para>
        /// <para>不削内置的算术（F2 两类帽）：百分比类帽 100 × f(n)（≥ 6.6 × 最大内置 max 15）；定值类帽 = 内置 max × 10 × f(n)
        ///（2 键 6×、3 键 5× 内置 max）。唯一 3 键行 W15_P01a 的 stagger 6 ≤ 100×0.5 = 50。</para>
        /// <para>default 抛异常而非回落：n&lt;1 或 n&gt;<see cref="SkillParamRules.MaxPassiveEffects"/> 说明调用方
        /// 绕过了键数门（解析层已先拒），静默回落会让「4 行也能算」的洞无声存在。</para>
        /// </summary>
        public static float CountFactor(int effectCount)
        {
            switch (effectCount)
            {
                case 1: return 1f;
                case 2: return 0.6f;
                case 3: return 0.5f;
                default:
                    throw new ArgumentOutOfRangeException("effectCount", effectCount,
                        "键数系数只定义 1.." + SkillParamRules.MaxPassiveEffects.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "（超出行数上限的被动在解析层已被拒收，走到这里说明绕过了门）");
            }
        }

        /// <summary>
        /// 键数递减的**玩家可读文案（单源）**：工坊被动层提示行 + 工坊参数表 notes 共用一处。
        /// <para>**不进自动描述**：<c>SkillForgeDescription.GeneratePassive</c> 有 103 处精确串锁，且描述讲的是
        /// 「这条被动效果是什么」，账单/上限口径属编辑期提示 ⇒ 一律落面板（与「耗分提示」同一落点政策）。</para>
        /// </summary>
        public const string CountFactorHintText =
            "多属性递减：只写 1 条属性按全额上限（百分比类 100%、定值类 内置最大值 × 10）；2 条时每条上限 ×0.6；3 条时 ×0.5（行数越多，每条能堆的值越低）";

        /// <summary>写侧**实际帽** = 基础帽 × f(n)（n = 该被动 <c>effects</c> 的属性行数）。</summary>
        public static float DeclaredCap(PassiveSlot slot, int effectCount)
        {
            return DeclaredCapBase(slot) * CountFactor(effectCount);
        }

        /// <summary>
        /// wire 键 → 写侧实际帽（经 <see cref="TryResolve"/> 与 <see cref="TryGetDeclaredCapBase"/> 同一张键→槽表，
        /// `attack_pct` 自动继承 `damage_pct` 的帽与键数系数）。白名单外的键返回 false。
        /// </summary>
        public static bool TryGetDeclaredCap(string wireKey, int effectCount, out float cap)
        {
            cap = 0f;
            PassiveSlot slot;
            if (!TryResolve(wireKey, out slot)) return false;
            cap = DeclaredCap(slot, effectCount);
            return true;
        }

        /// <summary>
        /// 槽位的 UI 单位后缀（**wire 串**）：7 个定值槽空串、两个「每秒」槽 <c>"/s"</c>、其余 <c>"%"</c>。
        /// <para>单源出处：本批之前宿主 <c>PassiveRuntime.UnitSuffixForSlot</c> 与
        /// <c>RingArchiveAndBoneTabRules.UnitSuffix</c> 是两份**逐字相同**的私有副本，现抽到这里，
        /// 两处现役消费点改调本函数。</para>
        /// <para><b>三个字面量逐字不变</b>：两处 UI 预览（被动预览文本）直接拼这段后缀给玩家看，
        /// 改串即破视觉与既有逐字断言（如「伤害加成+9.1%」）⇒ 禁把 "" / "/s" / "%" 换成别的写法。</para>
        /// </summary>
        public static string UnitSuffixWire(PassiveSlot slot)
        {
            switch (slot)
            {
                case PassiveSlot.SpiritMax:
                case PassiveSlot.HpMaxFlat:
                case PassiveSlot.ArmorFlat:
                case PassiveSlot.BlockValue:
                case PassiveSlot.ShieldHp:
                case PassiveSlot.StaminaMax:
                case PassiveSlot.CarryWeight:
                    return "";
                case PassiveSlot.HpRegen:
                case PassiveSlot.SpiritRegen:
                    return "/s";
                default:
                    return "%";
            }
        }

        /// <summary>
        /// 同一单位网格的**中文**读法（<c>""</c> → 点、<c>"/s"</c> → /秒、其余原样）：给描述生成器这类
        /// 「给人看的整句」用。只对 <see cref="UnitSuffixWire"/> 的输出做映射，
        /// **禁另写一份槽位 switch**（那就是第三份单位口径）。
        /// </summary>
        public static string UnitSuffixLabel(PassiveSlot slot)
        {
            string wire = UnitSuffixWire(slot);
            if (wire.Length == 0) return "点";
            return string.Equals(wire, "/s", StringComparison.Ordinal) ? "/秒" : wire;
        }

        /// <summary>wire 键 → 槽位；白名单外的键返回 false（解析层已拦截，这里只做防御）。</summary>
        public static bool TryResolve(string wireKey, out PassiveSlot slot)
        {
            slot = PassiveSlot.HpMaxPct;
            if (string.IsNullOrEmpty(wireKey)) return false;
            return s_byWire.TryGetValue(wireKey.Trim(), out slot);
        }

        /// <summary>槽位的规范 wire 键（`DamagePct` → `damage_pct`）。</summary>
        public static string WireName(PassiveSlot slot)
        {
            string name;
            return s_bySlot.TryGetValue(slot, out name) ? name : "";
        }

        private static Dictionary<string, PassiveSlot> BuildByWire()
        {
            var map = new Dictionary<string, PassiveSlot>(StringComparer.Ordinal);
            for (int i = 0; i < s_pairs.Length; i++) map[s_pairs[i].Key] = s_pairs[i].Value;
            return map;
        }

        private static Dictionary<PassiveSlot, string> BuildBySlot()
        {
            var map = new Dictionary<PassiveSlot, string>();
            // 同一个槽位有多个 wire 键时，取白名单里出现的第一顺位（`damage_pct` 优先于 `attack_pct`）。
            for (int i = 0; i < s_pairs.Length; i++)
            {
                if (!map.ContainsKey(s_pairs[i].Value)) map[s_pairs[i].Value] = s_pairs[i].Key;
            }
            return map;
        }
    }

    /// <summary>
    /// 权威 `scope_tag` 常量表：流派标签的唯一出处（消除「第二套玄学标签」）。
    /// Core 层不校验取值集合，出表与校验都必须引用这里。
    /// </summary>
    public static class PassiveScopeTags
    {
        /// <summary>通配：匹配任何主动魂技。</summary>
        public const string All = "all";
        public const string Slash = "slash";
        public const string Pierce = "pierce";
        public const string Blunt = "blunt";
        public const string Fire = "fire";
        public const string Frost = "frost";
        public const string Lightning = "lightning";
        public const string Poison = "poison";
        public const string Aoe = "aoe";
        public const string Control = "control";
        public const string Shield = "shield";
        public const string Heal = "heal";
        public const string Projectile = "projectile";
        public const string Channel = "channel";
        public const string Dash = "dash";
        public const string Ranged = "ranged";
        public const string TwoHanded = "two_handed";
        public const string Undead = "undead";

        public static readonly IReadOnlyList<string> AllTags = new[]
        {
            All, Slash, Pierce, Blunt, Fire, Frost, Lightning, Poison, Aoe, Control,
            Shield, Heal, Projectile, Channel, Dash, Ranged, TwoHanded, Undead
        };

        private static readonly HashSet<string> s_known = BuildKnown();

        public static IReadOnlyList<string> WireList { get { return AllTags; } }

        /// <summary>规范化：去空白 + 小写（空串返回空串）。</summary>
        public static string Normalize(string tag)
        {
            if (string.IsNullOrEmpty(tag)) return "";
            return tag.Trim().ToLowerInvariant();
        }

        public static bool IsKnown(string tag)
        {
            string t = Normalize(tag);
            return t.Length > 0 && s_known.Contains(t);
        }

        /// <summary>范围类标签走 `RadiusMult` 通道。</summary>
        public static bool IsRadiusTag(string tag)
        {
            return Normalize(tag) == Aoe;
        }

        /// <summary>控制类标签走 `ControlDurationMult` 通道。</summary>
        public static bool IsControlTag(string tag)
        {
            return Normalize(tag) == Control;
        }

        private static HashSet<string> BuildKnown()
        {
            var set = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < AllTags.Count; i++) set.Add(AllTags[i]);
            return set;
        }
    }

    /// <summary>被动引擎的数值常量（唯一出处）。</summary>
    public static class PassiveEngineRules
    {
        /// <summary>多属性类型衰减底数：同一槽位在第 n+1 次出现时再乘一次该系数。</summary>
        public const float DefaultTypeDiminish = 0.7f;

        /// <summary>多词缀衰减底数：`affixDiminish^(AffixCount-1)`。</summary>
        public const float DefaultAffixDiminish = 0.7f;

        /// <summary>全局数值倍率默认值（配置项默认 1.0）。</summary>
        public const float DefaultValueScale = 1f;

        /// <summary>冷却缩减硬封顶（与 <see cref="StatusLedger.HardCooldownCapPct"/> 同值，双保险）。</summary>
        public const float CooldownCapPct = 50f;

        /// <summary>普通武魂抗性上限。</summary>
        public const float DefaultResistCapPct = 60f;

        /// <summary>`W11~W13` / `W18` 的抗性上限（60% + 10%）。</summary>
        public const float DefenseResistCapPct = 70f;

        /// <summary>`ally_aura` 与真身领域光环的默认半径（米）。</summary>
        public const float DefaultAuraRadius = 12f;

        /// <summary>背击判定阈值：`dot(targetForward, attackDir) &gt; 0.5` 视为攻击者在目标背后扇区。</summary>
        public const float BackstabDotThreshold = 0.5f;

        /// <summary>
        /// 真身联动放大倍数：`true_body_link` 条目的 `effects` 是「平时小额常驻」基线，
        /// 70 级武魂真身期间同一批槽位全额 ×2（即再叠加一份等量增量），并由
        /// <see cref="PassiveTrueBodyAuraSpec"/> 对外提供领域光环/脉冲规格。
        /// </summary>
        public const float TrueBodyLinkAmplifyFactor = 2f;

        /// <summary>不支持真身联动的武魂：`W22` 灵肴鼎第 7~9 槽专注团队魂肴与辅助被动。</summary>
        public const string NoTrueBodyLinkSoulId = "W22";

        /// <summary>该武魂是否允许真身联动（`W22` 为 false，消除 55/56 歧义）。</summary>
        public static bool SupportsTrueBodyLink(string soulId)
        {
            string id = (soulId ?? "").Trim();
            if (id.Length == 0) return true;
            return !string.Equals(id, NoTrueBodyLinkSoulId, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>抗性上限：按武魂流派取 60% 或 70%（唯一出处是 <see cref="ArchetypeRules.ResistCapPct"/>）。</summary>
        public static float ResolveResistCapPct(string soulId)
        {
            return ArchetypeRules.ResistCapPct(soulId, DefaultResistCapPct);
        }
    }

    /// <summary>`passive_skill_defs.csv` 的一行「已学被动条目」：契约行 + 该魂环的吸收当刻年份 + 词缀条数。</summary>
    public sealed class PassiveSkillEntry
    {
        public PassiveSkillRowV2 Row;
        public float RingYear = 10f;
        public int AffixCount = 1;
        /// <summary>
        /// 单条数值强化倍率（默认 1 = 不强化）。2026-12-30 第二批拍板：魂骨「6 块全同源」抽到的 2 条被动 ×1.5。
        /// 只影响携带该值的这一条 entry（已学被动恒为 1）；经 <c>Accumulate</c> 与其它乘区同处相乘。
        /// </summary>
        public float EnhanceScale = 1f;

        public PassiveSkillEntry()
        {
        }

        public PassiveSkillEntry(PassiveSkillRowV2 row, float ringYear, int affixCount)
        {
            Row = row;
            RingYear = ringYear;
            AffixCount = affixCount;
        }

        public string SkillId { get { return Row == null ? "" : Row.SkillId; } }

        public int Slot { get { return Row == null ? 0 : Row.Slot; } }

        public string ScopeTag { get { return Row == null ? "" : PassiveScopeTags.Normalize(Row.ScopeTag); } }
    }

    /// <summary>一次结算所依赖的当前状态快照。</summary>
    public sealed class PassiveContext
    {
        /// <summary>武魂 ID（决定抗性上限与是否支持真身联动）。</summary>
        public string SoulId = "";

        /// <summary>当前生命比例（0~1），`hp_below` 用。</summary>
        public float HpRatio = 1f;

        /// <summary>是否处于脱战状态（宿主按「距上次参战 ≥ N 秒且无攻击目标」判定）。</summary>
        public bool IsOutOfCombat;

        /// <summary>70 级武魂真身是否开启（唯一真源：`Time.time &lt; soul.TrueBodyUntil`）。</summary>
        public bool IsTrueBodyActive;

        /// <summary>光环半径内是否存在非 PvP 队友（宿主持有 <see cref="CoopRules.AreFriendly"/> 判定）。</summary>
        public bool HasFriendlyAlliesInAura;

        /// <summary>抗性上限；&lt;= 0 时按 <see cref="SoulId"/> 走 <see cref="PassiveEngineRules.ResolveResistCapPct"/>。</summary>
        public float ResistCapPct;

        public float ValueScale = PassiveEngineRules.DefaultValueScale;
        public float TypeDiminish = PassiveEngineRules.DefaultTypeDiminish;
        public float AffixDiminish = PassiveEngineRules.DefaultAffixDiminish;

        /// <summary>仅记录，**不参与任何计算**：被动绝不随人物等级再生长（回归护栏）。</summary>
        public int PlayerLevel;
    }

    /// <summary>
    /// 被动常驻汇总结果：全部槽位（<see cref="PassiveSlotKeys.SlotCount"/> = 35）一次性给全，
    /// 冷却缩减与抗性在构造时已经封顶。
    /// </summary>
    public sealed class PassiveAggregateResult
    {
        /// <summary>全零结果（未命中任何条目时返回它，避免调用方判空）。</summary>
        public static readonly PassiveAggregateResult Empty = new PassiveAggregateResult(
            new float[PassiveSlotKeys.SlotCount],
            PassiveEngineRules.DefaultResistCapPct,
            0f,
            false,
            Array.Empty<PassiveTrueBodyAuraSpec>());

        private readonly float[] _values;
        private readonly PassiveTrueBodyAuraSpec[] _auras;

        internal PassiveAggregateResult(float[] values, float resistCapPct, float cooldownCapPct, bool trueBodyActive, PassiveTrueBodyAuraSpec[] auras)
        {
            _values = values ?? new float[PassiveSlotKeys.SlotCount];
            AppliedResistCapPct = resistCapPct;
            AppliedCooldownCapPct = cooldownCapPct;
            IsTrueBodyActive = trueBodyActive;
            _auras = auras ?? Array.Empty<PassiveTrueBodyAuraSpec>();
        }

        /// <summary>
        /// 辅助真身团队光环工厂（M5-06 切片 D）：按 <see cref="TrueBodyRules.SupportAuraFor"/> 规格
        /// 组装全槽位数组（只写 HpRegen / SpiritRegen / ResAllPct / StaminaRegen 四键，其余全零）。
        /// 纯 Core、零 Unity 依赖，可直接单测；宿主用同一份 <c>agg</c> 既写自身账本也走 aura RPC 广播。
        /// 注意：耐力回复走 <see cref="PassiveSlot.StaminaRegen"/> 乘率通道（禁建 StaminaRegenPct）。
        /// </summary>
        public static PassiveAggregateResult ForTrueBodyAura(float hpRegen, float spiritRegen, float resAllPct, float staminaRegen)
        {
            var values = new float[PassiveSlotKeys.SlotCount];
            values[(int)PassiveSlot.HpRegen] = hpRegen;
            values[(int)PassiveSlot.SpiritRegen] = spiritRegen;
            values[(int)PassiveSlot.ResAllPct] = resAllPct;
            values[(int)PassiveSlot.StaminaRegen] = staminaRegen;
            return new PassiveAggregateResult(
                values,
                PassiveEngineRules.DefaultResistCapPct,
                PassiveEngineRules.CooldownCapPct,
                true,
                Array.Empty<PassiveTrueBodyAuraSpec>());
        }

        public float HpMaxPct { get { return Get(PassiveSlot.HpMaxPct); } }
        public float HpMaxFlat { get { return Get(PassiveSlot.HpMaxFlat); } }
        public float DamagePct { get { return Get(PassiveSlot.DamagePct); } }
        public float SpiritMax { get { return Get(PassiveSlot.SpiritMax); } }
        public float SpiritRegen { get { return Get(PassiveSlot.SpiritRegen); } }
        public float HpRegen { get { return Get(PassiveSlot.HpRegen); } }
        public float ResAllPct { get { return Get(PassiveSlot.ResAllPct); } }
        public float PhysResPct { get { return Get(PassiveSlot.PhysResPct); } }
        public float ElemResPct { get { return Get(PassiveSlot.ElemResPct); } }
        public float FireResPct { get { return Get(PassiveSlot.FireResPct); } }
        public float FrostResPct { get { return Get(PassiveSlot.FrostResPct); } }
        public float LightningResPct { get { return Get(PassiveSlot.LightningResPct); } }
        public float PoisonResPct { get { return Get(PassiveSlot.PoisonResPct); } }
        public float LifestealPct { get { return Get(PassiveSlot.LifestealPct); } }
        public float CritChancePct { get { return Get(PassiveSlot.CritChancePct); } }
        public float CritDamagePct { get { return Get(PassiveSlot.CritDamagePct); } }
        public float AttackSpeedPct { get { return Get(PassiveSlot.AttackSpeedPct); } }
        public float MoveSpeedPct { get { return Get(PassiveSlot.MoveSpeedPct); } }
        public float CooldownPct { get { return Get(PassiveSlot.CooldownPct); } }
        public float NextAttackPct { get { return Get(PassiveSlot.NextAttackPct); } }
        public float ShieldHp { get { return Get(PassiveSlot.ShieldHp); } }
        public float StaminaMax { get { return Get(PassiveSlot.StaminaMax); } }
        public float StaminaRegen { get { return Get(PassiveSlot.StaminaRegen); } }
        public float StaminaCostPct { get { return Get(PassiveSlot.StaminaCostPct); } }
        public float CarryWeight { get { return Get(PassiveSlot.CarryWeight); } }
        public float SwimSpeedPct { get { return Get(PassiveSlot.SwimSpeedPct); } }
        public float StaggerPct { get { return Get(PassiveSlot.StaggerPct); } }
        public float KnockbackPct { get { return Get(PassiveSlot.KnockbackPct); } }
        public float Affinity { get { return Get(PassiveSlot.Affinity); } }
        public float ArmorFlat { get { return Get(PassiveSlot.ArmorFlat); } }
        public float ArmorPct { get { return Get(PassiveSlot.ArmorPct); } }
        public float BlockValue { get { return Get(PassiveSlot.BlockValue); } }
        public float BlockReducePct { get { return Get(PassiveSlot.BlockReducePct); } }
        public float FallDmgReducePct { get { return Get(PassiveSlot.FallDmgReducePct); } }

        /// <summary>
        /// 命中减速（百分点，作用于命中目标）。宿主只在 `on_hit` 消费它投给敌人减益通道，
        /// **绝不**写进玩家账本（<see cref="PassiveSlotKeys.IsTargetSide"/> = true 的槽位）。
        /// </summary>
        public float HitSlowPct { get { return Get(PassiveSlot.HitSlowPct); } }

        /// <summary>本次结算采用的冷却缩减封顶（恒为 50）。</summary>
        public float AppliedCooldownCapPct { get; }

        /// <summary>本次结算采用的抗性上限（60 或 70）。</summary>
        public float AppliedResistCapPct { get; }

        /// <summary>结算时真身是否开启。</summary>
        public bool IsTrueBodyActive { get; }

        /// <summary>真身期领域光环/脉冲规格（未开真身或 `W22` 时为空）。</summary>
        public IReadOnlyList<PassiveTrueBodyAuraSpec> TrueBodyAuras { get { return _auras; } }

        public float Get(PassiveSlot slot)
        {
            int i = (int)slot;
            return i >= 0 && i < _values.Length ? _values[i] : 0f;
        }

        /// <summary>按 wire 键取值（宿主往 <see cref="StatusLedger"/> 注册时用，避免手抄 34 个字段名）。</summary>
        public bool TryGet(string wireKey, out float value)
        {
            PassiveSlot slot;
            if (!PassiveSlotKeys.TryResolve(wireKey, out slot))
            {
                value = 0f;
                return false;
            }
            value = Get(slot);
            return true;
        }

        public bool IsEmpty
        {
            get
            {
                for (int i = 0; i < _values.Length; i++)
                {
                    if (_values[i] != 0f) return false;
                }
                return true;
            }
        }
    }

        /// <summary>真身期领域光环规格（周期剑气、护甲光环、挂毒等由宿主持有 scope_tag 落地）。</summary>
    public sealed class PassiveTrueBodyAuraSpec
    {
        public string SkillId = "";

        /// <summary>领域标签（<see cref="PassiveScopeTags"/> 之一，空串表示通用光环）。</summary>
        public string ScopeTag = "";

        /// <summary>光环半径（米），恒缺省 12（a2：condition.radius 已退役，读点删除）。</summary>
        public float Radius = PassiveEngineRules.DefaultAuraRadius;

        /// <summary>真身期相对平时常驻的**增量**（自用已计入汇总，队友侧用这份包）。</summary>
        public PassiveAggregateResult Delta = PassiveAggregateResult.Empty;
    }

    /// <summary>流派修饰结果：对匹配 `scope_tag` 的主动魂技生效的乘区。</summary>
    public readonly struct PassiveScopeModifier
    {
        public readonly float DamageMult;
        public readonly float RadiusMult;
        public readonly float ControlDurationMult;
        public readonly float StaggerMult;

        public PassiveScopeModifier(float damageMult, float radiusMult, float controlDurationMult, float staggerMult)
        {
            DamageMult = damageMult;
            RadiusMult = radiusMult;
            ControlDurationMult = controlDurationMult;
            StaggerMult = staggerMult;
        }

        /// <summary>中性乘区（全部 1.0）。</summary>
        public static readonly PassiveScopeModifier None = new PassiveScopeModifier(1f, 1f, 1f, 1f);

        public bool IsNeutral
        {
            get { return DamageMult == 1f && RadiusMult == 1f && ControlDurationMult == 1f && StaggerMult == 1f; }
        }
    }

    /// <summary>触发求值的宿主侧输入（全部由宿主采集，引擎只做纯判定）。</summary>
    public sealed class PassiveEventInput
    {
        /// <summary>`on_hit`：本次是否构成有效命中（Mod 技或平砍命中怪物）。</summary>
        public bool HasHit;

        /// <summary>`on_hit_taken`：本次是否受到有效伤害。</summary>
        public bool HasIncomingHit;

        /// <summary>`backstab`：`dot(targetForward, attackDir)`，&gt; 0.5 视为攻击者在目标背后扇区。</summary>
        public float TargetFacingDot;

        /// <summary>`backstab`：宿主已有的显式背击标记（原版 `HitData.m_backStab`）。</summary>
        public bool HasBackstabFlag;

        /// <summary>15b · `on_kill`：本次是否构成玩家击杀结算（原版死亡边沿，见 <see cref="PatchCombatApplyDamage"/> 击杀结算点）。</summary>
        public bool HasKill;

        /// <summary>15b · `on_block`：本次是否成功格挡（原版 <see cref="Humanoid.BlockAttack"/> 返回 true = 格挡结算）。</summary>
        public bool HasBlock;

        /// <summary>15b · `on_dodge`：本次是否为翻滚起始帧（原版 `Player.UpdateDodge` 上升沿）。</summary>
        public bool HasDodge;
    }

    /// <summary>触发求值结果：触发与否 + 命中条目的时效增益包 + 宿主可直接消费的派生读数。</summary>
    public sealed class PassiveEventResult
    {
        public PassiveTrigger Trigger = PassiveTrigger.None;
        public bool Triggered;
        public float ChancePct = 100f;
        public float DurationSeconds;
        public float Radius;
        public string Tag = "";
        public PassiveAggregateResult Effects = PassiveAggregateResult.Empty;

        /// <summary>`on_hit` 派生：命中回魂点数（取命中条目 `spirit_regen`，事件模式下按每次命中结算）。</summary>
        public float SpiritRestore;

        /// <summary>`on_hit_taken` 派生：反伤百分比（取受击条目 `damage_pct`，事件模式下按该口径解释）。</summary>
        public float ReflectPct;

        internal static PassiveEventResult NotTriggered(PassiveTrigger trigger)
        {
            return new PassiveEventResult { Trigger = trigger, Triggered = false };
        }
    }

    /// <summary>5 类玄学假标签 → 真实数值能力 的收实映射（工单 09 出表直接引用核对）。</summary>
    public sealed class PassiveFakeLabelRule
    {
        public string FakeLabel = "";

        /// <summary>收实后的真实能力名（要写进 `name_base`）。</summary>
        public string RealName = "";

        /// <summary>该规则覆盖的被动 `skill_id`（`{wuhun_id}_P{slot:00}`）。</summary>
        public string[] SkillIds = Array.Empty<string>();

        /// <summary>收实后建议写入的 `effects` 槽位。</summary>
        public PassiveSlot[] SuggestedSlots = Array.Empty<PassiveSlot>();
    }

    /// <summary>
    /// 假标签映射常量表：`短暂穿墙→幽魂轻身`、`短距滑翔→龙翼轻身`、`夜视→夜蝠洞察`、
    /// `寻矿→矿脉削韧`、`攀爬→蛛步敏捷`（共 5 类 / 6 行，`B13` 与 `B26` 的「夜视」各占一行）。
    /// </summary>
    public static class PassiveFakeLabelMap
    {
        public static readonly IReadOnlyList<PassiveFakeLabelRule> Rules = new[]
        {
            new PassiveFakeLabelRule
            {
                FakeLabel = "短暂穿墙",
                RealName = "幽魂轻身",
                SkillIds = new[] { "B14_P02" },
                SuggestedSlots = new[] { PassiveSlot.MoveSpeedPct, PassiveSlot.PhysResPct }
            },
            new PassiveFakeLabelRule
            {
                FakeLabel = "短距滑翔",
                RealName = "龙翼轻身",
                SkillIds = new[] { "B05_P02" },
                SuggestedSlots = new[] { PassiveSlot.FallDmgReducePct, PassiveSlot.MoveSpeedPct }
            },
            new PassiveFakeLabelRule
            {
                FakeLabel = "夜视",
                RealName = "夜蝠洞察",
                SkillIds = new[] { "B13_P05", "B26_P05" },
                SuggestedSlots = new[] { PassiveSlot.CritChancePct }
            },
            new PassiveFakeLabelRule
            {
                FakeLabel = "寻矿",
                RealName = "矿脉削韧",
                SkillIds = new[] { "W15_P01" },
                SuggestedSlots = new[] { PassiveSlot.StaggerPct, PassiveSlot.CarryWeight }
            },
            new PassiveFakeLabelRule
            {
                FakeLabel = "攀爬",
                RealName = "蛛步敏捷",
                SkillIds = new[] { "B16_P01" },
                SuggestedSlots = new[] { PassiveSlot.MoveSpeedPct, PassiveSlot.StaminaCostPct }
            }
        };

        /// <summary>6 行受影响的被动 `skill_id`。</summary>
        public static IReadOnlyList<string> SkillIds
        {
            get
            {
                var list = new List<string>();
                for (int i = 0; i < Rules.Count; i++)
                {
                    for (int j = 0; j < Rules[i].SkillIds.Length; j++) list.Add(Rules[i].SkillIds[j]);
                }
                return list;
            }
        }

        /// <summary>`name_base` 是否为玄学假标签（命中即不允许出表）。</summary>
        public static bool IsFakeLabel(string nameBase)
        {
            string n = (nameBase ?? "").Trim();
            if (n.Length == 0) return false;
            for (int i = 0; i < Rules.Count; i++)
            {
                if (string.Equals(Rules[i].FakeLabel, n, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        /// <summary>按 `{wuhun_id}_P{slot:00}` 反查收实后的真实能力名。</summary>
        public static bool TryResolveRealName(string skillId, out string realName)
        {
            realName = null;
            string id = (skillId ?? "").Trim();
            if (id.Length == 0) return false;
            for (int i = 0; i < Rules.Count; i++)
            {
                for (int j = 0; j < Rules[i].SkillIds.Length; j++)
                {
                    if (string.Equals(Rules[i].SkillIds[j], id, StringComparison.Ordinal))
                    {
                        realName = Rules[i].RealName;
                        return true;
                    }
                }
            }
            return false;
        }
    }

    /// <summary>
    /// 结构化被动引擎（纯计算，零 Unity 依赖）。所有数值口径的唯一出处。
    ///
    /// 计算边界（刻意划清，避免双份真相）：
    /// <list type="bullet">
    /// <item>`Compute` 只汇总 <see cref="PassiveMode.Permanent"/> 与 <see cref="PassiveMode.TrueBodyLink"/> 条目；
    /// `conditional` / `event` / `aura` 条目只经各自的触发求值器生效。</item>
    /// <item>非空 `scope_tag` 条目的三个「流派修饰槽位」（`damage_pct` / `stagger_pct` / `knockback_pct`）
    /// 不计入常驻汇总，只经 <see cref="EvaluateScopeModifier"/> 生效——避免同一行被算两遍。</item>
    /// <item>每个触发包在**本次求值内**独立统计「同属性出现次序」（与常驻汇总不共享计数）。</item>
    /// </list>
    ///
    /// 编码约定（工单 09 出表必读）：
    /// <list type="bullet">
    /// <item>`true_body_link` 条目的 `effects` 就是「平时小额常驻」量；真身期间同一批槽位再全额叠加一份
    /// （<see cref="PassiveEngineRules.TrueBodyLinkAmplifyFactor"/>），并生成
    /// <see cref="PassiveTrueBodyAuraSpec"/>：`condition.radius` = 光环半径（缺省 12m）、
    /// `condition.duration` = 脉冲周期秒数（缺省 0 = 持续光环）。`W22` 一律不参与。</item>
    /// <item>`on_hit` 条目的 `spirit_regen` 按「每次命中回魂点数」解释（事件模式下的速率→单次转换）；
    /// `on_hit_taken` 条目的 `damage_pct` 按「反伤百分比」解释；两者都另存为派生读数。</item>
    /// <item>所有条目的 `condition.chance` 只作为概率上限下发，引擎不做 RNG（纯函数）。</item>
    /// </list>
    /// </summary>
    public static class PassiveEngine
    {
        // ---------------- 常驻汇总 ----------------

        /// <summary>计算全维度常驻汇总（含真身期自用增量与领域光环规格）。</summary>
        public static PassiveAggregateResult Compute(IReadOnlyList<PassiveSkillEntry> entries, PassiveContext context)
        {
            PassiveContext ctx = context ?? new PassiveContext();
            float resistCap = ResolveResistCap(ctx);
            var raw = new float[PassiveSlotKeys.SlotCount];
            var rank = new int[PassiveSlotKeys.SlotCount];
            var auras = new List<PassiveTrueBodyAuraSpec>();
            var ordered = Order(entries);

            for (int i = 0; i < ordered.Count; i++)
            {
                PassiveSkillEntry entry = ordered[i];
                if (!IsPermanentLike(entry)) continue;

                bool trueBodyRow = entry.Row.Mode == PassiveMode.TrueBodyLink;
                if (trueBodyRow && !PassiveEngineRules.SupportsTrueBodyLink(ctx.SoulId)) continue;

                float amplify = trueBodyRow && ctx.IsTrueBodyActive ? PassiveEngineRules.TrueBodyLinkAmplifyFactor : 1f;
                Accumulate(raw, rank, entry, ctx, amplify, true);

                if (trueBodyRow && ctx.IsTrueBodyActive)
                {
                    auras.Add(BuildTrueBodyAura(entry, ctx));
                }
            }

            ApplyCaps(raw, resistCap);
            return new PassiveAggregateResult(raw, resistCap, PassiveEngineRules.CooldownCapPct, ctx.IsTrueBodyActive, auras.ToArray());
        }

        // ---------------- 流派 scope_tag 修饰器 ----------------

        /// <summary>
        /// 计算 `scope_tag` 流派修饰：命中条目的修饰量经年份倍率与双衰减加权后累加。
        /// 通道判定：`aoe` 标签 → 范围；带 `scope_tag` 的 `stagger_pct` → 削韧乘区（不再错塞控制时长）；
        /// `control` 标签或含击退 → 控制时长；其余 → 伤害。
        /// `skillSchool` 与 `skillTags` 都是匹配面：任一命中即生效，`all` 标签匹配任何技能。
        /// </summary>
        public static PassiveScopeModifier EvaluateScopeModifier(
            IReadOnlyList<PassiveSkillEntry> entries,
            PassiveContext context,
            string skillSchool,
            IReadOnlyList<string> skillTags)
        {
            PassiveContext ctx = context ?? new PassiveContext();
            var ordered = Order(entries);
            var rank = new int[PassiveSlotKeys.SlotCount];
            float damageWeight = 0f;
            float radiusWeight = 0f;
            float controlWeight = 0f;
            float staggerWeight = 0f;

            for (int i = 0; i < ordered.Count; i++)
            {
                PassiveSkillEntry entry = ordered[i];
                if (entry.Row == null) continue;
                string tag = entry.ScopeTag;
                if (tag.Length == 0) continue;
                if (!MatchesScope(tag, skillSchool, skillTags)) continue;

                var rowRaw = new float[PassiveSlotKeys.SlotCount];
                Accumulate(rowRaw, rank, entry, ctx, 1f);

                float damagePart = rowRaw[(int)PassiveSlot.DamagePct];
                float staggerPart = rowRaw[(int)PassiveSlot.StaggerPct];
                float knockbackPart = rowRaw[(int)PassiveSlot.KnockbackPct];
                float weight = damagePart + staggerPart + knockbackPart;
                if (weight == 0f) continue;

                if (PassiveScopeTags.IsRadiusTag(tag))
                {
                    radiusWeight += weight;
                    continue;
                }

                // 削韧（stagger_pct）进独立乘区：主动伤害结算处乘上 StaggerMult 放大 m_staggerMultiplier
                if (staggerPart != 0f)
                {
                    staggerWeight += staggerPart;
                }
                float rest = weight - staggerPart;
                if (rest != 0f)
                {
                    if (PassiveScopeTags.IsControlTag(tag) || knockbackPart != 0f)
                    {
                        controlWeight += rest;
                    }
                    else
                    {
                        damageWeight += rest;
                    }
                }
            }

            return new PassiveScopeModifier(
                1f + damageWeight / 100f,
                1f + radiusWeight / 100f,
                1f + controlWeight / 100f,
                1f + staggerWeight / 100f);
        }

        // ---------------- 10 种触发器（15b：事件触发器扩 on_kill/on_block/on_dodge） ----------------

        /// <summary>`hp_below`：生命比例 ≤ `hp_pct/100` 时返回条件增益包。</summary>
        public static PassiveEventResult EvaluateHpBelow(IReadOnlyList<PassiveSkillEntry> entries, PassiveContext context)
        {
            PassiveContext ctx = context ?? new PassiveContext();
            var selected = Select(entries, PassiveTrigger.HpBelow);
            var matched = new List<PassiveSkillEntry>();
            for (int i = 0; i < selected.Count; i++)
            {
                float hpPct = Condition(selected[i]).GetFloat("hp_pct", 0f);
                if (hpPct > 0f && ctx.HpRatio * 100f <= hpPct) matched.Add(selected[i]);
            }
            return Build(matched, ctx, PassiveTrigger.HpBelow);
        }

        /// <summary>`out_of_combat`：脱战状态下返回增益包。</summary>
        public static PassiveEventResult EvaluateOutOfCombat(IReadOnlyList<PassiveSkillEntry> entries, PassiveContext context)
        {
            PassiveContext ctx = context ?? new PassiveContext();
            if (!ctx.IsOutOfCombat) return PassiveEventResult.NotTriggered(PassiveTrigger.OutOfCombat);
            return Build(Select(entries, PassiveTrigger.OutOfCombat), ctx, PassiveTrigger.OutOfCombat);
        }

        /// <summary>`backstab`：给定背击标记或 `dot &gt; 0.5` 时返回背击增益包。</summary>
        public static PassiveEventResult EvaluateBackstab(IReadOnlyList<PassiveSkillEntry> entries, PassiveContext context, PassiveEventInput input)
        {
            PassiveContext ctx = context ?? new PassiveContext();
            PassiveEventInput ev = input ?? new PassiveEventInput();
            bool backstab = ev.HasBackstabFlag || ev.TargetFacingDot > PassiveEngineRules.BackstabDotThreshold;
            if (!backstab) return PassiveEventResult.NotTriggered(PassiveTrigger.Backstab);
            return Build(Select(entries, PassiveTrigger.Backstab), ctx, PassiveTrigger.Backstab);
        }

        /// <summary>`ally_aura`：返回队友光环增益包（默认 12m，调用方保证内部全是非 PvP 队友）。</summary>
        public static PassiveEventResult EvaluateAllyAura(IReadOnlyList<PassiveSkillEntry> entries, PassiveContext context)
        {
            PassiveContext ctx = context ?? new PassiveContext();
            if (!ctx.HasFriendlyAlliesInAura) return PassiveEventResult.NotTriggered(PassiveTrigger.AllyAura);
            return Build(Select(entries, PassiveTrigger.AllyAura), ctx, PassiveTrigger.AllyAura);
        }

        /// <summary>`on_hit`：命中时返回自用时效增益包 + 命中回魂点数。</summary>
        public static PassiveEventResult EvaluateOnHit(IReadOnlyList<PassiveSkillEntry> entries, PassiveContext context, PassiveEventInput input)
        {
            PassiveContext ctx = context ?? new PassiveContext();
            PassiveEventInput ev = input ?? new PassiveEventInput();
            if (!ev.HasHit) return PassiveEventResult.NotTriggered(PassiveTrigger.OnHit);
            return Build(Select(entries, PassiveTrigger.OnHit), ctx, PassiveTrigger.OnHit);
        }

        /// <summary>`on_hit_taken`：受击时返回反伤/减伤/护盾触发包。</summary>
        public static PassiveEventResult EvaluateOnHitTaken(IReadOnlyList<PassiveSkillEntry> entries, PassiveContext context, PassiveEventInput input)
        {
            PassiveContext ctx = context ?? new PassiveContext();
            PassiveEventInput ev = input ?? new PassiveEventInput();
            if (!ev.HasIncomingHit) return PassiveEventResult.NotTriggered(PassiveTrigger.OnHitTaken);
            return Build(Select(entries, PassiveTrigger.OnHitTaken), ctx, PassiveTrigger.OnHitTaken);
        }

        /// <summary>15b · `on_kill`：玩家击杀结算时返回自用时效增益包。</summary>
        public static PassiveEventResult EvaluateOnKill(IReadOnlyList<PassiveSkillEntry> entries, PassiveContext context, PassiveEventInput input)
        {
            PassiveContext ctx = context ?? new PassiveContext();
            PassiveEventInput ev = input ?? new PassiveEventInput();
            if (!ev.HasKill) return PassiveEventResult.NotTriggered(PassiveTrigger.OnKill);
            return Build(Select(entries, PassiveTrigger.OnKill), ctx, PassiveTrigger.OnKill);
        }

        /// <summary>15b · `on_block`：成功格挡结算时返回自用时效增益包。</summary>
        public static PassiveEventResult EvaluateOnBlock(IReadOnlyList<PassiveSkillEntry> entries, PassiveContext context, PassiveEventInput input)
        {
            PassiveContext ctx = context ?? new PassiveContext();
            PassiveEventInput ev = input ?? new PassiveEventInput();
            if (!ev.HasBlock) return PassiveEventResult.NotTriggered(PassiveTrigger.OnBlock);
            return Build(Select(entries, PassiveTrigger.OnBlock), ctx, PassiveTrigger.OnBlock);
        }

        /// <summary>15b · `on_dodge`：翻滚起始帧返回自用时效增益包。</summary>
        public static PassiveEventResult EvaluateOnDodge(IReadOnlyList<PassiveSkillEntry> entries, PassiveContext context, PassiveEventInput input)
        {
            PassiveContext ctx = context ?? new PassiveContext();
            PassiveEventInput ev = input ?? new PassiveEventInput();
            if (!ev.HasDodge) return PassiveEventResult.NotTriggered(PassiveTrigger.OnDodge);
            return Build(Select(entries, PassiveTrigger.OnDodge), ctx, PassiveTrigger.OnDodge);
        }

        /// <summary>`true_body_active`：真身开启时的**增量**包（平时常驻已在 <see cref="Compute"/> 里）。</summary>
        public static PassiveEventResult EvaluateTrueBodyActive(IReadOnlyList<PassiveSkillEntry> entries, PassiveContext context)
        {
            PassiveContext ctx = context ?? new PassiveContext();
            if (!ctx.IsTrueBodyActive) return PassiveEventResult.NotTriggered(PassiveTrigger.TrueBodyActive);
            if (!PassiveEngineRules.SupportsTrueBodyLink(ctx.SoulId)) return PassiveEventResult.NotTriggered(PassiveTrigger.TrueBodyActive);

            var selected = Select(entries, PassiveTrigger.TrueBodyActive);
            return BuildTrueBodyDelta(selected, ctx);
        }

        /// <summary>按触发器分发（宿主只需拿枚举走这里）。</summary>
        public static PassiveEventResult EvaluateTrigger(IReadOnlyList<PassiveSkillEntry> entries, PassiveContext context, PassiveTrigger trigger, PassiveEventInput input)
        {
            switch (trigger)
            {
                case PassiveTrigger.HpBelow: return EvaluateHpBelow(entries, context);
                case PassiveTrigger.Backstab: return EvaluateBackstab(entries, context, input);
                case PassiveTrigger.OnHit: return EvaluateOnHit(entries, context, input);
                case PassiveTrigger.OnHitTaken: return EvaluateOnHitTaken(entries, context, input);
                case PassiveTrigger.OnKill: return EvaluateOnKill(entries, context, input);
                case PassiveTrigger.OnBlock: return EvaluateOnBlock(entries, context, input);
                case PassiveTrigger.OnDodge: return EvaluateOnDodge(entries, context, input);
                case PassiveTrigger.OutOfCombat: return EvaluateOutOfCombat(entries, context);
                case PassiveTrigger.AllyAura: return EvaluateAllyAura(entries, context);
                case PassiveTrigger.TrueBodyActive: return EvaluateTrueBodyActive(entries, context);
                default: return PassiveEventResult.NotTriggered(trigger);
            }
        }

        // ---------------- 公共小工具 ----------------

        /// <summary>衰减因子：`diminish^rank`（第 1 次出现 rank = 0 → 1.0）。</summary>
        public static float DiminishFactor(int rank, float diminish)
        {
            int r = rank < 0 ? 0 : rank;
            if (r == 0) return 1f;
            float d = Clamp01(diminish);
            return (float)Math.Pow(d, r);
        }

        /// <summary>年份倍率（ADR-0007：每 10 倍 +15%，封顶 +60%）。</summary>
        public static float YearMultiplier(float ringYear)
        {
            return ArchetypeRules.RingYearMultiplier(ringYear);
        }

        /// <summary>抗性上限：显式传入优先，否则按武魂流派推导（`W11~W13/W18` = 70，其余 60）。</summary>
        public static float ResolveResistCap(PassiveContext context)
        {
            if (context == null) return PassiveEngineRules.DefaultResistCapPct;
            if (context.ResistCapPct > 0f) return context.ResistCapPct;
            return PassiveEngineRules.ResolveResistCapPct(context.SoulId);
        }

        // ---------------- 内部实现 ----------------

        private static bool IsPermanentLike(PassiveSkillEntry entry)
        {
            if (entry == null || entry.Row == null) return false;
            return entry.Row.Mode == PassiveMode.Permanent || entry.Row.Mode == PassiveMode.TrueBodyLink;
        }

        private static List<PassiveSkillEntry> Order(IReadOnlyList<PassiveSkillEntry> entries)
        {
            var list = new List<PassiveSkillEntry>();
            if (entries == null) return list;
            for (int i = 0; i < entries.Count; i++)
            {
                if (entries[i] != null) list.Add(entries[i]);
            }
            // 归一到槽位序（再按 skill_id 定序），保证「同属性出现次序」与存档顺序无关。
            list.Sort(delegate (PassiveSkillEntry a, PassiveSkillEntry b)
            {
                int sa = a.Slot;
                int sb = b.Slot;
                if (sa != sb) return sa.CompareTo(sb);
                return string.CompareOrdinal(a.SkillId, b.SkillId);
            });
            return list;
        }

        private static List<PassiveSkillEntry> Select(IReadOnlyList<PassiveSkillEntry> entries, PassiveTrigger trigger)
        {
            var selected = new List<PassiveSkillEntry>();
            var ordered = Order(entries);
            for (int i = 0; i < ordered.Count; i++)
            {
                if (ordered[i].Row != null && ordered[i].Row.Trigger == trigger) selected.Add(ordered[i]);
            }
            return selected;
        }

        /// <summary>触发命中后统一出包：空集返回未触发，否则聚合 + 默认光环半径回落。</summary>
        private static PassiveEventResult Build(List<PassiveSkillEntry> selected, PassiveContext ctx, PassiveTrigger trigger)
        {
            if (selected.Count == 0) return PassiveEventResult.NotTriggered(trigger);
            var result = Aggregate(selected, ctx, trigger);
            result.Triggered = true;
            if (trigger == PassiveTrigger.AllyAura && result.Radius <= 0f) result.Radius = PassiveEngineRules.DefaultAuraRadius;
            return result;
        }

        /// <summary>`true_body_active` 的增量包：真身期全额 − 平时常驻。</summary>
        private static PassiveEventResult BuildTrueBodyDelta(List<PassiveSkillEntry> selected, PassiveContext ctx)
        {
            if (selected.Count == 0) return PassiveEventResult.NotTriggered(PassiveTrigger.TrueBodyActive);

            var baseRows = Aggregate(selected, ctx, PassiveTrigger.TrueBodyActive);
            var fullRows = Aggregate(selected, ctx, PassiveTrigger.TrueBodyActive, PassiveEngineRules.TrueBodyLinkAmplifyFactor);
            float resistCap = baseRows.Effects.AppliedResistCapPct;
            float[] delta = new float[PassiveSlotKeys.SlotCount];
            for (int i = 0; i < delta.Length; i++)
            {
                delta[i] = fullRows.Effects.Get((PassiveSlot)i) - baseRows.Effects.Get((PassiveSlot)i);
            }
            ApplyCaps(delta, resistCap);

            return new PassiveEventResult
            {
                Trigger = PassiveTrigger.TrueBodyActive,
                Triggered = true,
                ChancePct = 100f,
                Effects = new PassiveAggregateResult(delta, resistCap, PassiveEngineRules.CooldownCapPct, true, Array.Empty<PassiveTrueBodyAuraSpec>())
            };
        }

        /// <summary>条目 `condition` 的非空视图（宿主可能手工置 null）。</summary>
        private static SkillParamMap Condition(PassiveSkillEntry entry)
        {
            if (entry == null || entry.Row == null || entry.Row.Condition == null) return SkillParamMap.Empty;
            return entry.Row.Condition;
        }

        private static PassiveEventResult Aggregate(IReadOnlyList<PassiveSkillEntry> selected, PassiveContext ctx, PassiveTrigger trigger, float amplify = 1f)
        {
            var raw = new float[PassiveSlotKeys.SlotCount];
            var rank = new int[PassiveSlotKeys.SlotCount];
            float chance = 100f;
            string tag = "";

            for (int i = 0; i < selected.Count; i++)
            {
                PassiveSkillEntry entry = selected[i];
                Accumulate(raw, rank, entry, ctx, amplify, true);

                float c = Condition(entry).GetFloat("chance", 100f);
                if (c < chance) chance = c;
                if (tag.Length == 0)
                {
                    string rowTag = Condition(entry).GetRaw("tag");
                    if (!string.IsNullOrEmpty(rowTag)) tag = PassiveScopeTags.Normalize(rowTag);
                }
            }

            float resistCap = ResolveResistCap(ctx);
            ApplyCaps(raw, resistCap);
            var effects = new PassiveAggregateResult(raw, resistCap, PassiveEngineRules.CooldownCapPct, ctx.IsTrueBodyActive, Array.Empty<PassiveTrueBodyAuraSpec>());

            return new PassiveEventResult
            {
                Trigger = trigger,
                Triggered = false,
                ChancePct = chance,
                // a2 纯报废（legacy 退役批·R1a）：condition.duration / condition.radius 已退役，事件时长与光环半径
                // 一律走宿主缺省（事件包 EventDefaultSeconds/8/5/4；光环半径 Build() 回填 DefaultAuraRadius）。
                DurationSeconds = 0f,
                Radius = 0f,
                Tag = tag,
                Effects = effects,
                SpiritRestore = trigger == PassiveTrigger.OnHit ? effects.SpiritRegen : 0f,
                ReflectPct = trigger == PassiveTrigger.OnHitTaken ? effects.DamagePct : 0f
            };
        }

        private static PassiveTrueBodyAuraSpec BuildTrueBodyAura(PassiveSkillEntry entry, PassiveContext ctx)
        {
            float[] full = new float[PassiveSlotKeys.SlotCount];
            float[] baseRaw = new float[PassiveSlotKeys.SlotCount];
            var rankFull = new int[PassiveSlotKeys.SlotCount];
            var rankBase = new int[PassiveSlotKeys.SlotCount];
            Accumulate(full, rankFull, entry, ctx, PassiveEngineRules.TrueBodyLinkAmplifyFactor, true);
            Accumulate(baseRaw, rankBase, entry, ctx, 1f, true);

            float[] delta = new float[PassiveSlotKeys.SlotCount];
            for (int i = 0; i < delta.Length; i++) delta[i] = full[i] - baseRaw[i];
            float resistCap = ResolveResistCap(ctx);
            ApplyCaps(delta, resistCap);

            return new PassiveTrueBodyAuraSpec
            {
                SkillId = entry.Row.SkillId ?? "",
                ScopeTag = entry.ScopeTag,
                Delta = new PassiveAggregateResult(delta, resistCap, PassiveEngineRules.CooldownCapPct, true, Array.Empty<PassiveTrueBodyAuraSpec>())
            };
        }

        private static bool MatchesScope(string scopeTag, string skillSchool, IReadOnlyList<string> skillTags)
        {
            if (scopeTag == PassiveScopeTags.All) return true;
            if (string.Equals(scopeTag, PassiveScopeTags.Normalize(skillSchool), StringComparison.Ordinal)) return true;
            if (skillTags == null) return false;
            for (int i = 0; i < skillTags.Count; i++)
            {
                if (string.Equals(scopeTag, PassiveScopeTags.Normalize(skillTags[i]), StringComparison.Ordinal)) return true;
            }
            return false;
        }

        private static void Accumulate(
            float[] raw,
            int[] rank,
            PassiveSkillEntry entry,
            PassiveContext ctx,
            float amplify,
            bool excludeScopeChannels = false)
        {
            if (entry == null || entry.Row == null) return;
            SkillParamMap effects = entry.Row.Effects;
            if (effects == null || effects.IsEmpty) return;

            float year = YearMultiplier(entry.RingYear);
            float affix = DiminishFactor(Math.Max(1, entry.AffixCount) - 1, ctx.AffixDiminish);
            float scale = ctx.ValueScale > 0f ? ctx.ValueScale : 0f;
            float enhance = (entry.EnhanceScale > 0f && !float.IsNaN(entry.EnhanceScale)) ? entry.EnhanceScale : 1f;
            bool scopeScoped = excludeScopeChannels && entry.ScopeTag.Length > 0;

            var keys = new List<string>();
            foreach (string key in effects.Keys) keys.Add(key);
            keys.Sort(StringComparer.Ordinal);

            for (int i = 0; i < keys.Count; i++)
            {
                PassiveSlot slot;
                if (!PassiveSlotKeys.TryResolve(keys[i], out slot)) continue;
                if (scopeScoped && PassiveSlotKeys.IsScopeModifierSlot(slot)) continue;

                float baseValue;
                if (!effects.TryGetFloat(keys[i], out baseValue)) continue;

                int index = (int)slot;
                float typeFactor = DiminishFactor(rank[index], ctx.TypeDiminish);
                rank[index]++;
                raw[index] += baseValue * year * typeFactor * affix * scale * amplify * enhance;
            }
        }

        private static void ApplyCaps(float[] raw, float resistCapPct)
        {
            raw[(int)PassiveSlot.CooldownPct] = Math.Min(raw[(int)PassiveSlot.CooldownPct], PassiveEngineRules.CooldownCapPct);
            for (int i = 0; i < PassiveSlotKeys.ResistSlots.Count; i++)
            {
                int index = (int)PassiveSlotKeys.ResistSlots[i];
                if (raw[index] > resistCapPct) raw[index] = resistCapPct;
            }
        }

        private static float Clamp01(float v)
        {
            if (float.IsNaN(v)) return 0f;
            if (v < 0f) return 0f;
            if (v > 1f) return 1f;
            return v;
        }
    }

    /// <summary>
    /// 15b · 被动事件触发门的纯规则（零 Unity）：内置冷却（ICD）+ 掷点，宿主 <c>PassiveRuntime</c> 只做采集与状态写入。
    /// 时间以「调用方传入的秒数」为准（宿主传 <c>Time.time</c>，测试可注入任意时间轴），保证 ICD 计时可在 xUnit 确定性验证。
    /// </summary>
    public static class PassiveEventGateRules
    {
        /// <summary>可消费 icd 的事件触发器全集（单一真源：资格校验与 wire 清单都从这里推导）。</summary>
        private static readonly PassiveTrigger[] IcdEligibleTriggers = new[]
        {
            PassiveTrigger.Backstab, PassiveTrigger.OnHit, PassiveTrigger.OnHitTaken,
            PassiveTrigger.OnKill, PassiveTrigger.OnBlock, PassiveTrigger.OnDodge
        };

        /// <summary>该触发器是否属于「离散事件触发」、消费 icd（状态型条件触发不消费）。</summary>
        public static bool SupportsIcd(PassiveTrigger trigger)
        {
            for (int i = 0; i < IcdEligibleTriggers.Length; i++)
            {
                if (IcdEligibleTriggers[i] == trigger) return true;
            }
            return false;
        }

        /// <summary>icd 资格触发器线名单（人话/报错文案用，与 <see cref="SupportsIcd"/> 同一张表推导）。</summary>
        public static string IcdEligibleTriggerWireList
        {
            get
            {
                var names = new List<string>();
                for (int i = 0; i < IcdEligibleTriggers.Length; i++) names.Add(SkillV2Enums.ToWire(IcdEligibleTriggers[i]));
                return string.Join(", ", names);
            }
        }

        /// <summary>
        /// 事件触发行声明的 ICD（秒）：取该触发器所有行的**最大声明值**（多行同触发以最长冷却为准，保守不重叠）；
        /// 全部未声明 → 0 = 旧行为「每触发独立」。非离散事件触发器（<see cref="SupportsIcd"/> = false）一律 0：
        /// 与解析侧拒收同口径的防御校验，运行时构造绕过解析也不静默消费（15b 微补轮 M4）。
        /// </summary>
        public static float ResolveEventIcd(IReadOnlyList<PassiveSkillEntry> entries, PassiveTrigger trigger)
        {
            if (!SupportsIcd(trigger)) return 0f;
            float icd = 0f;
            if (entries == null) return 0f;
            for (int i = 0; i < entries.Count; i++)
            {
                var e = entries[i];
                if (e == null || e.Row == null || e.Row.Trigger != trigger) continue;
                float v = e.Row.Condition != null ? e.Row.Condition.GetFloat(SkillParamRules.IcdKey, 0f) : 0f;
                if (v > icd) icd = v;
            }
            return icd;
        }

        /// <summary>
        /// ICD 纯判定：<c>icd &lt;= 0</c>（缺省 = 旧行为无冷却）恒放行；否则距上次**成功触发**至少 <c>icd</c> 秒才放行
        /// （边界 <c>now == lastTriggerAt + icd</c> 放行，与其它定时器「到点即过」口径一致）。
        /// </summary>
        public static bool IsIcdElapsed(float now, float lastTriggerAt, float icd)
        {
            if (icd <= 0f) return true;
            return now >= lastTriggerAt + icd;
        }

        /// <summary>
        /// 掷点纯判定（<c>roll01 ∈ [0,1)</c>）：与宿主旧 <c>RollChance</c> 同口径——
        /// <c>chancePct &gt;= 99.99</c> 恒真、<c>&lt;= 0</c> 恒假，其余 <c>roll01 * 100 &lt; chancePct</c>。
        /// 阈值语义收口到本纯函数后，概率确定性可在 xUnit 用固定 roll01 种子锁定。
        /// </summary>
        public static bool RollPasses(float chancePct, float roll01)
        {
            if (chancePct >= 99.99f) return true;
            if (chancePct <= 0f) return false;
            return roll01 * 100f < chancePct;
        }
    }

}
