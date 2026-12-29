using System;
using System.Collections.Generic;
using System.Globalization;

namespace DouluoDalu
{
    // ============================================================================================
    // 片 3（2026-12-08）：工坊面板「年份牵制」只读展示的**唯一算术源**（纯核心层，零 Unity）。
    //
    // 为什么单独建类而不是写在面板里：
    //   ① 面板（SkillForgePanel）跑在 Unity 进程，xUnit 进不去 ⇒ 若算术写在面板，测试只能锁源码字面量，
    //      而「预览写死数字」这类错误**字面量完全看不出来**；
    //   ② 两条口径各自已有单源实现（环系数 / 精调上限），本类是**转调方**而非第二份真源：
    //      · 环系数 ⇒ ArchetypeRules.RingYearCoefficient（分母由 RingCoefficientFullYear / 10f 派生）
    //      · 精调上限 ⇒ TuneInvestmentRules.MaxInvestment（min / floor / +1e-4 / 环 9 = 0 全在那份实现里）
    //      · 环容量 ⇒ SkillForgeIntegralRules.SlotCap（**cfg 实机值**；基础卡文案批 §5.5 起统一：旧值读
    //        SoulProgression.DefaultRingCaps 出厂表 ⇒ 房主改过各槽吸收上限后，预览与档位下拉/额度算的
    //        不是同一个数。未注入 cfg 时 SlotCap 自身回落出厂表，与旧行为逐位一致）
    //   ③ 本类**禁止**出现对数重写或满档年份裸字面量：抄公式 = 与常量脱钩（规格 §3.2 红线）。
    // 面板只负责把这里产出的字符串塞进现成 BuildHintRow ⇒ 不新增控件种、不新增探针锚。
    // ============================================================================================

    /// <summary>
    /// 年份牵制预览（片 3；积分片 c·C4 改挂块内倍率）：给定块内 <c>dmg_scale</c> 摊出 1/5/9 三个参考环的实际值；
    /// 给定 <c>spiritMax</c> 摊出 9 环精调上限。
    /// 「实际值 / 上限」都是**假设该技在第 N 环**的预览，不是当前技能的真实数值（真实值单源见
    /// <c>TuneInvestmentRuntime.MaxDamageInvestable</c>）—— 文案不得让玩家误以为可投这么多。
    /// </summary>
    public static class SkillForgeYearPreviewRules
    {
        /// <summary>
        /// 积分片 c·C4：存量根层 <c>dmg_scale ≠ 1</c> 的**只读诚实提示**（内置 261 条旧口径）。
        /// <para>🔴 禁复活已拆掉的 HiddenFieldLegacyNotice / HasLegacyValue（撞 LegacyNotice_RemovedFromCore 锁）：
        /// 这里只是一行纯文本，走现成 BuildHintRow，不新增控件种、不新增探针锚。</para>
        /// <para>为何要提示：引擎照旧按 legacy 计费（R1 根层 ≠1 按块内 scale 同费率计），但面板不再提供调整行 ——
        /// 不告知的话，作者会以为「面板里看不到 = 不存在」，而在标准分统一批之前这 261 条确实还在生效。</para>
        /// </summary>
        public static string BuildLegacyDmgScaleNote(float dmgScale)
        {
            if (float.IsNaN(dmgScale) || dmgScale <= 0f || Math.Abs(dmgScale - 1f) < 1e-4f) return null;
            return "根层「技能伤害系数」= " + FormatPlain(dmgScale)
                + "（旧口径遗留，面板已不提供调整行）；伤害请改效果块「倍率」，根层系数运行期照旧相乘";
        }

        /// <summary>
        /// 积分兑现预览**第三行**（积分片 c · M6 接真值，2026-12-10）：1/5/9 三个参考环的
        /// 「环系数 × 积分倍率 = 最终百分比」。
        /// <para>真值来源全是 Core 单源：环系数 ⇒ <see cref="ArchetypeRules.RingYearCoefficient"/>
        /// （经 <see cref="CoefficientAt"/> 转调）；积分倍率 ⇒ <see cref="SkillBoostRules.Multiplier"/>（面板只传入）。</para>
        /// <para>为何只在加成项启用时显示：未启用时本行与上方年份摘要完全重复（倍率 =1），
        /// 那是纯噪声（§4「加成项分配 &gt; 0 才显示第三行」）。</para>
        /// <para>百分比取整口径：**向下取整**。与规格示例（31%/59%/100% → ×1.5 = 47%/89%/150%）逐位一致，
        /// 显式钉死；这不是精度承诺，只是预览读数的呈现约定（禁当数值校验用）。</para>
        /// </summary>
        /// <param name="boostActive">加成项是否启用（kind ≠ 未选 且 分配量 &gt; 0）</param>
        /// <param name="boostMultiplier">积分倍率（<see cref="SkillBoostRules.Multiplier"/> 产出）</param>
        /// <returns>整行文案；未启用/脏值 ⇒ null（不渲染）</returns>
        public static string BuildChargePreview(bool boostActive, float boostMultiplier)
        {
            if (!boostActive) return null;
            if (float.IsNaN(boostMultiplier) || float.IsInfinity(boostMultiplier) || boostMultiplier <= 0f) return null;

            var parts = new List<string>(SummaryRings.Length);
            for (int i = 0; i < SummaryRings.Length; i++)
            {
                int ring = SummaryRings[i];
                float coeff = ArchetypeRules.RingYearCoefficient(SkillForgeIntegralRules.SlotCap(ring));
                float final = coeff * boostMultiplier;
                string seg = ring.ToString(CultureInfo.InvariantCulture) + " 环 " + PctFloor(coeff)
                    + "%×" + FormatPlain(boostMultiplier) + "=" + PctFloor(final) + "%";
                // 满额标记：系数 × 倍率 ≥ 1.0（再多也不会超——环系数封顶 1.0）
                if (final >= 1f - 1e-4f) seg += "（满额）";
                parts.Add(seg);
            }
            return "积分兑现：" + string.Join(" / ", parts);
        }

