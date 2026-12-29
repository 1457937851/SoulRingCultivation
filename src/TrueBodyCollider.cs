using System;
using UnityEngine;

namespace DouluoDalu
{
    /// <summary>
    /// A3（需求真源 .scratch/truebody-v1/requirements.md §A3 / 总则 4-c）：
    /// **真身期玩家胶囊碰撞体恒为「本体世界尺度」**——模型是装饰层，不按模型尺寸放大；
    /// 反而要把 prefab 上的 CapsuleCollider 按根缩放**反除**，抵消真身（与附体叠加）的根放大，
    /// 保证任何形态都能过平时能过的门洞（原版胶囊 height 1.85m，×1.3 会变成 2.405m &gt; 2m 门洞）。
    ///
    /// 本类只做三件事：**记账 / 读写 / 计时**。所有数值口径在 Core：
    ///   - 反除与逃生收缩 → <see cref="TrueBodyColliderRules"/>（纯函数，xUnit 覆盖）；
    ///   - 卡住判定、阈值、防抖 → <see cref="TrueBodyStuckEscapeRules"/>（纯函数，xUnit 覆盖）。
    ///
    /// 记账纪律（为什么必须记原值而不是「除以当前缩放」反算）：
    ///   height/radius/center 是**局部单位**，真身期被我们改写后，退出时若用「再除/乘一次当前缩放」反算，
    ///   浮点误差会随每次开关累积（附体还能反复开关）。这里在真身开启**之前**采样一次原值，
    ///   退出时逐字段写回，字节级回到 prefab 口径。
    ///
    /// 覆盖的退出路径（全部经 <see cref="Restore"/> 或 <see cref="BeastForm.RefreshScale"/> 的 Sync 收口）：
    ///   正常到期 / 死亡 / 切魂 / 洗练（都走 SkillSystem.EndTrueBody）
    ///   退世界（BeastForm.ResetOnExitWorld → RefreshScale + SkillSystem.ResetOnExitWorld → ResetOnExitWorld）
    ///   开身失败回滚（TrueBodyRollbackStep.RestoreCollider）。
    /// </summary>
    public static class TrueBodyCollider
    {
        /// <summary>真身倍率的「生效」门限（与 BeastForm.Tick / EndTrueBody 的既有口径一致）。</summary>
        private const float TrueBodyScaleEpsilon = 1.0001f;

        // ---------- 记账（本体原值，唯一事实源） ----------
        private static CapsuleCollider s_collider;
        private static GameObject s_owner;
        private static TrueBodyCapsule s_original;
        private static bool s_recorded;
        private static bool s_applied;

        // ---------- 卡住逃生（Core 状态机 + 宿主计时观测量） ----------
        private static StuckEscapeState s_escape;
        private static Vector3 s_lastPosition;
        private static bool s_lastPositionValid;

        // ---------- 待还原（真身已结束、胶囊仍缩着等回弹，R2-3） ----------
        private static RestorePendingState s_pending;

        /// <summary>「拒绝重记」告警的节流间隔（秒）：闸门现在会每帧重试，不限流会把日志刷爆。</summary>
        private const float RejectLogIntervalSeconds = 10f;
        private static float s_rejectLogUntil;

        /// <summary>回弹探针的碰撞体缓冲（复用避 GC；用完逐项清空防残留驱逐）。上限同时是保守判阻塞的阈值。</summary>
        private const int ProbeBufferSize = 32;
        private static readonly Collider[] s_probeHits = new Collider[ProbeBufferSize];

        /// <summary>当前是否处于逃生窗口（端内探针/自检用）。</summary>
        public static bool IsEscaping
        {
            get { return TrueBodyStuckEscapeRules.IsEscapingAt(s_escape, Time.time); }
        }

        /// <summary>是否已记下本体原值（无账本时 Restore/Sync 一律不动碰撞体）。</summary>
        public static bool HasRecord
        {
            get { return s_recorded && s_collider != null; }
        }

