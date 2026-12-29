using System;
using System.Collections.Generic;
using System.Globalization;

namespace DouluoDalu
{
    // ============================================================================================
    // M8-10 引导完整矩阵（spec §6.7）：纯核心层，零 Unity / BepInEx 引用，xUnit 可直测。
    //
    // 本文件只做「数据 → 判定」的纯规则，不碰任何运行时对象：
    //   ① 词表解析（move_policy / turn_policy / release_mode 三组线值 → 强类型，非法取值一律回旧行为并报 false）；
    //   ② 慢移/慢转向倍率归一（0 = 未设置 ⇒ 缺省慢速档；结果夹 0.1..1）；
    //   ③ 结算判定（channel.min 最短有效时间 × release_mode 释放在何时生效 × 是否发终段）；
    //   ④ 打断判定（打断源矩阵逐格：是否打断 / 退费比例 / 是否仍释放；未声明 = 不打断 = 旧行为）；
    //   ⑤ 曲线求值（scaleByChannel 与 channel.drain 同一套 `kind/rate/cap` 语义，单源一个求值器）。
    //
    // 缺省契约（预置片）：extras == null（CSV 基线行）⇒ 消费端走 SkillChannelMatrix.Legacy，
    // 所有判定返回「旧行为」，505 行基线 + W01_A02/W02_A09 逐字节不变。
    // ============================================================================================

    /// <summary>引导期移动策略（`channel.move_policy`）。</summary>
    public enum SkillChannelMovePolicy
    {
        /// <summary>锁死移动（`locked`；历史上只有这一档通了）。</summary>
        Locked = 0,
        /// <summary>减速移动（`slow`；倍率取 `channel.move_slow_mult`，0 = 缺省慢速档）。</summary>
        Slow = 1,
        /// <summary>自由移动（`free`）。</summary>
        Free = 2
    }

    /// <summary>引导期转向策略（`channel.turn_policy`）。</summary>
    public enum SkillChannelTurnPolicy
    {
        /// <summary>不干预转向（`none`，旧行为）。</summary>
        None = 0,
        /// <summary>转向速率受限（`slow`）：每帧偏航角变化按 <see cref="SkillChannelMatrixRules.SlowTurnDegPerSecond"/> 限幅。</summary>
        Slow = 1,
        /// <summary>明确不干预（`free`）：与 <see cref="None"/> 同效果，语义上强调「自由转向」。</summary>
        Free = 2
    }

    /// <summary>引导释放时机（`channel.release_mode`）。</summary>
    public enum SkillChannelReleaseMode
    {
        /// <summary>松手即结算（缺省 = 旧行为）；到期也结算。</summary>
        OnRelease = 0,
        /// <summary>撑满 `channel.duration` 才结算终段；提前松手结束但不发终段。</summary>
        OnComplete = 1,
        /// <summary>`either`：与 <see cref="OnRelease"/> 同口径（兼容写法，文档与 lint 同源说明）。</summary>
        Either = 2
    }

    /// <summary>打断源（`interrupt_matrix[].source`，六格）。</summary>
    public enum SkillChannelInterruptSource
    {
        /// <summary>受击（施法者受伤）。</summary>
        Hit = 0,
        /// <summary>削韧（施法者进入踉跄）。</summary>
        Stagger = 1,
        /// <summary>移动（锁移动档下仍有位移输入/位移量）。</summary>
        Move = 2,
        /// <summary>放了别的技能。</summary>
        CastOther = 3,
        /// <summary>死亡。</summary>
        Death = 4,
        /// <summary>切区（跨区块/换群系）。</summary>
        ZoneChange = 5
    }

    /// <summary>一次引导结束的原因分类（供 trace / HUD / 退费口径）。</summary>
    public enum SkillChannelSettleReason
    {
        None = 0,
        /// <summary>撑满时长正常结束。</summary>
        Expired = 1,
        /// <summary>主动松手结算。</summary>
        Released = 2,
        /// <summary>松手但未过最短有效时间（终段作废）。</summary>
        ReleasedTooShort = 3,
        /// <summary>松手但当前模式要求撑满（`on_complete`：松手不结束，继续引导到到期）。</summary>
        ReleasedBeforeComplete = 4,
        /// <summary>被取消（右键 / Esc / 翻滚）。</summary>
        Cancelled = 5,
        /// <summary>被打断源打断。</summary>
        Interrupted = 6
    }

