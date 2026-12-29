using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 联机表现 C · Wave 2 源码锁（规格 §7.2 B 1~13）：批 A/B/C 盖 ①②③④⑤⑥⑦⑧⑨⑩⑪，
    /// 批 D/E 补 ⑫ 链跳 / ⑬ 位移 / ⑭ EventFx 配方单源 + DdDelayedFx / ⑮ 事件发送点（P0/P1/P2）与 delay 常量单源。
    /// </summary>
    public sealed class RemoteVisualWave2Tests
    {
        private const string CoopFile = "src/CoopSyncManager.cs";
        private const string ComponentsFile = "src/SkillPrimitiveComponents.cs";
        private const string ProjectilesFile = "src/SkillProjectiles.cs";
        private const string OrbitFile = "src/OrbitVolleyRuntime.cs";
        private const string VisualBuilderFile = "src/SkillProjectileVisualBuilder.cs";
        private const string FxRuntimeFile = "src/RemoteCastFxRuntime.cs";
        private const string ProjRuntimeFile = "src/RemoteCastProjectileRuntime.cs";
        private const string CodecFile = "src/Core/SkillFxEventCodec.cs";
        private const string LayoutRulesFile = "src/Core/SkillVolleyLayoutRules.cs";

        // ==========================================================================================
        // ① RPC 常量 / 注册 / 薄壳 / 位次
        // ==========================================================================================

        [Fact]
        public void Lock01_SkillFxEventRpc_ConstantRegisterShell_UniqueAndAppendedAtTail()
        {
            string coop = ReadStripped(CoopFile);
            Assert.Equal(1, CountOf(coop, "public const string RpcSkillFxEvent = \"DdSkillFxEvent\";"));
            Assert.Equal(1, CountOf(coop, "\"DdSkillFxEvent\""));
            Assert.Equal(1, CountOf(coop, "ZRoutedRpc.instance.Register<ZPackage>(RpcSkillFxEvent, RPC_SkillFxEvent);"));
            Assert.Equal(1, CountOf(coop, "private static void RPC_SkillFxEvent("));

            string shell = SourceLockKit.ExtractMethodBody(coop, "private static void RPC_SkillFxEvent(");
            Assert.Contains("RemoteCastFxRuntime.OnRpc(sender, package);", shell);
            Assert.DoesNotContain("catch", shell);

            // 位次：DdStaggerEnemy 之后、s_worldRpcsRegistered = true 之前（既有 37 条一行不动）
            string ensure = SourceLockKit.ExtractMethodBody(coop, "public static void EnsureWorldRpcs()");
            int stagger = ensure.IndexOf("Register<ZDOID, float, Vector3>(\"DdStaggerEnemy\", RPC_StaggerEnemy)", StringComparison.Ordinal);
            int fxEvent = ensure.IndexOf("Register<ZPackage>(RpcSkillFxEvent, RPC_SkillFxEvent)", StringComparison.Ordinal);
            int done = ensure.IndexOf("s_worldRpcsRegistered = true;", StringComparison.Ordinal);
            Assert.True(stagger > 0 && fxEvent > stagger && done > fxEvent,
                "DdSkillFxEvent 必须追加在 DdStaggerEnemy 之后、s_worldRpcsRegistered = true 之前");
            // 注册总数 39（7 个既有计数锁已同步；此处交叉复核；forge-audit 新增 DdSkillRegistryAudit 38→39）
            Assert.Equal(39, CountOf(coop, "ZRoutedRpc.instance.Register"));
        }

        // ==========================================================================================
        // ② 退世界清场
        // ==========================================================================================

        [Fact]
        public void Lock02_ResetOnExitWorld_ClearsBothNewRuntimes()
        {
            string coop = ReadStripped(CoopFile);
            string reset = SourceLockKit.ExtractMethodBody(coop, "public static void ResetOnExitWorld()");
            Assert.Contains("RemoteCastProjectileRuntime.ResetOnExitWorld();", reset);
            Assert.Contains("RemoteCastFxRuntime.ResetOnExitWorld();", reset);
            int area = reset.IndexOf("RemoteCastAreaRuntime.ResetOnExitWorld();", StringComparison.Ordinal);
            int proj = reset.IndexOf("RemoteCastProjectileRuntime.ResetOnExitWorld();", StringComparison.Ordinal);
            int fx = reset.IndexOf("RemoteCastFxRuntime.ResetOnExitWorld();", StringComparison.Ordinal);
            Assert.True(area > 0 && proj > area && fx > proj, "两条新清场必须追加在 RemoteCastAreaRuntime 清场之后");
            // Wave 3：两个新运行时清场也必须在（按 fx < orbit < meteor 追加，不改旧顺序）
            Assert.Contains("RemoteCastOrbitRuntime.ResetOnExitWorld();", reset);
            Assert.Contains("RemoteCastMeteorRuntime.ResetOnExitWorld();", reset);
            int orbit = reset.IndexOf("RemoteCastOrbitRuntime.ResetOnExitWorld();", StringComparison.Ordinal);
            int meteor = reset.IndexOf("RemoteCastMeteorRuntime.ResetOnExitWorld();", StringComparison.Ordinal);
            Assert.True(orbit > fx && meteor > orbit, "Wave 3 两条新清场必须追加在 RemoteCastFxRuntime 清场之后（fx < orbit < meteor）");
        }

        // ==========================================================================================
        // ③ 新文件零 catch（Gate b 红线）
        // ==========================================================================================

        [Theory]
        [InlineData(FxRuntimeFile)]
        [InlineData(ProjRuntimeFile)]
        [InlineData(VisualBuilderFile)]
        [InlineData(CodecFile)]
        [InlineData(LayoutRulesFile)]
        [InlineData("src/RemoteCastMeteorRuntime.cs")]
        [InlineData("src/RemoteCastOrbitRuntime.cs")]
        [InlineData("src/RemoteCastBossMeteorRuntime.cs")]
        public void Lock03_NewFiles_HaveZeroCatch(string file)
        {
            string code = ReadStripped(file);
            Assert.True(code.Length > 200, "文件过短，疑似读错：" + file);
            Assert.Equal(0, CountOf(code, "catch"));
        }

        // ==========================================================================================
        // ④ 远端纯表现负锁
        // ==========================================================================================

        [Theory]
        [InlineData(FxRuntimeFile)]
        [InlineData(ProjRuntimeFile)]
        [InlineData(VisualBuilderFile)]
        [InlineData("src/RemoteCastMeteorRuntime.cs")]
        [InlineData("src/RemoteCastOrbitRuntime.cs")]
        [InlineData("src/RemoteCastBossMeteorRuntime.cs")]
        public void Lock04_RemoteVisualFiles_ArePurePresentation(string file)
        {
            string code = ReadStripped(file);
            string[] forbidden =
            {
                "SkillPayloadExecutor", "CombatDamageApplier", "SkillHitScope", "DamageAt",
                "HitData", ".Damage(", "ApplyDashPayloads", "zdo.Set", "ZNetView",
                "Physics.SphereCast", "Character.GetAllCharacters",
            };
            for (int i = 0; i < forbidden.Length; i++)
            {
                Assert.DoesNotContain(forbidden[i], code);
            }
        }

        // ==========================================================================================
        // ⑤ 远端不读本机状态（Player.m_localPlayer / SoulState.Local）
        // ==========================================================================================

        [Fact]
        public void Lock05_RemoteRuntime_DoesNotReadLocalPlayerOrLocalSoul()
        {
            string fx = ReadStripped(FxRuntimeFile);
            string proj = ReadStripped(ProjRuntimeFile);
            string builder = ReadStripped(VisualBuilderFile);

            // RemoteCastFxRuntime 只允许两处：CanSend 守卫 1 处 + OnRpc 自收回环守卫 1 处
            Assert.Equal(2, CountOf(fx, "Player.m_localPlayer"));
            Assert.Equal(0, CountOf(fx, "SoulState.Local"));
            // 弹道运行时与视觉单源绝不读本机玩家 / 本机魂师
            Assert.Equal(0, CountOf(proj, "Player.m_localPlayer"));
            Assert.Equal(0, CountOf(proj, "SoulState.Local"));
            Assert.Equal(0, CountOf(builder, "Player.m_localPlayer"));
            Assert.Equal(0, CountOf(builder, "SoulState.Local"));
            // Wave 3：两个新运行时也不得读本机玩家 / 本机魂师（本机判定靠调用点）
            string meteor = ReadStripped("src/RemoteCastMeteorRuntime.cs");
            string orbit = ReadStripped("src/RemoteCastOrbitRuntime.cs");
            Assert.Equal(0, CountOf(meteor, "Player.m_localPlayer"));
            Assert.Equal(0, CountOf(meteor, "SoulState.Local"));
            Assert.Equal(0, CountOf(orbit, "Player.m_localPlayer"));
            Assert.Equal(0, CountOf(orbit, "SoulState.Local"));
            // Boss 真身视觉补充批：陨石雨远端运行时也不得读本机玩家 / 本机魂师
            string bossMeteor = ReadStripped("src/RemoteCastBossMeteorRuntime.cs");
            Assert.Equal(0, CountOf(bossMeteor, "Player.m_localPlayer"));
            Assert.Equal(0, CountOf(bossMeteor, "SoulState.Local"));
            // RemoteCastFxRuntime 仍恰 2 处（新增 SendMeteorDescent / SendBossMeteorStrike 不得引入字面量）
            Assert.Equal(2, CountOf(fx, "Player.m_localPlayer"));

            // 接收端剑造型 soulId 取视觉 ZDO 镜像（禁 payload.WuhunId）
            Assert.Contains("CoopSyncManager.ReadVisualZdo(caster).SoulId", fx);
            Assert.DoesNotContain("WuhunId", fx);
        }

        // ==========================================================================================
        // ⑥ 剑造型单向可视化（CreateSwordVisual soulId 重载 + FallbackWeaponPrefab(soulId)）
        // ==========================================================================================

        [Fact]
        public void Lock06_CreateSwordVisual_SoulIdOverload_And_LocalCallSitesKept()
        {
            string proj = ReadStripped(ProjectilesFile);
            Assert.Contains("internal static GameObject CreateSwordVisual(", proj);
            Assert.Contains("string soulId, bool allowLocalHeldWeapon)", proj);
            Assert.Contains("private static GameObject FallbackWeaponPrefab(string soulId)", proj);
            Assert.Contains("FallbackWeaponPrefab(soulId)", proj);

            // 本地两处调用点仍在（4 参 / 3 参旧签名 → 转发新重载 allowLocalHeldWeapon:true，逐位旧行为）
            string swords = SourceLockKit.ExtractBracedBlockAfter(proj, "public class DdChargedSwords : DdChannelBase", "DdChargedSwords 类体");
            string spawnOne = SourceLockKit.ExtractMethodBody(swords, "private void SpawnOne()");
            Assert.Contains("SkillProjectiles.CreateSwordVisual(null, col, _weaponScale, _weaponPrefab)", spawnOne);

            string orbit = ReadStripped(OrbitFile);
            string init = SourceLockKit.ExtractMethodBody(orbit, "public void Init(SkillExecutionContext ctx, int count)");
            Assert.Contains("SkillProjectiles.CreateSwordVisual(null, col)", init);

            // 远端走 allowLocalHeldWeapon:false（绝不克隆接收端手持武器）
            string builder = ReadStripped(VisualBuilderFile);
            Assert.Contains("spec.CasterSoulId ?? \"\", false);", builder);
            Assert.DoesNotContain("allowLocalHeldWeapon: true", builder);
        }

        // ==========================================================================================
        // ⑦ SpawnSingle 走视觉单源，不再内联造型代码
        // ==========================================================================================

        [Fact]
        public void Lock07_SpawnSingle_UsesVisualBuilder_And_HasNoInlineVisualCode()
        {
            string comp = ReadStripped(ComponentsFile);
            string single = SourceLockKit.ExtractMethodBody(comp, "private static bool SpawnSingle(");
            Assert.Contains("SkillProjectileVisualBuilder.BuildProjectileVisual(", single);
            Assert.DoesNotContain("ProcAssets.GetRangeWireMaterial(", single);
            Assert.DoesNotContain("GetOrCreateLanceTipMesh", single);
            Assert.DoesNotContain("GetOrCreateCrescentMesh", single);
            Assert.DoesNotContain("GetOrCreateDoubleCrescentMesh", single);
            Assert.DoesNotContain("AttachVanillaProjectileVisual", single);
            Assert.DoesNotContain("AttachVanillaWeaponVisual", single);

            // 单源文件里三条造型分支与材质/网格都在
            string builder = ReadStripped(VisualBuilderFile);
            Assert.Contains("ProcAssets.GetRangeWireMaterial(", builder);
            Assert.Contains("ProcAssets.GetOrCreateLanceTipMesh()", builder);
            Assert.Contains("SkillProjectiles.GetOrCreateCrescentMesh()", builder);
            Assert.Contains("SkillProjectiles.GetOrCreateDoubleCrescentMesh(", builder);
            Assert.Contains("SkillProjectiles.AttachVanillaProjectileVisual(", builder);
            Assert.Contains("SkillProjectiles.AttachVanillaWeaponVisual(", builder);
            Assert.Contains("SkillProjectiles.CreateSwordVisual(", builder);
            Assert.Contains("SkillProjectileExtras.ResolveWeaponScale(spec.WeaponScale)", builder);
        }

        // ==========================================================================================
        // ⑧ 发送点与循环顺序（循环之后才发）
        // ==========================================================================================

        [Fact]
        public void Lock08_SendPoints_ExistAndVolleySendIsAfterLoop()
        {
            string comp = ReadStripped(ComponentsFile);
            string volley = SourceLockKit.ExtractMethodBody(comp, "public static void SpawnVolley(SkillExecutionContext ctx, int countOverride = 0)");
            int loop = volley.IndexOf("for (int i = 0; i < count; i++)", StringComparison.Ordinal);
            int send = volley.IndexOf("RemoteCastFxRuntime.SendProjectileVolley(", StringComparison.Ordinal);
            Assert.True(loop > 0 && send > loop, "SpawnVolley 的发送必须在 for 循环之后（循环结束且 spawned==count 才发）");
            Assert.Contains("if (spawned == count)", volley);
            Assert.Contains("SkillVolleyLayoutRules.Layout(", volley);
            Assert.Contains("SkillVolleyLayoutRules.ResolveSpreadDeg(count)", volley);

            string launched = SourceLockKit.ExtractMethodBody(comp, "public static bool SpawnLaunched(");
            Assert.Contains("RemoteCastFxRuntime.SendProjectileVolley(", launched);
            Assert.Contains("bool spawned = SpawnSingle(", launched);

            string proj = ReadStripped(ProjectilesFile);
            string swords = SourceLockKit.ExtractBracedBlockAfter(proj, "public class DdChargedSwords : DdChannelBase", "DdChargedSwords 类体");
            string release = SourceLockKit.ExtractMethodBody(swords, "protected override void OnRelease()");
            int releaseLoop = release.IndexOf("for (int i = 0; i < swords.Count; i++)", StringComparison.Ordinal);
            int releaseSend = release.IndexOf("RemoteCastFxRuntime.SendProjectileVolley(", StringComparison.Ordinal);
            Assert.True(releaseLoop > 0 && releaseSend > releaseLoop, "聚剑齐放的发送必须在循环内、proj.Init 之后");
            Assert.Contains("VisualShape = ProjectileVisualShape.Sword", release);

            string orbit = ReadStripped(OrbitFile);
            string fire = SourceLockKit.ExtractMethodBody(orbit, "private void FireVolley()");
            int fireLoop = fire.IndexOf("for (int i = 0; i < _weapons.Count; i++)", StringComparison.Ordinal);
            int fireSend = fire.IndexOf("RemoteCastFxRuntime.SendProjectileVolley(", StringComparison.Ordinal);
            Assert.True(fireLoop > 0 && fireSend > fireLoop, "环绕齐射的发送必须在循环内");
            Assert.Contains("VisualShape = ProjectileVisualShape.Sword", fire);
        }

        [Fact]
        public void Lock08b_ReceiveDispatch_Kind1ToProjectileRuntime_Kind234Wired()
        {
            string fx = ReadStripped(FxRuntimeFile);
            Assert.Contains("RemoteCastProjectileRuntime.RegisterVolley(packet.Volley, casterSoulId);", fx);
            Assert.Contains("PlayChainHop(packet.ChainHop, casterSoulId);", fx);
            Assert.Contains("PlayEventFx(packet.EventFx, casterSoulId);", fx);
            Assert.Contains("PlayDashTrail(packet.DashTrail, casterSoulId);", fx);
            // Wave 3：kind 5 分派已接线（kind 6 OrbitBlades 仍保留、零新包方案不走事件包）
            Assert.Contains("SkillFxEventKind.MeteorDescent", fx);
            Assert.Contains("RemoteCastMeteorRuntime.Register(packet.MeteorDescent, caster)", fx);
            Assert.Contains("if (!SkillFxEventKind.IsKnown(kind))", fx);
            Assert.Contains("SkillFxEventCodec.TryParse(kind, payload, out packet, out error)", fx);
            // kind 2/3/4 不再是空占位：分派体必有真实重建调用（批 D/E 接线）
            Assert.Contains("SoulSkillFx.SpawnChainArc(", SourceLockKit.ExtractMethodBody(fx, "private static void PlayChainHop("));
            Assert.Contains("\"fx_crit\"", SourceLockKit.ExtractMethodBody(fx, "private static void PlayDashTrail("));
            Assert.Contains("PlayEventFxImmediate(", SourceLockKit.ExtractMethodBody(fx, "private static void PlayEventFx("));

            string proj = ReadStripped(ProjRuntimeFile);
            Assert.Contains("public static bool RegisterVolley(SkillFxProjectileVolley v, string casterSoulId)", proj);
            Assert.Contains("public static void ResetOnExitWorld()", proj);
            Assert.Contains("public static int LiveCount", proj);
            Assert.Contains("SkillFxEventLimits.MaxLiveRemoteProjectiles", proj);
            Assert.Contains("CrescentFlightRules.Advance(", proj);
            Assert.Contains("SkillVolleyLayoutRules.Layout(", proj);
            Assert.Contains("SkillVolleyLayoutRules.RotateAroundUp(", proj);
            // 飞剑朝向：FromToRotation(up→dir)（与 DdSwordProjectile.Init 同式）
            Assert.Contains("Quaternion.FromToRotation(Vector3.up, dir)", proj);
            // 材质回收
            Assert.Contains("DestroyClonedMaterials", proj);
            Assert.Contains("Destroy(_mat)", proj);
        }

        // ==========================================================================================
        // ⑨ 发送守卫存在性
        // ==========================================================================================

        [Fact]
        public void Lock09_CanSend_GuardShape_MatchesCastVisualEx()
        {
            string fx = ReadStripped(FxRuntimeFile);
            string canSend = SourceLockKit.ExtractMethodBody(fx, "public static bool CanSend(Player caster)");
            Assert.Contains("caster == null || caster != Player.m_localPlayer", canSend);
            Assert.Contains("ZRoutedRpc.instance == null || ZNet.instance == null", canSend);
            Assert.Contains("ZNet.instance.GetPeerConnections() <= 0", canSend);
            Assert.Contains("caster.GetZDOID().IsNone()", canSend);
            Assert.DoesNotContain("catch", canSend);

            // 预算闸单源常量 + 超限只记一次 Debug
            Assert.Contains("SkillFxEventLimits.MaxPacketsPerSecondPerSender", fx);
            Assert.Contains("LogDebug(", fx);
            // 发送口用 Everybody 广播（与既有全部 Cast 广播一致）
            Assert.Contains("ZRoutedRpc.instance.InvokeRoutedRPC(ZRoutedRpc.Everybody, CoopSyncManager.RpcSkillFxEvent, pkg);", fx);
            // ZPackage 两字段先例：先 Write(kind) 再 Write(payload)
            Assert.Contains("pkg.Write(kind);", fx);
            Assert.Contains("pkg.Write(payload);", fx);
            Assert.Contains("int kind = package.ReadInt();", fx);
            Assert.Contains("string payload = package.ReadString();", fx);
        }

        // ==========================================================================================
        // ⑩ Ex 载荷段数 34（规格同步 · 立体范围特效远端 33 → 34：追加第 34 段 Element）+ CoopSyncManager 新增薄壳零 catch
        // ==========================================================================================

        [Fact]
        public void Lock10_ExFieldCount34_And_CoopManagerNoNewCatch()
        {
            Assert.Equal(34, SkillCastVisualExCodec.FieldCount);
            string coop = ReadStripped(CoopFile);
            string shell = SourceLockKit.ExtractMethodBody(coop, "private static void RPC_SkillFxEvent(");
            Assert.Equal(0, CountOf(shell, "catch"));
            // 配置迁移版本实读当前值兜底钉住，防顺手 bump（2026-12-22 v12 批已按计划升到 12）
            Assert.Equal(12, ConfigDefaultMigrationRules.CurrentDefaultsVersion);
        }

        // ==========================================================================================
        // ⑪ 无新 ZDO 键（新文件不写 ZDO）
        // ==========================================================================================

        [Theory]
        [InlineData(FxRuntimeFile)]
        [InlineData(ProjRuntimeFile)]
        [InlineData(VisualBuilderFile)]
        [InlineData(CodecFile)]
        [InlineData(LayoutRulesFile)]
        [InlineData("src/RemoteCastMeteorRuntime.cs")]
        [InlineData("src/RemoteCastOrbitRuntime.cs")]
        [InlineData("src/RemoteCastBossMeteorRuntime.cs")]
        public void Lock11_NewFiles_DoNotWriteZdoKeys(string file)
        {
            string code = ReadStripped(file);
            Assert.DoesNotContain("zdo.Set", code);
            Assert.DoesNotContain(".GetFloat(", code);
            Assert.DoesNotContain("Set(\"dd_", code);
            Assert.DoesNotContain("GetZDOID", code.Replace("caster.GetZDOID().IsNone()", ""));
        }

        // ==========================================================================================
        // ⑫ 批 D · 链跳（两处共用一 helper；发送在本地视觉之后；远端两件重建）
        // ==========================================================================================

        [Fact]
        public void Lock12_ChainHop_SingleHelper_BothPathsSend_AndRemoteRebuild()
        {
            string comp = ReadStripped(ComponentsFile);
            // 一 helper 两调用（3 次出现 = 1 定义 + 2 调用）；SpawnChainArc 在组件文件只允许 1 处（helper 内，禁两份）
            Assert.Equal(3, CountOf(comp, "PlayChainHopVisual("));
            Assert.Equal(1, CountOf(comp, "SoulSkillFx.SpawnChainArc("));
            Assert.Equal(1, CountOf(comp, "SkillSystem.SpawnVfx(\"fx_chainlightning_spread\", fromPos)"));
            Assert.Equal(1, CountOf(comp, "RemoteCastFxRuntime.SendChainHop("));

            string helper = SourceLockKit.ExtractMethodBody(comp, "private static void PlayChainHopVisual(");
            int arc = helper.IndexOf("SoulSkillFx.SpawnChainArc(", StringComparison.Ordinal);
            int send = helper.IndexOf("RemoteCastFxRuntime.SendChainHop(", StringComparison.Ordinal);
            Assert.True(arc > 0 && send > arc, "链跳发送必须在本地两件视觉之后（失败/早退不发）");
            Assert.Contains("0.35f", helper);
            Assert.DoesNotContain("catch", helper);

            string immediate = SourceLockKit.ExtractMethodBody(comp, "private static void ExecuteAllImmediate(");
            Assert.Contains("PlayChainHopVisual(ctx, lastPos, nextPos, col);", immediate);
            Assert.DoesNotContain("SoulSkillFx.SpawnChainArc(", immediate);
            string fireHop = SourceLockKit.ExtractMethodBody(comp, "private void FireHop()");
            Assert.Contains("PlayChainHopVisual(_ctx, _lastPos, targetPos,", fireHop);
            Assert.DoesNotContain("SoulSkillFx.SpawnChainArc(", fireHop);

            string fx = ReadStripped(FxRuntimeFile);
            Assert.Contains("public static void SendChainHop(Player caster, string skillId, Vector3 from, Vector3 to, float duration, Color color)", fx);
            Assert.Contains("SkillFxEventCodec.SerializeChainHop(hop)", fx);
            string play = SourceLockKit.ExtractMethodBody(fx, "private static void PlayChainHop(");
            Assert.Contains("\"fx_chainlightning_spread\"", play);
            Assert.Contains("SoulSkillFx.SpawnChainArc(", play);
            Assert.Contains("hop.Duration", play);
            Assert.Contains("hop.SkillId", play);
            Assert.DoesNotContain("catch", play);
        }

        // ==========================================================================================
        // ⑬ 批 D · 位移首尾（两个 dash 宿主 + TraversalRuntime 四处；终点时刻一包）
        // ==========================================================================================

        [Fact]
        public void Lock13_DashTrail_SentFromDashHostsAndTraversal_AndRemoteRebuild()
        {
            string comp = ReadStripped(ComponentsFile);
            Assert.Equal(2, CountOf(comp, "RemoteCastFxRuntime.SendDashTrail("));

            int sweepStart = comp.IndexOf("public static class SkillDashSweep", StringComparison.Ordinal);
            Assert.True(sweepStart > 0, "找不到 SkillDashSweep");
            string sweepExec = SourceLockKit.ExtractMethodBody(comp, "public static void Execute(SkillExecutionContext ctx)", sweepStart);
            int sweepFx = sweepExec.IndexOf("\"fx_crit\"", StringComparison.Ordinal);
            int sweepSend = sweepExec.IndexOf("RemoteCastFxRuntime.SendDashTrail(", StringComparison.Ordinal);
            Assert.True(sweepFx > 0 && sweepSend > sweepFx, "瞬发 dash 的发送必须在本地 fx 之后、applyBodyMove 块内");
            int sweepGate = sweepExec.IndexOf("if (applyBodyMove)", StringComparison.Ordinal);
            Assert.True(sweepGate > 0 && sweepSend > sweepGate, "瞬发 dash 的发送必须在 applyBodyMove 门内（试放抑制态不发）");

            int dashStart = comp.IndexOf("public sealed class DdPrimitiveDash", StringComparison.Ordinal);
            Assert.True(dashStart > 0, "找不到 DdPrimitiveDash");
            string finish = SourceLockKit.ExtractMethodBody(comp, "private void Finish()", dashStart);
            Assert.Contains("RemoteCastFxRuntime.SendDashTrail(", finish);
            int finishFx = finish.IndexOf("\"fx_crit\"", StringComparison.Ordinal);
            int finishSend = finish.IndexOf("RemoteCastFxRuntime.SendDashTrail(", StringComparison.Ordinal);
            Assert.True(finishFx > 0 && finishSend > finishFx, "逐帧 dash 在 Finish 发一包（终点时刻）且在 fx_crit 之后");
            Assert.Contains("_startPos + Vector3.up * 1f", finish);
            // Init 不发（避免拆两包 + 终点未知）
            string dashInit = SourceLockKit.ExtractMethodBody(comp, "public void Init(SkillExecutionContext ctx, Vector3 dir, float maxDist, float speed)");
            Assert.DoesNotContain("SendDashTrail", dashInit);

            string trav = ReadStripped("src/TraversalRuntime.cs");
            Assert.Equal(4, CountOf(trav, "RemoteCastFxRuntime.SendDashTrail("));
            string dashFx = SourceLockKit.ExtractMethodBody(trav, "private static bool ExecuteShadowDash(SkillExecutionContext ctx)");
            Assert.Contains("RemoteCastFxRuntime.SendDashTrail(", dashFx);
            string sprintFx = SourceLockKit.ExtractMethodBody(trav, "private static bool ExecuteSpiderSprint(SkillExecutionContext ctx)");
            Assert.Contains("RemoteCastFxRuntime.SendDashTrail(", sprintFx);
            string chargeFx = SourceLockKit.ExtractMethodBody(trav, "private static bool ExecuteCharge(SkillExecutionContext ctx)");
            Assert.Contains("RemoteCastFxRuntime.SendDashTrail(", chargeFx);
            Assert.Contains("private static string FxSkillId(SkillExecutionContext ctx)", trav);

            string fx = ReadStripped(FxRuntimeFile);
            Assert.Contains("public static void SendDashTrail(Player caster, string skillId, Vector3 from, Vector3 to)", fx);
            Assert.Contains("SkillFxEventCodec.SerializeDashTrail(trail)", fx);
            string play = SourceLockKit.ExtractMethodBody(fx, "private static void PlayDashTrail(");
            Assert.Contains("\"fx_backstab\"", play);
            Assert.Contains("\"fx_crit\"", play);
            int fromAt = play.IndexOf("ToVec(trail.From)", StringComparison.Ordinal);
            int toAt = play.IndexOf("ToVec(trail.To)", StringComparison.Ordinal);
            Assert.True(fromAt > 0 && toAt > fromAt, "起点 fx_backstab 先播、终点 fx_crit 后播");
            Assert.DoesNotContain("catch", play);
        }

        // ==========================================================================================
        // ⑭ 批 E · EventFx 远端重建（Core 配方单源 + DdDelayedFx 延迟 + 退世界清场）
        // ==========================================================================================

        [Fact]
        public void Lock14_PlayEventFx_UsesCoreRecipeTable_AndDelayedFxIsTrackedAndCleared()
        {
            string fx = ReadStripped(FxRuntimeFile);

            // 立即播放走 Core 配方单源，源码里不得硬编码 1..9 任何一条的 prefab 名（禁双份配方表）
            string immediate = SourceLockKit.ExtractMethodBody(fx, "internal static void PlayEventFxImmediate(");
            Assert.Contains("SkillFxEventRules.RecipeOf(e.FxKind)", immediate);
            Assert.Contains("recipe.HasPrefab", immediate);
            Assert.Contains("recipe.HasRing", immediate);
            Assert.Contains("recipe.PrefabAtPosB", immediate);
            Assert.Contains("recipe.RingAtPosB", immediate);
            Assert.Contains("DdNovaRing.Spawn(", immediate);
            Assert.Contains("SkillSystem.SpawnVfxScaled(recipe.PrefabName", immediate);
            Assert.Contains("e.SkillId", immediate);
            Assert.DoesNotContain("\"fx_crit\"", immediate);
            Assert.DoesNotContain("\"vfx_HitSparks\"", immediate);
            Assert.DoesNotContain("\"fx_dynamite_explosion\"", immediate);
            Assert.DoesNotContain("\"fx_backstab\"", immediate);
            Assert.DoesNotContain("catch", immediate);

            // Core 配方表必须对 1..9 全覆盖（与源码锁双保险）
            for (int k = SkillFxEventFxKind.Min; k <= SkillFxEventFxKind.Max; k++)
            {
                SkillFxEventRecipe r = SkillFxEventRules.RecipeOf(k);
                Assert.True(r != null && (r.HasPrefab || r.HasRing), "fxKind " + k + " 的 Core 配方缺失");
            }

            // delay > 0 ⇒ 交 DdDelayedFx；= 0 ⇒ 立即
            string play = SourceLockKit.ExtractMethodBody(fx, "private static void PlayEventFx(");
            int delayBranch = play.IndexOf("if (fx.DelaySeconds > 0f)", StringComparison.Ordinal);
            int delayedHost = play.IndexOf("AddComponent<DdDelayedFx>()", StringComparison.Ordinal);
            int immediateCall = play.LastIndexOf("PlayEventFxImmediate(fx);", StringComparison.Ordinal);
            Assert.True(delayBranch > 0 && delayedHost > delayBranch && immediateCall > delayedHost,
                "delay>0 必须走 DdDelayedFx；否则立即走 PlayEventFxImmediate");
            Assert.Contains("public sealed class DdDelayedFx : MonoBehaviour", fx);
            string delayedUpdate = SourceLockKit.ExtractMethodBody(fx, "void Update()");
            Assert.Contains("RemoteCastFxRuntime.PlayEventFxImmediate(_event)", delayedUpdate);
            Assert.Contains("ZNetScene.instance == null", delayedUpdate);
            Assert.Contains("Destroy(gameObject)", delayedUpdate);

            // 退世界清场：延迟宿主必须销毁并清表
            string reset = SourceLockKit.ExtractMethodBody(fx, "public static void ResetOnExitWorld()");
            Assert.Contains("s_delayed", reset);
            Assert.Contains("s_delayed.Clear();", reset);
            Assert.Contains("UnityEngine.Object.Destroy(d.gameObject)", reset);

            // 发送 helper（两个）存在且夹在闭集校验之后
            Assert.Contains("public static void SendPointFx(Player caster, string skillId, int fxKind, Vector3 pos)", fx);
            Assert.Contains("public static void SendEventFx(Player caster, string skillId, int fxKind, Vector3 posA, Vector3 posB,", fx);
            Assert.Contains("SkillFxEventCodec.SerializeEventFx(fx)", fx);
        }

        // ==========================================================================================
        // ⑮ 批 E · 事件发送点（P0/P1/P2 全部接点 + 顺序 + OverloadBurst delay 常量单源）
        // ==========================================================================================

        [Fact]
        public void Lock15_EventFxSendPoints_P0P1P2_AllWired_WithDelayConstantSingleSource()
        {
            string comp = ReadStripped(ComponentsFile);
            // 组件：4 个 SendEventFx（月牙命中 / 溅射环 / 陷阱爆炸 / 超载爆发）+ 1 个 SendPointFx（普通命中 FxCrit）
            Assert.Equal(4, CountOf(comp, "RemoteCastFxRuntime.SendEventFx("));
            Assert.Equal(1, CountOf(comp, "RemoteCastFxRuntime.SendPointFx("));

            string onHit = SourceLockKit.ExtractMethodBody(comp, "private void OnHitCharacter(Character target, Vector3 hitPos)");
            Assert.Contains("SkillFxEventFxKind.CrescentHit", onHit);
            Assert.Contains("SkillFxEventFxKind.FxCrit", onHit);
            int hitLocal = onHit.IndexOf("SkillSystem.SpawnVfx(_isCrescent", StringComparison.Ordinal);
            int hitSend = onHit.IndexOf("RemoteCastFxRuntime.SendEventFx(", StringComparison.Ordinal);
            Assert.True(hitLocal > 0 && hitSend > hitLocal, "命中事件发送必须在本地视觉之后");

            string splash = SourceLockKit.ExtractMethodBody(comp, "private void TriggerSplash(Vector3 center)");
            Assert.Contains("SkillFxEventFxKind.SplashRing", splash);
            int splashLocal = splash.IndexOf("DdNovaRing.Spawn(", StringComparison.Ordinal);
            int splashSend = splash.IndexOf("RemoteCastFxRuntime.SendEventFx(", StringComparison.Ordinal);
            Assert.True(splashLocal > 0 && splashSend > splashLocal, "溅射环发送必须在本地环之后");

            string trapFx = SourceLockKit.ExtractMethodBody(comp, "private void PlayTrapExplosionFx()");
            Assert.Contains("SkillFxEventFxKind.TrapExplosion", trapFx);
            int trapLocal = trapFx.IndexOf("DdNovaRing.Spawn(", StringComparison.Ordinal);
            int trapSend = trapFx.IndexOf("RemoteCastFxRuntime.SendEventFx(", StringComparison.Ordinal);
            Assert.True(trapLocal > 0 && trapSend > trapLocal, "陷阱爆炸发送必须在本地环之后");

            // 规格 B.13：OverloadBurst 的 delay 取自 ZoneCircleRules.OverloadBurstChargeSeconds（禁字面量 0.28）
            string overload = SourceLockKit.ExtractMethodBody(comp, "private void BeginOverloadAndDestroy()");
            Assert.Contains("SkillFxEventFxKind.OverloadBurst", overload);
            Assert.Contains("ZoneCircleRules.OverloadBurstChargeSeconds", overload);
            Assert.DoesNotContain("0.28", overload);
            Assert.Contains("if (_circle != null) _circle.BeginOverloadBurst(_shockColor);", overload);
            Assert.Contains("else PlayTrapExplosionFx();", overload);

            // 引导脉冲（P1）
            string chan = ReadStripped("src/DdPrimitiveChannel.cs");
            Assert.Equal(1, CountOf(chan, "RemoteCastFxRuntime.SendPointFx("));
            Assert.Contains("SkillFxEventFxKind.FxCrit", chan);

            // Traversal：3 个 SendEventFx（破土 / 砸震 / 跳跃落地环）+ 6 个 SendPointFx（5 起点 FxBackstab + 落地 FxCrit）
            string trav = ReadStripped("src/TraversalRuntime.cs");
            Assert.Equal(3, CountOf(trav, "RemoteCastFxRuntime.SendEventFx("));
            Assert.Equal(6, CountOf(trav, "RemoteCastFxRuntime.SendPointFx("));
            string breakout = SourceLockKit.ExtractMethodBody(trav, "internal static void ExecuteBurrowBreakout(");
            Assert.Contains("SkillFxEventFxKind.TrapExplosion", breakout);
            string slam = SourceLockKit.ExtractMethodBody(trav, "internal static void ApplySkyDiveLandingSlam(");
            Assert.Contains("SkillFxEventFxKind.TrapExplosion", slam);
            string jumpLand = SourceLockKit.ExtractMethodBody(trav, "internal static void ApplyJumpLanding(");
            Assert.Contains("SkillFxEventFxKind.ElementRing", jumpLand);
            Assert.Contains("SkillFxEventFxKind.FxCrit", jumpLand);
            // 跳跃落地的环发送在抑制门之外、fx_crit 发送在门内（口径单源不反转）
            int landGate = jumpLand.IndexOf("ShouldTouchLocalBody", StringComparison.Ordinal);
            int ringSend = jumpLand.IndexOf("SkillFxEventFxKind.ElementRing", StringComparison.Ordinal);
            int critSend = jumpLand.IndexOf("SkillFxEventFxKind.FxCrit", StringComparison.Ordinal);
            Assert.True(ringSend > 0 && ringSend < landGate, "落地环的远端事件必须在抑制门外");
            Assert.True(critSend > landGate, "落地 fx_crit 的远端事件必须在抑制门内");

            // legacy 路径（SkillProjectiles）：2 个 SendPointFx（旋风脉冲 fx_crit / 飞剑命中）+ 3 个 SendEventFx（旋风两环 / 月牙命中）
            string proj = ReadStripped(ProjectilesFile);
            Assert.Equal(2, CountOf(proj, "RemoteCastFxRuntime.SendPointFx("));
            Assert.Equal(3, CountOf(proj, "RemoteCastFxRuntime.SendEventFx("));
            string crescentHit = SourceLockKit.ExtractMethodBody(proj, "private void HitSnapshot(Character target)");
            Assert.Contains("SkillFxEventFxKind.CrescentHit", crescentHit);
            string sword = SourceLockKit.ExtractBracedBlockAfter(proj, "public class DdSwordProjectile : MonoBehaviour", "DdSwordProjectile 类体");
            string swordUpdate = SourceLockKit.ExtractMethodBody(sword, "void Update()");
            Assert.Contains("SkillFxEventFxKind.FxCrit", swordUpdate);

            // 通用反馈（SkillPayloadExecutor）：召唤物落点火花 + executing 爆炸
            string payload = ReadStripped("src/SkillPayloadExecutor.cs");
            Assert.Equal(2, CountOf(payload, "RemoteCastFxRuntime.SendPointFx("));
            Assert.Contains("SkillFxEventFxKind.FxHitSparks", payload);
            Assert.Contains("SkillFxEventFxKind.FxDynamite", payload);
        }

        // ==========================================================================================
        // 辅助
        // ==========================================================================================

        private static int CountOf(string text, string needle)
        {
            int count = 0;
            int at = 0;
            while (at <= text.Length)
            {
                int hit = text.IndexOf(needle, at, StringComparison.Ordinal);
                if (hit < 0) break;
                count++;
                at = hit + needle.Length;
            }
            return count;
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static string ReadStripped(string relative)
        {
            string path = Path.Combine(RepoRoot(), relative.Replace('/', Path.DirectorySeparatorChar));
            string raw = File.ReadAllText(path, Encoding.UTF8).Replace("\r\n", "\n");
            return SourceLockKit.StripComments(raw);
        }
    }
}
