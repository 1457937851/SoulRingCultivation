using System;
using System.Collections.Generic;
using UnityEngine;

namespace DouluoDalu
{
    // ============================================================================================
    // A06-b（服主远程管理队友 · 阶段2 · 宿主层）：新 RPC DdAdminRemoteOp 收发 / 目标端执行 /
    // 挂起表与超时 / 房主侧审计落盘接线 / 远程快照缓存（供 A06-c 渲染）。
    //
    // 分层（照 G3 他人传送 SkillTeleportRuntime 同构）：
    //   Core（AdminRemoteProtocol.cs / AdminRemoteRules.cs，A06-a）：四类报文编解码、准入闸、目标端收包门、
    //        挂起表、七列审计格式（纯函数，xUnit 直测）；
    //   本类：唯一碰原版符号（ZRoutedRpc / ZNet / Player / SoulState / AdminOps / Game.SavePlayerProfile）的宿主层。
    //        CoopSyncManager 只做 1 条 RPC 注册 + 薄壳转发。
    //
    // 单 RPC 名 DdAdminRemoteOp（Register<ZPackage>），pkg 首字段 kind（int）按 A06-a 四类分派：
    //   50 指令请求（房主→目标） / 51 执行回执（目标→房主） /
    //   52 快照查询（房主→目标） / 53 状态快照（目标→房主）
    //
    // 权限与安全边界（尘拍板 2026-12-17）：
    //   - 仅房主可发起（AdmitRequest ActorIsHost；客机面板门禁本来也不可见）；
    //   - 目标端门 1「只认服务器 peer」（照抄 SkillTeleportRuntime.OnRpcDeliver：serverPeer == null || sender != m_uid
    //     ⇒ 静默丢弃，早于任何解析/执行）；漏了门 1 任何客机都能发假包改别人号；
    //   - 回执/快照只认挂起表里该目标 peer + requestId 匹配（伪造回执不清账、不覆写缓存）；
    //   - 新 RPC = 换包边界：旧端未注册此名 ⇒ 原版 ZRoutedRpc 方法哈希未命中 → 静默丢弃、不崩。
    //     合入后必须随发布链 bump ModVersion，两端必须同版本整包（四表/内置库/进房指纹不变）。
    //
    // 目标端执行复用 AdminOps 现有方法（签名零改动；self 语义 = 操作目标自己的 Player.m_localPlayer）；
    // 成功立刻 Game.instance.SavePlayerProfile(false)（尘拍板）；失败也回执（错误码+人话），不静默。
    // 审计权威留房主：目标端只打普通日志，不写权威账。
    // ============================================================================================
    public static class AdminRemoteRuntime
    {
        /// <summary>单 RPC 名（换包边界：旧端未注册 ⇒ 静默丢弃、不崩；两端须同版本整包）。</summary>
        public const string RpcName = "DdAdminRemoteOp";

        private sealed class PendingContext
        {
            public long RequestId;
            public long TargetPeerId;
            public int OpCode;
            public string TargetName = "";
            public string ActorName = "";
            public string LocalName = "";
            public string Param = "";
        }

        private sealed class QueryContext
        {
            public long RequestId;
            public long TargetPeerId;
            public string TargetName = "";
            public string ActorName = "";
            public float StartedAt;
        }

        private static AdminRemotePendingTable s_pending = new AdminRemotePendingTable();
        private static readonly Dictionary<long, PendingContext> s_contexts = new Dictionary<long, PendingContext>();
        private static readonly Dictionary<long, QueryContext> s_pendingQueries = new Dictionary<long, QueryContext>();
        private static readonly Dictionary<long, SkillRateLimitWindow> s_rateWindows = new Dictionary<long, SkillRateLimitWindow>();
        private static readonly Dictionary<string, AdminRemoteSnapshot> s_snapshotsByName = new Dictionary<string, AdminRemoteSnapshot>(StringComparer.Ordinal);
        // A06-c：按绑定 peer 的只读快照缓存（同名玩家消歧；面板渲染用 TryGetRemoteSnapshotByPeer）。
        private static readonly Dictionary<long, AdminRemoteSnapshot> s_snapshotsByPeer = new Dictionary<long, AdminRemoteSnapshot>();
        private static AdminRemoteSnapshot s_latestSnapshot;
        private static string s_latestSnapshotTarget = "";

        /// <summary>最近一次收到的远程状态快照（无则 null）。参数契约见 A06-a 报告 ⑤（只读）。</summary>
        public static AdminRemoteSnapshot LatestSnapshot { get { return s_latestSnapshot; } }

