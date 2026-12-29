using System;

namespace DouluoDalu
{
    /// <summary>
    /// 次数型核销的**触发维**（机制补齐波 · 批 1 · M5 / P0-7）。
    ///
    /// 语义：一个 <see cref="StatusLedger"/> 条目若带 <c>Charges</c>（次数型），它的「一次」必须挂在
    /// **一个明确的事件**上；<see cref="SkillChargeRules.TriggerOf(StatusStat)"/> 就是「哪一维 stat 挂在哪个事件」
    /// 的唯一真源。宿主侧每个消费点只准消费**本维**的 stat（判定走
    /// <see cref="SkillChargeRules.ShouldConsume(StatusStat, SkillChargeTrigger)"/>，禁各处硬编码 stat 名单）。
    /// </summary>
    public enum SkillChargeTrigger
    {
        /// <summary>没有消费点（该 stat 配了 <c>attack_charges</c> 也永远不会扣 —— lint 黄 <c>charges_without_consumer</c>）。</summary>
        None = 0,

        /// <summary>出伤事件：本地玩家的一次**伤害结算**（命中才进 <c>Character.Damage</c>，挥空不扣）。</summary>
        OutgoingAttack = 1,

        /// <summary>受击事件：本地玩家的一次受击，**减伤写回之后**核销（顺序是命门，见 CombatPatches）。</summary>
        IncomingHit = 2,

        /// <summary>体力真实扣减（原版 <c>Player.UseStamina</c> 入口；奔跑/跳跃/游泳同样算一次）。</summary>
        StaminaSpend = 3,

        /// <summary>魂力真实扣减（<c>SkillSystem.SpendSpirit</c> 计价口；施法/引导/魂力箭同样算一次）。</summary>
        SpiritSpend = 4,

        /// <summary>格挡/弹反（既有 <c>CombatPipeline</c> 的必弹反分支）。</summary>
        Block = 5,

        /// <summary>致死拦截（既有 <c>DeathWardRules</c> 护印）。</summary>
        Lethal = 6,

        /// <summary>开火事件（批 3 · P1-3）：本地玩家的弩门每发开火（含脱靶——门在释放口而非命中口）。</summary>
        ShotFired = 7
    }

