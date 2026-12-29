using System;

namespace DouluoDalu
{
    // ============================================================================================
    // B2（2026-12-18，mp-world-store spec §2.3 / §2.4 / §2.6）：世界档案宿主层可提纯规则。
    // 零 Unity / BepInEx / IO 依赖（Core 工程禁引原版程序集）⇒ 离线 xUnit 直测。
    // 宿主 src/WorldProfileStore.cs 只做 IO 与生命周期；以下判据/常量全部单源在此：
    //   · 节流落盘间隔 FlushIntervalSeconds = 5（spec §2.6：常量入 Core 便于测试，不新增 cfg 键）；
    //   · 损坏（P12-a）决策：解析失败 ⇒ 复制 .bak + 全体只读，**禁按空档跑**；
    //   · 云端路径 null（P1-a）判据：路径不可用 ⇒ fail-closed 只读，绝不回落角色侧；
    //   · 玩家可见人话与日志/审计 op 名（供 B4 接线与后续本地化引用）。
    // ============================================================================================

    /// <summary>世界档案存储的全局只读原因（P1-a 云端 fail-closed 与 P12-a 损坏只读共用同一开关）。</summary>
    public enum WorldStoreReadOnlyReason
    {
        /// <summary>可读写（服务器进程且路径可用、文件未损坏）。</summary>
        None = 0,
        /// <summary>非服务器进程（客机 / ZNet 未就绪）：本进程不读不写世界文件（不是只读，是不参与存储）。</summary>
        NotServer = 1,
        /// <summary>P1-a：世界存档路径解析为 null（云端独占存档 / 路径异常）⇒ 全体只读，绝不回落角色侧。</summary>
        CloudPathUnavailable = 2,
        /// <summary>P12-a：world_profiles.json 解析失败 ⇒ .bak + 全体只读，禁按空档跑。</summary>
        ProfilesCorrupt = 3,
        /// <summary>P12-a：world_bindings.json 解析失败 ⇒ .bak + 全体只读（归属证明不可信时宁可不给数据）。</summary>
        BindingsCorrupt = 4
    }

    /// <summary>一次世界档案文件读取的分类结果（由宿主前置判给出：File.Exists + TryParse）。</summary>
    public enum WorldFileLoadKind
    {
        /// <summary>文件不存在 ⇒ 全新世界，建空文档（允许，且不立即写盘）。</summary>
        Missing = 0,
        /// <summary>解析成功 ⇒ 用文件内容。</summary>
        Loaded = 1,
        /// <summary>解析失败 ⇒ .bak + 全体只读，禁按空档跑（P12-a）。</summary>
        Corrupt = 2
    }

    /// <summary>读取决策（纯数据；宿主按字段执行）。</summary>
    public struct WorldFileLoadDecision
    {
        /// <summary>建一份空文档（仅 <see cref="WorldFileLoadKind.Missing"/> 为 true）。</summary>
        public bool UseFreshEmpty;
        /// <summary>把损坏原文件复制为 &lt;name&gt;.bak（仅 Corrupt 为 true）。</summary>
        public bool BackupCorrupt;
        /// <summary>全体进只读态（仅 Corrupt 为 true）。</summary>
        public bool EnterReadOnly;
        /// <summary>内存文档保持 null（禁按空档跑；仅 Corrupt 为 true）。</summary>
        public bool KeepDocumentNull;
    }

    public static class WorldProfileStoreRules
    {
        /// <summary>节流落盘间隔（秒）：距上次落盘 ≥ 该值才由 Tick 自动 flush（spec §2.6，不新增 cfg 键）。</summary>
        public const int FlushIntervalSeconds = 5;

        /// <summary>审计 op 名（spec §3.6 建议表）：路径不可用（云端/路径异常）。</summary>
        public const string AuditOpPathUnavailable = "world_path_unavailable";

        /// <summary>审计 op 名（spec §3.6 建议表）：落盘失败（由宿主带 catch 的收口点记）。</summary>
        public const string AuditOpFlushFailed = "world_flush_failed";

        /// <summary>审计 op 名（spec §2.3 专用错误码）：档案/绑定表解析失败进只读。</summary>
        public const string AuditOpCorruptReadOnly = "world_profile_corrupt";

        /// <summary>日志单源（spec §2.4 第 4 条原文口径）。</summary>
        public const string LogPathUnavailable = "path unavailable (cloud save) → fail-closed read-only";

        /// <summary>日志单源：档案解析失败（.bak + 全体只读）。</summary>
        public const string LogProfilesCorrupt = "world_profiles.json parse failed → backup .bak + global read-only (never run empty)";

        /// <summary>日志单源：绑定表解析失败（.bak + 全体只读）。</summary>
        public const string LogBindingsCorrupt = "world_bindings.json parse failed → backup .bak + global read-only";

        /// <summary>玩家可见人话（P1-a 云端只读，spec §2.4 第 3 条原文）。</summary>
        public const string HintCloudReadOnlyZh =
            "当前世界使用云端存档，Mod 无法在世界内保存武魂进度；本次会话的魂数据不会保存，也不会读取你在别的世界的进度。";

