using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace DouluoDalu
{
    // M7-05 精修r2：每兽虚影 dy/scale override 持久化存储（BepInEx/config/com.douluodalu.phantom-tuning.json）。
    // 不进 data/、零指纹：纯本地视觉调参偏好，与进房指纹/存档/ZDO/CSV 全无关。
    // 无文件 = 全默认（dy=0/scale=1）；读写失败 LogWarning 回落内存态，绝不抛异常崩游戏。
    public static class PhantomTuningStore
    {
        public const string FileName = "com.douluodalu.phantom-tuning.json";

        private static readonly object s_lock = new object();
        private static readonly Encoding s_utf8NoBom = new UTF8Encoding(false);
        private static Dictionary<string, PhantomTune> s_overrides;   // soulId(大写) -> override
        private static bool s_hidden;    // 齿轮r6：面板调参区收起状态（本地持久化）
        private static bool s_loaded;

        // BepInEx 全局配置目录（<GameRoot>/BepInEx/config）；取不到再退回 GameRootPath 拼接，仍空返回 null（调用方静默跳过持久化）。
        public static string ConfigFilePath
        {
            get
            {
                string dir = null;
                try { dir = BepInEx.Paths.ConfigPath; }
                catch (Exception e) { if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[PhantomTune] ConfigPath access failed: " + e.Message); }
                if (string.IsNullOrEmpty(dir))
                {
                    try { dir = Path.Combine(BepInEx.Paths.GameRootPath, "BepInEx", "config"); }
                    catch (Exception e) { if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[PhantomTune] GameRootPath fallback failed: " + e.Message); }
                }
                return string.IsNullOrEmpty(dir) ? null : Path.Combine(dir, FileName);
            }
        }

        private static void EnsureLoaded()
        {
            if (s_loaded) return;
            s_loaded = true;
            s_overrides = new Dictionary<string, PhantomTune>(StringComparer.OrdinalIgnoreCase);
            string path = ConfigFilePath;
            if (string.IsNullOrEmpty(path)) return;
            try
            {
                if (!File.Exists(path)) return;
                string json = File.ReadAllText(path, s_utf8NoBom);
                Dictionary<string, PhantomTune> parsed;
                bool hidden;
                if (!PhantomTuningJson.TryParse(json, out parsed, out hidden) || parsed == null)
                {
                    if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[PhantomTune] 解析失败，回落全默认: " + path);
                    return;
                }
                s_hidden = hidden;
                foreach (var kv in parsed)
                {
                    s_overrides[NormalizeKey(kv.Key)] = kv.Value;
                }
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogInfo("[PhantomTune] loaded " + s_overrides.Count + " override(s) hidden=" + hidden + " from " + path);
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[PhantomTune] load failed: " + e.Message);
            }
        }

        private static string NormalizeKey(string soulId)
        {
            return string.IsNullOrEmpty(soulId) ? soulId : soulId.Trim().ToUpperInvariant();
        }

        // 读单个 override（无条目/未知 soulId → 默认 dy=0/scale=1）。
        public static PhantomTune Get(string soulId)
        {
            lock (s_lock)
            {
                EnsureLoaded();
                if (string.IsNullOrEmpty(soulId)) return PhantomTune.Default;
                PhantomTune t;
                if (s_overrides.TryGetValue(NormalizeKey(soulId), out t)) return t;
                return PhantomTune.Default;
            }
        }

        // 合并写入（dy/scale 可缺省=保留现值）；结果全默认时删除条目（不落盘垃圾）。返回合并后的最终值。
        // 命令层已用 IsValidTuneDy/IsValidTuneScale 拒绝非法输入，此处再钳制一层防手滑（文件/存储收敛）。
        public static PhantomTune Set(string soulId, float? dy, float? scale)
        {
            lock (s_lock)
            {
                EnsureLoaded();
                string key = NormalizeKey(soulId);
                PhantomTune cur;
                bool hasCur = s_overrides.TryGetValue(key, out cur);
                // 齿轮r2：缺 key 时 cur=struct default=(0,0)，直接取 cur.Scale 会落盘 scale:0（误导）；
                // 统一走 MergeTune 纯函数——缺 key 回退 Default(dy0/scale1) 再合并。
                var next = PhantomRules.MergeTune(cur, hasCur, dy, scale);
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

        public static void ResetAll()
        {
            lock (s_lock)
            {
                EnsureLoaded();
                s_overrides.Clear();
                Save();
            }
        }

        // 齿轮r6：调参区收起状态（本地持久化，零 ZDO 同步）。
        public static bool GetHidden()
        {
            lock (s_lock)
            {
                EnsureLoaded();
                return s_hidden;
            }
        }

        // 设置收起状态并落盘（true=收起、false=展开）。
        public static void SetHidden(bool hidden)
        {
            lock (s_lock)
            {
                EnsureLoaded();
                if (s_hidden == hidden) return;
                s_hidden = hidden;
                Save();
            }
        }

        // 只读快照（按键名升序，输出确定性）。
        public static List<KeyValuePair<string, PhantomTune>> Snapshot()
        {
            lock (s_lock)
            {
                EnsureLoaded();
                var list = new List<KeyValuePair<string, PhantomTune>>(s_overrides);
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
                File.WriteAllText(path, PhantomTuningJson.Serialize(s_overrides, s_hidden), s_utf8NoBom);
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogInfo("[PhantomTune] saved " + s_overrides.Count + " override(s) to " + path);
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[PhantomTune] save failed: " + e.Message);
            }
        }
    }
}
