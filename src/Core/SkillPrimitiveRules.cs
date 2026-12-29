using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // 工单 04 切片 B 支撑规则（纯核心层，零 Unity / BepInEx / Harmony / Jotunn 引用）
    // ============================================================================================

    /// <summary>
    /// 受击触发的**时机两档**（片 B6-a 乙案：受击从投送槽搬回触发层，时机改由 `delivery_params.hit_timing` 承载）。
    /// <para>· <see cref="OnBlock"/>（缺省）：格挡成功/弹反时触发 —— 4 条内置 reactive 行的现行为；</para>
    /// <para>· <see cref="OnDamage"/>：受伤结算后触发 —— v4 `trigger.hit_timing` 的元数据种子缺省（m4 两层缺省：
    ///   新卡 UI 种子 = on_damage，而适配器/迁移器缺键回落 = on_block，两层别混）；</para>
    /// <para>· `on_parry`（阶段 2）**刻意不在枚举里**：它需要 patch 原版格挡计时，单独立项，负锁见
    ///   `ForgeFieldMetaTableTests` 的 AssertNoEnum。</para>
    /// </summary>
    public enum SkillHitTiming
    {
        OnDamage,
        OnBlock
    }

    /// <summary>
    /// `reactive_window` 投送形态的状态账本请求生成器：
    /// 统一写入 <see cref="StatusStat.Parry"/> 与 <see cref="StatusStat.CounterAttack"/>（持续 `window` 秒）；
    /// C 波 S1（C10）再增一条可选的 <see cref="StatusStat.BlockStun"/>（弹反时把攻击者定住 S 秒）。
    /// </summary>
    public static class SkillReactiveRules
    {
        /// <summary>
        /// 盾反眩晕秒数的**投送参数键名单源**（C 波 S1 / C10；`delivery=reactive_window` 的形态专属键）。
        /// 三处消费全部引用本常量，禁在别处再写一份字面量：
        /// ① 语法白名单 <see cref="SkillParamRules.DeliveryParamKeys"/>；
        /// ② 形态归属表 `s_deliveryExclusiveOwners`（写进其它投送形态 ⇒ 整条定义编译失败）；
        /// ③ 解析点 `SkillPrimitivePlan.TryBuildDelivery`（→ <see cref="DeliveryPlan.BlockStun"/>）与
        ///    lint 黄 <c>block_stun_over_cap</c>。
        /// 零值语义：**未写 / 0 ⇒ 旧行为**（弹反只踉跄 + 反击，不眩晕）——这是逐位兼容的唯一来源。
        /// </summary>
        public const string BlockStunKey = "block_stun";

        // ============================================================================================
        // 片 B6-a（乙案）：受击 = **触发层**，不再占 delivery 枚举槽。
        //   · `reactive_window` 从「投送形态」降为 **delivery_params 修饰键**（wire 值钉 "1"，同
        //     toggle_origin / ReadsFlagToken 口径：只认字面 "1"，写 "true" 会静默读假）；
        //   · `hit_timing` 是修饰键组的时机枚举（on_damage / on_block）；
        //   · `window` / `charges` 沿用既有共享键（同义：窗口秒数 / 可核销次数）。
        // 两个新键都是**跨载体共用**（instant / projectile / persistent_zone 都能带）⇒ 非形态专属，
        // 不进 s_deliveryExclusiveOwners，也不增专属键冻结数（17 → 16 只因 block_stun 退役摘表）。
        // ============================================================================================

        /// <summary>受击触发标记键（flag 族：只收 "0"/"1"；"1" = 本投送是受击触发的）。</summary>
        public const string ReactiveWindowParamKey = "reactive_window";

        /// <summary>受击触发时机键（枚举族：on_damage / on_block；缺键 = on_block = 4 条内置行的现行为）。</summary>
        public const string HitTimingParamKey = "hit_timing";

        public const string HitTimingOnDamage = "on_damage";
        public const string HitTimingOnBlock = "on_block";

        /// <summary>时机词表的 wire 名单（报错文案 / 外放词表同一份，禁另写）。</summary>
        public static readonly IReadOnlyList<string> HitTimingWireNames = new[] { HitTimingOnDamage, HitTimingOnBlock };

        /// <summary>时机词表报文（`on_damage, on_block`）。</summary>
        public static string HitTimingWireList { get { return string.Join(", ", HitTimingWireNames); } }

        /// <summary>
        /// 受击修饰键组（**唯一名单源**）：C1 空参闸的例外助手与 `IsReactiveModifierOnlySet` 都读这里，
        /// 禁在别处再写一份键名清单。`window` / `charges` 是既有共享数值键（本组只是列出「允许与
        /// reactive_window=1 同时出现」的那几个）。
        /// </summary>
        public static readonly IReadOnlyList<string> ReactiveModifierParamKeys = new[]
        {
            ReactiveWindowParamKey, HitTimingParamKey, "window", "charges"
        };

        /// <summary>该键是否属受击修饰键组（名单单源 = <see cref="ReactiveModifierParamKeys"/>）。</summary>
        public static bool IsReactiveModifierKey(string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            for (int i = 0; i < ReactiveModifierParamKeys.Count; i++)
            {
                if (string.Equals(ReactiveModifierParamKeys[i], key, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        /// <summary>时机 wire → 枚举（大小写**不宽容**：语法层同一道门，禁悄悄接受 `ON_BLOCK`）。</summary>
        public static bool TryParseHitTiming(string raw, out SkillHitTiming timing)
        {
            timing = SkillHitTiming.OnBlock;
            if (string.IsNullOrEmpty(raw)) return false;
            string value = raw.Trim();
            if (string.Equals(value, HitTimingOnDamage, StringComparison.Ordinal))
            {
                timing = SkillHitTiming.OnDamage;
                return true;
            }
            if (string.Equals(value, HitTimingOnBlock, StringComparison.Ordinal))
            {
                timing = SkillHitTiming.OnBlock;
                return true;
            }
            return false;
        }

        /// <summary>时机枚举 → wire（与 <see cref="TryParseHitTiming"/> 同一张词表）。</summary>
        public static string ToWire(SkillHitTiming timing)
        {
            return timing == SkillHitTiming.OnDamage ? HitTimingOnDamage : HitTimingOnBlock;
        }

        /// <summary>
        /// 从 `delivery_params` **原文**读时机（缺键 / 脏值 ⇒ <see cref="SkillHitTiming.OnBlock"/>）。
        /// 运行期单一读点：`DeliveryPlan.HitTiming` 构造时调用本函数；语法层已拦非法 token，这里的回落
        /// 只服务「缺键」与「绕过语法层直构」两条路径。
        /// </summary>
        public static SkillHitTiming ReadHitTiming(string rawParams)
        {
            string raw = SkillParamRules.ReadParamToken(rawParams, HitTimingParamKey);
            SkillHitTiming timing;
            return TryParseHitTiming(raw, out timing) ? timing : SkillHitTiming.OnBlock;
        }

        // ============================================================================================
        // 片 B6-b（乙案宿主层）：受击投送的 window 兜底 + 逐 kind 路由判据（纯核心，零 Unity）。
        // 为什么两件事都在这里：宿主 `SkillPayloadExecutor.ApplyReactiveWindow` 与受击钩子
        // (`CombatPatches` → `SkillReactiveDelivery`) 必须读同一份判据，禁各自再写一遍 kind 白名单
        // （两处各写一份，先改一处就会静默丢友方 buff 或把 counter_attack 当伤害再打一次）。
        // ============================================================================================

        /// <summary>
        /// 受击投送的**兜底窗口秒数**（g5）。自定义 `reactive_window="1"` 行若漏写 `window` 键，
        /// `TryBuildDelivery` 得到 0，旧路径 `Mathf.Max(0.2f, 0)` 会开出 0.2 秒的荒谬反应窗
        /// （受击触发永远等不到）。受击投送接管后统一按本值兜底 —— 与 v4 适配器缺省
        /// `TriggerWindow = 5` 同口径（4 条内置行显式或适配器缺省都是 5，内置行为不变）。
        /// </summary>
        public const float DefaultReactiveWindowSeconds = 5f;

        /// <summary>
        /// 窗口秒数兜底：NaN / ±Inf / 0 / 负值 ⇒ <see cref="DefaultReactiveWindowSeconds"/>，其余原值。
        /// <para><b>唯一调用点</b>：`ApplyReactiveWindow` 的施放期存档。账本 Parry 时长与受击投送计划窗口
        /// 读同一个值 —— 禁在钩子侧再钳一次（两处各钳一次就是两份窗口口径）。</para>
        /// </summary>
        public static float SanitizeWindow(float raw)
        {
            if (float.IsNaN(raw) || float.IsInfinity(raw)) return DefaultReactiveWindowSeconds;
            return raw > 0f ? raw : DefaultReactiveWindowSeconds;
        }

        /// <summary>
        /// 定义层「本行带受击修饰键」（`delivery_params.reactive_window == "1"`）。
        /// <para>读侧只认字面 "1"（与 <see cref="SkillParamRules.ReadsFlagToken"/> 同口径：写 "true" 会静默读假）。</para>
        /// <para>**单源**：定义侧判断（lint 黄码 / 自动描述句式 / 适配器语义）都读这里，
        /// 与运行期 <see cref="DeliveryPlan.IsReactive"/> 同一判据（后者读 <see cref="SkillParamMap"/> 原文）。</para>
        /// </summary>
        public static bool IsReactiveModifierOn(IDictionary<string, string> deliveryParams)
        {
            if (deliveryParams == null) return false;
            string raw;
            if (!deliveryParams.TryGetValue(ReactiveWindowParamKey, out raw)) return false;
            return string.Equals(raw == null ? null : raw.Trim(), "1", StringComparison.Ordinal);
        }

        /// <summary>
        /// 定义层受击判别（= 运行期 <see cref="DeliveryPlan.IsReactive"/> 的**定义侧孪生**）：
        /// legacy `delivery=reactive_window` 或带受击修饰键；**empower 排除**（片 B6-c O1：语法层已整条拒收，
        /// 这里同口径再挡一次，防定义被当成受击窗口劫持赋能态）。
        /// </summary>
        public static bool IsReactiveRow(SkillDelivery kind, IDictionary<string, string> deliveryParams)
        {
            if (kind == SkillDelivery.ReactiveWindow) return true;
            if (kind == SkillDelivery.Empower) return false;
            return IsReactiveModifierOn(deliveryParams);
        }

        /// <summary>
        /// 受击投送目前真正实现的**载体白名单**（片 B6-c g9）：instant / projectile / persistent_zone（+ legacy 枚举值）。
        /// <para>单源：宿主 `SkillReactiveDelivery.Deliver` 只对 projectile / persistent_zone 走载体分支，其余落瞬发批；
        /// lint 黄 `reactive_carrier_unsupported` 读本函数 —— 两边各写一份名单就是「提示与实际分叉」。</para>
        /// <para>为什么 dash_move / channel_hold 不在内：受击那一刻没有「按住引导」的上下文（引导是施放期概念），
        /// 也没有可预期的位移方向（施放已被 ⑨ 桥收成开窗）⇒ 这两个载体在受击链上实际是「瞬发执行载荷」。</para>
        /// </summary>
        public static bool IsReactiveCarrierSupported(SkillDelivery kind)
        {
            return kind == SkillDelivery.Instant
                   || kind == SkillDelivery.Projectile
                   || kind == SkillDelivery.PersistentZone
                   || kind == SkillDelivery.ReactiveWindow;
        }

        /// <summary>
        /// 受击投送里单个效果块的目标归属（逐 kind 路由的判据单源，规格 §5 / 复审裁决 5）。
        /// <para>· <see cref="Attacker"/> = damage / dot / apply_debuff —— 打给攻击者
        ///   （执行器内的 `IsHostileEnemy` 门保留，W18 眩晕死洞由此修实）；</para>
        /// <para>· <see cref="Caster"/> = apply_buff（除下面两个豁免 stat）—— 是给施法者/友方的真 buff；</para>
        /// <para>· <see cref="None"/> = counter_attack / parry 两个 buff（**账本机制载体**：parry 由 Parry 账本
        ///   层表达免伤、counter_attack 已由 damage 块表达，受击语境不挂这两个 buff，防「挂上瞬间弹反已发生」
        ///   与通道④误判）；其余 kind（heal/cleanse/summon/teleport…）本片不路由，受击时不执行。</para>
        /// </summary>
        public enum ReactivePayloadRoute
        {
            None,
            Attacker,
            Caster
        }

        /// <summary>单个效果块的受击路由（判据见 <see cref="ReactivePayloadRoute"/> 的注释；零状态纯函数）。</summary>
        public static ReactivePayloadRoute RouteOf(PayloadPlan p)
        {
            if (p == null) return ReactivePayloadRoute.None;
            switch (p.Kind)
            {
                case SkillPayloadKind.Damage:
                case SkillPayloadKind.Dot:
                case SkillPayloadKind.ApplyDebuff:
                    return ReactivePayloadRoute.Attacker;

                case SkillPayloadKind.ApplyBuff:
                    if (!p.HasBuffStat) return ReactivePayloadRoute.None;
                    if (p.BuffStat == StatusStat.Parry || p.BuffStat == StatusStat.CounterAttack)
                        return ReactivePayloadRoute.None;
                    return ReactivePayloadRoute.Caster;

                default:
                    return ReactivePayloadRoute.None;
            }
        }

        /// <summary>
        /// 受击投送的**两批拆分**（规格 §5 裁决：调用方拆两批，`ExecutePayloads` 签名不动）。
        /// <paramref name="toAttacker"/> 收 damage/dot/apply_debuff，<paramref name="toCaster"/> 收真 buff；
        /// 两个入参列表先清空再填（可复用静态缓冲）。豁免块两批都不进 = 一条都不执行（不是「落到默认批」）。
        /// </summary>
        public static void SplitForReactive(
            IReadOnlyList<PayloadPlan> payloads, List<PayloadPlan> toAttacker, List<PayloadPlan> toCaster)
        {
            if (toAttacker != null) toAttacker.Clear();
            if (toCaster != null) toCaster.Clear();
            if (payloads == null) return;

            for (int i = 0; i < payloads.Count; i++)
            {
                PayloadPlan p = payloads[i];
                ReactivePayloadRoute route = RouteOf(p);
                if (route == ReactivePayloadRoute.Attacker)
                {
                    if (toAttacker != null) toAttacker.Add(p);
                }
                else if (route == ReactivePayloadRoute.Caster)
                {
                    if (toCaster != null) toCaster.Add(p);
                }
            }
        }

        /// <summary>
        /// 盾反眩晕的单次时长上限（秒）。**两处同源读本常量**：
        /// ① 运行时钳制 <see cref="EffectiveBlockStunSeconds"/>（脏值/叠窗合计超顶时钳到本值）；
        /// ② lint 黄 `block_stun_over_cap`（作者写的值超过本值 ⇒ 提示「硬控过久，运行时会被钳」）。
        /// 为什么是黄而不是红：超过上限**能存、能跑**（运行时钳到 3s，不会是无限硬控），作者只需知情；
        /// 硬拒会让「写了 3.5 想表达很强」的定义整条编译失败——与 `armor_break_overkill` 同口径。
        /// 3 秒的来由：C 波规格 §9.3-5 裁决（弹反是高频事件，超过 3s 的硬控将压掉怪物 AI 的反击窗口）。
        /// </summary>
        public const float MaxBlockStunSeconds = 3f;

        public static List<StatusRequest> BuildRequests(
            string sourcePrefix,
            string displayName,
            string sourceLabel,
            float windowSeconds,
            int charges,
            float counterDamage,
            float stunSeconds = 0f)
        {
            var list = new List<StatusRequest>(3);
            if (windowSeconds <= 0f) return list;

            string prefix = string.IsNullOrEmpty(sourcePrefix) ? "skill:reactive" : sourcePrefix;
            string label = sourceLabel ?? "";
            int safeCharges = charges > 0 ? charges : 1;

            list.Add(new StatusRequest
            {
                SourceKey = prefix + ":parry",
                DisplayName = string.IsNullOrEmpty(displayName) ? "格挡弹反" : (displayName + "·弹反"),
                SourceLabel = label,
                Stat = StatusStat.Parry,
                Value = 1f,
                MaxStacks = 1,
                Duration = windowSeconds,
                Charges = safeCharges
            });

            if (counterDamage > 0f)
            {
                list.Add(new StatusRequest
                {
                    SourceKey = prefix + ":counter",
                    DisplayName = string.IsNullOrEmpty(displayName) ? "格挡反击" : (displayName + "·反击"),
                    SourceLabel = label,
                    Stat = StatusStat.CounterAttack,
                    Value = counterDamage,
                    MaxStacks = 1,
                    Duration = windowSeconds,
                    Charges = safeCharges
                });
            }

            // C 波 S1（C10）：弹反眩晕——只有作者写了 > 0 的秒数才追加条目（缺省 ⇒ 本列表逐位旧行为：
            // 不追加 ⇒ 账本里没有 BlockStun ⇒ 弹反分支读不到值 ⇒ 只踉跄不眩晕）。
            // 次数/时长与 Parry 同口径（同一窗口、同一次数）：每弹反一次核销一层（层数用完即移除）。
            float stun = EffectiveBlockStunSeconds(stunSeconds);
            if (stun > 0f)
            {
                list.Add(new StatusRequest
                {
                    SourceKey = prefix + ":" + BlockStunKey,
                    DisplayName = string.IsNullOrEmpty(displayName) ? "格挡眩晕" : (displayName + "·眩晕"),
                    SourceLabel = label,
                    Stat = StatusStat.BlockStun,
                    Value = stun,
                    MaxStacks = 1,
                    Duration = windowSeconds,
                    Charges = safeCharges
                });
            }

            return list;
        }

        /// <summary>
        /// 弹反眩晕的秒数口径（C 波 S1 / C10）。**返回值 0 = 不眩晕**（调用方不得施加、也不得核销次数），
        /// 非 0 = 本次应施加的眩晕秒数（已钳到 <see cref="MaxBlockStunSeconds"/>）。
        /// <para>· 未写 / 0 / 负值 / NaN / ±Inf ⇒ 0：脏值一律不眩晕（禁把 Inf 传进眩晕组件）；</para>
        /// <para>· 超 <see cref="MaxBlockStunSeconds"/> ⇒ 钳到上限（黄 lint 已提前告知作者，运行时不静默超发）；</para>
        /// <para>· 入参口径：既接受「作者写的秒数」（<see cref="BuildRequests"/> 落库前），
        ///   也接受「账本合计秒数」（宿主弹反点 `GetStat(BlockStun)` —— 多个窗口叠加时合计可能超顶，同一道钳兜住）。</para>
        /// <para>**攻击者身份过滤不在本函数**：`DdEnemyDebuffs.ApplyStun` 已是「player / tamed / dead 不施加」的单源
        /// 早退口（沿用 `root` 的同一条门序），宿主只需以它的返回值作『真施加成功』判据。</para>
        /// </summary>
        public static float EffectiveBlockStunSeconds(float stunSeconds)
        {
            if (float.IsNaN(stunSeconds) || float.IsInfinity(stunSeconds)) return 0f;
            if (stunSeconds <= 0f) return 0f;
            return stunSeconds > MaxBlockStunSeconds ? MaxBlockStunSeconds : stunSeconds;
        }

        /// <summary>
        /// 真身期 reactive_window 窗口延长纯数学：base + extension（extension 仅在真身期由调用方传入非零值）。
        /// 工单 06（M5）切片 C P5 盾反：DefenseShield 档真身期窗口 +1s（TrueBodyRules.ParryWindowExtensionSeconds）。
        /// </summary>
        public static float ComputeReactiveWindow(float baseWindow, float extensionSeconds)
        {
            float w = baseWindow > 0f ? baseWindow : 0f;
            float e = extensionSeconds > 0f ? extensionSeconds : 0f;
            return Math.Max(0f, w + e);
        }
    }

    /// <summary>
    /// 模块组装化批 B2：**引导载体 = 触发层**（与片 B6-a「受击 = 触发层」同构）。
    /// <para>
    /// 旧编码把 `delivery=channel_hold` 当成投送形态本身，投送载体槽被引导占死（一槽一载体）⇒ 引导技
    /// 无法携带 projectile 等载体。B2 改法与受击完全对称：
    /// · v3 线：`delivery` = **作者载体**（instant/projectile/...）+ `delivery_params.channel_hold="1"`
    ///   （flag 族钉 "1"）+ 共享键 `duration` / `lock_move` / `interval`；
    /// · v4 五层模型：`trigger.kind=channel_hold` + `delivery.kind=作者载体`；
    /// · legacy 双轨保留：`delivery=channel_hold`（无载体）继续按旧路走（旧库/旧 CSV 不变）。
    /// </para>
    /// <para>
    /// **单源纪律**：本类是「这行是不是引导」「引导的 tick 缺省是多少」「修饰键组有哪些」三件事的唯一判据，
    /// 语法层 / 运行期（<see cref="DeliveryPlan.IsChannel"/>）/ 积分计价 / lint / 适配器 / 迁移器 / 面板读写
    /// 全部转调这里，禁各写一份字面量。
    /// </para>
    /// </summary>
    public static class SkillChannelCarrierRules
    {
        /// <summary>
        /// 引导触发标记键（flag 族：只收 "0"/"1"；"1" = 本投送是「按住引导」触发）。
        /// <para>v3 里它住在 `delivery_params`（与 <see cref="SkillReactiveRules.ReactiveWindowParamKey"/> 同层同族），
        /// 值只认字面 "1"（`ReadsFlagToken` 口径：写 "true" 会静默读假，值域由语法层把关）。</para>
        /// </summary>
        public const string ChannelHoldParamKey = "channel_hold";

        /// <summary>
        /// 引导专属环绕标记键（flag 族钉 "1"）：载体=projectile 且本键=1 ⇒ 引导期投射物绕身（万剑归宗玩法）。
        /// <para>批 B2 只做语法/编码面（白名单 + flag 族 + 计价），绑定与运行期生成器归批 B3。</para>
        /// </summary>
        public const string GuideOrbitParamKey = "guide_orbit";

        /// <summary>
        /// 环绕朝向键（枚举族）：`guide_orbit=1` 时环绕体的朝向目标。
        /// <para>四值词表见 <see cref="OrbitFacingWireNames"/>；B2 只登记语法（枚举族 + 值域），消费归批 B3。</para>
        /// </summary>
        public const string OrbitFacingParamKey = "orbit_facing";

        /// <summary>
        /// 蓄力齐放标记键（flag 族钉 "1"，D22/F10）：引导×投射物期间**只蓄不发**（每拍照扣魂），
        /// 松手 / 到期 / 魂力耗尽结算时把已蓄把数**一次齐放**（上限 = <see cref="OrbitVolleyRules.MaxVolleyCount"/> 12 把）。
        /// <para>与 <see cref="GuideOrbitParamKey"/> 同为引导专属修饰键（非形态专属）；运行期消费 =
        /// <c>DdPrimitiveChannel</c> 蓄力分支 + <see cref="SkillChargeReleaseRules"/>。</para>
        /// </summary>
        public const string ChargeReleaseParamKey = "charge_release";

        /// <summary>环绕朝向四值（wire 名单单源：语法层值域 / 下拉选项 / 中文标签三处共用）。</summary>
        public static readonly IReadOnlyList<string> OrbitFacingWireNames = new[]
        {
            OrbitFacingAim, OrbitFacingUp, OrbitFacingDown, OrbitFacingOutward
        };

        public const string OrbitFacingAim = "aim";
        public const string OrbitFacingUp = "up";
        public const string OrbitFacingDown = "down";
        public const string OrbitFacingOutward = "outward";

        /// <summary>
        /// 环绕朝向**缺省值**（单源）：
        /// <list type="bullet">
        /// <item>meta 行缺省（面板未写时的显示值 = `ForgeModelDefaults.ProjectileOrbitFacing` 引用本值）；</item>
        /// <item>迁移器稀疏省键基准（与缺省相等就不落键）；</item>
        /// <item>运行期缺键/脏值回落（<see cref="ReadOrbitFacing"/> / <c>DeliveryPlan.OrbitFacing</c>）。</item>
        /// </list>
        /// <para>**= `down`（2026-12-11 监工裁决）**：规格 R2 §5「环绕朝下 → 齐射前向」与旧万剑归宗视觉
        /// （数学单源已复刻朝下 180°）同口径。旧 meta 记录的 `aim` 缺省作废（百科全书该行以 R2 规格为准）。</para>
        /// </summary>
        public const string OrbitFacingDefault = OrbitFacingDown;

        /// <summary>
        /// 引导期**脉冲间隔（tick）缺省秒数**——单源：
        /// ① 运行期 <c>DdPrimitiveChannel.InitFromPlan</c>（`interval` 缺省时的回落值）；
        /// ② 积分计价 <c>SkillForgeIntegralRules</c> 的「引导总弹数」公式（`floor(duration/tick)+1` 终段）。
        /// 两处必须同一个数，否则「工坊显示的总弹数」与「端内实际弹数」会分叉。
        /// </summary>
        public const float ChannelTickDefaultSeconds = 0.5f;

        /// <summary>
        /// 引导修饰键组：与 `channel_hold=1` 同时出现的那几个键
        /// （标记本身 + 通道侧共享键 + 引导专属键）。
        /// <para>用途有二：① 面板切载体时**保留键**（否则切到 projectile 会把 duration 静默删掉 = 引导 0 秒死配置）；
        /// ② 语法层/运行期的「这行是引导」判据不允许依赖别的键。</para>
        /// </summary>
        public static readonly IReadOnlyList<string> ChannelCarrierParamKeys = new[]
        {
            ChannelHoldParamKey, "duration", "lock_move", "interval", GuideOrbitParamKey, OrbitFacingParamKey,
            ChargeReleaseParamKey
        };

        /// <summary>该键是否属引导修饰键组（名单单源 = <see cref="ChannelCarrierParamKeys"/>）。</summary>
        public static bool IsChannelCarrierKey(string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            for (int i = 0; i < ChannelCarrierParamKeys.Count; i++)
            {
                if (string.Equals(ChannelCarrierParamKeys[i], key, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        /// <summary>
        /// 定义层「本行带引导修饰键」（`delivery_params.channel_hold == "1"`）。
        /// 读侧只认字面 "1"（与 <see cref="SkillParamRules.ReadsFlagToken"/> 同口径）。
        /// </summary>
        public static bool IsChannelModifierOn(IDictionary<string, string> deliveryParams)
        {
            if (deliveryParams == null) return false;
            string raw;
            if (!deliveryParams.TryGetValue(ChannelHoldParamKey, out raw)) return false;
            return string.Equals(raw == null ? null : raw.Trim(), "1", StringComparison.Ordinal);
        }

        /// <summary>
        /// 定义层引导判别（= 运行期 <see cref="DeliveryPlan.IsChannel"/> 的定义侧孪生）：
        /// legacy `delivery=channel_hold` 或带引导修饰键；**empower 排除**（赋能不发射载荷，引导语义无意义，
        /// 与受击侧 O1 同口径）。
        /// </summary>
        public static bool IsChannelRow(SkillDelivery kind, IDictionary<string, string> deliveryParams)
        {
            if (kind == SkillDelivery.ChannelHold) return true;
            if (kind == SkillDelivery.Empower) return false;
            return IsChannelModifierOn(deliveryParams);
        }

        /// <summary>
        /// 引导目前真正实现的**载体白名单**（批 B2）：`instant`（无载体，legacy 语义）+ `projectile`
        /// （逐 tick 齐射，伤害骑弹命中）。
        /// <para>zone / chain 显式不开（「有 instant 等价替代」+ 运行期没有逐 tick 派发它们的语义），
        /// 语法层拒收、矩阵禁格、lint 红三处同口径，禁单点放行。</para>
        /// </summary>
        public static bool IsChannelCarrierSupported(SkillDelivery kind)
        {
            return kind == SkillDelivery.Instant
                   || kind == SkillDelivery.Projectile
                   || kind == SkillDelivery.ChannelHold;
        }

        /// <summary>
        /// 语法层/运行期的载体白名单报文（报错文案 + 文档共用一句人话）。
        /// </summary>
        public const string SupportedCarrierWireList = "instant / projectile";

        /// <summary>环绕朝向 wire → 是否在四值闭集内（大小写不宽容，与其它枚举键同口径）。</summary>
        public static bool TryParseOrbitFacing(string raw, out string wire)
        {
            wire = OrbitFacingDefault;
            if (string.IsNullOrEmpty(raw)) return false;
            string value = raw.Trim();
            for (int i = 0; i < OrbitFacingWireNames.Count; i++)
            {
                if (!string.Equals(OrbitFacingWireNames[i], value, StringComparison.Ordinal)) continue;
                wire = OrbitFacingWireNames[i];
                return true;
            }
            return false;
        }

        /// <summary>
        /// 从 `delivery_params` **原文**读环绕朝向（缺键 / 脏值 ⇒ 缺省 <see cref="OrbitFacingDefault"/> = `down`）。
        /// <para>运行期单一读点：<c>DeliveryPlan.OrbitFacing</c> 构造时调用本函数；语法层已拦非法 token，
        /// 这里的回落只服务「缺键」与「绕过语法层直构」两条路径（与受击侧 <c>ReadHitTiming</c> 同构）。</para>
        /// </summary>
        public static string ReadOrbitFacing(string rawParams)
        {
            string canonical;
            string raw = SkillParamRules.ReadParamToken(rawParams, OrbitFacingParamKey);
            return TryParseOrbitFacing(raw, out canonical) ? canonical : OrbitFacingDefault;
        }

        /// <summary>
        /// `guide_orbit` 是否开启（flag 族：只认字面 "1"，与 `channel_hold` / `toggle_origin` 同口径）。
        /// <para>定义侧（描述句式）与运行期（<c>DeliveryPlan.GuideOrbit</c>）共用这一个判据，禁各写一份。</para>
        /// </summary>
        public static bool IsGuideOrbitOn(IDictionary<string, string> deliveryParams)
        {
            if (deliveryParams == null) return false;
            string raw;
            if (!deliveryParams.TryGetValue(GuideOrbitParamKey, out raw)) return false;
            return string.Equals(raw == null ? null : raw.Trim(), "1", StringComparison.Ordinal);
        }

        /// <summary>
        /// `charge_release` 是否开启（flag 族：只认字面 "1"）。
        /// <para>定义侧（描述句式）与运行期（<c>DeliveryPlan.ChargeRelease</c>）共用这一个判据，禁各写一份。</para>
        /// </summary>
        public static bool IsChargeReleaseOn(IDictionary<string, string> deliveryParams)
        {
            if (deliveryParams == null) return false;
            string raw;
            if (!deliveryParams.TryGetValue(ChargeReleaseParamKey, out raw)) return false;
            return string.Equals(raw == null ? null : raw.Trim(), "1", StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// 将 <see cref="SkillPrimitivePlan"/> 与魂技属性收口为 `PassiveEngine.EvaluateScopeModifier` 所需标签组。
    /// </summary>
    public static class SkillScopeTagRules
    {
        public static string MapSchoolToScope(string school)
        {
            if (string.IsNullOrEmpty(school)) return "";
            string s = school.Trim();
            if (s == "控制") return PassiveScopeTags.Control;
            if (s == "治疗") return PassiveScopeTags.Heal;
            if (s == "防御") return PassiveScopeTags.Shield;
            return PassiveScopeTags.Normalize(s);
        }

        /// <summary>
        /// 一发技能命中的被动 scope 标签集合（元素 / 主类型 / 流派 / 瞄准 / 投送 / 效果块 / 武魂体系）。
        /// refine#6 P0-#1①：**伤害组成各段类型也算本技能的类型标签**——否则「只写 composition 不写 type」时
        /// 火/冰这类按类型加伤的被动一条都匹配不上，组成里的火伤等于白写。
        /// 说明：<paramref name="element"/> 是**技能级元素亲和**，它会进标签并被所有段共享——这是正确语义
        /// （整发技能都带这个元素烙印）；分段之间的差异只由「段类型标签」承担（见
        /// <see cref="CollectTagsForDamageType"/>）。
        /// </summary>
        public static List<string> CollectTags(
            SkillPrimitivePlan plan,
            string element,
            string primaryType,
            WuhunArchetype archetype)
        {
            return CollectTagsCore(plan, element, primaryType, archetype, true, true);
        }

        /// <summary>
        /// G10 逐段乘区专用：只把 `<paramref name="damageType"/>` 这一段自己的类型算进标签，
        /// **不**展开组成其它段、也**不**带效果块自身的主类型——否则每段都会拿到整发技能的全部类型标签，
        /// 「按段类型分别加伤」会退化成「整段同倍率」。
        /// 段类型同样走 <see cref="MapDamageWireToScope"/>（pickaxe → blunt），与
        /// <see cref="CollectTags"/> 的效果块类型路径同一张映射表——两处不各写一份归属规则。
        /// </summary>
        public static List<string> CollectTagsForDamageType(
            SkillPrimitivePlan plan,
            string element,
            string damageType,
            WuhunArchetype archetype)
        {
            return CollectTagsCore(plan, element, MapDamageWireToScope(damageType), archetype, false, false);
        }

        private static List<string> CollectTagsCore(
            SkillPrimitivePlan plan,
            string element,
            string primaryType,
            WuhunArchetype archetype,
            bool expandComposition,
            bool includePayloadTypes)
        {
            var tags = new List<string>();
            AddNormalized(tags, element);
            AddNormalized(tags, primaryType);

            if (plan != null)
            {
                string sch = MapSchoolToScope(plan.School);
                AddNormalized(tags, sch);

                switch (plan.Targeting.Kind)
                {
                    case SkillTargeting.EnemyCircleSelf:
                    case SkillTargeting.EnemyCirclePoint:
                    case SkillTargeting.EnemyCone:
                    case SkillTargeting.EnemyLine:
                        AddNormalized(tags, PassiveScopeTags.Aoe);
                        break;
                }

                switch (plan.Delivery.Kind)
                {
                    case SkillDelivery.Projectile:
                        AddNormalized(tags, PassiveScopeTags.Projectile);
                        // 退役批 R3a：`pattern=splash` 的 AoE 标记随 delivery 级 pattern 机制退役
                        // （溅射仍由 `splash_radius > 0` 的独立判据表达）。
                        break;
                    case SkillDelivery.ChannelHold:
                        AddNormalized(tags, PassiveScopeTags.Channel);
                        AddNormalized(tags, PassiveScopeTags.Aoe);
                        break;
                    case SkillDelivery.DashMove:
                        AddNormalized(tags, PassiveScopeTags.Dash);
                        break;
                    case SkillDelivery.PersistentZone:
                        AddNormalized(tags, PassiveScopeTags.Aoe);
                        break;
                }

                for (int i = 0; i < plan.Payloads.Count; i++)
                {
                    PayloadPlan p = plan.Payloads[i];
                    if (p == null) continue;
                    switch (p.Kind)
                    {
                        case SkillPayloadKind.Damage:
                        case SkillPayloadKind.Dot:
                            if (includePayloadTypes && p.HasDamageType)
                            {
                                AddNormalized(tags, MapDamageWireToScope(SkillDamageTypeVocabulary.ToWire(p.DamageType)));
                            }
                            if (expandComposition && p.Composition != null && p.Composition.Ratios != null)
                            {
                                // 组成各段类型进标签（①）：段类型与「主类型」两条来源都归一进 scope tag
                                // （R3a2：`secondary_type` 键机制已删 ⇒ 不再有副类型来源）
                                for (int k = 0; k < p.Composition.Ratios.Count; k++)
                                {
                                    AddNormalized(tags, MapDamageWireToScope(p.Composition.Ratios[k].Type));
                                }
                            }
                            break;
                        case SkillPayloadKind.ApplyDebuff:
                            if (!p.HasDebuffKind || p.DebuffKind != SkillDebuffKind.Dot)
                            {
                                AddNormalized(tags, PassiveScopeTags.Control);
                            }
                            break;
                        case SkillPayloadKind.HealResource:
                        case SkillPayloadKind.Cleanse:
                            AddNormalized(tags, PassiveScopeTags.Heal);
                            break;
                        case SkillPayloadKind.AllyDamageShare:
                            AddNormalized(tags, PassiveScopeTags.Shield);
                            break;
                        case SkillPayloadKind.ApplyBuff:
                            if (p.HasBuffStat && (p.BuffStat == StatusStat.ShieldHP
                                || p.BuffStat == StatusStat.BlockValueFlat
                                || p.BuffStat == StatusStat.BlockReducePct
                                || p.BuffStat == StatusStat.ArmorPct
                                || p.BuffStat == StatusStat.ArmorFlat))
                            {
                                AddNormalized(tags, PassiveScopeTags.Shield);
                            }
                            break;
                    }
                }
            }

            if (archetype == WuhunArchetype.OffenseBow || archetype == WuhunArchetype.OffenseCrossbow)
            {
                AddNormalized(tags, PassiveScopeTags.Ranged);
            }
            else if (archetype == WuhunArchetype.OffenseTwoHanded)
            {
                AddNormalized(tags, PassiveScopeTags.TwoHanded);
            }

            return tags;
        }

        private static void AddNormalized(List<string> list, string raw)
        {
            string norm = PassiveScopeTags.Normalize(raw);
            if (norm.Length > 0 && !list.Contains(norm)) list.Add(norm);
        }

        /// <summary>
        /// 伤害类型 wire 串归一为被动 scope 标签：镐（pickaxe）属钝系，归一为 <see cref="PassiveScopeTags.Blunt"/>，
        /// 使 W15 P03/P08 的 scope_tag=blunt 能命中三把镐技的伤害标签。其余 wire 串原样透传。
        /// </summary>
        private static string MapDamageWireToScope(string wire)
        {
            if (wire == "pickaxe") return PassiveScopeTags.Blunt;
            return wire;
        }
    }

    /// <summary>
    /// `dash_move` 真物理碰撞分步扫掠的纯规则常量与安全夹紧函数。
    /// </summary>
    public static class SkillDashPhysicsRules
    {
        public const float StepSizeMeters = 0.5f;
        public const float MinWalkableNormalY = 0.6f;
        public const float MaxStepUpMeters = 1.8f;
        public const float MaxSafeDropMeters = 6.0f;
        public const float SafetyStopMargin = 0.25f;
        public const float GroundProbeUp = 1.5f;
        public const float GroundProbeDistance = 8.0f;
        public const float StepClearance = 0.55f;

        public static int ComputeStepCount(float totalDistance, float stepSize = StepSizeMeters)
        {
            if (totalDistance <= 0f) return 0;
            float s = stepSize > 0.05f ? stepSize : StepSizeMeters;
            return Math.Max(1, (int)Math.Ceiling(totalDistance / s));
        }

        public static bool IsWalkableTerrainSlope(bool isTerrainLayer, float normalY)
        {
            return isTerrainLayer && normalY > MinWalkableNormalY;
        }

        public static float ComputeSafeAdvance(float hitDistance, float safetyMargin = SafetyStopMargin)
        {
            if (float.IsNaN(hitDistance) || hitDistance <= 0f) return 0f;
            float margin = Math.Max(0f, safetyMargin);
            return Math.Max(0f, hitDistance - margin);
        }

        public static bool IsGroundStepSafe(bool hasGround, float currentY, float groundY)
        {
            if (!hasGround) return false;
            float dy = groundY - currentY;
            if (dy > MaxStepUpMeters) return false;
            if (dy < -MaxSafeDropMeters) return false;
            return true;
        }

        // ---------------- M8-R3-c/C31：落点水面与地牢（室内）边界纯判定 ----------------

        /// <summary>
        /// 水面拒绝阈值 = **原版膝盖水深**（米）。取证：`assembly_valheim` 的
        /// `Character.InLiquidKneeDepth(float depth)` 即 `depth > 0.4f`（与 `InLiquidKneeDepth()` 同口径）。
        /// 比膝盖更浅的浅滩落点仍然放行（涉水而过是原版允许的），再深就是游泳 = 不该当落点。
        /// </summary>
        public const float WaterRejectionDepthMeters = 0.4f;

        /// <summary>
        /// “无水”哨兵值：原版 `Floating.GetLiquidLevel(Vector3, float, LiquidType)` 在无水体命中时返回 `-10000f`。
        /// 低于本值的输入一律当作「这里没水」（绝不参与水位比较，避免 `波谷/深海平面` 被误判成干地）。
        /// </summary>
        public const float NoWaterLevel = -1000f;

        /// <summary>
        /// 落点是否已经在水面之下深过阈值（C31 ①）：`waterLevel - groundY > maxDepth` 则拒绝。
        /// 纯函数（无 Unity 依赖，xUnit 可直测）：
        /// <list type="bullet">
        /// <item>`waterLevel` 取不到（&lt; <see cref="NoWaterLevel"/>）或 NaN ⇒ **返回 false（放行）**：
        ///   判不了就不改变旧行为，这是本项目「缺省=旧行为」的硬要求。</item>
        /// <item>只比水深不比高度：干地（groundY &gt;= waterLevel）恒放行。</item>
        /// </list>
        /// 调用侧真值：地面高 = 贴地射线命中点 y；水面高 = `Floating.GetLiquidLevel(point, 0f)`
        /// 与海洋水位 `ZoneSystem.instance.m_waterLevel` 取大值（`TraversalRuntime.ResolveWaterSurface`）。
        /// </summary>
        public static bool IsUnderwaterLanding(float groundY, float waterLevel, float maxDepth = WaterRejectionDepthMeters)
        {
            if (float.IsNaN(groundY) || float.IsNaN(waterLevel)) return false;
            if (waterLevel < NoWaterLevel) return false;
            float limit = maxDepth > 0f ? maxDepth : 0f;
            return waterLevel - groundY > limit;
        }

        /// <summary>
        /// 起点与落点是否分属**不同地牢/室内域**（C31 ②）。
        /// 原版语义取证：`Character.InInterior(Vector3 position)` 的实现就是 `return position.y &gt; 3000f;`
        /// —— 地牢内部件被整体抬到 y &gt; 3000 的偏移域，所以「室内/室外」在原版眼里就是一个高度阈值。
        /// 两个布尔值不等价 ⇒ 这一步跨了域边界（外面闪进地牢 / 里面闪出虚空），必须停在上一个安全点。
        /// 纯函数，由调用侧用 `Character.InInterior(point)` 取两个布尔。
        /// </summary>
        public static bool IsDomainCrossing(bool startInsideInterior, bool candidateInsideInterior)
        {
            return startInsideInterior != candidateInsideInterior;
        }
    }

    /// <summary>
    /// 负载倍率与默认减益参数口径（当 CSV 未显式填写可选参数时的统一值）。
    /// </summary>
    public static class SkillPayloadScaleRules
    {
        public const float DefaultDotTickScale = 0.35f;
        public const float DefaultSlowPct = 40f;
        public const float DefaultAttackSlowPct = 35f;
        public const float DefaultVulnPct = 20f;
        public const float DefaultStunDuration = 2.0f;
        public const float DefaultTauntDuration = 5.0f;
        public const float DefaultDebuffDuration = 4.0f;
        /// <summary>dot 缺省存续秒数（运行期 <see cref="SkillPayloadExecutor.ExecuteDot"/> 与自动描述同源）。</summary>
        public const float DefaultDotDurationSeconds = 4f;
        /// <summary>dot 缺省跳间隔秒数（interval 未写/≤0 时）。</summary>
        public const float DefaultDotIntervalSeconds = 1f;
        /// <summary>dot 跳间隔下限秒数（正但过小时钳到本值）。</summary>
        public const float MinDotIntervalSeconds = 0.2f;

        public static float ComputePayloadCoeff(float payloadScale, float payloadRatio, float deliveryScale, float fallbackScale = 1f)
        {
            float s = payloadScale > 0f ? payloadScale : fallbackScale;
            float r = payloadRatio > 0f ? payloadRatio : 1f;
            float d = deliveryScale > 0f ? deliveryScale : 0f;
            return Math.Max(0f, s * r * d);
        }

        /// <summary>dot 生效存续秒数：≤0/未写 ⇒ <see cref="DefaultDotDurationSeconds"/>（运行期与自动描述同源）。</summary>
        public static float EffectiveDotDuration(float rawSeconds)
        {
            return rawSeconds > 0f ? rawSeconds : DefaultDotDurationSeconds;
        }

        /// <summary>dot 生效跳间隔：≤0/未写 ⇒ <see cref="DefaultDotIntervalSeconds"/>；正但过小钳到 <see cref="MinDotIntervalSeconds"/>。</summary>
        public static float EffectiveDotInterval(float rawSeconds)
        {
            if (rawSeconds <= 0f) return DefaultDotIntervalSeconds;
            return rawSeconds < MinDotIntervalSeconds ? MinDotIntervalSeconds : rawSeconds;
        }

        public static float DefaultDurationForDebuff(SkillDebuffKind kind)
        {
            switch (kind)
            {
                case SkillDebuffKind.Stun: return DefaultStunDuration;
                case SkillDebuffKind.Taunt: return DefaultTauntDuration;
                default: return DefaultDebuffDuration;
            }
        }
    }
}
