using System;

namespace DouluoDalu
{
    // ADR-0007 四大武魂流派：进攻器武魂 / 防御与辅助器武魂 / 兽武魂 / Boss 武魂
    //
    // 分类口径（ID 是唯一权威，category 仅在 ID 缺失时兜底）：
    //   W01~W06 单手近战 · W07 弓 · W08 弩 · W10 法杖 · W19~W21 双手重武   -> 进攻
    //   W11~W13 护甲 · W18 盾                                        -> 防御
    //   W15~W17 采集/工匠器具 · W22 灵肴鼎                             -> 辅助
    //   B01~B28                                                      -> 兽
    //   S01~S08                                                      -> Boss
    public enum WuhunArchetype
    {
        OffenseMelee,
        OffenseTwoHanded,
        OffenseBow,
        OffenseCrossbow,
        OffenseStaff,
        DefenseArmor,
        DefenseShield,
        SupportTool,
        SupportFood,
        Beast,
        Boss
    }

    // 武魂真身（70 级）的属性增益（旧结构体兼容）：M5-06 起按三分类口径，
    // 器/兽/Boss 保留基础增伤 +60%，辅助=0；兽/Boss 另加生命上限 +50%。
    // 完整键集/武器因子/Parry/aura 的唯一数值真源在 TrueBodyRules，本结构体仅保留四字段旧消费面。
    public readonly struct TrueBodyBonus
    {
        public readonly float DamagePct;
        public readonly float MaxHpPct;
        public readonly float ArmorFlat;
        public readonly float ResistPct;

        public TrueBodyBonus(float damagePct, float maxHpPct, float armorFlat, float resistPct)
        {
            DamagePct = damagePct;
            MaxHpPct = maxHpPct;
            ArmorFlat = armorFlat;
            ResistPct = resistPct;
        }
    }

    // M8 点数池波（2026-12-01 尘拍板）：工单 07 的「五档常量表」（40/30/18/25…）已整体下线，
    // 开武魂/附体加值改由 Core/SoulGrowthRules 的**点数池**统一产出（结构体 ArchetypeVitalBonus 随之退役，
    // 由 SoulGrowthBonus 取代：11 维（10 账本维 + 弹反维）+ 池/模板/等级诊断元信息）。本类只保留「器武魂侧源键 / 显示名 / 出口薄壳」。

    // 流派数值规则的唯一出处（零 Unity / BepInEx 依赖，可离线单测）
    public static class ArchetypeRules
    {
        public const string CategoryWeapon = "weapon";
        public const string CategoryBeast = "beast";
        public const string CategoryBoss = "boss";

        // 器武魂开武魂加值的账本源前缀与派生源键（全部落在 form:weapon: 前缀内，撤销路径按前缀整体清）。
        // 严禁与 form:beast: / form:claws: / form:truebody: 互踩；回速条目统一带 _pct 后缀。
        // 点数池波新增：spirit_max / armor / hp（定值 MaxHpFlat）/ block / dmg；旧 hp_max 键改名 hp 并换定值通道。
        public const string WeaponSourcePrefix = "form:weapon:";
        public const string WeaponSourceStaminaMax = "form:weapon:stamina_max";
        public const string WeaponSourceStaminaRegen = "form:weapon:stamina_regen";
        public const string WeaponSourceHp = "form:weapon:hp";
        public const string WeaponSourceHpRegen = "form:weapon:hp_regen_pct";
        public const string WeaponSourceSpiritMax = "form:weapon:spirit_max";
        public const string WeaponSourceSpiritRegen = "form:weapon:spirit_regen_pct";
        public const string WeaponSourceArmor = "form:weapon:armor";
        public const string WeaponSourceBlock = "form:weapon:block";
        // m8-flatmitigation（2026-12-02 尘拍板）：固定减伤维的账本源键（甲类 W11-W13 与 W18 两套盾模板用）。
        // 语义 = 每次受击**先于抗性/护甲/格挡**抵扣的「伤害点数」，由
        // CombatPipeline.ApplyDefenseMitigationBeforeShield 的步骤 1 消费（与格挡维的 `v/(v+1000)` 是两个乘区）。
        public const string WeaponSourceDamageTakenFlat = "form:weapon:dmg_taken_flat";
        // 预留（本波无消费者）：当前 6 个器武魂模板**无一**包含伤害维（定稿表如此：伤/血/甲都归兽与 Boss），
        // WriteSpecs 因此不会下发本键。保留常量是为了将来若给某个器模板加 DamagePct 时有现成口径，
        // 并有测试（NoWeaponTemplateUsesDamageDim_SoTheKeyStaysReserved）提醒：一旦真的用上就把这条注释改成正式说明。
        public const string WeaponSourceDamage = "form:weapon:dmg";

