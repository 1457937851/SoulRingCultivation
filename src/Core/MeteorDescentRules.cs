using System;

namespace DouluoDalu
{
    /// <summary>
    /// 「陨石天降」演出阶段（m8-s07-meteor 片 3；片 6 形态重构后语义见各成员）。宿主控制器只负责
    /// 「按阶段做动作」，**阶段判定本身**一律走 <see cref="MeteorDescentRules.JudgeMeteorDescentPhase"/>
    /// （纯函数，xUnit 直测）——演出时序离线不可测（要端内盯着看几秒），下沉 Core 才有可测出点（红队 A4 同型教训）。
    /// </summary>
    public enum MeteorDescentPhase
    {
        /// <summary>没有演出在跑。</summary>
        None = 0,
        /// <summary>
        /// 片 6「传送先行」：**原版传送在途**（远程 2s 起跳 + 区块加载；近程没有传送，首帧即进
        /// <see cref="Flying"/>）。这一阶段不接管玩家位置、不锁输入 —— 位置所有权仍属原版
        /// <c>Player.UpdateTeleport</c>。（片 3/3.1 的 Ascending 是「从原位置升空」，形态重构后已不存在。）
        /// </summary>
        Teleporting = 1,
        /// <summary>下落段：起点在落点上方 <see cref="MeteorDescentRules.MeteorDescentStartHeightMeters"/> 米、
        /// 并沿「落点→施放点」方向偏出 <see cref="MeteorDescentRules.MeteorDescentHorizontalOffsetMeters"/> 米，
        /// **斜线**受控下坠 <see cref="MeteorDescentRules.MeteorDescentDurationSeconds"/> 秒（片 6.4 起）。</summary>
        Flying = 2,
        /// <summary>落地帧：钉到落点 → 恢复本体 → **同帧**播爆炸 + 结算落地 AoE（片 6 删掉了
        /// 「等原版传送特效播完」的延迟门）。</summary>
        Landing = 3,
        /// <summary>兜底恢复段：死亡 / 真身到期 / 异常 / 退世界 / 传送在途超上限——恢复视觉、解锁、清陨石，
        /// 然后销毁控制器。</summary>
        Recovering = 4
    }

    /// <summary>
    /// 真身槽 3「陨石天降」按下后的三种去向（m8-s07-meteor 片 4 起：本技**只**从真身槽进入，
    /// 普通第 3 魂技已回退成「青焰腾跃」）。判定单源 = <see cref="MeteorDescentRules.ResolveTriggerAction"/>。
    /// </summary>
    public enum MeteorTriggerAction
    {
        /// <summary>已有一发陨石演出在跑 ⇒ 拒绝。**必须在宿主分派口挡**：真身槽键虽然也过
        /// <c>SkillSystem.Cast</c> 的闸，但 <c>dd_bossmechanic cast</c> 等旁路不进那条闸。</summary>
        RejectPerforming = 0,
        /// <summary>大地图还开着 ⇒ 拒绝并提示先关地图（否则演出被地图整块盖住，玩家只看到 UI 在飞）。</summary>
        RejectMapOpen = 1,
        /// <summary>没有落点 ⇒ 进入武装选点态（不扣费、不进冷却，可再按一次取消）。</summary>
        ArmMapPointPick = 2,
        /// <summary>已有落点且地图已关 ⇒ 立刻走落点校验 + 传送先行演出。</summary>
        CastAtMarkedPoint = 3
    }

    /// <summary>
    /// 地图选点落点的**胶囊净空门**结论（m8-s07-meteor 片 3，带债④）：物理取数在宿主（`Physics.CheckCapsule`），
    /// 「挡了就抬 2m 再试一次、还挡就拒」的判定在 Core（纯函数）。
    /// </summary>
    public enum MarkedPointClearanceAction
    {
        /// <summary>净空，直接落。</summary>
        Pass = 0,
        /// <summary>被建筑/实心物占住 ⇒ 抬高 <see cref="MeteorDescentRules.MarkedPointLandingClearanceLiftMeters"/> 米再查一次。</summary>
        Lift = 1,
        /// <summary>抬过仍被占住 ⇒ 拒绝这次施放（落点类拒绝，退魂力不进 CD）。</summary>
        Reject = 2
    }

