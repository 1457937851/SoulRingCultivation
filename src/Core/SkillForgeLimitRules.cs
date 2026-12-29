using System;
using System.Globalization;

namespace DouluoDalu
{
    // ============================================================================================
    // 工坊「填写式」数值的**实时**治理上限校验（纯核心层，零 Unity，可进测试进程）。
    //
    // 为什么要有本表（尘 2026-12-08 用户反馈原话：
    //   「伤害系数最大的一条是 7.36，中位数是 1.00 —— 这种填写式的就不能在输入框后面加一个失效检测吗，
    //     超限就显示红字提示」）：
    //   工坊里 dmg_scale / 半径（四处）/ 目标数 / 召唤数 / 投射物数 / 传送距离 / 引导时长 全是自由输入框，
    //   而治理上限过去只在两个**事后**位置露面——
    //     ① 写门 SkillGovernanceRules.CheckLimits（点保存那一刻才被拒）；
    //     ② lint 黄码（在 lint 文本区，且 max_targets / 召唤数 / 投射物数 / 传送距离**连黄码都没有**）。
    //   玩家填 7.36 时无从知道上限是 10 还是 3 ⇒ 本表把**同一份上限**搬到输入框旁边做即时判定。
    //
    // 三层边界（禁越界，逐条对应工单红线）：
    //   · 本表**只回答「这个值超没超」+ 一句人话**：不拦输入、不钳定义、不改写门行为
    //     （CheckLimits 的判定逻辑与 ClampInPlace 的钳制值都不在本文件里）。
    //   · 上限**一律从 <see cref="SkillGovernanceLimitValues"/> 参数取**（cfg 可调）；
    //     本文件内不得出现上限字面量（10/30/24/3/12/15/40/1800 只能是 limits 字段的值），xUnit 源码锁钉死。
    //     面板调用点传 SkillGovernanceRules.RuntimeLimits（与写门/编辑器 lint **同一个实例**）。
    //   · 「后果」按 <see cref="SkillForgeLimitEnforcement"/> 分档写进尾句——不同字段的真实后果不一样：
    //     写门字段说「保存将被拒绝」；敌军传送是运行期分档（说「施放时将被拒绝」）；
    //     引导时长是运行期钳制（说「运行期将被钳到 N 秒」）。**不许把三种后果说成一句**（那是假声明，
    //     与「UI 诚实度」批同一条纪律）。
    //
    // 未登记字段（面板里还有大量数值键不在这张治理表里）= 返回 false 且 message 为空串，
    // 语义是「本字段没有治理上限，不校验」，**不是**「校验通过了」——调用方据此不渲染任何行。
    // ============================================================================================

    /// <summary>
    /// 治理上限的**生效层**：决定校验红字的尾句该怎么说实话（不是 UI 装饰，是事实的一部分）。
    /// </summary>
    public enum SkillForgeLimitEnforcement
    {
        /// <summary>写门硬拒：超限保存会被 <see cref="SkillGovernanceRules.CheckLimits"/> 拒绝。</summary>
        SaveGate = 0,

        /// <summary>运行期拒绝：定义可保存，但施放时被运行期分档门拒（如敌军传送 15m）。</summary>
        RuntimeReject = 1,

        /// <summary>运行期钳制：定义可保存，运行期静默钳到上限 + 审计（如引导时长 1800s）。</summary>
        RuntimeClamp = 2,

        /// <summary>
        /// **组合生效层**（数值配置批 a2 · spec §20 E5）：自定义定义被写门**拒**，而内置/历史值（不拒载）
        /// 与任何越过载入净化的值都在**运行期被钳**。两种后果同时成立，禁把其中一句省掉
        /// （只说「保存将被拒绝」会让服主以为内置行也拦；只说「运行期钳到 N」会让作者以为能存超帽值）。
        /// <para>单源：尾句由 <see cref="TailOf"/> 一处拼，面板/数值-b 的 UI **禁自拼**这两句。</para>
        /// <para>本项取**隐式序号**（显式写数字会撞本文件的「禁上限字面量」源码锁；枚举不序列化、不进 wire）。</para>
        /// </summary>
        SaveGateAndRuntimeClamp,
    }

