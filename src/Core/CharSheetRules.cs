using System;
using System.Globalization;
using System.Text;

namespace DouluoDalu
{
    // 8 系抗性（4 物理 + 4 元素）汇总。把 UnityEngine 挡在核心层之外，便于离线单测。
    public struct ResistTotals
    {
        public float Blunt;
        public float Slash;
        public float Pierce;
        public float Chop;
        public float Fire;
        public float Frost;
        public float Lightning;
        public float Poison;

        public bool Any
        {
            get
            {
                return Blunt > 0f || Slash > 0f || Pierce > 0f || Chop > 0f
                    || Fire > 0f || Frost > 0f || Lightning > 0f || Poison > 0f;
            }
        }
    }

    // 魂环词缀汇总（生命/伤害/体质 + 8 系抗性）
    public struct AffixTotals
    {
        public float HpPct;
        public float DmgPct;
        public float PhysiqueBonus;   // 0~1 的比例值（显示时 ×100）
        public ResistTotals Res;

        public bool Any
        {
            get { return HpPct > 0f || DmgPct > 0f || PhysiqueBonus > 0.001f || Res.Any; }
        }
    }

    // 被动魂技汇总（生命/伤害/全抗/魂力 + 8 系抗性）
    public struct PassiveTotals
    {
        public float HpPct;
        public float DmgPct;
        public float ResAll;
        public float Spirit;
        public ResistTotals Res;

        public bool Any
        {
            get { return HpPct > 0f || DmgPct > 0f || ResAll > 0f || Spirit > 0f || Res.Any; }
        }
    }

    // 武魂真身提示状态：门禁只有一条——魂师等级 >= 70（与 SkillSystem.TrueBody 完全一致）
    public enum TrueBodyHint
    {
        Locked = 0,
        Active,
        Cooldown,
        Ready,
    }

    // 背包/制作界面「魂师·属性」面板的纯显示规则（Bug #12）
    // 纯 netstandard2.1：不引用 UnityEngine / BepInEx / Harmony / Jotunn，供离线 xUnit 锁定行为。
    // 核心不变量：
    //   1) 真身是否解锁只看等级 70（旧版误用「已吸收魂环数 >= 7」，7 环但未到 70 级时会误报）；
    //   2) 词缀行与被动行都必须完整展示 8 系抗性（4 物理 + 4 元素）；
    //   3) 文本分隔符统一为「·」；旧版用了乱码占位字，面板里会渲染成错字。
    public static class CharSheetRules
    {
        // 武魂真身等级门禁：唯一真源，禁止在 UI 层另写环数判断
        public const int TrueBodyLevel = 70;

        // 词内分隔符（元素名与效果、8 系抗性之间）
        public const string Sep = "·";
        public const string SepSpaced = " · ";
        // 同一行内不同属性块之间的间隔
        public const string Gap = "  ";

        private const string IntFormat = "0";
        private const string OneDecimalFormat = "0.0";

        public static bool IsTrueBodyUnlocked(int level)
        {
            return level >= TrueBodyLevel;
        }

        public static TrueBodyHint HintFor(int level, bool active, bool coolingDown)
        {
            if (!IsTrueBodyUnlocked(level)) return TrueBodyHint.Locked;
            if (active) return TrueBodyHint.Active;
            if (coolingDown) return TrueBodyHint.Cooldown;
            return TrueBodyHint.Ready;
        }

        public static string HintKey(TrueBodyHint hint)
        {
            switch (hint)
            {
                case TrueBodyHint.Active: return "hud_truebody_on";
                case TrueBodyHint.Cooldown: return "hud_truebody_cd";
                case TrueBodyHint.Ready: return "hud_truebody_ok";
            }
            return "hud_truebody_wait";
        }

        // 面板底部真身提示（未解锁 / 持续 Xs / 冷却 Xs / 就绪）
        public static string HintText(int level, bool active, bool coolingDown, float remainSeconds, float cooldownSeconds)
        {
            var hint = HintFor(level, active, coolingDown);
            if (hint == TrueBodyHint.Active) return L.F("hud_truebody_on", Num(Math.Max(0f, remainSeconds), IntFormat));
            if (hint == TrueBodyHint.Cooldown) return L.F("hud_truebody_cd", Num(Math.Max(0f, cooldownSeconds), IntFormat));
            return L.T(HintKey(hint));
        }

