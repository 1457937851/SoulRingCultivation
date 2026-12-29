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
            // 平手时按 blunt → slash → pierce → … → spirit 的顺序取先出现的
            Assert.Equal("blunt", SoulWeaponRules.MainDamageType(new SoulWeaponRules.DamageVector(10f, 10f, 0f, 0f, 0f, 0f, 0f, 0f)));
            Assert.Equal("lightning", SoulWeaponRules.MainDamageType(new SoulWeaponRules.DamageVector(0f, 0f, 0f, 0f, 0f, 0f, 10f, 10f)));
        }

        [Fact]
        public void MainDamageType_NegativeOrZeroWeights_CountAsNoDamage()
        {
            Assert.Equal(SoulWeaponRules.None, SoulWeaponRules.MainDamageType(new SoulWeaponRules.DamageVector(-5f, 0f, 0f, 0f, 0f, 0f, 0f, 0f)));
        }

        [Fact]
        public void StaffFallback_KeepsAllSevenTiersNonSlash_AndAvoidsPureSpiritOnLivingMobs()
        {
            var expected = new[] { "fire", "frost", "lightning", "fire", "frost", "lightning", "lightning" };
            for (int tier = 0; tier < expected.Length; tier++)
            {
                string type = SoulWeaponRules.FallbackDamageType("W10", tier);
                Assert.Equal(expected[tier], type);
                Assert.NotEqual("slash", type);
                Assert.NotEqual("spirit", type);
            }

            // 越界档位夹紧到首尾，不会落空
            Assert.Equal("fire", SoulWeaponRules.FallbackDamageType("W10", -3));
            Assert.Equal("lightning", SoulWeaponRules.FallbackDamageType("W10", 99));
            Assert.True(SoulWeaponRules.IsStaffSoul("W10"));
            Assert.False(SoulWeaponRules.IsStaffSoul("W01"));
        }

        [Fact]
        public void ResolveDamageType_UsesDetectedFirst_AndFallsBackForZeroedPrefabs()
        {
            // 原版 prefab 有伤害时沿用原版（W10 前 6 档的火/冰/雷不被改写）
            Assert.Equal("fire", SoulWeaponRules.ResolveDamageType("fire", "W10", 6));
            Assert.Equal("frost", SoulWeaponRules.ResolveDamageType("frost", "W10", 6));

            // 原版 prefab 伤害全 0（W10 唤灵杖）时按档位兜底为雷电主伤，既非斩击也非纯 Spirit
            Assert.Equal("lightning", SoulWeaponRules.ResolveDamageType(SoulWeaponRules.None, "W10", 6));
            Assert.Equal("lightning", SoulWeaponRules.ResolveDamageType(null, "W10", 6));

            // 双手锤/斧/剑：全 0 时兜底为钝/斩
            Assert.Equal("blunt", SoulWeaponRules.ResolveDamageType(SoulWeaponRules.None, "W21", 0));
            Assert.Equal("slash", SoulWeaponRules.ResolveDamageType(SoulWeaponRules.None, "W19", 0));
            Assert.Equal("slash", SoulWeaponRules.ResolveDamageType(SoulWeaponRules.None, "W20", 0));

            // 其他武魂（兽魂/工具等）不猜类型，保持空
            Assert.Equal(SoulWeaponRules.None, SoulWeaponRules.ResolveDamageType(SoulWeaponRules.None, "B01", 0));
        }

        [Fact]
        public void BuildWeaponDamageVector_StaffSpiritCaller_DealsNonZeroLivingDamagePlusSpirit_NotSlash()
        {
            // W10 第 7 档 StaffSpiritCaller：原版 m_damages 全 0
            var vec = SoulWeaponRules.BuildWeaponDamageVector(SoulWeaponRules.None, "W10", 6, 100f);
            Assert.Equal(100f, vec.Total, 3);
            Assert.Equal(80f, vec.LightningValue, 3);
            Assert.Equal(20f, vec.SpiritValue, 3);
            Assert.Equal(0f, vec.SlashValue, 3);
            Assert.Equal("lightning", SoulWeaponRules.MainDamageType(vec));
            // 活体怪免疫 Spirit：非 Spirit 主伤必须严格 > 0，保证不造成 0 伤
            Assert.True(vec.Total - vec.SpiritValue > 0f);

            // 若原版检测到纯 Spirit，同样升级为雷电主伤 + 精神添头
            var fromPureSpirit = SoulWeaponRules.BuildWeaponDamageVector(SoulWeaponRules.Spirit, "W10", 6, 100f);
            Assert.Equal(80f, fromPureSpirit.LightningValue, 3);
            Assert.Equal(20f, fromPureSpirit.SpiritValue, 3);

            // 前 6 档有火/冰/雷原版伤害时原样保持 100%
            var fireStaff = SoulWeaponRules.BuildWeaponDamageVector(SoulWeaponRules.Fire, "W10", 0, 100f);
            Assert.Equal(100f, fireStaff.FireValue, 3);
            Assert.Equal(0f, fireStaff.SpiritValue, 3);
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
