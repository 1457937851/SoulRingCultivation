using System.Globalization;

namespace DouluoDalu
{
    // ============================================================================================
    // 兽武魂真身重做 B5 · 多发投射物排程（**唯一真源**，纯 Core 零 UnityEngine / 零 BepInEx / 零 try-catch）
    //
    // 规格真源：`.scratch/mp-a13-keys/spec-truebody-rework-v2.md` §2.8（口径卡 K10 产卵已由 B1 先剔）
    //
    // 缺陷（端内确证 `.scratch/mp-a13-keys/ingame-projectile-bursts.md`）：
    //   原版 `Attack.OnAttackTrigger` → `ProjectileAttackTriggered`（Attack.cs:775-793）——
    //     · `m_projectileBursts == 1` ⇒ 当场 `FireProjectileBurst()`（:784-786）；
    //     · `m_projectileBursts != 1` ⇒ 只置 `m_projectileAttackStarted = true`（:790），逐发由
    //       `UpdateProjectile(dt)`（:798-810）在 `Attack.Update` 里推进。
    //   真身模板招走 `StartWithoutAnimation`（:456-467）直调 `OnAttackTrigger`，克隆体**从不进 Update**
    //   ⇒ 多发票（bursts != 1）一发都不发（**不是**「只发第一发」）。
    //
    // B5 口径（**不改原版 Attack**）：宿主在 `BeastAttackRuntime.Fire` 里按本表排程——
    //   第 0 发当场发（调原版 `FireProjectileBurst`，即原版 `UpdateProjectile` 的逐发入口），
    //   其余 `TotalBursts - 1` 发按 `m_burstInterval` 在宿主 `Tick` 里逐发补调同一个入口。
    //   四类输入必须分清（真值表见 tests/TrueBodyReworkB5MultiBurstTests.cs）：
    //     ① 非投射物（近战/范围/None/TriggerProjectile）⇒ **从不读 bursts**
    //        （反例：B20#2 震地 `gjall_attack_shake` `m_projectileBursts=4`，它是 Area，绝不许被排成多发）；
    //     ② 投射物 bursts == 1 ⇒ 原版当场发，保持既有单发路径不动（B08/B17 投石等禁回归）；
    //     ③ 投射物 bursts >= 2 ⇒ MultiBurst，按间隔补发
    //        （B05#0 3 发/0.3s、B20#0 2 发/0.7s、B23#0 3 发/0.2s —— 三条被救回的元素招）；
    //     ④ 投射物 bursts <= 0 ⇒ 原版 `burstsFired < bursts` 恒假 ⇒ 一发不发；**不凭空造弹**（保持 0 发）。
    //   异常间隔（NaN / ±Infinity / 负数）按 0 处理（宿主每帧至多补一发，与原版「间隔 ≤ 0 时每帧一发」
    //   同节奏，且绝不会卡死或拖出不可归因的长延迟）。
    //
    // 数据事实（UnityPy 读原版 bundle c4210710，2026-12-18 B5 实测；见 build-report-b5.md §四）：
    //   B05#0 hatchling_spit_cold : type=2(projectile) bursts=3 interval=0.3 projectiles=1 vel=15
    //   B20#0 gjall_attack_spit   : type=2(projectile) bursts=2 interval=0.7 projectiles=1 vel=15（弹体 m_aoe=4.0）
    //   B23#0 BonemawSerpent_spit : type=2(projectile) bursts=3 interval=0.2 projectiles=1 vel=20
    //   B20#2 gjall_attack_shake  : type=4(area)       bursts=4（非投射物负例，原版从不读 bursts）
    //   B20#1 gjall_attack_egg    : bursts=3（产卵；已被 B1 剔出池，B5 不碰）
    // ============================================================================================

