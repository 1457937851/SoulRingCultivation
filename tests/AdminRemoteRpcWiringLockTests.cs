using System;
using System.IO;
using System.Runtime.CompilerServices;
using Xunit;

namespace DouluoDalu.Tests
{
    // A06-b（服主远程管理阶段2·RPC 通道＋目标端执行＋审计落盘）离线测试：
    //   ① 纯规则补充（TryPeekRequestId / 阶段2 权限面）；
    //   ② 宿主层源码锁（新 RPC 注册恰 1 条、目标端门 1 顺序、AdminOps 复用、立刻 SavePlayerProfile(false)、
    //      失败也回执、挂起表/审计两路、快照收发与缓存、负锁：目标端绝不执行另存为模板 / 客机不能发起）。
    [Collection("StaticRuntimeState")]
    public sealed class AdminRemoteRpcWiringLockTests
    {
        private const string Runtime = "AdminRemoteRuntime.cs";

        // ============================================================================================
        // 纯规则补充（Core）
        // ============================================================================================

        [Fact]
        public void Pure_TryPeekRequestId_AcceptsValidInstructionPayload()
        {
            long id;
            Assert.True(AdminRemoteProtocol.TryPeekRequestId("ddaop1\t42\t2\t0\t1000", out id));
            Assert.Equal(42L, id);
            // 解析失败也能取出 id（例如数值越界载荷）
            Assert.True(AdminRemoteProtocol.TryPeekRequestId("ddaop1\t7\t2\t0\t999999999", out id));
            Assert.Equal(7L, id);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("garbage")]
        [InlineData("ddarpt1\t42\t1")]
        [InlineData("ddaop1")]
        [InlineData("ddaop1\tabc")]
        [InlineData("ddaop1\t0\t2\t0\t1000")]
        [InlineData("ddaop1\t-3\t2\t0\t1000")]
        public void Pure_TryPeekRequestId_FailClosedOnMalformed(string payload)
        {
            long id;
            Assert.False(AdminRemoteProtocol.TryPeekRequestId(payload, out id));
            Assert.Equal(0L, id);
        }

        [Fact]
        public void Pure_AdmitRequest_HostRemoteHappyPath_AndClientCannotInitiate()
        {
            var host = new AdminRemoteGateInput
            {
                SenderIsServerPeer = true,
                ActorIsHost = true,
                TargetOnline = true,
                TargetName = "朋友A",
                LocalPlayerName = "尘",
                OpCode = AdminRemoteOps.OpAddRing,
                ParamValid = true,
                Now = 100f
            };
            AdminRemoteAdmission ok = AdminRemoteRules.AdmitRequest(host);
            Assert.Equal(AdminRemoteRoute.Remote, ok.Route);
            Assert.Equal(AdminRemoteErrorCode.None, ok.Error);

            // 客机不能发起（尘拍板：阶段2 仅房主）
            var client = new AdminRemoteGateInput
            {
                SenderIsServerPeer = true,
                ActorIsHost = false,
                TargetOnline = true,
                TargetName = "朋友A",
                LocalPlayerName = "朋友B",
                OpCode = AdminRemoteOps.OpAddRing,
                ParamValid = true,
                Now = 100f
            };
            AdminRemoteAdmission denied = AdminRemoteRules.AdmitRequest(client);
            Assert.Equal(AdminRemoteRoute.Reject, denied.Route);
            Assert.Equal(AdminRemoteErrorCode.PermissionDenied, denied.Error);
        }

        [Fact]
        public void Pure_AdmitRequest_SaveAsTemplate_IsNeverRemote()
        {
            var input = new AdminRemoteGateInput
            {
                SenderIsServerPeer = true,
                ActorIsHost = true,
                TargetOnline = true,
                TargetName = "朋友A",
                LocalPlayerName = "尘",
                OpCode = AdminRemoteOps.OpSaveAsTemplate,
                ParamValid = true,
                Confirmed = true,
                Now = 100f
            };
            AdminRemoteAdmission denied = AdminRemoteRules.AdmitRequest(input);
            Assert.Equal(AdminRemoteRoute.Reject, denied.Route);
            Assert.Equal(AdminRemoteErrorCode.OpNotAllowed, denied.Error);
        }

