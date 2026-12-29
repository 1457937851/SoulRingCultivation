using System;
using System.Collections.Generic;
using System.Globalization;

namespace DouluoDalu
{
    // ============================================================================================
    // M8-14 服务器校验 + 参数钳制 —— 治理闸组合式判定（纯核心层，零 Unity）。
    //
    // 同一个 <see cref="Evaluate"/> 用于三方（提案 §3.2 GovernanceGate 组合式设计）：
    //   写门（SkillRegistryWriteService，服务器写注册表前）、入池门（SkillCatalog 已在跑 lint，
    //   14 只提供同一份 LintOptions 保证同源）、编辑器/面板展示（ClampPreviews 预览「服务器实际生效值」）。
    //
    // 组合顺序（xUnit 锁序，错序会让「超 16KB 且 lint 红」报错理由不对）：
    //   ① 结构（复用 13a SkillRegistryWriteRules.DefaultGate 同一判定，不写第二份）
    //   ② lint（复用 04 SkillDefV3Lint.LintSingle，治理档 options 单源 LintOptions）
    //   ③ Limits（本表新增钳制：dmg_scale/radius 四处/召唤/投射物/传送距离/白名单）
    //   ④ Budget（【2026-12-23 尘拍板 · 积分硬上限】余额 < 0 在 ② lint 红码 budget_over 已拒收；
    //     此处保留显式拒收兼诊断字段 BudgetScore/BudgetOver，不再存在「负分可存」路径）
    //   ⑤ ClampPreview（ClampInPlace 同表差异 → 面板展示「服务器实际生效值」）
    //
    // Limits 判定与 ClampInPlace 用**同一张 limits 表**（SkillGovernanceLimitValues 实例入参），
    // 两函数体都不得出现字面量 10/30/24（xUnit 源码锁）。
    // ============================================================================================

    /// <summary>治理闸拒绝原因闭集（写门/面板共用；人话拼装在 <see cref="SkillGovernanceRules.DescribeReason"/>）。</summary>
    public enum SkillGovernanceRejectCode
    {
        None = 0,
        EmptyId = 1,
        IdTooLong = 2,
        TooLarge = 3,
        TooMany = 4,
        Invalid = 5,
        LintRed = 6,
        DmgScale = 7,
        Radius = 8,
        MaxTargets = 9,
        SummonCount = 10,
        ProjectileCount = 11,
        Whitelist = 12,
        TeleportDistance = 13,
        /// <summary>削韧倍率超治理上限（`stagger`；与语法层 <see cref="SkillParamRules.MaxStaggerMul"/> 同一张尺）。</summary>
        Stagger = 14,
        /// <summary>击退倍率超治理上限（`knockback`；与语法层 <see cref="SkillParamRules.MaxKnockbackMul"/> 同一张尺）。</summary>
        Knockback = 15,
        /// <summary>处决线（`hp_threshold`）超**群体/单体差异化治理帽**（积分片 b · I4/C3；分类单源
        /// <see cref="SkillFinisherGovernanceRules.Classify"/>）。</summary>
        FinisherThreshold = 16,
    }

    /// <summary>一次治理闸判定结果（纯数据；Accepted=false 即拒收，红字三段见 ActualValue/LimitValue/Suggestion）。</summary>
    public sealed class SkillGovernanceVerdict
    {
        public bool Accepted = true;
        public SkillGovernanceRejectCode Code = SkillGovernanceRejectCode.None;
        public string ReasonZh = "";
        /// <summary>实测值文本（拒收红字第一段）。</summary>
        public string ActualValue = "";
        /// <summary>上限文本（拒收红字第二段）。</summary>
        public string LimitValue = "";
        /// <summary>建议值文本（拒收红字第三段；lint Suggestion 现成范式）。</summary>
        public string Suggestion = "";
        public int RedCount;
        public int YellowCount;
        /// <summary>预算超阈值（【2026-12-23 积分硬上限】余额 < 0 ⇒ 拒收；Accepted 为真时恒 false）。</summary>
        public bool BudgetOver;
        public float BudgetScore;
        /// <summary>ClampPreview：原文 → 服务器生效值的差异项（面板展示用）。</summary>
        public readonly List<string> ClampPreviews = new List<string>();
    }

    /// <summary>
    /// 「载荷容器」维：一个定义里**能挂载荷参数**的全部存储位（2026-12-08 工单 spec-forge-reskin-payloadgate）。
    /// <para>为什么需要这个枚举：治理闸过去只扫主容器（<c>def.target_params</c> / <c>def.delivery_params</c> /
    /// <c>def.payloads[]</c>），而面板对 <c>empower.attack_payload</c> / <c>empty_cast.fallback</c> /
    /// <c>toggle.off_payloads</c> / <c>true_body_variant.*</c> / <c>segments.segments[].params</c> 也挂了（或将要挂）
    /// 实时红字 ⇒ 写门不扫这些位就成了「红字说谎」（实测 999 半径照存）。本枚举 +
    /// <see cref="SkillGovernanceRules.EnumerateAllPayloads"/> 是「哪些位要判」的**唯一清单**：新增容器时
    /// xUnit 反射锁会红，逼你在这里登记，而不是在三处判定里各漏一遍。</para>
    /// </summary>
    public enum SkillPayloadContainer
    {
        /// <summary><c>def.payloads[]</c>（主载荷）。</summary>
        Main = 0,
        /// <summary><c>def.empower.attack_payload</c>（赋能窗口内每次合格攻击携带的载荷）。</summary>
        EmpowerAttack = 1,
        /// <summary><c>def.empty_cast.fallback</c>（前置门不满足时改放的载荷）。</summary>
        EmptyCastFallback = 2,
        /// <summary><c>def.toggle.off_payloads[]</c>（关闭态载荷）。</summary>
        ToggleOff = 3,
        /// <summary><c>def.true_body_variant.payloads[]</c>（真身态覆盖载荷）。</summary>
        TrueBodyVariant = 4,
        /// <summary><c>def.true_body_variant.target_params</c>（真身态选目标字典；纯字典位，无 payload 对象）。</summary>
        TrueBodyTargetParams = 5,
        /// <summary><c>def.true_body_variant.delivery_params</c>（真身态投送字典；纯字典位）。</summary>
        TrueBodyDeliveryParams = 6,
        /// <summary><c>def.segments.segments[].params</c>（段参数覆盖；纯字典位）。</summary>
        SegmentOverride = 7,
    }

