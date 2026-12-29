using System;
using System.Collections.Generic;
using System.Globalization;

namespace DouluoDalu
{
    /// <summary>
    /// 位移距离语义（G15）：`delivery_params.distance_mode`。
    /// 缺省 = <see cref="Fixed"/>（按 `distance` 固定值位移）= 旧行为，基线 505 行零变化。
    /// </summary>
    public enum SkillDistanceMode
    {
        /// <summary>`fixed`：固定最远距离（旧行为，取 `distance` 参数）。</summary>
        Fixed = 0,
        /// <summary>`aim_point`：以鼠标/瞄准点距离为准，超过 `distance` 时按 `distance` 截断。</summary>
        AimPoint = 1,
        /// <summary>`to_target`：位移到主目标脚下（碰撞前停下），同样受 `distance` 上限截断。</summary>
        ToTarget = 2,
        /// <summary>`input_direction`（批 3 · P1-6）：方向 = 归一化水平移动输入（<c>Character.GetMoveDir()</c>），距离 = `distance`；无输入时回落朝向。</summary>
        InputDirection = 3
    }

    /// <summary>
    /// 传送目的地语义（G3）：`delivery_params.destination_mode`。
    /// 该键**存在即代表传送语义**（G3 传送效果块自身变体）；缺省不写 = 普通位移（旧行为）。
    /// </summary>
    public enum SkillDestinationMode
    {
        /// <summary>`none`：不传送（普通位移）。编辑器种子缺省值用它，保证新建技能不会静默变成传送。</summary>
        None = 0,
        /// <summary>`to_aim_point`：传送到本次施法的瞄准点。</summary>
        ToAimPoint = 1,
        /// <summary>`to_origin`：传回本次施法起点（闪回 / 回溯）。</summary>
        ToOrigin = 2,
        /// <summary>
        /// `to_caster`：传送到施法者当前位置（自身变体等价原地）。
        /// <para><b>为什么保留（尘 2026-12-09 裁决，推翻 C18）</b>：`teleport_targets` 效果块的「把目标拉到
        /// 我身边」就是本值（设计 §21.3，−1 分）；撤掉它等于撤掉拉人能力。C18 的本意只是「dash 自身位移域
        /// 用它等价原地、不划算」，不是「全局删枚举」—— 4c-2 施工误读为全局撤，本值已恢复。</para>
        /// </summary>
        ToCaster = 3,
        /// <summary>`to_marked_point`：传送到已标记点（阶段1 与 <see cref="ToAimPoint"/> 同源，06 单 map_point 落地后改读地图标记点）。</summary>
        ToMarkedPoint = 4,
        /// <summary>
        /// `to_throw_mark`（B 波 T）：传送到**最近一次投掷武器的落点**（<see cref="ThrowReturnRules.MarkValidSeconds"/> 内有效，取后即清）。
        /// 无落点 ⇒ 回落瞄准点并提示（规格 T7），不整发拒绝：把矛扔出去了却因为读秒超时罚一次施法，比降级更糟。
        ///
        /// <para><b>它不是 `teleport_targets` 的第五态</b>：那张四态词表是 `teleport_targets` 效果块的取值域，
        /// 派生自本表并**显式排掉** `none` 与本值（见 <see cref="BuildTeleportDestinationNames"/>）。
        /// 漏排的后果不是红字而是静默死值：编辑器会允许写一个没人实现的目的地。</para>
        /// </summary>
        ToThrowMark = 5,

        // `behind_target`（P2-4）：落到主目标**身后**（目标朝向反方向 × 背距，背距解算单源 SkillBackstabRules.ResolveBehindPoint）。
        // 与 to_throw_mark 同类：它是**自身位移**的目的地（选区/本机），不是 teleport_targets 的取值
        //（那张四态词表派生自本表并显式排掉 none / to_throw_mark / behind_target，漏排 = 编辑器允许写一个没人实现的目的地）。
        BehindTarget = 6,

        /// <summary>
        /// `to_marked_point_plain`（片 4c-2 / 待办#16）：**纯地图传送**，与 <see cref="ToMarkedPoint"/> 共用全部
        /// 「地图选点」语义（不限距离、区块未加载拒绝+退费、落点丢失硬拒），**只差一点：不演陨石天降**
        ///（判别单源 <see cref="SkillDisplacementRules.UsesMeteorDescent"/>）。
        ///
        /// <para><b>为什么另开一个值而不是改旧值</b>：`ToMarkedPoint` 的 150 米砸落 7 秒演出是**龙王真身的待用实现**
        ///（<c>MeteorDescentRuntime</c>，数据当前零使用但代码完整），尘 2026-12-08 拍板「禁止改动其行为，工坊另开新值走纯传送」。
        /// 纯传送无轨迹无风险，用 10 秒站桩引导补上风险抵押（价 −20 + 强制引导，见
        /// <see cref="SkillDisplacementRules.PlainForcedChannelSeconds"/>）。</para>
        ///
        /// <para><b>序数 7 是追加而不是插队</b>：插在中间会把既有成员序数整体推移，旧序列化/旧端读数会静默换义。</para>
        /// </summary>
        ToMarkedPointPlain = 7
    }

    /// <summary>
    /// 一份 `delivery_params` 里的位移语义快照（纯值对象，Core 层零 Unity 依赖）。
    /// <see cref="IsDefault"/> 为真 ⇒ 消费端必须原样走旧位移路径（固定方向 + 固定距离）。
    /// </summary>
    public readonly struct SkillDisplacementSpec
    {
        public readonly SkillDistanceMode DistanceMode;
        public readonly SkillDestinationMode DestinationMode;
        /// <summary>是否显式写了 `distance_mode`（未写 = <see cref="SkillDistanceMode.Fixed"/> 旧行为）。</summary>
        public readonly bool HasDistanceMode;
        /// <summary>是否显式写了 `destination_mode`（写了 = G3 传送语义）。</summary>
        public readonly bool HasDestinationMode;

        public SkillDisplacementSpec(SkillDistanceMode distanceMode, bool hasDistanceMode,
                                     SkillDestinationMode destinationMode, bool hasDestinationMode)
        {
            DistanceMode = distanceMode;
            HasDistanceMode = hasDistanceMode;
            DestinationMode = destinationMode;
            HasDestinationMode = hasDestinationMode;
        }

        /// <summary>G3 自身变体：是否走传送（瞬移落点）而非沿路推进。写了 `destination_mode=none` 也不算传送。</summary>
        public bool Teleports { get { return HasDestinationMode && DestinationMode != SkillDestinationMode.None; } }

        /// <summary>
        /// 行为上是否等价于旧位移（= 必须零改动走旧路径）：不传送且距离语义为 fixed。
        /// 注意：编辑器种子会显式落 `distance_mode=fixed`（防静默删键），那种情况也算「旧行为」，
        /// 否则新建技能会多跑一遍新路径、多发一条提示。
        /// </summary>
        public bool IsDefault { get { return !Teleports && DistanceMode == SkillDistanceMode.Fixed; } }

        public static readonly SkillDisplacementSpec Default =
            new SkillDisplacementSpec(SkillDistanceMode.Fixed, false, SkillDestinationMode.None, false);
    }

