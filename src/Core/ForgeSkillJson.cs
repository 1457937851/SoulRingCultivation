using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DouluoDalu
{
    // ============================================================================================
    // ForgeJsonValue：魂技工坊「五层模型」的 JSON 树（**verbatim 保真**，片 3b 规格 §0 稀疏策略）
    //
    // 为什么不是 SkillDefV3Json：现役内置库是「稀疏 + 键序 Ordinal + 单行」的最小键形态，
    // 不是 SkillDefV3Json.Serialize 的产物（那会无条件写全 72 键，+42522 个键实例）。
    // 本树的铁律：
    //   1) 解析后**保留每个值的原始 token 文本**（数字 `6.0` 与 `6`、字符串的原始转义都不归一），
    //      未改动的键重新写出时与输入逐字节相同；
    //   2) 对象键写出时按 Ordinal 升序（与 MiniJson.WriteObject 同一口径）—— 现役库本就是该键序，
    //      所以「解析→写出」对未改动条目是恒等变换；
    //   3) 零 catch（Gate b 棘轮）：全部失败走 `out string error` 返回。
    //
    // 本文件只做 JSON 语法层，不含任何工坊语义（语义在 ForgeSkillModel / ForgeSkillMigrator）。
    // ============================================================================================

    /// <summary>verbatim 保真的 JSON 值节点（不可变；构造后只读）。</summary>
    public sealed class ForgeJsonValue
    {
        public enum ValueKind
        {
            Object,
            Array,
            String,
            Number,
            Bool,
            Null
        }

        private static readonly List<KeyValuePair<string, ForgeJsonValue>> s_noMembers = new List<KeyValuePair<string, ForgeJsonValue>>(0);
        private static readonly List<ForgeJsonValue> s_noItems = new List<ForgeJsonValue>(0);

        private readonly ValueKind _kind;
        private readonly List<KeyValuePair<string, ForgeJsonValue>> _members;
        private readonly List<ForgeJsonValue> _items;
        private readonly string _raw;
        private readonly string _text;
        private readonly bool _bool;

        private ForgeJsonValue(
            ValueKind kind,
            List<KeyValuePair<string, ForgeJsonValue>> members,
            List<ForgeJsonValue> items,
            string raw,
            string text,
            bool boolValue)
        {
            _kind = kind;
            _members = members ?? s_noMembers;
            _items = items ?? s_noItems;
            _raw = raw;
            _text = text;
            _bool = boolValue;
        }

        public ValueKind Kind { get { return _kind; } }

        /// <summary>对象成员数 / 数组元素数（标量返回 0）。</summary>
        public int Count { get { return _kind == ValueKind.Object ? _members.Count : (_kind == ValueKind.Array ? _items.Count : 0); } }

        /// <summary>对象成员（声明序；未排序）。非对象返回空表。</summary>
        public List<KeyValuePair<string, ForgeJsonValue>> Members { get { return _members; } }

        /// <summary>数组元素（声明序）。非数组返回空表。</summary>
        public List<ForgeJsonValue> Items { get { return _items; } }

        /// <summary>字符串的解码值（非字符串返回 null）。</summary>
        public string Text { get { return _text; } }

        /// <summary>布尔值（非布尔返回 false）。</summary>
        public bool BoolValue { get { return _bool; } }

        // ---- 构造 ----

        public static ForgeJsonValue NewObject()
        {
            return new ForgeJsonValue(ValueKind.Object, new List<KeyValuePair<string, ForgeJsonValue>>(), null, null, null, false);
        }

        public static ForgeJsonValue NewObject(List<KeyValuePair<string, ForgeJsonValue>> members)
        {
            return new ForgeJsonValue(ValueKind.Object, members, null, null, null, false);
        }

        public static ForgeJsonValue NewArray()
        {
            return new ForgeJsonValue(ValueKind.Array, null, new List<ForgeJsonValue>(), null, null, false);
        }

        public static ForgeJsonValue NewArray(List<ForgeJsonValue> items)
        {
            return new ForgeJsonValue(ValueKind.Array, null, items, null, null, false);
        }

        /// <summary>按解码值构造字符串（raw 用与 MiniJson 同源的转义器生成）。</summary>
        public static ForgeJsonValue FromString(string text)
        {
            string value = text ?? "";
            return new ForgeJsonValue(ValueKind.String, null, null, MiniJson.Str(value), value, false);
        }

        /// <summary>按**原始 token** 构造字符串（解析用：`"a\\nb"` 的转义写法原样写回，真 verbatim）。</summary>
        public static ForgeJsonValue FromStringToken(string rawToken, string text)
        {
            return new ForgeJsonValue(ValueKind.String, null, null, rawToken ?? "\"\"", text ?? "", false);
        }

        /// <summary>按原始 token 构造数字（verbatim；例："6.0" 原样写回）。</summary>
        public static ForgeJsonValue FromNumberToken(string token)
        {
            return new ForgeJsonValue(ValueKind.Number, null, null, token ?? "0", null, false);
        }

        /// <summary>按数值构造数字（整数写整数形，其余 "R" Invariant；片 1 meta 缺省值一律走本方法）。</summary>
        public static ForgeJsonValue FromNumber(double value)
        {
            return FromNumberToken(FormatNumber(value));
        }

        public static ForgeJsonValue FromBool(bool value)
        {
            return new ForgeJsonValue(ValueKind.Bool, null, null, value ? "true" : "false", null, value);
        }

        public static ForgeJsonValue NewNull()
        {
            return new ForgeJsonValue(ValueKind.Null, null, null, "null", null, false);
        }

        /// <summary>数值 → token（整数不带小数点；其余 Invariant "R"）。迁移新增键的唯一数字格式单源。</summary>
        public static string FormatNumber(double value)
        {
            if (value == Math.Floor(value) && Math.Abs(value) < 1e15)
            {
                return ((long)value).ToString(CultureInfo.InvariantCulture);
            }
            return value.ToString("R", CultureInfo.InvariantCulture);
        }

        // ---- 读 ----

        /// <summary>取对象成员（缺键返回 null；非对象返回 null）。</summary>
        public ForgeJsonValue Member(string key)
        {
            if (_kind != ValueKind.Object || key == null) return null;
            for (int i = 0; i < _members.Count; i++)
            {
                if (string.Equals(_members[i].Key, key, StringComparison.Ordinal)) return _members[i].Value;
            }
            return null;
        }

        public bool Has(string key)
        {
            return Member(key) != null;
        }

        /// <summary>成员键表（对象声明序；非对象返回空表）。</summary>
        public List<string> MemberKeys()
        {
            var keys = new List<string>(_members.Count);
            for (int i = 0; i < _members.Count; i++) keys.Add(_members[i].Key);
            return keys;
        }

        public bool TryGetString(string key, out string value)
        {
            value = null;
            ForgeJsonValue v = Member(key);
            if (v == null || v.Kind != ValueKind.String) return false;
            value = v._text;
            return true;
        }

        public string StringOr(string key, string fallback)
        {
            string v;
            return TryGetString(key, out v) ? v : fallback;
        }

        /// <summary>本节点自身是否为数值（数字或字符串数字）—— 供袋/层直接用节点取值。</summary>
        public bool TryAsNumber(out double value)
        {
            value = 0;
            if (_kind == ValueKind.Number)
            {
                return double.TryParse(_raw, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
            }
            if (_kind == ValueKind.String)
            {
                return double.TryParse(_text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
            }
            return false;
        }

        /// <summary>
        /// 取数值：**同时接受数字与字符串数字**（现役库的 target_params / delivery_params 全部把数值写成字符串，
        /// 如 `"duration":"12"`，而 toggle/empower 块里是真数字 —— 读侧必须两种都吃）。
        /// </summary>
        public bool TryGetNumber(string key, out double value)
        {
            value = 0;
            ForgeJsonValue v = Member(key);
            if (v == null) return false;
            return v.TryAsNumber(out value);
        }

        public double NumberOr(string key, double fallback)
        {
            double v;
            return TryGetNumber(key, out v) ? v : fallback;
        }

        public int IntOr(string key, int fallback)
        {
            double v;
            if (!TryGetNumber(key, out v)) return fallback;
            return (int)Math.Round(v, MidpointRounding.AwayFromZero);
        }

        public bool TryGetBool(string key, out bool value)
        {
            value = false;
            ForgeJsonValue v = Member(key);
            if (v == null || v.Kind != ValueKind.Bool) return false;
            value = v._bool;
            return true;
        }

        public bool BoolOr(string key, bool fallback)
        {
            bool v;
            return TryGetBool(key, out v) ? v : fallback;
        }

        // ---- 建（迁移期在克隆体上改，不改源树） ----

        /// <summary>写对象成员（同键覆盖并保位，缺键追加；非对象抛 InvalidOperation）。</summary>
        public ForgeJsonValue Set(string key, ForgeJsonValue value)
        {
            if (_kind != ValueKind.Object) throw new InvalidOperationException("只有对象节点可以 Set（实际 " + _kind + "）");
            for (int i = 0; i < _members.Count; i++)
            {
                if (string.Equals(_members[i].Key, key, StringComparison.Ordinal))
                {
                    _members[i] = new KeyValuePair<string, ForgeJsonValue>(key, value);
                    return this;
                }
            }
            _members.Add(new KeyValuePair<string, ForgeJsonValue>(key, value));
            return this;
        }

        public ForgeJsonValue SetString(string key, string text)
        {
            return Set(key, FromString(text));
        }

        public ForgeJsonValue SetNumber(string key, double value)
        {
            return Set(key, FromNumber(value));
        }

        public ForgeJsonValue SetBool(string key, bool value)
        {
            return Set(key, FromBool(value));
        }

        /// <summary>稀疏写数字：与缺省相等（含缺键）⇒ 不写。</summary>
        public ForgeJsonValue SetNumberIfNotDefault(string key, double value, double defaultValue)
        {
            if (value == defaultValue) return this;
            return SetNumber(key, value);
        }

        /// <summary>稀疏写字符串：与缺省相等（含缺键）⇒ 不写。</summary>
        public ForgeJsonValue SetStringIfNotDefault(string key, string value, string defaultValue)
        {
            if (string.Equals(value ?? "", defaultValue ?? "", StringComparison.Ordinal)) return this;
            return SetString(key, value);
        }

        /// <summary>删对象成员（不存在返回 false）。</summary>
        public bool Remove(string key)
        {
            if (_kind != ValueKind.Object) return false;
            for (int i = 0; i < _members.Count; i++)
            {
                if (string.Equals(_members[i].Key, key, StringComparison.Ordinal))
                {
                    _members.RemoveAt(i);
                    return true;
                }
            }
            return false;
        }

        /// <summary>对象成员按 Ordinal 升序重排（只用于**新建**对象；解析来的对象保持声明序 verbatim）。</summary>
        public void SortMembers()
        {
            if (_kind != ValueKind.Object) return;
            _members.Sort((a, b) => string.CompareOrdinal(a.Key, b.Key));
        }

        public ForgeJsonValue ArrayAdd(ForgeJsonValue item)
        {
            if (_kind != ValueKind.Array) throw new InvalidOperationException("只有数组节点可以 Add（实际 " + _kind + "）");
            _items.Add(item);
            return this;
        }

        /// <summary>深拷贝（迁移的「克隆步进」起点：源树一棵不动）。</summary>
        public ForgeJsonValue Clone()
        {
            switch (_kind)
            {
                case ValueKind.Object:
                    {
                        var members = new List<KeyValuePair<string, ForgeJsonValue>>(_members.Count);
                        for (int i = 0; i < _members.Count; i++)
                        {
                            members.Add(new KeyValuePair<string, ForgeJsonValue>(_members[i].Key, _members[i].Value.Clone()));
                        }
                        return new ForgeJsonValue(ValueKind.Object, members, null, null, null, false);
                    }
                case ValueKind.Array:
                    {
                        var items = new List<ForgeJsonValue>(_items.Count);
                        for (int i = 0; i < _items.Count; i++) items.Add(_items[i].Clone());
                        return new ForgeJsonValue(ValueKind.Array, null, items, null, null, false);
                    }
                default:
                    return new ForgeJsonValue(_kind, null, null, _raw, _text, _bool);
            }
        }

        // ---- 写 ----

        /// <summary>
        /// 序列化（对象成员按**声明序**写出 —— 现役库有 94 个嵌套对象并非 Ordinal 升序，
        /// 声明序才是真 verbatim；新建对象由 <see cref="SortMembers"/> 显式排成 Ordinal 升序）。
        /// </summary>
        public void WriteTo(StringBuilder sb)
        {
            switch (_kind)
            {
                case ValueKind.Object:
                    {
                        sb.Append('{');
                        for (int i = 0; i < _members.Count; i++)
                        {
                            if (i > 0) sb.Append(',');
                            MiniJson.Esc(_members[i].Key, sb);
                            sb.Append(':');
                            _members[i].Value.WriteTo(sb);
                        }
                        sb.Append('}');
                        return;
                    }
                case ValueKind.Array:
                    {
                        sb.Append('[');
                        for (int i = 0; i < _items.Count; i++)
                        {
                            if (i > 0) sb.Append(',');
                            _items[i].WriteTo(sb);
                        }
                        sb.Append(']');
                        return;
                    }
                default:
                    sb.Append(_raw);
                    return;
            }
        }

        public string ToJson()
        {
            var sb = new StringBuilder(256);
            WriteTo(sb);
            return sb.ToString();
        }

        /// <summary>
        /// 语义归一文本（M2「parse 后字段值相等」用）：对象键 Ordinal 升序、数字按**解析值**归一
        /// （`6.0` 与 `6` 相等）、字符串按**解码值**归一；与原始 token 文本无关。
        /// </summary>
        public void WriteCanonical(StringBuilder sb)
        {
            switch (_kind)
            {
                case ValueKind.Object:
                    {
                        var sorted = new List<KeyValuePair<string, ForgeJsonValue>>(_members);
                        sorted.Sort((a, b) => string.CompareOrdinal(a.Key, b.Key));
                        sb.Append('{');
                        for (int i = 0; i < sorted.Count; i++)
                        {
                            if (i > 0) sb.Append(',');
                            MiniJson.Esc(sorted[i].Key, sb);
                            sb.Append(':');
                            sorted[i].Value.WriteCanonical(sb);
                        }
                        sb.Append('}');
                        return;
                    }
                case ValueKind.Array:
                    {
                        sb.Append('[');
                        for (int i = 0; i < _items.Count; i++)
                        {
                            if (i > 0) sb.Append(',');
                            _items[i].WriteCanonical(sb);
                        }
                        sb.Append(']');
                        return;
                    }
                case ValueKind.Number:
                    {
                        double parsed;
                        if (double.TryParse(_raw, NumberStyles.Float, CultureInfo.InvariantCulture, out parsed))
                        {
                            sb.Append(FormatNumber(parsed));
                        }
                        else
                        {
                            sb.Append(_raw);
                        }
                        return;
                    }
                case ValueKind.String:
                    MiniJson.Esc(_text ?? "", sb);
                    return;
                default:
                    sb.Append(_raw);
                    return;
            }
        }

        public string ToCanonicalText()
        {
            var sb = new StringBuilder(256);
            WriteCanonical(sb);
            return sb.ToString();
        }
    }

    /// <summary>
    /// 定义库 JSON 读写（顶层 `{"skills":[…],"version":N}`，单行、UTF-8 无 BOM、无尾换行）。
    /// 与现役库文件逐字节同形（键序 Ordinal），不引入任何新的容器形态。
    /// </summary>
    public static class ForgeSkillJson
    {
        public const string SkillsKey = "skills";
        public const string VersionKey = "version";

        /// <summary>解析任意 JSON 值。失败返回 false 并给出行号无关的定位文案。</summary>
        public static bool TryParse(string text, out ForgeJsonValue value, out string error)
        {
            value = null;
            error = null;
            if (text == null)
            {
                error = "JSON 输入为空";
                return false;
            }

            var r = new MiniJsonReader(text);
            ForgeJsonValue parsed;
            if (!TryParseValue(text, r, out parsed, out error)) return false;
            r.SkipWs();
            if (r.Pos != r.Length)
            {
                error = "JSON 尾部有多余内容（位置 " + r.Pos.ToString(CultureInfo.InvariantCulture) + "）";
                return false;
            }
            value = parsed;
            return true;
        }

        /// <summary>解析定义库；`skills` 必须是数组，`version` 必须是整数。</summary>
        public static bool TryParseLibrary(string text, out List<ForgeJsonValue> defs, out int version, out string error)
        {
            defs = null;
            version = 0;
            error = null;

            ForgeJsonValue root;
            if (!TryParse(text, out root, out error)) return false;
            if (root.Kind != ForgeJsonValue.ValueKind.Object)
            {
                error = "定义库顶层必须是对象";
                return false;
            }
            ForgeJsonValue skills = root.Member(SkillsKey);
            if (skills == null || skills.Kind != ForgeJsonValue.ValueKind.Array)
            {
                error = "定义库缺少 `skills` 数组";
                return false;
            }
            ForgeJsonValue ver = root.Member(VersionKey);
            if (ver == null || ver.Kind != ForgeJsonValue.ValueKind.Number)
            {
                error = "定义库缺少整数 `version`";
                return false;
            }
            version = root.IntOr(VersionKey, 0);

            var list = new List<ForgeJsonValue>(skills.Count);
            for (int i = 0; i < skills.Items.Count; i++)
            {
                ForgeJsonValue def = skills.Items[i];
                if (def.Kind != ForgeJsonValue.ValueKind.Object)
                {
                    error = "第 " + (i + 1).ToString(CultureInfo.InvariantCulture) + " 条定义不是对象";
                    return false;
                }
                list.Add(def);
            }
            defs = list;
            return true;
        }

        /// <summary>序列化定义库（单行、Ordinal 键序、无尾换行）。</summary>
        public static string SerializeLibrary(IReadOnlyList<ForgeJsonValue> defs, int version)
        {
            if (defs == null) throw new ArgumentNullException("defs");
            var sb = new StringBuilder(1024);
            sb.Append("{\"").Append(SkillsKey).Append("\":[");
            for (int i = 0; i < defs.Count; i++)
            {
                if (i > 0) sb.Append(',');
                defs[i].WriteTo(sb);
            }
            sb.Append("],\"").Append(VersionKey).Append("\":").Append(version.ToString(CultureInfo.InvariantCulture)).Append('}');
            return sb.ToString();
        }

        // ---- 递归下降（零异常；字符串/数字保留原始 token） ----

        private static bool TryParseValue(string src, MiniJsonReader r, out ForgeJsonValue value, out string error)
        {
            value = null;
            error = null;
            r.SkipWs();
            int start = r.Pos;
            if (r.Pos >= r.Length)
            {
                error = "JSON 意外结束";
                return false;
            }
            if (r.Peek('{')) return TryParseObject(src, r, out value, out error);
            if (r.Peek('[')) return TryParseArray(src, r, out value, out error);
            if (r.Peek('"'))
            {
                string text;
                if (!r.ReadString(out text))
                {
                    error = r.Error;
                    return false;
                }
                // 原始 token（含引号与全部转义写法）整段保留 ⇒ 未改动字符串逐字节写回。
                value = ForgeJsonValue.FromStringToken(src.Substring(start, r.Pos - start), text);
                return true;
            }
            if (r.Peek('t') || r.Peek('f'))
            {
                bool b;
                if (!r.ReadBool(out b))
                {
                    error = r.Error;
                    return false;
                }
                value = ForgeJsonValue.FromBool(b);
                return true;
            }
            if (r.Peek('n'))
            {
                if (!r.SkipValue())
                {
                    error = r.Error;
                    return false;
                }
                value = ForgeJsonValue.NewNull();
                return true;
            }
            // 数字
            if (!r.SkipValue())
            {
                error = r.Error;
                return false;
            }
            value = ForgeJsonValue.FromNumberToken(src.Substring(start, r.Pos - start));
            return true;
        }

        private static bool TryParseObject(string src, MiniJsonReader r, out ForgeJsonValue value, out string error)
        {
            value = null;
            error = null;
            if (!r.Expect('{'))
            {
                error = r.Error;
                return false;
            }
            var members = new List<KeyValuePair<string, ForgeJsonValue>>();
            r.SkipWs();
            if (r.Peek('}'))
            {
                r.Advance();
                value = ForgeJsonValue.NewObject(members);
                return true;
            }
            while (true)
            {
                string key;
                if (!r.ReadString(out key))
                {
                    error = r.Error;
                    return false;
                }
                if (!r.Expect(':'))
                {
                    error = r.Error;
                    return false;
                }
                ForgeJsonValue child;
                if (!TryParseValue(src, r, out child, out error)) return false;
                members.Add(new KeyValuePair<string, ForgeJsonValue>(key, child));
                r.SkipWs();
                if (r.Peek(','))
                {
                    r.Advance();
                    continue;
                }
                if (r.Peek('}'))
                {
                    r.Advance();
                    value = ForgeJsonValue.NewObject(members);
                    return true;
                }
                error = "JSON 对象未正确闭合";
                return false;
            }
        }

        private static bool TryParseArray(string src, MiniJsonReader r, out ForgeJsonValue value, out string error)
        {
            value = null;
            error = null;
            if (!r.Expect('['))
            {
                error = r.Error;
                return false;
            }
            var items = new List<ForgeJsonValue>();
            r.SkipWs();
            if (r.Peek(']'))
            {
                r.Advance();
                value = ForgeJsonValue.NewArray(items);
                return true;
            }
            while (true)
            {
                ForgeJsonValue child;
                if (!TryParseValue(src, r, out child, out error)) return false;
                items.Add(child);
                r.SkipWs();
                if (r.Peek(','))
                {
                    r.Advance();
                    continue;
                }
                if (r.Peek(']'))
                {
                    r.Advance();
                    value = ForgeJsonValue.NewArray(items);
                    return true;
                }
                error = "JSON 数组未正确闭合";
                return false;
            }
        }
    }
}
