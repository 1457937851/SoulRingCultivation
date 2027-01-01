using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DouluoDalu
{
    // ============================================================================================
    // B5（2026-12-18，mp-world-store spec §4.1~§4.5 / §7.5.7）：权威写协议可提纯规则层。
    // 纯 Core（零 Unity / BepInEx / IO 依赖，零异常收口子句）⇒ 离线 xUnit 直测：
    //   · 线载荷字符串字典 JSON 与分块（ProfileSync 大档分块）；
    //   · 八步准入顺序（照抄 AdminRemoteRules.AdmitRequest 的 fail-closed 顺序纪律）；
    //   · 限速常量与弱权威 op 判据（P9-a：魂力/冷却本地执行 + 周期上报 + 服务器域夹取）；
    //   · 客机挂起表（reqId 配对 / 5s 超时回收）与 P8-a 失败可见判据（连续 3 次进只读）；
    //   · 客机乐观提交 → 意图差量推导（服务器只收意图 + 参数，结果由服务器重算）；
    //   · P7 世界库防撞（SkillIdTaken + 客户端重抽短码）。
    // ============================================================================================

    /// <summary>线载荷辅助：字符串字典 ↔ JSON、ProfileSync 分块/拼装（纯字符串，零 IO）。</summary>
    public static class WorldMutationWire
    {
        /// <summary>ProfileSync 单块字符上限（JSON 文本分片；默认 4096 字符，足够覆盖 KB 级档案）。</summary>
        public const int MaxChunkChars = 4096;

        /// <summary>字符串字典 → JSON 对象文本（键 Ordinal 升序，值全转义；null 视为空字典）。</summary>
        public static string SerializeStringMap(IDictionary<string, string> map)
        {
            var pairs = new List<KeyValuePair<string, string>>();
            if (map != null)
            {
                foreach (KeyValuePair<string, string> kv in map)
                {
                    pairs.Add(new KeyValuePair<string, string>(kv.Key ?? "", MiniJson.Str(kv.Value ?? "")));
                }
            }
            return MiniJson.WriteObject(pairs);
        }

        /// <summary>JSON 对象文本 → 字符串字典（只收字符串值；尾随内容/非对象一律拒）。</summary>
        public static bool TryParseStringMap(string json, out Dictionary<string, string> map)
        {
            map = null;
            if (string.IsNullOrEmpty(json)) return false;
            var reader = new MiniJsonReader(json);
            Dictionary<string, string> parsed;
            if (!reader.ReadDictString(out parsed) || parsed == null) return false;
            reader.SkipWs();
            if (reader.Pos != reader.Length) return false;
            map = parsed;
            return true;
        }

        /// <summary>按字符数算分块数（0/空串 ⇒ 1 块空文本，避免 0 块迷宫）。</summary>
        public static int ChunkCount(int totalChars, int chunkChars)
        {
            if (chunkChars <= 0) chunkChars = MaxChunkChars;
            if (totalChars <= 0) return 1;
            return (totalChars + chunkChars - 1) / chunkChars;
        }

        /// <summary>把文本按 ≤chunkChars 切成有序块（空串仍返回 1 块 ""）。</summary>
        public static List<string> SplitChunks(string text, int chunkChars)
        {
            if (chunkChars <= 0) chunkChars = MaxChunkChars;
            string s = text ?? "";
            if (s.Length == 0)
            {
                return new List<string> { "" };
            }
            int count = ChunkCount(s.Length, chunkChars);
            var list = new List<string>(count);
            int at = 0;
            while (at < s.Length)
            {
                int len = Math.Min(chunkChars, s.Length - at);
                list.Add(s.Substring(at, len));
                at += len;
            }
            return list;
        }

        /// <summary>按块序拼装（空洞/空表 ⇒ false；绝不返回半截文本）。</summary>
        public static bool TryJoinChunks(IReadOnlyList<string> chunks, out string joined)
        {
            joined = null;
            if (chunks == null || chunks.Count == 0) return false;
            var sb = new StringBuilder();
            for (int i = 0; i < chunks.Count; i++)
            {
                if (chunks[i] == null) return false;
                sb.Append(chunks[i]);
            }
            joined = sb.ToString();
            return true;
        }
    }

    /// <summary>一次权威写请求的准入事实（宿主逐项填入；判据本体在 <see cref="WorldMutationAdmissionRules"/>）。</summary>
    public sealed class WorldMutationAdmissionInput
    {
        public bool PeerReady;
        public bool IdentityResolved;
        public bool BindingConflict;
        public bool BindingInvalid;
        public bool StoreReadOnly;
        public int OpCode;
        public bool ParamValid;
        public bool Confirmed;
        public bool RateAllowed;
        public bool ProfileExists;
        public bool ProfileReadOnly;
    }

    /// <summary>
    /// 八步准入（顺序固定，fail-closed；对齐 spec §4.2 与 AdminRemoteRules.AdmitRequest 顺序纪律）：
    /// ① sender 已就绪且身份解析成功 ② 令牌解析成功（同 ①，未解析即拒）
    /// ③ (playerId, token) 绑定一致（冲突⇒IdentityConflict；无效⇒只读/未就绪）
    /// ④ op 已知且在服务器白名单 ⑤ 参数域校验 ⑥ 不可逆 op 须 confirmed
    /// ⑦ 限速（弱权威 op 不占限速额度） ⑧ 档案存在且非只读。
    /// </summary>
    public static class WorldMutationAdmissionRules
    {
        public static WorldMutationErrorCode Admit(WorldMutationAdmissionInput input)
        {
            if (input == null) return WorldMutationErrorCode.ServerInternal;
            if (!input.PeerReady || !input.IdentityResolved) return WorldMutationErrorCode.NotReady;
            if (input.BindingConflict) return WorldMutationErrorCode.IdentityConflict;
            if (input.BindingInvalid) return input.StoreReadOnly ? WorldMutationErrorCode.ProfileReadOnly : WorldMutationErrorCode.NotReady;
            if (!WorldMutationOps.IsKnownOp(input.OpCode)) return WorldMutationErrorCode.UnknownOp;
            if (!WorldMutationOps.IsServerAllowed(input.OpCode)) return WorldMutationErrorCode.OpNotAllowed;
            if (!input.ParamValid) return WorldMutationErrorCode.ParamInvalid;
            if (WorldMutationOps.IsIrreversible(input.OpCode) && !input.Confirmed) return WorldMutationErrorCode.ConfirmationMissing;
            if (!input.RateAllowed && !WorldMutationRateLimit.IsWeakOp(input.OpCode)) return WorldMutationErrorCode.RateLimited;
            if (input.ProfileReadOnly) return WorldMutationErrorCode.ProfileReadOnly;
            if (!input.ProfileExists) return WorldMutationErrorCode.NotReady;
            return WorldMutationErrorCode.None;
        }
    }

    /// <summary>权威写限速常量与弱权威 op 判据（P9-a：Spirit/Cooldowns 本地执行 + 周期上报 + 服务器域夹取）。</summary>
    public static class WorldMutationRateLimit
    {
        /// <summary>
        /// 每发送方每窗口允许的强权威 mutation 次数（mp-fix-world-mutation-sync：3 → 40）。
        /// 取数依据：客户端最小发送间隔 StrongMinSendIntervalSeconds=0.5s ⇒ 合规客机硬上限 20 条/10 秒，
        /// 40 = 2× 余量（吃掉客户端/房主固定窗 StartedAt 时间轴偏移）；旧 3 条/10 秒对正常玩法结构性不够。
        /// </summary>
        public const int RateLimitPerWindow = 40;
        /// <summary>限速窗口秒数。</summary>
        public const float RateLimitWindowSeconds = 10f;

        public static bool IsWeakOp(int opCode)
        {
            // B9 受控扩展（B6 O2 / P9-a）：魂肴冷却时间戳同属弱权威（本地执行 + 周期上报 + 域夹取）。
            return opCode == WorldMutationOps.OpSetSpirit || opCode == WorldMutationOps.OpClearCooldowns
                || opCode == WorldMutationOps.OpSetFoodCooldowns;
        }
    }

    /// <summary>
    /// 成长路线批 B2（2026-12-23，spec §2.3 / §2.4）：世界档案 growth 子对象（<see cref="WorldProfileGrowthKeys"/> 7 键）
    /// 的纯规则层——归一/比较/考贝与线串 ↔ 模型解码（与 WorldFoodProfileRules 同层分工；不另开第二套存储）。
    /// 零 IO / 零 catch / 确定性。
    /// </summary>
    public static class WorldGrowthProfileRules
    {
        /// <summary>是否 growth 固定键（growth_route / growth_preset_1..6；无前缀族）。</summary>
        public static bool IsGrowthKey(string key)
        {
            if (key == null) return false;
            for (int i = 0; i < WorldProfileGrowthKeys.FixedKeys.Length; i++)
                if (string.Equals(WorldProfileGrowthKeys.FixedKeys[i], key, StringComparison.Ordinal)) return true;
            return false;
        }

        /// <summary>规范化 growth 映射：7 个固定键恒存在（缺省 ""）；未知键不参与（不报错、不丢）。</summary>
        public static Dictionary<string, string> Normalize(IDictionary<string, string> growth)
        {
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int i = 0; i < WorldProfileGrowthKeys.FixedKeys.Length; i++)
            {
                string key = WorldProfileGrowthKeys.FixedKeys[i];
                string v = "";
                if (growth != null) growth.TryGetValue(key, out v);
                map[key] = v ?? "";
            }
            return map;
        }

        /// <summary>两份 growth 映射在 7 固定键上是否逐字相等（未知键不参与）。</summary>
        public static bool MapsEqual(IDictionary<string, string> left, IDictionary<string, string> right)
        {
            Dictionary<string, string> a = Normalize(left);
            Dictionary<string, string> b = Normalize(right);
            foreach (KeyValuePair<string, string> kv in a)
            {
                if (!string.Equals(kv.Value, b[kv.Key], StringComparison.Ordinal)) return false;
            }
            return true;
        }

        /// <summary>7 个固定键是否全空（＝无路线、无预设）。</summary>
        public static bool IsEmpty(IDictionary<string, string> growth)
        {
            Dictionary<string, string> map = Normalize(growth);
            foreach (KeyValuePair<string, string> kv in map)
            {
                if (!string.IsNullOrEmpty(kv.Value)) return false;
            }
            return true;
        }

        /// <summary>
        /// 把 source 的 7 个固定键规范化后写入 target（**不动** target 里的未知键，防前向兼容键被静默抹掉；
        /// 与 WorldFoodProfileRules.CopyInto 的 Clear 口径略异，已在报告里写明）。
        /// </summary>
        public static void CopyInto(IDictionary<string, string> target, IDictionary<string, string> source)
        {
            if (target == null) return;
            Dictionary<string, string> norm = Normalize(source);
            foreach (KeyValuePair<string, string> kv in norm) target[kv.Key] = kv.Value;
        }

        /// <summary>当前路线线串（growth_route；缺键/空 ⇒ ""）。</summary>
        public static string RouteWire(IDictionary<string, string> growth)
        {
            string v = "";
            if (growth != null) growth.TryGetValue(WorldProfileGrowthKeys.KeyRoute, out v);
            return v ?? "";
        }

        /// <summary>第 <paramref name="indexOneBased"/> 位预设线串（1..6；越界/缺键/空 ⇒ ""）。</summary>
        public static string PresetWire(IDictionary<string, string> growth, int indexOneBased)
        {
            if (indexOneBased < 1 || indexOneBased > GrowthRouteRules.MaxPresets) return "";
            string v = "";
            if (growth != null) growth.TryGetValue(WorldProfileGrowthKeys.PresetKey(indexOneBased), out v);
            return v ?? "";
        }

        /// <summary>解码当前路线（缺键/空/串非法 ⇒ 空模型；不抛、不审计——审计由宿主决定）。</summary>
        public static GrowthRouteState DecodeRoute(IDictionary<string, string> growth)
        {
            GrowthRouteState state;
            string error;
            if (!GrowthRouteCodec.TryDecodeRoute(RouteWire(growth), out state, out error) || state == null)
                return new GrowthRouteState();
            return state;
        }

        /// <summary>解码第 <paramref name="indexOneBased"/> 位预设（1..6；越界/缺键/空/串非法 ⇒ 空预设）。</summary>
        public static GrowthRoutePreset DecodePreset(IDictionary<string, string> growth, int indexOneBased)
        {
            if (indexOneBased < 1 || indexOneBased > GrowthRouteRules.MaxPresets) return new GrowthRoutePreset();
            GrowthRoutePreset preset;
            string error;
            if (!GrowthRouteCodec.TryDecodePreset(PresetWire(growth, indexOneBased), out preset, out error) || preset == null)
                return new GrowthRoutePreset();
            return preset;
        }

        /// <summary>解码整份状态：当前路线（WuhunId/Slots）+ 6 个预设（特供宿主 GrowthRouteRuntime 使用）。</summary>
        public static GrowthRouteState DecodeState(IDictionary<string, string> growth)
        {
            GrowthRouteState state = DecodeRoute(growth);
            for (int i = 0; i < GrowthRouteRules.MaxPresets; i++)
            {
                state.Presets[i] = DecodePreset(growth, i + 1);
            }
            return state;
        }
    }
}

