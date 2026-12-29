using System;
using System.Collections.Generic;
using System.Globalization;

namespace DouluoDalu
{
    // ============================================================================================
    // r32：图标注册表（Core 纯数据，零 Unity）
    //
    // 目的：把「buff / 状态效果 → 图标」从 switch 硬编码改成一张表，新增 buff 不再改四处代码。
    //
    // 【新增一个 buff 的最小步骤】
    //   ① 已存在的形状（18 种之一）⇒ 只在 All 表里加一行（第 6 参 PngKey = Data/Icons/<key>.png 白剪影键，
    //      HUD 状态格优先播 PNG；空/缺图回退旧程序化图）：
    //        new IconEntry("新buff的 key", GridIconKind.Armor, 0xA0B8E0FF, "护甲", GridBorderKind.BuffGold, "buff_armor")
    //      —— key 用 **buff id / SE 的 prefab 名**（属性键用 StatusStat 的枚举名，如 "ArmorPct"）。
    //   ② 需要全新形状 ⇒ 先在本文件加枚举值（GridIconKind）+ 一行 tint，
    //      再去 DouluoHud.GridIconPainter.Hit(...) 加一个 case 画它的白色剪影（颜色由 tint 乘上去）。
    //   ③ 只有在「新 buff 属于新的一类边框语义」时才需要碰 GridBorderKind（极少）。
    //
    // 兜底：属性键未登记 ⇒ Unknown 问号（银色）；SE 未登记但以 SE_Dd 开头 ⇒ Unknown（我们自己的 SE，
    //       宁可显示问号也不静默消失）；原版 SE（Rested/Wet 等）仍过滤掉，不显示。
    // ============================================================================================

    /// <summary>一条图标登记：key → 形状 + 主色 + 短标签 + 边框语义（纯数据）。</summary>
    public sealed class IconEntry
    {
        /// <summary>buff id / SE 的 prefab 名 / StatusStat 枚举名。</summary>
        public readonly string Key;
        public readonly GridIconKind Kind;

        /// <summary>主色（0xRRGGBBAA；Core 不认识 UnityEngine.Color，宿主自行转换）。</summary>
        public readonly uint TintRgba;

        /// <summary>格下短标签（≤5 字；2026-12-16 状态格标签去 +/- 并给百分比属性补 %，上限 4→5）。</summary>
        public readonly string Label;

        /// <summary>边框语义（仅 SE 格使用；属性格的边框仍由「永久/限时」决定）。</summary>
        public readonly GridBorderKind Border;

        /// <summary>
        /// 状态格白剪影 PNG 键（`Data/Icons/&lt;PngKey&gt;.png`，128×128 白剪影透明底）。
        /// 空串/未登记 ⇒ HUD 回退旧程序化 `GridIconPainter` 图 + 旧 tint（朋友端缺包不崩）。
        /// </summary>
        public readonly string PngKey;

        public IconEntry(string key, GridIconKind kind, uint tintRgba, string label, GridBorderKind border, string pngKey = null)
        {
            Key = key ?? "";
            Kind = kind;
            TintRgba = tintRgba;
            Label = label ?? "";
            Border = border;
            PngKey = pngKey ?? "";
        }
    }