        /// <summary>最近一次快照对应的目标玩家名（无则空串）。</summary>
        public static string LatestSnapshotTarget { get { return s_latestSnapshotTarget; } }

        /// <summary>按目标名取最近一次收到的远程快照（供 A06-c 面板渲染队友武魂/环/已学技；未收到返回 false）。</summary>
        public static bool TryGetRemoteSnapshot(string targetName, out AdminRemoteSnapshot snapshot)
        {
            snapshot = null;
            if (string.IsNullOrWhiteSpace(targetName)) return false;
            return s_snapshotsByName.TryGetValue(targetName.Trim(), out snapshot);
        }

        /// <summary>A06-c：按绑定的 peer 取最近一次收到的远程快照（同名玩家消歧；未收到返回 false）。</summary>
        public static bool TryGetRemoteSnapshotByPeer(long peerId, out AdminRemoteSnapshot snapshot)
        {
            snapshot = null;
            if (peerId == 0L) return false;
            return s_snapshotsByPeer.TryGetValue(peerId, out snapshot);
        }

        /// <summary>A06-c 只读：当前挂起的远程指令条数（面板等待态轮询用；不暴露挂起项本身）。</summary>
        public static int PendingOpCount { get { return s_pending.Count; } }

        /// <summary>A06-c 只读：指定 peer 是否仍有挂起中的状态快照查询。</summary>
        public static bool IsSnapshotQueryPendingForPeer(long peerId)
        {
            if (peerId == 0L) return false;
            foreach (KeyValuePair<long, QueryContext> kv in s_pendingQueries)
            {
                if (kv.Value != null && kv.Value.TargetPeerId == peerId) return true;
            }
            return false;
        }

        // ---------- A06-c UI 同名玩家按 peer 绑定（面板条目绑定具体 Player/peerId 后发送） ----------
        // 仅本次调用期间用绑定 peer 解析目标；门/挂起/序列化/发包/审计路径与按名路径完全相同（try/finally 复位）。
        private static long s_boundTargetPeerId;

        private static Player ResolveTargetPlayer(string targetName)
        {
            if (s_boundTargetPeerId != 0L)
            {
                List<Player> all = Player.GetAllPlayers();
                if (all != null)
                {
                    for (int i = 0; i < all.Count; i++)
                    {
                        Player p = all[i];
                        if (p == null) continue;
                        if (CoopSyncManager.PeerIdOf(p) == s_boundTargetPeerId) return p;
                    }
                }
                return null;   // 绑定 peer 不在线：不回落同名他人，宁拒不错发
            }
            return FindOnlineTargetPlayer(targetName);
        }

        /// <summary>A06-c：按面板绑定 peer 下发远程指令（同名消歧；其余与 TrySendRemoteOp 同路径，不碰门/落盘/审计）。</summary>
        public static AdminRemoteAdmission TrySendRemoteOpToPeer(long boundTargetPeerId, string targetName, string actorName,
            AdminRemoteOpRequest request, string auditParam, out long requestId)
        {
            long previous = s_boundTargetPeerId;
            s_boundTargetPeerId = boundTargetPeerId;
            try { return TrySendRemoteOp(targetName, actorName, request, auditParam, out requestId); }
            finally { s_boundTargetPeerId = previous; }
        }

        /// <summary>A06-c：按面板绑定 peer 请求状态快照（同名消歧；其余与 RequestSnapshot 同路径）。</summary>
        public static bool RequestSnapshotToPeer(long boundTargetPeerId, string targetName, string actorName)
        {
            long previous = s_boundTargetPeerId;
            s_boundTargetPeerId = boundTargetPeerId;
            try { return RequestSnapshot(targetName, actorName); }
            finally { s_boundTargetPeerId = previous; }
        }

        // ============================================================================================
        // RPC 入口（CoopSyncManager 薄壳转发）与发包工具
        // ============================================================================================

