using System;

namespace DouluoDalu
{
    // ============================================================================================
    // 批 3 · S3 · P1-4：束缚/定身（`apply_debuff:stat=root`）的纯规则层。
    //
    // 值语义定档（B3③）：
    //   · value ≥ 100 ⇒ 清零组件 `DdEnemyRoot`（存 100；owner 端每帧零 m_moveDir + StopMoving）；
    //   · 0 &lt; value &lt; 100 ⇒ **不进组件**，退化为 `ApplySlow` 同通道（等价 -value% 移速）；
    //   · value ≤ 0 / 脏 ⇒ None（不施加）。
    // 取强由「清零组件压过任何速度修饰」与 SE_DdSlow 既有合并语义共同承接——**禁第三份合并规则**
    // （R1 承诺的 DebuffStackRules 新文件已删）。
    // ============================================================================================

    /// <summary>root 幅度的落点裁决（<see cref="SkillRootRules.RouteOf"/> 唯一返回形态）。</summary>
    public enum RootRoute
    {
        /// <summary>不施加（幅度 ≤ 0 / 脏）。</summary>
        None = 0,
        /// <summary>退化为 ApplySlow 同通道（0 &lt; value &lt; 100）。</summary>
        Slow = 1,
        /// <summary>清零组件（value ≥ 100）。</summary>
        Component = 2
    }

    /// <summary>束缚/定身纯规则（Core 零 Unity；宿主/测试共用，禁第二份「≥100 走组件」判定）。</summary>
    public static class SkillRootRules
    {
        /// <summary>满值幅度（%）：value ≥ 本值 ⇒ 清零组件（移速归零）；这是本词的唯一「真定身」语义。</summary>
        public const float FullRootPct = 100f;

        /// <summary>幅度钳制：NaN/±Inf ⇒ 0（不施加）；&gt; <see cref="FullRootPct"/> ⇒ 钳到 100；其余原样。</summary>
        public static float ClampPct(float pct)
        {
            if (float.IsNaN(pct) || float.IsInfinity(pct)) return 0f;
            if (pct <= 0f) return 0f;
            return pct >= FullRootPct ? FullRootPct : pct;
        }

        /// <summary>
        /// 幅度 → 落点（B3③ 唯一裁决）：≥100 ⇒ <see cref="RootRoute.Component"/>；
        /// (0,100) ⇒ <see cref="RootRoute.Slow"/>；≤0/脏 ⇒ <see cref="RootRoute.None"/>。
        /// </summary>
        public static RootRoute RouteOf(float pct)
        {
            float clamped = ClampPct(pct);
            if (clamped <= 0f) return RootRoute.None;
            return clamped >= FullRootPct ? RootRoute.Component : RootRoute.Slow;
        }

        /// <summary>
        /// 施加门序（B3⑤ 的纯函数镜像：<see cref="DdEnemyDebuffs.ApplyRoot"/> 的门序以源码锁钉住，
        /// Core 只锁三情形真值表）：player / tamed / dead 任一 ⇒ 跳过（沿用 ApplyStun 早退口径）。
        /// </summary>
        public static bool ShouldSkip(bool isPlayer, bool isTamed, bool isDead)
        {
            return isPlayer || isTamed || isDead;
        }

        /// <summary>
        /// ZDO 对合并（取强 + 续时）：幅度取大（100 的满值永远压过任何旧值），到期取晚。
        /// 写点单源在 CoopSyncManager.WriteRootZdo；读点单源在 DdEnemyDebuffs.RootOf。
        /// </summary>
        public static float MergePct(float prevPct, float prevUntil, float pct, float seconds, float now, out float nextUntil)
        {
            float clamped = ClampPct(pct);
            if (clamped <= 0f || float.IsNaN(seconds) || seconds <= 0f)
            {
                nextUntil = prevUntil;
                return prevPct;
            }
            float until = now + seconds;
            nextUntil = until > prevUntil ? until : prevUntil;
            return clamped > prevPct ? clamped : prevPct;
        }
    }
}
