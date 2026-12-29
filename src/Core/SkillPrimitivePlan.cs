using System;
using System.Collections.Generic;
using System.Globalization;

namespace DouluoDalu
{
    // ============================================================================================
    // 原语执行计划：把 ActiveSkillRowV2（`|`-CSV 的一行）编译成不可变的强类型计划。
    // 纯核心层：零 Unity / BepInEx / Harmony / Jotunn 引用，xUnit 可直接编译并断言。
    // 编译期一次性做完「白名单 + 必需键 + 符号词表」全部校验，运行期不再做字符串判断。
    // ============================================================================================

    /// <summary>
    /// 选敌计划。只保存「本 targeting 真正会读」的键——白名单是全局放行的，但语义必须收敛：
    /// `enemy_cone` 只读 `angle` + `range`（旧行写的 `radius` 合法却不参与选敌，避免出现两种解释；
    /// 2026-12-04 伤害范围可视化波次 G1/D1a 已把基线 63 行 `radius=` 定谳为 `range=`，遗留自造行仍可写 radius 但同样被忽略）。
    /// </summary>
    public sealed class TargetingPlan
    {
        /// <summary>选敌形态。</summary>
        public readonly SkillTargeting Kind;

        /// <summary>半径（`allies_radius` / `enemy_circle_self` / `enemy_circle_point` / `world_terrain`）；0 = 不适用。</summary>
        public readonly float Radius;

        /// <summary>扇形总张角（度）；`enemy_cone` 用它，`enemy_front_single` 可选。</summary>
        public readonly float Angle;

        /// <summary>`angle` 是否被显式声明（未声明时只有「在正前方」这一个约束）。</summary>
        public readonly bool HasAngle;

        /// <summary>射程；0 = 不限制（`enemy_cone` 缺省不限距离）。</summary>
        public readonly float Range;

        /// <summary>直线长度（`enemy_line`）。</summary>
        public readonly float Length;

        /// <summary>直线宽度（`enemy_line`）；缺省 <see cref="SkillTargetQuery.DefaultLineWidth"/>。</summary>
        public readonly float Width;

        // ---------- M8-06 扩展（全部缺省 = 旧行为；未声明时逐字段等于构造前的历史计划） ----------

        /// <summary>圆域中心点三态（`center`）。</summary>
        public readonly SkillTargetCenterMode Center;
        /// <summary>目标优先排序策略（`sort_by`，G38）。</summary>
        public readonly SkillTargetSort SortBy;
        /// <summary>生物类别过滤（`creature_filter`，含 G6 驯服第三类）。</summary>
        public readonly SkillTargetFilter CreatureFilter;
        /// <summary>含玩家开关（`include_players`）。</summary>
        public readonly SkillPlayerFilter IncludePlayers;
        /// <summary>`line_of_sight=1` ⇒ 视线遇隔即不选。</summary>
        public readonly bool LineOfSight;
        /// <summary>`map_point=1` ⇒ 点选圆心优先取地图选点（G1；UI 交互归 21 单）。</summary>
        public readonly bool MapPoint;
        /// <summary>选目标时机（`targeting_phase`，G5/D10）。</summary>
        public readonly SkillTargetingPhase TargetingPhase;
        /// <summary>超距行为（`over_range`，G14③）。</summary>
        public readonly SkillOverRangeMode OverRange;
        /// <summary>`over_range` 是否被显式声明（未声明 = 旧行为）。</summary>
        public readonly bool HasOverRange;

        /// <summary>
        /// 带 06 扩展选项的构造。`options == null` ⇒ 旧行为（所有扩展字段取缺省值）。
        /// </summary>
        public TargetingPlan(
            SkillTargeting kind,
            float radius,
            float angle,
            bool hasAngle,
            float range,
            float length,
            float width,
            TargetingOptions options = null)
        {
            Kind = kind;
            Radius = radius;
            Angle = angle;
            HasAngle = hasAngle;
            Range = range;
            Length = length;
            Width = width;

            TargetingOptions o = options ?? TargetingOptions.Legacy;
            Center = o.Center;
            SortBy = o.SortBy;
            CreatureFilter = o.CreatureFilter;
            IncludePlayers = o.IncludePlayers;
            LineOfSight = o.LineOfSight;
            MapPoint = o.MapPoint;
            TargetingPhase = o.TargetingPhase;
            OverRange = o.OverRange;
            HasOverRange = o.HasOverRange;
        }

        /// <summary>`line_of_sight=1`。</summary>
        public bool UsesLineOfSight { get { return LineOfSight; } }

        /// <summary>形态是否属点选类（`enemy_circle_point` / `world_terrain`）。</summary>
        public bool IsPointSelected
        {
            get { return Kind == SkillTargeting.EnemyCirclePoint || Kind == SkillTargeting.WorldTerrain; }
        }

        /// <summary>`world_terrain` 不做角色选敌，只交出球形查询的中心与半径。</summary>
        public bool IsSphereQuery { get { return Kind == SkillTargeting.WorldTerrain; } }

        /// <summary>
        /// refine#6 P1-#3：`targeting_phase`（选目标时机）的**投送形态单源表**——只有持续引导
        /// （`channel_hold`）在引导期每 tick 重查目标，「施放快照 / 引导开始 / 释放重查」才有区别；
        /// 瞬时/弹道/位移/持续域/多段/连锁/反应窗/赋能都是一次性选目标，写 release 或 channel_start 零差异。
        /// lint 黄字（YTargetingPhaseNotConsumedByShape）与将来接线都读这一张表，别各写一份。
        /// </summary>
        public static bool ConsumesTargetingPhase(SkillDelivery delivery)
        {
            return delivery == SkillDelivery.ChannelHold;
        }
    }

    /// <summary>
    /// 选敌计划的 06 扩展选项（内径/中心/排序/过滤/视线/高度/准星/地图/时机/超距/环境）。
    /// 编译期一次性构造完成，字段只读；<see cref="Legacy"/> = 全部缺省 = 旧行为。
    /// </summary>
    public sealed class TargetingOptions
    {
        public static readonly TargetingOptions Legacy = new TargetingOptions();

        public readonly SkillTargetCenterMode Center;
        public readonly SkillTargetSort SortBy;
        public readonly SkillTargetFilter CreatureFilter;
        public readonly SkillPlayerFilter IncludePlayers;
        public readonly bool LineOfSight;
        public readonly bool MapPoint;
        public readonly SkillTargetingPhase TargetingPhase;
        public readonly SkillOverRangeMode OverRange;
        public readonly bool HasOverRange;

        public TargetingOptions(
            SkillTargetCenterMode center = SkillTargetCenterMode.Legacy,
            SkillTargetSort sortBy = SkillTargetSort.Nearest,
            SkillTargetFilter creatureFilter = SkillTargetFilter.Auto,
            SkillPlayerFilter includePlayers = SkillPlayerFilter.Auto,
            bool lineOfSight = false,
            bool mapPoint = false,
            SkillTargetingPhase targetingPhase = SkillTargetingPhase.Unspecified,
            SkillOverRangeMode overRange = SkillOverRangeMode.Clamp,
            bool hasOverRange = false)
        {
            Center = center;
            SortBy = sortBy;
            CreatureFilter = creatureFilter;
            IncludePlayers = includePlayers;
            LineOfSight = lineOfSight;
            MapPoint = mapPoint;
            TargetingPhase = targetingPhase;
            OverRange = overRange;
            HasOverRange = hasOverRange;
        }

        /// <summary>是否为缺省态（全扩展键未声明 = 旧行为）。</summary>
        public bool IsLegacy
        {
            get
            {
                if (Center != SkillTargetCenterMode.Legacy) return false;
                if (SortBy != SkillTargetSort.Nearest) return false;
                if (CreatureFilter != SkillTargetFilter.Auto) return false;
                if (IncludePlayers != SkillPlayerFilter.Auto) return false;
                if (LineOfSight) return false;
                if (MapPoint) return false;
                if (TargetingPhase != SkillTargetingPhase.Unspecified) return false;
                if (HasOverRange) return false;
                return true;
            }
        }
    }

    /// <summary>
    /// 投送计划。通用数值（Count / Interval / Duration / ...）原样保留，
    /// 再按投送形态收敛出强类型别名（ChannelDuration / ...），宿主只读别名。
    /// </summary>
    public sealed class DeliveryPlan
    {
        public readonly SkillDelivery Kind;

        /// <summary>`count`：散射弹数 / 连锁跳数 / 多段段数。</summary>
        public readonly int Count;
        /// <summary>`interval`：段间 / 跳间 / 脉冲间隔。</summary>
        public readonly float Interval;
        /// <summary>`duration`：持续域存活时长 / 引导最长维持。</summary>
        public readonly float Duration;
        /// <summary>`speed`：弹道速度。</summary>
        public readonly float Speed;
        /// <summary>`distance`：弹道射程 / 冲刺距离。</summary>
        public readonly float Distance;
        /// <summary>`radius`：命中半径 / 溅射半径 / 搜索半径。</summary>
        public readonly float Radius;
        /// <summary>`delay`：首段延时。</summary>
        public readonly float Delay;
        /// <summary>`charges`：可消耗次数（`reactive_window`）。</summary>
        public readonly int Charges;
        /// <summary>`window`：反应窗口秒数（`reactive_window`）。</summary>
        public readonly float Window;

        /// <summary>`lock_move=1` ⇒ 引导期间锁移动；只有 `channel_hold` 会读。</summary>
        public readonly bool LockMove;
        // 片 4c-1 / Q19 乙：`inverse_target_scale` 字段已整条退役（反比缩放恒 1.0），
        // 引导倍率唯一入口是 SkillDamageScaling.ChannelTargetScale。
        // 退役批 R3a：delivery 级 `pattern` / `spread_deg` 两键的运行期消费面已删（不使用 pile，v4 0 行；
        // 语法白名单暂留口，真删归 R4 CSV 改写批）。
        /// <summary>`trigger_on_enter=1` ⇒ 持续域为踩踏陷阱模式（进入触发）。</summary>
        public readonly bool TriggerOnEnter;
        /// <summary>脉冲/命中间隔：`persistent_zone` 优先 `tick_interval`，回退 `interval`；`channel_hold` 读 `interval`。</summary>
        public readonly float TickInterval;
        /// <summary>`window` 的强类型别名（反应窗口）。</summary>
        public readonly float ReactiveWindow;
        /// <summary>`distance` 的强类型别名（冲刺距离）。</summary>
        public readonly float DashDistance;
        /// <summary>`count` 的强类型别名（连锁跳数）。</summary>
        public readonly int ChainCount;
        /// <summary>`duration` 的强类型别名（引导最长维持）。</summary>
        public readonly float ChannelDuration;
        /// <summary>`splash_radius`：溅射半径；0 = 未声明。</summary>
        public readonly float SplashRadius;
        /// <summary>`pierce=1` ⇒ 命中后不销毁，可贯穿。</summary>
        public readonly bool Pierce;
        /// <summary>原始 `delivery_params` 文本（供扩展钩子解析补充参数）。</summary>
        public readonly string RawParams;

        /// <summary>
        /// 片 B6-a（乙案 M1）：本投送是否**受击触发**（受击回到触发层，不再占 delivery 枚举槽）。
        /// <para>判据单源（本字段构造时计算一次）：</para>
        /// <para>· <c>Kind == ReactiveWindow</c> ⇒ true（**legacy 双轨**：旧用户库仍写 delivery="reactive_window"，
        ///   C2 保留枚举值禁硬删；缺省 on_block + instant 载体语义）；</para>
        /// <para>· 或 `delivery_params.reactive_window == "1"`（新行：载体归作者 delivery.kind）。
        ///   **但 empower 除外**：片 B6-c（O1）的运行时兜底 —— 语法层已把 `empower + 修饰键` 整条拒收
        ///   （`IsReactiveModifierOnlySet` 只对 instant 开例外），这里再挡一次是防「直构定义/绕过语法层」
        ///   走到 ⑨ 施放分派桥：empower 带标记时仍应走赋能态，绝不能被当成受击窗口。</para>
        /// <para>消费点（B6-a）：`SkillPrimitiveRunner` 的施放分派桥（C3：B6-a/B6-b 过渡期走旧折叠路径，
        /// 一桥双轨）；B6-b 接上真正受击钩子后改读实时投送计划。</para>
        /// </summary>
        public readonly bool IsReactive;

        /// <summary>
        /// 模块组装化批 B2：本投送是否**引导（按住）触发**（引导回到触发层，不再占 delivery 枚举槽；与片 B6-a 受击同构）。
        /// <para>· <c>Kind == ChannelHold</c> ⇒ true（legacy 双轨：旧库仍写 delivery="channel_hold"，无载体、逐脉冲直结算）；</para>
        /// <para>· 或 `delivery_params.channel_hold == "1"`（新行：载体归作者 delivery.kind，如 projectile ⇒ 逐 tick 齐射）；</para>
        /// <para>· empower 除外（同上，防直构定义被引导桥劫持）。</para>
        /// <para>消费点：① <c>SkillPrimitiveRunner</c> 的施放分派桥（switch 前，同 IsReactive 先例）；
        /// ② 施放期表现守卫（引导技由 <c>DdPrimitiveChannel</c> 统一播循环动画，不再叠一次性施放表现）。</para>
        /// </summary>
        public readonly bool IsChannel;