    /// <summary>
    /// M8 S07 重定位波片 3（m8-s07-meteor）的**演出时序与落点净空纯规则**（Core 层，零 Unity 依赖）。
    /// 片 6（m8-s07-meteor-s6）按尘 2026-12-03 拍板做了形态重构：
    /// <list type="bullet">
    /// <item><b>传送先行</b>：先把玩家送到落点（远程走原版 <c>Player.TeleportTo(distant:true)</c>），
    ///   再从落点上方的**斜线起点**俯冲砸落（片 6.4：起点=落点上方 150m + 朝施放者一侧偏 40m，观感是「天外飞来砸下」）。</item>
    /// <item><b>下落 6~8 秒</b>：从 150m 高空砸 7 秒 ≈ 21m/s，与旧形态同速但观感从「滑翔」变「陨石」。</item>
    /// <item><b>全队可见</b>：火球/预兆/音效改走原版 prefab 自带网络面（见 <see cref="FaderEntranceFxRules"/>）。</item>
    /// <item><b>300 秒 CD</b>：见 <see cref="MeteorDescentCdSeconds"/>。</item>
    /// </list>
    ///
    /// 出厂常量真源（宿主禁再写一份数字）：
    /// <list type="bullet">
    /// <item><see cref="MeteorDescentStartHeightMeters"/> = 150m：下坠起点高度（相对落点）。</item>
    /// <item><see cref="MeteorDescentHorizontalOffsetMeters"/> = 40m：起点水平偏移（朝施放者一侧）⇒ 斜线轨迹。</item>
    /// <item><see cref="MeteorDescentDurationSeconds"/> = 7s：下落段固定时长（尘拍板 6~8s 取中值）。</item>
    /// <item><see cref="MeteorPreDescentWaitTimeoutSeconds"/> = 16s：传送在途的等待上限（原版强制落地上限
    ///   15s + 1s 余量），超了只放弃演出（演出还没接管位置，见宿主 <c>Abort</c>）。</item>
    /// <item><see cref="MeteorDescentCdSeconds"/> = 300s：真身槽 3 专属冷却（其余机制仍是 6s 通用 CD）。</item>
    /// </list>
    ///
    /// 换包边界：无（纯代码，零 CSV / RPC / **新增** ZDO 键 / cfg 键）。
    /// </summary>
    public static class MeteorDescentRules
    {
        /// <summary>下坠起点高度（米）：玩家被抬到 <c>落点 + up × H + 水平偏移</c> 再**斜线**俯冲砸落。</summary>
        public const float MeteorDescentStartHeightMeters = 150f;

        /// <summary>
        /// 下坠起点的**水平偏移量**（米，片 6.4 尘端内观感修正）：起跳点不再正对落点头顶，
        /// 而是沿「落点 → 施放者原位」方向偏出 <see cref="MeteorDescentHorizontalOffsetMeters"/> 米，
        /// 于是轨迹是一条**斜线**（从天斜向砸向选点），观感才是「陨石从远处飞来砸下」而不是电梯直落。
        /// 40m 相对 150m 落差的可视角度约 15°，既看得出斜、又不至于让镜头对不上落点（端内可调）。
        /// </summary>
        public const float MeteorDescentHorizontalOffsetMeters = 40f;

        /// <summary>下落段固定时长（秒）。150m / 7s ≈ 21.4m/s，与片 3 的 60m / 2.8s 同速。</summary>
        public const float MeteorDescentDurationSeconds = 7f;

        /// <summary>水平方向判零阈值（米）：小于它视为「落点正在头顶」，改用调用方给的兜底方向。</summary>
        public const float DescentDirectionEpsilonMeters = 1e-4f;

