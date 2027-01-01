using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;

namespace DouluoDalu
{
    // 一次性配置默认值迁移（纯规则，零 Unity / BepInEx 依赖）
    //
    // 为什么需要这一层：
    // BepInEx 的 ConfigFile 只在「键不存在」时写入代码里的 defaultValue；键一旦存在于玩家 .cfg，就永远读文件里的旧值。
    // 所以把 BindRule 的 defaultValue 从 10f 改成 30f，对老玩家的 .cfg 完全无效 —— 改动看起来生效了、实际没生效。
    //
    // 本类的做法是「旧默认值精确比对」：
    //   - 玩家文件里的值仍等于 v0.90.0 旧默认值 -> 说明他从未自定义过，升级成 M2 新默认值；
    //   - 其他任何值 -> 视为玩家自定义，原样保留，绝不覆盖。
    //
    // 迁移只评估一次：宿主在 [常规] 默认值迁移版本 < CurrentDefaultsVersion 时执行迁移，
    // 执行完把版本号写成 CurrentDefaultsVersion 并落盘。此后即使玩家手动把某个键调回旧默认值，
    // 也不会再被改写 —— 那是玩家的刻意选择，不是遗留的出厂值。
    //
    // 每条规则还带自己的引入版本（IntroducedInVersion）：
    //   第 2 版 = 生态年份 / 经验曲线 / 魂力基线（工单 01）
    //   第 3 版 = 魂技年份倍率阶梓（每 10 倍 +10%/上限 +100% -> +15%/+60%，工单 02）
    //   第 4 版 = 九大生态年份区间（除青青草原外普通下限统一 100 年、极北精英上限 150 万年）
    //            + 魂环第 9 槽吸收上限 10 万 -> 150 万年（怪物年份二期波 A）
    //   第 5 版 = 词缀档位扩 6 档（档位串 5 段 -> 6 段、词缀总数帽 6 -> 7；2026-12-03 尘拍板）
    //   第 6 版 = 降回复方案 B（魂力每级回复加成 0.04 -> 0.015、每环 0.10 -> 0.04；2026-12-07 尘拍板）
    //   第 7 版 = 武魂真身默认时长 25s -> 300s（需求 truebody-v1 §B1/E6；2026-12-07 尘拍板）
    //   第 8 版 = 食物/箭矢快捷默认键 F1~F6 -> Alt+1~6（2026-12-16 尘直接要求；避开 F1 与
    //            BepInEx ConfigurationManager 呼出热键撞键）
    //   第 9 版 = 精英怪概率 0.08 -> 0.01、年份随机偏向 2.2 -> 3.0（2026-12-17 尘拍板 S17 生态批）
    //   第 10 版 = 八大生态普通档下限重构（普通下限 = 上一地区普通上限；青青草原不变、精英区间不动）
    //            （2026-12-17 尘拍板 S19 生态二批）
    //   第 11 版 = 魂力回速①（魂力每级回复加成 0.015 -> 0.005，99 级 9 环 8.535 -> 5.565/s；
    //            2026-12-17 尘批准 · 12 项堆叠链 F9）
    //   第 12 版 = 魂技工坊积分再平衡 6 键（治理-积分额度.integral_basic_score 20->8、
    //            .integral_normal_year_base 3.4->6.5；治理-积分分母 res_all_pct 40->16、phys_res_pct 40->16、
    //            crit_chance_pct 10->20、attack_speed_pct 40->20；2026-12-22 尘拍板）
    //   第 13 版 = 客机限制放宽批 3 个 Int 默认值（mp-client-restrict-relax，2026-12-31 尘拍板）：
    //            治理-参数钳制.召唤合计上限 6->8、治理-性能预算.每玩家实体合计 16->24、
    //            治理-传送钳制.请求速率每10秒 3->8
    // 这样从 v2 升到 v3 的 cfg 不会重复评估第 2 版规则，也不会漏掉第 3 版新增项；v3 -> v4 -> v5 同理。
    public static class ConfigDefaultMigrationRules
    {
        // 迁移版本号：< 13 的 cfg 需要逐项评估；>= 13 表示所有遗留项都已评估过，直接跳过
        public const int CurrentDefaultsVersion = 13;

        // 规则引入版本常量（宿主日志与测试引用，避免魔法数字散落）
        public const int VersionTwo = 2;
        public const int VersionThree = 3;
        public const int VersionFour = 4;
        public const int VersionFive = 5;
        public const int VersionSix = 6;
        public const int VersionSeven = 7;
        public const int VersionEight = 8;
        public const int VersionNine = 9;
        public const int VersionTen = 10;
        public const int VersionEleven = 11;
        public const int VersionTwelve = 12;
        public const int VersionThirteen = 13;

        // 浮点容差：cfg 以文本保存 float，10f / 2f / 3f 这类整数默认值会被写成 "10"、"2"、"3" 再读回来，
        // 1e-4 足够吸收文本往返误差；同时 80.01 这类玩家微调（偏差 0.01）会被判为「已自定义」而不是旧默认值
        public const float FloatTolerance = 1e-4f;