        /// <summary>
        /// RPC 总入口（CoopSyncManager.RPC_AdminRemoteOp 转发）。首字段 kind → A06-a TryResolveKind 分派；
        /// 未知 kind 丢弃（不崩不猜）。外层 try/catch 仅防御 ZPackage 读取异常（照 G3 OnRpcDeliver 同口径；
        /// 载荷解析本身一律走 A06-a 的 fail-closed TryParse*，不在那里 try/catch）。
        /// </summary>
        public static void OnRpc(long sender, ZPackage pkg)
        {
            try
            {
                if (pkg == null) return;
                int kind = pkg.ReadInt();
                string payload = pkg.ReadString();
                AdminRemoteErrorCode kindError;
                string kindDetail;
                if (!AdminRemoteProtocol.TryResolveKind(kind, out kindError, out kindDetail))
                {
                    DouluoPlugin.Log.LogWarning("[AdminRemote] 未知报文 kind，已丢弃：" + (kindDetail ?? ""));
                    return;
                }
                if (kind == AdminRemoteProtocol.KindOpRequest) HandleOpRequest(sender, payload);
                else if (kind == AdminRemoteProtocol.KindOpReceipt) HandleOpReceipt(sender, payload);
                else if (kind == AdminRemoteProtocol.KindQueryRequest) HandleQueryRequest(sender, payload);
                else if (kind == AdminRemoteProtocol.KindQuerySnapshot) HandleQuerySnapshot(sender, payload);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[AdminRemote] RPC 处理失败：" + e.Message);
            }
        }

        private static void SendPackage(long targetPeerId, int kind, string payload)
        {
            if (targetPeerId == 0L || ZRoutedRpc.instance == null) return;
            try
            {
                var pkg = new ZPackage();
                pkg.Write(kind);
                pkg.Write(payload ?? "");
                ZRoutedRpc.instance.InvokeRoutedRPC(targetPeerId, RpcName, pkg);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[AdminRemote] 发送失败（kind=" + kind + "）：" + e.Message);
            }
        }

        // ============================================================================================
        // 目标端：指令请求（kind 50）
        //   门 1 只认服务器 peer → TryParseRequest（fail-closed）→ 目标端收包门（AdminRemoteRules.
        //   CheckIncomingOnTarget）→ 复用 AdminOps 本机执行（self 语义）→ 成功立刻 SavePlayerProfile(false)
        //   → 回执（成功/失败都回，不许静默）。
        // ============================================================================================

