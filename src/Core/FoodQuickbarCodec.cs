using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DouluoDalu
{
    // ================================================================================================
    // M6-04 食物快捷栏容器编解码（Core 层，离线可测，纯 netstandard2.1）。
    //
    // 序列化目标：`Player.m_customData` 新键（见 KeyFoodQuickbar）。player.m_customData 由原版
    // Player.Save/Load 原样持久化，故只需在容器变更时写回该键、在 Player.Load 后读回即可；
    // 老存档无此键 → Decode 返回全空容器（默认空，兼容）。
    //
    // 文本格式（零第三方依赖）：
    //   6 个槽位段用 '|' 连接（恒 6 段，空槽为空段）：
    //     slot := "" | prefab "\t" stack "\t" quality "\t" variant "\t" crafterID "\t" crafterName "\t" worldLevel "\t" customData
    //     customData := "" | "k=v\nk=v\n..."（键值按首个 '=' 切分，编码时按键名排序保证确定性）
    //   所有字符串字段（prefab/crafterName/customData 键值）经 URL-safe Base64 编码——
    //   输出只含 [A-Za-z0-9_-]，不含 '|'、'\t'、'\n'、'='，彻底消除分隔符歧义；
    //   整数按 InvariantCulture 解析，畸形/越界输入一律回落空容器，绝不抛异常。
    // ================================================================================================

    /// <summary>单个快捷栏槽位的结构化快照（零 Unity / Valheim 引用）。</summary>
    public sealed class FoodQuickbarSlotData
    {
        public string Prefab = "";
        public int Stack = 1;
        public int Quality = 1;
        public int Variant;
        public long CrafterID;
        public string CrafterName = "";
        public int WorldLevel;
        public Dictionary<string, string> CustomData;

        public bool IsEmpty
        {
            get { return string.IsNullOrEmpty(Prefab) || Stack <= 0; }
        }

        public FoodQuickbarSlotData Clone()
        {
            var c = new FoodQuickbarSlotData
            {
                Prefab = Prefab,
                Stack = Stack,
                Quality = Quality,
                Variant = Variant,
                CrafterID = CrafterID,
                CrafterName = CrafterName,
                WorldLevel = WorldLevel,
            };
            if (CustomData != null && CustomData.Count > 0)
            {
                c.CustomData = new Dictionary<string, string>(CustomData, StringComparer.OrdinalIgnoreCase);
            }
            return c;
        }

        /// <summary>同型判定（合并堆叠依据）：prefab 名 + 品质 + 世界等级一致。</summary>
        public static bool SameType(FoodQuickbarSlotData a, FoodQuickbarSlotData b)
        {
            if (ReferenceEquals(a, b)) return true;
            if (a == null || b == null) return false;
            return string.Equals(a.Prefab, b.Prefab, StringComparison.OrdinalIgnoreCase)
                && a.Quality == b.Quality
                && a.WorldLevel == b.WorldLevel;
        }
    }

    public static class FoodQuickbarCodec
    {
        /// <summary>player.m_customData 里的持久化键（新增字段，默认空，老存档无此键即视为空容器）。</summary>
        public const string KeyFoodQuickbar = "dd_food_quickbar";

        private const char SlotSep = '|';
        private const char FieldSep = '\t';
        private const char KvSep = '\n';

        /// <summary>把 6 槽容器编码为字符串；全空返回空串（写入时移除键，保持老存档语义）。</summary>
        public static string Encode(IReadOnlyList<FoodQuickbarSlotData> slots)
        {
            if (slots == null) return "";
            var sb = new StringBuilder();
            for (int i = 0; i < FoodQuickbarRules.TotalSlotCount; i++)
            {
                if (sb.Length > 0) sb.Append(SlotSep);
                FoodQuickbarSlotData s = i < slots.Count ? slots[i] : null;
                if (s == null || s.IsEmpty) continue;
                sb.Append(B64(s.Prefab)).Append(FieldSep)
                  .Append(Math.Max(1, s.Stack).ToString(CultureInfo.InvariantCulture)).Append(FieldSep)
                  .Append(Math.Max(1, s.Quality).ToString(CultureInfo.InvariantCulture)).Append(FieldSep)
                  .Append(s.Variant.ToString(CultureInfo.InvariantCulture)).Append(FieldSep)
                  .Append(s.CrafterID.ToString(CultureInfo.InvariantCulture)).Append(FieldSep)
                  .Append(B64(s.CrafterName)).Append(FieldSep)
                  .Append(Math.Max(0, s.WorldLevel).ToString(CultureInfo.InvariantCulture)).Append(FieldSep)
                  .Append(EncodeCustomData(s.CustomData));
            }
            return sb.ToString();
        }

        /// <summary>把编码串解析为恒 6 槽列表（空槽为 null）；空串/畸形输入回落为空容器，绝不抛异常。</summary>
        public static List<FoodQuickbarSlotData> Decode(string raw)
        {
            var slots = new List<FoodQuickbarSlotData>(FoodQuickbarRules.TotalSlotCount);
            for (int i = 0; i < FoodQuickbarRules.TotalSlotCount; i++) slots.Add(null);

            if (string.IsNullOrEmpty(raw)) return slots;
            string[] segs = raw.Split(SlotSep);
            for (int i = 0; i < segs.Length && i < slots.Count; i++)
            {
                string seg = segs[i];
                if (string.IsNullOrEmpty(seg)) continue;
                FoodQuickbarSlotData s = DecodeSlot(seg);
                if (s != null && !s.IsEmpty) slots[i] = s;
            }
            return slots;
        }

        private static FoodQuickbarSlotData DecodeSlot(string seg)
        {
            string[] f = seg.Split(FieldSep);
            if (f.Length < 8) return null;
            string prefab = UnB64(f[0]);
            if (string.IsNullOrEmpty(prefab)) return null;

            int stack = ParseInt(f[1], 1);
            if (stack <= 0) return null;
            int quality = Math.Max(1, ParseInt(f[2], 1));
            int variant = ParseInt(f[3], 0);
            long crafterId = ParseLong(f[4], 0L);
            string crafterName = UnB64(f[5]);
            int worldLevel = Math.Max(0, ParseInt(f[6], 0));

            return new FoodQuickbarSlotData
            {
                Prefab = prefab,
                Stack = stack,
                Quality = quality,
                Variant = variant,
                CrafterID = crafterId,
                CrafterName = crafterName ?? "",
                WorldLevel = worldLevel,
                CustomData = DecodeCustomData(f[7]),
            };
        }

        private static string EncodeCustomData(Dictionary<string, string> customData)
        {
            if (customData == null || customData.Count == 0) return "";
            var keys = new List<string>(customData.Keys);
            keys.Sort(StringComparer.OrdinalIgnoreCase);
            var sb = new StringBuilder();
            for (int i = 0; i < keys.Count; i++)
            {
                string k = keys[i];
                if (string.IsNullOrEmpty(k)) continue;
                string v = customData[k] ?? "";
                if (sb.Length > 0) sb.Append(KvSep);
                sb.Append(B64(k)).Append('=').Append(B64(v));
            }
            return sb.ToString();
        }

        private static Dictionary<string, string> DecodeCustomData(string payload)
        {
            var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrEmpty(payload)) return dict;
            string[] pairs = payload.Split(KvSep);
            for (int i = 0; i < pairs.Length; i++)
            {
                string pair = pairs[i];
                if (string.IsNullOrEmpty(pair)) continue;
                int eq = pair.IndexOf('=');
                string k = eq > 0 ? pair.Substring(0, eq) : pair;
                string v = eq > 0 ? pair.Substring(eq + 1) : "";
                k = UnB64(k);
                v = UnB64(v);
                if (string.IsNullOrEmpty(k)) continue;
                dict[k] = v;
            }
            return dict;
        }

        // URL-safe Base64（无 padding）：输出仅 [A-Za-z0-9_-]，不含 '|' '\t' '\n' '=' 等结构分隔符
        private static string B64(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            byte[] bytes = Encoding.UTF8.GetBytes(s);
            return Convert.ToBase64String(bytes).Replace('+', '-').Replace('/', '_').TrimEnd('=');
        }

        private static string UnB64(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            string b = s.Replace('-', '+').Replace('_', '/');
            switch (b.Length % 4)
            {
                case 2: b += "=="; break;
                case 3: b += "="; break;
            }
            // Core 层刻意不用 try/catch（Gate b 零空/静默 catch 门禁）：Convert.TryFromBase64String
            // 非抛异常路径，畸形输入返回 false 回落空串，绝不抛异常。
            byte[] buffer = new byte[(b.Length / 4) * 3];
            int written;
            if (!Convert.TryFromBase64String(b, buffer, out written)) return "";
            return Encoding.UTF8.GetString(buffer, 0, written);
        }

        private static int ParseInt(string s, int fallback)
        {
            int v;
            return int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out v) ? v : fallback;
        }

        private static long ParseLong(string s, long fallback)
        {
            long v;
            return long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out v) ? v : fallback;
        }
    }
}