        // 魂环年份倍率：每 10 倍年份 +15%，总加成封顶 +60%（百年 ×1.15 … 十万年 ×1.60）
        public const float DefaultYearStepPct = 15f;
        public const float DefaultYearMaxPct = 60f;

        // 环系数（2026-12-07 方案定案 #7 / random-ring-tune-spec-draft-2026-12-07.md）：
        // 技能**伤害**按魂环年份缩放，第 9 环 150 万年 = 1.0 满档，第 1 环十年 = 0.2 地板。
        // 与 RingYearMultiplier（1.0~1.6）刻意分离：后者继续供效果块/被动/灵肴/召唤质量层沿用。
        public const float RingCoefficientMin = 0.2f;
        public const float RingCoefficientMax = 1.0f;
        public const float RingCoefficientFullYear = 1500000f;

        // 武魂真身基础增伤（器/兽/Boss=60，辅助=0）；唯一数值真源见 TrueBodyRules.BaseDamagePct。
        public const float TrueBodyDamagePct = TrueBodyRules.BaseDamagePct;

        // 护盾与抗性的流派专属上限
        public const float StaffShieldMaxCapPct = 130f;
        public const float DefenseShieldMaxCapPct = 110f;
        public const float DefenseResistCapBonusPct = 10f;

        // 法杖自身施放的护盾技效用加成
        public const float StaffSelfShieldUtilityMultiplier = 1.35f;

        // W18 盾的格挡值：20 + 0.6×等级 + 5×已吸环数
        public const float ShieldBlockBase = 20f;
        public const float ShieldBlockPerLevel = 0.6f;
        public const float ShieldBlockPerRing = 5f;

        public static WuhunArchetype Classify(string soulId, string category)
        {
            string id = (soulId ?? string.Empty).Trim();
            switch (id)
            {
                case "W01": case "W02": case "W03": case "W04": case "W05": case "W06":
                    return WuhunArchetype.OffenseMelee;
                case "W07": return WuhunArchetype.OffenseBow;
                case "W08": return WuhunArchetype.OffenseCrossbow;
                case "W10": return WuhunArchetype.OffenseStaff;
                case "W11": case "W12": case "W13": return WuhunArchetype.DefenseArmor;
                case "W15": case "W16": case "W17": return WuhunArchetype.SupportTool;
                case "W18": return WuhunArchetype.DefenseShield;
                case "W19": case "W20": case "W21": return WuhunArchetype.OffenseTwoHanded;
                case "W22": return WuhunArchetype.SupportFood;
            }

            if (IsBossCategory(category) || id.StartsWith("S0", StringComparison.Ordinal)) return WuhunArchetype.Boss;
            if (IsBeastCategory(category) || id.StartsWith("B", StringComparison.Ordinal)) return WuhunArchetype.Beast;

            // 未知器武魂一律按单手近战基线处理：系数 1.00，不额外加减伤害
            return WuhunArchetype.OffenseMelee;
        }

        public static bool IsOffense(WuhunArchetype archetype)
        {
            switch (archetype)
            {
                case WuhunArchetype.OffenseMelee:
                case WuhunArchetype.OffenseTwoHanded:
                case WuhunArchetype.OffenseBow:
                case WuhunArchetype.OffenseCrossbow:
                case WuhunArchetype.OffenseStaff:
                    return true;
                default:
                    return false;
            }
        }

        public static bool IsDefenseOrSupport(WuhunArchetype archetype)
        {
            switch (archetype)
            {
                case WuhunArchetype.DefenseArmor:
                case WuhunArchetype.DefenseShield:
                case WuhunArchetype.SupportTool:
                case WuhunArchetype.SupportFood:
                    return true;
                default:
                    return false;
            }
        }