        // ---------- 迁移规则表 ----------
        // 每项同时承担两个职责，因此不可能各自漂移：
        //   1) 迁移目标：旧默认值（v0.90.0）-> M2 新默认值；
        //   2) 出厂默认值：宿主 BindConfig 里 BindRule 的 defaultValue 直接引用这里的 CurrentValue。
        public static readonly StringDefaultRule DeepNorth =
            new StringDefaultRule("怪物年份.极北之地", "5000-80000,90000-150000", MonsterScalingRules.DefaultDeepNorthRange, VersionTwo);

        public static readonly FloatDefaultRule XpKillBase = new FloatDefaultRule("成长.击杀基础经验", 10f, 30f, VersionTwo);
        public static readonly FloatDefaultRule XpCurveBase = new FloatDefaultRule("成长.升级经验基数", 80f, 320f, VersionTwo);
        public static readonly FloatDefaultRule XpCurvePow = new FloatDefaultRule("成长.升级经验指数", 1.35f, 0.90f, VersionTwo);
        public static readonly FloatDefaultRule SpiritBase = new FloatDefaultRule("魂力.基础上限", 50f, 80f, VersionTwo);
        public static readonly FloatDefaultRule SpiritPerLevel = new FloatDefaultRule("魂力.每级上限", 2f, 2.5f, VersionTwo);
        public static readonly FloatDefaultRule SpiritRegen = new FloatDefaultRule("魂力.每秒回复", 2f, 3f, VersionTwo);

        // 第 3 版：魂环年份倍率阶梓（每 10 倍 +10% / 上限 +100% -> 每 10 倍 +15% / 上限 +60%）
        // 键名必须与宿主 BindRule("魂技", "年限倍率步长" / "年限倍率上限", ...) 逐字一致
        public static readonly FloatDefaultRule YearMulStepPct =
            new FloatDefaultRule("魂技.年限倍率步长", 10f, ArchetypeRules.DefaultYearStepPct, VersionThree);
        public static readonly FloatDefaultRule YearMulMaxPct =
            new FloatDefaultRule("魂技.年限倍率上限", 100f, ArchetypeRules.DefaultYearMaxPct, VersionThree);

        // 第 4 版：九大生态年份区间（怪物年份二期波 A，尘拍板口径：除青青草原外普通下限统一提到 100 年）
        // 旧值 = 各键在波 A 之前的历史出厂默认（v0.90.0 起逐生态调过，此处以波 A 前一版为准）；
        // 新值一律引用 MonsterScalingRules.DefaultXxxRange 常量，禁止在这里再抄一份字面量。
        // 青青草原（10-400,500-900）波 A 未改动，因此不设规则（加了也是空转）。
        public static readonly StringDefaultRule BlackForest =
            new StringDefaultRule("怪物年份.黑森林", "50-1200,1500-2500", MonsterScalingRules.DefaultBlackForestRange, VersionFour);
        public static readonly StringDefaultRule Swamp =
            new StringDefaultRule("怪物年份.沼泽", "200-4000,5000-8000", MonsterScalingRules.DefaultSwampRange, VersionFour);
        public static readonly StringDefaultRule Mountain =
            new StringDefaultRule("怪物年份.高山", "500-12000,15000-25000", MonsterScalingRules.DefaultMountainRange, VersionFour);
        public static readonly StringDefaultRule Plains =
            new StringDefaultRule("怪物年份.平原", "1000-20000,25000-45000", MonsterScalingRules.DefaultPlainsRange, VersionFour);
        public static readonly StringDefaultRule Mistlands =
            new StringDefaultRule("怪物年份.迷雾之地", "5000-80000,90000-150000", MonsterScalingRules.DefaultMistlandsRange, VersionFour);
        public static readonly StringDefaultRule Ashlands =
            new StringDefaultRule("怪物年份.灰烬之地", "20000-300000,350000-600000", MonsterScalingRules.DefaultAshlandsRange, VersionFour);

        // 极北之地同键第二条规则（v2 那条保留不删）：
        //   v2 规则认 v0.90.0 的 5000-80000,90000-150000 -> 直接跳到当前值；
        //   本条 v4 规则认「跑过 v2 迁移后」的中间态 50000-450000,500000-990000 -> 当前值。
        // 两个旧串互不相同，任意顺序评估都不会互相误命中（命中一条后值已变成新值，另一条自然不匹配）。
        public static readonly StringDefaultRule DeepNorthV4 =
            new StringDefaultRule("怪物年份.极北之地", "50000-450000,500000-990000", MonsterScalingRules.DefaultDeepNorthRange, VersionFour);
        public static readonly StringDefaultRule Ocean =
            new StringDefaultRule("怪物年份.海洋", "1000-20000,25000-35000", MonsterScalingRules.DefaultOceanRange, VersionFour);