        /// <summary>
        /// 模块组装化批 B3：`delivery_params.guide_orbit == "1"`（引导期投射物绕身）——**纯视觉**开关。
        /// <para>只有「引导 + 载体 = projectile」这一组合能落地（语法层/meta 两级条件）；运行期消费点 =
        /// <see cref="SkillOrbitVisualRules.IsEnabled"/>，由 <c>DdPrimitiveChannel</c> 起环绕生成器。</para>
        /// <para>零 gameplay 影响：伤害/命中/派发一律不看本字段（负控锁钉死）。</para>
        /// </summary>
        public readonly bool GuideOrbit;

        /// <summary>
        /// 模块组装化批 B3：环绕朝向（`delivery_params.orbit_facing`；缺键 / 脏值 ⇒ `down`，单源 = SkillChannelCarrierRules.OrbitFacingDefault）。
        /// 词表/解析单源 = <see cref="SkillChannelCarrierRules.ReadOrbitFacing"/>；纯视觉，零 gameplay 影响。
        /// </summary>
        public readonly SkillOrbitFacingMode OrbitFacing;

        /// <summary>
        /// D22/F10：`delivery_params.charge_release == "1"`（引导蓄力齐放）。
        /// <para>为 true 时引导期间 <c>DdPrimitiveChannel</c> 照常逐拍照扣魂 / 重查目标，但**不发弹**，
        /// 而是把已蓄把数累计（上限 = <see cref="OrbitVolleyRules.MaxVolleyCount"/>，规则单源
        /// <see cref="SkillChargeReleaseRules"/>）；松手 / 到期 / 魂力耗尽结算时一次齐放（<c>OnRelease</c>）。</para>
        /// <para>读侧只认字面 "1"（与 guide_orbit / channel_hold 同口径）。</para>
        /// </summary>
        public readonly bool ChargeRelease;

        /// <summary>
        /// 片 B6-a：受击触发时机（`delivery_params.hit_timing`；缺键 / legacy 行 ⇒ `OnBlock`）。
        /// 词表与解析单源 = `SkillReactiveRules.TryParseHitTiming / ReadHitTiming`（语法层同一张表）。
        /// B6-a 只上报（不改行为）；B6-b 的钩子按本字段分派 on_block / on_damage 插入点。
        /// </summary>
        public readonly SkillHitTiming HitTiming;
        /// <summary>是否显式声明了 `mode`（别名 `traversal_mode` 已于退役批·R2b 删除）。</summary>
        public readonly bool HasTraversalMode;
        /// <summary>解析后的安全位移模式（当 <see cref="HasTraversalMode"/> 为 true 时有效）。</summary>
        public readonly SpecialTraversalMode TraversalMode;

        /// <summary>
        /// 片 4c-3（A-new-2 方案 a 的运行期读侧）：本投送是否带 `toggle_origin=1` 隐藏标记键
        /// （= 该行是 v3 开关技迁移来的，开关期由 zone 层/钩子承载）。
        /// <para>读点单一：生成域（<c>DdPersistentZone</c>）与9 条独占钩子按它决定是否喂域活性账本；
        /// 原 16 非 toggle zone 行不带此键 ⇒ 不喂（正常 duration 域不需要 toggle 活性）。</para>
        /// <para>值域/键名单源：<see cref="SkillParamRules.ToggleOriginParamKey"/> + <see cref="SkillParamRules.ReadsFlagToken"/>。</para>
        /// </summary>
        public readonly bool ToggleOrigin;

        /// <summary>
        /// 区域跟随恢复批（zone-follow，2026-12-20 尘拍板 · 方案 A）：`follow_caster=1` ⇒ 持续域每帧贴施法者位置
        ///（DdPersistentZone.Update 全贴：含 Y、无平滑插值）；只有 `persistent_zone` 读。
        /// <para>计划层已归一（§4.6）：`IsFlagOn(map, "follow_caster") && ZoneFollowRules.CanFollow(targeting)` ⇒
        /// 远程选点（enemy_circle_point）恒 false（与 lint 红码 remote_point_follow_forbidden 同判据，旧分享码/手改存档带入也归一）。</para>
        /// </summary>
        public readonly bool FollowCaster;

        /// <summary>
        /// 片 4c-1（B8）：持续域每秒扣除**上限的百分比**（43 行数据 + 工坊死键 `drain_stamina_pct`）。
        /// <para>单位 = %/秒（0~10）；0 = 不扣。legacy 退役批·R3b 起旧定值通道
        /// `delivery_params.drain_per_sec` 机制已删（v4 零行），域扣租只有本三键一条路。</para>
        /// <para>不随年份/质量缩放（百分比是作者语义）；运行期消费点 = DdPersistentZone 的每秒扣租段，
        /// 结算数学单源 <see cref="SkillZoneDrainRules.PerSecond"/>，付费能力判据单源
        /// <see cref="SkillZoneDrainRules.CanAfford"/>（hp 维必须留 <see cref="SkillCostRules.MinHpRemain"/>）。</para>
        /// </summary>
        public readonly float DrainSpiritPct;
        public readonly float DrainHpPct;
        public readonly float DrainStaminaPct;

        /// <summary>
        /// C 波 S1（C10）：`block_stun` 弹反眩晕秒数（只有 `reactive_window` 会读）；**0 = 未声明 = 旧行为**。
        /// 键名单源 <see cref="SkillReactiveRules.BlockStunKey"/>；写入点 = `SkillPayloadExecutor.ApplyReactiveWindow`
        /// （经 <see cref="SkillReactiveRules.BuildRequests"/> 落成账本条目），并由宿主弹反分支消费。
        /// **不随年份/质量缩放**（`RescaleDelivery` 原值承接）：硬控时长吃曲线会在高年悄悄破
        /// <see cref="SkillReactiveRules.MaxBlockStunSeconds"/> 上限，作者写的值应当就是端内看到的秒数。
        /// </summary>
        public readonly float BlockStun;

        public DeliveryPlan(
            SkillDelivery kind,
            int count,
            float interval,
            float duration,
            float speed,
            float distance,
            float radius,
            float delay,
            int charges,
            float window,
            bool lockMove,
            bool triggerOnEnter,
            float tickInterval,
            float splashRadius,
            bool pierce,
            string rawParams = "",
            bool hasTraversalMode = false,
            SpecialTraversalMode traversalMode = SpecialTraversalMode.SkyDive,
            float blockStun = 0f,
            // 片 4c-1（B8）：drain pct 三键最后追加（带缺省 ⇒ 既有直构点零改）。
            float drainSpiritPct = 0f,
            float drainHpPct = 0f,
            float drainStaminaPct = 0f,
            // 区域跟随恢复批（zone-follow）：尾部追加（带缺省 ⇒ 既有直构点零改）。
            bool followCaster = false)
        {
            Kind = kind;
            Count = count;
            Interval = interval;
            Duration = duration;
            Speed = speed;
            Distance = distance;
            Radius = radius;
            Delay = delay;
            Charges = charges;
            Window = window;
            LockMove = lockMove;

            TriggerOnEnter = triggerOnEnter;
            TickInterval = tickInterval;

            SplashRadius = splashRadius;
            Pierce = pierce;
            RawParams = rawParams ?? "";
            // 片 B6-a（乙案 M1）：受击判别一手计算（不走外部再传参）：
            //   · legacy Kind==ReactiveWindow ⇒ true（C2 双轨保留；否则旧库运行期不触发）；
            //   · 新行 reactive_window 修饰键 =="1"（ReadsFlagToken 只认字面 "1"，与 toggle_origin 同口径）；
            //   · empower 排除（片 B6-c O1 运行时兜底：语法层已拒，此处防直构定义被 ⑨ 桥劫持）。
            IsReactive = kind == SkillDelivery.ReactiveWindow
                         || (kind != SkillDelivery.Empower
                             && SkillParamRules.ReadsFlagToken(RawParams, SkillReactiveRules.ReactiveWindowParamKey));
            // 模块组装化批 B2：引导 = 触发层（与受击同构）。判据：
            //   · legacy Kind==ChannelHold ⇒ true（旧库/旧 CSV 双轨保留）；
            //   · 或 delivery_params.channel_hold=="1"（新行：载体归作者 delivery.kind，如 projectile）；
            //   · empower 排除（同受击侧 O1：赋能不发射载荷，引导语义无意义）。
            // 读侧只认字面 "1"（SkillParamRules.ReadsFlagToken）；定义侧孪生 = SkillChannelCarrierRules.IsChannelRow。
            IsChannel = kind == SkillDelivery.ChannelHold
                        || (kind != SkillDelivery.Empower
                            && SkillParamRules.ReadsFlagToken(RawParams, SkillChannelCarrierRules.ChannelHoldParamKey));
            HitTiming = SkillReactiveRules.ReadHitTiming(RawParams);
            // 模块组装化批 B3：环绕视觉两键（纯表现；引导判别已在上面算好，此处不再叠条件——
            // 「要不要画」的统一判据是 SkillOrbitVisualRules.IsEnabled，免得两处各拼一份）。
            // 读侧只认字面 "1"（SkillParamRules.ReadsFlagToken，与 channel_hold / toggle_origin 同口径）。
            GuideOrbit = SkillParamRules.ReadsFlagToken(RawParams, SkillChannelCarrierRules.GuideOrbitParamKey);
            OrbitFacing = ReadOrbitFacingMode(RawParams);
            ChargeRelease = SkillParamRules.ReadsFlagToken(RawParams, SkillChannelCarrierRules.ChargeReleaseParamKey);
            ToggleOrigin = SkillParamRules.ReadsFlagToken(RawParams, SkillParamRules.ToggleOriginParamKey);
            HasTraversalMode = hasTraversalMode;
            TraversalMode = traversalMode;
            BlockStun = blockStun;
            DrainSpiritPct = drainSpiritPct;
            DrainHpPct = drainHpPct;
            DrainStaminaPct = drainStaminaPct;
            FollowCaster = followCaster;

            ReactiveWindow = window;
            DashDistance = distance;
            ChainCount = count;
            ChannelDuration = duration;
        }

        /// <summary>
        /// 环绕朝向原文 → 强类型朝向模式。
        /// <para>**本函数没有失败态**：词表与缺省值单源 = <see cref="SkillChannelCarrierRules.ReadOrbitFacing"/>——
        /// 它恒返回四值闭集里的规范化 wire（缺键 / 脏值 ⇒ <see cref="SkillChannelCarrierRules.OrbitFacingDefault"/> = `down`），
        /// 而 <see cref="SkillOrbitVisualRules.TryResolveFacing"/> 对该闭集恒真。</para>
        /// <para>因此这里**不写**「解析失败 ⇒ 某个值」的分支：旧写法的不可达兜底写的是 `aim`，与缺省 `down` 自相矛盾，
        /// 读者会以为「缺键真的会走 aim」（B4 随 B3 文档债一并清，行为零变化）。</para>
        /// </summary>
        private static SkillOrbitFacingMode ReadOrbitFacingMode(string rawParams)
        {
            SkillOrbitFacingMode mode;
            SkillOrbitVisualRules.TryResolveFacing(SkillChannelCarrierRules.ReadOrbitFacing(rawParams), out mode);
            return mode;
        }
    }

    /// <summary>
    /// 效果负载计划：数值原样保留，符号键（`stat` / `stat2` / `flag` / `resource` / `type`）
    /// 在编译期就翻译成闭集枚举，运行期不再碰字符串词表。
    /// </summary>
    public sealed class PayloadPlan
    {
        public readonly SkillPayloadKind Kind;

        public readonly float Scale;
        public readonly float Ratio;
        public readonly float Amount;
        public readonly float Duration;
        public readonly float Interval;
        public readonly float Radius;
        public readonly float Value;
        public readonly float Cooldown;
        public readonly int Count;
        public readonly int MaxStacks;

        /// <summary>
        /// 机制补齐波 M5-part0（P0-7）：`apply_buff:attack_charges=` 的**核销次数**；0 = 未声明（旧行为）。
        /// 语义（消费已同片落地）：&gt;0 时该状态条目改为「按次数核销」——每次触发按原值结算一次，
        /// 用满即移除（`StatusLedger`）；0 时保持旧口径（只有三支次数型 stat（counter_attack/next_attack_pct/death_ward；parry 自 2026-12-10 改走 duration 窗口）
        /// 才按 max_stacks 设次数——旧判据已下沉单源 `SkillChargeRules.IsLegacyChargeStat`）。
        /// **载荷域专属键**：与投送层 <see cref="DeliveryPlan.Charges"/>（窗口次数）同名不同义，
        /// 载荷域永不复用旧名 `charges`（B9 裁决，docs/参数契约.md 永久契约）。
        /// </summary>
        public readonly int AttackCharges;

        /// <summary>
        /// P2 波 · P2-5：效果块级条件（V3 JSON 的 <c>payloads[].condition</c>）；<c>null</c> = 无条件（旧行为）。
        /// <para>
        /// **必填构造位**（与 <see cref="AttackCharges"/> 同款防漏）：三处重建（TryBuildPayload /
        /// RescalePayloadForQuality / RescalePayload）都必须显式写出本参数，漏写就是编译错，
        /// 不会“静默变成无条件”（那会让年份/环质量重建把条件吃掉）。
        /// </para>
        /// <para>
        /// 为什么存**原文对象**而不是先解成强类型：条件是一次轻量判定（每发每目标一次），
        /// 解析失败必须能带着原文进 lint 红字；且 <see cref="SkillDefConditionV3"/> 是零 Unity 的纯数据类，
        /// 与 <see cref="SkillParamMap"/> 同层级（同样不随缩放重建）。
        /// 判定单源：<see cref="SkillPayloadConditionRules.Matches"/>（执行端唯一入口）。
        /// </para>
        /// </summary>
        public readonly SkillDefConditionV3 Condition;

