using System;
using System.Collections.Generic;
using System.Globalization;

namespace DouluoDalu
{
    // ============================================================================================
    // ForgePanelLayerMap：魂技工坊五层参数面 ↔ **现役 SkillDefV3** 的键路径映射单源
    //（片 5a Core 基础设施；甲案：面板仍编辑 v3 定义，五层只是 UI 分组）。
    //
    // 依据（施工以实读为准，行号见规格 R6）：
    //   spec-forge-ui-w5-panel-2026-12-10.md §1（Core 基础设施）+ §7 D1/D2/D3 + §8 R1/R2/R3/R4/R5
    //     + 同写面三簇单写点裁决（A execute↔finisher_window / B zone.radius / C empower 参数）。
    //
    // 铁律（任一条被破坏 = 静默丢参数 / 写错键 / 面板说谎）：
    //   1) **禁发明**：每条目给出**实际 v3 路径**，由实读 SkillDefV3 / ForgeToV3Adapter / ForgeSkillMigrator /
    //      SkillV2Enums 白名单核过（如 SkillDefV3 无 def.Trigger 字段，触发层 kind 是**派生**而非直存）。
    //   2) **D1 verbatim**：写侧只更新本条 meta 暴露键；存量额外键（crowd_scale_pct / damage.flat /
    //      heal.radius / cleanse.radius / 毒刃 mark 族 / delivery_params.toggle_origin 等）
    //      原样保留，禁删禁改写；Hidden 控件键不写默认值覆盖存量。
    //   3) **禁删键**：R1 明确 zone.radius 双键并存时不得删任何一键；簇 A 拨 execute=off 时写 Enabled=false，窗口其余键 verbatim（不删字典）。
    //   4) 零行为变化：本文件无运行时消费点（只被片 5b 面板与测试读取）。
    //   5) 零 catch（Gate b 棘轮）。
    //
    // 与相邻单源的关系（勿互相替代）：
    //   ForgeFieldMetaTable     = 五层参数面本身（124 条：层/字段/控件/默认/条件/费率）。
    //   ForgeToV3Adapter        = 五层库(v4) → v3 定义**整棵重组**（读侧内置库边界）。
    //   本文件                  = 单键路径地图（面板逐键读写 v3 用）+ 结构重组 9 例 + 反向投影全枚举。
    // ============================================================================================

    /// <summary>单个五层字段在 v3 定义里的落点形态（决定读/写实现分支）。</summary>
    public enum ForgeV3Slot
    {
        /// <summary>根层枚举：common.type → def.Kind（JSON "type"）。</summary>
        RootKind,

        /// <summary>根层浮点/整数键（cd / cost_* / charges / dmg_scale / spirit_drain_per_sec）。</summary>
        RootNumber,

        /// <summary>根层字符串键（cooldown_group）。</summary>
        RootString,

        /// <summary>根层复合对象 cost_item{prefab,count}（wire 文本 "prefab|count"）。</summary>
        RootCostItem,

        /// <summary>根层枚举 targeting（target.kind）。</summary>
        RootTargeting,

        /// <summary>根层枚举 delivery（投送 wire；触发/载体共用一槽，见结构规则 ①⑧）。</summary>
        RootDelivery,

        /// <summary>根层枚举 boost_kind（加成项 6 选 1；积分片 b · I2 甲）。</summary>
        RootBoostKind,

        /// <summary>target_params[key]。</summary>
        TargetParam,

        /// <summary>delivery_params[key]。</summary>
        DeliveryParam,

        /// <summary>payloads[].kind（首块；块级键由面板按选中块改写）。</summary>
        PayloadKind,

        /// <summary>payloads[].params[key]（按块 kind 定位首块）。</summary>
        PayloadParam,

        /// <summary>payloads[].timing（块级，非 params 内）。</summary>
        PayloadTiming,

        /// <summary>empower[key]（浮点/整数）。</summary>
        EmpowerNumber,

        /// <summary>empower.window_type（time/count/either）。</summary>
        EmpowerWindowType,

        /// <summary>S5b：empower.trigger_point（on_hit / on_swing_end；缺省 on_hit 不写键）。</summary>
        EmpowerTriggerPoint,

        /// <summary>channel[key]（根 channel 对象）。</summary>
        ChannelString,

        /// <summary>根 passive trigger（被动生效条件；JSON "trigger"）。</summary>
        PassiveTrigger,

        /// <summary>passive_condition[key]。</summary>
        PassiveCondition,

        /// <summary>passive_effects.&lt;行键&gt;（stat 决定行键，行内 value 与之成对）。</summary>
        PassiveEffectDynamic,

        /// <summary>派生：trigger.kind（由 delivery + delivery_params 反推，结构规则 ①）。</summary>
        DerivedTriggerKind,

        /// <summary>派生：delivery.common.kind（触发×载体联合决定，结构规则 ①③⑦）。</summary>
        DerivedDeliveryKind,

        /// <summary>派生：trigger.drain_resource（v3 只有 spirit_drain_per_sec，仅 spirit 可表达）。</summary>
        DerivedDrainResource,

        /// <summary>派生：effect.dash.mode（v3 由 delivery_params.speed 存在性反推，结构规则 ②）。</summary>
        DerivedDashMode,

        /// <summary>簇 A：effect.damage.execute（读窗口 execute；写走 TryWriteExecuteToggle）。</summary>
        DerivedExecute,

        /// <summary>簇 A：effect.damage.hp_threshold（读/写窗口 hp_threshold）。</summary>
        DerivedExecuteThreshold,

        /// <summary>复合：projectile shape_kind + shape ↔ delivery_params.weapon_prefab / prefab（结构规则 ⑨）。</summary>
        CompositeProjectileShape,

        /// <summary>簇 B：delivery.zone.radius ↔ target_params.radius（运行期优先序，R1）。</summary>
        ZoneRadiusPriority,

        /// <summary>无 v3 落点（新模型独有键 / 运行期零载体）——读写一律 false 并给原因。</summary>
        Unmapped
    }

    /// <summary>一条五层字段 → v3 落点（不可变）。</summary>
    public sealed class ForgeLayerBinding
    {
        public ForgeLayerBinding(string layer, string field, ForgeV3Slot slot, string key, bool metaBacked, string notes)
        {
            Layer = layer ?? "";
            Field = field ?? "";
            Slot = slot;
            Key = key ?? "";
            MetaBacked = metaBacked;
            Notes = notes ?? "";
            Path = DescribePath(slot, key);
        }

        /// <summary>五层层名（== ForgeFieldMetaTable.LayerNames 成员）。</summary>
        public string Layer { get; }

        /// <summary>层内字段名（== meta 表 Field；dmg_scale 为表外主旋钮）。</summary>
        public string Field { get; }

        /// <summary>落点形态。</summary>
        public ForgeV3Slot Slot { get; }

        /// <summary>v3 键名（根键 / 参数字典键 / 对象内键）；派生与复合项为规则标识。</summary>
        public string Key { get; }

        /// <summary>是否由 meta 表驱动（false = dmg_scale 主旋钮，表外但同属映射单源；现 128 条 meta）。</summary>
        public bool MetaBacked { get; }

        /// <summary>备注（自动规则 / 无载体原因 / 迁移登记）。</summary>
        public string Notes { get; }

        /// <summary>文档化路径文本（人读；如 <c>delivery_params.radius</c> / <c>payloads[].params.scale</c>）。</summary>
        public string Path { get; }

        private static string DescribePath(ForgeV3Slot slot, string key)
        {
            switch (slot)
            {
                case ForgeV3Slot.TargetParam: return "target_params." + key;
                case ForgeV3Slot.DeliveryParam: return "delivery_params." + key;
                case ForgeV3Slot.PayloadKind: return "payloads[].kind";
                case ForgeV3Slot.PayloadParam: return "payloads[].params." + key;
                case ForgeV3Slot.PayloadTiming: return "payloads[].timing";
                case ForgeV3Slot.EmpowerNumber:
                case ForgeV3Slot.EmpowerWindowType:
                case ForgeV3Slot.EmpowerTriggerPoint: return "empower." + key;
                case ForgeV3Slot.ChannelString: return "channel." + key;
                case ForgeV3Slot.PassiveCondition: return "passive_condition." + key;
                case ForgeV3Slot.PassiveEffectDynamic: return "passive_effects.<" + key + ">";
                case ForgeV3Slot.RootKind: return "type";
                case ForgeV3Slot.RootTargeting: return "targeting";
                case ForgeV3Slot.RootDelivery: return "delivery";
                case ForgeV3Slot.RootCostItem: return "cost_item{prefab,count}";
                case ForgeV3Slot.DerivedTriggerKind: return "trigger.kind（派生）";
                case ForgeV3Slot.DerivedDeliveryKind: return "delivery.common.kind（派生）";
                case ForgeV3Slot.DerivedExecute: return "finisher_window.execute（簇 A）";
                case ForgeV3Slot.DerivedExecuteThreshold: return "finisher_window.hp_threshold（簇 A）";
                case ForgeV3Slot.DerivedDrainResource: return "spirit_drain_per_sec（仅 spirit）";
                case ForgeV3Slot.DerivedDashMode: return "delivery_params.speed 存在性（派生）";
                case ForgeV3Slot.CompositeProjectileShape: return "delivery_params.weapon_prefab|prefab（复合）";
                case ForgeV3Slot.ZoneRadiusPriority: return "delivery_params.radius > target_params.radius（优先序）";
                case ForgeV3Slot.Unmapped: return "（无 v3 落点）";
                default: return key;
            }
        }
    }

    /// <summary>结构重组规则（D2「结构映射 9 例」；序号即规格编号，禁重排）。</summary>
    public sealed class ForgeStructRule
    {
        public ForgeStructRule(string id, string title, string v3Side, string fiveLayerSide, string writeRule)
        {
            Id = id ?? "";
            Title = title ?? "";
            V3Side = v3Side ?? "";
            FiveLayerSide = fiveLayerSide ?? "";
            WriteRule = writeRule ?? "";
        }

        /// <summary>规则号（①②③…⑨；文档与测试逐号引用）。</summary>
        public string Id { get; }

        /// <summary>一句话标题。</summary>
        public string Title { get; }

        /// <summary>v3 侧落点。</summary>
        public string V3Side { get; }

        /// <summary>五层侧视图。</summary>
        public string FiveLayerSide { get; }

        /// <summary>写侧规则（谁是真源 / 允许改什么 / 禁什么）。</summary>
        public string WriteRule { get; }
    }

    /// <summary>v3 wire 的反向投影判定（R3：逐 wire 给「五层投影」或「只读 legacy 行」）。</summary>
    public sealed class ForgeReverseProjection
    {
        public ForgeReverseProjection(string dimension, string wire, bool hasProjection, string projection, string note)
        {
            Dimension = dimension ?? "";
            Wire = wire ?? "";
            HasProjection = hasProjection;
            Projection = projection ?? "";
            Note = note ?? "";
        }

        /// <summary>维度：delivery（11 投送 wire）/ payload_kind（15 块 kind）/ targeting（9 目标 wire）。</summary>
        public string Dimension { get; }

        /// <summary>v3 wire 值。</summary>
        public string Wire { get; }

        /// <summary>true = 有完整五层投影；false = 只读 legacy 行（D1 铁律 passthrough：禁删禁改 kind）。</summary>
        public bool HasProjection { get; }

        /// <summary>投影描述（五层哪个层/字段承载）。</summary>
        public string Projection { get; }

        /// <summary>备注（禁删禁改 / 镜像 B6 / 逆合成何处）。</summary>
        public string Note { get; }
    }

    /// <summary>同写面冲突的单写点裁决（三簇 A/B/C）。</summary>
    public sealed class ForgeSingleWriteCluster
    {
        public ForgeSingleWriteCluster(string id, string title, string truthSource, string writePoint, string aliasView, string forbidden)
        {
            Id = id ?? "";
            Title = title ?? "";
            TruthSource = truthSource ?? "";
            WritePoint = writePoint ?? "";
            AliasView = aliasView ?? "";
            Forbidden = forbidden ?? "";
        }

        /// <summary>A / B / C（规格簇号）。</summary>
        public string Id { get; }

        /// <summary>簇标题。</summary>
        public string Title { get; }

        /// <summary>唯一 v3 真源键。</summary>
        public string TruthSource { get; }

        /// <summary>唯一写点。</summary>
        public string WritePoint { get; }

        /// <summary>别名视图（只读或天然同步）。</summary>
        public string AliasView { get; }

        /// <summary>禁止的第二份存储 / 覆盖行为。</summary>
        public string Forbidden { get; }
    }

    /// <summary>D1：meta 表外的存量键（写侧 verbatim 保留，禁删禁改）。</summary>
    public sealed class ForgeVerbatimKey
    {
        public ForgeVerbatimKey(string owner, string key, string why)
        {
            Owner = owner ?? "";
            Key = key ?? "";
            Why = why ?? "";
        }

        /// <summary>归属（payload 块 kind / delivery 层 / target 层）。</summary>
        public string Owner { get; }

        /// <summary>键名（或键族前缀）。</summary>
        public string Key { get; }

        /// <summary>来源与保留理由。</summary>
        public string Why { get; }
    }

    /// <summary>五层参数面 ↔ v3 键路径映射单源（静态只读）。</summary>
    public static class ForgePanelLayerMap
    {
        /// <summary>全局伤害系数主旋钮（124 键之外；根层 verbatim，H4）。</summary>
        public const string FieldDmgScale = "dmg_scale";

        /// <summary>触发层 kind 字段名（读侧派生，见结构规则 ①）。</summary>
        public const string FieldTriggerKind = "kind";

        /// <summary>投送层 kind 字段名（读侧派生，见结构规则 ①③⑦）。</summary>
        public const string FieldDeliveryKind = "kind";

        /// <summary>簇 A：处决三元组所在层。</summary>
        public const string LayerEffectDamage = ForgeFieldMetaTable.LayerEffectDamage;

        /// <summary>
        /// ① apply_buff 副属性数值（value2）的写侧自动缺省：面板选中 stat2 但还没填数值时补这一枚，
        /// 与 effect.apply_buff.value 的 meta 缺省 0 同口径（语法层要求 stat2/value2 成对，缺一即编译失败）。
        /// </summary>
        public const string ApplyBuffSecondValueDefault = "0";

        /// <summary>被动层（effects.stat / effects.value 动态行）。</summary>
        public const string LayerPassive = ForgeFieldMetaTable.LayerPassive;

        /// <summary>cost_item 的 wire 分隔符（"prefab|count"；面板复合控件同源）。</summary>
        public const char CostItemSeparator = '|';

        /// <summary>全部绑定（129 = meta 128 条 + dmg_scale 主旋钮；声明序 = meta 表序）。</summary>
        public static IReadOnlyList<ForgeLayerBinding> Bindings { get { return s_bindings; } }

        /// <summary>结构重组 9 例（D2；序号即规格编号）。</summary>
        public static IReadOnlyList<ForgeStructRule> StructRules { get { return s_structRules; } }

        /// <summary>反向投影全枚举（R3：11 投送 wire + 15 块 kind + 9 目标 wire = 35 行）。</summary>
        public static IReadOnlyList<ForgeReverseProjection> ReverseProjections { get { return s_reverse; } }

        /// <summary>同写面三簇单写点裁决（A/B/C）。</summary>
        public static IReadOnlyList<ForgeSingleWriteCluster> SingleWriteClusters { get { return s_clusters; } }

        /// <summary>D1 存量额外键清单（写侧 verbatim 保留）。</summary>
        public static IReadOnlyList<ForgeVerbatimKey> VerbatimExtraKeys { get { return s_verbatim; } }

        // ============================================================================================
        // 查询
        // ============================================================================================

        /// <summary>按 (层, 字段) 取绑定；无则 null。</summary>
        public static ForgeLayerBinding Find(string layer, string field)
        {
            for (int i = 0; i < s_bindings.Length; i++)
            {
                if (string.Equals(s_bindings[i].Layer, layer, StringComparison.Ordinal)
                    && string.Equals(s_bindings[i].Field, field, StringComparison.Ordinal))
                {
                    return s_bindings[i];
                }
            }
            return null;
        }