        private static void HandleOpRequest(long sender, string payload)
        {
            // 门 1（安全底线，必须早于任何解析/执行）：只认服务器 peer，否则静默丢弃。
            // 照抄 SkillTeleportRuntime.OnRpcDeliver（G3 他人传送）——漏了这道，任何客机都能发假包改别人号。
            if (ZNet.instance == null) return;
            ZNetPeer serverPeer = ZNet.instance.GetServerPeer();
            if (serverPeer == null || sender != serverPeer.m_uid) return;

            AdminRemoteOpRequest request;
            AdminRemoteErrorCode parseError;
            string parseDetail;
            if (!AdminRemoteProtocol.TryParseRequest(payload, out request, out parseError, out parseDetail))
            {
                // 载荷解析失败也要诚实回执（能取出 requestId 才回；取不到只能丢弃+日志，绝不猜、不执行）。
                long peekId;
                if (AdminRemoteProtocol.TryPeekRequestId(payload, out peekId))
                {
                    AdminRemoteErrorCode failCode = parseError == AdminRemoteErrorCode.None ? AdminRemoteErrorCode.InvalidParam : parseError;
                    SendFailureReceipt(sender, peekId, failCode, "指令载荷解析失败：" + (parseDetail ?? ""));
                }
                else
                {
                    DouluoPlugin.Log.LogWarning("[AdminRemote] 指令载荷解析失败且无请求 id，已丢弃：" + (parseDetail ?? ""));
                }
                return;
            }

            Player local = Player.m_localPlayer;
            string gateDetail;
            AdminRemoteErrorCode gateError = AdminRemoteRules.CheckIncomingOnTarget(
                true, local != null, request.OpCode, true, request.Confirmed, out gateDetail);
            if (gateError != AdminRemoteErrorCode.None)
            {
                SendFailureReceipt(sender, request.RequestId, gateError, gateDetail);
                return;
            }

            SoulState soul = SoulState.Ensure(local);
            bool ok;
            string detail = "";
            switch (request.OpCode)
            {
                case AdminRemoteOps.OpSwitchSoul:
                {
                    WuhunDef def = WuhunData.ById(request.WuhunId);
                    if (def == null)
                    {
                        ok = false;
                        detail = "目标武魂不存在：" + (request.WuhunId ?? "");
                        break;
                    }
                    string err;
                    bool tierOnly;
                    ok = AdminOps.RunSwitchSoul(soul, local, def, out err, out tierOnly);
                    detail = ok
                        ? (tierOnly ? "同武魂：仅重设档位（未清技能/魂环）" : "已换魂为 " + def.Id + "（技能/魂环/冷却全清）")
                        : (err ?? "换魂失败");
                    break;
                }
                case AdminRemoteOps.OpAddRing:
                    ok = AdminOps.AddRing(soul, request.Year, out detail);
                    break;
                case AdminRemoteOps.OpGrantXp:
                    // A06-e：给经验（dd_xp 同口径，目标＝收包者自己；AddExp 内部按 LevelCap 钳级并 Save）
                    ok = AdminOps.GrantXp(soul, request.XpAmount, out detail);
                    break;
                case AdminRemoteOps.OpLearnSkillsRandom:
                    ok = AdminOps.LearnSkills(soul, request.Count, request.ForceType, null, out detail);
                    break;
                case AdminRemoteOps.OpLearnSkillsByName:
                    ok = AdminOps.LearnSkills(soul, 1, null, request.SkillName, out detail);
                    break;
                case AdminRemoteOps.OpClearSkillsAll:
                    ok = AdminOps.ClearAllSkills(soul, out detail);
                    break;
                case AdminRemoteOps.OpClearSkillOne:
                {
                    string removed;
                    ok = AdminOps.RemoveSkillOne(soul, request.SkillQuery, out removed, out detail);
                    break;
                }
                default:
                    // 纵深防御：A06-a 白名单已挡住（如 op7 save_as_template）；目标端绝不执行白名单外操作。
                    ok = false;
                    detail = "操作不在远程白名单：" + AdminRemoteOps.Describe(request.OpCode);
                    break;
            }

            int ringsAbsorbed = soul != null ? soul.RingsAbsorbed : 0;
            if (ringsAbsorbed < 0) ringsAbsorbed = 0;
            if (ringsAbsorbed > SkillSlotRules.DefaultMaxSlots) ringsAbsorbed = SkillSlotRules.DefaultMaxSlots;
            int level = soul != null && soul.Level >= 1 ? soul.Level : 1;
            string wuhunId = soul != null ? (soul.SoulId ?? "") : "";

            AdminRemoteOpReceipt receipt;
            if (!ok)
            {
                receipt = AdminRemoteOpReceipt.Failure(request.RequestId, AdminRemoteErrorCode.TargetExecFailed,
                    ringsAbsorbed, level, wuhunId, string.IsNullOrEmpty(detail) ? "目标端执行失败" : detail);
                DouluoPlugin.Log.LogWarning("[AdminRemote] 远程指令执行失败 op=" + AdminRemoteOps.Describe(request.OpCode) + "：" + (receipt.Detail ?? ""));
            }
            else
            {
                string saveError;
                bool saved = TrySavePlayerProfile(out saveError);
                string fullDetail = detail ?? "";
                if (!saved && !string.IsNullOrEmpty(saveError))
                {
                    fullDetail = (fullDetail.Length > 0 ? fullDetail + "｜" : "") + "落盘失败：" + saveError;
                }
                receipt = AdminRemoteOpReceipt.Success(request.RequestId, ringsAbsorbed, level, wuhunId, saved, fullDetail);
                DouluoPlugin.Log.LogInfo("[AdminRemote] 远程指令已执行 op=" + AdminRemoteOps.Describe(request.OpCode)
                    + " saved=" + (saved ? "true" : "false") + "：" + fullDetail);
            }
            SendReceipt(sender, receipt);
        }

        /// <summary>
        /// 目标端立刻落盘（尘拍板）：成功执行后调 Game.instance.SavePlayerProfile(false)（公开方法，非 RPC 来源，
        /// 不吃 HardSaveBlock）；存档会话被禁 / 抛异常一律按失败如实回落 saved=false（不让落盘异常吞掉回执）。
        /// </summary>
        private static bool TrySavePlayerProfile(out string error)
        {
            error = null;
            try
            {
                // B4（spec §2.6）：SavePlayerProfile 时机同步强制落盘世界档案；异常由本方法既有 catch 收口。
                WorldProfileRuntime.FlushForced();
                if (Game.instance == null || Player.m_localPlayer == null)
                {
                    error = "游戏实例或本地玩家不存在";
                    return false;
                }
                if (SaveSystem.HasSessionFlag(SaveSystemSessionFlags.DontSaveCharacter))
                {
                    error = "存档会话被禁用（DontSaveCharacter）";
                    return false;
                }
                Game.instance.SavePlayerProfile(false);
                return true;
            }
            catch (Exception e)
            {
                WorldProfileRuntime.HandleHostCatch(e);
                DouluoPlugin.Log.LogWarning("[AdminRemote] 目标端落盘失败（回执 saved=false）：" + e.Message);
                error = e.Message;
                return false;
            }
        }

