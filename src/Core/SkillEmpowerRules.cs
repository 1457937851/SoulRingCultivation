using System;
using System.Collections.Generic;
using System.Globalization;

namespace DouluoDalu
{
    // ============================================================================================
    // W2b-5a / B4（G29 赋能状态机）—— 纯核心层（零 Unity / BepInEx / Harmony / ZDO / RPC），可 xUnit 直测。
    //
    // 语义（设计 forge-editor-w2b-design.md §3.1/§3.2，D15 尘拍板）：
    //   delivery=empower 的施放**不发射载荷**，只进入「赋能态」；窗口内每次**合格攻击**携带
    //   `empower.attack_payload`。窗口三种口径：
    //     · window_type=time   → 只看时间 T（WindowTime=0 ⇒ 不限）
    //     · window_type=count  → 只看次数 N（WindowCount=0 ⇒ 不限）
    //     · window_type=either → 两者都看，**先到期者为准**（缺省）
    //   重复施放按 `repeat` 迁移窗口态：refresh 重置 / extend 累加 / ignore 活跃时不动。
    //   **到期不退费**（施放时已扣的魂力/已进的冷却不因窗口过期而返还）——本层不碰费用，只是口径声明。
    //
    // 分层（与 B2 空放 / B8 段覆盖同构，禁第二套范式）：
    //   纯规则   ：本文件的 <see cref="SkillEmpowerRules"/>（窗口到期 / 重施语义 / 预算计数帽），零状态、零时间源。
    //   账本     ：<see cref="SkillEmpowerRuntime"/>（key = 玩家 instance id + skillId；出世界清空；容量上限）。
    //   加载期旁表：本文件的 <see cref="SkillEmpowerPayloadRegistry"/>（attack_payload → 单载荷执行计划）。
    //   施放接线 ：SkillPrimitiveRunner 的 `case SkillDelivery.Empower` → 只 Arm 账本，**不执行载荷**。
    //   命中钩子 ：W2b-5b（CombatPatches 的 PatchCombatEmpowerHit）已接上：命中 → SnapshotActive →
    //              WeaponQualifies（B3 武器过滤）→ TryConsume（唯一扣次点）→ 执行 attack_payload；
    //              宿主侧带 `!SkillHitScope.IsActive` 防递归（技能载荷伤害不二次触发）。
    //
    // 缺省契约（基线位级零漂移）：现网零 empower 定义（设计 §0.2 数据普查）⇒ 旁表 0 条、账本 0 条、
    //   runner 不走新 case ⇒ 伤害/费用/冷却逐位不变。<see cref="SkillEmpowerSpec.Openable"/> = false 时
    //   <see cref="SkillEmpowerRules.OnTrigger"/> 恒返回 <see cref="SkillEmpowerState.None"/>（不赋能 = 中性）。
    //
    // 脏值方向（本仓「解析失败禁静默全 0/NaN」）：参与当前窗口的字段出现 NaN/±Inf/负值/枚举越界 ⇒
    //   <see cref="SkillEmpowerSpec.Dirty"/> 置真且 **拒绝武装**（不赋能）。为什么不是「回落 0」：
    //   本 schema 里 0 = **不限**，把脏 T 回落成 0 等于把「未知约束」变成「无限窗口」= 白送强度，
    //   方向与「中性」相反。拒绝武装才是中性（不赋能）。
    //
    // 编译门（**已开，2026-12-04 同分支 f7f257b**）：`delivery=empower` 此前死在语法层的 per-shape
    //   switch（没有 empower 分支 ⇒ "delivery=empower 不是合法的 delivery"），连带「payloads 不能为空」
    //   也挡住零主载荷写法 ⇒ 定义进不了池、runner 的 `case SkillDelivery.Empower` 端内不可达。
    //   现两处已放行：SkillV2Enums 的 case Empower（**空参数**，形状同 Instant）+ SkillPrimitivePlan 对
    //   empower 放行零主载荷（仍要求 Payloads 非空引用）。⇒ 零主载荷 empower 定义可编译、可进池、
    //   `SkillCustomPlanRegistry` 可注册、runner case 可达；本文件的规则/账本/旁表在闸门前后行为一致。
    // ============================================================================================

    /// <summary>
    /// 赋能配置的**求值后规格**（消毒 + 值域闭集检查后的窗口口径）。
    ///
    /// 运行时（<see cref="SkillEmpowerRuntime"/>）、预算（W2b-5b 折入行）、lint（W2b-5b 红黄）一律从
    /// <see cref="SkillEmpowerRules.Resolve"/> 取这一份，**禁各自再消毒一遍**
    /// （否则「窗口 30 秒」在不同层会得到不同结果）。
    /// </summary>
    public readonly struct SkillEmpowerSpec
    {
        /// <summary>是否配置了 empower 块（false = 旧行为，零消费）。</summary>
        public readonly bool Enabled;
        /// <summary>窗口类型（闭集 Time/Count/Either，越界已回落 Either 且 <see cref="Dirty"/> 置真）。</summary>
        public readonly SkillDefWindowType WindowType;
        /// <summary>本窗口**是否真的受时间约束**（Time/Either 且消毒后 T &gt; 0）。</summary>
        public readonly bool TimeLimited;
        /// <summary>消毒后的窗口时长（秒；仅 <see cref="TimeLimited"/> 时有意义，0 = 不限）。</summary>
        public readonly float WindowTime;
        /// <summary>本窗口**是否真的受次数约束**（Count/Either 且 N &gt; 0）。</summary>
        public readonly bool CountLimited;
        /// <summary>消毒后的窗口次数（仅 <see cref="CountLimited"/> 时有意义，0 = 不限）。</summary>
        public readonly int WindowCount;
        /// <summary>重复施放语义（闭集 Refresh/Extend/Ignore，越界已回落 Refresh 且 Dirty 置真）。</summary>
        public readonly SkillDefRepeatMode Repeat;
        /// <summary>
        /// 载荷命中半径（米；0 = 只打被命中的原目标 = 旧行为）。
        /// **已消毒**：NaN/±Inf/负 ⇒ 0，&gt; <see cref="SkillEmpowerRules.HitRadiusMax"/> ⇒ 钳到上限；
        /// 刻意**不置 <see cref="Dirty"/>** —— 半径只决定「多打几个目标」，不是窗口契约，写坏了也不该让整条赋能不能武装。
        /// </summary>
        public readonly float HitRadius;
        /// <summary>
        /// 弹射名数（0 = 未声明 = 不弹射 = 逐位旧行为；生效区间 1..<see cref="SkillBounceRules.BounceCountMax"/>）。
        /// **已消毒**（单源 <see cref="SkillBounceRules.SanitizeCount"/>）：负值 ⇒ 0、超上限 ⇒ 钳到上限；
        /// 刻意**不置 <see cref="Dirty"/>**，理由与 <see cref="HitRadius"/> 同一条：名数只决定「多打几个目标」，
        /// 不是窗口契约，写坏了也不该让整条赋能不能武装。
        /// </summary>
        public readonly int BounceCount;
        /// <summary>
        /// 弹射半径（米；0 = 未声明 = 不弹射 = 逐位旧行为）。生效区间 1..<see cref="SkillBounceRules.BounceRadiusMax"/>。
        /// **已消毒**（单源 <see cref="SkillBounceRules.SanitizeRadius"/>）：NaN/±Inf/负 ⇒ 0、超上限 ⇒ 钳到上限；
        /// 同样**不置 <see cref="Dirty"/>**（与 <see cref="HitRadius"/> / <see cref="BounceCount"/> 同一条）。
        /// </summary>
        public readonly float BounceRadius;
        /// <summary>
        /// 矿/石特攻倍率（B 波 B1；1 = 未声明 = 逐位旧行为）。
        /// **已消毒**（单源 <see cref="TerrainBonusRules.Sanitize"/>）：NaN/±Inf/≤0 ⇒ 1，&gt; <see cref="TerrainBonusRules.MaxTerrainMult"/> ⇒ 钳到上限；
        /// 刻意**不置 <see cref="Dirty"/>**：倍率只决定「这一下多重」，不是窗口契约（与 `hit_radius` 同一条）。
        /// </summary>
        public readonly float TerrainMult;
        /// <summary>参与本窗口的字段有脏值（NaN/±Inf/负值/枚举越界）⇒ **拒绝武装**（不赋能）。</summary>
        public readonly bool Dirty;

        /// <summary>
        /// 弹道追踪通道（度/秒；0 = 未声明 = 不追踪）。已消毒：NaN/±Inf/负 ⇒ 0、
        /// &gt; <see cref="SkillProjectileExtras.MaxHomingDegPerSec"/> ⇒ 钳到上限（**不置 Dirty**，同 `HitRadius`）。
        /// 消费点 = 宿主 `Projectile.Setup` 补丁（`SkillEmpowerRuntime.ResolveProjectileHoming` 查账本）。
        /// </summary>
        public readonly float Homing;

        public SkillEmpowerSpec(
            bool enabled,
            SkillDefWindowType windowType,
            bool timeLimited,
            float windowTime,
            bool countLimited,
            int windowCount,
            SkillDefRepeatMode repeat,
            float hitRadius,
            int bounceCount,
            float bounceRadius,
            float terrainMult,
            bool dirty,
            float homing = 0f)
        {
            Enabled = enabled;
            WindowType = windowType;
            TimeLimited = timeLimited;
            WindowTime = windowTime;
            CountLimited = countLimited;
            WindowCount = windowCount;
            Repeat = repeat;
            HitRadius = hitRadius;
            BounceCount = bounceCount;
            BounceRadius = bounceRadius;
            TerrainMult = terrainMult;
            Dirty = dirty;
            Homing = homing;
        }

        /// <summary>
        /// 本窗口能不能装下东西（**武装闸的唯一载荷维度判据**，宿主/账本/旁表禁各自再写一份）：
        /// ① 有 `attack_payload`（旁表有计划）⇒ 窗口内每次合格命中携带载荷；
        /// ② 或声明了追踪通道（<see cref="Homing"/> &gt; 0）⇒ 窗口内原版弹道带追踪。
        /// 两者都无 = 空赋能（施放上状态但什么都不发生）⇒ 拒绝武装 + lint 红 `empower_no_payload`。
        /// 为什么不是「非要载荷」：瞄准型写法（只给追踪、不附伤）是设计内的真实语义
        /// （W08_A07a「接下来 4 次射击自动追踪」）。
        /// </summary>
        public bool HasCarrier
        {
            get { return Homing > 0f; }
        }

        /// <summary>
        /// 能不能武装：配置存在且无脏值。这是宿主/账本**唯一**的短路判据（禁各自再判一遍 enabled）。
        /// </summary>
        public bool Openable
        {
            get { return Enabled && !Dirty; }
        }

        /// <summary>
        /// 双不限窗口（T=0 且 N=0）：武装后**永不自然到期**，靠重施或出世界结束。
        /// 合法但可疑 ⇒ 面向作者的 lint 黄（empower_unlimited_window）已实装（W2b-5b），本层只如实表达。
        /// </summary>
        public bool UnlimitedWindow
        {
            get { return !TimeLimited && !CountLimited; }
        }
    }