        /// <summary>D1：该键是否属于某 payload kind 的「表外存量键」（写侧不得默认值覆盖）。</summary>
        public static bool IsVerbatimExtraPayloadKey(string payloadKind, string key)
        {
            for (int i = 0; i < s_verbatim.Length; i++)
            {
                if (!string.Equals(s_verbatim[i].Owner, payloadKind, StringComparison.Ordinal)) continue;
                if (string.Equals(s_verbatim[i].Key, key, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        /// <summary>反向投影行（按维度 + wire）。</summary>
        public static ForgeReverseProjection ProjectionOf(string dimension, string wire)
        {
            for (int i = 0; i < s_reverse.Length; i++)
            {
                if (string.Equals(s_reverse[i].Dimension, dimension, StringComparison.Ordinal)
                    && string.Equals(s_reverse[i].Wire, wire, StringComparison.Ordinal))
                {
                    return s_reverse[i];
                }
            }
            return null;
        }

        // ============================================================================================
        // 读：五层字段 → 值（文本；null/缺键 ⇒ false）
        // ============================================================================================

        /// <summary>
        /// 读单键当前值。返回 false = 该键不可读（Unmapped / 复合需配套键 / 定义缺该块）。
        /// 派生键（trigger.kind / delivery.common.kind）按结构规则反推。
        /// </summary>
        public static bool TryRead(SkillDefV3 def, string layer, string field, out string value)
        {
            value = null;
            if (def == null) return false;
            ForgeLayerBinding b = Find(layer, field);
            if (b == null) return false;
            return TryReadByBinding(def, b, -1, out value);
        }

        /// <summary>
        /// 读单键（**按选中块下标**，片 5b-2）。<paramref name="payloadIndex"/> &gt;= 0 且未越界 ⇒ 只读该块；
        /// -1 或越界 ⇒ 回退旧语义「按 kind 找首块」（与无下标重载逐字节一致）。
        /// 多同种块并存时防写偏首块（5b-2 入口必修）。
        /// </summary>
        public static bool TryRead(SkillDefV3 def, string layer, string field, int payloadIndex, out string value)
        {
            value = null;
            if (def == null) return false;
            ForgeLayerBinding b = Find(layer, field);
            if (b == null) return false;
            return TryReadByBinding(def, b, payloadIndex, out value);
        }

        private static bool TryReadByBinding(SkillDefV3 def, ForgeLayerBinding b, int payloadIndex, out string value)
        {
            value = null;
            switch (b.Slot)
            {
                case ForgeV3Slot.RootKind:
                    value = SkillDefV3Wire.KindToWire(def.Kind);
                    return true;
                case ForgeV3Slot.RootNumber:
                    return TryReadRootNumber(def, b.Key, out value);
                case ForgeV3Slot.RootString:
                    value = def.CooldownGroup ?? "";
                    return true;
                case ForgeV3Slot.RootCostItem:
                    {
                        SkillDefCostItemV3 item = def.CostItem;
                        if (item == null) return false;
                        value = (item.Prefab ?? "") + CostItemSeparator
                                + item.Count.ToString(CultureInfo.InvariantCulture);
                        return true;
                    }
                case ForgeV3Slot.RootTargeting:
                    value = SkillV2Enums.ToWire(def.Targeting);
                    return true;
                case ForgeV3Slot.RootDelivery:
                    value = SkillV2Enums.ToWire(def.Delivery);
                    return true;
                case ForgeV3Slot.RootBoostKind:
                    value = SkillBoostRules.ToWire(def.BoostKind);
                    return true;
                case ForgeV3Slot.TargetParam:
                    return TryReadDict(def.TargetParams, b.Key, out value);
                case ForgeV3Slot.DeliveryParam:
                    return TryReadDeliveryParamFor(def, b, out value);
                case ForgeV3Slot.PayloadKind:
                    {
                        int index = ResolvePayloadIndex(def, payloadIndex, null);
                        if (index < 0) return false;
                        value = SkillV2Enums.ToWire(def.Payloads[index].Kind);
                        return true;
                    }
                case ForgeV3Slot.PayloadParam:
                    // 簇 A：处决窗口生效时 damage.scale 是 finisher_window.multiplier 的别名视图
                    if (string.Equals(b.Layer, LayerEffectDamage, StringComparison.Ordinal)
                        && string.Equals(b.Key, "scale", StringComparison.Ordinal)
                        && IsExecuteWindowActive(def))
                    {
                        return TryReadExecuteTriple(def, "scale", out value);
                    }
                    return TryReadPayloadParam(def, b, payloadIndex, out value);
                case ForgeV3Slot.PayloadTiming:
                    {
                        int index = ResolvePayloadIndex(def, payloadIndex, null);
                        if (index < 0) return false;
                        SkillDefPayloadV3 p = def.Payloads[index];
                        value = p.Timing ?? "";
                        return true;
                    }
                case ForgeV3Slot.EmpowerNumber:
                    {
                        SkillDefEmpowerV3 e = def.Empower;
                        if (e == null) return false;
                        return TryReadEmpowerNumber(e, b.Key, out value);
                    }
                case ForgeV3Slot.EmpowerWindowType:
                    value = def.Empower == null ? "" : SkillDefV3Wire.WindowTypeToWire(def.Empower.WindowType);
                    return true;
                case ForgeV3Slot.EmpowerTriggerPoint:
                    value = SkillSwingTriggerRules.TriggerPointOf(def.Empower);
                    return true;
                case ForgeV3Slot.ChannelString:
                    {
                        SkillDefChannelV3 c = def.Channel;
                        if (c == null) return false;
                        value = c.ReleaseMode ?? "";
                        return true;
                    }
                case ForgeV3Slot.PassiveTrigger:
                    value = SkillV2Enums.ToWire(def.PassiveTrigger);
                    return true;
                case ForgeV3Slot.PassiveCondition:
                    return TryReadDict(def.PassiveCondition, b.Key, out value);
                case ForgeV3Slot.DerivedTriggerKind:
                    value = ResolveTriggerKind(def);
                    return true;
                case ForgeV3Slot.DerivedDeliveryKind:
                    value = ResolveDeliveryKind(def);
                    return true;
                case ForgeV3Slot.DerivedDrainResource:
                    // v3 只有根 spirit_drain_per_sec ⇒ 仅 spirit 可表达（原恒真三元已简化为字面量，语义不变）
                    value = "spirit";
                    return true;
                case ForgeV3Slot.DerivedDashMode:
                    value = DashModeWire(def);
                    return true;
                case ForgeV3Slot.DerivedExecute:
                    return TryReadExecuteTriple(def, "execute", out value);
                case ForgeV3Slot.DerivedExecuteThreshold:
                    return TryReadExecuteTriple(def, "hp_threshold", out value);
                case ForgeV3Slot.CompositeProjectileShape:
                    return TryReadProjectileShape(def, out value);
                case ForgeV3Slot.ZoneRadiusPriority:
                    return TryReadZoneRadius(def, out value);
                case ForgeV3Slot.PassiveEffectDynamic:
                case ForgeV3Slot.Unmapped:
                default:
                    return false;
            }
        }

        private static bool TryReadDict(Dictionary<string, string> dict, string key, out string value)
        {
            value = null;
            if (dict == null) return false;
            return dict.TryGetValue(key, out value);
        }

        private static bool TryReadRootNumber(SkillDefV3 def, string key, out string value)
        {
            value = null;
            switch (key)
            {
                case "cd": value = Num(def.Cd); return true;
                case "cost_spirit": value = Num(def.CostSpirit); return true;
                case "cost_stamina": value = Num(def.CostStamina); return true;
                case "cost_hp": value = Num(def.CostHp); return true;
                case "charges": value = def.Charges.ToString(CultureInfo.InvariantCulture); return true;
                case FieldDmgScale: value = Num(def.DmgScale); return true;
                case "boost_points": value = Num(def.BoostPoints); return true;
                case "over_absorb_year": value = def.OverAbsorbYear.ToString(CultureInfo.InvariantCulture); return true;
                case "spirit_drain_per_sec": value = Num(def.SpiritDrainPerSec); return true;
                default: return false;
            }
        }

        private static bool TryReadEmpowerNumber(SkillDefEmpowerV3 e, string key, out string value)
        {
            value = null;
            switch (key)
            {
                case "window_time": value = Num(e.WindowTime); return true;
                case "window_count": value = e.WindowCount.ToString(CultureInfo.InvariantCulture); return true;
                case "hit_radius": value = Num(e.HitRadius); return true;
                case "bounce_count": value = e.BounceCount.ToString(CultureInfo.InvariantCulture); return true;
                case "bounce_radius": value = Num(e.BounceRadius); return true;
                case "terrain_mult": value = Num(e.TerrainMult); return true;
                case "homing": value = Num(e.Homing); return true;
                default: return false;
            }
        }

        /// <summary>
        /// 投送参数读（N2 单源逆映射）：empower×projectile 的真实参数住在 <c>empower.attack_payload.params</c>
        /// （launch 词表）而不是 delivery_params。面板/测试一律经本方法读，禁面板手写第二份逆映射。
        /// 未逆映射键（spawn_height/fall/splash_radius 等 launch 词表不存在的键）返回 false，不猜路径。
        /// </summary>
        private static bool TryReadDeliveryParamFor(SkillDefV3 def, ForgeLayerBinding b, out string value)
        {
            value = null;
            if (string.Equals(b.Layer, ForgeFieldMetaTable.LayerDeliveryProjectile, StringComparison.Ordinal)
                && string.Equals(ResolveTriggerKind(def), "empower", StringComparison.Ordinal))
            {
                SkillDefPayloadV3 launch;
                if (!TryGetEmpowerLaunchPayload(def, out launch)) return false;
                if (launch.Params == null) return false;
                string launchKey = LaunchKeyOfProjectileField(b.Key);
                if (launchKey == null) return false;
                return launch.Params.TryGetValue(launchKey, out value);
            }
            // 注意：本方法返回 v3 线值本体（0/1），不做五层词表投影——面板显示与条件求值经
            // ForgePanelLayerNav.MetaVisibleValue 单源投影（与 TryWriteDeliveryParam 的写侧词表成对）。
            return TryReadDict(def.DeliveryParams, b.Key, out value);
        }

        /// <summary>
        /// N2：五层 delivery.projectile 字段 → launch 词表键（逆映射唯一一份；面板禁手写）。
        /// 口径照 ForgeToV3Adapter.ReverseLaunch：只逆映射它真正写出的键（speed/radius/pierce/count），
        /// distance 故意不映射（ReverseLaunch 也不写，写了就是第二真源）。
        /// </summary>
        public static string LaunchKeyOfProjectileField(string field)
        {
            switch (field)
            {
                case "speed": return SkillLaunchParams.SpeedKey;
                case "hit_radius": return SkillLaunchParams.RadiusKey;
                case "pierce": return SkillLaunchParams.PierceKey;
                case "count": return SkillLaunchParams.CountKey;
                default: return null;
            }
        }

        /// <summary>empower 的 attack_payload 只在 Kind=launch_projectile 时构成「projectile 载体」。</summary>
        private static bool TryGetEmpowerLaunchPayload(SkillDefV3 def, out SkillDefPayloadV3 launch)
        {
            launch = null;
            if (def == null || def.Empower == null) return false;
            SkillDefPayloadV3 payload = def.Empower.AttackPayload;
            if (payload == null || payload.Kind != SkillPayloadKind.LaunchProjectile) return false;
            launch = payload;
            return true;
        }


        private static bool TryReadPayloadParam(SkillDefV3 def, ForgeLayerBinding b, int payloadIndex, out string value)
        {
            value = null;
            string kind = KindWireOfLayer(b.Layer);
            int index = ResolvePayloadIndex(def, payloadIndex, kind);
            if (index < 0) return false;
            SkillDefPayloadV3 p = def.Payloads[index];
            if (p.Params == null) return false;
            return p.Params.TryGetValue(b.Key, out value);
        }

        /// <summary>被动层动态行（passive_effects.&lt;行键&gt;）：stat 与 value 同键成对。</summary>
        public static bool TryReadPassiveEffect(SkillDefV3 def, string rowKey, out string value)
        {
            value = null;
            if (def == null || def.PassiveEffects == null || string.IsNullOrEmpty(rowKey)) return false;
            return def.PassiveEffects.TryGetValue(rowKey, out value);
        }

        // ============================================================================================
        // 写：单键（D1：只动本条键；其余 verbatim）
        // ============================================================================================

        /// <summary>
        /// 写单键。返回 false = 不可写（Unmapped / 复合需配套键 / 定义缺该块 / 值非法）。
        /// 空串语义 = 「未设」⇒ 从参数字典移除该键（根层与复合对象除外，见各分支注释）。
        /// </summary>
        public static bool TryWrite(SkillDefV3 def, string layer, string field, string value)
        {
            return TryWrite(def, layer, field, -1, value, out _);
        }

        /// <summary>
        /// 写单键（**带 D-40 清扫结算**）：语义同无 out 重载，额外返回「因本次写 trigger 被清掉的条件键」
        /// （非 trigger 写恒为空表，见 <see cref="TryWrite(SkillDefV3, string, string, int, string, out IList{string})"/>）。
        /// </summary>
        public static bool TryWrite(SkillDefV3 def, string layer, string field, string value, out IList<string> sweptConditionKeys)
        {
            return TryWrite(def, layer, field, -1, value, out sweptConditionKeys);
        }

        /// <summary>写单键（**按选中块下标**，5b-2）：语义同无下标重载，只把「按 kind 找首块」换成「选中块」。</summary>
        public static bool TryWrite(SkillDefV3 def, string layer, string field, int payloadIndex, string value)
        {
            return TryWrite(def, layer, field, payloadIndex, value, out _);
        }

        /// <summary>
        /// 写单键（按选中块下标 + D-40 清扫结算）——**写 trigger 的唯一清扫触发点**。
        /// <para>
        /// 为何放公共重载而不是 <see cref="TryWriteByBinding"/> 的 <c>case ForgeV3Slot.PassiveTrigger</c> 内：
        /// TryWriteByBinding 是 private 且带 20+ 早退分支，改它风险高；公共重载是它的**全部生产入口**
        /// （面板 8 处 TryWrite 调用全走这里）⇒ 单点触发即可覆盖所有调用方，且能把被清键清单交给 UI 提示。
        /// 清扫语义单源仍在 <see cref="PassiveDefParamRules.SweepUnconsumedConditionKeys"/>（规则层）。
        /// </para>
        /// <para>
        /// 触发条件钉死：<c>写成功</c> 且 <c>绑定槽 == ForgeV3Slot.PassiveTrigger</c>（按 Slot 判、**禁**按字段名字串判）。
        /// 其余字段写入（含 <c>passive_condition.hp_pct</c> 本身）被清键清单恒为空表 ⇒ 零行为变化。
        /// </para>
        /// </summary>
        public static bool TryWrite(SkillDefV3 def, string layer, string field, int payloadIndex, string value,
                                    out IList<string> sweptConditionKeys)
        {
            sweptConditionKeys = NoSweptConditionKeys;
            if (def == null) return false;
            ForgeLayerBinding b = Find(layer, field);
            if (b == null) return false;
            bool ok = TryWriteByBinding(def, b, payloadIndex, value);
            // D-40：写 trigger 成功即反向清扫「新 trigger 不再消费」的条件键（禁碰 ZeroConsumedConditionKeys）。
            if (ok && b.Slot == ForgeV3Slot.PassiveTrigger)
                sweptConditionKeys = PassiveDefParamRules.SweepUnconsumedConditionKeys(def, def.PassiveTrigger);
            return ok;
        }

        /// <summary>无可清键时的共享空表（不可变；调用方只读 Count/索引，禁写入）。</summary>
        private static readonly IList<string> NoSweptConditionKeys = Array.Empty<string>();

        private static bool TryWriteByBinding(SkillDefV3 def, ForgeLayerBinding b, int payloadIndex, string value)
        {
            switch (b.Slot)
            {
                case ForgeV3Slot.RootKind:
                    {
                        SkillDefKind kind;
                        if (!SkillDefV3Wire.TryParseKind(value, out kind)) return false;
                        def.Kind = kind;
                        return true;
                    }
                case ForgeV3Slot.RootNumber:
                    return TryWriteRootNumber(def, b.Key, value);
                case ForgeV3Slot.RootString:
                    def.CooldownGroup = value ?? "";
                    return true;
                case ForgeV3Slot.RootCostItem:
                    return TryWriteCostItem(def, value);
                case ForgeV3Slot.RootTargeting:
                    return TryWriteTargetKind(def, value);
                case ForgeV3Slot.RootDelivery:
                    {
                        SkillDelivery delivery;
                        if (!SkillV2Enums.TryParseDelivery(value, out delivery)) return false;
                        def.Delivery = delivery;
                        return true;
                    }
                case ForgeV3Slot.RootBoostKind:
                    {
                        SkillBoostKind kind;
                        if (!SkillBoostRules.TryParse(value, out kind)) return false;
                        def.BoostKind = kind;
                        return true;
                    }
                case ForgeV3Slot.TargetParam:
                    return TryWriteDict(def.TargetParams, b.Key, value);
                case ForgeV3Slot.DeliveryParam:
                    return TryWriteDeliveryParam(def, b, value);
                case ForgeV3Slot.PayloadKind:
                    return TryWritePayloadKind(def, payloadIndex, value);
                case ForgeV3Slot.PayloadParam:
                    return TryWritePayloadParam(def, b, payloadIndex, value);
                case ForgeV3Slot.PayloadTiming:
                    return TryWritePayloadTiming(def, payloadIndex, value);
                case ForgeV3Slot.EmpowerNumber:
                case ForgeV3Slot.EmpowerWindowType:
                case ForgeV3Slot.EmpowerTriggerPoint:
                    return TryWriteEmpower(def, b, value);
                case ForgeV3Slot.ChannelString:
                    {
                        SkillDefChannelV3 c = def.Channel;
                        if (c == null) return false;
                        if (string.Equals(b.Key, "release_mode", StringComparison.Ordinal))
                        {
                            if (string.IsNullOrEmpty(value)) return false;
                            c.ReleaseMode = value;
                            return true;
                        }
                        return false;
                    }
                case ForgeV3Slot.PassiveTrigger:
                    {
                        PassiveTrigger trigger;
                        if (!SkillV2Enums.TryParsePassiveTrigger(value, out trigger)) return false;
                        def.PassiveTrigger = trigger;
                        // P2 甲案联动（规格 §2.2 / ⑧）：mode×trigger 是完全划分 ⇒ 改 trigger 时按完全划分**反查 mode 一起写**，
                        // 否则这次修改必然落出一个非法组合，下次 lint 就到 passive_mode_trigger_mismatch（红 L4）。
                        // 反查单源 = SkillV2Enums.ModeForTrigger（从 AllowedTriggers 派生，禁本地再写一份 switch）；
                        // mode 不是独立可编辑字段（L2 passive=4 不破），这里仅同步内部依赖。
                        // 注（N1）：顶层高级/专家档的 trigger Select 走 SkillForgeEditing.SetValue，**本批不联动**（残留登记）。
                        PassiveMode mode;
                        if (SkillV2Enums.TryModeForTrigger(trigger, out mode)) def.PassiveMode = mode;
                        return true;
                    }
                case ForgeV3Slot.PassiveCondition:
                    return TryWriteDict(def.PassiveCondition, b.Key, value);
                case ForgeV3Slot.DerivedTriggerKind:
                    return TryWriteTriggerKind(def, value);
                case ForgeV3Slot.DerivedDeliveryKind:
                    return TryWriteDeliveryKind(def, value);
                case ForgeV3Slot.DerivedDashMode:
                    return TryWriteDashMode(def, value);
                case ForgeV3Slot.DerivedExecute:
                    {
                        if (string.Equals(value, "1", StringComparison.Ordinal) || string.Equals(value, "true", StringComparison.Ordinal))
                            return TryWriteExecuteToggle(def, true);
                        if (string.Equals(value, "0", StringComparison.Ordinal) || string.Equals(value, "false", StringComparison.Ordinal))
                            return TryWriteExecuteToggle(def, false);
                        return false;
                    }
                case ForgeV3Slot.DerivedExecuteThreshold:
                    return TryWriteExecuteHpThreshold(def, value);
                case ForgeV3Slot.ZoneRadiusPriority:
                    return TryWriteZoneRadius(def, value);
                case ForgeV3Slot.PassiveEffectDynamic:
                case ForgeV3Slot.CompositeProjectileShape:
                case ForgeV3Slot.DerivedDrainResource:
                case ForgeV3Slot.Unmapped:
                default:
                    return false;
            }
        }

        /// <summary>被动层动态行写入（stat 为行键、value 为行值；空值 ⇒ 删行）。</summary>
        public static bool TryWritePassiveEffect(SkillDefV3 def, string rowKey, string value)
        {
            if (def == null || string.IsNullOrEmpty(rowKey)) return false;
            if (def.PassiveEffects == null) def.PassiveEffects = new Dictionary<string, string>(StringComparer.Ordinal);
            if (string.IsNullOrEmpty(value))
            {
                def.PassiveEffects.Remove(rowKey);
                return true;
            }
            def.PassiveEffects[rowKey] = value;
            return true;
        }

        private static bool TryWriteRootNumber(SkillDefV3 def, string key, string value)
        {
            double number;
            if (!TryParseNumber(value, out number)) return false;
            switch (key)
            {
                case "cd": def.Cd = (float)number; return true;
                case "cost_spirit": def.CostSpirit = (float)number; return true;
                case "cost_stamina": def.CostStamina = (float)number; return true;
                case "cost_hp": def.CostHp = (float)number; return true;
                case "charges": def.Charges = (int)number; return true;
                case FieldDmgScale: def.DmgScale = (float)number; return true;
                case "boost_points": def.BoostPoints = (float)number; return true;
                // over_absorb_year 是整数年；负值/脏值不写（缺省 0 语义是「不写键」，故 0 也照写="缺省态"）
                case "over_absorb_year":
                    if (number < 0d) return false;
                    def.OverAbsorbYear = (int)number;
                    return true;
                case "spirit_drain_per_sec": def.SpiritDrainPerSec = (float)number; return true;
                default: return false;
            }
        }

        private static bool TryWriteCostItem(SkillDefV3 def, string value)
        {
            string text = value ?? "";
            int split = text.IndexOf(CostItemSeparator);
            string prefab = split < 0 ? text : text.Substring(0, split);
            string countText = split < 0 ? "" : text.Substring(split + 1);
            int count = 0;
            if (countText.Length > 0 && !int.TryParse(countText, NumberStyles.Integer, CultureInfo.InvariantCulture, out count))
                return false;
            if (def.CostItem == null) def.CostItem = new SkillDefCostItemV3();
            def.CostItem.Prefab = prefab;
            def.CostItem.Count = count;
            return true;
        }

        /// <summary>
        /// 目标形态写入。结构规则 + S1：选「圆形·指定目标」（allies_radius）时**自动写 center=target**
        /// （运行期 ResolveCenter 缺省 selfAnchor ⇒ 不写就是「自中心友军光环」，与中文名不符）。
        /// center=target 无准星时运行期回退 point（TargetParams 白名单允许任何形态，故自动填值零 meta 改动）。
        /// </summary>
        private static bool TryWriteTargetKind(SkillDefV3 def, string value)
        {
            SkillTargeting targeting;
            if (!SkillV2Enums.TryParseTargeting(value, out targeting)) return false;
            def.Targeting = targeting;
            // 区域跟随恢复批（zone-follow §4.6）：切到不允许跟随的目标方式（远程选点）时自动删 follow_caster 键
            //（幂等单源 ZoneFollowRules.ClearIfNotAllowed；与 allies_radius 联动写 center 同一先例）。
            ZoneFollowRules.ClearIfNotAllowed(def);
            if (targeting == SkillTargeting.AlliesRadius)
            {
                if (def.TargetParams == null)
                    def.TargetParams = new Dictionary<string, string>(StringComparer.Ordinal);
                def.TargetParams["center"] = "target";
            }
            return true;
        }

        private static bool TryWriteDict(Dictionary<string, string> dict, string key, string value)
        {
            if (dict == null) return false;
            if (string.IsNullOrEmpty(value))
            {
                dict.Remove(key);
                return true;
            }
            dict[key] = value;
            return true;
        }

        /// <summary>
        /// 投送参数字典写入（形态词表转换同源）：
        /// trigger_on_enter 的 zone/trap 与 v3 的 0/1 开关互转；move_policy 的 free/locked 与 lock_move 0/1 互转。
        /// 其余键按值 verbatim。（R1：radius 的删键禁令在 ZoneRadiusPriority 分支，本分支不写 radius。）
        /// N2 写侧对称：empower×projectile 的 projectile 参数写进 <c>empower.attack_payload.params</c>
        ///（launch 词表），不落 delivery_params——否则切回 instant 会留下一条幽灵载体参数。
        /// </summary>
        private static bool TryWriteDeliveryParam(SkillDefV3 def, ForgeLayerBinding b, string value)
        {
            string key = b.Key;
            if (string.Equals(b.Layer, ForgeFieldMetaTable.LayerDeliveryProjectile, StringComparison.Ordinal)
                && string.Equals(ResolveTriggerKind(def), "empower", StringComparison.Ordinal))
            {
                SkillDefPayloadV3 launch;
                if (!TryGetEmpowerLaunchPayload(def, out launch)) return false;
                string launchKey = LaunchKeyOfProjectileField(key);
                if (launchKey == null) return false;
                if (launch.Params == null)
                    launch.Params = new Dictionary<string, string>(StringComparer.Ordinal);
                if (string.IsNullOrEmpty(value))
                {
                    launch.Params.Remove(launchKey);
                    return true;
                }
                launch.Params[launchKey] = value;
                return true;
            }
            if (def.DeliveryParams == null)
                def.DeliveryParams = new Dictionary<string, string>(StringComparer.Ordinal);
            // 批 C P3b（toggle 单源）：开关技标记键值域只有「"1" / 无键」两种——
            // 运行期 IsFlagOn 只认字面 "1"（SkillParamRules.ReadsFlagToken 同口径），写 "0" 会留下
            // 「键在但读假」的死值；关 = 删键（与 44 行官方开关技同形，禁第二套开关）。
            if (string.Equals(key, SkillParamRules.ToggleOriginParamKey, StringComparison.Ordinal))
            {
                if (string.Equals(value, "1", StringComparison.Ordinal))
                {
                    def.DeliveryParams[key] = "1";
                    return true;
                }
                if (string.IsNullOrEmpty(value) || string.Equals(value, "0", StringComparison.Ordinal))
                {
                    def.DeliveryParams.Remove(key);
                    return true;
                }
                return false;
            }
            // 区域跟随恢复批（zone-follow §4.2）：`follow_caster` 同 toggle_origin 的值域（只落 "1" 或删键）+
            // 烟幕域禁开（尘 2026-12-20 拍板）：开 = 写入后按核心单源 SkillConcealRules.IsSmokeZoneFollowForbidden
            // 复检，命中则撤回并拒写；关 / 清空 = 无条件删键（已有值的烟幕行也必须能关）；其它值 = 拒写。
            // 不按 targeting 拒写：远程选点由「行隐藏 + 切目标自动删键 + lint 红码 + 运行期归一」四道把守。
            if (string.Equals(key, ZoneFollowRules.ParamKey, StringComparison.Ordinal))
            {
                if (string.Equals(value, "1", StringComparison.Ordinal))
                {
                    def.DeliveryParams[key] = "1";
                    if (SkillConcealRules.IsSmokeZoneFollowForbidden(def.Delivery, def.DeliveryParams, def.Payloads))
                    {
                        def.DeliveryParams.Remove(key);
                        return false;
                    }
                    return true;
                }
                if (string.IsNullOrEmpty(value) || string.Equals(value, "0", StringComparison.Ordinal))
                {
                    def.DeliveryParams.Remove(key);
                    return true;
                }
                return false;
            }
            if (string.Equals(key, "trigger_on_enter", StringComparison.Ordinal))
            {
                string wire = value ?? "";
                if (string.Equals(wire, "trap", StringComparison.Ordinal)) { def.DeliveryParams[key] = "1"; return true; }
                if (string.Equals(wire, "zone", StringComparison.Ordinal)) { def.DeliveryParams[key] = "0"; return true; }
                if (string.Equals(wire, "1", StringComparison.Ordinal) || string.Equals(wire, "0", StringComparison.Ordinal))
                {
                    def.DeliveryParams[key] = wire;
                    return true;
                }
                return false;
            }
            // 模块组装化批 B4（R8）：effect.dash.form 的特殊取值 "none" 不是一个合法的 mode wire
            //（`delivery_params.mode` 的值域 = SpecialTraversalMode 十词表，无 none）⇒ 「无特殊形态」的正确写法是
            // **删键**（纯 dash_move，运行期落 ExecuteDashMove/SkillDashSweep）。
            // 退役批·R2b：别名 `traversal_mode` 已整条退役（不再是合法键），无需再删第二份。
            if (string.Equals(b.Layer, ForgeFieldMetaTable.LayerEffectDash, StringComparison.Ordinal)
                && string.Equals(key, TraversalRules.ModeParamKey, StringComparison.Ordinal))
            {
                string wire = value ?? "";
                if (string.Equals(wire, ForgeModelDefaults.DashForm, StringComparison.Ordinal))
                {
                    def.DeliveryParams.Remove(key);
                    return true;
                }
            }
            if (string.Equals(key, "lock_move", StringComparison.Ordinal))
            {
                string wire = value ?? "";
                if (string.Equals(wire, "free", StringComparison.Ordinal)) { def.DeliveryParams[key] = "0"; return true; }
                if (string.Equals(wire, "locked", StringComparison.Ordinal)) { def.DeliveryParams[key] = "1"; return true; }
                if (string.Equals(wire, "0", StringComparison.Ordinal) || string.Equals(wire, "1", StringComparison.Ordinal))
                {
                    def.DeliveryParams[key] = wire;
                    return true;
                }
                return false;
            }
            bool ok = TryWriteDict(def.DeliveryParams, key, value);
            // ⑦ 写侧自动切（与旧写口 SkillForgeEditing.SetValue 同一模式/同一判据）：
            // 五层写 effect.dash.destination_mode=to_marked_point_plain 时补齐强制引导三件（channel_hold + 10 秒 + 锁移动）
            // ——此前只有旧 SetValue 路径有这一钩子，五层面板选纯地图传送直接红 plain_teleport_forced_channel。
            if (ok && string.Equals(key, SkillDisplacementRules.DestinationModeKey, StringComparison.Ordinal))
                SkillForgeFieldAccess.ApplyPlainForcedChannelDefaults(def);
            return ok;
        }

        private static bool TryWritePayloadKind(SkillDefV3 def, int payloadIndex, string value)
        {
            SkillPayloadKind kind;
            if (!SkillV2Enums.TryParsePayloadKind(value, out kind)) return false;
            int index = ResolvePayloadIndex(def, payloadIndex, null);
            if (index < 0) return false;
            // 块级键：catalog 给「首块」规则；面板按选中块改写（5b），并把旧 kind 的封闭键集清理交面板。
            def.Payloads[index].Kind = kind;
            return true;
        }

        private static bool TryWritePayloadParam(SkillDefV3 def, ForgeLayerBinding b, int payloadIndex, string value)
        {
            // 簇 A：处决窗口生效期，damage.scale 是 finisher_window.multiplier 的别名视图（写窗口、块 scale 钉 "1"）。
            if (string.Equals(b.Layer, LayerEffectDamage, StringComparison.Ordinal)
                && string.Equals(b.Key, "scale", StringComparison.Ordinal)
                && IsExecuteWindowActive(def))
            {
                return TryWriteExecuteScale(def, value);
            }
            string kind = KindWireOfLayer(b.Layer);
            int index = ResolvePayloadIndex(def, payloadIndex, kind);
            if (index < 0) return false;
            SkillDefPayloadV3 p = def.Payloads[index];
            if (p.Params == null) p.Params = new Dictionary<string, string>(StringComparer.Ordinal);
            bool isApplyBuffLayer = string.Equals(b.Layer, ForgeFieldMetaTable.LayerEffectApplyBuff, StringComparison.Ordinal);
            bool isApplyBuffStat2 = isApplyBuffLayer && string.Equals(b.Key, "stat2", StringComparison.Ordinal);
            // ①（补）：apply_buff 主/副属性同槽位会被计划编译硬拒（「stat 与 stat2 是同一个属性」）
            // ⇒ 写口直接拒写（面板下拉亦已过滤，见 ForgePanelLayerNav.AllowedApplyBuffStat2Wires）。
            if (isApplyBuffLayer && !string.IsNullOrEmpty(value)
                && (string.Equals(b.Key, "stat", StringComparison.Ordinal) || string.Equals(b.Key, "stat2", StringComparison.Ordinal)))
            {
                string otherKey = string.Equals(b.Key, "stat", StringComparison.Ordinal) ? "stat2" : "stat";
                string otherValue;
                if (p.Params.TryGetValue(otherKey, out otherValue) && SkillBuffVocabulary.AreSameStat(value, otherValue))
                    return false;
            }
            if (string.IsNullOrEmpty(value))
            {
                p.Params.Remove(b.Key);
                // ① 副属性成对：清掉 stat2 时把 value2 一并清掉（留孤儿 value2 会被语法层硬拒）。
                if (isApplyBuffStat2) p.Params.Remove("value2");
                return true;
            }
            p.Params[b.Key] = value;
            // ① 副属性成对：选中 stat2 而 value2 缺键/空 ⇒ 自动补缺省数值（已有值不覆盖，显式 0 保留）。
            if (isApplyBuffStat2)
            {
                string existing;
                if (!p.Params.TryGetValue("value2", out existing) || string.IsNullOrEmpty(existing))
                    p.Params["value2"] = ApplyBuffSecondValueDefault;
            }
            return true;
        }

        private static bool TryWritePayloadTiming(SkillDefV3 def, int payloadIndex, string value)
        {
            int index = ResolvePayloadIndex(def, payloadIndex, null);
            if (index < 0) return false;
            // ⑤ per_tick 只对 damage / heal_resource 块开放（判据单源 SkillZoneTimingRules.IsPerTickKindAllowed，
            // 与 lint payload_timing_invalid、面板下拉过滤 AllowedTimingWires 同一判据）：其它 kind 拒写。
            if (string.Equals(value, SkillZoneTimingRules.PerTick, StringComparison.Ordinal)
                && (def.Payloads[index] == null || !SkillZoneTimingRules.IsPerTickKindAllowed(def.Payloads[index].Kind)))
                return false;
            // 缺键 ≠ on_cast（序列化口径）：空值写 null（缺键态），不写 "on_cast" 替代。
            def.Payloads[index].Timing = string.IsNullOrEmpty(value) ? null : value;
            return true;
        }

        private static bool TryWriteEmpower(SkillDefV3 def, ForgeLayerBinding b, string value)
        {
            if (def.Empower == null)
            {
                // 簇 C：真源 = 根 empower 字典。写侧缺字典时按缺省建（与迁移器同口径），不另存第二份。
                def.Empower = new SkillDefEmpowerV3
                {
                    WindowType = SkillDefWindowType.Time,
                    WindowTime = (float)ForgeModelDefaults.TriggerWindowTime,
                    WindowCount = (int)ForgeModelDefaults.TriggerWindowCount,
                    TerrainMult = (float)ForgeModelDefaults.TriggerTerrainMult
                };
            }
            SkillDefEmpowerV3 e = def.Empower;
            if (b.Slot == ForgeV3Slot.EmpowerWindowType)
            {
                if (string.Equals(value, "time", StringComparison.Ordinal)) { e.WindowType = SkillDefWindowType.Time; return true; }
                if (string.Equals(value, "count", StringComparison.Ordinal)) { e.WindowType = SkillDefWindowType.Count; return true; }
                if (string.Equals(value, "either", StringComparison.Ordinal)) { e.WindowType = SkillDefWindowType.Either; return true; }
                return false;
            }
            if (b.Slot == ForgeV3Slot.EmpowerTriggerPoint)
            {
                string wire = SkillSwingTriggerRules.NormalizeTriggerPoint(value);
                if (string.Equals(wire, SkillSwingTriggerRules.TriggerPointOnHit, StringComparison.Ordinal))
                {
                    // 缺省 = 不写键（向后兼容：旧定义与新 on_hit 定义序列化逐字节一致）
                    e.TriggerPoint = "";
                    return true;
                }
                if (string.Equals(wire, SkillSwingTriggerRules.TriggerPointOnSwingEnd, StringComparison.Ordinal))
                {
                    e.TriggerPoint = SkillSwingTriggerRules.TriggerPointOnSwingEnd;
                    return true;
                }
                return false;
            }
            double number;
            if (!TryParseNumber(value, out number)) return false;
            switch (b.Key)
            {
                case "window_time": e.WindowTime = (float)number; return true;
                case "window_count": e.WindowCount = (int)number; return true;
                case "hit_radius": e.HitRadius = (float)number; return true;
                case "bounce_count": e.BounceCount = (int)number; return true;
                case "bounce_radius": e.BounceRadius = (float)number; return true;
                case "terrain_mult": e.TerrainMult = (float)number; return true;
                case "homing": e.Homing = (float)number; return true;
                default: return false;
            }
        }

        // ============================================================================================
        // 派生 / 复合 / 簇 B：读写实现（结构规则 ①②③④⑤⑥⑦⑧⑨ 的代码面）
        // ============================================================================================

        /// <summary>结构规则 ①：v3 无 def.Trigger ⇒ 触发层 kind 由 delivery + delivery_params 反推。</summary>
        public static string ResolveTriggerKind(SkillDefV3 def)
        {
            if (def == null) return "instant";
            if (def.Delivery == SkillDelivery.Empower) return "empower";
            // legacy 双轨：旧库/旧 CSV 仍写 delivery=channel_hold（无载体）
            if (def.Delivery == SkillDelivery.ChannelHold) return "channel_hold";
            // 模块组装化批 B2：引导修饰键优先于受击（两者互斥；写侧保证不会并存，直构定义按引导读）
            if (SkillChannelCarrierRules.IsChannelRow(def.Delivery, def.DeliveryParams)) return "channel_hold";
            if (def.Delivery == SkillDelivery.ReactiveWindow) return "reactive_window";
            string flag;
            if (def.DeliveryParams != null
                && def.DeliveryParams.TryGetValue(SkillReactiveRules.ReactiveWindowParamKey, out flag)
                && IsOn(flag))
            {
                return "reactive_window";
            }
            return "instant";
        }

        /// <summary>
        /// 结构规则 ①③⑦：投送载体（delivery.common.kind）由触发形态 + 载体槽联合反推：
        /// empower 的载体藏在 empower.attack_payload（launch_projectile ⇒ projectile）；channel_hold 恒 instant；
        /// dash_move 占投送槽 ⇒ 反投影成「自身位移」载体（B4 起；此前落 default 显示「无载体」，存量 17 条全错显）。
        /// </summary>
        public static string ResolveDeliveryKind(SkillDefV3 def)
        {
            if (def == null) return "instant";
            switch (def.Delivery)
            {
                case SkillDelivery.Empower:
                    {
                        SkillDefEmpowerV3 e = def.Empower;
                        if (e != null && e.AttackPayload != null && e.AttackPayload.Kind == SkillPayloadKind.LaunchProjectile)
                            return "projectile";
                        return "instant";
                    }
                case SkillDelivery.ChannelHold:
                    return "instant";
                case SkillDelivery.Projectile:
                    return "projectile";
                case SkillDelivery.PersistentZone:
                    return "persistent_zone";
                case SkillDelivery.ChainJump:
                    return "chain_jump";
                case SkillDelivery.DashMove:
                    // 模块组装化批 B4（R8 接线点 2）：位移占投送槽 ⇒ 投送卡选中态回显「自身位移」，
                    // dash 子层（effect.dash 六行）随之展开。缺这一支会落 default ⇒ 存量 17 条显示「无载体」。
                    return "dash_move";
                default:
                    // instant / 旧 wire（swing_launch/none）一律视为无载体
                    return "instant";
            }
        }

        /// <summary>结构规则 ②：dash 块是虚拟块，v3 用 delivery=dash_move + delivery_params 承载。</summary>
        public static bool HasDashBlock(SkillDefV3 def)
        {
            return def != null && def.Delivery == SkillDelivery.DashMove;
        }

        /// <summary>结构规则 ②：effect.dash.mode 由 delivery_params.speed 存在性反推（speed&gt;0 ⇒ step）。</summary>
        public static string DashModeWire(SkillDefV3 def)
        {
            if (def == null || def.DeliveryParams == null) return "step";
            string speed;
            if (!def.DeliveryParams.TryGetValue("speed", out speed)) return "instant";
            double number;
            if (!TryParseNumber(speed, out number)) return "instant";
            return number > 0 ? "step" : "instant";
        }

        private static bool TryWriteDashMode(SkillDefV3 def, string value)
        {
            if (def.DeliveryParams == null)
                def.DeliveryParams = new Dictionary<string, string>(StringComparer.Ordinal);
            if (string.Equals(value, "instant", StringComparison.Ordinal))
            {
                def.DeliveryParams.Remove("speed");
                return true;
            }
            if (string.Equals(value, "step", StringComparison.Ordinal))
            {
                if (!def.DeliveryParams.ContainsKey("speed"))
                    def.DeliveryParams["speed"] = Num(ForgeModelDefaults.DashSpeed);
                return true;
            }
            return false;
        }

        /// <summary>结构规则 ③：empower.attack_payload 单块槽（≤1；适配器 :163-168 拒 &gt;1）。</summary>
        public static bool EmpowerHoldsAttackPayload(SkillDefV3 def)
        {
            return def != null && def.Empower != null && def.Empower.AttackPayload != null;
        }

        /// <summary>
        /// 结构规则 ③：empower×projectile ⇔ launch_projectile 逆合成视图的**单块槽**判定：
        /// 五层 effect 块恒 ≤1（面板「＋效果块」置灰依据，M3）。
        /// N6 单源：值转调 <see cref="ForgeTriggerDeliveryMatrix.EmpowerMaxEffectBlocks"/>，本类不存第二份字面量。
        /// </summary>
        public static int EmpowerMaxEffectBlocks { get { return ForgeTriggerDeliveryMatrix.EmpowerMaxEffectBlocks; } }

        /// <summary>结构规则 ④/簇 A：处决窗口是否生效（enabled &amp;&amp; execute &amp;&amp; trigger=low_hp）。</summary>
        public static bool IsExecuteWindowActive(SkillDefV3 def)
        {
            SkillDefFinisherWindowV3 w = def == null ? null : def.FinisherWindow;
            return w != null && w.Enabled && w.Execute && w.Trigger == SkillFinisherTrigger.LowHp;
        }

        /// <summary>
        /// 反向投影（簇 A 首块规则，镜像 ScanExecuteDamage 首中）：window.execute=true 时首个 damage 块承载
        /// execute=1 / hp_threshold / scale(=window.multiplier)；无 damage 块 ⇒ 返回 -1（只读警告行，窗口原样不动）。
        /// </summary>
        public static int ExecuteHostPayloadIndex(SkillDefV3 def)
        {
            if (!IsExecuteWindowActive(def) || def.Payloads == null) return -1;
            for (int i = 0; i < def.Payloads.Count; i++)
            {
                if (def.Payloads[i] != null && def.Payloads[i].Kind == SkillPayloadKind.Damage) return i;
            }
            return -1;
        }

        /// <summary>簇 A：读处决三元组（execute / hp_threshold / scale）。</summary>
        public static bool TryReadExecuteTriple(SkillDefV3 def, string field, out string value)
        {
            value = null;
            if (def == null) return false;
            if (string.Equals(field, "execute", StringComparison.Ordinal))
            {
                // 读侧：窗口生效 ⇒ 1；窗口存在但 execute=false ⇒ 0（控件隐藏/只读 off）；无窗口 ⇒ 0（migrator 删空块）
                value = IsExecuteWindowActive(def) ? "1" : "0";
                return true;
            }
            if (string.Equals(field, "hp_threshold", StringComparison.Ordinal))
            {
                if (!IsExecuteWindowActive(def)) return false;
                value = Num(def.FinisherWindow.HpThreshold);
                return true;
            }
            if (string.Equals(field, "scale", StringComparison.Ordinal))
            {
                if (IsExecuteWindowActive(def))
                {
                    value = Num(def.FinisherWindow.Multiplier);
                    return true;
                }
                int index = FirstPayloadIndexOfKind(def, "damage");
                if (index < 0) return false;
                SkillDefPayloadV3 p = def.Payloads[index];
                return p.Params != null && p.Params.TryGetValue("scale", out value);
            }
            return false;
        }

        /// <summary>簇 A：写处决开关。开 ⇒ 建/启窗口（trigger=low_hp、execute=true；倍率取块 scale 或中性 1），
        /// 并把承载块 scale 钉 "1"（镜像 AdaptEffect）；若块 scale 不在 [0.5,3] 处决倍率区间 ⇒ **整次切换拒绝**
        /// （不静默丢成 1 / 不钉 "1"，<paramref name="error"/> 给红字原因，UI 回弹开关）；窗口 cost 不足即死地板
        /// <see cref="SkillFinisherRules.ExecuteMinCost"/> 时补到地板。关 ⇒ 写 window.Execute=false **且 Enabled=false**
        /// （F12 起：关掉的窗口不再留 Enabled=true 残留），其余键（trigger/hp_threshold/multiplier/cost）原样保留
        ///（D1/R2：禁删字典），块 scale 恢复自由编辑（下次写 scale 走块）。</summary>
        public static bool TryWriteExecuteToggle(SkillDefV3 def, bool on)
        {
            string ignored;
            return TryWriteExecuteToggle(def, on, out ignored);
        }

        /// <summary>带拒绝原因的 <see cref="TryWriteExecuteToggle(SkillDefV3,bool)"/> 重载（F12 2A：块倍率越界时回弹+红字）。</summary>
        public static bool TryWriteExecuteToggle(SkillDefV3 def, bool on, out string error)
        {
            error = "";
            if (def == null) return false;
            if (on)
            {
                // N5 簇 A 入口纪律：已有窗口但 trigger 不是 low_hp（staggered/either）⇒ 五层 execute 只读 off，
                // **禁把窗口重构成 low_hp**（那是保留 finisher_window 编辑器的唯一写点，这里越权 = 静默改玩家数据）。
                SkillDefFinisherWindowV3 existing = def.FinisherWindow;
                if (existing != null && existing.Trigger != SkillFinisherTrigger.LowHp) return false;
                double multiplier = SkillFinisherRules.NeutralFactor;
                double threshold = SkillFinisherRules.DefaultHpThreshold;
                if (def.FinisherWindow != null && def.FinisherWindow.Enabled && def.FinisherWindow.Execute)
                {
                    // 已是处决窗口：保持原值（幂等）
                    return true;
                }
                int index = FirstPayloadIndexOfKind(def, "damage");
                if (index >= 0)
                {
                    SkillDefPayloadV3 p = def.Payloads[index];
                    string scaleText;
                    if (p.Params != null && p.Params.TryGetValue("scale", out scaleText))
                    {
                        double parsed;
                        if (!TryParseNumber(scaleText, out parsed)
                            || parsed < SkillFinisherRules.MultiplierMin
                            || parsed > SkillFinisherRules.MultiplierMax)
                        {
                            // F12 2A：不静默丢倍率（旧行为丢成 1 并把块 scale 钉 "1"）⇒ 拒绝整次切换，回弹开关 + 红字提示。
                            error = "满档伤害倍率 " + scaleText + " 不在处决倍率区间 "
                                + SkillParamSyntax.Fmt(SkillFinisherRules.MultiplierMin) + "~"
                                + SkillParamSyntax.Fmt(SkillFinisherRules.MultiplierMax)
                                + "（处决倍率上限3）：请先把「满档伤害倍率」改到区间内再打开即死";
                            return false;
                        }
                        multiplier = parsed;
                    }
                    if (p.Params == null) p.Params = new Dictionary<string, string>(StringComparer.Ordinal);
                    p.Params["scale"] = "1";
                }
                if (def.FinisherWindow == null) def.FinisherWindow = new SkillDefFinisherWindowV3();
                def.FinisherWindow.Enabled = true;
                def.FinisherWindow.Trigger = SkillFinisherTrigger.LowHp;
                def.FinisherWindow.Execute = true;
                def.FinisherWindow.HpThreshold = (float)threshold;
                def.FinisherWindow.Multiplier = (float)multiplier;
                // F12 附带：五层打开即死补足地板 cost（默认 0 会撞 lint 红 finisher_execute_cost_low）。
                if (def.FinisherWindow.Cost < SkillFinisherRules.ExecuteMinCost)
                    def.FinisherWindow.Cost = SkillFinisherRules.ExecuteMinCost;
                return true;
            }
            SkillDefFinisherWindowV3 window = def.FinisherWindow;
            if (window == null) return true;
            // F12 ①：关开关写 Enabled=false（不再留 Enabled=true 残留）；trigger/hp_threshold/multiplier/cost 原样保留
            // （D1/R2：禁删字典 —— 禁的是删键，不是禁改值）。
            window.Execute = false;
            window.Enabled = false;
            return true;
        }

        private static bool TryWriteExecuteScale(SkillDefV3 def, string value)
        {
            double number;
            if (!TryParseNumber(value, out number)) return false;
            if (number < SkillFinisherRules.MultiplierMin || number > SkillFinisherRules.MultiplierMax) return false;
            def.FinisherWindow.Multiplier = (float)number;
            int index = FirstPayloadIndexOfKind(def, "damage");
            if (index >= 0)
            {
                SkillDefPayloadV3 p = def.Payloads[index];
                if (p.Params == null) p.Params = new Dictionary<string, string>(StringComparer.Ordinal);
                p.Params["scale"] = "1";
            }
            return true;
        }

        /// <summary>
        /// 簇 A：写处决线（只写窗口；块 hp_threshold 是出料侧剥离键，不落块）。
        /// N4 与 meta 滑杆 min=0 对齐：0 语义 = **关**（0% 处决线等于永不处决）⇒ 拨窗口 execute=false，
        /// 与运行期判据（hp/maxHp &lt; threshold）同义；&gt;0 时按 (0, 0.3] 守卫（照旧）。
        /// </summary>
        public static bool TryWriteExecuteHpThreshold(SkillDefV3 def, string value)
        {
            if (!IsExecuteWindowActive(def)) return false;
            double number;
            if (!TryParseNumber(value, out number)) return false;
            if (number <= 0) return TryWriteExecuteToggle(def, false);
            // 2026-12-10 积分片 b（I4/C3）：单体/群体差异化治理帽（分类单源 SkillFinisherGovernanceRules）。
            // 旧实现硬写 DefaultHpThreshold = 0.3（只看单体帽）⇒ 群体形态（圆/线/锥/区域/连锁/溅射/弹射）
            // 写到 0.3 会在写门被拒而这里放行 = 假声明。现两处同一帽。
            // 数值配置批 a2（spec §20 E6）：帽随 cfg（与写门/编辑器 lint/计价/运行期钳制同一个实例）——
            // 服主抬帽后编辑器的写路径必须真能写到新帽，否则「帽子抬了、控件还拒」= 假声明。
            float cap;
            if (SkillFinisherGovernanceRules.Exceeds(def, (float)number, SkillGovernanceRules.RuntimeLimits, out cap)) return false;
            def.FinisherWindow.HpThreshold = (float)number;
            return true;
        }

        /// <summary>N5：五层 execute/hp_threshold 控件是否可用（无窗口或 low_hp 窗口才可用；staggered/either 只读 off）。</summary>
        public static bool IsExecuteControlAvailable(SkillDefV3 def)
        {
            SkillDefFinisherWindowV3 w = def == null ? null : def.FinisherWindow;
            return w == null || w.Trigger == SkillFinisherTrigger.LowHp;
        }

        /// <summary>
        /// 结构规则 ⑤ + 簇 B（R1）：区域半径**显示值** = 运行期优先序 d.radius&gt;0 ? d.radius : t.radius。
        /// </summary>
        public static bool TryReadZoneRadius(SkillDefV3 def, out string value)
        {
            value = null;
            if (def == null) return false;
            double deliveryRadius;
            if (TryReadNumeric(def.DeliveryParams, "radius", out deliveryRadius) && deliveryRadius > 0)
            {
                value = Num(deliveryRadius);
                return true;
            }
            double targetRadius;
            if (TryReadNumeric(def.TargetParams, "radius", out targetRadius) && targetRadius > 0)
            {
                value = Num(targetRadius);
                return true;
            }
            return false;
        }

        /// <summary>簇 B（R1）：双键并存且异值时，zone 层要独立显示投送侧值 + 提示（禁删任何一键）。</summary>
        public static bool ZoneRadiusKeysDiverge(SkillDefV3 def)
        {
            if (def == null) return false;
            double deliveryRadius;
            double targetRadius;
            bool hasDelivery = TryReadNumeric(def.DeliveryParams, "radius", out deliveryRadius);
            bool hasTarget = TryReadNumeric(def.TargetParams, "radius", out targetRadius);
            if (!hasDelivery || !hasTarget) return false;
            return Math.Abs(deliveryRadius - targetRadius) > 1e-4;
        }

        /// <summary>
        /// 簇 B（R1）写点：delivery_params.radius 键存在 ⇒ 写它（保形 verbatim）；缺键（适配器单归宿形状）⇒
        /// 写 target_params.radius（与 target.radius 天然别名同键）。**禁删任何一键**。
        /// </summary>
        public static bool TryWriteZoneRadius(SkillDefV3 def, string value)
        {
            if (def == null) return false;
            double number;
            if (!TryParseNumber(value, out number)) return false;
            if (def.DeliveryParams != null && def.DeliveryParams.ContainsKey("radius"))
            {
                def.DeliveryParams["radius"] = Num(number);
                return true;
            }
            if (def.TargetParams == null)
                def.TargetParams = new Dictionary<string, string>(StringComparer.Ordinal);
            def.TargetParams["radius"] = Num(number);
            return true;
        }

        /// <summary>结构规则 ⑨：projectile 造型读侧（shape_kind + shape ↔ weapon_prefab/prefab）。</summary>
        public static bool TryReadProjectileShape(SkillDefV3 def, out string value)
        {
            value = null;
            if (def == null || def.DeliveryParams == null) return false;
            string weaponPrefab;
            if (def.DeliveryParams.TryGetValue(SkillVanillaWeaponCatalog.ParamKey, out weaponPrefab)
                && !string.IsNullOrEmpty(weaponPrefab))
            {
                // F11 读侧归一：存量坏卡（存成 Unity 精确名 AxeGold）也按可写形式回给 UI（显示/高亮恢复正常）；
                // **只归一显示，不改写存盘值**（存量坏卡的 lint 红照旧，由作者重选一次才落盘新值）。
                value = ForgeShapeCatalog.KindWeapon + ":" + NormalizeShapeWireForDisplay(ForgeShapeCatalog.KindWeapon, weaponPrefab);
                return true;
            }
            string prefab;
            if (def.DeliveryParams.TryGetValue(SkillVanillaProjectileCatalog.ParamKey, out prefab)
                && !string.IsNullOrEmpty(prefab))
            {
                value = ForgeShapeCatalog.KindVanilla + ":" + NormalizeShapeWireForDisplay(ForgeShapeCatalog.KindVanilla, prefab);
                return true;
            }
            return false;
        }

        /// <summary>
        /// F11 读侧归一（纯显示，不写盘）：把存量精确名/大小写混合的造型值归一成目录 wire（可写形式）；
        /// 认不出的值原样返回（不吞坏值，作者仍能看到/重选）。
        /// </summary>
        private static string NormalizeShapeWireForDisplay(string shapeKind, string stored)
        {
            if (string.IsNullOrEmpty(stored)) return stored;
            string canonical;
            if (string.Equals(shapeKind, ForgeShapeCatalog.KindWeapon, StringComparison.Ordinal))
            {
                if (SkillVanillaWeaponCatalog.TryNormalize(stored, out canonical))
                {
                    string writable = SkillVanillaWeaponCatalog.WritableOf(canonical);
                    if (!string.IsNullOrEmpty(writable)) return writable;
                }
                return stored;
            }
            if (string.Equals(shapeKind, ForgeShapeCatalog.KindVanilla, StringComparison.Ordinal))
            {
                if (SkillVanillaProjectileCatalog.TryNormalize(stored, out canonical))
                {
                    string writable = SkillVanillaProjectileCatalog.WritableOf(canonical);
                    if (!string.IsNullOrEmpty(writable)) return writable;
                }
                return stored;
            }
            return stored;
        }

        /// <summary>结构规则 ⑨：projectile 造型写侧（复合：kind + wire 成对写；清旧键后再写，键集二选一）。</summary>
        public static bool TryWriteProjectileShape(SkillDefV3 def, string shapeKind, string shapeWire)
        {
            if (def == null || string.IsNullOrEmpty(shapeKind) || string.IsNullOrEmpty(shapeWire)) return false;
            if (def.DeliveryParams == null)
                def.DeliveryParams = new Dictionary<string, string>(StringComparer.Ordinal);
            if (string.Equals(shapeKind, ForgeShapeCatalog.KindCrescent, StringComparison.Ordinal))
            {
                // 月牙是 v3 缺键缺省形态（无独立几何键）：切回月牙 = 清掉两条造型键，几何恒「月牙·横」。
                // wire 仍必须是月牙目录成员（禁把任意串当过月牙写进去）。
                if (!ShapeWireBelongsToKind(ForgeShapeCatalog.KindCrescent, shapeWire)) return false;
                def.DeliveryParams.Remove(SkillVanillaProjectileCatalog.ParamKey);
                def.DeliveryParams.Remove(SkillVanillaWeaponCatalog.ParamKey);
                return true;
            }
            if (string.Equals(shapeKind, ForgeShapeCatalog.KindWeapon, StringComparison.Ordinal))
            {
                string canonical;
                if (!SkillVanillaWeaponCatalog.TryNormalize(shapeWire, out canonical)) return false;
                // F11 造型 lint 真修：写侧必须落**可写形式**（蛇形小写 axe_gold），
                // 否则 PascalCase 精确名被语法层/lint 判红「必须全小写」；运行期 TryNormalize 仍还原精确名。
                string writable = SkillVanillaWeaponCatalog.WritableOf(canonical);
                if (string.IsNullOrEmpty(writable)) return false;
                def.DeliveryParams.Remove(SkillVanillaProjectileCatalog.ParamKey);
                def.DeliveryParams[SkillVanillaWeaponCatalog.ParamKey] = writable;
                return true;
            }
            if (string.Equals(shapeKind, ForgeShapeCatalog.KindVanilla, StringComparison.Ordinal))
            {
                string canonical;
                if (!SkillVanillaProjectileCatalog.TryNormalize(shapeWire, out canonical)) return false;
                // F11 同根因：原版投射物 5 条混合大写 prefab 同样要落全小写可写形式。
                string writable = SkillVanillaProjectileCatalog.WritableOf(canonical);
                if (string.IsNullOrEmpty(writable)) return false;
                def.DeliveryParams.Remove(SkillVanillaWeaponCatalog.ParamKey);
                def.DeliveryParams[SkillVanillaProjectileCatalog.ParamKey] = writable;
                return true;
            }
            return false;
        }

        /// <summary>结构规则 ⑨：造型读侧拆分（类别 + wire）；未设 ⇒ false。</summary>
        public static bool TryReadProjectileShapeParts(SkillDefV3 def, out string shapeKind, out string shapeWire)
        {
            shapeKind = null;
            shapeWire = null;
            string combined;
            if (!TryReadProjectileShape(def, out combined) || string.IsNullOrEmpty(combined)) return false;
            int colon = combined.IndexOf(':');
            if (colon <= 0 || colon + 1 >= combined.Length) return false;
            shapeKind = combined.Substring(0, colon);
            shapeWire = combined.Substring(colon + 1);
            return true;
        }

        /// <summary>
        /// 结构规则 ⑨ 写侧（复合成对，片 5b-2 D-2）：面板「造型类别」/「造型」两行都经这里，禁单键直写。
        /// 切类别时旧 wire 不属于新类别 ⇒ 取新类别目录首项（防写下运行期认不出的键对）；wire 非法 ⇒ false。
        /// </summary>
        public static bool TryWriteCompositeProjectileShape(SkillDefV3 def, string field, string value)
        {
            if (def == null || string.IsNullOrEmpty(value)) return false;
            string currentKind;
            string currentWire;
            TryReadProjectileShapeParts(def, out currentKind, out currentWire);
            if (string.Equals(field, "shape_kind", StringComparison.Ordinal))
            {
                if (!string.Equals(value, ForgeShapeCatalog.KindCrescent, StringComparison.Ordinal)
                    && !string.Equals(value, ForgeShapeCatalog.KindVanilla, StringComparison.Ordinal)
                    && !string.Equals(value, ForgeShapeCatalog.KindWeapon, StringComparison.Ordinal))
                {
                    return false;
                }
                string wire = currentWire;
                if (!ShapeWireBelongsToKind(value, wire))
                {
                    IReadOnlyList<ForgeShapeEntry> entries = ForgeShapeCatalog.OfKind(value);
                    if (entries.Count == 0) return false;
                    wire = entries[0].Wire;
                }
                return TryWriteProjectileShape(def, value, wire);
            }
            if (string.Equals(field, "shape", StringComparison.Ordinal))
            {
                string kind = string.IsNullOrEmpty(currentKind) ? ForgeShapeCatalog.KindCrescent : currentKind;
                return TryWriteProjectileShape(def, kind, value);
            }
            return false;
        }

        /// <summary>
        /// 造型 wire 是否属于该类别（目录单源；null/空 ⇒ false）。
        /// vanilla/weapon 走各自目录的 TryNormalize（大小写/下划线宽松，能把库里存的精确 prefab 名也认回来）；
        /// crescent 比对目录 wire（几何码，大小写不敏感）。禁手写第三份名单。
        /// </summary>
        public static bool ShapeWireBelongsToKind(string kind, string wire)
        {
            if (string.IsNullOrEmpty(kind) || string.IsNullOrEmpty(wire)) return false;
            if (string.Equals(kind, ForgeShapeCatalog.KindWeapon, StringComparison.Ordinal))
            {
                string canonical;
                return SkillVanillaWeaponCatalog.TryNormalize(wire, out canonical);
            }
            if (string.Equals(kind, ForgeShapeCatalog.KindVanilla, StringComparison.Ordinal))
            {
                string canonical;
                return SkillVanillaProjectileCatalog.TryNormalize(wire, out canonical);
            }
            IReadOnlyList<ForgeShapeEntry> entries = ForgeShapeCatalog.OfKind(kind);
            for (int i = 0; i < entries.Count; i++)
            {
                if (string.Equals(entries[i].Wire, wire, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        /// <summary>
        /// 结构规则 ① 写侧：切触发方式。instant ⇒ 离开 empower/channel_hold/legacy reactive 并**摘掉**
        /// reactive_window 标记键（否则运行期仍按受击走；切完统一走 CommitTriggerWrite 重建投送参数字典，
        /// 残留的受击/引导键一并清掉）；empower ⇒ 根 empower 字典按缺省建；channel_hold ⇒ delivery=channel_hold；
        /// reactive_window ⇒ 载体保持（empower/channel/legacy reactive ⇒ instant）+ 修饰键缺省回填。
        /// A4（2026-12-16）：各成功分支统一返回 CommitTriggerWrite（RebuildParamDictFor 重建投送参数字典）。
        /// </summary>
        public static bool TryWriteTriggerKind(SkillDefV3 def, string triggerWire)
        {
            if (def == null) return false;
            if (def.DeliveryParams == null)
                def.DeliveryParams = new Dictionary<string, string>(StringComparer.Ordinal);
            switch (triggerWire)
            {
                case "instant":
                    if (def.Delivery == SkillDelivery.Empower
                        || def.Delivery == SkillDelivery.ChannelHold
                        || def.Delivery == SkillDelivery.ReactiveWindow)
                    {
                        def.Delivery = SkillDelivery.Instant;
                    }
                    def.DeliveryParams.Remove(SkillReactiveRules.ReactiveWindowParamKey);
                    // 模块组装化批 B2：切回瞬时触发时引导修饰键必须同步摘除，否则（delivery=projectile +
                    // channel_hold=1）仍被 runner 的 IsChannel 桥当成引导（面板说瞬时、端内却在引导 = 说谎）。
                    def.DeliveryParams.Remove(SkillChannelCarrierRules.ChannelHoldParamKey);
                    return CommitTriggerWrite(def, triggerWire);
                case "empower":
                    def.DeliveryParams.Remove(SkillReactiveRules.ReactiveWindowParamKey);
                    if (def.Empower == null)
                    {
                        def.Empower = new SkillDefEmpowerV3
                        {
                            WindowType = SkillDefWindowType.Time,
                            WindowTime = (float)ForgeModelDefaults.TriggerWindowTime,
                            WindowCount = (int)ForgeModelDefaults.TriggerWindowCount,
                            TerrainMult = (float)ForgeModelDefaults.TriggerTerrainMult
                        };
                    }
                    def.Delivery = SkillDelivery.Empower;
                    return CommitTriggerWrite(def, triggerWire);
                case "channel_hold":
                    // 模块组装化批 B2：引导 = 触发层，**不再改写作者载体**（旧写法 def.Delivery=ChannelHold
                    // 就把投送槽钉死成「无载体」）。新编码：
                    //   · 已有真载体（projectile）⇒ 保留载体 + 写修饰键 channel_hold="1"；
                    //   · 其余（instant / legacy ChannelHold / 旧受击 / 赋能）⇒ legacy `channel_hold` wire（无载体引导），
                    //     与适配器「instant 载体出 legacy wire」同口径（否则会造出 instant + 修饰键的非法形）。
                    def.DeliveryParams.Remove(SkillReactiveRules.ReactiveWindowParamKey);
                    if (def.Delivery == SkillDelivery.Projectile)
                    {
                        def.DeliveryParams[SkillChannelCarrierRules.ChannelHoldParamKey] = "1";
                        if (!def.DeliveryParams.ContainsKey("duration"))
                            def.DeliveryParams["duration"] = Num(ForgeModelDefaults.TriggerDuration);
                        return CommitTriggerWrite(def, triggerWire);
                    }
                    def.DeliveryParams.Remove(SkillChannelCarrierRules.ChannelHoldParamKey);
                    def.Delivery = SkillDelivery.ChannelHold;
                    return CommitTriggerWrite(def, triggerWire);
                case "reactive_window":
                    if (def.Delivery == SkillDelivery.Empower
                        || def.Delivery == SkillDelivery.ChannelHold
                        || def.Delivery == SkillDelivery.ReactiveWindow)
                    {
                        def.Delivery = SkillDelivery.Instant;
                    }
                    // 模块组装化批 B2：受击与引导互斥（两条修饰键同时在场 = 运行期不知道该走哪条桥）
                    def.DeliveryParams.Remove(SkillChannelCarrierRules.ChannelHoldParamKey);
                    def.DeliveryParams[SkillReactiveRules.ReactiveWindowParamKey] = "1";
                    if (!def.DeliveryParams.ContainsKey(SkillReactiveRules.HitTimingParamKey))
                        def.DeliveryParams[SkillReactiveRules.HitTimingParamKey] = ForgeModelDefaults.TriggerHitTiming;
                    if (!def.DeliveryParams.ContainsKey("window"))
                        def.DeliveryParams["window"] = Num(ForgeModelDefaults.TriggerWindow);
                    if (!def.DeliveryParams.ContainsKey("charges"))
                        def.DeliveryParams["charges"] = Num(ForgeModelDefaults.TriggerCharges);
                    return CommitTriggerWrite(def, triggerWire);
                default:
                    return false;
            }
        }

        /// <summary>
        /// A4（2026-12-16）：触发方式切换后重建参数字典（与投送/瞄准主枚举切换同一套口径 <see cref="SkillForgeEditing.RebuildParamDictFor"/>）。
        /// 触发层决定投送形态的载体分支（instant / empower / channel_hold / reactive_window），切完不重建 ⇒
        /// 旧形态残留键（如引导的 duration/lock_move/interval 留在 instant 上）会把 lint/编译卡红。
        /// 受击触发（reactive_window）的修饰键组是本方法刚写入的合法负载（语法层例外判据 = IsReactiveModifierOnlySet）⇒
        /// 重建时必须保留，否则 instant 空字典口径会把它删光。
        /// </summary>
        private static bool CommitTriggerWrite(SkillDefV3 def, string triggerWire)
        {
            bool preserveReactiveModifiers = string.Equals(triggerWire, "reactive_window", StringComparison.Ordinal);
            SkillForgeEditing.RebuildParamDictFor(def, SkillForgeCardKind.Delivery,
                SkillV2Enums.ToWire(def.Delivery), preserveReactiveModifiers);
            return true;
        }

        /// <summary>参数开关读（"1"/"true" ⇒ 开；缺失/其它 ⇒ 关）。</summary>
        private static bool IsTruthyParam(Dictionary<string, string> paramsMap, string key)
        {
            if (paramsMap == null) return false;
            string raw;
            if (!paramsMap.TryGetValue(key, out raw)) return false;
            return IsOn(raw);
        }

        public static bool TryDecomposeEmpowerLaunch(SkillDefV3 def, out string error)
        {
            error = null;
            if (def == null) return false;
            if (string.Equals(ResolveTriggerKind(def), "empower", StringComparison.Ordinal) == false)
            {
                error = "只有 empower 触发才有 launch_projectile 逆分解";
                return false;
            }
            SkillDefPayloadV3 launch;
            if (!TryGetEmpowerLaunchPayload(def, out launch)) return false; // 不是 launch 载荷：本已 instant，无需分解
            if (def.Payloads != null && def.Payloads.Count > 0)
            {
                error = "empower 载体逆分解需要 payloads 为空（实际 "
                        + def.Payloads.Count.ToString(CultureInfo.InvariantCulture) + " 块）";
                return false;
            }
            var damage = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage };
            string value;
            if (launch.Params != null && launch.Params.TryGetValue("scale", out value) && !string.IsNullOrEmpty(value))
                damage.Params["scale"] = value;
            if (launch.Params != null && launch.Params.TryGetValue("type", out value) && !string.IsNullOrEmpty(value))
                damage.Params["type"] = value;
            if (def.Payloads == null) def.Payloads = new List<SkillDefPayloadV3>();
            def.Payloads.Add(damage);
            // 载体参数回写（只写 launch 词表真有的键；不删除任何现存键——D1 verbatim）。
            if (launch.Params != null)
            {
                if (def.DeliveryParams == null)
                    def.DeliveryParams = new Dictionary<string, string>(StringComparer.Ordinal);
                CopyLaunchParam(launch.Params, def.DeliveryParams, SkillLaunchParams.SpeedKey, "speed");
                CopyLaunchParam(launch.Params, def.DeliveryParams, SkillLaunchParams.RadiusKey, "hit_radius");
                CopyLaunchParam(launch.Params, def.DeliveryParams, SkillLaunchParams.PierceKey, "pierce");
            }
            def.Empower.AttackPayload = null;
            return true;
        }

        private static void CopyLaunchParam(Dictionary<string, string> launchParams, Dictionary<string, string> deliveryParams,
            string launchKey, string deliveryKey)
        {
            string value;
            if (!launchParams.TryGetValue(launchKey, out value) || string.IsNullOrEmpty(value)) return;
            if (!deliveryParams.ContainsKey(deliveryKey)) deliveryParams[deliveryKey] = value;
        }

        /// <summary>
        /// N1 逆分解：empower×projectile → 载体 instant。把 <c>empower.attack_payload</c>（launch_projectile）
        /// 拆回「一个 damage 效果块 + delivery_params 回写」：
        ///   · scale/type → 块参数（execute 生效时 scale 钉 "1"，倍率在窗口）；
        ///   · speed/radius/pierce → def.DeliveryParams 同名键（radius→hit_radius），供再切回 projectile 时经 N2 读侧读回；
        ///   · direction 是 auto 常量，不落任何键；distance 逆映射不存在（ReverseLaunch 也不写），不猜。
        /// 返回 false = 非 launch 载荷（无需分解）或逆分解与现有 blocks 冲突（防静默 no-op）。
        /// </summary>
        public static bool TryWriteDeliveryKind(SkillDefV3 def, string deliveryWire)
        {
            if (def == null) return false;
            string trigger = ResolveTriggerKind(def);
            if (string.Equals(trigger, "channel_hold", StringComparison.Ordinal))
            {
                // 模块组装化批 B2：引导不再占投送槽（触发与载体正交）⇒ 开闸允许 projectile，
                // 但 zone / chain 仍然不开（运行期/语法层/矩阵同口径的三处禁）。
                // 编码双向对齐适配器：instant 载体 ⇒ legacy channel_hold wire；projectile ⇒ 载体 + 修饰键。
                if (def.DeliveryParams == null)
                    def.DeliveryParams = new Dictionary<string, string>(StringComparer.Ordinal);
                if (string.Equals(deliveryWire, "instant", StringComparison.Ordinal))
                {
                    def.DeliveryParams.Remove(SkillChannelCarrierRules.ChannelHoldParamKey);
                    def.Delivery = SkillDelivery.ChannelHold;
                    return true;
                }
                if (string.Equals(deliveryWire, "projectile", StringComparison.Ordinal))
                {
                    def.Delivery = SkillDelivery.Projectile;
                    def.DeliveryParams[SkillChannelCarrierRules.ChannelHoldParamKey] = "1";
                    if (!def.DeliveryParams.ContainsKey("duration"))
                        def.DeliveryParams["duration"] = Num(ForgeModelDefaults.TriggerDuration);
                    return true;
                }
                return false;
            }
            if (string.Equals(trigger, "empower", StringComparison.Ordinal))
            {
                if (string.Equals(deliveryWire, "instant", StringComparison.Ordinal))
                {
                    SkillDefPayloadV3 launchPayload;
                    // 不是 launch 载荷（apply_buff 等）本来就不构成 projectile 载体 ⇒ 本已 instant，幂等成功。
                    if (!TryGetEmpowerLaunchPayload(def, out launchPayload)) return true;
                    string decomposeError;
                    return TryDecomposeEmpowerLaunch(def, out decomposeError);
                }
                if (string.Equals(deliveryWire, "projectile", StringComparison.Ordinal))
                {
                    SkillDefPayloadV3 existing;
                    if (TryGetEmpowerLaunchPayload(def, out existing)) return true; // 幂等
                    string composeError;
                    return TryComposeEmpowerLaunch(def, out composeError);
                }
                return false;
            }
            SkillDelivery delivery;
            if (!TryParseActiveDeliveryWire(deliveryWire, out delivery)) return false;
            def.Delivery = delivery;
            return true;
        }

        /// <summary>
        /// 结构规则 ③ 逆合成：empower×projectile。要求恰一个 damage 块 ⇒ 转 launch_projectile（scale/type 抄块，
        /// 缺省省键口径照 ReverseLaunch），块移除（单块槽）。
        /// </summary>
        /// <summary>
        /// 结构规则 ③ 逆合成：empower×projectile。要求恰一个 damage 块 ⇒ 转 launch_projectile（scale/type 抄块，
        /// 缺省省键口径照 ReverseLaunch），块移除（单块槽）。
        /// </summary>
        public static bool TryComposeEmpowerLaunch(SkillDefV3 def, out string error)
        {
            error = null;
            if (def == null) return false;
            if (ResolveTriggerKind(def) != "empower")
            {
                error = "只有 empower 触发才能把载体合成 launch_projectile";
                return false;
            }
            if (def.Payloads == null || def.Payloads.Count != 1 || def.Payloads[0].Kind != SkillPayloadKind.Damage)
            {
                error = "empower×projectile 必须恰有一个伤害块（实际 "
                        + (def.Payloads == null ? 0 : def.Payloads.Count).ToString(CultureInfo.InvariantCulture) + " 个）";
                return false;
            }
            SkillDefPayloadV3 damage = def.Payloads[0];
            if (def.Empower == null)
            {
                error = "empower 字典缺失";
                return false;
            }
            var launch = new SkillDefPayloadV3 { Kind = SkillPayloadKind.LaunchProjectile };
            launch.Params["direction"] = SkillLaunchParams.DirectionAuto;
            // N3 execute 中性化防御钉值（镜像 ReverseLaunch）：处决块倍率由 finisher_window.multiplier 承载，
            // launch 的 scale 必须钉 "1"，否则阈值下普通命中再吃一次原倍率 = 处决倍率双计。
            string type;
            if (IsTruthyParam(damage.Params, "execute"))
            {
                launch.Params["scale"] = "1";
            }
            else
            {
                string rawScale;
                if (damage.Params != null && damage.Params.TryGetValue("scale", out rawScale) && !string.IsNullOrEmpty(rawScale))
                    launch.Params["scale"] = rawScale;
            }
            if (damage.Params != null && damage.Params.TryGetValue("type", out type) && !string.IsNullOrEmpty(type))
                launch.Params["type"] = type;
            def.Empower.AttackPayload = launch;
            def.Delivery = SkillDelivery.Empower;
            def.Payloads.Clear();
            return true;
        }

        /// <summary>仅 5 个「可编辑主动」载体 wire（B4 恢复 dash_move；legacy wire 不在此表，写入一律 false）。</summary>
        private static bool TryParseActiveDeliveryWire(string wire, out SkillDelivery delivery)
        {
            delivery = SkillDelivery.Instant;
            if (string.Equals(wire, "instant", StringComparison.Ordinal)) { delivery = SkillDelivery.Instant; return true; }
            if (string.Equals(wire, "projectile", StringComparison.Ordinal)) { delivery = SkillDelivery.Projectile; return true; }
            if (string.Equals(wire, "persistent_zone", StringComparison.Ordinal)) { delivery = SkillDelivery.PersistentZone; return true; }
            if (string.Equals(wire, "chain_jump", StringComparison.Ordinal)) { delivery = SkillDelivery.ChainJump; return true; }
            // 模块组装化批 B4（R8 接线点 1）：自身位移是合法可编辑载体。缺这一支 ⇒ 下拉里有「自身位移」、
            // 点了却写不进（return false ⇒ 面板弹「当前组合下不可写」）——正是 C1 说的「只改 meta enum 仍写不进」。
            if (string.Equals(wire, "dash_move", StringComparison.Ordinal)) { delivery = SkillDelivery.DashMove; return true; }
            return false;
        }

        // ============================================================================================
        // 小工具
        // ============================================================================================

        /// <summary>层名 → payload kind wire（"effect.damage" ⇒ "damage"；"effect.ally_damage_share" ⇒ 同名）。</summary>
        public static string KindWireOfLayer(string layer)
        {
            if (string.IsNullOrEmpty(layer)) return null;
            const string prefix = "effect.";
            if (!layer.StartsWith(prefix, StringComparison.Ordinal)) return null;
            return layer.Substring(prefix.Length);
        }

        /// <summary>首个匹配 kind 的块下标（kind 为 null ⇒ 首块；无 ⇒ -1）。</summary>
        public static int FirstPayloadIndexOfKind(SkillDefV3 def, string kindWire)
        {
            if (def == null || def.Payloads == null) return -1;
            for (int i = 0; i < def.Payloads.Count; i++)
            {
                SkillDefPayloadV3 p = def.Payloads[i];
                if (p == null) continue;
                if (kindWire == null) return i;
                if (string.Equals(SkillV2Enums.ToWire(p.Kind), kindWire, StringComparison.Ordinal)) return i;
            }
            return -1;
        }

        /// <summary>
        /// 选中块下标解析（片 5b-2）：<paramref name="payloadIndex"/> ∈ [0, Count) ⇒ 直接用它；
        /// 否则回退「按 kind 找首块」（<paramref name="kindWire"/> = null ⇒ 首块）。这种回退只服务无下标的旧调用点。
        /// </summary>
        public static int ResolvePayloadIndex(SkillDefV3 def, int payloadIndex, string kindWire)
        {
            if (def == null || def.Payloads == null || def.Payloads.Count == 0) return -1;
            if (payloadIndex >= 0 && payloadIndex < def.Payloads.Count) return payloadIndex;
            return FirstPayloadIndexOfKind(def, kindWire);
        }

        /// <summary>块 kind wire → 五层效果子层层名（"damage" ⇒ "effect.damage"；未知原样拼）。</summary>
        public static string LayerOfPayloadKind(string kindWire)
        {
            return string.IsNullOrEmpty(kindWire) ? null : "effect." + kindWire;
        }

        /// <summary>
        /// 块 kind 是否「开放（有完整五层投影）」。单源 = 反向投影表<br/>
        /// （<see cref="ReverseProjections"/> 的 payload_kind 行）；查不到 ⇒ false（未知 kind 一律按只读处理，不猜）。
        /// </summary>
        public static bool IsOpenPayloadKind(string kindWire)
        {
            ForgeReverseProjection row = ProjectionOf("payload_kind", kindWire);
            return row != null && row.HasProjection;
        }

        /// <summary>
        /// 特殊机制块（非开放 kind）的只读摘要文本：kind wire + 参数 k=v（按字典序）。
        /// 面板只读行用它（D1 铁律：禁删禁改 kind，技能其他部分可编辑）。越界返回 null。
        /// </summary>
        public static string PayloadBlockSummary(SkillDefV3 def, int index)
        {
            if (def == null || def.Payloads == null || index < 0 || index >= def.Payloads.Count) return null;
            SkillDefPayloadV3 p = def.Payloads[index];
            if (p == null) return null;
            var sb = new System.Text.StringBuilder();
            sb.Append("kind=").Append(SkillV2Enums.ToWire(p.Kind));
            if (p.Params != null && p.Params.Count > 0)
            {
                var keys = new List<string>(p.Params.Keys);
                keys.Sort(StringComparer.Ordinal);
                for (int i = 0; i < keys.Count; i++)
                {
                    sb.Append('、').Append(keys[i]).Append('=').Append(p.Params[keys[i]] ?? "");
                }
            }
            if (!string.IsNullOrEmpty(p.Timing)) sb.Append('、').Append("timing=").Append(p.Timing);
            return sb.ToString();
        }

        /// <summary>该块可编辑的 meta 参数键集（写侧 verbatim 规则的反面）：extra 键 = params 里不属于对应效果层的键。</summary>
        public static List<string> PayloadExtraKeys(SkillDefV3 def, int index)
        {
            var extra = new List<string>();
            if (def == null || def.Payloads == null || index < 0 || index >= def.Payloads.Count) return extra;
            SkillDefPayloadV3 p = def.Payloads[index];
            if (p == null || p.Params == null) return extra;
            string layer = LayerOfPayloadKind(SkillV2Enums.ToWire(p.Kind));
            foreach (KeyValuePair<string, string> kv in p.Params)
            {
                bool owned = false;
                IReadOnlyList<ForgeLayerBinding> bindings = Bindings;
                for (int i = 0; i < bindings.Count; i++)
                {
                    ForgeLayerBinding b = bindings[i];
                    if (b.Slot != ForgeV3Slot.PayloadParam) continue;
                    if (!string.Equals(b.Layer, layer, StringComparison.Ordinal)) continue;
                    if (!string.Equals(b.Key, kv.Key, StringComparison.Ordinal)) continue;
                    owned = true;
                    break;
                }
                if (!owned) extra.Add(kv.Key);
            }
            extra.Sort(StringComparer.Ordinal);
            return extra;
        }

        private static bool TryReadNumeric(Dictionary<string, string> dict, string key, out double value)
        {
            value = 0;
            if (dict == null) return false;
            string text;
            if (!dict.TryGetValue(key, out text)) return false;
            return TryParseNumber(text, out value);
        }

        internal static bool TryParseNumber(string text, out double value)
        {
            value = 0;
            if (string.IsNullOrEmpty(text)) return false;
            return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        }

        private static bool IsOn(string value)
        {
            return string.Equals(value, "1", StringComparison.Ordinal)
                   || string.Equals(value, "true", StringComparison.Ordinal);
        }

        internal static string Num(double value)
        {
            // float → double 转换会带出 0.30000001192092896 这类噪声；四舍六位内保留业务语义精度。
            return ForgeJsonValue.FormatNumber(Math.Round(value, 6));
        }

        // ============================================================================================
        // 表体
        // ============================================================================================

        private static readonly ForgeLayerBinding[] s_bindings = BuildBindings();
        private static readonly ForgeStructRule[] s_structRules = BuildStructRules();
        private static readonly ForgeReverseProjection[] s_reverse = BuildReverseProjections();
        private static readonly ForgeSingleWriteCluster[] s_clusters = BuildClusters();
        private static readonly ForgeVerbatimKey[] s_verbatim = BuildVerbatimKeys();

        private static ForgeLayerBinding[] BuildBindings()
        {
            var list = new List<ForgeLayerBinding>(129);
            const string C = ForgeFieldMetaTable.LayerCommon;
            const string T = ForgeFieldMetaTable.LayerTarget;
            const string G = ForgeFieldMetaTable.LayerTrigger;
            const string DC = ForgeFieldMetaTable.LayerDeliveryCommon;
            const string DP = ForgeFieldMetaTable.LayerDeliveryProjectile;
            const string DZ = ForgeFieldMetaTable.LayerDeliveryZone;
            const string DCH = ForgeFieldMetaTable.LayerDeliveryChain;
            const string EC = ForgeFieldMetaTable.LayerEffectCommon;
            const string EB = ForgeFieldMetaTable.LayerEffectApplyBuff;
            const string ED = ForgeFieldMetaTable.LayerEffectDamage;
            const string EBf = ForgeFieldMetaTable.LayerEffectApplyDebuff;
            const string EDot = ForgeFieldMetaTable.LayerEffectDot;
            const string EH = ForgeFieldMetaTable.LayerEffectHealResource;
            const string ECl = ForgeFieldMetaTable.LayerEffectCleanse;
            const string EDa = ForgeFieldMetaTable.LayerEffectDash;
            const string EA = ForgeFieldMetaTable.LayerEffectAllyDamageShare;
            const string ER = ForgeFieldMetaTable.LayerEffectDamageRedirect;
            const string ES = ForgeFieldMetaTable.LayerEffectSummon;
            const string ET = ForgeFieldMetaTable.LayerEffectTeleportTargets;
            const string P = ForgeFieldMetaTable.LayerPassive;

            // ---- common（12 + dmg_scale 主旋钮）----
            list.Add(B(C, "type", ForgeV3Slot.RootKind, "type", "根层枚举（JSON type；SkillDefV3.Kind）"));
            list.Add(B(C, "cd", ForgeV3Slot.RootNumber, "cd", "根层浮点"));
            list.Add(B(C, "cost_spirit", ForgeV3Slot.RootNumber, "cost_spirit", "根层浮点"));
            list.Add(B(C, "cost_stamina", ForgeV3Slot.RootNumber, "cost_stamina", "根层浮点"));
            list.Add(B(C, "cost_hp", ForgeV3Slot.RootNumber, "cost_hp", "根层浮点"));
            list.Add(B(C, "cost_item", ForgeV3Slot.RootCostItem, "cost_item", "根层对象 {prefab,count}；wire 文本 \"prefab|count\""));
            list.Add(B(C, "charges", ForgeV3Slot.RootNumber, "charges", "根层整数（≠ trigger.charges，见结构规则 ⑧）"));
            list.Add(B(C, "cooldown_group", ForgeV3Slot.RootString, "cooldown_group", "根层字符串"));
            list.Add(B(C, FieldDmgScale, ForgeV3Slot.RootNumber, FieldDmgScale,
                "**表外主旋钮**（H4）：全局伤害系数 → 根 dmg_scale verbatim；与 effect.damage.scale（块内倍率）严格区分"));
            // 积分片 b（I2 甲/C6）：加成项 3 行（2 wire + 1 派生）。boost_total **派生「自动」**行无 v3 落点（不准进 wire）。
            list.Add(B(C, "boost_kind", ForgeV3Slot.RootBoostKind, "boost_kind",
                "根层枚举（6 选 1；缺省 none = 不写键）；词表单源 SkillBoostRules"));
            list.Add(B(C, "boost_points", ForgeV3Slot.RootNumber, "boost_points",
                "根层数值（投入积分数 = 积分点；缺省 0 = 不写键；只能由超限额外积分支付，R2 乙）"));
            list.Add(B(C, "boost_total", ForgeV3Slot.Unmapped, "",
                "派生「自动」行：按实际投入积分数算出的强化生效量（SkillBoostRules.Describe 文案单源）；**不入定义 JSON**（C6）"));
            // 积分片 c（A3 收口）：设计年份 → 根 over_absorb_year（整数）。缺省 0 = 槽原始上限（R8）。
            // 魂技位选择**不新增键**：复用既有顶层 slot（R8），面板下拉只把 slot 的值翻成「第 N 魂技位·上限 X 年」。
            list.Add(B(C, "over_absorb_year", ForgeV3Slot.RootNumber, "over_absorb_year",
                "根层整数（缺省 0 = 不写键 = 按这一档上限；>0 = 超限年份倒额外积分，R2 乙限用于额外强化项）"));
            // ---- target（14）----
            list.Add(B(T, "kind", ForgeV3Slot.RootTargeting, "targeting",
                "根层枚举；allies_radius 写入时自动补 center=target（S1），world_terrain/none 为只读 legacy（R3）"));
            list.Add(B(T, "radius", ForgeV3Slot.TargetParam, "radius", "恒读写 target_params.radius（≠ zone.radius，见簇 B）"));
            list.Add(B(T, "range", ForgeV3Slot.TargetParam, "range", null));
            list.Add(B(T, "length", ForgeV3Slot.TargetParam, "length", null));
            list.Add(B(T, "width", ForgeV3Slot.TargetParam, "width", null));
            list.Add(B(T, "angle", ForgeV3Slot.TargetParam, "angle", null));
            list.Add(B(T, "sort_by", ForgeV3Slot.TargetParam, "sort_by", null));
            list.Add(B(T, "targeting_phase", ForgeV3Slot.TargetParam, "targeting_phase", null));
            list.Add(B(T, "over_range", ForgeV3Slot.TargetParam, "over_range", null));
            list.Add(B(T, "creature_filter", ForgeV3Slot.TargetParam, "creature_filter", null));
            list.Add(B(T, "include_players", ForgeV3Slot.TargetParam, "include_players", null));
            list.Add(B(T, "map_point", ForgeV3Slot.TargetParam, "map_point", null));
            list.Add(B(T, "center", ForgeV3Slot.TargetParam, "center",
                "「圆形·指定目标」由 S1 自动写 target；target 无准星时运行期回退 point"));
            list.Add(B(T, "line_of_sight", ForgeV3Slot.TargetParam, "line_of_sight", null));

            // ---- trigger（18）----
            list.Add(B(G, FieldTriggerKind, ForgeV3Slot.DerivedTriggerKind, "trigger.kind",
                "v3 无 def.Trigger 字段 ⇒ 派生（empower/channel_hold/reactive_window=1 修饰/instant，结构规则 ①）"));
            list.Add(B(G, "duration", ForgeV3Slot.DeliveryParam, "duration",
                "v3 channel_hold 的时长住 delivery_params.duration（非根 channel 块，迁移已删 channel）"));
            list.Add(B(G, "drain_resource", ForgeV3Slot.DerivedDrainResource, "spirit_drain_per_sec",
                "v3 只有根 spirit_drain_per_sec ⇒ 仅 spirit 可表达；hp/stamina 无载体（面板只读/禁用）"));
            list.Add(B(G, "drain_per_sec", ForgeV3Slot.RootNumber, "spirit_drain_per_sec", "根层浮点（引导扣量）"));
            list.Add(B(G, "move_policy", ForgeV3Slot.DeliveryParam, "lock_move",
                "free/locked ↔ lock_move 0/1（v3 只有 lock_move；free 才写 0）"));
            list.Add(B(G, "release_mode", ForgeV3Slot.ChannelString, "release_mode",
                "根 channel.release_mode（SkillChannelMatrix 消费；迁移删的是全缺省 channel 块）"));
            list.Add(B(G, "trigger_point", ForgeV3Slot.EmpowerTriggerPoint, SkillSwingTriggerRules.TriggerPointKey,
                "empower 字典（S5b 接活：on_hit=命中触发缺省不写键 / on_swing_end=挥砍触发 Attack.Stop）"));
            list.Add(B(G, "window_type", ForgeV3Slot.EmpowerWindowType, "window_type", "empower 字典（簇 C 别名视图）"));
            list.Add(B(G, "window_time", ForgeV3Slot.EmpowerNumber, "window_time", "empower 字典（簇 C 别名视图）"));
            list.Add(B(G, "window_count", ForgeV3Slot.EmpowerNumber, "window_count", "empower 字典（簇 C 别名视图）"));
            list.Add(B(G, "hit_radius", ForgeV3Slot.EmpowerNumber, "hit_radius", "empower 字典（簇 C 别名视图）"));
            list.Add(B(G, "bounce_count", ForgeV3Slot.EmpowerNumber, "bounce_count", "empower 字典（簇 C 别名视图）"));
            list.Add(B(G, "bounce_radius", ForgeV3Slot.EmpowerNumber, "bounce_radius", "empower 字典（簇 C 别名视图）"));
            list.Add(B(G, "terrain_mult", ForgeV3Slot.EmpowerNumber, "terrain_mult", "empower 字典（簇 C 别名视图）"));
            list.Add(B(G, "homing", ForgeV3Slot.EmpowerNumber, "homing", "empower 字典（簇 C 别名视图）"));
            list.Add(B(G, "hit_timing", ForgeV3Slot.DeliveryParam, "hit_timing",
                "delivery_params.hit_timing（B6 受击修饰键，跨载体共用）"));
            list.Add(B(G, "window", ForgeV3Slot.DeliveryParam, "window", "delivery_params.window（受击窗口必需值）"));
            list.Add(B(G, "charges", ForgeV3Slot.DeliveryParam, "charges",
                "delivery_params.charges（≠ 根 charges，见结构规则 ⑧）"));

            // ---- delivery（1 + 13 + 8 + 2 = 24）----
            list.Add(B(DC, FieldDeliveryKind, ForgeV3Slot.DerivedDeliveryKind, "delivery",
                "与触发形态联合派生（empower 载体看 attack_payload；reactive 载体看根 delivery，结构规则 ①③⑦）"));
            list.Add(B(DP, "speed", ForgeV3Slot.DeliveryParam, "speed", "v3 必需键（缺键由适配器回填 20）"));
            list.Add(B(DP, "hit_radius", ForgeV3Slot.DeliveryParam, "hit_radius",
                "v3 键名同为 hit_radius（白名单已验证）；债 D1（登记，不改逻辑）：empower×projectile 逆合成行由 "
                + "ReverseLaunch 读 v4 delivery.projectile.radius 写 launch_params.radius（SkillLaunchParams.RadiusKey），"
                + "与本行常规 projectile 行的 delivery_params.hit_radius 键名/路径不同——潜在不一致，甲案不动适配器"));
            list.Add(B(DP, "count", ForgeV3Slot.DeliveryParam, "count", null));
            list.Add(B(DP, "spawn_height", ForgeV3Slot.DeliveryParam, "spawn_height", null));
            list.Add(B(DP, "fall", ForgeV3Slot.DeliveryParam, "fall", "flag 族 0/1"));
            list.Add(B(DP, "shape_kind", ForgeV3Slot.CompositeProjectileShape, "shape_kind",
                "复合：weapon ⇒ delivery_params.weapon_prefab；vanilla ⇒ prefab（结构规则 ⑨）"));
            list.Add(B(DP, "shape", ForgeV3Slot.CompositeProjectileShape, "shape",
                "复合：值写入 weapon_prefab/prefab；写侧用 TryWriteProjectileShape 成对写（禁单键写）"));
            list.Add(B(DP, "scale", ForgeV3Slot.DeliveryParam, "weapon_scale", "v3 符号键族 weapon_scale"));
            list.Add(B(DP, "splash_radius", ForgeV3Slot.DeliveryParam, "splash_radius", null));
            list.Add(B(DP, "pierce", ForgeV3Slot.DeliveryParam, "pierce", "flag 族 0/1"));
            list.Add(B(DP, "interval", ForgeV3Slot.DeliveryParam, "interval",
                "批 C P3c：引导×投射物的齐射间隔（官方 delivery_params.interval，语法白名单已含）；"
                + "运行期消费 = DdPrimitiveChannel.InitFromPlan（缺省回 SkillChannelCarrierRules.ChannelTickDefaultSeconds），"
                + "产分消费 = SkillForgeIntegralRules.ChannelVolleyCount（批 B2 tick×弹数计价）"));
            list.Add(B(DP, "guide_orbit", ForgeV3Slot.DeliveryParam, "guide_orbit",
                "批 B3 接线：flag 族（只认 \"1\"）⇒ delivery_params.guide_orbit；纯视觉（引导期投射物绕身），"
                + "运行期消费 = DdPrimitiveChannel → SkillOrbitVisualRules，零 gameplay 影响"));
            list.Add(B(DP, "orbit_facing", ForgeV3Slot.DeliveryParam, "orbit_facing",
                "批 B3 接线：枚举族 aim/up/down/outward（词表单源 SkillChannelCarrierRules）；依赖 guide_orbit，两级条件已入 meta VisibleWhen"));
            list.Add(B(DP, "charge_release", ForgeV3Slot.DeliveryParam, "charge_release",
                "D22/F10 接线：flag 族（只认 \"1\"）⇒ delivery_params.charge_release；引导蓄力齐放"
                + "（按住只蓄不发、松手一波齐放，上限 12）；运行期消费 = DdPrimitiveChannel 蓄力分支 + SkillChargeReleaseRules"));
            list.Add(B(DZ, "radius", ForgeV3Slot.ZoneRadiusPriority, "radius",
                "簇 B/R1：显示 d.radius>0?d.radius:t.radius；写 delivery_params.radius（键存在）/target_params.radius；禁删键"));
            list.Add(B(DZ, "duration", ForgeV3Slot.DeliveryParam, "duration", "v3 必需键"));
            list.Add(B(DZ, "tick_interval", ForgeV3Slot.DeliveryParam, "tick_interval", "v3 缺键当 0 ⇒ 适配器回填 1"));
            list.Add(B(DZ, "trigger_on_enter", ForgeV3Slot.DeliveryParam, "trigger_on_enter",
                "zone/trap ↔ v3 0/1 开关（IsFlagOn 只认 \"1\"）"));
            list.Add(B(DZ, "drain_spirit_pct", ForgeV3Slot.DeliveryParam, "drain_spirit_pct", "4a-2 新增百分比扣魂键"));
            list.Add(B(DZ, "drain_hp_pct", ForgeV3Slot.DeliveryParam, "drain_hp_pct", null));
            list.Add(B(DZ, "drain_stamina_pct", ForgeV3Slot.DeliveryParam, "drain_stamina_pct", null));
            // 批 C P3b（toggle 单源）：开关技真开关行写官方同一个 delivery_params.toggle_origin（键名常量单源）。
            list.Add(B(DZ, "toggle_origin", ForgeV3Slot.DeliveryParam, SkillParamRules.ToggleOriginParamKey,
                "44 行开关技迁移行同键同值（单源，禁第二套开关）；写侧只落 \"1\" 或删键（见 TryWriteDeliveryParam）"));
            // 区域跟随恢复批（zone-follow）：持续区域第 9 行「跟随施法者」（键名单源 ZoneFollowRules.ParamKey）。
            list.Add(B(DZ, ZoneFollowRules.ParamKey, ForgeV3Slot.DeliveryParam, ZoneFollowRules.ParamKey,
                "flag 族 0/1；写侧只落 \"1\" 或删键（见 TryWriteDeliveryParam）；烟幕遮蔽域禁开（写侧拒写 + lint 红码）"));
            list.Add(B(DCH, "count", ForgeV3Slot.DeliveryParam, "count", "chain_jump 的跳数（库内 0 行）"));
            list.Add(B(DCH, "radius", ForgeV3Slot.DeliveryParam, "radius", "chain_jump 的搜索半径"));

            // ---- effect.common（2）----
            list.Add(B(EC, "kind", ForgeV3Slot.PayloadKind, "kind", "首块 kind；面板按选中块改写（5b）"));
            list.Add(B(EC, "timing", ForgeV3Slot.PayloadTiming, "timing",
                "payloads[].timing（块级，非 params）；缺键 ≠ on_cast（序列化口径）"));

            // ---- effect.apply_buff（13）----
            list.Add(B(EB, "stat", ForgeV3Slot.PayloadParam, "stat", null));
            list.Add(B(EB, "value", ForgeV3Slot.PayloadParam, "value", null));
            list.Add(B(EB, "duration", ForgeV3Slot.PayloadParam, "duration", null));
            list.Add(B(EB, "stat2", ForgeV3Slot.PayloadParam, "stat2", "元素转换须与 value2/type 成对写"));
            list.Add(B(EB, "value2", ForgeV3Slot.PayloadParam, "value2", null));
            list.Add(B(EB, "max_stacks", ForgeV3Slot.PayloadParam, "max_stacks", null));
            list.Add(B(EB, SkillParamRules.AttackChargesKey, ForgeV3Slot.PayloadParam, SkillParamRules.AttackChargesKey,
                "wire 取 SkillParamRules.AttackChargesKey 单源"));
            list.Add(B(EB, "radius", ForgeV3Slot.PayloadParam, "radius",
                "块内扩散半径（≠ D1 表外 heal/cleanse radius，见 VerbatimExtraKeys）"));
            list.Add(B(EB, "blink_distance", ForgeV3Slot.PayloadParam, "blink_distance", null));
            list.Add(B(EB, "blink_pierce", ForgeV3Slot.PayloadParam, "blink_pierce", null));
            list.Add(B(EB, DeathWardSaveRules.OnLethalHealPctKey, ForgeV3Slot.PayloadParam, DeathWardSaveRules.OnLethalHealPctKey,
                "wire 取 DeathWardSaveRules.OnLethalHealPctKey 单源"));
            list.Add(B(EB, DeathWardSaveRules.OnLethalCleanseKey, ForgeV3Slot.PayloadParam, DeathWardSaveRules.OnLethalCleanseKey,
                "wire 取 DeathWardSaveRules.OnLethalCleanseKey 单源"));
            list.Add(B(EB, DeathWardSaveRules.OnLethalCooldownKey, ForgeV3Slot.PayloadParam, DeathWardSaveRules.OnLethalCooldownKey,
                "wire 取 DeathWardSaveRules.OnLethalCooldownKey 单源"));

            // ---- effect.damage（7；簇 A 三元组走窗口）----
            list.Add(B(ED, "scale", ForgeV3Slot.PayloadParam, "scale",
                "簇 A：处决窗口生效时是 finisher_window.multiplier 的别名视图（写窗口、块 scale 钉 \"1\"）"));
            list.Add(B(ED, "execute", ForgeV3Slot.DerivedExecute, "finisher_window.execute",
                "簇 A：不是 v3 damage 参数（AdaptEffect 剥键）⇒ 读窗口 execute；写用 TryWriteExecuteToggle"));
            list.Add(B(ED, "hp_threshold", ForgeV3Slot.DerivedExecuteThreshold, "finisher_window.hp_threshold",
                "簇 A：读窗口阈值；写用 TryWriteExecuteHpThreshold（只写窗口）"));
            list.Add(B(ED, "type", ForgeV3Slot.PayloadParam, "type", null));
            list.Add(B(ED, "stagger", ForgeV3Slot.PayloadParam, "stagger", null));
            list.Add(B(ED, "knockback", ForgeV3Slot.PayloadParam, "knockback", "wire 是倍率非米"));
            list.Add(B(ED, "composition", ForgeV3Slot.PayloadParam, "composition", null));

            // ---- effect.apply_debuff（3）----
            list.Add(B(EBf, "stat", ForgeV3Slot.PayloadParam, "stat", null));
            list.Add(B(EBf, "value", ForgeV3Slot.PayloadParam, "value", null));
            list.Add(B(EBf, "duration", ForgeV3Slot.PayloadParam, "duration", null));

            // ---- effect.dot（3）----
            list.Add(B(EDot, "scale", ForgeV3Slot.PayloadParam, "scale", null));
            list.Add(B(EDot, "type", ForgeV3Slot.PayloadParam, "type", null));
            list.Add(B(EDot, "duration", ForgeV3Slot.PayloadParam, "duration", null));

            // ---- effect.heal_resource（3）----
            list.Add(B(EH, "resource", ForgeV3Slot.PayloadParam, "resource", null));
            list.Add(B(EH, "amount", ForgeV3Slot.PayloadParam, "amount", null));
            list.Add(B(EH, "ratio", ForgeV3Slot.PayloadParam, "ratio", null));

            // ---- effect.cleanse（2）----
            list.Add(B(ECl, "type", ForgeV3Slot.PayloadParam, "type", null));
            list.Add(B(ECl, "count", ForgeV3Slot.PayloadParam, "count", null));

            // ---- effect.dash（7；v3 = delivery=dash_move + delivery_params，结构规则 ②）----
            list.Add(B(EDa, "distance", ForgeV3Slot.DeliveryParam, "distance", "dash 占投送槽（dash_move）"));
            list.Add(B(EDa, "mode", ForgeV3Slot.DerivedDashMode, "speed",
                "step/instant 由 delivery_params.speed 存在性反推（instant ⇒ 无 speed 键）"));
            list.Add(B(EDa, "speed", ForgeV3Slot.DeliveryParam, "speed", null));
            list.Add(B(EDa, "distance_mode", ForgeV3Slot.DeliveryParam, "distance_mode",
                "迁移 R3 定锚：缺键写 fixed"));
            list.Add(B(EDa, "destination_mode", ForgeV3Slot.DeliveryParam, "destination_mode", null));
            list.Add(B(EDa, "return_window", ForgeV3Slot.Unmapped, "",
                "无 v3 键（delivery_params 白名单无 return_window）；运行期零载体"));
            list.Add(B(EDa, "form", ForgeV3Slot.DeliveryParam, "mode",
                "新 form ↔ 旧 delivery_params.mode（特殊形态十值词表），禁旧值直搬"));

            // ---- effect.ally_damage_share（3）----
            list.Add(B(EA, "ratio", ForgeV3Slot.PayloadParam, "ratio", null));
            list.Add(B(EA, "radius", ForgeV3Slot.PayloadParam, "radius", null));
            list.Add(B(EA, "duration", ForgeV3Slot.PayloadParam, "duration", null));

            // ---- effect.damage_redirect（5 = 3 显 + 2 Hidden）----
            list.Add(B(ER, "ratio", ForgeV3Slot.PayloadParam, "ratio", null));
            list.Add(B(ER, "count", ForgeV3Slot.PayloadParam, "count", null));
            list.Add(B(ER, "radius", ForgeV3Slot.PayloadParam, "radius", null));
            list.Add(B(ER, "self_take_pct", ForgeV3Slot.PayloadParam, "self_take_pct",
                "Hidden：= 100% − ratio 自动填值（不得用默认值覆盖存量）"));
            list.Add(B(ER, "redirect_mode", ForgeV3Slot.PayloadParam, DamageRedirectRules.RedirectModeKey,
                "Hidden：固定 to_enemies（不得覆盖存量；wire 取 DamageRedirectRules 单源）"));

            // ---- effect.summon（6）----
            list.Add(B(ES, "unit", ForgeV3Slot.PayloadParam, "unit", null));
            list.Add(B(ES, "count", ForgeV3Slot.PayloadParam, "count", null));
            list.Add(B(ES, "duration", ForgeV3Slot.PayloadParam, "duration", null));
            list.Add(B(ES, "scale", ForgeV3Slot.PayloadParam, "scale", null));
            list.Add(B(ES, "formation", ForgeV3Slot.PayloadParam, "formation", null));
            list.Add(B(ES, "radius", ForgeV3Slot.PayloadParam, "radius", null));

            // ---- effect.teleport_targets（3）----
            list.Add(B(ET, "destination_mode", ForgeV3Slot.PayloadParam, SkillDisplacementRules.DestinationModeKey,
                "wire 取 SkillDisplacementRules.DestinationModeKey 单源"));
            list.Add(B(ET, "radius", ForgeV3Slot.PayloadParam, "radius", null));
            list.Add(B(ET, "count", ForgeV3Slot.PayloadParam, "count", null));

            // ---- passive（5）----
            list.Add(B(P, "trigger", ForgeV3Slot.PassiveTrigger, "trigger",
                "根 trigger（被动生效条件；JSON trigger → SkillDefV3.PassiveTrigger）"));
            list.Add(B(P, "hp_pct", ForgeV3Slot.PassiveCondition, "hp_pct", "passive_condition.hp_pct"));
            // 2026-12-23 尘拍板：光环「也给自己」开关（缺键/1 = 含自己；0 = 不含）
            list.Add(B(P, "include_self", ForgeV3Slot.PassiveCondition, AuraPulseRules.IncludeSelfKey,
                "passive_condition.include_self（0=光环不含自己；缺省/1=含自己；键名取 AuraPulseRules.IncludeSelfKey 单源）"));
            list.Add(B(P, "effects.stat", ForgeV3Slot.PassiveEffectDynamic, "stat",
                "行键：passive_effects.<stat>（stat 与 value 成对；多行走 TryWritePassiveEffect）"));
            list.Add(B(P, "effects.value", ForgeV3Slot.PassiveEffectDynamic, "value",
                "行值：passive_effects.<stat> = value（同上）"));

            return list.ToArray();
        }

        private static ForgeLayerBinding B(string layer, string field, ForgeV3Slot slot, string key, string notes)
        {
            return new ForgeLayerBinding(layer, field, slot, key, !string.Equals(field, FieldDmgScale, StringComparison.Ordinal), notes);
        }

        private static ForgeStructRule[] BuildStructRules()
        {
            return new[]
            {
                new ForgeStructRule("①", "trigger.kind 由 delivery + delivery_params 派生",
                    "delivery=empower / channel_hold / reactive_window 为 legacy 占槽；B6 后受击 = delivery_params.reactive_window=1 修饰键",
                    "trigger.kind ∈ {instant, channel_hold, empower, reactive_window}（v3 无 def.Trigger 字段）",
                    "写侧 TryWriteTriggerKind：instant 摘 reactive_window 标记；empower 建根 empower 字典；channel_hold 写 delivery=channel_hold；reactive 补修饰键缺省"),
                new ForgeStructRule("②", "effect.dash 虚拟块 ↔ delivery=dash_move + delivery_params",
                    "delivery=dash_move + delivery_params{distance,speed,mode(特殊形态),distance_mode,destination_mode}",
                    "effect.dash 块（占 1 个投送槽；库内 17 行 = delivery=dash_move + 该块，B4 起在投送卡「自身位移」子层编辑）",
                    "写侧经 DeliveryParam 分支写 dash 键；mode(step/instant) 由 speed 存在性反推；form 写 mode（none = 删键）；dash 块不与 projectile/zone 共存"),
                new ForgeStructRule("③", "empower.attack_payload ↔ 单效果块 ≤1 / launch_projectile 逆合成",
                    "empower.attack_payload（适配器 :163-168 拒 >1 块）",
                    "效果块恒 ≤1；empower×projectile ⇔ launch_projectile 逆合成视图",
                    "写侧 TryComposeEmpowerLaunch 要求恰一 damage 块（scale/type 抄块，缺省省键照 ReverseLaunch）；EmpowerMaxEffectBlocks=1"),
                new ForgeStructRule("④", "damage.execute/hp_threshold ↔ 根 finisher_window",
                    "finisher_window{enabled,trigger,hp_threshold,multiplier,execute,cost}（BuildFinisherWindow）",
                    "effect.damage.execute（Toggle）+ hp_threshold（Slider）+ scale=处决倍率",
                    "簇 A 单写点：窗口 execute=true&&trigger=low_hp 时五层是唯一写点；scale→window.multiplier 且块 scale 钉 \"1\"；execute off 写 window.execute=false 且 Enabled=false，其余键 verbatim"),
                new ForgeStructRule("⑤", "zone.radius ↔ target_params.radius 别名（适配器形状）",
                    "适配器出料把 zone.radius 写进 target_params.radius（:283-294）；玩家自建区域技真源是 delivery_params.radius",
                    "delivery.zone.radius（单归宿）",
                    "R1 优先序：显示 d.radius>0?d.radius:t.radius；写 delivery_params.radius（键存在）/target_params.radius（缺键）；禁删键"),
                new ForgeStructRule("⑥", "channel duration/lock_move → delivery_params；drain_per_sec → 根 spirit_drain_per_sec",
                    "delivery_params{duration,lock_move} + 根 spirit_drain_per_sec（迁移已删根 channel 块）",
                    "trigger.duration / move_policy / drain_per_sec / drain_resource",
                    "写侧 DeliveryParam（lock_move 0/1 换词）与 RootNumber(spirit_drain_per_sec)；drain_resource 只 spirit 可表达"),
                new ForgeStructRule("⑦", "reactive window/charges → delivery_params（charges 缺省回填 1）",
                    "delivery_params{reactive_window=1,hit_timing,window,charges}",
                    "trigger.window / charges / hit_timing（受击层）",
                    "写侧 DeliveryParam；trigger 切到 reactive 时缺省回填 hit_timing/window/charges（B6 适配器同口径）"),
                new ForgeStructRule("⑧", "common.charges（根）vs trigger.charges（delivery_params）同 wire 不同路径",
                    "根 charges（充能层数）与 delivery_params.charges（受击次数）两处",
                    "common.charges 与 trigger.charges 两条 meta 行（中文标签区分）",
                    "写侧各走各的落点（RootNumber vs DeliveryParam），禁互串；trigger.charges 优先级只在运行期受击分支"),
                new ForgeStructRule("⑨", "反向投影 v3 → 五层视图（面板显示前提）",
                    "11 投送 wire × 15 块 kind × 9 目标 wire（R3 全枚举，逐 wire 判投影/只读 legacy）",
                    "五层视图 + 只读 legacy 行（D1 passthrough：禁删禁改 kind）",
                    "写侧只写投影面；legacy 行只读。projectile 造型复合写 TryWriteProjectileShape（weapon_prefab/prefab 成对）")
            };
        }

        private static ForgeReverseProjection[] BuildReverseProjections()
        {
            const string DimDelivery = "delivery";
            const string DimPayload = "payload_kind";
            const string DimTarget = "targeting";

            return new[]
            {
                // ---- 投送 11 wire ----
                new ForgeReverseProjection(DimDelivery, "instant", true, "trigger.instant + delivery.common.kind=instant", "常规无载体"),
                new ForgeReverseProjection(DimDelivery, "projectile", true, "delivery.projectile（13 键）", "载体投影"),
                new ForgeReverseProjection(DimDelivery, "chain_jump", true, "delivery.chain（2 键）", "统一 chain_jump 词表（禁适配器 \"chain\" 字面量）"),
                new ForgeReverseProjection(DimDelivery, "dash_move", true, "effect.dash 虚拟块（结构规则 ②）", "dash 占投送槽，投送层显示「无载体 + 位移块」"),
                new ForgeReverseProjection(DimDelivery, "persistent_zone", true, "delivery.zone（7 键）", "载体投影"),
                new ForgeReverseProjection(DimDelivery, "channel_hold", true, "trigger.channel_hold（载体恒 instant）", "触发投影"),
                new ForgeReverseProjection(DimDelivery, "reactive_window", true,
                    "trigger.reactive_window + 载体 instant（镜像 B6 迁移）",
                    "legacy 占槽形态：读侧投影，写侧一律落载体形态（不回写 legacy wire）"),
                new ForgeReverseProjection(DimDelivery, "empower", true, "trigger.empower（载体看 attack_payload）", "触发投影"),
                new ForgeReverseProjection(DimDelivery, "none", false, "",
                    "只读 legacy 行（R3 预裁）：无载体旧值，禁删禁改"),
                new ForgeReverseProjection(DimDelivery, "swing_launch", false, "",
                    "只读 legacy 行（R3 预裁）：挥砍释放 window 四键属 v3 域，五层不表达，禁删禁改"),

                // ---- 块 kind 15 ----
                new ForgeReverseProjection(DimPayload, "damage", true, "effect.damage（7 键，含簇 A 三元组）", "开放"),
                new ForgeReverseProjection(DimPayload, "dot", true, "effect.dot（3 键）", "开放"),
                new ForgeReverseProjection(DimPayload, "heal_resource", true, "effect.heal_resource（3 键）", "开放（D1：radius 额外键只读保留）"),
                new ForgeReverseProjection(DimPayload, "apply_buff", true, "effect.apply_buff（13 键）", "开放（D1：crowd_scale_pct/crowd_max_pct 额外键只读保留）"),
                new ForgeReverseProjection(DimPayload, "apply_debuff", true, "effect.apply_debuff（3 键）", "开放（D1：毒刃 mark 族额外键只读保留）"),
                new ForgeReverseProjection(DimPayload, "cleanse", true, "effect.cleanse（2 键）", "开放（D1：radius 额外键只读保留）"),
                new ForgeReverseProjection(DimPayload, "ally_damage_share", true, "effect.ally_damage_share（3 键）", "开放"),
                new ForgeReverseProjection(DimPayload, "damage_redirect", true, "effect.damage_redirect（5 键，2 Hidden）", "开放"),
                new ForgeReverseProjection(DimPayload, "summon", true, "effect.summon（6 键）", "开放"),
                new ForgeReverseProjection(DimPayload, "teleport_targets", true, "effect.teleport_targets（3 键）", "开放"),
                new ForgeReverseProjection(DimPayload, "break_terrain", false, "",
                    "只读特殊机制块行（D1 四非开放种）：kind+params 摘要，禁删禁改"),
                new ForgeReverseProjection(DimPayload, "set_cooldown_or_flag", false, "",
                    "只读特殊机制块行（D1）：世界钩子 flag 语义不进五层，禁删禁改"),
                new ForgeReverseProjection(DimPayload, "launch_projectile", false, "",
                    "只读特殊机制块行：仅 empower 内走结构规则 ③ 逆合成；裸 payloads 里只读"),
                new ForgeReverseProjection(DimPayload, "foot_platform", false, "",
                    "只读特殊机制块行（D1）：禁删禁改"),
                new ForgeReverseProjection(DimPayload, "air_jump", false, "",
                    "只读特殊机制块行（D1）：禁删禁改"),

                // ---- 目标 9 wire ----
                new ForgeReverseProjection(DimTarget, "self", true, "target.kind=self（零参数）", "开放"),
                new ForgeReverseProjection(DimTarget, "allies_radius", true,
                    "target.kind=allies_radius（圆形·指定目标；S1 自动 center=target）", "开放（语义重定义，运行期 ResolveCenter 缺省 selfAnchor）"),
                new ForgeReverseProjection(DimTarget, "enemy_front_single", true, "target.kind=enemy_front_single", "开放"),
                new ForgeReverseProjection(DimTarget, "enemy_cone", true, "target.kind=enemy_cone", "开放（库内 0 行：目标态规则）"),
                new ForgeReverseProjection(DimTarget, "enemy_circle_self", true, "target.kind=enemy_circle_self", "开放"),
                new ForgeReverseProjection(DimTarget, "enemy_circle_point", true, "target.kind=enemy_circle_point", "开放"),
                new ForgeReverseProjection(DimTarget, "enemy_line", true, "target.kind=enemy_line", "开放"),
                new ForgeReverseProjection(DimTarget, "world_terrain", false, "",
                    "只读 legacy 行（M-C 隐藏 verbatim 通道）：7 条独特技，targeting 与 target_params 均不动"),
                new ForgeReverseProjection(DimTarget, "none", false, "",
                    "只读 legacy 行：被动内部值/瞄准缺失态，五层不出下拉")
            };
        }

        private static ForgeSingleWriteCluster[] BuildClusters()
        {
            return new[]
            {
                new ForgeSingleWriteCluster("A", "execute ↔ finisher_window",
                    "根 finisher_window 字典",
                    "窗口 execute=true && trigger=low_hp 时：五层 damage 编辑器是 {execute,hp_threshold,scale} 唯一写点（scale→window.multiplier，块 scale 钉 \"1\"）",
                    "保留 finisher_window 编辑器对 enabled/trigger/hp_threshold/multiplier **只读**（cost 无五层归宿，保留可编辑）",
                    "禁「块里再存一份 execute/倍率」；execute 拨 off ⇒ 写 window.execute=false 且 Enabled=false，其余键 verbatim 禁删字典；反向投影钉首块（无 damage 块 ⇒ 只读警告行，窗口原样不动）"),
                new ForgeSingleWriteCluster("B", "zone.radius ↔ target.radius",
                    "运行期优先序 d.radius>0 ? d.radius : t.radius（DdPersistentZone.Spawn）",
                    "zone 层写点：delivery_params.radius 键存在 ⇒ 写它；缺键（适配器单归宿形状）⇒ 写 target_params.radius",
                    "target.radius 恒读恒写 target_params.radius；保留投送字典编辑器（专家面）仍可写 radius",
                    "禁删任何一键；双键并存异值 ⇒ zone 层显独立值 + 提示「区域半径由投送参数独立承载」"),
                new ForgeSingleWriteCluster("C", "empower 参数 ↔ empower 编辑器",
                    "根 empower 字典",
                    "触发层 8 键（window_type/window_time/window_count/hit_radius/bounce_count/bounce_radius/terrain_mult/homing）与保留编辑器是同一字典的两个别名视图：写同键读同值",
                    "效果块 ≤1 ↔ empower.attack_payload 唯一块槽（empower 技 payloads 数组恒空，「＋效果块」置灰）",
                    "禁各存一份；empower×projectile 的 launch_projectile 逆合成参数逆映射照 ReverseLaunch（speed/hit_radius/pierce 缺省省键）")
            };
        }

        private static ForgeVerbatimKey[] BuildVerbatimKeys()
        {
            return new[]
            {
                new ForgeVerbatimKey("apply_buff", "refresh", "存量键（meta 表外）；任何写侧不得覆盖"),
                new ForgeVerbatimKey("heal_resource", "radius", "W07_A08a：瞬时治疗球半径（A11-1b 唯一 payload radius 例外，meta 表外）"),
                new ForgeVerbatimKey("cleanse", "radius", "SHARED_CLEANSE：驱散半径（meta 表外）"),
                new ForgeVerbatimKey("apply_debuff", "mark", "W06_A03a 毒刃：标记族根键（配 max_stacks/scale）"),
                new ForgeVerbatimKey("apply_debuff", "mark_blast_flat", "退役键留口（已废弃：#23 已删 W06_A03a 存量；用户库键只读保留，写了不生效）"),
                new ForgeVerbatimKey("apply_debuff", "max_stacks", "同上（毒刃标记层数）"),
                new ForgeVerbatimKey("apply_debuff", "scale", "同上（毒刃 dot 折算倍率）"),
                new ForgeVerbatimKey("delivery_params", SkillReactiveRules.BlockStunKey, "退役键留口（已废弃：B6 后眩晕改 apply_debuff{stun}；存量只读不删）"),
                new ForgeVerbatimKey("payload", "scale_by_channel", "块级曲线容器（meta 表外，verbatim）——运行期零消费（A6 已删机制）⇒ 已废弃"),
                new ForgeVerbatimKey("payload", "condition", "块级条件容器（meta 表外，verbatim）"),
                new ForgeVerbatimKey("payload", "nested", "块级嵌套技能（meta 表外，verbatim）——运行期零消费（A6 已删机制）⇒ 已废弃")
            };
        }
    }
}