    /// <summary>
    /// 工坊字段级实时上限校验（面板显示层的唯一判定真源；写门/钳制不在本表）。
    /// <para>**字段名是"治理语义槽"，不是定义里的键名**：四处半径共用一个 <see cref="FieldRadius"/> 槽
    /// （写门也是同一张 <c>MaxRadiusMeters</c>）；键名→槽名的映射见 <see cref="TargetParamField"/> /
    /// <see cref="DeliveryParamField"/> / <see cref="PayloadParamField"/>，面板不自己写映射。</para>
    /// </summary>
    public static class SkillForgeLimitRules
    {
        // ---- 治理语义槽（与 SkillGovernanceLimitValues 的字段一一对应） ----

        /// <summary>顶层 <c>dmg_scale</c>（= 定义里的键名，同名同义）。</summary>
        public const string FieldDmgScale = "dmg_scale";

        /// <summary>范围半径（四处共用：target_params.radius / delivery_params.radius / delivery_params.splash_radius / payload.params.radius）。</summary>
        public const string FieldRadius = "radius";

        /// <summary>召唤载荷 <c>params.count</c>。</summary>
        public const string FieldSummonCount = "summon_count";

        /// <summary><c>delivery_params.count</c>（投射物数量）。</summary>
        public const string FieldProjectileCount = "projectile_count";

        /// <summary><c>delivery_params.distance</c>（友军口径 = 写门判定值）。</summary>
        public const string FieldFriendlyTeleport = "friendly_teleport_distance";

        /// <summary>敌军传送分档（运行期 <see cref="SkillTeleportRules.EvaluateGoverned"/> 判定）。</summary>
        public const string FieldEnemyTeleport = "enemy_teleport_distance";

        /// <summary>引导时长（<c>def.Channel.Duration</c>，运行期钳制）。</summary>
        public const string FieldChannelSeconds = "channel_seconds";

        /// <summary>伤害载荷 <c>params.stagger</c>（削韧**倍率**；帽同源 <see cref="SkillGovernanceLimitValues.MaxStaggerMul"/>）。</summary>
        public const string FieldStagger = "stagger";

        /// <summary>
        /// 伤害载荷 <c>params.knockback</c>（击退**倍率**，wire 是倍率、显示是米）：
        /// 显示帽 = <see cref="SkillGovernanceLimitValues.MaxKnockbackMul"/> × <see cref="SkillParamRules.KnockbackMetersPerMul"/>。
        /// </summary>
        public const string FieldKnockback = "knockback";

        /// <summary>
        /// 处决线 <c>finisher_window.hp_threshold</c>（5 层编辑器里是 effect.damage 块的 execute 伴随键）：
        /// 帽**按单体/群体差异化**（单体 0.3 / 群体 0.1），分类单源 <see cref="SkillFinisherGovernanceRules.Classify"/>。
        /// <para>因为它需要**定义上下文**（同一字段两种帽），不能用 <see cref="TryCheck"/>（无 def 入参）：
        /// 面板请调 <see cref="TryCheckFinisherThreshold"/>。</para>
        /// </summary>
        public const string FieldFinisherHpThreshold = "finisher_hp_threshold";

        /// <summary>
        /// 块内伤害倍率上限（`payloads[].params.scale`，damage / dot / launch_projectile 三 kind）。
        /// <para>积分-d 单 2（§8 阻塞③）：**独立字段键**，禁复用 <see cref="FieldDmgScale"/>——
        /// 后者的生效层是「写门拒 + 运行期钳」，而写门**根本不查块内 scale**（CheckLimits 只查根 dmg_scale）⇒
        /// 映射过去会让面板对作者说「保存将被拒绝」= 假声明。本槽的生效层是纯 <see cref="SkillForgeLimitEnforcement.RuntimeClamp"/>，
        /// 尾句只说「运行期将被钳到 X」（与 <see cref="SkillPlanRules"/> 的 ClampPayloadScale 同一张尺）。</para>
        /// </summary>
        public const string FieldPayloadScale = "payload_scale";

