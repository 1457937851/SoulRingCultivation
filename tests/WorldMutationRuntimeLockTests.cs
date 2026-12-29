using System;
using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace DouluoDalu.Tests
{
    // B5（mp-world-store spec §4.1~§4.5 / §7.5.7）：权威写协议宿主源码锁 + 接线锁。
    public sealed class WorldMutationRuntimeLockTests
    {
        private const string RuntimeFile = "WorldMutationRuntime.cs";
        private const string RulesFile = "WorldMutationProtocolRules.cs";

        [Fact]
        public void NewFiles_ZeroCatch_NoTaskThreadAsync_NotInCatchBaseline()
        {
            string rt = Stripped("src", RuntimeFile);
            string rules = Stripped("src", "Core", RulesFile);
            Assert.Empty(Regex.Matches(rt, @"\bcatch\b"));
            Assert.Empty(Regex.Matches(rules, @"\bcatch\b"));
            foreach (string code in new[] { rt, rules })
            {
                Assert.Equal(0, CountOf(code, "Task.Run"));
                Assert.Equal(0, CountOf(code, "Thread"));
                Assert.Equal(0, CountOf(code, "async"));
                Assert.Equal(0, CountOf(code, "System.Threading"));
            }
            string baseline = ReadSource("dev", "baselines", "catch_baseline.json");
            Assert.DoesNotContain("WorldMutationRuntime.cs", baseline);
            Assert.DoesNotContain("WorldMutationProtocolRules.cs", baseline);
        }

        [Fact]
        public void RpcRegistration_FourRpcs_TailAppend_Counts33And32()
        {
            string rt = Stripped("src", RuntimeFile);
            Assert.Contains("public const string RpcProfileRequest = \"DdWorldProfileRequest\";", rt);
            Assert.Contains("public const string RpcProfileSync = \"DdWorldProfileSync\";", rt);
            Assert.Contains("public const string RpcMutation = \"DdWorldMutation\";", rt);
            Assert.Contains("public const string RpcMutationAck = \"DdWorldMutationAck\";", rt);
            string coop = Stripped("src", "CoopSyncManager.cs");
            string ensure = SourceLockKit.ExtractMethodBody(coop, "public static void EnsureWorldRpcs()");
            int adminReg = ensure.IndexOf("Register<ZPackage>(AdminRemoteRuntime.RpcName, RPC_AdminRemoteOp)", StringComparison.Ordinal);
            int r1 = ensure.IndexOf("Register<ZPackage>(WorldMutationRuntime.RpcProfileRequest, RPC_WorldProfileRequest)", StringComparison.Ordinal);
            int r2 = ensure.IndexOf("Register<ZPackage>(WorldMutationRuntime.RpcProfileSync, RPC_WorldProfileSync)", StringComparison.Ordinal);
            int r3 = ensure.IndexOf("Register<ZPackage>(WorldMutationRuntime.RpcMutation, RPC_WorldMutation)", StringComparison.Ordinal);
            int r4 = ensure.IndexOf("Register<ZPackage>(WorldMutationRuntime.RpcMutationAck, RPC_WorldMutationAck)", StringComparison.Ordinal);
            int done = ensure.IndexOf("s_worldRpcsRegistered = true;", StringComparison.Ordinal);
            Assert.True(adminReg > 0 && r1 > adminReg && r2 > r1 && r3 > r2 && r4 > r3 && done > r4,
                "4 条新 RPC 必须追加在既有注册段末（AdminRemote 之后、置标志之前），不打乱既有行序");
            Assert.Contains("WorldMutationRuntime.OnRpcProfileRequest(sender, package);", coop);
            Assert.Contains("WorldMutationRuntime.OnRpcProfileSync(sender, package);", coop);
            Assert.Contains("WorldMutationRuntime.OnRpcMutation(sender, package);", coop);
            Assert.Contains("WorldMutationRuntime.OnRpcMutationAck(sender, package);", coop);
            // 按预留口子同步（2026-12-19）：32→33 / 33→34 —— 新增 DdDamageNumberTint（伤害数字分色·多人全端同步，1.2.1 发布链统一 bump）。
            // 按预留口子同步（2026-12-20）：33→36 / 34→37 —— 新增 DdSlowEnemy / DdStunEnemy / DdStaggerEnemy（联机同步修复批 G-5/G-1，换包边界）。
            // 联机表现 C · Wave 2 新拍板：新增 DdSkillFxEvent（1 条 ZPackage RPC），注册数 37 → 38 / 泛型 36 → 37。
            Assert.Equal(38, CountOf(coop, "Register<"));
            Assert.Equal(39, CountOf(coop, "ZRoutedRpc.instance.Register"));
        }

        [Fact]
        public void Server_AdmissionOrder_PeerWiring_Recompute_NoClientResultTrusted()
        {
            string rt = Stripped("src", RuntimeFile);
            string body = SourceLockKit.ExtractMethodBody(rt, "public static void OnRpcMutation(long sender, ZPackage pkg)");
            Assert.Contains("ZNetPeer peer = ZNet.instance.GetPeer(sender);", body);
            Assert.Contains("if (peer == null) return;", body);
            Assert.Contains("WorldIdentityHost.ResolvePeer(peer)", body);
            Assert.Contains("if (!id.Resolved) return;", body);
            Assert.Contains("WorldIdentityHost.BindOrVerify(", body);
            Assert.Contains("WorldMutationAdmissionRules.Admit(gate)", body);
            int decode = body.IndexOf("SoulSaveCodec.Decode(entry.Data)", StringComparison.Ordinal);
            // [规格同步 · 2026-12-23 成长路线B2] Apply 由 5 参扩成 6 参（追传 entry.Growth，spec §2.4）；断言仍逐字 Contains。
            int apply = body.IndexOf("WorldMutationRules.Apply(data, entry.Food, entry.Growth, opCode, param, limits)", StringComparison.Ordinal);
            int encode = body.IndexOf("SoulSaveCodec.Encode(data, entry.Data,", StringComparison.Ordinal);
            int failBranch = body.IndexOf("if (!result.Ok)", StringComparison.Ordinal);
            Assert.True(decode > 0 && apply > decode && failBranch > apply && encode > failBranch,
                "服务器副本读→重算→先判失败→成功才回写；不信任客户端上报结果值");
            int dirty = body.IndexOf("WorldProfileStore.MarkProfileDirty(key);", StringComparison.Ordinal);
            int flush = body.IndexOf("WorldProfileRuntime.FlushForced();", StringComparison.Ordinal);
            Assert.True(dirty > encode && flush > dirty, "mutation 成功后标脏并接 FlushForced（管理员 mutation 成功路径）");
            Assert.Equal(2, CountOf(body, "pkg.ReadString()"));
            Assert.Equal(1, CountOf(body, "pkg.ReadInt();"));
            Assert.Equal(1, CountOf(body, "pkg.ReadLong();"));
            // [规格同步 · 2026-12-23 成长路线B2] 服务器侧 growth 子对象：缺省初始化 + 序列化进 ack（spec §2.4）。
            Assert.Contains("if (entry.Growth == null) entry.Growth = new Dictionary<string, string>(StringComparer.Ordinal);", body);
            Assert.Contains("string growthJson = WorldMutationWire.SerializeStringMap(entry.Growth);", body);
            Assert.Contains("SendMutationAck(sender, reqId, true, WorldMutationErrorCode.None, \"\", profileJson, foodJson, growthJson);", body);
            string gate = SourceLockKit.ExtractMethodBody(rt, "public static void OnRpcProfileRequest(long sender, ZPackage pkg)");
            Assert.Contains("WorldIdentityHost.ResolvePeer(peer)", gate);
            Assert.Contains("if (!id.Resolved) return;", gate);
            Assert.Contains("WorldIdentityHost.BindOrVerify(", gate);
            Assert.Contains("WorldMutationErrorCode.IdentityConflict", gate);
            Assert.Contains("ServerReadOnly() ? WorldMutationErrorCode.ProfileReadOnly : WorldMutationErrorCode.NotReady", gate);
            Assert.Contains("WorldProfileStore.FlushNow(nowUnix)", gate);
        }

        [Fact]
        public void Client_CommitHook_PendingTimeout_Rollback_P8a_VisibleNonModal()
        {
            string runtimeHost = Stripped("src", "WorldProfileRuntime.cs");
            string commit = SourceLockKit.ExtractMethodBody(runtimeHost, "public static void Commit(SoulState s)");
            Assert.Contains("WorldMutationRuntime.OnClientCommit(s);", commit);
            string tick = SourceLockKit.ExtractMethodBody(runtimeHost, "public static void Tick(SoulState localSoul)");
            Assert.Contains("WorldMutationRuntime.TickClient(localSoul, UnityEngine.Time.time);", tick);
            string rt = Stripped("src", RuntimeFile);
            Assert.Contains("s_pending.Expire(now, WorldMutationClientRules.TimeoutSeconds, s_expiredScratch)", rt);
            Assert.Contains("if (!s_pending.Complete(reqId, out entry)) return;", rt);
            Assert.Contains("WorldMutationClientRules.ShouldRollback(false)", rt);
            Assert.Contains("WorldProfileRuntime.MarkClientChannelReadOnly();", rt);
            Assert.Contains("DouluoPlugin.ShowMsg(prompt);", rt);
            Assert.DoesNotContain("UpgradeAlertModal", rt);
            Assert.DoesNotContain("UiModalStack", rt);
            Assert.DoesNotContain("MessageHud", rt);
            string sync = SourceLockKit.ExtractMethodBody(rt, "private static void ApplyProfileSyncOk(Dictionary<string, string> data, Dictionary<string, string> food, Dictionary<string, string> growth)");
            Assert.Contains("CopyInto(s_lastAuthoritative, data);", sync);
            Assert.Contains("ApplyAuthoritativeToLocal(s_lastAuthoritative, WorldMutationClientRules.ShouldPreserveRuntimeState(true));", sync);
            int applyAt = sync.IndexOf("ApplyAuthoritativeToLocal(s_lastAuthoritative, WorldMutationClientRules.ShouldPreserveRuntimeState(true));", StringComparison.Ordinal);
            int purgeAt = sync.IndexOf("PurgeClientCharacterSide();", StringComparison.Ordinal);
            Assert.True(applyAt > 0 && purgeAt > applyAt, "顺序锁（客机版）：权威值覆盖 SoulState 之后才清角色侧");
            string apply = SourceLockKit.ExtractMethodBody(rt, "private static void ApplyAuthoritativeToLocal(Dictionary<string, string> data, bool preserveRuntimeState)");
            Assert.Contains("SoulState.ApplyLoadResult(s, loadResult, persistCd);", apply);
            Assert.Contains("new Dictionary<string, string>(data, StringComparer.Ordinal)", apply);
            string purge = SourceLockKit.ExtractMethodBody(rt, "private static void PurgeClientCharacterSide()");
            Assert.Contains("LegacyCharacterPurgeRules.IsPurged(", purge);
            Assert.Contains("LegacyCharacterPurgeRules.Purge(", purge);
            Assert.Contains("LegacyCharacterPurgeRules.MarkPurged(", purge);
            Assert.Contains("WorldMutationRuntime.ResetOnExitWorld();",
                SourceLockKit.ExtractMethodBody(runtimeHost, "public static void ResetOnExitWorldState()"));
        }

        [Fact]
        public void Client_NotSynced_OnlyOptimistic_RequestsProfile_AndWeakReports()
        {
            string rt = Stripped("src", RuntimeFile);
            string commit = SourceLockKit.ExtractMethodBody(rt, "public static void OnClientCommit(SoulState s)");
            int syncGate = commit.IndexOf("if (!s_synced)", StringComparison.Ordinal);
            int derive = commit.IndexOf("WorldMutationDiffRules.DeriveIntents(before, after)", StringComparison.Ordinal);
            Assert.True(syncGate > 0 && derive > syncGate, "未收到 ProfileSync ok 前不推导/不发 mutation（仅乐观副本）");
            string tick = SourceLockKit.ExtractMethodBody(rt, "public static void TickClient(SoulState localSoul, float now)");
            Assert.Contains("if (!s_synced)", tick);
            Assert.Contains("SendProfileRequest(serverPeerId, now);", tick);
            Assert.Contains("SweepExpired(now);", tick);
            Assert.Contains("WeakReport(localSoul, serverPeerId, now);", tick);
            Assert.Contains("WorldMutationOps.OpSetSpirit", rt);
            Assert.Contains("WorldMutationOps.OpClearCooldowns", rt);
            Assert.Contains("WorldProfileStoreRules.FlushIntervalSeconds", rt);
            Assert.Contains("SendMutation(serverPeerId, WorldMutationOps.OpSetSpirit, p, true);", rt);
            Assert.Contains("SendMutation(serverPeerId, WorldMutationOps.OpClearCooldowns, new Dictionary<string, string>(StringComparer.Ordinal), true);", rt);
            string limits = SourceLockKit.ExtractMethodBody(rt, "private static WorldMutationLimits BuildServerLimits(SoulSaveData data)");
            Assert.Contains("limits.MaxSlots = SkillSlotRules.MaxSlots;", limits);
            Assert.Contains("limits.MaxLevel = SoulState.ConfiguredMaxLevel;", limits);
            Assert.Contains("limits.RingCaps = DouluoPlugin.RingCaps;", limits);
            Assert.Contains("limits.MaxSpirit =", limits);
            Assert.Contains("SkillRateLimitRules.Admit(ref window, Time.time,", rt);
            Assert.Contains("WorldMutationRateLimit.IsWeakOp(opCode)", rt);
            Assert.Contains("s_mutationWindows[sender] = window;", rt);
        }

        [Fact]
        public void WorldLibraryCollision_CanSubmitOverwrite_Gate_SkillIdTaken_RerollResend()
        {
            string reg = Stripped("src", "SkillRegistrySyncRuntime.cs");
            string submit = SourceLockKit.ExtractMethodBody(reg, "private static void HandleSubmitRequest(long sender, ZPackage pkg)");
            int gate = submit.IndexOf("SkillOwnerStampRules.CanSubmitOverwrite(", StringComparison.Ordinal);
            int stamp = submit.IndexOf("SkillOwnerStampRules.Resolve(", StringComparison.Ordinal);
            Assert.True(gate > 0 && stamp > gate, "防撞闸必须在盖章之前，且判据用 CanSubmitOverwrite（禁以 Resolve 做防撞）");
            Assert.Contains("WorldLibraryCollisionRules.CodeSkillIdTaken", submit);
            Assert.Contains("SendSubmitRejectedWithCode(sender, skillId, WorldLibraryCollisionRules.CodeSkillIdTaken, SkillOwnerStampRules.OtherOwnerRejectZh)", submit);
            string rejected = SourceLockKit.ExtractMethodBody(reg, "private static void HandleSubmitRejected(ZPackage pkg)");
            Assert.Contains("WorldLibraryCollisionRules.CodeSkillIdTaken", rejected);
            Assert.Contains("SkillForgeCopyAsCustom.MaxShortCodeRetries", rejected);
            Assert.Contains("WorldLibraryCollisionRules.TryReplaceShortCode(", rejected);
            Assert.Contains("TryResendSubmitDefinition(s_lastSubmitDef, serverPeerId)", rejected);
            string raw = SourceLockKit.ExtractMethodBody(reg, "private static void SendSubmitRejectedWithCode(long target, string skillId, string code, string reason)");
            Assert.Empty(Regex.Matches(raw, @"\bcatch\b"));
            string resend = SourceLockKit.ExtractMethodBody(reg, "private static bool TryResendSubmitDefinition(SkillDefV3 def, long serverPeerId)");
            Assert.Empty(Regex.Matches(resend, @"\bcatch\b"));
            string owner = ReadSource("src", "Core", "SkillOwnerStampRules.cs");
            Assert.Contains("if (exists) return existingOwnerId ?? \"\";", owner);
            Assert.Contains("if (!exists) return true;", owner);
            Assert.Contains("if (existing.Length == 0) return true;", owner);
        }

        [Fact]
        public void Client_ProfileSync_Chunks_AckOk_OverwritesAndResetsFailures()
        {
            string rt = Stripped("src", RuntimeFile);
            string sync = SourceLockKit.ExtractMethodBody(rt, "public static void OnRpcProfileSync(long sender, ZPackage pkg)");
            Assert.Contains("if (!IsServerPeerSender(sender)) return;", sync);
            Assert.Contains("WorldMutationWire.TryJoinChunks(chunks, out json)", sync);
            Assert.Contains("WorldMutationWire.TryParseStringMap(json, out data)", sync);
            Assert.Contains("ApplyProfileSyncOk(data, food, growth);", sync);
            string ack = SourceLockKit.ExtractMethodBody(rt, "public static void OnRpcMutationAck(long sender, ZPackage pkg)");
            Assert.Contains("if (!IsServerPeerSender(sender)) return;", ack);
            Assert.Contains("if (!s_pending.Complete(reqId, out entry)) return;", ack);
            Assert.Contains("s_consecutiveFailures = 0;", ack);
            Assert.Contains("ApplyAuthoritativeToLocal(s_lastAuthoritative, WorldMutationClientRules.ShouldPreserveRuntimeState(false));", ack);
            Assert.Contains("HandleStrongFailure(false, code, detail);", ack);
            Assert.Contains("if (entry.Weak)", ack);
            string failure = SourceLockKit.ExtractMethodBody(rt, "private static void HandleStrongFailure(bool timeout, WorldMutationErrorCode code, string errZh)");
            Assert.Contains("WorldMutationClientRules.TimeoutPromptZh", failure);
            Assert.Contains("WorldMutationClientRules.RejectPromptZh(errZh)", failure);
            Assert.Contains("WorldMutationClientRules.ReachesChannelReadOnly(s_consecutiveFailures)", failure);
            Assert.Contains("AdminAuditLog.Log(WorldMutationClientRules.AuditOpMutateReject", failure);
        }

        // ---------------- B5 返工 B：服务器含加成 cap＋XP 曲线注入源码锁 ----------------

        [Fact]
        public void ServerLimits_VariantB_CapBonusAndCurve_PreAddRingsTiming()
        {
            string rt = Stripped("src", RuntimeFile);
            string body = SourceLockKit.ExtractMethodBody(rt, "private static WorldMutationLimits BuildServerLimits(SoulSaveData data)");
            Assert.Contains("ArchetypeRules.ResistCapPct(", body);
            Assert.Contains("DouluoPlugin.CfgResCap", body);
            Assert.Contains("DouluoPlugin.CfgPhysiqueBonus", body);
            Assert.Contains("RingAffixCalculator.Compute(data.Rings, resCap).PhysiqueBonus", body);
            Assert.Contains("limits.CapBonusPct = cfgPhysique + ringPhysique;", body);
            Assert.Contains("DouluoPlugin.CfgXpCurveBase", body);
            Assert.Contains("DouluoPlugin.CfgXpCurvePow", body);
            Assert.Contains("limits.XpCurveBase =", body);
            Assert.Contains("limits.XpCurvePow =", body);
            // 2026-12-19 前期升级经验折扣：BuildServerLimits 必须把两新键折进 limits（房主权威重算与客机同源）。
            Assert.Contains("DouluoPlugin.CfgXpEarlyLevelThreshold", body);
            Assert.Contains("DouluoPlugin.CfgXpEarlyMult", body);
            Assert.Contains("limits.XpEarlyLevelThreshold =", body);
            Assert.Contains("limits.XpEarlyMult =", body);
            Assert.DoesNotContain("data.Rings.Add", body);
            Assert.DoesNotContain("RefreshAffixBonus", body);
            string on = SourceLockKit.ExtractMethodBody(rt, "public static void OnRpcMutation(long sender, ZPackage pkg)");
            int decode = on.IndexOf("SoulSaveData data = SoulSaveCodec.Decode(entry.Data);", StringComparison.Ordinal);
            int build = on.IndexOf("WorldMutationLimits limits = BuildServerLimits(data);", StringComparison.Ordinal);
            int apply = on.IndexOf("WorldMutationRules.Apply(data, entry.Food, entry.Growth, opCode, param, limits)", StringComparison.Ordinal);
            Assert.True(decode > 0 && build > decode && apply > build,
                "BuildServerLimits 必须在 Apply 之前、以加环前 data 快照调用（新环自身词缀不计入体质加成）");
            string rules = Stripped("src", "Core", "WorldMutationRules.cs");
            string absorb = SourceLockKit.ExtractMethodBody(rules, "private static WorldMutationResult ApplyAbsorbRing(SoulSaveData data, IDictionary<string, string> p,");
            Assert.Contains("cap = cap * (1f + limits.CapBonusPct);", absorb);
            // ⚠ 按新口径同步（不是放宽）：2026-12-19 前期升级经验折扣给三条调用末尾追加了
            // ", limits.XpEarlyLevelThreshold, limits.XpEarlyMult"，仍是逐字 Contains。
            Assert.Contains("SoulProgression.OverflowXp(year, cap, data.Level, limits.MaxLevel, limits.XpCurveBase, limits.XpCurvePow, limits.XpEarlyLevelThreshold, limits.XpEarlyMult)", absorb);
            Assert.Contains("SoulProgression.ApplyXp(limits.MaxLevel, occupied + 1, ref level, ref exp, null, limits.XpCurveBase, limits.XpCurvePow, limits.XpEarlyLevelThreshold, limits.XpEarlyMult)", absorb);
            string addExp = SourceLockKit.ExtractMethodBody(rules, "private static WorldMutationResult ApplyAddExp(SoulSaveData data, IDictionary<string, string> p, WorldMutationLimits limits)");
            Assert.Contains("SoulProgression.ApplyXp(limits.MaxLevel, data.RingsAbsorbed, ref level, ref exp, null, limits.XpCurveBase, limits.XpCurvePow, limits.XpEarlyLevelThreshold, limits.XpEarlyMult)", addExp);
            Assert.Contains("public float CapBonusPct = 0f;", rules);
            Assert.Contains("public float XpCurveBase = 320f;", rules);
            Assert.Contains("public float XpCurvePow = 0.90f;", rules);
        }

        // ---------------- B5 返工 A：强 ack/回滚保留本地弱权威运行态（Spirit/Cooldowns）源码锁 ----------------

        [Fact]
        public void VariantA_StrongAckAndRollback_PreserveLocalWeakState_ProfileSyncFullApply()
        {
            string rt = Stripped("src", RuntimeFile);
            string apply = SourceLockKit.ExtractMethodBody(rt, "private static void ApplyAuthoritativeToLocal(Dictionary<string, string> data, bool preserveRuntimeState)");
            int capture = apply.IndexOf("WorldMutationClientRules.CaptureRuntimeState(s.Spirit, s.Cooldowns)", StringComparison.Ordinal);
            int load = apply.IndexOf("SoulState.ApplyLoadResult(s, loadResult, persistCd);", StringComparison.Ordinal);
            int spiritRestore = apply.IndexOf("s.Spirit = runtimeSnapshot.Spirit;", StringComparison.Ordinal);
            int cdRestore = apply.IndexOf("s.Cooldowns = runtimeSnapshot.Cooldowns;", StringComparison.Ordinal);
            Assert.True(capture > 0 && load > capture && spiritRestore > load && cdRestore > spiritRestore,
                "返工 A：先在 ApplyLoadResult 之前捕获本地 Spirit/Cooldowns，之后才还原（成长字段照常由权威覆盖）");
            Assert.Contains("if (runtimeSnapshot != null)", apply);
            string sync = SourceLockKit.ExtractMethodBody(rt, "private static void ApplyProfileSyncOk(Dictionary<string, string> data, Dictionary<string, string> food, Dictionary<string, string> growth)");
            Assert.Contains("ApplyAuthoritativeToLocal(s_lastAuthoritative, WorldMutationClientRules.ShouldPreserveRuntimeState(true));", sync);
            Assert.DoesNotContain("ShouldPreserveRuntimeState(false)", sync);
            string ack = SourceLockKit.ExtractMethodBody(rt, "public static void OnRpcMutationAck(long sender, ZPackage pkg)");
            Assert.Contains("ApplyAuthoritativeToLocal(s_lastAuthoritative, WorldMutationClientRules.ShouldPreserveRuntimeState(false));", ack);
            string rollback = SourceLockKit.ExtractMethodBody(rt, "private static void RollbackToAuthoritative()");
            Assert.Contains("ApplyAuthoritativeToLocal(s_lastAuthoritative, WorldMutationClientRules.ShouldPreserveRuntimeState(false));", rollback);
            Assert.Equal(3, CountOf(rt, "ApplyAuthoritativeToLocal(s_lastAuthoritative"));
        }

        // ---------------- 工具 ----------------

        private static string Stripped(params string[] parts)
        {
            return SourceLockKit.StripComments(ReadSource(parts).Replace("\r\n", "\n"));
        }

        private static int CountOf(string text, string needle)
        {
            int count = 0, idx = 0;
            while (true)
            {
                int hit = text.IndexOf(needle, idx, StringComparison.Ordinal);
                if (hit < 0) return count;
                count++;
                idx = hit + needle.Length;
            }
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([System.Runtime.CompilerServices.CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
