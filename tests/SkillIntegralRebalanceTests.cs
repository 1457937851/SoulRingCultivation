using System;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 2026-12-22 年份额度改造（尘拍板「年份 = 额度，绝对提升」）锁：
    /// <para>① 新额度公式：额度 = 8 + 6.5 × T(年)，T(年) = MonsterScalingRules.HpMult × DmgMult（现成单源，禁另写公式）；
    /// design ≤ 槽上限 ⇒ over = 0；design &gt; 槽上限 ⇒ over = 超限基数 20 × 档位权重（第 5 批「方案 A」旧四档阶梯）。</para>
    /// <para>② 超限爆死提示 <see cref="SkillForgeDesignYearRules.OverLimitShockNote"/>：三档文案 + 档位边界（R=1.25 / 1.55）
    /// + 数字全部现调 <see cref="SoulShockRules"/> / <see cref="SkillForgeIntegralRules.SlotCap"/> 单源。</para>
    /// <para><b>串行口径</b>：本类写进程级静态 <see cref="SkillForgeIntegralRules.SlotCapResolver"/> ⇒ 挂 StaticRuntimeState 集合并 try/finally 还原。</para>
    /// </summary>
    [Collection("StaticRuntimeState")]
    public sealed class SkillIntegralRebalanceTests
    {
        // ============================================================================================
        // 一、年份额度公式
        // ============================================================================================

        [Fact]
        public void YearQuotaFactor_IsMonsterScalingProduct_SingleSource()
        {
            // T(年) 必须逐位等于 MonsterScalingRules.HpMult × DmgMult（现成单源，禁另写 log 公式）
            int[] years = { 1, 10, 11, 100, 423, 1000, 12000, 80000, 1500000, 10000000 };
            for (int i = 0; i < years.Length; i++)
            {
                int year = years[i];
                Assert.Equal(MonsterScalingRules.HpMult(year) * MonsterScalingRules.DmgMult(year),
                    SkillForgeIntegralRules.YearQuotaFactor(year), 6);
            }
            // 年 ≤ 10 ⇒ 两倍率都是 1 ⇒ T = 1（边界：T 不为 0）
            Assert.Equal(1f, SkillForgeIntegralRules.YearQuotaFactor(10), 6);
            Assert.True(SkillForgeIntegralRules.YearQuotaFactor(1500000) > SkillForgeIntegralRules.YearQuotaFactor(423));
        }

        [Fact]
        public void Quota_Constants_AreEightAndSixPointFive()
        {
            Assert.Equal(8f, SkillIntegralRates.BasicScore, 6);
            Assert.Equal(6.5f, SkillIntegralRates.NormalYearQuotaBase, 6);
            Assert.Equal(SkillIntegralRates.BasicScore, SkillIntegralQuotaValues.Defaults.EffectiveBasicScore, 6);
            Assert.Equal(SkillIntegralRates.NormalYearQuotaBase, SkillIntegralQuotaValues.Defaults.EffectiveNormalYearQuotaBase, 6);
        }

        [Fact]
        public void Quota_NineSlots_DefaultDesignYear_MatchesNewFormulaTable()
        {
            // 9 档实测新额度（额度 = 8 + 6.5 × T(槽上限)；无超限 over = 0）
            float[] expectedQuota =
            {
                20.6882f, 21.8301f, 23.5186f, 25.7575f, 27.7429f,
                28.9469f, 31.1908f, 32.3837f, 40.465f,
            };
            float previous = 0f;
            for (int slot = 1; slot <= 9; slot++)
            {
                int cap = SkillForgeIntegralRules.SlotCap(slot);
                float b, y, o;
                SkillForgeIntegralRules.QuotaBreakdown(slot, 0, out b, out y, out o);
                Assert.Equal(8f, b, 5);
                Assert.Equal(6.5f * SkillForgeIntegralRules.YearQuotaFactor(cap), y, 4);
                Assert.Equal(0f, o, 5);
                Assert.Equal(expectedQuota[slot - 1], b + y + o, 3);
                Assert.Equal(expectedQuota[slot - 1], SkillForgeIntegralRules.Quota(slot, 0), 3);
                // 年份 = 额度：档位越高（上限年份越高）额度单调上升
                Assert.True(b + y + o > previous, "第 " + slot + " 档额度没有随槽上限上升");
                previous = b + y + o;
            }
        }

        [Fact]
        public void Quota_DesignBelowOrAtCap_YearQuotaFollowsDesign_OverIsZero()
        {
            int cap = SkillForgeIntegralRules.SlotCap(3);
            float b, y, o;
            // design == cap（边界）
            SkillForgeIntegralRules.QuotaBreakdown(3, cap, out b, out y, out o);
            Assert.Equal(6.5f * SkillForgeIntegralRules.YearQuotaFactor(cap), y, 4);
            Assert.Equal(0f, o, 5);
            // design < cap（中档年份 400）
            SkillForgeIntegralRules.QuotaBreakdown(3, 400, out b, out y, out o);
            Assert.Equal(6.5f * SkillForgeIntegralRules.YearQuotaFactor(400), y, 4);
            Assert.Equal(0f, o, 5);
            // 低档年份（100 年）也会低于满档
            float low, lowOver;
            SkillForgeIntegralRules.QuotaBreakdown(3, 100, out b, out low, out lowOver);
            Assert.Equal(6.5f * SkillForgeIntegralRules.YearQuotaFactor(100), low, 4);
            Assert.Equal(0f, lowOver, 5);
            Assert.True(low < 6.5f * SkillForgeIntegralRules.YearQuotaFactor(cap));
            // 0 / 负数 ⇒ 按槽上限（缺省语义不变）
            float y0, yNeg, o0;
            SkillForgeIntegralRules.QuotaBreakdown(3, 0, out b, out y0, out o0);
            SkillForgeIntegralRules.QuotaBreakdown(3, -50, out b, out yNeg, out o0);
            Assert.Equal(6.5f * SkillForgeIntegralRules.YearQuotaFactor(cap), y0, 4);
            Assert.Equal(y0, yNeg, 6);
        }

        [Fact]
        public void Quota_DesignAboveCap_YearStaysAtCap_OverIsTierStair()
        {
            int cap = SkillForgeIntegralRules.SlotCap(3);
            float b, y, o;
            // design = cap + 1：刚过线 ⇒ year 仍 = 6.5×T(cap)，R 略大于 1 ⇒ 第一档 13/55 × 20 ≈ 4.7273
            SkillForgeIntegralRules.QuotaBreakdown(3, cap + 1, out b, out y, out o);
            Assert.Equal(6.5f * SkillForgeIntegralRules.YearQuotaFactor(cap), y, 4);
            Assert.Equal(SkillIntegralRates.OverQuotaBase * 13f / 55f, o, 4);
            Assert.Equal(4.7273f, o, 3);
            Assert.True(o > 0f);

            // design = 2×cap：R = 2 ⇒ 封顶档 55/55 × 20 = 20
            int twice = cap * 2;
            SkillForgeIntegralRules.QuotaBreakdown(3, twice, out b, out y, out o);
            Assert.Equal(6.5f * SkillForgeIntegralRules.YearQuotaFactor(cap), y, 4);
            Assert.Equal(SkillIntegralRates.OverQuotaBase, o, 4);
            Assert.Equal(20f, o, 3);

            // 超限额外分单调不降（R 越大档位不降）
            float prevOver = 0f;
            for (int k = 2; k <= 8; k++)
            {
                float yr, ov;
                SkillForgeIntegralRules.QuotaBreakdown(3, cap * k, out b, out yr, out ov);
                Assert.Equal(6.5f * SkillForgeIntegralRules.YearQuotaFactor(cap), yr, 4);
                Assert.True(ov >= prevOver, "设计年份 " + (cap * k) + " 的超限额外分不应下降");
                prevOver = ov;
            }
        }

        [Fact]
        public void Quota_OverQuotaTierStair_ValuesAndBoundaries()
        {
            // 第 5 批方案 A：旧四档阶梯（R = design / cap，SoulShockRules 四档 13/21/31/55 ÷ 55 × 超限基数 20）：
            //   R ≤ 1.25 ⇒ 4.7273；≤ 1.55 ⇒ 7.6364；≤ 1.85 ⇒ 11.2727；更大 ⇒ 20；R ≤ 1 ⇒ 0。
            // 槽 3 上限 1760：×1.25 = 2200、×1.55 = 2728、×1.85 = 3256 均为整数，浮点比恰在档位边界（≤ 归入本档）。
            int cap = SkillForgeIntegralRules.SlotCap(3);
            Assert.Equal(1760, cap);
            float[] stair = { 4.7273f, 7.6364f, 11.2727f, 20f };
            int[] boundaryDesign = { 2200, 2728, 3256 };
            for (int i = 0; i < boundaryDesign.Length; i++)
            {
                float b, y, o;
                SkillForgeIntegralRules.QuotaBreakdown(3, boundaryDesign[i], out b, out y, out o);
                Assert.Equal(6.5f * SkillForgeIntegralRules.YearQuotaFactor(cap), y, 4);
                Assert.Equal(stair[i], o, 3);
            }
            // 刚超过边界一点 ⇒ 落入下一档
            float b2, y2, o2;
            SkillForgeIntegralRules.QuotaBreakdown(3, 2201, out b2, out y2, out o2);
            Assert.Equal(stair[1], o2, 3);
            SkillForgeIntegralRules.QuotaBreakdown(3, 2729, out b2, out y2, out o2);
            Assert.Equal(stair[2], o2, 3);
            SkillForgeIntegralRules.QuotaBreakdown(3, 3257, out b2, out y2, out o2);
            Assert.Equal(stair[3], o2, 3);
            // R = 1.0（design == cap）与 design < cap ⇒ over 恰 0
            float b3, y3, o3;
            SkillForgeIntegralRules.QuotaBreakdown(3, cap, out b3, out y3, out o3);
            Assert.Equal(0f, o3, 6);
            SkillForgeIntegralRules.QuotaBreakdown(3, cap / 2, out b3, out y3, out o3);
            Assert.Equal(0f, o3, 6);
            // 四档代表值（R=1.1/1.4/1.7/2.3）
            int[] designByTier = { 1936, 2464, 2992, 4048 };
            for (int i = 0; i < designByTier.Length; i++)
            {
                float bb, yy, oo;
                SkillForgeIntegralRules.QuotaBreakdown(3, designByTier[i], out bb, out yy, out oo);
                Assert.Equal(stair[i], oo, 3);
            }
            // 档位权重缩放 cfg（第四键）恢复生效：scale 0 ⇒ over 恒 0
            var zeroScale = new SkillIntegralQuotaValues { OverQuotaWeightScale = 0f };
            float bz, yz, oz;
            SkillForgeIntegralRules.QuotaBreakdown(3, cap * 3, zeroScale, out bz, out yz, out oz);
            Assert.Equal(0f, oz, 6);
        }

        [Fact]
        public void Quota_ExplicitOverload_UsesCustomValues()
        {
            var zeroBase = new SkillIntegralQuotaValues { BasicScore = 0f, NormalYearQuotaBase = 10f, OverQuotaBase = 30f };
            int cap = SkillForgeIntegralRules.SlotCap(2);
            float b, y, o;
            SkillForgeIntegralRules.QuotaBreakdown(2, 0, zeroBase, out b, out y, out o);
            Assert.Equal(0f, b, 6);
            Assert.Equal(10f * SkillForgeIntegralRules.YearQuotaFactor(cap), y, 4);
            Assert.Equal(0f, o, 6);
            // 超限：over 吃显式额度实例的 OverQuotaBase（不再吃年度系数）；R=3 ⇒ 封顶档 ×30 = 30
            SkillForgeIntegralRules.QuotaBreakdown(2, cap * 3, zeroBase, out b, out y, out o);
            Assert.Equal(10f * SkillForgeIntegralRules.YearQuotaFactor(cap), y, 4);
            Assert.Equal(30f, o, 4);
            // R=1.1 ⇒ 第一档 13/55 × 30 ≈ 7.0909
            SkillForgeIntegralRules.QuotaBreakdown(2, (int)(cap * 1.1f), zeroBase, out b, out y, out o);
            Assert.Equal(30f * 13f / 55f, o, 4);
        }

        [Fact]
        public void QuotaNote_ReadsNaturally_WithNewNumbers()
        {
            // 文案随 QuotaBreakdown 自动跟新公式（实跑核对通顺）
            string dflt = SkillForgeDesignYearRules.QuotaNote(1, 0);
            Assert.Contains("没填超限年份（= 按这一档上限 423 年，无超限）", dflt);
            Assert.Contains("正常年份积分 12.69 + 超限额外积分 0", dflt);
            Assert.Contains("超限额外积分只能用来买额外强化项", dflt);

            // 846 年 = 上限 423 的 2 倍 ⇒ R=2 ⇒ 封顶档 20
            string over = SkillForgeDesignYearRules.QuotaNote(1, 846);
            Assert.Contains("超限年份 846 年", over);
            Assert.Contains("正常年份积分 12.69 + 超限额外积分 20", over);
            Assert.Contains("超额额外 +20", over);
        }

        // ============================================================================================
        // 二、超限爆死提示（OverLimitShockNote）
        // ============================================================================================

        [Fact]
        public void ShockNote_NullWhenNotOverCap()
        {
            bool fatal;
            Assert.Null(SkillForgeDesignYearRules.OverLimitShockNote(0, 3, out fatal));
            Assert.False(fatal);
            Assert.Null(SkillForgeDesignYearRules.OverLimitShockNote(-10, 3, out fatal));
            Assert.False(fatal);
            int cap = SkillForgeIntegralRules.SlotCap(3);
            Assert.Null(SkillForgeDesignYearRules.OverLimitShockNote(cap, 3, out fatal));
            Assert.False(fatal);
            Assert.Null(SkillForgeDesignYearRules.OverLimitShockNote(cap - 1, 3, out fatal));
            Assert.False(fatal);
        }

        [Fact]
        public void ShockNote_Tier1_AtExact125Boundary_Is130PerRound_520Total()
        {
            // 槽 9 上限 1,500,000 ⇒ 1.25× = 1,875,000 恰好在档位边界上（R ≤ 1.25 ⇒ f = 0.13）
            // H(9) = 1000 ⇒ 每轮 130、4 轮合计 520
            int cap = SkillForgeIntegralRules.SlotCap(9);
            Assert.Equal(1500000, cap);
            int year = 1875000;
            Assert.Equal(1.25f, year / (float)cap);
            Assert.Equal(0.13f, SoulShockRules.DamageRatio(year, cap), 4);

            bool fatal;
            string note = SkillForgeDesignYearRules.OverLimitShockNote(year, 9, out fatal);
            Assert.False(fatal);
            Assert.NotNull(note);
            int rounds = SoulShockRules.RoundCount;
            float perRound = SoulShockRules.PerRoundDamage(year, cap, 9); // 1000 × 0.13 = 130
            Assert.Equal(130f, perRound, 4);
            Assert.Contains("超限年份 1875000 年（这一档上限 1500000 年的 1.25 倍）", note);
            Assert.Contains("灵魂震荡 " + rounds.ToString(CultureInfo.InvariantCulture) + " 轮", note);
            Assert.Contains("每轮扣 130 点真伤（合计约 520 点；先扣护盾再扣真伤、无视护甲）", note);
            Assert.Contains("血量够能挺过去", note);
            Assert.Contains("只是设计额度", note);
            // 审核 M1：文案尾部必须带「原始上限最坏情况 / 体质加成阈值更高」兜底句
            Assert.Contains("最坏情况", note);
            Assert.Contains("伤害会更轻", note);
            Assert.DoesNotContain("必死", note);
            Assert.DoesNotContain("最大生命", note);
            Assert.DoesNotContain("固定真伤", note);
        }

        [Fact]
        public void ShockNote_Tier2_JustAbove125_IsMedium_NotFatal()
        {
            int cap = SkillForgeIntegralRules.SlotCap(9);
            int year = 1875001; // 刚过 1.25× ⇒ f 略 > 0.13（仍 << 0.15 ⇒ 每轮 130 / 合计 520 的显示值不变）
            Assert.True(SoulShockRules.DamageRatio(year, cap) > 0.13f);
            bool fatal;
            string note = SkillForgeDesignYearRules.OverLimitShockNote(year, 9, out fatal);
            Assert.False(fatal);
            Assert.Contains("每轮扣 130 点真伤", note);
            Assert.Contains("合计约 520 点", note);
            Assert.Contains("血量不够会爆体致死", note);
            Assert.DoesNotContain("必死", note);
        }

        [Fact]
        public void ShockNote_Tier2_AtExact155Boundary_Is210PerRound_NotFatal()
        {
            // 1.55 × 1,500,000 = 2,325,000 恰在档位上（R ≤ 1.55 ⇒ f = 0.21；H(9)=1000 ⇒ 每轮 210、合计 840）
            int cap = SkillForgeIntegralRules.SlotCap(9);
            int year = 2325000;
            Assert.Equal(1.55f, year / (float)cap);
            Assert.Equal(0.21f, SoulShockRules.DamageRatio(year, cap), 4);
            bool fatal;
            string note = SkillForgeDesignYearRules.OverLimitShockNote(year, 9, out fatal);
            Assert.False(fatal);
            Assert.Contains("每轮扣 210 点真伤", note);
            Assert.Contains("合计约 840 点", note);
            Assert.Contains("血量不够会爆体致死", note);
        }

        [Fact]
        public void ShockNote_Tier3_JustAbove155_IsHeavyTier_Fatal()
        {
            // 2,325,001 ⇒ R > 1.55 ⇒「重档」（旗标 fatal=true；语义已从「必死」改为「重档」）
            // f ≈ 0.21+ε ⇒ 每轮 210 / 合计 840（显示值不变）；K = 4×f(1.55) = 0.84
            int cap = SkillForgeIntegralRules.SlotCap(9);
            int year = 2325001;
            Assert.True(SoulShockRules.DamageRatio(year, cap) > 0.21f);
            bool fatal;
            string note = SkillForgeDesignYearRules.OverLimitShockNote(year, 9, out fatal);
            Assert.True(fatal);
            Assert.Contains("每轮扣 210 点真伤", note);
            Assert.Contains("合计约 840 点", note);
            Assert.Contains("重档", note);
            Assert.Contains("基准血量 H 的 0.84 倍", note);
            Assert.Contains("实际生死看你当前血量/护盾与角色面板的动态上限", note);
            Assert.Contains("只是设计额度", note);
            Assert.DoesNotContain("必死", note);
            Assert.DoesNotContain("任何血量都扛不住", note);
        }

        [Fact]
        public void ShockNote_FarAbove185_IsHeavyTier_Fatal()
        {
            // R > 1.85 ⇒ f > 0.31（不是把 0.31 写死）；year 2,775,001 ⇒ f ≈ 0.31000026 ⇒ 每轮 310 / 合计 1240
            int cap = SkillForgeIntegralRules.SlotCap(9);
            int year = 2775001;
            Assert.True(SoulShockRules.DamageRatio(year, cap) > 0.31f);
            bool fatal;
            string note = SkillForgeDesignYearRules.OverLimitShockNote(year, 9, out fatal);
            Assert.True(fatal);
            Assert.Contains("每轮扣 310 点真伤", note);
            Assert.Contains("合计约 1240 点", note);
            Assert.Contains("重档", note);
            Assert.DoesNotContain("必死", note);
        }

        [Fact]
        public void ShockNote_FollowsInjectedSlotCapAndSlotHpBase()
        {
            // 数字必须现调 SlotCap（房主改 cfg 上限会跟着变）+ ShockHpBase（环位不同基准不同：H(1)=180）
            Func<int, int> oldResolver = SkillForgeIntegralRules.SlotCapResolver;
            try
            {
                SkillForgeIntegralRules.SlotCapResolver = delegate { return 100; };
                bool fatal;
                string note = SkillForgeDesignYearRules.OverLimitShockNote(120, 1, out fatal);
                Assert.False(fatal);
                Assert.Contains("超限年份 120 年（这一档上限 100 年的 1.2 倍）", note);
                // R=1.2 ⇒ f = 0.52×0.2 = 0.104；H(1)=180 ⇒ 每轮 18.72、合计 74.88
                Assert.Contains("每轮扣 18.72 点真伤", note);
                Assert.Contains("合计约 74.88 点", note);
                Assert.Contains("血量够能挺过去", note);

                // 同一超限年份，房主把上限改低到 70 ⇒ R = 1.714（落 1.55..1.85 段）⇒ f = 0.21+(1.714−1.55)×(0.10/0.30) = 0.2647619
                // ⇒ 每轮 47.66、合计 190.63；R > 1.55 ⇒ 重档（文案跟着上限走）
                SkillForgeIntegralRules.SlotCapResolver = delegate { return 70; };
                string tight = SkillForgeDesignYearRules.OverLimitShockNote(120, 1, out fatal);
                Assert.True(fatal);
                Assert.Equal(0.2647619f, SoulShockRules.DamageRatio(120, 70f), 5);
                Assert.Contains("这一档上限 70 年的 1.71 倍", tight);
                Assert.Contains("每轮扣 47.66 点真伤", tight);
                Assert.Contains("合计约 190.63 点", tight);
                Assert.Contains("重档", tight);

                // 上限抬高到 500 ⇒ 120 年不再超限 ⇒ 零噪声
                SkillForgeIntegralRules.SlotCapResolver = delegate { return 500; };
                Assert.Null(SkillForgeDesignYearRules.OverLimitShockNote(120, 1, out fatal));
                Assert.False(fatal);
            }
            finally
            {
                SkillForgeIntegralRules.SlotCapResolver = oldResolver;
            }
        }

        // ============================================================================================
        // 三、源码锁：数字单源 / 面板挂接位置
        // ============================================================================================

        [Fact]
        public void ShockNote_Core_HasNoHardcodedShockPercentages()
        {
            string core = SourceLockKit.StripComments(ReadSource("src", "Core", "SkillForgeDesignYearRules.cs"));
            string body = SourceLockKit.ExtractMethodBody(core, "public static string OverLimitShockNote(");
            // 禁抄字面量百分比 / 小数（13% / 21% / 31% / 55% 与 4 轮合计）；必须走 SoulShockRules
            // 2026-12-30：禁抄字面表扩充（新增斜率 / 反解倍数，防在 Note 里抄斜率或倍数）
            string[] forbidden = { "13%", "21%", "31%", "55%", "52%", "84%", "124%", "0.13", "0.21", "0.31", "0.55",
                "0.52", "4/15", "1/3", "24/65", "3.75", "2.7083333" };
            for (int i = 0; i < forbidden.Length; i++)
            {
                Assert.DoesNotContain(forbidden[i], body);
            }
            Assert.Contains("SoulShockRules.DamageRatio(", body);
            Assert.Contains("SoulShockRules.PerRoundDamage(", body);
            Assert.Contains("SoulShockRules.RoundCount", body);
            Assert.Contains("SkillForgeIntegralRules.SlotCap(", body);
            // 审核 N4（M3 已裁决保留，不得以改靶为名删）：fatal 直接按 Tier2MaxRatio 单源判（O-4(c) 判据未改）
            Assert.Contains("ratio > SoulShockRules.Tier2MaxRatio", body);
        }

        [Fact]
        public void Panel_HooksShockNote_RightUnderOverAbsorbYearRow()
        {
            string panel = ReadSource("src", "SkillForgePanel.cs");
            string body = SourceLockKit.ExtractMethodBody(panel, "private static void BuildRootYearBoostSection(");
            int inputAt = body.IndexOf("BuildRefreshableRootMetaRow(content, def, \"over_absorb_year\")", StringComparison.Ordinal);
            int noteAt = body.IndexOf("SkillForgeDesignYearRules.OverLimitShockNote(", StringComparison.Ordinal);
            Assert.True(inputAt > 0 && noteAt > inputAt, "爆死提示必须挂在「超限年份」输入行之后");
            Assert.Contains("BuildWarnHintRow(content, \"RootShockNote\", shockNote)", body);
            Assert.Contains("RootShockFatalNote", body);
            Assert.Contains("DdUiKit.NativePalette.WarnRed", body);
            // 被动技隐藏：整块在 yearBoost 守卫之内
            int guard = body.IndexOf("if (yearBoost)", StringComparison.Ordinal);
            Assert.True(guard > 0 && noteAt > guard);
        }

        // ---- helpers ----

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            for (int i = 0; i < parts.Length; i++) path = Path.Combine(path, parts[i]);
            return File.ReadAllText(path, System.Text.Encoding.UTF8).Replace("\r\n", "\n");
        }
    }
}
