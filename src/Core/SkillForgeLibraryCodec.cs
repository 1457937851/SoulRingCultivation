using System;
using System.Collections.Generic;
using System.Text;

namespace DouluoDalu
{
    // ============================================================================================
    // M8-05c2 自定义定义库 JSON 编解码（纯核心层，零 Unity / BepInEx / Harmony 引用）。
    // 阶段1 本地定义库 = 独立 JSON 文件（BepInEx/config，零指纹），13 单升级服务器权威。
    // 每项 = 完整 SkillDefV3（复用 SkillDefV3Json 规范化输出，逐定义 SHA256 与阶段2 同步同源）。
    // 顶层键 Ordinal 升序：skills（定义数组）→ version（库版本号）。
    // ============================================================================================

    public static class SkillForgeLibraryCodec
    {
        /// <summary>
        /// 库版本上限（片 4a-2 搬库时 1 → **2**）：2 = 五层模型（v4）内置库，读侧走
        /// <see cref="SkillBaselineFile.TryParse"/> → <see cref="ForgeToV3Adapter"/>；1 = 老 v3 内置库。
        /// **只拒更高版本**：玩家本地定义库（version=1）在 CurrentVersion=2 下仍照常解析（读向无需迁移，
        /// 双轨：内置库走适配器，用户库/注册表仍走本类的 v3 读侧，一行未动）。
        /// </summary>
        public const int CurrentVersion = 2;

        /// <summary>序列化定义库（跳空元素；返回的 JSON 与键序无关，规范化复用 SkillDefV3Json）。</summary>
        public static string Serialize(IReadOnlyList<SkillDefV3> defs)
        {
            if (defs == null) throw new ArgumentNullException("defs");
            var items = new List<string>(defs.Count);
            for (int i = 0; i < defs.Count; i++)
            {
                if (defs[i] == null) continue;
                items.Add(SkillDefV3Json.Serialize(defs[i]));
            }
            var sb = new StringBuilder(512);
            sb.Append("{\"skills\":[");
            for (int i = 0; i < items.Count; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(items[i]);
            }
            sb.Append("],\"version\":").Append(CurrentVersion.ToString(System.Globalization.CultureInfo.InvariantCulture));
            sb.Append('}');
            return sb.ToString();
        }

        /// <summary>反序列化定义库；空库合法（返回空列表）。版本高于当前支持版本报错（拒绝降级静默）。</summary>
        public static bool TryParse(string json, out List<SkillDefV3> defs, out string error)
        {
            defs = null;
            error = null;
            if (json == null)
            {
                error = "定义库 JSON 输入为空";
                return false;
            }

            var r = new MiniJsonReader(json);
            var list = new List<SkillDefV3>();
            int version = 0;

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

                if (key == "version")
                {
                    if (!r.ReadInt(out version))
                    {
                        error = r.Error;
                        return false;
                    }
                }
                else if (key == "skills")
                {
                    if (!ReadSkills(r, list, out error)) return false;
                }
                else if (!r.SkipValue())
                {
                    error = r.Error;
                    return false;
                }
            }

            r.SkipWs();
            if (r.Pos < r.Length)
            {
                error = "定义库 JSON 结尾有多余内容";
                return false;
            }

            if (version > CurrentVersion)
            {
                error = "定义库版本 " + version.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + " 高于当前支持版本 " + CurrentVersion.ToString(System.Globalization.CultureInfo.InvariantCulture);
                return false;
            }

            defs = list;
            return true;
        }

        private static bool ReadSkills(MiniJsonReader r, List<SkillDefV3> list, out string error)
        {
            error = null;
            r.SkipWs();
            if (!r.Expect('['))
            {
                error = r.Error;
                return false;
            }

            while (true)
            {
                r.SkipWs();
                if (r.Peek(']'))
                {
                    r.Advance();
                    return true;
                }
                if (list.Count > 0)
                {
                    if (!r.Expect(','))
                    {
                        error = r.Error;
                        return false;
                    }
                }

                string raw;
                if (!r.ReadRawValue(out raw))
                {
                    error = r.Error;
                    return false;
                }
                SkillDefV3 def;
                string derr;
                if (!SkillDefV3Json.TryDeserialize(raw, out def, out derr))
                {
                    error = "技能定义解析失败：" + derr;
                    return false;
                }
                list.Add(def);
            }
        }
    }
}
