using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    /// <summary>
    /// 技能**能力位**（[Flags]）：一条主动魂技「有哪些能力」，由运行时计划层读出。
    ///
    /// 门禁只读 <see cref="Damage"/> | <see cref="Empower"/> 两位，其余位是登记/展示面的分类（见
    /// <see cref="SkillCastCapabilityRules"/> 头注释的分工表）。位值一旦落地就是**语义契约**：
    /// 门禁、HUD、审计脚本都按位取值，追加只能往 128 之后加，禁改既有数值。
    /// </summary>
    [Flags]
    public enum SkillCapability
    {
        /// <summary>无能力位（防御性缺省；正常分类不会返回它，除非计划为 null）。</summary>
        None = 0,

        /// <summary>伤害位：四条伤害通道任一命中（见 <see cref="SkillCastCapabilityRules"/> §伤害四通道）。</summary>
        Damage = 1,

        /// <summary>赋能位：`delivery == empower`（窗口内每次合格攻击携带 attack_payload，施放当时不发射）。</summary>
        Empower = 2,

        /// <summary>位移位：`delivery == dash_move` 或 `special_handler == special_traversal`。</summary>
        Move = 4,

        /// <summary>治疗位（**预留**，本波无生产者：门禁不读，也没有判据落地）。</summary>
        Heal = 8,

        /// <summary>控制位（**预留**，本波无生产者：门禁不读，也没有判据落地）。</summary>
        Control = 16,

        /// <summary>增益位（**预留**，本波无生产者：门禁不读，也没有判据落地）。</summary>
        Buff = 32,

        /// <summary>
        /// 惰性旗标位：载荷**全是** `set_cooldown_or_flag`（运行时只置一个旗标、零即时效果）。
        /// 为什么单列一位：这 6 条今日放行（运行时零效果），但它们「看起来像伤害技」——
        /// 单列成位才能在 gap-register 里被数据批找到，而不是混进伤害位改门禁数字。
        /// </summary>
        InertFlag = 64,

        /// <summary>
        /// 潜伏伤害位：赋能攻击载荷本身是 damage/dot（伤害只在**窗口命中的那一次**落地，施放当时零伤害）。
        /// 登记位：**不参与门禁**（这类技本就有 <see cref="Empower"/> 位，门禁早已 BLOCK；本位的价值是
        /// 让「潜伏在赋能窗口里的伤害」在审计/HUD 文案上可见，且与本位出现前的判定逐位相同）。
        /// </summary>
        LatentDamage = 128,
    }

    /// <summary>
    /// 器武魂「留包即可」波 · A 片：**技能能力位规则**（纯核心层，零 Unity / BepInEx / Harmony 引用）。
    ///
    /// 一句话判据（规格 cast-gate-spec-draft.md §2.2）：
    /// <code>
    /// BLOCK = ((Damage | Empower) != 0) &amp;&amp; skillId ∉ { W04_A01a, W06_A01a }
    /// </code>
    ///
    /// 分工（本波三处共用同一份判据，禁各写一套）：
    ///   · 本类 = 能力位枚举面的**唯一真源**（分类 + 门禁 + 「哪些 kind 算伤害」的 kind 判据）；
    ///   · 施法门（C 片 `CastSkill`）与 HUD 变灰（G 片）= 各调一次 <see cref="Classify(SkillPrimitivePlan)"/>，
    ///     宿主不再自写任何 kind 分支；
    ///   · `SkillForgeBudget`（预算）= 只复用 kind 判据（<see cref="IsDotPayloadKind"/> /
    ///     <see cref="IsDotDebuffPayload"/> / <see cref="IsLaunchProjectilePayloadKind"/>），**分数数学一行不动**：
    ///     把通道④补进分数会挪额度闸线（505 基线 + 12 自定义定义的分会漂），本波明令禁止。
    ///
    /// 为什么输入是**运行时计划层**而不是 def/JSON（规格 §2.2 G3）：
    ///   ① 门禁在 `CastSkill` 里跑、HUD 每 0.15s × 9 槽跑一次 —— 读 def 要走
    ///      `SkillDefinitionLookup.Find`，每调用一次全库深拷贝 121 条（P7 挂账的秒级 GC 坑）；
    ///   ② 计划层已经把字符串参数解析成强类型（`PayloadPlan.Kind` / `StatRaw` / `BuffStat` /
    ///      `DeliveryPlan.Kind` / `SpecialHandler`），分类零再解析，且与运行时真正执行的东西**同一份对象**；
    ///   ③ 变体/段选择/年份缩放之后宿主手里本来就只有最终 plan，不存在「判的和放的不是同一个」。
    ///
    /// 伤害四通道（缺一条就漏技能 —— 逐条都在 121 条全量快照锁里锁了命中 id）：
    ///   ① `payloads[].kind ∈ { damage, dot }`（直接伤害 / 持续伤害，含范围与领域伤害）；
    ///   ② `empower.attack_payload.kind == launch_projectile`（剑气类：伤害在弹体上）；
    ///   ③ `apply_debuff` 且 `stat == "dot"`（DoT 减益）—— **注意位置**：W06_A03a 的这个块在
    ///      `empower.attack_payload` 里、**不在** `payloads[]`，所以必须查赋能旁表计划，
    ///      只看主计划会把它当成「纯赋能、无伤害」；
    ///   ④ `delivery == reactive_window` 且含 `apply_buff:stat=counter_attack`（弹反：伤害由反击落地）。
    ///
    /// 零协议面（硬约束）：本文件只做判定，**不新增任何 JSON 键 / cfg 键 / ZDO / RPC / CSV 列**
    /// （新增顶层 JSON 键 = 联机换包边界）。豁免白名单因此是 **Core 常量**
    /// （<see cref="MobilityExemptSkillIds"/>），不是数据键 —— 决策 B 明文「禁新增数据键」。
    ///
    /// 豁免条款（规格 §2.2 五条）：
    ///   ① toggle 关闭 → 插点在 `TryHandleToggleOff` 之后天然豁免（本类不参与）；
    ///   ② 未觉醒 / 无件 → 走既有的 `skill_need_soul` 分支（本类不参与）；
    ///   ③ 真身（slot 7）不纳入 → 由调用点排除（本类不参与）；
    ///   ④ 试放面板 / `dd_primitive` 不受管 → 由调用点排除（本类不参与）；
    ///   ⑤ 位移豁免 → <see cref="MobilityExemptSkillIds"/>（`W04_A01a` 突刺 / `W06_A01a` 影袭）；
    ///   ⑥ 背包施法豁免（尘 2026-12-20 拍板）→ <see cref="BagCastExemptSoulIds"/>（`W16` 天工锤 / `W17` 丰饶耙 /
    ///      `W22` 灵肴鼎）：这三只武魂有件在背包即可施放全部类型魂技，只去掉「手持」要求。
    /// </summary>
    public static class SkillCastCapabilityRules
    {
        // ============================================================================================
        // 一、豁免白名单（Core 常量，恰好两条；禁新增数据键）
        // ============================================================================================

        /// <summary>
        /// 位移豁免白名单（规格 §2.2 豁免条款⑤）：这两条「位移 + 伤害」技在没有手持武魂武器时**放行**。
        /// 为什么写死成常量而不是 cfg/JSON 键：新增顶层 JSON 键会变成联机换包边界（混版本联机同步不完成），
        /// 而这条白名单是设计拍板的一次性决定（决策 B「突刺/影袭放行」），不是玩家可调参数。
        /// 顺序就是声明顺序，测试按顺序锁。
        /// </summary>
        private static readonly string[] s_mobilityExempt = { "W04_A01a", "W06_A01a" };

        /// <summary>位移豁免 id 只读视图（顺序 = 声明顺序；审计/测试用）。</summary>
        public static IReadOnlyList<string> MobilityExemptSkillIds
        {
            get { return Array.AsReadOnly(s_mobilityExempt); }
        }

        /// <summary>位移豁免条数（免复制取枚举）。</summary>
        public static int MobilityExemptCount
        {
            get { return s_mobilityExempt.Length; }
        }

        /// <summary>
        /// 是否位移豁免（大小写敏感、纯 id 比对；空/null ⇒ false = 不豁免，宁可多拦一次也不静默放行）。
        /// 2 条线性扫 + 序数比较（HUD 每 tick ×9 槽最多 18 次比较，不值得上字典）。
        /// </summary>
        public static bool IsMobilityExempt(string skillId)
        {
            if (string.IsNullOrEmpty(skillId)) return false;
            for (int i = 0; i < s_mobilityExempt.Length; i++)
            {
                if (string.Equals(s_mobilityExempt[i], skillId, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        // ============================================================================================
        // 一·B、背包即可施法豁免白名单（尘 2026-12-20 拍板：W16 天工锤 / W17 丰饶耙 / W22 灵肴鼎）
        //
        // 判据：这三只武魂的魂绑件只要在背包里（激活门 SoulActivationRules 的 InventoryUtility 档已把
        // 「无件 = 拒」这一关守死），就不要求拿在手上——全部类型魂技不再被技能粒度施放门拦。
        // 口径边界：**只去掉「手持」要求**，不放宽「背包有没有件」（那仍由激活门管）；其它武魂一律不变。
        // 与位移豁免同理是 Core 常量（禁新增数据键/协议面）；顺序就是声明顺序，测试按顺序锁。
        // ============================================================================================

        private static readonly string[] s_bagCastExemptSoulIds = { "W16", "W17", "W22" };

        /// <summary>背包施法豁免武魂 id 只读视图（顺序 = 声明顺序；审计/测试用）。</summary>
        public static IReadOnlyList<string> BagCastExemptSoulIds
        {
            get { return Array.AsReadOnly(s_bagCastExemptSoulIds); }
        }

        /// <summary>背包施法豁免只数（免复制取枚举）。</summary>
        public static int BagCastExemptCount
        {
            get { return s_bagCastExemptSoulIds.Length; }
        }

        /// <summary>
        /// 该武魂是否背包施法豁免（大小写敏感、纯武魂 id 比对；空/null ⇒ false = 不豁免）。
        /// 3 条线性扫 + 序数比较（HUD 每 tick ×9 槽最多 27 次比较，不值得上字典）。
        /// </summary>
        public static bool IsBagCastExempt(string soulId)
        {
            if (string.IsNullOrEmpty(soulId)) return false;
            for (int i = 0; i < s_bagCastExemptSoulIds.Length; i++)
            {
                if (string.Equals(s_bagCastExemptSoulIds[i], soulId, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        // ============================================================================================
        // 二、分类（主计划 + 赋能载荷载体计划）
        // ============================================================================================

        /// <summary>
        /// 能力位分类（**纯函数**：只读两个计划对象，零全局状态、零分配）。
        /// <paramref name="empowerPayloadPlan"/> = 赋能攻击载荷的**载体计划**，来源 =
        /// <see cref="SkillEmpowerPayloadRegistry.PlanOf"/>（加载期预编译，施放期一次字典命中）；
        /// 无该 id / 非 empower 投送 ⇒ 传 null（此时通道②③按「无」处理，结果仍正确：
        /// 通道②③只可能出现在 `delivery == empower` 的技上，那种技本就有 Empower 位）。
        /// </summary>
        public static SkillCapability Classify(SkillPrimitivePlan plan, SkillPrimitivePlan empowerPayloadPlan)
        {
            if (plan == null) return SkillCapability.None;

            SkillCapability caps = SkillCapability.None;

            // 赋能投送形态（下面①的②③两条通道只在这形态下成立 —— 它们的载荷块本来只存在于 empower 块里）。
            // 这道守卫是防误用的硬闸：宿主若把**主计划**当载体计划传进来（参数顺序写反之类），
            // 非 empower 技不会因为主载荷「形状像赋能块」而凭空多出伤害位。
            bool isEmpowerDelivery = plan.Delivery != null && plan.Delivery.Kind == SkillDelivery.Empower;

            // ---- 伤害四通道（任一命中即 Damage）----
            if (HasDirectDamagePayload(plan)                     // ①
                || (isEmpowerDelivery && HasEmpowerLaunchProjectile(empowerPayloadPlan))   // ②
                || (isEmpowerDelivery && HasEmpowerDotDebuff(empowerPayloadPlan))           // ③
                || HasCounterAttackReactiveWindow(plan))                                   // ④
            {
                caps |= SkillCapability.Damage;
            }

            // ---- 赋能位：只看投送形态（与旁表是否已注册无关）----
            // 为什么不在「旁表查到载荷」时才置位：旁表在定义重载/换世界时会 Clear，而 Gate 的结果不该随
            // 加载时机抖动（HUD 与施法门必须给同一个答案）。投送形态是计划的只读字段，永远稳定。
            if (isEmpowerDelivery)
            {
                caps |= SkillCapability.Empower;
            }

            // ---- 位移位 ----
            if (IsMovePlan(plan)) caps |= SkillCapability.Move;

            // ---- 潜伏伤害位（登记位，不参与门禁）----
            // 同样加赋能投送守卫：潜伏伤害的语义是「窗口命中那一次才落地」，非 empower 技谈不上「潜伏」。
            if (isEmpowerDelivery && HasLatentEmpowerDamage(empowerPayloadPlan)) caps |= SkillCapability.LatentDamage;

            // ---- 惰性旗标位 ----
            // 只在「没有伤害/赋能位」时标记：有伤害的技不该被旗标位一句话盖成「零效果」。
            if ((caps & (SkillCapability.Damage | SkillCapability.Empower)) == SkillCapability.None
                && HasOnlyInertFlagPayloads(plan))
            {
                caps |= SkillCapability.InertFlag;
            }

            return caps;
        }

        /// <summary>
        /// 便捷重载（宿主唯一调用形状）：内部按 `plan.SkillId` 查一次赋能载荷旁表
        /// （<see cref="SkillEmpowerPayloadRegistry.PlanOf"/>），其余同一份判据。
        /// 旁表未注册（加载前/被 Clear）时通道②③退回「无」——门禁结果不变（见
        /// <see cref="Classify(SkillPrimitivePlan, SkillPrimitivePlan)"/> 的说明），只有审计位会少两处标注，
        /// 因此调用点不需要额外判旁表是否就绪。
        /// </summary>
        public static SkillCapability Classify(SkillPrimitivePlan plan)
        {
            if (plan == null) return SkillCapability.None;
            return Classify(plan, SkillEmpowerPayloadRegistry.PlanOf(plan.SkillId));
        }

        // ============================================================================================
        // 三、门禁（唯一判据）
        // ============================================================================================

        /// <summary>
        /// 无手持武魂武器时是否**拦截**该技（规格 §2.2 主判据）。
        /// 豁免只在「伤害/赋能位 + 白名单 id」这个交叉点上生效 —— 白名单里的技即便本波被加了赋能位也放行，
        /// 因为豁免的口径是「这条技的位移手感优先」，不是「这条技恰好没有伤害位」。
        /// </summary>
        public static bool BlocksWhenUnarmed(string skillId, SkillCapability caps)
        {
            if ((caps & (SkillCapability.Damage | SkillCapability.Empower)) == SkillCapability.None) return false;
            return !IsMobilityExempt(skillId);
        }

        /// <summary>计划形态的门禁（宿主/测试都用这条，免得漏掉 id 与 caps 来自不同对象的错配）。</summary>
        public static bool BlocksWhenUnarmed(SkillPrimitivePlan plan, SkillPrimitivePlan empowerPayloadPlan)
        {
            if (plan == null) return false;
            return BlocksWhenUnarmed(plan.SkillId, Classify(plan, empowerPayloadPlan));
        }

        /// <summary>便捷重载（宿主唯一调用形状，与 <see cref="Classify(SkillPrimitivePlan)"/> 同源）。</summary>
        public static bool BlocksWhenUnarmed(SkillPrimitivePlan plan)
        {
            if (plan == null) return false;
            return BlocksWhenUnarmed(plan.SkillId, Classify(plan));
        }

        // ============================================================================================
        // 三·B、施法门最终裁决（C 片：宿主 `CastSkill` 的唯一调用形状）
        // ============================================================================================

        /// <summary>
        /// 这条技能此刻要不要因为「没手持」被拒（规格 §2.2 的最终裁决；C 片宿主唯一调用形状）。
        ///
        /// <code>
        /// deny = isWeaponSoul &amp;&amp; hasSoulboundInInventory &amp;&amp; !holdingSoulboundHand &amp;&amp; blocksWhenUnarmed
        /// </code>
        ///
        /// 四个入参各堵一类误拦/漏拦，**少一个就翻**：
        ///   · <paramref name="isWeaponSoul"/> —— 只对器武魂生效。兽/Boss 的力量不来自手持武器（F 片还要放开它们持常规武器），
        ///     在这里拦等于顺手做掉 F 片的活；其它类别同理跳过。
        ///   · <paramref name="hasSoulboundInInventory"/> —— **根本没开武魂 / 没件**时不在这里拦：那条早由 `Cast` 的激活门
        ///     （<see cref="SoulActivationRules"/>，`skill_need_soul` / `skill_need_holdweapon`）拒了。本门只管
        ///     「有件、但没拿在手上」这一层；缺这条会把「无件」也报成「要手持」，玩家读到的原因就错了。
        ///   · <paramref name="holdingSoulboundHand"/> —— 手上（**含隐藏槽**）拿着那件就放行。宿主必须用引用比较那一对助手
        ///     （`FindSoulboundHandItem` / `IsHoldingSoulboundHandItem`），不能用 `GetCurrentWeapon` 口径：
        ///     上工作台/床/游泳/吃东西时原版把手持搬进 `m_hidden*Item`，后者假阴 ⇒ 瞬灰瞬拒（验收第 10 条）。
        ///   · <paramref name="blocksWhenUnarmed"/> —— 能力位 + 豁免的最终答案，一律由
        ///     <see cref="BlocksWhenUnarmed(SkillPrimitivePlan)"/> 算（宿主禁自写 kind 分支）；位移豁免（突刺/影袭）、
        ///     辅助/治疗/纯位移技靠它天然放行。
        ///
        /// 纯函数：零状态、零分配、零 Unity 引用 —— 16 组真值表在 `UnarmedCastDenyWiringTests` 逐行锁死。
        /// </summary>
        public static bool ShouldDenyUnarmedCast(
            bool isWeaponSoul,
            bool hasSoulboundInInventory,
            bool holdingSoulboundHand,
            bool blocksWhenUnarmed)
        {
            // 四道闸的先后 = 判据的说法顺序（管不管这类魂 → 有没有件 → 手上有没有 → 这条技该不该拦）。
            // 最常见的两种调用（非器武魂 / 已手持）各自只走到前 2、3 行，不进后面的分支。
            if (!isWeaponSoul) return false;
            if (!hasSoulboundInInventory) return false;
            if (holdingSoulboundHand) return false;
            return blocksWhenUnarmed;
        }

        // ============================================================================================
        // 三·C、方案2（尘 2026-12-17 拍板）：盾牌武魂 W18「魂绑盾实际装备在副手」视同手持
        // ============================================================================================

        /// <summary>
        /// 器武魂「手持要求」是否已满足（施放门与 HUD 灰锁的唯一判据单源）。
        ///
        /// <code>
        /// 满足 = 手上（含隐藏槽）拿着魂绑手持件
        ///     || (盾牌武魂 W18 &amp;&amp; 魂绑盾实际装备在副手)
        /// </code>
        ///
        /// 依据（尘 2026-12-17 拍板 **方案2**）：「要求盾**实际装备在副手**才放行伤害技」。
        ///   · 为什么不把 Shield=5 塞进 <see cref="EquipDisciplineRules"/> 的 s_heldWeaponTypes：
        ///     那张表是「魂绑手持件」总口径（真身光膜 / HUD / 剑气取件共用），被既有测试锁死「盾不在表内」；
        ///     而且盾本来就不是「手持武器」。这里只在「施法门 / HUD 灰锁的满足条件」上补一条。
        ///   · **只在背包里没装备 ⇒ 不满足**（这就是方案2 与方案1 的分界；方案1＝留包即放行，已被否决）。
        ///   · **非盾武魂不外溢**：<paramref name="isShieldSoul"/> 为 false 时，<paramref name="equippedSoulboundShield"/>
        ///     一律不算数（盾装备只对 W18 这类盾牌武魂有意义）。
        ///   · <paramref name="equippedSoulboundShield"/> 由宿主复用现成的 `SkillSystem.IsEquippedSoulboundShield`
        ///     （查背包装备列表里 m_equipped 且 ItemType.Shield 且魂绑的件），本函数不吃 Unity 类型，纯布尔。
        ///
        /// 纯函数：零状态、零分配、零 Unity 引用（离线 xUnit 直测）。
        /// </summary>
        public static bool IsSoulboundHoldSatisfied(bool holdingSoulboundHand, bool isShieldSoul, bool equippedSoulboundShield)
        {
            if (holdingSoulboundHand) return true;
            return isShieldSoul && equippedSoulboundShield;
        }

        /// <summary>
        /// 方案2 重载（宿主 `CastSkill` 唯一调用形状）：把「魂绑盾已装备在副手」并入手持位后，
        /// 复读原四参判据（四道闸语义一字不动）。
        /// 盾不在 s_heldWeaponTypes 里 ⇒ `FindSoulboundHandItem` 永远找不到盾 ⇒ 原四参形对 W18 恒拒；
        /// 本重载通过 <see cref="IsSoulboundHoldSatisfied"/> 满足「手持位」。
        /// 纯函数：零状态、零分配、零 Unity 引用。
        /// </summary>
        public static bool ShouldDenyUnarmedCast(
            bool isWeaponSoul,
            bool hasSoulboundInInventory,
            bool holdingSoulboundHand,
            bool blocksWhenUnarmed,
            bool isShieldSoul,
            bool equippedSoulboundShield)
        {
            return ShouldDenyUnarmedCast(
                isWeaponSoul,
                hasSoulboundInInventory,
                IsSoulboundHoldSatisfied(holdingSoulboundHand, isShieldSoul, equippedSoulboundShield),
                blocksWhenUnarmed);
        }

        /// <summary>
        /// 背包施法豁免重载（尘 2026-12-20 拍板；宿主 `CastSkill` 与 HUD 灰锁的唯一调用形状）：
        /// 在六参判定（W18 方案2）入口前先查 <see cref="IsBagCastExempt"/>——命中的三只武魂（W16/W17/W22）
        /// 直接返回 false = 不因「没手持」被拒（有件由激活门守着；没件时激活门照报 skill_need_soul）。
        /// 非豁免武魂 / 空 soulId 逐字转发六参重载，其它门一律不变。
        /// 纯函数：零状态、零分配、零 Unity 引用。
        /// </summary>
        public static bool ShouldDenyUnarmedCast(
            bool isWeaponSoul,
            bool hasSoulboundInInventory,
            bool holdingSoulboundHand,
            bool blocksWhenUnarmed,
            bool isShieldSoul,
            bool equippedSoulboundShield,
            string soulId)
        {
            if (IsBagCastExempt(soulId)) return false;
            return ShouldDenyUnarmedCast(
                isWeaponSoul,
                hasSoulboundInInventory,
                holdingSoulboundHand,
                blocksWhenUnarmed,
                isShieldSoul,
                equippedSoulboundShield);
        }

        // ============================================================================================
        // 四、四条伤害通道的逐条判据（公开：审计/快照锁/HUD 文案各读一条，禁在别处重写）
        // ============================================================================================

        /// <summary>通道①：主计划的载荷里含直接伤害类（damage / dot）。</summary>
        public static bool HasDirectDamagePayload(SkillPrimitivePlan plan)
        {
            if (plan == null || plan.Payloads == null) return false;
            for (int i = 0; i < plan.Payloads.Count; i++)
            {
                PayloadPlan p = plan.Payloads[i];
                if (p != null && IsDamagePayloadKind(p.Kind)) return true;
            }
            return false;
        }

        /// <summary>通道②：赋能攻击载荷是 `launch_projectile`（剑气类，伤害在弹体子计划上）。</summary>
        public static bool HasEmpowerLaunchProjectile(SkillPrimitivePlan empowerPayloadPlan)
        {
            if (empowerPayloadPlan == null || empowerPayloadPlan.Payloads == null) return false;
            for (int i = 0; i < empowerPayloadPlan.Payloads.Count; i++)
            {
                PayloadPlan p = empowerPayloadPlan.Payloads[i];
                if (p != null && IsLaunchProjectilePayloadKind(p.Kind)) return true;
            }
            return false;
        }

        /// <summary>
        /// 通道③：赋能攻击载荷是 `apply_debuff:stat=dot`（W06_A03a 的毒印）。
        /// **必须在赋能载体计划上判**：该块不在主 `payloads[]` 里（规格里点名过的坑）。
        /// </summary>
        public static bool HasEmpowerDotDebuff(SkillPrimitivePlan empowerPayloadPlan)
        {
            if (empowerPayloadPlan == null || empowerPayloadPlan.Payloads == null) return false;
            for (int i = 0; i < empowerPayloadPlan.Payloads.Count; i++)
            {
                PayloadPlan p = empowerPayloadPlan.Payloads[i];
                if (p != null && IsDotDebuffPayload(p.Kind, p.StatRaw)) return true;
            }
            return false;
        }

        /// <summary>
        /// 通道④：`delivery == reactive_window` 且主载荷含 `apply_buff:stat=counter_attack`（弹反）。
        /// 命中口径用**解析后的** <see cref="StatusStat.CounterAttack"/>（词表真源）；原文串
        /// `"counter_attack"` 与解析结果在 121 条上逐条一致（快照锁里有等价性断言），
        /// 故本判据与「原文比对」等价而少一处字符串字面量。
        /// </summary>
        public static bool HasCounterAttackReactiveWindow(SkillPrimitivePlan plan)
        {
            if (plan == null || plan.Delivery == null) return false;
            if (plan.Delivery.Kind != SkillDelivery.ReactiveWindow) return false;
            if (plan.Payloads == null) return false;
            for (int i = 0; i < plan.Payloads.Count; i++)
            {
                PayloadPlan p = plan.Payloads[i];
                if (p == null) continue;
                if (p.Kind == SkillPayloadKind.ApplyBuff
                    && p.HasBuffStat
                    && p.BuffStat == StatusStat.CounterAttack) return true;
            }
            return false;
        }

        /// <summary>潜伏伤害：赋能攻击载荷本身是 damage / dot（登记位，门禁不读）。</summary>
        public static bool HasLatentEmpowerDamage(SkillPrimitivePlan empowerPayloadPlan)
        {
            if (empowerPayloadPlan == null || empowerPayloadPlan.Payloads == null) return false;
            for (int i = 0; i < empowerPayloadPlan.Payloads.Count; i++)
            {
                PayloadPlan p = empowerPayloadPlan.Payloads[i];
                if (p != null && IsDamagePayloadKind(p.Kind)) return true;
            }
            return false;
        }

        /// <summary>载荷全是 `set_cooldown_or_flag`（且非空）= 惰性旗标技。</summary>
        public static bool HasOnlyInertFlagPayloads(SkillPrimitivePlan plan)
        {
            if (plan == null || plan.Payloads == null || plan.Payloads.Count == 0) return false;
            for (int i = 0; i < plan.Payloads.Count; i++)
            {
                PayloadPlan p = plan.Payloads[i];
                if (p == null || p.Kind != SkillPayloadKind.SetCooldownOrFlag) return false;
            }
            return true;
        }

        /// <summary>位移位判据：只看 `dash_move` 投送（B4 已把 10 种位移形态搬入共享分派器）。</summary>
        public static bool IsMovePlan(SkillPrimitivePlan plan)
        {
            if (plan == null) return false;
            // 模块组装化批 B5b：`special_traversal` 钩子臂已摘（枚举硬退役）。
            // 移动施放能力仍完整保留：17 条位移技全部由 `dash_move` 投送提供（B5a 已把 traversal 5 行的 handler 清空）。
            return plan.Delivery != null && plan.Delivery.Kind == SkillDelivery.DashMove;
        }

        // ============================================================================================
        // 五、载荷 kind/值域的枚举面（预算与门禁共用的单一真源）
        //   为什么单列一节：这三条「什么算伤害」的判据原本散在 SkillForgeBudget 与各处运行时分支里，
        //   本波把**枚举面**收到这里，预算改调本节的函数（数学一行不动）。
        // ============================================================================================

        /// <summary>直接伤害类载荷（通道①判据）：`damage` / `dot`。</summary>
        public static bool IsDamagePayloadKind(SkillPayloadKind kind)
        {
            return kind == SkillPayloadKind.Damage || kind == SkillPayloadKind.Dot;
        }

        /// <summary>持续伤害载荷：`dot`（damage 的按跳形态；预算按 duration/interval 折跳数）。</summary>
        public static bool IsDotPayloadKind(SkillPayloadKind kind)
        {
            return kind == SkillPayloadKind.Dot;
        }

        /// <summary>发射投射物载荷：`launch_projectile`（剑气；赋能窗口命中时从刀锋射出）。</summary>
        public static bool IsLaunchProjectilePayloadKind(SkillPayloadKind kind)
        {
            return kind == SkillPayloadKind.LaunchProjectile;
        }

        /// <summary>
        /// `stat` 值域的「持续伤害」取值（`apply_debuff:stat=dot`）。
        /// 序数比较（与运行时/预算既有口径一致；`Dot` 这类大小写变体不认，属手写数据写错）。
        /// </summary>
        public static bool IsDotStat(string statRaw)
        {
            return string.Equals(statRaw, "dot", StringComparison.Ordinal);
        }

        /// <summary>DoT 减益载荷判据（通道③与预算的 dot 分支共用）：`apply_debuff` 且 `stat=dot`。</summary>
        public static bool IsDotDebuffPayload(SkillPayloadKind kind, string statRaw)
        {
            return kind == SkillPayloadKind.ApplyDebuff && IsDotStat(statRaw);
        }

        /// <summary>
        /// 伤害重定向载荷（第 13 种；预算补全波把「哪些新 kind 走哪个折入分支」的枚举面也收到本节）。
        /// </summary>
        public static bool IsDamageRedirectPayloadKind(SkillPayloadKind kind)
        {
            return kind == SkillPayloadKind.DamageRedirect;
        }

        /// <summary>
        /// 脚下平台载荷（第 14 种；纯机动零消耗键——预算登记不折分，见 SkillForgeBudget 折入段注释）。
        /// </summary>
        public static bool IsFootPlatformPayloadKind(SkillPayloadKind kind)
        {
            return kind == SkillPayloadKind.FootPlatform;
        }

        /// <summary>多段跳载荷（第 15 种；每次魂力成本折入预算 Cost 分量的 kind 判据单源）。</summary>
        public static bool IsAirJumpPayloadKind(SkillPayloadKind kind)
        {
            return kind == SkillPayloadKind.AirJump;
        }

        /// <summary>
        /// 闪身步免伤层载荷：`apply_buff` 且 `stat=hit_immune`。
        /// 词表单源 = <see cref="SkillBuffVocabulary.TryParse"/>（本函数零 stat 线名字面量）。
        /// </summary>
        public static bool IsHitImmuneBuffPayload(SkillPayloadKind kind, string statRaw)
        {
            if (kind != SkillPayloadKind.ApplyBuff) return false;
            StatusStat stat;
            return SkillBuffVocabulary.TryParse(statRaw, out stat) && stat == StatusStat.HitImmune;
        }

        /// <summary>
        /// 免死金牌载荷：`apply_buff` 且 `stat=death_ward`。词表单源同 <see cref="IsHitImmuneBuffPayload"/>。
        /// </summary>
        public static bool IsDeathWardBuffPayload(SkillPayloadKind kind, string statRaw)
        {
            if (kind != SkillPayloadKind.ApplyBuff) return false;
            StatusStat stat;
            return SkillBuffVocabulary.TryParse(statRaw, out stat) && stat == StatusStat.DeathWard;
        }

        /// <summary>
        /// 制作工坊旗标载荷：`set_cooldown_or_flag` 且旗标被 <see cref="CraftAutomationRules.TryParseFlag"/> 认识
        /// （旗标词表单源在 CraftAutomationRules，本函数只转发——预算与 lint 共用同一份「哪些旗标算工坊族」）。
        /// </summary>
        public static bool IsCraftFlagPayload(SkillPayloadKind kind, string flagRaw)
        {
            if (kind != SkillPayloadKind.SetCooldownOrFlag) return false;
            CraftFeature feature;
            return CraftAutomationRules.TryParseFlag(flagRaw, out feature);
        }

        // ============================================================================================
        // 六、诊断文案（失败信息/审计用；纯拼接，无本地化依赖）
        // ============================================================================================

        /// <summary>能力位的稳定短名（"Damage|Empower" 形式；None ⇒ "None"）。</summary>
        public static string Describe(SkillCapability caps)
        {
            if (caps == SkillCapability.None) return "None";
            var parts = new List<string>(4);
            if ((caps & SkillCapability.Damage) != 0) parts.Add("Damage");
            if ((caps & SkillCapability.Empower) != 0) parts.Add("Empower");
            if ((caps & SkillCapability.Move) != 0) parts.Add("Move");
            if ((caps & SkillCapability.Heal) != 0) parts.Add("Heal");
            if ((caps & SkillCapability.Control) != 0) parts.Add("Control");
            if ((caps & SkillCapability.Buff) != 0) parts.Add("Buff");
            if ((caps & SkillCapability.InertFlag) != 0) parts.Add("InertFlag");
            if ((caps & SkillCapability.LatentDamage) != 0) parts.Add("LatentDamage");
            return string.Join("|", parts.ToArray());
        }
    }
}
