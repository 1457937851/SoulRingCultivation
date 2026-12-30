using System;

namespace DouluoDalu
{
    // ============================================================================================
    // M8 真身自由飞行（波次 m8-truebodyflight 片 1）：Core 纯规则（零 Unity / BepInEx / Harmony 引用）。
    //
    // 裁决（简报 §0，尘 2026-12-02 拍板）：
    //   ① 技术路线 = 借原版飞行通道（Character.m_flying + patch Character.UpdateMotion 每 tick 改写移动字段），
    //      不自建速度覆写、不走 m_debugFly；② 可飞范围 = 现 6 只翼兽（B05/B13/B16/B20/B26/S04，
    //      真源 = TrueBodyInputRules.s_wingedSouls；2026-12-02 由 4 只扩到 7 只，2026-12-03 移除 S07
    //      青焰龙王 ⇒ 6 只：Fader 模型只有一侧翅膀，机动性改走陨石天降传送 m8-s07-meteor）；
    //   ③ 操控 = 仿原版自由飞（视线朝向 + W 前进、Shift 冲刺、松手悬停约 3s 后按水平朝向缓降）；
    //   ④ 消耗 = 免费（唯一上限是真身时长）。
    //
    // 本文件只放「可离线单测」的部分：常量、三态状态机谓词、三维输入裁决、有限性护栏。
    // 宿主层（src/TrueBodyFlight.cs）只做反射读写 + Harmony 挂载，不含任何判定 —— 判定错了改这里并补测试。
    //
    // 三维向量复用 Core 既有的 DdVec3（src/Core/SkillTargetQuery.cs:503，全 Core 通用值类型），
    // 不另造第四份三元结构（Core 层严格零 UnityEngine 依赖，Vector3 进不来）。
    // ============================================================================================

    /// <summary>
    /// 真身飞行三态（与宿主层 <see cref="TrueBodyFlight"/> 的运行时状态机一一对应）：
    /// <see cref="None"/> 未飞 / <see cref="Flying"/> 飞行中 / <see cref="Descending"/> 降落中。
    /// 状态迁移表见简报 §2.3；降落中不可再起飞（防连点抖动），落地才回 <see cref="None"/>。
    /// </summary>
    public enum TrueBodyFlyMode
    {
        /// <summary>未飞：在地走，或已挂载但没起飞。</summary>
        None = 0,

        /// <summary>飞行中：宿主层每 tick 写 m_flying=true 并改写 m_moveDir / m_flySlowSpeed。</summary>
        Flying = 1,

        /// <summary>降落中：m_flying=false，宿主层每 tick 把 m_maxAirAltitude 钉在当前 y，直到 IsOnGround()。</summary>
        Descending = 2
    }

    /// <summary>
    /// 真身收尾（<c>TrueBodyFlight.Unmount</c>）时分三种出口，由
    /// <see cref="TrueBodyFlightRules.ResolveUnmountOutcome"/> 纯函数裁决，宿主层只照表执行。
    /// 为什么要有这个枚举：片 1 初版「真身结束就一律拆 registry」，会把 <c>m_maxAirAltitude</c>
    /// 基准停在撤离高度 → 60m 高空真身到期落地结算 100 点满摔伤（且同帧滑翔 50% 减免已被 EndTrueBody 撤掉）。
    /// 修正（尘拍板「免费、只受真身时长限制」）＝**孤儿降落**：真身结束后仍每 tick 钉基准直到落地。
    /// </summary>
    public enum TrueBodyUnmountOutcome
    {
        /// <summary>未起飞 / 已落地（<see cref="TrueBodyFlyMode.None"/>）→ 照旧移除 registry，无需继续钉基准。</summary>
        RemoveRegistry = 0,

        /// <summary>飞行中被打断（<see cref="TrueBodyFlyMode.Flying"/>）→ 转「孤儿降落」：registry 保留 + 置 Orphaned。</summary>
        EnterOrphanDescending = 1,