namespace DouluoDalu
{
    /// <summary>客机挂起表条目（一次已发出的 mutation 请求；配对只认 reqId）。</summary>
    public sealed class WorldMutationPendingEntry
    {
        public long RequestId;
        public int OpCode;
        public string ParamJson = "";
        /// <summary>true = 弱权威周期上报（P9-a：超时不回滚、不计连续失败）。</summary>
        public bool Weak;
        public float SentAt;
        /// <summary>mp-fix-world-mutation-sync：该意图已被 RateLimited 退避重发过几次（0 = 首次发送）。</summary>
        public int Retries;
    }

    /// <summary>
    /// 客机挂起表（纯逻辑，零 Unity）：reqId 单调分配 / 登记 / 配对完成 / 超时回收。
    /// 配对纪律对齐 AdminRemotePendingTable：伪造回执（未知 reqId）不配对、不清账。
    /// </summary>
    public sealed class WorldMutationPendingTable
    {
        /// <summary>mp-client-restrict-relax（R3）：与 WorldMutationClientRules.TimeoutSeconds 同一语义的兜底常量（5→12，防两个数打架）。</summary>
        public const float TimeoutSeconds = WorldMutationClientRules.TimeoutSeconds;

        private readonly Dictionary<long, WorldMutationPendingEntry> _pending = new Dictionary<long, WorldMutationPendingEntry>();
        private long _nextRequestId;

