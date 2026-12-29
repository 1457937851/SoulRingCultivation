using System.Collections.Generic;
using System.IO;
using System.Text;

namespace DouluoDalu
{
    // ============================================================================================
    // 全面工坊化 · 波 0 · S1a：内置技能库文件（`Data/` 下的随包只读资产）的**只读**载入面。
    // 纯核心层（零 Unity / BepInEx / Harmony / Valheim 引用），离线 xUnit 直接断言（用例 A1–A5）。
    //
    // 四条硬边界（规格 full-forge-wave0-spec.md §3.1 / §6.3 / §9.2 L5）：
    //   ① 只读：本类**不写盘**（不调用任何写/复制/删除 IO API），解析失败绝不往安装目录落备份文件
    //      （用户库是可写库、有 `.bak` 自愈策略；内置库是随包只读资产，抄那套会把安装目录写脏）；
    //   ② 零异常捕获：硬 IO 异常向上冒泡，交宿主 `SkillSystem.LoadCustomDefinitions` 既有 try 全清场（F8 语义），
    //      本类不新增任何 catch、也不把异常翻译成「空库成功」；
    //   ③ 格式与用户库**同一份**：解析/序列化全部转发 `SkillForgeLibraryCodec`（唯一真源，本类不复制任何
    //      接受/拒绝判据），新增语义只有「文件级三态状态机」：Loaded / Missing / Invalid；
    //   ④ 文件名不硬编码：清单唯一真源 = `CoreTableCatalog.BuiltinLibraryFiles`（源码锁 L1 要求
    //      内置库文件名字面量全 `src/` 恰 1 处，就在那张清单里）。
    //
    // 为什么文件级三态而不是 bool：内置库是**单文件全量解析**（TryParse 要么全成要么失败，不存在「半套」），
    // 所以「缺失」与「损坏」都必须原子降级为空库、且能分别告警——Missing 属打包事故（Gate e 必含清单可拦），
    // Invalid 属资产损坏/跨版本手改，两者排查动作不同，混成一个 false 会让宿主日志说不清。
    // ============================================================================================

    /// <summary>内置技能库的**文件级**载入状态（不是单条定义级；逐条 lint 归宿主的 `SkillBaselineLibrary`）。</summary>
    public enum SkillBaselineLoadStatus
    {
        /// <summary>
        /// 文件存在且整份解析成功（**空库也算成功**：如 `{"skills":[],"version":2}` 是合法空库占位，
        /// 与「文件缺失」必须区分——前者是设计态，后者是打包事故）。
        /// </summary>
        Loaded = 0,

        /// <summary>文件不存在（或路径为空）⇒ 空库，宿主据此告警。属打包事故：`dev/check.ps1` Gate e 的必含清单可拦。</summary>
        Missing = 1,

        /// <summary>文件存在但整份解析失败（JSON 坏、或版本字段高于当前支持版本）⇒ 原子降级为空库，不写 `.bak`。</summary>
        Invalid = 2
    }

    /// <summary>
    /// 内置库载入结果。<see cref="Defs"/> 恒非 null：失败时为空表，调用方无需判空即可继续走
    /// 「纯 CSV + 用户库照常」的降级路径（规格 §6.3 的原子性判据）。
    /// </summary>
    public readonly struct SkillBaselineLoadResult
    {
        public SkillBaselineLoadResult(
            SkillBaselineLoadStatus status,
            IReadOnlyList<SkillDefV3> defs,
            int version,
            string path,
            string error)
        {
            Status = status;
            Defs = defs ?? new List<SkillDefV3>();
            Version = version;
            Path = path ?? "";
            Error = error ?? "";
        }

        /// <summary>三态之一；<see cref="SkillBaselineLoadStatus.Loaded"/> 之外一律视为「降级为空库」。</summary>
        public SkillBaselineLoadStatus Status { get; }

        /// <summary>解析出的定义（恒非 null；Missing/Invalid 时为空表）。空库下恒为 0 条。</summary>
        public IReadOnlyList<SkillDefV3> Defs { get; }

        /// <summary>文件里声明的库版本（仅 Loaded 时有效，取不到时为 0）；高于 <see cref="SkillBaselineFile.CurrentVersion"/> 的会被拒收。</summary>
        public int Version { get; }

        /// <summary>本次读的文件路径（诊断用；路径为空时是空串）。</summary>
        public string Path { get; }

        /// <summary>失败原因（人类可读）；Loaded 时是空串。</summary>
        public string Error { get; }

        /// <summary>是否整份载入成功（空库也算 true）。</summary>
        public bool Ok { get { return Status == SkillBaselineLoadStatus.Loaded; } }
    }