        /// <summary>桩的显式契约（面板渲染第二句用；本片已接真值，句子改成「数字来自 Core 单源」）。</summary>
        public const string ChargePreviewContract =
            "（环系数 × 积分倍率，数字全部来自 Core 单源，面板不自造计价；实际按该技装在第几环取值）";

        /// <summary>精调上限预览的首行（后半句由 <see cref="BuildTuneHeadline"/> 按魂力上限有无拼接）。</summary>
        public const string TuneHeadlinePrefix = "精调投入上限：假设该技分别在第 N 环时可投的点数";

        /// <summary>读不到魂力上限时的守卫文案（取不到 ≠ 0：禁显示 0）。</summary>
        public const string SpiritMaxUnknown = "上限以实际魂力上限为准（当前无法读取）";

        /// <summary>无数据时的占位（dmg_scale ≤ 0 / 读不到魂力上限）。</summary>
        public const string Placeholder = "—";

        /// <summary>环数（真源 = SoulProgression.DefaultRingCaps 的长度，不另写 9；只取长度不取数值）。</summary>
        public static int RingCount { get { return SoulProgression.DefaultRingCaps.Length; } }

        /// <summary>
        /// 第 N 环（1 基）的环容量年份；越界返回 0（不做上限钳制，越界即调用方错误的数据）。
        /// <para>基础卡文案批（2026-12-21 · FINAL-copy-spec §5.5）：改读 <see cref="SkillForgeIntegralRules.SlotCap"/>
        /// ——与「预设魂环年限」档位下拉 / 额度算同一个取数源（服务器 cfg 实机值）；未注入 cfg 时 SlotCap
        /// 自身回落出厂表，与旧读数逐位一致。</para>
        /// </summary>
        public static int RingCapacity(int ring)
        {
            if (ring < 1 || ring > RingCount) return 0;
            return SkillForgeIntegralRules.SlotCap(ring);
        }

        /// <summary>第 N 环的年份（环容量的 float 视图，取数单源同上）。</summary>
        public static float RingYear(int ring)
        {
            return RingCapacity(ring);
        }

        /// <summary>
        /// 第 N 环的环系数 —— <b>只转调</b> <see cref="ArchetypeRules.RingYearCoefficient"/>。
        /// 越界环给环系数下限（与 RingYearCoefficient 对非法年份的口径一致），不返回 0 以免除零。
        /// </summary>
        public static float CoefficientAt(int ring)
        {
            int cap = RingCapacity(ring);
            if (cap <= 0) return ArchetypeRules.RingCoefficientMin;
            return ArchetypeRules.RingYearCoefficient(cap);
        }

        /// <summary>若满档 <paramref name="dmgScale"/> 的技能落在第 N 环，其 dmg_scale 实际值。</summary>
        public static float ScaledValueAt(float dmgScale, int ring)
        {
            return dmgScale * CoefficientAt(ring);
        }

        /// <summary>
        /// 积分片 c·C4：效果块「倍率」行的**轻量年份摘要**（只取 1/5/9 三个参考环，不再摊 9 环全表）。
        /// <para>为何改挂块内：主旋钮默认隐藏后，年份预览必须跟着「玩家真正会改的那个倍率」走 ——
        /// 块内 scale 才是伤害配置入口；9 环全表在 10 号字 / 400 宽下本就要两行，块内再摊两行会把参数面挤爆。</para>
        /// <para>数值口径同 <see cref="ScaledValueAt"/>（块倍率 × 该环系数），显示规则同轻量摘要（满档 ≥ 10 取整）。
        /// 块倍率 ≤ 0 / NaN ⇒ null（不渲染）。</para>
        /// </summary>
        public static string BuildRingScaleSummary(float blockScale)
        {
            if (float.IsNaN(blockScale) || blockScale <= 0f) return null;
            var parts = new List<string>(SummaryRings.Length);
            for (int i = 0; i < SummaryRings.Length; i++)
            {
                int ring = SummaryRings[i];
                parts.Add("第" + ring.ToString(CultureInfo.InvariantCulture) + "环 "
                    + FormatScaled(ScaledValueAt(blockScale, ring), blockScale));
            }
            return "年份牵制：" + string.Join(" / ", parts) + "（装在第几环就按第几环的系数缩放本块倍率）";
        }

