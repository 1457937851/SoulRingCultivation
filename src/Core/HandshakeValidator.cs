using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;

namespace DouluoDalu
{
    public sealed class HandshakeSnapshot
    {
        public string ModVersion = "";
        public string CsvFingerprint = "";

        /// <summary>
        /// 运行时定义层聚合哈希（13b1 第二层）。来源 = 本端自定义魂技定义集合的
        /// <see cref="SkillRegistryHash.ComputeAggregate"/>（skill_id Ordinal 排序 + 逐定义规范化哈希聚合）。
        /// 空串 = 旧端不带此层（或缺省未采集）→ 回落兼容，不做比对也不报错。
        /// </summary>
        public string DefinitionsAggregate = "";
    }

    public readonly struct HandshakeValidationResult
    {
        public HandshakeValidationResult(
            bool isValid,
            string reasonZh,
            bool definitionLayerCompared = false,
            bool definitionLayerMismatch = false,
            string definitionLayerSummaryZh = "")
        {
            IsValid = isValid;
            ReasonZh = reasonZh ?? "";
            DefinitionLayerCompared = definitionLayerCompared;
            DefinitionLayerMismatch = definitionLayerMismatch;
            DefinitionLayerSummaryZh = definitionLayerSummaryZh ?? "";
        }

        public bool IsValid { get; }
        public string ReasonZh { get; }

        /// <summary>两端都带定义层哈希（可比对）。旧端缺这一层时为 false。</summary>
        public bool DefinitionLayerCompared { get; }

        /// <summary>定义层哈希不一致。<b>永不影响 <see cref="IsValid"/></b>——定义不一致要的是同步，不是拒入。</summary>
        public bool DefinitionLayerMismatch { get; }

        /// <summary>定义层人话摘要（仅不一致时非空）。</summary>
        public string DefinitionLayerSummaryZh { get; }
    }

    // 进房版本与核心数据文件内容指纹校验（不含本地 .wav 音效）
    //
    // 指纹分层（M8-13 范围 3，13b1 落地第二层）：
    //   第一层（基线，**fail-closed 不动**）：Mod 版本 + 核心数据文件（四张核心 CSV + 内置技能库 JSON）的 SHA-256
    //     ——不一致直接拒入并提示换包。全面工坊化波 0 · S5a（分叉 D8 / 规格 §7.3 B2）：内置库与被退役的
    //     CSV 行同属「同版本手改/漏拷」漏网面，必须进同一份指纹。`ComputeCoreCsvFingerprint` 保留给旧端与
    //     既有用例（只收 `.csv`，算法逐位不变）；新端一律走 `ComputeCoreDataFingerprint`（收 `.csv` + `.json`）。
    //   第二层（运行时定义层，**只提示不拒入**）：自定义魂技定义集合的聚合哈希——不一致意味着客机缓存副本与
    //     服务器注册表不同步，交给 13 单的定义同步 RPC 拉取（每次进世界都会发起协商），这里只留证据。
    //   旧端（无第二层字段）→ 空串 → 跳过比对，行为与 13a 之前完全一致。
    public static class HandshakeValidator
    {
        // 参与第一层指纹的扩展名白名单：两套函数共用同一份拼接/归一/排序实现，只在扩展名过滤上分叉。
        private static readonly string[] CsvOnlyExtensions = { ".csv" };
        private static readonly string[] CoreDataExtensions = { ".csv", ".json" };

        /// <summary>
        /// 旧口径（只收 `.csv`）：供旧端调用点与既有用例零回归使用。**算法逐位不变**——
        /// 小写化文件名、CRLF→LF 归一、Ordinal 键排序、`key\nvalue\n---\n` 拼接、SHA-256 小写十六进制。
        /// 注意：本函数**不**收内置技能库 JSON，新端不得再用它算进房指纹（否则 json 键被静默跳过）。
        /// </summary>
        public static string ComputeCoreCsvFingerprint(IEnumerable<KeyValuePair<string, string>> csvFiles)
        {
            return ComputeCoreDataFingerprintCore(csvFiles, CsvOnlyExtensions);
        }

