using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace DouluoDalu
{
    // ============================================================================================
    // M8-14 治理审计落盘（append-only + 每行刷盘 + 坏盘不炸）。
    // 路径（提案 §6.3 方案 B）：世界存档侧 `<世界>/DouluoDalu/governance.log`（与注册表同目录，备份时一起走）；
    // 不可用（云端存档/路径异常）回落 BepInEx/config/com.douluoDalu.governance.log。
    // 行格式纯函数在 Core GovernanceAuditRules.Format（02 单复用同一份，14 先做 02 少做一块）。
    // 时间用 DateTimeOffset.UtcNow.ToUnixTimeSeconds()（本地盘审计，无需网络时钟）。
    // ============================================================================================

    public static class DdGovernanceAudit
    {
        public const string FileName = "governance.log";
        public const string FallbackFileName = "com.douluoDalu.governance.log";

        private static readonly Encoding s_utf8NoBom = new UTF8Encoding(false);

        /// <summary>内存最近审计行（面板底栏展示；环形，只留最近 8 条）。</summary>
        private static readonly System.Collections.Generic.List<string> s_recent =
            new System.Collections.Generic.List<string>();

        private const int MaxRecentLines = 8;

        /// <summary>最近审计行（新在前；面板展示用）。</summary>
        public static IReadOnlyList<string> RecentLines
        {
            get
            {
                lock (s_recent)
                {
                    var copy = new string[s_recent.Count];
                    for (int i = 0; i < s_recent.Count; i++) copy[i] = s_recent[s_recent.Count - 1 - i];
                    return copy;
                }
            }
        }

        /// <summary>审计行大小上限（防超长 detail 撑爆文件；超限截断并附省略符）。</summary>
        private const int MaxLineChars = 400;

        /// <summary>
        /// 落一条审计：op = 操作名（write_accepted / write_rejected / cast_budget_rejected /
        /// teleport_consent_declined / teleport_request_rejected / registry_clamp / channel_clamped / rate_limited）。
        /// 任何 IO 异常只吞不炸（审计是旁路设施，绝不能砸主流程）。
        /// </summary>
        public static void Log(string op, string actor, string target, string skillId, string result, string detail)
        {
            try
            {
                double ts = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                string line = GovernanceAuditRules.Format(ts, op, actor, target, skillId, result, detail);
                if (line.Length > MaxLineChars) line = line.Substring(0, MaxLineChars) + "…";
                lock (s_recent)
                {
                    s_recent.Add(line);
                    while (s_recent.Count > MaxRecentLines) s_recent.RemoveAt(0);
                }
                string path = ResolvePath();
                if (string.IsNullOrEmpty(path)) return;
                File.AppendAllText(path, line + "\n", s_utf8NoBom);
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[Governance] 审计落盘失败（继续）：" + e.Message);
                }
            }
        }

        /// <summary>世界侧优先；不可用回落 BepInEx/config（路径纯字符串运算，可 xUnit 侧锁口径）。</summary>
        public static string ResolvePath()
        {
            string worldRegistry = SkillRegistrySyncRuntime.WorldRegistryPath;
            if (!string.IsNullOrEmpty(worldRegistry))
            {
                try
                {
                    string dir = Path.GetDirectoryName(worldRegistry);
                    if (!string.IsNullOrEmpty(dir)) return Path.Combine(dir, FileName);
                }
                catch (Exception e)
                {
                    if (DouluoPlugin.Log != null)
                    {
                        DouluoPlugin.Log.LogWarning("[Governance] 审计路径回落：世界侧目录解析失败（" + e.Message + "）");
                    }
                }
            }
            string configDir = null;
            try { configDir = BepInEx.Paths.ConfigPath; }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[Governance] 审计路径回落：ConfigPath 不可用（" + e.Message + "）");
                }
                try { configDir = Path.Combine(BepInEx.Paths.GameRootPath, "BepInEx", "config"); }
                catch (Exception e2)
                {
                    if (DouluoPlugin.Log != null)
                    {
                        DouluoPlugin.Log.LogWarning("[Governance] 审计路径回落：GameRootPath 亦不可用（" + e2.Message + "）");
                    }
                    configDir = null;
                }
            }
            return string.IsNullOrEmpty(configDir) ? null : Path.Combine(configDir, FallbackFileName);
        }
    }
}
