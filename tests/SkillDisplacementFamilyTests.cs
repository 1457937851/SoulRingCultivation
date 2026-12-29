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
    /// M8-08 b 片（refine#3）位移家族补齐的 xUnit 契约：
    /// ① 五新模式（jump/charge/swap/pull/portal）的线名解析与四链一致；
    /// ② 纯规则：抛物线跳跃物理、冲撞力、换位可行性、拉拽距离、传送门成对/上限/存续/跨区清理/谁能用；
    /// ③ 既有四模式与 505 行基线零变化（值序、解析结果、安全边界全不动）；
    /// ④ `destination_mode=none` 哨兵：编辑器种子不会把新技能悄悄变成传送。
    /// </summary>
    public sealed class SkillDisplacementFamilyTests
    {
        // ============================================================================================
        // ① 枚举扩展 / 四链的「解析链」
        // ============================================================================================

        [Theory]
        [InlineData("jump", SpecialTraversalMode.Jump)]
        [InlineData("JUMP", SpecialTraversalMode.Jump)]
        [InlineData("charge", SpecialTraversalMode.Charge)]
        [InlineData("swap", SpecialTraversalMode.Swap)]
        [InlineData("pull", SpecialTraversalMode.Pull)]
        [InlineData("portal", SpecialTraversalMode.Portal)]
        [InlineData("sky_dive", SpecialTraversalMode.SkyDive)]
        [InlineData("shadow_dash", SpecialTraversalMode.ShadowDash)]
        [InlineData("spider_sprint", SpecialTraversalMode.SpiderSprint)]
        [InlineData("burrow_ambush", SpecialTraversalMode.BurrowAmbush)]
        public void TryParseMode_AcceptsAllNineModes(string raw, SpecialTraversalMode expected)
        {
            SpecialTraversalMode mode;
            Assert.True(TraversalRules.TryParseMode(raw, out mode));
            Assert.Equal(expected, mode);
        }

        [Fact]
        public void ModeWireNames_FirstFourUnchangedThenNewFive()
        {
            IReadOnlyList<string> wires = TraversalRules.ModeWireNames;
            // C 波 · S5（C5）：`ally_guard` 追加在第 10 位（9 → 10）；前九位顺序不动 ⇒ 既有 CSV/指纹零变化
            Assert.Equal(10, wires.Count);
            // 前四个顺序=旧枚举值顺序（既有 CSV/指纹零变化的前提）
            Assert.Equal("sky_dive", wires[0]);
            Assert.Equal("shadow_dash", wires[1]);
            Assert.Equal("spider_sprint", wires[2]);
            Assert.Equal("burrow_ambush", wires[3]);
            Assert.Equal("jump", wires[4]);
            Assert.Equal("charge", wires[5]);
            Assert.Equal("swap", wires[6]);
            Assert.Equal("pull", wires[7]);
            Assert.Equal("portal", wires[8]);
            Assert.Equal("ally_guard", wires[9]);
        }

        [Theory]
        [InlineData(SpecialTraversalMode.Jump)]
        [InlineData(SpecialTraversalMode.Charge)]
        [InlineData(SpecialTraversalMode.Swap)]
        [InlineData(SpecialTraversalMode.Pull)]
        [InlineData(SpecialTraversalMode.Portal)]
        [InlineData(SpecialTraversalMode.SkyDive)]
        [InlineData(SpecialTraversalMode.ShadowDash)]
        [InlineData(SpecialTraversalMode.SpiderSprint)]
        [InlineData(SpecialTraversalMode.BurrowAmbush)]
        public void ToWire_RoundTripsEveryMode(SpecialTraversalMode mode)
        {
            string wire = TraversalRules.ToWire(mode);
            SpecialTraversalMode parsed;
            Assert.True(TraversalRules.TryParseMode(wire, out parsed));
            Assert.Equal(mode, parsed);
        }

        [Fact]
        public void DeliveryParamsValidation_AcceptsNewModeValuesWithoutTouchingWhitelist()
        {
            // 四链之「白名单/词表链」：mode 键早已在白名单，值域由 TraversalRules 单源扩展
            foreach (SpecialTraversalMode mode in Enum.GetValues(typeof(SpecialTraversalMode)))
            {
                SkillParamMap map;
                string error;
                Assert.True(SkillParamRules.TryParseDeliveryParams(
                    SkillDelivery.DashMove, "distance=8;mode=" + TraversalRules.ToWire(mode), out map, out error),
                    TraversalRules.ToWire(mode) + " 应被接受：" + error);
            }
        }

        [Fact]
        public void DeliveryParamsValidation_RejectsUnknownModeValue()
        {
            SkillParamMap map;
            string error;
            Assert.False(SkillParamRules.TryParseDeliveryParams(
                SkillDelivery.DashMove, "distance=8;mode=blink", out map, out error));
            Assert.Contains("jump", error); // 错误文案由 ModeWireNames 生成，新值自动进枚举校验
        }

        [Fact]
        public void DeliveryParamsValidation_RetiredTraversalModeAlias_IsUnknownKey()
        {
            // 退役批·R2b（死键清）：别名 `traversal_mode` 已从语法白名单摘除——同样的模式必须写 `mode=`。
            // 口径：白名单外的投送参数键在语法层**硬拒**（错误文案点名该键 + 列合法键），旧写法不再被接受。
            SkillParamMap map;
            string error;
            Assert.False(SkillParamRules.TryParseDeliveryParams(
                SkillDelivery.DashMove, "distance=8;traversal_mode=portal", out map, out error));
            Assert.Contains("traversal_mode", error);
            Assert.DoesNotContain("traversal_mode", SkillParamRules.DeliveryParamKeys);
            Assert.False(SkillParamRules.IsEnumParamKey("traversal_mode"));
            Assert.True(SkillParamRules.TryParseDeliveryParams(
                SkillDelivery.DashMove, "distance=8;mode=portal", out map, out error), error);
        }

        [Fact]
        public void DeliveryParamsValidation_PortalReusesExistingSharedKeys()
        {
            // 四链之「白名单链」：传送门参数全部复用已登记共享键（duration/count/radius），不新增键
            SkillParamMap map;
            string error;
            Assert.True(SkillParamRules.TryParseDeliveryParams(
                SkillDelivery.DashMove,
                "distance=6;mode=portal;duration=45;count=2;radius=1.5",
                out map, out error), error);
            Assert.Equal("45", map.GetRaw("duration"));
            Assert.Equal("2", map.GetRaw("count"));
            Assert.Equal("1.5", map.GetRaw("radius"));
        }

        [Theory]
        [InlineData(SpecialTraversalMode.SkyDive, true, true, false)]
        [InlineData(SpecialTraversalMode.ShadowDash, true, false, true)]
        [InlineData(SpecialTraversalMode.Jump, true, true, false)]
        [InlineData(SpecialTraversalMode.Charge, false, true, false)]
        [InlineData(SpecialTraversalMode.Portal, true, true, false)]
        public void SafetyOf_NewModesDeclareExplicitBoundaries(
            SpecialTraversalMode mode, bool throughMonsters, bool needsGround, bool invuln)
        {
            TraversalSafety s = TraversalRules.SafetyOf(mode);
            Assert.Equal(throughMonsters, s.PassesThroughMonsters);
            Assert.Equal(needsGround, s.RequiresGroundLanding);
            Assert.Equal(invuln, s.InvulnerableDuringTravel);
            // 铁律：任何模式都不得穿墙
            Assert.True(s.StopsAtWalls);
        }

        // ============================================================================================
        // ② 抛物线跳跃纯规则
        // ============================================================================================

        [Fact]
        public void ComputeJump_FollowsProjectilePhysics()
        {
            JumpTraversalPlan plan = TraversalRules.ComputeJump(0, 0, 8f);
            // 上速 = sqrt(2*g*apex)，滞空 = 2*上速/g
            Assert.True(plan.LaunchUpSpeed > 0f);
            Assert.Equal(2f * plan.LaunchUpSpeed / TraversalRules.DefaultGravityMetersPerSecond2, plan.AirTimeSeconds, 3);
            // 水平落距 = 前进速度 × 滞空（并受 distance 上限约束）
            Assert.Equal(Math.Min(8f, plan.ForwardSpeed * plan.AirTimeSeconds), plan.TravelMeters, 3);
            Assert.True(plan.TravelMeters > 0f);
        }

        [Theory]
        [InlineData(9.82f)]
        [InlineData(12f)]
        [InlineData(15f)]
        [InlineData(25f)]
        public void ComputeJump_GravityDrivesUpSpeedAirTimeAndTravel(float gravity)
        {
            // P0-1：g 由宿主传引擎真值；三个量必须同 g 随动（不是硬编码 15）
            JumpTraversalPlan plan = TraversalRules.ComputeJump(0, 0, 40f, gravity);
            Assert.Equal(2f * plan.LaunchUpSpeed / gravity, plan.AirTimeSeconds, 3);
            Assert.Equal(Math.Min(40f, plan.ForwardSpeed * plan.AirTimeSeconds), plan.TravelMeters, 3);
        }

        [Fact]
        public void ComputeJump_HigherGravity_ShortensTravelBecauseForwardSpeedIsCapped()
        {
            // 落距随 g 变化：g 越大 → 滞空越短 → 同样前进速度上限下落距越短
            JumpTraversalPlan low = TraversalRules.ComputeJump(0, 0, 40f, 9.82f);
            JumpTraversalPlan high = TraversalRules.ComputeJump(0, 0, 40f, 25f);
            Assert.True(high.AirTimeSeconds < low.AirTimeSeconds, "滞空必须随 g 变短");
            Assert.True(high.TravelMeters < low.TravelMeters, "落距必须随 g 变短");
        }

        [Fact]
        public void ComputeJump_InvalidGravityFallsBackToOfflineDefault()
        {
            JumpTraversalPlan zero = TraversalRules.ComputeJump(0, 0, 8f, 0f);
            JumpTraversalPlan nan = TraversalRules.ComputeJump(0, 0, 8f, float.NaN);
            JumpTraversalPlan baseline = TraversalRules.ComputeJump(0, 0, 8f);
            Assert.Equal(baseline.TravelMeters, zero.TravelMeters, 3);
            Assert.Equal(baseline.TravelMeters, nan.TravelMeters, 3);
        }

        [Fact]
        public void ComputeJump_ForwardSpeedIsCapped_SoTravelShrinks()
        {
            // 请求 40m 时前进速度必须封顶（不把跳跃变成炮弹），落距随之下调
            JumpTraversalPlan plan = TraversalRules.ComputeJump(0, 0, 40f);
            Assert.Equal(TraversalRules.MaxJumpForwardSpeed, plan.ForwardSpeed, 3);
            Assert.True(plan.TravelMeters < 40f);
        }

        [Fact]
        public void ComputeJump_HigherLevelJumpsHigher()
        {
            JumpTraversalPlan low = TraversalRules.ComputeJump(0, 0, 8f);
            JumpTraversalPlan high = TraversalRules.ComputeJump(60, 9, 8f);
            Assert.True(high.LaunchUpSpeed >= low.LaunchUpSpeed);
            Assert.True(high.LandingRadiusMeters >= low.LandingRadiusMeters);
        }

        [Fact]
        public void ComputeJump_InvalidDistanceFallsBackToDefaultMax()
        {
            JumpTraversalPlan plan = TraversalRules.ComputeJump(0, 0, 0f);
            Assert.True(plan.TravelMeters > 0f);
        }

        // ============================================================================================
        // ③ 冲撞 / 换位 / 拉拽纯规则
        // ============================================================================================

        [Fact]
        public void ComputeCharge_UsesResolvedDistanceAndScalesForces()
        {
            ChargeTraversalPlan plan = TraversalRules.ComputeCharge(0, 0, 9f);
            Assert.Equal(9f, plan.TravelMeters, 3);
            Assert.InRange(plan.KnockbackForce, 18f, 40f);

            ChargeTraversalPlan scaled = TraversalRules.ComputeCharge(80, 9, 9f);
            Assert.True(scaled.KnockbackForce >= plan.KnockbackForce);
            // P0-2：削韧量是成长项且已被 ApplyKnockback 消费（不是死字段）
            Assert.True(scaled.StaggerForce > plan.StaggerForce, "冲撞削韧必须随等级/环数成长");
        }

        [Fact]
        public void CanSwap_RequiresGapInsideBufferAndMax()
        {
            SwapTraversalPlan plan = TraversalRules.ComputeSwap(12f);
            Assert.False(TraversalRules.CanSwap(0.2f, plan));   // 贴太近
            Assert.True(TraversalRules.CanSwap(5f, plan));
            Assert.False(TraversalRules.CanSwap(plan.MaxSwapDistanceMeters + 0.1f, plan)); // 超距
            Assert.False(TraversalRules.CanSwap(float.NaN, plan));
        }

        [Fact]
        public void ComputePull_ClampsTargetCountAndDistance()
        {
            PullTraversalPlan plan = TraversalRules.ComputePull(0, 0, 6f, 0);
            Assert.Equal(1, plan.MaxTargets);       // 未写 count → 1
            Assert.Equal(6f, plan.PullMeters, 3);

            Assert.Equal(8, TraversalRules.ComputePull(0, 0, 6f, 99).MaxTargets); // 上限 8

            // P0-2：原 StaggerSeconds（无消费、原版无时长 API）已改 StaggerForce，必须成长
            PullTraversalPlan scaled = TraversalRules.ComputePull(80, 9, 6f, 1);
            Assert.True(scaled.StaggerForce > plan.StaggerForce, "拉拽削韧必须随等级/环数成长");
        }

        [Fact]
        public void PullDistanceForGap_StopsBeforeContact()
        {
            PullTraversalPlan plan = TraversalRules.ComputePull(0, 0, 10f, 1);
            // 目标 3m 外，贴身余量 1.2m → 只能拉 1.8m
            Assert.Equal(1.8f, TraversalRules.PullDistanceForGap(3f, 1.2f, plan), 3);
            // 已经贴脸 → 不拉
            Assert.Equal(0f, TraversalRules.PullDistanceForGap(1f, 1.2f, plan), 3);
            // 目标很远 → 按 pullMeters 上限
            Assert.Equal(10f, TraversalRules.PullDistanceForGap(30f, 1.2f, plan), 3);
        }

        // ============================================================================================
        // ④ 传送门规则（成对 / 上限 / 存续 / 跨区 / 谁能用 / 淘汰）
        // ============================================================================================

        [Fact]
        public void PortalLimits_DefaultsAndClamps()
        {
            // P0-2：count = **门实体数**，夹 2..4（写 1 会变成永远成不了对的死门 → 抬到 2）
            Assert.Equal(SkillPortalRules.DefaultMaxPortals, SkillPortalRules.ResolveMaxPortals(0));
            Assert.Equal(SkillPortalRules.MinMaxPortals, SkillPortalRules.ResolveMaxPortals(1));
            Assert.Equal(SkillPortalRules.MinMaxPortals, SkillPortalRules.ResolveMaxPortals(-5));
            Assert.Equal(3, SkillPortalRules.ResolveMaxPortals(3));
            Assert.Equal(SkillPortalRules.HardMaxPortals, SkillPortalRules.ResolveMaxPortals(99));

            Assert.Equal(SkillPortalRules.DefaultLifetimeSeconds, SkillPortalRules.ResolveLifetime(0f));
            Assert.Equal(SkillPortalRules.MinLifetimeSeconds, SkillPortalRules.ResolveLifetime(0.2f));
            Assert.Equal(SkillPortalRules.MaxLifetimeSeconds, SkillPortalRules.ResolveLifetime(9999f));
        }

        [Fact]
        public void ComputePortal_MapsDeliveryParamsToPlan()
        {
            // duration → 存续，count → 成对数，radius → 触发半径
            PortalTraversalPlan plan = TraversalRules.ComputePortal(45f, 3, 1.5f);
            Assert.Equal(45f, plan.LifetimeSeconds, 3);
            Assert.Equal(3, plan.MaxPortals);
            Assert.Equal(1.5f, plan.TriggerRadiusMeters, 3);
        }

        [Theory]
        [InlineData(0, 2, -1)]   // 还没满，不需淘汰
        [InlineData(1, 2, -1)]
        [InlineData(2, 2, 0)]    // 满了 → 淘汰最旧（下标 0）
        public void SelectEviction_PicksOldestOnlyWhenFull(int existing, int max, int expected)
        {
            var spawnTimes = new List<float> { 10f, 20f };
            Assert.Equal(expected, SkillPortalRules.SelectEviction(existing, max, spawnTimes));
        }

        [Fact]
        public void SelectEviction_FindsTrueOldest()
        {
            var spawnTimes = new List<float> { 30f, 10f, 20f };
            Assert.Equal(1, SkillPortalRules.SelectEviction(3, 3, spawnTimes));
        }

        [Theory]
        // 配对真值表（P0-2）：组内按入列顺序两两成对 i^1；奇数末门无对象
        [InlineData(0, 2, 1)]
        [InlineData(1, 2, 0)]
        [InlineData(0, 4, 1)]
        [InlineData(1, 4, 0)]
        [InlineData(2, 4, 3)]
        [InlineData(3, 4, 2)]
        [InlineData(0, 3, 1)]
        [InlineData(1, 3, 0)]
        [InlineData(2, 3, -1)]   // 奇数末门：不再错配到 0 号
        [InlineData(0, 1, -1)]   // 不足一对
        [InlineData(-1, 2, -1)]  // 非法下标
        public void ResolveExitIndex_PairsTwoPortals(int fromIndex, int count, int expected)
        {
            Assert.Equal(expected, SkillPortalRules.ResolveExitIndex(fromIndex, count));
        }

        [Fact]
        public void ShouldExpire_UsesGivenTimeline()
        {
            Assert.False(SkillPortalRules.ShouldExpire(10f, 30f));
            Assert.True(SkillPortalRules.ShouldExpire(30f, 30f));
        }

        [Fact]
        public void ShouldClearOnZoneChange_ClearsWhenZoneDiffers()
        {
            Assert.False(SkillPortalRules.ShouldClearOnZoneChange("1,2", "1,2"));
            Assert.True(SkillPortalRules.ShouldClearOnZoneChange("1,2", "1,3"));
            // 拿不到区域信息时不清理（不拿不可知数据当销毁依据）
            Assert.False(SkillPortalRules.ShouldClearOnZoneChange("", "1,3"));
            Assert.False(SkillPortalRules.ShouldClearOnZoneChange("1,2", null));
        }

        [Fact]
        public void CanUse_PhaseOneOnlyOwner()
        {
            Assert.True(SkillPortalRules.CanUse(true));
            Assert.False(SkillPortalRules.CanUse(false)); // 队友可用需同步，归 13 单
        }

        [Fact]
        public void IsPairUsable_RequiresTwoPortalsAndLifetimeLeft()
        {
            // 穿门判定单源（P0-2）：找不到配对 → 不可穿；找到但已到期 → 不可穿
            Assert.False(SkillPortalRules.IsPortalUsable(false, 10f, 30f));
            Assert.True(SkillPortalRules.IsPortalUsable(true, 10f, 30f));
            Assert.False(SkillPortalRules.IsPortalUsable(true, 31f, 30f));
        }

        [Theory]
        [InlineData(2, 10f, 30f, 2)]   // 一对有效门 → 2 个可穿
        [InlineData(3, 10f, 30f, 2)]   // 奇数 → 末门落单，只 2 个可穿
        [InlineData(4, 10f, 30f, 4)]   // 两对 → 4 个
        [InlineData(2, 31f, 30f, 0)]   // 全到期 → 0
        [InlineData(1, 10f, 30f, 0)]   // 不足一对 → 0
        public void CountUsablePortals_OddTailIsNotTraversable(int count, float now, float expire, int expected)
        {
            Assert.Equal(expected, SkillPortalRules.CountUsablePortals(count, now, expire));
        }

        // ============================================================================================
        // ⑤ destination_mode=none 哨兵（编辑器种子安全）
        // ============================================================================================

        [Fact]
        public void DestinationModeNone_MeansNoTeleport()
        {
            SkillDisplacementSpec spec;
            string error;
            Assert.True(SkillDisplacementRules.TryResolve("distance=12;destination_mode=none", out spec, out error));
            Assert.False(spec.Teleports);
            Assert.True(spec.IsDefault);
        }
        [Fact]
        public void DashMoveSeed_DoesNotSilentlyTurnNewSkillsIntoTeleports()
        {
            // 四链之「种子链」：编辑器建 dash_move 卡片会落 distance_mode/destination_mode 两个种子键，
            // 且这两个缺省值必须解出「旧行为」，否则新建技能会静默变成传送/鼠标截断
            IReadOnlyDictionary<string, string> seeds =
                SkillForgeEditing.SeedParamDefaults(SkillForgeCardKind.Delivery, "dash_move");

            Assert.True(seeds.ContainsKey("distance_mode"));
            Assert.True(seeds.ContainsKey("destination_mode"));
            Assert.Equal("fixed", seeds["distance_mode"]);
            Assert.Equal("none", seeds["destination_mode"]);

            // P1-2：传送门三键种子（缺省=旧行为），取值必须与规则常量同源（30s / 2 / 1.5m）
            Assert.True(seeds.ContainsKey("duration"));
            Assert.True(seeds.ContainsKey("count"));
            Assert.True(seeds.ContainsKey("radius"));
            Assert.Equal("30", seeds["duration"]);
            Assert.Equal("2", seeds["count"]);
            Assert.Equal("1.5", seeds["radius"]);
            Assert.Equal(SkillParamSyntax.Fmt(SkillPortalRules.DefaultLifetimeSeconds), seeds["duration"]);
            Assert.Equal(SkillParamSyntax.Fmt(TraversalRules.DefaultPortalRadiusMeters), seeds["radius"]);
            Assert.Equal(SkillPortalRules.DefaultMaxPortals.ToString(), seeds["count"]);

            var parts = new List<string>();
            foreach (KeyValuePair<string, string> kv in seeds) parts.Add(kv.Key + "=" + kv.Value);
            SkillDisplacementSpec spec;
            string error;
            Assert.True(SkillDisplacementRules.TryResolve(string.Join(";", parts), out spec, out error), error);
            // 种子里的 distance_mode=fixed + destination_mode=none ⇒ 行为上等价旧位移（不传送、固定最远）
            Assert.True(spec.IsDefault);
            Assert.Equal(SkillDistanceMode.Fixed, spec.DistanceMode);
            Assert.False(spec.Teleports);
        }

        [Theory]
        [InlineData("none")]
        [InlineData("to_aim_point")]
        [InlineData("to_origin")]
        [InlineData("to_caster")]
        [InlineData("to_marked_point_plain")]
        [InlineData("to_marked_point")]
        public void DestinationModeWireValues_AllAcceptedByDeliveryValidation(string wire)
        {
            SkillParamMap map;
            string error;
            Assert.True(SkillParamRules.TryParseDeliveryParams(
                SkillDelivery.DashMove, "distance=8;destination_mode=" + wire, out map, out error), error);
        }

        // ============================================================================================
        // ⑤b to_marked_point 无标记点 → 回退瞄准点且**不静默**（refine#9）
        // ============================================================================================

        [Fact]
        public void ResolveEffectiveDestination_MarkedPointWithoutMark_FallsBackToAimPoint()
        {
            bool fellBack;
            SkillDestinationMode effective = SkillDisplacementRules.ResolveEffectiveDestination(
                SkillDestinationMode.ToMarkedPoint, false, out fellBack);
            Assert.True(fellBack, "无标记点时必须标记为回退");
            Assert.Equal(SkillDestinationMode.ToAimPoint, effective);
        }

        [Fact]
        public void ResolveEffectiveDestination_WithMarkOrOtherModes_DoesNotFallBack()
        {
            bool fellBack;
            Assert.Equal(SkillDestinationMode.ToMarkedPoint,
                SkillDisplacementRules.ResolveEffectiveDestination(SkillDestinationMode.ToMarkedPoint, true, out fellBack));
            Assert.False(fellBack);

            Assert.Equal(SkillDestinationMode.ToOrigin,
                SkillDisplacementRules.ResolveEffectiveDestination(SkillDestinationMode.ToOrigin, false, out fellBack));
            Assert.False(fellBack);

            Assert.Equal(SkillDestinationMode.None,
                SkillDisplacementRules.ResolveEffectiveDestination(SkillDestinationMode.None, false, out fellBack));
            Assert.False(fellBack);
        }

        [Fact]
        public void ComposeTravelEcho_HasNoMarkedPointFallbackSuffix()
        {
            // m8-s07-meteor 片 3 口径变更：地图选点**无落点即硬拒**（不再回退瞄准点），
            // 所以位移回显的「（标记点未设，已按瞄准点结算）」句末后缀整体退场。
            Assert.Equal("剑气斩：传送到位 8.0m",
                SkillDisplacementRules.ComposeTravelEcho("剑气斩", true, 8f));
            // 普通位移口径不变
            Assert.Equal("剑气斩：位移 5.0m",
                SkillDisplacementRules.ComposeTravelEcho("剑气斩", false, 5f));
            // 技名为空时不拼冒号
            Assert.DoesNotContain("：", SkillDisplacementRules.ComposeTravelEcho("", false, 5f));
            // 回退文案常量仍然存在（他人传送 teleport_targets 的落点回退仍在用它），但**不得**再出现在位移回显里
            Assert.False(string.IsNullOrEmpty(SkillDisplacementRules.MarkedPointFallbackNotice));
            Assert.DoesNotContain(SkillDisplacementRules.MarkedPointFallbackNotice,
                SkillDisplacementRules.ComposeTravelEcho("X", true, 1f));
        }

        [Fact]
        public void MarkedPointFallback_RemovedFromSelfDisplacement_SourceLock()
        {
            // 片 3：自身位移链（dash_move）彻底不再走「回退瞄准点」
            string body = ExtractMethodBody(ReadSource("src", "TraversalRuntime.cs"),
                "private static bool ExecuteResolvedDashMove(");   // m14-s06-queen：主体已抽入共用内核（真身闪烁复用同链）
            Assert.Contains("ComposeTravelEcho", body);
            Assert.DoesNotContain("markedPointFallback", body);
            // 无落点就硬拒（Core 判据单源）
            Assert.Contains("SkillDisplacementRules.ShouldRejectMissingMarkedPoint", body);

            string resolve = ExtractMethodBody(ReadSource("src", "TraversalRuntime.cs"),
                "static Vector3 ResolveTeleportDestination");
            Assert.DoesNotContain("ResolveEffectiveDestination", resolve);
            Assert.DoesNotContain("markedPointFallback", resolve);
            Assert.Contains("SkillDestinationMode.ToMarkedPoint", resolve);

            // refine#10 仍成立：标记点真值必须读 06 接线落下来的 ctx.MapPoint（不得退化成恒 false 常量）
            Assert.DoesNotContain("const bool hasMarkedPoint = false", resolve);
            // 片 3：ToMarkedPoint 分支读 ctx.MapPoint（不再是 `?? ctx.AimPoint` 的回退接线）
            Assert.Contains("ctx.MapPoint ?? startPos", resolve);
        }

        // ============================================================================================
        // ⑥ 基线零变化：505 行里仍带 mode= 的行都解出各自旧模式
        // ============================================================================================

        [Fact]
        public void Baseline505Rows_ModeValuesStillResolveToLegacyModes()
        {
            List<ActiveSkillRowV2> rows = ParseActiveRows();
            Assert.Equal(505, rows.Count);

            var seen = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (ActiveSkillRowV2 row in rows)
            {
                // 退役批·R2b：别名回退已删（只认 `mode` 单键；基线 CSV 里本来就零别名行）
                string raw = row.DeliveryParams.GetRaw(TraversalRules.ModeParamKey);
                if (string.IsNullOrEmpty(raw)) continue;

                SpecialTraversalMode mode;
                Assert.True(TraversalRules.TryParseMode(raw, out mode), row.SkillId + " 的 mode=" + raw + " 解析失败");
                // 基线只允许出现原有四模式（新五模式尚未被任何基线行使用）
                Assert.True(mode == SpecialTraversalMode.SkyDive || mode == SpecialTraversalMode.ShadowDash
                            || mode == SpecialTraversalMode.SpiderSprint || mode == SpecialTraversalMode.BurrowAmbush,
                    row.SkillId + " 出现了新模式：" + raw);

                if (!seen.ContainsKey(raw)) seen[raw] = 0;
                seen[raw] = seen[raw] + 1;
            }

            // m8-s07-meteor 片 4：S07_A03 已回退为「青焰腾跃」（`mode=sky_dive`）
            // ⇒ 仍带 `mode=` 的行 7 条，sky_dive 3 条（其余三模式计数不变）。
            Assert.Equal(7, seen.Count == 0 ? 0 : CountValues(seen));
            Assert.Equal(3, seen["sky_dive"]);
            Assert.Equal(2, seen["shadow_dash"]);
            Assert.Equal(1, seen["spider_sprint"]);
            Assert.Equal(1, seen["burrow_ambush"]);
        }

        [Fact]
        public void Baseline505Rows_ResolveTravelOfOldModesUnchanged()
        {
            // 旧四模式的位移预算口径不变：ResolveMaxDistance 行为逐值可复现
            Assert.Equal(12f, TraversalRules.ResolveMaxDistance(0f), 3);
            Assert.Equal(40f, TraversalRules.ResolveMaxDistance(float.PositiveInfinity), 3);
            Assert.Equal(40f, TraversalRules.ResolveMaxDistance(999f), 3);
            Assert.Equal(1f, TraversalRules.ResolveMaxDistance(0.1f), 3);
        }

        private static int CountValues(Dictionary<string, int> seen)
        {
            int total = 0;
            foreach (KeyValuePair<string, int> kv in seen) total += kv.Value;
            return total;
        }

        // ============================================================================================
        // ⑨ refine#7：淘汰上限收敛 / 模式别名单源 / 目标位移抑制门（源码锁）
        // ============================================================================================

        [Theory]
        [InlineData(4, 2, 2)]   // 4→2 必须一次收敛 2 个（不是一 tick 一个）
        [InlineData(3, 2, 1)]
        [InlineData(2, 2, 0)]
        [InlineData(2, 4, 0)]
        [InlineData(5, 2, 3)]
        [InlineData(1, 2, 0)]
        public void CountEvictionsNeeded_ConvergesInOnePass(int existing, int max, int expected)
        {
            Assert.Equal(expected, SkillPortalRules.CountEvictionsNeeded(existing, max));
        }

        [Fact]
        public void EvictionLoop_ConvergesFourToTwo()
        {
            // 模拟 PrunePortals 的循环：一次 tick 内淘到 count<=max
            int count = 4;
            const int max = 2;
            int guard = 0;
            while (SkillPortalRules.CountEvictionsNeeded(count, max) > 0 && guard++ < 64) count--;
            Assert.Equal(2, count);
            Assert.Equal(0, SkillPortalRules.CountEvictionsNeeded(count, max));
        }

        [Theory]
        [InlineData("dive", SpecialTraversalMode.SkyDive)]
        [InlineData("dash", SpecialTraversalMode.ShadowDash)]
        [InlineData("sprint", SpecialTraversalMode.SpiderSprint)]
        [InlineData("burrow", SpecialTraversalMode.BurrowAmbush)]
        [InlineData("DIVE", SpecialTraversalMode.SkyDive)]
        [InlineData(" burrow ", SpecialTraversalMode.BurrowAmbush)]
        public void ModeAliases_AreParsedAndRoundTripThroughCanonicalWire(string alias, SpecialTraversalMode expected)
        {
            // P2-2：别名只在 ModeAliases 一处定义；解析后必须能用正向线名往返
            SpecialTraversalMode mode;
            Assert.True(TraversalRules.TryParseMode(alias, out mode));
            Assert.Equal(expected, mode);

            SpecialTraversalMode again;
            Assert.True(TraversalRules.TryParseMode(TraversalRules.ToWire(mode), out again));
            Assert.Equal(mode, again);
        }

        [Fact]
        public void TryParseMode_CoversEveryWireNameIncludingNormalizedSpellings()
        {
            foreach (string wire in TraversalRules.ModeWireNames)
            {
                SpecialTraversalMode mode;
                Assert.True(TraversalRules.TryParseMode(wire, out mode), wire);
                Assert.Equal(TraversalRules.ToWire(mode), wire);
                Assert.True(TraversalRules.TryParseMode(wire.ToUpperInvariant().Replace('_', '-'), out mode), wire);
            }
            SpecialTraversalMode ignored;
            Assert.False(TraversalRules.TryParseMode("blink", out ignored));
            Assert.False(TraversalRules.TryParseMode(null, out ignored));
        }

        [Fact]
        public void TargetDisplacement_GatedByTrialSuppression_SourceLock()
        {
            // P0-3 裁决：试放时 swap/pull 目标**持久位移**抑制；伤害/踉跄/击飞保留门外
            string source = ReadSource("src", "TraversalRuntime.cs");
            string body = ExtractMethodBody(source, "private static bool MoveTargetSafely");

            int gate = body.IndexOf("ShouldTouchLocalBody", StringComparison.Ordinal);
            int move = body.IndexOf("MoveCharacterSafely(target, dest)", StringComparison.Ordinal);
            Assert.True(gate >= 0, "目标位移必须过抑制门");
            Assert.True(move >= 0, "目标位移本体调用丢失");
            int suppressedFlag = body.IndexOf("suppressed = true", StringComparison.Ordinal);
            Assert.True(suppressedFlag > gate, "被抑制语义必须在门内标记");
            Assert.True(IsInsideGateBlock(body, gate, suppressedFlag), "被抑制标记必须落在门的 {} 块内");
            Assert.False(IsInsideGateBlock(body, gate, move), "移动本体应在门控返回之后的正常路径");
        }

        // ============================================================================================
        // ⑦ P1-2：编辑器侧真下拉 + 中文标签（值域单源，不是硬编码副本）
        // ============================================================================================

        [Fact]
        public void ParamEnumOptions_DisplacementModesComeFromSingleSource()
        {
            IReadOnlyList<string> distance = SkillForgeEditing.ParamEnumOptions("distance_mode");
            Assert.NotNull(distance);
            Assert.Equal(SkillDisplacementRules.DistanceModeWireNames.Count, distance.Count);
            Assert.Contains("fixed", distance);
            Assert.Contains("to_target", distance);

            IReadOnlyList<string> destination = SkillForgeEditing.ParamEnumOptions("destination_mode");
            Assert.NotNull(destination);
            Assert.Equal(SkillDisplacementRules.DestinationModeWireNames.Count, destination.Count);
            Assert.Contains("none", destination);
            Assert.Contains("to_marked_point", destination);

            // 普通数值键仍然不是下拉
            Assert.Null(SkillForgeEditing.ParamEnumOptions("distance"));
        }

        [Theory]
        [InlineData("sky_dive", "凌空俯冲")]
        [InlineData("jump", "抛物线跳跃")]
        [InlineData("charge", "冲撞")]
        [InlineData("swap", "换位")]
        [InlineData("pull", "拉拽击退")]
        [InlineData("portal", "传送门")]
        public void FieldLabels_NewModesHaveChinese(string wire, string expected)
        {
            Assert.Equal(expected, SkillForgeFieldLabels.ParamValue("mode", wire));
        }

        [Theory]
        [InlineData("fixed", "固定最远")]
        [InlineData("aim_point", "鼠标所指（受上限截断）")]
        [InlineData("to_target", "到目标身前停")]
        public void FieldLabels_DistanceModeHasChinese(string wire, string expected)
        {
            Assert.Equal(expected, SkillForgeFieldLabels.ParamValue("distance_mode", wire));
        }

        [Theory]
        [InlineData("none", "不传送")]
        [InlineData("to_aim_point", "传送到瞄准点")]
        [InlineData("to_origin", "传回施法起点")]
        [InlineData("to_caster", "传送到施法者")]
        [InlineData("to_marked_point_plain", "地图选点·纯传送")]
        [InlineData("to_marked_point", "传送到标记点")]
        public void FieldLabels_DestinationModeHasChinese(string wire, string expected)
        {
            Assert.Equal(expected, SkillForgeFieldLabels.ParamValue("destination_mode", wire));
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        private static List<ActiveSkillRowV2> ParseActiveRows()
        {
            var errors = new List<string>();
            List<ActiveSkillRowV2> rows = SkillCsvV2Parser.ParseActiveCsv(
                Decode(ReadDataFile("active_skill_defs.csv")), "active_skill_defs.csv", errors);
            Assert.Empty(errors);
            return rows;
        }

        // ============================================================================================
        // ⑧ 视觉口径单源（refine#5 裁决）：范围视觉保留 / 本体 fx 抑制 —— 源码锁
        // ============================================================================================

        [Fact]
        public void JumpLanding_RangeVisualOutOfGate_BodyFxInsideGate()
        {
            string body = ExtractMethodBody(ReadSource("src", "TraversalRuntime.cs"),
                "internal static void ApplyJumpLanding");

            int gate = body.IndexOf("ShouldTouchLocalBody", StringComparison.Ordinal);
            int ring = body.IndexOf("DdNovaRing.Spawn", StringComparison.Ordinal);
            int bodyFx = body.IndexOf("\"fx_crit\"", StringComparison.Ordinal);

            Assert.True(ring >= 0, "落点必须保留范围视觉（DdNovaRing）");
            Assert.True(bodyFx >= 0, "落点必须仍有本体冲击 fx（fx_crit）");
            Assert.True(gate >= 0, "本体 fx 必须过 ShouldTouchLocalBody 门");
            // 裁决口径：震环在门外（对靶演出保留），本体 fx 在门内（抑制）
            Assert.True(ring < gate, "范围伤害伴随视觉必须留在抑制门之外");
            Assert.True(bodyFx > gate, "本体附着 fx 必须在抑制门之内");
        }

        [Fact]
        public void SkyDiveLanding_KeepsRangeVisualUngated_AsReference()
        {
            // 口径参照锤（27h 现状不动）：sky_dive 落点的爆炸+震环同样不过抑制门
            string body = ExtractMethodBody(ReadSource("src", "TraversalRuntime.cs"),
                "internal static void ApplySkyDiveLandingSlam");
            Assert.Contains("DdNovaRing.Spawn", body);
            Assert.DoesNotContain("ShouldTouchLocalBody", body);
        }

        [Fact]
        public void BurrowStartDust_IsInsideBodyGate()
        {
            // 第三 clause（refine#6）：无伤害伴随的本体位置视觉（起点尘土）= 抑制
            string body = ExtractMethodBody(ReadSource("src", "TraversalRuntime.cs"),
                "private static bool ExecuteBurrowAmbush");
            int gate = body.IndexOf("ShouldTouchLocalBody", StringComparison.Ordinal);
            int dust = body.IndexOf("\"vfx_HitSparks\"", StringComparison.Ordinal);
            Assert.True(gate >= 0 && dust >= 0, "找不到门或尘土调用");
            Assert.True(IsInsideGateBlock(body, gate, dust), "起点尘土必须在抑制门内");
        }

        [Fact]
        public void BurrowFrameDust_IsInsideSnapshotGate()
        {
            // 跨帧路径必用创建时快照 _suppressBodyMove（禁活读静态旗标）
            string body = ExtractMethodBody(ReadSource("src", "TraversalRuntime.cs"),
                "public sealed class DdBurrowController");
            int dust = body.IndexOf("\"vfx_HitSparks\"", StringComparison.Ordinal);
            Assert.True(dust >= 0, "跨帧尘土不存在（口径丢失）");

            int gate = body.LastIndexOf("ShouldTouchLocalBody", dust, StringComparison.Ordinal);
            Assert.True(gate >= 0, "跨帧尘土前没有任何抑制门");
            Assert.True(IsInsideGateBlock(body, gate, dust), "跨帧尘土必须在快照门内");
            // 门内必须是快照字段，不得活读 SuppressFor / SuppressCasterAnim
            Assert.Contains("_suppressBodyMove", body.Substring(gate, dust - gate));
            Assert.DoesNotContain("SuppressFor", body.Substring(gate, dust - gate));
        }

        [Fact]
        public void BurrowBreakout_ExplosionAndRingStayUngated()
        {
            // 第一 clause：范围伤害伴随视觉（爆炸 + 震环）保留在门外（参照锤）
            string body = ExtractMethodBody(ReadSource("src", "TraversalRuntime.cs"),
                "internal static void ExecuteBurrowBreakout");
            int gate = body.IndexOf("ShouldTouchLocalBody", StringComparison.Ordinal);
            int boom = body.IndexOf("\"fx_dynamite_explosion\"", StringComparison.Ordinal);
            int ring = body.IndexOf("DdNovaRing.Spawn", StringComparison.Ordinal);
            Assert.True(boom >= 0 && ring >= 0, "落地爆炸/震环不存在");
            Assert.False(IsInsideGateBlock(body, gate, boom), "落地爆炸必须留在门外（对靶演出保留）");
            Assert.False(IsInsideGateBlock(body, gate, ring), "落地震环必须留在门外");
        }

        /// <summary>门控归属判定委托 tests/SourceLockKit.cs 单源（配平阶段跳过字面量/注释花括号）。前提：锚点行内不得出现字面量花括号——字符串 "{" 会让起点提前、块找不到（false），char '{' 会被当真实开块、块判得更大，两者都与本意不符；当前调用均满足该前提。</summary>
        private static bool IsInsideGateBlock(string body, int gateIndex, int needleIndex)
        {
            return SourceLockKit.IsInsideBracedBlock(body, gateIndex, needleIndex);
        }

        private static string ExtractMethodBody(string source, string signature)
        {
            // 单源实现见 tests/SourceLockKit.cs（花括号配对跳过字符串/注释/char 字面量）
            return SourceLockKit.ExtractMethodBody(source, signature);
        }

        private static string ReadSource(params string[] parts)
        {
            string path = Path.Combine(RepoRoot(), Path.Combine(parts));
            Assert.True(File.Exists(path), "找不到源文件：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static byte[] ReadDataFile(string name)
        {
            string path = Path.Combine(RepoRoot(), "data", name);
            Assert.True(File.Exists(path), "找不到数据文件：" + path);
            return File.ReadAllBytes(path);
        }

        private static string Decode(byte[] bytes)
        {
            return new UTF8Encoding(false).GetString(bytes);
        }
    }
}