        // ---- 键名（与写门 SkillGovernanceRules 的私有常量同名同义；那边是 private，这里只做显示层映射，禁改其判定） ----

        private const string KeyRadius = "radius";
        private const string KeySplashRadius = "splash_radius";
        private const string KeyCount = "count";
        private const string KeyDistance = "distance";
        private const string KeyStagger = "stagger";
        private const string KeyKnockback = "knockback";
        private const string KeyScale = "scale";

        // ============================================================================================
        // 键名 → 治理语义槽（面板行渲染用；返回 null = 该键没有治理上限，不校验）
        // ============================================================================================

        /// <summary><c>target_params</c> 域的键映射。</summary>
        public static string TargetParamField(string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            if (string.Equals(key, KeyRadius, StringComparison.Ordinal)) return FieldRadius;
            return null;
        }

        /// <summary>
        /// <c>delivery_params</c> 域的键映射。
        /// <para><c>distance</c> 映射到**友军**槽（= 写门 CheckLimits 的判定值）；敌军分档是运行期逐目标判定，
        /// 面板要用 <see cref="TryCheckTeleportDistance"/> 组合两档，别直接拿友军槽判了事。</para>
        /// </summary>
        public static string DeliveryParamField(string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            if (string.Equals(key, KeyRadius, StringComparison.Ordinal)) return FieldRadius;
            if (string.Equals(key, KeySplashRadius, StringComparison.Ordinal)) return FieldRadius; // 同表：写门也是 MaxRadiusMeters
            if (string.Equals(key, KeyCount, StringComparison.Ordinal)) return FieldProjectileCount;
            if (string.Equals(key, KeyDistance, StringComparison.Ordinal)) return FieldFriendlyTeleport;
            return null;
        }

        /// <summary>
        /// 效果块 <c>payloads[].params</c> 的键映射。只有 <see cref="SkillPayloadKind.Summon"/> 的 <c>count</c>
        /// 有治理上限（写门口径）；<c>stagger</c>/<c>knockback</c> 只被 <see cref="SkillPayloadKind.Damage"/> 消费
        /// （per-kind 放行表），所以只在该 kind 下挂红字；其余 kind 的键不在治理表内 ⇒ null。
        /// </summary>
        public static string PayloadParamField(SkillPayloadKind kind, string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            if (string.Equals(key, KeyRadius, StringComparison.Ordinal)) return FieldRadius;
            if (string.Equals(key, KeyCount, StringComparison.Ordinal) && kind == SkillPayloadKind.Summon) return FieldSummonCount;
            // 块内伤害倍率（积分-d 单 2 §8）：三个消费 scale 的 kind 都挂「运行期钳到 X」提示行。
            // **不映射到 FieldDmgScale**：写门不查块内 scale，说「保存将被拒绝」就是假声明。
            if (string.Equals(key, KeyScale, StringComparison.Ordinal)
                && (kind == SkillPayloadKind.Damage
                    || kind == SkillPayloadKind.Dot
                    || kind == SkillPayloadKind.LaunchProjectile))
            {
                return FieldPayloadScale;
            }
            if (kind == SkillPayloadKind.Damage)
            {
                if (string.Equals(key, KeyStagger, StringComparison.Ordinal)) return FieldStagger;
                if (string.Equals(key, KeyKnockback, StringComparison.Ordinal)) return FieldKnockback;
            }
            return null;
        }

        /// <summary>
        /// 段覆盖位 <c>segments.segments[].params</c> 的键映射（2026-12-08 容器扩扫；与写门**同一条例外**）。
        /// <para><c>radius</c> = 全 kind 消费键 ⇒ 无条件归 <see cref="FieldRadius" />；<c>count</c> 只在
        /// <see cref="SegmentCountGoverned"/>（主载荷含召唤块）成立时才是召唤槽——否则该键与召唤无关，
        /// 写门也不判（lint 已按未知键报红，治理再拒是同错双报）。</para>
        /// </summary>
        public static string SegmentParamField(SkillDefV3 def, string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            if (string.Equals(key, KeyRadius, StringComparison.Ordinal)) return FieldRadius;
            if (string.Equals(key, KeyCount, StringComparison.Ordinal) && SegmentCountGoverned(def)) return FieldSummonCount;
            return null;
        }