        /// <summary>
        /// 传送在途等待上限（秒，A-5 订正口径）：原版 <c>Player.UpdateTeleport</c> 的 <c>!IsAreaReady</c> 早退
        /// （反编译 Player.cs:5975）**排在** <c>m_teleportTimer &gt; 15f</c> 强制落地分支（Player.cs:5986）**之前** ——
        /// 落点区块永远不就绪时，原版会**无限等**，那个 15s 根本到不了。所以 16s 是**我们自己的唯一逃生门**
        /// （不是「15s + 余量」这种因果）。超限 ⇒ 放弃这一发：取消在途传送 + 原地退出（见宿主 <c>Abort</c>）。
        /// **不再是**片 3 那条「演出中传送超时回原位」——传送现在先行，演出开始后不会再等传送。
        /// </summary>
        public const float MeteorPreDescentWaitTimeoutSeconds = 16f;

        /// <summary>
        /// 落地后的保护余量（秒）：无敌与免摔账本都覆盖「整段下坠 + 这点余量」，防落地瞬间被围殴秒掉。
        /// 片 3 的 6s 无敌是按 2.8s 俯冲配的；片 6 下落变 7s，固定 6s 会**在下坠途中就过期**
        /// ⇒ 改成「结算时长派生」，宿主禁写第二份数字（取值走 <see cref="ResolveProtectionWindowSeconds"/>）。
        /// </summary>
        public const float MeteorPostLandingProtectionSeconds = 3f;

        /// <summary>
        /// 真身槽 3「陨石天降」的专属冷却（秒）。尘 2026-12-03 拍板 300s：这是位移 + 范围伤害的终极大招，
        /// 6s 的通用机制 CD（<see cref="BossMechanicRules.MechanicCdSeconds"/>）会让它变成位移刷子。
        /// 其余 Boss 机制位不受影响（按 <see cref="BossMechanicRules.ResolveMechanicCdSeconds"/> 分流）。
        ///
        /// <para><b>实际限流口径（A-3 订正，尘 2026-12-03 拍板「每次真身一发」）</b>：运行时 CD 表
        /// （<c>TrueBodyInput.s_cdUntil</c>）在**每次进真身**（<c>Begin</c>）与 **<c>Reset</c>**（收尾/切魂/退世界）时
        /// 整个清空 ⇒ 这个 300s **只在同一个真身窗口内**拦截第二发；跨窗口的实际限流是**真身自身的 600s 冷却**。
        /// 也就是「一次真身一发」，不是「三百秒内一发」——别把两个口径说混。</para>
        /// </summary>
        public const float MeteorDescentCdSeconds = 300f;

        /// <summary>
        /// 垂直俯冲的加速指数（`p^1.6`）：`1` = 匀速直线（不像陨石），
        /// 越大越「砸」，取 1.6 —— 末段明显加速但不至于最后一帧瞬移。
        /// </summary>
        public const float DescentVerticalAccelExponent = 1.6f;

        /// <summary>落点胶囊被占住时的抬升量（米），抬一次仍占 ⇒ 拒绝。</summary>
        public const float MarkedPointLandingClearanceLiftMeters = 2f;

        // ---- 联机表现 C · Wave 1（#37 陨石落地冲击环）单源常量 ----
        // 单一放点 = MeteorFireballSync.Ignite（两端共用同一落地信号：本地与远端都走）⇒ 本地端
        // PlayLandingExplosion 不再另放（否则本地看双环）。（数值 = 迁前本地已有值，观感不变）
        /// <summary>落地冲击环半径（米）。</summary>
        public const float LandingRingRadiusMeters = 6f;
        /// <summary>落地冲击环时长（秒）。</summary>
        public const float LandingRingSeconds = 0.6f;
        /// <summary>落地冲击环颜色元素（两端同色：远端无 ctx 不可复算表现色，取固定火元素色）。</summary>
        public const string LandingRingElement = "fire";

