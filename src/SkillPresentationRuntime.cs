using System;
using System.Collections.Generic;
using System.IO;

namespace DouluoDalu
{
    // `data/skill_presentation.csv`（M2 四表之一）的插件侧加载桥。
    //
    // 为什么单独立一层：这张表有 4 个消费者——SelfTest（核行数）、SkillSounds（sound_key/volume/pitch）、
    // SkillCustomActions（anim_spec/effect_text）、SoulSkillFx（vfx_preset/vfx_color/vfx_scale）。
    // 四处各写一份「读文件 + 严格 UTF-8 解码 + ParsePresentationCsv」必然逐渐漂移，所以这里只做一件事：
    // 把它装成一张 `skill_id → 行` 的只读字典，谁来取都拿同一份。
    //
    // 本类型不播放任何东西，也不碰 UnityEngine；「preset 怎么变成特效」属于切片 B2 的 Tier 1 特效驱动。
    public static class SkillPresentationRuntime
    {
        /// <summary>真源文件名（`Data/` 下）。</summary>
        public const string FileName = "skill_presentation.csv";

        private static readonly Dictionary<string, SkillPresentationRowV2> s_rows =
            new Dictionary<string, SkillPresentationRowV2>(StringComparer.OrdinalIgnoreCase);

        private static bool s_loaded;
        private static string s_lastError = "";

        /// <summary>skill_id（已归一化为 `W01_A01` 口径）→ 表现行。</summary>
        public static IReadOnlyDictionary<string, SkillPresentationRowV2> Rows
        {
            get { EnsureLoaded(); return s_rows; }
        }

        /// <summary>已装载的数据行数（SelfTest 用来对 1,008）。</summary>
        public static int Count
        {
            get { EnsureLoaded(); return s_rows.Count; }
        }

        /// <summary>最近一次装载失败的原因（成功时为空串），SelfTest 直接打进日志。</summary>
        public static string LastError
        {
            get { EnsureLoaded(); return s_lastError; }
        }

        public static void EnsureLoaded()
        {
            if (s_loaded) return;
            s_loaded = true;
            Load();
        }

        /// <summary>重新读盘（`dd_actionreload` / `dd_soundreload` 共用；字典实例不变，外部持有的引用仍然有效）。</summary>
        public static void Reload()
        {
            s_loaded = false;
            s_rows.Clear();
            s_lastError = "";
            EnsureLoaded();
        }

        /// <summary>
        /// 按 `skill_id` 取行：新旧两种口径（`W01_A01` / `W01_active_1`）都能命中，取不到返回 false。
        /// </summary>
        public static bool TryGet(string skillId, out SkillPresentationRowV2 row)
        {
            EnsureLoaded();
            row = null;
            if (string.IsNullOrEmpty(skillId)) return false;

            // 候选键单源：直查 -> 剥变体后缀（SkillIdFormat.PresentationKeyCandidates 是全仓唯一一处剥后缀实现）。
            // 只服务 anim / vfx 面：音效链（SkillSounds）刻意不走这里，见 SkillIdFormat 的同名注释。
            IReadOnlyList<string> keys = SkillIdFormat.PresentationKeyCandidates(skillId);
            for (int i = 0; i < keys.Count; i++)
            {
                if (s_rows.TryGetValue(keys[i], out row) && row != null) return true;
            }

            // 原样兜底（历史口径：未归一化的脏 id 直接命中行键）
            string raw = skillId.Trim();
            if (raw.Length > 0 && s_rows.TryGetValue(raw, out row) && row != null) return true;

            row = null;
            return false;
        }

        private static void Load()
        {
            try
            {
                string path;
                if (!DataPaths.TryResolveDataFile(FileName, "Presentation", out path)) return;

                byte[] bytes = File.ReadAllBytes(path);
                string text;
                string decodeError;
                if (!SkillCsvV2Parser.TryDecodeUtf8(bytes, FileName, out text, out decodeError))
                {
                    s_lastError = decodeError;
                    LogWarning("[Presentation] " + decodeError);
                    return;
                }

                var errors = new List<string>();
                var rows = SkillCsvV2Parser.ParsePresentationCsv(text, FileName, errors);
                if (errors.Count > 0)
                {
                    s_lastError = errors[0];
                    LogWarning("[Presentation] " + FileName + " parse error: " + errors[0]);
                    return;
                }

                for (int i = 0; i < rows.Count; i++)
                {
                    var row = rows[i];
                    if (row == null || string.IsNullOrEmpty(row.SkillId)) continue;
                    string key = SkillIdFormat.Normalize(row.SkillId);
                    if (key.Length == 0) key = row.SkillId.Trim();
                    // 先到先得：重复 skill_id 属于跨表门禁（FourCsvValidator）的职责，这里不掩盖也不覆盖
                    if (s_rows.ContainsKey(key)) continue;
                    s_rows[key] = row;
                }

                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogInfo("[Presentation] loaded " + s_rows.Count + " row(s) from " + FileName);
                }
            }
            catch (Exception e)
            {
                s_lastError = e.Message;
                LogWarning("[Presentation] load failed: " + e.Message);
            }
        }

        private static void LogWarning(string message)
        {
            if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning(message);
        }
    }
}