        /// <summary>
        /// 片 4a-2（B-new-1）：块级时机原文（`on_cast` / `per_tick` / `on_end`）；<c>null</c> = **缺键态**。
        /// <para>
        /// 缺键 ≠ 显式 on_cast：4c-1 分派以「JSON 键存在」判 —— 缺键 = 运行期旧行为「未声明 timing = 每跳全量」，
        /// 显式 on_cast = 施放时结算一次。本字段与 <see cref="HasTiming"/> 成对使用时，
        /// **不得**用 <see cref="SkillParamMap"/> 的「缺省字符串」口径抹平两者（那是 A8 要保的 6 行 7 块旧行为）。
        /// 与 <see cref="Condition"/> 同款：四处重建（TryBuildPayload / RescalePayloadForQuality / RescalePayload /
        /// WithDamageType）都必须显式透传，漏写即被年份/环质量缩放吃掉（反射锁兜底）。
        /// </para>
        /// </summary>
        public readonly string Timing;

        /// <summary>是否**显式声明**了时机（false = 缺键态，见 <see cref="Timing"/>）。</summary>
        public bool HasTiming { get { return Timing != null; } }
        /// <summary>符号原文（`stat` / `flag` / `resource` / `type`），未声明时为 null。</summary>
        public readonly string StatRaw;
        public readonly string FlagRaw;
        public readonly string ResourceRaw;
        public readonly string TypeRaw;

        /// <summary>`apply_debuff:stat=` 解析结果；<see cref="HasDebuffKind"/> 为 false 时不参与。</summary>
        public readonly SkillDebuffKind DebuffKind;
        public readonly bool HasDebuffKind;

        /// <summary>`heal_resource:resource=` 解析结果。</summary>
        public readonly SkillResourceKind Resource;
        public readonly bool HasResource;

        /// <summary>`cleanse:type=` 解析结果；未声明时缺省 <see cref="SkillCleanseScope.All"/>。</summary>
        public readonly SkillCleanseScope CleanseScope;
        public readonly bool HasCleanseScope;

        /// <summary>`damage/dot:type=` 解析结果（主伤害类型）。</summary>
        public readonly SkillDamageType DamageType;
        public readonly bool HasDamageType;

        /// <summary>`apply_buff:stat=` 解析结果（状态账本的线名）。</summary>
        public readonly StatusStat BuffStat;
        public readonly bool HasBuffStat;

        // ---------------- 工单 11：可选效果扩展 ----------------

        /// <summary>`apply_buff:stat2=` 原文（副属性）；未声明时为 null。</summary>
        public readonly string Stat2Raw;
        /// <summary>`apply_buff:stat2=` 解析结果（副属性）；<see cref="HasBuffStat2"/> 为 false 时不参与。</summary>
        public readonly StatusStat BuffStat2;
        public readonly bool HasBuffStat2;
        /// <summary>`apply_buff:value2=`：副属性数值（与 <see cref="Value"/> 同一时间窗口）。</summary>
        public readonly float Value2;

        /// <summary>`stagger=`：削韧倍率（`HitData.m_staggerMultiplier` 基准倍），1 = 基准、0 = 不踉跄。未声明也为 1。</summary>
        public readonly float StaggerMul;
        public readonly bool HasStagger;
        /// <summary>`knockback=`：击退倍率（基准推力的倍数），1 = 基准、0 = 不击退。未声明也为 1。</summary>
        public readonly float KnockbackMul;
        public readonly bool HasKnockback;
        /// <summary>`break_terrain:mult=`：对树木/岩石/矿脉的地形伤害倍率；未声明为 1。</summary>
        public readonly float TerrainMult;
        public readonly bool HasTerrainMult;
        /// <summary>G9 类别掩码（`break_terrain:mask`）；缺省 <see cref="SkillTerrainMask.All"/> = 球内全吃（旧行为）。</summary>
        public readonly SkillTerrainMask TerrainMask;
        public readonly bool HasTerrainMask;
        /// <summary>G10 任意伤害组成（`damage:composition=`）；null = 旧「primary + secondary」二分口径。</summary>
        public readonly SkillDamageComposition Composition;

        // ---------------- 机制补齐波批 3 · S2：载荷域新键片（五项）----------------

        /// <summary>
        /// 批 3 · P1-9：`damage:stagger_flat=` 的**削韧点数**；0 = 未声明（旧行为）。
        /// 与 <see cref="StaggerMul"/>（倍率，写进 `HitData.m_staggerMultiplier`）**严格区分**：
        /// 本字段进原版削韧累积器（`DdStaggerRuntime.AddPoints`），达阈值由原版触发硬直。
        /// </summary>
        public readonly float StaggerFlat;
        public readonly bool HasStaggerFlat;

        /// <summary>
        /// 效果块参数**原文字典**（编译期从 <see cref="SkillPayloadSpec.Params"/> 原样承接；缺省 <see cref="SkillParamMap.Empty"/>）。
        /// M8-11：与 <see cref="DeliveryPlan.RawParams"/> 同一范式 —— 白名单内但还没升成强类型字段的键
        /// （stack_mode/immune_window/cleanse_tag/first_tick_delay/reaction/mark 等）由消费端从这份原文解析，
        /// 不再需要「按技能 id 回读 CSV」的旁路源（那会让编辑器直构的自定义技能静默失效）。
        /// </summary>
        public readonly SkillParamMap RawParams;

        /// <summary>
        /// 机制补齐波批 3 · P1-12：作者是否**显式写了** `duration`（只看原文按键存在，不做数值判断）。
        /// 只读派生属性、**不是** JSON 键；开关技据此把「未写 duration」绑定为「跟随开关 ∞」
        /// （单源 <see cref="SkillToggleRules.BindDurationToToggle"/>）。
        /// </summary>
        public bool HasDuration { get { return RawParams != null && RawParams.Has("duration"); } }

        // ---------------- M8-10 跨技冷却作用域（G37；只在 SetCooldownOrFlag 上被消费） ----------------

        /// <summary>改哪些技能的冷却（`cd_scope`；缺省 <see cref="SkillCostRules.CdScope.Self"/> = 旧行为）。</summary>
        public readonly SkillCostRules.CdScope CdScope;
        /// <summary>作用域取值（`cd_scope_value`：槽位号 / 流派名 / 冷却组名；空 = 未设）。</summary>
        public readonly string CdScopeValue;
        /// <summary>冷却动作（`cd_op`；缺省 <see cref="SkillCostRules.CdOp.Set"/>，未写时由 flag 词决定）。</summary>
        public readonly SkillCostRules.CdOp CdOp;

        public PayloadPlan(
            SkillPayloadKind kind,
            float scale,
            float ratio,
            float amount,
            float duration,
            float interval,
            float radius,
            float value,
            float cooldown,
            int count,
            int maxStacks,
            // M5-part0：**必填**（无默认值）——每一次重建载荷计划都必须显式写出本字段，
            // 漏写就是编译错而不是「静默归 0」（规格 §5.4 四处承接的兜底机制；M1 的 RescaledForQuality 同样受此约束）。
            int attackCharges,
            // P2-5：必填（无缺省值）—— 漏写即编译错（三条重建路径都受此约束，见字段注释）。
            SkillDefConditionV3 condition,
            string statRaw,
            string flagRaw,
            string resourceRaw,
            string typeRaw,
            SkillDebuffKind debuffKind,
            bool hasDebuffKind,
            SkillResourceKind resource,
            bool hasResource,
            SkillCleanseScope cleanseScope,
            bool hasCleanseScope,
            SkillDamageType damageType,
            bool hasDamageType,
            StatusStat buffStat,
            bool hasBuffStat,
            string stat2Raw = null,
            StatusStat buffStat2 = StatusStat.DamagePct,
            bool hasBuffStat2 = false,
            float value2 = 0f,
            float staggerMul = 1f,
            bool hasStagger = false,
            float knockbackMul = 1f,
            bool hasKnockback = false,
            float terrainMult = 1f,
            bool hasTerrainMult = false,
            SkillTerrainMask terrainMask = SkillTerrainMask.All,
            bool hasTerrainMask = false,
            SkillDamageComposition composition = null,
            SkillParamMap rawParams = null,
            SkillCostRules.CdScope cdScope = SkillCostRules.CdScope.Self,
            string cdScopeValue = null,
            SkillCostRules.CdOp cdOp = SkillCostRules.CdOp.Set,
            // 批 3 · S2：削韧定值最后追加（带缺省值 ⇒ 既有直构点零改）；
            // 但 RescalePayload / RescalePayloadForQuality 两处重建**已显式透传**（漏写就会被年份/环质量缩放吃掉）。
            // legacy 退役批·R3b：`flat` / `crowd_scale_pct` / `crowd_max_pct` 三键机制已删（v4 零行）。
            float staggerFlat = 0f,
            bool hasStaggerFlat = false,
            // 片 4a-2（B-new-1）：块级时机缺键态最后追加（带缺省 ⇒ 既有直构点零改）；
            // 四处重建已显式透传（漏写即被缩放吃掉，反射锁兜底）。
            string timing = null)
        {
            Kind = kind;
            Scale = scale;
            Ratio = ratio;
            Amount = amount;
            Duration = duration;
            Interval = interval;
            Radius = radius;
            Value = value;
            Cooldown = cooldown;
            Count = count;
            MaxStacks = maxStacks;
            AttackCharges = attackCharges;
            Condition = condition;
            StatRaw = statRaw;
            FlagRaw = flagRaw;
            ResourceRaw = resourceRaw;
            TypeRaw = typeRaw;
            DebuffKind = debuffKind;
            HasDebuffKind = hasDebuffKind;
            Resource = resource;
            HasResource = hasResource;
            CleanseScope = cleanseScope;
            HasCleanseScope = hasCleanseScope;
            DamageType = damageType;
            HasDamageType = hasDamageType;
            BuffStat = buffStat;
            HasBuffStat = hasBuffStat;

            Stat2Raw = stat2Raw;
            BuffStat2 = buffStat2;
            HasBuffStat2 = hasBuffStat2;
            Value2 = value2;
            StaggerMul = staggerMul;
            HasStagger = hasStagger;
            KnockbackMul = knockbackMul;
            HasKnockback = hasKnockback;
            TerrainMult = terrainMult;
            HasTerrainMult = hasTerrainMult;
            TerrainMask = terrainMask;
            HasTerrainMask = hasTerrainMask;
            Composition = composition;
            CdScope = cdScope;
            CdScopeValue = cdScopeValue;
            CdOp = cdOp;
            StaggerFlat = staggerFlat;
            HasStaggerFlat = hasStaggerFlat;
            Timing = timing;
            RawParams = rawParams ?? SkillParamMap.Empty;
        }

        /// <summary>
        /// P2 波 · P2-9：把本效果块的元素换成本次抽中的类型（**只换两个字段**：
        /// <see cref="DamageType"/> 枚举 + <see cref="TypeRaw"/> 原文串；其余全部原值复制）。
        ///
        /// 为何不就地改：本类字段全 <c>readonly</c>，且计划被注册表共享、被探针（NotePlan）引用 ——
        /// 就地改会静默污染历史引用（与 M1 <c>RescaledForQuality</c> 同款纪律）。
        /// 全字段逐字段承接由 xUnit 反射锁兜底（tests/SkillVariantRulesTests.cs `Payload_WithDamageType_CopyFidelity`）：
        /// 漏写一个字段 ⇒ 那个字段被静默归零，只有反射锁能拓。
        /// </summary>
        public PayloadPlan WithDamageType(SkillDamageType damageType, string typeRaw)
        {
            return new PayloadPlan(
                Kind, Scale, Ratio, Amount, Duration, Interval, Radius, Value, Cooldown, Count, MaxStacks,
                AttackCharges, Condition, StatRaw, FlagRaw, ResourceRaw,
                // ↓ 唯一被替换的字符串键（元素线名）
                typeRaw,
                DebuffKind, HasDebuffKind, Resource, HasResource, CleanseScope, HasCleanseScope,
                // ↓ 唯一被替换的枚举
                damageType,
                HasDamageType, BuffStat, HasBuffStat,
                Stat2Raw, BuffStat2, HasBuffStat2, Value2,
                StaggerMul, HasStagger, KnockbackMul, HasKnockback,
                TerrainMult, HasTerrainMult, TerrainMask, HasTerrainMask,
                Composition, RawParams,
                CdScope, CdScopeValue, CdOp,
                StaggerFlat, HasStaggerFlat,
                // 片 4a-2（B-new-1）：时机原文原引用透传（缺键态 = null，不得归一成 on_cast）
                Timing);
        }
    }

    /// <summary>
    /// 一个主动魂技的完整执行计划。由 <see cref="TryCompile"/> 一次性编译完成，
    /// 之后所有字段只读——运行期不允许再回查 CSV 行或参数字符串。
    /// </summary>
    public sealed class SkillPrimitivePlan
    {
        public readonly string SkillId;
        public readonly string WuhunId;
        public readonly int Slot;
        public readonly string School;
        public readonly string NameBase;
        public readonly float Cd;
        public readonly float SpiritCost;
        public readonly float SpiritDrainPerSec;
        public readonly float DmgScale;
        public readonly TargetingPlan Targeting;
        public readonly DeliveryPlan Delivery;
        public readonly IReadOnlyList<PayloadPlan> Payloads;
        public readonly SkillSpecialHandler SpecialHandler;

