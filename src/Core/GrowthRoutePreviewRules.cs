using System;
using System.Collections.Generic;
using System.Globalization;

namespace DouluoDalu
{
    // ============================================================================================
    // 可视化成长路线 · B1（2026-12-23）预览数字 + 文案分段单源（纯核心层）。
    // 规格真源：.scratch/mp-growth-route/spec.md §6.3 / §6.5 / §6.6 / §6.6 富文本分段。
    //
    // 只转调、不写公式（spec §6.6 红线）：
    //   · 年系数     ⇒ ArchetypeRules.RingYearCoefficient（第 9 槽体质后 1,575,000 年 ⇒ 既有 clamp 1.0）
    //   · 年份质量层 ⇒ SkillRingQualityRules.ValueMultiplier / RangeMultiplier（⇒ ArchetypeRules.RingYearMultiplier）
    //   · 槽原始上限 ⇒ SkillForgeIntegralRules.SlotCap（仅对话框右上小字的体质加成差值；Core 不读 cfg）
    // 对比基准（v4 口径）：两侧都用「各自档位的体质后上限年」（由宿主传入，Core 不自算体质）。
    // 方向：升 = Up（绿 ↑）/ 降 = Down（红 ↓）/ 不变 = Same（不写箭头，UI 不写 —，spec §6.6）。
    // 富文本：Core 产出 GrowthTextRun 列表，面板只把 Style 转成 <color>；「绿色只染数字」由本层保证。
    // 零 Unity / BepInEx 依赖；零 catch；纯静态无状态（不改任何全局）。
    // ============================================================================================

    /// <summary>数值对比方向（v4 口径：升绿↑ / 降红↓ / 不变无箭头）。</summary>
    public enum GrowthDirection
    {
        Same = 0,
        Up = 1,
        Down = 2
    }

    /// <summary>富文本分段样式（面板只负责把 Style 映射成 <color> 标签）。</summary>
    public enum GrowthTextStyle
    {
        Normal = 0,
        /// <summary>年份数字绿色（只染「802」「+38」「157.5」「+7.5」这类纯数字）。</summary>
        YearNumberGreen = 1,
        /// <summary>上升（绿 ↑）。</summary>
        Up = 2,
        /// <summary>下降（红 ↓）。</summary>
        Down = 3,
        /// <summary>高年→低年槽橙字警示行。</summary>
        WarnOrange = 4,
        /// <summary>低年→高年槽浅蓝提示行。</summary>
        InfoBlue = 5,
        /// <summary>黄字小提示（弹窗表下「设计额度仍是低档的」）。</summary>
        HintYellow = 6
    }

    /// <summary>一段带样式的文本（Core 组装，UI 只转标签）。</summary>
    public readonly struct GrowthTextRun
    {
        public readonly string Text;
        public readonly GrowthTextStyle Style;

        public GrowthTextRun(string text, GrowthTextStyle style)
        {
            Text = text ?? "";
            Style = style;
        }
    }

    /// <summary>预览数值的量纲（决定小数位、% 与单位、delta 单位）。</summary>
    public enum GrowthPreviewValueKind
    {
        /// <summary>伤害/倍率类（2 位小数，无单位）。</summary>
        Multiplier = 0,
        /// <summary>百分比类（1 位小数，正数带 +，后缀 %；delta 后缀「点」）。</summary>
        Percent = 1,
        /// <summary>定值类（1 位小数，无单位）。</summary>
        Flat = 2,
        /// <summary>时长类（1 位小数，后缀「秒」）。</summary>
        DurationSeconds = 3,
        /// <summary>距离/半径类（1 位小数，后缀「米」）。</summary>
        Meter = 4
    }

    /// <summary>某项预览数值的对比结果（PresetValue/TargetValue 已按量纲四舍五入，与文本一致）。</summary>
    public sealed class GrowthPreviewItem
    {
        public string Label = "";
        public GrowthPreviewValueKind Kind;
        public float PresetValue;
        public float TargetValue;
        public GrowthDirection Direction;
        public float Delta;
        public string PresetText = "";
        public string TargetText = "";
        public string DeltaText = "";
    }

    /// <summary>两个年份（预设档体质后上限年 → 本槽体质后上限年）的三条曲线对比结果。</summary>
    public readonly struct GrowthYearCompare
    {
        public readonly float PresetYear;
        public readonly float TargetYear;
        public readonly float PresetCoefficient;
        public readonly float TargetCoefficient;
        public readonly GrowthDirection CoefficientDirection;
        public readonly float CoefficientDelta;
        public readonly float PresetQuality;
        public readonly float TargetQuality;
        public readonly GrowthDirection QualityDirection;
        public readonly float QualityDelta;
        public readonly float PresetRange;
        public readonly float TargetRange;
        public readonly GrowthDirection RangeDirection;
        public readonly float RangeDelta;
        public readonly bool IsSameYear;

        public GrowthYearCompare(float presetYear, float targetYear,
            float presetCoefficient, float targetCoefficient,
            GrowthDirection coefficientDirection, float coefficientDelta,
            float presetQuality, float targetQuality,
            GrowthDirection qualityDirection, float qualityDelta,
            float presetRange, float targetRange,
            GrowthDirection rangeDirection, float rangeDelta,
            bool isSameYear)
        {
            PresetYear = presetYear;
            TargetYear = targetYear;
            PresetCoefficient = presetCoefficient;
            TargetCoefficient = targetCoefficient;
            CoefficientDirection = coefficientDirection;
            CoefficientDelta = coefficientDelta;
            PresetQuality = presetQuality;
            TargetQuality = targetQuality;
            QualityDirection = qualityDirection;
            QualityDelta = qualityDelta;
            PresetRange = presetRange;
            TargetRange = targetRange;
            RangeDirection = rangeDirection;
            RangeDelta = rangeDelta;
            IsSameYear = isSameYear;
        }
    }

