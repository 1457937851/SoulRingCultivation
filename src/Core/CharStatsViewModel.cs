using System;
using System.Collections.Generic;
using System.Globalization;

namespace DouluoDalu
{
    // ================================================================================================
    // M4 工单 04 切片 C：属性页纯核心聚合 ViewModel（Core 层，离线可测）。
    // 纯 netstandard2.1：不引用 UnityEngine / TMPro / BepInEx / Harmony / Jotunn。
    // 职责：
    //   1) 统一把玩家 / SoulState / StatusLedger / CombatDefenseProfiles 的纯数值输入快照
    //      聚合为「头部称号 + 3 簇摘要 + 5 主卡 + 3 次卡 + 4×2 八系抗性卡 + 伤害/防御/其他三组明细」；
    //   2) 全数使用 CultureInfo.InvariantCulture 格式化（杜绝系统区域逗号小数点）；
    //   3) 八系抗性固定复用 CharSheetRules.ResistTable 真源（8 系全列，0.0% / 60% 绝不跳过），
    //      确保 F11 ProbeExportText 文本断言与战斗防御管道口径 100% 一致。
    // ================================================================================================

    public enum CharDetailTab
    {
        Damage = 0,
        Defense = 1,
        Other = 2,
    }

    public sealed class CharHeaderClusterItem
    {
        public string Label { get; set; } = "";
        public string ValueText { get; set; } = "";
    }

    public sealed class CharStatCardItem
    {
        public string Label { get; set; } = "";
        public string ValueText { get; set; } = "";
        public string NoteText { get; set; } = "";
    }

    public sealed class CharResistCardItem
    {
        public string ShortTag { get; set; } = "";
        public string Name { get; set; } = "";
        public float CurrentPct { get; set; }
        public float CapPct { get; set; }
        public string CurrentText { get; set; } = "0.0%";
        public string CapText { get; set; } = " / 60%";

        public string CombinedText
        {
            get { return CurrentText + CapText; }
        }
    }

    public sealed class CharStatDetailItem
    {
        public string Label { get; set; } = "";
        public string Value { get; set; } = "";
        public string Note { get; set; } = "";
    }

    /// <summary>属性页纯输入快照（由宿主从 SoulState / Player / DdBuffs / CombatDefenseProfiles 采集传入）。</summary>
    public sealed class CharStatsInput
    {
        // 身份与进度
        public int Level = 1;
        public int LevelCap = 10;
        public string Title = "";
        public string SoulName = "";
        public bool IsAwakened;
        public int RingsAbsorbed;
        public int BonesEquipped;
        public float MasteryPct;
        public float Exp;
        public float ExpNeed;
        public float AbsorbCapWithBonus;
        public float PhysiqueBonusPct;
        public string TrueBodyHintText = "";

        // 生命 / 魂力 / 体力 / 护盾
        public float Hp;
        public float HpMax;
        public float Spirit;
        public float SpiritMax;
        // 超限强吸溢出波：越级吸收的溢出年份折算出的魂力上限加成（>0 时面板单列一行，=0 不占位）
        public float RingOverflowSpiritFlat;
        public float SpiritRegenPerSecond;
        public float Stamina;
        public float StaminaMax;
        public float StaminaMaxFlatBonus;
        public float ShieldHp;
        public float ShieldMaxCap;

        // 回复倍率（含工单 07：HpRegenPct / SpiritRegenPct / StaminaRegen）
        public float HpRegenPct;
        public float HpRegenFlat;
        public float HpRegenMult;
        public float SpiritRegenPct;
        public float SpiritRegenFlat;
        public float StaminaRegenPct;
        public float StaminaRegenMult;
        public float StaminaCostPct;

        // 进攻
        public float TotalDamagePct;
        public float AffixDmgPct;
        public float BoneDmgPct;
        public float StatusDmgPct;
        public float NextAttackPct;
        public float SoulWeaponDamage;
        public float EquippedWeaponDamage;
        public float AtkSpeedPct;
        public float AtkSpeedCapPct = 100f;
        public float CritChancePct;
        public float CritChanceCapPct = 100f;
        public float CritDamagePct;
        public float CdrPct;
        public float LifestealPct;
        public float StaggerPct;
        public float KnockbackPct;
        public float BoneFireFlat;
        public float BoneFrostFlat;
        public float BoneLightningFlat;
        public float BonePoisonFlat;

