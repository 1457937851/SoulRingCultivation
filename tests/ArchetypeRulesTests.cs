using DouluoDalu;
using System;
using System.Linq;
using Xunit;

namespace DouluoDalu.Tests
{
    // ADR-0007 四大流派定位：系数、专属上限与魂环年份阶梯（十年 ×1.00 → 十万年 ×1.60 封顶）
    public sealed class ArchetypeRulesTests
    {
        // ---------- 流派分类 ----------

        [Theory]
        [InlineData("W01", WuhunArchetype.OffenseMelee)]
        [InlineData("W02", WuhunArchetype.OffenseMelee)]
        [InlineData("W03", WuhunArchetype.OffenseMelee)]
        [InlineData("W04", WuhunArchetype.OffenseMelee)]
        [InlineData("W05", WuhunArchetype.OffenseMelee)]
        [InlineData("W06", WuhunArchetype.OffenseMelee)]
        [InlineData("W07", WuhunArchetype.OffenseBow)]
        [InlineData("W08", WuhunArchetype.OffenseCrossbow)]
        [InlineData("W10", WuhunArchetype.OffenseStaff)]
        [InlineData("W11", WuhunArchetype.DefenseArmor)]
        [InlineData("W12", WuhunArchetype.DefenseArmor)]
        [InlineData("W13", WuhunArchetype.DefenseArmor)]
        [InlineData("W15", WuhunArchetype.SupportTool)]
        [InlineData("W16", WuhunArchetype.SupportTool)]
        [InlineData("W17", WuhunArchetype.SupportTool)]
        [InlineData("W18", WuhunArchetype.DefenseShield)]
        [InlineData("W19", WuhunArchetype.OffenseTwoHanded)]
        [InlineData("W20", WuhunArchetype.OffenseTwoHanded)]
        [InlineData("W21", WuhunArchetype.OffenseTwoHanded)]
        [InlineData("W22", WuhunArchetype.SupportFood)]
        [InlineData("B01", WuhunArchetype.Beast)]
        [InlineData("B28", WuhunArchetype.Beast)]
        [InlineData("S01", WuhunArchetype.Boss)]
        [InlineData("S08", WuhunArchetype.Boss)]
        public void Classify_MapsEverySoulIdToItsDocumentedArchetype(string soulId, WuhunArchetype expected)
        {
            Assert.Equal(expected, ArchetypeRules.Classify(soulId, null));
        }

        // 分类口径：ID 是唯一权威；空 ID 时按 category 兜底（beast / boss），器武魂兜底到单手近战基线
        [Theory]
        [InlineData("", "beast", WuhunArchetype.Beast)]
        [InlineData("", "boss", WuhunArchetype.Boss)]
        [InlineData("X99", "beast", WuhunArchetype.Beast)]
        [InlineData("X99", "boss", WuhunArchetype.Boss)]
        [InlineData("X99", "weapon", WuhunArchetype.OffenseMelee)]
        [InlineData(null, null, WuhunArchetype.OffenseMelee)]
        public void Classify_FallsBackToCategory_WhenSoulIdIsUnknown(string soulId, string category, WuhunArchetype expected)
        {
            Assert.Equal(expected, ArchetypeRules.Classify(soulId, category));
        }

        // ---------- 主动魂技流派系数 ----------

        [Theory]
        [InlineData("W01")]
        [InlineData("W02")]
        [InlineData("W03")]
        [InlineData("W04")]
        [InlineData("W05")]
        [InlineData("W06")]
        [InlineData("W19")]
        [InlineData("W20")]
        [InlineData("W21")]
        public void SkillDamageMultiplier_SingleHandAndTwoHandedAreTheBaseline(string soulId)
        {
            // 双手的收益放在 wuhun.csv 的面板/成长倍率里，技能侧不再重复乘
            Assert.Equal(1.00f, ArchetypeRules.SkillDamageMultiplier(soulId, "weapon"), 3);
        }

