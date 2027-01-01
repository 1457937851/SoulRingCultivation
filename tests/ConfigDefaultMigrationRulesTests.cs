using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // 一次性默认值迁移规则：老 cfg 里「仍是旧默认值」的键升级，玩家自定义过的值绝不动，迁移完成后幂等
    // [Collection]：本类会调 Affix.CountForYear（共享 Affix 的静态档位缓存 + WarningSink），必须与 AffixTests（同为 StaticRuntimeState 集合）
    // 串行跑，否则并行插队会让 AffixTests 的「同一坏串只告警一次」断言偶发变红（G2/N5 竞态；与 SkillTrueBodyVariantRegistry 同族）。
    [Collection("StaticRuntimeState")]
    public sealed class ConfigDefaultMigrationRulesTests
    {
        // 规则表画像：键名、旧默认值文本、当前新默认值文本逐条钉死（改默认值必须走这里，防止悄悄漂移）
        [Fact]
        public void RuleTable_MatchesDocumentedLegacyAndCurrentDefaults()
        {
            string[] expected =
            {
                "怪物年份.极北之地=" + "5000-80000,90000-150000" + "->" + MonsterScalingRules.DefaultDeepNorthRange,
                "怪物年份.黑森林=" + "50-1200,1500-2500" + "->" + MonsterScalingRules.DefaultBlackForestRange,
                "怪物年份.沼泽=" + "200-4000,5000-8000" + "->" + MonsterScalingRules.DefaultSwampRange,
                "怪物年份.高山=" + "500-12000,15000-25000" + "->" + MonsterScalingRules.DefaultMountainRange,
                "怪物年份.平原=" + "1000-20000,25000-45000" + "->" + MonsterScalingRules.DefaultPlainsRange,
                "怪物年份.迷雾之地=" + "5000-80000,90000-150000" + "->" + MonsterScalingRules.DefaultMistlandsRange,
                "怪物年份.灰烬之地=" + "20000-300000,350000-600000" + "->" + MonsterScalingRules.DefaultAshlandsRange,
                // 极北同键两条规则：v2 认 v0.90.0 旧串，v4 认 v2 迁移后的中间态
                "怪物年份.极北之地=" + "50000-450000,500000-990000" + "->" + MonsterScalingRules.DefaultDeepNorthRange,
                "怪物年份.海洋=" + "1000-20000,25000-35000" + "->" + MonsterScalingRules.DefaultOceanRange,
                "魂环.各槽吸收上限=" + "423,764,1760,5000,12000,20000,50000,80000,100000" + "->" + "423,764,1760,5000,12000,20000,50000,80000,1500000",
                // 第 5 版（词缀扩 6 档）：旧 5 段出厂串 -> 新 6 段
                "词缀.各档词缀数量=" + "0-1,1-2,2-3,3-4,4-5" + "->" + Affix.DefaultTierSpec,
                // 第 10 版（2026-12-17 尘拍板 · S19 生态二批）：八大生态普通档下限重构（下限 = 上一地区上限）
                "怪物年份.黑森林=" + "100-1200,1500-2500" + "->" + MonsterScalingRules.DefaultBlackForestRange,
                "怪物年份.沼泽=" + "100-4000,5000-8000" + "->" + MonsterScalingRules.DefaultSwampRange,
                "怪物年份.高山=" + "100-12000,15000-25000" + "->" + MonsterScalingRules.DefaultMountainRange,
                "怪物年份.平原=" + "100-20000,25000-45000" + "->" + MonsterScalingRules.DefaultPlainsRange,
                "怪物年份.迷雾之地=" + "100-80000,90000-150000" + "->" + MonsterScalingRules.DefaultMistlandsRange,
                "怪物年份.灰烬之地=" + "100-300000,350000-600000" + "->" + MonsterScalingRules.DefaultAshlandsRange,
                "怪物年份.极北之地=" + "100-450000,500000-1500000" + "->" + MonsterScalingRules.DefaultDeepNorthRange,
                "怪物年份.海洋=" + "100-20000,25000-35000" + "->" + MonsterScalingRules.DefaultOceanRange,
                "成长.击杀基础经验=" + "10" + "->" + "30",
                "成长.升级经验基数=" + "80" + "->" + "320",
                "成长.升级经验指数=" + "1.35" + "->" + "0.9",
                "魂力.基础上限=" + "50" + "->" + "80",
                "魂力.每级上限=" + "2" + "->" + "2.5",
                "魂力.每秒回复=" + "2" + "->" + "3",
                "魂技.年限倍率步长=" + "10" + "->" + "15",
                "魂技.年限倍率上限=" + "100" + "->" + "60",
                // 第 6 版（降回复方案 B）：每级 0.04 -> 0.015、每环 0.10 -> 0.04（新值取 SpiritRules 常量）
                "魂力.每级回复加成=" + "0.04" + "->" + ConfigDefaultMigrationRules.FormatValue(SpiritRules.DefaultRegenPerLevel),
                "魂力.每环回复加成=" + "0.1" + "->" + ConfigDefaultMigrationRules.FormatValue(SpiritRules.DefaultRegenPerRing),
                // 第 7 版（需求 truebody-v1 §B1/E6）：武魂真身默认时长 25 -> 300（新值取 TrueBodyRules.DurationSeconds）
                "武魂.真身持续秒数=" + "25" + "->" + ConfigDefaultMigrationRules.FormatValue(TrueBodyRules.DurationSeconds),
                // 第 9 版（2026-12-17 尘拍板 · S17 生态批）：精英怪概率 0.08 -> 0.01、年份随机偏向 2.2 -> 3.0
                "魂环.精英怪概率=" + "0.08" + "->" + ConfigDefaultMigrationRules.FormatValue(MonsterScalingRules.DefaultEliteChance),
                "怪物年份.年份随机偏向=" + "2.2" + "->" + ConfigDefaultMigrationRules.FormatValue(MonsterScalingRules.DefaultYearSkew),
                // 第 11 版（2026-12-17 尘批准 · F9 · D21 魂力回速①）：每级回复加成 0.015 -> 0.005
                "魂力.每级回复加成=" + "0.015" + "->" + ConfigDefaultMigrationRules.FormatValue(SpiritRules.DefaultRegenPerLevel),
                // 第 12 版（2026-12-22 尘拍板 · 魂技工坊积分再平衡批）：6 个积分键旧出厂默认 -> 新默认（新值引用真源常量）
                "治理-积分额度." + SkillIntegralQuotaValues.KeyBasicScore + "=" + "20" + "->" + ConfigDefaultMigrationRules.FormatValue(SkillIntegralRates.BasicScore),
                "治理-积分额度." + SkillIntegralQuotaValues.KeyNormalYearQuotaBase + "=" + "3.4" + "->" + ConfigDefaultMigrationRules.FormatValue(SkillIntegralRates.NormalYearQuotaBase),
                "治理-积分分母.res_all_pct=" + "40" + "->" + ConfigDefaultMigrationRules.FormatValue(ConfigDefaultMigrationRules.StatDenominatorDefault("res_all_pct")),
                "治理-积分分母.phys_res_pct=" + "40" + "->" + ConfigDefaultMigrationRules.FormatValue(ConfigDefaultMigrationRules.StatDenominatorDefault("phys_res_pct")),
                "治理-积分分母.crit_chance_pct=" + "10" + "->" + ConfigDefaultMigrationRules.FormatValue(ConfigDefaultMigrationRules.StatDenominatorDefault("crit_chance_pct")),
                "治理-积分分母.attack_speed_pct=" + "40" + "->" + ConfigDefaultMigrationRules.FormatValue(ConfigDefaultMigrationRules.StatDenominatorDefault("attack_speed_pct")),
                // 第 5 版（词缀扩 6 档）：旧 5 段出厂串 -> 新 6 段；总数帽 6 -> 7
                "词缀.最大词缀数=" + "6" + "->" + "7",
                // 第 13 版（mp-client-restrict-relax，2026-12-31）：客机限制放宽批 3 个 Int 默认值
                "治理-参数钳制.召唤合计上限=" + "6" + "->" + ConfigDefaultMigrationRules.FormatValue(SkillGovernanceLimitValues.Defaults.MaxSummonsPerPlayer),
                "治理-性能预算.每玩家实体合计=" + "16" + "->" + ConfigDefaultMigrationRules.FormatValue(SkillGovernanceLimitValues.Defaults.MaxEntityTotalPerPlayer),
                "治理-传送钳制.请求速率每10秒=" + "3" + "->" + ConfigDefaultMigrationRules.FormatValue(SkillGovernanceLimitValues.Defaults.TeleportRequestsPerWindow),
                // 第 8 版（2026-12-16 尘需求）：食物/箭矢快捷默认键 F1~F6 -> Alt+1~Alt+6（左 Alt 组合）
                "按键.食物快捷1=F1->Alpha1 + LeftAlt",
                "按键.食物快捷2=F2->Alpha2 + LeftAlt",
                "按键.食物快捷3=F3->Alpha3 + LeftAlt",
                "按键.箭矢快捷1=F4->Alpha4 + LeftAlt",
                "按键.箭矢快捷2=F5->Alpha5 + LeftAlt",
                "按键.箭矢快捷3=F6->Alpha6 + LeftAlt",
            };

            string[] actual = ConfigDefaultMigrationRules.StringRules.Select(r => r.Key + "=" + r.LegacyText + "->" + r.CurrentText)
                .Concat(ConfigDefaultMigrationRules.FloatRules.Select(r => r.Key + "=" + r.LegacyText + "->" + r.CurrentText))
                .Concat(ConfigDefaultMigrationRules.IntRules.Select(r => r.Key + "=" + r.LegacyText + "->" + r.CurrentText))
                .Concat(ConfigDefaultMigrationRules.ShortcutRules.Select(r => r.Key + "=" + r.LegacyText + "->" + r.CurrentText))
                .ToArray();

            Assert.Equal(expected, actual);
            // F9（D21 魂力回速①）：新增 v11 Float 规则（魂力.每级回复加成 0.015->0.005）⇒ RuleCount 39->40、Float 13->14
            // 2026-12-22 v12 批：新增 6 条 Float 规则（积分额度 2 + 积分分母 4）⇒ RuleCount 40->46、Float 14->20
            // 2026-12-31 v13 批（mp-client-restrict-relax）：新增 3 条 Int 规则 ⇒ RuleCount 46->49、Int 1->4
            Assert.Equal(49, ConfigDefaultMigrationRules.RuleCount);
            Assert.Equal(19, ConfigDefaultMigrationRules.StringRules.Count);
            Assert.Equal(20, ConfigDefaultMigrationRules.FloatRules.Count);
            Assert.Equal(4, ConfigDefaultMigrationRules.IntRules.Count);
            Assert.Equal(6, ConfigDefaultMigrationRules.ShortcutRules.Count);
        }

        [Fact]
        public void DeepNorthRule_TargetsMonsterScalingDefaultRange()
        {
            Assert.Equal(MonsterScalingRules.DefaultDeepNorthRange, ConfigDefaultMigrationRules.DeepNorth.CurrentValue);
            Assert.Equal("300000-450000,500000-1500000", ConfigDefaultMigrationRules.DeepNorth.CurrentValue);
            // v4/v10 同键规则目标同一当前值，旧串却是不同的历史中间态
            Assert.Equal(MonsterScalingRules.DefaultDeepNorthRange, ConfigDefaultMigrationRules.DeepNorthV4.CurrentValue);
            Assert.NotEqual(ConfigDefaultMigrationRules.DeepNorth.LegacyValue, ConfigDefaultMigrationRules.DeepNorthV4.LegacyValue);
            Assert.Equal(MonsterScalingRules.DefaultDeepNorthRange, ConfigDefaultMigrationRules.DeepNorthV10.CurrentValue);
            Assert.Equal("100-450000,500000-1500000", ConfigDefaultMigrationRules.DeepNorthV10.LegacyValue);
            Assert.NotEqual(ConfigDefaultMigrationRules.DeepNorthV4.LegacyValue, ConfigDefaultMigrationRules.DeepNorthV10.LegacyValue);
            Assert.NotEqual(ConfigDefaultMigrationRules.DeepNorth.LegacyValue, ConfigDefaultMigrationRules.DeepNorthV10.LegacyValue);
        }

        // 波 A 的八条生态规则（青青草原未改动，因此不设规则）+ 环上限规则：新值必须是 MonsterScalingRules / SoulProgression 真源
        [Fact]
        public void VersionFourRules_TargetCoreSingleSources()
        {
            Assert.Equal("怪物年份.黑森林", ConfigDefaultMigrationRules.BlackForest.Key);
            Assert.Equal(MonsterScalingRules.DefaultBlackForestRange, ConfigDefaultMigrationRules.BlackForest.CurrentValue);
            Assert.Equal("怪物年份.沼泽", ConfigDefaultMigrationRules.Swamp.Key);
            Assert.Equal(MonsterScalingRules.DefaultSwampRange, ConfigDefaultMigrationRules.Swamp.CurrentValue);
            Assert.Equal("怪物年份.高山", ConfigDefaultMigrationRules.Mountain.Key);
            Assert.Equal(MonsterScalingRules.DefaultMountainRange, ConfigDefaultMigrationRules.Mountain.CurrentValue);
            Assert.Equal("怪物年份.平原", ConfigDefaultMigrationRules.Plains.Key);
            Assert.Equal(MonsterScalingRules.DefaultPlainsRange, ConfigDefaultMigrationRules.Plains.CurrentValue);
            Assert.Equal("怪物年份.迷雾之地", ConfigDefaultMigrationRules.Mistlands.Key);
            Assert.Equal(MonsterScalingRules.DefaultMistlandsRange, ConfigDefaultMigrationRules.Mistlands.CurrentValue);
            Assert.Equal("怪物年份.灰烬之地", ConfigDefaultMigrationRules.Ashlands.Key);
            Assert.Equal(MonsterScalingRules.DefaultAshlandsRange, ConfigDefaultMigrationRules.Ashlands.CurrentValue);
            Assert.Equal("怪物年份.海洋", ConfigDefaultMigrationRules.Ocean.Key);
            Assert.Equal(MonsterScalingRules.DefaultOceanRange, ConfigDefaultMigrationRules.Ocean.CurrentValue);

            // 青青草原波 A 未动默认值，因此不该有任何规则指向它（否则要么空转、要么误改）
            Assert.DoesNotContain(ConfigDefaultMigrationRules.StringRules, r => r.Key == "怪物年份.青青草原");
            // 规则条数口径：九大生态（v4/v10 两代 + 极北 v2）共 17 条 + 环上限 1 条；第 5 版词缀档位串另 1 条
            Assert.Equal(19, ConfigDefaultMigrationRules.StringRules.Count);
            // 每条规则的键都是「节.键」全形（日志与 cfg 定位一致，不允许裸键）
            Assert.All(ConfigDefaultMigrationRules.StringRules, r => Assert.True(r.Key.IndexOf('.') > 0, r.Key));
        }

        // 环上限规则：旧串 = v0.81.1 基线出厂值，新串必须与 SoulProgression.DefaultRingCaps 逐项同源（第 9 槽 150 万）
        [Fact]
        public void RingCapsRule_TargetsSoulProgressionDefaultRingCaps()
        {
            Assert.Equal("魂环.各槽吸收上限", ConfigDefaultMigrationRules.RingCaps.Key);
            Assert.Equal("423,764,1760,5000,12000,20000,50000,80000,100000", ConfigDefaultMigrationRules.RingCaps.LegacyValue);
            Assert.Equal("423,764,1760,5000,12000,20000,50000,80000,1500000", ConfigDefaultMigrationRules.RingCaps.CurrentValue);

            int[] parsed = SoulProgression.ParseCaps(ConfigDefaultMigrationRules.RingCaps.CurrentValue);
            Assert.Equal(SoulProgression.DefaultRingCaps, parsed);
            Assert.Equal(1500000, parsed[8]);
            // 串生成器与 ParseCaps 往返一致（禁手写逗号分隔串）
            Assert.Equal(ConfigDefaultMigrationRules.RingCaps.CurrentValue, ConfigDefaultMigrationRules.FormatRingCaps(SoulProgression.DefaultRingCaps));
            Assert.Equal("", ConfigDefaultMigrationRules.FormatRingCaps(null));
        }

        // 每条规则的新旧默认值必须真的不同，否则这条规则是空转
        [Fact]
        public void EveryRule_ActuallyChangesItsDefault()
        {
            Assert.All(ConfigDefaultMigrationRules.FloatRules, rule =>
                Assert.True(Math.Abs(rule.CurrentValue - rule.LegacyValue) > ConfigDefaultMigrationRules.FloatTolerance, rule.Key));
            Assert.All(ConfigDefaultMigrationRules.StringRules, rule =>
                Assert.NotEqual(rule.LegacyValue, rule.CurrentValue));
            Assert.All(ConfigDefaultMigrationRules.IntRules, rule =>
                Assert.NotEqual(rule.LegacyValue, rule.CurrentValue));
            Assert.All(ConfigDefaultMigrationRules.ShortcutRules, rule =>
            {
                // 旧默认必须是无修饰键单键；新默认主键必须变了且带一个非空修饰键，否则迁移是空转
                Assert.False(string.IsNullOrEmpty(rule.LegacyMainKey), rule.Key);
                Assert.NotEqual(rule.LegacyMainKey, rule.CurrentMainKey);
                Assert.False(string.IsNullOrEmpty(rule.CurrentModifier), rule.Key);
            });
        }

        // 版本闸门：只有比当前迁移版本旧的 cfg 才评估（0 = 全新 cfg 或从未迁移过的老 cfg）
        [Theory]
        [InlineData(int.MinValue, true)]
        [InlineData(-1, true)]
        [InlineData(0, true)]
        [InlineData(1, true)]
        [InlineData(2, true)]     // v2 cfg 仍需升级第 3 版年份倍率两项、第 4 版十项、第 5 版词缀两项
        [InlineData(3, true)]     // v3 cfg 仍需升级第 4 版十项（波 A）与第 5 版词缀两项
        [InlineData(4, true)]     // v4 cfg 仍需升级第 5 版词缀两项（词缀扩 6 档）
        [InlineData(5, true)]     // v5 cfg 仍需升级第 6 版降回复两项（0.04 -> 0.015 / 0.10 -> 0.04）
        [InlineData(6, true)]     // v6 cfg 仍需升级第 7 版真身默认时长（25 -> 300）
        [InlineData(7, true)]     // v7 cfg 仍需升级第 8 版食物/箭矢快捷默认键（F1~F6 -> Alt+1~Alt+6）
        [InlineData(8, true)]     // v8 cfg 仍需升级第 9 版精英概率/年份偏向（S17 生态批）
        [InlineData(9, true)]     // v9 cfg 仍需升级第 10 版生态区间（S19 生态二批）
        [InlineData(10, true)]    // v10 cfg 仍需升级第 11 版每级回复加成（F9 · D21 魂力回速①）
        [InlineData(11, true)]    // v11 cfg 仍需升级第 12 版 6 个积分键（2026-12-22 积分再平衡）
        [InlineData(12, true)]    // v12 cfg 仍需升级第 13 版 3 个 Int 默认值（2026-12-31 mp-client-restrict-relax）
        [InlineData(13, false)]
        [InlineData(int.MaxValue, false)]
        public void ShouldMigrate_OnlyAcceptsOlderStoredVersions(int storedVersion, bool expected)
        {
            Assert.Equal(expected, ConfigDefaultMigrationRules.ShouldMigrate(storedVersion));
        }

        // 验收点 1：v0.90.0 老 cfg（version 0）里的旧默认值必须全部升级为当前新默认值（字符串规则逐条跑）
        [Fact]
        public void LegacyDefaults_AreAllUpgraded_WhenStoredVersionIsOlder()
        {
            foreach (var rule in ConfigDefaultMigrationRules.FloatRules)
            {
                float migratedValue;
                Assert.True(ConfigDefaultMigrationRules.TryMigrate(0, rule, rule.LegacyValue, out migratedValue), rule.Key);
                Assert.Equal(rule.CurrentValue, migratedValue, 4);
            }

            foreach (var rule in ConfigDefaultMigrationRules.StringRules)
            {
                string migratedText;
                Assert.True(ConfigDefaultMigrationRules.TryMigrate(0, rule, rule.LegacyValue, out migratedText), rule.Key);
                Assert.Equal(rule.CurrentValue, migratedText);
            }

            foreach (var rule in ConfigDefaultMigrationRules.IntRules)
            {
                int migratedValue;
                Assert.True(ConfigDefaultMigrationRules.TryMigrate(0, rule, rule.LegacyValue, out migratedValue), rule.Key);
                Assert.Equal(rule.CurrentValue, migratedValue);
            }
        }

        // 第 3 版边界：v2 cfg 只评估第 3 版新增的两项，绝不再碰第 2 版的旧默认值
        [Fact]
        public void VersionTwoConfig_OnlyMigratesTheVersionThreeRules()
        {
            float migratedValue;

            // 第 2 版规则：即使文件里恰好是旧默认值也不再改写（它们在第 2 版里已经被评估过）
            Assert.False(ConfigDefaultMigrationRules.TryMigrate(2, ConfigDefaultMigrationRules.XpKillBase, 10f, out migratedValue));
            Assert.Equal(10f, migratedValue, 4);
            Assert.False(ConfigDefaultMigrationRules.TryMigrate(2, ConfigDefaultMigrationRules.XpCurveBase, 80f, out migratedValue));
            Assert.Equal(80f, migratedValue, 4);

            // 第 3 版规则：v2 cfg 必须升级
            Assert.True(ConfigDefaultMigrationRules.TryMigrate(2, ConfigDefaultMigrationRules.YearMulStepPct, 10f, out migratedValue));
            Assert.Equal(15f, migratedValue, 4);
            Assert.True(ConfigDefaultMigrationRules.TryMigrate(2, ConfigDefaultMigrationRules.YearMulMaxPct, 100f, out migratedValue));
            Assert.Equal(60f, migratedValue, 4);
        }

        // 第 4 版边界：v3 cfg 只评估第 4 版新增的十项，绝不再碰第 2/3 版的旧默认值
        [Fact]
        public void VersionThreeConfig_OnlyMigratesTheVersionFourRules()
        {
            float migratedValue;

            // 第 2/3 版规则：v3 cfg 里早已评估过，即使值恰好是旧默认值也不再改写
            Assert.False(ConfigDefaultMigrationRules.TryMigrate(3, ConfigDefaultMigrationRules.XpKillBase, 10f, out migratedValue));
            Assert.Equal(10f, migratedValue, 4);
            Assert.False(ConfigDefaultMigrationRules.TryMigrate(3, ConfigDefaultMigrationRules.YearMulStepPct, 10f, out migratedValue));
            Assert.Equal(10f, migratedValue, 4);
            Assert.False(ConfigDefaultMigrationRules.TryMigrate(3, ConfigDefaultMigrationRules.YearMulMaxPct, 100f, out migratedValue));
            Assert.Equal(100f, migratedValue, 4);

            // 第 4 版规则：v3 cfg 必须升级（全部 10 条）
            Assert.All(ConfigDefaultMigrationRules.StringRules.Where(r => r.IntroducedInVersion == ConfigDefaultMigrationRules.VersionFour), rule =>
            {
                string migratedText;
                Assert.True(ConfigDefaultMigrationRules.TryMigrate(3, rule, rule.LegacyValue, out migratedText), rule.Key);
                Assert.Equal(rule.CurrentValue, migratedText);
            });

            // v2 那条极北规则在 v3 cfg 上不得再动（它的旧串即使被玩家手改回去也不该重升）
            string deepNorthV2Text;
            Assert.False(ConfigDefaultMigrationRules.TryMigrate(3, ConfigDefaultMigrationRules.DeepNorth, ConfigDefaultMigrationRules.DeepNorth.LegacyValue, out deepNorthV2Text));
            Assert.Equal(ConfigDefaultMigrationRules.DeepNorth.LegacyValue, deepNorthV2Text);
        }

        // 真实升级路径：本机实机 v3 cfg（[极北] 50000-450000,500000-990000 + [魂环] …,80000,100000）→ 九键/十规则全升
        [Fact]
        public void VersionThreeCfg_UpgradesAllVersionFourKeys()
        {
            var stored = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { "怪物年份.黑森林", "50-1200,1500-2500" },
                { "怪物年份.沼泽", "200-4000,5000-8000" },
                { "怪物年份.高山", "500-12000,15000-25000" },
                { "怪物年份.平原", "1000-20000,25000-45000" },
                { "怪物年份.迷雾之地", "5000-80000,90000-150000" },
                { "怪物年份.灰烬之地", "20000-300000,350000-600000" },
                { "怪物年份.极北之地", "50000-450000,500000-990000" },
                { "怪物年份.海洋", "1000-20000,25000-35000" },
                { "魂环.各槽吸收上限", "423,764,1760,5000,12000,20000,50000,80000,100000" },
            };

            int migratedCount = 0;
            foreach (var rule in ConfigDefaultMigrationRules.StringRules)
            {
                string current;
                if (!stored.TryGetValue(rule.Key, out current)) continue;
                string migratedText;
                if (!ConfigDefaultMigrationRules.TryMigrate(3, rule, current, out migratedText)) continue;
                stored[rule.Key] = migratedText;
                migratedCount++;
            }

            Assert.Equal(9, migratedCount);
            Assert.Equal(MonsterScalingRules.DefaultBlackForestRange, stored["怪物年份.黑森林"]);
            Assert.Equal(MonsterScalingRules.DefaultSwampRange, stored["怪物年份.沼泽"]);
            Assert.Equal(MonsterScalingRules.DefaultMountainRange, stored["怪物年份.高山"]);
            Assert.Equal(MonsterScalingRules.DefaultPlainsRange, stored["怪物年份.平原"]);
            Assert.Equal(MonsterScalingRules.DefaultMistlandsRange, stored["怪物年份.迷雾之地"]);
            Assert.Equal(MonsterScalingRules.DefaultAshlandsRange, stored["怪物年份.灰烬之地"]);
            Assert.Equal("300000-450000,500000-1500000", stored["怪物年份.极北之地"]);
            Assert.Equal(MonsterScalingRules.DefaultOceanRange, stored["怪物年份.海洋"]);
            Assert.Equal(ConfigDefaultMigrationRules.FormatRingCaps(SoulProgression.DefaultRingCaps), stored["魂环.各槽吸收上限"]);
            // 百万年环从此可吸：第 9 槽上限 = 1500000 ≥ 极北精英上限 1500000
            Assert.Equal(1500000, SoulProgression.CapForSlot(9, SoulProgression.ParseCaps(stored["魂环.各槽吸收上限"])));
        }

        // v3 cfg 里玩家自己改过的生态区间/环上限绝不被覆盖
        [Fact]
        public void VersionThreeCfg_KeepsPlayerCustomizedRanges()
        {
            string migratedText;
            Assert.False(ConfigDefaultMigrationRules.TryMigrate(3, ConfigDefaultMigrationRules.BlackForest, "60-1500,2000-3000", out migratedText));
            Assert.Equal("60-1500,2000-3000", migratedText);
            Assert.False(ConfigDefaultMigrationRules.TryMigrate(3, ConfigDefaultMigrationRules.RingCaps, "423,764,1760,5000,12000,20000,50000,80000,500000", out migratedText));
            Assert.Equal("423,764,1760,5000,12000,20000,50000,80000,500000", migratedText);
            // 极北中间态被玩家微调（只改精英上限）也不算旧默认值
            Assert.False(ConfigDefaultMigrationRules.TryMigrate(3, ConfigDefaultMigrationRules.DeepNorthV4, "50000-450000,500000-1000000", out migratedText));
            Assert.Equal("50000-450000,500000-1000000", migratedText);
        }

        // 极北两代规则共存：v0.90.0 旧串由 v2 规则接走直跳当前值，中间态由 v4 规则接走；任一条命中后另一条自然不匹配
        [Fact]
        public void DeepNorthRules_AreOrderIndependentAndNeverDoubleApply()
        {
            string text;
            // ① v0.90.0 cfg：v2 规则直接升到当前值，v4 规则对已经是新值的文本不再命中
            Assert.True(ConfigDefaultMigrationRules.TryMigrate(0, ConfigDefaultMigrationRules.DeepNorth, "5000-80000,90000-150000", out text));
            Assert.Equal(MonsterScalingRules.DefaultDeepNorthRange, text);
            Assert.False(ConfigDefaultMigrationRules.TryMigrate(0, ConfigDefaultMigrationRules.DeepNorthV4, text, out text));

            // ② v3 cfg：v2 规则被版本闸拦住，v4 规则接管中间态
            Assert.False(ConfigDefaultMigrationRules.TryMigrate(3, ConfigDefaultMigrationRules.DeepNorth, "5000-80000,90000-150000", out text));
            Assert.True(ConfigDefaultMigrationRules.TryMigrate(3, ConfigDefaultMigrationRules.DeepNorthV4, "50000-450000,500000-990000", out text));
            Assert.Equal(MonsterScalingRules.DefaultDeepNorthRange, text);
        }

        // 老 cfg（version 0/1）升级到 v3 时，第 2、3 版的规则必须一起生效
        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(2)]
        public void OlderConfigs_UpgradeTheYearMultiplierKeys(int storedVersion)
        {
            float migratedValue;
            Assert.True(ConfigDefaultMigrationRules.TryMigrate(storedVersion, ConfigDefaultMigrationRules.YearMulStepPct, 10f, out migratedValue));
            Assert.Equal(15f, migratedValue, 4);
            Assert.True(ConfigDefaultMigrationRules.TryMigrate(storedVersion, ConfigDefaultMigrationRules.YearMulMaxPct, 100f, out migratedValue));
            Assert.Equal(60f, migratedValue, 4);
        }

        // 玩家自定义过的年份倍率绝不被覆盖
        [Theory]
        [InlineData(20f)]
        [InlineData(12.5f)]
        [InlineData(0f)]
        public void CustomizedYearMultiplierKeys_AreNeverOverwritten(float customValue)
        {
            float migratedValue;
            Assert.False(ConfigDefaultMigrationRules.TryMigrate(1, ConfigDefaultMigrationRules.YearMulStepPct, customValue, out migratedValue));
            Assert.Equal(customValue, migratedValue, 4);
            Assert.False(ConfigDefaultMigrationRules.TryMigrate(1, ConfigDefaultMigrationRules.YearMulMaxPct, customValue, out migratedValue));
            Assert.Equal(customValue, migratedValue, 4);
        }

        [Fact]
        public void YearMultiplierRules_TargetTheSkillsSectionKeysDeclaredByTheHost()
        {
            // 宿主 BindRule("魂技", "年限倍率步长", ...) / BindRule("魂技", "年限倍率上限", ...)
            Assert.Equal("魂技.年限倍率步长", ConfigDefaultMigrationRules.YearMulStepPct.Key);
            Assert.Equal("魂技.年限倍率上限", ConfigDefaultMigrationRules.YearMulMaxPct.Key);
            // 与 ArchetypeRules 的年份阶梯口径一致：每 10 倍 +15%，封顶 +60%
            Assert.Equal(ArchetypeRules.DefaultYearStepPct, ConfigDefaultMigrationRules.YearMulStepPct.CurrentValue, 4);
            Assert.Equal(ArchetypeRules.DefaultYearMaxPct, ConfigDefaultMigrationRules.YearMulMaxPct.CurrentValue, 4);
        }

        // 浮点容差：cfg 文本往返误差（10 vs 10.00005）仍算旧默认值；字符串前后空格 Trim 后仍算旧默认值
        [Fact]
        public void ExplicitApi_UpgradesExactLegacyDefaults_WithinTolerance()
        {
            float migratedValue;
            Assert.True(ConfigDefaultMigrationRules.TryMigrateFloatDefault(1, 10f, 10f, 30f, out migratedValue));
            Assert.Equal(30f, migratedValue, 4);

            Assert.True(ConfigDefaultMigrationRules.TryMigrateFloatDefault(1, 10.00005f, 10f, 30f, out migratedValue));
            Assert.Equal(30f, migratedValue, 4);

            string migratedText;
            Assert.True(ConfigDefaultMigrationRules.TryMigrateStringDefault(
                1, "  5000-80000,90000-150000  ", "5000-80000,90000-150000", "100-450000,500000-1500000", out migratedText));
            Assert.Equal("100-450000,500000-1500000", migratedText);
        }

        // 验收点 2（浮点）：玩家自定义过的数值（含 1e-4 以外的微调）绝不被覆盖
        [Theory]
        [InlineData(120f)]   // 直接把基数改成 120
        [InlineData(80.01f)] // 微调：偏差 0.01 已超出 1e-4 容差，视为自定义
        [InlineData(0f)]
        [InlineData(-40f)]
        [InlineData(500f)]
        public void CustomizedFloatValues_AreNeverOverwritten(float customValue)
        {
            float migratedValue;
            Assert.False(ConfigDefaultMigrationRules.TryMigrate(0, ConfigDefaultMigrationRules.XpCurveBase, customValue, out migratedValue));
            Assert.Equal(customValue, migratedValue, 4);
        }

        // 验收点 2（字符串）：只要玩家改过区间（哪怕只改一个数字）就原样保留
        [Theory]
        [InlineData("2000-30000,40000-60000")]
        [InlineData("5000-80000,90000-150000,200000-300000")] // 段数不同
        [InlineData("5000-90000,90000-150000")]               // 只改了普通段上限
        [InlineData("")]
        [InlineData("abc")]
        public void CustomizedBiomeRanges_AreNeverOverwritten(string customValue)
        {
            string migratedValue;
            Assert.False(ConfigDefaultMigrationRules.TryMigrate(0, ConfigDefaultMigrationRules.DeepNorth, customValue, out migratedValue));
            Assert.Equal(customValue, migratedValue);
        }

        // 非有限浮点（脏值）永远不算旧默认值，避免把坏数据当出厂值
        [Fact]
        public void NonFiniteValue_IsTreatedAsCustomized()
        {
            float migratedValue;
            Assert.False(ConfigDefaultMigrationRules.TryMigrate(0, ConfigDefaultMigrationRules.XpCurveBase, float.NaN, out migratedValue));
            Assert.True(float.IsNaN(migratedValue));
            Assert.False(ConfigDefaultMigrationRules.TryMigrate(0, ConfigDefaultMigrationRules.XpCurveBase, float.PositiveInfinity, out migratedValue));
            Assert.True(float.IsPositiveInfinity(migratedValue));
            // 规则侧的旧默认值本身若是脏值也不会命中
            Assert.False(ConfigDefaultMigrationRules.TryMigrateFloatDefault(0, 80f, float.NaN, 320f, out migratedValue));
            Assert.Equal(80f, migratedValue, 4);
        }

        // 规则为 null（宿主某个 ConfigEntry 绑定失败）时静默跳过，绝不抛异常打断启动
        [Fact]
        public void NullRule_IsSkippedInsteadOfThrowing()
        {
            float migratedFloat;
            Assert.False(ConfigDefaultMigrationRules.TryMigrate(0, (FloatDefaultRule)null, 80f, out migratedFloat));
            Assert.Equal(80f, migratedFloat, 4);

            string migratedText;
            Assert.False(ConfigDefaultMigrationRules.TryMigrate(0, (StringDefaultRule)null, "5000-80000,90000-150000", out migratedText));
            Assert.Equal("5000-80000,90000-150000", migratedText);

            int migratedInt;
            Assert.False(ConfigDefaultMigrationRules.TryMigrate(0, (IntDefaultRule)null, 6, out migratedInt));
            Assert.Equal(6, migratedInt);
        }

        // ---------- 第 5 版：词缀扩 6 档（2026-12-03 尘拍板，百万年 5–7 条） ----------

        // ---------- 第 6 版：降回复方案 B（每级 0.04 -> 0.015、每环 0.10 -> 0.04；2026-12-07 尘拍板） ----------

        // 版本号锁：升到 13（改了必须走这里，防悄悄漂移）
        [Fact]
        public void CurrentDefaultsVersion_IsThirteen()
        {
            Assert.Equal(13, ConfigDefaultMigrationRules.CurrentDefaultsVersion);
            Assert.Equal(ConfigDefaultMigrationRules.CurrentDefaultsVersion, ConfigDefaultMigrationRules.VersionThirteen);
            // 版本号必须单调递增，否则更老的 cfg 会漏评
            Assert.True(ConfigDefaultMigrationRules.VersionThirteen > ConfigDefaultMigrationRules.VersionTwelve);
            Assert.True(ConfigDefaultMigrationRules.VersionTwelve > ConfigDefaultMigrationRules.VersionEleven);
            Assert.True(ConfigDefaultMigrationRules.VersionEleven > ConfigDefaultMigrationRules.VersionTen);
            Assert.True(ConfigDefaultMigrationRules.VersionTen > ConfigDefaultMigrationRules.VersionNine);
            Assert.True(ConfigDefaultMigrationRules.VersionNine > ConfigDefaultMigrationRules.VersionEight);
            Assert.True(ConfigDefaultMigrationRules.VersionEight > ConfigDefaultMigrationRules.VersionSeven);
            Assert.True(ConfigDefaultMigrationRules.VersionSeven > ConfigDefaultMigrationRules.VersionSix);
            Assert.True(ConfigDefaultMigrationRules.VersionSix > ConfigDefaultMigrationRules.VersionFive);
        }

        // ---------- 第 9 版：精英怪概率 0.08 -> 0.01、年份随机偏向 2.2 -> 3.0（2026-12-17 尘拍板 · S17 生态批） ----------

        // 情形 ①：仍是旧出厂值 ⇒ 迁到新默认（不做这一步，改默认对老玩家 .cfg 零效果）
        [Fact]
        public void VersionNine_EliteChanceAndYearSkew_LegacyDefaultsMigrate()
        {
            Assert.Equal("魂环.精英怪概率", ConfigDefaultMigrationRules.EliteChance.Key);
            Assert.Equal(0.08f, ConfigDefaultMigrationRules.EliteChance.LegacyValue, 4);
            Assert.Equal(MonsterScalingRules.DefaultEliteChance, ConfigDefaultMigrationRules.EliteChance.CurrentValue, 4);
            Assert.Equal(0.01f, ConfigDefaultMigrationRules.EliteChance.CurrentValue, 4);
            Assert.Equal(ConfigDefaultMigrationRules.VersionNine, ConfigDefaultMigrationRules.EliteChance.IntroducedInVersion);

            Assert.Equal("怪物年份.年份随机偏向", ConfigDefaultMigrationRules.YearSkew.Key);
            Assert.Equal(2.2f, ConfigDefaultMigrationRules.YearSkew.LegacyValue, 4);
            Assert.Equal(MonsterScalingRules.DefaultYearSkew, ConfigDefaultMigrationRules.YearSkew.CurrentValue, 4);
            Assert.Equal(3.0f, ConfigDefaultMigrationRules.YearSkew.CurrentValue, 4);
            Assert.Equal(ConfigDefaultMigrationRules.VersionNine, ConfigDefaultMigrationRules.YearSkew.IntroducedInVersion);

            float migrated;
            Assert.True(ConfigDefaultMigrationRules.TryMigrate(8, ConfigDefaultMigrationRules.EliteChance, 0.08f, out migrated));
            Assert.Equal(0.01f, migrated, 4);
            Assert.True(ConfigDefaultMigrationRules.TryMigrate(8, ConfigDefaultMigrationRules.YearSkew, 2.2f, out migrated));
            Assert.Equal(3.0f, migrated, 4);
        }

        // 情形 ②：玩家自定义过（含微调）⇒ 一律不覆盖（迁移只认恰好等于旧出厂值，容差 1e-4）
        [Theory]
        [InlineData(0.05f)]
        [InlineData(0.03f)]
        [InlineData(0.0801f)]
        [InlineData(0f)]
        public void VersionNine_EliteChance_CustomisedValueIsNeverOverwritten(float custom)
        {
            float migrated;
            Assert.False(ConfigDefaultMigrationRules.TryMigrate(8, ConfigDefaultMigrationRules.EliteChance, custom, out migrated));
            Assert.Equal(custom, migrated, 4);
        }

        [Theory]
        [InlineData(2.5f)]
        [InlineData(1f)]
        [InlineData(4f)]
        [InlineData(2.201f)]
        public void VersionNine_YearSkew_CustomisedValueIsNeverOverwritten(float custom)
        {
            float migrated;
            Assert.False(ConfigDefaultMigrationRules.TryMigrate(8, ConfigDefaultMigrationRules.YearSkew, custom, out migrated));
            Assert.Equal(custom, migrated, 4);
        }

        // 情形 ③：版本 >= 9 幂等——玩家之后手动调回旧默认也不再改写；v8 cfg 必须升级
        [Theory]
        [InlineData(9, false)]
        [InlineData(10, false)]
        [InlineData(8, true)]
        [InlineData(7, true)]
        public void VersionNine_Rules_VersionGate(int storedVersion, bool expectMigrate)
        {
            float migrated;
            Assert.Equal(expectMigrate, ConfigDefaultMigrationRules.TryMigrate(storedVersion, ConfigDefaultMigrationRules.EliteChance, 0.08f, out migrated));
            Assert.Equal(expectMigrate, ConfigDefaultMigrationRules.TryMigrate(storedVersion, ConfigDefaultMigrationRules.YearSkew, 2.2f, out migrated));
        }

        // 宿主接线：两条 v9 规则必须接在真的那个 cfg 条目上，且新键「年份体型上限」不进迁移表（全新键）
        [Fact]
        public void HostWiring_VersionNineRulesBoundToTheirEntries_AndYearScaleMaxNotInTable()
        {
            string host = ReadSource("src", "DouluoDalu.cs");
            Assert.Contains("MigrateDefault(ConfigDefaultMigrationRules.EliteChance, CfgEliteChance, storedVersion)", host);
            Assert.Contains("MigrateDefault(ConfigDefaultMigrationRules.YearSkew, CfgYearSkew, storedVersion)", host);
            Assert.Equal(1, CountOf(host, "ConfigDefaultMigrationRules.EliteChance, CfgEliteChance,"));
            Assert.Equal(1, CountOf(host, "ConfigDefaultMigrationRules.YearSkew, CfgYearSkew,"));
            // 宿主绑定默认值同样引用 Core 单源（禁在绑定处另写 0.01f / 3f 两份）
            Assert.Contains("CfgEliteChance = BindRule(\"魂环\", \"精英怪概率\", MonsterScalingRules.DefaultEliteChance,", host);
            Assert.Contains("CfgYearSkew = BindRule(\"怪物年份\", \"年份随机偏向\", MonsterScalingRules.DefaultYearSkew,", host);
            // 全新键不在迁移表里（BepInEx 首绑写出厂值即可，无需规则）
            const string newKey = "怪物年份.年份体型上限";
            Assert.DoesNotContain(ConfigDefaultMigrationRules.StringRules, r => r.Key == newKey);
            Assert.DoesNotContain(ConfigDefaultMigrationRules.FloatRules, r => r.Key == newKey);
            Assert.DoesNotContain(ConfigDefaultMigrationRules.IntRules, r => r.Key == newKey);
            Assert.DoesNotContain(ConfigDefaultMigrationRules.ShortcutRules, r => r.Key == newKey);
        }

        // ---------- 第 10 版：八大生态普通档下限重构（2026-12-17 尘拍板 · S19 生态二批） ----------

        // 情形 ①：仍是 v4 旧出厂串 ⇒ 迁到新默认（普通下限 = 上一地区上限）
        [Fact]
        public void VersionTen_BiomeFloorRanges_LegacyDefaultsMigrate()
        {
            StringDefaultRule[] v10 =
            {
                ConfigDefaultMigrationRules.BlackForestV10, ConfigDefaultMigrationRules.SwampV10,
                ConfigDefaultMigrationRules.MountainV10, ConfigDefaultMigrationRules.PlainsV10,
                ConfigDefaultMigrationRules.MistlandsV10, ConfigDefaultMigrationRules.AshlandsV10,
                ConfigDefaultMigrationRules.DeepNorthV10, ConfigDefaultMigrationRules.OceanV10,
            };
            Assert.All(v10, r => Assert.Equal(ConfigDefaultMigrationRules.VersionTen, r.IntroducedInVersion));

            string migrated;
            Assert.True(ConfigDefaultMigrationRules.TryMigrate(9, ConfigDefaultMigrationRules.BlackForestV10, "100-1200,1500-2500", out migrated));
            Assert.Equal("400-1200,1500-2500", migrated);
            Assert.True(ConfigDefaultMigrationRules.TryMigrate(9, ConfigDefaultMigrationRules.SwampV10, "100-4000,5000-8000", out migrated));
            Assert.Equal("1200-4000,5000-8000", migrated);
            Assert.True(ConfigDefaultMigrationRules.TryMigrate(9, ConfigDefaultMigrationRules.MountainV10, "100-12000,15000-25000", out migrated));
            Assert.Equal("4000-12000,15000-25000", migrated);
            Assert.True(ConfigDefaultMigrationRules.TryMigrate(9, ConfigDefaultMigrationRules.PlainsV10, "100-20000,25000-45000", out migrated));
            Assert.Equal("12000-20000,25000-45000", migrated);
            Assert.True(ConfigDefaultMigrationRules.TryMigrate(9, ConfigDefaultMigrationRules.MistlandsV10, "100-80000,90000-150000", out migrated));
            Assert.Equal("20000-80000,90000-150000", migrated);
            Assert.True(ConfigDefaultMigrationRules.TryMigrate(9, ConfigDefaultMigrationRules.AshlandsV10, "100-300000,350000-600000", out migrated));
            Assert.Equal("80000-300000,350000-600000", migrated);
            Assert.True(ConfigDefaultMigrationRules.TryMigrate(9, ConfigDefaultMigrationRules.DeepNorthV10, "100-450000,500000-1500000", out migrated));
            Assert.Equal("300000-450000,500000-1500000", migrated);
            Assert.True(ConfigDefaultMigrationRules.TryMigrate(9, ConfigDefaultMigrationRules.OceanV10, "100-20000,25000-35000", out migrated));
            Assert.Equal("12000-20000,25000-35000", migrated);
            // 青青草原不变，不在 v10 规则表里
            Assert.DoesNotContain(ConfigDefaultMigrationRules.StringRules, r =>
                r.Key == "怪物年份.青青草原" && r.IntroducedInVersion == ConfigDefaultMigrationRules.VersionTen);
        }

        // 情形 ②：玩家自定义过的区间（含只改一个数字 / 带空格）⇒ 一律不覆盖
        [Theory]
        [InlineData("300-1200,1500-2500")]
        [InlineData("100-1200,1500-2600")]
        [InlineData("400-1200,1500-2500")]
        [InlineData("")]
        public void VersionTen_BiomeFloorRanges_CustomisedValueIsNeverOverwritten(string custom)
        {
            string migrated;
            Assert.False(ConfigDefaultMigrationRules.TryMigrate(9, ConfigDefaultMigrationRules.BlackForestV10, custom, out migrated));
            Assert.Equal(custom, migrated);
        }

        // 情形 ③：版本 >= 10 幂等；v9 cfg 必须升级；更老的 cfg（已命中前代规则）不得重复改写
        [Theory]
        [InlineData(10, false)]
        [InlineData(11, false)]
        [InlineData(9, true)]
        [InlineData(8, true)]
        public void VersionTen_BiomeFloorRanges_VersionGate(int storedVersion, bool expectMigrate)
        {
            string migrated;
            Assert.Equal(expectMigrate, ConfigDefaultMigrationRules.TryMigrate(storedVersion, ConfigDefaultMigrationRules.SwampV10, "100-4000,5000-8000", out migrated));
        }

        // 宿主接线：8 条 v10 规则必须分别接在真的那个 cfg 条目上
        [Fact]
        public void HostWiring_VersionTenBiomeFloorRulesBoundToTheirOwnEntries()
        {
            string host = ReadSource("src", "DouluoDalu.cs");
            Assert.Contains("MigrateDefault(ConfigDefaultMigrationRules.BlackForestV10, CfgYearRangeBlackForest, storedVersion)", host);
            Assert.Contains("MigrateDefault(ConfigDefaultMigrationRules.SwampV10, CfgYearRangeSwamp, storedVersion)", host);
            Assert.Contains("MigrateDefault(ConfigDefaultMigrationRules.MountainV10, CfgYearRangeMountain, storedVersion)", host);
            Assert.Contains("MigrateDefault(ConfigDefaultMigrationRules.PlainsV10, CfgYearRangePlains, storedVersion)", host);
            Assert.Contains("MigrateDefault(ConfigDefaultMigrationRules.MistlandsV10, CfgYearRangeMistlands, storedVersion)", host);
            Assert.Contains("MigrateDefault(ConfigDefaultMigrationRules.AshlandsV10, CfgYearRangeAshlands, storedVersion)", host);
            Assert.Contains("MigrateDefault(ConfigDefaultMigrationRules.DeepNorthV10, CfgYearRangeDeepNorth, storedVersion)", host);
            Assert.Contains("MigrateDefault(ConfigDefaultMigrationRules.OceanV10, CfgYearRangeOcean, storedVersion)", host);
        }

        // 新规则的目标值必须与 SpiritRules 常量同源（禁两处各写一份）
        [Fact]
        public void VersionSixRules_TargetSpiritRegenSingleSources()
        {
            Assert.Equal("魂力.每级回复加成", ConfigDefaultMigrationRules.SpiritRegenPerLevel.Key);
            Assert.Equal(0.04f, ConfigDefaultMigrationRules.SpiritRegenPerLevel.LegacyValue, 6);
            Assert.Equal(SpiritRules.DefaultRegenPerLevel, ConfigDefaultMigrationRules.SpiritRegenPerLevel.CurrentValue, 6);
            Assert.Equal(ConfigDefaultMigrationRules.VersionSix, ConfigDefaultMigrationRules.SpiritRegenPerLevel.IntroducedInVersion);

            Assert.Equal("魂力.每环回复加成", ConfigDefaultMigrationRules.SpiritRegenPerRing.Key);
            Assert.Equal(0.10f, ConfigDefaultMigrationRules.SpiritRegenPerRing.LegacyValue, 6);
            Assert.Equal(SpiritRules.DefaultRegenPerRing, ConfigDefaultMigrationRules.SpiritRegenPerRing.CurrentValue, 6);
            Assert.Equal(ConfigDefaultMigrationRules.VersionSix, ConfigDefaultMigrationRules.SpiritRegenPerRing.IntroducedInVersion);

            // 方案 B 定档值本身（改数值必须连常量/文档/测试一起改）
            // F9（D21 魂力回速①）：每级 0.015 -> 0.005（99 级 9 环 8.535 -> 5.565/s）；每环 0.04 不动
            Assert.Equal(0.005f, SpiritRules.DefaultRegenPerLevel, 6);
            Assert.Equal(0.04f, SpiritRules.DefaultRegenPerRing, 6);
        }

        // ---------- 第 11 版：魂力回速①（每级回复加成 0.015 -> 0.005；2026-12-17 尘批准 · F9 D21） ----------

        [Fact]
        public void VersionEleven_SpiritRegenPerLevel_LegacyDefaultMigrates_AndCustomKept()
        {
            Assert.Equal("魂力.每级回复加成", ConfigDefaultMigrationRules.SpiritRegenPerLevelV11.Key);
            Assert.Equal(0.015f, ConfigDefaultMigrationRules.SpiritRegenPerLevelV11.LegacyValue, 6);
            Assert.Equal(SpiritRules.DefaultRegenPerLevel, ConfigDefaultMigrationRules.SpiritRegenPerLevelV11.CurrentValue, 6);
            Assert.Equal(0.005f, ConfigDefaultMigrationRules.SpiritRegenPerLevelV11.CurrentValue, 6);
            Assert.Equal(ConfigDefaultMigrationRules.VersionEleven, ConfigDefaultMigrationRules.SpiritRegenPerLevelV11.IntroducedInVersion);

            float migrated;
            Assert.True(ConfigDefaultMigrationRules.TryMigrate(10, ConfigDefaultMigrationRules.SpiritRegenPerLevelV11, 0.015f, out migrated));
            Assert.Equal(0.005f, migrated, 6);

            // 玩家自定义（0.02 / 恰好等于新默认 0.005）一律不动
            Assert.False(ConfigDefaultMigrationRules.TryMigrate(10, ConfigDefaultMigrationRules.SpiritRegenPerLevelV11, 0.02f, out migrated));
            Assert.Equal(0.02f, migrated, 6);
            Assert.False(ConfigDefaultMigrationRules.TryMigrate(10, ConfigDefaultMigrationRules.SpiritRegenPerLevelV11, 0.005f, out migrated));
            Assert.Equal(0.005f, migrated, 6);

            // 版本闸：v11 已迁移过，手改回 0.015 也不再改写
            Assert.False(ConfigDefaultMigrationRules.TryMigrate(11, ConfigDefaultMigrationRules.SpiritRegenPerLevelV11, 0.015f, out migrated));
            Assert.Equal(0.015f, migrated, 6);
        }

        // ---------- 第 12 版：积分再平衡 6 键（2026-12-22 尘拍板 · mp-integral-rebalance） ----------

        [Fact]
        public void VersionTwelve_IntegralDefaults_LegacyDefaultsMigrate()
        {
            Assert.Equal("治理-积分额度." + SkillIntegralQuotaValues.KeyBasicScore, ConfigDefaultMigrationRules.IntegralBasicScore.Key);
            Assert.Equal(20f, ConfigDefaultMigrationRules.IntegralBasicScore.LegacyValue, 4);
            Assert.Equal(SkillIntegralRates.BasicScore, ConfigDefaultMigrationRules.IntegralBasicScore.CurrentValue, 4);
            Assert.Equal(8f, ConfigDefaultMigrationRules.IntegralBasicScore.CurrentValue, 4);
            Assert.Equal(ConfigDefaultMigrationRules.VersionTwelve, ConfigDefaultMigrationRules.IntegralBasicScore.IntroducedInVersion);

            Assert.Equal("治理-积分额度." + SkillIntegralQuotaValues.KeyNormalYearQuotaBase, ConfigDefaultMigrationRules.IntegralNormalYearBase.Key);
            Assert.Equal(3.4f, ConfigDefaultMigrationRules.IntegralNormalYearBase.LegacyValue, 4);
            Assert.Equal(SkillIntegralRates.NormalYearQuotaBase, ConfigDefaultMigrationRules.IntegralNormalYearBase.CurrentValue, 4);
            Assert.Equal(6.5f, ConfigDefaultMigrationRules.IntegralNormalYearBase.CurrentValue, 4);

            // 4 个分母规则：键名 = [治理-积分分母].<词表 wire>；新值 = ForgeStatVocabulary 的 Denominator（单源）
            Assert.Equal("治理-积分分母.res_all_pct", ConfigDefaultMigrationRules.IntegralDenomResAllPct.Key);
            Assert.Equal(40f, ConfigDefaultMigrationRules.IntegralDenomResAllPct.LegacyValue, 4);
            Assert.Equal(16f, ConfigDefaultMigrationRules.IntegralDenomResAllPct.CurrentValue, 4);
            Assert.Equal("治理-积分分母.phys_res_pct", ConfigDefaultMigrationRules.IntegralDenomPhysResPct.Key);
            Assert.Equal(40f, ConfigDefaultMigrationRules.IntegralDenomPhysResPct.LegacyValue, 4);
            Assert.Equal(16f, ConfigDefaultMigrationRules.IntegralDenomPhysResPct.CurrentValue, 4);
            Assert.Equal("治理-积分分母.crit_chance_pct", ConfigDefaultMigrationRules.IntegralDenomCritChancePct.Key);
            Assert.Equal(10f, ConfigDefaultMigrationRules.IntegralDenomCritChancePct.LegacyValue, 4);
            Assert.Equal(20f, ConfigDefaultMigrationRules.IntegralDenomCritChancePct.CurrentValue, 4);
            Assert.Equal("治理-积分分母.attack_speed_pct", ConfigDefaultMigrationRules.IntegralDenomAttackSpeedPct.Key);
            Assert.Equal(40f, ConfigDefaultMigrationRules.IntegralDenomAttackSpeedPct.LegacyValue, 4);
            Assert.Equal(20f, ConfigDefaultMigrationRules.IntegralDenomAttackSpeedPct.CurrentValue, 4);
            Assert.All(new[] { ConfigDefaultMigrationRules.IntegralDenomResAllPct, ConfigDefaultMigrationRules.IntegralDenomPhysResPct,
                ConfigDefaultMigrationRules.IntegralDenomCritChancePct, ConfigDefaultMigrationRules.IntegralDenomAttackSpeedPct },
                r => Assert.Equal(ConfigDefaultMigrationRules.VersionTwelve, r.IntroducedInVersion));

            // v11 cfg 必须能迁到新值（旧出厂值精确命中）
            float migrated;
            Assert.True(ConfigDefaultMigrationRules.TryMigrate(11, ConfigDefaultMigrationRules.IntegralBasicScore, 20f, out migrated));
            Assert.Equal(8f, migrated, 4);
            Assert.True(ConfigDefaultMigrationRules.TryMigrate(11, ConfigDefaultMigrationRules.IntegralNormalYearBase, 3.4f, out migrated));
            Assert.Equal(6.5f, migrated, 4);
            Assert.True(ConfigDefaultMigrationRules.TryMigrate(11, ConfigDefaultMigrationRules.IntegralDenomResAllPct, 40f, out migrated));
            Assert.Equal(16f, migrated, 4);
            Assert.True(ConfigDefaultMigrationRules.TryMigrate(11, ConfigDefaultMigrationRules.IntegralDenomPhysResPct, 40f, out migrated));
            Assert.Equal(16f, migrated, 4);
            Assert.True(ConfigDefaultMigrationRules.TryMigrate(11, ConfigDefaultMigrationRules.IntegralDenomCritChancePct, 10f, out migrated));
            Assert.Equal(20f, migrated, 4);
            Assert.True(ConfigDefaultMigrationRules.TryMigrate(11, ConfigDefaultMigrationRules.IntegralDenomAttackSpeedPct, 40f, out migrated));
            Assert.Equal(20f, migrated, 4);
        }

        // 情形 ②：玩家自定义过的值（含微调）一律不覆盖；恰好等于新默认也不动
        [Theory]
        [InlineData(12f)]
        [InlineData(20.001f)]
        [InlineData(0f)]
        [InlineData(-5f)]
        public void VersionTwelve_IntegralBasicScore_CustomisedValueIsNeverOverwritten(float custom)
        {
            float migrated;
            Assert.False(ConfigDefaultMigrationRules.TryMigrate(11, ConfigDefaultMigrationRules.IntegralBasicScore, custom, out migrated));
            Assert.Equal(custom, migrated, 4);
        }

        [Theory]
        [InlineData(5.0f)]
        [InlineData(3.4002f)]
        [InlineData(1f)]
        public void VersionTwelve_IntegralNormalYearBase_CustomisedValueIsNeverOverwritten(float custom)
        {
            float migrated;
            Assert.False(ConfigDefaultMigrationRules.TryMigrate(11, ConfigDefaultMigrationRules.IntegralNormalYearBase, custom, out migrated));
            Assert.Equal(custom, migrated, 4);
        }

        [Theory]
        [InlineData(32f)]
        [InlineData(40.01f)]
        [InlineData(1f)]
        public void VersionTwelve_Denominator_CustomisedValueIsNeverOverwritten(float custom)
        {
            float migrated;
            Assert.False(ConfigDefaultMigrationRules.TryMigrate(11, ConfigDefaultMigrationRules.IntegralDenomResAllPct, custom, out migrated));
            Assert.Equal(custom, migrated, 4);
            Assert.False(ConfigDefaultMigrationRules.TryMigrate(11, ConfigDefaultMigrationRules.IntegralDenomPhysResPct, custom, out migrated));
            Assert.Equal(custom, migrated, 4);
            Assert.False(ConfigDefaultMigrationRules.TryMigrate(11, ConfigDefaultMigrationRules.IntegralDenomCritChancePct, custom, out migrated));
            Assert.Equal(custom, migrated, 4);
            Assert.False(ConfigDefaultMigrationRules.TryMigrate(11, ConfigDefaultMigrationRules.IntegralDenomAttackSpeedPct, custom, out migrated));
            Assert.Equal(custom, migrated, 4);
        }

        // 情形 ③：版本 >= 12 幂等——玩家之后手动调回旧默认也不再改写
        [Theory]
        [InlineData(12, false)]
        [InlineData(13, false)]
        [InlineData(11, true)]
        public void VersionTwelve_Gate_OnlyOlderCfgIsEvaluated(int storedVersion, bool expected)
        {
            float migrated;
            bool hit = ConfigDefaultMigrationRules.TryMigrate(storedVersion, ConfigDefaultMigrationRules.IntegralBasicScore, 20f, out migrated);
            Assert.Equal(expected, hit);
            Assert.Equal(expected ? 8f : 20f, migrated, 4);
        }

        // ---------- 第 13 版：客机限制放宽批 3 个 Int 默认值（2026-12-31 尘拍板 · mp-client-restrict-relax） ----------

        [Fact]
        public void VersionThirteen_RelaxDefaults_LegacyDefaultsMigrate()
        {
            Assert.Equal("治理-参数钳制.召唤合计上限", ConfigDefaultMigrationRules.SummonsPerPlayerV13.Key);
            Assert.Equal(6, ConfigDefaultMigrationRules.SummonsPerPlayerV13.LegacyValue);
            Assert.Equal(8, ConfigDefaultMigrationRules.SummonsPerPlayerV13.CurrentValue);
            Assert.Equal(ConfigDefaultMigrationRules.VersionThirteen, ConfigDefaultMigrationRules.SummonsPerPlayerV13.IntroducedInVersion);
            Assert.Equal("治理-性能预算.每玩家实体合计", ConfigDefaultMigrationRules.MaxEntityTotalV13.Key);
            Assert.Equal(16, ConfigDefaultMigrationRules.MaxEntityTotalV13.LegacyValue);
            Assert.Equal(24, ConfigDefaultMigrationRules.MaxEntityTotalV13.CurrentValue);
            Assert.Equal(ConfigDefaultMigrationRules.VersionThirteen, ConfigDefaultMigrationRules.MaxEntityTotalV13.IntroducedInVersion);
            Assert.Equal("治理-传送钳制.请求速率每10秒", ConfigDefaultMigrationRules.TeleportRequestsPerWindowV13.Key);
            Assert.Equal(3, ConfigDefaultMigrationRules.TeleportRequestsPerWindowV13.LegacyValue);
            Assert.Equal(8, ConfigDefaultMigrationRules.TeleportRequestsPerWindowV13.CurrentValue);
            Assert.Equal(ConfigDefaultMigrationRules.VersionThirteen, ConfigDefaultMigrationRules.TeleportRequestsPerWindowV13.IntroducedInVersion);

            // v12 cfg 必须能迁到新值（旧出厂值精确命中）
            int migrated;
            Assert.True(ConfigDefaultMigrationRules.TryMigrate(12, ConfigDefaultMigrationRules.SummonsPerPlayerV13, 6, out migrated));
            Assert.Equal(8, migrated);
            Assert.True(ConfigDefaultMigrationRules.TryMigrate(12, ConfigDefaultMigrationRules.MaxEntityTotalV13, 16, out migrated));
            Assert.Equal(24, migrated);
            Assert.True(ConfigDefaultMigrationRules.TryMigrate(12, ConfigDefaultMigrationRules.TeleportRequestsPerWindowV13, 3, out migrated));
            Assert.Equal(8, migrated);

            // 玩家自定义值不覆盖；v13 及以后幂等
            Assert.False(ConfigDefaultMigrationRules.TryMigrate(12, ConfigDefaultMigrationRules.SummonsPerPlayerV13, 7, out migrated));
            Assert.Equal(7, migrated);
            Assert.False(ConfigDefaultMigrationRules.TryMigrate(12, ConfigDefaultMigrationRules.MaxEntityTotalV13, 20, out migrated));
            Assert.Equal(20, migrated);
            Assert.False(ConfigDefaultMigrationRules.TryMigrate(12, ConfigDefaultMigrationRules.TeleportRequestsPerWindowV13, 5, out migrated));
            Assert.Equal(5, migrated);
            Assert.False(ConfigDefaultMigrationRules.TryMigrate(13, ConfigDefaultMigrationRules.SummonsPerPlayerV13, 6, out migrated));
            Assert.Equal(6, migrated);
        }

        // 第 6 版边界：v5 cfg 只评估第 6 版新增的两项，绝不再碰第 2~5 版的旧默认值
        [Fact]
        public void VersionFiveConfig_OnlyMigratesTheVersionSixRules()
        {
            float migratedValue;

            // 旧版规则：v5 cfg 里早已评估过，即使值恰好是旧默认值也不再改写
            Assert.False(ConfigDefaultMigrationRules.TryMigrate(5, ConfigDefaultMigrationRules.SpiritRegen, 2f, out migratedValue));
            Assert.Equal(2f, migratedValue, 4);
            Assert.False(ConfigDefaultMigrationRules.TryMigrate(5, ConfigDefaultMigrationRules.YearMulStepPct, 10f, out migratedValue));
            Assert.Equal(10f, migratedValue, 4);

            // 第 6 版规则：v5 cfg 必须升级
            Assert.True(ConfigDefaultMigrationRules.TryMigrate(5, ConfigDefaultMigrationRules.SpiritRegenPerLevel, 0.04f, out migratedValue));
            Assert.Equal(SpiritRules.DefaultRegenPerLevel, migratedValue, 6);
            Assert.True(ConfigDefaultMigrationRules.TryMigrate(5, ConfigDefaultMigrationRules.SpiritRegenPerRing, 0.10f, out migratedValue));
            Assert.Equal(SpiritRules.DefaultRegenPerRing, migratedValue, 6);

            // 玩家自定义（不是旧出厂值）一律不动
            Assert.False(ConfigDefaultMigrationRules.TryMigrate(5, ConfigDefaultMigrationRules.SpiritRegenPerLevel, 0.02f, out migratedValue));
            Assert.Equal(0.02f, migratedValue, 6);
        }

        // ---------- 第 7 版：武魂真身默认时长 25 -> 300（需求 truebody-v1 §B1/E6） ----------

        // 情形 ①：cfg 里仍是旧出厂值 25 ⇒ 迁移到 300（不做这一步，改常量对老玩家 .cfg 零效果）
        [Fact]
        public void VersionSeven_TrueBodyDuration_LegacyDefaultMigratesTo300()
        {
            Assert.Equal("武魂.真身持续秒数", ConfigDefaultMigrationRules.TrueBodyDuration.Key);
            Assert.Equal(25f, ConfigDefaultMigrationRules.TrueBodyDuration.LegacyValue, 4);
            Assert.Equal(TrueBodyRules.DurationSeconds, ConfigDefaultMigrationRules.TrueBodyDuration.CurrentValue, 4);
            Assert.Equal(300f, ConfigDefaultMigrationRules.TrueBodyDuration.CurrentValue, 4);
            Assert.Equal(ConfigDefaultMigrationRules.VersionSeven, ConfigDefaultMigrationRules.TrueBodyDuration.IntroducedInVersion);

            float migrated;
            Assert.True(ConfigDefaultMigrationRules.TryMigrate(6, ConfigDefaultMigrationRules.TrueBodyDuration, 25f, out migrated));
            Assert.Equal(300f, migrated, 4);
        }

        // 情形 ②：玩家自定义过（例如 45 / 120）⇒ 一律不覆盖（迁移只认「恰好等于旧出厂值」）
        [Theory]
        [InlineData(45f)]
        [InlineData(120f)]
        [InlineData(25.5f)]     // 微调也算自定义（容差 1e-4）
        [InlineData(1f)]
        public void VersionSeven_TrueBodyDuration_CustomisedValueIsNeverOverwritten(float custom)
        {
            float migrated;
            Assert.False(ConfigDefaultMigrationRules.TryMigrate(6, ConfigDefaultMigrationRules.TrueBodyDuration, custom, out migrated));
            Assert.Equal(custom, migrated, 4);
        }

        // 情形 3：版本 >= 当前版本（v13 后）幂等——即使玩家后来手动把值调回 25，也不再被改写
        [Theory]
        [InlineData(13)]
        [InlineData(14)]
        public void VersionSeven_TrueBodyDuration_IsIdempotentAtOrAboveSeven(int storedVersion)
        {
            float migrated;
            Assert.False(ConfigDefaultMigrationRules.TryMigrate(storedVersion, ConfigDefaultMigrationRules.TrueBodyDuration, 25f, out migrated));
            Assert.Equal(25f, migrated, 4);
            Assert.False(ConfigDefaultMigrationRules.ShouldMigrate(storedVersion));
        }

        // 边界：v6 cfg 只评估第 7 版新增项，绝不再碰第 2~6 版旧默认值
        [Fact]
        public void VersionSixConfig_OnlyMigratesTheVersionSevenRule()
        {
            float migrated;
            Assert.False(ConfigDefaultMigrationRules.TryMigrate(6, ConfigDefaultMigrationRules.SpiritRegenPerLevel, 0.04f, out migrated));
            Assert.Equal(0.04f, migrated, 6);
            Assert.True(ConfigDefaultMigrationRules.TryMigrate(6, ConfigDefaultMigrationRules.TrueBodyDuration, 25f, out migrated));
            Assert.Equal(300f, migrated, 4);
        }

        // 新规则的目标值必须与 Core 真源/宿主 BindRule 默认值同源（禁两处各写一份）
        [Fact]
        public void VersionFiveRules_TargetAffixSingleSources()
        {
            Assert.Equal("词缀.各档词缀数量", ConfigDefaultMigrationRules.AffixTiers.Key);
            Assert.Equal(ConfigDefaultMigrationRules.VersionFive, ConfigDefaultMigrationRules.AffixTiers.IntroducedInVersion);
            Assert.Equal(Affix.DefaultTierSpec, ConfigDefaultMigrationRules.AffixTiers.CurrentValue);
            // 新串必须是 6 段、且能被 Core 解析器认可（否则迁移后仍会回退+告警）
            var parsed = Affix.ParseTierSpec(ConfigDefaultMigrationRules.AffixTiers.CurrentValue);
            Assert.False(parsed.UsedFallback);
            Assert.Equal(MonsterScalingRules.RingTierNames.Length, parsed.Max.Length);
            Assert.Equal(7, parsed.Max[5]);   // 百万年档上限

            Assert.Equal("词缀.最大词缀数", ConfigDefaultMigrationRules.AffixMax.Key);
            Assert.Equal(ConfigDefaultMigrationRules.VersionFive, ConfigDefaultMigrationRules.AffixMax.IntroducedInVersion);
            Assert.Equal(Affix.MaxAffixCap, ConfigDefaultMigrationRules.AffixMax.CurrentValue);
            // 帽必须 ≥ 百万年档上限，否则 7 条会被截断
            Assert.True(ConfigDefaultMigrationRules.AffixMax.CurrentValue >= parsed.Max[parsed.Max.Length - 1]);
        }

        // 真值表：旧出厂串 -> 新串；自定义 5 段 / 自定义 6 段 / 已是新串 -> 一律不动
        [Theory]
        [InlineData("0-1,1-2,2-3,3-4,4-5", true)]            // 旧出厂串
        [InlineData("0-1,1-2,2-3,3-4,4-5,5-7", false)]       // 已是新出厂串
        [InlineData("0-1,1-2,2-3,3-4,5-6", false)]           // 玩家自定义 5 段（只改十万年档）
        [InlineData("0-0,1-1,2-2,3-3,4-4", false)]           // 玩家自定义 5 段（全改）
        [InlineData("0-1,1-2,2-3,3-4,4-6,6-8", false)]       // 玩家自定义 6 段
        [InlineData(" 0-1,1-2,2-3,3-4,4-5 ", true)]          // 旧出厂串（前后空格 Trim 后相同）
        [InlineData("", false)]
        public void AffixTiersRule_OnlyRewritesExactLegacyFactoryString(string currentValue, bool expectMigrate)
        {
            string migratedText;
            bool migrated = ConfigDefaultMigrationRules.TryMigrate(4, ConfigDefaultMigrationRules.AffixTiers, currentValue, out migratedText);
            Assert.Equal(expectMigrate, migrated);
            if (expectMigrate)
            {
                Assert.Equal(Affix.DefaultTierSpec, migratedText);
                // 迁移后的值必须被消费侧接受（不回退、不告警）
                Assert.False(Affix.ParseTierSpec(migratedText).UsedFallback);
            }
            else
            {
                Assert.Equal(currentValue, migratedText);
            }
        }

        // 版本闸门：v5 的 cfg 不再评估本规则（玩家手改回旧 5 段串也不重写，靠运行时回退+告警兜底）
        [Theory]
        [InlineData(5, false)]
        [InlineData(6, false)]
        [InlineData(4, true)]
        [InlineData(3, true)]
        [InlineData(0, true)]
        public void AffixTiersRule_VersionGate(int storedVersion, bool expectMigrate)
        {
            string migratedText;
            Assert.Equal(expectMigrate, ConfigDefaultMigrationRules.TryMigrate(storedVersion, ConfigDefaultMigrationRules.AffixTiers, ConfigDefaultMigrationRules.AffixTiers.LegacyValue, out migratedText));
        }

        // 帽 6 -> 7 真值表：仅当仍是旧出厂值 6 才抬；其它（含玩家自己调低到 5/调高到 9）一律不动
        [Theory]
        [InlineData(6, true)]
        [InlineData(7, false)]
        [InlineData(5, false)]
        [InlineData(9, false)]
        [InlineData(0, false)]
        [InlineData(-1, false)]
        public void AffixMaxRule_OnlyRaisesExactLegacyCap(int currentValue, bool expectMigrate)
        {
            int migratedValue;
            bool migrated = ConfigDefaultMigrationRules.TryMigrate(4, ConfigDefaultMigrationRules.AffixMax, currentValue, out migratedValue);
            Assert.Equal(expectMigrate, migrated);
            Assert.Equal(expectMigrate ? Affix.MaxAffixCap : currentValue, migratedValue);
        }

        // 链锁：v4 cfg 全流程迁移后，读档值 = 新出厂默认，而且消费侧（CountForYear）真的按 6 档掷出百万年 5–7
        [Fact]
        public void VersionFourCfg_MigratesAffixKeys_AndConsumerSeesSixTiers()
        {
            var stored = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { "词缀.各档词缀数量", "0-1,1-2,2-3,3-4,4-5" },
                { "词缀.最大词缀数", "6" },
                { "词缀.精英额外词缀", "1-2" },        // 本波未动的兄弟键（不得被任何规则命中）
            };

            string tierText;
            Assert.True(ConfigDefaultMigrationRules.TryMigrate(4, ConfigDefaultMigrationRules.AffixTiers, stored["词缀.各档词缀数量"], out tierText));
            stored["词缀.各档词缀数量"] = tierText;

            int capValue;
            Assert.True(ConfigDefaultMigrationRules.TryMigrate(4, ConfigDefaultMigrationRules.AffixMax, int.Parse(stored["词缀.最大词缀数"], CultureInfo.InvariantCulture), out capValue));
            stored["词缀.最大词缀数"] = capValue.ToString(CultureInfo.InvariantCulture);

            Assert.Equal(Affix.DefaultTierSpec, stored["词缀.各档词缀数量"]);
            Assert.Equal("7", stored["词缀.最大词缀数"]);
            Assert.Equal("1-2", stored["词缀.精英额外词缀"]);
            // 不得有规则指向精英额外词缀键（本波零改动）
            Assert.DoesNotContain(ConfigDefaultMigrationRules.StringRules, r => r.Key == "词缀.精英额外词缀");

            // 消费侧：用迁移后的串与帽，百万年真的能到 7 条（迁移与消费链闭合）
            Assert.Equal(7, Affix.CountForYear(1500000, false, (lo, hi) => hi - 1, stored["词缀.各档词缀数量"]));
            Assert.Equal(7, Affix.CountForYear(1500000, true, (lo, hi) => hi - 1, stored["词缀.各档词缀数量"], "1-2", capValue));
        }

        // 真实场景演练：一份 v0.90.0 老 cfg（部分键未改、部分键玩家自定义），只升级未改过的
        [Fact]
        public void MixedConfig_UpgradesOnlyUntouchedDefaults()
        {
            var stored = new Dictionary<string, float>(StringComparer.Ordinal)
            {
                { "成长.击杀基础经验", 10f },     // 未自定义 -> 升级到 30
                { "成长.升级经验基数", 120f },   // 玩家自定义 -> 保留
                { "成长.升级经验指数", 1.35f },   // 未自定义 -> 升级到 0.9
                { "魂力.基础上限", 50f },       // 未自定义 -> 升级到 80
                { "魂力.每级上限", 2f },    // 未自定义 -> 升级到 2.5
                { "魂力.每秒回复", 2.5f },     // 玩家自定义 -> 保留
                { "魂技.年限倍率步长", 10f },   // 未自定义 -> 升级到 15
                { "魂技.年限倍率上限", 100f },   // 未自定义 -> 升级到 60
                { "魂力.每级回复加成", 0.04f },   // 未自定义 -> 升级到 SpiritRules.DefaultRegenPerLevel（F9 起 0.005）
                { "魂力.每环回复加成", 0.10f },   // 未自定义 -> 升级到 SpiritRules.DefaultRegenPerRing（0.04）
                { "武魂.真身持续秒数", 25f },      // 未自定义 -> 升级到 300（第 7 版，需求 truebody-v1 §B1）
                { "武魂.真身冷却秒数", 900f },      // 未自定义但无规则命中（冷却未改定）-> 保留
                { "魂环.精英怪概率", 0.08f },       // 未自定义 -> 升级到 0.01（第 9 版，S17）
                { "怪物年份.年份随机偏向", 2.2f },   // 未自定义 -> 升级到 3.0（第 9 版，S17）
                { "治理-积分额度." + SkillIntegralQuotaValues.KeyBasicScore, 20f },            // 未自定义 -> 升级到 8（第 12 版）
                { "治理-积分额度." + SkillIntegralQuotaValues.KeyNormalYearQuotaBase, 3.4f },  // 未自定义 -> 升级到 6.5（第 12 版）
                { "治理-积分分母.res_all_pct", 40f },       // 未自定义 -> 升级到 16（第 12 版）
                { "治理-积分分母.phys_res_pct", 40f },      // 未自定义 -> 升级到 16（第 12 版）
                { "治理-积分分母.crit_chance_pct", 10f },   // 未自定义 -> 升级到 20（第 12 版）
                { "治理-积分分母.attack_speed_pct", 40f },  // 未自定义 -> 升级到 20（第 12 版）
            };
            string storedDeepNorth = "1000-9000,10000-20000"; // 玩家自定义 -> 保留

            int migratedCount = 0;
            foreach (var rule in ConfigDefaultMigrationRules.FloatRules)
            {
                float migratedValue;
                if (!ConfigDefaultMigrationRules.TryMigrate(0, rule, stored[rule.Key], out migratedValue)) continue;
                stored[rule.Key] = migratedValue;
                migratedCount++;
            }

            string migratedText;
            if (ConfigDefaultMigrationRules.TryMigrate(0, ConfigDefaultMigrationRules.DeepNorth, storedDeepNorth, out migratedText))
            {
                storedDeepNorth = migratedText;
                migratedCount++;
            }

            Assert.Equal(17, migratedCount);
            Assert.Equal(ConfigDefaultMigrationRules.EliteChance.CurrentValue, stored["魂环.精英怪概率"], 4);
            Assert.Equal(MonsterScalingRules.DefaultEliteChance, stored["魂环.精英怪概率"], 4);
            Assert.Equal(0.01f, stored["魂环.精英怪概率"], 4);
            Assert.Equal(MonsterScalingRules.DefaultYearSkew, stored["怪物年份.年份随机偏向"], 4);
            Assert.Equal(3.0f, stored["怪物年份.年份随机偏向"], 4);
            Assert.Equal(30f, stored["成长.击杀基础经验"], 4);
            Assert.Equal(120f, stored["成长.升级经验基数"], 4);
            Assert.Equal(0.90f, stored["成长.升级经验指数"], 4);
            Assert.Equal(80f, stored["魂力.基础上限"], 4);
            Assert.Equal(2.5f, stored["魂力.每级上限"], 4);
            Assert.Equal(2.5f, stored["魂力.每秒回复"], 4);
            Assert.Equal(15f, stored["魂技.年限倍率步长"], 4);
            Assert.Equal(60f, stored["魂技.年限倍率上限"], 4);
            Assert.Equal(SpiritRules.DefaultRegenPerLevel, stored["魂力.每级回复加成"], 4);
            Assert.Equal(SpiritRules.DefaultRegenPerRing, stored["魂力.每环回复加成"], 4);
            // 第 7 版：真身时长 25 -> 300；兄弟键（冷却）不在规则表里，必须原样保留
            Assert.Equal(300f, stored["武魂.真身持续秒数"], 4);
            Assert.Equal(900f, stored["武魂.真身冷却秒数"], 4);
            Assert.Equal("1000-9000,10000-20000", storedDeepNorth);
            // 第 12 版：6 个积分键均从未自定义 -> 迁到新默认
            Assert.Equal(8f, stored["治理-积分额度." + SkillIntegralQuotaValues.KeyBasicScore], 4);
            Assert.Equal(6.5f, stored["治理-积分额度." + SkillIntegralQuotaValues.KeyNormalYearQuotaBase], 4);
            Assert.Equal(16f, stored["治理-积分分母.res_all_pct"], 4);
            Assert.Equal(16f, stored["治理-积分分母.phys_res_pct"], 4);
            Assert.Equal(20f, stored["治理-积分分母.crit_chance_pct"], 4);
            Assert.Equal(20f, stored["治理-积分分母.attack_speed_pct"], 4);
        }

        // 验收点 3：version >= 2 后幂等 —— 即使用户后来自己把值调回旧默认值（80f / 旧区间）也不再改写
        [Fact]
        public void AlreadyMigratedConfig_IsIdempotent_EvenWhenPlayerRevertsToLegacyDefault()
        {
            int version = ConfigDefaultMigrationRules.CurrentDefaultsVersion;

            foreach (var rule in ConfigDefaultMigrationRules.FloatRules)
            {
                float migratedValue;
                Assert.False(ConfigDefaultMigrationRules.TryMigrate(version, rule, rule.LegacyValue, out migratedValue), rule.Key);
                Assert.Equal(rule.LegacyValue, migratedValue, 4);

                Assert.False(ConfigDefaultMigrationRules.TryMigrate(version, rule, rule.CurrentValue, out migratedValue), rule.Key);
                Assert.Equal(rule.CurrentValue, migratedValue, 4);
            }

            string migratedText;
            Assert.False(ConfigDefaultMigrationRules.TryMigrate(version, ConfigDefaultMigrationRules.DeepNorth, ConfigDefaultMigrationRules.DeepNorth.LegacyValue, out migratedText));
            Assert.Equal(ConfigDefaultMigrationRules.DeepNorth.LegacyValue, migratedText);
        }

        // 日志文本固定用 InvariantCulture：中文/英文系统下都不能把 0.9 写成 "0,9"
        [Fact]
        public void FormatValue_UsesInvariantCulture()
        {
            Assert.Equal("1.35", ConfigDefaultMigrationRules.XpCurvePow.LegacyText);
            Assert.Equal("0.9", ConfigDefaultMigrationRules.XpCurvePow.CurrentText);
            Assert.Equal("2", ConfigDefaultMigrationRules.SpiritRegen.LegacyText);
            Assert.Equal("3", ConfigDefaultMigrationRules.SpiritRegen.CurrentText);
            Assert.Equal("2.5", ConfigDefaultMigrationRules.SpiritPerLevel.CurrentText);
            Assert.Equal("100", ConfigDefaultMigrationRules.YearMulMaxPct.LegacyText);
            Assert.Equal("60", ConfigDefaultMigrationRules.YearMulMaxPct.CurrentText);
            Assert.Equal("15", ConfigDefaultMigrationRules.YearMulStepPct.CurrentText);
        }

        // ============================================================================================
        // 宿主接线锁（T4-a R1 致命项根因）
        // ============================================================================================
        //
        // 为什么必须要这条：迁移规则表在 Core，真正改 cfg 值是宿主 `DouluoDalu.MigrateLegacyConfigDefaults`
        // 里逐条 `migrated += MigrateDefault(<规则>, <cfg 条目>, storedVersion)` 接线。T4-a 首版只登记了
        // `TrueBodyDuration` 规则，却漏了接线；而该方法结尾会**无条件**把 `CfgBalanceDefaultsVersion` 写成
        // `CurrentDefaultsVersion` ⇒ 老玩家首次启动就把这一版「用掉」了，之后 `ShouldMigrate` 恒 false，
        // 25 被永久保留，补接线也救不回来（只能再升一版）。所以「表里有一条、宿主漏接」必须是编译期抓不住的**测试红**。
        //
        // 判据（双面，缺一不可）：
        //   ① **逐条**：反射枚举规则表里**每一条**规则字段名，要求宿主出现 `MigrateDefault(<类型>.<字段名>,`。
        //      用反射而非手写名单 ⇒ 未来新增规则自动进必接面（忘接线立刻红，不需要有人去改测试）。
        //   ② **总数**：`MigrateDefault(ConfigDefaultMigrationRules.` 的出现次数 == RuleCount。
        //      逐条 Contains 抓不到「同一规则接两次、另一条漏接」（总数仍是 23）；总数量能抓。
        [Fact]
        public void HostWiring_EveryRuleInTheTableIsActuallyMigrated()
        {
            string host = ReadSource("src", "DouluoDalu.cs");

            // 规则表字段（DeepNorth/BlackForest/.../AffixMax/FoodQuick1/...）——排除只读清单本身（非规则类型）
            string[] ruleFields = typeof(ConfigDefaultMigrationRules)
                .GetFields(BindingFlags.Public | BindingFlags.Static)
                .Where(f => typeof(FloatDefaultRule).IsAssignableFrom(f.FieldType)
                    || typeof(StringDefaultRule).IsAssignableFrom(f.FieldType)
                    || typeof(IntDefaultRule).IsAssignableFrom(f.FieldType)
                    || typeof(ShortcutDefaultRule).IsAssignableFrom(f.FieldType))
                .Select(f => f.Name)
                .ToArray();

            // 口实一：RuleCount 与「规则字段数」必须一致，否则两套口径已经劈了
            Assert.Equal(ConfigDefaultMigrationRules.RuleCount, ruleFields.Length);
            // F9（D21 魂力回速①）：新增 v11 规则 ⇒ 规则字段 39->40
            // 2026-12-22 v12 批：新增 6 条积分规则 ⇒ 规则字段 40->46
            // 2026-12-31 v13 批（mp-client-restrict-relax）：新增 3 条 Int 规则 ⇒ 规则字段 46->49
            Assert.Equal(49, ruleFields.Length);

            // 口实二：每一条都必须接到宿主
            foreach (string name in ruleFields)
            {
                Assert.Contains("MigrateDefault(ConfigDefaultMigrationRules." + name + ",", host);
            }

            // 口实三：每条只能接一次（防「接重一条、漏接一条」抵消）
            Assert.Equal(ConfigDefaultMigrationRules.RuleCount, CountOf(host, "MigrateDefault(ConfigDefaultMigrationRules."));
        }

        // 第 7 版真身时长必须接在**真的那个 cfg 条目**上（接错条目会让迁移改写别的键）
        [Fact]
        public void HostWiring_TrueBodyDurationIsBoundToCfgTrueBodySeconds()
        {
            string host = ReadSource("src", "DouluoDalu.cs");
            Assert.Contains("MigrateDefault(ConfigDefaultMigrationRules.TrueBodyDuration, CfgTrueBodySeconds, storedVersion)", host);
            // 防止那行写到别的条目上（逐条 Contains 锁不到「接错目标」）
            Assert.Equal(1, CountOf(host, "ConfigDefaultMigrationRules.TrueBodyDuration, CfgTrueBodySeconds,"));
        }

        // 日志分母口径：migrated 的上限是**不同 cfg 键数**（22）而不是规则条数（23）
        [Fact]
        public void DistinctKeyCount_IsTheReachableUpperBoundOfMigrated()
        {
            // [规格同步 · mp-client-restrict-relax R5/R9 v13] RuleCount 46→49、DistinctKeyCount 36→39（3 条新 Int 规则各用全新键；
            // 差值 49−39 仍 = 10，与审察 B-2 订正一致，本断言不改）
            Assert.Equal(39, ConfigDefaultMigrationRules.DistinctKeyCount);
            // 49 条规则里：极北键 3 条（v2/v4/v10）、其余 7 个生态键各 2 条（v4/v10）、
            // 「魂力.每级回复加成」2 条（v6 0.04 / v11 0.015，同一键不增 DistinctKeyCount）
            // ⇒ 重复数 = 49 − 39 = 10。
            Assert.Equal(10, ConfigDefaultMigrationRules.RuleCount - ConfigDefaultMigrationRules.DistinctKeyCount);

            // 逐条喂旧出厂值：每条规则确实都能命中 ⇒ 规则层上限是 RuleCount，没有死规则
            int hit = 0;
            foreach (var rule in ConfigDefaultMigrationRules.StringRules)
                if (ConfigDefaultMigrationRules.TryMigrate(0, rule, rule.LegacyValue, out _)) hit++;
            foreach (var rule in ConfigDefaultMigrationRules.FloatRules)
                if (ConfigDefaultMigrationRules.TryMigrate(0, rule, rule.LegacyValue, out _)) hit++;
            foreach (var rule in ConfigDefaultMigrationRules.IntRules)
                if (ConfigDefaultMigrationRules.TryMigrate(0, rule, rule.LegacyValue, out _)) hit++;
            foreach (var rule in ConfigDefaultMigrationRules.ShortcutRules)
                if (ConfigDefaultMigrationRules.TryMigrate(0, rule, rule.LegacyMainKey, 0, out _, out _)) hit++;
            Assert.Equal(ConfigDefaultMigrationRules.RuleCount, hit);

            // 而单份 cfg 里极北只能有一个值：三条规则的旧串互斥，必然只命中一条 ⇒ 真实上限 = DistinctKeyCount
            string migratedText;
            Assert.True(ConfigDefaultMigrationRules.TryMigrate(0, ConfigDefaultMigrationRules.DeepNorth,
                ConfigDefaultMigrationRules.DeepNorth.LegacyValue, out migratedText));
            Assert.False(ConfigDefaultMigrationRules.TryMigrate(0, ConfigDefaultMigrationRules.DeepNorthV4,
                migratedText, out _), "极北同键两条规则的旧串必须互斥，否则日志分母的推导不成立");
            Assert.False(ConfigDefaultMigrationRules.TryMigrate(0, ConfigDefaultMigrationRules.DeepNorthV10,
                migratedText, out _), "极北同键三条规则的旧串必须互斥");

            // 按宿主顺序逐键模拟一份单 cfg：同一键的多个旧串不能同时命中
            var keyGroups = new Dictionary<string, List<StringDefaultRule>>(StringComparer.Ordinal);
            foreach (var r in ConfigDefaultMigrationRules.StringRules)
            {
                if (!keyGroups.TryGetValue(r.Key, out var list)) { list = new List<StringDefaultRule>(); keyGroups[r.Key] = list; }
                list.Add(r);
            }
            foreach (var kv in keyGroups)
            {
                if (kv.Value.Count < 2) continue;
                string expectedFinal = kv.Value[kv.Value.Count - 1].CurrentValue;
                foreach (var seed in kv.Value)
                {
                    string value = seed.LegacyValue;
                    int hits = 0;
                    foreach (var rule in kv.Value)
                    {
                        if (!ConfigDefaultMigrationRules.TryMigrate(0, rule, value, out string next)) continue;
                        value = next;
                        hits++;
                    }
                    Assert.Equal(1, hits);
                    Assert.Equal(expectedFinal, value);
                }
            }
        }

        // 宿主日志的分母必须是 DistinctKeyCount（防止日后又改回 RuleCount 导致永远差一）
        [Fact]
        public void HostWiring_LogDenominatorIsDistinctKeyCount()
        {
            string host = ReadSource("src", "DouluoDalu.cs");
            Assert.Contains("migrated \" + migrated + \"/\" + ConfigDefaultMigrationRules.DistinctKeyCount", host);
            Assert.DoesNotContain("migrated \" + migrated + \"/\" + ConfigDefaultMigrationRules.RuleCount", host);
        }

        // ============================================================================================
        // 第 8 版：食物/箭矢快捷默认键 F1~F6 -> Alt+1~Alt+6（2026-12-16 尘直接要求）
        // ============================================================================================

        // 情形 ①：cfg 里仍是旧出厂单键 F1~F6 且无任何修饰键 ⇒ 迁到 Alpha1~6 + LeftAlt
        [Fact]
        public void VersionEight_QuickbarShortcut_LegacySingleKeyMigratesToAltCombo()
        {
            Assert.Equal("按键.食物快捷1", ConfigDefaultMigrationRules.FoodQuick1.Key);
            Assert.Equal("按键.食物快捷2", ConfigDefaultMigrationRules.FoodQuick2.Key);
            Assert.Equal("按键.食物快捷3", ConfigDefaultMigrationRules.FoodQuick3.Key);
            Assert.Equal("按键.箭矢快捷1", ConfigDefaultMigrationRules.ArrowQuick1.Key);
            Assert.Equal("按键.箭矢快捷2", ConfigDefaultMigrationRules.ArrowQuick2.Key);
            Assert.Equal("按键.箭矢快捷3", ConfigDefaultMigrationRules.ArrowQuick3.Key);
            Assert.All(ConfigDefaultMigrationRules.ShortcutRules, r =>
            {
                Assert.Equal(ConfigDefaultMigrationRules.VersionEight, r.IntroducedInVersion);
                Assert.Equal("LeftAlt", r.CurrentModifier);
            });

            string[] legacyMains = { "F1", "F2", "F3", "F4", "F5", "F6" };
            string[] newMains = { "Alpha1", "Alpha2", "Alpha3", "Alpha4", "Alpha5", "Alpha6" };
            for (int i = 0; i < ConfigDefaultMigrationRules.ShortcutRules.Count; i++)
            {
                ShortcutDefaultRule rule = ConfigDefaultMigrationRules.ShortcutRules[i];
                Assert.Equal(legacyMains[i], rule.LegacyMainKey);
                Assert.Equal(newMains[i], rule.CurrentMainKey);
                Assert.Equal(legacyMains[i], rule.LegacyText);
                Assert.Equal(newMains[i] + " + LeftAlt", rule.CurrentText);

                string main;
                string mod;
                Assert.True(ConfigDefaultMigrationRules.TryMigrate(7, rule, legacyMains[i], 0, out main, out mod), rule.Key);
                Assert.Equal(newMains[i], main);
                Assert.Equal("LeftAlt", mod);
            }
        }

        // 情形 ②：玩家自定义过（换成别的单键 / 带任何修饰键的组合 / 空键）⇒ 一律不覆盖
        [Theory]
        [InlineData("F1", 1)]     // Ctrl+F1：带修饰键，不是旧出厂单键
        [InlineData("F2", 2)]
        [InlineData("K", 0)]      // 自定义单键
        [InlineData("F7", 0)]    // 自定义单键
        [InlineData("Alpha1", 0)] // 已改到新主键但无修饰键：不命中旧值
        [InlineData("None", 0)]  // 未绑键
        [InlineData("", 0)]
        public void VersionEight_QuickbarShortcut_CustomizedValueIsNeverOverwritten(string mainKey, int modifierCount)
        {
            string main;
            string mod;
            Assert.False(ConfigDefaultMigrationRules.TryMigrate(7, ConfigDefaultMigrationRules.FoodQuick1, mainKey, modifierCount, out main, out mod));
            Assert.Equal(mainKey, main);
            Assert.Null(mod);
        }

        // 情形 3：版本 >= 当前版本（v13 后）幂等——玩家之后手动改回 F1 也不再被改写
        [Theory]
        [InlineData(13)]
        [InlineData(14)]
        public void VersionEight_QuickbarShortcut_IsIdempotentAtOrAboveEight(int storedVersion)
        {
            string main;
            string mod;
            Assert.False(ConfigDefaultMigrationRules.TryMigrate(storedVersion, ConfigDefaultMigrationRules.FoodQuick1, "F1", 0, out main, out mod));
            Assert.Equal("F1", main);
            Assert.Null(mod);
            Assert.False(ConfigDefaultMigrationRules.ShouldMigrate(storedVersion));
        }

        // 边界：v7 cfg 只评估第 8 版六条快捷栏规则，绝不再碰第 2~7 版旧默认值
        [Fact]
        public void VersionSevenConfig_OnlyMigratesTheVersionEightRules()
        {
            string main;
            string mod;
            // 旧版规则：v7 cfg 已评估过，即使值恰好是旧默认值也不再改写
            Assert.False(ConfigDefaultMigrationRules.TryMigrate(7, ConfigDefaultMigrationRules.TrueBodyDuration, 25f, out _));
            Assert.True(ConfigDefaultMigrationRules.TryMigrate(7, ConfigDefaultMigrationRules.FoodQuick1, "F1", 0, out main, out mod));
            Assert.Equal("Alpha1", main);
            Assert.Equal("LeftAlt", mod);
            // 第 8 版规则：v7 cfg 必须升级
            Assert.True(ConfigDefaultMigrationRules.TryMigrate(7, ConfigDefaultMigrationRules.ArrowQuick3, "F6", 0, out main, out mod));
            Assert.Equal("Alpha6", main);
            Assert.Equal("LeftAlt", mod);
            // 玩家自定义（不是旧出厂单键）一律不动
            Assert.False(ConfigDefaultMigrationRules.TryMigrate(7, ConfigDefaultMigrationRules.ArrowQuick3, "X", 0, out main, out mod));
            Assert.Equal("X", main);
        }

        // 第 8 版六条必须分别接在**真的那个 cfg 条目**上（接错会造成迁移改写别的键）
        [Fact]
        public void HostWiring_QuickbarShortcutsAreBoundToTheirOwnEntries()
        {
            string host = ReadSource("src", "DouluoDalu.cs");
            Assert.Contains("MigrateDefault(ConfigDefaultMigrationRules.FoodQuick1, CfgFoodQuickKeys[0], storedVersion)", host);
            Assert.Contains("MigrateDefault(ConfigDefaultMigrationRules.FoodQuick2, CfgFoodQuickKeys[1], storedVersion)", host);
            Assert.Contains("MigrateDefault(ConfigDefaultMigrationRules.FoodQuick3, CfgFoodQuickKeys[2], storedVersion)", host);
            Assert.Contains("MigrateDefault(ConfigDefaultMigrationRules.ArrowQuick1, CfgArrowQuickKeys[0], storedVersion)", host);
            Assert.Contains("MigrateDefault(ConfigDefaultMigrationRules.ArrowQuick2, CfgArrowQuickKeys[1], storedVersion)", host);
            Assert.Contains("MigrateDefault(ConfigDefaultMigrationRules.ArrowQuick3, CfgArrowQuickKeys[2], storedVersion)", host);
            // 六个目标键名在迁移重载里必须是 ShortcutDefaultRule（与 Float/String/Int 分开，不得误绑到同名的其它重载）
            Assert.Contains("private int MigrateDefault(ShortcutDefaultRule rule, ConfigEntry<KeyboardShortcut> entry, int storedVersion)", host);
        }

        // v12 六条必须分别接在**真的那个 cfg 条目**上（接错会造成迁移改写别的键；尤其 res_all_pct 等 wire
        // 在 [治理-被动费率] 段也有同名键，所以必须走 s_quotaEntries / s_statDenominators 条目对象，不得按裸键名找）
        [Fact]
        public void HostWiring_V12IntegralRulesBoundToGovernanceEntries()
        {
            string host = ReadSource("src", "DouluoDalu.cs");
            Assert.Contains("MigrateDefault(ConfigDefaultMigrationRules.IntegralBasicScore, SkillGovernanceConfig.QuotaEntry(SkillIntegralQuotaValues.KeyBasicScore), storedVersion)", host);
            Assert.Contains("MigrateDefault(ConfigDefaultMigrationRules.IntegralNormalYearBase, SkillGovernanceConfig.QuotaEntry(SkillIntegralQuotaValues.KeyNormalYearQuotaBase), storedVersion)", host);
            Assert.Contains("MigrateDefault(ConfigDefaultMigrationRules.IntegralDenomResAllPct, SkillGovernanceConfig.IntegralDenominatorEntry(\"res_all_pct\"), storedVersion)", host);
            Assert.Contains("MigrateDefault(ConfigDefaultMigrationRules.IntegralDenomPhysResPct, SkillGovernanceConfig.IntegralDenominatorEntry(\"phys_res_pct\"), storedVersion)", host);
            Assert.Contains("MigrateDefault(ConfigDefaultMigrationRules.IntegralDenomCritChancePct, SkillGovernanceConfig.IntegralDenominatorEntry(\"crit_chance_pct\"), storedVersion)", host);
            Assert.Contains("MigrateDefault(ConfigDefaultMigrationRules.IntegralDenomAttackSpeedPct, SkillGovernanceConfig.IntegralDenominatorEntry(\"attack_speed_pct\"), storedVersion)", host);
            // 逐条唯一（防接重/接错目标）
            Assert.Equal(1, CountOf(host, "ConfigDefaultMigrationRules.IntegralBasicScore,"));
            Assert.Equal(1, CountOf(host, "ConfigDefaultMigrationRules.IntegralNormalYearBase,"));
            Assert.Equal(1, CountOf(host, "ConfigDefaultMigrationRules.IntegralDenomResAllPct,"));
            Assert.Equal(1, CountOf(host, "ConfigDefaultMigrationRules.IntegralDenomPhysResPct,"));
            Assert.Equal(1, CountOf(host, "ConfigDefaultMigrationRules.IntegralDenomCritChancePct,"));
            Assert.Equal(1, CountOf(host, "ConfigDefaultMigrationRules.IntegralDenomAttackSpeedPct,"));
        }

        // 顺序锁（B1 阻断项根因）：治理配置绑定必须先于 PruneOrphanedConfigEntries（否则 115 键被当孤儿清掉、
        // 玩家自定义值灭值 + v12 迁移看不到真旧值），也必须先于 MigrateLegacyConfigDefaults（迁移要按真条目迁），
        // 且全局只调一次（Awake 里不得再调第二份）。
        [Fact]
        public void HostWiring_GovernanceBindingsPrecedePruneAndDefaultMigration()
        {
            string host = ReadSource("src", "DouluoDalu.cs");
            const string bindGov = "SkillGovernanceConfig.Bind(this);";
            const string bindDenom = "SkillGovernanceConfig.BindIntegralDenominators(this);";
            const string bindPassive = "SkillGovernanceConfig.BindPassiveRates(this);";
            Assert.Equal(1, CountOf(host, bindGov));
            Assert.Equal(1, CountOf(host, bindDenom));
            Assert.Equal(1, CountOf(host, bindPassive));
            int gov = host.IndexOf(bindGov, StringComparison.Ordinal);
            int denom = host.IndexOf(bindDenom, StringComparison.Ordinal);
            int passive = host.IndexOf(bindPassive, StringComparison.Ordinal);
            int migrate = host.IndexOf("MigrateLegacyConfigDefaults();", StringComparison.Ordinal);
            int prune = host.IndexOf("PruneOrphanedConfigEntries();", StringComparison.Ordinal);
            Assert.True(gov > 0 && denom > gov && passive > denom, "三份治理绑定顺序异常");
            Assert.True(migrate > passive, "治理绑定必须在 MigrateLegacyConfigDefaults 之前（v12 迁移要按真条目迁）");
            Assert.True(prune > migrate, "MigrateLegacyConfigDefaults 必须在 PruneOrphanedConfigEntries 之前");
            // 治理绑定必须在 legacyReadFailed 守卫之后才能保证「读失败时也绑到（只是不落盘）」？
            // 不：读失败路径也要访问 cfg 字段（Awake 后续 Harmony/面板依赖），所以绑定在守卫之前是刻意的；
            // 这里锁住「绑定在守卫之前」，防将来被误挪到 return 之后。
            int guard = host.IndexOf("if (legacyReadFailed)", StringComparison.Ordinal);
            Assert.True(guard > gov && guard > passive, "治理绑定必须留在 legacyReadFailed 守卫之前（读失败也要完成内存绑定）");
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static int CountOf(string text, string needle)
        {
            int n = 0, i = 0;
            while ((i = text.IndexOf(needle, i, StringComparison.Ordinal)) >= 0) { n++; i += needle.Length; }
            return n;
        }
    }
}