        /// <summary>已在降落中（<see cref="TrueBodyFlyMode.Descending"/>）→ 只补 Orphaned 标记，registry 保留，继续钉到落地。</summary>
        StayDescending = 2
    }

    /// <summary>
    /// 本 tick 的三维移动裁决结果：<see cref="Dir"/> 写入 <c>Character.m_moveDir</c>（单位向量或零），
    /// <see cref="SpeedMps"/> 写入 <c>Character.m_flySlowSpeed</c>/<c>m_flyFastSpeed</c>（标量，米/秒）。
    /// 原版 UpdateFlying 的算法是 <c>m_moveDir * 速度标量</c>，所以方向与速度必须分开填。
    /// </summary>
    public readonly struct TrueBodyFlightMove
    {
        public TrueBodyFlightMove(DdVec3 dir, float speedMps)
        {
            Dir = dir;              // 单位向量（零向量 = 不移动）
            SpeedMps = speedMps;    // 标量速度（米/秒，0 = 原地不动）
        }

        /// <summary>写入 m_moveDir 的三维方向（单位向量，零向量 = 原地不动）。</summary>
        public readonly DdVec3 Dir;

        /// <summary>写入 m_flySlowSpeed / m_flyFastSpeed 的标量速度（米/秒）。</summary>
        public readonly float SpeedMps;

        /// <summary>原地悬停：零方向 + 零速度（地面悬停 / 松手悬停 / 非法输入回落 / 引导锁让权 共用）。</summary>
        public static readonly TrueBodyFlightMove Hover = new TrueBodyFlightMove(DdVec3.Zero, 0f);

        /// <summary>是否原地不动（方向零且速度非正）。</summary>
        public bool IsHover { get { return Dir.IsZero && SpeedMps <= 0f; } }

        /// <summary>
        /// 本 tick 是否处于 W+Shift 冲刺档（= 速度达到 <see cref="TrueBodyFlightRules.FlySprintMps"/>）。
        /// A1（飞行冲刺耗体力）的单一判据：只有这一档扣体力，普通飞行（
        /// <see cref="TrueBodyFlightRules.FlyBoostMps"/>）/ 倒退 / 缓降 / 悬停均不扣。
        /// </summary>
        public bool IsSprinting { get { return SpeedMps >= TrueBodyFlightRules.FlySprintMps; } }
    }

    /// <summary>
    /// 真身飞行纯规则（xUnit 直测，宿主层零判定）：
    /// ① 7 个手感常量（拍板定，本波不开放 cfg）；② 飞行态准入 <see cref="ShouldFly"/>；
    /// ③ 三维输入裁决 <see cref="ResolveMove"/>；④ 有限性护栏（NaN/Inf 一律回落悬停，绝不写脏值进物理）；
    /// ⑤ 收尾裁决 <see cref="ResolveUnmountOutcome"/>（孤儿降落）、闸门失败分派
    /// <see cref="ShouldEnterOrphanOnGateFailure"/> 与降落缓冲 <see cref="ShouldPinMaxAirAltitude"/>
    /// （修正 5：本波唯一的安全承诺必须可测、且由宿主层真实调用）。
    /// </summary>
    public static class TrueBodyFlightRules
    {
        // ---------- 手感常量（简报 §3；测试 TrueBodyFlightTests 逐项锁死，不开放 cfg） ----------

        /// <summary>松手后的悬停时长（秒）：超过它就按水平朝向缓降。</summary>
        public const float FlyHoverSeconds = 3f;

        /// <summary>超时缓降的速度（米/秒）。水平分量 ≈ 6 × 1/√1.16 ≈ 5.57，下沉 ≈ 2.23（与既有滑翔 2.2 手感对齐）。</summary>
        public const float FlyGlideMps = 6f;

        /// <summary>W 前进速度（米/秒，沿三维视线，含俯仰 → 抬头即上升）。</summary>
        public const float FlyBoostMps = 13f;

