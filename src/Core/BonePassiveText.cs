using System;
using System.Collections.Generic;
using System.Text;

namespace DouluoDalu
{
    /// <summary>魂骨物品 tooltip 的同源状态（宿主据此选文字颜色）。</summary>
    public enum BoneSynergyTooltipKind
    {
        None = 0,
        /// <summary>未成形：1~2/3（还差 N 块）。</summary>
        Progress = 1,
        /// <summary>3 件套已触发（3~5 块，1 条）。</summary>
        Active = 2,
        /// <summary>6 块全同源（2 条 + 强化 ×1.5）。</summary>
        Enhanced = 3,
    }

    /// <summary>
    /// 魂骨派生被动 / 同源套装的 UI 文案纯规则（零 Unity，离线可测；2026-12-30 第二批拍板，样图真源
    /// <c>.scratch/mp-bone-passive-ui/</c>）。宿主只负责：取本地化名（<see cref="SourceDisplayName"/> 的
    /// 回调查询 <c>Localization.instance.Localize</c>）、构 <c>PassiveContext</c>、摆控件与上色。
    /// 字形口径：勾号用 ✓（U+2713，仓内既有习惯）；禁 ✗（U+2717，D-20 字形锁）。
    /// </summary>
    public static class BonePassiveText
    {
        public const string Check = "✓";
        public const string CheckDouble = "✓✓";

        /// <summary>
        /// 告警回调（宿主注入；Core 零 BepInEx 依赖，`Affix.WarningSink` / `SkillGovernanceRules.WarningSink` 同族范式）。
        /// 未注入时告警无声（xUnit 直测不需日志设施）。Gate b 口径：catch 内调 <c>LogWarning</c> ⇒ 计为已记日志。
        /// </summary>
        public static Action<string> WarningSink;

        private static void LogWarning(string message)
        {
            var sink = WarningSink;
            if (sink != null) sink(message);
        }

        /// <summary>
        /// 来源 token（<c>dd_bone_src</c>，如 <c>$enemy_greyling</c>）→ 展示名：
        /// 有本地化名（<paramref name="localize"/> 返回与 token 不同且不以 $ 开头的非空串）就用本地化名；
        /// 拿不到就显示去掉 <c>$</c> 的 token。空 token ⇒ 空串。
        /// </summary>
        public static string SourceDisplayName(string token, Func<string, string> localize)
        {
            if (string.IsNullOrEmpty(token)) return "";
            string raw = token.Trim();
            if (raw.Length == 0) return "";
            string loc = null;
            if (localize != null)
            {
                try { loc = localize(raw); }
                catch (Exception e)
                {
                    LogWarning("[BonePassive] source display name localize failed token=" + raw + ": " + e.Message);
                    loc = null;
                }
            }
            if (!string.IsNullOrEmpty(loc)
                && !string.Equals(loc, raw, StringComparison.Ordinal)
                && !loc.StartsWith("$", StringComparison.Ordinal))
            {
                return loc;
            }
            return raw.StartsWith("$", StringComparison.Ordinal) ? raw.Substring(1) : raw;
        }

        /// <summary>一条被动的展示段：`名（效果）`（效果由 <see cref="SkillTableRules.PassivePreviewText"/> 现算，
        /// 含年份倍率与强化倍率；空效果则只显示名）。</summary>
        public static string PassivePair(PassiveSkillRowV2 row, float year, float enhanceScale, PassiveContext ctx)
        {
            if (row == null) return "";
            string name = !string.IsNullOrEmpty(row.NameBase) ? row.NameBase : (row.SkillId ?? "");
            string eff = SkillTableRules.PassivePreviewText(row, year, 1, ctx, enhanceScale);
            return eff.Length > 0 ? L.F("bone_syn_pair", name, eff) : name;
        }

        private static int CountEffectiveGroups(IReadOnlyList<BoneSourceGroup> groups)
        {
            int n = 0;
            if (groups == null) return 0;
            for (int i = 0; i < groups.Count; i++)
            {
                if (groups[i] != null && groups[i].Passives.Count > 0) n++;
            }
            return n;
        }

        /// <summary>6 同源（超额强化）组（没有 ⇒ null）。</summary>
        public static BoneSourceGroup EnhancedGroup(IReadOnlyList<BoneSourceGroup> groups)
        {
            if (groups == null) return null;
            for (int i = 0; i < groups.Count; i++)
            {
                if (groups[i] != null && groups[i].Enhanced && groups[i].Passives.Count > 0) return groups[i];
            }
            return null;
        }

        /// <summary>魂骨页顶部同源区标题行：无达标组 ⇒ 说明行；6 同源 ⇒ `同源 6/3（超额）→ 2 条 · 强化 ×1.5`；否则 ⇒ `同源 N 组`。</summary>
        public static string BandHeader(IReadOnlyList<BoneSourceGroup> groups)
        {
            int n = CountEffectiveGroups(groups);
            if (n <= 0) return L.T("bone_syn_hint");
            var enhanced = EnhancedGroup(groups);
            if (enhanced != null) return L.F("bone_syn_over", enhanced.Count);
            return L.F("bone_syn_groups", n);
        }

