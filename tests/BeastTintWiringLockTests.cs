using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// A05（兽武魂开武魂后装备/身体颜色变回去）宿主接线源码锁。
    /// tests 工程不引用插件程序集 ⇒ Unity 侧（MaterialPropertyBlock/VisEquipment）只能源码锁 + 端内验收。
    /// 重点负锁：本单改了 TickVisualMirror（S4 飞行位同一方法），必须钉住 S4 的 dd_vis_fly 接线一字未损。
    /// </summary>
    public sealed class BeastTintWiringLockTests
    {
        private const string TintFx = "src/BeastTintFx.cs";
        private const string Patches = "src/BeastTintPatches.cs";
        private const string Rules = "src/Core/BeastTintRules.cs";
        private const string BeastFormFile = "src/BeastForm.cs";
        private const string Coop = "src/CoopSyncManager.cs";
        private const string Codec = "src/Core/PlayerVisualZdoCodec.cs";
        private const string Flight = "src/TrueBodyFlight.cs";
        private const string AnimRules = "src/Core/BeastAnimRules.cs";
        private const string AnimDriver = "src/BeastTrueFormAnim.cs";

        [Fact]
        public void SourceLock_EnsureFor_OnlyFillsUntintedRenderer_WithEarlyExit()
        {
            string fx = ReadSource(TintFx);

            // EnsureFor：只补未染色（账本判定在前 + NeedsEnsureTint 跳过已染），绝不 ClearFor
            string ensure = SourceLockKit.ExtractMethodBody(fx, "public static int EnsureFor(Player player, Color color)");
            Assert.NotEmpty(ensure);
            Assert.DoesNotContain("ClearFor", ensure);
            Assert.Contains("bool alreadyTinted = ContainsRenderer(list, rr);", ensure);
            Assert.Contains("BeastTintRules.NeedsEnsureTint(alreadyTinted)", ensure);
            Assert.Contains("if (TryApplyRenderer(rr, color))", ensure);
            int needsAt = ensure.IndexOf("BeastTintRules.NeedsEnsureTint(", StringComparison.Ordinal);
            int applyAt = ensure.IndexOf("TryApplyRenderer(rr, color)", StringComparison.Ordinal);
            Assert.True(needsAt > 0 && applyAt > needsAt, "必须先判已染（NeedsEnsureTint）再 TryApplyRenderer");

            // DrainPendingFor：无事件标记/形态未激活立即早退，有标记才 EnsureFor
            string drain = SourceLockKit.ExtractMethodBody(fx, "public static int DrainPendingFor(Player player, bool tintModeActive)");
            Assert.NotEmpty(drain);
            Assert.Contains("bool hasPending = s_pendingEnsure.Contains(pid);", drain);
            Assert.Contains("BeastTintRules.ShouldDrainPending(hasPending, tintModeActive)", drain);
            Assert.Contains("return EnsureFor(player, color);", drain);
            int ruleAt = drain.IndexOf("BeastTintRules.ShouldDrainPending(", StringComparison.Ordinal);
            int ensureCallAt = drain.IndexOf("EnsureFor(player, color)", StringComparison.Ordinal);
            Assert.True(ruleAt > 0 && ensureCallAt > ruleAt, "早退判定必须排在 EnsureFor 扫描之前（无标记不做遍历）");
            Assert.DoesNotContain("GetComponentsInChildren", drain);

            // NotifyEquipmentChanged：钩子只记 O(1) 标记，不遍历、不写材质
            string notify = SourceLockKit.ExtractMethodBody(fx, "public static void NotifyEquipmentChanged(VisEquipment vis)");
            Assert.NotEmpty(notify);
            Assert.Contains("vis.GetComponentInParent<Player>()", notify);
            Assert.Contains("s_desiredTintByPlayer.ContainsKey(pid)", notify);
            Assert.Contains("s_pendingEnsure.Add(pid);", notify);
            Assert.DoesNotContain("GetComponentsInChildren", notify);
            Assert.DoesNotContain("TryApplyRenderer", notify);
            Assert.DoesNotContain("SetPropertyBlock", notify);
        }

        [Fact]
        public void SourceLock_LocalAndRemotePaths_BothCallEnsureForDrain()
        {
            // 本地路径：BeastForm.Tick 每帧 O(1) 查待补染标记（无标记早退）
            string tick = MethodBody(BeastFormFile, "public static void Tick(Player player, SoulState soul)");
            Assert.NotEmpty(tick);
            Assert.Contains("BeastTintFx.DrainPendingFor(player, BeastTintRules.IsTintModeActive(Active, TrueBodyScale > 1.0001f));", tick);

            // 远端路径：TickVisualMirror 远端分支 4Hz 消费同一标记
            string mirror = MethodBody(Coop, "public static void TickVisualMirror(Player localPlayer, SoulState localSoul)");
            Assert.NotEmpty(mirror);
            int remoteAt = mirror.IndexOf("if (p != localPlayer)", StringComparison.Ordinal);
            Assert.True(remoteAt > 0, "TickVisualMirror 远端分支锚点缺失");
            string remoteBranch = mirror.Substring(remoteAt);
            Assert.Contains("BeastTintFx.DrainPendingFor(p, BeastTintRules.IsTintModeActive(state.MorphMode >= 1, state.MorphMode >= 2));", remoteBranch);

            // 两条路径都汇入同一个 DrainPendingFor → EnsureFor（单源补染）
            string fx = ReadSource(TintFx);
            string drain = SourceLockKit.ExtractMethodBody(fx, "public static int DrainPendingFor(Player player, bool tintModeActive)");
            Assert.Contains("EnsureFor(player, color)", drain);
        }

        [Fact]
        public void SourceLock_NotEveryFrameUnconditionalRetint()
        {
            // 反「每帧无条件重染」：本地/远端拍子里不得直接调 ApplyFor/ClearFor/TryApplyRenderer/SetPropertyBlock
            string tick = MethodBody(BeastFormFile, "public static void Tick(Player player, SoulState soul)");
            Assert.DoesNotContain("ApplyFor(", tick);
            Assert.DoesNotContain("ClearFor(", tick);
            Assert.DoesNotContain("TryApplyRenderer(", tick);
            Assert.DoesNotContain("SetPropertyBlock", tick);

            string mirror = MethodBody(Coop, "public static void TickVisualMirror(Player localPlayer, SoulState localSoul)");
            Assert.DoesNotContain("BeastTintFx.ApplyFor(", mirror);
            Assert.DoesNotContain("BeastTintFx.ClearFor(", mirror);
            Assert.DoesNotContain("BeastTintFx.TryApplyRenderer(", mirror);
            Assert.DoesNotContain("SetPropertyBlock", mirror);
            Assert.Contains("BeastTintFx.DrainPendingFor(", mirror);
        }

        [Fact]
        public void SourceLock_EventHook_InstalledOnVisEquipmentAttach()
        {
            string patches = ReadSource(Patches);
            Assert.Contains("[HarmonyPatch(typeof(VisEquipment), \"AttachArmor\", new Type[] { typeof(int), typeof(int), typeof(int) })]", patches);
            Assert.Contains("[HarmonyPatch(typeof(VisEquipment), \"AttachItem\", new Type[] { typeof(int), typeof(int), typeof(Transform), typeof(bool), typeof(bool), typeof(int) })]", patches);
            Assert.Equal(2, CountOf(patches, "BeastTintFx.NotifyEquipmentChanged(__instance);"));
            Assert.DoesNotContain("catch", patches);
            Assert.DoesNotContain("ZRoutedRpc", patches);
            Assert.DoesNotContain("\"dd_", patches);
            // 钩子文件不得自行遍历/写材质（只打标记）
            Assert.DoesNotContain("GetComponentsInChildren", patches);
            Assert.DoesNotContain("SetPropertyBlock", patches);
        }

        [Fact]
        public void SourceLock_HairAndBeard_IncludedInTintScope_Q10Decision()
        {
            // Q10（2026-12-17 尘拍板＝染发）：旧「发须不染」口径作废，发须纳入染色 ——
            // ApplyFor / EnsureFor 都必须把发须 renderer 纳入补染账本，且不得再有任何发须排除分支。
            string fx = ReadSource(TintFx);
            Assert.Contains("m_hairItemInstance", fx);
            Assert.Contains("m_beardItemInstance", fx);
            Assert.DoesNotContain("IsHairOrBeardRenderer", fx);
            Assert.DoesNotContain("IsTintExcludedAccessory", fx);

            string apply = SourceLockKit.ExtractMethodBody(fx, "public static void ApplyFor(Player player, Color color)");
            string ensure = SourceLockKit.ExtractMethodBody(fx, "public static int EnsureFor(Player player, Color color)");
            Assert.Contains("AppendHairBeardRenderers(BeastMorph.GetVisEquipment(player), list, color, ref added);", apply);
            Assert.Contains("AppendHairBeardRenderers(BeastMorph.GetVisEquipment(player), list, color, ref added);", ensure);
            // 发须实例（可能不是 SkinnedMeshRenderer）按 Renderer 扫，未在账本才登记
            string append = SourceLockKit.ExtractMethodBody(fx, "private static void AppendRenderersUnder(Transform root, List<Renderer> list, Color color, ref int added)");
            Assert.Contains("GetComponentsInChildren<Renderer>(true)", append);
            Assert.Contains("BeastTintRules.NeedsEnsureTint(ContainsRenderer(list, rr))", append);
            Assert.Contains("if (TryApplyRenderer(rr, color))", append);
            Assert.Contains("list.Add(rr);", append);

            // 规则层不得再有发须排除 API
            string rules = ReadSource(Rules);
            Assert.DoesNotContain("IsTintExcludedAccessory", rules);
            Assert.Contains("public static bool ShouldApplyHairTint(bool hasActiveTint)", rules);

            // Q10 决策说明必须留在源码注释里（读原始文件：StripComments 会去掉注释）
            Assert.Contains("Q10", ReadRaw(TintFx));
            Assert.Contains("Q10", ReadRaw(Rules));
            Assert.Contains("Q10", ReadRaw(Patches));
        }

        [Fact]
        public void SourceLock_SetupHairRendererPatch_O1EarlyExit_AndRestoresOriginalHairColorOnExit()
        {
            // Q10 染发：原版 SetupHairRenderer 每帧用发色盖 MPB ⇒ 必须有 Postfix 在其原版写入之后补写兽色。
            string patches = ReadSource(Patches);
            Assert.Contains("[HarmonyPatch(typeof(VisEquipment), \"SetupHairRenderer\", new Type[] { typeof(Renderer), typeof(Color) })]", patches);
            Assert.Contains("BeastTintFx.OverlayHairTint(__instance, mr);", patches);
            Assert.Equal(1, CountOf(patches, "BeastTintFx.OverlayHairTint("));

            // Postfix 入口：先 O(1) 字典查表（该 VisEquipment 是否在染色态），未登记立即 return，
            // 排在 ApplyHairOverride/SetPropertyBlock 之前 ⇒ 非染色态的玩家原版发色分毫不动。
            string fx = ReadSource(TintFx);
            string overlay = SourceLockKit.ExtractMethodBody(fx, "public static void OverlayHairTint(VisEquipment vis, Renderer rr)");
            Assert.NotEmpty(overlay);
            Assert.Contains("bool hasActiveTint = s_visTintByInstance.TryGetValue(vis.GetInstanceID(), out color);", overlay);
            Assert.Contains("if (!BeastTintRules.ShouldApplyHairTint(hasActiveTint)) return;", overlay);
            Assert.Contains("ApplyHairOverride(rr, color);", overlay);
            int lookupAt = overlay.IndexOf("s_visTintByInstance.TryGetValue(", StringComparison.Ordinal);
            int ruleAt = overlay.IndexOf("BeastTintRules.ShouldApplyHairTint(", StringComparison.Ordinal);
            int writeAt = overlay.IndexOf("ApplyHairOverride(rr, color);", StringComparison.Ordinal);
            Assert.True(lookupAt > 0 && ruleAt > lookupAt && writeAt > ruleAt,
                "必须先 O(1) 查染色态并早退，之后才允许写 MPB");
            Assert.DoesNotContain("GetComponentsInChildren", overlay);
            Assert.DoesNotContain("SetPropertyBlock", overlay);

            // 每帧覆盖复用静态 MPB 零分配、不调日志（TryApplyRenderer 带 new + LogUnsupportedShaderOnce，不得在这里用）
            string hairApply = SourceLockKit.ExtractMethodBody(fx, "private static void ApplyHairOverride(Renderer rr, Color color)");
            Assert.NotEmpty(hairApply);
            Assert.Contains("s_hairOverlayMpb.Clear();", hairApply);
            Assert.Contains("rr.SetPropertyBlock(s_hairOverlayMpb);", hairApply);
            Assert.DoesNotContain("new MaterialPropertyBlock", hairApply);
            Assert.DoesNotContain("LogUnsupportedShaderOnce", hairApply);
            Assert.Contains("shared.HasProperty(IdSkinColor)", hairApply);
            Assert.Contains("shared.HasProperty(IdColor)", hairApply);

            // 染色态登记/摘登记：ApplyFor/EnsureFor 登记 VisEquipment → 期望色；退出 ClearForId 摘登记并清发须 MPB
            Assert.Contains("s_visTintByInstance[visId] = color;", fx);
            string clear = SourceLockKit.ExtractMethodBody(fx, "public static void ClearForId(int pid)");
            Assert.Contains("s_visTintByInstance.Remove(visId);", clear);
            Assert.Contains("ClearHairBeardRenderers(vis);", clear);
            int unregAt = clear.IndexOf("s_visTintByInstance.Remove(visId);", StringComparison.Ordinal);
            int clearAt = clear.IndexOf("ClearHairBeardRenderers(vis);", StringComparison.Ordinal);
            int dropAt = clear.IndexOf("s_desiredTintByPlayer.Remove(pid);", StringComparison.Ordinal);
            Assert.True(unregAt > 0 && clearAt > unregAt && dropAt > clearAt,
                "退出时必须先摘 VisEquipment 染色登记、再清发须 MPB、最后清期望色");
            string clearHair = SourceLockKit.ExtractMethodBody(fx, "private static void ClearHairBeardRenderers(VisEquipment vis)");
            Assert.Contains("ReadHairBeardRoots(vis, out hair, out beard);", clearHair);
            string clearUnder = SourceLockKit.ExtractMethodBody(fx, "private static void ClearRenderersUnder(Transform root)");
            Assert.Contains("SetPropertyBlock(null)", clearUnder);

            string clearAll = SourceLockKit.ExtractMethodBody(fx, "public static void ClearAll()");
            Assert.Contains("s_visTintByInstance.Clear();", clearAll);
            Assert.Contains("s_visByPlayer.Clear();", clearAll);
            Assert.Contains("s_visIdByPlayer.Clear();", clearAll);
        }

        [Fact]
        public void SourceLock_S4FlightBits_Intact_AfterTintChanges()
        {
            // 本单改了 TickVisualMirror（S4 飞行位同一方法）⇒ 逐条钉住 S4 接线原样保留。
            string codec = ReadSource(Codec);
            Assert.Contains("public const string KeyFlying = \"dd_vis_fly\";", codec);
            Assert.Contains("public static bool EncodeFlying(bool isFlying, int morphMode)", codec);
            Assert.Contains("public static bool DecodeFlying(bool storedFlying, int morphMode)", codec);

            string coop = ReadSource(Coop);
            string mirror = SourceLockKit.ExtractMethodBody(coop, "public static void TickVisualMirror(Player localPlayer, SoulState localSoul)");
            int remoteAt = mirror.IndexOf("if (p != localPlayer)", StringComparison.Ordinal);
            int syncAt = remoteAt >= 0 ? mirror.IndexOf("BeastMorph.SyncRemoteVisual(p, state);", remoteAt, StringComparison.Ordinal) : -1;
            int feedAt = remoteAt >= 0 ? mirror.IndexOf("DdTrueFormAnimDriver.SetRemoteFlying(p, state.Flying);", remoteAt, StringComparison.Ordinal) : -1;
            int drainAt = remoteAt >= 0 ? mirror.IndexOf("BeastTintFx.DrainPendingFor(p,", remoteAt, StringComparison.Ordinal) : -1;
            Assert.True(remoteAt > 0 && syncAt > remoteAt && feedAt > syncAt, "S4：SetRemoteFlying 必须在远端分支内、紧跟 SyncRemoteVisual 之后");
            Assert.True(drainAt > feedAt, "A05 补染消费必须排在 S4 飞行位喂入之后（不得挤掉飞行位调用）");
            Assert.Equal(1, CountOf(mirror, "DdTrueFormAnimDriver.SetRemoteFlying(p, state.Flying);"));

            string writeLocal = SourceLockKit.ExtractMethodBody(coop, "private static void WriteLocalVisualZdo(Player player, SoulState soul)");
            Assert.Contains("PlayerVisualZdoCodec.EncodeFlying(player.m_flying, morph)", writeLocal);
            Assert.Contains("zdo.Set(PlayerVisualZdoCodec.KeyFlying, flying)", writeLocal);
            string notify = SourceLockKit.ExtractMethodBody(coop, "public static void WriteLocalFlyingVisual(Player player)");
            Assert.Contains("!nv.IsOwner()", notify);
            Assert.Contains("PlayerVisualZdoCodec.KeyFlying", notify);
            string read = SourceLockKit.ExtractMethodBody(coop, "public static PlayerVisualState ReadVisualZdo(Player player, SoulState fallbackLocalSoul = null)");
            Assert.Contains("zdo.GetBool(PlayerVisualZdoCodec.KeyFlying, false)", read);
            Assert.Contains("PlayerVisualZdoCodec.DecodeFlying(storedFlying, morphMode)", read);

            string flight = ReadSource(Flight);
            Assert.Contains("CoopSyncManager.WriteLocalFlyingVisual(player)", flight);
            Assert.Contains("public static bool ResolveFlying(bool isLocalSource, bool sourceFlying, bool hasRemoteState, bool remoteFlying)", ReadSource(AnimRules));
            Assert.Contains("public static bool SetRemoteFlying(Player source, bool flying)", ReadSource(AnimDriver));
        }

        [Fact]
        public void SourceLock_BeastTintChanges_AddNoCatchRpcOrZdoKey()
        {
            string[] files = new[] { TintFx, Patches, Rules };
            for (int i = 0; i < files.Length; i++)
            {
                string src = ReadSource(files[i]);
                Assert.DoesNotContain("catch", src);
                Assert.DoesNotContain("ZRoutedRpc", src);
                Assert.DoesNotContain("InvokeRoutedRPC", src);
                Assert.DoesNotContain("Register<", src);
            }
            // 新增文件不得引入任何 dd_ 字面量；BeastTintFx 既有 dd_trueform_ 真身克隆前缀属既有标识，不在此列。
            Assert.DoesNotContain("\"dd_", ReadSource(Patches));
            Assert.DoesNotContain("\"dd_", ReadSource(Rules));
            Assert.DoesNotContain("KeyFlying", ReadSource(TintFx));
            // Core 纯规则文件零 Unity / BepInEx 依赖（测试工程直接引用 Core）
            string rules = ReadSource(Rules);
            Assert.DoesNotContain("UnityEngine", rules);
            Assert.DoesNotContain("HarmonyLib", rules);
            Assert.DoesNotContain("MonoBehaviour", rules);
        }

        // ---------- helpers ----------

        private static int CountOf(string text, string needle)
        {
            int count = 0, at = 0;
            while (true)
            {
                int hit = text.IndexOf(needle, at, StringComparison.Ordinal);
                if (hit < 0) return count;
                count++;
                at = hit + needle.Length;
            }
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static string ReadRaw(string rel)
        {
            string path = Path.Combine(RepoRoot(), rel.Replace('/', Path.DirectorySeparatorChar));
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path)).Replace("\r\n", "\n");
        }

        private static string ReadSource(string rel)
        {
            return SourceLockKit.StripComments(ReadRaw(rel));
        }

        private static string MethodBody(string rel, string signature)
        {
            return SourceLockKit.ExtractMethodBody(ReadSource(rel), signature);
        }
    }
}