    /// <summary>一条招的投射物排程输入（宿主从**克隆后的** <c>Attack</c> 读出的原始事实）。</summary>
    public readonly struct MonsterAttackBurstSpec
    {
        public MonsterAttackBurstSpec(int attackType, int projectileBursts, float burstInterval,
            int projectilesPerBurst, float projectileVelocity)
        {
            AttackType = attackType;
            ProjectileBursts = projectileBursts;
            BurstInterval = burstInterval;
            ProjectilesPerBurst = projectilesPerBurst;
            ProjectileVelocity = projectileVelocity;
        }

        /// <summary>`Attack.m_attackType` 的 int 镜像（<see cref="MonsterAttackKind"/>）。</summary>
        public int AttackType { get; }

        /// <summary>`Attack.m_projectileBursts`（发数；原版默认 1）。</summary>
        public int ProjectileBursts { get; }

        /// <summary>`Attack.m_burstInterval`（相邻两发间隔秒；原版默认 0）。</summary>
        public float BurstInterval { get; }

        /// <summary>`Attack.m_projectiles`（每发几颗弹；原版默认 1，由原版 FireProjectileBurst 内部循环消费）。</summary>
        public int ProjectilesPerBurst { get; }

        /// <summary>`Attack.m_projectileVel`（初速；由原版 FireProjectileBurst 消费）。</summary>
        public float ProjectileVelocity { get; }
    }

    /// <summary>排程结论的三类。</summary>
    public enum MonsterAttackBurstKind
    {
        /// <summary>不走补发：非投射物，或投射物 bursts == 1（原版已经当场发）⇒ 既有单发路径原样。</summary>
        NotScheduled = 0,

        /// <summary>投射物多发（bursts ≥ 2）：第 0 发当场发，其余按间隔补发。</summary>
        MultiBurst = 1,

        /// <summary>投射物 bursts ≤ 0：原版条件恒假（0 发）⇒ 维持 0 发，不凭空造弹。</summary>
        ZeroBursts = 2,
    }

    /// <summary>排程计划（纯值；宿主只照它执行，禁自算发数/间隔）。</summary>
    public readonly struct MonsterAttackBurstPlan
    {
        internal MonsterAttackBurstPlan(MonsterAttackBurstKind kind, int totalBursts, float intervalSeconds,
            int projectilesPerBurst, float projectileVelocity)
        {
            Kind = kind;
            TotalBursts = totalBursts;
            IntervalSeconds = intervalSeconds;
            ProjectilesPerBurst = projectilesPerBurst;
            ProjectileVelocity = projectileVelocity;
        }

        /// <summary>排程类别（三态）。</summary>
        public MonsterAttackBurstKind Kind { get; }

        /// <summary>总发数（非投射物恒 1＝单次出招；投射物 bursts≤0 ⇒ 0）。</summary>
        public int TotalBursts { get; }

        /// <summary>需要在宿主 Tick 里补发的发数（= TotalBursts − 1，仅 MultiBurst &gt; 0）。</summary>
        public int ExtraBursts
        {
            get
            {
                if (Kind != MonsterAttackBurstKind.MultiBurst) return 0;
                return TotalBursts > 1 ? TotalBursts - 1 : 0;
            }
        }

        /// <summary>清洗后的间隔秒（NaN/±Infinity/负数 → 0）。</summary>
        public float IntervalSeconds { get; }

        /// <summary>`m_projectiles`（每发几颗弹；由原版 FireProjectileBurst 消费）。</summary>
        public int ProjectilesPerBurst { get; }

        /// <summary>`m_projectileVel`（初速；由原版 FireProjectileBurst 消费）。</summary>
        public float ProjectileVelocity { get; }

        /// <summary>是否进入多发补发（唯一闸；宿主只认它）。</summary>
        public bool SchedulesExtra
        {
            get { return Kind == MonsterAttackBurstKind.MultiBurst && ExtraBursts > 0; }
        }

        /// <summary>第 <paramref name="burstIndex"/> 发相对第 0 发时刻的偏移秒（0 基；index ≤ 0 或非多发 ⇒ 0）。</summary>
        public float OffsetSeconds(int burstIndex)
        {
            if (Kind != MonsterAttackBurstKind.MultiBurst) return 0f;
            return MonsterAttackBurstRules.BurstOffsetSeconds(burstIndex, IntervalSeconds);
        }
    }

