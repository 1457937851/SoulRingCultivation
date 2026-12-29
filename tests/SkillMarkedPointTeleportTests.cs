using System;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// m8-s07-meteor 片 2（CSV 替换「陨石天降」+ 地图选点距离收口放宽）、片 2.1 修正单、片 9（取消距离上限）的回归锁。
    ///
    /// 锁三层：
    /// <list type="number">
    /// <item><b>常量锁</b>：0.5m 落地补量与「没有上限」的唯一表达（`UnboundedDistanceMeters` = +∞）是 Core 出厂常量
    ///   （不是宿主层的散写数字）；片 9 取消 500m 之后，Core 位移规则文件里禁再出现任何有限上限。</item>
    /// <item><b>行为锁</b>：`ResolveTeleportMaxDistance` / `IsMarkedPointTeleport` /
    ///   <c>JudgeMarkedPointLanding</c> 真值表——落点各道门与「任意有限距离放行 / 脏距离拒」全在 Core，宿主只取数
    ///   （片 2.1 / 红队 A4：旧写法把判定写宿主里，反转 IsAreaReady / 埋地 0.5m / 距离门 三组变异全绿）。</item>
    /// <item><b>接线锁（源码锁）</b>：宿主层真的按判据分流了（放宽上限 / 跳过 0.5m 步进走廊 / 传送后钉摔伤基准 /
    ///   载荷结算之后才消费落点），且**非**地图选点路径的走廊扫掠原样保留。源码锁一律先剔注释再匹配。</item>
    /// </list>
    /// </summary>
    public sealed class SkillMarkedPointTeleportTests
    {
        // ============================================================================================
        // ① 常量锁
        // ============================================================================================

        [Fact]
        public void UnboundedDistance_IsPositiveInfinity_AndIsTheOnlyCap()
        {
            // 片 9（2026-12-03 尘拍板「取消上限」）：地图选点的距离「上限」= +∞（不限距离），单源在 Core。
            Assert.True(float.IsPositiveInfinity(SkillDisplacementRules.UnboundedDistanceMeters));
            // 反锁：Core 位移规则文件里不许再出现有限上限字面量或旧常量名（防「取消上限」被静默改回来）
            string rules = StripComments(ReadSource("src", "Core", "SkillDisplacementRules.cs"));
            Assert.DoesNotContain("500f", rules);
            Assert.DoesNotContain("MapPointTeleportMaxDistanceMeters", rules);
        }

        [Fact]
        public void MapPointLandingHeightOffset_MatchesVanillaDistantTeleportFallback()
        {
            // 原版 Player.UpdateTeleport 的 distant 兜底是 GetSolidHeight + 0.5f（反编译 Player.cs:5988-5993）
            Assert.Equal(0.5f, SkillDisplacementRules.MapPointLandingHeightOffsetMeters, 3);
        }

        [Fact]
        public void ResolveMarkedPointLandingY_IsGroundPlusOffset_SingleFormula()
        {
            // 片 2.1 / 红队 A4「埋地 0.5m」变异的出点：落地高度只有这一个算式，宿主不得自己加
            Assert.Equal(100.5f, SkillDisplacementRules.ResolveMarkedPointLandingY(100f), 3);
            Assert.Equal(-0.5f, SkillDisplacementRules.ResolveMarkedPointLandingY(-1f), 3);
            Assert.Equal(SkillDisplacementRules.MapPointLandingHeightOffsetMeters,
                SkillDisplacementRules.ResolveMarkedPointLandingY(0f), 3);
        }

        // ============================================================================================
        // ② 行为锁：距离上限放宽只服务地图选点
        // ============================================================================================

        [Theory]
        // 非地图选点（瞄准点 / 起点 / 施法者 / 回退瞄准点）：40m 收口逐值可复现，一个字节都没改
        [InlineData(40f, false, 40f)]
        [InlineData(12f, false, 12f)]
        [InlineData(1f, false, 1f)]
        public void ResolveTeleportMaxDistance_NonMarkedPointPathIsUntouched(float configured, bool marked, float expected)
        {
            Assert.Equal(expected, SkillDisplacementRules.ResolveTeleportMaxDistance(configured, marked), 3);
        }

        [Theory]
        [InlineData(40f)]
        [InlineData(12f)]
        [InlineData(60f)]
        [InlineData(500f)]
        public void ResolveTeleportMaxDistance_MarkedPointPathHasNoCap(float configured)
        {
            // 片 9：`distance` 不再是地图选点路径的截断权威（+∞ ⇒ 宿主共用截断式恒不生效）
            Assert.True(float.IsPositiveInfinity(SkillDisplacementRules.ResolveTeleportMaxDistance(configured, true)));
            Assert.Equal(SkillDisplacementRules.UnboundedDistanceMeters,
                SkillDisplacementRules.ResolveTeleportMaxDistance(configured, true));
        }

        [Fact]
        public void ResolveTeleportMaxDistance_CoversFullTraversalClampRange()
        {
            // 共享收口 TraversalRules.ResolveMaxDistance 的四个边界值（0/Inf/999/0.1）先收口、再分流：
            // 非地图选点必须与收口结果逐字节一致，地图选点恒无上限。
            float[] configured = { 0f, float.PositiveInfinity, 999f, 0.1f };
            for (int i = 0; i < configured.Length; i++)
            {
                float clamped = TraversalRules.ResolveMaxDistance(configured[i]);
                Assert.Equal(clamped, SkillDisplacementRules.ResolveTeleportMaxDistance(clamped, false), 3);
                Assert.True(float.IsPositiveInfinity(SkillDisplacementRules.ResolveTeleportMaxDistance(clamped, true)));
            }
        }

        [Theory]
        [InlineData(true, SkillDestinationMode.ToMarkedPoint, true)]
        // 有选点但目的地不是标记点（如 to_aim_point）：不放宽（否则「顺手点了地图」会让瞄准点传送也不封顶）
        [InlineData(true, SkillDestinationMode.ToAimPoint, false)]
        [InlineData(true, SkillDestinationMode.ToOrigin, false)]
        [InlineData(true, SkillDestinationMode.ToCaster, false)]
        [InlineData(true, SkillDestinationMode.ToThrowMark, false)]
        [InlineData(true, SkillDestinationMode.None, false)]
        // 目的地是标记点但**没有**选点（片 3 起直接拒，判据互补不相交）：不放宽
        [InlineData(false, SkillDestinationMode.ToMarkedPoint, false)]
        [InlineData(false, SkillDestinationMode.ToAimPoint, false)]
        public void IsMarkedPointTeleport_RequiresBothMarkedModeAndActualPoint(
            bool hasMapPoint, SkillDestinationMode mode, bool expected)
        {
            Assert.Equal(expected, SkillDisplacementRules.IsMarkedPointTeleport(hasMapPoint, mode));
        }

        [Fact]
        public void IsMarkedPointTeleport_AgreesWithEffectiveDestinationFallback()
        {
            // 单源一致性：`to_marked_point` + 无选点 ⇒ ResolveEffectiveDestination 回退瞄准点 ⇒ 必然不放宽；
            // 判据两处若各写一份，这条会在「回退路径被误放宽」时先红。
            bool fellBack;
            SkillDestinationMode effective = SkillDisplacementRules.ResolveEffectiveDestination(
                SkillDestinationMode.ToMarkedPoint, false, out fellBack);
            Assert.True(fellBack);
            Assert.False(SkillDisplacementRules.IsMarkedPointTeleport(false, effective));

            SkillDestinationMode effectiveWithMark = SkillDisplacementRules.ResolveEffectiveDestination(
                SkillDestinationMode.ToMarkedPoint, true, out fellBack);
            Assert.False(fellBack);
            Assert.True(SkillDisplacementRules.IsMarkedPointTeleport(true, effectiveWithMark));
        }

        // ============================================================================================
        // ③ 落点六道门真值表（片 2.1 / 红队 A4：判据下沉 Core，宿主只取数）
        //     放行基线：地面 100m / 水面哨兵（无水）/ 已探索 / 区块就绪 / 距离 60m
        // ============================================================================================

        private const float NoWater = SkillDashPhysicsRules.NoWaterLevel;

        private static MarkedPointLandingVerdict Judge(
            bool hasMapPoint = true,
            SkillDestinationMode mode = SkillDestinationMode.ToMarkedPoint,
            float distance = 60f,
            bool casterIndoors = false,
            bool minimapKnown = true,
            bool explored = true,
            bool areaReady = true,
            bool hasGround = true,
            float groundY = 100f,
            float waterLevel = NoWater,
            bool distantTeleportAllowed = false)
        {
            return SkillDisplacementRules.JudgeMarkedPointLanding(
                hasMapPoint, mode, distance, casterIndoors, minimapKnown, explored, areaReady,
                distantTeleportAllowed, hasGround, groundY, waterLevel);
        }

        [Fact]
        public void Judge_AllGatesOpen_AllowsAndReturnsGroundPlusOffset()
        {
            MarkedPointLandingVerdict v = Judge();
            Assert.True(v.Allowed);
            Assert.Equal(MarkedPointLandingRejection.None, v.Rejection);
            Assert.Equal(100.5f, v.LandingY, 3);
        }

        [Theory]
        [InlineData(false, SkillDestinationMode.ToMarkedPoint)]   // 无选点
        [InlineData(true, SkillDestinationMode.ToAimPoint)]       // 有选点但走瞄准点
        [InlineData(true, SkillDestinationMode.ToOrigin)]
        [InlineData(true, SkillDestinationMode.ToCaster)]
        [InlineData(true, SkillDestinationMode.ToThrowMark)]
        [InlineData(true, SkillDestinationMode.None)]
        public void Judge_NonMarkedPointTeleports_AreNotJudgedHere(bool hasMapPoint, SkillDestinationMode mode)
        {
            // 其余三类传送/普通位移不归本函数管：即使其它输入是「坏」的（室内/未探索/无地面）也必须放行，
            // 否则会给旧路径凭空加拒绝（零回归硬要求）。
            MarkedPointLandingVerdict v = Judge(hasMapPoint, mode, casterIndoors: true, areaReady: false, hasGround: false);
            Assert.True(v.Allowed);
            Assert.True(float.IsNaN(v.LandingY), "非地图选点路径不消费落地高度（应为 NaN，防被误用）");
        }

        [Fact]
        public void Judge_CasterIndoors_Rejected_EvenWhenEverythingElseIsFine()
        {
            // 片 2.1 / 红队 S2：地图点 y=0，室内（y>3000 偏移域）施法必然跳域 ⇒ 整条拒
            MarkedPointLandingVerdict v = Judge(casterIndoors: true);
            Assert.False(v.Allowed);
            Assert.Equal(MarkedPointLandingRejection.CasterIndoors, v.Rejection);
            Assert.True(float.IsNaN(v.LandingY));
        }

        [Theory]
        [InlineData(60f)]
        [InlineData(500f)]     // 旧上限恰好值
        [InlineData(500.01f)]  // 旧上限 +1cm：片 9 起照样放行（不截断、不拒绝）
        [InlineData(501f)]
        [InlineData(5000f)]    // 跨大陆量级
        [InlineData(21000f)]   // 世界对角量级
        [InlineData(float.MaxValue)]
        public void Judge_AnyFiniteDistance_IsAllowed(float distance)
        {
            // 片 9（尘 2026-12-03 拍板「取消上限」）：地图上任何已探索亮区都能去 —— 落点判据不再有距离门，
            // 也绝不把落点截断成「上限处的一块地」（片 2.1 / 红队 B2 的原意保住：要么精确落点，要么拒绝）。
            MarkedPointLandingVerdict v = Judge(distance: distance);
            Assert.True(v.Allowed, "任意有限距离都必须放行，实际拒绝原因=" + v.Rejection);
            Assert.Equal(MarkedPointLandingRejection.None, v.Rejection);
            // 落地高度只由地面高决定，与距离无关（距离不参与 y）
            Assert.Equal(100.5f, v.LandingY, 3);
        }

        [Theory]
        [InlineData(float.NaN)]
        [InlineData(float.PositiveInfinity)]
        [InlineData(float.NegativeInfinity)]
        public void Judge_DirtyDistance_IsRejected_AndNeverGuessedAsLanding(float distance)
        {
            // 脏数据仍拒（防 NaN/∞ 落点）；片 9 只删了「> 上限」那条，不是把脏数据也放进来
            MarkedPointLandingVerdict v = Judge(distance: distance);
            Assert.False(v.Allowed);
            Assert.Equal(MarkedPointLandingRejection.InvalidDistance, v.Rejection);
            Assert.True(float.IsNaN(v.LandingY), "拒绝时不得给出任何落点高度");
            // 复用既有 OutOfRange 码：已有「距离太远，再靠近一点」人话 + 响铃 + 自动清点（不另造原因文案）
            Assert.Equal(SkillCastFailure.OutOfRange, SkillDisplacementRules.FailureFor(v.Rejection));
            Assert.Null(SkillDisplacementRules.DetailFor(v.Rejection));
        }

        [Theory]
        [InlineData(true, false, false)]   // Minimap 可读 + 未探索 ⇒ 拒
        [InlineData(true, true, true)]     // 已探索 ⇒ 放
        [InlineData(false, false, true)]   // 判不了（专用服务器/非本地玩家）⇒ 放（不拿不可知数据当拒绝依据）
        public void Judge_Unexplored_ReusesG2Predicate(bool minimapKnown, bool explored, bool allowed)
        {
            MarkedPointLandingVerdict v = Judge(minimapKnown: minimapKnown, explored: explored);
            Assert.Equal(allowed, v.Allowed);
            if (!allowed) Assert.Equal(MarkedPointLandingRejection.Unexplored, v.Rejection);
        }

        [Fact]
        public void Judge_AreaNotReady_Rejected()
        {
            MarkedPointLandingVerdict v = Judge(areaReady: false);
            Assert.False(v.Allowed);
            Assert.Equal(MarkedPointLandingRejection.AreaNotReady, v.Rejection);
        }

        [Theory]
        [InlineData(false, 0f)]            // 取不到地面高
        [InlineData(true, float.NaN)]      // 取到了但是 NaN（脏值不当地面）
        public void Judge_NoGround_Rejected_DoesNotGuessHeight(bool hasGround, float groundY)
        {
            MarkedPointLandingVerdict v = Judge(hasGround: hasGround, groundY: groundY);
            Assert.False(v.Allowed);
            Assert.Equal(MarkedPointLandingRejection.NoGround, v.Rejection);
        }

        [Theory]
        [InlineData(10f, 30f, false)]   // 地面 10 / 水面 30 ⇒ 深 20m，拒
        [InlineData(29.9f, 30f, true)]  // 深 0.1m，膝深以内 ⇒ 放
        [InlineData(30f, 30f, true)]    // 与水面齐平 ⇒ 放
        [InlineData(10f, NoWater, true)]// 没水（哨兵）⇒ 放
        public void Judge_Underwater_UsesKneeDepthGate(float groundY, float waterLevel, bool allowed)
        {
            MarkedPointLandingVerdict v = Judge(groundY: groundY, waterLevel: waterLevel);
            Assert.Equal(allowed, v.Allowed);
            if (!allowed) Assert.Equal(MarkedPointLandingRejection.Underwater, v.Rejection);
        }

        [Theory]
        [InlineData(true, true, true, true, false)]      // 室内优先于一切
        [InlineData(false, false, true, true, false)]    // 脏距离优先于区块就绪
        [InlineData(false, true, false, true, true)]     // 区块未就绪（前两门已放行）
        public void Judge_GatePriority_IsIndoorsThenDirtyDistanceThenArea(
            bool indoors, bool cleanDistance, bool areaReady, bool explored, bool expectAreaRejection)
        {
            // 优先级本身也是语义：换序会让玩家看到错的提示（例如室内却说「区域没加载」）。
            // 片 9：距离门只剩「脏数据」这一种（900m 现在是**合法**距离，不能再当拒绝输入用）
            MarkedPointLandingVerdict v = Judge(
                distance: cleanDistance ? 900f : float.NaN, casterIndoors: indoors, areaReady: areaReady, explored: explored);
            Assert.False(v.Allowed);
            if (indoors) Assert.Equal(MarkedPointLandingRejection.CasterIndoors, v.Rejection);
            else if (!cleanDistance) Assert.Equal(MarkedPointLandingRejection.InvalidDistance, v.Rejection);
            else Assert.Equal(MarkedPointLandingRejection.AreaNotReady, v.Rejection);
            Assert.Equal(expectAreaRejection, v.Rejection == MarkedPointLandingRejection.AreaNotReady);
        }

        // ============================================================================================
        // ④ 拒绝原因 → 失败码/文案单源映射
        // ============================================================================================

        [Theory]
        [InlineData(MarkedPointLandingRejection.CasterIndoors, SkillCastFailure.InteriorBlocked)]
        [InlineData(MarkedPointLandingRejection.InvalidDistance, SkillCastFailure.OutOfRange)]
        [InlineData(MarkedPointLandingRejection.Unexplored, SkillCastFailure.Unexplored)]
        [InlineData(MarkedPointLandingRejection.AreaNotReady, SkillCastFailure.TargetAreaNotReady)]
        [InlineData(MarkedPointLandingRejection.NoGround, SkillCastFailure.TargetAreaNotReady)]
        [InlineData(MarkedPointLandingRejection.Underwater, SkillCastFailure.Blocked)]
        public void FailureFor_MapsEachRejection(MarkedPointLandingRejection rejection, SkillCastFailure expected)
        {
            Assert.Equal(expected, SkillDisplacementRules.FailureFor(rejection));
        }

        [Fact]
        public void DetailFor_NeverCarriesADistanceCap()
        {
            // 片 9：上限取消 ⇒ 脏距离这条**不拼任何上限数字**（拼一个已不存在的 500.0m 就是谎报）
            Assert.Null(SkillDisplacementRules.DetailFor(MarkedPointLandingRejection.InvalidDistance));
            foreach (MarkedPointLandingRejection rejection in Enum.GetValues(typeof(MarkedPointLandingRejection)))
            {
                string detail = SkillDisplacementRules.DetailFor(rejection);
                if (detail == null) continue;
                Assert.DoesNotContain("上限", detail);
                Assert.DoesNotContain("500", detail);
            }
            Assert.NotNull(SkillDisplacementRules.DetailFor(MarkedPointLandingRejection.NoGround));
            Assert.NotNull(SkillDisplacementRules.DetailFor(MarkedPointLandingRejection.Underwater));
            Assert.Null(SkillDisplacementRules.DetailFor(MarkedPointLandingRejection.AreaNotReady));
            Assert.Null(SkillDisplacementRules.DetailFor(MarkedPointLandingRejection.CasterIndoors));
        }

        [Fact]
        public void Rejections_ProducePlayerFacingText()
        {
            foreach (MarkedPointLandingRejection rejection in Enum.GetValues(typeof(MarkedPointLandingRejection)))
            {
                if (rejection == MarkedPointLandingRejection.None) continue;
                SkillCastFailure failure = SkillDisplacementRules.FailureFor(rejection);
                string text = SkillCastFailureRules.Describe(failure, SkillDisplacementRules.DetailFor(rejection));
                Assert.False(string.IsNullOrWhiteSpace(text));
                Assert.DoesNotContain("SkillCastFailure", text);
            }
        }

        [Fact]
        public void InteriorBlocked_HasPlayerFacingText_AndRings()
        {
            string text = SkillCastFailureRules.Describe(SkillCastFailure.InteriorBlocked, null);
            Assert.Contains("室内", text);
            Assert.True(SkillCastFailureRules.WantsSound(SkillCastFailure.InteriorBlocked),
                "室内拒绝 = 走出去就能成功，属于「改变操作」类失败，必须响铃");
        }

        [Fact]
        public void TargetAreaNotReady_HasPlayerFacingText_AndRings()
        {
            // 片 2.1 / 红队 A5：原先误放「不响」组，与它自己的判据表（改变操作就成功 ⇒ 响）矛盾
            string text = SkillCastFailureRules.Describe(SkillCastFailure.TargetAreaNotReady, null);
            Assert.Contains("区域", text);
            Assert.True(SkillCastFailureRules.WantsSound(SkillCastFailure.TargetAreaNotReady),
                "区块未加载 = 靠近一点就能成功，必须响铃");
        }

        // ============================================================================================
        // ⑤ 接线锁：宿主按判据分流（放宽上限 / 跳过走廊 / 钉摔伤基准 / 载荷后才消费）
        // ============================================================================================

        [Fact]
        public void ExecuteDashMove_UsesSingleSourceCap_PinsFallDamage_AndConsumesAfterPayloads()
        {
            // m14-s06-queen：位移主体已从 `ExecuteDashMove` 抽到共用内核 `ExecuteResolvedDashMove`
            // （真身闪烁复用同一条链，禁第二份位移数学）⇒ 本锁改锚到内核，断言面逐条不变。
            string body = ExtractMethodBody(StripComments(ReadSource("src", "TraversalRuntime.cs")),
                "private static bool ExecuteResolvedDashMove(");

            // 入口仍存在且仍走同一内核（防「抽出去了但没人调」）
            string entry = ExtractMethodBody(StripComments(ReadSource("src", "TraversalRuntime.cs")),
                "public static bool ExecuteDashMove(");
            Assert.Contains("ExecuteResolvedDashMove(ctx, spec", entry);

            // 判据与上限都从 Core 单源取（禁在宿主层写 500 / 40 字面量，也禁把 usesMarkedPoint 错传成常量）
            Assert.Contains("SkillDisplacementRules.IsMarkedPointTeleport", body);
            Assert.Contains("SkillDisplacementRules.ResolveTeleportMaxDistance(configuredMax, markedPointTeleport)", body);
            Assert.DoesNotContain("500f", body);
            // 收口后的预算真的被递进落点解算（而不是只算一遍丢掉）
            Assert.Contains("ResolveDisplacementTarget(ctx, spec, startPos, dir, travelCap", body);

            int move = body.IndexOf("SkillDashSweep.MoveCharacterSafely(caster, finalPos)", StringComparison.Ordinal);
            int pin = body.IndexOf("CharacterAirAltitude.PinToCurrentHeight(caster)", StringComparison.Ordinal);
            int payload = body.IndexOf("ApplyDashPayloads", StringComparison.Ordinal);
            int consume = body.IndexOf("MapPointPickRuntime.TryConsumeOnCast()", StringComparison.Ordinal);
            int clear = body.IndexOf("SkillTargetProvider.SetMapPoint(null)", StringComparison.Ordinal);
            int begin = body.IndexOf("MeteorDescentRuntime.TryBegin(", StringComparison.Ordinal);

            Assert.True(move >= 0, "ExecuteDashMove 缺少本体位移调用（兜底直写路径）");
            // 片 2.1 / 红队 S1：传送后必须钉摔伤基准（不钉 = 下坡传送满摔伤），且必须在位移之后
            Assert.True(pin > move, "钉摔伤基准必须在 MoveCharacterSafely 之后（否则钉的还是旧高度）");
            // 兜底直写路径（非地图选点 / 试放抑制 / 演出起不来）零变化：位移 → 钉高 → 载荷结算
            Assert.True(payload > pin, "载荷结算在钉高之后");

            // 片 3：地图选点路径先交给陨石演出控制器，且**发起即消费**落点（不等到落地：
            // 演出期间玩家已经花掉了这个落点，否则能反复砸同一块地刷伤害）
            Assert.True(begin >= 0, "地图选点路径必须交给陨石演出控制器");
            Assert.True(consume > begin, "演出接管后必须立即消费落点");
            Assert.True(clear > consume, "清点必须跟在解武装之后（同一次成功施放的两步）");
        }

        [Fact]
        public void CharacterAirAltitude_IsTheOnlyReflectionOfMaxAirAltitude()
        {
            // 片 2.1 / 红队 S1：飞行降落缓冲与传送链写同一个原版字段 ⇒ 字段名/写入语义必须单源
            string shared = StripComments(ReadSource("src", "CharacterAirAltitude.cs"));
            Assert.Contains("\"m_maxAirAltitude\"", shared);
            Assert.Contains("internal static void PinToCurrentHeight(", shared);

            string flight = StripComments(ReadSource("src", "TrueBodyFlight.cs"));
            Assert.DoesNotContain("\"m_maxAirAltitude\"", flight);   // 字段名字面量只许出现在共享文件
            Assert.Contains("MaxAirAltitudeField = CharacterAirAltitude.Field;", flight);
            Assert.Contains("CharacterAirAltitude.PinToCurrentHeight(player);", flight);

            string runtime = StripComments(ReadSource("src", "TraversalRuntime.cs"));
            Assert.DoesNotContain("\"m_maxAirAltitude\"", runtime);
            Assert.Contains("CharacterAirAltitude.PinToCurrentHeight(caster)", runtime);
        }

        [Fact]
        public void ResolveDisplacementTarget_MarkedPointSkipsCorridorSweep_OtherPathsKeepIt()
        {
            string body = ExtractMethodBody(StripComments(ReadSource("src", "TraversalRuntime.cs")),
                "private static bool ResolveDisplacementTarget(");

            int branch = body.IndexOf("if (markedPointTeleport)", StringComparison.Ordinal);
            int endpoint = body.IndexOf("TryApproveMarkedPointLanding(ctx, spec, startPos, dest, rawWanted,",
                StringComparison.Ordinal);
            int sweep = body.IndexOf("ResolveSafeGroundedDestination(caster, startPos, flat.normalized", StringComparison.Ordinal);

            Assert.True(branch >= 0, "传送分支缺少地图选点判据");
            Assert.True(endpoint > branch, "地图选点分支必须调落点校验");
            Assert.True(sweep > endpoint, "非地图选点路径必须仍然走 0.5m 步进走廊（零回归）");
            // 两条路径必须在同一个 if/else 里互斥：落点校验之后到走廊扫掠之间只能是 else 分支
            string between = body.Substring(endpoint, sweep - endpoint);
            Assert.Contains("else", between);
            // 旧路径的「已探索门」必须还在（地图选点侧由 Core 判据统一判，语义相同）
            Assert.Contains("SkillDisplacementRules.ShouldRejectUnexplored(true, known, explored)", body);
        }

        [Fact]
        public void MarkedPointLanding_HostOnlyGathersData_DecisionStaysInCore()
        {
            string body = ExtractMethodBody(StripComments(ReadSource("src", "TraversalRuntime.cs")),
                "private static bool TryApproveMarkedPointLanding(");

            // 取数面：原版现成 API（反射/现成）
            Assert.Contains("TryIsAreaExplored(dest", body);
            Assert.Contains("ZNetScene.instance != null && ZNetScene.instance.IsAreaReady(dest)", body);
            Assert.DoesNotContain("!ZNetScene.instance.IsAreaReady", body);       // 反转判据的变异出点
            // 片 3：地面高改三档回落（物理实测 → 高度图 → 世界噪声），物理那一档在 helper 里
            Assert.Contains("TryResolveLandingGroundHeight(dest, areaReady, out groundY)", body);
            Assert.Contains("ResolveWaterSurface(", body);
            Assert.Contains("Character.InInterior(startPos)", body);
            // 地图点自带 y=0 ⇒ 旧的「起点/落点域不一致」是恒 false 的死门，必须已删
            Assert.DoesNotContain("IsDomainCrossing", body);

            // 片 3：远程传送权限只认 owner（非 owner 调 Player.TeleportTo 本地无效）
            Assert.Contains("caster.IsOwner()", body);
            Assert.Contains("distantAllowed", body);

            // 片 3 带债④：胶囊净空门（抬 2m 重试一次，仍占则拒）
            Assert.Contains("MeteorDescentRules.ResolveClearanceAction(", body);
            Assert.Contains("IsLandingCapsuleBlocked(", body);
            Assert.Contains("MarkedPointClearanceAction.Lift", body);
            Assert.Contains("MarkedPointClearanceAction.Reject", body);

            // 判定：全部委托 Core 纯函数，并按单源映射上报（片 3 起统一走 RejectMarkedPointCast 带退费标记）
            Assert.Contains("SkillDisplacementRules.JudgeMarkedPointLanding(", body);
            Assert.Contains("SkillDisplacementRules.FailureFor(verdict.Rejection)", body);
            Assert.Contains("SkillDisplacementRules.DetailFor(verdict.Rejection)", body);
            Assert.Contains("RejectMarkedPointCast(ctx, spec,", body);

            // 落地高度只许来自 Core（「埋地 0.5m」变异的出点）
            Assert.Contains("verdict.LandingY", body);
            Assert.DoesNotContain("groundY +", body);
            Assert.DoesNotContain("MapPointLandingHeightOffsetMeters", body);

            // 远程落点不得逐米扫走廊，也不得另取一套水面口径
            Assert.DoesNotContain("ResolveSafeGroundedDestination", body);
            Assert.DoesNotContain("ComputeStepCount", body);
            Assert.DoesNotContain("Floating.GetLiquidLevel", body);
        }

        [Fact]
        public void LandingGroundHeight_HasThreeTierFallback_SourceLock()
        {
            // 片 3：区块未就绪时物理射线打不到任何东西 ⇒ 只靠 GetSolidHeight 会让「刚放行的远程传送」
            // 立刻被 NoGround 全挡回去（两道门互相抵消）。三档回落必须齐全且顺序固定。
            string body = ExtractMethodBody(StripComments(ReadSource("src", "TraversalRuntime.cs")),
                "private static bool TryResolveLandingGroundHeight(");

            int physical = body.IndexOf("ZoneSystem.instance.GetSolidHeight(dest, out groundY)", StringComparison.Ordinal);
            int heightmap = body.IndexOf("Heightmap.GetHeight(dest, out heightmapY)", StringComparison.Ordinal);
            int noise = body.IndexOf("generator.GetHeight(dest)", StringComparison.Ordinal);

            Assert.True(physical >= 0, "第一档必须是物理实测（区块已就绪时最准）");
            Assert.True(heightmap > physical, "第二档必须是高度图（已有高度图但还没碰撞体）");
            Assert.True(noise > heightmap, "第三档必须是世界噪声（区块未加载时唯一可算）");
        }

        [Fact]
        public void MapPointPickRuntime_TryConsumeOnCast_HasProductionCallSite()
        {
            // 片 1 留下的 `TryConsumeOnCast()` 当时零调用点；片 2 必须真的从施放链路上调它（防「写了没人调」回潮）。
            // 剥注释后匹配：片 1 的文件头注释里就写着「片 2 接上」，不剔注释会把注释误当接线。
            string runtime = StripComments(ReadSource("src", "TraversalRuntime.cs"));
            Assert.Contains("MapPointPickRuntime.TryConsumeOnCast()", runtime);
            Assert.Contains("SkillTargetProvider.SetMapPoint(null)", runtime);

            string pick = StripComments(ReadSource("src", "MapPointPickRuntime.cs"));
            Assert.Contains("public static bool TryConsumeOnCast()", pick);
            Assert.Contains("if (!IsArmed) return false;", pick);
            Assert.Contains("return SkillTargetProvider.HasMapPoint;", pick);
        }

        // ---------------- 源码读取助手（仓内既有范式：AdminPanelWiringLockTests / AimFeedbackRulesTests） ----------------

        /// <summary>按花括号配平切方法体；签名不存在或花括号不闭合时显式失败（不静默返回空串）。迁移后委托 tests/SourceLockKit.cs 单源（跳过字符串/注释/char 字面量里的花括号）。</summary>
        private static string ExtractMethodBody(string text, string signature)
        {
            return SourceLockKit.ExtractMethodBody(text, signature);
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        /// <summary>剔注释单源委托（tests/SourceLockKit.cs）：注释不进断言靶面，字符串/char 字面量原文保留。</summary>
        private static string StripComments(string text)
        {
            return SourceLockKit.StripComments(text);
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
