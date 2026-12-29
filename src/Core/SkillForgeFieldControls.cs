using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // M8-05b1 参数→控件映射（G13 / UX 铁律⑦②；纯核心层，零 Unity）。
    // 把 04 单每字段控件元数据（type/default/range/control_kind + 机读 RangeSpec）转成编辑器控件描述。
    // 批 C P3a 单档化后**档位分层已退役**（基础/高级/专家三档切换器随面板一起删除，vestigial 的
    // SkillForgeTier 枚举及其 API 由退役批·R2b 清）：收集层只剩「全字段」一种视图，剩余的名字表
    // （隐藏 / 只读展示 / 撤编辑键 / 默认值隐藏 / 根层接管）全部是**与档位无关的独立闸**。
    // UI 渲染在 SkillForgePanel（b 片），本文件只出纯逻辑，xUnit 直接断言。
    // ============================================================================================

    /// <summary>编辑器控件描述（UI 按此渲染；无 UnityEngine 引用）。</summary>
    public sealed class SkillForgeControl
    {
        /// <summary>规范化字段路径（顶层键，或 `target_params.radius` 这类参数子键）。</summary>
        public string Field = "";
        /// <summary>人话标签（UI 左侧显示）。</summary>
        public string Label = "";
        public SkillDefControlKind ControlKind = SkillDefControlKind.Text;
        public SkillDefValueType ValueType = SkillDefValueType.String;
        public string DefaultValue = "";
        public string CurrentValue = "";
        /// <summary>机读取值范围（数值 Min/Max/Step 或枚举 Allowed；UI 与 lint 同源）。</summary>
        public SkillDefFieldRange RangeSpec = SkillDefFieldRange.None;
        public string RangeHint = "";
        /// <summary>Select 控件可选值（RangeSpec.Allowed 镜像；空 = 自由文本）。</summary>
        public IReadOnlyList<string> Options = Array.Empty<string>();

        public bool HasNumericBounds { get { return RangeSpec != null && RangeSpec.HasNumericBounds; } }
        public float Min { get { return RangeSpec != null && RangeSpec.Min.HasValue ? RangeSpec.Min.Value : 0f; } }
        public float Max { get { return RangeSpec != null && RangeSpec.Max.HasValue ? RangeSpec.Max.Value : 1f; } }
        public float Step { get { return RangeSpec != null && RangeSpec.Step.HasValue ? RangeSpec.Step.Value : 1f; } }
    }

    /// <summary>
    /// 字段名单单一真源（UI 与 xUnit 共用）。批 C P3a 单档化后这里不再有「档位」概念：
    /// 每份名单各是一道**独立闸**——隐藏（一律不露）/ 只读展示 / 撤编辑参数键 / 默认值隐藏 / 根层专项区段接管。
    /// </summary>
    public static class SkillForgeFieldLayering
    {
        /// <summary>常驻参数面板顶部的字段（不受档位/卡片选中影响），顶层字段列表应排除（避免与常驻行重复渲染）。</summary>
        public static bool IsPersistentTopLevel(string field)
        {
            return string.Equals(field, "wuhun_id", StringComparison.Ordinal);
        }

        /// <summary>
        /// 片 4a（2026-12-08）：**UI 隐藏名单**——这四个字段的编辑器从参数面板撤下，但**数据层一律保留**
        /// （meta / 中文标签 / GetValue-SetValue 访问器 / JSON 序列化全不动，顶层键与环境仍逐位不变）。
        /// 理由（零执行面证据）：
        ///   · <c>clamp_profile</c>：全仓零读取、零 lint，连 Capture 都不接；
        ///   · <c>phase_hooks</c>：有路由/闸消费（SkillRuntimeExtras / PassiveLinkRegistry 的「非壳字段」判定），
        ///     但无任何执行面读取者；编辑器与相位卡均已撤下（数据只读保留，2026-12-08 清账）；
        ///   · <c>gcd</c>：lint 自述「写 true 不生效」（gcd_not_wired）；
        ///   · <c>icon</c>：def.Icon 零运行时消费（HUD 技能条只画名字文字）。
        /// 批 C P1（2026-12-11 死字段清理，追加三项，净 7）：
        ///   · <c>def_version</c>：不是「没消费」而是「不该人管」——它是被动容器的版本门（lint 红
        ///     <c>passive_def_version_too_low</c> 会拦保存），面板没有「该抬到几」的知识 ⇒ 收回隐藏，
        ///     改由 Core 写时自动抬（<see cref="PassiveDefParamRules.EnsureContainerDefVersion"/>，只抬不降）。
        ///   · <c>template_ref</c>：v3 迁移期的模板引用，五层模型里已无读者（模板源头是 v3 模板种子，不是这个键）。
        ///   · <c>cost_item</c>：全库 113 行全空 + 无定价口径（尘 2026-12-11 拍「无法定价消耗价值，先不暴露」）。
        /// 🔴 各名单各管一义（禁串台）：隐藏是收集层出口的一道独立闸（见 CollectTopLevel），
        /// 不参与任何「字段归属」推导。
        /// 🔴 也不是「未实装登记」（<see cref="SkillForgeUnimplemented.Entries"/> 保持空）：隐藏 ≠ 未实装。
        /// 🔴 存量旧值一律**静默忽略**：不提示、不指路、不建议去改定义库文件（这些字段改了不生效，指路就是把人
        /// 引向死路，2026-12-08 清账）。
        /// </summary>
        public static readonly IReadOnlyList<string> HiddenFields = new[]
        {
            "clamp_profile", "phase_hooks", "gcd", "icon", "def_version", "template_ref", "cost_item"
        };

        /// <summary>字段是否在 UI 隐藏名单内（收集层统一生效）。</summary>
        public static bool IsHiddenInUi(string field)
        {
            return field != null && Contains(HiddenFields, field);
        }

        /// <summary>
        /// 批 C P3a（2026-12-11，P2 并入）：**主动/被动类型过滤（收集层单源）**。
        /// <para>type 是技能形态的硬的分支：被动技能没有目标/投送/效果块/引导，主动技能没有被动效果容器。
        /// 把另一侧的键摆在面板上就是「写了也不生效」的诱饵（诚实闸门禁令）。</para>
        /// <para>🔴 职责分界：<b>五层 meta 的 VisibleWhen 是条件显示的单一真源</b>（FieldsOf 已过求值器），
        /// 本函数只补撤顶层前的**收集层残留**（顶层键列表不走 FieldsOf）——P3c 撤顶层后本函数自然退役。</para>
        /// <para>`trigger` 同名不同义：被动技的触发条件在被动卡的 `passive.trigger` meta 行，顶层 `trigger` 列属主动侧，
        /// 所以被动也隐顶层 `trigger`（两侧各一个真源，不互串）。</para>
        /// </summary>
        public static bool IsVisibleForKind(string field, SkillDefKind kind)
        {
            if (field == null) return true;
            if (kind == SkillDefKind.Passive) return !Contains(PassiveHiddenTopLevel, field);
            return !Contains(ActiveHiddenTopLevel, field);
        }

        /// <summary>被动技隐掉的顶层键（主动侧专属：目标/投送/触发/引导/魂力抽取/特殊机制/武器过滤）。</summary>
        public static readonly IReadOnlyList<string> PassiveHiddenTopLevel = new[]
        {
            "payloads", "delivery", "targeting", "trigger", "channel", "spirit_drain_per_sec",
            "special_handler", "weapon_filter"
        };

        /// <summary>主动技隐掉的顶层键（被动侧专属：效果容器/生效条件/被动联动/共享作用域）。</summary>
        public static readonly IReadOnlyList<string> ActiveHiddenTopLevel = new[]
        {
            "passive_effects", "passive_condition", "passive_link", "scope_tag"
        };

        /// <summary>
        /// 批 C P1（2026-12-11）：**只读展示字段**——编辑器不再给可编辑控件，改由面板渲一行只读展示。
        /// <para>只有 <c>author</c>：它由**服务器**在保存时自动署名（<c>SkillRegistryWriteService</c> 用 actorName
        /// 覆写 <c>def.Author</c>），面板手改必被覆盖 ⇒ 给输入框就是让人白打字。</para>
        /// <para>🔴 与 <see cref="HiddenFields"/> 的方向不同：隐藏名单「一律不露」（静默忽略），本名单「露但要能看见」。
        /// 两者都在收集层出口处生效（<see cref="SkillForgeFieldControls.CollectTopLevel"/>）。</para>
        /// </summary>
        public static readonly IReadOnlyList<string> ReadOnlyDisplayFields = new[]
        {
            "author"
        };

        /// <summary>字段是否属于「只读展示」名单（露只读行、不给可编辑控件）。</summary>
        public static bool IsReadOnlyDisplay(string field)
        {
            return field != null && Contains(ReadOnlyDisplayFields, field);
        }

        /// <summary>
        /// 批 C P1（2026-12-11）：**撤编辑参数子键**——target/delivery 参数字典里的死键，编辑器不再给行、
        /// 不再进「加行」候选，也不再算进「额外参数（保留中）」摘要（否则摘要说「可改」而实际无处可改）。
        /// <para>数据层一律保留：键仍在语法白名单 <c>SkillParamRules.DeliveryParamKeys</c> 里（旧定义照样编译），
        /// 存量值逐字节不动；**删除动作归退役批**（spec-panel-single-tier §12），本片只撤编辑面。</para>
        /// <para>· <c>inverse_target_scale</c>：反比缩放整条退役（运行期恒 1.0，片 4c-1 / Q19 乙），零消费。</para>
        /// </summary>
        public static readonly IReadOnlyList<string> RetiredEditParamKeys = new[]
        {
            "inverse_target_scale"
        };

        /// <summary>该参数子键是否已撤编辑面（撤 UI、留语法白名单与存量数据）。</summary>
        public static bool IsRetiredEditParamKey(string key)
        {
            return key != null && Contains(RetiredEditParamKeys, key);
        }

        /// <summary>
        /// 积分片 c·C4（2026-12-10 尘拍板）：**默认值隐藏**名单——值等于出厂缺省时整行不渲染。
        /// <para>只有 <c>dmg_scale</c>：尘拍「根层伤害系数默认 1.0 隐藏不显示调整行，伤害纯效果块内配置」——
        /// 主旋钮与块内倍率两处都能收钱，玩家还要在两处纠结，索性只留块内。</para>
        /// <para>🔴 与 <see cref="HiddenFields"/> 语义不同：那份是「永远撤下、改了不生效」；本名单是「等于缺省就收起」，
        /// 值 <b>≠</b> 缺省时行仍要露出来 —— 否则存量内置 <c>dmg_scale&gt;1</c> 的旧值在面板上彻底失去踪迹
        /// （R1：引擎照旧按 legacy 计费，面板给只读诚实提示）。</para>
        /// <para>实测分布（批 C P3a 重测，1082 条 = 578 主动 + 504 被动）：**316 条 = 0（171×“0.0” + 145×“0”）/
        /// 9 条 &gt;1 / 253 条 = 1**，其余 504 条为被动（无根层倍率键）——旧注释「261 条&gt;1」是伤害定档前的陈旧数字，已作废。</para>
        /// <para>为什么不是「一律隐藏」：存量 ≠1 值必须能被看见（诚实），否则作者会以为那 261 条技能没有全局倍率。</para>
        /// </summary>
        public static readonly IReadOnlyList<string> DefaultValueHiddenFields = new[]
        {
            "dmg_scale"
        };

        /// <summary>该字段是否属于「等于缺省则收起」名单。</summary>
        public static bool IsDefaultValueHidden(string field)
        {
            return field != null && Contains(DefaultValueHiddenFields, field);
        }

        /// <summary>
        /// 积分片 c（2026-12-10）· A3/A4：**由根层专项区段接管**的字段——从顶层控件列表撤下，
        /// 统一在 <c>SkillForgePanel.BuildRootYearBoostSection</c> 里渲染（下拉文案带槽上限、派生行、越界黄字）。
        /// <para>为何不在顶层列表再露一遍：同一个 wire 键两处可改，玩家分不清哪个是真源；且派生态
        /// （额度拆分/积分倍率/越界黄字）只能挂在专项区段旁边——两处渲染 = 两处口径漂移。</para>
        /// <para>· <c>slot</c>：魂技位选择（R8：复用既有顶层键，**不造重复键**）；
        /// · <c>over_absorb_year</c>：设计年份（0 = 缺省 = 槽原始上限）；
        /// · <c>boost_kind</c> / <c>boost_points</c>：加成项 6 选 1 与分配量。</para>
        /// <para>顶层收集列表里这四键一律跳过（专项区段是真源，禁双入口）。</para>
        /// </summary>
        public static readonly IReadOnlyList<string> RootSectionFields = new[]
        {
            "slot", "over_absorb_year", "boost_kind", "boost_points"
        };

        /// <summary>该字段是否由根层专项区段渲染（顶层控件列表应跳过）。</summary>
        public static bool IsHandledByRootSection(string field)
        {
            return field != null && Contains(RootSectionFields, field);
        }

        /// <summary>
        /// 该字段在当前值下是否因「等于缺省」而收起。目前唯一成员 <c>dmg_scale</c> 的缺省 = 1.0
        /// （空串按缺省处理：没写过键 = 1）。容差 1e-4 与仓库既有浮点比较口径一致（防 0.9999999 抖出行）。
        /// </summary>
        public static bool IsHiddenAtCurrentValue(string field, string currentValue)
        {
            if (!IsDefaultValueHidden(field)) return false;
            if (string.IsNullOrEmpty(currentValue)) return true;
            float v;
            if (!SkillParamSyntax.TryParseNumber(currentValue, out v)) return false;
            return Math.Abs(v - 1f) < 1e-4f;
        }

        /// <summary>
        /// 批 C P3a（尘拍④/B13）：<c>dmg_scale</c> **三态**的第二态——值是 0 ⇒ 行要露但**不可改**（只读）。
        /// <para>为何 0 要只读而不是可改：v4 数据里 316 条技能的 <c>dmg_scale = 0</c>，它们的意思是
        /// 「根层倍率已停用，伤害全在效果块内」（迁移时把根层倍率压成 0 以免与块内倍率双计）。
        /// 把这个 0 当普通旋钮摆出来，玩家一拉就把几百条技能的伤害归零（或凭空翻倍）——它是**墓碑值**，不是旋钮。</para>
        /// <para>三态：空/≈1 ⇒ 收起（<see cref="IsHiddenAtCurrentValue"/>）/ ≈0 ⇒ 只读「根层倍率已停用」/
        /// 其它（含 &gt;1 与 0&lt;x&lt;1）⇒ 可改（存量 legacy 真值必须能改）。</para>
        /// </summary>
        public static bool IsReadOnlyAtCurrentValue(string field, string currentValue)
        {
            if (!IsDefaultValueHidden(field)) return false;
            if (string.IsNullOrEmpty(currentValue)) return false;
            float v;
            if (!SkillParamSyntax.TryParseNumber(currentValue, out v)) return false;
            return Math.Abs(v) < 1e-4f;
        }

        private static bool Contains(IReadOnlyList<string> list, string field)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i], field, StringComparison.Ordinal)) return true;
            }
            return false;
        }
    }

    public static class SkillForgeFieldControls
    {
        /// <summary>
        /// G13 控件映射核心：04 字段元数据 → 编辑器控件描述。
        /// 控件种直接取 meta.ControlKind（开关/下拉/滑条/数值/文本/颜色/分组），
        /// 机读 RangeSpec 消费为 Slider 的 min/max/step 与 Select 的 options（单一真源，与 lint 同源）。
        /// </summary>
        public static SkillForgeControl BuildControl(SkillDefFieldMeta meta, string currentValue)
        {
            var c = new SkillForgeControl();
            if (meta == null) return c;
            c.Field = meta.Field ?? "";
            c.Label = SkillForgeFieldLabels.Field(meta.Field);
            c.ControlKind = meta.ControlKind;
            c.ValueType = meta.ValueType;
            c.DefaultValue = meta.Default ?? "";
            c.CurrentValue = currentValue ?? "";
            c.RangeSpec = meta.RangeSpec ?? SkillDefFieldRange.None;
            c.RangeHint = SkillForgeFieldLabels.FieldRangeHint(c.Field) ?? meta.Range ?? "";
            c.Options = meta.RangeSpec != null && meta.RangeSpec.Allowed != null
                ? meta.RangeSpec.Allowed
                : Array.Empty<string>();
            // 归属武魂 Select：真源 = WuhunData.Embedded 在册 56 个武魂 ID（wuhun.csv 逐字一致）。
            // icon / sound_key 暂无现成清单：Options 留空（待 03 资源浏览器接入后填），但 wuhun_id 必须可改。
            if (c.Field == "wuhun_id" && c.Options.Count == 0) c.Options = WuhunIdOptions();
            // M8-03：VFX 预设下拉白名单 = 资源内核 24 类 preset（单一真源，与运行时 SpawnPresetVfx 同源）
            if (c.Field == "vfx_preset" && c.Options.Count == 0) c.Options = PresentationResourceCatalog.VfxPresetNames;
            // 模块组装化批 B6（spec §8 下拉收口）：special_handler 下拉 = 6 个真实钩子 + 「无」。
            // 为何补这一项：B5b 之后词表只剩 6 个生活/特殊钩子，下拉没有任何出口 ⇒ 作者一旦选了钩子就
            // 只能手改 JSON 才能退回「无特殊机制」。这里补的项取 wire 空串（= SkillSpecialHandler.None 的
            // 规范 wire，见 SkillV2Enums.ToWire(None)），显示名由 SkillForgeFieldLabels.SpecialHandler("") 给「无」。
            // 为何不用字面 "none"：它与空串同解析为 None，但 GetValue 回读的规范值是空串 —— 若下拉项写 "none"，
            // 会出现「选了 none、回显却变成 —」的读写不对称（面板闭框占位 = 「—」）。
            // 词表仍是 SkillV2Enums.SpecialHandlerNames 单一真源；只追加「无」这一项，lint 白名单（meta RangeSpec）不动
            // （CheckEnumValue 对 None 拿到的 wire 是空串，先早退，多一个 UI 项不会绕开任何校验）。
            if (c.Field == "special_handler" && c.Options.Count > 0)
            {
                var withNone = new List<string>(c.Options.Count + 1);
                withNone.Add("");
                withNone.AddRange(c.Options);
                c.Options = withNone;
            }
            return c;
        }

        /// <summary>56 个武魂 ID + 共享哨兵（WuhunData.Embedded 顺序确定性；wuhun.csv 单一真源）。</summary>
        private static IReadOnlyList<string> WuhunIdOptions()
        {
            var list = new List<string>(WuhunData.Embedded.Length + 1);
            for (int i = 0; i < WuhunData.Embedded.Length; i++) list.Add(WuhunData.Embedded[i].Id);
            // 共享哨兵（spec §2.3①）：哨兵不在 wuhun.csv 在册表内，显示名由 WuhunData.NameOf 单独给中文
            // （批 B · 件 2：SharedSentinelDisplayName「共享」，此前是原样回退的英文 "shared"）。
            // 不追加本项的话，编辑器保存可能把哨兵值洗掉（按最坏情况先堵）。
            list.Add(SkillDefV3Wire.SharedWuhunId);
            return list;
        }

        /// <summary>
        /// 数值/滑条输入范围校验（G13：Slider/Number 按 RangeSpec min/max 约束，人话错误提示）。
        /// 返回 false 且 error 非空 = 输入非法，UI 应回弹并提示；自由文本（无数值界）恒 true。
        /// </summary>
        public static bool TryValidateNumeric(SkillForgeControl control, string value, out string error)
        {
            error = null;
            if (control == null || !control.HasNumericBounds) return true;
            float f;
            if (!SkillParamSyntax.TryParseNumber(value, out f))
            {
                error = "非法数值，请输入数字";
                return false;
            }
            if (!control.RangeSpec.Contains(f))
            {
                string hint = string.IsNullOrEmpty(control.RangeHint) ? control.RangeSpec.ToDisplay() : control.RangeHint;
                error = "超出范围：" + hint;
                return false;
            }
            return true;
        }

        /// <summary>
        /// 按档收集顶层字段控件（元数据 TopLevelFieldNames 顺序，确定性）。
        /// currentValues 为字段名→当前值映射（空 = 用元数据默认）；仅返回该档可见的顶层字段。
        /// </summary>
        public static List<SkillForgeControl> CollectTopLevel(SkillDefV3 def, IReadOnlyDictionary<string, string> currentValues)
        {
            var list = new List<SkillForgeControl>();
            if (def == null) return list;
            for (int i = 0; i < SkillDefFieldMetaTable.TopLevelFieldNames.Count; i++)
            {
                string field = SkillDefFieldMetaTable.TopLevelFieldNames[i];
                if (SkillForgeFieldLayering.IsPersistentTopLevel(field)) continue;
                // 批 C P3a（P2 并入）：主动/被动类型过滤（收集层单源；P3c 撤顶层后自然退役）
                if (!SkillForgeFieldLayering.IsVisibleForKind(field, def.Kind)) continue;
                // 片 4a：UI 隐藏名单在收集层出口跳过（各名单各管一义，见 HiddenFields 注释）
                if (SkillForgeFieldLayering.IsHiddenInUi(field)) continue;
                // 批 C P1：只读展示名单同位置跳过（如 author ⇒ 面板另渲只读行，不给可编辑控件）
                if (SkillForgeFieldLayering.IsReadOnlyDisplay(field)) continue;
                // 批 C P3a（A1 解法）：根层四键（slot/over_absorb_year/boost_kind/boost_points）
                // **不再从顶层跳过**——它们已搬进基础卡的根层区段（BuildRootYearBoostSection），
                // 且「未选卡」视图应当全能改（原跳过是为了防同屏重复，而两个视图互斥、永不同屏）。
                SkillDefFieldMeta meta;
                if (!SkillDefFieldMetaTable.TryGet(field, out meta)) continue;
                string current = meta.Default ?? "";
                if (currentValues != null && currentValues.TryGetValue(field, out string v)) current = v;
                // 积分片 c·C4：默认值隐藏闸（在档位过滤/UI 隐藏名单之后）——dmg_scale = 1.0 不露调整行。
                // 判值用**定义真值**（currentValues 为 null 时面板事后会用 GetValue 覆写 CurrentValue；
                // 若这里只看 meta 缺省，存量 legacy 7.36 会被当成 1 一起隐藏掉）。
                string gateValue = currentValues != null ? current : SkillForgeFieldAccess.GetValue(def, field);
                if (string.IsNullOrEmpty(gateValue)) gateValue = current;
                if (SkillForgeFieldLayering.IsHiddenAtCurrentValue(field, gateValue)) continue;
                list.Add(BuildControl(meta, current));
            }
            return list;
        }

        // 批 C P3a（单档化）：原 CollectBasicKnobs（基础档 6 旋钮）整函数已退役：
        // name/cd 归基础卡（身份组/cooldown_group 旁的 cd 行）、radius 归目标卡、
        // targeting/delivery 归各自卡、dmg_scale 走三态。
    }
}
