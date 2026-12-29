using System;
using System.Collections.Generic;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // 工单 05 切片 A：6 大扩展钩子的纯核心契约。
    // 覆盖骨墙落点安全距/寿命/血量、生命链接分摊与单人降级、死志护印一次免疫边界、
    // 四类安全位移的物理边界、W15/W16/W17 世界钩子，以及 W01 齐射发数与音效键解析顺序。
    public sealed class SkillSpecialHookRulesTests
    {
        // ============================================================================================
        // 1. 物理骨墙（spawn_obstacle）：最大施法距离 18m、最小安全距 2m、寿命严钳 6~8 秒
        // ============================================================================================

        [Fact]
        public void BoneWall_Constants_MatchTicketSpec()
        {
            Assert.Equal(18f, BoneWallRules.MaxCastDistance);
            Assert.Equal(2f, BoneWallRules.MinSafeDistanceFromCaster);
            Assert.Equal(6f, BoneWallRules.MinLifetimeSeconds);
            Assert.Equal(8f, BoneWallRules.MaxLifetimeSeconds);
            Assert.Equal(7f, BoneWallRules.DefaultLifetimeSeconds);
        }

        [Theory]
        [InlineData(7f, 7f)]
        [InlineData(6f, 6f)]
        [InlineData(8f, 8f)]
        [InlineData(2f, 6f)]      // 低于下限 → 抬到 6 秒
        [InlineData(30f, 8f)]     // 高于上限 → 压到 8 秒
        [InlineData(0f, 7f)]      // 未配置 → 默认 7 秒
        [InlineData(-3f, 7f)]     // 非法负值 → 默认 7 秒
        public void BoneWall_Lifetime_IsHardClampedIntoSixToEightSeconds(float requested, float expected)
        {
            Assert.Equal(expected, BoneWallRules.ClampLifetime(requested), 3);
        }

        [Fact]
        public void BoneWall_Lifetime_NaNOrInfinityNeverEscapesTheWindow()
        {
            Assert.Equal(7f, BoneWallRules.ClampLifetime(float.NaN), 3);
            Assert.Equal(8f, BoneWallRules.ClampLifetime(float.PositiveInfinity), 3);
            // 非正值（含 -Infinity）一律视为「未配置」→ 默认 7 秒
            Assert.Equal(7f, BoneWallRules.ClampLifetime(float.NegativeInfinity), 3);
        }

        [Fact]
        public void BoneWall_AimWithinRange_KeepsAimPointAndFacing()
        {
            // 施法者 (0,0,0)、前向 +Z；瞄准 (10,2,0) → 保持 10m、朝向 +X（yaw = 90°）
            BoneWallPlacement p = BoneWallRules.ResolvePlacement(
                new DdVec3(0f, 0f, 0f),
                new DdVec3(0f, 0f, 1f),
                new DdVec3(10f, 2f, 0f),
                BoneWallRules.MaxCastDistance,
                BoneWallRules.MinSafeDistanceFromCaster);

            Assert.True(p.IsValid);
            Assert.Equal(10f, p.Position.X, 3);
            Assert.Equal(2f, p.Position.Y, 3); // 落点高度沿用宿主贴地射线的结果
            Assert.Equal(0f, p.Position.Z, 3);
            Assert.Equal(10f, p.HorizontalDistanceFromCaster, 3);
            Assert.Equal(90f, p.FacingYawDegrees, 3);
            Assert.False(p.PushedOutOfCaster);
            Assert.False(p.DistanceClamped);
        }

        [Fact]
        public void BoneWall_AimBeyondMaxCastDistance_IsClampedToEighteenMeters()
        {
            BoneWallPlacement p = BoneWallRules.ResolvePlacement(
                new DdVec3(0f, 0f, 0f),
                new DdVec3(0f, 0f, 1f),
                new DdVec3(30f, 0f, 0f),
                BoneWallRules.MaxCastDistance,
                BoneWallRules.MinSafeDistanceFromCaster);

            Assert.True(p.IsValid);
            Assert.True(p.DistanceClamped);
            Assert.Equal(18f, p.HorizontalDistanceFromCaster, 3);
            Assert.Equal(18f, p.Position.X, 3);
            Assert.False(p.PushedOutOfCaster);
        }

        [Fact]
        public void BoneWall_ConfiguredMaxDistance_OverridesTheDefaultButStaysSane()
        {
            // 配置 6m → 覆盖默认 18m
            BoneWallPlacement p = BoneWallRules.ResolvePlacement(
                new DdVec3(0f, 0f, 0f),
                new DdVec3(0f, 0f, 1f),
                new DdVec3(9f, 0f, 0f),
                6f,
                BoneWallRules.MinSafeDistanceFromCaster);
            Assert.Equal(6f, p.HorizontalDistanceFromCaster, 3);

            // 非法配置（0 / NaN）→ 回落默认 18m
            Assert.Equal(18f, BoneWallRules.ResolveMaxCastDistance(0f), 3);
            Assert.Equal(18f, BoneWallRules.ResolveMaxCastDistance(float.NaN), 3);
            // 过大的配置 → 压到硬上限，绝不允许全图施法
            Assert.Equal(BoneWallRules.MaxConfigurableCastDistance, BoneWallRules.ResolveMaxCastDistance(999f), 3);
            // 低于最小安全距的配置 → 抬到 2m，绝不把墙糊在施法者脚下
            Assert.Equal(2f, BoneWallRules.ResolveMaxCastDistance(1f), 3);
        }

        [Fact]
        public void BoneWall_AimOnCastersFeet_IsPushedOutAlongForwardToSafeDistance()
        {
            // 瞄准点在施法者脚下 0.5m → 沿前向 +Z 推出到 2m，避免把自己封死
            BoneWallPlacement p = BoneWallRules.ResolvePlacement(
                new DdVec3(0f, 3f, 0f),
                new DdVec3(0f, 0f, 1f),
                new DdVec3(0.5f, 3f, 0.2f),
                BoneWallRules.MaxCastDistance,
                BoneWallRules.MinSafeDistanceFromCaster);

            Assert.True(p.IsValid);
            Assert.True(p.PushedOutOfCaster);
            Assert.Equal(2f, p.HorizontalDistanceFromCaster, 3);
            Assert.Equal(0f, p.Position.X, 3);
            Assert.Equal(2f, p.Position.Z, 3);
            Assert.Equal(3f, p.Position.Y, 3); // 推出时用施法者高度，等宿主再贴地
            Assert.Equal(2f, BoneWallRules.HorizontalDistance(p.Position, new DdVec3(0f, 3f, 0f)), 3);
        }

        [Fact]
        public void BoneWall_ForwardDegenerate_FallsBackToAimDirectionThenToPlusZ()
        {
            // 前向为零向量 → 用瞄准方向推出
            BoneWallPlacement byAim = BoneWallRules.ResolvePlacement(
                new DdVec3(0f, 0f, 0f),
                DdVec3.Zero,
                new DdVec3(0f, 0f, 0.4f),
                BoneWallRules.MaxCastDistance,
                BoneWallRules.MinSafeDistanceFromCaster);
            Assert.Equal(2f, byAim.Position.Z, 3);
            Assert.Equal(0f, byAim.Position.X, 3);

            // 前向与瞄准都退化为零向量 → 用 +Z 兜底，绝不产出 NaN
            BoneWallPlacement degenerate = BoneWallRules.ResolvePlacement(
                new DdVec3(0f, 0f, 0f),
                DdVec3.Zero,
                new DdVec3(0f, 0f, 0f),
                BoneWallRules.MaxCastDistance,
                BoneWallRules.MinSafeDistanceFromCaster);
            Assert.Equal(2f, degenerate.Position.Z, 3);
            Assert.False(float.IsNaN(degenerate.Position.X) || float.IsNaN(degenerate.Position.Z));
            Assert.Equal(0f, degenerate.FacingYawDegrees, 3);
        }

        [Fact]
        public void BoneWall_MaxDistanceBelowSafeDistance_StillKeepsPlacementInsideCastRange()
        {
            // 极端配置：最大距离 1m < 最小安全距 2m → 落点最多 1m，绝不越界
            BoneWallPlacement p = BoneWallRules.ResolvePlacement(
                new DdVec3(0f, 0f, 0f),
                new DdVec3(1f, 0f, 0f),
                new DdVec3(0f, 0f, 0f),
                1f,
                BoneWallRules.MinSafeDistanceFromCaster);

            Assert.True(p.IsValid);
            Assert.True(p.PushedOutOfCaster);
            Assert.Equal(1f, p.HorizontalDistanceFromCaster, 3);
            Assert.Equal(1f, p.Position.X, 3);
        }

        [Fact]
        public void BoneWall_NonFiniteInputs_AreRejectedInsteadOfProducingNaN()
        {
            BoneWallPlacement badCaster = BoneWallRules.ResolvePlacement(
                new DdVec3(float.NaN, 0f, 0f),
                new DdVec3(0f, 0f, 1f),
                new DdVec3(5f, 0f, 0f),
                BoneWallRules.MaxCastDistance,
                BoneWallRules.MinSafeDistanceFromCaster);
            Assert.False(badCaster.IsValid);
            Assert.Equal(BoneWallRules.RejectCasterNotFinite, badCaster.RejectReason);

            BoneWallPlacement badAim = BoneWallRules.ResolvePlacement(
                new DdVec3(0f, 0f, 0f),
                new DdVec3(0f, 0f, 1f),
                new DdVec3(5f, float.PositiveInfinity, 0f),
                BoneWallRules.MaxCastDistance,
                BoneWallRules.MinSafeDistanceFromCaster);
            Assert.False(badAim.IsValid);
            Assert.Equal(BoneWallRules.RejectAimNotFinite, badAim.RejectReason);
        }

        [Fact]
        public void BoneWall_Hp_IsPositiveAndGrowsSmoothlyWithLevelRingsAndYear()
        {
            // 基线：0 级 0 环 1 倍年份 = 120 血（可被常规武器打掉）
            Assert.Equal(120, BoneWallRules.ComputeBoneWallHp(0, 0, 1f));

            int previous = 0;
            for (int level = 0; level <= 20; level++)
            {
                int hp = BoneWallRules.ComputeBoneWallHp(level, 0, 1f);
                Assert.True(hp > previous, "等级成长必须严格单调：" + level);
                previous = hp;
            }

            previous = 0;
            for (int rings = 0; rings <= 9; rings++)
            {
                int hp = BoneWallRules.ComputeBoneWallHp(30, rings, 1f);
                Assert.True(hp > previous, "魂环成长必须严格单调：" + rings);
                previous = hp;
            }

            previous = 0;
            for (int year = 1; year <= 4; year++)
            {
                int hp = BoneWallRules.ComputeBoneWallHp(30, 3, year);
                Assert.True(hp > previous, "年份成长必须严格单调：" + year);
                previous = hp;
            }
        }

        [Fact]
        public void BoneWall_Hp_NeverDropsToZeroEvenForGarbageInput()
        {
            Assert.True(BoneWallRules.ComputeBoneWallHp(-50, -9, -3f) > 0);
            Assert.True(BoneWallRules.ComputeBoneWallHp(0, 0, float.NaN) > 0);
            Assert.True(BoneWallRules.ComputeBoneWallHp(int.MaxValue, int.MaxValue, 999f) > 0);
            Assert.True(BoneWallRules.ComputeBoneWallHp(int.MaxValue, int.MaxValue, 999f) <= BoneWallRules.MaxBoneWallHp);
        }

        // ============================================================================================
        // 2. 生命链接（ally_damage_share）：分摊比例钳在 (0, 0.75]，单人/无队友时降级为自身减伤 + 等额护盾
        // ============================================================================================

        [Theory]
        [InlineData(0.5f, 0.5f)]
        [InlineData(0.75f, 0.75f)]
        [InlineData(0.9f, 0.75f)]       // 超过 75% → 压到上限
        [InlineData(0f, 0.35f)]         // 0 表示未配置 → 默认 35%
        [InlineData(-2f, 0.35f)]
        public void AllyShare_ShareRatio_IsClampedIntoOpenZeroToSeventyFivePercent(float input, float expected)
        {
            Assert.Equal(expected, AllyDamageShareRules.ClampShareRatio(input), 3);
        }

        [Fact]
        public void AllyShare_ShareRatio_NaNNeverEscapesTheWindow()
        {
            float ratio = AllyDamageShareRules.ClampShareRatio(float.NaN);
            Assert.True(ratio > 0f && ratio <= AllyDamageShareRules.MaxShareRatio);
        }

        [Fact]
        public void AllyShare_Eligibility_RequiresNonPvpLivingAllyInsideRadius()
        {
            // 双方都关 PvP、活着、在 15m 内 → 合格
            Assert.True(AllyDamageShareRules.IsEligibleAlly(false, false, false, 12f, 15f));
            // 任一方开 PvP → 不合格（CoopRules.AreFriendly 口径）
            Assert.False(AllyDamageShareRules.IsEligibleAlly(true, false, false, 5f, 15f));
            Assert.False(AllyDamageShareRules.IsEligibleAlly(false, true, false, 5f, 15f));
            // 队友已阵亡 → 不合格
            Assert.False(AllyDamageShareRules.IsEligibleAlly(false, false, true, 5f, 15f));
            // 超出半径 → 不合格
            Assert.False(AllyDamageShareRules.IsEligibleAlly(false, false, false, 16f, 15f));
            // 半径未配置 → 用默认 15m
            Assert.True(AllyDamageShareRules.IsEligibleAlly(false, false, false, 14f, 0f));
            // 距离非法 → 不合格
            Assert.False(AllyDamageShareRules.IsEligibleAlly(false, false, false, float.NaN, 15f));
        }

        [Fact]
        public void AllyShare_WithFriendlyAllies_PlansRealSharing()
        {
            AllySharePlan plan = AllyDamageShareRules.EvaluateCastMode(true, 0.4f, 12f, 200f);

            Assert.Equal(AllyShareMode.ShareWithAlly, plan.Mode);
            Assert.False(plan.IsDegraded);
            Assert.Equal(0.4f, plan.ShareRatio, 3);
            Assert.Equal(12f, plan.DurationSeconds, 3);
            Assert.Equal(0f, plan.SelfShieldHp, 3);
            Assert.Equal(0f, plan.SelfDamageReductionPct, 3);
        }

        [Fact]
        public void AllyShare_WithoutAllies_DegradesToSelfReductionAndEqualShield()
        {
            // 单人：40% 分摊比例 → 自身 40% 减伤 + 40% × 最大生命 的护盾，保证技能槽不浪费
            AllySharePlan plan = AllyDamageShareRules.EvaluateCastMode(false, 0.4f, 12f, 200f);

            Assert.Equal(AllyShareMode.SelfGuard, plan.Mode);
            Assert.True(plan.IsDegraded);
            Assert.Equal(40f, plan.SelfDamageReductionPct, 3);
            Assert.Equal(80f, plan.SelfShieldHp, 3);
            Assert.Equal(12f, plan.DurationSeconds, 3);
        }

        [Fact]
        public void AllyShare_NoAlliesAndIllegalInputs_StillNeverProduceNaN()
        {
            AllySharePlan plan = AllyDamageShareRules.EvaluateCastMode(false, 0.4f, 10f, float.NaN);
            Assert.Equal(0f, plan.SelfShieldHp, 3);
            Assert.False(float.IsNaN(plan.SelfShieldHp));

            // 未配置分摊比例 → 默认 35% 降级
            AllySharePlan fallback = AllyDamageShareRules.EvaluateCastMode(false, 0f, 10f, 100f);
            Assert.Equal(35f, fallback.SelfDamageReductionPct, 3);
            Assert.Equal(35f, fallback.SelfShieldHp, 3);
        }

        [Theory]
        [InlineData(0f)]
        [InlineData(-4f)]
        [InlineData(float.NaN)]
        public void AllyShare_ZeroOrIllegalDuration_PlansNothing(float duration)
        {
            AllySharePlan plan = AllyDamageShareRules.EvaluateCastMode(true, 0.4f, duration, 200f);
            Assert.Equal(AllyShareMode.None, plan.Mode);
            Assert.False(plan.IsDegraded);
        }

        [Fact]
        public void AllyShare_SplitIncomingDamage_HandsSharePartToTheCaster()
        {
            // 队友受到 100 伤、比例 50% → 队友实受 50，分摊者代受 50
            DamageShareSplit split = AllyDamageShareRules.SplitIncomingDamage(100f, 0.5f, 0);

            Assert.True(split.Redirected);
            Assert.Equal(50f, split.VictimDamage, 3);
            Assert.Equal(50f, split.SharedDamage, 3);
            Assert.Equal(1, split.NextDepth);
        }

        [Fact]
        public void AllyShare_SplitIncomingDamage_RatioIsClampedToTheSameWindow()
        {
            // 配置 90% → 按 75% 结算：队友 25 / 分摊者 75
            DamageShareSplit split = AllyDamageShareRules.SplitIncomingDamage(100f, 0.9f, 0);
            Assert.Equal(25f, split.VictimDamage, 3);
            Assert.Equal(75f, split.SharedDamage, 3);
        }

        [Fact]
        public void AllyShare_RecursionGuard_StopsAfterOneRedirect()
        {
            // A 保护 B、B 又保护 A 时，深度 1 之后绝不再转，避免无限互相分摊
            DamageShareSplit nested = AllyDamageShareRules.SplitIncomingDamage(100f, 0.5f, AllyDamageShareRules.MaxShareDepth);
            Assert.False(nested.Redirected);
            Assert.Equal(100f, nested.VictimDamage, 3);
            Assert.Equal(0f, nested.SharedDamage, 3);
        }

        [Theory]
        [InlineData(0f)]
        [InlineData(-10f)]
        [InlineData(float.NaN)]
        public void AllyShare_SplitIncomingDamage_NoDamageNeverRedirects(float damage)
        {
            DamageShareSplit split = AllyDamageShareRules.SplitIncomingDamage(damage, 0.5f, 0);
            Assert.False(split.Redirected);
            Assert.Equal(0f, split.VictimDamage, 3);
            Assert.Equal(0f, split.SharedDamage, 3);
        }

        // ============================================================================================
        // 3. 死志护印（death_ward_seal）：10 秒护印、仅免疫一次致命伤、保底 1 血 + 反爆标记
        // ============================================================================================

        [Fact]
        public void DeathWard_Constants_MatchTicketSpec()
        {
            Assert.Equal(10f, DeathWardRules.DefaultDurationSeconds);
            Assert.Equal(1, DeathWardRules.DefaultCharges);
            Assert.Equal(1f, DeathWardRules.MinGuaranteedHp);
        }

        [Fact]
        public void DeathWard_WithoutCharge_TakesFullDamageAndNeverExplodes()
        {
            DeathWardOutcome outcome = DeathWardRules.TryTriggerLethalSave(false, 100f, 150f);

            Assert.False(outcome.Triggered);
            Assert.False(outcome.ConsumedCharge);
            Assert.False(outcome.TriggerCounterExplosion);
            Assert.Equal(150f, outcome.AppliedDamage, 3);
            Assert.Equal(0f, outcome.RemainingHp, 3);
        }

        [Fact]
        public void DeathWard_WithCharge_LethalHit_ConsumesChargeAndStopsAtOneHp()
        {
            // 100 血吃 150 点致命伤：护印只让「低于 1 血的部分」消失，结果恰好 1 血
            DeathWardOutcome outcome = DeathWardRules.TryTriggerLethalSave(true, 100f, 150f);

            Assert.True(outcome.Triggered);
            Assert.True(outcome.ConsumedCharge);
            Assert.True(outcome.TriggerCounterExplosion);
            Assert.Equal(99f, outcome.AppliedDamage, 3);
            Assert.Equal(51f, outcome.AbsorbedDamage, 3);
            Assert.Equal(1f, outcome.RemainingHp, 3);
        }

        [Fact]
        public void DeathWard_ExactlyLethalDamage_StillTriggersAtOneHp()
        {
            DeathWardOutcome outcome = DeathWardRules.TryTriggerLethalSave(true, 100f, 100f);

            Assert.True(outcome.Triggered);
            Assert.True(outcome.ConsumedCharge);
            Assert.Equal(99f, outcome.AppliedDamage, 3);
            Assert.Equal(1f, outcome.AbsorbedDamage, 3);
            Assert.Equal(1f, outcome.RemainingHp, 3);
        }

        [Fact]
        public void DeathWard_NonLethalHit_KeepsTheChargeAndDoesNotExplode()
        {
            DeathWardOutcome outcome = DeathWardRules.TryTriggerLethalSave(true, 100f, 60f);

            Assert.False(outcome.Triggered);
            Assert.False(outcome.ConsumedCharge);
            Assert.False(outcome.TriggerCounterExplosion);
            Assert.Equal(60f, outcome.AppliedDamage, 3);
            Assert.Equal(40f, outcome.RemainingHp, 3);
        }

        [Fact]
        public void DeathWard_BelowOneHp_IsRaisedToTheGuaranteedFloor()
        {
            // 已经只剩 0.4 血时被致命伤命中：结果血量仍不低于 1，且不再多扣
            DeathWardOutcome outcome = DeathWardRules.TryTriggerLethalSave(true, 0.4f, 50f);

            Assert.True(outcome.Triggered);
            Assert.Equal(0f, outcome.AppliedDamage, 3);
            Assert.Equal(50f, outcome.AbsorbedDamage, 3);
            Assert.Equal(1f, outcome.RemainingHp, 3);
        }

        [Fact]
        public void DeathWard_AlreadyDead_FullHpOrNoDamage_NeverTriggers()
        {
            // 已阵亡：护印不白给
            DeathWardOutcome dead = DeathWardRules.TryTriggerLethalSave(true, 0f, 50f);
            Assert.False(dead.Triggered);
            Assert.False(dead.ConsumedCharge);
            Assert.Equal(0f, dead.RemainingHp, 3);

            // 零伤害 / 非法伤害：不触发
            Assert.False(DeathWardRules.TryTriggerLethalSave(true, 10f, 0f).Triggered);
            Assert.False(DeathWardRules.TryTriggerLethalSave(true, 10f, float.NaN).Triggered);
            Assert.False(DeathWardRules.TryTriggerLethalSave(true, float.NaN, 50f).Triggered);
        }

        [Theory]
        [InlineData(true, 100f, 150f, true)]
        [InlineData(true, 100f, 100f, true)]
        [InlineData(true, 100f, 99f, false)]
        [InlineData(false, 100f, 150f, false)]
        public void DeathWard_ShouldTrigger_MatchesTheLethalBoundary(bool hasCharge, float hp, float damage, bool expected)
        {
            Assert.Equal(expected, DeathWardRules.ShouldTrigger(hasCharge, hp, damage));
        }

        [Fact]
        public void DeathWard_StatusRequest_IsAOneChargeTenSecondWard()
        {
            StatusRequest request = DeathWardRules.CreateWardStatusRequest("skill:W01:死志护印:ward", "死志护印", "死志护印");

            Assert.Equal("skill:W01:死志护印:ward", request.SourceKey);
            Assert.Equal("死志护印", request.DisplayName);
            Assert.Equal(StatusStat.DeathWard, request.Stat);
            Assert.Equal(1f, request.Value, 3);
            Assert.Equal(10f, request.Duration, 3);
            Assert.Equal(1, request.Charges);
        }

        [Fact]
        public void DeathWard_StatusLedgerChannel_ConsumesExactlyOneCharge()
        {
            // 新增的 StatusStat.DeathWard 必须是真实可用的账本通道：挂上→可用→核销一次→不再可用
            var ledger = new StatusLedger();
            ledger.Apply(DeathWardRules.CreateWardStatusRequest("skill:W01:死志护印:ward", "死志护印", "死志护印"), 100f);

            Assert.True(ledger.HasActiveCharge(StatusStat.DeathWard, 100f));
            ledger.ConsumeCharge(StatusStat.DeathWard, 100f);
            Assert.False(ledger.HasActiveCharge(StatusStat.DeathWard, 100f));

            // 护印到期后也不可用
            var expired = new StatusLedger();
            expired.Apply(DeathWardRules.CreateWardStatusRequest("skill:W01:死志护印:ward", "死志护印", "死志护印"), 100f);
            Assert.False(expired.HasActiveCharge(StatusStat.DeathWard, 111f));
        }

        [Fact]
        public void DeathWard_IsWiredIntoTheBuffVocabulary()
        {
            // 新增 StatusStat 必须同时进入 `apply_buff:stat=` 词表，否则表格写不出来
            Assert.Equal("death_ward", SkillBuffVocabulary.ToWire(StatusStat.DeathWard));

            StatusStat parsed;
            Assert.True(SkillBuffVocabulary.TryParse("death_ward", out parsed));
            Assert.Equal(StatusStat.DeathWard, parsed);
        }

        // ============================================================================================
        // 4. 安全位移（special_traversal）：四类模式的解析与物理安全边界
        // ============================================================================================

        [Theory]
        [InlineData("sky_dive", SpecialTraversalMode.SkyDive)]
        [InlineData("SkyDive", SpecialTraversalMode.SkyDive)]
        [InlineData("shadow_dash", SpecialTraversalMode.ShadowDash)]
        [InlineData("shadow-dash", SpecialTraversalMode.ShadowDash)]
        [InlineData("spider_sprint", SpecialTraversalMode.SpiderSprint)]
        [InlineData(" burrow_ambush ", SpecialTraversalMode.BurrowAmbush)]
        public void Traversal_ModeParsing_AcceptsSnakeCaseAndEnumNames(string raw, SpecialTraversalMode expected)
        {
            SpecialTraversalMode mode;
            Assert.True(TraversalRules.TryParseMode(raw, out mode));
            Assert.Equal(expected, mode);
        }

        [Theory]
        [InlineData("")]
        [InlineData("teleport")]
        [InlineData("special_traversal")]
        public void Traversal_ModeParsing_RejectsUnknownValues(string raw)
        {
            SpecialTraversalMode mode;
            Assert.False(TraversalRules.TryParseMode(raw, out mode));
        }

        [Fact]
        public void Traversal_WireNames_CoverEveryMode()
        {
            // M8-08 b 片：枚举扩到 9 态（跳跃/冲撞/换位/拉拽/传送门），词表必须与枚举严格一一对应
            Assert.Equal(Enum.GetValues(typeof(SpecialTraversalMode)).Length, TraversalRules.ModeWireNames.Count);
            foreach (SpecialTraversalMode mode in Enum.GetValues(typeof(SpecialTraversalMode)))
            {
                string wire = TraversalRules.ToWire(mode);
                SpecialTraversalMode parsed;
                Assert.True(TraversalRules.TryParseMode(wire, out parsed), "线序列名无反向解析：" + wire);
                Assert.Equal(mode, parsed);
                Assert.Contains(wire, TraversalRules.ModeWireNames);
            }
            Assert.Equal("sky_dive", TraversalRules.ToWire(SpecialTraversalMode.SkyDive));
        }

        [Fact]
        public void Traversal_SkyDive_ScalesAirTimeFallSpeedAndSlamRadius()
        {
            SkyDivePlan low = TraversalRules.ComputeSkyDive(0, 0);
            SkyDivePlan high = TraversalRules.ComputeSkyDive(80, 9);

            Assert.True(low.LaunchHeightMeters >= 6f && low.LaunchHeightMeters <= 16f);
            Assert.True(high.LaunchHeightMeters > low.LaunchHeightMeters);
            Assert.True(low.FallSpeedMetersPerSecond >= 1.5f && low.FallSpeedMetersPerSecond <= 3.5f);
            Assert.True(high.FallSpeedMetersPerSecond < low.FallSpeedMetersPerSecond); // 越高环越緩降
            Assert.True(low.SlamRadiusMeters >= 3f && low.SlamRadiusMeters <= 7f);
            Assert.True(high.SlamRadiusMeters > low.SlamRadiusMeters);
        }

        [Fact]
        public void Traversal_SpiderSprint_MoveSpeedBonusAndStaminaSavingAreClamped()
        {
            SpiderSprintPlan low = TraversalRules.ComputeSpiderSprint(0, 0);
            SpiderSprintPlan high = TraversalRules.ComputeSpiderSprint(120, 12);

            Assert.True(low.MoveSpeedBonusPct >= 20f && low.MoveSpeedBonusPct <= 60f);
            Assert.True(high.MoveSpeedBonusPct >= low.MoveSpeedBonusPct);
            Assert.True(high.MoveSpeedBonusPct <= 60f);
            Assert.True(low.StaminaCostReductionPct >= 15f && low.StaminaCostReductionPct <= 50f);
            Assert.True(high.StaminaCostReductionPct <= 50f);
            Assert.True(high.StaminaCostReductionPct >= low.StaminaCostReductionPct);
        }

        [Fact]
        public void Traversal_BurrowAmbush_ThreatDropAndBreakoutRadiusAreClamped()
        {
            BurrowAmbushPlan low = TraversalRules.ComputeBurrowAmbush(0, 0);
            BurrowAmbushPlan high = TraversalRules.ComputeBurrowAmbush(120, 12);

            Assert.True(low.ThreatDropSeconds >= 3f && low.ThreatDropSeconds <= 8f);
            Assert.True(high.ThreatDropSeconds >= low.ThreatDropSeconds);
            Assert.True(high.ThreatDropSeconds <= 8f);
            Assert.True(low.BreakoutKnockbackRadiusMeters >= 3f && low.BreakoutKnockbackRadiusMeters <= 6f);
            Assert.True(high.BreakoutKnockbackRadiusMeters >= low.BreakoutKnockbackRadiusMeters);
            Assert.True(high.BreakoutKnockbackRadiusMeters <= 6f);
        }

        [Fact]
        public void Traversal_ResolveTravel_NoObstacleGoesTheFullDistance()
        {
            TraversalPlan plan = TraversalRules.ResolveTravel(
                SpecialTraversalMode.ShadowDash,
                new DdVec3(0f, 0f, 0f),
                new DdVec3(0f, 0f, 1f),
                10f,
                0.4f,
                (origin, direction, maxDistance) => float.PositiveInfinity);

            Assert.Equal(10f, plan.TravelDistance, 3);
            Assert.Equal(10f, plan.Destination.Z, 3);
            Assert.False(plan.StoppedByWall);
            Assert.True(plan.PassesThroughMonsters);
        }

        [Fact]
        public void Traversal_ResolveTravel_WallTruncatesTheDashWithCapsuleBuffer()
        {
            // 5m 处有墙，胶囊半径 0.4 + 安全余量 0.2 → 只能走到 4.4m
            TraversalPlan plan = TraversalRules.ResolveTravel(
                SpecialTraversalMode.ShadowDash,
                new DdVec3(0f, 0f, 0f),
                new DdVec3(1f, 0f, 0f),
                20f,
                0.4f,
                (origin, direction, maxDistance) => 5f);

            Assert.True(plan.StoppedByWall);
            Assert.Equal(4.4f, plan.TravelDistance, 3);
            Assert.Equal(4.4f, plan.Destination.X, 3);
        }

        [Fact]
        public void Traversal_ResolveTravel_WallCloserThanCapsule_StaysInPlace()
        {
            TraversalPlan plan = TraversalRules.ResolveTravel(
                SpecialTraversalMode.SkyDive,
                new DdVec3(3f, 1f, 4f),
                new DdVec3(0f, 0f, -1f),
                12f,
                0.5f,
                (origin, direction, maxDistance) => 0.3f);

            Assert.True(plan.StoppedByWall);
            Assert.Equal(0f, plan.TravelDistance, 3);
            Assert.Equal(3f, plan.Destination.X, 3);
            Assert.Equal(4f, plan.Destination.Z, 3);
        }

        [Fact]
        public void Traversal_ResolveTravel_NaNProbeIsTreatedAsBlocked()
        {
            // 探针异常时宁可不动，也不能穿墙
            TraversalPlan plan = TraversalRules.ResolveTravel(
                SpecialTraversalMode.BurrowAmbush,
                new DdVec3(0f, 0f, 0f),
                new DdVec3(0f, 0f, 1f),
                8f,
                0.4f,
                (origin, direction, maxDistance) => float.NaN);

            Assert.True(plan.StoppedByWall);
            Assert.Equal(0f, plan.TravelDistance, 3);
        }

        [Fact]
        public void Traversal_ResolveTravel_NormalizesDiagonalDirectionAndGuardsIllegalMaxDistance()
        {
            TraversalPlan diagonal = TraversalRules.ResolveTravel(
                SpecialTraversalMode.SpiderSprint,
                new DdVec3(0f, 0f, 0f),
                new DdVec3(1f, 0f, 1f),
                10f,
                0.4f,
                null);
            Assert.Equal(10f, diagonal.TravelDistance, 3);
            Assert.Equal(7.0711f, diagonal.Destination.X, 3);
            Assert.Equal(7.0711f, diagonal.Destination.Z, 3);

            // 非法最大距离 → 回落默认 12m
            Assert.Equal(TraversalRules.DefaultMaxDistanceMeters, TraversalRules.ResolveMaxDistance(0f), 3);
            Assert.Equal(TraversalRules.DefaultMaxDistanceMeters, TraversalRules.ResolveMaxDistance(float.NaN), 3);
        }

        // ============================================================================================
        // 5. 世界工具与武器齐射（valheim_world_hook）：W15 矿脉加产 / W16 维修护盾 / W17 催熟增产
        // ============================================================================================

        [Theory]
        [InlineData("MineRock_Copper")]
        [InlineData("MineRock_Tin")]
        [InlineData("MineRock_Iron")]
        [InlineData("MineRock_Obsidian")]
        [InlineData("MineRock_Stone")]
        [InlineData("MineRock_Meteorite")]
        [InlineData("MineRock")]
        [InlineData("minerock_iron")]
        public void WorldHook_OreWhitelist_AcceptsEveryOreNodePrefab(string prefab)
        {
            Assert.True(WorldHookRules.IsOreNodePrefab(prefab), "矿石节点白名单漏了：" + prefab);
        }

        [Theory]
        [InlineData("Rock_7")]
        [InlineData("Rock")]
        [InlineData("Tree")]
        [InlineData("Pickable_Stone")]
        [InlineData("Destructible")]
        [InlineData("MineRock_Silver")]   // 非真实 prefab，绝不凭猜测放行
        [InlineData("")]
        [InlineData(null)]
        public void WorldHook_OreWhitelist_RejectsEverythingElse(string prefab)
        {
            Assert.False(WorldHookRules.IsOreNodePrefab(prefab));
        }

        [Fact]
        public void WorldHook_OreYieldMultiplier_IsBoundedAndGrowsWithLevelAndRings()
        {
            Assert.Equal(1f, WorldHookRules.ComputeOreYieldMultiplier(0, 0), 3);

            float previous = 0f;
            for (int level = 0; level <= 100; level += 10)
            {
                float multiplier = WorldHookRules.ComputeOreYieldMultiplier(level, 0);
                Assert.True(multiplier >= previous);
                Assert.True(multiplier >= 1f && multiplier <= WorldHookRules.MaxOreYieldMultiplier);
                previous = multiplier;
            }
            Assert.Equal(WorldHookRules.MaxOreYieldMultiplier, WorldHookRules.ComputeOreYieldMultiplier(9999, 99), 3);
        }

        [Fact]
        public void WorldHook_ExtraOreCount_OnlyPaysOutOnWhitelistedNodes()
        {
            // 非白名单：一俦额外产出也不给
            Assert.Equal(0, WorldHookRules.ComputeExtraOreCount("Tree", 10, 100, 9));
            Assert.Equal(0, WorldHookRules.ComputeExtraOreCount(null, 10, 100, 9));

            // 白名单但 0 级 0 环：倍率 1 → 无额外产出
            Assert.Equal(0, WorldHookRules.ComputeExtraOreCount("MineRock_Copper", 10, 0, 0));

            // 满级满环：额外产出夹到单节点上限
            int extra = WorldHookRules.ComputeExtraOreCount("MineRock_Copper", 10, 100, 9);
            Assert.True(extra > 0);
            Assert.True(extra <= WorldHookRules.MaxExtraOrePerNode);

            // 基础产量为 0 / 负数 → 不给
            Assert.Equal(0, WorldHookRules.ComputeExtraOreCount("MineRock_Iron", 0, 100, 9));
            Assert.Equal(0, WorldHookRules.ComputeExtraOreCount("MineRock_Iron", -3, 100, 9));
        }

        [Fact]
        public void WorldHook_W16_RepairRadiusAndEngineerShield()
        {
            // 15m 维修半径是工单硬指标
            Assert.Equal(15f, WorldHookRules.RepairRadiusMeters);
            Assert.Equal(15f, WorldHookRules.ResolveRepairRadius(0f), 3);
            Assert.Equal(15f, WorldHookRules.ResolveRepairRadius(float.NaN), 3);
            Assert.Equal(25f, WorldHookRules.ResolveRepairRadius(25f), 3);
            Assert.Equal(WorldHookRules.MaxConfigurableRepairRadius, WorldHookRules.ResolveRepairRadius(999f), 3);

            // 工程护盾：max(10, 10% 最大生命)，带硬上限防暴盾
            Assert.Equal(10f, WorldHookRules.ComputeEngineerShieldHp(80f), 3);
            Assert.Equal(20f, WorldHookRules.ComputeEngineerShieldHp(200f), 3);
            Assert.Equal(10f, WorldHookRules.ComputeEngineerShieldHp(float.NaN), 3);
            Assert.Equal(10f, WorldHookRules.ComputeEngineerShieldHp(-5f), 3);
            Assert.Equal(WorldHookRules.MaxEngineerShieldHp, WorldHookRules.ComputeEngineerShieldHp(999999f), 3);
        }

        [Fact]
        public void WorldHook_NoHandlerMayBypassMaterialOrWorkbenchGates()
        {
            // 工单红线（D 波 S2 订正措辞）：铁律的适用范围 = **世界钩子族**——任何世界钩子都不得绕过
            // 金属/矿物与工作台/锻造台门槛。仍然逐枚举断言（不断言面），因为「不得借 WorldHookGate 绕门槛」
            // 对该枚举里的每一个值都成立；D1 的免台制作落在不查询本 gate 的 craft_workshop 族，
            // 它自己的三条边界由 CraftWorkshopLockTests L15-L17 管（不放宽 DLC / 材料 / 建造）。
            foreach (SkillSpecialHandler handler in Enum.GetValues(typeof(SkillSpecialHandler)))
            {
                WorldHookGate gate = WorldHookRules.GateOf(handler);
                Assert.False(gate.BypassesMaterialGate, "世界钩子不得借 WorldHookGate 绕过材料门槛：" + handler);
                Assert.False(gate.BypassesWorkbenchGate, "世界钩子不得借 WorldHookGate 绕过工作台门槛：" + handler);
            }

            // 省材只能动普通木石（复用 W16 已有白名单），金属一律原封不动
            Assert.True(WorldHookRules.CanDiscountMaterial("Wood"));
            Assert.True(WorldHookRules.CanDiscountMaterial("Stone"));
            Assert.False(WorldHookRules.CanDiscountMaterial("Iron"));
            Assert.False(WorldHookRules.CanDiscountMaterial("Copper"));
        }

        [Fact]
        public void WorldHookBuildGates_MatchVanillaHaveRequirementsSemantics()
        {
            // 无需工作台 / 无 DLC 要求：一律放行（材料折算与门槛不冲突）
            Assert.True(WorldHookBuildGateRules.VanillaBuildGatesPassed(false, false, false, false, false));

            // 需工作台且范围内有站：放行
            Assert.True(WorldHookBuildGateRules.VanillaBuildGatesPassed(true, true, false, false, false));

            // 需工作台、范围内无站、未开 NoWorkbench：拦截（W16 省材不得跳过原版工作台门槛）
            Assert.False(WorldHookBuildGateRules.VanillaBuildGatesPassed(true, false, false, false, false));

            // 需工作台、范围内无站、但开了 NoWorkbench 全局钥匙：放行（与原版口径一致）
            Assert.True(WorldHookBuildGateRules.VanillaBuildGatesPassed(true, false, true, false, false));

            // 需 DLC 且已安装：放行
            Assert.True(WorldHookBuildGateRules.VanillaBuildGatesPassed(false, false, false, true, true));

            // 需 DLC 且未安装（含 DLCMan.instance == null 的保守口径）：拦截
            Assert.False(WorldHookBuildGateRules.VanillaBuildGatesPassed(false, false, false, true, false));

            // 双门槛同时满足：放行；任一门槛不过：拦截
            Assert.True(WorldHookBuildGateRules.VanillaBuildGatesPassed(true, true, false, true, true));
            Assert.False(WorldHookBuildGateRules.VanillaBuildGatesPassed(true, false, false, true, true));
            Assert.False(WorldHookBuildGateRules.VanillaBuildGatesPassed(true, true, false, true, false));
        }

        [Fact]
        public void WorldHook_W17_GrowAccelerationIsBounded()
        {
            Assert.Equal(1f, WorldHookRules.ComputeGrowAcceleration(0, 0), 3);

            float previous = 0f;
            for (int rings = 0; rings <= 9; rings++)
            {
                float accel = WorldHookRules.ComputeGrowAcceleration(50, rings);
                Assert.True(accel >= previous);
                Assert.True(accel >= 1f && accel <= WorldHookRules.MaxGrowAcceleration);
                previous = accel;
            }
            Assert.Equal(WorldHookRules.MaxGrowAcceleration, WorldHookRules.ComputeGrowAcceleration(9999, 99), 3);
        }

        [Fact]
        public void WorldHook_W17_ExtraSeedCountIsCapped()
        {
            Assert.Equal(0, WorldHookRules.ComputeExtraSeedCount(0, 100, 9));
            Assert.Equal(0, WorldHookRules.ComputeExtraSeedCount(-2, 100, 9));

            int extra = WorldHookRules.ComputeExtraSeedCount(10, 100, 9);
            Assert.True(extra > 0);
            Assert.True(extra <= WorldHookRules.MaxExtraSeedPerHarvest);

            // 更多基础种子不会被无限放大
            Assert.True(WorldHookRules.ComputeExtraSeedCount(1000, 100, 9) <= WorldHookRules.MaxExtraSeedPerHarvest);
        }

        // ============================================================================================
        // 6. W01 万剑归宗齐射（orbit_weapon_volley）：发数钳制 + 音效键优先取 skill_id
        // ============================================================================================

        [Theory]
        [InlineData(0, 1)]
        [InlineData(-8, 1)]
        [InlineData(5, 5)]
        [InlineData(12, 12)]
        [InlineData(99, 12)]
        public void OrbitVolley_ClampVolleyCount_StaysInsideTheHardCap(int requested, int expected)
        {
            Assert.Equal(expected, OrbitVolleyRules.ClampVolleyCount(requested));
            Assert.Equal(12, OrbitVolleyRules.MaxVolleyCount);
        }

        [Fact]
        public void OrbitVolley_ComputeVolleyCount_GrowsWithLevelAndRingsUpToTheCap()
        {
            Assert.Equal(4, OrbitVolleyRules.ComputeVolleyCount(0, 0));

            int previous = 0;
            for (int level = 0; level <= 200; level += 20)
            {
                int count = OrbitVolleyRules.ComputeVolleyCount(level, 0);
                Assert.True(count >= previous);
                Assert.True(count >= OrbitVolleyRules.MinVolleyCount && count <= OrbitVolleyRules.MaxVolleyCount);
                previous = count;
            }

            Assert.Equal(OrbitVolleyRules.MaxVolleyCount, OrbitVolleyRules.ComputeVolleyCount(9999, 99));
            Assert.True(OrbitVolleyRules.ComputeVolleyCount(50, 9) >= OrbitVolleyRules.ComputeVolleyCount(50, 0));
        }

        [Fact]
        public void OrbitVolley_SoundKeys_PreferSkillIdThenFallBackToLegacyPairKey()
        {
            // 音效键优先级：skill_id#后缀 → skill_id → wuhunId|skillName#后缀 → wuhunId|skillName
            IReadOnlyList<string> keys = OrbitVolleyRules.ResolveSoundKeys("W01_active_3", "W01", "万剑归宗", "fire");

            Assert.Equal(new[] { "W01_active_3#fire", "W01_active_3", "W01|万剑归宗#fire", "W01|万剑归宗" }, keys);
            Assert.Equal("W01_active_3#fire", OrbitVolleyRules.ResolvePrimarySoundKey("W01_active_3", "W01", "万剑归宗", "fire"));
        }

        [Fact]
        public void OrbitVolley_SoundKeys_MissingSkillId_FallsBackToTheLegacyKeyOnly()
        {
            Assert.Equal(
                new[] { "W01|万剑归宗#fire", "W01|万剑归宗" },
                OrbitVolleyRules.ResolveSoundKeys("", "W01", "万剑归宗", "fire"));
            Assert.Equal(
                new[] { "W01|万剑归宗#fire", "W01|万剑归宗" },
                OrbitVolleyRules.ResolveSoundKeys(null, "W01", "万剑归宗", "fire"));
        }

        [Fact]
        public void OrbitVolley_SoundKeys_WithoutSuffix_NeverEmitAHash()
        {
            Assert.Equal(
                new[] { "W01_active_3", "W01|万剑归宗" },
                OrbitVolleyRules.ResolveSoundKeys("W01_active_3", "W01", "万剑归宗", ""));

            // 带前缀 '#' 与其他写法归一为同一组键
            Assert.Equal(
                OrbitVolleyRules.ResolveSoundKeys("W01_active_3", "W01", "万剑归宗", "fire"),
                OrbitVolleyRules.ResolveSoundKeys("W01_active_3", "W01", "万剑归宗", "#fire"));
        }

        [Fact]
        public void OrbitVolley_SoundKeys_AllEmpty_YieldNoCandidates()
        {
            Assert.Empty(OrbitVolleyRules.ResolveSoundKeys("", "", null, "fire"));
            Assert.Equal("", OrbitVolleyRules.ResolvePrimarySoundKey("", "", "", "fire"));
        }

        [Fact]
        public void OrbitVolley_SoundKeys_NeverEmitDuplicates()
        {
            // skill_id 恰好写成跟旧键一样时也不能重复查两次
            IReadOnlyList<string> keys = OrbitVolleyRules.ResolveSoundKeys("W01|万剑归宗", "W01", "万剑归宗", "");
            Assert.Single(keys);
            Assert.Equal("W01|万剑归宗", keys[0]);
        }

        // ============================================================================================
        // 7. 切片 B 联动：护盾→护印序贯结算 + 6 大特殊钩子 V2 计划编译与 mode= 校验
        // ============================================================================================
        [Fact]
        public void DeathWard_AfterShieldAbsorb_OnlySavesLethalRemainderOnce()
        {
            var ledger = new StatusLedger();
            ledger.Apply(new StatusRequest
            {
                SourceKey = "test:shield",
                DisplayName = "测试黄盾",
                Stat = StatusStat.ShieldHP,
                Value = 50f,
                Duration = 10f
            }, 10f);
            ledger.Apply(DeathWardRules.CreateWardStatusRequest("skill:B10:ward", "死志护印", "死志护印"), 10f);

            float hp = 100f;

            // 第一次受击 80：护盾吃掉 50，剩余 30 非致命 → 不消耗护印
            ShieldAbsorbResult abs1 = ledger.AbsorbWithShield(80f, 11f);
            Assert.Equal(50f, abs1.Absorbed, 3);
            DeathWardOutcome out1 = DeathWardRules.TryTriggerLethalSave(
                ledger.HasActiveCharge(StatusStat.DeathWard, 11f), hp, abs1.RemainingDamage);
            Assert.False(out1.Triggered);
            Assert.False(out1.ConsumedCharge);
            Assert.True(ledger.HasActiveCharge(StatusStat.DeathWard, 11f));
            hp = out1.RemainingHp;
            Assert.Equal(70f, hp, 3);

            // 第二次受击 120：无护盾，120 >= 70 致命 → 消耗 1 次护印、保底 1 血、标记反爆
            ShieldAbsorbResult abs2 = ledger.AbsorbWithShield(120f, 12f);
            DeathWardOutcome out2 = DeathWardRules.TryTriggerLethalSave(
                ledger.HasActiveCharge(StatusStat.DeathWard, 12f), hp, abs2.RemainingDamage);
            Assert.True(out2.Triggered);
            Assert.True(out2.ConsumedCharge);
            Assert.True(out2.TriggerCounterExplosion);
            ledger.ConsumeCharge(StatusStat.DeathWard, 12f);
            hp = out2.RemainingHp;
            Assert.Equal(1f, hp, 3);
            Assert.False(ledger.HasActiveCharge(StatusStat.DeathWard, 12f));

            // 第三次受击 5：护印已核销，无法再免疫
            DeathWardOutcome out3 = DeathWardRules.TryTriggerLethalSave(
                ledger.HasActiveCharge(StatusStat.DeathWard, 13f), hp, 5f);
            Assert.False(out3.Triggered);
            Assert.Equal(0f, out3.RemainingHp, 3);
        }

        [Theory]
        [InlineData("sky_dive", SpecialTraversalMode.SkyDive, "mode=sky_dive;distance=8")]
        [InlineData("shadow_dash", SpecialTraversalMode.ShadowDash, "mode=shadow_dash;distance=12")]
        [InlineData("spider_sprint", SpecialTraversalMode.SpiderSprint, "mode=spider_sprint;distance=6;duration=5")]
        [InlineData("burrow_ambush", SpecialTraversalMode.BurrowAmbush, "mode=burrow_ambush;distance=10")]
        public void SkillPrimitivePlan_CompilesTraversalModeAndSpecialHandlers(string expectedWire, SpecialTraversalMode expectedMode, string deliveryParams)
        {
            string header = string.Join("|", SkillCsvV2Parser.ActiveColumns);
            string row = string.Join("|", new[]
            {
                "T_TRAV", "B09", "1", "敏攻", "测试位移", "描述", "tpl",
                "12", "20", "0", "1.4",
                "enemy_circle_self", "radius=5",
                "dash_move", deliveryParams,
                "damage:scale=1.2", "" // 退役批 R4b：special_handler 已真改清空，不再写退役值
            });

            var errors = new List<string>();
            var rows = SkillCsvV2Parser.ParseActiveCsv(header + "\n" + row + "\n", "test.csv", errors);
            Assert.Empty(errors);
            Assert.Single(rows);

            SkillPrimitivePlan plan;
            string compileErr;
            Assert.True(SkillPrimitivePlan.TryCompile(rows[0], out plan, out compileErr), compileErr);
            // 退役批 R4b：`special_traversal` 钩子已硬退役且墓碑容忍摘空 ⇒ 行里这一格为空（写退役值现在解析硬错）；
            // 位移形态完全由 delivery_params.mode 提供（下面几行仍在逐条钉住）。
            Assert.Equal(SkillSpecialHandler.None, plan.SpecialHandler);
            Assert.True(plan.Delivery.HasTraversalMode);
            Assert.Equal(expectedMode, plan.Delivery.TraversalMode);
            Assert.Equal(expectedWire, TraversalRules.ToWire(plan.Delivery.TraversalMode));

            SpecialTraversalMode resolved;
            Assert.True(TraversalRules.TryResolveMode(plan.Delivery.RawParams, out resolved));
            Assert.Equal(expectedMode, resolved);
        }

        [Fact]
        public void SkillPrimitivePlan_RejectsInvalidTraversalModeValue()
        {
            string header = string.Join("|", SkillCsvV2Parser.ActiveColumns);
            string row = string.Join("|", new[]
            {
                "T_BAD", "B09", "1", "敏攻", "坏位移", "描述", "tpl",
                "12", "20", "0", "1.4",
                "self", "",
                "dash_move", "mode=fly_away;distance=8",
                "damage:scale=1.0", "special_traversal"
            });

            var errors = new List<string>();
            var rows = SkillCsvV2Parser.ParseActiveCsv(header + "\n" + row + "\n", "test.csv", errors);
            Assert.NotEmpty(errors);
            Assert.Empty(rows);
        }
    }
}