    /// <summary>
    /// 多发投射物排程判据（纯函数）。宿主唯一调用点＝`BeastAttackRuntime.Fire`，
    /// 宿主不得另写第二份「几发/间隔多少」的判断。
    /// </summary>
    public static class MonsterAttackBurstRules
    {
        /// <summary>
        /// 真值表唯一入口：把「哪一类打 + 几发 + 间隔」判成 <see cref="MonsterAttackBurstKind"/>。
        /// <para>顺序即口径：**先看是不是投射物**（非投射物一律不看 bursts —— 原版 DoMeleeAttack/DoAreaAttack 从不读它）。</para>
        /// </summary>
        public static MonsterAttackBurstKind Classify(int attackType, int projectileBursts)
        {
            if (!MonsterAttackKind.IsProjectileKind(attackType)) return MonsterAttackBurstKind.NotScheduled;
            if (projectileBursts <= 0) return MonsterAttackBurstKind.ZeroBursts;
            if (projectileBursts == 1) return MonsterAttackBurstKind.NotScheduled;
            return MonsterAttackBurstKind.MultiBurst;
        }

        /// <summary>总发数：非投射物恒 1（单次出招）；投射物 bursts≤0 ⇒ 0；其余按 bursts 原值。</summary>
        public static int ResolveTotalBursts(int attackType, int projectileBursts)
        {
            if (!MonsterAttackKind.IsProjectileKind(attackType)) return 1;
            if (projectileBursts <= 0) return 0;
            return projectileBursts;
        }

        /// <summary>间隔秒清洗：有限且 &gt; 0 原样；否则（NaN/±Infinity/≤0）→ 0。</summary>
        public static float ResolveIntervalSeconds(float burstInterval)
        {
            if (float.IsNaN(burstInterval) || float.IsInfinity(burstInterval)) return 0f;
            if (burstInterval <= 0f) return 0f;
            return burstInterval;
        }

        /// <summary>第 index 发相对首发的偏移秒 = index × 清洗后的间隔（index ≤ 0 ⇒ 0）。</summary>
        public static float BurstOffsetSeconds(int burstIndex, float burstInterval)
        {
            if (burstIndex <= 0) return 0f;
            return burstIndex * ResolveIntervalSeconds(burstInterval);
        }

        /// <summary>从宿主读出的事实解出完整排程计划（宿主唯一调用点；禁宿主自算）。</summary>
        public static MonsterAttackBurstPlan Resolve(in MonsterAttackBurstSpec spec)
        {
            MonsterAttackBurstKind kind = Classify(spec.AttackType, spec.ProjectileBursts);
            int total = ResolveTotalBursts(spec.AttackType, spec.ProjectileBursts);
            float interval = ResolveIntervalSeconds(spec.BurstInterval);
            return new MonsterAttackBurstPlan(kind, total, interval, spec.ProjectilesPerBurst, spec.ProjectileVelocity);
        }

        /// <summary>
        /// 日志/探针用的一行摘要（**只用于日志回显，禁写进四表/内置库**）：
        /// `kind=multi bursts=3 extra=2 interval=0.30 projectiles=1 vel=15`。
        /// </summary>
        public static string Describe(in MonsterAttackBurstPlan plan)
        {
            string kind;
            switch (plan.Kind)
            {
                case MonsterAttackBurstKind.NotScheduled: kind = "single"; break;
                case MonsterAttackBurstKind.MultiBurst: kind = "multi"; break;
                case MonsterAttackBurstKind.ZeroBursts: kind = "zero"; break;
                default: kind = "unknown"; break;
            }
            return "kind=" + kind
                + " bursts=" + plan.TotalBursts.ToString(CultureInfo.InvariantCulture)
                + " extra=" + plan.ExtraBursts.ToString(CultureInfo.InvariantCulture)
                + " interval=" + plan.IntervalSeconds.ToString("0.00", CultureInfo.InvariantCulture)
                + " projectiles=" + plan.ProjectilesPerBurst.ToString(CultureInfo.InvariantCulture)
                + " vel=" + plan.ProjectileVelocity.ToString("0.##", CultureInfo.InvariantCulture);
        }
    }
}
