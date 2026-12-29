using System;
using System.Collections.Generic;
using System.Globalization;

namespace DouluoDalu
{
    // ============================================================================================
    // B9（2026-12-18，mp-world-store spec §2.2 P6-a1 / §4.5 P9-a / B6 O2）：
    // 魂肴族 food 子对象（WorldProfileFoodKeys）的纯规则层——
    //   · 键族判据：固定键（WorldProfileFoodKeys.FixedKeys）/ 前缀族（dd_food_cd_until:）；
    //     生效态强权威（KeyActiveFoods）/ 冷却弱权威（其余键，P9-a 同族）；
    //   · 客户端 player.m_customData <-> 世界档案 entry.Food 双向投影（不并入 S1 15 键）；
    //   · 弱权威冷却映射的参数校验（键白名单 / 非负有限时间戳 / 前缀条目数上限）。
    // 零 catch / 零线程（新文件 Gate b 额度 0，spec §2.6 单线程前提）。
    // ============================================================================================
    public static class WorldFoodProfileRules
    {
        /// <summary>前缀族冷却条目上限（配方共 5 条，16 为防御上界；超出即拒，防无界膨胀）。</summary>
        public const int MaxCooldownEntries = 16;

        /// <summary>生效态文本上限（正常 3 条主食编码 ~200 字符；防御上界）。</summary>
        public const int MaxActiveFoodsLength = 4096;

        public static bool IsPrefixKey(string key)
        {
            return key != null && key.StartsWith(SoulFoodCodec.KeyElixirCdPrefix, StringComparison.Ordinal);
        }

        public static bool IsFixedKey(string key)
        {
            if (key == null) return false;
            for (int i = 0; i < WorldProfileFoodKeys.FixedKeys.Length; i++)
                if (string.Equals(WorldProfileFoodKeys.FixedKeys[i], key, StringComparison.Ordinal)) return true;
            return false;
        }

        public static bool IsFoodKey(string key)
        {
            return IsFixedKey(key) || IsPrefixKey(key);
        }

        /// <summary>生效态键（强权威，D15 跨会话持久）。</summary>
        public static bool IsStrongKey(string key)
        {
            return string.Equals(key, WorldProfileFoodKeys.KeyActiveFoods, StringComparison.Ordinal);
        }

        /// <summary>冷却键（弱权威，P9-a：本地执行 + 周期上报 + 服务器域夹取）。</summary>
        public static bool IsCooldownKey(string key)
        {
            return IsFoodKey(key) && !IsStrongKey(key);
        }

        /// <summary>冷却映射允许键：单值 2 个 + 留痕 1 个 + 前缀族。</summary>
        public static bool IsAllowedCooldownKey(string key)
        {
            if (key == null) return false;
            if (string.Equals(key, WorldProfileFoodKeys.KeyElixirReadyAt, StringComparison.Ordinal)) return true;
            if (string.Equals(key, WorldProfileFoodKeys.KeyMeadWindowEndsAt, StringComparison.Ordinal)) return true;
            if (string.Equals(key, WorldProfileFoodKeys.KeyCdWorldUid, StringComparison.Ordinal)) return true;
            return IsPrefixKey(key);
        }

        /// <summary>规范化 food 映射：4 个固定键恒存在（缺省 ""）；前缀族只保留非空值条目。</summary>
        public static Dictionary<string, string> Normalize(IDictionary<string, string> food)
        {
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int i = 0; i < WorldProfileFoodKeys.FixedKeys.Length; i++)
            {
                string key = WorldProfileFoodKeys.FixedKeys[i];
                string v = "";
                if (food != null) food.TryGetValue(key, out v);
                map[key] = v ?? "";
            }
            if (food != null)
            {
                foreach (KeyValuePair<string, string> kv in food)
                {
                    if (!IsPrefixKey(kv.Key)) continue;
                    if (string.IsNullOrEmpty(kv.Value)) continue;
                    map[kv.Key] = kv.Value;
                }
            }
            return map;
        }

        /// <summary>从角色侧 m_customData 抽取魂肴族键（固定 4 键 + 前缀族非空条目），返回规范化映射。</summary>
        public static Dictionary<string, string> ExtractFromCustomData(IDictionary<string, string> customData)
        {
            var raw = new Dictionary<string, string>(StringComparer.Ordinal);
            if (customData != null)
            {
                foreach (KeyValuePair<string, string> kv in customData)
                {
                    if (IsFoodKey(kv.Key)) raw[kv.Key] = kv.Value ?? "";
                }
            }
            return Normalize(raw);
        }

        public static bool MapsEqual(IDictionary<string, string> left, IDictionary<string, string> right)
        {
            Dictionary<string, string> a = Normalize(left);
            Dictionary<string, string> b = Normalize(right);
            if (a.Count != b.Count) return false;
            foreach (KeyValuePair<string, string> kv in a)
            {
                string other;
                if (!b.TryGetValue(kv.Key, out other)) return false;
                if (!string.Equals(kv.Value, other, StringComparison.Ordinal)) return false;
            }
            return true;
        }

