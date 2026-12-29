using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace DouluoDalu
{
    // M7-05 齿轮：每兽虚影「唤出声音 clip + 亮相 pose trigger」选择持久化存储
    // （BepInEx/config/com.douluodalu.phantom-choice.json）。不进 data/、零指纹：纯本地视觉偏好，
    // 与进房指纹/存档/ZDO 键名/CSV 全无关（ZDO 只同步索引导出字节，见 SpiritPhantom.Choice*WireByte）。
    // 无文件 = 全默认（空名 = 自动）；读写失败 LogWarning 回落内存态，绝不抛异常崩游戏。
    public static class PhantomChoiceStore
    {
        public const string FileName = "com.douluodalu.phantom-choice.json";

        private static readonly object s_lock = new object();
        private static readonly Encoding s_utf8NoBom = new UTF8Encoding(false);
        private static Dictionary<string, PhantomChoice> s_overrides;   // soulId(大写) -> 选择（空名 = 自动）
        private static bool s_loaded;

        // BepInEx 全局配置目录（<GameRoot>/BepInEx/config）；取不到再退回 GameRootPath 拼接，仍空返回 null（调用方静默跳过持久化）。
        public static string ConfigFilePath
        {
            get
            {
                string dir = null;
                try { dir = BepInEx.Paths.ConfigPath; }
                catch (Exception e) { if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[PhantomChoice] ConfigPath access failed: " + e.Message); }
                if (string.IsNullOrEmpty(dir))
                {
                    try { dir = Path.Combine(BepInEx.Paths.GameRootPath, "BepInEx", "config"); }
                    catch (Exception e) { if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[PhantomChoice] GameRootPath fallback failed: " + e.Message); }
                }
                return string.IsNullOrEmpty(dir) ? null : Path.Combine(dir, FileName);
            }
        }

        private static void EnsureLoaded()
        {
            if (s_loaded) return;
            s_loaded = true;
            s_overrides = new Dictionary<string, PhantomChoice>(StringComparer.OrdinalIgnoreCase);
            string path = ConfigFilePath;
            if (string.IsNullOrEmpty(path)) return;
            try
            {
                if (!File.Exists(path)) return;
                string json = File.ReadAllText(path, s_utf8NoBom);
                Dictionary<string, PhantomChoice> parsed;
                if (!PhantomChoiceJson.TryParse(json, out parsed) || parsed == null)
                {
                    if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[PhantomChoice] 解析失败，回落全默认: " + path);
                    return;
                }
                foreach (var kv in parsed)
                {
                    s_overrides[NormalizeKey(kv.Key)] = kv.Value;
                }
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogInfo("[PhantomChoice] loaded " + s_overrides.Count + " override(s) from " + path);
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[PhantomChoice] load failed: " + e.Message);
            }
        }

        private static string NormalizeKey(string soulId)
        {
            return string.IsNullOrEmpty(soulId) ? soulId : soulId.Trim().ToUpperInvariant();
        }

        // 读单个 override（无条目/未知 soulId → 默认空名 = 自动）。
        public static PhantomChoice Get(string soulId)
        {
            lock (s_lock)
            {
                EnsureLoaded();
                if (string.IsNullOrEmpty(soulId)) return PhantomChoice.Default;
                PhantomChoice c;
                if (s_overrides.TryGetValue(NormalizeKey(soulId), out c)) return c;
                return PhantomChoice.Default;
            }
        }

        // 合并写入（snd/pose 可缺省 = 保留现值；null = 保留，"" = 清回自动）；结果全默认时删除条目（不落盘垃圾）。
        // 返回合并后的最终值。名字合法性（是否存在于该兽排序名表）由宿主层索引导出时校验，不在此拦截。
        public static PhantomChoice Set(string soulId, string snd, string pose)
        {
            lock (s_lock)
            {
                EnsureLoaded();
                string key = NormalizeKey(soulId);
                PhantomChoice cur;
                s_overrides.TryGetValue(key, out cur);
                string nsnd = snd != null ? snd : cur.SndName;
                string npose = pose != null ? pose : cur.PoseName;
                var next = new PhantomChoice(nsnd ?? "", npose ?? "");
                if (next.IsDefault) s_overrides.Remove(key);
                else s_overrides[key] = next;
                Save();
                return next;
            }
        }

        // 删除单个 override（返回是否真的删了条目）。
        public static bool Reset(string soulId)
        {
            lock (s_lock)
            {
                EnsureLoaded();
                bool removed = s_overrides.Remove(NormalizeKey(soulId));
                Save();
                return removed;
            }
        }

        // 只读快照（按键名升序，输出确定性）。
        public static List<KeyValuePair<string, PhantomChoice>> Snapshot()
        {
            lock (s_lock)
            {
                EnsureLoaded();
                var list = new List<KeyValuePair<string, PhantomChoice>>(s_overrides);
                list.Sort((a, b) => string.CompareOrdinal(a.Key, b.Key));
                return list;
            }
        }

        private static void Save()
        {
            string path = ConfigFilePath;
            if (string.IsNullOrEmpty(path)) return;
            try
            {
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(path, PhantomChoiceJson.Serialize(s_overrides), s_utf8NoBom);
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogInfo("[PhantomChoice] saved " + s_overrides.Count + " override(s) to " + path);
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[PhantomChoice] save failed: " + e.Message);
            }
        }
    }
}
