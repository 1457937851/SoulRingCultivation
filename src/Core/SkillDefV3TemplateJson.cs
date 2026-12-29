using System;
using System.Collections.Generic;
using System.Globalization;

namespace DouluoDalu
{
    // ============================================================================================
    // SkillDefV3 模板 JSON 序列化（M8-04d；纯核心层，零第三方 JSON 依赖）
    // 模板 = 元数据 + 交互细节默认包 + 内嵌定义 JSON（复用 SkillDefV3Json 的规范化输出）。
    // 顶层键 Ordinal 升序；definition 字段直接内嵌 SkillDefV3Json.Serialize 的规范化 JSON（本身已是
    // 合法 JSON 片段），反序列化时抽出平衡子对象交给 SkillDefV3Json.TryDeserialize。
    // ============================================================================================

    public static class SkillDefV3TemplateJson
    {
        public static string Serialize(SkillTemplate template)
        {
            if (template == null) throw new ArgumentNullException("template");
            if (template.Definition == null) throw new ArgumentException("模板缺少内嵌定义（Definition 为 null），拒绝序列化", "template");
            if (template.Meta == null) throw new ArgumentException("模板元数据（Meta）为 null，拒绝序列化", "template");
            if (template.Interaction == null) throw new ArgumentException("模板交互细节（Interaction）为 null，拒绝序列化", "template");

            var pairs = new List<KeyValuePair<string, string>>(12);

            pairs.Add(new KeyValuePair<string, string>("aim_feedback", MiniJson.Str(SkillTemplateWire.AimFeedbackToWire(template.Interaction.AimFeedback))));
            pairs.Add(new KeyValuePair<string, string>("budget", Float(template.Meta.Budget)));
            pairs.Add(new KeyValuePair<string, string>("cast_mode", MiniJson.Str(SkillTemplateWire.CastModeToWire(template.Interaction.CastMode))));
            pairs.Add(new KeyValuePair<string, string>("category", MiniJson.Str(SkillTemplateWire.CategoryToWire(template.Meta.Category))));
            pairs.Add(new KeyValuePair<string, string>("definition", Definition(template.Definition)));
            pairs.Add(new KeyValuePair<string, string>("distance_mode", MiniJson.Str(SkillTemplateWire.DistanceModeToWire(template.Interaction.DistanceMode))));
            pairs.Add(new KeyValuePair<string, string>("fail_feedback", MiniJson.Str(SkillTemplateWire.FailFeedbackToWire(template.Interaction.FailFeedback))));
            pairs.Add(new KeyValuePair<string, string>("id", MiniJson.Str(template.Id)));
            pairs.Add(new KeyValuePair<string, string>("preview", MiniJson.Str(template.Meta.Preview)));
            pairs.Add(new KeyValuePair<string, string>("school", MiniJson.Str(template.Meta.School)));
            pairs.Add(new KeyValuePair<string, string>("source", MiniJson.Str(SkillTemplateWire.SourceToWire(template.Source))));
            pairs.Add(new KeyValuePair<string, string>("tags", StringArray(template.Meta.Tags)));

            return MiniJson.WriteObject(pairs);
        }

        // ============================================================================================
        // 反序列化
        // ============================================================================================

        public static bool TryDeserialize(string json, out SkillTemplate template, out string error)
        {
            template = null;
            error = null;
            if (json == null)
            {
                error = "模板 JSON 输入为空";
                return false;
            }

            var r = new MiniJsonReader(json);
            template = new SkillTemplate();

            r.SkipWs();
            if (!r.Expect('{'))
            {
                error = r.Error;
                return false;
            }

            bool first = true;
            while (true)
            {
                r.SkipWs();
                if (r.Peek('}'))
                {
                    r.Advance();
                    break;
                }
                if (!first)
                {
                    if (!r.Expect(','))
                    {
                        error = r.Error;
                        return false;
                    }
                }
                first = false;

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

                if (!ReadField(template, key, r, out error))
                {
                    return false;
                }
            }

            r.SkipWs();
            if (r.Pos < r.Length)
            {
                error = "模板 JSON 结尾有多余内容";
                return false;
            }
            return true;
        }