        // 第 4 版：魂环第 9 槽吸收上限必须跟着极北精英上限走（否则百万年环刷得出吸不了）。
        // 旧串 = v0.81.1 基线以来的出厂默认；新串由 SoulProgression.DefaultRingCaps 拼出，禁止字面量。
        public static readonly StringDefaultRule RingCaps =
            new StringDefaultRule("魂环.各槽吸收上限", "423,764,1760,5000,12000,20000,50000,80000,100000", FormatRingCaps(SoulProgression.DefaultRingCaps), VersionFour);

        // 第 5 版：词缀档位扩 6 档（2026-12-03 尘拍板：百万年 5–7 条）。
        // 旧串 = 5 段旧出厂值；**只有恰好等于旧出厂串的值**才改写，玩家自定义串（含自己写的 6 段）一律不动。
        // 自定义 5 段串的兼容由运行时段保底：Affix.ParseTierSpec 段数不符则整串回退出厂默认并告警。
        // 新值直接引用 Affix.DefaultTierSpec / Affix.MaxAffixCap，与宿主 BindRule 默认值同一份真源（禁另抄字面量）。
        public static readonly StringDefaultRule AffixTiers =
            new StringDefaultRule("词缀.各档词缀数量", "0-1,1-2,2-3,3-4,4-5", Affix.DefaultTierSpec, VersionFive);

        // 第 5 版：词缀总数帽 6 -> 7——不抬就会把百万年档掷出的 7 条静默截断（帽是最后一道钳）。
        public static readonly IntDefaultRule AffixMax =
            new IntDefaultRule("词缀.最大词缀数", 6, Affix.MaxAffixCap, VersionFive);

        // 第 13 版（mp-client-restrict-relax，2026-12-31 尘拍板）：客机限制放宽批 3 个 Int 默认值。
        // 键名与宿主 Bind 逐字一致（治理-参数钳制.召唤合计上限 / 治理-性能预算.每玩家实体合计 / 治理-传送钳制.请求速率每10秒）；
        // 新值引用 SkillGovernanceLimitValues.Defaults 单源，禁在规则表里另抄字面量。
        public static readonly IntDefaultRule SummonsPerPlayerV13 =
            new IntDefaultRule("治理-参数钳制.召唤合计上限", 6, SkillGovernanceLimitValues.Defaults.MaxSummonsPerPlayer, VersionThirteen);
        public static readonly IntDefaultRule MaxEntityTotalV13 =
            new IntDefaultRule("治理-性能预算.每玩家实体合计", 16, SkillGovernanceLimitValues.Defaults.MaxEntityTotalPerPlayer, VersionThirteen);
        public static readonly IntDefaultRule TeleportRequestsPerWindowV13 =
            new IntDefaultRule("治理-传送钳制.请求速率每10秒", 3, SkillGovernanceLimitValues.Defaults.TeleportRequestsPerWindow, VersionThirteen);

        // 第 6 版：降回复方案 B（2026-12-07 尘拍板）——每级回复 0.04 -> 0.015、每环回复 0.10 -> 0.04。
        // 新值一律引用 SpiritRules.DefaultRegenPerLevel / DefaultRegenPerRing；宿主 BindRule 默认值与
        // 魂力回复 getter 兜底同一份真源（禁另抄字面量）。旧值是历史出厂值，保留字面量。
        public static readonly FloatDefaultRule SpiritRegenPerLevel =
            new FloatDefaultRule("魂力.每级回复加成", 0.04f, SpiritRules.DefaultRegenPerLevel, VersionSix);
        public static readonly FloatDefaultRule SpiritRegenPerRing =
            new FloatDefaultRule("魂力.每环回复加成", 0.10f, SpiritRules.DefaultRegenPerRing, VersionSix);

        // 第 11 版（2026-12-17 尘批准 · 12 项堆叠链 F9 · D21 魂力回速①）：每级回复加成 0.015 -> 0.005。
        // **为什么必须升版 + 加规则**：BepInEx 只在键不存在时写代码默认值；老玩家 .cfg 里已写着
        // `每级回复加成 = 0.015`，光改 SpiritRules.DefaultRegenPerLevel 对他零效果。
        // 语义保持既有口径：只有**恰好等于旧出厂值 0.015**（浮点容差 1e-4）的才迁到新默认（0.005）；
        // 玩家自定义过（例如 0.01 / 0.02）一律原样保留；版本 >= 11 的 cfg 幂等跳过。
        // 新值引用 SpiritRules.DefaultRegenPerLevel，与宿主 BindRule 默认值同一份真源（禁另抄字面量）。
        public static readonly FloatDefaultRule SpiritRegenPerLevelV11 =
            new FloatDefaultRule("魂力.每级回复加成", 0.015f, SpiritRules.DefaultRegenPerLevel, VersionEleven);