        /// <summary>
        /// M8-10：V3 定义在 17 列之外的扩展字段承接对象（null = 本计划来自 CSV 基线行 / 3 参重载，
        /// 所有扩展消费点必须按「null ⇒ 旧行为」处理，保证 505 行基线逐字节不变）。
        /// </summary>
        public readonly SkillRuntimeExtras Extras;
        /// <summary>
        /// M8-10：引导矩阵快照（move_policy / turn_policy / release_mode / channel.min / release_on_interrupt / 打断源矩阵）。
        /// 无 Extras 时为 <see cref="SkillChannelMatrix.Legacy"/>（锁移动 + 松手结算 + 无打断，旧行为）。
        /// </summary>
        public readonly SkillChannelMatrix ChannelMatrix;
        /// <summary>
        /// G41 层 2（12 单 d 片）：真身态变体的本地 vfx 覆盖透传位（schema §6 S8/§7.2）。
        /// P2-7 起主计划 = def.VfxPreset（经 <see cref="SkillRuntimeExtras.Capture"/> 承接，空串 = 旧行为）；
        /// 变体旁表合成完整定义后走同一条编译链 ⇒ 自动带变体值，不再单独写一次。
        /// <see cref="SkillPrimitiveRunner.Execute"/> 构造 ctx 时透传成 PresVfxOverride。
        /// 零换包：纯内存字段，不进任何 def JSON / CSV / 存档；执行侧只读不改。
        /// </summary>
        public string VfxPreset = "";

        /// <summary>
        /// 表现表修复波 · S2：def 侧 <c>vfx_color</c>（空串 = 未配置），颜色四档的第 ② 档。
        /// 与 <see cref="VfxPreset"/> 同一条承接链：<see cref="SkillRuntimeExtras.Capture"/> → 本字段 → ctx。
        /// </summary>
        public string VfxColor = "";

        /// <summary>
        /// 表现表修复波 · S2：def 侧 <c>vfx_scale</c> 原值（≤0 与中性 1.0 由判据视为「未配置」）。
        /// 缩放取值链第 ① 档；判据单源 <see cref="SkillPresentationResolveRules.ResolveVfxScale"/>。
        /// </summary>
        public float VfxScale;

        /// <summary>
        /// P2 波 · P2-9（随机元素）：本次施放的抽签结果（伤害类型 wire 线名，如 `fire` / `frost`）；
        /// 空串 = 未抽（旧行为：<see cref="SkillPrimitiveRunner"/> 回落 learnedSkill.Element）。
        /// <para>
        /// 为何要单开一个位而不是直接看 Payloads[].DamageType：元素还驱动**表现色**（ctx.Element ⇒
        /// SkillProjectiles.ElementColor），而颜色消费点拿不到「哪个载荷是主伤害」这一判断；
        /// 另有一个位就只需一个 string 传递，且跨端零影响（纯内存字段）。
        /// </para>
        /// <para>
        /// **必须随重建承接**：私有复制构造（RescaledForYear / RescaledForQuality / WithRolledElement
        /// 三处共用）把本字段写成**必填参数**，漏写即编译错；值级承接由 xUnit 反射锁兜底。
        /// 漏承的后果：年份/质量重建链里静默清空 ⇒ 本次施放退回 learnedSkill 的元素色（而载荷元素已换）
        /// ⇒ 「伤害冰属性、颜色火属性」的不一致。
        /// </para>
        /// </summary>
        public readonly string RolledElement = "";

        /// <summary>
        /// 积分片 b · C5：**加成项已在本计划上兑现**（幂等标记）。
        /// <para>为何要一个位：加成项兑现点挂在 <see cref="SkillYearScalingRules.ScaleForYear"/>（主施放 / 空放 fallback /
        /// 冷却组写入 / 瞄准预览四处共用），其中空放 fallback 会在派生计划上**再做一次** ScaleForYear —— 无标记就会
        /// 把同一份加成放大两遍（伤害 +5%/分 ×10 变 ×4 而非 ×2.5）。</para>
        /// <para><b>必须随重建承接</b>：私有复制构造把它写成**必填参数**（与 <see cref="RolledElement"/> 同款），
        /// 漏写即编译错；值级承接由 xUnit 锁兜底（漏承 ⇒ 年份/质量/元素重建后同一发里被再放大一次）。</para>
        /// </summary>
        public readonly bool BoostApplied;

        private SkillPrimitivePlan(
            ActiveSkillRowV2 row,
            TargetingPlan targeting,
            DeliveryPlan delivery,
            IReadOnlyList<PayloadPlan> payloads,
            SkillRuntimeExtras extras)
        {
            SkillId = row.SkillId ?? "";
            WuhunId = row.WuhunId ?? "";
            Slot = row.Slot;
            School = row.School ?? "";
            NameBase = row.NameBase ?? "";
            Cd = row.Cd;
            SpiritCost = row.SpiritCost;
            SpiritDrainPerSec = row.SpiritDrainPerSec;
            DmgScale = row.DmgScale;
            Targeting = targeting;
            Delivery = delivery;
            Payloads = payloads;
            SpecialHandler = row.SpecialHandler;
            Extras = extras;
            ChannelMatrix = extras != null
                ? SkillChannelMatrix.FromV3(extras.Channel)
                : SkillChannelMatrix.Legacy;
            // P2-7：主计划承接作者演出预设。extras.VfxPreset 已在 Capture 里 trim+小写；
            // extras == null（CSV 基线行）或空串 ⇒ "" = 旧行为（本地走 InferPresetFromPlan）。
            // 变体旁表经 BuildTrueBodyVariant 合成完整定义后再走同一条编译链 ⇒ 自动带变体值，无需单写。
            VfxPreset = extras != null ? extras.VfxPreset : "";
            // S2：同一条承接链（extras == null 的 CSV 基线行恒「未配置」⇒ 本地回落行值/推断，旧行为）。
            VfxColor = extras != null ? extras.VfxColor : "";
            VfxScale = extras != null ? extras.VfxScale : 1f;
        }

        public bool HasPayload(SkillPayloadKind kind)
        {
            for (int i = 0; i < Payloads.Count; i++)
            {
                if (Payloads[i].Kind == kind) return true;
            }
            return false;
        }

        // ---------------- G40 层 3（12 单 e 片）：年份全参数曲线的计划重建 ----------------

        /// <summary>由源计划复制（除 4 组被缩放参数外逐字段原样承接）。</summary>
        private SkillPrimitivePlan(
            SkillPrimitivePlan src,
            float cd,
            TargetingPlan targeting,
            DeliveryPlan delivery,
            IReadOnlyList<PayloadPlan> payloads,
            // P2-9：必填（无缺省值）—— 三处重建（RescaledForYear / RescaledForQuality / WithRolledElement）
            // 都必须显式写，漏写就是编译错而不是「静默清空」（与 AttackCharges / Condition 同款防漏机制）。
            string rolledElement,
            // 积分片 b（C5）：同上必填 —— 加成项兑现是一次性乘法，重建链丢位 = 同一发被重复放大。
            bool boostApplied)
        {
            SkillId = src.SkillId;
            WuhunId = src.WuhunId;
            Slot = src.Slot;
            School = src.School;
            NameBase = src.NameBase;
            Cd = cd;
            SpiritCost = src.SpiritCost;
            SpiritDrainPerSec = src.SpiritDrainPerSec;
            DmgScale = src.DmgScale;
            Targeting = targeting;
            Delivery = delivery;
            Payloads = payloads;
            SpecialHandler = src.SpecialHandler;
            Extras = src.Extras;
            ChannelMatrix = src.ChannelMatrix;
            VfxPreset = src.VfxPreset;
            VfxColor = src.VfxColor;
            VfxScale = src.VfxScale;
            RolledElement = rolledElement ?? "";
            BoostApplied = boostApplied;
        }

        /// <summary>
        /// P2 波 · P2-9：用「已换元素的载荷列表」重建本计划（唯一调用点 = SkillVariantRules.ApplyRolledElement）。
        /// Cd / 选敌 / 投送 / Extras 原引用原值 —— 抽签只换元素，不碰任何数值（预算分因此零漂移）。
        /// </summary>
        internal SkillPrimitivePlan WithRolledElement(IReadOnlyList<PayloadPlan> payloads, string rolledElement)
        {
            return new SkillPrimitivePlan(this, Cd, Targeting, Delivery, payloads, rolledElement, BoostApplied);
        }

        /// <summary>
        /// 片 B6-b（乙案）：受击投送的**逐 kind 拆批**浅重建——只换效果块列表，其余字段原引用承接
        /// （Cd / 选敌 / 投送 / Extras / 抽签元素一律不动：拆批只决定“这一批效果块投给谁”，
        /// 不碰任何数值、预算、几何）。
        /// <para>唯一调用点 = 宿主 `SkillReactiveDelivery`：调用方把效果块拆成
        /// 攻击者批（damage/dot/apply_debuff）与施法者批（apply_buff），各走一次
        /// `SkillPayloadExecutor.ExecutePayloads`（签名不动，432 instant + 140 empower 零波及）。</para>
        /// </summary>
        public SkillPrimitivePlan WithPayloads(IReadOnlyList<PayloadPlan> payloads)
        {
            return new SkillPrimitivePlan(this, Cd, Targeting, Delivery, payloads ?? Payloads, RolledElement, BoostApplied);
        }

        // ---------------- 积分片 b · C5：加成项运行期兑现（6 选 1 逐 kind 消费面） ----------------

        /// <summary>
        /// 积分片 b · C5：按加成项 kind 放大本计划（**一次性**乘法；幂等位见 <see cref="BoostApplied"/>）。
        /// <para>逐 kind 消费面（禁静默死字段）：伤害 → 伤害/持续伤害块的 Scale（dot 幅度 Q15 已统一读 scale）；
        /// 范围 → 选敌几何 + 投送几何 + 块级 radius；增益强度 → apply_buff 的 value/value2；
        /// DOT 持续 → dot 块与 apply_debuff:stat=dot 的 duration；层数 → apply_buff 的 maxStacks 整数层；
        /// 召唤存续 → summon 块的 duration。</para>
        /// <para>中性（kind=None / factor≤1 且无层数 / 没有可放大项）⇒ **原实例引用返回**（基线 1082 条零变化）。</para>
        /// </summary>
        public SkillPrimitivePlan Boosted(SkillBoostKind kind, float factor, int stackBonus)
        {
            if (kind == SkillBoostKind.None) return this;
            if (float.IsNaN(factor) || float.IsInfinity(factor) || factor < 1f) factor = 1f;
            if (stackBonus < 0) stackBonus = 0;
            if (factor == 1f && stackBonus == 0) return this;

            bool changed = false;
            var payloads = new PayloadPlan[Payloads.Count];
            for (int i = 0; i < payloads.Length; i++)
            {
                PayloadPlan p = Payloads[i];
                PayloadPlan q = p;
                if (p != null)
                {
                    switch (kind)
                    {
                        case SkillBoostKind.Damage:
                            if (p.Kind == SkillPayloadKind.Damage || p.Kind == SkillPayloadKind.Dot)
                                q = BoostCopy(p, p.Scale * factor, p.Amount, p.Duration, p.Radius, p.Value, p.Value2, p.MaxStacks);
                            break;
                        case SkillBoostKind.Radius:
                            if (p.Radius > 0f)
                                q = BoostCopy(p, p.Scale, p.Amount, p.Duration, p.Radius * factor, p.Value, p.Value2, p.MaxStacks);
                            break;
                        case SkillBoostKind.BuffStrength:
                            if (p.Kind == SkillPayloadKind.ApplyBuff)
                                q = BoostCopy(p, p.Scale, p.Amount, p.Duration, p.Radius, p.Value * factor, p.Value2 * factor, p.MaxStacks);
                            break;
                        case SkillBoostKind.DotDuration:
                            if (p.Kind == SkillPayloadKind.Dot
                                || (p.Kind == SkillPayloadKind.ApplyDebuff && p.HasDebuffKind && p.DebuffKind == SkillDebuffKind.Dot))
                                q = BoostCopy(p, p.Scale, p.Amount, p.Duration * factor, p.Radius, p.Value, p.Value2, p.MaxStacks);
                            break;
                        case SkillBoostKind.Stacks:
                            if (p.Kind == SkillPayloadKind.ApplyBuff && stackBonus > 0)
                                q = BoostCopy(p, p.Scale, p.Amount, p.Duration, p.Radius, p.Value, p.Value2, p.MaxStacks + stackBonus);
                            break;
                        case SkillBoostKind.SummonDuration:
                            if (p.Kind == SkillPayloadKind.Summon)
                                q = BoostCopy(p, p.Scale, p.Amount, p.Duration * factor, p.Radius, p.Value, p.Value2, p.MaxStacks);
                            break;
                    }
                }
                if (!ReferenceEquals(q, p)) changed = true;
                payloads[i] = q;
            }

            // 范围型还放大施放几何（选敌 radius/length/width/range + 投送 radius/length/width）：
            // 纯效果范围而不放大落区，玩家看到的「圈」就和实际打不一样。
            TargetingPlan targeting = kind == SkillBoostKind.Radius ? RescaleTargeting(Targeting, factor) : Targeting;
            DeliveryPlan delivery = kind == SkillBoostKind.Radius ? RescaleDelivery(Delivery, factor, 1f) : Delivery;
            bool geometry = !ReferenceEquals(targeting, Targeting) || !ReferenceEquals(delivery, Delivery);
            if (!changed && !geometry) return this;
            return new SkillPrimitivePlan(this, Cd, targeting, delivery, changed ? payloads : Payloads, RolledElement, true);
        }