        [Fact]
        public void SkillDamageMultiplier_BowAndCrossbowPullInOppositeDirections()
        {
            Assert.Equal(0.75f, ArchetypeRules.SkillDamageMultiplier("W07", "weapon"), 3);
            Assert.Equal(1.15f, ArchetypeRules.SkillDamageMultiplier("W08", "weapon"), 3);
        }

        [Fact]
        public void SkillDamageMultiplier_StaffSitsBelowMelee()
        {
            Assert.Equal(0.85f, ArchetypeRules.SkillDamageMultiplier("W10", "weapon"), 3);
        }

        [Theory]
        [InlineData("W11")]
        [InlineData("W12")]
        [InlineData("W13")]
        [InlineData("W18")]
        [InlineData("W15")]
        [InlineData("W16")]
        [InlineData("W17")]
        [InlineData("W22")]
        public void SkillDamageMultiplier_DefenseAndSupportPaySeventyFivePercent(string soulId)
        {
            Assert.Equal(0.75f, ArchetypeRules.SkillDamageMultiplier(soulId, "weapon"), 3);
        }

        [Fact]
        public void SkillDamageMultiplier_BeastAndBossUseTheirOwnBaselines()
        {
            Assert.Equal(0.95f, ArchetypeRules.SkillDamageMultiplier("B01", "beast"), 3);
            Assert.Equal(0.95f, ArchetypeRules.SkillDamageMultiplier("B28", "beast"), 3);
            Assert.Equal(1.15f, ArchetypeRules.SkillDamageMultiplier("S01", "boss"), 3);
            Assert.Equal(1.15f, ArchetypeRules.SkillDamageMultiplier("S08", "boss"), 3);
        }

        // ---------- 器武魂动作/面板系数 ----------

        [Theory]
        [InlineData("W07", 0.75f)]
        [InlineData("W08", 1.15f)]
        [InlineData("W10", 0.85f)]
        [InlineData("W11", 0.75f)]
        [InlineData("W12", 0.75f)]
        [InlineData("W13", 0.75f)]
        [InlineData("W15", 0.75f)]
        [InlineData("W16", 0.75f)]
        [InlineData("W17", 0.75f)]
        [InlineData("W18", 0.75f)]
        [InlineData("W22", 0.75f)]
        public void WeaponActionMultiplier_NonTwoHandedSoulsCarryTheirCoefficientAtRuntime(string soulId, float expected)
        {
            Assert.Equal(expected, ArchetypeRules.WeaponActionMultiplier(soulId, "weapon"), 3);
        }

        [Theory]
        [InlineData("W19")]
        [InlineData("W20")]
        [InlineData("W21")]
        public void WeaponActionMultiplier_TwoHandedStaysNeutralBecauseCsvAlreadyCarriesIt(string soulId)
        {
            // wuhun.csv 已写 base 1.35 / growth 1.25，这里再乘一次就会双算
            Assert.Equal(1.00f, ArchetypeRules.WeaponActionMultiplier(soulId, "weapon"), 3);
        }

        [Theory]
        [InlineData("W01")]
        [InlineData("W02")]
        [InlineData("W03")]
        [InlineData("W04")]
        [InlineData("W05")]
        [InlineData("W06")]
        [InlineData("B01")]
        [InlineData("S01")]
        public void WeaponActionMultiplier_EverythingElseStaysNeutral(string soulId)
        {
            Assert.Equal(1.00f, ArchetypeRules.WeaponActionMultiplier(soulId, null), 3);
        }

        // ---------- 魂环年份倍率 ----------

        [Theory]
        [InlineData(0f, 1.00f)]
        [InlineData(1f, 1.00f)]
        [InlineData(10f, 1.00f)]          // 十年
        [InlineData(100f, 1.15f)]         // 百年
        [InlineData(1000f, 1.30f)]        // 千年
        [InlineData(10000f, 1.45f)]       // 万年
        [InlineData(100000f, 1.60f)]      // 十万年
        [InlineData(1000000f, 1.60f)]     // 百万年：封顶
        [InlineData(990000f, 1.60f)]
        public void RingYearMultiplier_AddsFifteenPercentPerDecadeAndCapsAtSixty(float year, float expected)
        {
            Assert.Equal(expected, ArchetypeRules.RingYearMultiplier(year), 4);
        }