    /// <summary>
    /// 一个载荷存储位（容器 + 确定性路径 + 判据靶）：治理闸三面（CheckLimits / ClampInPlace / lint CheckRadiusHigh）
    /// 与面板实时校验共用的最小契约。
    /// <para><see cref="Kind"/> 为 null 的位是**纯字典位**（真身两档字典 / 段覆盖）：那里没有效果块种类，
    /// 「按 kind 才判」的规则（召唤 count / 传送门）在这些位上不适用；<see cref="Payload"/> 反之在纯字典位为 null。</para>
    /// </summary>
    public readonly struct SkillGovernancePayloadSite
    {
        /// <summary>所属容器（决定错误文案前缀与「哪些键要判」）。</summary>
        public readonly SkillPayloadContainer Container;

        /// <summary>
        /// 确定性路径（同一定义恒定同一串，供红字/clamp label 指名位置）：
        /// <c>payloads[0]</c> / <c>empower.attack_payload</c> / <c>empty_cast.fallback</c> /
        /// <c>toggle.off_payloads[1]</c> / <c>true_body_variant.payloads[0]</c> /
        /// <c>true_body_variant.target_params</c> / <c>true_body_variant.delivery_params</c> /
        /// <c>segments[0]</c>（**列表下标 0 基**，不是段号——段号可重复/越界，下标恒唯一）。
        /// </summary>
        public readonly string Path;

        /// <summary>效果块种类；null = 纯字典位（真身两档字典 / 段覆盖）。</summary>
        public readonly SkillPayloadKind? Kind;

        /// <summary>判定/钳制靶字典（可能为 null = 该位没写任何参数）。</summary>
        public readonly Dictionary<string, string> Params;

        /// <summary>载荷对象；纯字典位为 null（供需要读 <see cref="SkillDefPayloadV3"/> 的消费方）。</summary>
        public readonly SkillDefPayloadV3 Payload;

        public SkillGovernancePayloadSite(SkillPayloadContainer container, string path, SkillPayloadKind? kind,
            Dictionary<string, string> parameters, SkillDefPayloadV3 payload)
        {
            Container = container;
            Path = path ?? "";
            Kind = kind;
            Params = parameters;
            Payload = payload;
        }

        /// <summary>是否主载荷位（<c>def.payloads[]</c>）：主载荷的错误码/文案/钳制 label 必须与历史逐字一致。</summary>
        public bool IsMain { get { return Container == SkillPayloadContainer.Main; } }
    }

    public static class SkillGovernanceRules
    {
        /// <summary>传送距离判定键（与 08/13c 同一键名，不写第二份）。</summary>
        private const string DistanceKey = "distance";
        private const string RadiusKey = "radius";
        private const string SplashRadiusKey = "splash_radius";
        private const string CountKey = "count";
        private const string PrefabKey = "prefab";
        private const string WeaponPrefabKey = "weapon_prefab";
        private const string StaggerKey = "stagger";
        private const string KnockbackKey = "knockback";

        /// <summary>
        /// 日志回调（宿主注入：Core 零宿主依赖，静默 catch 经此留痕；SchemaMigrator warningSink 同族范式）。
        /// 未注入时静默 catch 不回写日志（xUnit 直测无需日志设施）。
        /// </summary>
        public static Action<string> WarningSink;

        /// <summary>
        /// 运行期生效的治理上限（默认 = 全默认值）。宿主 SkillGovernanceConfig.Limits() 每次现读 cfg 时同步本字段，
        /// 入池门（SkillSystem 消费）与编辑器 lint（SkillForgeEditing.BudgetLintOptions）读它 ⇒ 写门/入池门/编辑器三处同源。
        /// </summary>
        public static SkillGovernanceLimitValues RuntimeLimits = SkillGovernanceLimitValues.Defaults.Clone();

        private static void LogWarning(string message)
        {
            var sink = WarningSink;
            if (sink != null) sink(message);
        }

        /// <summary>
        /// 治理档 lint options（**单一入口**，写门/入池门/编辑器三处共用，防三处各造一份阈值漂移）：
        /// 伤害/范围黄线换成治理上限（红由 Limits 判，这里仍出黄便于编辑器展示），
        /// 预算估值器接 G28 SkillForgeBudget.Score，阈值取治理 cfg 值。
        /// <paramref name="requireCustomSkillIdShape"/> 缺省 true（写门只收自定义定义）；基线不误伤门禁传 false。
        /// <para><b>本双参重载**不开** <see cref="SkillDefLintOptions.RejectBaselineVariantShape"/>（剥后缀形态红）</b>：
        /// <c>SkillCustomGrantRegistry.Build</c> 吃的就是本重载的缺省值（<c>requireCustomSkillIdShape: true</c>），
        /// 而它托的是「内置 1082 + 用户库」合并池，内置 id 全部带后缀 ⇒ 在此处开就是全池拒载。
        /// 用户库作者面请用**单参重载 <see cref="LintOptions(SkillGovernanceLimitValues)"/>**（已开该旗标）。</para>
        /// </summary>
        public static SkillDefLintOptions LintOptions(SkillGovernanceLimitValues limits, bool requireCustomSkillIdShape = true)
        {
            var v = limits ?? SkillGovernanceLimitValues.Defaults;
            return new SkillDefLintOptions
            {
                MaxDmgScale = v.MaxDmgScale,
                MaxRadius = v.MaxRadiusMeters,
                // 数值配置批 a2（spec §20 E6）：处决线两档帽走整张快照（与写门/编辑器/运行期钳制同源）
                Limits = v,
                BudgetEstimator = SkillForgeBudget.Score,
                BudgetThreshold = v.BudgetThreshold,
                RequireCustomSkillIdShape = requireCustomSkillIdShape,
            };
        }

        /// <summary>
        /// **用户库（自定义定义库）口径**（单参重载 = 唯一作者面入口，2026-12-07 片 1′ §8 P0-1）：
        /// 治理档阈值 + 两道 id 形态红（基线形态 <see cref="SkillDefV3Lint.RSkillIdBaselineShape"/> +
        /// 剥后缀变体形态 <see cref="SkillDefV3Lint.RSkillIdBaselineVariantShape"/>）。
        /// <para><b>为何单参这个形态就是「用户库口径」</b>：面板那三处（保存到库 / 分享码导入门 /
        /// <c>LoadSavedCustoms</c> 加载门）全是本单参形态，源码锁钉死该字形；
        /// 而 <c>Build</c> 与 <c>ApplyLintAdmission</c> 一律显式走双参形态且传 false——两边天然分开，
        /// 不靠「给 Build 传内置 id 豁免集」（那会连冒牌货一起豁免，§8 P0-1 修正 5）。</para>
        /// </summary>
        public static SkillDefLintOptions LintOptions(SkillGovernanceLimitValues limits)
        {
            SkillDefLintOptions options = LintOptions(limits, true);
            options.RejectBaselineVariantShape = true;
            return options;
        }

