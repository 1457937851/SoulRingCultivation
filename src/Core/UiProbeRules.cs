using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DouluoDalu
{
    // ============================================================================================
    // UI 结构探针波（dd_uiprobe）B1：**判定与行拼装纯规则层**。
    //
    // 职责边界：本文件只回答「这段子命令算什么」「这个面板此刻缺什么（absent 五成因）」「这一行元素算
    // ok 还是 bad」「一行输出长什么样」。零状态 / 零 IO / 零本地化读 / **零异常拦截**
    // （新文件不在 Gate b 的异常拦截基线里 ⇒ limit 0/0），也不引用任何引擎程序集。
    //
    // 宿主（B2 的 ConsoleCommands.DdUiProbe 族）负责取运行时真值（Instance / Canvas / Button /
    // RectTransform / 射线首命中）并调本文件拼行；**禁**宿主自拼行前缀、自带格式化、另写一份解析。
    //
    // 输出口径：字段序固定（runbook 判据 grep 面，规格 §1.3）；小数（两位）/ 空值 token / 布尔 token
    // 一律委托 ProbeFormatRules 单源，禁在本文件另写一份格式化。
    // ============================================================================================
    public static class UiProbeRules
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        // ============================================================================================
        // 一、子命令枚举与解析（8 个真子命令 + Usage 兜底 = 9 个枚举值）
        // ============================================================================================

        /// <summary>子命令（无参 = <see cref="Panels"/>；未知/缺参 = <see cref="Usage"/> + <c>bad_sub</c>）。</summary>
        public enum UiProbeSub
        {
            Panels,
            Panel,
            Els,
            El,
            Path,
            Layers,
            Lifecycle,
            Census,
            Usage,
        }

        /// <summary>
        /// 子命令名 → 枚举（规格 §1.2）：<c>ToLowerInvariant</c> 后比较、大小写不敏感、只 Trim 首尾；
        /// 未知名 / 空串 / null ⇒ <see cref="UiProbeSub.Usage"/>（宿主同时回 <c>bad_sub</c>）。
        /// 禁前缀模糊匹配（<c>panelx</c> 不许命中的 <c>panel</c>）。
        /// </summary>
        public static UiProbeSub ParseSub(string raw)
        {
            if (raw == null) return UiProbeSub.Usage;
            string text = raw.Trim();
            if (text.Length == 0) return UiProbeSub.Usage;
            switch (text.ToLowerInvariant())
            {
                case "panels": return UiProbeSub.Panels;
                case "panel": return UiProbeSub.Panel;
                case "els": return UiProbeSub.Els;
                case "el": return UiProbeSub.El;
                case "path": return UiProbeSub.Path;
                case "layers": return UiProbeSub.Layers;
                case "lifecycle": return UiProbeSub.Lifecycle;
                case "census": return UiProbeSub.Census;
                case "usage": return UiProbeSub.Usage;
                default: return UiProbeSub.Usage;
            }
        }

        /// <summary>用法行（<see cref="ReasonUsage"/> 只回这一行、不带 <c>ok=0</c>）。</summary>
        public const string UsageText =
            "dd: uiprobe usage=panels|panel <panelKey>|els <panelKey> [all|cats]|el <panelKey> <elKey>|path <fullPath>|layers|lifecycle <panelKey>|census <panelKey>";

        // ============================================================================================
        // 二、reason 常量（全量 **18** 个 = 波 1 十七 + 波 2 的 absent_feature_off；
        //     输出 reason= 只允许取这里的值，新增语义必须先在此加常量）
        // ============================================================================================

        /// <summary>子命令未知 / 缺参。</summary>
        public const string ReasonBadSub = "bad_sub";
        /// <summary>参数过多（不静默忽略）。</summary>
        public const string ReasonBadArgs = "bad_args";
        /// <summary><c>panelKey</c> 不在目录。</summary>
        public const string ReasonBadPanel = "bad_panel";
        /// <summary><c>elKey</c> 不在目录 / 族名未知 / 索引段非数字或负数（族内越界不归此，见 <see cref="ReasonFamilyOverflow"/>）。</summary>
        public const string ReasonBadEl = "bad_el";
        /// <summary><c>path</c> 参数为空。</summary>
        public const string ReasonBadPath = "bad_path";
        /// <summary>全路径命中 0 个节点。</summary>
        public const string ReasonPathNotFound = "path_not_found";
        /// <summary>全路径命中 ≥2（附 <c>candidates=N</c>）。</summary>
        public const string ReasonPathAmbiguous = "path_ambiguous";
        /// <summary>本地玩家不存在。</summary>
        public const string ReasonNoPlayer = "no_player";
        /// <summary>配置关闭（如 <c>CfgShowCharSheet=false</c>）。</summary>
        public const string ReasonAbsentCfgOff = "absent_cfg_off";
        /// <summary>从未构建（<c>attempted=0</c>，不论 <c>present</c>，含宿主未创建的惰性面板）。</summary>
        public const string ReasonAbsentNotBuilt = "absent_not_built";
        /// <summary>已尝试构建但仍 <c>built=0</c>（<c>attempted&gt;0</c> 且 <c>present=1</c>）。</summary>
        public const string ReasonAbsentBuildFailed = "absent_build_failed";
        /// <summary>场景 / <c>InventoryGui</c> / <c>Hud</c> 未就绪（前置依赖缺失）。</summary>
        public const string ReasonAbsentSceneNotReady = "absent_scene_not_ready";
        /// <summary>字段引用被销毁（伪 null）但宿主 <c>present=1</c>、<c>built=1</c>。</summary>
        public const string ReasonAbsentStaleRef = "absent_stale_ref";
        /// <summary>
        /// 元素级第六 absent 成因（波 2 §6.3）：面板健康、元素属 <see cref="UiProbePresence.FeatureGated"/> 且
        /// 其区段**确实未启用**（宿主 <c>ProbeFeatureOff(section)=true</c>）⇒ 合法缺失。
        /// 面板成因优先继承；<c>featureOff=false</c> 时仍回 <see cref="ReasonAbsentNotBuilt"/>（真异常，有牙）。
        /// </summary>
        public const string ReasonAbsentFeatureOff = "absent_feature_off";
        /// <summary>类别字段与目录登记不符（目录 vs 宿主自报）。</summary>
        public const string ReasonCatMismatch = "cat_mismatch";
        /// <summary>面板有 Canvas 无 <c>GraphicRaycaster</c>（几何命中不可测）。</summary>
        public const string ReasonNoRaycaster = "no_raycaster";
        /// <summary>索引族请求的 i 超过运行时计数（附 <c>family=/max=</c>）。</summary>
        public const string ReasonFamilyOverflow = "family_overflow";
        /// <summary>只回用法行（不带 <c>ok=0</c>）。</summary>
        public const string ReasonUsage = "usage";

        /// <summary>
        /// reason 常量全表（顺序即上表登记序；<c>ReasonTable_HasNoDuplicateValue</c> 等锁例的取值面）。
        /// </summary>
        public static IList<string> ReasonTable
        {
            get
            {
                return new[]
                {
                    ReasonBadSub, ReasonBadArgs, ReasonBadPanel, ReasonBadEl, ReasonBadPath,
                    ReasonPathNotFound, ReasonPathAmbiguous, ReasonNoPlayer,
                    ReasonAbsentCfgOff, ReasonAbsentNotBuilt, ReasonAbsentBuildFailed,
                    ReasonAbsentSceneNotReady, ReasonAbsentStaleRef, ReasonAbsentFeatureOff,
                    ReasonCatMismatch, ReasonNoRaycaster, ReasonFamilyOverflow, ReasonUsage,
                };
            }
        }

        // ============================================================================================
        // 三、absent 判定（五成因互斥短路；规格 §4.1）
        // ============================================================================================

        /// <summary>
        /// 五成因短路（优先级：cfg_off &gt; scene_not_ready &gt; not_built &gt; build_failed &gt; stale_ref &gt; none）。
        ///
        /// <para>
        /// <c>attempted=0 ⇒ not_built</c>（**不论 present**）：惰性面板宿主 GO 还没建也归「从未构建」。
        /// <paramref name="present"/> 只用于 <c>build_failed</c> / <c>stale_ref</c> 的 <c>present=1</c> 约束。
        /// </para>
        /// <para>
        /// 兜底分支（规格未显式覆盖）：<c>attempted&gt;0</c> 且 <c>built=0</c> 且 <c>present=0</c> —— 既没有
        /// 「宿主在」也不满足「从未尝试」，取 <see cref="ReasonAbsentNotBuilt"/>（从未成功建成），
        /// 以保住 <c>build_failed ⇒ present=1</c> 这条不变量。
        /// </para>
        /// </summary>
        public static string ResolveAbsent(bool cfgOff, bool sceneReady, int attempt, bool built, bool present, bool staleRef)
        {
            if (cfgOff) return ReasonAbsentCfgOff;
            if (!sceneReady) return ReasonAbsentSceneNotReady;
            if (attempt <= 0) return ReasonAbsentNotBuilt;
            if (!built) return present ? ReasonAbsentBuildFailed : ReasonAbsentNotBuilt;
            if (staleRef && present) return ReasonAbsentStaleRef;
            return ProbeFormatRules.NoneToken;
        }

        /// <summary>
        /// 元素级 absent 成因（波 2 §6.3；**新函数，不改 <see cref="ResolveAbsent"/> 五成因与 32 例穷举锁**）。
        /// <para>优先级：元素在场 ⇒ <c>none</c>；面板成因优先继承；面板健康却缺元素时区分
        /// 「区段/功能未启用（<c>absent_feature_off</c>，合法）」与「真异常（<c>absent_not_built</c>，有牙）」。</para>
        /// <para>
        /// **禁**把 <see cref="UiProbePresence.FeatureGated"/> 当作「一切缺失都合法」的黑洞：
        /// <paramref name="featureOff"/> 必须由宿主按区段真源现算（禁第二份状态/禁缓存），为 false 时一律
        /// <c>absent_not_built</c>。
        /// </para>
        /// <para>
        /// 运行族「在域但 null 占位」（非枚举行无 Button）⇒ 访问器返 null ⇒ 本函数回 <c>absent_not_built</c>：
        /// 该形态是设计（与 §2.4-1 <c>forge.add.*.value</c> 条件存在同口径），端内只在枚举键下标查询；
        /// **禁**为 null 占位新增「合法缺失」成因（不给运行族开「一切缺失合法」黑洞，§6.3 禁）。
        /// </para>
        /// </summary>
        public static string ResolveElementAbsent(string panelAbsent, bool featureGated, bool featureOff, bool elementPresent)
        {
            if (elementPresent) return ProbeFormatRules.NoneToken;
            if (!string.Equals(panelAbsent, ProbeFormatRules.NoneToken, StringComparison.Ordinal)) return panelAbsent;
            if (featureGated && featureOff) return ReasonAbsentFeatureOff;
            return ReasonAbsentNotBuilt;
        }

        // ============================================================================================
        // 四、类别 token（8 类别；容器 = BareKeyArea + expect=rect_only 变体，不新增类别）
        // ============================================================================================

        private const string CatRealButton = "real_button";
        private const string CatRealTab = "real_tab";
        private const string CatRealSlot = "real_slot";
        private const string CatDecorativeButton = "decorative_button";
        private const string CatDeadSlot = "dead_slot";
        private const string CatBareKeyArea = "bare_key_area";
        private const string CatManualHit = "manual_hit";
        private const string CatPointerClickSlot = "pointer_click_slot";

        /// <summary>类别 → 输出 token（八类别全覆盖；越界值 ⇒ <see cref="ProbeFormatRules.NoneToken"/>）。</summary>
        public static string CategoryToken(UiProbeCategory category)
        {
            switch (category)
            {
                case UiProbeCategory.RealButton: return CatRealButton;
                case UiProbeCategory.RealTab: return CatRealTab;
                case UiProbeCategory.RealSlot: return CatRealSlot;
                case UiProbeCategory.DecorativeButton: return CatDecorativeButton;
                case UiProbeCategory.DeadSlot: return CatDeadSlot;
                case UiProbeCategory.BareKeyArea: return CatBareKeyArea;
                case UiProbeCategory.ManualHit: return CatManualHit;
                case UiProbeCategory.PointerClickSlot: return CatPointerClickSlot;
                default: return ProbeFormatRules.NoneToken;
            }
        }

        /// <summary>输出 token → 类别（序数精确；容器 token <c>container</c> 不是类别 ⇒ false）。</summary>
        public static bool TryParseCategory(string token, out UiProbeCategory category)
        {
            category = UiProbeCategory.RealButton;
            if (token == null) return false;
            switch (token.Trim())
            {
                case CatRealButton: category = UiProbeCategory.RealButton; return true;
                case CatRealTab: category = UiProbeCategory.RealTab; return true;
                case CatRealSlot: category = UiProbeCategory.RealSlot; return true;
                case CatDecorativeButton: category = UiProbeCategory.DecorativeButton; return true;
                case CatDeadSlot: category = UiProbeCategory.DeadSlot; return true;
                case CatBareKeyArea: category = UiProbeCategory.BareKeyArea; return true;
                case CatManualHit: category = UiProbeCategory.ManualHit; return true;
                case CatPointerClickSlot: category = UiProbeCategory.PointerClickSlot; return true;
                default: return false;
            }
        }

        /// <summary>
        /// 目录登记的类别 vs 宿主自报 token 是否一致（不一致 ⇒ 宿主回 <see cref="ReasonCatMismatch"/>，
        /// 规格 §1.4）。token 无法解析同样算不一致。
        /// </summary>
        public static bool CategoryMatches(UiProbeCategory expected, string reportedToken)
        {
            UiProbeCategory reported;
            if (!TryParseCategory(reportedToken, out reported)) return false;
            return reported == expected;
        }

        // ============================================================================================
        // 五、判定（8 类别分叉；规格 §3.2 判据矩阵 + §3.3 例外）
        // ============================================================================================

        /// <summary>判定 token：通过。</summary>
        public const string VerdictOk = "ok";
        /// <summary>判定 token：不过。</summary>
        public const string VerdictBad = "bad";
        /// <summary>判定 token：不可判（拦截型类别 / 越界枚举）。</summary>
        public const string VerdictNa = "na";

        /// <summary>real_tab 选中态惯例（规格 §3.3-1，逐键登记、禁一套惯例打天下）。</summary>
        public enum UiProbeTabRule
        {
            /// <summary>常规：选中 ⇒ <c>interactable=0</c>，非选中 ⇒ <c>1</c>。</summary>
            TabSelected,

            /// <summary>反向：选中 ⇒ <c>interactable=1</c>，非选中 ⇒ <c>0</c>。</summary>
            TabSelectedInverse,

            /// <summary>恒启用：interactable 恒 <c>1</c>，选中态不经 interactable 表达。</summary>
            AlwaysEnabled,
        }

        /// <summary>目录 <c>expect</c> token → 选中态惯例（real_tab 专用；未知 token 回落常规）。</summary>
        public static UiProbeTabRule TabRuleFor(string expectToken)
        {
            if (string.Equals(expectToken, UiProbeCatalog.ExpectAlwaysEnabled, StringComparison.Ordinal)) return UiProbeTabRule.AlwaysEnabled;
            if (string.Equals(expectToken, UiProbeCatalog.ExpectTabSelectedInverse, StringComparison.Ordinal)) return UiProbeTabRule.TabSelectedInverse;
            return UiProbeTabRule.TabSelected;
        }

        /// <summary>启用态判据（波 2 §6.1，与 <see cref="UiProbeTabRule"/> 同形的两值枚举）。</summary>
        public enum UiProbeEnableRule
        {
            /// <summary>默认：<c>interactable</c> 必须为 1（原判据不变）。</summary>
            Enabled,

            /// <summary>
            /// <c>enabled_conditional</c>：<c>interactable</c> **双向都不判**（禁用是合法业务态），
            /// 仍判 <c>act</c>/<c>chains</c>/<c>gate</c>；元素行照出原始 <c>interactable</c> 值（取证面保留）。
            /// </summary>
            Conditional,
        }

        /// <summary>
        /// 目录 <c>expect</c> token → 启用态判据（未知 token 回落 <see cref="UiProbeEnableRule.Enabled"/>）。
        /// 宿主调用点**必须**显式传 <c>EnableRuleFor(element.Expect)</c>（不传 ⇒ 白名单失效，W2-E 接线）。
        /// </summary>
        public static UiProbeEnableRule EnableRuleFor(string expectToken)
        {
            if (string.Equals(expectToken, UiProbeCatalog.ExpectEnabledConditional, StringComparison.Ordinal)) return UiProbeEnableRule.Conditional;
            return UiProbeEnableRule.Enabled;
        }

        /// <summary>
        /// 元素判据（规格 §3.2 矩阵 + §3.3 例外逐条落地）：
        /// <list type="bullet">
        /// <item><c>interactable</c> 用 <c>bool?</c> 表达 na 三态（含 Button 的类别必须可读；</item>
        /// <item><c>bare_key_area</c> / <c>manual_hit</c> 读到 Button 即 bad（该类被误加 Button）；</item>
        /// <item><c>conditionalHidden</c> = 宿主算好的条件隐藏伴随证据（无证据的 <c>act=0</c> 一律 bad）；</item>
        /// <item><c>gateOn=false</c>（门禁关闭）时 <c>act=0</c> 是预期，不算 bad。</item>
        /// <item>波 2 扩展（<b>默认参，波 1 调用点零改动</b>）：<paramref name="enableRule"/> =
        ///   <see cref="UiProbeEnableRule.Conditional"/> 时跳过 <c>interactable</c> 判据（§6.1）；
        ///   <paramref name="conditionalHidden"/> 为真时 <c>act=0</c> 由证据豁免（§6.2，RealTab 选中态比对后短路；
        ///   探针债 3B：RealButton/RealSlot 在 chains 检查之后、interactable 判据之前短路（与 RealTab 同语义，
        ///   隐藏态里节点 interactable 停旧值/随 SetActive 联动不作判据）；清理批 3A：BareKeyArea 末行、
        ///   DeadSlot/PointerClickSlot 的节点激活判据亦消费同一证据）——**禁**把它挪到分支首行（会跳过 chains / gate 两道检查）。</item>
        /// </list>
        /// </summary>
        public static string ResolveVerdict(UiProbeCategory category, bool act, bool? interactable, string chains,
                                            bool shown, bool selectedTab, UiProbeTabRule tabRule, bool gateOn,
                                            bool conditionalHidden, UiProbeEnableRule enableRule = UiProbeEnableRule.Enabled)
        {
            switch (category)
            {
                case UiProbeCategory.RealButton:
                case UiProbeCategory.RealSlot:
                    // 链路 A 必须登记；有 Button 的类别 interactable 必须可读且为 1
                    // （enabled_conditional ⇒ 双向都不判，§6.1）。
                    if (!ChainsContain(chains, 'A')) return VerdictBad;
                    // 探针债 3B（2026-12-16）：与 RealTab 的 MAJ-3 同语义的条件隐藏证据短路——
                    // 隐藏页/视图里的节点 act=0 且 interactable 停旧值（如外观页隐含页键被置灰），
                    // 证据已由宿主 conditionalHidden 断言，interactable 判据不得抢先把人打死。
                    // 位置安全说明：必须在 chains 检查之后（证据不豁免「链路 A 必须登记」）；
                    // 短路的其余检查（!shown / !gateOn 均返回 ok，末行 act || conditionalHidden 自身消费证据）
                    // 在证据为真时结果恒为 ok ⇒ 门禁 gateOn=false ⇒ ok 的语义不变、结果等价；但严禁挪到分支首行。
                    if (conditionalHidden) return VerdictOk;
                    if (enableRule != UiProbeEnableRule.Conditional && interactable != true) return VerdictBad;
                    if (!shown) return VerdictOk;
                    if (!gateOn) return VerdictOk;      // 门禁型入口：gate=off ⇒ act=0 是预期（规格 §5.5）
                    // 波 2 §6.2：遮罩/浮层未开时 act=0 有证据（overlay_closed / trial_hidden / feature_off）⇒ ok。
                    return act || conditionalHidden ? VerdictOk : VerdictBad;

                case UiProbeCategory.RealTab:
                    if (!ChainsContain(chains, 'A')) return VerdictBad;
                    // 波 2 §6.2（MAJ-3）：隐藏槽（cond=feature_off，如 prespicker 空类别槽 SetActive(false) 且
                    // interactable 停旧值）⇒ act=0 与旧 interactable 均无意义，证据化短路覆盖两侧比对。
                    if (conditionalHidden) return VerdictOk;
                    if (interactable == null) return VerdictBad;
                    bool expectedEnabled;
                    switch (tabRule)
                    {
                        case UiProbeTabRule.AlwaysEnabled: expectedEnabled = true; break;
                        case UiProbeTabRule.TabSelectedInverse: expectedEnabled = selectedTab; break;
                        default: expectedEnabled = !selectedTab; break;
                    }
                    if (interactable.Value != expectedEnabled) return VerdictBad;   // 选中残留 = 当前页还能再点
                    if (shown && !act) return VerdictBad;
                    return VerdictOk;

                case UiProbeCategory.DecorativeButton:
                    // 零监听的装饰按钮：出现接线即 bad（未登记的点击面），interactable 恒 1。
                    if (!IsNoChains(chains)) return VerdictBad;
                    if (interactable != true) return VerdictBad;
                    if (shown && !act) return VerdictBad;
                    return VerdictOk;

                case UiProbeCategory.DeadSlot:
                    // 死槽位：interactable=0 且零接线，节点本身必须激活（清理批 3A：有隐含页条件隐藏证据 ⇒ 豁免激活判据）。
                    if (!IsNoChains(chains)) return VerdictBad;
                    if (interactable != false) return VerdictBad;
                    if (shown && !act && !conditionalHidden) return VerdictBad;
                    return VerdictOk;

                case UiProbeCategory.BareKeyArea:
                    // 无 Button 区：读到 Button 即 bad；act=0 必须带条件隐藏证据。
                    if (interactable != null) return VerdictBad;
                    if (!IsNoChains(chains)) return VerdictBad;
                    if (!shown) return VerdictOk;
                    if (act) return VerdictOk;
                    return conditionalHidden ? VerdictOk : VerdictBad;

                case UiProbeCategory.ManualHit:
                    // 手写命中窗：无 Button、链路 D；窗口未打开时 act=0 是预期（规格 §3.3-3）。
                    if (interactable != null) return VerdictBad;
                    if (!ChainsContain(chains, 'D')) return VerdictBad;
                    if (shown && !act) return VerdictBad;
                    return VerdictOk;

                case UiProbeCategory.PointerClickSlot:
                    // 指针点击槽：interactable 恒 1、链路含 B（onClick 计数必须为 0 由源码锁保证）；
                    // 清理批 3A：有隐含页条件隐藏证据 ⇒ 豁免节点激活判据。
                    if (interactable != true) return VerdictBad;
                    if (!ChainsContain(chains, 'B')) return VerdictBad;
                    if (shown && !act && !conditionalHidden) return VerdictBad;
                    return VerdictOk;

                default:
                    return VerdictNa;
            }
        }

        // ============================================================================================
        // 六、层序判定（实测 sortRel + Raise 反算的 sortOk；规格 §4.5）
        // ============================================================================================

        /// <summary>
        /// 层序判据（<c>sortOk</c>）：期望值一律用 <see cref="PhantomChoiceSorting.Raise"/> 反算
        /// <c>max(fallback, inv + margin)</c>，**不用裸 delta**（fallback 主导时实测 sortRel 会远大于 margin）。
        /// <paramref name="invGuiSort"/> 为 null（InventoryGui 未就绪）⇒ <c>na</c>（不可判，不是 bad）。
        /// </summary>
        public static string ResolveSortRel(int sort, int? invGuiSort, int margin, int fallback)
        {
            if (invGuiSort == null) return VerdictNa;
            int expected = PhantomChoiceSorting.Raise(invGuiSort.Value, margin, fallback);
            return sort == expected ? "1" : "0";
        }

        /// <summary>
        /// 实测层序关系量（<c>sortRel=</c> 字段，只留档不作判据）：<c>sort - invGuiSort</c>。
        /// 继承型面板（charsheet / shieldbar）⇒ <paramref name="inherited"/> 为真时回 <c>inherited</c>；
        /// <paramref name="invGuiSort"/> 为 null ⇒ <c>none</c>。
        /// </summary>
        public static string SortRelText(int sort, int? invGuiSort, bool inherited)
        {
            if (inherited) return "inherited";
            if (invGuiSort == null) return ProbeFormatRules.NoneToken;
            int delta = sort - invGuiSort.Value;
            return delta.ToString(Inv);
        }

        // ============================================================================================
        // 七、行拼装：面板行（字段序 = 契约，规格 §1.3，禁改序）
        // ============================================================================================

        /// <summary>面板行输入（宿主取运行时真值填入；本结构只做拼行输入）。</summary>
        public struct UiProbePanelFields
        {
            /// <summary>目录真键（别名键原样输出，如 <c>upgradealert</c>）。</summary>
            public string Key;
            /// <summary>面板类型。</summary>
            public UiProbePanelKind Kind;
            /// <summary>别名目标键（非别名 null ⇒ <c>alias=none</c>）。</summary>
            public string AliasKey;
            /// <summary>宿主 GameObject 是否已创建。</summary>
            public bool Present;
            /// <summary>内容是否已构建。</summary>
            public bool Built;
            /// <summary>逐面板内部可见态（禁统一用 activeSelf &amp;&amp; built）。</summary>
            public bool Shown;
            /// <summary>是否在模态栈顶（非模态与子画布恒 false）。</summary>
            public bool Stacked;
            /// <summary>配置开关真值；null ⇒ <c>cfg=na</c>。</summary>
            public int? Cfg;
            /// <summary>实测 <c>Canvas.sortingOrder</c> 文本（或 <c>inherited</c>/<c>none</c>）。</summary>
            public string Sort;
            /// <summary>实测层序关系量文本（或 <c>inherited</c>/<c>none</c>）。</summary>
            public string SortRel;
            /// <summary>层序判据 token（<c>1</c>/<c>0</c>/<c>na</c>）。</summary>
            public string SortOk;
            /// <summary>宿主节点全路径（null ⇒ <c>root=none</c>）。</summary>
            public string Root;
            /// <summary>四角屏幕坐标（8 个浮点：四组 x,y）；null ⇒ <c>scr=none</c>。</summary>
            public IList<float> ScreenCorners;
            /// <summary>盾条宽度像素（仅 shieldbar）；null ⇒ <c>w=na</c>。</summary>
            public float? Width;
            /// <summary>盾条文本（仅 shieldbar）；null ⇒ <c>txt=na</c>，空串 ⇒ <c>txt=none</c>。</summary>
            public string Text;
            /// <summary>注册表预期元素数（与 census 的 expect 同源同值）。</summary>
            public int Els;
            /// <summary>实取到元素数。</summary>
            public int ElsFound;
            /// <summary>判据不过元素数。</summary>
            public int ElsBad;
            /// <summary>absent 成因 token（null ⇒ <c>absent=none</c>）。</summary>
            public string Absent;
        }

        /// <summary>
        /// 面板行：<c>dd: uiprobe panel=&lt;key&gt; kind=&lt;…&gt; alias=&lt;key|none&gt; present=&lt;0|1&gt;
        /// built=… shown=… stacked=… cfg=&lt;0|1|na&gt; sort=&lt;n|inherited|none&gt; sortRel=… sortOk=&lt;1|0|na&gt;
        /// root=&lt;path|none&gt; scr=&lt;x,y;x,y;x,y;x,y|none&gt; w=&lt;n.nn|na&gt; txt=&lt;text|none|na&gt;
        /// els=&lt;N&gt; elsFound=&lt;n&gt; elsBad=&lt;n&gt; absent=&lt;reason|none&gt;</c>。
        /// </summary>
        public static string PanelLine(UiProbePanelFields fields)
        {
            var line = new StringBuilder();
            line.Append("dd: uiprobe panel=").Append(ProbeFormatRules.NoneIfEmpty(fields.Key))
                .Append(" kind=").Append(PanelKindToken(fields.Kind))
                .Append(" alias=").Append(ProbeFormatRules.NoneIfEmpty(fields.AliasKey))
                .Append(" present=").Append(ProbeFormatRules.BoolToken(fields.Present))
                .Append(" built=").Append(ProbeFormatRules.BoolToken(fields.Built))
                .Append(" shown=").Append(ProbeFormatRules.BoolToken(fields.Shown))
                .Append(" stacked=").Append(ProbeFormatRules.BoolToken(fields.Stacked))
                .Append(" cfg=").Append(CfgToken(fields.Cfg))
                .Append(" sort=").Append(SortText(fields.Sort))
                .Append(" sortRel=").Append(SortText(fields.SortRel))
                .Append(" sortOk=").Append(TriToken(fields.SortOk))
                .Append(" root=").Append(ProbeFormatRules.NoneIfEmpty(fields.Root))
                .Append(" scr=").Append(CornersText(fields.ScreenCorners))
                .Append(" w=").Append(fields.Width == null ? VerdictNa : ProbeFormatRules.TwoDecimals(fields.Width.Value))
                .Append(" txt=").Append(TextOrNoneOrNa(fields.Text))
                .Append(" els=").Append(fields.Els.ToString(Inv))
                .Append(" elsFound=").Append(fields.ElsFound.ToString(Inv))
                .Append(" elsBad=").Append(fields.ElsBad.ToString(Inv))
                .Append(" absent=").Append(ProbeFormatRules.NoneIfEmpty(fields.Absent));
            return line.ToString();
        }

        // ============================================================================================
        // 八、行拼装：元素行（字段序 = 契约，规格 §1.3）
        // ============================================================================================

        /// <summary>元素行输入（宿主取运行时真值填入）。</summary>
        public struct UiProbeElementFields
        {
            /// <summary>目录全键形（<c>panelKey.el</c>，族写展开形 <c>hud.slot3</c>）。</summary>
            public string Key;
            /// <summary>八类别之一。</summary>
            public UiProbeCategory Category;
            /// <summary>源码登记的链路掩码（<c>A</c>/<c>B+C</c>/<c>D</c>/<c>none</c>）。</summary>
            public string Chains;
            /// <summary>目录判据 token。</summary>
            public string Expect;
            /// <summary>判定结果（<c>ok</c>/<c>bad</c>/<c>na</c>）。</summary>
            public string Verdict;
            /// <summary>元素节点是否激活。</summary>
            public bool Act;
            /// <summary>Button.interactable；无 Button ⇒ null ⇒ <c>na</c>。</summary>
            public bool? Interactable;
            /// <summary>门禁真值（仅门禁型 real_button 取 on/off）；null ⇒ <c>na</c>。</summary>
            public bool? Gate;
            /// <summary>条件隐藏伴随证据 token（<c>awakened</c>/<c>in_inventory</c>/…）；null ⇒ <c>none</c>。</summary>
            public string Cond;
            /// <summary>按钮/槽位标签文本（null ⇒ <c>none</c>）。</summary>
            public string Label;
            /// <summary>元素屏幕坐标（2 个浮点）；null ⇒ <c>none</c>。</summary>
            public IList<float> Screen;
            /// <summary>矩形（4 个浮点：宽、高、锚点 x、锚点 y）；null ⇒ <c>none</c>。</summary>
            public IList<float> Rect;
            /// <summary>EventSystem 首命中是否为该元素；null ⇒ <c>na</c>。</summary>
            public bool? EsHit;
            /// <summary>EventSystem 首命中是否为该元素的子节点；null ⇒ <c>na</c>。</summary>
            public bool? EsHitTarget;
            /// <summary>遮挡该元素的节点全路径（null ⇒ <c>none</c>）。</summary>
            public string EsBlockedBy;
            /// <summary>面板级命中（Panel 矩形内含点）；null ⇒ <c>na</c>。</summary>
            public bool? PanelHit;
            /// <summary>Button 缓存引用状态（<c>present</c>/<c>absent</c>/<c>stale</c>）。</summary>
            public string ButtonState;
            /// <summary>宿主创建点 <c>file:line</c>（取自目录 <see cref="UiProbeElementSpec.Src"/>）。</summary>
            public string Src;
        }

        /// <summary>
        /// 元素行：<c>dd: uiprobe el=&lt;panel&gt;.&lt;el&gt; cat=&lt;category&gt; chains=&lt;A|B|C|D|A+C|none&gt;
        /// expect=&lt;token&gt; verdict=&lt;ok|bad|na&gt; act=&lt;0|1&gt; interactable=&lt;0|1|na&gt; gate=&lt;on|off|na&gt;
        /// cond=&lt;token|none&gt; label=&lt;text|none&gt; scr=&lt;x,y|none&gt; rect=&lt;w,h,ap x,y|none&gt;
        /// esHit=&lt;0|1|na&gt; esHitTarget=&lt;0|1|na&gt; esBlockedBy=&lt;path|none&gt; panelHit=&lt;0|1|na&gt;
        /// btn=&lt;present|absent|stale&gt; src=&lt;file:line&gt;</c>。
        /// </summary>
        public static string ElementLine(UiProbeElementFields fields)
        {
            var line = new StringBuilder();
            line.Append("dd: uiprobe el=").Append(ProbeFormatRules.NoneIfEmpty(fields.Key))
                .Append(" cat=").Append(CategoryToken(fields.Category))
                .Append(" chains=").Append(ChainsText(fields.Chains))
                .Append(" expect=").Append(ProbeFormatRules.NoneIfEmpty(fields.Expect))
                .Append(" verdict=").Append(ProbeFormatRules.NoneIfEmpty(fields.Verdict))
                .Append(" act=").Append(ProbeFormatRules.BoolToken(fields.Act))
                .Append(" interactable=").Append(InteractableToken(fields.Interactable))
                .Append(" gate=").Append(GateToken(fields.Gate))
                .Append(" cond=").Append(ProbeFormatRules.NoneIfEmpty(fields.Cond))
                .Append(" label=").Append(ProbeFormatRules.NoneIfEmpty(fields.Label))
                .Append(" scr=").Append(PointText(fields.Screen))
                .Append(" rect=").Append(RectText(fields.Rect))
                .Append(" esHit=").Append(InteractableToken(fields.EsHit))
                .Append(" esHitTarget=").Append(InteractableToken(fields.EsHitTarget))
                .Append(" esBlockedBy=").Append(ProbeFormatRules.NoneIfEmpty(fields.EsBlockedBy))
                .Append(" panelHit=").Append(InteractableToken(fields.PanelHit))
                .Append(" btn=").Append(ProbeFormatRules.NoneIfEmpty(fields.ButtonState))
                .Append(" src=").Append(ProbeFormatRules.NoneIfEmpty(fields.Src));
            return line.ToString();
        }

        // ============================================================================================
        // 九、行拼装：失败行（reason 只允许取本类常量）
        // ============================================================================================

        /// <summary>失败行输入（可选字段按规格 §1.3 顺序输出：panel → el → candidates → family/max）。</summary>
        public struct UiProbeFailFields
        {
            /// <summary>失败原因（<see cref="ReasonTable"/> 常量之一）。</summary>
            public string Reason;
            /// <summary>涉及面板键（无则 null，不输出该段）。</summary>
            public string Panel;
            /// <summary>涉及元素键（无则 null，不输出该段）。</summary>
            public string El;
            /// <summary>歧义候选条数（&gt;0 才输出 <c>candidates=</c>）。</summary>
            public int Candidates;
            /// <summary>越界族名（非空才输出 <c>family= max=</c>）。</summary>
            public string Family;
            /// <summary>该族的运行时上限（配合 <see cref="Family"/>）。</summary>
            public int FamilyMax;
        }

        /// <summary>
        /// 失败行：<c>dd: uiprobe ok=0 reason=&lt;token&gt; [panel=&lt;k&gt;] [el=&lt;k&gt;] [candidates=&lt;n&gt;]
        /// [family=&lt;k&gt; max=&lt;n&gt;]</c>。失败是返回值，不是异常。
        /// </summary>
        public static string FailLine(UiProbeFailFields fields)
        {
            var line = new StringBuilder();
            line.Append("dd: uiprobe ok=0 reason=").Append(ProbeFormatRules.NoneIfEmpty(fields.Reason));
            if (!string.IsNullOrEmpty(fields.Panel)) line.Append(" panel=").Append(fields.Panel);
            if (!string.IsNullOrEmpty(fields.El)) line.Append(" el=").Append(fields.El);
            if (fields.Candidates > 0) line.Append(" candidates=").Append(fields.Candidates.ToString(Inv));
            if (!string.IsNullOrEmpty(fields.Family))
            {
                line.Append(" family=").Append(fields.Family)
                    .Append(" max=").Append(fields.FamilyMax.ToString(Inv));
            }
            return line.ToString();
        }

        // ============================================================================================
        // 十、行拼装：层序行（每模态面板 1 行；sortRel 关系断言面）
        // ============================================================================================

        /// <summary>层序行输入。</summary>
        public struct UiProbeLayersFields
        {
            /// <summary>面板键。</summary>
            public string Key;
            /// <summary>实测层序（或 <c>inherited</c>/<c>none</c>）。</summary>
            public string Sort;
            /// <summary>实测关系量（或 <c>inherited</c>/<c>none</c>）。</summary>
            public string SortRel;
            /// <summary>层序判据 token（<c>1</c>/<c>0</c>/<c>na</c>）。</summary>
            public string SortOk;
            /// <summary>是否在模态栈（交叉验证 skilllibadmin 的 +ModalDelta 分支）。</summary>
            public bool Stacked;
        }

        /// <summary>
        /// 层序行：<c>dd: uiprobe layers panel=&lt;key&gt; sort=&lt;n|inherited|none&gt; sortRel=&lt;n|inherited|none&gt;
        /// sortOk=&lt;1|0|na&gt; stacked=&lt;0|1&gt;</c>。
        /// </summary>
        public static string LayersLine(UiProbeLayersFields fields)
        {
            var line = new StringBuilder();
            line.Append("dd: uiprobe layers panel=").Append(ProbeFormatRules.NoneIfEmpty(fields.Key))
                .Append(" sort=").Append(SortText(fields.Sort))
                .Append(" sortRel=").Append(SortText(fields.SortRel))
                .Append(" sortOk=").Append(TriToken(fields.SortOk))
                .Append(" stacked=").Append(ProbeFormatRules.BoolToken(fields.Stacked));
            return line.ToString();
        }

        // ============================================================================================
        // 十之二、行拼装：生命周期行 / 元素计数对账行
        //
        // 规格 §1.2 给了 lifecycle 的字段清单（present/built/attempted/shown/rebuild/absent），§3.5 给了
        // census 的整行样例（panel/expect/found/missing/extra）；但 §6.2 的 Core 函数清单只列了四种 builder，
        // 而宿主禁自拼行前缀（§6.3：DdUiProbe* 方法体内 "dd: uiprobe" 计数必须为 0）⇒ 这两行只能由 Core 产出。
        // 字段序按规格字面顺序固定为契约（B2 报告 §6 歧义 1 已登记该缺口）。
        // ============================================================================================

        /// <summary>生命周期行输入（宿主每键填一次；<c>rebuild</c> 只有 charsheet 有真实计数器，其余恒 0）。</summary>
        public struct UiProbeLifecycleFields
        {
            /// <summary>目录真键（别名键原样输出）。</summary>
            public string Key;
            /// <summary>宿主 GameObject 是否已创建。</summary>
            public bool Present;
            /// <summary>内容是否已构建。</summary>
            public bool Built;
            /// <summary>构建尝试次数（<c>attempted</c>；0 = 从未尝试 ⇒ <c>absent_not_built</c>）。</summary>
            public int Attempted;
            /// <summary>逐面板内部可见态。</summary>
            public bool Shown;
            /// <summary>重建次数（<c>charsheet</c> 的 <c>_rebuildCount</c>；无计数器恒 0）。</summary>
            public int Rebuild;
            /// <summary>absent 成因 token（null ⇒ <c>absent=none</c>）。</summary>
            public string Absent;
        }

        /// <summary>
        /// 生命周期行：<c>dd: uiprobe lifecycle panel=&lt;key&gt; present=&lt;0|1&gt; built=&lt;0|1&gt;
        /// attempted=&lt;n&gt; shown=&lt;0|1&gt; rebuild=&lt;n&gt; absent=&lt;reason|none&gt;</c>。
        /// </summary>
        public static string LifecycleLine(UiProbeLifecycleFields fields)
        {
            var line = new StringBuilder();
            line.Append("dd: uiprobe lifecycle panel=").Append(ProbeFormatRules.NoneIfEmpty(fields.Key))
                .Append(" present=").Append(ProbeFormatRules.BoolToken(fields.Present))
                .Append(" built=").Append(ProbeFormatRules.BoolToken(fields.Built))
                .Append(" attempted=").Append(fields.Attempted.ToString(Inv))
                .Append(" shown=").Append(ProbeFormatRules.BoolToken(fields.Shown))
                .Append(" rebuild=").Append(fields.Rebuild.ToString(Inv))
                .Append(" absent=").Append(ProbeFormatRules.NoneIfEmpty(fields.Absent));
            return line.ToString();
        }

        /// <summary>元素计数对账行输入（<c>expect</c> 与面板行 <c>els</c> 同源同值）。</summary>
        public struct UiProbeCensusFields
        {
            /// <summary>目录真键。</summary>
            public string Key;
            /// <summary>注册表预期元素数（族按运行时真源展开）。</summary>
            public int Expect;
            /// <summary>实取到元素数。</summary>
            public int Found;
            /// <summary>注册表有、实取没有的元素键（空 ⇒ <c>missing=none</c>）。</summary>
            public IList<string> Missing;
            /// <summary>实取有、注册表没有的元素键（空 ⇒ <c>extra=none</c>）。</summary>
            public IList<string> Extra;
        }

        /// <summary>
        /// 元素计数对账行：<c>dd: uiprobe census panel=&lt;key&gt; expect=&lt;n&gt; found=&lt;n&gt;
        /// missing=&lt;k,k|none&gt; extra=&lt;k,k|none&gt;</c>（规格 §3.5 样例即字段表）。
        /// </summary>
        public static string CensusLine(UiProbeCensusFields fields)
        {
            var line = new StringBuilder();
            line.Append("dd: uiprobe census panel=").Append(ProbeFormatRules.NoneIfEmpty(fields.Key))
                .Append(" expect=").Append(fields.Expect.ToString(Inv))
                .Append(" found=").Append(fields.Found.ToString(Inv))
                .Append(" missing=").Append(KeyListText(fields.Missing))
                .Append(" extra=").Append(KeyListText(fields.Extra));
            return line.ToString();
        }

        /// <summary>键列表 → <c>k1,k2</c>；空列表 ⇒ <c>none</c>（census 的 missing/extra 共用）。</summary>
        private static string KeyListText(IList<string> keys)
        {
            if (keys == null || keys.Count == 0) return ProbeFormatRules.NoneToken;
            var text = new StringBuilder();
            for (int i = 0; i < keys.Count; i++)
            {
                if (i > 0) text.Append(',');
                text.Append(keys[i]);
            }
            return text.ToString();
        }

        // ============================================================================================
        // 十之三、行拼装：panels 汇总行 / cats 分组行 / path 命中行（规格 §1.3 R4-4/5/6；B6a 三格式）
        //
        // 三格式共同约束（§6.2）：零 catch、零状态、零 IO、格式化一律委托 ProbeFormatRules；
        // 字段序固定为契约；**禁新增 reason 常量**（reason 表仍 17 条）。
        // ============================================================================================

        /// <summary>panels 汇总行输入（17 行聚合计数；宿主把面板行事实喂进来，Core 聚合，禁宿主自行累加后拼行）。</summary>
        public struct UiProbePanelsSummaryFields
        {
            /// <summary>目录面板键总数（固定 17）。</summary>
            public int Total;
            /// <summary>17 行中 <c>present=1</c> 的行数。</summary>
            public int Present;
            /// <summary>17 行中 <c>built=1</c> 的行数。</summary>
            public int Built;
            /// <summary>17 行中 <c>shown=1</c> 的行数。</summary>
            public int Shown;
            /// <summary>17 行中 <c>absent != none</c> 的键数。</summary>
            public int Absent;
        }

        /// <summary>
        /// panels 汇总行（规格 §1.3 / R4-4）：<c>dd: uiprobe panels total=&lt;n&gt; present=&lt;n&gt;
        /// built=&lt;n&gt; shown=&lt;n&gt; absent=&lt;n&gt;</c>。
        /// </summary>
        public static string PanelsSummaryLine(UiProbePanelsSummaryFields fields)
        {
            var line = new StringBuilder();
            line.Append("dd: uiprobe panels total=").Append(fields.Total.ToString(Inv))
                .Append(" present=").Append(fields.Present.ToString(Inv))
                .Append(" built=").Append(fields.Built.ToString(Inv))
                .Append(" shown=").Append(fields.Shown.ToString(Inv))
                .Append(" absent=").Append(fields.Absent.ToString(Inv));
            return line.ToString();
        }

        /// <summary>cats 分组行输入（每有元素的类别一行；无元素面板零行由宿主控制，不落到本 builder）。</summary>
        public struct UiProbeCatsFields
        {
            /// <summary>目录真键。</summary>
            public string Key;
            /// <summary>八类别之一。</summary>
            public UiProbeCategory Category;
            /// <summary>该类别的元素总数（= ok + bad + na）。</summary>
            public int N;
            /// <summary>verdict=ok 数。</summary>
            public int Ok;
            /// <summary>verdict=bad 数。</summary>
            public int Bad;
            /// <summary>verdict=na 数。</summary>
            public int Na;
        }

        /// <summary>
        /// cats 分组行（规格 §1.3 / R4-5）：<c>dd: uiprobe cats panel=&lt;k&gt; cat=&lt;category&gt;
        /// n=&lt;n&gt; ok=&lt;n&gt; bad=&lt;n&gt; na=&lt;n&gt;</c>。
        /// </summary>
        public static string CatsLine(UiProbeCatsFields fields)
        {
            var line = new StringBuilder();
            line.Append("dd: uiprobe cats panel=").Append(ProbeFormatRules.NoneIfEmpty(fields.Key))
                .Append(" cat=").Append(CategoryToken(fields.Category))
                .Append(" n=").Append(fields.N.ToString(Inv))
                .Append(" ok=").Append(fields.Ok.ToString(Inv))
                .Append(" bad=").Append(fields.Bad.ToString(Inv))
                .Append(" na=").Append(fields.Na.ToString(Inv));
            return line.ToString();
        }

        /// <summary>path 命中行输入（兜底节点自有 schema，不走 <see cref="ElementLine"/>；<c>hit=1</c> 由 builder 固定输出）。</summary>
        public struct UiProbePathFields
        {
            /// <summary>全路径（<c>GameObjectPath</c> 口径，<c>/</c> 连接）。</summary>
            public string Path;
            /// <summary>节点 <c>activeInHierarchy</c>。</summary>
            public bool Act;
            /// <summary>节点矩形中心屏幕坐标（2 个浮点）；未激活/不可投影 ⇒ null ⇒ <c>scr=none</c>。</summary>
            public IList<float> Screen;
        }

        /// <summary>
        /// path 命中行（规格 §1.3 / R4-6，自有 schema）：<c>dd: uiprobe path=&lt;fullPath&gt; hit=1
        /// act=&lt;0|1&gt; scr=&lt;x,y|none&gt;</c>。唯一命中才调用本 builder；<c>hit</c> 恒输出 <c>1</c>。
        /// </summary>
        public static string PathLine(UiProbePathFields fields)
        {
            var line = new StringBuilder();
            line.Append("dd: uiprobe path=").Append(ProbeFormatRules.NoneIfEmpty(fields.Path))
                .Append(" hit=1")
                .Append(" act=").Append(ProbeFormatRules.BoolToken(fields.Act))
                .Append(" scr=").Append(PointText(fields.Screen));
            return line.ToString();
        }

        // ============================================================================================
        // 十一、内部 token 化（一律委托 ProbeFormatRules 的单源规则，禁第二份实现）
        // ============================================================================================

        /// <summary>面板类型 → <c>kind=</c> token。</summary>
        public static string PanelKindToken(UiProbePanelKind kind)
        {
            switch (kind)
            {
                case UiProbePanelKind.Modal: return "modal";
                case UiProbePanelKind.Embedded: return "embedded";
                case UiProbePanelKind.Nested: return "nested";
                case UiProbePanelKind.Subcanvas: return "subcanvas";
                case UiProbePanelKind.Alias: return "alias";
                default: return ProbeFormatRules.NoneToken;
            }
        }

        private static string CfgToken(int? cfg)
        {
            if (cfg == null) return VerdictNa;
            return ProbeFormatRules.BoolToken(cfg.Value != 0);
        }

        private static string TriToken(string token)
        {
            return string.IsNullOrEmpty(token) ? VerdictNa : token;
        }

        private static string SortText(string token)
        {
            return string.IsNullOrEmpty(token) ? ProbeFormatRules.NoneToken : token;
        }

        private static string InteractableToken(bool? value)
        {
            return value == null ? VerdictNa : ProbeFormatRules.BoolToken(value.Value);
        }

        private static string GateToken(bool? gateOn)
        {
            if (gateOn == null) return VerdictNa;
            return gateOn.Value ? "on" : "off";
        }

        private static string TextOrNoneOrNa(string text)
        {
            if (text == null) return VerdictNa;
            return text.Length == 0 ? ProbeFormatRules.NoneToken : text;
        }

        private static string ChainsText(string chains)
        {
            return string.IsNullOrEmpty(chains) ? ProbeFormatRules.NoneToken : chains;
        }

        /// <summary>
        /// 四角屏幕坐标 → <c>x,y;x,y;x,y;x,y</c>（顺序 = 调用方给的 GetWorldCorners 顺序，探针不改序）。
        /// 非 8 元 ⇒ <c>none</c>（不打印半截坐标）。
        /// </summary>
        public static string CornersText(IList<float> corners)
        {
            if (corners == null || corners.Count != 8) return ProbeFormatRules.NoneToken;
            var text = new StringBuilder();
            for (int i = 0; i < 4; i++)
            {
                if (i > 0) text.Append(';');
                text.Append(ProbeFormatRules.TwoDecimals(corners[i * 2]))
                    .Append(',')
                    .Append(ProbeFormatRules.TwoDecimals(corners[i * 2 + 1]));
            }
            return text.ToString();
        }

        /// <summary>单点坐标 → <c>x,y</c>；非 2 元 ⇒ <c>none</c>。</summary>
        public static string PointText(IList<float> point)
        {
            if (point == null || point.Count != 2) return ProbeFormatRules.NoneToken;
            return ProbeFormatRules.TwoDecimals(point[0]) + "," + ProbeFormatRules.TwoDecimals(point[1]);
        }

        /// <summary>矩形 → <c>w,h,ap x,y</c>（宽、高、anchoredPosition）；非 4 元 ⇒ <c>none</c>。</summary>
        public static string RectText(IList<float> rect)
        {
            if (rect == null || rect.Count != 4) return ProbeFormatRules.NoneToken;
            return ProbeFormatRules.TwoDecimals(rect[0]) + ","
                 + ProbeFormatRules.TwoDecimals(rect[1]) + ",ap "
                 + ProbeFormatRules.TwoDecimals(rect[2]) + ","
                 + ProbeFormatRules.TwoDecimals(rect[3]);
        }

        /// <summary>链路掩码是否包含指定链路（<c>A</c>/<c>B</c>/<c>C</c>/<c>D</c>；<c>none</c> 恒 false）。</summary>
        public static bool ChainsContain(string chains, char link)
        {
            if (string.IsNullOrEmpty(chains)) return false;
            string text = chains.Trim();
            if (string.Equals(text, ProbeFormatRules.NoneToken, StringComparison.Ordinal)) return false;
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] == link) return true;
            }
            return false;
        }

        /// <summary>链路掩码是否为「零接线」。空串也按零接线处理（目录缺省语义同 none）。</summary>
        public static bool IsNoChains(string chains)
        {
            if (string.IsNullOrEmpty(chains)) return true;
            return string.Equals(chains.Trim(), ProbeFormatRules.NoneToken, StringComparison.Ordinal);
        }
    }
}
