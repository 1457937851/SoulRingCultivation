using System;
using BepInEx.Configuration;

namespace DouluoDalu
{
    // ============================================================================================
    // M8-14 治理配置（cfg 键宿主）：参数钳制/性能预算/传送分档/同意/友伤的全部 cfg 键集中在这里，
    // 由 DouluoPlugin.Awake 调 <see cref="Bind"/> 一行接入（不散落到主插件文件，防与他窗 WIP 冲突）。
    //
    // 零新协议、不 bump（尘拍板 2026-11-30）：
    //   · 加新 BindLocal/BindRule 键不改旧键身份、握手不查 cfg（HandshakeValidator 只比
    //     ModVersion + 4 CSV 指纹 + 定义聚合哈希）⇒ 严格不越界；1.0 分发时统一 bump。
    //   · BindRule 新键会让 com.douluoDalu.cfg 多几行（Jotunn 同步多一段），旧端读旧文件不受影响。
    //
    // cfg 无热重载：消费点施放/写入瞬间现读 Value（与「真身两键」同口径，F1 改完下次施放即生效）。
    // 越界值一律经 SkillGovernanceLimitValues.Sanitize 收敛回默认（手改 cfg 不会把治理上限改废）。
    // ============================================================================================

    public static class SkillGovernanceConfig
    {
        // ---- 参数钳制（BindRule：房主规则锁，联机全端同值） ----
        public static ConfigEntry<float> CfgMaxDmgScale;
        public static ConfigEntry<float> CfgMaxRadiusMeters;
        public static ConfigEntry<int> CfgMaxTargets;
        public static ConfigEntry<int> CfgMaxSummonsPerCast;
        public static ConfigEntry<int> CfgMaxSummonsPerPlayer;
        public static ConfigEntry<int> CfgMaxProjectiles;
        public static ConfigEntry<float> CfgMaxChannelSeconds;
        public static ConfigEntry<int> CfgMaxPendingDots;

        // ---- 传送钳制（尘拍板：敌军 15m/3，友军 40m/8；BindRule） ----
        public static ConfigEntry<float> CfgEnemyTeleportMeters;
        public static ConfigEntry<int> CfgEnemyTeleportCount;
        public static ConfigEntry<float> CfgFriendlyTeleportMeters;
        public static ConfigEntry<int> CfgFriendlyTeleportCount;
        public static ConfigEntry<int> CfgTeleportRequestsPerWindow;

        // ---- 性能预算（BindRule） ----
        public static ConfigEntry<float> CfgBudgetThreshold;
        public static ConfigEntry<int> CfgMaxEntityTotal;
        public static ConfigEntry<float> CfgVfxThrottleSeconds;

        // ---- 面板门禁（BindRule：默认仅房主/管理员） ----
        public static ConfigEntry<bool> CfgGovernanceAdminOnly;

        // ---- 处决线治理帽（数值配置批 a2 · spec §20 E2/E9；BindRule 房主锁全端同值） ----
        // 缺省一律引用 Core 单源（单体 = SkillFinisherRules.DefaultHpThreshold，群体 = GroupHpThresholdCap），
        // 禁在 Bind 处再写一份 0.3f/0.1f。0 合法 = 禁用该档处决线（Sanitize 走 SanCap 特例）。
        public static ConfigEntry<float> CfgMaxFinisherHpThresholdSingle;
        public static ConfigEntry<float> CfgMaxFinisherHpThresholdGroup;

        // ---- 全局主倍率（数值配置批 a2 · spec §20 E4/E13；BindRule 房主锁全端同值） ----
        // 乘**所有技能伤害**（含 Boss 怪物技）；≤0/NaN/±Inf 由 Sanitize 回落 1.0。引擎不计积分（只付设计强度）。
        public static ConfigEntry<float> CfgGlobalSkillDamageMultiplier;

        // ---- 积分额度四键（数值配置批 a2 · spec §20 E10；BindRule 房主锁全端同值） ----
        // 键名 = Core 常量（SkillIntegralQuotaValues.Key*，与 SkillIntegralPresets.Writes 摊平表逐字一致）；
        // 读侧只有一条路：<see cref="QuotaValues"/> → SkillForgeIntegralRules.QuotaResolver 注入点 → Effective* 收敛。
        private static readonly System.Collections.Generic.Dictionary<string, ConfigEntry<float>> s_quotaEntries =
            new System.Collections.Generic.Dictionary<string, ConfigEntry<float>>(StringComparer.Ordinal);

        // ---- 积分计价分母（BindRule：房主锁全端同值；M2）----
        // 键集 = ForgeStatVocabulary 里带分母的条目（Percent/Flat/OneShot），每 wire 一条；
        // 读侧只有一条路：<see cref="StatDenominator"/> → SkillForgeIntegralRules 注入点 → Sanitize 回落 Core 缺省。
        private static readonly System.Collections.Generic.Dictionary<string, ConfigEntry<float>> s_statDenominators =
            new System.Collections.Generic.Dictionary<string, ConfigEntry<float>>(StringComparer.Ordinal);

        // ---- 被动费率（被动平衡批 3b；BindRule：房主锁全端同值）----
        // 键集 = PassiveEffectRates.All 的行（键名 = 行 Wire），+ 一个 α 键；
        // 读侧只有一条路：<see cref="PassiveRateOverride"/> / <see cref="PassiveRateAlpha"/> → PassiveEffectRates 注入点
        // → Core 脏值回落表值。**禁在本层再列一遍费率**（那就是第二套表）。
        private static readonly System.Collections.Generic.Dictionary<string, ConfigEntry<float>> s_passiveRates =
            new System.Collections.Generic.Dictionary<string, ConfigEntry<float>>(StringComparer.Ordinal);
        private static ConfigEntry<float> s_passiveRateAlpha;

        // ---- 服主审查（forge-audit §4.9：原「允许玩家创造」改名 + 语义翻转；默认 true = 审查开启。
        //      true = 普通玩家投稿进待审队列、服主审核后才入池；false = 普通玩家投稿直入池（不审查）。
        //      值取反 presence-based 迁移在 DouluoDalu.MigrateHostReviewFlag（后续小单接线）） ----
        public static ConfigEntry<bool> CfgHostReview;