        /// <summary>
        /// 治理闸判定（写门/面板同一入口）。顺序：结构 → lint → limits → budget（只记）→ clamp 预览。
        /// <paramref name="existingCount"/> = 服务器注册表当前条目数（不含本条；TryUpsert 口径）。
        /// <paramref name="requireCustomSkillIdShape"/> 缺省 true（写门只收自定义定义）；
        /// 基线不误伤门禁（xUnit 基线全量零红）传 false。
        /// </summary>
        public static SkillGovernanceVerdict Evaluate(SkillDefV3 def, int existingCount, SkillGovernanceLimitValues limits, bool requireCustomSkillIdShape = true)
        {
            var v = limits ?? SkillGovernanceLimitValues.Defaults;
            var verdict = new SkillGovernanceVerdict();

            // ① 结构：复用 13a DefaultGate（空 id/超长/超 16KB/超 200 总数）——同一判定不写第二份
            var structural = SkillRegistryWriteRules.DefaultGate(def, existingCount);
            if (structural != SkillRegistryWriteStatus.Accepted)
            {
                verdict.Accepted = false;
                verdict.Code = MapStructural(structural);
                verdict.ReasonZh = DescribeStructural(structural);
                return verdict;
            }

            // ② lint（04 单同源；红 = 拒收，取第一条红的人话与建议）
            // 2026-12-07 片 1′（§8 P0-1）：写门=用户库入口 ⇒ requireCustomSkillIdShape=true 时同步开剥后缀形态红；
            // 基线不误伤门禁（传 false，如 ForgeGovernanceGate 的创造预检）保持不开。
            SkillDefLintOptions lintOptions = LintOptions(v, requireCustomSkillIdShape);
            if (requireCustomSkillIdShape) lintOptions.RejectBaselineVariantShape = true;
            var report = SkillDefV3Lint.LintSingle(def, lintOptions);
            verdict.RedCount = report.RedCount;
            verdict.YellowCount = report.YellowCount;
            if (!report.CanSave)
            {
                verdict.Accepted = false;
                verdict.Code = SkillGovernanceRejectCode.LintRed;
                for (int i = 0; i < report.Issues.Count; i++)
                {
                    var issue = report.Issues[i];
                    if (issue.Severity != SkillDefLintSeverity.Red) continue;
                    verdict.ReasonZh = issue.Message;
                    verdict.Suggestion = issue.Suggestion;
                    break;
                }
                if (string.IsNullOrEmpty(verdict.ReasonZh)) verdict.ReasonZh = "lint 校验未通过";
                // P2-2：拒收分支也要填钳制预览（面板对「被拒定义」展示服务器实际生效值）
                CollectClampPreviews(def, v, verdict.ClampPreviews);
                return verdict;
            }

            // ③ Limits（逐项，与 ClampInPlace 同表）
            if (!CheckLimits(def, v, verdict, requireCustomSkillIdShape))
            {
                // P2-2：拒收分支也要填钳制预览（否则能 Accept 的定义永远无差异、面板恒「无钳制命中」）
                CollectClampPreviews(def, v, verdict.ClampPreviews);
                return verdict;
            }

            // ④ Budget【2026-12-23 尘拍板 · 积分硬上限】
            // H4（2026-12-10 积分片）：判据翻成「剩余积分 < 0」；v.BudgetThreshold 只作身份标记保留（键不删、1.0 前不 bump）。
            // 余额 < 0 在 ② 已被 lint 红码 budget_over 拒收（LintOptions 恒注入 SkillForgeBudget.Score）⇒ 正常永远走不到本拒收分支；
            // 此处仍显式拒收 = 纵深防御（将来若有人改动 lint 注入，写门/投稿也不放负分入册；原因文案与 lint 同口径）。
            float? score = SkillForgeBudget.Score(def);
            verdict.BudgetScore = score.HasValue ? score.Value : 0f;
            verdict.BudgetOver = score.HasValue && score.Value < 0f;
            if (verdict.BudgetOver)
            {
                verdict.Accepted = false;
                verdict.Code = SkillGovernanceRejectCode.LintRed;
                verdict.ReasonZh = "余额不足：剩余积分 " + score.Value.ToString("0.#", CultureInfo.InvariantCulture)
                    + "（须 ≥ 0 才能保存）";
                verdict.Suggestion = "加 CD / 魂力或体力消耗（产分）、缩射程或张角、或降伤害倍率（耗分）";
                CollectClampPreviews(def, v, verdict.ClampPreviews);
                return verdict;
            }

            // ⑤ ClampPreview（同表差异预览，供面板展示「服务器实际生效值」）
            CollectClampPreviews(def, v, verdict.ClampPreviews);
            return verdict;
        }

        /// <summary>
        /// 载入净化（L2）就地钳制：把 <paramref name="defs"/> 里每个定义的越界值钳到治理上限，
        /// 每处改动回调一次 <paramref name="onClamped"/>（宿主写审计）。返回改动总数。
        /// 与 <see cref="Evaluate"/> 共用同一 limits 表——判定在哪拒，这里就在哪钳。
        /// </summary>
        public static int ClampInPlace(IReadOnlyList<SkillDefV3> defs, SkillGovernanceLimitValues limits, Action<SkillDefV3, string> onClamped)
        {
            var v = limits ?? SkillGovernanceLimitValues.Defaults;
            if (defs == null) return 0;
            int changed = 0;
            for (int i = 0; i < defs.Count; i++)
            {
                var def = defs[i];
                if (def == null) continue;
                changed += ClampOneInPlace(def, v, onClamped);
            }
            return changed;
        }

