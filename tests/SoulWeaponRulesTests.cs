using System;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // 锁死 v0.81.1 Bug #7（主伤被误判成斩击）与 Bug #9（双手倍率）的纯规则
    public sealed class SoulWeaponRulesTests
    {
        [Fact]
        public void MainDamageType_AllZero_ReturnsNoneInsteadOfSlash()
        {
            string main = SoulWeaponRules.MainDamageType(SoulWeaponRules.DamageVector.Empty);
            Assert.Equal(SoulWeaponRules.None, main);
            Assert.NotEqual("slash", main);
            Assert.False(SoulWeaponRules.IsKnownDamageType(main));
        }

        [Fact]
        public void MainDamageType_PicksLargestWeight_AndFirstWinsTies()
        {
            Assert.Equal("blunt", SoulWeaponRules.MainDamageType(new SoulWeaponRules.DamageVector(30f, 0f, 0f, 0f, 0f, 0f, 0f, 0f)));
            Assert.Equal("pierce", SoulWeaponRules.MainDamageType(new SoulWeaponRules.DamageVector(0f, 5f, 9f, 0f, 0f, 0f, 0f, 0f)));
            Assert.Equal("frost", SoulWeaponRules.MainDamageType(new SoulWeaponRules.DamageVector(0f, 0f, 0f, 0f, 12f, 0f, 0f, 0f)));
            Assert.Equal("spirit", SoulWeaponRules.MainDamageType(new SoulWeaponRules.DamageVector(0f, 0f, 0f, 0f, 0f, 0f, 0f, 7f)));
            // 平手：元素内部 fire → frost → poison → lightning → spirit；物理内部 blunt → slash → pierce；元素优先于物理（Q25）
            Assert.Equal("blunt", SoulWeaponRules.MainDamageType(new SoulWeaponRules.DamageVector(10f, 10f, 0f, 0f, 0f, 0f, 0f, 0f)));
            Assert.Equal("lightning", SoulWeaponRules.MainDamageType(new SoulWeaponRules.DamageVector(0f, 0f, 0f, 0f, 0f, 0f, 10f, 10f)));
            // 元素优先于物理：物理 == 元素平手时元素胜；物理只在严格更大时才胜
            Assert.Equal("fire", SoulWeaponRules.MainDamageType(new SoulWeaponRules.DamageVector(10f, 0f, 0f, 10f, 0f, 0f, 0f, 0f)));
            Assert.Equal("frost", SoulWeaponRules.MainDamageType(new SoulWeaponRules.DamageVector(0f, 0f, 10f, 0f, 10f, 0f, 0f, 0f)));
            Assert.Equal("fire", SoulWeaponRules.MainDamageType(new SoulWeaponRules.DamageVector(10f, 10f, 10f, 10f, 10f, 10f, 10f, 10f)));
            Assert.Equal("blunt", SoulWeaponRules.MainDamageType(new SoulWeaponRules.DamageVector(11f, 0f, 0f, 10f, 0f, 0f, 0f, 0f)));
        }

        [Fact]
        public void MainDamageType_NegativeOrZeroWeights_CountAsNoDamage()
        {
            Assert.Equal(SoulWeaponRules.None, SoulWeaponRules.MainDamageType(new SoulWeaponRules.DamageVector(-5f, 0f, 0f, 0f, 0f, 0f, 0f, 0f)));
        }

        [Fact]
        public void StaffFallback_KeepsAllSevenTiersNonSlash_AndAvoidsPureSpiritOnLivingMobs()
        {
            // 块 1（Bug 05）：档 4 霜球杖 / 档 6 唤灵杖属辅助档 ⇒ 不回退（None）
            var expected = new[] { "fire", "frost", "lightning", "fire", SoulWeaponRules.None, "lightning", SoulWeaponRules.None };
            for (int tier = 0; tier < expected.Length; tier++)
            {
                string type = SoulWeaponRules.FallbackDamageType("W10", tier);
                Assert.Equal(expected[tier], type);
                Assert.NotEqual("slash", type);
                Assert.NotEqual("spirit", type);
            }

            // 越界档位夹紧到首尾，不会落空
            Assert.Equal("fire", SoulWeaponRules.FallbackDamageType("W10", -3));
            Assert.Equal(SoulWeaponRules.None, SoulWeaponRules.FallbackDamageType("W10", 99));
            Assert.True(SoulWeaponRules.IsStaffSoul("W10"));
            Assert.False(SoulWeaponRules.IsStaffSoul("W01"));
        }

        [Fact]
        public void IsStaffSupportTier_W10Tiers4And6_AreSupportOnly()
        {
            // W10 档 4 霜球杖 / 档 6 唤灵杖 = 辅助档
            Assert.True(SoulWeaponRules.IsStaffSupportTier("W10", 4));
            Assert.True(SoulWeaponRules.IsStaffSupportTier("W10", 6));
            foreach (int tier in new[] { 0, 1, 2, 3, 5 })
                Assert.False(SoulWeaponRules.IsStaffSupportTier("W10", tier));

            // 越界档位夹紧（-3 → 0 false；99 → 6 true）
            Assert.False(SoulWeaponRules.IsStaffSupportTier("W10", -3));
            Assert.True(SoulWeaponRules.IsStaffSupportTier("W10", 99));

            // 非 W10（含 null / 空）一律 false
            Assert.False(SoulWeaponRules.IsStaffSupportTier("W01", 4));
            Assert.False(SoulWeaponRules.IsStaffSupportTier("W22", 6));
            Assert.False(SoulWeaponRules.IsStaffSupportTier(null, 4));
            Assert.False(SoulWeaponRules.IsStaffSupportTier("", 4));
        }

        [Fact]
        public void ResolveDamageType_UsesDetectedFirst_AndFallsBackForZeroedPrefabs()
        {
            // 原版 prefab 有伤害时沿用原版（W10 前 6 档的火/冰/雷不被改写）
            Assert.Equal("fire", SoulWeaponRules.ResolveDamageType("fire", "W10", 6));
            Assert.Equal("frost", SoulWeaponRules.ResolveDamageType("frost", "W10", 6));

            // 原版 prefab 伤害全 0（W10 唤灵杖 = 辅助档）时不再兜底注入伤害
            Assert.Equal(SoulWeaponRules.None, SoulWeaponRules.ResolveDamageType(SoulWeaponRules.None, "W10", 6));
            Assert.Equal(SoulWeaponRules.None, SoulWeaponRules.ResolveDamageType(null, "W10", 6));
            // 非辅助档仍走档位兜底表（现在原版数据不会触发全 0，纯规则仍保留兜底）
            Assert.Equal("lightning", SoulWeaponRules.ResolveDamageType(SoulWeaponRules.None, "W10", 2));

            // 双手锤/斧/剑：全 0 时兜底为钝/斩
            Assert.Equal("blunt", SoulWeaponRules.ResolveDamageType(SoulWeaponRules.None, "W21", 0));
            Assert.Equal("slash", SoulWeaponRules.ResolveDamageType(SoulWeaponRules.None, "W19", 0));
            Assert.Equal("slash", SoulWeaponRules.ResolveDamageType(SoulWeaponRules.None, "W20", 0));

            // 其他武魂（兽魂/工具等）不猜类型，保持空
            Assert.Equal(SoulWeaponRules.None, SoulWeaponRules.ResolveDamageType(SoulWeaponRules.None, "B01", 0));
        }

        [Fact]
        public void BuildWeaponDamageVector_StaffSupportTiers_InjectsNoDamage()
        {
            // 块 1（Bug 05）：辅助档（4 霜球杖 / 6 唤灵杖）无论 detected 为何、伤害量多少，均不注入伤害
            foreach (int tier in new[] { 4, 6 })
            {
                foreach (string detected in new[] { SoulWeaponRules.None, null, "frost", "lightning", "spirit", "blunt" })
                {
                    foreach (float amount in new[] { 1f, 100f, 137.5f })
                    {
                        var vec = SoulWeaponRules.BuildWeaponDamageVector(detected, "W10", tier, amount);
                        Assert.Equal(0f, vec.Total, 3);
                        Assert.Equal(0f, vec.BluntValue, 4);
                        Assert.Equal(0f, vec.SlashValue, 4);
                        Assert.Equal(0f, vec.PierceValue, 4);
                        Assert.Equal(0f, vec.FireValue, 4);
                        Assert.Equal(0f, vec.FrostValue, 4);
                        Assert.Equal(0f, vec.PoisonValue, 4);
                        Assert.Equal(0f, vec.LightningValue, 4);
                        Assert.Equal(0f, vec.SpiritValue, 4);
                    }
                }
            }

            // 非辅助档不受影响：档 0 原版火仍 100% 火
            var fireStaff = SoulWeaponRules.BuildWeaponDamageVector(SoulWeaponRules.Fire, "W10", 0, 100f);
            Assert.Equal(100f, fireStaff.FireValue, 3);
            Assert.Equal(0f, fireStaff.SpiritValue, 3);
        }

        // §6：15 把多分量 prefab（源 8 口径 + 工具分量）→ D=100 时的期望分量（数据来源 spec §2.6 / D14 raw_item_upgrade.json）
        private static (string Name, string SoulId, int Tier, float B, float Sl, float P, float Fi, float Fr, float Po, float Li, float Sp, float Chop, float Pick, string Main, float[] Exp)[] ProportionalCases()
        {
            return new[]
            {
                ("SwordSilver", "W01", 3, 0f, 75f, 0f, 0f, 0f, 0f, 0f, 30f, 0f, 0f, SoulWeaponRules.Slash,
                    new[] { 0f, 71.428571f, 0f, 0f, 0f, 0f, 0f, 28.571429f }),
                ("SwordMistwalker", "W01", 5, 0f, 75f, 0f, 0f, 40f, 0f, 0f, 0f, 0f, 0f, SoulWeaponRules.Slash,
                    new[] { 0f, 65.217391f, 0f, 0f, 34.782609f, 0f, 0f, 0f }),
                ("MaceSilver", "W03", 3, 35f, 0f, 0f, 0f, 40f, 0f, 0f, 20f, 0f, 0f, SoulWeaponRules.Frost,
                    new[] { 36.842105f, 0f, 0f, 0f, 42.105263f, 0f, 0f, 21.052632f }),
                ("MaceNeedle", "W03", 4, 50f, 0f, 45f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, SoulWeaponRules.Blunt,
                    new[] { 52.631579f, 0f, 47.368421f, 0f, 0f, 0f, 0f, 0f }),
                ("AtgeirHimminAfl", "W05", 4, 0f, 0f, 85f, 0f, 0f, 0f, 40f, 0f, 0f, 0f, SoulWeaponRules.Pierce,
                    new[] { 0f, 0f, 68f, 0f, 0f, 0f, 32f, 0f }),
                ("KnifeSilver", "W06", 3, 0f, 25f, 25f, 0f, 0f, 0f, 0f, 12f, 0f, 0f, SoulWeaponRules.Slash,
                    new[] { 0f, 40.322581f, 40.322581f, 0f, 0f, 0f, 0f, 19.354839f }),
                ("KnifeGold", "W06", 7, 0f, 75f, 75f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, SoulWeaponRules.Slash,
                    new[] { 0f, 50f, 50f, 0f, 0f, 0f, 0f, 0f }),
                ("BowDraugrFang", "W07", 3, 0f, 0f, 47f, 0f, 0f, 5f, 0f, 0f, 0f, 0f, SoulWeaponRules.Pierce,
                    new[] { 0f, 0f, 90.384615f, 0f, 0f, 9.615385f, 0f, 0f }),
                ("BowSpineSnap", "W07", 4, 0f, 0f, 72f, 0f, 0f, 0f, 0f, 5f, 0f, 0f, SoulWeaponRules.Pierce,
                    new[] { 0f, 0f, 93.506494f, 0f, 0f, 0f, 0f, 6.493506f }),
                ("BowGold", "W07", 6, 0f, 0f, 100f, 0f, 0f, 0f, 0f, 10f, 0f, 0f, SoulWeaponRules.Pierce,
                    new[] { 0f, 0f, 90.909091f, 0f, 0f, 0f, 0f, 9.090909f }),
                ("StaffFireball", "W10", 0, 120f, 0f, 0f, 120f, 0f, 0f, 0f, 0f, 0f, 0f, SoulWeaponRules.Fire,
                    new[] { 50f, 0f, 0f, 50f, 0f, 0f, 0f, 0f }),
                ("StaffClusterbomb", "W10", 3, 12f, 0f, 0f, 12f, 0f, 0f, 0f, 0f, 0f, 0f, SoulWeaponRules.Fire,
                    new[] { 50f, 0f, 0f, 50f, 0f, 0f, 0f, 0f }),
                ("AxeJotunBane", "W02", 6, 0f, 80f, 0f, 0f, 0f, 40f, 0f, 0f, 70f, 0f, SoulWeaponRules.Slash,
                    new[] { 0f, 66.666667f, 0f, 0f, 0f, 33.333333f, 0f, 0f }),
                ("BattleaxeCrystal", "W20", 2, 0f, 90f, 0f, 0f, 0f, 0f, 0f, 30f, 50f, 0f, SoulWeaponRules.Slash,
                    new[] { 0f, 75f, 0f, 0f, 0f, 0f, 0f, 25f }),
                ("SledgeStagbreaker", "W21", 1, 20f, 0f, 5f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, SoulWeaponRules.Blunt,
                    new[] { 80f, 0f, 20f, 0f, 0f, 0f, 0f, 0f }),
            };
        }

        [Fact]
        public void BuildWeaponDamageVector_ProportionalSplit_MatchesPrefabRatios()
        {
            const float total = 100f;
            foreach (var c in ProportionalCases())
            {
                var src = new SoulWeaponRules.DamageVector(c.B, c.Sl, c.P, c.Fi, c.Fr, c.Po, c.Li, c.Sp, c.Chop, c.Pick);
                var vec = SoulWeaponRules.BuildWeaponDamageVector(src, c.SoulId, c.Tier, total);
                float[] got = { vec.BluntValue, vec.SlashValue, vec.PierceValue, vec.FireValue, vec.FrostValue, vec.PoisonValue, vec.LightningValue, vec.SpiritValue };
                for (int i = 0; i < 8; i++) Assert.Equal(c.Exp[i], got[i], 3);
                Assert.Equal(total, vec.Total, 3);
                Assert.Equal(c.Chop > 0f ? total : 0f, vec.ChopValue, 3);
                Assert.Equal(c.Pick > 0f ? total : 0f, vec.PickaxeValue, 3);
                Assert.Equal(c.Main, SoulWeaponRules.MainDamageType(vec));
            }
        }

        [Fact]
        public void BuildWeaponDamageVector_ProportionalSplit_ConservesTotal()
        {
            foreach (var c in ProportionalCases())
            {
                var src = new SoulWeaponRules.DamageVector(c.B, c.Sl, c.P, c.Fi, c.Fr, c.Po, c.Li, c.Sp, c.Chop, c.Pick);
                foreach (float d in new[] { 1f, 7.735f, 137.5f, 45.3f })
                {
                    var vec = SoulWeaponRules.BuildWeaponDamageVector(src, c.SoulId, c.Tier, d);
                    Assert.Equal(d, vec.Total, 3);
                    Assert.Equal(c.Chop > 0f ? d : 0f, vec.ChopValue, 3);
                    Assert.Equal(c.Pick > 0f ? d : 0f, vec.PickaxeValue, 3);
                }
            }
        }

        [Fact]
        public void BuildWeaponDamageVector_AllZeroSource_FallsBackToTierTable()
        {
            var empty = SoulWeaponRules.DamageVector.Empty;
            var w21 = SoulWeaponRules.BuildWeaponDamageVector(empty, "W21", 0, 100f);
            Assert.Equal(100f, w21.BluntValue, 3);
            Assert.Equal(100f, w21.Total, 3);
            var w19 = SoulWeaponRules.BuildWeaponDamageVector(empty, "W19", 0, 100f);
            Assert.Equal(100f, w19.SlashValue, 3);
            var w20 = SoulWeaponRules.BuildWeaponDamageVector(empty, "W20", 0, 100f);
            Assert.Equal(100f, w20.SlashValue, 3);
            foreach (string soul in new[] { "W16", "W17" })
                Assert.Equal(0f, SoulWeaponRules.BuildWeaponDamageVector(empty, soul, 0, 100f).Total, 3);
            // 辅助档即便 source 有值也不注入伤害；总伤 <= 0 ⇒ Empty
            var supportSrc = new SoulWeaponRules.DamageVector(120f, 0f, 0f, 120f, 0f, 0f, 0f, 0f);
            foreach (int tier in new[] { 4, 6 })
                Assert.Equal(0f, SoulWeaponRules.BuildWeaponDamageVector(supportSrc, "W10", tier, 100f).Total, 3);
            Assert.Equal(0f, SoulWeaponRules.BuildWeaponDamageVector(supportSrc, "W10", 0, 0f).Total, 3);
        }

        [Fact]
        public void BuildWeaponDamageVector_LegacyOverload_StillSingleType()
        {
            var blunt = SoulWeaponRules.BuildWeaponDamageVector(SoulWeaponRules.Blunt, "W03", 0, 100f);
            Assert.Equal(100f, blunt.BluntValue, 3);
            Assert.Equal(100f, blunt.Total, 3);
            Assert.Equal("blunt", SoulWeaponRules.MainDamageType(blunt));
            // 旧重载带源工具分量：仍等值工具分量、8 口径 100% 主伤
            var axe = SoulWeaponRules.BuildWeaponDamageVector(SoulWeaponRules.Slash, "W02", 0, 100f, 20f, 0f);
            Assert.Equal(100f, axe.SlashValue, 3);
            Assert.Equal(100f, axe.ChopValue, 3);
            // 未知 detected ⇒ 走兜底；辅助档仍零伤害
            var fallback = SoulWeaponRules.BuildWeaponDamageVector(SoulWeaponRules.None, "W21", 0, 100f);
            Assert.Equal(100f, fallback.BluntValue, 3);
            Assert.Equal(0f, SoulWeaponRules.BuildWeaponDamageVector(SoulWeaponRules.None, "W10", 6, 100f).Total, 3);
            Assert.Equal(0f, SoulWeaponRules.BuildWeaponDamageVector(SoulWeaponRules.Spirit, "W10", 6, 100f).Total, 3);
        }

        [Fact]
        public void ToVector_MapsEachOfEightDamageTypes()
        {
            var cases = new[]
            {
                ("blunt", 0), ("slash", 1), ("pierce", 2), ("fire", 3),
                ("frost", 4), ("poison", 5), ("lightning", 6), ("spirit", 7)
            };
            foreach (var (type, slot) in cases)
            {
                var v = SoulWeaponRules.ToVector(type, 42f);
                float[] weights =
                {
                    v.BluntValue, v.SlashValue, v.PierceValue, v.FireValue,
                    v.FrostValue, v.PoisonValue, v.LightningValue, v.SpiritValue
                };
                for (int i = 0; i < weights.Length; i++)
                {
                    Assert.Equal(i == slot ? 42f : 0f, weights[i], 3);
                }
                Assert.Equal(42f, v.Total, 3);
                Assert.Equal(type, SoulWeaponRules.MainDamageType(v));
            }

            Assert.Equal(0f, SoulWeaponRules.ToVector(SoulWeaponRules.None, 42f).Total, 3);
            Assert.Equal(0f, SoulWeaponRules.ToVector("blunt", 0f).Total, 3);
        }

        [Fact]
        public void ScaleDamage_AppliesTwoHandedPanelAndGrowthMultipliers()
        {
            // 单手（1.00 / 1.00）＝原公式
            Assert.Equal(18f, SoulWeaponRules.ScaleDamage(8f, 10f, 1f, 1f), 3);
            // 双手旧口径（1.35 / 1.20）：(8 + 10×1.20) × 1.35 = 27.0
            Assert.Equal(27f, SoulWeaponRules.ScaleDamage(8f, 10f, 1.35f, 1.20f), 3);
            // 双手现行口径（1.35 / 1.25，data/wuhun.csv + ADR-0007）：(8 + 12.5) × 1.35 = 27.675
            Assert.Equal(27.675f, SoulWeaponRules.ScaleDamage(8f, 10f, 1.35f, 1.25f), 3);
            // 面板倍率只放大总量，成长倍率只放大成长项
            Assert.Equal(16.2f, SoulWeaponRules.ScaleDamage(0f, 10f, 1.35f, 1.20f), 3);
            Assert.Equal(12f, SoulWeaponRules.ScaleDamage(0f, 10f, 1f, 1.20f), 3);
            Assert.Equal(13.5f, SoulWeaponRules.ScaleDamage(10f, 0f, 1.35f, 1.20f), 3);
        }

        [Fact]
        public void FoodSoulW22_AlwaysHasZeroWeaponDamage_AndDoesNotAutoEquipOnSummon()
        {
            Assert.True(SoulWeaponRules.IsFoodUtilitySoul("W22"));
            Assert.False(SoulWeaponRules.IsFoodUtilitySoul("W01"));
            Assert.False(SoulWeaponRules.ShouldAutoEquipOnSummon("W22"));
            Assert.True(SoulWeaponRules.ShouldAutoEquipOnSummon("W01"));

            // 即使原版模板检测到打击类型（例如酒杯有钝击），W22 也必须清零面板伤害
            var vec = SoulWeaponRules.BuildWeaponDamageVector(SoulWeaponRules.Blunt, "W22", 0, 120f);
            Assert.Equal(0f, vec.Total, 3);
            Assert.Equal(0f, vec.BluntValue, 3);
            Assert.Equal(0f, vec.SlashValue, 3);
        }

        [Fact]
        public void ScaleDamage_TreatsNonPositiveMultipliersAsNeutral_AndClampsNegative()
        {
            Assert.Equal(18f, SoulWeaponRules.ScaleDamage(8f, 10f, 0f, 0f), 3);
            Assert.Equal(18f, SoulWeaponRules.ScaleDamage(8f, 10f, -1f, -1f), 3);
            Assert.Equal(0f, SoulWeaponRules.ScaleDamage(-100f, 10f, 1f, 1f), 3);
        }
    }
}
