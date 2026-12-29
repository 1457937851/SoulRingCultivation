using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace DouluoDalu
{
    // ============================================================================================
    // M8-11 驱散标签注册表（纯核心，零 Unity）：把「施加时打在状态上的标签」记在账本源键上，
    // 驱散时按标签挑条目。键 = StatusLedger（标签天然依附于账本条目，账本回收即整体回收）。
    //
    // refine#8 两条硬约束（都是找茬 26973 打回点）：
    //   #2 多标签集：同一源键可携带**一组**标签（`burn+slow` 两个都要登记），不是单值覆盖；
    //   #4 遗忘补全：条目自然过期/被其它路径移除后，登记必须能同步清掉（Prune），
    //      否则同名 sourceKey 再施加会**继承旧标签**，导致脏驱散。
    //      两道保险：① <see cref="Register"/> 是**替换式**语义（空标签集 = 清除）；
    //                ② <see cref="Prune"/> 按账本 live 键集做懒清理（施加入口与驱散入口都会调）。
    // ============================================================================================
    public static class BuffTagRegistry
    {
        private static readonly ConditionalWeakTable<StatusLedger, Dictionary<string, HashSet<string>>> s_tags =
            new ConditionalWeakTable<StatusLedger, Dictionary<string, HashSet<string>>>();

        private static readonly IReadOnlyCollection<string> s_empty = Array.Empty<string>();

        /// <summary>
        /// 替换式登记某源键的标签集（多标签全收；空集合/全空标签 = 清除该键登记）。
        /// 归一化走 <see cref="CleanseTagRules.Normalize"/>（`all` → 通配）。
        ///
        /// **替换是刻意的语义**（复查 27988 观察 1）：标签描述的是「**本次施加**打上的标签」，
        /// 所以同名 sourceKey 再次施加时，新标签集**整体顶替**旧值——本次没写 `cleanse_tag`
        /// 就等于「本次不带标签」，必须把旧标签清掉（否则旧 `burn` 会赖在新状态上被误驱散）。
        /// 正因为「空 = 清除」有意义，调用端**不能**对「无标签」提前 return（见 SkillPayloadExecutor.RegisterCleanseTag）。
        /// </summary>
        public static void Register(StatusLedger ledger, string sourceKey, IList<string> tags)
        {
            if (ledger == null || string.IsNullOrEmpty(sourceKey)) return;

            HashSet<string> set = null;
            if (tags != null)
            {
                for (int i = 0; i < tags.Count; i++)
                {
                    string tag = CleanseTagRules.Normalize(tags[i]);
                    if (tag.Length == 0) continue;
                    if (set == null) set = new HashSet<string>(StringComparer.Ordinal);
                    set.Add(tag);
                }
            }

            var map = s_tags.GetOrCreateValue(ledger);
            if (set == null)
            {
                map.Remove(sourceKey);
                return;
            }
            map[sourceKey] = set;
        }

        /// <summary>某源键当前登记的标签集（无登记返回空集合）。</summary>
        public static IReadOnlyCollection<string> TagsOf(StatusLedger ledger, string sourceKey)
        {
            if (ledger == null || string.IsNullOrEmpty(sourceKey)) return s_empty;
            Dictionary<string, HashSet<string>> map;
            if (!s_tags.TryGetValue(ledger, out map) || map == null) return s_empty;
            HashSet<string> set;
            return map.TryGetValue(sourceKey, out set) && set != null ? set : s_empty;
        }

        /// <summary>该源键的标签是否命中过滤串（口径与驱散端 <see cref="CleanseTagRules.Matches"/> 同源）。</summary>
        public static bool Matches(StatusLedger ledger, string sourceKey, IReadOnlyList<string> filter)
        {
            if (filter == null || filter.Count == 0) return false;
            var tags = TagsOf(ledger, sourceKey);
            if (tags.Count == 0) return false;
            foreach (string tag in tags)
            {
                if (CleanseTagRules.Matches(filter, tag)) return true;
            }
            return false;
        }

        /// <summary>已登记的全部（源键, 标签组），供驱散端遍历（顺序不保证）。</summary>
        public static List<KeyValuePair<string, List<string>>> Snapshot(StatusLedger ledger)
        {
            var list = new List<KeyValuePair<string, List<string>>>();
            if (ledger == null) return list;
            Dictionary<string, HashSet<string>> map;
            if (!s_tags.TryGetValue(ledger, out map) || map == null) return list;
            foreach (var kv in map)
            {
                list.Add(new KeyValuePair<string, List<string>>(kv.Key, new List<string>(kv.Value)));
            }
            return list;
        }

        /// <summary>去掉某源键的全部登记（条目被移除/驱散时调用）。</summary>
        public static void Forget(StatusLedger ledger, string sourceKey)
        {
            if (ledger == null || string.IsNullOrEmpty(sourceKey)) return;
            Dictionary<string, HashSet<string>> map;
            if (s_tags.TryGetValue(ledger, out map) && map != null) map.Remove(sourceKey);
        }

        /// <summary>
        /// 懒清理：把登记里「账本中已不存在」的源键丢掉（条目自然过期 / 被其它路径移除）。
        /// 返回被清掉的键数。<paramref name="liveSourceKeys"/> 由调用端从账本取（<c>GetHudEntries</c>）。
        ///
        /// 注意（复查 27988 观察 2）：给**队友**挂 buff 时标签也登记在**施法者本地账本**上
        /// （无远端账本句柄），而队友那条源键在本地账本里并不存在 → 下一次 Prune 会把它当陈旧项清掉。
        /// 这是**冗余记账、无行为影响**：按标签驱散本来只清本地玩家账本（<c>CleanseLedgerByTags</c> 里
        /// `player != Player.m_localPlayer` 直接 return），非本地账本的键无论如何都驱散不到。
        ///
        /// 性能记债（归 14 单）：调用端每取一次 live 键集都会分配一个 <c>List&lt;StatusHudEntry&gt;</c>
        /// （<c>StatusLedger.GetHudEntries</c> 是唯一公开枚举，暂无「按源键存在性」的非分配 API）。
        /// 当前每次施加/驱散各一次，量级可接受；若后续 buff 高频化，再给 StatusLedger 加非分配查询。
        /// </summary>
        public static int Prune(StatusLedger ledger, ICollection<string> liveSourceKeys)
        {
            if (ledger == null) return 0;
            Dictionary<string, HashSet<string>> map;
            if (!s_tags.TryGetValue(ledger, out map) || map == null || map.Count == 0) return 0;

            var stale = new List<string>();
            foreach (var kv in map)
            {
                if (liveSourceKeys == null || !liveSourceKeys.Contains(kv.Key)) stale.Add(kv.Key);
            }
            for (int i = 0; i < stale.Count; i++) map.Remove(stale[i]);
            return stale.Count;
        }

        /// <summary>清空整个账本的登记（换世界/清账本时调用）。</summary>
        public static void Clear(StatusLedger ledger)
        {
            if (ledger == null) return;
            Dictionary<string, HashSet<string>> map;
            if (s_tags.TryGetValue(ledger, out map) && map != null) map.Clear();
        }
    }
}