    /// <summary>
    /// 地图选点远程传送的**落点拒绝原因**（m8-s07-meteor 片 2.1 / 红队 A4 下沉）：判据全部在 Core 纯函数里，
    /// 宿主只负责反射取数（已探索 / area ready / 地面高 / 水面高）并把布尔与数值吐进来。
    /// 为什么要一个枚举：旧写法把四道门写成宿主层的一串 `if + Report`，红队实测「反转 IsAreaReady / 埋地 0.5m /
    /// 距离上限」这类变异**全绿**（宿主几何离线不可测）。枚举 + 真值表之后，每一道门都有可测出点。
    /// </summary>
    public enum MarkedPointLandingRejection
    {
        /// <summary>放行。</summary>
        None = 0,
        /// <summary>施法者在室内/地牢域：原版 `InInterior` 就是 `position.y &gt; 3000`，地图选点的高度永远是 y=0
        /// ⇒ 室内往外传送必然是域跳转（进虚空/穿墙），整条拒绝。</summary>
        CasterIndoors = 1,
        /// <summary>落点水平距离是**垃圾输入**（NaN / ±∞）：脏数据不当合法落点，也不拿它猜坐标 ⇒ 拒。
        /// 口径变更（m8-s07-meteor 片 9，尘 2026-12-03 拍板）：**距离上限已取消**，任意有限距离都放行；
        /// 本枚举成员只拦「算不出数」的那种距离（旧名 `<c>TooFar</c>` 已随上限一起删除）。</summary>
        InvalidDistance = 2,
        /// <summary>落点未探索（G2 判据复用 <see cref="SkillDisplacementRules.ShouldRejectUnexplored"/>；拿不到 Minimap 则放行）。</summary>
        Unexplored = 3,
        /// <summary>落点区块未加载（`ZNetScene.IsAreaReady` 不过）——`MoveCharacterSafely` 不加载区块。</summary>
        AreaNotReady = 4,
        /// <summary>取不到地面高（`ZoneSystem.GetSolidHeight` 失败）：不猜 y，直接拒。</summary>
        NoGround = 5,
        /// <summary>落点在水面下深过膝深（`SkillDashPhysicsRules.IsUnderwaterLanding`）。</summary>
        Underwater = 6
    }

    /// <summary>
    /// 落点判定结果：<see cref="Allowed"/> 为真时 <see cref="LandingY"/> 是补算后的落地高度
    /// （= `groundY + MapPointLandingHeightOffsetMeters`）；拒绝时 <see cref="LandingY"/> 无意义（NaN）。
    /// 把高度也放进返回值，是为了让「埋地 0.5m」这类变异在 Core 层就能被打中（红队 A4 点名）。
    ///
    /// m8-s07-meteor 片 3：<see cref="UseDistantTeleport"/> = 「这一发必须走原版 <c>Player.TeleportTo(distant:true)</c>」
    /// ——判定为「区块没就绪但允许远程传送」时置真（宿主据此决定执行路径，**不再把 AreaNotReady 一律当拒绝**）。
    /// </summary>
    public readonly struct MarkedPointLandingVerdict
    {
        public readonly MarkedPointLandingRejection Rejection;
        public readonly float LandingY;
        public readonly bool UseDistantTeleport;

        public MarkedPointLandingVerdict(MarkedPointLandingRejection rejection, float landingY)
            : this(rejection, landingY, false)
        {
        }

        public MarkedPointLandingVerdict(MarkedPointLandingRejection rejection, float landingY, bool useDistantTeleport)
        {
            Rejection = rejection;
            LandingY = landingY;
            UseDistantTeleport = useDistantTeleport;
        }

        public bool Allowed { get { return Rejection == MarkedPointLandingRejection.None; } }
    }

    /// <summary>
    /// M8-08 位移语义纯规则（Core 层，零 Unity / BepInEx / Harmony 引用，xUnit 可直测）：
    /// ① `distance_mode` 三态解析与距离解算（G15）；
    /// ② `destination_mode` 四态解析（G3 自身变体）；
    /// ③ 已探索区域校验的纯判定（G2，原版 Minimap.IsExplored 取证见 dd-backlog）；
    /// ④ 单源枚举表族（N12：枚举键走枚举校验，不再被「取值不是数字」误判）；
    /// ⑤ 地图选点传送的判据（m8-s07-meteor 片 2 建、片 9 改：`to_marked_point` + 确有选点 ⇒ **不限距离**，其余仍 40m）。
    /// 铁律：缺省（两个键都不写）必须逐字段等价于旧行为。
    /// </summary>
    public static class SkillDisplacementRules
    {
        /// <summary>位移距离语义键（G15）。</summary>
        public const string DistanceModeKey = "distance_mode";

        /// <summary>传送目的地语义键（G3）。</summary>
        public const string DestinationModeKey = "destination_mode";

        /// <summary>距离下限（米）：比这更短的位移没有意义，按「原地」处理。</summary>
        public const float MinTravelDistanceMeters = 0.3f;

        /// <summary>
        /// 「**没有距离上限**」的唯一表达（米）：`+∞`（m8-s07-meteor 片 9，尘 2026-12-03 拍板「取消上限」）。
        ///
        /// <para><b>为什么取消</b>：地图选点是玩家亲手在**已探索亮区**点的绝对坐标，原版
        /// `Player.TeleportTo(pos, rot, distant:true)` 支持任意距离（区块载入在传送阶段完成，16s 超时兜底已有）
        /// ⇒ 片 2 的 500m 只是「一张已探索大岛的量级」的经验值，会把跨洋/跨大陆的正当需求判成拒绝。</para>
        ///
        /// <para><b>为什么仍是一个常量、且是 +∞ 而不是 0 或「删函数」</b>：宿主
        /// `ResolveTeleportDestination` 的截断式 `dist &gt; max ? dir×max : flat` 是三条旧语义（40m 收口）共用的一行，
        /// 把「无上限」表达成同一个 `float` 入参就不必在宿主加 if；`+∞` 让那条式子恒为假 ⇒ 落点精确等于玩家点的坐标
        /// （**绝不静默改落点**，片 2.1 红队 B2 的原意保住）。</para>
        ///
        /// <para><b>单源约束</b>：宿主与测试禁再写 500（或任何有限上限）；距离下限
        /// <see cref="MinTravelDistanceMeters"/> 与它无关，仍管「太近 = 原地」。</para>
        /// </summary>
        public const float UnboundedDistanceMeters = float.PositiveInfinity;

        /// <summary>
        /// 地图选点传送的落地高度补量（米）：与**原版** `Player.UpdateTeleport` 的 distant 兜底同口径
        /// （`position.y = ZoneSystem.instance.GetSolidHeight(target) + 0.5f`，反编译 `Player.cs:5988-5993`），
        /// 抬 0.5m 让胶囊体不陷进地面，也不至于悬空（下一物理 tick 自然贴地）。
        /// </summary>
        public const float MapPointLandingHeightOffsetMeters = 0.5f;

        /// <summary>`to_target` 贴到目标身前的安全余量（米）：再留一点空隙，避免卡进目标胶囊体。</summary>
        public const float TargetContactBufferMeters = 0.35f;

        // ---------------- 纯地图传送（plain）的强制引导（片 4c-2 / B7） ----------------

        /// <summary>
        /// 纯地图传送的强制引导时长（秒，设计 §17.4 固定 10）。
        /// <para><b>为什么要强制</b>：`to_marked_point` 靠「150 米砸落 7 秒（不可控、有风险）」当抵押；
        /// plain 无轨迹、必达、零风险 ⇒ 用 10 秒站桩补上风险抵押。写真：短于本值或还能边跑边传 = −20 定价凭空打折。</para>
        /// </summary>
        public const float PlainForcedChannelSeconds = 10f;

        /// <summary>`delivery_params.duration`（引导时长键，与宿主引导矩阵同一键）。</summary>
        public const string PlainChannelDurationKey = "duration";

        /// <summary>`delivery_params.lock_move`（旧锁移动旋钮：1 = 锁死，0 = 自由）。</summary>
        public const string PlainChannelLockMoveKey = "lock_move";

