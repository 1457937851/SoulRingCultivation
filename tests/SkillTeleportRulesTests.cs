using System;
using System.Collections.Generic;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// M8-13c（G3 他人传送）· 服务器校验纯函数（<see cref="SkillTeleportRules"/>）与拒绝人话映射。
    /// 宿主几何（Character.InInterior / FindInstance / 扇出路由）离线不可测的部分走源码锁
    /// （见 SkillCoopSyncWiringSourceLockTests）。
    /// </summary>
    public sealed class SkillTeleportRulesTests
    {
        private static SkillPrimitivePlan PlanWithTeleport(float dashDistance)
        {
            var def = new SkillDefV3
            {
                SkillId = "CUST_TEL_RULES",
                WuhunId = "W01",
                Name = "传送校验",
                School = "强攻",
                Targeting = SkillTargeting.AlliesRadius,
                Delivery = SkillDelivery.DashMove,
            };
            def.DeliveryParams["distance"] = dashDistance.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
            def.TargetParams["radius"] = "5";
            var payload = new SkillDefPayloadV3 { Kind = SkillPayloadKind.TeleportTargets };
            payload.Params[SkillDisplacementRules.DestinationModeKey] = "to_caster";
            def.Payloads.Add(payload);
            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillDefV3Downcast.TryCompile(def, out plan, out error), "编译计划失败：" + error);
            return plan;
        }

        private static SkillPrimitivePlan PlanWithoutTeleport(float dashDistance)
        {
            var def = new SkillDefV3
            {
                SkillId = "CUST_TEL_RULES",
                WuhunId = "W01",
                Name = "传送校验",
                School = "强攻",
                Targeting = SkillTargeting.AlliesRadius,
                Delivery = SkillDelivery.DashMove,
            };
            def.DeliveryParams["distance"] = dashDistance.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
            def.TargetParams["radius"] = "5";
            var payload = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage };
            payload.Params["scale"] = "1";
            def.Payloads.Add(payload);
            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillDefV3Downcast.TryCompile(def, out plan, out error), "编译计划失败：" + error);
            return plan;
        }

        /// <summary>
        /// 「王车易位」同形状计划（A08）：<c>dash_move</c> + <c>mode=swap</c> + 护盾/减伤 + 嘲讽，
        /// **没有 <c>teleport_targets</c> 效果块**（内置库 1082 条里该块为 0 条）。
        /// </summary>
        private static SkillPrimitivePlan PlanSwapWithoutTeleport(float dashDistance)
        {
            var def = new SkillDefV3
            {
                SkillId = "CUST_SWAP_RULES",
                WuhunId = "shared",
                Name = "王车易位",
                School = "控制",
                Targeting = SkillTargeting.AlliesRadius,
                Delivery = SkillDelivery.DashMove,
            };
            def.DeliveryParams["mode"] = "swap";
            def.DeliveryParams["distance"] = dashDistance.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
            def.TargetParams["radius"] = "12";
            var buff = new SkillDefPayloadV3 { Kind = SkillPayloadKind.ApplyBuff };
            buff.Params["stat"] = "shield_hp";
            buff.Params["value"] = "80";
            buff.Params["duration"] = "10";
            def.Payloads.Add(buff);
            var taunt = new SkillDefPayloadV3 { Kind = SkillPayloadKind.ApplyDebuff };
            taunt.Params["stat"] = "taunt";
            taunt.Params["value"] = "1";
            taunt.Params["duration"] = "10";
            def.Payloads.Add(taunt);
            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillDefV3Downcast.TryCompile(def, out plan, out error), "编译计划失败：" + error);
            return plan;
        }

        // ============================================================================================
        // ① 定义存在且真有块：取不到一律拒（这里没有旧行为可保）
        // ============================================================================================

        [Fact]
        public void NoPlan_IsRejected_NoDefinition()
        {
            var result = SkillTeleportRules.Evaluate(null, 5f, false, false, true);
            Assert.Equal(SkillTeleportVerdict.Rejected, result.Verdict);
            Assert.Equal(SkillTeleportReasonCode.NoDefinition, result.ReasonCode);
            Assert.False(string.IsNullOrEmpty(result.Reason));
        }

        [Fact]
        public void PlanWithoutTeleportBlock_IsRejected_NoDefinition()
        {
            // 定义存在但没有 teleport_targets 效果块：同样拒（“声明了传送”的判定以定义块为准）
            var plan = PlanWithoutTeleport(10f);
            var result = SkillTeleportRules.Evaluate(plan, 5f, false, false, true);
            Assert.Equal(SkillTeleportVerdict.Rejected, result.Verdict);
            Assert.Equal(SkillTeleportReasonCode.NoDefinition, result.ReasonCode);
        }

        [Fact]
        public void SwapDashPlan_WithoutTeleportBlock_IsAllowed()
        {
            // A08 修复：王车易位是 dash_move + mode=swap（没有 teleport_targets 块），
            // 服务器判定 ① 必须放行（此前会恒判 NoDefinition，联机有友军必被拒）。
            var plan = PlanSwapWithoutTeleport(12f);
            Assert.False(SkillTeleportRules.HasTeleportTargetsBlock(plan));
            Assert.True(SkillTeleportRules.IsSwapDashPlan(plan));
            Assert.True(SkillTeleportRules.AllowsTargetMove(plan));
            var result = SkillTeleportRules.Evaluate(plan, 0f, false, false, true);
            Assert.Equal(SkillTeleportVerdict.Allowed, result.Verdict);
            Assert.Equal(12f, result.AuthorizedMeters);
            Assert.Equal(15f, result.LimitMeters);
        }

        [Fact]
        public void PlainDashMoveWithoutMode_IsStillRejected_NoDefinition()
        {
            // 防放宽反例：普通 dash_move（没有 mode=swap）不是他人传送技能，必须仍判 NoDefinition。
            var plan = PlanWithoutTeleport(10f);
            Assert.False(SkillTeleportRules.IsSwapDashPlan(plan));
            Assert.False(SkillTeleportRules.AllowsTargetMove(plan));
            var result = SkillTeleportRules.Evaluate(plan, 5f, false, false, true);
            Assert.Equal(SkillTeleportVerdict.Rejected, result.Verdict);
            Assert.Equal(SkillTeleportReasonCode.NoDefinition, result.ReasonCode);
        }

        // ============================================================================================
        // ② 距离截断：authorized × 1.25；上限只由服务器定义算（载荷不带上限）
        // ============================================================================================

        [Fact]
        public void DistanceWithinLimit_IsAllowed()
        {
            var plan = PlanWithTeleport(10f);
            var result = SkillTeleportRules.Evaluate(plan, 12.4f, false, false, true);
            Assert.Equal(SkillTeleportVerdict.Allowed, result.Verdict);
            Assert.Equal(10f, result.AuthorizedMeters);
            Assert.Equal(12.5f, result.LimitMeters);
        }

        [Fact]
        public void DistanceBeyondLimit_IsRejected_TooFar()
        {
            var plan = PlanWithTeleport(10f);
            var result = SkillTeleportRules.Evaluate(plan, 12.6f, false, false, true);
            Assert.Equal(SkillTeleportVerdict.Rejected, result.Verdict);
            Assert.Equal(SkillTeleportReasonCode.TooFar, result.ReasonCode);
            Assert.Contains("25%", result.Reason);
        }

        [Fact]
        public void AuthorizedMeters_IsClampedToOneToForty()
        {
            // authorized = ResolveMaxDistance(dash_distance)（1..40 收口）：60 → 40；0.5 → 1。
            // 注：负值在编译层就被 dash_move 的 distance 值域拒收（要求 &gt;0），Evaluate 的负值分支只是防御性回落。
            var huge = PlanWithTeleport(60f);
            Assert.Equal(40f, SkillTeleportRules.Evaluate(huge, 10f, false, false, true).AuthorizedMeters);

            var tiny = PlanWithTeleport(0.5f);
            Assert.Equal(1f, SkillTeleportRules.Evaluate(tiny, 10f, false, false, true).AuthorizedMeters);
        }

        [Fact]
        public void Limit_ComesOnlyFromServerDefinition_NeverFromPayload()
        {
            // 「载荷自带上限也会被忽略」：Evaluate 根本没有上限入参——同一报告距离，
            // 定义 A（10m）拒、定义 B（40m）放 ⇒ 上限只能来自服务器定义
            var small = PlanWithTeleport(10f);
            var large = PlanWithTeleport(40f);
            float reported = 14f;   // > 10×1.25=12.5，< 40×1.25=50
            Assert.Equal(SkillTeleportVerdict.Rejected,
                SkillTeleportRules.Evaluate(small, reported, false, false, true).Verdict);
            Assert.Equal(SkillTeleportVerdict.Allowed,
                SkillTeleportRules.Evaluate(large, reported, false, false, true).Verdict);
        }

        [Fact]
        public void NonFiniteReportedDistance_IsTreatedAsZero()
        {
            var plan = PlanWithTeleport(10f);
            var nan = SkillTeleportRules.Evaluate(plan, float.NaN, false, false, true);
            Assert.Equal(0f, nan.TargetDistanceMeters);
            Assert.Equal(SkillTeleportVerdict.Allowed, nan.Verdict);   // 0 距离不超限；其余门不触 ⇒ 放行
        }

        // ============================================================================================
        // ③ 跨域
        // ============================================================================================

        [Fact]
        public void DomainCrossing_IsRejected()
        {
            var plan = PlanWithTeleport(10f);
            var result = SkillTeleportRules.Evaluate(plan, 5f, false, true, true);
            Assert.Equal(SkillTeleportVerdict.Rejected, result.Verdict);
            Assert.Equal(SkillTeleportReasonCode.DomainCrossing, result.ReasonCode);
            Assert.True(result.DomainCrossing);
        }

        [Fact]
        public void SameDomain_IsAllowed()
        {
            var plan = PlanWithTeleport(10f);
            var result = SkillTeleportRules.Evaluate(plan, 5f, true, true, true);
            Assert.Equal(SkillTeleportVerdict.Allowed, result.Verdict);
            Assert.False(result.DomainCrossing);
        }

        // ============================================================================================
        // ④ 目标归属：不可解析 / 不在 targeting 过滤可见集合内 ⇒ 拒
        // ============================================================================================

        [Fact]
        public void TargetNotVisible_IsRejected_BadTarget()
        {
            var plan = PlanWithTeleport(10f);
            var result = SkillTeleportRules.Evaluate(plan, 5f, false, false, false);
            Assert.Equal(SkillTeleportVerdict.Rejected, result.Verdict);
            Assert.Equal(SkillTeleportReasonCode.BadTarget, result.ReasonCode);
        }

        [Fact]
        public void Result_FieldsAreComplete()
        {
            var plan = PlanWithTeleport(8f);
            var result = SkillTeleportRules.Evaluate(plan, 11f, false, false, true);   // > 8×1.25=10
            Assert.Equal(SkillTeleportVerdict.Rejected, result.Verdict);
            Assert.Equal(8f, result.AuthorizedMeters);
            Assert.Equal(10f, result.LimitMeters);
            Assert.Equal(11f, result.TargetDistanceMeters);
            Assert.Equal(SkillTeleportReasonCode.TooFar, result.ReasonCode);
            Assert.False(string.IsNullOrEmpty(result.Reason));
        }

        // ============================================================================================
        // 拒绝人话映射（失败路径：拒绝原因 → 人话）
        // ============================================================================================

        [Fact]
        public void DescribeReason_MapsEveryCodeToChinese()
        {
            Assert.Equal("服务器查不到该技能定义", SkillTeleportRules.DescribeReason((int)SkillTeleportReasonCode.NoDefinition, null));
            Assert.Equal("传送距离超出授权上限", SkillTeleportRules.DescribeReason((int)SkillTeleportReasonCode.TooFar, null));
            Assert.Equal("落点跨越地牢/室内边界", SkillTeleportRules.DescribeReason((int)SkillTeleportReasonCode.DomainCrossing, null));
            Assert.Equal("目标不在该技能的可作用范围内", SkillTeleportRules.DescribeReason((int)SkillTeleportReasonCode.BadTarget, null));
            // mp-client-restrict-relax（R5）：新增 RateLimited 码→人话
            Assert.Equal("传送请求过于频繁，请稍后再试", SkillTeleportRules.DescribeReason((int)SkillTeleportReasonCode.RateLimited, null));
        }

        [Fact]
        public void DescribeReason_AppendsDetail_AndUnknownCodeFallsBack()
        {
            Assert.Equal("传送距离超出授权上限：实测 14.2m，授权上限 10.0m",
                SkillTeleportRules.DescribeReason((int)SkillTeleportReasonCode.TooFar, "实测 14.2m，授权上限 10.0m"));
            Assert.Equal("服务器拒绝了这次位移", SkillTeleportRules.DescribeReason(999, null));
        }

        [Fact]
        public void ComposeMetersDetail_IsInvariantCulture()
        {
            var plan = PlanWithTeleport(10f);
            var result = SkillTeleportRules.Evaluate(plan, 12.6f, false, false, true);
            string detail = SkillTeleportRules.ComposeMetersDetail(result);
            Assert.Equal("实测 12.6m，授权上限 12.5m", detail);
        }

        // ============================================================================================
        // 常量：单包目标数硬上限（防扇出风暴；玩法钳制归 14 单）
        // ============================================================================================

        [Fact]
        public void MaxTargetsPerCast_IsSixteen()
        {
            Assert.Equal(16, SkillTeleportRules.MaxTargetsPerCast);
        }

        [Fact]
        public void HasTeleportTargetsBlock_DetectsOnlyRealBlocks()
        {
            Assert.True(SkillTeleportRules.HasTeleportTargetsBlock(PlanWithTeleport(10f)));
            Assert.False(SkillTeleportRules.HasTeleportTargetsBlock(PlanWithoutTeleport(10f)));
            Assert.False(SkillTeleportRules.HasTeleportTargetsBlock(null));
        }

        // ============================================================================================
        // 施法侧落点计划（ResolveCastSidePlan，flash 闸门 P1-1 防回归）
        // ============================================================================================

        [Fact]
        public void ResolveCastSidePlan_ToCaster_DestIsCasterPos_NoSweep_NotAlreadyThere()
        {
            // P1-1 根因：to_caster 的落点 = 施法者位置（水平距离 0 是正常语义，不是「原地」）；
            // 且施法者脚下是已知安全点 ⇒ 不扫掠。尘 2026-12-09 推翻 C18 后本值保留（拉人能力本体）。
            var caster = new DdVec3(10f, 20f, 30f);
            var origin = new DdVec3(100f, 20f, 300f);
            var aim = new DdVec3(50f, 20f, 60f);
            var plan = SkillTeleportRules.ResolveCastSidePlan(
                SkillDestinationMode.ToCaster, caster, origin, aim, null, 40f);
            Assert.Equal(caster, plan.Destination);
            Assert.False(plan.RequireCasterSweep);
            Assert.False(plan.MarkedPointFallback);
        }

        [Fact]
        public void ResolveCastSidePlan_MarkedPointPlain_RoutesLikeMarkedPoint_NotAsDeadValue()
        {
            // 片 4c-2：新值 `to_marked_point_plain` 不在 teleport_targets 词表里（lint 拒收），但**不得**退化成
            // 「默默按瞄准点解」——那正是一个静默死值。这里锁：万一它真流到这条链上，落点必须跟
            // `to_marked_point` 完全一致（同一份地图选点、同样需要扫掠），差异只在自身位移侧的演不演。
            var caster = new DdVec3(0f, 0f, 0f);
            var origin = new DdVec3(1f, 0f, 1f);
            var aim = new DdVec3(8f, 0f, 6f);
            var marked = new DdVec3(3f, 0f, 4f);
            var plan = SkillTeleportRules.ResolveCastSidePlan(
                SkillDestinationMode.ToMarkedPointPlain, caster, origin, aim, marked, 40f);
            Assert.Equal(marked, plan.Destination);
            Assert.True(plan.RequireCasterSweep);
            Assert.False(plan.MarkedPointFallback);
        }

        [Fact]
        public void ResolveCastSidePlan_ToOrigin_DestIsOrigin_NoSweep()
        {
            var caster = new DdVec3(10f, 20f, 30f);
            var origin = new DdVec3(15f, 21f, 32f);
            var aim = new DdVec3(50f, 20f, 60f);
            var plan = SkillTeleportRules.ResolveCastSidePlan(
                SkillDestinationMode.ToOrigin, caster, origin, aim, null, 40f);
            Assert.Equal(origin, plan.Destination);
            Assert.False(plan.RequireCasterSweep);
        }

        [Fact]
        public void ResolveCastSidePlan_AimAndMarked_RequireSweep()
        {
            var caster = new DdVec3(0f, 0f, 0f);
            var origin = new DdVec3(1f, 0f, 1f);
            var aim = new DdVec3(8f, 0f, 6f);
            var marked = new DdVec3(3f, 0f, 4f);

            var aimPlan = SkillTeleportRules.ResolveCastSidePlan(
                SkillDestinationMode.ToAimPoint, caster, origin, aim, null, 40f);
            Assert.Equal(aim, aimPlan.Destination);
            Assert.True(aimPlan.RequireCasterSweep);

            var markedPlan = SkillTeleportRules.ResolveCastSidePlan(
                SkillDestinationMode.ToMarkedPoint, caster, origin, aim, marked, 40f);
            Assert.Equal(marked, markedPlan.Destination);
            Assert.True(markedPlan.RequireCasterSweep);
            Assert.False(markedPlan.MarkedPointFallback);
        }

        [Fact]
        public void ResolveCastSidePlan_MarkedMissing_FallsBackToAim_AndReportsFallback()
        {
            // 标记点未设 ⇒ 回退 to_aim_point（ResolveEffectiveDestination 同一单源）且上报回退（不静默）
            var caster = new DdVec3(0f, 0f, 0f);
            var origin = new DdVec3(1f, 0f, 1f);
            var aim = new DdVec3(8f, 0f, 6f);
            var plan = SkillTeleportRules.ResolveCastSidePlan(
                SkillDestinationMode.ToMarkedPoint, caster, origin, aim, null, 40f);
            Assert.Equal(aim, plan.Destination);
            Assert.True(plan.RequireCasterSweep);
            Assert.True(plan.MarkedPointFallback);
        }

        [Fact]
        public void ResolveCastSidePlan_ClampsHorizontalDistanceToMax()
        {
            // 水平距离按 maxDistance 截断（与 08 同一上限语义）；Y 丢弃回落为施法者 Y（与 08 同口径，
            // 贴地交给后续扫掠/目标端复检）
            var caster = new DdVec3(0f, 5f, 0f);
            var origin = new DdVec3(0f, 5f, 0f);
            var aim = new DdVec3(30f, 77f, 40f);   // 水平 50m > 20m 上限
            var plan = SkillTeleportRules.ResolveCastSidePlan(
                SkillDestinationMode.ToAimPoint, caster, origin, aim, null, 20f);
            Assert.Equal(20f, plan.Destination.LengthHorizontal, 3);
            Assert.Equal(5f, plan.Destination.Y);
            Assert.True(plan.RequireCasterSweep);
        }

        [Fact]
        public void ResolveCastSidePlan_TinyOffset_ClampsToCasterPos_StillSweeps()
        {
            // 落点与施法者水平距离 ≤0.001m ⇒ 落点回落为施法者位置；这里只解落点，
            // 不得有任何「原地」早退（判定在逐目标层）。瞄准点贴着脚下时仍要扫掠
            // （防止落点被贴在原地的墙里）；to_caster 自己的不扫掠已在上一条单锁。
            var caster = new DdVec3(10f, 20f, 30f);
            var aim = new DdVec3(10.0005f, 20f, 30f);   // 0.5mm 偏差
            var plan = SkillTeleportRules.ResolveCastSidePlan(
                SkillDestinationMode.ToAimPoint, caster, caster, aim, null, 40f);
            Assert.Equal(caster, plan.Destination);
            Assert.True(plan.RequireCasterSweep);   // aim 仍要扫掠（防止落点被贴在原地的墙挡）
        }
    }
}
