using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// v3.2 第 4 步：min_year 年份门槛——字段四链 + 获取判定扩展 + 单源锁。
    /// 设计稿 player-forge-build-route-design.md §4.3/§9 第 4 步/§11 风险。
    /// 口径：min_year 存年份档线名（词表单源 MonsterScalingRules.RingTierNames，档位边界单源 RingTierIndex）；
    /// 缺省 0 = 十年（不限）零基线变化；年份不足 = A 严格错过（v3.1 拍板）；
    /// 必定技命中（FindFixed）与 Reroll 补发（PlanRerollSupplement）两处必须同吃 min_year，
    /// 单源判定 SkillGrantRules.MeetsMinYear（防两处各写）；另含：宿主注入接线锁（SkillSystem 两处喂年份）、
    /// Reroll null 守卫魔数回归锁、min_year 提示串显示列锁。
    /// <para>
    /// 2026-12-08 现状注记（尘拍板：洗练终态 = 普通武魂技能 0 条）：D1 补发已下线，
    /// <c>PlanRerollSupplement</c> / <c>SupplementAfterReroll</c> **当前没有生产调用方**（片 4 路径 A 先例：规则与载体保留、只撤分派调用）。
    /// 本文件与补发相关的用例因此测的是「保留中的规则载体」，不是线上路径——它们仍值得留：
    /// 载体一旦接回任何入口，min_year / 环数 / 年份注入这几道闸必须仍然成立（全仓 0 调用点由
    /// tests/SkillGrantFromRingTests.SourceLock_GrantChainCallSites 负锁盯死）。
    /// </para>
    /// </summary>
    public sealed class MinYearFieldTests
    {
        // ============================================================================================
        // 一、字段四链：元数据 / 标签 / 词表 / JSON 往返 / 缺省零基线
        // ============================================================================================

        [Fact]
        public void Meta_Registered_EnumSelect_SixTierOptions()
        {
            Assert.True(SkillDefFieldMetaTable.TryGet("min_year", out SkillDefFieldMeta meta), "缺 min_year 控件元数据");
            Assert.Equal(SkillDefValueType.Enum, meta.ValueType);
            Assert.Equal("十年", meta.Default);                      // 缺省十年（不限）
            Assert.Equal(SkillDefControlKind.Select, meta.ControlKind);  // 下拉（六档线名自动渲染）
            Assert.NotNull(meta.RangeSpec);
            Assert.Equal(6, meta.RangeSpec.Allowed.Count);
            Assert.Equal("十年", meta.RangeSpec.Allowed[0]);
            Assert.Equal("百万年", meta.RangeSpec.Allowed[5]);
            // 键序：min_ring 与 mode 之间（Ordinal 升序，与 SkillDefV3Json.Serialize 键序同源）
            var names = SkillDefFieldMetaTable.TopLevelFieldNames;
            int idxMinRing = IndexOf(names, "min_ring");
            int idxMinYear = IndexOf(names, "min_year");
            int idxMode = IndexOf(names, "mode");
            Assert.True(idxMinRing >= 0 && idxMinYear >= 0 && idxMode >= 0);
            Assert.True(idxMinRing < idxMinYear && idxMinYear < idxMode, "min_year 键序必须在 min_ring 与 mode 之间");
        }

        [Fact]
        public void Meta_RangeHint_MatchesAllowedColumns()
        {
            // 显示列锁：min_year 的手写提示串（「十年(不限)/百年/…」）必须与机读 Allowed 词表逐位对齐——
            // 段数 == Allowed.Count 且逐项包含（防加第七档后显示列静默过期）。
            Assert.True(SkillDefFieldMetaTable.TryGet("min_year", out SkillDefFieldMeta meta), "缺 min_year 控件元数据");
            var allowed = meta.RangeSpec.Allowed;

            string src = StripComments(ReadSource("src/Core/SkillDefV3.cs"));
            int lineStart = src.IndexOf("SkillDefFieldMeta(\"min_year\"", StringComparison.Ordinal);
            Assert.True(lineStart >= 0, "找不到 min_year 元数据行");
            int lineEnd = src.IndexOf('\n', lineStart);
            if (lineEnd < 0) lineEnd = src.Length;
            string line = src.Substring(lineStart, lineEnd - lineStart);

            // 提示串 = 行内最后一个字符串字面量（元数据构造的末参数 rangeHint）
            int lastQuote = line.LastIndexOf('"');
            int prevQuote = line.LastIndexOf('"', lastQuote - 1);
            Assert.True(prevQuote >= 0, "提示串提取失败");
            string hint = line.Substring(prevQuote + 1, lastQuote - prevQuote - 1);
            Assert.False(string.IsNullOrEmpty(hint), "提示串为空");

            string[] segments = hint.Split('/');
            Assert.Equal(allowed.Count, segments.Length);   // 段数对齐（加第七档会在此红）
            for (int t = 0; t < allowed.Count; t++)
            {
                Assert.Contains(allowed[t], segments[t]);   // 逐项包含（改名字/漏档/换分隔符会在此红）
            }
        }

        [Fact]
        public void Label_ChineseName()
        {
            // 基础卡文案批（FINAL-copy-spec §1 / §8.1）：改名「必得位魂环下限」→ 按新口径同步，不是放宽
            Assert.Equal("必得位魂环下限", SkillForgeFieldLabels.Field("min_year"));
        }

        [Fact]
        public void Wire_Vocabulary_SingleSource_WithRingTierNames()
        {
            // 词表单源：MinYearNames 与 MonsterScalingRules.RingTierNames 同一引用（禁另写一份名字数组）
            Assert.Same(MonsterScalingRules.RingTierNames, SkillDefV3Wire.MinYearNames);
            // 六档线名逐位对应 tier 0..5
            string[] expected = { "十年", "百年", "千年", "万年", "十万年", "百万年" };
            for (int t = 0; t < expected.Length; t++)
            {
                Assert.Equal(expected[t], SkillDefV3Wire.MinYearToWire(t));
                Assert.True(SkillDefV3Wire.TryParseMinYear(expected[t], out int parsed));
                Assert.Equal(t, parsed);
            }
            // 词表外 / 空 / null 一律 false（不静默降级）
            Assert.False(SkillDefV3Wire.TryParseMinYear("七年", out _));
            Assert.False(SkillDefV3Wire.TryParseMinYear("一万年", out _));
            Assert.False(SkillDefV3Wire.TryParseMinYear("3", out _));
            Assert.False(SkillDefV3Wire.TryParseMinYear("", out _));
            Assert.False(SkillDefV3Wire.TryParseMinYear(null, out _));
            // Trim 容忍（与其余 wire 同口径）
            Assert.True(SkillDefV3Wire.TryParseMinYear(" 万年 ", out int trimmed));
            Assert.Equal(3, trimmed);
            // 越界 tier → 数字串（非词表值：lint 值域检红 + 序列化对脏数据诚实现形，不静默回退）
            Assert.Equal("7", SkillDefV3Wire.MinYearToWire(7));
            Assert.Equal("-1", SkillDefV3Wire.MinYearToWire(-1));
        }

        [Fact]
        public void Serialize_Default_WritesShiNian()
        {
            var def = new SkillDefV3();
            Assert.Equal(0, def.MinYear);                          // 缺省零基线
            string json = SkillDefV3Json.Serialize(def);
            Assert.Contains("\"min_year\":\"十年\"", json);          // 缺省序列化 = 十年（不限）
        }

        [Fact]
        public void Serialize_Roundtrip_AllTiers()
        {
            string[] wires = { "十年", "百年", "千年", "万年", "十万年", "百万年" };
            for (int t = 0; t < wires.Length; t++)
            {
                var def = new SkillDefV3 { SkillId = "CUST_MY" + t, MinYear = t };
                string json = SkillDefV3Json.Serialize(def);
                Assert.Contains("\"min_year\":\"" + wires[t] + "\"", json);
                Assert.True(SkillDefV3Json.TryDeserialize(json, out SkillDefV3 back, out string error), error);
                Assert.Equal(t, back.MinYear);
                // 规范化：反序列化再序列化逐字节相同（键序稳定）
                Assert.Equal(json, SkillDefV3Json.Serialize(back));
            }
        }

        [Fact]
        public void Deserialize_OldJson_WithoutKey_DefaultsZero()
        {
            // Migrator 兼容（def_version 语义）：旧定义无 min_year 键 → 缺省 0（十年=不限），零基线变化
            string oldJson = "{\"skill_id\":\"CUST_OLD\",\"wuhun_id\":\"W01\",\"type\":\"active\",\"school\":\"强攻\",\"name\":\"旧技\",\"acquire_mode\":\"random\",\"min_ring\":1,\"fixed_ring\":0,\"weight\":1,\"def_version\":3}";
            Assert.True(SkillDefV3Json.TryDeserialize(oldJson, out SkillDefV3 def, out string error), error);
            Assert.Equal(0, def.MinYear);
        }

        [Fact]
        public void Deserialize_UnknownWire_Fails_NotSilent()
        {
            string json = "{\"skill_id\":\"CUST_BAD\",\"min_year\":\"七年\"}";
            Assert.False(SkillDefV3Json.TryDeserialize(json, out _, out string error));
            Assert.NotNull(error);
        }

        [Fact]
        public void Migrator_505ActiveRows_DefaultZero()
        {
            // 迁移器零变化：505 主动行迁移出的定义一律 MinYear=0（缺省不限），序列化恒为「十年」
            var rows = LoadActiveRows();
            Assert.Equal(505, rows.Count);
            for (int i = 0; i < rows.Count; i++)
            {
                var def = SkillDefV3Migrator.FromActiveRowV2(rows[i]);
                Assert.Equal(0, def.MinYear);
                Assert.Contains("\"min_year\":\"十年\"", SkillDefV3Json.Serialize(def));
            }
        }

        [Fact]
        public void TrueBodyVariant_CopiesMinYear()
        {
            // ShallowCopy 保真：真身变体承接主定义 MinYear（变体不独立获取，但字段不丢）
            var def = MinYearDef("CUST_TBV_MY", 2, 3);
            def.TrueBodyVariant = new SkillDefTrueBodyVariantV3 { Enabled = true };
            Assert.True(SkillDefV3Migrator.BuildTrueBodyVariant(def, out SkillDefV3 variant, out string error), error);
            Assert.Equal(3, variant.MinYear);
        }

        // ============================================================================================
        // 二、lint：值域红（词表外）+ 软黄警示（错失不可逆 / 断环提示）
        // ============================================================================================

        [Fact]
        public void Lint_OutOfRangeTier_RedEnumInvalid()
        {
            var def = MinYearDef("CUST_LINT_R", 2, 7);
            var report = SkillDefV3Lint.LintSingle(def);
            Assert.False(report.CanSave);
            Assert.Contains(report.Issues, i => i.Severity == SkillDefLintSeverity.Red && i.Field == "min_year"
                && i.Code == SkillDefV3Lint.REnumInvalid);
        }

        [Fact]
        public void Lint_DefaultZero_NoMinYearIssues()
        {
            // 缺省 0（十年=不限）：值域绿 + 两条软黄都不出（基线 lint 零变化）
            var def = MinYearDef("CUST_LINT_G", 0, 0);
            var report = SkillDefV3Lint.LintSingle(def);
            Assert.DoesNotContain(report.Issues, i => i.Field == "min_year");
        }

        [Fact]
        public void Lint_SoftYellow_GateMiss_WithFixedRing()
        {
            // 错失不可逆警示（非硬拒）：第 2 环 ≥ 万年
            var def = MinYearDef("CUST_LINT_Y1", 2, 3);
            var report = SkillDefV3Lint.LintSingle(def);
            Assert.True(report.CanSave);
            var issue = Assert.Single(report.Issues, i => i.Code == SkillDefV3Lint.YMinYearGateMiss);
            Assert.Equal(SkillDefLintSeverity.Yellow, issue.Severity);
            Assert.Contains("第 2 环", issue.Message);
            Assert.Contains("万年", issue.Message);
            Assert.Contains("不可逆", issue.Message);
        }

        [Fact]
        public void Lint_SoftYellow_RequiresFixed_WhenFixedRingZero()
        {
            // 「写了没人调」断环警示：min_year>0 但 fixed_ring=0 时门槛不会被读取
            var def = MinYearDef("CUST_LINT_Y2", 0, 3);
            var report = SkillDefV3Lint.LintSingle(def);
            Assert.True(report.CanSave);
            var issue = Assert.Single(report.Issues, i => i.Code == SkillDefV3Lint.YMinYearRequiresFixed);
            Assert.Equal(SkillDefLintSeverity.Yellow, issue.Severity);
            Assert.Contains("只对必定技生效", issue.Message);
        }

        // ============================================================================================
        // 三、获取判定：必定技命中 + Reroll 补发两处同吃 min_year（单源 MeetsMinYear）
        // ============================================================================================

        [Fact]
        public void FindFixed_MeetsMinYear_WhenYearSufficient()
        {
            var pool = new List<SkillGrantEntry> { FixedEntry("CUST_F_MY", 2, 3) };
            // 十万年（tier 4）≥ 万年（tier 3）→ 命中
            var hit = SkillGrantRules.FindFixed(pool, 2, out int dup, 100000);
            Assert.NotNull(hit);
            Assert.Equal("CUST_F_MY", hit.SkillId);
            Assert.Equal(0, dup);
        }

        [Fact]
        public void FindFixed_StrictMiss_WhenYearInsufficient()
        {
            // v3.1 拍板 A 严格错过：年份不足 = 该环位不命中（此技能本环错失）
            var pool = new List<SkillGrantEntry> { FixedEntry("CUST_F_MY", 2, 3) };
            Assert.Null(SkillGrantRules.FindFixed(pool, 2, out _, 9999));   // 千年 tier 2 < 3 → 错过
            Assert.Null(SkillGrantRules.FindFixed(pool, 2, out _, 1000));   // 千年 tier 2 → 错过
            Assert.Null(SkillGrantRules.FindFixed(pool, 2, out _, 10));     // 十年 tier 0 → 错过
            // 边界：10000 = 万年档最小（tier 3 ≥ 3）→ 命中（≥ 语义）
            Assert.NotNull(SkillGrantRules.FindFixed(pool, 2, out _, 10000));
            // 其它环位照旧不命中（fixed_ring 哨兵语义不变）
            Assert.Null(SkillGrantRules.FindFixed(pool, 3, out _, 100000));
        }

        [Fact]
        public void FindFixed_BaselineEntry_AnyYearHits()
        {
            // 基线零变化：MinYear=0（缺省不限）的条目任何年份都命中（含 0 年直授口径）
            var pool = new List<SkillGrantEntry> { FixedEntry("CUST_F_BASE", 2, 0) };
            Assert.NotNull(SkillGrantRules.FindFixed(pool, 2, out _, 0));
            Assert.NotNull(SkillGrantRules.FindFixed(pool, 2, out _, 10));
            Assert.NotNull(SkillGrantRules.FindFixed(pool, 2, out _, 999999));
        }

        [Fact]
        public void FindFixed_DefaultYearParam_TreatsAsTenYearTier()
        {
            // 缺省 ringYear=0（十年档）：MinYear>0 条目错过、MinYear=0 条目命中（旧调用口径不变）
            var pool = new List<SkillGrantEntry> { FixedEntry("CUST_F_MY", 2, 3) };
            Assert.Null(SkillGrantRules.FindFixed(pool, 2, out _));
            var baseline = new List<SkillGrantEntry> { FixedEntry("CUST_F_BASE", 2, 0) };
            Assert.NotNull(SkillGrantRules.FindFixed(baseline, 2, out _));
        }

        [Fact]
        public void PlanRerollSupplement_MinYearGate()
        {
            var pool = new List<SkillGrantEntry> { FixedEntry("CUST_R_MY", 2, 3) };
            var learnedIds = new List<string>();
            var fixedIds = new List<string>();

            // 年份源注入：第 2 环十万年（tier 4 ≥ 3）→ 补发
            var hit = SkillGrantRules.PlanRerollSupplement(pool, 2, 9, null, learnedIds, fixedIds, null,
                ringOrder => ringOrder == 2 ? 100000 : 0);
            Assert.Single(hit);
            Assert.Equal("CUST_R_MY", hit[0].SkillId);

            // 第 2 环千年（tier 2 < 3）→ A 严格错过（不补发）
            var miss = SkillGrantRules.PlanRerollSupplement(pool, 2, 9, null, learnedIds, fixedIds, null,
                ringOrder => ringOrder == 2 ? 9999 : 0);
            Assert.Empty(miss);

            // 边界：万年档最小 10000（tier 3 ≥ 3）→ 命中（≥ 语义）
            var boundary = SkillGrantRules.PlanRerollSupplement(pool, 2, 9, null, learnedIds, fixedIds, null,
                ringOrder => ringOrder == 2 ? 10000 : 0);
            Assert.Single(boundary);

            // 年份源未注入（null）= 旧调用口径：min_year 不拦截（行为与旧版逐位一致）
            var legacy = SkillGrantRules.PlanRerollSupplement(pool, 2, 9, null, learnedIds, fixedIds);
            Assert.Single(legacy);
        }

        [Fact]
        public void PlanRerollSupplement_ExceedsCurrentRing_StillSkipped()
        {
            // fixed_ring 超当前环数：无论年份都不补（旧哨兵语义不变，min_year 不抢跑）
            var pool = new List<SkillGrantEntry> { FixedEntry("CUST_R_FAR", 4, 3) };
            var plan = SkillGrantRules.PlanRerollSupplement(pool, 2, 9, null, new List<string>(), new List<string>(), null,
                _ => 999999);
            Assert.Empty(plan);
        }

        [Fact]
        public void SourceLock_TwoCallSites_SingleMeetsMinYear()
        {
            // §11 风险：必定技命中与 Reroll 补发两处必须都调 MeetsMinYear 单源判定（防两处各写漂移）。
            // 源码锁（剔注释后）：FindFixed 函数体与 PlanRerollSupplement 函数体各至少一次调用；
            // 全文件「MeetsMinYear(」总次数 ≥3（1 定义 + 2 调用）。
            string src = StripComments(ReadSource("src/Core/SkillCatalog.cs"));

            string findFixedBody = FunctionBody(src, "public static SkillGrantEntry FindFixed(");
            string rerollBody = FunctionBody(src, "public static List<SkillGrantEntry> PlanRerollSupplement(");
            Assert.True(findFixedBody.Length > 0, "找不到 FindFixed 函数体");
            Assert.True(rerollBody.Length > 0, "找不到 PlanRerollSupplement 函数体");

            Assert.Contains("MeetsMinYear(", findFixedBody);
            Assert.Contains("MeetsMinYear(", rerollBody);
            Assert.True(CountOccurrences(src, "MeetsMinYear(") >= 3,
                "MeetsMinYear 定义 + 两处调用点缺一不可");
        }

        [Fact]
        public void SourceLock_RerollNullYearGate_NoMagicNumber()
        {
            // 魔数回归锁：Reroll 的「年份源未注入=不限」必须用显式 null 守卫短路表达，
            // 禁写 int.MaxValue 假年份（假年份把「不限」伪装成真实年份，语义埋雷）。
            string src = StripComments(ReadSource("src/Core/SkillCatalog.cs"));
            string rerollBody = FunctionBody(src, "public static List<SkillGrantEntry> PlanRerollSupplement(");
            Assert.True(rerollBody.Length > 0, "找不到 PlanRerollSupplement 函数体");

            // 正向锁：null 守卫短路（年份源缺失 → 不判年份，fail-open 旧口径）
            Assert.Contains("ringYearOf != null && !MeetsMinYear(e, ringYearOf(e.FixedRing))", rerollBody);
            // 负向锁：假年份魔数不得回潮
            Assert.DoesNotContain("int.MaxValue", rerollBody);
        }

        [Fact]
        public void HostInjectionLock_GrantAndReroll_BothWired()
        {
            // 宿主注入接线锁：SkillSystem.cs 两处必须把年份喂进 min_year 单源判定——
            // ①吸环链 GrantFromRingCore 把本环年份作为 FindFixed 第 4 实参；
            // ②Reroll 补发把 RingYearAt 委托注入 PlanRerollSupplement 的 ringYearOf。
            // 两处都带默认参数兜底：删掉注入照常编译，本锁（剔注释后锚定调用字面量）负责抓出。
            string src = StripComments(ReadSource("src/SkillSystem.cs"));

            string grantBody = FunctionBody(src, "private static LearnedSkill GrantFromRingCore(");
            string rerollBody = FunctionBody(src, "public static int SupplementAfterReroll(");
            Assert.True(grantBody.Length > 0, "找不到 GrantFromRingCore 函数体");
            Assert.True(rerollBody.Length > 0, "找不到 SupplementAfterReroll 函数体");

            // ①吸环注入：FindFixed 第 4 实参必须是 ringYear（删参靠默认参数兜住也编译，靠字面量锚定抓出）
            Assert.Contains("FindFixed(entries, soul.RingsAbsorbed, out dupFixed, ringYear)", grantBody);
            // ②Reroll 注入：年份源委托必须接 RingYearAt(soul, ringOrder)（传 null 则回旧口径不限，属接线断裂）
            Assert.Contains("delegate (int ringOrder) { return RingYearAt(soul, ringOrder); }", rerollBody);
        }

        [Fact]
        public void TierName_ConsistentWithRingTierNames()
        {
            // 词表↔边界一致性：TierName 必须逐位消费 RingTierIndex + RingTierNames（单源派生锁）
            Assert.Equal("十年", MonsterScalingRules.TierName(10));
            Assert.Equal("十年", MonsterScalingRules.TierName(99));
            Assert.Equal("百年", MonsterScalingRules.TierName(100));
            Assert.Equal("百年", MonsterScalingRules.TierName(999));
            Assert.Equal("千年", MonsterScalingRules.TierName(1000));
            Assert.Equal("千年", MonsterScalingRules.TierName(9999));
            Assert.Equal("万年", MonsterScalingRules.TierName(10000));
            Assert.Equal("万年", MonsterScalingRules.TierName(99999));
            Assert.Equal("十万年", MonsterScalingRules.TierName(100000));
            Assert.Equal("十万年", MonsterScalingRules.TierName(999999));
            Assert.Equal("百万年", MonsterScalingRules.TierName(1000000));
            // 同源行为锁：词表每个名字都能被边界实例还原（RingTierIndex 与词表逐位对齐）
            int[] samples = { 10, 100, 1000, 10000, 100000, 1000000 };
            for (int t = 0; t < MonsterScalingRules.RingTierNames.Length; t++)
            {
                Assert.Equal(MonsterScalingRules.RingTierNames[t], MonsterScalingRules.TierName(samples[t]));
            }
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        /// <summary>造一个获取字段可控的自定义池条目（MinYear = tier 索引 0..5）。</summary>
        private static SkillGrantEntry FixedEntry(string skillId, int fixedRing, int minYear)
        {
            return SkillGrantEntry.FromFields(skillId, "W01", "active", "强攻", "必技", 2, 1, fixedRing, 1f, minYear);
        }

        /// <summary>造一个 lint 基础绿的定义（获取字段按参数；minYear 超 5 供 lint 红用例）。</summary>
        private static SkillDefV3 MinYearDef(string skillId, int fixedRing, int minYear)
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                // C 平衡批 C3：零代价压力红门（RZeroCostNoPressure）要求主动定义至少一项代价 ⇒ 探针统一给 CD 5
                CostSpirit = 10f, // 紧跟小批①：严·双必须红门（cd>0 且 有代价）⇒ 探针同时给 CD 5 与魂力 10
                Cd = 5f,
                SkillId = skillId,
                WuhunId = "W01",
                School = "强攻",
                Name = "门槛技",
                Enabled = true,
                AcquireMode = fixedRing >= 1 ? SkillDefAcquireMode.Fixed : SkillDefAcquireMode.Random,
                MinRing = 1,
                FixedRing = fixedRing,
                MinYear = minYear
            };
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });
            return def;
        }

        private static int IndexOf(IReadOnlyList<string> list, string value)
        {
            for (int i = 0; i < list.Count; i++)
                if (string.Equals(list[i], value, StringComparison.Ordinal)) return i;
            return -1;
        }

        /// <summary>截取从签名行开始到下一个 public 声明前的函数体（源码锁辅助）。</summary>
        private static string FunctionBody(string src, string signature)
        {
            int start = src.IndexOf(signature, StringComparison.Ordinal);
            if (start < 0) return "";
            int end = src.IndexOf("\n        public static ", start + signature.Length, StringComparison.Ordinal);
            if (end < 0) end = src.IndexOf("\n        private static ", start + signature.Length, StringComparison.Ordinal);
            if (end < 0) end = src.Length;
            return src.Substring(start, end - start);
        }

        private static int CountOccurrences(string text, string needle)
        {
            int n = 0;
            int idx = 0;
            while ((idx = text.IndexOf(needle, idx, StringComparison.Ordinal)) >= 0)
            {
                n++;
                idx += needle.Length;
            }
            return n;
        }

        /// <summary>剔注释单源委托（tests/SourceLockKit.cs）：注释不进断言靶面，字符串/char 字面量原文保留。</summary>
        private static string StripComments(string text)
        {
            return SourceLockKit.StripComments(text);
        }

        private static string ReadSource(string relativePath)
        {
            string path = Path.Combine(RepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(path), "找不到源码文件：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static List<ActiveSkillRowV2> LoadActiveRows()
        {
            string path = Path.Combine(RepoRoot(), "data", "active_skill_defs.csv");
            Assert.True(File.Exists(path), "找不到数据文件：" + path);
            string text = new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
            var errors = new List<string>();
            var rows = SkillCsvV2Parser.ParseActiveCsv(text, "active_skill_defs.csv", errors);
            Assert.Empty(errors);
            return rows;
        }
    }
}
