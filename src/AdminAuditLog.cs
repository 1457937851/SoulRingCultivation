using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace DouluoDalu
{
    // ============================================================================================
    // 工单 02：管理审计落盘宿主（append-only + 每行刷盘 + 坏盘不炸；DdGovernanceAudit 同构）。
    // 路径（BepInEx 侧）：<BepInEx>/config/dd_admin_audit.log —— 与治理审计的 BepInEx/config 回落链同口径
    //   （Paths.ConfigPath → GameRootPath/BepInEx/config），管理审计不进世界存档侧（服主操作跨世界可查，单一文件）。
    // 行格式纯函数在 Core AdminAuditRules.Format（复用 GovernanceAuditRules 单源）。
    // 内存最近 N 条环形缓冲（面板滚动展示，上限 AdminAuditRules.MaxRecentLines）。
    // ============================================================================================
    public static class AdminAuditLog
    {
        private static readonly Encoding s_utf8NoBom = new UTF8Encoding(false);

        /// <summary>内存最近审计行（面板滚动展示；环形，只留最近 AdminAuditRules.MaxRecentLines 条）。</summary>
        private static readonly List<string> s_recent = new List<string>();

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

        /// <summary>
        /// 落一条管理审计：op = 操作名（AdminAuditRules.Op*），actor = 操作者，target = 审计目标（"(self)"/"remote:<名字>"），
        /// param = 主参数（武魂ID/年份/数量/技能名/模板ID），result = ok/denied/failed，detail = 人话细节。
        /// 任何 IO 异常只吞不炸（审计是旁路设施，绝不能砸主流程）。
        /// </summary>
        public static void Log(string op, string actor, string target, string param, string result, string detail)
        {
            try
            {
                double ts = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                string line = AdminAuditRules.Truncate(AdminAuditRules.Format(ts, op, actor, target, param, result, detail));
                lock (s_recent)
                {
                    s_recent.Add(line);
                    while (s_recent.Count > AdminAuditRules.MaxRecentLines) s_recent.RemoveAt(0);
                }
                string path = ResolvePath();
                if (string.IsNullOrEmpty(path))
                {
                    // A-4：路径不可用时留痕（与 ResolvePath 内部回落 Warning 对齐，不再静默只留内存）
                    if (DouluoPlugin.Log != null)
                    {
                        DouluoPlugin.Log.LogWarning("[AdminAudit] 审计路径不可用，本行仅内存（未落盘）");
                    }
                    return;
                }
                File.AppendAllText(path, line + "\n", s_utf8NoBom);
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[AdminAudit] 审计落盘失败（继续）：" + e.Message);
                }
            }
        }

        /// <summary>BepInEx 侧 config 目录解析（Paths.ConfigPath → GameRootPath/BepInEx/config 回落；全失败返回 null）。</summary>
        public static string ResolvePath()
        {
            string configDir = null;
            try
            {
                configDir = BepInEx.Paths.ConfigPath;
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[AdminAudit] 审计路径回落：ConfigPath 不可用（" + e.Message + "）");
                }
                try
                {
                    configDir = Path.Combine(BepInEx.Paths.GameRootPath, "BepInEx", "config");
                }
                catch (Exception e2)
                {
                    if (DouluoPlugin.Log != null)
                    {
                        DouluoPlugin.Log.LogWarning("[AdminAudit] 审计路径回落：GameRootPath 亦不可用（" + e2.Message + "）");
                    }
                    configDir = null;
                }
            }
            return string.IsNullOrEmpty(configDir) ? null : Path.Combine(configDir, AdminAuditRules.LogFileName);
        }
    }
}