        /// <summary>W + Shift 冲刺速度（米/秒）。</summary>
        public const float FlySprintMps = 24f;

        /// <summary>S 倒退速度（米/秒，沿视线反方向）。</summary>
        public const float FlyReverseMps = 8f;

        /// <summary>飞行转身速度（度/秒）：原版 m_flyTurnSpeed 默认 12 太小，转向像蜗牛，对齐 ROV 取 180。</summary>
        public const float FlyTurnDegPerSec = 180f;

        /// <summary>缓降下沉偏置（水平分量归一化 1.0 时叠加 -0.4 → 下倾角 ≈ 21.8°）。</summary>
        public const float FlyGlideDownBias = 0.4f;

        /// <summary>
        /// 进入「降落中」后至少要经过的物理 tick 数（片 4 任务 0 的第二层防护）：期间一律不判落地。
        ///
        /// 为什么需要：原版 <c>Character.IsOnGround()</c>（Character.cs:2854-2861）在
        /// <c>m_lastGroundTouch >= 0.2</c> 时返回 <c>m_body.IsSleeping()</c>。高空悬停（无 W/S、速度 0）
        /// 可能让刚体睡着，按飞行键降落的那一 tick 就会被判「已贴地」→ 释放 registry、停止钉基准 →
        /// 从悬停高度自由落体（40m 即 100 点满摔伤）。主防线是宿主 <c>EnterDescending</c> 里的
        /// <c>Rigidbody.WakeUp()</c>；本常量是第二条：给 PhysX 一个完整物理步把 sleeping 标志清掉。
        ///
        /// 取 2 的理由：唤醒与睡眠标志位的更新都在同一物理步内完成，最少需要 1 个完整 tick；
        /// 取 2 留一格余量，代价只是降落多花约 2 个物理步（≈0.04s），肉眼不可辨。
        /// </summary>
        public const int MinDescendTicks = 2;

        // ---------- 状态机谓词（宿主层直接消费，测试锁真值） ----------

        /// <summary>是否处于「飞行中」（唯一写 m_flying=true 的态）。</summary>
        public static bool IsFlying(TrueBodyFlyMode mode)
        {
            return mode == TrueBodyFlyMode.Flying;
        }

        /// <summary>是否处于「降落中」（钉 m_maxAirAltitude 的缓冲态）。</summary>
        public static bool IsDescending(TrueBodyFlyMode mode)
        {
            return mode == TrueBodyFlyMode.Descending;
        }

        /// <summary>
        /// 滑翔控制器是否应保持挂载（互斥红线）：飞行态（Flying/Descending）一律不得与真身滑翔并存 ——
        /// DdGlideController 会把 vel.y 钳到 -2.2、水平封顶 8，与 UpdateFlying 的自有无速度直接打架。
        /// 宿主层据此在起飞时卸滑翔、落地回 None 时重挂（互斥由构造保证，不靠两边各自守卫）。
        /// </summary>
        public static bool KeepsGlideMounted(TrueBodyFlyMode mode)
        {
            return mode == TrueBodyFlyMode.None;
        }

        // ---------- 收尾裁决与降落缓冲（修正 1 / 修正 5：本波唯一的安全承诺下沉成可测纯函数） ----------

        /// <summary>
        /// 本 tick 是否要把 <c>m_maxAirAltitude</c> 钉到当前高度（= 「半空退出零摔伤」的唯一手段）。
        /// 语义 = <c>mode == Descending &amp;&amp; !onGround</c>：落地那一 tick 已经不需要再钉
        /// （落地结算用的是上一 tick 的基准，差值不到一个物理 tick 的落距，远低于 4m 起伤线），
        /// 而上一 tick 的基准就是落地点的上一帧高度 → 落地 <c>num ≈ 0</c> → 零摔伤。
        ///
        /// **为什么必须抽成纯函数**：红队变异自证证实，片 1 把这条调用写在宿主层时，
        /// 删掉 <c>TickDescending</c> 里的 <c>PinMaxAirAltitude</c> 调用 39 项测试全绿 —— 安全承诺零自动化保护。
        /// 现在宿主层照本函数执行（<c>src/TrueBodyFlight.cs</c> TickDescending），测试与变异自证都盯这一行。
        /// </summary>
        public static bool ShouldPinMaxAirAltitude(TrueBodyFlyMode mode, bool onGround)
        {
            return mode == TrueBodyFlyMode.Descending && !onGround;
        }