        [Fact]
        public void RingYearMultiplier_MillionYear_StillCappedAt160()
        {
            // 拍板④（怪物年份二期 issue 03 §2.4）：波 A 把极北精英上限改 1500000 后，×1.60 封顶仍成立（ArchetypeRules 零改动）。
            // 既有封顶锁（含 1000000）已在 RingYearMultiplier_AddsFifteenPercentPerDecadeAndCapsAtSixty，此处只补新上限边界例。
            Assert.Equal(1.60f, ArchetypeRules.RingYearMultiplier(1500000f), 4);
            Assert.Equal(1.60f, ArchetypeRules.RingYearMultiplier(1000000f), 4);   // 与既有锁互证：百万档整段封顶
        }

        [Theory]
        [InlineData(500f, 1.254846f)]     // log10(50)=1.69897 × 15 = 25.4846%
        [InlineData(5000f, 1.404846f)]    // log10(500)=2.69897 × 15 = 40.4846%
        public void RingYearMultiplier_InterpolatesLogarithmicallyInsideADecade(float year, float expected)
        {
            Assert.Equal(expected, ArchetypeRules.RingYearMultiplier(year), 4);
        }

        [Fact]
        public void RingYearMultiplier_HonoursCustomStepAndCap()
        {
            // 旧口径（每 10 倍 +10%、上限 +100%）仍可由配置复现，方便老存档对照
            Assert.Equal(1.20f, ArchetypeRules.RingYearMultiplier(1000f, 10f, 100f), 4);
            // 上限压到 +20% 后，万年也只剩 ×1.20
            Assert.Equal(1.20f, ArchetypeRules.RingYearMultiplier(10000f, 15f, 20f), 4);
        }

        [Fact]
        public void RingYearMultiplier_TreatsNonFiniteYearAsTenYearRing()
        {
            Assert.Equal(1f, ArchetypeRules.RingYearMultiplier(float.NaN), 4);
            // 无穷年份被上限接住，不会返回 NaN/Infinity
            Assert.Equal(1.60f, ArchetypeRules.RingYearMultiplier(float.PositiveInfinity), 4);
        }

        // ---------- 护盾上限 / 抗性上限 / 格挡值 ----------

        [Fact]
        public void ShieldMaxCapPct_StaffGetsMost_DefenseAndSupportGetMiddle_OthersBaseline()
        {
            Assert.Equal(130f, ArchetypeRules.ShieldMaxCapPct("W10"), 3);          // 法杖专享
            foreach (string id in new[] { "W11", "W12", "W13", "W15", "W16", "W17", "W18", "W22" })
            {
                Assert.Equal(110f, ArchetypeRules.ShieldMaxCapPct(id), 3);
            }

            Assert.Equal(80f, ArchetypeRules.ShieldMaxCapPct("W01"), 3);
            Assert.Equal(80f, ArchetypeRules.ShieldMaxCapPct("B01"), 3);
            Assert.Equal(80f, ArchetypeRules.ShieldMaxCapPct("S01"), 3);
            Assert.Equal(80f, ArchetypeRules.ShieldMaxCapPct(null), 3);
        }

        [Fact]
        public void ShieldMaxCapPct_HonoursConfiguredDefaultForNeutralSouls()
        {
            Assert.Equal(95f, ArchetypeRules.ShieldMaxCapPct("W01", 95f), 3);
            // 专属上限是硬规则，不随配置默认值漂移
            Assert.Equal(130f, ArchetypeRules.ShieldMaxCapPct("W10", 95f), 3);
            Assert.Equal(110f, ArchetypeRules.ShieldMaxCapPct("W12", 95f), 3);
        }