        /// <summary>当前挂起条目数（仅查非清理）。</summary>
        public int Count { get { return _pending.Count; } }

        /// <summary>分配下一个 reqId（从 1 起单调递增；溢出回绕到 1）。</summary>
        public long NextRequestId()
        {
            _nextRequestId++;
            if (_nextRequestId <= 0L) _nextRequestId = 1L;
            return _nextRequestId;
        }

        /// <summary>登记挂起条目（reqId 必须为正且未占用；重复/非法 ⇒ false）。</summary>
        public bool TryAdd(long reqId, int opCode, string paramJson, bool weak, float now, out string error)
        {
            error = null;
            if (reqId <= 0L) { error = "reqId 非法"; return false; }
            if (_pending.ContainsKey(reqId)) { error = "reqId 重复"; return false; }
            _pending[reqId] = new WorldMutationPendingEntry
            {
                RequestId = reqId,
                OpCode = opCode,
                ParamJson = paramJson ?? "",
                Weak = weak,
                SentAt = now
            };
            return true;
        }

        public bool TryGet(long reqId, out WorldMutationPendingEntry entry)
        {
            return _pending.TryGetValue(reqId, out entry);
        }

        /// <summary>按 reqId 完成配对并移除；未知 reqId ⇒ false（伪造/迟到回执不清账）。</summary>
        public bool Complete(long reqId, out WorldMutationPendingEntry entry)
        {
            entry = null;
            if (!_pending.TryGetValue(reqId, out entry)) return false;
            _pending.Remove(reqId);
            return true;
        }

        /// <summary>回收超时条目（now - SentAt ≥ timeoutSeconds；时钟回拨不判定超时）。返回回收条数。</summary>
        public int Expire(float now, float timeoutSeconds, List<WorldMutationPendingEntry> expired)
        {
            if (expired == null) return 0;
            if (timeoutSeconds <= 0f) timeoutSeconds = TimeoutSeconds;
            if (float.IsNaN(now)) return 0;
            var toRemove = new List<long>();
            foreach (KeyValuePair<long, WorldMutationPendingEntry> kv in _pending)
            {
                WorldMutationPendingEntry e = kv.Value;
                if (e == null) { toRemove.Add(kv.Key); continue; }
                if (now < e.SentAt) continue;
                if (now - e.SentAt >= timeoutSeconds)
                {
                    expired.Add(e);
                    toRemove.Add(kv.Key);
                }
            }
            for (int i = 0; i < toRemove.Count; i++) _pending.Remove(toRemove[i]);
            return toRemove.Count;
        }

        public void Clear()
        {
            _pending.Clear();
        }
    }

    /// <summary>
    /// mp-client-restrict-relax（R3 · 已拍板 Q1）：服务端 reqId 幂等备忘条目（一次强 op 的 ack 回执复印件）。
    /// 重发的同一 reqId 命中即重发上次 ack，绝不再 Apply（at-most-once）。
    /// </summary>
    public sealed class WorldMutationAckMemo
    {
        public long ReqId;
        public bool Ok;
        public WorldMutationErrorCode Code;
        public string ErrZh = "";
        public string ProfileJson = "";
        public string FoodJson = "";
        public string GrowthJson = "";
    }

    /// <summary>
    /// mp-client-restrict-relax（R3 · 已拍板 Q1 / 审察 S-1）：服务端 reqId 幂等备忘表（纯逻辑，零 Unity）。
    /// 每 sender 一个 FIFO 桶（上限 <see cref="MaxEntriesPerSender"/>，同 reqId 覆盖不新增）；
    /// 只记强 op（弱上报不走强串行且从不重发，记进来会挤掉待重发的强 reqId）。
    /// 内存态，退世界随 ResetOnExitWorld 清空。
    /// </summary>
    public sealed class WorldMutationAckMemoTable
    {
        public const int MaxEntriesPerSender = 16;

        private sealed class SenderBucket
        {
            public readonly List<long> Order = new List<long>();
            public readonly Dictionary<long, WorldMutationAckMemo> Memos = new Dictionary<long, WorldMutationAckMemo>();
        }

        private readonly Dictionary<long, SenderBucket> _buckets = new Dictionary<long, SenderBucket>();

        /// <summary>当前总备忘条数（仅查非清理）。</summary>
        public int Count
        {
            get
            {
                int total = 0;
                foreach (KeyValuePair<long, SenderBucket> kv in _buckets) total += kv.Value.Memos.Count;
                return total;
            }
        }

        /// <summary>登记一条回执备忘：同 reqId 覆盖不新增；超出每 sender 上限按 FIFO 淘汰最老。</summary>
        public void Record(long sender, WorldMutationAckMemo memo)
        {
            if (memo == null) return;
            SenderBucket bucket;
            if (!_buckets.TryGetValue(sender, out bucket))
            {
                bucket = new SenderBucket();
                _buckets[sender] = bucket;
            }
            if (bucket.Memos.ContainsKey(memo.ReqId))
            {
                bucket.Memos[memo.ReqId] = memo;
                return;
            }
            while (bucket.Order.Count >= MaxEntriesPerSender)
            {
                long oldest = bucket.Order[0];
                bucket.Order.RemoveAt(0);
                bucket.Memos.Remove(oldest);
            }
            bucket.Order.Add(memo.ReqId);
            bucket.Memos[memo.ReqId] = memo;
        }

        public bool TryGet(long sender, long reqId, out WorldMutationAckMemo memo)
        {
            memo = null;
            SenderBucket bucket;
            if (!_buckets.TryGetValue(sender, out bucket)) return false;
            return bucket.Memos.TryGetValue(reqId, out memo);
        }

