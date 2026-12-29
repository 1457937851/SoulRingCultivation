using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // ForgeFieldMetaTable：魂技工坊「重构后五层模型」的**全部**参数元数据（目标态，129 条）
    // 唯一依据 = E:/tools/dd-backlog/skill-rewrite/spec-forge-ui-w1-meta-2026-12-09.md §4 逐行清单
    //（v1.0 定稿；禁增删行，发现设计遗漏 ⇒ 停手上报，不自作主张补行）。
    // 片 4a-1R 增量（spec-forge-ui-w4-2026-12-09 §14 裁决二 / §15，尘裁决）：处决是**伤害的条件效果修饰**，
    //   删 effect.execute 独立层（−2 行），effect.common.kind 12→11（删 execute）、effect.damage 5→7：
    //   +execute（即死开关 Toggle，def 0）、+hp_threshold（处决线 Slider 0~0.3 帽，def 0.3，仅 execute=1 显示）。
    //   层 21→20，**行数恒 124**；倍率不进独立字段——execute=1 时 damage.scale 承载处决倍率 [0.5,3.0]（A1）。
    //
    // 定位区分（勿与下面两种表互相替代）：
    //   SkillDefFieldMetaTable（190 条）= 现役 v3 字段「现在是什么」；
    //   本表 = 重构后五层模型「目标是什么」（设计定稿，片 3 才迁移）。两表并存。
    //
    // 列口径（规格 §2/§3/§4 已逐项裁决，本文件不另立语义）：
    //   Default  「空」= 空串 ""（数据层空值，与 VisibleWhen 的 unset 同义）；「必填无默认」= null；
    //            Hidden 的「自动」= null（Notes 写自动规则）。
    //   Unit     显示单位（§2 列出的集合 米/秒/%/点/次/倍 + §4「范围」列出现的 度、%/秒、°/秒）；
    //            标签已含单位或单位不适用（数量/层数等）= null。
    //   Min/Max  §4「范围」列的数值边界；Slider 必填两者，Number 可缺。
    //   VisibleWhen 只允许 §3.2 表达式；「总是」= null。相对引用写同层字段名，跨层写「最长层名前缀.字段」。
    //   ScoreRule 设计 §4 拍板费率原文（「−」耗分 / 「+」产分 / 「免费」/「自动」）。
    //   EnumValues 中文名：stat 组派生自 ForgeStatVocabulary.Label（片 2 起；现役面板仍用 SkillForgeFieldLabels 到片 5）；target/trigger kind 两组按规格 §3.3 定稿新名（禁现役旧词表），
    //            规格 §4 已给出中文的（如 delivery.common.kind、effect 各块）以规格原文为准；
    //            allies_radius 按 §3.3 语义重定义取「圆形·指定目标」。
    //   层名     §3.1 闭集（delivery.instant 零参数不设层；被动层字段允许 `effects.stat` 这类带点路径）。
    //
    // 计数（§4.7 锁面；测试逐层复算）：
    //   common 12 / target 14 / trigger 18 / delivery 24(1+13+8+2) / effect 57(2+11块55) / passive 4 = 129
    //   （积分片 b 在 common 加 boost_kind/boost_points/boost_total 三行 124→127；
    //     积分片 c 再加 over_absorb_year 一行 127→128；
    //     批 C P3b 在 delivery.zone 加 toggle_origin 一行 128→129；
    //     批 C P3c 在 delivery.projectile 撤 spread、补 interval，一增一减 ⇒ 仍 129）
    //
    // 零行为变化：本文件只被 ForgeSchemaExporter（文档链路）与测试读取，无运行时消费点。
    // ============================================================================================

    /// <summary>魂技工坊五层模型参数元数据表（声明序即文档与导出序，永不重排）。</summary>
    public static class ForgeFieldMetaTable
    {
        // ---- 层名常量（§3.1 闭集；文档节标题映射在 dev/gen_forge_docs.py 单源） ----

        public const string LayerCommon = "common";
        public const string LayerTarget = "target";
        public const string LayerTrigger = "trigger";
        public const string LayerDeliveryCommon = "delivery.common";
        public const string LayerDeliveryProjectile = "delivery.projectile";
        public const string LayerDeliveryZone = "delivery.zone";
        public const string LayerDeliveryChain = "delivery.chain";
        public const string LayerEffectCommon = "effect.common";
        public const string LayerEffectApplyBuff = "effect.apply_buff";
        public const string LayerEffectDamage = "effect.damage";
        public const string LayerEffectApplyDebuff = "effect.apply_debuff";
        public const string LayerEffectDot = "effect.dot";
        public const string LayerEffectHealResource = "effect.heal_resource";
        public const string LayerEffectCleanse = "effect.cleanse";
        public const string LayerEffectDash = "effect.dash";
        public const string LayerEffectAllyDamageShare = "effect.ally_damage_share";
        public const string LayerEffectDamageRedirect = "effect.damage_redirect";
        public const string LayerEffectSummon = "effect.summon";
        public const string LayerEffectTeleportTargets = "effect.teleport_targets";
        public const string LayerPassive = "passive";

        /// <summary>体系常量：效果块数上限（设计 §36.1 尘拍板；超限红码 payload_count_exceeded）。</summary>
        public const int MaxEffectBlocks = 8;

        /// <summary>层名闭集（声明序 = 文档节序 = 导出序）。</summary>
        public static readonly IReadOnlyList<string> LayerNames = new[]
        {
            LayerCommon,
            LayerTarget,
            LayerTrigger,
            LayerDeliveryCommon,
            LayerDeliveryProjectile,
            LayerDeliveryZone,
            LayerDeliveryChain,
            LayerEffectCommon,
            LayerEffectApplyBuff,
            LayerEffectDamage,
            LayerEffectApplyDebuff,
            LayerEffectDot,
            LayerEffectHealResource,
            LayerEffectCleanse,
            LayerEffectDash,
            LayerEffectAllyDamageShare,
            LayerEffectDamageRedirect,
            LayerEffectSummon,
            LayerEffectTeleportTargets,
            LayerPassive
        };

        /// <summary>全部参数元数据（129 条，声明序；片 4a-1R 处决并入 damage：−2 行（execute 层）+2 行（damage 两属性）；积分片 b/c 根层 +4 行；批 C P3b zone +1 行；批 C P3c projectile 一增一减（−spread +interval））。</summary>
        public static IReadOnlyList<ForgeFieldMeta> All { get { return s_all; } }

        /// <summary>按层过滤（顺序沿用声明序；不另建字典，避免第二份来源）。</summary>
        public static List<ForgeFieldMeta> ForLayer(string layer)
        {
            var list = new List<ForgeFieldMeta>();
            for (int i = 0; i < s_all.Length; i++)
            {
                if (string.Equals(s_all[i].Layer, layer, StringComparison.Ordinal)) list.Add(s_all[i]);
            }
            return list;
        }

        /// <summary>
        /// 批 C P1（2026-12-11）：**主动属性下框已摘的元值**（属性仍是合法 wire / 仍计价 / 仍进词表总表，
        /// 只是不再当可选值提供）。
        /// <para>只有 <c>counter_attack</c>；片 B6-c 起 <c>apply_buff</c> 的 <c>stat=counter_attack</c> 已不再产生反击伤害
        /// （<c>ApplyReactiveWindow</c> 的 counterDamage 位恒 0，反击改由受击投送里的 <c>damage</c> 块结算）——
        /// 下拉里再摆它就是「选了也不生效」的诱饵。旧库已写下的值照样编译并保黄码
        /// <c>counter_attack_buff_retired</c>（<see cref="SkillDefV3Lint.YCounterAttackBuffRetired"/>），不删词表、不删计价。</para>
        /// <para>🔴 本名单只管**下拉面**；<c>ForgeStatVocabulary.All / ActiveOptions()</c> 与 stat_vocabulary 导出物不变，
        /// 且不得挤入被动下拉。</para>
        /// </summary>
        public static readonly IReadOnlyList<string> RetiredStatDropdownWires = new[]
        {
            "counter_attack"
        };

        private static readonly ForgeFieldMeta[] s_all = BuildAll();

        private static ForgeFieldMeta[] BuildAll()
        {
            var list = new List<ForgeFieldMeta>(123);

            // ========================================================================================
            // 1) common 根层（8 条；wire 全部对照现役顶层键核实）
            // ========================================================================================
            list.Add(M(LayerCommon, "type", "技能类型", ForgeControlKind.Select,
                def: "active",
                score: "免费",
                enums: new[] { O("active", "主动"), O("passive", "被动") },
                notes: "现役键（SkillDefV3.cs:1317）；两套体系分流（§24）"));
            list.Add(M(LayerCommon, "cd", "冷却", ForgeControlKind.Number,
                def: "5", min: 0f, unit: "秒",
                score: SkillIntegralRates.Text("common", "cd"),
                notes: "现役 MinOnly(0)；C 平衡批 C3：工坊新建缺省 5（与 SkillDefV3 字段元数据同批改）"));
            list.Add(M(LayerCommon, "cost_spirit", "魂力消耗", ForgeControlKind.Number,
                def: "10", min: 0f, unit: "点",
                score: SkillIntegralRates.Text("common", "cost_spirit"),
                notes: "C 平衡批 C3：工坊新建缺省 10（与 SkillDefV3 字段元数据同批改）；2026-12-15 计价缺口批：一次性魂力消耗产分（每 20 点 +1 分，线性无免费档，费率单源=SkillIntegralRates）"));
            list.Add(M(LayerCommon, "cost_stamina", "体力消耗", ForgeControlKind.Number,
                def: "0", min: 0f, unit: "点",
                score: SkillIntegralRates.Text("common", "cost_stamina"),
                notes: "2026-12-15 计价缺口批：一次性体力消耗产分（每 15 点 +1 分，线性无免费档，费率单源=SkillIntegralRates）"));
            list.Add(M(LayerCommon, "cost_hp", "每次扣血", ForgeControlKind.Number,
                def: "0", min: 0f, unit: "点",
                score: SkillIntegralRates.Text("common", "cost_hp"),
                notes: "§4.1；现役唯一血耗键"));
            list.Add(M(LayerCommon, "cost_item", "物品消耗", ForgeControlKind.Composite,
                def: "",
                score: "免费（不好定损，§4.4）",
                notes: "现役 Object+Group；值为 prefab+count"));
            list.Add(M(LayerCommon, "charges", "可连放几次", ForgeControlKind.Number,
                def: "1", min: 1f,
                score: SkillIntegralRates.Text("common", "charges"),
                notes: "层数=透支额度"));
            list.Add(M(LayerCommon, "cooldown_group", "共冷却组名", ForgeControlKind.Text,
                def: "",
                score: "免费（联动机制，§4.4）",
                notes: "勿与 shared_for（武魂引用列表）混淆"));
            // 积分片 b（I2 甲/C6）：加成项 6 选 1（设计 §4.3 拍板费率；L1 124+3=127，其中 boost_total 为派生行）。
            // 被动平衡批 3b（审察漏洞 3 第二层）：这三行只在**主动**渲染 —— 被动不接受加成项/设计年份。
            // 注意这只是 UI 诚实层：专家档旧字典编辑器（SkillForgePanel.UsesLegacyLayerEditor）与 JSON 导入
            // 都不吃 when，真正的封线在引擎（批 3a：Estimate 被动支 designYear=0 / BoostCost=0）。
            list.Add(M(LayerCommon, "boost_kind", "额外强化项", ForgeControlKind.Select,
                def: "none",
                when: "common.type = active",
                score: SkillIntegralRates.Text("common", "boost_kind"),
                enums: BoostKindOptions(),
                notes: "6 选 1（伤害/范围/增益强度/DOT 持续/层数/召唤存续）；缺省 none = 不写键、零耗分（条件序列化 C6）"));
            list.Add(M(LayerCommon, "boost_points", "投入积分数", ForgeControlKind.Number,
                def: "0", min: 0f, unit: "点",
                when: "common.type = active",
                score: SkillIntegralRates.Text("common", "boost_points"),
                notes: "每 1 分 = 1 点投入积分数；**只能由超限额外积分支付**（boost_points ≤ 超限额外积分，R2 乙）；运行期按实际环年份/超限年份系数牵制兑现"));
            list.Add(M(LayerCommon, "boost_total", "强化生效量", ForgeControlKind.Hidden,
                def: null,
                score: SkillIntegralRates.Text("common", "boost_total"),
                notes: "自动：SkillBoostRules.Describe（如「伤害 ×1.15（15 分）」/「层数 +2 层（6 分）」）；**派生行禁入 wire/序列化**（C6）"));
            // 积分片 c（A3 收口，2026-12-10）：设计年份 = 额度模型入口（正常年份积分 + 超限额外积分）。
            // 缺省 0 ⇒ 设计年份 = 槽原始上限（满正常年份、零超限；内置 1082 全缺省，条件序列化保哈希）。
            // 与 min_year（年份档线门槛）/ year_scale（年份曲线，v4 零使用）/ fixed_ring 正交，面板命名分开。
            list.Add(M(LayerCommon, "over_absorb_year", "超限年份", ForgeControlKind.Number,
                def: "0", min: 0f, unit: "年",
                when: "common.type = active",
                score: SkillIntegralRates.Text("common", "over_absorb_year"),
                notes: "0 = 没填 = 按这一档上限（SkillForgeIntegralRules.SlotCap，cfg 实机值）；填超限年份获得额外积分，"
                    + "但额外积分只能用来买额外强化项（R2 乙）；原始上限算额外积分、体质二段上限才是震荡阈值；"
                    + "超限年份 > 实际环年份 ⇒ 运行期按环系数牵制兑现"));

            // ========================================================================================
            // 2) target 目标层（14 条；半径/长度/宽度/张角/射程均计费——range 自 C 平衡批 C4 起为免费档 8 米+步进费率，
            //    缺写或 0 按不限距折算；其余（kind/排序/时机/过滤/远点）免费——分类与时机不增强度）
            // ========================================================================================
            list.Add(M(LayerTarget, "kind", "目标类型", ForgeControlKind.Select,
                def: "self",
                when: "common.type = active",
                score: "免费",
                enums: TargetingKindOptions(),
                notes: "§3.3 七值；allies_radius 语义重定义为「圆形·指定目标」（名字让位）；"
                    + "选项集单源 = ForgePanelLayerNav.AllowedTargetingKinds（批 C P5 下拉统一，禁本表再内联一份）；"
                    + "legacy world_terrain/none 不进下拉（存量行只读 legacy 行展示，R3）"));
            list.Add(M(LayerTarget, "radius", "半径", ForgeControlKind.Slider,
                def: "0", min: 0f, max: 30f, unit: "米",
                when: "kind in [enemy_circle_self,enemy_circle_point,allies_radius]",
                score: SkillIntegralRates.Text("target", "radius"),
                notes: "上限 30 = SkillGovernanceLimitValues.MaxRadiusMeters（SkillGovernanceLimits.cs:34）"));
            list.Add(M(LayerTarget, "range", "最大射程", ForgeControlKind.Slider,
                def: "8", min: 0f, max: 60f, unit: "米",
                when: "kind in [enemy_front_single,enemy_cone,enemy_line,enemy_circle_point]",
                score: SkillIntegralRates.Text("target", "range"),
                notes: "C 平衡批 C4：缺省 8 = 免费档顶；0 或缺失 = 不限距（按滑杆顶折算计价）；试放时显式 0 会被编译拒（CheckPositive）"));
            list.Add(M(LayerTarget, "length", "长度", ForgeControlKind.Slider,
                def: "0", min: 0f, max: 30f, unit: "米",
                when: "kind = enemy_line",
                score: SkillIntegralRates.Text("target", "length")));
            list.Add(M(LayerTarget, "width", "宽度", ForgeControlKind.Slider,
                def: "0", min: 0f, max: 8f, unit: "米",
                when: "kind = enemy_line",
                score: SkillIntegralRates.Text("target", "width"),
                notes: "运行期缺省 2.6（DefaultLineWidth 单源）；UI 落种值片 5 定"));
            list.Add(M(LayerTarget, "angle", "张角", ForgeControlKind.Slider,
                def: "45", min: 1f, max: 180f, unit: "度",
                when: "kind in [enemy_cone,enemy_front_single]",
                score: SkillIntegralRates.Text("target", "angle")));
            list.Add(M(LayerTarget, "sort_by", "命中方式", ForgeControlKind.Select,
                def: "nearest",
                when: "kind != self",
                score: "免费",
                enums: new[]
                {
                    O("nearest", "最近优先"),
                    O("lowest_hp", "血最少优先"),
                    O("highest_threat", "威胁最高优先"),
                    O("elite", "精英优先")
                }));
            list.Add(M(LayerTarget, "targeting_phase", "选目标时机", ForgeControlKind.Select,
                def: "cast",
                when: "kind != self",
                score: "免费",
                enums: new[]
                {
                    O("cast", "起手时锁"),
                    O("channel_start", "引导开始时锁"),
                    O("release", "释放瞬间才锁")
                },
                notes: "默认 cast 为规格提案（审察裁决①）；channel_hold 落种沿用现役 release（SkillForgeEditing.cs:1579）"));
            list.Add(M(LayerTarget, "over_range", "超距行为", ForgeControlKind.Select,
                def: "clamp",
                when: "kind = enemy_circle_point",
                score: "免费",
                enums: new[]
                {
                    O("clamp", "自动缩到射程边缘"),
                    O("reject", "超距直接失败")
                }));
            list.Add(M(LayerTarget, "creature_filter", "生物过滤", ForgeControlKind.Select,
                def: "auto",
                when: "kind != self",
                score: "免费",
                enums: new[]
                {
                    O("auto", "跟随形态"),
                    O("enemy", "只选敌方"),
                    O("friendly", "只选友方"),
                    O("tamed", "只选驯服动物"),
                    O("all", "三者全选")
                },
                notes: "现役白名单 19 词收窄为工坊 5 值；片 3 写门 = 新写限 5 值、存量/迁移条保留 19 词（审察裁决⑥）"));
            list.Add(M(LayerTarget, "include_players", "含玩家 PvP", ForgeControlKind.Select,
                def: "auto",
                when: "kind != self",
                score: "免费",
                enums: new[]
                {
                    O("auto", "自动"),
                    O("1", "包含玩家"),
                    O("0", "不含玩家")
                }));
            list.Add(M(LayerTarget, "map_point", "地图远点释放", ForgeControlKind.Toggle,
                def: "0",
                when: "kind = enemy_circle_point",
                score: "免费"));
            list.Add(M(LayerTarget, "center", "中心点", ForgeControlKind.Select,
                def: "point",
                when: "kind = enemy_circle_point",
                score: "免费",
                enums: new[]
                {
                    O("point", "鼠标落点"),
                    O("target", "锁定目标")
                },
                notes: "现役 4 值 auto/self/point/target；工坊只 point/target（auto=旧口径不进下拉）"));
            list.Add(M(LayerTarget, "line_of_sight", "需要视线", ForgeControlKind.Toggle,
                def: "0",
                when: "kind != self",
                score: "免费"));

            // ========================================================================================
            // 3) trigger 触发层（18 条）
            // ========================================================================================
            list.Add(M(LayerTrigger, "kind", "触发方式", ForgeControlKind.Select,
                def: "instant",
                when: "common.type = active",
                score: "免费",
                enums: TriggerKindOptions(),
                notes: "§3.3 四值；swing_launch 删除；选项集单源 = ForgePanelLayerNav.AllowedTriggerKinds"));
            list.Add(M(LayerTrigger, "duration", "最长引导时长", ForgeControlKind.Slider,
                def: "0", min: 0f, max: 30f, unit: "秒",
                when: "kind = channel_hold",
                score: SkillIntegralRates.Text("trigger", "duration"),
                notes: "设计上限 30（现役运行期钳 MaxChannelSeconds=1800，工坊闸片 3）"));
            // 批 C P5（百科全书 §4.4 建议 4）：**删 drain_resource 假下拉**。v3 只有根 spirit_drain_per_sec
            // ⇒ 三值下拉里 hp/stamina 永远写不进（面板此前把它渲成不可点的假钮，仍占一行且诱作者去点）。
            // 改成 Hidden：行注册保留（绑定 130 不变、导出物仍如实列出「派生」），面板不再渲染任何控件。
            list.Add(M(LayerTrigger, "drain_resource", "引导扣什么", ForgeControlKind.Hidden,
                def: "spirit",
                when: "kind = channel_hold",
                score: "免费（费率随 drain_per_sec）",
                notes: "派生：v3 只有根 spirit_drain_per_sec ⇒ 恒「魂力」（hp/stamina 无载体）；"
                    + "批 C P5 起不渲染（无下拉），引导扣量改下方 drain_per_sec 数值"));
            list.Add(M(LayerTrigger, "drain_per_sec", "引导每秒扣量", ForgeControlKind.Slider,
                def: "0", min: 0f, max: 30f,
                when: "kind = channel_hold",
                score: SkillIntegralRates.Text("trigger", "drain_per_sec")));
            list.Add(M(LayerTrigger, "move_policy", "移动限制", ForgeControlKind.Select,
                def: "free",
                when: "kind = channel_hold",
                score: SkillIntegralRates.Text("trigger", "move_policy"),
                enums: new[]
                {
                    O("free", "自由"),
                    O("locked", "锁定")
                },
                notes: "默认 free 为规格提案（审察裁决①，现役缺省 locked）；迁移保留存量 locked、禁重新落种；"
                    + "修复工坊组合摸底 ④：下拉去 slow —— 五层写口只写 delivery_params.lock_move（0/1 布尔）表达不了慢速，"
                    + "slow 仅由数据层 channel.move_policy 表达（SkillChannelMatrix；内置库 0 命中）"));
            list.Add(M(LayerTrigger, "release_mode", "结算方式", ForgeControlKind.Select,
                def: "on_release",
                when: "kind = channel_hold",
                score: SkillIntegralRates.Text("trigger", "release_mode"),
                enums: new[]
                {
                    O("on_release", "松手即放"),
                    O("on_complete", "必须撑满")
                }));
            list.Add(M(LayerTrigger, "trigger_point", "触发点", ForgeControlKind.Select,
                def: "on_hit",
                when: "kind = empower",
                score: "免费",
                enums: new[]
                {
                    O("on_hit", "命中时"),
                    O("on_swing_end", "挥完时")
                }));
            list.Add(M(LayerTrigger, "window_type", "窗口模式", ForgeControlKind.Select,
                def: "time",
                when: "kind = empower",
                score: "免费",
                enums: new[]
                {
                    O("time", "按时间"),
                    O("count", "按次数")
                },
                notes: "沿用现役键名（设计删的是值 either 不是键）"));
            list.Add(M(LayerTrigger, "window_time", "窗口时长", ForgeControlKind.Number,
                def: "5", min: 0f, max: 30f, unit: "秒",
                when: "kind = empower && window_type = time",
                score: SkillIntegralRates.Text("trigger", "window_time"),
                notes: "上限 30 为新增（现役无上限；运行期同帽硬封：同一窗口最多触发 EmpowerBudgetCountCap=10 次）"));
            list.Add(M(LayerTrigger, "window_count", "窗口次数", ForgeControlKind.Number,
                def: "3", min: 0f, max: 20f, unit: "次",
                when: "kind = empower && window_type = count",
                score: SkillIntegralRates.Text("trigger", "window_count"),
                notes: "上限 20 为新增（运行期同帽硬封：同一窗口最多触发 EmpowerBudgetCountCap=10 次，超出的剩余次数不携带）"));
            list.Add(M(LayerTrigger, "hit_radius", "命中半径", ForgeControlKind.Slider,
                def: "0", min: 0f, max: 8f, unit: "米",
                when: "kind = empower",
                score: SkillIntegralRates.Text("trigger", "hit_radius"),
                notes: "SkillEmpowerRules.HitRadiusMax=8（:319）"));
            list.Add(M(LayerTrigger, "bounce_count", "弹射次数", ForgeControlKind.Slider,
                def: "0", min: 0f, max: 8f,
                when: "kind = empower",
                score: SkillIntegralRates.Text("trigger", "bounce_count"),
                notes: "SkillBounceRules.BounceCountMax=8（:40）"));
            list.Add(M(LayerTrigger, "bounce_radius", "弹射半径", ForgeControlKind.Slider,
                def: "0", min: 0f, max: 20f, unit: "米",
                when: "kind = empower",
                score: SkillIntegralRates.Text("trigger", "bounce_radius"),
                notes: "SkillBounceRules.BounceRadiusMax=20（:46）"));
            list.Add(M(LayerTrigger, "terrain_mult", "对地形加成", ForgeControlKind.Slider,
                def: "1", min: 1f, max: 3f, unit: "倍",
                when: "kind = empower",
                score: SkillIntegralRates.Text("trigger", "terrain_mult"),
                notes: "TerrainBonusRules 值域 1~3"));
            list.Add(M(LayerTrigger, "homing", "追踪转向", ForgeControlKind.Slider,
                def: "0", min: 0f, max: 720f, unit: "°/秒",
                when: "kind = empower",
                score: "免费（Q6 甲：命中率补偿，与投射物 ×0.8 同口径）",
                notes: "官方 W08_A07a homing 180 零迁移；homing_window 复用现役 window_time（W08_A07a window4），不新造键"));
            list.Add(M(LayerTrigger, "hit_timing", "受击时机", ForgeControlKind.Select,
                def: "on_block",
                when: "kind = reactive_window",
                score: "免费（必须挨打/格挡=固有代价）",
                enums: new[]
                {
                    O("on_damage", "受伤时"),
                    O("on_block", "格挡时")
                },
                notes: "on_parry 属阶段 2 单独立项，禁入枚举；缺省 on_block（片 5a/S2 与迁移器/适配器/内置数据统一）"));
            list.Add(M(LayerTrigger, "window", "窗口时长", ForgeControlKind.Number,
                def: "5", min: 0f, max: 30f, unit: "秒",
                when: "kind = reactive_window && common.type = active",
                score: SkillIntegralRates.Text("trigger", "window"),
                notes: "写了必须 >0（现役 reactive_window.delivery_params 必需键 window，SkillV2Enums.cs:1681）"));
            list.Add(M(LayerTrigger, "charges", "最多触发次数", ForgeControlKind.Number,
                def: "1", min: 1f, max: 20f, unit: "次",
                when: "kind = reactive_window && common.type = active",
                score: SkillIntegralRates.Text("trigger", "charges"),
                notes: "整数 ≥1，运行时未写=1；与 common.charges 跨层同 wire、层嵌套 + 中文标签区分（§6.6）"));

            // ========================================================================================
            // 4) delivery 投送层（24 条 = common 1 + projectile 13 + zone 8 + chain 2）
            //    批 C P3c：projectile 层 spread（R5 假控件，零载体替身）撤行、interval（引导齐射间隔）补行 ⇒ 层计数不变 13。
            // ========================================================================================
            list.Add(M(LayerDeliveryCommon, "kind", "投送方式", ForgeControlKind.Select,
                def: "instant",
                score: "免费（强度系数在积分引擎：无载体×1.0/投射物×0.8/区域与连锁单独算，§31.3）",
                enums: DeliveryKindOptions(),
                notes: "可编辑 5 值（单源 = ForgePanelLayerNav.AllowedDeliveryKindSet，批 C P5 下拉统一；模块组装化批 B4 恢复「自身位移」：位移形态由投送槽承载，子层参数展开 distance/speed/mode/form/distance_mode/destination_mode；旧「dash_move 删除降级」口径被 B4 推翻）；现役 SkillDelivery 9 值中其余 4 值仍不收（channel_hold/empower/reactive_window 迁触发层，none 并入 instant；multi_hit/swing_launch 已退役删除、toggle 非投送枚举）"));

            // ---- delivery.projectile（13）----
            list.Add(M(LayerDeliveryProjectile, "speed", "飞行速度", ForgeControlKind.Slider,
                def: "20", min: 1f, max: 60f,
                when: "delivery.common.kind = projectile",
                score: SkillIntegralRates.Text("delivery.projectile", "speed"),
                notes: "下限 1 = 宿主兜底 Mathf.Max(1f, d.Speed)（SkillPrimitiveComponents.cs:514；launch_projectile 域 MinSpeed=1 同口径）；上限 60 为设计新闸"));
            list.Add(M(LayerDeliveryProjectile, "hit_radius", "判定球半径", ForgeControlKind.Slider,
                def: "1.3", min: 0f, max: 12f, unit: "米",
                when: "delivery.common.kind = projectile",
                score: SkillIntegralRates.Text("delivery.projectile", "hit_radius"),
                notes: "上限 = MaxHitRadius 12"));
            list.Add(M(LayerDeliveryProjectile, "count", "数量", ForgeControlKind.Slider,
                def: "1", min: 1f, max: 10f,
                when: "delivery.common.kind = projectile",
                score: SkillIntegralRates.Text("delivery.projectile", "count"),
                notes: "设计 10 严于治理 MaxProjectilesPerCast=12（从设计）"));
            list.Add(M(LayerDeliveryProjectile, "spawn_height", "生成高度", ForgeControlKind.Slider,
                def: "0", min: 0f, max: 40f,
                when: "delivery.common.kind = projectile && fall = 1",
                score: "免费",
                notes: "上限 = MaxSpawnHeight 40"));
            list.Add(M(LayerDeliveryProjectile, "fall", "天降", ForgeControlKind.Toggle,
                def: "0",
                when: "delivery.common.kind = projectile",
                score: SkillIntegralRates.Text("delivery.projectile", "fall")));
            list.Add(M(LayerDeliveryProjectile, "shape_kind", "造型类别", ForgeControlKind.Select,
                def: "crescent",
                when: "delivery.common.kind = projectile",
                score: "免费",
                enums: new[]
                {
                    O("crescent", "程序生成月牙"),
                    O("vanilla", "原版投射物"),
                    O("weapon", "武器模型")
                }));
            list.Add(M(LayerDeliveryProjectile, "shape", "造型", ForgeControlKind.Select,
                def: "h",
                when: "delivery.common.kind = projectile",
                score: "免费",
                catalog: "shape",
                notes: "默认 wire「h」＝月牙·横（中文标签见造型目录 ForgeShapeCatalog / 文档「造型目录」节）；6/44/78 项按 shape_kind 过滤"));
            list.Add(M(LayerDeliveryProjectile, "scale", "造型大小", ForgeControlKind.Slider,
                def: "1", min: 0.5f, max: 3f,
                when: "delivery.common.kind = projectile",
                score: "免费",
                notes: "值域 = SkillProjectileExtras.MinWeaponScale 0.5 / MaxWeaponScale 3"));
            list.Add(M(LayerDeliveryProjectile, "splash_radius", "溅射范围", ForgeControlKind.Slider,
                def: "0", min: 0f, max: 15f, unit: "米",
                when: "delivery.common.kind = projectile",
                score: SkillIntegralRates.Text("delivery.projectile", "splash_radius"),
                notes: "与 pierce 互斥；设计 15 严于治理半径 30（从设计）"));
            list.Add(M(LayerDeliveryProjectile, "pierce", "穿透", ForgeControlKind.Toggle,
                def: "0",
                when: "delivery.common.kind = projectile",
                score: SkillIntegralRates.Text("delivery.projectile", "pierce"),
                notes: "与 splash_radius 互斥（红码，片 3 lint）"));
            // 批 C P3c（2026-12-11 单档化收官）：`spread` 撤行——它是**零载体替身**（绑定 = Unmapped，
            // 写不进 v3 任何键；真正吃散射的 `pattern`/`spread_deg` 已判定「不使用」归退役批，见 R5）。
            // 多射弹的自动散开属核心运行期（count>1 ⇒ 12° 总弧），不接受玩家调参，故不留假下拉。
            //
            // `interval` 补行（decision-log「补 meta 仅 interval 1 键」）：引导×投射物每波齐射的间隔，
            // 万剑归宗 interval=0.5 的弹速命脉。暴露前提 = 批 B2 的「tick×弹数」计价（SkillForgeIntegralRules.
            // ChannelVolleyCount：总波数 = ⌊引导持续 ÷ 间隔⌋ + 1，逐波乘投射物载荷单价）——
            // 没有计价之前它就是个免费权力口，计价落地后才允许开编辑面。
            list.Add(M(LayerDeliveryProjectile, "interval", "齐射间隔", ForgeControlKind.Slider,
                def: "0.5", min: 0.1f, max: 5f, unit: "秒",
                when: "delivery.common.kind = projectile && trigger.kind = channel_hold",
                score: "折入引导载体产分（总波数 = ⌊引导持续 ÷ 间隔⌋ + 1，逐波乘投射物载荷单价；批 B2 计价）",
                notes: "运行期缺省 0.5 = SkillChannelCarrierRules.ChannelTickDefaultSeconds（DdPrimitiveChannel.InitFromPlan 同源），"
                       + "读写落官方 delivery_params.interval（语法白名单 SkillV2Enums.DeliveryParamKeys 已含该键）；"
                       + "值域 0.1~5 秒为设计闸：越小波数越多、产分按计价自动涨（不是假上限）；间隔 ≤0 运行期回落缺省 0.5"));
            list.Add(M(LayerDeliveryProjectile, "guide_orbit", "引导环绕", ForgeControlKind.Toggle,
                def: "0",
                when: "delivery.common.kind = projectile && trigger.kind = channel_hold",
                score: "免费"));
            list.Add(M(LayerDeliveryProjectile, "orbit_facing", "环绕朝向", ForgeControlKind.Select,
                // 2026-12-11 监工裁决：缺省 aim → **down**（规格 R2 §5 「环绕朝下 → 齐射前向」与旧万剑归宗视觉同口径）。
                // 值单源 = ForgeModelDefaults.ProjectileOrbitFacing（= SkillChannelCarrierRules.OrbitFacingDefault）。
                def: ForgeModelDefaults.ProjectileOrbitFacing,
                when: "delivery.common.kind = projectile && guide_orbit = 1",
                score: "免费（纯视觉）",
                enums: new[]
                {
                    O("aim", "朝瞄准点"),
                    O("up", "朝上"),
                    O("down", "朝下"),
                    O("outward", "朝外")
                }));
            list.Add(M(LayerDeliveryProjectile, "charge_release", "蓄力齐放", ForgeControlKind.Toggle,
                def: "0",
                when: "delivery.common.kind = projectile && trigger.kind = channel_hold",
                score: "免费",
                notes: "D22/F10：引导期间只蓄不发（每拍照扣魂、照常选敌），松手/到期/魂力耗尽时把已蓄把数一次齐放"
                       + "（上限 " + SkillChargeReleaseRules.MaxChargeShots + " 把 = OrbitVolleyRules.MaxVolleyCount）；"
                       + "读写落官方 delivery_params.charge_release（flag 族只认 \"1\"，语法白名单已含）；"
                       + "运行期消费 = DdPrimitiveChannel 蓄力分支 + SkillChargeReleaseRules；每蓄一拍环绕剑圈 +1 把（纯视觉）"));

            // ---- delivery.zone（9）----
            list.Add(M(LayerDeliveryZone, "radius", "区域半径", ForgeControlKind.Slider,
                def: "10", min: 0f, max: 30f, unit: "米",
                when: "delivery.common.kind = persistent_zone",
                score: SkillIntegralRates.Text("delivery.zone", "radius")));
            list.Add(M(LayerDeliveryZone, "duration", "持续时间", ForgeControlKind.Slider,
                def: "8", min: 0f, max: 60f, unit: "秒",
                when: "delivery.common.kind = persistent_zone",
                score: SkillIntegralRates.Text("delivery.zone", "duration"),
                notes: "0=不限（手动关闭是固有行为，无开关字段）；「无时限+零消耗」合法（§3.2 拍板，约束靠积分）"));
            list.Add(M(LayerDeliveryZone, "tick_interval", "每跳间隔", ForgeControlKind.Slider,
                def: "1", min: 0.25f, max: 5f, unit: "秒",
                when: "delivery.common.kind = persistent_zone && trigger_on_enter = zone",
                score: SkillIntegralRates.Text("delivery.zone", "tick_interval")));
            list.Add(M(LayerDeliveryZone, "trigger_on_enter", "触发模式", ForgeControlKind.Select,
                def: "zone",
                when: "delivery.common.kind = persistent_zone",
                score: "免费",
                enums: new[]
                {
                    O("zone", "持续领域"),
                    O("trap", "触碰触发")
                },
                notes: "字段名沿用 trigger_on_enter，控件从开关改下拉（新 wire 值，片 3 迁移旧 bool）；trap 模式 per_tick 效果块按 1 跳结算（Q11 2026-12-09：每跳伤害归效果块，投送层不再有 zone_dps）"));
            list.Add(M(LayerDeliveryZone, "drain_spirit_pct", "每秒扣魂", ForgeControlKind.Slider,
                def: "0", min: 0f, max: 10f, unit: "%/秒",
                when: "delivery.common.kind = persistent_zone",
                score: SkillIntegralRates.Text("delivery.zone", "drain_spirit_pct")));
            list.Add(M(LayerDeliveryZone, "drain_hp_pct", "每秒扣血", ForgeControlKind.Slider,
                def: "0", min: 0f, max: 10f, unit: "%/秒",
                when: "delivery.common.kind = persistent_zone",
                score: SkillIntegralRates.Text("delivery.zone", "drain_hp_pct")));
            list.Add(M(LayerDeliveryZone, "drain_stamina_pct", "每秒扣体力", ForgeControlKind.Slider,
                def: "0", min: 0f, max: 10f, unit: "%/秒",
                when: "delivery.common.kind = persistent_zone",
                score: SkillIntegralRates.Text("delivery.zone", "drain_stamina_pct")));
            // 批 C P3b（尘拍「toggle 单源」）：开关技真开关行。写**官方同一个** delivery_params.toggle_origin
            // （键名单源 = SkillParamRules.ToggleOriginParamKey；运行期域活性判别只认字面 "1"），
            // 禁造第二套开关：旧根 toggle 编辑器随 19 编辑器归位撤（v4 零行），本行是唯一编辑入口。
            list.Add(M(LayerDeliveryZone, "toggle_origin", "开关技", ForgeControlKind.Toggle,
                def: "0",
                when: "delivery.common.kind = persistent_zone",
                score: "免费（纯判别标记，无数值）",
                notes: "开 = 写 toggle_origin=\"1\"（官方 44 行开关技同键同值）；关 = 删键"
                       + "（IsFlagOn 只认字面 \"1\"，留 \"0\" 是死值）。运行期读者：AirJump/FootPlatform/CraftWorkshop/"
                       + "WorldHook 域活性账本 + SkillPrimitiveComponents 开关迁移行判别（片 4c-3）。"));
            // 区域跟随恢复批（zone-follow，2026-12-20 尘拍板 · 方案 A）：第 9 行「跟随施法者」。
            // 复用旧键 delivery_params.follow_caster（键名单源 ZoneFollowRules.ParamKey；开 = 写 "1"，关 = 删键）；
            // 只在「以施法者为释放中心」的目标方式下显示（远程选点 enemy_circle_point 不显示，切过去自动删键）；
            // 烟幕遮蔽域禁开（写侧拒写 + lint 红码 smoke_zone_follow_forbidden + 运行期兜底）；跟随免费。
            list.Add(M(LayerDeliveryZone, ZoneFollowRules.ParamKey, "跟随施法者", ForgeControlKind.Toggle,
                def: "0",
                when: "delivery.common.kind = persistent_zone && target.kind != enemy_circle_point",
                score: "免费（纯开关，无数值）",
                notes: "开 = 写 follow_caster=\"1\"；关 = 删键（IsFlagOn 只认字面 \"1\"）。运行期读者：DeliveryPlan.FollowCaster → DdPersistentZone.Update 每帧贴施法者位置（含 Y，无插值）。远程选点（enemy_circle_point）不显示本行（域心是鼠标落点，非施法者）；烟幕遮蔽域（含 dd_smoke_conceal 载荷）禁开，点开关会被拒写（见 spec-zone-follow §4.5/§4.6）"));

            // ---- delivery.chain（2）----
            list.Add(M(LayerDeliveryChain, "count", "跳数", ForgeControlKind.Slider,
                def: "3", min: 1f, max: 10f,
                when: "delivery.common.kind = chain_jump",
                score: SkillIntegralRates.Text("delivery.chain", "count"),
                notes: "跳跃间隔固定 0.2 秒不开放；伤害逐跳 −15% 最低 40%"));
            list.Add(M(LayerDeliveryChain, "radius", "搜索半径", ForgeControlKind.Slider,
                def: "8", min: 0f, max: 24f, unit: "米",
                when: "delivery.common.kind = chain_jump",
                score: SkillIntegralRates.Text("delivery.chain", "radius"),
                notes: "0=默认 8"));

            // ========================================================================================
            // 5) effect 效果块（57 条 = common 2 + 12 块 53 + execute 2）
            // ========================================================================================
            list.Add(M(LayerEffectCommon, "kind", "效果块类型", ForgeControlKind.Select,
                def: "damage",
                when: "common.type = active",
                score: "免费（块数上限 8，超限红码 payload_count_exceeded）",
                enums: new[]
                {
                    O("apply_buff", "增益"),
                    O("damage", "伤害"),
                    O("apply_debuff", "减益"),
                    O("dot", "持续伤害"),
                    O("heal_resource", "回复"),
                    O("cleanse", "驱散"),
                    O("ally_damage_share", "生命链接"),
                    O("damage_redirect", "荆棘领域"),
                    O("summon", "召唤"),
                    O("teleport_targets", "传送目标")
                },
                notes: "set_cooldown_or_flag / break_terrain / foot_platform / air_jump / launch_projectile 不开放（§18~§20）；「位移」（dash）不是载荷种类（SkillPayloadKind 无 Dash、适配器会把它逆合成投送槽）⇒ 模块组装化批 B4 从本下拉撤除，自身位移改在「投送方式」里选"));
            list.Add(M(LayerEffectCommon, "timing", "触发时机", ForgeControlKind.Select,
                def: "on_cast",
                when: "delivery.common.kind = persistent_zone",
                score: "免费",
                enums: new[]
                {
                    O("on_cast", "施放时"),
                    O("on_end", "结束时"),
                    O("per_tick", "每跳")
                },
                notes: "整行仅持续区域显示（设计 §8.1/§8.4）；非区域投送整行隐藏、数据层取缺省 on_cast；旧键 off_payloads 禁回潮。per_tick（2026-12-09 片 3a 拍板，Q11 开放面订正）：仅 delivery=zone 且 kind=damage / heal_resource 可选（减益/增益不开放，防刷新叠层；lint 拦其他块，片 3b/4 实现）；持续治疗圈 = heal 块每跳，一次性治疗 = 施放时；每跳伤害 = damage 块 per_tick。一块一时机（单选），同效果要多时机 = 拆多块（上限 8）；时机是块级属性逐块实例化，非技能级/区域级"));

            // ---- effect.apply_buff（13）----
            list.Add(M(LayerEffectApplyBuff, "stat", "属性", ForgeControlKind.Select,
                def: "damage_pct",
                score: "免费（费率在 value）",
                enums: ActiveStatOptions(),
                notes: "§29.3「都可用 21 + 仅主动 14」共 35 值（§11.1 的「31」为过时口径）；下拉 34：counter_attack 值死已摘（黄码 counter_attack_buff_retired 保留，词表/计价不变）"));
            list.Add(M(LayerEffectApplyBuff, "value", "数值", ForgeControlKind.Number,
                def: "0",
                score: SkillIntegralRates.Text("effect.apply_buff", "value"),
                notes: "值域按属性"));
            list.Add(M(LayerEffectApplyBuff, "duration", "持续（秒）", ForgeControlKind.Number,
                def: "0", min: 0f, unit: "秒",
                score: "参与 value 公式"));
            list.Add(M(LayerEffectApplyBuff, "stat2", "第二属性", ForgeControlKind.Select,
                def: "",
                score: "同 stat",
                enums: ActiveStatOptions(),
                notes: "同 stat：词表/计价 35 值；下拉 34（counter_attack 已摘）；元素转换两项须成对写（damage_convert_pct + damage_convert_type）"));
            list.Add(M(LayerEffectApplyBuff, "value2", "第二数值", ForgeControlKind.Number,
                def: "",
                when: "stat2 != unset",
                score: "同 value",
                notes: "值域按属性"));
            list.Add(M(LayerEffectApplyBuff, "max_stacks", "最大层数", ForgeControlKind.Number,
                def: "1", min: 1f,
                score: SkillIntegralRates.Text("effect.apply_buff", "max_stacks")));
            list.Add(M(LayerEffectApplyBuff, SkillParamRules.AttackChargesKey, "可用次数", ForgeControlKind.Number,
                def: "", min: 1f, max: 99f, unit: "次",
                score: SkillIntegralRates.Text("effect.apply_buff", SkillParamRules.AttackChargesKey),
                notes: "空 = 未设 = 不按次消耗；现役 MaxAttackCharges=99（整数 1..99）；wire 取 SkillParamRules.AttackChargesKey 单源（源码锁：键字面量只许定义一处）"));
            list.Add(M(LayerEffectApplyBuff, "radius", "扩散范围", ForgeControlKind.Number,
                def: "0", min: 0f, unit: "米",
                score: "免费；0=只给目标层选中者，>0=落点追加扩散（§25 新逻辑）"));
            list.Add(M(LayerEffectApplyBuff, "blink_distance", "闪避距离", ForgeControlKind.Number,
                def: "4", min: 0.5f, max: 15f, unit: "米",
                when: "stat = hit_immune",
                score: "免费",
                notes: "BlinkOnHitRules.MinBlinkDistanceMeters 0.5 / Max 15、缺省 4"));
            list.Add(M(LayerEffectApplyBuff, "blink_pierce", "闪避穿怪", ForgeControlKind.Toggle,
                def: "1",
                when: "stat = hit_immune",
                score: "免费"));
            list.Add(M(LayerEffectApplyBuff, DeathWardSaveRules.OnLethalHealPctKey, "致死时回血%", ForgeControlKind.Number,
                def: "0", min: 0f, max: 1f,
                when: "stat = death_ward",
                score: "随 heal hp% 口径每 10% −1（Q5 拍板）",
                notes: "wire 取 DeathWardSaveRules 常量单源（源码锁：键字面量只许定义一处）"));
            list.Add(M(LayerEffectApplyBuff, DeathWardSaveRules.OnLethalCleanseKey, "致死时清负面", ForgeControlKind.Select,
                def: DeathWardSaveRules.CleanseNoneWire,
                when: "stat = death_ward",
                score: "随 cleanse all 封顶 −3（Q5 拍板）",
                enums: OnLethalCleanseOptions(),
                notes: "四词作用域 none/all/custom/vanilla（词表单源 DeathWardSaveRules.CleanseNames，语法层硬拒其它值）；"
                    + "修复工坊组合摸底 ②：原控件为 Toggle（写 0/1）与语法层四词错配 ⇒ 改 Select 与词表对齐；"
                    + "旧值 control/dot 在语法层本就不合法（片 3 显式定映射后已收窄为四词，审察 m7）"));
            list.Add(M(LayerEffectApplyBuff, DeathWardSaveRules.OnLethalCooldownKey, "致死时写冷却", ForgeControlKind.Number,
                def: "0", min: 0f, unit: "秒",
                when: "stat = death_ward",
                score: "免费（Q5 拍板，自限行为）",
                notes: "wire 取 DeathWardSaveRules 常量单源（已核 :76；不是 on_lethal_cooldown）"));

            // ---- effect.damage（7 = scale/type/stagger/knockback/composition + execute/hp_threshold）----
            list.Add(M(LayerEffectDamage, "scale", "满档伤害倍率", ForgeControlKind.Slider,
                def: "1.0", min: 0f, max: 10f, unit: "倍",
                score: SkillIntegralRates.Text("effect.damage", "scale"),
                notes: "上限 = SkillGovernanceLimitValues.MaxDmgScale 10（SkillGovernanceLimits.cs:31）；满档值（第 9 环）；实际按魂环年份缩放；最终=技能基础×环系数×精调×积分倍率；timing=per_tick 时按总倍率计价（scale×跳数，每 0.5 倍 −2，Q2 口径；防 §31 重复结算）；trap 投送下 per_tick 按 1 跳；**execute=1 时 scale=处决倍率 [0.5,3.0]（= SkillFinisherRules.MultiplierMin / MultiplierMax 单源；阈值上真实伤害仍 base×1，适配器出料钉 \"1\" 中性）**"));
            list.Add(M(LayerEffectDamage, "execute", "即死", ForgeControlKind.Toggle,
                def: "0",
                score: "免费（块数上限内；即死地板 cost=15 由窗口单源计）",
                notes: "处决开关（尘 2026-12-09 裁决二：处决是伤害的条件效果修饰，不设独立块）；execute=1 ⇒ hp_threshold∈(0,0.3] 且 scale∈[0.5,3.0]（写侧守卫，B5）；窗口技能级生效（至多 1 个 execute=1 damage 块/技，B6，含 empower 攻击载荷）；语义单源 SkillFinisherRules（禁第二份血量公式）"));
            list.Add(M(LayerEffectDamage, "hp_threshold", "处决线", ForgeControlKind.Slider,
                def: "0.3", min: 0f, max: 1f,
                when: "execute = 1",
                score: SkillIntegralRates.Text("effect.damage", "hp_threshold"),
                notes: "比例（0.3 = 30% 生命），max 1.0 = **比例全值域**（数值配置批 a1 · spec §20 E2：90% 斩杀可达，cfg 帽才是有效写闸）；**治理帽差异化**：缺省单体 0.3 / 群体 0.1（SkillGovernanceLimitValues.MaxFinisherHpThresholdSingle / MaxFinisherHpThresholdGroup，两者 0 合法 = 禁用该档处决线；分类单源 SkillFinisherGovernanceRules.Classify，H10 闭集：圆/线/锥/ allies_radius /区域/连锁/溅射投射物/弹射赋能 ⇒ 群体；world_terrain 豁免），超帽写门拒、内置历史行只黄字诊断（finisher_threshold_group_cap）、**运行期按当前世界 cfg 帽钳（群体帽默认 0.1 / 单体 0.3，服主可调；SkillGovernanceRuntimeClamp.HpThreshold 两条路径现读帽，钳在 config 构造前、即死单源算术零改动）**；仅 execute=1 显示；trigger 固定 low_hp（工坊不可表达 staggered/either，C20 登记）"));
            list.Add(M(LayerEffectDamage, "type", "伤害类型", ForgeControlKind.Select,
                score: "免费",
                enums: EffectDamageTypeOptions(),
                notes: "必填（无默认）；10 个有属性伤害类型（SkillDamageTypeVocabulary 单源）；无属性 damage 只许用在「伤害拆散」段，不许当效果块 type（③ 修：lint param_value_symbol 判红）"));
            list.Add(M(LayerEffectDamage, "stagger", "削韧", ForgeControlKind.Slider,
                def: "0", min: 0f, max: 10f, unit: "倍",
                score: SkillIntegralRates.Text("effect.damage", "stagger"),
                notes: "倍率语义：1 = 标准踉跄，0 = 关闭；上限 10 = SkillParamRules.MaxStaggerMul（语法层硬拒，治理 MaxStaggerMul 同源引用、面板实时红字与写门同表）；与 stagger_flat（点数，上限 1000）量纲不同禁混用"));
            list.Add(M(LayerEffectDamage, "knockback", "击退", ForgeControlKind.Slider,
                def: "0", min: 0f, max: 10f, unit: "倍",
                score: SkillIntegralRates.Text("effect.damage", "knockback"),
                notes: "wire 是倍率（语法层上限 10 = SkillParamRules.MaxKnockbackMul，治理同源引用）；UI 米制 = 倍率 × SkillParamRules.KnockbackMetersPerMul，帽 100 米；官方 W15_A02a 重击 knockback 6→1（10 米）的修正由 3b 携带"));
            list.Add(M(LayerEffectDamage, "composition", "伤害拆散", ForgeControlKind.Composite,
                def: "",
                score: "免费；非空即拆散（合计≠100% 拦保存，F11 批准）；组成非法红码 composition_invalid（片 3 lint）",
                notes: "段 = 类型(11)@比例（存 0~1 小数；UI 按百分比 0~100 显示/输入，F11）；合计 = 100%；合计≠100% 拦保存"));

            // ---- effect.apply_debuff（3）----
            list.Add(M(LayerEffectApplyDebuff, "stat", "减益类型", ForgeControlKind.Select,
                def: "slow",
                score: "免费（费率随类型）",
                enums: new[]
                {
                    O("slow", "减速"),
                    O("stun", "眩晕"),
                    O("taunt", "嘲讽"),
                    O("vuln", "易伤"),
                    O("root", "定身"),
                    O("armor_break", "破甲")
                },
                notes: "attack_slow / dot 禁入枚举"));
            list.Add(M(LayerEffectApplyDebuff, "value", "数值", ForgeControlKind.Number,
                def: "0",
                when: "stat in [slow,vuln,armor_break]",
                score: SkillIntegralRates.Text("effect.apply_debuff", "value"),
                notes: "值域按类型；stun/taunt/root 不显示本行（系统自动填 1/1/100）"));
            list.Add(M(LayerEffectApplyDebuff, "duration", "持续（秒）", ForgeControlKind.Number,
                def: "0", min: 0f, unit: "秒",
                score: SkillIntegralRates.Text("effect.apply_debuff", "duration"),
                notes: "控制/减益时长帽已落地（2026-12-09 拍板 stun 5 / root 5 / taunt 15 秒；2026-12-17 D27 拍板 slow 10 / vuln 10 / armor_break 10 秒，SkillControlDurationCaps）；帽作用于**最终值**（被动×DR 之后），运行期钳到帽，超帽 lint 黄 control_duration_over_cap；attack_slow 无此帽"));

            // ---- effect.dot（3）----
            list.Add(M(LayerEffectDot, "scale", "满档每跳倍率", ForgeControlKind.Slider,
                def: "0.3", min: 0f, max: 5f, unit: "倍",
                score: SkillIntegralRates.Text("effect.dot", "scale"),
                notes: "满档值（第 9 环）；实际按魂环年份缩放；每跳伤害 = 技能基础×环系数×精调×本倍率"));
            list.Add(M(LayerEffectDot, "type", "伤害类型", ForgeControlKind.Select,
                def: "slash",
                score: "免费",
                enums: EffectDamageTypeOptions(),
                notes: "同 damage 10 种（SkillDamageTypeVocabulary 单源；无属性 damage 不在效果块 type 词表内）"));
            list.Add(M(LayerEffectDot, "duration", "持续（秒）", ForgeControlKind.Slider,
                def: "3", min: 0f, max: 30f, unit: "秒",
                score: "参与总倍率",
                notes: "每跳间隔固定 1 秒不开放；dot 统一读 scale（真 bug#1 修复属片 4/6）"));

            // ---- effect.heal_resource（3）----
            list.Add(M(LayerEffectHealResource, "resource", "资源类型", ForgeControlKind.Select,
                def: "hp",
                score: "免费（费率随资源）",
                enums: new[]
                {
                    O("hp", "生命"),
                    O("spirit", "魂力"),
                    O("stamina", "体力")
                }));
            list.Add(M(LayerEffectHealResource, "amount", "固定回复量", ForgeControlKind.Number,
                def: "0", min: 0f, unit: "点",
                score: SkillIntegralRates.Text("effect.heal_resource", "amount")));
            list.Add(M(LayerEffectHealResource, "ratio", "额外百分比", ForgeControlKind.Number,
                def: "0", min: 0f, max: 1f,
                score: SkillIntegralRates.Text("effect.heal_resource", "ratio")));

            // ---- effect.cleanse（2）----
            list.Add(M(LayerEffectCleanse, "type", "驱散分类", ForgeControlKind.Select,
                def: "all",
                score: "每清 1 个 −1；封顶 all −3 / control −2 / dot −2",
                enums: new[]
                {
                    O("all", "全部负面"),
                    O("control", "只清控制"),
                    O("dot", "只清伤害")
                },
                notes: "control 含破防踉跄（片 4c-2 已实装：`m_staggerT` 在本版程序集不存在，实读验证后改清 `Character.m_staggerDamage` 破防积累；动画级踉跄不清，限制已登记）；DOT 整组件算 1 个"));
            list.Add(M(LayerEffectCleanse, "count", "最多清几个", ForgeControlKind.Number,
                def: "0", min: 0f,
                score: SkillIntegralRates.Text("effect.cleanse", "count"),
                notes: "0 = 全部"));

            // ---- effect.dash（7）----
            list.Add(M(LayerEffectDash, "distance", "距离", ForgeControlKind.Slider,
                def: "6", min: 0f, max: 30f, unit: "米",
                when: "destination_mode != to_marked_point_plain",
                score: SkillIntegralRates.Text("effect.dash", "distance"),
                notes: "工坊上限 30（现役 SkillWorldHookRules.MaxConfigurableDistanceMeters=40、缺省 12；工坊闸片 3 从设计 30）"));
            list.Add(M(LayerEffectDash, "mode", "移动方式", ForgeControlKind.Select,
                def: "step",
                score: SkillIntegralRates.Text("effect.dash", "mode"),
                enums: new[]
                {
                    O("step", "逐步冲刺"),
                    O("instant", "瞬间到达")
                },
                notes: "迁移登记（审察 M5）：现役 delivery_params.mode = 特殊形态（十值词表 → form）；新 mode 语义全新，由旧 speed 有无推导，禁旧值直搬"));
            list.Add(M(LayerEffectDash, "speed", "冲刺速度", ForgeControlKind.Slider,
                def: "20", min: 5f, max: 40f,
                when: "mode = step",
                score: "免费（§17.6 官方实算证实 speed>20 仍免费）",
                notes: "现役无钳制（设计 5~40 为新值域）"));
            list.Add(M(LayerEffectDash, "distance_mode", "朝哪移动", ForgeControlKind.Select,
                def: "aim_point",
                score: "免费",
                enums: new[]
                {
                    O("fixed", "朝面朝方向"),
                    O("aim_point", "朝瞄准点"),
                    O("to_target", "到目标脚下"),
                    O("input_direction", "朝移动方向")
                }));
            list.Add(M(LayerEffectDash, "destination_mode", "传送到哪", ForgeControlKind.Select,
                def: "none",
                score: SkillIntegralRates.Text("effect.dash", "destination_mode"),
                enums: new[]
                {
                    O("none", "不传送"),
                    O("to_aim_point", "传送到瞄准点"),
                    O("to_origin", "传回施法起点"),
                    O("to_caster", "传送到施法者（自身位移等价原地）"),
                    O("to_throw_mark", "传送到投掷落点"),
                    O("behind_target", "传送到目标身后"),
                    O("to_marked_point_plain", "地图选点·纯传送")
                },
                notes: "to_marked_point（陨石天降）为龙王真身保留值，不进工坊枚举（数据层保留）；枚举成员已对照 SkillDestinationMode 八成员核实（SkillDisplacementRules.cs，类首注释同步）；to_caster（传送到施法者位置）尘 2026-12-09 裁决纳入 dash 下拉（推翻设计 §17.4「dash 域撤 to_caster UI」）：数据层本就接受（TraversalRuntime.ResolveTeleportDestination 落点=施法者位置），自身位移下等价原地，开放供组合；拉人能力仍归 teleport_targets 域"));
            list.Add(M(LayerEffectDash, "return_window", "返程窗口", ForgeControlKind.Slider,
                def: "0", min: 0f, max: 10f, unit: "秒",
                score: "免费",
                notes: "charges>1 且 >0 ⇒ 红码（§36.4，片 3 lint）"));
            list.Add(M(LayerEffectDash, "form", "特殊形态", ForgeControlKind.Select,
                def: "none",
                score: SkillIntegralRates.Text("effect.dash", "form"),
                enums: new[]
                {
                    O("none", "无"),
                    O("charge", "冲撞"),
                    O("shadow_dash", "幽影闪袭"),
                    O("swap", "换位"),
                    O("ally_guard", "援护")
                },
                notes: "承载现役 delivery_params.mode 十值词表的迁移目标（SkillWorldHookRules.cs:465–472），旧 6 种零使用形态禁入"));

            // ---- effect.ally_damage_share（3）----
            list.Add(M(LayerEffectAllyDamageShare, "ratio", "分担比例", ForgeControlKind.Number,
                def: "0.3",
                score: SkillIntegralRates.Text("effect.ally_damage_share", "ratio"),
                notes: "单人自动降级自身减伤+护盾（代码已实现）"));
            list.Add(M(LayerEffectAllyDamageShare, "radius", "范围半径", ForgeControlKind.Number,
                def: "12", unit: "米",
                score: SkillIntegralRates.Text("effect.ally_damage_share", "radius")));
            list.Add(M(LayerEffectAllyDamageShare, "duration", "持续（秒）", ForgeControlKind.Number,
                def: "10", unit: "秒",
                score: SkillIntegralRates.Text("effect.ally_damage_share", "duration")));

            // ---- effect.damage_redirect（5 = 3 显 + 2 Hidden）----
            list.Add(M(LayerEffectDamageRedirect, "ratio", "转移比例", ForgeControlKind.Number,
                def: "0.6",
                score: SkillIntegralRates.Text("effect.damage_redirect", "ratio")));
            list.Add(M(LayerEffectDamageRedirect, "count", "最多转给几个", ForgeControlKind.Number,
                def: "4",
                score: SkillIntegralRates.Text("effect.damage_redirect", "count"),
                notes: "均分口径（待办#18 改现有，片 6）"));
            list.Add(M(LayerEffectDamageRedirect, "radius", "范围半径", ForgeControlKind.Number,
                def: "8", unit: "米",
                score: SkillIntegralRates.Text("effect.damage_redirect", "radius")));
            list.Add(M(LayerEffectDamageRedirect, "self_take_pct", "自己仍承受%", ForgeControlKind.Hidden,
                score: "自动",
                notes: "= 100% − ratio，系统自动填值，不渲染"));
            list.Add(M(LayerEffectDamageRedirect, "redirect_mode", "转给谁", ForgeControlKind.Hidden,
                def: "to_enemies",
                score: "自动",
                notes: "固定 to_enemies；to_buildings 不开放"));

            // ---- effect.summon（6）----
            list.Add(M(LayerEffectSummon, "unit", "召唤什么", ForgeControlKind.Select,
                score: SkillIntegralRates.Text("effect.summon", "unit"),
                enums: new[]
                {
                    O("blob", "软泥"),
                    O("seeker", "追寻者"),
                    O("charred_melee_fader", "灰烬战士"),
                    O("charred_archer_fader", "灰烬弓手"),
                    O("skeleton", "骷髅")
                },
                notes: "必填无默认（缺键与空串都红 summon_unit_required，2026-12-09 片 3a 已落地）；工坊下拉不再提供空串选项（数据层可写入形式仍含哨兵，仅供 schema 包/旧解析）；wire 必须小写标识符（SkillSummonUnitCatalog 头约束）；下拉序 = catalog Entries 序"));
            list.Add(M(LayerEffectSummon, "count", "数量", ForgeControlKind.Number,
                def: "1", min: 1f, max: 5f,
                score: SkillIntegralRates.Text("effect.summon", "count"),
                notes: "上限 5 = BossMechanicRules.MaxSummonCap（EffectiveCount 单源）；治理 MaxSummonsPerSkillCast 写门 2026-12-09 已抬到 5（与同屏上限同域，拆闸完成）"));
            list.Add(M(LayerEffectSummon, "duration", "存续（秒）", ForgeControlKind.Number,
                def: "7", min: 6f, max: 30f, unit: "秒",
                score: SkillIntegralRates.Text("effect.summon", "duration"),
                notes: "拆闸完成（2026-12-09 待办#20）：工坊 ClampSummonTtlWorkshop 6~30 / 幻影 ClampSummonTtl 6~8 分域（同一 duration 参数、两个钳制出口）；下限共用 6 秒，非法/未配置回落默认 7。Boss 真单位另域 6~30（默认 30，K-B14/T-B12，2026-12-19）＝同一 duration 参数的第三出口；本字段默认值 7 仍指工坊回落"));
            list.Add(M(LayerEffectSummon, "scale", "大小", ForgeControlKind.Number,
                def: "1", min: 0.5f, max: 2f,
                score: "免费",
                notes: "MinSummonScale 0.5 / MaxSummonScale 2"));
            list.Add(M(LayerEffectSummon, "formation", "排布形态", ForgeControlKind.Select,
                def: "single",
                score: "免费",
                enums: new[]
                {
                    O("single", "单体"),
                    O("circle", "环绕"),
                    O("line", "横列"),
                    O("random", "散布")
                }));
            list.Add(M(LayerEffectSummon, "radius", "散布半径", ForgeControlKind.Number,
                def: "2", min: 0.5f, max: 8f, unit: "米",
                score: "免费",
                notes: "缺省 = DefaultSummonSpread 2、钳 0.5~8（SkillEntityParams.cs:430）"));

            // ---- effect.teleport_targets（3）----
            list.Add(M(LayerEffectTeleportTargets, "destination_mode", "送到哪", ForgeControlKind.Select,
                def: "to_caster",
                score: SkillIntegralRates.Text("effect.teleport_targets", "destination_mode"),
                enums: new[]
                {
                    O("to_caster", "拉到我身边"),
                    O("to_aim_point", "扔到鼠标位置"),
                    O("to_origin", "送到施法起点"),
                    O("to_marked_point", "送到地图标记点")
                },
                notes: "枚举 = TeleportDestinationWireNames 四态（SkillDisplacementRules.BuildTeleportDestinationNames）；`to_caster`（拉到我身边）保留（尘 2026-12-09 推翻 C18，设计 §21.3 −1 分）；`to_marked_point_plain` 是自身纯传送定价配套值，不进本域"));
            list.Add(M(LayerEffectTeleportTargets, "radius", "搜索范围", ForgeControlKind.Number,
                def: "8", min: 0f, max: 15f, unit: "米",
                score: SkillIntegralRates.Text("effect.teleport_targets", "radius"),
                notes: "设计 15 vs 现役治理双轨（EnemyTeleportMaxMeters 15 / FriendlyTeleportMaxMeters 40）⇒ 本表从设计，片 3 统一闸（审察裁决④）"));
            list.Add(M(LayerEffectTeleportTargets, "count", "最多传几个", ForgeControlKind.Number,
                def: "1", min: 1f, max: 5f,
                score: SkillIntegralRates.Text("effect.teleport_targets", "count"),
                notes: "设计 5 vs 现役双轨（Enemy 3 / Friendly 8）；跳过施法者自己；带人跨岛需 dash 在前（§21.4）"));

            // ========================================================================================
            // 6) passive 被动层（5 条）
            // ========================================================================================
            list.Add(M(LayerPassive, "trigger", "生效条件", ForgeControlKind.Select,
                def: "none",
                when: "common.type = passive",
                score: "免费",
                enums: PassiveTriggerOptions(),
                notes: "被动无效果块（payloads 全空）；无 CD ⇒ 不做防死（§26）"));
            list.Add(M(LayerPassive, "hp_pct", "血量阈值", ForgeControlKind.Number,
                def: null, min: 0f, max: 100f, unit: "%",
                when: "trigger = hp_below",
                score: "免费",
                notes: "不含 0；hp_below 时必填；wire 已核 SkillV2Enums.cs:3051 值域 CheckRange(0,100,false,true) + :3086 存在性硬校验（消费 PassiveEngine.cs:883）"));
            // 2026-12-23 尘拍板：光环「也给自己」开关 → passive_condition.include_self（0/1）。
            // 读侧口径不另写：缺键/1 = 含自己（旧行为）；0 = 不含（耗分权重 60% → 45%，见 PassiveEffectRates.AllyAuraWeight）。
            list.Add(M(LayerPassive, "include_self", "光环也给自己", ForgeControlKind.Toggle,
                def: "1",
                when: "trigger = ally_aura",
                score: PassiveEffectRates.IncludeSelfScoreText(),
                notes: "缺省 1 = 含自己（缺键同 1）；关 = 写 passive_condition.include_self=0（多条光环任一行写 0 即排除自己，单源 AuraPulseRules.ResolveIncludeSelf）；只对 trigger=ally_aura 有效，切走 trigger 自动清扫（D-40）"));
            list.Add(M(LayerPassive, "effects.stat", "属性", ForgeControlKind.Select,
                def: "damage_pct",
                when: "common.type = passive",
                // 被动平衡批 3b（H8 退役）：旧文案「免费（Q5 拍板…）」→ 费率文案；数字现读 PassiveEffectRates
                score: PassiveEffectRates.StatColumnScoreText(),
                enums: PassiveStatOptions(),
                notes: "§29.3「都可用 21 + 仅被动 14」共 35 值；属性行可多行添加，但**最多 3 行**（单源 SkillParamRules.MaxPassiveEffects；内置 504 条的最大键数也是 3 = W15_P01a）；" + PassiveSlotKeys.CountFactorHintText + "；现役 passive_effects 白名单 36 键（= 35 + attack_pct）；" + PassiveEffectRates.PlayerGrowthFreeNote));
            list.Add(M(LayerPassive, "effects.value", "数值", ForgeControlKind.Number,
                // 2026-12-25 尘拍板 F2：百分比类帽 100；定值类帽 = 内置最大值 × 10（最宽 carry_weight 30×10 = ±300）
                def: "0", min: -300f, max: 300f,
                when: "common.type = passive",
                score: PassiveEffectRates.ValueColumnScoreText(),
                notes: "逐属性值域帽（单源 PassiveSlotKeys.DeclaredCap，帽对称：负值同样受限）：百分比类 ±100 × 键数系数；定值类 ±内置最大值 × 10 × 键数系数（倍率单源 FlatDeclaredCapMultiplier）；本行 min/max 只是**单键最宽区间**（carry_weight 30×10=±300），逐键如 damage_pct ±100 / armor_flat ±30 / spirit_regen ±20；越帽在解析层直接拒收（面板**新增行与改已有行**同判据 = 帽 × 键数系数）；超过内置最大值不拦，但耗分按三段累进加价（" + PassiveEffectRates.ProgressiveRuleText() + "）；" + PassiveEffectRates.PlayerGrowthFreeNote));

            return list.ToArray();
        }

        // ============================================================================================
        // 枚举选项集
        //   stat 组（apply_buff.stat / stat2、passive effects.stat）= **派生** 自 ForgeStatVocabulary
        //   （片 2，规格 spec-forge-ui-w2-vocab-2026-12-09 §2）：消此前手写清单，中文取目标态新名
        //   （hp_max_pct「生命上限 +%」/ hp_max_flat「生命上限 +」消同名歧义）；标签切换只影响导出物/
        //   文档，现役面板仍用 SkillForgeFieldLabels 到片 5。
        //   其余组（target/trigger/delivery/effect kind、伤害类型）中文取规格 §3.3 定稿名，禁自造。
        // ============================================================================================

        /// <summary>该属性元值是否已从下拉摘下（值仍合法、仍计价；仅不再供选）。单源 = RetiredStatDropdownWires。</summary>
        public static bool IsStatDropdownRetired(string wire)
        {
            if (string.IsNullOrEmpty(wire)) return false;
            for (int i = 0; i < RetiredStatDropdownWires.Count; i++)
            {
                if (string.Equals(RetiredStatDropdownWires[i], wire, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        /// <summary>主动可用属性下拉（ActiveOptions 去已摘项 ⇒ 35 → 34；counter_attack 已摘，见上）。</summary>
        private static ForgeEnumOption[] ActiveStatOptions()
        {
            IReadOnlyList<ForgeStatEntry> all = ForgeStatVocabulary.ActiveOptions();
            var kept = new List<ForgeStatEntry>(all.Count);
            for (int i = 0; i < all.Count; i++)
            {
                if (IsStatDropdownRetired(all[i].Wire)) continue;
                kept.Add(all[i]);
            }
            return ToOptions(kept);
        }

        /// <summary>
        /// 被动可用属性下拉（35 → **34**）：词表 <see cref="ForgeStatVocabulary.PassiveOptions"/> 不动
        ///（都可用 21 + 仅被动 14 = 35，全部仍合法、仍计价、仍进导出词表）。
        /// <para>C 平衡批 C2（2026-12-14）：只摘**暂锁**项 —— <c>next_attack_pct</c>（"下一击加成"）的被动 proc
        /// 机制尚未接线（现为常驻加成，登记池 G-2），下拉里再摆它就是诱导玩家配出「想做但做不出来」的技。
        /// 锁 = 面板级（不是 lint 级）：内置 W04_P06a 带着该键，若走 lint 会整条被拒载（见 spec §3.2.2）。</para>
        /// </summary>
        private static ForgeEnumOption[] PassiveStatOptions()
        {
            IReadOnlyList<ForgeStatEntry> all = ForgeStatVocabulary.PassiveOptions();
            var kept = new List<ForgeStatEntry>(all.Count);
            for (int i = 0; i < all.Count; i++)
            {
                if (PassiveLockedStatRules.IsLockedStatWire(all[i].Wire)) continue;
                kept.Add(all[i]);
            }
            return ToOptions(kept);
        }

        /// <summary>
        /// 被动生效条件 11 值（P2 · 规格 §7 C3/C5）：**派生消费**，两层单源——
        /// wire 表 <see cref="SkillV2Enums.PassiveTriggerNames"/>（11 值、申明序）、
        /// 中文 <see cref="SkillForgeFieldLabels.EnumValue"/>("trigger", …)（与顶层/专家档 trigger Select 同一套词）。
        /// <para>此前这里是 **8 值内联副本**（缺 on_kill/on_block/on_dodge，且富措辞与 EnumValue 分叉）；
        /// 现富措辞已并入 EnumValue，本处只做派生，禁再手写第三套词/第二份 wire 列表。</para>
        /// </summary>
        private static ForgeEnumOption[] PassiveTriggerOptions()
        {
            IReadOnlyList<string> wires = SkillV2Enums.PassiveTriggerNames;
            var options = new ForgeEnumOption[wires.Count];
            for (int i = 0; i < wires.Count; i++)
            {
                options[i] = O(wires[i], SkillForgeFieldLabels.EnumValue("trigger", wires[i]));
            }
            return options;
        }

        // ============================================================================================
        // 批 C P5（2026-12-11 下拉统一）：三组主枚举的**选项集派生**
        //
        // wire 集合单源 = ForgePanelLayerNav.AllowedTargetingKinds / AllowedDeliveryKindSet / AllowedTriggerKinds
        // （它们再转调目标矩阵 / 触发矩阵的同一份声明名单）；中文标签单源 = 本文件的三份 label switch
        // （与面板 LabelOf 同源，L7 逐字锁仍指本表）。**禁在这里再内联一份 wire 字面列表**：
        // 以前 target.kind 与 delivery.common.kind 就是各自内联的，才出现「矩阵 7/5 值、表内 7/5 值、
        // 顶层下拉 9/11 值」三份真源互相漂移的账（百科全书 §4.2）。
        // ============================================================================================

        /// <summary>目标类型 7 值下拉选项（wire 单源 = <see cref="ForgePanelLayerNav.AllowedTargetingKinds"/>）。</summary>
        private static ForgeEnumOption[] TargetingKindOptions()
        {
            IReadOnlyList<string> wires = ForgePanelLayerNav.AllowedTargetingKinds;
            var options = new ForgeEnumOption[wires.Count];
            for (int i = 0; i < wires.Count; i++) options[i] = O(wires[i], TargetingKindLabel(wires[i]));
            return options;
        }

        /// <summary>目标类型 wire → 面板中文名（§3.3 定稿名；L7 逐字锁住本 switch 的 7 条标签）。</summary>
        private static string TargetingKindLabel(string wire)
        {
            switch (wire)
            {
                case "self": return "自身";
                case "enemy_front_single": return "单体";
                case "enemy_cone": return "扇形";
                case "enemy_circle_self": return "圆形·自己";
                case "enemy_circle_point": return "圆形·指定地点";
                case "allies_radius": return "圆形·指定目标";
                case "enemy_line": return "直线";
                default: return wire ?? "";
            }
        }

        /// <summary>投送方式 5 值下拉选项（wire 单源 = <see cref="ForgePanelLayerNav.AllowedDeliveryKindSet"/>）。</summary>
        private static ForgeEnumOption[] DeliveryKindOptions()
        {
            IReadOnlyList<string> wires = ForgePanelLayerNav.AllowedDeliveryKindSet;
            var options = new ForgeEnumOption[wires.Count];
            for (int i = 0; i < wires.Count; i++) options[i] = O(wires[i], DeliveryKindLabel(wires[i]));
            return options;
        }

        /// <summary>投送方式 wire → 面板中文名（L7 逐字锁住「5 值 + dash_move 在内」）。</summary>
        private static string DeliveryKindLabel(string wire)
        {
            switch (wire)
            {
                case "instant": return "无载体";
                case "projectile": return "投射物";
                case "persistent_zone": return "持续区域";
                case "chain_jump": return "连锁跳转";
                case "dash_move": return "自身位移";
                default: return wire ?? "";
            }
        }

        /// <summary>主动触发方式 4 值下拉选项（wire 单源 = <see cref="ForgePanelLayerNav.AllowedTriggerKinds"/>）。</summary>
        private static ForgeEnumOption[] TriggerKindOptions()
        {
            IReadOnlyList<string> wires = ForgePanelLayerNav.AllowedTriggerKinds;
            var options = new ForgeEnumOption[wires.Count];
            for (int i = 0; i < wires.Count; i++) options[i] = O(wires[i], TriggerKindLabel(wires[i]));
            return options;
        }

        /// <summary>主动触发方式 wire → 面板中文名（L7 逐字锁住 4 条标签）。</summary>
        private static string TriggerKindLabel(string wire)
        {
            switch (wire)
            {
                case "instant": return "按下立即";
                case "channel_hold": return "按住引导";
                case "empower": return "攻击时附带";
                case "reactive_window": return "受击时";
                default: return wire ?? "";
            }
        }

        /// <summary>属性条目 → 下拉选项（wire + 目标态中文；顺序沿用词表声明序）。</summary>
        private static ForgeEnumOption[] ToOptions(IReadOnlyList<ForgeStatEntry> entries)
        {
            var options = new ForgeEnumOption[entries.Count];
            for (int i = 0; i < entries.Count; i++) options[i] = O(entries[i].Wire, entries[i].Label);
            return options;
        }

        /// <summary>加成项 6 选 1（标签与 wire 单源 SkillBoostRules，禁另写词表）。</summary>
        private static ForgeEnumOption[] BoostKindOptions()
        {
            var options = new List<ForgeEnumOption>(7);
            options.Add(O(SkillBoostRules.ToWire(SkillBoostKind.None), "不选"));
            IReadOnlyList<SkillBoostKind> all = SkillBoostRules.All;
            for (int i = 0; i < all.Count; i++)
            {
                options.Add(O(SkillBoostRules.ToWire(all[i]), SkillBoostRules.Label(all[i])));
            }
            return options.ToArray();
        }

        /// <summary>
        /// 伤害类型 11 种（damage 与 dot 共用；damage.type / dot.type 下拉与伤害拆散段下拉唯一真源）。
        /// F11：补 chop（劈砍）/ damage（无属性）——与 <see cref="SkillDamageComposition.IsKnownType"/> 口径对齐
        /// （10 个有属性词表 + 无属性 damage）；存量的 chop/damage 段从此能在面板下拉里正常显示/高亮。
        /// </summary>
        public static ForgeEnumOption[] DamageTypeOptions()
        {
            return new[]
            {
                O("blunt", "钝击"),
                O("slash", "斩击"),
                O("pierce", "穿刺"),
                O("chop", "劈砍"),
                O("fire", "火焰"),
                O("frost", "冰霜"),
                O("poison", "毒素"),
                O("lightning", "闪电"),
                O("pickaxe", "镐击"),
                O("spirit", "精神"),
                O("damage", "伤害")
            };
        }

        /// <summary>
        /// 效果块 `damage.type` / `dot.type` 下拉（**10 值**）：从 <see cref="DamageTypeOptions"/> 里
        /// 过滤掉无属性 `damage`（只保留 <see cref="SkillDamageTypeVocabulary"/> 词表内的 wire）。
        /// 修复工坊组合摸底 ③：`damage` 不是语法层/lint `param_value_symbol` 认的效果块伤害类型
        /// （它是 <see cref="SkillDamageCalculator.UnspecifiedType"/>，只服务「伤害拆散」段——
        /// 段下拉仍走 <see cref="DamageTypeOptions"/> 11 值，F11 锁不动）。
        /// 中文标签与顺序沿用 <see cref="DamageTypeOptions"/>，禁另写第二份词表。
        /// </summary>
        public static ForgeEnumOption[] EffectDamageTypeOptions()
        {
            ForgeEnumOption[] all = DamageTypeOptions();
            var kept = new List<ForgeEnumOption>(all.Length);
            for (int i = 0; i < all.Length; i++)
            {
                SkillDamageType parsed;
                if (!SkillDamageTypeVocabulary.TryParse(all[i].Wire, out parsed)) continue;
                kept.Add(all[i]);
            }
            return kept.ToArray();
        }

        /// <summary>
        /// `on_lethal_cleanse` 四词下拉（wire 单源 = <see cref="DeathWardSaveRules.CleanseNames"/>，
        /// 中文单源 = <see cref="SkillForgeFieldLabels.ParamValue"/> 同键分支；禁在面板另写第二份词表）。
        /// </summary>
        private static ForgeEnumOption[] OnLethalCleanseOptions()
        {
            IReadOnlyList<string> wires = DeathWardSaveRules.CleanseNames;
            var options = new ForgeEnumOption[wires.Count];
            for (int i = 0; i < wires.Count; i++)
            {
                options[i] = O(wires[i], SkillForgeFieldLabels.ParamValue(DeathWardSaveRules.OnLethalCleanseKey, wires[i]));
            }
            return options;
        }

        // ============================================================================================
        // 行构造助手（只为可读；结构与构造器见 ForgeFieldMeta）
        // ============================================================================================

        private static ForgeFieldMeta M(
            string layer,
            string field,
            string label,
            ForgeControlKind control,
            string def = null,
            float? min = null,
            float? max = null,
            string unit = null,
            string when = null,
            string score = null,
            ForgeEnumOption[] enums = null,
            string catalog = null,
            string notes = null)
        {
            return new ForgeFieldMeta(layer, field, label, control, def, min, max, unit, when, score, enums, catalog, notes);
        }

        private static ForgeEnumOption O(string wire, string label)
        {
            return new ForgeEnumOption(wire, label);
        }
    }
}