    /// <summary>
    /// 一个 (玩家, 技能) 的**赋能态快照**（不可变值类型；容器归 <see cref="SkillEmpowerRuntime"/>）。
    ///
    /// 为什么把「是否受时间/次数约束」各自带一位布尔（而不是用 0 表示不限）：
    /// 剩余次数扣到 0 表示**用尽**，而配置里的 0 表示**不限** —— 同一个 0 两种语义必然分叉出错。
    /// 两个布尔位把「这条约束在不在」与「剩余量」彻底分开，扣次归零与不限窗口不再混淆。
    ///
    /// 为什么状态里也存一份 SkillId（看似与账本键重复）：W2b-5b 的命中钩子要**枚举**该玩家的活跃赋能态
    /// （<see cref="SkillEmpowerRuntime.SnapshotActive"/> 返回的是状态列表），拿到状态后必须能回查扣次键
    /// <see cref="SkillEmpowerRuntime.TryConsume"/>；没有这个字段就得在容器外另配一份平行列表（必然分叉）。
    /// 一致性由账本保证：写入点是唯一的 <see cref="SkillEmpowerRuntime.Arm"/>，键与字段同源。
    /// </summary>
    public readonly struct SkillEmpowerState
    {
        /// <summary>是否已武装（false = 该条目不存在/已清，全部判据恒假）。</summary>
        public readonly bool Armed;
        /// <summary>技能 id（= 账本键的技能半边；命中钩子/ HUD 靠它回查与扣次）。</summary>
        public readonly string SkillId;
        /// <summary>武装/刷新时该技的 order（HUD 与命中钩子按 order 回溯技能用；不参与判定）。</summary>
        public readonly int Order;
        /// <summary>是否受时间约束（<see cref="SkillEmpowerSpec.TimeLimited"/> 的开窗时快照）。</summary>
        public readonly bool TimeLimited;
        /// <summary>到期时刻（Time.time 口径；仅 <see cref="TimeLimited"/> 时有意义）。</summary>
        public readonly float ExpireAt;
        /// <summary>是否受次数约束（<see cref="SkillEmpowerSpec.CountLimited"/> 的开窗时快照）。</summary>
        public readonly bool CountLimited;
        /// <summary>剩余可携带次数（仅 <see cref="CountLimited"/> 时有意义；扣到 0 = 用尽）。</summary>
        public readonly int Remaining;
        /// <summary>B3 武器过滤快照（命中钩子的合格判据，判定走 <see cref="SkillEmpowerRules.WeaponQualifies(WeaponFilterSpec, int, int)"/>；
        /// 批 3 · P1-13 起类型换成 <see cref="WeaponFilterSpec"/>：含 hands / skill_types 两个新维）。</summary>
        public readonly WeaponFilterSpec WeaponFilter;
        /// <summary>
        /// 开窗时刻的 attack_payload 执行计划快照（W2b-5b 命中钩子拿它构造攻击 ctx）。
        /// 开窗时快照、不每次查表：定义重载后旧窗口不得突然换成新载荷（与 G24 开窗快照同一条纪律）。
        /// </summary>
        public readonly SkillPrimitivePlan AttackPayloadPlan;
        /// <summary>
        /// 开窗时刻的载荷命中半径快照（米；0 = 只打被命中的原目标 = 旧行为）。
        /// 与计划同源同期冻结：定义重载/改半径不得影响已开窗口（与 <see cref="AttackPayloadPlan"/> 同一条纪律）。
        /// </summary>
        public readonly float HitRadius;
        /// <summary>
        /// 开窗时刻的弹射名数快照（0 = 不弹射 = 旧行为）。
        /// 与 <see cref="HitRadius"/> 同期冻结：定义重载/改名数不得影响已开窗口（与 <see cref="AttackPayloadPlan"/> 同一条纪律）。
        /// </summary>
        public readonly int BounceCount;
        /// <summary>
        /// 开窗时刻的弹射半径快照（米；0 = 不弹射 = 旧行为）。与 <see cref="HitRadius"/> 同期冻结。
        /// </summary>
        public readonly float BounceRadius;
        /// <summary>
        /// 开窗时刻的矿/石特攻倍率快照（B 波 B1；1 = 关）。
        /// 与 <see cref="HitRadius"/> 同期冻结：定义重载/改倍率不得影响已开窗口（与 <see cref="AttackPayloadPlan"/> 同一条纪律）。
        /// </summary>
        public readonly float TerrainMult;
        /// <summary>
        /// 开窗时刻的**弹道追踪速率**快照（度/秒；0 = 不追踪 = 旧行为）。
        /// 与 <see cref="HitRadius"/> 同期冻结：定义重载/改速率不得影响已开窗口（与 <see cref="AttackPayloadPlan"/> 同一条纪律）。
        /// 唯一读点 = 宿主 `Projectile.Setup` 补丁（经 <see cref="SkillEmpowerRuntime.ResolveProjectileHoming"/>）。
        /// </summary>
        public readonly float Homing;
        /// <summary>最近一次武装/刷新的时刻（秒；账本陈旧回收用，不参与窗口判定）。</summary>
        public readonly float TouchedAt;
        /// <summary>
        /// 本窗口内已携带（触发）的次数（所有窗口类型都计）：
        /// 运行期硬封 = <see cref="SkillEmpowerRules.EmpowerBudgetCountCap"/>（与预算折算同一常量）；
        /// 达帽 ⇒ <see cref="SkillEmpowerRules.IsActive"/> 判不活跃（视作耗尽）。
        /// </summary>
        public readonly int Triggered;

        public SkillEmpowerState(
            bool armed,
            string skillId,
            int order,
            bool timeLimited,
            float expireAt,
            bool countLimited,
            int remaining,
            WeaponFilterSpec weaponFilter,
            SkillPrimitivePlan attackPayloadPlan,
            float hitRadius,
            int bounceCount,
            float bounceRadius,
            float terrainMult,
            float touchedAt,
            float homing = 0f,
            int triggered = 0)
        {
            Armed = armed;
            SkillId = skillId ?? "";
            Order = order;
            TimeLimited = timeLimited;
            ExpireAt = expireAt;
            CountLimited = countLimited;
            Remaining = remaining;
            WeaponFilter = weaponFilter;
            AttackPayloadPlan = attackPayloadPlan;
            HitRadius = hitRadius;
            BounceCount = bounceCount;
            BounceRadius = bounceRadius;
            TerrainMult = terrainMult;
            TouchedAt = touchedAt;
            Homing = homing;
            Triggered = triggered;
        }

        /// <summary>未武装（= 不赋能）：全部判据恒假的中性值。</summary>
        public static SkillEmpowerState None
        {
            get
            {
                return new SkillEmpowerState(
                    false, "", 0, false, 0f, false, 0,
                    new WeaponFilterSpec(SkillDefWeaponFilter.Any, SkillWeaponHands.Any, 0),
                    null, 0f, SkillBounceRules.BounceCountUnset, SkillBounceRules.BounceRadiusUnset, 1f, 0f);
            }
        }

        /// <summary>是否被写过（<see cref="SkillEmpowerRules.OnTrigger"/> 只会写 Armed=true 的态）。</summary>
        public bool IsDefined
        {
            get { return Armed; }
        }

        /// <summary>
        /// 剩余次数的人读口径：不限次数 ⇒ -1（HUD 显示「∞」用），受限 ⇒ 原值。
        /// </summary>
        public int RemainingOrUnlimited
        {
            get { return CountLimited ? Remaining : -1; }
        }

        /// <summary>同态换剩余次数（值类型不可变，逐字段重构造；容器内部用；保留 Triggered）。</summary>
        internal SkillEmpowerState WithRemaining(int remaining)
        {
            return WithConsumed(remaining, Triggered);
        }

        /// <summary>同态换剩余次数与已触发次数（值类型不可变，逐字段重构造；容器内部用）。</summary>
        internal SkillEmpowerState WithConsumed(int remaining, int triggered)
        {
            return new SkillEmpowerState(
                Armed, SkillId, Order, TimeLimited, ExpireAt, CountLimited, remaining,
                WeaponFilter, AttackPayloadPlan, HitRadius, BounceCount, BounceRadius, TerrainMult, TouchedAt, Homing,
                triggered);
        }
    }

