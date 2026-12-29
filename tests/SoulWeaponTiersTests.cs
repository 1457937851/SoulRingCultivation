using System;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // 锁死「器武魂档位 prefab 表」与「SoulModels 中文模型名表」的索引对齐，防止 v0.81.1 的 W21 0/1 档名模颠倒复发
    public sealed class SoulWeaponTiersTests
    {
        [Fact]
        public void EverySoulModelTierCount_MatchesPrefabTierTable()
        {
            foreach (var def in WuhunData.Embedded)
            {
                int nameCount = SoulModels.Count(def.Id);
                if (nameCount == 0) continue; // 兽魂 / Boss 魂没有模型档位

                int weaponCount = SoulWeaponTiers.WeaponCount(def.Id);
                int armorCount = SoulWeaponTiers.ArmorCount(def.Id);

                Assert.True(weaponCount > 0 ^ armorCount > 0, def.Id + " 必须且只能落在武器档位表或护甲档位表之一");
                Assert.Equal(nameCount, Math.Max(weaponCount, armorCount));
            }
        }

        [Fact]
        public void W21_TwoHandedHammer_FirstTwoTiers_AlignWithSoulModelNames()
        {
            // SoulModels: {"木巨锤", "鹿角巨锤", "铁巨锤", "灭世者", "金巨锤"}
            Assert.Equal("木巨锤", SoulModels.NameAt("W21", 0));
            Assert.Equal("SledgeWood", SoulWeaponTiers.WeaponPrefabAt("W21", 0));

            Assert.Equal("鹿角巨锤", SoulModels.NameAt("W21", 1));
            Assert.Equal("SledgeStagbreaker", SoulWeaponTiers.WeaponPrefabAt("W21", 1));

            Assert.Equal(
                new[] { "SledgeWood", "SledgeStagbreaker", "SledgeIron", "SledgeDemolisher", "SledgeGold" },
                SoulWeaponTiers.WeaponFor("W21"));
        }

        [Fact]
        public void W19_W20_TwoHandedTierOrder_StaysAligned()
        {
            Assert.Equal(
                new[] { "THSwordWood", "THSwordKrom", "THSwordSlayer", "THSwordGold" },
                SoulWeaponTiers.WeaponFor("W19"));
            Assert.Equal("木巨剑", SoulModels.NameAt("W19", 0));
            Assert.Equal("金巨剑", SoulModels.NameAt("W19", 3));

            Assert.Equal(
                new[] { "BattleaxeWood", "Battleaxe", "BattleaxeCrystal", "BattleaxeBlackmetal", "BattleaxeSkullSplittur", "BattleaxeGold" },
                SoulWeaponTiers.WeaponFor("W20"));
            Assert.Equal("木战斧", SoulModels.NameAt("W20", 0));
            Assert.Equal("金战斧", SoulModels.NameAt("W20", 5));
        }

        [Fact]
        public void W22_FoodSoul_UsesVanillaTankardAsItsOnlyAppearance()
        {
            // 第 56 武魂灵肴鼎：原版酒杯（Tankard）外观，单档不分品阶
            Assert.Equal(1, SoulModels.Count("W22"));
            Assert.Equal("灵肴鼎", SoulModels.NameAt("W22", 0));
            Assert.Equal(new[] { "Tankard" }, SoulWeaponTiers.WeaponFor("W22"));
            Assert.Equal("Tankard", SoulWeaponTiers.WeaponPrefabAt("W22", 0));
            Assert.Equal("Tankard", SoulWeaponTiers.WeaponPrefabAt("W22", 13));
            Assert.Equal("Tankard", SoulWeaponTiers.WeaponPrefabForLevel("W22", 1));
            Assert.Equal("Tankard", SoulWeaponTiers.WeaponPrefabForLevel("W22", 99));
            Assert.Equal(0, SoulModels.RollModelTier("W22", null));
            Assert.Equal("灵肴鼎", SoulModels.ResolveSoulName("W22", "weapon", 0));
            Assert.Equal(0, SoulWeaponTiers.ArmorCount("W22"));
        }

        [Fact]
        public void W18_ShieldTiers_DisplayNamesPairWithPrefabsTierByTier()
        {
            // 盾波 N3（2026-12-02 清尾波补锁）：14 档「SoulModels.ZhNames 显示名 ↔ SoulWeaponTiers prefab 名」
            // 逐档钉死。姊妹锁 EverySoulModelTierCount_MatchesPrefabTierTable 只锁**长度**，重排 / 换档
            // （如 T3 铁方盾→骨塔盾）只要两侧同步改长度仍会全绿；本表把配对写死，任一侧单独改就红
            // （v0.81.1 W21 名模颠倒 Bug #8 同族防复发）。
            var expected = new (string Display, string Prefab)[]
            {
                ("木盾", "ShieldWood"),
                ("铁箍盾", "ShieldBanded"),
                ("青铜圆盾", "ShieldBronzeBuckler"),
                ("骨塔盾", "ShieldBoneTower"),          // 2026-12-02 由铁方盾（ShieldIronSquare）换入
                ("铁圆盾", "ShieldIronBuckler"),
                ("铁塔盾", "ShieldIronTower"),
                ("银盾", "ShieldSilver"),
                ("黑金属盾", "ShieldBlackmetal"),
                ("黑金属塔盾", "ShieldBlackmetalTower"),
                ("蛇鳞盾", "ShieldSerpentscale"),
                ("甲壳盾", "ShieldCarapace"),
                ("甲壳圆盾", "ShieldCarapaceBuckler"),
                ("火金属盾", "ShieldFlametal"),
                ("金盾", "ShieldGold"),
            };

            Assert.Equal(14, expected.Length);
            Assert.Equal(expected.Length, SoulModels.Count("W18"));
            Assert.Equal(expected.Length, SoulWeaponTiers.WeaponCount("W18"));
            Assert.Equal(0, SoulWeaponTiers.ArmorCount("W18"));
            for (int i = 0; i < expected.Length; i++)
            {
                Assert.Equal(expected[i].Display, SoulModels.NameAt("W18", i));
                Assert.Equal(expected[i].Prefab, SoulWeaponTiers.WeaponPrefabAt("W18", i));
            }
        }

        [Fact]
        public void TierIndexForLevel_MatchesLegacyFormula_AndClampsEdges()
        {
            Assert.Equal(-1, SoulWeaponTiers.TierIndexForLevel("B01", 50)); // 兽魂没有武器档位
            Assert.Equal(-1, SoulWeaponTiers.TierIndexForLevel("W09", 50)); // 已移除的 W09
            Assert.Equal(-1, SoulWeaponTiers.TierIndexForLevel("W11", 50)); // 护甲武魂没有武器档位
            Assert.Null(SoulWeaponTiers.WeaponPrefabForLevel("W11", 50));   // 不会误越界下标
            Assert.Equal(0, SoulWeaponTiers.TierIndexForLevel("W21", -5));
            Assert.Equal(0, SoulWeaponTiers.TierIndexForLevel("W21", 0));
            Assert.Equal(0, SoulWeaponTiers.TierIndexForLevel("W21", 1));
            Assert.Equal(1, SoulWeaponTiers.TierIndexForLevel("W21", 20));
            Assert.Equal(2, SoulWeaponTiers.TierIndexForLevel("W21", 40));
            Assert.Equal(3, SoulWeaponTiers.TierIndexForLevel("W21", 60));
            Assert.Equal(4, SoulWeaponTiers.TierIndexForLevel("W21", 100));
            Assert.Equal("SledgeWood", SoulWeaponTiers.WeaponPrefabForLevel("W21", 1));
            Assert.Equal("SledgeGold", SoulWeaponTiers.WeaponPrefabForLevel("W21", 100));
        }

        [Fact]
        public void ArmorTierTables_StayAlignedWithSoulModelNames()
        {
            Assert.Equal(8, SoulWeaponTiers.ArmorCount("W11"));
            Assert.Equal("HelmetLeather", SoulWeaponTiers.ArmorPrefabAt("W11", 0));
            Assert.Equal("HelmetDNHeavy", SoulWeaponTiers.ArmorPrefabAt("W11", 7));
            Assert.Equal("ArmorLeatherChest", SoulWeaponTiers.ArmorPrefabAt("W12", 0));
            Assert.Equal("ArmorLeatherLegs", SoulWeaponTiers.ArmorPrefabAt("W13", 0));
            Assert.Equal("HelmetLeather", SoulWeaponTiers.ArmorPrefabForLevel("W11", 1));
            Assert.Equal(SoulWeaponTiers.ArmorPrefabAt("W11", SoulWeaponTiers.TierIndexForLevel(8, 50)), SoulWeaponTiers.ArmorPrefabForLevel("W11", 50));
            Assert.Null(SoulWeaponTiers.ArmorPrefabAt("W01", 0));
            Assert.Null(SoulWeaponTiers.WeaponPrefabAt("B01", 0));
        }
    }
}