    /// <summary>年份不匹配弹窗的全部字段（spec §6.5；Core 产出，面板只画）。</summary>
    public sealed class GrowthMismatchDialog
    {
        public string SkillName = "";
        public int PresetSlot;
        public int TargetSlot;
        public float PresetCapYear;
        public float TargetCapYear;
        public bool IsLowToHigh;
        public bool IsHighToLow;
        public string BannerText = "";
        public string RightNoteText = "";
        public string HeaderPresetText = "";
        public string HeaderTargetText = "";
        public string FootnoteText = "";
        public string LowToHighHint = "";
        public string OnlyHintNoteZh = "";
        public string CancelLabelZh = "";
        public string ConfirmLabelZh = "";
        public List<GrowthPreviewItem> Rows = new List<GrowthPreviewItem>();
        public List<string> UnscaledItems = new List<string>();
    }

    public static class GrowthRoutePreviewRules
    {
        /// <summary>「数值 ｜ 预设第 k 档 ｜ 放入本槽 ｜ 变化」四列表头里的固定列名（spec §6.5）。</summary>
        public const string ColumnValueZh = "数值";
        public const string ColumnChangeZh = "变化";

        /// <summary>低→高时表下逐字黄小字（尘拍板原文，spec §6.5）。</summary>
        public const string LowToHighHintZh =
            "虽然数值会因年份系数放大，但设计额度仍是低档的——通常不如用本槽的更高额度另做一个技能";

        public const string OnlyHintNoteZh = "仅提示，不阻止放入";
        public const string MismatchBannerPrefixZh = "注意！你正在将原本 ";
        public const string CancelLabelZh = "取消";
        public const string ConfirmLabelZh = "仍要放入";

        /// <summary>年份不缩减项一栏为空（spec §6.5：两列同值、变化列留空）。</summary>
        public const string UnchangedChangeText = "";

        /// <summary>伤害倍率行固定标签。</summary>
        public const string DamageLabel = "伤害倍率";
        public const string DotLabel = "持续伤害倍率";
        public const string DurationLabel = "持续";
        public const string RadiusLabel = "半径";
        /// <summary>B5 · m3：set_cooldown_or_flag 的 value（运行期吃质量层）行标签。</summary>
        public const string PayloadValueLabel = "效果值";

        // ---- B5 · M2（2026-12-23）：年份不匹配弹窗行区几何单源（面板只读这两个常数算高度，不自己写 24/150） ----
        /// <summary>弹窗行距（每行 20px 文本 + 4px 间隙，与面板 AddWarnRow 的 y -= 24f 同源）。</summary>
        public const float MismatchRowPitch = 24f;
        /// <summary>弹窗行区基准高度（≤6 行时的可视高度；超过则按行数撑高）。</summary>
        public const float MismatchRowsBaseHeight = 150f;

        /// <summary>
        /// B5 · M2：年份不匹配弹窗行区高度。行数 &gt; 6 时按 <see cref="MismatchRowPitch"/> 撑高（末尾留 4px 余量），
        /// 面板据此下移脚注 / 黄小字 / 说明 / 按钮并加大弹窗（内置技能 SHARED_WARCRY 最多 11 行 + 1 行不缩放 = 12 行）。
        /// </summary>
        public static float MismatchRowsHeight(int rowCount)
        {
            if (rowCount < 0) rowCount = 0;
            float need = rowCount * MismatchRowPitch + 4f;
            return need > MismatchRowsBaseHeight ? need : MismatchRowsBaseHeight;
        }

        // ============================================================================================
        // 1. 数值单源转调（禁止在本文件写第二份公式）
        // ============================================================================================

        /// <summary>年系数（伤害侧）— 只转调 <see cref="ArchetypeRules.RingYearCoefficient"/>（内部 clamp 0.2~1.0）。</summary>
        public static float YearCoefficient(float year)
        {
            return ArchetypeRules.RingYearCoefficient(year);
        }

        /// <summary>年份质量层（效果块数值/时长）— 只转调 <see cref="SkillRingQualityRules.ValueMultiplier"/>。</summary>
        public static float ValueMultiplier(float year, float stepPct = ArchetypeRules.DefaultYearStepPct, float capPct = ArchetypeRules.DefaultYearMaxPct)
        {
            return SkillRingQualityRules.ValueMultiplier(year, stepPct, capPct);
        }

        /// <summary>年份质量层（范围/半径，半步半封顶派生）— 只转调 <see cref="SkillRingQualityRules.RangeMultiplier"/>。</summary>
        public static float RangeMultiplier(float year, float stepPct = ArchetypeRules.DefaultYearStepPct, float capPct = ArchetypeRules.DefaultYearMaxPct)
        {
            return SkillRingQualityRules.RangeMultiplier(year, stepPct, capPct);
        }

        // ============================================================================================
        // 2. 方向与差值
        // ============================================================================================

        /// <summary>原始值比较方向（target &gt; preset ⇒ Up）。</summary>
        public static GrowthDirection DirectionOf(float presetValue, float targetValue)
        {
            if (targetValue > presetValue) return GrowthDirection.Up;
            if (targetValue < presetValue) return GrowthDirection.Down;
            return GrowthDirection.Same;
        }

        /// <summary>档位方向：本槽档号 &gt; 预设档号 ⇒ Up（低年→高年）；相等 ⇒ Same。</summary>
        public static GrowthDirection SlotDirection(int presetSlot, int targetSlot)
        {
            int p = SkillForgeDesignYearRules.ClampSlot(presetSlot);
            int t = SkillForgeDesignYearRules.ClampSlot(targetSlot);
            if (t > p) return GrowthDirection.Up;
            if (t < p) return GrowthDirection.Down;
            return GrowthDirection.Same;
        }