    /// <summary>
    /// 赋能窗口的**纯规则面**：求值规格 / 窗口态迁移（三态重施）/ 到期判据 / 次数消费 / 预算计数帽。
    /// 本类零状态、零时间源（now 由宿主传入）⇒ xUnit 可直接跑真值表。
    /// </summary>
    public static class SkillEmpowerRules
    {
        // ---------------- 护栏常量（单源；改帽子只改这里，禁宿主另写字面量） ----------------

        /// <summary>
        /// 触发次数帽（设计 §3.3 决策 B4 尘拍板 = 10；**预算与运行期同源**）。
        /// 预算侧：WindowCount=0（不限）或只配时间窗时，攻击次数的上界只受攻速与玩家操作约束；
        /// 不设帽就等于在预算里**白送强度**（沿用 G18 MaxPossibleFactor「最坏折入」的现实主义）——
        /// W2b-5b 预算折入行经 <see cref="BudgetTriggerCount"/> 取值（禁字面式）。
        /// 运行期侧（2026-12-22 第 2 批）：同一 empower 窗口最多携带本帽次数次——
        /// count 窗口的剩余次数在武装时即钳到本帽（<see cref="OnTrigger"/>）；
        /// 所有窗口都记 <see cref="SkillEmpowerState.Triggered"/>，达帽即视为耗尽（<see cref="IsActive"/>）。
        /// </summary>
        public const int EmpowerBudgetCountCap = 10;

        /// <summary>
        /// M4（P0-6）`empower.hit_radius` 的上限（米）：<see cref="Resolve"/> 钳制、G13 控件元数据值域、
        /// lint 范围红三处读的都是本常量（禁任何一处另写字面量 8）。
        /// 为什么有帽：命中钩子按球查目标数放大载荷收益，8m 已覆盖「身前一小片」的语义；无帽时
        /// 一次 100m 的定义等于「一次命中全图附伤」，作者意图几乎不可能是这个（超界由 lint 红提示，运行时钳）。
        /// </summary>
        public const float HitRadiusMax = 8f;

        /// <summary>
        /// 中性「不武装」= 恒不赋能。用于空配置 / 脏值 / 时钟脏三条短路，是基线零漂移的支点。
        /// </summary>
        public static SkillEmpowerState NeutralState
        {
            get { return SkillEmpowerState.None; }
        }

        // ---------------- ① 求值（配置 → 规格） ----------------

        /// <summary>
        /// 把定义层 <see cref="SkillDefEmpowerV3"/> 求值成 <see cref="SkillEmpowerSpec"/>：
        /// · null ⇒ Enabled=false（旧行为，零消费）；
        /// · 窗口类型/重施语义越界 ⇒ 回落缺省（Either / Refresh）并置 Dirty；
        /// · T 只在本模式真的消费时间时消毒（NaN/±Inf/负 ⇒ Dirty；0 = 不限；&gt;0 = 受限）；
        /// · N 只在本模式真的消费次数时消毒（负 ⇒ Dirty；0 = 不限；&gt;0 = 受限）。
        /// 「只消毒本模式消费的字段」是刻意的：count 模式里一个无意义的 WindowTime=-1 不该把好好的次数窗打死
        /// （脏值方向保守，但不搞连坐）。
        /// </summary>
        public static SkillEmpowerSpec Resolve(SkillDefEmpowerV3 config)
        {
            if (config == null)
            {
                return new SkillEmpowerSpec(false, SkillDefWindowType.Either, false, 0f, false, 0,
                    SkillDefRepeatMode.Refresh, 0f, SkillBounceRules.BounceCountUnset, SkillBounceRules.BounceRadiusUnset, 1f, false);
            }

            bool dirty = false;

            // 窗口类型闭集（枚举可被 JSON 里的整数越界强转，这里兜一层）
            SkillDefWindowType windowType = config.WindowType;
            if (windowType != SkillDefWindowType.Time
                && windowType != SkillDefWindowType.Count
                && windowType != SkillDefWindowType.Either)
            {
                windowType = SkillDefWindowType.Either;
                dirty = true;
            }

            bool consumesTime = windowType == SkillDefWindowType.Time || windowType == SkillDefWindowType.Either;
            bool consumesCount = windowType == SkillDefWindowType.Count || windowType == SkillDefWindowType.Either;

            bool timeLimited = false;
            float windowTime = 0f;
            if (consumesTime)
            {
                float t = config.WindowTime;
                if (float.IsNaN(t) || float.IsInfinity(t) || t < 0f)
                {
                    dirty = true;   // 不回落 0（0 = 不限 = 给强度），直接拒绝武装
                }
                else
                {
                    windowTime = t;
                    timeLimited = t > 0f;
                }
            }

            bool countLimited = false;
            int windowCount = 0;
            if (consumesCount)
            {
                int n = config.WindowCount;
                if (n < 0)
                {
                    dirty = true;
                }
                else
                {
                    windowCount = n;
                    countLimited = n > 0;
                }
            }

            SkillDefRepeatMode repeat = config.Repeat;
            if (repeat != SkillDefRepeatMode.Refresh
                && repeat != SkillDefRepeatMode.Extend
                && repeat != SkillDefRepeatMode.Ignore)
            {
                repeat = SkillDefRepeatMode.Refresh;
                dirty = true;
            }

            // M4（P0-6）命中半径消毒（不置 Dirty，理由见 <see cref="SkillEmpowerSpec.HitRadius"/>）：
            // NaN/±Inf/负 ⇒ 0（未声明），超上限 ⇒ 钳到 <see cref="HitRadiusMax"/>。
            float hitRadius = config.HitRadius;
            if (float.IsNaN(hitRadius) || float.IsInfinity(hitRadius) || hitRadius < 0f) hitRadius = 0f;
            else if (hitRadius > HitRadiusMax) hitRadius = HitRadiusMax;

            // 弹射链（empower.bounce_count / bounce_radius）消毒：**转调单源** <see cref="SkillBounceRules"/> 的一对
            // Sanitize（不在本处另写一份 0/上限 判断）；同样**不置 Dirty**（理由见 <see cref="SkillEmpowerSpec.BounceCount"/>）。
            int bounceCount = SkillBounceRules.SanitizeCount(config.BounceCount);
            float bounceRadius = SkillBounceRules.SanitizeRadius(config.BounceRadius);

            // B 波 B1：矿/石特攻倍率消毒转调**单源** <see cref="TerrainBonusRules.Sanitize"/>（不在本处另写一份 1/3 判断）；
            // NaN/±Inf/≤0 ⇒ 1（= 关）、>3 ⇒ 钳到上限，同样**不置 Dirty**。
            float terrainMult = TerrainBonusRules.Sanitize(config.TerrainMult);

            // 瞄准型赋能的追踪速率消毒：NaN/±Inf/负 ⇒ 0（未声明）、超上限 ⇒ 钳到
            // <see cref="SkillProjectileExtras.MaxHomingDegPerSec"/>（与技能弹道 `homing` 同一顶帽子）；**不置 Dirty**（同 hit_radius）。
            float homing = config.Homing;
            if (float.IsNaN(homing) || float.IsInfinity(homing) || homing < 0f) homing = 0f;
            else if (homing > SkillProjectileExtras.MaxHomingDegPerSec) homing = SkillProjectileExtras.MaxHomingDegPerSec;

            return new SkillEmpowerSpec(
                true, windowType, timeLimited, windowTime, countLimited, windowCount, repeat,
                hitRadius, bounceCount, bounceRadius, terrainMult, dirty, homing);
        }

