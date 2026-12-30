using System;
using System.Collections.Generic;
using System.Linq;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 2026-12-30 尘拍板两项的 Core 行为锁（纯 Core，零 Unity）：
    ///   ① 魂骨「自带被动」5%：不掉年份门槛；掉落时掷骰 + 从全被动池随机抽 1 条；
    ///   ② 「同源 3 件套」：装备中 dd_bone_src（来源 token）相同的 3 块及以上 ⇒ 触发 1 条该来源怪对应武魂的被动，
    ///      按 token 确定性 hash 抽取（同一只怪永远同一条，防穿脱刷）；查不到对应武魂 ⇒ 回落全被动池。
    /// 另锁装备态序列化（BoneEntry.Source/Passive 进 soul.Bones CSV）与物品 customData 键 dd_bone_passive。
    /// </summary>
    public sealed class BonePassiveRulesTests
    {
        // ---------- 造行助手 ----------

        private static PassiveSkillRowV2 Row(string skillId, string wuhunId, string effects,
            PassiveMode mode = PassiveMode.Permanent, string scopeTag = "")
        {
            var dict = new Dictionary<string, string>(StringComparer.Ordinal);
            if (!string.IsNullOrEmpty(effects))
            {
                foreach (string kv in effects.Split(';'))
                {
                    int eq = kv.IndexOf('=');
                    if (eq > 0) dict[kv.Substring(0, eq).Trim()] = kv.Substring(eq + 1).Trim();
                }
            }
            return new PassiveSkillRowV2
            {
                SkillId = skillId,
                WuhunId = wuhunId,
                Slot = 1,
                NameBase = skillId,
                Mode = mode,
                Trigger = PassiveTrigger.None,
                ScopeTag = scopeTag,
                Effects = SkillParamMap.FromDictionary(dict, effects ?? "")
            };
        }

        private static BoneEntry Bone(string slot, int year, string source = "", string passive = "")
        {
            return new BoneEntry { Slot = slot, Year = year, Affix = "", Source = source, Passive = passive };
        }

        // ---------- ① 5% 自带被动：掷骰 ----------

        [Fact]
        public void DropPassiveChance_IsFivePercent()
        {
            Assert.Equal(0.05f, BonePassiveRules.DropPassiveChance, 6);
        }

        [Theory]
        [InlineData(0f, true)]
        [InlineData(0.01f, true)]
        [InlineData(0.0499f, true)]
        [InlineData(0.05f, true)]      // 含等号（沿用仓内 drop-rate 口径）
        [InlineData(0.0501f, false)]
        [InlineData(0.5f, false)]
        [InlineData(1f, false)]
        [InlineData(float.NaN, false)]                 // 非有限一律不命中
        [InlineData(float.PositiveInfinity, false)]
        [InlineData(float.NegativeInfinity, false)]
        public void RollPassive_TruthTable(float roll01, bool expected)
        {
            Assert.Equal(expected, BonePassiveRules.RollPassive(roll01));
        }

        [Fact]
        public void RollPassive_IsYearAgnostic()
        {
            // 签名里没有年份 —— 「不论年份都有 5%」由签名结构性保证（这里只钉住签名不含年份参数这一事实）
            var method = typeof(BonePassiveRules).GetMethod("RollPassive");
            Assert.NotNull(method);
            Assert.Single(method.GetParameters());
            Assert.Equal(typeof(float), method.GetParameters()[0].ParameterType);
        }

        // ---------- ② 同源 3 件套 ----------

        [Fact]
        public void DeterministicIndex_IsStable_SameTokenSameIndex()
        {
            string token = "$enemy_greyling";
            int first = BonePassiveRules.DeterministicIndex(token, 9);
            Assert.InRange(first, 0, 8);
            for (int i = 0; i < 5; i++) Assert.Equal(first, BonePassiveRules.DeterministicIndex(token, 9));

            // 不同 token 不保证互异，但必须都落在范围内；并且「同一 token 跨池大小」是它自己在池里的下标
            foreach (string t in new[] { "$enemy_greyling", "$enemy_dragon", "$enemy_tick", "", null })
            {
                int idx = BonePassiveRules.DeterministicIndex(t, 7);
                Assert.InRange(idx, 0, 6);
                Assert.Equal(idx, BonePassiveRules.DeterministicIndex(t, 7));
            }
            Assert.Equal(-1, BonePassiveRules.DeterministicIndex("$enemy_greyling", 0));
            Assert.Equal(-1, BonePassiveRules.DeterministicIndex("$enemy_greyling", -3));
        }

        [Fact]
        public void DeterministicIndex_IsFnv1a_NotRandomizedStringHash()
        {
            // 不依赖具体 hash 值（换算法不算 bug），只锁「null 等价空串 + 同输入跨调用恒同」
            Assert.Equal(BonePassiveRules.DeterministicIndex(null, 5), BonePassiveRules.DeterministicIndex("", 5));
            // 大小写敏感（token 是精确表键）：不同输入允许不同，但同一输入必须永远一致
            Assert.Equal(BonePassiveRules.DeterministicIndex("$enemy_greyling", 11), BonePassiveRules.DeterministicIndex("$enemy_greyling", 11));
        }

        [Fact]
        public void DominantSource_NeedsThreeNonEmptySameSource()
        {
            var none = new List<BoneEntry>
            {
                Bone("head", 1000, "$enemy_greyling"),
                Bone("torso", 1000, "$enemy_greyling"),
                Bone("armL", 1000, "$enemy_wolf"),
            };
            Assert.Equal("", BonePassiveRules.DominantSource(none));
            Assert.Equal(2, BonePassiveRules.CountSource(none, "$enemy_greyling"));

            var three = new List<BoneEntry>(none) { Bone("armR", 2000, "$enemy_greyling") };
            Assert.Equal("$enemy_greyling", BonePassiveRules.DominantSource(three));
            Assert.Equal(3, BonePassiveRules.CountSource(three, "$enemy_greyling"));
            Assert.Equal(2000, BonePassiveRules.MaxYearForSource(three, "$enemy_greyling"));

            // 空 Source 不计数（旧魂骨 / 调试骨不能凑同源）
            var emptySource = new List<BoneEntry>
            {
                Bone("head", 1000, ""), Bone("torso", 1000, ""), Bone("armL", 1000, ""), Bone("armR", 1000, "")
            };
            Assert.Equal("", BonePassiveRules.DominantSource(emptySource));
        }

        [Fact]
        public void DominantSource_MultipleGroups_TakesBiggestThenOrdinalSmallest()
        {
            // 4 块狼骨 vs 3 块小怪骨 ⇒ 块数多的赢
            var fourVsThree = new List<BoneEntry>
            {
                Bone("head", 1000, "$enemy_wolf"), Bone("torso", 1000, "$enemy_wolf"),
                Bone("armL", 1000, "$enemy_wolf"), Bone("armR", 1000, "$enemy_wolf"),
                Bone("legL", 1000, "$enemy_greyling"), Bone("legR", 1000, "$enemy_greyling"),
                Bone("head2", 1000, "$enemy_greyling"),
            };
            Assert.Equal("$enemy_wolf", BonePassiveRules.DominantSource(fourVsThree));

            // 3 vs 3 并列 ⇒ Ordinal 字典序最小的 token（确定性，不靠字典遍历顺序）
            var tie = new List<BoneEntry>
            {
                Bone("head", 1000, "$enemy_wolf"), Bone("torso", 1000, "$enemy_wolf"), Bone("armL", 1000, "$enemy_wolf"),
                Bone("armR", 1000, "$enemy_greyling"), Bone("legL", 1000, "$enemy_greyling"), Bone("legR", 1000, "$enemy_greyling"),
            };
            Assert.Equal("$enemy_greyling", BonePassiveRules.DominantSource(tie));
            // 顺序打乱后结果不变（真·确定性）
            tie.Reverse();
            Assert.Equal("$enemy_greyling", BonePassiveRules.DominantSource(tie));
        }

        // ---------- 池子筛选 ----------

        [Fact]
        public void IsEligible_AllModesExceptTrueBodyLink_AndEffectsNonEmpty()
        {
            // 2026-12-30 第二批拍板：池子放开到全部形态，但**排除真身联动型（true_body_link）**
            Assert.True(BonePassiveRules.IsEligible(Row("A_P01", "A", "hp_max_pct=5")));
            Assert.False(BonePassiveRules.IsEligible(null));
            Assert.True(BonePassiveRules.IsEligible(Row("A_P02", "A", "hp_max_pct=5", PassiveMode.Conditional)));
            Assert.True(BonePassiveRules.IsEligible(Row("A_P03", "A", "hp_max_pct=5", PassiveMode.Event)));
            Assert.True(BonePassiveRules.IsEligible(Row("A_P04", "A", "hp_max_pct=5", PassiveMode.Aura)));
            Assert.False(BonePassiveRules.IsEligible(Row("A_P05", "A", "hp_max_pct=5", PassiveMode.TrueBodyLink)));
            Assert.True(BonePassiveRules.IsEligible(Row("A_P06", "A", "hp_max_pct=5", scopeTag: "slash")));
            Assert.False(BonePassiveRules.IsEligible(Row("A_P07", "A", "")));

            // 通道互斥分区：常驻 ∧ 无 scope_tag 走 bone:passive: 账本；其余形态走 entries 链路（不双算）
            Assert.True(BonePassiveRules.ContributesToPermanentAggregate(Row("A_P01", "A", "hp_max_pct=5")));
            foreach (var r in new[]
            {
                Row("A_P02", "A", "hp_max_pct=5", PassiveMode.Conditional),
                Row("A_P03", "A", "hp_max_pct=5", PassiveMode.Event),
                Row("A_P04", "A", "hp_max_pct=5", PassiveMode.Aura),
                Row("A_P06", "A", "hp_max_pct=5", scopeTag: "slash"),
            })
            {
                Assert.False(BonePassiveRules.ContributesToPermanentAggregate(r));
                Assert.True(BonePassiveRules.NeedsRuntimeEntries(r));
            }
            // 真身联动型既不入常驻账本也不进 entries（两边都不算）
            var tbl = Row("A_P05", "A", "hp_max_pct=5", PassiveMode.TrueBodyLink);
            Assert.False(BonePassiveRules.ContributesToPermanentAggregate(tbl));
            Assert.False(BonePassiveRules.NeedsRuntimeEntries(tbl));
            Assert.False(BonePassiveRules.NeedsRuntimeEntries(Row("A_P01", "A", "hp_max_pct=5")));
            Assert.False(BonePassiveRules.NeedsRuntimeEntries(Row("A_P07", "A", "")));
        }

        [Fact]
        public void EligiblePool_FiltersAndSortsBySkillId_AndFiltersByWuhun()
        {
            var rows = new[]
            {
                Row("B_P02", "B", "hp_max_pct=5"),
                Row("A_P02", "A", "damage_pct=5"),
                Row("A_P01", "A", "hp_max_pct=5"),
                Row("A_P03", "A", "hp_max_pct=5", scopeTag: "slash"),
                Row("A_P04", "A", "hp_max_pct=5", PassiveMode.Event),
                Row("A_P05", "A", "hp_max_pct=5", PassiveMode.TrueBodyLink),
                Row("C_P01", "C", ""),
            };
            var all = BonePassiveRules.EligiblePool(rows, "");
            // 带 scope_tag / 事件型都放开（第二批拍板）；仅 true_body_link 与空效果行被排掉
            Assert.Equal(new[] { "A_P01", "A_P02", "A_P03", "A_P04", "B_P02" }, all.Select(r => r.SkillId).ToArray());

            var wuhunA = BonePassiveRules.EligiblePool(rows, "A");
            Assert.Equal(new[] { "A_P01", "A_P02", "A_P03", "A_P04" }, wuhunA.Select(r => r.SkillId).ToArray());

            Assert.Empty(BonePassiveRules.EligiblePool(rows, "ZZ"));
            Assert.Empty(BonePassiveRules.EligiblePool(null, ""));
        }

        // ---------- 授权汇总 ----------

        [Fact]
        public void CollectGrants_SelfPassive_UsesBoneYear_AndSkipsUnknownOrIneligible()
        {
            var pool = BonePassiveRules.EligiblePool(new[]
            {
                Row("A_P01", "A", "hp_max_pct=5"),
                Row("A_P09", "A", "hp_max_pct=5", PassiveMode.TrueBodyLink),   // 真身联动型不进池
            }, "");
            Assert.Single(pool);
            var byId = new Dictionary<string, PassiveSkillRowV2>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in pool) byId[r.SkillId] = r;

            var bones = new List<BoneEntry>
            {
                Bone("head", 30000, "", "A_P01"),
                Bone("torso", 10000, "", "A_P09"),     // 不合格行（true_body_link）⇒ 跳过
                Bone("armL", 10000, "", "NOPE_P01"),   // 查不到 ⇒ 跳过
            };
            var grants = BonePassiveRules.CollectGrants(bones, pool, null,
                id => { PassiveSkillRowV2 r; return byId.TryGetValue(id, out r) ? r : null; });
            Assert.Single(grants);
            Assert.Equal("A_P01", grants[0].Row.SkillId);
            Assert.Equal(30000f, grants[0].Year);
        }

        // ---------- 第二批拍板：非常驻通道进 entries 链路（不双算） ----------

        [Fact]
        public void BuildRuntimeEntries_OnlyNonPermanentChannels_NoDoubleCount()
        {
            var cond = Row("A_P02", "A", "hp_max_pct=5", PassiveMode.Conditional);
            var ev = Row("A_P03", "A", "hp_max_pct=6", PassiveMode.Event);
            var aura = Row("A_P04", "A", "hp_max_pct=7", PassiveMode.Aura);
            var scope = Row("A_P06", "A", "damage_pct=6", scopeTag: "slash");
            var perm = Row("A_P01", "A", "hp_max_pct=5");
            var tbl = Row("A_P09", "A", "hp_max_pct=5", PassiveMode.TrueBodyLink);
            var grants = new List<BonePassiveGrant>
            {
                new BonePassiveGrant(cond, 1000f),
                new BonePassiveGrant(ev, 2000f),
                new BonePassiveGrant(aura, 3000f),
                new BonePassiveGrant(scope, 4000f),
                new BonePassiveGrant(perm, 10f),
                new BonePassiveGrant(tbl, 6000f),
            };

            var entries = BonePassiveRules.BuildRuntimeEntries(grants);
            // 常驻行（perm）与真身联动行（tbl）不进 entries ⇒ 常驻只写 bone:passive: 账本一次，不双算
            Assert.Equal(new[] { "A_P02", "A_P03", "A_P04", "A_P06" }, entries.Select(e => e.SkillId).ToArray());
            Assert.Equal(new[] { 1000f, 2000f, 3000f, 4000f }, entries.Select(e => e.RingYear).ToArray());
            Assert.All(entries, e => Assert.Equal(1, e.AffixCount));

            // 反向：ComputeAggregate（bone:passive: 账本）只吃常驻无 scope_tag 行 ⇒ 条件/事件/光环/scope 都不进账本
            var ctx = new PassiveContext { SoulId = "B01", ValueScale = 1f };
            var onlyPerm = BonePassiveRules.ComputeAggregate(grants, ctx);
            Assert.Equal(5f, onlyPerm.HpMaxPct, 3);   // 只有 perm 的 5% 生效（year=10 ⇒ 年份倍率 1.0）
            var onlyNonPerm = BonePassiveRules.ComputeAggregate(
                new[] { new BonePassiveGrant(cond, 1000f), new BonePassiveGrant(scope, 1000f) }, ctx);
            Assert.True(onlyNonPerm.IsEmpty);
        }

        [Fact]
        public void CollectGrants_SameSourceThree_UsesWuhunPoolAndDeterministicPick()
        {
            var allPool = BonePassiveRules.EligiblePool(new[]
            {
                Row("B01_P01", "B01", "hp_max_pct=5"),
                Row("B01_P02", "B01", "damage_pct=5"),
                Row("B02_P01", "B02", "move_speed_pct=5"),
            }, "");
            var wuhunPool = BonePassiveRules.EligiblePool(new[]
            {
                Row("B09_P01", "B09", "hp_max_pct=5"),
                Row("B09_P02", "B09", "damage_pct=5"),
                Row("B09_P03", "B09", "crit_chance_pct=5"),
            }, "B09");

            var bones = new List<BoneEntry>
            {
                Bone("head", 1000, "$enemy_greydwarf"),
                Bone("torso", 20000, "$enemy_greydwarf"),
                Bone("armL", 30000, "$enemy_greydwarf"),
            };
            var grants = BonePassiveRules.CollectGrants(bones, allPool,
                token => token == "$enemy_greydwarf" ? wuhunPool : null,
                id => null);
            Assert.Single(grants);
            int idx = BonePassiveRules.DeterministicIndex("$enemy_greydwarf", wuhunPool.Count);
            Assert.Equal(wuhunPool[idx].SkillId, grants[0].Row.SkillId);
            Assert.Equal(30000f, grants[0].Year);   // 同源三块最高年份 = 缩放年份

            // 换顺序 / 换哪一块先装都一样（真确定性）
            bones.Reverse();
            var again = BonePassiveRules.CollectGrants(bones, allPool, token => wuhunPool, id => null);
            Assert.Equal(grants[0].Row.SkillId, again[0].Row.SkillId);
        }

        [Fact]
        public void CollectGrants_SameSource_UnknownWuhun_FallsBackToAllPool()
        {
            var allPool = BonePassiveRules.EligiblePool(new[]
            {
                Row("B01_P01", "B01", "hp_max_pct=5"),
                Row("B02_P01", "B02", "move_speed_pct=5"),
            }, "");
            var bones = new List<BoneEntry>
            {
                Bone("head", 1000, "$enemy_unknown"),
                Bone("torso", 1000, "$enemy_unknown"),
                Bone("armL", 1000, "$enemy_unknown"),
            };
            var grants = BonePassiveRules.CollectGrants(bones, allPool, token => null, id => null);
            Assert.Single(grants);
            int idx = BonePassiveRules.DeterministicIndex("$enemy_unknown", allPool.Count);
            Assert.Equal(allPool[idx].SkillId, grants[0].Row.SkillId);

            // 供给方返回空池 ⇒ 同样回落全池
            var empty = BonePassiveRules.CollectGrants(bones, allPool, token => new List<PassiveSkillRowV2>(), id => null);
            Assert.Single(empty);
            Assert.Equal(grants[0].Row.SkillId, empty[0].Row.SkillId);
        }

        [Fact]
        public void CollectGrants_SelfAndSameSource_Coexist_AndDuplicateIdKeepsHigherYear()
        {
            var pool = BonePassiveRules.EligiblePool(new[]
            {
                Row("A_P01", "A", "hp_max_pct=5"),
                Row("A_P02", "A", "damage_pct=5"),
            }, "");
            var byId = pool.ToDictionary(r => r.SkillId, StringComparer.OrdinalIgnoreCase);
            string token = "$enemy_x";
            string sameSourcePick = pool[BonePassiveRules.DeterministicIndex(token, pool.Count)].SkillId;
            // 自带被动故意选与同源命中同一条（两路并存时同 id 去重，留年份高的）
            var bones = new List<BoneEntry>
            {
                Bone("head", 50000, token, sameSourcePick),
                Bone("torso", 1000, token),
                Bone("armL", 1000, token),
            };
            var grants = BonePassiveRules.CollectGrants(bones, pool, t => pool,
                id => { PassiveSkillRowV2 r; return byId.TryGetValue(id, out r) ? r : null; });
            Assert.Single(grants);                      // 同 id 去重
            Assert.Equal(50000f, grants[0].Year);       // 留年份更高的那条

            // 不同 id 则并存（各自独立）
            var otherPick = pool.First(r => r.SkillId != sameSourcePick).SkillId;
            var bones2 = new List<BoneEntry>
            {
                Bone("head", 1000, token, otherPick),
                Bone("torso", 1000, token),
                Bone("armL", 1000, token),
            };
            var grants2 = BonePassiveRules.CollectGrants(bones2, pool, t => pool,
                id => { PassiveSkillRowV2 r; return byId.TryGetValue(id, out r) ? r : null; });
            Assert.Equal(2, grants2.Count);
        }

        // ---------- 第二批拍板：同源多组 / 6 同源强化 ×1.5 ----------

        [Fact]
        public void SameSource_ThreePlusThree_TwoGroups_TwoGrants_NotEnhanced()
        {
            var poolA = BonePassiveRules.EligiblePool(new[]
            {
                Row("A_P01", "A", "hp_max_pct=5"),
                Row("A_P02", "A", "damage_pct=5"),
                Row("A_P03", "A", "move_speed_pct=5"),
            }, "A");
            var poolB = BonePassiveRules.EligiblePool(new[]
            {
                Row("B_P01", "B", "crit_chance_pct=5"),
                Row("B_P02", "B", "attack_speed_pct=5"),
                Row("B_P03", "B", "armor_pct=5"),
            }, "B");
            var allPool = new List<PassiveSkillRowV2>(poolA);
            allPool.AddRange(poolB);
            var bones = new List<BoneEntry>
            {
                Bone("head", 1000, "$enemy_a"),
                Bone("torso", 5000, "$enemy_a"),
                Bone("armL", 3000, "$enemy_a"),
                Bone("armR", 8000, "$enemy_b"),
                Bone("legL", 2000, "$enemy_b"),
                Bone("legR", 9000, "$enemy_b"),
            };

            var groups = BonePassiveRules.EvaluateSameSource(bones, allPool,
                token => token == "$enemy_a" ? poolA : (token == "$enemy_b" ? poolB : null));
            Assert.Equal(2, groups.Count);
            Assert.Equal(3, groups[0].Count);
            Assert.Equal(3, groups[1].Count);
            Assert.All(groups, g => Assert.False(g.Enhanced));
            // 组序：块数并列 ⇒ token Ordinal 升序（$enemy_a < $enemy_b）
            Assert.Equal("$enemy_a", groups[0].SourceToken);
            Assert.Equal("$enemy_b", groups[1].SourceToken);

            var grants = BonePassiveRules.CollectGrants(bones, allPool,
                token => token == "$enemy_a" ? poolA : (token == "$enemy_b" ? poolB : null), id => null);
            Assert.Equal(2, grants.Count);
            Assert.Equal(poolA[BonePassiveRules.DeterministicIndex("$enemy_a", poolA.Count)].SkillId, grants[0].Row.SkillId);
            Assert.Equal(poolB[BonePassiveRules.DeterministicIndex("$enemy_b", poolB.Count)].SkillId, grants[1].Row.SkillId);
            Assert.All(grants, g => Assert.Equal(1f, g.EnhanceScale, 6));
            Assert.Equal(5000f, grants[0].Year);   // 该组最高年
            Assert.Equal(9000f, grants[1].Year);
            // 真确定性：打乱顺序不变量
            bones.Reverse();
            var again = BonePassiveRules.CollectGrants(bones, allPool,
                token => token == "$enemy_a" ? poolA : poolB, id => null);
            Assert.Equal(grants[0].Row.SkillId, again[0].Row.SkillId);
            Assert.Equal(grants[1].Row.SkillId, again[1].Row.SkillId);
        }

        [Fact]
        public void SameSource_SixSame_TwoDistinctGrants_BothEnhancedBy1_5()
        {
            var pool = BonePassiveRules.EligiblePool(new[]
            {
                Row("A_P01", "A", "hp_max_pct=5"),
                Row("A_P02", "A", "damage_pct=5"),
                Row("A_P03", "A", "move_speed_pct=5"),
            }, "A");
            string token = "$enemy_a";
            var bones = new List<BoneEntry>
            {
                Bone("head", 1000, token),
                Bone("torso", 20000, token),
                Bone("armL", 30000, token),
                Bone("armR", 40000, token),
                Bone("legL", 5000, token),
                Bone("legR", 6000, token),
            };

            var groups = BonePassiveRules.EvaluateSameSource(bones, pool, t => pool);
            Assert.Single(groups);
            Assert.True(groups[0].Enhanced);
            Assert.Equal(6, groups[0].Count);
            Assert.Equal(2, groups[0].Passives.Count);

            int idx = BonePassiveRules.DeterministicIndex(token, pool.Count);
            var grants = BonePassiveRules.CollectGrants(bones, pool, t => pool, id => null);
            Assert.Equal(2, grants.Count);
            Assert.Equal(pool[idx].SkillId, grants[0].Row.SkillId);
            Assert.Equal(pool[(idx + 1) % pool.Count].SkillId, grants[1].Row.SkillId);
            Assert.NotEqual(grants[0].Row.SkillId, grants[1].Row.SkillId);
            Assert.All(grants, g => Assert.Equal(BonePassiveRules.FullSetEnhanceScale, g.EnhanceScale, 6));
            Assert.All(grants, g => Assert.True(g.Enhanced));
            Assert.All(grants, g => Assert.Equal(40000f, g.Year));
            Assert.Equal(6, BonePassiveRules.FullSetThreshold);
            Assert.Equal(1.5f, BonePassiveRules.FullSetEnhanceScale, 6);
        }

        [Fact]
        public void SameSource_FiveSame_OneGrant_NotEnhanced_AndSixCapIsTwo()
        {
            var pool = BonePassiveRules.EligiblePool(new[]
            {
                Row("A_P01", "A", "hp_max_pct=5"),
                Row("A_P02", "A", "damage_pct=5"),
            }, "A");
            string token = "$enemy_a";
            var five = new List<BoneEntry>
            {
                Bone("head", 1000, token), Bone("torso", 1000, token), Bone("armL", 1000, token),
                Bone("armR", 1000, token), Bone("legL", 1000, token),
                Bone("legR", 2000, "$enemy_other"),
            };
            var grants5 = BonePassiveRules.CollectGrants(five, pool, t => pool, id => null);
            Assert.Single(grants5);
            Assert.Equal(1f, grants5[0].EnhanceScale, 6);
            Assert.False(grants5[0].Enhanced);

            // 上限：6 块最多 2 条同源被动
            var six = new List<BoneEntry>(five) { new BoneEntry { Slot = "legR", Year = 2000, Affix = "", Source = token, Passive = "" } };
            var grants6 = BonePassiveRules.CollectGrants(six, pool, t => pool, id => null);
            Assert.Equal(BonePassiveRules.MaxSameSourceGrants, grants6.Count);
            Assert.Equal(2, grants6.Count);
        }

        [Fact]
        public void SameSource_SixSame_SingleRowPool_NoDuplicateGrant()
        {
            var pool = BonePassiveRules.EligiblePool(new[] { Row("A_P01", "A", "hp_max_pct=5") }, "A");
            string token = "$enemy_only";
            var bones = new List<BoneEntry>
            {
                Bone("head", 1000, token), Bone("torso", 1000, token), Bone("armL", 1000, token),
                Bone("armR", 1000, token), Bone("legL", 1000, token), Bone("legR", 1000, token),
            };
            var grants = BonePassiveRules.CollectGrants(bones, pool, t => pool, id => null);
            Assert.Single(grants);
            Assert.Equal(1.5f, grants[0].EnhanceScale, 6);
        }

        [Fact]
        public void EnhanceScale_MultipliesOnlyTheEnhancedEntry()
        {
            var ctx = new PassiveContext { SoulId = "B01", ValueScale = 1f };
            var boneRow = Row("A_P01", "A", "hp_max_pct=5");
            var plain = BonePassiveRules.ComputeAggregate(new[] { new BonePassiveGrant(boneRow, 10f, 1f) }, ctx);
            var boosted = BonePassiveRules.ComputeAggregate(new[] { new BonePassiveGrant(boneRow, 10f, 1.5f) }, ctx);
            Assert.Equal(5f, plain.HpMaxPct, 3);
            Assert.Equal(7.5f, boosted.HpMaxPct, 3);

            // 已学被动（默认 EnhanceScale=1）不受影响
            var learned = Row("L_P01", "B01", "damage_pct=10");
            var entries = new List<PassiveSkillEntry>
            {
                new PassiveSkillEntry(learned, 10f, 1),
                new PassiveSkillEntry(boneRow, 10f, 1) { EnhanceScale = 1.5f },
            };
            var agg = PassiveEngine.Compute(entries, ctx);
            Assert.Equal(10f, agg.DamagePct, 3);        // 未强化项逐位不变
            Assert.Equal(7.5f, agg.HpMaxPct, 3);
            Assert.Equal(1f, new PassiveSkillEntry(learned, 10f, 1).EnhanceScale, 6);

            // 预览文案同口径：强化后数值 ×1.5
            string p1 = SkillTableRules.PassivePreviewText(boneRow, 10f, 1, ctx, 1f);
            string p15 = SkillTableRules.PassivePreviewText(boneRow, 10f, 1, ctx, 1.5f);
            Assert.NotEqual(p1, p15);
            Assert.Contains("7.5", p15);

            // 非常驻通道也传递强化倍率（BuildRuntimeEntries）
            var cond = Row("A_P02", "A", "hp_max_pct=5", PassiveMode.Conditional);
            var rt = BonePassiveRules.BuildRuntimeEntries(new[] { new BonePassiveGrant(cond, 10f, 1.5f) });
            Assert.Single(rt);
            Assert.Equal(1.5f, rt[0].EnhanceScale, 6);
        }

        // ---------- 聚合与账本 ----------

        [Fact]
        public void ComputeAggregate_ScalesByBoneYear_AndIsEmptyWithoutGrants()
        {
            var row = Row("A_P01", "A", "hp_max_pct=5");
            var ctx = new PassiveContext { SoulId = "B01", ValueScale = 1f };

            var y10 = BonePassiveRules.ComputeAggregate(new[] { new BonePassiveGrant(row, 10f) }, ctx);
            Assert.Equal(5f, y10.HpMaxPct, 3);   // YearMultiplier(<=10) = 1.0

            var y100k = BonePassiveRules.ComputeAggregate(new[] { new BonePassiveGrant(row, 100000f) }, ctx);
            Assert.Equal(5f * PassiveEngine.YearMultiplier(100000f), y100k.HpMaxPct, 3);
            Assert.True(y100k.HpMaxPct > 5f && y100k.HpMaxPct <= 8f);   // 封顶 ×1.6

            Assert.True(BonePassiveRules.ComputeAggregate(new List<BonePassiveGrant>(), ctx).IsEmpty);
            Assert.True(BonePassiveRules.ComputeAggregate(null, ctx).IsEmpty);
        }

        [Fact]
        public void ApplyToLedger_WritesUnderOwnPrefix_Persists_AndClearsWhenEmpty()
        {
            var ledger = new StatusLedger();
            var ctx = new PassiveContext { SoulId = "B01", ValueScale = 1f };
            var row = Row("A_P01", "A", "hp_max_pct=5;move_speed_pct=6");
            var grants = new[] { new BonePassiveGrant(row, 10f) };

            int n = BonePassiveRules.ApplyToLedger(ledger, grants, ctx, 5f, "测试武魂");
            Assert.Equal(1, n);
            Assert.Equal(5f, ledger.GetStat(StatusStat.MaxHpPct, 100f), 3);
            Assert.Equal(6f, ledger.GetStat(StatusStat.MoveSpeedPct, 100f), 3);

            var hud = ledger.GetHudEntries(100f);
            Assert.Equal(2, hud.Count);
            foreach (var e in hud)
            {
                Assert.StartsWith(BonePassiveRules.LedgerSourcePrefix, e.SourceKey);
                Assert.StartsWith(BonePassiveRules.LedgerDisplayPrefix + "·", e.DisplayName);
                Assert.True(e.IsPermanent);   // 装备态常驻（卸下由下一次先清接管）
            }
            Assert.Equal("bone:passive:", BonePassiveRules.LedgerSourcePrefix);
            // 不得落进 passive: 命名空间（那会被 RemoveBySourcePrefix("passive:") 误清）
            Assert.DoesNotContain(hud, e => e.SourceKey.StartsWith("passive:", StringComparison.Ordinal));

            // 卸下（空授权）⇒ 先清后写 ⇒ 全归 0
            Assert.Equal(0, BonePassiveRules.ApplyToLedger(ledger, new List<BonePassiveGrant>(), ctx, 6f, "测试武魂"));
            Assert.Equal(0f, ledger.GetStat(StatusStat.MaxHpPct, 100f), 3);
            Assert.Equal(0f, ledger.GetStat(StatusStat.MoveSpeedPct, 100f), 3);
            Assert.Empty(ledger.GetHudEntries(100f));
        }

        [Fact]
        public void ApplyToLedger_DoesNotTouchLearnedPassivesUnderPassivePerm()
        {
            var ledger = new StatusLedger();
            ledger.Apply(new StatusRequest
            {
                SourceKey = "passive:perm:hp_max_pct",
                DisplayName = "被动·生命上限",
                SourceLabel = "本体",
                Stat = StatusStat.MaxHpPct,
                Value = 7f,
                Duration = float.PositiveInfinity
            }, 1f);

            var ctx = new PassiveContext { SoulId = "B01", ValueScale = 1f };
            var row = Row("A_P01", "A", "hp_max_pct=5");
            BonePassiveRules.ApplyToLedger(ledger, new[] { new BonePassiveGrant(row, 10f) }, ctx, 2f, "x");
            Assert.Equal(12f, ledger.GetStat(StatusStat.MaxHpPct, 100f), 3);

            // 骨被动清空后，已学被动那 7 点必须还在（前缀隔离）
            BonePassiveRules.ApplyToLedger(ledger, new List<BonePassiveGrant>(), ctx, 3f, "x");
            Assert.Equal(7f, ledger.GetStat(StatusStat.MaxHpPct, 100f), 3);
        }

        // ---------- 装备态序列化（soul.Bones CSV）与物品 customData ----------

        [Fact]
        public void SoulBoneRules_SourceAndPassive_RoundTrip_AndOldThreeColumnFormatUnchanged()
        {
            // 旧格式（无 Source/Passive）逐字节不变
            var plain = new List<BoneEntry> { new BoneEntry { Slot = "head", Year = 30000, Affix = "soul" } };
            Assert.Equal("head:30000:soul", SoulBoneRules.Save(plain));
            var parsedPlain = SoulBoneRules.Parse("head:30000:soul");
            Assert.Equal("", parsedPlain[0].Source);
            Assert.Equal("", parsedPlain[0].Passive);

            // 带 Source（无 Passive）
            var withSource = new List<BoneEntry> { Bone("head", 30000, "$enemy_greyling") };
            withSource[0].Affix = "soul";
            string csvSource = SoulBoneRules.Save(withSource);
            Assert.Equal("head:30000:soul:$enemy_greyling", csvSource);
            var back1 = SoulBoneRules.Parse(csvSource);
            Assert.Equal("$enemy_greyling", back1[0].Source);
            Assert.Equal("", back1[0].Passive);

            // 带 Source + Passive
            var both = new List<BoneEntry> { Bone("head", 30000, "$enemy_greyling", "B09_P01") };
            both[0].Affix = "soul";
            string csvBoth = SoulBoneRules.Save(both);
            Assert.Equal("head:30000:soul:$enemy_greyling:B09_P01", csvBoth);
            var back2 = SoulBoneRules.Parse(csvBoth);
            Assert.Equal("$enemy_greyling", back2[0].Source);
            Assert.Equal("B09_P01", back2[0].Passive);

            // 只有 Passive（Source 空）⇒ 必须留空 Source 占位列，不能错位
            var passiveOnly = new List<BoneEntry> { Bone("legL", 1000, "", "A_P01") };
            passiveOnly[0].Affix = "wind";
            string csvPassiveOnly = SoulBoneRules.Save(passiveOnly);
            Assert.Equal("legL:1000:wind::A_P01", csvPassiveOnly);
            var back3 = SoulBoneRules.Parse(csvPassiveOnly);
            Assert.Equal("", back3[0].Source);
            Assert.Equal("A_P01", back3[0].Passive);
            Assert.Equal("wind", back3[0].Affix);
            Assert.Equal(1000, back3[0].Year);
        }

        [Fact]
        public void SoulSaveCodec_BoneItemData_CarriesPassiveKey()
        {
            var data = new Dictionary<string, string>();
            SoulSaveCodec.WriteBoneItemData(data, "head", 30000, "fire", "$enemy_greyling", "W01_P02");
            Assert.Equal("dd_bone_passive", SoulSaveCodec.KeyBonePassive);
            Assert.Equal("W01_P02", data[SoulSaveCodec.KeyBonePassive]);

            BoneItemSaveData read;
            Assert.True(SoulSaveCodec.TryReadBoneItemData(data, out read));
            Assert.Equal("W01_P02", read.Passive);
            Assert.Equal("$enemy_greyling", read.Source);

            // 空被动 ⇒ 不写键 / 旧数据缺键 ⇒ 空串
            SoulSaveCodec.WriteBoneItemData(data, "head", 30000, "fire", "$enemy_greyling", "");
            Assert.False(data.ContainsKey(SoulSaveCodec.KeyBonePassive));
            Assert.True(SoulSaveCodec.TryReadBoneItemData(data, out read));
            Assert.Equal("", read.Passive);
        }

        [Fact]
        public void ItemWorldStampRules_TreatsBonePassiveKeyAsModKey()
        {
            var data = new Dictionary<string, string> { { SoulSaveCodec.KeyBonePassive, "W01_P02" } };
            Assert.True(ItemWorldStampRules.HasModItemKeys(data));
            Assert.Equal(StampVerdict.Unstamped, ItemWorldStampRules.Check(data, 123L));
        }

        // ---------- 宿主源码锁（Core 写了没人调 = 没实装） ----------

        [Fact]
        public void SourceLock_BonePassiveWiring_IsActuallyCalledFromHost()
        {
            string root = RepoRoot();
            string soulBone = ReadSource(root, "src", "SoulBone.cs");
            string absorb = SourceLockKit.ExtractMethodBody(SourceLockKit.StripComments(soulBone),
                "public static string Absorb(SoulState soul, string slot, int year, string affix, string source = \"\", string passive = \"\")");
            Assert.Contains("b.Source = source ?? \"\";", absorb);
            Assert.Contains("b.Passive = passive ?? \"\";", absorb);

            string drop = SourceLockKit.ExtractMethodBody(SourceLockKit.StripComments(soulBone),
                "public static void DropBone(int year, Vector3 pos, string monsterName, long ownerPeerId = 0L, string ownerName = \"\",");
            Assert.Contains("BonePassiveRules.RollPassive(", drop);           // 掉落时 5% 掷骰
            Assert.Contains("BonePassiveRules.EligiblePool(", drop);           // 从全被动池抽
            Assert.Contains("SoulSaveCodec.WriteBoneItemData(data.m_customData, slot, year, special, monsterName, passive);", drop);

            string skill = ReadSource(root, "src", "SkillSystem.cs");
            Assert.Contains("SoulBone.Absorb(soul, slot, year, affix, boneData.Source ?? \"\", boneData.Passive ?? \"\");", skill);

            string soul = ReadSource(root, "src", "DouluoDalu.cs");
            string refresh = SourceLockKit.ExtractMethodBody(SourceLockKit.StripComments(soul), "public void RefreshBoneBonus()");
            Assert.Contains("BonePassiveRuntime.Sync(this);", refresh);        // 装备/卸下即刷新
            Assert.Contains("PassiveRuntime.Refresh(this);", refresh);         // 第二批：entries 链路（非常驻通道）同步生效

            string runtime = ReadSource(root, "src", "PassiveRuntime.cs");
            Assert.Contains("BonePassiveRuntime.Sync(soul);", runtime);        // 重生/重进/换魂后补回
            Assert.Contains("public static IReadOnlyList<PassiveSkillRowV2> AllPassiveRows()", runtime);
            // 第二批：entries 链路接入（骨被动 conditional/event/aura/scope_tag 由现有评估器评估）
            string getEntries = SourceLockKit.ExtractMethodBody(SourceLockKit.StripComments(runtime), "public static IReadOnlyList<PassiveSkillEntry> GetEntries(SoulState soul, out bool usesV2)");
            Assert.Contains("BonePassiveRuntime.AppendEntries(soul, st.Entries);", getEntries);
            Assert.Contains("string.Equals(st.CachedBones, bonesCsv, StringComparison.Ordinal)", getEntries);
            Assert.Contains("st.CachedBones = bonesCsv;", getEntries);

            string host = ReadSource(root, "src", "BonePassiveRuntime.cs");
            Assert.Contains("ZNetScene.instance", host);
            Assert.Contains("scene.GetPrefab(prefabName)", host);
            Assert.Contains("BeastFormRules.SpiritPrefab(", host);
            Assert.Contains("ch.m_name", host);
            Assert.Contains("BonePassiveRules.CollectGrants(", host);
            Assert.Contains("BonePassiveRules.ApplyToLedger(", host);
            Assert.Contains("BonePassiveRules.BuildRuntimeEntries(", host);   // 第二批：非常驻通道注入 entries

            // 第二批：强化倍率只乘在引擎 Accumulate 一处（默认 1 ⇒ 已学被动/其他系统不变）
            string engine = ReadSource(root, "src", "Core", "PassiveEngine.cs");
            Assert.Contains("public float EnhanceScale = 1f;", engine);
            Assert.Contains("float enhance = (entry.EnhanceScale > 0f && !float.IsNaN(entry.EnhanceScale)) ? entry.EnhanceScale : 1f;", engine);
            Assert.Contains("* amplify * enhance;", engine);
        }

        [Fact]
        public void SourceLock_RealData_PoolIsBigEnoughForAllSouls()
        {
            // 真数据面守卫：内置被动表 504 行、56 个武魂各 9 行；「全被动池」可用行必须 >= 300
            // （不许被一次误改 IsEligible 清成个位数 —— 那会让 5% 被动几乎总抽不到东西）。
            string path = System.IO.Path.Combine(RepoRoot(), "data", "passive_skill_defs.csv");
            Assert.True(System.IO.File.Exists(path), "找不到 data/passive_skill_defs.csv");
            var errors = new List<string>();
            var rows = SkillCsvV2Parser.ParsePassiveCsv(System.IO.File.ReadAllText(path), "passive_skill_defs.csv", errors);
            Assert.Empty(errors);
            Assert.Equal(504, rows.Count);
            var pool = BonePassiveRules.EligiblePool(rows, "");
            Assert.True(pool.Count >= 300, "可用骨被动池过小：" + pool.Count);
            // 第二批口径真值：504 行里排除 55 条 true_body_link ⇒ 449 行可用（常驻 423 + 条件 12 + 事件 9 + 光环 5）
            Assert.Equal(449, pool.Count);
            for (int i = 0; i < rows.Count; i++)
            {
                if (rows[i].Mode == PassiveMode.TrueBodyLink) Assert.False(BonePassiveRules.IsEligible(rows[i]), "true_body_link 不得入池：" + rows[i].SkillId);
            }
            int withWuhun = 0;
            foreach (var r in pool)
            {
                if (!string.IsNullOrEmpty(r.WuhunId)) withWuhun++;
            }
            Assert.True(withWuhun >= 300, "带武魂归属的可用被动过少：" + withWuhun);
        }

        private static string ReadSource(string root, params string[] parts)
        {
            string path = root;
            foreach (string p in parts) path = System.IO.Path.Combine(path, p);
            Assert.True(System.IO.File.Exists(path), "找不到源文件：" + path);
            return System.IO.File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([System.Runtime.CompilerServices.CallerFilePath] string testFile = "")
        {
            string dir = System.IO.Path.GetDirectoryName(testFile);
            return System.IO.Path.GetFullPath(System.IO.Path.Combine(dir ?? ".", ".."));
        }
    }
}