        /// <summary>
        /// 两个年份（预设档体质后上限年 → 本槽体质后上限年）的三条曲线对比：
        /// 年系数 / 质量层 / 范围各自算出方向与差值（判方向与差值按显示精度 3 位小数，与「显示相同则无箭头」一致）。
        /// </summary>
        public static GrowthYearCompare CompareYears(float presetYear, float targetYear,
            float stepPct = ArchetypeRules.DefaultYearStepPct, float capPct = ArchetypeRules.DefaultYearMaxPct)
        {
            float pc = YearCoefficient(presetYear);
            float tc = YearCoefficient(targetYear);
            float pq = ValueMultiplier(presetYear, stepPct, capPct);
            float tq = ValueMultiplier(targetYear, stepPct, capPct);
            float pr = RangeMultiplier(presetYear, stepPct, capPct);
            float tr = RangeMultiplier(targetYear, stepPct, capPct);

            float pc3 = RoundTo(pc, 3), tc3 = RoundTo(tc, 3);
            float pq3 = RoundTo(pq, 3), tq3 = RoundTo(tq, 3);
            float pr3 = RoundTo(pr, 3), tr3 = RoundTo(tr, 3);

            return new GrowthYearCompare(
                presetYear, targetYear,
                pc3, tc3, DirectionOf(pc3, tc3), Math.Abs(tc3 - pc3),
                pq3, tq3, DirectionOf(pq3, tq3), Math.Abs(tq3 - pq3),
                pr3, tr3, DirectionOf(pr3, tr3), Math.Abs(tr3 - pr3),
                presetYear == targetYear);
        }

        // ============================================================================================
        // 3. 格式（万 / 位小数 / 符号）
        // ============================================================================================

        /// <summary>系数显示（3 位小数、至少 1 位：`0.368` / `0.314` / `1.0`；第 9 槽 clamp 后显示 1.0）。</summary>
        public static string FormatCoefficient(float value)
        {
            return RoundTo(value, 3).ToString("0.0##", CultureInfo.InvariantCulture);
        }

        /// <summary>年份质量层倍率显示（同系数口径 `0.0##`：1.286 / 1.408 / 1.6）。</summary>
        public static string FormatQuality(float value)
        {
            return RoundTo(value, 3).ToString("0.0##", CultureInfo.InvariantCulture);
        }