        // ---- 成长预算（【已弃用 2026-12-10】v3.2 第 3 步：额度 = 基础 + Σ 魂环年份档分；
        //      积分制取代后不再参与施放判据，两键仅保留身份，1.0 前不删不 bump） ----
        public static ConfigEntry<float> CfgBudgetBase;
        public static ConfigEntry<bool> CfgBudgetGateEnabled;

        // ---- 联机行为（同意 = BindLocal 每人自选；友伤 = BindRule 服务器） ----
        public static ConfigEntry<string> CfgTeleportConsent;
        public static ConfigEntry<bool> CfgSkillFriendlyFire;

        // ---- 范围可视化（伤害范围可视化波次 G2：纯本地视觉，各人自选；不改结算/选敌/联机）----
        // 绑定位置在宿主 src/DouluoDalu.cs 的 BindConfigEntries（BindLocal，与 G8 光环同节同口径）：
        // ① 纯本地视觉属 BindLocal 家族；② BindLocal 在 PruneOrphanedConfigEntries 之前完成绑定，
        // 不踩「先清后绑」灭值债；③ 进 ConfigLocalizationRules 映射与配置说明计数行。
        // 本类的职责只剩「字段 + 带 Core 缺省回落的读取器」，在本类 Bind() 里**不得**再绑一份。
        public static ConfigEntry<float> CfgRangeLingerSeconds;
        public static ConfigEntry<int> CfgRangeLingerMaxConcurrent;
        public static ConfigEntry<bool> CfgZoneBoundaryVisible;
        public static ConfigEntry<bool> CfgZoneCircleParticles;

        /// <summary>同意档位取值（两档零换包，D9 拍板兑现 2/3：默认接受 + 每人可设拒绝）。</summary>
        public const string ConsentAccept = "接受";
        public const string ConsentRefuse = "拒绝";

        private static bool s_bound;

