using System;
using System.Collections.Generic;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // 选敌几何纯值类型 + 八种 Targeting 的几何筛选 + 两个伤害缩放规则（引导倍率恒 1.0 / 连锁衰减）。
    // 统一口径：半径与距离一律取水平（XZ）距离；只有 world_terrain 交给宿主做 3D 球形查询。
    public sealed class SkillTargetQueryTests
    {
        private static readonly DdVec3 Origin = DdVec3.Zero;
        // Valheim 角色前向就是 +Z（水平）
        private static readonly DdVec3 Forward = new DdVec3(0f, 0f, 1f);

        private static DdVec3 At(float x, float z)
        {
            return new DdVec3(x, 0f, z);
        }

        private static TargetCandidate Enemy(int id, DdVec3 position)
        {
            return new TargetCandidate(id, position, true, false);
        }

        private static TargetCandidate Ally(int id, DdVec3 position)
        {
            return new TargetCandidate(id, position, false, true);
        }

        private static TargetingPlan Cone(float angleDeg, float range)
        {
            return new TargetingPlan(SkillTargeting.EnemyCone, 0f, angleDeg, true, range, 0f, 0f);
        }

        private static TargetQueryResult Select(TargetingPlan plan, IReadOnlyList<TargetCandidate> candidates)
        {
            return SkillTargetQuery.Select(plan, Origin, Forward, Origin, candidates);
        }

        // ---------------- DdVec3 值类型 ----------------

        [Fact]
        public void DdVec3_DistinguishesHorizontalAndThreeDimensionalLength()
        {
            var v = new DdVec3(3f, 4f, 0f);
            Assert.Equal(3f, v.LengthHorizontal, 4);
            Assert.Equal(5f, v.Length3D, 4);
            Assert.Equal(6.403124f, DdVec3.HorizontalDistance(new DdVec3(0f, 0f, 0f), new DdVec3(4f, 9f, 5f)), 3);
            Assert.Equal(11.04536f, DdVec3.Distance3D(new DdVec3(0f, 0f, 0f), new DdVec3(4f, 9f, 5f)), 3);
        }

        [Fact]
        public void DdVec3_OperatorsAndDot()
        {
            var a = new DdVec3(1f, 2f, 3f);
            var b = new DdVec3(4f, 5f, 6f);
            DdVec3 sum = a + b;
            DdVec3 diff = b - a;
            DdVec3 scaled = a * 2f;
            Assert.Equal(5f, sum.X);
            Assert.Equal(7f, sum.Y);
            Assert.Equal(9f, sum.Z);
            Assert.Equal(3f, diff.X);
            Assert.Equal(2f, scaled.X);
            Assert.Equal(6f, scaled.Z);
            Assert.Equal(32f, DdVec3.Dot(a, b));
        }

        [Fact]
        public void DdVec3_NormalizeIsZeroSafe()
        {
            DdVec3 n = At(0f, 5f).NormalizedHorizontal();
            Assert.Equal(0f, n.X, 5);
            Assert.Equal(1f, n.Z, 5);
            // 零向量归一化不能产出 NaN（否则选敌判定会集体失效）
            DdVec3 zero = DdVec3.Zero.NormalizedHorizontal();
            Assert.Equal(0f, zero.X);
            Assert.Equal(0f, zero.Z);
            Assert.False(float.IsNaN(zero.LengthHorizontal));
        }

        // ---------------- self / allies_radius ----------------

        [Fact]
        public void Self_TargetsNobodyAndIsNotASphereQuery()
        {
            var plan = new TargetingPlan(SkillTargeting.Self, 0f, 0f, false, 0f, 0f, 0f);
            TargetQueryResult result = Select(plan, new[] { Enemy(1, At(0f, 1f)), Ally(2, At(0f, 1f)) });
            Assert.Empty(result.Ids);
            Assert.False(result.IsSphereQuery);
        }

        [Fact]
        public void AlliesRadius_OnlyPicksFriendlyNonPvpInsideRadius()
        {
            var plan = new TargetingPlan(SkillTargeting.AlliesRadius, 6f, 0f, false, 0f, 0f, 0f);
            TargetQueryResult result = Select(plan, new[]
            {
                Ally(1, At(0f, 3f)),
                Ally(2, At(9f, 0f)),
                Enemy(3, At(0f, 1f)),
                new TargetCandidate(4, At(0f, 2f), false, false)
            });
            Assert.Equal(new[] { 1 }, result.Ids);
        }

        [Fact]
        public void AlliesRadius_SortsByDistance()
        {
            // 退役批 R3a：目标上限 max_targets 机制已删 ⇒ 恒全量，排序仍按距离升序
            var plan = new TargetingPlan(SkillTargeting.AlliesRadius, 20f, 0f, false, 0f, 0f, 0f);
            TargetQueryResult result = Select(plan, new[]
            {
                Ally(1, At(0f, 9f)),
                Ally(2, At(0f, 3f)),
                Ally(3, At(0f, 6f))
            });
            Assert.Equal(new[] { 2, 3, 1 }, result.Ids);
        }

        // ---------------- enemy_front_single ----------------

        [Fact]
        public void EnemyFrontSingle_TakesNearestEnemyInsideRange()
        {
            var plan = new TargetingPlan(SkillTargeting.EnemyFrontSingle, 0f, 0f, false, 6f, 0f, 0f);
            TargetQueryResult result = Select(plan, new[]
            {
                Enemy(1, At(0f, 5f)),
                Enemy(2, At(0f, 3f)),
                Enemy(3, At(0f, 9f)),
                Ally(4, At(0f, 1f))
            });
            Assert.Equal(new[] { 2 }, result.Ids);
        }

        [Fact]
        public void EnemyFrontSingle_IgnoresTargetsBehind()
        {
            var plan = new TargetingPlan(SkillTargeting.EnemyFrontSingle, 0f, 0f, false, 10f, 0f, 0f);
            TargetQueryResult result = Select(plan, new[] { Enemy(1, At(0f, -3f)), Enemy(2, At(0f, 4f)) });
            Assert.Equal(new[] { 2 }, result.Ids);
        }

        // ---------------- enemy_cone：angle 是总张角，半角 = angle / 2 ----------------

        [Fact]
        public void EnemyCone_UsesTotalAngleWithHalfAngleOnEachSide()
        {
            // 目标 A 在正前 0°，目标 B 在 45° 侧向
            var candidates = new[] { Enemy(1, At(0f, 5f)), Enemy(2, At(5f, 5f)), Enemy(3, At(5f, 0f)), Enemy(4, At(0f, -5f)) };

            Assert.Equal(new[] { 1, 2 }, Select(Cone(90f, 10f), candidates).Ids);   // 半角 45° ⇒ 45° 恰好在边界上
            Assert.Equal(new[] { 1 }, Select(Cone(80f, 10f), candidates).Ids);      // 半角 40° ⇒ 45° 被排除
            // 360° 全覆盖（含背后）；顺序始终按距离升序，同距离用快照下标兜底
            Assert.Equal(new[] { 1, 3, 4, 2 }, Select(Cone(360f, 10f), candidates).Ids);
        }

        [Fact]
        public void EnemyCone_ZeroAngleOnlyHitsExactlyForward()
        {
            var candidates = new[] { Enemy(1, At(0f, 5f)), Enemy(2, At(0.5f, 5f)) };
            Assert.Equal(new[] { 1 }, Select(Cone(0f, 10f), candidates).Ids);
        }

        [Fact]
        public void EnemyCone_RespectsRange()
        {
            // 退役批 R3a：目标上限 max_targets 机制已删 ⇒ 只剩射程一维
            var candidates = new[] { Enemy(1, At(0f, 4f)), Enemy(2, At(0f, 8f)), Enemy(3, At(0f, 6f)) };
            Assert.Equal(new[] { 1, 3 }, Select(Cone(120f, 7f), candidates).Ids);
        }

        // ---------------- enemy_circle_self / enemy_circle_point ----------------

        [Fact]
        public void EnemyCircleSelf_FiltersByRadiusAroundCaster()
        {
            var plan = new TargetingPlan(SkillTargeting.EnemyCircleSelf, 6f, 0f, false, 0f, 0f, 0f);
            TargetQueryResult result = Select(plan, new[]
            {
                Enemy(1, At(0f, 5f)),
                Enemy(2, At(4f, 0f)),
                Enemy(3, At(7f, 0f)),
                Ally(4, At(0f, 1f))
            });
            Assert.Equal(new[] { 2, 1 }, result.Ids);
        }

        [Fact]
        public void EnemyCirclePoint_CentersOnAimPoint()
        {
            var plan = new TargetingPlan(SkillTargeting.EnemyCirclePoint, 3f, 0f, false, 0f, 0f, 0f);
            TargetQueryResult result = SkillTargetQuery.Select(
                plan, Origin, Forward, At(10f, 0f),
                new[] { Enemy(1, At(10f, 2f)), Enemy(2, At(0f, 5f)), Enemy(3, At(13.5f, 0f)) });
            Assert.Equal(new[] { 1 }, result.Ids);
        }

        // ---------------- enemy_line：以施法者为起点的矩形穿透 ----------------

        [Fact]
        public void EnemyLine_UsesLengthAndWidthSymmetrically()
        {
            var plan = new TargetingPlan(SkillTargeting.EnemyLine, 0f, 0f, false, 0f, 10f, 2f);
            TargetQueryResult result = Select(plan, new[]
            {
                Enemy(1, At(0f, 5f)),      // 正前方，正中
                Enemy(2, At(0.8f, 6f)),    // 右侧 0.8m，在宽度内
                Enemy(3, At(-0.8f, 7f)),   // 左侧对称，同样在宽度内
                Enemy(4, At(1.2f, 5f)),    // 超出半宽 1m
                Enemy(5, At(0f, 11f)),     // 超出长度
                Enemy(6, At(0f, -3f))      // 在身后
            });
            Assert.Equal(new[] { 1, 2, 3 }, result.Ids);
        }

        [Fact]
        public void EnemyLine_EndpointRadiusMarginHitsTargetSlightlyBeyondLength()
        {
            // 27i：靶心略越出走廊终点（along > Length 一小段）按体型半径余量放宽，撞到即命中；超余量仍丢
            var plan = new TargetingPlan(SkillTargeting.EnemyLine, 0f, 0f, false, 0f, 10f, 2f);
            TargetQueryResult result = Select(plan, new[]
            {
                Enemy(1, At(0f, 10.3f)),  // 越出 0.3m，在余量 0.5 内 → 命中
                Enemy(2, At(0f, 10.7f)),  // 越出 0.7m，超余量 → 丢弃
                Enemy(3, At(0f, 10.0f))   // 恰好端点 → 命中
            });
            Assert.Equal(new[] { 3, 1 }, result.Ids);
        }

        [Fact]
        public void EnemyLine_OrdersByProjectionAlongTheLine()
        {
            var plan = new TargetingPlan(SkillTargeting.EnemyLine, 0f, 0f, false, 0f, 12f, 3f);
            TargetQueryResult result = Select(plan, new[]
            {
                Enemy(1, At(0f, 9f)),
                Enemy(2, At(0f, 4f)),
                Enemy(3, At(0f, 6f))
            });
            Assert.Equal(new[] { 2, 3, 1 }, result.Ids);
        }

        // ---------------- world_terrain ----------------

        [Fact]
        public void WorldTerrain_ReturnsSphereQueryInsteadOfTargetIds()
        {
            var plan = new TargetingPlan(SkillTargeting.WorldTerrain, 4.5f, 0f, false, 0f, 0f, 0f);
            TargetQueryResult result = Select(plan, new[] { Enemy(1, At(0f, 1f)) });
            Assert.Empty(result.Ids);
            Assert.True(result.IsSphereQuery);
            Assert.Equal(4.5f, result.SphereRadius);
            Assert.Equal(0f, result.SphereCenter.Z, 5);
        }

        [Fact]
        public void NullPlanOrEmptySnapshot_YieldsEmptyResult()
        {
            Assert.Empty(SkillTargetQuery.Select(null, Origin, Forward, Origin, new[] { Enemy(1, At(0f, 1f)) }).Ids);
            Assert.Empty(Select(Cone(90f, 10f), new TargetCandidate[0]).Ids);
            Assert.Empty(Select(Cone(90f, 10f), null).Ids);
        }

        // ---------------- 引导倍率：反比缩放已退役（恒 1.0） ----------------

        [Fact]
        public void ChannelTargetScale_IsAlwaysOne_ForAnyTargetCount()
        {
            // 片 4c-1 / Q19 乙：反比缩放整条退役——旧曲线 1 目标 2.2×、3 目标 1.6×、5 目标起 1.0×，
            // 新口径是「引导倍率与目标数无关」。越界/零/负数也必须是 1.0（旧曲线在这些格上有下限回落）。
            for (int count = -2; count <= 12; count++)
            {
                Assert.Equal(1f, SkillDamageScaling.ChannelTargetScale(count));
            }
        }

        [Fact]
        public void ChannelTargetScale_AnchorsAreAllOne_FormerCurveRetired()
        {
            // 旧 MatchesExistingCurveAnchors 锁的是 2.2 / 1.6 / 1 / 1；退役后四个锚点全部改判为 1.0。
            // 这条同时是「把曲线偷偷接回来」的反向锁：单目标被抬到 2.2× 就会红。
            Assert.Equal(1f, SkillDamageScaling.ChannelTargetScale(1));
            Assert.Equal(1f, SkillDamageScaling.ChannelTargetScale(3));
            Assert.Equal(1f, SkillDamageScaling.ChannelTargetScale(5));
            Assert.Equal(1f, SkillDamageScaling.ChannelTargetScale(9));
        }

        [Fact]
        public void ChannelTargetScale_HasNoFlagOverload_FlagRetired()
        {
            // `inverse_target_scale` 整键退役：函数只刺「按目标数取倍率」这一个单参入口。
            // 旧 `(int targetCount, bool inverseTargetScale)` 重载一旦复活就红（那是把开关语义偷偷接回）。
            int found = 0;
            foreach (System.Reflection.MethodInfo m in typeof(SkillDamageScaling).GetMethods())
            {
                if (m.Name != "ChannelTargetScale") continue;
                found++;
                var ps = m.GetParameters();
                Assert.Single(ps);
                Assert.Equal(typeof(int), ps[0].ParameterType);
            }
            Assert.Equal(1, found);
        }

        // ---------------- 连锁弹射每跳衰减 ----------------

        [Fact]
        public void ChainHopScale_DecaysFifteenPercentPerHopWithFloor()
        {
            Assert.Equal(1f, SkillDamageScaling.ChainHopScale(0), 4);
            Assert.Equal(0.85f, SkillDamageScaling.ChainHopScale(1), 4);
            Assert.Equal(0.7f, SkillDamageScaling.ChainHopScale(2), 4);
            Assert.Equal(0.55f, SkillDamageScaling.ChainHopScale(3), 4);
            Assert.Equal(0.4f, SkillDamageScaling.ChainHopScale(4), 4);
            // 保底 0.40×：第 5 跳之后不再继续衰减
            Assert.Equal(0.4f, SkillDamageScaling.ChainHopScale(5), 4);
            Assert.Equal(0.4f, SkillDamageScaling.ChainHopScale(99), 4);
            Assert.Equal(1f, SkillDamageScaling.ChainHopScale(-1), 4);
        }

        [Fact]
        public void ChainHopScale_ConstantsMatchDocumentedRules()
        {
            Assert.Equal(0.15f, SkillDamageScaling.ChainDecayPerHop);
            Assert.Equal(0.40f, SkillDamageScaling.ChainFloorMultiplier);
        }
    }
}