        /// <summary>`channel.move_policy`（新锁移动旋钮，写侧/适配器换算成 `lock_move`；两个键哪个到都算）。</summary>
        public const string PlainChannelMovePolicyKey = "move_policy";

        /// <summary>`move_policy` 的「锁死」值（其余档均不算满足强制引导）。</summary>
        public const string PlainChannelMovePolicyLocked = "locked";

        /// <summary>本目的地语义是否**必须**配强制引导（只认 plain；其余六值零要求）。</summary>
        public static bool RequiresPlainForcedChannel(SkillDestinationMode mode)
        {
            return mode == SkillDestinationMode.ToMarkedPointPlain;
        }

        /// <summary>
        /// 强制引导是否达标：必须是持续引导投送（`channel_hold`）+ 时长 ≥ <see cref="PlainForcedChannelSeconds"/> + 锁移动。
        /// **不设部分达标档**（短了就是没补上风险抵押，不能只扣一点分放行）；
        /// 判据单源：lint 红（不允许保存）与写侧自动切（选中 plain 就直接补上三件）共读本函数，禁各写一份。
        /// 时长比较带 1e-4 容差（浮点文本往返：`10.0` 可能落成 9.9999999）。
        /// </summary>
        public static bool SatisfiesPlainForcedChannel(bool isChannelHold, float durationSeconds, bool moveLocked)
        {
            if (!isChannelHold || !moveLocked) return false;
            if (float.IsNaN(durationSeconds) || float.IsInfinity(durationSeconds)) return false;
            return durationSeconds + 1e-4f >= PlainForcedChannelSeconds;
        }

        public static readonly IReadOnlyList<string> DistanceModeWireNames = new[]
        {
            "fixed", "aim_point", "to_target", "input_direction"
        };

        public static readonly IReadOnlyList<string> DestinationModeWireNames = new[]
        {
            "none", "to_aim_point", "to_origin", "to_caster", "to_marked_point", "to_marked_point_plain", "to_throw_mark", "behind_target"
        };

        /// <summary>
        /// `teleport_targets` 效果块可用的目的地**四态**（M8-R3-c/D6）：`DestinationModeWireNames` 去掉 `none`
        /// 与 `to_throw_mark`（B 波 T / 审察 M5）。
        /// 口径说明：`none` 在 `dash_move` 上是合法的「不传送」（= 旧行为开关），但对「传送目标」这个效果块
        /// 等于整块空操作，因此语法层与 lint 红都拒收 —— 派生自同一张表，禁手写第二份四值清单。
        /// `to_throw_mark` 同理但理由不同：它是**自身位移**的目的地（落点在本机账本里），
        /// `teleport_targets` 是「把别人传过来」的效果块，那边没有落点账本 ⇒ 必须是死值，故显式排掉。
        /// </summary>
        public static readonly IReadOnlyList<string> TeleportDestinationWireNames =
            BuildTeleportDestinationNames();

        private static IReadOnlyList<string> BuildTeleportDestinationNames()
        {
            var list = new List<string>();
            // 排除项 ≥2：`none`（= 不传送）与 `to_throw_mark`（= 自身位移落点，见拍板 #7 / 审察 M5）。
            // R3-c-r4：字面量单源化——过滤键从 ToWire 取（改名只改一处，不会静默退化成五态）。
            for (int i = 0; i < DestinationModeWireNames.Count; i++)
            {
                if (string.Equals(DestinationModeWireNames[i], ToWire(SkillDestinationMode.None), StringComparison.Ordinal)) continue;
                if (string.Equals(DestinationModeWireNames[i], ToWire(SkillDestinationMode.ToThrowMark), StringComparison.Ordinal)) continue;
                // P2-4：behind_target 需要选中目标 + 选区快照，teleport_targets（把别人传过来）那边没有这套上下文 ⇒ 死值，排除。
                if (string.Equals(DestinationModeWireNames[i], ToWire(SkillDestinationMode.BehindTarget), StringComparison.Ordinal)) continue;
                // 片 4c-2：`to_marked_point_plain` 是**自身**纯传送（配强制 10 秒引导与 −20 定价）；
                // teleport_targets 是「把别人送走」的效果块，它没有引导也没有那笔定价 ⇒ 收进来就是死值，排除。
                // 送到地图标记点这一能力在 teleport_targets 域仍由 to_marked_point 承载（同一落点语义，无自身演出）。
                if (string.Equals(DestinationModeWireNames[i], ToWire(SkillDestinationMode.ToMarkedPointPlain), StringComparison.Ordinal)) continue;
                list.Add(DestinationModeWireNames[i]);
            }
            return list;
        }

        /// <summary>`teleport_targets` 目的地四态文案（编辑器下拉 / 错误提示共用同一张表）。</summary>
        public static string TeleportDestinationWireList { get { return string.Join(", ", TeleportDestinationWireNames); } }

        /// <summary>`distance_mode` 合法值文案（lint/运行时错误提示共用）。</summary>
        public static string DistanceModeWireList { get { return string.Join(", ", DistanceModeWireNames); } }

        /// <summary>`destination_mode` 合法值文案。</summary>
        public static string DestinationModeWireList { get { return string.Join(", ", DestinationModeWireNames); } }

        // ---------------- 解析 ----------------

        public static string ToWire(SkillDistanceMode mode)
        {
            switch (mode)
            {
                case SkillDistanceMode.Fixed: return "fixed";
                case SkillDistanceMode.AimPoint: return "aim_point";
                case SkillDistanceMode.ToTarget: return "to_target";
                case SkillDistanceMode.InputDirection: return "input_direction";
                default: throw new ArgumentOutOfRangeException("mode");
            }
        }

        public static string ToWire(SkillDestinationMode mode)
        {
            switch (mode)
            {
                case SkillDestinationMode.None: return "none";
                case SkillDestinationMode.ToAimPoint: return "to_aim_point";
                case SkillDestinationMode.ToOrigin: return "to_origin";
                case SkillDestinationMode.ToCaster: return "to_caster";
                case SkillDestinationMode.ToMarkedPoint: return "to_marked_point";
                case SkillDestinationMode.ToMarkedPointPlain: return "to_marked_point_plain";
                case SkillDestinationMode.ToThrowMark: return "to_throw_mark";
                case SkillDestinationMode.BehindTarget: return "behind_target";
                default: throw new ArgumentOutOfRangeException("mode");
            }
        }

        /// <summary>
        /// 解析距离语义：大小写 / 下划线 / 连字符 / 空格不敏感（剥非字母数字再小写比对），
        /// 与 <see cref="TraversalRules.TryParseMode"/> 同一套宽容口径。空串 = 未声明，返回 false。
        /// </summary>
        public static bool TryParseDistanceMode(string raw, out SkillDistanceMode mode)
        {
            mode = SkillDistanceMode.Fixed;
            string key = NormalizeToken(raw);
            if (key.Length == 0) return false;
            switch (key)
            {
                case "fixed": mode = SkillDistanceMode.Fixed; return true;
                case "aimpoint": mode = SkillDistanceMode.AimPoint; return true;
                case "totarget": mode = SkillDistanceMode.ToTarget; return true;
                case "inputdirection": mode = SkillDistanceMode.InputDirection; return true;
                default: return false;
            }
        }

