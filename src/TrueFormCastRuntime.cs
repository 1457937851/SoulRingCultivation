using System;
using UnityEngine;

namespace DouluoDalu
{
    // m15「真身演出协调」轻量版片 2：施法演出的**单点**运行时（施法触发 trigger + 锁窗时间戳）。
    //
    // 为什么要有这个类（而不是把逻辑摊在 TrueBodyInput / 驱动里）：
    //   ① 施法链有两个成功点（左/右键 CastMonsterAttack、机制位 CastMonsterMechanic），落地动作必须是**同一份**
    //      （照 BossRoarRuntime / DdBossMeleeSfx 的单点范式：Core 给判据，宿主只负责调用）；
    //   ② 锁窗要跨两处消费（地面 SetControls 锁、飞行 InputBlockedByUi 让权），必须有一个**玩家侧时钟**
    //      做唯一真源，且这个时钟不依赖克隆体存活（克隆被销毁也要能到点自解）。
    //
    // 锁窗口径（尘裁决 Q2=B，2026-12-04）：
    //   · 施法成功（技能真的发生了）→ 先按分档固定值起一个**乐观锁**（立刻生效，绝不留「打完 trigger 还能滑一步」
    //     的空档），同时向驱动登记「下一帧读动画长度」；
    //   · 驱动下一帧把读到的 state.length 回传 → 锁截止 = 施法时刻 + 钳制后的长度（ResolveLockSeconds：
    //     坏读数回落分档值、上限 1.5s、下限 0.05s），并同时给出**锁窗质量**（runtime / clamped / fallback）；
    //   · 未登记 / 无对应 trigger / 该玩家没有克隆体 → 一切不动（零锁、零日志 = 今天的行为，回落现有轮换）。
    //
    // 轮换抑制窗（三审中低-3/中低-4）：以前宿主把「MaxLockSeconds」直接当抑制窗长（固定 1.5s），
    //   短动画施法后仍压着 1.5s，留出「1.5s 内放空行键完全无动作」的死区。现在抑制截止跟随**本次锁窗**：
    //   长度 = TrueFormCastAnimRules.ResolveRotationSuppressSeconds(锁窗秒数)（= min(Core 单列的
    //   RotationSuppressSeconds, 锁窗秒数)），锁结束即可重新轮换。宿主不再自己乘/写任何秒数。
    //
    // 三重防卡死（红线）：
    //   ① 时间戳自净：IsLocking 判的是 Time.time < 截止，就算所有清理路径都失效，最多锁满 1.5s 自然解除；
    //   ② 显式清点：TrueBodyInput.Reset() 里调本类 Reset（真身收尾 SkillSystem.EndTrueBody / 退世界
    //      DouluoDalu 两条既有路径都经过它）；
    //   ③ 死亡/切魂汇 EndTrueBody：死亡与切魂都走 EndTrueBody → TrueBodyInput.Reset → 本类 Reset（同一条清点）。
    //   本类不持有克隆体引用、不写任何 Unity 物理字段，克隆体被销毁不影响到期解除。
    //
    // 联机口径（红线）：Play 只打**本地施法者自己**的克隆体（DdTrueFormAnimDriver.TriggerForSource 按引用过滤），
    //   零新 RPC —— 远端玩家看不到这个动作，这是全仓既有口径（BossRoarRuntime 头注释 / DdSkillCastVisual 空实现）。
    public static class TrueFormCastRuntime
    {
        private static Player s_caster;
        private static float s_castStartedAt;
        private static float s_lockUntil;
        private static float s_lockSeconds;
        private static float s_rotationUntil;

        // 「下一帧读长度」的待办标记：由驱动在读完时回传（OnAnimLengthMeasured）
        private static bool s_pendingMeasure;
        private static float s_pendingFallbackSeconds;

        // 探针痕迹（dd_trueanim 摘要）——全部有运行时消费点，不许再留零引用属性（三审 G2/低-6）
        private static string s_lastTrigger = "";
        private static float s_lastMeasuredLength;
        private static int s_lastQuality = TrueFormCastAnimRules.LockQualityFallback;
        // B4（K5 防护① M-3）：测量那一帧的克隆体 Animator.speed（G-04 端内需记录 speed≤0.05 判废证据）。
        private static bool s_hasMeasuredSpeed;
        private static float s_lastMeasuredSpeed;

