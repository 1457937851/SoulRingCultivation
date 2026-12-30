using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    /// <summary>魂骨派生被动的一条授权（哪条被动行 + 按哪年年份缩放 + 可选的强化倍率）。</summary>
    public readonly struct BonePassiveGrant
    {
        public BonePassiveGrant(PassiveSkillRowV2 row, float year, float enhanceScale = 1f)
        {
            Row = row;
            Year = year;
            EnhanceScale = enhanceScale > 0f ? enhanceScale : 1f;
        }

        public PassiveSkillRowV2 Row { get; }

        /// <summary>缩放用年份（自带被动 = 该骨年份；同源套装 = 同源块里最高年份）。</summary>
        public float Year { get; }

        /// <summary>
        /// 数值强化倍率（2026-12-30 第二批拍板：6 块全同源 ⇒ 该来源抽到的 2 条 ×1.5）。默认 1（不强化）。
        /// 只作用于这一条授权自己的数值（经 <c>PassiveSkillEntry.EnhanceScale</c> 进引擎），不影响已学被动/其他系统。
        /// </summary>
        public float EnhanceScale { get; }

        /// <summary>是否强化（EnhanceScale &gt; 1）。</summary>
        public bool Enhanced { get { return EnhanceScale > 1f; } }
    }

    /// <summary>同源一组的求值结果（来源 token + 块数 + 是否超额强化 + 抽到的被动授权）。</summary>
    public sealed class BoneSourceGroup
    {
        public string SourceToken = "";
        public int Count;
        /// <summary>该来源块数达到 <see cref="BonePassiveRules.FullSetThreshold"/>（6 块全同源）⇒ 抽 2 条且 ×1.5 强化。</summary>
        public bool Enhanced;
        public readonly List<BonePassiveGrant> Passives = new List<BonePassiveGrant>();
    }

    /// <summary>
    /// 魂骨派生被动纯规则（零 Unity / BepInEx 依赖，离线可测）。
    ///
    /// <para>① **自带被动 5%**：每次掉魂骨（不论年份）都有 5% 概率自带 1 条被动，掉落时掷骰写进物品
    /// customData（<c>dd_bone_passive</c> = 被动 skill_id），融合后随魂骨装备态生效。</para>
    ///
    /// <para>② **同源套装（2026-12-30 第二批拍板扩口径）**：装备中的魂骨里，<c>dd_bone_src</c>（来源怪物 token，
    /// 如 <c>$enemy_greyling</c>）相同的块数：
    /// <list type="bullet">
    /// <item>3~5 块（一组）⇒ 抽 1 条该来源怪对应武魂的被动（查不到对应武魂 ⇒ 回落全被动池）；</item>
    /// <item>**3+3 两组** ⇒ 两组各 1 条，共 2 条；</item>
    /// <item>**6 块全同一来源** ⇒ 该来源武魂被动池里确定性抽 2 条不同被动（idx 与 (idx+1)%n），**且 2 条数值 ×1.5 强化**；</item>
    /// <item>同源被动总数上限 2 条（6 个部位最多两条）。</item>
    /// </list>
    /// **确定性**：按来源 token 做 FNV-1a 32 位 hash 选下标（同一只怪永远同一条，防穿脱刷）。
    /// 年份缩放保持：自带被动按该骨年份、同源被动按同源块最高年份。</para>
    ///
    /// <para>两者可并存（各自独立，同 id 去重留年份更高/更强的一条）。宿主 <c>SoulState.RefreshBoneBonus</c> /
    /// <c>PassiveRuntime.Refresh</c> 调 <see cref="BonePassiveRuntime"/> 重算：
    /// **Permanent 且无 scope_tag** 的行写账本前缀 <see cref="LedgerSourcePrefix"/>（先清后写）；
    /// **其余形态**（conditional / event / aura / 带 scope_tag）经 <see cref="BuildRuntimeEntries"/> 注入
    /// <c>PassiveRuntime.GetEntries</c> 的 entries 链路，由现有条件/事件/光环/流派评估器消费（不双算）。</para>
    ///
    /// <para><b>池子口径（2026-12-30 第二批拍板）</b>：<see cref="IsEligible"/> = **非 <c>true_body_link</c>** ∧ Effects 非空。
    /// 真身联动型依赖武魂支持与真身期状态，且要求「已学被动 + 真身槽」语义，不加入魂骨池；
    /// 其余形态（常驻 / 条件 / 事件 / 光环 / 带 scope_tag）都可用（宿主链路见上）。</para>
    /// </summary>
    public static class BonePassiveRules
    {
        /// <summary>魂骨自带被动触发概率（每次掉落，不论年份）。</summary>
        public const float DropPassiveChance = 0.05f;

        /// <summary>同源 3 件套门槛：同 <c>dd_bone_src</c> token 的非空魂骨块数下限。</summary>
        public const int SameSourceThreshold = 3;

        /// <summary>6 块全同源（超额）门槛：该来源块数达到它 ⇒ 抽 2 条且 ×1.5 强化。</summary>
        public const int FullSetThreshold = 6;

        /// <summary>同源被动总条数上限（6 部位最多两条：3+3 或 6 同源）。</summary>
        public const int MaxSameSourceGrants = 2;

        /// <summary>同源组上限（3+3 两组 ⇒ 2 组）。</summary>
        public const int MaxSameSourceGroups = 2;

        /// <summary>6 同源强化倍率（×1.5）。</summary>
        public const float FullSetEnhanceScale = 1.5f;

        /// <summary>魂骨派生被动在账本里的源键前缀（**不在** <c>passive:</c> 命名空间内，避免被
        /// <c>RemoveBySourcePrefix("passive:")</c> 误清 / 与已学被动混账）。</summary>
        public const string LedgerSourcePrefix = "bone:passive:";

        /// <summary>账本条目显示名前缀（「魂骨被动·生命上限」）。</summary>
        public const string LedgerDisplayPrefix = "魂骨被动";

        // ---------- ① 掉落时掷骰 ----------

        /// <summary>
        /// 本次掉落是否自带被动（5%）。<paramref name="roll01"/> 非有限 ⇒ false（不当命中）；
        /// 沿用仓内「含等号 &lt;=」口径（<c>roll == 0.05</c> 算命中）。
        /// </summary>
        public static bool RollPassive(float roll01)
        {
            if (float.IsNaN(roll01) || float.IsInfinity(roll01)) return false;
            return roll01 <= DropPassiveChance;
        }

        /// <summary>从池里按下标取一条（下标非法/池空 ⇒ null）。</summary>
        public static PassiveSkillRowV2 PickFromPool(IReadOnlyList<PassiveSkillRowV2> pool, int index)
        {
            if (pool == null || pool.Count == 0) return null;
            if (index < 0 || index >= pool.Count) return null;
            return pool[index];
        }

        // ---------- ② 同源套装：确定性抽取 ----------

        /// <summary>
        /// 按来源 token 做确定性下标（FNV-1a 32 位；**不用** <c>string.GetHashCode</c> —— .NET 每次进程启动都随机化）。
        /// 同一 token 永远同一下标；<paramref name="poolCount"/> ≤ 0 ⇒ -1。
        /// </summary>
        public static int DeterministicIndex(string sourceToken, int poolCount)
        {
            if (poolCount <= 0) return -1;
            string s = sourceToken ?? "";
            uint h = 2166136261u;
            for (int i = 0; i < s.Length; i++)
            {
                h ^= s[i];
                h *= 16777619u;
            }
            return (int)(h % (uint)poolCount);
        }

        /// <summary>某一来源 token 在装备态魂骨里出现的块数（只数非空 Source）。</summary>
        public static int CountSource(IReadOnlyList<BoneEntry> bones, string sourceToken)
        {
            if (bones == null || string.IsNullOrEmpty(sourceToken)) return 0;
            int n = 0;
            for (int i = 0; i < bones.Count; i++)
            {
                var b = bones[i];
                if (b != null && string.Equals(b.Source, sourceToken, StringComparison.Ordinal)) n++;
            }
            return n;
        }

        /// <summary>
        /// 当前装备态是否触发同源 3 件套，并返回命中的来源 token（没命中返回 ""）。
        /// 多组同时达标时的裁决（确定性）：取块数最多的一组；块数并列取 Ordinal 字典序最小的 token。
        /// 注：多组并存的完整求值见 <see cref="EvaluateSameSource"/>（本方法保留为「主组」兼容入口）。
        /// </summary>
        public static string DominantSource(IReadOnlyList<BoneEntry> bones)
        {
            if (bones == null || bones.Count < SameSourceThreshold) return "";
            string best = "";
            int bestCount = 0;
            var counts = CountSources(bones);
            foreach (var kv in counts)
            {
                if (kv.Value < SameSourceThreshold) continue;
                if (kv.Value > bestCount
                    || (kv.Value == bestCount && string.CompareOrdinal(kv.Key, best) < 0))
                {
                    best = kv.Key;
                    bestCount = kv.Value;
                }
            }
            return best;
        }

        private static Dictionary<string, int> CountSources(IReadOnlyList<BoneEntry> bones)
        {
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            if (bones == null) return counts;
            for (int i = 0; i < bones.Count; i++)
            {
                var b = bones[i];
                if (b == null || string.IsNullOrEmpty(b.Source)) continue;
                int c;
                counts.TryGetValue(b.Source, out c);
                counts[b.Source] = c + 1;
            }
            return counts;
        }

        /// <summary>同源块里的最高年份（自带被动/同源被动的年份缩放口径；无命中 ⇒ 0）。</summary>
        public static int MaxYearForSource(IReadOnlyList<BoneEntry> bones, string sourceToken)
        {
            if (bones == null || string.IsNullOrEmpty(sourceToken)) return 0;
            int max = 0;
            for (int i = 0; i < bones.Count; i++)
            {
                var b = bones[i];
                if (b == null || !string.Equals(b.Source, sourceToken, StringComparison.Ordinal)) continue;
                if (b.Year > max) max = b.Year;
            }
            return max;
        }

        // ---------- 池子 ----------

        /// <summary>
        /// 该被动行能否当魂骨被动（2026-12-30 第二批拍板）：**非 true_body_link** ∧ Effects 非空。
        /// 常驻 / 条件（血阈值、脱战、背击）/ 事件（命中、受击、击杀…）/ 光环 / 带 scope_tag 都可用。
        /// </summary>
        public static bool IsEligible(PassiveSkillRowV2 row)
        {
            if (row == null) return false;
            if (row.Mode == PassiveMode.TrueBodyLink) return false;
            if (row.Effects == null || row.Effects.IsEmpty) return false;
            return true;
        }

        /// <summary>
        /// 该行是否走「常驻汇总账本」通道（<see cref="ComputeAggregate"/> → <c>bone:passive:</c>）：
        /// mode = Permanent ∧ scope_tag 为空。其余（conditional / event / aura / 带 scope_tag）走 entries 链路。
        /// 两条通道互斥（防同一行被算两遍）。
        /// </summary>
        public static bool ContributesToPermanentAggregate(PassiveSkillRowV2 row)
        {
            if (row == null) return false;
            return row.Mode == PassiveMode.Permanent && string.IsNullOrEmpty(row.ScopeTag);
        }

        /// <summary>该行是否要注入被动运行时 entries 链路（走条件/事件/光环/流派评估器）。</summary>
        public static bool NeedsRuntimeEntries(PassiveSkillRowV2 row)
        {
            return IsEligible(row) && !ContributesToPermanentAggregate(row);
        }

        /// <summary>
        /// 筛出可用被动池（按 SkillId Ordinal 升序 —— 确定性下标依赖稳定顺序）。
        /// <paramref name="wuhunId"/> 非空时只取该武魂的被动；空 = 全被动池。
        /// 入参可为 null；出参永不为 null。
        /// </summary>
        public static List<PassiveSkillRowV2> EligiblePool(IEnumerable<PassiveSkillRowV2> rows, string wuhunId)
        {
            var list = new List<PassiveSkillRowV2>();
            if (rows == null) return list;
            bool filterByWuhun = !string.IsNullOrEmpty(wuhunId);
            foreach (var row in rows)
            {
                if (!IsEligible(row)) continue;
                if (filterByWuhun && !string.Equals(row.WuhunId, wuhunId, StringComparison.OrdinalIgnoreCase)) continue;
                list.Add(row);
            }
            list.Sort(delegate (PassiveSkillRowV2 a, PassiveSkillRowV2 b)
            {
                return string.CompareOrdinal(a.SkillId ?? "", b.SkillId ?? "");
            });
            return list;
        }

        // ---------- 同源套装求值（3~5 ⇒ 1 条；3+3 ⇒ 两组各 1 条；6 同源 ⇒ 2 条 ×1.5） ----------

        /// <summary>
        /// 求当前装备态的同源达标组（最多 <see cref="MaxSameSourceGroups"/> 组；组内块数 ≥ <see cref="SameSourceThreshold"/>）：
        /// 组序 = 块数降序、并列取 token Ordinal 升序（确定性）；6 块全同源 ⇒ 该组 <see cref="BoneSourceGroup.Enhanced"/> = true 且抽 2 条。
        /// 每组池 = <paramref name="wuhunPoolProvider"/>(token)，空/查不到 ⇒ 回落 <paramref name="allPool"/>。
        /// </summary>
        public static List<BoneSourceGroup> EvaluateSameSource(
            IReadOnlyList<BoneEntry> bones,
            IReadOnlyList<PassiveSkillRowV2> allPool,
            Func<string, IReadOnlyList<PassiveSkillRowV2>> wuhunPoolProvider)
        {
            var result = new List<BoneSourceGroup>();
            if (bones == null || bones.Count < SameSourceThreshold) return result;

            var counts = CountSources(bones);
            var tokens = new List<string>();
            foreach (var kv in counts)
            {
                if (kv.Value >= SameSourceThreshold) tokens.Add(kv.Key);
            }
            if (tokens.Count == 0) return result;
            tokens.Sort(delegate (string a, string b)
            {
                int ca = counts[a];
                int cb = counts[b];
                if (ca != cb) return cb.CompareTo(ca);
                return string.CompareOrdinal(a, b);
            });

            int groupsTaken = 0;
            int grantsTaken = 0;
            for (int t = 0; t < tokens.Count && groupsTaken < MaxSameSourceGroups && grantsTaken < MaxSameSourceGrants; t++)
            {
                string token = tokens[t];
                int count = counts[token];
                bool enhanced = count >= FullSetThreshold;
                IReadOnlyList<PassiveSkillRowV2> pool = wuhunPoolProvider != null ? wuhunPoolProvider(token) : null;
                if (pool == null || pool.Count == 0) pool = allPool;
                if (pool == null || pool.Count == 0) continue;

                int idx = DeterministicIndex(token, pool.Count);
                int picks = enhanced ? 2 : 1;
                if (pool.Count < 2) picks = 1;
                float year = MaxYearForSource(bones, token);
                float enhanceScale = enhanced ? FullSetEnhanceScale : 1f;

                var group = new BoneSourceGroup { SourceToken = token, Count = count, Enhanced = enhanced };
                for (int k = 0; k < picks && grantsTaken + group.Passives.Count < MaxSameSourceGrants; k++)
                {
                    int pi = (idx + k) % pool.Count;
                    PassiveSkillRowV2 row = PickFromPool(pool, pi);
                    if (!IsEligible(row)) continue;
                    bool dup = false;
                    for (int j = 0; j < group.Passives.Count; j++)
                    {
                        if (string.Equals(group.Passives[j].Row.SkillId, row.SkillId, StringComparison.OrdinalIgnoreCase)) { dup = true; break; }
                    }
                    if (dup) continue;
                    group.Passives.Add(new BonePassiveGrant(row, year, enhanceScale));
                }
                if (group.Passives.Count == 0) continue;
                result.Add(group);
                groupsTaken++;
                grantsTaken += group.Passives.Count;
            }
            return result;
        }

        // ---------- 汇总授权（自带被动 + 同源套装） ----------

        /// <summary>
        /// 收集本套装备魂骨应生效的全部被动授权：
        /// <list type="bullet">
        /// <item>每块带 <c>Passive</c>（skill_id）的骨 → 1 条授权（年份 = 该骨年份，不强化）；行不存在 / 不在可用池 ⇒ 跳过；</item>
        /// <item>同源达标组（见 <see cref="EvaluateSameSource"/>）→ 每组 1 条、6 同源 2 条且 ×1.5。</item>
        /// </list>
        /// 同一 skill_id 重复出现时只留更强的一条：年份高者优先；年份相同取强化倍率高者（确定性去重，防两条同 id 吃 rank 衰减互相削弱）。
        /// </summary>
        public static List<BonePassiveGrant> CollectGrants(
            IReadOnlyList<BoneEntry> bones,
            IReadOnlyList<PassiveSkillRowV2> allPool,
            Func<string, IReadOnlyList<PassiveSkillRowV2>> wuhunPoolProvider,
            Func<string, PassiveSkillRowV2> rowById)
        {
            var grants = new List<BonePassiveGrant>();
            if (bones == null || bones.Count == 0) return grants;

            for (int i = 0; i < bones.Count; i++)
            {
                var b = bones[i];
                if (b == null || string.IsNullOrEmpty(b.Passive)) continue;
                PassiveSkillRowV2 row = rowById != null ? rowById(b.Passive) : null;
                if (!IsEligible(row)) continue;
                AddOrReplace(grants, row, b.Year, 1f);
            }

            var groups = EvaluateSameSource(bones, allPool, wuhunPoolProvider);
            for (int g = 0; g < groups.Count; g++)
            {
                var group = groups[g];
                for (int k = 0; k < group.Passives.Count; k++)
                {
                    var grant = group.Passives[k];
                    AddOrReplace(grants, grant.Row, grant.Year, grant.EnhanceScale);
                }
            }
            return grants;
        }

        private static void AddOrReplace(List<BonePassiveGrant> grants, PassiveSkillRowV2 row, float year, float enhanceScale)
        {
            for (int i = 0; i < grants.Count; i++)
            {
                var g = grants[i];
                if (!string.Equals(g.Row.SkillId, row.SkillId, StringComparison.OrdinalIgnoreCase)) continue;
                if (year > g.Year || (year == g.Year && enhanceScale > g.EnhanceScale))
                    grants[i] = new BonePassiveGrant(row, year, enhanceScale);
                return;
            }
            grants.Add(new BonePassiveGrant(row, year, enhanceScale));
        }

        /// <summary>
        /// 把授权算成被动聚合（走 <see cref="PassiveEngine.Compute"/> 同一套引擎：年份倍率/衰减/抗性帽/冷却帽全同源）。
        /// **只汇总走常驻账本通道的行**（<see cref="ContributesToPermanentAggregate"/>）——条件/事件/光环/scope_tag
        /// 行由宿主 entries 链路（<see cref="BuildRuntimeEntries"/>）交给各自评估器，防止同一行算两遍。
        /// 无授权 ⇒ <see cref="PassiveAggregateResult.Empty"/>。
        /// </summary>
        public static PassiveAggregateResult ComputeAggregate(IReadOnlyList<BonePassiveGrant> grants, PassiveContext context)
        {
            if (grants == null || grants.Count == 0) return PassiveAggregateResult.Empty;
            var entries = new List<PassiveSkillEntry>(grants.Count);
            for (int i = 0; i < grants.Count; i++)
            {
                var g = grants[i];
                if (g.Row == null || !IsEligible(g.Row)) continue;
                if (!ContributesToPermanentAggregate(g.Row)) continue;
                entries.Add(new PassiveSkillEntry(g.Row, g.Year, 1) { EnhanceScale = g.EnhanceScale });
            }
            if (entries.Count == 0) return PassiveAggregateResult.Empty;
            return PassiveEngine.Compute(entries, context ?? new PassiveContext());
        }

        /// <summary>
        /// 把授权里**非常驻账本通道**的行（conditional / event / aura / 带 scope_tag）转成运行时 entries，
        /// 供宿主追加进 <c>PassiveRuntime.GetEntries</c> 的 entries 链路（由现有条件/事件/光环/流派评估器消费）。
        /// 常驻行（<see cref="ContributesToPermanentAggregate"/>）**不进** entries —— 它们只在 <c>bone:passive:</c> 账本里算一次。
        /// </summary>
        public static List<PassiveSkillEntry> BuildRuntimeEntries(IReadOnlyList<BonePassiveGrant> grants)
        {
            var list = new List<PassiveSkillEntry>();
            if (grants == null) return list;
            for (int i = 0; i < grants.Count; i++)
            {
                var g = grants[i];
                if (!NeedsRuntimeEntries(g.Row)) continue;
                list.Add(new PassiveSkillEntry(g.Row, g.Year, 1) { EnhanceScale = g.EnhanceScale });
            }
            return list;
        }

        /// <summary>
        /// 写账本（**先清后写**，按 <see cref="LedgerSourcePrefix"/> 整段重写；无授权时只清不留）。
        /// 条目永久（Duration = +∞）—— 卸下魂骨由下一次重算的「先清」接管。
        /// 返回实际写入的授权条数（0 = 清空 / 无有效授权）。
        /// </summary>
        public static int ApplyToLedger(StatusLedger ledger, IReadOnlyList<BonePassiveGrant> grants, PassiveContext context,
            float now, string sourceLabel)
        {
            if (ledger == null) return 0;
            PassiveAggregateResult agg = ComputeAggregate(grants, context);
            PassiveLedgerBridge.SyncAggregate(
                ledger,
                LedgerSourcePrefix,
                agg,
                float.PositiveInfinity,
                now,
                LedgerDisplayPrefix,
                sourceLabel ?? "",
                includeShield: false);
            return grants != null ? grants.Count : 0;
        }
    }
}
