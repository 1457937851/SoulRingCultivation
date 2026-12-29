using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DouluoDalu
{
    // ============================================================================================
    // A06-a（服主远程管理队友 · 阶段2 · 纯规则层）：操作码表 / 权限门 / 限速 / 挂起表 / 审计格式。
    //
    // 尘拍板（2026-12-17）：
    //   - 权限＝仅房主/服主可操作任何人（不做同意弹窗/白名单互信；暂不开放客机 adminlist）。
    //   - 范围＝「服主界面能操作自己的功能都能操作成员」→ 6 个目标相关操作（换魂/加环/加技×2/清技×2）。
    //   - 只做在线目标（离线不做预约队列）；目标＝自己走本地路径不经协议（现有行为保留）。
    //   - 目标端执行后立刻落盘（回执 saved 标志）；专用服暂不支持。
    //   - 新增 RPC 换包边界归 A06-b；本文件零 RPC 注册、零 UI。
    //
    // 时间由调用方注入（xUnit 直测，禁 Time.time）；限速复用 SkillRateLimitRules 单源（G3 3 次/10 秒范式）。
    // ============================================================================================

    /// <summary>
    /// 远程管理操作码表（单一真源：op 码 ↔ 审计操作词 ↔ 是否远程白名单 ↔ 是否不可逆）。
    /// 面板当前对 self 的 8 个操作里，7 个改目标玩家角色状态（可远程），
    /// save_as_template 改的是本机自定义定义库（不按玩家，不远程，登记为已知但不放行）。
    /// </summary>
    public static class AdminRemoteOps
    {
        public const int OpUnknown = 0;

        /// <summary>换魂（异武魂=全清不可逆；同武魂=仅档位重设）。参数：wuhunId。执行：AdminOps.RunSwitchSoul。</summary>
        public const int OpSwitchSoul = 1;

        /// <summary>加环（DebugAbsorbRing 管理员语义）。参数：year[100..999999]。执行：AdminOps.AddRing。</summary>
        public const int OpAddRing = 2;

        /// <summary>加技·随机（dd_learnskill 同口径）。参数：count[1..MaxSlots]+forceType(""|active|passive)。执行：AdminOps.LearnSkills(count, force, null)。</summary>
        public const int OpLearnSkillsRandom = 3;

        /// <summary>加技·按名（dd_learnbyname 同口径）。参数：skillName。执行：AdminOps.LearnSkills(1, null, skillName)。</summary>
        public const int OpLearnSkillsByName = 4;

        /// <summary>清技·全清（dd_clearskills 同口径）。无参数。执行：AdminOps.ClearAllSkills。</summary>
        public const int OpClearSkillsAll = 5;

        /// <summary>清技·按技能移除一条。参数：query（SkillId 优先）。执行：AdminOps.RemoveSkillOne。</summary>
        public const int OpClearSkillOne = 6;

        /// <summary>另存为模板（已知但**不在远程白名单**：对象是本机自定义定义库，不是某个玩家存档）。</summary>
        public const int OpSaveAsTemplate = 7;

        /// <summary>给经验（A06-e，dd_xp 同口径：目标端复用 SoulState.AddExp 单源）。参数：xpAmount[1..AdminPanelRules.MaxGrantXp]。执行：AdminOps.GrantXp。</summary>
        public const int OpGrantXp = 8;

        private static readonly int[] KnownOpsAll = { OpSwitchSoul, OpAddRing, OpLearnSkillsRandom, OpLearnSkillsByName, OpClearSkillsAll, OpClearSkillOne, OpSaveAsTemplate, OpGrantXp };
        private static readonly int[] RemoteAllowed = { OpSwitchSoul, OpAddRing, OpLearnSkillsRandom, OpLearnSkillsByName, OpClearSkillsAll, OpClearSkillOne, OpGrantXp };

        public static IReadOnlyList<int> AllKnownOps { get { return KnownOpsAll; } }
        public static IReadOnlyList<int> RemoteAllowedOps { get { return RemoteAllowed; } }

        public static bool IsKnown(int opCode)
        {
            for (int i = 0; i < KnownOpsAll.Length; i++) if (KnownOpsAll[i] == opCode) return true;
            return false;
        }

        /// <summary>远程白名单：仅 7 个角色状态操作（含 A06-e 给经验）。save_as_template 等一律 false。</summary>
        public static bool IsRemoteAllowed(int opCode)
        {
            for (int i = 0; i < RemoteAllowed.Length; i++) if (RemoteAllowed[i] == opCode) return true;
            return false;
        }

        /// <summary>
        /// 是否不可逆（协议要求 confirmed=true，否则 ConfirmationMissing）：
        /// 换魂（异武魂清技能/魂环/冷却+可能降级）、清技·全清、清技·按技能移除一条（已学记录含环年份/词缀删除无法原地撤销）。
        /// 加环/加技/给经验属增项（只增不减），不需要二次确认（可推翻点，见 build-report）。
        /// </summary>
        public static bool IsIrreversible(int opCode)
        {
            return opCode == OpSwitchSoul || opCode == OpClearSkillsAll || opCode == OpClearSkillOne;
        }

        /// <summary>op 码 → 审计操作词（沿用 AdminAuditRules 词表单源；未知/不远程返回空串）。</summary>
        public static string AuditOpOf(int opCode)
        {
            if (opCode == OpSwitchSoul) return AdminAuditRules.OpSwitchSoul;
            if (opCode == OpAddRing) return AdminAuditRules.OpAddRing;
            if (opCode == OpLearnSkillsRandom || opCode == OpLearnSkillsByName) return AdminAuditRules.OpLearnSkills;
            if (opCode == OpClearSkillsAll) return AdminAuditRules.OpClearSkillsAll;
            if (opCode == OpClearSkillOne) return AdminAuditRules.OpClearSkillOne;
            if (opCode == OpGrantXp) return AdminAuditRules.OpGrantXp;
            return "";
        }

        public static string Describe(int opCode)
        {
            if (opCode == OpSwitchSoul) return "换魂";
            if (opCode == OpAddRing) return "加环";
            if (opCode == OpLearnSkillsRandom) return "加技（随机）";
            if (opCode == OpLearnSkillsByName) return "加技（按名）";
            if (opCode == OpClearSkillsAll) return "清技（全清）";
            if (opCode == OpClearSkillOne) return "清技（按技能）";
            if (opCode == OpSaveAsTemplate) return "另存为模板（仅本机）";
            if (opCode == OpGrantXp) return "给经验";
            return "未知操作(" + opCode.ToString(CultureInfo.InvariantCulture) + ")";
        }
    }

    /// <summary>远程管理失败原因码（回执/审计/日志共用的单一数值表；线上整数编码，越界整包拒收）。</summary>
    public enum AdminRemoteErrorCode
    {
        None = 0,
        /// <summary>权限拒：发送方不是服务器 peer / 操作者不是房主。</summary>
        PermissionDenied = 1,
        /// <summary>目标不在线（仅在线玩家可远程操作）。</summary>
        TargetOffline = 2,
        /// <summary>未知 op 码。</summary>
        UnknownOp = 3,
        /// <summary>op 已知但不在远程白名单（如 save_as_template）。</summary>
        OpNotAllowed = 4,
        /// <summary>参数非法（含编解码校验失败）。</summary>
        InvalidParam = 5,
        /// <summary>不可逆操作缺少二次确认标志。</summary>
        ConfirmationMissing = 6,
        /// <summary>限速（每目标 3 次/10 秒）。</summary>
        RateLimited = 7,
        /// <summary>目标端执行失败（AdminOps 返回 false）。</summary>
        TargetExecFailed = 8,
        /// <summary>目标端本地玩家不存在。</summary>
        TargetPlayerMissing = 9,
        /// <summary>回执不匹配（无挂起请求 / 发送者不是挂起目标）。</summary>
        ReceiptUnmatched = 10,
        /// <summary>主机等待回执超时（默认 5 秒）。</summary>
        Timeout = 11
    }

    public enum AdminRemoteRoute
    {
        Reject = 0,
        /// <summary>目标＝自己（或空选）：走现有本地路径，不经协议。</summary>
        Local = 1,
        /// <summary>目标为在线他人：走远程指令路径。</summary>
        Remote = 2
    }

    /// <summary>权限门准入结果（纯数据）。</summary>
    public sealed class AdminRemoteAdmission
    {
        public AdminRemoteRoute Route;
        public AdminRemoteErrorCode Error;
        public string Detail = "";

        public bool Allowed { get { return Route != AdminRemoteRoute.Reject; } }
    }

    /// <summary>房主侧远程指令准入输入（可注入真值表，xUnit 直接测）。</summary>
    public sealed class AdminRemoteGateInput
    {
        /// <summary>收/发门 1：发送方是否＝服务器 peer（照 G3 SkillTeleportRuntime.OnRpcDeliver 门 1）。</summary>
        public bool SenderIsServerPeer;

        /// <summary>尘拍板：本版仅房主/服主可操作（不开放客机 adminlist）。</summary>
        public bool ActorIsHost;

        /// <summary>目标是否在线（GetAllPlayers 语义的可注入抽象）。</summary>
        public bool TargetOnline;

        public string TargetName = "";
        public string LocalPlayerName = "";
        public int OpCode;

        /// <summary>编解码层判定参数合法（AdminRemoteProtocol 已校验）。</summary>
        public bool ParamValid = true;

        /// <summary>二次确认标志（不可逆操作必须为 true）。</summary>
        public bool Confirmed;

        /// <summary>每目标限速滑窗（首次传 null，Admit 内分配并写回）。</summary>
        public SkillRateLimitWindow Window;

        public float Now;
    }

    public static class AdminRemoteRules
    {
        // ---------- 限速（照 G3 3 次/10 秒范式，具名常量；滑窗判定复用 SkillRateLimitRules 单源） ----------

        public const int RateLimitPerWindow = 3;
        public const float RateLimitWindowSeconds = 10f;

        /// <summary>限速滑窗判定：每目标 3 次/10 秒；超限返回 false（不消耗计时窗次数）。</summary>
        public static bool AdmitRate(ref SkillRateLimitWindow window, float now)
        {
            return SkillRateLimitRules.Admit(ref window, now, RateLimitPerWindow, RateLimitWindowSeconds);
        }

        /// <summary>
        /// 目标在线判定（GetAllPlayers 语义的可注入列表抽象）：按玩家名 Ordinal 精确匹配
        /// （与 AdminPanel.RefreshPlayers 的 List.Contains 口径一致；同名玩家由 c 单按 Player 对象/peer 绑定）。
        /// </summary>
        public static bool IsTargetOnline(IEnumerable<string> onlinePlayerNames, string targetName)
        {
            if (onlinePlayerNames == null || string.IsNullOrWhiteSpace(targetName)) return false;
            string want = targetName.Trim();
            foreach (string name in onlinePlayerNames)
            {
                if (string.IsNullOrEmpty(name)) continue;
                if (string.Equals(name.Trim(), want, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        /// <summary>
        /// 房主侧准入闸（顺序固定，fail-closed）：
        /// ① 发送方＝服务器 peer（否则 PermissionDenied）
        /// ② 操作者＝房主（否则 PermissionDenied）
        /// ③ 目标＝自己/空选 ⇒ Local 路由（现有本地路径，不经协议、不耗限速额度）
        /// ④ 目标在线（否则 TargetOffline）
        /// ⑤ op 已知（否则 UnknownOp）、在远程白名单（否则 OpNotAllowed）
        /// ⑥ 参数合法（否则 InvalidParam）
        /// ⑦ 不可逆操作须 confirmed（否则 ConfirmationMissing）
        /// ⑧ 限速（否则 RateLimited）
        /// </summary>
        public static AdminRemoteAdmission AdmitRequest(AdminRemoteGateInput input)
        {
            if (input == null) return Reject(AdminRemoteErrorCode.InvalidParam, "准入输入为空");
            if (!input.SenderIsServerPeer) return Reject(AdminRemoteErrorCode.PermissionDenied, "权限拒绝：发送方不是服务器 peer");
            if (!input.ActorIsHost) return Reject(AdminRemoteErrorCode.PermissionDenied, "权限拒绝：仅房主可执行远程管理");
            // 目标＝自己/空选：现有语义走本地同步路径（AdminPanelRules.TargetExecutableLocally 单源）
            if (AdminPanelRules.TargetExecutableLocally(input.TargetName, input.LocalPlayerName))
            {
                return new AdminRemoteAdmission { Route = AdminRemoteRoute.Local, Error = AdminRemoteErrorCode.None, Detail = "目标为本机，走本地路径（不经协议）" };
            }
            if (!input.TargetOnline) return Reject(AdminRemoteErrorCode.TargetOffline, "目标离线（仅在线玩家可远程操作）");
            if (!AdminRemoteOps.IsKnown(input.OpCode)) return Reject(AdminRemoteErrorCode.UnknownOp, "未知操作码：" + input.OpCode.ToString(CultureInfo.InvariantCulture));
            if (!AdminRemoteOps.IsRemoteAllowed(input.OpCode)) return Reject(AdminRemoteErrorCode.OpNotAllowed, "操作不在远程白名单：" + AdminRemoteOps.Describe(input.OpCode));
            if (!input.ParamValid) return Reject(AdminRemoteErrorCode.InvalidParam, "指令参数非法");
            if (AdminRemoteOps.IsIrreversible(input.OpCode) && !input.Confirmed)
            {
                return Reject(AdminRemoteErrorCode.ConfirmationMissing, "不可逆操作缺少二次确认标志：" + AdminRemoteOps.Describe(input.OpCode));
            }
            if (!AdmitRate(ref input.Window, input.Now))
            {
                return Reject(AdminRemoteErrorCode.RateLimited,
                    "操作过于频繁（每 " + RateLimitWindowSeconds.ToString("0.#", CultureInfo.InvariantCulture) + " 秒最多 "
                    + RateLimitPerWindow.ToString(CultureInfo.InvariantCulture) + " 次）");
            }
            return new AdminRemoteAdmission { Route = AdminRemoteRoute.Remote, Error = AdminRemoteErrorCode.None, Detail = "" };
        }

        /// <summary>
        /// 目标端收包门（顺序固定，fail-closed）：
        /// ① 发送方＝服务器 peer（安全底线，早于任何执行；漏了任何客机都能发假包改别人号）
        /// ② 本机玩家存在（否则 TargetPlayerMissing）
        /// ③ op 已知/在白名单
        /// ④ 参数合法（AdminRemoteProtocol 已校验）
        /// ⑤ 不可逆操作须 confirmed
        /// 返回 None = 放行；其余 = 拒收并回执该原因码。
        /// </summary>
        public static AdminRemoteErrorCode CheckIncomingOnTarget(
            bool senderIsServerPeer, bool hasLocalPlayer, int opCode, bool paramValid, bool confirmed, out string detail)
        {
            detail = "";
            if (!senderIsServerPeer) { detail = "发送方不是服务器 peer（丢弃）"; return AdminRemoteErrorCode.PermissionDenied; }
            if (!hasLocalPlayer) { detail = "目标端本地玩家不存在"; return AdminRemoteErrorCode.TargetPlayerMissing; }
            if (!AdminRemoteOps.IsKnown(opCode)) { detail = "未知操作码：" + opCode.ToString(CultureInfo.InvariantCulture); return AdminRemoteErrorCode.UnknownOp; }
            if (!AdminRemoteOps.IsRemoteAllowed(opCode)) { detail = "操作不在远程白名单：" + AdminRemoteOps.Describe(opCode); return AdminRemoteErrorCode.OpNotAllowed; }
            if (!paramValid) { detail = "指令参数非法"; return AdminRemoteErrorCode.InvalidParam; }
            if (AdminRemoteOps.IsIrreversible(opCode) && !confirmed) { detail = "不可逆操作缺少二次确认标志：" + AdminRemoteOps.Describe(opCode); return AdminRemoteErrorCode.ConfirmationMissing; }
            return AdminRemoteErrorCode.None;
        }

        public static string Describe(AdminRemoteErrorCode code)
        {
            if (code == AdminRemoteErrorCode.None) return "无";
            if (code == AdminRemoteErrorCode.PermissionDenied) return "权限拒绝";
            if (code == AdminRemoteErrorCode.TargetOffline) return "目标离线";
            if (code == AdminRemoteErrorCode.UnknownOp) return "未知操作";
            if (code == AdminRemoteErrorCode.OpNotAllowed) return "操作不在远程白名单";
            if (code == AdminRemoteErrorCode.InvalidParam) return "参数非法";
            if (code == AdminRemoteErrorCode.ConfirmationMissing) return "缺少二次确认";
            if (code == AdminRemoteErrorCode.RateLimited) return "限速";
            if (code == AdminRemoteErrorCode.TargetExecFailed) return "目标端执行失败";
            if (code == AdminRemoteErrorCode.TargetPlayerMissing) return "目标端本地玩家不存在";
            if (code == AdminRemoteErrorCode.ReceiptUnmatched) return "回执不匹配";
            if (code == AdminRemoteErrorCode.Timeout) return "目标未回应（超时）";
            return "未知错误码(" + ((int)code).ToString(CultureInfo.InvariantCulture) + ")";
        }

        /// <summary>冷却概要格式：`slot:剩余秒` 逗号分隔（按 key 升序；只列 remaining&gt;0；NaN/Inf 跳过；超上限按整项截断）。</summary>
        public static string FormatCooldownSummary(IEnumerable<KeyValuePair<int, float>> cooldowns, float now)
        {
            if (cooldowns == null) return "";
            var active = new List<KeyValuePair<int, float>>();
            foreach (KeyValuePair<int, float> kv in cooldowns)
            {
                if (kv.Key <= 0) continue;
                float remaining = kv.Value - now;
                if (float.IsNaN(remaining) || float.IsInfinity(remaining) || remaining <= 0f) continue;
                active.Add(new KeyValuePair<int, float>(kv.Key, remaining));
            }
            active.Sort(delegate (KeyValuePair<int, float> a, KeyValuePair<int, float> b) { return a.Key.CompareTo(b.Key); });
            var sb = new StringBuilder();
            for (int i = 0; i < active.Count; i++)
            {
                string entry = active[i].Key.ToString(CultureInfo.InvariantCulture) + ":"
                    + active[i].Value.ToString("0.0", CultureInfo.InvariantCulture);
                if (sb.Length > 0 && sb.Length + 1 + entry.Length > AdminRemoteProtocol.MaxCooldownSummaryLength) break;
                if (sb.Length > 0) sb.Append(',');
                sb.Append(entry);
            }
            return sb.ToString();
        }

        private static AdminRemoteAdmission Reject(AdminRemoteErrorCode code, string detail)
        {
            return new AdminRemoteAdmission { Route = AdminRemoteRoute.Reject, Error = code, Detail = detail ?? "" };
        }
    }

    // ============================================================================================
    // 挂起请求表（纯核心）：requestId 自增分配 / 回执配对（目标 peer + requestId）/ 超时判定。
    // 主机侧用：发请求前 TryBegin 记一条挂起；收到回执 TryComplete（不匹配的伪造回执不清账）；
    // 每拍 Expire 回收超时项并写 failed 审计（b 单接线）。
    // ============================================================================================

    public sealed class AdminRemotePendingRequest
    {
        public long RequestId;
        public long TargetPeerId;
        public int OpCode;
        public string Param = "";
        public float StartedAt;
    }

    public sealed class AdminRemotePendingTable
    {
        /// <summary>等待目标端回执的超时秒数（超时写 failed 审计「目标未回应」）。</summary>
        public const float DefaultTimeoutSeconds = 5f;

        private readonly Dictionary<long, AdminRemotePendingRequest> _pending = new Dictionary<long, AdminRemotePendingRequest>();
        private long _nextRequestId;

        public int Count { get { return _pending.Count; } }

        /// <summary>分配下一个请求 id（从 1 起单调递增；不查重，进程内单一分配点）。</summary>
        public long AllocateRequestId()
        {
            _nextRequestId++;
            if (_nextRequestId <= 0L) _nextRequestId = 1L;
            return _nextRequestId;
        }

        /// <summary>登记一条挂起请求（targetPeerId 必须非 0；op 必须在远程白名单）。</summary>
        public bool TryBegin(long targetPeerId, int opCode, string param, float now,
            out AdminRemotePendingRequest pending, out string error)
        {
            pending = null;
            error = null;
            if (targetPeerId == 0L) { error = "目标 peer 非法（0）"; return false; }
            if (!AdminRemoteOps.IsRemoteAllowed(opCode)) { error = "操作不在远程白名单：" + AdminRemoteOps.Describe(opCode); return false; }
            long id = AllocateRequestId();
            pending = new AdminRemotePendingRequest
            {
                RequestId = id,
                TargetPeerId = targetPeerId,
                OpCode = opCode,
                Param = param ?? "",
                StartedAt = now
            };
            _pending[id] = pending;
            return true;
        }

        /// <summary>
        /// 回执配对：requestId 无挂起项 ⇒ ReceiptUnmatched；发送者不是挂起请求的目标 peer ⇒ ReceiptUnmatched
        /// （且**保留**挂起项，防伪造回执把真请求清掉）；已超时 ⇒ 移除并 Timeout；否则完成并移除。
        /// </summary>
        public bool TryComplete(long senderPeerId, long requestId, float now,
            out AdminRemotePendingRequest completed, out AdminRemoteErrorCode errorCode, out string error)
        {
            completed = null;
            errorCode = AdminRemoteErrorCode.None;
            error = null;
            AdminRemotePendingRequest p;
            if (requestId <= 0L || !_pending.TryGetValue(requestId, out p))
            {
                errorCode = AdminRemoteErrorCode.ReceiptUnmatched;
                error = "没有匹配的挂起请求：" + requestId.ToString(CultureInfo.InvariantCulture);
                return false;
            }
            if (p.TargetPeerId != senderPeerId)
            {
                errorCode = AdminRemoteErrorCode.ReceiptUnmatched;
                error = "回执发送者不是挂起请求的目标 peer（已丢弃，挂起项保留）";
                return false;
            }
            if (now - p.StartedAt > DefaultTimeoutSeconds)
            {
                _pending.Remove(requestId);
                errorCode = AdminRemoteErrorCode.Timeout;
                error = "回执超时（> " + DefaultTimeoutSeconds.ToString("0.#", CultureInfo.InvariantCulture) + " 秒）";
                return false;
            }
            _pending.Remove(requestId);
            completed = p;
            return true;
        }

        /// <summary>回收所有已超时挂起项（按 requestId 升序返回，便于稳定写审计）。</summary>
        public List<AdminRemotePendingRequest> Expire(float now)
        {
            var ids = new List<long>();
            foreach (KeyValuePair<long, AdminRemotePendingRequest> kv in _pending)
            {
                if (now - kv.Value.StartedAt > DefaultTimeoutSeconds) ids.Add(kv.Key);
            }
            ids.Sort();
            var expired = new List<AdminRemotePendingRequest>(ids.Count);
            for (int i = 0; i < ids.Count; i++)
            {
                expired.Add(_pending[ids[i]]);
                _pending.Remove(ids[i]);
            }
            return expired;
        }
    }

    // ============================================================================================
    // 远程管理审计格式（纯函数，不改 AdminAuditLog 写盘层；b 单把返回行交给 AdminAuditLog.Log/写盘）。
    // 审计权威留房主：沿用七列单源 AdminAuditRules.Format（ts | op | actor | target | param | result | detail），
    // target 列用现有 AdminPanelRules.AuditTargetOf ⇒ "remote:<名>"，op 列沿用 02 词表，detail 追加回执摘要
    // （成功/失败｜原因｜saved｜目标端人话）。
    // ============================================================================================

    public static class AdminRemoteAudit
    {
        /// <summary>未知/畸形操作包的审计词（仅防御留痕；7 个正常操作一律沿用 AdminAuditRules 词表）。</summary>
        public const string UnknownOpAuditWord = "remote_admin_op";

        public static string AuditOpWord(int opCode)
        {
            string word = AdminRemoteOps.AuditOpOf(opCode);
            return string.IsNullOrEmpty(word) ? UnknownOpAuditWord : word;
        }

        /// <summary>主机侧拒绝的 detail 文本（b 单直接传给 AdminAuditLog.Log 复用，与 FormatDenied 逐字一致）。</summary>
        public static string DeniedDetail(AdminRemoteErrorCode code, string detail)
        {
            string d = "远程指令被拒：" + code.ToString() + "（" + AdminRemoteRules.Describe(code) + "）";
            if (!string.IsNullOrEmpty(detail)) d += "｜" + detail;
            return d;
        }

        /// <summary>主机侧拒绝（未发往目标 / 未通过准入）：result=denied，detail=「远程指令被拒：码（人话）｜补充」。</summary>
        public static string FormatDenied(double unixSeconds, int opCode, string actor, string targetName,
            string localPlayerName, string param, AdminRemoteErrorCode code, string detail)
        {
            string target = AdminPanelRules.AuditTargetOf(targetName, localPlayerName);
            return AdminAuditRules.Truncate(AdminAuditRules.Format(unixSeconds, AuditOpWord(opCode), actor ?? "", target, param ?? "",
                AdminAuditRules.ResultDenied, DeniedDetail(code, detail)));
        }

        /// <summary>目标端回执落审计：result=ok/failed，detail=「目标端回执：成功/失败｜原因=码（人话）｜saved=true/false｜人话」。</summary>
        public static string FormatReceipt(double unixSeconds, int opCode, string actor, string targetName,
            string localPlayerName, string param, AdminRemoteOpReceipt receipt)
        {
            string target = AdminPanelRules.AuditTargetOf(targetName, localPlayerName);
            string result = receipt != null && receipt.Ok ? AdminAuditRules.ResultOk : AdminAuditRules.ResultFailed;
            return AdminAuditRules.Truncate(AdminAuditRules.Format(unixSeconds, AuditOpWord(opCode), actor ?? "", target, param ?? "",
                result, ReceiptSummary(receipt)));
        }

        /// <summary>回执摘要（审计 detail 用；对 null 回执也给出明确的失败说明）。</summary>
        public static string ReceiptSummary(AdminRemoteOpReceipt receipt)
        {
            if (receipt == null)
            {
                return "目标端回执：失败｜原因=InvalidParam（参数非法）｜saved=false｜回执为空";
            }
            string state = receipt.Ok ? "成功" : "失败";
            string reason = receipt.ErrorCode.ToString() + "（" + AdminRemoteRules.Describe(receipt.ErrorCode) + "）";
            string d = "目标端回执：" + state + "｜原因=" + reason + "｜saved=" + (receipt.Saved ? "true" : "false");
            if (!string.IsNullOrEmpty(receipt.Detail)) d += "｜" + receipt.Detail;
            return d;
        }
    }
}