        /// <summary>
        /// 真身开启**之前**调用（此时 TrueBodyScale 还没写）⇒ 记下 prefab 口径的本体值。
        /// <para>
        /// 为什么必须在真身之前：若等真身已开启、根已放大后才第一次读到碰撞体，
        /// 读到的可能是「已经缩小的值」，一旦被当成原始值记下来就是永久缩水。
        /// 因此 <see cref="EnsureRecorded"/> 在真身活跃期**拒绝新建账本**（宁可本单失效，绝不写坏原值）。
        /// </para>
        /// </summary>
        public static void Prepare(Player player)
        {
            if (player == null) return;
            try
            {
                EnsureRecorded(player);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[TrueBody] 碰撞体原值采样失败（真身继续开启，胶囊保持原版伸缩）：" + e);
            }
        }

        /// <summary>
        /// 按当前根缩放刷新碰撞体：真身活跃 ⇒ 反除回本体世界尺寸（逃生窗口内再缩一档）；
        /// 非真身 ⇒ 写回本体原值。
        /// 调用点：<see cref="BeastForm.RefreshScale"/> 写完 localScale 之后（单点收口，覆盖所有缩放变化）。
        /// </summary>
        public static void Sync(Player player)
        {
            if (player == null) return;
            try
            {
                if (!EnsureRecorded(player)) return;
                ApplyCurrent(player);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[TrueBody] 碰撞体反除失败（真身继续开启，胶囊保持当前值）：" + e);
            }
        }

        /// <summary>
        /// 写回本体原值并清掉逃生计时（退出路径兜底；幂等，可重复调用）。
        /// **不做「除以当前缩放」反算**——逐字段写回记录值，零漂移。
        /// <para>
        /// R2-3：若此刻存在「待还原」标记（真身结束时探针报重叠，见 <see cref="PrepareRestore"/>），
        /// 本函数**不写回**而是继续保持缩小态，交给 <see cref="TickPendingRestore"/> 每帧重试 / 5s 超时兜底。
        /// 回滚链（TrueBodyRollbackStep.RestoreCollider）从不设待还原标记，行为与之前完全一致。
        /// </para>
        /// </summary>
        public static void Restore(Player player)
        {
            try
            {
                s_escape = StuckEscapeState.Fresh;
                s_lastPositionValid = false;
                if (!s_recorded) return;

                // 同一个玩家对象（或拿不到 player 的退世界路径）：直接写回原值，并保留账本供下次开身复用
                bool sameOwner = player == null || s_owner == null || s_owner == player.gameObject;
                if (sameOwner && s_collider != null)
                {
                    if (s_pending.Pending)
                    {
                        // 待还原：保持缩小（世界尺寸与刚结束的真身期一致），等轮询放行或超时
                        Write(s_collider, ShrunkLocal());
                        return;
                    }

                    WriteOriginalValue();
                    return;
                }

                // 换玩家对象 / 旧碰撞体已随场景销毁：旧账本作废（新对象本身是 prefab 口径）
                ClearRecord();
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[TrueBody] 碰撞体还原失败：" + e);
            }
        }

        /// <summary>写回本体原值 + 一次性日志（已还原时不再重复刷）。</summary>
        private static void WriteOriginalValue()
        {
            Write(s_collider, s_original);
            if (s_applied)
            {
                s_applied = false;
                DouluoPlugin.Log.LogInfo("[TrueBody] 胶囊碰撞体已还原到本体值：" + s_original);
            }
        }

        /// <summary>待还原/逃生期间该写的局部值：本体值再缩一档（缩放下，底面仍贴脚底）。</summary>
        private static TrueBodyCapsule ShrunkLocal()
        {
            return TrueBodyColliderRules.ShrinkForEscape(s_original, TrueBodyColliderRules.EscapeShrinkFactor);
        }

        /// <summary>当前是否把胶囊写得比本体更小（逃生态 或 待还原态）。</summary>
        private static bool IsShrinkActive()
        {
            // 用状态位 Escaping 而不是「窗口还没过」：窗口刚到期、宿主还没拿到探针结果的那一瞬，
            // 胶囊事实上仍是缩小的（上一帧写的就是缩小值）——此时若真身刚好结束，必须按「缩着」处理。
            return s_escape.Escaping || s_pending.Pending;
        }

