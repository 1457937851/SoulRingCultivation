using System;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // m18 真身相机抬高（片 2 行为生效）接线源码锁。
    // 为什么需要源码锁：Harmony 补丁与陨石演出的压制/释放全在 UnityEngine 宿主层，离线 xUnit 跑不到；
    // 只能锁「源码里必须出现/必须不出现什么」+ 真文件变异自证。纪律：先 StripComments 再匹配
    // （注释里出现同名串会假绿）。片 1 的纯规则由 CameraLiftRulesTests 负责，本文件只管接线事实。
    //
    // 三审缺口归属（本文件是它们的主要证据面）：
    //   G1 严格下限 max(back, 1.2m)：宿主只能经 Core 的 ComposedBackMeters 取后撤量，禁自己 +fpsGate；
    //   G2 fpsGate 结果必须**真进** targetBack：宿主赋值式 + Core 合成体（consume DistanceGate / 取 max 非加号）
    //      + 规则侧影子分歧断言（CameraLiftRulesTests）三段互锁；
    //   G3 headroom 球投覆盖后撤：两路球投（+up 预算总上升量、后撤方向自身净空）；
    //   V5 相机静态态复位落在不受 CfgEnabled 门控的落点（DouluoDalu.Update 世界态跳变），陨石模块不再持有。
    public sealed class CameraLiftWiringLockTests
    {
        private const string PatchFile = "CameraLiftPatches.cs";
        private const string RulesFile = "CameraLiftRules.cs";
        private const string MeteorFile = "MeteorDescentRuntime.cs";
        private const string MorphFile = "BeastMorph.cs";
        private const string ConsoleFile = "ConsoleCommands.cs";
        private const string PluginFile = "DouluoDalu.cs";

        // ============================================================================================
        // 1. Harmony 挂载点与位移公式（只改 __result，两个分量都在）
        // ============================================================================================

        [Fact]
        public void PatchTarget_IsGameCameraGetOffsetedEyePos_AsPostfix()
        {
            string patch = Code("src", PatchFile);
            // 低级①（类名 101:1 惯例）：[HarmonyPatch] 类一律 Patch<目标><动作>，与 CombatPatches/BoneUIPatches 同族
            Assert.Equal(1, CountOf(patch, "public static class PatchCameraLiftEyePos"));
            Assert.DoesNotContain("class CameraLiftPatches", patch);
            Assert.Contains("[HarmonyPatch(typeof(GameCamera), \"GetOffsetedEyePos\")]", patch);
            Assert.Contains("[HarmonyPostfix]", patch);
            // 反编译签名：private Vector3 GetOffsetedEyePos() 无参；Postfix 必须拿 ref __result 才能加偏移
            Assert.Contains("ref Vector3 __result", patch);
            // 旧类名不得在注释外的代码里留下（重命名残口会让 Harmony 注册与锁的口径分叉）
            Assert.DoesNotContain("CameraLiftPatches.", patch);
        }

        [Fact]
        public void ResultFormula_HasUpLiftAndViewAxisBackComponents()
        {
            string patch = Code("src", PatchFile);
            Assert.Contains("__result += Vector3.up * s_lift", patch);
            Assert.Contains("(-forward) * s_back", patch);
            // 后撤方向必须来自眼位视轴（-m_eye.forward），不能自己发明世界坐标方向
            Assert.Contains("player.m_eye.forward", patch);
            // G3：视轴只取一次，后撤探测方向与最终写入方向共用同一个 forward（禁两处各取一份）
            Assert.Equal(1, CountOf(patch, "player.m_eye.forward"));
        }

        [Fact]
        public void OriginalCameraFields_AreNeverWritten_OnlyResultIsTouched()
        {
            string patch = Code("src", PatchFile);
            // 尘裁决 2 的技术前提：只写 __result，绝不写原版相机字段（否则真身结束无法干净回原机位）
            Assert.DoesNotContain("m_distance =", patch);
            Assert.DoesNotContain("m_minDistance =", patch);
            Assert.DoesNotContain("m_maxDistance =", patch);
            Assert.DoesNotContain("m_3rdOffset =", patch);
            Assert.DoesNotContain("m_3rdCombatOffset =", patch);
            Assert.DoesNotContain("m_fpsOffset =", patch);
            Assert.DoesNotContain("m_blockCameraMask =", patch);
            Assert.DoesNotContain("transform.position", patch);
            Assert.DoesNotContain("transform.rotation", patch);
            // 反射只读：GetValue 在、SetValue 不在
            Assert.Contains("s_distanceField.GetValue(cam)", patch);
            Assert.DoesNotContain("SetValue", patch);
        }

        // ============================================================================================
        // 2. G1/G2：fpsGate 结果必须真进 targetBack（严格下限，不是叠加）
        // ============================================================================================

        [Fact]
        public void FpsFloor_EntersTargetBack_ThroughCoreComposition()
        {
            string postfix = MethodCode("private static void Postfix(GameCamera __instance, ref Vector3 __result)", "src", PatchFile);
            string patch = Code("src", PatchFile);

            // G2 主锁：宿主对 targetBack 的赋值**只能**来自 Core 合成函数（含 fpsGate 贡献）。
            // 变异「删 +fpsGate 保留调用」「改回 BackMeters(height)」都必须打在这条断言上。
            Assert.Contains("targetBack = CameraLiftRules.ComposedBackMeters(height, distance);", postfix);
            Assert.Equal(1, CountOf(postfix, "CameraLiftRules.ComposedBackMeters("));
            // 旧叠加式与裸公式两条退路都禁：宿主不许自己拼下限，也不许绕开合成直接取公式值
            Assert.DoesNotContain("fpsGate", postfix);
            Assert.DoesNotContain("targetBack = CameraLiftRules.BackMeters", postfix);
            Assert.DoesNotContain("targetBack = CameraLiftRules.BackMeters(height)", patch);

            // G2 第二段：Core 合成体必须真的「消费 DistanceGate 且取 max 而非相加」
            string compose = MethodCode("public static float ComposedBackMeters(float worldHeight, float cameraDistance)", "src", "Core", RulesFile);
            Assert.Contains("DistanceGate(cameraDistance)", compose);
            Assert.Contains("BackMeters(worldHeight)", compose);
            Assert.Contains("back < gate ? gate : back", compose);
            Assert.DoesNotContain("back + gate", compose);

            // G2 第三段（行为侧）在 CameraLiftRulesTests.ComposedBackMeters_IsStrictLowerBound_MaxNotSum：
            // 影子 oracle + 每例强制分歧断言，删贡献/改加号都会红。
        }

        [Fact]
        public void BackComposition_IsEvaluatedBeforeTerrainGates()
        {
            string postfix = MethodCode("private static void Postfix(GameCamera __instance, ref Vector3 __result)", "src", PatchFile);
            // 顺序锁必须夹**Postfix 体内的调用点**（探针实现在下面的私有方法里，拿全文件 IndexOf /
            // 会永远测不到调用顺序——本条变异自证教训：M3 把地形门挪到前面仍假绿）。
            int compose = postfix.IndexOf("CameraLiftRules.ComposedBackMeters", StringComparison.Ordinal);
            int terrainGate = postfix.IndexOf("TryClearanceMeters(__instance, eye, Vector3.up", StringComparison.Ordinal);
            Assert.True(compose > 0, "Postfix 里必须调用 ComposedBackMeters（第一人称严格下限）");
            Assert.True(terrainGate > 0, "Postfix 里必须调用 TryClearanceMeters（净空探测）");
            Assert.True(compose < terrainGate,
                "R2 第一人称下限必须先于 R1 地形门：先定后撤量，再按净空钳两个分量");
        }

        [Fact]
        public void TargetBack_AssignmentSitesAreCountLocked()
        {
            // X5 硬化（闸门报告 §8.1 实证漏判面）：早先的锁只断言「含 ComposedBackMeters 那一句赋值」，
            // 于是「精确赋值之后再追加一句 targetBack = 0f; 覆盖」仍能全绿（fpsGate 贡献被静默抹掉）。
            // 这里用**计数锁**封死：Postfix 内 targetBack 的赋值点恰 5 处——
            //   ① 声明归零 ② G1 合成（ComposedBackMeters） ③ camtune 覆盖 ④ 垂直预算回填 ⑤ 后撤方向净空钳制。
            // 多一处（即追加覆盖）就红；改 RHS 也会被下面逐条钉住。
            string postfix = MethodCode("private static void Postfix(GameCamera __instance, ref Vector3 __result)", "src", PatchFile);
            Assert.Equal(5, CountOf(postfix, "targetBack ="));
            // 归零赋值只允许出现在声明处（追加 targetBack = 0f; 会变成 2 处）
            Assert.Equal(1, CountOf(postfix, "targetBack = 0f"));
            Assert.Contains("float targetBack = 0f;", postfix);
            // 五个赋值点的具体形态逐条钉住
            Assert.Contains("targetBack = CameraLiftRules.ComposedBackMeters(height, distance);", postfix);
            Assert.Contains("targetBack = CameraLiftRules.TuneBack;", postfix);
            Assert.Contains("targetBack = clamped.Back;", postfix);
            Assert.Contains("targetBack = CameraLiftRules.ClampByHeadroom(targetBack, clearance);", postfix);
        }

        // ============================================================================================
        // 3. G3：净空钳制必须覆盖「后撤的向上分量」与「后撤方向自身净空」
        // ============================================================================================

        [Fact]
        public void HeadroomClamp_CoversBothRiseBudgetAndBackDirection()
        {
            string postfix = MethodCode("private static void Postfix(GameCamera __instance, ref Vector3 __result)", "src", PatchFile);
            string patch = Code("src", PatchFile);

            // ① 垂直预算：总上升量（lift + 后撤向上分量）走 Core 的 RiseMeters/ClampRiseByHeadroom
            Assert.Contains("CameraLiftRules.RiseMeters(targetLift, targetBack, -forward.y)", postfix);
            Assert.Contains("CameraLiftRules.ClampRiseByHeadroom(", postfix);
            Assert.Contains("targetLift = clamped.Lift;", postfix);
            Assert.Contains("targetBack = clamped.Back;", postfix);

            // ② 后撤方向自身净空：第二路球投沿 -forward（与写入方向同一个 forward）
            Assert.Contains("TryClearanceMeters(__instance, eye, -forward, targetBack, out clearance)", postfix);
            Assert.Contains("targetBack = CameraLiftRules.ClampByHeadroom(targetBack, clearance);", postfix);
            Assert.Equal(2, CountOf(postfix, "TryClearanceMeters(__instance, eye,"));

            // 探针实现本体：SphereCast + 相机遮挡层 + Core 常量（半径/余量），零 Unity 常量内联
            Assert.Contains("Physics.SphereCast(", patch);
            Assert.Contains("CameraLiftRules.HeadroomProbeRadiusMeters", patch);
            Assert.Contains("CameraLiftRules.HeadroomPaddingMeters", patch);
            Assert.Contains("m_blockCameraMask", patch);
            Assert.Contains("QueryTriggerInteraction.Ignore", patch);

            // 规则侧几何锁在 CameraLiftRulesTests.ClampRiseByHeadroom_HeadDown_*（俯角 5/10/30/60°）
        }

        [Fact]
        public void Smoothing_CoversBothAxes_AndSnapsToZero()
        {
            string patch = Code("src", PatchFile);
            Assert.Equal(2, CountOf(patch, "Mathf.SmoothDamp"));
            Assert.Contains("CameraLiftRules.SmoothTimeSeconds", patch);
            // 收敛后钉 0：真身结束必须严格回原机位（不留 1e-5 残差）；阈值出自 Core 常量单源
            Assert.Contains("CameraLiftRules.SnapEpsilonMeters", patch);
            Assert.DoesNotContain("1e-4f", patch);
            Assert.Contains("s_lift = 0f", patch);
            Assert.Contains("s_back = 0f", patch);
        }

        [Fact]
        public void ReflectionDegrade_IsCachedNullCheckedAndWarnsExactlyOnce()
        {
            string patch = Code("src", PatchFile);
            // 静态缓存（不每帧 GetField）
            Assert.Contains("AccessTools.Field(typeof(GameCamera), \"m_distance\")", patch);
            Assert.Contains("private static readonly FieldInfo s_distanceField", patch);
            // 空判早退 + 一次 warning
            Assert.Contains("if (s_distanceField == null)", patch);
            Assert.Equal(1, CountOf(patch, "s_warnedDistanceField = true;"));
            Assert.Equal(1, CountOf(patch, "Log.LogWarning"));
            // 降级语义写死在警告文本里，端内可读
            Assert.Contains("降级为不抬升", patch);
            // R9/Gate b：新文件零 catch（判空早退即可，不吞异常）
            Assert.DoesNotContain("catch", patch);
        }

        // ============================================================================================
        // 4. R6 陨石天降演出压制：Begin 压制 / Recover 释放，计数入口成对
        // ============================================================================================

        [Fact]
        public void Meteor_SuppressesOnceAtBegin_AndReleasesThroughCleanup()
        {
            string meteor = Code("src", MeteorFile);

            string begin = MethodCode("private void BeginDescent()", "src", MeteorFile);
            Assert.Contains("CameraLiftRules.Suppress()", begin);
            Assert.Contains("_cameraLiftSuppressed = true", begin);
            // 顺序：本控制器先进入演出态，再压制相机（避免「压制了但演出没起」的悬挂窗口）
            Assert.True(begin.IndexOf("_descentStarted = true;", StringComparison.Ordinal)
                        < begin.IndexOf("CameraLiftRules.Suppress()", StringComparison.Ordinal));

            string release = MethodCode("private void ReleaseCameraLiftSuppression()", "src", MeteorFile);
            Assert.Contains("if (!_cameraLiftSuppressed) return;", release);
            Assert.Equal(1, CountOf(release, "CameraLiftRules.Release()"));

            // RecoverBody（落地帧恢复本体）必经 CleanupVisuals ⇒ 「Recover 释放」有实链路
            string recover = MethodCode("private void RecoverBody()", "src", MeteorFile);
            Assert.Contains("CleanupVisuals();", recover);
            string cleanup = MethodCode("private void CleanupVisuals()", "src", MeteorFile);
            Assert.Contains("ReleaseCameraLiftSuppression();", cleanup);

            // 世界卸载路径不经过 CleanupVisuals，必须单独释放（幂等）
            string worldExit = MethodCode("internal void ReleaseForWorldExit()", "src", MeteorFile);
            Assert.Contains("ReleaseCameraLiftSuppression();", worldExit);

            // 全文件成对：压制 1 处、释放 1 处（都在计数入口上），接线下限由 CameraLiftRules.Release 保底
            Assert.Equal(1, CountOf(meteor, "CameraLiftRules.Suppress()"));
            Assert.Equal(1, CountOf(meteor, "CameraLiftRules.Release()"));
            Assert.Equal(2, CountOf(meteor, "ReleaseCameraLiftSuppression();"));
            // 陨石模块对相机规则的**全部**引用只剩这对入口（2 处）：相机静态态复位已按 V5 搬走
            Assert.Equal(2, CountOf(meteor, "CameraLiftRules."));
        }

        // ============================================================================================
        // 5. V5：相机静态态复位落在不受 CfgEnabled 门控的落点
        // ============================================================================================

        [Fact]
        public void WorldExitCameraReset_LivesBeforeCfgGate_AndNotInMeteorModule()
        {
            string update = MethodCode("void Update()", "src", PluginFile);

            int resetRules = update.IndexOf("CameraLiftRules.ResetOnExitWorld();", StringComparison.Ordinal);
            int resetPatch = update.IndexOf("PatchCameraLiftEyePos.ResetOnExitWorld();", StringComparison.Ordinal);
            int gate = update.IndexOf("if (!CfgEnabled.Value) return;", StringComparison.Ordinal);

            Assert.True(gate > 0, "CfgEnabled 早退锚点缺失——锁本身失效，先修锚点再谈相机复位归属");
            Assert.True(resetRules > 0, "Update 里必须调 CameraLiftRules.ResetOnExitWorld()（清压制计数与 dd_camtune 覆盖）");
            Assert.True(resetPatch > 0, "Update 里必须调 PatchCameraLiftEyePos.ResetOnExitWorld()（清平滑偏移）");
            // V5 核心：必须在**总开关早退之前**——门控链后（inWorld=false 分支 → SkillSystem.ResetOnExitWorld
            // → MeteorDescentRuntime.ResetOnExitWorld）的旧落点在 CfgEnabled=false 时整条丢失
            Assert.True(resetRules < gate, "相机静态态复位落在了 CfgEnabled 早退之后：总开关关掉就静默丢失（V5 回归）");
            Assert.True(resetPatch < gate, "平滑态复位落在了 CfgEnabled 早退之后（V5 回归）");

            // 落点形态：独立的世界态跳变检测（真→假），与世界内清理链解耦
            Assert.Contains("bool inWorld = ZNetScene.instance != null && Hud.instance != null;", update);
            Assert.Contains("if (s_cameraLiftInWorld && !inWorld)", update);
            Assert.Contains("s_cameraLiftInWorld = inWorld;", update);
            Assert.True(update.IndexOf("if (s_cameraLiftInWorld && !inWorld)", StringComparison.Ordinal)
                        < gate, "世界态跳变检测本身必须也在早退之前（否则等于没搬）");

            // 计数互锁：整份 Update 里每个复位入口恰好一处（多处 = 两处各写，改一处忘另一处）
            Assert.Equal(1, CountOf(update, "CameraLiftRules.ResetOnExitWorld();"));
            Assert.Equal(1, CountOf(update, "PatchCameraLiftEyePos.ResetOnExitWorld();"));

            // 依赖倒置回归锁：陨石模块不得再持有相机复位（含类名引用）
            string meteor = Code("src", MeteorFile);
            Assert.DoesNotContain("CameraLiftRules.ResetOnExitWorld", meteor);
            Assert.DoesNotContain("PatchCameraLiftEyePos", meteor);
            Assert.DoesNotContain("ResetRuntimeState", meteor);

            // 命名对齐（低级⑤）：退世界复位一律叫 ResetOnExitWorld，全仓不得再有 ResetRuntimeState
            Assert.DoesNotContain("ResetRuntimeState", Code("src", "Core", RulesFile));
            Assert.DoesNotContain("ResetRuntimeState", Code("src", PatchFile));
            Assert.DoesNotContain("ResetRuntimeState", Code("src", ConsoleFile));
        }

        // ============================================================================================
        // 6. BeastMorph 世界高账本：与 s_trueFormWorldScale 四个清理点逐方法对齐
        // ============================================================================================

        [Fact]
        public void BeastMorph_WorldHeightCleanup_AlignsWithWorldScale_InAllFourSites()
        {
            AssertCleanupPair("public static void PurgeRemote(int pid)", "s_trueFormWorldHeight.Remove(pid)", "s_trueFormWorldScale.Remove(pid)");
            AssertCleanupPair("public static void ClearAllRemote()", "s_trueFormWorldHeight.Remove(remoteTrueKeys[i])", "s_trueFormWorldScale.Remove(remoteTrueKeys[i])");
            AssertCleanupPair("public static void ResetAll()", "s_trueFormWorldHeight.Clear()", "s_trueFormWorldScale.Clear()");
            AssertCleanupPair("public static void ClearTrueForm(Player p)", "s_trueFormWorldHeight.Remove(id)", "s_trueFormWorldScale.Remove(id)");

            string morph = Code("src", MorphFile);
            // 全局计数也必须相等：3 个 Remove + 1 个 Clear（多写一处/漏写一处都红）
            Assert.Equal(CountOf(morph, "s_trueFormWorldScale.Remove("), CountOf(morph, "s_trueFormWorldHeight.Remove("));
            Assert.Equal(3, CountOf(morph, "s_trueFormWorldHeight.Remove("));
            Assert.Equal(CountOf(morph, "s_trueFormWorldScale.Clear()"), CountOf(morph, "s_trueFormWorldHeight.Clear()"));
            Assert.Equal(1, CountOf(morph, "s_trueFormWorldHeight.Clear()"));
        }

        private static void AssertCleanupPair(string signature, string heightLine, string scaleLine)
        {
            string body = MethodCode(signature, "src", MorphFile);
            Assert.Equal(1, CountOf(body, scaleLine));
            Assert.Equal(1, CountOf(body, heightLine));
        }

        [Fact]
        public void BeastMorph_WorldHeight_IsWrittenAtScaleSite_AndRequiresLiveClone()
        {
            string apply = MethodCode("public static bool ApplyTrueFormById(Player p, string soulId, Color? overrideTint)", "src", MorphFile);
            Assert.Contains("s_trueFormWorldHeight[pid] =", apply);
            Assert.Contains("h * k", apply);
            // 世界高与 WorldScale 同一处落账（同帧、同 pid），防两处各写一份漂移
            Assert.True(apply.IndexOf("s_trueFormWorldScale[pid] = desiredWorldScale;", StringComparison.Ordinal)
                        < apply.IndexOf("s_trueFormWorldHeight[pid] =", StringComparison.Ordinal));

            string read = MethodCode("public static bool TryGetTrueFormWorldHeight(Player p, out float worldHeight)", "src", MorphFile);
            // R11 双条件：字典有值但克隆体已被外部销毁 ⇒ 不抬升
            Assert.Contains("s_trueForms.TryGetValue", read);
            Assert.Contains("clone == null", read);
            Assert.Contains("s_trueFormWorldHeight.TryGetValue", read);
            Assert.Contains("!(h > 0f)", read);
            Assert.Contains("float.IsNaN(h)", read);
            Assert.Contains("float.IsInfinity(h)", read);
        }

        // ============================================================================================
        // 7. 片 1 探针/调参接线：只读探针不写相机字段；包围盒单源；文案数字从常量派生
        // ============================================================================================

        [Fact]
        public void ConsoleCommands_RegisterCamProbeAndCamTune()
        {
            string console = Code("src", ConsoleFile);
            Assert.Contains("RegisterReadOnly(\"dd_camprobe\"", console);
            Assert.Contains("RegisterAdminCheat(\"dd_camtune\"", console);
        }

        [Fact]
        public void CamProbe_ReadsSixCameraFieldsAndCloneBounds_WithoutWriting()
        {
            string probe = MethodCode("private static void DdCamProbe(Terminal.ConsoleEventArgs args)", "src", ConsoleFile);
            Assert.Contains("GameCamera.instance", probe);
            Assert.Contains("GetField(\"m_distance\"", probe);
            Assert.Contains("cam.m_minDistance", probe);
            Assert.Contains("cam.m_maxDistance", probe);
            Assert.Contains("cam.m_3rdOffset", probe);
            Assert.Contains("cam.m_3rdCombatOffset", probe);
            Assert.Contains("cam.m_fpsOffset", probe);
            Assert.Contains("BeastMorph.TrueFormCloneOf", probe);
            Assert.Contains("BeastMorph.TryGetTrueFormWorldHeight", probe);
            Assert.Contains("CameraLiftRules.LiftMeters", probe);
            Assert.Contains("CameraLiftRules.BackMeters", probe);
            Assert.Contains("CameraLiftRules.DistanceGate", probe);
            // 只读：探针绝不写原版相机字段/反射写值
            Assert.DoesNotContain("m_distance =", probe);
            Assert.DoesNotContain("SetValue", probe);
        }

        [Fact]
        public void CamProbe_DelegatesRendererBoundsToSingleSource()
        {
            // 低级②：包围盒收集单源——探针必须委托 BeastMorph.TryRendererBounds，
            // 不得再手写一份 GetComponentsInChildren<Renderer> + min/max 循环（同语义两处各写必漂移）
            string probe = MethodCode("private static void DdCamProbe(Terminal.ConsoleEventArgs args)", "src", ConsoleFile);
            Assert.Contains("BeastMorph.TryRendererBounds(clone, out", probe);
            Assert.DoesNotContain("GetComponentsInChildren<Renderer>", probe);
            Assert.DoesNotContain("Encapsulate", probe);

            // 单源侧：那份收集必须是 public（同程序集探针可委托），且全文件只有一份定义
            string morph = Code("src", MorphFile);
            Assert.Contains("public static bool TryRendererBounds(GameObject go, out Bounds bounds)", morph);
            Assert.Equal(1, CountOf(morph, "static bool TryRendererBounds("));
            // 世界高测量复用同一份（BoundsHeight），防两条测量链各算一套
            Assert.Contains("return TryRendererBounds(go, out b) ? b.size.y : 0f;", morph);
        }

        [Fact]
        public void CamProbeAndTune_TextNumbersDeriveFromConstants()
        {
            // 低级③：用户可见文案里的公式数字必须从常量派生（改常量文案自动跟随），禁硬编码。
            string tune = MethodCode("private static void DdCamTune(Terminal.ConsoleEventArgs args)", "src", ConsoleFile);
            Assert.DoesNotContain("0.55H", tune);
            Assert.DoesNotContain("0.85H", tune);
            Assert.DoesNotContain("−1.2", tune);
            Assert.DoesNotContain("−2.0", tune);
            Assert.Contains("CameraLiftRules.LiftPerHeight", tune);
            Assert.Contains("CameraLiftRules.LiftBaseMeters", tune);
            Assert.Contains("CameraLiftRules.BackPerHeight", tune);
            Assert.Contains("CameraLiftRules.BackBaseMeters", tune);
            Assert.Contains("CameraLiftRules.MinFpsBackMeters", tune);

            // 探针的合成后撤也必须走 Core 单源（G1 语义只有一处实现，端内显示不会和运行时打架）
            string probe = MethodCode("private static void DdCamProbe(Terminal.ConsoleEventArgs args)", "src", ConsoleFile);
            Assert.Contains("CameraLiftRules.ComposedBackMeters(", probe);
            Assert.DoesNotContain("back + gate", probe);
        }

        [Fact]
        public void CamTune_ParsesInvariantAndUsesCoreOverrideState()
        {
            string tune = MethodCode("private static void DdCamTune(Terminal.ConsoleEventArgs args)", "src", ConsoleFile);
            Assert.Contains("CameraLiftRules.TrySetTune", tune);
            Assert.Contains("CameraLiftRules.ClearTune", tune);
            Assert.Contains("System.Globalization.CultureInfo.InvariantCulture", tune);
        }

        // ============================================================================================
        // 8. 红线：零新 cfg / RPC / ZDO / CSV
        // ============================================================================================

        [Fact]
        public void RedLines_NoCfgRpcZdoInCameraPatch()
        {
            string patch = Code("src", PatchFile);
            Assert.DoesNotContain("RPC_", patch);
            Assert.DoesNotContain("ZDO", patch);
            Assert.DoesNotContain("ConfigEntry", patch);
            Assert.DoesNotContain("Config.Bind", patch);
            Assert.DoesNotContain("m_nview", patch);
            // 默认常量只在 Core 单源；补丁不得内联公式数字
            Assert.DoesNotContain("0.55f", patch);
            Assert.DoesNotContain("0.85f", patch);
            // 行为数字也一律走 Core 常量（低级④）
            Assert.Contains("CameraLiftRules.StaleCallGuardSeconds", patch);
        }

        // ============================================================================================
        // 9. §16 文档↔常量锁（闸门报告 §8.2）：只钉**常量**，不钉算例/端内测量值
        // ============================================================================================

        [Fact]
        public void ParamsContractSection16_FormulaLiteralsMatchCoreConstants()
        {
            // 16.1 裁决表里的公式字面数字必须与 Core 常量一致（改任一侧即红）。
            // 注意锚点行里不要有日期：② 行后半句带「2026-12-04」，故只取日期之前那一段。
            string sec = Section16();

            var decision1 = NumbersIn(LineWith(sec, "① 按体型抬升"));
            AssertNumbers(new[]
            {
                (double)CameraLiftRules.LiftPerHeight, CameraLiftRules.LiftBaseMeters,
                CameraLiftRules.BackPerHeight, CameraLiftRules.BackBaseMeters,
                CameraLiftRules.LiftCapMeters, CameraLiftRules.BackCapMeters,
            }, decision1, "16.1 ① 行（0.55/1.2/0.85/2.0/9/14）");

            string row2 = LineWith(sec, "② 第一人称强制最小距离");
            // 只取「判据 + 下限」那半句：后半句带「见 16.7」小节号与「2026-12-04」日期，混进来会污染数字序列
            int cut = row2.IndexOf("；该判据", StringComparison.Ordinal);
            Assert.True(cut > 0, "16.1 ② 行缺少「；该判据」分隔锚点（锁失效，先修锚点）");
            var decision2 = NumbersIn(row2.Substring(0, cut));
            AssertNumbers(new[]
            {
                (double)CameraLiftRules.FpsDistanceThreshold, CameraLiftRules.MinFpsBackMeters,
            }, decision2, "16.1 ② 行（m_distance ≤ 0 的判据 0 与下限 1.2）");
        }

        [Fact]
        public void ParamsContractSection16_ConstantTableMatchesCoreConstants()
        {
            string table = ConstantTable16();

            // 表行格式：「| `常量` / `常量` | 值 / 值 | 含义 |」——只读前两列（含义列里的算例数字不参与锁）
            int rows = 0;
            int names = 0;
            var tableRows = new System.Text.StringBuilder();
            foreach (string line in table.Replace("\r\n", "\n").Split('\n'))
            {
                if (!line.TrimStart().StartsWith("| `", StringComparison.Ordinal)) continue;
                tableRows.AppendLine(line);
                string[] cells = line.Split('|');
                Assert.True(cells.Length >= 4, "§16.2 表行格式异常（少于三列）：" + line);
                var rowNames = BacktickedTokens(cells[1]);
                var rowValues = SlashSeparatedFloats(cells[2]);
                Assert.Equal(rowNames.Count, rowValues.Count);
                for (int i = 0; i < rowNames.Count; i++)
                {
                    Assert.Equal(ExpectedConstant(rowNames[i]), rowValues[i], 4);
                    names++;
                }
                rows++;
            }

            Assert.Equal(9, rows);
            Assert.Equal(14, names);

            // 表行里不得混入端内测量值/算例（它们只能出现在正文，见 16.2 后的「表外数字不进锁」说明）：
            // 一旦被塞进常量表行，锁就不该放行
            string rowsText = tableRows.ToString();
            foreach (string measurement in new[] { "17.47", "12.85", "14.05", "14.44", "10.27", "8.4085" })
            {
                Assert.DoesNotContain(measurement, rowsText);
            }
        }

        [Fact]
        public void ParamsContractSection16_DeclaresFpsPrerequisiteAndKnownCandidates()
        {
            // 文档要如实登记两类「不能只看数字」的前提：原版 FPS 判据不可达（尘拍板维持现状）
            // 与第三球投候选未实施（防后人误当已实施）。这是文字存在性锁，不涉及数值。
            string sec = Section16();
            Assert.Contains("### 16.7", sec);
            Assert.Contains("m_minDistance", sec);
            Assert.Contains("维持判据不改", sec);
            Assert.Contains("防御性", sec);
            Assert.Contains("未实施", sec);
            Assert.Contains("第三次垂直球投", sec);
        }

        /// <summary>§16 常量名 → 期望值（唯一真源 = Core 常量；新增常量必须在这里登记，否则计数锁红）。</summary>
        private static float ExpectedConstant(string name)
        {
            switch (name)
            {
                case "LiftPerHeight": return CameraLiftRules.LiftPerHeight;
                case "LiftBaseMeters": return CameraLiftRules.LiftBaseMeters;
                case "BackPerHeight": return CameraLiftRules.BackPerHeight;
                case "BackBaseMeters": return CameraLiftRules.BackBaseMeters;
                case "LiftCapMeters": return CameraLiftRules.LiftCapMeters;
                case "BackCapMeters": return CameraLiftRules.BackCapMeters;
                case "MinFpsBackMeters": return CameraLiftRules.MinFpsBackMeters;
                case "FpsDistanceThreshold": return CameraLiftRules.FpsDistanceThreshold;
                case "SmoothTimeSeconds": return CameraLiftRules.SmoothTimeSeconds;
                case "HeadroomProbeRadiusMeters": return CameraLiftRules.HeadroomProbeRadiusMeters;
                case "HeadroomPaddingMeters": return CameraLiftRules.HeadroomPaddingMeters;
                case "SnapEpsilonMeters": return CameraLiftRules.SnapEpsilonMeters;
                case "StaleCallGuardSeconds": return CameraLiftRules.StaleCallGuardSeconds;
                case "MaxTuneMeters": return CameraLiftRules.MaxTuneMeters;
                default: throw new Xunit.Sdk.XunitException("§16 常量表出现未登记的常量名：" + name);
            }
        }

        /// <summary>取出 `docs/参数契约.md` 的 §16 全文（到下一个二级标题或文末为止）。</summary>
        private static string Section16()
        {
            string doc = ReadSource("docs", "参数契约.md");
            int start = doc.IndexOf("## 16. 真身相机抬高", StringComparison.Ordinal);
            Assert.True(start > 0, "参数契约.md 缺少 §16 标题（锁锚点失效，先修锚点再谈数值锁）");
            int next = doc.IndexOf("\n## ", start + 4, StringComparison.Ordinal);
            return next < 0 ? doc.Substring(start) : doc.Substring(start, next - start);
        }

        /// <summary>取 §16 内 16.2 常量表整段（从头到下一个 `### ` 标题）。</summary>
        private static string ConstantTable16()
        {
            string sec = Section16();
            int head = sec.IndexOf("### 16.2", StringComparison.Ordinal);
            Assert.True(head > 0, "§16 缺少 16.2 常量清单小节（锁锚点失效）");
            int next = sec.IndexOf("\n### ", head + 4, StringComparison.Ordinal);
            return next < 0 ? sec.Substring(head) : sec.Substring(head, next - head);
        }

        private static string LineWith(string text, string marker)
        {
            foreach (string line in text.Replace("\r\n", "\n").Split('\n'))
            {
                if (line.IndexOf(marker, StringComparison.Ordinal) >= 0) return line;
            }
            Assert.Fail("§16 里找不到含「" + marker + "」的行（锁锚点失效）");
            return string.Empty;
        }

        /// <summary>抽出一段文本里的所有无符号小数（文档用 U+2212 减号，故这里只会抽到正数）。</summary>
        private static System.Collections.Generic.List<double> NumbersIn(string text)
        {
            var list = new System.Collections.Generic.List<double>();
            int i = 0;
            while (i < text.Length)
            {
                if (char.IsDigit(text[i]))
                {
                    int start = i;
                    while (i < text.Length && (char.IsDigit(text[i]) || text[i] == '.')) i++;
                    double v;
                    if (double.TryParse(text.Substring(start, i - start), System.Globalization.NumberStyles.Float,
                            System.Globalization.CultureInfo.InvariantCulture, out v)) list.Add(v);
                }
                else i++;
            }
            return list;
        }

        private static void AssertNumbers(double[] expected, System.Collections.Generic.List<double> actual, string label)
        {
            Assert.True(expected.Length == actual.Count,
                label + " 数字个数不符：文档 " + actual.Count + " 个，期望 " + expected.Length + " 个");
            for (int i = 0; i < expected.Length; i++)
            {
                Assert.True(Math.Abs(expected[i] - actual[i]) < 1e-4,
                    label + " 第 " + (i + 1) + " 个数字不符：文档 " + actual[i] + "，Core 常量 " + expected[i]);
            }
        }

        private static System.Collections.Generic.List<string> BacktickedTokens(string cell)
        {
            var list = new System.Collections.Generic.List<string>();
            foreach (string part in cell.Split('`')) list.Add(part.Trim());
            // 偶数下标是 ` 之间的内容
            var names = new System.Collections.Generic.List<string>();
            for (int i = 1; i < list.Count; i += 2) names.Add(list[i]);
            return names;
        }

        private static System.Collections.Generic.List<float> SlashSeparatedFloats(string cell)
        {
            var list = new System.Collections.Generic.List<float>();
            foreach (string part in cell.Split('/'))
            {
                string token = part.Trim();
                if (token.Length == 0) continue;
                float v;
                Assert.True(float.TryParse(token, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out v), "§16.2 值不可解析：" + token);
                list.Add(v);
            }
            return list;
        }

        // ============================================================================================
        // 工具（与 FrozenKingWaveWiringLockTests 同口径：RepoRoot + SourceLockKit）
        // ============================================================================================

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static string Code(params string[] parts)
        {
            return SourceLockKit.StripComments(ReadSource(parts));
        }

        private static string MethodCode(string signature, params string[] parts)
        {
            return SourceLockKit.StripComments(
                SourceLockKit.ExtractMethodBody(ReadSource(parts), signature));
        }

        private static int CountOf(string text, string needle)
        {
            int count = 0;
            int at = 0;
            while (true)
            {
                int hit = text.IndexOf(needle, at, StringComparison.Ordinal);
                if (hit < 0) return count;
                count++;
                at = hit + needle.Length;
            }
        }
    }
}