        // ---- 联机表现 C · Wave 3（kind 5 陨石岩块皮肤）远端同构常量 ----
        // 本机 `MeteorDescentRuntime` 的 `BuildMeteorVisual` / `BuildNativeRock` / `BuildProceduralFallbackRock` / `FlyStep`
        // 四个方法带 10+ 条逐字锁 ⇒ **本批一字不改**；这里只把它们的数值记下来给远端同构件用，
        // 并由 Wave 3 源码锁（测试）把两边逐字拴住（改一边不改另一边 ⇒ 测试必红）。
        /// <summary>岩块挂点抬升（米）：本机 <c>FlyStep</c> 的 `pos + Vector3.up * 0.8f`。</summary>
        public const float AirRockHeightOffsetMeters = 0.8f;
        /// <summary>入场放大时长（秒）：本机 <c>FlyStep</c> 的 `Mathf.Clamp01(elapsed / 0.4f)`。</summary>
        public const float AirRockGrowInSeconds = 0.4f;
        /// <summary>入场初始缩放：本机 `Vector3.one * 0.25f`。</summary>
        public const float AirRockStartScale = 0.25f;
        /// <summary>入场终了缩放：本机 `Mathf.Lerp(0.25f, 1f, grow)` 的上界。</summary>
        public const float AirRockEndScale = 1f;
        /// <summary>岩块三轴自转角速度（度/秒）：本机 `Rotate(dt*220, dt*130, dt*60, Space.Self)`。</summary>
        public const float AirRockSpinXDegPerSec = 220f;
        public const float AirRockSpinYDegPerSec = 130f;
        public const float AirRockSpinZDegPerSec = 60f;
        /// <summary>光晕色（RGBA）：本机 `new Color(1f, 0.55f, 0.15f, 0.55f)`。</summary>
        public const float AirRockGlowR = 1f;
        public const float AirRockGlowG = 0.55f;
        public const float AirRockGlowB = 0.15f;
        public const float AirRockGlowA = 0.55f;
        /// <summary>光晕球缩放：本机 `Vector3.one * 2.4f`。</summary>
        public const float AirRockGlowScale = 2.4f;
        /// <summary>程序化兑底岩块色：本机 `new Color(1f, 0.42f, 0.1f)`。</summary>
        public const float AirRockFallbackR = 1f;
        public const float AirRockFallbackG = 0.42f;
        public const float AirRockFallbackB = 0.1f;
        /// <summary>程序化兑底岩块三轴缩放：本机 `new Vector3(1.5f, 1.35f, 1.6f)`。</summary>
        public const float AirRockFallbackScaleX = 1.5f;
        public const float AirRockFallbackScaleY = 1.35f;
        public const float AirRockFallbackScaleZ = 1.6f;
        /// <summary>入场缩放曲线：= <c>Lerp(AirRockStartScale, AirRockEndScale, Clamp01(elapsed / AirRockGrowInSeconds))</c>。</summary>
        public static float AirRockScaleAt(float elapsedSeconds)
        {
            float grow = elapsedSeconds / AirRockGrowInSeconds;
            if (!(grow > 0f)) grow = 0f;
            if (grow > 1f) grow = 1f;
            return AirRockStartScale + (AirRockEndScale - AirRockStartScale) * grow;
        }

        /// <summary>
        /// 真身槽 3 陨石天降的**位移审计标识**（m8-s07-meteor 片 4）。
        /// 为什么需要：真身怪物技一律不落 CSV 行（`CastMonsterSkill` 全家不读 CSV 费用/冷却），
        /// 所以这一发在服务器侧查不到「定义层」；若沿用借用的伤害载体 id 上报，服务器会按那条载体的
        /// <c>dash_distance</c> 算授权（S07_A02 = 0m ⇒ 回拉阈值 1m），几百米的正当传送会被判超授权并**把玩家拉回起点**。
        /// 服务器侧据此标识按 <see cref="SkillDisplacementRules.UnboundedDistanceMeters"/>（不限距离）授权，
        /// 仍然是 Core 常量单源、仍不看客户端上报的任何数值。
        /// </summary>
        public const string MechanicAuditSkillId = "S07_meteor";

        /// <summary>
        /// 无敌 / 免摔的共同保护窗口（秒）= 下落时长 + 落地余量。**单源派生**：改下落时长时保护窗口自动跟随，
        /// 宿主禁把 6f/9f 这类结果值再写一遍（片 3 的 6s 常量就是这样在片 6 变成「下坠途中过期」的）。
        /// </summary>
        public static float ResolveProtectionWindowSeconds()
        {
            return MeteorDescentDurationSeconds + MeteorPostLandingProtectionSeconds;
        }