        // 器武魂档（9 档，尘 2026-12-01 拍板 A 扩档）：全部攻击档（单手/双手/弓/弩/法杖）
        // + 防御两档（护甲/盾）+ 辅助两档（工具 SupportTool / 食物 SupportFood）。
        // 兽/Boss 两档明确排除——「器武魂」= 手持实体（武器/防具/工具/食器）的武魂。
        // 即：Codex 枚举 11 档中，「非兽/Boss」的 9 档全为器档；扩档后实现上恰等于
        // `IsOffense(a) || IsDefenseOrSupport(a)`，但**保留显式分项写法**：将来若新增一个既非攻击也非防/辅的档，
        // 这里会静默为 false（保守：宁可不少放大也不错放大），而不是被 || 自动吸进器档。
        // 这是「器档」唯一判定真源（BeastScaleRules.IsVesselArchetype 与真身光膜/体型倍率同转调它），
        // 禁在其它文件再写一份 switch 枚举。
        // 注意：真身数值机制（光环/增伤/满血）走 TrueBodyRules 的 Classify 直判，**不经本函数**，
        // 因此扩档只影响体型倍率/光膜/文案，不碰团队光环与数值（有测试锁）。
        public static bool IsVessel(WuhunArchetype archetype)
        {
            return IsOffense(archetype)
                || archetype == WuhunArchetype.DefenseArmor
                || archetype == WuhunArchetype.DefenseShield
                || archetype == WuhunArchetype.SupportTool
                || archetype == WuhunArchetype.SupportFood;
        }

        // 主动魂技流派系数：单手/双手基线 1.00、弓 0.75、弩 1.15、法杖 0.85、
        // 防御与辅助统一 0.75、兽爪 0.95、Boss 1.15
        public static float SkillDamageMultiplier(string soulId, string category)
        {
            switch (Classify(soulId, category))
            {
                case WuhunArchetype.OffenseBow: return 0.75f;
                case WuhunArchetype.OffenseCrossbow: return 1.15f;
                case WuhunArchetype.OffenseStaff: return 0.85f;
                case WuhunArchetype.DefenseArmor:
                case WuhunArchetype.DefenseShield:
                case WuhunArchetype.SupportTool:
                case WuhunArchetype.SupportFood:
                    return 0.75f;
                case WuhunArchetype.Beast: return 0.95f;
                case WuhunArchetype.Boss: return 1.15f;
                default: return 1.00f;
            }
        }

        // 器武魂普通动作/面板系数：wuhun.csv 里仍是 1.00 的那批武魂由运行时补入。
        // 双手 W19~W21 的 1.35 / 1.25 已经写进 wuhun.csv，这里必须返回 1.00 避免重复乘。
        public static float WeaponActionMultiplier(string soulId, string category)
        {
            switch (Classify(soulId, category))
            {
                case WuhunArchetype.OffenseBow: return 0.75f;
                case WuhunArchetype.OffenseCrossbow: return 1.15f;
                case WuhunArchetype.OffenseStaff: return 0.85f;
                case WuhunArchetype.DefenseArmor:
                case WuhunArchetype.DefenseShield:
                case WuhunArchetype.SupportTool:
                case WuhunArchetype.SupportFood:
                    return 0.75f;
                default: return 1.00f;
            }
        }

        // 魂环年份倍率：tiers = log10(year / 10)，每 tier +stepPct%，总加成封顶 maxPct%
        public static float RingYearMultiplier(float year, float stepPct = DefaultYearStepPct, float maxPct = DefaultYearMaxPct)
        {
            if (float.IsNaN(year) || year <= 10f) return 1f;

            float step = float.IsNaN(stepPct) ? DefaultYearStepPct : Math.Max(0f, stepPct);
            float cap = float.IsNaN(maxPct) ? DefaultYearMaxPct : Math.Max(0f, maxPct);
            float tiers = MathF.Log10(year / 10f);
            float pct = Math.Clamp(tiers * step, 0f, cap);
            return 1f + pct / 100f;
        }