        /// <summary>最近一次施法实际打出的 trigger 名（无施法 = 空串；摘要 castanim= 的唯一真源）。</summary>
        public static string LastTriggerText()
        {
            return s_lastTrigger.Length > 0 ? s_lastTrigger : "none";
        }

        /// <summary>最近一次施法读到的动画长度原始读数（0 = 还没读到/读不到；摘要 castlen= 的唯一真源）。</summary>
        public static string LastMeasuredLengthText()
        {
            if (s_lastMeasuredLength <= 0f) return "none";
            return s_lastMeasuredLength.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
        }

        /// <summary>最近一次锁窗的质量名（runtime / clamped / fallback；摘要 castsrc= 的唯一真源）。</summary>
        public static string LastCastSourceName()
        {
            return TrueFormCastAnimRules.LockQualityName(s_lastQuality);
        }

        /// <summary>
        /// B4（K5 防护① M-3）：最近一次测量帧读到的克隆体 Animator.speed（摘要 castspeed= 的唯一真源；
        /// 还没测到 = "none"）。G-04 端内靠它与 castsrc=fallback 配对，记录「至少一次 speed≤0.05 判废」。
        /// </summary>
        public static string LastMeasuredSpeedText()
        {
            if (!s_hasMeasuredSpeed) return "none";
            return s_lastMeasuredSpeed.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// 施法演出单点入口（两个成功点各调一次；失败分支不调 = 技能没发生就不播不动画）。
        /// 依次试 Core 给的候选 trigger，命中即停；全不命中→什么都不做（回落驱动现有轮换）。
        /// </summary>
        public static void Play(Player player, string soulId, string key, float fallbackSeconds)
        {
            if (player == null) return;
            string[] triggers = TrueFormCastAnimRules.TriggersFor(soulId, key);
            if (triggers.Length == 0) return;
            for (int i = 0; i < triggers.Length; i++)
            {
                if (DdTrueFormAnimDriver.TriggerForSource(player, triggers[i]))
                {
                    BeginLock(player, triggers[i], fallbackSeconds);
                    return;
                }
            }
        }

        /// <summary>
        /// B4/K5/T-05：模板招（兽真身左键轮播）的**开锁入口**——动作 trigger 已由
        /// <c>BeastAttackRuntime.TryExecute</c> 打过，这里**直调私有 BeginLock 开一次锁窗、不重打 trigger**
        /// （不能直接调 <see cref="Play"/>：Play 会再调 TriggerForSource 打同一个 trigger = 双打）。
        /// 乐观锁（BeginLock）先按兜底值立刻生效（禁「trigger 打了下一帧才锁」的空档）；
        /// 兜底值单源取 <see cref="MonsterAttackTimingRules.FallbackAttackLengthSeconds"/>（1.0s），
        /// 下一帧测量回传（OnAnimLengthMeasured）再按实测长度收紧/判废。
        /// </summary>
        public static void LockAfterTriggerFired(Player player, string trigger)
        {
            if (player == null) return;
            BeginLock(player, trigger, MonsterAttackTimingRules.FallbackAttackLengthSeconds);
        }

        /// <summary>
        /// 驱动回传「打完 trigger 的下一帧读到的动画长度」（唯一消费点，见
        /// DdTrueFormAnimDriver.UpdateCastLockMeasurement）。只接受当前锁窗施法者的回传（引用判等），
        /// 其它玩家/失效施法的回传直接忽略。
        /// B4（K5 防护①）：<paramref name="animatorSpeed"/> = 测量那一帧的 clone Animator.speed；
        /// 速度有效性门与坏值门判据全在 Core（<see cref="TrueFormCastAnimRules.ResolveLockSeconds(float,float,float,out int)"/>），
        /// 本类**不做二次改写**（宿主禁自判）。
        /// </summary>
        public static void OnAnimLengthMeasured(Player source, float measuredSeconds, float animatorSpeed)
        {
            if (!s_pendingMeasure) return;
            if (!ReferenceEquals(source, s_caster)) return;
            s_pendingMeasure = false;
            s_lastMeasuredLength = measuredSeconds;
            s_hasMeasuredSpeed = true;
            s_lastMeasuredSpeed = animatorSpeed;

            int quality;
            float seconds = TrueFormCastAnimRules.ResolveLockSeconds(measuredSeconds, s_pendingFallbackSeconds, animatorSpeed, out quality);
            s_lastQuality = quality;
            s_lockSeconds = seconds;
            // 锁截止从**施法时刻**起算（不是从测量时刻），否则动画长度会被「读长度那 1 帧」白送出去。
            s_lockUntil = s_castStartedAt + seconds;
            // 轮换抑制窗跟随本次锁窗（派生自 Core 单列常量，宿主不写秒数）
            s_rotationUntil = s_castStartedAt + TrueFormCastAnimRules.ResolveRotationSuppressSeconds(seconds);
        }

        /// <summary>
        /// 该玩家此刻是否在施法锁窗内。**唯一判据**：引用判等 + 时间戳未到（时间戳自净 = 防卡死第一重）。
        /// </summary>
        public static bool IsLocking(Player player)
        {
            if (player == null) return false;
            if (!ReferenceEquals(player, s_caster)) return false;
            return Time.time < s_lockUntil;
        }

        /// <summary>
        /// 该玩家的**轮换抑制窗**是否还开着（显式施法 trigger 打出后，驱动不得再打轮换 trigger）。
        /// 判据单源在本类：驱动只管问，不自己算截止（三审中低-3：消「固定 1.5s 死区」）。
        /// </summary>
        public static bool SuppressesRotation(Player player)
        {
            if (player == null) return false;
            if (!ReferenceEquals(player, s_caster)) return false;
            return Time.time < s_rotationUntil;
        }

        /// <summary>锁窗剩余秒数（0 = 未锁；探针/验收用）。</summary>
        public static float RemainingSeconds(Player player)
        {
            if (!IsLocking(player)) return 0f;
            return Mathf.Max(0f, s_lockUntil - Time.time);
        }

        /// <summary>探针文本：剩余锁窗秒数（无锁 = "0.00"）。</summary>
        public static string RemainingSecondsText(Player player)
        {
            return RemainingSeconds(player).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// B4（K5 防护③ 安全阀）强制解锁：立刻结束当前锁窗与轮换抑制窗，并作废待测量回传
        /// （<b>必须清 s_pendingMeasure</b>：否则下一帧回传会把锁窗重新拉长 = 强制解锁失效）。
        /// 保留探针痕（castanim/castlen/castspeed/castsrc）供排查；死亡/退真身走 <see cref="Reset"/> 全清。
        /// 由 TrueBodyInput 六安全阀调用（硬直/传送/过场/真身到期/死亡）与 BeastAttackRuntime 到期丢弃分支。
        /// </summary>
        public static void ForceRelease()
        {
            s_caster = null;
            s_lockUntil = 0f;
            s_lockSeconds = 0f;
            s_rotationUntil = 0f;
            s_pendingMeasure = false;
            s_pendingFallbackSeconds = 0f;
        }

        /// <summary>
        /// 清点（真身收尾 / 切魂 / 退世界 / 重生统一清）：清施法者引用、锁窗与轮换抑制截止，防跨档残留。
        /// 由 TrueBodyInput.Reset() 调用（幂等，可重复调）。
        /// </summary>
        public static void Reset()
        {
            s_caster = null;
            s_castStartedAt = 0f;
            s_lockUntil = 0f;
            s_lockSeconds = 0f;
            s_rotationUntil = 0f;
            s_pendingMeasure = false;
            s_pendingFallbackSeconds = 0f;
            s_lastTrigger = "";
            s_lastMeasuredLength = 0f;
            s_hasMeasuredSpeed = false;
            s_lastMeasuredSpeed = 0f;
            s_lastQuality = TrueFormCastAnimRules.LockQualityFallback;
        }

        private static void BeginLock(Player player, string trigger, float fallbackSeconds)
        {
            s_caster = player;
            s_castStartedAt = Time.time;
            // 乐观锁：先按分档固定值立刻生效（不许出现「trigger 打了但下一帧才锁」的空档）
            s_lockSeconds = TrueFormCastAnimRules.SanitizeFallback(fallbackSeconds);
            s_lockUntil = s_castStartedAt + s_lockSeconds;
            s_rotationUntil = s_castStartedAt + TrueFormCastAnimRules.ResolveRotationSuppressSeconds(s_lockSeconds);
            s_pendingMeasure = true;
            s_pendingFallbackSeconds = fallbackSeconds;
            s_lastTrigger = trigger ?? "";
            s_lastMeasuredLength = 0f;
            s_hasMeasuredSpeed = false;
            s_lastMeasuredSpeed = 0f;
            s_lastQuality = TrueFormCastAnimRules.LockQualityFallback; // 还没读到长度 ⇒ 先说回落，读到再改判
        }
    }
}