        /// <summary>
        /// 本 tick 是否该结束「降落中」缓冲（= 落地成立）：<paramref name="onGround"/> ∧
        /// <paramref name="ticksSinceEntered"/> ≥ <see cref="MinDescendTicks"/>。
        /// 宿主层 <c>TickDescending</c> 每物理 tick 消费；**写了没人调等于没修**，
        /// 所以调用点有专门源码锁（tests/TrueBodyFlightTests.cs §片 4）。
        ///
        /// 为什么不能只看 <paramref name="onGround"/>：见 <see cref="MinDescendTicks"/> 的睡眠假落地推导 ——
        /// 刚体睡着时它会给假「贴地」。负数 tick 按「刚开始」处理（不满足门槛），物理上不会出现，只防脏值提前放行。
        /// </summary>
        public static bool ShouldFinishDescending(bool onGround, int ticksSinceEntered)
        {
            return onGround && ticksSinceEntered >= MinDescendTicks;
        }

        /// <summary>
        /// 收尾出口裁决（孤儿降落的总闸）：
        /// <list type="bullet">
        /// <item><see cref="TrueBodyFlyMode.Flying"/> → <see cref="TrueBodyUnmountOutcome.EnterOrphanDescending"/>
        ///       （先退飞行态，再进降落缓冲；**不移除 registry**）；</item>
        /// <item><see cref="TrueBodyFlyMode.Descending"/> → <see cref="TrueBodyUnmountOutcome.StayDescending"/>
        ///       （已经在缓冲里，只补 Orphaned）；</item>
        /// <item>其余（<see cref="TrueBodyFlyMode.None"/>）→ <see cref="TrueBodyUnmountOutcome.RemoveRegistry"/>。</item>
        /// </list>
        /// 关键红线：**Descending 一律保留 registry**。移除了就等于把基准钉在撤离高度 —— 摔死。
        /// </summary>
        public static TrueBodyUnmountOutcome ResolveUnmountOutcome(TrueBodyFlyMode mode)
        {
            if (mode == TrueBodyFlyMode.Flying) return TrueBodyUnmountOutcome.EnterOrphanDescending;
            if (mode == TrueBodyFlyMode.Descending) return TrueBodyUnmountOutcome.StayDescending;
            return TrueBodyUnmountOutcome.RemoveRegistry;
        }