        // 「烈焰·穿透」：元素名与效果文本之间统一用「·」连接
        public static string ElementEffect(string elementName, string effect)
        {
            string head = elementName ?? "";
            string body = effect ?? "";
            if (head.Length == 0) return body;
            if (body.Length == 0) return head;
            return head + Sep + body;
        }

        // 8 系抗性一簇：物理 4 系在前、元素 4 系在后，与被动行顺序完全一致
        public static string ResistCluster(ResistTotals r)
        {
            var sb = new StringBuilder();
            AppendRes(sb, L.T("res_blunt"), r.Blunt);
            AppendRes(sb, L.T("res_slash"), r.Slash);
            AppendRes(sb, L.T("res_pierce"), r.Pierce);
            AppendRes(sb, L.T("res_chop"), r.Chop);
            AppendRes(sb, L.T("elem_fire") + L.T("res_suffix"), r.Fire);
            AppendRes(sb, L.T("elem_frost") + L.T("res_suffix"), r.Frost);
            AppendRes(sb, L.T("elem_lightning") + L.T("res_suffix"), r.Lightning);
            AppendRes(sb, L.T("elem_poison") + L.T("res_suffix"), r.Poison);
            return sb.ToString();
        }

        // ---------- 8 系抗性对照表（工单 04）：全部 8 行必列（0% 不跳过），当前总值% / 上限% ----------

        /// <summary>对照表单行：本地化标签 + 当前总值/上限的原始值与格式化文本。</summary>
        public struct ResistTableRow
        {
            public string Label;
            public float CurrentPct;
            public float CapPct;
            public string CurrentText;
            public string CapText;
            public string LineText;
        }

        // 固定顺序：钝/斩/刺/砍、火/冰/雷/毒；上限按调用方传入的 capPct（由 ArchetypeRules.ResistCapPct 计算）
        public static ResistTableRow[] ResistTable(ResistTotals current, float capPct)
        {
            float cap = Math.Max(0f, capPct);
            var rows = new ResistTableRow[8];
            FillResistRow(out rows[0], L.T("res_blunt"), current.Blunt, cap);
            FillResistRow(out rows[1], L.T("res_slash"), current.Slash, cap);
            FillResistRow(out rows[2], L.T("res_pierce"), current.Pierce, cap);
            FillResistRow(out rows[3], L.T("res_chop"), current.Chop, cap);
            FillResistRow(out rows[4], L.T("elem_fire") + L.T("res_suffix"), current.Fire, cap);
            FillResistRow(out rows[5], L.T("elem_frost") + L.T("res_suffix"), current.Frost, cap);
            FillResistRow(out rows[6], L.T("elem_lightning") + L.T("res_suffix"), current.Lightning, cap);
            FillResistRow(out rows[7], L.T("elem_poison") + L.T("res_suffix"), current.Poison, cap);
            return rows;
        }

        // 8 行对照表单文本（行间换行），供单 Text 渲染与测试断言
        public static string ResistTableText(ResistTotals current, float capPct)
        {
            var rows = ResistTable(current, capPct);
            var sb = new StringBuilder();
            for (int i = 0; i < rows.Length; i++)
            {
                if (i > 0) sb.Append('\n');
                sb.Append(rows[i].LineText);
            }
            return sb.ToString();
        }

        private static void FillResistRow(out ResistTableRow row, string label, float currentPct, float capPct)
        {
            row = new ResistTableRow();
            row.Label = label ?? "";
            row.CurrentPct = Math.Max(0f, currentPct);
            row.CapPct = capPct;
            row.CurrentText = Num(row.CurrentPct, OneDecimalFormat) + "%";
            row.CapText = Num(capPct, IntFormat) + "%";
            row.LineText = row.Label + " " + row.CurrentText + " / " + row.CapText;
        }

        // ---------- 魂技槽位悬停详尽说明（工单 04） ----------