        [Fact]
        public void SelfShieldUtilityMultiplier_BoostsStaffShieldsOnly()
        {
            Assert.Equal(1.35f, ArchetypeRules.SelfShieldUtilityMultiplier("W10"), 3);
            Assert.Equal(1.0f, ArchetypeRules.SelfShieldUtilityMultiplier("W01"), 3);
            Assert.Equal(1.0f, ArchetypeRules.SelfShieldUtilityMultiplier("W11"), 3);
            Assert.Equal(1.0f, ArchetypeRules.SelfShieldUtilityMultiplier(null), 3);
        }

        [Fact]
        public void ResistCapPct_ArmorAndShieldSoulsBreakTenPointsAboveConfiguredCap()
        {
            foreach (string id in new[] { "W11", "W12", "W13", "W18" })
            {
                Assert.Equal(70f, ArchetypeRules.ResistCapPct(id), 3);
                Assert.Equal(60f, ArchetypeRules.ResistCapPct(id, 50f), 3); // 50 + 10
            }

            Assert.Equal(60f, ArchetypeRules.ResistCapPct("W01"), 3);
            Assert.Equal(60f, ArchetypeRules.ResistCapPct("W10"), 3);
            Assert.Equal(60f, ArchetypeRules.ResistCapPct("W16"), 3);
            Assert.Equal(60f, ArchetypeRules.ResistCapPct("B01"), 3);
        }

        [Fact]
        public void ShieldBlockPower_FollowsTwentyPlusPointSixLevelPlusFiveRings()
        {
            Assert.Equal(20f, ArchetypeRules.ShieldBlockPower(0, 0), 3);
            Assert.Equal(20.6f, ArchetypeRules.ShieldBlockPower(1, 0), 3);
            Assert.Equal(45.6f, ArchetypeRules.ShieldBlockPower(1, 5), 3);      // 20 + 0.6 + 25
            Assert.Equal(124.4f, ArchetypeRules.ShieldBlockPower(99, 9), 3);    // 20 + 59.4 + 45
            Assert.Equal(20f, ArchetypeRules.ShieldBlockPower(-5, -3), 3);      // 负值按 0 处理
        }

        // ---------- 武魂真身 ----------

        [Theory]
        [InlineData("W01", "weapon", 60f, 0f)]   // 器：保留基础增伤
        [InlineData("W15", "weapon", 0f, 0f)]    // 辅助工具：删增伤
        [InlineData("W22", "weapon", 0f, 0f)]    // 辅助食物：删增伤
        [InlineData("B01", "beast", 60f, 50f)]   // 兽：+60 伤 +50 生命
        [InlineData("S01", "boss", 60f, 50f)]    // Boss：同兽包
        public void TrueBodyBonus_FollowsCanonThreeTypes(string soulId, string category, float dmg, float maxHp)
        {
            TrueBodyBonus bonus = ArchetypeRules.TrueBodyBonus(soulId, category);
            Assert.Equal(dmg, bonus.DamagePct, 3);
            Assert.Equal(maxHp, bonus.MaxHpPct, 3);
            Assert.Equal(0f, bonus.ArmorFlat, 3);
            Assert.Equal(0f, bonus.ResistPct, 3);
        }

        [Fact]
        public void TrueBodyBonus_DamageConstantIsSixty()
        {
            Assert.Equal(60f, ArchetypeRules.TrueBodyDamagePct, 3);
            Assert.Equal(ArchetypeRules.TrueBodyDamagePct, ArchetypeRules.TrueBodyBonus("W01", "weapon").DamagePct, 3);
            Assert.Equal(ArchetypeRules.TrueBodyDamagePct, ArchetypeRules.TrueBodyBonus("B01", "beast").DamagePct, 3);
            Assert.Equal(0f, ArchetypeRules.TrueBodyBonus("W15", "weapon").DamagePct, 3);
        }

        // ---------- 流派归类便捷判定（切片 B 的门禁/上限分流会直接用） ----------