        public static void Bind(DouluoPlugin plugin)
        {
            if (plugin == null || s_bound) return;
            s_bound = true;

            CfgMaxDmgScale = plugin.Config.Bind("治理-参数钳制", "伤害倍率上限", 10f,
                new ConfigDescription("自定义定义 dmg_scale 硬上限（写门红拒 + 载入净化钳制；基线极值 3.6，默认 10 有 2.8 倍余量）", null, new ConfigurationManagerAttributes { IsAdminOnly = true }));
            CfgMaxRadiusMeters = plugin.Config.Bind("治理-参数钳制", "范围半径上限", 30f,
                new ConfigDescription("自定义定义半径硬上限·米（同管 target.radius / delivery.radius / splash_radius / payload.radius 四处；基线极值 16，默认 30）", null, new ConfigurationManagerAttributes { IsAdminOnly = true }));
            CfgMaxTargets = plugin.Config.Bind("治理-参数钳制", "目标数上限", 24,
                new ConfigDescription("自定义定义 max_targets 硬上限（缺省 0=不限不碰基线；基线零使用，默认 24 ≈ 旧结构硬顶 16 的 1.5 倍）", null, new ConfigurationManagerAttributes { IsAdminOnly = true }));
            CfgMaxSummonsPerCast = plugin.Config.Bind("治理-参数钳制", "召唤单次上限", 5,
                new ConfigDescription("单次施放召唤数量硬上限（2026-12-09 拆闸：工坊写门 = 5，与同屏上限 3~5 口径对齐；Boss 自有审计不读本值）", null, new ConfigurationManagerAttributes { IsAdminOnly = true }));
            CfgMaxSummonsPerPlayer = plugin.Config.Bind("治理-参数钳制", "召唤合计上限", 8,
                new ConfigDescription("每玩家同时存在的召唤实体合计上限（施放前预算门拒绝；8 允许「5+3」或「4+4」）", null, new ConfigurationManagerAttributes { IsAdminOnly = true }));
            CfgMaxProjectiles = plugin.Config.Bind("治理-参数钳制", "投射物上限", 12,
                new ConfigDescription("单次施放投射物数量硬上限（与齐射既有上限 OrbitVolleyRules.MaxVolleyCount 同一常量）", null, new ConfigurationManagerAttributes { IsAdminOnly = true }));
            CfgMaxChannelSeconds = plugin.Config.Bind("治理-参数钳制", "引导时长上限秒", 1800f,
                new ConfigDescription("引导投送单次引导时长硬上限（1800 秒 = 30 分钟；超限在施放时钳制 + 审计）", null, new ConfigurationManagerAttributes { IsAdminOnly = true }));
            CfgMaxPendingDots = plugin.Config.Bind("治理-参数钳制", "待起跳DoT上限", 3,
                new ConfigDescription("同一目标同一来源的待起跳持续伤害条目上限（默认 3 = 既有行为，改大放行更多层叠）", null, new ConfigurationManagerAttributes { IsAdminOnly = true }));

            CfgEnemyTeleportMeters = plugin.Config.Bind("治理-传送钳制", "敌军距离米", 15f,
                new ConfigDescription("敌军传送距离上限·米（传送敌军 = 操纵对手位置；超过 15 米已接近「把怪扔进你家」）", null, new ConfigurationManagerAttributes { IsAdminOnly = true }));
            CfgEnemyTeleportCount = plugin.Config.Bind("治理-传送钳制", "敌军数量", 3,
                new ConfigDescription("单次施放可传送的敌军数量上限（超限的目标被跳过）", null, new ConfigurationManagerAttributes { IsAdminOnly = true }));
            CfgFriendlyTeleportMeters = plugin.Config.Bind("治理-传送钳制", "友军距离米", 40f,
                new ConfigDescription("友军传送距离上限·米（沿用既有 40m 上限，不收紧）", null, new ConfigurationManagerAttributes { IsAdminOnly = true }));
            CfgFriendlyTeleportCount = plugin.Config.Bind("治理-传送钳制", "友军数量", 8,
                new ConfigDescription("单次施放可传送的友军数量上限（旧结构硬顶 16 保留为最终防线）", null, new ConfigurationManagerAttributes { IsAdminOnly = true }));
            CfgTeleportRequestsPerWindow = plugin.Config.Bind("治理-传送钳制", "请求速率每10秒", 8,
                new ConfigDescription("每玩家每 10 秒最多发起的他人传送请求次数（超限回一句「传送请求过于频繁，请稍后再试」）", null, new ConfigurationManagerAttributes { IsAdminOnly = true }));

            // S20/A14（2026-12-17 尘拍板）：预算阈值（已弃用死键）+ VFX节流秒（本机特效节流）⇒ 本地不同步（IsAdminOnly=false）。
            CfgBudgetThreshold = plugin.Config.Bind("治理-性能预算", "预算阈值", 30f,
                new ConfigDescription("【已弃用 2026-12-10】G28 派生预算阈值已退役（积分制警告线恒 0，剩余积分 < 0 红字，保存/投稿/导入拦截）。键保留只为 cfg 身份不破（1.0 前不删不换名），当前不再参与任何判据", null, new ConfigurationManagerAttributes { IsAdminOnly = false }));
            CfgMaxEntityTotal = plugin.Config.Bind("治理-性能预算", "每玩家实体合计", 24,
                new ConfigDescription("每玩家同时存在的实体合计预算（域/陷阱/召唤/投射物四类合计；超预算拒绝施放；默认 24）", null, new ConfigurationManagerAttributes { IsAdminOnly = true }));
            CfgVfxThrottleSeconds = plugin.Config.Bind("治理-性能预算", "VFX节流秒", 0.25f,
                new ConfigDescription("同一特效键两次生成的最小间隔·秒（0 = 不节流；0.25 与状态位发包去抖同量级）", null, new ConfigurationManagerAttributes { IsAdminOnly = false }));

            CfgGovernanceAdminOnly = plugin.Config.Bind("治理-治理面板", "仅管理员", true,
                new ConfigDescription("治理面板是否仅房主/管理员可开（关掉后所有玩家可浏览，但仍只有房主能写定义）", null, new ConfigurationManagerAttributes { IsAdminOnly = true }));

            // 处决线（斩杀）治理帽：两档都 0 合法（0 = 禁用该档处决线，任何 >0 阈值都超帽）。
            // 写门/编辑器/实时红字/引擎计价/运行期钳制五处共用 Limits() 同一个实例（同表防漂移）。
            CfgMaxFinisherHpThresholdSingle = plugin.Config.Bind("治理-处决线", "单体处决线上限",
                SkillFinisherGovernanceRules.SingleHpThresholdCap,
                new ConfigDescription("单体制技能残血处决线（hp_threshold）上限，比例：0.3 = 30%；0 = 禁用单体制处决线。写门按本值红拒自定义超帽值，运行期按本值钳制", null, new ConfigurationManagerAttributes { IsAdminOnly = true }));
            CfgMaxFinisherHpThresholdGroup = plugin.Config.Bind("治理-处决线", "群体处决线上限",
                SkillFinisherGovernanceRules.GroupHpThresholdCap,
                new ConfigDescription("群体形态（圆/线/锥/区域/连锁/溅射/弹射）残血处决线上限，比例：0.1 = 10%；0 = 禁用群体处决线。本值高于单体上限时按单体上限生效", null, new ConfigurationManagerAttributes { IsAdminOnly = true }));

            // 全局主倍率（服主平衡旋钮）：乘所有技能伤害（含 Boss 怪物技），不乘原版武器/环境伤害。
            CfgGlobalSkillDamageMultiplier = plugin.Config.Bind("治理-数值", "全局技能伤害倍率", 1f,
                new ConfigDescription("所有魂技伤害的全局乘数（含 Boss 怪物技；1 = 不缩放）。≤0 或非数字按 1 生效。引擎不读本值——积分只付设计强度，不付服主平衡旋钮", null, new ConfigurationManagerAttributes { IsAdminOnly = true }));

            // 积分额度四键（键名 = Core 契约常量，与预设批量写表逐字一致，禁改名）。
            s_quotaEntries.Clear();
            SkillIntegralQuotaValues quotaDefaults = SkillIntegralQuotaValues.Defaults;
            BindQuota(plugin, SkillIntegralQuotaValues.KeyBasicScore, quotaDefaults.BasicScore,
                "基础分：每条自定义技能起步即有的积分（0 合法 = 无基础分；负/非数字按缺省 " + SkillIntegralRates.BasicScore + "）");
            BindQuota(plugin, SkillIntegralQuotaValues.KeyNormalYearQuotaBase, quotaDefaults.NormalYearQuotaBase,
                "正常年份基数（= T 的系数）：额度 = 基础分 + 本值 × T(年)，T(年) = 怪物生命倍率 × 伤害倍率（必须 > 0；0/负/非数字按缺省 " + SkillIntegralRates.NormalYearQuotaBase + "）");
            BindQuota(plugin, SkillIntegralQuotaValues.KeyOverQuotaBase, quotaDefaults.OverQuotaBase,
                "超限基数：超限年份超过这一档上限时额外给的分（超限额外 = 本值 × 档位权重；0 合法 = 超限不额外给分）");
            BindQuota(plugin, SkillIntegralQuotaValues.KeyOverQuotaWeightScale, quotaDefaults.OverQuotaWeightScale,
                "档位权重缩放：超限额外积分的档位权重乘数（1 = 现役；0 合法 = 超限不计档位权重）");

            // forge-audit §4.9：服主审查开关（改名+语义翻转后的新键；默认 true = 审查开启，与 headline
            // 「未经审核的投稿绝不入池」一致；false = 审查关 = 普通玩家投稿直入池）。IsAdminOnly=服主/管理员可改。
            CfgHostReview = plugin.Config.Bind("治理-创造权限", "服主审查", true,
                new ConfigDescription("true = 服主审查开启：普通玩家投稿进入待审队列，服主审核通过后才入池；false = 关闭：普通玩家投稿直接入池（不审查）。仅服主/管理员可改。", null, new ConfigurationManagerAttributes { IsAdminOnly = true }));

            // v3.2 第 3 步：额度两键（2026-12-17 A14 尘拍板：已弃用死键改本地不同步，原为房主锁）。缺省值一律从 PlayerBudgetRules 单源派生
            // （Core 出厂常量，禁止在 Bind 处再写一份 20f/true）；节名/键名字面量。
            // 与 [治理-参数钳制] 是两层：钳制 = 绝对天花板；额度 = 个人成长线，谁也不能替代谁。
            CfgBudgetBase = plugin.Config.Bind("治理-成长预算", "基础额度", PlayerBudgetRules.DefaultBaseBudget,
                new ConfigDescription("【已弃用 2026-12-10】积分制已取代成长预算：额度不再参与施放判据。本键保留身份（1.0 前不删不 bump），读取链仍在但引擎不消费", null, new ConfigurationManagerAttributes { IsAdminOnly = false }));
            CfgBudgetGateEnabled = plugin.Config.Bind("治理-成长预算", "额度闸开关", PlayerBudgetRules.DefaultGateEnabled,
                new ConfigDescription("【已弃用 2026-12-10】成长额度闸已退役：积分制下剩余积分 < 0 由 lint 红（budget_over）拦保存/投稿/分享码导入（施放仍不拦）。本键保留身份（1.0 前不删不 bump），开/关不再影响任何判据", null, new ConfigurationManagerAttributes { IsAdminOnly = false }));

            var consentValues = new AcceptableValueList<string>(new[] { ConsentAccept, ConsentRefuse });
            CfgTeleportConsent = plugin.Config.Bind("联机", "被传送同意", ConsentAccept,
                new ConfigDescription(
                    "别人用魂技传送你时是否接受（每人本地自选；只影响别人把你拉走，不影响你自己传送）：接受 = 默认；拒绝 = 传送请求在你这端被拦下（施法者无提示）。敌军传送不走本设置，走 [治理-传送钳制]。",
                    consentValues,
                    new ConfigurationManagerAttributes { IsAdminOnly = false }));
            CfgSkillFriendlyFire = plugin.Config.Bind("联机", "魂技友伤", false,
                new ConfigDescription("魂技友伤总开关：关（默认）= 所有玩家在魂技眼里互为友军（朋友局不会被队友 AOE 打死）；开 = 沿用原版每玩家 PvP 判定。只管魂技，原版武器/箭仍按原版 PvP 生效。", null, new ConfigurationManagerAttributes { IsAdminOnly = true }));

            // G2 范围可视化 3 键**不在这里绑**：它们是纯本地视觉，绑定归 src/DouluoDalu.cs 的 BindLocal
            // （与 G8 光环同节同口径；且在 PruneOrphanedConfigEntries 之前完成绑定）。本类只保留字段 + 读取器。

            // §7.2 注 2 记债接单：待起跳 DoT 上限接治理 cfg（缺省 3 = 现状零行为变化；cfg 无热重载，绑定时写一次）
            DeferredDotRules.Cap = CfgMaxPendingDots != null && CfgMaxPendingDots.Value > 0
                ? CfgMaxPendingDots.Value
                : DeferredDotRules.DefaultCap;

            // M8-14 P1-1/P1-4：Core 治理闸日志回调注入（静默 catch 留痕）+ 入池门/编辑器同源的初始同步
            SkillGovernanceRules.WarningSink = delegate (string message)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning(message);
            };
            SkillGovernanceRules.RuntimeLimits = Limits();
        }