        /// <summary>
        /// 真身结束**收尾前**的探针决策（R2-3）。必须在 `BeastForm.TrueBodyScale = 1f` **之前**调用：
        /// 此刻玩家根仍带真身缩放，目标几何（本体世界尺寸）与位置都还是真身期那一份，探得准；
        /// 若等缩放归 1 之后再探，RefreshScale→Sync 已经把胶囊捅回本体尺寸，去穿透推力已经发生了。
        /// <para>
        /// 只有「此刻正缩着」才需要探针：未缩小时世界胶囊前后都是本体尺寸（只是局部值随缩放变），
        /// 写回不产生任何世界尺寸跳变，也就没有去穿透推力。这样经大多数退出路径依旧零物理查询。
        /// </para>
        /// </summary>
        public static void PrepareRestore(Player player)
        {
            try
            {
                if (!s_recorded || s_collider == null || player == null) return;

                if (!IsShrinkActive() || !RestoreBlocked(player))
                {
                    s_pending = TrueBodyRestorePendingRules.Cancel();
                    return;
                }

                s_pending = TrueBodyRestorePendingRules.Begin(s_pending, Time.time);
                DouluoPlugin.Log.LogWarning("[TrueBody] 真身结束但目标胶囊仍与几何体重叠：保持缩小态，最多 "
                    + TrueBodyRestorePendingRules.MaxWaitSeconds.ToString("0.#") + "s 后强制写回（防弹飞/挤入地形）");
            }
            catch (Exception e)
            {
                s_pending = TrueBodyRestorePendingRules.Cancel();
                DouluoPlugin.Log.LogWarning("[TrueBody] 真身结束探针失败（按不阻塞处理、照旧写回）：" + e);
            }
        }

        /// <summary>
        /// 待还原轮询（R2-3）：真身已经结束，**不依赖 soul.TrueBodyUntil**，由 <see cref="SkillSystem.TickTrueBody"/>
        /// 在 hasState 早退之前每帧调用。探针放行 ⇒ 立即写回；到点 ⇒ 强制写回并 WARNING。
        /// </summary>
        public static void TickPendingRestore(Player player)
        {
            if (player == null || !s_pending.Pending) return;
            try
            {
                // 真身重新开启 / 账本已作废 / 换了玩家对象：待还原无意义，直接取消
                if (IsTrueBodyScaleActive() || !s_recorded || s_collider == null
                    || (s_owner != null && s_owner != player.gameObject))
                {
                    s_pending = TrueBodyRestorePendingRules.Cancel();
                    return;
                }

                bool blocked = RestoreBlocked(player);
                RestorePendingState next;
                RestorePendingAction action = TrueBodyRestorePendingRules.Step(s_pending, Time.time, blocked, out next);
                s_pending = next;

                if (action == RestorePendingAction.Restore)
                {
                    WriteOriginalValue();
                    DouluoPlugin.Log.LogInfo("[TrueBody] 待还原结束：目标胶囊已无重叠，胶囊写回本体值");
                }
                else if (action == RestorePendingAction.ForceRestore)
                {
                    WriteOriginalValue();
                    DouluoPlugin.Log.LogWarning("[TrueBody] 待还原超时 " + TrueBodyRestorePendingRules.MaxWaitSeconds.ToString("0.#")
                        + "s：强制写回本体值（周围仍拥挤，可能被地形推开一下）");
                }
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[TrueBody] 待还原轮询失败（本轮跳过）：" + e);
            }
        }