        public void Clear()
        {
            _buckets.Clear();
        }
    }

    /// <summary>
    /// P8-a 客机失败可见与回滚判据（单源文案 + 连续失败计数 + 回滚/只读决策）。
    /// 三类失败原因分开：① 房主判定不合法（ack ok=false，带具体 errZh）② 超时（没收到回应）
    /// ③ 通道异常（只读态；连续 6 次超时后先自检重拉 ProfileSync，自检失败才进只读）。禁静默、禁模态（宿主走 Center 消息）。
    /// </summary>
    public static class WorldMutationClientRules
    {
        /// <summary>mp-client-restrict-relax（R3 · 已拍板 Q2）：强意图回执超时 5→12 秒。</summary>
        public const float TimeoutSeconds = 12f;
        /// <summary>mp-client-restrict-relax（R1）：连续通道超时阈值 3→6（业务拒绝不再计入）。</summary>
        public const int MaxConsecutiveFailures = 6;
        /// <summary>mp-client-restrict-relax（R3 · 已拍板 Q1）：同一强意图最多原 reqId 重发次数（首发 1 次 + 重发 2 次 = 共 3 次尝试）。</summary>
        public const int MaxTimeoutRetries = 2;
        /// <summary>mp-client-restrict-relax（R1）：进只读前的自检重拉窗口（秒）= 超时 × 2 = 24s。</summary>
        public const float ReadOnlySelfCheckSeconds = TimeoutSeconds * 2f;
        /// <summary>mp-client-restrict-relax（R8）：ProfileSync 被拒后周期重试间隔（秒）。</summary>
        public const float ProfileSyncRejectedRetrySeconds = 15f;

        /// <summary>mp-fix-world-mutation-sync：强意图最小发送间隔（秒）——合规客机硬上限 10/0.5 = 20 条/10 秒。</summary>
        public const float StrongMinSendIntervalSeconds = 0.5f;
        /// <summary>mp-fix-world-mutation-sync：RateLimited 退避重试上限次数（6 次 × 2.5 秒 = 15 秒 > 1 个 10 秒窗口）。</summary>
        public const int MaxRateLimitRetries = 6;
        /// <summary>mp-fix-world-mutation-sync：每次 RateLimited 退避重试的等待秒数。</summary>
        public const float RateLimitedRetryDelaySeconds = 2.5f;

        /// <summary>
        /// mp-fix-world-mutation-sync：拒绝码是否应走「退避重试（不回滚/不弹不合法/不计只读）」。
        /// 仅 RateLimited 且重试次数未耗尽（0..MaxRateLimitRetries-1 ⇒ defer；==MaxRateLimitRetries ⇒ 回落 HandleStrongFailure）。
        /// </summary>
        public static bool ShouldDeferRateLimit(WorldMutationErrorCode code, int retriesDone)
        {
            return code == WorldMutationErrorCode.RateLimited && retriesDone < MaxRateLimitRetries;
        }

        /// <summary>审计 op 名（spec §3.6）：权威写拒绝/失败。</summary>
        public const string AuditOpMutateReject = "world_mutate_reject";
        /// <summary>审计 op 名：客机通道连续失败进只读。</summary>
        public const string AuditOpChannelReadOnly = "world_mutate_channel_readonly";

        public const string TimeoutPromptZh = "没收到房主回应，这次操作未生效（已回滚到上次同步的状态）";
        public const string ChannelReadOnlyPromptZh = "与房主的档案通道异常，本次会话进度不会保存（请联系房主）";
        /// <summary>mp-client-restrict-relax（R1）：连续超时触顶后先进自检重拉（不直接进只读）的一行提示。</summary>
        public const string ChannelSelfCheckPromptZh = "和房主的连接不稳定，正在重新同步档案…";
        /// <summary>mp-client-restrict-relax（R8）：ProfileSync 被拒后周期重试期间的提示。</summary>
        public const string ProfileSyncRetryHintZh = "世界档案同步失败，稍后自动重试…";

        /// <summary>回执超时提示本地化键（spec §4.5 / §5.4，F-4）。</summary>
        public const string L10nKeyTimeout = "world_profile_timeout";

        /// <summary>
        /// 回执超时提示（本地化）：走 <c>L.T(L10nKeyTimeout)</c>，键缺/表空回落中文单源 <see cref="TimeoutPromptZh"/>。
        /// 宿主 HandleStrongFailure 唯一消费入口（源锁钉死）。
        /// </summary>
        public static string TimeoutPromptZhLocalized()
        {
            return L.TOr(L10nKeyTimeout, TimeoutPromptZh);
        }

        /// <summary>失败是否整体回滚到 s_lastAuthoritative（弱权威周期上报例外，P9-a）。</summary>
        public static bool ShouldRollback(bool weak) { return !weak; }

        /// <summary>失败是否计入连续失败（弱权威上报不计，避免周期采样把正常会话打成只读）。</summary>
        public static bool ShouldCountFailure(bool weak) { return !weak; }

        /// <summary>mp-client-restrict-relax（R1）：只有「强 op 且是超时」才计入通道失败（业务拒绝不把会话打成只读）。</summary>
        public static bool ShouldCountChannelFailure(bool weak, bool timeout) { return !weak && timeout; }

        /// <summary>mp-client-restrict-relax（R3 · 已拍板 Q1）：超时后是否还按原 reqId 重发（重发次数未用尽）。</summary>
        public static bool ShouldResendAfterTimeout(int retriesDone) { return retriesDone < MaxTimeoutRetries; }

        /// <summary>房主判定不合法提示：带具体原因（不是网络问题）。</summary>
        public static string RejectPromptZh(string errZh)
        {
            string detail = string.IsNullOrEmpty(errZh) ? "操作参数不合法" : errZh;
            return "房主判定这次操作不合法：" + detail + "（已回滚到上次同步的状态）";
        }

        /// <summary>档案同步被拒提示（ProfileSync ok=false）。</summary>
        public static string SyncRejectedPromptZh(WorldMutationErrorCode code, string errZh)
        {
            string detail = string.IsNullOrEmpty(errZh) ? WorldMutationErrorZh.Of(code) : errZh;
            return "世界档案同步失败：" + detail;
        }

        /// <summary>连续失败是否达到只读阈值（6 次）。</summary>
        public static bool ReachesChannelReadOnly(int consecutiveFailuresAfter)
        {
            return consecutiveFailuresAfter >= MaxConsecutiveFailures;
        }

        /// <summary>
        /// B5 返工 A（spec §4.5 P9-a 弱权威本地权威 / §4.2 权威覆盖针对成长数据）：
        /// 权威覆盖是否保留客机本地弱权威运行态（Spirit / Cooldowns）。
        /// ProfileSync ok（会话基线）⇒ false（全量应用，含 Spirit/Cooldowns）；强 ack ok 与回滚 ⇒ true（只应用成长字段）。
        /// </summary>
        public static bool ShouldPreserveRuntimeState(bool isProfileSync)
        {
            return !isProfileSync;
        }

