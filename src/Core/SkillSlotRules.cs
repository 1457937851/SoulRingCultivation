using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // 魂技槽位纯规则（M4 工单 08 切片 1）。
    // 第 7 魂技位固定为武魂真身（Type=truebody），普通主动/被动只落 1..MaxSlots 中除 7 以外的空位。
    // 纯 netstandard2.1：不引用 UnityEngine / BepInEx / Harmony / Jotunn，供宿主 SkillSystem 与离线 xUnit 共用。
    // 两套「7」勿混：CSV 的 slot 仅拼主键（_A07/_P07），这里的 TrueBodySlot 是人物魂技位
    // LearnedSkill.Slot 1..MaxSlots（HUD/按键），二者无关。
    public static class SkillSlotRules
    {
        // 人物魂技位总数（LearnedSkill.Slot 1..MaxSlots = HUD/按键）。
        // M8-17 参数化：MaxSlots 由配置注入点 ConfiguredMaxSlots 驱动（宿主绑定 [魂环] 最大魂环数 后与
        // CoopSyncManager.OnConfigSynced 各重算一次，仿 RingCaps 先例），访问器把越界值收敛到 1..9。
        // 出厂默认 9 与 0.99 硬编码逐字一致 → 默认配置下全链路零行为变化。
        // 禁 >9（>9 是 B 档候选，阶段 2/3 与自定义魂技平台咬合，见 spec §10 D7，本单不碰）。
        public const int DefaultMaxSlots = 9;

        // 允许的最小魂技位/魂环数（MaxRings=1 即只剩第 1 环可吸，第 7 环真身不可达）
        public const int MinMaxSlots = 1;

        // 配置注入点：宿主解析 [魂环] 最大魂环数 后写入；null 语义由值域收敛承担（任何越界值都收敛回 1..9）。
        public static int ConfiguredMaxSlots = DefaultMaxSlots;

        // 有效魂技位总数（越界收敛访问器，全仓唯一读配置口径）。
        public static int MaxSlots { get { return ClampMaxSlots(ConfiguredMaxSlots); } }

        // 越界收敛纯函数：<1 收敛到 1，>9 收敛到 9（禁 >9）。xUnit 直接测本函数，不碰共享静态。
        public static int ClampMaxSlots(int configured)
        {
            if (configured < MinMaxSlots) return MinMaxSlots;
            if (configured > DefaultMaxSlots) return DefaultMaxSlots;
            return configured;
        }

        // M8-17 G1：UI 槽位数组是构建期定长（启动时的 MaxSlots），刷新循环每帧读的是活动 MaxSlots。
        // 联机同步 shrink（活动 < 构建）时多余格需隐藏不残留；grow（活动 > 构建）时循环不得越界。
        // 本函数给出「刷新循环实际渲染的槽数上界」= min(活动 MaxSlots, 构建数组长度)；Unity 层统一消费。
        public static int RenderableSlots(int builtSlots)
        {
            return Math.Min(MaxSlots, Math.Max(0, builtSlots));
        }

        // 武魂真身固定占用的人物魂技位（不随 MaxSlots 参数化：真身永远只在第 7 环授予；
        // MaxSlots < 7 时吸收闸挡住第 7 环，真身自然不可达，由宿主告警 + 文档注明）
        public const int TrueBodySlot = 7;
        // 真身作为槽内条目的固定标记：Type 与 SkillId 均为该常量，不在四表 CSV 池内
        public const string TrueBodyType = "truebody";
        public const string TrueBodySkillId = "truebody";
        public const string TrueBodyName = "武魂真身";

        // 该槽位是否保留给真身（普通技能不得占用）
        public static bool IsReservedSlot(int slot)
        {
            return slot == TrueBodySlot;
        }

        // 某条技能记录是否是真身条目
        public static bool IsTrueBody(SkillRefRecord r)
        {
            return r != null && r.Type == TrueBodyType;
        }

        // 第 7 魂技位上的真身条目判定（Cast 施放分流与 HUD 真身态共用的唯一真源；Type 用 Ordinal 严判）。
        // 只认「恰在 slot7 且 Type=truebody」，普通主动/被动哪怕落在 slot7 也不走真身分支。
        public static bool IsTrueBodySlot(int slot, string type)
        {
            return IsReservedSlot(slot) && string.Equals(type, TrueBodyType, StringComparison.Ordinal);
        }

        // 第 7 环固定授真身：仅当「恰在第 7 环」且「尚无真身条目」时返回 true。
        // 环数由调用方 SoulRing.AbsorbYear 在 Rings.Add 之后传入（第 7 环时 = 7）。
        // M8-17：MaxSlots < 7 时第 7 环被吸收闸挡住，ringsAbsorbed 到不了 7 → 真身不可达（不回真身位即不超界）。
        public static bool ShouldGrantTrueBody(int ringsAbsorbed, bool hasTrueBody)
        {
            return ringsAbsorbed == TrueBodySlot && !hasTrueBody;
        }

        // 真身自愈判据（单4 §5.1，全仓唯一口径）：已达第 7 环 && 真身位落在有效槽位域内 && 尚无真身 && 魂技位未满。
        // 与 ShouldGrantTrueBody 的区别：那个是「授予时点」闸（恰在第 7 环那一刻），本函数是「事后自愈」闸
        // （第 8/9 环才发现真身丢了也补，迁移档/异常档/洗练后都靠它收回真身）。
        // 「满位不补」对齐的是 D3「未修后的现状」——D3 记债的内容是「满位不改动玩家已学技能」，
        // 于是满位时本函数自然返回 false（宁可缺真身也不悄悄删技能）；这不是拍板原文里的独立条款，勿引成「拍板要求满位不补授」。
        // 纯函数（maxSlots / learnedCount 显式入参，不读共享静态）便于 xUnit 真值表；宿主统一传 SkillSlotRules.MaxSlots。
        public static bool ShouldEnsureTrueBody(int ringsAbsorbed, int maxSlots, bool hasTrueBody, int learnedCount)
        {
            return ringsAbsorbed >= TrueBodySlot
                && TrueBodySlot <= maxSlots
                && !hasTrueBody
                && learnedCount < maxSlots;
        }

        // 序号（Order）唯一口径：已有序号最大值 + 1（空集 → 1）。
        // 全仓需要「已有序号最大值 + 1」的 6 个地点全部经本函数，宿主层不再各写一份 max 循环：
        //   ① 正常授予 SkillSystem.GrantFromRingCore  ② Reroll 补发 SkillSystem.ApplyGrant
        //   ③ 直授 SkillSystem.LearnSpecific          ④⑤ 读档自愈 SkillSystem.EnsureTrueBody（补授 + 序号订正）
        //   ⑥ 迁移补授 MigrateSlot7
        // （单4 §1.5-8 的「魂技0」标题就是各写漏写留下的；单4 回炉把 ②③ 两处本地循环也收进来了。）
        public static int NextOrder(IReadOnlyCollection<int> existingOrders)
        {
            int max = 0;
            if (existingOrders != null)
            {
                foreach (int o in existingOrders) if (o > max) max = o;
            }
            return max + 1;
        }

        // 年限回退索引的唯一口径（宿主 SkillSystem.EffectiveRingYear 在 RingYear==0 时调用）。
        // 返回 1 起的「环序号」，调用方拿它去索引 soul.Rings[序号-1]；0 = 无法回退（未关联魂环）。
        // 真身恒由第 7 环授予 → 无论 Order/Slot 被记成什么，一律回退第 7 环（不看 Order）。
        // 为什么不能走 Order：迁移补授的真身 Order = max+1，8/9 环档是 9/10（读档归一后可能落到 9），
        // 按 Order 索引会取到第 8/9 环年份、或越界得 0 —— 真身年份就这么错了。
        // 普通技能仍按获得顺序（Order）回退，旧档无 Order 时退槽位（0.99 既有口径，不改）。
        public static int RingYearFallbackOrder(string type, int order, int slot)
        {
            if (string.Equals(type, TrueBodyType, StringComparison.Ordinal)) return TrueBodySlot;
            int o = order > 0 ? order : slot;
            return o > 0 ? o : 0;
        }

        // 找第一个空闲普通槽（1..9 跳过 7）；无空位返回 0。
        public static int FirstFreeNormalSlot(Func<int, bool> slotUsed)
        {
            if (slotUsed == null) return 1;
            for (int slot = 1; slot <= MaxSlots; slot++)
            {
                if (IsReservedSlot(slot)) continue;
                if (!slotUsed(slot)) return slot;
            }
            return 0;
        }

        // 构造一条真身条目（Slot 固定为 7；Order/RingYear 由调用方补）
        public static SkillRefRecord NewTrueBodyRecord(string wuhunId)
        {
            return new SkillRefRecord
            {
                WuhunId = wuhunId ?? "",
                SkillId = TrueBodySkillId,
                Name = TrueBodyName,
                Type = TrueBodyType,
                Slot = TrueBodySlot,
                Order = 0,
                RingYear = 0,
                Element = "",
                AffixCount = 1,
                Prefix = ""
            };
        }

        // 读档槽位压紧：普通技能依次落 1..MaxSlots 中除 7 以外的紧凑槽位，真身固定 slot7。
        // 输入须为「已按 Slot 升序」的序列（与 SkillSystem.NormalizeLearned 的排序口径一致），
        // 返回与输入等长的「新槽位」数组；普通技能数超过 MaxSlots 容量（不应出现）时保留原槽位以免写入非法值。
        public static int[] NormalizeSlotAssignments(int[] sortedSlots, bool[] isTrueBody)
        {
            int n = sortedSlots == null ? 0 : sortedSlots.Length;
            var result = new int[n];
            int nextNormal = 1;
            for (int i = 0; i < n; i++)
            {
                if (isTrueBody != null && i < isTrueBody.Length && isTrueBody[i])
                {
                    result[i] = TrueBodySlot;
                    continue;
                }
                while (nextNormal == TrueBodySlot) nextNormal++;
                if (nextNormal > MaxSlots)
                {
                    result[i] = sortedSlots[i];
                    continue;
                }
                result[i] = nextNormal;
                nextNormal++;
            }
            return result;
        }

        // 记录序号视图（NextOrder 的入参）：不复用 LINQ，保持 netstandard2.1 纯核心零依赖口径。
        public static List<int> OrdersOf(IReadOnlyList<SkillRefRecord> records)
        {
            var orders = new List<int>();
            if (records == null) return orders;
            for (int i = 0; i < records.Count; i++)
            {
                if (records[i] != null) orders.Add(records[i].Order);
            }
            return orders;
        }

        // v2 → v3 存档迁移结果
        public sealed class Slot7MigrationResult
        {
            public List<SkillRefRecord> Skills = new List<SkillRefRecord>();
            public bool Changed;
            // 9/9 无空位时，slot7 普通技能被退还为未学（绝不静默丢，由上层提示）
            public bool Refunded;
            public SkillRefRecord RefundedSkill;
        }

        /// <summary>
        /// v2 → v3 迁移纯函数：把 slot7 的普通技能挪到第一个空位（跳过 7），
        /// 且当 <paramref name="ringsAbsorbed"/> &gt;= 7 且尚无真身时补授真身到 slot7。
        /// 9/9 无空位时退还（丢弃）该 slot7 普通技能并置 <see cref="Slot7MigrationResult.Refunded"/>。
        /// </summary>
        public static Slot7MigrationResult MigrateSlot7(IReadOnlyList<SkillRefRecord> skills, int ringsAbsorbed, string wuhunId)
        {
            var result = new Slot7MigrationResult();
            var used = new HashSet<int>();
            var deferred = new List<SkillRefRecord>();

            if (skills != null)
            {
                for (int i = 0; i < skills.Count; i++)
                {
                    var r = skills[i];
                    if (r == null) continue;
                    // slot7 上的普通技能先摘出，待后面挪空位
                    if (r.Slot == TrueBodySlot && !IsTrueBody(r))
                    {
                        deferred.Add(r);
                        continue;
                    }
                    result.Skills.Add(r);
                    if (r.Slot >= 1 && r.Slot <= MaxSlots) used.Add(r.Slot);
                }
            }

            if (deferred.Count > 0) result.Changed = true;

            bool hasTrueBody = false;
            for (int i = 0; i < result.Skills.Count; i++)
            {
                if (IsTrueBody(result.Skills[i])) { hasTrueBody = true; break; }
            }

            // 已达第 7 环（含更老的第 8/9 环存档）且缺真身 → 补授真身到 slot7。
            // 判据走 ShouldEnsureTrueBody（与读档自愈/授予后自愈同一函数，单4 §5.1 禁两处各写）：
            // slot7 上的普通技能此刻已被摘到 deferred，所以 9/9 满位档这里 learnedCount = 8 < 9 仍会补授，
            // 随后 deferred 走退还通道（满 9 退还行为原样保持）。
            // M8-17：MaxSlots < 7 时真身位本身超出有效槽位域，迁移也不补授（真身不可达语义与吸收闸一致）。
            if (ShouldEnsureTrueBody(ringsAbsorbed, MaxSlots, hasTrueBody, result.Skills.Count))
            {
                var tb = NewTrueBodyRecord(wuhunId);
                // 序号与正常授予同口径（max+1，取全部入参记录的最大序号）：Order=0 会让悬停标题显示成「魂技0」（单4 §1.5-8）。
                // 取 skills 而非 result.Skills：本次被摘到 deferred 的技能仍有自己的序号，避免补授序号与它撞车。
                tb.Order = NextOrder(OrdersOf(skills));
                result.Skills.Add(tb);
                used.Add(TrueBodySlot);
                result.Changed = true;
            }

            for (int i = 0; i < deferred.Count; i++)
            {
                int free = FirstFreeNormalSlot(s => used.Contains(s));
                if (free == 0)
                {
                    result.Refunded = true;
                    if (result.RefundedSkill == null) result.RefundedSkill = deferred[i];
                    continue;
                }
                var r = deferred[i];
                r.Slot = free;
                result.Skills.Add(r);
                used.Add(free);
            }

            return result;
        }
    }
}