    /// <summary>
    /// 内置技能库文件（`Data/` 下的随包只读资产）的只读编解码 + 载入。作者面不可写、不进 config、无 Reload。
    /// 随包内容 = **v4 五层模型库**（1082 条，version=2，经 `ForgeToV3Adapter` 重组回 v3 定义）；
    /// 文件名唯一真源 = `CoreTableCatalog.BuiltinLibraryFiles`（L1 源锁：本类不得出现第二份文件名字面量）。
    /// </summary>
    public static class SkillBaselineFile
    {
        /// <summary>内置库支持的库版本上限，与用户库同源（`SkillForgeLibraryCodec.CurrentVersion`，当前 = 2）。</summary>
        public const int CurrentVersion = SkillForgeLibraryCodec.CurrentVersion;

        // 内置资产是仓库内 UTF-8 无 BOM 单行 JSON（与用户库同一编码口径）；只读，故不保留写侧编码。
        private static readonly Encoding Utf8NoBom = new UTF8Encoding(false);

        /// <summary>
        /// 反序列化内置库 JSON。**准入判据 100% 转发** `SkillForgeLibraryCodec.TryParse`：
        /// 空库合法（defs = 空表、返回 true）；`version` 高于 <see cref="CurrentVersion"/> 返回 false，
        /// 错误文案由 codec 给出并含具体版本号（如「定义库版本 3 高于当前支持版本 2」）。
        /// 未知顶层键前向兼容跳过——与用户库同一份方言，禁止在此另立判据。
        /// <para>
        /// 片 4a-2（A1）：**内置/用户双轨**的唯一切换点 —— 声明版本 ≥ 2 的内置库是五层模型（v4）库，
        /// 先经 <see cref="ForgeToV3Adapter"/> 重组成 v3 定义再交给同一套运行时（用户库/注册表仍走 codec 的 v3 读侧）。
        /// 分支依据是**顶层 version**（不是逐定义猜测）：version=1 的老内置库仍走 codec，零行为变化。
        /// </para>
        /// <para>
        /// D3 口径（片 4b 登记）：**文件版本号 ≠ 形状版本号**。写侧 `Serialize` 恒写 version=2，但内容是 v3 形状
        /// （用户库/注册表仍是 v3 方言）；在 CurrentVersion=2 下这份「v3 形状 + version=2」对本边界**不是**合法内置库
        /// （适配器要求五层模型，否则报「不是五层模型库」）；两方言互不吃——版本号只是**分流键**，形状才决定
        /// 能不能进某一侧的解析器（反向断言钉在 `Builtin_RoundTrip_Stable`）。
        /// </para>
        /// </summary>
        public static bool TryParse(string json, out List<SkillDefV3> defs, out string error)
        {
            int declared = ReadDeclaredVersion(json);
            if (declared >= ForgeToV3Adapter.SourceLibraryVersion)
            {
                // 版本门仍在本边界（适配器只做形状变换）：高于 CurrentVersion 一律拒收，
                // 文案与 codec 同口径（「定义库版本 N 高于当前支持版本 M」）。
                if (declared > CurrentVersion)
                {
                    defs = null;
                    error = "定义库版本 " + declared.ToString(System.Globalization.CultureInfo.InvariantCulture)
                            + " 高于当前支持版本 " + CurrentVersion.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    return false;
                }
                return ForgeToV3Adapter.TryAdaptLibrary(json, out defs, out error);
            }
            return SkillForgeLibraryCodec.TryParse(json, out defs, out error);
        }