    /// <summary>
    /// 一次引导结束时的结算裁决（不可变）：是否发终段载荷、是否需要退费、结束原因。
    /// </summary>
    public readonly struct SkillChannelSettle
    {
        /// <summary>是否发放终段载荷（引导释放时刻的最终效果）。</summary>
        public readonly bool EmitFinal;
        /// <summary>结束原因。</summary>
        public readonly SkillChannelSettleReason Reason;
        /// <summary>应当退还的魂力（0 = 不退；打断退费比例已乘好）。</summary>
        public readonly float RefundSpirit;

        public SkillChannelSettle(bool emitFinal, SkillChannelSettleReason reason, float refundSpirit)
        {
            EmitFinal = emitFinal;
            Reason = reason;
            RefundSpirit = refundSpirit < 0f ? 0f : refundSpirit;
        }

        public bool Voided
        {
            get
            {
                return Reason == SkillChannelSettleReason.ReleasedTooShort
                    || Reason == SkillChannelSettleReason.ReleasedBeforeComplete;
            }
        }
    }

    /// <summary>
    /// 曲线求值（`scaleByChannel` 与 `channel.drain` 的公共语义，单源一个求值器）。
    /// 输出是**倍数**：`x` = 已引导秒数，返回 ≥0 的乘数；缺省（未配置或 rate=0）= 1 = 旧行为。
    ///   · `linear`      ：1 + rate × x
    ///   · `exponential` ：(1 + rate)^x
    ///   · `step`        ：1 + rate × ⌊x⌋（每整秒一档）
    ///   · `cap`（&gt;0）：把结果夹到 cap 以下（0 = 不限）
    /// </summary>
    public static class SkillChannelCurveRules
    {
        public static float Evaluate(SkillDefCurveKind kind, float rate, float cap, float x)
        {
            if (rate <= 0f) return ClampCap(1f, cap);
            if (x < 0f) x = 0f;
            if (float.IsNaN(x) || float.IsInfinity(x)) x = 0f;

            float v;
            switch (kind)
            {
                case SkillDefCurveKind.Exponential:
                    v = (float)Math.Pow(1.0 + rate, x);
                    break;
                case SkillDefCurveKind.Step:
                    v = 1f + rate * (float)Math.Floor(x);
                    break;
                case SkillDefCurveKind.Linear:
                default:
                    v = 1f + rate * x;
                    break;
            }
            if (float.IsNaN(v) || float.IsInfinity(v)) v = 1f;
            return ClampCap(v, cap);
        }

        /// <summary>按 V3 曲线对象求值（null = 未配置 = 倍数 1）。</summary>
        public static float Evaluate(SkillDefCurveV3 curve, float x)
        {
            if (curve == null) return 1f;
            return Evaluate(curve.Kind, curve.Rate, curve.Cap, x);
        }

        private static float ClampCap(float v, float cap)
        {
            if (cap > 0f && v > cap) return cap;
            return v < 0f ? 0f : v;
        }
    }

    /// <summary>
    /// 一条引导技的矩阵快照（不可变）：由 `SkillDefChannelV3` + `interrupt_matrix[]` 归一而成。
    /// <see cref="Legacy"/> = 旧行为（extras 缺失时消费端必须用它，保证基线零变化）。
    /// </summary>
    public sealed class SkillChannelMatrix
    {
        /// <summary>旧行为矩阵：锁移动 / 不干预转向 / 松手结算 / 无最短时长 / 无打断规则 / 不仍释放。</summary>
        public static readonly SkillChannelMatrix Legacy = new SkillChannelMatrix(
            SkillChannelMovePolicy.Locked, 1f, SkillChannelTurnPolicy.None, SkillChannelReleaseMode.OnRelease,
            0f, false);