        /// <summary>
        /// `teleport_targets` 效果块的目的地取值校验（M8-R3-c/D6）——**语法层与 lint 红共用的唯一判据**：
        /// 取值必须在四态内（`none` 拒收：没有目的地就没有传送）。
        /// 返回 false 时 <paramref name="error"/> 是可直接拼进报错的人话原因（不含 payload 主语）。
        /// </summary>
        public static bool TryResolveTeleportDestinationMode(string raw, out SkillDestinationMode mode, out string error)
        {
            error = null;
            if (!TryParseDestinationMode(raw, out mode))
            {
                error = "目的地模式 '" + (raw ?? "") + "' 不在四态内（合法值：" + TeleportDestinationWireList + "）";
                return false;
            }
            if (mode == SkillDestinationMode.None)
            {
                error = "目的地模式不能是 none（none = 不传送，对「传送目标」效果块等于整块空操作）"
                        + "，请从四态里选一个：" + TeleportDestinationWireList;
                return false;
            }
            // B 波 T / 审察 M5：**能解析 ≠ 能当「传送目标」用**。`to_throw_mark` 是自身位移的目的地
            //（落点在本机账本里），而 teleport_targets 是「把别人传过来」的效果块，那边根本没有账本。
            // 只把它们从词表里删掉是不够的：本函数只查「可解析 + 不是 none」的话，语法层仍会放行
            // 一个没人实现的目的地（能写、跑起来静默无效的死值）。故这里必须再过一道**与四态表同源**的成员判定。
            if (!IsTeleportDestinationState(mode))
            {
                error = "目的地模式 '" + (raw ?? "") + "' 不是「传送目标」可用的四态取值（合法值：" + TeleportDestinationWireList + "）";
                return false;
            }
            return true;
        }

