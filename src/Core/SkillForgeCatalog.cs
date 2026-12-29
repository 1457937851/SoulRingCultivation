using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DouluoDalu
{
    // ============================================================================================
    // M8-05a 魂技工坊纯核心层（零 Unity / BepInEx / Harmony 引用，离线 xUnit 直接断言）。
    // 服务 D17 拍板的「左目录右编辑双栏」骨架：
    //   · 目录工作台：以 04 模板目录索引（SkillTemplateCatalog）为真源，驱动八类筛选索引 + 搜索 + 模板列表；
    //   · 选用 = 深拷贝模板定义到右编辑区（编辑不污染模板库）；
    //   · 预览卡 = 模板预览描述 + 类别/流派/标签 + 预算分（G28 展示元数据已有值，派生估值归 c 片）；
    //   · 卡片流 = 瞄准 → 投送 → 效果块 →（特殊机制）→ 相位，线性只读结构可视化；
    //   · 三档披露壳：基础/高级/专家档切换 + 基础档 5 个高频旋钮预览（字段分层逻辑归 b 片）。
    // ============================================================================================

    /// <summary>卡片流节点种类（D17：瞄准→投送→效果块→相位，线性非自由节点图）。
    /// 片 5b-1（S5/H9）：卡片流兼作五层导航 —— 新增 Trigger（触发层）/ Passive（被动层）两卡；
    /// 只追加不改号（Phase=4 死槽保留：存量测试与 ParamGroupOf 语义仍引用）。</summary>
    public enum SkillForgeCardKind
    {
        Targeting = 0,
        Delivery = 1,
        Payload = 2,
        Handler = 3,
        Phase = 4,

        /// <summary>触发层卡（片 5b-1；主动技恒出现，被动技不出现）。</summary>
        Trigger = 5,

        /// <summary>被动层卡（片 5b-1；仅被动技出现，主动技不出现）。</summary>
        Passive = 6,

        /// <summary>
        /// 基础卡（批 C P3a 单档化，2026-12-11）：common 层参数 + 根层区段（魂技位/设计年份/加成项）
        /// + 身份组 + 演出组。**恒在卡片流最左**（主动/被动都有）；撤三档后它是「默认视图」。
        /// 只追加不改号（Phase=4 死槽继续不动）。
        /// </summary>
        Common = 7,
    }

    /// <summary>卡片流节点：种类 + 标题（线序列名/相位名）+ 关键参数摘要（只读呈现）。</summary>
    public sealed class SkillForgeCardNode
    {
        public SkillForgeCardKind Kind;
        public string Title = "";
        public string Summary = "";
        /// <summary>效果块卡片对应的 payload 下标（非效果块卡片为 -1）；供右栏增删排序按钮接线。</summary>
        public int PayloadIndex = -1;
    }

    /// <summary>预览卡数据（发现 UI 预览卡：预览描述 + 预算分；左栏行只渲染名字/复杂度/预览文本，无图标位——2026-12-08 清账）。</summary>
    public sealed class SkillForgePreviewCard
    {
        public string Id = "";
        public string Name = "";
        public SkillTemplateCategory Category = SkillTemplateCategory.Damage;
        public string School = "";
        public readonly List<string> Tags = new List<string>();
        public string Preview = "";
        public float Budget = 0f;
        public SkillTemplateSource Source = SkillTemplateSource.Archetype;
    }

    /// <summary>基础档单个旋钮（标签 + 当前值，只读预览；参数编辑归 b 片）。</summary>
    public sealed class SkillForgeKnob
    {
        public string Label = "";
        public string Value = "";
    }

    /// <summary>模板类别中文名（八类目录索引显示；单一真源，UI 与测试共用）。</summary>
    public static class SkillForgeCategoryLabels
    {
        public static string ToLabel(SkillTemplateCategory category)
        {
            switch (category)
            {
                case SkillTemplateCategory.Displacement: return "位移";
                case SkillTemplateCategory.Damage: return "伤害";
                case SkillTemplateCategory.Buff: return "增益";
                case SkillTemplateCategory.Debuff: return "减益";
                case SkillTemplateCategory.Area: return "范围";
                case SkillTemplateCategory.Creation: return "创造";
                case SkillTemplateCategory.Passive: return "被动";
                case SkillTemplateCategory.Combo: return "组合";
                default: throw new ArgumentOutOfRangeException("category");
            }
        }

        /// <summary>八类固定顺序（目录索引按钮排布与测试共用，确定性）。</summary>
        public static readonly SkillTemplateCategory[] All = new[]
        {
            SkillTemplateCategory.Displacement,
            SkillTemplateCategory.Damage,
            SkillTemplateCategory.Buff,
            SkillTemplateCategory.Debuff,
            SkillTemplateCategory.Area,
            SkillTemplateCategory.Creation,
            SkillTemplateCategory.Passive,
            SkillTemplateCategory.Combo,
        };
    }

    /// <summary>
    /// 魂技工坊目录工作台（纯逻辑）：包 04 目录索引，供 05a 左栏目录 + 右栏只读结构可视化。
    /// 状态含左栏筛选（类别 + 搜索）与右栏编辑区（选中模板 id + 深拷贝定义 + 档位）。
    /// </summary>
    public sealed class SkillForgeWorkbench
    {
        private readonly SkillTemplateCatalog _catalog = new SkillTemplateCatalog();
        private string _selectedId = "";
        private SkillDefV3 _editorDef;

        public SkillForgeWorkbench(IEnumerable<SkillTemplate> templates)
        {
            if (templates != null)
            {
                foreach (var t in templates) _catalog.Add(t);
            }
        }

        /// <summary>
        /// 以 14 个原型模式种子建库（05a 骨架默认目录；面板现走 <see cref="FromAllTemplates"/>，此构造器供离线测试）。
        /// </summary>
        public static SkillForgeWorkbench FromArchetypes()
        {
            return new SkillForgeWorkbench(SkillDefV3TemplateSeeds.BuildArchetypes());
        }

        /// <summary>
        /// 全模板集（05b 已接线）：从头设计（空白）→ 14 原型种子（基础前置）→ 基线 505 适配（成品）。
        /// 基线行由调用方解析（SkillCsvV2Parser.ParseActiveCsv），不在此碰 CSV；另存为（来源③）走 <see cref="AddTemplate"/>。
        /// </summary>
        public static SkillForgeWorkbench FromAllTemplates(IEnumerable<ActiveSkillRowV2> baselineRows)
        {
            var list = new List<SkillTemplate>();
            list.Add(SkillDefV3TemplateSeeds.BuildFromScratchTemplate()); // C1：从头设计最前
            list.AddRange(SkillDefV3TemplateSeeds.BuildModuleTemplates());  // C1：瞄准/投送/特殊机制三模块其后
            list.AddRange(SkillDefV3TemplateSeeds.BuildArchetypes());       // 原型（基础前置）
            list.AddRange(SkillDefV3TemplateSeeds.AdaptBaselineActive(baselineRows)); // 成品基线
            return new SkillForgeWorkbench(list);
        }

        /// <summary>
        /// 全模板集（2026-12-07 片 1′ **模板源换轨**：v3 运行时库版）：从头设计 → 三模块 → 14 原型 → 基线 1082
        /// （578 主动 + 504 被动，带变体后缀 id 如 <c>TMPL_W01_A01a</c>）。
        /// <para>与 <see cref="FromAllTemplates(IEnumerable{ActiveSkillRowV2})"/> **逐字同构**，只把
        /// <c>AdaptBaselineActive(rows)</c> 换成 <see cref="SkillDefV3TemplateSeeds.AdaptBaselineDefs"/>；
        /// 旧 row 重载原样保留（<c>SkillForgeCatalogTests</c> / <c>SkillForgeModularTests</c> / <c>BatchBUiSmallTests</c>
        /// 三处存量用例仍走它，规格 §8 P1-4：只插新重载，不改旧路径）。</para>
        /// <para><b>为何基线必须改走 def</b>：v3 库是运行时真源，旧 <c>active_skill_defs.csv</c> 是它的降型快照（只有 17 列）
        /// ⇒ 走 CSV 会把 gate / modifiers / empower / segments / toggle / passive_link 等 V3 专有字段清空，
        /// 换皮会退化成「只剩壳」。<b>id 集连带换轨</b>：<see cref="BaselineSkillIds"/> 按
        /// <c>Source == Baseline</c> 从目录收集，本重载下自然变成 v3 带后缀 id 集（撞名校验语义随之对齐运行时）。</para>
        /// </summary>
        public static SkillForgeWorkbench FromAllTemplates(IEnumerable<SkillDefV3> baselineDefs)
        {
            var list = new List<SkillTemplate>();
            list.Add(SkillDefV3TemplateSeeds.BuildFromScratchTemplate()); // C1：从头设计最前
            list.AddRange(SkillDefV3TemplateSeeds.BuildModuleTemplates());  // C1：瞄准/投送/特殊机制三模块其后
            list.AddRange(SkillDefV3TemplateSeeds.BuildArchetypes());       // 原型（基础前置）
            list.AddRange(SkillDefV3TemplateSeeds.BuildShowcaseTemplates()); // 片 5：展示模板（零范例机制各一条）
            list.AddRange(SkillDefV3TemplateSeeds.AdaptBaselineDefs(baselineDefs)); // 成品基线（v3 全量 1082）
            return new SkillForgeWorkbench(list);
        }

        /// <summary>另存为模板入库（来源③；ID 空/重复返回 false，不静默覆盖）。</summary>
        public bool AddTemplate(SkillTemplate template)
        {
            return _catalog.Add(template);
        }

        /// <summary>移除本地模板（F11 自删）：命中移除（若正是当前选中则清空选择与编辑区定义）返回 true；未命中 false。</summary>
        public bool RemoveTemplate(string id)
        {
            if (string.IsNullOrEmpty(id)) return false;
            bool removed = _catalog.Remove(id);
            if (removed && string.Equals(_selectedId, id, StringComparison.Ordinal))
            {
                _selectedId = "";
                _editorDef = null;
            }
            return removed;
        }

        /// <summary>全部模板（插入序；供 UI 建索引/查重等单次遍历）。</summary>
        public IReadOnlyList<SkillTemplate> Templates { get { return _catalog.Templates; } }

        /// <summary>
        /// 按 skill_id 更新已有自定义模板目录条目（Definition 与 Meta 替换，保留原 Id/Interaction，避免再保存留旧定义）。
        /// 命中返回 true；未命中返回 false（调用方走 WrapCustomForCatalog + AddTemplate 新增）。
        /// </summary>
        public bool UpdateCustomBySkillId(string skillId, SkillTemplate fresh)
        {
            if (string.IsNullOrEmpty(skillId) || fresh == null) return false;
            var list = _catalog.Templates;
            for (int i = 0; i < list.Count; i++)
            {
                var t = list[i];
                if (t != null && t.Definition != null && string.Equals(t.Definition.SkillId, skillId, StringComparison.Ordinal))
                {
                    t.Definition = fresh.Definition;
                    if (fresh.Meta != null) t.Meta = fresh.Meta;
                    return true;
                }
            }
            return false;
        }

        /// <summary>目录内全部模板 ID（供另存为防撞；插入序确定性）。</summary>
        public ISet<string> CollectTemplateIds()
        {
            var set = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < _catalog.Templates.Count; i++)
            {
                var t = _catalog.Templates[i];
                if (t != null && !string.IsNullOrEmpty(t.Id)) set.Add(t.Id);
            }
            return set;
        }

        /// <summary>
        /// 目录内**全部模板**的定义（批 B · 件 1：编辑器整库 lint 视图的唯一取用口）。
        /// <para>口径：插入序、跳过空定义（源里 5 类模板 = 从头设计/三模块/原型/基线成品/另存为都算「库里有什么」——
        /// 库级判据要看的是**同一武魂池里还有谁**，漏掉基线就判不出「共享技与某魂本地技同名」；空定义/部分模板
        /// 不带 variant_group 与 shared_for，进不进都不产生库级条目）。</para>
        /// <para>不缓存：一个模板库 ~500 条，构建是一次指针拷贝；库级判据本身 O(n)（只在 variant_group/shared 有值时才深扫），
        /// 编辑器每次改参跑一遍仍在微秒量级，换来的确定性比省这点分配更值（缓存要跟 AddTemplate/UpdateCustomBySkillId 同步失效）。</para>
        /// </summary>
        public List<SkillDefV3> CollectLibraryDefs()
        {
            var list = new List<SkillDefV3>(_catalog.Templates.Count);
            for (int i = 0; i < _catalog.Templates.Count; i++)
            {
                var t = _catalog.Templates[i];
                if (t == null || t.Definition == null) continue;
                list.Add(t.Definition);
            }
            return list;
        }

        /// <summary>
        /// 基线技能 ID 集（供编辑器 lint 撞名校验；CUST_ 前缀命名空间防覆盖基线）。
        /// <para>按 <see cref="SkillTemplateSource.Baseline"/> 从目录收集 ⇒ 2026-12-07 片 1′ 换轨后（面板走
        /// <see cref="FromAllTemplates(IEnumerable{SkillDefV3})"/>）这里是 **v3 带后缀 id 集**（<c>W01_A01a</c> 类，1082 条），
        /// 与运行时真源一致；旧 row 重载下仍是 CSV 的 505 条无后缀 id（两条路径各自自洽）。</para>
        /// <para>副作用登记（规格 §8 P1-7，已知改善）：存量自定义被动若引用无后缀 id，换轨后会新增
        /// <c>passive_link_dangling</c> 红——运行时本就哑链接，此前是编辑器假绿。</para>
        /// </summary>
        public ISet<string> BaselineSkillIds
        {
            get
            {
                var set = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < _catalog.Templates.Count; i++)
                {
                    var t = _catalog.Templates[i];
                    if (t != null && t.Source == SkillTemplateSource.Baseline && t.Definition != null && !string.IsNullOrEmpty(t.Definition.SkillId))
                        set.Add(t.Definition.SkillId);
                }
                return set;
            }
        }

        // ---------------- 左栏：目录索引 + 筛选 + 搜索 ----------------

        public int CountAll { get { return _catalog.Count; } }

        /// <summary>八类筛选索引计数（某类别下模板数）。</summary>
        public int CountInCategory(SkillTemplateCategory category)
        {
            int n = 0;
            for (int i = 0; i < _catalog.Templates.Count; i++)
            {
                if (_catalog.Templates[i].Meta.Category == category) n++;
            }
            return n;
        }

        /// <summary>当前左栏筛选类别（null = 全部）。</summary>
        public SkillTemplateCategory? CategoryFilter { get; set; }

        /// <summary>当前左栏搜索文本（空 = 不限；匹配 id/名称/预览/标签）。</summary>
        public string SearchText { get; set; }

        /// <summary>按左栏当前筛选 + 搜索查询（纯函数，插入序确定性）。</summary>
        public List<SkillTemplate> Query()
        {
            var q = new SkillTemplateQuery
            {
                Category = CategoryFilter,
                Text = SearchText == null ? "" : SearchText,
            };
            return SortForDisplay(WithFromScratch(_catalog.Filter(q), q.Text));
        }

        /// <summary>指定类别 + 文本的查询（不依赖状态，供 UI 与测试直调）。</summary>
        public List<SkillTemplate> Query(SkillTemplateCategory? category, string text)
        {
            var q = new SkillTemplateQuery
            {
                Category = category,
                Text = text == null ? "" : text,
            };
            return SortForDisplay(WithFromScratch(_catalog.Filter(q), q.Text));
        }

        // ---------------- 目录展示排序（C1） ----------------

        /// <summary>从头设计模板固定 ID（排序判最前 + 测试稳定引用；单源自 SkillTemplateRules.FromScratchSlug）。</summary>
        public const string FromScratchTemplateId = SkillTemplateRules.Prefix + SkillTemplateRules.FromScratchSlug;

        /// <summary>
        /// 目录展示排序键（C1）：从头设计(0) → 模块模板(1) → 原型/基础前置(2) → 成品基线(3) → 另存为自定义(4)。
        /// 空/未知模板殿后(5)；同键内保持插入序（稳定）。
        /// </summary>
        public static int DisplayOrderKey(SkillTemplate t)
        {
            if (t == null) return 5;
            if (string.Equals(t.Id, FromScratchTemplateId, StringComparison.Ordinal)) return 0;
            if (SkillForgeModular.IsModuleTemplateId(t.Id)) return 1;
            switch (t.Source)
            {
                case SkillTemplateSource.Archetype: return 2;
                case SkillTemplateSource.Baseline: return 3;
                case SkillTemplateSource.SaveAs: return 4;
                default: return 5;
            }
        }

        /// <summary>
        /// 从头设计入口不受类别过滤排除（C1 补）：类别筛选时若被过滤掉则补插最前，搜索文本仍过滤。
        /// 文本匹配复用 catalog.Filter（单一真源，不另写 id/名称/预览/标签匹配）。
        /// </summary>
        private List<SkillTemplate> WithFromScratch(List<SkillTemplate> filtered, string text)
        {
            if (filtered == null) return filtered;
            for (int i = 0; i < filtered.Count; i++)
            {
                if (filtered[i] != null && string.Equals(filtered[i].Id, FromScratchTemplateId, StringComparison.Ordinal))
                    return filtered; // 已含（类别不限/组合）
            }
            var scratch = _catalog.Find(FromScratchTemplateId);
            if (scratch == null) return filtered;
            // 文本过滤复用 catalog.Filter（类别不限），仅查从头设计是否命中
            var hits = _catalog.Filter(new SkillTemplateQuery { Category = null, Text = text == null ? "" : text });
            for (int i = 0; i < hits.Count; i++)
            {
                if (string.Equals(hits[i].Id, FromScratchTemplateId, StringComparison.Ordinal))
                {
                    filtered.Insert(0, scratch);
                    break;
                }
            }
            return filtered;
        }

        /// <summary>稳定排序：按 DisplayOrderKey 分桶（0..5）重组，桶内保持原插入序（分类筛选/搜索后顺序仍稳定）。</summary>
        private static List<SkillTemplate> SortForDisplay(List<SkillTemplate> list)
        {
            if (list == null || list.Count <= 1) return list;
            var buckets = new List<SkillTemplate>[6];
            for (int i = 0; i < buckets.Length; i++) buckets[i] = new List<SkillTemplate>();
            for (int i = 0; i < list.Count; i++)
            {
                int key = DisplayOrderKey(list[i]);
                buckets[key].Add(list[i]);
            }
            var result = new List<SkillTemplate>(list.Count);
            for (int i = 0; i < buckets.Length; i++) result.AddRange(buckets[i]);
            return result;
        }

        // ---------------- 右栏：选用 → 复制 → 编辑区状态 ----------------

        public string SelectedId { get { return _selectedId; } }

        public bool HasSelection { get { return !string.IsNullOrEmpty(_selectedId); } }

        public SkillTemplate Selected { get { return _catalog.Find(_selectedId); } }

        /// <summary>右编辑区持有的定义深拷贝（未选时 null；编辑此对象不影响模板库真源）。</summary>
        public SkillDefV3 EditorDefinition { get { return _editorDef; } }

        /// <summary>
        /// 选用模板：按 id 深拷贝其定义到右编辑区（SkillDefV3Json 往返克隆）。
        /// 命中并克隆成功返回拷贝定义；未命中/克隆失败返回 null 且不改变当前选择。
        /// </summary>
        public SkillDefV3 Select(string id)
        {
            var template = _catalog.Find(id);
            if (template == null || template.Definition == null) return null;
            string json;
            try
            {
                json = SkillDefV3Json.Serialize(template.Definition);
            }
            catch (ArgumentException)
            {
                // 定义含 NaN/Infinity 浮点值（或非法枚举值）时序列化拒绝（SkillDefV3Json.Fmt 抛 ArgumentException），
                // 对齐「克隆失败返回 null 且不改变当前选择」契约（模板数据由 04 lint 拦截，这里兜底防御）。
                return null;
            }
            SkillDefV3 clone;
            string error;
            if (!SkillDefV3Json.TryDeserialize(json, out clone, out error)) return null;
            _selectedId = template.Id;
            _editorDef = clone;
            return clone;
        }

        /// <summary>
        /// 把撤销/重做恢复出的定义快照设回编辑区（替换当前编辑定义；不影响模板库真源）。
        /// 快照由 <see cref="SkillForgeHistory"/> 的 JSON 往返生成，已是独立深拷贝。
        /// </summary>
        public void ApplyEditorDefinition(SkillDefV3 def)
        {
            _editorDef = def;
        }

        // ---------------- 预览卡 + 卡片流 + 基础档预览（纯函数） ----------------

        /// <summary>由模板构建预览卡（预算分展示 04 元数据已有值；派生估值归 c 片）。</summary>
        public static SkillForgePreviewCard BuildPreview(SkillTemplate template)
        {
            var card = new SkillForgePreviewCard();
            if (template == null) return card;
            card.Id = template.Id ?? "";
            card.Source = template.Source;
            if (template.Definition != null)
            {
                card.Name = template.Definition.Name ?? "";
            }
            if (template.Meta != null)
            {
                card.Category = template.Meta.Category;
                card.School = template.Meta.School ?? "";
                card.Preview = template.Meta.Preview ?? "";
                card.Budget = template.Meta.Budget;
                if (template.Meta.Tags != null)
                {
                    for (int i = 0; i < template.Meta.Tags.Count; i++) card.Tags.Add(template.Meta.Tags[i] ?? "");
                }
            }
            return card;
        }

        /// <summary>
        /// 抽取定义的效果块线性卡片流（D17）：瞄准 → 投送 → 效果块×N →（特殊机制，非 None 时）。
        /// 只读结构可视化；增删排序/参数编辑归 b 片。默认瞄准/投送俱在（向后兼容）。
        /// <para>2026-12-08 清账：**相位卡已撤**——<c>phase_hooks</c> 零运行时消费（改了不生效），一张点了也改不了、
        /// 还挂着「相位挂载」字样的卡就是死路。存量相位值静默忽略（数据层不动）。</para>
        /// </summary>
        public static List<SkillForgeCardNode> BuildCardFlow(SkillDefV3 def)
        {
            return BuildCardFlow(def, new SkillForgeStagePresence());
        }

        /// <summary>
        /// 模块化卡片流（C1）：按阶段存在标记决定是否渲染瞄准/投送卡（缺即不渲染，供完整性告警提示）。
        /// 钩子卡仍由 SpecialHandler != None 表达；效果块不变；相位卡已撤（见单参形注释）。
        /// </summary>
        public static List<SkillForgeCardNode> BuildCardFlow(SkillDefV3 def, SkillForgeStagePresence presence)
        {
            var cards = new List<SkillForgeCardNode>();
            if (def == null) return cards;
            if (presence == null) presence = new SkillForgeStagePresence();

            bool passive = def.Kind == SkillDefKind.Passive;

            // 批 C P3a（单档化，2026-12-11）：基础卡恒在卡片流**最左**（主动/被动都加）——
            // 它承 common 层参数 + 根层区段（魂技位/设计年份/加成项）+ 身份组 + 演出组；
            // 撤三档后它就是默认视图（原「基础档 6 旋钮」那一层）。
            cards.Add(new SkillForgeCardNode
            {
                Kind = SkillForgeCardKind.Common,
                Title = "基础",
                Summary = string.IsNullOrEmpty(def.Name) ? "类型 / 冷却 / 消耗 / 身份 / 演出" : def.Name,
            });

            if (passive)
            {
                // 片 5b-1（S5/H9）：被动技只显示被动层卡（生效条件 + 属性加成；目标/触发/投送/效果块均不适用）。
                string triggerWire = SkillV2Enums.ToWire(def.PassiveTrigger);
                cards.Add(new SkillForgeCardNode
                {
                    Kind = SkillForgeCardKind.Passive,
                    Title = ForgePanelLayerNav.LabelOf(ForgeFieldMetaTable.LayerPassive, "trigger", triggerWire),
                    Summary = DescribePassiveEffects(def),
                });
            }
            else
            {
                if (presence.HasTargeting)
                {
                    cards.Add(new SkillForgeCardNode
                    {
                        Kind = SkillForgeCardKind.Targeting,
                        Title = SkillForgeFieldLabels.Targeting(SkillV2Enums.ToWire(def.Targeting)),
                        Summary = DescribeTarget(def),
                    });
                }

                // 片 5b-1：触发层卡（什么时候释放）——主动技恒在（触发由 delivery/修饰键派生，总能表达）。
                cards.Add(new SkillForgeCardNode
                {
                    Kind = SkillForgeCardKind.Trigger,
                    Title = ForgePanelLayerNav.LabelOf(ForgeFieldMetaTable.LayerTrigger, "kind",
                        ForgePanelLayerMap.ResolveTriggerKind(def)),
                    Summary = DescribeTrigger(def),
                });

                if (presence.HasDelivery)
                {
                    cards.Add(new SkillForgeCardNode
                    {
                        Kind = SkillForgeCardKind.Delivery,
                        Title = ForgePanelLayerNav.LabelOf(ForgeFieldMetaTable.LayerDeliveryCommon, "kind",
                            ForgePanelLayerMap.ResolveDeliveryKind(def)),
                        Summary = DescribeParams(def.DeliveryParams),
                    });
                }

                for (int i = 0; i < def.Payloads.Count; i++)
                {
                    var p = def.Payloads[i];
                    if (p == null) continue;
                    cards.Add(new SkillForgeCardNode
                    {
                        Kind = SkillForgeCardKind.Payload,
                        Title = SkillForgeFieldLabels.PayloadKind(SkillV2Enums.ToWire(p.Kind)),
                        Summary = DescribeParams(p.Params),
                        PayloadIndex = i,
                    });
                }
            }

            if (def.SpecialHandler != SkillSpecialHandler.None)
            {
                cards.Add(new SkillForgeCardNode
                {
                    Kind = SkillForgeCardKind.Handler,
                    Title = SkillForgeFieldLabels.SpecialHandler(SkillV2Enums.ToWire(def.SpecialHandler)),
                    Summary = SkillForgeFieldLabels.SpecialHandlerConcept(),
                });
            }

            return cards;
        }

        /// <summary>基础档 5 个高频旋钮预览（模板/大小/伤害/冷却/目标；只读，参数编辑归 b 片）。</summary>
        public static List<SkillForgeKnob> BuildBasicKnobs(SkillTemplate template)
        {
            var knobs = new List<SkillForgeKnob>();
            if (template == null || template.Definition == null)
            {
                for (int i = 0; i < 5; i++) knobs.Add(new SkillForgeKnob { Label = "", Value = "" });
                return knobs;
            }
            var def = template.Definition;
            knobs.Add(new SkillForgeKnob { Label = "模板", Value = string.IsNullOrEmpty(def.Name) ? template.Id : def.Name });
            knobs.Add(new SkillForgeKnob { Label = "大小", Value = PickTargetSize(def) });
            knobs.Add(new SkillForgeKnob { Label = "伤害", Value = PickDamage(def) });
            knobs.Add(new SkillForgeKnob { Label = "冷却", Value = Fmt(def.Cd) + "s" });
            knobs.Add(new SkillForgeKnob { Label = "目标", Value = SkillV2Enums.ToWire(def.Targeting) });
            return knobs;
        }

        // ---------------- 摘要辅助 ----------------

        private static string DescribeTarget(SkillDefV3 def)
        {
            // 瞄准卡摘要：目标形状关键参数（radius/angle/range/length/width）。
            string raw = DescribeParams(def.TargetParams);
            return string.IsNullOrEmpty(raw) ? "—" : raw;
        }

        /// <summary>触发卡摘要（片 5b-1）：按触发形态挑关键数（引导时长/附加窗口/受击窗口）。</summary>
        private static string DescribeTrigger(SkillDefV3 def)
        {
            string trigger = ForgePanelLayerMap.ResolveTriggerKind(def);
            switch (trigger)
            {
                case "channel_hold":
                    {
                        string duration;
                        if (def.DeliveryParams != null && def.DeliveryParams.TryGetValue("duration", out duration))
                            return "引导 " + duration + " 秒";
                        return "按住引导";
                    }
                case "empower":
                    {
                        SkillDefEmpowerV3 e = def.Empower;
                        if (e == null) return "攻击时附带";
                        string type = SkillDefV3Wire.WindowTypeToWire(e.WindowType);
                        return string.Equals(type, "count", StringComparison.Ordinal)
                            ? "窗口 " + e.WindowCount.ToString(CultureInfo.InvariantCulture) + " 次"
                            : "窗口 " + Fmt(e.WindowTime) + " 秒";
                    }
                case "reactive_window":
                    {
                        string window;
                        if (def.DeliveryParams != null && def.DeliveryParams.TryGetValue("window", out window))
                            return "受击窗口 " + window + " 秒";
                        return "受击时";
                    }
                default:
                    return "按下立即";
            }
        }

        /// <summary>被动卡摘要（片 5b-1）：属性行数与首行摘要。</summary>
        private static string DescribePassiveEffects(SkillDefV3 def)
        {
            if (def.PassiveEffects == null || def.PassiveEffects.Count == 0) return "暂无属性加成";
            var sb = new StringBuilder();
            int n = 0;
            foreach (KeyValuePair<string, string> kv in def.PassiveEffects)
            {
                if (n > 0) sb.Append(' ');
                if (n >= 2) { sb.Append('…'); break; }
                sb.Append(ForgePanelLayerNav.StatLabel(kv.Key)).Append(' ').Append(kv.Value);
                n++;
            }
            return sb.ToString();
        }

        private static string DescribeParams(Dictionary<string, string> map)
        {
            // 参数摘要中文化（Fix 6）：k=v 直露改「讲结果」的人话（长度 12 宽度 1.6），与自动描述同风格。
            if (map == null || map.Count == 0) return "—";
            var sb = new StringBuilder();
            int n = 0;
            foreach (var kv in map)
            {
                if (n > 0) sb.Append(' ');
                if (n >= 4) { sb.Append('…'); break; }
                sb.Append(SkillForgeFieldLabels.ParamKey(kv.Key)).Append(' ').Append(SkillForgeFieldLabels.ParamValue(kv.Key, kv.Value));
                n++;
            }
            return sb.ToString();
        }

        private static string PickTargetSize(SkillDefV3 def)
        {
            if (def.TargetParams != null)
            {
                string v;
                if (def.TargetParams.TryGetValue("radius", out v)) return v;
                if (def.TargetParams.TryGetValue("angle", out v)) return v + "°";
                if (def.TargetParams.TryGetValue("length", out v)) return v;
                if (def.TargetParams.TryGetValue("width", out v)) return v;
            }
            return "—";
        }

        private static string PickDamage(SkillDefV3 def)
        {
            for (int i = 0; i < def.Payloads.Count; i++)
            {
                var p = def.Payloads[i];
                if (p == null || p.Kind != SkillPayloadKind.Damage || p.Params == null) continue;
                string v;
                if (p.Params.TryGetValue("scale", out v)) return v + "×";
            }
            return Fmt(def.DmgScale) + "×";
        }

        private static string Fmt(float v)
        {
            return v.ToString("0.##", CultureInfo.InvariantCulture);
        }
    }

    // ============================================================================================
    // 2026-12-07 片 1b（§8 P0-8）：左栏模板列表分页规则（**纯函数**，宿主只做渲染）。
    //
    // 问题：目录换轨到 v3 全量后 ≈1082 行（1 从头设计 + 14 原型 + 1082 基线/展示），
    // `RebuildTemplateList` 每行约 10 个 GameObject，且 `OnSearchChanged` 每次按键都整表重建
    // ⇒ 一次按键实例化上万个 GameObject（帧卡死）。分页把「活着的行」钳到一页内（默认 60 行 ≈ 600 个物体）。
    //
    // 口径（务必与宿主一致，禁第二套判据）：
    //   · 页码 0 基；`PageCount(total) = max(1, ceil(total / PageSize))`（空结果也留 1 页，页码永远不出现 0/0）；
    //   · 页码一律过 `ClampPage`：筛选变化后可先复位到 0，但宿主即便忘了复位也不会越界；
    //   · `VisibleCount` = 本页实际渲染条数（末页可能不满）。
    // 这三个量就是「渲染子集 ↔ 完整筛选结果」的全部关系，测试直接断言它们（无需拉起 UI）。
    // ============================================================================================
    public static class SkillForgeListPaging
    {
        /// <summary>每页条数（60 行 × 64px ≈ 3840px 内容，滚动一屏多；行数上限由此保证）。</summary>
        public const int DefaultPageSize = 60;

        /// <summary>总条数 → 页数（空结果 = 1 页；<paramref name="total"/> 为负按 0 处理）。</summary>
        public static int PageCount(int total, int pageSize = DefaultPageSize)
        {
            int size = pageSize > 0 ? pageSize : DefaultPageSize;
            if (total <= 0) return 1;
            return (total + size - 1) / size;
        }

        /// <summary>页码夹持到 [0, PageCount-1]（宿主状态与外部的唯一入口）。</summary>
        public static int ClampPage(int page, int total, int pageSize = DefaultPageSize)
        {
            int last = PageCount(total, pageSize) - 1;
            if (page < 0) return 0;
            return page > last ? last : page;
        }

        /// <summary>本页第一条在完整结果里的下标（越界返回 0）。</summary>
        public static int FirstIndex(int page, int total, int pageSize = DefaultPageSize)
        {
            int size = pageSize > 0 ? pageSize : DefaultPageSize;
            int clamped = ClampPage(page, total, pageSize);
            return clamped * size;
        }

        /// <summary>本页实际条数（末页不满；空结果 = 0）。</summary>
        public static int VisibleCount(int page, int total, int pageSize = DefaultPageSize)
        {
            if (total <= 0) return 0;
            int size = pageSize > 0 ? pageSize : DefaultPageSize;
            int first = FirstIndex(page, total, pageSize);
            int remain = total - first;
            return remain > size ? size : remain;
        }

        /// <summary>渲染子集（**新列表**，元素是原列表引用；不改输入）。超出上限的条目不进渲染。</summary>
        public static List<SkillTemplate> PageSlice(IReadOnlyList<SkillTemplate> all, int page, int pageSize = DefaultPageSize)
        {
            var slice = new List<SkillTemplate>();
            if (all == null) return slice;
            int total = all.Count;
            int first = FirstIndex(page, total, pageSize);
            int count = VisibleCount(page, total, pageSize);
            for (int i = 0; i < count; i++)
            {
                int at = first + i;
                if (at >= total) break;
                slice.Add(all[at]);
            }
            return slice;
        }

        /// <summary>
        /// 页码文本（左栏页脚）。<paramref name="total"/> 为 0 时给「无结果」，不显示 1/0 这种假页码。
        /// </summary>
        public static string PageLabel(int page, int total, int pageSize = DefaultPageSize)
        {
            if (total <= 0) return "无匹配";
            int pages = PageCount(total, pageSize);
            int clamped = ClampPage(page, total, pageSize);
            return "第 " + (clamped + 1).ToString(CultureInfo.InvariantCulture)
                 + "/" + pages.ToString(CultureInfo.InvariantCulture)
                 + " 页 · 共 " + total.ToString(CultureInfo.InvariantCulture) + " 条";
        }
    }
}
