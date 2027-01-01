using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace DouluoDalu
{
    // ============================================================================================
    // B5（2026-12-18，mp-world-store spec §4.1~§4.5 / §7.5.7）：权威写协议宿主层。
    //   · 4 条 RPC 常量与 4 个薄壳处理入口（注册唯一在 CoopSyncManager.EnsureWorldRpcs 段末）；
    //   · 服务器侧：八步准入 → 只收意图 + 参数 → WorldMutationRules.Apply 在自己副本重算 → 回执；
    //   · 客机侧：挂起表 + 5s 超时 + 整体回滚到 s_lastAuthoritative 深拷贝 + P8-a 居中提示；
    //     收到 ProfileSync ok 以权威值覆盖本地 SoulState 后才清角色侧（顺序锁客机版）；
    //   · 弱权威例外 P9-a：Spirit/Cooldowns 本地执行 + 5s 周期上报 + 服务器域夹取；
    //   · 零异常收口子句 / 零 Task / 零 Thread / 零 async（新文件 Gate b 额度 0 + spec §2.6）。
    // ============================================================================================
    public static class WorldMutationRuntime
    {
        private const string LogPrefix = "[WorldMutation] ";

        public const string RpcProfileRequest = "DdWorldProfileRequest";
        public const string RpcProfileSync = "DdWorldProfileSync";
        public const string RpcMutation = "DdWorldMutation";
        public const string RpcMutationAck = "DdWorldMutationAck";

        private static readonly WorldMutationPendingTable s_pending = new WorldMutationPendingTable();
        private static readonly Dictionary<string, string> s_lastAuthoritative = new Dictionary<string, string>(StringComparer.Ordinal);
        private static readonly Dictionary<string, string> s_lastObserved = new Dictionary<string, string>(StringComparer.Ordinal);
        // B9 受控扩展（B6 O2）：food 子对象权威/观测快照（独立于 S1 15 键 data，P6-a1）。
        private static readonly Dictionary<string, string> s_lastAuthoritativeFood = new Dictionary<string, string>(StringComparer.Ordinal);
        private static readonly Dictionary<string, string> s_lastObservedFood = new Dictionary<string, string>(StringComparer.Ordinal);
        // 成长路线批 B2（spec §2.4）：growth 子对象权威/观测快照（同 food 口径：独立于 S1 15 键）。
        private static readonly Dictionary<string, string> s_lastAuthoritativeGrowth = new Dictionary<string, string>(StringComparer.Ordinal);
        private static readonly Dictionary<string, string> s_lastObservedGrowth = new Dictionary<string, string>(StringComparer.Ordinal);
        private static readonly WorldMutationStrongQueue s_strongQueue = new WorldMutationStrongQueue();
        private static readonly List<WorldMutationPendingEntry> s_expiredScratch = new List<WorldMutationPendingEntry>();
        private static readonly Dictionary<long, List<string>> s_syncChunks = new Dictionary<long, List<string>>();
        private static readonly Dictionary<long, int> s_syncChunkCount = new Dictionary<long, int>();
        private static readonly Dictionary<long, SkillRateLimitWindow> s_mutationWindows = new Dictionary<long, SkillRateLimitWindow>();
        // mp-client-restrict-relax（R3 · Q1）：服务端 reqId 幂等备忘表（只记强 op，命中即重发上次 ack，绝不再 Apply）。
        private static readonly WorldMutationAckMemoTable s_ackMemo = new WorldMutationAckMemoTable();

        private static bool s_synced;
        private static bool s_strongInFlight;
        private static int s_consecutiveFailures;
        private static long s_nextProfileReqId;
        private static float s_nextProfileRequestAt;
        private static float s_nextWeakReportAt;
        private static float s_nextStrongSendAt;
        private static bool s_notSyncedLogged;
        // mp-client-restrict-relax（R1）：连续超时触顶后的自检重拉窗（进只读前的最后一道自愈）。
        private static bool s_readOnlySelfCheckActive;
        private static float s_readOnlySelfCheckUntil;
        // mp-client-restrict-relax（R8）：ProfileSync 被拒后周期重试（取代旧 s_profileSyncFatal 永久放弃）。
        private static float s_profileSyncRejectedUntil;
        private static bool s_profileSyncRejectedLogged;
        // mp-client-restrict-relax（R10）：空 Player 时 purge 推迟到下一拍幂等补做。
        private static bool s_purgeRetryPending;

        public static bool IsSynced { get { return s_synced; } }
        public static int PendingCount { get { return s_pending.Count; } }
        public static int ConsecutiveFailures { get { return s_consecutiveFailures; } }
        public static bool StrongInFlight { get { return s_strongInFlight; } }
        public static bool HasAuthoritative { get { return s_lastAuthoritative.Count > 0; } }
        public static bool HasAuthoritativeGrowth { get { return s_lastAuthoritativeGrowth.Count > 0; } }

        /// <summary>退世界清场（由 WorldProfileRuntime.ResetOnExitWorldState 调用）。</summary>
        public static void ResetOnExitWorld()
        {
            s_pending.Clear();
            s_lastAuthoritative.Clear();
            s_lastObserved.Clear();
            s_lastAuthoritativeFood.Clear();
            s_lastObservedFood.Clear();
            s_lastAuthoritativeGrowth.Clear();
            s_lastObservedGrowth.Clear();
            s_strongQueue.Clear();
            s_expiredScratch.Clear();
            s_syncChunks.Clear();
            s_syncChunkCount.Clear();
            s_mutationWindows.Clear();
            s_ackMemo.Clear();
            s_synced = false;
            s_strongInFlight = false;
            s_consecutiveFailures = 0;
            s_nextProfileReqId = 0L;
            s_nextProfileRequestAt = 0f;
            s_nextWeakReportAt = 0f;
            s_nextStrongSendAt = 0f;
            s_notSyncedLogged = false;
            s_readOnlySelfCheckActive = false;
            s_readOnlySelfCheckUntil = 0f;
            s_profileSyncRejectedUntil = 0f;
            s_profileSyncRejectedLogged = false;
            s_purgeRetryPending = false;
        }

        // ========================================================================================
        // 客机驱动（由 WorldProfileRuntime.Tick 每拍调用；服务器/离线首行早退）
        // ========================================================================================

        private static bool TryGetServerPeerId(out long peerId)
        {
            peerId = 0L;
            if (ZNet.instance == null) return false;
            var sp = ZNet.instance.GetServerPeer();
            if (sp == null) return false;
            peerId = sp.m_uid;
            return peerId != 0L;
        }

        public static void TickClient(SoulState localSoul, float now)
        {
            if (ZNet.instance == null || ZRoutedRpc.instance == null) return;
            if (ZNet.instance.IsServer()) return;
            if (ZNet.instance.GetPeerConnections() <= 0) return;
            long serverPeerId;
            if (!TryGetServerPeerId(out serverPeerId)) return;
            if (!s_synced)
            {
                // mp-client-restrict-relax（R1）：自检窗到期仍未拿回权威档 ⇒ 真进只读（顺序先于 SendProfileRequest）。
                if (s_readOnlySelfCheckActive && now >= s_readOnlySelfCheckUntil)
                {
                    s_readOnlySelfCheckActive = false;
                    s_readOnlySelfCheckUntil = 0f;
                    WorldProfileRuntime.MarkClientChannelReadOnly();
                    DouluoPlugin.ShowMsg(WorldMutationClientRules.ChannelReadOnlyPromptZh);
                    AdminAuditLog.Log(WorldMutationClientRules.AuditOpChannelReadOnly, "client", "mutation",
                        s_consecutiveFailures.ToString(CultureInfo.InvariantCulture), "readonly",
                        WorldMutationClientRules.ChannelReadOnlyPromptZh);
                }
                if (now >= s_nextProfileRequestAt && now >= s_profileSyncRejectedUntil)
                {
                    SendProfileRequest(serverPeerId, now);
                }
                return;
            }
            // mp-client-restrict-relax（R10）：空 Player 时推迟的老档清理在已同步后幂等补做（IsPurged 保证幂等）。
            if (s_purgeRetryPending) PurgeClientCharacterSide();
            StartNextStrong();
            PollClientFoodDiff();
            SweepExpired(now);
            WeakReport(localSoul, serverPeerId, now);
        }

        private static void SendProfileRequest(long serverPeerId, float now)
        {
            s_nextProfileRequestAt = now + WorldMutationClientRules.TimeoutSeconds;
            s_nextProfileReqId++;
            if (s_nextProfileReqId <= 0L) s_nextProfileReqId = 1L;
            var pkg = new ZPackage();
            pkg.Write(s_nextProfileReqId);
            pkg.Write(SkillOwnerIdentity.LocalOwnerId() ?? "");
            ZRoutedRpc.instance.InvokeRoutedRPC(serverPeerId, RpcProfileRequest, pkg);
        }

        private static void WeakReport(SoulState localSoul, long serverPeerId, float now)
        {
            if (localSoul == null) return;
            if (now < s_nextWeakReportAt) return;
            s_nextWeakReportAt = now + WorldProfileStoreRules.FlushIntervalSeconds;
            // bug 01 护栏：客机本地无魂而权威基线有魂 ⇒ 本次弱上报（Spirit/Cooldowns）不得发出。
            bool persistCd = DouluoPlugin.CfgPersistCooldowns != null && DouluoPlugin.CfgPersistCooldowns.Value;
            string authSoulId = SoulSaveCodec.Decode(s_lastAuthoritative, 50f, persistCd).SoulId ?? "";
            if (WorldMutationDiffRules.ShouldSuppressWeakReport(localSoul.SoulId, authSoulId))
            {
                LogWarning("weak report suppressed: local soul blank against authoritative");
                return;
            }
            if (!float.IsNaN(localSoul.Spirit) && !float.IsInfinity(localSoul.Spirit))
            {
                var p = new Dictionary<string, string>(StringComparer.Ordinal);
                p["spirit"] = localSoul.Spirit.ToString("R", CultureInfo.InvariantCulture);
                SendMutation(serverPeerId, WorldMutationOps.OpSetSpirit, p, true);
            }
            string cdText = localSoul.CooldownText() ?? "";
            if (cdText.Length == 0)
            {
                SendMutation(serverPeerId, WorldMutationOps.OpClearCooldowns, new Dictionary<string, string>(StringComparer.Ordinal), true);
            }
            // B9 受控扩展（B6 O2 / P9-a）：魂肴冷却时间戳（弱权威）周期上报（服务器域夹取后写 food 子对象）。
            Player foodPlayer = Player.m_localPlayer;
            if (foodPlayer != null && foodPlayer.m_customData != null)
            {
                Dictionary<string, string> foodSnap = WorldFoodProfileRules.ExtractFromCustomData(foodPlayer.m_customData);
                var foodParam = new Dictionary<string, string>(StringComparer.Ordinal);
                foodParam["foodCooldownsJson"] = WorldMutationWire.SerializeStringMap(WorldFoodProfileRules.CooldownsOnly(foodSnap));
                SendMutation(serverPeerId, WorldMutationOps.OpSetFoodCooldowns, foodParam, true);
            }
        }

        /// <summary>B9：客机轮询本地角色侧 food 键快照，生效态（强权威）变化 ⇒ 入强队列（OpSetActiveFoods）。</summary>
        private static void PollClientFoodDiff()
        {
            Player p = Player.m_localPlayer;
            if (p == null || p.m_customData == null) return;
            Dictionary<string, string> current = WorldFoodProfileRules.ExtractFromCustomData(p.m_customData);
            if (WorldFoodProfileRules.StrongEquals(s_lastObservedFood, current)) return;
            List<WorldMutationIntent> intents = WorldMutationDiffRules.DeriveFoodIntents(s_lastObservedFood, current);
            if (intents.Count == 0) return;
            s_lastObservedFood[WorldProfileFoodKeys.KeyActiveFoods] = current[WorldProfileFoodKeys.KeyActiveFoods];
            for (int i = 0; i < intents.Count; i++)
            {
                if (intents[i] != null && !intents[i].Weak) s_strongQueue.Enqueue(intents[i]);
            }
            StartNextStrong();
        }

        /// <summary>B9：服务器本机玩家 food 键 → 自己的世界档案 entry.Food（直写分支，同 SoulState.Save 服务器支）。</summary>
        public static void TickServerFood()
        {
            if (ZNet.instance == null || !ZNet.instance.IsServer()) return;
            if (!WorldProfileStore.IsInitialized || !WorldProfileStore.IsServerProcess) return;
            string key = WorldProfileRuntime.LocalProfileKey;
            if (string.IsNullOrEmpty(key)) return;
            WorldProfileEntry entry = WorldProfileStore.FindProfile(key);
            if (entry == null) return;
            Player p = Player.m_localPlayer;
            if (p == null || p.m_customData == null) return;
            Dictionary<string, string> current = WorldFoodProfileRules.ExtractFromCustomData(p.m_customData);
            if (entry.Food == null) entry.Food = new Dictionary<string, string>(StringComparer.Ordinal);
            if (WorldFoodProfileRules.MapsEqual(entry.Food, current)) return;
            WorldFoodProfileRules.CopyInto(entry.Food, current);
            WorldProfileStore.MarkProfileDirty(key);
        }

        private static void SendMutation(long serverPeerId, int opCode, Dictionary<string, string> param, bool weak)
        {
            long reqId = s_pending.NextRequestId();
            string paramJson = WorldMutationWire.SerializeStringMap(param);
            string error;
            if (!s_pending.TryAdd(reqId, opCode, paramJson, weak, Time.time, out error))
            {
                LogWarning("pending add failed: " + (error ?? ""));
                return;
            }
            var pkg = new ZPackage();
            pkg.Write(reqId);
            pkg.Write(opCode);
            pkg.Write(paramJson);
            pkg.Write("{}");
            ZRoutedRpc.instance.InvokeRoutedRPC(serverPeerId, RpcMutation, pkg);
        }

        /// <summary>客机 Commit 钩子（WorldProfileRuntime.Commit 乐观分支调用）：差量推意图 → 排队逐条发。</summary>
        public static void OnClientCommit(SoulState s)
        {
            if (s == null || WorldProfileStore.IsServerProcess) return;
            if (!s_synced)
            {
                s.ConsumePendingExpGrant();
                if (!s_notSyncedLogged)
                {
                    s_notSyncedLogged = true;
                    LogInfo("commit before profile sync -> optimistic only (no mutation sent)");
                }
                return;
            }
            bool persistCd = DouluoPlugin.CfgPersistCooldowns != null && DouluoPlugin.CfgPersistCooldowns.Value;
            SoulSaveData before = SoulSaveCodec.Decode(s_lastObserved, 50f, persistCd);
            SoulSaveData after = s.ToSaveData(persistCd);
            if (WorldMutationDiffRules.IsBlankSoulReset(before, after))
            {
                // bug 01：本地空白 vs 非空基线 ⇒ 不派生意图、不把观测基线改成空白；丢弃挂起实发额，
                // 标记会话失步，下一拍 TickClient 会重发 ProfileRequest 从房主重拉权威档覆盖本地（自愈）。
                // 注：本分支不调 s_pending.Clear()/s_strongQueue.Clear()，依赖 ApplyProfileSyncOk 的清理。
                s.ConsumePendingExpGrant();
                LogWarning("blank local soul against non-blank baseline -> mutation suppressed, resync requested");
                s_synced = false;
                s_nextProfileRequestAt = 0f;
                s_notSyncedLogged = false;
                return;
            }
            List<WorldMutationIntent> intents = WorldMutationDiffRules.DeriveIntents(before, after, s.ConsumePendingExpGrant());
            UpdateObserved(after, persistCd);
            for (int i = 0; i < intents.Count; i++)
            {
                if (intents[i] != null && !intents[i].Weak) s_strongQueue.Enqueue(intents[i]);
            }
            StartNextStrong();
        }

        private static void UpdateObserved(SoulSaveData after, bool persistCd)
        {
            s_lastObserved.Clear();
            SoulSaveCodec.Encode(after, s_lastObserved, persistCd);
        }

        /// <summary>
        /// 成长路线批 B2（spec §2.4）：客机改本地乐观 growth 快照之后调用——差量推意图（DeriveGrowthIntents）→
        /// 更新观测基准 → 入强队列（OpSetGrowthRoute / OpSetGrowthPreset；不新增 RPC）。
        /// 未同步前与 OnClientCommit 同口径：只保留乐观快照，不发 mutation。
        /// </summary>
        public static void SubmitGrowthChange(IDictionary<string, string> currentGrowth)
        {
            if (currentGrowth == null) return;
            if (WorldProfileStore.IsServerProcess) return;
            if (!s_synced)
            {
                if (!s_notSyncedLogged)
                {
                    s_notSyncedLogged = true;
                    LogInfo("growth commit before profile sync -> optimistic only (no mutation sent)");
                }
                return;
            }
            List<WorldMutationIntent> intents = WorldMutationDiffRules.DeriveGrowthIntents(s_lastObservedGrowth, currentGrowth);
            WorldGrowthProfileRules.CopyInto(s_lastObservedGrowth, currentGrowth);
            for (int i = 0; i < intents.Count; i++)
            {
                if (intents[i] != null && !intents[i].Weak) s_strongQueue.Enqueue(intents[i]);
            }
            StartNextStrong();
        }

        /// <summary>成长路线批 B2：客机权威 growth 快照只读副本（诊断/测试用）。</summary>
        public static Dictionary<string, string> AuthoritativeGrowthSnapshot()
        {
            return new Dictionary<string, string>(s_lastAuthoritativeGrowth, StringComparer.Ordinal);
        }

        /// <summary>成长路线批 B2：客机观测 growth 快照只读副本（诊断/测试用）。</summary>
        public static Dictionary<string, string> ObservedGrowthSnapshot()
        {
            return new Dictionary<string, string>(s_lastObservedGrowth, StringComparer.Ordinal);
        }

        /// <summary>
        /// bug 01：会话权威快照只读副本（SoulState 15 键）。无快照返回空字典。
        /// 用途：客机 Player 重建（死亡复活）时 Ensure 的回灌读源；调用方不得改写返回值以外的东西。
        /// </summary>
        public static Dictionary<string, string> AuthoritativeSoulSnapshot()
        {
            return new Dictionary<string, string>(s_lastAuthoritative, StringComparer.Ordinal);
        }

        /// <summary>
        /// bug 01（M-A1）：客机回灌（Ensure 从会话权威快照建 SoulState）之后，把观测基线对齐到
        /// 本次实际载入的本地态。不这样做：s_lastObserved 可能是「已 Save 未 ack」的乐观态，而回灌来源
        /// s_lastAuthoritative 是较旧的房主确认态 ⇒ 下一次 Save 会把差量派成反向删除意图（OpRemoveRing 等）。
        /// </summary>
        public static void MarkObservedFromClientSoul(SoulState s)
        {
            if (s == null || !s_synced) return;
            bool persistCd = DouluoPlugin.CfgPersistCooldowns != null && DouluoPlugin.CfgPersistCooldowns.Value;
            UpdateObserved(s.ToSaveData(persistCd), persistCd);
        }

        private static void StartNextStrong()
        {
            if (s_strongInFlight || s_strongQueue.Count == 0) return;
            if (Time.time < s_nextStrongSendAt) return;
            long serverPeerId;
            if (!TryGetServerPeerId(out serverPeerId)) return;
            WorldMutationIntent intent = s_strongQueue.Dequeue();
            if (intent == null) return;
            long reqId = s_pending.NextRequestId();
            string paramJson = WorldMutationWire.SerializeStringMap(intent.Param);
            string error;
            if (!s_pending.TryAdd(reqId, intent.OpCode, paramJson, false, Time.time, out error))
            {
                LogWarning("pending add failed: " + (error ?? ""));
                return;
            }
            WorldMutationPendingEntry sentEntry;
            if (s_pending.TryGet(reqId, out sentEntry) && sentEntry != null) sentEntry.Retries = intent.Retries;
            var evidence = new Dictionary<string, string>(StringComparer.Ordinal);
            if (WorldMutationOps.IsIrreversible(intent.OpCode)) evidence["confirmed"] = "1";
            var pkg = new ZPackage();
            pkg.Write(reqId);
            pkg.Write(intent.OpCode);
            pkg.Write(paramJson);
            pkg.Write(WorldMutationWire.SerializeStringMap(evidence));
            s_strongInFlight = true;
            s_nextStrongSendAt = Time.time + WorldMutationClientRules.StrongMinSendIntervalSeconds;
            ZRoutedRpc.instance.InvokeRoutedRPC(serverPeerId, RpcMutation, pkg);
        }

        private static void SweepExpired(float now)
        {
            s_expiredScratch.Clear();
            int n = s_pending.Expire(now, WorldMutationClientRules.TimeoutSeconds, s_expiredScratch);
            if (n <= 0) return;
            for (int i = 0; i < s_expiredScratch.Count; i++)
            {
                WorldMutationPendingEntry e = s_expiredScratch[i];
                if (e == null) continue;
                if (e.Weak)
                {
                    LogWarning("weak report timeout op=" + e.OpCode.ToString(CultureInfo.InvariantCulture));
                    continue;
                }
                // mp-client-restrict-relax（R3 · Q1）：超时先按原 reqId 重发（不回滚、不清队列），
                // 重发期间只计 1 次通道超时（R1 口径）；重发次数用尽才回落 HandleStrongFailure 原语义。
                if (WorldMutationClientRules.ShouldResendAfterTimeout(e.Retries) && TryResendTimedOut(e, now))
                {
                    NoteChannelTimeout(true, WorldMutationErrorCode.None, "");
                    continue;
                }
                HandleStrongFailure(true, WorldMutationErrorCode.None, "");
            }
        }

        /// <summary>mp-client-restrict-relax（R3）：超时重发（同一个 reqId，服务端 memo 去重保证不双算）。</summary>
        private static bool TryResendTimedOut(WorldMutationPendingEntry entry, float now)
        {
            if (entry == null) return false;
            long serverPeerId;
            if (!TryGetServerPeerId(out serverPeerId)) return false;
            string err;
            if (!s_pending.TryAdd(entry.RequestId, entry.OpCode, entry.ParamJson, false, now, out err))
            {
                LogWarning("pending resend add failed: " + (err ?? ""));
                return false;
            }
            WorldMutationPendingEntry resentEntry;
            if (s_pending.TryGet(entry.RequestId, out resentEntry) && resentEntry != null) resentEntry.Retries = entry.Retries + 1;
            var evidence = new Dictionary<string, string>(StringComparer.Ordinal);
            if (WorldMutationOps.IsIrreversible(entry.OpCode)) evidence["confirmed"] = "1";
            var pkg = new ZPackage();
            pkg.Write(entry.RequestId);
            pkg.Write(entry.OpCode);
            pkg.Write(entry.ParamJson ?? "");
            pkg.Write(WorldMutationWire.SerializeStringMap(evidence));
            s_strongInFlight = true;
            s_nextStrongSendAt = Time.time + WorldMutationClientRules.StrongMinSendIntervalSeconds;
            LogWarning("strong timeout -> resend op=" + entry.OpCode + " retries=" + (entry.Retries + 1));
            ZRoutedRpc.instance.InvokeRoutedRPC(serverPeerId, RpcMutation, pkg);
            return true;
        }

        private static void HandleStrongFailure(bool timeout, WorldMutationErrorCode code, string errZh)
        {
            s_strongInFlight = false;
            if (WorldMutationClientRules.ShouldRollback(false))
            {
                // mp-client-restrict-relax（R2）：只回滚失败那条的后果，不再清空强队列（其余合法意图继续发）。
                RollbackToAuthoritative();
            }
            string prompt = timeout
                ? WorldMutationClientRules.TimeoutPromptZhLocalized()
                : WorldMutationClientRules.RejectPromptZh(errZh);
            DouluoPlugin.ShowMsg(prompt);
            LogWarning("strong mutation failed timeout=" + (timeout ? "true" : "false") + " code=" + code + " detail=" + (errZh ?? ""));
            NoteChannelTimeout(timeout, code, errZh);
        }

        /// <summary>
        /// mp-client-restrict-relax（R1/R3）：计通道失败 + 审计 + 只读判定（不含回滚、不含弹字）。
        /// 由 HandleStrongFailure（业务拒绝/超时用尽）与 SweepExpired（重发中途）共用；
        /// 只有「强且超时」计入失败；触顶后先自检重拉 ProfileSync（进只读前的自愈出口），自检再失败才真进只读。
        /// </summary>
        private static void NoteChannelTimeout(bool timeout, WorldMutationErrorCode code, string errZh)
        {
            if (!WorldMutationClientRules.ShouldCountChannelFailure(false, timeout)) return;
            s_consecutiveFailures++;
            AdminAuditLog.Log(WorldMutationClientRules.AuditOpMutateReject, "client", "mutation",
                timeout ? "timeout" : code.ToString(), "failed", string.IsNullOrEmpty(errZh) ? "" : errZh);
            if (!WorldMutationClientRules.ReachesChannelReadOnly(s_consecutiveFailures)) return;
            if (!s_readOnlySelfCheckActive)
            {
                s_readOnlySelfCheckActive = true;
                s_readOnlySelfCheckUntil = Time.time + WorldMutationClientRules.ReadOnlySelfCheckSeconds;
                s_synced = false;
                s_nextProfileRequestAt = 0f;
                // 审察注意点②：自检期间 TickClient 走 !s_synced 早退（不再泵队/扫超时）⇒
                // 在飞/挂起/队列残留必须顺手复位，防重拉成功后陈旧 delta 意图再发双算。
                s_strongInFlight = false;
                s_pending.Clear();
                s_strongQueue.Clear();
                s_nextStrongSendAt = 0f;
                DouluoPlugin.ShowMsg(WorldMutationClientRules.ChannelSelfCheckPromptZh);
                AdminAuditLog.Log(WorldMutationClientRules.AuditOpChannelReadOnly, "client", "mutation",
                    s_consecutiveFailures.ToString(CultureInfo.InvariantCulture), "selfcheck",
                    WorldMutationClientRules.ChannelSelfCheckPromptZh);
                return;
            }
            WorldProfileRuntime.MarkClientChannelReadOnly();
            DouluoPlugin.ShowMsg(WorldMutationClientRules.ChannelReadOnlyPromptZh);
            AdminAuditLog.Log(WorldMutationClientRules.AuditOpChannelReadOnly, "client", "mutation",
                s_consecutiveFailures.ToString(CultureInfo.InvariantCulture), "readonly",
                WorldMutationClientRules.ChannelReadOnlyPromptZh);
        }

        private static void RollbackToAuthoritative()
        {
            if (s_lastAuthoritative.Count == 0) return;
            SoulState s = SoulState.Local;
            // 返工 A：回滚只回滚成长字段，保留本地弱权威运行态（Spirit/Cooldowns）。
            if (s != null)
            {
                ApplyAuthoritativeToLocal(s_lastAuthoritative, WorldMutationClientRules.ShouldPreserveRuntimeState(false));
                // B9：food 生效态（强）随权威回滚；魂肴冷却（弱）同口径保留本地。
                ApplyAuthoritativeFoodToLocal(s_lastAuthoritativeFood, WorldMutationClientRules.ShouldPreserveRuntimeState(false));
            }
            // 成长路线批 B2（spec §2.4）：growth 与 food 对称——失败回滚时一并回到权威快照。
            ApplyAuthoritativeGrowthToLocal(s_lastAuthoritativeGrowth);
            CopyInto(s_lastObserved, s_lastAuthoritative);
            WorldFoodProfileRules.CopyInto(s_lastObservedFood, s_lastAuthoritativeFood);
            WorldGrowthProfileRules.CopyInto(s_lastObservedGrowth, s_lastAuthoritativeGrowth);
        }

        // ========================================================================================
        // 客机收包：ProfileSync（分块拼装）/ MutationAck（reqId 配对）
        // ========================================================================================

        public static void OnRpcProfileSync(long sender, ZPackage pkg)
        {
            if (ZNet.instance == null || ZRoutedRpc.instance == null || ZNet.instance.IsServer()) return;
            if (!IsServerPeerSender(sender)) return;
            long reqId = pkg.ReadLong();
            bool ok = pkg.ReadBool();
            int errCodeRaw = pkg.ReadInt();
            int serverFormatVersion = pkg.ReadInt();
            int chunkIndex = pkg.ReadInt();
            int chunkCount = pkg.ReadInt();
            string chunk = pkg.ReadString() ?? "";
            string foodJson = pkg.ReadString() ?? "";
            string growthJson = pkg.ReadString() ?? "";
            if (!ok)
            {
                HandleProfileSyncRejected((WorldMutationErrorCode)errCodeRaw);
                return;
            }
            if (chunkCount <= 0 || chunkIndex < 0 || chunkIndex >= chunkCount) return;
            List<string> chunks;
            if (!s_syncChunks.TryGetValue(reqId, out chunks))
            {
                chunks = new List<string>(chunkCount);
                for (int i = 0; i < chunkCount; i++) chunks.Add(null);
                s_syncChunks[reqId] = chunks;
                s_syncChunkCount[reqId] = chunkCount;
            }
            if (chunks.Count != chunkCount) return;
            chunks[chunkIndex] = chunk;
            for (int i = 0; i < chunks.Count; i++) if (chunks[i] == null) return;
            s_syncChunks.Remove(reqId);
            s_syncChunkCount.Remove(reqId);
            string json;
            if (!WorldMutationWire.TryJoinChunks(chunks, out json)) return;
            Dictionary<string, string> data;
            if (!WorldMutationWire.TryParseStringMap(json, out data) || data == null)
            {
                LogWarning("profile sync payload parse failed -> request retry");
                s_nextProfileRequestAt = Time.time;
                return;
            }
            Dictionary<string, string> food;
            if (!WorldMutationWire.TryParseStringMap(foodJson, out food) || food == null)
            {
                food = new Dictionary<string, string>(StringComparer.Ordinal);
            }
            Dictionary<string, string> growth;
            if (!WorldMutationWire.TryParseStringMap(growthJson, out growth) || growth == null)
            {
                growth = new Dictionary<string, string>(StringComparer.Ordinal);
            }
            ApplyProfileSyncOk(data, food, growth);
        }

        private static void HandleProfileSyncRejected(WorldMutationErrorCode code)
        {
            // mp-client-restrict-relax（R8）：被拒不再「本会话永久放弃」⇒ 15s 周期重试 + 软只读（成功可自愈）。
            // 首次弹字（原 SyncRejectedPromptZh），后续只记 warning（防刷屏）。
            if (!s_profileSyncRejectedLogged)
            {
                s_profileSyncRejectedLogged = true;
                DouluoPlugin.ShowMsg(WorldMutationClientRules.SyncRejectedPromptZh(code, WorldMutationErrorZh.Of(code)));
            }
            LogWarning("profile sync rejected code=" + code + " (retry in " + WorldMutationClientRules.ProfileSyncRejectedRetrySeconds + "s)");
            // R1 审察注意点①：清自检状态，否则 24s 截止会把 R8 的软只读压回硬只读。
            s_readOnlySelfCheckActive = false;
            s_readOnlySelfCheckUntil = 0f;
            s_profileSyncRejectedUntil = Time.time + WorldMutationClientRules.ProfileSyncRejectedRetrySeconds;
            if (code == WorldMutationErrorCode.ProfileReadOnly)
            {
                // 拒绝原因不变（仍拒）；只读改为软只读（ProfileSync 成功后由 ApplyProfileSyncOk 解除）。
                WorldProfileRuntime.MarkProfileSyncReadOnly();
            }
            else if (code == WorldMutationErrorCode.IdentityConflict)
            {
                WorldProfileRuntime.MarkProfileSyncReadOnly();
            }
        }

        private static void ApplyProfileSyncOk(Dictionary<string, string> data, Dictionary<string, string> food, Dictionary<string, string> growth)
        {
            CopyInto(s_lastAuthoritative, data);
            CopyInto(s_lastObserved, data);
            WorldFoodProfileRules.CopyInto(s_lastAuthoritativeFood, food);
            WorldFoodProfileRules.CopyInto(s_lastObservedFood, food);
            WorldGrowthProfileRules.CopyInto(s_lastAuthoritativeGrowth, growth);
            WorldGrowthProfileRules.CopyInto(s_lastObservedGrowth, growth);
            s_pending.Clear();
            s_strongQueue.Clear();
            s_strongInFlight = false;
            s_consecutiveFailures = 0;
            s_readOnlySelfCheckActive = false;
            s_readOnlySelfCheckUntil = 0f;
            s_profileSyncRejectedUntil = 0f;
            s_profileSyncRejectedLogged = false;
            // mp-client-restrict-relax（R8）：解除 ProfileSync 软只读（必须先于 ApplyAuthoritativeToLocal，防被 ApplyLoadResult 覆盖回只读）。
            WorldProfileRuntime.ClearProfileSyncReadOnly();
            // 顺序锁（客机版 spec §6.3）：先用权威值覆盖本地 SoulState，再清角色侧老档（收到 ok 回执前不得清）。
            // ProfileSync ok = 会话基线 ⇒ 全量应用（含 Spirit/Cooldowns），不保留运行态。
            ApplyAuthoritativeToLocal(s_lastAuthoritative, WorldMutationClientRules.ShouldPreserveRuntimeState(true));
            PurgeClientCharacterSide();
            // B9：清角色侧老档之后再投影世界档案 food 子对象（生效态强/冷却弱全量应用：会话基线）。
            ApplyAuthoritativeFoodToLocal(s_lastAuthoritativeFood, false);
            WorldFoodProfileRules.CopyInto(s_lastObservedFood, s_lastAuthoritativeFood);
            // 成长路线批 B2（spec §2.4）：ProfileSync ok 全量应用 growth 快照（与 food 对称）。
            ApplyAuthoritativeGrowthToLocal(s_lastAuthoritativeGrowth);
            WorldGrowthProfileRules.CopyInto(s_lastObservedGrowth, s_lastAuthoritativeGrowth);
            s_synced = true;
            s_nextWeakReportAt = Time.time;
            LogInfo("profile sync applied keys=" + data.Count.ToString(CultureInfo.InvariantCulture));
        }

        private static void ApplyAuthoritativeToLocal(Dictionary<string, string> data, bool preserveRuntimeState)
        {
            SoulState s = SoulState.Local;
            if (s == null || data == null) return;
            // B5 返工 A（P9-a 弱权威本地权威）：preserveRuntimeState=true（强 ack ok / 回滚）时先捕获本地
            // Spirit + Cooldowns 深拷贝，ApplyLoadResult 之后还原⇒只覆盖成长字段（等级/经验/环/技/骨/精调/武魂），
            // 不被服务器 ≤5s 陈旧的弱字段冲掉（默认 CfgPersistCooldowns=false 时 ApplyLoadResult 会
            // Cooldowns.Clear() 且 Spirit=data.Spirit）。ProfileSync ok 传 false ⇒ 全量应用（会话基线）。
            WorldMutationRuntimeState runtimeSnapshot = preserveRuntimeState
                ? WorldMutationClientRules.CaptureRuntimeState(s.Spirit, s.Cooldowns)
                : null;
            var working = new Dictionary<string, string>(data, StringComparer.Ordinal);
            float baseVal = DouluoPlugin.CfgSpiritBase != null ? DouluoPlugin.CfgSpiritBase.Value : 80f;
            float perLevel = DouluoPlugin.CfgSpiritPerLevel != null ? DouluoPlugin.CfgSpiritPerLevel.Value : 2.5f;
            float initSpirit = SpiritRules.BaseMax(1, baseVal, perLevel);
            bool persistCd = DouluoPlugin.CfgPersistCooldowns != null && DouluoPlugin.CfgPersistCooldowns.Value;
            SchemaLoadResult loadResult = SchemaMigrator.LoadAndMigrate(
                working,
                SoulSaveCodec.CurrentSchemaVersion,
                SchemaMigrator.DefaultMigrations,
                null,
                initSpirit,
                persistCd,
                msg => { if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[Schema] " + msg); });
            SoulState.ApplyLoadResult(s, loadResult, persistCd);
            if (runtimeSnapshot != null)
            {
                s.Spirit = runtimeSnapshot.Spirit;
                s.Cooldowns = runtimeSnapshot.Cooldowns;
            }
            s.RefreshPassiveBonus();
        }

        /// <summary>B9：把权威 food 子对象投影到本机角色侧 m_customData（preserveCooldowns=true 时不动本地冷却键）。</summary>
        private static void ApplyAuthoritativeFoodToLocal(Dictionary<string, string> food, bool preserveCooldowns)
        {
            Player p = Player.m_localPlayer;
            if (p == null || p.m_customData == null) return;
            WorldFoodProfileRules.ApplyToCustomData(p.m_customData, food, preserveCooldowns);
        }

        /// <summary>成长路线批 B2：把权威 growth 快照投影到客机本地会话快照（GrowthRouteRuntime；无角色侧落点）。</summary>
        private static void ApplyAuthoritativeGrowthToLocal(Dictionary<string, string> growth)
        {
            GrowthRouteRuntime.ApplyAuthoritativeGrowth(growth);
        }

        private static void PurgeClientCharacterSide()
        {
            Player p = Player.m_localPlayer;
            if (p == null || p.m_customData == null)
            {
                // mp-client-restrict-relax（R10 · Q5）：空 Player 不再静默早退 ⇒ 记一行 warning + 下一拍幂等补做。
                s_purgeRetryPending = true;
                LogWarning("legacy purge deferred: local player not ready");
                return;
            }
            if (LegacyCharacterPurgeRules.IsPurged(p.m_customData)) { s_purgeRetryPending = false; return; }
            PurgeResult purged = LegacyCharacterPurgeRules.Purge(p.m_customData);
            LegacyCharacterPurgeRules.MarkPurged(p.m_customData);
            s_purgeRetryPending = false;
            LogInfo("legacy character data purged (after profile sync ok) keys=" + purged.RemovedCount.ToString(CultureInfo.InvariantCulture));
        }

        public static void OnRpcMutationAck(long sender, ZPackage pkg)
        {
            if (ZNet.instance == null || ZRoutedRpc.instance == null || ZNet.instance.IsServer()) return;
            if (!IsServerPeerSender(sender)) return;
            long reqId = pkg.ReadLong();
            bool ok = pkg.ReadBool();
            int errCodeRaw = pkg.ReadInt();
            string errZh = pkg.ReadString() ?? "";
            string profileJson = pkg.ReadString() ?? "";
            string foodJson = pkg.ReadString() ?? "";
            string growthJson = pkg.ReadString() ?? "";
            WorldMutationPendingEntry entry;
            if (!s_pending.Complete(reqId, out entry)) return; // 伪造/迟到回执：不配对不清账
            if (ok)
            {
                s_consecutiveFailures = 0;
                Dictionary<string, string> data;
                Dictionary<string, string> food;
                if (!WorldMutationWire.TryParseStringMap(foodJson, out food) || food == null)
                {
                    food = new Dictionary<string, string>(StringComparer.Ordinal);
                }
                Dictionary<string, string> growth;
                if (!WorldMutationWire.TryParseStringMap(growthJson, out growth) || growth == null)
                {
                    growth = new Dictionary<string, string>(StringComparer.Ordinal);
                }
                if (WorldMutationWire.TryParseStringMap(profileJson, out data) && data != null)
                {
                    CopyInto(s_lastAuthoritative, data);
                    WorldFoodProfileRules.CopyInto(s_lastAuthoritativeFood, food);
                    WorldGrowthProfileRules.CopyInto(s_lastAuthoritativeGrowth, growth);
                    if (!entry.Weak)
                    {
                        CopyInto(s_lastObserved, data);
                        // 返工 A：强 ack ok 只应用成长字段，保留客机本地 Spirit/Cooldowns（弱权威本地权威）。
                        ApplyAuthoritativeToLocal(s_lastAuthoritative, WorldMutationClientRules.ShouldPreserveRuntimeState(false));
                        // B9（B6 O2 验收④）：强 ack 只覆盖 food 生效态（强），保留客机本地魂肴冷却（弱，同返工 A 口径）。
                        ApplyAuthoritativeFoodToLocal(s_lastAuthoritativeFood, WorldMutationClientRules.ShouldPreserveRuntimeState(false));
                        WorldFoodProfileRules.CopyInto(s_lastObservedFood, s_lastAuthoritativeFood);
                        // 成长路线批 B2：强 ack 覆盖本地乐观 growth 快照（spec §2.4）。
                        ApplyAuthoritativeGrowthToLocal(s_lastAuthoritativeGrowth);
                        WorldGrowthProfileRules.CopyInto(s_lastObservedGrowth, s_lastAuthoritativeGrowth);
                    }
                }
                if (!entry.Weak)
                {
                    s_strongInFlight = false;
                    StartNextStrong();
                }
                return;
            }
            WorldMutationErrorCode code = (WorldMutationErrorCode)errCodeRaw;
            string detail = string.IsNullOrEmpty(errZh) ? WorldMutationErrorZh.Of(code) : errZh;
            if (entry.Weak)
            {
                LogWarning("weak mutation rejected op=" + entry.OpCode.ToString(CultureInfo.InvariantCulture) + " code=" + code);
                return;
            }
            // mp-fix-world-mutation-sync（issue 04）：RateLimited 是瞬态拒绝 ⇒ 退避重试（不回滚/不弹不合法/不计失败）；
            // 重试耗尽或其它拒绝码 ⇒ 回落 HandleStrongFailure 原语义。
            if (!entry.Weak && WorldMutationClientRules.ShouldDeferRateLimit(code, entry.Retries))
            {
                s_strongInFlight = false;
                Dictionary<string, string> retryParam;
                if (WorldMutationWire.TryParseStringMap(entry.ParamJson, out retryParam) && retryParam != null)
                {
                    s_strongQueue.PushFront(new WorldMutationIntent
                    {
                        OpCode = entry.OpCode,
                        Param = retryParam,
                        Weak = false,
                        Retries = entry.Retries + 1
                    });
                    s_nextStrongSendAt = Time.time + WorldMutationClientRules.RateLimitedRetryDelaySeconds;
                    LogWarning("rate limited -> defer op=" + entry.OpCode + " retries=" + (entry.Retries + 1));
                    return;
                }
            }
            HandleStrongFailure(false, code, detail);
        }

        private static bool IsServerPeerSender(long sender)
        {
            long serverPeerId;
            return TryGetServerPeerId(out serverPeerId) && sender == serverPeerId;
        }

        private static void CopyInto(Dictionary<string, string> target, Dictionary<string, string> source)
        {
            if (target == null) return;
            target.Clear();
            if (source == null) return;
            foreach (KeyValuePair<string, string> kv in source) target[kv.Key] = kv.Value;
        }

        // ========================================================================================
        // 服务器收包：ProfileRequest（身份/绑定/建档 → 分块下发权威档案）
        // ========================================================================================

        private static bool ServerReadOnly()
        {
            return WorldProfileStore.IsReadOnly || WorldProfileRuntime.IsReadOnly;
        }

        public static void OnRpcProfileRequest(long sender, ZPackage pkg)
        {
            if (ZNet.instance == null || ZRoutedRpc.instance == null || !ZNet.instance.IsServer()) return;
            long reqId = pkg.ReadLong();
            string claimedPlayerId = pkg.ReadString() ?? "";
            ZNetPeer peer = ZNet.instance.GetPeer(sender);
            if (peer == null) return; // 未就绪/未知 peer：静默丢弃（B3 移交 #2）
            WorldIdentityRules.WorldIdentityToken id = WorldIdentityHost.ResolvePeer(peer);
            if (!id.Resolved) return; // 未就绪 peer 静默丢弃（等下一帧/重试）
            if (claimedPlayerId.Length > 0 && !string.Equals(claimedPlayerId, id.PlayerId, StringComparison.Ordinal))
            {
                SendProfileSyncRejected(sender, reqId, WorldMutationErrorCode.IdentityConflict);
                return;
            }
            long nowUnix = WorldProfileStore.NowUnixSeconds();
            string displayName = WorldIdentityHost.PeerDisplayName(peer);
            string key = WorldIdentityHost.ProfileKey(id);
            bool existedBefore = WorldProfileStore.FindProfile(key) != null;
            WorldIdentityRules.WorldBindDecision decision = WorldIdentityHost.BindOrVerify(id, displayName, nowUnix);
            if (decision == WorldIdentityRules.WorldBindDecision.Conflict)
            {
                SendProfileSyncRejected(sender, reqId, WorldMutationErrorCode.IdentityConflict);
                return;
            }
            if (decision == WorldIdentityRules.WorldBindDecision.Invalid)
            {
                SendProfileSyncRejected(sender, reqId, ServerReadOnly() ? WorldMutationErrorCode.ProfileReadOnly : WorldMutationErrorCode.NotReady);
                return;
            }
            bool created = false;
            WorldProfileEntry entry = WorldProfileStore.GetOrCreateProfile(key, id.Token, id.Trusted, id.PlayerId, displayName, nowUnix, out created);
            if (entry == null)
            {
                SendProfileSyncRejected(sender, reqId, ServerReadOnly() ? WorldMutationErrorCode.ProfileReadOnly : WorldMutationErrorCode.NotReady);
                return;
            }
            bool createdNow = created || (!existedBefore && WorldProfileStore.FindProfile(key) != null);
            if (createdNow)
            {
                WorldProfileRuntime.MarkFlushAttempt();
                bool flushed = WorldProfileStore.FlushNow(nowUnix);
                WorldProfileRuntime.ClearFlushAttempt();
                if (!flushed)
                {
                    SendProfileSyncRejected(sender, reqId, WorldMutationErrorCode.ProfileReadOnly);
                    return;
                }
            }
            SendProfileSyncOk(sender, reqId, WorldMutationWire.SerializeStringMap(entry.Data),
                WorldMutationWire.SerializeStringMap(entry.Food), WorldMutationWire.SerializeStringMap(entry.Growth));
        }

        private static void SendProfileSyncOk(long target, long reqId, string json, string foodJson, string growthJson)
        {
            List<string> chunks = WorldMutationWire.SplitChunks(json, WorldMutationWire.MaxChunkChars);
            for (int i = 0; i < chunks.Count; i++)
            {
                var reply = new ZPackage();
                reply.Write(reqId);
                reply.Write(true);
                reply.Write((int)WorldMutationErrorCode.None);
                reply.Write(WorldProfileDocumentCodec.CurrentFormatVersion);
                reply.Write(i);
                reply.Write(chunks.Count);
                reply.Write(chunks[i] ?? "");
                reply.Write(foodJson ?? "");
                reply.Write(growthJson ?? "");
                ZRoutedRpc.instance.InvokeRoutedRPC(target, RpcProfileSync, reply);
            }
        }

        private static void SendProfileSyncRejected(long target, long reqId, WorldMutationErrorCode code)
        {
            var reply = new ZPackage();
            reply.Write(reqId);
            reply.Write(false);
            reply.Write((int)code);
            reply.Write(WorldProfileDocumentCodec.CurrentFormatVersion);
            reply.Write(0);
            reply.Write(1);
            reply.Write("");
            reply.Write("");
            reply.Write("");
            ZRoutedRpc.instance.InvokeRoutedRPC(target, RpcProfileSync, reply);
        }

        // ========================================================================================
        // 服务器收包：Mutation（八步准入 → 在自己副本 WorldMutationRules.Apply 重算 → ack）
        // ========================================================================================

        public static void OnRpcMutation(long sender, ZPackage pkg)
        {
            if (ZNet.instance == null || ZRoutedRpc.instance == null || !ZNet.instance.IsServer()) return;
            long reqId = pkg.ReadLong();
            int opCode = pkg.ReadInt();
            string paramJson = pkg.ReadString() ?? "";
            string evidenceJson = pkg.ReadString() ?? "";
            // mp-client-restrict-relax（R3 · Q1）：reqId 幂等备忘表（只记强 op）——重发的同一 reqId 命中即重发上次 ack，
            // 绝不再 Apply（插在任何 BindOrVerify / 准入 / 限速 / Apply 之前；不绕过任何准入）。
            WorldMutationAckMemo memo;
            if (s_ackMemo.TryGet(sender, reqId, out memo) && memo != null)
            {
                SendMutationAck(sender, memo.ReqId, memo.Ok, memo.Code, memo.ErrZh, memo.ProfileJson, memo.FoodJson, memo.GrowthJson);
                return;
            }
            ZNetPeer peer = ZNet.instance.GetPeer(sender);
            if (peer == null) return; // 未就绪/未知 peer：静默丢弃
            WorldIdentityRules.WorldIdentityToken id = WorldIdentityHost.ResolvePeer(peer);
            if (!id.Resolved) return; // 未就绪 peer 静默丢弃
            long nowUnix = WorldProfileStore.NowUnixSeconds();
            string displayName = WorldIdentityHost.PeerDisplayName(peer);
            string key = WorldIdentityHost.ProfileKey(id);
            bool existedBefore = WorldProfileStore.FindProfile(key) != null;
            WorldIdentityRules.WorldBindDecision bind = WorldIdentityHost.BindOrVerify(id, displayName, nowUnix);
            bool created = false;
            WorldProfileEntry entry = null;
            if (bind == WorldIdentityRules.WorldBindDecision.FirstBind || bind == WorldIdentityRules.WorldBindDecision.SameToken)
            {
                entry = WorldProfileStore.GetOrCreateProfile(key, id.Token, id.Trusted, id.PlayerId, displayName, nowUnix, out created);
                bool createdNow = created || (!existedBefore && entry != null);
                if (createdNow && entry != null)
                {
                    WorldProfileRuntime.MarkFlushAttempt();
                    bool flushed = WorldProfileStore.FlushNow(nowUnix);
                    WorldProfileRuntime.ClearFlushAttempt();
                    if (!flushed)
                    {
                        RejectMutation(sender, reqId, id, opCode, WorldMutationErrorCode.ProfileReadOnly, "");
                        return;
                    }
                }
            }
            Dictionary<string, string> param;
            bool paramValid = WorldMutationWire.TryParseStringMap(paramJson, out param);
            Dictionary<string, string> evidence;
            bool evidenceValid = WorldMutationWire.TryParseStringMap(evidenceJson, out evidence);
            string confirmedRaw = "";
            if (evidenceValid && evidence != null) evidence.TryGetValue("confirmed", out confirmedRaw);
            bool confirmed = string.Equals(confirmedRaw, "1", StringComparison.Ordinal)
                || string.Equals(confirmedRaw, "true", StringComparison.OrdinalIgnoreCase);
            bool readOnly = ServerReadOnly();
            var gate = new WorldMutationAdmissionInput
            {
                PeerReady = true,
                IdentityResolved = true,
                BindingConflict = bind == WorldIdentityRules.WorldBindDecision.Conflict,
                BindingInvalid = bind == WorldIdentityRules.WorldBindDecision.Invalid,
                StoreReadOnly = readOnly,
                OpCode = opCode,
                ParamValid = paramValid,
                Confirmed = confirmed,
                RateAllowed = true,
                ProfileExists = entry != null,
                ProfileReadOnly = readOnly
            };
            WorldMutationErrorCode err = WorldMutationAdmissionRules.Admit(gate);
            if (err != WorldMutationErrorCode.None) { RejectMutation(sender, reqId, id, opCode, err, ""); return; }
            bool rateOk = true;
            if (!WorldMutationRateLimit.IsWeakOp(opCode))
            {
                SkillRateLimitWindow window;
                if (!s_mutationWindows.TryGetValue(sender, out window)) window = null;
                rateOk = SkillRateLimitRules.Admit(ref window, Time.time,
                    WorldMutationRateLimit.RateLimitPerWindow, WorldMutationRateLimit.RateLimitWindowSeconds);
                s_mutationWindows[sender] = window;
            }
            gate.RateAllowed = rateOk;
            gate.ProfileExists = entry != null;
            err = WorldMutationAdmissionRules.Admit(gate);
            if (err != WorldMutationErrorCode.None) { RejectMutation(sender, reqId, id, opCode, err, ""); return; }
            if (entry == null || entry.Data == null) { RejectMutation(sender, reqId, id, opCode, WorldMutationErrorCode.ServerInternal, "档案条目缺失"); return; }
            if (entry.Food == null) entry.Food = new Dictionary<string, string>(StringComparer.Ordinal);
            if (entry.Growth == null) entry.Growth = new Dictionary<string, string>(StringComparer.Ordinal);
            SoulSaveData data = SoulSaveCodec.Decode(entry.Data);
            WorldMutationLimits limits = BuildServerLimits(data);
            WorldMutationResult result = WorldMutationRules.Apply(data, entry.Food, entry.Growth, opCode, param, limits);
            if (!result.Ok)
            {
                RejectMutation(sender, reqId, id, opCode, result.ErrorCode, result.ErrorZh);
                return;
            }
            bool persistCd = DouluoPlugin.CfgPersistCooldowns != null && DouluoPlugin.CfgPersistCooldowns.Value;
            SoulSaveCodec.Encode(data, entry.Data, persistCd);
            entry.UpdatedUnix = nowUnix;
            WorldProfileStore.MarkProfileDirty(key);
            if (!WorldMutationRateLimit.IsWeakOp(opCode)) WorldProfileRuntime.FlushForced();
            string profileJson = WorldMutationWire.SerializeStringMap(entry.Data);
            string foodJson = WorldMutationWire.SerializeStringMap(entry.Food);
            string growthJson = WorldMutationWire.SerializeStringMap(entry.Growth);
            if (!WorldMutationRateLimit.IsWeakOp(opCode))
            {
                s_ackMemo.Record(sender, new WorldMutationAckMemo
                {
                    ReqId = reqId, Ok = true, Code = WorldMutationErrorCode.None, ErrZh = "",
                    ProfileJson = profileJson, FoodJson = foodJson, GrowthJson = growthJson
                });
            }
            SendMutationAck(sender, reqId, true, WorldMutationErrorCode.None, "", profileJson, foodJson, growthJson);
        }

        private static void RejectMutation(long sender, long reqId, WorldIdentityRules.WorldIdentityToken id,
            int opCode, WorldMutationErrorCode code, string detailOverride)
        {
            string detail = string.IsNullOrEmpty(detailOverride) ? WorldMutationErrorZh.Of(code) : detailOverride;
            if (!WorldMutationRateLimit.IsWeakOp(opCode))
            {
                s_ackMemo.Record(sender, new WorldMutationAckMemo
                {
                    ReqId = reqId, Ok = false, Code = code, ErrZh = detail,
                    ProfileJson = "", FoodJson = "", GrowthJson = ""
                });
            }
            SendMutationAck(sender, reqId, false, code, detail, "", "", "");
            string actor = !string.IsNullOrEmpty(id.PlayerId) ? "player:" + id.PlayerId : "peer";
            AdminAuditLog.Log(WorldMutationClientRules.AuditOpMutateReject, actor, "mutation",
                opCode.ToString(CultureInfo.InvariantCulture), code.ToString(), detail);
            LogWarning("mutation rejected op=" + opCode.ToString(CultureInfo.InvariantCulture) + " code=" + code + " detail=" + detail);
        }

        private static void SendMutationAck(long target, long reqId, bool ok, WorldMutationErrorCode code,
            string errZh, string profileJson, string foodJson, string growthJson)
        {
            var reply = new ZPackage();
            reply.Write(reqId);
            reply.Write(ok);
            reply.Write((int)code);
            reply.Write(errZh ?? "");
            reply.Write(profileJson ?? "");
            reply.Write(foodJson ?? "");
            reply.Write(growthJson ?? "");
            ZRoutedRpc.instance.InvokeRoutedRPC(target, RpcMutationAck, reply);
        }

        private static WorldMutationLimits BuildServerLimits(SoulSaveData data)
        {
            var limits = new WorldMutationLimits();
            limits.MaxSlots = SkillSlotRules.MaxSlots;
            limits.MaxLevel = SoulState.ConfiguredMaxLevel;
            limits.RingCaps = DouluoPlugin.RingCaps;
            // B5 返工 B（B1 移交 #5）：与客机 AbsorbCapWithBonusForSlot 同式折入体质加成——
            // cap×(1 + CfgPhysiqueBonus + 已吸环体质词缀 PhysiqueBonus)，并取 host cfg XP 曲线（服务器进程即房主口径 D13）。
            // 时序：本方法在 OnRpcMutation 的 WorldMutationRules.Apply 之前调用，data 为加环前快照 ⇒ 不含新环自身词缀，
            // 与客机「Rings.Add 之前取 slotCap = AbsorbCapWithBonus」逐位吻合。
            float baseResCap = DouluoPlugin.CfgResCap != null ? DouluoPlugin.CfgResCap.Value : 60f;
            float resCap = ArchetypeRules.ResistCapPct(data != null ? (data.SoulId ?? "") : "", baseResCap);
            float cfgPhysique = DouluoPlugin.CfgPhysiqueBonus != null ? DouluoPlugin.CfgPhysiqueBonus.Value : 0f;
            float ringPhysique = data != null ? RingAffixCalculator.Compute(data.Rings, resCap).PhysiqueBonus : 0f;
            limits.CapBonusPct = cfgPhysique + ringPhysique;
            limits.XpCurveBase = DouluoPlugin.CfgXpCurveBase != null ? DouluoPlugin.CfgXpCurveBase.Value : 320f;
            limits.XpCurvePow = DouluoPlugin.CfgXpCurvePow != null ? DouluoPlugin.CfgXpCurvePow.Value : 0.90f;
            // 前期升级经验折扣：房主 cfg 折进 limits（缺省兑底 Core 单源常量），保证与客机 SoulMath 同源。
            limits.XpEarlyLevelThreshold = DouluoPlugin.CfgXpEarlyLevelThreshold != null ? DouluoPlugin.CfgXpEarlyLevelThreshold.Value : SoulProgression.DefaultEarlyLevelThreshold;
            limits.XpEarlyMult = DouluoPlugin.CfgXpEarlyMult != null ? DouluoPlugin.CfgXpEarlyMult.Value : SoulProgression.DefaultEarlyMult;
            float baseVal = DouluoPlugin.CfgSpiritBase != null ? DouluoPlugin.CfgSpiritBase.Value : 80f;
            float perLevel = DouluoPlugin.CfgSpiritPerLevel != null ? DouluoPlugin.CfgSpiritPerLevel.Value : 2.5f;
            float baseMax = SpiritRules.BaseMax(limits.MaxLevel, baseVal, perLevel);
            float soulMax = data != null ? SpiritRules.ApplySoulMaxBonus(baseMax, data.SoulId) : baseMax;
            limits.MaxSpirit = (soulMax > 0f && !float.IsInfinity(soulMax) && !float.IsNaN(soulMax)) ? soulMax * 8f : float.PositiveInfinity;
            return limits;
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