        /// <summary>
        /// **演出阶段判定单源**（纯函数）。三个入参就是控制器每帧拿得到的三件事：
        /// <paramref name="secondsSinceDescentStart"/>（自**下坠起点**的秒数，负值 = 还没开始下坠）、
        /// <paramref name="teleportDone"/>（传送是否已落定 / 玩家是否已到落点）、
        /// <paramref name="timedOut"/>（外部硬中止：死亡 / 真身到期 / 切世界 / 异常 / 传送在途超上限）。
        ///
        /// 判定顺序（前一条先拦）：
        /// <list type="number">
        /// <item>硬中止 → <see cref="MeteorDescentPhase.Recovering"/>（无条件优先：死了就不能再演）</item>
        /// <item>传送还没落定 → <see cref="MeteorDescentPhase.Teleporting"/>（**片 6：传送先行**，此时不接管位置）</item>
        /// <item>下落段（&lt; <see cref="MeteorDescentDurationSeconds"/>）→ <see cref="MeteorDescentPhase.Flying"/></item>
        /// <item>其余 → <see cref="MeteorDescentPhase.Landing"/>（落地帧：爆炸 + AoE 同帧）</item>
        /// </list>
        /// 注意片上顺序：**先判传送、再判时长** —— 片 3 的顺序相反（飞行期内传送可以在途），
        /// 片 6 传送先行后这个窗口不存在了：传送没落定就没有下坠，绝不能拿旧时间轴硬算进度。
        /// </summary>
        public static MeteorDescentPhase JudgeMeteorDescentPhase(float secondsSinceDescentStart, bool teleportDone,
            bool timedOut)
        {
            if (timedOut) return MeteorDescentPhase.Recovering;
            if (float.IsNaN(secondsSinceDescentStart)) return MeteorDescentPhase.Recovering;
            if (!teleportDone) return MeteorDescentPhase.Teleporting;
            if (secondsSinceDescentStart < 0f) return MeteorDescentPhase.Teleporting;
            if (secondsSinceDescentStart < MeteorDescentDurationSeconds) return MeteorDescentPhase.Flying;
            return MeteorDescentPhase.Landing;
        }

        /// <summary>
        /// **起跳点水平偏移方向**（片 6.4 纯函数，零 Unity）。输出单位向量，指向「落点 → 施放者原位」那一侧
        /// （也就是轨迹的起点在施放者这一边，陨石朝落点斜着砸过去）。
        ///
        /// <para>参数：<paramref name="toLandingX"/>/<paramref name="toLandingZ"/> = 施放点→落点的水平分量
        /// （宿主传 <c>landingPos - startPos</c> 的 x/z）；<paramref name="fallbackX"/>/<paramref name="fallbackZ"/> =
        /// 落点正在头顶（水平分量≈0）时的兜底方向（宿主传 <c>-transform.forward</c> 的 x/z，
        /// 与 <c>ResolveMove</c> 的 FlatHeading 兜底同族）。</para>
        ///
        /// <para>返回 false = 两个方向都退化（极小概率：原地施放且 forward 垂直向上）⇒ 宿主退回纯垂直，绝不除零。</para>
        /// </summary>
        public static bool ResolveDescentStartOffsetDirection(
            float toLandingX, float toLandingZ, float fallbackX, float fallbackZ,
            out float dirX, out float dirZ)
        {
            dirX = 0f;
            dirZ = 0f;
            double mag = Math.Sqrt((double)toLandingX * toLandingX + (double)toLandingZ * toLandingZ);
            if (mag > DescentDirectionEpsilonMeters)
            {
                // 起点在「落点的施放者那一侧」= 施放点→落点方向的反向
                dirX = (float)(-toLandingX / mag);
                dirZ = (float)(-toLandingZ / mag);
                return true;
            }
            double fmag = Math.Sqrt((double)fallbackX * fallbackX + (double)fallbackZ * fallbackZ);
            if (fmag > DescentDirectionEpsilonMeters)
            {
                dirX = (float)(fallbackX / fmag);
                dirZ = (float)(fallbackZ / fmag);
                return true;
            }
            return false;
        }