        /// <summary>
        /// 轻量摘要取的参考环（1 环起点 / 5 环中点 / 9 环满档）。
        /// 禁写死 9 以外的量：环数真源仍是 <see cref="RingCount"/>，越界由 <see cref="RingCapacity"/> 返回 0。
        /// </summary>
        public static readonly int[] SummaryRings = new[] { 1, 5, 9 };

        /// <summary>
        /// 第 N 环的精调投入上限 —— <b>只转调</b> <see cref="TuneInvestmentRules.MaxInvestment"/>（三条边界
        /// 全在那份实现里：spiritMax ≤ 0/NaN ⇒ 0、floor 前 +1e-4 尾差补偿、环 9 追平投入 0 ⇒ 上限 0）。
        /// </summary>
        public static int TuneCapAt(int ring, float spiritMax)
        {
            int cap = RingCapacity(ring);
            if (cap <= 0) return 0;
            return TuneInvestmentRules.MaxInvestment(cap, spiritMax);
        }

        /// <summary>
        /// 9 环精调上限分段（`第1环 436` … `第9环 0`）。
        /// <paramref name="spiritMaxKnown"/> = false（面板取不到 SoulState.Local）或魂力上限 ≤ 0 / NaN ⇒ null：
        /// 此时面板只显示 <see cref="SpiritMaxUnknown"/>，<b>绝不显示 0</b>（0 会被读成「投不了」）。
        /// </summary>
        public static IReadOnlyList<string> BuildTuneCapSegments(bool spiritMaxKnown, float spiritMax)
        {
            if (!spiritMaxKnown || float.IsNaN(spiritMax) || spiritMax <= 0f) return null;
            var list = new List<string>(RingCount);
            for (int ring = 1; ring <= RingCount; ring++)
            {
                list.Add("第" + ring.ToString(CultureInfo.InvariantCulture) + "环 "
                    + TuneCapAt(ring, spiritMax).ToString(CultureInfo.InvariantCulture));
            }
            return list;
        }

        /// <summary>9 环精调上限整行；不适用（读不到魂力上限）⇒ null。</summary>
        public static string BuildTuneCapPreview(bool spiritMaxKnown, float spiritMax)
        {
            var segments = BuildTuneCapSegments(spiritMaxKnown, spiritMax);
            return segments == null ? null : string.Join(" / ", segments);
        }

        /// <summary>精调上限首行：读得到 ⇒ 带魂力上限数值；读不到 ⇒ <see cref="SpiritMaxUnknown"/>。</summary>
        public static string BuildTuneHeadline(bool spiritMaxKnown, float spiritMax)
        {
            if (!spiritMaxKnown || float.IsNaN(spiritMax) || spiritMax <= 0f)
            {
                return TuneHeadlinePrefix + "：" + SpiritMaxUnknown;
            }
            return TuneHeadlinePrefix + "（魂力上限 "
                + ((int)Math.Floor(spiritMax)).ToString(CultureInfo.InvariantCulture) + "）";
        }

        /// <summary>
        /// 实际值的显示口径：满档 ≥ 10 取整、&lt; 10 取两位小数。
        /// 四舍五入用 AwayFromZero 显式钉死（第 6 环 63.77 记作 64；若改成 floor 会掉成 63 —— 规格 §3.2 要求写清）。
        /// </summary>
        private static string FormatScaled(float value, float dmgScale)
        {
            bool integral = dmgScale >= 10f;
            double rounded = Math.Round((double)value, integral ? 0 : 2, MidpointRounding.AwayFromZero);
            return rounded.ToString(integral ? "0" : "0.##", CultureInfo.InvariantCulture);
        }

        /// <summary>裸数值显示（倍率类，最多两位小数、不补尾零）：legacy 提示里的 1.5 / 2 / 7.36。</summary>
        private static string FormatPlain(float value)
        {
            double rounded = Math.Round((double)value, 2, MidpointRounding.AwayFromZero);
            return rounded.ToString("0.##", CultureInfo.InvariantCulture);
        }

        /// <summary>百分比取整（向下取整；×100）：积分兑现行的读数约定，见 <see cref="BuildChargePreview"/>。</summary>
        private static string PctFloor(float ratio)
        {
            double pct = Math.Floor((double)ratio * 100d + 1e-6);   // 1e-6 仅抵消浮点表示误差（0.59*100=58.999999）
            return pct.ToString("0", CultureInfo.InvariantCulture);
        }
    }
}
