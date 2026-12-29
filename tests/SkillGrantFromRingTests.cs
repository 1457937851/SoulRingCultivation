using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// M8-12a：自定义魂技融入 a 片（池扩展 + 获取规则 + 必定技 + Reroll 补发）的 xUnit 契约。
    ///
    /// 覆盖两条轴：
    /// 1) **基线零变化**：无自定义定义时，随机候选序列与旧 `SkillSystem.GrantFromRing` 内联算法逐位等价
    ///    （基线条目恒 MinRing=1 / FixedRing=0 / Weight=1 ⇒ 均匀整数拨号口径不变，505 主动 + 504 被动零波及）；
    /// 2) **新规则**：min_ring 只过滤随机池 / 必定 &gt; 招牌 &gt; 随机 / 招牌顺延 / 同武魂同环 ≤1 /
    ///    weight 种子锁 / 9 位满 / Reroll 确定性补发 / 注册表 lint 门（N1 承接）。
    ///
    /// 另加调用点与顺序的源码锁（「写了没人调」「必定排在随机之后」是本项目三大断环根因）。
    /// </summary>
    public sealed class SkillGrantFromRingTests
    {
        private const string ActiveFile = "active_skill_defs.csv";
        private const string PassiveFile = "passive_skill_defs.csv";

        private static readonly List<string> EmptyIds = new List<string>();

        // ============================================================================================
        // 一、基线逐位等价（505/504 零变化）
        // ============================================================================================

        /// <summary>
        /// 基线前提：505 主动 + 504 被动全部条目取获取三字段缺省，且权重全 1 ⇒ 宿主走旧的 `Random.Range(0,n)`。
        /// 这三条是「抽签行为零变化」的全部前提，任何一条被改坏都会在这里先炸。
        /// </summary>
        [Fact]
        public void Baseline_EntriesCarryAcquireDefaults()
        {
            var pool = BaselineEntries();
            Assert.Equal(505 + 504, pool.Count);
            for (int i = 0; i < pool.Count; i++)
            {
                Assert.Equal(1, pool[i].MinRing);
                Assert.Equal(0, pool[i].FixedRing);
                Assert.Equal(1f, pool[i].Weight);
            }
            Assert.True(SkillGrantRules.IsUniformWeights(pool));
            // 基线条目也必须全部「第 0 环也能抽」（dd_learnskill 直授 ringYear=0 的旧路径）
            Assert.Equal(1, SkillGrantRules.EffectiveRingOrder(0));
            for (int i = 0; i < pool.Count; i++)
            {
                Assert.True(SkillGrantRules.AllowsRing(pool[i], 0));
            }
        }

        /// <summary>
        /// 随机候选逐位等价：对全部武魂 × 主动/被动 × 六系 × 多组已学场景 × 5 个环序，
        /// 新纯核心 `BuildRandomCandidates` 与旧内联算法给出**完全相同的条目序列**（含三层兜底）。
        /// </summary>
        [Fact]
        public void Baseline_RandomCandidatesIdenticalToLegacyAlgorithm()
        {
            var pool = BaselineEntries();
            var wuhuns = DistinctWuhuns(pool);
            Assert.NotEmpty(wuhuns);
            string[] schools = { "强攻", "敏攻", "控制", "防御", "辅助", "治疗" };
            int[] rings = { 0, 1, 3, 7, 9 };
            int cases = 0;

            for (int w = 0; w < wuhuns.Count; w++)
            {
                var wuhunPool = SubPool(pool, wuhuns[w]);
                var scenarios = LearnedScenarios(wuhunPool);
                for (int ai = 0; ai < 2; ai++)
                {
                    bool wantActive = ai == 0;
                    for (int si = 0; si < schools.Length; si++)
                    {
                        for (int ri = 0; ri < rings.Length; ri++)
                        {
                            for (int li = 0; li < scenarios.Count; li++)
                            {
                                var learned = scenarios[li];
                                var expected = LegacyCandidates(wuhunPool, wantActive, schools[si], learned, LegacySignatureOwed(learned));
                                var actual = SkillGrantRules.BuildRandomCandidates(
                                    wuhunPool, wantActive, schools[si], e => LearnedContains(learned, e.Name), rings[ri],
                                    LegacySignatureOwed(learned));
                                Assert.Equal(Ids(expected), Ids(actual));
                                cases++;
                            }
                        }
                    }
                }
            }
            Assert.True(cases >= 1000, "基线等价用例覆盖不足：" + cases);
        }

        /// <summary>均匀权重时「加权抽取」与「均匀整数拨号」对同一个 roll 必须落在同一下标（分布不变的代数证明）。</summary>
        [Fact]
        public void Baseline_UniformWeights_WeightedPathMatchesUniformPath()
        {
            var pool = BaselineEntries();
            var sample = SubPool(pool, DistinctWuhuns(pool)[0]);
            Assert.True(SkillGrantRules.IsUniformWeights(sample));
            for (int i = 0; i <= 100; i++)
            {
                float roll = i / 101f;
                // 均匀整数拨号口径：Random.Range(0,n) 的下标 == floor(roll * n)
                int uniformPick = (int)(roll * sample.Count);
                if (uniformPick >= sample.Count) uniformPick = sample.Count - 1;
                Assert.Equal(uniformPick, SkillGrantRules.PickWeightedIndex(sample, roll));
            }
        }

        /// <summary>无必定技时，招牌口径与旧代码「还没有主动技能」完全一致（这是 505 招牌行为零变化的锁）。</summary>
        [Fact]
        public void Baseline_NeedsSignature_EqualsLegacyNotHasActive()
        {
            var pool = BaselineEntries();
            var wuhuns = DistinctWuhuns(pool);
            for (int w = 0; w < wuhuns.Count; w++)
            {
                var wuhunPool = SubPool(pool, wuhuns[w]);
                var scenarios = LearnedScenarios(wuhunPool);
                for (int i = 0; i < scenarios.Count; i++)
                {
                    Assert.Equal(LegacySignatureOwed(scenarios[i]),
                        SkillGrantRules.NeedsSignature(LegacyActiveIds(scenarios[i]), EmptyIds));
                }
            }
        }

        // ============================================================================================
        // 二、min_ring（只过滤随机池候选，D5）
        // ============================================================================================

        [Fact]
        public void MinRing_FiltersRandomPoolOnly()
        {
            var pool = new List<SkillGrantEntry>
            {
                Entry("BASE_A", "W01", "active", "强攻", "基线甲", 0, 1, 0, 1f),
                Entry("CUST_A", "W01", "active", "强攻", "自定义甲", 0, 3, 0, 1f),
            };
            // 第 2 环：min_ring=3 的自定义技还抽不到（验收口径：第 2 环抽不到、第 3 环起可抽到）
            Assert.Equal(new[] { "BASE_A" }, Ids(SkillGrantRules.BuildRandomCandidates(pool, true, "强攻", null, 2, false)));
            // 第 3 环：进入候选池
            Assert.Equal(new[] { "BASE_A", "CUST_A" }, Ids(SkillGrantRules.BuildRandomCandidates(pool, true, "强攻", null, 3, false)));
            // 第 1 环与第 0 环（未吸收环的直授路径）都抽不到
            Assert.Equal(new[] { "BASE_A" }, Ids(SkillGrantRules.BuildRandomCandidates(pool, true, "强攻", null, 1, false)));
            Assert.Equal(new[] { "BASE_A" }, Ids(SkillGrantRules.BuildRandomCandidates(pool, true, "强攻", null, 0, false)));
        }

        [Fact]
        public void MinRing_DoesNotApplyToSignatureOrFixed()
        {
            // 招牌：自定义招牌技 min_ring=9 在第 1 环仍被强制（D5：min_ring 不作用于招牌强制）
            var sigPool = new List<SkillGrantEntry>
            {
                Entry("BASE_A", "W01", "active", "强攻", "基线甲", 0, 1, 0, 1f),
                Entry("CUST_SIG", "W01", "active", "强攻", "招牌自定义", 1, 9, 0, 1f),
            };
            Assert.Equal(new[] { "CUST_SIG" }, Ids(SkillGrantRules.BuildRandomCandidates(sigPool, true, "强攻", null, 1, true)));

            // 必定技：fixed_ring=2 但 min_ring=5，第 2 环照样直授（min_ring 不作用于必定技）
            var fixedPool = new List<SkillGrantEntry>
            {
                Entry("CUST_FIX", "W01", "active", "强攻", "必定技", 0, 5, 2, 1f),
            };
            int dup;
            Assert.NotNull(SkillGrantRules.FindFixed(fixedPool, 2, out dup));
            Assert.Equal(0, dup);
        }

        /// <summary>三层回退也守 min_ring：只有被 min_ring 挡住的自定义技时，第 2 环必须空候选（不能翻回池外）。</summary>
        [Fact]
        public void MinRing_StillHoldsOnFallbackPasses()
        {
            var pool = new List<SkillGrantEntry>
            {
                Entry("CUST_LATE", "W01", "passive", "强攻", "晚到被动", 0, 5, 0, 1f),
            };
            Assert.Empty(SkillGrantRules.BuildRandomCandidates(pool, true, "强攻", null, 2, false));
            Assert.Empty(SkillGrantRules.BuildRandomCandidates(pool, false, "", null, 4, false));
            Assert.Equal(new[] { "CUST_LATE" }, Ids(SkillGrantRules.BuildRandomCandidates(pool, false, "", null, 5, false)));
        }

        // ============================================================================================
        // 三、必定技（D5：必定 > 招牌 > 随机，同武魂同环 ≤1）
        // ============================================================================================

        [Fact]
        public void FindFixed_MatchesCurrentRingOnly()
        {
            var pool = new List<SkillGrantEntry>
            {
                Entry("CUST_F1", "W01", "active", "强攻", "必定一环", 0, 1, 1, 1f),
                Entry("CUST_F3", "W01", "active", "强攻", "必定三环", 0, 1, 3, 1f),
                Entry("CUST_R", "W01", "active", "强攻", "纯随机", 0, 1, 0, 1f),
            };
            int dup;
            Assert.Equal("CUST_F1", SkillGrantRules.FindFixed(pool, 1, out dup).SkillId);
            Assert.Equal(0, dup);
            Assert.Equal("CUST_F3", SkillGrantRules.FindFixed(pool, 3, out dup).SkillId);
            Assert.Null(SkillGrantRules.FindFixed(pool, 2, out dup));
            // 第 0 环（未吸收环的直授路径）生效值 = 1 ⇒ 命中一环必定技
            Assert.Equal("CUST_F1", SkillGrantRules.FindFixed(pool, 0, out dup).SkillId);
        }

        /// <summary>同环 ≥2 必定技：只取池内第一个，并报出多余条数（注册表/ lint 才是第一道防线，这里兜底不抛）。</summary>
        [Fact]
        public void FindFixed_DuplicateRingTakesFirstAndReports()
        {
            var pool = new List<SkillGrantEntry>
            {
                Entry("CUST_A", "W01", "active", "强攻", "甲", 0, 1, 2, 1f),
                Entry("CUST_B", "W01", "active", "强攻", "乙", 0, 1, 2, 1f),
                Entry("CUST_C", "W01", "active", "强攻", "丙", 0, 1, 2, 1f),
            };
            int dup;
            Assert.Equal("CUST_A", SkillGrantRules.FindFixed(pool, 2, out dup).SkillId);
            Assert.Equal(2, dup);
        }

        /// <summary>
        /// D5 招牌顺延：第 1 环必定技（主动）直授后，招牌名额未兑现 ⇒ 第 2 环抽到主动时强制招牌，
        /// 而不是随便发一个随机主动。
        /// </summary>
        [Fact]
        public void Signature_DeferredToNextRandomActiveSlot()
        {
            var basePool = BaselineEntries();
            string wuhun = DistinctWuhuns(basePool)[0];
            var pool = new List<SkillGrantEntry>(SubPool(basePool, wuhun));
            var signature = pool.Find(e => e.Type == "active" && e.CsvSlot == 1);
            Assert.NotNull(signature);

            var fixedEntry = Entry("CUST_F1", wuhun, "active", "强攻", "一环必定", 0, 1, 1, 1f);
            pool.Add(fixedEntry);
            var fixedIds = new List<string> { fixedEntry.SkillId };

            // 环 1：必定技命中（不掷随机）
            int dup;
            Assert.Equal("CUST_F1", SkillGrantRules.FindFixed(pool, 1, out dup).SkillId);
            // 环 2：已学主动只有「必定技」⇒ 招牌仍欠 ⇒ 候选被招牌独占
            var learnedActives = new List<string> { fixedEntry.SkillId };
            Assert.True(SkillGrantRules.NeedsSignature(learnedActives, fixedIds));
            var learned = new FakeLearned();
            learned.Add(fixedEntry);
            var candidates = SkillGrantRules.BuildRandomCandidates(pool, true, "强攻", learned.IsLearned, 2, true);
            Assert.Equal(new[] { signature.SkillId }, Ids(candidates));
            // 招牌发放后（已学里出现基线主动）⇒ 不再欠，回到普通随机
            Assert.False(SkillGrantRules.NeedsSignature(new List<string> { fixedEntry.SkillId, signature.SkillId }, fixedIds));
        }

        [Fact]
        public void NeedsSignature_NoActive_OrOnlyFixed_IsOwed()
        {
            var fixedIds = new List<string> { "CUST_FIX" };
            Assert.True(SkillGrantRules.NeedsSignature(EmptyIds, fixedIds));
            Assert.True(SkillGrantRules.NeedsSignature(new[] { "CUST_FIX" }, fixedIds));
            Assert.False(SkillGrantRules.NeedsSignature(new[] { "CUST_FIX", "W01_A01" }, fixedIds));
            Assert.False(SkillGrantRules.NeedsSignature(new[] { "" }, fixedIds)); // 身份不明按已兑现（宁可漏发不双发）
        }

        // ============================================================================================
        // 四、weight（D2：默认 1 均匀，种子锁）
        // ============================================================================================

        [Fact]
        public void Weight_BoundariesAreExact()
        {
            var pool = new List<SkillGrantEntry>
            {
                Entry("CUST_W3", "W01", "active", "强攻", "权重三", 0, 1, 0, 3f),
                Entry("CUST_W1", "W01", "active", "强攻", "权重一", 0, 1, 0, 1f),
            };
            Assert.False(SkillGrantRules.IsUniformWeights(pool));
            Assert.Equal(0, SkillGrantRules.PickWeightedIndex(pool, 0f));
            Assert.Equal(0, SkillGrantRules.PickWeightedIndex(pool, 0.7499f));
            Assert.Equal(1, SkillGrantRules.PickWeightedIndex(pool, 0.75f));
            Assert.Equal(1, SkillGrantRules.PickWeightedIndex(pool, 0.999f));
        }

        [Fact]
        public void Weight_ZeroExcluded_AllZeroMeansNothingSelectable()
        {
            var withZero = new List<SkillGrantEntry>
            {
                Entry("CUST_A", "W01", "active", "强攻", "甲", 0, 1, 0, 1f),
                Entry("CUST_B", "W01", "active", "强攻", "乙", 0, 1, 0, 0f),
            };
            // 权重 0 永不被抽中（哪怕 roll 落在它的区间）
            Assert.Equal(0, SkillGrantRules.PickWeightedIndex(withZero, 0.99f));

            // 全 0 ⇒ 无可选（-1），不退回均匀把 weight=0 的抽出来
            var allZero = new List<SkillGrantEntry>
            {
                Entry("CUST_A", "W01", "active", "强攻", "甲", 0, 1, 0, 0f),
                Entry("CUST_B", "W01", "active", "强攻", "乙", 0, 1, 0, 0f),
            };
            Assert.Equal(-1, SkillGrantRules.PickWeightedIndex(allZero, 0.6f));
            Assert.Equal(-1, SkillGrantRules.PickWeightedIndex(new List<SkillGrantEntry>(), 0.6f));
        }

        /// <summary>种子锁：固定 LCG 序列 + 3:1 权重 ⇒ 命中次数写死，任何公式漂移都会炸。</summary>
        [Fact]
        public void Weight_SeedLockedDistribution()
        {
            var pool = new List<SkillGrantEntry>
            {
                Entry("CUST_W3", "W01", "active", "强攻", "权重三", 0, 1, 0, 3f),
                Entry("CUST_W1", "W01", "active", "强攻", "权重一", 0, 1, 0, 1f),
            };
            var counts = new int[2];
            var rolls = LcgRolls(10000);
            for (int i = 0; i < rolls.Count; i++)
            {
                int idx = SkillGrantRules.PickWeightedIndex(pool, rolls[i]);
                Assert.InRange(idx, 0, 1);
                counts[idx]++;
            }
            Assert.Equal(10000, counts[0] + counts[1]);
            // 种子锁：同一 LCG 序列 + 3:1 权重 ⇒ 命中次数写死（任何公式/比较符漂移都会炸）
            Assert.Equal(7546, counts[0]);
            Assert.Equal(2454, counts[1]);
            Assert.Equal(counts[0], RepeatWeightedDraws(pool, 10000, 0));
        }

        // ============================================================================================
        // 五、9 位满（D4：不发环照记）
        // ============================================================================================

        [Fact]
        public void FullSlots_NoSupplementPlanned()
        {
            var pool = new List<SkillGrantEntry>
            {
                Entry("CUST_F1", "W01", "active", "强攻", "必定一环", 1, 1, 1, 1f),
            };
            var plan = SkillGrantRules.PlanRerollSupplement(pool, 5, 0, null, EmptyIds, new List<string> { "CUST_F1" });
            Assert.Empty(plan); // freeSlots=0 ⇒ 一条都不补（不挤占玩家已学技能）
        }

        [Fact]
        public void Supplement_RespectsFreeSlots()
        {
            var pool = new List<SkillGrantEntry>
            {
                Entry("CUST_F1", "W01", "active", "强攻", "必定一环", 1, 1, 1, 1f),
                Entry("CUST_F3", "W01", "active", "强攻", "必定三环", 1, 1, 3, 1f),
            };
            var fixedIds = new List<string> { "CUST_F1", "CUST_F3" };
            var plan1 = SkillGrantRules.PlanRerollSupplement(pool, 5, 1, null, EmptyIds, fixedIds);
            Assert.Equal(new[] { "CUST_F1" }, Ids(plan1));
            var plan2 = SkillGrantRules.PlanRerollSupplement(pool, 5, 2, null, EmptyIds, fixedIds);
            Assert.Equal(new[] { "CUST_F1", "CUST_F3" }, Ids(plan2));
        }

        // ============================================================================================
        // 六、Reroll 确定性补发（D1）
        // ============================================================================================

        /// <summary>
        /// D1：保留环 ⇒ 补 `fixed_ring ≤ 当前环数` 的必定技（按环序升序，同环按 skillId），
        /// 招牌按首主动规则补，**随机池不补抽**。
        /// </summary>
        [Fact]
        public void RerollSupplement_FixedAtOrBelowRingsPlusSignature_RandomNotRedrawn()
        {
            var basePool = BaselineEntries();
            string wuhun = DistinctWuhuns(basePool)[0];
            var pool = new List<SkillGrantEntry>(SubPool(basePool, wuhun));
            var signature = pool.Find(e => e.Type == "active" && e.CsvSlot == 1);
            Assert.NotNull(signature);

            pool.Add(Entry("CUST_F3", wuhun, "active", "强攻", "三环必定", 0, 1, 3, 1f));
            pool.Add(Entry("CUST_F5", wuhun, "active", "强攻", "五环必定", 0, 1, 5, 1f));
            pool.Add(Entry("CUST_RND", wuhun, "active", "强攻", "纯随机", 0, 1, 0, 1f));
            var fixedIds = new List<string> { "CUST_F3", "CUST_F5" };

            // 当前 4 环：只补 fixed_ring ≤ 4 的（F3），F5 不够环不发
            var plan4 = SkillGrantRules.PlanRerollSupplement(pool, 4, 9, null, EmptyIds, fixedIds);
            Assert.Equal(new[] { "CUST_F3", signature.SkillId }, Ids(plan4));
            Assert.DoesNotContain("CUST_RND", Ids(plan4));
            Assert.DoesNotContain("CUST_F5", Ids(plan4));

            // 当前 5 环：F3 + F5 + 招牌
            var plan5 = SkillGrantRules.PlanRerollSupplement(pool, 5, 9, null, EmptyIds, fixedIds);
            Assert.Equal(new[] { "CUST_F3", "CUST_F5", signature.SkillId }, Ids(plan5));

            // 确定性：同输入重复调用结果一致（不消耗随机数、不依赖字典序）
            Assert.Equal(Ids(plan5), Ids(SkillGrantRules.PlanRerollSupplement(pool, 5, 9, null, EmptyIds, fixedIds)));
        }

        [Fact]
        public void RerollSupplement_SkipsLearnedAndHonoursSignatureRule()
        {
            var pool = new List<SkillGrantEntry>
            {
                Entry("CUST_F1", "W01", "active", "强攻", "必定一环", 0, 1, 1, 1f),
                Entry("CUST_SIG", "W01", "active", "强攻", "招牌", 1, 1, 0, 1f),
                Entry("CUST_RND", "W01", "passive", "强攻", "随机被动", 0, 1, 0, 1f),
            };
            var fixedIds = new List<string> { "CUST_F1" };
            // 已学必定技（同名）⇒ 不重复补
            var learned = new FakeLearned();
            learned.Add(new SkillGrantEntry { SkillId = "CUST_F1", WuhunId = "W01", Type = "active", Name = "必定一环" });
            var plan = SkillGrantRules.PlanRerollSupplement(pool, 3, 9, learned.IsLearned, EmptyIds, fixedIds);
            Assert.Equal(new[] { "CUST_SIG" }, Ids(plan));

            // 已有非必定主动 ⇒ 招牌不补
            var plan2 = SkillGrantRules.PlanRerollSupplement(pool, 3, 9, null, new List<string> { "W01_A01" }, fixedIds);
            Assert.Equal(new[] { "CUST_F1" }, Ids(plan2));
        }

        // ============================================================================================
        // 七、注册表（池扩展 + N1 load-time lint 门）
        // ============================================================================================

        [Fact]
        public void Registry_MapsAcquireFieldsAndKeepsOwnWuhun()
        {
            var def = BuildDef("CUST_OK", "B18", 2, 4, 2.5f);
            var built = SkillCustomGrantRegistry.Build(new[] { def });
            Assert.Empty(built.Diagnostics);
            Assert.Single(built.Entries);
            var e = built.Entries[0];
            Assert.Equal("CUST_OK", e.SkillId);
            Assert.Equal("B18", e.WuhunId);   // 直接挂目标 wuhun，不被 B18→B01 老池回退带走
            Assert.Equal("active", e.Type);
            Assert.Equal(2, e.MinRing);
            Assert.Equal(4, e.FixedRing);
            Assert.Equal(2.5f, e.Weight);
        }

        [Fact]
        public void Registry_EnabledFalseNotInPool_AndNoAlarm()
        {
            var def = BuildDef("CUST_OFF", "W01", 1, 0, 1f);
            def.Enabled = false;
            var built = SkillCustomGrantRegistry.Build(new[] { def });
            Assert.Empty(built.Entries);
            Assert.Empty(built.Diagnostics); // 服主有意停用，不算坏件
            Assert.Equal(0, built.SkippedCount);
        }

        [Fact]
        public void Registry_ManualOnlyNotInRandomPool()
        {
            var def = BuildDef("CUST_MANUAL", "W01", 1, 0, 1f);
            def.AcquireMode = SkillDefAcquireMode.Manual;
            var built = SkillCustomGrantRegistry.Build(new[] { def });
            Assert.Empty(built.Entries);
            Assert.Equal(1, built.ManualCount);
            Assert.Equal(0, built.SkippedCount);
        }

        [Fact]
        public void Registry_FixedWithoutRingRejected()
        {
            var def = BuildDef("CUST_NOFIX", "W01", 1, 0, 1f);
            def.AcquireMode = SkillDefAcquireMode.Fixed; // fixed 却没配环序
            var built = SkillCustomGrantRegistry.Build(new[] { def });
            Assert.Empty(built.Entries);
            Assert.Equal(1, built.SkippedCount);
            Assert.Contains("fixed_ring=0", built.Diagnostics[0]);
        }

        [Fact]
        public void Registry_FixedRing7Rejected()
        {
            var def = BuildDef("CUST_R7", "W01", 1, 7, 1f);
            var built = SkillCustomGrantRegistry.Build(new[] { def });
            Assert.Empty(built.Entries);
            Assert.Contains("真身", built.Diagnostics[0]);
        }

        /// <summary>N1 承接：存量旧定义 delivery 坏件（缺 speed 的 projectile）不再静默消失。</summary>
        [Fact]
        public void Registry_LintRed_ProjectileWithoutSpeed_SkippedWithDiagnostic()
        {
            var def = BuildDef("CUST_BADDELIVERY", "W01", 1, 0, 1f);
            def.Delivery = SkillDelivery.Projectile;
            def.DeliveryParams.Remove("speed");
            var built = SkillCustomGrantRegistry.Build(new[] { def });
            Assert.Empty(built.Entries);
            Assert.Equal(1, built.SkippedCount);
            Assert.Contains(SkillDefV3Lint.RDeliveryRequiredKeyMissing, built.Diagnostics[0]);
            // 诊断必须是人话（含字段/建议），不是裸规则码
            Assert.Contains("建议", built.Diagnostics[0]);
        }

        [Fact]
        public void Registry_SameWuhunSameRing_OnlyFirstFixed()
        {
            var first = BuildDef("CUST_F1A", "W01", 1, 2, 1f);
            var second = BuildDef("CUST_F1B", "W01", 1, 2, 1f);
            var built = SkillCustomGrantRegistry.Build(new[] { first, second });
            Assert.Single(built.Entries);
            Assert.Equal("CUST_F1A", built.Entries[0].SkillId);
            Assert.Equal(1, built.SkippedCount);
            Assert.Contains("同环只收 1 个", built.Diagnostics[0]);
            // 另一环 / 另一武魂不受影响（同环唯一按 wuhun_id 分键）
            var other = BuildDef("CUST_F1C", "W02", 1, 2, 1f);
            var built2 = SkillCustomGrantRegistry.Build(new[] { first, other });
            Assert.Equal(2, built2.Entries.Count);
            Assert.Empty(built2.Diagnostics);
        }

        /// <summary>
        /// 被动入池波 S2 改判：无效果载荷、也无 passive_link 的被动仍拒收（规格 §2.2 E3）；
        /// 「有效果载荷的被动入池」与「被动占魂技位不占按键」两条见 <c>PassivePoolChainTests</c>。
        /// </summary>
        [Fact]
        public void Registry_PassiveWithoutEffectsOrLink_Rejected()
        {
            var def = BuildDef("CUST_PAS", "W01", 1, 0, 1f);
            def.Kind = SkillDefKind.Passive;
            var built = SkillCustomGrantRegistry.Build(new[] { def });
            Assert.Empty(built.Entries);
            Assert.Empty(built.PassiveRows);          // S2：被动有自己的通道，但无效果载荷 ⇒ 两边都不收
            Assert.Contains("被动", built.Diagnostics[0]);
            Assert.Contains("passive_effects", built.Diagnostics[0]);
        }

        [Fact]
        public void Registry_DuplicateSkillId_OnlyFirst()
        {
            var a = BuildDef("CUST_DUP", "W01", 1, 0, 1f);
            var b = BuildDef("CUST_DUP", "W01", 2, 0, 1f);
            var built = SkillCustomGrantRegistry.Build(new[] { a, b });
            Assert.Single(built.Entries);
            Assert.Equal(1, built.Entries[0].MinRing);
            Assert.Contains("skill_id 重复", built.Diagnostics[0]);
        }

        [Fact]
        public void Registry_EmptyInput_NoEntriesNoDiagnostics()
        {
            Assert.Empty(SkillCustomGrantRegistry.Build(null).Entries);
            Assert.Empty(SkillCustomGrantRegistry.Build(new SkillDefV3[0]).Diagnostics);
        }

        // ============================================================================================
        // 八、调用点与顺序源码锁（防「写了没人调」「必定排在随机之后」）
        // ============================================================================================

        [Fact]
        public void SourceLock_GrantChainCallSites()
        {
            string skillSystem = ReadSource("src/SkillSystem.cs");
            string soul = ReadSource("src/DouluoDalu.cs");

            // 池扩展：授予时按 wuhun_id 取自定义条目
            Assert.Contains("CustomEntriesOf(soul.SoulId)", skillSystem);
            // 必定技必须先于随机拨号（顺序类缺陷用源码锁钉先后）
            int fixedIdx = skillSystem.IndexOf("SkillGrantRules.FindFixed(", StringComparison.Ordinal);
            int randomIdx = skillSystem.IndexOf("SkillGrantRules.BuildRandomCandidates(", StringComparison.Ordinal);
            int pickIdx = skillSystem.IndexOf("SkillGrantRules.IsUniformWeights(", StringComparison.Ordinal);
            Assert.True(fixedIdx > 0 && randomIdx > fixedIdx, "必定技判定必须排在随机候选之前");
            Assert.True(pickIdx > randomIdx, "随机候选必须先建好再拨号");
            // 505 基线零变化：均匀权重时仍走旧的整数拨号
            Assert.Contains("UnityEngine.Random.Range(0, candidates.Count)", skillSystem);
            // D4：9 位满照记审计（不静默）
            Assert.Contains("本环不发魂技", skillSystem);
            // D1 补发已于 2026-12-08 尘拍板下线（洗练终态 = 普通武魂技能 0 条）：
            // 规则载体保留（SkillSystem.SupplementAfterReroll + Core PlanRerollSupplement，片 4 路径 A 先例），
            // 但**宿主生产调用点必须为 0**——重接线（把洗练又变成“自带技能”）由本锁抓出。
            Assert.DoesNotContain("SkillSystem.SupplementAfterReroll(this)", soul);
            Assert.Equal(0, CountOccurrences(soul, "SupplementAfterReroll("));
            Assert.Equal(1, CountOccurrences(skillSystem, "public static int SupplementAfterReroll("));
            // 洗练后只剩真身授槽（≥7 环）这一个真身机制入口
            // ⚠ S16 同步（2026-12-17 尘拍板洗练 v2）：洗练改为清技能（含 slot7 真身槽）+清魂环+钳 10，
            // 环清零后不再需要真身授槽 ⇒ 宿主调用点下线（规则载体与测试仍保留，仅不再接线）。
            Assert.DoesNotContain("SkillSystem.EnsureTrueBodyAfterReroll(this)", soul);
            Assert.Equal(1, CountOccurrences(skillSystem, "public static int EnsureTrueBodyAfterReroll("));
            // 注册表 lint 门（N1）与启用开关
            Assert.Contains("SkillCustomGrantRegistry.Build", skillSystem);
            // 自定义技施放防错放：只认精确 skillId 计划（不能按槽位猜成基线技）
            Assert.Contains("IsCustomGrantSkill(skill)", skillSystem);
            Assert.Contains("TryGetPlan(skill.SkillId, out v2Plan)", skillSystem);
            Assert.Contains("s_customSkillIds", skillSystem);
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        private sealed class FakeLearned
        {
            private readonly List<string> _names = new List<string>();

            public void Add(SkillGrantEntry e)
            {
                if (e != null) _names.Add(e.Name);
            }

            public bool IsLearned(SkillGrantEntry e)
            {
                return e != null && _names.Contains(e.Name);
            }
        }

        private static SkillGrantEntry Entry(string id, string wuhun, string type, string school, string name,
            int csvSlot, int minRing, int fixedRing, float weight)
        {
            return new SkillGrantEntry
            {
                SkillId = id,
                WuhunId = wuhun,
                Type = type,
                School = school,
                Name = name,
                CsvSlot = csvSlot,
                MinRing = minRing,
                FixedRing = fixedRing,
                Weight = weight
            };
        }

        /// <summary>基线池：505 主动 + 504 被动，走与宿主同一条 `CreateFromV2Rows` 归一化链路。</summary>
        private static List<SkillGrantEntry> BaselineEntries()
        {
            var activeErrors = new List<string>();
            var active = SkillCsvV2Parser.ParseActiveCsv(ReadDataText(ActiveFile), ActiveFile, activeErrors);
            Assert.Empty(activeErrors);
            var passiveErrors = new List<string>();
            var passive = SkillCsvV2Parser.ParsePassiveCsv(ReadDataText(PassiveFile), PassiveFile, passiveErrors);
            Assert.Empty(passiveErrors);

            var catalog = SkillCatalog.CreateFromV2Rows(active, passive);
            var entries = new List<SkillGrantEntry>();
            var defs = catalog.Definitions;
            for (int i = 0; i < defs.Count; i++)
            {
                entries.Add(SkillGrantEntry.FromDefData(defs[i], 1, 0, 1f));
            }
            return entries;
        }

        private static List<string> DistinctWuhuns(List<SkillGrantEntry> pool)
        {
            var list = new List<string>();
            for (int i = 0; i < pool.Count; i++)
            {
                if (!list.Contains(pool[i].WuhunId)) list.Add(pool[i].WuhunId);
            }
            return list;
        }

        private static List<SkillGrantEntry> SubPool(List<SkillGrantEntry> pool, string wuhun)
        {
            var list = new List<SkillGrantEntry>();
            for (int i = 0; i < pool.Count; i++)
            {
                if (pool[i].WuhunId == wuhun) list.Add(pool[i]);
            }
            return list;
        }

        /// <summary>已学场景集：空 / 首主动 / 首被动 / 主动+被动 / 招牌主动。</summary>
        private static List<List<SkillGrantEntry>> LearnedScenarios(List<SkillGrantEntry> pool)
        {
            var list = new List<List<SkillGrantEntry>> { new List<SkillGrantEntry>() };
            SkillGrantEntry firstActive = null;
            SkillGrantEntry firstPassive = null;
            SkillGrantEntry signature = null;
            for (int i = 0; i < pool.Count; i++)
            {
                var e = pool[i];
                if (e.Type == "active")
                {
                    if (firstActive == null) firstActive = e;
                    if (signature == null && e.CsvSlot == 1) signature = e;
                }
                else if (firstPassive == null) firstPassive = e;
            }
            if (firstActive != null) list.Add(new List<SkillGrantEntry> { firstActive });
            if (firstPassive != null) list.Add(new List<SkillGrantEntry> { firstPassive });
            if (firstActive != null && firstPassive != null) list.Add(new List<SkillGrantEntry> { firstActive, firstPassive });
            if (signature != null && signature != firstActive) list.Add(new List<SkillGrantEntry> { signature });
            return list;
        }

        /// <summary>
        /// 旧代码（505 行）的随机候选内联算法，原样搬来做对照：类型 → 系别 → 未学 → 招牌 → 三层兜底。
        /// 这里的任何「顺手优化」都会让等价性断言失去意义，故刻意保持逐行同构。
        /// </summary>
        private static List<SkillGrantEntry> LegacyCandidates(List<SkillGrantEntry> pool, bool wantActive, string school,
            List<SkillGrantEntry> learned, bool signatureOwed)
        {
            var candidates = new List<SkillGrantEntry>();
            for (int i = 0; i < pool.Count; i++)
            {
                var d = pool[i];
                if (d.Type != (wantActive ? "active" : "passive")) continue;
                if (d.School != school && d.School != "") continue;
                if (LearnedContains(learned, d.Name)) continue;
                candidates.Add(d);
            }
            if (wantActive && signatureOwed)
            {
                for (int i = 0; i < pool.Count; i++)
                {
                    var d = pool[i];
                    if (d.Type != "active" || d.CsvSlot != 1) continue;
                    if (LearnedContains(learned, d.Name)) continue;
                    candidates.Clear();
                    candidates.Add(d);
                    break;
                }
            }
            if (candidates.Count == 0)
            {
                for (int i = 0; i < pool.Count; i++)
                {
                    var d = pool[i];
                    if (d.Type != (wantActive ? "active" : "passive")) continue;
                    if (LearnedContains(learned, d.Name)) continue;
                    candidates.Add(d);
                }
            }
            if (candidates.Count == 0)
            {
                for (int i = 0; i < pool.Count; i++)
                {
                    var d = pool[i];
                    if (LearnedContains(learned, d.Name)) continue;
                    candidates.Add(d);
                }
            }
            return candidates;
        }

        private static bool LegacySignatureOwed(List<SkillGrantEntry> learned)
        {
            for (int i = 0; i < learned.Count; i++)
            {
                if (learned[i].Type == "active") return false;
            }
            return true;
        }

        private static List<string> LegacyActiveIds(List<SkillGrantEntry> learned)
        {
            var ids = new List<string>();
            for (int i = 0; i < learned.Count; i++)
            {
                if (learned[i].Type == "active") ids.Add(learned[i].SkillId);
            }
            return ids;
        }

        private static bool LearnedContains(List<SkillGrantEntry> learned, string name)
        {
            for (int i = 0; i < learned.Count; i++)
            {
                if (learned[i].Name == name) return true;
            }
            return false;
        }

        private static string[] Ids(List<SkillGrantEntry> list)
        {
            var ids = new string[list.Count];
            for (int i = 0; i < list.Count; i++) ids[i] = list[i].SkillId;
            return ids;
        }

        private static List<float> LcgRolls(int count)
        {
            var rolls = new List<float>(count);
            uint state = 20261127u;
            for (int i = 0; i < count; i++)
            {
                state = unchecked(state * 1664525u + 1013904223u);
                rolls.Add((state >> 8) / 16777216f);
            }
            return rolls;
        }

        private static int RepeatWeightedDraws(List<SkillGrantEntry> pool, int count, int watchIndex)
        {
            var rolls = LcgRolls(count);
            int hits = 0;
            for (int i = 0; i < rolls.Count; i++)
            {
                if (SkillGrantRules.PickWeightedIndex(pool, rolls[i]) == watchIndex) hits++;
            }
            return hits;
        }

        private static int CountOccurrences(string text, string needle)
        {
            int n = 0;
            int idx = 0;
            while ((idx = text.IndexOf(needle, idx, StringComparison.Ordinal)) >= 0)
            {
                n++;
                idx += needle.Length;
            }
            return n;
        }

        /// <summary>造一个 lint 绿的自定义定义（Damage 效果块 + 瞬时投送 = 零必需键，无黄无红）。</summary>
        private static SkillDefV3 BuildDef(string skillId, string wuhunId, int minRing, int fixedRing, float weight)
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = skillId,
                WuhunId = wuhunId,
                School = "强攻",
                Name = "测试技",
                DescAuto = true,
                Enabled = true,
                AcquireMode = fixedRing >= 1 ? SkillDefAcquireMode.Fixed : SkillDefAcquireMode.Random,
                MinRing = minRing,
                FixedRing = fixedRing,
                Weight = weight,
                Targeting = SkillTargeting.Self,
                Delivery = SkillDelivery.Instant,
                Slot = 0,
                DmgScale = 1f,
                Cd = 5f,
                CostSpirit = 10f,
                DefVersion = 3
            };
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });
            return def;
        }

        private static string ReadDataText(string name)
        {
            string path = Path.Combine(RepoRoot(), "data", name);
            Assert.True(File.Exists(path), "找不到数据文件：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        private static string ReadSource(string relativePath)
        {
            string path = Path.Combine(RepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(path), "找不到源码文件：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }

    internal static class SkillGrantTestListExtensions
    {
        internal static SkillGrantEntry Find(this List<SkillGrantEntry> list, Func<SkillGrantEntry, bool> predicate)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (predicate(list[i])) return list[i];
            }
            return null;
        }
    }
}
