using System;
using System.Globalization;

namespace DouluoDalu
{
    // ============================================================================================
    // 真身攻击模板 P2 · 危险旗标快照与判据（**唯一真源**，纯 Core 零 Unity）。
    //
    // 要解决的问题：P2 执行链把怪物那件隐形武器的 `Attack` 原样交给原版判定（`StartWithoutAnimation`），
    // 于是原版 `OnAttackTrigger`（`Attack.cs:607-662`）里所有「对**施法者**生效」的分支也会对**玩家**生效：
    //   · `m_toggleFlying`   → 玩家被强制起飞/降落（:633-643）；
    //   · `m_selfDamage > 0` → 玩家真掉血（:648-653，构造 HitData 走 `Character.Damage`）；
    //   · `m_consumeItem`    → 消耗/卸下那件武器（:654-657，`ConsumeItem`（:664）里 `UnequipItem` + `RemoveItem`）；
    //   · `m_requiresReload` → 玩家被置「未装填」（:658-661，`ResetLoadedWeapon`）；
    //   · `m_attach` / `m_loopingAttack` / `m_attackKillsSelf` → 判定链里的黏附/循环/自杀分支；
    //   · `m_projectileBursts != 1` → 只置 `m_projectileAttackStarted`，逐发靠 `Attack.Update` 推进，而克隆
    //     永不进 Update ⇒ **一发都不发**（静默空招）；
    //   · `m_ammoType` 非空 ⇒ `UseAmmo` 要真箭（玩家没箭时整招被 `OnAttackTrigger` 首行挡掉）。
    // 这些旗标**不是**「数据脏」，而是「这条招在玩家身上语义会变」。P2 只做只读探针（`dd_atkflags`）把它们
    // 逐招列出来，是否剔除/改写留 P3 决策 —— 所以判据必须**单一真源**且可离线测（本文件）。
    //
    // 本文件只吃布尔/数值事实，不碰 UnityEngine：宿主 `BeastAttackFlagsProbe` 负责从 `Attack` 抄字段。
    // ============================================================================================

    /// <summary>
    /// 一条主手招（`m_shared.m_attack`）的旗标快照。字段名与反编译 `Attack.cs` / `ItemData.SharedData`
    /// **一一对应**（改名会在宿主赋值点编译期暴露，禁反射）：
    /// <list type="bullet">
    /// <item><c>m_projectileBursts</c>（:238）/ <c>m_bowDraw</c>（:157）/ <c>m_attackOriginJoint</c>（:123）—— `Attack.cs`；</item>
    /// <item><c>m_attach</c> / <c>m_loopingAttack</c> / <c>m_consumeItem</c> / <c>m_requiresReload</c> /
    ///   <c>m_toggleFlying</c> / <c>m_attackKillsSelf</c> / <c>m_harvest</c> / <c>m_snowShovel</c> —— `Attack.cs` 同名字段；</item>
    /// <item><c>m_selfDamage</c>（int）/ <c>m_attackEitr</c> / <c>m_attackHealth</c> / <c>m_attackStamina</c>（float）—— 同上；</item>
    /// <item><c>m_ammoType</c> —— **不在 `Attack` 上**，它是武器共享数据 `ItemData.SharedData.m_ammoType`
    ///   （`ItemDrop.cs:282`）⇒ 宿主必须从 `weapon.m_shared` 取，不许从 `Attack` 猜。</item>
    /// </list>
    /// </summary>
    public sealed class MonsterAttackFlags
    {
        /// <summary>`Attack.m_projectileBursts`（int，默认 1；≠1 ⇒ 克隆路径一发都不发）。</summary>
        public int ProjectileBursts = 1;

        /// <summary>`Attack.m_bowDraw`（bool）。</summary>
        public bool BowDraw;

        /// <summary>`ItemData.SharedData.m_ammoType`（string，默认 ""；非空 ⇒ 要耗真箭）。</summary>
        public string AmmoType = "";

        /// <summary>`Attack.m_attach`（bool）。</summary>
        public bool Attach;

        /// <summary>`Attack.m_loopingAttack`（bool）。</summary>
        public bool Looping;

        /// <summary>`Attack.m_attackKillsSelf`（bool）。</summary>
        public bool KillsSelf;

        /// <summary>`Attack.m_selfDamage`（int，默认 0；&gt;0 ⇒ 施法者真掉血）。</summary>
        public int SelfDamage;

        /// <summary>`Attack.m_consumeItem`（bool）。</summary>
        public bool ConsumeItem;

        /// <summary>`Attack.m_requiresReload`（bool）。</summary>
        public bool RequiresReload;

        /// <summary>`Attack.m_toggleFlying`（bool）。</summary>
        public bool ToggleFlying;

        /// <summary>`Attack.m_attackEitr`（float）。</summary>
        public float AttackEitr;

        /// <summary>`Attack.m_attackHealth`（float）。</summary>
        public float AttackHealth;

