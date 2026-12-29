using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 积分片 c（2026-12-10）· A3/A4 收口：面板「设计年份 / 魂技位 / 加成项」文案单源 xUnit 锁。
    //
    // 锁的口径（禁锁全表字面量，量级一律经单源现算）：
    //   ① 上限文字必须 = SkillForgeIntegralRules.SlotCap（cfg 注入值优先）—— 不是编译期出厂值；
    //   ② 牵制比率必须 = SkillBoostRules.RestraintFactor（与运行期兑现同一份实现）；
    //   ③ 额度拆分必须 = SkillForgeIntegralRules.QuotaBreakdown；
    //   ④ 越界黄字必须 = OverQuotaOverflow（R2 乙：boost_points ≤ 超限额外积分）；
    //   ⑤ 缺省 0（设计年份）与「未启用」（加成项）都**不渲染**（零噪声，不是空串噪声）。
    //
    // 集合口径（验收 D1 收口，2026-12-10）：SlotCapResolver_InjectionChangesPanelText 会写进程级静态
    //   SkillForgeIntegralRules.SlotCapResolver ⇒ 与本族 SkillForgeIntegralRulesTests 同干系，必须挂
    //   StaticRuntimeState 串行（否则与同族注入型测试并行时槽上限互相污染，实测 3/20 轮并发红）。
    // ============================================================================================
    [Collection("StaticRuntimeState")]
    public class SkillForgeDesignYearRulesTests
    {
        // ---- 魂技位：下拉文案带实机上限 ----

        [Fact]
        public void SlotOptions_CoverEverySlot_WithSlotCapFromSingleSource()
        {
            IReadOnlyList<string> options = SkillForgeDesignYearRules.SlotOptions();
            Assert.Equal(SkillSlotRules.MaxSlots, options.Count);
            Assert.Equal(SkillForgeDesignYearRules.SlotCount, options.Count);
            for (int slot = 1; slot <= options.Count; slot++)
            {
                int cap = SkillForgeIntegralRules.SlotCap(slot);
                // 基础卡文案批（FINAL-copy-spec §1）：下拉项改「第 N 档 · 上限 X 年（服务器当前）」→ 按新口径同步
                Assert.Equal("第 " + slot + " 档 · 上限 " + cap + " 年（服务器当前）", options[slot - 1]);
                Assert.Equal(options[slot - 1], SkillForgeDesignYearRules.SlotOptionLabel(slot));
            }
        }

        [Fact]
        public void SlotCapResolver_InjectionChangesPanelText()
        {
            Func<int, int> saved = SkillForgeIntegralRules.SlotCapResolver;
            try
            {
                // 房主改过各槽吸收上限（cfg 实机值）⇒ 面板文案必须跟着变，不许停在出厂值
                SkillForgeIntegralRules.SlotCapResolver = slot => 111 * slot;
                Assert.Contains("上限 333 年", SkillForgeDesignYearRules.SlotOptionLabel(3));
                Assert.Contains("原始 333 年", SkillForgeDesignYearRules.CapsNote(3, 0f));
            }
            finally
            {
                SkillForgeIntegralRules.SlotCapResolver = saved;
            }
        }

        [Fact]
        public void ClampSlot_ZeroAndOverflowFallBack()
        {
            Assert.Equal(1, SkillForgeDesignYearRules.ClampSlot(0));
            Assert.Equal(1, SkillForgeDesignYearRules.ClampSlot(-5));
            Assert.Equal(SkillForgeDesignYearRules.SlotCount, SkillForgeDesignYearRules.ClampSlot(999));
            Assert.Equal(4, SkillForgeDesignYearRules.ClampSlot(4));
        }

        // ---- 两上限告知 ----

        [Fact]
        public void CapsNote_TellsBothCaps_AndNeverInventsBonusCap()
        {
            int raw = SkillForgeIntegralRules.SlotCap(2);
            string known = SkillForgeDesignYearRules.CapsNote(2, raw * 1.5f);
            // 基础卡文案批 · 第 2 轮（2026-12-21）：派生句统一新术语「这一档的上限」（旧「该魂技位上限」）——按新口径同步，不是放宽
            Assert.Contains("这一档的上限：原始 " + raw + " 年", known);
            Assert.DoesNotContain("魂技位", known);
            Assert.Contains("原始 " + raw + " 年", known);
            Assert.Contains("超限额外积分按它算", known);
            Assert.Contains((int)Math.Floor(raw * 1.5f) + " 年", known);
            Assert.Contains("震荡", known);

            // 读不到体质加成 ⇒ 明确说读不到，不编造数值
            string unknown = SkillForgeDesignYearRules.CapsNote(2, 0f);
            Assert.Contains("原始 " + raw + " 年", unknown);
            Assert.Contains("读不到", unknown);
            Assert.Contains("震荡", unknown);
            Assert.DoesNotContain("体质后 0 年", unknown);
        }

        // ---- 牵制提示 ----

        [Fact]
        public void RestraintNote_OnlyWhenDesignYearExceedsActualYear()
        {
            int cap = SkillForgeIntegralRules.SlotCap(1);
            // 设计年份 ≤ 实际 ⇒ 不渲染（零噪声）
            Assert.Null(SkillForgeDesignYearRules.RestraintNote(cap, 1, cap));
            Assert.Null(SkillForgeDesignYearRules.RestraintNote(0, 1, cap));
            // 实际年份读不到（未装备）⇒ 按槽上限算，不误报牵制
            Assert.Null(SkillForgeDesignYearRules.RestraintNote(cap, 1, 0));

            // 超限年份 > 实际 ⇒ 提示里出现「额外强化项只能发挥」与比率（比率 = RestraintFactor，与运行期同源）
            // 基础卡文案批（FINAL-copy-spec §4）：去「受当前魂等级牵制」黑话 → 按新口径同步关键词，不是放宽
            int design = cap * 2;
            int actual = cap;
            string note = SkillForgeDesignYearRules.RestraintNote(design, 1, actual);
            Assert.NotNull(note);
            Assert.Contains("超限年份", note);
            Assert.Contains("「额外强化项」只能发挥", note);
            Assert.Contains("基础伤害按实际环年份系数算，不受这条影响", note);
            Assert.DoesNotContain("魂等级牵制", note);
            float factor = SkillBoostRules.RestraintFactor(actual, design);
            Assert.True(factor > 0f && factor < 1f);
            string expectedPct = Math.Round((double)factor * 100d, 2, MidpointRounding.AwayFromZero).ToString("0.##");
            Assert.Contains(expectedPct + "%", note);
        }

        [Fact]
        public void RestraintNote_UsesSlotCapWhenDesignYearUnset()
        {
            // 缺省设计年份（0）= 槽原始上限 ⇒ 实际年份低于上限即被牵制
            int cap = SkillForgeIntegralRules.SlotCap(1);
            Assert.Null(SkillForgeDesignYearRules.RestraintNote(0, 1, cap));
            string note = SkillForgeDesignYearRules.RestraintNote(0, 1, Math.Max(1, cap / 2));
            Assert.NotNull(note);
            Assert.Contains("只能发挥", note);
        }

        // ---- 额度拆分告知 ----

        [Fact]
        public void QuotaNote_MatchesQuotaBreakdown_AndSaysOverQuotaIsBoostOnly()
        {
            float baseScore, yearQuota, overQuota;
            SkillForgeIntegralRules.QuotaBreakdown(3, 0, out baseScore, out yearQuota, out overQuota);
            // 基础卡文案批 · 第 2 轮：缺省句改「没填超限年份（= 按这一档上限 N 年，无超限）」、
            // 尾句改「只能用来买额外强化项」——按新口径同步，不是放宽（数字/含义不变）
            string dflt = SkillForgeDesignYearRules.QuotaNote(3, 0);
            Assert.Contains("没填超限年份", dflt);
            Assert.Contains("按这一档上限 " + SkillForgeIntegralRules.SlotCap(3).ToString() + " 年", dflt);
            Assert.Contains("正常年份积分", dflt);
            Assert.Contains("超限额外积分", dflt);
            Assert.Contains("只能用来买额外强化项", dflt);
            Assert.DoesNotContain("设计年份", dflt);
            Assert.DoesNotContain("加成项", dflt);

            // 超限设计年份 ⇒ 额外积分 > 0（结构锁：R>1 才有）
            int cap = SkillForgeIntegralRules.SlotCap(3);
            int design = (int)(cap * 1.2f);
            float b2, y2, o2;
            SkillForgeIntegralRules.QuotaBreakdown(3, design, out b2, out y2, out o2);
            Assert.True(o2 > 0f);
            string over = SkillForgeDesignYearRules.QuotaNote(3, design);
            Assert.Contains("超限年份 " + design + " 年", over);
        }

        // ---- 加成项 ----

        [Fact]
        public void BoostMultiplierNote_FollowsRateTable()
        {
            Assert.Null(SkillForgeDesignYearRules.BoostMultiplierNote(SkillBoostKind.None, 10f));
            Assert.Null(SkillForgeDesignYearRules.BoostMultiplierNote(SkillBoostKind.Damage, 0f));

            string dmg = SkillForgeDesignYearRules.BoostMultiplierNote(SkillBoostKind.Damage, 10f);
            float mult = SkillBoostRules.Multiplier(SkillBoostKind.Damage, 10f);
            Assert.Equal(1f + SkillIntegralRates.BoostDamagePctPerPoint * 10f / 100f, mult);
            Assert.Contains("×" + mult.ToString("0.###"), dmg);
            Assert.Contains("5%/分", dmg);

            // 层数型：倍率恒 1，走整数层
            string stacks = SkillForgeDesignYearRules.BoostMultiplierNote(SkillBoostKind.Stacks, 7f);
            Assert.Contains("+" + SkillBoostRules.StackBonus(7f) + " 层", stacks);
        }

        [Fact]
        public void BoostOverflowNote_OnlyWhenPointsExceedOverQuota()
        {
            // 参数 = 溢出量本身（单源 = SkillForgeBudget.Estimate(def).BoostOverflow）
            Assert.Null(SkillForgeDesignYearRules.BoostOverflowNote(0f));
            Assert.Null(SkillForgeDesignYearRules.BoostOverflowNote(-3f));
            string over = SkillForgeDesignYearRules.BoostOverflowNote(5f);
            Assert.NotNull(over);
            Assert.Contains("超出", over);
            Assert.Contains("5", over);
            // 基础卡文案批 · 第 2 轮：分配量→投入积分数 / 加成项→额外强化项 / 设计年份→超限年份 / 槽上限→这一档上限
            Assert.Contains("投入积分数超出", over);
            Assert.Contains("额外强化项只能由超限额外积分支付", over);
            Assert.Contains("先把超限年份填到超过这一档上限", over);
            Assert.DoesNotContain("设计年份", over);
            Assert.DoesNotContain("加成项", over);
            Assert.Equal(5f, SkillForgeIntegralRules.OverQuotaOverflow(15f, 10f));
        }

        // ---- 基础卡文案批（FINAL-copy-spec §3）：档位 ↔ 必得环联动提示（5 分支 + 镜像）----

        [Fact]
        public void SlotFixedRingHint_NoFixedRing_TellsRandomPool()
        {
            bool warn;
            string t = SkillForgeDesignYearRules.SlotFixedRingHint(1, 0, out warn);
            Assert.False(warn);
            Assert.Contains("还没设「指定第几环必得」", t);
            Assert.Contains("随机抽签", t);
            Assert.Contains("指定第几环进随机池", t);
        }

        [Fact]
        public void SlotFixedRingHint_SameSlotAndRing_IsCalmAndStatesCap()
        {
            bool warn;
            string t = SkillForgeDesignYearRules.SlotFixedRingHint(3, 3, out warn);
            Assert.False(warn);
            Assert.Contains("档位和必得环一致", t);
            Assert.Contains("第 3 档上限 " + SkillForgeIntegralRules.SlotCap(3) + " 年", t);
            Assert.Contains("在第 3 环必得", t);
        }

        [Fact]
        public void SlotFixedRingHint_OneStepApart_IsGrayNotWarn()
        {
            bool warn;
            string t = SkillForgeDesignYearRules.SlotFixedRingHint(2, 3, out warn);
            Assert.False(warn);
            Assert.Contains("第 2 档（上限 " + SkillForgeIntegralRules.SlotCap(2) + " 年）", t);
            Assert.Contains("第 3 环（上限 " + SkillForgeIntegralRules.SlotCap(3) + " 年）", t);
            Assert.Contains("额度按第 2 档借", t);
            Assert.DoesNotContain("⚠", t);
            string up = SkillForgeDesignYearRules.SlotFixedRingHint(3, 2, out warn);
            Assert.False(warn);
            Assert.Contains("额度按第 3 档借", up);
            Assert.DoesNotContain("⚠", up);
        }

        [Fact]
        public void SlotFixedRingHint_FarAbove_Warns()
        {
            bool warn;
            string t = SkillForgeDesignYearRules.SlotFixedRingHint(5, 2, out warn);
            Assert.True(warn);
            Assert.Contains("⚠", t);
            Assert.Contains("远高于必得环", t);
            Assert.Contains("超限更难达成", t);
            Assert.Contains("额外强化项", t);
            Assert.Contains("牵制打折", t);
            Assert.Contains("基础伤害按玩家实际吸到的环年份算", t);
        }

        [Fact]
        public void SlotFixedRingHint_FarBelow_Warns()
        {
            bool warn;
            string t = SkillForgeDesignYearRules.SlotFixedRingHint(2, 5, out warn);
            Assert.True(warn);
            Assert.Contains("⚠", t);
            Assert.Contains("远低于必得环", t);
            Assert.Contains("额度借低了", t);
            Assert.Contains("技能实际在第 5 环拿到", t);
        }

        [Fact]
        public void FixedRingMirrorHint_MirrorRules()
        {
            bool warn;
            Assert.Null(SkillForgeDesignYearRules.FixedRingMirrorHint(3, 0, out warn));
            Assert.False(warn);
            string same = SkillForgeDesignYearRules.FixedRingMirrorHint(3, 3, out warn);
            Assert.False(warn);
            Assert.Equal("它的额度档位是第 3 档（上限 " + SkillForgeIntegralRules.SlotCap(3) + " 年）", same);
            string diff = SkillForgeDesignYearRules.FixedRingMirrorHint(4, 2, out warn);
            Assert.True(warn);
            Assert.Contains("第 4 档", diff);
            string one = SkillForgeDesignYearRules.FixedRingMirrorHint(2, 3, out warn);
            Assert.True(warn);
            Assert.Contains("第 2 档", one);
        }

        [Fact]
        public void Panel_RendersLinkedHints_ViaCoreFunctions()
        {
            string panel = Src("src", "SkillForgePanel.cs");
            Assert.Contains("SkillForgeDesignYearRules.SlotFixedRingHint(", panel);
            Assert.Contains("SkillForgeDesignYearRules.FixedRingMirrorHint(", panel);
        }

        // ---- 面板源码形状锁：字段本体走 LayerCommon meta 渲染器（不手写第二份读写）----

        [Fact]
        public void Panel_RootSection_UsesCommonMetaRenderer_AndNoHandWrittenWireRead()
        {
            string panel = Src("src", "SkillForgePanel.cs");
            Assert.Contains("ForgeFieldMetaTable.LayerCommon, meta", panel);              // BuildMetaFieldRow 单源
            Assert.Contains("SkillForgeDesignYearRules.SlotOptionLabel(", panel);
            Assert.Contains("SkillForgeDesignYearRules.CapsNote(", panel);
            Assert.Contains("SkillForgeDesignYearRules.QuotaNote(", panel);
            Assert.Contains("SkillForgeDesignYearRules.RestraintNote(", panel);
            Assert.Contains("SkillForgeDesignYearRules.BoostOverflowNote(", panel);
            // §9 小单 2（收敛）：溢出量只许来自引擎门面，禁面板自算第二套（QuotaBreakdown 旧路径必须消失）
            Assert.Contains("SkillForgeBudget.Estimate(def).BoostOverflow", panel);
            Assert.DoesNotContain("QuotaBreakdown(slot, def.OverAbsorbYear", panel);
            // 面板不得直写 wire：over_absorb_year / boost_points 一律经 ForgePanelLayerMap.TryWrite
            Assert.DoesNotContain("def.OverAbsorbYear =", panel);
            Assert.DoesNotContain("def.BoostPoints =", panel);
            // 魂技位复用既有 slot 键（禁造重复键）
            Assert.Contains("def.Slot = SkillForgeDesignYearRules.ClampSlot(", panel);
            // uiprobe 族覆盖：根层新增的下拉控件（魂技位）必须入 forge.metarow 运行族；
            // 其余新控件（boost_kind 下拉 / over_absorb_year 数值输入）走 BuildMetaFieldRow 统一登记口
            Assert.Contains("s_metaRowBtns.Add(slotRow.Button)", panel);
            Assert.Contains("if (row.Button != null) s_metaRowBtns.Add(row.Button)", panel);
            // 入口单点（批 C P3a A1 修，翻面）：根层区段已搬进基础卡的卡片分支，入参改为该分支的 content；
            // 全文件仍必须**恰一处**调用（否则整块 UI 静默消失，且面板源码形状锁仍全绿）。
            Assert.Equal(1, CountOf(panel, "BuildRootYearBoostSection(content, def);"));
            Assert.Equal(0, CountOf(panel, "BuildRootYearBoostSection(s_paramScroll.content, def);"));
            // 且必须落在基础卡渲染器里（E1：谁都能调 = 早晚有人挪回卡片 early-return 之后）。
            // 本文件没有方法体提取工具 ⇒ 用「渲染器签名之后 2000 字符窗口内命中」这一保守判据。
            int rendererAt = panel.IndexOf("private static void BuildCommonCardEditor(", StringComparison.Ordinal);
            int callAt = panel.IndexOf("BuildRootYearBoostSection(content, def);", StringComparison.Ordinal);
            Assert.True(rendererAt >= 0 && callAt > rendererAt && callAt - rendererAt < 2000,
                "根层区段调用不在基础卡渲染器体内（可能被挪回卡片 early-return 之后）");
            // R5 诚实标注：官方技标准分统一调整中（负分黄字里的玩家面文案，禁静默删）
            Assert.Contains("官方技标准分统一调整中", panel);
        }

        [Fact]
        public void YearPreview_UsesServerCfgSlotCap_NotFactoryTable()
        {
            // 基础卡文案批（FINAL-copy-spec §5.5）：精调投入上限 / 环系数预览与档位下拉同源（SlotCap cfg 实机值）。
            Func<int, int> saved = SkillForgeIntegralRules.SlotCapResolver;
            try
            {
                SkillForgeIntegralRules.SlotCapResolver = slot => 111 * slot;
                Assert.Equal(111, SkillForgeYearPreviewRules.RingCapacity(1));
                Assert.Equal(333, SkillForgeYearPreviewRules.RingCapacity(3));
                Assert.Equal(ArchetypeRules.RingYearCoefficient(333), SkillForgeYearPreviewRules.CoefficientAt(3));
                var segs = SkillForgeYearPreviewRules.BuildTuneCapSegments(true, 238f);
                Assert.NotNull(segs);
                Assert.Equal("第3环 " + TuneInvestmentRules.MaxInvestment(333, 238f).ToString(System.Globalization.CultureInfo.InvariantCulture), segs[2]);
                Assert.Contains("上限 333 年", SkillForgeDesignYearRules.SlotOptionLabel(3));
            }
            finally
            {
                SkillForgeIntegralRules.SlotCapResolver = saved;
            }
        }

        private static int CountOf(string haystack, string needle)
        {
            int n = 0, i = 0;
            while ((i = haystack.IndexOf(needle, i, StringComparison.Ordinal)) >= 0) { n++; i += needle.Length; }
            return n;
        }

        private static string Src(params string[] parts)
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
    }
}