        private static void SendFailureReceipt(long sender, long requestId, AdminRemoteErrorCode code, string detail)
        {
            if (requestId <= 0L) return;
            int rings = 0;
            int level = 1;
            string wuhunId = "";
            Player local = Player.m_localPlayer;
            if (local != null)
            {
                SoulState soul = SoulState.Ensure(local);
                if (soul != null)
                {
                    rings = Math.Min(Math.Max(0, soul.RingsAbsorbed), SkillSlotRules.DefaultMaxSlots);
                    level = soul.Level >= 1 ? soul.Level : 1;
                    wuhunId = soul.SoulId ?? "";
                }
            }
            SendReceipt(sender, AdminRemoteOpReceipt.Failure(requestId, code, rings, level, wuhunId, detail));
        }

        private static void SendReceipt(long sender, AdminRemoteOpReceipt receipt)
        {
            string payload;
            string error;
            if (!AdminRemoteProtocol.TrySerializeReceipt(receipt, out payload, out error))
            {
                DouluoPlugin.Log.LogWarning("[AdminRemote] 回执序列化失败（丢弃）：" + (error ?? ""));
                return;
            }
            SendPackage(sender, AdminRemoteProtocol.KindOpReceipt, payload);
        }

        // ============================================================================================
        // 目标端：快照查询（kind 52）→ 只读状态快照（kind 53；含 SoulSaveCodec 已学魂技文本）
        // ============================================================================================

        private static void HandleQueryRequest(long sender, string payload)
        {
            // 门 1（安全底线，早于解析/读状态）：只认服务器 peer，否则静默丢弃。
            if (ZNet.instance == null) return;
            ZNetPeer serverPeer = ZNet.instance.GetServerPeer();
            if (serverPeer == null || sender != serverPeer.m_uid) return;

            long requestId;
            AdminRemoteErrorCode errorCode;
            string error;
            if (!AdminRemoteProtocol.TryParseQuery(payload, out requestId, out errorCode, out error))
            {
                DouluoPlugin.Log.LogWarning("[AdminRemote] 快照查询载荷不可用，已丢弃：" + (error ?? ""));
                return;
            }
            Player local = Player.m_localPlayer;
            if (local == null)
            {
                DouluoPlugin.Log.LogWarning("[AdminRemote] 收到快照查询但本机玩家不存在，已丢弃");
                return;
            }
            SoulState soul = SoulState.Ensure(local);
            SoulSaveData data = soul.ToSaveData(false);
            string cooldownSummary = AdminRemoteRules.FormatCooldownSummary(soul.Cooldowns, Time.time);
            AdminRemoteSnapshot snapshot = AdminRemoteProtocol.FromSoulData(requestId, data, cooldownSummary);
            string snapshotPayload;
            string serError = null;
            if (snapshot == null || !AdminRemoteProtocol.TrySerializeSnapshot(snapshot, out snapshotPayload, out serError))
            {
                DouluoPlugin.Log.LogWarning("[AdminRemote] 快照序列化失败，已丢弃：" + (serError ?? ""));
                return;
            }
            SendPackage(sender, AdminRemoteProtocol.KindQuerySnapshot, snapshotPayload);
        }

        // ============================================================================================
        // 房主侧：发送（准入 → 挂起 → 发 ddaop1；查询 → 发 ddaqry1）
        // ============================================================================================

