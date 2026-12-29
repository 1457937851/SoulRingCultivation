using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    /// <summary>
    /// 被动「触发几率」（<c>chance</c>，0~1 浮点串）的**五档下拉单源**（2026-12-23 尘拍板）：
    /// <c>100% / 75% / 50% / 25% / 10%</c>，wire 仍是浮点串 <c>1 / 0.75 / 0.5 / 0.25 / 0.1</c>（数据格式不变）。
    ///
    /// <para>**老数据非档位值（如 0.3）的口径**：尘拍板「取最近档」。显示时按最近档位显示（不擅改存档值）；
    /// 只有用户在下拉里选档位时才写回精确档位值。最近档并列规则见 <see cref="NearestIndex"/>。</para>
    ///
    /// <para>**为什么单立此表**：控件选项（<c>SkillDefFieldMetaTable</c> 的 <c>chance</c> 行 RangeSpec.Allowed）、
    /// 中文显示（<c>SkillForgeFieldLabels.EnumValue("chance", …)</c>）、面板选中高亮（<c>OpenSelectDropdown</c>）
    /// 三处必须同一份档位表；禁各处另写一份字面量。</para>
    /// </summary>
    public static class PassiveChanceTiers
    {
        /// <summary>档位 wire（声明序 = 下拉序，由高到低）。写进数据的仍是这条 0~1 浮点串。</summary>
        public static readonly IReadOnlyList<string> Wires = new[] { "1", "0.75", "0.5", "0.25", "0.1" };

        /// <summary>档位数值（与 <see cref="Wires"/> 逐位同序，禁另写一份）。</summary>
        public static readonly float[] Values = { 1f, 0.75f, 0.5f, 0.25f, 0.1f };

        /// <summary>档位中文显示（与 <see cref="Wires"/> 逐位同序）。</summary>
        public static readonly IReadOnlyList<string> Labels = new[] { "100%", "75%", "50%", "25%", "10%" };

        /// <summary>五档显示串（<c>100%/75%/50%/25%/10%</c>）：提示文案拼接用，禁在别处再手写一遍档位。</summary>
        public static readonly string LabelsText = string.Join("/", Labels);

        /// <summary>档位数（五档）。</summary>
        public const int TierCount = 5;

        /// <summary>
        /// 最近档下标。**并列规则**：等距时取**较高档**（例：0.625 距 50% 与 75% 等距 ⇒ 取 75%）。
        /// 入参先按 <see cref="PassiveRowShape.ChancePct"/> 同一 sanitize 收敛（0..1；NaN/Inf/≤0 → 0），
        /// 因此 0 / 负数 / NaN 都落到最低档（10%），≥1 落到最高档（100%）。
        /// </summary>
        public static int NearestIndex(float raw01)
        {
            float v = PassiveRowShape.ChancePct(raw01) * 0.01f;
            int best = 0;
            float bestDist = float.MaxValue;
            for (int i = 0; i < Values.Length; i++)
            {
                float d = Math.Abs(v - Values[i]);
                if (d < bestDist)   // 严格小于 ⇒ 并列保留先出现的（声明序由高到低 = 较高档）
                {
                    bestDist = d;
                    best = i;
                }
            }
            return best;
        }

        /// <summary>数值 → 最近档 wire（浮点串）。</summary>
        public static string NearestWire(float raw01)
        {
            return Wires[NearestIndex(raw01)];
        }

        /// <summary>
        /// 文本值（老数据/手填，如 <c>"0.3"</c>）→ 最近档 wire。解析不了（空串/非数字/NaN/Inf）⇒ 回「1」（100%，缺省值）。
        /// </summary>
        public static string NearestWireOfText(string rawText)
        {
            float v;
            if (!SkillParamSyntax.TryParseNumber(rawText, out v)) return Wires[0];
            return NearestWire(v);
        }

        /// <summary>文本值 → 显示标签（最近档五档之一，如 <c>"0.3"</c> → <c>"25%"</c>）。</summary>
        public static string LabelOfText(string rawText)
        {
            float v;
            if (!SkillParamSyntax.TryParseNumber(rawText, out v)) return Labels[0];
            return Labels[NearestIndex(v)];
        }

        /// <summary>是否恰为五档之一（数值等值，容差 1e-6；空/非数字 ⇒ false）。</summary>
        public static bool IsExactTier(string rawText)
        {
            float v;
            if (!SkillParamSyntax.TryParseNumber(rawText, out v)) return false;
            for (int i = 0; i < Values.Length; i++)
            {
                if (Math.Abs(v - Values[i]) < 1e-6f) return true;
            }
            return false;
        }
    }
}