        /// <summary>玩家可见人话（P12-a 档案损坏只读，spec §2.3 原文）。</summary>
        public const string HintProfilesCorruptZh = "世界档案损坏，原件已备份为 .bak；请恢复或删除后重启世界";

        /// <summary>玩家可见人话（P12-a 绑定表损坏只读）。</summary>
        public const string HintBindingsCorruptZh = "世界身份绑定表损坏，原件已备份为 .bak；请恢复或删除后重启世界";

        /// <summary>
        /// 读取决策（P12-a 核心：**解析失败绝不返回「建空档」**）。
        /// <list type="bullet">
        /// <item>文件不存在 ⇒ 建空文档（全新世界）；不备份、不进只读。</item>
        /// <item>解析成功 ⇒ 用文件内容；不备份、不进只读。</item>
        /// <item>解析失败 ⇒ .bak + 只读 + 内存文档保持 null（禁按空档跑）。</item>
        /// </list>
        /// </summary>
        public static WorldFileLoadDecision DecideFileLoad(bool fileExists, bool parseOk)
        {
            if (!fileExists)
            {
                return new WorldFileLoadDecision { UseFreshEmpty = true };
            }
            if (parseOk)
            {
                return new WorldFileLoadDecision();
            }
            return new WorldFileLoadDecision
            {
                UseFreshEmpty = false,
                BackupCorrupt = true,
                EnterReadOnly = true,
                KeepDocumentNull = true
            };
        }

        /// <summary>按分类枚举取决策（等价的便捷重载）。</summary>
        public static WorldFileLoadDecision DecideFileLoad(WorldFileLoadKind kind)
        {
            if (kind == WorldFileLoadKind.Missing) return DecideFileLoad(false, false);
            if (kind == WorldFileLoadKind.Loaded) return DecideFileLoad(true, true);
            return DecideFileLoad(true, false);
        }

        /// <summary>
        /// 节流判据：上次落盘时刻为 0（从未落盘）⇒ 允许；≥ <see cref="FlushIntervalSeconds"/> 秒 ⇒ 允许；
        /// 时钟回拨（now &lt; lastFlush）⇒ 宁可多写一次也不无限拖延（返回 true）。
        /// </summary>
        public static bool ShouldFlush(long nowUnix, long lastFlushUnix)
        {
            if (lastFlushUnix <= 0) return true;
            long delta = nowUnix - lastFlushUnix;
            if (delta < 0) return true;
            return delta >= FlushIntervalSeconds;
        }

        /// <summary>带脏标前置判的节流判据：无脏标一律不落盘。</summary>
        public static bool ShouldFlush(bool anyDirty, long nowUnix, long lastFlushUnix)
        {
            if (!anyDirty) return false;
            return ShouldFlush(nowUnix, lastFlushUnix);
        }

        /// <summary>路径可用判据：任一为 null/空 ⇒ 不可用（云端 fail-closed 只读的前置判）。</summary>
        public static bool PathsAvailable(string profilesPath, string bindingsPath)
        {
            return !string.IsNullOrEmpty(profilesPath) && !string.IsNullOrEmpty(bindingsPath);
        }

        /// <summary>按只读原因取玩家可见人话（B4 负责本地化键接线；此处为中文原文单源）。</summary>
        public static string ReadOnlyHintZh(WorldStoreReadOnlyReason reason)
        {
            if (reason == WorldStoreReadOnlyReason.CloudPathUnavailable) return HintCloudReadOnlyZh;
            if (reason == WorldStoreReadOnlyReason.ProfilesCorrupt) return HintProfilesCorruptZh;
            if (reason == WorldStoreReadOnlyReason.BindingsCorrupt) return HintBindingsCorruptZh;
            return "";
        }

        // ---------------- F-4（issue 28 / D35）：玩家可见提示本地化键（中英双语在 Localization.cs） ----------------

        /// <summary>云端只读提示本地化键（spec §2.4 / §5.4）。</summary>
        public const string L10nKeyReadOnly = "world_profile_readonly";

        /// <summary>按只读原因取本地化键（仅云端只读有键；损坏类仍走中文单源常量，无键）。</summary>
        public static string ReadOnlyHintKey(WorldStoreReadOnlyReason reason)
        {
            if (reason == WorldStoreReadOnlyReason.CloudPathUnavailable) return L10nKeyReadOnly;
            return "";
        }

        /// <summary>
        /// 玩家可见人话（本地化）：有键走 <c>L.T(key)</c>（键缺失/表空回落 <see cref="ReadOnlyHintZh"/> 中文单源，禁双份文案漂移）；
        /// 无键（损坏类）直接中文单源。宿主 WorldProfileStore.ReadOnlyHintZh 的唯一消费入口。
        /// </summary>
        public static string ReadOnlyHintLocalized(WorldStoreReadOnlyReason reason)
        {
            string key = ReadOnlyHintKey(reason);
            if (!string.IsNullOrEmpty(key)) return L.TOr(key, ReadOnlyHintZh(reason));
            return ReadOnlyHintZh(reason);
        }
    }
}