        private static int ClampOneInPlace(SkillDefV3 def, SkillGovernanceLimitValues v, Action<SkillDefV3, string> onClamped)
        {
            int changed = 0;

            if (def.DmgScale > v.MaxDmgScale)
            {
                if (onClamped != null) onClamped(def, DescribeClamp("dmg_scale", def.DmgScale, v.MaxDmgScale));
                def.DmgScale = v.MaxDmgScale;
                changed++;
            }

            changed += ClampMapValue(def.TargetParams, RadiusKey, v.MaxRadiusMeters, "target.radius", def, onClamped);
            changed += ClampMapValue(def.DeliveryParams, RadiusKey, v.MaxRadiusMeters, "delivery.radius", def, onClamped);
            changed += ClampMapValue(def.DeliveryParams, SplashRadiusKey, v.MaxRadiusMeters, "delivery.splash_radius", def, onClamped);
            // 2026-12-08 补判（spec-forge-reskin-tbvsplash）：真身变体 delivery_params.splash_radius 与主字典同键同表
            // （面板那一行也是复用 DeliveryParamField ⇒ FieldRadius 挂「保存将被拒绝」；不钳就成了「红字说谎」）。
            changed += ClampMapValue(def.TrueBodyVariant != null ? def.TrueBodyVariant.DeliveryParams : null,
                SplashRadiusKey, v.MaxRadiusMeters, "true_body_variant.delivery_params.splash_radius", def, onClamped);
            // 2026-12-08 容器扩扫（"判定在哪拒，这里就在哪钳"）：radius 全容器同表。
            // 主载荷 label 保持既有字符串（"payload.radius"，有测试断言）；其余带确定性路径（empower.attack_payload.radius …）。
            foreach (SkillGovernancePayloadSite site in EnumerateAllPayloads(def))
            {
                changed += ClampMapValue(site.Params, RadiusKey, v.MaxRadiusMeters, ClampLabelOf(site, "payload.radius", RadiusKey), def, onClamped);
            }

            // 召唤 count：枚举器里 Kind==Summon 的位 + 段覆盖位（仅主载荷含召唤块时；与 CheckLimits 同一条例外）
            bool mainHasSummon = MainPayloadsContainSummon(def);
            foreach (SkillGovernancePayloadSite site in EnumerateAllPayloads(def))
            {
                if (site.Container == SkillPayloadContainer.SegmentOverride)
                {
                    if (!mainHasSummon) continue;
                }
                else if (site.Kind != SkillPayloadKind.Summon) continue;
                changed += ClampIntMapValue(site.Params, CountKey, v.MaxSummonsPerSkillCast,
                    ClampLabelOf(site, "summon.count", CountKey), def, onClamped, onlyWhenPositive: true);
            }
            changed += ClampIntMapValue(def.DeliveryParams, CountKey, v.MaxProjectilesPerCast, "delivery.count", def, onClamped, onlyWhenPositive: true);
            // 真身变体 delivery_params.count：与主字典同表
            foreach (SkillGovernancePayloadSite site in EnumerateAllPayloads(def))
            {
                if (site.Container != SkillPayloadContainer.TrueBodyDeliveryParams) continue;
                changed += ClampIntMapValue(site.Params, CountKey, v.MaxProjectilesPerCast,
                    ClampLabelOf(site, "delivery.count", CountKey), def, onClamped, onlyWhenPositive: true);
            }
            if (HasTeleportBlock(def))
            {
                changed += ClampMapValue(def.DeliveryParams, DistanceKey, v.FriendlyTeleportMaxMeters, "delivery.distance(传送)", def, onClamped);
                // 真身变体 delivery_params.distance：同一道「有传送块」门 + 同一友军上限
                foreach (SkillGovernancePayloadSite site in EnumerateAllPayloads(def))
                {
                    if (site.Container != SkillPayloadContainer.TrueBodyDeliveryParams) continue;
                    changed += ClampMapValue(site.Params, DistanceKey, v.FriendlyTeleportMaxMeters,
                        ClampLabelOf(site, "delivery.distance(传送)", DistanceKey + "(传送)"), def, onClamped);
                }
            }
            // 2026-12-09 片 3a（Q8 拍板）：削韧/击退倍率全容器同表（只 Damage kind 消费这两个键）。
            // 「判定在哪拒，这里就在哪钳」——否则旧档/手改档里的越界值会绕过 L2 净化直奔运行时。
            foreach (SkillGovernancePayloadSite site in EnumerateAllPayloads(def))
            {
                if (site.Kind != SkillPayloadKind.Damage) continue;
                changed += ClampMapValue(site.Params, StaggerKey, v.MaxStaggerMul,
                    ClampLabelOf(site, "payload.stagger", StaggerKey), def, onClamped);
                changed += ClampMapValue(site.Params, KnockbackKey, v.MaxKnockbackMul,
                    ClampLabelOf(site, "payload.knockback", KnockbackKey), def, onClamped);
            }
            return changed;
        }

        private static int ClampMapValue(Dictionary<string, string> map, string key, float cap, string label, SkillDefV3 def, Action<SkillDefV3, string> onClamped)
        {
            if (map == null) return 0;
            string raw;
            if (!map.TryGetValue(key, out raw)) return 0;
            float value;
            if (!TryParseFloat(raw, out value)) return 0;
            if (value <= cap) return 0;
            map[key] = Fmt(cap);
            if (onClamped != null) onClamped(def, DescribeClamp(label, value, cap));
            return 1;
        }

        private static int ClampIntMapValue(Dictionary<string, string> map, string key, int cap, string label, SkillDefV3 def, Action<SkillDefV3, string> onClamped, bool onlyWhenPositive)
        {
            if (map == null) return 0;
            string raw;
            if (!map.TryGetValue(key, out raw)) return 0;
            int value;
            if (!TryParseInt(raw, out value)) return 0;
            if (onlyWhenPositive && value <= 0) return 0;   // 缺省 0=不限不碰（基线口径）
            if (value <= cap) return 0;
            map[key] = cap.ToString(CultureInfo.InvariantCulture);
            if (onClamped != null) onClamped(def, DescribeClamp(label, value, cap));
            return 1;
        }

        private static void CollectClampPreviews(SkillDefV3 def, SkillGovernanceLimitValues v, List<string> previews)
        {
            var cloned = CloneForPreview(def);
            if (cloned == null) return;
            int changed = ClampOneInPlace(cloned, v, (d, detail) => previews.Add(detail));
            if (changed == 0) return;
        }

        private static SkillDefV3 CloneForPreview(SkillDefV3 def)
        {
            // 预览用浅克隆（只改参数字典值，不重建嵌套对象）：先深拷两份参数字典避免污染原文。
            try
            {
                string json = SkillDefV3Json.Serialize(def);
                SkillDefV3 copy;
                string error;
                return SkillDefV3Json.TryDeserialize(json, out copy, out error) ? copy : null;
            }
            catch (Exception e)
            {
                LogWarning("治理闸钳制预览克隆失败（跳过预览，判定结果仍有效）：" + e.Message);
                return null;
            }
        }

        // ============================================================================================
        // 载荷容器枚举（**单源清单**）：判定 / 钳制 / lint 黄线 / 面板实时红字四处都从这一个方法取「哪些位要判」
        //
        // 固定 yield 序（xUnit 锁序，改序 = 改首中顺序 = 打红既有断言）：
        //   Main[0..n] → EmpowerAttack → EmptyCastFallback → ToggleOff[0..n] → TrueBodyVariant[0..n]
        //   → TrueBodyTargetParams → TrueBodyDeliveryParams → SegmentOverride[0..n]
        // 每个存储位**恰好 yield 一次**；null 容器 / 空表 / 空字典跳过；null 载荷条跳过（旧循环口径）。
        //
        // 无条件扫：不做 enabled / delivery 形态的「活配置」门——面板红字本来就不看 enabled（`enabled=false` 的真身
        // 变体里写 999 半径，面板同样报红），写门若加门就成「红字说拒、保存却过」的假声明。xUnit 有一条
        // 无条件扫政策钉死例（关掉 toggle 的 off radius=999 仍拒），防后人偷加活配置门。
        // ============================================================================================