        /// <summary>
        /// 闸门失败（真身态消失 / 切魂 / 真身克隆拆了）时这一 tick 该「进孤儿降落」还是「强退」，
        /// 宿主层 <c>TrueBodyFlight.Tick</c> 消费。
        ///
        /// **与 <see cref="ResolveUnmountOutcome"/> 语义不同，不得互相替代**：
        /// 那个回答「真身收尾时 registry 留不留」（收尾事件，一次性）；
        /// 这个回答「本 tick 闸门不过时走哪条路」（每 tick 的运行时分派）。两者都读 mode，但用途与时机是两回事。
        ///
        /// 判据：<paramref name="mode"/> ≠ None（= 上一 tick 跑过 UpdateFlying / 正在降落缓冲，人必然还在空中）
        /// ∧ 非游泳 ∧ 非翻滚。
        ///
        /// <paramref name="onGround"/> 刻意**不参与判定**（形参只为把契约钉进真值表，谁加回 `!onGround` 测试立刻红）：
        /// 原版 <c>Character.IsOnGround()</c>（Character.cs:2854-2861）在 <c>m_lastGroundTouch >= 0.2</c> 时
        /// 返回 <c>m_body.IsSleeping()</c>，而 <c>UpdateFlying</c> 从不重置 m_lastGroundTouch —— 也就是说
        /// **「飞行中 IsOnGround()」实际等价于「刚体是否睡眠」**。高空静止鬃停（无 W/S 输入、速度被抹到 0）
        /// 一旦让刚体进 sleep 就会被判「贴地」，拿它当空中判据的话，「上天 → 松手鬃停 → 等真身到期」
        /// 这条最典型路径会直接掉进 ForceExit → 落地 100 点满摔伤，正好打掉孤儿降落唯一要防的事故。
        /// </summary>
        public static bool ShouldEnterOrphanOnGateFailure(TrueBodyFlyMode mode, bool swimming, bool inDodge,
            bool onGround)
        {
            if (mode == TrueBodyFlyMode.None || swimming || inDodge) return false;
            // onGround 不入判：见上面的 XML 注释（飞行/降落态下它不可信，含 IsSleeping 分支）。
            return true;
        }

        // ---------- 飞行态准入 ----------

        /// <summary>
        /// 本 tick 是否允许处于飞行态（宿主层每物理 tick 消费；false ⇒ 强制退出）。
        /// 硬门：<paramref name="trueActive"/>（真身窗口在挂且真身克隆存活）∧ <paramref name="canFly"/>
        /// （<see cref="TrueBodyInputRules.CanFly"/>，= 翼兽 6 只（S07 青焰龙王 2026-12-03 移除））∧ 非死亡 ∧ 非游泳 ∧ 非翻滚。
        ///
        /// <paramref name="onGround"/> 刻意**不参与否决**（入参只为把契约钉进真值表，见下）：
        /// 落地既是合法起飞点也是合法悬停点 —— 若落地返回 false，起跳落地一瞬就会被强退，
        /// 「地面悬停，抬头+W 即升空」（简报 §2.4 裁决表地面行）物理上永远不可能；
        /// 落地后的移动归零由 <see cref="ResolveMove"/> 的地面行负责，不在这里退态。
        /// <paramref name="inDodge"/> 取硬门：原版翻滚门槛自带 IsOnGround()（Player.UpdateDodge），
        /// 空中翻滚不存在，所以它只在「地面翻滚 → 同 tick 起跳」这类边界生效，宁可不让起飞。
        /// </summary>
        public static bool ShouldFly(bool trueActive, bool canFly, bool swimming, bool inDodge, bool dead,
            bool onGround)
        {
            if (!trueActive || !canFly || dead || swimming || inDodge) return false;
            // onGround 不入否：见上面的 XML 注释（落地不误退飞行态是本波红线）。
            // 保留形参是为了让真值表 6 维全组合可测，且将来谁想给落地加早退时先看到这段注释。
            return true;
        }

        // ---------- 三维输入裁决 ----------

