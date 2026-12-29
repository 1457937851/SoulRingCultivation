using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // G45 通用 toggle 框架 · G27-C1 运行时 —— 纯规则层（零 Unity / BepInEx / ZDO / RPC / 存档）。
    //
    // 职责边界（与 C0 schema 片的分工）：
    //   · C0（已封板 e5d6adf）：<see cref="SkillDefToggleV3"/> 容器 + JSON + Extras + 元数据 + 键序；
    //   · 本片（C1）：开关语义的**全部算术与判定**（钳制/退 CD/持续消耗节拍/退出原因）+ 状态账本
    //     （<see cref="SkillToggleRuntime"/>）+ 关闭载荷旁表（<see cref="SkillTogglePayloadRegistry"/>）；
    //   · 宿主接线（SkillSystem ON/OFF、DouluoDalu 每帧 ticker）只许调用本文件，**禁第二份公式**。
    //
    // 缺省契约（沿用 C0 与设计 §2.2）：`extras.Toggle == null` / `enabled=false` ⇒ 本文件全链 inert，
    // 宿主不 Enter、不建 ticker、不碰 payload ⇒ 瞬发技逐字节旧行为。
    //
    // 刷 CD 闸（自动/手动切换守卫，本文件是唯一实现）：
    //   ① <see cref="SwitchGuardSeconds"/> = 0.4s：窗口内的「再按」**整发忽略**（防同帧开→关刷增益）；
    //   ② <see cref="MinOnSeconds"/> = 1.0s 与 off_cd_ratio 现仅作历史规则/数据保留（旧「退剩余 CD」算法，
    //      见 <see cref="RefundSeconds"/>）；尘 2026-12-21 拍板 A 起开关技统一改为：ON 不写 CD，
    //      开关结束时写**完整 CD**（口径单源 <see cref="ShouldStartCooldownOnExit"/>）；
    //   ③ 结束写 CD 的路径：手动关 / 自然到期 / 资源耗尽 ⇒ 写；死亡 / 换魂 / 定义卸载 / 出世界 ⇒ 不写。
    // ============================================================================================

    /// <summary>
    /// 开关态退出原因（审计 / 日志 / 测试单源）。
    /// 是否写冷却的单源判据 = <see cref="SkillToggleRules.ShouldStartCooldownOnExit"/>：
    /// 只有 <see cref="Manual"/> / <see cref="Expired"/> / <see cref="Exhausted"/> 会写完整 CD。
    /// </summary>
    public enum SkillToggleExitReason
    {
        None = 0,
        /// <summary>再按一次关闭（手动关 ⇒ 写完整 CD）。</summary>
        Manual = 1,
        /// <summary>max_duration 自然到期（写完整 CD）。</summary>
        Expired = 2,
        /// <summary>持续消耗资源不足（写完整 CD；仿引导 OutOfSpiritSettle）。</summary>
        Exhausted = 3,
        /// <summary>施法者死亡（不写 CD；ticker 强制 Exit）。</summary>
        Death = 4,
        /// <summary>换魂（SoulId 变；不写 CD）。</summary>
        SoulChanged = 5,
        /// <summary>定义被卸载 / 开关被关闭（不写 CD；防旧增益残留）。</summary>
        DefinitionGone = 6,
        /// <summary>出世界 / 重载（不写 CD；整表清场）。</summary>
        WorldExit = 7,
    }

    /// <summary>
    /// 归一后的开关配置（宿主唯一读取形态；**唯一构造口 = <see cref="SkillToggleRules.ToConfig"/>**）。
    /// 与 schema 容器 <see cref="SkillDefToggleV3"/> 同字段语义，差别只在「脏值已消毒 + 钳制已落地 + 带脏值标记」。
    /// </summary>
    public sealed class SkillToggleSpec
    {
        public bool Enabled;
        public float DrainPerSec;
        public SkillResourceKind DrainResource = SkillResourceKind.Spirit;
        public float MaxDuration;
        public float OffCdRatio;

        /// <summary>开启最短维持（秒；已消毒：脏/负 ⇒ 0 = 旧行为）。0 时「关闭门槛」仍由 <see cref="SkillToggleRules.SwitchGuardSeconds"/> 守卫。
        /// </summary>
        public float MinOnSeconds;

        /// <summary>drain_per_sec 原值脏（NaN/±Inf/&lt;0）⇒ 已回落 0（不静默：宿主可一次性告警）。</summary>
        public bool DrainDirty;
        /// <summary>max_duration 原值脏 ⇒ 已回落 0（0 = 不限，与字段缺省同义）。</summary>
        public bool MaxDurationDirty;
        /// <summary>off_cd_ratio 原值脏或越界 ⇒ 已钳 [0,1]。</summary>
        public bool OffCdRatioDirty;

        /// <summary>是否值得进开关路径（false ⇒ 旧瞬发技，零 Enter/ticker）。</summary>
        public bool Openable { get { return Enabled; } }

        /// <summary>是否有持续消耗（0 = 无消耗，不建 drain 拍子）。</summary>
        public bool HasDrain { get { return DrainPerSec > 0f; } }

        /// <summary>是否有最长维持（0 = 不限，靠手动关/资源尽/死亡/换魂）。</summary>
        public bool HasMaxDuration { get { return MaxDuration > 0f; } }
    }

    /// <summary>开关态规则集（钳制 / 三闸 / 退 CD / 持续消耗节拍；全部纯函数）。</summary>
    public static class SkillToggleRules
    {
        /// <summary>退 CD 的最小开启时长（秒）：不足则允许关但**不退**（刷 CD 核心护栏，设计 §2.5）。</summary>
        public const float MinOnSeconds = 1.0f;

        /// <summary>开关切换守卫（秒）：窗口内的再按整发忽略（防同帧开→关刷增益；仿引导 0.4s 防误触）。</summary>
        public const float SwitchGuardSeconds = 0.4f;

        /// <summary>持续消耗结算拍子（秒）：ticker 按 1s 一拍扣 <c>drain_per_sec</c>（仿引导 HitTick）。</summary>
        public const float DrainTickSeconds = 1.0f;

        /// <summary>off_cd_ratio 设计上限（钳制端点，设计 §2.1 值域 [0,1]）。</summary>
        public const float OffCdRatioMax = 1f;

        /// <summary>
        /// 容器 → 规则入参（**唯一构造口**；null 容器 ⇒ null）。
        /// 消毒口径（与 C0 读侧「越界原样读、钳制归运行时」对齐）：脏值/越界一律回落**中性**方向，
        /// 不发明语义 —— drain 脏 ⇒ 0（不扣）、ratio 脏 ⇒ 0（不退）、max_duration 脏 ⇒ 0（不限，同字段缺省）。
        /// </summary>
        public static SkillToggleSpec ToConfig(SkillDefToggleV3 t)
        {
            if (t == null) return null;
            var spec = new SkillToggleSpec();
            spec.Enabled = t.Enabled;
            spec.DrainResource = ToKnownResource(t.DrainResource);
            float drain = ClampDrain(t.DrainPerSec);
            spec.DrainPerSec = drain;
            spec.DrainDirty = !Finite(t.DrainPerSec) || t.DrainPerSec < 0f;
            float dur = ClampDuration(t.MaxDuration);
            spec.MaxDuration = dur;
            spec.MaxDurationDirty = !Finite(t.MaxDuration) || t.MaxDuration < 0f;
            spec.MinOnSeconds = ClampMinOn(t.MinOnSeconds);
            spec.OffCdRatio = ClampOffCdRatio(t.OffCdRatio);
            spec.OffCdRatioDirty = !Finite(t.OffCdRatio) || t.OffCdRatio < 0f || t.OffCdRatio > OffCdRatioMax;
            return spec;
        }

        /// <summary>
        /// 批 3 · P1-12：开关技的增益时长绑定（**4 参真值表，宿主只调本函数，禁内联三目**）。
        /// <para>· <paramref name="hasDuration"/>=true ⇒ 作者显式胜，返回 <paramref name="fallback"/>（已解析的秒数）；</para>
        /// <para>· 非开关技 / 非自身 ⇒ 返回 <paramref name="fallback"/>（旧行为；友军 ∞ 会因账本无人清理而永久泄漏）；</para>
        /// <para>· 开关技 + 自身 + 未写 duration ⇒ <see cref="float.PositiveInfinity"/>（开→挂、关/到期/资源尽/死亡/换魂→摘）。</para>
        /// </summary>
        public static float BindDurationToToggle(bool hasDuration, bool toggleOpenable, bool isSelf, float fallback)
        {
            if (hasDuration) return fallback;
            if (!toggleOpenable || !isSelf) return fallback;
            return float.PositiveInfinity;
        }

        /// <summary>资源枚举落到三词闭集（越界枚举回落 spirit = 与 schema 缺省同向，保守不折血）。</summary>
        public static SkillResourceKind ToKnownResource(SkillResourceKind resource)
        {
            switch (resource)
            {
                case SkillResourceKind.Hp: return SkillResourceKind.Hp;
                case SkillResourceKind.Spirit: return SkillResourceKind.Spirit;
                case SkillResourceKind.Stamina: return SkillResourceKind.Stamina;
                default: return SkillResourceKind.Spirit;
            }
        }

        /// <summary>持续消耗钳制：脏值（NaN/±Inf）/负 ⇒ 0（不扣）。</summary>
        public static float ClampDrain(float raw)
        {
            if (!Finite(raw) || raw < 0f) return 0f;
            return raw;
        }

        /// <summary>最长维持钳制：脏值/负 ⇒ 0（0 = 不限，与字段缺省同义）。</summary>
        public static float ClampDuration(float raw)
        {
            if (!Finite(raw) || raw < 0f) return 0f;
            return raw;
        }

        /// <summary>最短维持钳制（批 3 · P1-5）：脏值（NaN/±Inf）/负 ⇒ 0（0 = 旧行为，守卫与退 CD 门槛回常量）。</summary>
        public static float ClampMinOn(float raw)
        {
            if (!Finite(raw) || raw < 0f) return 0f;
            return raw;
        }

        /// <summary>退 CD 比钳制 [0,1]：脏值 ⇒ 0（不退，方向保守）。</summary>
        public static float ClampOffCdRatio(float raw)
        {
            if (!Finite(raw) || raw <= 0f) return 0f;
            return raw >= OffCdRatioMax ? OffCdRatioMax : raw;
        }

        /// <summary>
        /// 开关结束时是否写完整冷却（尘 2026-12-21 拍板 A，**唯一判据**）：
        /// <see cref="SkillToggleExitReason.Manual"/>（再按关闭）/ <see cref="SkillToggleExitReason.Expired"/>（自然到期）/
        /// <see cref="SkillToggleExitReason.Exhausted"/>（资源耗尽）⇒ true；
        /// 死亡 / 换魂 / 定义卸载 / 出世界 / <see cref="SkillToggleExitReason.None"/> ⇒ false（避免怪状态）。
        /// 写 CD 值 = 该技完整 CD（宿主走既有 <c>soul.SetCooldown(order, plan.Cd)</c> 单点，照常吃 CDR 与精调乘区）。
        /// </summary>
        public static bool ShouldStartCooldownOnExit(SkillToggleExitReason reason)
        {
            return reason == SkillToggleExitReason.Manual
                || reason == SkillToggleExitReason.Expired
                || reason == SkillToggleExitReason.Exhausted;
        }

        /// <summary>
        /// 运行期 plan 侧「开关技」判据（唯一实现；定义层对应 <see cref="SkillParamRules.IsToggleZoneOn(SkillDefV3)"/>）：
        /// ① v3 真 toggle：<c>plan.Extras.Toggle</c> 启用（<see cref="SkillToggleSpec.Openable"/>）；
        /// ② v4 域/钩子载体：<c>plan.Delivery.ToggleOrigin</c>（delivery_params.toggle_origin="1"）。
        /// <para>用途（尘 2026-12-21 拍板）：开关技 ON 施放成功时**不写 CD / 不写冷却组**，冷却改为开关结束时才写。</para>
        /// </summary>
        public static bool IsTogglePlan(SkillPrimitivePlan plan)
        {
            if (plan == null) return false;
            SkillToggleSpec spec = ToConfig(plan.Extras != null ? plan.Extras.Toggle : null);
            if (spec != null && spec.Openable) return true;
            return plan.Delivery != null && plan.Delivery.ToggleOrigin;
        }

        /// <summary>开关切换守卫：开启不足 0.4s ⇒ 再按整发忽略（含脏时长，保守忽略）。</summary>
        public static bool InSwitchGuard(float onSeconds)
        {
            if (!Finite(onSeconds)) return true;
            return onSeconds < SwitchGuardSeconds;
        }

        /// <summary>
        /// 是否允许关闭：开启时长 ≥ max(<see cref="SwitchGuardSeconds"/>, <paramref name="minOn"/>) 才放行
        /// （批 3 · P1-5 新增最短维持；退不退 CD 由 <see cref="RefundSeconds"/> 另判）。
        /// min_on=0 ⇒ 门槛回 0.4s 守卫 = 旧行为。
        /// </summary>
        public static bool ShouldAllowOff(float onSeconds, float minOn)
        {
            if (!Finite(onSeconds)) return false;
            float guard = ClampMinOn(minOn);
            if (guard < SwitchGuardSeconds) guard = SwitchGuardSeconds;
            return onSeconds >= guard;
        }

        /// <summary>旧口径重载（min_on=0）：既有调用点/用例零改。</summary>
        public static bool ShouldAllowOff(float onSeconds)
        {
            return ShouldAllowOff(onSeconds, 0f);
        }

        /// <summary>是否够退 CD 的最低时长 = max(<see cref="MinOnSeconds"/>, <paramref name="minOn"/>)；与「能否关闭」是两件事。</summary>
        public static bool MeetsRefundDuration(float onSeconds, float minOn)
        {
            if (!Finite(onSeconds)) return false;
            float threshold = ClampMinOn(minOn);
            if (threshold < MinOnSeconds) threshold = MinOnSeconds;
            return onSeconds >= threshold;
        }

        /// <summary>旧口径重载（min_on=0）：门槛回 <see cref="MinOnSeconds"/> 常量。</summary>
        public static bool MeetsRefundDuration(float onSeconds)
        {
            return MeetsRefundDuration(onSeconds, 0f);
        }

        /// <summary>
        /// 手动关闭退多少秒剩余 CD（设计 §2.2 / §2.5 唯一公式）：
        /// 仅当开启时长 ≥ max(<see cref="MinOnSeconds"/>, min_on) 且 remaining &gt; 0 且 ratio &gt; 0 ⇒ <c>remaining × ratio</c>；
        /// 否则 0。返回值已钳到 [0, remaining]（ratio 端点为 1 时恰等于 remaining = 全退）。
        /// </summary>
        public static float RefundSeconds(float remaining, float offCdRatio, float onSeconds, float minOn)
        {
            if (!MeetsRefundDuration(onSeconds, minOn)) return 0f;
            if (!Finite(remaining) || remaining <= 0f) return 0f;
            float ratio = ClampOffCdRatio(offCdRatio);
            if (ratio <= 0f) return 0f;
            float refund = remaining * ratio;
            if (refund > remaining) refund = remaining;
            return refund;
        }

        /// <summary>旧口径重载（min_on=0）。</summary>
        public static float RefundSeconds(float remaining, float offCdRatio, float onSeconds)
        {
            return RefundSeconds(remaining, offCdRatio, onSeconds, 0f);
        }

        /// <summary>
        /// 关闭后剩余冷却（成品秒数，宿主直接喂 <c>SetCooldownAfterCdr</c>：**不再乘 CDR**）。
        /// = <c>remaining − refund</c>（ratio=1 ⇒ 0 = 立即可再放；ratio=0 ⇒ 原样不动），下限 0。
        /// </summary>
        public static float RemainingAfterOff(float remaining, float refund)
        {
            if (!Finite(remaining) || remaining <= 0f) return 0f;
            if (!Finite(refund) || refund <= 0f) return remaining;
            float left = remaining - refund;
            return left <= 0f ? 0f : left;
        }

        /// <summary>单拍持续消耗量 = <c>drain_per_sec × dt</c>；dt ≤ 0 / 脏值 ⇒ 0（不扣）。</summary>
        public static float DrainTickCost(float drainPerSec, float dt)
        {
            if (!Finite(drainPerSec) || drainPerSec <= 0f) return 0f;
            if (!Finite(dt) || dt <= 0f) return 0f;
            return drainPerSec * dt;
        }

        /// <summary>max_duration 是否已到期（0 = 不限 ⇒ 恒 false；脏值按不限处理）。</summary>
        public static bool IsExpired(float activatedAt, float maxDuration, float now)
        {
            if (!Finite(activatedAt) || !Finite(now) || !Finite(maxDuration) || maxDuration <= 0f) return false;
            return now - activatedAt >= maxDuration;
        }

        /// <summary>
        /// 能否支付一拍持续消耗。<c>hp</c> 维必须留 <see cref="SkillCostRules.MinHpRemain"/>（绝不扣死，
        /// 与施放扣血同源）；其余两维只要够扣。
        /// </summary>
        public static bool CanAfford(float need, float available, SkillResourceKind resource)
        {
            if (!Finite(need) || need <= 0f) return true;
            if (!Finite(available)) return false;
            if (resource == SkillResourceKind.Hp) return available - need >= SkillCostRules.MinHpRemain;
            return available >= need;
        }

        /// <summary>
        /// 每帧 tick 的判定（纯函数；宿主只负责「拿资源值 → 扣 → 按裁决 Exit」）：
        /// 返回 <see cref="SkillToggleExitReason.None"/> 且 <paramref name="drainSeconds"/> = 0 ⇒ 本帧无事；
        /// 返回非 None ⇒ 立即强制退出（原因单源）；<paramref name="drainSeconds"/> &gt; 0 ⇒ 收一拍持续消耗。
        /// 判定优先级：到期 &gt; 耗尽 &gt; 收租（同一帧既要退又不白扣）。
        /// </summary>
        public static SkillToggleExitReason ResolveTick(
            SkillToggleSpec spec,
            float activatedAt,
            float nextDrainAt,
            float now,
            float available,
            out float drainSeconds)
        {
            drainSeconds = 0f;
            if (spec == null || !spec.Openable) return SkillToggleExitReason.DefinitionGone;
            if (IsExpired(activatedAt, spec.MaxDuration, now)) return SkillToggleExitReason.Expired;
            if (!spec.HasDrain) return SkillToggleExitReason.None;
            if (!Finite(now) || now < nextDrainAt) return SkillToggleExitReason.None;
            float need = DrainTickCost(spec.DrainPerSec, DrainTickSeconds);
            if (!CanAfford(need, available, spec.DrainResource)) return SkillToggleExitReason.Exhausted;
            drainSeconds = DrainTickSeconds;
            return SkillToggleExitReason.None;
        }

        /// <summary>
        /// 本技写入账本的增益 sourceKey 前缀（关闭/强制退出时按它清）：<c>skill:&lt;skillId&gt;:</c>。
        /// **口径来源**：apply_buff 的 sourceKey 由 <c>SkillPayloadExecutor.ApplyBuff</c> 统一写死为
        /// <c>"skill:" + skillId + ":" + wireStat</c>（全库唯一写点）。设计 §2.2 曾写「skill:&lt;id&gt;:toggle」，
        /// 但那是**新前缀**，需要改动 apply_buff 的键方案（会让开关技的增益键与其它技分叉），本片不引入第二套
        /// 命名：按本技自己的前缀清，等价于「移除该技写入的持续增益」，且能顺手清掉历史轮次的残留。
        /// </summary>
        public static string BuffSourcePrefix(string skillId)
        {
            if (string.IsNullOrEmpty(skillId)) return "";
            return "skill:" + skillId + ":";
        }

        /// <summary>脏时长/时钟判定（供宿主与测试共用；NaN/±Inf = 脏）。</summary>
        public static bool Finite(float v)
        {
            return !float.IsNaN(v) && !float.IsInfinity(v);
        }
    }

    // ============================================================================================
    // 关闭载荷旁表（off_payloads → 可执行计划）。
    //
    // 为什么需要旁表：C0 把 off_payloads 留在 schema/Extras 里，**没有**进主计划（主计划的 Payloads 是 ON 套）；
    // 关闭时要执行它们，只能在加载期把 off_payloads 编译成载体计划（与 G29 empower 的 attack_payload 旁表
    // 同构：同一降型链 <see cref="SkillDefV3Downcast.ToActiveRowV2"/> + 同一编译器
    // <see cref="SkillPrimitivePlan.TryCompile"/>，只把 row.Payloads 换成 off 列表、投送位取 Instant）。
    // 与 empower 版的差别只有一处：本表是**多载荷**（off_payloads 是数组），empower 是单载荷。
    // 不做通用化的理由：empower 那位已封板，改造它的私有 API 只为参数形态差异，风险大于收益；
    // 两处都只是「同一真源的薄管线」，没有第二份效果公式。
    // ============================================================================================

    /// <summary>
    /// `toggle.off_payloads` 的载荷计划旁表（按主定义 skillId 键，Ordinal）。
    /// 生命周期与定义库同链：加载期 <see cref="Register"/> 重建，清空/重载失败时 <see cref="Clear"/>。
    /// </summary>
    public static class SkillTogglePayloadRegistry
    {
        private static readonly Dictionary<string, SkillPrimitivePlan> s_payloads =
            new Dictionary<string, SkillPrimitivePlan>(StringComparer.Ordinal);

        /// <summary>已注册的关闭载荷计划条数（审计/测试）。</summary>
        public static int Count { get { return s_payloads.Count; } }

        /// <summary>全清（定义库清空 / 重载失败回落 / 退世界链的同批清场点）。</summary>
        public static void Clear()
        {
            s_payloads.Clear();
        }

        /// <summary>按主定义 skillId 查关闭载荷计划（未注册 ⇒ false ⇒ 关闭只移除增益 + 退 CD）。</summary>
        public static bool TryGet(string skillId, out SkillPrimitivePlan payloadPlan)
        {
            payloadPlan = null;
            if (string.IsNullOrEmpty(skillId)) return false;
            return s_payloads.TryGetValue(skillId, out payloadPlan) && payloadPlan != null;
        }

        /// <summary>施放期查表（NULL = 无关闭载荷）。</summary>
        public static SkillPrimitivePlan PlanOf(string skillId)
        {
            SkillPrimitivePlan plan;
            return TryGet(skillId, out plan) ? plan : null;
        }

        /// <summary>
        /// 加载期全量重建：只认「开关开启 + off_payloads 非空」的定义（其余一并不进表 ⇒ 关闭无额外效果）。
        /// <paramref name="acceptedSkillIds"/> = 抽签池接受面（宿主由 built.Plans 重建）；null = 不过滤（xUnit 直测）。
        /// 同批重复 id 保留第一份（与池同口径）。返回注册条数。
        /// </summary>
        public static int Register(
            IEnumerable<SkillDefV3> defs,
            ICollection<string> diagnostics,
            ICollection<string> acceptedSkillIds = null)
        {
            s_payloads.Clear();
            if (defs == null) return 0;

            int applied = 0;
            var processed = new HashSet<string>(StringComparer.Ordinal);
            foreach (SkillDefV3 def in defs)
            {
                if (def == null || string.IsNullOrEmpty(def.SkillId)) continue;
                SkillDefToggleV3 toggle = def.Toggle;
                if (toggle == null || !toggle.Enabled) continue;
                if (toggle.OffPayloads == null || toggle.OffPayloads.Count == 0) continue;
                if (acceptedSkillIds != null && !acceptedSkillIds.Contains(def.SkillId)) continue;

                if (!processed.Add(def.SkillId))
                {
                    AddDiagnostic(diagnostics, def.SkillId,
                        "同批重复定义，其 off_payloads 计划被忽略（抽签池只收第一份，旁表同口径）");
                    continue;
                }

                SkillPrimitivePlan plan;
                string error;
                if (!TryCompileOffPayloadsPlan(def, toggle.OffPayloads, out plan, out error))
                {
                    AddDiagnostic(diagnostics, def.SkillId, "off_payloads 计划编译失败：" + error);
                    continue;
                }
                if (plan == null)
                {
                    AddDiagnostic(diagnostics, def.SkillId, "off_payloads 计划编译结果为空，跳过");
                    continue;
                }

                s_payloads[def.SkillId] = plan;
                applied++;
            }
            return applied;
        }

        private static bool TryCompileOffPayloadsPlan(
            SkillDefV3 def,
            List<SkillDefPayloadV3> offPayloads,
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

            var specs = new List<SkillPayloadSpec>(offPayloads.Count);
            for (int i = 0; i < offPayloads.Count; i++)
            {
                SkillDefPayloadV3 p = offPayloads[i];
                if (p == null) continue;
                specs.Add(new SkillPayloadSpec(p.Kind, SkillDefV3ParamCodec.ToParamMap(p.Params), "", p.Condition, p.Timing));
            }
            if (specs.Count == 0)
            {
                error = "off_payloads 全是空元素";
                return false;
            }
            row.Payloads = specs;

            // 载体计划投送位 = Instant + 空投送参数（理由同 empower 旁表：本计划不是一次投送，
            // 只被宿主以 ExecutePayloads 直接执行载荷；留主定义投送位会把开关技的投送语义带进来）。
            row.Delivery = SkillDelivery.Instant;
            row.DeliveryParams = SkillParamMap.Empty;

            SkillRuntimeExtras extras = SkillRuntimeExtras.Capture(def);
            return SkillPrimitivePlan.TryCompile(row, extras, out plan, out error);
        }

        private static void AddDiagnostic(ICollection<string> diagnostics, string skillId, string message)
        {
            if (diagnostics == null) return;
            diagnostics.Add("[TogglePlan] " + skillId + "：" + message);
        }
    }
}