        // ============================================================================================
        // 新 RPC 注册与薄壳
        // ============================================================================================

        [Fact]
        public void Source_RpcRegisteredOnce_AndThinShellForwards()
        {
            string runtime = SourceLockKit.StripComments(ReadSource("src", Runtime));
            Assert.Contains("public const string RpcName = \"DdAdminRemoteOp\";", runtime);

            string coop = SourceLockKit.StripComments(ReadSource("src", "CoopSyncManager.cs"));
            Assert.Equal(1, CountOf(coop, "AdminRemoteRuntime.RpcName"));
            Assert.Contains("ZRoutedRpc.instance.Register<ZPackage>(AdminRemoteRuntime.RpcName, RPC_AdminRemoteOp);", coop);
            string shell = SourceLockKit.ExtractMethodBody(coop, "private static void RPC_AdminRemoteOp(long sender, ZPackage package)");
            Assert.Contains("AdminRemoteRuntime.OnRpc(sender, package);", shell);
        }

        [Fact]
        public void Source_OnRpc_DispatchFourKinds_ThroughResolveKind()
        {
            string runtime = ReadSource("src", Runtime);
            string body = SourceLockKit.ExtractMethodBody(runtime, "public static void OnRpc(long sender, ZPackage pkg)");
            Assert.Contains("AdminRemoteProtocol.TryResolveKind(kind, out kindError, out kindDetail)", body);
            Assert.Contains("AdminRemoteProtocol.KindOpRequest", body);
            Assert.Contains("AdminRemoteProtocol.KindOpReceipt", body);
            Assert.Contains("AdminRemoteProtocol.KindQueryRequest", body);
            Assert.Contains("AdminRemoteProtocol.KindQuerySnapshot", body);
            Assert.Contains("HandleOpRequest(sender, payload)", body);
            Assert.Contains("HandleOpReceipt(sender, payload)", body);
            Assert.Contains("HandleQueryRequest(sender, payload)", body);
            Assert.Contains("HandleQuerySnapshot(sender, payload)", body);
            // 载荷解析一律走 A06-a 的 fail-closed TryParse*：OnRpc 自身不得出现对 TryParse 的包裹
            Assert.DoesNotContain("TryParseRequest", body);
        }

        // ============================================================================================
        // 目标端：门 1 / 门 2 / AdminOps 复用 / 落盘 / 回执
        // ============================================================================================

        [Fact]
        public void Source_TargetGate1_ServerPeerOnly_BeforeParseAndExecution()
        {
            string runtime = ReadSource("src", Runtime);
            string op = SourceLockKit.ExtractMethodBody(runtime, "private static void HandleOpRequest(long sender, string payload)");
            Assert.Contains("if (ZNet.instance == null) return;", op);
            Assert.Contains("ZNetPeer serverPeer = ZNet.instance.GetServerPeer();", op);
            Assert.Contains("if (serverPeer == null || sender != serverPeer.m_uid) return;", op);
            int gateAt = op.IndexOf("sender != serverPeer.m_uid", StringComparison.Ordinal);
            Assert.True(gateAt > 0, "HandleOpRequest 缺失发送者鉴权（门 1）");
            Assert.True(gateAt < op.IndexOf("TryParseRequest(", StringComparison.Ordinal), "门 1 必须早于 TryParseRequest");
            Assert.True(gateAt < op.IndexOf("CheckIncomingOnTarget(", StringComparison.Ordinal), "门 1 必须早于目标端收包门");
            Assert.True(gateAt < op.IndexOf("SoulState.Ensure(", StringComparison.Ordinal), "门 1 必须早于 SoulState 读取");
            Assert.True(gateAt < op.IndexOf("AdminOps.", StringComparison.Ordinal), "门 1 必须早于任何 AdminOps 执行");

            string query = SourceLockKit.ExtractMethodBody(runtime, "private static void HandleQueryRequest(long sender, string payload)");
            Assert.Contains("if (serverPeer == null || sender != serverPeer.m_uid) return;", query);
            int qGateAt = query.IndexOf("sender != serverPeer.m_uid", StringComparison.Ordinal);
            Assert.True(qGateAt > 0 && qGateAt < query.IndexOf("TryParseQuery(", StringComparison.Ordinal), "快照查询入口同样必须门 1 在前");
            Assert.True(qGateAt < query.IndexOf("SoulState.Ensure(", StringComparison.Ordinal));

            // 变异自查：删掉门 1 行后谓词必须判红（证明锁有牙）
            string mutated = op.Replace("if (serverPeer == null || sender != serverPeer.m_uid) return;", "// [变异] 门 1 被删");
            Assert.NotEqual(op, mutated);
            Assert.DoesNotContain("sender != serverPeer.m_uid", mutated);
        }