        /// <summary>
        /// 房主侧下发一条远程管理指令：AdmitRequest（权限/在线/白名单/确认/限速）→ PendingTable 挂起 →
        /// 发 kind 50 ddaop1 给目标 peer。返回准入结果（Route=Remote 表示已发出；Reject 时 Error/Detail 给人话；
        /// Error=ConfirmationMissing 时面板弹现有确认浮层后带 confirmed=true 重入）。
        /// </summary>
        public static AdminRemoteAdmission TrySendRemoteOp(string targetName, string actorName, AdminRemoteOpRequest request, string auditParam, out long requestId)
        {
            requestId = 0L;
            float now = Time.time;
            bool isHost = ZNet.instance == null || ZNet.instance.IsServer();
            bool rpcReady = ZRoutedRpc.instance != null;
            Player targetPlayer = ResolveTargetPlayer(targetName);
            long targetPeerId = targetPlayer != null ? CoopSyncManager.PeerIdOf(targetPlayer) : 0L;
            bool onlineByName = AdminRemoteRules.IsTargetOnline(OnlinePlayerNames(), targetName);
            bool targetOnline = onlineByName && targetPlayer != null && targetPeerId != 0L;

            SkillRateLimitWindow window = null;
            if (targetPeerId != 0L) s_rateWindows.TryGetValue(targetPeerId, out window);

            int opCode = request != null ? request.OpCode : AdminRemoteOps.OpUnknown;
            bool paramValid = false;
            if (request != null)
            {
                request.RequestId = 1L; // 仅供准入前参数校验（占位正数；真实 id 在 TryBegin 后分配）
                AdminRemoteErrorCode validateCode;
                string validateError;
                paramValid = AdminRemoteProtocol.ValidateRequest(request, out validateCode, out validateError);
            }

            var input = new AdminRemoteGateInput
            {
                SenderIsServerPeer = isHost && rpcReady,
                ActorIsHost = isHost,
                TargetOnline = targetOnline,
                TargetName = targetName ?? "",
                LocalPlayerName = actorName ?? "",
                OpCode = opCode,
                ParamValid = paramValid,
                Confirmed = request != null && request.Confirmed,
                Window = window,
                Now = now
            };
            AdminRemoteAdmission admission = AdminRemoteRules.AdmitRequest(input);
            if (targetPeerId != 0L && input.Window != null) s_rateWindows[targetPeerId] = input.Window;
            if (admission.Route != AdminRemoteRoute.Remote) return admission;

            AdminRemotePendingRequest pending;
            string beginError;
            if (!s_pending.TryBegin(targetPeerId, opCode, auditParam ?? "", now, out pending, out beginError))
            {
                return new AdminRemoteAdmission
                {
                    Route = AdminRemoteRoute.Reject,
                    Error = AdminRemoteErrorCode.InvalidParam,
                    Detail = beginError ?? "挂起请求登记失败"
                };
            }
            request.RequestId = pending.RequestId;
            string payload;
            string serError;
            if (!AdminRemoteProtocol.TrySerializeRequest(request, out payload, out serError))
            {
                // 校验通过后序列化不应失败；失败则回滚挂起项，不留孤儿（用 TryComplete 当场配对移除，不写审计）
                AdminRemotePendingRequest rolledBack;
                AdminRemoteErrorCode rollbackCode;
                string rollbackError;
                s_pending.TryComplete(targetPeerId, pending.RequestId, now, out rolledBack, out rollbackCode, out rollbackError);
                return new AdminRemoteAdmission
                {
                    Route = AdminRemoteRoute.Reject,
                    Error = AdminRemoteErrorCode.InvalidParam,
                    Detail = "指令序列化失败：" + (serError ?? "")
                };
            }
            s_contexts[pending.RequestId] = new PendingContext
            {
                RequestId = pending.RequestId,
                TargetPeerId = targetPeerId,
                OpCode = opCode,
                TargetName = targetName ?? "",
                ActorName = actorName ?? "",
                LocalName = actorName ?? "",
                Param = auditParam ?? ""
            };
            SendPackage(targetPeerId, AdminRemoteProtocol.KindOpRequest, payload);
            requestId = pending.RequestId;
            return admission;
        }

        /// <summary>房主侧请求目标回报只读状态快照（kind 52 ddaqry1）；收到 kind 53 后缓存供 A06-c 读取。</summary>
        public static bool RequestSnapshot(string targetName, string actorName)
        {
            if (string.IsNullOrWhiteSpace(targetName)) return false;
            if (ZRoutedRpc.instance == null) return false;
            if (ZNet.instance != null && !ZNet.instance.IsServer()) return false;
            Player targetPlayer = ResolveTargetPlayer(targetName);
            if (targetPlayer == null) return false;
            long peerId = CoopSyncManager.PeerIdOf(targetPlayer);
            if (peerId == 0L) return false;
            long requestId = s_pending.AllocateRequestId();
            string payload;
            string error;
            if (!AdminRemoteProtocol.TrySerializeQuery(requestId, out payload, out error))
            {
                DouluoPlugin.Log.LogWarning("[AdminRemote] 快照查询序列化失败：" + (error ?? ""));
                return false;
            }
            s_pendingQueries[requestId] = new QueryContext
            {
                RequestId = requestId,
                TargetPeerId = peerId,
                TargetName = targetName.Trim(),
                ActorName = actorName ?? "",
                StartedAt = Time.time
            };
            SendPackage(peerId, AdminRemoteProtocol.KindQueryRequest, payload);
            return true;
        }