        // 第 12 版（2026-12-22 尘拍板 · 魂技工坊积分再平衡批）：6 个积分键出厂默认值改了，必须一次性迁移。
        // **为什么必须升版 + 加规则**：BepInEx 只在键不存在时写代码默认值；老玩家 .cfg 里已经写着旧出厂值
        // （20 / 3.4 / 40 / 40 / 10 / 40），光改 Core 常量（SkillIntegralRates / ForgeStatVocabulary 分母）对他零效果。
        // 语义保持既有口径：只有**恰好等于旧出厂值**（浮点容差 1e-4）的才迁到新默认；
        // 玩家自定义过（例如 12 / 5.0 / 32）一律原样保留；版本 >= 12 的 cfg 幂等跳过。
        // 键名口径 = 「节名.键名」全形（与宿主 cfg 文本逐字一致；节名/键名均引用 Core 单源，禁另抄字面量）：
        //   · 额度两键：SkillGovernanceConfig.BindQuota 绑在 [治理-积分额度] 段，键名 = SkillIntegralQuotaValues.Key*；
        //   · 分母四键：SkillGovernanceConfig.BindIntegralDenominators 绑在 [治理-积分分母] 段，键名 = 词表 wire。
        // 新值一律引用真源常量（禁再抄一份数字）：额度 → SkillIntegralRates.BasicScore / NormalYearQuotaBase；
        // 分母 → ForgeStatVocabulary 对应条目的 Denominator（与 BindIntegralDenominators 缺省值同一份）。
        // 注：分母键 wire（res_all_pct 等）在 [治理-被动费率] 段也有一同名键——本规则按「节名.键名」全形定位，
        // 宿主接线时直接取对应 ConfigEntry（s_quotaEntries / s_statDenominators），不会误改被动费率键。
        public static readonly FloatDefaultRule IntegralBasicScore =
            new FloatDefaultRule("治理-积分额度." + SkillIntegralQuotaValues.KeyBasicScore, 20f, SkillIntegralRates.BasicScore, VersionTwelve);
        public static readonly FloatDefaultRule IntegralNormalYearBase =
            new FloatDefaultRule("治理-积分额度." + SkillIntegralQuotaValues.KeyNormalYearQuotaBase, 3.4f, SkillIntegralRates.NormalYearQuotaBase, VersionTwelve);
        public static readonly FloatDefaultRule IntegralDenomResAllPct =
            new FloatDefaultRule("治理-积分分母.res_all_pct", 40f, StatDenominatorDefault("res_all_pct"), VersionTwelve);
        public static readonly FloatDefaultRule IntegralDenomPhysResPct =
            new FloatDefaultRule("治理-积分分母.phys_res_pct", 40f, StatDenominatorDefault("phys_res_pct"), VersionTwelve);
        public static readonly FloatDefaultRule IntegralDenomCritChancePct =
            new FloatDefaultRule("治理-积分分母.crit_chance_pct", 10f, StatDenominatorDefault("crit_chance_pct"), VersionTwelve);
        public static readonly FloatDefaultRule IntegralDenomAttackSpeedPct =
            new FloatDefaultRule("治理-积分分母.attack_speed_pct", 40f, StatDenominatorDefault("attack_speed_pct"), VersionTwelve);

        // 分母缺省值单源读取：从 ForgeStatVocabulary 取该 wire 的 Denominator（与 BindIntegralDenominators 的缺省值同一份）。
        // 找不到条目/无分母 ⇒ 抛异常（编译期 fail-closed：词表改 wire 名时测试立刻红，而不是静默迁移成错数）。
        public static float StatDenominatorDefault(string wire)
        {
            var all = ForgeStatVocabulary.All;
            for (int i = 0; i < all.Count; i++)
            {
                var entry = all[i];
                if (entry == null) continue;
                if (!string.Equals(entry.Wire, wire, StringComparison.Ordinal)) continue;
                if (!entry.Denominator.HasValue)
                    throw new InvalidOperationException("ForgeStatVocabulary 条目缺 Denominator：" + wire);
                return entry.Denominator.Value;
            }
            throw new InvalidOperationException("ForgeStatVocabulary 找不到 wire：" + wire);
        }

        // 第 7 版：武魂真身默认时长 25s -> 300s（需求 truebody-v1 §B1/E6，2026-12-07 尘拍板）。
        // **为什么这条不能省**：BepInEx 的 ConfigEntry 只在「键不存在」时写入代码 defaultValue；老玩家 .cfg 里
        // 已经有「真身持续秒数 = 25」，光改 TrueBodyRules.DurationSeconds 对他零效果（B1 等于没实现）。
        // 语义保持既有口径：只有**恰好等于旧出厂值 25** 的才迁到 300；玩家自定义过（例如 45）一律原样保留；
        // 版本 >= 7 的 cfg 幂等跳过（ShouldEvaluateRule(stored, 7) 恒 false）。
        // 新值引用 TrueBodyRules.DurationSeconds，与宿主 BindRule 默认值同一份真源（禁另抄字面量）。
        public static readonly FloatDefaultRule TrueBodyDuration =
            new FloatDefaultRule("武魂.真身持续秒数", 25f, TrueBodyRules.DurationSeconds, VersionSeven);