        /// <summary>同源区右上角强化徽章文本（6 同源才显示；否则空串）。</summary>
        public static string BandBadge(IReadOnlyList<BoneSourceGroup> groups)
        {
            return EnhancedGroup(groups) != null ? L.T("bone_syn_over_badge") : "";
        }

        /// <summary>同源区第二行：每组一段，段间 4 空格分隔。
        /// 常态 `✓ <来源名> 3/3 → <被动名>（<效果>）`；6 同源每条 `✓✓ <被动名>（<效果>）`。</summary>
        public static string BandPicks(IReadOnlyList<BoneSourceGroup> groups, Func<string, string> sourceNameOf, PassiveContext ctx)
        {
            if (groups == null) return "";
            var sb = new StringBuilder();
            for (int i = 0; i < groups.Count; i++)
            {
                var g = groups[i];
                if (g == null || g.Passives.Count == 0) continue;
                for (int k = 0; k < g.Passives.Count; k++)
                {
                    var grant = g.Passives[k];
                    if (grant.Row == null) continue;
                    string pair = PassivePair(grant.Row, grant.Year, grant.EnhanceScale, ctx);
                    string seg;
                    if (g.Enhanced)
                    {
                        seg = CheckDouble + " " + pair;
                    }
                    else
                    {
                        string srcName = SourceDisplayName(g.SourceToken, sourceNameOf);
                        seg = Check + " " + L.F("bone_syn_group_line", srcName, g.Count, pair);
                    }
                    if (sb.Length > 0) sb.Append("    ");
                    sb.Append(seg);
                }
            }
            return sb.ToString();
        }

        /// <summary>
        /// 魂骨物品 tooltip 的同源行：`同源 3 件套：2/3（还差 1 块）` / `同源 3 件套 N/3 ✓ → 名（效果）` /
        /// `同源 6/3 ✓✓ 强化 ×1.5 → 名A（效果A）、名B（效果B）`。
        /// <paramref name="equippedCount"/> = 当前**已装备**魂骨里同来源 token 的块数（悬停的背包物品本身不算）。
        /// </summary>
        public static string TooltipSynergy(
            string itemSourceToken,
            int equippedCount,
            IReadOnlyList<BoneSourceGroup> groups,
            PassiveContext ctx,
            out BoneSynergyTooltipKind kind)
        {
            kind = BoneSynergyTooltipKind.None;
            if (string.IsNullOrEmpty(itemSourceToken) || equippedCount <= 0) return "";
            if (equippedCount < BonePassiveRules.SameSourceThreshold)
            {
                kind = BoneSynergyTooltipKind.Progress;
                return L.F("bone_tip_syn_progress", equippedCount, BonePassiveRules.SameSourceThreshold - equippedCount);
            }
            BoneSourceGroup group = null;
            if (groups != null)
            {
                for (int i = 0; i < groups.Count; i++)
                {
                    if (groups[i] != null && string.Equals(groups[i].SourceToken, itemSourceToken, StringComparison.Ordinal))
                    {
                        group = groups[i];
                        break;
                    }
                }
            }
            if (group == null || group.Passives.Count == 0) return "";

            string joined = JoinPairs(group.Passives, ctx);
            if (group.Enhanced)
            {
                kind = BoneSynergyTooltipKind.Enhanced;
                return L.F("bone_tip_syn_over", group.Count, joined);
            }
            kind = BoneSynergyTooltipKind.Active;
            var first = group.Passives[0];
            string pair = first.Row != null ? PassivePair(first.Row, first.Year, first.EnhanceScale, ctx) : "";
            return L.F("bone_tip_syn_active", group.Count, pair);
        }

        private static string JoinPairs(List<BonePassiveGrant> grants, PassiveContext ctx)
        {
            var sb = new StringBuilder();
            if (grants == null) return "";
            for (int i = 0; i < grants.Count; i++)
            {
                var g = grants[i];
                if (g.Row == null) continue;
                if (sb.Length > 0) sb.Append(L.T("bone_syn_pair_sep"));
                sb.Append(PassivePair(g.Row, g.Year, g.EnhanceScale, ctx));
            }
            return sb.ToString();
        }

        /// <summary>魂骨物品 tooltip 的自带被动行：`自带被动：名（效果）`（无行 ⇒ 空串）。</summary>
        public static string SelfPassiveTooltip(PassiveSkillRowV2 row, float year, PassiveContext ctx)
        {
            if (row == null) return "";
            return L.F("bone_tip_passive", PassivePair(row, year, 1f, ctx));
        }

        /// <summary>魂骨卡右上角来源角标：`同源·来源名`（来源空 ⇒ 空串）。</summary>
        public static string CardSourceBadge(string sourceToken, Func<string, string> sourceNameOf)
        {
            string name = SourceDisplayName(sourceToken, sourceNameOf);
            return name.Length == 0 ? "" : L.F("bone_card_src_badge", name);
        }

        /// <summary>魂骨卡自带被动行：`被动：名（效果）`（无行 ⇒ 空串）。</summary>
        public static string CardPassiveLine(PassiveSkillRowV2 row, float year, PassiveContext ctx)
        {
            if (row == null) return "";
            return L.F("bone_card_passive", PassivePair(row, year, 1f, ctx));
        }
    }
}