        /// <summary>
        /// 段覆盖 <c>count</c> 是否受召唤上限管——判据单源在写门：
        /// <see cref="SkillGovernanceRules.MainPayloadsContainSummon"/>（主载荷含召唤块才判）。
        /// 面板禁自己写一份「主载荷里有没有 summon」（否则两边一把关一放行就是假红字/假放行）。
        /// </summary>
        public static bool SegmentCountGoverned(SkillDefV3 def)
        {
            return SkillGovernanceRules.MainPayloadsContainSummon(def);
        }

        // ============================================================================================
        // 判定
        // ============================================================================================

        /// <summary>取字段治理上限；未登记字段返回 false（limit 无意义）。</summary>
        public static bool TryGetLimit(string field, SkillGovernanceLimitValues limits, out float limit)
        {
            var v = limits ?? SkillGovernanceLimitValues.Defaults;
            switch (field)
            {
                case FieldDmgScale: limit = v.MaxDmgScale; return true;
                // 块内 scale 与根 dmg_scale **同一张尺**（运行期 ClampPayloadScale 读的就是 MaxDmgScale）。
                case FieldPayloadScale: limit = v.MaxDmgScale; return true;
                case FieldRadius: limit = v.MaxRadiusMeters; return true;
                case FieldSummonCount: limit = v.MaxSummonsPerSkillCast; return true;
                case FieldProjectileCount: limit = v.MaxProjectilesPerCast; return true;
                case FieldFriendlyTeleport: limit = v.FriendlyTeleportMaxMeters; return true;
                case FieldEnemyTeleport: limit = v.EnemyTeleportMaxMeters; return true;
                case FieldChannelSeconds: limit = v.MaxChannelSeconds; return true;
                case FieldStagger: limit = v.MaxStaggerMul; return true;
                case FieldKnockback: limit = v.MaxKnockbackMul; return true;
                // 处决线：本表只回答**单体帽**（绝对值域最宽那条）；群体形态的窄帽走 TryCheckFinisherThreshold。
                // 数值配置批 a1（spec §20 E9）：单体帽已 cfg 化 ⇒ 从入参实例取（与群体帽同一张 limits）。
                case FieldFinisherHpThreshold: limit = SkillFinisherGovernanceRules.SingleHpThresholdCapFor(v); return true;
                default: limit = 0f; return false;
            }
        }

        /// <summary>字段的生效层（只对已登记字段有意义；未登记返回 <see cref="SkillForgeLimitEnforcement.SaveGate"/>）。</summary>
        public static SkillForgeLimitEnforcement EnforcementOf(string field)
        {
            switch (field)
            {
                case FieldEnemyTeleport: return SkillForgeLimitEnforcement.RuntimeReject;
                case FieldChannelSeconds: return SkillForgeLimitEnforcement.RuntimeClamp;
                // 积分-d 单 2（§8 阻塞③）：**纯运行期钳**。写门不查块内 scale（CheckLimits 只查根 dmg_scale）
                // ⇒ 尾句绝不能出现「保存将被拒绝」（单源 TailOf:RuntimeClamp 分支只说「运行期将被钳到 X」）。
                case FieldPayloadScale: return SkillForgeLimitEnforcement.RuntimeClamp;
                // 数值配置批 a2（spec §20 E1/E5）：这六格**写门拒 + 运行期钳**双语义同时成立——
                // a2 起 SkillGovernanceRuntimeClamp 在施放/结算期逐键钳（半径四处 / dmg_scale /
                // 召唤数 / 投射物数 / 处决线），所以内置与历史超帽行并非「照原值生效」，而是被钳到帽值。
                case FieldDmgScale:
                case FieldRadius:
                case FieldSummonCount:
                case FieldProjectileCount:
                case FieldFinisherHpThreshold:
                    return SkillForgeLimitEnforcement.SaveGateAndRuntimeClamp;
                default: return SkillForgeLimitEnforcement.SaveGate;
            }
        }

