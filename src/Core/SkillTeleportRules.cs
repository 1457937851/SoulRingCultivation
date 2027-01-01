using System;
using System.Globalization;

namespace DouluoDalu
{
    /// <summary>他人传送服务器校验的判定档位（M8-13c G3）。</summary>
    public enum SkillTeleportVerdict
    {
        /// <summary>放行：定义存在、距离在授权上限内、不跨域、目标归属可解析。</summary>
        Allowed = 0,
        /// <summary>拒绝：任一硬判定不过 ⇒ 不投递、目标端不执行。</summary>
        Rejected = 1,
    }

    /// <summary>
    /// 他人传送服务器校验的拒绝原因码（闭集枚举，线上按整数值传输；
    /// 人话映射单源在 <see cref="SkillTeleportRules.DescribeReason"/>）。
    /// </summary>
    public enum SkillTeleportReasonCode
    {
        /// <summary>服务器查不到该技能定义，或该定义没有 <c>teleport_targets</c> 效果块。</summary>
        NoDefinition = 0,
        /// <summary>传送距离超出授权上限（名义距离 × 1.25）。</summary>
        TooFar = 1,
        /// <summary>落点与起点跨地牢/室内域边界。</summary>
        DomainCrossing = 2,
        /// <summary>目标在服务器视角不可解析，或不在该定义 targeting 过滤的可见集合内。</summary>
        BadTarget = 3,
        /// <summary>mp-client-restrict-relax（R5）：服务器对同一玩家的传送请求频率上限（每 10 秒 N 次）。</summary>
        RateLimited = 4,
    }

    /// <summary>一次他人传送请求的服务器判定结果（纯数据，可序列化上报 14 单治理面板）。</summary>
    public sealed class SkillTeleportResult
    {
        public SkillTeleportVerdict Verdict;
        /// <summary>服务器从**自己的权威定义**算出来的名义传送距离（米，1..40 收口）。</summary>
        public float AuthorizedMeters;
        /// <summary>允许的上限 = 名义距离 × <see cref="SkillTeleportRules.BudgetTolerance"/>。</summary>
        public float LimitMeters;
        /// <summary>载荷报告的水平距离（施法者起点 → 落点，米）。</summary>
        public float TargetDistanceMeters;
        public bool DomainCrossing;
        public string Reason = "";
        public SkillTeleportReasonCode ReasonCode;
    }

    /// <summary>
    /// 他人传送服务器校验的**纯判定**（M8-13c G3 · 工单 13 范围 5）。
    ///
    /// 为什么是「施法者 → 服务器校验 → 目标 owner 客户端执行」而不是「服务器执行」：
    /// Valheim 的玩家/生物位置都是 owner 客户端权威（服务器没有强制位移能力，13b2 已写死在
    /// <see cref="SkillDashAuditRules"/> 的序言），所以服务器只做**纯判定**，真正的位移由目标 owner 客户端执行
    /// （玩家走原版 <c>Player.TeleportTo(distant:true)</c>，生物走 <c>SkillDashSweep.MoveCharacterSafely</c>）。
    ///
    /// 四条硬判定（全部纯函数，xUnit 直测）：
    /// <list type="number">
    /// <item><b>定义存在且真有块</b>：<paramref name="plan"/> 为 null（查不到）或没有
    ///   <c>teleport_targets</c> 效果块 ⇒ 拒。与 dash 审计「判不了就放行」相反：那里是不改变旧行为，
    ///   而他人传送**本来就没有旧行为**，默认必须是拒（有洞不放行）。</item>
    /// <item><b>距离截断</b>：<c>authorized = ResolveMaxDistance(plan.Delivery.DashDistance)</c>（1..40m 收口）；
    ///   <c>limit = authorized × 1.25</c>（沿用 <see cref="SkillDashAuditRules.BudgetTolerance"/>）；
    ///   <c>reported &gt; limit</c> ⇒ 拒。**载荷不带上限**：上限只由服务器定义算（本函数根本没有上限入参）。</item>
    /// <item><b>跨域</b>：起点与落点的 <c>Character.InInterior</c> 布尔不等价 ⇒ 拒
    ///   （复用 <see cref="SkillDashPhysicsRules.IsDomainCrossing"/>，与 08 本地判定同源）。</item>
    /// <item><b>目标归属</b>：目标在服务器视角不可解析 / 不在该定义 targeting 过滤的可见集合内 ⇒ 拒
    ///   （防「把敌人传到己方腹地 / 把任意玩家传进虚空」；判定规则 = 「在过滤可见集合内」而非「必须友好」，
    ///   类别闸复用 <see cref="SkillTargetQuery.FilterAdmitsTarget"/>）。</item>
    /// </list>
    /// 水面判定不在这里重复：13b2 已裁决「服务器不判水面」（远处区块拿不到可靠真值），
    /// 落点合法性由施法者客户端（08 已实装扫掠）与目标客户端本地复检承担。
    /// <c>nested.perf_budget</c> 的消费仍归 10 单，本判定不读它、不另算第二套公式。
    /// </summary>
    public static class SkillTeleportRules
    {
        /// <summary>物理余量倍数（沿用 <see cref="SkillDashAuditRules.BudgetTolerance"/>：离散步 + 安全余量）。</summary>
        public const float BudgetTolerance = 1.25f;