        // ---------------- 数值配置批 a2 · spec §20 E1：运行期治理钳制（L3 消费点兜底，另立层） ----------------

        /// <summary>
        /// 治理运行期钳制（数值配置批 a2 · spec §20 E1/E3）：按**当前 cfg 帽**钳本计划的基础几何与计数。
        /// <para><b>必须 boost 之前施加</b>（唯一调用点 = SkillSystem.CastSkill 在
        /// <see cref="SkillYearScalingRules.ScaleForYear"/> 之前）：钳只作用于 wire/plan 基础值，
        /// 加成项（<see cref="Boosted"/>）乘**钳后**值 ⇒ 花积分买的「范围 +3%/分」不会被治理帽静默削掉（E3）。</para>
        /// <para>钳面与写门 <c>SkillGovernanceRules.CheckLimits</c> / L2 净化 <c>ClampOneInPlace</c> 逐格对齐：
        /// target.radius / delivery.radius / delivery.splash_radius / payload.radius → MaxRadiusMeters；
        /// target.max_targets → MaxTargetsPerCastDefined（0 = 不限不碰）；delivery.count → MaxProjectilesPerCast；
        /// 召唤块 count → MaxSummonsPerSkillCast。钳值语义单源在 <see cref="SkillGovernanceRuntimeClamp"/>。</para>
        /// <para>**中性（全部未超帽 / 无帽）⇒ 原实例引用返回**（注册表共享计划零写，内置 1082 条逐位不变）；
        /// 超帽才重建新实例（定义对象本身不改，零数据改动）。</para>
        /// </summary>
        public SkillPrimitivePlan ClampedForGovernance(SkillGovernanceLimitValues limits)
        {
            TargetingPlan targeting = ClampTargeting(Targeting, limits);
            DeliveryPlan delivery = ClampDelivery(Delivery, limits);
            IReadOnlyList<PayloadPlan> payloads = ClampPayloads(Payloads, limits);
            bool changed = !ReferenceEquals(targeting, Targeting)
                || !ReferenceEquals(delivery, Delivery)
                || !ReferenceEquals(payloads, Payloads);
            if (!changed) return this;
            return new SkillPrimitivePlan(this, Cd, targeting, delivery, payloads, RolledElement, BoostApplied);
        }

        /// <summary>选敌几何钳（半径 + 目标数；逐字段承接同 <see cref="RescaleTargeting"/> 串）。</summary>
        private static TargetingPlan ClampTargeting(TargetingPlan t, SkillGovernanceLimitValues limits)
        {
            if (t == null) return null;
            float radius = SkillGovernanceRuntimeClamp.RadiusMeters(t.Radius, limits);
            if (radius == t.Radius) return t;
            return new TargetingPlan(
                t.Kind,
                radius,
                t.Angle,
                t.HasAngle,
                t.Range,
                t.Length,
                t.Width,
                new TargetingOptions(
                    t.Center,
                    t.SortBy,
                    t.CreatureFilter,
                    t.IncludePlayers,
                    t.LineOfSight,
                    t.MapPoint,
                    t.TargetingPhase,
                    t.OverRange,
                    t.HasOverRange));
        }

        /// <summary>投送几何/计数钳（半径 + 溅射半径 + count）；复用 <see cref="RescaleDelivery"/> 的同一条承接串。</summary>
        private static DeliveryPlan ClampDelivery(DeliveryPlan d, SkillGovernanceLimitValues limits)
        {
            if (d == null) return null;
            float cap = (limits ?? SkillGovernanceLimitValues.Defaults).MaxRadiusMeters;
            int countCap = (limits ?? SkillGovernanceLimitValues.Defaults).MaxProjectilesPerCast;
            return RescaleDelivery(d, 1f, 1f, cap, cap, countCap);
        }

        /// <summary>
        /// 效果块钳（半径全块同表；召唤块 count；**伤害族块内倍率 scale**）：中性返回**原列表引用**（不重建数组）。
        /// 逐字段承接复用 <see cref="BoostCopy"/>（与加成项同一条 52 参枚举串，禁另写一份）。
        /// <para>标准分批 spec §22 H3：防超模帽**扩到块内倍率**（damage / dot / launch_projectile 的 <c>PayloadPlan.Scale</c>）。
        /// 为何在 plan 层而不在算伤器入口：块内 scale 在算伤器里当 <c>skillCoeff</c> 系数传入，
        /// 在那里钳会连 boost/精调后的乘积一起削（违反 E3）、并误钳内部常量系数（SkillProjectiles 的 1.1/1.3、BlastScale、
        /// Boss DamageCoeff）⇒ 帽必须钳在**块内基础值**上。乘序：帽钳块内基础 → boost 乘钳后 → 年份/精调 → 主倍率 → 游戏难度。
        /// 内置块内极值 7.68 &lt; 缺省帽 10 ⇒ 默认逐位不变（中间态可玩）；只有房主下调 cfg 帽才生效。</para>
        /// </summary>
        private static IReadOnlyList<PayloadPlan> ClampPayloads(IReadOnlyList<PayloadPlan> payloads, SkillGovernanceLimitValues limits)
        {
            if (payloads == null || payloads.Count == 0) return payloads;
            PayloadPlan[] result = null;
            for (int i = 0; i < payloads.Count; i++)
            {
                PayloadPlan p = payloads[i];
                if (p == null) continue;
                float radius = SkillGovernanceRuntimeClamp.RadiusMeters(p.Radius, limits);
                int count = p.Kind == SkillPayloadKind.Summon
                    ? SkillGovernanceRuntimeClamp.SummonCount(p.Count, limits)
                    : p.Count;
                float scale = ClampPayloadScale(p, limits);
                if (radius == p.Radius && count == p.Count && scale == p.Scale) continue;
                if (result == null)
                {
                    result = new PayloadPlan[payloads.Count];
                    for (int k = 0; k < payloads.Count; k++) result[k] = payloads[k];
                }
                result[i] = BoostCopy(p, scale, p.Amount, p.Duration, radius, p.Value, p.Value2, p.MaxStacks, count);
            }
            return result ?? payloads;
        }

        /// <summary>
        /// 块内倍率帽（H3 钳面）：只对**伤害族三块**（damage / dot / launch_projectile）取
        /// <see cref="SkillGovernanceRuntimeClamp.DmgScale"/> 同一张尺；其余块（增益/减益/治疗…）的 Scale 不是伤害倍率 ⇒ 原样。
        /// ≤ 0（「0 = 不出伤」/未声明）由钳函数本身原样返回 ⇒ 零误伤。
        /// </summary>
        private static float ClampPayloadScale(PayloadPlan p, SkillGovernanceLimitValues limits)
        {
            if (p.Kind != SkillPayloadKind.Damage && p.Kind != SkillPayloadKind.Dot
                && p.Kind != SkillPayloadKind.LaunchProjectile) return p.Scale;
            return SkillGovernanceRuntimeClamp.DmgScale(p.Scale, limits);
        }

        // ---------------- 机制补齐波 · 批 1 · M1：年份 = 质量（效果块数值面重建） ----------------

        /// <summary>
        /// M1：按「年份 = 质量」裁决重建本计划（规格 R4 §1.3 白名单）。
        /// 只动效果块 **Value / Value2 / Amount / Radius** 与 **apply_buff 的 Duration**；
        /// Cd / 魂力消耗 / 选敌几何 / 投送几何 / 伤害 Scale 与 Ratio / 层数 / 计数 / 间隔 / 削韧 / 击退
        /// 全部原样承接（几何归 year_scale 四曲线、伤害归伤害年份单源，两处都不在此重复判据）。
        /// 白名单外逐字段承接由 xUnit 反射锁兜底（tests/SkillRingQualityRulesTests.cs 用例 16）；
        /// 本计划字段全只读，注册表共享的主 / 变体计划零写。
        /// 零载荷（例如 empower 载体计划）无字段可缩 ⇒ 原引用返回。
        /// </summary>
        public SkillPrimitivePlan RescaledForQuality(SkillRingQuality quality)
        {
            if (Payloads == null || Payloads.Count == 0) return this;
            // legacy 退役批·R2：year_scale 机制删除 ⇒ 作者曲线恒不存在（AuthorDeclares 两分支随之摘除，
            // 基线曲线本就全空 = 行为中性；质量缩放不再让位作者曲线）。
            bool authorRange = false;
            bool authorDuration = false;
            var payloads = new PayloadPlan[Payloads.Count];
            for (int i = 0; i < payloads.Length; i++)
            {
                payloads[i] = RescalePayloadForQuality(Payloads[i], quality, authorRange, authorDuration);
            }
            // Targeting / Delivery / Cd 原引用原值：质量层不碰施放几何与消耗（规格 T7 逐字节不变）
            // P2-9 承接：抽签结果照原值传递（质量层不碰元素）
            return new SkillPrimitivePlan(this, Cd, Targeting, Delivery, payloads, RolledElement, BoostApplied);
        }

        /// <summary>
        /// M1 单个效果块的质量重建：数值面 ×<see cref="SkillRingQuality.Value"/>；
        /// 半径 ×<see cref="SkillRingQuality.Range"/>（仅半径 &gt; 0 **且** 作者未声明 year_scale.range）；
        /// apply_buff 时长 ×Value（仅作者未声明 year_scale.duration）；
        /// Amount 只缩 heal_resource（Ratio / 缺省百分比 / 溢出转盾时长不缩，规格 m4）；
        /// 伤害类与 apply_debuff:stat=dot 的 Value 不缩（B1：它们的 Value 是伤害系数，已由伤害年份计年）。
        /// <paramref name="authorRange"/> / <paramref name="authorDuration"/> 按**本发年份**判定（B2 单源）。
        /// </summary>
        private static PayloadPlan RescalePayloadForQuality(
            PayloadPlan p, SkillRingQuality quality, bool authorRange, bool authorDuration)
        {
            if (p == null) return null;

            bool scaleValue = SkillRingQualityRules.ScalesValue(p.Kind, p.DebuffKind, p.HasDebuffKind);
            float value = scaleValue ? p.Value * quality.Value : p.Value;
            float value2 = scaleValue ? p.Value2 * quality.Value : p.Value2;
            float amount = p.Kind == SkillPayloadKind.HealResource ? p.Amount * quality.Value : p.Amount;
            float radius = p.Radius > 0f && !authorRange ? p.Radius * quality.Range : p.Radius;
            float duration = p.Kind == SkillPayloadKind.ApplyBuff && !authorDuration ? p.Duration * quality.Value : p.Duration;

            return new PayloadPlan(
                p.Kind,
                // 伤害倍率 / 副类型占比 / 计数 / 层数 / 间隔 / 冷却 / 削韧 / 击退：恒不动（白名单外）
                p.Scale,
                p.Ratio,
                amount,
                duration,
                p.Interval,
                radius,
                value,
                p.Cooldown,
                p.Count,
                p.MaxStacks,
                // M5-part0 承接④：核销次数原值复制（「几次」是作者语义，不随年份或质量膨胀）
                p.AttackCharges,
                // P2-5 承接：条件对象**原引用**承接（它是判定不是参数，白名单外字段，禁随缩放改值）
                p.Condition,
                p.StatRaw,
                p.FlagRaw,
                p.ResourceRaw,
                p.TypeRaw,
                p.DebuffKind,
                p.HasDebuffKind,
                p.Resource,
                p.HasResource,
                p.CleanseScope,
                p.HasCleanseScope,
                p.DamageType,
                p.HasDamageType,
                p.BuffStat,
                p.HasBuffStat,
                p.Stat2Raw,
                p.BuffStat2,
                p.HasBuffStat2,
                value2,
                p.StaggerMul,
                p.HasStagger,
                p.KnockbackMul,
                p.HasKnockback,
                p.TerrainMult,
                p.HasTerrainMult,
                p.TerrainMask,
                p.HasTerrainMask,
                p.Composition,
                p.RawParams,
                p.CdScope,
                p.CdScopeValue,
                p.CdOp,
                // 批 3 · S2 承接：五个定值/敌数缩放字段**原值复制** ——
                // stagger_flat 是绝对点数（与 attack_charges 同口径：不随年份或环质量膨胀）。
                p.StaggerFlat, p.HasStaggerFlat,
                // 片 4a-2（B-new-1）：时机原文原引用透传（缺键态 = null）
                p.Timing);
        }


        /// <summary>范围曲线：选敌计划的空间维度（半径/距离/直线长宽；角度/数量/偏移不动）。</summary>
        private static TargetingPlan RescaleTargeting(TargetingPlan t, float rangeMul)
        {
            if (t == null) return null;
            if (rangeMul == 1f) return t;
            return new TargetingPlan(
                t.Kind,
                t.Radius * rangeMul,
                t.Angle,
                t.HasAngle,
                t.Range * rangeMul,
                t.Length * rangeMul,
                t.Width * rangeMul,
                new TargetingOptions(
                    t.Center,
                    t.SortBy,
                    t.CreatureFilter,
                    t.IncludePlayers,
                    t.LineOfSight,
                    t.MapPoint,
                    t.TargetingPhase,
                    t.OverRange,
                    t.HasOverRange));
        }

