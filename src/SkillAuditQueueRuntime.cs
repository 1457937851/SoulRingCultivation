using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace DouluoDalu
{
    // ============================================================================================
    // forge-audit（技能审核队列）§4.3：RPC 层 + 服务器读写 + 审核动作。
    //
    // 分层：核心纯函数在 SkillAuditQueueRules（codec/入队护栏/审核动作/列表整形/上限常量，零 Unity、零 catch）；
    //       本类是唯一碰原版符号（ZNet / ZRoutedRpc / ZPackage / ZSteamSocket / World / File）的宿主层。
    //
    // 协议（单 RPC 名 DdSkillRegistryAudit，kind 分派，未知 kind 忽略不报错；载荷 ZPackage）：
    //   1 AuditListRequest   客→服  无
    //   2 AuditListReply     服→客  条目元数据 JSON 数组(string) + truncated(bool)
    //   3 AuditDefRequest    客→服  skill_id(string)
    //   4 AuditDefReply      服→客  skill_id(string) + status(string pending/reviewed/missing)
    //                              + 元数据 JSON(string) + 定义 JSON(string ≤16KB，reviewed/missing 为空串)
    //   5 AuditActionRequest 客→服  reqId(long) + skill_id(string) + action(int 0=通过/1=拒绝)
    //                              + shared(bool) + reason(string ≤200 截断)
    //   6 AuditActionReply   服→客  reqId(long) + ok(bool) + code(string 机读) + reasonZh(string 人话)
    //
    // 服务器授权（每 kind 收包先判）：
    //   · ZNet.instance.IsServer() 否则丢弃；
    //   · kind 1/3：peer 存在即可（列表自过滤、定义体限本人/admin）；
    //   · kind 5：GetAdminList().Contains(peer.m_socket.GetHostName())（ZSteamSocket 后端护栏，护栏不过 fail-closed 拒）
    //     ＋每 peer 独立滑窗限速（数值口径复用 RegistryWritesPerMinute，窗口独立）。
    // 房主/单人本地直调路径与 RPC 路径共用核心纯函数（防双份语义漂移）。
    // 审核动作崩溃收敛顺序铁律（spec §4.5）：先写注册表成功（TryWriteThroughGovernance 内含 CommitServerWrite）→
    // 后改队列（删 pending + push reviewed）。反序会产生「队列已审、注册表无」假绿半态。
    // ============================================================================================

    public static class SkillAuditQueueRuntime
    {
        /// <summary>审核队列 RPC 名（spec §4.3；新 RPC = 换包边界类②，发布单统一 bump）。</summary>
        public const string RpcName = "DdSkillRegistryAudit";

        private const int KindListRequest = 1;
        private const int KindListReply = 2;
        private const int KindDefRequest = 3;
        private const int KindDefReply = 4;
        private const int KindActionRequest = 5;
        private const int KindActionReply = 6;

        /// <summary>审核动作码：通过。</summary>
        private const int ActionApprove = 0;
        /// <summary>审核动作码：拒绝。</summary>
        private const int ActionReject = 1;

        // kind 6 回执机读码
        private const string CodeOk = "ok";
        private const string CodeNotAdmin = "not_admin";
        private const string CodeNotFound = "not_found";
        private const string CodeRateLimited = "rate_limited";
        private const string CodeRejected = "rejected"; // 治理闸拒（pending 保留，服主可改判/等玩家重投）

        /// <summary>拒绝原因截断上限（字符；spec §4.3 reason ≤200 截断）。</summary>
        private const int MaxReasonChars = 200;

        private const string StatusPending = "pending";
        private const string StatusReviewed = "reviewed";
        private const string StatusMissing = "missing";

        private static readonly Encoding s_utf8NoBom = new UTF8Encoding(false);
        private const string LogPrefix = "[Audit] ";

        // ---- 服务器侧队列状态（仅服务器进程使用；客机恒 null） ----
        private static AuditQueueDocument s_queue;
        private static string s_queuePath;
        // kind 5 审核动作每 peer 独立滑窗（数值口径复用 RegistryWritesPerMinute，窗口独立）
        private static readonly Dictionary<long, SkillRateLimitWindow> s_actionWindows = new Dictionary<long, SkillRateLimitWindow>();
        // 房主/单人本地直调滑窗（与写服务 s_writeWindow 独立）
        private static SkillRateLimitWindow s_localActionWindow;

        // ---- 客户端接收态（UI 读；seq 单调递增用于检测变化） ----
        private static string s_listJson = "";
        private static bool s_listTruncated;
        private static long s_listSeq;
        private static string s_detailSkillId = "";
        private static string s_detailStatus = "";
        private static string s_detailMetadataJson = "";
        private static string s_detailDefJson = "";
        private static long s_detailSeq;
        private static long s_actionReqId;
        private static bool s_actionOk;
        private static string s_actionCode = "";
        private static string s_actionReasonZh = "";
        private static long s_actionSeq;
        private static long s_nextReqId;

        // ============================================================================================
        // 客户端接收态读取（UI 层消费；本类只定义 wire 格式，不做解析成对象——解析归 UI 层）
        // ============================================================================================

        public static bool HasListReply { get { return s_listSeq > 0; } }
        public static long ListSequence { get { return s_listSeq; } }
        public static string LatestListJson { get { return s_listJson; } }
        public static bool LatestListTruncated { get { return s_listTruncated; } }

        public static long DetailSequence { get { return s_detailSeq; } }
        public static string LatestDetailSkillId { get { return s_detailSkillId; } }
        public static string LatestDetailStatus { get { return s_detailStatus; } }
        public static string LatestDetailMetadataJson { get { return s_detailMetadataJson; } }
        public static string LatestDetailDefJson { get { return s_detailDefJson; } }

        public static long ActionSequence { get { return s_actionSeq; } }
        public static long LatestActionReqId { get { return s_actionReqId; } }
        public static bool LatestActionOk { get { return s_actionOk; } }
        public static string LatestActionCode { get { return s_actionCode; } }
        public static string LatestActionReasonZh { get { return s_actionReasonZh; } }

        // ============================================================================================
        // 生命周期（由 CoopSyncManager.EnsureWorldRpcs / ResetOnExitWorld 挂载）
        // ============================================================================================

        /// <summary>服务端进世界建册一次（与 EnsureWorldRegistry 时机对齐；非服务器直接返回）。</summary>
        public static void EnsureWorldQueue()
        {
            s_queue = null;
            s_queuePath = null;
            s_actionWindows.Clear();
            s_localActionWindow = null;
            ResetClientState();
            try
            {
                if (ZNet.instance == null || !ZNet.instance.IsServer()) return;

                string path = ResolveQueuePath();
                if (string.IsNullOrEmpty(path))
                {
                    LogWarning("世界存档路径不可用（云端存档/路径异常）→ 审核队列不可用");
                    return;
                }
                s_queuePath = path;
                if (File.Exists(path)) LoadQueue(path);
                else s_queue = new AuditQueueDocument();
            }
            catch (Exception e)
            {
                s_queue = null;
                LogWarning("审核队列建册失败（回落不可用）：" + e.Message);
            }
        }

        /// <summary>退世界/断线：清队列状态（下次进世界重新建册）。</summary>
        public static void ResetOnExitWorld()
        {
            s_queue = null;
            s_queuePath = null;
            s_actionWindows.Clear();
            s_localActionWindow = null;
            ResetClientState();
        }

        private static void ResetClientState()
        {
            s_listJson = "";
            s_listTruncated = false;
            s_listSeq = 0;
            s_detailSkillId = "";
            s_detailStatus = "";
            s_detailMetadataJson = "";
            s_detailDefJson = "";
            s_detailSeq = 0;
            s_actionReqId = 0L;
            s_actionOk = false;
            s_actionCode = "";
            s_actionReasonZh = "";
            s_actionSeq = 0;
            s_nextReqId = 0L;
        }

        /// <summary>服务器侧队列懒加载兜底（确保 s_queue 非空；非服务器 / 建册失败返回 false）。</summary>
        private static bool EnsureQueueReady()
        {
            if (ZNet.instance == null || !ZNet.instance.IsServer()) return false;
            if (s_queue != null) return true;
            EnsureWorldQueue();
            return s_queue != null;
        }

        // ============================================================================================
        // 投稿分叉（由 SkillRegistrySyncRuntime.HandleSubmitRequest 调用；服务器侧）
        // ============================================================================================

        /// <summary>
        /// 服务器侧 admin 判定（spec §2.6 口径）：GetAdminList() 与裸 SteamID64 求交。
        /// 复用 <see cref="WorldIdentityHost.ResolvePeer"/>（全 src 唯一碰 peer.m_socket / ZSteamSocket 的合法宿主，
        /// 源码锁 Host_IsOnlyPlaceTouching_UserInfo_SteamSocket_SocketAccess 钉死）：
        ///   · 仅 Steamworks 后端 + ZSteamSocket + 合法 SteamID64 ⇒ token.Trusted=true（等价于 ZSteamSocket 后端护栏）；
        ///   · token.Token = "steam:" + 裸 SteamID64；adminlist.txt 存裸 SteamID64 ⇒ 剥 "steam:" 前缀求交。
        /// fail-closed：非 trusted（PlayFab / 退化档 / 空 hostname / 未就绪）一律拒。零 catch（全空判）。
        /// </summary>
        public static bool IsPeerAdmin(ZNetPeer peer)
        {
            if (peer == null) return false;
            WorldIdentityRules.WorldIdentityToken token = WorldIdentityHost.ResolvePeer(peer);
            if (!token.Resolved || !token.Trusted || string.IsNullOrEmpty(token.Token)) return false;
            string digits = token.Token.Length > WorldIdentityRules.TokenSteamPrefix.Length
                ? token.Token.Substring(WorldIdentityRules.TokenSteamPrefix.Length)
                : "";
            if (string.IsNullOrEmpty(digits)) return false;
            List<string> adminList = ZNet.instance != null ? ZNet.instance.GetAdminList() : null;
            return adminList != null && adminList.Contains(digits);
        }

        /// <summary>
        /// 服务器侧入待审队列（投稿分叉「普通玩家 + 服主审查开」路径）：
        ///   · 队列 pending 覆写护栏：同 skill_id 已有人待审且非本人 ⇒ 拒（防顶掉他人待审稿）；
        ///   · def.OwnerId 清空（最终归属在审核通过时由 ResolveAuditOwner 覆盖，此处不落定）；
        ///   · SkillAuditQueueRules.TryEnqueue 入队（含满 100 拒、重复 id upsert、空归属 fail-closed）；
        ///   · 原子落盘（失败只告警，内存态本会话仍有效）。
        /// 返回 false 时 <paramref name="reasonZh"/> 是人话拒绝原因。
        /// </summary>
        public static bool TryEnqueueSubmission(SkillDefV3 def, string submitterName, string submitterOwner, out string reasonZh)
        {
            reasonZh = "";
            if (def == null || string.IsNullOrEmpty(def.SkillId)) { reasonZh = "待审定义为空"; return false; }
            if (string.IsNullOrEmpty(submitterOwner)) { reasonZh = SkillOwnerStampRules.EmptyOwnerRejectZh; return false; }
            if (!EnsureQueueReady()) { reasonZh = "审核队列不可用"; return false; }

            AuditPendingEntry existingPending = FindPending(def.SkillId);
            if (existingPending != null && !string.Equals(existingPending.SubmitterOwner ?? "", submitterOwner, StringComparison.Ordinal))
            {
                reasonZh = "这是别人的待审技能（请先点「复制为自定义」生成自己的副本）";
                return false;
            }

            def.OwnerId = ""; // 不信任/不落定载荷 owner：最终归属在审核通过时服务器覆盖
            string error;
            if (!SkillAuditQueueRules.TryEnqueue(s_queue, def, submitterName, submitterOwner, UnixNow(), out error))
            {
                reasonZh = error ?? SkillAuditQueueRules.QueueFullReason;
                return false;
            }
            SaveQueue();
            return true;
        }

        // ============================================================================================
        // RPC 入口（照 SkillRegistrySyncRuntime.OnRpcSubmit 范式：try/catch 收口、未知 kind 忽略不报错）
        // ============================================================================================

        public static void OnRpcAudit(long sender, ZPackage pkg)
        {
            try
            {
                if (pkg == null) return;
                int kind = pkg.ReadInt();
                if (kind == KindListRequest) HandleListRequest(sender, pkg);
                else if (kind == KindListReply) HandleListReply(pkg);
                else if (kind == KindDefRequest) HandleDefRequest(sender, pkg);
                else if (kind == KindDefReply) HandleDefReply(pkg);
                else if (kind == KindActionRequest) HandleActionRequest(sender, pkg);
                else if (kind == KindActionReply) HandleActionReply(pkg);
                // 未知 kind：忽略不报错（旧端/新端混跑不炸）
            }
            catch (Exception e)
            {
                LogWarning("审核包处理失败：" + e.Message);
            }
        }

        // ============================================================================================
        // 服务器侧处理（kind 1/3/5 → 2/4/6 回执）
        // ============================================================================================

        private static void HandleListRequest(long sender, ZPackage pkg)
        {
            if (ZNet.instance == null || !ZNet.instance.IsServer()) return;
            ZNetPeer peer = GetPeer(sender);
            if (peer == null) return; // 来源不是已连接玩家：不回执（与投稿链同口径）

            bool isAdmin = IsPeerAdmin(peer);
            string viewerOwner = SkillOwnerIdentity.PeerOwnerId(peer); // 非 admin 仅本人
            List<AuditListItem> visible = SkillAuditQueueRules.FilterVisible(s_queue, isAdmin, viewerOwner);
            bool truncated;
            string json = SkillAuditQueueRules.SerializeItemsTruncated(visible, SkillRegistryLimits.MaxChunkBytes, out truncated);

            var reply = new ZPackage();
            reply.Write(KindListReply);
            reply.Write(json);
            reply.Write(truncated);
            ZRoutedRpc.instance.InvokeRoutedRPC(sender, RpcName, reply);
        }

        private static void HandleDefRequest(long sender, ZPackage pkg)
        {
            if (ZNet.instance == null || !ZNet.instance.IsServer()) return;
            string skillId = pkg.ReadString();
            ZNetPeer peer = GetPeer(sender);
            if (peer == null) { SendDefMissing(sender, skillId); return; }

            AuditListItem item;
            SkillDefV3 def;
            string status;
            if (!TryFindDetail(skillId, out item, out def, out status))
            {
                SendDefMissing(sender, skillId);
                return;
            }

            // 权限：admin 或本人（submitter_owner == PeerOwnerId）；否则按缺失回（不泄露他人条目存在性）
            bool isAdmin = IsPeerAdmin(peer);
            string viewerOwner = SkillOwnerIdentity.PeerOwnerId(peer);
            if (!isAdmin && !string.Equals(item.SubmitterOwner ?? "", viewerOwner ?? "", StringComparison.Ordinal))
            {
                SendDefMissing(sender, skillId);
                return;
            }

            // 覆写批准勾选初始值（spec §4.5 坑 8）：pending 条目把现注册表 owner 带给 UI（空=已共享⇒默认勾）
            string existingOwner = "";
            if (status == StatusPending)
            {
                SkillRegistrySyncRuntime.TryGetServerDefinitionOwner(skillId, out existingOwner);
            }

            string metadataJson = BuildDetailMetadata(item, existingOwner);
            string defJson = "";
            if (status == StatusPending && def != null)
            {
                if (!TrySerializeDefJson(def, out defJson)) defJson = "";
            }

            var reply = new ZPackage();
            reply.Write(KindDefReply);
            reply.Write(skillId ?? "");
            reply.Write(status);
            reply.Write(metadataJson);
            reply.Write(defJson);
            ZRoutedRpc.instance.InvokeRoutedRPC(sender, RpcName, reply);
        }

        private static void HandleActionRequest(long sender, ZPackage pkg)
        {
            if (ZNet.instance == null || !ZNet.instance.IsServer()) return;
            if (sender <= 0L) return;

            long reqId = pkg.ReadLong();
            string skillId = pkg.ReadString();
            int action = pkg.ReadInt();
            bool shared = pkg.ReadBool();
            string reason = TruncateReason(pkg.ReadString());

            ZNetPeer peer = GetPeer(sender);
            if (peer == null)
            {
                SendActionReply(sender, reqId, false, CodeNotAdmin, "来源不是已连接玩家");
                return;
            }
            string reviewerName = peer.m_playerName ?? "";

            if (!IsPeerAdmin(peer))
            {
                DdGovernanceAudit.Log("audit_action_denied", reviewerName, skillId, skillId, "denied", "非管理员");
                SendActionReply(sender, reqId, false, CodeNotAdmin, "只有服主/管理员可以审核");
                return;
            }

            if (!EnsureQueueReady())
            {
                SendActionReply(sender, reqId, false, CodeRejected, "审核队列不可用");
                return;
            }

            SkillRateLimitWindow window;
            if (!s_actionWindows.TryGetValue(sender, out window)) window = null;
            var limits = SkillGovernanceConfig.Limits();

            if (action == ActionApprove)
            {
                AuditPendingEntry pending = FindPending(skillId);
                if (pending == null)
                {
                    s_actionWindows[sender] = window;
                    SendActionReply(sender, reqId, false, CodeNotFound, "待审队列中没有该技能");
                    return;
                }
                string reasonZh;
                bool rateLimited;
                bool ok = ApprovePending(pending, shared, reviewerName, ref window, out reasonZh, out rateLimited);
                s_actionWindows[sender] = window;
                if (!ok)
                {
                    DdGovernanceAudit.Log("audit_action_denied", reviewerName, skillId, skillId,
                        rateLimited ? "rate_limited" : "denied", reasonZh);
                    SendActionReply(sender, reqId, false, rateLimited ? CodeRateLimited : CodeRejected, reasonZh);
                    return;
                }
                SendActionReply(sender, reqId, true, CodeOk, "已通过并进入世界注册表，全服同步");
                return;
            }

            if (action == ActionReject)
            {
                if (!SkillRateLimitRules.Admit(ref window, Time.time, limits.RegistryWritesPerMinute, 60f))
                {
                    s_actionWindows[sender] = window;
                    DdGovernanceAudit.Log("audit_action_denied", reviewerName, skillId, skillId, "rate_limited", "限速");
                    SendActionReply(sender, reqId, false, CodeRateLimited, "操作太频繁，请稍后再试");
                    return;
                }
                s_actionWindows[sender] = window;

                AuditPendingEntry pending = FindPending(skillId);
                if (pending == null)
                {
                    SendActionReply(sender, reqId, false, CodeNotFound, "待审队列中没有该技能");
                    return;
                }
                string rejectReason;
                if (!RejectPending(pending, reviewerName, reason, out rejectReason))
                {
                    SendActionReply(sender, reqId, false, CodeRejected, rejectReason);
                    return;
                }
                SendActionReply(sender, reqId, true, CodeOk, "已拒绝");
                return;
            }

            SendActionReply(sender, reqId, false, CodeRejected, "未知审核动作");
        }

        // ============================================================================================
        // 客户端侧处理（kind 2/4/6 回执解析入接收态；解析成对象归 UI 层）
        // ============================================================================================

        private static void HandleListReply(ZPackage pkg)
        {
            string json = pkg.ReadString();
            bool truncated = pkg.ReadBool();
            s_listJson = json ?? "";
            s_listTruncated = truncated;
            s_listSeq++;
        }

        private static void HandleDefReply(ZPackage pkg)
        {
            string skillId = pkg.ReadString();
            string status = pkg.ReadString();
            string metadataJson = pkg.ReadString();
            string defJson = pkg.ReadString();
            s_detailSkillId = skillId ?? "";
            s_detailStatus = status ?? "";
            s_detailMetadataJson = metadataJson ?? "";
            s_detailDefJson = defJson ?? "";
            s_detailSeq++;
        }

        private static void HandleActionReply(ZPackage pkg)
        {
            long reqId = pkg.ReadLong();
            bool ok = pkg.ReadBool();
            string code = pkg.ReadString();
            string reasonZh = pkg.ReadString();
            s_actionReqId = reqId;
            s_actionOk = ok;
            s_actionCode = code ?? "";
            s_actionReasonZh = reasonZh ?? "";
            s_actionSeq++;
        }

        // ============================================================================================
        // 客户端发送（客→服 kind 1/3/5；UI 层调用。host/单人走本地直调，不经 RPC）
        // ============================================================================================

        public static void RequestList()
        {
            try
            {
                if (ZNet.instance == null || ZRoutedRpc.instance == null) return;
                if (ZNet.instance.IsServer()) return;
                long serverPeer = ServerPeerId();
                if (serverPeer == 0L) return;
                var pkg = new ZPackage();
                pkg.Write(KindListRequest);
                ZRoutedRpc.instance.InvokeRoutedRPC(serverPeer, RpcName, pkg);
            }
            catch (Exception e)
            {
                LogWarning("列表请求发送失败：" + e.Message);
            }
        }

        public static void RequestDef(string skillId)
        {
            try
            {
                if (ZNet.instance == null || ZRoutedRpc.instance == null) return;
                if (ZNet.instance.IsServer()) return;
                long serverPeer = ServerPeerId();
                if (serverPeer == 0L) return;
                var pkg = new ZPackage();
                pkg.Write(KindDefRequest);
                pkg.Write(skillId ?? "");
                ZRoutedRpc.instance.InvokeRoutedRPC(serverPeer, RpcName, pkg);
            }
            catch (Exception e)
            {
                LogWarning("定义详情请求发送失败：" + e.Message);
            }
        }

        /// <summary>发送审核动作；返回 false = 未发包（离线/服务器/载荷非法）。成功时 <paramref name="reqId"/> 供配对回执。</summary>
        public static bool RequestAction(string skillId, bool approve, bool shared, string reason, out long reqId)
        {
            reqId = 0L;
            try
            {
                if (ZNet.instance == null || ZRoutedRpc.instance == null) return false;
                if (ZNet.instance.IsServer()) return false;
                long serverPeer = ServerPeerId();
                if (serverPeer == 0L) return false;
                reqId = NextReqId();
                var pkg = new ZPackage();
                pkg.Write(KindActionRequest);
                pkg.Write(reqId);
                pkg.Write(skillId ?? "");
                pkg.Write(approve ? ActionApprove : ActionReject);
                pkg.Write(shared);
                pkg.Write(TruncateReason(reason));
                ZRoutedRpc.instance.InvokeRoutedRPC(serverPeer, RpcName, pkg);
                return true;
            }
            catch (Exception e)
            {
                LogWarning("审核动作请求发送失败：" + e.Message);
                return false;
            }
        }

        // ============================================================================================
        // 房主/单人本地直调路径（与 RPC 路径共用核心纯函数，防双份语义漂移）
        // ============================================================================================

        /// <summary>本地直读可见列表（host/单人 = admin，全量）。空/未就绪返回空列表。</summary>
        public static List<AuditListItem> ListVisibleLocal()
        {
            if (s_queue == null) return new List<AuditListItem>();
            return SkillAuditQueueRules.FilterVisible(s_queue, true, "");
        }

        /// <summary>本地直读详情（host/单人 = admin）。返回 false = 无此条目（或队列未就绪）。</summary>
        public static bool TryGetDetailLocal(string skillId, out AuditListItem item, out SkillDefV3 def, out string status)
        {
            item = null;
            def = null;
            status = StatusMissing;
            if (s_queue == null) return false;
            return TryFindDetail(skillId, out item, out def, out status);
        }

        /// <summary>本地直调「通过」（host/单人）。返回 false 时 <paramref name="reasonZh"/> 是人话原因。</summary>
        public static bool TryApproveLocal(string skillId, bool shared, out string reasonZh)
        {
            reasonZh = "";
            if (ZNet.instance == null || !ZNet.instance.IsServer()) { reasonZh = "只有房主可以审核"; return false; }
            if (!EnsureQueueReady()) { reasonZh = "审核队列不可用"; return false; }
            AuditPendingEntry pending = FindPending(skillId);
            if (pending == null) { reasonZh = "待审队列中没有该技能"; return false; }
            bool rateLimited;
            return ApprovePending(pending, shared, LocalActorName(), ref s_localActionWindow, out reasonZh, out rateLimited);
        }

        /// <summary>本地直调「拒绝」（host/单人）。返回 false 时 <paramref name="reasonZh"/> 是人话原因。</summary>
        public static bool TryRejectLocal(string skillId, string reason, out string reasonZh)
        {
            reasonZh = "";
            if (ZNet.instance == null || !ZNet.instance.IsServer()) { reasonZh = "只有房主可以审核"; return false; }
            if (!EnsureQueueReady()) { reasonZh = "审核队列不可用"; return false; }
            AuditPendingEntry pending = FindPending(skillId);
            if (pending == null) { reasonZh = "待审队列中没有该技能"; return false; }
            var limits = SkillGovernanceConfig.Limits();
            if (!SkillRateLimitRules.Admit(ref s_localActionWindow, Time.time, limits.RegistryWritesPerMinute, 60f))
            {
                reasonZh = "操作太频繁，请稍后再试";
                return false;
            }
            return RejectPending(pending, LocalActorName(), TruncateReason(reason), out reasonZh);
        }

        // ============================================================================================
        // 审核动作核心（RPC 路径与本地直调共用；顺序铁律见 ApprovePending）
        // ============================================================================================

        /// <summary>
        /// 通过：队列记录取 def → owner 归属覆盖（ResolveAuditOwner）→ TryWriteThroughGovernance（治理闸复判 + 写窗限速 +
        /// 入册 + 本地库写回）→ **成功才改队列**（删 pending + push reviewed(approved)）。
        /// 治理闸拒/限速 ⇒ 返回 false + 人话，pending 保留（服主可改判拒绝或等玩家改稿重投）。
        /// <para>
        /// <b>崩溃收敛顺序铁律（spec §4.5）</b>：先写注册表成功（TryWriteThroughGovernance 内含 CommitServerWrite）→
        /// 后改队列（RemovePending + AppendReviewed）。反序会产生「队列已审、注册表无」假绿半态；正序半崩态（注册表已写、
        /// 队列仍 pending）由覆写批准幂等收敛，无需修复扫描器。
        /// </para>
        /// </summary>
        private static bool ApprovePending(AuditPendingEntry pending, bool shared, string reviewerName,
                                           ref SkillRateLimitWindow window, out string reasonZh, out bool rateLimited)
        {
            reasonZh = "";
            rateLimited = false;
            if (pending == null || pending.Def == null) { reasonZh = "待审条目为空"; return false; }

            pending.Def.OwnerId = SkillAuditQueueRules.ResolveAuditOwner(pending, shared);
            var limits = SkillGovernanceConfig.Limits();
            var result = SkillRegistryWriteService.TryWriteThroughGovernance(pending.Def, ref window, limits);
            if (!result.Accepted)
            {
                reasonZh = result.ReasonZh ?? "写入注册表被拒";
                rateLimited = result.FailureCode == SkillCastFailure.RateLimited;
                return false; // pending 保留
            }

            // 注册表已成功 → 改队列（顺序铁律：此处才允许动队列）
            string skillId = pending.Def.SkillId;
            SkillAuditQueueRules.RemovePending(s_queue, skillId);
            SkillAuditQueueRules.AppendReviewed(s_queue, SkillAuditQueueRules.Approve(pending, reviewerName, UnixNow(), shared));
            SaveQueue();
            DdGovernanceAudit.Log("audit_approved", reviewerName, skillId, skillId, "approved",
                "shared=" + (shared ? "true" : "false"));
            return true;
        }

        /// <summary>拒绝：删 pending + push reviewed(rejected, reason)，不碰注册表。</summary>
        private static bool RejectPending(AuditPendingEntry pending, string reviewerName, string reason, out string reasonZh)
        {
            reasonZh = "";
            if (pending == null || pending.Def == null) { reasonZh = "待审条目为空"; return false; }
            string skillId = pending.Def.SkillId;
            SkillAuditQueueRules.RemovePending(s_queue, skillId);
            SkillAuditQueueRules.AppendReviewed(s_queue, SkillAuditQueueRules.Reject(pending, reviewerName, UnixNow(), reason));
            SaveQueue();
            DdGovernanceAudit.Log("audit_rejected", reviewerName, skillId, skillId, "rejected", reason ?? "");
            return true;
        }

        // ============================================================================================
        // 队列读写
        // ============================================================================================

        private static void LoadQueue(string path)
        {
            string json = File.ReadAllText(path, s_utf8NoBom);
            AuditQueueDocument doc;
            string error;
            if (!SkillAuditQueueRules.TryParse(json, out doc, out error))
            {
                // 损坏队列：备份保留原始字节（可人工修复），本轮按空队列跑，绝不静默覆盖
                TryCorruptBackup(path);
                s_queue = new AuditQueueDocument();
                LogWarning("审核队列解析失败，已备份 .bak 并按空队列运行：" + (error ?? ""));
                return;
            }
            s_queue = doc;
        }

        private static void SaveQueue()
        {
            try
            {
                if (s_queue == null || string.IsNullOrEmpty(s_queuePath)) return;
                SkillForgeLibraryFile.AtomicWrite(s_queuePath, SkillAuditQueueRules.Serialize(s_queue), s_utf8NoBom);
            }
            catch (Exception e)
            {
                // 落盘失败只告警不回滚内存：内存态本会话仍有效，重启后收敛
                LogWarning("审核队列落盘失败（内存态保持）：" + e.Message);
            }
        }

        private static void TryCorruptBackup(string path)
        {
            try
            {
                string backup = SkillAuditQueueRules.ResolveQueueBackupPath(path);
                if (!string.IsNullOrEmpty(backup)) File.Copy(path, backup, true);
            }
            catch (Exception e)
            {
                LogWarning("审核队列备份失败（继续）：" + e.Message);
            }
        }

        // ============================================================================================
        // 查找 / 整形 / 序列化
        // ============================================================================================

        private static AuditPendingEntry FindPending(string skillId)
        {
            if (s_queue == null || s_queue.Pending == null || string.IsNullOrEmpty(skillId)) return null;
            for (int i = 0; i < s_queue.Pending.Count; i++)
            {
                var e = s_queue.Pending[i];
                if (e != null && e.Def != null && string.Equals(e.Def.SkillId ?? "", skillId, StringComparison.Ordinal)) return e;
            }
            return null;
        }

        private static AuditReviewedRecord FindReviewed(string skillId)
        {
            if (s_queue == null || s_queue.Reviewed == null || string.IsNullOrEmpty(skillId)) return null;
            for (int i = 0; i < s_queue.Reviewed.Count; i++)
            {
                var r = s_queue.Reviewed[i];
                if (r != null && string.Equals(r.SkillId ?? "", skillId, StringComparison.Ordinal)) return r;
            }
            return null;
        }

        private static bool TryFindDetail(string skillId, out AuditListItem item, out SkillDefV3 def, out string status)
        {
            item = null;
            def = null;
            status = StatusMissing;
            AuditPendingEntry pending = FindPending(skillId);
            if (pending != null)
            {
                item = PendingItem(pending);
                def = pending.Def;
                status = StatusPending;
                return true;
            }
            AuditReviewedRecord reviewed = FindReviewed(skillId);
            if (reviewed != null)
            {
                item = ReviewedItem(reviewed);
                def = null;
                status = StatusReviewed;
                return true;
            }
            return false;
        }

        private static AuditListItem PendingItem(AuditPendingEntry p)
        {
            var item = new AuditListItem { IsReviewed = false };
            item.SkillId = p.Def != null ? p.Def.SkillId : "";
            item.Name = p.Def != null ? p.Def.Name : "";
            item.SubmitterName = p.SubmitterName;
            item.SubmitterOwner = p.SubmitterOwner;
            item.SubmitUnix = p.SubmitUnix;
            return item;
        }

        private static AuditListItem ReviewedItem(AuditReviewedRecord r)
        {
            var item = new AuditListItem { IsReviewed = true };
            item.SkillId = r.SkillId;
            item.Name = r.Name;
            item.SubmitterName = r.SubmitterName;
            item.SubmitterOwner = r.SubmitterOwner;
            item.SubmitUnix = r.SubmitUnix;
            item.Result = r.Result;
            item.ReviewUnix = r.ReviewUnix;
            item.ReviewerName = r.ReviewerName;
            item.Reason = r.Reason;
            item.Shared = r.Shared;
            return item;
        }

        private static string BuildDetailMetadata(AuditListItem item, string existingOwner)
        {
            if (item == null) return "{}";
            var pairs = new List<KeyValuePair<string, string>>(item.IsReviewed ? 11 : 7);
            pairs.Add(new KeyValuePair<string, string>("is_reviewed", item.IsReviewed ? "true" : "false"));
            pairs.Add(new KeyValuePair<string, string>("skill_id", MiniJson.Str(item.SkillId)));
            pairs.Add(new KeyValuePair<string, string>("name", MiniJson.Str(item.Name)));
            pairs.Add(new KeyValuePair<string, string>("submitter_name", MiniJson.Str(item.SubmitterName)));
            pairs.Add(new KeyValuePair<string, string>("submitter_owner", MiniJson.Str(item.SubmitterOwner)));
            pairs.Add(new KeyValuePair<string, string>("submit_unix", item.SubmitUnix.ToString(CultureInfo.InvariantCulture)));
            if (item.IsReviewed)
            {
                pairs.Add(new KeyValuePair<string, string>("result", MiniJson.Str(item.Result)));
                pairs.Add(new KeyValuePair<string, string>("review_unix", item.ReviewUnix.ToString(CultureInfo.InvariantCulture)));
                pairs.Add(new KeyValuePair<string, string>("reviewer_name", MiniJson.Str(item.ReviewerName)));
                pairs.Add(new KeyValuePair<string, string>("reason", MiniJson.Str(item.Reason)));
                pairs.Add(new KeyValuePair<string, string>(SkillAuditQueueRules.SharedFieldKey, item.Shared ? "true" : "false"));
            }
            else
            {
                // 覆写批准勾选初始值（spec §4.5）：现注册表 owner 空=已共享⇒默认勾
                pairs.Add(new KeyValuePair<string, string>("existing_owner", MiniJson.Str(existingOwner ?? "")));
            }
            return MiniJson.WriteObject(pairs);
        }

        private static bool TrySerializeDefJson(SkillDefV3 def, out string json)
        {
            json = "";
            try
            {
                json = SkillDefV3Json.Serialize(def);
                return true;
            }
            catch (ArgumentException e)
            {
                LogWarning("待审定义序列化失败（NaN/Inf？）：" + e.Message);
                return false;
            }
        }

        private static void SendDefMissing(long target, string skillId)
        {
            try
            {
                var reply = new ZPackage();
                reply.Write(KindDefReply);
                reply.Write(skillId ?? "");
                reply.Write(StatusMissing);
                reply.Write("{}");
                reply.Write("");
                ZRoutedRpc.instance.InvokeRoutedRPC(target, RpcName, reply);
            }
            catch (Exception e)
            {
                LogWarning("定义缺失回执发送失败：" + e.Message);
            }
        }

        private static void SendActionReply(long target, long reqId, bool ok, string code, string reasonZh)
        {
            try
            {
                var reply = new ZPackage();
                reply.Write(KindActionReply);
                reply.Write(reqId);
                reply.Write(ok);
                reply.Write(code ?? "");
                reply.Write(reasonZh ?? "");
                ZRoutedRpc.instance.InvokeRoutedRPC(target, RpcName, reply);
            }
            catch (Exception e)
            {
                LogWarning("审核动作回执发送失败：" + e.Message);
            }
        }

        // ============================================================================================
        // 工具
        // ============================================================================================

        private static ZNetPeer GetPeer(long sender)
        {
            try
            {
                return ZNet.instance.GetPeer(sender);
            }
            catch (Exception e)
            {
                LogWarning("审核来源 peer 解析失败（按无效处理）：" + e.Message);
                return null;
            }
        }

        private static long ServerPeerId()
        {
            if (ZNet.instance == null) return 0L;
            var sp = ZNet.instance.GetServerPeer();
            return sp != null ? sp.m_uid : 0L;
        }

        private static long NextReqId()
        {
            s_nextReqId++;
            if (s_nextReqId <= 0L) s_nextReqId = 1L;
            return s_nextReqId;
        }

        private static string TruncateReason(string reason)
        {
            if (string.IsNullOrEmpty(reason)) return "";
            return reason.Length <= MaxReasonChars ? reason : reason.Substring(0, MaxReasonChars);
        }

        private static long UnixNow()
        {
            return DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        }

        private static string LocalActorName()
        {
            try
            {
                if (Player.m_localPlayer != null)
                {
                    string name = Player.m_localPlayer.GetPlayerName();
                    if (!string.IsNullOrEmpty(name)) return name.Trim();
                }
            }
            catch (Exception e)
            {
                LogWarning("本地玩家名读取失败（审核署名保持空）：" + e.Message);
            }
            return "";
        }

        /// <summary>世界存档侧审核队列路径（口径照 SkillRegistryPaths：非绝对路径一律 null 拒写）。</summary>
        private static string ResolveQueuePath()
        {
            string saveRoot = null;
            try
            {
                saveRoot = Utils.GetSaveDataPath(FileHelpers.FileSource.Local);
            }
            catch (Exception e)
            {
                LogWarning("读取存档根路径失败：" + e.Message);
                return null;
            }
            if (string.IsNullOrEmpty(saveRoot)) return null;

            string worldName = ZNet.instance != null ? ZNet.instance.GetWorldName() : null;
            if (string.IsNullOrEmpty(worldName)) return null;

            string dir = World.GetSaveDirectory(FileHelpers.FileSource.Local, worldName);
            return SkillAuditQueueRules.ResolveQueuePath(dir);
        }

        private static void LogInfo(string message)
        {
            if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogInfo(LogPrefix + message);
        }

        private static void LogWarning(string message)
        {
            if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning(LogPrefix + message);
        }
    }
}