        /// <summary>
        /// B3 武器过滤的**单源读取口径**：定义层 <c>weapon_filter</c> → 闭集枚举。
        /// null（未配置）⇒ <see cref="SkillDefWeaponFilter.Any"/>（旧行为：不过滤）。
        /// 判定（弓/近战/有武器）走 <see cref="WeaponQualifies"/>（闭集单源，禁宿主另写一份比较）。
        /// </summary>
        public static SkillDefWeaponFilter WeaponFilterOf(SkillDefWeaponFilterV3 filter)
        {
            if (filter == null) return SkillDefWeaponFilter.Any;
            SkillDefWeaponFilter value = filter.Filter;
            if (value != SkillDefWeaponFilter.Any
                && value != SkillDefWeaponFilter.BowOnly
                && value != SkillDefWeaponFilter.MeleeOnly)
            {
                return SkillDefWeaponFilter.Any;   // 越界枚举 ⇒ 不过滤（读者面不接受越界值）
            }
            return value;
        }

        // ---------------- ② 窗口态迁移（重施三态） ----------------

        /// <summary>
        /// 施放时迁移窗口态（设计 §3.2 伪码 (c)）：返回**新的** 状态（纯函数，不写容器）。
        ///
        /// 三态语义（<see cref="SkillDefRepeatMode"/> 复用 G24/D15 同一枚举）：
        /// · <see cref="SkillDefRepeatMode.Refresh"/>：窗口重置为「now + T」「N」；
        /// · <see cref="SkillDefRepeatMode.Extend"/>：**仅在旧窗口仍活跃时累加**（ExpireAt + T、Remaining + N）；
        /// · <see cref="SkillDefRepeatMode.Ignore"/>：旧窗口活跃 ⇒ **原样不动**；不活跃 ⇒ 照常开新窗。
        ///
        /// 为什么 Extend 只在活跃时累加：与**已过期**的残值累加会得到 `now 之前`的到期时刻 ⇒ 重施当场是死窗
        /// （玩家白扣费、白进冷却），明显不是意图。设计 §3.2 只说「累加」，未说过期残值如何处置，按此最保守解。
        /// （对照口径原引自 G24 连招窗口，该机制已随 legacy 退役批删除，故只保留本函数自己的判据说明。）
        ///
        /// 中性口径：规格不可开（未配置/脏值）⇒ <see cref="SkillEmpowerState.None"/>；
        /// 时钟脏（now 非有限）⇒ 原样返回旧态（绝不把 NaN 写进账本）。
        /// </summary>
        public static SkillEmpowerState OnTrigger(
            SkillEmpowerState previous,
            bool hasPrevious,
            SkillEmpowerSpec spec,
            float now,
            string skillId,
            int order,
            WeaponFilterSpec weaponFilter,
            SkillPrimitivePlan attackPayloadPlan)
        {
            if (!spec.Openable) return SkillEmpowerState.None;
            if (float.IsNaN(now) || float.IsInfinity(now))
            {
                return hasPrevious ? previous : SkillEmpowerState.None;
            }

            bool active = hasPrevious && IsActive(previous, now);
            if (active && spec.Repeat == SkillDefRepeatMode.Ignore)
            {
                return previous;   // 忽略：到期时刻与剩余次数一律不动（不重写容器，避免无意义写入）
            }

            bool extend = active && spec.Repeat == SkillDefRepeatMode.Extend;

            bool timeLimited = spec.TimeLimited;
            float expireAt = 0f;
            if (timeLimited)
            {
                expireAt = extend && previous.TimeLimited
                    ? SafeAdd(previous.ExpireAt, spec.WindowTime)
                    : SafeAdd(now, spec.WindowTime);
            }

            // 运行期硬封：count 窗口的剩余次数不超过 EmpowerBudgetCountCap（与预算同源）。
            bool countLimited = spec.CountLimited;
            int remaining = spec.WindowCount;
            if (countLimited)
            {
                remaining = EffectiveWindowCount(spec.WindowCount);
                if (extend && previous.CountLimited)
                {
                    remaining = EffectiveWindowCount(SafeAddCount(previous.Remaining, spec.WindowCount));
                }
            }

            // 触发计数：新窗/Refresh 归零；Extend 是同一窗口延续 ⇒ 累加（不再另给一份帽子）。
            int triggered = extend ? previous.Triggered : 0;

            return new SkillEmpowerState(
                true, skillId, order, timeLimited, expireAt, countLimited, remaining,
                weaponFilter, attackPayloadPlan, spec.HitRadius, spec.BounceCount, spec.BounceRadius, spec.TerrainMult, now,
                spec.Homing, triggered);
        }

        /// <summary>
        /// 运行期窗口可携带次数上限（单源）：≤0 ⇒ 0（不限）；正数钳到 <see cref="EmpowerBudgetCountCap"/>。
        /// 预算侧 <see cref="BudgetTriggerCount"/> 与运行期 count 窗口武装共用本方法。
        /// </summary>
        public static int EffectiveWindowCount(int windowCount)
        {
            if (windowCount <= 0) return 0;
            return windowCount > EmpowerBudgetCountCap ? EmpowerBudgetCountCap : windowCount;
        }

        // ---------------- ③ 到期 / 活跃判据（先到期者为准） ----------------

        /// <summary>
        /// 该窗口态在 <paramref name="now"/> 是否**活跃**（设计 §3.2「先到期者为准」的单点实现）：
        /// · 已触发次数达硬封（<see cref="SkillEmpowerState.Triggered"/> ≥ <see cref="EmpowerBudgetCountCap"/>）⇒ 不活跃（视作耗尽）；
        /// · 时间约束到期（now ≥ ExpireAt）⇒ 不活跃；
        /// · 次数用尽（Remaining ≤ 0）⇒ 不活跃；
        /// · 两条都受约束 ⇒ 任一先到即不活跃（Either 的自然结果，无需额外分支）；
        /// · 未武装 / 双不限 ⇒ 未武装不活跃、双不限恒活跃（但仍受触发次数硬封）。
        /// <paramref name="now"/> 为 NaN ⇒ 时间比较恒假 ⇒ 不活跃（方向保守：脏时钟不续命）。
        /// </summary>
        public static bool IsActive(SkillEmpowerState state, float now)
        {
            if (!state.Armed) return false;
            if (state.Triggered >= EmpowerBudgetCountCap) return false;
            if (state.TimeLimited && !(now < state.ExpireAt)) return false;
            if (state.CountLimited && state.Remaining <= 0) return false;
            return true;
        }

        // ---------------- ④b 槽内徽章文本（W2b-9b-2：HUD 剩余发数/倒计时，纯字符串零 UI 依赖） ----------------