        // 第 9 版（2026-12-17 尘拍板 · S17 生态批）：改两个既有键的出厂默认值。
        // **为什么必须升版 + 加规则**：BepInEx 只在键不存在时写代码默认值；老玩家 .cfg 里已经写着
        // 精英怪概率=0.08 / 年份随机偏向=2.2，光改绑定默认值对他零效果。
        // 语义保持既有口径：只有**恰好等于旧出厂值**（浮点容差 1e-4）的才迁到新默认；
        // 玩家自定义过（例如 0.05 / 2.5）一律原样保留；版本 >= 9 的 cfg 幂等跳过。
        // 新值引用 MonsterScalingRules.DefaultEliteChance / DefaultYearSkew，与宿主 BindRule 默认值同一份真源。
        // 注：本单同时新增的「怪物年份.年份体型上限」是全新键（老 cfg 不存在）⇒ 不进本表。
        public static readonly FloatDefaultRule EliteChance =
            new FloatDefaultRule("魂环.精英怪概率", 0.08f, MonsterScalingRules.DefaultEliteChance, VersionNine);
        public static readonly FloatDefaultRule YearSkew =
            new FloatDefaultRule("怪物年份.年份随机偏向", 2.2f, MonsterScalingRules.DefaultYearSkew, VersionNine);

        // 第 10 版（2026-12-17 尘拍板 · S19 生态二批）：地区年份下限重构——除青青草原外，
        // 普通档下限 = 上一地区普通档上限（青青草原 10-400 不变；海洋沿平原 12000-20000）。
        // **为什么必须升版 + 加规则**：BepInEx 只在键不存在时写代码默认值；老玩家 .cfg 里已写着旧区间，
        // 光改 MonsterScalingRules.Default*Range 对他零效果（永远跑旧区间）。
        // 语义保持既有口径：只有**恰好等于旧出厂串**（Trim 后 Ordinal 全等）的才迁到新默认；
        // 玩家自定义过的区间一律原样保留；版本 >= 10 的 cfg 幂等跳过。
        // 新值一律引用 MonsterScalingRules.DefaultXxxRange 常量（禁另抄字面量）。
        // 旧串 = v4 波次后的出厂默认（即 v4 规则的 CurrentValue 当时值；极北另有 v2/v4 两条更老规则）。
        // 注：青青草原本波未改默认值，不设 v10 规则。
        public static readonly StringDefaultRule BlackForestV10 =
            new StringDefaultRule("怪物年份.黑森林", "100-1200,1500-2500", MonsterScalingRules.DefaultBlackForestRange, VersionTen);
        public static readonly StringDefaultRule SwampV10 =
            new StringDefaultRule("怪物年份.沼泽", "100-4000,5000-8000", MonsterScalingRules.DefaultSwampRange, VersionTen);
        public static readonly StringDefaultRule MountainV10 =
            new StringDefaultRule("怪物年份.高山", "100-12000,15000-25000", MonsterScalingRules.DefaultMountainRange, VersionTen);
        public static readonly StringDefaultRule PlainsV10 =
            new StringDefaultRule("怪物年份.平原", "100-20000,25000-45000", MonsterScalingRules.DefaultPlainsRange, VersionTen);
        public static readonly StringDefaultRule MistlandsV10 =
            new StringDefaultRule("怪物年份.迷雾之地", "100-80000,90000-150000", MonsterScalingRules.DefaultMistlandsRange, VersionTen);
        public static readonly StringDefaultRule AshlandsV10 =
            new StringDefaultRule("怪物年份.灰烬之地", "100-300000,350000-600000", MonsterScalingRules.DefaultAshlandsRange, VersionTen);
        public static readonly StringDefaultRule DeepNorthV10 =
            new StringDefaultRule("怪物年份.极北之地", "100-450000,500000-1500000", MonsterScalingRules.DefaultDeepNorthRange, VersionTen);
        public static readonly StringDefaultRule OceanV10 =
            new StringDefaultRule("怪物年份.海洋", "100-20000,25000-35000", MonsterScalingRules.DefaultOceanRange, VersionTen);

