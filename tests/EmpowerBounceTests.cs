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
    /// 弹射链机制片（empower.bounce_count / empower.bounce_radius）—— W07_A01a「弹射箭」把
    /// 「单目标追加伤害」占位换成真弹射。
    ///
    /// 覆盖五层（与 M4 <see cref="EmpowerHitRadiusTests"/> 同一套分层，便于两片对照阅读）：
    ///   ① Core 纯规则：`Resolve` 消毒/钳位（不置脏）、spec→state 开窗冻结、`IsBounceActive` 生效判据、
    ///      `SelectNearest` 最近 N 名真值表（排除原目标/去重/水平距离/脏距离/同距稳定/名数上限）；
    ///   ② 序列化：`bounce_count` / `bounce_radius` 读写双向 + 缺键 = 0（旧定义安全）+ 规范化输出幂等；
    ///   ③ lint：值域红复用既有 `range_violation`（不新增码）、跨形态与「半成品」黄复用 `param_not_consumed_by_shape`；
    ///   ④ 宿主源码锁：命中后二段结算的唯一消费点、ctx 装配单源、零次数重复扣、零新 RPC/ZDO；
    ///   ⑤ 数据锁：内置库 1010 条里**只有** W07_A01a 弹射（4/8），且它的 attack_payload 一位未动。
    ///
    /// 口径提醒：**行为后果**（一箭串到 4 只怪全掉血、次数只扣 1、驯服不挨打）归端内回归单；
    /// 本文件证明「Core 纯规则真值 + 宿主接线形状 + 数据内容」，不假装端内已验。
    /// </summary>
    // 测试隔离（照 EmpowerHitRadiusTests 的既有裁决）：本组会直构/清空 `SkillEmpowerRuntime` 这个跨类共享静态账本，
    // 必须与同族串行，否则对面 Dispose 会把本类刚种的账本清掉（假红形态见 StaticRuntimeState 说明）。
    [Collection("StaticRuntimeState")]
    public sealed class EmpowerBounceTests : IDisposable
    {
        public void Dispose()
        {
            SkillEmpowerRuntime.ClearAll();
        }

        // ============================================================================================
        // 一、值域常量与消毒（Resolve）
        // ============================================================================================

        [Fact]
        public void Constants_AreTheSingleSource()
        {
            Assert.Equal(8, SkillBounceRules.BounceCountMax);
            Assert.Equal(20f, SkillBounceRules.BounceRadiusMax);
            Assert.Equal(0, SkillBounceRules.BounceCountUnset);
            Assert.Equal(0f, SkillBounceRules.BounceRadiusUnset);
        }

        [Fact]
        public void Resolve_MissingBounceKeys_IsZero_NotActive()
        {
            SkillEmpowerSpec spec = SkillEmpowerRules.Resolve(new SkillDefEmpowerV3
            {
                WindowType = SkillDefWindowType.Either,
                WindowTime = 10f
            });
            Assert.True(spec.Openable);
            Assert.Equal(0, spec.BounceCount);
            Assert.Equal(0f, spec.BounceRadius);
            Assert.False(SkillBounceRules.IsBounceActive(spec.BounceCount, spec.BounceRadius));
        }

        [Fact]
        public void Resolve_NullConfig_BounceIsZero()
        {
            SkillEmpowerSpec spec = SkillEmpowerRules.Resolve(null);
            Assert.False(spec.Enabled);
            Assert.Equal(0, spec.BounceCount);
            Assert.Equal(0f, spec.BounceRadius);
        }

        [Theory]
        [InlineData(1, 1f)]
        [InlineData(4, 8f)]
        [InlineData(8, 20f)]
        [InlineData(8, 0.5f)]
        public void Resolve_InRangeBounce_PassesThrough(int count, float radius)
        {
            SkillEmpowerSpec spec = SkillEmpowerRules.Resolve(new SkillDefEmpowerV3
            {
                BounceCount = count,
                BounceRadius = radius
            });
            Assert.Equal(count, spec.BounceCount);
            Assert.Equal(radius, spec.BounceRadius);
            Assert.False(spec.Dirty);
            Assert.True(SkillBounceRules.IsBounceActive(spec.BounceCount, spec.BounceRadius));
        }

        [Theory]
        [InlineData(-1)]
        [InlineData(int.MinValue)]
        public void Resolve_NegativeBounceCount_IsZero_NotDirty(int count)
        {
            SkillEmpowerSpec spec = SkillEmpowerRules.Resolve(new SkillDefEmpowerV3
            {
                WindowType = SkillDefWindowType.Count,
                WindowCount = 3,
                BounceCount = count,
                BounceRadius = 8f
            });
            Assert.Equal(0, spec.BounceCount);   // 消毒为「未声明」
            Assert.Equal(8f, spec.BounceRadius); // 半径一字未动
            Assert.False(spec.Dirty);            // 弹射不是窗口契约 ⇒ 不连坐拒绝武装
            Assert.True(spec.Openable);
            Assert.Equal(3, spec.WindowCount);
        }

        [Theory]
        [InlineData(9)]
        [InlineData(64)]
        [InlineData(int.MaxValue)]
        public void Resolve_OverMaxBounceCount_IsClamped_NotDirty(int count)
        {
            SkillEmpowerSpec spec = SkillEmpowerRules.Resolve(new SkillDefEmpowerV3 { BounceCount = count, BounceRadius = 8f });
            Assert.Equal(SkillBounceRules.BounceCountMax, spec.BounceCount);
            Assert.False(spec.Dirty);
            Assert.True(spec.Openable);
        }

        [Theory]
        [InlineData(float.NaN)]
        [InlineData(float.PositiveInfinity)]
        [InlineData(float.NegativeInfinity)]
        [InlineData(-0.001f)]
        [InlineData(-8f)]
        public void Resolve_NonFiniteOrNegativeBounceRadius_IsZero_NotDirty(float radius)
        {
            SkillEmpowerSpec spec = SkillEmpowerRules.Resolve(new SkillDefEmpowerV3
            {
                WindowType = SkillDefWindowType.Count,
                WindowCount = 4,
                BounceCount = 4,
                BounceRadius = radius
            });
            Assert.Equal(0f, spec.BounceRadius);
            Assert.Equal(4, spec.BounceCount);
            Assert.False(spec.Dirty);
            Assert.False(SkillBounceRules.IsBounceActive(spec.BounceCount, spec.BounceRadius));
        }

        [Theory]
        [InlineData(20.0001f)]
        [InlineData(64f)]
        [InlineData(1000f)]
        public void Resolve_OverMaxBounceRadius_IsClamped_NotDirty(float radius)
        {
            SkillEmpowerSpec spec = SkillEmpowerRules.Resolve(new SkillDefEmpowerV3 { BounceCount = 4, BounceRadius = radius });
            Assert.Equal(SkillBounceRules.BounceRadiusMax, spec.BounceRadius);
            Assert.False(spec.Dirty);
        }

        // ============================================================================================
        // 二、生效判据（IsBounceActive）：两个键都 > 0 才弹，半成品按不弹射（旧行为）
        // ============================================================================================

        [Theory]
        [InlineData(0, 0f, false)]       // 全缺省 = 旧行为
        [InlineData(0, 8f, false)]       // 只写范围 = 半成品
        [InlineData(4, 0f, false)]       // 只写名数 = 半成品（W07_A01a 若漏写半径就是这一格）
        [InlineData(-3, 8f, false)]
        [InlineData(4, -1f, false)]
        [InlineData(4, float.NaN, false)]
        [InlineData(4, float.PositiveInfinity, false)]
        [InlineData(1, 1f, true)]
        [InlineData(4, 8f, true)]
        [InlineData(8, 20f, true)]
        public void IsBounceActive_TruthTable(int count, float radius, bool expected)
        {
            Assert.Equal(expected, SkillBounceRules.IsBounceActive(count, radius));
        }

        // ============================================================================================
        // 三、开窗快照：spec → state 全链透传
        // ============================================================================================

        [Fact]
        public void None_HasZeroBounce_SoLegacyStatesNeverBounce()
        {
            Assert.Equal(0, SkillEmpowerState.None.BounceCount);
            Assert.Equal(0f, SkillEmpowerState.None.BounceRadius);
            Assert.False(SkillBounceRules.IsBounceActive(SkillEmpowerState.None.BounceCount, SkillEmpowerState.None.BounceRadius));
        }

        [Fact]
        public void OnTrigger_FreezesBounceFromSpec()
        {
            var cfg = new SkillDefEmpowerV3
            {
                WindowType = SkillDefWindowType.Count,
                WindowCount = 4,
                BounceCount = 4,
                BounceRadius = 8f
            };
            SkillEmpowerSpec spec = SkillEmpowerRules.Resolve(cfg);
            SkillEmpowerState state = SkillEmpowerRules.OnTrigger(
                SkillEmpowerState.None, false, spec, 1f, "W07_A01a", 1,
                new WeaponFilterSpec(SkillDefWeaponFilter.BowOnly, SkillWeaponHands.Any, 0), TestPlan());
            Assert.True(state.IsDefined);
            Assert.Equal(4, state.BounceCount);
            Assert.Equal(8f, state.BounceRadius);

            // 定义重载（改 2/3）后旧窗口不得跟着变：开窗快照冻结（与 AttackPayloadPlan / HitRadius 同一条纪律）
            SkillEmpowerSpec changed = SkillEmpowerRules.Resolve(new SkillDefEmpowerV3
            {
                WindowType = SkillDefWindowType.Count,
                WindowCount = 4,
                BounceCount = 2,
                BounceRadius = 3f
            });
            Assert.Equal(4, state.BounceCount);
            Assert.Equal(8f, state.BounceRadius);
            Assert.Equal(2, changed.BounceCount);
        }

        [Fact]
        public void Consume_KeepsBounceSnapshotAndDeductsOncePerHit()
        {
            SkillEmpowerState state = Arm(4, 8f, remaining: 3);
            SkillEmpowerState next;
            Assert.True(SkillEmpowerRules.Consume(state, 1f, out next));
            Assert.Equal(2, next.Remaining);
            Assert.Equal(4, next.BounceCount);   // 弹性字段不随扣次变化
            Assert.Equal(8f, next.BounceRadius);
        }

        // ============================================================================================
        // 四、SelectNearest 真值表（最近 N 名选敌的唯一实现）
        // ============================================================================================

        private sealed class Node
        {
            public readonly string Name;
            public Node(string name) { Name = name; }
            public override string ToString() { return Name; }
        }

        /// <summary>夹具：按 (名字, 水平距离) 成对造候选，距离表与候选同下标（与宿主填法一致）。</summary>
        private static List<Node> Nodes(List<float> distances, params object[] nameDistancePairs)
        {
            var list = new List<Node>(nameDistancePairs.Length / 2);
            for (int i = 0; i + 1 < nameDistancePairs.Length; i += 2)
            {
                list.Add(new Node((string)nameDistancePairs[i]));
                if (distances != null) distances.Add((float)nameDistancePairs[i + 1]);
            }
            return list;
        }

        [Fact]
        public void SelectNearest_ExcludesSettledPrimary()
        {
            var distances = new List<float>();
            List<Node> candidates = Nodes(distances, "原目标", 0.5f, "近", 2f, "远", 6f);
            var settled = new List<Node> { candidates[0] };
            var buffer = new List<Node>();

            int n = SkillBounceRules.SelectNearest(settled, candidates, distances, 4, 8f, buffer);

            Assert.Equal(2, n);
            Assert.DoesNotContain(candidates[0], buffer);   // 不吃原目标（哪怕它最近也不选）
            Assert.Same(candidates[1], buffer[0]);          // 最近者优先
            Assert.Same(candidates[2], buffer[1]);
        }

        [Fact]
        public void SelectNearest_ExcludesEveryAlreadySettledTarget_NotJustPrimary()
        {
            // 命中半径并集里已经吃过主载荷的目标也不能被弹一次（否则一箭两份伤害）。
            var distances = new List<float>();
            List<Node> candidates = Nodes(distances, "A", 0.5f, "B", 1f, "C", 2f, "D", 3f);
            var settled = new List<Node> { candidates[0], candidates[1] };   // 原目标 + 并集成员
            var buffer = new List<Node>();

            int n = SkillBounceRules.SelectNearest(settled, candidates, distances, 4, 20f, buffer);

            Assert.Equal(2, n);
            Assert.Same(candidates[2], buffer[0]);
            Assert.Same(candidates[3], buffer[1]);
        }

        [Fact]
        public void SelectNearest_TakesNearestN_InAscendingOrder()
        {
            var distances = new List<float>();
            List<Node> candidates = Nodes(distances, "d10", 10f, "d1", 1f, "d7", 7f, "d2", 2f, "d5", 5f);
            var buffer = new List<Node>();

            int n = SkillBounceRules.SelectNearest(null, candidates, distances, 3, 20f, buffer);

            Assert.Equal(3, n);
            Assert.Equal(new[] { "d1", "d2", "d5" }, Names(buffer));
        }

        [Fact]
        public void SelectNearest_RespectsCountCap()
        {
            var distances = new List<float> { 1f, 2f, 3f, 4f, 5f };
            List<Node> candidates = Nodes(null, "a", 1f, "b", 2f, "c", 3f, "d", 4f, "e", 5f);
            var buffer = new List<Node>();

            Assert.Equal(2, SkillBounceRules.SelectNearest(null, candidates, distances, 2, 20f, buffer));
            Assert.Equal(new[] { "a", "b" }, Names(buffer));
        }

        [Fact]
        public void SelectNearest_CountOverMax_StillNeverExceedsRuleMax()
        {
            var distances = new List<float>();
            List<Node> candidates = new List<Node>();
            for (int i = 0; i < 12; i++)
            {
                candidates.Add(new Node("n" + i));
                distances.Add(i + 1f);
            }
            var buffer = new List<Node>();

            // 规则层自己不信任 state（直构调用方可能给脏值）⇒ 名数在规则里也收敛到上限
            Assert.Equal(SkillBounceRules.BounceCountMax, SkillBounceRules.SelectNearest(null, candidates, distances, 99, 20f, buffer));
        }

        [Fact]
        public void SelectNearest_ExcludesOutsideRadius()
        {
            var distances = new List<float> { 1f, 7.9f, 8f, 8.1f, 30f };
            List<Node> candidates = Nodes(null, "in1", 1f, "in79", 7.9f, "edge8", 8f, "out81", 8.1f, "out30", 30f);
            var buffer = new List<Node>();

            int n = SkillBounceRules.SelectNearest(null, candidates, distances, 8, 8f, buffer);

            // 边界含（≤ radius 才算「链跳范围内」）：8.0 在内，8.1 在外
            Assert.Equal(3, n);
            Assert.Equal(new[] { "in1", "in79", "edge8" }, Names(buffer));
        }

        [Fact]
        public void SelectNearest_DeduplicatesSameInstance()
        {
            var first = new Node("dup");
            var second = new Node("other");
            var candidates = new List<Node> { first, first, second, first };
            var distances = new List<float> { 6f, 0.5f, 4f, 0.1f };   // 重复实例里「更近」的那份也不再多选一次
            var buffer = new List<Node>();

            int n = SkillBounceRules.SelectNearest(null, candidates, distances, 4, 20f, buffer);

            Assert.Equal(2, n);
            // 同一实例出现三次只选一次；选中的那次按它**最小**出现的距离（0.1）排在 other(4) 之前
            Assert.Equal(new[] { "dup", "other" }, Names(buffer));
        }

        [Fact]
        public void SelectNearest_DirtyDistancesAreUnreachable()
        {
            var distances = new List<float> { float.NaN, -1f, float.PositiveInfinity, 3f };
            List<Node> candidates = Nodes(null, "nan", float.NaN, "neg", -1f, "inf", float.PositiveInfinity, "ok", 3f);
            var buffer = new List<Node>();

            int n = SkillBounceRules.SelectNearest(null, candidates, distances, 4, 20f, buffer);

            Assert.Equal(1, n);
            Assert.Equal(new[] { "ok" }, Names(buffer));
        }

        [Fact]
        public void SelectNearest_EqualDistances_KeepCandidateOrder_Stable()
        {
            var distances = new List<float> { 5f, 5f, 5f };
            List<Node> candidates = Nodes(null, "first", 5f, "second", 5f, "third", 5f);
            var buffer = new List<Node>();

            Assert.Equal(2, SkillBounceRules.SelectNearest(null, candidates, distances, 2, 20f, buffer));
            Assert.Equal(new[] { "first", "second" }, Names(buffer));
        }

        [Fact]
        public void SelectNearest_NotActive_ReturnsEmpty()
        {
            var distances = new List<float> { 1f };
            List<Node> candidates = Nodes(null, "a", 1f);
            var buffer = new List<Node> { new Node("stale") };

            Assert.Equal(0, SkillBounceRules.SelectNearest(null, candidates, distances, 0, 8f, buffer));
            Assert.Empty(buffer);   // 先清空（调用方复用缓冲，不得读到上一次残留）
            Assert.Equal(0, SkillBounceRules.SelectNearest(null, candidates, distances, 4, 0f, buffer));
            Assert.Equal(0, SkillBounceRules.SelectNearest(null, candidates, distances, 4, float.NaN, buffer));
        }

        [Fact]
        public void SelectNearest_ShortDistanceArray_SkipsUncoveredCandidates()
        {
            var distances = new List<float> { 1f };            // 只有 1 个距离
            List<Node> candidates = Nodes(null, "a", 1f, "b", 2f, "c", 3f); // 3 个候选
            var buffer = new List<Node>();

            Assert.Equal(1, SkillBounceRules.SelectNearest(null, candidates, distances, 8, 20f, buffer));
            Assert.Equal(new[] { "a" }, Names(buffer));
        }

        [Fact]
        public void SelectNearest_NullInputs_DoNotThrow()
        {
            var buffer = new List<Node>();
            Assert.Equal(0, SkillBounceRules.SelectNearest<Node>(null, null, null, 4, 8f, buffer));
            Assert.Equal(0, SkillBounceRules.SelectNearest<Node>(null, new List<Node>(), new List<float>(), 4, 8f, buffer));
            Assert.Equal(0, SkillBounceRules.SelectNearest<Node>(null, new List<Node> { new Node("x") }, null, 4, 8f, buffer));
            Assert.Equal(0, SkillBounceRules.SelectNearest<Node>(null, new List<Node> { new Node("x") }, new List<float> { 1f }, 4, 8f, null));
        }

        // ============================================================================================
        // 五、序列化：读写双向 / 缺键 = 0 / 幂等
        // ============================================================================================

        [Fact]
        public void Json_WriterEmitsBounceKeys_InsideEmpowerBlockOnly()
        {
            SkillDefV3 def = BounceJsonDef(4, 8f);
            string json = SkillDefV3Json.Serialize(def);

            Assert.Contains("\"bounce_count\":4", json, StringComparison.Ordinal);
            Assert.Contains("\"bounce_radius\":8", json, StringComparison.Ordinal);

            SkillDefV3 back;
            string error;
            Assert.True(SkillDefV3Json.TryDeserialize(json, out back, out error), error);
            Assert.Equal(4, back.Empower.BounceCount);
            Assert.Equal(8f, back.Empower.BounceRadius);

            // 键域隔离：empower 块结构键，绝不落进参数域（与投送域 `bounce`（投射物弹壁次数）同名不同义）
            Assert.False(back.DeliveryParams.ContainsKey("bounce_count"));
            Assert.False(back.DeliveryParams.ContainsKey("bounce_radius"));
            for (int i = 0; i < back.Payloads.Count; i++)
            {
                Assert.False(back.Payloads[i].Params.ContainsKey("bounce_count"));
                Assert.False(back.Payloads[i].Params.ContainsKey("bounce_radius"));
            }
        }

        [Fact]
        public void Json_RoundTrip_IsCanonicalAndIdempotent()
        {
            string once = SkillDefV3Json.Serialize(BounceJsonDef(4, 8f));
            SkillDefV3 back;
            string error;
            Assert.True(SkillDefV3Json.TryDeserialize(once, out back, out error), error);
            Assert.Equal(once, SkillDefV3Json.Serialize(back));
        }

        [Fact]
        public void Json_MissingBounceKeys_ReadAsZero_OldDefsSafe()
        {
            SkillDefV3 def = BounceJsonDef(4, 8f);
            string json = SkillDefV3Json.Serialize(def);
            string stripped = json
                .Replace("\"bounce_count\":4,", string.Empty, StringComparison.Ordinal)
                .Replace("\"bounce_radius\":8,", string.Empty, StringComparison.Ordinal);
            Assert.NotEqual(json, stripped);   // 前提：确实删掉了（否则本用例空转）

            SkillDefV3 back;
            string error;
            Assert.True(SkillDefV3Json.TryDeserialize(stripped, out back, out error), error);
            Assert.Equal(0, back.Empower.BounceCount);
            Assert.Equal(0f, back.Empower.BounceRadius);
            Assert.False(SkillBounceRules.IsBounceActive(back.Empower.BounceCount, back.Empower.BounceRadius));
        }

        [Fact]
        public void Json_ZeroBounceKeys_AreWrittenAsZero()
        {
            string json = SkillDefV3Json.Serialize(BounceJsonDef(0, 0f));
            Assert.Contains("\"bounce_count\":0", json, StringComparison.Ordinal);
            Assert.Contains("\"bounce_radius\":0", json, StringComparison.Ordinal);
        }

        // ============================================================================================
        // 六、lint：值域红（复用 range_violation）/ 跨形态与半成品黄（复用 param_not_consumed_by_shape）
        // ============================================================================================

        [Fact]
        public void Lint_InRangeBounce_IsSilent()
        {
            SkillDefLintReport report = SkillDefV3Lint.LintSingle(LintDef(SkillDelivery.Empower, 4, 8f));
            Assert.DoesNotContain(report.Issues, i => i.Field == "empower.bounce_count");
            Assert.DoesNotContain(report.Issues, i => i.Field == "empower.bounce_radius");
        }

        [Theory]
        [InlineData(9, 8f, "empower.bounce_count")]
        [InlineData(-1, 8f, "empower.bounce_count")]
        [InlineData(4, 20.5f, "empower.bounce_radius")]
        [InlineData(4, -2f, "empower.bounce_radius")]
        public void Lint_OutOfRangeBounce_IsRangeViolation(int count, float radius, string expectedField)
        {
            SkillDefLintReport report = SkillDefV3Lint.LintSingle(LintDef(SkillDelivery.Empower, count, radius));
            Assert.Contains(report.Issues,
                i => i.Code == SkillDefV3Lint.RRangeViolation && i.Field == expectedField);
        }

        [Fact]
        public void Lint_BounceOnNonEmpowerDelivery_YellowPerConfiguredKey()
        {
            SkillDefLintReport report = SkillDefV3Lint.LintSingle(LintDef(SkillDelivery.Instant, 4, 8f));
            Assert.Equal(2, CountIssues(report, SkillDefV3Lint.YParamNotConsumedByShape, "empower.bounce_count", "empower.bounce_radius"));

            // 只写了一个 ⇒ 只报那一个（逐键点名，不整块泛报）
            SkillDefLintReport one = SkillDefV3Lint.LintSingle(LintDef(SkillDelivery.Instant, 4, 0f));
            Assert.Equal(1, CountIssues(one, SkillDefV3Lint.YParamNotConsumedByShape, "empower.bounce_count"));
            Assert.DoesNotContain(one.Issues, i => i.Field == "empower.bounce_radius");
        }

        [Fact]
        public void Lint_HalfConfiguredBounce_OnEmpowerDelivery_IsYellow()
        {
            // 写了名数忘了半径：运行时按不弹射处理（旧行为），玩家眼里是「弹射箭不弹射」⇒ 必须有一条黄点名缺的键
            SkillDefLintReport missingRadius = SkillDefV3Lint.LintSingle(LintDef(SkillDelivery.Empower, 4, 0f));
            Assert.Contains(missingRadius.Issues,
                i => i.Code == SkillDefV3Lint.YParamNotConsumedByShape && i.Field == "empower.bounce_radius");

            SkillDefLintReport missingCount = SkillDefV3Lint.LintSingle(LintDef(SkillDelivery.Empower, 0, 8f));
            Assert.Contains(missingCount.Issues,
                i => i.Code == SkillDefV3Lint.YParamNotConsumedByShape && i.Field == "empower.bounce_count");

            // 两个都不写 = 旧行为，一条不出（不是半成品）
            SkillDefLintReport bothUnset = SkillDefV3Lint.LintSingle(LintDef(SkillDelivery.Empower, 0, 0f));
            Assert.DoesNotContain(bothUnset.Issues,
                i => i.Code == SkillDefV3Lint.YParamNotConsumedByShape
                     && (i.Field == "empower.bounce_count" || i.Field == "empower.bounce_radius"));
        }

        [Fact]
        public void Lint_DisabledDefinition_BounceConsumptionYellowsSilent()
        {
            SkillDefV3 def = LintDef(SkillDelivery.Instant, 4, 8f);
            def.Enabled = false;
            SkillDefLintReport report = SkillDefV3Lint.LintSingle(def);
            Assert.DoesNotContain(report.Issues,
                i => i.Code == SkillDefV3Lint.YParamNotConsumedByShape
                     && (i.Field == "empower.bounce_count" || i.Field == "empower.bounce_radius"));
        }

        // ============================================================================================
        // 七、控件元数据（G13）：两个键都在表里，缺省 0，值域 [0, 上限]
        // ============================================================================================

        [Fact]
        public void Metadata_BounceKeys_PresentWithRangeAndDefault()
        {
            SkillDefFieldMeta count;
            Assert.True(SkillDefFieldMetaTable.TryGet("empower.bounce_count", out count));
            Assert.Equal("0", count.Default);
            Assert.Equal(SkillDefValueType.Int, count.ValueType);

            SkillDefFieldMeta radius;
            Assert.True(SkillDefFieldMetaTable.TryGet("empower.bounce_radius", out radius));
            Assert.Equal("0", radius.Default);
            Assert.Equal(SkillDefValueType.Float, radius.ValueType);

            // 值域与规则常量同源（禁在元数据表另写字面量 8/20）
            Assert.Contains("0.." + SkillBounceRules.BounceCountMax, count.Range, StringComparison.Ordinal);
            Assert.Contains("0.." + SkillBounceRules.BounceRadiusMax.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture),
                radius.Range, StringComparison.Ordinal);
        }

        // ============================================================================================
        // 八、宿主源码锁（先 StripComments：注释里出现同名串会假绿/假红）
        // ============================================================================================

        [Fact]
        public void Lock01_HostConsumesBounce_AfterPrimaryPayload_OncePerHit()
        {
            string src = Code("src", "CombatPatches.cs");
            string exec = SourceLockKit.ExtractMethodBody(src, "private static void ExecuteAttackPayload(");

            int primary = exec.IndexOf("ExecutePayloads(ctx, payloadTargets,", StringComparison.Ordinal);
            int bounce = exec.IndexOf("ExecuteBouncePayloads(player, soul, plan, payloadTargets,", StringComparison.Ordinal);
            Assert.True(primary > 0, "主载荷必须先执行（找不到 ExecutePayloads 调用）");
            Assert.True(bounce > primary, "弹射段必须在主载荷之后（弹射是「命中之后」的第二步）");
            Assert.Equal(1, CountOf(exec, "ExecuteBouncePayloads("));   // 一次命中只走一次弹射段

            // 次数口径：载荷侧（含弹射段）绝不再扣次
            Assert.DoesNotContain("CollectCarryHits", exec);
            Assert.DoesNotContain("TryConsume", exec);
        }

        [Fact]
        public void Lock02_BounceSection_SingleJudgement_SingleQuery_SingleSelection()
        {
            string src = Code("src", "CombatPatches.cs");
            string body = SourceLockKit.ExtractMethodBody(src, "private static void ExecuteBouncePayloads(");

            // 生效判据只有一处（纯规则），宿主不另写 count > 0 && radius > 0
            Assert.Equal(1, CountOf(body, "SkillBounceRules.IsBounceActive("));
            Assert.DoesNotContain("BounceCount > 0", body);
            Assert.DoesNotContain("BounceRadius > 0", body);

            // 选敌：复用既有单源球查（不新写半径判定）；距离只用水平距离单源
            Assert.Equal(1, CountOf(body, "SkillTargetProvider.QuerySphereCharacters("));
            Assert.Equal(1, CountOf(body, "DdVec3.HorizontalDistance("));
            Assert.Equal(1, CountOf(body, "SkillBounceRules.SelectNearest("));
            Assert.Contains("nearby.EnemyCharacters", body, StringComparison.Ordinal);
            Assert.DoesNotContain("nearby.FriendlyCharacters", body);   // 友军/驯服不挨弹

            // 结算：一次 ExecutePayloads（同一份载荷、同一份 ctx 装配单源）
            Assert.Equal(1, CountOf(body, "ExecutePayloads(bounceCtx, s_bounced,"));
            Assert.Equal(1, CountOf(body, "BuildPayloadContext("));

            // 扣次不得出现在弹射段
            Assert.DoesNotContain("CollectCarryHits", body);
            Assert.DoesNotContain("TryConsume", body);
            Assert.DoesNotContain("Remaining", body);
        }

        [Fact]
        public void Lock03_PayloadContext_IsSingleSource_NotDuplicatedInitializer()
        {
            string src = Code("src", "CombatPatches.cs");
            // ctx 装配单源锁作用域 = 弹射消费路径（主载荷 + 装配点 + 弹射段）：
            // 这条路径内只有一处 `new SkillExecutionContext`（弹射段与主载荷共用）：
            // 两处各写一遍必然漂移（漏承接 HitWasRanged / LaunchesThisHit 这类字段时端内表现为「弹射段偶尔不发射」）。
            // legacy 退役批·R3c：治疗箭「命中派生持续领域」整删（SpawnHealZone 与其独立 ctx 一并消失）
            // ⇒ 本路径现在只剩「主载荷 + 弹射段」两处共享装配这一份契约面（下文计数锁照旧）。
            // 与 EmpowerHitRadiusTests.Lock04 作用域收窄同一先例：全文件计数 → 本路径计数。
            string bouncePath =
                SourceLockKit.ExtractMethodBody(src, "private static void ExecuteAttackPayload(")
                + SourceLockKit.ExtractMethodBody(src, "private static SkillExecutionContext BuildPayloadContext(")
                + SourceLockKit.ExtractMethodBody(src, "private static void ExecuteBouncePayloads(");
            Assert.Equal(1, CountOf(bouncePath, "new SkillExecutionContext"));
            Assert.Equal(3, CountOf(src, "BuildPayloadContext("));   // 定义 1 + 主载荷调用 1 + 弹射段调用 1

            // 单源装配点必须承接**全部**字段：漏承接是「静默简化」的典型形态（编译过、lint 绿、端内行为少一半）。
            // 逐字段锁（漏一个当场红），与 M4 的 Lock03 同一思路：不靠人读 diff，靠计数与字面锚。
            string body = SourceLockKit.ExtractMethodBody(src, "private static SkillExecutionContext BuildPayloadContext(");
            string[] required =
            {
                "Caster = player",
                "Soul = soul",
                "Plan = plan",
                // 2026-12-07 修正：载荷伤害必须吃环系数 + 精调 ⇒ Skill 位必填（旧写法留空 ⇒ 两道倍率恒 1f）。
                // 锁「全文表达式」而非只锁 `Skill = `：回落口径（plan.SkillId 反查）也是契约的一部分。
                "Skill = TuneInvestmentRuntime.FindLearned(soul, plan.SkillId)",
                "Selection = new SkillTargetSelection(",   // 目标位 = 入参（弹射段传的是选中集合）
                "Origin = center",
                "Forward = player.transform.forward",
                "AimPoint = center",
                "EffectiveSlot = plan.Slot > 0 ? plan.Slot : 1",
                "HitWasRanged = hit != null && hit.m_ranged",
                "LaunchesThisHit = launchesThisHit"
            };
            for (int i = 0; i < required.Length; i++)
            {
                Assert.Contains(required[i], body, StringComparison.Ordinal);
            }
        }

        [Fact]
        public void Lock04_ZeroNewRpcZeroNewZdo()
        {
            string body = SourceLockKit.ExtractMethodBody(Code("src", "CombatPatches.cs"),
                "private static void ExecuteBouncePayloads(");
            Assert.DoesNotContain("RPC_", body);
            Assert.DoesNotContain("ZDO", body);
            Assert.DoesNotContain("ZNetView", body);
            Assert.DoesNotContain("SetInt(", body);
            Assert.DoesNotContain("SetFloat(", body);
            Assert.DoesNotContain("SetString(", body);

            // 弹射纯规则层也不得碰宿主/ZDO/RPC
            string rules = Code("src", "Core/SkillBounceRules.cs");
            Assert.DoesNotContain("UnityEngine", rules);
            Assert.DoesNotContain("Mathf.", rules);
            Assert.DoesNotContain("MonoBehaviour", rules);
            Assert.DoesNotContain("catch", rules);
            Assert.DoesNotContain("ZDO", rules);
            Assert.DoesNotContain("RPC", rules);
        }

        [Fact]
        public void Lock05_SpecStateDefinitionJsonLintWritersCarryBounceKeys()
        {
            string def = Code("src", "Core/SkillDefV3.cs");
            Assert.Contains("public int BounceCount", def, StringComparison.Ordinal);
            Assert.Contains("public float BounceRadius", def, StringComparison.Ordinal);
            Assert.Contains("new SkillDefFieldMeta(\"empower.bounce_count\"", def, StringComparison.Ordinal);
            Assert.Contains("new SkillDefFieldMeta(\"empower.bounce_radius\"", def, StringComparison.Ordinal);
            Assert.Contains("SkillBounceRules.BounceCountMax", def, StringComparison.Ordinal);
            Assert.Contains("SkillBounceRules.BounceRadiusMax", def, StringComparison.Ordinal);

            string rules = Code("src", "Core/SkillEmpowerRules.cs");
            Assert.Equal(2, CountOf(rules, "public readonly int BounceCount;"));      // Spec + State
            Assert.Equal(2, CountOf(rules, "public readonly float BounceRadius;"));
            Assert.Contains("SkillBounceRules.SanitizeCount(config.BounceCount)", rules, StringComparison.Ordinal);
            Assert.Contains("SkillBounceRules.SanitizeRadius(config.BounceRadius)", rules, StringComparison.Ordinal);
            Assert.Contains("spec.BounceCount, spec.BounceRadius", rules, StringComparison.Ordinal);   // OnTrigger 冻结

            string json = Code("src", "Core/SkillDefV3Json.cs");
            Assert.Contains("\"bounce_count\"", json, StringComparison.Ordinal);
            Assert.Contains("\"bounce_radius\"", json, StringComparison.Ordinal);
            Assert.Contains("e.BounceCount = v;", json, StringComparison.Ordinal);
            Assert.Contains("e.BounceRadius = v;", json, StringComparison.Ordinal);

            string lint = Code("src", "Core/SkillDefV3Lint.cs");
            Assert.Contains("private const string EmpowerBounceCountKey = \"bounce_count\";", lint, StringComparison.Ordinal);
            Assert.Contains("private const string EmpowerBounceRadiusKey = \"bounce_radius\";", lint, StringComparison.Ordinal);
            Assert.Contains("CheckRange(\"empower.bounce_count\"", lint, StringComparison.Ordinal);
            Assert.Contains("CheckRange(\"empower.bounce_radius\"", lint, StringComparison.Ordinal);

            // 编辑器往返（面板行未接，但单源读写对必须已在）
            string editor = Code("src", "Core/SkillForgeEditing.cs");
            Assert.Contains("public static int GetBounceCount(", editor, StringComparison.Ordinal);
            Assert.Contains("public static bool SetBounceCount(", editor, StringComparison.Ordinal);
            Assert.Contains("public static float GetBounceRadius(", editor, StringComparison.Ordinal);
            Assert.Contains("public static bool SetBounceRadius(", editor, StringComparison.Ordinal);

            string labels = Code("src", "Core/SkillForgeFieldLabels.cs");
            Assert.Contains("case \"empower.bounce_count\"", labels, StringComparison.Ordinal);
            Assert.Contains("case \"empower.bounce_radius\"", labels, StringComparison.Ordinal);
        }

        // ============================================================================================
        // 九、编辑器往返行为（真值，不只锁源码）
        // ============================================================================================

        [Fact]
        public void Editor_RoundTripBounceValues()
        {
            var def = new SkillDefV3 { SkillId = "CUST_BOUNCE", Empower = new SkillDefEmpowerV3() };
            Assert.Equal(0, SkillForgeEditing.SkillForgeEmpowerEditor.GetBounceCount(def));
            Assert.Equal(0f, SkillForgeEditing.SkillForgeEmpowerEditor.GetBounceRadius(def));

            Assert.True(SkillForgeEditing.SkillForgeEmpowerEditor.SetBounceCount(def, 4));
            Assert.True(SkillForgeEditing.SkillForgeEmpowerEditor.SetBounceRadius(def, 8f));
            Assert.Equal(4, SkillForgeEditing.SkillForgeEmpowerEditor.GetBounceCount(def));
            Assert.Equal(8f, SkillForgeEditing.SkillForgeEmpowerEditor.GetBounceRadius(def));
        }

        [Theory]
        [InlineData(-1)]
        [InlineData(9)]
        [InlineData(100)]
        public void Editor_RejectsOutOfRangeBounceCount(int count)
        {
            var def = new SkillDefV3 { SkillId = "CUST_BOUNCE", Empower = new SkillDefEmpowerV3() };
            Assert.False(SkillForgeEditing.SkillForgeEmpowerEditor.SetBounceCount(def, count));
            Assert.Equal(0, def.Empower.BounceCount);
        }

        [Theory]
        [InlineData(float.NaN)]
        [InlineData(float.PositiveInfinity)]
        [InlineData(-0.5f)]
        [InlineData(20.5f)]
        public void Editor_RejectsOutOfRangeBounceRadius(float radius)
        {
            var def = new SkillDefV3 { SkillId = "CUST_BOUNCE", Empower = new SkillDefEmpowerV3() };
            Assert.False(SkillForgeEditing.SkillForgeEmpowerEditor.SetBounceRadius(def, radius));
            Assert.Equal(0f, def.Empower.BounceRadius);
        }

        [Theory]
        [InlineData("", false)]
        [InlineData("abc", false)]
        [InlineData("-1", false)]
        [InlineData("9", false)]
        [InlineData("0", true)]
        [InlineData("4", true)]
        [InlineData("8", true)]
        public void Editor_RowError_Count(string raw, bool ok)
        {
            int parsed;
            string err = SkillForgeEditing.SkillForgeEmpowerEditor.BounceCountRowError(raw, out parsed);
            Assert.Equal(ok, err == null);
        }

        [Theory]
        [InlineData("", false)]
        [InlineData("abc", false)]
        [InlineData("-1", false)]
        [InlineData("21", false)]
        [InlineData("0", true)]
        [InlineData("8", true)]
        [InlineData("20", true)]
        public void Editor_RowError_Radius(string raw, bool ok)
        {
            float parsed;
            string err = SkillForgeEditing.SkillForgeEmpowerEditor.BounceRadiusRowError(raw, out parsed);
            Assert.Equal(ok, err == null);
        }

        // ============================================================================================
        // 十、数据锁：内置库只有 W07_A01a 弹射；它的载荷一位未动
        // ============================================================================================

        [Fact]
        public void Baseline_OnlyW07A01a_Bounces()
        {
            List<SkillDefV3> defs = LoadBaselineDefs();
            Assert.Equal(1562, defs.Count);

            int bouncing = 0;
            SkillDefV3 arrow = null;
            for (int i = 0; i < defs.Count; i++)
            {
                SkillDefEmpowerV3 e = defs[i].Empower;
                if (e == null) continue;
                if (SkillBounceRules.IsBounceActive(e.BounceCount, e.BounceRadius)) bouncing++;
                if (string.Equals(defs[i].SkillId, "W07_A01a", StringComparison.Ordinal)) arrow = defs[i];
            }
            Assert.Equal(1, bouncing);   // 全库只允许这一条（多一条 = 未经拍板的玩法变更）

            Assert.NotNull(arrow);
            Assert.Equal(4, arrow.Empower.BounceCount);
            Assert.Equal(8f, arrow.Empower.BounceRadius);

            // 载荷一位未动：仍是单块 damage 0.6 × 穿刺（弹射只改「打给谁」，不改「打多少」）
            Assert.NotNull(arrow.Empower.AttackPayload);
            Assert.Equal(SkillPayloadKind.Damage, arrow.Empower.AttackPayload.Kind);
            string scale;
            Assert.True(arrow.Empower.AttackPayload.Params.TryGetValue("scale", out scale));
            // 标准分批 a（重表达）：0.6 × 根 2.88 = 1.728 进块，根改 1 ⇒ 乘积不变（弹射不改「打多少」）。
            // 标准分批 b（2026-12-10）调值：1.728 → 1.24（弹射不改「打多少」这句话仍成立）
            // [规格同步 · 2026-12-22 负分调值] 1.24 → 0.21（乙组赋能耗分回落）
            Assert.Equal("0.21", scale);
            string type;
            Assert.True(arrow.Empower.AttackPayload.Params.TryGetValue("type", out type));
            Assert.Equal("pierce", type);

            // 窗口口径不变（4 次 / count 窗），只有「打给谁」变了
            SkillEmpowerSpec spec = SkillEmpowerRules.Resolve(arrow.Empower);
            Assert.True(spec.CountLimited);
            Assert.Equal(4, spec.WindowCount);
            Assert.True(SkillBounceRules.IsBounceActive(spec.BounceCount, spec.BounceRadius));
        }

        [Fact]
        public void Baseline_W07A01a_DescIsHandwritten_AndPromisesBounce()
        {
            SkillDefV3 arrow = FindDef("W07_A01a");
            Assert.NotNull(arrow);
            Assert.False(arrow.DescAuto);                  // 手写文案前提（auto 会把内部键名写进 tooltip）
            Assert.DoesNotContain("缺口占位", arrow.DisplayDesc);
            Assert.Contains("弹射至周围 4 名敌人", arrow.DisplayDesc, StringComparison.Ordinal);
        }

        [Fact]
        public void BaselineCsv_ZeroBounceEverywhere_BackwardCompatible()
        {
            // 四表 CSV（505 行）侧零 empower ⇒ 必然零弹射：新增键对 CSV 旧行逐位无影响
            List<SkillDefV3> defs = LoadCsvDefs();
            Assert.NotEmpty(defs);
            for (int i = 0; i < defs.Count; i++)
            {
                SkillEmpowerSpec spec = SkillEmpowerRules.Resolve(defs[i].Empower);
                Assert.Equal(0, spec.BounceCount);
                Assert.Equal(0f, spec.BounceRadius);
                Assert.False(SkillBounceRules.IsBounceActive(spec.BounceCount, spec.BounceRadius));
            }
        }

        // ============================================================================================
        // 夹具
        // ============================================================================================

        private static SkillEmpowerState Arm(int count, float radius, int remaining)
        {
            var cfg = new SkillDefEmpowerV3
            {
                WindowType = SkillDefWindowType.Count,
                WindowCount = remaining,
                BounceCount = count,
                BounceRadius = radius
            };
            SkillEmpowerSpec spec = SkillEmpowerRules.Resolve(cfg);
            return SkillEmpowerRules.OnTrigger(
                SkillEmpowerState.None, false, spec, 1f, "W07_A01a", 1,
                new WeaponFilterSpec(SkillDefWeaponFilter.BowOnly, SkillWeaponHands.Any, 0), TestPlan());
        }

        private static string[] Names(List<Node> list)
        {
            var names = new string[list.Count];
            for (int i = 0; i < list.Count; i++) names[i] = list[i].Name;
            return names;
        }

        private static int CountIssues(SkillDefLintReport report, string code, params string[] fields)
        {
            int n = 0;
            for (int i = 0; i < report.Issues.Count; i++)
            {
                if (report.Issues[i].Code != code) continue;
                for (int j = 0; j < fields.Length; j++)
                {
                    if (report.Issues[i].Field == fields[j]) { n++; break; }
                }
            }
            return n;
        }

        private static SkillPrimitivePlan s_plan;

        private static SkillPrimitivePlan TestPlan()
        {
            if (s_plan != null) return s_plan;
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "CUST_BOUNCE_PLAN",
                WuhunId = "W07",
                School = "敏攻",
                Name = "弹射夹具",
                Enabled = true,
                Targeting = SkillTargeting.Self,
                Delivery = SkillDelivery.Empower,
                DefVersion = 3
            };
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });
            def.Empower = new SkillDefEmpowerV3
            {
                WindowType = SkillDefWindowType.Count,
                WindowCount = 1,
                AttackPayload = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage }
            };
            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillDefV3Downcast.TryCompile(def, out plan, out error), "夹具计划编译失败：" + error);
            s_plan = plan;
            return s_plan;
        }

        private static SkillDefV3 BounceJsonDef(int count, float radius)
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "CUST_BOUNCE_JSON",
                WuhunId = "W07",
                School = "敏攻",
                Name = "弹射序列化夹具",
                Enabled = true,
                Targeting = SkillTargeting.Self,
                Delivery = SkillDelivery.Empower,
                DefVersion = 3
            };
            def.Empower = new SkillDefEmpowerV3
            {
                WindowType = SkillDefWindowType.Either,
                WindowTime = 10f,
                Repeat = SkillDefRepeatMode.Refresh,
                BounceCount = count,
                BounceRadius = radius,
                AttackPayload = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage }
            };
            return def;
        }

        private static SkillDefV3 LintDef(SkillDelivery delivery, int count, float radius)
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "CUST_BOUNCE_LINT",
                WuhunId = "W07",
                School = "敏攻",
                Name = "弹射 lint 夹具",
                Enabled = true,
                Targeting = SkillTargeting.Self,
                Delivery = delivery,
                DefVersion = 3
            };
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });
            def.Empower = new SkillDefEmpowerV3
            {
                WindowType = SkillDefWindowType.Count,
                WindowCount = 1,
                Repeat = SkillDefRepeatMode.Refresh,
                BounceCount = count,
                BounceRadius = radius,
                AttackPayload = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage }
            };
            return def;
        }

        private static SkillDefV3 FindDef(string skillId, [CallerFilePath] string testFile = "")
        {
            List<SkillDefV3> defs = LoadBaselineDefs(testFile);
            for (int i = 0; i < defs.Count; i++)
            {
                if (string.Equals(defs[i].SkillId, skillId, StringComparison.Ordinal)) return defs[i];
            }
            return null;
        }

        /// <summary>随包内置库（1010 条）：运行时同一条解析链。</summary>
        private static List<SkillDefV3> LoadBaselineDefs([CallerFilePath] string testFile = "")
        {
            string root = RepoRoot(testFile);
            SkillBaselineLoadResult r = SkillBaselineFile.Load(Path.Combine(root, "data", "skill_baseline_v4.json"));
            Assert.True(r.Ok, "内置库载入失败：" + r.Error);
            Assert.NotNull(r.Defs);
            return r.Defs as List<SkillDefV3> ?? new List<SkillDefV3>(r.Defs);
        }

        /// <summary>四表 CSV 侧（505 行）：新增键对旧行逐位无影响的证据面。</summary>
        private static List<SkillDefV3> LoadCsvDefs([CallerFilePath] string testFile = "")
        {
            string root = RepoRoot(testFile);
            string full = Path.Combine(root, "data", "active_skill_defs.csv");
            Assert.True(File.Exists(full), "找不到基线表：" + full);
            string text = new UTF8Encoding(false).GetString(File.ReadAllBytes(full));

            var errors = new List<string>();
            var rows = SkillCsvV2Parser.ParseActiveCsv(text, "active_skill_defs.csv", errors);
            Assert.Empty(errors);
            var defs = new List<SkillDefV3>(rows.Count);
            for (int i = 0; i < rows.Count; i++) defs.Add(SkillDefV3Migrator.FromActiveRowV2(rows[i]));
            return defs;
        }

        private static string RepoRoot(string testFile)
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static int CountOf(string text, string needle)
        {
            int count = 0;
            int at = 0;
            while (true)
            {
                at = text.IndexOf(needle, at, StringComparison.Ordinal);
                if (at < 0) return count;
                count++;
                at += needle.Length;
            }
        }

        /// <summary>读仓库源码并剥注释（注释里出现同名串会假绿/假红）。</summary>
        private static string Code(string folder, string file, [CallerFilePath] string testFile = "")
        {
            string full = Path.Combine(RepoRoot(testFile), folder, file);
            Assert.True(File.Exists(full), "找不到源码：" + full);
            return SourceLockKit.StripComments(File.ReadAllText(full));
        }
    }
}