    /// <summary>
    /// r32：图标注册表（数据驱动）。查询接口三条：<see cref="TryGetStat"/> / <see cref="StatOrUnknown"/> /
    /// <see cref="TryGetStatusEffect"/>；<see cref="TintOf"/> 给 UGUI 侧取主色。
    /// </summary>
    public static class IconRegistry
    {
        /// <summary>属性键（StatusStat.ToString()）→ 条目。未登记的状态属性走 Unknown 兜底。</summary>
        private static readonly Dictionary<string, IconEntry> StatTable =
            new Dictionary<string, IconEntry>(StringComparer.Ordinal)
            {
                // ---- 伤害 / 暴击 / 速度 ----
                { "DamagePct", new IconEntry("DamagePct", GridIconKind.Dmg, 0xF24C47FF, "攻", GridBorderKind.BuffGold, "buff_damage") },
                { "CritChancePct", new IconEntry("CritChancePct", GridIconKind.Crit, 0xFFD940FF, "暴", GridBorderKind.BuffGold, "buff_crit_chance") },
                { "CritDamagePct", new IconEntry("CritDamagePct", GridIconKind.CritDmg, 0xFF8033FF, "暴伤", GridBorderKind.BuffGold, "buff_crit_damage") },
                { "AttackSpeedPct", new IconEntry("AttackSpeedPct", GridIconKind.AtkSpeed, 0xFFE04DFF, "速", GridBorderKind.BuffGold, "buff_attack_speed") },
                { "NextAttackPct", new IconEntry("NextAttackPct", GridIconKind.AtkSpeed, 0xFFE04DFF, "强击", GridBorderKind.BuffGold, "buff_next_attack") },

                // ---- 防御五件 ----
                { "ArmorPct", new IconEntry("ArmorPct", GridIconKind.Armor, 0xCCD4E0FF, "防", GridBorderKind.BuffGold, "buff_armor") },
                { "ArmorFlat", new IconEntry("ArmorFlat", GridIconKind.Armor, 0xCCD4E0FF, "防", GridBorderKind.BuffGold, "buff_armor") },
                { "BlockValueFlat", new IconEntry("BlockValueFlat", GridIconKind.Block, 0x669EFFFF, "挡", GridBorderKind.BuffGold, "buff_block_value") },
                { "BlockReducePct", new IconEntry("BlockReducePct", GridIconKind.Block, 0x669EFFFF, "挡减", GridBorderKind.BuffGold, "buff_block_reduce") },
                { "PhysResPct", new IconEntry("PhysResPct", GridIconKind.PhysRes, 0xB3ADA3FF, "物", GridBorderKind.BuffGold, "buff_phys_res") },
                { "ElemResPct", new IconEntry("ElemResPct", GridIconKind.ElemRes, 0x9E8CFFFF, "元", GridBorderKind.BuffGold, "buff_elem_res") },
                { "ResAllPct", new IconEntry("ResAllPct", GridIconKind.ResAll, 0xFAD159FF, "抗", GridBorderKind.BuffGold, "buff_all_res") },
                { "FireResPct", new IconEntry("FireResPct", GridIconKind.ElemRes, 0x9E8CFFFF, "火抗", GridBorderKind.BuffGold, "buff_fire_res") },
                { "FrostResPct", new IconEntry("FrostResPct", GridIconKind.ElemRes, 0x9E8CFFFF, "冰抗", GridBorderKind.BuffGold, "buff_frost_res") },
                { "LightningResPct", new IconEntry("LightningResPct", GridIconKind.ElemRes, 0x9E8CFFFF, "雷抗", GridBorderKind.BuffGold, "buff_lightning_res") },
                { "PoisonResPct", new IconEntry("PoisonResPct", GridIconKind.ElemRes, 0x9E8CFFFF, "毒抗", GridBorderKind.BuffGold, "buff_poison_res") },
                { "ShieldHP", new IconEntry("ShieldHP", GridIconKind.Shield, 0xFFFFFFFF, "护", GridBorderKind.BuffGold, "buff_shield_hp") },
                { "DamageTakenPct", new IconEntry("DamageTakenPct", GridIconKind.Shield, 0xFFFFFFFF, "减伤", GridBorderKind.BuffGold, "buff_damage_taken") },
                { "ReflectPct", new IconEntry("ReflectPct", GridIconKind.Shield, 0xFFFFFFFF, "反伤", GridBorderKind.BuffGold, "buff_reflect") },

                // ---- 生存 / 恢复 ----
                { "MaxHpPct", new IconEntry("MaxHpPct", GridIconKind.Heart, 0xFFFFFFFF, "生命", GridBorderKind.BuffGold, "buff_max_hp") },
                { "MaxHpFlat", new IconEntry("MaxHpFlat", GridIconKind.Heart, 0xFFFFFFFF, "生命", GridBorderKind.BuffGold, "buff_max_hp") },
                { "HpRegen", new IconEntry("HpRegen", GridIconKind.Heart, 0xFFFFFFFF, "回血", GridBorderKind.BuffGold, "buff_hp_regen") },
                { "HpRegenPct", new IconEntry("HpRegenPct", GridIconKind.Heart, 0xFFFFFFFF, "回血", GridBorderKind.BuffGold, "buff_hp_regen") },
                { "LifestealPct", new IconEntry("LifestealPct", GridIconKind.Lifesteal, 0xC71F2EFF, "吸", GridBorderKind.BuffGold, "buff_lifesteal") },

                // ---- 冷却 / 消耗 ----
                { "CooldownPct", new IconEntry("CooldownPct", GridIconKind.Cdr, 0x66D9E6FF, "CD", GridBorderKind.BuffGold, "buff_cooldown") },
                { "StaminaCostPct", new IconEntry("StaminaCostPct", GridIconKind.Clock, 0xFFFFFFFF, "体耗", GridBorderKind.BuffGold, "buff_stamina_cost") },
                { "AttackStaminaCostPct", new IconEntry("AttackStaminaCostPct", GridIconKind.Clock, 0xFFFFFFFF, "体耗", GridBorderKind.BuffGold, "buff_stamina_cost") },
                { "SpiritCostPct", new IconEntry("SpiritCostPct", GridIconKind.Clock, 0xFFFFFFFF, "魂耗", GridBorderKind.BuffGold, "buff_spirit_cost") },
                { "StaggerPct", new IconEntry("StaggerPct", GridIconKind.Clock, 0xFFFFFFFF, "硬直", GridBorderKind.BuffGold, "buff_stagger") },

                // ---- 位移 / 负重 ----
                { "MoveSpeedPct", new IconEntry("MoveSpeedPct", GridIconKind.Move, 0x73E673FF, "移", GridBorderKind.BuffGold, "buff_move_speed") },
                { "SwimSpeedPct", new IconEntry("SwimSpeedPct", GridIconKind.Move, 0x73E673FF, "游", GridBorderKind.BuffGold, "buff_swim_speed") },
                { "CarryWeight", new IconEntry("CarryWeight", GridIconKind.Link, 0xFFFFFFFF, "负重", GridBorderKind.BuffGold, "buff_carry_weight") },
                { "OreWeightPct", new IconEntry("OreWeightPct", GridIconKind.Link, 0xFFFFFFFF, "矿重", GridBorderKind.BuffGold, "buff_ore_weight") },
                { "KnockbackPct", new IconEntry("KnockbackPct", GridIconKind.Link, 0xFFFFFFFF, "击退", GridBorderKind.BuffGold, "buff_knockback") },
                { "KnockbackImmune", new IconEntry("KnockbackImmune", GridIconKind.Link, 0xFFFFFFFF, "霸体", GridBorderKind.BuffGold, "buff_knockback_immune") },
                { "FallDmgReducePct", new IconEntry("FallDmgReducePct", GridIconKind.Link, 0xFFFFFFFF, "坠减", GridBorderKind.BuffGold, "buff_fall_reduce") },
                { "BuildCostScalePct", new IconEntry("BuildCostScalePct", GridIconKind.Link, 0xFFFFFFFF, "建造", GridBorderKind.BuffGold, "buff_build_cost") },

                // ---- 护印 ----
                { "DeathWard", new IconEntry("DeathWard", GridIconKind.Seal, 0xFFFFFFFF, "护印", GridBorderKind.BuffGold, "buff_death_ward") },
                { "HitImmune", new IconEntry("HitImmune", GridIconKind.Seal, 0xFFFFFFFF, "免伤", GridBorderKind.BuffGold, "buff_hit_immune") },

                // ---- 资源 ----
                { "SpiritMaxFlat", new IconEntry("SpiritMaxFlat", GridIconKind.Star, 0xFFFFFFFF, "魂力", GridBorderKind.BuffGold, "buff_spirit_max") },
                { "SpiritRegen", new IconEntry("SpiritRegen", GridIconKind.Star, 0xFFFFFFFF, "魂回", GridBorderKind.BuffGold, "buff_spirit_regen") },
                { "SpiritRegenPct", new IconEntry("SpiritRegenPct", GridIconKind.Star, 0xFFFFFFFF, "魂回", GridBorderKind.BuffGold, "buff_spirit_regen") },
                { "StaminaMax", new IconEntry("StaminaMax", GridIconKind.Star, 0xFFFFFFFF, "体力", GridBorderKind.BuffGold, "buff_stamina_max") },
                { "StaminaRegen", new IconEntry("StaminaRegen", GridIconKind.Star, 0xFFFFFFFF, "体回", GridBorderKind.BuffGold, "buff_stamina_regen") },
                { "AffinityGainPct", new IconEntry("AffinityGainPct", GridIconKind.Star, 0xFFFFFFFF, "契合", GridBorderKind.BuffGold, "buff_affinity_gain") },

                // ---- r32 补齐：状态枚举里其它既有成员，保持与改表前「同族图标」一致（行为零变化） ----
                { "Parry", new IconEntry("Parry", GridIconKind.Sword, 0xFFFFFFFF, "招架", GridBorderKind.BuffGold, "buff_parry") },
                { "CounterAttack", new IconEntry("CounterAttack", GridIconKind.Sword, 0xFFFFFFFF, "反击", GridBorderKind.BuffGold, "buff_counter") },
                { "DamageTakenFlat", new IconEntry("DamageTakenFlat", GridIconKind.Shield, 0xFFFFFFFF, "减伤", GridBorderKind.BuffGold, "buff_damage_taken") },
                { "LifeShieldPct", new IconEntry("LifeShieldPct", GridIconKind.Shield, 0xFFFFFFFF, "护盾", GridBorderKind.BuffGold, "buff_life_shield") },
                { "AttackIntervalPct", new IconEntry("AttackIntervalPct", GridIconKind.AtkSpeed, 0xFFE04DFF, "间隔", GridBorderKind.BuffGold, "buff_attack_interval") },
                { "BlockStun", new IconEntry("BlockStun", GridIconKind.Clock, 0xFFFFFFFF, "硬直", GridBorderKind.BuffGold, "buff_block_stun") },
                { "DamageConvertPct", new IconEntry("DamageConvertPct", GridIconKind.Star, 0xFFFFFFFF, "转换", GridBorderKind.BuffGold, "buff_damage_convert") },
                { "DamageConvertType", new IconEntry("DamageConvertType", GridIconKind.Star, 0xFFFFFFFF, "转属", GridBorderKind.BuffGold, "buff_damage_convert") },
                { "StaminaRegenFlat", new IconEntry("StaminaRegenFlat", GridIconKind.Star, 0xFFFFFFFF, "体补", GridBorderKind.BuffGold, "buff_stamina_regen") },
            };

