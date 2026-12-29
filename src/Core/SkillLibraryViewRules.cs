using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // M8-14e 技能库治理面板数据源（纯核心层，零 Unity）：浏览/搜索/筛选/统计的纯函数。
    // UI（SkillLibraryAdminPanel）只调本层，不做任何过滤逻辑（防「面板一套过滤、别处另一套」断环）。
    //
    // 全面工坊化 · 波 0 · S4 追加（规格 §4.3 消费点表 / 分叉 D6 / m8）：
    //   · `SkillLibraryEntryKind.Builtin` —— 内置基库只读段（与 Baseline 同一套只读约束，数据源不同）；
    //   · `SkillLibraryFilter.Builtin`    —— 面板「内置」芯片档（枚举值与芯片下标对齐）；
    //   · `IsReadOnlyKind`               —— 只读判据**单源**（面板禁在各处各写一份 `== Baseline`）；
    //   · `SkillLibraryStats.Builtin`     —— 统计与列表同一遍历，防「统计说 3 条、列表只有 2 行」。
    //   内置段的预算/钳制列**恒默认值**：面板不为内置条目跑治理闸 `Evaluate`（m8 裁决，见 S4 报告）。
    // ============================================================================================

    /// <summary>条目来源（基线/内置均只读：禁禁用，会让池出现空洞 → 抽签概率异常）。</summary>
    public enum SkillLibraryEntryKind
    {
        Baseline = 0,
        Custom = 1,
        /// <summary>
        /// 内置基库条目（全面工坊化 · 波 0 · S4 新增）：随包只读资产，**只展示、不可编辑**（规格分叉 D6 / m8）。
        /// 与 <see cref="Baseline"/> 的差别只在数据和归属：基线来自四张 CSV（505 行池），内置来自随包 V3 定义库
        /// （文件名清单单源在 CoreTableCatalog.BuiltinLibraryFiles，经 SkillBaselineLibrary 加载）。
        /// 两者对面板的**行为约束一致**——见 <see cref="SkillLibraryViewRules.IsReadOnlyKind"/>。
        /// </summary>
        Builtin = 2,
    }

    /// <summary>面板筛选档位。</summary>
    public enum SkillLibraryFilter
    {
        All = 0,
        Baseline = 1,
        Custom = 2,
        Disabled = 3,
        /// <summary>内置只读段（S4 新增）。数值与面板芯片顺序对齐（芯片 i ⇒ 枚举值 i，见 SkillLibraryAdminPanel.FilterChips）。</summary>
        Builtin = 4,
        /// <summary>超预算档（无芯片入口，供后续筛选面复用；S4 前值为 4，因 Builtin 插入顺延为 5）。</summary>
        OverBudget = 5,
    }

    /// <summary>一条展示条目（纯数据；预算/钳制命中由面板打开时跑治理闸预填）。</summary>
    public sealed class SkillLibraryEntry
    {
        public string SkillId = "";
        public string Name = "";
        public string Author = "";
        public string WuhunId = "";
        public bool Enabled = true;
        public SkillLibraryEntryKind Kind = SkillLibraryEntryKind.Custom;
        public float BudgetScore;
        public bool BudgetOver;
        public readonly List<string> ClampPreviews = new List<string>();

        /// <summary>
        /// 条目对应的定义（自定义 / 基线 / 内置均可能有；读不到 ⇒ null）。
        /// <para>数值配置批 b（spec §19 五）：管理库详情要回答「这技能在当前世界帽下会不会被钳」——
        /// 那就必须能拿到定义体；把定义引用存回条目而**不在渲染时重读磁盘**（1082 条内置重读一次盘就要秒级卡顿）。</para>
        /// <para>只读语义：本字段只供展示，永不写回（写面仍是 SkillRegistryWriteService）。</para>
        /// </summary>
        public SkillDefV3 Def;
    }

    /// <summary>顶部统计条数据。</summary>
    public sealed class SkillLibraryStats
    {
        public int Total;
        public int Disabled;
        public int OverBudget;
        public int Clamped;
        /// <summary>内置只读条目数（S4：与 <see cref="Total"/> 同一遍历，防统计与列表漂移）。</summary>
        public int Builtin;
        /// <summary>待审（15 单玩家创造开启后生效；本单恒 0）。</summary>
        public int PendingReview;
    }

    public static class SkillLibraryViewRules
    {
        /// <summary>
        /// 搜索匹配：大小写不敏感、按 id / 名称 / 作者 / 武魂 id 四字段包含匹配；空查询 = 全命中。
        /// </summary>
        public static bool MatchesSearch(SkillLibraryEntry entry, string query)
        {
            if (entry == null) return false;
            if (string.IsNullOrWhiteSpace(query)) return true;
            string q = query.Trim();
            return ContainsIgnoreCase(entry.SkillId, q)
                || ContainsIgnoreCase(entry.Name, q)
                || ContainsIgnoreCase(entry.Author, q)
                || ContainsIgnoreCase(entry.WuhunId, q);
        }

        /// <summary>筛选档位判定（与搜索正交；All = 全过）。</summary>
        public static bool MatchesFilter(SkillLibraryEntry entry, SkillLibraryFilter filter)
        {
            if (entry == null) return false;
            switch (filter)
            {
                case SkillLibraryFilter.Baseline: return entry.Kind == SkillLibraryEntryKind.Baseline;
                case SkillLibraryFilter.Custom: return entry.Kind == SkillLibraryEntryKind.Custom;
                case SkillLibraryFilter.Builtin: return entry.Kind == SkillLibraryEntryKind.Builtin;
                case SkillLibraryFilter.Disabled: return !entry.Enabled;
                case SkillLibraryFilter.OverBudget: return entry.BudgetOver;
                default: return true;
            }
        }

        /// <summary>搜索 + 筛选合成（面板列表唯一入口；返回新列表，不mutate输入）。</summary>
        public static List<SkillLibraryEntry> Filter(List<SkillLibraryEntry> all, string search, SkillLibraryFilter filter)
        {
            var result = new List<SkillLibraryEntry>();
            if (all == null) return result;
            for (int i = 0; i < all.Count; i++)
            {
                var e = all[i];
                if (e == null) continue;
                if (!MatchesFilter(e, filter)) continue;
                if (!MatchesSearch(e, search)) continue;
                result.Add(e);
            }
            result.Sort(CompareForDisplay);
            return result;
        }

        /// <summary>顶部统计（与 Filter 同一数据源，防统计与列表漂移）。</summary>
        public static SkillLibraryStats Stats(List<SkillLibraryEntry> all)
        {
            var stats = new SkillLibraryStats();
            if (all == null) return stats;
            for (int i = 0; i < all.Count; i++)
            {
                var e = all[i];
                if (e == null) continue;
                stats.Total++;
                if (e.Kind == SkillLibraryEntryKind.Builtin) stats.Builtin++;
                if (!e.Enabled) stats.Disabled++;
                if (e.BudgetOver) stats.OverBudget++;
                if (e.ClampPreviews.Count > 0) stats.Clamped++;
            }
            stats.PendingReview = 0; // 15 单玩家创造开启后生效
            return stats;
        }

        /// <summary>
        /// 只读来源判定**单源**（面板的启用/禁用、移除、模板与另存入口都问这一处，禁各写一份 `== Baseline`）：
        /// 基线（CSV 四表）与内置（随包 V3 库）都不归玩家所有 ⇒ 一律只读。
        /// </summary>
        public static bool IsReadOnlyKind(SkillLibraryEntryKind kind)
        {
            return kind == SkillLibraryEntryKind.Baseline || kind == SkillLibraryEntryKind.Builtin;
        }

        /// <summary>展示排序：基线在前（id 序）→ 内置（id 序）→ 自定义（id 序）。</summary>
        private static int CompareForDisplay(SkillLibraryEntry a, SkillLibraryEntry b)
        {
            int ka = KindRank(a.Kind);
            int kb = KindRank(b.Kind);
            if (ka != kb) return ka.CompareTo(kb);
            return string.CompareOrdinal(a.SkillId, b.SkillId);
        }

        /// <summary>排序档位：只读资产按「CSV 基线 → 随包内置」排，作者面（自定义）恒在尾部。</summary>
        private static int KindRank(SkillLibraryEntryKind kind)
        {
            switch (kind)
            {
                case SkillLibraryEntryKind.Baseline: return 0;
                case SkillLibraryEntryKind.Builtin: return 1;
                default: return 2;
            }
        }

        private static bool ContainsIgnoreCase(string haystack, string needle)
        {
            if (string.IsNullOrEmpty(haystack)) return false;
            return haystack.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }
}