        [Theory]
        [InlineData(WuhunArchetype.OffenseMelee, true)]
        [InlineData(WuhunArchetype.OffenseTwoHanded, true)]
        [InlineData(WuhunArchetype.OffenseBow, true)]
        [InlineData(WuhunArchetype.OffenseCrossbow, true)]
        [InlineData(WuhunArchetype.OffenseStaff, true)]
        [InlineData(WuhunArchetype.DefenseArmor, false)]
        [InlineData(WuhunArchetype.DefenseShield, false)]
        [InlineData(WuhunArchetype.SupportTool, false)]
        [InlineData(WuhunArchetype.SupportFood, false)]
        [InlineData(WuhunArchetype.Beast, false)]
        [InlineData(WuhunArchetype.Boss, false)]
        public void IsOffense_SeparatesOffensiveWeaponSoulsFromTheRest(WuhunArchetype archetype, bool expected)
        {
            Assert.Equal(expected, ArchetypeRules.IsOffense(archetype));
        }

        [Theory]
        [InlineData(WuhunArchetype.DefenseArmor, true)]
        [InlineData(WuhunArchetype.DefenseShield, true)]
        [InlineData(WuhunArchetype.SupportTool, true)]
        [InlineData(WuhunArchetype.SupportFood, true)]
        [InlineData(WuhunArchetype.OffenseMelee, false)]
        [InlineData(WuhunArchetype.Beast, false)]
        [InlineData(WuhunArchetype.Boss, false)]
        public void IsDefenseOrSupport_MarksTheDamagePenalisedGroup(WuhunArchetype archetype, bool expected)
        {
            Assert.Equal(expected, ArchetypeRules.IsDefenseOrSupport(archetype));
        }
    }

    // M8 点数池波：开武魂/附体加值的唯一数值出口（ArchetypeRules.VitalBonusFor = SoulGrowthRules 薄壳）。
    // 旧的五档常量表（40/30/18/25…）已整体退役，本类改钉「点数池逐格 + 跨表单源」。
    public sealed class ArchetypeVitalBonusTests
    {
        [Theory]
        [InlineData("W01", 126f, 90f)]      // 近战 7:3
        [InlineData("W07", 81f, 0f)]        // 弓弩 9:9:2（无体力回复维）
        [InlineData("W10", 0f, 0f)]         // 法杖 7:3（无体力维）
        [InlineData("W11", 0f, 0f)]         // 甲 5:3:1:1（无体力维）
        [InlineData("W13", 90f, 0f)]        // 甲·裤腿 5:3:1:1（生命维→体力维：30×5/10×6=90）
        [InlineData("W18", 0f, 0f)]         // 盾 5:4:2:2（无体力维）
        [InlineData("W22", 36f, 0f)]        // 辅助 5:3:2（体力维 2 份）
        public void VitalBonusFor_WeaponSoulsFollowThePoolForEachTemplate(
            string soulId, float expectedStamina, float expectedStaminaRegen)
        {
            SoulGrowthBonus b = ArchetypeRules.VitalBonusFor(soulId, "weapon", 100, new SoulGrowthConfig());
            Assert.Equal(expectedStamina, b.StaminaMax, 3);
            Assert.Equal(expectedStaminaRegen, b.StaminaRegenPct, 3);
            Assert.Equal(30f, b.Pool, 3);
        }

        [Fact]
        public void VitalBonusFor_UnknownSoulFallsBackThroughCategory()
        {
            // 未知器武魂 ID → 近战池（30 → 体力 126 / 体回 90）
            SoulGrowthBonus w = ArchetypeRules.VitalBonusFor("W99", "weapon", 100, new SoulGrowthConfig());
            Assert.Equal(126f, w.StaminaMax, 3);
            Assert.Equal(90f, w.StaminaRegenPct, 3);

            // 未知兽 ID（category=beast）→ 敏攻模板（伤 45 / 体 54 / 体回 60 / 血 60）
            SoulGrowthBonus b = ArchetypeRules.VitalBonusFor("", "beast", 100, new SoulGrowthConfig());
            Assert.Equal(45f, b.DamagePct, 3);
            Assert.Equal(54f, b.StaminaMax, 3);
            Assert.Equal(60f, b.StaminaRegenPct, 3);
            Assert.Equal(60f, b.MaxHpFlat, 3);

            // Boss 池 36：坦克 6:4:1:1 → 血 180 / 甲 60
            SoulGrowthBonus s = ArchetypeRules.VitalBonusFor("S02", "boss", 100, new SoulGrowthConfig());
            Assert.Equal(36f, s.Pool, 3);
            Assert.Equal(180f, s.MaxHpFlat, 3);
            Assert.Equal(60f, s.ArmorFlat, 3);
        }

