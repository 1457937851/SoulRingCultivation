using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // SkillDefV3 运行时定义模型（M8 阶段1 数据骨干；纯核心层，零 Unity / BepInEx / Harmony 引用）
    // 见 .scratch/m8-custom-soul-skill-platform/spec.md §5.1 / §6 与 issues/04-skilldefv3-model-lint-templates.md
    //
    // 设计口径：
    // 1) 是基线 ActiveSkillRowV2（17 列线语法）的**超集**：V2 的 17 列逐一有对应字段（含 slot /
    //    template_ref / spirit_drain_per_sec / dmg_scale 四个未在 §5.1 八组里重述、但降型必须保留的兼容字段），
    //    保证 V2 → V3 → ActiveSkillRowV2 降型无损（降型见 SkillDefV3Downcast）。
    // 2) §5.1 八组字段全部强类型（枚举 / int / float / bool / string / 嵌套对象 / 数组）。
    // 3) 规范化 JSON 序列化与逐定义 SHA256 见 SkillDefV3Json / SkillDefV3Hash（另文件）。
    // 4) 每字段控件元数据（G13：type/default/range/control_kind）见 SkillDefFieldMetaTable。
    // ============================================================================================

    /// <summary>定义类别：主动 / 被动（JSON 键 `type`，取值 `active`/`passive`）。</summary>
    public enum SkillDefKind
    {
        Active,
        Passive
    }

    /// <summary>获取方式（JSON 键 `acquire_mode`）。</summary>
    public enum SkillDefAcquireMode
    {
        Random,
        Fixed,
        Manual
    }

    /// <summary>曲线类型（JSON 键 `kind`：linear/exponential/step；scaleByChannel 与 drain 共用）。</summary>
    public enum SkillDefCurveKind
    {
        Linear,
        Exponential,
        Step
    }

    /// <summary>G13 控件元数据：字段取值类型。</summary>
    public enum SkillDefValueType
    {
        String,
        Bool,
        Int,
        Float,
        Enum,
        Object,
        Array
    }

    /// <summary>G13 控件元数据：UI 控件种类。</summary>
    public enum SkillDefControlKind
    {
        Text,
        Toggle,
        Select,
        Slider,
        Number,
        Color,
        /// <summary>嵌套编辑器分组（对象 / 数组，参数面板按子字段展开）。</summary>
        Group
    }

    // ============================================================================================
    // M8-04c 语义扩展字段的枚举（schema 侧；消费端归 05-15 单）
    // ============================================================================================


    /// <summary>G29 赋能窗口类型（JSON 键 `window_type`：时间 / 次数 / 先到期）。</summary>
    public enum SkillDefWindowType
    {
        Time,
        Count,
        Either
    }

    /// <summary>G29 赋能重复施放语义（JSON 键 `repeat`：刷新 / 延长 / 忽略）。</summary>
    public enum SkillDefRepeatMode
    {
        Refresh,
        Extend,
        Ignore
    }

    /// <summary>G30 攻击事件触发源武器过滤（JSON 键 `weapon_filter`：仅弓 / 仅近战 / 全部）。</summary>
    public enum SkillDefWeaponFilter
    {
        Any,
        BowOnly,
        MeleeOnly
    }

    /// <summary>G39/G46 条件系统判定类别（JSON 键 `kind`）。</summary>
    public enum SkillDefConditionKind
    {
        /// <summary>需目标/自身带指定 SE（params: name）。</summary>
        StatusEffect,
        /// <summary>血量门（params: op=lt/gt, pct）。</summary>
        HpThreshold,
        /// <summary>姿态门（params: value=none/true_body）。</summary>
        Stance,
        /// <summary>环境门（G46；params: time_of_day/weather/biome/indoor_outdoor）。</summary>
        Environment,
        /// <summary>
        /// 目标状态条件（P2 波 · P2-5；params: name / min）：**只用于效果块**（<c>payloads[].condition</c>），
        /// 判据是「本次命中的这个目标」身上有没有指定减益（默认 <c>name=slow</c> = 已减速 → 该块生效）。
        /// 与 <see cref="StatusEffect"/> 的差别是**判据对象**：那条判施法者自己身上的 SE（施放前置门），
        /// 本条判目标身上、且只认 <see cref="SkillDebuffVocabulary.Names"/> 里的减益词表。
        /// 换包边界：新值域值 ⇒ 旧端 `TryEnumFrom` 失败 ⇒ 含本值的定义在旧端**整条拒收**（硬边界，p2-wave-spec §4.4）。
        /// </summary>
        TargetDebuff
    }



    // ============================================================================================
    // 子结构
    // ============================================================================================

    /// <summary>曲线参数（类型 + 参数 + 封顶；spec §6.6/§6.7）。rate=线性斜率/指数底/阶梯步长；cap=0 无封顶。</summary>
    public sealed class SkillDefCurveV3
    {
        public SkillDefCurveKind Kind = SkillDefCurveKind.Linear;
        public float Rate = 0f;
        public float Cap = 0f;
    }

    /// <summary>组合组的单个效果负载：负载种类 + 内联参数（与 V2 `payloads` 列一项同口径）。</summary>
    public sealed class SkillDefPayloadV3
    {
        public SkillPayloadKind Kind;
        public Dictionary<string, string> Params = new Dictionary<string, string>(StringComparer.Ordinal);
        /// <summary>效果块级"引导时长提高伤害"曲线（spec §6.5/§6.7：挂效果块不挂技能；消费归 10 单）。</summary>
        public SkillDefCurveV3 ScaleByChannel = new SkillDefCurveV3();
        /// <summary>G17 嵌套子技能引用（引用另一技能定义 id 嵌套触发；消费端校验归 07/10，schema 预留）。</summary>
        public SkillDefNestedSkillV3 Nested = null;
        /// <summary>G39 块级条件（区别于技能级 Gate；单条纯判定，消费归 06 单）。</summary>
        public SkillDefConditionV3 Condition = null;
        /// <summary>
        /// 片 4a-2（A2 解析承载 / B-new-1）：块级**触发时机**原文（`on_cast` / `per_tick` / `on_end`）。
        /// <para>
        /// **缺键态载体**：`null` = JSON 里根本没有 `timing` 键 —— 与显式 `on_cast` **不同语义**：
        /// 缺键 = 运行期旧行为「未声明 timing = 每跳全量」（4c-1 缺省契约），显式 `on_cast` = 施放时结算一次。
        /// 模型层 <c>ForgeEffectBlock.Timing</c> 缺省 `on_cast` 只服务工坊显示/写侧，**不得填进本字段的缺键**
        /// （否则 A8 要保的 6 行 7 块旧行为会静默变成「施放一次」）。读侧必须区分键存在与否。
        /// </para>
        /// <para>本字段不经 `params` 注入（不走 SkillParamMap），避免与同名业务参数撞键。</para>
        /// </summary>
        public string Timing = null;
    }

    /// <summary>时序组的一项相位挂载：效果块挂相位 + delay / tick_interval（spec §6.5）。</summary>
    public sealed class SkillDefPhaseHookV3
    {
        public string Phase = "";
        public float Delay = 0f;
        public float TickInterval = 0f;
    }

    /// <summary>消耗冷却组的物品消耗：prefab + 数量（spec §6.6）。</summary>
    public sealed class SkillDefCostItemV3
    {
        public string Prefab = "";
        public int Count = 0;
    }

    /// <summary>引导组的完整矩阵骨架（spec §6.7；打断源矩阵消费端归 10 单）。</summary>
    public sealed class SkillDefChannelV3
    {
        public float Duration = 0f;
        public float Min = 0f;
        public string MovePolicy = "locked";
        /// <summary>movePolicy=slow 档的移速倍率（0 = 未设置，沿用默认慢速；消费归 10 单）。</summary>
        public float MoveSlowMult = 0f;
        public string TurnPolicy = "none";
        /// <summary>
        /// 释放时机（消费端 M8-10）：`on_release` 松手/到期先到者结算终段（= 旧行为，故为缺省）；
        /// `on_complete` 撑满 duration 才结算终段（提前松手结束但不发终段）；`either` 与 `on_release` 同口径（兼容写法）。
        /// 口径单源：<see cref="SkillChannelMatrixRules.ResolveSettle"/> + docs/参数契约.md「引导矩阵」。
        /// </summary>
        public string ReleaseMode = "on_release";
        public bool ReleaseOnInterrupt = false;
        /// <summary>引导期持续消耗曲线（spec §6.7：标量→曲线类型+参数；消费归 10 单）。</summary>
        public SkillDefCurveV3 Drain = new SkillDefCurveV3();
    }


    // ============================================================================================
    // M8-04c 语义扩展子结构（schema 侧；消费端归 05-15 单）
    // ============================================================================================

    /// <summary>G17 嵌套子技能引用（payload 可引用另一技能定义 id 嵌套触发）。</summary>
    public sealed class SkillDefNestedSkillV3
    {
        public string SkillId = "";
        /// <summary>递归深度上限（schema 允许 ≤2；越界由 lint 拒绝）。</summary>
        public int MaxDepth = 2;
        /// <summary>禁环标记（true = 引用链禁止回到本定义；环校验消费归 07/10）。</summary>
        public bool DisallowCycles = true;
        /// <summary>G17 性能预算分值（嵌套子技能计入派生预算 G28；消费归 07/10 单）。</summary>
        public float PerfBudget = 0f;
    }


    /// <summary>G29 赋能状态机：投送成员 empower + 窗口字段（时间 T / 次数 N / 先到期）+ 重施语义。</summary>
    public sealed class SkillDefEmpowerV3
    {
        public SkillDefWindowType WindowType = SkillDefWindowType.Either;
        /// <summary>窗口时间 T（秒；0 = 不限）。</summary>
        public float WindowTime = 0f;
        /// <summary>窗口次数 N（0 = 不限）。</summary>
        public int WindowCount = 0;
        /// <summary>重复施放语义（刷新 / 延长 / 忽略；D15 默认=刷新）。</summary>
        public SkillDefRepeatMode Repeat = SkillDefRepeatMode.Refresh;
        /// <summary>窗口内每次合格攻击携带的效果负载（复用 payload 结构；消费归 10 单）。</summary>
        public SkillDefPayloadV3 AttackPayload = null;
        /// <summary>
        /// 载荷命中半径（米；0 = 未声明 = 逐位旧行为，载荷只打进被命中的那个目标）。
        /// &gt; 0 时命中钩子以命中点为球心补选敌对目标：目标集合 = **原目标 ∪ 球查敌对**（并集去重、原目标优先）。
        /// 值域 [0, <see cref="SkillEmpowerRules.HitRadiusMax"/>]：求值层对 NaN/±Inf/负值消毒为 0、超上限钳制（**不置脏**）。
        /// 本键是换包边界（V3 定义新增键）；只在 empower 块里被消费，其它投送形态写了不生效（lint 黄）。
        /// </summary>
        public float HitRadius = 0f;
        /// <summary>
        /// 弹射名数（0 = 未声明 = 不弹射 = 逐位旧行为；生效区间 1..<see cref="SkillBounceRules.BounceCountMax"/>）。
        /// &gt; 0 且 <see cref="BounceRadius"/> &gt; 0 时，命中钩子在结算完「原目标（∪ 命中半径并集）」之后，
        /// 再取命中点周围**最近 N 名**敌对目标逐名结算同一份 `attack_payload`。
        /// 全链在本地结算：**零新 RPC / 零新 ZDO 键**（与 `hit_radius` 同一条）。
        /// 值域 [0, <see cref="SkillBounceRules.BounceCountMax"/>]：求值层对负值消毒为 0、超上限钳制（**不置脏**）；
        /// 超界进 lint 红 `range_violation`。0 是「未声明」哨兵而不是「钳到下限」——旧定义没有这个键。
        /// 本键是换包边界（V3 定义新增键）；只在 empower 块里被消费，其它投送形态写了不生效（lint 黄）。
        /// </summary>
        public int BounceCount = 0;
        /// <summary>
        /// 弹射半径（米；0 = 未声明 = 不弹射 = 逐位旧行为；生效区间 1..<see cref="SkillBounceRules.BounceRadiusMax"/>）。
        /// 语义 = 「链跳范围」：只筛**距命中点的水平距离**（复用 `SkillTargetProvider.QuerySphereCharacters` 的既有口径，
        /// 不引入第二套 3D 距离）；筛选后按距离升序取最近 <see cref="BounceCount"/> 名。
        /// 值域 [0, <see cref="SkillBounceRules.BounceRadiusMax"/>]：求值层对 NaN/±Inf/负值消毒为 0、超上限钳制（**不置脏**）。
        /// </summary>
        public float BounceRadius = 0f;
        /// <summary>
        /// 矿/石特攻倍率（B 波 B1，尘 2026-12-07 拍板 #1；1 = 未声明 = 逐位旧行为）。
        /// 窗口内**镐击**命中 `MineRock5`（矿脉）/ `MineRock`（单体石）时，整份伤害（含 pickaxe 分量）乘本值；砍树 / 原木 / 可破坏物 / 怪物一律 ×1。
        /// 值域 [<see cref="TerrainBonusRules.MinTerrainMult"/>, <see cref="TerrainBonusRules.MaxTerrainMult"/>]：
        /// 求值层对 NaN/±Inf/≤0 消毒为 1、超上限钳制（**不置脏**，理由同 `hit_radius`）；超界进 lint 红 `range_violation`。
        /// 本键是换包边界（V3 定义新增键）；只在 empower 块里被消费，其它投送形态写了不生效（lint 黄）。
        /// 消费链路：`src/TerrainBonusPatch.cs`（MineRock5/MineRock 的 `Damage` Prefix）→
        /// <see cref="TerrainBonusRules.ConsumeForTerrainHit"/>（快照 + 逐条扣次 + 出倍率）→ `hit.m_damage.Modify(mult)`。
        /// </summary>
        public float TerrainMult = 1f;

        /// <summary>
        /// 弹道追踪通道（度/秒；0 = 未声明 = 逐位旧行为，窗口内的原版弹道不追踪）。
        /// 语义 = 「接下来 N 次射击自动追踪目标」：窗口期内本地玩家射出的**原版投射物**（弓/弩箭等）在飞行中
        /// 以本速率向最近敌人转向（宿主 `PatchEmpowerHomingSetup` 在 `Projectile.Setup` 挂追踪组件，
        /// 复用原版 `Projectile.m_vel`；转向数学与技能弹道 `homing` 同口径，上限单源
        /// <see cref="SkillProjectileExtras.MaxHomingDegPerSec"/>）。
        /// 本键让「赋能窗口」可以**只带追踪、不带 attack_payload**（瞄准型写法）：
        /// <see cref="SkillEmpowerSpec.HasCarrier"/> 是「窗口是否装得下东西」的唯一判据。
        /// 值域 [0, <see cref="SkillProjectileExtras.MaxHomingDegPerSec"/>]：求值层对 NaN/±Inf/负值消毒为 0、
        /// 超上限钳制（**不置脏**，理由同 `hit_radius`：只决定「转得快不快」，不是窗口契约）。
        /// 本键是换包边界（V3 定义新增键）；只在 empower 块里被消费，其它投送形态写了不生效（lint 黄）。
        /// </summary>
        public float Homing = 0f;

        /// <summary>
        /// S5b（2026-12-17）工坊 `trigger.trigger_point` 接线：触发时机线值（`on_hit` / `on_swing_end`）。
        /// **空串 = 缺省 = on_hit**（旧定义没有这个键 ⇒ 序列化省略，逐字节向后兼容）；
        /// `on_swing_end` ⇒ 施放只武装挥砍窗口，每刀 `Attack.Stop` 触发（空砍也触发也扣次）。
        /// 本键是 V3 定义新增可选键（换包边界）；只在 delivery=empower 的 empower 块里被消费。
        /// 线值闭集单源 = <see cref="SkillSwingTriggerRules"/>（读写/校验/运行期共用）。
        /// </summary>
        public string TriggerPoint = "";
    }

    /// <summary>G30 攻击事件触发源武器过滤。</summary>
    public sealed class SkillDefWeaponFilterV3
    {
        public SkillDefWeaponFilter Filter = SkillDefWeaponFilter.Any;
        /// <summary>单双手过滤（缺省 <see cref="SkillWeaponHands.Any"/> = 不按手过滤；JSON 键 `hands`）。</summary>
        public SkillWeaponHands Hands = SkillWeaponHands.Any;
        /// <summary>武器技能种类过滤（缺省 "" = 不按种类过滤；JSON 键 `skill_types`，10 词闭集逗号串（含 unarmed），真源 <see cref="SkillWeaponFilterRules.SkillTypeNames"/>）。</summary>
        public string SkillTypes = "";
    }


    /// <summary>G39 条件系统：一条判定（施放前置门 / 效果块级条件，纯判定，消费归 06 单）。</summary>
    public sealed class SkillDefConditionV3
    {
        public SkillDefConditionKind Kind = SkillDefConditionKind.StatusEffect;
        public bool Negate = false;
        public Dictionary<string, string> Params = new Dictionary<string, string>(StringComparer.Ordinal);
    }



    /// <summary>G41 技能态变体：真身态覆盖同一定义的字段（基底 TrueBodyLink，消费归 12 单）。</summary>
    public sealed class SkillDefTrueBodyVariantV3
    {
        public bool Enabled = false;
        /// <summary>真身态覆盖的效果负载（空 = 沿用原 payload）。</summary>
        public List<SkillDefPayloadV3> Payloads = new List<SkillDefPayloadV3>();
        public Dictionary<string, string> DeliveryParams = new Dictionary<string, string>(StringComparer.Ordinal);
        public Dictionary<string, string> TargetParams = new Dictionary<string, string>(StringComparer.Ordinal);
        /// <summary>真身态覆盖的 VFX 预设（空 = 沿用）。</summary>
        public string VfxPreset = "";
    }




    /// <summary>
    /// 控制递减（M8-R4-c / C32，**运行时已实装**，W2b-2；本地账本，零 ZDO/RPC）。
    /// 语义（**阶梯曲线**，2026-12-07 DR 阶梯改造片起）：同一目标在 window 秒内被重复同类控制
    /// （Stun/Taunt/Slow/AttackSlow/Root）时：n ≤ immune_at−2 全额、n = immune_at−1 半额（×1−ratio）、
    /// n ≥ immune_at 完全免控；窗口内无新控制则计数归零。求值单源：<see cref="SkillControlDrRules"/>：
    /// 阶梯乘数 <see cref="SkillControlDrRules.StepFactor"/>（全额档/半额档）+ 免疫 n≥immune_at + 脏值回落中性；
    /// 账本 <see cref="SkillControlDrRuntime"/>。定档示例：ratio 0.5 / window 3 / immune_at 6 ⇒ 1,1,1,1,0.5,0。
    /// 缺省（`control_dr` 缺失 / `enabled=false`）⇒ 求值**位级恒等**（不递减、不免疫、不建账本）。
    /// 口径单源：docs/参数契约.md「8.6 控制递减（`control_dr`，已实装）」。
    /// </summary>
    public sealed class SkillDefControlDrV3
    {
        /// <summary>开关（缺省 false = 不启用 = 旧行为；true 时按本对象四键真递减/真免控）。</summary>
        public bool Enabled = false;
        /// <summary>半额档减掉的比（0..1；0 = 不递减；1 = 半额档时长 0 = 软免控）。</summary>
        public float Ratio = 0f;
        /// <summary>递减计数重置窗口（秒；0 = 不重置）。</summary>
        public float Window = 0f;
        /// <summary>第 N 次控制起完全免控（0 = 永不免疫；≥1 才有意义）。</summary>
        public int ImmuneAt = 0;
    }

    /// <summary>
    /// G21 削韧处决窗口（顶层键 <c>finisher_window</c>，Object/Group；缺省 null = 旧行为）。
    ///
    /// 语义（设计 forge-editor-g21-g24-design.md §1.1 / §2.2）：本技能命中「已破防」目标
    /// （原版削韧硬直，或残血）时，把伤害量乘以 <see cref="Multiplier"/>；
    /// 「窗口」= 原版硬直窗本身（**零新计时状态**，尘 2026-12-04 拍板最小案），「处决」是条件倍率、不是即死。
    ///
    /// 缺省契约：键缺失 / <c>{}</c> / <see cref="Enabled"/>=false / <see cref="Multiplier"/>=1
    /// ⇒ 运行时处决因子**位级** 1.0f（见 <see cref="SkillFinisherRules"/>）⇒ 505 基线 + 自定义定义伤害逐位不变。
    ///
    /// 本类是**纯 schema 容器**（JSON 往返 + 编辑器读写）：求值算术全在 <see cref="SkillFinisherRules"/>（C3-1，单源），
    /// 本类不写第二份钳制/公式；运行时注入归 C3-3、预算/lint 归 C3-4、专用编辑器归 C3-5。
    /// 命名防撞：本键是**技能级**顶层键（目标破防 ⇒ 放大伤害量），与 G20 效果块级 <c>field_finisher</c>
    /// （领域终结：站在带 tag 领域里释放才跑终结块）语义/键名/消费路径全不同，禁混用措辞（设计 §0.3）。
    /// </summary>
    public sealed class SkillDefFinisherWindowV3
    {
        /// <summary>开关（缺省 false = 不启用 = 旧行为，零消费）。</summary>
        public bool Enabled = false;
        /// <summary>触发维度（缺省 <see cref="SkillFinisherTrigger.Staggered"/> = 目标处于原版削韧硬直）。</summary>
        public SkillFinisherTrigger Trigger = SkillFinisherTrigger.Staggered;
        /// <summary>
        /// 残血阈值（比例，缺省单源 <see cref="SkillFinisherRules.DefaultHpThreshold"/> = 0.3；设计值域 [0,1]）。
        /// 仅 trigger 含 <see cref="SkillFinisherTrigger.LowHp"/> 时消费；目标 HP/MaxHP **严格小于**阈值才成立
        /// （比较单源 <see cref="SkillGateRules.HpMatches"/>，0..1 与 1..100 两种写法自适应）。
        /// </summary>
        public float HpThreshold = SkillFinisherRules.DefaultHpThreshold;
        /// <summary>
        /// 处决伤害倍率（设计值域 [<see cref="SkillFinisherRules.MultiplierMin"/>, <see cref="SkillFinisherRules.MultiplierMax"/>]
        /// 即 [0.5, 3.0]；1.0 = 中性无变化）。越界/脏值（NaN/±Inf/≤0）的消毒与回落**只在** <see cref="SkillFinisherRules"/>，
        /// 本字段不写第二份钳制（源码锁见 tests/SkillFinisherWindowSchemaTests）。
        /// </summary>
        public float Multiplier = 1f;
        /// <summary>设计期预算代价声明（≥0；仿 G18 <c>modifiers[].cost</c>，G28 抵扣项；**不进运行时魂力消耗**）。</summary>
        public float Cost = 0f;

        // P2-3 斩杀：低于阈值即死（Boss / 精英 / 玩家免疫；finisher_window 未启用时本键零消费）。
        // 与 Multiplier 正交：Execute=true 且触发成立 ⇒ 直接走致死额（当前 HP × LethalDamageFactor），不再乘倍率。
        // 旧端读不到本键（未知子键 SkipValue）⇒ 当没开，退回乘率（软退化，不拒收整条定义）。
        public bool Execute = false;
    }



    /// <summary>
    /// G45 通用 toggle 框架（顶层键 <c>toggle</c>，Object/Group；缺省 null = 旧行为）。
    ///
    /// 语义（设计 forge-editor-g27-g45-g26-design.md §2.1，尘 2026-12-04 拍板「开/关两套参数」）：
    /// 首按 = 开启（执行技能既有 <c>payloads</c> + 进入持续消耗），再按 = 关闭（移除持续增益 + 停消耗 +
    /// 按比退剩余 CD）。**ON 套 = <see cref="SkillDefV3.Payloads"/>（既有，不另造 on_payloads）**；
    /// OFF 套 = 本对象 <see cref="OffPayloads"/> + <see cref="OffCdRatio"/>。两套均复用既有 ExecutePayloads
    /// 管线，零第二份效果公式。
    ///
    /// 缺省契约：键缺失 / <c>{}</c> / <see cref="Enabled"/>=false ⇒ 瞬发技逐字节旧行为（运行时零 Enter/Exit/ticker）。
    ///
    /// 本类是**纯 schema 容器**（JSON 往返 + 编辑器读写）：求值/状态机归 C1 运行时片
    /// （<c>SkillToggleRules</c> / <c>SkillToggleRuntime</c>），预算/lint 与专用编辑器归后续片；
    /// 本类不写第二份钳制/公式。
    /// </summary>
    public sealed class SkillDefToggleV3
    {
        /// <summary>开关（缺省 false = 不启用 = 旧行为，零消费）。</summary>
        public bool Enabled = false;
        /// <summary>开启期每秒持续消耗（点/秒；0 = 无持续消耗）。值域 ≥0，脏值消毒归 C1 规则层。</summary>
        public float DrainPerSec = 0f;
        /// <summary>
        /// 持续消耗的资源维（缺省 <see cref="SkillResourceKind.Spirit"/>）。
        /// **复用** <see cref="SkillResourceVocabulary"/> 三词表（hp/spirit/stamina），不新造第二套。
        /// </summary>
        public SkillResourceKind DrainResource = SkillResourceKind.Spirit;
        /// <summary>开启最长维持（秒；0 = 不限，直到手动关/资源尽/死亡/换魂）。值域 ≥0。</summary>
        public float MaxDuration = 0f;
        /// <summary>
        /// 开启最短维持（秒；0 = 旧行为：过 0.4s 切换守卫即可关、开满 1.0s 才退 CD）。
        /// 值域 ≥0；脏值（NaN/±Inf/负）消毒归 C1 规则层 <c>SkillToggleRules.ClampMinOn</c>。
        /// </summary>
        public float MinOnSeconds = 0f;
        /// <summary>
        /// 手动关闭时退「剩余 CD」的比例（缺省 0 = 不退；1 = 全退 = 立即可再放）。值域 [0,1]，
        /// 越界/脏值钳制归 C1 <c>SkillToggleRules.ClampOffCdRatio</c>，本字段不写第二份钳制。
        /// 自然到期/死亡/换魂**不退**（本比只服务手动关闭）。
        /// </summary>
        public float OffCdRatio = 0f;
        /// <summary>关闭时执行的效果块（可选；空表 = 关闭只移除增益 + 退 CD，无额外效果）。复用既有 payload 结构。</summary>
        public List<SkillDefPayloadV3> OffPayloads = new List<SkillDefPayloadV3>();
    }


    // ============================================================================================
    // SkillDefV3 主模型（§5.1 八组 + 被动扩展 + V2 17 列兼容字段）
    // ============================================================================================

    public sealed class SkillDefV3
    {
        // ---------------- 身份 ----------------
        public SkillDefKind Kind = SkillDefKind.Active;      // JSON: type
        public string SkillId = "";
        public string WuhunId = "";
        public string School = "";
        public string Name = "";
        public string DisplayDesc = "";
        public bool DescAuto = true;
        public string Icon = "";

        // ---------------- 获取 ----------------
        public SkillDefAcquireMode AcquireMode = SkillDefAcquireMode.Random;
        public int MinRing = 1;
        public int FixedRing = 0;                            // 0 = 非必定技
        /// <summary>
        /// 年份门槛（JSON 键 min_year，存年份档线名）：tier 索引 0=十年 … 5=百万年，档位边界单源
        /// <see cref="MonsterScalingRules.RingTierIndex"/>。缺省 0 = 十年（不限），零基线变化；
        /// 只在必定技命中（fixed_ring≥1）时消费：该环年份 tier ≥ MinYear 才命中，年份不足 = A 严格错过
        /// （设计稿 §4.3，v3.1 拍板）。
        /// </summary>
        public int MinYear = 0;
        public float Weight = 1f;
        /// <summary>
        /// 变体组（JSON 键 variant_group）：同一武魂池内同组只授一个（空 = 不分组，零基线变化）。
        /// 组语义**只由本键承载**，不从 skill_id 拼写派生（改名不改组；工坊 dd_custom_ 形态也能表达）。
        /// 组占用派生走 <see cref="SkillLearnedGate.Classify"/>（与已学门同一判据），不另写第二套。
        /// 本片只落 schema 与编辑器往返，授予期过滤不在本片。
        /// </summary>
        public string VariantGroup = "";
        /// <summary>
        /// P2 波 · P2-9：随机元素（JSON 键 random_variant）——每次施放从**同组兄弟定义**里重掷元素类型
        /// （<see cref="VariantGroup"/> 为空或组内可用兄弟 &lt;2 ⇒ 不掷，恒用本定义的 type）。
        /// <para>
        /// 为何是**独立布尔**而不是复用 <see cref="AcquireMode"/>=Random：后者是「授予期抽签」语义，
        /// 本键是「施放期重掷」，两者可以同时成立（同组只授一个 + 每次施放换元素），同一个词表达两种语义必然分叉。
        /// </para>
        /// <para>
        /// 换包边界：顶层未知键在旧端走 <c>default: SkipValue</c> ⇒ 旧端读得到定义、只是不重掷（软退化），
        /// 但本键会进重序列化哈希 ⇒ 混版时该定义被判「定义差异」（p2-wave-spec §0.3 后果 2，已知且已登记）。
        /// 抽签数学单源 <see cref="SkillVariantRules"/>（Core 纯函数），宿主零第二份公式。
        /// </para>
        /// </summary>
        public bool RandomVariant = false;
        /// <summary>
        /// 共享引用武魂列表（JSON 键 shared_for）：<see cref="WuhunId"/> = <see cref="SkillDefV3Wire.SharedWuhunId"/>
        /// 时列出引用本定义的武魂 id；空 = 非共享（零基线变化）。
        /// 值域校验（未知 id / 重复项 / 哨兵自引用 / 单引用黄）单源在 lint，编辑器只做逗号串往返，
        /// 不在写入口做第二份判据（否则拼错会被静默吞掉）。
        /// </summary>
        public List<string> SharedFor = new List<string>();

        // ---------------- 组合 ----------------
        public SkillTargeting Targeting = SkillTargeting.Self;
        public Dictionary<string, string> TargetParams = new Dictionary<string, string>(StringComparer.Ordinal);
        public SkillDelivery Delivery = SkillDelivery.Instant;
        public Dictionary<string, string> DeliveryParams = new Dictionary<string, string>(StringComparer.Ordinal);
        public List<SkillDefPayloadV3> Payloads = new List<SkillDefPayloadV3>();
        public SkillSpecialHandler SpecialHandler = SkillSpecialHandler.None;

        // ---------------- 时序 ----------------
        public List<SkillDefPhaseHookV3> PhaseHooks = new List<SkillDefPhaseHookV3>();

        // ---------------- 消耗冷却 ----------------
        public float CostSpirit = 0f;
        public float CostStamina = 0f;
        public float CostHp = 0f;
        public SkillDefCostItemV3 CostItem = new SkillDefCostItemV3();
        public float Cd = 0f;
        public string CooldownGroup = "";
        public int Charges = 1;
        public bool GcdEnabled = false;

        // ---------------- 引导 ----------------
        public SkillDefChannelV3 Channel = new SkillDefChannelV3();

        // ---------------- 演出 ----------------
        public string AnimSpec = "";
        public string SoundKey = "";
        public float Volume = 1f;
        public float Pitch = 1f;
        public string VfxPreset = "";
        public string VfxColor = "";
        public float VfxScale = 1f;

        // ---------------- 治理 ----------------
        public bool Enabled = true;
        public string Author = "";
        /// <summary>
        /// D26（2026-12-17）：设计者角色 ID（<c>Player.GetPlayerID()</c> 十进制串，JSON 线名 <c>owner_id</c>）。
        /// 空串 = 老定义（无 <c>owner_id</c> 键，维持全服共享语义）；非空 = 仅该角色能从吸环抽签池获得。
        /// **条件序列化**（空不写键）：内置 1082 条与老自定义定义序列化字节逐字节不变。
        /// </summary>
        public string OwnerId = "";
        public int DefVersion = 1;
        public string ClampProfile = "";

        // ---------------- 被动扩展（spec §5.1 末段） ----------------
        public PassiveMode PassiveMode = PassiveMode.Permanent;      // JSON: mode
        public PassiveTrigger PassiveTrigger = PassiveTrigger.None;  // JSON: trigger
        public float PassiveChance = 1f;                             // JSON: chance
        public float PassiveIcd = 0f;                                // JSON: icd

        // ---------------- 被动效果容器（被动入池波 S1，规格 passive-pool-spec §1.3） ----------------
        // 三键均与 CSV 列同名同口径（passive_ 前缀只为避开 payloads[].condition 的字面歧义）：
        //   passive_effects   ← CSV `effects` 列（36 效果键，含唯一对敌槽 hit_slow_pct；负值合法、0 非法）
        //   passive_condition ← CSV `condition` 列扣掉已顶层化的 chance/icd（余 7 键）
        //   scope_tag         ← CSV `scope_tag` 列（18 词流派标签或空串）
        // 值域/折叠单源 = PassiveDefParamRules（禁在 lint/编辑器/Migrator 里另写一套判据）。
        // 无条件写键（空 → `{}` / `""`）：与 target_params 同款，键存在性进哈希口径。
        public Dictionary<string, string> PassiveEffects = new Dictionary<string, string>(StringComparer.Ordinal);
        public Dictionary<string, string> PassiveCondition = new Dictionary<string, string>(StringComparer.Ordinal);
        public string ScopeTag = "";

        // ---------------- 加成项 + 设计年份（积分片 b · I2 甲/C6/R8；**条件序列化**：缺省不写键）----------------
        // 为何条件写：内置 1082 条全部缺省（kind=None / points=0 / year=0）⇒ 不写键 ⇒ 序列化字节与改动前
        // **逐字节相等**、逐定义 SHA256 不变（C6 红线：零联机影响）。先例 = payload.timing（SkillDefV3Json）。
        /// <summary>加成项 6 选 1（wire `boost_kind`；缺省 <see cref="SkillBoostKind.None"/> = 不写键）。</summary>
        public SkillBoostKind BoostKind = SkillBoostKind.None;
        /// <summary>加成项分配量（wire `boost_points`，单位 = 积分点；缺省 0 = 不写键）。只能由超限额外积分支付（R2 乙）。</summary>
        public float BoostPoints = 0f;
        /// <summary>
        /// 技能设计年份（wire `over_absorb_year`；缺省 0 = 不写键）。
        /// <para>命名区分超限四义：<b>设计年份</b>（作者选）vs 槽位原始上限（CapForSlot）vs 体质后二段上限（震荡阈值）vs 实际吸收环年份（运行期）。</para>
        /// <para>R8：缺省 ⇒ 设计年份 = 槽原始上限（满正常年份无超限，内置全缺省）；魂技位复用既有顶层键 `slot`（禁造重复键）。</para>
        /// </summary>
        public int OverAbsorbYear = 0;

        // ---------------- V2 17 列兼容字段（§5.1 未重述，降型必须保留） ----------------
        public int Slot = 0;
        public string TemplateRef = "";
        public float SpiritDrainPerSec = 0f;
        public float DmgScale = 1f;

        // ---------------- M8-04c 语义扩展字段（schema 侧；消费端归 05-15 单） ----------------
        /// <summary>G30 攻击事件触发源武器过滤（仅弓/仅近战/全部）。</summary>
        public SkillDefWeaponFilterV3 WeaponFilter = null;
        /// <summary>G29 赋能状态机（delivery=empower 时生效）。</summary>
        public SkillDefEmpowerV3 Empower = null;
        /// <summary>G41 技能态变体（真身态覆盖同一定义）。</summary>
        public SkillDefTrueBodyVariantV3 TrueBodyVariant = null;
        /// <summary>C32 控制递减（默认关；已实装，见 docs §8.6；求值单源 <see cref="SkillControlDrRules"/>）。</summary>
        public SkillDefControlDrV3 ControlDr = null;
        /// <summary>
        /// G21 削韧处决窗口（默认关；null = 未配置 = 旧行为）。求值单源 <see cref="SkillFinisherRules"/>，
        /// 运行时注入归 C3-3，运行时读取口径见 <see cref="SkillRuntimeExtras.FinisherWindow"/>。
        /// </summary>
        public SkillDefFinisherWindowV3 FinisherWindow = null;
        /// <summary>
        /// G45 通用 toggle 框架（默认关；null = 未配置 = 旧行为）。
        /// 运行时读取口径见 <see cref="SkillRuntimeExtras.Toggle"/>；求值/状态机归 C1 运行时片，
        /// 本片只做 schema + JSON + Extras 搬运 + 元数据 + 键序。
        /// </summary>
        public SkillDefToggleV3 Toggle = null;
    }

    // ============================================================================================
    // 线序列名辅助（Kind / AcquireMode 的 JSON 取值）
    // ============================================================================================

    public static class SkillDefV3Wire
    {
        public static string KindToWire(SkillDefKind kind)
        {
            return kind == SkillDefKind.Active ? "active" : "passive";
        }

        public static bool TryParseKind(string raw, out SkillDefKind kind)
        {
            kind = SkillDefKind.Active;
            if (raw == null) return false;
            switch (raw.Trim())
            {
                case "active": kind = SkillDefKind.Active; return true;
                case "passive": kind = SkillDefKind.Passive; return true;
                default: return false;
            }
        }

        public static string AcquireToWire(SkillDefAcquireMode mode)
        {
            switch (mode)
            {
                case SkillDefAcquireMode.Random: return "random";
                case SkillDefAcquireMode.Fixed: return "fixed";
                case SkillDefAcquireMode.Manual: return "manual";
                default: throw new ArgumentOutOfRangeException("mode");
            }
        }

        public static bool TryParseAcquire(string raw, out SkillDefAcquireMode mode)
        {
            mode = SkillDefAcquireMode.Random;
            if (raw == null) return false;
            switch (raw.Trim())
            {
                case "random": mode = SkillDefAcquireMode.Random; return true;
                case "fixed": mode = SkillDefAcquireMode.Fixed; return true;
                case "manual": mode = SkillDefAcquireMode.Manual; return true;
                default: return false;
            }
        }

        // ---- min_year 年份档线名（v3.2 第 4 步） ----
        // 词表单源 = MonsterScalingRules.RingTierNames（与 RingTierIndex 档位边界同源）；
        // 本类禁另写档位名字/边界字面量。JSON 存线名不存裸年份数，防口径漂移（设计稿 §4.3）。

        /// <summary>年份档词表（六档线名，供 G13 元数据 Enum 范围消费；tier 索引与 RingTierIndex 逐位对应）。</summary>
        public static IReadOnlyList<string> MinYearNames
        {
            get { return MonsterScalingRules.RingTierNames; }
        }

        /// <summary>
        /// tier → 线名。合法 tier（0..5）返回词表名；越界返回数字串（非词表值）——
        /// 供 lint 值域检红（CheckEnumValue 判 REnumInvalid）与序列化对脏数据诚实现形，不静默回退。
        /// </summary>
        public static string MinYearToWire(int tier)
        {
            if (tier >= 0 && tier < MonsterScalingRules.RingTierNames.Length)
                return MonsterScalingRules.RingTierNames[tier];
            return tier.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        /// <summary>线名 → tier（词表内精确匹配；词表外/空/null 一律 false，不静默降级）。</summary>
        public static bool TryParseMinYear(string raw, out int tier)
        {
            tier = 0;
            if (raw == null) return false;
            string value = raw.Trim();
            for (int i = 0; i < MonsterScalingRules.RingTierNames.Length; i++)
            {
                if (string.Equals(MonsterScalingRules.RingTierNames[i], value, StringComparison.Ordinal))
                {
                    tier = i;
                    return true;
                }
            }
            return false;
        }

        public static string CurveToWire(SkillDefCurveKind kind)
        {
            switch (kind)
            {
                case SkillDefCurveKind.Linear: return "linear";
                case SkillDefCurveKind.Exponential: return "exponential";
                case SkillDefCurveKind.Step: return "step";
                default: throw new ArgumentOutOfRangeException("kind");
            }
        }

        public static bool TryParseCurve(string raw, out SkillDefCurveKind kind)
        {
            kind = SkillDefCurveKind.Linear;
            if (raw == null) return false;
            switch (raw.Trim())
            {
                case "linear": kind = SkillDefCurveKind.Linear; return true;
                case "exponential": kind = SkillDefCurveKind.Exponential; return true;
                case "step": kind = SkillDefCurveKind.Step; return true;
                default: return false;
            }
        }

        /// <summary>六系流派线序列名（主动技 school 必填；JSON 取值 = 中文，与基线 active_skill_defs.csv school 列同口径）。</summary>
        public static readonly IReadOnlyList<string> Schools = new[]
        {
            "强攻", "敏攻", "控制", "防御", "辅助", "治疗"
        };

        /// <summary>
        /// 共享定义哨兵 <c>wuhun_id</c> 的 wire 值。**全仓唯一字面量**：一切诊断/人话文案必须拼本常量，
        /// 禁硬编码字面量（源码锁：src/ 内带引号的 shared 字面量命中文件 ⊆ {SkillDefV3.cs} 且只出现 1 次，
        /// 即本常量自身；注释里也不要写带引号的字面量，否则锁会假红）。
        /// 哨兵不是可授池：池装配层按 <c>shared_for</c> 展开到具体武魂（展开归后续片，本片只落 schema）。
        /// </summary>
        public const string SharedWuhunId = "shared";

        // ---- M8-04c 语义扩展字段的线序列名（供 G13 元数据与 lint 消费） ----

        /// <summary>曲线类型线序列名（linear/exponential/step；scaleByChannel 与 drain 共用，单源）。</summary>
        public static readonly IReadOnlyList<string> CurveKindNames = new[] { "linear", "exponential", "step" };
        public static readonly IReadOnlyList<string> WindowTypeNames = new[] { "time", "count", "either" };

        /// <summary>
        /// G21 处决触发维度线名词表（C32 片：**转调** <see cref="SkillFinisherRules.TriggerNames"/>，禁复制第二份）。
        /// 枚举值本身定义在 <see cref="SkillFinisherTrigger"/>（C3-1 产物，全仓唯一一份）。
        /// </summary>
        public static readonly IReadOnlyList<string> FinisherTriggerNames = SkillFinisherRules.TriggerNames;

        public static readonly IReadOnlyList<string> RepeatModeNames = new[] { "refresh", "extend", "ignore" };

        public static readonly IReadOnlyList<string> WeaponFilterNames = new[] { "any", "bow_only", "melee_only" };
        public static readonly IReadOnlyList<string> ConditionKindNames = new[] { "status_effect", "hp_threshold", "stance", "environment", "target_debuff" };

        /// <summary>相位挂载相位白名单（cast/channel/release/flight/impact/zone；元数据/编辑器/lint 三处单源）。</summary>
        public static readonly IReadOnlyList<string> PhaseHookPhases = new[] { "cast", "channel", "release", "flight", "impact", "zone" };


        public static string WindowTypeToWire(SkillDefWindowType v)
        {
            switch (v)
            {
                case SkillDefWindowType.Time: return "time";
                case SkillDefWindowType.Count: return "count";
                case SkillDefWindowType.Either: return "either";
                default: throw new ArgumentOutOfRangeException("v");
            }
        }

        /// <summary>处决触发维度枚举 → 线名（转调单源 <see cref="SkillFinisherRules.TriggerToWire"/>）。</summary>
        public static string FinisherTriggerToWire(SkillFinisherTrigger v)
        {
            return SkillFinisherRules.TriggerToWire(v);
        }

        /// <summary>
        /// 线名 → 处决触发维度（转调单源 <see cref="SkillFinisherRules.TryParseTrigger"/>：归一 Trim + 小写；
        /// 未知/空/null ⇒ false 且给出缺省 <see cref="SkillFinisherTrigger.Staggered"/>）。
        /// </summary>
        public static bool TryParseFinisherTrigger(string raw, out SkillFinisherTrigger trigger)
        {
            return SkillFinisherRules.TryParseTrigger(raw, out trigger);
        }




        public static string RepeatModeToWire(SkillDefRepeatMode v)
        {
            switch (v)
            {
                case SkillDefRepeatMode.Refresh: return "refresh";
                case SkillDefRepeatMode.Extend: return "extend";
                case SkillDefRepeatMode.Ignore: return "ignore";
                default: throw new ArgumentOutOfRangeException("v");
            }
        }

        public static string WeaponFilterToWire(SkillDefWeaponFilter v)
        {
            switch (v)
            {
                case SkillDefWeaponFilter.Any: return "any";
                case SkillDefWeaponFilter.BowOnly: return "bow_only";
                case SkillDefWeaponFilter.MeleeOnly: return "melee_only";
                default: throw new ArgumentOutOfRangeException("v");
            }
        }

        public static string ConditionKindToWire(SkillDefConditionKind v)
        {
            switch (v)
            {
                case SkillDefConditionKind.StatusEffect: return "status_effect";
                case SkillDefConditionKind.HpThreshold: return "hp_threshold";
                case SkillDefConditionKind.Stance: return "stance";
                case SkillDefConditionKind.Environment: return "environment";
                case SkillDefConditionKind.TargetDebuff: return "target_debuff";
                default: throw new ArgumentOutOfRangeException("v");
            }
        }





    }

    // ============================================================================================
    // G13 每字段控件元数据（type/default/range/control_kind）
    // ============================================================================================

    /// <summary>
    /// 单个字段控件的机读取值范围（卫生债⑤部分清偿：range 从自由中文串改机读结构）。
    /// 数值字段用 Min/Max/Step；枚举/下拉字段用 Allowed；自由文本两者皆空。
    /// </summary>
    public sealed class SkillDefFieldRange
    {
        public readonly float? Min;
        public readonly float? Max;
        public readonly float? Step;
        public readonly IReadOnlyList<string> Allowed;

        public SkillDefFieldRange(float? min, float? max, float? step, IReadOnlyList<string> allowed)
        {
            Min = min;
            Max = max;
            Step = step;
            Allowed = allowed ?? Empty;
        }

        private static readonly string[] Empty = new string[0];

        /// <summary>无任何机读约束（自由文本）。</summary>
        public static readonly SkillDefFieldRange None = new SkillDefFieldRange(null, null, null, null);

        public bool HasNumericBounds { get { return Min.HasValue || Max.HasValue; } }

        public bool Contains(float v)
        {
            if (Min.HasValue && v < Min.Value) return false;
            if (Max.HasValue && v > Max.Value) return false;
            return true;
        }

        public bool Allows(string s)
        {
            if (Allowed.Count == 0) return true;
            for (int i = 0; i < Allowed.Count; i++)
            {
                if (string.Equals(Allowed[i], s, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        /// <summary>机读约束的人话展示（编辑器提示用；特殊口径由 rangeHint 覆盖）。</summary>
        public string ToDisplay()
        {
            if (Allowed.Count > 0)
            {
                var sb = new System.Text.StringBuilder();
                for (int i = 0; i < Allowed.Count; i++)
                {
                    if (i > 0) sb.Append(", ");
                    sb.Append(Allowed[i]);
                }
                return sb.ToString();
            }
            if (Min.HasValue && Max.HasValue) return Fmt(Min.Value) + ".." + Fmt(Max.Value);
            if (Min.HasValue) return ">=" + Fmt(Min.Value);
            if (Max.HasValue) return "<=" + Fmt(Max.Value);
            return "";
        }

        private static string Fmt(float v)
        {
            if (v == (long)v) return ((long)v).ToString(System.Globalization.CultureInfo.InvariantCulture);
            return v.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        public static SkillDefFieldRange Ints(int min, int max) { return new SkillDefFieldRange(min, max, 1f, null); }
        public static SkillDefFieldRange MinOnly(float min) { return new SkillDefFieldRange(min, null, null, null); }
        public static SkillDefFieldRange Unit() { return new SkillDefFieldRange(0f, 1f, null, null); }
        public static SkillDefFieldRange Enum(IEnumerable<string> values) { return new SkillDefFieldRange(null, null, null, new List<string>(values)); }

        /// <summary>
        /// 数值**档位下拉**（同时带数值区间与档位白名单）：<c>chance</c> 五档用（2026-12-23 尘拍板）。
        /// <para>为什么两者都要：`CheckRange`（lint）要求 <c>HasNumericBounds</c>（拿到数值界才判值域，
        /// 老数据 0.3 这类非档位值仍在 [0,1] 内 ⇒ 合法不被误杀）；下拉选项读 <c>Allowed</c>
        /// （<see cref="SkillForgeFieldControls.BuildControl"/> 的 Options 单源）。</para>
        /// </summary>
        public static SkillDefFieldRange NumericTiers(float min, float max, IEnumerable<string> allowed)
        {
            return new SkillDefFieldRange(min, max, null, new List<string>(allowed));
        }
    }

    /// <summary>单个字段的控件元数据（G13 铁律：每参数 = 每技能 UI 控件 + 合理默认值）。</summary>
    public sealed class SkillDefFieldMeta
    {
        public readonly string Field;
        public readonly SkillDefValueType ValueType;
        public readonly string Default;
        /// <summary>机读取值范围（数值 Min/Max/Step 或枚举 Allowed）；lint 数值校验直接消费。</summary>
        public readonly SkillDefFieldRange RangeSpec;
        /// <summary>人话展示串（编辑器提示用；特殊口径如「≠7」由 rangeHint 注入）。</summary>
        public readonly string Range;
        public readonly SkillDefControlKind ControlKind;

        public SkillDefFieldMeta(string field, SkillDefValueType valueType, string defaultValue, SkillDefFieldRange range, SkillDefControlKind controlKind, string rangeHint = null)
        {
            Field = field;
            ValueType = valueType;
            Default = defaultValue == null ? "" : defaultValue;
            RangeSpec = range ?? SkillDefFieldRange.None;
            ControlKind = controlKind;
            Range = string.IsNullOrEmpty(rangeHint) ? RangeSpec.ToDisplay() : rangeHint;
        }
    }

    /// <summary>
    /// G13 控件元数据唯一真源。字段名 = 规范化 JSON 键（嵌套用 `.` 分隔，数组元素用 `[]` 标注）。
    /// <see cref="TopLevelFieldNames"/> 与 <see cref="SkillDefV3Json"/> 的输出键序一一对应，二者漂移由 xUnit 锁定。
    /// </summary>
    public static class SkillDefFieldMetaTable
    {
        /// <summary>顶层 JSON 键的权威顺序（Ordinal 升序，与 SkillDefV3Json.Serialize 的键序一致）。</summary>
        public static readonly IReadOnlyList<string> TopLevelFieldNames = new[]
        {
            "acquire_mode", "anim_spec", "author", "boost_kind", "boost_points", "cd", "chance", "channel", "charges",
            "clamp_profile",
            "control_dr",
            "cooldown_group", "cost_hp", "cost_item", "cost_spirit", "cost_stamina", "def_version", "delivery",
            "delivery_params", "desc_auto", "display_desc", "dmg_scale", "empower", "enabled",
            "finisher_window", "fixed_ring", "gcd", "icd", "icon", "min_ring", "min_year", "mode",
            "name", "over_absorb_year", "owner_id", "passive_condition", "passive_effects", "payloads", "phase_hooks", "pitch",
            "random_variant",
            "school", "scope_tag",
            "shared_for",
            "skill_id", "slot", "sound_key", "special_handler", "spirit_drain_per_sec",
            "target_params", "targeting", "template_ref", "toggle", "trigger", "true_body_variant", "type",
            "variant_group",
            "vfx_color",
            "vfx_preset", "vfx_scale", "volume", "weapon_filter", "weight", "wuhun_id"
        };

        public static readonly IReadOnlyList<SkillDefFieldMeta> All = BuildAll();

        /// <summary>
        /// **条件序列化的顶层键**（积分片 b · C6 纪律）：这些键的值等于缺省时**不写进 JSON**（哈希口径与内置 1082 条
        /// 逐字节锁定），所以「序列化输出必含全部顶层键」这类旧锁必须把它们排除。
        /// <para>先例：payload.timing（块内条件写）——本条是顶层同名纪律。新增条件键时**只改此表**，
        /// 四处旧锁与 schema 导出自动同源（禁在测试/导出器里另排一份名单）。</para>
        /// </summary>
        public static readonly IReadOnlyList<string> ConditionalTopLevelFields = new[]
        {
            "boost_kind", "boost_points", "over_absorb_year", "owner_id",
        };

        /// <summary>该顶层键是否条件序列化（缺省不写键）。</summary>
        public static bool IsConditionalTopLevel(string field)
        {
            if (string.IsNullOrEmpty(field)) return false;
            for (int i = 0; i < ConditionalTopLevelFields.Count; i++)
            {
                if (string.Equals(ConditionalTopLevelFields[i], field, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        private static readonly Dictionary<string, SkillDefFieldMeta> s_index = BuildIndex();

        public static bool TryGet(string field, out SkillDefFieldMeta meta)
        {
            return s_index.TryGetValue(field == null ? "" : field, out meta);
        }

        private static List<SkillDefFieldMeta> BuildAll()
        {
            var list = new List<SkillDefFieldMeta>
            {
                // ---- 身份 ----
                new SkillDefFieldMeta("skill_id", SkillDefValueType.String, "", SkillDefFieldRange.None, SkillDefControlKind.Text, "非基线形态（dd_custom_ 前缀）防撞"),
                new SkillDefFieldMeta("wuhun_id", SkillDefValueType.String, "", SkillDefFieldRange.None, SkillDefControlKind.Select, "武魂下拉"),
                // 共享引用（spec §2.3①）：哨兵 wuhun_id 时列引用的武魂 id 列表；值域/重复/自引用校验归 lint，
                // 元数据这里只声明类型与控件（Array + Text = 逗号/换行串编辑），不加 RangeSpec（避免造第二份值域真源）。
                new SkillDefFieldMeta("shared_for", SkillDefValueType.Array, "", SkillDefFieldRange.None, SkillDefControlKind.Text, "共享：引用的武魂 id 列表（英文逗号分隔）"),
                new SkillDefFieldMeta("type", SkillDefValueType.Enum, "active", SkillDefFieldRange.Enum(new[] { "active", "passive" }), SkillDefControlKind.Select),
                new SkillDefFieldMeta("school", SkillDefValueType.String, "", SkillDefFieldRange.Enum(SkillDefV3Wire.Schools), SkillDefControlKind.Select),
                new SkillDefFieldMeta("name", SkillDefValueType.String, "", SkillDefFieldRange.None, SkillDefControlKind.Text, "HUD 截 4 字提示"),
                new SkillDefFieldMeta("display_desc", SkillDefValueType.String, "", SkillDefFieldRange.None, SkillDefControlKind.Text, "自动描述可覆盖"),
                new SkillDefFieldMeta("desc_auto", SkillDefValueType.Bool, "true", SkillDefFieldRange.None, SkillDefControlKind.Toggle),
                new SkillDefFieldMeta("icon", SkillDefValueType.String, "", SkillDefFieldRange.None, SkillDefControlKind.Select, "图标下拉"),
                // ---- 获取 ----
                new SkillDefFieldMeta("acquire_mode", SkillDefValueType.Enum, "random", SkillDefFieldRange.Enum(new[] { "random", "fixed", "manual" }), SkillDefControlKind.Select),
                new SkillDefFieldMeta("min_ring", SkillDefValueType.Int, "1", SkillDefFieldRange.Ints(1, 9), SkillDefControlKind.Slider),
                new SkillDefFieldMeta("fixed_ring", SkillDefValueType.Int, "0", SkillDefFieldRange.Ints(0, 9), SkillDefControlKind.Slider, "0..9（0=非必定哨兵，≠7）"),
                // v3.2 第 4 步：年份门槛（线名词表单源 MonsterScalingRules.RingTierNames，禁另写名字数组）。
                // 缺省 0 = 十年（不限）零基线变化；词表外 lint 红（CheckEnumValue → REnumInvalid）。
                // 提示串手写（首项带「(不限)」口径，ToDisplay 派生不了）：与 RangeSpec.Allowed 逐位对齐
                // 由 MinYearFieldTests.Meta_RangeHint_MatchesAllowedColumns 锁定（段数 + 逐项包含）。
                new SkillDefFieldMeta("min_year", SkillDefValueType.Enum, "十年", SkillDefFieldRange.Enum(SkillDefV3Wire.MinYearNames), SkillDefControlKind.Select, "十年(不限)/百年/千年/万年/十万年/百万年"),
                new SkillDefFieldMeta("weight", SkillDefValueType.Float, "1", SkillDefFieldRange.MinOnly(0f), SkillDefControlKind.Number),
                // 变体组（spec §1.3①）：空 = 不分组；同组只授一个。值域无枚举（作者自由命名，作用域 = 单武魂池）。
                new SkillDefFieldMeta("variant_group", SkillDefValueType.String, "", SkillDefFieldRange.None, SkillDefControlKind.Text, "同组变体只授一个（空=不分组）"),
                // P2-9：随机元素开关（缺省 false = 旧行为）。语义 = 施放期从同组兄弟重掷元素类型，
                // 与 acquire_mode=random（授予期抽签）正交；组空/组内可用兄弟 <2 ⇒ 不掷（判据单源 SkillVariantRules.CanRoll）。
                new SkillDefFieldMeta("random_variant", SkillDefValueType.Bool, "false", SkillDefFieldRange.None, SkillDefControlKind.Toggle, "每次施放从同组随机取元素"),
                // 积分片 b（I2 甲/C6/R8）：加成项 6 选 1 + 设计年份。**三键均条件序列化**（缺省不写键）：
                // kind=None / points=0 / year=0 ⇒ 内置 1082 条序列化字节逐字节不变（哈希不变锁 C6）。
                // 派生行 boost_total **不在本表**（它不入 wire，只活在 ForgeFieldMetaTable 的自动行）。
                new SkillDefFieldMeta("boost_kind", SkillDefValueType.Enum, "none", SkillDefFieldRange.Enum(SkillBoostRules.WireNames), SkillDefControlKind.Select, "额外强化项 6 选 1（缺省 none = 不写键、零耗分）"),
                new SkillDefFieldMeta("boost_points", SkillDefValueType.Float, "0", SkillDefFieldRange.MinOnly(0f), SkillDefControlKind.Number, "投入积分数（积分点；只能由超限额外积分支付，R2 乙）"),
                // 验收登记（积分-b 收口 / A3）：over_absorb_year 本期**只落 wire + 引擎**（缺省 0 ⇒ 设计年份 = 槽原始上限 =
                // 满正常年份、零超限额外积分），**未进 ForgeFieldMetaTable / ForgePanelLayerMap**：面板年份输入框属控件新增，
                // 撞面板层映射锁/125 绑定字面锁 ⇒ 面板年份输入归积分-c 批，本期 wire+引擎就位。
                new SkillDefFieldMeta("over_absorb_year", SkillDefValueType.Int, "0", SkillDefFieldRange.MinOnly(0f), SkillDefControlKind.Number, "超限年份（0 = 没填 = 按这一档上限；区别于 min_year 必得位魂环下限/year_scale 年份曲线/fixed_ring）"),
                // ---- 组合 ----
                new SkillDefFieldMeta("targeting", SkillDefValueType.Enum, "self", SkillDefFieldRange.Enum(SkillV2Enums.TargetingNames), SkillDefControlKind.Select),
                new SkillDefFieldMeta("target_params", SkillDefValueType.Object, "{}", SkillDefFieldRange.None, SkillDefControlKind.Group, "参数面板"),
                new SkillDefFieldMeta("delivery", SkillDefValueType.Enum, "instant", SkillDefFieldRange.Enum(SkillV2Enums.DeliveryNames), SkillDefControlKind.Select),
                new SkillDefFieldMeta("delivery_params", SkillDefValueType.Object, "{}", SkillDefFieldRange.None, SkillDefControlKind.Group, "参数面板"),
                // melee-qi 挥砍释放：窗口四键的字段元数据（spec §5.3 范式：enum键=Select+词表单源，数值键=Number+MinOnly(0)）。
                // window_time / window_count 的**上限**（60 / 999）刻意不写进 RangeSpec（现有 Range 只有 MinOnly/Unit/Ints，
                // 没有「带上下界的浮点区间」工厂）：硬上限（60 秒 / 999 次）由本表 rangeHint 与语法层/lint 同口径展示，
                // 原 swing_launch 专属校验已随 R3b-2b 删；本表口径现服务 empower 窗口键（同一套词表）。
                // 与 empower.window_type / empower.repeat 同一套词表（SkillDefV3Wire），只是命名空间不同（delivery_params 域）。
                new SkillDefFieldMeta("delivery_params.window_type", SkillDefValueType.Enum, "either", SkillDefFieldRange.Enum(SkillDefV3Wire.WindowTypeNames), SkillDefControlKind.Select),
                new SkillDefFieldMeta("delivery_params.window_time", SkillDefValueType.Float, "0", SkillDefFieldRange.MinOnly(0f), SkillDefControlKind.Number, "0..60 秒（0=不限）"),
                new SkillDefFieldMeta("delivery_params.window_count", SkillDefValueType.Int, "0", SkillDefFieldRange.MinOnly(0f), SkillDefControlKind.Number, "0..999 次（0=不限）"),
                new SkillDefFieldMeta("delivery_params.repeat", SkillDefValueType.Enum, "refresh", SkillDefFieldRange.Enum(SkillDefV3Wire.RepeatModeNames), SkillDefControlKind.Select),
                new SkillDefFieldMeta("payloads", SkillDefValueType.Array, "[]", SkillDefFieldRange.None, SkillDefControlKind.Group, "效果块零件"),
                new SkillDefFieldMeta("special_handler", SkillDefValueType.Enum, "", SkillDefFieldRange.Enum(SkillV2Enums.SpecialHandlerNames), SkillDefControlKind.Select),
                // ---- 时序 ----
                new SkillDefFieldMeta("phase_hooks", SkillDefValueType.Array, "[]", SkillDefFieldRange.None, SkillDefControlKind.Group, string.Join("|", SkillDefV3Wire.PhaseHookPhases)),
                // ---- 消耗冷却 ----
                // C 平衡批 C3（2026-12-14，R-1 两表同改）：缺省从 0 抬到免费档顶（魂力 10 / CD 5），
                // 与 ForgeFieldMetaTable 的 cd/cost_spirit def 同批改；否则两份导出产物（schema.json / forge-schema.json）静默分叉。
                // 存档/解析零影响：SkillDefV3Json 读类字段初始值（CostSpirit=0f / Cd=0f），不读 FieldMeta.Default。
                new SkillDefFieldMeta("cost_spirit", SkillDefValueType.Float, "10", SkillDefFieldRange.MinOnly(0f), SkillDefControlKind.Number),
                new SkillDefFieldMeta("cost_stamina", SkillDefValueType.Float, "0", SkillDefFieldRange.MinOnly(0f), SkillDefControlKind.Number),
                new SkillDefFieldMeta("cost_hp", SkillDefValueType.Float, "0", SkillDefFieldRange.MinOnly(0f), SkillDefControlKind.Number),
                new SkillDefFieldMeta("cost_item", SkillDefValueType.Object, "{}", SkillDefFieldRange.None, SkillDefControlKind.Group, "prefab+count"),
                new SkillDefFieldMeta("cd", SkillDefValueType.Float, "5", SkillDefFieldRange.MinOnly(0f), SkillDefControlKind.Number),
                new SkillDefFieldMeta("cooldown_group", SkillDefValueType.String, "", SkillDefFieldRange.None, SkillDefControlKind.Text, "冷却组"),
                new SkillDefFieldMeta("charges", SkillDefValueType.Int, "1", SkillDefFieldRange.MinOnly(1f), SkillDefControlKind.Number),
                new SkillDefFieldMeta("gcd", SkillDefValueType.Bool, "false", SkillDefFieldRange.None, SkillDefControlKind.Toggle, "候选默认关"),
                // ---- 引导 ----
                new SkillDefFieldMeta("channel", SkillDefValueType.Object, "{}", SkillDefFieldRange.None, SkillDefControlKind.Group, "引导矩阵"),
                // ---- 演出 ----
                new SkillDefFieldMeta("anim_spec", SkillDefValueType.String, "", SkillDefFieldRange.None, SkillDefControlKind.Text, "动作编排"),
                new SkillDefFieldMeta("sound_key", SkillDefValueType.String, "", SkillDefFieldRange.None, SkillDefControlKind.Select, "音效下拉"),
                new SkillDefFieldMeta("volume", SkillDefValueType.Float, "1", SkillDefFieldRange.MinOnly(0f), SkillDefControlKind.Slider),
                new SkillDefFieldMeta("pitch", SkillDefValueType.Float, "1", SkillDefFieldRange.MinOnly(0f), SkillDefControlKind.Slider),
                new SkillDefFieldMeta("vfx_preset", SkillDefValueType.String, "", SkillDefFieldRange.None, SkillDefControlKind.Select, "VFX 预设下拉"),
                new SkillDefFieldMeta("vfx_color", SkillDefValueType.String, "", SkillDefFieldRange.None, SkillDefControlKind.Color, "#RRGGBB"),
                new SkillDefFieldMeta("vfx_scale", SkillDefValueType.Float, "1", SkillDefFieldRange.MinOnly(0f), SkillDefControlKind.Slider),
                // ---- 治理 ----
                new SkillDefFieldMeta("enabled", SkillDefValueType.Bool, "true", SkillDefFieldRange.None, SkillDefControlKind.Toggle),
                new SkillDefFieldMeta("author", SkillDefValueType.String, "", SkillDefFieldRange.None, SkillDefControlKind.Text, "作者"),
                // D26：设计者角色 ID（空=老定义全服共享；新保存由服务器写入，不入可编辑控件）
                new SkillDefFieldMeta("owner_id", SkillDefValueType.String, "", SkillDefFieldRange.None, SkillDefControlKind.Text, "设计者角色 ID（空=老定义全服共享；新保存由服务器写入）"),
                new SkillDefFieldMeta("def_version", SkillDefValueType.Int, "1", SkillDefFieldRange.MinOnly(1f), SkillDefControlKind.Number, ">=1（2=含被动效果容器）"),
                new SkillDefFieldMeta("clamp_profile", SkillDefValueType.String, "", SkillDefFieldRange.None, SkillDefControlKind.Select, "钳制档下拉"),
                // ---- 被动扩展 ----
                new SkillDefFieldMeta("mode", SkillDefValueType.Enum, "permanent", SkillDefFieldRange.Enum(SkillV2Enums.PassiveModeNames), SkillDefControlKind.Select),
                new SkillDefFieldMeta("trigger", SkillDefValueType.Enum, "none", SkillDefFieldRange.Enum(SkillV2Enums.PassiveTriggerNames), SkillDefControlKind.Select),
                // 触发几率（2026-12-23 尘拍板）：0~1 滑块 → 五档下拉（100%/75%/50%/25%/10%，wire 仍为 0~1 浮点串）。
                // 选项单源 = PassiveChanceTiers.Wires；数值界 [0,1] 保留（lint CheckRange 仍认 0.3 这类老数据非档位值）。
                new SkillDefFieldMeta("chance", SkillDefValueType.Float, "1", SkillDefFieldRange.NumericTiers(0f, 1f, PassiveChanceTiers.Wires), SkillDefControlKind.Select, "100%/75%/50%/25%/10%（老数据取最近档显示）"),
                new SkillDefFieldMeta("icd", SkillDefValueType.Float, "0", SkillDefFieldRange.MinOnly(0f), SkillDefControlKind.Number),
                // 被动效果容器（S1）：两个有序字符串字典走参数字典编辑器（Group），scope_tag 走 18 词下拉。
                // 值域单源 = PassiveDefParamRules（Group 控件本身不挂白名单，Options 只给 scope_tag）。
                new SkillDefFieldMeta("passive_effects", SkillDefValueType.Object, "{}", SkillDefFieldRange.None, SkillDefControlKind.Group, "效果槽位=数值（CSV effects 列；负值合法、0 非法）"),
                new SkillDefFieldMeta("passive_condition", SkillDefValueType.Object, "{}", SkillDefFieldRange.None, SkillDefControlKind.Group, "触发/光环条件（CSV condition 列；不收 chance/icd）"),
                new SkillDefFieldMeta("scope_tag", SkillDefValueType.String, "", SkillDefFieldRange.Enum(PassiveScopeTags.WireList), SkillDefControlKind.Select),
                // ---- V2 兼容 ----
                new SkillDefFieldMeta("slot", SkillDefValueType.Int, "0", SkillDefFieldRange.MinOnly(0f), SkillDefControlKind.Number, "槽位(≥0)"),
                new SkillDefFieldMeta("template_ref", SkillDefValueType.String, "", SkillDefFieldRange.None, SkillDefControlKind.Text, "模板引用"),
                new SkillDefFieldMeta("spirit_drain_per_sec", SkillDefValueType.Float, "0", SkillDefFieldRange.MinOnly(0f), SkillDefControlKind.Number),
                new SkillDefFieldMeta("dmg_scale", SkillDefValueType.Float, "1", SkillDefFieldRange.MinOnly(0f), SkillDefControlKind.Number),

                // ---- M8-04c 语义扩展（顶层） ----
                new SkillDefFieldMeta("weapon_filter", SkillDefValueType.Enum, "any", SkillDefFieldRange.Enum(SkillDefV3Wire.WeaponFilterNames), SkillDefControlKind.Select, "攻击触发源武器过滤"),
                new SkillDefFieldMeta("empower", SkillDefValueType.Object, "{}", SkillDefFieldRange.None, SkillDefControlKind.Group, "赋能状态机"),
                new SkillDefFieldMeta("true_body_variant", SkillDefValueType.Object, "{}", SkillDefFieldRange.None, SkillDefControlKind.Group, "真身态变体"),
                new SkillDefFieldMeta("control_dr", SkillDefValueType.Object, "{}", SkillDefFieldRange.None, SkillDefControlKind.Group, "控制递减（C32；默认关，关=旧行为；已实装）"),
                new SkillDefFieldMeta("finisher_window", SkillDefValueType.Object, "{}", SkillDefFieldRange.None, SkillDefControlKind.Group, "削韧处决窗口（G21；默认关，关=旧行为）"),
                new SkillDefFieldMeta("toggle", SkillDefValueType.Object, "{}", SkillDefFieldRange.None, SkillDefControlKind.Group, "开关技（G45；默认关，关=旧行为）"),

                // ---- 嵌套子字段（编辑器展开用） ----
                new SkillDefFieldMeta("weapon_filter.filter", SkillDefValueType.Enum, "any", SkillDefFieldRange.Enum(SkillDefV3Wire.WeaponFilterNames), SkillDefControlKind.Select),
                new SkillDefFieldMeta("weapon_filter.hands", SkillDefValueType.Enum, "any", SkillDefFieldRange.Enum(SkillWeaponFilterRules.HandsWireNames), SkillDefControlKind.Select, "单双手过滤（one=单手含火把/two=双手）"),
                new SkillDefFieldMeta("weapon_filter.skill_types", SkillDefValueType.String, "", SkillDefFieldRange.None, SkillDefControlKind.Text, "武器技能种类（10 词闭集逗号串（unarmed=徒手/爪击）：" + string.Join("/", SkillWeaponFilterRules.SkillTypeNames) + "）"),
                new SkillDefFieldMeta("empower.window_type", SkillDefValueType.Enum, "either", SkillDefFieldRange.Enum(SkillDefV3Wire.WindowTypeNames), SkillDefControlKind.Select),
                new SkillDefFieldMeta("empower.window_time", SkillDefValueType.Float, "0", SkillDefFieldRange.MinOnly(0f), SkillDefControlKind.Number),
                new SkillDefFieldMeta("empower.window_count", SkillDefValueType.Int, "0", SkillDefFieldRange.MinOnly(0f), SkillDefControlKind.Number),
                new SkillDefFieldMeta("empower.repeat", SkillDefValueType.Enum, "refresh", SkillDefFieldRange.Enum(SkillDefV3Wire.RepeatModeNames), SkillDefControlKind.Select),
                new SkillDefFieldMeta("empower.hit_radius", SkillDefValueType.Float, "0", new SkillDefFieldRange(0f, SkillEmpowerRules.HitRadiusMax, null, null), SkillDefControlKind.Number),
                // 弹射链：名数与半径（值域与消毒单源 = <see cref="SkillBounceRules"/> 的一对常量，禁在本行另写字面量 8/20）。
                // 两者都是「0 = 未声明 = 不弹射」哨兵（生效区间 1..上限），与上一行 hit_radius=0 同一范式。
                // 刻意不传 rangeHint（第 6 参）：传了会把「0..8」的区间显示换成一句人话，外放包 vocabulary 的区间列就失真了。
                new SkillDefFieldMeta("empower.bounce_count", SkillDefValueType.Int, "0", new SkillDefFieldRange(0f, SkillBounceRules.BounceCountMax, null, null), SkillDefControlKind.Number),
                new SkillDefFieldMeta("empower.bounce_radius", SkillDefValueType.Float, "0", new SkillDefFieldRange(0f, SkillBounceRules.BounceRadiusMax, null, null), SkillDefControlKind.Number),
                // B 波 B1：矿/石特攻倍率。值域与消毒单源 = <see cref="TerrainBonusRules"/> 的一对常量（禁在本行另写字面量 1/3）。
                new SkillDefFieldMeta("empower.terrain_mult", SkillDefValueType.Float, "1", new SkillDefFieldRange(TerrainBonusRules.MinTerrainMult, TerrainBonusRules.MaxTerrainMult, null, null), SkillDefControlKind.Number),
                // 瞄准型赋能：窗口期原版弹道追踪速率（度/秒）。值域单源 = SkillProjectileExtras.MaxHomingDegPerSec
                //（与技能弹道 delivery_params.homing 同一顶帽子，禁在本行另写字面量 720）。0 = 未声明 = 不追踪。
                new SkillDefFieldMeta("empower.homing", SkillDefValueType.Float, "0", new SkillDefFieldRange(0f, SkillProjectileExtras.MaxHomingDegPerSec, null, null), SkillDefControlKind.Number),
                new SkillDefFieldMeta("true_body_variant.enabled", SkillDefValueType.Bool, "false", SkillDefFieldRange.None, SkillDefControlKind.Toggle),
                new SkillDefFieldMeta("true_body_variant.payloads", SkillDefValueType.Array, "[]", SkillDefFieldRange.None, SkillDefControlKind.Group, "真身态效果覆盖"),
                new SkillDefFieldMeta("true_body_variant.delivery_params", SkillDefValueType.Object, "{}", SkillDefFieldRange.None, SkillDefControlKind.Group, "参数面板"),
                new SkillDefFieldMeta("true_body_variant.target_params", SkillDefValueType.Object, "{}", SkillDefFieldRange.None, SkillDefControlKind.Group, "参数面板"),
                new SkillDefFieldMeta("true_body_variant.vfx_preset", SkillDefValueType.String, "", SkillDefFieldRange.None, SkillDefControlKind.Select, "VFX 预设下拉"),
                new SkillDefFieldMeta("control_dr.enabled", SkillDefValueType.Bool, "false", SkillDefFieldRange.None, SkillDefControlKind.Toggle, "默认关（开=真递减/真免控）"),
                new SkillDefFieldMeta("control_dr.ratio", SkillDefValueType.Float, "0", SkillDefFieldRange.Unit(), SkillDefControlKind.Number, "半额档递减比 0..1（n=immune_at−1 那一档 ×1−ratio）"),
                new SkillDefFieldMeta("control_dr.window", SkillDefValueType.Float, "0", SkillDefFieldRange.MinOnly(0f), SkillDefControlKind.Number, "秒（0=不重置）"),
                new SkillDefFieldMeta("control_dr.immune_at", SkillDefValueType.Int, "0", SkillDefFieldRange.MinOnly(0f), SkillDefControlKind.Number, "第N次免控（0=永不）"),
                new SkillDefFieldMeta("finisher_window.enabled", SkillDefValueType.Bool, "false", SkillDefFieldRange.None, SkillDefControlKind.Toggle, "开关（false=旧行为）"),
                new SkillDefFieldMeta("finisher_window.trigger", SkillDefValueType.Enum, "staggered", SkillDefFieldRange.Enum(SkillDefV3Wire.FinisherTriggerNames), SkillDefControlKind.Select, "硬直/残血/任一"),
                new SkillDefFieldMeta("finisher_window.hp_threshold", SkillDefValueType.Float, "0.3", SkillDefFieldRange.Unit(), SkillDefControlKind.Number, "残血阈值比例 0..1（严格小于）"),
                new SkillDefFieldMeta("finisher_window.multiplier", SkillDefValueType.Float, "1", new SkillDefFieldRange(SkillFinisherRules.MultiplierMin, SkillFinisherRules.MultiplierMax, null, null), SkillDefControlKind.Number, "处决倍率（1=中性）"),
                new SkillDefFieldMeta("finisher_window.cost", SkillDefValueType.Float, "0", SkillDefFieldRange.MinOnly(0f), SkillDefControlKind.Number, "预算代价（只计预算，不进魂力）"),
                new SkillDefFieldMeta("finisher_window.execute", SkillDefValueType.Bool, "false", SkillDefFieldRange.None, SkillDefControlKind.Toggle, "低于阈值即死（Boss/精英/玩家免疫）"),
                // G24 连招窗口（combo_window）：本批 meta 行已随 legacy 退役批删除（R2 机制删 A：连招窗口规则/状态机/
                // 预算/lint 全链退役）。此处注释保留一句墓碑说明，防止后人按旧设计 §1.2 表把 7 子字段又补回来。
                // G45 开关技（C0）：六子字段与设计 §2.1 表逐字对齐。drain_resource **复用** SkillResourceVocabulary
                // 三词表（hp/spirit/stamina，与 heal_resource:resource= 同一真源，禁第二套）；off_cd_ratio 值域 [0,1]
                // 只声明端点，越界脏值的钳制归 C1 SkillToggleRules.ClampOffCdRatio（同 finisher multiplier 口径）。
                new SkillDefFieldMeta("toggle.enabled", SkillDefValueType.Bool, "false", SkillDefFieldRange.None, SkillDefControlKind.Toggle, "开关（false=旧行为）"),
                new SkillDefFieldMeta("toggle.drain_per_sec", SkillDefValueType.Float, "0", SkillDefFieldRange.MinOnly(0f), SkillDefControlKind.Number, "持续消耗（点/秒；0=无）"),
                new SkillDefFieldMeta("toggle.drain_resource", SkillDefValueType.Enum, "spirit", SkillDefFieldRange.Enum(SkillResourceVocabulary.Names), SkillDefControlKind.Select, "持续消耗的资源维"),
                new SkillDefFieldMeta("toggle.max_duration", SkillDefValueType.Float, "0", SkillDefFieldRange.MinOnly(0f), SkillDefControlKind.Number, "最长维持秒数（0=不限）"),
                new SkillDefFieldMeta("toggle.min_on", SkillDefValueType.Float, "0", SkillDefFieldRange.MinOnly(0f), SkillDefControlKind.Number, "最短维持秒数（0=旧行为：0.4s 可关、1s 才退 CD）"),
                new SkillDefFieldMeta("toggle.off_cd_ratio", SkillDefValueType.Float, "0", SkillDefFieldRange.Unit(), SkillDefControlKind.Number, "关闭退剩余 CD 的比例 0..1（0=不退）（已废弃：开关技冷却已改为结束时才进，此值运行期不再生效）"),
                new SkillDefFieldMeta("toggle.off_payloads", SkillDefValueType.Array, "[]", SkillDefFieldRange.None, SkillDefControlKind.Group, "关闭时效果"),

                // G26 资源互换：from/to 复用 SkillResourceVocabulary 三词单源（同 toggle.drain_resource，禁第二套）；
                // ratio 只声明设计端点 [0.1,10]，越界/脏值的钳制归 Core SkillResourceConvertRules（同 toggle.off_cd_ratio 口径）。

                // ---- 嵌套子字段（原有，保持不动） ----
                new SkillDefFieldMeta("cost_item.prefab", SkillDefValueType.String, "", SkillDefFieldRange.None, SkillDefControlKind.Select, "prefab 下拉"),
                new SkillDefFieldMeta("cost_item.count", SkillDefValueType.Int, "0", SkillDefFieldRange.MinOnly(0f), SkillDefControlKind.Number),
                new SkillDefFieldMeta("channel.duration", SkillDefValueType.Float, "0", SkillDefFieldRange.MinOnly(0f), SkillDefControlKind.Number),
                new SkillDefFieldMeta("channel.min", SkillDefValueType.Float, "0", SkillDefFieldRange.MinOnly(0f), SkillDefControlKind.Number),
                new SkillDefFieldMeta("channel.move_policy", SkillDefValueType.Enum, "locked", SkillDefFieldRange.Enum(new[] { "locked", "slow", "free" }), SkillDefControlKind.Select),
                new SkillDefFieldMeta("channel.move_slow_mult", SkillDefValueType.Float, "0", SkillDefFieldRange.Unit(), SkillDefControlKind.Slider, "0..1（0=未设置）"),
                new SkillDefFieldMeta("channel.turn_policy", SkillDefValueType.Enum, "none", SkillDefFieldRange.Enum(new[] { "none", "slow", "free" }), SkillDefControlKind.Select, "转向策略"),
                new SkillDefFieldMeta("channel.release_mode", SkillDefValueType.Enum, "on_release", SkillDefFieldRange.Enum(new[] { "on_release", "on_complete", "either" }), SkillDefControlKind.Select, "松手结算/撑满才释放"),
                new SkillDefFieldMeta("channel.release_on_interrupt", SkillDefValueType.Bool, "false", SkillDefFieldRange.None, SkillDefControlKind.Toggle),
                new SkillDefFieldMeta("channel.drain.kind", SkillDefValueType.Enum, "linear", SkillDefFieldRange.Enum(SkillDefV3Wire.CurveKindNames), SkillDefControlKind.Select),
                new SkillDefFieldMeta("channel.drain.rate", SkillDefValueType.Float, "0", SkillDefFieldRange.MinOnly(0f), SkillDefControlKind.Number),
                new SkillDefFieldMeta("channel.drain.cap", SkillDefValueType.Float, "0", SkillDefFieldRange.MinOnly(0f), SkillDefControlKind.Number, "封顶值（0=不限）"),
                new SkillDefFieldMeta("phase_hooks[].phase", SkillDefValueType.Enum, "cast", SkillDefFieldRange.Enum(SkillDefV3Wire.PhaseHookPhases), SkillDefControlKind.Select),
                new SkillDefFieldMeta("phase_hooks[].delay", SkillDefValueType.Float, "0", SkillDefFieldRange.MinOnly(0f), SkillDefControlKind.Number),
                new SkillDefFieldMeta("phase_hooks[].tick_interval", SkillDefValueType.Float, "0", SkillDefFieldRange.MinOnly(0f), SkillDefControlKind.Number)
            };

            // payload 子字段（payloads[] / empower.attack_payload / empty_cast.fallback / toggle.off_payloads 四处复用，消 Shotgun Surgery）
            AddPayloadSubfields(list, "payloads[]");
            AddPayloadSubfields(list, "empower.attack_payload");
            AddPayloadSubfields(list, "toggle.off_payloads");

            return list;
        }

        /// <summary>
        /// 追加一组 payload 子字段控件元数据（kind/params/scale_by_channel/nested/perf_budget/condition），
        /// 供 payloads[] / empower.attack_payload / empty_cast.fallback / toggle.off_payloads 四处复用，消 Shotgun Surgery。
        /// </summary>
        private static void AddPayloadSubfields(List<SkillDefFieldMeta> list, string prefix)
        {
            list.Add(new SkillDefFieldMeta(prefix + ".kind", SkillDefValueType.Enum, "damage", SkillDefFieldRange.Enum(SkillV2Enums.PayloadKindNames), SkillDefControlKind.Select));
            list.Add(new SkillDefFieldMeta(prefix + ".params", SkillDefValueType.Object, "{}", SkillDefFieldRange.None, SkillDefControlKind.Group, "参数面板"));
            list.Add(new SkillDefFieldMeta(prefix + ".scale_by_channel.kind", SkillDefValueType.Enum, "linear", SkillDefFieldRange.Enum(SkillDefV3Wire.CurveKindNames), SkillDefControlKind.Select));
            list.Add(new SkillDefFieldMeta(prefix + ".scale_by_channel.rate", SkillDefValueType.Float, "0", SkillDefFieldRange.MinOnly(0f), SkillDefControlKind.Number));
            list.Add(new SkillDefFieldMeta(prefix + ".scale_by_channel.cap", SkillDefValueType.Float, "0", SkillDefFieldRange.MinOnly(0f), SkillDefControlKind.Number, "封顶值（0=不限）"));
            list.Add(new SkillDefFieldMeta(prefix + ".nested.skill_id", SkillDefValueType.String, "", SkillDefFieldRange.None, SkillDefControlKind.Text));
            list.Add(new SkillDefFieldMeta(prefix + ".nested.max_depth", SkillDefValueType.Int, "2", SkillDefFieldRange.Ints(0, 2), SkillDefControlKind.Slider, "≤2"));
            list.Add(new SkillDefFieldMeta(prefix + ".nested.disallow_cycles", SkillDefValueType.Bool, "true", SkillDefFieldRange.None, SkillDefControlKind.Toggle));
            list.Add(new SkillDefFieldMeta(prefix + ".nested.perf_budget", SkillDefValueType.Float, "0", SkillDefFieldRange.MinOnly(0f), SkillDefControlKind.Number));
            list.Add(new SkillDefFieldMeta(prefix + ".condition.kind", SkillDefValueType.Enum, "status_effect", SkillDefFieldRange.Enum(SkillDefV3Wire.ConditionKindNames), SkillDefControlKind.Select));
            list.Add(new SkillDefFieldMeta(prefix + ".condition.negate", SkillDefValueType.Bool, "false", SkillDefFieldRange.None, SkillDefControlKind.Toggle));
            list.Add(new SkillDefFieldMeta(prefix + ".condition.params", SkillDefValueType.Object, "{}", SkillDefFieldRange.None, SkillDefControlKind.Group, "条件参数"));
        }

        private static Dictionary<string, SkillDefFieldMeta> BuildIndex()
        {
            var map = new Dictionary<string, SkillDefFieldMeta>(StringComparer.Ordinal);
            foreach (var meta in All)
            {
                if (string.IsNullOrEmpty(meta.Field)) continue;
                map[meta.Field] = meta;
            }
            return map;
        }
    }
}