        /// <summary>
        /// 技能槽徽章文本（HUD 每帧读，纯函数）：活跃窗口 ⇒ 「×3」/「×3 12s」/「12s」；未武装或已不活跃 ⇒ 空串（不显示）。
        ///
        /// 为什么由 Core 出字符串而不是 HUD 自己拼：**活跃/剩余/到期只有 <see cref="IsActive"/> 一份判据**，
        /// 秒数取整与「先到期者为准」也只在这里落一次；HUD 只负责贴文本 —— 否则 HUD 会写出第二份「还剩多少」的算术，
        /// 与账本扣次分叉（本仓旧账：任何「界面自己算一遍」的地方最后都和运行时对不上）。
        /// 双不限窗口（T=0 且 N=0，lint 黄 empower_unlimited_window 已点名）**没有可显示的数字** ⇒ 空串，
        /// 不给 UI 编一个「∞」（编了就等于承诺一个窗口长度，而它恰恰是永不到期）。
        /// **前置一闸 = <see cref="IsActive"/>**（唯一活跃判据）：窗口不活跃 ⇒ 空串。
        ///   为什么不分别判两半：先到期者为准只在 IsActive 里有一份；界面若在「次数已扣光但时间未到」时
        ///   还显示倒计时，就等于承诺一个已经不能携带载荷的窗口（比不显示更误导）。
        /// 秒数取上整（与 HUD 既有冷却倒计时同口径：剩 0.2s 显示 1s，不会出现「0s 还在转」）。
        /// **非有限时钟（now / ExpireAt = NaN 或 ±Inf）⇒ 一律空串**（W2b-9b-2 微修 N-1）：
        ///   闸门趟实测过 `ExpireAt=+Inf, now=10` ⇒ `IsActive` 判**活跃**（语义上「永不到期」没错），
        ///   于是 `(int)Math.Ceiling(Inf - now)` 整数溢出成 `-2147483648`，串「×4 -2147483648s」直接进界面；
        ///   而 `-Inf`/NaN 才判不活跃 —— 「脏时钟」三字掩盖了 ±Inf 两端**不对称**（闸门报告 §11.2）。
        ///   所以非有限判定必须**显式挡在所有算术之前**，不能靠 IsActive 顺带兜。
        ///   生产路径不可达（<see cref="Resolve"/> 对 WindowTime 的 NaN/±Inf 直接拒武装 ⇒ 账本产不出这种 state），
        ///   但本函数吃的是「喂进来的 state」⇒ 防御留在最外层，换调用方也不会漏。
        /// </summary>
        public static string BadgeText(SkillEmpowerState state, float now)
        {
            if (!IsActive(state, now)) return "";
            if (!IsFinite(now) || !IsFinite(state.ExpireAt)) return "";
            bool countShown = state.CountLimited && state.Remaining > 0;
            bool timeShown = state.TimeLimited;   // IsActive 已保证 now < ExpireAt 且两者皆有限
            string count = countShown ? "×" + state.Remaining.ToString(CultureInfo.InvariantCulture) : "";
            string time = timeShown
                ? ((int)Math.Ceiling(state.ExpireAt - now)).ToString(CultureInfo.InvariantCulture) + "s"
                : "";
            if (count.Length == 0) return time;
            if (time.Length == 0) return count;
            return count + " " + time;
        }

        /// <summary>有限性判定（NaN/±Inf 皆非有限）。本文件里「脏值」判据统一走它，禁各处分写三段。</summary>
        private static bool IsFinite(float v)
        {
            return !float.IsNaN(v) && !float.IsInfinity(v);
        }

        /// <summary>
        /// 该条目是否该被账本回收（已武装但不再活跃）。账本 <see cref="SkillEmpowerRuntime.Prune"/> 与
        /// 消费路径共用本判据，禁宿主另写一份比较。
        /// </summary>
        public static bool ShouldPrune(SkillEmpowerState state, float now)
        {
            return state.Armed && !IsActive(state, now);
        }

        // ---------------- ④ 次数消费（命中钩子侧，W2b-5b 调用） ----------------

        /// <summary>
        /// 合格攻击**携带载荷**时扣一次窗口次数（设计 §3.2 伪码 (e) 的末步）：
        /// 返回 true = 本次可携带（<paramref name="next"/> = 扣次后的态）；false = 窗口已不活跃/已耗尽（不携带）。
        ///
        /// 计数口径：count 受限 ⇒ Remaining 减 1；所有窗口类型都累加 <see cref="SkillEmpowerState.Triggered"/>，
        /// 达 <see cref="EmpowerBudgetCountCap"/> 即耗尽（下一次 <see cref="IsActive"/> 假、
        /// <see cref="ShouldPrune"/> 真，账本回收）。即「同一窗口最多触发 10 次」与预算同帽（2026-12-22）。
        /// 「到期不退费」在此体现为：本方法只减次数，绝不退魂力/退冷却（本层也不认识费用）。
        /// </summary>
        public static bool Consume(SkillEmpowerState state, float now, out SkillEmpowerState next)
        {
            next = state;
            if (!IsActive(state, now)) return false;
            int remaining = state.CountLimited ? state.Remaining - 1 : state.Remaining;
            next = state.WithConsumed(remaining, state.Triggered + 1);
            return true;
        }

        // ---------------- ④c 冷却写点判据（尘拍板：纯次数型赋能「次数用完才进 CD」） ----------------

        /// <summary>
        /// 施放时是否**推迟写 CD**（尘拍板：「纯次数型（window_type=count）赋能：施放时不写冷却，
        /// 等次数用完那一刻才写完整 CD」）。单源判据，宿主 CastSkill 与耗尽写点共用。
        ///
        /// 口径：仅 <see cref="SkillDefWindowType.Count"/> 且**次数有值**（<see cref="SkillEmpowerSpec.CountLimited"/>
        /// 即 N &gt; 0）⇒ true。为什么必须搭 CountLimited：count 模式 N=0 表示「不限次数」（lint 黄
        /// empower_unlimited_window 已点名），窗口永远不会「次数用完」⇒ 若也推迟就变成永不进 CD（白送强度）。
        /// 其它类型（time / either，哪怕 either 只有次数一边有值）一律 false（照旧施放即进 CD）——
        /// 本批只落地尘拍板的「纯次数型」，不靠推测扩面。
        /// 配置缺失/脏值（<see cref="SkillEmpowerSpec.Openable"/> false）⇒ false（不武装的技维持旧路径）。
        /// </summary>
        public static bool ShouldDeferCooldownOnCast(SkillEmpowerSpec spec)
        {
            return spec.Openable
                && spec.WindowType == SkillDefWindowType.Count
                && spec.CountLimited
                && spec.WindowCount > 0;
        }

        /// <summary>
        /// 计划级薄包装（宿主 CastSkill / 耗尽写点用）：从 <c>plan.Extras.Empower</c> 取赋能块，
        /// 经 <see cref="Resolve(SkillDefEmpowerV3)"/> 再交 <see cref="ShouldDeferCooldownOnCast(SkillEmpowerSpec)"/>。
        /// extras / empower 块缺失（非赋能技）⇒ false。
        /// </summary>
        public static bool ShouldDeferCooldownOnCast(SkillPrimitivePlan plan)
        {
            if (plan == null || plan.Extras == null || plan.Extras.Empower == null) return false;
            return ShouldDeferCooldownOnCast(Resolve(plan.Extras.Empower));
        }