        /// <summary>
        /// 现读治理上限快照（cfg 无热重载：每次消费点现读 Value；越界值收敛回默认）。
        /// 判定与钳制共用同一实例（同表防漂移）。
        /// </summary>
        public static SkillGovernanceLimitValues Limits()
        {
            var d = SkillGovernanceLimitValues.Defaults;
            var v = new SkillGovernanceLimitValues();
            v.MaxDmgScale = Read(CfgMaxDmgScale, d.MaxDmgScale);
            v.MaxRadiusMeters = Read(CfgMaxRadiusMeters, d.MaxRadiusMeters);
            v.MaxTargetsPerCastDefined = Read(CfgMaxTargets, d.MaxTargetsPerCastDefined);
            v.MaxSummonsPerSkillCast = Read(CfgMaxSummonsPerCast, d.MaxSummonsPerSkillCast);
            v.MaxSummonsPerPlayer = Read(CfgMaxSummonsPerPlayer, d.MaxSummonsPerPlayer);
            v.MaxProjectilesPerCast = Read(CfgMaxProjectiles, d.MaxProjectilesPerCast);
            v.MaxChannelSeconds = Read(CfgMaxChannelSeconds, d.MaxChannelSeconds);
            v.MaxPendingDotsPerTarget = Read(CfgMaxPendingDots, d.MaxPendingDotsPerTarget);
            v.EnemyTeleportMaxMeters = Read(CfgEnemyTeleportMeters, d.EnemyTeleportMaxMeters);
            v.EnemyTeleportMaxTargets = Read(CfgEnemyTeleportCount, d.EnemyTeleportMaxTargets);
            v.FriendlyTeleportMaxMeters = Read(CfgFriendlyTeleportMeters, d.FriendlyTeleportMaxMeters);
            v.FriendlyTeleportMaxTargets = Read(CfgFriendlyTeleportCount, d.FriendlyTeleportMaxTargets);
            v.TeleportRequestsPerWindow = Read(CfgTeleportRequestsPerWindow, d.TeleportRequestsPerWindow);
            v.BudgetThreshold = Read(CfgBudgetThreshold, d.BudgetThreshold);
            v.MaxEntityTotalPerPlayer = Read(CfgMaxEntityTotal, d.MaxEntityTotalPerPlayer);
            v.VfxThrottleSeconds = Read(CfgVfxThrottleSeconds, d.VfxThrottleSeconds);
            // 数值配置批 a2（spec §20 E2/E9/E4）：处决线两档帽 + 全局主倍率（缺省引用 Core 单源）。
            v.MaxFinisherHpThresholdSingle = Read(CfgMaxFinisherHpThresholdSingle, d.MaxFinisherHpThresholdSingle);
            v.MaxFinisherHpThresholdGroup = Read(CfgMaxFinisherHpThresholdGroup, d.MaxFinisherHpThresholdGroup);
            v.GlobalSkillDamageMultiplier = Read(CfgGlobalSkillDamageMultiplier, d.GlobalSkillDamageMultiplier);
            v.Sanitize(d);
            // P1-4：每次现读 cfg 时同步 Core 运行期限（入池门/编辑器 lint 经 RuntimeLimits 与写门同源同值）
            SkillGovernanceRules.RuntimeLimits = v;
            return v;
        }

        /// <summary>被传送同意档（BindLocal 每人自选）：空/未知值一律回落「接受」（坏 cfg 不能把人锁死）。</summary>
        public static bool TeleportConsentRefuse()
        {
            if (CfgTeleportConsent == null) return false;
            string raw = CfgTeleportConsent.Value;
            return string.Equals(raw, ConsentRefuse, StringComparison.Ordinal);
        }