        // 业务口径重定义（点数池版）：不再比较「兽 < 各专精」总量，而比较**同侧侧重**：
        // 近战体力 > 兽体力、甲/盾生命 > 兽生命、Boss 各维 ≥ 同模板兽。
        [Fact]
        public void MeleeStaminaBeatsBeastStamina_AndArmorHpBeatsBeastHp()
        {
            var cfg = new SoulGrowthConfig();
            SoulGrowthBonus melee = ArchetypeRules.VitalBonusFor("W01", "weapon", 100, cfg);
            SoulGrowthBonus armor = ArchetypeRules.VitalBonusFor("W11", "weapon", 100, cfg);
            SoulGrowthBonus shield = ArchetypeRules.VitalBonusFor("W18", "weapon", 100, cfg);
            SoulGrowthBonus beast = ArchetypeRules.VitalBonusFor("B01", "beast", 100, cfg);

            Assert.True(melee.StaminaMax > beast.StaminaMax, "近战体力 126 应高于敏攻兽 54");
            Assert.True(melee.StaminaRegenPct > beast.StaminaRegenPct, "近战体回 90 应高于敏攻兽 60");
            Assert.True(armor.MaxHpFlat > beast.MaxHpFlat, "甲模板生命 210 应高于敏攻兽 60");
            Assert.True(shield.MaxHpFlat > beast.MaxHpFlat, "盾模板生命 150 应高于敏攻兽 60");
            // 同维比较（不做跨维恒真比较）：甲/盾的护甲维必须高于纯敏攻兽（后者根本不写护甲维），
            // 且器模板的体力维为 0（器武魂的体力只给近战/弓弩/辅助），这是模板分工的结构断言。
            Assert.True(armor.ArmorFlat > beast.ArmorFlat, "甲模板护甲 30 应高于敏攻兽护甲 0");
            Assert.True(shield.ArmorFlat > beast.ArmorFlat, "盾模板护甲 45 应高于敏攻兽护甲 0");
            Assert.Equal(0f, armor.StaminaMax, 3);
            Assert.Equal(0f, shield.StaminaMax, 3);
        }

        [Fact]
        public void BossIsAtOrAboveBeastOnEverySharedDimension()
        {
            var cfg = new SoulGrowthConfig();
            // 同同类模板对比：Boss 池 36 vs 兽池 30，任何一维都不应低于对应兽模板
            Assert.True(ArchetypeRules.VitalBonusFor("S01", "boss", 100, cfg).DamagePct
                >= ArchetypeRules.VitalBonusFor("B01", "beast", 100, cfg).DamagePct, "Boss敏攻伤害 ≥ 兽敏攻");
            Assert.True(ArchetypeRules.VitalBonusFor("S02", "boss", 100, cfg).MaxHpFlat
                >= ArchetypeRules.VitalBonusFor("B02", "beast", 100, cfg).MaxHpFlat, "Boss坦克生命 ≥ 兽坦克");
            Assert.True(ArchetypeRules.VitalBonusFor("S02", "boss", 100, cfg).ArmorFlat
                >= ArchetypeRules.VitalBonusFor("B02", "beast", 100, cfg).ArmorFlat, "Boss坦克护甲 ≥ 兽坦克");
            Assert.True(ArchetypeRules.VitalBonusFor("S04", "boss", 100, cfg).StaminaMax
                >= ArchetypeRules.VitalBonusFor("B13", "beast", 100, cfg).StaminaMax, "Boss飞行体力 ≥ 兽飞行");
            Assert.True(ArchetypeRules.VitalBonusFor("S05", "boss", 100, cfg).SpiritMaxFlat
                >= ArchetypeRules.VitalBonusFor("B09", "beast", 100, cfg).SpiritMaxFlat, "Boss法伤魂力 ≥ 兽法伤");
        }