        /// <summary>
        /// 新口径（全面工坊化波 0 · S5a，B2 核心修复）：收 **`.csv` 与 `.json`** 两种键。
        /// 内置技能库（`CoreTableCatalog.BuiltinLibraryFiles`）必须参与进房指纹，否则「同版本手改/漏拷内置库」
        /// 是版本严格相等之后唯一的漏网路径（规格 §7.2）。其余算法与 <see cref="ComputeCoreCsvFingerprint"/> 逐位一致。
        /// </summary>
        public static string ComputeCoreDataFingerprint(IEnumerable<KeyValuePair<string, string>> coreDataFiles)
        {
            return ComputeCoreDataFingerprintCore(coreDataFiles, CoreDataExtensions);
        }

        private static string ComputeCoreDataFingerprintCore(
            IEnumerable<KeyValuePair<string, string>> files,
            string[] allowedExtensions)
        {
            if (files == null) return "";
            var sorted = new List<KeyValuePair<string, string>>();
            foreach (var kv in files)
            {
                if (string.IsNullOrWhiteSpace(kv.Key)) continue;
                string name = kv.Key.Trim().ToLowerInvariant();
                bool accepted = false;
                for (int e = 0; e < allowedExtensions.Length; e++)
                {
                    if (name.EndsWith(allowedExtensions[e], StringComparison.Ordinal)) { accepted = true; break; }
                }
                if (!accepted) continue;
                sorted.Add(new KeyValuePair<string, string>(name, (kv.Value ?? "").Replace("\r\n", "\n")));
            }
            sorted.Sort((a, b) => string.CompareOrdinal(a.Key, b.Key));

            using (var sha = SHA256.Create())
            {
                var sb = new StringBuilder();
                for (int i = 0; i < sorted.Count; i++)
                {
                    sb.Append(sorted[i].Key).Append('\n').Append(sorted[i].Value).Append("\n---\n");
                }
                byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(sb.ToString()));
                var hex = new StringBuilder(hash.Length * 2);
                for (int i = 0; i < hash.Length; i++) hex.Append(hash[i].ToString("x2"));
                return hex.ToString();
            }
        }

        /// <summary>
        /// 运行时定义层聚合哈希（第二层的唯一算法入口）：**复用**
        /// <see cref="SkillRegistryManifestRules.Build"/> → <see cref="SkillRegistryHash.ComputeAggregate"/>，
        /// 与定义同步链路的清单聚合哈希逐位同源（本层不另写一份哈希公式）。
        /// </summary>
        public static string ComputeDefinitionsAggregate(IReadOnlyList<SkillDefV3> defs)
        {
            return SkillRegistryManifestRules.Build(defs, 0).AggregateHash ?? "";
        }

        public static HandshakeValidationResult Validate(HandshakeSnapshot server, HandshakeSnapshot client)
        {
            string sv = server?.ModVersion ?? "";
            string cv = client?.ModVersion ?? "";
            if (!string.Equals(sv, cv, StringComparison.Ordinal))
            {
                return new HandshakeValidationResult(
                    false,
                    $"Mod 版本不一致（房主 {sv} / 本地 {cv}），请使用与房主相同的发布压缩包后再加入。");
            }

            string sf = server?.CsvFingerprint ?? "";
            string cf = client?.CsvFingerprint ?? "";
            if (!string.Equals(sf, cf, StringComparison.OrdinalIgnoreCase))
            {
                string sShort = sf.Length > 8 ? sf.Substring(0, 8) : sf;
                string cShort = cf.Length > 8 ? cf.Substring(0, 8) : cf;
                return new HandshakeValidationResult(
                    false,
                    $"核心数据文件不一致（房主 {sShort} / 本地 {cShort}）：四张核心表（Data/*.csv）或内置技能库（Data/ 下的随包 JSON）有一方被手改/漏拷，请同步房主的发布包文件后重试。");
            }

            // ---- 第二层：运行时定义层（只提示，不拒入） ----
            string sd = server?.DefinitionsAggregate ?? "";
            string cd = client?.DefinitionsAggregate ?? "";
            bool compared = sd.Length > 0 && cd.Length > 0;
            bool mismatch = compared && !string.Equals(sd, cd, StringComparison.OrdinalIgnoreCase);

            string summary = "";
            if (mismatch)
            {
                string sShort = sd.Length > 8 ? sd.Substring(0, 8) : sd;
                string cShort = cd.Length > 8 ? cd.Substring(0, 8) : cd;
                summary = $"自定义魂技定义不一致（房主 {sShort} / 本地 {cShort}）：由定义同步自动拉取，不影响进房。";
            }

            return new HandshakeValidationResult(true, "", compared, mismatch, summary);
        }
    }
}