        // ============================================================================================
        // 房主侧：回执（kind 51）与状态快照（kind 53）——挂起表配对 → 审计（ok/failed）→ 面板提示/缓存
        // ============================================================================================

        private static void HandleOpReceipt(long sender, string payload)
        {
            AdminRemoteOpReceipt receipt;
            AdminRemoteErrorCode parseError;
            string parseDetail;
            if (!AdminRemoteProtocol.TryParseReceipt(payload, out receipt, out parseError, out parseDetail))
            {
                DouluoPlugin.Log.LogWarning("[AdminRemote] 回执载荷不可用，已丢弃：" + (parseDetail ?? ""));
                return;
            }
            AdminRemotePendingRequest completed;
            AdminRemoteErrorCode completeCode;
            string completeError;
            float now = Time.time;
            bool matched = s_pending.TryComplete(sender, receipt.RequestId, now, out completed, out completeCode, out completeError);
            if (!matched)
            {
                if (completeCode == AdminRemoteErrorCode.Timeout)
                {
                    PendingContext expiredContext;
                    if (s_contexts.TryGetValue(receipt.RequestId, out expiredContext))
                    {
                        s_contexts.Remove(receipt.RequestId);
                        WriteTimeoutAudit(expiredContext, receipt.RequestId);
                    }
                }
                else
                {
                    // 伪造/不匹配（发送者不是挂起目标 / 无挂起项）→ 丢弃，挂起项保留（A06-a 已锁）
                    DouluoPlugin.Log.LogWarning("[AdminRemote] 回执未被受理（伪造/不匹配），已丢弃：" + (completeError ?? ""));
                }
                return;
            }

            PendingContext context;
            s_contexts.TryGetValue(receipt.RequestId, out context);
            s_contexts.Remove(receipt.RequestId);
            long id = receipt.RequestId;
            WriteReceiptAudit(context, completed, receipt);
            if (context != null)
            {
                if (receipt.Ok)
                {
                    DouluoPlugin.ShowMsg("远程操作成功：" + AdminRemoteOps.Describe(context.OpCode)
                        + "｜saved=" + (receipt.Saved ? "true" : "false")
                        + (string.IsNullOrEmpty(receipt.Detail) ? "" : "｜" + receipt.Detail));
                }
                else
                {
                    DouluoPlugin.ShowMsg("远程操作失败：" + AdminRemoteRules.Describe(receipt.ErrorCode)
                        + "（" + (receipt.Detail ?? "") + "）");
                }
            }
            else
            {
                DouluoPlugin.Log.LogWarning("[AdminRemote] 回执配对成功但缺少挂起上下文（requestId=" + id + "）");
            }
        }

        private static void WriteReceiptAudit(PendingContext context, AdminRemotePendingRequest completed, AdminRemoteOpReceipt receipt)
        {
            int opCode = context != null ? context.OpCode : (completed != null ? completed.OpCode : 0);
            string actor = context != null ? context.ActorName : "";
            string targetName = context != null ? context.TargetName : "";
            string localName = context != null ? context.LocalName : actor;
            string param = context != null ? context.Param : (completed != null ? completed.Param : "");
            string result = receipt != null && receipt.Ok ? AdminAuditRules.ResultOk : AdminAuditRules.ResultFailed;
            AdminAuditLog.Log(AdminRemoteAudit.AuditOpWord(opCode), actor,
                AdminPanelRules.AuditTargetOf(targetName, localName), param, result, AdminRemoteAudit.ReceiptSummary(receipt));
        }

        private static void WriteTimeoutAudit(PendingContext context, long requestId)
        {
            if (context == null) return;
            AdminRemoteOpReceipt timeoutReceipt = AdminRemoteOpReceipt.Failure(
                requestId, AdminRemoteErrorCode.Timeout, 0, 1, "", "目标未回应（超时/断线）");
            AdminAuditLog.Log(AdminRemoteAudit.AuditOpWord(context.OpCode), context.ActorName,
                AdminPanelRules.AuditTargetOf(context.TargetName, context.LocalName), context.Param,
                AdminAuditRules.ResultFailed, AdminRemoteAudit.ReceiptSummary(timeoutReceipt));
            DouluoPlugin.ShowMsg("远程操作超时：" + AdminRemoteOps.Describe(context.OpCode)
                + "（目标「" + context.TargetName + "」未回应）");
        }

