using System;

namespace DouluoDalu
{
    // S9b（B08/B09 第二阶段，2026-12-17 尘 07:2x 拍板）：
    // 器武魂工具档位（m_toolTier）随「已击杀世界 Boss 数 N」成长——**彻底取代**「觉醒时随机抽卡定死」的档位。
    //
    // 依据（只读取证 D14，.scratch/mp-bugs-2026-12-17/boss-tooltier-mapping.md 表 B/表 C）：
    //   · 原版工具 m_toolTier 实测：石斧 0 / 燧石斧 1 / 青铜斧 2 / 铁斧 3 / 黑金属斧 4 / JotunBane 4 /
    //     Berzerkr 6 / Gold 6；鹿角镐 0 / 青铜镐 1 / 铁镐 2 / 黑金属镐 3（**原版没有 tier≥4 的镐**）。
    //   · 斧比同金属镐高 1 档 ⇒ 尘拍板「斧/镐各查一列表」（A′ 分表），不用统一的 min(N,6)。
    //   · 树/矿门槛：树 tier0（山毛榉/冷杉/松树…）、tier2（白桦/橡树/沼泽树）、tier4（世界树新芽 YggaShoot）；
    //     矿 tier0（石头/铜/锡…）、tier1（铁矿）、tier2（黑曜石/银矿）、tier3（陨石/巨人遗骸/LeviathanLava）、
    //     tier5（金矿脉/灰烬堡垒墙）、tier6（TrollFrost_Dead，原版镐最高仅 3）。
    //   · 尘拍板：N=0 时镐武魂也能挖矿（tier0 ⇒ 能挖石头/铜/锡），不照原版「必须先杀鹿才有镐」锁死。
    //
    // 世界 Boss 进度键（按原版 Character.m_bossOrder 1~8 顺序）：
    //   1 赤血灵鹿 defeated_eikthyr / 2 古树长老 defeated_gdking / 3 邪骨恶灵 defeated_bonemass /
    //   4 龙母 defeated_dragon / 5 亚格鲁斯 defeated_goblinking / 6 迷雾女皇 defeated_queen /
    //   7 法德 defeated_fader / 8 冰霜之王 defeated_frozenking_p3。
    //   8 号用阶段 3 键 defeated_frozenking_p3（监工技术裁定：S7+S8/M2 已实证 FrozenKing_p3 才是第 8 位
    //   世界 Boss，bossOrder=8；阶段 1 的 defeated_frozenking 与 JotunWarrior/Hive/TheHive 都不算）。
    //   该键是原版字符串全局键（不在 GlobalKeys 枚举里），仍由原版 SetGlobalKey/GlobalKeys RPC 同步到客机。
    //
    // ★ 本表数值为「监工裁定的技术细化（落账可推翻）」，与尘拍板原文
    //   （.scratch/mp-bugs-2026-12-17/09-decisions-round7.md 第 1 条）对照：斧/镐分表 + N=0 镐可挖 + 进度唯一决定档位。
    public static class ToolTierProgressRules
    {
        public const int MaxBossCount = 8;

        public const string DefeatedEikthyrKey = "defeated_eikthyr";
        public const string DefeatedGdkingKey = "defeated_gdking";
        public const string DefeatedBonemassKey = "defeated_bonemass";
        public const string DefeatedDragonKey = "defeated_dragon";
        public const string DefeatedGoblinkingKey = "defeated_goblinking";
        public const string DefeatedQueenKey = "defeated_queen";
        public const string DefeatedFaderKey = "defeated_fader";
        public const string DefeatedFrozenKingP3Key = "defeated_frozenking_p3";

        // 8 个计入进度的世界 Boss 键（顺序 = bossOrder 1~8；索引 i 对应「第 i+1 位 Boss」）。
        public static readonly string[] BossGlobalKeys =
        {
            DefeatedEikthyrKey,
            DefeatedGdkingKey,
            DefeatedBonemassKey,
            DefeatedDragonKey,
            DefeatedGoblinkingKey,
            DefeatedQueenKey,
            DefeatedFaderKey,
            DefeatedFrozenKingP3Key,
        };