    /// <summary>
    /// 次数型核销纯规则单源（机制补齐波 · 批 1 · M5 / P0-7）。**零 Unity 依赖**：
    /// Core 与宿主只准转调本类，禁第二份「stat → 事件」表、禁第二份「旧三 stat」名单。
    ///
    /// <para>
    /// 三张表（合起来就是本波的契约）：
    /// ① <see cref="TriggerOf(StatusStat)"/>：stat → 唯一触发维（每 stat 一个消费点）；
    /// ② <see cref="IsLegacyChargeStat(StatusStat)"/>：M5 之前就按次数结算的三 stat 闭集
    ///   （`counter_attack` / `next_attack_pct` / `death_ward`）；原含 `parry` 共四支，
    ///   2026-12-10 积分-d 移出（见下方方法注 2026-12-10 段）。基线定义不写
    ///   <c>attack_charges</c> ⇒ 只有这三支仍按 `max_stacks` 设次数，逐位旧行为；
    /// ③ <see cref="TryConsumeFor"/>：宿主消费点的唯一核销调用（校验「本维归属」后再扣 1 次）。
    /// </para>
    ///
    /// <para>
    /// 消费语义（规格 §5.3 定档）：**次数即层数、用完即移除、每次按原值结算** ——
    /// <see cref="StatusEntry.EffectiveValue"/> 对次数型条目恒取 <see cref="StatusEntry.Value"/>（不吃 `Stacks` 乘区），
    /// <see cref="StatusEntry.Charges"/> 是唯一计数器；`max_stacks` 对次数型条目只剩 HUD 层数观感。
    /// 重施沿账本现状「取 max」（value 取大、次数取大、到期取更晚，不叠加、不补满超额）。
    /// </para>
    /// </summary>
    public static class SkillChargeRules
    {
        /// <summary>
        /// stat → 唯一触发维。**每 stat 一个消费点**（同一维内多 stat 可共用同一宿主行，例如两个受击减伤
        /// 都在 `PatchCombatVictimDefense` 的减伤写回之后核销）。
        /// 表外（含 <see cref="StatusStat.MoveSpeedPct"/>、<see cref="StatusStat.CritDamagePct"/> 等）
        /// ⇒ <see cref="SkillChargeTrigger.None"/>：写了 <c>attack_charges</c> 也永远不会被扣，必须黄字说清。
        /// </summary>
        public static SkillChargeTrigger TriggerOf(StatusStat stat)
        {
            switch (stat)
            {
                // ---- 出伤事件：本地玩家为攻击者的 Character.Damage（伤害结算一次 = 一次） ----
                case StatusStat.NextAttackPct:
                case StatusStat.CritChancePct:
                case StatusStat.AttackSpeedPct:
                case StatusStat.DamagePct:
                // P0-3（元素转换，次数型）：`attack_charges` = 「接下来 N 次普攻都转换」。
                // 两个 stat 同挂本维 —— pct 与 type 必须**同步扣次**：只扣 pct 会留下一枚孤立的 type 条目
                //（转换已失效但 HUD 还挂着「转冰」），与「一条转换 = 一对条目」的口径相背。
                // 宿主消费点 = `PatchCombatAttackScale` 的攻击前缀（转换算完之后同段核销）。
                case StatusStat.DamageConvertPct:
                case StatusStat.DamageConvertType:
                    return SkillChargeTrigger.OutgoingAttack;

                // ---- 受击事件：受击 owner 端减伤写回之后（两 stat 共用同一行） ----
                case StatusStat.DamageTakenPct:
                case StatusStat.DamageTakenFlat:
                    return SkillChargeTrigger.IncomingHit;

                // C 波 · S3 · C8（闪身步）：一次性免伤层——同属「一次受击 = 一层」的 IncomingHit 维，
                // 但**消费点在防御管道内部**（CombatPipeline 步骤 0.5，与 DamageTakenPct/Flat 的宿主行不同行）：
                // 免疫层必须在固定减伤之前裁决（否则 flat 先吃掉一半伤害再扣层，作者的「免一次」就白扣了）。
                case StatusStat.HitImmune:
                    return SkillChargeTrigger.IncomingHit;

                // ---- 体力真实扣减（原版 UseStamina 入口） ----
                case StatusStat.StaminaCostPct:
                    return SkillChargeTrigger.StaminaSpend;

                // ---- 出伤事件（缺口清账波 3） ----
                // `attack_stamina_cost_pct` 的 `attack_charges` = 「接下来 N 次攻击都吃折扣」。
                // **挂出伤维而不是 StaminaSpend**：折扣本身在 UseStamina 生效（奔跑/跳跃也会吃），
                // 但次数只应该被「攻击」消耗 ⇒ 核销点放 `CombatPatches` 的出伤结算维
                //（与 next_attack_pct / attack_speed_pct 同处同口径），这与 `stamina_cost_pct`（挂真实体力扣减）
                // 是两个不同的语义，禁合并。
                case StatusStat.AttackStaminaCostPct:
                    return SkillChargeTrigger.OutgoingAttack;

                // ---- 魂力真实扣减（SkillSystem.SpendSpirit，不是体力口） ----
                case StatusStat.SpiritCostPct:
                    return SkillChargeTrigger.SpiritSpend;

                // ---- 格挡/弹反（既有必弹反分支） ----
                case StatusStat.Parry:
                case StatusStat.CounterAttack:
                // C 波 · S1 · C10：弹反点的眩晕秒数——与 Parry 同一事件（一次弹反 = 一层），
                // 所以同挂 Block 维（宿主同一个 parried 分支里核销，禁另开触发维）。
                case StatusStat.BlockStun:
                    return SkillChargeTrigger.Block;

                // ---- 致死拦截（既有护印） ----
                case StatusStat.DeathWard:
                    return SkillChargeTrigger.Lethal;

                // ---- 开火事件（批 3 · P1-3）：弩门每发开火（SkillSystem.PatchSoulAttackGate 唯一消费点） ----
                case StatusStat.AttackIntervalPct:
                    return SkillChargeTrigger.ShotFired;

                default:
                    return SkillChargeTrigger.None;
            }
        }

        /// <summary>该 stat 有没有真正的消费点（lint 黄 <c>charges_without_consumer</c> 的判据单源）。</summary>
        public static bool HasConsumer(StatusStat stat)
        {
            return TriggerOf(stat) != SkillChargeTrigger.None;
        }

        /// <summary>
        /// 该 stat 是否应当由 <paramref name="trigger"/> 这一维的事件核销。
        /// 宿主消费点用它做**归属自检**：若将来把某个 stat 改挂到别的维，旧站点会静默停手（而不是
        /// 继续在错误的事件上扣次），由用例/源码锁把漂移暴露出来。
        /// </summary>
        public static bool ShouldConsume(StatusStat stat, SkillChargeTrigger trigger)
        {
            if (trigger == SkillChargeTrigger.None) return false;
            return TriggerOf(stat) == trigger;
        }