        /// <summary>
        /// 组装魂技槽悬停 Tooltip 正文（槽数 = 最大魂环数，M8-17）：完整原语说明 + 经 CombatPipeline.ComputeCooldownWithCdr
        /// 折算后的真实冷却时长 + 耗魂 + 元素变异「+20%」添头。空段自动省略，不堆砌占位文案。
        /// </summary>
        public static string SkillTooltipBody(
            string school,
            string fullDescription,
            float baseCdSeconds,
            float cdrPct,
            float spiritCost,
            string elementName,
            float elementBonusPct)
        {
            var sb = new StringBuilder();
            if (!string.IsNullOrEmpty(school)) sb.Append(L.F("char_tip_school", school)).Append('\n');
            if (!string.IsNullOrEmpty(fullDescription)) sb.Append(L.F("char_tip_effect", fullDescription)).Append('\n');

            // 真实冷却 = 基础冷却 × (1 - CDR)，CDR 由管道同款钳制（0~50%）保证与战斗遮罩同口径
            float realCd = CombatPipeline.ComputeCooldownWithCdr(baseCdSeconds, cdrPct);
            float shownCdr = Math.Min(Math.Max(0f, cdrPct), StatusLedger.HardCooldownCapPct);
            string cdLine = L.F("char_tip_cd", Num(Math.Max(0f, realCd), OneDecimalFormat));
            if (shownCdr > 0f) cdLine += L.F("char_tip_cdr", Num(shownCdr, IntFormat));
            sb.Append(cdLine).Append('\n');

            sb.Append(L.F("char_tip_spirit", Num(Math.Max(0f, spiritCost), IntFormat))).Append('\n');

            if (!string.IsNullOrEmpty(elementName) && elementBonusPct > 0f)
            {
                sb.Append(L.F("char_tip_element", elementName, Num(Math.Max(0f, elementBonusPct), IntFormat)));
            }
            return sb.ToString().TrimEnd('\n');
        }

        private static void AppendRes(StringBuilder sb, string label, float v)
        {
            if (v <= 0f) return;
            if (sb.Length > 0) sb.Append(SepSpaced);
            sb.Append(label).Append('+').Append(Num(v, OneDecimalFormat)).Append('%');
        }

        public static string CompactAffix(AffixTotals a)
        {
            if (!a.Any) return "";
            var sb = new StringBuilder(L.T("hud_compact_affix"));
            bool first = true;
            if (a.HpPct > 0f)
            {
                sb.Append(L.T("hp")).Append('+').Append(Num(a.HpPct, IntFormat)).Append('%');
                first = false;
            }
            if (a.DmgPct > 0f)
            {
                if (!first) sb.Append(Gap);
                sb.Append(L.T("dmg")).Append('+').Append(Num(a.DmgPct, IntFormat)).Append('%');
                first = false;
            }
            if (a.PhysiqueBonus > 0.001f)
            {
                if (!first) sb.Append(Gap);
                sb.Append(L.T("physique")).Append('+').Append(Num(a.PhysiqueBonus * 100f, IntFormat)).Append('%');
                first = false;
            }
            string res = ResistCluster(a.Res);
            if (res.Length > 0)
            {
                if (!first) sb.Append(Gap);
                sb.Append(L.T("res")).Append(' ').Append(res);
                first = false;
            }
            return first ? "" : sb.ToString();
        }

        public static string CompactPassive(PassiveTotals p)
        {
            if (!p.Any) return "";
            var sb = new StringBuilder(L.T("hud_compact_pass"));
            bool first = true;
            if (p.HpPct > 0f)
            {
                sb.Append(L.T("hp")).Append('+').Append(Num(p.HpPct, OneDecimalFormat)).Append('%');
                first = false;
            }
            if (p.DmgPct > 0f)
            {
                if (!first) sb.Append(Gap);
                sb.Append(L.T("dmg")).Append('+').Append(Num(p.DmgPct, OneDecimalFormat)).Append('%');
                first = false;
            }
            string res = ResistCluster(p.Res);
            if (res.Length > 0)
            {
                if (!first) sb.Append(Gap);
                sb.Append(res);
                first = false;
            }
            if (p.ResAll > 0f)
            {
                if (!first) sb.Append(Gap);
                sb.Append(L.T("res")).Append('+').Append(Num(p.ResAll, OneDecimalFormat)).Append('%');
                first = false;
            }
            if (p.Spirit > 0f)
            {
                if (!first) sb.Append(Gap);
                sb.Append(L.T("hud_spirit")).Append('+').Append(Num(p.Spirit, IntFormat));
                first = false;
            }
            return first ? "" : sb.ToString();
        }

        // 固定不变文化格式化：面板文本在测试与任何系统区域设置下都必须逐字一致
        private static string Num(float v, string format)
        {
            return v.ToString(format, CultureInfo.InvariantCulture);
        }
    }
}