        /// <summary>
        /// 序列化内置库定义（`{"skills":[...],"version":2}`，UTF-8 无 BOM、单行、键序固定）。
        /// 与用户库**逐字节同源**：直接转发 `SkillForgeLibraryCodec.Serialize`，绝不另写一份格式化。
        /// defs 为 null 时按 codec 既有契约抛 <see cref="System.ArgumentNullException"/>（调用方 bug，不静默成空库）。
        /// </summary>
        public static string Serialize(IReadOnlyList<SkillDefV3> defs)
        {
            return SkillForgeLibraryCodec.Serialize(defs);
        }

        /// <summary>
        /// 读取并解析内置库文件（**唯一读入口**，本类不提供写入口）：
        /// <list type="bullet">
        /// <item>路径为空 / 文件不存在 ⇒ <see cref="SkillBaselineLoadStatus.Missing"/> + 空库（不抛、不写盘）；</item>
        /// <item>文件存在但解析失败 ⇒ <see cref="SkillBaselineLoadStatus.Invalid"/> + 空库 + 原因（**不写 `.bak`**）；</item>
        /// <item>整份成功（含空占位）⇒ <see cref="SkillBaselineLoadStatus.Loaded"/> + 定义表 + 声明版本。</item>
        /// </list>
        /// 权限/占用等硬 IO 异常**不 catch**，向上冒泡到宿主既有 try（规格 §6.3：零新增 catch）。
        /// </summary>
        public static SkillBaselineLoadResult Load(string path)
        {
            if (string.IsNullOrEmpty(path))
                return new SkillBaselineLoadResult(SkillBaselineLoadStatus.Missing, null, 0, "", "内置技能库路径为空（DataPaths 未解析出目录）");

            if (!File.Exists(path))
                return new SkillBaselineLoadResult(SkillBaselineLoadStatus.Missing, null, 0, path, "内置技能库文件缺失：" + path);

            // 硬 IO 异常（权限/占用/IO 错）在此冒泡，本类不兜（规格 §6.3）。
            string json = File.ReadAllText(path, Utf8NoBom);

            List<SkillDefV3> defs;
            string error;
            if (!TryParse(json, out defs, out error))
                return new SkillBaselineLoadResult(SkillBaselineLoadStatus.Invalid, null, 0, path, error ?? "");

            return new SkillBaselineLoadResult(SkillBaselineLoadStatus.Loaded, defs, ReadDeclaredVersion(json), path, "");
        }

        /// <summary>
        /// 只读诊断用的「声明版本」读取：顶层 `version` 键（缺键 = 0）。**不是第二套准入判据**——
        /// 能否接受完全由 <see cref="SkillForgeLibraryCodec.TryParse"/> 决定（含版本上限拒收）；
        /// 本函数只在整份解析已成功后取一个数字给日志与门禁用例（A1）用，复用同一 JSON 读取器避免方言漂移，
        /// 且任何异常输入都退化成 0 而不改变 Load 的结论。
        /// </summary>
        private static int ReadDeclaredVersion(string json)
        {
            var r = new MiniJsonReader(json);
            r.SkipWs();
            if (!r.Expect('{')) return 0;

            int version = 0;
            bool first = true;
            while (true)
            {
                r.SkipWs();
                if (r.Peek('}')) return version;
                if (!first && !r.Expect(',')) return 0;
                first = false;

                string key;
                if (!r.ReadString(out key)) return 0;
                if (!r.Expect(':')) return 0;

                if (key == "version")
                {
                    if (!r.ReadInt(out version)) return 0;
                }
                else if (!r.SkipValue())
                {
                    return 0;
                }
            }
        }
    }
}