        /// <summary>B5 返工 A：弱权威运行态快照（Spirit + Cooldowns 深拷贝；覆盖期间本地值不被冲掉）。</summary>
        public static WorldMutationRuntimeState CaptureRuntimeState(float spirit, Dictionary<int, float> cooldowns)
        {
            var snap = new WorldMutationRuntimeState { Spirit = spirit };
            if (cooldowns != null)
            {
                foreach (KeyValuePair<int, float> kv in cooldowns) snap.Cooldowns[kv.Key] = kv.Value;
            }
            return snap;
        }
    }

    /// <summary>B5 返工 A：客机弱权威运行态快照（Spirit + 冷却表副本）。</summary>
    public sealed class WorldMutationRuntimeState
    {
        public float Spirit;
        public Dictionary<int, float> Cooldowns = new Dictionary<int, float>();
    }
}


namespace DouluoDalu
{
    /// <summary>客机从乐观状态差量推出的一次 mutation 意图（服务器只收意图 + 参数，结果自己算）。</summary>
    public sealed class WorldMutationIntent
    {
        public int OpCode;
        public Dictionary<string, string> Param = new Dictionary<string, string>(StringComparer.Ordinal);
        public bool Weak;
        /// <summary>mp-fix-world-mutation-sync：已被 RateLimited 退避重发过几次（0 = 首次发送）。</summary>
        public int Retries;
    }

    /// <summary>
    /// 乐观副本差量 → mutation 意图推导（纯函数，B5 宿主客机支在 Commit 后调用）。
    /// 只覆盖能从 SoulSaveData 结构差量无歧义还原的 op；无法还原的变化不臆造（宁可不发）。
    /// </summary>
    public static class WorldMutationDiffRules
    {
        public static List<WorldMutationIntent> DeriveIntents(SoulSaveData before, SoulSaveData after)
        {
            // 2 参重载保留旧差量口径（xpGranted=0）；生产路径（OnClientCommit）走 3 参重载。
            return DeriveIntents(before, after, 0f);
        }

        /// <summary>
        /// mp-fix-world-mutation-sync（issue 03 方案甲）：xpGranted = 本次实发经验额（AddExp 入参）。
        /// ≥0.5 时 OpAddExp.xpAmount 取 round(xpGranted)（不是升级/封顶后的残留 Exp 差），否则退回旧差量口径；
        /// 钳上限 AdminPanelRules.MaxGrantXp（与服务器域 MaxXpGrant 同源）。发包判据（delta/level）不变。
        /// </summary>
        public static List<WorldMutationIntent> DeriveIntents(SoulSaveData before, SoulSaveData after, float xpGranted)
        {
            var list = new List<WorldMutationIntent>();
            if (before == null || after == null) return list;
            // bug 01 护栏：基线（权威/观测）有魂数据而 after 变为全空 ⇒ 不是玩家意图（协议无清魂 op），一律不派生。
            if (IsBlankSoulReset(before, after)) return list;
            string bSoul = before.SoulId ?? "";
            string aSoul = after.SoulId ?? "";
            int resetOp = 0;
            if (bSoul.Length == 0 && aSoul.Length > 0) resetOp = WorldMutationOps.OpAwaken;
            else if (after.RerollCount > before.RerollCount) resetOp = WorldMutationOps.OpReroll;
            else if (!string.Equals(bSoul, aSoul, StringComparison.Ordinal) && aSoul.Length > 0) resetOp = WorldMutationOps.OpSwitchSoul;
            if (resetOp != 0)
            {
                var p = new Dictionary<string, string>(StringComparer.Ordinal);
                p["soulId"] = aSoul;
                p["soulCategory"] = after.SoulCategory ?? "";
                p["modelTier"] = I(after.ModelTier);
                list.Add(NewIntent(resetOp, p));
            }
            var ringsBefore = before.Rings ?? new List<AbsorbedRingRecord>();
            var ringsAfter = after.Rings ?? new List<AbsorbedRingRecord>();
            bool ringAdded = false;
            if (resetOp == 0)
            {
                for (int i = 0; i < ringsAfter.Count; i++)
                {
                    AbsorbedRingRecord r = ringsAfter[i];
                    if (r == null) continue;
                    bool same = false;
                    string csv = JoinAffix(r.AffixIds);
                    for (int j = 0; j < ringsBefore.Count; j++)
                    {
                        AbsorbedRingRecord b = ringsBefore[j];
                        if (b == null) continue;
                        if (b.Slot == r.Slot && b.Year == r.Year && string.Equals(JoinAffix(b.AffixIds), csv, StringComparison.Ordinal))
                        { same = true; break; }
                    }
                    if (same) continue;
                    var p = new Dictionary<string, string>(StringComparer.Ordinal);
                    p["year"] = I(r.Year);
                    p["slot"] = I(r.Slot);
                    if (csv.Length > 0) p["affixCsv"] = csv;
                    list.Add(NewIntent(WorldMutationOps.OpAbsorbRing, p));
                    ringAdded = true;
                }
                AppendRingRemovalIntents(ringsBefore, ringsAfter, list);
            }
            AppendBoneIntents(before.Bones, after.Bones, list);
            if (resetOp == 0)
            {
                AppendSkillIntents(before.Skills, after.Skills, list);
                AppendTuneIntents(before.TuneText ?? "", after.TuneText ?? "", list);
                AppendMasteryAndOverlayIntents(before, after, list);
                if (!ringAdded)
                {
                    float delta = after.Exp - before.Exp;
                    if (!float.IsNaN(delta) && !float.IsInfinity(delta) && (delta >= 0.5f || after.Level > before.Level))
                    {
                        float grant = (!float.IsNaN(xpGranted) && !float.IsInfinity(xpGranted)) ? xpGranted : 0f;
                        int xp = grant >= 0.5f
                            ? (int)Math.Round(grant, MidpointRounding.AwayFromZero)
                            : (int)Math.Round(delta, MidpointRounding.AwayFromZero);
                        if (xp < 1) xp = 1;
                        if (xp > AdminPanelRules.MaxGrantXp) xp = AdminPanelRules.MaxGrantXp;
                        var p = new Dictionary<string, string>(StringComparer.Ordinal);
                        p["xpAmount"] = I(xp);
                        list.Add(NewIntent(WorldMutationOps.OpAddExp, p));
                    }
                }
            }
            return list;
        }

