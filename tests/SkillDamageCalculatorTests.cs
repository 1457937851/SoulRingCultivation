using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // ADR-0007 唯一魂技伤害公式：
    //   基础伤 = SkillPower(lv, rings) × dmg_scale × 年份倍率 × 契合度(1 + M/200) × 流派系数 × 武魂倍率 × 技能系数
    // 100% 主体伤害之外，元素词缀再附加 20% 添头。
    public sealed class SkillDamageCalculatorTests
    {
        // ---------- 成长锚点 ----------

        [Theory]
        [InlineData(0, 0, 18f)]        // 18 + 1.8×0 + 6×0
        [InlineData(-5, -3, 18f)]      // 负等级/负环数按 0 处理
        [InlineData(1, 0, 19.8f)]      // 18 + 1.8
        [InlineData(10, 0, 36f)]       // 18 + 18
        [InlineData(99, 0, 196.2f)]    // 18 + 178.2
        [InlineData(1, 3, 37.8f)]      // 18 + 1.8 + 18
        [InlineData(50, 9, 162f)]      // 18 + 90 + 54
        [InlineData(99, 9, 250.2f)]    // 18 + 178.2 + 54
        public void SkillPower_FollowsEighteenPlusOnePointEightLevelPlusSixPerRing(int level, int ringsAbsorbed, float expected)
        {
            Assert.Equal(expected, SkillDamageCalculator.SkillPower(level, ringsAbsorbed), 3);
        }

        // ---------- 主公式 ----------

        [Fact]
        public void Calculate_ComposesSkillPowerWithScaleYearMasteryArchetypeAndCoeff()
        {
            var input = new SkillDamageInput
            {
                PlayerLevel = 10,
                RingsAbsorbed = 3,
                DmgScale = 2f,
                YearMultiplier = 1.45f,   // 万年魂环
                MasteryPct = 0.4f,        // 1 + 0.4/2 = 1.2
                ArchetypeMultiplier = 0.75f, // 防御/辅助系
                WuhunDmgMultiplier = 1f,
                SkillCoeff = 1.5f,
                PrimaryDamageType = "slash",
                Element = "",
                ElementBonusPct = 20f
            };

            // SkillPower(10, 3) = 18 + 18 + 18 = 54 -> ×2 = 108 -> ×1.45 = 156.6 -> ×1.2 = 187.92
            // -> ×0.75 = 140.94 -> ×1.0 -> ×1.5 = 211.41
            var result = SkillDamageCalculator.Calculate(input);
            Assert.Equal(211.41f, result.PrimaryDamage, 3);
            Assert.Equal("slash", result.PrimaryDamageType);
            Assert.Equal(0f, result.ElementBonusDamage, 3);
            Assert.Equal("", result.ElementType);
            Assert.Equal(211.41f, result.TotalDamage, 3);
        }

        [Theory]
        [InlineData("fire")]
        [InlineData("frost")]
        [InlineData("lightning")]
        [InlineData("poison")]
        public void Calculate_WithElementAffix_Keeps100PctPrimaryAndAdds20PctElementBonus(string element)
        {
            var input = new SkillDamageInput
            {
                PlayerLevel = 1,          // SkillPower = 19.8
                RingsAbsorbed = 0,
                DmgScale = 1f,
                YearMultiplier = 1f,
                MasteryPct = 0f,
                ArchetypeMultiplier = 1.15f, // Boss 武魂
                WuhunDmgMultiplier = 1f,
                SkillCoeff = 1f,
                PrimaryDamageType = "damage",
                Element = element,
                ElementBonusPct = 20f
            };

            // 19.8 × 1.15 = 22.77；元素添头 = 22.77 × 0.2 = 4.554
            var result = SkillDamageCalculator.Calculate(input);
            Assert.Equal(22.77f, result.PrimaryDamage, 3);
            Assert.Equal(4.554f, result.ElementBonusDamage, 3);
            Assert.Equal(element, result.ElementType);
            Assert.Equal(27.324f, result.TotalDamage, 3);
        }

        [Fact]
        public void Calculate_NormalizesPrimaryTypeAndClampsNegativeInputs()
        {
            var input = new SkillDamageInput
            {
                PlayerLevel = -10,
                RingsAbsorbed = -2,
                DmgScale = -1f,
                YearMultiplier = 0f,
                MasteryPct = -1f,
                ArchetypeMultiplier = 0f,
                WuhunDmgMultiplier = 0f,
                SkillCoeff = 1f,
                PrimaryDamageType = "  SLASH ",
                Element = "FIRE",
                ElementBonusPct = 25f
            };

            var result = SkillDamageCalculator.Calculate(input);
            Assert.Equal("slash", result.PrimaryDamageType);
            Assert.Equal("fire", result.ElementType);
            // dmg_scale 负数直接归零，主伤害必然是 0
            Assert.Equal(0f, result.PrimaryDamage, 3);
            Assert.Equal(0f, result.ElementBonusDamage, 3);
        }

        [Fact]
        public void Calculate_KeepsTenPercentFloorOnMultipliers()
        {
            var input = new SkillDamageInput
            {
                PlayerLevel = 0,
                RingsAbsorbed = 0,
                DmgScale = 1f,
                YearMultiplier = 0.01f,      // 兜底到 0.1
                MasteryPct = 0f,
                ArchetypeMultiplier = 0.01f, // 兜底到 0.1
                WuhunDmgMultiplier = 0f,     // 兜底到 0.1
                SkillCoeff = 1f,
                Element = "",
                ElementBonusPct = 0f
            };

            // 18 × 0.1 × 0.1 × 0.1 = 0.018
            var result = SkillDamageCalculator.Calculate(input);
            Assert.Equal(0.018f, result.PrimaryDamage, 4);
        }

        [Fact]
        public void Calculate_ClampsMasteryAtFullValue()
        {
            var input = new SkillDamageInput
            {
                PlayerLevel = 1,   // SkillPower = 19.8
                DmgScale = 1f,
                YearMultiplier = 1f,
                MasteryPct = 5f,   // 钳到 1 -> ×1.5
                ArchetypeMultiplier = 1f,
                WuhunDmgMultiplier = 1f,
                SkillCoeff = 1f,
                Element = ""
            };

            Assert.Equal(29.7f, SkillDamageCalculator.Calculate(input).PrimaryDamage, 3);
        }

        // 旧公式字段（DmgBase / DmgScaleFactor）已随切片 B 拆旧适配器彻底删除：
        // SkillDamageInput 只接受现行契约字段（SkillPower 成长锚点 + dmg_scale × 流派系数），
        // 任何旧字段回写都会直接编译报错，不再需要运行时“忽略旧字段”安全网。
        [Fact]
        public void Calculate_UsesSkillPowerGrowthAnchorOnly()
        {
            // 成长锚点：SkillPower(40, 3) = 18 + 1.8×40 + 6×3 = 108；dmg_scale=1.0、四系数均 1 → 主伤 = 108
            var input = new SkillDamageInput
            {
                PlayerLevel = 40,
                RingsAbsorbed = 3,
                DmgScale = 1.0f,
                YearMultiplier = 1f,
                MasteryPct = 0f,
                ArchetypeMultiplier = 1f,
                WuhunDmgMultiplier = 1f,
                SkillCoeff = 1f
            };

            Assert.Equal(108f, SkillDamageCalculator.Calculate(input).PrimaryDamage, 3);
        }

        // 流派系数直接决定手感：同一份技能表，弓 0.75 / 弩 1.15 必须真的拉开差距
        [Fact]
        public void Calculate_ArchetypeMultiplierScalesLinearly()
        {
            var baseline = new SkillDamageInput
            {
                PlayerLevel = 40, DmgScale = 1f, YearMultiplier = 1.30f,
                ArchetypeMultiplier = 1f, WuhunDmgMultiplier = 1f, SkillCoeff = 1f
            };
            var bow = new SkillDamageInput
            {
                PlayerLevel = 40, DmgScale = 1f, YearMultiplier = 1.30f,
                ArchetypeMultiplier = 0.75f, WuhunDmgMultiplier = 1f, SkillCoeff = 1f
            };
            var crossbow = new SkillDamageInput
            {
                PlayerLevel = 40, DmgScale = 1f, YearMultiplier = 1.30f,
                ArchetypeMultiplier = 1.15f, WuhunDmgMultiplier = 1f, SkillCoeff = 1f
            };

            float baseDmg = SkillDamageCalculator.Calculate(baseline).PrimaryDamage;
            Assert.Equal(baseDmg * 0.75f, SkillDamageCalculator.Calculate(bow).PrimaryDamage, 3);
            Assert.Equal(baseDmg * 1.15f, SkillDamageCalculator.Calculate(crossbow).PrimaryDamage, 3);
        }

        [Fact]
        public void Calculate_NullInputFallsBackToLvOneDefaults()
        {
            // 空输入 = 1 级 0 环（SkillPower 19.8）× dmg_scale 1 × 1 × 1
            var result = SkillDamageCalculator.Calculate(null);
            Assert.Equal(19.8f, result.PrimaryDamage, 3);
            Assert.Equal("damage", result.PrimaryDamageType);
            Assert.Equal("", result.ElementType);
        }

        // ---------- 类型/元素归一 ----------

        [Theory]
        [InlineData("slash", "slash")]
        [InlineData("  FIRE ", "fire")]
        [InlineData("pickaxe", "pickaxe")]
        [InlineData("", "damage")]
        [InlineData(null, "damage")]
        [InlineData("nonsense", "damage")]
        public void NormalizePrimaryType_FallsBackToDamage(string raw, string expected)
        {
            Assert.Equal(expected, SkillDamageCalculator.NormalizePrimaryType(raw));
        }

        [Theory]
        [InlineData("fire", "fire")]
        [InlineData("POISON", "poison")]
        [InlineData("slash", "")]
        [InlineData(null, "")]
        public void NormalizeElementAffix_OnlyAcceptsFourElements(string raw, string expected)
        {
            Assert.Equal(expected, SkillDamageCalculator.NormalizeElementAffix(raw));
        }

        [Fact]
        public void Calculate_ZeroElementBonusPctAddsNothing()
        {
            var input = new SkillDamageInput
            {
                PlayerLevel = 1, DmgScale = 1f, YearMultiplier = 1f,
                ArchetypeMultiplier = 1f, WuhunDmgMultiplier = 1f, SkillCoeff = 1f,
                Element = "fire", ElementBonusPct = 0f
            };

            var result = SkillDamageCalculator.Calculate(input);
            Assert.Equal(19.8f, result.PrimaryDamage, 3);
            Assert.Equal(0f, result.ElementBonusDamage, 3);
            Assert.Equal("fire", result.ElementType);
        }
    }
}