        /// <summary>魂技友伤总开关（关=默认=魂技视角全员友军；只管魂技，原版 PvP 不动）。</summary>
        public static bool SkillFriendlyFireEnabled()
        {
            return CfgSkillFriendlyFire != null && CfgSkillFriendlyFire.Value;
        }

        /// <summary>治理面板门禁（默认仅房主/管理员；与 PresentationAccessRules 同型）。</summary>
        public static bool GovernanceAdminOnly()
        {
            return CfgGovernanceAdminOnly == null || CfgGovernanceAdminOnly.Value;
        }

        /// <summary>服主审查开关（forge-audit §4.9）：未绑定/异常 ⇒ 返回 true（fail-closed = 审查开启，
        /// 绝不把坏绑定悄悄变成「直入池不审查」）。普通玩家投稿路由据此分叉：true = 待审队列 / false = 直入池。</summary>
        public static bool HostReviewEnabled()
        {
            return CfgHostReview == null || CfgHostReview.Value;
        }

        /// <summary>额度基础值（坏 cfg 负值收敛回 Core 默认，防手改 cfg 把成长线改废；无热重载现读 Value）。</summary>
        public static float BudgetBaseValue()
        {
            if (CfgBudgetBase == null) return PlayerBudgetRules.DefaultBaseBudget;
            float v = CfgBudgetBase.Value;
            return v < 0f ? PlayerBudgetRules.DefaultBaseBudget : v;
        }

        /// <summary>额度闸开关（默认开；未绑定回落默认开，绝不让坏绑定把闸悄悄关掉）。</summary>
        public static bool BudgetGateEnabled()
        {
            return CfgBudgetGateEnabled == null ? PlayerBudgetRules.DefaultGateEnabled : CfgBudgetGateEnabled.Value;
        }

        /// <summary>范围余留秒数（坏 cfg 收敛回 Core 默认；≤ 0 = 玩家显式关闭）。cfg 无热重载，施放瞬间现读。</summary>
        public static float RangeLingerSeconds()
        {
            return RangeVfxBudgetRules.SanitizeLingerSeconds(Read(CfgRangeLingerSeconds, RangeVfxBudgetRules.LingerSeconds));
        }

        /// <summary>范围余留并发上限（≤ 0 回落默认 8；超天花板收敛，防手改 cfg 把帽子改失控）。</summary>
        public static int RangeLingerMaxConcurrent()
        {
            return RangeVfxBudgetRules.SanitizeConcurrency(Read(CfgRangeLingerMaxConcurrent, RangeVfxBudgetRules.LingerMaxConcurrent));
        }

        /// <summary>领域边界显示开关（未绑定时回落 Core 默认开，绝不让坏绑定把边界悄悄关掉）。</summary>
        public static bool ZoneBoundaryVisible()
        {
            return CfgZoneBoundaryVisible == null ? RangeVfxBudgetRules.DefaultBoundaryEnabled : CfgZoneBoundaryVisible.Value;
        }

        /// <summary>领域法阵粒子开关（未绑定时回落 Core 默认开，绝不让坏绑定把粒子悄悄关掉）。</summary>
        public static bool ZoneCircleParticlesVisible()
        {
            return CfgZoneCircleParticles == null ? RangeVfxBudgetRules.DefaultParticlesEnabled : CfgZoneCircleParticles.Value;
        }

        /// <summary>
        /// 积分分母绑定（M2 / I10）：把 <see cref="ForgeStatVocabulary"/> 里**带分母**的每一条属性
        /// （Percent / Flat / OneShot）开一个房主锁 cfg 键，并把两个解析器注入 Core引擎：
        /// <para>① 属性分母 → <see cref="SkillForgeIntegralRules.StatDenominatorResolver"/>；</para>
        /// <para>② 魂环槽位原始上限 → <see cref="SkillForgeIntegralRules.SlotCapResolver"/>（读 cfg [魂环] 各槽吸收上限 的实机值，
        /// 而非 Core 出厂默认——摸底歧义 6 的裁决）。</para>
        /// <para>为何在 BindConfig 之后调：槽上限快照 <c>DouluoDalu.RingCaps</c> 在 BindConfig 里解析完毕，
        /// 此处只挂委托（延迟求值），不复制数组。</para>
        /// </summary>
        public static void BindIntegralDenominators(DouluoPlugin plugin)
        {
            if (plugin == null) return;
            s_statDenominators.Clear();
            var all = ForgeStatVocabulary.All;
            for (int i = 0; i < all.Count; i++)
            {
                var entry = all[i];
                if (entry == null || !entry.Denominator.HasValue) continue;
                if (entry.Pricing == ForgeStatPricing.Selector || entry.Pricing == ForgeStatPricing.Unpriced) continue;
                // 键名用 wire（ASCII、词表内唯一）而不是中文标签：中文标签含「+%/+/」等字符，
                // 既是 cfg 非法样式也不能保证唯一；中文释义放 description 里（玩家/服主看得到）。
                s_statDenominators[entry.Wire] = plugin.Config.Bind("治理-积分分母", entry.Wire, entry.Denominator.Value,
                    new ConfigDescription(entry.Label + " 的积分计价分母（越小越贵；≤ 0 或非数字回落内置缺省）", null,
                        new ConfigurationManagerAttributes { IsAdminOnly = true }));
            }
            SkillForgeIntegralRules.StatDenominatorResolver = StatDenominator;
            SkillForgeIntegralRules.SlotCapResolver = DouluoPlugin.CapForSlot;
            // 数值配置批 a2（spec §20 E10）：额度四键 → 引擎注入点（与分母/槽上限同范式；
            // 未绑定 / 未注入 ⇒ Core 缺省常量，行为与历史逐位一致）。
            SkillForgeIntegralRules.QuotaResolver = QuotaValues;
        }