        // 斧列（W02 斧 / W20 战斧）：索引 = 已击杀世界 Boss 数 N（0~8）。
        // N=0 0（石斧档）/ N=1 1（燧石）/ N=2 2（青铜，砍白桦/橡树/沼泽树）/ N=3 3（铁）/
        // N=4 3（龙母：无新金属工具档，维持）/ N=5 4（黑金属，砍 YggaShoot）/
        // N=6 4（迷雾女皇：原版无更高斧档？维持黑金属，AxeBerzerkr/Gold 属火之地 N=7）/
        // N=7 6（法德：Berzerkr/Gold 档，材料产自灰烬之地）/ N=8 6（冰霜之王 p3：封顶）。
        private static readonly int[] AxeTiersByProgress = { 0, 1, 2, 3, 3, 4, 4, 6, 6 };

        // 镐列（W15）：索引 = 已击杀世界 Boss 数 N（0~8）。
        // N=0 0（石镐/鹿角镐档，尘拍板可挖石头/铜/锡）/ N=1 0（赤血灵鹿：鹿角镐仍 tier0）/
        // N=2 1（长老：青铜镐，挖铁矿）/ N=3 2（邪骨恶灵：铁镐，挖黑曜石/银矿）/
        // N=4 2（龙母：维持）/ N=5 3（亚格鲁斯：黑金属镐，挖陨石/巨人遗骸）/
        // N=6/7/8 3（原版没有 tier≥4 的镐 ⇒ 封顶 3；金矿脉 tier5 / TrollFrost_Dead tier6 镐永远挖不了）。
        private static readonly int[] PickaxeTiersByProgress = { 0, 0, 1, 2, 2, 3, 3, 3, 3 };

        // 哪些武魂吃这张表：W02（斧）/ W20（战斧）走斧列，W15（镐）走镐列。
        // W16 Hammer / W17 Cultivator 不吃（建造锤/耕地耙不是砍挖工具，其伤害向量为 0 属 Q24 另行处理）；
        // 其它武魂一律不写 tier（保持 S9a 的「零写入」对它们仍成立）。
        public static bool IsAxeToolSoul(string soulId)
        {
            return soulId == "W02" || soulId == "W20";
        }

        public static bool IsPickaxeToolSoul(string soulId)
        {
            return soulId == "W15";
        }

        public static bool IsToolTierSoul(string soulId)
        {
            return IsAxeToolSoul(soulId) || IsPickaxeToolSoul(soulId);
        }

        // 8 个指定世界 Boss 键的击杀布尔值 → 已击杀数 N（0~8）。
        public static int CountDefeatedWorldBosses(bool eikthyr, bool gdking, bool bonemass, bool dragon,
            bool goblinking, bool queen, bool fader, bool frozenkingP3)
        {
            int n = 0;
            if (eikthyr) n++;
            if (gdking) n++;
            if (bonemass) n++;
            if (dragon) n++;
            if (goblinking) n++;
            if (queen) n++;
            if (fader) n++;
            if (frozenkingP3) n++;
            return n;
        }

        // N → 工具档位（显式表，不是公式）；超出 0~8 的输入按端点夹取（防脏数据越界）。
        public static int TierForProgress(bool isPickaxe, int defeatedBosses)
        {
            int n = Math.Clamp(defeatedBosses, 0, MaxBossCount);
            return isPickaxe ? PickaxeTiersByProgress[n] : AxeTiersByProgress[n];
        }

        // 武魂 → 工具档位：只有 W02/W20/W15 返回 true 并给出 tier；其它武魂返回 false（调用方不得写 m_toolTier）。
        public static bool TryGetToolTier(string soulId, int defeatedBosses, out int tier)
        {
            if (IsAxeToolSoul(soulId))
            {
                tier = TierForProgress(false, defeatedBosses);
                return true;
            }
            if (IsPickaxeToolSoul(soulId))
            {
                tier = TierForProgress(true, defeatedBosses);
                return true;
            }
            tier = 0;
            return false;
        }
    }
}