        /// <summary>年份数字段（&lt; 100 万用原数；≥ 100 万用「万」：1575000 →「157.5」）。</summary>
        public static string YearNumberText(int year)
        {
            if (year >= 1000000)
            {
                double wan = Math.Round(year / 10000.0, 1, MidpointRounding.AwayFromZero);
                return wan.ToString("0.#", CultureInfo.InvariantCulture);
            }
            return year.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>年份单位段（≥ 100 万 ⇒「 万」；否则空串）。</summary>
        public static string YearUnitText(int year)
        {
            return year >= 1000000 ? " 万" : "";
        }

        /// <summary>年份单位 + 「年」：&lt;100 万 ⇒「 年」；≥100 万 ⇒「 万年」（万与年连写：「157.5 万年」）。</summary>
        public static string YearUnitWithNian(int year)
        {
            return year >= 1000000 ? " 万年" : " 年";
        }

        /// <summary>整段年份显示（`802 年` / `157.5 万年` / `84000 年`）。</summary>
        public static string FormatYear(int year)
        {
            return YearNumberText(year) + YearUnitWithNian(year);
        }

        /// <summary>体质加成量数字段（带符号；≥ 1 万用「万」：+75000 →「+7.5」）。</summary>
        public static string BonusNumberText(int bonus)
        {
            string sign = bonus < 0 ? "-" : "+";
            int abs = bonus < 0 ? -bonus : bonus;
            if (abs >= 10000)
            {
                double wan = Math.Round(abs / 10000.0, 1, MidpointRounding.AwayFromZero);
                return sign + wan.ToString("0.#", CultureInfo.InvariantCulture);
            }
            return sign + abs.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>体质加成量单位段（|量| ≥ 1 万 ⇒「 万」；否则空串）。</summary>
        public static string BonusUnitText(int bonus)
        {
            int abs = bonus < 0 ? -bonus : bonus;
            return abs >= 10000 ? " 万" : "";
        }

        /// <summary>整段体质加成显示（`+38` / `+7.5 万` / `-5`）。</summary>
        public static string FormatBonus(int bonus)
        {
            return BonusNumberText(bonus) + BonusUnitText(bonus);
        }

        // ============================================================================================
        // 4. 上限行 runs（绿色只染数字：`上限 ` + 绿「802」+ ` 年（体质加成 ` + 绿「+38」+ `）`）
        // ============================================================================================

        /// <summary>
        /// 「上限 {体质后上限年} 年（体质加成 +{delta}）」的富文本分段（spec §6.3 v4 口径：只有数字是绿色）。
        /// delta = bonusCap - rawCap（如第 9 槽 1500000 → 1575000：数字「157.5」绿、单位「 万」普通色）。
        /// </summary>
        public static IReadOnlyList<GrowthTextRun> BuildCapLineRuns(int rawCap, int bonusCap)
        {
            int delta = bonusCap - rawCap;
            var runs = new List<GrowthTextRun>(6);
            runs.Add(new GrowthTextRun("上限 ", GrowthTextStyle.Normal));
            runs.Add(new GrowthTextRun(YearNumberText(bonusCap), GrowthTextStyle.YearNumberGreen));
            runs.Add(new GrowthTextRun(YearUnitWithNian(bonusCap) + "（体质加成 ", GrowthTextStyle.Normal));
            runs.Add(new GrowthTextRun(BonusNumberText(delta), GrowthTextStyle.YearNumberGreen));
            runs.Add(new GrowthTextRun(BonusUnitText(delta) + "）", GrowthTextStyle.Normal));
            return runs;
        }

        /// <summary>上限行纯文本（= 拼 runs 的 Text；用于日志 / 测试）。</summary>
        public static string BuildCapLineText(int rawCap, int bonusCap)
        {
            return JoinText(BuildCapLineRuns(rawCap, bonusCap));
        }

        /// <summary>把 runs 的 Text 顺次拼成纯文本。</summary>
        public static string JoinText(IReadOnlyList<GrowthTextRun> runs)
        {
            if (runs == null) return "";
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < runs.Count; i++) sb.Append(runs[i].Text ?? "");
            return sb.ToString();
        }

        // ============================================================================================
        // 5. 技能预览项（输入 SkillDefV3；只做展示，不改任何数值公式）
        // ============================================================================================

        /// <summary>
        /// 从技能定义抽取「预设档 → 本槽」的数值对比行（spec §6.6）：
        ///   · damage / dot 的 scale × DmgScale 吃年系数（ArchetypeRules.RingYearCoefficient）；
        ///   · apply_buff / apply_debuff / heal_resource 的 value / value2 / amount 吃质量层（ScalesValue 为准）；
        ///   · apply_buff 的 duration 吃质量层（与运行期 RescalePayloadForQuality 同口径：apply_debuff 时长不缩）；
        ///   · radius 吃范围质量层（RangeMultiplier）；
        ///   · 被动 PassiveEffects 逐键 → 中文名（SkillForgeFieldLabels.Stat）+ 值吃质量层；
        ///   · 不缩放项（冷却 / 魂力 / 几何 distance / count / charges）不进本列表（见 BuildUnscaledItems）。
        /// 两参数年份 = 预设档体质后上限年 / 本槽体质后上限年（宿主注入；Core 不自算体质）。
        /// </summary>
        public static List<GrowthPreviewItem> BuildSkillPreview(
            SkillDefV3 def,
            float presetCapYear,
            float targetCapYear,
            float stepPct = ArchetypeRules.DefaultYearStepPct,
            float capPct = ArchetypeRules.DefaultYearMaxPct,
            bool qualityEnabled = true)
        {
            var items = new List<GrowthPreviewItem>();
            if (def == null) return items;

            float coeffPreset = YearCoefficient(presetCapYear);
            float coeffTarget = YearCoefficient(targetCapYear);
            // B5 · m2：服主关掉 cfg「年份质量」总开关 ⇒ 运行期 ApplyForYear(enabled=false) 原样返回不缩放，
            // 预览的质量层 / 范围层倍率同步取 1（与运行期一致；伤害年系数不受该开关影响）。
            float qualityPreset = qualityEnabled ? ValueMultiplier(presetCapYear, stepPct, capPct) : 1f;
            float qualityTarget = qualityEnabled ? ValueMultiplier(targetCapYear, stepPct, capPct) : 1f;
            float rangePreset = qualityEnabled ? RangeMultiplier(presetCapYear, stepPct, capPct) : 1f;
            float rangeTarget = qualityEnabled ? RangeMultiplier(targetCapYear, stepPct, capPct) : 1f;

            float damageBase = 0f;
            float dotBase = 0f;
            var middle = new List<GrowthPreviewItem>();

            // B13 · 2026-12-23（尘端内反馈「主动技能没有效果预览」）：赋能/能量类主动技（trigger.kind=empower，
            // W01_A01a 剑气斩 等）的载荷经 v4→v3 适配后落在 def.Empower.AttackPayload、def.Payloads 为空 ⇒ 旧实现只扫
            // Payloads 会漏掉这些行的预览。这里把两条链合成一份 payload 列表再走同一套 kind 分支（口径与 payloads 一致）。
            // v4 库无 trigger.kind=toggle 的 active 技（Toggle.OffPayloads 在 v4 0 条），故不扫 Toggle。
            List<SkillDefPayloadV3> payloadList = def.Payloads != null
                ? new List<SkillDefPayloadV3>(def.Payloads)
                : new List<SkillDefPayloadV3>();
            if (def.Empower != null && def.Empower.AttackPayload != null) payloadList.Add(def.Empower.AttackPayload);

            if (payloadList != null)
            {
                for (int i = 0; i < payloadList.Count; i++)
                {
                    SkillDefPayloadV3 p = payloadList[i];
                    if (p == null) continue;
                    switch (p.Kind)
                    {
                        case SkillPayloadKind.Damage:
                        {
                            float scale = ParamFloat(p.Params, "scale", 1f);
                            damageBase += def.DmgScale * scale;
                            break;
                        }
                        // B14 · 2026-12-23：v4 的「近战赋能剑气」（delivery=projectile + trigger=empower + payloads=[damage]）
                        // 经 ForgeToV3Adapter.ReverseLaunch 还原成 **LaunchProjectile** 的 empower.attack_payload（不是 Damage
                        // 块）⇒ B13 的 switch 漏了这支，W01_A01a 剑气斩 / W01_A01b 剑气连 / W19_A01a / W19_A01b 仍是空预览。
                        // 口径与 damage 块同源：运行期弹体命中走子伤害计划（SkillLaunchPlanRules.TryBuildChildRow = 单 Damage
                        // 块，scale 缺省取 SkillLaunchPlanRules.DefaultDamageScale，弹体伤害 = DmgScale × scale）。
                        // 乘 shots：与积分层「伤害当量」对齐（SkillForgeIntegralRules.LaunchProjectileEquivalent =
                        // scale × 根倍率 × SkillLaunchProjectileRules.BudgetShotCount）——环形 direction=r 的 count 发
                        // 都按同一份伤害结算；非环形方向（含缺省 auto）shots 恒 1 ⇒ 内置 4 条剑气（direction 缺省）与不乘等价。
                        case SkillPayloadKind.LaunchProjectile:
                        {
                            float scale = ParamFloat(p.Params, "scale", SkillLaunchPlanRules.DefaultDamageScale);
                            int shots = SkillLaunchProjectileRules.BudgetShotCount(p.Params);
                            if (shots < 1) shots = 1;
                            damageBase += def.DmgScale * scale * shots;
                            break;
                        }
                        case SkillPayloadKind.Dot:
                        {
                            float scale = ParamFloat(p.Params, "scale", SkillPayloadScaleRules.DefaultDotTickScale);
                            dotBase += def.DmgScale * scale;
                            break;
                        }
                        case SkillPayloadKind.ApplyBuff:
                        {
                            string stat = ParamString(p.Params, "stat", "");
                            if (stat.Length > 0 && HasParam(p.Params, "value"))
                            {
                                float v = ParamFloat(p.Params, "value", 0f);
                                AddItem(middle, StatLabel(stat), KindForStat(stat, false), v * qualityPreset, v * qualityTarget);
                            }
                            string stat2 = ParamString(p.Params, "stat2", "");
                            if (stat2.Length > 0 && HasParam(p.Params, "value2"))
                            {
                                float v2 = ParamFloat(p.Params, "value2", 0f);
                                AddItem(middle, StatLabel(stat2), KindForStat(stat2, false), v2 * qualityPreset, v2 * qualityTarget);
                            }
                            float duration = ParamFloat(p.Params, "duration", 0f);
                            if (duration > 0f)
                                AddItem(middle, DurationLabel, GrowthPreviewValueKind.DurationSeconds, duration * qualityPreset, duration * qualityTarget);
                            float radius = ParamFloat(p.Params, "radius", 0f);
                            if (radius > 0f)
                                AddItem(middle, RadiusLabel, GrowthPreviewValueKind.Meter, radius * rangePreset, radius * rangeTarget);
                            break;
                        }
                        case SkillPayloadKind.ApplyDebuff:
                        {
                            string stat = ParamString(p.Params, "stat", "");
                            if (stat.Length == 0) break;
                            bool isDot = string.Equals(stat, "dot", StringComparison.OrdinalIgnoreCase);
                            if (HasParam(p.Params, "value"))
                            {
                                float v = ParamFloat(p.Params, "value", 0f);
                                if (isDot)
                                {
                                    // ScalesValue(ApplyDebuff, Dot) == false ⇒ 走伤害年份系数（不重复吃质量层）
                                    AddItem(middle, StatLabel(stat), GrowthPreviewValueKind.Multiplier, v * coeffPreset, v * coeffTarget);
                                }
                                else
                                {
                                    AddItem(middle, StatLabel(stat), KindForStat(stat, true), v * qualityPreset, v * qualityTarget);
                                }
                            }
                            float radius = ParamFloat(p.Params, "radius", 0f);
                            if (radius > 0f)
                                AddItem(middle, RadiusLabel, GrowthPreviewValueKind.Meter, radius * rangePreset, radius * rangeTarget);
                            break;
                        }
                        case SkillPayloadKind.HealResource:
                        {
                            if (HasParam(p.Params, "amount"))
                            {
                                float amount = ParamFloat(p.Params, "amount", 0f);
                                AddItem(middle, "治疗量", GrowthPreviewValueKind.Flat, amount * qualityPreset, amount * qualityTarget);
                            }
                            float radius = ParamFloat(p.Params, "radius", 0f);
                            if (radius > 0f)
                                AddItem(middle, RadiusLabel, GrowthPreviewValueKind.Meter, radius * rangePreset, radius * rangeTarget);
                            break;
                        }
                        // ---- B5 · m3：运行期 RescalePayloadForQuality 对「除 damage/dot/apply_debuff:dot 以外的」
                        //      Value 都乘质量层、对「任何 radius>0 的载荷」都乘范围层（SkillPrimitivePlan.cs:1098-1102）。
                        //      以下 4 个 kind 在 v4 库里实有这些字段（set_cooldown_or_flag:value 5 条；
                        //      ally_damage_share radius 3 / damage_redirect radius 2 / break_terrain radius 1），此前预览漏行。
                        case SkillPayloadKind.SetCooldownOrFlag:
                        {
                            if (HasParam(p.Params, "value"))
                            {
                                float v = ParamFloat(p.Params, "value", 0f);
                                AddItem(middle, PayloadValueLabel, GrowthPreviewValueKind.Flat, v * qualityPreset, v * qualityTarget);
                            }
                            float radius = ParamFloat(p.Params, "radius", 0f);
                            if (radius > 0f)
                                AddItem(middle, RadiusLabel, GrowthPreviewValueKind.Meter, radius * rangePreset, radius * rangeTarget);
                            break;
                        }
                        case SkillPayloadKind.AllyDamageShare:
                        case SkillPayloadKind.DamageRedirect:
                        case SkillPayloadKind.BreakTerrain:
                        case SkillPayloadKind.Cleanse:
                        {
                            // 这些 kind 的 Value/Value2 在 v4 库无实有条目；只补运行期会缩放且库里真实存在的 radius。
                            float radius = ParamFloat(p.Params, "radius", 0f);
                            if (radius > 0f)
                                AddItem(middle, RadiusLabel, GrowthPreviewValueKind.Meter, radius * rangePreset, radius * rangeTarget);
                            break;
                        }
                    }
                }
            }

            if (damageBase > 0f)
                AddItem(items, DamageLabel, GrowthPreviewValueKind.Multiplier, damageBase * coeffPreset, damageBase * coeffTarget);
            if (dotBase > 0f)
                AddItem(items, DotLabel, GrowthPreviewValueKind.Multiplier, dotBase * coeffPreset, dotBase * coeffTarget);
            items.AddRange(middle);

            if (def.PassiveEffects != null && def.PassiveEffects.Count > 0)
            {
                var keys = new List<string>();
                foreach (KeyValuePair<string, string> kv in def.PassiveEffects) keys.Add(kv.Key ?? "");
                keys.Sort(StringComparer.Ordinal);
                for (int i = 0; i < keys.Count; i++)
                {
                    string key = keys[i];
                    string raw;
                    if (!def.PassiveEffects.TryGetValue(key, out raw) || string.IsNullOrEmpty(raw)) continue;
                    float v;
                    if (!float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out v)) continue;
                    if (float.IsNaN(v) || float.IsInfinity(v)) continue;
                    GrowthPreviewValueKind kind = EndsWithPct(key) ? GrowthPreviewValueKind.Percent : GrowthPreviewValueKind.Flat;
                    AddItem(items, StatLabel(key), kind, v * qualityPreset, v * qualityTarget);
                }
            }

            // damage/dot 项若为 0（DmgScale 0 等）仍可能已加入 0 值行？上面只在 base > 0 时加，避免噪声。
            return items;
        }