        /// <summary>状态效果（SE prefab 名）→ 条目。白名单：不在表里的原版 SE 一律不显示。</summary>
        private static readonly Dictionary<string, IconEntry> StatusEffectTable =
            new Dictionary<string, IconEntry>(StringComparer.Ordinal)
            {
                { "SE_DdSelfSpeed", new IconEntry("SE_DdSelfSpeed", GridIconKind.SelfSpeed, 0x80F280FF, "加速", GridBorderKind.BuffGreen, "se_self_speed") },
                { "SE_DdSlow", new IconEntry("SE_DdSlow", GridIconKind.Slow, 0x7399F2FF, "减速", GridBorderKind.DebuffPurple, "se_slow") },
                { "SE_DdSwordField", new IconEntry("SE_DdSwordField", GridIconKind.SwordField, 0xD9E0F2FF, "剑域", GridBorderKind.DebuffPurple, "se_sword_field") },
                { "SE_DdDebuff", new IconEntry("SE_DdDebuff", GridIconKind.Debuff, 0xB86BF5FF, "减益", GridBorderKind.DebuffRed, "se_debuff") },
                { "SE_DdFood", new IconEntry("SE_DdFood", GridIconKind.Food, 0xFACC59FF, "食物", GridBorderKind.BuffGreen, "se_food") },
                { "SE_DdFood_Elixir", new IconEntry("SE_DdFood_Elixir", GridIconKind.Elixir, 0x73E699FF, "药剂", GridBorderKind.BuffGreen, "se_food_elixir") },
            };