        // 防御 / 抗性 / 机动 / 杂项
        public float BodyArmor;
        public float ArmorFlat;
        public float ArmorPct;
        public float BlockValueFlat;
        public float BlockReducePct;
        public float FallDmgReducePct;
        public float AffixHpPct;
        public float BoneHpPct;
        public float StatusMaxHpPct;
        public float StatusMaxHpFlat;
        public float ResAllPct;
        public float PhysStatusResPct;
        public float ElemStatusResPct;
        public ResistTotals Resists;
        public float ResistCapPct = 60f;
        public float MoveSpeedPct;
        public float BoneMovePct;
        public float StatusMovePct;
        public float SwimSpeedPct;
        public float CarryWeight;
        public float MaxCarryWeight;
        public float CarryWeightBonus;
        public float AffinityGainPct;
    }

    public sealed class CharStatsViewModel
    {
        public string LevelTitleLine { get; set; } = "";
        public string SubTitleLine { get; set; } = "";
        public CharHeaderClusterItem[] HeaderClusters { get; set; } = Array.Empty<CharHeaderClusterItem>();
        public CharStatCardItem[] PrimaryCards { get; set; } = Array.Empty<CharStatCardItem>();
        public CharStatCardItem[] SecondaryCards { get; set; } = Array.Empty<CharStatCardItem>();
        public string ResistSectionTitle { get; set; } = "";
        public CharResistCardItem[] ResistCards { get; set; } = Array.Empty<CharResistCardItem>();
        /// <summary>八系抗性卡下方说明行（上限动态随武魂：60% / 护甲与盾 70%）。</summary>
        public string ResistCapNote { get; set; } = "";
        public IReadOnlyList<CharStatDetailItem> DamageDetails { get; set; } = Array.Empty<CharStatDetailItem>();
        public IReadOnlyList<CharStatDetailItem> DefenseDetails { get; set; } = Array.Empty<CharStatDetailItem>();
        public IReadOnlyList<CharStatDetailItem> OtherDetails { get; set; } = Array.Empty<CharStatDetailItem>();

        public IReadOnlyList<CharStatDetailItem> DetailsFor(CharDetailTab tab)
        {
            switch (tab)
            {
                case CharDetailTab.Defense: return DefenseDetails;
                case CharDetailTab.Other: return OtherDetails;
                default: return DamageDetails;
            }
        }

