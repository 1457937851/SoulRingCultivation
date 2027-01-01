using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // B4（2026-12-18，mp-world-store spec §4.4 / §6.3 / §2.4 / §2.6）：世界档案运行时宿主层。
    //   ① SoulState.Save() 唯一出口 WorldProfileRuntime.Commit(SoulState) —— 三分支路由（判据在 Core
    //      WorldProfileRuntimeRules）：服务器档案工作字典（entry.Data + MarkProfileDirty）/ 客机乐观副本 /
    //      只读拒写（无世界不写，日志一次）。
    //   ② 只读传播：store 只读（云端 P1-a / 损坏 P12-a / EnsureWorld 失败 / 客机通道异常 P8-a）
    //      → SoulState.IsReadOnly；提示单源 ReadOnlyHintZh（委托 WorldProfileStore.ReadOnlyHintZh）。
    //   ③ 生命周期驱动：EnsureWorld/Tick/ResetOnExitWorld/强制 flush 点的宿主包装；异常不在此 catch
    //      （新文件 Gate b 额度 0），由调用方已有 try/catch 收口，并调用 HandleHostCatch 记审计 world_flush_failed。
    //   ④ 零 catch / 零 Task / 零 Thread / 零 async（spec §2.6 单线程前提，源码锁钉死）。
    // ============================================================================================
    public static class WorldProfileRuntime
    {
        private const string LogPrefix = "[WorldProfile] ";

        // 客机乐观副本（B4 过渡：仅内存、不落盘、不写角色侧；B5 起在此接入 DdWorldMutation 挂起表/回执/回滚）。
        private static readonly Dictionary<string, string> s_clientOptimistic =
            new Dictionary<string, string>(StringComparer.Ordinal);

        private static string s_localProfileKey = "";
        private static bool s_ensureWorldAttempt;
        private static bool s_ensureWorldFailed;
        private static bool s_flushAttempt;
        private static bool s_clientChannelReadOnly;
        // mp-client-restrict-relax（R8）：ProfileSync 被拒后的软只读（周期重试，成功后由 ApplyProfileSyncOk 解除）。
        private static bool s_profileSyncReadOnly;
        private static bool s_readOnlyHintShown;
        private static bool s_degradedHintShown;
        private static bool s_noWriteLogged;
        private static bool s_dedicatedFallbackWarned;

        // ---- 只读诊断面 ----
        public static bool EnsureWorldFailed { get { return s_ensureWorldFailed; } }
        public static bool IsClientChannelReadOnly { get { return s_clientChannelReadOnly; } }
        public static string LocalProfileKey { get { return s_localProfileKey; } }
        public static bool HasClientOptimisticCopy { get { return s_clientOptimistic.Count > 0; } }
        public static bool FlushAttemptPending { get { return s_flushAttempt; } }

        /// <summary>运行期只读（云端/损坏/EnsureWorld 失败/客机通道异常/ProfileSync 被拒共用同一开关）。</summary>
        public static bool IsReadOnly
        {
            get { return s_ensureWorldFailed || s_clientChannelReadOnly || s_profileSyncReadOnly || WorldProfileStore.IsReadOnly; }
        }

        /// <summary>玩家可见人话单源：store ReadOnlyHintZh 优先；运行期失败回落 Core 错误码人话。</summary>
        public static string ReadOnlyHintZh
        {
            get
            {
                if (WorldProfileStore.IsReadOnly)
                {
                    string hint = WorldProfileStore.ReadOnlyHintZh;
                    if (!string.IsNullOrEmpty(hint)) return hint;
                }
                if (s_ensureWorldFailed || s_clientChannelReadOnly || s_profileSyncReadOnly)
                    return WorldMutationErrorZh.Of(WorldMutationErrorCode.ProfileReadOnly);
                return "";
            }
        }

        /// <summary>服务器进程未绑定档案键（且非只读）⇒ SoulState.Ensure 下一帧重试绑定（B3 移交：等下一帧）。</summary>
        public static bool NeedsWorldBindingRetry()
        {
            return WorldProfileStore.IsInitialized && WorldProfileStore.IsServerProcess
                && !IsReadOnly && string.IsNullOrEmpty(s_localProfileKey);
        }

        // ---- attempt flags（宿主既有 catch 复用：零新增 catch 收口） ----
        public static void MarkEnsureWorldAttempt() { s_ensureWorldAttempt = true; }
        public static void ClearEnsureWorldAttempt() { s_ensureWorldAttempt = false; }
        public static void MarkFlushAttempt() { s_flushAttempt = true; }
        public static void ClearFlushAttempt() { s_flushAttempt = false; }

        public static void SetLocalBinding(string profileKey) { s_localProfileKey = profileKey ?? ""; }
        public static void ClearLocalBinding() { s_localProfileKey = ""; }

        /// <summary>fail-closed 进只读（EnsureWorld 失败 / flush 失败 / 身份冲突）。</summary>
        public static void MarkFailClosedReadOnly() { s_ensureWorldFailed = true; }

        /// <summary>P8-a 客机通道连续 6 次超时（自检失败）进只读（B5 接线调用口）。</summary>
        public static void MarkClientChannelReadOnly() { s_clientChannelReadOnly = true; }

        /// <summary>mp-client-restrict-relax（R8）：ProfileSync 被拒软只读（周期重试，成功可自愈）。</summary>
        public static void MarkProfileSyncReadOnly() { s_profileSyncReadOnly = true; }

        /// <summary>mp-client-restrict-relax（R8）：ProfileSync 重试成功后解除软只读。</summary>
        public static void ClearProfileSyncReadOnly() { s_profileSyncReadOnly = false; }

        /// <summary>退世界清场：清会话态（客机乐观副本 / 绑定键 / 标志 / 一次性闩）。</summary>
        public static void ResetOnExitWorldState()
        {
            s_clientOptimistic.Clear();
            s_localProfileKey = "";
            s_ensureWorldAttempt = false;
            s_ensureWorldFailed = false;
            s_flushAttempt = false;
            s_clientChannelReadOnly = false;
            s_profileSyncReadOnly = false;
            s_readOnlyHintShown = false;
            s_degradedHintShown = false;
            s_noWriteLogged = false;
            s_dedicatedFallbackWarned = false;
            WorldAdminCommandHost.ResetSession();
            WorldMutationRuntime.ResetOnExitWorld();
            // 成长路线批 B2（spec §2.5）：客机本地 growth 会话快照随退世界清（世界文件里的路线不丢）。
            GrowthRouteRuntime.ResetOnExitWorldState();
        }

        /// <summary>
        /// 由宿主既有 catch 调用收口：若异常发生在受监控的 EnsureWorld/Flush 尝试内，
        /// 记审计 world_flush_failed + 日志，并把 EnsureWorld 失败置 fail-closed 只读旗标。
        /// 返回 true = 本次异常命中受监控尝试。零 catch（本类不吞异常，只是复用宿主既有 catch 的收口钩子）。
        /// </summary>
        public static bool HandleHostCatch(Exception e)
        {
            bool hit = false;
            if (s_flushAttempt)
            {
                s_flushAttempt = false;
                hit = true;
                LogTrackedFailure("flush", e);
            }
            if (s_ensureWorldAttempt)
            {
                s_ensureWorldAttempt = false;
                s_ensureWorldFailed = true;
                hit = true;
                LogTrackedFailure("ensure_world", e);
            }
            return hit;
        }

        private static void LogTrackedFailure(string stage, Exception e)
        {
            string msg = e != null ? e.Message : "";
            if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning(LogPrefix + "failed stage=" + stage + "：" + msg);
            AdminAuditLog.Log(WorldProfileStoreRules.AuditOpFlushFailed, "server", stage, "-", "failed", msg);
        }

        /// <summary>进世界只读提示（一次性，不刷屏）；人话字符串由调用方从只读单源 ReadOnlyHintZh 传入。</summary>
        public static void NotifyReadOnlyOnce(string hintZh)
        {
            if (s_readOnlyHintShown || string.IsNullOrEmpty(hintZh)) return;
            s_readOnlyHintShown = true;
            DouluoPlugin.ShowMsg(hintZh);
        }

        /// <summary>
        /// F-3（issue 28 / D35，spec §3.4 第 3 步）：退化档（trusted=false，pf:/local:/peer: 令牌）玩家进世界
        /// 给人话提示（文本单源 <see cref="WorldIdentityRules.DegradedHintZh"/>）。一次性闩（退世界复位，禁刷每帧）；
        /// 非模态（DouluoPlugin.ShowMsg 居中消息，**不进 UiModalStack**）。
        /// </summary>
        public static void NotifyDegradedOnce(string hintZh)
        {
            if (s_degradedHintShown || string.IsNullOrEmpty(hintZh)) return;
            s_degradedHintShown = true;
            DouluoPlugin.ShowMsg(hintZh);
        }

        // ========================================================================================
        // 写点唯一出口：SoulState.Save() → Commit（三分支路由；判据单源 Core WorldProfileRuntimeRules）
        // ========================================================================================

        public static void Commit(SoulState s)
        {
            if (s == null) return;
            bool storeInit = WorldProfileStore.IsInitialized;
            bool isServer = storeInit && WorldProfileStore.IsServerProcess;
            string key = s_localProfileKey;
            bool hasKey = !string.IsNullOrEmpty(key);
            WorldProfileEntry entry = (isServer && hasKey) ? WorldProfileStore.FindProfile(key) : null;
            WorldProfileCommitBranch branch = WorldProfileRuntimeRules.DecideCommitBranch(
                s.IsReadOnly, IsReadOnly, storeInit, isServer,
                WorldProfileStore.IsWritable, hasKey, entry != null, IsDedicatedServerContext());
            switch (branch)
            {
                case WorldProfileCommitBranch.ReadOnlyRefuse:
                    return;
                case WorldProfileCommitBranch.ServerProfile:
                    if (entry == null || entry.Data == null) { LogNoWriteOnce("profile data missing"); return; }
                    s.SaveTo(entry.Data);
                    WorldProfileStore.MarkProfileDirty(key);
                    return;
                case WorldProfileCommitBranch.ClientOptimistic:
                    // 客机乐观副本（不写角色侧）；B5：写后交给 WorldMutationRuntime 差量推意图发 DdWorldMutation。
                    s.SaveTo(s_clientOptimistic);
                    WorldMutationRuntime.OnClientCommit(s);
                    return;
                case WorldProfileCommitBranch.DedicatedServerLegacyFallback:
                    // F-5(c)（issue 28 / D37）：专用服语境回落角色侧存储——只写角色侧字典，不做 B4 老档清理（禁 Purge），
                    // ★不发 mutation RPC（不调 WorldMutationRuntime.OnClientCommit）：专用服无人收 ⇒ 必 5s 超时 ⇒ P8-a 失败提示刷屏 +
                    // 连续 3 次误进通道只读（runtimeReadOnly 误触发）。
                    SaveLegacyCharacterSideFallback(s);
                    return;
                default:
                    LogNoWriteOnce("no writable world profile store");
                    return;
            }
        }

        /// <summary>
        /// F-5(c)（issue 28 / D37；**2026-12-20 尘拍板最小回退后的新口径**）：**专用服语境**判据：
        /// 只有 headless 专用服进程本身：<c>ZNet.instance.IsServer() ∧ Player.m_localPlayer == null</c>
        /// （F-5 端内实证 InWorldNoPlayer；防御性保留——目前该进程无从创建 SoulState，Commit 无调用者）。
        /// <para>
        /// ★原判据 ②（<c>!IsServer() ∧ IsCurrentServerDedicated()</c>，2026-12-19 提交 82e2f1f7）已撤销，
        /// **禁止用原版 <c>ZNet.IsCurrentServerDedicated()</c> 做客机判定**：
        /// 反编译原版 ZNet.cs:2359-2372，它遍历 GetPeers()，只要有一个 peer 满足 <c>IsReady() &amp;&amp; m_characterID.IsNone()</c> 就返回 true；
        /// 而 P2P 客机侧的服务器 peer（m_peers[0]）的 m_characterID 原版从不赋值（RPC_CharacterID 只有客户端发、
        /// SetCharacterID 只在 !m_isServer 时发，服务器不回发）⇒ **所有普通 P2P 客机恒返回 true** ⇒
        /// 客机每次 SoulState.Save→Commit 都被误判为 DedicatedServerLegacyFallback（只写角色 m_customData、不发 mutation）⇒
        /// 房主世界档案里客机成长永远空档，每次重进被房主权威空档覆盖 ⇒ 变新人。
        /// </para>
        /// 代价（尘已知情接受）：将来 mod 客机连真专用服会走 ClientOptimistic（无人回执），随以后专用服功能（a 方案）一起做。
        /// ★仅用于回落分支；其他非专用服情形（单机/房主 EnsureWorld 时序未到、正常 P2P 客机）保持 NoWrite / ClientOptimistic。
        /// ★将来支持专用服（a 方案，D37 已记账）：本判定与 DedicatedServerLegacyFallback 分支须一并拆除。
        /// </summary>
        private static bool IsDedicatedServerContext()
        {
            if (ZNet.instance == null) return false;
            return ZNet.instance.IsServer() && Player.m_localPlayer == null;
        }

        /// <summary>
        /// F-5(c)：专用服语境回落写点——s.SaveTo(player.m_customData)（1.0.x 角色侧存档口径，跟角色走不跟世界走）
        /// （2026-12-20 最小回退后仅 headless 专用服进程会进此分支）
        /// ＋ LogWarning 明示（单次闩，禁刷每帧）。**不做 B4 老档清理（不 Purge）**：删了角色侧键又写回语义混乱。
        /// **不发 mutation RPC**（本方法不调 WorldMutationRuntime.OnClientCommit，见 Commit 回落支注释）。
        /// ★将来支持专用服（a 方案，D37 已记账）时须拆除本方法。
        /// </summary>
        private static void SaveLegacyCharacterSideFallback(SoulState s)
        {
            Player player = s != null ? s.BoundPlayer : null;
            if (player == null) return;
            if (player.m_customData == null) player.m_customData = new Dictionary<string, string>();
            s.SaveTo(player.m_customData);
            WarnDedicatedFallbackOnce();
        }

        /// <summary>专用服语境回落明示警告（一次性闩：同世界会话只打一条 LogWarning，禁刷每帧；退世界复位）。</summary>
        private static void WarnDedicatedFallbackOnce()
        {
            if (s_dedicatedFallbackWarned) return;
            s_dedicatedFallbackWarned = true;
            if (DouluoPlugin.Log != null)
                DouluoPlugin.Log.LogWarning(LogPrefix + "专用服未启用世界档案，成长存角色本地（跟角色走，不跟世界走）；世界档案与 mutation 链在专用服不生效。");
        }

        private static void LogNoWriteOnce(string reason)
        {
            if (s_noWriteLogged) return;
            s_noWriteLogged = true;
            if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogInfo(LogPrefix + "commit skipped: " + reason);
        }

        // ========================================================================================
        // 生命周期驱动（调用点全部在宿主既有 try/catch 区域内：零新增 catch）
        // ========================================================================================

        /// <summary>0.25s 同拍（CoopSyncManager.TickVisualMirror）→ 只读传播 + 5s 节流落盘。</summary>
        public static void Tick(SoulState localSoul)
        {
            PropagateReadOnly(localSoul);
            if (!WorldProfileStore.IsInitialized) return;
            if (!WorldProfileStore.IsServerProcess)
            {
                WorldMutationRuntime.TickClient(localSoul, UnityEngine.Time.time);
                // F-3 客机补全：客机在 ProfileSync ok 应用后、进世界玩家就绪时，本地身份 untrusted 补弹退化提示。
                TickClientDegradedHint();
                return;
            }
            // B9（B6 O2）：服务器本机玩家 food 键 → 自己档案 entry.Food（照 SoulState.Save 服务器支直写口径）。
            WorldMutationRuntime.TickServerFood();
            if (!WorldProfileStore.HasPendingWrites) return;
            MarkFlushAttempt();
            WorldProfileStore.Tick(WorldProfileStore.NowUnixSeconds());
            ClearFlushAttempt();
        }

        /// <summary>
        /// F-3 客机补全（issue 28 / D35，2026-12-20 尘拍板）：客机收到房主 ProfileSync ok 并应用之后、进世界玩家就绪后，
        /// 本地身份 <c>Resolved &amp;&amp; !Trusted</c> 时一次性补弹退化提示（判据单源 Core <see cref="WorldProfileRuntimeRules.ShouldNotifyDegradedClient"/>）。
        /// 落点＝WorldProfileRuntime.Tick 客机支（CoopSyncManager.TickVisualMirror 的 0.25s 拍子，只在 <c>Player.m_localPlayer != null</c>
        /// 之后被调）⇒ 天然避免加载画面弹丢；一次性闩由 <see cref="NotifyDegradedOnce"/> 承担（退世界 <see cref="ResetOnExitWorldState"/> 复位）。
        /// 房主/服务器进程原路径（DouluoDalu.cs SoulState.Ensure 的 <c>!id.Trusted</c>）保持不动，不经过本方法。
        /// </summary>
        private static void TickClientDegradedHint()
        {
            bool resolved = false;
            bool trusted = false;
            // 未同步前不解析本地身份（ZNet 可能未就绪）；同步后 ZNet 必已就绪，ResolveLocal 读到真实后端。
            if (WorldMutationRuntime.IsSynced)
            {
                WorldIdentityRules.WorldIdentityToken id = WorldIdentityHost.ResolveLocal();
                resolved = id.Resolved;
                trusted = id.Trusted;
            }
            if (WorldProfileRuntimeRules.ShouldNotifyDegradedClient(
                    WorldProfileStore.IsServerProcess,
                    WorldMutationRuntime.IsSynced,
                    Player.m_localPlayer != null,
                    resolved,
                    trusted,
                    s_degradedHintShown))
            {
                NotifyDegradedOnce(WorldIdentityRules.DegradedHintZh);
            }
        }

        /// <summary>SavePlayerProfile 时机 / 管理员 mutation 成功后：强制落盘（脏标只在写成功后清）。</summary>
        public static void FlushForced()
        {
            FlushIfDirty();
        }

        /// <summary>断线/退世界：强制落盘（尚未 ResetOnExitWorld 清场前调用）。</summary>
        public static void FlushOnExitWorld()
        {
            FlushIfDirty();
        }

        /// <summary>插件 OnApplicationQuit：最后强制落盘（5s 脏窗口内退出不丢进度）。</summary>
        public static void FlushOnQuit()
        {
            FlushIfDirty();
        }

        private static void FlushIfDirty()
        {
            if (!WorldProfileStore.IsWritable) return;
            if (!WorldProfileStore.HasPendingWrites) return;
            MarkFlushAttempt();
            WorldProfileStore.FlushNow(WorldProfileStore.NowUnixSeconds());
            ClearFlushAttempt();
        }

        /// <summary>只读传播：运行期只读 ⇒ SoulState.IsReadOnly=true + 人话单源 ReadOnlyHintZh。</summary>
        private static void PropagateReadOnly(SoulState localSoul)
        {
            if (localSoul == null || localSoul.IsReadOnly) return;
            if (!IsReadOnly) return;
            localSoul.IsReadOnly = true;
            localSoul.SchemaWarning = ReadOnlyHintZh;
            NotifyReadOnlyOnce(localSoul.SchemaWarning);
        }
    }
}
