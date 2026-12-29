using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DouluoDalu
{
    // M7-05 齿轮：武魂唤出声音 / 亮相摆动作的每兽自定义选择（纯数据，零 Unity 依赖，离线可测）。
    // 名字口径：SndName / PoseName 空串 = 自动（沿用现有 PhantomRules.PickRoarClip / PickAttackTrigger 自动选型）。
    public readonly struct PhantomChoice
    {
        public readonly string SndName;   // 所选声音 clip 名（空 = 自动）
        public readonly string PoseName;  // 所选 pose trigger 名（空 = 自动）

        public PhantomChoice(string sndName, string poseName)
        {
            SndName = sndName ?? "";
            PoseName = poseName ?? "";
        }

        public static PhantomChoice Default { get { return new PhantomChoice("", ""); } }

        public bool IsAutoSnd { get { return string.IsNullOrEmpty(SndName); } }
        public bool IsAutoPose { get { return string.IsNullOrEmpty(PoseName); } }
        public bool IsDefault { get { return IsAutoSnd && IsAutoPose; } }
    }

    // M7-05 齿轮：选择索引 <-> ZDO 字节编解码（纯函数，离线可测）。
    // 字节口径：0 = 自动哨兵（与 ZDO GetInt 缺省一致，旧端/无字段自然回落自动）；1..255 = 排序名表索引 + 1。
    // 跨端确定性：排序名表由同一 prefab 的真实 clip/trigger 枚举 + Ordinal 排序得到，双端一致。
    public static class PhantomChoiceCodec
    {
        public const int AutoWireByte = 0;

        // 索引 -> 字节：负（自动）→0；>254 越界收敛到 255（钳制，不产出超字节）。
        public static int EncodeIndex(int index)
        {
            if (index < 0) return 0;
            if (index > 254) return 255;
            return index + 1;
        }

        // 字节 -> 索引：<=0（自动/缺省）→ -1（自动）；否则 byte-1。
        public static int DecodeIndex(int wireByte)
        {
            if (wireByte <= 0) return -1;
            return wireByte - 1;
        }

        // 越界回退默认：字节 0（自动）或索引 >= count（名表变化越界）均回落 -1（自动）。
        public static int ResolveIndex(int wireByte, int count)
        {
            if (wireByte <= 0) return -1;
            int idx = wireByte - 1;
            if (count <= 0 || idx >= count) return -1;
            return idx;
        }

        // 排序名表内查名 -> 索引（Ordinal 精确匹配；空名/未命中返回 -1 自动）。
        public static int IndexInList(IList<string> sortedNames, string name)
        {
            if (sortedNames == null || string.IsNullOrEmpty(name)) return -1;
            for (int i = 0; i < sortedNames.Count; i++)
            {
                if (string.Equals(sortedNames[i], name, StringComparison.Ordinal)) return i;
            }
            return -1;
        }
    }

    // M7-05 齿轮：phantom-choice.json 极简 JSON 编解码（纯函数，离线可测，零外部依赖）。
    // 固定 schema：
    //   { "version": 1, "overrides": { "S04": { "snd": "sfx_dragon_roar", "pose": "attack1" } } }
    // snd/pose 为字符串（clip 名 / trigger 名），空串 = 自动。只读写本 schema；
    // 坏文件/坏结构由 TryParse 返回 false，调用方（PhantomChoiceStore）回落空覆盖不崩。
    public static class PhantomChoiceJson
    {
        public const int Version = 1;

        // 序列化：按键输入顺序写出；空名条目跳过（自动不落盘垃圾）；写 UTF-8 无 BOM 由调用方负责。
        public static string Serialize(IEnumerable<KeyValuePair<string, PhantomChoice>> overrides)
        {
            var sb = new StringBuilder();
            sb.Append("{\n  \"version\": ").Append(Version).Append(",\n  \"overrides\": {");
            bool first = true;
            if (overrides != null)
            {
                foreach (var kv in overrides)
                {
                    if (string.IsNullOrEmpty(kv.Key)) continue;
                    if (kv.Value.IsDefault) continue;
                    if (!first) sb.Append(',');
                    first = false;
                    sb.Append('\n').Append("    ").Append(EscapeString(kv.Key))
                      .Append(": { \"snd\": ").Append(EscapeString(kv.Value.SndName))
                      .Append(", \"pose\": ").Append(EscapeString(kv.Value.PoseName)).Append(" }");
                }
            }
            if (!first) sb.Append('\n').Append("  ");
            sb.Append("}\n}\n");
            return sb.ToString();
        }

        // 反序列化：空输入/结构坏/类型错 → 返回 false 且不写 out（调用方回落空覆盖）。
        // 读出的 snd/pose 原样保留（空串 = 自动），不在此做名表校验（名表校验发生在宿主层索引导出时）。
        public static bool TryParse(string json, out Dictionary<string, PhantomChoice> overrides)
        {
            overrides = null;
            if (string.IsNullOrEmpty(json)) return false;
            var p = new Parser(json);
            Dictionary<string, PhantomChoice> result;
            if (!p.TryParseRoot(out result)) return false;
            overrides = result;
            return true;
        }

        private static string EscapeString(string s)
        {
            if (s == null) return "\"\"";
            var sb = new StringBuilder(s.Length + 2);
            sb.Append('"');
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
            return sb.ToString();
        }

        // 手写递归下降解析器（仅本 schema：对象/字符串/数字/布尔/null；不依赖外部库）。
        private sealed class Parser
        {
            private readonly string m_s;
            private int m_i;

            public Parser(string s) { m_s = s; m_i = 0; }

            public bool TryParseRoot(out Dictionary<string, PhantomChoice> overrides)
            {
                overrides = null;
                SkipWs();
                if (!Consume('{')) return false;
                Dictionary<string, PhantomChoice> result = null;
                for (;;)
                {
                    SkipWs();
                    if (Consume('}')) break;
                    string key = ReadString();
                    if (key == null) return false;
                    SkipWs();
                    if (!Consume(':')) return false;
                    SkipWs();
                    if (key == "version")
                    {
                        double v;
                        if (!ReadNumber(out v)) return false;
                        // version 只读，不强制校验（向前兼容）
                    }
                    else if (key == "overrides")
                    {
                        if (!ParseOverrides(out result)) return false;
                    }
                    else
                    {
                        if (!SkipValue()) return false;
                    }
                    SkipWs();
                    if (Consume('}')) break;
                    if (!Consume(',')) return false;
                }
                SkipWs();
                if (m_i != m_s.Length) return false; // 尾随垃圾 → 坏文件
                overrides = result ?? new Dictionary<string, PhantomChoice>(StringComparer.OrdinalIgnoreCase);
                return true;
            }

            private bool ParseOverrides(out Dictionary<string, PhantomChoice> result)
            {
                result = new Dictionary<string, PhantomChoice>(StringComparer.OrdinalIgnoreCase);
                if (!Consume('{')) return false;
                for (;;)
                {
                    SkipWs();
                    if (Consume('}')) break;
                    string soulId = ReadString();
                    if (soulId == null) return false;
                    SkipWs();
                    if (!Consume(':')) return false;
                    PhantomChoice choice;
                    if (!ParseChoice(out choice)) return false;
                    if (!string.IsNullOrEmpty(soulId)) result[soulId] = choice;
                    SkipWs();
                    if (Consume('}')) break;
                    if (!Consume(',')) return false;
                }
                return true;
            }

            private bool ParseChoice(out PhantomChoice choice)
            {
                choice = PhantomChoice.Default;
                if (!Consume('{')) return false;
                string snd = "", pose = "";
                for (;;)
                {
                    SkipWs();
                    if (Consume('}')) break;
                    string key = ReadString();
                    if (key == null) return false;
                    SkipWs();
                    if (!Consume(':')) return false;
                    SkipWs();
                    string val = ReadString();
                    if (val == null) return false;
                    if (key == "snd") snd = val;
                    else if (key == "pose") pose = val;
                    // 未知键容忍（向前兼容）
                    SkipWs();
                    if (Consume('}')) break;
                    if (!Consume(',')) return false;
                }
                choice = new PhantomChoice(snd, pose);
                return true;
            }

            private void SkipWs()
            {
                while (m_i < m_s.Length && (m_s[m_i] == ' ' || m_s[m_i] == '\t' || m_s[m_i] == '\n' || m_s[m_i] == '\r')) m_i++;
            }

            private bool Consume(char c)
            {
                SkipWs();
                if (m_i < m_s.Length && m_s[m_i] == c) { m_i++; return true; }
                return false;
            }

            private string ReadString()
            {
                SkipWs();
                if (m_i >= m_s.Length || m_s[m_i] != '"') return null;
                m_i++;
                var sb = new StringBuilder();
                while (m_i < m_s.Length)
                {
                    char c = m_s[m_i++];
                    if (c == '"') return sb.ToString();
                    if (c == '\\')
                    {
                        if (m_i >= m_s.Length) return null;
                        char e = m_s[m_i++];
                        switch (e)
                        {
                            case '"': sb.Append('"'); break;
                            case '\\': sb.Append('\\'); break;
                            case '/': sb.Append('/'); break;
                            case 'n': sb.Append('\n'); break;
                            case 'r': sb.Append('\r'); break;
                            case 't': sb.Append('\t'); break;
                            case 'u':
                                if (m_i + 4 > m_s.Length) return null;
                                string hex = m_s.Substring(m_i, 4);
                                m_i += 4;
                                int cp;
                                if (!int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out cp)) return null;
                                sb.Append((char)cp);
                                break;
                            default: return null;
                        }
                    }
                    else
                    {
                        sb.Append(c);
                    }
                }
                return null; // 未闭合
            }

            private bool ReadNumber(out double v)
            {
                v = 0;
                SkipWs();
                int start = m_i;
                if (m_i < m_s.Length && (m_s[m_i] == '-' || m_s[m_i] == '+')) m_i++;
                bool any = false;
                while (m_i < m_s.Length && m_s[m_i] >= '0' && m_s[m_i] <= '9') { m_i++; any = true; }
                if (m_i < m_s.Length && m_s[m_i] == '.') { m_i++; while (m_i < m_s.Length && m_s[m_i] >= '0' && m_s[m_i] <= '9') { m_i++; any = true; } }
                if (m_i < m_s.Length && (m_s[m_i] == 'e' || m_s[m_i] == 'E'))
                {
                    m_i++;
                    if (m_i < m_s.Length && (m_s[m_i] == '-' || m_s[m_i] == '+')) m_i++;
                    while (m_i < m_s.Length && m_s[m_i] >= '0' && m_s[m_i] <= '9') { m_i++; any = true; }
                }
                if (!any) return false;
                string tok = m_s.Substring(start, m_i - start);
                if (!double.TryParse(tok, NumberStyles.Float, CultureInfo.InvariantCulture, out v)) return false;
                return true;
            }

            private bool SkipValue()
            {
                SkipWs();
                if (m_i >= m_s.Length) return false;
                char c = m_s[m_i];
                if (c == '{') return SkipObject();
                if (c == '[') return SkipArray();
                if (c == '"') return ReadString() != null;
                if (c == '-' || c == '+' || (c >= '0' && c <= '9'))
                {
                    double dummy;
                    return ReadNumber(out dummy);
                }
                if (m_s.Length - m_i >= 4 && m_s.Substring(m_i, 4) == "true") { m_i += 4; return true; }
                if (m_s.Length - m_i >= 5 && m_s.Substring(m_i, 5) == "false") { m_i += 5; return true; }
                if (m_s.Length - m_i >= 4 && m_s.Substring(m_i, 4) == "null") { m_i += 4; return true; }
                return false;
            }

            private bool SkipObject()
            {
                if (!Consume('{')) return false;
                for (;;)
                {
                    SkipWs();
                    if (Consume('}')) return true;
                    if (ReadString() == null) return false;
                    SkipWs();
                    if (!Consume(':')) return false;
                    if (!SkipValue()) return false;
                    SkipWs();
                    if (Consume('}')) return true;
                    if (!Consume(',')) return false;
                }
            }

            private bool SkipArray()
            {
                if (!Consume('[')) return false;
                for (;;)
                {
                    SkipWs();
                    if (Consume(']')) return true;
                    if (!SkipValue()) return false;
                    SkipWs();
                    if (Consume(']')) return true;
                    if (!Consume(',')) return false;
                }
            }
        }
    }

    // M7-05 齿轮r5：面板 sortingOrder 抬升（纯函数，离线可测，防 int 溢出）。
    // 齿轮r5 实锤：面板 canvas sortingOrder 560 被角色页（InventoryGui canvas）压住 73%。
    // 修法：运行时动态读 InventoryGui canvas 真实 sortingOrder（禁猜值），target = max(fallback, invGui + margin)。
    public static class PhantomChoiceSorting
    {
        public const int Margin = 50;       // 高于 InventoryGui canvas 的余量
        public const int Fallback = 560;    // InventoryGui 未就绪时的兜底（r3a 现有值，非猜 InventoryGui）
        public const int ModalDelta = 10;   // AlertModal 须高于 forge/PhantomChoicePanel 的额外余量（同序覆盖顺序不定）
        public const int PreviewBandDelta = ModalDelta * 3; // 预览卡独立最高带余量：forge gui+50 基础上 +30 = gui+80，恒高于 Picker/AlertModal 的 gui+60，勿撞 ModalDelta 保留带

        // target = max(fallback, invGuiSortingOrder + margin)；margin/fallback 负值收敛到 0；
        // 溢出（invGui + margin > int.MaxValue）收敛到 int.MaxValue，不产出负数回绕。
        public static int Raise(int invGuiSortingOrder, int margin, int fallback)
        {
            int m = margin < 0 ? 0 : margin;
            int f = fallback < 0 ? 0 : fallback;
            long target = (long)invGuiSortingOrder + m;
            if (target < f) target = f;
            if (target > int.MaxValue) target = int.MaxValue;
            return (int)target;
        }
    }
}