        /// <summary>
        /// <see cref="Consume"/> 返回的「扣次前快照」（<paramref name="consumed"/>）是否代表**这一次把次数扣到 0**
        /// （= 次数用完的那一刻）。宿主（CombatPatches / TerrainBonusPatch / SkillSwingTriggerPatches）
        /// 拿扣前快照调本函数，配合 <see cref="ShouldDeferCooldownOnCast(SkillPrimitivePlan)"/> 决定是否写完整 CD。
        ///
        /// 判据：已武装 ∧ 次数受限（CountLimited）∧（扣前剩余 ≤ 1（本次扣 1 后归 0）**或**扣前已触发 ≥ 硬封-1
        /// （本次触发后 Triggered 达 <see cref="EmpowerBudgetCountCap"/> 硬封 —— 审核 m7：把「达 10 帽耗尽」也焊进此判据，
        /// 否则将来一旦放宽施放闸门（例如允许纯次数窗 Extend 续次数），会出现「达帽耗尽但 Remaining>1 ⇒ 不写 CD」的 CD 缺口）。
        /// 为什么用扣前快照：TryConsume 的唯一公开返回就是「扣前快照」（used = 本次携带/发射的窗口态），
        /// 不在宿主另接一套 out 参数可以保持三个消费路径签名零改动；扣前 Remaining=1 与「扣后 Remaining=0」
        /// 一一对应（<see cref="Consume"/> 每次恰减 1，且 IsActive 已否决 Remaining≤0 的调用）；
        /// 同理扣前 Triggered = cap−1 与「扣后 Triggered = cap（IsActive 首行否决）」一一对应。
        /// 当前纯次数型窗下两条等价（不可达分支），加上后为防闸门将来放宽零行为变化。
        /// </summary>
        public static bool IsFinalCountConsume(SkillEmpowerState consumed)
        {
            return consumed.Armed && consumed.CountLimited
                && (consumed.Remaining <= 1 || consumed.Triggered >= EmpowerBudgetCountCap - 1);
        }

        // ---------------- ④d 施放闸门判据（尘拍板：次数没用完不准再次施放本技能） ----------------

        /// <summary>
        /// 该赋能窗口态是否**阻止本技能再次施放**（尘拍板 2026-12-22：「玩家没消耗完这个技能的次数，
        /// 不准再次施放这个技能；用完次数进 CD，CD 转好才能再次使用」）。
        ///
        /// 纯函数、零状态：宿主（SkillSystem.CastSkill 的施放闸门）只负责按 (owner, skillId) 从两本账本
        /// （命中型 <see cref="SkillEmpowerRuntime"/> / 挥砍触发 <see cref="SkillSwingTriggerRuntime"/>）读出
        /// 同键的窗口态再喂进来（owner 归账本键，本函数只再核一遍 skillId 防串态）。
        ///
        /// 判据（五条全真才拦）：
        /// ① 已武装（<see cref="SkillEmpowerState.Armed"/>）—— 未武装 = 无窗口；
        /// ② 同技能（SkillId 序数全等，空 id 恒不拦）；
        /// ③ 次数受限（<see cref="SkillEmpowerState.CountLimited"/>）—— 纯时间窗没有「次数没用完」这回事；
        /// ④ 还有剩余次数（Remaining &gt; 0）—— Remaining ≤ 0 = 次数已用完（那一刻已写 CD 并由账本回收）；
        /// ⑤ 窗口仍活跃（<see cref="IsActive"/>，先到期者为准 / 脏时钟不续命）。
        ///
        /// 为什么还要 ⑤：账本读口（TryPeek）虽已懒回收过期条目，但本判据是公开纯函数、会被单测/未来调用方
        /// 直接喂「喂进来的 state」；不重判活跃就会把「已过期但还没被回收」的条目当成还挡路（假拒）。
        /// 只对纯次数型赋能生效的那一层（<see cref="ShouldDeferCooldownOnCast(SkillPrimitivePlan)"/>）在宿主闸门里先判。
        /// </summary>
        public static bool IsWindowBlockingRecast(SkillEmpowerState state, string skillId, float now)
        {
            if (!state.Armed) return false;
            if (string.IsNullOrEmpty(skillId)) return false;
            if (!string.Equals(state.SkillId ?? "", skillId, StringComparison.Ordinal)) return false;
            if (!state.CountLimited) return false;
            if (state.Remaining <= 0) return false;
            return IsActive(state, now);
        }

        // ---------------- ⑤ 预算（G28）期望触发次数（W2b-5b 折入行消费） ----------------

        /// <summary>
        /// 预算用的「期望触发次数」= `min(max(N,1), <see cref="EmpowerBudgetCountCap"/>`)`（设计 §3.3 决策 B4）：
        /// · 计数受限（N ≥ 1）⇒ min(N, 10)；
        /// · N=0（不限）或只配时间窗 ⇒ 取帽 10（「不限」在预算里必须有上界，否则白送强度）；
        /// · 未配置 / 脏值（拒绝武装，施放不赋能）⇒ 0（预算这笔强度本来就不存在）。
        /// 算术口径与 <see cref="SkillForgeBudget"/> 的折入行逐字配套（W2b-5b 已接：
        /// `e.Damage += 单发伤害 × 本值`，且**必须**调用本方法而不是照抄公式 —— N=0 时公式给 1、本方法给帽 10）。
        /// </summary>
        public static int BudgetTriggerCount(SkillDefEmpowerV3 config)
        {
            SkillEmpowerSpec spec = Resolve(config);
            if (!spec.Openable) return 0;
            if (!spec.CountLimited) return EmpowerBudgetCountCap;

            int n = spec.WindowCount;
            if (n < 1) n = 1;
            return EffectiveWindowCount(n);
        }

        // ---------------- ⑥ B3 武器过滤（命中钩子侧，W2b-5b） ----------------

        // 判定输入 = 原版 `hit.m_skill`（Skills.SkillType）的整数真值。取证：
        //   E:/tools/dd-backlog/recipe-ilspy/full/Skills.cs:7-33（Valheim 1.0.21）。
        // 为什么不读 `hit.m_weapon`：原版 HitData **没有**这个字段（同一份反编译 HitData.cs:676-724 只有
        //   m_skill / m_ranged / m_itemLevel 等）；而且箭矢落地时玩家可能已换手持，`hit.m_skill` 才是
        //   「这一击用的武器技能」的逐击真值（Attack.cs:968/1129、Projectile.cs:517/650 都写 m_skill）。

        /// <summary>Skills.SkillType.None（0）：无武器语义（环境伤害 / 无技能来源）。</summary>
        public const int WeaponSkillNone = 0;
        /// <summary>Skills.SkillType.Swords（1）：单手剑。</summary>
        public const int WeaponSkillSwords = 1;
        /// <summary>Skills.SkillType.Axes（7）：斧（单/双手）。</summary>
        public const int WeaponSkillAxes = 7;
        /// <summary>Skills.SkillType.Bows（8）：弓（原版把弩也归 Bow 类物品，但技能是 Crossbows）。</summary>
        public const int WeaponSkillBows = 8;
        /// <summary>Skills.SkillType.ElementalMagic（9）：元素法杖（不是近战也不是弓）。</summary>
        public const int WeaponSkillElementalMagic = 9;
        /// <summary>Skills.SkillType.Unarmed（11）：徒手（没有武器 ⇒ 旧三态过滤都不算「有武器的一击」；
        /// 唯一例外 = weapon_filter.skill_types **显式写了 unarmed**（兽武魂爪击通道），见
        /// <see cref="SkillWeaponFilterRules.KindAllows"/>）。</summary>
        public const int WeaponSkillUnarmed = 11;
        /// <summary>Skills.SkillType.Crossbows（14）：弩。</summary>
        public const int WeaponSkillCrossbows = 14;

        /// <summary>
        /// 近战武器技能闭集（设计 §2.2「Core 闭集常量单源」；值 = Skills.SkillType）：
        /// Swords=1 / Knives=2 / Clubs=3（含锤、棍、火把）/ Polearms=4（含长戟 Atgeir）/ Spears=5 /
        /// Axes=7（单双手斧）/ Pickaxes=12（镐）。
        /// 刻意不含：Bows=8 / Crossbows=14（弓弩）、ElementalMagic=9 / BloodMagic=10（法杖）、
        /// Unarmed=11（徒手）、None=0。设计 §2.2 列的 Sword/Knife/Club/Axe/Pickaxe/Spear/Atgeir/Hammer
        /// 逐项落到本表（Atgeir→Polearms、Hammer→Clubs），禁在宿主另写第二份。
        /// </summary>
        private static readonly int[] s_meleeWeaponSkills = { 1, 2, 3, 4, 5, 7, 12 };