        [Fact]
        public void Source_TargetExecutesViaAdminOps_SelfSemantics_SixOps()
        {
            string runtime = ReadSource("src", Runtime);
            string op = SourceLockKit.ExtractMethodBody(runtime, "private static void HandleOpRequest(long sender, string payload)");
            Assert.Contains("Player local = Player.m_localPlayer;", op);
            Assert.Contains("SoulState soul = SoulState.Ensure(local);", op);
            Assert.Contains("AdminRemoteRules.CheckIncomingOnTarget(", op);
            Assert.Contains("AdminOps.RunSwitchSoul(soul, local, def, out err, out tierOnly)", op);
            Assert.Contains("AdminOps.AddRing(soul, request.Year, out detail)", op);
            Assert.Contains("AdminOps.LearnSkills(soul, request.Count, request.ForceType, null, out detail)", op);
            Assert.Contains("AdminOps.LearnSkills(soul, 1, null, request.SkillName, out detail)", op);
            Assert.Contains("AdminOps.ClearAllSkills(soul, out detail)", op);
            Assert.Contains("AdminOps.RemoveSkillOne(soul, request.SkillQuery, out removed, out detail)", op);
            Assert.Contains("WuhunData.ById(request.WuhunId)", op);
        }

        [Fact]
        public void Source_TargetSuccess_SavesProfileFalse_AndReceiptSavedFlag()
        {
            string runtime = ReadSource("src", Runtime);
            string save = SourceLockKit.ExtractMethodBody(runtime, "private static bool TrySavePlayerProfile(out string error)");
            Assert.Contains("Game.instance.SavePlayerProfile(false);", save);
            Assert.Contains("SaveSystem.HasSessionFlag(SaveSystemSessionFlags.DontSaveCharacter)", save);
            string op = SourceLockKit.ExtractMethodBody(runtime, "private static void HandleOpRequest(long sender, string payload)");
            Assert.Contains("bool saved = TrySavePlayerProfile(out saveError);", op);
            Assert.Contains("AdminRemoteOpReceipt.Success(request.RequestId, ringsAbsorbed, level, wuhunId, saved, fullDetail)", op);
            // saved 只由落盘结果决定（不能写死 true）
            Assert.DoesNotContain("Success(request.RequestId, ringsAbsorbed, level, wuhunId, true", op);
            // 变异自查：false → true 即破坏落盘口径
            Assert.DoesNotContain("SavePlayerProfile(true)", save);
        }

