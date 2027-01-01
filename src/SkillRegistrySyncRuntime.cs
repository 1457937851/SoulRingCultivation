using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace DouluoDalu
{
    // ============================================================================================
    // M8-13a 服务器权威定义注册表 + 定义同步 RPC —— 宿主层（唯一碰原版符号的地方）。
    //
    // 分层：
    //   Core（SkillRegistrySync.cs）  哈希清单/diff/分块/同步状态机/文档编解码/路径/写入护栏，纯函数可测；
    //   本类                           世界存档侧路径取证落地、注册表文件读写、ZPackage 收发、限速与日志。
    //
    // 服务器权威（阶段1→阶段2 过渡口径）：
    //   · 服务器（含单人）进世界时把注册表读到内存：世界侧 `<World.GetSaveDirectory(Local, 世界名)>/DouluoDalu/custom_skills.json`；
    //     文件不存在 → 从阶段1 本地定义库（SkillForgeLibraryStore 链路）**首次建册**导入一次；存在即为权威，不再被本地库回灌。
    //   · 客户端进服后走「哈希清单先行 → 拉取式分块载荷」：清单聚合哈希一致零拉取；不一致逐条拉、逐块拼、逐条哈希校验。
    //   · 客户端缓存副本写到阶段1 定义库文件本身（现有运行时消费点 SkillSystem→SkillForgeLibraryStore 无需改动链路），
    //     覆盖前先备份 `.presync.bak`；服务器注册表为空时**不覆盖**（防误删玩家本地作品）；
    //     写盘后 13b1 会强制重载缓存 + 刷新消费面（抽签池/执行计划/显示条目）→ 新定义本会话即生效。
    //   · 单人/离线/房主：本地即服务器，同步链路整段空转 → 玩法/版本/四表指纹与 12 单现状一致（缺省=旧行为）；
    //     唯一新增副作用：单人也是 IsServer()，首次进世界会在存档侧建册一次（新增一个 JSON 文件 + 一条日志）。
    //
    // 协议（未知 kind / 未知字段一律忽略，旧端不认识的新 RPC 由 ZRpc.HandlePackage 静默丢弃，不抛不崩）：
    //   DdSkillRegistryManifest  : 21 请求(clientDefVersion,clientAggregate) / 22 回包(defVersion,清单文本)
    //   DdSkillRegistryDefinition: 31 请求(skillId,chunkIndex) / 32 回包(skillId,defHash,chunkIndex,chunkCount,bytes)
    //                              33 回包(skillId) = 服务器无此定义
    //   DdSkillRegistrySubmit    : 40 请求(规范化定义 JSON) / 42 回包(skillId,defVersion) / 43 回包(skillId,失败码,人话原因)
    //                              —— v3.2 第 6 步玩家投稿（客机上行定义→服务器治理闸→入册）；新 RPC=换包边界（1.0 统一 bump+分发）
    // ============================================================================================

    public static class SkillRegistrySyncRuntime
    {
        public const string RpcManifestName = "DdSkillRegistryManifest";
        public const string RpcDefinitionName = "DdSkillRegistryDefinition";
        /// <summary>v3.2 第 6 步：玩家投稿 RPC（客机上行定义 → 服务器治理闸 → 入册）。新 RPC = 换包边界。</summary>
        public const string RpcSubmitName = "DdSkillRegistrySubmit";

        /// <summary>客户端同步戳（上次成功同步到的 def_version + 聚合哈希）：版本协商与「注册表被回退」检测用。</summary>
        public const string ClientStampFileName = "com.douluodalu.skillregistry.json";

        private const int KindManifestRequest = 21;
        private const int KindManifestReply = 22;
        private const int KindDefinitionRequest = 31;
        private const int KindDefinitionReply = 32;
        private const int KindDefinitionMissing = 33;

        /// <summary>服务端每 peer 的最小回包间隔（秒）：与客户端拉取限速同量级，防手改客户端打爆房主。</summary>
        private const float MinPeerReplyIntervalSeconds = 0.2f;

        /// <summary>客户端同步 Completed 后周期重拉间隔（秒）：14 单定义写入后客户端自动重拉清单（纯客户端行为，零新协议）。</summary>
        public const float ResyncIntervalSeconds = 60f;

        /// <summary>mp-client-restrict-relax（R6 · Q6）：Failed 态重拉间隔（秒）= 15（稳态仍用 ResyncIntervalSeconds 60s）。</summary>
        public const float FailedResyncIntervalSeconds = 15f;

        private static readonly Encoding s_utf8NoBom = new UTF8Encoding(false);

        private sealed class ServerState
        {
            public string Path;
            public int DefVersion;
            public List<SkillDefV3> Definitions = new List<SkillDefV3>();
            public SkillRegistryManifest Manifest;
        }

        private static ServerState s_server;
        private static SkillRegistrySyncSession s_session;
        private static SkillRegistryManifest s_localManifest;
        private static readonly Dictionary<string, SkillDefV3> s_receivedDefs = new Dictionary<string, SkillDefV3>(StringComparer.Ordinal);
        private static readonly Dictionary<long, float> s_peerReplyAt = new Dictionary<long, float>();
        private static readonly HashSet<long> s_peerLogged = new HashSet<long>();
        // v3.2 第 6 步：播放快照（§7.1 空册/下架门禁）。null = 无快照（本地定义库权威）
        private static ISet<string> s_playableSnapshot;
        // 服务器侧快照缓存（s_server.Definitions 变更时重建，避免每次施放/入池现造集合）
        private static ISet<string> s_serverSnapshot;
        // B7（D10 / spec §7.2）：客机只读内存缓存快照（ApplyClientCache 填；启新会话/退世界/同步失败清空）。
        private static SkillRegistryClientCache s_clientCache = SkillRegistryClientCache.Empty;
        // 投稿限速窗口（每 peer 单独滑窗，防投稿风暴；与写服务同一数值口径）
        private static readonly Dictionary<long, SkillRateLimitWindow> s_submitWindows = new Dictionary<long, SkillRateLimitWindow>();
        // B5（P7 §7.5.7）：世界库防撞——最近一次投稿定义与撞名重抽计数（收到 SkillIdTaken 时重抽短码重发）。
        private static SkillDefV3 s_lastSubmitDef;
        private static int s_submitCollisionRetries;
        // B9（B7 报告 §1.3 id 对账 A）：本轮投稿的原始 id A（SubmitDefinition 赋值；重抽只改 s_lastSubmitDef.SkillId=A->B）。
        private static string s_submitOriginalId;
        private static bool s_clientApplied;
        private static bool s_clientFailureLogged;
        private static string s_statusZh = "未开始";
        private static float s_completedAt = -1f;
        // R5（§7.1）：同步 Failed 时刻（-1f = 本轮未失败；Failed 后周期重拉按此计时重试）
        private static float s_failedAt = -1f;

        /// <summary>最近一次同步摘要（诊断/日志用；不含新 RPC，纯本地状态）。</summary>
        public static string StatusSummary { get { return s_statusZh; } }

        /// <summary>B7（D10 / spec §7.2）：客机只读内存缓存（只在客户端填充；未同步/守卫拦下/失败 = Empty）。</summary>
        public static SkillRegistryClientCache ClientCache { get { return s_clientCache ?? SkillRegistryClientCache.Empty; } }

        /// <summary>世界侧注册表路径（服务端建册/诊断用；不可用时返回 null）。</summary>
        public static string WorldRegistryPath { get { return s_server != null ? s_server.Path : ResolveWorldRegistryPath(); } }

        /// <summary>服务器注册表当前条目数（写门 existingCount 口径；不可用 = 0）。</summary>
        public static int ServerDefinitionCount
        {
            get { return s_server != null && s_server.Definitions != null ? s_server.Definitions.Count : 0; }
        }

        /// <summary>
        /// D26：服务器注册表里该 skill_id 现有定义的 owner。返回值 = 是否已有同 id 定义（存在但 owner 空时仍返回 true）。
        /// 写门/投稿链用它决定「新建盖章 vs 已有保留原 owner」。零 catch（只读内存列表）。
        /// </summary>
        public static bool TryGetServerDefinitionOwner(string skillId, out string ownerId)
        {
            ownerId = "";
            if (s_server == null || s_server.Definitions == null || string.IsNullOrEmpty(skillId)) return false;
            for (int i = 0; i < s_server.Definitions.Count; i++)
            {
                var d = s_server.Definitions[i];
                if (d == null) continue;
                if (!string.Equals(d.SkillId ?? "", skillId, StringComparison.Ordinal)) continue;
                ownerId = d.OwnerId ?? "";
                return true;
            }
            return false;
        }

        /// <summary>
        /// F11（模板来源标签/删除权限）：该 skill_id 是否属于世界注册表（服务器权威条目）。
        /// 房主/单人读 s_server.Definitions；客机读最后一次服务器清单（s_session.ServerManifest）。
        /// 只读内存、零 catch；未进世界/尚无清单一律 false（按本地处理）。
        /// </summary>
        public static bool IsInServerRegistry(string skillId)
        {
            if (string.IsNullOrEmpty(skillId)) return false;
            if (s_server != null && s_server.Definitions != null)
            {
                for (int i = 0; i < s_server.Definitions.Count; i++)
                {
                    var d = s_server.Definitions[i];
                    if (d != null && string.Equals(d.SkillId ?? "", skillId, StringComparison.Ordinal)) return true;
                }
                return false;
            }
            if (s_session != null)
            {
                var manifest = s_session.ServerManifest;
                if (manifest != null)
                {
                    var entries = manifest.Entries;
                    for (int i = 0; i < entries.Count; i++)
                    {
                        var e = entries[i];
                        if (e != null && string.Equals(e.SkillId ?? "", skillId, StringComparison.Ordinal)) return true;
                    }
                }
            }
            return false;
        }

        /// <summary>
        /// v3.2 第 6 步：播放快照（§7.1 空册/下架门禁——联机时本地定义库以服务器注册表为准）。
        /// 客户端三种态：最近一次清单到达时重建的服务器注册表 id 集；首同步进行中（清单未达）= null →
        /// 本地库权威（启动窗口零回归，有意保留）；同步 Failed = 空集合（≠null）fail-closed——
        /// 自定义技能不可施放/不参与获取（R5：失败不自作主张用本地库，周期重拉/主动重拉恢复后随新清单重建）。
        /// 服务器（含单人）= 服务器注册表 id 集（注册表不可用 → null 回落本地库权威，与既有「回落阶段1」口径一致）；
        /// 服务器空册 = 空集合（≠null）→ 自定义技能不可施放/不参与获取。调用方只读，禁改返回集合。
        /// </summary>
        public static ISet<string> PlayableSnapshot
        {
            get
            {
                try
                {
                    if (ZNet.instance == null) return null;
                    return ZNet.instance.IsServer() ? s_serverSnapshot : s_playableSnapshot;
                }
                catch (Exception e)
                {
                    LogWarning("[Registry] 读取播放快照失败（fail-open 本地库权威）：" + e.Message);
                    return null;
                }
            }
        }

        /// <summary>
        /// v3.2 第 6 步：投稿受理后主动重拉（缩短「投稿成功→本机可施放」等待；60s 周期重拉仍是兑底）。
        /// 同步稳态（Completed）与失败态（Failed，R5 可恢复）可重开；同步中/未开始 = 无需动作（在途轮次或下次周期会自然跟上）。
        /// </summary>
        public static void RequestImmediateResync()
        {
            try
            {
                if (ZNet.instance == null || ZNet.instance.IsServer()) return;
                if (s_session == null) return;
                if (s_session.Stage != SkillRegistrySyncStage.Completed && s_session.Stage != SkillRegistrySyncStage.Failed) return;
                StartResyncRound();
            }
            catch (Exception e)
            {
                LogWarning("[Registry] 主动重拉失败（等周期重拉）：" + e.Message);
            }
        }

        private static void RebuildClientSnapshot()
        {
            var manifest = s_session != null ? s_session.ServerManifest : null;
            if (manifest == null || manifest.Count == 0)
            {
                // 空册 = 空集合（≠null）：服务器明说没有自定义技能 → 全部禁施放/禁获取（§7.1）
                s_playableSnapshot = new HashSet<string>(StringComparer.Ordinal);
                return;
            }
            var set = new HashSet<string>(StringComparer.Ordinal);
            foreach (var e in manifest.Entries)
            {
                if (e != null && !string.IsNullOrEmpty(e.SkillId)) set.Add(e.SkillId);
            }
            s_playableSnapshot = set;
        }

        private static void RebuildServerSnapshot()
        {
            var set = new HashSet<string>(StringComparer.Ordinal);
            if (s_server != null && s_server.Definitions != null)
            {
                for (int i = 0; i < s_server.Definitions.Count; i++)
                {
                    var d = s_server.Definitions[i];
                    if (d != null && !string.IsNullOrEmpty(d.SkillId)) set.Add(d.SkillId);
                }
            }
            s_serverSnapshot = set;
        }

        /// <summary>
        /// 握手第二层（13b1 · 指纹分层）：本端**运行时定义层**聚合哈希。
        /// 服务器侧 = 世界注册表的清单聚合哈希（客户端跟着拉的就是这一套）；
        /// 注册表不可用（云端存档等）或客机 → 回落到本地定义库的清单聚合哈希。
        /// 算法单源：一律走 <see cref="SkillRegistryManifestRules.Build"/> → <see cref="SkillRegistryHash.ComputeAggregate"/>，
        /// 本类不另写哈希公式。取不到（路径不可用/异常）时返回空串 = 旧端口径（握手侧比对自动跳过，不报错）。
        /// </summary>
        public static string HandshakeDefinitionsAggregate
        {
            get
            {
                try
                {
                    if (ZNet.instance != null && ZNet.instance.IsServer() && s_server != null && s_server.Manifest != null)
                    {
                        return s_server.Manifest.AggregateHash ?? "";
                    }
                    var local = SkillForgeLibraryStore.LoadAll();
                    return HandshakeValidator.ComputeDefinitionsAggregate(local);
                }
                catch (Exception e)
                {
                    LogWarning("[Registry] 计算定义层聚合哈希失败（握手第二层跳过）：" + e.Message);
                    return "";
                }
            }
        }

        // ============================================================================================
        // 服务器侧：进世界建册一次
        // ============================================================================================

        /// <summary>
        /// M8-14（L1 写入权威）：服务器侧定义落盘（写服务经治理闸判定后调本方法提交）。
        /// 内存 upsert（复用 13a TryUpsert + DefaultGate 结构门）→ 重迨清单 → 原子落盘。
        /// 客户端经「清单聚合哈希不一致 → 拉取」自动拿到新定义（周期重拉 ≤60s 收口）。
        /// 返回 false = 服务器状态不可用或结构门拒收（此时内存态**未变**，防半写）。
        /// </summary>
        public static bool CommitServerWrite(SkillDefV3 def)
        {
            try
            {
                if (def == null || s_server == null) return false;
                var status = SkillRegistryWriteRules.TryUpsert(
                    s_server.Definitions, def, SkillRegistryWriteRules.DefaultGate, ref s_server.DefVersion);
                if (status != SkillRegistryWriteStatus.Accepted) return false;
                s_server.Manifest = SkillRegistryManifestRules.Build(s_server.Definitions, s_server.DefVersion);
                RebuildServerSnapshot();
                string path = s_server.Path;
                if (!string.IsNullOrEmpty(path))
                {
                    SkillForgeLibraryFile.AtomicWrite(
                        path,
                        SkillRegistryDocumentCodec.Serialize(s_server.DefVersion, s_server.Definitions),
                        s_utf8NoBom);
                }
                s_statusZh = "服务器注册表已更新 def_version=" + s_server.DefVersion.ToString(System.Globalization.CultureInfo.InvariantCulture)
                             + " 定义=" + s_server.Definitions.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
                LogInfo("[Registry] " + s_statusZh);
                return true;
            }
            catch (Exception e)
            {
                LogWarning("[Registry] 服务器定义写入失败（内存态保持）：" + e.Message);
                return false;
            }
        }

        /// <summary>
        /// 服务端进世界建册（由 <see cref="CoopSyncManager.EnsureWorldRpcs"/> 每次进世界调用一次）。
        /// 非服务器（客机/单机菜单）直接返回：客机注册表由客户端缓存链路负责。
        /// </summary>
        public static void EnsureWorldRegistry()
        {
            s_server = null;
            s_peerReplyAt.Clear();
            s_peerLogged.Clear();
            s_submitWindows.Clear();
            s_playableSnapshot = null;
            s_serverSnapshot = null;
            s_statusZh = "未开始";
            try
            {
                if (ZNet.instance == null || !ZNet.instance.IsServer()) return;

                string path = ResolveWorldRegistryPath();
                if (string.IsNullOrEmpty(path))
                {
                    s_statusZh = "世界存档路径不可用（云端存档/路径异常）→ 回落阶段1 本地定义库";
                    LogWarning("[Registry] " + s_statusZh);
                    return;
                }

                var state = new ServerState { Path = path };
                if (File.Exists(path))
                {
                    LoadServerRegistry(state);
                }
                else
                {
                    BootstrapServerRegistry(state);
                }
                state.Manifest = SkillRegistryManifestRules.Build(state.Definitions, state.DefVersion);
                s_server = state;
                RebuildServerSnapshot();
                s_statusZh = "服务器注册表就绪 def_version=" + state.DefVersion.ToString(System.Globalization.CultureInfo.InvariantCulture)
                             + " 定义=" + state.Definitions.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)
                             + " 聚合=" + Short(state.Manifest.AggregateHash);
                LogInfo("[Registry] " + s_statusZh + " path=" + path);

                // 权威分歧只报告不覆盖：服主在工坊改了本地库，需 14 单的服务器写入路径才会进注册表
                if (SkillForgeLibraryStore.ConfigFilePath != null)
                {
                    var local = SkillForgeLibraryStore.LoadAll();
                    var localManifest = SkillRegistryManifestRules.Build(local, 0);
                    if (!string.Equals(localManifest.AggregateHash, state.Manifest.AggregateHash, StringComparison.OrdinalIgnoreCase))
                    {
                        LogInfo("[Registry] 本地定义库与世界注册表不一致（本地 " + Short(localManifest.AggregateHash)
                                + " / 注册表 " + Short(state.Manifest.AggregateHash)
                                + "）：注册表为权威，定义写回走 14 单服务器校验入口");
                    }
                }
            }
            catch (Exception e)
            {
                s_server = null;
                s_statusZh = "建册失败：" + e.Message;
                LogWarning("[Registry] 服务端注册表建册失败（回落阶段1 本地定义库）：" + e.Message);
            }
        }

        private static void LoadServerRegistry(ServerState state)
        {
            string json = File.ReadAllText(state.Path, s_utf8NoBom);
            int defVersion;
            List<SkillDefV3> defs;
            string error;
            if (!SkillRegistryDocumentCodec.TryParse(json, out defVersion, out defs, out error))
            {
                // 损坏注册表：备份保留原始字节（可人工修复），本轮按空册跑，绝不静默覆盖
                TryCorruptBackup(state.Path);
                state.DefVersion = 0;
                state.Definitions = new List<SkillDefV3>();
                LogWarning("[Registry] 世界注册表解析失败，已备份 .bak 并按空册运行：" + (error ?? ""));
                return;
            }
            state.DefVersion = defVersion;
            // 与清单构建/迁移器共用同一套规范化（去重、排序、截断）：手改注册表里的重复 id 不会让
            // 清单哈希与实际下发定义打架
            int dropped;
            int truncated;
            state.Definitions = SkillRegistryMigration.NormalizeDefinitions(
                defs,
                SkillRegistryLimits.MaxDefinitions,
                out dropped,
                out truncated);
            if (dropped > 0 || truncated > 0)
            {
                LogWarning("[Registry] 注册表规范化：丢弃 " + dropped.ToString(System.Globalization.CultureInfo.InvariantCulture)
                           + " 条（空/超长/重复 id），超上限截断 " + truncated.ToString(System.Globalization.CultureInfo.InvariantCulture) + " 条");
            }

            // M8-14（L2 载入净化）：越界值钳到治理上限 + 审计（防旧档/手改档的越界定义进入世界）。
            // 与写门共用同一张 limits 表（SkillGovernanceConfig.Limits），判定在哪拒、这里就在哪钳。
            int clamped = SkillGovernanceRules.ClampInPlace(
                state.Definitions,
                SkillGovernanceConfig.Limits(),
                (def, detail) =>
                {
                    LogWarning("[Registry] 载入净化钳制「" + (def != null ? def.SkillId : "?") + "」：" + detail);
                    DdGovernanceAudit.Log("registry_clamp", "-", def != null ? def.SkillId : "-",
                        def != null ? def.SkillId : "-", "clamped", detail);
                });
            if (clamped > 0)
            {
                LogWarning("[Registry] 载入净化共钳制 " + clamped.ToString(System.Globalization.CultureInfo.InvariantCulture) + " 处越界值");
            }
        }

        private static void BootstrapServerRegistry(ServerState state)
        {
            var local = SkillForgeLibraryStore.LoadAll();
            var migrated = SkillRegistryMigration.BootstrapFromLocal(local);
            state.DefVersion = migrated.Definitions.Count > 0 ? 1 : 0;
            state.Definitions = migrated.Definitions;

            try
            {
                SkillForgeLibraryFile.AtomicWrite(
                    state.Path,
                    SkillRegistryDocumentCodec.Serialize(state.DefVersion, state.Definitions),
                    s_utf8NoBom);
            }
            catch (Exception e)
            {
                // 落盘失败不砸游戏：内存册照常服务本次会话，下次进世界重试建册
                LogWarning("[Registry] 世界注册表建册落盘失败（本次会话仍用内存册）：" + e.Message);
            }

            LogInfo("[Registry] 世界注册表首次建册：从阶段1 本地定义库导入 "
                    + state.Definitions.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + " 条（丢弃 " + migrated.DroppedCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + " / 超上限截断 " + migrated.TruncatedCount.ToString(System.Globalization.CultureInfo.InvariantCulture) + "）");
        }

        // ============================================================================================
        // 客户端侧：0.25s 驱动（由 CoopSyncManager.TickVisualMirror 同拍调用）
        // ============================================================================================

        /// <summary>客户端同步驱动：限速、断点续传、失败收敛全在 Core 状态机里；这里只负责发/收/落盘。</summary>
        public static void Tick(float now)
        {
            try
            {
                if (ZNet.instance == null || ZRoutedRpc.instance == null) return;
                if (ZNet.instance.IsServer()) return;                       // 房主/单人：本地即服务器，零同步
                if (ZNet.instance.GetPeerConnections() <= 0) return;        // 离线：不发起
                var serverPeerInfo = ZNet.instance.GetServerPeer();
                long serverPeer = serverPeerInfo != null ? serverPeerInfo.m_uid : 0L;
                if (serverPeer == 0L) return;

                if (s_session == null)
                {
                    if (!StartClientSession()) return;
                }

                // M8-14：Completed 后周期重拉（纯客户端行为，零新协议）。服务器写完定义后 ≤60s 自动下发到客户端。
                // R5（§7.1）：Failed 同样周期重拉——首同步失败不再整会话终态（重试恢复前快照=空集 fail-closed）。
                if ((s_session.Stage == SkillRegistrySyncStage.Completed
                        && s_completedAt > 0f && now - s_completedAt >= ResyncIntervalSeconds)
                    || (s_session.Stage == SkillRegistrySyncStage.Failed
                        && s_failedAt >= 0f && now - s_failedAt >= FailedResyncIntervalSeconds))
                {
                    StartResyncRound();
                    return;
                }

                SkillRegistryPullRequest request;
                var action = s_session.Tick(now, out request);
                switch (action)
                {
                    case SkillRegistryTickAction.RequestManifest:
                        SendManifestRequest(serverPeer);
                        break;
                    case SkillRegistryTickAction.RequestDefinition:
                        if (request != null) SendDefinitionRequest(serverPeer, request);
                        break;
                    case SkillRegistryTickAction.Completed:
                        if (s_completedAt <= 0f) s_completedAt = now;
                        ApplyClientCache();
                        break;
                    case SkillRegistryTickAction.Failed:
                        if (s_failedAt < 0f)
                        {
                            s_failedAt = now;
                            // R5（§7.1）：同步失败不自作主张用本地库——快照=空集 fail-closed（自定义技能不可施放/获取），
                            // 周期重拉/主动重拉恢复后随新清单重建快照。
                            s_playableSnapshot = new HashSet<string>(StringComparer.Ordinal);
                            // B7（D10）：客机定义来源只读缓存 ⇒ 失败时一并清空缓存（fail-closed，不留上一轮）。
                            s_clientCache = SkillRegistryClientCache.Empty;
                        }
                        if (!s_clientFailureLogged)
                        {
                            s_clientFailureLogged = true;
                            LogWarning("[Registry] 定义同步失败：" + s_session.LastErrorZh);
                        }
                        break;
                }
            }
            catch (Exception e)
            {
                LogWarning("[Registry] 客户端同步驱动失败：" + e.Message);
            }
        }

        private static bool StartClientSession()
        {
            var local = SkillForgeLibraryStore.LoadAll();
            s_localManifest = SkillRegistryManifestRules.Build(local, 0);
            int knownVersion;
            ReadClientStamp(out knownVersion);
            s_session = new SkillRegistrySyncSession(s_localManifest, knownVersion);
            s_clientApplied = false;
            s_clientFailureLogged = false;
            s_completedAt = -1f;
            s_failedAt = -1f;
            s_playableSnapshot = null; // 首同步未完成：本地库权威（启动窗口零回归）
            s_clientCache = SkillRegistryClientCache.Empty; // B7（D10）：新一轮同步从空缓存起（客机定义来源=只读缓存）
            s_statusZh = "同步开始（本地定义 " + s_localManifest.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)
                         + " 条，聚合 " + Short(s_localManifest.AggregateHash) + "）";
            LogInfo("[Registry] " + s_statusZh + "，向房主请求哈希清单");
            return true;
        }

        /// <summary>
        /// M8-14：Completed 后重开一轮同步（服务器写完定义后周期重拉）。
        /// 本地清单与版本号推进到上次同步到的服务器状态（RequestResync 内部更新，防 diff 拿旧本地库对比）。
        /// </summary>
        private static void StartResyncRound()
        {
            if (s_session == null) return;
            int known = s_session.ServerDefVersion > 0 ? s_session.ServerDefVersion : s_session.ClientDefVersion;
            var local = SkillForgeLibraryStore.LoadAll();
            var manifest = SkillRegistryManifestRules.Build(local, 0);
            if (!s_session.RequestResync(manifest, known)) return;
            s_receivedDefs.Clear();
            s_clientApplied = false;
            s_clientFailureLogged = false;
            s_completedAt = -1f;
            s_failedAt = -1f;
            LogInfo("[Registry] 周期重拉：重新请求哈希清单（def_version=" + known.ToString(System.Globalization.CultureInfo.InvariantCulture) + "）");
        }

        private static void SendManifestRequest(long serverPeer)
        {
            try
            {
                var pkg = new ZPackage();
                pkg.Write(KindManifestRequest);
                pkg.Write(s_session.ClientDefVersion);
                pkg.Write(s_session.LocalAggregateHash ?? "");
                ZRoutedRpc.instance.InvokeRoutedRPC(serverPeer, RpcManifestName, pkg);
            }
            catch (Exception e)
            {
                // 发包异常不砸游戏：立即计入重试（不等 5s 超时），超限自然收敛到 Failed
                LogWarning("[Registry] 清单请求发送失败：" + e.Message);
                s_session.OnTransportFailure(Time.time);
            }
        }

        private static void SendDefinitionRequest(long serverPeer, SkillRegistryPullRequest request)
        {
            try
            {
                var pkg = new ZPackage();
                pkg.Write(KindDefinitionRequest);
                pkg.Write(request.SkillId ?? "");
                pkg.Write(request.ChunkIndex);
                ZRoutedRpc.instance.InvokeRoutedRPC(serverPeer, RpcDefinitionName, pkg);
            }
            catch (Exception e)
            {
                LogWarning("[Registry] 定义请求发送失败：" + e.Message);
                s_session.OnTransportFailure(Time.time);
            }
        }

        /// <summary>
        /// B7（D10 / spec §7.2）：同步完成后的收口——**不再覆盖写本地用户库**，改为把服务器定义填进只读内存缓存
        /// <see cref="SkillRegistryClientCache"/>，再刷新消费面 → **本会话生效**（无需重启）；客机本地库文件一个字节不动。
        /// 服务器空册 / 路径不可用 / 有失败条 / 组装不齐 四条守卫保留语义，只是「不覆盖」变成「不填缓存」。
        /// 四条守卫先后顺序：空册 → 零拉取 → 路径 → 失败条 → 组装不齐。
        /// </summary>
        private static void ApplyClientCache()
        {
            if (s_clientApplied) return;
            s_clientApplied = true;
            s_clientCache = SkillRegistryClientCache.Empty;   // 守卫拦下/失败时保持空缓存（fail-closed，不留上一轮）

            var serverManifest = s_session.ServerManifest;
            string cachePath = SkillForgeLibraryStore.ConfigFilePath;
            if (serverManifest == null || serverManifest.Count == 0)
            {
                s_statusZh = "服务器定义库为空 → 不填充只读缓存（保留本地定义库）";
                LogInfo("[Registry] " + s_statusZh);
                WriteClientStamp(s_session.ServerDefVersion, s_session.ServerAggregateHash);
                return;
            }
            // 稳态零拉取：本地库与服务器一致（Diff.RequiresPull == false）时本轮没有任何收到条。
            // 客机定义来源只有只读缓存 ⇒ 不提前返回，仍走下方同一组装入口（实收空 + 本地库按清单逐条哈希复核 ⇒
            // 全集复用本地；只填只读缓存、仍不写本地库文件），同步戳由下方成功出口统一写。
            var diff = s_session.Diff;
            if (diff == null || !diff.RequiresPull)
            {
                s_statusZh = "本地定义库与服务器一致（零拉取）→ 只填只读缓存（def_version="
                             + s_session.ServerDefVersion.ToString(System.Globalization.CultureInfo.InvariantCulture)
                             + (diff != null && diff.ClientOnly.Count > 0
                                 ? "，本地独有 " + diff.ClientOnly.Count.ToString(System.Globalization.CultureInfo.InvariantCulture) + " 条保留不删"
                                 : "")
                             + "）";
                LogInfo("[Registry] " + s_statusZh);
            }
            if (string.IsNullOrEmpty(cachePath))
            {
                s_statusZh = "本地定义库路径不可用 → 不填充只读缓存";
                LogWarning("[Registry] " + s_statusZh);
                return;
            }
            if (s_session.FailedCount > 0)
            {
                s_statusZh = "有 " + s_session.FailedCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                             + " 条定义校验失败 → 不填充只读缓存（避免半套定义进玩法）";
                LogWarning("[Registry] " + s_statusZh);
                return;
            }

            // 服务器全集组装**单一入口**（Core 纯函数）：本世界实收 ∪ 本地库中 id+哈希与清单一致的条目，
            // 填缓存前逐条按清单哈希复核（不符丢弃并计数）。13a 只取实收 → 宿主加条后客机永远拼不齐、
            // 新技能永不下发（且不写戳 → 每次进世界重复协商）。
            var assembly = SkillRegistryAssembler.Assemble(serverManifest, s_receivedDefs, SkillForgeLibraryStore.LoadAll());
            if (!assembly.IsComplete)
            {
                s_statusZh = "清单 " + serverManifest.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)
                             + " 条但只组装出 " + assembly.Definitions.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)
                             + " 条（缺 " + assembly.Missing.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)
                             + (assembly.HashMismatch.Count > 0
                                 ? " / 哈希不符 " + assembly.HashMismatch.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)
                                 : "")
                             + "）→ 不填充只读缓存";
                LogWarning("[Registry] " + s_statusZh);
                return;
            }
            var ordered = assembly.Definitions;

            try
            {
                // B7（D10）：只填只读内存缓存（不碰本地库文件、不再产生 .presync.bak）
                s_clientCache = SkillRegistryClientCache.Build(ordered, s_session.ServerDefVersion, s_session.ServerAggregateHash);
                // 13b1：填缓存后强制重建消费面（抽签池/执行计划/显示条目），
                // 否则一次性的 EnsureLoaded 缓存会把新定义拖到重启游戏才生效
                SkillSystem.ReloadCustomDefinitions();
                WriteClientStamp(s_session.ServerDefVersion, s_session.ServerAggregateHash);
                s_statusZh = "服务器 " + ordered.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)
                             + " 条定义已填入客机只读缓存（def_version="
                             + s_session.ServerDefVersion.ToString(System.Globalization.CultureInfo.InvariantCulture)
                             + "，不写本地库）：本世界实收 "
                             + assembly.ReceivedFromWire.ToString(System.Globalization.CultureInfo.InvariantCulture)
                             + " 条 / 复用本地 " + assembly.ReusedFromLocal.ToString(System.Globalization.CultureInfo.InvariantCulture)
                             + " 条，本会话生效";
                LogInfo("[Registry] " + s_statusZh);
            }
            catch (Exception e)
            {
                s_clientCache = SkillRegistryClientCache.Empty;
                s_statusZh = "填充客机只读缓存失败：" + e.Message;
                LogWarning("[Registry] " + s_statusZh);
            }
        }

        // ============================================================================================
        // RPC 收发
        // ============================================================================================

        /// <summary>清单 RPC 入口（双向：客户端上行请求 / 服务器下行回包，靠 kind 区分）。</summary>
        public static void OnRpcManifest(long sender, ZPackage pkg)
        {
            try
            {
                if (pkg == null) return;
                int kind = pkg.ReadInt();
                if (kind == KindManifestRequest)
                {
                    HandleManifestRequest(sender, pkg);
                }
                else if (kind == KindManifestReply)
                {
                    HandleManifestReply(pkg);
                }
                // 未知 kind：13b/14 扩展用，忽略不报错（旧端/新端混跑不炸）
            }
            catch (Exception e)
            {
                LogWarning("[Registry] 清单包处理失败：" + e.Message);
            }
        }

        /// <summary>定义 RPC 入口（双向，同 <see cref="OnRpcManifest"/>）。</summary>
        public static void OnRpcDefinition(long sender, ZPackage pkg)
        {
            try
            {
                if (pkg == null) return;
                int kind = pkg.ReadInt();
                if (kind == KindDefinitionRequest)
                {
                    HandleDefinitionRequest(sender, pkg);
                }
                else if (kind == KindDefinitionReply)
                {
                    HandleDefinitionReply(pkg);
                }
                else if (kind == KindDefinitionMissing)
                {
                    HandleDefinitionMissing(pkg);
                }
            }
            catch (Exception e)
            {
                LogWarning("[Registry] 定义包处理失败：" + e.Message);
            }
        }

        /// <summary>v3.2 第 6 步：投稿 RPC 入口（双向：客机上行请求 / 服务器下行回执，靠 kind 区分；未知 kind 忽略不报错）。</summary>
        public static void OnRpcSubmit(long sender, ZPackage pkg)
        {
            try
            {
                if (pkg == null) return;
                int kind = pkg.ReadInt();
                if (kind == SkillRegistrySubmitRules.KindSubmitRequest)
                {
                    HandleSubmitRequest(sender, pkg);
                }
                else if (kind == SkillRegistrySubmitRules.KindSubmitAccepted)
                {
                    HandleSubmitAccepted(pkg);
                }
                else if (kind == SkillRegistrySubmitRules.KindSubmitRejected)
                {
                    HandleSubmitRejected(pkg);
                }
                // 未知 kind：忽略（与既有两条 RPC 同口径，新端旧端混跑不炸）
            }
            catch (Exception e)
            {
                LogWarning("[Registry] 投稿包处理失败：" + e.Message);
            }
        }

        // ============================================================================================
        // 投稿 RPC（v3.2 第 6 步）：客机上行定义 → 服务器治理闸 → 入册/拒绝回执
        // ============================================================================================

        /// <summary>
        /// 客户端发送投稿（保存即投稿，面板 OnSaveToLibrary 调用）。
        /// 服务器/单人走 <see cref="SkillRegistryWriteService.TryWriteDefinition"/>，不走 RPC（本地即权威）。
        /// 返回 false = 未发包（离线/服务器/载荷非法）——调用方按「仅本地保存」口径展示。
        /// </summary>
        public static bool SubmitDefinition(SkillDefV3 def)
        {
            try
            {
                if (def == null) return false;
                if (ZNet.instance == null || ZRoutedRpc.instance == null) return false;
                if (ZNet.instance.IsServer()) return false;
                if (ZNet.instance.GetPeerConnections() <= 0) return false;
                var serverPeer = ZNet.instance.GetServerPeer();
                long serverPeerId = serverPeer != null ? serverPeer.m_uid : 0L;
                if (serverPeerId == 0L) return false;
                string json;
                try
                {
                    json = SkillDefV3Json.Serialize(def);
                }
                catch (ArgumentException e)
                {
                    LogWarning("[Registry] 投稿定义无法序列化（NaN/Inf？）：" + e.Message);
                    return false;
                }
                SkillDefV3 probe;
                string error;
                if (!SkillRegistrySubmitRules.TryValidatePayload(json, out probe, out error))
                {
                    LogWarning("[Registry] 投稿载荷自检失败：" + (error ?? ""));
                    return false;
                }
                var pkg = new ZPackage();
                pkg.Write(SkillRegistrySubmitRules.KindSubmitRequest);
                pkg.Write(json);
                ZRoutedRpc.instance.InvokeRoutedRPC(serverPeerId, RpcSubmitName, pkg);
                s_lastSubmitDef = def;
                s_submitCollisionRetries = 0;
                s_submitOriginalId = def.SkillId ?? "";
                return true;
            }
            catch (Exception e)
            {
                LogWarning("[Registry] 投稿发送失败：" + e.Message);
                return false;
            }
        }

        /// <summary>
        /// 服务器侧投稿处理：来源校验 → 载荷解析 → 限速 → 治理闸（结构→lint（含积分硬上限 budget_over 红）→limits）→ 入册。
        /// 限速+治理闸+入册+服务器本地库写回走 SkillRegistryWriteService.TryWriteThroughGovernance 核心管线
        /// （写门单源，防双份漂移）；投稿独有面（peer 署名/每 peer 滑窗/回执/审计口径）在本函数收口。
        /// 额度预校验（软）：不硬拒——额度是个人成长线（施放时权威复判已有），投稿只记 verdict.BudgetOver 附注。
        /// 诚实口径（三层权威）：不防改过的客户端绕过面板直发构造包——载荷仍过治理闸/限速/护栏，但
        /// owner 客户端权威的施放面不受本 RPC 保护（见 v3.2 第 3 步记债①，归 1.0 换包波一并评估）。
        /// </summary>
        private static void HandleSubmitRequest(long sender, ZPackage pkg)
        {
            if (ZNet.instance == null || !ZNet.instance.IsServer()) return; // 客机收到同侪请求：不接管
            if (sender <= 0L)
            {
                LogWarning("[Registry] 投稿来源非法（sender=" + sender.ToString(System.Globalization.CultureInfo.InvariantCulture) + "），丢弃");
                return;
            }

            // 来源校验：sender 必须是已连接 peer；作者一律以服务器侧玩家名为准（防伪造他人署名）
            ZNetPeer peer = null;
            string playerName = "";
            try
            {
                peer = ZNet.instance.GetPeer(sender);
                if (peer != null) playerName = peer.m_playerName ?? "";
            }
            catch (Exception e)
            {
                LogWarning("[Registry] 投稿来源 peer 解析失败（按匿名处理）：" + e.Message);
            }
            if (peer == null)
            {
                LogWarning("[Registry] 投稿来源不是已连接玩家（sender=" + sender.ToString(System.Globalization.CultureInfo.InvariantCulture) + "），丢弃");
                return;
            }

            string json = pkg.ReadString();
            SkillDefV3 def;
            string error;
            if (!SkillRegistrySubmitRules.TryValidatePayload(json, out def, out error))
            {
                SendSubmitRejected(sender, "", SkillCastFailure.RegistryRejected, "载荷解析失败：" + (error ?? ""));
                return;
            }
            string skillId = def.SkillId ?? "";
            if (!string.IsNullOrEmpty(playerName)) def.Author = playerName; // 服务器侧署名

            // D26：owner 权威来自服务器解析的 peer 角色身份（载荷里的 owner_id 一律不信任、被覆盖/保留）。
            // 取不到身份 ⇒ 拒绝投稿（不能盖空 owner = 变全服共享）；已有同 id 的 owner 非空且不是本人 ⇒ 拒绝（引导先复制副本）。
            string submitterOwnerId = SkillOwnerIdentity.PeerOwnerId(peer);
            if (string.IsNullOrEmpty(submitterOwnerId))
            {
                SendSubmitRejected(sender, skillId, SkillCastFailure.RegistryRejected, SkillOwnerStampRules.EmptyOwnerRejectZh);
                DdGovernanceAudit.Log("submit_rejected", playerName, skillId, skillId,
                    SkillCastFailure.RegistryRejected.ToString(), SkillOwnerStampRules.EmptyOwnerRejectZh);
                return;
            }
            string existingOwnerId;
            bool exists = TryGetServerDefinitionOwner(skillId, out existingOwnerId);
            if (!SkillOwnerStampRules.CanSubmitOverwrite(exists, existingOwnerId, submitterOwnerId))
            {
                SendSubmitRejectedWithCode(sender, skillId, WorldLibraryCollisionRules.CodeSkillIdTaken, SkillOwnerStampRules.OtherOwnerRejectZh);
                DdGovernanceAudit.Log("submit_rejected", playerName, skillId, skillId,
                    WorldLibraryCollisionRules.CodeSkillIdTaken, SkillOwnerStampRules.OtherOwnerRejectZh);
                return;
            }
            def.OwnerId = SkillOwnerStampRules.Resolve(exists, existingOwnerId, submitterOwnerId);

            // forge-audit §4.2：投稿分叉（覆写护栏之后、写管线之前）。
            // actorCanCreate = 发送方 peer 在 adminlist（§2.6 服务器侧授权口径）|| 服主审查关闭（直入池）。
            // 否则（普通玩家 + 服主审查开）⇒ 入待审队列，回执仍 kind 42 但语义「已入待审」。
            bool actorCanCreate = SkillAuditQueueRuntime.IsPeerAdmin(peer) || !SkillGovernanceConfig.HostReviewEnabled();
            if (!actorCanCreate)
            {
                string queueError;
                if (!SkillAuditQueueRuntime.TryEnqueueSubmission(def, playerName, submitterOwnerId, out queueError))
                {
                    SendSubmitRejected(sender, skillId, SkillCastFailure.RegistryRejected, queueError ?? SkillAuditQueueRules.QueueFullReason);
                    DdGovernanceAudit.Log("submit_rejected", playerName, skillId, skillId, SkillCastFailure.RegistryRejected.ToString(), queueError ?? "");
                    return;
                }
                DdGovernanceAudit.Log("submit_queued", playerName, skillId, skillId, "queued", "作者=" + playerName);
                var queuedReply = new ZPackage();
                queuedReply.Write(SkillRegistrySubmitRules.KindSubmitAccepted);
                queuedReply.Write(skillId);
                queuedReply.Write(s_server != null ? s_server.DefVersion : 0);
                ZRoutedRpc.instance.InvokeRoutedRPC(sender, RpcSubmitName, queuedReply);
                return;
            }

            // 限速（每 peer 滑窗）+ 治理闸 + 入册 + 服务器本地库写回：写门核心管线单源（SkillRegistryWriteService）
            var limits = SkillGovernanceConfig.Limits();
            SkillRateLimitWindow window;
            if (!s_submitWindows.TryGetValue(sender, out window))
            {
                window = null;
            }
            var result = SkillRegistryWriteService.TryWriteThroughGovernance(def, ref window, limits);
            s_submitWindows[sender] = window; // 滑窗状态写回（每 peer 独立；与写服务同一数值口径 RegistryWritesPerMinute）

            if (!result.Accepted)
            {
                SendSubmitRejected(sender, skillId, result.FailureCode, result.ReasonZh);
                // P2-4 销账：审计 result 字段用枚举名（可机读，与写门同口径）
                if (result.CommitFailed)
                {
                    DdGovernanceAudit.Log("submit_failed", playerName, skillId, skillId, SkillCastFailure.RegistryRejected.ToString(), result.ReasonZh);
                }
                else if (result.FailureCode == SkillCastFailure.RateLimited)
                {
                    DdGovernanceAudit.Log("submit_rate_limited", playerName, skillId, skillId, SkillCastFailure.RateLimited.ToString(), result.ReasonZh);
                }
                else
                {
                    DdGovernanceAudit.Log("submit_rejected", playerName, skillId, skillId, SkillCastFailure.RegistryRejected.ToString(), result.ReasonZh);
                }
                return;
            }

            DdGovernanceAudit.Log("submit_accepted", playerName, skillId, skillId, "accepted", "作者=" + playerName);

            var reply = new ZPackage();
            reply.Write(SkillRegistrySubmitRules.KindSubmitAccepted);
            reply.Write(skillId);
            reply.Write(s_server != null ? s_server.DefVersion : 0);
            ZRoutedRpc.instance.InvokeRoutedRPC(sender, RpcSubmitName, reply);
        }

        private static void SendSubmitRejected(long target, string skillId, SkillCastFailure code, string reason)
        {
            try
            {
                var reply = new ZPackage();
                reply.Write(SkillRegistrySubmitRules.KindSubmitRejected);
                reply.Write(skillId ?? "");
                reply.Write(code.ToString());
                reply.Write(reason ?? "");
                ZRoutedRpc.instance.InvokeRoutedRPC(target, RpcSubmitName, reply);
            }
            catch (Exception e)
            {
                LogWarning("[Registry] 投稿拒绝回执发送失败：" + e.Message);
            }
        }

        private static void SendSubmitRejectedWithCode(long target, string skillId, string code, string reason)
        {
            var reply = new ZPackage();
            reply.Write(SkillRegistrySubmitRules.KindSubmitRejected);
            reply.Write(skillId ?? "");
            reply.Write(code ?? "");
            reply.Write(reason ?? "");
            ZRoutedRpc.instance.InvokeRoutedRPC(target, RpcSubmitName, reply);
        }

        private static void HandleSubmitAccepted(ZPackage pkg)
        {
            string skillId = pkg.ReadString();
            int defVersion = pkg.ReadInt();
            SkillDefV3 submittedDef = s_lastSubmitDef;
            string originalId = s_submitOriginalId;
            s_lastSubmitDef = null;
            s_submitCollisionRetries = 0;
            s_submitOriginalId = null;
            LogInfo("[Registry] 投稿受理：" + (skillId ?? "") + "（服务器 def_version="
                    + defVersion.ToString(System.Globalization.CultureInfo.InvariantCulture) + "）");

            // forge-audit §4.2/§4.7：回执语义按本地 verdict 分叉。
            // !CanCreate（普通玩家 + 服主审查开）⇒ 队列语义：跳过撞名对账与主动重拉（队列受理不改注册表，无需对账/重拉）；
            // CanCreate ⇒ 现状直入池：两副作用原样保留。两端 verdict 同源 adminlist/服主审查 cfg，不会分歧。
            if (!LocalCanCreate())
            {
                DouluoPlugin.ShowMsg("技能「" + (skillId ?? "") + "」已进入待审队列，等待服主审核");
                return;
            }
            DouluoPlugin.ShowMsg("技能「" + (skillId ?? "") + "」投稿成功，服务器已入册（全端稍后自动同步）");
            ReconcileLocalLibraryAfterAccepted(originalId, skillId, submittedDef);
            RequestImmediateResync();
        }

        /// <summary>
        /// forge-audit §4.7：投稿受理回执的本地 verdict（与服务器分叉判据同源，两端不分歧）：
        /// CanCreate = isHost || isAdmin（Jotunn PlayerIsAdmin，由服务器按 adminlist 下发）|| !服主审查（cfg 同步）。
        /// 本方法只在客机回执路径调用（服务器/单人走 TryWriteDefinition 不经 RPC），故 isServer/isHost 恒 false。
        /// </summary>
        private static bool LocalCanCreate()
        {
            try
            {
                bool isServer = ZNet.instance != null && ZNet.instance.IsServer();
                bool isHost = isServer;
                bool isAdmin = false;
                var sm = Jotunn.Managers.SynchronizationManager.Instance;
                if (sm != null) isAdmin = sm.PlayerIsAdmin;
                bool allowPlayers = !SkillGovernanceConfig.HostReviewEnabled();
                return ForgePermission.Evaluate(isServer, isHost, isAdmin, allowPlayers).CanCreate;
            }
            catch (Exception e)
            {
                // 取值异常按直入池口径展示（fail-open 只影响提示文案，不影响服务器权威判定）
                LogWarning("[Registry] 投稿回执本地 verdict 判定失败（按直入池文案展示）：" + e.Message);
                return true;
            }
        }

        /// <summary>
        /// B9（B7 报告 §1.3 id 对账 A）：投稿受理（可能经过撞名重抽 A→B）后，把本地定义库里的旧条 A
        /// 对账改名为 B。时机：HandleSubmitAccepted 内 + 重抽/匹配守卫（stale ack 挡掉）之后；
        /// 原子性：全部查找/判据/删除/落盘在同一写口 delegate（ApplyLocalLibraryChange 客机放行）内；
        /// fail-safe：A 不在 / 内容除 id 外不一致 ⇒ 跳过不改；本地已有 B ⇒ 只删 A；零新增 catch（写口自带既有 try）。
        /// </summary>
        private static void ReconcileLocalLibraryAfterAccepted(string originalId, string acceptedId, SkillDefV3 submittedDef)
        {
            string pendingId = submittedDef != null ? submittedDef.SkillId : null;
            if (!SubmitReconcileRules.ShouldAttempt(originalId, acceptedId, submittedDef != null, pendingId)) return;
            bool reconciled = false;
            SkillRegistryWriteService.ApplyLocalLibraryChange(SubmitReconcileRules.ActionZh, delegate
            {
                SkillDefV3 old = SkillForgeLibraryStore.Find(originalId);
                SkillDefV3 existingNew = SkillForgeLibraryStore.Find(acceptedId);
                bool contentMatches = SubmitReconcileRules.ContentMatchesIgnoringSkillId(old, submittedDef);
                SubmitReconcileAction action = SubmitReconcileRules.Decide(originalId, acceptedId,
                    submittedDef != null, pendingId, old != null, existingNew != null, contentMatches);
                if (action == SubmitReconcileAction.Skip) return;
                SkillForgeLibraryStore.Delete(originalId);
                if (action == SubmitReconcileAction.RenameOldToAccepted)
                {
                    SkillForgeLibraryStore.Save(submittedDef);
                }
                reconciled = true;
            }, true);
            if (reconciled)
            {
                LogInfo("[Registry] 投稿受理后对账本地库 id（" + (originalId ?? "") + " -> " + (acceptedId ?? "") + "）");
            }
        }

        private static void HandleSubmitRejected(ZPackage pkg)
        {
            string skillId = pkg.ReadString();
            string code = pkg.ReadString();
            string reason = pkg.ReadString();
            // B5（P7 §7.5.7）：世界库撞名（别人的带 owner 定义）⇒ 自动重抽短码重发，次数受 MaxShortCodeRetries 约束。
            if (string.Equals(code, WorldLibraryCollisionRules.CodeSkillIdTaken, StringComparison.Ordinal)
                && s_lastSubmitDef != null
                && s_submitCollisionRetries < SkillForgeCopyAsCustom.MaxShortCodeRetries)
            {
                string newId;
                if (WorldLibraryCollisionRules.TryReplaceShortCode(s_lastSubmitDef.SkillId, SkillForgeCopyAsCustom.NextShortCode(), out newId))
                {
                    s_lastSubmitDef.SkillId = newId;
                    s_submitCollisionRetries++;
                    long serverPeerId;
                    if (TryGetSubmitServerPeer(out serverPeerId) && TryResendSubmitDefinition(s_lastSubmitDef, serverPeerId))
                    {
                        LogInfo("[Registry] 技能 id 撞名重抽短码重发：" + newId);
                        return;
                    }
                }
            }
            LogWarning("[Registry] 投稿被服务器拒绝：" + (skillId ?? "") + "（" + (code ?? "") + "）" + (reason ?? ""));
            DouluoPlugin.ShowMsg("技能「" + (skillId ?? "") + "」投稿被拒绝：" + (reason ?? ""));
        }

        private static bool TryGetSubmitServerPeer(out long serverPeerId)
        {
            serverPeerId = 0L;
            if (ZNet.instance == null || ZRoutedRpc.instance == null) return false;
            if (ZNet.instance.IsServer()) return false;
            var serverPeer = ZNet.instance.GetServerPeer();
            if (serverPeer == null) return false;
            serverPeerId = serverPeer.m_uid;
            return serverPeerId != 0L;
        }

        private static bool TryResendSubmitDefinition(SkillDefV3 def, long serverPeerId)
        {
            if (def == null || serverPeerId == 0L) return false;
            string json = SkillDefV3Json.Serialize(def);
            SkillDefV3 probe;
            string error;
            if (!SkillRegistrySubmitRules.TryValidatePayload(json, out probe, out error))
            {
                LogWarning("[Registry] 撞名重发载荷自检失败：" + (error ?? ""));
                return false;
            }
            var pkg = new ZPackage();
            pkg.Write(SkillRegistrySubmitRules.KindSubmitRequest);
            pkg.Write(json);
            ZRoutedRpc.instance.InvokeRoutedRPC(serverPeerId, RpcSubmitName, pkg);
            return true;
        }

        private static void HandleManifestRequest(long sender, ZPackage pkg)
        {
            if (ZNet.instance == null || !ZNet.instance.IsServer()) return;   // 客机收到同侪请求：不接管
            int clientDefVersion = pkg.ReadInt();
            string clientAggregate = pkg.ReadString();

            float now = Time.time;
            float last;
            if (s_peerReplyAt.TryGetValue(sender, out last) && now - last < MinPeerReplyIntervalSeconds) return; // 限速
            s_peerReplyAt[sender] = now;

            var manifest = s_server != null ? s_server.Manifest : null;
            var reply = new ZPackage();
            reply.Write(KindManifestReply);
            reply.Write(manifest != null ? manifest.DefVersion : 0);
            reply.Write(SkillRegistryManifestCodec.SerializeText(manifest));

            if (s_peerLogged.Add(sender))
            {
                LogInfo("[Registry] 收到定义清单请求 peer=" + sender
                        + " 客户端 def_version=" + clientDefVersion.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + " 聚合=" + Short(clientAggregate));
            }
            ZRoutedRpc.instance.InvokeRoutedRPC(sender, RpcManifestName, reply);
        }

        private static void HandleManifestReply(ZPackage pkg)
        {
            if (s_session == null) return; // 客机尚未起始同步（或已退出世界）：忽略迟到回包
            int defVersion = pkg.ReadInt();
            string text = pkg.ReadString();

            SkillRegistryManifest manifest;
            string error;
            if (!SkillRegistryManifestCodec.TryParseText(text, out manifest, out error))
            {
                // 对端清单不合规：按传输失败计入重试（不把坏清单当权威）
                s_session.OnTransportFailure(Time.time);
                s_statusZh = "清单解析失败：" + (error ?? "");
                LogWarning("[Registry] " + s_statusZh);
                return;
            }
            if (manifest.DefVersion != defVersion)
            {
                LogWarning("[Registry] 清单 def_version 与包首不一致（" + manifest.DefVersion.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + " / " + defVersion.ToString(System.Globalization.CultureInfo.InvariantCulture) + "），以清单内容为准");
            }

            s_session.OnManifestReply(manifest, Time.time);
            RebuildClientSnapshot();
            if (s_session.VersionRegression && s_session.ServerDefVersion < s_session.ClientDefVersion)
            {
                LogWarning("[Registry] 服务器 def_version=" + s_session.ServerDefVersion.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + " 低于本地已知 " + s_session.ClientDefVersion.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "（注册表被回退/世界换存档？照常采用服务器内容）");
            }
            s_statusZh = "清单到达 def_version=" + s_session.ServerDefVersion.ToString(System.Globalization.CultureInfo.InvariantCulture)
                         + " 聚合=" + Short(s_session.ServerAggregateHash)
                         + " 需拉取=" + s_session.PendingCount.ToString(System.Globalization.CultureInfo.InvariantCulture);
            LogInfo("[Registry] " + s_statusZh);
        }

        private static void HandleDefinitionRequest(long sender, ZPackage pkg)
        {
            if (ZNet.instance == null || !ZNet.instance.IsServer()) return;
            string skillId = pkg.ReadString();
            int chunkIndex = pkg.ReadInt();

            // 服务端每 peer 限速（与清单请求共用同一份预算，防手改客户端刷定义请求）
            float now = Time.time;
            float last;
            if (s_peerReplyAt.TryGetValue(sender, out last) && now - last < MinPeerReplyIntervalSeconds) return;
            s_peerReplyAt[sender] = now;

            SkillDefV3 def = null;
            if (s_server != null)
            {
                for (int i = 0; i < s_server.Definitions.Count; i++)
                {
                    var d = s_server.Definitions[i];
                    if (d != null && string.Equals(d.SkillId, skillId, StringComparison.Ordinal)) { def = d; break; }
                }
            }

            var reply = new ZPackage();
            if (def == null)
            {
                reply.Write(KindDefinitionMissing);
                reply.Write(skillId ?? "");
                ZRoutedRpc.instance.InvokeRoutedRPC(sender, RpcDefinitionName, reply);
                return;
            }

            byte[] payload;
            string hash;
            if (!TrySerializeDefinition(def, out payload, out hash))
            {
                reply.Write(KindDefinitionMissing);
                reply.Write(skillId ?? "");
                ZRoutedRpc.instance.InvokeRoutedRPC(sender, RpcDefinitionName, reply);
                return;
            }

            var chunks = SkillRegistryChunker.Split(payload, SkillRegistryLimits.MaxChunkBytes);
            if (chunkIndex < 0 || chunkIndex >= chunks.Count)
            {
                reply.Write(KindDefinitionMissing);
                reply.Write(skillId ?? "");
                ZRoutedRpc.instance.InvokeRoutedRPC(sender, RpcDefinitionName, reply);
                return;
            }

            reply.Write(KindDefinitionReply);
            reply.Write(skillId ?? "");
            reply.Write(hash);
            reply.Write(chunkIndex);
            reply.Write(chunks.Count);
            reply.Write(chunks[chunkIndex]);
            ZRoutedRpc.instance.InvokeRoutedRPC(sender, RpcDefinitionName, reply);
        }

        private static void HandleDefinitionReply(ZPackage pkg)
        {
            if (s_session == null) return;
            string skillId = pkg.ReadString();
            string defHash = pkg.ReadString();
            int chunkIndex = pkg.ReadInt();
            int chunkCount = pkg.ReadInt();
            byte[] chunk = pkg.ReadByteArray();

            if (chunk != null && chunk.Length > SkillRegistryLimits.MaxChunkBytes)
            {
                LogWarning("[Registry] 收到超限分块（" + chunk.Length.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "B > " + SkillRegistryLimits.MaxChunkBytes.ToString(System.Globalization.CultureInfo.InvariantCulture) + "B），丢弃：" + skillId);
                return;
            }

            byte[] payload;
            if (!s_session.OnChunkReply(skillId, chunkIndex, chunkCount, chunk, Time.time, out payload))
            {
                return; // 还没收齐 / 乱序丢包（超时重发兜底）
            }

            if (payload.Length > SkillRegistryLimits.MaxDefinitionBytes)
            {
                s_session.OnItemResult(skillId, false, Time.time);
                LogWarning("[Registry] 定义超上限（" + payload.Length.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "B > " + SkillRegistryLimits.MaxDefinitionBytes.ToString(System.Globalization.CultureInfo.InvariantCulture) + "B），已跳过：" + skillId);
                return;
            }

            string actual = SkillRegistryHash.ComputePayloadHash(payload);
            if (!string.Equals(actual, defHash, StringComparison.OrdinalIgnoreCase))
            {
                s_session.OnItemResult(skillId, false, Time.time);
                LogWarning("[Registry] 定义哈希校验失败，已跳过：" + skillId + "（清单 " + Short(defHash) + " / 实收 " + Short(actual) + "）");
                return;
            }

            SkillDefV3 def;
            string error;
            if (!SkillDefV3Json.TryDeserialize(Encoding.UTF8.GetString(payload), out def, out error) || def == null)
            {
                s_session.OnItemResult(skillId, false, Time.time);
                LogWarning("[Registry] 定义解析失败，已跳过：" + skillId + "（" + (error ?? "") + "）");
                return;
            }
            if (!string.Equals(def.SkillId, skillId, StringComparison.Ordinal))
            {
                s_session.OnItemResult(skillId, false, Time.time);
                LogWarning("[Registry] 定义 id 与请求不符，已跳过：" + skillId + " → " + (def.SkillId ?? ""));
                return;
            }

            s_receivedDefs[skillId] = def;
            s_session.OnItemResult(skillId, true, Time.time);
        }

        private static void HandleDefinitionMissing(ZPackage pkg)
        {
            if (s_session == null) return;
            string skillId = pkg.ReadString();
            s_session.OnItemResult(skillId, false, Time.time);
            LogWarning("[Registry] 服务器缺此定义（或已 disabled 之外的原因未收录），已跳过：" + skillId);
        }

        /// <summary>规范化 JSON 载荷 + 逐定义哈希（服务器端唯一出口，与客户端校验同源）。</summary>
        private static bool TrySerializeDefinition(SkillDefV3 def, out byte[] payload, out string hash)
        {
            payload = null;
            hash = "";
            string json;
            try
            {
                json = SkillDefV3Json.Serialize(def);
            }
            catch (ArgumentException e)
            {
                LogWarning("[Registry] 定义无法序列化（NaN/Inf？），跳过：" + (def != null ? def.SkillId : "?") + " " + e.Message);
                return false;
            }
            payload = Encoding.UTF8.GetBytes(json);
            hash = SkillRegistryHash.ComputePayloadHash(payload);
            return true;
        }

        // ============================================================================================
        // 服务器侧：房主事后下架（v3.2 第 6 步）
        // ============================================================================================

        /// <summary>
        /// v3.2 第 6 步：房主事后下架（治理面板「移除」入口）——服务器删注册表条目 + def_version++ →
        /// 全端周期重拉时消失；同时删本地定义库并重载消费面（房主自己的抽签池/执行计划立即生效，
        /// 否则房主快照以注册表为准但本地库仍残留可施放定义）。被下架技能已学玩家：施放时快照门禁拒绝
        /// （SkillCastFailure.RegistryMissing），定义缺失审计走 12b2 既有占位链。
        /// 全程有 DdGovernanceAudit 审计（R2：与写门 TryWriteDefinition 同口径——操作人/目标 skill_id/结果机读码）。
        /// 返回 false = 服务器状态不可用/条目不存在（内存态未变）。
        /// </summary>
        public static bool CommitServerRemove(string skillId, out string reasonZh)
        {
            reasonZh = "";
            try
            {
                if (ZNet.instance == null || !ZNet.instance.IsServer())
                {
                    reasonZh = "只有房主可以移除服务器定义";
                    DdGovernanceAudit.Log("remove_rejected", "-", skillId ?? "-", skillId ?? "-", "rejected", reasonZh);
                    return false;
                }
                if (s_server == null)
                {
                    reasonZh = "服务器注册表不可用";
                    DdGovernanceAudit.Log("remove_rejected", "-", skillId ?? "-", skillId ?? "-", "rejected", reasonZh);
                    return false;
                }
                var status = SkillRegistryWriteRules.TryRemove(s_server.Definitions, skillId, ref s_server.DefVersion);
                if (status != SkillRegistryRemoveStatus.Removed)
                {
                    reasonZh = status == SkillRegistryRemoveStatus.NotFound ? "注册表中没有该定义" : "skill_id 非法";
                    DdGovernanceAudit.Log("remove_rejected", "-", skillId ?? "-", skillId ?? "-", status.ToString(), reasonZh);
                    return false;
                }
                s_server.Manifest = SkillRegistryManifestRules.Build(s_server.Definitions, s_server.DefVersion);
                RebuildServerSnapshot();
                string path = s_server.Path;
                if (!string.IsNullOrEmpty(path))
                {
                    SkillForgeLibraryFile.AtomicWrite(
                        path,
                        SkillRegistryDocumentCodec.Serialize(s_server.DefVersion, s_server.Definitions),
                        s_utf8NoBom);
                }
                s_statusZh = "服务器注册表已下架「" + (skillId ?? "") + "」 def_version="
                             + s_server.DefVersion.ToString(System.Globalization.CultureInfo.InvariantCulture);
                LogInfo("[Registry] " + s_statusZh);
                DdGovernanceAudit.Log("remove_accepted", "-", skillId ?? "-", skillId ?? "-",
                    SkillRegistryRemoveStatus.Removed.ToString(),
                    "def_version=" + s_server.DefVersion.ToString(System.Globalization.CultureInfo.InvariantCulture));

                // 本地定义库同步删除 + 重载消费面（房主立即生效；客机经周期重拉）——与写服务同一收口函数，
                // 消「Delete/Reload/ReloadCustomDefinitions 三连」各写一份；失败不回滚注册表（重启后仍收敛）
                SkillRegistryWriteService.ApplyLocalLibraryChange("下架后本地定义库清理", () => SkillForgeLibraryStore.Delete(skillId));
                return true;
            }
            catch (Exception e)
            {
                reasonZh = "下架失败：" + e.Message;
                DdGovernanceAudit.Log("remove_failed", "-", skillId ?? "-", skillId ?? "-", "failed", reasonZh);
                LogWarning("[Registry] 服务器定义下架失败（内存态保持）：" + e.Message);
                return false;
            }
        }

        // ============================================================================================
        // 路径 / 客户端戳 / 退出世界重置
        // ============================================================================================

        /// <summary>
        /// 世界存档侧注册表路径：`&lt;Utils.GetSaveDataPath(Local)&gt;/worlds_local/&lt;世界名&gt;/DouluoDalu/custom_skills.json`。
        /// 取证：<c>SaveSystem.GetWorldsSaveRootPath(FileSource.Local)</c> = GetSaveDataPath + "/worlds_local"；
        /// <c>World.GetSaveDirectory(FileSource, string)</c> = 该根 + "/" + 世界名 + "/"（1.0.21 起每世界一目录）。
        /// 云存档世界 GetSaveDataPath 返回空串 → 原版会拼出根相对的 "/worlds_local/…"，故这里显式判空 + 判绝对路径后放弃（回落本地库）。
        /// </summary>
        public static string ResolveWorldRegistryPath()
        {
            string saveRoot = null;
            try
            {
                saveRoot = Utils.GetSaveDataPath(FileHelpers.FileSource.Local);
            }
            catch (Exception e)
            {
                LogWarning("[Registry] 读取存档根路径失败：" + e.Message);
                return null;
            }
            if (string.IsNullOrEmpty(saveRoot)) return null;

            string worldName = ZNet.instance != null ? ZNet.instance.GetWorldName() : null;
            if (string.IsNullOrEmpty(worldName)) return null;

            string dir = World.GetSaveDirectory(FileHelpers.FileSource.Local, worldName);
            return SkillRegistryPaths.ResolveRegistryPath(dir);
        }

        private static void ReadClientStamp(out int defVersion)
        {
            defVersion = 0;
            string path = ClientStampPath();
            if (string.IsNullOrEmpty(path)) return;
            try
            {
                if (!File.Exists(path)) return;
                var r = new MiniJsonReader(File.ReadAllText(path, s_utf8NoBom));
                Dictionary<string, string> map;
                if (!r.ReadDictString(out map) || map == null) return;
                string raw;
                if (map.TryGetValue("def_version", out raw))
                {
                    int parsed;
                    if (int.TryParse(raw, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out parsed) && parsed > 0)
                    {
                        defVersion = parsed;
                    }
                }
            }
            catch (Exception e)
            {
                LogWarning("[Registry] 读取同步戳失败（按首同步处理）：" + e.Message);
            }
        }

        private static void WriteClientStamp(int defVersion, string aggregateHash)
        {
            string path = ClientStampPath();
            if (string.IsNullOrEmpty(path)) return;
            try
            {
                var sb = new StringBuilder(160);
                sb.Append("{\"aggregate_hash\":").Append(MiniJson.Str(aggregateHash ?? ""));
                sb.Append(",\"def_version\":").Append(MiniJson.Str(
                    Math.Max(0, defVersion).ToString(System.Globalization.CultureInfo.InvariantCulture)));
                sb.Append('}');
                SkillForgeLibraryFile.AtomicWrite(path, sb.ToString(), s_utf8NoBom);
            }
            catch (Exception e)
            {
                LogWarning("[Registry] 写同步戳失败：" + e.Message);
            }
        }

        private static string ClientStampPath()
        {
            string libraryPath = SkillForgeLibraryStore.ConfigFilePath;
            if (string.IsNullOrEmpty(libraryPath)) return null;
            string dir = Path.GetDirectoryName(libraryPath);
            return string.IsNullOrEmpty(dir) ? null : Path.Combine(dir, ClientStampFileName);
        }

        /// <summary>退出世界/断线：清注册表与同步状态（下次进世界重新建册/重新协商）。</summary>
        public static void ResetOnExitWorld()
        {
            s_server = null;
            s_session = null;
            s_localManifest = null;
            s_receivedDefs.Clear();
            s_peerReplyAt.Clear();
            s_peerLogged.Clear();
            s_submitWindows.Clear();
            s_lastSubmitDef = null;
            s_submitCollisionRetries = 0;
            s_submitOriginalId = null;
            s_playableSnapshot = null;
            s_serverSnapshot = null;
            s_clientCache = SkillRegistryClientCache.Empty;
            s_clientApplied = false;
            s_clientFailureLogged = false;
            s_completedAt = -1f;
            s_failedAt = -1f;
            s_statusZh = "未开始";
        }

        /// <summary>损坏备份（<c>.bak</c>）：解析失败时保留原始字节供人工修复。</summary>
        private static void TryCorruptBackup(string path)
        {
            TryCopyBackup(path, SkillRegistryPaths.ResolveRegistryBackupPath(path));
        }

        private static void TryCopyBackup(string path, string backupPath)
        {
            try
            {
                if (!string.IsNullOrEmpty(backupPath)) File.Copy(path, backupPath, true);
            }
            catch (Exception e)
            {
                LogWarning("[Registry] 备份失败（继续）：" + e.Message);
            }
        }

        private static string Short(string hash)
        {
            if (string.IsNullOrEmpty(hash)) return "(空)";
            return hash.Length > 8 ? hash.Substring(0, 8) : hash;
        }

        private static void LogInfo(string message)
        {
            if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogInfo(message);
        }

        private static void LogWarning(string message)
        {
            if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning(message);
        }
    }
}
