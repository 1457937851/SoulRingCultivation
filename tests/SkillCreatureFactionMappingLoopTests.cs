using System.Collections.Generic;
using System.Linq;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// M8-R4-a-r2 · 闸门 G1 补锁：**13 个派系档位的三向闭环**（档位 → `ToFaction` → 词表主名 → `Select` 真选中）。
    ///
    /// 为什么需要（`E:/tools/dd-backlog/m8-retro-audit/gate-r4-a.md` G1 节）：
    /// R4-a 交付时 `SkillCreatureFactionRules.ToFaction`（`src/Core/SkillCreatureFactionRules.cs:106-125`）
    /// 的 13 个 `case` 全对，但没有任何测试把它闭环起来 —— 闸门实证「删掉 `case DeepNorth` 后全量 4749 仍全绿」。
    /// 后果不是报错而是**静默选不中**：`want == None` ⇒ `PassesClass` 恒 false
    /// （`src/Core/SkillTargetQuery.cs:1009`），lint / 编译 / 编辑器下拉全绿，玩家只看到「技能没反应」。
    /// 这正是 M8 三大断环根因里的「同语义两处各写」。
    ///
    /// 闭环口径（每行都跑完整条消费链，不是只验解析）：
    ///   ① **档位 → 派系**：`ToFaction(filter)` 非 `None`，且严格等于该档位该有的派系（删 case / 改错 case 立刻红）；
    ///   ② **派系 → 词**：`Words` 里有且**只有一条主名**词指向该档位，其拼写 = 下拉名，且能反解析回同一档位；
    ///   ③ **词 → 真选中**：拿「本派系候选 + 另一派系候选」跑 `SkillTargetQuery.Select`，只选中前者。
    ///
    /// 变异自证（r2 实测）：删掉 13 个 `case` 里任意一个 ⇒ ①②③ 同时红（`ToFaction` 回 `None`）；
    /// 把某个 `case` 改成隔壁派系 ⇒ ① 红。
    ///
    /// 附记 **G3**（同上报告，非缺陷 · **那行守卫别删**）：`PassesClass` 的
    /// `want != DdCreatureFaction.None`（`src/Core/SkillTargetQuery.cs:1009`）当前**不可达** ——
    /// `default` 分支只可能收到 13 个派系档位，而这 13 档位 `ToFaction` 全非 `None`
    /// （就是本文件 ①② 锁住的事实；五个 class 词与 `monsters` 组都有显式 case）。
    /// 它看着像死代码，实际是「未来加档位却忘配 `ToFaction`」的护栏：删掉它，新档位会退化成
    /// `c.Faction == None`，即「只选中派系未知的生物」，比静默全吃更难查。**勿删**。
    /// </summary>
    public sealed class SkillCreatureFactionMappingLoopTests
    {
        /// <summary>
        /// 13 个派系档位（词 → 档位 → 派系），逐条对应 `SkillCreatureFactionRules.Words` 的派系族主名。
        /// 行数必须 = 13：少一行就等于给某个派系词重新开一个「静默选不中」的口子。
        /// </summary>
        [Theory]
        [InlineData("animals", SkillTargetFilter.AnimalsVeg, DdCreatureFaction.AnimalsVeg)]
        [InlineData("forest_monsters", SkillTargetFilter.ForestMonsters, DdCreatureFaction.ForestMonsters)]
        [InlineData("undead", SkillTargetFilter.Undead, DdCreatureFaction.Undead)]
        [InlineData("demon", SkillTargetFilter.Demon, DdCreatureFaction.Demon)]
        [InlineData("mountain_monsters", SkillTargetFilter.MountainMonsters, DdCreatureFaction.MountainMonsters)]
        [InlineData("sea_monsters", SkillTargetFilter.SeaMonsters, DdCreatureFaction.SeaMonsters)]
        [InlineData("plains_monsters", SkillTargetFilter.PlainsMonsters, DdCreatureFaction.PlainsMonsters)]
        [InlineData("boss", SkillTargetFilter.Boss, DdCreatureFaction.Boss)]
        [InlineData("mistlands_monsters", SkillTargetFilter.MistlandsMonsters, DdCreatureFaction.MistlandsMonsters)]
        [InlineData("dverger", SkillTargetFilter.Dverger, DdCreatureFaction.Dverger)]
        [InlineData("player_spawned", SkillTargetFilter.PlayerSpawned, DdCreatureFaction.PlayerSpawned)]
        [InlineData("training_dummy", SkillTargetFilter.TrainingDummy, DdCreatureFaction.TrainingDummy)]
        [InlineData("deep_north", SkillTargetFilter.DeepNorth, DdCreatureFaction.DeepNorth)]
        public void G1_EachFactionFilter_ClosesTheLoop_FilterToWordToSelection(
            string word,
            SkillTargetFilter filter,
            DdCreatureFaction faction)
        {
            // ① 档位 → 派系：漏配 case ⇒ None（「删 DeepNorth」那类变异就死在这一步）
            Assert.NotEqual(DdCreatureFaction.None, SkillCreatureFactionRules.ToFaction(filter));
            Assert.Equal(faction, SkillCreatureFactionRules.ToFaction(filter));

            // ② 派系 → 词：主名唯一 + 进下拉 + 能反解析（词表单源，禁第二份名单）
            string[] primaries = SkillCreatureFactionRules.Words
                .Where(w => w.Primary && w.Filter == filter)
                .Select(w => w.Word)
                .ToArray();
            Assert.Equal(new[] { word }, primaries);
            Assert.Contains(word, SkillTargetVocabulary.CreatureFilterNames);

            SkillTargetFilter parsed;
            Assert.True(SkillTargetVocabulary.TryParseCreatureFilter(word, out parsed), "词解析失败：" + word);
            Assert.Equal(filter, parsed);

            // ③ 词 → 真选中：同场放一个别派系候选（同样敌对、同样未驯服），只许选中本派系那个
            var candidates = new List<TargetCandidate>
            {
                Factioned(1, 2f, faction),
                Factioned(2, 4f, OtherFaction(faction)),
            };
            Assert.Equal(new[] { 1 }, Ids(Circle(filter), candidates));
        }

        // ============================================================================================
        // helpers
        // ============================================================================================

        /// <summary>对照组派系：取一个与本派系不同的真派系（被占则换另一个，保证恒不相等）。</summary>
        private static DdCreatureFaction OtherFaction(DdCreatureFaction faction)
        {
            return faction == DdCreatureFaction.Demon ? DdCreatureFaction.Undead : DdCreatureFaction.Demon;
        }

        /// <summary>
        /// 带派系的候选。「敌对 + 非友军 + 非玩家 + 未驯服」是该派系族的**最不利**组合：
        /// 派系族只看「生物是什么」，class 轴一个字都不该影响结果。
        /// </summary>
        private static TargetCandidate Factioned(int id, float x, DdCreatureFaction faction)
        {
            return new TargetCandidate(id, new DdVec3(x, 0f, 0f), true, false, false, false, 1f, 0, faction);
        }

        /// <summary>自身圆域形态（`enemy_circle_self`），只把 `creature_filter` 换成本行档位。</summary>
        private static TargetingPlan Circle(SkillTargetFilter filter)
        {
            var options = new TargetingOptions(creatureFilter: filter);
            return new TargetingPlan(SkillTargeting.EnemyCircleSelf, 10f, 0f, false, 0f, 0f, 0f, options);
        }

        private static int[] Ids(TargetingPlan plan, IReadOnlyList<TargetCandidate> candidates)
        {
            TargetQueryResult r = SkillTargetQuery.Select(plan, DdVec3.Zero, new DdVec3(0f, 0f, 1f), DdVec3.Zero, candidates);
            return r.Ids.ToArray();
        }
    }
}