        /// <summary>
        /// 目的地模式能不能当 `teleport_targets` 的取值（四态成员判定）。
        /// 判据**从 <see cref="TeleportDestinationWireNames"/> 反查**，不另写第二份名单（新增模式的默认结论 = 不行，fail-closed）。
        /// </summary>
        public static bool IsTeleportDestinationState(SkillDestinationMode mode)
        {
            if (mode == SkillDestinationMode.None) return false;
            // 未定义的枚举值（脏数据/旧档）不是四态；用 Enum.IsDefined 先挡，不靠 ToWire 抛异常再接
            // （异常即控制流会被 Gate b 的静默 catch 棘轮记账，也会在热路径上白付栈展开）。
            if (!Enum.IsDefined(typeof(SkillDestinationMode), mode)) return false;
            string wire = ToWire(mode);
            for (int i = 0; i < TeleportDestinationWireNames.Count; i++)
            {
                if (string.Equals(TeleportDestinationWireNames[i], wire, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        /// <summary>解析目的地语义（宽容口径同上）。</summary>
        public static bool TryParseDestinationMode(string raw, out SkillDestinationMode mode)
        {
            mode = SkillDestinationMode.None;
            string key = NormalizeToken(raw);
            if (key.Length == 0) return false;
            switch (key)
            {
                case "none": mode = SkillDestinationMode.None; return true;
                case "toaimpoint": mode = SkillDestinationMode.ToAimPoint; return true;
                case "toorigin": mode = SkillDestinationMode.ToOrigin; return true;
                case "tocaster": mode = SkillDestinationMode.ToCaster; return true;
                case "tomarkedpoint": mode = SkillDestinationMode.ToMarkedPoint; return true;
                case "tomarkedpointplain": mode = SkillDestinationMode.ToMarkedPointPlain; return true;
                case "tothrowmark": mode = SkillDestinationMode.ToThrowMark; return true;
                case "behindtarget": mode = SkillDestinationMode.BehindTarget; return true;
                default: return false;
            }
        }

        /// <summary>
        /// 从一段 `delivery_params` 原文读位移语义。
        /// 未写两个键 ⇒ 成功返回默认 spec（<see cref="SkillDisplacementSpec.IsDefault"/> 为真）；
        /// 写了但取值非法 ⇒ 返回 false + 人话 error（消费端据此走统一失败反馈，而不是静默按缺省跑）。
        /// </summary>
        public static bool TryResolve(string deliveryParams, out SkillDisplacementSpec spec, out string error)
        {
            spec = SkillDisplacementSpec.Default;
            error = null;

            SkillParamMap map;
            if (!SkillParamSyntax.TryParseParamMap(deliveryParams, out map, out error)) return false;
            return TryResolve(map, out spec, out error);
        }

        /// <summary>同上，直接吃已解析好的 `delivery_params` 字典（宿主/测试已有集合时不必绕回字符串）。</summary>
        public static bool TryResolve(SkillParamMap map, out SkillDisplacementSpec spec, out string error)
        {
            spec = SkillDisplacementSpec.Default;
            error = null;
            if (map == null || map.IsEmpty) return true;

            bool hasDistance = map.Has(DistanceModeKey) && !string.IsNullOrWhiteSpace(map.GetRaw(DistanceModeKey));
            bool hasDestination = map.Has(DestinationModeKey) && !string.IsNullOrWhiteSpace(map.GetRaw(DestinationModeKey));
            if (!hasDistance && !hasDestination) return true;

            SkillDistanceMode distanceMode = SkillDistanceMode.Fixed;
            if (hasDistance && !TryParseDistanceMode(map.GetRaw(DistanceModeKey), out distanceMode))
            {
                error = "参数 '" + DistanceModeKey + "' 只能是 " + DistanceModeWireList
                        + "（实际 '" + map.GetRaw(DistanceModeKey) + "'）";
                return false;
            }

            SkillDestinationMode destinationMode = SkillDestinationMode.None;
            if (hasDestination && !TryParseDestinationMode(map.GetRaw(DestinationModeKey), out destinationMode))
            {
                error = "参数 '" + DestinationModeKey + "' 只能是 " + DestinationModeWireList
                        + "（实际 '" + map.GetRaw(DestinationModeKey) + "'）";
                return false;
            }

            spec = new SkillDisplacementSpec(distanceMode, hasDistance, destinationMode, hasDestination);
            return true;
        }

        /// <summary>
        /// 批 3 · P1-6：「这一发要不要按移动输入方向闪」的**唯一谓词**（M6 核心锁）。
        /// 必须同时满足：①投送是 <see cref="SkillDelivery.DashMove"/>；②<see cref="SkillDisplacementSpec"/>
        /// 显式写了 <c>distance_mode</c>；③取值恰为 <see cref="SkillDistanceMode.InputDirection"/>。
        /// 只判投送形态不判值 ⇒ aim_point/fixed/to_target 被误伤（R1 的错）；判值不判形态 ⇒ 其它投送
        /// 共享的 distance_mode 键被误伤。宿主 <see cref="SkillDashSweep.ResolveDashDir"/> 只调本函数，
        /// 禁在宿主另写字符串比较。
        /// </summary>
        public static bool ShouldUseInputDirection(SkillDelivery deliveryKind, SkillDisplacementSpec spec)
        {
            return deliveryKind == SkillDelivery.DashMove
                && spec.HasDistanceMode
                && spec.DistanceMode == SkillDistanceMode.InputDirection;
        }

        // ---------------- G15 距离解算 ----------------

        /// <summary>
        /// 按距离语义解算本次位移距离（米）。
        /// <paramref name="configuredMax"/> = `distance` 参数（已由 <see cref="TraversalRules.ResolveMaxDistance"/> 收口）；
        /// <paramref name="aimDistance"/> = 施法者到瞄准点的水平距离（&lt;=0 表示无瞄准点）；
        /// <paramref name="targetDistance"/> = 施法者到主目标的水平距离（&lt;=0 表示无目标）；
        /// <paramref name="contactStopDistance"/> = 与目标胶囊体半径之和等「贴身前必须扣掉」的距离。
        /// 结果恒落在 [0, configuredMax]，且 [0, <see cref="MinTravelDistanceMeters"/>) 视为「原地」返回 0。
        /// </summary>
        public static float ResolveTravelDistance(
            SkillDistanceMode mode,
            float configuredMax,
            float aimDistance,
            float targetDistance,
            float contactStopDistance)
        {
            float cap = configuredMax > 0f ? configuredMax : 0f;
            if (cap <= 0f) return 0f;

            float resolved;
            switch (mode)
            {
                case SkillDistanceMode.AimPoint:
                    resolved = aimDistance > 0f ? Math.Min(cap, aimDistance) : cap;
                    break;
                case SkillDistanceMode.ToTarget:
                    if (targetDistance > 0f)
                    {
                        float stop = Math.Max(0f, contactStopDistance);
                        resolved = Math.Min(cap, targetDistance - stop);
                    }
                    else
                    {
                        // 没有主目标：退回「鼠标所指距离」口径（再退化就是固定最远）
                        resolved = aimDistance > 0f ? Math.Min(cap, aimDistance) : cap;
                    }
                    break;
                // 批 3 · P1-6：输入方向只改**方向**不改**距离** ⇒ 距离 = 上限（与 fixed 同解）；
                // 显式分支（不是走 default）钉死「新增值必须逐个写进来」的扩展纪律。
                case SkillDistanceMode.InputDirection:
                    resolved = cap;
                    break;
                default:
                    resolved = cap;
                    break;
            }

            if (resolved < MinTravelDistanceMeters) return 0f;
            return Math.Min(resolved, cap);
        }

        /// <summary>
        /// 这一发是不是「**地图选点传送**」：目的地模式必须是 `to_marked_point` **且** 施放时确有地图选点。
        /// 两者缺一即不是地图选点传送——片 3 起这种「写了 to_marked_point 但没点地图」的一发**直接拒**
        /// （<see cref="SkillCastFailure.NoMapPoint"/>，退魂力不进 CD），不再回退成 40m 瞄准点传送
        /// （旧回退 = 静默超远程/意外位移，尘 2026-12-03 拍板删掉）。
        /// 判据单源：距离上限（<see cref="ResolveTeleportMaxDistance"/>）与走廊扫掠跳过（宿主
        /// `TraversalRuntime.ResolveDisplacementTarget`）两处都只认本函数，禁各写一份。
        /// </summary>
        public static bool IsMarkedPointTeleport(bool hasMapPoint, SkillDestinationMode mode)
        {
            return hasMapPoint && IsMarkedPointSource(mode);
        }

        /// <summary>
        /// 目的地语义是否属于「地图选点来源」两值（`to_marked_point` / `to_marked_point_plain`）。
        /// **单源判据**：三判据（<see cref="IsMarkedPointTeleport"/> / <see cref="ShouldRejectMissingMarkedPoint"/> /
        /// <see cref="ShouldRefundOnMarkedPointReject"/>）与审计授权（<see cref="ResolveAuditAuthorizedMeters"/>）全部只认本函数；
        /// 禁在各处各写一份 `mode == ToMarkedPoint || mode == ToMarkedPointPlain`（漏一处就是「只有一种地图传送不限距离」）。
        /// </summary>
        public static bool IsMarkedPointSource(SkillDestinationMode mode)
        {
            return mode == SkillDestinationMode.ToMarkedPoint || mode == SkillDestinationMode.ToMarkedPointPlain;
        }

        /// <summary>
        /// 这一发要不要走**陨石天降演出**（只认旧值 `to_marked_point`，设计 §17.4 ②）。
        /// 与 <see cref="IsMarkedPointSource"/> 的关系：演与不演是两值**唯一的**差异（纯传送直接落地）。
        /// 宿主交本体执行权给演出控制器前必过本门，否则 plain 也会被抬到高空砸下来（待办#16 的全部意义就没了）。
        /// </summary>
        public static bool UsesMeteorDescent(SkillDestinationMode mode)
        {
            return mode == SkillDestinationMode.ToMarkedPoint;
        }

        /// <summary>
        /// m8-s07-meteor 片 3：「写了 `to_marked_point` 但施放时没有落点」⇒ 整发硬拒（<see cref="SkillCastFailure.NoMapPoint"/>）。
        /// 为什么不再回退瞽准点（片 2 的旧行为）：地图选点技的**全部意图**就是「去我点的地方」，
        /// 没点就往鼠标方向穿 40m 是另一个动作（且会推开蓄力/演出预留）；玩家看到的是「技能自己乱跑」。
        /// 与 <see cref="IsMarkedPointTeleport"/> 的关系：两者互补不相交——本函数为真时后者必为假。
        /// </summary>
        public static bool ShouldRejectMissingMarkedPoint(bool hasMapPoint, SkillDestinationMode mode)
        {
            return !hasMapPoint && IsMarkedPointSource(mode);
        }

        /// <summary>
        /// 落点被拒时是否应该「退魂力 + 不进冷却」。
        /// 口径（片 3）：**地图选点路径的任何拒绝都该退**——玩家点了地图却没法去（室内/未探索/
        /// 区块没就绪/取不到地面/水下/胶囊占住/没选点），整发根本没发生，收钱就是白吃魂力。
        /// 非地图选点的普通位移**不在本函数管辖内**（调用方只在地图选点路径传参），「撞墙也扣」的历史口径零变更。
        /// </summary>
        public static bool ShouldRefundOnMarkedPointReject(SkillDestinationMode mode)
        {
            // 声明了地图选点（两值之一）的一发，其拒绝**一律**退费（含 NoMapPoint 与全部落点门）；
            // 其余目的地语义（脉搏点/起点）与普通位移不经过本函数，「撞墙也扣」的历史口径零变更。
            return IsMarkedPointSource(mode);
        }

        /// <summary>
        /// 位移审计（`RPC_DashAudit`）的**服务器侧授权距离**（片 3 带债⑤建，片 9 改为无上限）。
        /// 问题：服务器只拿 `plan.Delivery.DashDistance`（当年 S07_A03 = 60，现该行已随片 4 回滚为 7m 冲刺）算授权，乘 <c>RejectMultiplier=2</c>
        /// 得 120m；而地图选点能去多远由玩家点的坐标决定 ⇒ 所有长距离的正当传送会被判「超授权 2 倍」并回拉玩家。
        /// 解：定义层只要声明了「地图选点 + to_marked_point」就按 <see cref="UnboundedDistanceMeters"/>（+∞）授权。
        /// 为什么不看客户端上报：客户端上报的任何值都不可信（它才是被审的对象）；定义层判据两端同源，可以信任。
        ///
        /// <para><b>为什么是 +∞ 而不是一个有限数（片 9 的关键取舍，已申报）</b>：落点上限取消后，
        /// 500m 授权会让 &gt;1000m（500×<c>RejectMultiplier</c>）的正当传送被服务端**拉回起点**——
        /// 那等于在联机里静默把「取消上限」改回 1000m。而服务端手里没有「玩家地图点了哪」的真值，
        /// 任何有限的「世界跨度」估值都是随手写的魔术数；因此这条路径的**距离审计直接不生效**（授权 = +∞）：
        /// 域翻转判定（`SkillDashPhysicsRules.IsDomainCrossing`）与非地图选点路径的距离判定**全保留**。
        /// 安全面如实交代：审计本就是「事后 + 客户端可不上报」，真正的抗作弊归 M8-14 服务器治理；本函数只是不再谎报一个上限。</para>
        /// </summary>
        public static float ResolveAuditAuthorizedMeters(
            float configuredDashDistanceMeters, bool declaresMapPoint, SkillDestinationMode mode)
        {
            // 片 4c-2（B7）：plain 同属地图选点来源，**必须**一并拿 +∞ 授权 —— 否则纯传送跑远一点就被服务器
            // 判「超授权 2 倍」拉回起点（两值共用「不限距离」，审计授权不能只认旧值）。本函数是基底重载，
            // 真身机制档（四参重载）转发到这里，所以改这里即全覆盖。
            if (!declaresMapPoint || !IsMarkedPointSource(mode)) return configuredDashDistanceMeters;
            return UnboundedDistanceMeters;
        }

        /// <summary>
        /// 位移审计授权（m8-s07-meteor 片 4）：无 CSV 载体的「地图选点机制」档。
        /// 背景：真身槽 3 陨石天降没有 CSV 行（真身怪物技一律不落 CSV），服务器查不到定义层，
        /// 而借用的伤害载体（S07_A02 龙威）既没有 `map_point` 也没有 `dash_distance`（= 0m）⇒
        /// 按旧算法回拉阈值只有 <c>max(0.5, 0) × 2 = 1m</c>，任何正当传送都会被判超授权并**把玩家拉回起点**。
        /// 判据本身仍是 Core 常量单源（<see cref="UnboundedDistanceMeters"/> = 不限距离），仍然只看服务端能
        /// 自己算出来的东西——客户端只能声明「我这一发是陨石机制」，声明不了授权距离。
        /// </summary>
        public static float ResolveAuditAuthorizedMeters(
            float configuredDashDistanceMeters, bool declaresMapPoint, SkillDestinationMode mode, bool isMarkedPointMechanic)
        {
            if (isMarkedPointMechanic) return UnboundedDistanceMeters;
            return ResolveAuditAuthorizedMeters(configuredDashDistanceMeters, declaresMapPoint, mode);
        }

        /// <summary>
        /// 真身槽 3 陨石天降的**合成位移规格**（m8-s07-meteor 片 4）。
        /// 真身怪物技不落 CSV ⇒ 没有 `delivery_params` 可解，但落点校验（`JudgeMarkedPointLanding`）
        /// 与拒绝文案都按规格里的目的地语义分流，所以给一份 Core 单源的等价值对象：
        /// `destination_mode=to_marked_point`（不必再写 distance：距离由玩家点的坐标决定，已经不限距离）。
        /// 宿主不得自己拼 `new SkillDisplacementSpec(...)`（否则「两处各写一份目的地语义」）。
        /// </summary>
        public static readonly SkillDisplacementSpec MechanicMarkedPointTeleportSpec =
            new SkillDisplacementSpec(SkillDistanceMode.Fixed, false, SkillDestinationMode.ToMarkedPoint, true);

        /// <summary>
        /// S06 蜂后真身槽「闪烁」的**合成位移规格**（m14-s06-queen）。
        /// <para>
        /// 与 <see cref="MechanicMarkedPointTeleportSpec"/> 同构（都是「真身怪物技不落 CSV ⇒ 没有 delivery_params 可解」
        /// 的那一段补丁），只把目的地语义换成 `to_aim_point`：原版蜂后的 <c>TeleportAbility</c> 是**锚点式**
        /// （找 tag=SeekerQueenTeleportTarget 的物件、200m 内随机选一个），我们的世界没有这种锚点，
        /// 而本机制复用的是 08/单的自身位移四态 —— 四态里只有「瞄准点」对玩家可控且不依赖地图选点 UI。
        /// </para>
        /// 距离语义用缺省 `fixed` + 不声明 `distance`（距离预算由 <see cref="QueenSkillRules.BlinkMaxDistanceMeters"/>
        /// 在宿主的调用上给，**不在规格里另写一份**）；`HasDestinationMode = true` ⇒ `Teleports = true`，
        /// 于是落点校验/已探索门/传送摔伤基准搬迁/回显文案全部走传送分支，与普通 `dash_move` 位移分开。
        /// 宿主禁自己拼 `new SkillDisplacementSpec(...)`（否则「两处各写一份目的地语义」）。
        /// </summary>
        public static readonly SkillDisplacementSpec MechanicAimPointTeleportSpec =
            new SkillDisplacementSpec(SkillDistanceMode.Fixed, false, SkillDestinationMode.ToAimPoint, true);

        /// <summary>
        /// 本次传送的距离上限（米）：地图选点来源 → <see cref="UnboundedDistanceMeters"/>（+∞ = 不限距离）；
        /// 其余原样返回 <paramref name="configuredMax"/>（= `distance` 参数已由
        /// <see cref="TraversalRules.ResolveMaxDistance"/> 收口的 1..40m）。
        /// 注意：地图选点路径**不再咨询 `distance`**——落点就是玩家点的那个坐标（片 9 起任意有限距离都去）；
        /// 宿主那行共用截断式在 +∞ 下恒不截断，因此不需要在宿主加 if（也不得静默改落点）。
        /// </summary>
        public static float ResolveTeleportMaxDistance(float configuredMax, bool usesMarkedPoint)
        {
            return usesMarkedPoint ? UnboundedDistanceMeters : configuredMax;
        }

        /// <summary>
        /// 地图选点传送的**落点判定单源**（纯函数，零 Unity 依赖）：六道门按固定顺序裁决，返回拒绝原因或放行高度。
        /// 宿主 `TraversalRuntime.TryApproveMarkedPointLanding` 只做「反射取数 → 调用本函数 → 按结果上报」三件事，
        /// 判定逻辑**一律不得**在宿主里另写一份（红队 A4：宿主层变异无自动化保护）。
        ///
        /// 门序（前面先拦，后面的条件可能依赖前面的取数）：
        /// <list type="number">
        /// <item>非地图选点传送 → 放行（本函数不管其余三类传送；它们继续走旧走廊）</item>
        /// <item>施法者在室内 → <see cref="MarkedPointLandingRejection.CasterIndoors"/>（地图点 y=0，出室必跳域）</item>
        /// <item>水平距离是 NaN / ±∞ → <see cref="MarkedPointLandingRejection.InvalidDistance"/>（脏数据不猜落点）；
        ///   **片 9 起不再有「&gt; 上限」这一门**——任意有限距离都放行（尘 2026-12-03 拍板取消上限）</item>
        /// <item>未探索 → <see cref="MarkedPointLandingRejection.Unexplored"/>（复用 G2 判据，拿不到 Minimap 则放行）</item>
        /// <item>区块未就绪 → <see cref="MarkedPointLandingRejection.AreaNotReady"/>
        ///   ——**仅当不允许远程传送时**（片 3：<paramref name="distantTeleportAllowed"/> 为真 ⇒ 这一门放行，
        ///   由原版 <c>Player.TeleportTo(distant:true)</c> 自己等区块载入，判定结果带上 <c>UseDistantTeleport</c>）</item>
        /// <item>取不到地面高 → <see cref="MarkedPointLandingRejection.NoGround"/></item>
        /// <item>深水落点 → <see cref="MarkedPointLandingRejection.Underwater"/></item>
        /// </list>
        /// </summary>
        /// <param name="hasMapPoint">施放时是否确有地图选点（= `ctx.MapPoint.HasValue`）。</param>
        /// <param name="mode">`delivery_params.destination_mode` 解出的目的地语义。</param>
        /// <param name="horizontalDistanceMeters">落点与施法者的**未截断**水平距离（米）。</param>
        /// <param name="casterIndoors">施法者是否在室内域（宿主用原版 `Character.InInterior(startPos)` 取）。</param>
        /// <param name="minimapKnown">Minimap 是否可读（专用服务器/非本地玩家取不到 → 判不了就不拦）。</param>
        /// <param name="explored">落点是否已探索（仅在 <paramref name="minimapKnown"/> 为真时有意义）。</param>
        /// <param name="areaReady">落点区块是否已加载（`ZNetScene.IsAreaReady`）。</param>
        /// <param name="distantTeleportAllowed">是否允许走原版远程传送（片 3：宿主确认施法者是 owner 且用
        ///   <c>Player.TeleportTo</c> 能自理区块载入 ⇒ 真）。为假时行为与片 2 逐字节一致（AreaNotReady 即拒）。</param>
        /// <param name="hasGround">是否取到地面高（`ZoneSystem.GetSolidHeight`；区块未就绪时宿主可退化为
        ///   `Heightmap.GetHeight` / `WorldGenerator.GetHeight` 估算；**落地帧由演出控制器用
        ///   `ZoneSystem.GetSolidHeight` 复核一次**再落位 —— 原版 `Player.UpdateTeleport` 的 `FindFloor`
        ///   结果是被丢弃的，不能当校正手段）。</param>
        /// <param name="groundY">地面高（仅 <paramref name="hasGround"/> 为真时有意义）。</param>
        /// <param name="waterLevel">落点水面高（取不到传 <see cref="SkillDashPhysicsRules.NoWaterLevel"/> 哨兵 ⇒ 不判水）。</param>
        public static MarkedPointLandingVerdict JudgeMarkedPointLanding(
            bool hasMapPoint,
            SkillDestinationMode mode,
            float horizontalDistanceMeters,
            bool casterIndoors,
            bool minimapKnown,
            bool explored,
            bool areaReady,
            bool distantTeleportAllowed,
            bool hasGround,
            float groundY,
            float waterLevel)
        {
            if (!IsMarkedPointTeleport(hasMapPoint, mode))
            {
                // 其余三类传送（瞄准点/起点/施法者）与普通位移不归本函数管：一律放行、高度不参与
                return new MarkedPointLandingVerdict(MarkedPointLandingRejection.None, float.NaN);
            }
            if (casterIndoors)
            {
                return new MarkedPointLandingVerdict(MarkedPointLandingRejection.CasterIndoors, float.NaN);
            }
            // 片 9（尘 2026-12-03 拍板「取消上限」）：**已探索亮区内任意距离都放行**（原版 `Player.TeleportTo(distant)`
            // 自己载区块，16s 超时是唯一逃生门）；只拦「算不出数」的脏距离（NaN/±∞），不猜落点、不截断。
            if (float.IsNaN(horizontalDistanceMeters) || float.IsInfinity(horizontalDistanceMeters))
            {
                return new MarkedPointLandingVerdict(MarkedPointLandingRejection.InvalidDistance, float.NaN);
            }
            if (ShouldRejectUnexplored(true, minimapKnown, explored))
            {
                return new MarkedPointLandingVerdict(MarkedPointLandingRejection.Unexplored, float.NaN);
            }
            // 片 3：区块未就绪不再是死门——允许远程传送时交给原版（它自己等区块载入 + FindFloor）。
            // 注意这一门**必须先于** NoGround：区块没就绪时物理取不到地面高是常态，先判 NoGround 会把远程传送全挡死。
            if (!areaReady && !distantTeleportAllowed)
            {
                return new MarkedPointLandingVerdict(MarkedPointLandingRejection.AreaNotReady, float.NaN);
            }
            bool distant = !areaReady;
            if (!hasGround || float.IsNaN(groundY))
            {
                return new MarkedPointLandingVerdict(MarkedPointLandingRejection.NoGround, float.NaN);
            }
            if (SkillDashPhysicsRules.IsUnderwaterLanding(groundY, waterLevel))
            {
                return new MarkedPointLandingVerdict(MarkedPointLandingRejection.Underwater, float.NaN);
            }
            return new MarkedPointLandingVerdict(
                MarkedPointLandingRejection.None, ResolveMarkedPointLandingY(groundY), distant);
        }

        /// <summary>
        /// 地图选点落地高度 = 地面高 + <see cref="MapPointLandingHeightOffsetMeters"/>（单一算式，禁宿主另写）。
        /// </summary>
        public static float ResolveMarkedPointLandingY(float groundY)
        {
            return groundY + MapPointLandingHeightOffsetMeters;
        }

        /// <summary>
        /// 落点拒绝原因 → 统一施放失败原因（单源映射，宿主不写第二份 switch）。
        /// `InvalidDistance` 复用 <see cref="SkillCastFailure.OutOfRange"/>：距离算不出来时只能给一句保守的
        /// 「距离太远，再靠近一点」（该码已表态响铃 + 落点会被自动清掉），但**不再拼任何上限数字**
        /// （片 9 起没有上限；括号里写个假数字比不写更坏）。
        /// </summary>
        public static SkillCastFailure FailureFor(MarkedPointLandingRejection rejection)
        {
            switch (rejection)
            {
                case MarkedPointLandingRejection.CasterIndoors: return SkillCastFailure.InteriorBlocked;
                case MarkedPointLandingRejection.InvalidDistance: return SkillCastFailure.OutOfRange;
                case MarkedPointLandingRejection.Unexplored: return SkillCastFailure.Unexplored;
                case MarkedPointLandingRejection.AreaNotReady: return SkillCastFailure.TargetAreaNotReady;
                case MarkedPointLandingRejection.NoGround: return SkillCastFailure.TargetAreaNotReady;
                case MarkedPointLandingRejection.Underwater: return SkillCastFailure.Blocked;
                default: return SkillCastFailure.CasterUnavailable; // 放行时不该问；问了也只是一句安全兜底
            }
        }

        /// <summary>落点拒绝的补充说明（拼进括号，可空）；米数走 <see cref="FormatMeters"/> 单源。
        /// 片 9：`InvalidDistance` 不填 detail——没有上限可报，也不拿脏数据编一句。</summary>
        public static string DetailFor(MarkedPointLandingRejection rejection)
        {
            switch (rejection)
            {
                case MarkedPointLandingRejection.NoGround:
                    return "落点取不到地面高度";
                case MarkedPointLandingRejection.Underwater:
                    return "落点在水面之下";
                default:
                    return null;
            }
        }

        /// <summary>
        /// 落点类拒绝后是否应当**自动清除**已选落点（片 6.2 修复单，端内 bug 的根因修复）。
        ///
        /// <para><b>为什么必须清</b>：落点只有在「施放成功」时才会被消费（`MapPointPickRuntime.TryConsumeOnCast`），
        /// 失败一律保留可重试。但若失败是**永久性**的（点太近/距离算不出来/未探索/施法者在室内/落点被占或在水下），
        /// 玩家再按技能键就会拿**同一个坏点**重试 ⇒ 永远失败，而且没有任何「换点/取消」的入口
        /// （武装 toggle 只对「没落点」态生效），只能重进游戏（`ResetOnExitWorld` 才会 `ResetMapPoint`）。
        /// 端内实测就是这个形态：一次失败 → 之后每次都是「释放失败」。</para>
        ///
        /// <para><b>为什么 <see cref="SkillCastFailure.TargetAreaNotReady"/> 不清</b>：它是「区块还没加载」，
        /// 玩家往落点跑一段就能成功——保留点才是对的（清掉等于每跑一段都要重新点地图）。
        /// `NoGround` 也映射到这个码（`FailureFor`），语义上同属「还没就绪」，一并保留。</para>
        ///
        /// <para>判定单源在 Core（宿主禁另写一份 if 链），真值表直测。</para>
        /// </summary>
        public static bool ShouldClearMarkedPointOnReject(SkillCastFailure reason)
        {
            switch (reason)
            {
                case SkillCastFailure.AlreadyThere:      // 太近（点就在脚下）
                case SkillCastFailure.OutOfRange:        // 距离是垃圾输入（片 9 起不再有 500m 上限）
                case SkillCastFailure.Unexplored:        // 没探索过
                case SkillCastFailure.InteriorBlocked:   // 施法者在室内/地牢域
                case SkillCastFailure.Blocked:           // 落点被建筑占住 / 在水面之下
                    return true;
                case SkillCastFailure.TargetAreaNotReady: // 区块未加载：靠近就能成功 ⇒ 保留
                case SkillCastFailure.NoMapPoint:         // 本来就没点（清点无意义）
                default:
                    return false;
            }
        }

        /// <summary>
        /// 落点被自动清除时的**合并提示**（片 8）：失败原因 + 清点语义**一条说完**。
        ///
        /// <para><b>为什么必须合并</b>：失败原因（<c>SkillCastFailureFeedback.Report</c>）与清点提示
        /// （原先在 <c>TraversalRuntime.ClearRejectedMarkedPoint</c> 里）都走 MessageHud 的同一个队列，
        /// 两条连发时**后一条会把前一条挤掉**（仓库已知坑「MessageHud 队列连发需等排空」）。
        /// 端内实测就是这个形态：玩家只看到「落点不可用，已清除」，永远读不到「那里还没探索过 / 你人在室内」——
        /// 而这句原因恰恰是玩家唯一能据以改变操作的信息（靠近一点 / 换个点）。</para>
        ///
        /// <para><b>单源约束</b>：原因句一律来自 <see cref="SkillCastFailureRules.Describe"/>（本函数不另造第二份原因文案）；
        /// 清点语义「，已清除；再按一次重新选点」**只在本行存在一处字面量**（片 10 起：片 8 拆出的
        /// `MarkedPointClearedSuffix` 与旧单独清点句 `MarkedPointClearedNotice` 都随「拒绝不再走节流」没了消费点，
        /// 整条删除——见 §8.5「片 10」）。形如
        /// `<技名>：落点不可用（那里还没探索过，无法过去），已清除；再按一次重新选点`。</para>
        /// </summary>
        public static string ComposeMarkedPointRejectNotice(string displayName, SkillCastFailure reason, string detail)
        {
            string body = "落点不可用（" + SkillCastFailureRules.Describe(reason, detail) + "），已清除；再按一次重新选点";
            return string.IsNullOrEmpty(displayName) ? body : displayName + "：" + body;
        }

        /// <summary>
        /// 标记点未设时的人话提示（refine#9 单源）。片 3 起**位移动链不再用它**（地图选点路径无点即拒，
        /// 不再回退瞄准点）；仍由他人传送链（`SkillTeleportRuntime` 的 `teleport_targets` 落点回退）消费。
        /// </summary>
        public const string MarkedPointFallbackNotice = "标记点未设，已按瞄准点结算";

        /// <summary>
        /// 目的地模式的生效值（refine#9）：`to_marked_point` 在**没有标记点**时回退为 `to_aim_point`，
        /// 并通过 <paramref name="fellBackToAimPoint"/> 让调用方把回退告知玩家（不静默）。
        /// 其他模式原样返回。
        ///
        /// 片 3 口径：**自身位移（`dash_move`）不再调用本函数**——那条路径无点即拒（<see cref="SkillCastFailure.NoMapPoint"/>）。
        /// 保留本函数是因为他人传送（`SkillTeleportRules.ResolveCastSidePlan`）仍需「回退瞄准点」语义：
        /// 那一发的主目的是把队友拉到你面前，落点退化成瞄准点是可接受的降级；而自身位移则是「玩家点了地图却跑了 40m」的错位。
        /// </summary>
        public static SkillDestinationMode ResolveEffectiveDestination(
            SkillDestinationMode mode, bool hasMarkedPoint, out bool fellBackToAimPoint)
        {
            fellBackToAimPoint = mode == SkillDestinationMode.ToMarkedPoint && !hasMarkedPoint;
            return fellBackToAimPoint ? SkillDestinationMode.ToAimPoint : mode;
        }

        // ---------------- P2-4：behind_target 身后点（纯几何，零 Unity） ----------------

        // 身后落点的安全余量（米）：目标胶囊半径之外再留这么多，避免与目标碰撞体互相顶开。
        public const float BehindGapMeters = 1.2f;

        // 身后点（水平面；返回 Y = 0，宿主自己贴目标 y）。背距 = min(声明距离, 目标半径 + BehindGapMeters)；
        // 声明距离是「选敌最远」，不是「贴多近」——影袭写 15 也只落到目标背后约半径 + 1.2m。
        // 朝向脏值/零向量 ⇒ 退化为目标自身位置（绝不返回 NaN）；坐标脏值 ⇒ 零向量。
        public static DdVec3 ResolveBehindPoint(float targetX, float targetZ, float forwardX, float forwardZ,
            float distance, float targetRadius)
        {
            if (!IsFinite(targetX) || !IsFinite(targetZ)) return DdVec3.Zero;
            float fx = IsFinite(forwardX) ? forwardX : 0f;
            float fz = IsFinite(forwardZ) ? forwardZ : 0f;
            float len = (float)Math.Sqrt(fx * fx + fz * fz);
            if (len <= 1e-4f) return new DdVec3(targetX, 0f, targetZ);

            float radius = IsFinite(targetRadius) && targetRadius > 0f ? targetRadius : 0f;
            float asked = IsFinite(distance) && distance > 0f ? distance : 0f;
            float gap = Math.Min(asked, radius + BehindGapMeters);
            if (!(gap > 0f)) return new DdVec3(targetX, 0f, targetZ);
            return new DdVec3(targetX - fx / len * gap, 0f, targetZ - fz / len * gap);
        }

        private static bool IsFinite(float v)
        {
            return !float.IsNaN(v) && !float.IsInfinity(v);
        }

        /// <summary>
        /// 位移回显文案单源（refine#9）：`<技名>：位移 8.0m` / `<技名>：传送到位 8.0m`。
        /// 片 3：`markedPointFallback` 参数已删——地图选点无点不再回退，回显句末不可能再出现「标记点未设」。
        /// </summary>
        public static string ComposeTravelEcho(string displayName, bool teleports, float movedMeters)
        {
            string body = (teleports ? "传送到位 " : "位移 ") + FormatMeters(movedMeters);
            return string.IsNullOrEmpty(displayName) ? body : displayName + "：" + body;
        }

        // ---------------- G2 已探索校验 ----------------

        /// <summary>
        /// 已探索区域校验纯判定（G2，D8 = 施法者探索为准）。
        /// 三条口径：① 只有传送语义才校验（普通固定方向位移不校验，否则基线行为被改变）；
        /// ② 拿不到 Minimap（专用服务器 / 非本地玩家）一律放行，不拿不可知数据当拒绝依据；
        /// ③ 其余按「未探索即拒绝」。
        /// </summary>
        public static bool ShouldRejectUnexplored(bool teleports, bool minimapAvailable, bool explored)
        {
            if (!teleports) return false;
            if (!minimapAvailable) return false;
            return !explored;
        }

        // ---------------- 内部 ----------------

        private static string NormalizeToken(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            var chars = new char[raw.Length];
            int n = 0;
            for (int i = 0; i < raw.Length; i++)
            {
                char c = raw[i];
                if (c >= 'A' && c <= 'Z') c = (char)(c + 32);
                bool keep = (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9');
                if (keep) chars[n++] = c;
            }
            return n == 0 ? "" : new string(chars, 0, n);
        }

        /// <summary>数值格式单源（日志 / 报错文案里的米数）。</summary>
        public static string FormatMeters(float v)
        {
            return v.ToString("0.0", CultureInfo.InvariantCulture) + "m";
        }
    }
}