        /// <summary>
        /// 每帧推进「卡住逃生」：判定/阈值/防抖全在 Core（<see cref="TrueBodyStuckEscapeRules"/>），
        /// 这里只采集三个观测量（方向输入 / 水平速度 / 是否可逃生）并执行缩小-恢复与中文提示。
        /// 调用点：<see cref="SkillSystem.TickTrueBody"/>（真身活跃期每帧一次）。
        /// </summary>
        public static void TickEscape(Player player, SoulState soul)
        {
            if (player == null) return;
            try
            {
                bool active = soul != null && Time.time < soul.TrueBodyUntil && IsTrueBodyScaleActive();
                // 飞行/游泳/挂接（船/床/椅）时的「原地按住方向键」不是卡住（悬停/划水/随船移动），不参与判定。
                // 挂接判据必须用 Character.IsAttached()（Player.cs:6465-6472 覆写：挂接期间 m_attached=true）：
                // Valheim 的挂接**不改父节点**（Player.UpdateAttach :6444-6462 只逐帧抄 position/rotation，
                // 全文件无 SetParent），所以旧写法 transform.parent == null 恒真 = 死代码。
                // IsAttachedToShip() 是 IsAttached() 的子集（Player.cs:6489-6496 仅在 m_attached 时才看 onShip），
                // 已被包含，不重复写。
                bool canEscape = active
                    && !player.IsAttached()
                    && !TrueBodyFlight.IsFlying(player)
                    && !player.IsSwimming();

                Vector3 position = player.transform.position;
                float dt = Time.deltaTime;
                float speed = 0f;
                if (s_lastPositionValid && TrueBodyColliderRules.IsFinite(dt) && dt > 0f)
                {
                    float dx = position.x - s_lastPosition.x;
                    float dz = position.z - s_lastPosition.z;
                    speed = (float)Math.Sqrt(dx * dx + dz * dz) / dt;
                }
                s_lastPosition = position;
                s_lastPositionValid = active;

                Vector3 move = player.GetMoveDir();
                bool hasInput = move.sqrMagnitude >= TrueBodyStuckEscapeRules.MinMoveInputSqr;

                StuckEscapeState next;
                StuckEscapeAction action = TrueBodyStuckEscapeRules.Step(
                    s_escape, Time.time, dt, canEscape, hasInput, speed, out next);
                s_escape = next;
                if (action == StuckEscapeAction.None) return;

                if (!EnsureRecorded(player)) return;

                // 窗口到期：先过重叠探针，合格才回弹（需求 §A3：不得无条件写回）
                if (action == StuckEscapeAction.TryRestore)
                {
                    ApplyTryRestore(player);
                    return;
                }

                ApplyCurrent(player);

                if (action == StuckEscapeAction.BeginEscape)
                {
                    DouluoPlugin.Log.LogInfo("[TrueBody] 卡住逃生触发：按住方向输入 " + TrueBodyStuckEscapeRules.StuckThresholdSeconds.ToString("0.#")
                        + "s 无水平位移（速度 " + speed.ToString("0.00") + "m/s），临时缩小胶囊 "
                        + TrueBodyStuckEscapeRules.EscapeHoldSeconds.ToString("0.#") + "s");
                    DouluoPlugin.ShowMsg(TrueBodyStuckEscapeRules.PlayerMessage);
                }
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[TrueBody] 卡住逃生判定失败（本轮跳过）：" + e);
            }
        }

        /// <summary>
        /// 退出世界 / 重生过渡：先把原值写回（若碰撞体还活着），再清账本与计时（防跨档泄漏）。
        /// <para>
        /// **写回失败时不清账**（R1-2）：若照旧 ClearRecord，胶囊就停在反除态/缩小态，
        /// 而下次非活跃期 EnsureRecorded 会把缩小值当原值重记 ⇒ **玩家永久变小**。
        /// 保留账本 ⇒ 下一次 Restore / 开身前 EnsureRecorded 会拿同一份原值再写一次：
        /// 最坏情况只是「这一档没还原」，原值永远不会被污染。
        /// </para>
        /// </summary>
        public static void ResetOnExitWorld()
        {
            bool restored = true;
            try
            {
                if (s_recorded && s_collider != null) Write(s_collider, s_original);
            }
            catch (Exception e)
            {
                restored = false;
                DouluoPlugin.Log.LogWarning("[TrueBody] 退世界碰撞体还原失败（保留账本，下次 Restore/开身再写一次；绝不把缩小值当原值重记）：" + e);
            }

            if (restored)
            {
                ClearRecord();
                return;
            }

            // 账本保留：只复位逃生计时与位移观测量（跨世界无意义），原值一个字不动
            s_escape = StuckEscapeState.Fresh;
            s_lastPositionValid = false;
            // 待还原也跨世界作废：缩小态属于旧世界，新世界的玩家对象本身是 prefab 口径
            s_pending = TrueBodyRestorePendingRules.Cancel();
        }