        /// <summary>
        /// bug 01 护栏：基线（权威/观测）有魂数据，而 after 变成全空（SoulId 空且无环/无骨/无技）。
        /// 协议没有任何 op 能把 SoulId 清空（DeriveIntents 的 resetOp 三分支都要求 aSoul 非空；
        /// WorldMutationRules 无清魂 op）⇒ 这种差量不可能是玩家意图，只能是客机本地被外部清空/读源错误。
        /// </summary>
        public static bool IsBlankSoulReset(SoulSaveData before, SoulSaveData after)
        {
            if (before == null || after == null) return false;
            bool baselineHasData = (before.SoulId ?? "").Length > 0
                || (before.Rings != null && before.Rings.Count > 0)
                || (before.Bones != null && before.Bones.Count > 0)
                || (before.Skills != null && before.Skills.Count > 0);
            if (!baselineHasData) return false;
            bool afterBlank = (after.SoulId ?? "").Length == 0
                && (after.Rings == null || after.Rings.Count == 0)
                && (after.Bones == null || after.Bones.Count == 0)
                && (after.Skills == null || after.Skills.Count == 0);
            return afterBlank;
        }

        /// <summary>bug 01 护栏：客机本地无魂而权威基线有魂 ⇒ 本次弱上报（Spirit/Cooldowns）不得发出。</summary>
        public static bool ShouldSuppressWeakReport(string localSoulId, string authoritativeSoulId)
        {
            return string.IsNullOrEmpty(localSoulId) && !string.IsNullOrEmpty(authoritativeSoulId);
        }

        private static WorldMutationIntent NewIntent(int opCode, Dictionary<string, string> param)
        {
            return new WorldMutationIntent { OpCode = opCode, Param = param, Weak = false };
        }

        private static string I(int v) { return v.ToString(CultureInfo.InvariantCulture); }

        private static string JoinAffix(List<string> ids)
        {
            if (ids == null || ids.Count == 0) return "";
            return string.Join(",", ids);
        }

        private static void AppendBoneIntents(List<BoneEntry> before, List<BoneEntry> after, List<WorldMutationIntent> list)
        {
            var bMap = new Dictionary<string, BoneEntry>(StringComparer.Ordinal);
            if (before != null)
                for (int i = 0; i < before.Count; i++)
                {
                    BoneEntry b = before[i];
                    if (b != null && !string.IsNullOrEmpty(b.Slot)) bMap[b.Slot] = b;
                }
            var aMap = new Dictionary<string, BoneEntry>(StringComparer.Ordinal);
            if (after != null)
                for (int i = 0; i < after.Count; i++)
                {
                    BoneEntry a = after[i];
                    if (a == null || string.IsNullOrEmpty(a.Slot)) continue;
                    aMap[a.Slot] = a;
                    BoneEntry old;
                    bool existed = bMap.TryGetValue(a.Slot, out old);
                    if (!existed || old.Year != a.Year || !string.Equals(old.Affix ?? "", a.Affix ?? "", StringComparison.Ordinal))
                    {
                        var p = new Dictionary<string, string>(StringComparer.Ordinal);
                        p["slot"] = a.Slot;
                        p["year"] = I(a.Year);
                        if (!string.IsNullOrEmpty(a.Affix)) p["affix"] = a.Affix;
                        list.Add(NewIntent(WorldMutationOps.OpAddBone, p));
                    }
                }
            foreach (KeyValuePair<string, BoneEntry> kv in bMap)
            {
                if (aMap.ContainsKey(kv.Key)) continue;
                var p = new Dictionary<string, string>(StringComparer.Ordinal);
                p["slot"] = kv.Key;
                list.Add(NewIntent(WorldMutationOps.OpRemoveBone, p));
            }
        }

        private static void AppendSkillIntents(List<SkillRefRecord> before, List<SkillRefRecord> after, List<WorldMutationIntent> list)
        {
            var bMap = new Dictionary<string, SkillRefRecord>(StringComparer.Ordinal);
            if (before != null)
                for (int i = 0; i < before.Count; i++)
                {
                    SkillRefRecord s = before[i];
                    if (s != null && !string.IsNullOrEmpty(s.SkillId)) bMap[s.SkillId] = s;
                }
            var aMap = new Dictionary<string, SkillRefRecord>(StringComparer.Ordinal);
            if (after != null)
                for (int i = 0; i < after.Count; i++)
                {
                    SkillRefRecord s = after[i];
                    if (s != null && !string.IsNullOrEmpty(s.SkillId)) aMap[s.SkillId] = s;
                }
            if (bMap.Count > 0 && aMap.Count == 0)
            {
                list.Add(NewIntent(WorldMutationOps.OpClearSkillsAll, new Dictionary<string, string>(StringComparer.Ordinal)));
                return;
            }
            foreach (KeyValuePair<string, SkillRefRecord> kv in bMap)
            {
                if (aMap.ContainsKey(kv.Key)) continue;
                var p = new Dictionary<string, string>(StringComparer.Ordinal);
                p["skillId"] = kv.Key;
                list.Add(NewIntent(WorldMutationOps.OpClearSkillOne, p));
            }
            foreach (KeyValuePair<string, SkillRefRecord> kv in aMap)
            {
                SkillRefRecord s = kv.Value;
                if (bMap.ContainsKey(kv.Key)) continue;
                var p = new Dictionary<string, string>(StringComparer.Ordinal);
                p["wuhunId"] = s.WuhunId ?? "";
                p["skillId"] = s.SkillId;
                p["name"] = s.Name ?? "";
                p["type"] = s.Type ?? "";
                p["slot"] = I(s.Slot);
                p["order"] = I(s.Order);
                p["ringYear"] = I(s.RingYear);
                p["element"] = s.Element ?? "";
                p["affixCount"] = I(s.AffixCount > 0 ? s.AffixCount : 1);
                p["prefix"] = s.Prefix ?? "";
                p["defHash"] = s.DefHash ?? "";
                list.Add(NewIntent(WorldMutationOps.OpGrantSkill, p));
            }
            var moved = new List<string>();
            foreach (KeyValuePair<string, SkillRefRecord> kv in aMap)
            {
                SkillRefRecord oldRec;
                if (!bMap.TryGetValue(kv.Key, out oldRec)) continue;
                if (oldRec.Slot != kv.Value.Slot && !moved.Contains(kv.Key)) moved.Add(kv.Key);
            }
            var handled = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < moved.Count; i++)
            {
                string idA = moved[i];
                if (handled.Contains(idA)) continue;
                SkillRefRecord aRec = aMap[idA];
                SkillRefRecord bRec = bMap[idA];
                foreach (KeyValuePair<string, SkillRefRecord> kv in aMap)
                {
                    string idB = kv.Key;
                    if (idB == idA || handled.Contains(idB)) continue;
                    SkillRefRecord bOther;
                    if (!bMap.TryGetValue(idB, out bOther)) continue;
                    if (bOther.Slot == aRec.Slot && kv.Value.Slot == bRec.Slot)
                    {
                        var p = new Dictionary<string, string>(StringComparer.Ordinal);
                        p["fromSlot"] = I(bRec.Slot);
                        p["toSlot"] = I(aRec.Slot);
                        list.Add(NewIntent(WorldMutationOps.OpMoveSkillSlot, p));
                        handled.Add(idA);
                        handled.Add(idB);
                        break;
                    }
                }
            }
        }