        /// <summary>
        /// 单字段实时校验：**返回 true = 超限**（<paramref name="message"/> 为可直接展示的整句）。
        /// <para>语义选择说明（与签名注释「返回是否超限」对齐）：bool 是**超限标志**，不是"能否校验"——
        /// 想区分"没登记上限"请用 <see cref="TryGetLimit"/>。未超限 / 未登记 / 非有限数值 ⇒ 返回 false 且
        /// <paramref name="message"/> 为空串（面板据此不渲染行——常驻「上限 X」行会挤掉 222px 视口里的其它行）。</para>
        /// <para>上限**只从 <paramref name="limits"/> 取**；NaN/Infinity 不在这里判红（数值合法性单源在面板回弹 +
        /// <see cref="SkillParamSyntax.TryParseNumber"/>），避免同一件事两套口径。</para>
        /// <para><b>整数槽的小数不判</b>（<see cref="IsIntegerSlot"/>）：写门对 max_targets / 召唤数 / 投射物数用的是
        /// <c>int.TryParse</c>，填 <c>24.5</c> 解析失败 ⇒ 写门**不拒**（保存能过）。若这里报「超过上限 24，保存将被拒」
        /// 就又是一句假声明——所以小数按「写门不看这个值」处理，不报。整数溢才报。</para>
        /// </summary>
        public static bool TryCheck(string field, float value, SkillGovernanceLimitValues limits,
                                    out float limit, out string message)
        {
            message = "";
            if (!TryGetLimit(field, limits, out limit)) return false;
            if (float.IsNaN(value) || float.IsInfinity(value)) return false;
            if (IsIntegerSlot(field) && value != (float)Math.Floor(value)) return false; // 与写门 int.TryParse 同口径
            if (value <= limit) return false;
            message = "超过" + SubjectOf(field) + " " + Fmt(DisplayLimitOf(field, limit)) + UnitOf(field) + "，" + TailOf(field, limit);
            return true;
        }

        /// <summary>
        /// 字段上限的**显示值**（含量纲换算）：击退 wire 是倍率、面板/文案按米显示
        /// （米 = 倍率 × <see cref="SkillParamRules.KnockbackMetersPerMul"/>，与执行器写 <c>m_pushForce</c> 同一常量）；
        /// 其余字段 = 上限值本身。
        /// <para>**同源点锁**：测试断言本函数 == <see cref="TryGetLimit"/> × 换算常量（非默认上限表下也成立）——
        /// 把「帽 100 米」写死成字面量的实现必红。</para>
        /// </summary>
        public static float DisplayLimitOf(string field, float limit)
        {
            if (!string.Equals(field, FieldKnockback, StringComparison.Ordinal)) return limit;
            return limit * SkillParamRules.KnockbackMetersPerMul;
        }