        /// <summary>
        /// 被动费率绑定（被动平衡批 3b，spec passive-balance §6「cfg」）：仿 <see cref="BindIntegralDenominators"/> 范式，
        /// 新建「治理-被动费率」段：
        /// <para>① 逐行绑定：**键集 = <see cref="PassiveEffectRates.All"/> 的行**，键名 = 行的规范 wire，
        /// 缺省 = 行的 <see cref="PassiveEffectRate.RatePerUnit"/>（α=1.00 校准值）——
        /// **cfg 只覆盖费率值，禁另立第二份费率表**（单源铁律；改费率一律改 Core 表或本段值，不许两处写数）；</para>
        /// <para>② 全局系数 α 单列一键（缺省 <see cref="PassiveEffectRates.DefaultAlpha"/> = 1.00）；</para>
        /// <para>③ 脏值（≤ 0 / 非数字）回落缺省：收敛单源在 Core 的 <c>PassiveEffectRates.Rate(row)</c>，
        /// 本层不重复判（与分母同一分工）。</para>
        /// <para>为何只挂委托：两个 resolver 都是**现读 cfg** 的活读委托，服主改完下一个 Estimate 立即生效，
        /// 不需要在 <c>CoopSyncManager.OnConfigSynced</c> 里重刷（与额度/分母同口径）。</para>
        /// </summary>
        public static void BindPassiveRates(DouluoPlugin plugin)
        {
            if (plugin == null) return;
            s_passiveRates.Clear();
            var rows = PassiveEffectRates.All;
            for (int i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                if (row == null || string.IsNullOrEmpty(row.Wire)) continue;
                // 键名用规范 wire（ASCII、表内唯一）：attack_pct 这类同槽别名继承 damage_pct 的键，
                // 不再单开一个键（否则“两个键管同一个槽”就是一表两源）。
                s_passiveRates[row.Wire] = plugin.Config.Bind("治理-被动费率", row.Wire, row.RatePerUnit,
                    new ConfigDescription("被动「" + row.Wire + "」每单位耗分费率（" + row.Note
                        + "；≤ 0 或非数字回落内置缺省 " + row.RatePerUnit + "）", null,
                        new ConfigurationManagerAttributes { IsAdminOnly = true }));
            }
            s_passiveRateAlpha = plugin.Config.Bind("治理-被动费率", PassiveRateAlphaKey, PassiveEffectRates.DefaultAlpha,
                new ConfigDescription("被动费率全局系数 α（< = 1 变便宜 / > 1 变贵；缺省 1.0 = 校准值；"
                    + "≤ 0 或非数字回落 1.0，禁归零白送）；改动直接影响工坊被动耗分与积分平衡面板"
                    + "；联机双方必须同值（房主锁）", null,
                    new ConfigurationManagerAttributes { IsAdminOnly = true }));
            PassiveEffectRates.RateOverrideResolver = PassiveRateOverride;
            PassiveEffectRates.AlphaResolver = PassiveRateAlpha;
        }

        /// <summary>α 键名（ASCII 键，避开 α 符号；与 wire 键不冲突）。</summary>
        public const string PassiveRateAlphaKey = "global_rate_scale";

        /// <summary>被动费率覆盖（未绑定 / 未登记 ⇒ null ⇒ Core 用表值；脏值回落在 Core 侧）。</summary>
        public static float? PassiveRateOverride(string wire)
        {
            if (string.IsNullOrEmpty(wire)) return null;
            ConfigEntry<float> entry;
            if (!s_passiveRates.TryGetValue(wire, out entry) || entry == null) return null;
            return entry.Value;
        }

        /// <summary>α 现读值（未绑定 ⇒ Core 缺省 1.00）。</summary>
        public static float PassiveRateAlpha()
        {
            return s_passiveRateAlpha != null ? s_passiveRateAlpha.Value : PassiveEffectRates.DefaultAlpha;
        }

        /// <summary>已绑定的被动费率键数（= <see cref="PassiveEffectRates.All"/> 行数 35；宿主不进 tests，此计数仅供审计日志对照）。</summary>
        public static int PassiveRateKeyCount { get { return s_passiveRates.Count; } }

        /// <summary>
        /// 现读积分额度四键（数值配置批 a2 · spec §20 E10）：每次调用新建实例，脏值由
        /// <c>SkillIntegralQuotaValues.Sanitize</c> 收敛（脏值口径单源在那一边，本层不重复判）。
        /// <para>为什么返回新实例：引擎/面板可能持有引用做「换成这套预设会怎样」的对比，共享可变实例会被踩。</para>
        /// </summary>
        public static SkillIntegralQuotaValues QuotaValues()
        {
            var q = new SkillIntegralQuotaValues();
            q.BasicScore = Read(QuotaEntry(SkillIntegralQuotaValues.KeyBasicScore), q.BasicScore);
            q.NormalYearQuotaBase = Read(QuotaEntry(SkillIntegralQuotaValues.KeyNormalYearQuotaBase), q.NormalYearQuotaBase);
            q.OverQuotaBase = Read(QuotaEntry(SkillIntegralQuotaValues.KeyOverQuotaBase), q.OverQuotaBase);
            q.OverQuotaWeightScale = Read(QuotaEntry(SkillIntegralQuotaValues.KeyOverQuotaWeightScale), q.OverQuotaWeightScale);
            q.Sanitize();
            return q;
        }

        /// <summary>
        /// 积分额度键的 ConfigEntry 取用口（未绑定 / 未登记 ⇒ null）。
        /// <para>公开只为一次性默认值迁移（宿主 <c>DouluoDalu.MigrateLegacyConfigDefaults</c> 的 v12 规则）按键取条目；
        /// 正常读值仍走 <see cref="QuotaValues"/> 单读路径，禁止业务侧直接改 Value。</para>
        /// </summary>
        public static ConfigEntry<float> QuotaEntry(string key)
        {
            ConfigEntry<float> entry;
            return key != null && s_quotaEntries.TryGetValue(key, out entry) ? entry : null;
        }

        /// <summary>
        /// 积分分母键的 ConfigEntry 取用口（按词表 wire；未绑定 ⇒ null）。
        /// <para>公开只为一次性默认值迁移（v12 的 4 个分母规则）按 wire 取条目；正常读值仍走 <see cref="StatDenominator"/>。</para>
        /// </summary>
        public static ConfigEntry<float> IntegralDenominatorEntry(string wire)
        {
            ConfigEntry<float> entry;
            return wire != null && s_statDenominators.TryGetValue(wire, out entry) ? entry : null;
        }

