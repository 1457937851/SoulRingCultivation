using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // 器武魂「档位 → 原版 prefab」映射（纯规则，零 Unity 依赖，供 SkillSystem 与 xUnit 共用）
    // 顺序必须与 SoulModels.ZhNames 的中文模型名一一对应；tests/SoulWeaponTiersTests.cs 会锁死这一点，
    // 避免 SkillSystem（prefab）与 SoulModels（显示名）再次漂移（v0.81.1 的 W21 0/1 档名模颠倒 Bug #8）。
    public static class SoulWeaponTiers
    {
        private static readonly Dictionary<string, string[]> WeaponTierMap = new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            { "W01", new[] { "SwordWood", "SwordBronze", "SwordIron", "SwordSilver", "SwordBlackmetal", "SwordMistwalker", "SwordNiedhogg", "SwordGold" } },
            { "W02", new[] { "AxeStone", "AxeWood", "AxeFlint", "AxeBronze", "AxeIron", "AxeBlackMetal", "AxeJotunBane", "AxeBerzerkr", "AxeGold" } },
            { "W03", new[] { "MaceWood", "MaceBronze", "MaceIron", "MaceSilver", "MaceNeedle", "MaceEldner", "MaceGold" } },
            { "W04", new[] { "SpearFlint", "SpearWood", "SpearBronze", "SpearElderbark", "SpearWolfFang", "SpearCarapace", "SpearSplitner", "SpearGold" } },
            { "W05", new[] { "AtgeirWood", "AtgeirBronze", "AtgeirIron", "AtgeirBlackmetal", "AtgeirHimminAfl", "AtgeirGold" } },
            { "W06", new[] { "KnifeWood", "KnifeFlint", "KnifeCopper", "KnifeSilver", "KnifeBlackMetal", "KnifeSkollAndHati", "KnifeChitin", "KnifeGold" } },
            { "W07", new[] { "Bow", "BowFineWood", "BowHuntsman", "BowDraugrFang", "BowSpineSnap", "BowAshlands", "BowGold" } },
            { "W08", new[] { "CrossbowArbalest", "CrossbowRipper", "CrossbowGold" } },
            { "W10", new[] { "StaffFireball", "StaffIceShards", "StaffLightning", "StaffClusterbomb", "StaffFrostOrbs", "StaffThunderBlood", "StaffSpiritCaller" } },
            { "W11", new string[0] }, { "W12", new string[0] }, { "W13", new string[0] },
            { "W15", new[] { "PickaxeStone", "PickaxeAntler", "PickaxeBronze", "PickaxeIron", "PickaxeBlackMetal" } },
            { "W16", new[] { "Hammer" } },
            { "W17", new[] { "Cultivator" } },
            // 第 3 档（T3）由原版铁方盾改为骨塔盾 ShieldBoneTower（2026-12-02 尘拍板：黑森林可造、塔盾类=无弹反，
            // 填上“黑森林没有盾可用”的空档）；T3 仍属无弹反底座，非弹反四档分组不变。
            { "W18", new[] { "ShieldWood", "ShieldBanded", "ShieldBronzeBuckler", "ShieldBoneTower", "ShieldIronBuckler", "ShieldIronTower", "ShieldSilver", "ShieldBlackmetal", "ShieldBlackmetalTower", "ShieldSerpentscale", "ShieldCarapace", "ShieldCarapaceBuckler", "ShieldFlametal", "ShieldGold" } },
            { "W19", new[] { "THSwordWood", "THSwordKrom", "THSwordSlayer", "THSwordGold" } },
            { "W20", new[] { "BattleaxeWood", "Battleaxe", "BattleaxeCrystal", "BattleaxeBlackmetal", "BattleaxeSkullSplittur", "BattleaxeGold" } },
            // Bug #8：0 档必须是木巨锤（SledgeWood）、1 档才是鹿角巨锤（SledgeStagbreaker），与 SoulModels 对齐
            { "W21", new[] { "SledgeWood", "SledgeStagbreaker", "SledgeIron", "SledgeDemolisher", "SledgeGold" } },
            // 第 56 武魂灵肴鼎：原版酒杯（Tankard）非战斗饮具，全档位只有一个外观，零平砍/零格挡
            { "W22", new[] { "Tankard" } },
        };

        private static readonly Dictionary<string, string[]> ArmorTierMap = new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            { "W11", new[] { "HelmetLeather", "HelmetBronze", "HelmetIron", "HelmetDrake", "HelmetPadded", "HelmetCarapace", "HelmetFlametal", "HelmetDNHeavy" } },
            { "W12", new[] { "ArmorLeatherChest", "ArmorBronzeChest", "ArmorIronChest", "ArmorWolfChest", "ArmorPaddedCuirass", "ArmorCarapaceChest", "ArmorFlametalChest", "ArmorDeepNorthHeavyChest" } },
            { "W13", new[] { "ArmorLeatherLegs", "ArmorBronzeLegs", "ArmorIronLegs", "ArmorWolfLegs", "ArmorPaddedGreaves", "ArmorCarapaceLegs", "ArmorFlametalLegs", "ArmorDeepNorthHeavylegs" } },
        };

        public static IReadOnlyDictionary<string, string[]> Weapon { get { return WeaponTierMap; } }
        public static IReadOnlyDictionary<string, string[]> Armor { get { return ArmorTierMap; } }

        public static string[] WeaponFor(string soulId)
        {
            if (string.IsNullOrEmpty(soulId)) return null;
            string[] tiers;
            return WeaponTierMap.TryGetValue(soulId, out tiers) ? tiers : null;
        }

        public static string[] ArmorFor(string soulId)
        {
            if (string.IsNullOrEmpty(soulId)) return null;
            string[] tiers;
            return ArmorTierMap.TryGetValue(soulId, out tiers) ? tiers : null;
        }

        public static int WeaponCount(string soulId)
        {
            var tiers = WeaponFor(soulId);
            return tiers == null ? 0 : tiers.Length;
        }

        public static int ArmorCount(string soulId)
        {
            var tiers = ArmorFor(soulId);
            return tiers == null ? 0 : tiers.Length;
        }

        // 等级 → 档位索引（按档位总数与等级计算，1 级落在 0 档、100 级封顶）
        public static int TierIndexForLevel(int tierCount, int level)
        {
            if (tierCount <= 0) return -1;
            int idx = (int)(level * tierCount / 100f);
            return Math.Clamp(idx, 0, tierCount - 1);
        }

        // 等级 → 武器档位索引（1 级落在 0 档、100 级封顶）。m8-cleanup：宿主侧旧 TierIndex(soulId,level)
        // 已删（档位自 0.18.0 起由觉醒定死），本公式与下方 *ForLevel 仅作测试对账的纯规则口径保留。
        public static int TierIndexForLevel(string soulId, int level)
        {
            return TierIndexForLevel(WeaponCount(soulId), level);
        }

        // 等级 → 武器 prefab（m8-cleanup 后仅测试对账使用；生产走 WeaponPrefabAt + EffectiveTier）
        public static string WeaponPrefabForLevel(string soulId, int level)
        {
            var tiers = WeaponFor(soulId);
            int idx = tiers == null ? -1 : TierIndexForLevel(tiers.Length, level);
            return idx < 0 ? null : tiers[idx];
        }

        // 等级 → 护甲 prefab（m8-cleanup 后仅测试对账使用；生产走 ArmorPrefabAt + EffectiveTier）
        public static string ArmorPrefabForLevel(string soulId, int level)
        {
            var tiers = ArmorFor(soulId);
            int idx = tiers == null ? -1 : TierIndexForLevel(tiers.Length, level);
            return idx < 0 ? null : tiers[idx];
        }

        public static string WeaponPrefabAt(string soulId, int tierIndex)
        {
            var tiers = WeaponFor(soulId);
            if (tiers == null || tiers.Length == 0) return null;
            return tiers[Math.Clamp(tierIndex, 0, tiers.Length - 1)];
        }

        public static string ArmorPrefabAt(string soulId, int tierIndex)
        {
            var tiers = ArmorFor(soulId);
            if (tiers == null || tiers.Length == 0) return null;
            return tiers[Math.Clamp(tierIndex, 0, tiers.Length - 1)];
        }
    }
}