        private static void HandleQuerySnapshot(long sender, string payload)
        {
            AdminRemoteSnapshot snapshot;
            AdminRemoteErrorCode parseError;
            string parseDetail;
            if (!AdminRemoteProtocol.TryParseSnapshot(payload, out snapshot, out parseError, out parseDetail))
            {
                DouluoPlugin.Log.LogWarning("[AdminRemote] 快照载荷不可用，已丢弃：" + (parseDetail ?? ""));
                return;
            }
            QueryContext query;
            if (!s_pendingQueries.TryGetValue(snapshot.RequestId, out query))
            {
                DouluoPlugin.Log.LogWarning("[AdminRemote] 快照无匹配查询请求（requestId=" + snapshot.RequestId + "），已丢弃");
                return;
            }
            if (sender != query.TargetPeerId)
            {
                // 伪造/不匹配：不覆写缓存、不消费挂起查询（等真正目标的回包）
                DouluoPlugin.Log.LogWarning("[AdminRemote] 快照发送者不是查询目标 peer，已丢弃（缓存未动）");
                return;
            }
            s_pendingQueries.Remove(snapshot.RequestId);
            s_snapshotsByName[query.TargetName] = snapshot;
            s_snapshotsByPeer[query.TargetPeerId] = snapshot;   // A06-c：按绑定 peer 缓存（同名玩家不串）
            s_latestSnapshot = snapshot;
            s_latestSnapshotTarget = query.TargetName;
        }

        // ============================================================================================
        // 每帧拍子（DouluoDalu.Update 既有 Tick 列表里挂一次；无挂起时首行早退，零实际开销）与退世界清理
        // ============================================================================================

        /// <summary>超时回收（A06-a 挂起表 5 秒语义）：超时项写 failed 审计并提示；无挂起时首行即返回。</summary>
        public static void Tick()
        {
            if (s_pending.Count == 0 && s_pendingQueries.Count == 0) return;
            float now = Time.time;
            List<AdminRemotePendingRequest> expired = s_pending.Expire(now);
            for (int i = 0; i < expired.Count; i++)
            {
                AdminRemotePendingRequest item = expired[i];
                PendingContext context;
                if (s_contexts.TryGetValue(item.RequestId, out context))
                {
                    s_contexts.Remove(item.RequestId);
                    WriteTimeoutAudit(context, item.RequestId);
                }
            }
            if (s_pendingQueries.Count > 0)
            {
                List<long> staleQueries = null;
                foreach (KeyValuePair<long, QueryContext> kv in s_pendingQueries)
                {
                    if (now - kv.Value.StartedAt > AdminRemotePendingTable.DefaultTimeoutSeconds)
                    {
                        if (staleQueries == null) staleQueries = new List<long>();
                        staleQueries.Add(kv.Key);
                    }
                }
                if (staleQueries != null)
                {
                    for (int i = 0; i < staleQueries.Count; i++) s_pendingQueries.Remove(staleQueries[i]);
                }
            }
        }

        /// <summary>退世界整清：挂起项/上下文/限速窗/查询/快照缓存全清（A06-b 无跨世界残留）。</summary>
        public static void ResetOnExitWorld()
        {
            s_pending = new AdminRemotePendingTable();
            s_contexts.Clear();
            s_pendingQueries.Clear();
            s_rateWindows.Clear();
            s_snapshotsByName.Clear();
            s_snapshotsByPeer.Clear();
            s_latestSnapshot = null;
            s_latestSnapshotTarget = "";
        }

        // ============================================================================================
        // 玩家定位小工具（照 AdminPanel.RefreshPlayers 口径：GetAllPlayers + 玩家名 Ordinal）
        // ============================================================================================

        private static Player FindOnlineTargetPlayer(string targetName)
        {
            if (string.IsNullOrWhiteSpace(targetName)) return null;
            string want = targetName.Trim();
            List<Player> all = Player.GetAllPlayers();
            if (all == null) return null;
            for (int i = 0; i < all.Count; i++)
            {
                Player p = all[i];
                if (p == null) continue;
                if (string.Equals((p.GetPlayerName() ?? "").Trim(), want, StringComparison.Ordinal)) return p;
            }
            return null;
        }

        private static List<string> OnlinePlayerNames()
        {
            var names = new List<string>();
            List<Player> all = Player.GetAllPlayers();
            if (all == null) return names;
            for (int i = 0; i < all.Count; i++)
            {
                Player p = all[i];
                if (p == null) continue;
                string name = p.GetPlayerName();
                if (!string.IsNullOrEmpty(name)) names.Add(name);
            }
            return names;
        }
    }
}