        public readonly SkillChannelMovePolicy MovePolicy;
        /// <summary>慢移倍率（已归一：0.1..1；仅 <see cref="SkillChannelMovePolicy.Slow"/> 有用）。</summary>
        public readonly float MoveSlowMultiplier;
        public readonly SkillChannelTurnPolicy TurnPolicy;
        public readonly SkillChannelReleaseMode ReleaseMode;
        /// <summary>最短有效时间（秒；0 = 无门槛 = 旧行为）。</summary>
        public readonly float MinSeconds;
        /// <summary>打断后是否默认仍释放（`channel.release_on_interrupt`；矩阵格可覆盖）。</summary>
        public readonly bool ReleaseOnInterrupt;
        private SkillChannelMatrix(
            SkillChannelMovePolicy movePolicy,
            float moveSlowMultiplier,
            SkillChannelTurnPolicy turnPolicy,
            SkillChannelReleaseMode releaseMode,
            float minSeconds,
            bool releaseOnInterrupt)
        {
            MovePolicy = movePolicy;
            MoveSlowMultiplier = moveSlowMultiplier;
            TurnPolicy = turnPolicy;
            ReleaseMode = releaseMode;
            MinSeconds = minSeconds < 0f ? 0f : minSeconds;
            ReleaseOnInterrupt = releaseOnInterrupt;
        }

        /// <summary>本矩阵是否与旧行为逐字段等价（供消费端快速走旧路径与 xUnit 断言）。</summary>
        public bool IsLegacy
        {
            get
            {
                return MovePolicy == SkillChannelMovePolicy.Locked
                    && MoveSlowMultiplier >= 1f
                    && TurnPolicy == SkillChannelTurnPolicy.None
                    && ReleaseMode == SkillChannelReleaseMode.OnRelease
                    && MinSeconds <= 0f
                    && !ReleaseOnInterrupt;
            }
        }

        /// <summary>
        /// 由 V3 定义归一（`channel`）。空值/非法取值一律回落到对应旧行为缺省，
        /// 并在 <paramref name="warnings"/>（可空）里逐条记人话，绝不静默改语义。
        /// <para>
        /// 夜间批·B1 `wjz no root` A1（2026-12-16）：`channel` 语义全缺省（= 未声明，判据单源
        /// <see cref="SkillRuntimeExtras.IsDefaultChannel"/>；`SkillRuntimeExtras.Channel` 缺省非 null 且
        /// `MovePolicy` 缺省 "locked"）⇒ 直接回 <see cref="Legacy"/> 单例，而不是 new 一个 MovePolicy=Locked 的新实例。
        /// 否则 <see cref="SkillChannelMatrixRules.ResolveMoveGate"/> 的 ReferenceEquals 判据永远不成立，
        /// 缺省 locked 会把 CSV/适配器写对的 lock_move=0 顶掉（W01_A02a 误 root）。
        /// 显式写了任一非缺省矩阵字段（Duration/Min/slow/free/…）仍返回新实例 ⇒ 以矩阵为准的口径不变。
        /// </para>
        /// <para>
        /// A1 口径与语义外溢（2026-12-16 登记）：判据只看「channel 是否语义全缺省」——数据层无法区分「作者显式写
        /// move_policy=locked、其余全缺省」与「没写（缺省对象）」（<see cref="SkillDefChannelV3.MovePolicy"/> 缺省值即
        /// "locked"，且 <see cref="SkillDefChannelV3"/> 在 SkillDefV3 上恒为非 null 缺省实例）。因此用户自定义（手写 JSON /
        /// 分享码 / 适配器产出）若只写 channel.move_policy=locked 而其余矩阵字段全缺省，会被当作「未声明」回落
        /// <see cref="Legacy"/>，移动门按 delivery_params.lock_move 裁决（lock_move=0/缺键 ⇒ <see cref="SkillChannelMovePolicy.Free"/>）。
        /// 用户自定义若真要锁移动，必须同时写 lock_move=1 或任一非缺省矩阵字段（如 min&gt;0）；编辑器主路径不受影响
        /// （移动「锁定/自由」下拉直接写 lock_move=0/1，不写 channel.move_policy）。
        /// </para>
        /// </summary>
        public static SkillChannelMatrix FromV3(SkillDefChannelV3 channel, List<string> warnings = null)
        {
            if (channel == null || SkillRuntimeExtras.IsDefaultChannel(channel)) return Legacy;

            SkillChannelMovePolicy movePolicy = SkillChannelMatrixRules.ParseMovePolicy(
                channel != null ? channel.MovePolicy : "locked", warnings);
            SkillChannelTurnPolicy turnPolicy = SkillChannelMatrixRules.ParseTurnPolicy(
                channel != null ? channel.TurnPolicy : "none", warnings);
            SkillChannelReleaseMode releaseMode = SkillChannelMatrixRules.ParseReleaseMode(
                channel != null ? channel.ReleaseMode : "on_release", warnings);

            float slowMult = movePolicy == SkillChannelMovePolicy.Slow
                ? SkillChannelMatrixRules.ResolveSlowMultiplier(channel != null ? channel.MoveSlowMult : 0f)
                : 1f;

            return new SkillChannelMatrix(
                movePolicy,
                slowMult,
                turnPolicy,
                releaseMode,
                channel != null ? channel.Min : 0f,
                channel != null && channel.ReleaseOnInterrupt);
        }

    }