        /// <summary>形状 → 主色（UGUI 侧上色用；未登记形状回白色）。</summary>
        private static readonly Dictionary<GridIconKind, uint> KindTints =
            new Dictionary<GridIconKind, uint>
            {
                { GridIconKind.Dmg, 0xF24C47FF },
                { GridIconKind.Crit, 0xFFD940FF },
                { GridIconKind.CritDmg, 0xFF8033FF },
                { GridIconKind.AtkSpeed, 0xFFE04DFF },
                { GridIconKind.Armor, 0xCCD4E0FF },
                { GridIconKind.Block, 0x669EFFFF },
                { GridIconKind.PhysRes, 0xB3ADA3FF },
                { GridIconKind.ElemRes, 0x9E8CFFFF },
                { GridIconKind.ResAll, 0xFAD159FF },
                { GridIconKind.Move, 0x73E673FF },
                { GridIconKind.Lifesteal, 0xC71F2EFF },
                { GridIconKind.Cdr, 0x66D9E6FF },
                { GridIconKind.SelfSpeed, 0x80F280FF },
                { GridIconKind.Slow, 0x7399F2FF },
                { GridIconKind.SwordField, 0xD9E0F2FF },
                { GridIconKind.Debuff, 0xB86BF5FF },
                { GridIconKind.Food, 0xFACC59FF },
                { GridIconKind.Elixir, 0x73E699FF },
                { GridIconKind.Unknown, 0xC8CCD4FF },   // 未登记 buff 的银色问号
            };