        // ---------- 内部 ----------

        private static bool IsTrueBodyScaleActive()
        {
            return BeastForm.TrueBodyScale > TrueBodyScaleEpsilon;
        }

        /// <summary>
        /// 确保账本存在。真身活跃期**拒绝新建/重记**（见 <see cref="Prepare"/> 的口径说明）。
        /// 换玩家对象（重生换体）时：旧碰撞体若还活着先写回原值，再过「重记合理性校验」才按新对象记账。
        /// </summary>
        private static bool EnsureRecorded(Player player)
        {
            CapsuleCollider collider = player.GetCollider();
            if (collider == null) return false;

            if (s_recorded && s_collider == collider && s_owner == player.gameObject) return true;

            if (IsTrueBodyScaleActive())
            {
                // 无账本（或账本属于别的对象）+ 真身已活跃：当前读数不可信（可能已被缩小），一律不记录、不改写
                return false;
            }

            if (s_recorded)
            {
                // 换了对象但还没到「真身活跃」：旧账本先试着还原（旧对象可能还活着）；写失败也只警告，
                // 原值一个字不丢（R1-2），下面还过重记校验。
                try
                {
                    if (s_collider != null) Write(s_collider, s_original);
                }
                catch (Exception e)
                {
                    DouluoPlugin.Log.LogWarning("[TrueBody] 旧账本碰撞体还原失败（继续走重记校验，原值不丢）：" + e);
                }

                // 第二道闸（R1-2 / R2-1）：新读数的世界尺寸明显小于账面原值 ⇒ 这是「被缩小的读数」，拒绝重记。
                // **绝不能在这里 ClearRecord**：一清账，下一次调用 s_recorded=false 就整段跳过本闸门，
                // 直落到下面的 s_original = Read(collider)，把刚拒绝的脏读数**无条件**记成原值（闸门一次性失效）。
                // 保留账本 ⇒ 每次调用都重跑闸门、每次都被拒 ⇒ A3 对那个对象永久不生效，但原值绝对安全。
                TrueBodyCapsule candidate = Read(collider);
                Vector3 lossy = player.transform.lossyScale;
                if (!TrueBodyColliderRules.IsPlausibleOriginal(s_original, candidate, lossy.x, lossy.y, lossy.z))
                {
                    if (Time.time >= s_rejectLogUntil)
                    {
                        s_rejectLogUntil = Time.time + RejectLogIntervalSeconds;
                        DouluoPlugin.Log.LogWarning("[TrueBody] 拒绝重记碰撞体原值：新读数 " + candidate + " 明显小于账面 " + s_original
                            + "（lossy=" + lossy.x.ToString("0.###") + "x" + lossy.y.ToString("0.###") + "x" + lossy.z.ToString("0.###")
                            + "），不记账也不改写（宁可 A3 不生效，绝不永久缩水；" + RejectLogIntervalSeconds.ToString("0.#") + "s 内不重复刷同一条）");
                    }
                    return false;
                }
            }

            s_collider = collider;
            s_owner = player.gameObject;
            s_original = Read(collider);
            s_recorded = true;
            s_applied = false;
            return true;
        }