        /// <summary>
        /// 单包目标数硬上限（本片硬编码常量，14 单换 <c>SkillTeleportLimits</c> cfg 读值）。
        /// 只为防「一次施放把 5000 个目标扇成 5000 条 RPC 撑爆服务器」，**不是玩法钳制**
        /// （每次拉几个的玩法裁量归 14 单；定义里的 <c>count</c> 键消费同样归 14 单）。
        /// </summary>
        public const int MaxTargetsPerCast = 16;

        /// <summary>
        /// C 波 · S5 · C4（王车易位）：友军位移包的 **mode 线名**（`swap_caster`）。
        ///
        /// <para>**它是一个内部线常量，不是作者可见值域**（规格 M5 裁决）：不往
        /// <see cref="SkillDisplacementRules.DestinationModeWireNames"/>（现 5 项）/ teleport 四态（现 4 项）里加任何值，
        /// 所以无死值、无泄漏——收端根本不解析 `Mode`（它在包里是裸字符串），旧端收到照样执行玩家传送。
        /// 源码锁：本常量只在 `SkillTeleportRules` 定义，不得出现在 `SkillDisplacementRules`（M5 泄漏锁）。</para>
        ///
        /// <para>**唯一消费点**：`SkillTeleportRuntime.LocalRecheckPasses` 用它把目标端的落点漂移阈值从 1 米放宽到
        /// <see cref="SwapCasterDriftToleranceMeters"/>（换位是两个点互换，落点本就有高度差与胶囊尺度差，1 米太紧）——
        /// 可站扫掠与区块就绪两道门仍然保留，consent 门一字不动。</para>
        /// </summary>
        public const string SwapDeliverMode = "swap_caster";

        /// <summary>
        /// `swap_caster` 的目标端落点漂移容差（米）：友军换位的落点是「我的施法前位置」的扫掠结果，
        /// 两边地形/胶囊不同必有差；其余 mode 用 <see cref="DeliverDriftToleranceMeters"/>（旧 1m）。
        /// </summary>
        public const float SwapCasterDriftToleranceMeters = 2.5f;

        /// <summary>
        /// 非 `swap_caster` 模式的目标端落点漂移容差（米）：mp-client-restrict-relax（R5）1m → 2m
        /// （目标端地形/胶囊/区块未就绪导致的 1m 级偏差不再拒；可站扫掠与区块就绪两道门仍保留）。
        /// </summary>
        public const float DeliverDriftToleranceMeters = 2f;

        /// <summary>水平距离（Core 不引 UnityEngine，分量入参；与 <see cref="SkillDashAuditRules.HorizontalDistance"/> 同口径）。</summary>
        public static float HorizontalDistance(float dx, float dz)
        {
            if (float.IsNaN(dx) || float.IsNaN(dz)) return 0f;
            double d = (double)dx * dx + (double)dz * dz;
            return (float)Math.Sqrt(d);
        }

        /// <summary>该计划是否真的含 <c>teleport_targets</c> 效果块（服务器判定 ① 的「真有块」）。</summary>
        public static bool HasTeleportTargetsBlock(SkillPrimitivePlan plan)
        {
            if (plan == null || plan.Payloads == null) return false;
            for (int i = 0; i < plan.Payloads.Count; i++)
            {
                if (plan.Payloads[i] != null && plan.Payloads[i].Kind == SkillPayloadKind.TeleportTargets) return true;
            }
            return false;
        }

