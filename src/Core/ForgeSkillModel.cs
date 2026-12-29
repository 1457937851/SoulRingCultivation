using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // ForgeSkillModel：魂技工坊「重构后五层模型」的定义类（片 3b 规格 §1）
    //
    // 五层（与片 1 meta 的层名逐字对应，ForgeFieldMetaTable.LayerNames）：
    //   根层（common）  → ForgeFieldBag Root（身份/消耗/演出/治理/被动扩展……全部 verbatim 保留）
    //   目标层（target）  → ForgeTargetLayer（wire 沿用 `targeting` + `target_params`，规格 §2.1/§2.9）
    //   触发层（trigger） → ForgeTriggerLayer（新键 `trigger`＝对象，kind ∈ 4 值）
    //   投送层（delivery）→ ForgeDeliveryLayer（新键 `delivery`＝对象，kind ∈ 4 值 + 形态子块）
    //   效果层（effect）  → List<ForgeEffectBlock>（wire 沿用 `payloads`，块级 `timing` 为新增键）
    //   被动分支（passive）→ 无效果块，键值一律 verbatim（规格 §2.3）；ForgePassiveLayer 是只读视图。
    //
    // 枚举闭集（M6）：ForgeTargeting 7 / ForgeTrigger 4 / ForgeDelivery 4，**必须**与片 1 meta 的
    // `target.kind` / `trigger.kind` / `delivery.common.kind` 三组下拉逐字相等（测试跨表锁兜底）。
    //   ⚠ 内部保留值 `world_terrain`（7 条独特技）**不在枚举内**：走 ForgeTargetLayer.HiddenKindWire
    //     的隐藏 verbatim 通道（规格 M-C），工坊下拉不显示、模型枚举/UI 新写面只约束 7 值。
    //
    // 稀疏策略：迁移只写「变更键」与「新增键」，新增键的值 == 本文件 ForgeModelDefaults 缺省表 ⇒ 省略
    //   （省略即缺省）。保留键（Root）一律 verbatim，禁按默认表裁剪（规格 §0）。
    // ============================================================================================

    /// <summary>目标层 kind（7 值闭集，M6；wire 与现役 `targeting` 字符串逐字一致）。</summary>
    public enum ForgeTargeting
    {
        Self,
        EnemyFrontSingle,
        EnemyCone,
        EnemyCircleSelf,
        EnemyCirclePoint,
        AlliesRadius,
        EnemyLine
    }

    /// <summary>触发层 kind（4 值闭集，M6；swing_launch 已删）。</summary>
    public enum ForgeTrigger
    {
        Instant,
        ChannelHold,
        Empower,
        ReactiveWindow
    }

    /// <summary>投送层 kind（4 值闭集，M6；multi_hit/swing_launch/toggle/none 已删、dash_move 已降级）。</summary>
    public enum ForgeDelivery
    {
        Instant,
        Projectile,
        PersistentZone,
        ChainJump
    }

    /// <summary>定义种类（与现役根键 `type` 同一词表）。</summary>
    public enum ForgeSkillKind
    {
        Active,
        Passive
    }

    /// <summary>五层词表真源（wire 转换、隐藏值判定、层拥有键清单）。</summary>
    public static class ForgeModelVocabulary
    {
        /// <summary>内部保留目标值：world_terrain（7 条独特技，Q13；隐藏 verbatim 通道，不进枚举）。</summary>
        public const string HiddenTargetWorldTerrain = "world_terrain";

        /// <summary>目标 7 值（声明序 = 片 1 meta `target.kind` 下拉序）。</summary>
        public static readonly IReadOnlyList<string> TargetWires = new[]
        {
            "self",
            "enemy_front_single",
            "enemy_cone",
            "enemy_circle_self",
            "enemy_circle_point",
            "allies_radius",
            "enemy_line"
        };

        /// <summary>触发 4 值（声明序 = 片 1 meta `trigger.kind` 下拉序）。</summary>
        public static readonly IReadOnlyList<string> TriggerWires = new[]
        {
            "instant",
            "channel_hold",
            "empower",
            "reactive_window"
        };

        /// <summary>投送 4 值（声明序 = 片 1 meta `delivery.common.kind` 下拉序）。</summary>
        public static readonly IReadOnlyList<string> DeliveryWires = new[]
        {
            "instant",
            "projectile",
            "persistent_zone",
            "chain_jump"
        };

        /// <summary>active 定义里被层接管的顶层键（Root 不得再持有；迁移据此删键）。</summary>
        public static readonly IReadOnlyList<string> ActiveLayerKeys = new[]
        {
            "targeting",
            "target_params",
            "trigger",
            "delivery",
            "payloads"
        };

        public static string WireOf(ForgeTargeting value)
        {
            switch (value)
            {
                case ForgeTargeting.Self: return "self";
                case ForgeTargeting.EnemyFrontSingle: return "enemy_front_single";
                case ForgeTargeting.EnemyCone: return "enemy_cone";
                case ForgeTargeting.EnemyCircleSelf: return "enemy_circle_self";
                case ForgeTargeting.EnemyCirclePoint: return "enemy_circle_point";
                case ForgeTargeting.AlliesRadius: return "allies_radius";
                case ForgeTargeting.EnemyLine: return "enemy_line";
                default: throw new ArgumentOutOfRangeException("value", "未登记的目标 kind：" + value);
            }
        }

        public static string WireOf(ForgeTrigger value)
        {
            switch (value)
            {
                case ForgeTrigger.Instant: return "instant";
                case ForgeTrigger.ChannelHold: return "channel_hold";
                case ForgeTrigger.Empower: return "empower";
                case ForgeTrigger.ReactiveWindow: return "reactive_window";
                default: throw new ArgumentOutOfRangeException("value", "未登记的触发 kind：" + value);
            }
        }

        public static string WireOf(ForgeDelivery value)
        {
            switch (value)
            {
                case ForgeDelivery.Instant: return "instant";
                case ForgeDelivery.Projectile: return "projectile";
                case ForgeDelivery.PersistentZone: return "persistent_zone";
                case ForgeDelivery.ChainJump: return "chain_jump";
                default: throw new ArgumentOutOfRangeException("value", "未登记的投送 kind：" + value);
            }
        }

        /// <summary>目标 wire → 枚举（隐藏内部值返回 false，调用方转 HiddenKindWire 通道）。</summary>
        public static bool TryParseTargeting(string wire, out ForgeTargeting value)
        {
            value = ForgeTargeting.Self;
            for (int i = 0; i < TargetWires.Count; i++)
            {
                if (string.Equals(TargetWires[i], wire, StringComparison.Ordinal))
                {
                    value = (ForgeTargeting)i;
                    return true;
                }
            }
            return false;
        }

        public static bool TryParseTrigger(string wire, out ForgeTrigger value)
        {
            value = ForgeTrigger.Instant;
            for (int i = 0; i < TriggerWires.Count; i++)
            {
                if (string.Equals(TriggerWires[i], wire, StringComparison.Ordinal))
                {
                    value = (ForgeTrigger)i;
                    return true;
                }
            }
            return false;
        }

        public static bool TryParseDelivery(string wire, out ForgeDelivery value)
        {
            value = ForgeDelivery.Instant;
            for (int i = 0; i < DeliveryWires.Count; i++)
            {
                if (string.Equals(DeliveryWires[i], wire, StringComparison.Ordinal))
                {
                    value = (ForgeDelivery)i;
                    return true;
                }
            }
            return false;
        }

        /// <summary>是否为「内部保留目标值」（目前只有 world_terrain；Q13 冻结）。</summary>
        public static bool IsHiddenTargeting(string wire)
        {
            return string.Equals(HiddenTargetWorldTerrain, wire, StringComparison.Ordinal);
        }

        /// <summary>active 定义里是否是被层接管的顶层键。</summary>
        public static bool IsActiveLayerKey(string key)
        {
            for (int i = 0; i < ActiveLayerKeys.Count; i++)
            {
                if (string.Equals(ActiveLayerKeys[i], key, StringComparison.Ordinal)) return true;
            }
            return false;
        }
    }

    /// <summary>
    /// 新模型**新增键**的缺省表（片 1 meta 的 Default 列同一份口径；仅供迁移稀疏写入判定）。
    /// 只用于「新增键要不要写」，**不用于裁剪保留键**（保留键 verbatim，规格 §0）。
    /// </summary>
    public static class ForgeModelDefaults
    {
        // 触发层
        public const double TriggerDuration = 0;
        public const string TriggerDrainResource = "spirit";
        public const double TriggerDrainPerSec = 0;
        public const string TriggerMovePolicy = "free";
        public const string TriggerReleaseMode = "on_release";
        public const string TriggerPoint = "on_hit";
        public const string TriggerWindowType = "time";
        public const double TriggerWindowTime = 5;
        public const double TriggerWindowCount = 3;
        public const double TriggerHitRadius = 0;
        public const double TriggerBounceCount = 0;
        public const double TriggerBounceRadius = 0;
        public const double TriggerTerrainMult = 1;
        public const double TriggerHoming = 0;
        /// <summary>
        /// 受击时机缺省：**on_block**（片 5a/S2 统一口径：迁移器 :1050 / 适配器 / 4 条内置行全 on_block，
        /// meta 曾独留 on_damage ⇒ 面板默认值与数据/适配器不一致，造第二真源）。
        /// </summary>
        public const string TriggerHitTiming = "on_block";
        public const double TriggerWindow = 5;
        public const double TriggerCharges = 1;

        // 投送层 · zone
        public const double ZoneRadius = 10;
        public const double ZoneDuration = 8;
        public const double ZoneTickInterval = 1;
        public const string ZoneTriggerOnEnter = "zone";
        public const double ZoneDrainPct = 0;

        // 投送层 · projectile（形状缺省 = 月牙·横）
        public const double ProjectileSpeed = 20;
        public const double ProjectileHitRadius = 1.3;
        public const double ProjectileCount = 1;
        public const double ProjectileSpawnHeight = 0;
        public const bool ProjectileFall = false;
        public const string ProjectileShapeKind = "crescent";
        public const string ProjectileShape = "h";
        public const double ProjectileScale = 1;
        public const double ProjectileSplashRadius = 0;
        public const bool ProjectilePierce = false;
        /// <summary>批 C P3c：`spread` 撤行（零载体假控件）⇒ 缺省常量随之退役，换成引导齐射间隔。
        /// 值单源 = <see cref="SkillChannelCarrierRules.ChannelTickDefaultSeconds"/>（运行期 DdPrimitiveChannel 同一常量）。</summary>
        public const double ProjectileInterval = SkillChannelCarrierRules.ChannelTickDefaultSeconds;
        public const bool ProjectileGuideOrbit = false;
        /// <summary>D22/F10：引导蓄力齐放缺省关（未写键 = 旧行为：逐拍发弹）。</summary>
        public const bool ProjectileChargeRelease = false;
        /// <summary>环绕朝向缺省（单源 = <see cref="SkillChannelCarrierRules.OrbitFacingDefault"/> = `down`；
        /// 2026-12-11 监工裁决：规格 R2 §5「环绕朝下 → 齐射前向」与旧万剑归宗视觉同口径，旧 `aim` 缺省作废）。</summary>
        public const string ProjectileOrbitFacing = SkillChannelCarrierRules.OrbitFacingDefault;

        // 投送层 · chain
        public const double ChainCount = 3;
        public const double ChainRadius = 8;

        // 效果层 · dash 块
        public const double DashDistance = 6;
        public const string DashMode = "step";
        public const double DashSpeed = 20;
        public const string DashDistanceMode = "aim_point";
        public const string DashDestinationMode = "none";
        public const double DashReturnWindow = 0;
        public const string DashForm = "none";

        // 效果层 · 块级时机
        public const string EffectTiming = "on_cast";
    }

    /// <summary>
    /// 有序键值袋：verbatim 保留一组键的**原始 JSON 值**（不解析成强类型、不改 token 文本）。
    /// 迁移只对「变更键」做 Set / Remove，其余键原样搬运 —— 这是稀疏策略的实现载体。
    /// </summary>
    public sealed class ForgeFieldBag
    {
        private readonly List<KeyValuePair<string, ForgeJsonValue>> _items;

        public ForgeFieldBag()
        {
            _items = new List<KeyValuePair<string, ForgeJsonValue>>();
        }

        public ForgeFieldBag(List<KeyValuePair<string, ForgeJsonValue>> items)
        {
            _items = items ?? new List<KeyValuePair<string, ForgeJsonValue>>();
        }

        public int Count { get { return _items.Count; } }

        public List<KeyValuePair<string, ForgeJsonValue>> Items { get { return _items; } }

        /// <summary>从对象节点建袋（null / 非对象 ⇒ 空袋）。</summary>
        public static ForgeFieldBag FromJsonObject(ForgeJsonValue node)
        {
            var bag = new ForgeFieldBag();
            if (node == null || node.Kind != ForgeJsonValue.ValueKind.Object) return bag;
            for (int i = 0; i < node.Members.Count; i++)
            {
                bag._items.Add(new KeyValuePair<string, ForgeJsonValue>(node.Members[i].Key, node.Members[i].Value));
            }
            return bag;
        }

        public ForgeJsonValue Get(string key)
        {
            for (int i = 0; i < _items.Count; i++)
            {
                if (string.Equals(_items[i].Key, key, StringComparison.Ordinal)) return _items[i].Value;
            }
            return null;
        }

        public bool Has(string key)
        {
            return Get(key) != null;
        }

        public string StringOr(string key, string fallback)
        {
            ForgeJsonValue v = Get(key);
            if (v == null || v.Kind != ForgeJsonValue.ValueKind.String) return fallback;
            return v.Text ?? fallback;
        }

        public double NumberOr(string key, double fallback)
        {
            ForgeJsonValue v = Get(key);
            if (v == null) return fallback;
            double parsed;
            return v.TryAsNumber(out parsed) ? parsed : fallback;
        }

        public bool BoolOr(string key, bool fallback)
        {
            ForgeJsonValue v = Get(key);
            if (v == null || v.Kind != ForgeJsonValue.ValueKind.Bool) return fallback;
            return v.BoolValue;
        }

        /// <summary>写键（同键覆盖并保位，缺键追加）。</summary>
        public ForgeFieldBag Set(string key, ForgeJsonValue value)
        {
            for (int i = 0; i < _items.Count; i++)
            {
                if (string.Equals(_items[i].Key, key, StringComparison.Ordinal))
                {
                    _items[i] = new KeyValuePair<string, ForgeJsonValue>(key, value);
                    return this;
                }
            }
            _items.Add(new KeyValuePair<string, ForgeJsonValue>(key, value));
            return this;
        }

        public ForgeFieldBag SetString(string key, string value)
        {
            return Set(key, ForgeJsonValue.FromString(value));
        }

        public ForgeFieldBag SetNumber(string key, double value)
        {
            return Set(key, ForgeJsonValue.FromNumber(value));
        }

        public ForgeFieldBag SetBool(string key, bool value)
        {
            return Set(key, ForgeJsonValue.FromBool(value));
        }

        /// <summary>稀疏写数字：与缺省相等（含缺键）⇒ 不写。</summary>
        public ForgeFieldBag SetNumberIfNotDefault(string key, double value, double defaultValue)
        {
            if (value == defaultValue) return this;
            return SetNumber(key, value);
        }

        /// <summary>稀疏写字符串：与缺省相等（含缺键）⇒ 不写。</summary>
        public ForgeFieldBag SetStringIfNotDefault(string key, string value, string defaultValue)
        {
            if (string.Equals(value ?? "", defaultValue ?? "", StringComparison.Ordinal)) return this;
            return SetString(key, value);
        }

        public bool Remove(string key)
        {
            for (int i = 0; i < _items.Count; i++)
            {
                if (string.Equals(_items[i].Key, key, StringComparison.Ordinal))
                {
                    _items.RemoveAt(i);
                    return true;
                }
            }
            return false;
        }

        public ForgeFieldBag Copy()
        {
            var bag = new ForgeFieldBag();
            for (int i = 0; i < _items.Count; i++) bag._items.Add(_items[i]);
            return bag;
        }

        /// <summary>序列化为对象节点：**新建**对象一律按 Ordinal 升序落定（声明序按原样保留只对解析来的袋成立）。</summary>
        public ForgeJsonValue ToJsonObject()
        {
            var copy = new List<KeyValuePair<string, ForgeJsonValue>>(_items);
            copy.Sort((a, b) => string.CompareOrdinal(a.Key, b.Key));
            return ForgeJsonValue.NewObject(copy);
        }
    }

    /// <summary>目标层：kind（7 值枚举或隐藏内部值）+ `target_params` 原样袋。</summary>
    public sealed class ForgeTargetLayer
    {
        public ForgeTargeting Kind = ForgeTargeting.Self;

        /// <summary>内部保留 wire（目前仅 world_terrain）；非 null 时优先于 Kind（隐藏 verbatim 通道，M-C）。</summary>
        public string HiddenKindWire;

        public ForgeFieldBag Params = new ForgeFieldBag();

        /// <summary>写出的 `targeting` 值。</summary>
        public string KindWire
        {
            get { return HiddenKindWire ?? ForgeModelVocabulary.WireOf(Kind); }
        }

        public bool IsHidden
        {
            get { return HiddenKindWire != null; }
        }

        public ForgeTargetLayer Copy()
        {
            var copy = new ForgeTargetLayer();
            copy.Kind = Kind;
            copy.HiddenKindWire = HiddenKindWire;
            copy.Params = Params.Copy();
            return copy;
        }
    }

    /// <summary>触发层：kind（4 值）+ 形态参数（新键，稀疏写）。</summary>
    public sealed class ForgeTriggerLayer
    {
        public ForgeTrigger Kind = ForgeTrigger.Instant;

        public ForgeFieldBag Params = new ForgeFieldBag();

        public ForgeTriggerLayer Copy()
        {
            var copy = new ForgeTriggerLayer();
            copy.Kind = Kind;
            copy.Params = Params.Copy();
            return copy;
        }
    }

    /// <summary>投送层：kind（4 值）+ 形态子块（projectile / zone / chain，只有对应形态那一袋会被写出）。</summary>
    public sealed class ForgeDeliveryLayer
    {
        public ForgeDelivery Kind = ForgeDelivery.Instant;

        public ForgeFieldBag Projectile = new ForgeFieldBag();

        public ForgeFieldBag Zone = new ForgeFieldBag();

        public ForgeFieldBag Chain = new ForgeFieldBag();

        /// <summary>当前 kind 对应的形态袋（instant 返回 null）。</summary>
        public ForgeFieldBag ActiveParams
        {
            get
            {
                switch (Kind)
                {
                    case ForgeDelivery.Projectile: return Projectile;
                    case ForgeDelivery.PersistentZone: return Zone;
                    case ForgeDelivery.ChainJump: return Chain;
                    default: return null;
                }
            }
        }

        public ForgeDeliveryLayer Copy()
        {
            var copy = new ForgeDeliveryLayer();
            copy.Kind = Kind;
            copy.Projectile = Projectile.Copy();
            copy.Zone = Zone.Copy();
            copy.Chain = Chain.Copy();
            return copy;
        }
    }

    /// <summary>
    /// 效果块：包装一个**原样 payload 节点**（kind/params/condition/scale_by_channel/nested 全部 verbatim，
    /// 规格 §2.8 E12），只额外提供块级 `timing` 的读写（新增键；缺省 on_cast 时省略）。
    /// </summary>
    public sealed class ForgeEffectBlock
    {
        /// <summary>块节点（对象）。迁移期在克隆体上改，构建后只读使用。</summary>
        public ForgeJsonValue Node { get; private set; }

        public ForgeEffectBlock(ForgeJsonValue node)
        {
            Node = node ?? ForgeJsonValue.NewObject();
        }

        public string Kind { get { return Node.StringOr("kind", ""); } }

        /// <summary>块参数节点（缺键 ⇒ null；迁移期可 Set）。</summary>
        public ForgeJsonValue Params { get { return Node.Member("params"); } }

        /// <summary>块级时机（缺键 = 缺省 on_cast）。</summary>
        public string Timing { get { return Node.StringOr("timing", ForgeModelDefaults.EffectTiming); } }

        public ForgeEffectBlock SetTiming(string timing)
        {
            if (string.Equals(timing ?? "", ForgeModelDefaults.EffectTiming, StringComparison.Ordinal))
            {
                Node.Remove("timing");
            }
            else
            {
                Node.SetString("timing", timing);
            }
            return this;
        }

        /// <summary>
        /// 强制写键形态（片 4a-1 / A6-R）：即使值等于缺省 on_cast 也**保留 JSON 键**。
        /// 用于「未声明 timing = 每跳全量」的缺省契约为旧行为时：模型层缺省 on_cast ≠ 运行期 zone 缺省，
        /// 只有 JSON 键存在才能把 41 迁移行的非 damage/heal 块钉在施放一次（防 buff 每跳续杯 / flag 每跳重放）。
        /// </summary>
        public ForgeEffectBlock SetTimingExplicit(string timing)
        {
            Node.SetString("timing", string.IsNullOrEmpty(timing) ? ForgeModelDefaults.EffectTiming : timing);
            return this;
        }

        public ForgeEffectBlock SetParam(string key, ForgeJsonValue value)
        {
            ForgeJsonValue p = Node.Member("params");
            if (p == null || p.Kind != ForgeJsonValue.ValueKind.Object)
            {
                p = ForgeJsonValue.NewObject();
                Node.Set("params", p);
            }
            p.Set(key, value);
            return this;
        }

        public ForgeEffectBlock SetParamString(string key, string value)
        {
            return SetParam(key, ForgeJsonValue.FromString(value));
        }

        public ForgeEffectBlock SetParamNumber(string key, double value)
        {
            return SetParam(key, ForgeJsonValue.FromNumber(value));
        }

        public ForgeEffectBlock Copy()
        {
            return new ForgeEffectBlock(Node.Clone());
        }

        public static List<ForgeEffectBlock> FromJsonArray(ForgeJsonValue node)
        {
            var list = new List<ForgeEffectBlock>();
            if (node == null || node.Kind != ForgeJsonValue.ValueKind.Array) return list;
            for (int i = 0; i < node.Items.Count; i++) list.Add(new ForgeEffectBlock(node.Items[i]));
            return list;
        }

        public static ForgeJsonValue ToJsonArray(List<ForgeEffectBlock> blocks)
        {
            var items = new List<ForgeJsonValue>(blocks == null ? 0 : blocks.Count);
            if (blocks != null)
            {
                for (int i = 0; i < blocks.Count; i++) items.Add(blocks[i].Node);
            }
            return ForgeJsonValue.NewArray(items);
        }
    }

    /// <summary>
    /// 被动分支只读视图（键值一律 verbatim，规格 §2.3）：主动/被动的 `trigger` 同名字段语义不同 ——
    /// active 的 `trigger` 是新触发层对象，passive 的 `trigger` 仍是**字符串**（PassiveEngine 消费）。
    /// </summary>
    public sealed class ForgePassiveLayer
    {
        private readonly ForgeFieldBag _root;

        public ForgePassiveLayer(ForgeFieldBag root)
        {
            _root = root ?? new ForgeFieldBag();
        }

        /// <summary>生效条件 wire（none/true_body_active/out_of_combat/ally_aura/on_hit/hp_below/on_hit_taken/backstab）。</summary>
        public string TriggerWire { get { return _root.StringOr("trigger", "none"); } }

        /// <summary>被动模式（permanent/true_body_link/conditional/event/aura）：隐藏保留，PassiveEngine 消费。</summary>
        public string HiddenMode { get { return _root.StringOr("mode", "permanent"); } }

        /// <summary>作用域标签（131 条真实数据，verbatim）。</summary>
        public string ScopeTag { get { return _root.StringOr("scope_tag", ""); } }

        /// <summary>被动属性表（504 条 verbatim；键集合白名单在 PassiveDefParamRules）。</summary>
        public ForgeJsonValue EffectsNode { get { return _root.Get("passive_effects"); } }

        /// <summary>被动生效条件块（hp_pct 等在此，SkillV2Enums:3086）。</summary>
        public ForgeJsonValue ConditionNode { get { return _root.Get("passive_condition"); } }
    }

    /// <summary>
    /// 五层定义（一条技能）。迁移产出与读回都是本类；写出走 ToJson 的稀疏合并：
    /// Root（verbatim 保留键）＋ 各层拥有的键 + `def_version`。
    /// </summary>
    public sealed class ForgeSkillDefinition
    {
        /// <summary>新模型定义版本号（全库 4；片 4 才切消费面）。</summary>
        public const int TargetDefVersion = 4;

        public ForgeSkillKind Kind = ForgeSkillKind.Active;

        public int DefVersion = TargetDefVersion;

        /// <summary>根层：全部 verbatim 保留键（active 行不含 ActiveLayerKeys）。</summary>
        public ForgeFieldBag Root = new ForgeFieldBag();

        public ForgeTargetLayer Target;

        public ForgeTriggerLayer Trigger;

        public ForgeDeliveryLayer Delivery;

        public List<ForgeEffectBlock> Effects = new List<ForgeEffectBlock>();

        public ForgePassiveLayer Passive;

        public string SkillId { get { return Root.StringOr("skill_id", ""); } }

        public bool IsPassive { get { return Kind == ForgeSkillKind.Passive; } }

        /// <summary>
        /// 从**新模型**节点读回（迁移产物的校验步与幂等重放都走这里）。
        /// 旧 V3 形态（`delivery` 为字符串）会被明确拒绝 —— 旧形态只由 ForgeSkillMigrator 读取。
        /// </summary>
        public static bool TryFromJson(ForgeJsonValue node, out ForgeSkillDefinition def, out string error)
        {
            def = null;
            error = null;
            if (node == null || node.Kind != ForgeJsonValue.ValueKind.Object)
            {
                error = "定义节点不是对象";
                return false;
            }

            var result = new ForgeSkillDefinition();
            string typeWire = node.StringOr("type", "active");
            if (string.Equals(typeWire, "passive", StringComparison.Ordinal))
            {
                result.Kind = ForgeSkillKind.Passive;
            }
            else if (string.Equals(typeWire, "active", StringComparison.Ordinal))
            {
                result.Kind = ForgeSkillKind.Active;
            }
            else
            {
                error = "未定义的定义种类 `type`=" + typeWire;
                return false;
            }

            result.DefVersion = node.IntOr("def_version", 0);
            if (result.DefVersion < TargetDefVersion)
            {
                error = "定义 `" + node.StringOr("skill_id", "?") + "` 的 def_version="
                        + result.DefVersion.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + " 低于五层模型要求的 " + TargetDefVersion.ToString(System.Globalization.CultureInfo.InvariantCulture);
                return false;
            }

            // 根层：剔除层拥有键后的全部键（verbatim）
            for (int i = 0; i < node.Members.Count; i++)
            {
                string key = node.Members[i].Key;
                if (result.Kind == ForgeSkillKind.Active && ForgeModelVocabulary.IsActiveLayerKey(key)) continue;
                result.Root.Items.Add(new KeyValuePair<string, ForgeJsonValue>(key, node.Members[i].Value));
            }

            if (result.Kind == ForgeSkillKind.Passive)
            {
                result.Passive = new ForgePassiveLayer(result.Root);
                def = result;
                return true;
            }

            // ---- 目标层 ----
            var target = new ForgeTargetLayer();
            ForgeJsonValue targetingNode = node.Member("targeting");
            if (targetingNode == null || targetingNode.Kind != ForgeJsonValue.ValueKind.String)
            {
                error = "定义 `" + result.SkillId + "` 缺少 `targeting`";
                return false;
            }
            string targetWire = targetingNode.Text ?? "";
            ForgeTargeting targetKind;
            if (ForgeModelVocabulary.TryParseTargeting(targetWire, out targetKind))
            {
                target.Kind = targetKind;
            }
            else if (ForgeModelVocabulary.IsHiddenTargeting(targetWire))
            {
                target.HiddenKindWire = targetWire;
            }
            else
            {
                error = "定义 `" + result.SkillId + "` 的目标值 `" + targetWire + "` 不在 7 值闭集，也不是内部保留值";
                return false;
            }
            target.Params = ForgeFieldBag.FromJsonObject(node.Member("target_params"));
            result.Target = target;

            // ---- 触发层 ----
            ForgeJsonValue triggerNode = node.Member("trigger");
            if (triggerNode == null || triggerNode.Kind != ForgeJsonValue.ValueKind.Object)
            {
                error = "定义 `" + result.SkillId + "` 缺少 `trigger` 对象（五层模型的新触发层）";
                return false;
            }
            var trigger = new ForgeTriggerLayer();
            string triggerWire = triggerNode.StringOr("kind", "");
            ForgeTrigger triggerKind;
            if (!ForgeModelVocabulary.TryParseTrigger(triggerWire, out triggerKind))
            {
                error = "定义 `" + result.SkillId + "` 的触发值 `" + triggerWire + "` 不在 4 值闭集";
                return false;
            }
            trigger.Kind = triggerKind;
            var triggerParams = ForgeFieldBag.FromJsonObject(triggerNode);
            triggerParams.Remove("kind");
            trigger.Params = triggerParams;
            result.Trigger = trigger;

            // ---- 投送层 ----
            ForgeJsonValue deliveryNode = node.Member("delivery");
            if (deliveryNode == null || deliveryNode.Kind != ForgeJsonValue.ValueKind.Object)
            {
                error = "定义 `" + result.SkillId + "` 缺少 `delivery` 对象（五层模型的新投送层）";
                return false;
            }
            var delivery = new ForgeDeliveryLayer();
            string deliveryWire = deliveryNode.StringOr("kind", "");
            ForgeDelivery deliveryKind;
            if (!ForgeModelVocabulary.TryParseDelivery(deliveryWire, out deliveryKind))
            {
                error = "定义 `" + result.SkillId + "` 的投送值 `" + deliveryWire + "` 不在 4 值闭集";
                return false;
            }
            delivery.Kind = deliveryKind;
            delivery.Projectile = ForgeFieldBag.FromJsonObject(deliveryNode.Member("projectile"));
            delivery.Zone = ForgeFieldBag.FromJsonObject(deliveryNode.Member("zone"));
            delivery.Chain = ForgeFieldBag.FromJsonObject(deliveryNode.Member("chain"));
            result.Delivery = delivery;

            // ---- 效果层 ----
            result.Effects = ForgeEffectBlock.FromJsonArray(node.Member("payloads"));

            def = result;
            return true;
        }

        /// <summary>五层 → JSON（Root verbatim + 层键 + def_version；键序由写出统一 Ordinal 排序）。</summary>
        public ForgeJsonValue ToJson()
        {
            var root = Root.Copy();
            root.Set("def_version", ForgeJsonValue.FromNumber(DefVersion));

            if (Kind == ForgeSkillKind.Active)
            {
                root.SetString("targeting", Target.KindWire);
                root.Set("target_params", Target.Params.ToJsonObject());

                var triggerNode = ForgeJsonValue.NewObject();
                triggerNode.SetString("kind", ForgeModelVocabulary.WireOf(Trigger.Kind));
                for (int i = 0; i < Trigger.Params.Count; i++)
                {
                    triggerNode.Set(Trigger.Params.Items[i].Key, Trigger.Params.Items[i].Value);
                }
                triggerNode.SortMembers();
                root.Set("trigger", triggerNode);

                var deliveryNode = ForgeJsonValue.NewObject();
                deliveryNode.SetString("kind", ForgeModelVocabulary.WireOf(Delivery.Kind));
                ForgeFieldBag activeParams = Delivery.ActiveParams;
                if (activeParams != null && activeParams.Count > 0)
                {
                    string blockKey = Delivery.Kind == ForgeDelivery.Projectile
                        ? "projectile"
                        : (Delivery.Kind == ForgeDelivery.PersistentZone ? "zone" : "chain");
                    deliveryNode.Set(blockKey, activeParams.ToJsonObject());
                }
                deliveryNode.SortMembers();
                root.Set("delivery", deliveryNode);

                root.Set("payloads", ForgeEffectBlock.ToJsonArray(Effects));
            }

            // 根层键集有增删（trigger/delivery/payloads 换位、旧 delivery 删除），显式排成 Ordinal 升序；
            // 嵌套保留对象（empower/params 等）保持其声明序 verbatim。
            ForgeJsonValue result = root.ToJsonObject();
            result.SortMembers();
            return result;
        }

        public ForgeSkillDefinition Copy()
        {
            var copy = new ForgeSkillDefinition();
            copy.Kind = Kind;
            copy.DefVersion = DefVersion;
            copy.Root = Root.Copy();
            copy.Target = Target == null ? null : Target.Copy();
            copy.Trigger = Trigger == null ? null : Trigger.Copy();
            copy.Delivery = Delivery == null ? null : Delivery.Copy();
            copy.Effects = new List<ForgeEffectBlock>(Effects.Count);
            for (int i = 0; i < Effects.Count; i++) copy.Effects.Add(Effects[i].Copy());
            copy.Passive = Kind == ForgeSkillKind.Passive ? new ForgePassiveLayer(copy.Root) : null;
            return copy;
        }
    }
}