        /// <summary>范围/时长曲线：投送计划（距离/半径/溅射半径 × 范围；duration × 时长；别名随构造器重推）。
        /// <para>数值配置批 a2（spec §20 E1）：三个可选**上限**（0 = 不钳）用于运行期治理钳制，
        /// 与范围曲线共用同一条逐字段承接串（禁另写一份 28 参数拷贝——那才是漏字段的温床）。</para></summary>
        private static DeliveryPlan RescaleDelivery(DeliveryPlan d, float rangeMul, float durationMul,
            float radiusCap = 0f, float splashCap = 0f, int countCap = 0)
        {
            if (d == null) return null;
            float radius = d.Radius * rangeMul;
            float splash = d.SplashRadius * rangeMul;
            int count = d.Count;
            if (radiusCap > 0f && radius > radiusCap) radius = radiusCap;
            if (splashCap > 0f && splash > splashCap) splash = splashCap;
            if (countCap > 0 && count > countCap) count = countCap;
            // 中性判定必须覆盖**全部**缩放面（rangeMul/durationMul + 三个上限）：
            // 只判倍率会让「带帽的钳制调用」在未超帽时也重建实例（破坏「中性 ⇒ 原实例」契约）。
            if (rangeMul == 1f && durationMul == 1f
                && radius == d.Radius && splash == d.SplashRadius && count == d.Count) return d;
            return new DeliveryPlan(
                d.Kind,
                count,
                d.Interval,
                d.Duration * durationMul,
                d.Speed,
                d.Distance * rangeMul,
                radius,
                d.Delay,
                d.Charges,
                d.Window,
                d.LockMove,
                d.TriggerOnEnter,
                d.TickInterval,
                splash,
                d.Pierce,
                d.RawParams,
                d.HasTraversalMode,
                d.TraversalMode,
                // C 波 S1（C10）：眩晕秒数原值承接，不吃范围/时长曲线（见字段注释）
                d.BlockStun,
                // 片 4c-1（B8）：drain pct 三键原值承接（百分比是作者语义，不吃曲线）
                d.DrainSpiritPct,
                d.DrainHpPct,
                d.DrainStaminaPct,
                // 区域跟随恢复批（zone-follow）：跟随开关原值承接（不吃范围/时长曲线，漏传会被曲线吃掉）。
                d.FollowCaster);
        }

        /// <summary>
        /// 加成项重建（C5）：只替换传入的 7 个数值位，其余字段（含必填的 attackCharges / condition / timing
        /// 与五个定值缩放字段）**逐位原值承接**。
        /// <para>为何另开一个方法而不参数化 RescalePayload：年份曲线的缩放面是 range/duration/stacks 三倍率，
        /// 加成项的缩放面是「伤害 Scale / 增益 Value / DOT 时长 / 召唤时长」四组不同字段，两套语义混一个签名会互相污染；
        /// 本方法只服务 <see cref="Boosted"/> 一个调用方，逐字段承接串与 RescalePayload 同形（保证不漏字段）。</para>
        /// </summary>
        private static PayloadPlan BoostCopy(
            PayloadPlan p, float scale, float amount, float duration, float radius, float value, float value2, int maxStacks,
            // 数值配置批 a2（spec §20 E1）：召唤 count 钳制复用本拷贝串（-1 = 承接原值）
            int countOverride = -1)
        {
            if (p == null) return null;
            return new PayloadPlan(
                p.Kind,
                scale,
                p.Ratio,
                amount,
                duration,
                p.Interval,
                radius,
                value,
                p.Cooldown,
                countOverride >= 0 ? countOverride : p.Count,
                maxStacks,
                p.AttackCharges,
                p.Condition,
                p.StatRaw,
                p.FlagRaw,
                p.ResourceRaw,
                p.TypeRaw,
                p.DebuffKind,
                p.HasDebuffKind,
                p.Resource,
                p.HasResource,
                p.CleanseScope,
                p.HasCleanseScope,
                p.DamageType,
                p.HasDamageType,
                p.BuffStat,
                p.HasBuffStat,
                p.Stat2Raw,
                p.BuffStat2,
                p.HasBuffStat2,
                value2,
                p.StaggerMul,
                p.HasStagger,
                p.KnockbackMul,
                p.HasKnockback,
                p.TerrainMult,
                p.HasTerrainMult,
                p.TerrainMask,
                p.HasTerrainMask,
                p.Composition,
                p.RawParams,
                p.CdScope,
                p.CdScopeValue,
                p.CdOp,
                p.StaggerFlat, p.HasStaggerFlat,
                p.Timing);
        }

        /// <summary>范围/时长/层数曲线：效果块计划（duration × 时长；radius × 范围；max_stacks × 层数，四舍五入）。</summary>
        private static PayloadPlan RescalePayload(PayloadPlan p, float rangeMul, float durationMul, float stacksMul)
        {
            if (p == null) return null;
            if (rangeMul == 1f && durationMul == 1f && stacksMul == 1f) return p;
            int maxStacks = stacksMul == 1f
                ? p.MaxStacks
                : (int)Math.Round(p.MaxStacks * stacksMul, MidpointRounding.AwayFromZero);
            return new PayloadPlan(
                p.Kind,
                p.Scale,
                p.Ratio,
                p.Amount,
                p.Duration * durationMul,
                p.Interval,
                p.Radius * rangeMul,
                p.Value,
                p.Cooldown,
                p.Count,
                maxStacks,
                p.AttackCharges,
                // P2-5 承接：条件对象**原引用**承接（判定不随范围/时长/层数曲线缩放）
                p.Condition,
                // M5-part0 承接③：核销次数**原值复制**（质量/年份缩放白名单不含本字段——
                // 「几次」是作者语义，不随年份或质量膨胀；M1 的 RescaledForQuality 同一口径）。
                p.StatRaw,
                p.FlagRaw,
                p.ResourceRaw,
                p.TypeRaw,
                p.DebuffKind,
                p.HasDebuffKind,
                p.Resource,
                p.HasResource,
                p.CleanseScope,
                p.HasCleanseScope,
                p.DamageType,
                p.HasDamageType,
                p.BuffStat,
                p.HasBuffStat,
                p.Stat2Raw,
                p.BuffStat2,
                p.HasBuffStat2,
                p.Value2,
                p.StaggerMul,
                p.HasStagger,
                p.KnockbackMul,
                p.HasKnockback,
                p.TerrainMult,
                p.HasTerrainMult,
                p.TerrainMask,
                p.HasTerrainMask,
                p.Composition,
                p.RawParams,
                p.CdScope,
                p.CdScopeValue,
                p.CdOp,
                // 批 3 · S2 承接：五个定值/敌数缩放字段**原值复制** ——
                // stagger_flat 是绝对点数（与 attack_charges 同口径：不随年份或环质量膨胀）。
                p.StaggerFlat, p.HasStaggerFlat,
                // 片 4a-2（B-new-1）：时机原文原引用透传（缺键态 = null）
                p.Timing);
        }

        /// <summary>
        /// 编译一行主动魂技。返回 false 时 <paramref name="error"/> 是可直接进构建报告的完整说明；
        /// 成功时 <paramref name="plan"/> 之后不再变（所有字段只读）。
        /// </summary>
        public static bool TryCompile(ActiveSkillRowV2 row, out SkillPrimitivePlan plan, out string error)
        {
            return TryCompile(row, null, out plan, out error);
        }

        // ============================================================================================
        // 批 3 · P1-7：空主载荷放行集合（**唯一放行表**，禁在门里散写三目）
        //   · Empower：载荷在 empower.attack_payload 旁表里（W2b-5a / G29 既有例外）；
        //   · DashMove：纯位移（瞬步/冲刺）本身没有效果块是自然写法，加载后只位移零效果。
        // 其余七种投送形态「至少一个效果块」硬门逐字不变；null 与空列表不同义（调用方仍需 Payloads != null）。
        // ============================================================================================

        /// <summary>允许「空主载荷」的投送形态（唯一放行表；新增条目 = 放宽一条通用硬门）。</summary>
        public static readonly IReadOnlyList<SkillDelivery> EmptyPayloadDeliveries = new[]
        {
            SkillDelivery.Empower,
            SkillDelivery.DashMove
        };

        /// <summary>该投送形态是否允许空主载荷（门与 lint 共用唯一谓词，禁另写一份 `== Empower || == DashMove`）。</summary>
        public static bool IsEmptyPayloadCarrier(SkillDelivery delivery)
        {
            for (int i = 0; i < EmptyPayloadDeliveries.Count; i++)
            {
                if (EmptyPayloadDeliveries[i] == delivery) return true;
            }
            return false;
        }

        /// <summary>
        /// P2 小机制片 B：**开关态承载形态**（第三条零主载荷放行面，但**不是投送形态维度**）：
        /// 定义同时启用 <c>toggle</c>（开关技）与 <c>finisher_window</c>（处决窗口）时，它的 ON 效果是
        /// 「开关期内定义级处决窗口生效」（宿主读 <see cref="SkillToggleRuntime"/> 查账本），
        /// 不是一次性载荷 ⇒ 零主载荷是**自然写法**（W05_A02a 斩马）。
        /// 为何不用「投送形态 = instant」放行：instant 是 500+ 条瞬发技的公共形态，把它加进
        /// <see cref="EmptyPayloadDeliveries"/> 等于对所有瞬发技放开「零效果定义」——那才是真门洞。
        /// 判据只认两个**结构块同时启用**（比关着/缺一个都退回旧门）；<paramref name="extras"/> 为 null
        /// （三参重载 / CSV 行）⇒ 恒 false，与旧门逐字节等价。
        /// </summary>
        public static bool IsStateCarriedEmptyPayload(SkillRuntimeExtras extras)
        {
            if (extras == null) return false;
            if (extras.Toggle == null || !extras.Toggle.Enabled) return false;
            return extras.FinisherWindow != null && extras.FinisherWindow.Enabled;
        }

        /// <summary>
        /// 编译一行主动魂技（带 06-11 预置片的旁路承接对象）。
        /// `extras` 只被本单真正消费的字段有：`Environment`（G46 环境条件）——其余字段归 07-11 各单，
        /// 本层不改 17 列降型，也不改变任何未消费字段的行为（`extras == null` 等价于旧签名）。
        /// </summary>
        public static bool TryCompile(ActiveSkillRowV2 row, SkillRuntimeExtras extras, out SkillPrimitivePlan plan, out string error)
        {
            plan = null;
            error = null;
            if (row == null)
            {
                error = "主动魂技行对象为空，无法编译原语计划";
                return false;
            }

            SkillParamMap targetParams = row.TargetParams ?? SkillParamMap.Empty;
            SkillParamMap deliveryParams = row.DeliveryParams ?? SkillParamMap.Empty;

            // 1) 复用 03 的严格校验：白名单 / 必需键 / 取值范围 / 形态归属，零静默兜底
            if (!SkillParamRules.TryValidateTargetParams(row.Targeting, targetParams, out error))
            {
                return CompileFailed(row, error, out plan, out error);
            }
            if (!SkillParamRules.TryValidateDeliveryParams(row.Delivery, deliveryParams, out error))
            {
                return CompileFailed(row, error, out plan, out error);
            }
            if (row.Payloads == null || row.Payloads.Count == 0)
            {
                // W2b-5a / B4（G29 赋能状态机）：delivery=empower 的施放**不发射载荷** —— 载荷在
                // empower.attack_payload 里（加载期合成进 SkillEmpowerPayloadRegistry，由命中钩子携带），
                // 主载荷为空是 empower 的**自然写法**（官方模板 attack_empower_fire 即零主载荷），
                // 不该被「至少一个效果块」这条通用硬门挡住。其余七种投送形态逐字不变。
                // 批 3 · P1-7：放行面提为集合判据（唯一表 EmptyPayloadDeliveries，新增 DashMove 纯位移）。
                // P2 小机制片 B：第三条放行面 = 开关态承载（toggle ∧ finisher_window 同时启用，判据
                // <see cref="IsStateCarriedEmptyPayload"/>）—— ON 效果是开关期处决窗口，不是一次性载荷。
                // 仍要求 Payloads 非 null（空列表可以，null 不行）：下面的数组构造直接读 Count。
                if ((!IsEmptyPayloadCarrier(row.Delivery) && !IsStateCarriedEmptyPayload(extras)) || row.Payloads == null)
                {
                    return CompileFailed(row, "payloads 不能为空（至少声明一个效果负载）", out plan, out error);
                }
            }
            for (int i = 0; i < row.Payloads.Count; i++)
            {
                SkillPayloadSpec spec = row.Payloads[i];
                if (spec == null)
                {
                    return CompileFailed(row, "第 " + (i + 1).ToString(CultureInfo.InvariantCulture) + " 个 payload 为空", out plan, out error);
                }
                if (!TryValidatePayloadWith06Extras(spec, out error))
                {
                    return CompileFailed(row, error, out plan, out error);
                }
            }

            // 2) 选敌计划：按 targeting 只读回它自己需要的键（含 06 环形/过滤/排序/时机/超距/环境）
            TargetingPlan targeting;
            if (!TryBuildTargeting(row.Targeting, targetParams, out targeting, out error))
            {
                return CompileFailed(row, error, out plan, out error);
            }

            // 3) 投送计划：解析形态专属键（pattern / trigger_on_enter / tick_interval / ...）
            DeliveryPlan delivery;
            if (!TryBuildDelivery(row.Delivery, deliveryParams, targeting.Kind, out delivery, out error))
            {
                return CompileFailed(row, error, out plan, out error);
            }

            // 4) 负载计划：四个符号键（stat / flag / resource / type）在这里落成闭集枚举
            var payloads = new PayloadPlan[row.Payloads.Count];
            for (int i = 0; i < row.Payloads.Count; i++)
            {
                if (!TryBuildPayload(row.Payloads[i], out payloads[i], out error))
                {
                    return CompileFailed(row, error, out plan, out error);
                }
            }

            plan = new SkillPrimitivePlan(row, targeting, delivery, payloads, extras);
            return true;
        }