        public static bool StrongEquals(IDictionary<string, string> left, IDictionary<string, string> right)
        {
            string a = "";
            string b = "";
            if (left != null) left.TryGetValue(WorldProfileFoodKeys.KeyActiveFoods, out a);
            if (right != null) right.TryGetValue(WorldProfileFoodKeys.KeyActiveFoods, out b);
            return string.Equals(a ?? "", b ?? "", StringComparison.Ordinal);
        }

        public static bool CooldownEquals(IDictionary<string, string> left, IDictionary<string, string> right)
        {
            Dictionary<string, string> a = CooldownsOnly(Normalize(left));
            Dictionary<string, string> b = CooldownsOnly(Normalize(right));
            if (a.Count != b.Count) return false;
            foreach (KeyValuePair<string, string> kv in a)
            {
                string other;
                if (!b.TryGetValue(kv.Key, out other)) return false;
                if (!string.Equals(kv.Value, other, StringComparison.Ordinal)) return false;
            }
            return true;
        }

        /// <summary>只取冷却键（非空值；生效态键不出现）——弱权威上报载荷与比较用。</summary>
        public static Dictionary<string, string> CooldownsOnly(IDictionary<string, string> food)
        {
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            if (food == null) return map;
            foreach (KeyValuePair<string, string> kv in food)
            {
                if (!IsCooldownKey(kv.Key)) continue;
                if (string.IsNullOrEmpty(kv.Value)) continue;
                map[kv.Key] = kv.Value;
            }
            return map;
        }

        /// <summary>
        /// 把权威 food 映射投影到角色侧 m_customData：生效态（强）恒覆盖；
        /// preserveCooldowns=true（强 ack / 回滚，B5 需改 A 同口径）时**不动本地冷却键**（弱权威本地执行）；
        /// false（ProfileSync / 首次载入 / 服务器本机加载）时全量覆盖冷却键（先删旧键再写服务器值）。
        /// </summary>
        public static void ApplyToCustomData(IDictionary<string, string> customData,
                                             IDictionary<string, string> food, bool preserveCooldowns)
        {
            if (customData == null || customData.IsReadOnly) return;
            Dictionary<string, string> norm = Normalize(food);
            customData[WorldProfileFoodKeys.KeyActiveFoods] = norm[WorldProfileFoodKeys.KeyActiveFoods];
            if (preserveCooldowns) return;
            var remove = new List<string>();
            foreach (KeyValuePair<string, string> kv in customData)
            {
                if (IsCooldownKey(kv.Key)) remove.Add(kv.Key);
            }
            for (int i = 0; i < remove.Count; i++) customData.Remove(remove[i]);
            foreach (KeyValuePair<string, string> kv in norm)
            {
                if (!IsCooldownKey(kv.Key)) continue;
                if (string.IsNullOrEmpty(kv.Value)) continue;
                customData[kv.Key] = kv.Value;
            }
        }

        /// <summary>把 source 规范化后整体写入 target</summary>
        public static void CopyInto(IDictionary<string, string> target, IDictionary<string, string> source)
        {
            if (target == null) return;
            Dictionary<string, string> norm = Normalize(source);
            target.Clear();
            foreach (KeyValuePair<string, string> kv in norm) target[kv.Key] = kv.Value;
        }

        private static bool IsValidCooldownValue(string raw, out string error)
        {
            error = null;
            if (string.IsNullOrEmpty(raw)) return true;
            float parsed;
            if (!float.TryParse(raw.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out parsed)
                || float.IsNaN(parsed) || float.IsInfinity(parsed) || parsed < 0f)
            {
                error = "魂肴冷却时间戳不是非负有限数字";
                return false;
            }
            return true;
        }

        /// <summary>弱权威冷却映射校验（键白名单 + 非负有限时间戳 + 前缀条目数 ≤ MaxCooldownEntries）。</summary>
        public static bool TryBuildCooldownMap(string json, out Dictionary<string, string> map, out string error)
        {
            map = new Dictionary<string, string>(StringComparer.Ordinal);
            error = null;
            Dictionary<string, string> raw;
            if (!WorldMutationWire.TryParseStringMap(json ?? "", out raw) || raw == null)
            {
                error = "魂肴冷却映射不是合法 JSON 对象";
                return false;
            }
            int prefixCount = 0;
            foreach (KeyValuePair<string, string> kv in raw)
            {
                if (!IsAllowedCooldownKey(kv.Key))
                {
                    error = "魂肴冷却键不在允许集合";
                    return false;
                }
                string v = kv.Value ?? "";
                if (!IsValidCooldownValue(v, out error)) return false;
                if (IsPrefixKey(kv.Key))
                {
                    prefixCount++;
                    if (prefixCount > MaxCooldownEntries)
                    {
                        error = "魂肴冷却条目过多";
                        return false;
                    }
                }
                map[kv.Key] = v;
            }
            return true;
        }
    }
}
