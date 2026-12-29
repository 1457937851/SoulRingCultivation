using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace DouluoDalu
{
    // ============================================================================================
    // B2（2026-12-18，mp-world-store spec §2）：世界档案宿主读写层（服务器进程专用）。
    //   · 落点：<世界存档>/DouluoDalu/world_profiles.json + world_bindings.json（路径单源 WorldProfilePaths）。
    //   · 服务器判据单源：ZNet.instance.IsServer()（单人 / 联机房主 / 专用服都算服务器进程；
    //     禁用「有无本地玩家」当判据——专用服没有本地玩家但它是服务器）。客机不碰世界文件。
    //   · 原子写：复用 SkillForgeLibraryFile.AtomicWrite（不复制第二套实现）。
    //   · 损坏（P12-a）：解析失败 ⇒ 原文件复制 .bak + 全体进只读态，禁按空档跑；
    //     只读态可逆（房主恢复 .bak 或删损坏文件后重启世界即重新开始）；不做自动 .bak 恢复。
    //   · 云端路径 null（P1-a）：fail-closed 只读，绝不回落角色侧（本类零访问角色存档字典）。
    //   · 落盘节流：改内存 + 标脏不立即写；Tick 每帧调，距上次落盘 ≥5s 才写；断线/退世界/
    //     SavePlayerProfile/mutation 成功/OnApplicationQuit 由调用方调 FlushNow 强制落盘。
    //   · 单线程前提（spec §2.6）：ZRoutedRpc 回调在主线程派发 ⇒ 本类所有读写只允许在主线程；
    //     全文零后台任务/线程/异步（源码锁钉死）。
    //   · 零 catch（Gate b 新文件额度 0，spec §2.3）：错误处理全部走「前置判 + fail-closed 状态位」；
    //     磁盘异常向上抛给调用方收口；脏标只在写成功后清 ⇒ 异常后下一次 Tick 会重试，不会丢脏标。
    // ============================================================================================
    public static class WorldProfileStore
    {
        private const string LogPrefix = "[WorldProfile] ";

        private static readonly Encoding s_utf8NoBom = new UTF8Encoding(false);

        // ---- 会话态（进世界 EnsureWorld 重建，退世界 ResetOnExitWorld 清空） ----
        private static bool s_initialized;
        private static bool s_serverProcess;
        private static bool s_readOnly;
        private static WorldStoreReadOnlyReason s_readOnlyReason = WorldStoreReadOnlyReason.None;
        private static string s_statusZh = "未开始";
        private static string s_profilesPath;
        private static string s_bindingsPath;
        private static WorldProfileDocument s_profiles;
        private static WorldBindingsDocument s_bindings;
        private static readonly HashSet<string> s_dirtyKeys = new HashSet<string>(StringComparer.Ordinal);
        private static bool s_bindingsDirty;
        private static long s_lastFlushUnix;

        // ---- 只读诊断面 ----

        public static bool IsInitialized { get { return s_initialized; } }

        /// <summary>本进程是否为服务器进程（单人/联机房主/专用服 = true；客机 = false）。</summary>
        public static bool IsServerProcess { get { return s_serverProcess; } }

        /// <summary>服务器进程是否因 fail-closed 进只读（云端路径 null / 文件损坏）。客机恒 false（不参与存储）。</summary>
        public static bool IsReadOnly { get { return s_readOnly; } }

        /// <summary>只读原因（None/NotServer = 非 fail-closed 只读）。</summary>
        public static WorldStoreReadOnlyReason ReadOnlyReason { get { return s_readOnlyReason; } }

        /// <summary>状态话（日志/诊断/房主提示用）。</summary>
        public static string StatusZh { get { return s_statusZh; } }

        /// <summary>解析出的档案路径（路径不可用/非服务器时为 null）。</summary>
        public static string ProfilesPath { get { return s_profilesPath; } }

        /// <summary>解析出的绑定表路径（路径不可用/非服务器时为 null）。</summary>
        public static string BindingsPath { get { return s_bindingsPath; } }

        /// <summary>内存档案文档（损坏只读时为 null —— 禁按空档跑；非服务器时为 null）。</summary>
        public static WorldProfileDocument Profiles { get { return s_profiles; } }

        /// <summary>内存绑定表文档（绑定表损坏只读时为 null）。</summary>
        public static WorldBindingsDocument Bindings { get { return s_bindings; } }

        /// <summary>服务器进程且路径可用、未进只读、档案文档已就绪 ⇒ 可改内存并标脏。</summary>
        public static bool IsWritable { get { return CanWrite(); } }

        public static bool HasPendingWrites { get { return s_dirtyKeys.Count > 0 || s_bindingsDirty; } }
        public static int DirtyProfileCount { get { return s_dirtyKeys.Count; } }
        public static bool BindingsDirty { get { return s_bindingsDirty; } }
        public static long LastFlushUnix { get { return s_lastFlushUnix; } }

        /// <summary>当前只读原因对应的玩家可见人话（可读写/非服务器为空串；F-4：走本地化键，键缺回落 Core 中文单源）。</summary>
        public static string ReadOnlyHintZh { get { return WorldProfileStoreRules.ReadOnlyHintLocalized(s_readOnlyReason); } }

        /// <summary>宿主默认时钟：UTC Unix 秒（与 AdminAuditLog/DdGovernanceAudit 同口径）。</summary>
        public static long NowUnixSeconds()
        {
            return DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        }

        private static bool CanWrite()
        {
            return s_initialized && s_serverProcess && !s_readOnly && s_profiles != null;
        }

        // ============================================================================================
        // 生命周期：进世界加载 / 退世界清空
        // ============================================================================================

        /// <summary>
        /// 进世界加载（由 B4/B5 在世界入口调一次，时机对齐 SkillRegistrySyncRuntime.EnsureWorldRegistry）。
        /// 非服务器进程直接返回、不解析路径不碰文件；服务器进程解析路径并加载两文件。
        /// 云端路径 null ⇒ fail-closed 只读；任一文件解析失败 ⇒ .bak + 全体只读（P12-a）。
        /// </summary>
        public static void EnsureWorld()
        {
            ResetState();
            s_initialized = true;
            // 服务器进程判据单源：ZNet.instance.IsServer()（单人 / 联机房主 / 专用服都是 true）。
            // 禁用「有无本地玩家」判据——专用服没有本地玩家但它是服务器。
            s_serverProcess = ZNet.instance != null && ZNet.instance.IsServer();
            if (!s_serverProcess)
            {
                s_readOnlyReason = WorldStoreReadOnlyReason.NotServer;
                s_statusZh = "非服务器进程：不读不写世界档案";
                return;
            }

            string dir = ResolveWorldSaveDirectory();
            s_profilesPath = WorldProfilePaths.ResolveProfilesPath(dir);
            s_bindingsPath = WorldProfilePaths.ResolveBindingsPath(dir);
            if (!WorldProfileStoreRules.PathsAvailable(s_profilesPath, s_bindingsPath))
            {
                EnterCloudReadOnly();
                return;
            }

            s_profiles = LoadProfiles(s_profilesPath);
            s_bindings = LoadBindings(s_bindingsPath);
            if (s_readOnly)
            {
                return; // 损坏只读：状态话与提示已由 MarkReadOnly 写好
            }

            s_statusZh = "世界档案已加载 profiles="
                         + (s_profiles != null && s_profiles.Profiles != null ? s_profiles.Profiles.Count : 0).ToString(System.Globalization.CultureInfo.InvariantCulture)
                         + " bindings="
                         + (s_bindings != null && s_bindings.Bindings != null ? s_bindings.Bindings.Count : 0).ToString(System.Globalization.CultureInfo.InvariantCulture);
            LogInfo(LogPrefix + s_statusZh + " profilesPath=" + s_profilesPath);
        }

        /// <summary>退出世界/断线：清空全部会话态（下次进世界重新加载）。</summary>
        public static void ResetOnExitWorld()
        {
            ResetState();
        }

        private static void ResetState()
        {
            s_initialized = false;
            s_serverProcess = false;
            s_readOnly = false;
            s_readOnlyReason = WorldStoreReadOnlyReason.None;
            s_statusZh = "未开始";
            s_profilesPath = null;
            s_bindingsPath = null;
            s_profiles = null;
            s_bindings = null;
            s_dirtyKeys.Clear();
            s_bindingsDirty = false;
            s_lastFlushUnix = 0;
        }

        // ============================================================================================
        // 路径解析与加载（含 P1-a 云端 fail-closed / P12-a 损坏 .bak+只读）
        // ============================================================================================

        /// <summary>
        /// 世界存档目录：<c>&lt;GetSaveDataPath(Local)&gt;/worlds_local/&lt;世界名&gt;/</c>（写法对齐
        /// SkillRegistrySyncRuntime.ResolveWorldRegistryPath；不修改其逻辑，仅复用同一路径取证口径）。
        /// 存档根为空 / 世界名缺失 ⇒ null ⇒ 上层 fail-closed 只读。
        /// </summary>
        private static string ResolveWorldSaveDirectory()
        {
            string saveRoot = Utils.GetSaveDataPath(FileHelpers.FileSource.Local);
            if (string.IsNullOrEmpty(saveRoot)) return null;
            string worldName = ZNet.instance != null ? ZNet.instance.GetWorldName() : null;
            if (string.IsNullOrEmpty(worldName)) return null;
            return World.GetSaveDirectory(FileHelpers.FileSource.Local, worldName);
        }

        private static void EnterCloudReadOnly()
        {
            s_readOnly = true;
            s_readOnlyReason = WorldStoreReadOnlyReason.CloudPathUnavailable;
            s_statusZh = "只读：" + WorldProfileStoreRules.HintCloudReadOnlyZh;
            LogWarning(LogPrefix + WorldProfileStoreRules.LogPathUnavailable);
            AdminAuditLog.Log(WorldProfileStoreRules.AuditOpPathUnavailable, "server", WorldProfilePaths.ProfilesFileName, "-",
                              "readonly", WorldProfileStoreRules.HintCloudReadOnlyZh);
        }

        /// <summary>
        /// 加载 world_profiles.json：不存在 ⇒ 空文档；解析成功 ⇒ 文件内容；解析失败 ⇒ MarkReadOnly + .bak + 返回 null。
        /// 顺序：先置只读状态位、再复制 .bak（即使复制抛异常，状态也已是 fail-closed）。
        /// </summary>
        private static WorldProfileDocument LoadProfiles(string path)
        {
            bool exists = File.Exists(path);
            if (!exists)
            {
                WorldFileLoadDecision fresh = WorldProfileStoreRules.DecideFileLoad(WorldFileLoadKind.Missing);
                return fresh.UseFreshEmpty ? new WorldProfileDocument() : null;
            }
            string json = File.ReadAllText(path, s_utf8NoBom);
            WorldProfileDocument doc;
            string error;
            bool parseOk = WorldProfileDocumentCodec.TryParse(json, out doc, out error);
            WorldFileLoadDecision decision = WorldProfileStoreRules.DecideFileLoad(true, parseOk);
            if (!decision.EnterReadOnly) return doc;
            MarkReadOnly(WorldStoreReadOnlyReason.ProfilesCorrupt, WorldProfilePaths.ProfilesFileName,
                         WorldProfileStoreRules.LogProfilesCorrupt, error);
            if (decision.BackupCorrupt) BackupCorruptFile(path);
            return decision.KeepDocumentNull ? null : doc;
        }

        /// <summary>加载 world_bindings.json（语义与 LoadProfiles 同：损坏 ⇒ .bak + 全体只读，禁按空绑定跑）。</summary>
        private static WorldBindingsDocument LoadBindings(string path)
        {
            bool exists = File.Exists(path);
            if (!exists)
            {
                WorldFileLoadDecision fresh = WorldProfileStoreRules.DecideFileLoad(WorldFileLoadKind.Missing);
                return fresh.UseFreshEmpty ? new WorldBindingsDocument() : null;
            }
            string json = File.ReadAllText(path, s_utf8NoBom);
            WorldBindingsDocument doc;
            string error;
            bool parseOk = WorldProfileDocumentCodec.TryParseBindings(json, out doc, out error);
            WorldFileLoadDecision decision = WorldProfileStoreRules.DecideFileLoad(true, parseOk);
            if (!decision.EnterReadOnly) return doc;
            MarkReadOnly(WorldStoreReadOnlyReason.BindingsCorrupt, WorldProfilePaths.BindingsFileName,
                         WorldProfileStoreRules.LogBindingsCorrupt, error);
            if (decision.BackupCorrupt) BackupCorruptFile(path);
            return decision.KeepDocumentNull ? null : doc;
        }

        private static void MarkReadOnly(WorldStoreReadOnlyReason reason, string targetFileName, string logMessage, string detail)
        {
            s_readOnly = true;
            if (s_readOnlyReason == WorldStoreReadOnlyReason.None || s_readOnlyReason == WorldStoreReadOnlyReason.NotServer)
            {
                s_readOnlyReason = reason;
            }
            s_statusZh = "只读：" + WorldProfileStoreRules.ReadOnlyHintZh(s_readOnlyReason);
            LogWarning(LogPrefix + logMessage + (string.IsNullOrEmpty(detail) ? "" : "：" + detail));
            AdminAuditLog.Log(WorldProfileStoreRules.AuditOpCorruptReadOnly, "server", targetFileName,
                              reason.ToString(), "readonly", detail ?? "");
        }

        /// <summary>损坏抢救：原文件复制为 &lt;name&gt;.bak（保留原始字节供人工修复）；不带自动恢复。</summary>
        private static void BackupCorruptFile(string path)
        {
            string backupPath = WorldProfilePaths.ResolveCorruptBackupPath(path);
            if (string.IsNullOrEmpty(backupPath)) return;
            File.Copy(path, backupPath, true);
        }

        // ============================================================================================
        // 内存文档访问与脏标（按玩家粒度 dirtyKeys；落盘仍整文件重写）
        // ============================================================================================

        public static WorldProfileEntry FindProfile(string key)
        {
            if (s_profiles == null || string.IsNullOrEmpty(key)) return null;
            return s_profiles.Find(key);
        }

        public static WorldBinding FindBinding(string playerId)
        {
            if (s_bindings == null || string.IsNullOrEmpty(playerId)) return null;
            return s_bindings.Find(playerId);
        }

        /// <summary>
        /// 取该 key 的档案；不存在且可写时建一份「初始未觉醒态」空档（D8：纯世界数据从零开始，不播种）并标脏。
        /// <para>只读态（云端/损坏/非服务器）⇒ 直接返回 null，绝不建空档（P12-a 禁按空档跑）。</para>
        /// <para>首次建档必须由调用方紧接着 <see cref="FlushNow"/> 立即落盘（不吃 5s 节流，B4 顺序锁）。</para>
        /// </summary>
        public static WorldProfileEntry GetOrCreateProfile(string key, string token, bool trusted,
                                                           string playerId, string displayName, long nowUnix,
                                                           out bool created)
        {
            created = false;
            if (!CanWrite() || string.IsNullOrEmpty(key)) return null;
            WorldProfileEntry existing = s_profiles.Find(key);
            if (existing != null) return existing;
            WorldProfileEntry entry = WorldProfileDocument.CreateEmptyProfile(key, token, trusted, playerId, displayName, nowUnix);
            s_profiles.Profiles.Add(entry);
            s_profiles.UpdatedUnix = nowUnix;
            s_dirtyKeys.Add(key);
            created = true;
            return entry;
        }

        /// <summary>标该 key 的档案为脏（整文件落盘时一并写）；档案不存在/不可写 ⇒ false。</summary>
        public static bool MarkProfileDirty(string key)
        {
            if (!CanWrite() || string.IsNullOrEmpty(key)) return false;
            if (s_profiles.Find(key) == null) return false;
            s_dirtyKeys.Add(key);
            return true;
        }

        /// <summary>
        /// B8（spec §3.5 / P4-b）：删除指定档案键的档案条目（dd_worldpurge 宿主落点）。
        /// 内存移除 + 记脏键（s_dirtyKeys 兼作「profiles 文件有改动」标志 ⇒ 下次 FlushNow/Tick 整文件重写）；
        /// 不可写 / 文档缺 / 未命中 ⇒ false 且不动文档。零 catch（磁盘异常仍由调用方收口）。
        /// </summary>
        public static bool RemoveProfile(string key)
        {
            if (!CanWrite() || string.IsNullOrEmpty(key)) return false;
            if (s_profiles == null || s_profiles.Profiles == null) return false;
            int idx = -1;
            for (int i = 0; i < s_profiles.Profiles.Count; i++)
            {
                WorldProfileEntry e = s_profiles.Profiles[i];
                if (e != null && string.Equals(e.Key, key, StringComparison.Ordinal)) { idx = i; break; }
            }
            if (idx < 0) return false;
            s_profiles.Profiles.RemoveAt(idx);
            s_dirtyKeys.Add(key);
            return true;
        }

        /// <summary>标绑定表为脏（绑定/冲突/解绑改动后由 B3 调用）；不可写或缺文档 ⇒ false。</summary>
        public static bool MarkBindingsDirty()
        {
            if (!CanWrite() || s_bindings == null) return false;
            s_bindingsDirty = true;
            return true;
        }

        // ============================================================================================
        // 落盘：5s 节流 Tick + 强制 FlushNow
        // ============================================================================================

        /// <summary>
        /// 每帧节流驱动（由 B4 自 CoopSyncManager 的 0.25s/帧驱动同拍调用）：
        /// 有脏标 且 距上次落盘 ≥ <see cref="WorldProfileStoreRules.FlushIntervalSeconds"/> 秒 ⇒ <see cref="FlushNow"/>。
        /// 返回 true = 本次确实落盘。
        /// </summary>
        public static bool Tick(long nowUnix)
        {
            if (!CanWrite() || !HasPendingWrites) return false;
            if (!WorldProfileStoreRules.ShouldFlush(true, nowUnix, s_lastFlushUnix)) return false;
            return FlushNow(nowUnix);
        }

        /// <summary>
        /// 强制落盘（断线/退世界、SavePlayerProfile 时机、任何管理员 mutation 成功后、OnApplicationQuit、
        /// 以及首次建档后立即调）：每个有脏标的文件各自整文件原子重写（AtomicWrite 单源，不在此复制实现）。
        /// <para>返回 true = 至少写了一个文件；false = 不可写（只读/非服务器/损坏）或无脏标。</para>
        /// <para>零 catch：磁盘异常向上抛给调用方收口；脏标只在写成功后清 ⇒ 抛异常后脏标保留，下次重试。</para>
        /// </summary>
        public static bool FlushNow(long nowUnix)
        {
            if (!CanWrite()) return false;
            bool wrote = false;
            if (s_dirtyKeys.Count > 0)
            {
                s_profiles.UpdatedUnix = nowUnix;
                SkillForgeLibraryFile.AtomicWrite(s_profilesPath, WorldProfileDocumentCodec.Serialize(s_profiles), s_utf8NoBom);
                s_dirtyKeys.Clear();
                wrote = true;
            }
            if (s_bindingsDirty && s_bindings != null)
            {
                s_bindings.UpdatedUnix = nowUnix;
                SkillForgeLibraryFile.AtomicWrite(s_bindingsPath, WorldProfileDocumentCodec.SerializeBindings(s_bindings), s_utf8NoBom);
                s_bindingsDirty = false;
                wrote = true;
            }
            if (wrote)
            {
                s_lastFlushUnix = nowUnix;
                s_statusZh = "世界档案已落盘 updated_unix=" + nowUnix.ToString(System.Globalization.CultureInfo.InvariantCulture)
                             + " profiles=" + (s_profiles != null && s_profiles.Profiles != null ? s_profiles.Profiles.Count : 0).ToString(System.Globalization.CultureInfo.InvariantCulture)
                             + " bindings=" + (s_bindings != null && s_bindings.Bindings != null ? s_bindings.Bindings.Count : 0).ToString(System.Globalization.CultureInfo.InvariantCulture);
                LogInfo(LogPrefix + s_statusZh);
            }
            return wrote;
        }

        // ============================================================================================
        // 日志（BepInEx 日志可空守卫，与 SkillRegistrySyncRuntime 同口径）
        // ============================================================================================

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