    /// <summary>引导矩阵的纯规则集合（词表解析 / 倍率归一 / 结算裁决 / 打断裁决 / 转向限幅）。</summary>
    public static class SkillChannelMatrixRules
    {
        /// <summary>`move_slow_mult=0`（未设置）时使用的缺省慢速倍率。</summary>
        public const float DefaultSlowMultiplier = 0.5f;
        /// <summary>慢速倍率下限（再低就不是「慢移」而是「锁死」，语义该用 locked）。</summary>
        public const float MinSlowMultiplier = 0.1f;
        /// <summary>`turn_policy=slow` 的转向限幅（度/秒）：默认转向约 720°/s，限到 120°/s 是可感知的「转身变慢」。</summary>
        public const float SlowTurnDegPerSecond = 120f;

        private const float Epsilon = 1e-4f;

        // ---------------- 词表解析（非法取值回旧行为并记人话，不静默） ----------------

        public static SkillChannelMovePolicy ParseMovePolicy(string wire, List<string> warnings = null)
        {
            switch (Norm(wire))
            {
                case "locked":
                case "":
                    return SkillChannelMovePolicy.Locked;
                case "slow":
                    return SkillChannelMovePolicy.Slow;
                case "free":
                    return SkillChannelMovePolicy.Free;
                default:
                    if (warnings != null) warnings.Add("move_policy「" + wire + "」不认识，按 locked 处理（可用：locked/slow/free）");
                    return SkillChannelMovePolicy.Locked;
            }
        }

        public static SkillChannelTurnPolicy ParseTurnPolicy(string wire, List<string> warnings = null)
        {
            switch (Norm(wire))
            {
                case "none":
                case "":
                    return SkillChannelTurnPolicy.None;
                case "slow":
                    return SkillChannelTurnPolicy.Slow;
                case "free":
                    return SkillChannelTurnPolicy.Free;
                default:
                    if (warnings != null) warnings.Add("turn_policy「" + wire + "」不认识，按 none（不干预）处理（可用：none/slow/free）");
                    return SkillChannelTurnPolicy.None;
            }
        }

        public static SkillChannelReleaseMode ParseReleaseMode(string wire, List<string> warnings = null)
        {
            switch (Norm(wire))
            {
                case "on_release":
                case "":
                    return SkillChannelReleaseMode.OnRelease;
                case "on_complete":
                    return SkillChannelReleaseMode.OnComplete;
                case "either":
                    return SkillChannelReleaseMode.Either;
                default:
                    if (warnings != null) warnings.Add("release_mode「" + wire + "」不认识，按 on_release 处理（可用：on_release/on_complete/either）");
                    return SkillChannelReleaseMode.OnRelease;
            }
        }

        public static bool TryParseInterruptSource(string wire, out SkillChannelInterruptSource source)
        {
            switch (Norm(wire))
            {
                case "hit": source = SkillChannelInterruptSource.Hit; return true;
                case "stagger": source = SkillChannelInterruptSource.Stagger; return true;
                case "move": source = SkillChannelInterruptSource.Move; return true;
                case "cast_other": source = SkillChannelInterruptSource.CastOther; return true;
                case "death": source = SkillChannelInterruptSource.Death; return true;
                case "zone_change": source = SkillChannelInterruptSource.ZoneChange; return true;
                default: source = SkillChannelInterruptSource.Hit; return false;
            }
        }

