using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // SkillDefV3 模板库数据模型（M8-04d；纯核心层，零 Unity / BepInEx / Harmony 引用）
    // 见 .scratch/m8-custom-soul-skill-platform/spec.md §6.11 与 issues/04-skilldefv3-model-lint-templates.md d 片。
    //
    // 模板 = 定义(SkillDefV3) + 元数据(类别/流派/标签/预览/预算分) + 交互细节默认包(R1：瞄准反馈/距离模式/施法模式/失败反馈)。
    // 目录索引 = 分类树降级产物（位移/伤害/增益/减益/范围/创造/被动/组合）；发现 UI（浏览/预览卡）归 05 单。
    // 三来源见 SkillDefV3TemplateSeeds：①基线 505 适配 ②原型模式种子(≥12) ③服主"另存为模板"。
    // 组合是模板不是控件：field_tag/finisher 等组合接线字段只留高级模式（本片不落地，见种子注释）。
    // ============================================================================================

    /// <summary>模板目录类别（JSON 键 `category`；分类树降级为目录索引的八类）。</summary>
    public enum SkillTemplateCategory
    {
        Displacement,   // 位移
        Damage,         // 伤害
        Buff,           // 增益
        Debuff,         // 减益
        Area,           // 范围
        Creation,       // 创造
        Passive,        // 被动
        Combo           // 组合
    }

    /// <summary>模板来源（JSON 键 `source`：基线适配 / 原型模式种子 / 另存为）。</summary>
    public enum SkillTemplateSource
    {
        Baseline,
        Archetype,
        SaveAs
    }

    /// <summary>R1 交互细节：瞄准反馈模式（G14 ①投影②高亮）。</summary>
    public enum SkillTemplateAimFeedback
    {
        None,
        Projection,
        Highlight,
        Both
    }

    /// <summary>R1 交互细节：距离模式（G15 distanceMode：固定距离 / 点选型 / 到目标单位）。</summary>
    public enum SkillTemplateDistanceMode
    {
        Fixed,
        AimPoint,
        ToTarget
    }

    /// <summary>R1 交互细节：施法模式（G16：瞬发 / 按住瞄准 / 引导）。</summary>
    public enum SkillTemplateCastMode
    {
        Instant,
        HoldAim,
        Channel
    }

    /// <summary>R1 交互细节：失败反馈（G14 ④：无 / HUD 提示 / 音效）。</summary>
    public enum SkillTemplateFailFeedback
    {
        None,
        Hud,
        Audio
    }

    /// <summary>模板枚举线序列名 + 转换（JSON 取值，InvariantCulture 无关，Ordinal 一致）。</summary>
    public static class SkillTemplateWire
    {
        public static string CategoryToWire(SkillTemplateCategory v)
        {
            switch (v)
            {
                case SkillTemplateCategory.Displacement: return "displacement";
                case SkillTemplateCategory.Damage: return "damage";
                case SkillTemplateCategory.Buff: return "buff";
                case SkillTemplateCategory.Debuff: return "debuff";
                case SkillTemplateCategory.Area: return "area";
                case SkillTemplateCategory.Creation: return "creation";
                case SkillTemplateCategory.Passive: return "passive";
                case SkillTemplateCategory.Combo: return "combo";
                default: throw new ArgumentOutOfRangeException("v");
            }
        }

        public static bool TryParseCategory(string raw, out SkillTemplateCategory v)
        {
            v = SkillTemplateCategory.Damage;
            if (raw == null) return false;
            switch (raw.Trim())
            {
                case "displacement": v = SkillTemplateCategory.Displacement; return true;
                case "damage": v = SkillTemplateCategory.Damage; return true;
                case "buff": v = SkillTemplateCategory.Buff; return true;
                case "debuff": v = SkillTemplateCategory.Debuff; return true;
                case "area": v = SkillTemplateCategory.Area; return true;
                case "creation": v = SkillTemplateCategory.Creation; return true;
                case "passive": v = SkillTemplateCategory.Passive; return true;
                case "combo": v = SkillTemplateCategory.Combo; return true;
                default: return false;
            }
        }

        public static string SourceToWire(SkillTemplateSource v)
        {
            switch (v)
            {
                case SkillTemplateSource.Baseline: return "baseline";
                case SkillTemplateSource.Archetype: return "archetype";
                case SkillTemplateSource.SaveAs: return "save_as";
                default: throw new ArgumentOutOfRangeException("v");
            }
        }

        public static bool TryParseSource(string raw, out SkillTemplateSource v)
        {
            v = SkillTemplateSource.Baseline;
            if (raw == null) return false;
            switch (raw.Trim())
            {
                case "baseline": v = SkillTemplateSource.Baseline; return true;
                case "archetype": v = SkillTemplateSource.Archetype; return true;
                case "save_as": v = SkillTemplateSource.SaveAs; return true;
                default: return false;
            }
        }

        public static string AimFeedbackToWire(SkillTemplateAimFeedback v)
        {
            switch (v)
            {
                case SkillTemplateAimFeedback.None: return "none";
                case SkillTemplateAimFeedback.Projection: return "projection";
                case SkillTemplateAimFeedback.Highlight: return "highlight";
                case SkillTemplateAimFeedback.Both: return "both";
                default: throw new ArgumentOutOfRangeException("v");
            }
        }

        public static bool TryParseAimFeedback(string raw, out SkillTemplateAimFeedback v)
        {
            v = SkillTemplateAimFeedback.None;
            if (raw == null) return false;
            switch (raw.Trim())
            {
                case "none": v = SkillTemplateAimFeedback.None; return true;
                case "projection": v = SkillTemplateAimFeedback.Projection; return true;
                case "highlight": v = SkillTemplateAimFeedback.Highlight; return true;
                case "both": v = SkillTemplateAimFeedback.Both; return true;
                default: return false;
            }
        }

        public static string DistanceModeToWire(SkillTemplateDistanceMode v)
        {
            switch (v)
            {
                case SkillTemplateDistanceMode.Fixed: return "fixed";
                case SkillTemplateDistanceMode.AimPoint: return "aim_point";
                case SkillTemplateDistanceMode.ToTarget: return "to_target";
                default: throw new ArgumentOutOfRangeException("v");
            }
        }

        public static bool TryParseDistanceMode(string raw, out SkillTemplateDistanceMode v)
        {
            v = SkillTemplateDistanceMode.Fixed;
            if (raw == null) return false;
            switch (raw.Trim())
            {
                case "fixed": v = SkillTemplateDistanceMode.Fixed; return true;
                case "aim_point": v = SkillTemplateDistanceMode.AimPoint; return true;
                case "to_target": v = SkillTemplateDistanceMode.ToTarget; return true;
                default: return false;
            }
        }

        public static string CastModeToWire(SkillTemplateCastMode v)
        {
            switch (v)
            {
                case SkillTemplateCastMode.Instant: return "instant";
                case SkillTemplateCastMode.HoldAim: return "hold_aim";
                case SkillTemplateCastMode.Channel: return "channel";
                default: throw new ArgumentOutOfRangeException("v");
            }
        }

        public static bool TryParseCastMode(string raw, out SkillTemplateCastMode v)
        {
            v = SkillTemplateCastMode.Instant;
            if (raw == null) return false;
            switch (raw.Trim())
            {
                case "instant": v = SkillTemplateCastMode.Instant; return true;
                case "hold_aim": v = SkillTemplateCastMode.HoldAim; return true;
                case "channel": v = SkillTemplateCastMode.Channel; return true;
                default: return false;
            }
        }

        public static string FailFeedbackToWire(SkillTemplateFailFeedback v)
        {
            switch (v)
            {
                case SkillTemplateFailFeedback.None: return "none";
                case SkillTemplateFailFeedback.Hud: return "hud";
                case SkillTemplateFailFeedback.Audio: return "audio";
                default: throw new ArgumentOutOfRangeException("v");
            }
        }

        public static bool TryParseFailFeedback(string raw, out SkillTemplateFailFeedback v)
        {
            v = SkillTemplateFailFeedback.None;
            if (raw == null) return false;
            switch (raw.Trim())
            {
                case "none": v = SkillTemplateFailFeedback.None; return true;
                case "hud": v = SkillTemplateFailFeedback.Hud; return true;
                case "audio": v = SkillTemplateFailFeedback.Audio; return true;
                default: return false;
            }
        }
    }

    /// <summary>
    /// 模板元数据（spec §6.11）：类别 / 流派 / 标签 / 预览描述 / 预算分。
    /// 流派 School 与定义 def.School 应一致（另存为时镜像填充，见 SkillDefV3TemplateSeeds.SaveAsTemplate）；
    /// 预算分是 G28 派生预算的元数据载体，估值实现归 05 单，本片只落字段与占位估算。
    /// </summary>
    public sealed class SkillTemplateMeta
    {
        public SkillTemplateCategory Category = SkillTemplateCategory.Damage;
        /// <summary>流派（主动六系之一；被动留空）。与 def.School 镜像，供目录筛选。</summary>
        public string School = "";
        public readonly List<string> Tags = new List<string>();
        /// <summary>预览描述（发现 UI 预览卡：自动描述 + 图标 + 预算分，UI 归 05）。</summary>
        public string Preview = "";
        /// <summary>预算分（G28；&lt;0 表示未估值，占位估算见工厂）。</summary>
        public float Budget = 0f;
    }

    /// <summary>
    /// 交互细节默认包（R1 规则 + G14-G16）：没有它"点点点"不成立——
    /// 挑模板即带默认瞄准反馈/距离模式/施法模式/失败反馈，用户微调而不是从零配。
    /// </summary>
    public sealed class SkillTemplateInteraction
    {
        public SkillTemplateAimFeedback AimFeedback = SkillTemplateAimFeedback.None;
        public SkillTemplateDistanceMode DistanceMode = SkillTemplateDistanceMode.Fixed;
        public SkillTemplateCastMode CastMode = SkillTemplateCastMode.Instant;
        public SkillTemplateFailFeedback FailFeedback = SkillTemplateFailFeedback.None;
    }

    /// <summary>模板 = 定义 + 元数据 + 交互细节默认包 + 来源（模板 ID 用 TMPL_ 前缀，与 skill_id 的 CUST_ 命名空间隔离）。</summary>
    public sealed class SkillTemplate
    {
        public string Id = "";
        public SkillDefV3 Definition = null;
        public SkillTemplateMeta Meta = new SkillTemplateMeta();
        public SkillTemplateInteraction Interaction = new SkillTemplateInteraction();
        public SkillTemplateSource Source = SkillTemplateSource.Archetype;
    }

    /// <summary>模板 ID 规则：TMPL_ 前缀防撞（与 CUST_ 技能命名空间、基线 skill_id 三者互不相撞）。</summary>
    public static class SkillTemplateRules
    {
        public const string Prefix = "TMPL_";

        /// <summary>自定义技能 skill_id 前缀（与模板 TMPL_ 前缀分命名空间；单源常量，杜绝散落硬编码）。</summary>
        public const string CustPrefix = "CUST_";

        /// <summary>从头设计（空白）模板 slug（C1）；完整 ID = Prefix + FromScratchSlug，目录排序/测试单一真源。</summary>
        public const string FromScratchSlug = "from_scratch";

        public static bool IsValidTemplateId(string id)
        {
            return !string.IsNullOrEmpty(id) && id.StartsWith(Prefix, StringComparison.Ordinal);
        }

        /// <summary>从技能 ID 派生模板 ID 基底（去 CUST_ 前缀再套 TMPL_，避免 TMPL_CUST_ 双前缀）。</summary>
        public static string DeriveBaseId(string skillId)
        {
            string s = skillId == null ? "" : skillId;
            if (s.StartsWith(CustPrefix, StringComparison.Ordinal))
            {
                s = s.Substring(CustPrefix.Length);
            }
            if (string.IsNullOrEmpty(s)) s = "template";
            return Prefix + s;
        }

        /// <summary>流派一致性校验：Meta.School 与 Definition.School 必须镜像一致（单一真源防漂移）。</summary>
        public static bool HasConsistentSchool(SkillTemplate template)
        {
            if (template == null || template.Definition == null) return false;
            return string.Equals(template.Meta == null ? "" : template.Meta.School, template.Definition.School, StringComparison.Ordinal);
        }
    }

    /// <summary>模板目录查询条件（发现 UI 的搜索筛选字段，UI 归 05 单）。</summary>
    public sealed class SkillTemplateQuery
    {
        /// <summary>类别过滤（null = 不限）。</summary>
        public SkillTemplateCategory? Category = null;
        /// <summary>流派过滤（空 = 不限）。</summary>
        public string School = "";
        /// <summary>标签过滤（空 = 不限；非空 = 须全部命中）。</summary>
        public readonly List<string> Tags = new List<string>();
        /// <summary>来源过滤（null = 不限）。</summary>
        public SkillTemplateSource? Source = null;
        /// <summary>全文搜索（匹配 id / 名称 / 预览 / 标签，空 = 不限）。</summary>
        public string Text = "";
    }

    /// <summary>
    /// 模板目录索引：分类树降级产物。Add 按 TMPL_ 唯一 ID 防撞；Filter 按查询条件筛选（纯函数，供 05 目录浏览复用）。
    /// </summary>
    public sealed class SkillTemplateCatalog
    {
        private readonly List<SkillTemplate> _templates = new List<SkillTemplate>();
        private readonly Dictionary<string, SkillTemplate> _byId = new Dictionary<string, SkillTemplate>(StringComparer.Ordinal);

        public int Count { get { return _templates.Count; } }

        public IReadOnlyList<SkillTemplate> Templates { get { return _templates; } }

        /// <summary>加入模板；ID 空或重复返回 false（不静默覆盖）。</summary>
        public bool Add(SkillTemplate template)
        {
            if (template == null) return false;
            string id = template.Id ?? "";
            if (!SkillTemplateRules.IsValidTemplateId(id)) return false;
            if (_byId.ContainsKey(id)) return false;
            _templates.Add(template);
            _byId[id] = template;
            return true;
        }

        /// <summary>按模板 ID 移除（F11 本地模板自删；命中移除返回 true，未命中返回 false）。</summary>
        public bool Remove(string id)
        {
            if (string.IsNullOrEmpty(id)) return false;
            if (!_byId.Remove(id)) return false;
            for (int i = 0; i < _templates.Count; i++)
            {
                if (_templates[i] != null && string.Equals(_templates[i].Id, id, StringComparison.Ordinal))
                {
                    _templates.RemoveAt(i);
                    return true;
                }
            }
            return true;
        }

        public SkillTemplate Find(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            SkillTemplate t;
            return _byId.TryGetValue(id, out t) ? t : null;
        }

        /// <summary>按查询筛选（返回新列表，顺序 = 插入序，确定性）。</summary>
        public List<SkillTemplate> Filter(SkillTemplateQuery q)
        {
            var result = new List<SkillTemplate>();
            if (q == null) return result;
            for (int i = 0; i < _templates.Count; i++)
            {
                if (Matches(_templates[i], q)) result.Add(_templates[i]);
            }
            return result;
        }

        private static bool Matches(SkillTemplate t, SkillTemplateQuery q)
        {
            if (q.Category.HasValue && t.Meta.Category != q.Category.Value) return false;
            if (!string.IsNullOrEmpty(q.School) &&
                !string.Equals(t.Meta.School, q.School, StringComparison.Ordinal)) return false;
            if (q.Source.HasValue && t.Source != q.Source.Value) return false;

            if (q.Tags.Count > 0)
            {
                var tags = new HashSet<string>(t.Meta.Tags, StringComparer.Ordinal);
                for (int i = 0; i < q.Tags.Count; i++)
                {
                    if (!tags.Contains(q.Tags[i])) return false;
                }
            }

            if (!string.IsNullOrEmpty(q.Text))
            {
                if (!ContainsText(t.Id, q.Text) &&
                    !ContainsText(t.Definition != null ? t.Definition.Name : "", q.Text) &&
                    !ContainsText(t.Meta.Preview, q.Text) &&
                    !AnyTagContains(t.Meta.Tags, q.Text))
                {
                    return false;
                }
            }
            return true;
        }

        private static bool ContainsText(string haystack, string needle)
        {
            return haystack != null && haystack.IndexOf(needle, StringComparison.Ordinal) >= 0;
        }

        private static bool AnyTagContains(List<string> tags, string needle)
        {
            for (int i = 0; i < tags.Count; i++)
            {
                if (ContainsText(tags[i], needle)) return true;
            }
            return false;
        }
    }
}