        /// <summary>
        /// 该计划是否**允许走他人传送通道**（服务器判定 ① 的「定义存在且合法」）：
        /// 含 <c>teleport_targets</c> 效果块，**或**是换位形态的位移技
        /// （<c>dash_move</c> + <c>delivery_params.mode=swap</c>，如内置「王车易位」<c>SHARED_CASTLE</c>）。
        ///
        /// <para>为什么加第二条：换位（与他人互换位置）走同一条 <c>RequestTargetMove</c> 通道，
        /// 但它的数据表达是 <c>dash_move + mode=swap</c>（内置库 1082 条里没有任何 <c>teleport_targets</c> 块）。
        /// 只认效果块会把王车易位恒判 <see cref="SkillTeleportReasonCode.NoDefinition"/>（A08 真因）。
        /// 普通 <c>dash_move</c>（无 <c>mode</c> 或 mode 非 swap）**不**放行——那不是他人传送技能。</para>
        ///
        /// <para>本函数不改 <see cref="HasTeleportTargetsBlock"/> 的原语义（它仍只认效果块）。</para>
        /// </summary>
        public static bool AllowsTargetMove(SkillPrimitivePlan plan)
        {
            return HasTeleportTargetsBlock(plan) || IsSwapDashPlan(plan);
        }

        /// <summary>
        /// 该计划是否是换位形态的位移技（<c>dash_move</c> + 已解析的 <c>mode</c> 且为 <c>swap</c>）。
        /// 判据读编译后的计划字段（与 <c>TraversalRuntime</c> 路由到 <c>ExecuteSwap</c> 同一来源）。
        /// </summary>
        public static bool IsSwapDashPlan(SkillPrimitivePlan plan)
        {
            if (plan == null || plan.Delivery == null) return false;
            return plan.Delivery.Kind == SkillDelivery.DashMove
                && plan.Delivery.HasTraversalMode
                && plan.Delivery.TraversalMode == SpecialTraversalMode.Swap;
        }

        /// <summary>
        /// 一次他人传送请求的服务器判定（纯函数）。<paramref name="targetVisible"/> 由调用侧用
        /// <see cref="SkillTargetQuery.FilterAdmitsTarget"/> 复核（目标可解析 + 类别闸可见），
        /// <paramref name="startInterior"/> / <paramref name="landingInterior"/> 由调用侧用原版
        /// <c>Character.InInterior(Vector3)</c> 取（= <c>position.y &gt; 3000f</c>）。
        /// 判定顺序固定：定义 → 距离 → 跨域 → 目标归属（与提案 §4.4 一致，先查无旧行为可保的定义）。
        /// </summary>
        public static SkillTeleportResult Evaluate(
            SkillPrimitivePlan plan,
            float reportedMeters,
            bool startInterior,
            bool landingInterior,
            bool targetVisible)
        {
            var result = new SkillTeleportResult
            {
                TargetDistanceMeters = float.IsNaN(reportedMeters) ? 0f : reportedMeters,
                DomainCrossing = SkillDashPhysicsRules.IsDomainCrossing(startInterior, landingInterior),
            };

            // ① 定义存在且合法：真有 teleport_targets 块，或是换位形态（dash_move + mode=swap，见 AllowsTargetMove）
            //    （取不到定义一律拒——这里没有旧行为可保）
            if (!AllowsTargetMove(plan))
            {
                result.Verdict = SkillTeleportVerdict.Rejected;
                result.ReasonCode = SkillTeleportReasonCode.NoDefinition;
                result.Reason = "服务器查不到该技能定义，或定义没有 teleport_targets 效果块";
                return result;
            }

            // ② 距离截断：上限只由服务器定义算（载荷不带上限，本函数没有上限入参）
            result.AuthorizedMeters = TraversalRules.ResolveMaxDistance(
                plan.Delivery != null ? plan.Delivery.DashDistance : 0f);
            result.LimitMeters = result.AuthorizedMeters * BudgetTolerance;
            if (result.TargetDistanceMeters > result.LimitMeters)
            {
                result.Verdict = SkillTeleportVerdict.Rejected;
                result.ReasonCode = SkillTeleportReasonCode.TooFar;
                result.Reason = "传送距离超授权上限 25% 余量";
                return result;
            }

            // ③ 跨域
            if (result.DomainCrossing)
            {
                result.Verdict = SkillTeleportVerdict.Rejected;
                result.ReasonCode = SkillTeleportReasonCode.DomainCrossing;
                result.Reason = "传送跨地牢/室内域边界";
                return result;
            }

            // ④ 目标归属可解析且在该定义 targeting 过滤的可见集合内
            if (!targetVisible)
            {
                result.Verdict = SkillTeleportVerdict.Rejected;
                result.ReasonCode = SkillTeleportReasonCode.BadTarget;
                result.Reason = "目标不可解析或不在该技能的可作用范围内";
                return result;
            }

            result.Verdict = SkillTeleportVerdict.Allowed;
            result.Reason = "";
            return result;
        }