        /// <summary>
        /// M5 之前就按次数结算的三 stat 闭集（`counter_attack` / `next_attack_pct` / `death_ward`）。
        /// 它们**不写** <c>attack_charges</c> 也按 `max_stacks` 设次数 —— 这是逐位兼容旧定义的唯一来源，
        /// 名单从宿主 `SkillPayloadExecutor` 硬编码下沉到这里（规格 §5.4-4「旧三 stat 集合下沉 Core 单源」）。
        ///
        /// <para>**2026-12-10 积分-d 单 1a：`parry` 已移出本闭集**。它现在分两种形态：
        /// 写了 `attack_charges` ⇒ 次数型（`attackCharges &gt; 0` 优先于闭集，逐位旧行为）；
        /// 不写 ⇒ duration 期间**每次格挡都弹反**（门槛改读 `StatusLedger.HasActiveStat`）。
        /// 注意：本谓词全仓仍**只有宿主一处调用**（`SkillPayloadExecutor`），计价分支直接读 `attack_charges` 键，
        /// **禁新增第二处调用**（源码锁见 `SkillChargeRulesTests.SourceLock_…`）。</para>
        /// </summary>
        public static bool IsLegacyChargeStat(StatusStat stat)
        {
            return stat == StatusStat.CounterAttack
                || stat == StatusStat.NextAttackPct
                || stat == StatusStat.DeathWard;
        }

        /// <summary>
        /// 「charge-only stat」（C 波 · S5 · C5 新增，规格 §5.3-4）：该 stat 的**全部语义都只在次数里**，
        /// <see cref="StatusEntry.Value"/> 不参与任何加成/结算（值恒 1，纯粹是「还剩几层」）。
        ///
        /// <para>**为什么需要这一条**：跨端施加队友 buff 的唯一既有通道 <c>DdApplyAllyBuff</c> 的包体
        /// （`stat / value / duration / maxStacks / displayName / sourceLabel / sourceKey`）**不带 Charges** ⇒
        /// 原样给队友挂 <see cref="StatusStat.HitImmune"/> 会得到一条 `Charges=0` 的非次数型条目，
        /// `HasActiveCharge` 恒 false ⇒ 队友那层**静默不生效**（不崩、不报错）。
        /// C5 的解法是收端用**包内已有的 `maxStacks`** 派生 `Charges`（不改包布局、不加 RPC）——
        /// 而「哪些 stat 可以这样派生」必须有一个单源白名单，就是本谓词：
        /// 只有「值无意义、次数即全部」的 stat 才允许把 `maxStacks` 读成次数；
        /// 对 `move_speed_pct` / `shield_hp` 这类**值有意义**的 stat 派生次数，会把「层数」偷偷变成「可核销次数」，
        /// 行为直接变形（规格 §5.8 R4 的误伤风险）。</para>
        ///
        /// <para>白名单**刻意只含 <see cref="StatusStat.HitImmune"/>**：
        /// <see cref="StatusStat.DeathWard"/> 同属「值无意义」族但不在本波范围（它的跨端次数语义另案，
        /// 规格 §5.3-4 明文「本波 = HitImmune」）；<see cref="StatusStat.CounterAttack"/> 等旧三 stat 走
        /// <see cref="IsLegacyChargeStat"/> 的本端 `max_stacks` 口径，跨端仍按 B6 裁决丢失次数
        /// （`parry` 自 2026-12-10 起不再走本端 max_stacks，而是 duration 窗口 + 显式 `attack_charges`）。</para>
        /// </summary>
        public static bool IsChargeOnlyStat(StatusStat stat)
        {
            return stat == StatusStat.HitImmune;
        }

        /// <summary>
        /// 宿主消费点的唯一核销入口：先校验「本 stat 的表归属 == <paramref name="trigger"/>」，再扣 1 次。
        /// 返回是否真的扣掉了一次（无次数型条目 / 归属不符 / 账本为 null ⇒ false），
        /// 供调用方决定是否要额外重算（例如攻速最后一次用尽后回落动画速度）。
        /// </summary>
        public static bool TryConsumeFor(StatusLedger ledger, StatusStat stat, SkillChargeTrigger trigger, float now)
        {
            if (ledger == null) return false;
            if (!ShouldConsume(stat, trigger)) return false;
            return ledger.TryConsumeCharge(stat, now, out _);
        }
    }
}