        // 跨表锁定（B1，点数池换轨）：兽/Boss 生命上限只许从唯一真源取数 —— 28 兽 + 8 Boss 逐条核对。
        // BeastFormRules.BonusFor(...).MaxHpFlat 与 ArchetypeRules.VitalBonusFor(...).MaxHpFlat 必须恒等，
        // 并同时覆盖「陈旧 category」双向兜底（S0* 配 beast、B0* 配 boss 均按 Boss 池 36 处理）。
        [Fact]
        public void BeastFormRulesBonusFor_MaxHpFlatComesFromTheVitalSingleSourceForEveryBeastAndBoss()
        {
            string[] beasts = Enumerable.Range(1, 28).Select(i => "B" + i.ToString("00")).ToArray();
            string[] bosses = Enumerable.Range(1, 8).Select(i => "S" + i.ToString("00")).ToArray();
            var cfg = new SoulGrowthConfig();

            foreach (string id in beasts)
            {
                Assert.Equal(
                    ArchetypeRules.VitalBonusFor(id, BeastFormRules.CategoryBeast, 100, cfg).MaxHpFlat,
                    BeastFormRules.BonusFor(BeastFormRules.CategoryBeast, id, 100, cfg).MaxHpFlat, 3);
                Assert.Equal(
                    ArchetypeRules.VitalBonusFor(id, BeastFormRules.CategoryBoss, 100, cfg).MaxHpFlat,
                    BeastFormRules.BonusFor(BeastFormRules.CategoryBoss, id, 100, cfg).MaxHpFlat, 3);
            }

            foreach (string id in bosses)
            {
                Assert.Equal(
                    ArchetypeRules.VitalBonusFor(id, BeastFormRules.CategoryBoss, 100, cfg).MaxHpFlat,
                    BeastFormRules.BonusFor(BeastFormRules.CategoryBoss, id, 100, cfg).MaxHpFlat, 3);
                Assert.Equal(
                    ArchetypeRules.VitalBonusFor(id, BeastFormRules.CategoryBeast, 100, cfg).MaxHpFlat,
                    BeastFormRules.BonusFor(BeastFormRules.CategoryBeast, id, 100, cfg).MaxHpFlat, 3);
            }
        }

        [Fact]
        public void WeaponSourcePrefix_IsDisjointFromEveryFormSourcePrefix()
        {
            AssertDisjoint(ArchetypeRules.WeaponSourcePrefix, BeastFormRules.SourcePrefix);
            AssertDisjoint(ArchetypeRules.WeaponSourcePrefix, BeastFormRules.ClawSourcePrefix);
            AssertDisjoint(ArchetypeRules.WeaponSourcePrefix, BeastFormRules.TrueBodySourcePrefix);
        }

        private static void AssertDisjoint(string a, string b)
        {
            Assert.False(a.StartsWith(b, StringComparison.Ordinal), $"源前缀 {a} 不应以 {b} 开头");
            Assert.False(b.StartsWith(a, StringComparison.Ordinal), $"源前缀 {b} 不应以 {a} 开头");
        }

        // rested 式回复乘率：只放大基础倍率、绝不凭空补值
        [Fact]
        public void ComputeHpRegenMultiplier_AddsThirtyPercentOnTopOfBaseAndClampsAtTenPercent()
        {
            Assert.Equal(1.30f, CombatPipeline.ComputeHpRegenMultiplier(1f, 30f), 3);
            Assert.Equal(1.80f, CombatPipeline.ComputeHpRegenMultiplier(1.5f, 30f), 3); // 与原版 Rested ×1.5 叠加
            Assert.Equal(0.1f, CombatPipeline.ComputeHpRegenMultiplier(0f, -1000f), 3); // 乘率下限 0.1
        }

