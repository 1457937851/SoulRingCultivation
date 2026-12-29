using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// M8-R3-c / C31：`ResolveSafeGroundedDestination` 的**落点水面与地牢（室内）边界**补片；
    /// M8-R3-c-r3 / G2：把同一对门接到 **dash 引擎**（`SkillDashSweep.TryAdvanceStep`，基线 39 行 `dash_move` 全走它）。
    ///
    /// 缺口（98b 复查 C31）：08 单只做了「地形/障碍」两类，范围项 5 原文要求的「水面 / 地牢边界」没做 ——
    /// 对着水面闪 → 校验放行、人进水；在地牢里闪 → 内外域各一套射线，硬闪过去就是贴墙/进虚空。
    ///
    /// 本文件锁四件事：
    ///  ① 纯判定单源（Core 层 `SkillDashPhysicsRules.IsUnderwaterLanding` / `IsDomainCrossing`）逐边界值；
    ///  ② 原版符号**取证值**（不是猜 API）：膝深 0.4m = `Character.InLiquidKneeDepth`；室内域阈值 y&gt;3000 = `Character.InInterior(Vector3)`；
    ///     无水哨兵取本仓宽容值 -1000（见下方断言注释）；
    ///  ③ 接线锁（源码级）：**两个**宿主真的调了这两条判定（落点吸附 `TraversalRuntime.ResolveSafeGroundedDestination`
    ///     + dash 引擎 `SkillDashSweep.TryAdvanceStep`），且 dash 引擎复用的是前单同一个水面取值函数；
    ///  ④ 缺省 = 旧行为：干地 + 域内落点两个判定都为 false（不改任何既有位移结果）；
    ///  ⑤ R3-c-r4：两侧水位判定喂同一个值类（地面真值 `groundHit.point.y`，不是吸附后 +0.05f 的 candidate.y），
    ///     以及 `TryAdvanceStep` 的 4 条调用路径注释 / 四态表字面量单源（`ToWire(None)`）两个反向源锁。
    ///  ⑥ R3-c-r5/N1：起点侧也改喂地面真值（步 2 起的 `currentPos` 含 +0.05f 抬升 ⇒ 0.40~0.45m 涉水带被误截断），
    ///     并给出与落点吸附的完整边界真值表（含唯一分岔：水里起步 → 踏岸 → 又落深水）。
    ///  ⑦ R3-c-r6/G1：起点侧「命中点真喂」这一跳单列一条单行锁（`startGroundY = startHit.point.y;`），
    ///     变异成 `startGroundY = currentPos.y;`（= 完整回退 r4）必红 —— ⑥ 只锁了发射线/判水/兜底三段，缺这一句赋值。
    /// </summary>
    public sealed class TraversalLandingSafetyTests
    {
        // ============================================================================================
        // ① 水面落点纯判定
        // ============================================================================================

        [Fact]
        public void C31_KneeDepthThreshold_MatchesVanillaValue()
        {
            // 取证：assembly_valheim 的 Character.InLiquidKneeDepth(float depth) => depth > 0.4f
            Assert.Equal(0.4f, SkillDashPhysicsRules.WaterRejectionDepthMeters, 3);
            // 取证：Floating.GetLiquidLevel 无水体命中时返回 -10000f；**本仓有意取 -1000f**（宽容差）：
            // 判据是「低于本值一律当没水」，Valheim 世界高度不可能落在 (-1000, -10000] 区间，
            // 所以 -1000 只会比原版更宽容（判不了就放行），**不是笔误**（防复查误报，见 gate-r3-c.md G3-3）。
            Assert.Equal(-1000f, SkillDashPhysicsRules.NoWaterLevel, 3);
        }

        [Theory]
        [InlineData(30f, 30f, false)]        // 干地：地面正好在水面
        [InlineData(30f, 30.3f, false)]      // 3 分米浅滩：可行走，放行
        [InlineData(30f, 30.4f, false)]      // 恰好膝深：阈值是「超过」才拒（> 而不是 >=）
        [InlineData(30f, 30.5f, true)]       // 过膝：落进去就是游泳，拒
        [InlineData(31f, 30f, false)]        // 干地高于水面
        public void C31_UnderwaterLanding_RejectsOnlyDeeperThanKnee(float groundY, float waterLevel, bool expected)
        {
            Assert.Equal(expected, SkillDashPhysicsRules.IsUnderwaterLanding(groundY, waterLevel));
        }

        [Fact]
        public void C31_NoWaterOrUnknownInputs_ArePassedThrough()
        {
            // 判不了就放行（缺省 = 旧行为）：无水哨兵 / NaN 一律不算「落进水里」
            Assert.False(SkillDashPhysicsRules.IsUnderwaterLanding(30f, SkillDashPhysicsRules.NoWaterLevel));
            Assert.False(SkillDashPhysicsRules.IsUnderwaterLanding(30f, -10000f));
            Assert.False(SkillDashPhysicsRules.IsUnderwaterLanding(float.NaN, 30f));
            Assert.False(SkillDashPhysicsRules.IsUnderwaterLanding(30f, float.NaN));
            // 阈值可收紧到 0（任何水都拒）：那条路仍按「超过」判，干地(等深 0)不拒
            Assert.False(SkillDashPhysicsRules.IsUnderwaterLanding(30f, 30f, 0f));
            Assert.True(SkillDashPhysicsRules.IsUnderwaterLanding(30f, 30.01f, 0f));
        }

        // ============================================================================================
        // ② 地牢（室内）域边界纯判定
        // ============================================================================================

        [Theory]
        [InlineData(false, false, false)]
        [InlineData(true, true, false)]
        [InlineData(false, true, true)]      // 外面闪进地牢
        [InlineData(true, false, true)]      // 里面闪出虚空
        public void C31_DomainCrossing_OnlyTrueWhenDomainFlips(bool startInterior, bool candidateInterior, bool expected)
        {
            Assert.Equal(expected, SkillDashPhysicsRules.IsDomainCrossing(startInterior, candidateInterior));
        }

        // ============================================================================================
        // ③ 接线锁（源码级）：判定真的被那一个方法调用 + 原版符号真的被用
        // ============================================================================================

        [Fact]
        public void C31_RuntimeWiresBothGates_AndUsesVerifiedVanillaSymbols()
        {
            string traversal = ReadSource("src", "TraversalRuntime.cs");

            // 7 处调用 / 6 条投送路径共用同一个 ResolveSafeGroundedDestination（ShadowDash / SpiderSprint / Jump /
            // BurrowAmbush / Swap ×2 / dash_move 变体），本补片一处即全覆盖（“4” 是前单少报，见 gate-r3-c.md G3-1）
            Assert.Contains("ResolveSafeGroundedDestination(", traversal);

            // 判定 ①：水面（纯规则 + 水面高度取值函数 + 两个原版符号）
            Assert.Contains("SkillDashPhysicsRules.IsUnderwaterLanding(", traversal);
            Assert.Contains("static float ResolveWaterSurface(Vector3 point)", traversal);   // G2：private→internal，dash 引擎复用同一取水口径
            Assert.Contains("Floating.GetLiquidLevel(", traversal);        // 原版：水体触发器求水面
            Assert.Contains("ZoneSystem.instance.m_waterLevel", traversal); // 原版：海洋平面 30

            // 判定 ②：地牢/室内域边界（原版判定函数）
            Assert.Contains("Character.InInterior(", traversal);
            Assert.Contains("SkillDashPhysicsRules.IsDomainCrossing(", traversal);

            // 两道门都在「落点吸附」主循环里，且在 accepted 之前（不然拦不住）
            int methodAt = traversal.IndexOf("public static Vector3 ResolveSafeGroundedDestination(", StringComparison.Ordinal);
            Assert.True(methodAt > 0, "找不到 ResolveSafeGroundedDestination");
            int loop = traversal.IndexOf("for (int i = 0; i < steps; i++)", methodAt, StringComparison.Ordinal);
            Assert.True(loop > 0, "找不到落点吸附主循环");
            int accept = traversal.IndexOf("current = candidate;", loop, StringComparison.Ordinal);
            Assert.True(accept > loop, "找不到主循环的接受语句 current = candidate");

            int crossing = traversal.IndexOf("IsDomainCrossing(startInterior", loop, StringComparison.Ordinal);
            Assert.True(crossing > loop && crossing < accept, "域边界判定必须在 current = candidate 之前");

            int water = traversal.IndexOf("SkillDashPhysicsRules.IsUnderwaterLanding(", loop, StringComparison.Ordinal);
            Assert.True(water > loop && water < accept, "水面判定必须在 current = candidate 之前");
        }

        // ============================================================================================
        // ③b G2（R3-c-r3）：dash 引擎（基线 39 行 dash_move 的全部执行路径）接同一对门
        // ============================================================================================

        [Fact]
        public void G2_DashEngine_WiresBothGates_AfterSnap_AndSharesTheWaterProbe()
        {
            string sweep = ReadSource("src", "SkillPrimitiveComponents.cs");
            string traversal = ReadSource("src", "TraversalRuntime.cs");

            // 两道门真被 dash 引擎调用（不是只写了纯函数没人调）
            Assert.Contains("SkillDashPhysicsRules.IsUnderwaterLanding(", sweep);
            Assert.Contains("SkillDashPhysicsRules.IsDomainCrossing(", sweep);
            Assert.Contains("Character.InInterior(", sweep);

            // 水面取值必须复用前单同一个函数（禁复制第二份「Floating 与海洋平面取大」口径）——
            // 前单把可见性从 private 放宽到 internal，逻辑零改动；本文件不得再出现取水原版符号。
            Assert.Contains("TraversalRuntime.ResolveWaterSurface(", sweep);
            Assert.DoesNotContain("Floating.GetLiquidLevel(", sweep);
            Assert.DoesNotContain("m_waterLevel", sweep);
            Assert.Contains("internal static float ResolveWaterSurface(Vector3 point)", traversal);

            // 顺序锁：门在「落点吸附」之后（candidate.y 才是地面高）、接受落点之前（否则拦不住），
            // 且非法落点走「停在上一个安全点」的同一拦截口径（与防掉虚空、陡崖分支完全一致）。
            int methodAt = sweep.IndexOf("public static StepOutcome TryAdvanceStep(", StringComparison.Ordinal);
            Assert.True(methodAt > 0, "找不到 SkillDashSweep.TryAdvanceStep");
            int snap = sweep.IndexOf("candidate.y = groundHit.point.y + 0.05f;", methodAt, StringComparison.Ordinal);
            Assert.True(snap > methodAt, "找不到落点吸附语句");
            int gate = sweep.IndexOf("if (IsLandingUnsafe(currentPos, candidate, groundHit.point.y, groundMask))", methodAt, StringComparison.Ordinal);
            Assert.True(gate > snap, "水面/域门必须在落点吸附之后");
            int block = sweep.IndexOf("outcome.EndPosition = currentPos;", gate, StringComparison.Ordinal);
            int accept = sweep.IndexOf("outcome.EndPosition = candidate;", gate, StringComparison.Ordinal);
            Assert.True(block > gate, "非法落点必须写明停在上一个安全点（EndPosition = currentPos）");
            Assert.True(accept > block, "门必须在接受落点（EndPosition = candidate）之前");

            // 4 条调用路径都只经 TryAdvanceStep 步进：默认 dash 循环 / 逐帧组件 / ExecuteCharge / ResolveDisplacementTarget（无旁路）
            int dashAt = sweep.IndexOf("public sealed class DdPrimitiveDash", StringComparison.Ordinal);
            Assert.True(dashAt > 0, "找不到 DdPrimitiveDash");
            Assert.Contains("SkillDashSweep.TryAdvanceStep(", sweep.Substring(dashAt));

            // 起点已深水 ⇒ 本步放行（与 ResolveSafeGroundedDestination 的 waterGate 同语义，
            // 防「游泳中释放冲刺被自己钉在原地」这种手感回归）。R3-c-r5/N1：起点侧改喂脚下地面真值
            // `startGroundY`（同一发贴地射线），不再直拿 `currentPos.y`（步 2 起含 +0.05f 抬升）。
            Assert.Contains("startGroundY, TraversalRuntime.ResolveWaterSurface(currentPos))", sweep);
            Assert.DoesNotContain("IsUnderwaterLanding(currentPos.y", sweep);
        }

        [Fact]
        public void G2_GateTruthTable_DryGroundAndSameDomainStayAllowed()
        {
            // dash 引擎与落点吸附共用**同一对纯函数**（上面源码锁钉死调用面，这里钉真值表）。
            // 缺省=旧行为：基线 39 行 dash_move 全在干地、不跨域 ⇒ 两条门恒 false，位移结果逐位不变。
            Assert.False(SkillDashPhysicsRules.IsUnderwaterLanding(45f, 30f));
            Assert.False(SkillDashPhysicsRules.IsDomainCrossing(false, false));
            Assert.False(SkillDashPhysicsRules.IsDomainCrossing(true, true));

            // 两类会真拦的样本（水里 / 两个方向的跨域）——证明门不是恒 false 的死代码
            Assert.True(SkillDashPhysicsRules.IsUnderwaterLanding(29f, 30f));
            Assert.True(SkillDashPhysicsRules.IsDomainCrossing(false, true));
            Assert.True(SkillDashPhysicsRules.IsDomainCrossing(true, false));
        }

        // ============================================================================================
        // ④ 缺省 = 旧行为
        // ============================================================================================

        [Fact]
        public void C31_DryGroundInsideSameDomain_ChangesNothing()
        {
            // 干地（地面高于水面）+ 同域：两个判定都为 false ⇒ 落点吸附结果与补片前逐位相同
            const float groundY = 45f;
            const float waterLevel = 30f;
            Assert.False(SkillDashPhysicsRules.IsUnderwaterLanding(groundY, waterLevel));
            Assert.False(SkillDashPhysicsRules.IsDomainCrossing(false, false));
            Assert.False(SkillDashPhysicsRules.IsDomainCrossing(true, true));
        }

        // ============================================================================================
        // ⑤ R3-c-r4：水位门入参口径统一（两处同判据曾各喂一个 y）
        // ============================================================================================

        [Fact]
        public void R3cR4_WaterGateYInput_IsGroundTruthOnBothSides()
        {
            // 统一口径：两侧都喂「贴地射线命中点 y」= 地面真值。
            // 落点吸附（TraversalRuntime）本来就这么写；dash 引擎原先喂吸附后的 candidate.y（= 地面 +0.05f）。
            string sweep = StripWhitespace(ReadSource("src", "SkillPrimitiveComponents.cs"));
            string traversal = StripWhitespace(ReadSource("src", "TraversalRuntime.cs"));

            Assert.Contains("IsUnderwaterLanding(groundHit.point.y,ResolveWaterSurface(candidate))", traversal);
            Assert.Contains("IsLandingUnsafe(currentPos,candidate,groundHit.point.y,groundMask)", sweep);
            // 反锁：dash 引擎不得再拿吸附后的 y 去判水位（旧口径 = 水面门被偷偷放宽 5cm）
            Assert.DoesNotContain("IsUnderwaterLanding(candidate.y", sweep);

            // R1 注释订正：调用路径是 4 条不是 2 条，且四条名字都在
            Assert.Contains("4条调用路径", sweep);
            Assert.DoesNotContain("本方法的两条调用路径", sweep);
            Assert.Contains("dash_move", sweep);
            Assert.Contains("DdPrimitiveDash.Update", sweep);
            Assert.Contains("ExecuteCharge", sweep);
            Assert.Contains("ResolveDisplacementTarget", sweep);
        }

        [Fact]
        public void R3cR4_LiftedCandidateYWouldLoosenTheKneeThresholdByFiveCentimeters()
        {
            // 0.4m 阈值两侧 + 抬升带：这一格就是两引擎口径不一致的可观察面
            const float water = 30.42f;   // 水面
            const float ground = 30f;     // 地面真值：水深 0.42m，过膝 ⇒ 拦
            Assert.True(SkillDashPhysicsRules.IsUnderwaterLanding(ground, water));
            Assert.False(SkillDashPhysicsRules.IsUnderwaterLanding(ground + 0.05f, water)); // 抬升后 0.37m ⇒ 旧口径放行

            // 阈值本就「等深放行、过膝拦截」（抬升不参与判定）
            Assert.False(SkillDashPhysicsRules.IsUnderwaterLanding(30f, 30.4f));
            Assert.True(SkillDashPhysicsRules.IsUnderwaterLanding(30f, 30.5f));
        }

        [Fact]
        public void R3cR4_TeleportFourStateTable_DerivesFromToWireNotALiteral()
        {
            string rules = StripWhitespace(ReadSource("src", "Core", "SkillDisplacementRules.cs"));
            // 过滤键单源：从 ToWire(SkillDestinationMode.None) 取，不再手写 "none"（改名只改一处，不会静默退化成五态）
            Assert.Contains("DestinationModeWireNames[i],ToWire(SkillDestinationMode.None)", rules);
            Assert.DoesNotContain("DestinationModeWireNames[i],\"none\"", rules);

            // 行为锁（派生真值不变）：自身位移表去掉 none / to_throw_mark / behind_target / to_marked_point_plain = 四态
            // 八态：B 波 T 新 to_throw_mark、P2-4 新 behind_target、片 4c-2 新 to_marked_point_plain（三者都是自身位移目的地），to_caster 保留（尘 2026-12-09 推翻 C18）
            Assert.Equal(8, SkillDisplacementRules.DestinationModeWireNames.Count);
            Assert.Equal(4, SkillDisplacementRules.TeleportDestinationWireNames.Count);
            Assert.DoesNotContain(SkillDisplacementRules.ToWire(SkillDestinationMode.None),
                SkillDisplacementRules.TeleportDestinationWireNames);
            Assert.DoesNotContain(SkillDisplacementRules.ToWire(SkillDestinationMode.ToThrowMark),
                SkillDisplacementRules.TeleportDestinationWireNames);
            Assert.DoesNotContain(SkillDisplacementRules.ToWire(SkillDestinationMode.BehindTarget),
                SkillDisplacementRules.TeleportDestinationWireNames);
        }

        // ============================================================================================
        // ⑥ R3-c-r5/N1：起点侧也喂地面真值（0.40~0.45m 涉水带整趟放行 = 与落点吸附一致）
        // ============================================================================================

        [Fact]
        public void R3cR5_WaterGateTruthTable_ShallowBandMatchesLandingSnap()
        {
            // 几何：水面 30.42 / 地面真值 30.00 ⇒ 水深 0.42m，正落在「等深放行、过膝拦截」的 5cm 带内。
            // r4：起点侧仍取 currentPos.y；步 2 起那是上一步吸附后的 30.05 ⇒ 判 0.37m「非深水」⇒ 水里起步的
            //     涉水冲刺被截断在 ≈1 步。r5：起点侧改喂脚下地面真值 30.00 ⇒ 每步都判「已在深水」。
            const float water = 30.42f;
            const float ground = 30f;     // 0.42m 涉水带内的地面真值
            const float swamp = 29f;      // 1.42m 深水（游泳）底

            // ① 带内涉水起步：起点侧地面真值 ⇒ 判「已在深水」⇒ 整趟放行；落点吸附 waterGate 关闭 ⇒ 同样放行
            Assert.False(DashWaterGateBlocks(ground, ground, water));
            Assert.False(SnapWaterGateBlocks(ground, ground, water));

            // ② 回归锁：起点侧若回退成 r4 的「上一步抬升后的 y」（30.05 ⇒ 0.37m），截断立刻复现 ⇒ 本锁会红
            Assert.True(DashWaterGateBlocks(ground, ground + 0.05f, water));

            // ③ 深水游泳起步：两路都放行（「游泳中释放冲刺不被自己钉住」口径 r5 零变化）
            Assert.False(DashWaterGateBlocks(ground, swamp, water));
            Assert.False(SnapWaterGateBlocks(ground, swamp, water));

            // ④ 干地起步（山脊 45m）→ 落水：两路都拦（C31 原意，r5 零变化）
            Assert.True(DashWaterGateBlocks(ground, 45f, water));
            Assert.True(SnapWaterGateBlocks(ground, 45f, water));

            // ⑤ 干地落点：两路都放行（缺省 = 旧行为）
            Assert.False(DashWaterGateBlocks(45f, ground, water));
            Assert.False(SnapWaterGateBlocks(45f, ground, water));

            // ⑥ 唯一分岔「水里起步 → 先踏上岸 → 又落回深水」：dash 起点侧此刻看岸（地面真值 = 31）⇒ 拦；
            //    落点吸附取循环不变的 startPos.y（水里）⇒ 整趟闸门关闭 ⇒ 放行。刻意保留的已知差异。
            Assert.True(DashWaterGateBlocks(ground, 31f, water));
            Assert.False(SnapWaterGateBlocks(ground, ground, water));

            // ⑦ 悬空/游泳漂浮起步（站位 30.50 高于水面、脚下是 29.0 深水底，间距 1.5m ≫ 0.1m 贴地容差）：
            //    起点侧退回站位 y ⇒ 判「不在水里」⇒ 落点在水下 ⇒ 两路都拦（不因「脚下是深水」放行空中冲闪）
            Assert.True(DashWaterGateBlocks(ground, 30.5f, water));
            Assert.True(SnapWaterGateBlocks(ground, 30.5f, water));
        }

        [Fact]
        public void R3cR5_StartSideReadsGroundTruth_AndSnapSideStaysUntouched()
        {
            string sweep = StripWhitespace(ReadSource("src", "SkillPrimitiveComponents.cs"));
            string traversal = StripWhitespace(ReadSource("src", "TraversalRuntime.cs"));

            // 起点侧真的发了一发同 mask 的贴地射线（GroundProbeUp / GroundProbeDistance / mask 全复用落点射线那套），
            // 命中点真喂进水判（不是只加参数不消费）
            Assert.Contains("SkillDashPhysicsRules.GroundProbeUp,Vector3.down,outRaycastHitstartHit,"
                            + "SkillDashPhysicsRules.GroundProbeDistance,groundMask,", sweep);
            Assert.Contains("SkillDashPhysicsRules.IsUnderwaterLanding(startGroundY,"
                            + "TraversalRuntime.ResolveWaterSurface(currentPos))", sweep);
            // 兜底口径：射线未命中（悬空 / 虚空）⇒ 退回站位 y（判不了就按旧口径算）
            Assert.Contains("floatstartGroundY=currentPos.y;", sweep);
            // 贴地容差：只对「真站在地面上」的站位用地面真值（否则悬空起步会比落点吸附更宽松 = 新分岔）
            Assert.Contains("privateconstfloatStartGroundSnapMeters=0.1f;", sweep);
            Assert.Contains("&&Mathf.Abs(currentPos.y-startHit.point.y)<=StartGroundSnapMeters", sweep);
            // 反锁：起点侧不得再直拿 currentPos.y / candidate.y 判水位（r4 的窄带回退口径）
            Assert.DoesNotContain("IsUnderwaterLanding(currentPos.y", sweep);
            Assert.DoesNotContain("IsUnderwaterLanding(candidate.y", sweep);

            // mask 单源：门入口把 TryAdvanceStep 那一发落点射线的 mask 传进去，不在门里再手写一份词表
            Assert.Contains("IsLandingUnsafe(currentPos,candidate,groundHit.point.y,groundMask)", sweep);
            Assert.Contains("LayerMask.GetMask(\"terrain\",\"static_solid\",\"piece\",\"Default\")", sweep);

            // 对照侧零改动：落点吸附仍取循环不变的 startPos.y 作 waterGate（r5 只动 dash 引擎侧）
            Assert.Contains("boolwaterGate=!SkillDashPhysicsRules.IsUnderwaterLanding(startPos.y,"
                            + "ResolveWaterSurface(startPos));", traversal);
        }

        /// <summary>
        /// R3-c-r6/G1：起点侧「命中点真喂」这一跳的**单行锁**。r5 的接线反锁只钉了「发同 mask 贴地射线」
        /// 「判水真喂 startGroundY」「兜底= currentPos.y」三段，唯独没钉 `startGroundY = startHit.point.y;`
        /// 这句赋值本身。实测变异自证：把它改成 `startGroundY = currentPos.y;`（= 完整回退 r4：射线白打，
        /// 0.40~0.45m 涉水带截断复活）后，r5 原有 20 条仍全绿 ⇒ 故单列一条独立反锁，定位也直接指向本缺口。
        /// </summary>
        [Fact]
        public void R3cR6_StartGroundYIsFedFromTheHitPoint()
        {
            string sweep = StripWhitespace(ReadSource("src", "SkillPrimitiveComponents.cs"));

            // 命中点必须真的赋给 startGroundY（删掉本行 / 改成 currentPos.y = N1 修复归零）
            Assert.Contains("startGroundY=startHit.point.y;", sweep);
        }

        /// <summary>dash 引擎每步的水面门复合式（镜像 `SkillDashSweep.IsLandingUnsafe` 的水面分支，不含域门）。</summary>
        private static bool DashWaterGateBlocks(float landingGroundY, float startGroundY, float waterLevel)
        {
            if (!SkillDashPhysicsRules.IsUnderwaterLanding(landingGroundY, waterLevel)) return false;
            return !SkillDashPhysicsRules.IsUnderwaterLanding(startGroundY, waterLevel);
        }

        /// <summary>落点吸附的水面门复合式（镜像 `ResolveSafeGroundedDestination`：waterGate 取起点站位 y，整趟不变）。</summary>
        private static bool SnapWaterGateBlocks(float landingGroundY, float startPosY, float waterLevel)
        {
            bool waterGate = !SkillDashPhysicsRules.IsUnderwaterLanding(startPosY, waterLevel);
            return waterGate && SkillDashPhysicsRules.IsUnderwaterLanding(landingGroundY, waterLevel);
        }

        private static string StripWhitespace(string s)
        {
            var sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                if (char.IsWhiteSpace(s[i])) continue;
                sb.Append(s[i]);
            }
            return sb.ToString();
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
    }
}