        /// <summary>不随环年缩放的部分（冷却 / 魂力 / 体力 / 生命 / 冲刺距离；spec §6.5 表末行）。
        /// B24：取值与文案单源 = <see cref="GrowthDetailFieldRules"/>（与选技详情同一张规则表，禁第二份文案）。</summary>
        public static List<string> BuildUnscaledItems(SkillDefV3 def)
        {
            return GrowthDetailFieldRules.BuildCoreUnscaledItems(def);
        }

        // ============================================================================================
        // 6. 主面板警示 / 提示行（spec §6.3）
        // ============================================================================================

        /// <summary>
        /// 主面板槽位第三行（警示/提示）：
        ///   · 预设档 &gt; 本槽（高年→低年）：橙字「⚠ 高年技能放入低年槽：{项} {预设值} → {本槽值} ↓（预设第N档 → 本槽，降 {delta}）」，
        ///     数值对比段与 ↓/delta 用 Down（红）样式；
        ///   · 预设档 &lt; 本槽（低年→高年）：浅蓝「ⓘ 低年技能放入高年槽：… ↑（…，升 {delta}）」，数值对比段与 ↑/delta 用 Up（绿）；
        ///   · 同档：无警示行（返回空表）。
        /// </summary>
        public static IReadOnlyList<GrowthTextRun> BuildSlotAdviceRuns(
            string metricLabel, GrowthPreviewValueKind kind,
            float presetValue, float targetValue, int presetSlot, int targetSlot)
        {
            var empty = new GrowthTextRun[0];
            int pSlot = SkillForgeDesignYearRules.ClampSlot(presetSlot);
            int tSlot = SkillForgeDesignYearRules.ClampSlot(targetSlot);
            if (pSlot == tSlot) return empty;

            int digits = DigitsOf(kind);
            float p = RoundTo(presetValue, digits);
            float t = RoundTo(targetValue, digits);
            GrowthDirection dir = DirectionOf(p, t);
            float delta = Math.Abs(t - p);
            string presetText = FormatValue(kind, p);
            string targetText = FormatValue(kind, t);
            string deltaText = FormatDelta(kind, delta);

            bool highToLow = pSlot > tSlot;
            GrowthTextStyle baseStyle = highToLow ? GrowthTextStyle.WarnOrange : GrowthTextStyle.InfoBlue;
            GrowthTextStyle compareStyle = highToLow ? GrowthTextStyle.Down : GrowthTextStyle.Up;
            string prefix = highToLow ? "⚠ 高年技能放入低年槽：" : "ⓘ 低年技能放入高年槽：";
            string label = metricLabel ?? "";

            var runs = new List<GrowthTextRun>(6);
            runs.Add(new GrowthTextRun(prefix + label + " ", baseStyle));
            if (dir == GrowthDirection.Same)
            {
                runs.Add(new GrowthTextRun(presetText, baseStyle));
                runs.Add(new GrowthTextRun("（预设第" + pSlot.ToString(CultureInfo.InvariantCulture)
                    + "档 → 本槽，不变）", baseStyle));
                return runs;
            }
            string arrow = dir == GrowthDirection.Up ? "↑" : "↓";
            string verb = dir == GrowthDirection.Up ? "升 " : "降 ";
            runs.Add(new GrowthTextRun(presetText + " → " + targetText + " ", compareStyle));
            runs.Add(new GrowthTextRun(arrow, compareStyle));
            runs.Add(new GrowthTextRun("（预设第" + pSlot.ToString(CultureInfo.InvariantCulture) + "档 → 本槽，" + verb, baseStyle));
            runs.Add(new GrowthTextRun(deltaText, compareStyle));
            runs.Add(new GrowthTextRun("）", baseStyle));
            return runs;
        }

