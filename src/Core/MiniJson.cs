using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DouluoDalu
{
    // ============================================================================================
    // MiniJson：M8 JSON 单一真源（零第三方依赖、零异常、零 catch）。
    // 供 SkillDefV3Json（定义）与 SkillDefV3TemplateJson（模板包装）复用，收口两套手写 reader/writer 的行为分叉。
    // 规范化口径：对象键 Ordinal 升序（spec §5.1）；数字 InvariantCulture；字符串全转义。
    // 注意：PhantomRules / PhantomChoiceRules 的旧 reader 不在本片统一（M7 相关，记债 M8 后期）。
    // ============================================================================================

    /// <summary>极简 JSON 写入辅助（返回已序列化的 JSON 片段，或就地追加转义到 StringBuilder）。</summary>
    internal static class MiniJson
    {
        /// <summary>字符串字面量序列化（带引号 + 全转义；null 视为空串，与既有口径一致）。</summary>
        public static string Str(string s)
        {
            var sb = new StringBuilder((s == null ? 0 : s.Length) + 2);
            sb.Append('"');
            EscRaw(s ?? "", sb);
            sb.Append('"');
            return sb.ToString();
        }

        /// <summary>对象序列化：所有键 Ordinal 升序（spec §5.1 权威口径）。</summary>
        public static string WriteObject(List<KeyValuePair<string, string>> pairs)
        {
            pairs.Sort((a, b) => StringComparer.Ordinal.Compare(a.Key, b.Key));
            var sb = new StringBuilder(256);
            sb.Append('{');
            for (int i = 0; i < pairs.Count; i++)
            {
                if (i > 0) sb.Append(',');
                Esc(pairs[i].Key, sb);
                sb.Append(':');
                sb.Append(pairs[i].Value);
            }
            sb.Append('}');
            return sb.ToString();
        }

        /// <summary>
        /// 字符串数组序列化（null / 空表 → <c>[]</c>，元素逐个转义）。
        /// 单源：定义层 <c>shared_for</c> 与模板 <c>tags</c> 共用本方法，禁第二份数组序列化（spec §2.3①「单源收敛」）。
        /// </summary>
        public static string WriteStringArray(List<string> list)
        {
            var sb = new StringBuilder();
            sb.Append('[');
            if (list != null)
            {
                for (int i = 0; i < list.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    sb.Append(Str(list[i]));
                }
            }
            sb.Append(']');
            return sb.ToString();
        }

        /// <summary>对象键序列化（带引号 + 全转义）。</summary>
        public static void Esc(string s, StringBuilder sb)
        {
            sb.Append('"');
            EscRaw(s, sb);
            sb.Append('"');
        }

        /// <summary>字符串内容转义（不含外层引号）：控制字符转义，< 0x20 转 \uXXXX。</summary>
        public static void EscRaw(string s, StringBuilder sb)
        {
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else sb.Append(c);
                        break;
                }
            }
        }
    }

    /// <summary>极简 JSON 读取器（零依赖、零异常、零 catch；Expect 自带 SkipWs，杜绝 `"id" : x` 空格分叉）。</summary>
    internal sealed class MiniJsonReader
    {
        private readonly string _s;
        private int _p;
        public string Error;

        public MiniJsonReader(string s)
        {
            _s = s;
            _p = 0;
            Error = null;
        }

        public int Pos { get { return _p; } }
        public int Length { get { return _s.Length; } }

        public void Advance() { _p++; }

        public void SkipWs()
        {
            while (_p < _s.Length)
            {
                char c = _s[_p];
                if (c == ' ' || c == '\t' || c == '\n' || c == '\r') _p++;
                else break;
            }
        }

        public bool Peek(char c)
        {
            return _p < _s.Length && _s[_p] == c;
        }

        /// <summary>窥探当前位置是否是一个空对象 `{}`（不消费任何字符）。</summary>
        public bool IsEmptyObject()
        {
            int save = _p;
            SkipWs();
            bool empty = false;
            if (_p < _s.Length && _s[_p] == '{')
            {
                _p++;
                SkipWs();
                empty = _p < _s.Length && _s[_p] == '}';
            }
            _p = save;
            return empty;
        }

        /// <summary>期望下一个字符（自带 SkipWs；是 `"id" : "x"` 带空格冒号解析正确的唯一真源）。</summary>
        public bool Expect(char c)
        {
            SkipWs();
            if (_p >= _s.Length)
            {
                Error = "JSON 意外结束（期望 '" + c + "'）";
                return false;
            }
            if (_s[_p] != c)
            {
                Error = "期望 '" + c + "' 实际 '" + _s[_p] + "'";
                return false;
            }
            _p++;
            return true;
        }

        public bool ReadString(out string v)
        {
            v = null;
            SkipWs();
            if (_p >= _s.Length || _s[_p] != '"')
            {
                Error = "期望字符串起始引号";
                return false;
            }
            _p++;
            var sb = new StringBuilder();
            while (true)
            {
                if (_p >= _s.Length)
                {
                    Error = "字符串未闭合";
                    return false;
                }
                char c = _s[_p];
                if (c == '"')
                {
                    _p++;
                    v = sb.ToString();
                    return true;
                }
                if (c == '\\')
                {
                    _p++;
                    if (_p >= _s.Length)
                    {
                        Error = "非法转义";
                        return false;
                    }
                    char e = _s[_p];
                    switch (e)
                    {
                        case '"': sb.Append('"'); break;
                        case '\\': sb.Append('\\'); break;
                        case '/': sb.Append('/'); break;
                        case 'b': sb.Append('\b'); break;
                        case 'f': sb.Append('\f'); break;
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case 'u':
                            if (_p + 4 >= _s.Length)
                            {
                                Error = "非法 \\u 转义";
                                return false;
                            }
                            string hex = _s.Substring(_p + 1, 4);
                            int code;
                            if (!int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out code))
                            {
                                Error = "非法 \\u 转义 '" + hex + "'";
                                return false;
                            }
                            sb.Append((char)code);
                            _p += 4;
                            break;
                        default:
                            Error = "非法转义字符 '\\" + e + "'";
                            return false;
                    }
                    _p++;
                    continue;
                }
                sb.Append(c);
                _p++;
            }
        }

        public bool ReadStringInto(Action<string> set, out string error)
        {
            error = null;
            string v;
            if (!ReadString(out v)) { error = Error; return false; }
            set(v);
            return true;
        }

        public bool ReadBool(out bool v)
        {
            v = false;
            SkipWs();
            if (_p + 3 < _s.Length && _s.Substring(_p, 4) == "true")
            {
                _p += 4;
                v = true;
                return true;
            }
            if (_p + 4 < _s.Length && _s.Substring(_p, 5) == "false")
            {
                _p += 5;
                v = false;
                return true;
            }
            Error = "期望 true / false";
            return false;
        }

        public bool ReadInt(out int v)
        {
            v = 0;
            string token;
            if (!ReadNumberToken(out token))
            {
                Error = Error ?? "期望整数";
                return false;
            }
            if (!int.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out v))
            {
                Error = "'" + token + "' 不是整数";
                return false;
            }
            return true;
        }

        /// <summary>读 64 位整数（B1 世界档案时间戳 unix 秒用；不做 double 中转，避免精度损失）。</summary>
        public bool ReadLong(out long v)
        {
            v = 0L;
            string token;
            if (!ReadNumberToken(out token))
            {
                Error = Error ?? "期望整数";
                return false;
            }
            if (!long.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out v))
            {
                Error = "'" + token + "' 不是 64 位整数";
                return false;
            }
            return true;
        }

        public bool ReadFloat(out float v)
        {
            v = 0f;
            string token;
            if (!ReadNumberToken(out token))
            {
                Error = Error ?? "期望数字";
                return false;
            }
            if (!SkillParamSyntax.TryParseNumber(token, out v))
            {
                Error = "'" + token + "' 不是有限数字";
                return false;
            }
            return true;
        }

        private bool ReadNumberToken(out string token)
        {
            token = null;
            SkipWs();
            int start = _p;
            while (_p < _s.Length)
            {
                char c = _s[_p];
                if ((c >= '0' && c <= '9') || c == '-' || c == '+' || c == '.' || c == 'e' || c == 'E')
                {
                    _p++;
                }
                else break;
            }
            if (_p == start)
            {
                Error = "期望数字";
                return false;
            }
            token = _s.Substring(start, _p - start);
            return true;
        }

        public bool ReadDictString(out Dictionary<string, string> d)
        {
            d = new Dictionary<string, string>(StringComparer.Ordinal);
            SkipWs();
            if (!Expect('{'))
            {
                d = null;
                return false;
            }
            bool first = true;
            while (true)
            {
                SkipWs();
                if (Peek('}'))
                {
                    Advance();
                    return true;
                }
                if (!first)
                {
                    if (!Expect(','))
                    {
                        d = null;
                        return false;
                    }
                }
                first = false;
                string k;
                if (!ReadString(out k))
                {
                    d = null;
                    return false;
                }
                if (!Expect(':'))
                {
                    d = null;
                    return false;
                }
                string v;
                if (!ReadString(out v))
                {
                    d = null;
                    return false;
                }
                d[k] = v;
            }
        }

        public bool ReadStringArrayInto(List<string> list, out string error)
        {
            error = null;
            SkipWs();
            if (!Expect('[')) { error = Error; return false; }
            list.Clear();
            SkipWs();
            if (Peek(']'))
            {
                Advance();
                return true;
            }
            while (true)
            {
                string v;
                if (!ReadString(out v)) { error = Error; return false; }
                list.Add(v);
                SkipWs();
                if (Peek(','))
                {
                    Advance();
                    continue;
                }
                if (Peek(']'))
                {
                    Advance();
                    return true;
                }
                Error = "字符串数组未正确闭合";
                error = Error;
                return false;
            }
        }

        /// <summary>读取一个平衡的 JSON 值（对象或数组）并返回其原始子串（已消费）。字符串内的括号不参与深度计数。</summary>
        public bool ReadRawValue(out string raw)
        {
            raw = null;
            SkipWs();
            if (_p >= _s.Length)
            {
                Error = "期望 JSON 对象值";
                return false;
            }
            char open = _s[_p];
            if (open != '{' && open != '[')
            {
                Error = "期望 '{' 或 '['（位置 " + _p.ToString(CultureInfo.InvariantCulture) + "）";
                return false;
            }
            char close = open == '{' ? '}' : ']';
            int start = _p;
            _p++;
            int depth = 1;
            bool inString = false;
            while (_p < _s.Length)
            {
                char c = _s[_p];
                if (inString)
                {
                    if (c == '\\')
                    {
                        _p += 2;
                        continue;
                    }
                    if (c == '"') inString = false;
                    _p++;
                    continue;
                }
                if (c == '"')
                {
                    inString = true;
                    _p++;
                    continue;
                }
                if (c == open) depth++;
                else if (c == close)
                {
                    depth--;
                    if (depth == 0)
                    {
                        _p++;
                        raw = _s.Substring(start, _p - start);
                        return true;
                    }
                }
                _p++;
            }
            Error = "JSON 值未闭合";
            return false;
        }

        public bool SkipValue()
        {
            SkipWs();
            if (_p >= _s.Length)
            {
                Error = "JSON 意外结束";
                return false;
            }
            char c = _s[_p];
            switch (c)
            {
                case '{': return SkipObject();
                case '[': return SkipArray();
                case '"':
                    {
                        string ignored;
                        return ReadString(out ignored);
                    }
                case 't':
                case 'f':
                    {
                        bool ignored;
                        return ReadBool(out ignored);
                    }
                case 'n':
                    return SkipLiteral("null");
                default:
                    {
                        string ignored;
                        return ReadNumberToken(out ignored);
                    }
            }
        }

        private bool SkipObject()
        {
            if (!Expect('{')) return false;
            bool first = true;
            while (true)
            {
                SkipWs();
                if (Peek('}'))
                {
                    Advance();
                    return true;
                }
                if (!first)
                {
                    if (!Expect(',')) return false;
                }
                first = false;
                string k;
                if (!ReadString(out k)) return false;
                if (!Expect(':')) return false;
                if (!SkipValue()) return false;
            }
        }

        private bool SkipArray()
        {
            if (!Expect('[')) return false;
            bool first = true;
            while (true)
            {
                SkipWs();
                if (Peek(']'))
                {
                    Advance();
                    return true;
                }
                if (!first)
                {
                    if (!Expect(',')) return false;
                }
                first = false;
                if (!SkipValue()) return false;
            }
        }

        private bool SkipLiteral(string literal)
        {
            SkipWs();
            if (_p + literal.Length <= _s.Length && _s.Substring(_p, literal.Length) == literal)
            {
                _p += literal.Length;
                return true;
            }
            Error = "期望 '" + literal + "'";
            return false;
        }
    }
}