        private static bool ReadField(SkillTemplate t, string key, MiniJsonReader r, out string error)
        {
            error = null;
            switch (key)
            {
                case "id": return r.ReadStringInto(s => t.Id = s, out error);
                case "source":
                    {
                        string v; if (!r.ReadString(out v)) { error = r.Error; return false; }
                        SkillTemplateSource s;
                        if (!SkillTemplateWire.TryParseSource(v, out s)) { error = "source 取值非法 '" + v + "'"; return false; }
                        t.Source = s; return true;
                    }
                case "category":
                    {
                        string v; if (!r.ReadString(out v)) { error = r.Error; return false; }
                        SkillTemplateCategory c;
                        if (!SkillTemplateWire.TryParseCategory(v, out c)) { error = "category 取值非法 '" + v + "'"; return false; }
                        t.Meta.Category = c; return true;
                    }
                case "school": return r.ReadStringInto(s => t.Meta.School = s, out error);
                case "preview": return r.ReadStringInto(s => t.Meta.Preview = s, out error);
                case "budget":
                    {
                        float f; if (!r.ReadFloat(out f)) { error = r.Error; return false; }
                        t.Meta.Budget = f; return true;
                    }
                case "tags": return r.ReadStringArrayInto(t.Meta.Tags, out error);
                case "aim_feedback":
                    {
                        string v; if (!r.ReadString(out v)) { error = r.Error; return false; }
                        SkillTemplateAimFeedback a;
                        if (!SkillTemplateWire.TryParseAimFeedback(v, out a)) { error = "aim_feedback 取值非法 '" + v + "'"; return false; }
                        t.Interaction.AimFeedback = a; return true;
                    }
                case "distance_mode":
                    {
                        string v; if (!r.ReadString(out v)) { error = r.Error; return false; }
                        SkillTemplateDistanceMode d;
                        if (!SkillTemplateWire.TryParseDistanceMode(v, out d)) { error = "distance_mode 取值非法 '" + v + "'"; return false; }
                        t.Interaction.DistanceMode = d; return true;
                    }
                case "cast_mode":
                    {
                        string v; if (!r.ReadString(out v)) { error = r.Error; return false; }
                        SkillTemplateCastMode c;
                        if (!SkillTemplateWire.TryParseCastMode(v, out c)) { error = "cast_mode 取值非法 '" + v + "'"; return false; }
                        t.Interaction.CastMode = c; return true;
                    }
                case "fail_feedback":
                    {
                        string v; if (!r.ReadString(out v)) { error = r.Error; return false; }
                        SkillTemplateFailFeedback f;
                        if (!SkillTemplateWire.TryParseFailFeedback(v, out f)) { error = "fail_feedback 取值非法 '" + v + "'"; return false; }
                        t.Interaction.FailFeedback = f; return true;
                    }
                case "definition":
                    {
                        string raw; if (!r.ReadRawValue(out raw)) { error = r.Error; return false; }
                        SkillDefV3 def; string derr;
                        if (!SkillDefV3Json.TryDeserialize(raw, out def, out derr))
                        {
                            error = "definition 解析失败：" + derr;
                            return false;
                        }
                        t.Definition = def;
                        return true;
                    }
                default:
                    return r.SkipValue();
            }
        }

        // ---- 值构建（返回已序列化的 JSON 片段） ----

        private static string Definition(SkillDefV3 def)
        {
            return SkillDefV3Json.Serialize(def);
        }

        private static string Float(float v)
        {
            if (float.IsNaN(v) || float.IsInfinity(v))
                throw new ArgumentException("模板预算分含 NaN/Infinity，拒绝序列化");
            return v.ToString("R", CultureInfo.InvariantCulture);
        }

        private static string StringArray(List<string> list)
        {
            // 单源收敛（spec §2.3①）：数组序列化只有 MiniJson.WriteStringArray 一份，本处仅保留薄转发
            // （模板 tags 的调用点不改，行为逐位相同：null/空 → []，元素全转义）。
            return MiniJson.WriteStringArray(list);
        }

    }
}
