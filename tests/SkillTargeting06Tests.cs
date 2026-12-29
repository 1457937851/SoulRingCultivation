using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// M8-06 xUnit 契约：瞄准三层扩展（环形内径 / 中心点三态）、过滤层（类别/玩家/视线/高度差）、
    /// 目标排序（G38 四策略）、选目标时机（G5/D10）、超距语义、类别掩码（G9）、环境条件（G46）、
    /// 以及「缺省 = 旧行为」的 505 行基线回归。
    /// </summary>
    public sealed class SkillTargeting06Tests
    {
        private const float Eps = 1e-3f;

        // ============================================================================================
        // 1. 形状：圆域是实心盘（退役批 R3a：环带内径 inner_radius 机制已删，只剩实心口径）
        // ============================================================================================

        [Fact]
        public void Ring_SolidDisc_SelectsAllInsideRadius()
        {
            var plan = CirclePlan(SkillTargeting.EnemyCircleSelf, radius: 10f);
            var candidates = new List<TargetCandidate> { Enemy(1, 2f), Enemy(2, 6f) };

            TargetQueryResult result = SkillTargetQuery.Select(plan, DdVec3.Zero, new DdVec3(0f, 0f, 1f), DdVec3.Zero, candidates);
            Assert.Equal(new[] { 1, 2 }, result.Ids);
        }

        // ============================================================================================
        // 2. 形状：中心点三态 self / point / target
        // ============================================================================================

        [Fact]
        public void Center_ThreeModes_ChooseExpectedAnchor()
        {
            var candidates = new List<TargetCandidate> { Enemy(1, 1f), Enemy(2, 50f) };
            var point = new DdVec3(50f, 0f, 0f);

            // legacy：自身锚点（旧口径）→ 只命中身边那个
            var legacyPlan = CirclePlan(SkillTargeting.EnemyCircleSelf, radius: 8f);
            Assert.Equal(new[] { 1 }, SelectAt(legacyPlan, point, candidates));

            // point：以落点为中心 → 只命中远处那个
            var pointPlan = CirclePlan(SkillTargeting.EnemyCircleSelf, radius: 8f, center: SkillTargetCenterMode.Point);
            Assert.Equal(new[] { 2 }, SelectAt(pointPlan, point, candidates));

            // target：以准星单位为中心的锁定点 → 只命中远处那个
            var targetPlan = CirclePlan(SkillTargeting.EnemyCircleSelf, radius: 8f, center: SkillTargetCenterMode.Target);
            var input = new TargetQueryInput(true, new DdVec3(49f, 0f, 0f));
            TargetQueryResult result = SkillTargetQuery.Select(
                targetPlan, DdVec3.Zero, new DdVec3(0f, 0f, 1f), point, candidates, input);
            Assert.Equal(new[] { 2 }, result.Ids);

            // target 但拿不到锁定点 → 回退落点（缺省回退）
            TargetQueryResult fallback = SkillTargetQuery.Select(
                targetPlan, DdVec3.Zero, new DdVec3(0f, 0f, 1f), point, candidates, new TargetQueryInput());
            Assert.Equal(new[] { 2 }, fallback.Ids);
        }

        // ============================================================================================
        // 2b. G1 地图远程选点（map_point）：解析 → Core 点源解析（真消费，不是透传）
        // ============================================================================================

        [Fact]
        public void MapPoint_ParsedIntoPlan()
        {
            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillPrimitivePlan.TryCompile(Row(SkillTargeting.EnemyCirclePoint, "radius=5", "range=20", "map_point=1"), out plan, out error), error);
            Assert.True(plan.Targeting.MapPoint);

            Assert.True(SkillPrimitivePlan.TryCompile(Row(SkillTargeting.EnemyCirclePoint, "radius=5"), out plan, out error), error);
            Assert.False(plan.Targeting.MapPoint);
        }

        [Fact]
        public void MapPoint_Declared_UsesMapPointOverCameraPoint()
        {
            // 地图点在 (50,0,0)，相机落点在 (0,0,0)；两个候选各靠一边
            var plan = PointPlan(SkillTargeting.EnemyCirclePoint, radius: 6f, mapPoint: true);
            var candidates = new List<TargetCandidate> { Enemy(1, 4f), Enemy(2, 50f) };
            var input = new TargetQueryInput(hasMapPoint: true, mapPoint: new DdVec3(50f, 0f, 0f));

            TargetQueryResult result = SkillTargetQuery.Select(
                plan, DdVec3.Zero, new DdVec3(0f, 0f, 1f), DdVec3.Zero, candidates, input);
            Assert.Equal(new[] { 2 }, result.Ids); // 以地图点为圆心

            // 同一份输入、未声明 map_point ⇒ 必须忽略地图点（解析≠消费防复发）
            var noMapPlan = PointPlan(SkillTargeting.EnemyCirclePoint, radius: 6f, mapPoint: false);
            TargetQueryResult legacy = SkillTargetQuery.Select(
                noMapPlan, DdVec3.Zero, new DdVec3(0f, 0f, 1f), DdVec3.Zero, candidates, input);
            Assert.Equal(new[] { 1 }, legacy.Ids);
        }

        [Fact]
        public void MapPoint_HostGate_TruthTable_AndPipeline()
        {
            // refine#4 P0-A：闸门原判「空门」= 宿主 useMapPoint 恒 false。
            // 现在判定单源在 Core（宿主与 Core 共用同一份），真值表必须逐格锁死：
            //   声明 + 有值 → 吃地图点；声明 + 无值 → 回退相机点；未声明（无论有无值）→ 忽略地图点。
            Assert.True(SkillMapPointRules.ShouldUseMapPoint(true, true));
            Assert.False(SkillMapPointRules.ShouldUseMapPoint(true, false));
            Assert.False(SkillMapPointRules.ShouldUseMapPoint(false, true));
            Assert.False(SkillMapPointRules.ShouldUseMapPoint(false, false));

            var mapPoint = new DdVec3(50f, 0f, 0f);
            var cameraPoint = new DdVec3(1f, 0f, 0f);
            Assert.Equal(mapPoint.X, SkillMapPointRules.ResolvePoint(true, true, mapPoint, cameraPoint).X, 4);
            Assert.Equal(cameraPoint.X, SkillMapPointRules.ResolvePoint(true, false, mapPoint, cameraPoint).X, 4);
            Assert.Equal(cameraPoint.X, SkillMapPointRules.ResolvePoint(false, true, mapPoint, cameraPoint).X, 4);

            // 宿主管线仿真（喂值 → 门控 → Core 点源解析 → 选敌）：
            // 技能声明 map_point=1 + 宿主确实递了值 ⇒ 圆心在地图点 → 只命中地图点附近那个。
            var plan = PointPlan(SkillTargeting.EnemyCirclePoint, radius: 6f, mapPoint: true);
            var candidates = new List<TargetCandidate> { Enemy(1, 1f), Enemy(2, 50f) };
            var input = new TargetQueryInput(
                hasMapPoint: SkillMapPointRules.ShouldUseMapPoint(plan.MapPoint, true),
                mapPoint: mapPoint);
            Assert.Equal(new[] { 2 }, SkillTargetQuery.Select(
                plan, DdVec3.Zero, new DdVec3(0f, 0f, 1f), cameraPoint, candidates, input).Ids);

            // 同一份"宿主有值"的输入，但技能没声明 map_point ⇒ 门控关 ⇒ 仍按相机落点
            var undeclared = PointPlan(SkillTargeting.EnemyCirclePoint, radius: 6f, mapPoint: false);
            var ignored = new TargetQueryInput(
                hasMapPoint: SkillMapPointRules.ShouldUseMapPoint(undeclared.MapPoint, true),
                mapPoint: mapPoint);
            Assert.False(ignored.HasMapPoint);
            Assert.Equal(new[] { 1 }, SkillTargetQuery.Select(
                undeclared, DdVec3.Zero, new DdVec3(0f, 0f, 1f), cameraPoint, candidates, ignored).Ids);
        }

        [Fact]
        public void MapPoint_DeclaredWithoutPoint_FallsBackToCameraPoint()
        {
            var plan = PointPlan(SkillTargeting.EnemyCirclePoint, radius: 6f, mapPoint: true);
            var candidates = new List<TargetCandidate> { Enemy(1, 4f), Enemy(2, 50f) };

            // 没有任何地图点 ⇒ 回退相机落点 (0,0,0)
            TargetQueryResult result = SkillTargetQuery.Select(
                plan, DdVec3.Zero, new DdVec3(0f, 0f, 1f), DdVec3.Zero, candidates, new TargetQueryInput());
            Assert.Equal(new[] { 1 }, result.Ids);
        }

        [Fact]
        public void MapPoint_WithCenterPoint_UsesMapPointAsCenter()
        {
            var candidates = new List<TargetCandidate> { Enemy(1, 4f), Enemy(2, 50f) };
            var input = new TargetQueryInput(hasMapPoint: true, mapPoint: new DdVec3(50f, 0f, 0f));

            // center=self 时地图点不参与圆心（只有点源类形态才吃它）
            var selfCenter = PointPlan(SkillTargeting.EnemyCircleSelf, radius: 6f, mapPoint: true, center: SkillTargetCenterMode.Self);
            Assert.Equal(new[] { 1 }, SkillTargetQuery.Select(
                selfCenter, DdVec3.Zero, new DdVec3(0f, 0f, 1f), DdVec3.Zero, candidates, input).Ids);

            // 但点源类形态（enemy_circle_point）必须用地图点
            var pointKind = PointPlan(SkillTargeting.EnemyCirclePoint, radius: 6f, mapPoint: true);
            Assert.Equal(new[] { 2 }, SkillTargetQuery.Select(
                pointKind, DdVec3.Zero, new DdVec3(0f, 0f, 1f), DdVec3.Zero, candidates, input).Ids);
        }

        // ============================================================================================
        // 3. 过滤层：类别（G6 驯服第三类）/ 玩家(PvP) / 视线 / 高度差
        // ============================================================================================

        [Fact]
        public void CreatureFilter_TamedIsThirdClass()
        {
            var candidates = new List<TargetCandidate>
            {
                Enemy(1, 3f),
                Tamed(2, 4f),
                Tamed(3, 5f),
            };

            // auto = 旧口径：驯服生物既非友非敌 → 整条过滤掉
            Assert.Equal(new[] { 1 }, SelectAt(CirclePlan(SkillTargeting.EnemyCircleSelf, 10f), DdVec3.Zero, candidates));

            // tamed = 第三类单独可选
            var tamedPlan = CirclePlan(SkillTargeting.EnemyCircleSelf, 10f, filter: SkillTargetFilter.Tamed);
            Assert.Equal(new[] { 2, 3 }, SelectAt(tamedPlan, DdVec3.Zero, candidates));

            // all = 敌 + 友 + 驯服
            var allPlan = CirclePlan(SkillTargeting.EnemyCircleSelf, 10f, filter: SkillTargetFilter.All);
            Assert.Equal(new[] { 1, 2, 3 }, SelectAt(allPlan, DdVec3.Zero, candidates));
        }

        /// <summary>
        /// refine#2 P0：G6 断链回归——宿主 <c>SkillTargetSnapshot.Capture</c> 曾用 `!enemy &amp;&amp; !friendly`
        /// 把驯服生物在**快照层**就丢掉，纯层测试全绿但真机永远选不到驯服。
        /// 这里锁两件事：
        ///   ① 放行规则单源 <see cref="TargetAdmission.Admit"/> 的真值表（宿主必须调它，禁再手写两分）；
        ///   ② 用「合成驯服候选」跑一遍宿主等价管线（分类 → 放行 → Core 选敌），
        ///      断言 auto 不选 / tamed 选 / all 选——防止断链复发被掩盖。
        /// </summary>
        [Fact]
        public void HostSnapshot_AdmitsTamed_ThenCreatureFilterDecides()
        {
            // ① 放行真值表：敌/友/驯服三类都过闸，三类全否才丢
            Assert.True(TargetAdmission.Admit(true, false, false));
            Assert.True(TargetAdmission.Admit(false, true, false));
            Assert.True(TargetAdmission.Admit(false, false, true));
            Assert.True(TargetAdmission.Admit(true, true, true));
            Assert.False(TargetAdmission.Admit(false, false, false));

            // ② 宿主等价管线：Classify 同口径（非玩家 + IsTamed ⇒ 第三类），再过放行闸
            var admitted = new List<TargetCandidate>();
            AddHostCandidate(admitted, id: 1, x: 2f, isTamed: false);   // 敌人
            AddHostCandidate(admitted, id: 2, x: 3f, isTamed: true);    // 驯服
            AddHostCandidate(admitted, id: 3, x: 4f, isTamed: true);    // 驯服

            Assert.Equal(3, admitted.Count); // 驯服没在快照层被丢（旧实现这里只剩 1）

            // auto（缺省）：仍按旧敌/友两分 → 驯服不可选（基线零变化）
            Assert.Equal(new[] { 1 }, SelectAt(CirclePlan(SkillTargeting.EnemyCircleSelf, 10f), DdVec3.Zero, admitted));
            // tamed：第三类可选中
            Assert.Equal(new[] { 2, 3 },
                SelectAt(CirclePlan(SkillTargeting.EnemyCircleSelf, 10f, filter: SkillTargetFilter.Tamed), DdVec3.Zero, admitted));
            // all：敌 + 驯服全选
            Assert.Equal(new[] { 1, 2, 3 },
                SelectAt(CirclePlan(SkillTargeting.EnemyCircleSelf, 10f, filter: SkillTargetFilter.All), DdVec3.Zero, admitted));
        }

        /// <summary>模拟宿主 Capture 的单条候选：分类（同 SkillTargetProvider.Classify 口径）→ 放行闸 → 进快照。</summary>
        private static void AddHostCandidate(List<TargetCandidate> into, int id, float x, bool isTamed)
        {
            bool isEnemy = !isTamed;
            bool isFriendly = false;
            if (!TargetAdmission.Admit(isEnemy, isFriendly, isTamed)) return;
            into.Add(new TargetCandidate(id, new DdVec3(x, 0f, 0f), isEnemy, isFriendly, false, isTamed, 1f, 0));
        }

        [Fact]
        public void IncludePlayers_OffExcludesOnMakesTargetable()
        {
            var candidates = new List<TargetCandidate>
            {
                Enemy(1, 2f),
                PvpOffPlayer(2, 3f),
            };

            // auto（缺省）：PvP 未开的玩家属友军，敌方位不选 → 旧行为
            Assert.Equal(new[] { 1 }, SelectAt(CirclePlan(SkillTargeting.EnemyCircleSelf, 10f), DdVec3.Zero, candidates));

            // 0 = 排除玩家（无论 PvP）
            var off = CirclePlan(SkillTargeting.EnemyCircleSelf, 10f, players: SkillPlayerFilter.Off);
            Assert.Equal(new[] { 1 }, SelectAt(off, DdVec3.Zero, candidates));

            // 1 = 玩家一律按可命中处理（PvP 关闭也能选中；服主总开关落地后以 14 单为准）
            var on = CirclePlan(SkillTargeting.EnemyCircleSelf, 10f, players: SkillPlayerFilter.On);
            Assert.Equal(new[] { 1, 2 }, SelectAt(on, DdVec3.Zero, candidates));
        }

        [Fact]
        public void LineOfSight_FiltersOccludedTargets()
        {
            var candidates = new List<TargetCandidate> { Enemy(1, 3f), Enemy(2, 6f) };
            // 假探针：只有 id=1 那个方向可见（探针按坐标比对，离线可锁）
            Func<DdVec3, DdVec3, bool> probe = (from, to) => Math.Abs(to.X - 3f) < Eps;

            var plan = CirclePlan(SkillTargeting.EnemyCircleSelf, 10f, lineOfSight: true);
            TargetQueryResult result = SkillTargetQuery.Select(
                plan, DdVec3.Zero, new DdVec3(0f, 0f, 1f), DdVec3.Zero, candidates,
                new TargetQueryInput(false, default(DdVec3), probe));
            Assert.Equal(new[] { 1 }, result.Ids);

            // 不过滤（缺省）：两个都选
            Assert.Equal(new[] { 1, 2 }, SelectAt(CirclePlan(SkillTargeting.EnemyCircleSelf, 10f), DdVec3.Zero, candidates));
        }

        // ============================================================================================
        // 4. 目标优先排序（G38）：四策略确定性
        // ============================================================================================

        [Fact]
        public void SortBy_Strategies_AreDeterministic()
        {
            // 1: 近但满血普通；2: 远一点、残血；3: 最远、三星；4: 中距、二星残血
            var candidates = new List<TargetCandidate>
            {
                Strong(1, 2f, level: 0, hp: 1.0f),
                Strong(2, 4f, level: 0, hp: 0.2f),
                Strong(3, 9f, level: 3, hp: 0.9f),
                Strong(4, 6f, level: 2, hp: 0.1f),
            };

            Assert.Equal(new[] { 1, 2, 4, 3 },
                SelectAt(CirclePlan(SkillTargeting.EnemyCircleSelf, 10f), DdVec3.Zero, candidates));
            Assert.Equal(new[] { 4, 2, 3, 1 },
                SelectAt(CirclePlan(SkillTargeting.EnemyCircleSelf, 10f, sort: SkillTargetSort.LowestHp), DdVec3.Zero, candidates));
            Assert.Equal(new[] { 3, 4, 1, 2 },
                SelectAt(CirclePlan(SkillTargeting.EnemyCircleSelf, 10f, sort: SkillTargetSort.HighestThreat), DdVec3.Zero, candidates));
            Assert.Equal(new[] { 3, 4, 1, 2 },
                SelectAt(CirclePlan(SkillTargeting.EnemyCircleSelf, 10f, sort: SkillTargetSort.Elite), DdVec3.Zero, candidates));

            // 退役批 R3a：目标上限 max_targets 机制已删 ⇒ 排序结果恒为全量（上面第一条 lowest_hp 断言即全量序）。
        }

        [Fact]
        public void SortBy_TieBreaksByDistanceThenIndex()
        {
            // 同血量同星级：lowest_hp 退化为距离序，同距再按下标，结果可复现
            var candidates = new List<TargetCandidate>
            {
                Strong(1, 5f, level: 0, hp: 0.5f),
                Strong(2, 5f, level: 0, hp: 0.5f),
                Strong(3, 1f, level: 0, hp: 0.5f),
            };
            Assert.Equal(new[] { 3, 1, 2 },
                SelectAt(CirclePlan(SkillTargeting.EnemyCircleSelf, 10f, sort: SkillTargetSort.LowestHp), DdVec3.Zero, candidates));
        }

        // ============================================================================================
        // 6. 选目标时机（G5/D10）
        // ============================================================================================

        [Fact]
        public void TargetingPhase_DecideMatrix()
        {
            // 未声明 → 一律 Defer（引擎现行为，零变化）
            foreach (SkillTargetMoment m in new[] { SkillTargetMoment.CastStart, SkillTargetMoment.ChannelTick, SkillTargetMoment.Release })
            {
                Assert.Equal(SkillTargetRefreshVerdict.Defer,
                    SkillTargetingPhaseRules.Decide(SkillTargetingPhase.Unspecified, m, true));
            }

            // cast：只在施放时选一次
            Assert.Equal(SkillTargetRefreshVerdict.Refresh,
                SkillTargetingPhaseRules.Decide(SkillTargetingPhase.Cast, SkillTargetMoment.CastStart));
            Assert.Equal(SkillTargetRefreshVerdict.KeepSnapshot,
                SkillTargetingPhaseRules.Decide(SkillTargetingPhase.Cast, SkillTargetMoment.ChannelTick, true));
            Assert.Equal(SkillTargetRefreshVerdict.KeepSnapshot,
                SkillTargetingPhaseRules.Decide(SkillTargetingPhase.Cast, SkillTargetMoment.Release));

            // channel_start：首 tick 再补一次快照，之后不重查
            Assert.Equal(SkillTargetRefreshVerdict.Refresh,
                SkillTargetingPhaseRules.Decide(SkillTargetingPhase.ChannelStart, SkillTargetMoment.CastStart));
            Assert.Equal(SkillTargetRefreshVerdict.Refresh,
                SkillTargetingPhaseRules.Decide(SkillTargetingPhase.ChannelStart, SkillTargetMoment.ChannelTick, true));
            Assert.Equal(SkillTargetRefreshVerdict.KeepSnapshot,
                SkillTargetingPhaseRules.Decide(SkillTargetingPhase.ChannelStart, SkillTargetMoment.ChannelTick, false));

            // release（D10 拍板默认）：引导期沿用快照，释放时重查
            Assert.Equal(SkillTargetRefreshVerdict.Refresh,
                SkillTargetingPhaseRules.Decide(SkillTargetingPhase.Release, SkillTargetMoment.Release));
            Assert.Equal(SkillTargetRefreshVerdict.KeepSnapshot,
                SkillTargetingPhaseRules.Decide(SkillTargetingPhase.Release, SkillTargetMoment.ChannelTick, true));
        }

        // ============================================================================================
        // 7. 环境条件（G46）
        // ============================================================================================

        // ============================================================================================
        // 8. 类别掩码（G9）
        // ============================================================================================

        [Fact]
        public void TerrainMask_ParsesNamedAndNumeric()
        {
            SkillTerrainMask mask;
            Assert.True(SkillTerrainMaskRules.TryParse("tree", out mask));
            Assert.Equal(SkillTerrainMask.Tree, mask);
            Assert.True(SkillTerrainMaskRules.TryParse("rock_big", out mask));
            Assert.Equal(SkillTerrainMask.RockBig, mask);
            Assert.True(SkillTerrainMaskRules.TryParse("all", out mask));
            Assert.Equal(SkillTerrainMask.All, mask);
            Assert.True(SkillTerrainMaskRules.TryParse("none", out mask));
            Assert.Equal(SkillTerrainMask.None, mask);
            Assert.True(SkillTerrainMaskRules.TryParse("3", out mask));
            Assert.Equal(SkillTerrainMask.Tree | SkillTerrainMask.Log, mask);

            Assert.False(SkillTerrainMaskRules.TryParse("nope", out mask));
            Assert.False(SkillTerrainMaskRules.TryParse("99", out mask));
            Assert.False(SkillTerrainMaskRules.TryParse("", out mask));

            Assert.True(SkillTerrainMaskRules.Allows(SkillTerrainMask.All, SkillTerrainMask.Destructible));
            Assert.False(SkillTerrainMaskRules.Allows(SkillTerrainMask.Tree, SkillTerrainMask.Rock));
            Assert.False(SkillTerrainMaskRules.Allows(SkillTerrainMask.All, SkillTerrainMask.None));
        }

        // ============================================================================================
        // 9. 计划编译：新键进计划 / 写错就报错 / 写在不支持的形态上报错
        // ============================================================================================

        [Fact]
        public void Compile_CirclePoint_ParsesAllExtensionKeys()
        {
            var row = Row(SkillTargeting.EnemyCirclePoint,
                "radius=5", "range=20", "center=point", "sort_by=lowest_hp",
                "creature_filter=tamed", "include_players=1", "line_of_sight=1",
                "map_point=1", "targeting_phase=release", "over_range=reject");

            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillPrimitivePlan.TryCompile(row, out plan, out error), error);

            TargetingPlan t = plan.Targeting;
            Assert.Equal(SkillTargetCenterMode.Point, t.Center);
            Assert.Equal(SkillTargetSort.LowestHp, t.SortBy);
            Assert.Equal(SkillTargetFilter.Tamed, t.CreatureFilter);
            Assert.Equal(SkillPlayerFilter.On, t.IncludePlayers);
            Assert.True(t.LineOfSight);
            Assert.True(t.MapPoint);
            Assert.Equal(SkillTargetingPhase.Release, t.TargetingPhase);
            Assert.Equal(SkillOverRangeMode.Reject, t.OverRange);
            Assert.True(t.HasOverRange);
        }

        [Fact]
        public void Compile_RejectsBadValuesAndWrongShapes()
        {
            AssertRejected("sort_by=bogus", "sort_by");
            AssertRejected("center=sideways", "center");
            AssertRejected("over_range=sometimes", "over_range");
            AssertRejected("targeting_phase=never", "targeting_phase");
            AssertRejected("creature_filter=everyone", "creature_filter");
            AssertRejected("include_players=2", "include_players");
            AssertRejected("line_of_sight=yes", "line_of_sight");
            // 退役批 R3a：inner_radius / hover_unit / max_height_diff / max_targets / offset 已不在白名单
            AssertRejected("inner_radius=2", "inner_radius");
            AssertRejected("max_height_diff=3", "max_height_diff");
            AssertRejected("hover_unit=1", "hover_unit");
            AssertRejected("max_targets=2", "max_targets");
            AssertRejected("offset=1", "offset");

            // 键形态归属：center 只属于圆域
            SkillPrimitivePlan plan;
            string error;
            Assert.False(SkillPrimitivePlan.TryCompile(Row(SkillTargeting.EnemyLine, "length=10", "center=self"), out plan, out error));
            Assert.Contains("center", error);
            Assert.False(SkillPrimitivePlan.TryCompile(Row(SkillTargeting.EnemyCone, "angle=60", "map_point=1"), out plan, out error));
            Assert.Contains("map_point", error);
        }

        // ============================================================================================
        // 10. 落种义务：06 键必须进 SeedParamDefaults 且种子能编译
        // ============================================================================================

        [Fact]
        public void Seeds_TargetingExtras_PerKind_AndTheyCompile()
        {
            // targeting_phase 单列（只在引导形态落种，26973 #5）；其余五键对所有非 self 瞄准形态都落种
            var extras = new[] { "sort_by", "creature_filter", "include_players", "line_of_sight" };
            var byWire = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { "allies_radius", "radius=5" },
                { "enemy_front_single", "range=20" },
                { "enemy_cone", "angle=60" },
                { "enemy_circle_self", "radius=5" },
                { "enemy_circle_point", "radius=5" },
                { "enemy_line", "length=12" },
                { "world_terrain", "radius=8" },
            };

            foreach (var kv in byWire)
            {
                var seeds = SkillForgeEditing.SeedParamDefaults(SkillForgeCardKind.Targeting, kv.Key);
                foreach (string key in extras) Assert.True(seeds.ContainsKey(key), kv.Key + " 缺少种子键 " + key);

                // 26973 #5：targeting_phase 只在「持续引导」形态落种 —— 未给形态（= 未知）一律不写，
                // 否则非引导技写着它 = lint 永远黄且用户无法消黄。
                Assert.False(seeds.ContainsKey("targeting_phase"));
                // 引导形态下 D10 拍板：新建技能缺省 = 释放时重查
                Assert.Equal("release", SkillForgeEditing.SeedParamDefaults(
                    SkillForgeCardKind.Targeting, kv.Key, "channel_hold")["targeting_phase"]);
                Assert.Equal("nearest", seeds["sort_by"]);
                Assert.Equal("auto", seeds["creature_filter"]);
                Assert.Equal("auto", seeds["include_players"]);
                Assert.Equal("0", seeds["line_of_sight"]);

                // 种子 + 形态必需键必须能编译（落种与校验不得打架）
                var dict = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var pair in seeds) dict[pair.Key] = pair.Value;
                foreach (string piece in kv.Value.Split(';'))
                {
                    int eq = piece.IndexOf('=');
                    dict[piece.Substring(0, eq)] = piece.Substring(eq + 1);
                }
                SkillTargeting kind;
                Assert.True(SkillV2Enums.TryParseTargeting(kv.Key, out kind), kv.Key);
                var row = new ActiveSkillRowV2
                {
                    SkillId = "CUST_SEED",
                    Targeting = kind,
                    TargetParams = SkillParamMap.FromDictionary(dict, kv.Value),
                    Delivery = SkillDelivery.Instant,
                    Payloads = OnePayload(),
                };
                SkillPrimitivePlan plan;
                string error;
                Assert.True(SkillPrimitivePlan.TryCompile(row, out plan, out error), kv.Key + " 种子编译失败：" + error);
            }

            // 圆域类才有中心点；点选类才有超距/地图点；self 依旧无参数
            Assert.True(SkillForgeEditing.SeedParamDefaults(SkillForgeCardKind.Targeting, "enemy_circle_self").ContainsKey("center"));
            Assert.False(SkillForgeEditing.SeedParamDefaults(SkillForgeCardKind.Targeting, "enemy_line").ContainsKey("center"));
            Assert.True(SkillForgeEditing.SeedParamDefaults(SkillForgeCardKind.Targeting, "enemy_circle_point").ContainsKey("over_range"));
            Assert.False(SkillForgeEditing.SeedParamDefaults(SkillForgeCardKind.Targeting, "enemy_circle_self").ContainsKey("over_range"));
            Assert.Empty(SkillForgeEditing.SeedParamDefaults(SkillForgeCardKind.Targeting, "self"));
        }

        [Fact]
        public void RebuildParamDictFor_Targeting_KeepsExtras()
        {
            var def = new SkillDefV3();
            def.TargetParams["radius"] = "5";
            def.TargetParams["sort_by"] = "elite";

            Assert.True(SkillForgeEditing.RebuildParamDictFor(def, SkillForgeCardKind.Targeting, "enemy_circle_point"));
            // 主枚举切换不再静默删 06 键
            Assert.Equal("elite", def.TargetParams["sort_by"]);
            // 26973 #5：非引导技重选瞄准不再把 targeting_phase 写回（否则永远消不掉 lint 黄）
            Assert.False(def.TargetParams.ContainsKey("targeting_phase"));
            Assert.Equal("clamp", def.TargetParams["over_range"]);
            Assert.Equal("5", def.TargetParams["radius"]);

            // 引导形态才会落种 targeting_phase（同一键，两种形态两种口径）
            var channelDef = new SkillDefV3 { Delivery = SkillDelivery.ChannelHold };
            channelDef.TargetParams["radius"] = "5";
            Assert.True(SkillForgeEditing.RebuildParamDictFor(channelDef, SkillForgeCardKind.Targeting, "enemy_circle_point"));
            Assert.Equal("release", channelDef.TargetParams["targeting_phase"]);
        }

        [Fact]
        public void VocabularyChoices_ListParsableAliases()
        {
            // 解析器认的别名必须出现在报错文案里（否则用户按别名写错了也看不出该怎么改）
            Assert.Contains("aim", SkillTargetVocabulary.CenterChoices());
            Assert.Contains("point", SkillTargetVocabulary.CenterChoices());
            Assert.Contains("never", SkillTargetVocabulary.IncludePlayersChoices());
            Assert.Contains("off", SkillTargetVocabulary.IncludePlayersChoices());
            Assert.Contains("always", SkillTargetVocabulary.IncludePlayersChoices());
            Assert.Contains("pvp", SkillTargetVocabulary.IncludePlayersChoices());
            Assert.Contains("on_cast", SkillTargetVocabulary.TargetingPhaseChoices());
            Assert.Contains("on_release", SkillTargetVocabulary.TargetingPhaseChoices());

            // 别名确实可解析（文案说的不是空话）
            SkillTargetCenterMode center;
            Assert.True(SkillTargetVocabulary.TryParseCenter("aim", out center));
            Assert.Equal(SkillTargetCenterMode.Point, center);
            SkillPlayerFilter players;
            Assert.True(SkillTargetVocabulary.TryParseIncludePlayers("never", out players));
            Assert.Equal(SkillPlayerFilter.Off, players);
            Assert.True(SkillTargetVocabulary.TryParseIncludePlayers("pvp", out players));
            Assert.Equal(SkillPlayerFilter.Auto, players);
            SkillTargetingPhase phase;
            Assert.True(SkillTargetVocabulary.TryParseTargetingPhase("on_cast", out phase));
            Assert.Equal(SkillTargetingPhase.Cast, phase);
        }

        [Fact]
        public void ParamEnumOptions_ProvidesDropdownVocabularies()
        {
            Assert.Equal(SkillTargetVocabulary.SortByNames, SkillForgeEditing.ParamEnumOptions("sort_by"));
            Assert.Equal(SkillTargetVocabulary.CenterNames, SkillForgeEditing.ParamEnumOptions("center"));
            Assert.Equal(SkillTargetVocabulary.OverRangeNames, SkillForgeEditing.ParamEnumOptions("over_range"));
            Assert.Equal(SkillTargetVocabulary.TargetingPhaseNames, SkillForgeEditing.ParamEnumOptions("targeting_phase"));
            Assert.Equal(SkillTargetVocabulary.CreatureFilterNames, SkillForgeEditing.ParamEnumOptions("creature_filter"));
            Assert.Equal(SkillTargetVocabulary.IncludePlayersNames, SkillForgeEditing.ParamEnumOptions("include_players"));
            Assert.Equal(SkillTerrainMaskRules.Names, SkillForgeEditing.ParamEnumOptions("mask"));

            // 词表里的每个取值都必须能被解析器吃下（下拉与解析同一真源）
            foreach (string v in SkillTargetVocabulary.SortByNames)
            {
                SkillTargetSort sort;
                Assert.True(SkillTargetVocabulary.TryParseSortBy(v, out sort), v);
            }
            foreach (string v in SkillTargetVocabulary.TargetingPhaseNames)
            {
                SkillTargetingPhase phase;
                Assert.True(SkillTargetVocabulary.TryParseTargetingPhase(v, out phase), v);
            }
        }

        // ============================================================================================
        // 11. payload 类别掩码：mask 进 PayloadPlan，缺省 = 全类目
        // ============================================================================================

        [Fact]
        public void PayloadTerrainMask_DefaultIsAll()
        {
            // 派生片记债：payload 形态专属键表（SkillV2Enums.PayloadKeysFor(BreakTerrain)）当前只放行
            // radius/type/mult，`mask` 的「进 payload」那一步归 08 单所在文件，本单先把解析与执行端
            // 过滤全部做好（SkillTerrainMaskRules + PayloadPlan.TerrainMask + DamageTerrain(mask)）；
            // 未声明 mask 时缺省必须是 All（= 旧行为：球内树/石/矿全吃），由 Executor 侧沿用。
            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillPrimitivePlan.TryCompile(Row(SkillTargeting.WorldTerrain, "radius=8", "range=20"), out plan, out error), error);
            Assert.False(plan.Payloads[0].HasTerrainMask);
            Assert.Equal(SkillTerrainMask.All, plan.Payloads[0].TerrainMask);
        }

        // ============================================================================================
        // 12. 基线零变化：505 行全部编译成功且 06 扩展字段全为缺省
        // ============================================================================================

        [Fact]
        public void Baseline_LegacySelect_EqualsDefaultInputSelect_AllShapesAllFields()
        {
            // 旧 5 参 Select 与显式 TargetQueryInput.Default 必须**逐字段**等价（不只比 Ids）：
            // 覆盖圆/锥/线/点选/地形球/友军六个形态，比较 Ids + IsSphereQuery + SphereCenter + SphereRadius。
            TargetCandidate[] candidates =
            {
                Enemy(1, 2f), Enemy(2, 8f), Enemy(3, 20f),
                Tamed(4, 3f),
                PvpOffPlayer(5, 4f),
            };

            var plans = new List<TargetingPlan>
            {
                CirclePlan(SkillTargeting.EnemyCircleSelf, 10f),
                CirclePlan(SkillTargeting.EnemyCircleSelf, 10f, filter: SkillTargetFilter.All, sort: SkillTargetSort.Elite),
                new TargetingPlan(SkillTargeting.AlliesRadius, 10f, 0f, false, 0f, 0f, 0f),
                new TargetingPlan(SkillTargeting.EnemyCone, 0f, 90f, true, 20f, 0f, 0f),
                new TargetingPlan(SkillTargeting.EnemyLine, 0f, 0f, false, 0f, 12f, 2f),
                new TargetingPlan(SkillTargeting.EnemyCirclePoint, 5f, 0f, false, 20f, 0f, 0f),
                new TargetingPlan(SkillTargeting.WorldTerrain, 8f, 0f, false, 0f, 0f, 0f),
            };

            var point = new DdVec3(6f, 0f, 0f);
            foreach (TargetingPlan plan in plans)
            {
                TargetQueryResult legacy = SkillTargetQuery.Select(plan, DdVec3.Zero, new DdVec3(0f, 0f, 1f), point, candidates);
                TargetQueryResult withDefault = SkillTargetQuery.Select(
                    plan, DdVec3.Zero, new DdVec3(0f, 0f, 1f), point, candidates, TargetQueryInput.Default);

                Assert.Equal(legacy.Ids, withDefault.Ids);
                Assert.Equal(legacy.IsSphereQuery, withDefault.IsSphereQuery);
                Assert.Equal(legacy.SphereCenter.X, withDefault.SphereCenter.X, 5);
                Assert.Equal(legacy.SphereCenter.Y, withDefault.SphereCenter.Y, 5);
                Assert.Equal(legacy.SphereCenter.Z, withDefault.SphereCenter.Z, 5);
                Assert.Equal(legacy.SphereRadius, withDefault.SphereRadius, 5);
            }

            // 顺带锁一条旧口径：圆域缺省只选敌（驯服/友军玩家不进）
            Assert.Equal(new[] { 1, 2 },
                SkillTargetQuery.Select(plans[0], DdVec3.Zero, new DdVec3(0f, 0f, 1f), point, candidates).Ids);
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        private static IReadOnlyList<int> SelectAt(TargetingPlan plan, DdVec3 point, IReadOnlyList<TargetCandidate> candidates)
        {
            return SkillTargetQuery.Select(plan, DdVec3.Zero, new DdVec3(0f, 0f, 1f), point, candidates).Ids;
        }

        private static TargetingPlan CirclePlan(
            SkillTargeting kind,
            float radius,
            SkillTargetCenterMode center = SkillTargetCenterMode.Legacy,
            SkillTargetSort sort = SkillTargetSort.Nearest,
            SkillTargetFilter filter = SkillTargetFilter.Auto,
            SkillPlayerFilter players = SkillPlayerFilter.Auto,
            bool lineOfSight = false)
        {
            var options = new TargetingOptions(
                center,
                sort,
                filter,
                players,
                lineOfSight);
            return new TargetingPlan(kind, radius, 0f, false, 0f, 0f, 0f, options);
        }

        /// <summary>点选类形态计划（可选 map_point=1 与中心点模式）。</summary>
        private static TargetingPlan PointPlan(
            SkillTargeting kind,
            float radius,
            bool mapPoint = false,
            SkillTargetCenterMode center = SkillTargetCenterMode.Legacy)
        {
            var options = new TargetingOptions(center: center, mapPoint: mapPoint);
            return new TargetingPlan(kind, radius, 0f, false, 20f, 0f, 0f, options);
        }

        private static TargetCandidate Enemy(int id, float x, float y = 0f)
        {
            return new TargetCandidate(id, new DdVec3(x, y, 0f), true, false);
        }

        private static TargetCandidate Strong(int id, float x, int level, float hp)
        {
            return new TargetCandidate(id, new DdVec3(x, 0f, 0f), true, false, false, false, hp, level);
        }

        private static TargetCandidate Tamed(int id, float x)
        {
            return new TargetCandidate(id, new DdVec3(x, 0f, 0f), false, false, false, true, 1f, 0);
        }

        private static TargetCandidate PvpOffPlayer(int id, float x)
        {
            return new TargetCandidate(id, new DdVec3(x, 0f, 0f), false, true, true, false, 1f, 0);
        }

        private static SkillParamMap Map(string raw)
        {
            var dict = new Dictionary<string, string>(StringComparer.Ordinal);
            string error;
            Assert.True(SkillParamSyntax.TryParsePairs(raw, ';', dict, out error), error);
            return SkillParamMap.FromDictionary(dict, raw);
        }

        private static List<SkillPayloadSpec> OnePayload()
        {
            return new List<SkillPayloadSpec>
            {
                new SkillPayloadSpec(
                    SkillPayloadKind.BreakTerrain,
                    SkillParamMap.FromDictionary(new Dictionary<string, string>(StringComparer.Ordinal) { { "radius", "5" } }, "radius=5"),
                    "break_terrain:radius=5"),
            };
        }

        private static ActiveSkillRowV2 Row(SkillTargeting kind, params string[] paramPairs)
        {
            string raw = string.Join(";", paramPairs);
            return new ActiveSkillRowV2
            {
                SkillId = "CUST_06",
                Targeting = kind,
                TargetParams = Map(raw),
                Delivery = SkillDelivery.Instant,
                Payloads = OnePayload(),
            };
        }

        private static void AssertRejected(string paramPair, string expectInError)
        {
            SkillPrimitivePlan plan;
            string error;
            Assert.False(
                SkillPrimitivePlan.TryCompile(Row(SkillTargeting.EnemyCirclePoint, "radius=5", paramPair), out plan, out error),
                paramPair + " 应被拒绝");
            Assert.Contains(expectInError, error);
        }

        private static List<ActiveSkillRowV2> LoadActiveRows()
        {
            const string activeFile = "active_skill_defs.csv";
            var errors = new List<string>();
            string path = Path.Combine(RepoRoot(), "data", activeFile);
            Assert.True(File.Exists(path), "找不到数据文件：" + path);
            string text = new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
            var rows = SkillCsvV2Parser.ParseActiveCsv(text, activeFile, errors);
            Assert.Empty(errors);
            return rows;
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
