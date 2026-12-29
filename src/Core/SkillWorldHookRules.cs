using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // 工单 05 扩展钩子的**世界侧**纯核心规则（零 Unity / BepInEx / Harmony / Jotunn 引用）：
    //   * `special_traversal`      → TraversalRules（四类安全位移的物理边界）
    //   * `valheim_world_hook`     → WorldHookRules（W15 碎矿加产 / W16 维修护盾 / W17 催熟增产）
    //   * `orbit_weapon_volley`    → OrbitVolleyRules（W01 齐射发数与音效键解析）
    // 宿主层（*Runtime.cs）只把 Physics / ZDO / Player 翻译成这里的入参与出参。
    // ============================================================================================

    /// <summary>四类安全位移模式（`special_traversal` 的 `mode=` 取值）。</summary>
    public enum SpecialTraversalMode
    {
        /// <summary>凌空俯冲：高跃滞空 + 缓降 + 落地砸震。</summary>
        SkyDive,
        /// <summary>幽影闪袭：短距离无敌闪身，只穿怪物、绝不穿墙。</summary>
        ShadowDash,
        /// <summary>蛛影疾行：移速加成 + 耐力省耗的地面突进。</summary>
        SpiderSprint,
        /// <summary>地穴潜行：短暂脱离仇恨 + 破土击飞的潜地突袭。</summary>
        BurrowAmbush,
        /// <summary>抛物线跳跃：起跳 → 空中划弧 → 落点结算（M8-08 b 片）。</summary>
        Jump,
        /// <summary>冲撞：带碰撞沿地面冲锋，撞到生物即停并击退削韧（M8-08 b 片）。</summary>
        Charge,
        /// <summary>换位：与主目标互换位置（M8-08 b 片）。</summary>
        Swap,
        /// <summary>拉拽击退：作用于目标（拉近或推开），本体不位移（M8-08 b 片）。</summary>
        Pull,
        /// <summary>传送门：成对实体 + 数量上限 + 存续 + 跨区清理（M8-08 b 片，同步归 13）。</summary>
        Portal,
        /// <summary>
        /// 援护（C 波 · S5 · C5，规格 §5.3-1）：瞬移到瞄准点最近的队友身侧（1.2 米偏移，不叠模型），
        /// 位移与「免疫发放」**解耦** —— 站不住/骑乘/水里/空中只跳过位移，载荷（`hit_immune`）照常发。
        /// 队友的选择、偏移方向与回落全部在纯函数 <see cref="TraversalRules.ResolveAllyGuardPlan"/> 里；
        /// 本枚举只负责「有这样一个位移模式」。
        /// </summary>
        AllyGuard
    }

    /// <summary>位移的物理安全边界。</summary>
    public readonly struct TraversalSafety
    {
        public TraversalSafety(bool passesThroughMonsters, bool requiresGroundLanding, bool invulnerableDuringTravel)
        {
            PassesThroughMonsters = passesThroughMonsters;
            RequiresGroundLanding = requiresGroundLanding;
            InvulnerableDuringTravel = invulnerableDuringTravel;
        }

        /// <summary>能否穿过怪物碰撞体（只影响角色层，不影响地形/建筑）。</summary>
        public bool PassesThroughMonsters { get; }

        /// <summary>是否必须落到可站立地面才结束位移。</summary>
        public bool RequiresGroundLanding { get; }

        /// <summary>位移途中是否无敌。</summary>
        public bool InvulnerableDuringTravel { get; }

        /// <summary>恒为 true：任何位移都不允许穿过实心墙体/地形。</summary>
        public bool StopsAtWalls { get { return true; } }
    }

    /// <summary>
    /// 抛物线跳跃参数（M8-08 b 片）：起跳上速 / 前进速度 / 滞空时长 / 实际水平落距 / 落点结算半径。
    /// 纯物理推导：上速 = sqrt(2*g*顶高)，滞空 = 2*上速/g，前进速度 = 落距/滞空（封顶后回算实际落距）。
    /// </summary>
    public readonly struct JumpTraversalPlan
    {
        public JumpTraversalPlan(float launchUpSpeed, float forwardSpeed, float airTimeSeconds, float travelMeters, float landingRadiusMeters)
        {
            LaunchUpSpeed = launchUpSpeed;
            ForwardSpeed = forwardSpeed;
            AirTimeSeconds = airTimeSeconds;
            TravelMeters = travelMeters;
            LandingRadiusMeters = landingRadiusMeters;
        }

        public float LaunchUpSpeed { get; }
        public float ForwardSpeed { get; }
        public float AirTimeSeconds { get; }
        /// <summary>实际水平落距（已按前进速度封顶回算，可能小于请求的 `distance`）。</summary>
        public float TravelMeters { get; }
        /// <summary>落地砸震/落点结算半径。</summary>
        public float LandingRadiusMeters { get; }
    }

    /// <summary>冲撞参数：冲程、撞到目标时的削韧与推力。</summary>
    public readonly struct ChargeTraversalPlan
    {
        public ChargeTraversalPlan(float travelMeters, float staggerForce, float knockbackForce)
        {
            TravelMeters = travelMeters;
            StaggerForce = staggerForce;
            KnockbackForce = knockbackForce;
        }

        public float TravelMeters { get; }
        public float StaggerForce { get; }
        public float KnockbackForce { get; }
    }

    /// <summary>换位参数：最大换位距离与贴身前必须扣掉的胶囊余量。</summary>
    public readonly struct SwapTraversalPlan
    {
        public SwapTraversalPlan(float maxSwapDistanceMeters, float contactBufferMeters)
        {
            MaxSwapDistanceMeters = maxSwapDistanceMeters;
            ContactBufferMeters = contactBufferMeters;
        }

        public float MaxSwapDistanceMeters { get; }
        public float ContactBufferMeters { get; }
    }

    /// <summary>
    /// 王车易位（C 波 · S5 · C4）的目标类型三态：友军 / 敌对 / 都没有。
    /// <para>**A4 裁决的落点**：只有 `ResolveSwapTargetKind(false, false)` 得到的 `None` 才算失败（走
    /// `SkillCastFailure.NoTarget`）——「身边没队友」本身**不是**失败（单人照常与最近敌换位，规格 §4.2 G2）。</para>
    /// </summary>
    public enum SwapTargetKind
    {
        /// <summary>既无合格友军也无合格敌人：只能 NoTarget（不空放特效）。</summary>
        None = 0,
        /// <summary>有合格友军 ⇒ 走「友军换位」（`DdTeleportTargets` 两跳，友军 owner 客户端执行）。</summary>
        Ally = 1,
        /// <summary>无友军但有敌人 ⇒ 落到既有对敌换位路径（就地双端校验 + 先移目标再移本体）。</summary>
        Enemy = 2
    }

    /// <summary>
    /// 王车易位的**位移路径二选一**（C4 / R3：`SelfOnly` 已随 A4 撤销，只剩两条路）。
    /// <para>与 <see cref="SwapTargetKind"/> 的分工：kind 决定**失败语义**（None ⇒ NoTarget），
    /// mode 决定**走哪条位移链**（友军 = 跨端请求/投递两跳；敌对 = 既有本地目标位移）。
    /// 两者由同一份「有没有友军」事实派生，不得各自再判一次。</para>
    /// </summary>
    public enum AllySwapMode
    {
        /// <summary>与友军换位（`RequestTargetMove` → Deliver；本机只写自己）。</summary>
        AllySwap = 0,
        /// <summary>与敌对换位（既有对敌路径：本地双端落点校验 + `MoveTargetSafely`）。</summary>
        EnemySwap = 1
    }

    /// <summary>援护（C5）两态：有队友 ⇒ 位移 + 免疫；无队友 ⇒ 只免疫（单人降级，技能槽不白费）。</summary>
    public enum AllyGuardMode
    {
        /// <summary>瞬移到瞄准点最近的队友身旁（1.2 米）→ 双方各领一层免疫。</summary>
        AllyGuard = 0,
        /// <summary>单人/无合格友军：不位移，只给自己挂免疫（载荷照跑）。</summary>
        SelfOnly = 1
    }

    /// <summary>
    /// 援护落点计划（C 波 · S5 · C5，纯值对象；宿主侧只把 Character 翻译成 `DdVec3` 后用这里的结果）。
    /// <para>**为什么选点也在这层**：C5 的形态是 `allies_radius`（选区只含友方，没有「鼠标指选队友」这种 targeting），
    /// 所以「所指队友」只能用**瞄准点就近 + 半径内回落**近似 —— 这套几何规则必须是纯函数，才能 xUnit 直测
    /// （宿主层拿不到真队友位置做回归）。</para>
    /// </summary>
    public readonly struct AllyGuardPlan
    {
        public AllyGuardPlan(bool valid, int targetAllyIndex, bool aimPointHit, DdVec3 destination, DdVec3 offsetDirection)
        {
            Valid = valid;
            TargetAllyIndex = targetAllyIndex;
            AimPointHit = aimPointHit;
            Destination = destination;
            OffsetDirection = offsetDirection;
        }

        /// <summary>是否选到了队友（false = 调用方按 <see cref="AllyGuardMode.SelfOnly"/> 降级：只发免疫）。</summary>
        public bool Valid { get; }
        /// <summary>选中队友在入参位置表里的下标（`Valid=false` 时恒 -1）。</summary>
        public int TargetAllyIndex { get; }
        /// <summary>本次是靠瞄准点命中（true）还是回落最近的队友（false，G4）。</summary>
        public bool AimPointHit { get; }
        /// <summary>名义落点 = 队友位置 + 朝我这一侧的 1.2 米偏移（Y 沿用队友的 Y；宿主再过扫掠站得住）。</summary>
        public DdVec3 Destination { get; }
        /// <summary>「队友 → 我」的水平单位向量；两人完全重合时为 <see cref="DdVec3.Zero"/>（宿主据此跳过位移，不猜方向）。</summary>
        public DdVec3 OffsetDirection { get; }
    }

    /// <summary>拉拽/击退参数：拉拽距离、目标数上限、削韧秒数。</summary>
    public readonly struct PullTraversalPlan
    {
        public PullTraversalPlan(float pullMeters, int maxTargets, float staggerForce)
        {
            PullMeters = pullMeters;
            MaxTargets = maxTargets;
            StaggerForce = staggerForce;
        }

        public float PullMeters { get; }
        public int MaxTargets { get; }
        /// <summary>削韧量（成长项，refine#7 P0-2 已消费）：经 Character.AddStaggerDamage 累积，达阈值即踉跄。</summary>
        public float StaggerForce { get; }
    }

    /// <summary>传送门参数：存续时长、门实体数上限（2 个成一对）、触发半径。</summary>
    public readonly struct PortalTraversalPlan
    {
        public PortalTraversalPlan(float lifetimeSeconds, int maxPortals, float triggerRadiusMeters)
        {
            LifetimeSeconds = lifetimeSeconds;
            MaxPortals = maxPortals;
            TriggerRadiusMeters = triggerRadiusMeters;
        }

        public float LifetimeSeconds { get; }
        public int MaxPortals { get; }
        public float TriggerRadiusMeters { get; }
    }

    /// <summary>凌空俯冲参数：滞空高度、缓降速度、落地砸震半径。</summary>
    public readonly struct SkyDivePlan
    {
        public SkyDivePlan(float launchHeightMeters, float fallSpeedMetersPerSecond, float slamRadiusMeters)
        {
            LaunchHeightMeters = launchHeightMeters;
            FallSpeedMetersPerSecond = fallSpeedMetersPerSecond;
            SlamRadiusMeters = slamRadiusMeters;
        }

        public float LaunchHeightMeters { get; }
        public float FallSpeedMetersPerSecond { get; }
        public float SlamRadiusMeters { get; }
    }

    /// <summary>蛛影疾行参数：移速加成百分比与耐力省耗百分比。</summary>
    public readonly struct SpiderSprintPlan
    {
        public SpiderSprintPlan(float moveSpeedBonusPct, float staminaCostReductionPct)
        {
            MoveSpeedBonusPct = moveSpeedBonusPct;
            StaminaCostReductionPct = staminaCostReductionPct;
        }

        public float MoveSpeedBonusPct { get; }
        public float StaminaCostReductionPct { get; }
    }

    /// <summary>地穴潜行参数：脱仇恨时长与破土击飞半径。</summary>
    public readonly struct BurrowAmbushPlan
    {
        public BurrowAmbushPlan(float threatDropSeconds, float breakoutKnockbackRadiusMeters)
        {
            ThreatDropSeconds = threatDropSeconds;
            BreakoutKnockbackRadiusMeters = breakoutKnockbackRadiusMeters;
        }

        public float ThreatDropSeconds { get; }
        public float BreakoutKnockbackRadiusMeters { get; }
    }

    /// <summary>
    /// 宿主提供的「沿此方向到实心墙体/地形的距离」探针：
    /// 返回 <see cref="float.PositiveInfinity"/> 表示一路无阻挡；返回 NaN 视为不可通行（保守不移动）。
    /// </summary>
    public delegate float TraversalWallProbe(DdVec3 origin, DdVec3 direction, float maxDistance);

    /// <summary>一次位移的落点计划（水平位移；凌空俯冲的垂直分量看 <see cref="SkyDivePlan"/>）。</summary>
    public readonly struct TraversalPlan
    {
        public TraversalPlan(SpecialTraversalMode mode, DdVec3 destination, float travelDistance, bool stoppedByWall, TraversalSafety safety)
        {
            Mode = mode;
            Destination = destination;
            TravelDistance = travelDistance;
            StoppedByWall = stoppedByWall;
            Safety = safety;
        }

        public SpecialTraversalMode Mode { get; }
        public DdVec3 Destination { get; }
        public float TravelDistance { get; }
        public bool StoppedByWall { get; }
        public TraversalSafety Safety { get; }

        public bool PassesThroughMonsters { get { return Safety.PassesThroughMonsters; } }
    }

    /// <summary>
    /// 传送门纯规则（M8-08 b 片）：成对、数量上限、存续、谁能用、跨区清理、淘汰最旧。
    /// 只算「该不该 / 该淘汰谁」，实体创建销毁与真正位移在宿主层 TraversalRuntime。
    /// </summary>
    public static class SkillPortalRules
    {
        /// <summary>缺省门实体数（= 一对门：2 个实体才能成对）。</summary>
        public const int DefaultMaxPortals = 2;
        /// <summary>门实体数硬上限（再多成对关系就乱）。</summary>
        public const int HardMaxPortals = 4;
        /// <summary>门实体数下限：少于 2 个就永远成不了对（“死门”），因此 count&le;1 一律抬到 2。</summary>
        public const int MinMaxPortals = 2;
        public const float DefaultLifetimeSeconds = 30f;
        public const float MinLifetimeSeconds = 5f;
        public const float MaxLifetimeSeconds = 120f;
        /// <summary>同一玩家两次穿门的最小间隔（秒）：防在门口来回弹。</summary>
        public const float ReuseCooldownSeconds = 1.5f;

        /// <summary>`count` → **门实体数**上限（未写/非法 = 2；夹到 2..4——写 1 会变成永远成不了对的死门，抬到 2）。</summary>
        public static int ResolveMaxPortals(int configured)
        {
            if (configured <= 0) return DefaultMaxPortals;
            return Math.Clamp(configured, MinMaxPortals, HardMaxPortals);
        }

        /// <summary>`duration` → 存续时长（未写 = 30s，夹到 5..120s）。</summary>
        public static float ResolveLifetime(float configured)
        {
            if (float.IsNaN(configured) || configured <= 0f) return DefaultLifetimeSeconds;
            return Math.Clamp(configured, MinLifetimeSeconds, MaxLifetimeSeconds);
        }

        /// <summary>存续到期判定（时间轴由调用方给，可直测）。</summary>
        public static bool ShouldExpire(float now, float expireAt)
        {
            return now >= expireAt;
        }

        /// <summary>跨区清理：创建时区域与当前区域不同即应销毁（换图/走远后旧门失效）。任一为空则不判。</summary>
        public static bool ShouldClearOnZoneChange(string createdZone, string currentZone)
        {
            if (string.IsNullOrEmpty(createdZone) || string.IsNullOrEmpty(currentZone)) return false;
            return !string.Equals(createdZone, currentZone, StringComparison.Ordinal);
        }

        /// <summary>谁能用：阶段1 只允许施法者本人穿自己的门（队友/全队可用需网络同步，归 13 单）。</summary>
        public static bool CanUse(bool sameOwner)
        {
            return sameOwner;
        }

        /// <summary>
        /// 成对出口（组内配对 i^1）：同一 owner 的门按「入列顺序」两两配对 —— 0↔1、2↔3；
        /// 奇数末门（如 count=3 的 2 号）没有对象 → 返 -1（不可穿，宿主层据此标“未配对”）。
        /// </summary>
        public static int ResolveExitIndex(int fromIndex, int count)
        {
            if (count < MinMaxPortals || fromIndex < 0) return -1;
            int exit = fromIndex ^ 1;
            if (exit >= count) return -1;
            return exit;
        }

        /// <summary>
        /// 数量上限淘汰：已有 <paramref name="existingCount"/> 个门、上限 <paramref name="maxPortals"/>；
        /// 需要腾位就返回该淘汰的门下标（最早放的），不需要则 -1。<paramref name="spawnTimes"/> 与门下标一一对应。
        /// </summary>
        public static int SelectEviction(int existingCount, int maxPortals, IReadOnlyList<float> spawnTimes)
        {
            if (maxPortals <= 0) return existingCount > 0 ? 0 : -1;
            if (existingCount < maxPortals) return -1;
            if (spawnTimes == null || spawnTimes.Count == 0) return 0;
            int oldest = 0;
            for (int i = 1; i < spawnTimes.Count; i++)
            {
                if (spawnTimes[i] < spawnTimes[oldest]) oldest = i;
            }
            return oldest;
        }

        /// <summary>
        /// 上限收敛需淘汰的个数（refine#7 P1）：每 tick 要循环淘到 `count <= max`，
        /// 不是一 tick 只淘 1 个（否则 4→2 要两 tick，调小 count 后旧门会长期滞留）。
        /// </summary>
        public static int CountEvictionsNeeded(int existingCount, int maxPortals)
        {
            if (maxPortals <= 0) return Math.Max(0, existingCount);
            return Math.Max(0, existingCount - maxPortals);
        }

        /// <summary>
        /// **单个门**是否可穿（穿门判定唯一入口，消「解析≠消费」）：必须找得到配对出口（<paramref name="hasPair"/>）且自身未到期。
        /// </summary>
        public static bool IsPortalUsable(bool hasPair, float now, float expireAt)
        {
            return hasPair && now < expireAt;
        }

        /// <summary>一组门里可穿的门数（0 = 全不可穿：未成对或都已到期）。</summary>
        public static int CountUsablePortals(int count, float now, float earliestExpireAt)
        {
            if (count < MinMaxPortals || now >= earliestExpireAt) return 0;
            // 偶数个 → 全部成对；奇数个 → 末门落单，可穿者少一个
            return count % 2 == 0 ? count : count - 1;
        }
    }

    /// <summary>
    /// 四类安全位移（`special_traversal`）的纯规则：
    /// 模式解析（`delivery_params.mode` / `special_handler`）、每类模式的物理安全边界与位移截断。
    /// 铁律：**任何模式都不得穿过实心墙体/地形**，墙体截断必须留出「胶囊半径 + 安全余量」。
    /// </summary>
    public static class TraversalRules
    {
        /// <summary>`delivery_params` 中标识位移模式的键名。</summary>
        public const string ModeParamKey = "mode";

        /// <summary>
        /// `delivery_params` 里位移距离的键名（换位/援护/冲刺都读它）。
        /// <para>本常量只是把已有键名收成一处：lint 的「写了 swap 却没写 distance」红码用它，
        /// 禁在 lint 里另写一份 `"distance"` 字面量。</para>
        /// </summary>
        public const string DistanceParamKey = "distance";

        /// <summary>默认最大位移距离（米）。</summary>
        public const float DefaultMaxDistanceMeters = 12f;

        /// <summary>配置可覆盖的最大位移距离硬上限（米）。</summary>
        public const float MaxConfigurableDistanceMeters = 40f;

        /// <summary>
        /// 位移距离地板（米）—— 2026-12-07 拍板（random-ring-tune-spec-draft-2026-12-07.md 环系数配套）：
        /// `dash_move` 距离接环系数后不得低于 6 米（低环不至于被 0.2 系数直接废掉位移手感）。
        /// 传送/换位与真身机制位闪现**不吃**本地板（它们不接缩放，见 <see cref="ScaleDashDistance"/>）。
        /// </summary>
        public const float MinDashDistanceMeters = 6f;

        /// <summary>
        /// 位移距离接环系数（2026-12-07 拍板）：`基距离 × 环系数`，再按 <see cref="MinDashDistanceMeters"/> 兜底。
        /// <para><paramref name="baseDistanceMeters"/> 必须是**已经过 <see cref="ResolveMaxDistance"/> 单源钳制**的值
        /// （1..40 米）——本函数不再钳制，否则就是第二份距离数学。</para>
        /// <para>算术刻意留在 Core（宿主只传「已钳制的基距离 + 倍率」，禁在运行时另写一份）：
        /// 环 1（十年，系数 0.2）⇒ 多数定义被 6 米地板兜住；环 9（150 万年，系数 1.0）⇒ 与旧行为逐位相同。</para>
        /// <para>地板**不得超过作者声明的基距离**（2026-12-07 第二轮核定）：否则 `distance=5` 的定义在高环会被
        /// 抬到 6 米，直接推翻上一句「环 9 逐位相同」（现网 CSV 恰好 1 条：W01_A04，JSON 内置库 0 条）。
        /// ⇒ 实际地板 = min(基距离, <see cref="MinDashDistanceMeters"/>)。</para>
        /// </summary>
        public static float ScaleDashDistance(float baseDistanceMeters, float ringCoefficient)
        {
            return ScaleDashDistance(baseDistanceMeters, ringCoefficient, 1f);
        }

        /// <summary>
        /// 位移距离接**精调效果段**（P1，2026-12-07 尘拍板）：顺序固定
        /// 「钳制（<see cref="ResolveMaxDistance" />，调用方已做）→ 环系数 → 精调倍率 → 6 米地板」。
        /// <para><paramref name="tuneMultiplier" /> = 效果段倍率（1 = 未投入）。地板**作用于缩放后**
        /// （= 环系数 × 精调都乘完再与地板比）：低环低投入仍在 6 米，高投入能把距离推过地板；
        /// 地板永远不得超过作者声明的基距离（同 <see cref="MinDashDistanceMeters" /> 那条第二轮核定的口径）。</para>
        /// <para>逐位基线：<paramref name="tuneMultiplier" /> = 1f 时 `base × ring × 1` 与两参版完全同位
        /// （乘 1 不引入舍入），所以既有 17 条位移定义未投入时距离一字不变。</para>
        /// </summary>
        public static float ScaleDashDistance(float baseDistanceMeters, float ringCoefficient, float tuneMultiplier)
        {
            if (float.IsNaN(baseDistanceMeters) || baseDistanceMeters <= 0f) return MinDashDistanceMeters;
            float mul = (float.IsNaN(ringCoefficient) || ringCoefficient <= 0f) ? 1f : ringCoefficient;
            // 精调倍率异常（NaN/≤0）按 1 处理：宁可少乘，不可把距离乘成 0 或 NaN。
            float tune = (float.IsNaN(tuneMultiplier) || tuneMultiplier <= 0f) ? 1f : tuneMultiplier;
            float scaled = baseDistanceMeters * mul * tune;
            float floor = baseDistanceMeters < MinDashDistanceMeters ? baseDistanceMeters : MinDashDistanceMeters;
            return scaled < floor ? floor : scaled;
        }

        /// <summary>贴墙安全余量（米）：在胶囊半径之外再留出的空隙，避免擦墙卡住。</summary>
        public const float WallSafetyBufferMeters = 0.2f;

        private const float Epsilon = 1e-4f;

        private static readonly string[] WireNames =
        {
            "sky_dive", "shadow_dash", "spider_sprint", "burrow_ambush",
            // M8-08 b 片：位移家族补齐（跳跃/冲撞/换位/拉拽/传送门）
            "jump", "charge", "swap", "pull", "portal",
            // C 波 · S5 · C5：援护（瞬移到所指队友旁；免疫由载荷发放，与位移解耦）
            "ally_guard"
        };

        /// <summary>四类模式的线序列名（顺序与枚举一致）。</summary>
        public static IReadOnlyList<string> ModeWireNames { get { return WireNames; } }

        /// <summary>枚举 → 线序列名。</summary>
        public static string ToWire(SpecialTraversalMode mode)
        {
            switch (mode)
            {
                case SpecialTraversalMode.SkyDive: return "sky_dive";
                case SpecialTraversalMode.ShadowDash: return "shadow_dash";
                case SpecialTraversalMode.SpiderSprint: return "spider_sprint";
                case SpecialTraversalMode.BurrowAmbush: return "burrow_ambush";
                case SpecialTraversalMode.Jump: return "jump";
                case SpecialTraversalMode.Charge: return "charge";
                case SpecialTraversalMode.Swap: return "swap";
                case SpecialTraversalMode.Pull: return "pull";
                case SpecialTraversalMode.Portal: return "portal";
                case SpecialTraversalMode.AllyGuard: return "ally_guard";
                default: throw new ArgumentOutOfRangeException("mode");
            }
        }

        /// <summary>
        /// 解析模式：`sky_dive` / `SkyDive` / `shadow-dash` / `  burrow_ambush ` 全部认，
        /// 处理方式是把非字母数字一律剥掉再小写比对，因此大小写、下划线、连字符与空格都不敏感。
        /// **单源（refine#7 P2-2）**：正向线名只在 <see cref="WireNames"/> 定义一处，本方法遍历它反查，
        /// 不再维护第二个 switch 副本；额外容忍的写法只放 <see cref="ModeAliases"/> 一处。
        /// </summary>
        public static bool TryParseMode(string raw, out SpecialTraversalMode mode)
        {
            mode = SpecialTraversalMode.SkyDive;
            string key = NormalizeToken(raw);
            if (key.Length == 0) return false;

            // ① 正向线名（唯一真源 WireNames，下标 == 枚举值顺序）
            for (int i = 0; i < WireNames.Length; i++)
            {
                if (NormalizeToken(WireNames[i]) != key) continue;
                if (!TryModeAt(i, out mode)) return false;
                return true;
            }

            // ② 额外容忍的别名（只此一处）
            for (int i = 0; i < ModeAliases.Length; i++)
            {
                if (ModeAliases[i].Key != key) continue;
                mode = ModeAliases[i].Mode;
                return true;
            }
            return false;
        }

        /// <summary>额外容忍的写法（如 `to-target` → to_target 那类剥符后仍不重合的拼写）：**只在这一次定义**。</summary>
        private static readonly ModeAlias[] ModeAliases =
        {
            // 历史惯例：`sky dive` 剥符后就是 skydive，已由 WireNames 覆盖；这里只列真正需要额外映射的拼写
            new ModeAlias("dive", SpecialTraversalMode.SkyDive),
            new ModeAlias("dash", SpecialTraversalMode.ShadowDash),
            new ModeAlias("sprint", SpecialTraversalMode.SpiderSprint),
            new ModeAlias("burrow", SpecialTraversalMode.BurrowAmbush)
        };

        /// <summary>线名下标 → 枚举（枚举值顺序与 <see cref="WireNames"/> 严格一一对应）。</summary>
        private static bool TryModeAt(int index, out SpecialTraversalMode mode)
        {
            switch (index)
            {
                case 0: mode = SpecialTraversalMode.SkyDive; return true;
                case 1: mode = SpecialTraversalMode.ShadowDash; return true;
                case 2: mode = SpecialTraversalMode.SpiderSprint; return true;
                case 3: mode = SpecialTraversalMode.BurrowAmbush; return true;
                case 4: mode = SpecialTraversalMode.Jump; return true;
                case 5: mode = SpecialTraversalMode.Charge; return true;
                case 6: mode = SpecialTraversalMode.Swap; return true;
                case 7: mode = SpecialTraversalMode.Pull; return true;
                case 8: mode = SpecialTraversalMode.Portal; return true;
                case 9: mode = SpecialTraversalMode.AllyGuard; return true;
                default: mode = SpecialTraversalMode.SkyDive; return false;
            }
        }

        private readonly struct ModeAlias
        {
            public ModeAlias(string key, SpecialTraversalMode mode)
            {
                Key = key;
                Mode = mode;
            }

            public string Key { get; }
            public SpecialTraversalMode Mode { get; }
        }


        /// <summary>
        /// 从 `delivery_params` 的 `mode=` 识别模式（退役批·R2b：别名 `traversal_mode` 已整条退役）。
        /// <para>**形态独立（模块组装化批 B4 · R7）**：本入口不再接受 `special_handler` 参与解析。
        /// 旧行为「`special_handler` 列直接写模式名」是一条零使用回落（库内 0 行、且 `special_traversal` 这个
        /// wire 本身解不出任何模式），留着它会让形态看起来仍依赖钩子——而 B5b 要摘掉 `special_traversal` 枚举值，
        /// 依赖必须现在断开。参数也一并从签名移除（只改实现不改签名 = 调用方继续传 handler 字段，形态依赖在接口上
        /// 还看得见）。</para>
        /// </summary>
        public static bool TryResolveMode(string deliveryParams, out SpecialTraversalMode mode)
        {
            string raw = FindParamValue(deliveryParams, ModeParamKey);
            if (raw.Length > 0 && TryParseMode(raw, out mode)) return true;
            mode = SpecialTraversalMode.SkyDive;
            return false;
        }

        /// <summary>
        /// **字典形态**的同一入口（定义侧/表侧专用，C 波 · S5 · C4 新增）：`SkillDefV3.DeliveryParams` 是字典，
        /// 而 <see cref="TryResolveMode(string, out SpecialTraversalMode)"/> 吃的是 `raw="k=v;k=v"` 串。
        /// 两条入口读同一个键 `mode`（唯一真源），这也是本重载存在的理由：
        /// lint 不能自己拼串或另写一遍取值口径（两处各写一份 = 一处改了另一处静默漂）。
        /// xUnit（`SwapAndGuardModeParseAgree`）双向钉住两入口同值。
        /// 退役批·R2b：别名键 `traversal_mode` 的兜底分支已删（键面/别名常量/lint 黄一起退役）。
        /// </summary>
        public static bool TryResolveModeFromParams(IReadOnlyDictionary<string, string> deliveryParams, out SpecialTraversalMode mode)
        {
            mode = SpecialTraversalMode.SkyDive;
            if (deliveryParams != null)
            {
                string raw;
                if (deliveryParams.TryGetValue(ModeParamKey, out raw) && TryParseMode(raw, out mode)) return true;
            }
            mode = SpecialTraversalMode.SkyDive;
            return false;
        }

        // 退役批·R2b：原「C37 双写冲突」判据 TryGetModeDoubleWriteConflict 整函数已删——
        // 别名键 `traversal_mode` 随死键清退役后，「两键并存」这种状态在语法层就写不出来（别名不再合法），
        // 判据无对象；lint 黄 `mode_alias_conflict` 同批删除。

        /// <summary>物理安全边界：只有幽影闪袭会给出短闪无敌与穿怪，但**没有任何模式**能穿墙。</summary>
        public static TraversalSafety SafetyOf(SpecialTraversalMode mode)
        {
            switch (mode)
            {
                case SpecialTraversalMode.SkyDive:
                    return new TraversalSafety(true, true, false);
                case SpecialTraversalMode.ShadowDash:
                    return new TraversalSafety(true, false, true);
                case SpecialTraversalMode.SpiderSprint:
                    return new TraversalSafety(false, true, false);
                case SpecialTraversalMode.BurrowAmbush:
                    return new TraversalSafety(true, false, false);
                case SpecialTraversalMode.Jump:
                    // 空中划弧：可越过挡路的生物，但必须落到可站立地面
                    return new TraversalSafety(true, true, false);
                case SpecialTraversalMode.Charge:
                    // 冲撞不穿怪（撞到即止）也不穿墙
                    return new TraversalSafety(false, true, false);
                case SpecialTraversalMode.Swap:
                    return new TraversalSafety(false, true, false);
                case SpecialTraversalMode.Pull:
                    // 拉拽作用在目标身上，本体不位移
                    return new TraversalSafety(false, true, false);
                case SpecialTraversalMode.Portal:
                    return new TraversalSafety(true, true, false);
                case SpecialTraversalMode.AllyGuard:
                    // 援护是「到队友身边」的点位移：可穿过挡路的生物，但必须落到可站立地面；
                    // 无敌不吃这里的 `InvulnerableDuringTravel`（那 0.3 秒由 ExecuteAllyGuard 自己挂，
                    // 且与「两人各一层免伤」是两件事：前者防落地被围，后者防下一次受击）。
                    return new TraversalSafety(true, true, false);
                default:
                    return new TraversalSafety(false, true, false);
            }
        }

        /// <summary>把配置的最大位移距离收口成合法值：非法 → 默认 12m，超大 → 压到 40m，最小 1m。</summary>
        public static float ResolveMaxDistance(float configured)
        {
            if (float.IsNaN(configured) || configured <= 0f) return DefaultMaxDistanceMeters;
            if (float.IsPositiveInfinity(configured)) return MaxConfigurableDistanceMeters;
            return Math.Clamp(configured, 1f, MaxConfigurableDistanceMeters);
        }

        /// <summary>凌空俯冲：等级/环数越高 → 跳得越高、砸震越广、缓降越慢（下限 1.5 m/s）。</summary>
        public static SkyDivePlan ComputeSkyDive(int playerLevel, int ringsAbsorbed)
        {
            float level = Math.Max(0, playerLevel);
            float rings = Math.Max(0, ringsAbsorbed);
            float height = Math.Clamp(6f + 0.06f * level + 0.4f * rings, 6f, 16f);
            float fall = Math.Clamp(3.5f - 0.015f * level - 0.12f * rings, 1.5f, 3.5f);
            float radius = Math.Clamp(3f + 0.02f * level + 0.15f * rings, 3f, 7f);
            return new SkyDivePlan(height, fall, radius);
        }

        /// <summary>蛛影疾行：移速加成 20%~60%，耐力省耗 15%~50%。</summary>
        public static SpiderSprintPlan ComputeSpiderSprint(int playerLevel, int ringsAbsorbed)
        {
            float level = Math.Max(0, playerLevel);
            float rings = Math.Max(0, ringsAbsorbed);
            float speed = Math.Clamp(20f + 0.3f * level + 2f * rings, 20f, 60f);
            float stamina = Math.Clamp(15f + 0.2f * level + 1.5f * rings, 15f, 50f);
            return new SpiderSprintPlan(speed, stamina);
        }

        /// <summary>地穴潜行：脱仇恨 3~8 秒，破土击飞半径 3~6 米。</summary>
        public static BurrowAmbushPlan ComputeBurrowAmbush(int playerLevel, int ringsAbsorbed)
        {
            float level = Math.Max(0, playerLevel);
            float rings = Math.Max(0, ringsAbsorbed);
            float threat = Math.Clamp(3f + 0.03f * level + 0.2f * rings, 3f, 8f);
            float radius = Math.Clamp(3f + 0.02f * level + 0.1f * rings, 3f, 6f);
            return new BurrowAmbushPlan(threat, radius);
        }

        // ---------------- M8-08 b 片：位移家族新增五模式纯规则 ----------------

        /// <summary>
        /// 离线缺省重力（m/s²）：**仅供纯函数/离线测试用**，与 sky_dive 长期惯例常量同值（15）。
        /// 运行时宿主必须传引擎真值（`-Physics.gravity.y`），否则落距会跟真实世界对不上（refine#7 P0-1）。
        /// </summary>
        public const float DefaultGravityMetersPerSecond2 = 15f;

        /// <summary>跳跃前进速度上限（m/s）：防远距离跳跃变成炮弹（超过则回算实际落距）。</summary>
        public const float MaxJumpForwardSpeed = 12f;

        /// <summary>
        /// 抛物线跳跃：等级/环数抬高顶高与落点半径；水平落距受 `distance` 上限约束，
        /// 并按「前进速度封顶」回算实际落距（滞空时长恒由顶高决定）。
        /// 本重载固定用离线缺省重力（<see cref="DefaultGravityMetersPerSecond2"/>），仅测试/离线用。
        /// </summary>
        public static JumpTraversalPlan ComputeJump(int playerLevel, int ringsAbsorbed, float requestedDistance)
        {
            return ComputeJump(playerLevel, ringsAbsorbed, requestedDistance, DefaultGravityMetersPerSecond2);
        }

        /// <summary>
        /// 抛物线跳跃（refine#7 P0-1）：<paramref name="gravityMetersPerSecond2"/> 由宿主传引擎真值（`-Physics.gravity.y`）；
        /// **上速、滞空、落距回算均用同一个 g**，改 g 必须让三者一起随动；非法 g（&le;0/NaN）回落离线缺省。
        /// </summary>
        public static JumpTraversalPlan ComputeJump(int playerLevel, int ringsAbsorbed, float requestedDistance, float gravityMetersPerSecond2)
        {
            float level = Math.Max(0, playerLevel);
            float rings = Math.Max(0, ringsAbsorbed);
            float gravity = (float.IsNaN(gravityMetersPerSecond2) || gravityMetersPerSecond2 <= 0.1f)
                ? DefaultGravityMetersPerSecond2
                : gravityMetersPerSecond2;
            float apex = Math.Clamp(2.2f + 0.01f * level + 0.05f * rings, 2.2f, 4f);
            float up = (float)Math.Sqrt(2f * gravity * apex);
            float airTime = 2f * up / gravity;
            float wanted = ResolveMaxDistance(requestedDistance);
            float forward = Math.Clamp(wanted / Math.Max(0.35f, airTime), 1f, MaxJumpForwardSpeed);
            float travel = Math.Min(wanted, forward * airTime);
            float radius = Math.Clamp(2f + 0.01f * level + 0.05f * rings, 2f, 4f);
            return new JumpTraversalPlan(up, forward, airTime, travel, radius);
        }

        /// <summary>冲撞：冲程 = `distance` 收口值；削韧/推力随等级环数缓升。</summary>
        public static ChargeTraversalPlan ComputeCharge(int playerLevel, int ringsAbsorbed, float requestedDistance)
        {
            float level = Math.Max(0, playerLevel);
            float rings = Math.Max(0, ringsAbsorbed);
            float travel = ResolveMaxDistance(requestedDistance);
            float stagger = Math.Clamp(1.5f + 0.02f * level + 0.15f * rings, 1.5f, 4f);
            float knock = Math.Clamp(18f + 0.2f * level + 1.5f * rings, 18f, 40f);
            return new ChargeTraversalPlan(travel, stagger, knock);
        }

        /// <summary>换位：最大换位距离 = `distance` 收口值；贴身余量防互换后卡模型。</summary>
        public static SwapTraversalPlan ComputeSwap(float requestedDistance)
        {
            return new SwapTraversalPlan(ResolveMaxDistance(requestedDistance), 0.4f);
        }

        /// <summary>换位可行性：两点水平间距必须在 [贴身余量, 最大换位距离] 区间内。</summary>
        public static bool CanSwap(float gapMeters, SwapTraversalPlan plan)
        {
            if (float.IsNaN(gapMeters)) return false;
            return gapMeters > plan.ContactBufferMeters && gapMeters <= plan.MaxSwapDistanceMeters;
        }

        // ============================================================================================
        // C 波 · S5：C4 主车易位（友军优先 + 单人换敌回落）/ C5 援护（选队友 + 朝我的 1.2 米偏移）
        //   两族都是纯函数：宿主只把 Player/Vector3 翻成 bool 与 DdVec3，禁在运行时里另写一套选点/优先级。
        // ============================================================================================

        /// <summary>
        /// C4 目标类型三态（§4.3-2）：友军优先 → 无友军看敌人 → 都没有 = `None`（NoTarget）。
        /// <para>入参是两个**已算好**的事实（宿主不得把球查塞到这里）：`primaryIsAlly` = 选区里选出了合格友军，
        /// `hasAnyEnemy` = 选区/补球的敌人集非空。刻意不合成一个可选项：两者都 false 才是真正的「什么都没有」。</para>
        /// <para>**为什么友军优先**：§4.6 用例「有友军 ⇒ AllySwap（优先友军，不抢怪）」—— 团队玩法里换位是为了救人，
        /// 不是为了绕背；单人情况（无友军）才回落到绕背（A4 已拍：玩法后果接受）。</para>
        /// </summary>
        public static SwapTargetKind ResolveSwapTargetKind(bool primaryIsAlly, bool hasAnyEnemy)
        {
            if (primaryIsAlly) return SwapTargetKind.Ally;
            return hasAnyEnemy ? SwapTargetKind.Enemy : SwapTargetKind.None;
        }

        /// <summary>
        /// C4 位移路径二选一（§4.3-2 / R3）：返回 **`AllySwap | EnemySwap`**，不再有 `SelfOnly`。
        /// <para>**A4 的机械后果**：`hasAlly == false` 返回 `EnemySwap`（不是「不换」）——单人照常与最近敌换位；
        /// 「连怪也没有」由 <see cref="ResolveSwapTargetKind"/> 的 `None` 拦在前面，不属于本函数的职责。</para>
        /// </summary>
        public static AllySwapMode ResolveAllySwapMode(bool hasAlly)
        {
            return hasAlly ? AllySwapMode.AllySwap : AllySwapMode.EnemySwap;
        }

        /// <summary>援护（C5）两态：有队友 ⇒ 位移 + 免疫；无 ⇒ 只免疫（单人降级）</summary>
        public static AllyGuardMode ResolveAllyGuardMode(bool hasAlly)
        {
            return hasAlly ? AllyGuardMode.AllyGuard : AllyGuardMode.SelfOnly;
        }

        /// <summary>
        /// 援护偏移（米，规格 §5.3-1）：队友**朝我这一侧** 1.2 米——不进开包边界（R3 已把这个键整个撤销，
        /// 所以全仓不应再有那个旧键名的字面量；源码锁 `NoAllyGuardOffsetKeyAnywhere` 就咬这一口）。
        /// 1.2 米 ≈ 两个玩家胶囊半径（0.5+0.5）再留 0.2 米余量：不叠模型、不挡对方走路，也不至于站到对方碰撞体里。
        /// </summary>
        public const float AllyGuardOffsetMeters = 1.2f;

        /// <summary>援护偏移的有效下界（米）：再小就会站进队友模型里。</summary>
        public const float MinAllyGuardOffsetMeters = 0.8f;

        /// <summary>援护偏移的有效上界（米）：再大就不是「身旁」而是「隔一条路」了。</summary>
        public const float MaxAllyGuardOffsetMeters = 3f;

        /// <summary>
        /// 「瞄准点就算指到了这个队友」的判定半径（米，G4）：8 米内无友军 ⇒ 回落半径内**最近**的友军（不丢技能）。
        /// </summary>
        public const float AllyGuardAimHitRadiusMeters = 8f;

        /// <summary>偏移收口：NaN/Inf → 默认值，其余鉗进 [<see cref="MinAllyGuardOffsetMeters"/>, <see cref="MaxAllyGuardOffsetMeters"/>]。</summary>
        public static float ClampOffset(float meters)
        {
            if (float.IsNaN(meters) || float.IsInfinity(meters)) return AllyGuardOffsetMeters;
            return Math.Clamp(meters, MinAllyGuardOffsetMeters, MaxAllyGuardOffsetMeters);
        }

        /// <summary>
        /// 援护选点（G1/G4）：瞄准点 8 米内有友军 ⇒ 取**瞄准点最近**的那个（“鼠标指谁就去谁旁边”）；
        /// 无 ⇒ 回落半径内**离我最近**的那个；一个都没有 ⇒ `Valid=false`（调用方降级到 `SelfOnly`，只发免疫）。
        /// <para>落点 = 队友位置 + 「队友 → 我」水平单位向量 × <see cref="ClampOffset"/>（缺省 1.2 米），Y 沿用队友的 Y；
        /// 真正的“站得住”由宿主用既有的 `ResolveSafeGroundedDestination` 扫掠判定（本函数不猜地形）。</para>
        /// <para>两人完全重合（方向解不出）⇒ `OffsetDirection = Zero`、落点 = 队友位置：宿主见位移量不够会跳过位移，
        /// 但**免疫照发**（位移与免疫解耦，G5）——绝不拿一个编造的方向把人往墙里炸。</para>
        /// </summary>
        public static AllyGuardPlan ResolveAllyGuardPlan(DdVec3 casterPos, DdVec3 aimPoint, IReadOnlyList<DdVec3> allyPositions)
        {
            if (allyPositions == null || allyPositions.Count == 0)
            {
                return new AllyGuardPlan(false, -1, false, casterPos, DdVec3.Zero);
            }

            int aimIndex = -1;
            float aimBest = float.MaxValue;
            int nearIndex = 0;
            float nearBest = float.MaxValue;
            for (int i = 0; i < allyPositions.Count; i++)
            {
                float toAim = DdVec3.HorizontalDistance(aimPoint, allyPositions[i]);
                if (toAim < aimBest)
                {
                    aimBest = toAim;
                    aimIndex = i;
                }
                float toMe = DdVec3.HorizontalDistance(casterPos, allyPositions[i]);
                if (toMe < nearBest)
                {
                    nearBest = toMe;
                    nearIndex = i;
                }
            }

            bool aimPointHit = aimIndex >= 0 && aimBest <= AllyGuardAimHitRadiusMeters;
            int index = aimPointHit ? aimIndex : nearIndex;
            DdVec3 allyPos = allyPositions[index];
            DdVec3 dir = (casterPos - allyPos).NormalizedHorizontal();
            DdVec3 destination = allyPos + dir * ClampOffset(AllyGuardOffsetMeters);
            return new AllyGuardPlan(true, index, aimPointHit, destination, dir);
        }

        /// <summary>
        /// 拉拽：拉拽距离 = `distance`；目标数上限取 `count`（默认 1）；削韧量随等级/环数缓升（消费端 AddStaggerDamage）。
        /// 注：原 `StaggerSeconds` 字段已改名 `StaggerForce` —— 原版 `Character.Stagger(Vector3)` 无时长参数（取证：
        /// assembly_valheim 仅一个公开重载），所谓「踉跄秒数」无法落地，按 refine#7 P0-2 改为可消费的削韧量，禁留死数值。
        /// </summary>
        public static PullTraversalPlan ComputePull(int playerLevel, int ringsAbsorbed, float requestedDistance, int configuredCount)
        {
            float level = Math.Max(0, playerLevel);
            float rings = Math.Max(0, ringsAbsorbed);
            float pull = ResolveMaxDistance(requestedDistance);
            int maxTargets = Math.Clamp(configuredCount <= 0 ? 1 : configuredCount, 1, 8);
            float stagger = Math.Clamp(0.6f + 0.01f * level + 0.05f * rings, 0.6f, 2f);
            return new PullTraversalPlan(pull, maxTargets, stagger);
        }

        /// <summary>
        /// 单个拉动目标的实际位移：朝施法者拉 `pullMeters`，但不越过「两胶囊半径之和 + 余量」（不把目标拉进人里）。
        /// 返回 0 表示该目标已贴到身前，无需位移。
        /// </summary>
        public static float PullDistanceForGap(float gapMeters, float contactBufferMeters, PullTraversalPlan plan)
        {
            if (float.IsNaN(gapMeters) || gapMeters <= 0f) return 0f;
            float usable = gapMeters - Math.Max(0f, contactBufferMeters);
            if (usable <= 0f) return 0f;
            return Math.Min(plan.PullMeters, usable);
        }

        /// <summary>传送门缺省触发半径（米）：种子与规则同源，防编辑器缺省与运行时缺省漂移。</summary>
        public const float DefaultPortalRadiusMeters = 1.5f;

        /// <summary>冲撞削韧基准值（被 Character.AddStaggerDamage 消费；成长段在 ComputeCharge）。</summary>
        public const float ChargeStaggerForceBase = 1.5f;

        /// <summary>
        /// 传送门：存续取 `duration`（默认 30s）、门实体数取 `count`（默认 2 = 一对，夹 2..4）、触发半径取 `radius`。
        /// **行为变更说明（refine#4 起）**：缺省触发半径 = <see cref="DefaultPortalRadiusMeters"/>（1.5m），**原为 2f**；
        /// 改口径是为了与编辑器种子同源（种子也落 1.5），r4 已完成清单已申报。
        /// </summary>
        public static PortalTraversalPlan ComputePortal(float configuredLifetime, int configuredCount, float configuredRadius)
        {
            return new PortalTraversalPlan(
                SkillPortalRules.ResolveLifetime(configuredLifetime),
                SkillPortalRules.ResolveMaxPortals(configuredCount),
                Math.Clamp(configuredRadius <= 0f ? DefaultPortalRadiusMeters : configuredRadius, 0.8f, 6f));
        }

        /// <summary>
        /// 位移落点：沿水平方向走到 <paramref name="maxDistance"/>，但撞墙就截断到
        /// 「墙面距离 -（胶囊半径 + 安全余量）」，绝不把玩家塞进地形里。
        /// <paramref name="probe"/> 为 null 视为一路无阻挡（仅调试/单测使用）；探针返回 NaN 则保守不动。
        /// </summary>
        public static TraversalPlan ResolveTravel(
            SpecialTraversalMode mode,
            DdVec3 start,
            DdVec3 direction,
            float maxDistance,
            float capsuleRadius,
            TraversalWallProbe probe)
        {
            TraversalSafety safety = SafetyOf(mode);
            DdVec3 dir = direction.NormalizedHorizontal();
            float max = ResolveMaxDistance(maxDistance);
            if (dir.IsZero) return new TraversalPlan(mode, start, 0f, false, safety);

            if (probe == null) return new TraversalPlan(mode, start + dir * max, max, false, safety);

            float wallDistance = probe(start, dir, max);
            if (float.IsNaN(wallDistance) || wallDistance <= 0f)
            {
                // 探针异常/贴身即墙：宁可不动，也不能穿墙
                return new TraversalPlan(mode, start, 0f, true, safety);
            }

            float radius = float.IsNaN(capsuleRadius) || capsuleRadius < 0f ? 0f : capsuleRadius;
            float limit = wallDistance - (radius + WallSafetyBufferMeters);
            float travel = limit <= 0f ? 0f : Math.Min(max, limit);
            bool stopped = travel < max - Epsilon;
            return new TraversalPlan(mode, start + dir * travel, travel, stopped, safety);
        }

        private static string NormalizeToken(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            var chars = new char[raw.Length];
            int count = 0;
            for (int i = 0; i < raw.Length; i++)
            {
                char c = raw[i];
                if (!char.IsLetterOrDigit(c)) continue;
                chars[count++] = char.ToLowerInvariant(c);
            }
            return count == 0 ? "" : new string(chars, 0, count);
        }

        // `k=v;k=v` 的宽松扫描：不认识的键一律忽略，绝不因为多一个参数就让整条钩子失效
        private static string FindParamValue(string rawParams, string key)
        {
            if (string.IsNullOrEmpty(rawParams) || string.IsNullOrEmpty(key)) return "";
            string[] pairs = rawParams.Split(';');
            for (int i = 0; i < pairs.Length; i++)
            {
                string pair = pairs[i];
                int eq = pair.IndexOf('=');
                if (eq <= 0) continue;
                string k = pair.Substring(0, eq).Trim();
                if (!string.Equals(k, key, StringComparison.OrdinalIgnoreCase)) continue;
                return pair.Substring(eq + 1).Trim();
            }
            return "";
        }
    }

    /// <summary>世界钩子允许触及的原版门槛。</summary>
    public readonly struct WorldHookGate
    {
        /// <summary>恒为 false：**任何**世界钩子都不得绕过金属/矿物门槛。</summary>
        public bool BypassesMaterialGate { get { return false; } }

        /// <summary>恒为 false：**任何**世界钩子都不得绕过工作台/锻造台门槛。</summary>
        public bool BypassesWorkbenchGate { get { return false; } }
    }

    /// <summary>
    /// 世界钩子建造（W16 省材折扣）必须补齐的原版门槛纯核心判定：
    /// 宿主负责把 UnityEngine 对象翻译成布尔输入，这里只做与 Valheim 1.0.21
    /// 原版 `Player.HaveRequirements` 完全对齐的拦截结论，因此可以直接被 xUnit 单测钉住。
    /// </summary>
    public static class WorldHookBuildGateRules
    {
        /// <summary>
        /// 与 Valheim 1.0.21 原版 `HaveRequirements` 等价的建造门槛判定：
        /// <list type="bullet">
        /// <item>需要工作台（<paramref name="requiresStation"/>）且范围内没有对应站点
        /// （<paramref name="stationInRange"/> = false）且未开启 `GlobalKeys.NoWorkbench`
        /// 全局钥匙（<paramref name="noWorkbenchKey"/> = false）→ 拦截；</item>
        /// <item>需要 DLC（<paramref name="requiresDlc"/>）且未安装（<paramref name="dlcInstalled"/> = false，
        /// 含 `DLCMan.instance == null` 的保守口径）→ 拦截；</item>
        /// <item>其余一律放行（材料折算与门槛互不冲突）。</item>
        /// </list>
        /// 省材折扣绝不绕过工作台 / DLC 门槛。
        /// </summary>
        public static bool VanillaBuildGatesPassed(
            bool requiresStation,
            bool stationInRange,
            bool noWorkbenchKey,
            bool requiresDlc,
            bool dlcInstalled)
        {
            if (requiresStation && !stationInRange && !noWorkbenchKey) return false;
            if (requiresDlc && !dlcInstalled) return false;
            return true;
        }
    }

    /// <summary>
    /// 世界互动钩子（`special_handler = valheim_world_hook`）的纯规则：
    /// W15 碎岩镐矿脉加产、W16 天工锤 15m 维修与工程护盾、W17 丰饶耙催熟增产。
    /// 铁律（**适用范围已收窄，D 波 S2 订正**）：省材只动普通木石（复用 <see cref="W16BuildAccounting"/> 白名单），
    /// **任何**世界钩子都不得绕过金属/矿物与工作台门槛。
    /// <para>为什么是「世界钩子」而不是「任何钩子」：D1 无台制作的产品语义就是「免工作台造新物件」，
    /// 它落在独立处理器族 `craft_workshop` 上，**不查询**本 gate（<see cref="GateOf"/> 在 `src/` 全仓零调用），
    /// 因此本铁律对世界钩子族仍然是硬的；`craft_workshop` 族的边界另由三条细锁管
    /// （不放宽 DLC / 不放宽材料 / 不放宽建造，见 `tests/CraftWorkshopLockTests` L15-L17 与 d-wave-spec §0.7）。</para>
    /// </summary>
    public static class WorldHookRules
    {
        // ---------------- W16 天工锤 ----------------

        /// <summary>W16 一键满修半径（米）。</summary>
        public const float RepairRadiusMeters = 15f;

        /// <summary>可配置维修半径硬上限（米）。</summary>
        public const float MaxConfigurableRepairRadius = 30f;

        /// <summary>工程护盾比例（最大生命的 10%）。</summary>
        public const float EngineerShieldHpRatio = 0.10f;

        /// <summary>工程护盾保底值（与 W16 宿主实现一致）。</summary>
        public const float EngineerShieldHpFloor = 10f;

        /// <summary>工程护盾硬上限：防配置写歪出暴盾。</summary>
        public const float MaxEngineerShieldHp = 400f;

        // ---------------- W15 碎岩镐 ----------------

        /// <summary>矿辙额外产出倍率上限（2 倍）。</summary>
        public const float MaxOreYieldMultiplier = 2f;

        /// <summary>单个矿脉节点额外产出个数上限（防刷）。</summary>
        public const int MaxExtraOrePerNode = 6;

        // ---------------- W17 丰饶耙 ----------------

        /// <summary>催熟加速倍率上限（4 倍）。</summary>
        public const float MaxGrowAcceleration = 4f;

        /// <summary>
        /// 催熟加速倍率下界（1 倍 = 不加速）。B 波 · B5 起单独成常量：催熟推进单源
        /// <see cref="CropMaturityRules.ClampAccel"/> 与本类的 <see cref="ComputeGrowAcceleration"/> 共用这一对界，
        /// 禁在别处再写一份 1f/4f（第二份就是漂移源）。
        /// </summary>
        public const float MinGrowAcceleration = 1f;

        /// <summary>单次采集额外种子数上限。</summary>
        public const int MaxExtraSeedPerHarvest = 3;

        // 严格矿石节点白名单（名称取自 `valheim_Data/StreamingAssets/SoftRef/manifest_extended`）。
        // 不在表里的 prefab 一律返回 0 额外产出：宁可少给，也绝不把树/建筑/装饰算成矿。
        private static readonly string[] OreNodePrefabs =
        {
            "MineRock",
            "MineRock_Copper",
            "MineRock_Tin",
            "MineRock_Iron",
            "MineRock_Obsidian",
            "MineRock_Stone",
            "MineRock_Meteorite",
        };

        private static readonly HashSet<string> OreNodeSet = BuildOreNodeSet();

        private static HashSet<string> BuildOreNodeSet()
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < OreNodePrefabs.Length; i++) set.Add(OreNodePrefabs[i]);
            return set;
        }

        /// <summary>供端内调试/文档核对用的只读白名单视图。</summary>
        public static IReadOnlyList<string> OreNodes { get { return OreNodePrefabs; } }

        /// <summary>该 prefab 是否属于矿石节点白名单（大小写不敏感）。</summary>
        public static bool IsOreNodePrefab(string prefabName)
        {
            if (string.IsNullOrEmpty(prefabName)) return false;
            return OreNodeSet.Contains(prefabName);
        }

        /// <summary>维修半径收口：非法/未配置 → 15m；超大 → 30m；最小 1m。</summary>
        public static float ResolveRepairRadius(float configured)
        {
            if (float.IsNaN(configured) || configured <= 0f) return RepairRadiusMeters;
            if (float.IsPositiveInfinity(configured)) return MaxConfigurableRepairRadius;
            return Math.Clamp(configured, 1f, MaxConfigurableRepairRadius);
        }

        /// <summary>工程护盾血量：max(10, 10% 最大生命)，上限 400。</summary>
        public static float ComputeEngineerShieldHp(float maxHealth)
        {
            float health = float.IsNaN(maxHealth) || maxHealth <= 0f ? 0f : maxHealth;
            float raw = Math.Max(EngineerShieldHpFloor, health * EngineerShieldHpRatio);
            return Math.Min(raw, MaxEngineerShieldHp);
        }

        /// <summary>该材料能否享受省材减免：直接复用 W16 已收口的木石白名单，金属/矿物永不进此门。</summary>
        public static bool CanDiscountMaterial(string prefabName)
        {
            return W16BuildAccounting.IsWoodOrStoneMaterial(prefabName);
        }

        /// <summary>
        /// 问「该**世界钩子**能绕过哪些原版门槛」：答案永远是两项都为 false。
        /// 参数保留是为了让调用点显式声明「在为哪个钩子问门槛」。
        /// <para>本 gate 只对世界钩子族有意义：D 波新增的 `craft_workshop` 族**不查询**它
        /// （它的免台制作另受三条细锁约束，见 d-wave-spec §0.7 与 tests/CraftWorkshopLockTests），
        /// 所以「世界钩子不得绕门槛」这句话继续为真，不是靠把 D1 藏起来实现的。</para>
        /// </summary>
        public static WorldHookGate GateOf(SkillSpecialHandler handler)
        {
            return new WorldHookGate();
        }

        /// <summary>W15 矿脉额外产出倍率：随等级/环数平滑增长，夹在 1~2 倍。</summary>
        public static float ComputeOreYieldMultiplier(int playerLevel, int ringsAbsorbed)
        {
            float level = Math.Max(0, playerLevel);
            float rings = Math.Max(0, ringsAbsorbed);
            return Math.Clamp(1f + 0.005f * level + 0.04f * rings, 1f, MaxOreYieldMultiplier);
        }

        /// <summary>
        /// W15 单个矿石节点的额外产出个数：非白名单 prefab 或基础产量非正 → 0；
        /// 否则按倍率差额换算并夹到单节点上限。
        /// </summary>
        public static int ComputeExtraOreCount(string prefabName, int baseAmount, int playerLevel, int ringsAbsorbed)
        {
            if (!IsOreNodePrefab(prefabName)) return 0;
            if (baseAmount <= 0) return 0;

            double extra = Math.Floor(baseAmount * (double)(ComputeOreYieldMultiplier(playerLevel, ringsAbsorbed) - 1f));
            return (int)Math.Clamp(extra, 0d, MaxExtraOrePerNode);
        }

        /// <summary>W17 催熟加速倍率：随等级/环数平滑增长，夹在 1~4 倍。</summary>
        public static float ComputeGrowAcceleration(int playerLevel, int ringsAbsorbed)
        {
            float level = Math.Max(0, playerLevel);
            float rings = Math.Max(0, ringsAbsorbed);
            return Math.Clamp(1f + 0.01f * level + 0.1f * rings, MinGrowAcceleration, MaxGrowAcceleration);
        }

        /// <summary>W17 单次采集额外种子数：基础产量非正 → 0；否则按等级/环数提升比例并夹到上限。</summary>
        public static int ComputeExtraSeedCount(int baseAmount, int playerLevel, int ringsAbsorbed)
        {
            if (baseAmount <= 0) return 0;

            float level = Math.Max(0, playerLevel);
            float rings = Math.Max(0, ringsAbsorbed);
            float ratio = Math.Clamp(0.25f + 0.001f * level + 0.02f * rings, 0f, 0.5f);
            double extra = Math.Floor(baseAmount * (double)ratio);
            return (int)Math.Clamp(extra, 0d, MaxExtraSeedPerHarvest);
        }
    }

    /// <summary>
    /// W01 万剑归宗周边齐射（`special_handler = orbit_weapon_volley`）的纯规则：
    /// 齐射发数钳制，以及音效键优先级——先按 `skill_id` 索引，再回落旧式 `wuhunId|skillName`。
    /// </summary>
    public static class OrbitVolleyRules
    {
        /// <summary>单次齐射的硬上限（把数）。</summary>
        public const int MaxVolleyCount = 12;

        /// <summary>单次齐射的下限（把数）。</summary>
        public const int MinVolleyCount = 1;

        /// <summary>音效键后缀分隔符（与 `skill_presentation.csv` 的 `sound_key` 中 `#spawn` / `#fire` 同口径）。</summary>
        public const string SoundSuffixSeparator = "#";

        /// <summary>旧式键的武魂与技能名分隔符。</summary>
        public const string LegacyKeySeparator = "|";

        /// <summary>齐射发数钳制：夹在 1~12 把。</summary>
        public static int ClampVolleyCount(int requested)
        {
            return Math.Clamp(requested, MinVolleyCount, MaxVolleyCount);
        }

        /// <summary>按等级/环数推导齐射发数：基底 4 把，每 30 级 +1、每 3 环 +1，夹在 1~12。</summary>
        public static int ComputeVolleyCount(int playerLevel, int ringsAbsorbed)
        {
            int level = Math.Max(0, playerLevel);
            int rings = Math.Max(0, ringsAbsorbed);
            long count = 4L + level / 30L + rings / 3L;
            return ClampVolleyCount((int)Math.Clamp(count, MinVolleyCount, MaxVolleyCount));
        }

        /// <summary>
        /// 按优先级输出音效查表候选键：
        /// `skill_id#后缀` → `skill_id` → `wuhunId|skillName#后缀` → `wuhunId|skillName`。
        /// 空段自动跳过并去重，调用方从前往后第一个命中即用。
        /// </summary>
        public static IReadOnlyList<string> ResolveSoundKeys(string skillId, string wuhunId, string skillName, string slotSuffix)
        {
            string skill = Trim(skillId);
            string wuhun = Trim(wuhunId);
            string name = Trim(skillName);
            string suffix = Trim(slotSuffix).TrimStart('#');

            var keys = new List<string>(4);
            if (skill.Length > 0)
            {
                if (suffix.Length > 0) AddKey(keys, skill + SoundSuffixSeparator + suffix);
                AddKey(keys, skill);
            }
            if (wuhun.Length > 0 && name.Length > 0)
            {
                string legacy = wuhun + LegacyKeySeparator + name;
                if (suffix.Length > 0) AddKey(keys, legacy + SoundSuffixSeparator + suffix);
                AddKey(keys, legacy);
            }
            return keys;
        }

        /// <summary>首选音效键（候选为空时返回空串，调用方直接走 fallback 音效）。</summary>
        public static string ResolvePrimarySoundKey(string skillId, string wuhunId, string skillName, string slotSuffix)
        {
            IReadOnlyList<string> keys = ResolveSoundKeys(skillId, wuhunId, skillName, slotSuffix);
            return keys.Count == 0 ? "" : keys[0];
        }

        private static void AddKey(List<string> keys, string key)
        {
            if (string.IsNullOrEmpty(key)) return;
            for (int i = 0; i < keys.Count; i++)
            {
                if (string.Equals(keys[i], key, StringComparison.Ordinal)) return;
            }
            keys.Add(key);
        }

        private static string Trim(string raw)
        {
            return raw == null ? "" : raw.Trim();
        }
    }
}
