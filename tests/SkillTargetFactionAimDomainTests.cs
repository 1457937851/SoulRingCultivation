using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// M8-R4-a · 06 补片：**C26 生物类型过滤（原版派系）+ C27 地牢边界落点域闸**。
    ///
    /// 背景（`E:/tools/dd-backlog/m8-retro-audit/98b-recheck-c53ef31.md` C26/C27 节）：
    ///  1. **C26**：`creature_filter` 原本只有 auto/enemy/friendly/tamed/all 五个「人我关系」class 值，
    ///     `src/` 内 `m_faction`/`Faction` 零命中 ⇒ 选不出「只打亡灵 / 只打灰矮人 / 只打怪物不伤驯兽」。
    ///     本单按**原版真符号**（`Character.Faction` 14 成员 + `Character.GetFaction()` +
    ///     `Character.IsMonsterFaction` 8 派系集）扩词表，五个 class 词逐字节保留。
    ///  2. **C27**：选点仍是纯相机射线 80m 硬顶，`dungeon`/`IsInside` 零命中 ⇒ 落点可能落到另一个域
    ///     （地牢/室内实例被整体抬到 y &gt; 3000）。本单在落点侧接一道域闸，跨域 ⇒ 吸附回自身，
    ///     判据**复用** C31（08 补片）的 `SkillDashPhysicsRules.IsDomainCrossing`，不写第二份阈值。
    ///
    /// 本文件锁七件事：
    ///  ① 派系镜像枚举 = 原版 14 成员逐名同序（0 留 None，default(struct) 不会落到 Players）；
    ///  ② 词表单源：下拉 / 解析 / 运行时消费共用一份（禁第二份名单，源码锁）；
    ///  ③ 五个 class 词行为不变（候选不带派系时旧行为逐条等同）；
    ///  ④ 派系词按「生物是什么」判、与人我关系正交；`monsters` 组 = 原版 IsMonsterFaction 口径（排除驯服）；
    ///  ⑤ 基线零变化：505 行 CSV 一次都没写 `creature_filter`（缺省 auto）；
    ///  ⑥ C27 真值表 + 吸附语义 + 同域零变化；
    ///  ⑦ C27 单源：Core 只转调 C31 判定、宿主只经 `Character.InInterior` 取域布尔。
    /// </summary>
    public sealed class SkillTargetFactionAimDomainTests
    {
        // ============================================================================================
        // C26 · ① 派系镜像与原版真符号逐名同序
        // ============================================================================================

        /// <summary>原版 `Character.Faction` 14 成员（ilspycmd 反编译 assembly_valheim.dll，char_r4a.cs:8-24）。</summary>
        private static readonly string[] VanillaFactionNames =
        {
            "Players", "AnimalsVeg", "ForestMonsters", "Undead", "Demon", "MountainMonsters",
            "SeaMonsters", "PlainsMonsters", "Boss", "MistlandsMonsters", "Dverger", "PlayerSpawned",
            "TrainingDummy", "DeepNorth"
        };

        [Fact]
        public void C26_FactionMirror_MatchesVanillaEnumMemberForMember()
        {
            // None = 0 专留「未知/未映射」：default(TargetCandidate).Faction 落到 None 而不是 Players
            Assert.Equal(0, (int)DdCreatureFaction.None);
            Assert.Equal(VanillaFactionNames.Length + 1, Enum.GetValues(typeof(DdCreatureFaction)).Length);
            for (int i = 0; i < VanillaFactionNames.Length; i++)
            {
                Assert.Equal(VanillaFactionNames[i], ((DdCreatureFaction)(i + 1)).ToString());
            }
        }

        [Fact]
        public void C26_MonsterFactionSet_IsVanillaIsMonsterFactionSet()
        {
            // 原版 Character.IsMonsterFaction(char_r4a.cs:4212-4221) 的判定集：8 个派系，且驯服生物恒 false
            var expected = new[]
            {
                DdCreatureFaction.ForestMonsters, DdCreatureFaction.Undead, DdCreatureFaction.Demon,
                DdCreatureFaction.PlainsMonsters, DdCreatureFaction.MountainMonsters, DdCreatureFaction.DeepNorth,
                DdCreatureFaction.SeaMonsters, DdCreatureFaction.MistlandsMonsters
            };
            Assert.Equal(expected, SkillCreatureFactionRules.MonsterFactions);
            foreach (DdCreatureFaction f in Enum.GetValues(typeof(DdCreatureFaction)))
            {
                Assert.Equal(expected.Contains(f), SkillCreatureFactionRules.IsMonsterFaction(f));
            }
        }

        // ============================================================================================
        // C26 · ② 词表单源：解析 / 下拉 / 别名
        // ============================================================================================

        /// <summary>词 → 档位（主名逐条，另加 animals_veg 别名）。</summary>
        public static IEnumerable<object[]> FactionWordCases()
        {
            yield return new object[] { "animals", SkillTargetFilter.AnimalsVeg };
            yield return new object[] { "forest_monsters", SkillTargetFilter.ForestMonsters };
            yield return new object[] { "undead", SkillTargetFilter.Undead };
            yield return new object[] { "demon", SkillTargetFilter.Demon };
            yield return new object[] { "mountain_monsters", SkillTargetFilter.MountainMonsters };
            yield return new object[] { "sea_monsters", SkillTargetFilter.SeaMonsters };
            yield return new object[] { "plains_monsters", SkillTargetFilter.PlainsMonsters };
            yield return new object[] { "boss", SkillTargetFilter.Boss };
            yield return new object[] { "mistlands_monsters", SkillTargetFilter.MistlandsMonsters };
            yield return new object[] { "dverger", SkillTargetFilter.Dverger };
            yield return new object[] { "player_spawned", SkillTargetFilter.PlayerSpawned };
            yield return new object[] { "training_dummy", SkillTargetFilter.TrainingDummy };
            yield return new object[] { "deep_north", SkillTargetFilter.DeepNorth };
            yield return new object[] { "monsters", SkillTargetFilter.Monsters };
        }

        [Theory]
        [MemberData(nameof(FactionWordCases))]
        public void C26_EachWord_ParsesToItsOwnFilter_AndIsInDropdown(string word, SkillTargetFilter expected)
        {
            SkillTargetFilter parsed;
            Assert.True(SkillTargetVocabulary.TryParseCreatureFilter(word, out parsed), "解析失败：" + word);
            Assert.Equal(expected, parsed);
            Assert.Contains(word, SkillTargetVocabulary.CreatureFilterNames);
        }

        [Fact]
        public void C26_ClassWords_KeepWireOrder_AndAliasStaysOutOfDropdown()
        {
            // 五个 class 词的位置与拼写一字不动（旧存档/旧 JSON 的线序列名必须继续解析）
            Assert.Equal(new[] { "auto", "enemy", "friendly", "tamed", "all" },
                SkillTargetVocabulary.CreatureFilterNames.Take(5).ToArray());

            // 别名只做解析，不进下拉（下拉只显主名）
            SkillTargetFilter alias;
            Assert.True(SkillTargetVocabulary.TryParseCreatureFilter("animals_veg", out alias));
            Assert.Equal(SkillTargetFilter.AnimalsVeg, alias);
            Assert.DoesNotContain("animals_veg", SkillTargetVocabulary.CreatureFilterNames);

            // 玩家派系**故意**不给词：玩家归 include_players（PvP 联动）管，两套门并存会互相打脸
            Assert.DoesNotContain("players", SkillTargetVocabulary.CreatureFilterNames);
            Assert.False(SkillTargetVocabulary.TryParseCreatureFilter("players", out alias));
        }

        [Fact]
        public void C26_UnknownAndEmptyWords_AreRejected()
        {
            SkillTargetFilter f;
            Assert.False(SkillTargetVocabulary.TryParseCreatureFilter("skeleton", out f));   // prefab 名不是派系符号
            Assert.False(SkillTargetVocabulary.TryParseCreatureFilter("everyone", out f));
            Assert.False(SkillTargetVocabulary.TryParseCreatureFilter("Undead", out f));     // 大小写敏感（与既有词表同口径）
            Assert.False(SkillTargetVocabulary.TryParseCreatureFilter("", out f));
            Assert.False(SkillTargetVocabulary.TryParseCreatureFilter(null, out f));
            Assert.Equal(SkillTargetFilter.Auto, f);                                          // 解析失败不改旧值
        }

        [Fact]
        public void C26_EditorDropdown_PicksUpFactionWords_FromSingleSource()
        {
            // 编辑器下拉直接投影词表（SkillForgeEditing 里只有一行 `return CreatureFilterNames`，无第二份名单）
            var options = SkillForgeEditing.ParamEnumOptions("creature_filter");
            Assert.Equal(SkillTargetVocabulary.CreatureFilterNames, options);
            Assert.Contains("undead", options);
            Assert.Contains("monsters", options);
        }

        // ============================================================================================
        // C26 · ③ 五个 class 词行为不变（候选不带派系时旧行为逐条等同）
        // ============================================================================================

        [Fact]
        public void C26_ClassWords_BehaviourUnchanged_WhenCandidatesCarryNoFaction()
        {
            var candidates = new List<TargetCandidate>
            {
                Enemy(1, 2f),                 // 敌对生物
                Tamed(2, 3f),                 // 驯服生物（第三类）
                PvpOffPlayer(3, 4f),          // 友方玩家
            };

            // 敌族形态（enemy_circle_self）：auto = 只选敌方 → 旧行为
            Assert.Equal(new[] { 1 }, Ids(Circle(SkillTargeting.EnemyCircleSelf, 10f, SkillTargetFilter.Auto), candidates));
            // 友族形态（allies_radius）：auto = 只选友方 → 旧行为
            Assert.Equal(new[] { 3 }, Ids(Circle(SkillTargeting.AlliesRadius, 10f, SkillTargetFilter.Auto), candidates));
            // 显式四词逐条不变
            Assert.Equal(new[] { 1 }, Ids(Circle(SkillTargeting.EnemyCircleSelf, 10f, SkillTargetFilter.Enemy), candidates));
            Assert.Equal(new[] { 3 }, Ids(Circle(SkillTargeting.EnemyCircleSelf, 10f, SkillTargetFilter.Friendly), candidates));
            Assert.Equal(new[] { 2 }, Ids(Circle(SkillTargeting.EnemyCircleSelf, 10f, SkillTargetFilter.Tamed), candidates));
            Assert.Equal(new[] { 1, 2, 3 }, Ids(Circle(SkillTargeting.EnemyCircleSelf, 10f, SkillTargetFilter.All), candidates));
        }

        // ============================================================================================
        // C26 · ④ 派系族：按「生物是什么」判、与人我关系正交；monsters 组排除驯服
        // ============================================================================================

        private static TargetCandidate Factioned(int id, float x, bool isEnemy, DdCreatureFaction faction, bool tamed = false)
        {
            return new TargetCandidate(id, new DdVec3(x, 0f, 0f), isEnemy, !isEnemy && !tamed, false, tamed, 1f, 0, faction);
        }

        [Fact]
        public void C26_FactionWord_SelectsOnlyThatFaction_AmongSameClassEnemies()
        {
            var candidates = new List<TargetCandidate>
            {
                Factioned(1, 2f, true, DdCreatureFaction.Undead),
                Factioned(2, 3f, true, DdCreatureFaction.AnimalsVeg),
                Factioned(3, 4f, true, DdCreatureFaction.ForestMonsters),
            };

            Assert.Equal(new[] { 1 }, Ids(Circle(SkillTargeting.EnemyCircleSelf, 10f, SkillTargetFilter.Undead), candidates));
            Assert.Equal(new[] { 2 }, Ids(Circle(SkillTargeting.EnemyCircleSelf, 10f, SkillTargetFilter.AnimalsVeg), candidates));
            Assert.Equal(new[] { 1, 3 }, Ids(Circle(SkillTargeting.EnemyCircleSelf, 10f, SkillTargetFilter.Monsters), candidates));
        }

        [Fact]
        public void C26_Monsters_ExcludesTamed_ButSingleFactionWordDoesNot()
        {
            var candidates = new List<TargetCandidate>
            {
                Factioned(1, 2f, true, DdCreatureFaction.MountainMonsters),                 // 野狼
                Factioned(2, 3f, false, DdCreatureFaction.MountainMonsters, tamed: true),   // 已驯服的狼
                Factioned(3, 4f, true, DdCreatureFaction.AnimalsVeg),                       // 野猪
                Factioned(4, 5f, true, DdCreatureFaction.Dverger),                          // 矮人
            };

            // monsters 组 = 原版 IsMonsterFaction 口径：8 派系 ∪ 且驯服不算 → 只剩野狼
            Assert.Equal(new[] { 1 }, Ids(Circle(SkillTargeting.EnemyCircleSelf, 10f, SkillTargetFilter.Monsters), candidates));
            // 单派系词是**纯派系**：驯服的同派系生物照样算（驯不驯服归 class 词 tamed 管）
            Assert.Equal(new[] { 1, 2 }, Ids(Circle(SkillTargeting.EnemyCircleSelf, 10f, SkillTargetFilter.MountainMonsters), candidates));
        }

        [Fact]
        public void C26_FactionWord_IsOrthogonalToClassAxis()
        {
            // 友方矮人（非玩家、非驯服）+ 敌对亡灵：派系词只看类型，不看人我关系
            var candidates = new List<TargetCandidate>
            {
                Factioned(1, 2f, false, DdCreatureFaction.Dverger),
                Factioned(2, 3f, true, DdCreatureFaction.Undead),
            };

            Assert.Equal(new[] { 1 }, Ids(Circle(SkillTargeting.EnemyCircleSelf, 10f, SkillTargetFilter.Dverger), candidates));
            // include_players=0 仍先拦玩家（派系词不越权放行玩家）
            var player = new TargetCandidate(9, new DdVec3(1f, 0f, 0f), true, false, true, false, 1f, 0, DdCreatureFaction.Players);
            Assert.Empty(Ids(Circle(SkillTargeting.EnemyCircleSelf, 10f, SkillTargetFilter.Undead, SkillPlayerFilter.Off),
                new List<TargetCandidate> { player }));
        }

        [Fact]
        public void C26_UnknownFactionOnCandidate_NeverMatchesFactionWord()
        {
            // 宿主漏映射（Faction = None）时，派系词一律不匹配 —— 不静默归到某个真派系
            var candidates = new List<TargetCandidate> { Enemy(1, 2f) };
            Assert.Empty(Ids(Circle(SkillTargeting.EnemyCircleSelf, 10f, SkillTargetFilter.Undead), candidates));
            // 而 all / enemy 这类 class 词不受影响（缺省旧行为）
            Assert.Equal(new[] { 1 }, Ids(Circle(SkillTargeting.EnemyCircleSelf, 10f, SkillTargetFilter.Enemy), candidates));
        }

        // ============================================================================================
        // C26 · 四链：编译期解析 / lint 值域 / 种子 / 基线零命中
        // ============================================================================================

        [Fact]
        public void C26_Compile_AcceptsFactionWord_AndRejectsUnknown()
        {
            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillPrimitivePlan.TryCompile(Row(SkillTargeting.EnemyCircleSelf, "radius=6", "creature_filter=undead"), out plan, out error), error);
            Assert.Equal(SkillTargetFilter.Undead, plan.Targeting.CreatureFilter);

            Assert.False(SkillPrimitivePlan.TryCompile(Row(SkillTargeting.EnemyCircleSelf, "radius=6", "creature_filter=skeleton"), out plan, out error));
            Assert.Contains("creature_filter", error);
        }

        [Fact]
        public void C26_LintValueDomain_AcceptsFactionWord_AndStillRedsUnknown()
        {
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(DefWithCreatureFilter("undead")).Issues,
                i => i.Code == SkillDefV3Lint.RParamValueSymbol);
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(DefWithCreatureFilter("monsters")).Issues,
                i => i.Code == SkillDefV3Lint.RParamValueSymbol);

            var bad = SkillDefV3Lint.LintSingle(DefWithCreatureFilter("skeleton")).Issues
                .Where(i => i.Code == SkillDefV3Lint.RParamValueSymbol).ToList();
            Assert.Single(bad);            Assert.Contains("不在", bad[0].Message);
            Assert.Contains("undead", bad[0].Suggestion);   // 建议值来自词表本身（单源）
        }

        [Fact]
        public void C26_Baseline505Rows_NeverSetCreatureFilter()
        {
            // 505 行基线一次都没写 creature_filter ⇒ 缺省 auto ⇒ 本次扩词对基线零影响（不靠人工确认）
            int rows = 0;
            foreach (string name in new[] { "active_skill_defs.csv", "passive_skill_defs.csv", "skill_presentation.csv", "wuhun.csv" })
            {
                string text = ReadSource("data", name);
                Assert.DoesNotContain("creature_filter", text);
                rows += text.Split('\n').Length;
            }
            Assert.True(rows > 505, "基线 CSV 行数异常：" + rows);
        }

        // ============================================================================================
        // C26 · 单源纪律（源码锁）
        // ============================================================================================

        [Fact]
        public void C26_SingleSource_NoSecondWordTableNoSecondFactionSwitch()
        {
            string query = ReadSource("src", "Core", "SkillTargetQuery.cs");
            // 解析只转调词表单源，不在词表外再写一份 switch
            Assert.Contains("SkillCreatureFactionRules.TryParse(", query);
            Assert.DoesNotContain("\"undead\"", query);
            Assert.DoesNotContain("\"forest_monsters\"", query);
            Assert.DoesNotContain("\"animals_veg\"", query);
            // 下拉词表也投影自同源
            Assert.Contains("SkillCreatureFactionRules.PrimaryNames()", query);
            Assert.DoesNotContain("new[] { \"auto\", \"enemy\"", query);

            string rules = ReadSource("src", "Core", "SkillCreatureFactionRules.cs");
            Assert.Contains("Character.Faction", rules);            // 真符号取证写在注释里（可追溯）
            Assert.DoesNotContain("UnityEngine", rules);            // 仍是纯核心层（零 Unity 引用）
        }

        [Fact]
        public void C26_HostIsTheOnlyVanillaFactionTranslator_AndCoversAll14Members()
        {
            string provider = ReadSource("src", "SkillTargetProvider.cs");
            // 原版符号的唯一翻译点：取值只走 GetFaction()，不直读 m_faction 字段（旁路）
            Assert.Contains("MapFaction(c.GetFaction())", provider);
            Assert.DoesNotContain("m_faction", provider);
            // 14 个成员一个不少（少一个 ⇒ 那种怪永远选不到，属静默缺口）
            foreach (string name in VanillaFactionNames)
            {
                Assert.Contains("Character.Faction." + name, provider);
                Assert.Contains("DdCreatureFaction." + name, provider);
            }
        }

        [Fact]
        public void C26_ParamKeyWhitelist_Unchanged_NoNewKey()
        {
            // 本单只扩**值**不扩键：白名单（SkillParamRules/SkillV2Enums）零变化，指纹因此零变化
            Assert.Contains("creature_filter", SkillParamRules.TargetParamKeys);
            Assert.Single(SkillParamRules.TargetParamKeys, k => k == "creature_filter");
            Assert.False(SkillParamRules.IsFlagParamKey("creature_filter"));
            Assert.False(SkillParamRules.IsNumericParamKey("creature_filter"));
        }

        // ============================================================================================
        // C27 · 域闸真值表 / 吸附语义 / 同域零变化
        // ============================================================================================

        [Theory]
        [InlineData(false, false, false)]   // 同域：室外 → 室外点
        [InlineData(true, true, false)]     // 同域：地牢 → 地牢点
        [InlineData(false, true, true)]     // 跨域：室外 → 地牢点
        [InlineData(true, false, true)]     // 跨域：地牢 → 室外点
        public void C27_IsCrossDomain_TruthTable(bool casterInInterior, bool pointInInterior, bool expected)
        {
            Assert.Equal(expected, SkillAimDomainRules.IsCrossDomain(casterInInterior, pointInInterior));
        }

        [Fact]
        public void C27_Resolve_SnapsToOriginOnlyWhenCrossing()
        {
            var origin = new DdVec3(1f, 3100f, 2f);        // 地牢内（y > 3000 域）
            var aimOutside = new DdVec3(40f, 12f, 7f);     // 室外点（对面域）
            bool snapped;

            DdVec3 resolved = SkillAimDomainRules.Resolve(true, false, origin, aimOutside, out snapped);
            Assert.True(snapped);
            Assert.Equal(origin, resolved);                // 吸附回施法者自身（必在施法者所在域）

            DdVec3 sameDomain = SkillAimDomainRules.Resolve(true, true, origin, aimOutside, out snapped);
            Assert.False(snapped);
            Assert.Equal(aimOutside, sameDomain);           // 同域 ⇒ 原样（旧行为逐字节不变）
        }

        [Fact]
        public void C27_CrossDomainAim_SnapsAndStillHitsSameDomainMob()
        {
            // 端内那个场景的离线复刻：站在地牢里（y=3100）把技能点到室外（y=12）——
            // 落点吸附到自身后，圈内同域怪物仍在半径内被选中，不会「空放」。
            var origin = new DdVec3(0f, 3100f, 0f);
            var pointOutside = new DdVec3(60f, 12f, 0f);
            var candidates = new List<TargetCandidate>
            {
                Enemy(1, 3f, 3100f),   // 同域怪物（地牢里、离自身 3m）
            };

            bool snapped;
            DdVec3 snappedPoint = SkillAimDomainRules.Resolve(true, false, origin, pointOutside, out snapped);
            Assert.True(snapped);
            // 未吸附（旧行为）：圆心在 60m 外的室外点 → 圈内没有这个怪
            Assert.Empty(Ids(PointCircle(10f), origin, pointOutside, candidates));
            // 吸附后：圆心回自身 → 同域怪在半径内
            Assert.Equal(new[] { 1 }, Ids(PointCircle(10f), origin, snappedPoint, candidates));
        }

        [Fact]
        public void C27_SameDomain_AimPointUntouched_ZeroLegacyChange()
        {
            var origin = new DdVec3(0f, 20f, 0f);
            var point = new DdVec3(8f, 20f, 0f);
            bool snapped;
            Assert.Equal(point, SkillAimDomainRules.Resolve(false, false, origin, point, out snapped));
            Assert.False(snapped);
        }

        // ============================================================================================
        // C27 · 单源纪律（源码锁）：Core 只转调 C31，宿主只经 Character.InInterior 取域布尔
        // ============================================================================================

        [Fact]
        public void C27_SingleSource_ReusesC31_NoLocalThreshold()
        {
            string query = ReadSource("src", "Core", "SkillTargetQuery.cs");
            // 跨域判定只有一处：转调 C31 的 IsDomainCrossing（08 补片已落地）
            Assert.Contains("SkillDashPhysicsRules.IsDomainCrossing(", query);
            Assert.DoesNotContain("position.y >", query);      // 不许在本文件里重写 y>3000 比较
            Assert.DoesNotContain(".y > 3000", query);

            // C31 那边仍是阈值的唯一归属地（口径没被搬家）
            string prim = ReadSource("src", "Core", "SkillPrimitiveRules.cs");
            Assert.Contains("IsDomainCrossing", prim);
        }

        [Fact]
        public void C27_HostWiring_UsesVanillaInInterior_AndCarriesSnapshotFlag()
        {
            string provider = ReadSource("src", "SkillTargetProvider.cs");
            // 域布尔只经原版 Character.InInterior(...) 取（施法者与落点各一处），不自己刻阈值
            Assert.Contains("Character.InInterior(origin),", provider);
            Assert.Contains("Character.InInterior(aimPoint),", provider);
            Assert.Contains("SkillAimDomainRules.Resolve(", provider);
            Assert.Contains("WasDomainSnapped", provider);
            Assert.DoesNotContain("position.y > 3000", provider);
        }

        // ============================================================================================
        // helpers
        // ============================================================================================

        private static TargetingPlan Circle(
            SkillTargeting kind,
            float radius,
            SkillTargetFilter filter = SkillTargetFilter.Auto,
            SkillPlayerFilter players = SkillPlayerFilter.Auto)
        {
            var options = new TargetingOptions(creatureFilter: filter, includePlayers: players);
            return new TargetingPlan(kind, radius, 0f, false, 0f, 0f, 0f, options);
        }

        /// <summary>点选类圆域（圆心 = 落点，Legacy 口径即 enemy_circle_point）。</summary>
        private static TargetingPlan PointCircle(float radius, SkillTargetFilter filter = SkillTargetFilter.Auto)
        {
            var options = new TargetingOptions(creatureFilter: filter);
            return new TargetingPlan(SkillTargeting.EnemyCirclePoint, radius, 0f, false, 20f, 0f, 0f, options);
        }

        private static int[] Ids(TargetingPlan plan, IReadOnlyList<TargetCandidate> candidates)
        {
            return Ids(plan, DdVec3.Zero, DdVec3.Zero, candidates);
        }

        private static int[] Ids(TargetingPlan plan, DdVec3 origin, DdVec3 point, IReadOnlyList<TargetCandidate> candidates)
        {
            TargetQueryResult r = SkillTargetQuery.Select(plan, origin, new DdVec3(0f, 0f, 1f), point, candidates);
            return r.Ids.ToArray();
        }

        private static TargetCandidate Enemy(int id, float x, float y = 0f)
        {
            return new TargetCandidate(id, new DdVec3(x, y, 0f), true, false);
        }

        private static TargetCandidate Tamed(int id, float x)
        {
            return new TargetCandidate(id, new DdVec3(x, 0f, 0f), false, false, false, true, 1f, 0);
        }

        private static TargetCandidate PvpOffPlayer(int id, float x)
        {
            return new TargetCandidate(id, new DdVec3(x, 0f, 0f), false, true, true, false, 1f, 0);
        }

        private static ActiveSkillRowV2 Row(SkillTargeting targeting, params string[] extras)
        {
            string raw = string.Join(";", extras);
            var dict = new Dictionary<string, string>(StringComparer.Ordinal);
            string error;
            Assert.True(SkillParamSyntax.TryParsePairs(raw, ';', dict, out error), error);
            return new ActiveSkillRowV2
            {
                SkillId = "CUST_R4A",
                Targeting = targeting,
                TargetParams = SkillParamMap.FromDictionary(dict, raw),
                Delivery = SkillDelivery.Instant,
                Payloads = new List<SkillPayloadSpec>
                {
                    new SkillPayloadSpec(
                        SkillPayloadKind.BreakTerrain,
                        SkillParamMap.FromDictionary(new Dictionary<string, string>(StringComparer.Ordinal) { { "radius", "5" } }, "radius=5"),
                        "break_terrain:radius=5"),
                },
            };
        }

        private static SkillDefV3 DefWithCreatureFilter(string value)
        {
            return new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "CUST_R4A",
                WuhunId = "W01",
                School = "强攻",
                Name = "派系",
                Targeting = SkillTargeting.EnemyCircleSelf,
                Delivery = SkillDelivery.Instant,
                MinRing = 1,
                FixedRing = 0,
                Payloads = new List<SkillDefPayloadV3>(),
                TargetParams = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    { "radius", "5" },
                    { "creature_filter", value }
                }
            };
        }

        private static string ReadSource(params string[] parts)
        {
            string path = Path.Combine(new[] { RepoRoot() }.Concat(parts).ToArray());
            Assert.True(File.Exists(path), "找不到源文件：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        private static int CountOf(string text, string needle)
        {
            int n = 0;
            int i = 0;
            while ((i = text.IndexOf(needle, i, StringComparison.Ordinal)) >= 0)
            {
                n++;
                i += needle.Length;
            }
            return n;
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
