using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    [Collection("StaticRuntimeState")]
    public sealed class AffixTests : IDisposable
    {
        private readonly bool _origEnglish;

        public AffixTests()
        {
            _origEnglish = L.UseEnglish;
            L.UseEnglish = false;
        }

        public void Dispose()
        {
            L.UseEnglish = _origEnglish;
        }

        [Fact]
        public void CatalogAndCsvRoundtrip_DeduplicateAndSkipInvalidIds()
        {
            Assert.Equal(20, Affix.All.Count);

            var ids = new List<string> { "stout", "sharp", "poison" };
            string csv = Affix.ToCsv(ids);
            Assert.Equal("stout,sharp,poison", csv);

            var parsed = Affix.FromCsv(" stout , unknown , sharp , stout , poison ");
            Assert.Equal(new[] { "stout", "sharp", "poison" }, parsed);
            Assert.Equal("壮硕·锋利·剧毒", Affix.Display(csv));
        }

        [Theory]
        [InlineData("flame", "fire", "烈焰", "Flame")]
        [InlineData("frost", "frost", "冰霜", "Frost")]
        [InlineData("thunder", "lightning", "雷电", "Lightning")]
        [InlineData("poison", "poison", "剧毒", "Poison")]
        [InlineData("stout", "", "", "")]
        public void ElementOf_AndElementName_MapCorrectly(string csv, string expectedElem, string expectedZh, string expectedEn)
        {
            string elem = Affix.ElementOf(csv);
            Assert.Equal(expectedElem, elem);

            L.UseEnglish = false;
            Assert.Equal(expectedZh, Affix.ElementName(elem));

            L.UseEnglish = true;
            Assert.Equal(expectedEn, Affix.ElementName(elem));
        }

        [Theory]
        [InlineData("flame", "res_fire")]
        [InlineData("ironwall", "res_blunt")]
        [InlineData("ironscale", "res_slash")]
        [InlineData("hide", "res_pierce")]
        [InlineData("bark", "res_chop")]
        [InlineData("stout", "hp")]
        [InlineData("sharp", "dmg")]
        [InlineData("", "dmg")]
        public void PassiveBonusOf_MapsExpectedStatSlot(string csv, string expectedSlot)
        {
            Assert.Equal(expectedSlot, Affix.PassiveBonusOf(csv));
        }

        [Fact]
        public void HpMultiplier_AddsSameSideBonus_InsteadOfCompounding()
        {
            // 壮硕 40% -> 1.40；壮硕+坚韧 40+20 = 60% -> 1.60（累乘则为 1.68）
            Assert.Equal(1.40f, Affix.HpMultiplier("stout"), 4);
            Assert.Equal(1.60f, Affix.HpMultiplier("stout,tough"), 4);

            // 四词缀 40+20+20+15 = 95% -> 1.95，仍在封顶内
            Assert.Equal(1.95f, Affix.HpMultiplier("stout,tough,ironwall,plated"), 4);

            // 伤害侧词缀不抬血
            Assert.Equal(1.00f, Affix.HpMultiplier("sharp,heavy"), 4);
            Assert.Equal(1.00f, Affix.HpMultiplier(""), 4);
        }

        [Fact]
        public void HpMultiplier_ClampsSameSideTotalAtOneHundredPercent()
        {
            Assert.Equal(100f, Affix.MaxHpBonusPct, 4);

            // 40+20+20+15+15 = 110% -> 封顶 100% -> 2.00x（累乘会到 ~2.59x）
            Assert.Equal(2.00f, Affix.HpMultiplier("stout,tough,ironwall,plated,ironscale"), 4);

            // 全部加血词缀 150% -> 也只能到 2.00x
            Assert.Equal(2.00f, Affix.HpMultiplier("stout,tough,regen,ironwall,plated,ironscale,hide,bark"), 4);
        }

        [Fact]
        public void DmgMultiplier_AddsSameSideBonus_AndClampsAtSixtyPercent()
        {
            Assert.Equal(60f, Affix.MaxDmgBonusPct, 4);

            // 锋利 25% + 狡诈 10% = 35% -> 1.35
            Assert.Equal(1.35f, Affix.DmgMultiplier("sharp,cunning"), 4);

            // 锋利 25% + 沉重 40% = 65% -> 超出 60% 封顶 -> 1.60（累乘会到 1.75）
            Assert.Equal(1.60f, Affix.DmgMultiplier("sharp,heavy"), 4);
            Assert.Equal(1.60f, Affix.DmgMultiplier("sharp,heavy,frenzy"), 4);

            // 血量侧词缀不抬伤害
            Assert.Equal(1.00f, Affix.DmgMultiplier("stout,tough"), 4);
            Assert.Equal(1.00f, Affix.DmgMultiplier(""), 4);
        }

        [Fact]
        public void SpeedMultiplier_StaysMultiplicativeAndIndependentOfCaps()
        {
            // swift *1.2, heavy *0.85 => 1.02
            Assert.Equal(1.02f, Affix.SpeedMultiplier("swift,heavy"), 4);
            Assert.Equal(1.00f, Affix.SpeedMultiplier("stout"), 4);
        }

        [Fact]
        public void Roll_UsesInjectedRng_RespectsMaxAffixesCap_AndProducesUniqueIds()
        {
            var rng = new Random(12345);
            // 100000y => tier 4 (4-5) + elite (1-2) => capped at 3
            var rolled = Affix.Roll(120000, true, (min, max) => rng.Next(min, max), Affix.DefaultTierSpec, "1-2", 3);

            Assert.Equal(3, rolled.Count);
            Assert.Equal(rolled.Count, new HashSet<string>(rolled).Count);
            Assert.All(rolled, id => Assert.NotNull(Affix.ById(id)));
        }

        [Fact]
        public void Roll_HandlesZeroMaxAffixes_AndTierSelection()
        {
            // 50y => tier 0 (0-1); maxAffixes=0 => always 0 without throwing
            var rolled = Affix.Roll(50, false, (min, max) => max - 1, Affix.DefaultTierSpec, "1-2", 0);
            Assert.Empty(rolled);

            // 500y => tier 1 (1-2); pick min => 1
            var rolledOne = Affix.Roll(500, false, (min, max) => min, Affix.DefaultTierSpec, "1-2", 6);
            Assert.Single(rolledOne);
        }

        // ---------- 词缀扩 6 档（2026-12-03 尘拍板：百万年 5–7 条；切档单源 = MonsterScalingRules.RingTierIndex） ----------

        // ---------- 分档帽（[词缀] 各档词缀帽，2026-12-03 尘拍板：十万年精英封 6、百万年独享 7）----------

        // 出厂帽串：六段、逐位 6/6/6/6/6/7（段数锁同档位串：只认 RingTierNames.Length）
        [Fact]
        public void DefaultTierCapSpec_HasOneSegmentPerRingTier()
        {
            Assert.Equal(MonsterScalingRules.RingTierNames.Length, Affix.DefaultTierCapSpec.Split(',').Length);
            Assert.Equal("6,6,6,6,6,7", Affix.DefaultTierCapSpec);

            var parsed = Affix.ParseTierCaps(Affix.DefaultTierCapSpec);
            Assert.False(parsed.UsedFallback);
            Assert.Equal("", parsed.Reason);
            Assert.Equal(MonsterScalingRules.RingTierNames.Length, parsed.Caps.Length);
            Assert.Equal(new[] { 6, 6, 6, 6, 6, 7 }, parsed.Caps);
            // 百万年档帽必须 ≥ 档位串百万年上限（否则 7 条仍会被帽截断）
            var tierSpec = Affix.ParseTierSpec(Affix.DefaultTierSpec);
            Assert.True(parsed.Caps[parsed.Caps.Length - 1] >= tierSpec.Max[tierSpec.Max.Length - 1]);
        }

        // 坏帽串一律整串回退出厂默认 + 带原因（禁静默全 0）
        [Theory]
        [InlineData("6,6,6,6,6")]          // 5 段
        [InlineData("6,6,6,6,6,7,7")]      // 7 段
        [InlineData("6,6,6,6,6,x")]        // 非整数
        [InlineData("6,6,6,6,6,-1")]       // 负值（本键每段一个数字，负号能真的解析到 → 此分支可达）
        [InlineData("6,6,6,6,6,6-7")]      // 写成分档区间（非单值）
        [InlineData("6,6,6,6,6, ")]        // 空段
        public void ParseTierCaps_Malformed_FallsBackWholeString_WithReason(string spec)
        {
            var parsed = Affix.ParseTierCaps(spec);
            Assert.True(parsed.UsedFallback);
            Assert.NotEqual("", parsed.Reason);
            Assert.Equal(new[] { 6, 6, 6, 6, 6, 7 }, parsed.Caps);
        }

        // 合法自定义帽不回退
        [Fact]
        public void ParseTierCaps_ValidCustom_DoesNotFallBack()
        {
            var parsed = Affix.ParseTierCaps("2,3,4,5,6,7");
            Assert.False(parsed.UsedFallback);
            Assert.Equal("", parsed.Reason);
            Assert.Equal(new[] { 2, 3, 4, 5, 6, 7 }, parsed.Caps);
        }

        // 空串 = 未配置 ⇒ 直接用出厂默认，不算错误、不告警
        [Fact]
        public void ParseTierCaps_Empty_MeansDefaultWithoutWarning()
        {
            var empty = Affix.ParseTierCaps("");
            var dflt = Affix.ParseTierCaps(Affix.DefaultTierCapSpec);
            Assert.False(empty.UsedFallback);
            Assert.Equal("", empty.Reason);
            Assert.Equal(dflt.Caps, empty.Caps);
        }

        // 端到端：坏帽串 ⇒ 一次性告警 + 本会话按出厂帽跑（十万年精英仍封 6，禁静默全 0）
        [Fact]
        public void InvalidTierCapSpec_WarnsOnceAndKeepsFactoryCap()
        {
            var warnings = new List<string>();
            Action<string> original = Affix.WarningSink;
            Affix.WarningSink = m => warnings.Add(m);
            try
            {
                const string bad = "6,6,6";
                Assert.Equal(6, Affix.CountForYear(500000, true, (lo, hi) => hi - 1, Affix.DefaultTierSpec, Affix.DefaultEliteSpec, Affix.MaxAffixCap, bad));
                Assert.Equal(6, Affix.CountForYear(500000, true, (lo, hi) => hi - 1, Affix.DefaultTierSpec, Affix.DefaultEliteSpec, Affix.MaxAffixCap, bad));
                Assert.Single(warnings);
                Assert.Contains("各档词缀帽", warnings[0]);
                Assert.Contains(Affix.DefaultTierCapSpec, warnings[0]);
            }
            finally
            {
                Affix.WarningSink = original;
            }
        }

        // 自定义帽生效（证明消费点真读传入串，不是恒用出厂值）
        [Fact]
        public void CustomTierCapSpec_IsHonored()
        {
            // 百万年档帽压到 6 ⇒ 非精英 / 精英都封 6
            Assert.Equal(6, Affix.CountForYear(1500000, false, (lo, hi) => hi - 1, Affix.DefaultTierSpec, Affix.DefaultEliteSpec, Affix.MaxAffixCap, "6,6,6,6,6,6"));
            Assert.Equal(6, Affix.CountForYear(1500000, true, (lo, hi) => hi - 1, Affix.DefaultTierSpec, Affix.DefaultEliteSpec, Affix.MaxAffixCap, "6,6,6,6,6,6"));
        }

        // 源码锁：档帽消费点唯一，且顺序在全局帽钳之前（先档帽后全局）。
        // 先剔注释再匹配（仓库先例 AimFeedbackRulesTests / AnimLoopEditorTests 的 StripComments）：
        // 否则「注释里引用代码原文」会假红、「消费行被注释掉」会假绿（affix6 记债经验）。
        [Fact]
        public void SourceLock_TierCapConsumedOnceAndBeforeGlobalCap()
        {
            string raw = ReadSource("src", "Core", "Affix.cs");
            string core = StripComments(raw);

            Assert.True(TierCapLockPasses(core), "档帽消费点/钳序源码锁不过：应各一处且先档帽后全局帽");

            // 自证一（封假绿）：把全局帽钳整行注释掉 → 剔注释后该行消失 → 锁必须判红。
            // 用「只命真正代码行」的换行助手，不依赖 Replace 唯一性（真实源码里可能已有注释引用这行）
            string globalCommented = StripComments(CommentOutCodeLine(raw, "if (n > maxAffixes) n = maxAffixes;"));
            Assert.NotEqual(core, globalCommented);
            Assert.False(TierCapLockPasses(globalCommented), "注释掉全局帽钳后锁必须变红（否则「写了没人调」防不住）");

            // 自证二（封假红）：在文件末尾追加一段注释引用三行代码原文 → 剔注释后计数仍为 1 → 锁必须仍然绿
            string quotedInComment = StripComments(raw
                + "\n// 注释引用：int tierCap = s_tierCap[tier]; if (n > tierCap) n = tierCap; if (n > maxAffixes) n = maxAffixes;\n");
            Assert.True(TierCapLockPasses(quotedInComment), "注释里引用代码原文不得假红");
        }

        // 把「整行恰等于 codeLine 的非注释代码行」注释掉（只动第一处）；注释行以 // 开头，不会被命中
        private static string CommentOutCodeLine(string text, string codeLine)
        {
            var lines = text.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                if (lines[i].Trim() == codeLine)
                {
                    lines[i] = "// " + lines[i];
                    break;
                }
            }
            return string.Join("\n", lines);
        }

        // 锁本体抽成纯函数：既要能对真实源码断言绿，也要能对变异后文本断言红/绿
        private static bool TierCapLockPasses(string core)
        {
            if (CountOf(core, "int tierCap = s_tierCap[tier];") != 1) return false;
            if (CountOf(core, "if (n > tierCap) n = tierCap;") != 1) return false;
            if (CountOf(core, "if (n > maxAffixes) n = maxAffixes;") != 1) return false;
            // 出厂帽串作为赋值只允许出现在常量声明一次（防第二份档→帽表）。
            // 格式敏感 tripwire：改常量声明的空白/换行需同步本 needle；值本身由 DefaultTierCapSpec_HasOneSegmentPerRingTier 断言。
            if (CountOf(core, "DefaultTierCapSpec = \"6,6,6,6,6,7\";") != 1) return false;

            int tierCapAt = core.IndexOf("if (n > tierCap) n = tierCap;", StringComparison.Ordinal);
            int globalAt = core.IndexOf("if (n > maxAffixes) n = maxAffixes;", StringComparison.Ordinal);
            return tierCapAt > 0 && globalAt > 0 && tierCapAt < globalAt;
        }

        // 源码锁：宿主真读新键并传给 Core（防「写了没人调」）。同样先剔注释，并锁到实读行而非单词。
        [Fact]
        public void SourceLock_TierCapHostWired()
        {
            string plugin = StripComments(ReadSource("src", "DouluoDalu.cs"));
            string hostAffix = StripComments(ReadSource("src", "Affix.cs"));

            Assert.Contains("public static ConfigEntry<string> CfgAffixTierCaps;", plugin);
            Assert.Contains("CfgAffixTierCaps = BindRule(\"词缀\", \"各档词缀帽\", Affix.DefaultTierCapSpec", plugin);
            // 锚定到实读行与传参行（Contains("tierCapSpec") 太宽：注释/变量名也能满足）
            Assert.Contains("string tierCapSpec = DouluoPlugin.CfgAffixTierCaps != null ? DouluoPlugin.CfgAffixTierCaps.Value : DefaultTierCapSpec;", hostAffix);
            Assert.Contains("maxAffixes, tierCapSpec)", hostAffix);
        }

        private static int CountOf(string text, string needle)
        {
            int count = 0;
            int at = 0;
            while ((at = text.IndexOf(needle, at, StringComparison.Ordinal)) >= 0)
            {
                count++;
                at += needle.Length;
            }
            return count;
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

        /// <summary>剔注释单源委托（tests/SourceLockKit.cs）：注释不进断言靶面，字符串/char 字面量原文保留。原「共工已在硬化批立项、合入后统一迁回 kit」记债注释就此销账。</summary>
        private static string StripComments(string text)
        {
            return SourceLockKit.StripComments(text);
        }

        // 解析出厂串的某一档 [min,max]：测试 oracle 只从「出厂串文本」取数，边界本身不在这里重写
        private static void DefaultTierRange(int tierIdx, out int min, out int max)
        {
            string seg = Affix.DefaultTierSpec.Split(',')[tierIdx];
            string[] p = seg.Split('-');
            min = int.Parse(p[0].Trim(), System.Globalization.CultureInfo.InvariantCulture);
            max = int.Parse(p[1].Trim(), System.Globalization.CultureInfo.InvariantCulture);
        }

        // 档数锁：出厂串段数 == 年份档词表长度（RingTierNames 六档），禁出现第二条「档数」口径
        [Fact]
        public void DefaultTierSpec_HasOneSegmentPerRingTier()
        {
            Assert.Equal(6, MonsterScalingRules.RingTierNames.Length);
            Assert.Equal(MonsterScalingRules.RingTierNames.Length, Affix.DefaultTierSpec.Split(',').Length);

            var parsed = Affix.ParseTierSpec(Affix.DefaultTierSpec);
            Assert.False(parsed.UsedFallback);
            Assert.Equal("", parsed.Reason);
            Assert.Equal(MonsterScalingRules.RingTierNames.Length, parsed.Min.Length);
            Assert.Equal(MonsterScalingRules.RingTierNames.Length, parsed.Max.Length);
            for (int i = 0; i < parsed.Min.Length; i++) Assert.True(parsed.Max[i] >= parsed.Min[i], "第 " + (i + 1) + " 段上限小于下限");
        }

        // 边界单源自证：每档掷下限/上限的条数都等于 parse(DefaultTierSpec)[RingTierIndex(year)]
        // ——期望档索引直接问 RingTierIndex 要，测试里不另写 1000000 这类边界 if 链（与实现同源）。
        [Theory]
        [InlineData(-5)]
        [InlineData(0)]
        [InlineData(99)]
        [InlineData(100)]
        [InlineData(999)]
        [InlineData(1000)]
        [InlineData(9999)]
        [InlineData(10000)]
        [InlineData(99999)]
        [InlineData(100000)]
        [InlineData(999999)]
        [InlineData(1000000)]
        [InlineData(1500000)]
        [InlineData(99999999)]
        public void CountForYear_TierBoundariesFollowRingTierIndex(int year)
        {
            int tierIdx = MonsterScalingRules.RingTierIndex(year);
            int expectMin, expectMax;
            DefaultTierRange(tierIdx, out expectMin, out expectMax);

            Assert.Equal(expectMin, Affix.CountForYear(year, false, (min, max) => min));
            Assert.Equal(expectMax, Affix.CountForYear(year, false, (min, max) => max - 1));
        }

        // 百万年档 = 5–7 条；且默认帽（不显式传 maxAffixes）= 7，保证 7 条不被截断
        [Fact]
        public void MillionYearTier_GivesFiveToSevenAffixes_AndDefaultCapIsSeven()
        {
            int expectMin, expectMax;
            DefaultTierRange(MonsterScalingRules.RingTierIndex(1500000), out expectMin, out expectMax);
            Assert.Equal(5, expectMin);
            Assert.Equal(7, expectMax);

            Assert.Equal(7, Affix.MaxAffixCap);
            Assert.Equal(5, Affix.CountForYear(1500000, false, (min, max) => min));
            Assert.Equal(7, Affix.CountForYear(1500000, false, (min, max) => max - 1));

            // 端到端：真的能掷出 7 条互不重复的词缀
            var rolled = Affix.Roll(1500000, false, (min, max) => max - 1);
            Assert.Equal(7, rolled.Count);
            Assert.Equal(7, new HashSet<string>(rolled).Count);
        }

        // 签名默认参锁：两方法的 maxAffixes 默认值必须 == MaxAffixCap（回到 6 = 百万年 7 条被静默截断），
        // 且第 7 参（分档帽串）默认值必须 == DefaultTierCapSpec（两帽取小的档帽半）。
        [Fact]
        public void DefaultMaxAffixesParameter_EqualsMaxAffixCap()
        {
            var sig = new[] { typeof(int), typeof(bool), typeof(Func<int, int, int>), typeof(string), typeof(string), typeof(int), typeof(string) };
            var countForYear = typeof(Affix).GetMethod("CountForYear", sig);
            var roll = typeof(Affix).GetMethod("Roll", sig);
            Assert.NotNull(countForYear);
            Assert.NotNull(roll);
            Assert.Equal(Affix.MaxAffixCap, (int)countForYear.GetParameters()[5].DefaultValue);
            Assert.Equal(Affix.MaxAffixCap, (int)roll.GetParameters()[5].DefaultValue);
            Assert.Equal(Affix.DefaultTierCapSpec, (string)countForYear.GetParameters()[6].DefaultValue);
            Assert.Equal(Affix.DefaultTierCapSpec, (string)roll.GetParameters()[6].DefaultValue);
        }

        // 旧版（5 档）非精英行为逐位不变：十年 0-1 / 百年 1-2 / 千年 2-3 / 万年 3-4 / 十万年 4-5
        [Theory]
        [InlineData(50, 0, 1)]
        [InlineData(500, 1, 2)]
        [InlineData(5000, 2, 3)]
        [InlineData(50000, 3, 4)]
        [InlineData(500000, 4, 5)]
        public void LegacyFiveTierBehavior_PreservedForTenToHundredThousand(int year, int min, int max)
        {
            Assert.Equal(min, Affix.CountForYear(year, false, (lo, hi) => lo));
            Assert.Equal(max, Affix.CountForYear(year, false, (lo, hi) => hi - 1));
        }

        // 精英叠加语义不变（档位基数 + 1–2），但本单（分档帽）后十万年精英回封 6：
        // 十年 0-1+1-2=1..3 / 百年 1-2+1-2=2..4 / 千年 2-3+1-2=3..5 / 万年 3-4+1-2=4..6 与旧版逐位一致；
        // 十万年 4-5+1-2=5..7 被档帽 6 截成 **5..6**（← 本单唯一行为变化，affix6 波是 5..7）；
        // 百万年 5-7+1-2=6..9 钳档帽 7 ⇒ **6..7**。
        [Theory]
        [InlineData(50, 1, 3)]
        [InlineData(500, 2, 4)]
        [InlineData(5000, 3, 5)]
        [InlineData(50000, 4, 6)]
        [InlineData(500000, 5, 6)]      // 本单变化：旧期望 7（全局帽 7 未截），现由分档帽 6 截住
        [InlineData(1000000, 6, 7)]
        [InlineData(1500000, 6, 7)]
        public void EliteAffixStacking_AddsOneToTwoAboveTierBase_ThenClampsAtCap(int year, int min, int max)
        {
            Assert.Equal(min, Affix.CountForYear(year, true, (lo, hi) => lo));
            Assert.Equal(max, Affix.CountForYear(year, true, (lo, hi) => hi - 1));
        }

        // 本单（分档帽）唯一行为变化的定点证据：十万年精英「掷到 7」被档帽截成 6，与全局帽无关。
        // 旧用例改写说明：`EliteAffixStacking` 的 (500000, 5, 7) 改为 (500000, 5, 6)——
        // affix6 波期望 7 是「全局帽 6→7 连带」的暂存期结果，尘拍板后十万年精英回封 6（设计意图），故期望值随之收敛。
        [Fact]
        public void HundredThousandYearElite_RollingSeven_IsClampedToSixByTierCap()
        {
            // 档帽仍为出厂值时不依赖自定义：直接验证默认链
            Assert.Equal(6, Affix.CountForYear(500000, true, (lo, hi) => hi - 1));
            // 基础档上限 5 + 精英上限 2 = 7（若没有档帽会得到 7）；把档帽的十万年那格显式抬到 7 ⇒ 真的得 7
            // （证明截到 6 确实来自档帽，不是巧合）
            Assert.Equal(7, Affix.CountForYear(500000, true, (lo, hi) => hi - 1, Affix.DefaultTierSpec, Affix.DefaultEliteSpec, Affix.MaxAffixCap, "6,6,6,6,7,7"));
        }

        // 两帽取小：全局帽仍是硬天花板（调小仍能压住所有档，含百万年）
        [Fact]
        public void GlobalCap_StillActsAsHardCeiling_BelowTierCap()
        {
            // 百万年非精英掷上限 7，全局帽传 3 ⇒ 3（全局帽生效，证明两帽都在消费）
            Assert.Equal(3, Affix.CountForYear(1500000, false, (lo, hi) => hi - 1, Affix.DefaultTierSpec, Affix.DefaultEliteSpec, 3));
            // 百万年精英掷上限 9 → 档帽 7 → 全局帽 5 ⇒ 5
            Assert.Equal(5, Affix.CountForYear(1500000, true, (lo, hi) => hi - 1, Affix.DefaultTierSpec, Affix.DefaultEliteSpec, 5));
            // 全局帽 0 = 全关（既有语义）
            Assert.Equal(0, Affix.CountForYear(1500000, true, (lo, hi) => hi - 1, Affix.DefaultTierSpec, Affix.DefaultEliteSpec, 0));
        }

        // 老 5 段自定义串（旧出厂串）⇒ 一次性告警 + 整串回退新 6 段默认（禁静默全 0）
        [Fact]
        public void LegacyFiveSegmentSpec_FallsBackToNewDefault_WithSingleWarning()
        {
            var warnings = new List<string>();
            Action<string> original = Affix.WarningSink;
            Affix.WarningSink = m => warnings.Add(m);
            try
            {
                const string legacy = "0-1,1-2,2-3,3-4,4-5";
                // 同一坏串连用两次：告警只出一次（缓存按「请求串」短路，不按生效串）
                Assert.Equal(7, Affix.CountForYear(1500000, false, (lo, hi) => hi - 1, legacy));
                Assert.Equal(7, Affix.CountForYear(1500000, false, (lo, hi) => hi - 1, legacy));

                Assert.Single(warnings);
                Assert.Contains("各档词缀数量", warnings[0]);
                Assert.Contains(Affix.DefaultTierSpec, warnings[0]);
            }
            finally
            {
                Affix.WarningSink = original;
            }
        }

        // 坏串一律整串回退出厂默认 + 带原因；绝不半格生效、也绝不静默按 0 条处理
        [Theory]
        [InlineData("0-1,1-2,2-3,3-4,4-5")]              // 老 5 段
        [InlineData("0-1,1-2,2-3,3-4,4-5,5-7,6-8")]      // 7 段（多出不知道对哪档）
        [InlineData("0-1,1-2,2-3,3-4,4-5,x-7")]          // 非整数
        [InlineData("0-1,1-2,2-3,3-4,4-5,7-5")]          // 上限 < 下限
        [InlineData("0-1,1-2,2-3,3-4,4-5,5")]            // 段内不是 min-max
        [InlineData("0-1,1-2,2-3,3-4,4-5,-1-7")]         // 负数（负号先被 Split('-') 拆成 3 段 → 形式非法）
        [InlineData("0-1,1-2,2-3,3-4,4-5, ")]            // 空段
        public void ParseTierSpec_Malformed_FallsBackWholeString_WithReason(string spec)
        {
            var parsed = Affix.ParseTierSpec(spec);

            Assert.True(parsed.UsedFallback);
            Assert.NotEqual("", parsed.Reason);
            // 回退后内容 = 出厂默认（不是全 0）
            int expectMin, expectMax;
            DefaultTierRange(0, out expectMin, out expectMax);
            Assert.Equal(expectMin, parsed.Min[0]);
            DefaultTierRange(5, out expectMin, out expectMax);
            Assert.Equal(expectMax, parsed.Max[5]);
        }

        // 合法 6 段自定义串（区别于出厂串）不回退——单独一例，避免后人误以为上面那条 Theory 只验非法输入
        [Fact]
        public void ParseTierSpec_ValidCustomSixSegments_DoesNotFallBack()
        {
            var parsed = Affix.ParseTierSpec("0-1,1-2,2-3,3-4,4-5,6-8");
            Assert.False(parsed.UsedFallback);
            Assert.Equal("", parsed.Reason);
            Assert.Equal(6, parsed.Min[5]);
            Assert.Equal(8, parsed.Max[5]);
        }

        // 空串 = 未配置 ⇒ 直接用出厂默认，不算错误、不告警
        [Fact]
        public void ParseTierSpec_Empty_MeansDefaultWithoutWarning()
        {
            var empty = Affix.ParseTierSpec("");
            var dflt = Affix.ParseTierSpec(Affix.DefaultTierSpec);
            Assert.False(empty.UsedFallback);
            Assert.Equal("", empty.Reason);
            Assert.Equal(dflt.Min, empty.Min);
            Assert.Equal(dflt.Max, empty.Max);
        }

        // 精英额外串非法 ⇒ 一律整串回退出厂 1-2 + 告警（新口径；旧实现对部分非法值会静默部分解析：
        // 旧 abc-3 得 0..3、旧 5-3 钳成 5..5），本用例锁「统一回退」这一新行为
        [Theory]
        [InlineData("abc")]        // 旧：1..2（无短横走初值）→ 新：1..2 + 告警
        [InlineData("abc-3")]      // 旧：0..3（静默部分解析）  → 新：1..2 + 告警
        [InlineData("5-3")]        // 旧：5..5（静默钳 a=a）    → 新：1..2 + 告警
        [InlineData("1-")]         // 旧：1..2（部分解析）      → 新：1..2 + 告警
        [InlineData("-")]          // 旧：1..2（空段）          → 新：1..2 + 告警
        [InlineData("1-2-3")]      // 旧：1..2（多段取前二）    → 新：1..2 + 告警
        public void MalformedEliteSpec_FallsBackToDefaultRange(string eliteSpec)
        {
            var warnings = new List<string>();
            Action<string> original = Affix.WarningSink;
            Affix.WarningSink = m => warnings.Add(m);
            try
            {
                // 千年 2-3 + 坏串回退 1-2 ⇒ 3..5
                Assert.Equal(3, Affix.CountForYear(5000, true, (lo, hi) => lo, Affix.DefaultTierSpec, eliteSpec));
                Assert.Equal(5, Affix.CountForYear(5000, true, (lo, hi) => hi - 1, Affix.DefaultTierSpec, eliteSpec));
                Assert.Contains(warnings, m => m.Contains("精英额外词缀"));
            }
            finally
            {
                Affix.WarningSink = original;
            }
        }

        // 合法自定义精英串不告警、按值生效（对照：上面那条 Theory 的期望只能来自回退）。
        // 用十年档（0-1）避开分档帽 6 的干扰，只测「精英串解析是否被采纳」。
        [Fact]
        public void ValidCustomEliteSpec_IsHonoredWithoutWarning()
        {
            var warnings = new List<string>();
            Action<string> original = Affix.WarningSink;
            Affix.WarningSink = m => warnings.Add(m);
            try
            {
                // 十年 0-1 + 自定义 3-4 ⇒ 3..5（< 分档帽 6，不被两帽干扰）
                Assert.Equal(3, Affix.CountForYear(50, true, (lo, hi) => lo, Affix.DefaultTierSpec, "3-4"));
                Assert.Equal(5, Affix.CountForYear(50, true, (lo, hi) => hi - 1, Affix.DefaultTierSpec, "3-4"));
                Assert.DoesNotContain(warnings, m => m.Contains("精英额外词缀"));
            }
            finally
            {
                Affix.WarningSink = original;
            }
        }
    }
}