        /// <summary>下落进度 0..1（线性：只喂给 <see cref="DescentVerticalProgress"/>，**宿主禁拿它算水平位移**）。</summary>
        public static float DescentProgress(float elapsedSeconds)
        {
            if (float.IsNaN(elapsedSeconds)) return 0f;
            float p = elapsedSeconds / MeteorDescentDurationSeconds;
            if (p <= 0f) return 0f;
            if (p >= 1f) return 1f;
            return p;
        }

        /// <summary>垂直进度 0..1（<c>p^1.6</c>：前段慢、末段加速砸落）。</summary>
        public static float DescentVerticalProgress(float elapsedSeconds)
        {
            float p = DescentProgress(elapsedSeconds);
            return (float)Math.Pow(p, DescentVerticalAccelExponent);
        }

        /// <summary>
        /// 落点胶囊净空结论：挡了且还没抬过 → 抬；挡了且已抬过 → 拒；不挡 → 放。
        /// </summary>
        public static MarkedPointClearanceAction ResolveClearanceAction(bool capsuleBlocked, bool alreadyLifted)
        {
            if (!capsuleBlocked) return MarkedPointClearanceAction.Pass;
            return alreadyLifted ? MarkedPointClearanceAction.Reject : MarkedPointClearanceAction.Lift;
        }

        /// <summary>
        /// 真身槽 3 按下的去向判定单源（纯函数，m8-s07-meteor 片 4）。判定顺序（前一条先拦）：
        /// <list type="number">
        /// <item>已有演出在跑 → <see cref="MeteorTriggerAction.RejectPerforming"/>（演出优先于一切，连改落点也不许）</item>
        /// <item>有落点但大地图还开着 → <see cref="MeteorTriggerAction.RejectMapOpen"/>（关地图再按，否则看不到演出）</item>
        /// <item>有落点 → <see cref="MeteorTriggerAction.CastAtMarkedPoint"/></item>
        /// <item>没落点 → <see cref="MeteorTriggerAction.ArmMapPointPick"/>（进选点态，不扣费不进冷却）</item>
        /// </list>
        /// 「地图开着但还没落点」**不拒**：玩家正在选点途中，武装态提示正是给这一步用的。
        /// </summary>
        public static MeteorTriggerAction ResolveTriggerAction(bool performing, bool mapOpen, bool hasMapPoint)
        {
            if (performing) return MeteorTriggerAction.RejectPerforming;
            if (!hasMapPoint) return MeteorTriggerAction.ArmMapPointPick;
            return mapOpen ? MeteorTriggerAction.RejectMapOpen : MeteorTriggerAction.CastAtMarkedPoint;
        }

        /// <summary>
        /// 真身到期是否必须中止陨石演出（纯函数，m8-s07-meteor 片 4）。
        /// 为什么：真身施放时玩家本体 Renderer 早被 <c>BeastMorph</c> 关掉 ⇒ 我们的隐藏账本为空（片 3.1 / S-1 的
        /// 「只记我们关掉的」语义）⇒ 真身结束的那一刻 <c>BeastMorph</c> 自己把本体点亮。若演出继续，玩家会看到
        /// 「本体 + 燃烧岩块」两套视觉。
        /// 只在「开始演出时真身是激活的」前提下判 true→false 边沿：普通形态施放时两参恒假，零影响。
        /// </summary>
        public static bool ShouldAbortOnTrueFormEnd(bool trueActiveAtBegin, bool trueActiveNow)
        {
            return trueActiveAtBegin && !trueActiveNow;
        }

        /// <summary>探针线（`dd_mappoint` 只读回显）用的稳定字符串，禁在宿主再写一份 switch。</summary>
        public static string ToWire(MeteorDescentPhase phase)
        {
            switch (phase)
            {
                case MeteorDescentPhase.Teleporting: return "Teleporting";
                case MeteorDescentPhase.Flying: return "Flying";
                case MeteorDescentPhase.Landing: return "Landing";
                case MeteorDescentPhase.Recovering: return "Recovering";
                default: return "None";
            }
        }
    }
}