        // ---------------- 选敌计划 ----------------

        private static bool TryBuildTargeting(
            SkillTargeting kind,
            SkillParamMap map,
            out TargetingPlan plan,
            out string error)
        {
            plan = null;
            float radius = map.GetFloat("radius", 0f);
            float angle = map.GetFloat("angle", 0f);
            bool hasAngle = map.Has("angle");
            float range = map.GetFloat("range", 0f);
            float length = map.GetFloat("length", 0f);
            float width = map.GetFloat("width", 0f);

            TargetingOptions options;
            if (!TryBuildTargetingOptions(kind, map, out options, out error)) return false;

            switch (kind)
            {
                case SkillTargeting.Self:
                    // 自身锚点：不选敌，任何参数都不参与
                    plan = new TargetingPlan(kind, 0f, 0f, false, 0f, 0f, 0f, options);
                    return true;
                case SkillTargeting.AlliesRadius:
                    plan = new TargetingPlan(kind, radius, 0f, false, 0f, 0f, 0f, options);
                    return true;
                case SkillTargeting.EnemyFrontSingle:
                    // 单体选敌：只取 1 个由 SkillTargetQuery 的单体族闸（singleOnly）收口
                    plan = new TargetingPlan(kind, 0f, angle, hasAngle, range, 0f, 0f, options);
                    return true;
                case SkillTargeting.EnemyCone:
                    // 扇形：angle 是总张角（半角 = angle / 2）；range 缺省 0 表示不限距离
                    plan = new TargetingPlan(kind, 0f, angle, true, range, 0f, 0f, options);
                    return true;
                case SkillTargeting.EnemyCircleSelf:
                    plan = new TargetingPlan(kind, radius, 0f, false, 0f, 0f, 0f, options);
                    return true;
                case SkillTargeting.EnemyCirclePoint:
                case SkillTargeting.WorldTerrain:
                    plan = new TargetingPlan(kind, radius, 0f, false, range, 0f, 0f, options);
                    return true;
                case SkillTargeting.EnemyLine:
                    // 直线：width 缺省 2.6m（与旧散装直线伤害同口径，工单 12 已随旧兜底退场）
                    plan = new TargetingPlan(kind, 0f, 0f, false, 0f, length,
                        width > 0f ? width : SkillTargetQuery.DefaultLineWidth, options);
                    return true;
                default:
                    // 枚举外的取值在 03 的解析层就被拒绝，这里只是编译前的最后一道闸
                    plan = new TargetingPlan(kind, 0f, 0f, false, 0f, 0f, 0f, options);
                    return true;
            }
        }

        // ---------------- 06 瞄准扩展选项（环形/中心/排序/过滤/视线/高度/准星/地图/时机/超距/环境） ----------------

        /// <summary>圆域类形态（环形内径与中心点只在它们身上有意义）。</summary>
        private static bool IsCircleFamily(SkillTargeting kind)
        {
            return kind == SkillTargeting.AlliesRadius
                || kind == SkillTargeting.EnemyCircleSelf
                || kind == SkillTargeting.EnemyCirclePoint
                || kind == SkillTargeting.WorldTerrain;
        }

        /// <summary>点选类形态（圆心由落点/地图点决定）。</summary>
        private static bool IsPointSelectedKind(SkillTargeting kind)
        {
            return kind == SkillTargeting.EnemyCirclePoint || kind == SkillTargeting.WorldTerrain;
        }

        /// <summary>是否真的会选目标（Self / None 除外）。</summary>
        private static bool IsSelectingKind(SkillTargeting kind)
        {
            return kind != SkillTargeting.Self && kind != SkillTargeting.None;
        }

        /// <summary>键归形态闸：键写了但这个形态不读它 ⇒ 报错（与 03 的形态专属键同口径，禁静默当默认值）。</summary>
        private static bool Check06KeyOwner(SkillParamMap map, string key, bool allowed, string ctx, out string error)
        {
            error = null;
            if (allowed || !map.Has(key)) return true;
            error = ctx + " 不接受参数 '" + key + "'（该键只属于 " + ParamKeyOwnerText(key) + "）";
            return false;
        }

        private static string ParamKeyOwnerText(string key)
        {
            switch (key)
            {
                case "center":
                    return "圆域类形态（allies_radius / enemy_circle_self / enemy_circle_point / world_terrain）";
                case "map_point":
                case "over_range":
                    return "点选类形态（enemy_circle_point / world_terrain）";
                default:
                    return "会选目标的形态（self / none 以外）";
            }
        }

        /// <summary>
        /// 解析 06 新键为 <see cref="TargetingOptions"/>。所有键均缺省 = 旧行为；
        /// 写错值/写在不支持它的形态上一律报错（不静默兜底）。
        /// </summary>
        private static bool TryBuildTargetingOptions(
            SkillTargeting kind,
            SkillParamMap map,
            out TargetingOptions options,
            out string error)
        {
            options = null;
            error = null;
            string ctx = "targeting=" + SkillV2Enums.ToWire(kind);
            bool selecting = IsSelectingKind(kind);

            if (!Check06KeyOwner(map, "center", IsCircleFamily(kind), ctx, out error)) return false;
            if (!Check06KeyOwner(map, "map_point", IsPointSelectedKind(kind), ctx, out error)) return false;
            if (!Check06KeyOwner(map, "over_range", IsPointSelectedKind(kind), ctx, out error)) return false;
            if (!Check06KeyOwner(map, "sort_by", selecting, ctx, out error)) return false;
            if (!Check06KeyOwner(map, "creature_filter", selecting, ctx, out error)) return false;
            if (!Check06KeyOwner(map, "include_players", selecting, ctx, out error)) return false;
            if (!Check06KeyOwner(map, "line_of_sight", selecting, ctx, out error)) return false;
            if (!Check06KeyOwner(map, "targeting_phase", selecting, ctx, out error)) return false;

            SkillTargetCenterMode center = SkillTargetCenterMode.Legacy;
            if (map.Has("center") && !SkillTargetVocabulary.TryParseCenter(map.GetRaw("center"), out center))
            {
                error = ctx + " 的 center '" + map.GetRaw("center") + "' 不在词表内（合法值："
                        + SkillTargetVocabulary.CenterChoices() + "）";
                return false;
            }

            SkillTargetSort sortBy = SkillTargetSort.Nearest;
            if (map.Has("sort_by") && !SkillTargetVocabulary.TryParseSortBy(map.GetRaw("sort_by"), out sortBy))
            {
                error = ctx + " 的 sort_by '" + map.GetRaw("sort_by") + "' 不在词表内（合法值："
                        + SkillTargetVocabulary.WireList(SkillTargetVocabulary.SortByNames) + "）";
                return false;
            }

            SkillTargetFilter creatureFilter = SkillTargetFilter.Auto;
            if (map.Has("creature_filter")
                && !SkillTargetVocabulary.TryParseCreatureFilter(map.GetRaw("creature_filter"), out creatureFilter))
            {
                error = ctx + " 的 creature_filter '" + map.GetRaw("creature_filter") + "' 不在词表内（合法值："
                        + SkillTargetVocabulary.WireList(SkillTargetVocabulary.CreatureFilterNames) + "）";
                return false;
            }

            SkillPlayerFilter includePlayers = SkillPlayerFilter.Auto;
            if (map.Has("include_players")
                && !SkillTargetVocabulary.TryParseIncludePlayers(map.GetRaw("include_players"), out includePlayers))
            {
                error = ctx + " 的 include_players '" + map.GetRaw("include_players") + "' 不在词表内（合法值："
                        + SkillTargetVocabulary.IncludePlayersChoices() + "）";
                return false;
            }

            SkillTargetingPhase phase = SkillTargetingPhase.Unspecified;
            if (map.Has("targeting_phase")
                && !SkillTargetVocabulary.TryParseTargetingPhase(map.GetRaw("targeting_phase"), out phase))
            {
                error = ctx + " 的 targeting_phase '" + map.GetRaw("targeting_phase") + "' 不在词表内（合法值："
                        + SkillTargetVocabulary.TargetingPhaseChoices() + "）";
                return false;
            }

            SkillOverRangeMode overRange = SkillOverRangeMode.Clamp;
            bool hasOverRange = map.Has("over_range");
            if (hasOverRange && !SkillTargetVocabulary.TryParseOverRange(map.GetRaw("over_range"), out overRange))
            {
                error = ctx + " 的 over_range '" + map.GetRaw("over_range") + "' 不在词表内（合法值："
                        + SkillTargetVocabulary.WireList(SkillTargetVocabulary.OverRangeNames) + "）";
                return false;
            }

            if (!Check06Flag(map, "line_of_sight", ctx, out error)) return false;
            if (!Check06Flag(map, "map_point", ctx, out error)) return false;

            options = new TargetingOptions(
                center,
                sortBy,
                creatureFilter,
                includePlayers,
                IsFlagOn(map, "line_of_sight"),
                IsFlagOn(map, "map_point"),
                phase,
                overRange,
                hasOverRange);
            return true;
        }

        /// <summary>
        /// 收口片：`composition`/`falloff` 已进 <see cref="SkillParamRules"/> 的 per-kind 放行表（AllowedPayloadKeys）
        /// + 符号键（IsSymbolicPayloadKey）+ 值域校验（CheckPayloadExtensions），本方法退化为纯透传，
        /// 不再把 composition 摘出来单独强校验，也不再拒绝 dot 上写 composition。
        /// </summary>
        private static bool TryValidatePayloadWith06Extras(SkillPayloadSpec spec, out string error)
        {
            error = null;
            return SkillParamRules.TryValidatePayload(spec, out error);
        }

        /// <summary>G10：读 `composition`（缺省返回 null = 旧二分口径；非法值报错不静默兜底）。</summary>
        private static bool TryReadComposition(SkillParamMap map, string ctx, out SkillDamageComposition composition, out string error)
        {
            composition = null;
            error = null;
            if (!map.Has("composition")) return true;
            string compError;
            if (!SkillDamageComposition.TryParse(map.GetRaw("composition"), out composition, out compError))
            {
                error = ctx + " 的 composition 非法：" + compError;
                return false;
            }
            return true;
        }

        /// <summary>
        /// 0/1 开关键：显式写其它值直接报错（`IsFlagOn` 只认 "1"，写 "true" 会静默当关）。
        /// 取值判定复用 <see cref="SkillParamRules.IsFlagValue"/>（与 lint / 编辑器回弹同一真源，不另立字面量）。
        /// 记债：`line_of_sight`/`hover_unit`/`map_point` 尚未进 `SkillParamRules.IsFlagParamKey` 的键集合
        /// （该集合在 SkillV2Enums.cs，归 08 单文件），所以在那边补上之前，这三键的「0/1」校验只能走本方法。
        /// </summary>
        private static bool Check06Flag(SkillParamMap map, string key, string ctx, out string error)
        {
            error = null;
            if (!map.Has(key)) return true;
            string raw = map.GetRaw(key);
            if (SkillParamRules.IsFlagValue(raw)) return true;
            error = ctx + " 的 " + key + " 只能是 0 或 1（实际 '" + raw + "'）";
            return false;
        }

        // ---------------- 投送计划 ----------------

        private static bool TryBuildDelivery(SkillDelivery kind, SkillParamMap map, SkillTargeting targeting,
            out DeliveryPlan plan, out string error)
        {
            plan = null;
            error = null;

            // 退役批 R3a：delivery 级 `pattern` / `spread_deg` 运行期零消费（不使用 pile）；
            // 语法白名单暂留口（active CSV 仍有该键，真删归 R4 CSV 改写批）。
            // 退役批 R3b：delivery 级 `drain_per_sec` 机制已删（v4 零行；域扣租只有 drain_*_pct 三键）。
            // 区域跟随恢复批（zone-follow，2026-12-20）：`follow_caster` 恢复现役（键名单源 ZoneFollowRules.ParamKey）；
            // 计划层归一 = IsFlagOn && ZoneFollowRules.CanFollow(targeting)（远程选点恒 false，§4.6）。

            float interval = map.GetFloat("interval", 0f);
            float tickInterval = kind == SkillDelivery.PersistentZone
                ? map.GetFloat("tick_interval", interval)
                : interval;

            SpecialTraversalMode traversalMode = SpecialTraversalMode.SkyDive;
            // 退役批·R2b：别名 `traversal_mode` 兜底已删（死键清；只认 `mode` 一个键）
            string modeRaw = map.GetRaw(TraversalRules.ModeParamKey);
            bool hasTraversalMode = !string.IsNullOrEmpty(modeRaw) && TraversalRules.TryParseMode(modeRaw, out traversalMode);

            plan = new DeliveryPlan(
                kind,
                ReadInt(map, "count", 0),
                interval,
                map.GetFloat("duration", 0f),
                map.GetFloat("speed", 0f),
                map.GetFloat("distance", 0f),
                map.GetFloat("radius", 0f),
                map.GetFloat("delay", 0f),
                ReadInt(map, "charges", 0),
                map.GetFloat("window", 0f),
                IsFlagOn(map, "lock_move"),
                IsFlagOn(map, "trigger_on_enter"),
                tickInterval,
                map.GetFloat("splash_radius", 0f),
                IsFlagOn(map, "pierce"),
                map.Raw,
                hasTraversalMode,
                traversalMode,
                map.GetFloat(SkillReactiveRules.BlockStunKey, 0f),
                // 片 4c-1（B8）：drain pct 三键（键名单源已在 DeliveryParamKeys；值域由写侧 Slider 把关，
                // 解析层只做脏值归零）。
                SkillZoneDrainRules.SanitizePct(map.GetFloat("drain_spirit_pct", 0f)),
                SkillZoneDrainRules.SanitizePct(map.GetFloat("drain_hp_pct", 0f)),
                SkillZoneDrainRules.SanitizePct(map.GetFloat("drain_stamina_pct", 0f)),
                // 区域跟随恢复批（zone-follow §4.6）：远程选点归一为不跟随（与 lint 红码同判据单源）。
                IsFlagOn(map, ZoneFollowRules.ParamKey) && ZoneFollowRules.CanFollow(targeting));
            return true;
        }