        /// <summary>`Attack.m_attackStamina`（float，默认 20）。</summary>
        public float AttackStamina;

        /// <summary>`Attack.m_harvest`（bool）。</summary>
        public bool Harvest;

        /// <summary>`Attack.m_snowShovel`（bool，**原版默认 true** ⇒ 绝大多数招都会显示 snow=true，属正常值）。</summary>
        public bool SnowShovel = true;

        /// <summary>`Attack.m_attackOriginJoint`（string，默认 ""；空 ⇒ 探针显示 `joint=none`）。</summary>
        public string OriginJoint = "";
    }

    /// <summary>
    /// 危险旗标判据与探针文本（纯函数；宿主 `dd_atkflags` 与 xUnit 共用同一份，禁第二份判据）。
    /// </summary>
    public static class MonsterAttackFlagsRules
    {
        /// <summary>
        /// 「这条招在玩家身上语义会变」= 危险。命中任意一条即 true（判据集合按 P2-R1 工单逐条列，禁自行增删）：
        /// killSelf / attach / loop / selfDmg&gt;0 / consume / reload / toggleFly / bursts≠1 / ammoType 非空 /
        /// eitr&gt;0 / hp&gt;0。
        /// <para>**刻意不算危险**：`m_bowDraw`（只是拉弓动画开关，走 `StartDraw` 才有语义，我们不调）、
        /// `m_harvest`（收割判定由 `m_harvestRayMask` 驱动，掩码已补齐 ⇒ 行为与原版一致）、
        /// `m_snowShovel`（原版默认 true，等于「人人都是 true」，当危险标志会让 90% 的招都变红 = 噪声）、
        /// `m_attackStamina`（我们根本不走 `Attack.Start` 的耐力/魂力扣费）、`m_attackOriginJoint`（只影响
        /// 射线起点骨骼名，读不到就退回角色中心，无副作用）。</para>
        /// </summary>
        public static bool IsDangerous(MonsterAttackFlags f)
        {
            if (f == null) return false;
            return f.KillsSelf
                || f.Attach
                || f.Looping
                || f.SelfDamage > 0
                || f.ConsumeItem
                || f.RequiresReload
                || f.ToggleFlying
                || f.ProjectileBursts != 1
                || !string.IsNullOrEmpty(f.AmmoType)
                || f.AttackEitr > 0f
                || f.AttackHealth > 0f;
        }

        /// <summary>探针第 2 行（bursts → selfDmg）。格式逐字对应工单样例，禁改分隔符（bridge/grep 按它解析）。
        /// <para>`ammo` 空值渲染成 `ammo=`（**不加 none**）——这是工单样例的原样口径；只有 `joint` 才用 `none`。</para></summary>
        public static string LineBursts(MonsterAttackFlags f)
        {
            if (f == null) return "";
            return "bursts=" + f.ProjectileBursts.ToString(CultureInfo.InvariantCulture)
                + " bowDraw=" + Bool(f.BowDraw)
                + " ammo=" + (f.AmmoType ?? "")
                + " attach=" + Bool(f.Attach)
                + " loop=" + Bool(f.Looping)
                + " killSelf=" + Bool(f.KillsSelf)
                + " selfDmg=" + f.SelfDamage.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>探针第 3 行（consume → joint）。</summary>
        public static string LineCost(MonsterAttackFlags f)
        {
            if (f == null) return "";
            return "consume=" + Bool(f.ConsumeItem)
                + " reload=" + Bool(f.RequiresReload)
                + " toggleFly=" + Bool(f.ToggleFlying)
                + " eitr=" + Num(f.AttackEitr)
                + " hp=" + Num(f.AttackHealth)
                + " stam=" + Num(f.AttackStamina)
                + " harvest=" + Bool(f.Harvest)
                + " snow=" + Bool(f.SnowShovel)
                + " joint=" + Text(f.OriginJoint);
        }

        /// <summary>危险追加串（工单要求：该行末尾追加 ` ⚠DANGER`，便于 grep；非危险返回空串）。</summary>
        public static string DangerSuffix(bool dangerous)
        {
            return dangerous ? " ⚠DANGER" : "";
        }

        /// <summary>`true`/`false`（小写，与原版 `bool.ToString()` 之外的 CJK 日志口径统一）。</summary>
        private static string Bool(bool v) { return v ? "true" : "false"; }

        /// <summary>字符串字段：空/未设置显示 `none`（`joint=` 后面空一片时肉眼与 grep 都难读）。</summary>
        private static string Text(string v) { return string.IsNullOrEmpty(v) ? "none" : v; }

        /// <summary>数值：最多两位小数、去尾零（`0` / `20` / `0.5`），invariant（日志跨 region 稳定）。</summary>
        private static string Num(float v) { return v.ToString("0.##", CultureInfo.InvariantCulture); }
    }
}
