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
            // [规格同步 · mp-fix-world-mutation-sync] 03 方案甲：DeriveIntents 改 3 参重载，第三参为本次实发经验额
            // （仍断言 derive > syncGate：未同步前不得推导/不发 mutation，不是放宽）。
            int derive = commit.IndexOf("WorldMutationDiffRules.DeriveIntents(before, after, s.ConsumePendingExpGrant())", StringComparison.Ordinal);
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
            // [规格同步 · mp-client-restrict-relax R1/R3] 计失败+审计随代码抽入 NoteChannelTimeout：
            // 字面不变（仍断言存在），只是改锚到新方法体（不是放宽）。
            string note = SourceLockKit.ExtractMethodBody(rt, "private static void NoteChannelTimeout(bool timeout, WorldMutationErrorCode code, string errZh)");
            Assert.Contains("WorldMutationClientRules.ReachesChannelReadOnly(s_consecutiveFailures)", note);
            Assert.Contains("AdminAuditLog.Log(WorldMutationClientRules.AuditOpMutateReject", note);
        }

        // ---------------- mp-client-restrict-relax（R1/R2/R3/R8/R10）：客机限制放宽批源码锁 ----------------

        [Fact]
        public void ClientRelax_Lock_NoQueueClearOnFailure_Resend_And_MemoIdempotency()
        {
            string rt = Stripped("src", RuntimeFile);
            // ① HandleStrongFailure 体内不得再清强队列（R2：只删 s_strongQueue.Clear()；自检块的清队列在 NoteChannelTimeout 体内）。
            string failure = SourceLockKit.ExtractMethodBody(rt, "private static void HandleStrongFailure(bool timeout, WorldMutationErrorCode code, string errZh)");
            Assert.DoesNotContain("s_strongQueue.Clear()", failure);
            Assert.Contains("WorldMutationClientRules.ShouldRollback(false)", failure);
            Assert.Contains("RollbackToAuthoritative();", failure);
            // ①b NoteChannelTimeout 体内：只计强超时 + 自检/只读判定都在这里（锚方法体，不是 HandleStrongFailure）。
            string note = SourceLockKit.ExtractMethodBody(rt, "private static void NoteChannelTimeout(bool timeout, WorldMutationErrorCode code, string errZh)");
            Assert.Contains("ShouldCountChannelFailure(false, timeout)", note);
            Assert.Contains("ReachesChannelReadOnly(s_consecutiveFailures)", note);
            Assert.Contains("AuditOpMutateReject", note);
            // ⑨ 自检触发点顺手复位在飞/挂起/队列/节流（审察注意点②）
            Assert.Contains("s_readOnlySelfCheckActive = true;", note);
            Assert.Contains("s_strongInFlight = false;", note);
            Assert.Contains("s_pending.Clear();", note);
            Assert.Contains("s_strongQueue.Clear();", note);
            Assert.Contains("s_nextStrongSendAt = 0f;", note);
            // ② reqId 幂等备忘表入口在 OnRpcMutation 的 Apply 之前
            string on = SourceLockKit.ExtractMethodBody(rt, "public static void OnRpcMutation(long sender, ZPackage pkg)");
            int memoGet = on.IndexOf("s_ackMemo.TryGet(", StringComparison.Ordinal);
            int apply = on.IndexOf("WorldMutationRules.Apply(data, entry.Food, entry.Growth, opCode, param, limits)", StringComparison.Ordinal);
            Assert.True(memoGet > 0 && apply > memoGet, "s_ackMemo.TryGet( 必须在 WorldMutationRules.Apply( 之前（reqId 幂等入口）");
            // ③ 只记强 op：记录点恰 2 处（OnRpcMutation 成功路径 + RejectMutation），各自包在 if (!IsWeakOp(opCode)) 里；SendMutationAck 体内不记
            Assert.Equal(2, CountOf(rt, "s_ackMemo.Record("));
            string sendAck = SourceLockKit.ExtractMethodBody(rt, "private static void SendMutationAck(long target, long reqId, bool ok, WorldMutationErrorCode code,");
            Assert.DoesNotContain("s_ackMemo.Record(", sendAck);
            string reject = SourceLockKit.ExtractMethodBody(rt, "private static void RejectMutation(long sender, long reqId, WorldIdentityRules.WorldIdentityToken id,");
            Assert.Contains("if (!WorldMutationRateLimit.IsWeakOp(opCode))", reject);
            Assert.Contains("s_ackMemo.Record(sender,", reject);
            Assert.Contains("if (!WorldMutationRateLimit.IsWeakOp(opCode))", on);
            Assert.Contains("s_ackMemo.Record(sender,", on);
            // ④ 退世界清 memo
            string reset = SourceLockKit.ExtractMethodBody(rt, "public static void ResetOnExitWorld()");
            Assert.Contains("s_ackMemo.Clear();", reset);
            // ⑤ SweepExpired 走重发判据
            string sweep = SourceLockKit.ExtractMethodBody(rt, "private static void SweepExpired(float now)");
            Assert.Contains("ShouldResendAfterTimeout(", sweep);
            Assert.Contains("TryResendTimedOut(", sweep);
            Assert.Contains("NoteChannelTimeout(true, WorldMutationErrorCode.None, \"\");", sweep);
            // ⑥ ProfileSync 被拒周期重试 + 清自检态（审察注意点①）
            string rejected = SourceLockKit.ExtractMethodBody(rt, "private static void HandleProfileSyncRejected(WorldMutationErrorCode code)");
            Assert.Contains("ProfileSyncRejectedRetrySeconds", rejected);
            Assert.Contains("s_readOnlySelfCheckActive = false;", rejected);
            Assert.Contains("MarkProfileSyncReadOnly();", rejected);
            Assert.DoesNotContain("s_profileSyncFatal", rt);
            Assert.DoesNotContain("MarkFailClosedReadOnly", rejected);
            // ⑦ ApplyProfileSyncOk：ClearProfileSyncReadOnly 先于 ApplyAuthoritativeToLocal
            string sync = SourceLockKit.ExtractMethodBody(rt, "private static void ApplyProfileSyncOk(Dictionary<string, string> data, Dictionary<string, string> food, Dictionary<string, string> growth)");
            int clearRo = sync.IndexOf("WorldProfileRuntime.ClearProfileSyncReadOnly();", StringComparison.Ordinal);
            int applyAuth = sync.IndexOf("ApplyAuthoritativeToLocal(s_lastAuthoritative", StringComparison.Ordinal);
            Assert.True(clearRo > 0 && applyAuth > clearRo, "ClearProfileSyncReadOnly 必须在 ApplyAuthoritativeToLocal 之前");
            // R10：空 Player 不再静默早退，且 TickClient 已同步后幂等补做
            string purge = SourceLockKit.ExtractMethodBody(rt, "private static void PurgeClientCharacterSide()");
            Assert.Contains("s_purgeRetryPending = true;", purge);
            Assert.Contains("LogWarning(", purge);
            string tick = SourceLockKit.ExtractMethodBody(rt, "public static void TickClient(SoulState localSoul, float now)");
            Assert.Contains("if (s_purgeRetryPending) PurgeClientCharacterSide();", tick);
            Assert.Contains("s_readOnlySelfCheckActive && now >= s_readOnlySelfCheckUntil", tick);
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

        // ---------------- mp-fix-world-mutation-sync（issue 03/04）：实发额 + 合并节流 + 退避重试源码锁 ----------------

        [Fact]
        public void SyncThrottle_ClientCommit_UsesPendingExpGrant_And_NotSyncedDiscards()
        {
            string rt = Stripped("src", RuntimeFile);
            string commit = SourceLockKit.ExtractMethodBody(rt, "public static void OnClientCommit(SoulState s)");
            Assert.Contains("WorldMutationDiffRules.DeriveIntents(before, after, s.ConsumePendingExpGrant())", commit);
            string notSynced = SourceLockKit.ExtractBracedBlockAfter(commit, "if (!s_synced)", "未同步早退块");
            Assert.Contains("s.ConsumePendingExpGrant();", notSynced);
            string plugin = Stripped("src", "DouluoDalu.cs");
            string addExp = SourceLockKit.ExtractMethodBody(plugin, "public void AddExp(float amount)");
            int addAt = addExp.IndexOf("_pendingExpGrant += amount;", StringComparison.Ordinal);
            int saveAt = addExp.IndexOf("Save();", StringComparison.Ordinal);
            int clearAt = addExp.IndexOf("_pendingExpGrant = 0f;", StringComparison.Ordinal);
            Assert.True(addAt > 0 && saveAt > addAt && clearAt > saveAt, "AddExp：先记实发额 → Save（OnClientCommit 消费）→ 尾部兜底清零");
            string applyLoad = SourceLockKit.ExtractMethodBody(plugin, "internal static void ApplyLoadResult(SoulState s, SchemaLoadResult loadResult, bool persistCd)");
            Assert.Contains("s._pendingExpGrant = 0f;", applyLoad);
        }

        [Fact]
        public void SyncThrottle_StrongQueue_GreenLight_TickPump_Reset_RetryBranch()
        {
            string rt = Stripped("src", RuntimeFile);
            Assert.Contains("private static readonly WorldMutationStrongQueue s_strongQueue", rt);
            string start = SourceLockKit.ExtractMethodBody(rt, "private static void StartNextStrong()");
            int gateAt = start.IndexOf("Time.time < s_nextStrongSendAt", StringComparison.Ordinal);
            int dequeueAt = start.IndexOf("s_strongQueue.Dequeue()", StringComparison.Ordinal);
            Assert.True(gateAt > 0 && dequeueAt > gateAt, "节流闸必须在取队首之前（任意调用点都受限）");
            Assert.Contains("s_nextStrongSendAt = Time.time + WorldMutationClientRules.StrongMinSendIntervalSeconds;", start);
            Assert.Contains("sentEntry.Retries = intent.Retries;", start);
            string tick = SourceLockKit.ExtractMethodBody(rt, "public static void TickClient(SoulState localSoul, float now)");
            int syncGate = tick.IndexOf("if (!s_synced)", StringComparison.Ordinal);
            int pump = tick.IndexOf("StartNextStrong();", StringComparison.Ordinal);
            int poll = tick.IndexOf("PollClientFoodDiff();", StringComparison.Ordinal);
            Assert.True(syncGate > 0 && pump > syncGate, "TickClient 在未同步早退块之后补 StartNextStrong 泵");
            Assert.True(poll > pump, "TickClient：StartNextStrong 泵在 PollClientFoodDiff 之前");
            string reset = SourceLockKit.ExtractMethodBody(rt, "public static void ResetOnExitWorld()");
            Assert.Contains("s_nextStrongSendAt = 0f;", reset);
            string ack = SourceLockKit.ExtractMethodBody(rt, "public static void OnRpcMutationAck(long sender, ZPackage pkg)");
            int deferAt = ack.IndexOf("ShouldDeferRateLimit(", StringComparison.Ordinal);
            int failAt = ack.IndexOf("HandleStrongFailure(false, code, detail);", StringComparison.Ordinal);
            Assert.True(deferAt > 0 && failAt > deferAt, "RateLimited 退避分支必须早于 HandleStrongFailure");
            Assert.Contains("s_strongQueue.PushFront(new WorldMutationIntent", ack);
            Assert.Contains("s_nextStrongSendAt = Time.time + WorldMutationClientRules.RateLimitedRetryDelaySeconds;", ack);
        }

        // ---------------- mp-fix-client-soul-respawn（bug 01）：回灌读源 + 基线对齐 + 护栏落点源码锁 ----------------

        [Fact]
        public void BlankSoulGuard_EnsureClientBranch_SessionSnapshotSource_And_ObservedBaselineAligned()
        {
            string plugin = Stripped("src", "DouluoDalu.cs");
            string ensure = SourceLockKit.ExtractMethodBody(plugin, "public static SoulState Ensure(Player p)");
            Assert.Contains("WorldMutationRuntime.IsSynced", ensure);
            Assert.Contains("WorldMutationRuntime.HasAuthoritative", ensure);
            Assert.Contains("WorldMutationRuntime.AuthoritativeSoulSnapshot()", ensure);
            Assert.Contains("hydratedFromSnapshot = true;", ensure);
            int snap = ensure.IndexOf("WorldMutationRuntime.AuthoritativeSoulSnapshot()", StringComparison.Ordinal);
            int load = ensure.IndexOf("LoadAndMigrate(\n                        clientSoulSource,", StringComparison.Ordinal);
            Assert.True(snap > 0 && load > snap, "回灌读源（会话权威快照副本）必须传给 SchemaMigrator.LoadAndMigrate（不得直传 s_lastAuthoritative / p.m_customData）");
            Assert.DoesNotContain("LoadAndMigrate(\n                        p.m_customData", ensure);
            // A-3（M-A1 必须）：回灌后紧接 ApplyLoadResult 就对观测基线，且早于任何可能 Save() 的语句
            int applyLoad = ensure.IndexOf("ApplyLoadResult(s, loadResult, persistCd);", StringComparison.Ordinal);
            int mark = ensure.IndexOf("if (hydratedFromSnapshot) WorldMutationRuntime.MarkObservedFromClientSoul(s);", StringComparison.Ordinal);
            int normalize = ensure.IndexOf("SkillSystem.NormalizeLearned(s)", StringComparison.Ordinal);
            Assert.True(applyLoad > 0 && mark > applyLoad && normalize > mark,
                "A-3：基线对齐必须在 ApplyLoadResult 之后、NormalizeLearned/PruneOrphansAndSave（可能 Save）之前");
        }

        [Fact]
        public void BlankSoulGuard_RuntimeSnapshotAndObserveHelpers_And_CommitWeakReportGuardOrder()
        {
            string rt = Stripped("src", RuntimeFile);
            string snap = SourceLockKit.ExtractMethodBody(rt, "public static Dictionary<string, string> AuthoritativeSoulSnapshot()");
            Assert.Contains("new Dictionary<string, string>(s_lastAuthoritative, StringComparer.Ordinal)", snap);
            string mark = SourceLockKit.ExtractMethodBody(rt, "public static void MarkObservedFromClientSoul(SoulState s)");
            Assert.Contains("if (s == null || !s_synced) return;", mark);
            Assert.Contains("UpdateObserved(s.ToSaveData(persistCd), persistCd);", mark);

            string commit = SourceLockKit.ExtractMethodBody(rt, "public static void OnClientCommit(SoulState s)");
            int guard = commit.IndexOf("if (WorldMutationDiffRules.IsBlankSoulReset(before, after))", StringComparison.Ordinal);
            int derive = commit.IndexOf("WorldMutationDiffRules.DeriveIntents(before, after, s.ConsumePendingExpGrant())", StringComparison.Ordinal);
            Assert.True(guard > 0 && derive > guard, "护栏早退必须插在 DeriveIntents(...) 之前");
            string block = SourceLockKit.ExtractBracedBlockAfter(commit, "if (WorldMutationDiffRules.IsBlankSoulReset(before, after))", "空白魂护栏早退块");
            Assert.Contains("s.ConsumePendingExpGrant();", block);
            Assert.DoesNotContain("UpdateObserved(", block);
            Assert.Contains("s_synced = false;", block);
            Assert.Equal(1, CountOf(rt, "UpdateObserved(after, persistCd);"));
            Assert.Equal(3, CountOf(commit, "ConsumePendingExpGrant()"));

            string weak = SourceLockKit.ExtractMethodBody(rt, "private static void WeakReport(SoulState localSoul, long serverPeerId, float now)");
            int throttle = weak.IndexOf("s_nextWeakReportAt = now + WorldProfileStoreRules.FlushIntervalSeconds;", StringComparison.Ordinal);
            int guardAt = weak.IndexOf("WorldMutationDiffRules.ShouldSuppressWeakReport(localSoul.SoulId, authSoulId)", StringComparison.Ordinal);
            int spiritSend = weak.IndexOf("SendMutation(serverPeerId, WorldMutationOps.OpSetSpirit, p, true);", StringComparison.Ordinal);
            Assert.True(throttle > 0 && guardAt > throttle && spiritSend > guardAt, "弱上报护栏位于节流计时之后、OpSetSpirit 发送之前");
        }

        [Fact]
        public void BlankSoulGuard_ThreeArgOverloadBodyContainsIsBlankSoulReset()
        {
            string proto = Stripped("src", "Core", RulesFile);
            string body = SourceLockKit.ExtractMethodBody(proto, "public static List<WorldMutationIntent> DeriveIntents(SoulSaveData before, SoulSaveData after, float xpGranted)");
            Assert.Contains("if (IsBlankSoulReset(before, after)) return list;", body);
            // 2 参重载委托 3 参（自动受同护栏）
            string two = SourceLockKit.ExtractMethodBody(proto, "public static List<WorldMutationIntent> DeriveIntents(SoulSaveData before, SoulSaveData after)");
            Assert.Contains("return DeriveIntents(before, after, 0f);", two);
        }

        [Fact]
        public void SchemaMigrator_BranchA_PurgedEarlyReturn_NoDictionaryWrite()
        {
            string migrator = Stripped("src", "Core", "SchemaMigrator.cs");
            string body = SourceLockKit.ExtractMethodBody(migrator, "public static SchemaLoadResult LoadAndMigrate(\n            IDictionary<string, string> customData,\n            int currentSchemaVersion,");
            int purged = body.IndexOf("LegacyCharacterPurgeRules.IsPurged(customData)", StringComparison.Ordinal);
            int oldKeys = body.IndexOf("SoulSaveCodec.HasAnyDouluoKey(customData)", StringComparison.Ordinal);
            Assert.True(purged > 0 && oldKeys > purged, "M-A2：已 purge 早期分支必须位于分支 A 的 HasAnyDouluoKey 判定之前");
            string block = SourceLockKit.ExtractBracedBlockAfter(body, "if (LegacyCharacterPurgeRules.IsPurged(customData))", "已 purge 早期分支");
            Assert.DoesNotContain("SoulSaveCodec.Encode(", block);
            Assert.DoesNotContain("RemoveAllDouluoKeys", block);
            Assert.Contains("WasLegacyReset = false", block);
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
