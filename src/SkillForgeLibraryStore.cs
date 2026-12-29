using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace DouluoDalu
{
    // ============================================================================================
    // M8-05c2 自定义定义库本地持久化（BepInEx/config/com.douluodalu.skillforge.json）。
    // 阶段1 本地定义库（零指纹：不进 data/，与进房指纹/存档/ZDO/CSV 全无关）；13 单升级服务器权威。
    // 每项 = 完整 SkillDefV3（复用 SkillDefV3Json 规范化，逐定义 SHA256 与阶段2 同步同源）。
    // 无文件 = 空库；读写失败 LogWarning 回落内存态，绝不抛异常崩游戏（PhantomTuningStore 先例）。
    // ============================================================================================

    public static class SkillForgeLibraryStore
    {
        public const string FileName = "com.douluodalu.skillforge.json";

        private static readonly object s_lock = new object();
        private static readonly Encoding s_utf8NoBom = new UTF8Encoding(false);
        private static readonly List<SkillDefV3> s_defs = new List<SkillDefV3>();
        private static bool s_loaded;

        // R-s2 s2e：拒收门只读汇总（供面板左栏红字行读；不改拒收行为、不碰 codec）。无拒收 ⇒ null / 0。
        public static string LastRejectSummary { get; private set; }
        public static int LastRejectCount { get; private set; }

        // BepInEx 全局配置目录（<GameRoot>/BepInEx/config）；取不到再退回 GameRootPath 拼接，仍空返回 null（调用方静默跳过持久化）。
        public static string ConfigFilePath
        {
            get
            {
                string dir = null;
                try { dir = BepInEx.Paths.ConfigPath; }
                catch (Exception e) { if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[SkillForge] ConfigPath access failed: " + e.Message); }
                if (string.IsNullOrEmpty(dir))
                {
                    try { dir = Path.Combine(BepInEx.Paths.GameRootPath, "BepInEx", "config"); }
                    catch (Exception e) { if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[SkillForge] GameRootPath fallback failed: " + e.Message); }
                }
                return string.IsNullOrEmpty(dir) ? null : Path.Combine(dir, FileName);
            }
        }

        private static void EnsureLoaded()
        {
            if (s_loaded) return;
            string path = ConfigFilePath;
            if (string.IsNullOrEmpty(path)) { s_loaded = true; return; } // 无持久化路径：视为空库已加载，无需重试
            s_defs.Clear();
            List<SkillDefV3> defs;
            string error;
            List<SkillLegacyRejectRules.SkillLegacyRejection> rejected;
            try
            {
                if (SkillForgeLibraryFile.TryLoad(path, s_utf8NoBom, out defs, out error, out rejected))
                {
                    if (defs != null)
                    {
                        for (int i = 0; i < defs.Count; i++) s_defs.Add(defs[i]);
                    }
                    s_loaded = true; // 仅成功加载后置位；失败不置位以便下次重试
                    // R-s2 s2e：拒收门汇总保留（只读出口，供面板红字行读；不改变拒收行为）
                    LastRejectCount = rejected != null ? rejected.Count : 0;
                    LastRejectSummary = (rejected != null && rejected.Count > 0)
                        ? SkillLegacyRejectRules.DescribeSummary(rejected, s_defs.Count)
                        : null;
                    if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogInfo("[SkillForge] loaded " + s_defs.Count + " custom skill(s) from " + path);
                    // R4b 拒收门：带已下线旧格式的定义被逐条拒收（其余照常用），汇总**一次**打印（去重）。
                    if (DouluoPlugin.Log != null && rejected != null && rejected.Count > 0)
                    {
                        DouluoPlugin.Log.LogWarning(SkillLegacyRejectRules.DescribeSummary(rejected, s_defs.Count));
                    }
                }
                else
                {
                    // 解析失败（损坏文件已在 TryLoad 内备份 .bak）：不置 s_loaded，下次重试；回落空库
                    if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[SkillForge] 定义库解析失败，已备份 .bak，回落空库：" + (error ?? ""));
                }
            }
            catch (Exception e)
            {
                // IO 异常：不置 s_loaded，下次重试；回落空库
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[SkillForge] load failed: " + e.Message);
            }
        }

        /// <summary>
        /// 读取全部已存自定义定义（深拷贝，防止调用方改动污染缓存）。
        /// </summary>
        public static List<SkillDefV3> LoadAll()
        {
            lock (s_lock)
            {
                EnsureLoaded();
                var copy = new List<SkillDefV3>(s_defs.Count);
                for (int i = 0; i < s_defs.Count; i++) copy.Add(Clone(s_defs[i]));
                return copy;
            }
        }

        /// <summary>
        /// 丢弃内存缓存并从磁盘重载（13b1）：客户端同步把服务器定义写回本文件后必须调一次，
        /// 否则 <see cref="EnsureLoaded"/> 的一次性缓存会让新定义到**下次重启游戏**才生效。
        /// 重载失败（文件就在同一帧被外部改坏 / IO 异常）时**回滚到重载前的内存态**，
        /// 不让玩家本会话的技能瞬时消失（宁可旧，不可空）。
        /// </summary>
        /// <returns>重载后的条数；重载失败返回 -1（内存态已回滚）。</returns>
        public static int Reload()
        {
            lock (s_lock)
            {
                var previous = new List<SkillDefV3>(s_defs);
                bool previousLoaded = s_loaded;
                string previousRejectSummary = LastRejectSummary;
                int previousRejectCount = LastRejectCount;
                s_defs.Clear();
                s_loaded = false;
                LastRejectSummary = null; // R-s2 s2e：重载前清空（成功后由 EnsureLoaded 重赋值）
                LastRejectCount = 0;
                EnsureLoaded();
                if (!s_loaded)
                {
                    s_defs.Clear();
                    for (int i = 0; i < previous.Count; i++) s_defs.Add(previous[i]);
                    s_loaded = previousLoaded;
                    LastRejectSummary = previousRejectSummary; // 与 s_defs 同口径回滚（宁可旧，不可空）
                    LastRejectCount = previousRejectCount;
                    return -1;
                }
                return s_defs.Count;
            }
        }

        /// <summary>按 skill_id 查询单个已存定义（深拷贝；未命中返回 null）。</summary>
        /// <summary>
        /// 探针波 B 微补（B-1）：按**归一化技能 id** 查定义（Trim + ToLowerInvariant，与
        /// <see cref="SkillControlDrRuntime.Key.NormalizeSkill"/> 同一函数）。
        ///
        /// 为什么需要：控制递减账本的键写入时已归一小写，库内 `skill_id` 保留原大小写（多为全大写）
        /// ⇒ 上面 <see cref="Find"/> 的 Ordinal 比较整库 miss，探针配置侧恒空。
        /// 匹配口径单源 = <see cref="ProbeFormatRules.IndexOfSkillIdNormalized"/>（Core 值锁）；
        /// 本方法只做「锁 + 加载 + 克隆」三件与 <see cref="Find"/> 完全同构的事，**不改库内 id、不改账本写入侧**。
        /// 只读。
        /// </summary>
        public static SkillDefV3 FindByNormalizedSkillId(string skillId)
        {
            lock (s_lock)
            {
                EnsureLoaded();
                int at = ProbeFormatRules.IndexOfSkillIdNormalized(s_defs, skillId);
                return at >= 0 ? Clone(s_defs[at]) : null;
            }
        }

        public static SkillDefV3 Find(string skillId)
        {
            lock (s_lock)
            {
                EnsureLoaded();
                for (int i = 0; i < s_defs.Count; i++)
                {
                    if (string.Equals(s_defs[i].SkillId, skillId, StringComparison.Ordinal)) return Clone(s_defs[i]);
                }
                return null;
            }
        }

        /// <summary>保存/更新单个定义（按 skill_id 去重 upsert）。skill_id 空返回 false。返回是否落盘成功。</summary>
        public static bool Save(SkillDefV3 def)
        {
            if (def == null || string.IsNullOrEmpty(def.SkillId)) return false;
            lock (s_lock)
            {
                EnsureLoaded();
                var snapshot = Clone(def);
                if (snapshot == null) return false;
                for (int i = 0; i < s_defs.Count; i++)
                {
                    if (string.Equals(s_defs[i].SkillId, snapshot.SkillId, StringComparison.Ordinal))
                    {
                        s_defs[i] = snapshot;
                        return Write();
                    }
                }
                s_defs.Add(snapshot);
                return Write();
            }
        }

        /// <summary>删除单个定义（返回是否真的删了条目）。</summary>
        public static bool Delete(string skillId)
        {
            lock (s_lock)
            {
                EnsureLoaded();
                for (int i = 0; i < s_defs.Count; i++)
                {
                    if (string.Equals(s_defs[i].SkillId, skillId, StringComparison.Ordinal))
                    {
                        s_defs.RemoveAt(i);
                        Write();
                        return true;
                    }
                }
                return false;
            }
        }

        private static SkillDefV3 Clone(SkillDefV3 def)
        {
            if (def == null) return null;
            try
            {
                string json = SkillDefV3Json.Serialize(def);
                SkillDefV3 copy;
                string error;
                return SkillDefV3Json.TryDeserialize(json, out copy, out error) ? copy : null;
            }
            catch (ArgumentException e)
            {
                // 定义含 NaN/Inf 浮点时序列化拒绝（SkillDefV3Json.Fmt 抛 ArgumentException）；
                // 编辑器数值字段经 TryParseNumber 拒绝 NaN/Inf，此处兜底防脏数据落盘。
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[SkillForge] 定义快照序列化失败：" + e.Message);
                return null;
            }
        }

        private static bool Write()
        {
            string path = ConfigFilePath;
            if (string.IsNullOrEmpty(path)) return false;
            try
            {
                // 原子写：临时文件写满 + File.Replace/Move 替换，崩溃截断 JSON 时旧库不丢
                SkillForgeLibraryFile.AtomicWrite(path, SkillForgeLibraryCodec.Serialize(s_defs), s_utf8NoBom);
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogInfo("[SkillForge] saved " + s_defs.Count + " custom skill(s) to " + path);
                return true;
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[SkillForge] save failed: " + e.Message);
                return false;
            }
        }
    }
}