        private static void ApplyCurrent(Player player)
        {
            if (!s_recorded || s_collider == null) return;

            if (!IsTrueBodyScaleActive())
            {
                if (s_pending.Pending)
                {
                    // 待还原态（真身已结束但回弹受阻）：继续缩着，不让任何一次 Sync 把胶囊提前捅回本体尺寸
                    Write(s_collider, ShrunkLocal());
                    s_applied = true;
                    return;
                }

                WriteOriginalValue();
                return;
            }

            // 真身重新开启 ⇒ 新一轮反除取代未完成的待还原（否则两个写回源会互斗）
            s_pending = TrueBodyRestorePendingRules.Cancel();

            // 真实生效的缩放：lossyScale 已把父级缩放折进来（原版玩家是场景根节点，等价于 localScale；
            // 用 lossyScale 是为了父级若被别的组件/mod 挂上缩放也不会算错）
            Vector3 lossy = player.transform.lossyScale;
            TrueBodyCapsule local = TrueBodyColliderRules.ReverseDivide(s_original, lossy.x, lossy.y, lossy.z);
            // 同上：按状态位判（窗口刚到期但尚未拿到探针结果时也继续缩着），而不是看「窗口还没过」
            if (s_escape.Escaping)
            {
                local = TrueBodyColliderRules.ShrinkForEscape(local, TrueBodyColliderRules.EscapeShrinkFactor);
            }
            Write(s_collider, local);

            if (!s_applied)
            {
                s_applied = true;
                DouluoPlugin.Log.LogInfo("[TrueBody] 胶囊碰撞体按根缩放反除：lossy=" + lossy.x.ToString("0.###")
                    + "x" + lossy.y.ToString("0.###") + "x" + lossy.z.ToString("0.###")
                    + "（本体 " + s_original + " → 局部 " + local + "）");
            }
        }

        /// <summary>
        /// 逃生窗口到期（需求 §A3：回弹前必须做重叠检测，不得无条件写回）：
        /// 探针说没重叠 ⇒ 写回本体尺寸；说重叠 ⇒ 延长窗口继续缩着；连续失败到上限 ⇒ 放弃回弹，保持缩小到真身结束。
        /// </summary>
        private static void ApplyTryRestore(Player player)
        {
            if (RestoreBlocked(player))
            {
                StuckEscapeState next;
                int attempts;
                StuckEscapeAction action = TrueBodyStuckEscapeRules.ExtendAfterBlocked(s_escape, Time.time, out next, out attempts);
                s_escape = next;

                if (action == StuckEscapeAction.GiveUpShrunk)
                {
                    DouluoPlugin.Log.LogWarning("[TrueBody] 逃生回弹连续 " + attempts.ToString()
                        + " 次被重叠检测拒绝（目标胶囊仍插在几何体里）：放弃回弹，胶囊保持缩小直到真身结束（EndTrueBody 会写回原值）");
                    // R2-4：缩着可能持续到真身结束（最长约 297s），不提示会被当成「真身变弱」的 bug 报
                    DouluoPlugin.ShowMsg(TrueBodyStuckEscapeRules.GiveUpMessage);
                }
                else
                {
                    DouluoPlugin.Log.LogInfo("[TrueBody] 逃生回弹被重叠检测拒绝（第 " + attempts.ToString()
                        + " 次）：目标胶囊仍与几何体重叠，保持缩小并延长窗口 "
                        + TrueBodyStuckEscapeRules.EscapeHoldSeconds.ToString("0.#") + "s");
                }

                ApplyCurrent(player);
                return;
            }

            StuckEscapeState confirmed;
            TrueBodyStuckEscapeRules.ConfirmRestore(s_escape, Time.time, out confirmed);
            s_escape = confirmed;
            ApplyCurrent(player);
            DouluoPlugin.Log.LogInfo("[TrueBody] 逃生回弹：目标胶囊无重叠，胶囊已写回本体尺寸");
        }