        private static void AppendRingRemovalIntents(List<AbsorbedRingRecord> before, List<AbsorbedRingRecord> after,
                                                    List<WorldMutationIntent> list)
        {
            for (int i = 0; i < before.Count; i++)
            {
                AbsorbedRingRecord b = before[i];
                if (b == null) continue;
                string csv = JoinAffix(b.AffixIds);
                bool same = false;
                for (int j = 0; j < after.Count; j++)
                {
                    AbsorbedRingRecord a = after[j];
                    if (a == null) continue;
                    if (a.Slot == b.Slot && a.Year == b.Year && string.Equals(JoinAffix(a.AffixIds), csv, StringComparison.Ordinal))
                    { same = true; break; }
                }
                if (same) continue;
                var p = new Dictionary<string, string>(StringComparer.Ordinal);
                p["slot"] = I(b.Slot);
                list.Add(NewIntent(WorldMutationOps.OpRemoveRing, p));
            }
        }

        private static void AppendMasteryAndOverlayIntents(SoulSaveData before, SoulSaveData after, List<WorldMutationIntent> list)
        {
            float delta = after.Mastery - before.Mastery;
            if (!float.IsNaN(delta) && !float.IsInfinity(delta) && Math.Abs(delta) > 0.0001f)
            {
                var p = new Dictionary<string, string>(StringComparer.Ordinal);
                p["mastery"] = after.Mastery.ToString("R", CultureInfo.InvariantCulture);
                list.Add(NewIntent(WorldMutationOps.OpSetMastery, p));
            }
            string overlayBefore = before.PresentationOverlayText ?? "";
            string overlayAfter = after.PresentationOverlayText ?? "";
            if (!string.Equals(overlayBefore, overlayAfter, StringComparison.Ordinal))
            {
                var p = new Dictionary<string, string>(StringComparer.Ordinal);
                p["overlay"] = overlayAfter;
                list.Add(NewIntent(WorldMutationOps.OpSetPresentationOverlay, p));
            }
        }

        /// <summary>
        /// B9 受控扩展（B6 O2）：food 子对象（WorldProfileFoodKeys，不并入 S1 15 键）差量推导。
        /// · 生效态 dd_active_foods 变化 ⇒ OpSetActiveFoods（强权威，Weak=false，走强队列/限速/强制落盘）；
        /// · 冷却键变化 ⇒ OpSetFoodCooldowns（弱权威，Weak=true，P9-a 周期上报，超时不回滚）。
        /// </summary>
        public static List<WorldMutationIntent> DeriveFoodIntents(IDictionary<string, string> foodBefore,
                                                                  IDictionary<string, string> foodAfter)
        {
            var list = new List<WorldMutationIntent>();
            if (foodBefore == null && foodAfter == null) return list;
            Dictionary<string, string> before = WorldFoodProfileRules.Normalize(foodBefore);
            Dictionary<string, string> after = WorldFoodProfileRules.Normalize(foodAfter);
            if (!WorldFoodProfileRules.StrongEquals(before, after))
            {
                var p = new Dictionary<string, string>(StringComparer.Ordinal);
                p["activeFoods"] = after[WorldProfileFoodKeys.KeyActiveFoods];
                list.Add(NewIntent(WorldMutationOps.OpSetActiveFoods, p));
            }
            if (!WorldFoodProfileRules.CooldownEquals(before, after))
            {
                var p = new Dictionary<string, string>(StringComparer.Ordinal);
                p["foodCooldownsJson"] = WorldMutationWire.SerializeStringMap(WorldFoodProfileRules.CooldownsOnly(after));
                WorldMutationIntent weak = NewIntent(WorldMutationOps.OpSetFoodCooldowns, p);
                weak.Weak = true;
                list.Add(weak);
            }
            return list;
        }

        /// <summary>
        /// 成长路线批 B2（spec §2.4）：growth 子对象（WorldProfileGrowthKeys 7 键）差量推导（纯函数）。
        /// · growth_route 变化 ⇒ OpSetGrowthRoute（强权威；wuhunId 取新串的武魂，清空时取旧串的武魂）；
        /// · 各预设位变化 ⇒ OpSetGrowthPreset（强权威；index 1..6，entry = 新串，空串 = 清除）；
        /// · 无变化 ⇒ 零意图；单串非法（解不了）⇒ 不臆造意图（宁可不发）。
        /// </summary>
        public static List<WorldMutationIntent> DeriveGrowthIntents(IDictionary<string, string> observedGrowth,
                                                                   IDictionary<string, string> currentGrowth)
        {
            var list = new List<WorldMutationIntent>();
            if (observedGrowth == null && currentGrowth == null) return list;
            Dictionary<string, string> before = WorldGrowthProfileRules.Normalize(observedGrowth);
            Dictionary<string, string> after = WorldGrowthProfileRules.Normalize(currentGrowth);

            string beforeRoute = before[WorldProfileGrowthKeys.KeyRoute];
            string afterRoute = after[WorldProfileGrowthKeys.KeyRoute];
            if (!string.Equals(beforeRoute, afterRoute, StringComparison.Ordinal))
            {
                string wuhunId = "";
                string wireToValidate = afterRoute.Length > 0 ? afterRoute : beforeRoute;
                GrowthRouteState parsed;
                string error;
                if (wireToValidate.Length > 0
                    && GrowthRouteCodec.TryDecodeRoute(wireToValidate, out parsed, out error)
                    && parsed != null)
                {
                    wuhunId = parsed.WuhunId ?? "";
                }
                if (wuhunId.Length > 0)
                {
                    var p = new Dictionary<string, string>(StringComparer.Ordinal);
                    p["wuhunId"] = wuhunId;
                    p["route"] = afterRoute;
                    list.Add(NewIntent(WorldMutationOps.OpSetGrowthRoute, p));
                }
            }

            for (int i = 1; i <= GrowthRouteRules.MaxPresets; i++)
            {
                string key = WorldProfileGrowthKeys.PresetKey(i);
                if (string.Equals(before[key], after[key], StringComparison.Ordinal)) continue;
                var p = new Dictionary<string, string>(StringComparer.Ordinal);
                p["index"] = I(i);
                p["entry"] = after[key];
                list.Add(NewIntent(WorldMutationOps.OpSetGrowthPreset, p));
            }
            return list;
        }