        private static void BindQuota(DouluoPlugin plugin, string key, float defaultValue, string description)
        {
            ConfigEntry<float> entry = plugin.Config.Bind("治理-积分额度", key, defaultValue,
                new ConfigDescription(description, null, new ConfigurationManagerAttributes { IsAdminOnly = true }));
            s_quotaEntries[key] = entry;
        }

        /// <summary>
        /// 当前模式标签（spec §20 E7 派生）：额度 4 键（基础分 / 正常年份基数 / 超限基数 / 档位权重缩放）+ 每个真绑定分母 1 键
        /// 与三套预设逐项相等 ⇒ 该档，否则「自定义」。
        /// <para>**单读路径**：面板只调本方法，不自己比数字（防两处判定分叉）。</para>
        /// </summary>
        public static SkillIntegralPreset IntegralPresetLabel()
        {
            return SkillIntegralPresets.ComparePreset(QuotaValues(), StatDenominator);
        }

        /// <summary>
        /// 套用积分预设（spec §20 E7：**批量写逐键 cfg**，不是引擎侧模式开关）。
        /// <para>写面 = <see cref="SkillIntegralPresets.Writes"/> 摊平的「额度 4 键（基础分 / 正常年份基数 / 超限基数 / 档位权重缩放）+ 每个真绑定分母 1 键」
        ///（与预设比较面同口径）；
        /// 写后下一次读（<see cref="QuotaValues"/> / <see cref="StatDenominator"/>）立即生效——两者都现读 cfg。</para>
        /// <para><see cref="SkillIntegralPreset.Custom"/> / 未知档 ⇒ 不写、返回 0（自定义不是可套用档）。</para>
        /// 返回实际写入的键数（审计/测试用）。
        /// </summary>
        public static int ApplyIntegralPreset(SkillIntegralPreset preset)
        {
            SkillIntegralPresetProfile profile = SkillIntegralPresets.Of(preset);
            if (profile == null) return 0;
            System.Collections.Generic.IReadOnlyList<SkillIntegralPresetWrite> writes = SkillIntegralPresets.Writes(profile);
            int applied = 0;
            for (int i = 0; i < writes.Count; i++)
            {
                SkillIntegralPresetWrite write = writes[i];
                ConfigEntry<float> entry;
                if (write.IsDenominator)
                {
                    s_statDenominators.TryGetValue(write.Key, out entry);
                }
                else
                {
                    s_quotaEntries.TryGetValue(write.Key, out entry);
                }
                if (entry == null) continue;
                entry.Value = write.Value;
                applied++;
            }
            return applied;
        }

        // ============================================================================================
        // 数值配置批 b（spec §19 四 / §20 E7+E8）：**面板写入口**（唯一写面）。
        //
        // 为什么集中在宿主：面板只懂「语义槽 + 数值」，不知道 ConfigEntry 变量叫什么；三处写面（预设套用 /
        // 治理帽 / 额度与分母）全部经这里落地，每笔都做三件事：
        //   ① 面板值域收敛（SkillIntegralBalanceRules.TrySanitize*，防手抖越界）；
        //   ② 写 cfg（ConfigEntry.Value；BepInEx 5 默认 SaveOnConfigSet=true ⇒ 自动落盘）；
        //   ③ 刷运行期快照（Limits() 内同步 SkillGovernanceRules.RuntimeLimits）。
        //
        // 与 OnConfigSynced 的关系（spec §20 E7「批量写逐键 cfg 触发 OnConfigSynced 刷新」）：
        //   · 额度/分母本来就是**活读委托**（QuotaResolver / StatDenominatorResolver），无需重刷；
        //   · 治理帽要刷——本机立即在 OnConfigSynced 的**同一个方法**（Limits()）里重算；
        //   · 其他客户端由 Jotunn 配置同步（服主下次保存/关闭配置界面时推送）——面板不假装能跨端热推，
        //     所以 WriteXXX 只报「本服已写入」，不报「全端已生效」。
        // 非房主只读：门禁在面板（IsHostOrAdmin），本层不重复判断（与 SkillLibraryAdminPanel 同口径）。
        // ============================================================================================

        /// <summary>强制重刷运行期治理快照（与 <c>CoopSyncManager.OnConfigSynced</c> 同一条路径）。</summary>
        public static void RefreshRuntimeSnapshot()
        {
            Limits();
        }

        /// <summary>当前积分预设派生标签（单读路径：面板只渲染，不自己比数字）。</summary>
        public static SkillIntegralPreset CurrentIntegralPreset()
        {
            return IntegralPresetLabel();
        }

        /// <summary>
        /// 套用积分预设（spec §20 E7）：批量写逐键 cfg 并刷运行期快照；返回实际写入键数（0 = 不可套档/未绑定）。
        /// </summary>
        public static int ApplyPresetAndRefresh(SkillIntegralPreset preset)
        {
            int applied = ApplyIntegralPreset(preset);
            if (applied <= 0) return 0;
            RefreshRuntimeSnapshot();
            DdGovernanceAudit.Log("积分平衡预设", Actor(), "integral_preset", "", "applied",
                SkillIntegralPresets.Name(preset) + " 预设已写入 " + applied.ToString(System.Globalization.CultureInfo.InvariantCulture) + " 键");
            return applied;
        }