        /// <summary>
        /// M8-14（G4 敌友分档）：在四硬判定放行后追加**敌友分档距离钳制**（尘拍板：敌军 15m / 友军 40m）。
        /// 敌军传送 = 操纵对手位置，上限更严；同一 limits 表（SkillGovernanceLimitValues）不写第二份数字。
        /// 判定顺序（源码锁）：四硬判定全过后才比分档上限——分档拒绝仍报 TooFar（人话带分档米数）。
        /// </summary>
        public static SkillTeleportResult EvaluateGoverned(
            SkillPrimitivePlan plan,
            float reportedMeters,
            bool startInterior,
            bool landingInterior,
            bool targetVisible,
            bool enemyTarget,
            SkillGovernanceLimitValues limits)
        {
            var result = Evaluate(plan, reportedMeters, startInterior, landingInterior, targetVisible);
            if (result.Verdict != SkillTeleportVerdict.Allowed) return result;

            var v = limits ?? SkillGovernanceLimitValues.Defaults;
            float cap = enemyTarget ? v.EnemyTeleportMaxMeters : v.FriendlyTeleportMaxMeters;
            if (cap <= 0f) return result; // 0 = 不限（cfg 关掉分档）
            if (result.TargetDistanceMeters > cap * BudgetTolerance)
            {
                result.Verdict = SkillTeleportVerdict.Rejected;
                result.ReasonCode = SkillTeleportReasonCode.TooFar;
                result.AuthorizedMeters = cap;
                result.LimitMeters = cap * BudgetTolerance;
                result.Reason = enemyTarget ? "敌军传送距离超出治理上限" : "友军传送距离超出治理上限";
            }
            return result;
        }

        /// <summary>
        /// 施法侧落点解算的**纯判定**（M8-13c G3 · flash 闸门 P1-1 修复）：
        /// 08 的 <see cref="TraversalRuntime.ResolveTeleportDestination"/> 把「落点离施法者 &lt;0.001m ⇒ 返回起点」
        /// 当作自身位移的「原地」语义——但他人传送的 <c>to_caster</c>（把队友拉到自己身边）落点**就是**施法者位置，
        /// 照搬会把最常用的默认落种（<c>to_caster</c>）变成「AlreadyThere 早退、永远不拉人」。
        /// 本函数是他人传送施法侧落点的唯一真源（宿主 <see cref="SkillTeleportRuntime.ExecuteTeleportTargets"/> 直调，
        /// 不再走 08 自身位移那条路径），四条硬语义（xUnit 锁定）：
        /// <list type="number">
        /// <item><b>to_caster ⇒ dest == casterPos</b>（水平距离 0 是正常值，不判「原地」）且 <c>RequireCasterSweep == false</c>
        ///   （施法者脚下 = 已知安全点）。</item>
        /// <item><b>to_origin ⇒ dest == origin</b>（施法起点 = 已知安全点），同样不扫掠、不判「原地」。</item>
        /// <item><b>to_aim_point / to_marked_point ⇒ RequireCasterSweep == true</b>（落点需防墙/水/跨域扫掠）。</item>
        /// <item>水平距离按 <c>maxDistance</c> 截断（与 08 同一上限语义）。</item>
        /// </list>
        /// 标记点回退走 <see cref="SkillDisplacementRules.ResolveEffectiveDestination"/>（与 08 同一单源，不写第二份）。
        /// </summary>
        public static SkillTeleportCastSidePlan ResolveCastSidePlan(
            SkillDestinationMode mode,
            DdVec3 casterPos,
            DdVec3 origin,
            DdVec3 aim,
            DdVec3? marked,
            float maxDistance)
        {
            bool hasMarked = marked.HasValue;
            SkillDestinationMode effective = SkillDisplacementRules.ResolveEffectiveDestination(
                mode, hasMarked, out bool markedPointFallback);

            DdVec3 target;
            bool requireCasterSweep;
            switch (effective)
            {
                case SkillDestinationMode.ToOrigin:
                    target = origin;
                    requireCasterSweep = false;
                    break;
                case SkillDestinationMode.ToCaster:
                    target = casterPos;
                    requireCasterSweep = false;
                    break;
                case SkillDestinationMode.ToMarkedPoint:
                // 片 4c-2：plain 不进 teleport_targets 词表（lint 拒收），但不得退化成一个静默死值：
                // 真流到这条链上就按同一份地图选点解（与旧值完全同落点、同样要扫掠）。
                case SkillDestinationMode.ToMarkedPointPlain:
                    target = marked ?? aim;
                    requireCasterSweep = true;
                    break;
                case SkillDestinationMode.ToAimPoint:
                default:
                    target = aim;
                    requireCasterSweep = true;
                    break;
            }

            // 水平截断（与 08 ResolveTeleportDestination 同一上限语义；0.001m 以内的偏差按原点处理）
            DdVec3 flat = new DdVec3(target.X - casterPos.X, 0f, target.Z - casterPos.Z);
            float dist = flat.LengthHorizontal;
            DdVec3 destination;
            if (dist <= 0.001f)
            {
                destination = casterPos;
            }
            else if (maxDistance > 0f && dist > maxDistance)
            {
                destination = casterPos + (flat * (maxDistance / dist));
            }
            else
            {
                destination = target;
            }

            return new SkillTeleportCastSidePlan
            {
                Destination = destination,
                RequireCasterSweep = requireCasterSweep,
                MarkedPointFallback = markedPointFallback,
            };
        }