        /// <summary>环系数（2026-12-07 方案定案 #7）：技能伤害按魂环年份缩放，第 9 环 150 万年 = 1.0 满档。
        /// 与 <see cref="RingYearMultiplier"/>（1.0~1.6，效果块/被动/灵肴沿用）刻意分离，本函数只供技能伤害使用。</summary>
        public static float RingYearCoefficient(float year)
        {
            if (float.IsNaN(year) || year <= 10f) return RingCoefficientMin;
            double denom = Math.Log10(RingCoefficientFullYear / 10f);
            double tiers = Math.Log10(year / 10f);
            double v = tiers / denom;
            if (double.IsNaN(v) || double.IsInfinity(v)) return RingCoefficientMin;
            float f = (float)v;
            if (f < RingCoefficientMin) return RingCoefficientMin;
            if (f > RingCoefficientMax) return RingCoefficientMax;
            return f;
        }

        // ShieldHP 累计吸收上限占最大生命百分比：法杖 130%、防御/辅助 110%、其余走配置默认（80%）
        public static float ShieldMaxCapPct(string soulId, float defaultCapPct = 80f)
        {
            switch (Classify(soulId, null))
            {
                case WuhunArchetype.OffenseStaff: return StaffShieldMaxCapPct;
                case WuhunArchetype.DefenseArmor:
                case WuhunArchetype.DefenseShield:
                case WuhunArchetype.SupportTool:
                case WuhunArchetype.SupportFood:
                    return DefenseShieldMaxCapPct;
                default: return defaultCapPct;
            }
        }

        // 法杖自身施放护盾技的效用放大（普通武魂 1.0）
        public static float SelfShieldUtilityMultiplier(string soulId)
        {
            return Classify(soulId, null) == WuhunArchetype.OffenseStaff
                ? StaffSelfShieldUtilityMultiplier
                : 1.0f;
        }

        // 单系抗性上限：W11~W13 与 W18 在配置默认值（60%）之上再突破 +10%（达 70%）
        public static float ResistCapPct(string soulId, float defaultCapPct = 60f)
        {
            switch (Classify(soulId, null))
            {
                case WuhunArchetype.DefenseArmor:
                case WuhunArchetype.DefenseShield:
                    return defaultCapPct + DefenseResistCapBonusPct;
                default: return defaultCapPct;
            }
        }

        // W18 盾的格挡值：20 + 0.6×等级 + 5×已吸环数（负值按 0 处理）
        public static float ShieldBlockPower(int level, int ringsAbsorbed)
        {
            return ShieldBlockBase
                + ShieldBlockPerLevel * Math.Max(0, level)
                + ShieldBlockPerRing * Math.Max(0, ringsAbsorbed);
        }

        // 武魂真身（70 级）：按三分类口径（器/兽/Boss 保留基础增伤，辅助=0；兽/Boss 另加生命上限）。
        // 数值委托 TrueBodyRules（唯一真源），本方法仅保留旧 TrueBodyBonus 结构体四字段消费面。
        public static TrueBodyBonus TrueBodyBonus(string soulId, string category)
        {
            return new TrueBodyBonus(
                TrueBodyRules.BaseDamagePctFor(soulId, category),
                TrueBodyRules.BaseMaxHpPctFor(soulId, category),
                0f,
                0f);
        }

        // M8 点数池波：开武魂/附体加值的唯一数值出口（零 Unity / BepInEx 依赖，可离线单测）。
        // 数字一律来自 Core/SoulGrowthRules（池 × 归一化比例 × 兑换率），宿主禁止散写实数。
        // 器与兽/Boss 共用此出口：BeastFormRules.BonusFor 转调本方法取生命/护甲/伤害（跨表单源锁）。
        public static SoulGrowthBonus VitalBonusFor(string soulId, string category, int level, SoulGrowthConfig config)
        {
            return SoulGrowthRules.Compute(soulId, category, level, SoulGrowthRules.UnknownTierIndex, config);
        }

