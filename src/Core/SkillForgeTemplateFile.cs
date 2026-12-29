using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace DouluoDalu
{
    // ============================================================================================
    // R3-b/C09 另存为模板落盘（纯核心层，零 Unity / BepInEx / Harmony 引用，离线 xUnit 直接断言）。
    //
    // 现场问题：另存为模板只进 SkillForgeWorkbench 内存目录（SkillForgePanel.OnSaveAs → AddTemplate），
    //   重启后模板整条消失，且用户自选的类别/标签/预览描述（以及交互默认包、预算分）一并丢失。
    // 本类补「模板＝纯数据文件」的读写侧：一个模板 = 一个文件，内容就是 SkillDefV3TemplateJson 的
    //   规范化 JSON（12 键全字段：id/category/school/tags/preview/budget/interaction 四项/source/definition），
    //   因此读回来即能逐字节还原用户自选元数据。
    //
    // 为什么是「一模板一文件」而不是仿定义库的单文件库：
    //   · 单文件要把内嵌 definition 子对象从数组里切出来，需要再写一套平衡括号扫描（转义/字符串边界易出错，
    //     出错就是用户数据损坏）；一模板一文件可直接把整份文件交给既有 SkillDefV3TemplateJson.TryDeserialize。
    //   · 单个模板写坏/损坏只影响它自己，其余模板照常可用；旧字节不会被覆盖（坏文件跳过 + 告警，不删不改）。
    //   · 路径/原子写/日志范式仍与既有库完全一致：目录由 SkillForgeTemplateStore（BepInEx/config 下子目录）
    //     决定，落盘复用 SkillForgeLibraryFile.AtomicWrite（临时文件写满再替换，崩溃不截断旧文件）。
    // 本类不 catch（零空/静默 catch，配合 SkillForgeTemplateStore 的 try/catch + LogWarning 兜底）；
    //   IO 异常向上抛由调用方处理。
    // ============================================================================================

    public static class SkillForgeTemplateFile
    {
        public const string Extension = ".json";

        /// <summary>
        /// 模板 ID → 磁盘文件名：仅保留 [A-Za-z0-9_-]，其余字符按 %XXXX（UTF-16 码元）转义。
        /// 单射（不同 ID 必得不同文件名）+ 无路径分隔符/无 `..`，杜绝用户自定义 skill_id 派生出的 ID 穿越目录。
        /// 模板 ID 必须以 TMPL_ 开头（SkillTemplateRules.IsValidTemplateId 由 <see cref="AtomicWrite"/> 把关），
        /// 故文件名不可能以 `.` 开头。
        /// </summary>
        public static string EncodeFileName(string templateId)
        {
            if (string.IsNullOrEmpty(templateId)) throw new ArgumentException("模板 ID 为空，无法落盘", "templateId");
            var sb = new StringBuilder(templateId.Length + Extension.Length + 8);
            for (int i = 0; i < templateId.Length; i++)
            {
                char c = templateId[i];
                bool safe = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '_' || c == '-';
                if (safe)
                {
                    sb.Append(c);
                    continue;
                }
                sb.Append('%').Append(((int)c).ToString("X4", CultureInfo.InvariantCulture));
            }
            sb.Append(Extension);
            return sb.ToString();
        }

        /// <summary>模板在模板目录下的完整路径（文件名由 <see cref="EncodeFileName"/> 单源生成）。</summary>
        public static string PathFor(string dir, string templateId)
        {
            if (string.IsNullOrEmpty(dir)) throw new ArgumentNullException("dir");
            return Path.Combine(dir, EncodeFileName(templateId));
        }

        /// <summary>
        /// 原子写单个模板（同 ID 覆盖 = upsert，因为文件名恒等于 ID）。
        /// 拒绝非 TMPL_ 前缀 ID / 无内嵌定义的模板：宁可不写，也不在磁盘上留下读不回来的半成品。
        /// </summary>
        public static void AtomicWrite(string dir, SkillTemplate template, Encoding encoding)
        {
            if (string.IsNullOrEmpty(dir)) throw new ArgumentNullException("dir");
            if (template == null) throw new ArgumentNullException("template");
            if (encoding == null) throw new ArgumentNullException("encoding");
            if (!SkillTemplateRules.IsValidTemplateId(template.Id))
                throw new ArgumentException("模板 ID 必须以 " + SkillTemplateRules.Prefix + " 开头（当前「" + (template.Id ?? "") + "」）", "template");
            if (template.Definition == null)
                throw new ArgumentException("模板缺少内嵌定义（Definition 为 null），拒绝落盘", "template");

            string json = SkillDefV3TemplateJson.Serialize(template);
            SkillForgeLibraryFile.AtomicWrite(PathFor(dir, template.Id), json, encoding);
        }

        /// <summary>
        /// 删除单个模板文件（F11 本地模板自删）：只接受合法 TMPL_ 前缀 ID；文件不存在返回 false。
        /// 不 catch（IO 异常向上抛，由 SkillForgeTemplateStore 兜底 LogWarning）。
        /// </summary>
        public static bool Delete(string dir, string templateId)
        {
            if (string.IsNullOrEmpty(dir)) throw new ArgumentNullException("dir");
            if (string.IsNullOrEmpty(templateId)) return false;
            if (!SkillTemplateRules.IsValidTemplateId(templateId)) return false;
            string path = PathFor(dir, templateId);
            if (!File.Exists(path)) return false;
            File.Delete(path);
            return true;
        }

        /// <summary>
        /// 读整个模板目录（目录不存在 = 成功空集合，等同首次安装）。
        /// 单个文件解析失败/缺 id/缺内嵌定义 → 跳过并记一条告警，绝不删改磁盘旧字节（可人工修复）。
        /// 文件按 Ordinal 排序读取 → 结果确定；同 ID 重复（手工拷贝）保留第一个并告警。
        /// IO 异常向上抛（调用方 catch + 记日志）。
        /// </summary>
        public static List<SkillTemplate> LoadDirectory(string dir, Encoding encoding, out List<string> warnings)
        {
            var templates = new List<SkillTemplate>();
            warnings = new List<string>();
            if (string.IsNullOrEmpty(dir)) return templates;
            if (!Directory.Exists(dir)) return templates;
            if (encoding == null) throw new ArgumentNullException("encoding");

            string[] files = Directory.GetFiles(dir, "*" + Extension);
            Array.Sort(files, StringComparer.Ordinal);

            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < files.Length; i++)
            {
                string file = files[i];
                string name = Path.GetFileName(file);
                string text = File.ReadAllText(file, encoding);

                SkillTemplate template;
                string error;
                if (!SkillDefV3TemplateJson.TryDeserialize(text, out template, out error) || template == null)
                {
                    warnings.Add("模板文件「" + name + "」解析失败（" + (error ?? "未知原因") + "），已跳过，原文件未改动");
                    continue;
                }
                if (string.IsNullOrEmpty(template.Id))
                {
                    warnings.Add("模板文件「" + name + "」缺少 id，已跳过，原文件未改动");
                    continue;
                }
                if (template.Definition == null)
                {
                    warnings.Add("模板文件「" + name + "」缺少内嵌定义 definition，已跳过，原文件未改动");
                    continue;
                }
                if (!seenIds.Add(template.Id))
                {
                    warnings.Add("模板文件「" + name + "」与已读文件同 ID「" + template.Id + "」，已跳过");
                    continue;
                }
                templates.Add(template);
            }
            return templates;
        }
    }

    /// <summary>磁盘模板与目录现有条目的合并决策（加载策略单源，供面板 switch，不在 UI 层再写一份判据）。</summary>
    public enum SkillForgeTemplateMergeAction
    {
        /// <summary>跳过：磁盘模板缺 id/缺内嵌定义（坏数据），或同 ID 撞到内置（基线/原型）模板。</summary>
        Skip = 0,
        /// <summary>原地覆盖：同 ID 的自定义（另存为）条目 → 用磁盘真值覆盖定义/元数据/交互包。</summary>
        OverrideInPlace = 1,
        /// <summary>新增：目录里没有同 ID 条目。</summary>
        Add = 2,
    }

    /// <summary>
    /// 另存为模板的加载合并规则（纯函数，xUnit 直接断言）。
    /// 核心语义：磁盘上的模板是用户真值 —— 目录里由定义重新派生的同 ID 条目（类别启发式/自动描述/预算估值）
    /// 必须让位；但内置模板（基线/原型种子）永不被覆盖，否则会把内置条目显示成用户定义。
    /// </summary>
    public static class SkillForgeTemplateMerge
    {
        public static SkillForgeTemplateMergeAction Decide(SkillTemplate prior, SkillTemplate disk)
        {
            if (disk == null || string.IsNullOrEmpty(disk.Id) || disk.Definition == null)
                return SkillForgeTemplateMergeAction.Skip;
            if (prior == null) return SkillForgeTemplateMergeAction.Add;
            return prior.Source == SkillTemplateSource.SaveAs
                ? SkillForgeTemplateMergeAction.OverrideInPlace
                : SkillForgeTemplateMergeAction.Skip;
        }

        /// <summary>原地覆盖四字段（保留目录位置，避免左栏排序漂移）。</summary>
        public static void Apply(SkillTemplate prior, SkillTemplate disk)
        {
            if (prior == null || disk == null) return;
            prior.Definition = disk.Definition;
            prior.Meta = disk.Meta;
            prior.Interaction = disk.Interaction;
            prior.Source = disk.Source;
        }
    }
}