        /// <summary>
        /// 本 tick 的移动裁决（裁决表见简报 §2.4）：
        /// <list type="bullet">
        /// <item>W + Shift → 沿三维视线，<see cref="FlySprintMps"/></item>
        /// <item>W → 沿三维视线，<see cref="FlyBoostMps"/></item>
        /// <item>S（且不按 W）→ 沿视线反方向，<see cref="FlyReverseMps"/></item>
        /// <item>无动力输入 + 落地 → 零向量 / 0（地面悬停）</item>
        /// <item>无动力输入 + 距上次动力输入 &lt; <see cref="FlyHoverSeconds"/> → 零向量 / 0（悬停）</item>
        /// <item>无动力输入 + 超时 → 水平朝向叠 <see cref="FlyGlideDownBias"/> 下沉，<see cref="FlyGlideMps"/></item>
        /// </list>
        /// **动力输入优先于「落地」行**：简报裁决表的地面行写「地面悬停，抬头+W 即升空」，
        /// 若地面行压过 W 行则永远升不了空（两行互斥），故按括注取「落地只在无动力输入时生效」。
        /// </summary>
        /// <param name="lookDir">三维视线（player.GetLookDir()，含俯仰；±89° 钳制）</param>
        /// <param name="forwardFlat">玩家前向（transform.forward，缓降回落水平朝向用；函数内自己抹 y）</param>
        /// <param name="forward">按 W（"Forward" 动作）</param>
        /// <param name="backward">按 S（"Backward" 动作）</param>
        /// <param name="run">按 Shift（"Run" 动作，冲刺）</param>
        /// <param name="onGround">当前站在地上</param>
        /// <param name="sincePoweredSeconds">距上次动力输入（W/S）的秒数；负数/NaN 一律按「刚输入过」处理</param>
        public static TrueBodyFlightMove ResolveMove(DdVec3 lookDir, DdVec3 forwardFlat,
            bool forward, bool backward, bool run, bool onGround, float sincePoweredSeconds)
        {
            // 有限性护栏：NaN/Inf 一律回落悬停，绝不把脏值写进 m_moveDir / m_flySlowSpeed
            //（物理层吃到 NaN 会让玩家瞬移或永久卡死，比「没动」严重得多）。
            if (!IsFinite(lookDir) || !IsFinite(forwardFlat)) return TrueBodyFlightMove.Hover;

            if (forward)
            {
                DdVec3 dir = lookDir.Normalized3D();
                if (dir.IsZero) return TrueBodyFlightMove.Hover;
                return new TrueBodyFlightMove(dir, run ? FlySprintMps : FlyBoostMps);
            }

            if (backward)
            {
                DdVec3 dir = lookDir.Normalized3D();
                if (dir.IsZero) return TrueBodyFlightMove.Hover;
                return new TrueBodyFlightMove(dir * -1f, FlyReverseMps);
            }

            if (onGround) return TrueBodyFlightMove.Hover;

            // NaN 也让比较为 false → 走悬停分支（`<` 对 NaN 恒 false，这里显式写出来免得读漏）。
            if (float.IsNaN(sincePoweredSeconds) || sincePoweredSeconds < FlyHoverSeconds)
                return TrueBodyFlightMove.Hover;

            // 超时缓降：水平朝向（视线抹 y）+ 下沉偏置；水平分量近零（垂直上下看）回落玩家前向。
            DdVec3 flat = lookDir.NormalizedHorizontal();
            if (flat.IsZero) flat = forwardFlat.NormalizedHorizontal();
            if (flat.IsZero) return TrueBodyFlightMove.Hover;

            DdVec3 glide = flat + new DdVec3(0f, -FlyGlideDownBias, 0f);
            DdVec3 dirGlide = glide.Normalized3D();
            if (dirGlide.IsZero) return TrueBodyFlightMove.Hover;
            return new TrueBodyFlightMove(dirGlide, FlyGlideMps);
        }

        // ---------- A1（2026-12-30 尘拍板）：飞行冲刺耗体力 ----------
        //
        // 口径：真身飞行按 Shift 冲刺（run=true，FlySprintMps 24 m/s 档）时按原版跑步同一公式扣体力；
        // 普通飞行（不按 Shift）不扣；没体力不能冲刺（回落普通飞行速度）。
        //
        // 原版公式（反编译 Player.CheckRun 实证，2026-12-30）：
        //   float num  = Mathf.Lerp(1f, 0.5f, m_skills.GetSkillFactor(Skills.SkillType.Run));
        //   float num2 = m_runStaminaDrain * num;          // m_runStaminaDrain 默认 10
        //   num2 -= num2 * GetEquipmentMovementModifier();
        //   num2 += num2 * GetEquipmentRunStaminaModifier();
        //   m_seman.ModifyRunStaminaDrain(num2, ref num2, moveDir);   // ← ref 通道，留宿主
        //   UseStamina(dt * num2 * Game.m_moveStaminaRate);
        // 本 Core 负责「每秒消耗」+「本 tick 扣量」两段（纯算术，可离线直测）；
        // SE 修正那一句（ref 参）留在宿主（src/TrueBodyFlight.cs DrainSprintStamina）。