        /// <summary>
        /// 枚举定义里全部载荷存储位（治理判断/钳制的**唯一**容器清单）。
        /// <paramref name="def"/> 为 null ⇒ 空序列（不抛）。
        /// </summary>
        public static IEnumerable<SkillGovernancePayloadSite> EnumerateAllPayloads(SkillDefV3 def)
        {
            if (def == null) yield break;
            SkillGovernancePayloadSite site;

            // ① 主载荷（首中序最前：主载荷的码与文案必须与历史逐字一致）
            if (def.Payloads != null)
            {
                for (int i = 0; i < def.Payloads.Count; i++)
                {
                    if (!TryPayloadSite(SkillPayloadContainer.Main, "payloads[" + Index(i) + "]", def.Payloads[i], out site)) continue;
                    yield return site;
                }
            }

            // ② 赋能窗口载荷
            if (def.Empower != null
                && TryPayloadSite(SkillPayloadContainer.EmpowerAttack, "empower.attack_payload", def.Empower.AttackPayload, out site))
            {
                yield return site;
            }

            // ④ 关闭态载荷
            if (def.Toggle != null && def.Toggle.OffPayloads != null)
            {
                for (int i = 0; i < def.Toggle.OffPayloads.Count; i++)
                {
                    if (!TryPayloadSite(SkillPayloadContainer.ToggleOff,
                        "toggle.off_payloads[" + Index(i) + "]", def.Toggle.OffPayloads[i], out site)) continue;
                    yield return site;
                }
            }

            // ⑤ 真身变体载荷
            if (def.TrueBodyVariant != null && def.TrueBodyVariant.Payloads != null)
            {
                for (int i = 0; i < def.TrueBodyVariant.Payloads.Count; i++)
                {
                    if (!TryPayloadSite(SkillPayloadContainer.TrueBodyVariant,
                        "true_body_variant.payloads[" + Index(i) + "]", def.TrueBodyVariant.Payloads[i], out site)) continue;
                    yield return site;
                }
            }

            // ⑥⑦ 真身变体两档字典（纯字典位：与主字典同键同表判）
            if (def.TrueBodyVariant != null)
            {
                if (TryDictSite(SkillPayloadContainer.TrueBodyTargetParams,
                    "true_body_variant.target_params", def.TrueBodyVariant.TargetParams, out site)) yield return site;
                if (TryDictSite(SkillPayloadContainer.TrueBodyDeliveryParams,
                    "true_body_variant.delivery_params", def.TrueBodyVariant.DeliveryParams, out site)) yield return site;
            }

        }

        /// <summary>
        /// **主载荷**（<c>def.payloads[]</c>）是否含召唤块——段覆盖 <c>count</c> 例外的唯一判据（单源：写门与面板共用）。
        /// <para>为什么只对段覆盖设例外：段参数按键级合进「所有消费该键的块”（<see cref="SkillSegmentPlanRules.MergePayloads"/>），
        /// 主载荷里没有召唤块时 <c>count</c> 对召唤毫无意义（lint 已按未知键报红，治理再拒 = 同错双报）。
        /// radius 则是全 kind 消费键，段覆盖里无条件判。</para>
        /// </summary>
        public static bool MainPayloadsContainSummon(SkillDefV3 def)
        {
            foreach (SkillGovernancePayloadSite site in EnumerateAllPayloads(def))
            {
                if (site.IsMain && site.Kind == SkillPayloadKind.Summon) return true;
            }
            return false;
        }

        /// <summary>载荷位构造（null 载荷 = 空位 ⇒ false；反射完备性锁靠这个「不丢位」口径）。</summary>
        private static bool TryPayloadSite(SkillPayloadContainer container, string path, SkillDefPayloadV3 payload,
            out SkillGovernancePayloadSite site)
        {
            site = default(SkillGovernancePayloadSite);
            if (payload == null) return false;
            site = new SkillGovernancePayloadSite(container, path, payload.Kind, payload.Params, payload);
            return true;
        }

        /// <summary>纯字典位构造（null / 空字典 ⇒ false = 该位未覆盖，不参与判定）。</summary>
        private static bool TryDictSite(SkillPayloadContainer container, string path, Dictionary<string, string> parameters,
            out SkillGovernancePayloadSite site)
        {
            site = default(SkillGovernancePayloadSite);
            if (parameters == null || parameters.Count == 0) return false;
            site = new SkillGovernancePayloadSite(container, path, null, parameters, null);
            return true;
        }