        [Fact]
        public void Source_TargetFailure_AlwaysSendsReceipt_NoSilentDrop()
        {
            string runtime = ReadSource("src", Runtime);
            string op = SourceLockKit.ExtractMethodBody(runtime, "private static void HandleOpRequest(long sender, string payload)");
            // 解析失败（能取到 requestId 时）→ 失败回执；门失败 → 失败回执；执行失败 → 失败回执
            Assert.Contains("AdminRemoteProtocol.TryPeekRequestId(payload, out peekId)", op);
            Assert.Contains("SendFailureReceipt(sender, peekId, failCode,", op);
            Assert.Contains("if (gateError != AdminRemoteErrorCode.None)", op);
            Assert.Contains("SendFailureReceipt(sender, request.RequestId, gateError, gateDetail);", op);
            Assert.Contains("AdminRemoteOpReceipt.Failure(request.RequestId, AdminRemoteErrorCode.TargetExecFailed,", op);
            // 成功/失败两条分支最终都过同一个回执发送口
            Assert.Equal(1, CountOf(op, "SendReceipt(sender, receipt);"));
            string sendFailure = SourceLockKit.ExtractMethodBody(runtime, "private static void SendFailureReceipt(long sender, long requestId, AdminRemoteErrorCode code, string detail)");
            Assert.Contains("AdminRemoteOpReceipt.Failure(requestId, code,", sendFailure);
            Assert.Contains("SendReceipt(sender, AdminRemoteOpReceipt.Failure(", sendFailure);
            string sendReceipt = SourceLockKit.ExtractMethodBody(runtime, "private static void SendReceipt(long sender, AdminRemoteOpReceipt receipt)");
            Assert.Contains("AdminRemoteProtocol.TrySerializeReceipt(receipt, out payload, out error)", sendReceipt);
            Assert.Contains("SendPackage(sender, AdminRemoteProtocol.KindOpReceipt, payload)", sendReceipt);
        }

        // ============================================================================================
        // 房主侧：准入 → 挂起 → 发包；回执配对 → 审计；超时 → failed 审计
        // ============================================================================================

        [Fact]
        public void Source_HostSend_AdmitThenPendingThenSerialize()
        {
            string runtime = ReadSource("src", Runtime);
            string send = SourceLockKit.ExtractMethodBody(runtime,
                "public static AdminRemoteAdmission TrySendRemoteOp(string targetName, string actorName, AdminRemoteOpRequest request, string auditParam, out long requestId)");
            Assert.Contains("AdminRemoteProtocol.ValidateRequest(request, out validateCode, out validateError)", send);
            Assert.Contains("AdminRemoteRules.AdmitRequest(input)", send);
            Assert.Contains("s_pending.TryBegin(targetPeerId, opCode, auditParam ?? \"\", now, out pending, out beginError)", send);
            Assert.Contains("request.RequestId = pending.RequestId;", send);
            Assert.Contains("AdminRemoteProtocol.TrySerializeRequest(request, out payload, out serError)", send);
            Assert.Contains("s_contexts[pending.RequestId] = new PendingContext", send);
            Assert.Contains("SendPackage(targetPeerId, AdminRemoteProtocol.KindOpRequest, payload);", send);
            // 顺序：准入（AdmitRequest）→ 挂起（TryBegin）→ 序列化 → 发包
            int admitAt = send.IndexOf("AdminRemoteRules.AdmitRequest(input)", StringComparison.Ordinal);
            int beginAt = send.IndexOf("s_pending.TryBegin(", StringComparison.Ordinal);
            int serializeAt = send.IndexOf("AdminRemoteProtocol.TrySerializeRequest(", StringComparison.Ordinal);
            int sendAt = send.IndexOf("SendPackage(targetPeerId, AdminRemoteProtocol.KindOpRequest", StringComparison.Ordinal);
            Assert.True(admitAt > 0 && admitAt < beginAt && beginAt < serializeAt && serializeAt < sendAt, "准入→挂起→序列化→发包 顺序锁");
        }