        // 第 8 版：食物/箭矢快捷默认键 F1~F6 -> Alt+1~6（2026-12-16 尘直接要求）。
        // **为什么这条不能省**：BepInEx 只在键不存在时写代码默认值；老玩家 .cfg 里已经写着「食物快捷1 = F1」等六项，
        // 光改宿主的 new KeyboardShortcut 默认值对他零效果（仍停在 F1~F6，还继续与 ConfigurationManager 的 F1 撞键）。
        // 语义保持既有口径：只有**恰好等于旧出厂值（单键 F1~F6、无任何修饰键）**的条目才迁到新组合键；
        // 玩家自定义过（改成别的单键 / 带修饰键的组合键）一律原样保留；版本 >= 8 的 cfg 幂等跳过。
        // 新值（主键名 + 修饰键名）同时是宿主 BindLocal 的默认值真源（禁在绑定处另抄一份 KeyCode）。
        public static readonly ShortcutDefaultRule FoodQuick1 =
            new ShortcutDefaultRule("按键.食物快捷1", "F1", "Alpha1", "LeftAlt", VersionEight);
        public static readonly ShortcutDefaultRule FoodQuick2 =
            new ShortcutDefaultRule("按键.食物快捷2", "F2", "Alpha2", "LeftAlt", VersionEight);
        public static readonly ShortcutDefaultRule FoodQuick3 =
            new ShortcutDefaultRule("按键.食物快捷3", "F3", "Alpha3", "LeftAlt", VersionEight);
        public static readonly ShortcutDefaultRule ArrowQuick1 =
            new ShortcutDefaultRule("按键.箭矢快捷1", "F4", "Alpha4", "LeftAlt", VersionEight);
        public static readonly ShortcutDefaultRule ArrowQuick2 =
            new ShortcutDefaultRule("按键.箭矢快捷2", "F5", "Alpha5", "LeftAlt", VersionEight);
        public static readonly ShortcutDefaultRule ArrowQuick3 =
            new ShortcutDefaultRule("按键.箭矢快捷3", "F6", "Alpha6", "LeftAlt", VersionEight);

        // 只读规则清单：宿主按顺序逐项迁移，测试据此断言「表里每一条都真的改值了」
        // 顺序约定：先旧版本规则、后新版本规则（同键多条时旧版在前，便于日志阅读）
        public static readonly IReadOnlyList<StringDefaultRule> StringRules =
            new ReadOnlyCollection<StringDefaultRule>(new[] { DeepNorth, BlackForest, Swamp, Mountain, Plains, Mistlands, Ashlands, DeepNorthV4, Ocean, RingCaps, AffixTiers,
                BlackForestV10, SwampV10, MountainV10, PlainsV10, MistlandsV10, AshlandsV10, DeepNorthV10, OceanV10 });

        public static readonly IReadOnlyList<FloatDefaultRule> FloatRules =
            new ReadOnlyCollection<FloatDefaultRule>(new[] { XpKillBase, XpCurveBase, XpCurvePow, SpiritBase, SpiritPerLevel, SpiritRegen, YearMulStepPct, YearMulMaxPct, SpiritRegenPerLevel, SpiritRegenPerRing, TrueBodyDuration, EliteChance, YearSkew, SpiritRegenPerLevelV11,
                IntegralBasicScore, IntegralNormalYearBase, IntegralDenomResAllPct, IntegralDenomPhysResPct, IntegralDenomCritChancePct, IntegralDenomAttackSpeedPct });

        public static readonly IReadOnlyList<IntDefaultRule> IntRules =
            new ReadOnlyCollection<IntDefaultRule>(new[] { AffixMax, SummonsPerPlayerV13, MaxEntityTotalV13, TeleportRequestsPerWindowV13 });

        public static readonly IReadOnlyList<ShortcutDefaultRule> ShortcutRules =
            new ReadOnlyCollection<ShortcutDefaultRule>(new[] { FoodQuick1, FoodQuick2, FoodQuick3, ArrowQuick1, ArrowQuick2, ArrowQuick3 });

        // 规则总条数（日志汇报 "migrated n/<RuleCount>" 用；当前 = 19 条 String + 20 条 Float + 4 条 Int + 6 条 Shortcut = 49）
        public static int RuleCount => StringRules.Count + FloatRules.Count + IntRules.Count + ShortcutRules.Count;

        /// <summary>
        /// 规则表覆盖的**不同 cfg 键**数（同一键有多条历史规则时只计一次；当前 = 39）。
        /// <para><b>为何宿主日志的分母用它而不是 <see cref="RuleCount"/></b>（T4-a R1 台账修正）：
        /// <c>怪物年份.极北之地</c> 有两条规则（<see cref="DeepNorth"/> 认 v0.90.0 旧串 / <see cref="DeepNorthV4"/> 认 v2 中间态），
        /// 两条旧串**互斥**——同一个键在单次启动里最多只能命中其中一条。所以用规则条数当分母时
        /// 满打满算也只能到 22/23，那个 1 永远差一个，“100%”永远不可能出现，日志读起来像有漏项。
        /// 判据分工：**接线完整度**看 <see cref="RuleCount"/>（每条规则都必须接到宿主，有源码锁），
        /// **本次迁移完成度**看本属性（每个可改写的键都改写了吗）。</para>
        /// </summary>
        public static int DistinctKeyCount
        {
            get
            {
                var keys = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < StringRules.Count; i++) keys.Add(StringRules[i].Key);
                for (int i = 0; i < FloatRules.Count; i++) keys.Add(FloatRules[i].Key);
                for (int i = 0; i < IntRules.Count; i++) keys.Add(IntRules[i].Key);
                for (int i = 0; i < ShortcutRules.Count; i++) keys.Add(ShortcutRules[i].Key);
                return keys.Count;
            }
        }

        // 是否还需要评估迁移：只有比当前版本旧的 cfg 才评估
        public static bool ShouldMigrate(int storedVersion)
        {
            return storedVersion < CurrentDefaultsVersion;
        }