        /// <summary>原版 <c>Player.m_runStaminaDrain</c> 默认值（每秒）。</summary>
        public const float RunStaminaDrainPerSecond = 10f;

        /// <summary>
        /// 冲刺档是否要扣体力（A1 单一判据） = 本 tick 真的处于冲刺档（<see cref="TrueBodyFlightMove.IsSprinting"/>）。
        /// 宿主 TickFlying 只在它为真时扣体力。
        /// </summary>
        public static bool IsSprinting(TrueBodyFlightMove move)
        {
            return move.IsSprinting;
        }

        /// <summary>
        /// 没体力不能冲刺（照原版 <c>Player.CheckRun</c>：<c>UseStamina</c> 后 <c>!HaveStamina()</c> ⇒ 本 tick 跑不起来）。
        /// 宿主 ResolveInput 用它压 run 输入 ⇒ 回落普通飞行（<see cref="FlyBoostMps"/>）。
        /// </summary>
        public static bool CanSprint(bool runInput, bool hasStamina)
        {
            return runInput && hasStamina;
        }

        /// <summary>
        /// 原版跑步的每秒体力消耗（上面公式前三行逐字照抄；SE 修正那句 ref 调用留在宿主）。
        /// 非有限入参一律按 0 处理（NaN/±Inf 不得写进体力）；结果下限 0。
        /// </summary>
        public static float SprintStaminaPerSecond(float runSkillFactor, float equipmentMovementModifier,
            float equipmentRunStaminaModifier)
        {
            float sf = IsFinite(runSkillFactor) ? (runSkillFactor < 0f ? 0f : (runSkillFactor > 1f ? 1f : runSkillFactor)) : 0f;
            // Mathf.Lerp(1f, 0.5f, sf) = 1 + (0.5 - 1) * sf
            float skillMul = 1f + (0.5f - 1f) * sf;
            float drain = RunStaminaDrainPerSecond * skillMul;
            float moveMod = IsFinite(equipmentMovementModifier) ? equipmentMovementModifier : 0f;
            float runMod = IsFinite(equipmentRunStaminaModifier) ? equipmentRunStaminaModifier : 0f;
            drain -= drain * moveMod;
            drain += drain * runMod;
            return drain > 0f ? drain : 0f;
        }

        /// <summary>
        /// 单个物理 tick 的扣量 = <paramref name="staminaPerSecond"/> × Game.m_moveStaminaRate × dt
        /// （原版 <c>UseStamina(dt * num2 * Game.m_moveStaminaRate)</c>）。
        /// 非有限 / 非正值一律 0（绝不把脏值交给 UseStamina）。
        /// </summary>
        public static float SprintStaminaPerTick(float staminaPerSecond, float moveStaminaRate, float dt)
        {
            if (!IsFinite(staminaPerSecond) || !IsFinite(moveStaminaRate) || !IsFinite(dt)) return 0f;
            if (staminaPerSecond <= 0f || moveStaminaRate <= 0f || dt <= 0f) return 0f;
            float v = staminaPerSecond * moveStaminaRate * dt;
            return IsFinite(v) && v > 0f ? v : 0f;
        }

        // ---------- 有限性工具 ----------

        /// <summary>单个浮点是否有限（NaN/±Inf 为假）。</summary>
        public static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        /// <summary>三分量是否全部有限（NaN/±Inf 为假）。</summary>
        public static bool IsFinite(DdVec3 v)
        {
            return IsFinite(v.X) && IsFinite(v.Y) && IsFinite(v.Z);
        }
    }
}