        /// <summary>
        /// B3 武器过滤的**唯一判定口径**（设计 §2.2 伪码；宿主/测试/预算都只调这里）：
        /// · <see cref="SkillDefWeaponFilter.BowOnly"/>：Bows / Crossbows（弩在原版属 Bow 类物品，技能单列）；
        /// · <see cref="SkillDefWeaponFilter.MeleeOnly"/>：<see cref="s_meleeWeaponSkills"/> 闭集；
        /// · <see cref="SkillDefWeaponFilter.Any"/>：**有武器**即可 —— 排除 None（无武器语义）与 Unarmed（徒手）；
        ///   但 weapon_filter.skill_types 显式写了 `unarmed` 时徒手放行（兽武魂爪击通道；本薄包装 mask=0 ⇒ 不受影响）；
        /// · 越界枚举：读者面按「不过滤」处理（与 <see cref="WeaponFilterOf"/> 同口径，绝不因为脏枚举打死赋能）。
        /// 批 3 · P1-13 起是**薄包装**：三态判定转调 <see cref="SkillWeaponFilterRules.Match"/>（hands=Any、
        /// 无 skill_types 的退化路径）；越界枚举仍走本函数直判（旧口径：Unarmed 也放行，见既有用例）。
        /// </summary>
        public static bool WeaponQualifies(SkillDefWeaponFilter filter, int attackSkillType)
        {
            switch (filter)
            {
                case SkillDefWeaponFilter.BowOnly:
                case SkillDefWeaponFilter.MeleeOnly:
                case SkillDefWeaponFilter.Any:
                    return SkillWeaponFilterRules.Match(SkillWeaponFilterRules.LegacySpec(filter), attackSkillType, 0);
                default:
                    return true;
            }
        }

        /// <summary>
        /// 批 3 · P1-13：带 hands/skill_types 的快照判定（命中钩子的新主路径）。
        /// 判定单源 = <see cref="SkillWeaponFilterRules.Match"/>（kind ∧ hands ∧ skill_types 三条件 AND）。
        /// </summary>
        public static bool WeaponQualifies(WeaponFilterSpec spec, int attackSkillType, int itemType)
        {
            return SkillWeaponFilterRules.Match(spec, attackSkillType, itemType);
        }

        /// <summary>是否近战武器技能（<see cref="s_meleeWeaponSkills"/> 闭集；单源）。</summary>
        public static bool IsMeleeWeaponSkill(int attackSkillType)
        {
            for (int i = 0; i < s_meleeWeaponSkills.Length; i++)
            {
                if (s_meleeWeaponSkills[i] == attackSkillType) return true;
            }
            return false;
        }

        /// <summary>
        /// 枚举是否在 weapon_filter 闭集内（lint 用）：<c>SkillDefV3Wire.WeaponFilterToWire</c> 对越界枚举
        /// **抛异常**（序列化不静默降级），lint 必须先问这一句再转 wire 名 —— 否则一条脏定义会让整次 lint
        /// 崩掉（W2b-5b 的「武器过滤值域」红就是这条守卫的出口）。
        /// </summary>
        public static bool IsKnownWeaponFilter(SkillDefWeaponFilter filter)
        {
            return filter == SkillDefWeaponFilter.Any
                || filter == SkillDefWeaponFilter.BowOnly
                || filter == SkillDefWeaponFilter.MeleeOnly;
        }

        // ---------------- 内部：溢出安全算术（脏值/极端值不产 NaN/负窗口） ----------------

        private static float SafeAdd(float a, float b)
        {
            float sum = a + b;
            if (float.IsNaN(sum)) return a;
            if (float.IsPositiveInfinity(sum)) return float.MaxValue;
            if (float.IsNegativeInfinity(sum)) return float.MinValue;
            return sum;
        }

        private static int SafeAddCount(int a, int b)
        {
            long sum = (long)a + (long)b;
            if (sum > int.MaxValue) return int.MaxValue;
            if (sum < 0) return int.MaxValue;   // 理论不可达（两侧均非负）；保守按「很多次」处理而非负数
            return (int)sum;
        }
    }

    /// <summary>
    /// B4 attack_payload 旁表（加载期全量重建 + 施放期一次字典查询），与 G41 真身变体旁表
    /// （<see cref="SkillTrueBodyVariantRegistry"/>）、W2b-3 空放旁表（`SkillEmptyCastRegistry`，随 R2 机制删）**同源同批同链**：
    /// （原并列的 W2b-4 段覆盖旁表已随 legacy 退役批·R2 机制删整类删除，故从本清单摘除。）
    /// 表内容 = 主定义 skillId → 「只含 attack_payload 那一个效果块」的执行计划。
    ///
    /// 为什么要一张表而不是在命中时现编译：本仓铁律「加载期合成 + 施放期选择，禁运行时重编译」
    /// （G41/B2/B8 同一条）。攻击钩子在每次命中时跑，现编译既慢又可能失败在战斗中途。
    /// 合成走**同一条**降型/校验链：<see cref="SkillDefV3Downcast.ToActiveRowV2"/> → 只换 row.Payloads
    /// → <see cref="SkillPrimitivePlan.TryCompile"/>（白名单/值域/必需键与主计划完全同一条，零第二份校验）。
    ///
    /// 只登记 `Delivery == Empower` 的定义：别的投送挂了 empower 块是无意义配置，不得劫持本表
    /// （与池接受面同口径地窄，不放宽）。
    /// </summary>
    public static class SkillEmpowerPayloadRegistry
    {
        private static readonly Dictionary<string, SkillPrimitivePlan> s_payloads =
            new Dictionary<string, SkillPrimitivePlan>(StringComparer.Ordinal);

        /// <summary>
        /// melee-empower-qi S2（S5a 恢复）：`attack_payload = launch_projectile` 的**弹体子伤害计划**旁表（spec §3.1.3/§3.1.4）。
        /// 与 <see cref="s_payloads"/> **同生命周期**：加载期 Register 一并重建、Clear 一并作废
        /// （定义重载/换世界不会留下旧子计划）。为什么不在命中时现编译：命中钩子在战斗热路上，
        /// 而且合成失败必须**在加载期**就报成构建诊断（fail-fast），不能等到玩家挥刀那一刻才静默失效。
        /// </summary>
        private static readonly Dictionary<string, SkillPrimitivePlan> s_launchChildren =
            new Dictionary<string, SkillPrimitivePlan>(StringComparer.Ordinal);

        /// <summary>已注册的 attack_payload 计划条数（审计/测试）。</summary>
        public static int Count
        {
            get { return s_payloads.Count; }
        }

        /// <summary>已注册的 launch 子伤害计划条数（审计/测试；与 <see cref="Count"/> 同链）。</summary>
        public static int LaunchChildCount
        {
            get { return s_launchChildren.Count; }
        }

        /// <summary>全清（定义库清空 / 重载失败回落路径用；与变体/空放/段三张旁表同链）。</summary>
        public static void Clear()
        {
            s_payloads.Clear();
            s_launchChildren.Clear();
        }

        /// <summary>
        /// 按主定义 skillId 查 `launch_projectile` 的**子伤害计划**（未注册 ⇒ false = 该块不发射）。
        /// 只有「赋能武装确有 launch 载荷」时才有条目（入表时机见 <see cref="Register"/>）。
        /// </summary>
        public static bool TryGetLaunchChild(string skillId, out SkillPrimitivePlan launchChildPlan)
        {
            launchChildPlan = null;
            if (string.IsNullOrEmpty(skillId)) return false;
            return s_launchChildren.TryGetValue(skillId, out launchChildPlan) && launchChildPlan != null;
        }

        /// <summary>按主定义 skillId 查 attack_payload 计划（未注册 ⇒ false = 不赋能）。</summary>
        public static bool TryGet(string skillId, out SkillPrimitivePlan payloadPlan)
        {
            payloadPlan = null;
            if (string.IsNullOrEmpty(skillId)) return false;
            return s_payloads.TryGetValue(skillId, out payloadPlan) && payloadPlan != null;
        }

        /// <summary>
        /// 施放期查表（宿主 runner 的 empower case 用）：无该 id ⇒ 返回 null（**不**回落主计划 ——
        /// 主计划不是攻击载荷载体，回落会把「整发技能载荷」当成每次普攻的附加物，方向错误）。
        /// </summary>
        public static SkillPrimitivePlan PlanOf(string skillId)
        {
            SkillPrimitivePlan plan;
            return TryGet(skillId, out plan) ? plan : null;
        }

