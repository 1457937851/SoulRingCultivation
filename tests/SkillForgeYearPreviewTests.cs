using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 片 3（2026-12-08）：工坊「年份牵制」只读展示的 Core 契约。
    ///
    /// 三条验收铁律（规格 §3.2 / §3.3 / §6）：
    ///   ① 期望值必须**经 <see cref="ArchetypeRules.RingYearCoefficient"/> 现算**，不许锁字面表——
    ///      否则「预览写死数字」的变异会假绿；
    ///   ② 实现必须**转调**，不得重写 log10(...)/log10(...)：分母由 RingCoefficientFullYear / 10f 派生，
    ///      抄一份就与常量脱钩 ⇒ 这条用源码锁（禁 Math.Log10 / 禁裸满档年份字面量）兜底；
    ///   ③ 精调上限三条边界（spiritMax ≤ 0/NaN ⇒ 0、floor 前 +1e-4 尾差补偿、环 9 = 0）逐条落测。
    /// </summary>
    public sealed class SkillForgeYearPreviewTests
    {
        // ============================================================================================
        // 零、单源同行：环容量顶环 = 满档年份常量（两处都不得各写一份）
        // ============================================================================================

        [Fact]
        public void RingCaps_TopRing_EqualsFullYearConstant()
        {
            Assert.Equal(9, SkillForgeYearPreviewRules.RingCount);
            Assert.Equal(SoulProgression.DefaultRingCaps.Length, SkillForgeYearPreviewRules.RingCount);
            // 第 9 环容量 = 100% 系数年份 = RingCoefficientFullYear（任一处单独改都会红）
            Assert.Equal((int)ArchetypeRules.RingCoefficientFullYear, SoulProgression.DefaultRingCaps[8]);
            Assert.Equal(1f, ArchetypeRules.RingYearCoefficient(SoulProgression.DefaultRingCaps[8]));
        }

        // ============================================================================================
        // 一、环系数：逐环现算（不锁字面表），并锚两条规格级 oracle
        // ============================================================================================

        [Fact]
        public void CoefficientAt_IsExactlyTheSingleSourceFunction()
        {
            // bit 级相等（不是容差比较）：实现只能转调同一函数，抄一份 6 位小数表会在这里漂
            for (int ring = 1; ring <= SkillForgeYearPreviewRules.RingCount; ring++)
            {
                // 基础卡文案批（FINAL-copy-spec §5.5）：环容量取数源统一到 SkillForgeIntegralRules.SlotCap
                // （cfg 实机值；未注入时回落出厂表，与旧读数一致）——按新口径同步，不是放宽。
                int cap = SkillForgeIntegralRules.SlotCap(ring);
                Assert.Equal(ArchetypeRules.RingYearCoefficient(cap), SkillForgeYearPreviewRules.CoefficientAt(ring));
                Assert.Equal(cap, SkillForgeYearPreviewRules.RingCapacity(ring));
                Assert.Equal((float)cap, SkillForgeYearPreviewRules.RingYear(ring));
            }
        }

        [Fact]
        public void CoefficientTable_MatchesComputedExpectation_WithinReferenceTolerance()
        {
            // 规格 §3.2 的人工对照表只作 1e-3 级校验：期望值现算（不抄表）
            for (int ring = 1; ring <= SkillForgeYearPreviewRules.RingCount; ring++)
            {
                float expected = ArchetypeRules.RingYearCoefficient(SkillForgeIntegralRules.SlotCap(ring));
                Assert.InRange(SkillForgeYearPreviewRules.CoefficientAt(ring), expected - 1e-3f, expected + 1e-3f);
                // 系数恒在 [下限, 1.0]：越界说明公式被改写
                Assert.InRange(SkillForgeYearPreviewRules.CoefficientAt(ring),
                    ArchetypeRules.RingCoefficientMin, ArchetypeRules.RingCoefficientMax);
            }
            // 两条规格级 oracle（§6）：150 万年 == 1.0；第 1 环（423 年）≈ 0.314
            Assert.Equal(1f, SkillForgeYearPreviewRules.CoefficientAt(9));
            Assert.InRange(SkillForgeYearPreviewRules.CoefficientAt(1), 0.313f, 0.315f);
        }

        [Fact]
        public void CoefficientAt_OutOfRangeRing_DoesNotReturnZero()
        {
            // 越界环给环系数下限（不是 0）：0 会让下游除零
            Assert.Equal(ArchetypeRules.RingCoefficientMin, SkillForgeYearPreviewRules.CoefficientAt(0));
            Assert.Equal(ArchetypeRules.RingCoefficientMin, SkillForgeYearPreviewRules.CoefficientAt(10));
            Assert.Equal(0, SkillForgeYearPreviewRules.RingCapacity(0));
        }

        // ============================================================================================
        // 二、9 环实际值预览家族已删除（deadui 零消费政策，2026-12-10 验收 D3）
        //     · ScaleMainKnobHint / ScaleHeadline：主旋钮 C4 隐藏后零生产消费（旧 XML 注释声称
        //       BuildLegacyDmgScaleNote 引用它，实际那条提示自拼文案、并不引用，文档与实现不符）；
        //     · BuildRingScaleSegments / BuildRingScalePreview：9 环全表改挂块内 1/5/9 轻量摘要
        //       （BuildRingScaleSummary）后，只剩「彼此内部转调 + 测试引用」的空转链。
        //     ⇒ 零消费不得静默留死代码：四个符号与对应正向测试一并退役，锁形从「产出格式」反转为
        //       「符号不存在」。若将来真要复活 9 环全表，必须先有生产消费点，再撤本锁。
        // ============================================================================================
        [Fact]
        public void ZeroConsumption_RingScalePreviewFamily_RemovedFromCore()
        {
            string core = SourceLockKit.StripComments(Src("src", "Core", "SkillForgeYearPreviewRules.cs"));
            Assert.DoesNotContain("ScaleMainKnobHint", core);
            Assert.DoesNotContain("ScaleHeadline", core);
            Assert.DoesNotContain("BuildRingScaleSegments", core);
            Assert.DoesNotContain("BuildRingScalePreview", core);
            // 生产消费点仍在：块内轻量摘要没动（删的是 9 环全表，不是年份预览本身）
            Assert.Contains("BuildRingScaleSummary", core);
        }

        // ============================================================================================
        // 三、精调投入上限：三条边界（0/NaN ⇒ 0、+1e-4 补偿、环 9 = 0）
        // ============================================================================================

        [Fact]
        public void TuneCapAt_NonPositiveOrNaNSpiritMax_IsZero()
        {
            Assert.Equal(0, SkillForgeYearPreviewRules.TuneCapAt(1, 0f));
            Assert.Equal(0, SkillForgeYearPreviewRules.TuneCapAt(1, -50f));
            Assert.Equal(0, SkillForgeYearPreviewRules.TuneCapAt(1, float.NaN));
            Assert.Equal(0, SkillForgeYearPreviewRules.TuneCapAt(9, 1000f));
        }

        [Fact]
        public void TuneCapAt_IsFloorOfMinSpiritMaxAndCatchUp()
        {
            for (int ring = 1; ring <= 8; ring++)
            {
                int cap = SkillForgeIntegralRules.SlotCap(ring);
                float catchUp = TuneInvestmentRules.CatchUpInvestment(cap);
                // 魂力上限充足 ⇒ min 取追平投入（向下取整 + 尾差补偿）
                Assert.Equal((int)Math.Floor(catchUp + 1e-4), SkillForgeYearPreviewRules.TuneCapAt(ring, 1e9f));
                // 魂力上限小时 ⇒ min 取魂力上限；追平投入更小时 ⇒ min 取追平（逐环不同，故现算不写死）
                int minExpected = (int)Math.Floor(Math.Min(100.0, (double)catchUp) + 1e-4);
                Assert.Equal(minExpected, SkillForgeYearPreviewRules.TuneCapAt(ring, 100f));
                // 与单源函数逐位一致（本类只转调，不另写 min/floor）
                Assert.Equal(TuneInvestmentRules.MaxInvestment(cap, 238f),
                    SkillForgeYearPreviewRules.TuneCapAt(ring, 238f));
            }
        }

        [Fact]
        public void TuneCapAt_HasTailCompensation_BeforeFloor()
        {
            // 环 1 追平投入 ≈ 436.53：魂力上限给 435.99995（float 可表示且 ≠ 436）时，
            // +1e-4 补偿会把 435.99995 抬到 436.00005 ⇒ floor = 436；没有补偿会掉成 435（边界口径已钉死）。
            Assert.Equal(436, SkillForgeYearPreviewRules.TuneCapAt(1, 435.99995f));
        }

        [Fact]
        public void TuneCapPreview_RingByRing_WithKnownSpiritMax()
        {
            var segments = SkillForgeYearPreviewRules.BuildTuneCapSegments(true, 238f);
            Assert.NotNull(segments);
            Assert.Equal(9, segments.Count);
            for (int i = 0; i < segments.Count; i++)
            {
                int ring = i + 1;
                string expected = "第" + ring + "环 " + TuneInvestmentRules.MaxInvestment(
                    SkillForgeIntegralRules.SlotCap(ring), 238f).ToString(CultureInfo.InvariantCulture);
                Assert.Equal(expected, segments[i]);
            }
            // 环 9 满环无可投 ⇒ 如实显示 0（不是省略）
            Assert.Equal("第9环 0", segments[8]);
            // 首行带魂力上限数值
            Assert.Contains("238", SkillForgeYearPreviewRules.BuildTuneHeadline(true, 238f));
        }

        [Fact]
        public void TuneCapPreview_UnknownSpiritMax_ShowsPlaceholderNotZero()
        {
            Assert.Null(SkillForgeYearPreviewRules.BuildTuneCapSegments(false, 0f));
            Assert.Null(SkillForgeYearPreviewRules.BuildTuneCapPreview(false, 0f));
            // 魂力上限读不到（SoulState.Local == null）或 ≤ 0 ⇒ 只给占位文案，绝不显示 0
            string headline = SkillForgeYearPreviewRules.BuildTuneHeadline(false, 0f);
            Assert.Contains(SkillForgeYearPreviewRules.SpiritMaxUnknown, headline);
            Assert.DoesNotContain("上限 0", headline);
            Assert.Null(SkillForgeYearPreviewRules.BuildTuneCapSegments(true, 0f));
            Assert.Null(SkillForgeYearPreviewRules.BuildTuneCapSegments(true, float.NaN));
        }

        // ============================================================================================
        // 四、源码锁：实现只转调（禁重写公式），面板只渲染（禁新增控件种/探针锚）
        // ============================================================================================

        [Fact]
        public void CoreRules_DelegateOnly_NoFormulaCopy()
        {
            string text = Src("src", "Core", "SkillForgeYearPreviewRules.cs");
            // 三条单源必须真被转调
            Assert.Contains("ArchetypeRules.RingYearCoefficient(", text);
            Assert.Contains("TuneInvestmentRules.MaxInvestment(", text);
            Assert.Contains("SoulProgression.DefaultRingCaps", text); // 仅取环数长度（RingCount）
            // 基础卡文案批（§5.5）：环容量改读 cfg 实机槽上限（SkillForgeIntegralRules.SlotCap 单源）
            Assert.Contains("SkillForgeIntegralRules.SlotCap(", text);
            // 禁抄公式：分母由 RingCoefficientFullYear / 10f 派生，写死会与常量脱钩
            Assert.DoesNotContain("Math.Log10", text);
            Assert.DoesNotContain("1500000", text);
            // 尾差补偿也只在 TuneInvestmentRules 里存在。旧锁是逐字 needle「+ 1e-4」，只挡得住带空格那一种写法：
            // 把 `+1e-4` / `+  1e-4` / `1E-4` / `1e-04` / `0.0001` 换一种写就绕过去了（本文件现有两处注释恰好就是
            // 无空格的 `+1e-4`，所以当时为了放过注释不得不给 needle 加空格）。现改为正则 + 先剔注释：
            //   · 靶面剔注释：注释不执行，「补偿在别处」的说明不算抄公式（与 TrueBodyGlow / AimFeedback 同法）；
            //   · 正覆盖空格与科学计数法/小数变体：代码层一旦出现 epsilon 加法即红（只收紧，不放松代码检查）。
            Assert.DoesNotMatch(
                new Regex(@"\+\s*(?:1e-0?4|0?\.0001)", RegexOptions.IgnoreCase),
                SourceLockKit.StripComments(text));
        }

        // ============================================================================================
        // 积分片 c · C4：块内「倍率」行的轻量年份摘要 + 存量 legacy 只读提示
        // ============================================================================================

        [Fact]
        public void BuildRingScaleSummary_ThreeReferenceRings_ComputedFromCoefficient()
        {
            // 期望值一律经 ArchetypeRules.RingYearCoefficient 现算，禁锁字面表
            const float blockScale = 2f;
            string text = SkillForgeYearPreviewRules.BuildRingScaleSummary(blockScale);
            Assert.False(string.IsNullOrEmpty(text));
            // 只含 1/5/9 三个参考环（不再摊 9 环全表）
            Assert.DoesNotContain("第2环", text);
            Assert.DoesNotContain("第3环", text);
            Assert.Contains("第1环", text);
            Assert.Contains("第5环", text);
            Assert.Contains("第9环", text);
            Assert.Equal(3, CountOf(text, "环 "));

            // 数值 = 块倍率 × 该环系数（满档 ≥ 10 取整；此处 < 10 取两位小数）
            int[] rings = SkillForgeYearPreviewRules.SummaryRings;
            Assert.Equal(3, rings.Length);
            Assert.Equal(1, rings[0]);
            Assert.Equal(5, rings[1]);
            Assert.Equal(9, rings[2]);
            foreach (int ring in rings)
            {
                float cap = SkillForgeIntegralRules.SlotCap(ring);
                float expected = blockScale * ArchetypeRules.RingYearCoefficient(cap);
                string shown = Math.Round((double)expected, 2, MidpointRounding.AwayFromZero)
                    .ToString("0.##", CultureInfo.InvariantCulture);
                Assert.Contains("第" + ring + "环 " + shown, text);
            }

            // 脏值 ⇒ 不渲染
            Assert.Null(SkillForgeYearPreviewRules.BuildRingScaleSummary(0f));
            Assert.Null(SkillForgeYearPreviewRules.BuildRingScaleSummary(-1f));
            Assert.Null(SkillForgeYearPreviewRules.BuildRingScaleSummary(float.NaN));
        }

        [Fact]
        public void BuildLegacyDmgScaleNote_DefaultSilent_LegacyMentionsValue()
        {
            // 缺省 1.0 / 脏值 ⇒ 不提示（普通技能零噪声）
            Assert.Null(SkillForgeYearPreviewRules.BuildLegacyDmgScaleNote(1f));
            Assert.Null(SkillForgeYearPreviewRules.BuildLegacyDmgScaleNote(0f));
            Assert.Null(SkillForgeYearPreviewRules.BuildLegacyDmgScaleNote(float.NaN));

            // 存量 ≠1 ⇒ 一行只读提示，带具体数值 + 「面板已不提供调整行」+ 指路到块内倍率
            string note = SkillForgeYearPreviewRules.BuildLegacyDmgScaleNote(7.36f);
            Assert.NotNull(note);
            Assert.Contains("7.36", note);
            Assert.Contains("面板已不提供调整行", note);
            Assert.Contains("倍率", note);
        }

        [Fact]
        public void Panel_RendersPreviewThroughHintRowOnly_NoNewControlKindOrAnchor()
        {
            string panel = Src("src", "SkillForgePanel.cs");
            // 积分片 c·C4（2026-12-10 尘拍）：主旋钮默认 1.0 隐藏，9 环全表摘掉，改挂块内「倍率」行
            // （BuildRingScaleSummary 1/5/9 三点轻量摘要）；精调上限预览保留。
            Assert.Contains("SkillForgeYearPreviewRules.BuildRingScaleSummary(", panel);
            Assert.Contains("SkillForgeYearPreviewRules.BuildTuneCapSegments(", panel);
            // 9 环全表 / 主旋钮文案已从 Core 删掉（见 ZeroConsumption_RingScalePreviewFamily_RemovedFromCore）；
            // 面板侧锁保留为「禁复活」单向门：将来若有人连同 Core 一起再接回去，本节至少先红一次
            Assert.DoesNotContain("SkillForgeYearPreviewRules.BuildRingScaleSegments(", panel);
            Assert.DoesNotContain("SkillForgeYearPreviewRules.BuildRingScalePreview(", panel);
            Assert.DoesNotContain("SkillForgeYearPreviewRules.ScaleHeadline", panel);
            Assert.DoesNotContain("SkillForgeYearPreviewRules.ScaleMainKnobHint", panel);

            // 单插点（批 C P3c 换宿主）：「无卡视图」整块撤除后，全局预览改挂基础卡尾部
            //（BuildParamPanelTail：年份预览 + 动作循环时间轴布局刷新），调用点必须恰 1 处且落在基础卡渲染器体内。
            Assert.Equal(1, CountOf(panel, "BuildYearPreviewRows(content, def);"));
            Assert.Equal(1, CountOf(panel, "BuildParamPanelTail(content, def);"));
            int commonCardAt = panel.IndexOf("private static void BuildCommonCardEditor(", StringComparison.Ordinal);
            int tailCallAt = panel.IndexOf("BuildParamPanelTail(content, def);", StringComparison.Ordinal);
            Assert.True(commonCardAt >= 0 && tailCallAt > commonCardAt && tailCallAt - commonCardAt < 4000,
                "全局预览调用不在基础卡渲染器体内");

            // 渲染只用 BuildHintRow（纯文本行）⇒ 不新增控件种
            string body = MethodBody(panel, "private static void BuildYearPreviewRows(");
            Assert.Contains("BuildHintRow(", body);
            Assert.DoesNotContain("NativeTab(", body);
            Assert.DoesNotContain("NativeText(", body);
            Assert.DoesNotContain("AddComponent<", body);
        }

        // ============================================================================================
        // 基础设施（与 UiProbeWiringLockTests 同法：[CallerFilePath] 定位仓库根）
        // ============================================================================================

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static string Src(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static int CountOf(string text, string needle)
        {
            int count = 0, index = 0;
            while ((index = text.IndexOf(needle, index, StringComparison.Ordinal)) >= 0)
            {
                count++;
                index += needle.Length;
            }
            return count;
        }

        /// <summary>取方法体（从签名到下一个 8 空格缩进的成员声明前），供「只调什么」的形状锁。</summary>
        private static string MethodBody(string text, string signature)
        {
            int start = text.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(start >= 0, "找不到方法签名：" + signature);
            int next = text.IndexOf("\n        private static", start + signature.Length, StringComparison.Ordinal);
            int alt = text.IndexOf("\n        public static", start + signature.Length, StringComparison.Ordinal);
            if (alt >= 0 && (next < 0 || alt < next)) next = alt;
            if (next < 0) next = text.Length;
            return text.Substring(start, next - start);
        }
    }
}