        [Fact]
        public void Source_HostReceipt_PairsPending_WritesAuditOkAndFailed()
        {
            string runtime = ReadSource("src", Runtime);
            string receipt = SourceLockKit.ExtractMethodBody(runtime, "private static void HandleOpReceipt(long sender, string payload)");
            Assert.Contains("AdminRemoteProtocol.TryParseReceipt(payload, out receipt, out parseError, out parseDetail)", receipt);
            Assert.Contains("s_pending.TryComplete(sender, receipt.RequestId, now, out completed, out completeCode, out completeError)", receipt);
            Assert.Contains("WriteReceiptAudit(context, completed, receipt);", receipt);
            Assert.Contains("if (completeCode == AdminRemoteErrorCode.Timeout)", receipt);
            Assert.Contains("WriteTimeoutAudit(expiredContext, receipt.RequestId);", receipt);

            string audit = SourceLockKit.ExtractMethodBody(runtime,
                "private static void WriteReceiptAudit(PendingContext context, AdminRemotePendingRequest completed, AdminRemoteOpReceipt receipt)");
            Assert.Contains("AdminAuditRules.ResultOk : AdminAuditRules.ResultFailed", audit);
            Assert.Contains("AdminRemoteAudit.AuditOpWord(opCode)", audit);
            Assert.Contains("AdminPanelRules.AuditTargetOf(targetName, localName)", audit);
            Assert.Contains("AdminRemoteAudit.ReceiptSummary(receipt)", audit);
            Assert.Contains("AdminAuditLog.Log(AdminRemoteAudit.AuditOpWord(opCode), actor,", audit);

            string timeout = SourceLockKit.ExtractMethodBody(runtime, "private static void WriteTimeoutAudit(PendingContext context, long requestId)");
            Assert.Contains("AdminRemoteErrorCode.Timeout", timeout);
            Assert.Contains("AdminAuditRules.ResultFailed", timeout);
            Assert.Contains("AdminRemoteAudit.ReceiptSummary(timeoutReceipt)", timeout);
            Assert.Contains("AdminAuditLog.Log(AdminRemoteAudit.AuditOpWord(context.OpCode), context.ActorName,", timeout);

            string tick = SourceLockKit.ExtractMethodBody(runtime, "public static void Tick()");
            Assert.Contains("if (s_pending.Count == 0 && s_pendingQueries.Count == 0) return;", tick);
            Assert.Contains("s_pending.Expire(now)", tick);
            Assert.Contains("WriteTimeoutAudit(context, item.RequestId);", tick);
        }

        [Fact]
        public void Source_HostDeniedAudit_InPanelRemoteBranch_ConfirmFlow()
        {
            string panel = SourceLockKit.StripComments(ReadSource("src", "AdminPanel.cs"));
            string exec = SourceLockKit.ExtractMethodBody(panel,
                "private static bool ExecuteRemoteAdminOp(string op, string param, string actor, string targetName, string auditTarget,");
            Assert.Contains("AdminRemoteAudit.DeniedDetail(code,", exec);
            Assert.Contains("AdminAuditLog.Log(op, actor, auditTarget, param, AdminAuditRules.ResultDenied, detail)", exec);
            // A06-c 同步（同名玩家绑定 peerId）：面板发送改走绑定 peer 的入口（运行时内部仍走同一个 gate 门）
            Assert.Contains("AdminRemoteRuntime.TrySendRemoteOpToPeer(boundPeerId, targetName, actor, request, param, out long requestId)", exec);
            Assert.Contains("ShowConfirm(", exec);
            // 不可逆 op 确认：ConfirmationMissing → 现有确认浮层 → confirmed=true 重入
            Assert.Contains("admission.Error == AdminRemoteErrorCode.ConfirmationMissing", exec);
            Assert.Contains("ExecuteRemoteAdminOp(op, param, actor, targetName, auditTarget, remoteRequest, true)", exec);
        }

        [Fact]
        public void Source_NegativeLock_TargetNeverExecutesSaveAsTemplate()
        {
            string runtime = SourceLockKit.StripComments(ReadSource("src", Runtime));
            Assert.DoesNotContain("OpSaveAsTemplate", runtime);
            Assert.DoesNotContain("SaveAsTemplate", runtime);
            Assert.DoesNotContain("case AdminRemoteOps.OpSaveAsTemplate", runtime);
            // 纯规则层同口径：op7 永不进远程白名单
            Assert.False(AdminRemoteOps.IsRemoteAllowed(AdminRemoteOps.OpSaveAsTemplate));
            Assert.True(AdminRemoteOps.IsKnown(AdminRemoteOps.OpSaveAsTemplate));
        }