        public static CharStatsViewModel Build(CharStatsInput input)
        {
            var src = input ?? new CharStatsInput();
            bool en = L.UseEnglish;

            int level = Math.Max(1, src.Level);
            int levelCap = Math.Max(level, src.LevelCap);
            string title = !string.IsNullOrEmpty(src.Title) ? src.Title : SoulProgression.Title(level);
            string soulName = !string.IsNullOrEmpty(src.SoulName)
                ? src.SoulName
                : (src.IsAwakened ? "" : L.T("hud_notAwakened"));

            int rings = Math.Clamp(src.RingsAbsorbed, 0, RingArchiveRules.MaxRings);
            int bones = Math.Clamp(src.BonesEquipped, 0, BoneCompareRules.MaxBoneSlots);
            float mastery = Math.Clamp(CleanFinite(src.MasteryPct), 0f, 100f);

            float hp = Math.Max(0f, CleanFinite(src.Hp));
            float hpMax = Math.Max(0f, CleanFinite(src.HpMax));
            float spirit = Math.Max(0f, CleanFinite(src.Spirit));
            float spiritMax = Math.Max(0f, CleanFinite(src.SpiritMax));
            float ringOverflowSpirit = Math.Max(0f, CleanFinite(src.RingOverflowSpiritFlat));
            float spiritRegenPerSec = Math.Max(0f, CleanFinite(src.SpiritRegenPerSecond));
            float stamina = Math.Max(0f, CleanFinite(src.Stamina));
            float staminaMax = Math.Max(0f, CleanFinite(src.StaminaMax));
            float staminaMaxFlat = CleanFinite(src.StaminaMaxFlatBonus);
            float shieldHp = Math.Max(0f, CleanFinite(src.ShieldHp));
            float shieldCap = Math.Max(0f, CleanFinite(src.ShieldMaxCap));

            float atkSpeedCap = Math.Max(0f, CleanFinite(src.AtkSpeedCapPct));
            float atkSpeed = Math.Min(CleanFinite(src.AtkSpeedPct), atkSpeedCap);
            float animSpeedMult = CombatPipeline.ComputeAnimatorSpeed(atkSpeed, atkSpeedCap, 1f);
            float cdr = Math.Clamp(CleanFinite(src.CdrPct), 0f, StatusLedger.HardCooldownCapPct);

            float bodyArmor = Math.Max(0f, CleanFinite(src.BodyArmor));
            float armorFlat = CleanFinite(src.ArmorFlat);
            float armorPct = CleanFinite(src.ArmorPct);
            float blockVal = Math.Max(0f, CleanFinite(src.BlockValueFlat));
            float blockReduce = Math.Clamp(CleanFinite(src.BlockReducePct), 0f, 90f);
            float fallReduce = Math.Clamp(CleanFinite(src.FallDmgReducePct), 0f, 100f);

            float totalDmgPct = CleanFinite(src.TotalDamagePct);
            float affixDmgPct = CleanFinite(src.AffixDmgPct);
            float boneDmgPct = CleanFinite(src.BoneDmgPct);
            float statusDmgPct = CleanFinite(src.StatusDmgPct);
            float nextAtkPct = CleanFinite(src.NextAttackPct);
            float soulWeaponDmg = Math.Max(0f, CleanFinite(src.SoulWeaponDamage));
            float equippedWeaponDmg = Math.Max(0f, CleanFinite(src.EquippedWeaponDamage));

            float critCap = Math.Max(0f, CleanFinite(src.CritChanceCapPct));
            float critChance = Math.Clamp(CleanFinite(src.CritChancePct), 0f, critCap);
            float critDmgPct = Math.Max(0f, CleanFinite(src.CritDamagePct));
            float critTotalMult = 2f + critDmgPct / 100f;
            float lifestealPct = Math.Max(0f, CleanFinite(src.LifestealPct));
            float staggerPct = CleanFinite(src.StaggerPct);
            float knockbackPct = CleanFinite(src.KnockbackPct);

            float resCap = BalanceClampRules.ResistCapPct(Math.Max(0f, CleanFinite(src.ResistCapPct)));
            float resAll = Math.Clamp(CleanFinite(src.ResAllPct), 0f, resCap);
            float physStatusRes = Math.Max(0f, CleanFinite(src.PhysStatusResPct));
            float elemStatusRes = Math.Max(0f, CleanFinite(src.ElemStatusResPct));

            var sanitizedRes = SanitizeResists(src.Resists);
            var resistRows = CharSheetRules.ResistTable(sanitizedRes, resCap);
            var resistCards = new CharResistCardItem[8];
            float maxSingleResist = 0f;
            for (int i = 0; i < 8; i++)
            {
                var r = resistRows[i];
                if (r.CurrentPct > maxSingleResist) maxSingleResist = r.CurrentPct;
                resistCards[i] = new CharResistCardItem
                {
                    ShortTag = ResistShortTag(i, en),
                    Name = r.Label,
                    CurrentPct = r.CurrentPct,
                    CapPct = r.CapPct,
                    CurrentText = r.CurrentText,
                    CapText = " / " + r.CapText,
                };
            }

            // 工单 07 回复乘率与加成（与 CombatPipeline 同口径）
            float hpRegenPct = CleanFinite(src.HpRegenPct);
            float hpRegenFlat = Math.Max(0f, CleanFinite(src.HpRegenFlat));
            float hpRegenMult = (src.HpRegenMult > 0f && float.IsFinite(src.HpRegenMult))
                ? src.HpRegenMult
                : CombatPipeline.ComputeHpRegenMultiplier(1f, hpRegenPct);

            float spiritRegenPct = CleanFinite(src.SpiritRegenPct);
            float spiritRegenFlat = Math.Max(0f, CleanFinite(src.SpiritRegenFlat));
            float spiritRegenMult = CombatPipeline.ComputeSpiritRegenMultiplier(1f, spiritRegenPct);

            float staminaRegenPct = CleanFinite(src.StaminaRegenPct);
            float staminaRegenMult = (src.StaminaRegenMult > 0f && float.IsFinite(src.StaminaRegenMult))
                ? src.StaminaRegenMult
                : CombatPipeline.ComputeStaminaRegenMultiplier(1f, staminaRegenPct);

            float staminaCostPct = CleanFinite(src.StaminaCostPct);
            float movePct = CleanFinite(src.MoveSpeedPct);
            float boneMovePct = CleanFinite(src.BoneMovePct);
            float statusMovePct = CleanFinite(src.StatusMovePct);
            float swimPct = CleanFinite(src.SwimSpeedPct);
            float carry = Math.Max(0f, CleanFinite(src.CarryWeight));
            float maxCarry = Math.Max(0f, CleanFinite(src.MaxCarryWeight));
            float carryBonus = CleanFinite(src.CarryWeightBonus);
            float affinityPct = CleanFinite(src.AffinityGainPct);
            float absorbCap = Math.Max(0f, CleanFinite(src.AbsorbCapWithBonus));
            float physiquePct = Math.Max(0f, CleanFinite(src.PhysiqueBonusPct));
            float exp = Math.Max(0f, CleanFinite(src.Exp));
            float expNeed = Math.Max(1f, CleanFinite(src.ExpNeed));

            string trueBodyText = !string.IsNullOrEmpty(src.TrueBodyHintText)
                ? src.TrueBodyHintText
                : CharSheetRules.HintText(level, false, false, 0f, 0f);

            var vm = new CharStatsViewModel();
            vm.LevelTitleLine = "Lv." + Num(level) + " · " + title;
            vm.SubTitleLine = string.IsNullOrEmpty(soulName) ? trueBodyText : (soulName + " · " + trueBodyText);

            vm.HeaderClusters = new[]
            {
                new CharHeaderClusterItem
                {
                    Label = L.T("hud_rings_short"),
                    ValueText = Num(rings) + "/" + Num(SkillSlotRules.MaxSlots)
                },
                new CharHeaderClusterItem
                {
                    Label = L.T("bone_title_short"),
                    ValueText = Num(bones) + "/6"
                },
                new CharHeaderClusterItem
                {
                    Label = L.T("mastery"),
                    ValueText = Num(mastery, "0.#") + "%"
                },
            };

            vm.PrimaryCards = new[]
            {
                new CharStatCardItem
                {
                    Label = en ? "Health" : "生命值",
                    ValueText = Num(hp, "0") + " / " + Num(hpMax, "0"),
                },
                new CharStatCardItem
                {
                    Label = en ? "Spirit" : "魂力值",
                    ValueText = Num(spirit, "0") + " / " + Num(spiritMax, "0"),
                },
                new CharStatCardItem
                {
                    Label = en ? "Stamina" : "体力值",
                    ValueText = Num(stamina, "0") + " / " + Num(staminaMax, "0"),
                },
                new CharStatCardItem
                {
                    Label = en ? "Atk Speed" : "攻速加成",
                    ValueText = SignedPct(atkSpeed, "0.#"),
                },
                new CharStatCardItem
                {
                    Label = en ? "Cooldown" : "冷却缩减",
                    ValueText = Num(cdr, "0.#") + "%",
                },
            };

            vm.SecondaryCards = new[]
            {
                new CharStatCardItem
                {
                    Label = en ? "Total Armor" : "总护甲",
                    ValueText = Num(bodyArmor, "0.#"),
                    NoteText = en
                        ? "Flat +" + Num(armorFlat, "0") + " · Bonus " + SignedPct(armorPct, "0.#")
                        : "固甲 +" + Num(armorFlat, "0") + " · 护甲 " + SignedPct(armorPct, "0.#"),
                },
                new CharStatCardItem
                {
                    Label = en ? "All Resist" : "全抗性",
                    ValueText = SignedPct(resAll, "0.0"),
                    NoteText = en
                        ? "Peak " + Num(maxSingleResist, "0.0") + "% / " + Num(resCap, "0") + "%"
                        : "最高单系 " + Num(maxSingleResist, "0.0") + "% / " + Num(resCap, "0") + "%",
                },
                new CharStatCardItem
                {
                    Label = en ? "Damage Bonus" : "总伤害加成",
                    ValueText = SignedPct(totalDmgPct, "0.#"),
                    NoteText = en
                        ? "Block +" + Num(blockVal, "0") + " · Red " + Num(blockReduce, "0.#") + "%"
                        : "格挡 +" + Num(blockVal, "0") + " · 减伤 " + Num(blockReduce, "0.#") + "%",
                },
            };

            vm.ResistSectionTitle = L.T("char_sec_resist");
            vm.ResistCards = resistCards;
            vm.ResistCapNote = L.F("char_res_cap_note", Num(resCap, "0"));

            float boneElemSum = CleanFinite(src.BoneFireFlat) + CleanFinite(src.BoneFrostFlat)
                + CleanFinite(src.BoneLightningFlat) + CleanFinite(src.BonePoisonFlat);

            // 1) 伤害明细
            vm.DamageDetails = new List<CharStatDetailItem>
            {
                Detail(en ? "Total Damage Bonus" : "总伤害加成",
                    SignedPct(totalDmgPct, "0.#"),
                    en
                        ? "Affix " + SignedPct(affixDmgPct, "0.#") + " · Bone " + SignedPct(boneDmgPct, "0.#") + " · Buff " + SignedPct(statusDmgPct, "0.#")
                        : "词缀 " + SignedPct(affixDmgPct, "0.#") + " · 魂骨 " + SignedPct(boneDmgPct, "0.#") + " · 被动/Buff " + SignedPct(statusDmgPct, "0.#")),
                // G 片（cast-gate 规格 §5-3）：留包即可 ⇒ 武魂武器**在背包里就生效**，伤害不再取决于手持。
                // 旧文案「未手持武魂武器」会把人往反方向带（玩家换手普通武器后以为武魂掉了、伤害归零），
                // 故标题补「背包内」、副标题改为「在包/不在包」，与数据源（背包扫描）逐字对齐。
                Detail(en ? "Soul Weapon Damage (inventory)" : "武魂武器伤害（背包内）",
                    Num(soulWeaponDmg, "0.#"),
                    soulWeaponDmg > 0f
                        ? (en ? "Soulbound weapon in inventory" : "背包内有魂绑武魂武器（未手持也生效）")
                        : (en ? "No soulbound weapon in inventory" : "背包内无魂绑武魂武器")),
                Detail(en ? "Held Weapon Damage" : "当前手持武器伤害",
                    Num(equippedWeaponDmg, "0.#"),
                    en ? "Current weapon total" : "含普通武器/兽爪总面板"),
                Detail(en ? "Crit Chance" : "暴击率",
                    Num(critChance, "0.#") + "%",
                    (en ? "Cap " : "上限 ") + Num(critCap, "0") + "%"),
                Detail(en ? "Crit Damage Bonus" : "暴击伤害加成",
                    SignedPct(critDmgPct, "0.#"),
                    (en ? "Crit mult ×" : "暴击总倍率 ×") + Num(critTotalMult, "0.00")),
                Detail(en ? "Attack Speed Bonus" : "攻击速度加成",
                    SignedPct(atkSpeed, "0.#"),
                    (en ? "Anim ×" : "动作倍率 ×") + Num(animSpeedMult, "0.00") + " / " + (en ? "Cap +" : "上限 +") + Num(atkSpeedCap, "0") + "%"),
                Detail(en ? "Cooldown Reduction" : "冷却缩减 (CDR)",
                    Num(cdr, "0.#") + "%",
                    (en ? "Hard cap " : "硬上限 ") + Num(StatusLedger.HardCooldownCapPct, "0") + "%"),
                Detail(en ? "Next Attack Bonus" : "下一次攻击增伤",
                    SignedPct(nextAtkPct, "0.#"),
                    en ? "Consumed on next hit" : "下次命中后消耗"),
                Detail(en ? "Lifesteal" : "攻击吸血",
                    Num(lifestealPct, "0.#") + "%",
                    en ? "Bone + Passive + Status" : "魂骨 + 被动 + 状态合计"),
                Detail(en ? "Stagger Bonus" : "削韧加成",
                    SignedPct(staggerPct, "0.#"),
                    en ? "Combat stagger mult" : "近战打击削韧倍率"),
                Detail(en ? "Knockback Bonus" : "击退加成",
                    SignedPct(knockbackPct, "0.#"),
                    en ? "Hit push force" : "打击击退力度倍率"),
                // 2026-12-29 尘拍板：元素魂骨＝百分比放大 + 定值追加两者都有（同一数值 v：放大 v%、再追加 v 点）
                Detail(en ? "Bone Elemental Damage" : "魂骨元素伤害",
                    SignedPct(boneElemSum, "0.#") + " / " + SignedFlat(boneElemSum, "0.#"),
                    (en ? "F" : "火") + "+" + Num(CleanFinite(src.BoneFireFlat), "0.#") + "%/+" + Num(CleanFinite(src.BoneFireFlat), "0.#") + " "
                    + (en ? "C" : "冰") + "+" + Num(CleanFinite(src.BoneFrostFlat), "0.#") + "%/+" + Num(CleanFinite(src.BoneFrostFlat), "0.#") + " "
                    + (en ? "L" : "雷") + "+" + Num(CleanFinite(src.BoneLightningFlat), "0.#") + "%/+" + Num(CleanFinite(src.BoneLightningFlat), "0.#") + " "
                    + (en ? "P" : "毒") + "+" + Num(CleanFinite(src.BonePoisonFlat), "0.#") + "%/+" + Num(CleanFinite(src.BonePoisonFlat), "0.#")),
            };

            // 2) 防御明细
            float affixHpPct = CleanFinite(src.AffixHpPct);
            float boneHpPct = CleanFinite(src.BoneHpPct);
            float statusMaxHpPct = CleanFinite(src.StatusMaxHpPct);
            float statusMaxHpFlat = CleanFinite(src.StatusMaxHpFlat);
            float maxPhysRes = Math.Max(Math.Max(resistCards[0].CurrentPct, resistCards[1].CurrentPct),
                Math.Max(resistCards[2].CurrentPct, resistCards[3].CurrentPct));
            float maxElemRes = Math.Max(Math.Max(resistCards[4].CurrentPct, resistCards[5].CurrentPct),
                Math.Max(resistCards[6].CurrentPct, resistCards[7].CurrentPct));

            vm.DefenseDetails = new List<CharStatDetailItem>
            {
                Detail(en ? "Health / Max Health" : "生命上限",
                    Num(hp, "0") + " / " + Num(hpMax, "0"),
                    en
                        ? "Affix+" + Num(affixHpPct, "0.#") + "% · Bone+" + Num(boneHpPct, "0.#") + "% · Buff+" + Num(statusMaxHpPct, "0.#") + "% / +" + Num(statusMaxHpFlat, "0")
                        : "词缀+" + Num(affixHpPct, "0.#") + "% · 魂骨+" + Num(boneHpPct, "0.#") + "% · 状态+" + Num(statusMaxHpPct, "0.#") + "% / +" + Num(statusMaxHpFlat, "0")),
                Detail(en ? "Rune Shield (ShieldHP)" : "魂力护盾 (ShieldHP)",
                    Num(shieldHp, "0") + " / " + Num(shieldCap, "0"),
                    en ? "Absorbs damage before HP" : "先于真实生命吸收伤害"),
                Detail(en ? "Total Body Armor" : "总护甲",
                    Num(bodyArmor, "0.#"),
                    en
                        ? "Flat +" + Num(armorFlat, "0") + " · Bonus " + SignedPct(armorPct, "0.#")
                        : "固定护甲 +" + Num(armorFlat, "0") + " · 护甲加成 " + SignedPct(armorPct, "0.#")),
                Detail(en ? "All Resist" : "全抗性",
                    SignedPct(resAll, "0.0"),
                    en ? "Passive + Bone + Status (capped)" : "被动 + 魂骨 + 状态全抗"),
                Detail(en ? "Temp Phys / Elem Resist" : "物理 / 元素状态抗性",
                    (en ? "P " : "物 ") + SignedPct(physStatusRes, "0.#") + " / " + (en ? "E " : "元 ") + SignedPct(elemStatusRes, "0.#"),
                    en ? "Added into 8-type resists" : "并入对应四物理/四元素系"),
                Detail(en ? "Block Value Bonus" : "格挡值加成",
                    "+" + Num(blockVal, "0"),
                    en ? "Iron wall / passive flat" : "铁壁与被动格挡减伤"),
                Detail(en ? "Block Damage Reduction" : "格挡额外减伤",
                    Num(blockReduce, "0.#") + "%",
                    en ? "Applied while blocking" : "格挡受击时生效"),
                Detail(en ? "Fall Damage Reduction" : "坠落减伤",
                    Num(fallReduce, "0.#") + "%",
                    en ? "Reduces fall damage" : "减免高空坠落伤害"),
                Detail(en ? "Physical Resists" : "物理四系抗性",
                    Num(maxPhysRes, "0.0") + "% / " + Num(resCap, "0") + "%",
                    (en ? "Bl " : "钝") + resistCards[0].CurrentText + " "
                    + (en ? "Sl " : "斩") + resistCards[1].CurrentText + " "
                    + (en ? "Pi " : "刺") + resistCards[2].CurrentText + " "
                    + (en ? "Ch " : "砍") + resistCards[3].CurrentText),
                Detail(en ? "Elemental Resists" : "元素四系抗性",
                    Num(maxElemRes, "0.0") + "% / " + Num(resCap, "0") + "%",
                    (en ? "Fi " : "火") + resistCards[4].CurrentText + " "
                    + (en ? "Fr " : "冰") + resistCards[5].CurrentText + " "
                    + (en ? "Li " : "雷") + resistCards[6].CurrentText + " "
                    + (en ? "Po " : "毒") + resistCards[7].CurrentText),
            };

            // 3) 其他明细（涵盖工单 07 新增 HpRegenPct / SpiritRegenPct / StaminaRegen 等真实数值）
            vm.OtherDetails = new List<CharStatDetailItem>
            {
                Detail(en ? "HP Regen Rate Bonus" : "生命回复速率加成",
                    SignedPct(hpRegenPct, "0.#"),
                    en
                        ? "Mult ×" + Num(hpRegenMult, "0.00") + " · Flat +" + Num(hpRegenFlat, "0.0") + "/s"
                        : "实际倍率 ×" + Num(hpRegenMult, "0.00") + " · 被动固回 +" + Num(hpRegenFlat, "0.0") + "/s"),
                Detail(en ? "Spirit Regen Rate Bonus" : "魂力回复速率加成",
                    SignedPct(spiritRegenPct, "0.#"),
                    en
                        ? Num(spiritRegenPerSec, "0.0") + "/s (×" + Num(spiritRegenMult, "0.00") + " + " + Num(spiritRegenFlat, "0.0") + "/s)"
                        : "当前回复 " + Num(spiritRegenPerSec, "0.0") + "/s（×" + Num(spiritRegenMult, "0.00") + " + 固回 " + Num(spiritRegenFlat, "0.0") + "/s）"),
                Detail(en ? "Stamina Regen Multiplier" : "体力回复倍率",
                    "×" + Num(staminaRegenMult, "0.00"),
                    (en ? "Bonus " : "加成 ") + SignedPct(staminaRegenPct, "0.#")),
                Detail(en ? "Stamina / Max Stamina" : "体力上限",
                    Num(stamina, "0") + " / " + Num(staminaMax, "0"),
                    (en ? "Mod bonus +" : "Mod 额外体力 +") + Num(staminaMaxFlat, "0")),
                Detail(en ? "Stamina Cost Modifier" : "体力消耗修正",
                    SignedPct(staminaCostPct, "0.#"),
                    en ? "Negative reduces cost" : "负值代表降低体力消耗"),
                Detail(en ? "Move Speed Bonus" : "移动速度加成",
                    SignedPct(movePct, "0.#"),
                    en
                        ? "Bone +" + Num(boneMovePct, "0.#") + "% · Status " + SignedPct(statusMovePct, "0.#")
                        : "魂骨 +" + Num(boneMovePct, "0.#") + "% · 状态 " + SignedPct(statusMovePct, "0.#")),
                Detail(en ? "Swim Speed Bonus" : "游泳速度加成",
                    SignedPct(swimPct, "0.#"),
                    en ? "Applied while swimming" : "涉水游泳速度修正"),
                Detail(en ? "Carry Weight" : "负重上限",
                    Num(carry, "0.#") + " / " + Num(maxCarry, "0.#"),
                    (en ? "Mod carry +" : "Mod 额外负重 +") + Num(carryBonus, "0")),
                Detail(en ? "Ring Absorb Cap" : "可吸魂环年限上限",
                    "≤" + Num(absorbCap, "0") + (en ? " yr" : "年"),
                    (en ? "Physique +" : "体质加成 +") + Num(physiquePct, "0.#") + "%"),
                Detail(en ? "Affinity Gain Bonus" : "契合度获取加成",
                    SignedPct(affinityPct, "0.#"),
                    en ? "Combat mastery gain rate" : "命中获取契合度倍率"),
                Detail(en ? "EXP & Level Cap" : "经验与等级上限",
                    Num(exp, "0") + " / " + Num(expNeed, "0"),
                    (en ? "Cap Lv." : "当前上限 Lv.") + Num(levelCap) + " · " + Num(rings) + "/" + Num(SkillSlotRules.MaxSlots)),
                Detail(en ? "True Body Status" : "武魂真身状态",
                    trueBodyText,
                    en ? "Unlocks at Lv.70" : "70 级解锁武魂真身"),
            };

            // 超限强吸溢出波：溢出年份 → 魂力上限的加成只在 >0 时单列一行（0 不占位，避免常驻噪声）；
            // 排在「可吸魂环年限上限」行正下方——那条上限行就是本加成的派生基准（同源 AbsorbCapWithBonusForSlot）。
            if (ringOverflowSpirit > 0f)
            {
                string capLabel = en ? "Ring Absorb Cap" : "可吸魂环年限上限";
                int capRow = -1;
                for (int i = 0; i < vm.OtherDetails.Count; i++)
                {
                    var row = vm.OtherDetails[i];
                    if (row != null && row.Label == capLabel) { capRow = i; break; }
                }
                var withOverflow = new List<CharStatDetailItem>(vm.OtherDetails);
                withOverflow.Insert(capRow >= 0 ? capRow + 1 : withOverflow.Count,
                    Detail(en ? "Overflow Years" : "溢出年份",
                        "+" + Num(ringOverflowSpirit, "0.#"),
                        en ? "Over-limit absorb years above the slot cap (not persisted)" : "越级吸收超出槽上限的年份折算魂力上限（不落盘）"));
                vm.OtherDetails = withOverflow;
            }

            return vm;
        }