        // 带底座的重载：盾（W18）的模板随**当前底座**分流（弹反底座 5:2:2:3 / 无弹反底座 5:4:2:2）。
        // 宿主必须传 SoulModels.EffectiveTier(soul)（底座 = 觉醒随机定死，不随等级变）；
        // 漏传 ⇒ 落到 UnknownTierIndex = 无弹反老口径（保守：少给弹反，不会少给其他维）。
        public static SoulGrowthBonus VitalBonusFor(string soulId, string category, int level, int tierIndex, SoulGrowthConfig config)
        {
            return SoulGrowthRules.Compute(soulId, category, level, tierIndex, config);
        }

        // ---------- 器武魂侧写入口径（维度 → 账本 StatusStat / 源键 / 显示名）----------

        // 器武魂维度 → 源键（全部在 form:weapon: 前缀内；未知维度返回前缀本身，宿主按 v<=0 跳过写入）
        public static string WeaponSourceKeyFor(SoulGrowthDim dim)
        {
            switch (dim)
            {
                case SoulGrowthDim.Hp: return WeaponSourceHp;
                case SoulGrowthDim.StaminaMax: return WeaponSourceStaminaMax;
                case SoulGrowthDim.SpiritMax: return WeaponSourceSpiritMax;
                case SoulGrowthDim.Armor: return WeaponSourceArmor;
                case SoulGrowthDim.DamagePct: return WeaponSourceDamage;   // 预留：器模板目前无一含伤害维（见常量注释）
                case SoulGrowthDim.BlockValue: return WeaponSourceBlock;
                case SoulGrowthDim.StaminaRegen: return WeaponSourceStaminaRegen;
                case SoulGrowthDim.SpiritRegen: return WeaponSourceSpiritRegen;
                case SoulGrowthDim.HpRegen: return WeaponSourceHpRegen;
                // 固定减伤维（m8-flatmitigation）：**进账本**（与弹反维相反），受击管道步骤 1 消费。
                case SoulGrowthDim.DamageTakenFlat: return WeaponSourceDamageTakenFlat;
                // 弹反维走**武器字段通道**（直接写 m_timedBlockBonus），不进账本 ⇒ **没有源键**。
                // 这里故意返回空串（fail-loud）：ApplyBonusToLedger 的前缀校验对空键直接 return -1
                // ⇒ 万一将来有人把它接回账本（WriteSpecs 剔除被绕过），是整次拒写 + 日志报错，
                // 不会静默写出「前缀本体」这种脏条目。
                case SoulGrowthDim.Parry: return "";
                default: return WeaponSourcePrefix;
            }
        }

        // 器武魂维度 → HUD/日志显示名（十一维各一条，测试锁「无缺失、无重复」；弹反维无 HUD 条目，仅模板诊断用）
        public static string WeaponDisplayNameFor(SoulGrowthDim dim)
        {
            switch (dim)
            {
                case SoulGrowthDim.Hp: return "开武魂·生命上限";
                case SoulGrowthDim.StaminaMax: return "开武魂·体力上限";
                case SoulGrowthDim.SpiritMax: return "开武魂·魂力上限";
                case SoulGrowthDim.Armor: return "开武魂·护甲";
                case SoulGrowthDim.DamagePct: return "开武魂·伤害";
                case SoulGrowthDim.BlockValue: return "开武魂·格挡";
                case SoulGrowthDim.StaminaRegen: return "开武魂·体力回复";
                case SoulGrowthDim.SpiritRegen: return "开武魂·魂力回复";
                case SoulGrowthDim.HpRegen: return "开武魂·生命回复";
                // 固定减伤维：进账本 ⇒ 会在状态格多一格「固减18」（≤四字格宽）
                case SoulGrowthDim.DamageTakenFlat: return "开武魂·固定减伤";
                // 弹反维仅弹反底座盾使用；不进账本（无 HUD 条目），此名仅供模板诊断日志。
                case SoulGrowthDim.Parry: return "开武魂·弹反";
                default: return "开武魂";
            }
        }

        private static bool IsBeastCategory(string category)
        {
            return string.Equals((category ?? string.Empty).Trim(), CategoryBeast, StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsBossCategory(string category)
        {
            return string.Equals((category ?? string.Empty).Trim(), CategoryBoss, StringComparison.OrdinalIgnoreCase);
        }
    }
}