        // ---------------- 负载计划 ----------------

        private static bool TryBuildPayload(SkillPayloadSpec spec, out PayloadPlan plan, out string error)
        {
            plan = null;
            error = null;
            SkillParamMap map = spec.Params ?? SkillParamMap.Empty;
            string ctx = "payload=" + spec.WireName;

            string statRaw = map.GetRaw("stat");
            string flagRaw = map.GetRaw("flag");
            string resourceRaw = map.GetRaw("resource");
            string typeRaw = map.GetRaw("type");

            SkillDebuffKind debuffKind = SkillDebuffKind.Slow;
            bool hasDebuffKind = false;
            SkillResourceKind resource = SkillResourceKind.Hp;
            bool hasResource = false;
            SkillCleanseScope cleanseScope = SkillCleanseScope.All;
            bool hasCleanseScope = false;
            SkillDamageType damageType = SkillDamageType.Slash;
            bool hasDamageType = false;
            StatusStat buffStat = StatusStat.DamagePct;
            bool hasBuffStat = false;

            switch (spec.Kind)
            {
                case SkillPayloadKind.HealResource:
                    if (!SkillResourceVocabulary.TryParse(resourceRaw, out resource))
                    {
                        error = ctx + " 的 resource '" + resourceRaw + "' 不在资源词表内（合法值："
                                + SkillResourceVocabulary.WireList + "）";
                        return false;
                    }
                    hasResource = true;
                    break;

                case SkillPayloadKind.ApplyBuff:
                    if (!SkillBuffVocabulary.TryParse(statRaw, out buffStat))
                    {
                        error = ctx + " 的 stat '" + statRaw + "' 不在增益词表内（合法值："
                                + SkillBuffVocabulary.WireList + "）";
                        return false;
                    }
                    hasBuffStat = true;
                    break;

                case SkillPayloadKind.ApplyDebuff:
                    if (!SkillDebuffVocabulary.TryParse(statRaw, out debuffKind))
                    {
                        error = ctx + " 的 stat '" + statRaw + "' 不在减益词表内（合法值："
                                + SkillDebuffVocabulary.WireList + "）";
                        return false;
                    }
                    hasDebuffKind = true;
                    // 批 3 · P1-8：`type` 在减益块上的第 4 语境 = **引爆伤害类型**（另三语境：cleanse=净化范围 /
                    // break_terrain=地形类型 / damage·dot=伤害类型）。语义解析与 Damage/Dot 分支同款（禁第二套词表）；
                    // **故意不并把上两分支写成 fallthrough**：Damage/Dot 是共享一个 case 的既成结构，
                    // 按规格 M3 锁定「TryParse 全文件 3 处」——本处就是第 3 处。
                    // 不写 type ⇒ hasDamageType 保持 false ⇒ DetonateMark 的 `"damage"` 旧行为逐字节不变。
                    if (typeRaw != null)
                    {
                        if (!SkillDamageTypeVocabulary.TryParse(typeRaw, out damageType))
                        {
                            error = ctx + " 的 type '" + typeRaw + "' 不在伤害类型词表内（合法值："
                                    + SkillDamageTypeVocabulary.WireList + "）";
                            return false;
                        }
                        hasDamageType = true;
                    }
                    break;

                case SkillPayloadKind.Cleanse:
                    if (typeRaw != null)
                    {
                        if (!SkillCleanseVocabulary.TryParse(typeRaw, out cleanseScope))
                        {
                            error = ctx + " 的 type '" + typeRaw + "' 不在净化词表内（合法值："
                                    + SkillCleanseVocabulary.WireList + "）";
                            return false;
                        }
                        hasCleanseScope = true;
                    }
                    break;

                case SkillPayloadKind.BreakTerrain:
                    // R2-D1/C18：`break_terrain` 的 `type` 以前**完全没有编译期校验**（本 switch 无此分支），
                    // 而地形消费端（SkillTargetProvider.BuildTerrainHit）只认 chop/pickaxe/slash/pierce 四值，
                    // 其余一律落 `default: blunt` ⇒ 写 fire/frost/blunt 既能存档又不报错，玩家以为烧起来了。
                    // 接受集单源 = SkillBreakTerrainTypeVocabulary（解析仍复用伤害类型词表，不造第二套）。
                    if (typeRaw != null)
                    {
                        SkillDamageType terrainType;
                        if (!SkillBreakTerrainTypeVocabulary.TryParse(typeRaw, out terrainType))
                        {
                            error = ctx + " 的 type '" + typeRaw + "' 不在破土类型词表内（合法值："
                                    + SkillBreakTerrainTypeVocabulary.WireList + "；其余伤害类型 "
                                    + SkillBreakTerrainTypeVocabulary.RejectedWireList + " 会被当成钝击）";
                            return false;
                        }
                    }
                    break;

                case SkillPayloadKind.Damage:
                case SkillPayloadKind.Dot:
                    if (typeRaw != null)
                    {
                        if (!SkillDamageTypeVocabulary.TryParse(typeRaw, out damageType))
                        {
                            error = ctx + " 的 type '" + typeRaw + "' 不在伤害类型词表内（合法值："
                                    + SkillDamageTypeVocabulary.WireList + "）";
                            return false;
                        }
                        hasDamageType = true;
                    }
                    break;
            }

            // 工单 11：`apply_buff` 的可选副属性（一条 buff 同时给一对主/副属性）
            string stat2Raw = map.GetRaw("stat2");
            StatusStat buffStat2 = StatusStat.DamagePct;
            bool hasBuffStat2 = false;
            if (stat2Raw != null)
            {
                if (!SkillBuffVocabulary.TryParse(stat2Raw, out buffStat2))
                {
                    error = ctx + " 的 stat2 '" + stat2Raw + "' 不在增益词表内（合法值："
                            + SkillBuffVocabulary.WireList + "）";
                    return false;
                }
                hasBuffStat2 = true;
                if (hasBuffStat && buffStat2 == buffStat)
                {
                    error = ctx + " 的 stat 与 stat2 是同一个属性（'" + stat2Raw + "'），一条 buff 里重复声明没有意义";
                    return false;
                }
            }

            // 工单 11：可选效果扩展（未声明时全部取「无影响」的缺省值）。
            // R3a2：suppress_vanilla_ms / tempo_scale / tempo_duration / secondary_* / falloff 五键机制已删，
            // 本处不再解析（这些键即使写在定义里也不产生任何语义）。
            bool hasStagger = map.Has("stagger");
            float staggerMul = map.GetFloat("stagger", 1f);
            bool hasKnockback = map.Has("knockback");
            float knockbackMul = map.GetFloat("knockback", 1f);
            bool hasTerrainMult = map.Has("mult");
            float terrainMult = map.GetFloat("mult", 1f);

            // G9 类别掩码（`break_terrain:mask`）：缺省 = 全类目（旧行为：球内树/石/矿全吃）
            SkillTerrainMask terrainMask = SkillTerrainMask.All;
            bool hasTerrainMask = map.Has("mask");
            if (hasTerrainMask && !SkillTerrainMaskRules.TryParse(map.GetRaw("mask"), out terrainMask))
            {
                error = ctx + " 的 mask '" + map.GetRaw("mask") + "' 非法（合法值："
                        + SkillVocabularyFormat.Join(SkillTerrainMaskRules.Names) + "，或 0..31 位掩码）";
                return false;
            }

            // M8-10 G37 跨技冷却作用域（只在 set_cooldown_or_flag 上被消费；写在别的块上由 per-kind 白名单拒）
            SkillCostRules.CdScope cdScope = SkillCostRules.CdScope.Self;
            SkillCostRules.CdOp cdOp = SkillCostRules.CdOp.Set;
            string cdScopeValue = map.GetRaw("cd_scope_value");
            if (map.Has("cd_scope") && !SkillCostRules.TryParseScope(map.GetRaw("cd_scope"), out cdScope))
            {
                // R2-D2b/H1：合法值文案从词表派生（以前手写一份散文——既漂移又漏了 `group` 别名；
                // 不套外层括注，因为词表文案的别名部分自带括注，套上去会成双括号）
                error = ctx + " 的 cd_scope '" + map.GetRaw("cd_scope") + "' 非法，合法值："
                        + SkillCostRules.ScopeChoices;
                return false;
            }
            if (map.Has("cd_op") && !SkillCostRules.TryParseOp(map.GetRaw("cd_op"), out cdOp))
            {
                // 同上：以前漏写 `shift` 别名（运行时与 lint 都认，报错文案却不提）
                error = ctx + " 的 cd_op '" + map.GetRaw("cd_op") + "' 非法，合法值："
                        + SkillCostRules.OpChoices;
                return false;
            }
            if (cdScope != SkillCostRules.CdScope.Self && string.IsNullOrEmpty(cdScopeValue)
                && (cdScope == SkillCostRules.CdScope.Slot || cdScope == SkillCostRules.CdScope.School
                    || cdScope == SkillCostRules.CdScope.Tag))
            {
                error = ctx + " 的 cd_scope=" + SkillCostRules.ToWire(cdScope)
                        + " 必须同时写 cd_scope_value（槽位号 / 流派名 / 冷却组名）";
                return false;
            }

            SkillDamageComposition composition;
            if (!TryReadComposition(map, ctx, out composition, out error)) return false;

            // 批 3 · S2：五个新键的强类型承接（值域由语法层 SkillParamRules.CheckPayloadExtensions 硬拒，
            // 到这里的值一定是合法区间；本处只负责「键在不在、值是多少」）。
            // stagger_flat：0 也照「已声明」置 Has*（早退条件与执行端都要区分「写了 0」与「没写」）。
            bool hasStaggerFlat = map.Has(PayloadSemanticsKeys.StaggerFlat);
            float staggerFlat = map.GetFloat(PayloadSemanticsKeys.StaggerFlat, 0f);

            plan = new PayloadPlan(
                spec.Kind,
                map.GetFloat("scale", 0f),
                map.GetFloat("ratio", 0f),
                map.GetFloat("amount", 0f),
                map.GetFloat("duration", 0f),
                map.GetFloat("interval", 0f),
                map.GetFloat("radius", 0f),
                map.GetFloat("value", 0f),
                map.GetFloat("cooldown", 0f),
                ReadInt(map, "count", 0),
                ReadInt(map, "max_stacks", 1),
                // M5-part0 承接①：载荷域 `attack_charges`（缺省 0 = 未声明 = 旧行为）。
                // 键名单源 = SkillParamRules.AttackChargesKey（载荷域专属，禁裸写第二份字面量）。
                // 值域（整数 [1, 99]）由语法层 SkillParamRules 硬拒，非法定义根本到不了这里。
                ReadInt(map, SkillParamRules.AttackChargesKey, 0),
                // P2-5 承接：块级条件由降型层逐块搬到 <see cref="SkillPayloadSpec.Condition"/>，
                // 本处原样搬进计划（null = 无条件 = 515 条内置库今天的逐字节旧行为）。
                spec.Condition,
                statRaw,
                flagRaw,
                resourceRaw,
                typeRaw,
                debuffKind,
                hasDebuffKind,
                resource,
                hasResource,
                cleanseScope,
                hasCleanseScope,
                damageType,
                hasDamageType,
                buffStat,
                hasBuffStat,
                stat2Raw,
                buffStat2,
                hasBuffStat2,
                map.GetFloat("value2", 0f),
                staggerMul,
                hasStagger,
                knockbackMul,
                hasKnockback,
                terrainMult,
                hasTerrainMult,
                terrainMask,
                hasTerrainMask,
                composition,
                map,
                cdScope,
                cdScopeValue,
                cdOp,
                staggerFlat,
                hasStaggerFlat,
                // 片 4a-2（B-new-1）：缺键态逐值承接（spec.Timing=null 表示 JSON 里没有该键）
                spec.Timing);
            return true;
        }

        // ---------------- 通用小工具 ----------------

        private static int ReadInt(SkillParamMap map, string key, int fallback)
        {
            float v;
            if (!map.TryGetFloat(key, out v)) return fallback;
            return (int)Math.Round(v, MidpointRounding.AwayFromZero);
        }

        private static bool IsFlagOn(SkillParamMap map, string key)
        {
            return string.Equals(map.GetRaw(key), "1", StringComparison.Ordinal);
        }

        private static bool CompileFailed(ActiveSkillRowV2 row, string detail, out SkillPrimitivePlan plan, out string error)
        {
            plan = null;
            string id = string.IsNullOrEmpty(row.SkillId) ? "<未知技能>" : row.SkillId;
            string line = row.Line > 0 ? (" 第 " + row.Line.ToString(CultureInfo.InvariantCulture) + " 行") : "";
            error = "技能 " + id + line + " 的原语计划编译失败：" + detail;
            return false;
        }
    }
}
