using System;

namespace DouluoDalu
{
    // ============================================================================================
    // Boss 真身重做 B14 加固 · 模板招结算异常重试上限（**唯一真源**，纯 Core 零 UnityEngine /
    // 零 BepInEx / 零 Harmony / 零 try-catch）
    //
    // 规格真源：`.scratch/mp-boss-truebody/adjudication-ba10-b14.md` §2.2/§2.5（风暴放大器登记项）
    //           ＋`decision-supplement-n1n2.md`「B14 修法拍板」（2026-12-19 尘：风暴硬化＝加刷屏上限防再卡）。
    //
    // 病灶（B14 放大器，与修 A 的异常源解耦）：
    //   `BeastAttackRuntime.Tick` 的结算循环是 `Fire(player, i); NextSegment++;` —— Fire 抛任何异常 ⇒
    //   自增被跳过 ⇒ 该段永远「到点未结算」⇒ 下一帧再 Fire ⇒ 每帧一次逐帧风暴（B14 实测 4189 条 error）
    //   直到真身结束。多发补发队列（`AdvanceBursts`：`InvokeFireProjectileBurst` 后才 `NextBurstIndex++`）
    //   结构相同，同样会被任何异常放大成逐帧重试。
    //
    // 硬化口径（**不吞异常**）：
    //   · 宿主在调用 Fire / InvokeFireProjectileBurst **之前**把连续异常计数 +1（`OnAttemptStarted`），
    //     调用**正常返回后**归零（`OnAttemptSucceeded`）；
    //   · 异常仍然原样上抛（外层 DouluoDalu.Update 的日志照常打印，异常可见可判）—— 本规则不做任何
    //     try/catch，也不改变异常传播链；
    //   · 下一帧进循环前先问 `ShouldRetry(计数)`：连续异常达到 `MaxConsecutiveFailures` ⇒ 停手该招
    //     （宿主 Clear 并 WarnOnce，停止重试；不再每帧抛异常/刷屏）。
    //   ⇒ 任一坏段最坏只尝试上限次（3 次），绝不会无界逐帧重试。
    //
    // 取值理由：3 = 允许「偶发一次异常后下一帧成功」的瞬时抖动（第 2 次仍会重试），又不至于让坏招
    //   刷出上百条日志；三次连续失败已基本可断定为确定性坏招，停手并留一条明确告警。
    // ============================================================================================

    /// <summary>
    /// 模板招结算/补发异常重试上限的纯判据（宿主唯一调用点：<c>BeastAttackRuntime.Tick</c> /
    /// <c>AdvanceBursts</c>；宿主禁自写字面量上限）。
    /// </summary>
    public static class MonsterAttackRetryRules
    {
        /// <summary>同一段（或同一发补发）允许的连续失败尝试次数上限；达到即停手该招。</summary>
        public const int MaxConsecutiveFailures = 3;

        /// <summary>
        /// 还该不该再试：连续失败计数 &lt; 上限 ⇒ 重试；达到/超过上限 ⇒ 停手（宿主负责丢弃与告警）。
        /// <para>负数按 0 处理（防御；正常调用点不会传负）。</para>
        /// </summary>
        public static bool ShouldRetry(int consecutiveFailures)
        {
            if (consecutiveFailures < 0) return true;
            return consecutiveFailures < MaxConsecutiveFailures;
        }

        /// <summary>
        /// 一次尝试开始（在真正调原版判定**之前**调）：连续失败计数 +1，封顶在
        /// <see cref="MaxConsecutiveFailures"/>（不外溢/不无限涨）。若调用抛异常 ⇒ 归零行被跳过 ⇒
        /// 计数留存给下一帧的 <see cref="ShouldRetry"/> 判停手。
        /// </summary>
        public static int OnAttemptStarted(int consecutiveFailures)
        {
            if (consecutiveFailures < 0) return 1;
            if (consecutiveFailures >= MaxConsecutiveFailures) return MaxConsecutiveFailures;
            return consecutiveFailures + 1;
        }

        /// <summary>一次尝试正常返回（原版判定成功完成）：连续失败计数归零。</summary>
        public static int OnAttemptSucceeded()
        {
            return 0;
        }
    }
}