        /// <summary>
        /// 拒绝原因 → 人话（单源；<see cref="SkillCastFailureFeedback.Report"/> 会把它拼进
        /// <see cref="SkillCastFailure.ServerRejected"/> 的「（detail）」里，禁止各处再各写一套）。
        /// 未知/越界原因码兜底一句通用话（不崩、不静默）。<paramref name="detail"/> = 服务器拼的补充（米数等），空则不拼。
        /// </summary>
        public static string DescribeReason(int reasonCode, string detail)
        {
            string tail = string.IsNullOrEmpty(detail) ? "" : "：" + detail;
            switch (reasonCode)
            {
                case (int)SkillTeleportReasonCode.NoDefinition:
                    return "服务器查不到该技能定义" + tail;
                case (int)SkillTeleportReasonCode.TooFar:
                    return "传送距离超出授权上限" + tail;
                case (int)SkillTeleportReasonCode.DomainCrossing:
                    return "落点跨越地牢/室内边界" + tail;
                case (int)SkillTeleportReasonCode.BadTarget:
                    return "目标不在该技能的可作用范围内" + tail;
                case (int)SkillTeleportReasonCode.RateLimited:
                    return "传送请求过于频繁，请稍后再试" + tail;
                default:
                    return "服务器拒绝了这次位移" + tail;
            }
        }

        /// <summary>拒绝回执的米数补充（InvariantCulture 两位小数，与服务器日志同口径）。</summary>
        public static string ComposeMetersDetail(SkillTeleportResult result)
        {
            if (result == null) return "";
            return "实测 " + result.TargetDistanceMeters.ToString("0.##", CultureInfo.InvariantCulture)
                + "m，授权上限 " + result.LimitMeters.ToString("0.##", CultureInfo.InvariantCulture) + "m";
        }
    }

    /// <summary>
    /// 施法侧落点计划的纯判定结果（他人传送，M8-13c G3）。
    /// 「已经在原地」**不在**本结果里：那是逐目标判定（目标自己离落点近不近），
    /// 与「落点离施法者近不近」是两回事——落点与施法者距离为 0 是 <c>to_caster</c> 的**正常语义**
    /// （把队友拉到自己身边），绝不能当成「原地不动」早退。
    /// </summary>
    public sealed class SkillTeleportCastSidePlan
    {
        /// <summary>解算出的落点（水平距离已按 <c>maxDistance</c> 截断）。</summary>
        public DdVec3 Destination;
        /// <summary>落点是否需施法者侧物理扫掠（aim/marked 防墙水跨域；caster/origin 是已知安全点不扫）。</summary>
        public bool RequireCasterSweep;
        /// <summary><c>to_marked_point</c> 因无标记点回退到 <c>to_aim_point</c>（回退单源 ResolveEffectiveDestination）。</summary>
        public bool MarkedPointFallback;
    }
}
