using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    /// <summary>
    /// 伤害元素转换的**目标元素闭集**（P0-3）。值即账本里的编码（`damage_convert_type` 的 Value），
    /// 0 = 未指定（不转换）——与 <see cref="ElementConvertRules.TryParse"/> 的词表一一对应。
    ///
    /// <para><b>为什么只有四种</b>：转换的语义是「把武器伤害改披成某个元素」，能吃抗性/易伤/元素异常的是
    /// 火/冰/雷/毒四元素（与 <see cref="SkillDamageTypeVocabulary"/> 的四个元素词同源）；物理四类与
    /// spirit 是「原类型」侧，不是转换目标。</para>
    /// </summary>
    public enum ElementConvertElement
    {
        /// <summary>未指定/非法：**不转换**（宁可不转，也不猜一个元素）。</summary>
        None = 0,
        Fire = 1,
        Frost = 2,
        Lightning = 3,
        Poison = 4
    }

    /// <summary>
    /// 攻击侧 11 分量载体：字段与 Valheim `HitData.HitDataDamage` 的 11 个伤害字段**一一对应**
    /// （`m_damage` = <see cref="Generic"/>）。宿主只做两件事——进补丁时从 `HitData` 抄进来、算完抄回去；
    /// 一切判定与算术都在 Core 里，便于脱机真值表测试（宿主侧无法单测）。
    ///
    /// <para><b>为什么不复用 <see cref="IncomingDamagePacket"/></b>：那是**受击侧**防御管道的入参，
    /// 语义是「敌人打我的这一份伤害」；攻防两侧一旦共用一个类型，后续谁都想在上面加自己的一键，
    /// 迟早出现「受击侧的字段被攻击侧误读」。11 个 float 的复制成本远低于这个风险。</para>
    /// </summary>
    public struct AttackDamageComponents
    {
        public float Generic;
        public float Blunt;
        public float Slash;
        public float Pierce;
        public float Chop;
        public float Pickaxe;
        public float Fire;
        public float Frost;
        public float Lightning;
        public float Poison;
        public float Spirit;

        /// <summary>11 分量原始求和（与 `HitData.GetTotalDamage()` 同口径：逐字段直加，不钳负）。</summary>
        public float Total
        {
            get
            {
                return Generic + Blunt + Slash + Pierce + Chop + Pickaxe
                     + Fire + Frost + Lightning + Poison + Spirit;
            }
        }

        /// <summary>取指定元素分量（<see cref="ElementConvertElement.None"/> ⇒ 0）。</summary>
        public float TargetOf(ElementConvertElement element)
        {
            switch (element)
            {
                case ElementConvertElement.Fire: return Fire;
                case ElementConvertElement.Frost: return Frost;
                case ElementConvertElement.Lightning: return Lightning;
                case ElementConvertElement.Poison: return Poison;
                default: return 0f;
            }
        }

        /// <summary>「原类型」合计 = 全部分量 − 目标元素分量（目标元素自己不算「原类型」，否则会自我转换）。</summary>
        public float NonTargetTotal(ElementConvertElement element)
        {
            return Total - TargetOf(element);
        }

        /// <summary>非目标元素分量统一乘 <paramref name="factor"/>（保相对分布；目标元素分量不动）。</summary>
        public void ScaleNonTarget(ElementConvertElement element, float factor)
        {
            if (element == ElementConvertElement.None) return;
            if (element != ElementConvertElement.Fire) Fire *= factor;
            if (element != ElementConvertElement.Frost) Frost *= factor;
            if (element != ElementConvertElement.Lightning) Lightning *= factor;
            if (element != ElementConvertElement.Poison) Poison *= factor;

            Generic *= factor;
            Blunt *= factor;
            Slash *= factor;
            Pierce *= factor;
            Chop *= factor;
            Pickaxe *= factor;
            Spirit *= factor;
        }

        /// <summary>给目标元素分量加值（<see cref="ElementConvertElement.None"/> ⇒ 不做事）。</summary>
        public void AddTarget(ElementConvertElement element, float amount)
        {
            switch (element)
            {
                case ElementConvertElement.Fire: Fire += amount; return;
                case ElementConvertElement.Frost: Frost += amount; return;
                case ElementConvertElement.Lightning: Lightning += amount; return;
                case ElementConvertElement.Poison: Poison += amount; return;
                default: return;
            }
        }
    }

    /// <summary>
    /// 伤害元素转换（P0-3，2026-12-08 尘拍板全做）的**唯一算术单源**。
    ///
    /// <para><b>语义（与「附加等值伤害」严格区分）</b>：把「原类型总伤」的一部分**搬**到目标元素上，
    /// 总伤不变（净增恒 0）。附伤是「凭空加一份元素伤害」，总伤变大；两者在数值上不可互替：
    /// 前者会让目标按元素抗性吃满、按物理抗性少吃亏；后者只是让总量更高。</para>
    ///
    /// <para><b>公式（逐分量守恒）</b>：设 p = 钳在 [0,100] 的百分比，目标元素为 e，
    /// <c>pool = Σ分量 − 分量[e]</c>（「原类型」合计，e 自己不算，否则 e 会自我转换）：
    /// ① 全部**非 e 分量** × (1 − p/100)；
    /// ② 分量[e] += pool × p/100（搬过来的那份）；
    /// ③ 于是 Σ' = pool×(1−p) + 分量[e] + pool×p = Σ ⇒ **净增恒 0**（浮点误差级）。</para>
    ///
    /// <para><b>为什么要保分布</b>：非 e 分量统一按同一 scale 缩，等价于「从每种原类型里按占比抽取」；
    /// 按分量依次扣（先扣物理再扣别的）会偏袒某一种武器（例如纯钝击武器转换量恒比混伤武器高），
    /// 与既有固定减伤的「保分布」裁决（<see cref="CombatPipeline.ComputeFlatMitigationScale"/>）同一口径。</para>
    ///
    /// <para><b>钳制与脏值</b>：pct 为 NaN/±Inf ⇒ 0（不转换）；&lt;0 ⇒ 0；&gt;100 ⇒ 100；
    /// <c>pool ≤ 0</c>（武器本来就只有目标元素、或数值全非正）⇒ 不转换，且不改写任何分量。
    /// 元素编码非法（None / 越界 / 非整数）⇒ 不转换。</para>
    /// </summary>
    public static class ElementConvertRules
    {
        /// <summary>数据批的初值百分比（20 条元素技统一 35%，待尘定档；代码侧只做兜底常量，不参与判定）。</summary>
        public const float DefaultPct = 35f;

        public const float MinPct = 0f;
        public const float MaxPct = 100f;

        /// <summary>
        /// 目标元素词表（线名，4 项）。**顺序即编码**：`fire`=1 / `frost`=2 / `lightning`=3 / `poison`=4
        /// （<see cref="ElementConvertElement"/> 的枚举值 = 下标 + 1，`None` = 0 不在此表）。
        /// 与 <see cref="SkillDamageTypeVocabulary.Names"/> 的四个元素词逐字相同——不为转换另造一套拼写。
        /// </summary>
        public static readonly IReadOnlyList<string> ElementNames = new[]
        {
            "fire", "frost", "lightning", "poison"
        };

        /// <summary>词表 → 枚举（大小写不敏感；表外/空串 ⇒ false 且 <paramref name="element"/> = None）。</summary>
        public static bool TryParse(string raw, out ElementConvertElement element)
        {
            element = ElementConvertElement.None;
            if (string.IsNullOrEmpty(raw)) return false;
            string wire = raw.Trim();
            for (int i = 0; i < ElementNames.Count; i++)
            {
                if (string.Equals(ElementNames[i], wire, StringComparison.OrdinalIgnoreCase))
                {
                    element = (ElementConvertElement)(i + 1);
                    return true;
                }
            }
            return false;
        }

        /// <summary>枚举 → 线名；<see cref="ElementConvertElement.None"/> / 越界 ⇒ 空串（调用方自行决定怎么处理）。</summary>
        public static string ToWire(ElementConvertElement element)
        {
            int i = (int)element - 1;
            return i >= 0 && i < ElementNames.Count ? ElementNames[i] : "";
        }

        /// <summary>枚举 → 账本编码（0 = None/越界）。唯一编码出处，禁在数据/宿主里另写字面量。</summary>
        public static int ToCode(ElementConvertElement element)
        {
            int code = (int)element;
            return code >= 0 && code <= ElementNames.Count ? code : 0;
        }

        /// <summary>
        /// 账本编码 → 枚举：**只接受 1..4 的整数**（容差 1e-3）。
        /// 越界、0、负数、非整数（如 2.5）一律 None ⇒ 不转换（「类型越界就不转」是安全侧，不猜）。
        /// </summary>
        public static ElementConvertElement FromCode(float code)
        {
            if (float.IsNaN(code) || float.IsInfinity(code)) return ElementConvertElement.None;
            for (int i = 1; i <= ElementNames.Count; i++)
            {
                if (Math.Abs(code - i) <= 1e-3f) return (ElementConvertElement)i;
            }
            return ElementConvertElement.None;
        }

        /// <summary>百分比钳制：非有限 ⇒ 0；&lt;0 ⇒ 0；&gt;100 ⇒ 100（其余原样）。</summary>
        public static float ClampPct(float pct)
        {
            if (float.IsNaN(pct) || float.IsInfinity(pct)) return MinPct;
            if (pct <= MinPct) return MinPct;
            if (pct >= MaxPct) return MaxPct;
            return pct;
        }

        /// <summary>
        /// 要不要在本发上做转换（**唯一判定口**，宿主只转调，禁内联条件）：
        /// ① <paramref name="isSkillDamage"/> ⇒ **不转**（技能自身伤害的分布由技能组成决定，转换只服务武器平砍；
        ///   技能伤害从 <see cref="SkillHitScope"/> 进来的那一路必须原样保留）；
        /// ② pct 钳后 ≤ 0 ⇒ 不转；③ 元素非法 ⇒ 不转。
        /// </summary>
        public static bool ShouldConvert(bool isSkillDamage, float pct, ElementConvertElement element)
        {
            if (isSkillDamage) return false;
            if (element == ElementConvertElement.None) return false;
            return ClampPct(pct) > MinPct;
        }

        /// <summary>
        /// 转换后非目标分量的缩放因子 = 1 − p/100（p 先按 <see cref="ClampPct"/> 钳）。
        /// 与 <see cref="MovedAmount(AttackDamageComponents, ElementConvertElement, float)"/> 同一 pct 口径。
        /// </summary>
        public static float RemainScale(float pct)
        {
            return 1f - ClampPct(pct) / 100f;
        }

        /// <summary>
        /// 本次转换**搬走的伤害量** = 「原类型」合计 × pct%（p 钳制；pool ≤ 0 ⇒ 0）。
        /// 该值同时也是目标元素分量的增量——两个数必须相等，这是「0 净增」的另一面。
        /// </summary>
        public static float MovedAmount(AttackDamageComponents damage, ElementConvertElement element, float pct)
        {
            if (element == ElementConvertElement.None) return 0f;
            float pool = damage.NonTargetTotal(element);
            if (!(pool > 0f)) return 0f;
            return pool * ClampPct(pct) / 100f;
        }

        /// <summary>
        /// **转换本体**：就地把 <paramref name="damage"/> 的原类型分量搬一部分到目标元素上，返回搬走量。
        /// 净增恒 0（<c>Σ前 == Σ后</c>，浮点误差级）；调用方负责「技能伤害不转」的门（见
        /// <see cref="ShouldConvert"/>）——本函数不认识伤害来源，只做算术。
        /// </summary>
        public static float Convert(ref AttackDamageComponents damage, float pct, ElementConvertElement element)
        {
            if (!ShouldConvert(false, pct, element)) return 0f;
            float moved = MovedAmount(damage, element, pct);
            if (!(moved > 0f)) return 0f;

            damage.ScaleNonTarget(element, RemainScale(pct));
            damage.AddTarget(element, moved);
            return moved;
        }
    }
}