        /// <summary>
        /// 回弹前探针：把「反除后的本体胶囊」当目标体积，问 Physics 有没有静态几何体挡住。
        /// 判据刻意排除三类「不构成阻塞」的东西：
        ///   ① 玩家自己的碰撞体（目标体积必然完全包含当前缩小的胶囊，不排除就永远报重叠）；
        ///   ② 动态刚体（其他玩家/怪物/船/货车——它们会自己走开，不是地形）；
        ///   ③ trigger（QueryTriggerInteraction.Ignore）。
        /// 探针本身取目标胶囊的子集（半径内缩、抬底，见 <see cref="TrueBodyColliderRules.TryWorldProbe"/>）。
        /// <para>
        /// 为什么用 OverlapCapsuleNonAlloc 而不是 CheckCapsule：CheckCapsule 只回一个 bool，
        /// 无法把「玩家自己的胶囊」和「怪物/船」排除掉，而那两类必然命中，等于永远报重叠。
        /// </para>
        /// </summary>
        private static bool RestoreBlocked(Player player)
        {
            if (!s_recorded || s_collider == null || player == null) return false;

            Vector3 lossy = player.transform.lossyScale;
            TrueBodyCapsule target = TrueBodyColliderRules.ReverseDivide(s_original, lossy.x, lossy.y, lossy.z);

            float radius, half, centerUp;
            if (!TrueBodyColliderRules.TryWorldProbe(target, lossy.x, lossy.y, lossy.z, out radius, out half, out centerUp))
            {
                // 探针构不出来（账本脏数据）：按「不阻塞」处理——与旧的无条件回弹等价，绝不把玩家永久锁在缩小态
                return false;
            }

            Transform t = player.transform;
            Vector3 center = t.TransformPoint(new Vector3(target.CenterX, target.CenterY, target.CenterZ)) + Vector3.up * centerUp;
            Vector3 axis = AxisVector(t, target.Direction);
            Vector3 a = center - axis * half;
            Vector3 b = center + axis * half;

            int hits = Physics.OverlapCapsuleNonAlloc(a, b, radius, s_probeHits, ~0, QueryTriggerInteraction.Ignore);
            bool blocked = false;
            for (int i = 0; i < s_probeHits.Length; i++)
            {
                Collider hit = s_probeHits[i];
                s_probeHits[i] = null;   // 清缓冲，防下一帧读到上一次的残留
                if (hit == null || blocked) continue;
                if (hit == s_collider) continue;
                Transform hitTransform = hit.transform;
                if (hitTransform == null || hitTransform == t || hitTransform.IsChildOf(t)) continue;
                if (hit.attachedRigidbody != null) continue;   // 动态刚体不是地形几何
                blocked = true;
                DouluoPlugin.Log.LogInfo("[TrueBody] 回弹探针命中几何体：" + hit.name + "（layer " + hit.gameObject.layer.ToString() + "）");
            }

            if (!blocked && hits >= s_probeHits.Length)
            {
                // R2-2：命中数打满缓冲 ⇒ 可能还有真实几何体没被看到（前 N 个全被排除时尤其危险：
                // 第 N+1 个才是墙）。保守方向判阻塞：宁可让玩家多缩一会儿，也不能在真被墙裹着时
                // 假装「无重叠」直接回弹。
                blocked = true;
                DouluoPlugin.Log.LogWarning("[TrueBody] 回弹探针命中数达到上限 " + s_probeHits.Length.ToString()
                    + "（无法确认无遮挡）：保守判为阻塞");
            }

            return blocked;
        }

        /// <summary>direction 轴在**世界空间**的朝向（目标胶囊所属 transform 的对应基向量，模长为 1）。</summary>
        private static Vector3 AxisVector(Transform t, int direction)
        {
            switch (TrueBodyCapsule.ClampDirection(direction))
            {
                case TrueBodyCapsule.AxisX: return t.right;
                case TrueBodyCapsule.AxisZ: return t.forward;
                default: return t.up;
            }
        }

        private static TrueBodyCapsule Read(CapsuleCollider collider)
        {
            Vector3 center = collider.center;
            return new TrueBodyCapsule(collider.height, collider.radius, center.x, center.y, center.z, collider.direction);
        }

        private static void Write(CapsuleCollider collider, TrueBodyCapsule value)
        {
            if (collider == null) return;
            collider.height = value.Height;
            collider.radius = value.Radius;
            collider.center = new Vector3(value.CenterX, value.CenterY, value.CenterZ);
            // direction 刻意不动：改它等于把胶囊躺倒（物理语义完全另一回事），A3 只管尺寸
        }

        private static void ClearRecord()
        {
            s_collider = null;
            s_owner = null;
            s_original = default(TrueBodyCapsule);
            s_recorded = false;
            s_applied = false;
            s_escape = StuckEscapeState.Fresh;
            s_lastPositionValid = false;
            s_pending = TrueBodyRestorePendingRules.Cancel();
            s_rejectLogUntil = 0f;
        }
    }
}