        /// <summary>未登记兜底条目（银色问号；边框走临时增益绿，提示「有新东西、未登记」）。</summary>
        public static readonly IconEntry Unknown =
            new IconEntry("?", GridIconKind.Unknown, 0xC8CCD4FF, "未登记", GridBorderKind.BuffGreen);

        /// <summary>属性键是否登记（测试/排障用）。</summary>
        public static bool TryGetStat(string statName, out IconEntry entry)
        {
            entry = null;
            if (string.IsNullOrEmpty(statName)) return false;
            return StatTable.TryGetValue(statName, out entry);
        }

        /// <summary>属性键查表；未登记回落 <see cref="Unknown"/>（不再落到误导性的心/链图标）。</summary>
        public static IconEntry StatOrUnknown(StatusStat stat)
        {
            IconEntry entry;
            if (StatTable.TryGetValue(stat.ToString(), out entry)) return entry;
            return Unknown;
        }

        /// <summary>
        /// 状态效果查表：登记过 ⇒ 命中；未登记但以 <c>SE_Dd</c> 开头 ⇒ Unknown 兜底（我们自己的 SE 不许静默消失）；
        /// 其余（原版 Rested/Wet 等）⇒ false，不显示。
        /// </summary>
        public static bool TryGetStatusEffect(string statusEffectName, out IconEntry entry)
        {
            entry = null;
            string n = statusEffectName ?? "";
            if (n.Length == 0) return false;
            if (StatusEffectTable.TryGetValue(n, out entry)) return true;
            // 前缀家族：SE_DdFood_XXX → 食物族；其它 SE_Dd* → 问号兜底
            if (n.StartsWith("SE_DdFood_", StringComparison.Ordinal))
            {
                entry = new IconEntry(n, GridIconKind.Elixir, 0x73E699FF, "药剂", GridBorderKind.BuffGreen, "se_food_elixir");
                return true;
            }
            if (n.StartsWith("SE_Dd", StringComparison.Ordinal))
            {
                entry = Unknown;
                return true;
            }
            return false;
        }

        /// <summary>
        /// 虚弱机制格 → 白剪影 PNG 键（spec §3.3：眩晕/显形/过热/移锁/脱水 → mech_* 5 键）。
        /// 供 StatusGridFormatter.AppendMechanicCells 的格取图标；未登记机制回空串（HUD 回退旧程序化图）。
        /// </summary>
        public static string MechanicPngKey(WeaknessMechanic mechanic)
        {
            switch (mechanic)
            {
                case WeaknessMechanic.Stun: return "mech_stun";
                case WeaknessMechanic.Reveal: return "mech_reveal";
                case WeaknessMechanic.Overheat: return "mech_overheat";
                case WeaknessMechanic.MoveLock: return "mech_movelock";
                case WeaknessMechanic.WaterStaminaLock: return "mech_dehydrate";
                default: return "";
            }
        }

        /// <summary>形状主色（0xRRGGBBAA；未登记回白色）。</summary>
        public static uint TintOf(GridIconKind kind)
        {
            uint v;
            if (KindTints.TryGetValue(kind, out v)) return v;
            return 0xFFFFFFFFu;
        }
    }
}
