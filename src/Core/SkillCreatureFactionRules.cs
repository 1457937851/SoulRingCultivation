using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // M8-R4-a · C26 生物类型过滤（原版派系）
    //
    // 为什么有这个文件：`creature_filter` 原本只有 auto/enemy/friendly/tamed/all 五个「人我关系」class 值，
    // 选不出「只打亡灵 / 只打灰矮人 / 只打怪物（不伤自家驯兽）」。原版 `Character` 自带派系字段，
    // 但 Core 层零 Unity 引用，所以这里放一份**镜像枚举 + 词表**，宿主 `SkillTargetProvider.MapFaction`
    // 是原版符号的唯一翻译点（xUnit 源码锁，防第二份名单）。
    //
    // 原版真符号取证（ilspycmd 8.2 反编译 `valheim_Data/Managed/assembly_valheim.dll`，M8-R4-a 复核，
    // 证据副本 E:/tools/dd-backlog/m8-r4-a-evidence/char_r4a.cs）：
    //   · `char_r4a.cs:8-24`   `public enum Character.Faction` = 14 成员（顺序见枚举注释）
    //   · `char_r4a.cs:83`     `public Faction m_faction = Faction.AnimalsVeg;`（默认 AnimalsVeg）
    //   · `char_r4a.cs:802`    `public Faction GetFaction()`（宿主取值的**唯一**入口，直接读字段是旁路）
    //   · `char_r4a.cs:4212`   `public bool IsMonsterFaction(float time)`
    //                          = 8 个怪物派系（ForestMonsters/Undead/Demon/PlainsMonsters/MountainMonsters/
    //                            DeepNorth/SeaMonsters/MistlandsMonsters），且驯服生物恒 false
    // ============================================================================================

    /// <summary>
    /// 原版派系镜像（纯核心层，零 Unity 引用）。成员 = `Character.Faction` 的 14 个成员，取值 +1 一一对应；
    /// <see cref="None"/> = 0 留给「未知/未映射」——**故意不占 Players 的位置**，因为 `default(struct)` 得 0，
    /// 若 0 = Players 则「宿主忘了映射」会被当成玩家派系静默命中。
    /// </summary>
    public enum DdCreatureFaction
    {
        None = 0,
        Players = 1,
        AnimalsVeg = 2,
        ForestMonsters = 3,
        Undead = 4,
        Demon = 5,
        MountainMonsters = 6,
        SeaMonsters = 7,
        PlainsMonsters = 8,
        Boss = 9,
        MistlandsMonsters = 10,
        Dverger = 11,
        PlayerSpawned = 12,
        TrainingDummy = 13,
        DeepNorth = 14
    }

    /// <summary>
    /// `creature_filter` 的一个词条：线序列名 → 过滤档位。`Primary` = 进编辑器下拉（其余只做解析别名）。
    /// 词表是**单源**：<see cref="SkillTargetVocabulary.CreatureFilterNames"/> 由它投影，
    /// <see cref="SkillTargetVocabulary.TryParseCreatureFilter"/> 由它解析，运行时消费见
    /// `SkillTargetQuery.PassesClass`（禁在别处再写一份名单）。
    /// </summary>
    public sealed class SkillCreatureFactionWord
    {
        public readonly string Word;
        public readonly SkillTargetFilter Filter;
        public readonly bool Primary;

        public SkillCreatureFactionWord(string word, SkillTargetFilter filter, bool primary = true)
        {
            Word = word;
            Filter = filter;
            Primary = primary;
        }
    }

    /// <summary>
    /// C26 派系规则（单源）：怪物派系集 / 词表 / 解析 / 档位→派系映射。
    /// </summary>
    public static class SkillCreatureFactionRules
    {
        /// <summary>
        /// 怪物派系 8 个 —— 逐条对应原版 `Character.IsMonsterFaction`（char_r4a.cs:4218）的判定集：
        /// ForestMonsters / Undead / Demon / PlainsMonsters / MountainMonsters / DeepNorth / SeaMonsters /
        /// MistlandsMonsters。**不含** AnimalsVeg / Dverger / PlayerSpawned / TrainingDummy / Boss / Players。
        /// </summary>
        public static readonly IReadOnlyList<DdCreatureFaction> MonsterFactions = new[]
        {
            DdCreatureFaction.ForestMonsters,
            DdCreatureFaction.Undead,
            DdCreatureFaction.Demon,
            DdCreatureFaction.PlainsMonsters,
            DdCreatureFaction.MountainMonsters,
            DdCreatureFaction.DeepNorth,
            DdCreatureFaction.SeaMonsters,
            DdCreatureFaction.MistlandsMonsters
        };

        /// <summary>是否落在原版「怪物派系」集里（**不含**驯服判定，驯服由调用方叠加）。</summary>
        public static bool IsMonsterFaction(DdCreatureFaction faction)
        {
            if (faction == DdCreatureFaction.None) return false;
            for (int i = 0; i < MonsterFactions.Count; i++)
            {
                if (MonsterFactions[i] == faction) return true;
            }
            return false;
        }

        /// <summary>
        /// 过滤档位 → 候选该有的派系。只有**派系族**档位有映射：
        /// class 五词（auto/enemy/friendly/tamed/all）与 <see cref="SkillTargetFilter.Monsters"/> 组返回
        /// <see cref="DdCreatureFaction.None"/>（前者按人我关系判、后者按怪物集判，都不看单一派系）。
        /// </summary>
        public static DdCreatureFaction ToFaction(SkillTargetFilter filter)
        {
            switch (filter)
            {
                case SkillTargetFilter.AnimalsVeg: return DdCreatureFaction.AnimalsVeg;
                case SkillTargetFilter.ForestMonsters: return DdCreatureFaction.ForestMonsters;
                case SkillTargetFilter.Undead: return DdCreatureFaction.Undead;
                case SkillTargetFilter.Demon: return DdCreatureFaction.Demon;
                case SkillTargetFilter.MountainMonsters: return DdCreatureFaction.MountainMonsters;
                case SkillTargetFilter.SeaMonsters: return DdCreatureFaction.SeaMonsters;
                case SkillTargetFilter.PlainsMonsters: return DdCreatureFaction.PlainsMonsters;
                case SkillTargetFilter.Boss: return DdCreatureFaction.Boss;
                case SkillTargetFilter.MistlandsMonsters: return DdCreatureFaction.MistlandsMonsters;
                case SkillTargetFilter.Dverger: return DdCreatureFaction.Dverger;
                case SkillTargetFilter.PlayerSpawned: return DdCreatureFaction.PlayerSpawned;
                case SkillTargetFilter.TrainingDummy: return DdCreatureFaction.TrainingDummy;
                case SkillTargetFilter.DeepNorth: return DdCreatureFaction.DeepNorth;
                default: return DdCreatureFaction.None;
            }
        }

        /// <summary>
        /// 词表（单源）。前五个是**class 人我关系**（auto = 旧两分口径，缺省），
        /// 其后是 `monsters` 组与 13 个**原版派系**词（snake_case）。
        /// 派系词不含 `players`：玩家归 `include_players`（PvP 联动）管，两套门并存会互相打脸。
        /// </summary>
        public static readonly IReadOnlyList<SkillCreatureFactionWord> Words = new[]
        {
            new SkillCreatureFactionWord("auto", SkillTargetFilter.Auto),
            new SkillCreatureFactionWord("enemy", SkillTargetFilter.Enemy),
            new SkillCreatureFactionWord("friendly", SkillTargetFilter.Friendly),
            new SkillCreatureFactionWord("tamed", SkillTargetFilter.Tamed),
            new SkillCreatureFactionWord("all", SkillTargetFilter.All),

            // 原版 IsMonsterFaction 口径的并集（8 派系 + 排除驯服），「只打怪物、不碰动物/矮人/假人」
            new SkillCreatureFactionWord("monsters", SkillTargetFilter.Monsters),

            new SkillCreatureFactionWord("animals", SkillTargetFilter.AnimalsVeg),
            new SkillCreatureFactionWord("forest_monsters", SkillTargetFilter.ForestMonsters),
            new SkillCreatureFactionWord("undead", SkillTargetFilter.Undead),
            new SkillCreatureFactionWord("demon", SkillTargetFilter.Demon),
            new SkillCreatureFactionWord("mountain_monsters", SkillTargetFilter.MountainMonsters),
            new SkillCreatureFactionWord("sea_monsters", SkillTargetFilter.SeaMonsters),
            new SkillCreatureFactionWord("plains_monsters", SkillTargetFilter.PlainsMonsters),
            new SkillCreatureFactionWord("boss", SkillTargetFilter.Boss),
            new SkillCreatureFactionWord("mistlands_monsters", SkillTargetFilter.MistlandsMonsters),
            new SkillCreatureFactionWord("dverger", SkillTargetFilter.Dverger),
            new SkillCreatureFactionWord("player_spawned", SkillTargetFilter.PlayerSpawned),
            new SkillCreatureFactionWord("training_dummy", SkillTargetFilter.TrainingDummy),
            new SkillCreatureFactionWord("deep_north", SkillTargetFilter.DeepNorth),

            // 别名：枚举名直拼（animals 是下拉主名，animals_veg 只给「照抄原版拼写」的场景）
            new SkillCreatureFactionWord("animals_veg", SkillTargetFilter.AnimalsVeg, false)
        };

        /// <summary>下拉词表（只取 <see cref="SkillCreatureFactionWord.Primary"/>，别名不进 UI）。</summary>
        public static IReadOnlyList<string> PrimaryNames()
        {
            var names = new List<string>(Words.Count);
            for (int i = 0; i < Words.Count; i++)
            {
                if (Words[i].Primary) names.Add(Words[i].Word);
            }
            return names;
        }

        /// <summary>解析 `creature_filter` 的一个词；空/未知一律 false（调用方保持旧值）。</summary>
        public static bool TryParse(string raw, out SkillTargetFilter filter)
        {
            filter = SkillTargetFilter.Auto;
            if (string.IsNullOrEmpty(raw)) return false;
            string v = raw.Trim();
            for (int i = 0; i < Words.Count; i++)
            {
                if (string.Equals(Words[i].Word, v, StringComparison.Ordinal))
                {
                    filter = Words[i].Filter;
                    return true;
                }
            }
            return false;
        }
    }
}