        [Fact]
        public void ComputeSpiritRegenMultiplier_MatchesTheStaminaRegenCalibre()
        {
            Assert.Equal(1.30f, CombatPipeline.ComputeSpiritRegenMultiplier(1f, 30f), 3);
            Assert.Equal(1.80f, CombatPipeline.ComputeSpiritRegenMultiplier(1.5f, 30f), 3); // 与 Rested 叠加
            Assert.Equal(0.1f, CombatPipeline.ComputeSpiritRegenMultiplier(0f, -1000f), 3); // 乘率下限 0.1
            // 与 :126 体力回复乘率同口径
            Assert.Equal(
                CombatPipeline.ComputeStaminaRegenMultiplier(1f, 30f),
                CombatPipeline.ComputeHpRegenMultiplier(1f, 30f), 6);
            Assert.Equal(
                CombatPipeline.ComputeStaminaRegenMultiplier(1f, 30f),
                CombatPipeline.ComputeSpiritRegenMultiplier(1f, 30f), 6);
        }
    }

    // 工单 07：血速/魂速 HUD 短标签（≤4 字符、不与 flat 回复通道重名）
    public sealed class ArchetypeVitalDisplayTests
    {
        private static StatusHudEntry Entry(StatusStat stat, float value)
        {
            return new StatusHudEntry
            {
                SourceKey = "form:weapon:test",
                DisplayName = "开武魂",
                Stat = stat,
                Value = value
            };
        }

        [Fact]
        public void LabelFor_HpRegenPct_IsExactlyXueSu30PctAndWithinFiveChars()
        {
            // 2026-12-16 定稿（spec §1）：百分比属性补「%」⇒ 血速30%（5 字符，上限 4→5）
            string label = StatusGridFormatter.LabelFor(Entry(StatusStat.HpRegenPct, 30f));
            Assert.Equal("血速30%", label);
            Assert.True(label.Length <= 5, $"短标签 {label} 应 ≤5 字符");
        }

        [Fact]
        public void LabelFor_SpiritRegenPct_IsExactlyHunSu30PctAndWithinFiveChars()
        {
            // 2026-12-16 定稿（spec §1）：百分比属性补「%」⇒ 魂速30%
            string label = StatusGridFormatter.LabelFor(Entry(StatusStat.SpiritRegenPct, 30f));
            Assert.Equal("魂速30%", label);
            Assert.True(label.Length <= 5, $"短标签 {label} 应 ≤5 字符");
        }

        [Fact]
        public void LabelFor_NewPctLabelsNeverCollideWithFlatRegenChannels()
        {
            string hpSpeed = StatusGridFormatter.LabelFor(Entry(StatusStat.HpRegenPct, 30f));
            string spiritSpeed = StatusGridFormatter.LabelFor(Entry(StatusStat.SpiritRegenPct, 30f));
            string hpFlat = StatusGridFormatter.LabelFor(Entry(StatusStat.HpRegen, 30f));
            string spiritFlat = StatusGridFormatter.LabelFor(Entry(StatusStat.SpiritRegen, 30f));
            string staminaFlat = StatusGridFormatter.LabelFor(Entry(StatusStat.StaminaRegen, 30f));

            // 2026-12-16 定稿（spec §1）：去 +/-（方向交箭头）；回/魂回/体回都是定值维 ⇒ 不加 %
            Assert.Equal("回30", hpFlat);
            Assert.Equal("魂回30", spiritFlat);
            Assert.Equal("体回30", staminaFlat);

            Assert.NotEqual(hpFlat, hpSpeed);       // 回 ≠ 血速30
            Assert.NotEqual(spiritFlat, spiritSpeed); // 魂回 ≠ 魂速30
            Assert.NotEqual(staminaFlat, hpSpeed);  // 体回 ≠ 血速30
            Assert.NotEqual(staminaFlat, spiritSpeed); // 体回 ≠ 魂速30
        }
    }
}
