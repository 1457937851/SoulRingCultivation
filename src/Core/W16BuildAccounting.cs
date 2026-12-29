using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DouluoDalu
{
    public readonly struct BuildRequirementSnapshot
    {
        public BuildRequirementSnapshot(string prefabName, int amount, bool recover)
        {
            PrefabName = prefabName ?? "";
            Amount = amount;
            Recover = recover;
        }

        public string PrefabName { get; }
        public int Amount { get; }
        public bool Recover { get; }
    }

    // W16 天工锤建造实耗记账纯规则。
    // 目标：仅当实际享受到 W16 省材减免时才把「可回收材料的实际扣除量」原样落进建筑 ZDO，
    // 拆毁/被怪打碎时严格按实耗返还，从而彻底关闭「省材建造 → 全额返还 → 无限刷木石」漏洞，
    // 且绝不篡改普通非 W16 建造或不可回收材料（m_recover == false）的原版返还规则。
    public static class W16BuildAccounting
    {
        // 建筑 ZDO 上的实耗字段名（与既有 dd_* 自定义键风格一致）
        public const string SpentResourcesKey = "dd_spent_res";

        // 省材只对「普通木石」生效；金属/矿物/核心/宝石一律原封不动，保留工作台与矿脉门槛
        private static readonly string[] WoodStoneMaterials =
        {
            "Wood",
            "FineWood",
            "RoundLog",
            "CoreWood",
            "ElderBark",
            "YggdrasilWood",
            "Ashwood",
            "Stone",
            "Flint",
            "BlackMarble",
            "Grausten",
        };

        private static readonly HashSet<string> WoodStoneSet = BuildSet();

        private static HashSet<string> BuildSet()
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < WoodStoneMaterials.Length; i++) set.Add(WoodStoneMaterials[i]);
            return set;
        }

        // 供端内 dd_w16test / 文档核对用的只读视图
        public static IReadOnlyList<string> DiscountableMaterials
        {
            get { return WoodStoneMaterials; }
        }

        public static bool IsWoodOrStoneMaterial(string prefabName)
        {
            if (string.IsNullOrEmpty(prefabName)) return false;
            return WoodStoneSet.Contains(prefabName);
        }

        // 省材折算是「乘法 + 向下取整 + 至少 1」：任何情况下都不允许把材料压到 0（禁止零材白嫖）
        public static int ComputeActualCost(string prefabName, int originalAmount, bool discountActive, float woodStoneScale)
        {
            if (originalAmount <= 0) return 0;
            if (!discountActive || !IsWoodOrStoneMaterial(prefabName)) return originalAmount;

            float scale = ClampScale(woodStoneScale);
            int discounted = (int)Math.Floor(originalAmount * scale);
            return Math.Max(1, discounted);
        }

        public static float ClampScale(float woodStoneScale)
        {
            if (float.IsNaN(woodStoneScale)) return 1f;
            return Math.Clamp(woodStoneScale, 0.1f, 1f);
        }

        // 从 HUD 条目解析「省材」状态：只认 BuildCostScalePct，取最大值（避免 GetStat 求和叠加）。
        // 认任意源键的 buff——W16 本人主动技、队友光环 RPC 透传的 build_cost_scale_pct 都是合法来源。
        // 返回 pct（材料折算百分比，50 = 减半）与剩余秒数；false = 无活跃省材状态。
        public static bool ResolveBuildDiscount(
            IReadOnlyList<StatusHudEntry> entries,
            out float costScalePct,
            out float remainingSeconds)
        {
            costScalePct = 0f;
            remainingSeconds = 0f;
            if (entries == null) return false;

            float bestPct = -1f;
            float bestRemaining = 0f;
            for (int i = 0; i < entries.Count; i++)
            {
                StatusHudEntry e = entries[i];
                if (e == null || e.Stat != StatusStat.BuildCostScalePct) continue;
                if (e.Value <= 0f) continue;
                if (e.Value > bestPct)
                {
                    bestPct = e.Value;
                    bestRemaining = e.RemainingSeconds;
                }
            }

            if (bestPct <= 0f) return false;
            costScalePct = bestPct;
            remainingSeconds = bestRemaining;
            return true;
        }

        // 仅当本次建造处于 W16 省材状态且至少有一项材料确实被减免时，才输出需要写进 ZDO 的实耗表；
        // 非省材建造或无可回收材料（Recover == false）时返回空字典且 shouldRecord = false，保持原版拆毁返还。
        public static Dictionary<string, int> ComputeRecoverableSpent(
            IReadOnlyList<BuildRequirementSnapshot> requirements,
            bool discountActive,
            float woodStoneScale,
            out bool shouldRecord)
        {
            shouldRecord = false;
            var spent = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            if (!discountActive || requirements == null || requirements.Count == 0)
            {
                return spent;
            }

            float scale = ClampScale(woodStoneScale);
            bool anyDiscounted = false;
            for (int i = 0; i < requirements.Count; i++)
            {
                var req = requirements[i];
                if (string.IsNullOrEmpty(req.PrefabName) || req.Amount <= 0) continue;

                int actual = ComputeActualCost(req.PrefabName, req.Amount, true, scale);
                if (actual < req.Amount) anyDiscounted = true;
                if (!req.Recover || actual <= 0) continue;

                int existing;
                if (spent.TryGetValue(req.PrefabName, out existing)) spent[req.PrefabName] = existing + actual;
                else spent[req.PrefabName] = actual;
            }

            shouldRecord = anyDiscounted && spent.Count > 0;
            if (!shouldRecord) spent.Clear();
            return spent;
        }

        // "Stone:2;Wood:1" —— 按键名序数排序，保证同一份材料表永远序列化成同一字符串（ZDO 不会因顺序抖动反复置脏）
        public static string SerializeSpentResources(IEnumerable<KeyValuePair<string, int>> spent)
        {
            if (spent == null) return "";
            var items = new List<KeyValuePair<string, int>>();
            foreach (var kv in spent)
            {
                if (string.IsNullOrEmpty(kv.Key)) continue;
                if (kv.Value <= 0) continue;
                items.Add(kv);
            }
            if (items.Count == 0) return "";

            items.Sort(delegate (KeyValuePair<string, int> a, KeyValuePair<string, int> b)
            {
                return string.CompareOrdinal(a.Key, b.Key);
            });

            var sb = new StringBuilder();
            for (int i = 0; i < items.Count; i++)
            {
                if (sb.Length > 0) sb.Append(';');
                sb.Append(items[i].Key).Append(':').Append(items[i].Value.ToString(CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }

        public static string SerializeSpentResources(IDictionary<string, int> spent)
        {
            if (spent == null) return "";
            return SerializeSpentResources((IEnumerable<KeyValuePair<string, int>>)spent);
        }

        // 解码必须对脏数据零崩溃：坏段直接跳过，宁少返不会多返
        public static Dictionary<string, int> ParseSpentResources(string raw)
        {
            var result = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(raw)) return result;

            var segments = raw.Split(';');
            for (int i = 0; i < segments.Length; i++)
            {
                string seg = segments[i];
                if (string.IsNullOrWhiteSpace(seg)) continue;
                int colon = seg.IndexOf(':');
                if (colon <= 0 || colon >= seg.Length - 1) continue;

                string name = seg.Substring(0, colon).Trim();
                string amountText = seg.Substring(colon + 1).Trim();
                if (name.Length == 0 || amountText.Length == 0) continue;

                int amount;
                if (!int.TryParse(amountText, NumberStyles.Integer, CultureInfo.InvariantCulture, out amount)) continue;
                if (amount <= 0) continue;

                int existing;
                if (result.TryGetValue(name, out existing)) result[name] = existing + amount;
                else result[name] = amount;
            }
            return result;
        }
    }
}