        private static CharStatDetailItem Detail(string label, string value, string note)
        {
            return new CharStatDetailItem
            {
                Label = label ?? "",
                Value = value ?? "",
                Note = note ?? "",
            };
        }

        private static ResistTotals SanitizeResists(ResistTotals src)
        {
            return new ResistTotals
            {
                Blunt = Math.Max(0f, CleanFinite(src.Blunt)),
                Slash = Math.Max(0f, CleanFinite(src.Slash)),
                Pierce = Math.Max(0f, CleanFinite(src.Pierce)),
                Chop = Math.Max(0f, CleanFinite(src.Chop)),
                Fire = Math.Max(0f, CleanFinite(src.Fire)),
                Frost = Math.Max(0f, CleanFinite(src.Frost)),
                Lightning = Math.Max(0f, CleanFinite(src.Lightning)),
                Poison = Math.Max(0f, CleanFinite(src.Poison)),
            };
        }

        private static string ResistShortTag(int idx, bool en)
        {
            if (en)
            {
                switch (idx)
                {
                    case 0: return "BL";
                    case 1: return "SL";
                    case 2: return "PI";
                    case 3: return "CH";
                    case 4: return "FI";
                    case 5: return "FR";
                    case 6: return "LI";
                    default: return "PO";
                }
            }
            switch (idx)
            {
                case 0: return "钝";
                case 1: return "斩";
                case 2: return "刺";
                case 3: return "砍";
                case 4: return "火";
                case 5: return "冰";
                case 6: return "雷";
                default: return "毒";
            }
        }

        private static float CleanFinite(float v)
        {
            return float.IsFinite(v) ? v : 0f;
        }

        private static string Num(int v)
        {
            return v.ToString(CultureInfo.InvariantCulture);
        }

        private static string Num(float v, string format)
        {
            return CleanFinite(v).ToString(format, CultureInfo.InvariantCulture);
        }

        private static string SignedPct(float v, string format)
        {
            float clean = CleanFinite(v);
            if (Math.Abs(clean) < 0.0001f) clean = 0f;
            string prefix = clean >= 0f ? "+" : "";
            return prefix + clean.ToString(format, CultureInfo.InvariantCulture) + "%";
        }

        private static string SignedFlat(float v, string format)
        {
            float clean = CleanFinite(v);
            if (Math.Abs(clean) < 0.0001f) clean = 0f;
            string prefix = clean >= 0f ? "+" : "";
            return prefix + clean.ToString(format, CultureInfo.InvariantCulture);
        }
    }
}