        /// <summary>
        /// 处决线单字段实时校验（**带定义上下文**：同一 hp_threshold 在单体/群体形态上帽不同）。
        /// <para>返回值语义与 <see cref="TryCheck"/> 一致：true = 超帽（<paramref name="message"/> 为整句）。
        /// 帽与分类全取自 Core 单源；本函数**不钳定义、不拦输入**，只拼一句实话。</para>
        /// <para>后果尾句：自定义定义会被写门拒（保存将被拒绝）；内置历史定义（带后缀形态 id）只留黄字诊断
        /// （不会拒载），故尾句按 <paramref name="isCustomDefinition"/> 分档——与写门方言一致。</para>
        /// </summary>
        public static bool TryCheckFinisherThreshold(SkillDefV3 def, float value, SkillGovernanceLimitValues limits,
                                                     bool isCustomDefinition, out float limit, out string message)
        {
            message = "";
            limit = SkillFinisherGovernanceRules.HpThresholdCap(def, limits);
            if (def == null) return false;
            if (float.IsNaN(value) || float.IsInfinity(value)) return false;
            if (value <= 0f || value <= limit) return false;
            SkillFinisherAoEClass kind = SkillFinisherGovernanceRules.Classify(def);
            string kindName = SkillFinisherGovernanceRules.ClassName(kind);
            message = "超过" + kindName + "处决线上限 " + Fmt(DisplayLimitOf(FieldFinisherHpThreshold, limit))
                + "（" + Fmt(limit * 100f) + "%），"
                // 数值配置批 a2（spec §20 E5）：内置/历史超帽行不再「只提示」，运行期钳制按同一顶帽生效 ⇒ 尾句据实改口。
                + (isCustomDefinition
                    ? "保存将被拒绝"
                    : "内置定义只提示不拦载，运行期按 " + Fmt(limit) + "（" + Fmt(limit * 100f) + "%）生效");
            return true;
        }

