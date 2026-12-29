using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DouluoDalu
{
    // ============================================================================================
    // B1（2026-12-18，mp-world-store spec §2.2 / §2.3）：世界档案与绑定表的信封编解码。
    // 风格对齐 SkillRegistryDocumentCodec：手写 JSON 拼接 + 手写解析（复用 MiniJson / MiniJsonReader），
    // 不引第三方；未知顶层键 SkipValue() 跳过（向前兼容）；零 catch（TryXxx(out error) 返回错误串，不抛不吞）。
    //
    // 损坏处理（P12-a）不在这里做：解析失败 ⇒ 调用方复制原文件为 .bak + 全体进只读态（宿主层，B2）。
    // 原子写单源复用 SkillForgeLibraryFile.AtomicWrite（禁另造第二套），由宿主层调用。
    // ============================================================================================

    public static class WorldProfileDocumentCodec
    {
        /// <summary>文件信封格式版本（与 profile_schema 语义不同，刻意不复用 SchemaMigrator 的版本语义）。</summary>
        public const int CurrentFormatVersion = 1;

        // ---------------- 档案文档：序列化 ----------------

        public static string Serialize(WorldProfileDocument doc)
        {
            var sb = new StringBuilder(1024);
            sb.Append("{\"format_version\":").Append(Num(doc != null ? doc.FormatVersion : CurrentFormatVersion));
            sb.Append(",\"profile_schema\":").Append(Num(doc != null ? doc.ProfileSchema : SoulSaveCodec.CurrentSchemaVersion));
            sb.Append(",\"updated_unix\":").Append(Num64(doc != null ? doc.UpdatedUnix : 0L));
            sb.Append(",\"profiles\":[");
            if (doc != null && doc.Profiles != null)
            {
                bool first = true;
                for (int i = 0; i < doc.Profiles.Count; i++)
                {
                    WorldProfileEntry e = doc.Profiles[i];
                    if (e == null) continue;
                    if (!first) sb.Append(',');
                    first = false;
                    AppendEntry(sb, e);
                }
            }
            sb.Append("]}");
            return sb.ToString();
        }

        private static void AppendEntry(StringBuilder sb, WorldProfileEntry e)
        {
            sb.Append("{\"key\":").Append(MiniJson.Str(e.Key));
            sb.Append(",\"token\":").Append(MiniJson.Str(e.Token));
            sb.Append(",\"trusted\":").Append(Bool(e.Trusted));
            sb.Append(",\"player_id\":").Append(MiniJson.Str(e.PlayerId));
            sb.Append(",\"display_name\":").Append(MiniJson.Str(e.DisplayName));
            sb.Append(",\"created_unix\":").Append(Num64(e.CreatedUnix));
            sb.Append(",\"updated_unix\":").Append(Num64(e.UpdatedUnix));
            sb.Append(",\"data\":");
            AppendDict(sb, e.Data);
            sb.Append(",\"food\":");
            AppendDict(sb, e.Food);
            // 成长路线批 B1（2026-12-23，spec §2.3）：growth 子对象（键序确定，同 AppendDict）
            sb.Append(",\"growth\":");
            AppendDict(sb, e.Growth);
            sb.Append('}');
        }

        /// <summary>字符串字典 → JSON 对象（键按 Ordinal 升序，确定性输出）。</summary>
        private static void AppendDict(StringBuilder sb, Dictionary<string, string> dict)
        {
            var pairs = new List<KeyValuePair<string, string>>();
            if (dict != null)
            {
                foreach (KeyValuePair<string, string> kv in dict)
                {
                    if (kv.Key == null) continue;
                    pairs.Add(new KeyValuePair<string, string>(kv.Key, MiniJson.Str(kv.Value ?? "")));
                }
            }
            sb.Append(MiniJson.WriteObject(pairs));
        }

        private static string Num(int v) { return v.ToString(CultureInfo.InvariantCulture); }
        private static string Num64(long v) { return v.ToString(CultureInfo.InvariantCulture); }
        private static string Bool(bool v) { return v ? "true" : "false"; }

        // ---------------- 档案文档：解析 ----------------

        /// <summary>
        /// 解析 world_profiles.json。结构非法 / 尾部多余内容 / format_version 或 profile_schema 高于当前支持版本
        /// ⇒ false + error（调用方据此走 .bak + 只读保护）。未知顶层键与未知条目键跳过（向前兼容）。
        /// </summary>
        public static bool TryParse(string json, out WorldProfileDocument doc, out string error)
        {
            doc = null;
            error = null;
            if (string.IsNullOrEmpty(json)) { error = "档案 JSON 为空"; return false; }
            var r = new MiniJsonReader(json);
            if (!r.Expect('{')) { error = r.Error; return false; }
            var result = new WorldProfileDocument();
            bool first = true;
            while (true)
            {
                r.SkipWs();
                if (r.Peek('}')) { r.Advance(); break; }
                if (!first && !r.Expect(',')) { error = r.Error; return false; }
                first = false;
                string key;
                if (!r.ReadString(out key)) { error = r.Error; return false; }
                if (!r.Expect(':')) { error = r.Error; return false; }
                if (key == "format_version")
                {
                    if (!r.ReadInt(out result.FormatVersion)) { error = r.Error; return false; }
                }
                else if (key == "profile_schema")
                {
                    if (!r.ReadInt(out result.ProfileSchema)) { error = r.Error; return false; }
                }
                else if (key == "updated_unix")
                {
                    if (!r.ReadLong(out result.UpdatedUnix)) { error = r.Error; return false; }
                }
                else if (key == "profiles")
                {
                    if (!ReadProfilesArray(r, result.Profiles, out error)) return false;
                }
                else if (!r.SkipValue()) { error = r.Error; return false; }
            }
            r.SkipWs();
            if (r.Pos < r.Length) { error = "档案 JSON 结尾有多余内容"; return false; }
            if (result.FormatVersion > CurrentFormatVersion)
            {
                error = "档案信封版本 " + Num(result.FormatVersion) + " 高于当前支持版本 " + Num(CurrentFormatVersion);
                return false;
            }
            if (result.ProfileSchema > SoulSaveCodec.CurrentSchemaVersion)
            {
                error = "档案键架构版本 " + Num(result.ProfileSchema) + " 高于当前支持版本 " + Num(SoulSaveCodec.CurrentSchemaVersion);
                return false;
            }
            doc = result;
            return true;
        }

        private static bool ReadProfilesArray(MiniJsonReader r, List<WorldProfileEntry> list, out string error)
        {
            error = null;
            if (!r.Expect('[')) { error = r.Error; return false; }
            bool first = true;
            while (true)
            {
                r.SkipWs();
                if (r.Peek(']')) { r.Advance(); return true; }
                if (!first && !r.Expect(',')) { error = r.Error; return false; }
                first = false;
                WorldProfileEntry entry;
                if (!ReadProfileEntry(r, out entry, out error)) return false;
                if (entry != null) list.Add(entry);
            }
        }

        private static bool ReadProfileEntry(MiniJsonReader r, out WorldProfileEntry entry, out string error)
        {
            entry = new WorldProfileEntry();
            error = null;
            if (!r.Expect('{')) { error = r.Error; return false; }
            bool first = true;
            while (true)
            {
                r.SkipWs();
                if (r.Peek('}')) { r.Advance(); return true; }
                if (!first && !r.Expect(',')) { error = r.Error; return false; }
                first = false;
                string key;
                if (!r.ReadString(out key)) { error = r.Error; return false; }
                if (!r.Expect(':')) { error = r.Error; return false; }
                if (key == "key") { if (!r.ReadString(out entry.Key)) { error = r.Error; return false; } }
                else if (key == "token") { if (!r.ReadString(out entry.Token)) { error = r.Error; return false; } }
                else if (key == "trusted") { if (!r.ReadBool(out entry.Trusted)) { error = r.Error; return false; } }
                else if (key == "player_id") { if (!r.ReadString(out entry.PlayerId)) { error = r.Error; return false; } }
                else if (key == "display_name") { if (!r.ReadString(out entry.DisplayName)) { error = r.Error; return false; } }
                else if (key == "created_unix") { if (!r.ReadLong(out entry.CreatedUnix)) { error = r.Error; return false; } }
                else if (key == "updated_unix") { if (!r.ReadLong(out entry.UpdatedUnix)) { error = r.Error; return false; } }
                else if (key == "data")
                {
                    Dictionary<string, string> d;
                    if (!r.ReadDictString(out d)) { error = r.Error; return false; }
                    entry.Data = d;
                }
                else if (key == "food")
                {
                    Dictionary<string, string> d;
                    if (!r.ReadDictString(out d)) { error = r.Error; return false; }
                    entry.Food = d;
                }
                else if (key == "growth")
                {
                    // 成长路线批 B1（2026-12-23）：缺 growth 键 ⇒ 构造器默认空字典（= 无路线，向后兼容）
                    Dictionary<string, string> d;
                    if (!r.ReadDictString(out d)) { error = r.Error; return false; }
                    entry.Growth = d;
                }
                else if (!r.SkipValue()) { error = r.Error; return false; }
            }
        }

        // ---------------- 绑定表文档：序列化 ----------------

        public static string SerializeBindings(WorldBindingsDocument doc)
        {
            var sb = new StringBuilder(512);
            sb.Append("{\"format_version\":").Append(Num(doc != null ? doc.FormatVersion : CurrentFormatVersion));
            sb.Append(",\"updated_unix\":").Append(Num64(doc != null ? doc.UpdatedUnix : 0L));
            sb.Append(",\"bindings\":[");
            if (doc != null && doc.Bindings != null)
            {
                bool first = true;
                for (int i = 0; i < doc.Bindings.Count; i++)
                {
                    WorldBinding b = doc.Bindings[i];
                    if (b == null) continue;
                    if (!first) sb.Append(',');
                    first = false;
                    AppendBinding(sb, b);
                }
            }
            sb.Append("],\"unbound\":[");
            if (doc != null && doc.Unbound != null)
            {
                bool first = true;
                for (int i = 0; i < doc.Unbound.Count; i++)
                {
                    WorldUnboundRecord u = doc.Unbound[i];
                    if (u == null) continue;
                    if (!first) sb.Append(',');
                    first = false;
                    sb.Append("{\"player_id\":").Append(MiniJson.Str(u.PlayerId))
                      .Append(",\"reason\":").Append(MiniJson.Str(u.Reason))
                      .Append(",\"unix\":").Append(Num64(u.Unix)).Append('}');
                }
            }
            sb.Append("]}");
            return sb.ToString();
        }

        private static void AppendBinding(StringBuilder sb, WorldBinding b)
        {
            sb.Append("{\"player_id\":").Append(MiniJson.Str(b.PlayerId));
            sb.Append(",\"token\":").Append(MiniJson.Str(b.Token));
            sb.Append(",\"trusted\":").Append(Bool(b.Trusted));
            sb.Append(",\"first_seen_unix\":").Append(Num64(b.FirstSeenUnix));
            sb.Append(",\"last_seen_unix\":").Append(Num64(b.LastSeenUnix));
            sb.Append(",\"display_name\":").Append(MiniJson.Str(b.DisplayName));
            sb.Append(",\"conflicts\":[");
            if (b.Conflicts != null)
            {
                bool first = true;
                for (int i = 0; i < b.Conflicts.Count; i++)
                {
                    WorldBindingConflict c = b.Conflicts[i];
                    if (c == null) continue;
                    if (!first) sb.Append(',');
                    first = false;
                    sb.Append("{\"unix\":").Append(Num64(c.Unix))
                      .Append(",\"other_token\":").Append(MiniJson.Str(c.OtherToken))
                      .Append(",\"action\":").Append(MiniJson.Str(c.Action)).Append('}');
                }
            }
            sb.Append("]}");
        }

        // ---------------- 绑定表文档：解析 ----------------

        public static bool TryParseBindings(string json, out WorldBindingsDocument doc, out string error)
        {
            doc = null;
            error = null;
            if (string.IsNullOrEmpty(json)) { error = "绑定表 JSON 为空"; return false; }
            var r = new MiniJsonReader(json);
            if (!r.Expect('{')) { error = r.Error; return false; }
            var result = new WorldBindingsDocument();
            bool first = true;
            while (true)
            {
                r.SkipWs();
                if (r.Peek('}')) { r.Advance(); break; }
                if (!first && !r.Expect(',')) { error = r.Error; return false; }
                first = false;
                string key;
                if (!r.ReadString(out key)) { error = r.Error; return false; }
                if (!r.Expect(':')) { error = r.Error; return false; }
                if (key == "format_version")
                {
                    if (!r.ReadInt(out result.FormatVersion)) { error = r.Error; return false; }
                }
                else if (key == "updated_unix")
                {
                    if (!r.ReadLong(out result.UpdatedUnix)) { error = r.Error; return false; }
                }
                else if (key == "bindings")
                {
                    if (!ReadBindingsArray(r, result.Bindings, out error)) return false;
                }
                else if (key == "unbound")
                {
                    if (!ReadUnboundArray(r, result.Unbound, out error)) return false;
                }
                else if (!r.SkipValue()) { error = r.Error; return false; }
            }
            r.SkipWs();
            if (r.Pos < r.Length) { error = "绑定表 JSON 结尾有多余内容"; return false; }
            if (result.FormatVersion > CurrentFormatVersion)
            {
                error = "绑定表信封版本 " + Num(result.FormatVersion) + " 高于当前支持版本 " + Num(CurrentFormatVersion);
                return false;
            }
            doc = result;
            return true;
        }

        private static bool ReadBindingsArray(MiniJsonReader r, List<WorldBinding> list, out string error)
        {
            error = null;
            if (!r.Expect('[')) { error = r.Error; return false; }
            bool first = true;
            while (true)
            {
                r.SkipWs();
                if (r.Peek(']')) { r.Advance(); return true; }
                if (!first && !r.Expect(',')) { error = r.Error; return false; }
                first = false;
                WorldBinding b;
                if (!ReadBindingEntry(r, out b, out error)) return false;
                if (b != null) list.Add(b);
            }
        }

        private static bool ReadBindingEntry(MiniJsonReader r, out WorldBinding b, out string error)
        {
            b = new WorldBinding();
            error = null;
            if (!r.Expect('{')) { error = r.Error; return false; }
            bool first = true;
            while (true)
            {
                r.SkipWs();
                if (r.Peek('}')) { r.Advance(); return true; }
                if (!first && !r.Expect(',')) { error = r.Error; return false; }
                first = false;
                string key;
                if (!r.ReadString(out key)) { error = r.Error; return false; }
                if (!r.Expect(':')) { error = r.Error; return false; }
                if (key == "player_id") { if (!r.ReadString(out b.PlayerId)) { error = r.Error; return false; } }
                else if (key == "token") { if (!r.ReadString(out b.Token)) { error = r.Error; return false; } }
                else if (key == "trusted") { if (!r.ReadBool(out b.Trusted)) { error = r.Error; return false; } }
                else if (key == "first_seen_unix") { if (!r.ReadLong(out b.FirstSeenUnix)) { error = r.Error; return false; } }
                else if (key == "last_seen_unix") { if (!r.ReadLong(out b.LastSeenUnix)) { error = r.Error; return false; } }
                else if (key == "display_name") { if (!r.ReadString(out b.DisplayName)) { error = r.Error; return false; } }
                else if (key == "conflicts")
                {
                    if (!ReadConflictsArray(r, b.Conflicts, out error)) return false;
                }
                else if (!r.SkipValue()) { error = r.Error; return false; }
            }
        }

        private static bool ReadConflictsArray(MiniJsonReader r, List<WorldBindingConflict> list, out string error)
        {
            error = null;
            if (!r.Expect('[')) { error = r.Error; return false; }
            bool first = true;
            while (true)
            {
                r.SkipWs();
                if (r.Peek(']')) { r.Advance(); return true; }
                if (!first && !r.Expect(',')) { error = r.Error; return false; }
                first = false;
                var c = new WorldBindingConflict();
                if (!r.Expect('{')) { error = r.Error; return false; }
                bool cfirst = true;
                while (true)
                {
                    r.SkipWs();
                    if (r.Peek('}')) { r.Advance(); break; }
                    if (!cfirst && !r.Expect(',')) { error = r.Error; return false; }
                    cfirst = false;
                    string key;
                    if (!r.ReadString(out key)) { error = r.Error; return false; }
                    if (!r.Expect(':')) { error = r.Error; return false; }
                    if (key == "unix") { if (!r.ReadLong(out c.Unix)) { error = r.Error; return false; } }
                    else if (key == "other_token") { if (!r.ReadString(out c.OtherToken)) { error = r.Error; return false; } }
                    else if (key == "action") { if (!r.ReadString(out c.Action)) { error = r.Error; return false; } }
                    else if (!r.SkipValue()) { error = r.Error; return false; }
                }
                list.Add(c);
            }
        }

        private static bool ReadUnboundArray(MiniJsonReader r, List<WorldUnboundRecord> list, out string error)
        {
            error = null;
            if (!r.Expect('[')) { error = r.Error; return false; }
            bool first = true;
            while (true)
            {
                r.SkipWs();
                if (r.Peek(']')) { r.Advance(); return true; }
                if (!first && !r.Expect(',')) { error = r.Error; return false; }
                first = false;
                var u = new WorldUnboundRecord();
                if (!r.Expect('{')) { error = r.Error; return false; }
                bool ufirst = true;
                while (true)
                {
                    r.SkipWs();
                    if (r.Peek('}')) { r.Advance(); break; }
                    if (!ufirst && !r.Expect(',')) { error = r.Error; return false; }
                    ufirst = false;
                    string key;
                    if (!r.ReadString(out key)) { error = r.Error; return false; }
                    if (!r.Expect(':')) { error = r.Error; return false; }
                    if (key == "player_id") { if (!r.ReadString(out u.PlayerId)) { error = r.Error; return false; } }
                    else if (key == "reason") { if (!r.ReadString(out u.Reason)) { error = r.Error; return false; } }
                    else if (key == "unix") { if (!r.ReadLong(out u.Unix)) { error = r.Error; return false; } }
                    else if (!r.SkipValue()) { error = r.Error; return false; }
                }
                list.Add(u);
            }
        }
    }
}
