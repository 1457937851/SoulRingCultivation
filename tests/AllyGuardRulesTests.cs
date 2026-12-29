using System;
using System.Collections.Generic;
using System.Linq;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// C 波 · S5 · C5（援护：瞬移到所指队友旁 + 两人各免疫一次）xUnit 契约。
    ///
    /// 规格 = `c-wave-spec.md` §5（R3 全节重写），关键裁决：
    /// <list type="bullet">
    /// <item><b>A5</b>：效果 = 位移 + 「我与你各 1 层 <see cref="StatusStat.HitImmune"/>」；
    ///   免疫**复用 C8(S3) 的 stat**，不另造一套；`allowParry` / `ReceiveSharedDamage` 方案整套撤销。</item>
    /// <item><b>§5.3-4</b>：队友那层走既有 `DdApplyAllyBuff`，收端对 **charge-only stat** 用包内 `maxStacks`
    ///   派生 `Charges`（不改包布局、不加 RPC）；判据单源 = <see cref="SkillChargeRules.IsChargeOnlyStat"/>。</item>
    /// <item><b>§5.3-1</b>：偏移是代码常量 1.2 米（不做键）；瞄准点 8 米内无友军 ⇒ 回落最近友军。</item>
    /// </list>
    ///
    /// 本文件只覆盖 ① Core 纯规则（选点/偏移/常量/谓词）与 ② 账本语义（派生出的 Charges 真能让免疫层生效）
    /// 与 ③ lint 面（`ally_charges_unsupported` 已按 charge-only stat 收窄）。
    /// 宿主行为（RPC 派生那一行的位置、短无敌唯一一处）由 <see cref="AllyGuardLockTests"/> 源码锁 + W4 双端验收承担。
    /// </summary>
    public sealed class AllyGuardRulesTests
    {
        private const float Now = 100f;

        // ============================================================================================
        // 一、两态（有队友 / 没有）与选点三态
        // ============================================================================================

        [Fact]
        public void ResolveAllyGuardMode_TwoStates()
        {
            Assert.Equal(AllyGuardMode.AllyGuard, TraversalRules.ResolveAllyGuardMode(true));
            Assert.Equal(AllyGuardMode.SelfOnly, TraversalRules.ResolveAllyGuardMode(false));
        }

        [Fact]
        public void ResolveAllyGuardPlan_NoAlly_IsInvalid()
        {
            AllyGuardPlan none = TraversalRules.ResolveAllyGuardPlan(
                new DdVec3(0f, 0f, 0f), new DdVec3(0f, 0f, 5f), new DdVec3[0]);

            Assert.False(none.Valid);
            Assert.Equal(-1, none.TargetAllyIndex);
            Assert.False(none.AimPointHit);
            // 无效计划的落点 = 施法者位置（不是凭空造出来的点）
            Assert.Equal(0f, none.Destination.Z, 3);

            // null 与空表等价（宿主可能给 null）
            Assert.False(TraversalRules.ResolveAllyGuardPlan(
                new DdVec3(0f, 0f, 0f), new DdVec3(0f, 0f, 5f), null).Valid);
        }

        /// <summary>瞄准点 8 米内命中：取**瞄准点最近**的队友（“鼠标指谁就去谁旁边”）。</summary>
        [Fact]
        public void ResolveAllyGuardPlan_AimPointNearest_Wins()
        {
            var allies = new List<DdVec3>
            {
                new DdVec3(2f, 0f, 0f),    // 离我最近
                new DdVec3(0f, 0f, 10f),   // 瞄准点在 (0,0,11) ⇒ 它才是“所指”
            };

            AllyGuardPlan plan = TraversalRules.ResolveAllyGuardPlan(
                new DdVec3(0f, 0f, 0f), new DdVec3(0f, 0f, 11f), allies);

            Assert.True(plan.Valid);
            Assert.True(plan.AimPointHit);
            Assert.Equal(1, plan.TargetAllyIndex);
        }

        /// <summary>G4 回落：瞄准点 8 米内一个友军都没有 ⇒ 回落**离我最近**的那个（技能不白放）。</summary>
        [Fact]
        public void ResolveAllyGuardPlan_AimTooFar_FallsBackToNearestToCaster()
        {
            var allies = new List<DdVec3>
            {
                new DdVec3(3f, 0f, 0f),    // 离我 3 米
                new DdVec3(0f, 0f, 20f),   // 离我 20 米
            };

            AllyGuardPlan plan = TraversalRules.ResolveAllyGuardPlan(
                new DdVec3(0f, 0f, 0f), new DdVec3(0f, 0f, 60f), allies);

            Assert.True(plan.Valid);
            Assert.False(plan.AimPointHit);
            Assert.Equal(0, plan.TargetAllyIndex);
        }

        /// <summary>8 米是闭区间边界：正好 8 米算命中（与常量同源，改常量的意图必须能测出来）。</summary>
        [Fact]
        public void ResolveAllyGuardPlan_AimHitRadiusBoundary_IsInclusive()
        {
            var allies = new List<DdVec3> { new DdVec3(0f, 0f, 30f), new DdVec3(3f, 0f, 0f) };

            // 瞄准点离第一个正好 8 米 ⇒ 命中
            AllyGuardPlan hit = TraversalRules.ResolveAllyGuardPlan(
                new DdVec3(0f, 0f, 0f), new DdVec3(0f, 0f, 38f), allies);
            Assert.True(hit.AimPointHit);
            Assert.Equal(0, hit.TargetAllyIndex);

            // 8.01 米 ⇒ 不再命中，回落最近的第二个
            AllyGuardPlan miss = TraversalRules.ResolveAllyGuardPlan(
                new DdVec3(0f, 0f, 0f), new DdVec3(0f, 0f, 38.01f), allies);
            Assert.False(miss.AimPointHit);
            Assert.Equal(1, miss.TargetAllyIndex);
        }

        // ============================================================================================
        // 二、落点偏移（朝我这一侧 1.2 米；不叠模型）
        // ============================================================================================

        [Fact]
        public void ResolveAllyGuardPlan_OffsetPointsBackTowardCaster_AtDefaultDistance()
        {
            var allies = new List<DdVec3> { new DdVec3(0f, 0f, 10f) };
            var caster = new DdVec3(0f, 0f, 0f);

            AllyGuardPlan plan = TraversalRules.ResolveAllyGuardPlan(caster, new DdVec3(0f, 0f, 10f), allies);

            // 落点 = 队友朝我这一侧 1.2 米（Y 沿用队友）：队友在 z=10、我在 z=0 ⇒ 落点 z=8.8
            Assert.Equal(8.8f, plan.Destination.Z, 3);
            Assert.Equal(0f, plan.Destination.X, 3);
            Assert.Equal(TraversalRules.AllyGuardOffsetMeters, DdVec3.HorizontalDistance(allies[0], plan.Destination), 3);
            // 方向 = 队友 → 我（-Z）
            Assert.Equal(-1f, plan.OffsetDirection.Z, 3);
            // 落点比我离队友更近（这就是「到队友身旁」的定义）
            Assert.True(DdVec3.HorizontalDistance(caster, plan.Destination)
                < DdVec3.HorizontalDistance(caster, allies[0]));
        }

        /// <summary>
        /// 两人完全重合 ⇒ 方向解不出：`OffsetDirection = Zero` 且落点 = 队友位置。
        /// **绝不编造一个方向**（那是把玩家往墙里塞的最短路径）；宿主见方向为零/位移太小就跳过位移，免疫照发。
        /// </summary>
        [Fact]
        public void ResolveAllyGuardPlan_Coincident_DoesNotFabricateDirection()
        {
            var pos = new DdVec3(5f, 1f, 5f);
            AllyGuardPlan plan = TraversalRules.ResolveAllyGuardPlan(pos, pos, new List<DdVec3> { pos });

            Assert.True(plan.Valid);
            Assert.Equal(0f, plan.OffsetDirection.LengthHorizontal, 4);
            Assert.Equal(pos.X, plan.Destination.X, 4);
            Assert.Equal(pos.Z, plan.Destination.Z, 4);
        }

        [Fact]
        public void ClampOffset_DefaultsAndClamp()
        {
            Assert.Equal(1.2f, TraversalRules.AllyGuardOffsetMeters);
            Assert.Equal(1.2f, TraversalRules.ClampOffset(1.2f));
            Assert.Equal(TraversalRules.MinAllyGuardOffsetMeters, TraversalRules.ClampOffset(0f));
            Assert.Equal(TraversalRules.MaxAllyGuardOffsetMeters, TraversalRules.ClampOffset(99f));
            Assert.Equal(TraversalRules.AllyGuardOffsetMeters, TraversalRules.ClampOffset(float.NaN));
            Assert.Equal(TraversalRules.AllyGuardOffsetMeters, TraversalRules.ClampOffset(float.PositiveInfinity));
            Assert.True(TraversalRules.MinAllyGuardOffsetMeters > 0.5f, "下界必须大于玩家胶囊半径的宽度，否则会站进队友模型里");
        }

        [Fact]
        public void ClampOffset_IsWhatThePlanActuallyUses()
        {
            // 计划用的是收口后的常量 ⇒ 落点距离恒在 [Min, Max] 内
            var allies = new List<DdVec3> { new DdVec3(0f, 0f, 10f) };
            AllyGuardPlan plan = TraversalRules.ResolveAllyGuardPlan(
                new DdVec3(0f, 0f, 0f), new DdVec3(0f, 0f, 10f), allies);
            float offset = DdVec3.HorizontalDistance(allies[0], plan.Destination);
            Assert.InRange(offset, TraversalRules.MinAllyGuardOffsetMeters, TraversalRules.MaxAllyGuardOffsetMeters);
        }

        [Fact]
        public void AllyGuardWire_ParsesAndRoundTrips()
        {
            SpecialTraversalMode mode;
            Assert.True(TraversalRules.TryParseMode("ally_guard", out mode));
            Assert.Equal(SpecialTraversalMode.AllyGuard, mode);
            Assert.Equal("ally_guard", TraversalRules.ToWire(SpecialTraversalMode.AllyGuard));

            // 剥符/大小写/连字符不敏感（沿用既有词表口径）
            Assert.True(TraversalRules.TryParseMode("ALLY-GUARD", out mode));
            Assert.Equal(SpecialTraversalMode.AllyGuard, mode);
        }

        /// <summary>物理边界：援护可穿怪、必须落地；`InvulnerableDuringTravel` 不在这里给（短无敌由运行时自己挂）。</summary>
        [Fact]
        public void TraversalSafety_AllyGuard_RequiresGroundLanding()
        {
            TraversalSafety safety = TraversalRules.SafetyOf(SpecialTraversalMode.AllyGuard);
            Assert.True(safety.PassesThroughMonsters);
            Assert.True(safety.RequiresGroundLanding);
            Assert.True(safety.StopsAtWalls);
            Assert.False(safety.InvulnerableDuringTravel);
        }

        // ============================================================================================
        // 三、charge-only stat 谓词（收端派生与告警收窄共用同一个判据）
        // ============================================================================================

        [Fact]
        public void IsChargeOnlyStat_WhitelistIsExactlyHitImmune()
        {
            Assert.True(SkillChargeRules.IsChargeOnlyStat(StatusStat.HitImmune));

            // 误伤防线（规格 §5.8 R4）：值有意义的 stat 一律不允把 maxStacks 读成次数
            Assert.False(SkillChargeRules.IsChargeOnlyStat(StatusStat.ShieldHP));
            Assert.False(SkillChargeRules.IsChargeOnlyStat(StatusStat.MoveSpeedPct));
            Assert.False(SkillChargeRules.IsChargeOnlyStat(StatusStat.AttackSpeedPct));
            Assert.False(SkillChargeRules.IsChargeOnlyStat(StatusStat.DamageTakenPct));
            Assert.False(SkillChargeRules.IsChargeOnlyStat(StatusStat.Parry));
            // DeathWard 同属“值无意义”族，但**不在本波范围**（规格 §5.3-4 明文「本波 = HitImmune」）
            Assert.False(SkillChargeRules.IsChargeOnlyStat(StatusStat.DeathWard));
        }

        // ============================================================================================
        // 四、账本语义：派生出的 Charges 才是「那一层」的唯一载体
        // ============================================================================================

        [Fact]
        public void Ledger_ChargesDerivedFromMaxStacks_MakesTheLayerLive()
        {
            var ledger = new StatusLedger();
            // 收端派生口径：Charges = max(1, maxStacks)（改包布局之前，maxStacks 是包里唯一的层数载体）
            ledger.Apply(new StatusRequest
            {
                SourceKey = "skill:CUST_C5:s_hit_immune",
                DisplayName = "援护免伤",
                Stat = StatusStat.HitImmune,
                Value = 1f,
                MaxStacks = 1,
                Duration = 8f,
                Charges = 1
            }, Now);

            Assert.True(ledger.HasActiveCharge(StatusStat.HitImmune, Now), "派生出的 Charges 必须让该层可被 HasActiveCharge 看见");
            Assert.True(ledger.TryConsumeCharge(StatusStat.HitImmune, Now, out _));
            Assert.False(ledger.HasActiveCharge(StatusStat.HitImmune, Now), "一层用掉就没了（这就是「免一次」）");
        }

        [Fact]
        public void Ledger_ZeroChargesEntry_IsNotALayer()
        {
            // **收端不改的今天就是这样**：包不传 Charges ⇒ Charges = 0 ⇒ 不是次数型 ⇒ 队友那层静默不生效。
            // 这条用例是 §5.1「必须写清后果」的可执行版本，也是「派生那一行」的存在理由。
            var ledger = new StatusLedger();
            ledger.Apply(new StatusRequest
            {
                SourceKey = "skill:CUST_C5:s_hit_immune",
                DisplayName = "援护免伤",
                Stat = StatusStat.HitImmune,
                Value = 1f,
                MaxStacks = 1,
                Duration = 8f,
                Charges = 0
            }, Now);

            Assert.False(ledger.HasActiveCharge(StatusStat.HitImmune, Now));
        }

        [Fact]
        public void Ledger_MultipleStacks_DeriveMultipleCharges()
        {
            var ledger = new StatusLedger();
            ledger.Apply(new StatusRequest
            {
                SourceKey = "skill:CUST_C5:s_hit_immune",
                Stat = StatusStat.HitImmune,
                Value = 1f,
                MaxStacks = 3,
                Duration = 8f,
                Charges = 3
            }, Now);

            Assert.True(ledger.TryConsumeCharge(StatusStat.HitImmune, Now, out _));
            Assert.True(ledger.HasActiveCharge(StatusStat.HitImmune, Now));
            Assert.True(ledger.TryConsumeCharge(StatusStat.HitImmune, Now, out _));
            Assert.True(ledger.TryConsumeCharge(StatusStat.HitImmune, Now, out _));
            Assert.False(ledger.HasActiveCharge(StatusStat.HitImmune, Now));
        }

        // ============================================================================================
        // 五、lint 面：`ally_charges_unsupported` 已按 charge-only stat 收窄
        // ============================================================================================

        [Fact]
        public void Lint_AllyChargesUnsupported_NarrowedForChargeOnlyStat()
        {
            SkillDefV3 immune = BuffDef("hit_immune", "1");
            List<SkillDefLintIssue> immuneIssues = SkillDefV3Lint.LintSingle(immune).Issues;
            Assert.DoesNotContain(immuneIssues, i => i.Code == SkillDefV3Lint.YAllyChargesUnsupported);
            // C8(S3) 已有的那条「没写次数」黄也不该在（写了 attack_charges）
            Assert.DoesNotContain(immuneIssues, i => i.Code == SkillDefV3Lint.YHitImmuneWithoutCharges);
            Assert.DoesNotContain(immuneIssues, i => i.Code == SkillDefV3Lint.YChargesWithoutConsumer);

            // 对照：值有意义的 stat 仍照旧告警（派生逻辑不会偷偷帮它）
            SkillDefV3 speed = BuffDef("move_speed_pct", "1");
            Assert.Contains(SkillDefV3Lint.LintSingle(speed).Issues, i => i.Code == SkillDefV3Lint.YAllyChargesUnsupported);
        }

        [Fact]
        public void Lint_AllyChargesUnsupported_StillFiresWithoutChargesKey()
        {
            // 收窄只针对 charge-only stat **且写了 attack_charges** 的那一格；没有次数的普通 buff 不在此列
            SkillDefV3 def = BuffDef("move_speed_pct", null);
            List<SkillDefLintIssue> issues = SkillDefV3Lint.LintSingle(def).Issues;
            Assert.DoesNotContain(issues, i => i.Code == SkillDefV3Lint.YAllyChargesUnsupported);
        }

        /// <summary>
        /// `W18_A08a` 的 R3 sketch（规格 §5.3-5）：`dash_move` + `mode=ally_guard` + `allies_radius` +
        /// 单个 `apply_buff:stat=hit_immune{attack_charges=1,duration,radius=4}`；旧 `ally_damage_share` 与
        /// 惰性旗标已删。**只验形状不落库**（数据归后续批）。
        /// </summary>
        [Fact]
        public void Sketch_W18Guard_IsLintCleanAndChargeFamilyIsQuiet()
        {
            SkillDefV3 def = BuffDef("hit_immune", "1");
            def.SkillId = "W18_A08a";
            def.WuhunId = "W18";
            def.DeliveryParams["distance"] = "8";
            def.DeliveryParams["mode"] = "ally_guard";
            def.TargetParams["radius"] = "15";
            def.Payloads[0].Params["radius"] = "4";

            SkillDefLintReport report = SkillDefV3Lint.LintSingle(def);
            Assert.DoesNotContain(report.Issues, i => i.Code == SkillDefV3Lint.YHitImmuneWithoutCharges);
            Assert.DoesNotContain(report.Issues, i => i.Code == SkillDefV3Lint.YAllyChargesUnsupported);
            Assert.DoesNotContain(report.Issues, i => i.Code == SkillDefV3Lint.YChargesWithoutConsumer);
            Assert.True(report.CanSave, "sketch 过不了 lint 就不能交给数据批："
                + string.Join(" | ", report.Issues.Select(i => i.Code + ":" + i.Message)));
        }

        private static SkillDefV3 BuffDef(string stat, string attackCharges)
        {
            var def = new SkillDefV3
            {
                CostSpirit = 10f, // 紧跟小批①：严·双必须红门（cd>0 且 有代价）⇒ 探针同时给 CD 5 与魂力 10
                Cd = 5f, // C 平衡批 C3：Kind 缺省=Active ⇒ 须有代价
                SkillId = "CUST_C5_GUARD",
                WuhunId = "W18",
                Name = "援护",
                School = "控制",
                Targeting = SkillTargeting.AlliesRadius,
                Delivery = SkillDelivery.DashMove
                // 模块组装化批 B5b：`special_traversal` 钩子已硬退役；形态只靠
                // `delivery=dash_move` + `delivery_params.mode=` 表达（B4 已把形态解析与 handler 解耦）。
            };
            def.DeliveryParams["distance"] = "8";
            def.DeliveryParams["mode"] = "ally_guard";
            def.TargetParams["radius"] = "15";

            var payload = new SkillDefPayloadV3 { Kind = SkillPayloadKind.ApplyBuff };
            payload.Params["stat"] = stat;
            if (attackCharges != null) payload.Params[SkillParamRules.AttackChargesKey] = attackCharges;
            payload.Params["duration"] = "8";
            payload.Params["radius"] = "4";
            def.Payloads.Add(payload);
            return def;
        }
    }
}