        /// <summary>主面板槽位第三行的便捷入口：从技能定义取第一条预览项（伤害优先）生成提示行；同档/无预览项 ⇒ 空表。</summary>
        public static IReadOnlyList<GrowthTextRun> BuildSlotAdviceRunsForSkill(
            SkillDefV3 def, int targetSlot, float presetCapYear, float targetCapYear,
            float stepPct = ArchetypeRules.DefaultYearStepPct, float capPct = ArchetypeRules.DefaultYearMaxPct,
            bool qualityEnabled = true)
        {
            if (def == null) return new GrowthTextRun[0];
            List<GrowthPreviewItem> items = BuildSkillPreview(def, presetCapYear, targetCapYear, stepPct, capPct, qualityEnabled);
            if (items.Count == 0) return new GrowthTextRun[0];
            GrowthPreviewItem first = items[0];
            return BuildSlotAdviceRuns(first.Label, first.Kind, first.PresetValue, first.TargetValue,
                SkillForgeDesignYearRules.ClampSlot(def.Slot), targetSlot);
        }

        // ============================================================================================
        // 7. 年份不匹配弹窗（spec §6.5）
        // ============================================================================================

        /// <summary>
        /// 年份不匹配弹窗字段单源：横幅 / 右上小字 / 表头 / 四列行（Rows + UnscaledItems）/
        /// 小注 / 低→高黄小字（<see cref="LowToHighHintZh"/>）/ 按钮文案。面板只画。
        /// </summary>
        public static GrowthMismatchDialog BuildMismatchDialog(
            SkillDefV3 def, int targetSlot, float presetCapYear, float targetCapYear,
            float stepPct = ArchetypeRules.DefaultYearStepPct, float capPct = ArchetypeRules.DefaultYearMaxPct,
            bool qualityEnabled = true)
        {
            int tSlot = SkillForgeDesignYearRules.ClampSlot(targetSlot);
            int pSlot = SkillForgeDesignYearRules.ClampSlot(def != null ? def.Slot : 0);
            int presetYearInt = (int)Math.Floor(presetCapYear);
            int targetYearInt = (int)Math.Floor(targetCapYear);
            string skillName = def != null ? (def.Name ?? "") : "";

            var dialog = new GrowthMismatchDialog
            {
                SkillName = skillName,
                PresetSlot = pSlot,
                TargetSlot = tSlot,
                PresetCapYear = presetCapYear,
                TargetCapYear = targetCapYear,
                IsLowToHigh = pSlot < tSlot,
                IsHighToLow = pSlot > tSlot,
                BannerText = MismatchBannerPrefixZh + FormatYear(presetYearInt)
                    + "（第 " + pSlot.ToString(CultureInfo.InvariantCulture) + " 档）的技能「" + skillName + "」放入 第"
                    + tSlot.ToString(CultureInfo.InvariantCulture) + "魂技（上限 " + FormatYear(targetYearInt) + "）",
                HeaderPresetText = "预设第 " + pSlot.ToString(CultureInfo.InvariantCulture) + " 档（" + FormatYear(presetYearInt) + "）",
                HeaderTargetText = "放入本槽（" + FormatYear(targetYearInt) + "）",
                OnlyHintNoteZh = OnlyHintNoteZh,
                CancelLabelZh = CancelLabelZh,
                ConfirmLabelZh = ConfirmLabelZh,
                LowToHighHint = pSlot < tSlot ? LowToHighHintZh : ""
            };

            int rawTarget = SkillForgeIntegralRules.SlotCap(tSlot);
            dialog.RightNoteText = "预演按本槽上限年 " + FormatYear(targetYearInt) + "（含体质加成 "
                + FormatBonus(targetYearInt - rawTarget) + "）";

            dialog.Rows = BuildSkillPreview(def, presetCapYear, targetCapYear, stepPct, capPct, qualityEnabled);
            dialog.UnscaledItems = BuildUnscaledItems(def);
            // B5 · m2：总开关关掉时小注如实说明「实放不缩放」（不再印 ×1.286/×1.6 这类不生效的倍率）
            dialog.FootnoteText = qualityEnabled
                ? "小注：增益数值 / 持续时长按「年份质量层」缩放（每 10 倍年份 +"
                    + FormatFixed(stepPct, 1) + "%，封顶 +" + FormatFixed(capPct, 1) + "%；预设档 ×"
                    + FormatQuality(ValueMultiplier(presetCapYear, stepPct, capPct)) + "、本槽 ×"
                    + FormatQuality(ValueMultiplier(targetCapYear, stepPct, capPct))
                    + "）；冷却 / 魂力 / 距离不随年份变。"
                : "小注：服主已关闭「年份质量」开关 —— 效果数值 / 时长 / 半径实放不缩放（下表只反映伤害环年系数）；冷却 / 魂力 / 距离不随年份变。";
            return dialog;
        }

