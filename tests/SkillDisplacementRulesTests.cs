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
    /// M8-08 位移家族参数运行时消费的 xUnit 契约：
    /// ① `distance_mode`（G15）三态解析与距离解算；
    /// ② `destination_mode`（G3 自身变体）四态解析；
    /// ③ 已探索校验纯判定（G2，D8=施法者探索为准）；
    /// ④ N12：枚举型投送参数键不再被「取值不是数字」误判；
    /// ⑤ G14④ 统一失败反馈文案映射与节流；
    /// ⑥ DSL 片段计划（hold:/seg:a,b）与 `back:` 的消费契约；
    /// ⑦ 基线零变化：505 行真实表 + 两引导技 W01_A02/W02_A09 逐行断言「缺省 = 旧行为」。
    /// </summary>
    public sealed class SkillDisplacementRulesTests
    {
        // ============================================================================================
        // ① G15 distance_mode 解析
        // ============================================================================================

        [Theory]
        [InlineData("fixed", SkillDistanceMode.Fixed)]
        [InlineData("FIXED", SkillDistanceMode.Fixed)]
        [InlineData(" fixed ", SkillDistanceMode.Fixed)]
        [InlineData("aim_point", SkillDistanceMode.AimPoint)]
        [InlineData("AimPoint", SkillDistanceMode.AimPoint)]
        [InlineData("aim-point", SkillDistanceMode.AimPoint)]
        [InlineData("to_target", SkillDistanceMode.ToTarget)]
        [InlineData("ToTarget", SkillDistanceMode.ToTarget)]
        [InlineData("to target", SkillDistanceMode.ToTarget)]
        public void TryParseDistanceMode_AcceptsWireAndLenientSpellings(string raw, SkillDistanceMode expected)
        {
            SkillDistanceMode mode;
            Assert.True(SkillDisplacementRules.TryParseDistanceMode(raw, out mode));
            Assert.Equal(expected, mode);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("nearest")]
        [InlineData("aim")]
        public void TryParseDistanceMode_RejectsUnknownOrEmpty(string raw)
        {
            SkillDistanceMode mode;
            Assert.False(SkillDisplacementRules.TryParseDistanceMode(raw, out mode));
            Assert.Equal(SkillDistanceMode.Fixed, mode);
        }

        [Theory]
        [InlineData(SkillDistanceMode.Fixed, "fixed")]
        [InlineData(SkillDistanceMode.AimPoint, "aim_point")]
        [InlineData(SkillDistanceMode.ToTarget, "to_target")]
        public void ToWire_DistanceMode_RoundTrips(SkillDistanceMode mode, string wire)
        {
            Assert.Equal(wire, SkillDisplacementRules.ToWire(mode));
            SkillDistanceMode parsed;
            Assert.True(SkillDisplacementRules.TryParseDistanceMode(wire, out parsed));
            Assert.Equal(mode, parsed);
        }

        // ============================================================================================
        // ② G3 destination_mode 解析
        // ============================================================================================

        [Theory]
        [InlineData("to_aim_point", SkillDestinationMode.ToAimPoint)]
        [InlineData("to_origin", SkillDestinationMode.ToOrigin)]
        [InlineData("to_caster", SkillDestinationMode.ToCaster)]
        // 尘 2026-12-09 推翻 C18：to_caster 全保留；plain 是 4c-2 新增的第八个线名
        [InlineData("to_marked_point_plain", SkillDestinationMode.ToMarkedPointPlain)]
        [InlineData("to_marked_point", SkillDestinationMode.ToMarkedPoint)]
        [InlineData("ToMarkedPoint", SkillDestinationMode.ToMarkedPoint)]
        [InlineData("tomarkedpoint", SkillDestinationMode.ToMarkedPoint)]
        public void TryParseDestinationMode_AcceptsFourStates(string raw, SkillDestinationMode expected)
        {
            SkillDestinationMode mode;
            Assert.True(SkillDisplacementRules.TryParseDestinationMode(raw, out mode));
            Assert.Equal(expected, mode);
        }

        [Theory]
        [InlineData("to_mark")]
        [InlineData("caster")]
        [InlineData("")]
        public void TryParseDestinationMode_RejectsUnknown(string raw)
        {
            SkillDestinationMode mode;
            Assert.False(SkillDisplacementRules.TryParseDestinationMode(raw, out mode));
        }

        [Theory]
        [InlineData(SkillDestinationMode.ToAimPoint, "to_aim_point")]
        [InlineData(SkillDestinationMode.ToOrigin, "to_origin")]
        [InlineData(SkillDestinationMode.ToCaster, "to_caster")]
        [InlineData(SkillDestinationMode.ToMarkedPointPlain, "to_marked_point_plain")]
        [InlineData(SkillDestinationMode.ToMarkedPoint, "to_marked_point")]
        public void ToWire_DestinationMode_RoundTrips(SkillDestinationMode mode, string wire)
        {
            Assert.Equal(wire, SkillDisplacementRules.ToWire(mode));
        }

        // ============================================================================================
        // ③ spec 解析：缺省 = 旧行为
        // ============================================================================================

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("distance=10")]
        [InlineData("distance=10;mode=shadow_dash;speed=20")]
        public void TryResolve_WithoutNewKeys_IsDefault(string deliveryParams)
        {
            SkillDisplacementSpec spec;
            string error;
            Assert.True(SkillDisplacementRules.TryResolve(deliveryParams, out spec, out error));
            Assert.Null(error);
            Assert.True(spec.IsDefault);
            Assert.False(spec.Teleports);
            Assert.Equal(SkillDistanceMode.Fixed, spec.DistanceMode);
        }

        [Fact]
        public void TryResolve_DistanceModeOnly_KeepsDashingAndMarksSpecNonDefault()
        {
            SkillDisplacementSpec spec;
            string error;
            Assert.True(SkillDisplacementRules.TryResolve("distance=12;distance_mode=to_target", out spec, out error));
            Assert.False(spec.IsDefault);
            Assert.True(spec.HasDistanceMode);
            Assert.False(spec.Teleports);
            Assert.Equal(SkillDistanceMode.ToTarget, spec.DistanceMode);
        }

        [Fact]
        public void TryResolve_DestinationMode_TurnsOnTeleportSemantics()
        {
            SkillDisplacementSpec spec;
            string error;
            Assert.True(SkillDisplacementRules.TryResolve("distance=12;destination_mode=to_origin", out spec, out error));
            Assert.True(spec.HasDestinationMode);
            Assert.True(spec.Teleports);
            Assert.Equal(SkillDestinationMode.ToOrigin, spec.DestinationMode);
        }

        [Fact]
        public void TryResolve_InvalidEnum_FailsWithHumanReadableError()
        {
            SkillDisplacementSpec spec;
            string error;
            Assert.False(SkillDisplacementRules.TryResolve("distance_mode=nearest", out spec, out error));
            Assert.Contains("distance_mode", error);
            Assert.Contains("fixed", error);

            Assert.False(SkillDisplacementRules.TryResolve("destination_mode=to_moon", out spec, out error));
            Assert.Contains("destination_mode", error);
            Assert.Contains("to_aim_point", error);
        }

        // ============================================================================================
        // ④ G15 距离解算
        // ============================================================================================

        [Fact]
        public void ResolveTravelDistance_Fixed_IgnoresAimAndTarget()
        {
            Assert.Equal(12f,
                SkillDisplacementRules.ResolveTravelDistance(SkillDistanceMode.Fixed, 12f, 3f, 5f, 1f), 3);
            Assert.Equal(12f,
                SkillDisplacementRules.ResolveTravelDistance(SkillDistanceMode.Fixed, 12f, -1f, -1f, 0f), 3);
        }

        [Fact]
        public void ResolveTravelDistance_AimPoint_ClampsToConfiguredMax()
        {
            // 鼠标只指了 4m → 走 4m
            Assert.Equal(4f,
                SkillDisplacementRules.ResolveTravelDistance(SkillDistanceMode.AimPoint, 12f, 4f, -1f, 0f), 3);
            // 鼠标指了 30m → 按 distance=12 截断
            Assert.Equal(12f,
                SkillDisplacementRules.ResolveTravelDistance(SkillDistanceMode.AimPoint, 12f, 30f, -1f, 0f), 3);
            // 没有瞄准点 → 退回固定最远
            Assert.Equal(12f,
                SkillDisplacementRules.ResolveTravelDistance(SkillDistanceMode.AimPoint, 12f, -1f, -1f, 0f), 3);
        }

        [Fact]
        public void ResolveTravelDistance_ToTarget_StopsBeforeContact()
        {
            // 目标 8m 外，胶囊+余量 1.2m → 走 6.8m
            Assert.Equal(6.8f,
                SkillDisplacementRules.ResolveTravelDistance(SkillDistanceMode.ToTarget, 12f, 0f, 8f, 1.2f), 3);
            // 目标很远 → 受 distance 上限截断
            Assert.Equal(12f,
                SkillDisplacementRules.ResolveTravelDistance(SkillDistanceMode.ToTarget, 12f, 0f, 40f, 1.2f), 3);
        }

        [Fact]
        public void ResolveTravelDistance_ToTargetWithoutTarget_FallsBackToAimThenMax()
        {
            Assert.Equal(5f,
                SkillDisplacementRules.ResolveTravelDistance(SkillDistanceMode.ToTarget, 12f, 5f, -1f, 1f), 3);
            Assert.Equal(12f,
                SkillDisplacementRules.ResolveTravelDistance(SkillDistanceMode.ToTarget, 12f, -1f, -1f, 1f), 3);
        }

        [Fact]
        public void ResolveTravelDistance_TinyOrZeroCap_IsZero()
        {
            Assert.Equal(0f, SkillDisplacementRules.ResolveTravelDistance(SkillDistanceMode.ToTarget, 12f, 0f, 0.5f, 1f), 3);
            Assert.Equal(0f, SkillDisplacementRules.ResolveTravelDistance(SkillDistanceMode.Fixed, 0f, 5f, 5f, 0f), 3);
        }

        // ============================================================================================
        // ⑤ G2 已探索校验
        // ============================================================================================

        [Fact]
        public void ShouldRejectUnexplored_OnlyAppliesToTeleportSemantics()
        {
            // 普通位移不校验（否则基线行为被改变）
            Assert.False(SkillDisplacementRules.ShouldRejectUnexplored(false, true, false));
            // 传送 + 已探索 → 放行
            Assert.False(SkillDisplacementRules.ShouldRejectUnexplored(true, true, true));
            // 传送 + 未探索 → 拒绝
            Assert.True(SkillDisplacementRules.ShouldRejectUnexplored(true, true, false));
            // 传送 + 拿不到 Minimap（专用服务器/非本地）→ 放行，不拿不可知当拒绝依据
            Assert.False(SkillDisplacementRules.ShouldRejectUnexplored(true, false, false));
        }

        // ============================================================================================
        // ⑥ N12：枚举型投送参数键不再被「不是数字」误判
        // ============================================================================================

        [Theory]
        [InlineData("distance_mode")]
        [InlineData("destination_mode")]
        [InlineData("pattern")]
        [InlineData("mode")]
        public void IsEnumParamKey_CoversDeliveryEnumKeys(string key)
        {
            Assert.True(SkillParamRules.IsEnumParamKey(key));
            // 枚举键既不是数值键也不是 0/1 开关键（三口径并列不重叠）
            Assert.False(SkillParamRules.IsNumericParamKey(key));
            Assert.False(SkillParamRules.IsFlagParamKey(key));
        }

        [Theory]
        [InlineData("radius")]
        [InlineData("lock_move")]
        [InlineData("stat")]
        // 退役批·R2b：别名键 `traversal_mode` 已退役（白名单摘除）⇒ 既不是枚举键也不再是任何键
        [InlineData("traversal_mode")]
        public void IsEnumParamKey_LeavesNumericAndFlagKeysAlone(string key)
        {
            Assert.False(SkillParamRules.IsEnumParamKey(key));
        }

        [Fact]
        public void TryValidateDeliveryParams_AcceptsEnumKeysOnDashMove()
        {
            SkillParamMap map;
            string error;
            Assert.True(SkillParamRules.TryParseDeliveryParams(
                SkillDelivery.DashMove,
                "distance=12;distance_mode=aim_point;destination_mode=to_aim_point",
                out map, out error), error);
        }

        [Fact]
        public void TryValidateDeliveryParams_RejectsInvalidEnumValueWithEnumWordList()
        {
            SkillParamMap map;
            string error;
            Assert.False(SkillParamRules.TryParseDeliveryParams(
                SkillDelivery.DashMove,
                "distance=12;distance_mode=nearest",
                out map, out error));
            Assert.Contains("distance_mode", error);
            Assert.Contains("fixed, aim_point, to_target", error);
            Assert.DoesNotContain("不是数字", error);
        }

        [Fact]
        public void TryValidateDeliveryParams_StillRejectsNonNumericValueOnNumericKey()
        {
            SkillParamMap map;
            string error;
            Assert.False(SkillParamRules.TryParseDeliveryParams(
                SkillDelivery.DashMove, "distance=far", out map, out error));
            Assert.Contains("distance", error);
        }

        [Fact]
        public void TryValidateDeliveryParams_StillRejectsUnknownModeTokens()
        {
            SkillParamMap map;
            string error;
            Assert.False(SkillParamRules.TryParseDeliveryParams(
                SkillDelivery.DashMove, "distance=12;mode=blink", out map, out error));
            Assert.Contains("sky_dive", error);
        }

        // ============================================================================================
        // ⑦ G14④ 统一施放失败反馈
        // ============================================================================================

        [Fact]
        public void Describe_AllReasonsProduceNonEmptyChineseText()
        {
            foreach (SkillCastFailure reason in Enum.GetValues(typeof(SkillCastFailure)))
            {
                string text = SkillCastFailureRules.Describe(reason, null);
                Assert.False(string.IsNullOrWhiteSpace(text));
                Assert.DoesNotContain("SkillCastFailure", text);
            }
        }

        [Fact]
        public void Compose_PrefixesSkillDisplayName()
        {
            Assert.Equal("剑气斩：魂力不足",
                SkillCastFailureRules.Compose("剑气斩", SkillCastFailure.NoSpirit, null));
            Assert.Equal("距离太远，再靠近一点（12.0m 外）",
                SkillCastFailureRules.Compose("", SkillCastFailure.OutOfRange, "12.0m 外"));
        }

        [Fact]
        public void ShouldReport_ThrottlesSameReasonButNotReasonSwitch()
        {
            // 首次必定提示
            Assert.True(SkillCastFailureRules.ShouldReport(SkillCastFailure.NoSpirit, SkillCastFailure.NoSpirit, false, 0f, 10f, 0.6f));
            // 同一原因窗口内 → 节流
            Assert.False(SkillCastFailureRules.ShouldReport(SkillCastFailure.NoSpirit, SkillCastFailure.NoSpirit, true, 10f, 10.3f, 0.6f));
            // 同一原因过了窗口 → 再提示
            Assert.True(SkillCastFailureRules.ShouldReport(SkillCastFailure.NoSpirit, SkillCastFailure.NoSpirit, true, 10f, 10.7f, 0.6f));
            // 原因变化 → 立即提示
            Assert.True(SkillCastFailureRules.ShouldReport(SkillCastFailure.OnCooldown, SkillCastFailure.NoSpirit, true, 10f, 10.1f, 0.6f));
        }

        [Fact]
        public void ShouldReport_BypassThrottle_AlwaysLetsTheReasonThrough()
        {
            // 片 10：0.6s 同原因节流会吞掉「落点被清掉」那句原因（玩家看不见的状态变更 ⇒ 必须每次告知）。
            // 同一个入参下 bypass 为 true / false 的结果必须相反——证明口子精确定向，而不是把节流整个关掉。
            Assert.True(SkillCastFailureRules.ShouldReport(
                SkillCastFailure.Unexplored, SkillCastFailure.Unexplored, true, 10f, 10.1f, 0.6f, bypassThrottle: true));
            Assert.False(SkillCastFailureRules.ShouldReport(
                SkillCastFailure.Unexplored, SkillCastFailure.Unexplored, true, 10f, 10.1f, 0.6f));
            // 首次 / 窗口外本来就该提示：bypass 与普通口径一致（不绕开其它判据）
            Assert.True(SkillCastFailureRules.ShouldReport(
                SkillCastFailure.Unexplored, SkillCastFailure.Unexplored, false, 0f, 10f, 0.6f, bypassThrottle: true));
            Assert.True(SkillCastFailureRules.ShouldReport(
                SkillCastFailure.Unexplored, SkillCastFailure.Unexplored, true, 10f, 10.7f, 0.6f, bypassThrottle: true));
            // 默认参 = 旧行为（全仓既有调用点零改动）
            Assert.True(SkillCastFailureRules.ShouldReport(SkillCastFailure.NoSpirit, SkillCastFailure.NoSpirit, false, 0f, 10f, 0.6f));
            Assert.False(SkillCastFailureRules.ShouldReport(SkillCastFailure.NoSpirit, SkillCastFailure.NoSpirit, true, 10f, 10.3f, 0.6f));
        }

        [Fact]
        public void WantsSound_OnlyForActionableFailures()
        {
            Assert.True(SkillCastFailureRules.WantsSound(SkillCastFailure.NoSpirit));
            Assert.True(SkillCastFailureRules.WantsSound(SkillCastFailure.Unexplored));
            Assert.False(SkillCastFailureRules.WantsSound(SkillCastFailure.Blocked));
            Assert.False(SkillCastFailureRules.WantsSound(SkillCastFailure.AlreadyThere));
        }

        // ============================================================================================
        // ⑧ DSL 片段计划（hold:/seg:a,b）与 back 消费契约
        // ============================================================================================

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("none")]
        [InlineData("-")]
        [InlineData("swing_longsword0")]
        [InlineData("swing_longsword0;dash:1.2;back:0.5")]
        public void ResolveClipPlan_WithoutHoldOrSegment_IsNone(string raw)
        {
            DdActionSpec spec = SkillActionParser.Parse(raw);
            DdAnimClipPlan plan = SkillActionParser.ResolveClipPlan(spec, 6f);
            Assert.False(plan.IsValid);
            Assert.Equal(DdAnimClipPlan.None.StateName, plan.StateName);
        }

        [Fact]
        public void ResolveClipPlan_Segment_ProducesLoopingRange()
        {
            DdActionSpec spec = SkillActionParser.Parse("atgeir_secondary,seg:0.2,0.8");
            DdAnimClipPlan plan = SkillActionParser.ResolveClipPlan(spec, 6f);

            Assert.True(plan.IsValid);
            Assert.Equal("atgeir_secondary", plan.StateName);
            Assert.True(plan.Loops);
            Assert.False(plan.Freezes);
            Assert.Equal(0.2f, plan.StartNorm, 3);
            Assert.Equal(0.8f, plan.EndNorm, 3);
            Assert.Equal(6f, plan.DurationSeconds, 3);
        }

        [Fact]
        public void ResolveClipPlan_Hold_FreezesAtNormalizedTime()
        {
            DdActionSpec spec = SkillActionParser.Parse("swing_longsword2;hold:0.95");
            DdAnimClipPlan plan = SkillActionParser.ResolveClipPlan(spec, 15f);

            Assert.True(plan.IsValid);
            Assert.True(plan.Freezes);
            Assert.False(plan.Loops);
            Assert.Equal(0.95f, plan.StartNorm, 3);
            Assert.Equal(15f, plan.DurationSeconds, 3);
        }

        [Fact]
        public void ResolveClipPlan_SegmentWinsOverHold_AndTinyRangeIsWidened()
        {
            DdActionSpec spec = SkillActionParser.Parse("sword0;hold:0.4;seg:0.5,0.52");
            DdAnimClipPlan plan = SkillActionParser.ResolveClipPlan(spec, 0f);

            Assert.True(plan.Loops);
            Assert.False(plan.Freezes);
            Assert.True(plan.EndNorm > plan.StartNorm + 0.05f);
            // duration=0 → 走缺省时长
            Assert.Equal(SkillActionParser.DefaultClipSeconds, plan.DurationSeconds, 3);
        }

        [Fact]
        public void ResolveClipPlan_ClampsNormalizedTimes()
        {
            DdActionSpec spec = SkillActionParser.Parse("sword0;hold:3");
            DdAnimClipPlan plan = SkillActionParser.ResolveClipPlan(spec, 2f);
            Assert.InRange(plan.StartNorm, 0f, 1f);
        }

        [Fact]
        public void Parse_Back_IsParsedIntoSpecSoConsumerCanReadIt()
        {
            // 消费端契约：back 值必须能从 DdActionSpec 直接取到（此前解析进 r.Back 却恒传 0）
            DdActionSpec spec = SkillActionParser.Parse("swing_longsword0;back:1.5");
            Assert.Equal(1.5f, spec.Back, 3);
            Assert.Equal(0f, spec.Dash, 3);
        }

        // ============================================================================================
        // ⑨ 基线零变化：真实 505 行 + 两引导技
        // ============================================================================================

        [Fact]
        public void Baseline505Rows_AllResolveToDefaultDisplacementSpec()
        {
            List<ActiveSkillRowV2> rows = ParseActiveRows();
            Assert.Equal(505, rows.Count);

            var nonDefault = new List<string>();
            var erroring = new List<string>();
            foreach (ActiveSkillRowV2 row in rows)
            {
                SkillDisplacementSpec spec;
                string error;
                if (!SkillDisplacementRules.TryResolve(row.DeliveryParams, out spec, out error))
                {
                    erroring.Add(row.SkillId + ": " + error);
                    continue;
                }
                if (!spec.IsDefault) nonDefault.Add(row.SkillId);
            }

            Assert.Empty(erroring);
            // m8-s07-meteor 片 4（回退）：S07_A03 已变回「青焰腾跃」⇒ 基线 505 行里**再没有任何**
            // 带 `destination_mode` 的行（地图选点传送的位移规格现在只由真身槽机制合成，见
            // `SkillDisplacementRules.MechanicMarkedPointTeleportSpec`）——本锁恢复为原「505 行零变化」口径。
            Assert.Empty(nonDefault);
        }

        [Fact]
        public void Baseline505Rows_NoneNeedsArming()
        {
            // m8-s07-meteor 片 4：陨石天降从普通魂技链**整体移出**（只进真身槽 3）⇒ 基线里不再有任何
            // 声明 `map_point=1` 的行 ⇒ 普通链的武装态入口（`SkillMapPointRules.NeedsArming`）对 505 行**恒不触发**。
            // 保留这条锁的意义：通用能力不删（未来 CUST_ 定义可用），但绝不能因为回退不净而在普通第 3 魂技上误触发。
            List<ActiveSkillRowV2> rows = ParseActiveRows();
            Assert.Equal(505, rows.Count);
            for (int i = 0; i < rows.Count; i++)
            {
                Assert.False(rows[i].TargetParams.GetRaw("map_point") == "1",
                    rows[i].SkillId + " 不得声明 map_point=1（陨石天降只进真身）");
            }

            ActiveSkillRowV2 s07a03 = rows.Find(r => r.SkillId == "S07_A03");
            Assert.NotNull(s07a03);
            Assert.False(s07a03.TargetParams.Has("map_point"));
            bool declaresMapPoint = s07a03.TargetParams.GetRaw("map_point") == "1";
            Assert.False(declaresMapPoint, "S07_A03 已回退为「青焰腾跃」⇒ 不得再声明地图选点");
            Assert.False(SkillMapPointRules.NeedsArming(declaresMapPoint, false),
                "S07_A03 已回退 ⇒ 再不会把玩家带进选点态");
        }

        [Theory]
        [InlineData("W01_A02")]
        [InlineData("W02_A09")]
        public void BaselineChannelSkills_AnimSpecYieldsNoClipAndNoBack(string skillId)
        {
            Dictionary<string, SkillPresentationRowV2> pres = ParsePresentationRows();
            SkillPresentationRowV2 row;
            Assert.True(pres.TryGetValue(skillId, out row), skillId + " 不在表现表里");

            DdActionSpec spec = SkillActionParser.Parse(row.AnimSpec);
            Assert.False(spec.Hold);
            Assert.False(spec.Segment);
            Assert.Equal(0f, spec.Back, 3);
            Assert.False(SkillActionParser.ResolveClipPlan(spec, 6f).IsValid);
        }

        [Fact]
        public void BaselineDashSkills_KeepFixedDistanceSemantics()
        {
            List<ActiveSkillRowV2> rows = ParseActiveRows();
            int dashRows = 0;
            foreach (ActiveSkillRowV2 row in rows)
            {
                if (row.Delivery != SkillDelivery.DashMove) continue;
                dashRows++;

                SkillDisplacementSpec spec;
                string error;
                Assert.True(SkillDisplacementRules.TryResolve(row.DeliveryParams, out spec, out error), row.SkillId + ": " + error);

                float configured = TraversalRules.ResolveMaxDistance(
                    row.DeliveryParams.TryGetFloat("distance", out float d) ? d : 0f);
                // 缺省 → 固定最远，与旧实现 Mathf.Max(0.5f, DashDistance) 同口径
                Assert.Equal(configured,
                    SkillDisplacementRules.ResolveTravelDistance(SkillDistanceMode.Fixed, configured, 3f, 4f, 1f), 3);
            }
            Assert.True(dashRows > 0, "基线应当存在 dash_move 行");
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

        private static Dictionary<string, SkillPresentationRowV2> ParsePresentationRows()
        {
            var errors = new List<string>();
            List<SkillPresentationRowV2> rows = SkillCsvV2Parser.ParsePresentationCsv(
                Decode(ReadDataFile("skill_presentation.csv")), "skill_presentation.csv", errors);
            Assert.Empty(errors);

            var byId = new Dictionary<string, SkillPresentationRowV2>(StringComparer.Ordinal);
            foreach (SkillPresentationRowV2 row in rows) byId[row.SkillId] = row;
            return byId;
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
