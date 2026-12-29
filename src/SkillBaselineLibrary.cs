using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // 全面工坊化 · 波 0 · S1b：内置技能库的**宿主加载面 + 准入面**。
    //
    // 分工（S1a 已交付上半截）：`SkillBaselineFile`（Core）= 只读编解码 + 文件级三态；本类 = 宿主侧
    // 「惰性一次载入 → 逐条 lint 准入 → 库级 lint 准入 → 内存缓存 → 深拷贝发出」，是规格 §6.1 两道 lint 的
    // 唯一执行面，也是 `SkillDefinitionLookup`（S2）/ 治理面板只读段（S4）唯一的数据源。
    //
    // 四条硬边界（规格 full-forge-wave0-spec.md §3.5 / §6.1 / §6.2 / §6.3 / §9.2 L5）：
    //   ① 只读资产：本类没有写入口、没有 Reload、不进 config、不进任何写链（换包即新文件）。缓存条目在
    //      进程内一旦写入不再改动 ⇒ 对外只发深拷贝，防调用方（编辑器/面板/合并层）改坏缓存。
    //   ② 零异常捕获：解析归 `SkillBaselineFile`（自身零 catch），硬 IO 异常从这里直接冒泡到
    //      `SkillSystem.LoadCustomDefinitions` 既有 try ⇒ 走 F8 全清场（与「文件缺失/解析失败」的原子降级
    //      严格分开：后两者绝不连累用户库）。本类不新增任何 catch（Gate b 棘轮零新增）。
    //   ③ 三态各打**一次**诊断：Missing / Invalid 是**错误**（属打包事故或资产损坏，用 LogError，
    //      规格 §6.3 明文），Loaded 是**正常**（空占位也算成功，用 LogInfo；为什么三态都要各打一次而不是
    //      只打坏的：内置库缺失时玩家侧表现为「技能少了一批」，日志必须一眼能定位是「没随包」还是「被拒载」）。
    //      去重靠一次性布尔位 + 文案集合，不靠刷屏。
    //   ④ 缓存语义照 `SkillForgeLibraryStore.EnsureLoaded` 先例（同仓同一口径）：**只有成功才置位**，
    //      失败下次调用重试；空占位 `{"skills":[],"version":1}` 是设计态成功（不是失败）。
    //
    // 为什么逐条 lint 传 requireCustomSkillIdShape=false（规格 §6.1-1 / §9.2 L6）：内置库 id **禁止**用基线形态
    // （D5 裁决：内置 id 若与 CSV 基线撞形会被归一化，从而在降型配对时静默丢技能），所以形态红对内置库永远
    // 不可能命中——该 pass 今日**功能等价 inert**，价值是「1082 条整库迁移时口径已就位」。全 src 该字面量恰好
    // 2 处（另一处 `src/Core/ForgePermission.cs`），由源码锁 G6 锁死：**禁止顺手放宽用户库门禁**（`Build` 侧仍用缺省 true）。
    // ============================================================================================

    /// <summary>
    /// 内置技能库（随包只读资产，文件名唯一真源 = `CoreTableCatalog.BuiltinLibraryFiles`）的宿主加载面。
    /// 随包内容 = v4 五层模型库（1082 条，version=2，经 `ForgeToV3Adapter` 重组回 v3 定义）；本类今日的行为面 =
    /// 「1082 条载入 + 一次 LogInfo」（波 0 空占位期已结束，整库迁移已入库）。准入管线（逐条 lint → 库级 lint →
    /// 拒载/告警）从第一天就按整库口径落地；空库占位仍是合法设计态（Loaded 含空库成功）。
    /// </summary>
    public static class SkillBaselineLibrary
    {
        // 串行域：与 SkillForgeLibraryStore 同型（全局可变静态 + 读写盘），全部入口统一过锁。
        private static readonly object s_lock = new object();
        private static readonly List<SkillDefV3> s_defs = new List<SkillDefV3>();

        // 文案去重（照 SkillSystem.LogCustomDiagnostic：同一条诊断只打一次，不刷屏也不静默消失）。
        private static readonly HashSet<string> s_loggedDiagnostics = new HashSet<string>(StringComparer.Ordinal);

        private static bool s_loaded;
        private static SkillBaselineLoadStatus s_status = SkillBaselineLoadStatus.Missing;
        private static int s_version;
        private static string s_sourcePath = "";
        private static int s_rejected;
        private static int s_yellow;

        // 三态各打一次（④）：失败态不置 s_loaded ⇒ 每次调用都会重试解析，但日志只留第一次的那行。
        private static bool s_loggedMissing;
        private static bool s_loggedInvalid;
        private static bool s_loggedLoaded;

        /// <summary>
        /// 最近一次文件级载入状态（诊断面；首次读会触发惰性载入）。三态语义见 <see cref="SkillBaselineLoadStatus"/>：
        /// <see cref="SkillBaselineLoadStatus.Loaded"/> 含「空占位成功」；Missing/Invalid 均表示本次回落空库。
        /// </summary>
        public static SkillBaselineLoadStatus Status
        {
            get { lock (s_lock) { EnsureLoaded(); return s_status; } }
        }

        /// <summary>文件里声明的库版本（仅 <see cref="SkillBaselineLoadStatus.Loaded"/> 时有效；取不到为 0）。</summary>
        public static int Version
        {
            get { lock (s_lock) { EnsureLoaded(); return s_version; } }
        }

        /// <summary>本次读取的文件路径（诊断面；路径未解析出来时是空串）。</summary>
        public static string SourcePath
        {
            get { lock (s_lock) { EnsureLoaded(); return s_sourcePath; } }
        }

        /// <summary>逐条 lint 被拒载（红）的条数：拒载该条、其余照常（规格 §6.2：禁整批拒载/崩）。</summary>
        public static int RejectedCount
        {
            get { lock (s_lock) { EnsureLoaded(); return s_rejected; } }
        }

        /// <summary>lint 黄计数（逐条黄 + 库级黄）：只记账、不拦入池（与 <c>ApplyLibraryLint</c> 同口径）。</summary>
        public static int YellowCount
        {
            get { lock (s_lock) { EnsureLoaded(); return s_yellow; } }
        }

        /// <summary>
        /// 读取全部内置定义（**深拷贝**，防调用方改动污染缓存）。惰性：首次调用触发一次载入。
        /// 顺序 = 文件内声明顺序（合并层 S2 要保序：内置在前、用户库同名原位替换）。
        /// 文件缺失/解析失败 ⇒ 返回空表（**不抛**、不连累用户库）；硬 IO 异常冒泡（见本类头注释 ②）。
        /// </summary>
        public static List<SkillDefV3> LoadAll()
        {
            lock (s_lock)
            {
                EnsureLoaded();
                var copy = new List<SkillDefV3>(s_defs.Count);
                for (int i = 0; i < s_defs.Count; i++)
                {
                    SkillDefV3 cloned = Clone(s_defs[i]);
                    if (cloned == null)
                    {
                        // 往返失败 = 定义含序列化无法表达的脏值（如 NaN/Inf 浮点）：跳过该条并留痕，不静默消失。
                        LogDiagnosticOnce("内置魂技「" + DescribeId(s_defs[i]) + "」快照失败（序列化往返不成立），本次跳过该条");
                        continue;
                    }
                    copy.Add(cloned);
                }
                return copy;
            }
        }

        // ------------------------------------------------------------------------------------------
        // 惰性载入 + 准入（唯一执行面；禁在别处再写一份内置库判据）
        // ------------------------------------------------------------------------------------------

        private static void EnsureLoaded()
        {
            if (s_loaded) return;

            // 路径一律走 DataPaths（清单唯一真源 CoreTableCatalog.BuiltinLibraryFiles）。
            // 取不到目录/清单为空 ⇒ 传 null 交 SkillBaselineFile.Load 判 Missing（该函数对空路径已有明确契约）。
            string path = null;
            string[] files = DataPaths.BuiltinLibraryFiles;
            if (files != null && files.Length > 0) path = DataPaths.DataFile(files[0]);

            SkillBaselineLoadResult result = SkillBaselineFile.Load(path);
            s_status = result.Status;
            s_version = result.Version;
            s_sourcePath = result.Path;

            if (result.Status == SkillBaselineLoadStatus.Missing)
            {
                // 打包事故（Gate e 必含清单能拦）：内置库没随 DLL 落盘 ⇒ 表现是「少了一批技能」，
                // 必须在日志里一眼可见「是没随包，不是解析失败」（错误级）。
                if (!s_loggedMissing)
                {
                    s_loggedMissing = true;
                    if (DouluoPlugin.Log != null)
                    {
                        DouluoPlugin.Log.LogError("[Skills] 内置技能库缺失（随包资产未落盘，属打包事故）："
                            + (string.IsNullOrEmpty(s_sourcePath) ? "(路径未解析)" : s_sourcePath)
                            + "；本次降级为「纯 CSV + 用户库」，用户库不受影响");
                    }
                }
                return; // 不置 s_loaded：失败下次重试（照 SkillForgeLibraryStore.EnsureLoaded）
            }

            if (result.Status == SkillBaselineLoadStatus.Invalid)
            {
                // 资产损坏 / 跨版本手改：原子降级为空库（不写任何备份文件进安装目录），错误级一次性告警。
                if (!s_loggedInvalid)
                {
                    s_loggedInvalid = true;
                    if (DouluoPlugin.Log != null)
                    {
                        DouluoPlugin.Log.LogError("[Skills] 内置技能库解析失败，已整份降级为空库（未写备份、未连累用户库）："
                            + (string.IsNullOrEmpty(result.Error) ? "(无错误文案)" : result.Error));
                    }
                }
                return; // 同上：不置 s_loaded
            }

            ApplyLintAdmission(result.Defs);
            s_loaded = true;

            if (!s_loggedLoaded)
            {
                s_loggedLoaded = true;
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogInfo("[Skills] 内置技能库已载入 " + s_defs.Count + " 条（version=" + s_version
                        + (s_defs.Count == 0 ? "，空占位 = 波 0 设计态" : "")
                        + (s_rejected > 0 ? "，lint 红拒载 " + s_rejected + " 条" : "")
                        + (s_yellow > 0 ? "，lint 黄 " + s_yellow + " 条（不拦）" : "")
                        + "）：" + s_sourcePath);
                }
            }
        }

        /// <summary>
        /// 规格 §6.1 的两道 lint（唯一执行面，禁在别处再写一份）：
        /// <list type="number">
        /// <item>逐条 <see cref="SkillDefV3Lint.LintSingle"/>：红 ⇒ **拒载该条** + 一次性告警（其余照常）；黄 ⇒ 计数不拦。</item>
        /// <item>整库 <see cref="SkillDefV3Lint.LintLibrary"/>：红 ⇒ 拒收该 <c>skill_id</c>（语义照 <c>SkillCatalog.ApplyLibraryLint</c>，
        /// 即「组内冲突保留库内首个、拒收后续」天然由该函数把红记在后续成员上）；黄 ⇒ 计数不拦。</item>
        /// </list>
        /// 为什么先逐条再库级：与注册表 Build 管线同序（单条结构问题先出池，跨定义判据只看还在池里的成员），
        /// 顺序颠倒会让「已被单条拒载的定义」在库级再报一次假冲突（与 ApplyLibraryLint 的「只移除真正在池里的 id」同因）。
        /// </summary>
        private static void ApplyLintAdmission(IReadOnlyList<SkillDefV3> defs)
        {
            s_defs.Clear();
            s_rejected = 0;
            s_yellow = 0;
            if (defs == null) return;

            // 治理档阈值单一入口（写门/入池门/编辑器三处共用，禁自造一份）：
            // 内置库不是作者面，形态红（基线 id）对它按规格 D5 恒不成立，故本处是唯一传 false 的入池面。
            SkillDefLintOptions options = SkillGovernanceRules.LintOptions(
                SkillGovernanceRules.RuntimeLimits, requireCustomSkillIdShape: false);

            var accepted = new List<SkillDefV3>(defs.Count);
            for (int i = 0; i < defs.Count; i++)
            {
                SkillDefV3 def = defs[i];
                if (def == null)
                {
                    s_rejected++;
                    LogDiagnosticOnce("内置技能库含空定义（第 " + (i + 1) + " 项），已跳过");
                    continue;
                }

                SkillDefLintReport report = SkillDefV3Lint.LintSingle(def, options);
                s_yellow += report.YellowCount;
                if (!report.CanSave)
                {
                    // 拒载该条 + 一次性告警（规格 §6.2）：绝不整批拒载、绝不崩。
                    s_rejected++;
                    LogDiagnosticOnce("内置魂技「" + DescribeId(def) + "」lint 红，已拒载：" + FirstRed(report));
                    continue;
                }
                accepted.Add(def);
            }

            List<SkillLibraryIssue> issues = SkillDefV3Lint.LintLibrary(accepted);
            HashSet<string> redIds = null;
            if (issues != null)
            {
                for (int i = 0; i < issues.Count; i++)
                {
                    SkillLibraryIssue issue = issues[i];
                    if (issue == null) continue;
                    if (issue.Severity == SkillDefLintSeverity.Red)
                    {
                        if (redIds == null) redIds = new HashSet<string>(StringComparer.Ordinal);
                        redIds.Add(issue.SkillId ?? "");
                        s_rejected++;
                        LogDiagnosticOnce("内置魂技「" + (string.IsNullOrEmpty(issue.SkillId) ? "(空id)" : issue.SkillId)
                            + "」库级 lint 红（" + issue.Code + "），已拒收：" + issue.Message);
                    }
                    else if (issue.Severity == SkillDefLintSeverity.Yellow)
                    {
                        s_yellow++;
                        LogDiagnosticOnce("内置魂技「" + (string.IsNullOrEmpty(issue.SkillId) ? "(空id)" : issue.SkillId)
                            + "」库级 lint 黄（" + issue.Code + "，不拦）：" + issue.Message);
                    }
                }
            }

            for (int i = 0; i < accepted.Count; i++)
            {
                SkillDefV3 def = accepted[i];
                if (redIds != null && !string.IsNullOrEmpty(def.SkillId) && redIds.Contains(def.SkillId)) continue;
                s_defs.Add(def);
            }
        }

        // ------------------------------------------------------------------------------------------
        // helpers
        // ------------------------------------------------------------------------------------------

        /// <summary>
        /// 深拷贝（照 <c>SkillForgeLibraryStore.Clone</c> 同一路径：JSON 往返，与逐定义 SHA256 同源）。
        /// 与先例的唯一差别：**零 catch**（本类硬约束 ②）——NaN/Inf 这类序列化拒收的定义会抛
        /// <see cref="ArgumentException"/> 冒泡到宿主既有 try（F8 全清场），属随包资产损坏的严重事故，
        /// 不在这里静默降级成 null（null 只用于「往返返回 false」这一非异常失败）。
        /// </summary>
        private static SkillDefV3 Clone(SkillDefV3 def)
        {
            if (def == null) return null;
            string json = SkillDefV3Json.Serialize(def);
            SkillDefV3 copy;
            string error;
            return SkillDefV3Json.TryDeserialize(json, out copy, out error) ? copy : null;
        }

        private static string DescribeId(SkillDefV3 def)
        {
            if (def == null) return "(空定义)";
            if (!string.IsNullOrEmpty(def.SkillId)) return def.SkillId;
            if (!string.IsNullOrEmpty(def.Name)) return "(无名id: " + def.Name + ")";
            return "(空id)";
        }

        private static string FirstRed(SkillDefLintReport report)
        {
            if (report == null) return "";
            for (int i = 0; i < report.Issues.Count; i++)
            {
                SkillDefLintIssue issue = report.Issues[i];
                if (issue == null || issue.Severity != SkillDefLintSeverity.Red) continue;
                return issue.Code + "：" + issue.Message;
            }
            return "";
        }

        private static void LogDiagnosticOnce(string message)
        {
            if (string.IsNullOrEmpty(message)) return;
            if (!s_loggedDiagnostics.Add(message)) return;
            if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[Skills] " + message);
        }
    }
}