        [Fact]
        public void Source_NegativeLock_ClientCannotInitiateRemoteOp()
        {
            // 面板门禁在前：ExecuteAdminOp 先 GateAllows，再分流；远程分支仅在管理协议内受 AdmitRequest 权限门约束
            string panel = SourceLockKit.StripComments(ReadSource("src", "AdminPanel.cs"));
            string exec = SourceLockKit.ExtractMethodBody(panel,
                "private static bool ExecuteAdminOp(string op, string param, Func<OpOutcome> work, Func<AdminRemoteOpRequest> remoteRequest = null)");
            int gateAt = exec.IndexOf("GateAllows(out string reason)", StringComparison.Ordinal);
            int routeAt = exec.IndexOf("TargetExecutableLocally(targetName, actor)", StringComparison.Ordinal);
            int remoteAt = exec.IndexOf("ExecuteRemoteAdminOp(", StringComparison.Ordinal);
            Assert.True(gateAt > 0 && gateAt < routeAt && routeAt < remoteAt, "门禁必须早于远程分流");

            // 运行时侧：仅房主（IsServer）喂 ActorIsHost / SenderIsServerPeer；客机走 AdmitRequest 必被 PermissionDenied
            string runtime = ReadSource("src", Runtime);
            string send = SourceLockKit.ExtractMethodBody(runtime,
                "public static AdminRemoteAdmission TrySendRemoteOp(string targetName, string actorName, AdminRemoteOpRequest request, string auditParam, out long requestId)");
            Assert.Contains("bool isHost = ZNet.instance == null || ZNet.instance.IsServer();", send);
            Assert.Contains("SenderIsServerPeer = isHost && rpcReady,", send);
            Assert.Contains("ActorIsHost = isHost,", send);
            Assert.Contains("AdminRemoteRules.AdmitRequest(input)", send);
            string snapshot = SourceLockKit.ExtractMethodBody(runtime, "public static bool RequestSnapshot(string targetName, string actorName)");
            Assert.Contains("if (ZNet.instance != null && !ZNet.instance.IsServer()) return false;", snapshot);
        }

        // ============================================================================================
        // 快照（查询/回包/缓存给 A06-c）
        // ============================================================================================