        /// <summary>
        /// 该治理槽是否**整数值域**（目标数 / 召唤数 / 投射物数）：写门 CheckLimits + ClampInPlace 对这些键走
        /// <c>int.TryParse</c>，小数会被它们整条跳过 ⇒ 面板对小数不该声称会拦。
        /// 新增整数上限字段时记得同步本表（漏了只会多报不少报，仍比硬编码安全）。
        /// </summary>
        public static bool IsIntegerSlot(string field)
        {
            switch (field)
            {
                case FieldSummonCount:
                case FieldProjectileCount:
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>
        /// 传送距离双档校验（敌 15 / 友 40 同一张表，尘拍板 G4）：先按**写门**（友军上限）判——
        /// 那一档超了保存就会被拒；再按**运行期分档**（敌军上限）判，但那档只对敌方系目标生效
        /// （<see cref="IsEnemySideTargeting"/>），所以不谎称"保存会被拒"。
        /// 返回 true = 超限，<paramref name="message"/> 取先拦住的那一档。
        /// </summary>
        public static bool TryCheckTeleportDistance(float value, SkillTargeting targeting,
                                                   SkillGovernanceLimitValues limits,
                                                   out float limit, out string message)
        {
            if (TryCheck(FieldFriendlyTeleport, value, limits, out limit, out message)) return true;
            if (IsEnemySideTargeting(targeting) && TryCheck(FieldEnemyTeleport, value, limits, out limit, out message)) return true;
            limit = 0f;
            message = "";
            return false;
        }

        /// <summary>
        /// 该定义是否含 <see cref="SkillPayloadKind.TeleportTargets"/> 载荷——**写门只在此时判 <c>delivery_params.distance</c>**
        /// （<c>SkillGovernanceRules.HasTeleportBlock</c> 条件）。<c>dash</c>/位移形态的 <c>distance</c>
        /// 是位移距离，不归传送上限管；面板不加这道门就会对「冲刺 50 米」误报「保存将被拒绝」——那是假声明。
        /// 判定与写门同一条：**直接委托** <see cref="SkillGovernanceRules.HasTeleportBlock"/>（该函数已枚举器化，
        /// 任一容器含传送块即算），本文件不复制任何判定。
        /// </summary>
        public static bool HasTeleportTargetsPayload(SkillDefV3 def)
        {
            return SkillGovernanceRules.HasTeleportBlock(def);
        }

        /// <summary>
        /// 选目标是否敌方系（决定传送距离该不该按敌军档提示）。与 <see cref="SkillTargeting"/> 枚举一一对应，
        /// 新增取值时编译器不报错 ⇒ 本函数是**显式白名单**：未登记的新枚举值按"非敌方"处理（偏保守，不误报）。
        /// </summary>
        public static bool IsEnemySideTargeting(SkillTargeting targeting)
        {
            switch (targeting)
            {
                case SkillTargeting.EnemyFrontSingle:
                case SkillTargeting.EnemyCone:
                case SkillTargeting.EnemyCircleSelf:
                case SkillTargeting.EnemyCirclePoint:
                case SkillTargeting.EnemyLine:
                    return true;
                default:
                    return false;
            }
        }

        // ---- 人话拼装（单源；面板只加 ⚠ 前缀） ----

        private static string SubjectOf(string field)
        {
            switch (field)
            {
                case FieldFriendlyTeleport: return "友军传送上限";
                case FieldEnemyTeleport: return "敌军传送上限";
                case FieldStagger: return "削韧上限";
                case FieldKnockback: return "击退上限";
                case FieldPayloadScale: return "块内伤害倍率上限";
                default: return "治理上限";
            }
        }

        private static string UnitOf(string field)
        {
            switch (field)
            {
                case FieldRadius:
                case FieldFriendlyTeleport:
                case FieldEnemyTeleport:
                case FieldKnockback:
                    return " 米";
                case FieldSummonCount: return " 只";
                case FieldProjectileCount: return " 发";
                case FieldChannelSeconds: return " 秒";
                case FieldStagger: return " 倍";
                default: return "";
            }
        }

        /// <summary>
        /// **「运行期按 X 生效」半句的单源**（数值配置批 b · spec §20 E5）：面板（治理页、查看已实装技能）
        /// 一律调本方法，**禁自拼**这半句——它是事实陈述（内置/历史超帽行真的会在运行期被钳到该值），
        /// 两处写法一分叉就会出现「一个地方说保存被拒、另一个地方说照原值生效」的假声明。
        /// <para>单位由 <see cref="UnitOf"/> 单源追加（比例类 <c>hp_threshold</c> 无单位后缀）；
        /// 尾句本身不带句号（拼接方决定标点）。</para>
        /// </summary>
        public static string RuntimeEffectiveClause(string field, float limit)
        {
            return "运行期按 " + Fmt(DisplayLimitOf(field, limit)) + UnitOf(field) + " 生效";
        }

        /// <summary>
        /// **查看已实装 / 内置技能**时的一句提示（spec §19 五：「当前世界帽 X，你设定 Y 超出，运行期按 X 生效」）。
        /// <para>未超帽 / 未登记 / 非有限值 ⇒ null（不渲染，零噪声；与 <see cref="TryCheck"/> 同一纪律）。</para>
        /// <para>与写门红字的区别：写门句要说「保存将被拒绝」（作者正在写）；本句只说世界差异（作者在看已存的东西）。
        /// 两句共用同一顶帽与同一半句（<see cref="RuntimeEffectiveClause"/>），因此永远不会口径不一。</para>
        /// </summary>
        public static string InstalledOverCapNote(string field, float value, SkillGovernanceLimitValues limits)
        {
            float limit;
            if (!TryGetLimit(field, limits, out limit)) return null;
            if (float.IsNaN(value) || float.IsInfinity(value)) return null;
            if (IsIntegerSlot(field) && value != (float)Math.Floor(value)) return null;
            if (value <= limit) return null;
            return "当前世界帽 " + Fmt(DisplayLimitOf(field, limit)) + UnitOf(field)
                + "，你设定 " + Fmt(value) + " 超出，" + RuntimeEffectiveClause(field, limit);
        }

        private static string TailOf(string field, float limit)
        {
            switch (EnforcementOf(field))
            {
                case SkillForgeLimitEnforcement.RuntimeReject: return "施放时将被拒绝";
                case SkillForgeLimitEnforcement.RuntimeClamp:
                    return "运行期将被钳到 " + Fmt(DisplayLimitOf(field, limit)) + UnitOf(field);
                // 组合层（E5）：两句都要说，顺序 =「作者动作后果 → 运行时事实」。
                case SkillForgeLimitEnforcement.SaveGateAndRuntimeClamp:
                    return "保存将被拒绝；内置与历史值" + RuntimeEffectiveClause(field, limit);
                default: return "保存将被拒绝";
            }
        }

        private static string Fmt(float v)
        {
            return v.ToString("0.###", CultureInfo.InvariantCulture);
        }
    }
}