        /// <summary>
        /// 写一条治理帽（spec §19 一：9 项房主锁）。面板值域收敛后写具体 cfg 键，再刷运行期快照。
        /// 返回 true = 真的改了值（false = 未绑定 / 越界非法 / 值未变）。
        /// </summary>
        public static bool WriteLimit(SkillBalanceLimit field, float value)
        {
            float sanitized;
            if (!SkillIntegralBalanceRules.TrySanitizeLimit(field, value, out sanitized)) return false;
            float oldValue = SkillIntegralBalanceRules.ReadLimit(field, Limits());
            if (oldValue == sanitized) return false;

            switch (field)
            {
                case SkillBalanceLimit.DmgScale:
                    if (CfgMaxDmgScale == null) return false;
                    CfgMaxDmgScale.Value = sanitized;
                    break;
                case SkillBalanceLimit.Radius:
                    if (CfgMaxRadiusMeters == null) return false;
                    CfgMaxRadiusMeters.Value = sanitized;
                    break;
                case SkillBalanceLimit.SummonCount:
                    if (CfgMaxSummonsPerCast == null) return false;
                    CfgMaxSummonsPerCast.Value = (int)Math.Round(sanitized);
                    break;
                case SkillBalanceLimit.ProjectileCount:
                    if (CfgMaxProjectiles == null) return false;
                    CfgMaxProjectiles.Value = (int)Math.Round(sanitized);
                    break;
                case SkillBalanceLimit.EnemyTeleportMeters:
                    if (CfgEnemyTeleportMeters == null) return false;
                    CfgEnemyTeleportMeters.Value = sanitized;
                    break;
                case SkillBalanceLimit.FriendlyTeleportMeters:
                    if (CfgFriendlyTeleportMeters == null) return false;
                    CfgFriendlyTeleportMeters.Value = sanitized;
                    break;
                case SkillBalanceLimit.ChannelSeconds:
                    if (CfgMaxChannelSeconds == null) return false;
                    CfgMaxChannelSeconds.Value = sanitized;
                    break;
                case SkillBalanceLimit.FinisherHpSingle:
                    if (CfgMaxFinisherHpThresholdSingle == null) return false;
                    CfgMaxFinisherHpThresholdSingle.Value = sanitized;
                    break;
                case SkillBalanceLimit.FinisherHpGroup:
                    if (CfgMaxFinisherHpThresholdGroup == null) return false;
                    CfgMaxFinisherHpThresholdGroup.Value = sanitized;
                    break;
                default:
                    return false;
            }
            RefreshRuntimeSnapshot();
            DdGovernanceAudit.Log("积分平衡帽", Actor(), field.ToString(), "", "written",
                SkillIntegralBalanceRules.FormatLimit(field, oldValue) + " → " + SkillIntegralBalanceRules.FormatLimit(field, sanitized));
            return true;
        }

        /// <summary>
        /// 写一条额度键或全局主倍率（spec §19 三：额度 4 键 + 主倍率 1 键）。返回 true = 真的改了值。
        /// <para>额度键写进 <c>s_quotaEntries</c>（活读；下一次 QuotaValues() 立即生效）；
        /// 主倍率写 <see cref="CfgGlobalSkillDamageMultiplier"/> 并刷运行期快照（乘算器现读 Limits()）。</para>
        /// </summary>
        public static bool WriteQuota(SkillBalanceQuota field, float value)
        {
            float sanitized;
            if (!SkillIntegralBalanceRules.TrySanitizeQuota(field, value, out sanitized)) return false;
            float oldValue = SkillIntegralBalanceRules.ReadQuota(field, Limits());
            if (oldValue == sanitized) return false;

            if (field == SkillBalanceQuota.GlobalDamageMultiplier)
            {
                if (CfgGlobalSkillDamageMultiplier == null) return false;
                CfgGlobalSkillDamageMultiplier.Value = sanitized;
                RefreshRuntimeSnapshot();
            }
            else
            {
                ConfigEntry<float> entry = QuotaEntry(QuotaKeyOf(field));
                if (entry == null) return false;
                entry.Value = sanitized;
            }
            DdGovernanceAudit.Log("积分额度", Actor(), field.ToString(), "", "written",
                SkillIntegralBalanceRules.FormatQuota(field, oldValue) + " → " + SkillIntegralBalanceRules.FormatQuota(field, sanitized));
            return true;
        }

        /// <summary>写一条属性分母（spec §19 四：54 键分组折叠编辑）。返回 true = 真的改了值。</summary>
        public static bool WriteStatDenominator(string wire, float value)
        {
            if (string.IsNullOrEmpty(wire)) return false;
            float sanitized;
            if (!SkillIntegralBalanceRules.TrySanitizeDenominator(value, out sanitized)) return false;
            ConfigEntry<float> entry;
            if (!s_statDenominators.TryGetValue(wire, out entry) || entry == null) return false;
            if (entry.Value == sanitized) return false;
            float oldValue = entry.Value;
            entry.Value = sanitized;
            DdGovernanceAudit.Log("积分分母", Actor(), wire, "", "written",
                SkillIntegralBalanceRules.FormatDenominator(oldValue) + " → " + SkillIntegralBalanceRules.FormatDenominator(sanitized));
            return true;
        }

        /// <summary>额度语义槽 → Core 键名（唯一映射处；禁在面板另写一遍）。</summary>
        private static string QuotaKeyOf(SkillBalanceQuota field)
        {
            switch (field)
            {
                case SkillBalanceQuota.BasicScore: return SkillIntegralQuotaValues.KeyBasicScore;
                case SkillBalanceQuota.NormalYearQuotaBase: return SkillIntegralQuotaValues.KeyNormalYearQuotaBase;
                case SkillBalanceQuota.OverQuotaBase: return SkillIntegralQuotaValues.KeyOverQuotaBase;
                case SkillBalanceQuota.OverQuotaWeightScale: return SkillIntegralQuotaValues.KeyOverQuotaWeightScale;
                default: return null;
            }
        }

        /// <summary>审计里的操作者（服主/管理员；取不到就写「未知」——审计行不能空着骗人）。</summary>
        private static string Actor()
        {
            try
            {
                Player local = Player.m_localPlayer;
                if (local != null && !string.IsNullOrEmpty(local.GetPlayerName())) return local.GetPlayerName();
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[Governance] actor resolve failed: " + e.Message);
            }
            return "未知";
        }

        /// <summary>某属性的积分分母（未绑定 / 未登记 ⇒ null ⇒ Core 缺省；Sanitize ≤ 0 / 非有限在引擎侧）。</summary>
        public static float? StatDenominator(string wire)
        {
            if (string.IsNullOrEmpty(wire)) return null;
            ConfigEntry<float> entry;
            if (!s_statDenominators.TryGetValue(wire, out entry) || entry == null) return null;
            return entry.Value;
        }

        /// <summary>已绑定的分母键数（实绑 54 键 = Percent 38 + Flat 12 + OneShot 4；词表 56 条中 Selector 1 + Unpriced 1（block_stun）分母为 null 不绑。宿主不进 tests，无逐键 xUnit 锁——此计数仅供审计日志对照）。</summary>
        public static int StatDenominatorCount { get { return s_statDenominators.Count; } }

        private static float Read(ConfigEntry<float> entry, float fallback)
        {
            return entry != null ? entry.Value : fallback;
        }

        private static int Read(ConfigEntry<int> entry, int fallback)
        {
            return entry != null ? entry.Value : fallback;
        }
    }
}