        // 单条规则是否还需要评估：只有比该规则引入版本旧的 cfg 才评估。
        // v2 -> v3 时第 2 版规则不再复评，避免把玩家后来手动调回的旧值再改一遍。
        public static bool ShouldEvaluateRule(int storedVersion, int introducedInVersion)
        {
            return storedVersion < introducedInVersion;
        }

        // 浮点是否仍是旧默认值：NaN / 无穷一律判为「已自定义」，避免脏值被当成出厂值
        public static bool MatchesLegacyFloat(float currentValue, float legacyValue)
        {
            if (float.IsNaN(currentValue) || float.IsInfinity(currentValue)) return false;
            if (float.IsNaN(legacyValue) || float.IsInfinity(legacyValue)) return false;
            return Math.Abs(currentValue - legacyValue) <= FloatTolerance;
        }

        // 字符串是否仍是旧默认值：Trim 后逐字符比较（区间写法 "5000-80000,90000-150000" 不允许大小写/空格漂移）
        public static bool MatchesLegacyString(string currentValue, string legacyValue)
        {
            string a = (currentValue ?? string.Empty).Trim();
            string b = (legacyValue ?? string.Empty).Trim();
            return string.Equals(a, b, StringComparison.Ordinal);
        }

        // 浮点项迁移判定：版本足够旧且当前值精确等于旧默认值时才返回 true
        public static bool TryMigrateFloatDefault(int storedVersion, float currentValue, float legacyValue, float currentDefaultValue, out float migratedValue)
        {
            migratedValue = currentValue;
            if (!ShouldMigrate(storedVersion)) return false;
            if (!MatchesLegacyFloat(currentValue, legacyValue)) return false;
            migratedValue = currentDefaultValue;
            return true;
        }

        // 字符串项迁移判定：规则同上
        public static bool TryMigrateStringDefault(int storedVersion, string currentValue, string legacyValue, string currentDefaultValue, out string migratedValue)
        {
            migratedValue = currentValue;
            if (!ShouldMigrate(storedVersion)) return false;
            if (!MatchesLegacyString(currentValue, legacyValue)) return false;
            migratedValue = currentDefaultValue;
            return true;
        }

        // 快捷键是否仍是旧出厂值：旧默认全是**无修饰键的单键**（F1~F6）⇒ 只要当前带任何修饰键（哪怕是 Ctrl+F1）
        // 就视为玩家自定义组合键，绝不改写；主键名 Trim 后 Ordinal 全等才算命中（大小写/拼写漂移不算出厂值）。
        public static bool MatchesLegacyShortcut(string currentMainKey, int declaredModifierCount, ShortcutDefaultRule rule)
        {
            if (rule == null) return false;
            if (declaredModifierCount != 0) return false;
            return string.Equals((currentMainKey ?? string.Empty).Trim(), rule.LegacyMainKey, StringComparison.Ordinal);
        }

        // 规则表驱动的便捷入口（宿主按条目调用，避免把旧/新默认值再抄一遍到宿主）
        // 版本闸门按规则自己的引入版本判定，因此新增第 N 版规则不影响第 N-1 版规则的行为。
        public static bool TryMigrate(int storedVersion, FloatDefaultRule rule, float currentValue, out float migratedValue)
        {
            migratedValue = currentValue;
            if (rule == null) return false;
            if (!ShouldEvaluateRule(storedVersion, rule.IntroducedInVersion)) return false;
            if (!MatchesLegacyFloat(currentValue, rule.LegacyValue)) return false;
            migratedValue = rule.CurrentValue;
            return true;
        }

        public static bool TryMigrate(int storedVersion, StringDefaultRule rule, string currentValue, out string migratedValue)
        {
            migratedValue = currentValue;
            if (rule == null) return false;
            if (!ShouldEvaluateRule(storedVersion, rule.IntroducedInVersion)) return false;
            if (!MatchesLegacyString(currentValue, rule.LegacyValue)) return false;
            migratedValue = rule.CurrentValue;
            return true;
        }

        public static bool TryMigrate(int storedVersion, IntDefaultRule rule, int currentValue, out int migratedValue)
        {
            migratedValue = currentValue;
            if (rule == null) return false;
            if (!ShouldEvaluateRule(storedVersion, rule.IntroducedInVersion)) return false;
            // int 键无文本往返误差，直接相等比对（不是旧出厂值就当玩家自定义）
            if (currentValue != rule.LegacyValue) return false;
            migratedValue = rule.CurrentValue;
            return true;
        }

        // 快捷键项迁移判定：版本足够旧且当前仍是旧出厂单键（无修饰键）才输出新主键 + 新修饰键
        public static bool TryMigrate(int storedVersion, ShortcutDefaultRule rule, string currentMainKey, int declaredModifierCount,
            out string migratedMainKey, out string migratedModifier)
        {
            migratedMainKey = currentMainKey;
            migratedModifier = null;
            if (rule == null) return false;
            if (!ShouldEvaluateRule(storedVersion, rule.IntroducedInVersion)) return false;
            if (!MatchesLegacyShortcut(currentMainKey, declaredModifierCount, rule)) return false;
            migratedMainKey = rule.CurrentMainKey;
            migratedModifier = rule.CurrentModifier;
            return true;
        }