        public static string ToWire(SkillChannelInterruptSource source)
        {
            switch (source)
            {
                case SkillChannelInterruptSource.Stagger: return "stagger";
                case SkillChannelInterruptSource.Move: return "move";
                case SkillChannelInterruptSource.CastOther: return "cast_other";
                case SkillChannelInterruptSource.Death: return "death";
                case SkillChannelInterruptSource.ZoneChange: return "zone_change";
                case SkillChannelInterruptSource.Hit:
                default: return "hit";
            }
        }

        // ---------------- 倍率归一 ----------------

        /// <summary>慢移倍率归一：0 = 未设置 ⇒ <see cref="DefaultSlowMultiplier"/>；结果夹到 [0.1, 1]。</summary>
        public static float ResolveSlowMultiplier(float configured)
        {
            float m = configured > 0f ? configured : DefaultSlowMultiplier;
            if (m < MinSlowMultiplier) m = MinSlowMultiplier;
            if (m > 1f) m = 1f;
            return m;
        }

        /// <summary>
        /// 转速限幅（`turn_policy=slow` 的消费端纯函数）：给定上一帧偏航角与这一帧引擎算出的偏航角，
        /// 返回夹到「本帧最多转 degPerSecond×dt」之后的角度（-180..180）。dt ≤ 0 时原样返回当前角。
        /// </summary>
        public static float ClampYaw(float prevYaw, float curYaw, float dtSeconds, float degPerSecond)
        {
            if (dtSeconds <= 0f || degPerSecond <= 0f) return curYaw;
            float maxDelta = degPerSecond * dtSeconds;
            float delta = NormalizeDelta(curYaw - prevYaw);
            if (delta > maxDelta) delta = maxDelta;
            else if (delta < -maxDelta) delta = -maxDelta;
            return NormalizeAngle(prevYaw + delta);
        }

        /// <summary>把角度差归一到 (-180, 180]。</summary>
        public static float NormalizeDelta(float delta)
        {
            while (delta > 180f) delta -= 360f;
            while (delta <= -180f) delta += 360f;
            return delta;
        }

        /// <summary>把角度归一到 (-180, 180]。</summary>
        public static float NormalizeAngle(float angle)
        {
            return NormalizeDelta(angle);
        }

        // ---------------- 结算裁决 ----------------

        /// <summary>
        /// 松手/到期时的终段发放裁决。口径（与 docs/参数契约.md「引导矩阵」一节同源）：
        ///   ① `channel.min` 是**最短有效时间**，对所有 release_mode 一律生效：松手时 elapsed &lt; min ⇒ 终段作废（引导结束）；
        ///   ② `on_release`（缺省 = 旧行为）/ `either`：松手或到期，先到者结算终段；
        ///   ③ `on_complete`：松手**不结束**引导（`Reason=None && !EmitFinal` = 继续撑到到期），到期才结算终段。
        /// </summary>
        public static SkillChannelSettle ResolveSettle(
            SkillChannelReleaseMode mode,
            float minSeconds,
            float elapsed,
            bool releasedEarly,
            bool expired)
        {
            if (expired && !releasedEarly)
            {
                // 到期：一律发终段（撑满 = 完成）
                return new SkillChannelSettle(true, SkillChannelSettleReason.Expired, 0f);
            }
            if (!releasedEarly)
            {
                return new SkillChannelSettle(false, SkillChannelSettleReason.None, 0f);
            }
            if (elapsed + Epsilon < minSeconds)
            {
                return new SkillChannelSettle(false, SkillChannelSettleReason.ReleasedTooShort, 0f);
            }
            switch (mode)
            {
                case SkillChannelReleaseMode.OnComplete:
                    // 松手不结束：继续引导（消费端据 Reason=None && !EmitFinal 判定「不理这次松手」）
                    return new SkillChannelSettle(false, SkillChannelSettleReason.None, 0f);
                case SkillChannelReleaseMode.OnRelease:
                case SkillChannelReleaseMode.Either:
                default:
                    return new SkillChannelSettle(true, SkillChannelSettleReason.Released, 0f);
            }
        }

        // ---------------- 打断裁决 ----------------