        private static string Index(int i)
        {
            return i.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>容器的人话前缀（主载荷 = 空串：主载荷文案逐字不变，禁加前缀）。</summary>
        private static string ContainerPrefixZh(SkillPayloadContainer container)
        {
            switch (container)
            {
                case SkillPayloadContainer.EmpowerAttack: return "赋能载荷";
                case SkillPayloadContainer.EmptyCastFallback: return "空放载荷";
                case SkillPayloadContainer.ToggleOff: return "关闭载荷";
                case SkillPayloadContainer.TrueBodyVariant: return "真身载荷";
                case SkillPayloadContainer.TrueBodyTargetParams: return "真身选目标参数";
                case SkillPayloadContainer.TrueBodyDeliveryParams: return "真身投送参数";
                case SkillPayloadContainer.SegmentOverride: return "段覆盖参数";
                default: return "";
            }
        }

        /// <summary>拒收理由（主载荷逐字照旧；其余 = 容器前缀 + 站点路径 + 事实）。</summary>
        private static string ReasonOf(SkillGovernancePayloadSite site, string mainReason, string siteReason)
        {
            if (site.IsMain) return mainReason;   // 主载荷文案逐字不变（xUnit 锁）
            string prefix = ContainerPrefixZh(site.Container);
            // 单槽容器（赋能/空放/真身两档字典）路径与容器一一对应 ⇒ 不重复；
            // 数组容器（关闭载荷/真身载荷/段覆盖）必须带路径，否则写门只报「段覆盖参数…」，作者不知道是哪一段。
            return IsIndexedContainer(site.Container)
                ? prefix + "「" + site.Path + "」" + siteReason
                : prefix + siteReason;
        }

        /// <summary>数组型容器（同一容器可有多条载荷/多个段覆盖）。</summary>
        private static bool IsIndexedContainer(SkillPayloadContainer container)
        {
            switch (container)
            {
                case SkillPayloadContainer.ToggleOff:
                case SkillPayloadContainer.TrueBodyVariant:
                case SkillPayloadContainer.SegmentOverride:
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>钳制 label：主载荷保持既有字符串（有测试断言），其余带确定性路径。</summary>
        private static string ClampLabelOf(SkillGovernancePayloadSite site, string mainLabel, string key)
        {
            return site.IsMain ? mainLabel : site.Path + "." + key;
        }


        /// <summary>Limits 判定（与 ClampInPlace 同表逐项；任一超限 → 拒并填三段红字）。</summary>
        private static bool CheckLimits(SkillDefV3 def, SkillGovernanceLimitValues v, SkillGovernanceVerdict verdict, bool requireCustomSkillIdShape)
        {
            if (def.DmgScale > v.MaxDmgScale)
            {
                Reject(verdict, SkillGovernanceRejectCode.DmgScale, "伤害倍率超治理上限",
                    Fmt(def.DmgScale), Fmt(v.MaxDmgScale), "建议不超过 " + Fmt(v.MaxDmgScale));
                return false;
            }

            // radius 四处同表（防「改别处绕过」）：target.radius / delivery.radius / delivery.splash_radius / payload.radius
            if (MapFloatExceeds(def.TargetParams, RadiusKey, v.MaxRadiusMeters))
            {
                Reject(verdict, SkillGovernanceRejectCode.Radius, "范围半径超治理上限",
                    Fmt(ReadFloat(def.TargetParams, RadiusKey)), Fmt(v.MaxRadiusMeters) + " 米", "建议不超过 " + Fmt(v.MaxRadiusMeters) + " 米");
                return false;
            }
            if (MapFloatExceeds(def.DeliveryParams, RadiusKey, v.MaxRadiusMeters))
            {
                Reject(verdict, SkillGovernanceRejectCode.Radius, "投送半径超治理上限",
                    Fmt(ReadFloat(def.DeliveryParams, RadiusKey)), Fmt(v.MaxRadiusMeters) + " 米", "建议不超过 " + Fmt(v.MaxRadiusMeters) + " 米");
                return false;
            }
            if (MapFloatExceeds(def.DeliveryParams, SplashRadiusKey, v.MaxRadiusMeters))
            {
                Reject(verdict, SkillGovernanceRejectCode.Radius, "溅射半径超治理上限",
                    Fmt(ReadFloat(def.DeliveryParams, SplashRadiusKey)), Fmt(v.MaxRadiusMeters) + " 米", "建议不超过 " + Fmt(v.MaxRadiusMeters) + " 米");
                return false;
            }
            // 2026-12-08 容器扩扫（spec-forge-reskin-payloadgate）：radius 是**全 kind 消费键**，
            // 所以枚举器里的每个载荷位/字典位都判（主载荷位文案逐字照旧，其余加容器前缀）。
            // 枚举序 = Main 先、embedded 后 ⇒ 主载荷首中序与历史一致。
            foreach (SkillGovernancePayloadSite site in EnumerateAllPayloads(def))
            {
                if (!MapFloatExceeds(site.Params, RadiusKey, v.MaxRadiusMeters)) continue;
                Reject(verdict, SkillGovernanceRejectCode.Radius,
                    ReasonOf(site, "效果块半径超治理上限", "半径超治理上限"),
                    Fmt(ReadFloat(site.Params, RadiusKey)), Fmt(v.MaxRadiusMeters) + " 米",
                    "建议不超过 " + Fmt(v.MaxRadiusMeters) + " 米");
                return false;
            }
            // 真身变体投送字典 splash_radius：与主字典 delivery.splash_radius 同键同表。
            // 为什么不并进上面 radius 趟：主字典那条 splash 判定是历史上写在枚举器**外**的独立一段，把 splash 塞进
            // radius 趟会改主载荷/主字典的首中序（既有断言逐字锁死）。成对补在枚举器之后 ⇒ 既有判定
            // （主载荷 → 主字典 → 枚举器各容器）逐字不动，新判只可能改变「过去被放行」的真身溅射半径。
            foreach (SkillGovernancePayloadSite site in EnumerateAllPayloads(def))
            {
                if (site.Container != SkillPayloadContainer.TrueBodyDeliveryParams) continue;
                if (!MapFloatExceeds(site.Params, SplashRadiusKey, v.MaxRadiusMeters)) continue;
                Reject(verdict, SkillGovernanceRejectCode.Radius,
                    ReasonOf(site, "溅射半径超治理上限", "溅射半径超治理上限"),
                    Fmt(ReadFloat(site.Params, SplashRadiusKey)), Fmt(v.MaxRadiusMeters) + " 米",
                    "建议不超过 " + Fmt(v.MaxRadiusMeters) + " 米");
                return false;
            }

            // 退役批 R3a：target_params.max_targets 机制已删（不使用 pile），治理钳制/拒绝分支一并退役。

            // 召唤单技 count（尘拍板 2026-12-09 拆闸：工坊写门 5；每玩家合计 6 是运行期预算门，不在这里判）
            // 段覆盖 count 例外：仅主载荷含召唤块时判（与 MergePayloads 消费表同源，理由见 MainPayloadsContainSummon）。
            bool mainHasSummon = MainPayloadsContainSummon(def);
            foreach (SkillGovernancePayloadSite site in EnumerateAllPayloads(def))
            {
                if (site.Container == SkillPayloadContainer.SegmentOverride)
                {
                    if (!mainHasSummon) continue;
                }
                else if (site.Kind != SkillPayloadKind.Summon) continue;
                int count;
                if (!TryParseInt(site.Params, CountKey, out count)) continue;
                if (count <= 0 || count <= v.MaxSummonsPerSkillCast) continue;
                Reject(verdict, SkillGovernanceRejectCode.SummonCount,
                    ReasonOf(site, "单次召唤数量超治理上限", "召唤数量超治理上限"),
                    count.ToString(CultureInfo.InvariantCulture), v.MaxSummonsPerSkillCast.ToString(CultureInfo.InvariantCulture),
                    "建议不超过 " + v.MaxSummonsPerSkillCast.ToString(CultureInfo.InvariantCulture));
                return false;
            }

            // 投射物数量（复用 OrbitVolleyRules.MaxVolleyCount 同源值，xUnit 源码锁）
            int projCount;
            if (TryParseInt(def.DeliveryParams, CountKey, out projCount) && projCount > 0 && projCount > v.MaxProjectilesPerCast)
            {
                Reject(verdict, SkillGovernanceRejectCode.ProjectileCount, "投射物数量超治理上限",
                    projCount.ToString(CultureInfo.InvariantCulture), v.MaxProjectilesPerCast.ToString(CultureInfo.InvariantCulture),
                    "建议不超过 " + v.MaxProjectilesPerCast.ToString(CultureInfo.InvariantCulture));
                return false;
            }
            // 真身变体 delivery_params.count：与主字典同键同表（码复用 ProjectileCount）
            foreach (SkillGovernancePayloadSite site in EnumerateAllPayloads(def))
            {
                if (site.Container != SkillPayloadContainer.TrueBodyDeliveryParams) continue;
                int variantCount;
                if (!TryParseInt(site.Params, CountKey, out variantCount)) continue;
                if (variantCount <= 0 || variantCount <= v.MaxProjectilesPerCast) continue;
                Reject(verdict, SkillGovernanceRejectCode.ProjectileCount,
                    ReasonOf(site, "投射物数量超治理上限", "投射物数量超治理上限"),
                    variantCount.ToString(CultureInfo.InvariantCulture), v.MaxProjectilesPerCast.ToString(CultureInfo.InvariantCulture),
                    "建议不超过 " + v.MaxProjectilesPerCast.ToString(CultureInfo.InvariantCulture));
                return false;
            }

            // 传送距离（含 teleport_targets 块时钳友军上限 40m；敌军 15m 是运行期服务器门，定义侧只钳大上限）
            // 真身变体 delivery_params.distance 走同一道「有传送块」门（HasTeleportBlock 已枚举器化：任一容器含传送块即算）。
            if (HasTeleportBlock(def))
            {
                float dist;
                if (TryParseFloat(def.DeliveryParams, DistanceKey, out dist) && dist > v.FriendlyTeleportMaxMeters)
                {
                    Reject(verdict, SkillGovernanceRejectCode.TeleportDistance, "传送距离超治理上限",
                        Fmt(dist) + " 米", Fmt(v.FriendlyTeleportMaxMeters) + " 米", "建议不超过 " + Fmt(v.FriendlyTeleportMaxMeters) + " 米");
                    return false;
                }
                foreach (SkillGovernancePayloadSite site in EnumerateAllPayloads(def))
                {
                    if (site.Container != SkillPayloadContainer.TrueBodyDeliveryParams) continue;
                    float variantDist;
                    if (!TryParseFloat(site.Params, DistanceKey, out variantDist)) continue;
                    if (variantDist <= v.FriendlyTeleportMaxMeters) continue;
                    Reject(verdict, SkillGovernanceRejectCode.TeleportDistance,
                        ReasonOf(site, "传送距离超治理上限", "传送距离超治理上限"),
                        Fmt(variantDist) + " 米", Fmt(v.FriendlyTeleportMaxMeters) + " 米",
                        "建议不超过 " + Fmt(v.FriendlyTeleportMaxMeters) + " 米");
                    return false;
                }
            }

            // 白名单（07/09 策展表同源；乱写造型名 = 拒，防「看起来能放」的半配置进世界）。
            // 判定单源 TryParseSymbolicDeliveryValue：语法层/编译/编辑器/lint 四方同一条路径（空值=未设放行）。
            string prefab;
            if (def.DeliveryParams != null && def.DeliveryParams.TryGetValue(PrefabKey, out prefab)
                && !string.IsNullOrEmpty(prefab))
            {
                string whitelistError;
                string whitelistHint;
                if (!SkillParamRules.TryParseSymbolicDeliveryValue(PrefabKey, prefab, out whitelistError, out whitelistHint))
                {
                    Reject(verdict, SkillGovernanceRejectCode.Whitelist, "弹道造型不在白名单", prefab, "原版弹道造型表",
                        string.IsNullOrEmpty(whitelistHint) ? "换一个原版造型名" : whitelistHint);
                    return false;
                }
            }
            string weaponPrefab;
            if (def.DeliveryParams != null && def.DeliveryParams.TryGetValue(WeaponPrefabKey, out weaponPrefab)
                && !string.IsNullOrEmpty(weaponPrefab))
            {
                string whitelistError;
                string whitelistHint;
                if (!SkillParamRules.TryParseSymbolicDeliveryValue(WeaponPrefabKey, weaponPrefab, out whitelistError, out whitelistHint))
                {
                    Reject(verdict, SkillGovernanceRejectCode.Whitelist, "武器造型不在白名单", weaponPrefab, "原版武器造型表",
                        string.IsNullOrEmpty(whitelistHint) ? "换一个原版武器造型名" : whitelistHint);
                    return false;
                }
            }

            // 2026-12-09 片 3a（Q8 拍板）：削韧/击退倍率。两个键只被 Damage kind 消费（per-kind 放行表），
            // 与语法层 <see cref="SkillParamRules.MaxStaggerMul"/><see cref="SkillParamRules.MaxKnockbackMul"/> 同一张尺（同源引用，禁造第二个数）。
            // 放在白名单之后：既有判定的首中序逐字不动（本判只可能改变「过去被放行」的定义）。
            foreach (SkillGovernancePayloadSite site in EnumerateAllPayloads(def))
            {
                if (site.Kind != SkillPayloadKind.Damage) continue;
                float staggerMul;
                if (TryParseFloat(site.Params, StaggerKey, out staggerMul) && staggerMul > v.MaxStaggerMul)
                {
                    Reject(verdict, SkillGovernanceRejectCode.Stagger,
                        ReasonOf(site, "削韧倍率超治理上限", "削韧倍率超治理上限"),
                        Fmt(staggerMul), Fmt(v.MaxStaggerMul) + " 倍", "建议不超过 " + Fmt(v.MaxStaggerMul) + " 倍");
                    return false;
                }
                float knockbackMul;
                if (TryParseFloat(site.Params, KnockbackKey, out knockbackMul) && knockbackMul > v.MaxKnockbackMul)
                {
                    // 文案按米（wire 是倍率）：换算系数同源 <see cref="SkillParamRules.KnockbackMetersPerMul"/>（禁写 10f/100f）。
                    Reject(verdict, SkillGovernanceRejectCode.Knockback,
                        ReasonOf(site, "击退距离超治理上限", "击退距离超治理上限"),
                        Fmt(knockbackMul * SkillParamRules.KnockbackMetersPerMul) + " 米",
                        Fmt(v.MaxKnockbackMul * SkillParamRules.KnockbackMetersPerMul) + " 米",
                        "建议不超过 " + Fmt(v.MaxKnockbackMul * SkillParamRules.KnockbackMetersPerMul) + " 米");
                    return false;
                }
            }

            // 2026-12-10 积分片 b（I4/C3 尘拍板）：处决线 hp_threshold 治理帽——群体 0.1 / 单体 0.3 / 免费档 0。
            // 🔴 红线：SkillFinisherRules 算术与 DefaultHpThreshold 一字不动；本判只影响**写门方言**
            //   （requireCustomSkillIdShape = 工坊保存 / 分享码导入 / 用户库加载）。内置入池 / 打包方言（false）
            //   **绝不拒载**——它们的超帽行由 lint 黄字诊断兜底（YFinisherThresholdGroupCap）。
            //   分类单源 = SkillFinisherGovernanceRules.Classify（H10 闭集，与实时红字/引擎计价帽共用）。
            //   放在全表最后：既有判定的首中序逐字不动（本判只可能改变「过去被放行」的自定义定义）。
            // F12（D27 item11）：判据改看 Enabled && Execute——关掉即死（或其旧残留 Enabled=true/Execute=false）
            // 不再红拒（只对真正激活的即死窗口判处决线治理帽）。
            if (requireCustomSkillIdShape && def.FinisherWindow != null && def.FinisherWindow.Enabled && def.FinisherWindow.Execute)
            {
                float threshold = def.FinisherWindow.HpThreshold;
                float cap;
                if (SkillFinisherGovernanceRules.Exceeds(def, threshold, v, out cap))
                {
                    SkillFinisherAoEClass kind = SkillFinisherGovernanceRules.Classify(def);
                    string kindName = SkillFinisherGovernanceRules.ClassName(kind);
                    Reject(verdict, SkillGovernanceRejectCode.FinisherThreshold,
                        "处决线超" + kindName + "治理上限",
                        Fmt(threshold) + "（" + Fmt(threshold * 100f) + "%）",
                        Fmt(cap) + "（" + Fmt(cap * 100f) + "%）",
                        "建议不超过 " + Fmt(cap) + "（" + Fmt(cap * 100f) + "%，" + kindName + "档）");
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// 是否含 <see cref="SkillPayloadKind.TeleportTargets"/> 载荷——**任一容器位**（主载荷 / 赋能 / 空放 / 关闭 / 真身变体）
        /// 含传送块即算。写门只在此时判 <c>delivery_params.distance</c>（dash/位移形态的 distance 是位移距离，不归传送上限管）；
        /// 面板实时校验与 <see cref="SkillForgeLimitRules.HasTeleportTargetsPayload"/> 共用本函数（同一条门，禁第二份）。
        /// </summary>
        public static bool HasTeleportBlock(SkillDefV3 def)
        {
            foreach (SkillGovernancePayloadSite site in EnumerateAllPayloads(def))
            {
                if (site.Kind == SkillPayloadKind.TeleportTargets) return true;
            }
            return false;
        }

        private static void Reject(SkillGovernanceVerdict verdict, SkillGovernanceRejectCode code,
            string reason, string actual, string limit, string suggestion)
        {
            verdict.Accepted = false;
            verdict.Code = code;
            verdict.ReasonZh = reason;
            verdict.ActualValue = actual ?? "";
            verdict.LimitValue = limit ?? "";
            verdict.Suggestion = suggestion ?? "";
        }

        private static SkillGovernanceRejectCode MapStructural(SkillRegistryWriteStatus status)
        {
            switch (status)
            {
                case SkillRegistryWriteStatus.RejectedEmptyId: return SkillGovernanceRejectCode.EmptyId;
                case SkillRegistryWriteStatus.RejectedIdTooLong: return SkillGovernanceRejectCode.IdTooLong;
                case SkillRegistryWriteStatus.RejectedTooLarge: return SkillGovernanceRejectCode.TooLarge;
                case SkillRegistryWriteStatus.RejectedTooMany: return SkillGovernanceRejectCode.TooMany;
                default: return SkillGovernanceRejectCode.Invalid;
            }
        }

        private static string DescribeStructural(SkillRegistryWriteStatus status)
        {
            switch (status)
            {
                case SkillRegistryWriteStatus.RejectedEmptyId: return "skill_id 为空";
                case SkillRegistryWriteStatus.RejectedIdTooLong: return "skill_id 超长（上限 " + SkillRegistryLimits.MaxSkillIdLength + " 字符）";
                case SkillRegistryWriteStatus.RejectedTooLarge: return "定义超过 " + (SkillRegistryLimits.MaxDefinitionBytes / 1024) + "KB 上限";
                case SkillRegistryWriteStatus.RejectedTooMany: return "服务器定义总数已达 " + SkillRegistryLimits.MaxDefinitions + " 上限";
                default: return "定义非法";
            }
        }

        /// <summary>拒收红字三段人话（写门/面板/命令共用单源）：`理由：实测 X，上限 Y（建议 Z）`。</summary>
        public static string ComposeRejectMessage(SkillGovernanceVerdict verdict)
        {
            if (verdict == null) return "判定失败";
            string body = verdict.ReasonZh ?? "被治理闸拒绝";
            if (!string.IsNullOrEmpty(verdict.ActualValue) || !string.IsNullOrEmpty(verdict.LimitValue))
            {
                body += "：实测 " + (string.IsNullOrEmpty(verdict.ActualValue) ? "?" : verdict.ActualValue)
                    + "，上限 " + (string.IsNullOrEmpty(verdict.LimitValue) ? "?" : verdict.LimitValue);
            }
            if (!string.IsNullOrEmpty(verdict.Suggestion)) body += "（" + verdict.Suggestion + "）";
            return body;
        }

        private static string DescribeClamp(string label, float from, float to)
        {
            return label + " " + Fmt(from) + " → " + Fmt(to);
        }

        private static string DescribeClamp(string label, int from, int to)
        {
            return label + " " + from.ToString(CultureInfo.InvariantCulture) + " → " + to.ToString(CultureInfo.InvariantCulture);
        }

        // ---- 参数字典解析（InvariantCulture；解析失败 = 未声明，不误拒） ----

        private static bool TryParseFloat(Dictionary<string, string> map, string key, out float value)
        {
            value = 0f;
            if (map == null) return false;
            string raw;
            if (!map.TryGetValue(key, out raw) || string.IsNullOrEmpty(raw)) return false;
            return TryParseFloat(raw, out value);
        }

        private static bool TryParseFloat(string raw, out float value)
        {
            return float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out value)
                && !float.IsNaN(value) && !float.IsInfinity(value);
        }

        private static bool TryParseInt(Dictionary<string, string> map, string key, out int value)
        {
            value = 0;
            if (map == null) return false;
            string raw;
            if (!map.TryGetValue(key, out raw) || string.IsNullOrEmpty(raw)) return false;
            return TryParseInt(raw, out value);
        }

        private static bool TryParseInt(string raw, out int value)
        {
            return int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
        }

        private static bool MapFloatExceeds(Dictionary<string, string> map, string key, float cap)
        {
            float value;
            return TryParseFloat(map, key, out value) && value > cap;
        }

        private static float ReadFloat(Dictionary<string, string> map, string key)
        {
            float value;
            return TryParseFloat(map, key, out value) ? value : 0f;
        }

        private static string Fmt(float v)
        {
            return v.ToString("0.###", CultureInfo.InvariantCulture);
        }
    }
}
