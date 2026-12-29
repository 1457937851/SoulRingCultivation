using System;

namespace DouluoDalu
{
    /// <summary>
    /// 敌方减益跨端同步（联机同步修复批 · G-4 attack_slow / G-5 slow / G-1 stun）的**键名单源与纯函数单源**。
    /// <para>
    /// 为什么要有这个类：owner 写进怪物 ZDO 的减益数值键（5 个）必须由「写点（CoopSyncManager）」「读点（DdBuffs /
    /// DdEnemyTaunt）」「测试」共用同一份字面量——各处各写一份字符串，改名时就会静默失配（键读完不到但没人报错）。
    /// ⇒ 字面量只在本文件出现，src 其它文件一律引用常量（`EnemyDebuffSyncRules.*Key`）。
    /// </para>
    /// <para>
    /// 键名口径（owner 写、任意端读、随怪物 ZDO 存档，与既有 `dd_debuff_vuln/_break/_root` 同款）：
    /// ① G-4 attack_slow：<see cref="AttackSlowPctKey"/> / <see cref="AttackSlowUntilKey"/>；
    /// ② G-5 slow：<see cref="SlowPctKey"/> / <see cref="SlowUntilKey"/>；
    /// ③ G-1 stun：只有 <see cref="StunUntilKey"/> 单键（眩晕是二元态，没有「幅度」可存 ⇒ 不写没人读的 value 键）。
    /// </para>
    /// <para>
    /// 纯函数口径（读点合并）：本端组件/SE 值 <c>local</c> 与 ZDO 值取大（<see cref="ReadActivePct"/>），
    /// 到期判断 fail-closed（<see cref="IsActive"/>：非有限 until / now 一律「不生效」）。
    /// 纯数据 + 零 Unity 依赖 ⇒ 进 xUnit。
    /// </para>
    /// </summary>
    public static class EnemyDebuffSyncRules
    {
        /// <summary>G-5 slow 的减速幅度键（%，钳 0..95；写的是 SE 实际生效值 `DecodeSlowPct(EncodeSlowLevel(pct))`）。</summary>
        public const string SlowPctKey = "dd_debuff_slow";
        /// <summary>G-5 slow 的到期时刻键（<c>SoulRing.NetNow()</c> 网络时钟）。</summary>
        public const string SlowUntilKey = "dd_debuff_slow_until";

        /// <summary>G-4 attack_slow 的攻速降低幅度键（%，钳 0..95）。</summary>
        public const string AttackSlowPctKey = "dd_debuff_atslow";
        /// <summary>G-4 attack_slow 的到期时刻键（<c>SoulRing.NetNow()</c> 网络时钟）。</summary>
        public const string AttackSlowUntilKey = "dd_debuff_atslow_until";

        /// <summary>G-1 stun 的到期时刻键（单键：眩晕二元态，无幅度键）。</summary>
        public const string StunUntilKey = "dd_debuff_stun_until";

        /// <summary>减速幅度上限（%）：与 <see cref="CombatPipeline.EncodeSlowLevel"/> 的 95 上限、
        /// <c>DdAttackSlow.Apply</c> 的 <c>Mathf.Clamp(slowPct, 0f, 95f)</c> 同域。</summary>
        public const float MaxDebuffSlowPct = 95f;

        /// <summary>有限且非 NaN/±Inf ⇒ true（转调 <see cref="FiniteGuardRules.IsFinite"/>，不另写一份）。</summary>
        public static bool IsFinite(float v)
        {
            return FiniteGuardRules.IsFinite(v);
        }

        /// <summary>减益幅度钳制：非有限 / ≤0 ⇒ 0；&gt;95 ⇒ 95；其余原样（不取整，编码取整归 <see cref="CombatPipeline"/>）。</summary>
        public static float ClampSlowPct(float pct)
        {
            if (!IsFinite(pct) || pct <= 0f) return 0f;
            return pct > MaxDebuffSlowPct ? MaxDebuffSlowPct : pct;
        }

        /// <summary>
        /// 减益幅度读取（读点合并单源）：本端值（组件 / SE）**优先**，ZDO 值在「还活着且更大」时兜底取大。
        /// <para>
        /// 语义：<paramref name="localPct"/> 非有限 ⇒ 视作 0（不放大也不负值）；ZDO 的幅度/到期任一非有限、
        /// 已过期（<c>now &gt;= zdoUntil</c>）或幅度 ≤0 ⇒ 不看 ZDO，直接返回本端值。
        /// </para>
        /// </summary>
        public static float ReadActivePct(float localPct, float zdoPct, float zdoUntil, float now)
        {
            float local = IsFinite(localPct) ? Math.Max(0f, localPct) : 0f;
            if (!IsFinite(zdoUntil) || !IsFinite(zdoPct) || !IsFinite(now)) return local;
            if (now < zdoUntil && zdoPct > 0f && zdoPct > local) local = zdoPct;
            return local;
        }

        /// <summary>
        /// ZDO 写点的「幅度取强 + 到期取晚」合并（**转调** <see cref="CombatPipeline.MergeDebuffPctAndExpiry"/>，禁第二份合并语义）：
        /// 入参先做有限性收敛（prev 非有限 ⇒ 0；incoming 幅度走 <see cref="ClampSlowPct"/>；seconds / now 非有限 ⇒ 0）。
        /// </summary>
        public static float MergePctAndUntil(
            float prevPct,
            float prevUntil,
            float incomingPct,
            float incomingSeconds,
            float now,
            out float nextUntil)
        {
            float basePrevPct = IsFinite(prevPct) ? prevPct : 0f;
            float basePrevUntil = IsFinite(prevUntil) ? prevUntil : 0f;
            float baseIncomingSec = IsFinite(incomingSeconds) ? incomingSeconds : 0f;
            float baseNow = IsFinite(now) ? now : 0f;
            return CombatPipeline.MergeDebuffPctAndExpiry(
                basePrevPct, basePrevUntil, ClampSlowPct(incomingPct), baseIncomingSec, baseNow, out nextUntil);
        }

        /// <summary>
        /// 到期时刻取晚（G-1 stun 单键写点用）：<paramref name="seconds"/> 非有限或 ≤0 ⇒ 原样返回旧 until
        /// （已非有限 ⇒ 0）；否则返回 <c>max(旧 until, now + seconds)</c>。
        /// </summary>
        public static float MergeUntil(float prevUntil, float seconds, float now)
        {
            if (!IsFinite(seconds) || seconds <= 0f) return IsFinite(prevUntil) ? prevUntil : 0f;
            float baseUntil = IsFinite(prevUntil) ? prevUntil : 0f;
            float baseNow = IsFinite(now) ? now : 0f;
            float candidate = baseNow + seconds;
            return candidate > baseUntil ? candidate : baseUntil;
        }

        /// <summary>到期判定（fail-closed）：<paramref name="until"/> 与 <paramref name="now"/> 都有限且 <c>now &lt; until</c> 才 true。</summary>
        public static bool IsActive(float until, float now)
        {
            return IsFinite(until) && IsFinite(now) && now < until;
        }
    }
}