        private static void AppendTuneIntents(string beforeText, string afterText, List<WorldMutationIntent> list)
        {
            if (string.Equals(beforeText, afterText, StringComparison.Ordinal)) return;
            Dictionary<string, TuneEntry> b = TuneInvestmentRules.ParseTable(beforeText);
            Dictionary<string, TuneEntry> a = TuneInvestmentRules.ParseTable(afterText);
            foreach (KeyValuePair<string, TuneEntry> kv in a)
            {
                TuneEntry old;
                if (b.TryGetValue(kv.Key, out old) && old.Damage == kv.Value.Damage && old.Cooldown == kv.Value.Cooldown) continue;
                var p = new Dictionary<string, string>(StringComparer.Ordinal);
                p["skillId"] = kv.Key;
                p["damage"] = I(kv.Value.Damage);
                p["cooldown"] = I(kv.Value.Cooldown);
                list.Add(NewIntent(WorldMutationOps.OpTuneSet, p));
            }
            foreach (KeyValuePair<string, TuneEntry> kv in b)
            {
                if (a.ContainsKey(kv.Key)) continue;
                var p = new Dictionary<string, string>(StringComparer.Ordinal);
                p["skillId"] = kv.Key;
                list.Add(NewIntent(WorldMutationOps.OpTuneReset, p));
            }
        }
    }

    /// <summary>
    /// mp-fix-world-mutation-sync：强意图队列合并规则（纯函数）。
    /// · OpSetMastery / OpSetPresentationOverlay / OpSetActiveFoods：param 是绝对值 ⇒ 后者覆盖前者；
    /// · OpAddExp：xpAmount 相加（封顶 AdminPanelRules.MaxGrantXp）；
    /// · 其它 op、或 Weak 不一致：不合并（调用方按 FIFO 追加，保因果序）。
    /// </summary>
    public static class WorldMutationMergeRules
    {
        public static bool TryMerge(WorldMutationIntent existing, WorldMutationIntent incoming)
        {
            if (existing == null || incoming == null) return false;
            if (existing.Weak != incoming.Weak) return false;
            if (existing.OpCode != incoming.OpCode) return false;
            if (incoming.Param == null) return false;
            switch (existing.OpCode)
            {
                case WorldMutationOps.OpSetMastery:
                case WorldMutationOps.OpSetPresentationOverlay:
                case WorldMutationOps.OpSetActiveFoods:
                    existing.Param = new Dictionary<string, string>(incoming.Param, StringComparer.Ordinal);
                    return true;
                case WorldMutationOps.OpAddExp:
                {
                    if (existing.Param == null) return false;
                    string sa, sb;
                    if (!existing.Param.TryGetValue("xpAmount", out sa) || !incoming.Param.TryGetValue("xpAmount", out sb)) return false;
                    int a, b;
                    if (!int.TryParse(sa, NumberStyles.Integer, CultureInfo.InvariantCulture, out a)) return false;
                    if (!int.TryParse(sb, NumberStyles.Integer, CultureInfo.InvariantCulture, out b)) return false;
                    long sum = (long)a + (long)b;
                    if (sum > AdminPanelRules.MaxGrantXp) sum = AdminPanelRules.MaxGrantXp;
                    if (sum < 0L) sum = 0L;
                    var p = new Dictionary<string, string>(existing.Param, StringComparer.Ordinal);
                    p["xpAmount"] = ((int)sum).ToString(CultureInfo.InvariantCulture);
                    existing.Param = p;
                    return true;
                }
            }
            return false;
        }
    }

    /// <summary>
    /// mp-fix-world-mutation-sync：强意图队列（替代 Queue&lt;WorldMutationIntent&gt;；方法名保 Enqueue/Dequeue/Count/Clear，
    /// 另加 PushFront 供 RateLimited 退避重发插回队首）。Enqueue 时与队尾同类合并（TryMerge）；
    /// PushFront/Dequeue 不改语义（退避重发是同一意图，不参与合并）。
    /// </summary>
    public sealed class WorldMutationStrongQueue
    {
        private readonly List<WorldMutationIntent> _items = new List<WorldMutationIntent>();

        public int Count { get { return _items.Count; } }

        public void Enqueue(WorldMutationIntent intent)
        {
            if (intent == null) return;
            if (_items.Count > 0)
            {
                WorldMutationIntent tail = _items[_items.Count - 1];
                if (WorldMutationMergeRules.TryMerge(tail, intent)) return;
            }
            _items.Add(intent);
        }

        public void PushFront(WorldMutationIntent intent)
        {
            if (intent == null) return;
            _items.Insert(0, intent);
        }

        public WorldMutationIntent Dequeue()
        {
            if (_items.Count == 0) return null;
            WorldMutationIntent head = _items[0];
            _items.RemoveAt(0);
            return head;
        }

        public void Clear()
        {
            _items.Clear();
        }
    }

    /// <summary>
    /// P7 世界库防撞（§7.5.7）：服务器回执 <see cref="CodeSkillIdTaken"/>，客户端把技能 id 末 8 位短码重抽后重发。
    /// 防撞判据本体仍是 <see cref="SkillOwnerStampRules.CanSubmitOverwrite"/>（禁以 Resolve 覆盖他人定义）。
    /// </summary>
    public static class WorldLibraryCollisionRules
    {
        public const string CodeSkillIdTaken = "SkillIdTaken";
        public const string ShortCodePrefixBase = "dd_custom_";

        /// <summary>短码合法性：长度 8 且逐字符 ∈ [0-9a-z]。</summary>
        public static bool IsShortCode(string code)
        {
            if (code == null || code.Length != SkillForgeCopyAsCustom.ShortCodeLength) return false;
            for (int i = 0; i < code.Length; i++)
            {
                char c = code[i];
                bool ok = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'z');
                if (!ok) return false;
            }
            return true;
        }

        /// <summary>把 dd_custom_[slug]_[8位短码] 的短码换成 <paramref name="newShortCode"/>（总长仍 ≤64）。</summary>
        public static bool TryReplaceShortCode(string skillId, string newShortCode, out string newSkillId)
        {
            newSkillId = skillId ?? "";
            if (string.IsNullOrEmpty(skillId)) return false;
            if (!IsShortCode(newShortCode)) return false;
            int sep = skillId.Length - SkillForgeCopyAsCustom.ShortCodeLength - 1;
            if (sep <= ShortCodePrefixBase.Length) return false;
            if (skillId[sep] != '_') return false;
            if (!skillId.StartsWith(ShortCodePrefixBase, StringComparison.Ordinal)) return false;
            if (!IsShortCode(skillId.Substring(sep + 1))) return false;
            string replaced = skillId.Substring(0, sep + 1) + newShortCode;
            if (replaced.Length > SkillForgeCopyAsCustom.MaxSkillIdLength) return false;
            newSkillId = replaced;
            return true;
        }
    }
}