        // ============================================================================================
        // 内部：格式 / 分类
        // ============================================================================================

        private static void AddItem(List<GrowthPreviewItem> list, string label, GrowthPreviewValueKind kind, float presetRaw, float targetRaw)
        {
            int digits = DigitsOf(kind);
            float p = RoundTo(presetRaw, digits);
            float t = RoundTo(targetRaw, digits);
            float delta = Math.Abs(t - p);
            list.Add(new GrowthPreviewItem
            {
                Label = label ?? "",
                Kind = kind,
                PresetValue = p,
                TargetValue = t,
                Direction = DirectionOf(p, t),
                Delta = delta,
                PresetText = FormatValue(kind, p),
                TargetText = FormatValue(kind, t),
                DeltaText = FormatDelta(kind, delta)
            });
        }

        private static int DigitsOf(GrowthPreviewValueKind kind)
        {
            return kind == GrowthPreviewValueKind.Multiplier ? 2 : 1;
        }

        private static float RoundTo(float value, int digits)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) return 0f;
            return (float)Math.Round((double)value, digits, MidpointRounding.AwayFromZero);
        }

        /// <summary>定小数位格式化（digits ≤1 ⇒ `0.#`，否则 `0.##`）——B24 起 GrowthDetailFieldRules 共用（公开单源）。</summary>
        public static string FormatFixed(float value, int digits)
        {
            double v = Math.Round((double)value, digits, MidpointRounding.AwayFromZero);
            if (digits <= 1) return v.ToString("0.#", CultureInfo.InvariantCulture);
            return v.ToString("0.##", CultureInfo.InvariantCulture);
        }

        /// <summary>按量纲格式化数值（含符号 / 单位）。</summary>
        public static string FormatValue(GrowthPreviewValueKind kind, float value)
        {
            switch (kind)
            {
                case GrowthPreviewValueKind.Multiplier:
                    return FormatFixed(value, 2);
                case GrowthPreviewValueKind.Percent:
                    return (value > 0f ? "+" : "") + FormatFixed(value, 1) + "%";
                case GrowthPreviewValueKind.DurationSeconds:
                    return FormatFixed(value, 1) + " 秒";
                case GrowthPreviewValueKind.Meter:
                    return FormatFixed(value, 1) + " 米";
                default:
                    return FormatFixed(value, 1);
            }
        }

        /// <summary>按量纲格式化差值绝对值（不含方向词）。</summary>
        public static string FormatDelta(GrowthPreviewValueKind kind, float delta)
        {
            switch (kind)
            {
                case GrowthPreviewValueKind.Multiplier:
                    return FormatFixed(delta, 2);
                case GrowthPreviewValueKind.Percent:
                    return FormatFixed(delta, 1) + " 点";
                case GrowthPreviewValueKind.DurationSeconds:
                    return FormatFixed(delta, 1) + " 秒";
                case GrowthPreviewValueKind.Meter:
                    return FormatFixed(delta, 1) + " 米";
                default:
                    return FormatFixed(delta, 1);
            }
        }

        private static string StatLabel(string stat)
        {
            if (string.IsNullOrEmpty(stat)) return "";
            string label = SkillForgeFieldLabels.Stat(stat);
            return string.IsNullOrEmpty(label) ? stat : label;
        }

        private static bool EndsWithPct(string key)
        {
            return key != null && key.EndsWith("_pct", StringComparison.OrdinalIgnoreCase);
        }

        private static GrowthPreviewValueKind KindForStat(string stat, bool debuff)
        {
            if (string.Equals(stat, "stun", StringComparison.OrdinalIgnoreCase)
                || string.Equals(stat, "taunt", StringComparison.OrdinalIgnoreCase))
                return GrowthPreviewValueKind.DurationSeconds;
            if (debuff
                && (string.Equals(stat, "slow", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(stat, "attack_slow", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(stat, "vuln", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(stat, "root", StringComparison.OrdinalIgnoreCase)))
                return GrowthPreviewValueKind.Percent;
            return EndsWithPct(stat) ? GrowthPreviewValueKind.Percent : GrowthPreviewValueKind.Flat;
        }

        private static bool HasParam(Dictionary<string, string> p, string key)
        {
            if (p == null) return false;
            string raw;
            return p.TryGetValue(key, out raw) && !string.IsNullOrEmpty(raw);
        }

        private static string ParamString(Dictionary<string, string> p, string key, string fallback)
        {
            if (p == null) return fallback;
            string raw;
            if (!p.TryGetValue(key, out raw) || raw == null) return fallback;
            return raw.Trim();
        }

        private static float ParamFloat(Dictionary<string, string> p, string key, float fallback)
        {
            if (p == null) return fallback;
            string raw;
            if (!p.TryGetValue(key, out raw) || string.IsNullOrEmpty(raw)) return fallback;
            float v;
            if (!float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out v)) return fallback;
            if (float.IsNaN(v) || float.IsInfinity(v)) return fallback;
            return v;
        }

        // ============================================================================================
        // B16（2026-12-23）：详情「本槽生效数值」行（悬浮框 + 底部固定详情栏共用的唯一拼装点）
        //   · 口径（尘拍板）：不改 display_desc / SkillForgeDescription / 行内预览口径；
        //     在「完整描述」之后追加一行「本槽生效数值（上限 <本槽上限年> 年）：<标签> <TargetText>、…」。
        //   · 数值必须直接取 BuildSkillPreview(...).TargetText（与选技行预览箭头右侧数字同源同格式、逐字一致）；
        //     本文件不写第二份缩放公式。多项用「、」连接；items 为空（无缩放项 / def 为空）返回空串（调用方不写该行）。
        // ============================================================================================
        public const string SlotEffectivePrefixZh = "本槽生效数值（上限 ";
        public const string SlotEffectiveItemsSeparatorZh = "、";

        // B24（2026-12-26）：B16 的 BuildSlotEffectiveLine 已删（B20 起无调用点；段① 现由 BuildSlotDetailText 独担）。

        // ============================================================================================
        // B20（2026-12-23 尘改口径）：选技详情（悬浮框 + 底部固定详情栏）= **类型徽章（标题里）+ 数值明细**；
        //   **不再显示 display_desc 长文**（手写/自动同样不放；B19 的手写小字标注随之下线）。
        //   · 段 ①：「本槽生效数值（上限 <本槽上限年> 年）：」+ <see cref="BuildSkillPreview"/> 的**全部 items 逐项**（不截断，
        //     不写「…等 N 项」）；每项 = Label + 空格 + TargetText；方向非 Same 时追加「 ↑」/「 ↓」（预设档 → 本槽）；
        //   · 段 ②：不随年份缩放的关键项（无箭头）= <see cref="BuildUnscaledItems"/>（冷却/魂力/体力/生命/冲刺距离）
        //     + 运行期不缩的效果块事实 <see cref="BuildDetailUnscaledItems"/> 里的持续时长（apply_debuff / dot）。
        //   数值全部取既有单源，本文件不写第二份缩放公式。
        // ============================================================================================

        // B24（2026-12-26 尘拍板）：段② 的逐键显示规则/文案单源 = GrowthDetailFieldRules（覆盖 ForgeFieldMetaTable
        //   全部 131 键 + 表外主旋钮 dmg_scale：显示 or 不显示+原因，有值才出）；本文件不再写 if 分支或文案常量。

        /// <summary>
        /// B20：选技详情「不缩放项」单一拼装点（段②，无方向箭头）。
        /// B24：改按 <see cref="GrowthDetailFieldRules.BuildItems"/> 的「工坊参数全集逐键规则表」产出
        /// （本方法仅保留既有 API 名的转调口；顺序/文案/取值全在规则表）。
        /// </summary>
        public static List<string> BuildDetailUnscaledItems(SkillDefV3 def)
        {
            return GrowthDetailFieldRules.BuildItems(def);
        }

        /// <summary>
        /// B20：选技详情正文（悬浮框 + 底部固定详情栏共用）。段① = 「本槽生效数值（上限 X 年）：」+ 全部预览项逐项（带方向箭头，不截断）；
        /// 段② = 不缩放项（无箭头）。两段以换行连接；def 空或无任何项 ⇒ ""。
        /// </summary>
        public static string BuildSlotDetailText(
            SkillDefV3 def,
            float presetCapYear,
            float targetCapYear,
            float stepPct = ArchetypeRules.DefaultYearStepPct,
            float capPct = ArchetypeRules.DefaultYearMaxPct,
            bool qualityEnabled = true)
        {
            if (def == null) return "";
            var sb = new System.Text.StringBuilder();
            List<GrowthPreviewItem> items = BuildSkillPreview(def, presetCapYear, targetCapYear, stepPct, capPct, qualityEnabled);
            if (items != null && items.Count > 0)
            {
                int targetYearInt = (int)Math.Floor(targetCapYear);
                sb.Append(SlotEffectivePrefixZh).Append(FormatYear(targetYearInt)).Append("）：");
                for (int i = 0; i < items.Count; i++)
                {
                    if (i > 0) sb.Append(SlotEffectiveItemsSeparatorZh);
                    GrowthPreviewItem it = items[i];
                    sb.Append(it.Label).Append(' ').Append(it.TargetText);
                    if (it.Direction == GrowthDirection.Up) sb.Append(" ↑");
                    else if (it.Direction == GrowthDirection.Down) sb.Append(" ↓");
                }
            }
            List<string> unscaled = BuildDetailUnscaledItems(def);
            if (unscaled != null && unscaled.Count > 0)
            {
                if (sb.Length > 0) sb.Append('\n');
                for (int i = 0; i < unscaled.Count; i++)
                {
                    if (i > 0) sb.Append(SlotEffectiveItemsSeparatorZh);
                    sb.Append(unscaled[i]);
                }
            }
            return sb.ToString();
        }
    }
}