        // 日志用的数值文本：InvariantCulture + 最多 5 位小数，避免不同系统区域把 0.9 写成 0,9
        public static string FormatValue(float value)
        {
            return value.ToString("0.#####", CultureInfo.InvariantCulture);
        }

        // 魂环吸收上限数组 -> cfg 文本（"423,764,...,1500000"）：迁移目标串与宿主 BindRule 默认串共用此函数，
        // 保证第 9 槽上限只有 SoulProgression.DefaultRingCaps 一份真源（InvariantCulture，不带空格）
        public static string FormatRingCaps(int[] caps)
        {
            if (caps == null || caps.Length == 0) return string.Empty;
            string[] parts = new string[caps.Length];
            for (int i = 0; i < caps.Length; i++) parts[i] = caps[i].ToString(CultureInfo.InvariantCulture);
            return string.Join(",", parts);
        }
    }

    // 浮点型默认值迁移规则（v0.90.0 旧默认值 -> M2 新默认值）
    public sealed class FloatDefaultRule
    {
        public FloatDefaultRule(string key, float legacyValue, float currentValue, int introducedInVersion)
        {
            Key = key ?? string.Empty;
            LegacyValue = legacyValue;
            CurrentValue = currentValue;
            IntroducedInVersion = introducedInVersion;
        }

        // 全文键（"成长.升级经验基数"），用于日志定位
        public string Key { get; }

        // 该规则从哪一版迁移开始生效（更老的 cfg 才评估）
        public int IntroducedInVersion { get; }

        public float LegacyValue { get; }

        public float CurrentValue { get; }

        public string LegacyText => ConfigDefaultMigrationRules.FormatValue(LegacyValue);

        public string CurrentText => ConfigDefaultMigrationRules.FormatValue(CurrentValue);
    }

    // 整数型默认值迁移规则（int cfg 键，如 [词缀] 最大词缀数 6 -> 7）
    public sealed class IntDefaultRule
    {
        public IntDefaultRule(string key, int legacyValue, int currentValue, int introducedInVersion)
        {
            Key = key ?? string.Empty;
            LegacyValue = legacyValue;
            CurrentValue = currentValue;
            IntroducedInVersion = introducedInVersion;
        }

        // 全文键（"词缀.最大词缀数"），用于日志定位
        public string Key { get; }

        // 该规则从哪一版迁移开始生效（更老的 cfg 才评估）
        public int IntroducedInVersion { get; }

        public int LegacyValue { get; }

        public int CurrentValue { get; }

        public string LegacyText => LegacyValue.ToString(CultureInfo.InvariantCulture);

        public string CurrentText => CurrentValue.ToString(CultureInfo.InvariantCulture);
    }

    // 快捷键型默认值迁移规则（cfg 里存成 KeyboardShortcut，如旧默认 F1 -> 新默认 Alpha1 + LeftAlt）：
    // 旧默认一律是「无修饰键的单键」；新默认 = 主键名 + 单个修饰键名（KeyCode 名，与 BepInEx 序列化同口径）。
    public sealed class ShortcutDefaultRule
    {
        public ShortcutDefaultRule(string key, string legacyMainKey, string currentMainKey, string currentModifier, int introducedInVersion)
        {
            Key = key ?? string.Empty;
            LegacyMainKey = legacyMainKey ?? string.Empty;
            CurrentMainKey = currentMainKey ?? string.Empty;
            CurrentModifier = currentModifier ?? string.Empty;
            IntroducedInVersion = introducedInVersion;
        }

        public string Key { get; }

        public int IntroducedInVersion { get; }

        public string LegacyMainKey { get; }

        public string CurrentMainKey { get; }

        public string CurrentModifier { get; }

        public string LegacyText => LegacyMainKey;

        // 与 BepInEx KeyboardShortcut.Serialize 同序：主键在前、修饰键在后，用 " + " 连接
        public string CurrentText => CurrentMainKey + " + " + CurrentModifier;
    }

    // 字符串型默认值迁移规则（生态年份区间这类 "普通min-max,精英min-max" 文本）
    public sealed class StringDefaultRule
    {
        public StringDefaultRule(string key, string legacyValue, string currentValue, int introducedInVersion)
        {
            Key = key ?? string.Empty;
            LegacyValue = legacyValue ?? string.Empty;
            CurrentValue = currentValue ?? string.Empty;
            IntroducedInVersion = introducedInVersion;
        }

        public string Key { get; }

        // 该规则从哪一版迁移开始生效（更老的 cfg 才评估）
        public int IntroducedInVersion { get; }

        public string LegacyValue { get; }

        public string CurrentValue { get; }

        public string LegacyText => LegacyValue;

        public string CurrentText => CurrentValue;
    }
}