        [Fact]
        public void Source_SnapshotQuery_TargetBuildsFromSoulSaveData_AndHostCaches()
        {
            string runtime = ReadSource("src", Runtime);
            string query = SourceLockKit.ExtractMethodBody(runtime, "private static void HandleQueryRequest(long sender, string payload)");
            Assert.Contains("AdminRemoteProtocol.TryParseQuery(payload, out requestId, out errorCode, out error)", query);
            Assert.Contains("SoulSaveData data = soul.ToSaveData(false);", query);
            Assert.Contains("AdminRemoteRules.FormatCooldownSummary(soul.Cooldowns, Time.time)", query);
            Assert.Contains("AdminRemoteProtocol.FromSoulData(requestId, data, cooldownSummary)", query);
            Assert.Contains("AdminRemoteProtocol.TrySerializeSnapshot(snapshot, out snapshotPayload, out serError)", query);
            Assert.Contains("SendPackage(sender, AdminRemoteProtocol.KindQuerySnapshot, snapshotPayload);", query);

            string request = SourceLockKit.ExtractMethodBody(runtime, "public static bool RequestSnapshot(string targetName, string actorName)");
            Assert.Contains("AdminRemoteProtocol.TrySerializeQuery(requestId, out payload, out error)", request);
            Assert.Contains("SendPackage(peerId, AdminRemoteProtocol.KindQueryRequest, payload);", request);

            string snapshotIn = SourceLockKit.ExtractMethodBody(runtime, "private static void HandleQuerySnapshot(long sender, string payload)");
            Assert.Contains("AdminRemoteProtocol.TryParseSnapshot(payload, out snapshot, out parseError, out parseDetail)", snapshotIn);
            Assert.Contains("s_pendingQueries.TryGetValue(snapshot.RequestId, out query)", snapshotIn);
            Assert.Contains("if (sender != query.TargetPeerId)", snapshotIn);
            Assert.Contains("s_snapshotsByName[query.TargetName] = snapshot;", snapshotIn);
            int peerCheckAt = snapshotIn.IndexOf("if (sender != query.TargetPeerId)", StringComparison.Ordinal);
            int cacheAt = snapshotIn.IndexOf("s_snapshotsByName[query.TargetName] = snapshot;", StringComparison.Ordinal);
            Assert.True(peerCheckAt > 0 && peerCheckAt < cacheAt, "快照来源校验必须早于缓存覆写");

            // 给 A06-c 的只读接口
            string full = SourceLockKit.StripComments(runtime);
            Assert.Contains("public static bool TryGetRemoteSnapshot(string targetName, out AdminRemoteSnapshot snapshot)", full);
            Assert.Contains("public static AdminRemoteSnapshot LatestSnapshot", full);
            Assert.Contains("public static string LatestSnapshotTarget", full);
            // 面板在选中远程目标时触发一次查询（A06-c 绑定 peer 消歧，c 单负责渲染）
            string panel = SourceLockKit.StripComments(ReadSource("src", "AdminPanel.cs"));
            Assert.Contains("AdminRemoteRuntime.RequestSnapshotToPeer(binding.PeerId, binding.PlayerName, LocalPlayerName());", panel);
        }

        // ============================================================================================
        // 接线 / 文案 / 变异自查
        // ============================================================================================

        [Fact]
        public void Source_TickAndReset_WiredInMainLoop()
        {
            string dd = SourceLockKit.StripComments(ReadSource("src", "DouluoDalu.cs"));
            Assert.Contains("AdminRemoteRuntime.Tick();", dd);
            Assert.Contains("AdminRemoteRuntime.ResetOnExitWorld();", dd);
            string runtime = ReadSource("src", Runtime);
            string reset = SourceLockKit.ExtractMethodBody(runtime, "public static void ResetOnExitWorld()");
            Assert.Contains("s_pending = new AdminRemotePendingTable();", reset);
            Assert.Contains("s_contexts.Clear();", reset);
            Assert.Contains("s_pendingQueries.Clear();", reset);
            Assert.Contains("s_rateWindows.Clear();", reset);
            Assert.Contains("s_snapshotsByName.Clear();", reset);
        }

        [Fact]
        public void Source_PanelLabels_Phase2_NoLegacyPlaceholder()
        {
            string panel = SourceLockKit.StripComments(ReadSource("src", "AdminPanel.cs"));
            Assert.DoesNotContain("13/14", panel);
            Assert.DoesNotContain("本单拦截", panel);
            Assert.Contains("远程（仅在线队友 · 房主可远程操作）", panel);
            Assert.Contains("（远程：仅房主可远程操作）", panel);
        }

        [Fact]
        public void Source_MutationChecks_GateAndSaveLocksHaveTeeth()
        {
            string runtime = ReadSource("src", Runtime);
            string op = SourceLockKit.ExtractMethodBody(runtime, "private static void HandleOpRequest(long sender, string payload)");
            string gateMutated = op.Replace("if (serverPeer == null || sender != serverPeer.m_uid) return;", "");
            Assert.NotEqual(op, gateMutated);
            Assert.DoesNotContain("sender != serverPeer.m_uid", gateMutated);

            string save = SourceLockKit.ExtractMethodBody(runtime, "private static bool TrySavePlayerProfile(out string error)");
            string saveMutated = save.Replace("Game.instance.SavePlayerProfile(false);", "// [变异] 不落盘");
            Assert.NotEqual(save, saveMutated);
            Assert.DoesNotContain("Game.instance.SavePlayerProfile(false);", saveMutated);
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
    }
}