        /// <summary>
        /// 加载期全量重建（设计 §3.2 伪码 (a)）：每次先清旁表再装（定义库删掉的技不能靠旧计划继续赋能）。
        /// 逐条：**非 empower 投送**（`Delivery != SkillDelivery.Empower`）→ 跳过 —— 这是本层唯一的形态判据；
        /// `enabled=false` / `acquire_mode=manual` / lint 红 / 重复等**池级拒收不在这里重判**，由上游
        /// <paramref name="acceptedSkillIds"/>（`built.Plans` 的 SkillId）过滤，本层只吃过滤结果；
        /// empower 块缺 attack_payload → 诊断（不进表）；
        /// 合成/编译失败 → 中文诊断（含 skill_id，不静默）。
        /// <paramref name="acceptedSkillIds"/> = 抽签池接受面的 id 集合（宿主由 built.Plans 的 SkillId 重建，
        /// Build 8 道门之后）——旁表只装池接受的 id；同批重复 id 与池同口径「保留第一份」。
        /// 参数为 null 时不过滤（xUnit 直测旁表语义）。返回注册条数。
        /// </summary>
        public static int Register(
            IEnumerable<SkillDefV3> defs,
            ICollection<string> diagnostics,
            ICollection<string> acceptedSkillIds = null)
        {
            s_payloads.Clear();
            s_launchChildren.Clear();
            if (defs == null) return 0;

            int applied = 0;
            var processed = new HashSet<string>(StringComparer.Ordinal);
            foreach (SkillDefV3 def in defs)
            {
                if (def == null || string.IsNullOrEmpty(def.SkillId)) continue;
                if (def.Delivery != SkillDelivery.Empower) continue;
                if (acceptedSkillIds != null && !acceptedSkillIds.Contains(def.SkillId)) continue;

                if (!processed.Add(def.SkillId))
                {
                    // 同批重复 id：抽签池 Build 只收第一份，旁表同口径（防池与旁表分叉）
                    AddDiagnostic(diagnostics, def.SkillId,
                        "同批重复定义，其 attack_payload 计划被忽略（抽签池只收第一份，旁表同口径）");
                    continue;
                }

                SkillDefEmpowerV3 empower = def.Empower;
                if (empower == null || empower.AttackPayload == null)
                {
                    // 瞄准型（P2 小机制片 B）：声明了 `homing` 的窗口本身合法 —— 它的携带物是**弹道追踪**，
                    // 不是命中载荷 ⇒ 不进旁表（旁表只存 attack_payload 计划）但**不出诊断**（不是问题）。
                    if (empower != null && SkillEmpowerRules.Resolve(empower).HasCarrier) continue;
                    // 空赋能（无载荷也无追踪）：不进表 ⇒ runner 不武装 ⇒ 施放退化为「只播表现、无任何效果」。
                    // 面向作者的 lint 红（empower_no_payload）已实装（W2b-5b），这里只如实说一句，不静默。
                    AddDiagnostic(diagnostics, def.SkillId,
                        "delivery=empower 但 empower.attack_payload 为空，不注册攻击载荷计划（施放不会赋能）");
                    continue;
                }

                SkillPrimitivePlan plan;
                string error;
                if (!TryCompilePayloadPlan(def, empower.AttackPayload, out plan, out error))
                {
                    AddDiagnostic(diagnostics, def.SkillId, "attack_payload 计划编译失败：" + error);
                    continue;
                }
                if (plan == null)
                {
                    AddDiagnostic(diagnostics, def.SkillId, "attack_payload 计划编译结果为空，跳过");
                    continue;
                }

                // melee-empower-qi S2（spec §3.1.3/§3.1.4；S5a 恢复）：attack_payload = launch_projectile 时，
                // 除载体计划外还要**预编译弹体子伤害计划**；编译失败 ⇒ 诊断行 + 整条不注册
                // （fail-fast，仿上面既有链 —— 不注册载体 = 该赋能武装即被拒）。
                SkillPrimitivePlan launchChild = null;
                if (empower.AttackPayload.Kind == SkillPayloadKind.LaunchProjectile)
                {
                    string launchError;
                    if (!TryCompileLaunchChildPlan(def, empower.AttackPayload, out launchChild, out launchError))
                    {
                        AddDiagnostic(diagnostics, def.SkillId,
                            "launch_projectile 子伤害计划编译失败（该赋能不注册，剑气不会发射）：" + launchError);
                        continue;
                    }
                }

                s_payloads[def.SkillId] = plan;
                if (launchChild != null) s_launchChildren[def.SkillId] = launchChild;
                applied++;
            }
            return applied;
        }

        /// <summary>
        /// 单载荷计划合成（禁第二份克隆器 / 禁第二份校验）：走**同一条**降型链
        /// <see cref="SkillDefV3Downcast.ToActiveRowV2"/> 拿到主定义的 17 列行，只把 <c>row.Payloads</c>
        /// 换成「仅 attack_payload 一项」，再用 <see cref="SkillRuntimeExtras.Capture"/> 承接 17 列之外字段
        /// （**保留** Extras.Empower / Modifiers ⇒ W2b-5b 的 G18 乘区与武器过滤照旧可读）
        /// → <see cref="SkillPrimitivePlan.TryCompile"/>。
        /// （原先「与段覆盖旁表的 plan 合成同构」这条对照已随 G42 段机制删除作废。）
        /// </summary>
        private static bool TryCompilePayloadPlan(
            SkillDefV3 def,
            SkillDefPayloadV3 attackPayload,
            out SkillPrimitivePlan plan,
            out string error)
        {
            plan = null;
            error = null;

            ActiveSkillRowV2 row;
            if (!SkillDefV3Downcast.ToActiveRowV2(def, out row, out error)) return false;
            if (row == null)
            {
                error = "降型行为空";
                return false;
            }

            row.Payloads = new List<SkillPayloadSpec>(1)
            {
                new SkillPayloadSpec(attackPayload.Kind, SkillDefV3ParamCodec.ToParamMap(attackPayload.Params), "", attackPayload.Condition, attackPayload.Timing)
            };

            // 载体计划的投送位取 Instant + 空投送参数：
            //   · 本计划**不是一次投送**（永远不会被 CastSkill 施放），它只是给命中钩子当载荷容器，
            //     由 ExecutePayloads(ctx, 目标, 点, 1f) 直接读 Payloads —— 投送位对执行无意义；
            //   · 保留主定义的 delivery=empower 也会让「旁表能不能建」耦合到别的模块的成败：开闸前它确实
            //     过不了语法层（f7f257b 之前 switch 没有 empower 分支），开闸后虽然能过，但载体本来就不该
            //     携带任何一个真实投送形态的语义（empower 的投送位在本文件里零消费）；
            //   · Instant 的契约就是「不消费任何投送参数」，因此同时把 DeliveryParams 清空（否则遗留键会被拒）；
            //   · 结论：本选择**与编译门开不开无关**（f7f257b 开闸后仍不变），只表达「这是个载荷容器」。
            row.Delivery = SkillDelivery.Instant;
            row.DeliveryParams = SkillParamMap.Empty;

            SkillRuntimeExtras extras = SkillRuntimeExtras.Capture(def);
            return SkillPrimitivePlan.TryCompile(row, extras, out plan, out error);
        }

        /// <summary>
        /// melee-empower-qi S2（S5a 恢复）：`launch_projectile` 的**弹体子伤害计划**编译（spec §3.1.4）。
        /// 合成与编译全部委托 Core <see cref="SkillLaunchPlanRules.TryCompileChildPlan"/>（同一白名单/同一条编译链），
        /// 本方法只做两件宿主/加载期的事：① 把 V3 定义降型成主定义承接位（DmgScale/Extras 的来源）；
        /// ② 把 attack_payload 的参数原文交给合成器（伤害键从它逐键复制）。
        /// </summary>
        private static bool TryCompileLaunchChildPlan(
            SkillDefV3 def,
            SkillDefPayloadV3 attackPayload,
            out SkillPrimitivePlan plan,
            out string error)
        {
            plan = null;
            error = null;

            ActiveSkillRowV2 row;
            if (!SkillDefV3Downcast.ToActiveRowV2(def, out row, out error)) return false;
            if (row == null)
            {
                error = "降型行为空";
                return false;
            }

            SkillParamMap raw = SkillDefV3ParamCodec.ToParamMap(attackPayload.Params);
            SkillLaunchParams launch = SkillLaunchParams.Parse(raw);
            SkillRuntimeExtras extras = SkillRuntimeExtras.Capture(def);
            return SkillLaunchPlanRules.TryCompileChildPlan(launch, raw, row, extras, out plan, out error);
        }

        private static void AddDiagnostic(ICollection<string> diagnostics, string skillId, string message)
        {
            if (diagnostics == null) return;
            diagnostics.Add("[EmpowerPlan] " + skillId + "：" + message);
        }
    }
}