        /// <summary>
        /// 打断源命中时的裁决：矩阵未声明该源 ⇒ 不打断（旧行为）；
        /// 声明了 <c>interrupt=false</c> ⇒ 不打断；声明了 interrupt=true ⇒ 打断，
        /// 退费 = 已消耗魂力 × refund_ratio（夹 0..1），是否仍释放 = 矩阵格 still_release 或技能级 release_on_interrupt。
        /// </summary>
        public static SkillChannelSettle ResolveInterrupt(
            SkillChannelMatrix matrix,
            SkillChannelInterruptSource source,
            float spentSpirit)
        {
            // legacy 退役批·R2 删 interrupt_matrix 机制后恒「不打断」（= 空矩阵缺省行为，逐位等价）。
            return new SkillChannelSettle(false, SkillChannelSettleReason.None, 0f);
        }

        /// <summary>
        /// 该打断源在当前矩阵下是否真的会打断（运行时轮询每帧调用，避免每个源都构造裁决对象）。
        /// </summary>
        public static bool InterruptsOn(SkillChannelMatrix matrix, SkillChannelInterruptSource source)
        {
            // legacy 退役批·R2 删 interrupt_matrix 机制后恒不打断（空矩阵缺省行为）。
            return false;
        }

        // ---------------- 移动门单源（lock_move 参数 × 矩阵 move_policy） ----------------

        /// <summary>
        /// 移动门的**单一真源**：旧的 `delivery_params.lock_move` 与新的 `channel.move_policy` 合成一个策略。
        /// 口径（消歧义，防两把旋钮打架）：
        ///   ① 矩阵为旧行为（extras 缺失）⇒ 只看 `lock_move`：1 = 锁死，0 = 自由（= 历史行为）；
        ///   ② 矩阵显式声明了 slow / free ⇒ 以矩阵为准（`lock_move` 不再单独生效，lint 会提示两键冲突）；
        ///   ③ 矩阵为 locked ⇒ 锁死（与 lock_move=1 同口径）。
        /// </summary>
        public static SkillChannelMovePolicy ResolveMoveGate(bool lockMoveParam, SkillChannelMatrix matrix)
        {
            // 判据是「有没有 V3 channel 声明」而不是「值是否等于缺省」：FromV3 显式声明过就返回新实例，
            // 未声明（extras 缺失 / channel 为空）才返回 Legacy 单例 —— 这样显式 locked 不会被 lock_move=0 顶掉。
            if (matrix == null || ReferenceEquals(matrix, SkillChannelMatrix.Legacy))
            {
                return lockMoveParam ? SkillChannelMovePolicy.Locked : SkillChannelMovePolicy.Free;
            }
            return matrix.MovePolicy;
        }

        /// <summary>移动门是否需要占用「锁移动」通道（只有 Locked 档才占用；Slow 走减速门，Free 不干预）。</summary>
        public static bool NeedsRootChannel(SkillChannelMovePolicy policy)
        {
            return policy == SkillChannelMovePolicy.Locked;
        }

        /// <summary>给定策略下的实际移动倍率（Locked = 0，Slow = 归一后的慢速档，Free = 1）。</summary>
        public static float MoveMultiplier(SkillChannelMovePolicy policy, float slowMultiplier)
        {
            switch (policy)
            {
                case SkillChannelMovePolicy.Locked: return 0f;
                case SkillChannelMovePolicy.Slow: return ResolveSlowMultiplier(slowMultiplier);
                case SkillChannelMovePolicy.Free:
                default: return 1f;
            }
        }

        // ---------------- 曲线（效果块级 scaleByChannel / 技能级 drain） ----------------

        /// <summary>
        /// 效果块级 `scaleByChannel` 倍数：按第 <paramref name="payloadIndex"/> 个效果块自己的曲线求值；
        /// 未配置（extras 缺失 / 曲线缺省）⇒ 1（旧行为，调用方乘上去零变化）。
        /// </summary>
        public static float PayloadScale(SkillRuntimeExtras extras, int payloadIndex, float channelSeconds)
        {
            if (extras == null || payloadIndex < 0 || channelSeconds <= 0f) return 1f;
            SkillDefCurveV3 curve = extras.PayloadCurveAt(payloadIndex);
            if (curve == null) return 1f;
            return SkillChannelCurveRules.Evaluate(curve, channelSeconds);
        }

        // ---------------- 小工具 ----------------

        private static string Norm(string s)
        {
            return s == null ? "" : s.Trim().ToLowerInvariant();
        }
    }
}
