using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // 可视化成长路线 · B1（2026-12-23）授予决策纯函数（纯核心层）。
    // 规格真源：.scratch/mp-growth-route/spec.md §3.2 / §5.2。
    //
    // 优先级：路线 > 必定环 fixed_ring > 招牌 > 随机（spec §3.3 / §5.2）。
    // 本文件只回答「路线这一环命中谁 / 为什么没命中」；命中后由宿主 SkillSystem 直授并 return
    // （不掷随机、不改定义、路线槽不自动清空）。
    //
    // 判定顺序固定、可穷举单测（spec §3.2）：
    //   1) 无路线（routeWuhunId 空）⇒ NoRoute；路线属于别的武魂 ⇒ WrongWuhun（当无路线处理）；
    //   2) 环序钳到 1..9（SkillGrantRules.EffectiveRingOrder）；== 7 ⇒ ReservedSlot；
    //   3) 路线该槽为空 ⇒ EmptySlot；
    //   4) 在池里按 SkillId Ordinal 精确找第一条；未命中 ⇒ SkillNotFound；
    //   5) 已学会 ⇒ AlreadyLearned（不允许重复授予）；
    //   6) !SkillGrantRules.MeetsMinYear(entry, ringYear) ⇒ MinYearUnmet（吃玩家实际吸到的环年）；
    //   7) 通过 ⇒ Entry / None。
    //
    // 不参与路线命中判定的字段（锁死当前口径）：VariantGroup（同组可排多槽，Q9 + 补充提示见 PickRules）、
    // Weight（直授不掷骰）、MinRing（只约束随机池，AllowsRing 注释 D5）、AcquireMode（是否进可选池见 PickRules）。
    // 零 Unity / BepInEx 依赖；零 catch；纯静态无状态。
    // ============================================================================================

    /// <summary>路线命中失败原因（既用于游戏内日志，也用于主面板 / 选技界面灰字原因）。</summary>
    public enum GrowthRouteMiss
    {
        /// <summary>命中（Entry 非空）。</summary>
        None = 0,
        /// <summary>无路线（routeWuhunId 为空）。</summary>
        NoRoute = 1,
        /// <summary>路线属于别的武魂（routeWuhunId ≠ currentWuhunId）；按无路线处理。</summary>
        WrongWuhun = 2,
        /// <summary>路线该槽为空（走原规则）。</summary>
        EmptySlot = 3,
        /// <summary>第 7 环固定为武魂真身，路线不参与。</summary>
        ReservedSlot = 4,
        /// <summary>路线里的技能在本武魂授予池里找不到（定义被删 / 属别武魂 / 被 owner 规则挡 / 共享未展开）。</summary>
        SkillNotFound = 5,
        /// <summary>该技能已学会（不允许重复授予）。</summary>
        AlreadyLearned = 6,
        /// <summary>玩家实际吸到的环年没达到技能最低年份门槛。</summary>
        MinYearUnmet = 7
    }

    /// <summary>路线授予决策结果（纯值）。</summary>
    public readonly struct GrowthRouteGrantDecision
    {
        public readonly GrowthRouteMiss Miss;
        /// <summary>命中时为被授条目；未命中为 null。</summary>
        public readonly SkillGrantEntry Entry;

        public GrowthRouteGrantDecision(GrowthRouteMiss miss, SkillGrantEntry entry)
        {
            Miss = miss;
            Entry = entry;
        }

        /// <summary>是否命中（Entry 非空且 Miss == None）。</summary>
        public bool IsHit
        {
            get { return Miss == GrowthRouteMiss.None && Entry != null; }
        }
    }

    public static class GrowthRouteGrantRules
    {
        /// <summary>路线授予决策（判定顺序见文件头；纯函数、不抛、零副作用）。</summary>
        /// <param name="routeWuhunId">路线所属武魂（空 = 无路线）。</param>
        /// <param name="routeSlots">1..9 槽 → skillId（下标 = 槽号，空串 = 空槽；null/短数组按空槽处理）。</param>
        /// <param name="currentWuhunId">玩家当前武魂（soul.SoulId）。</param>
        /// <param name="ringOrder">本次吸收环序（第 N 环 → 路线第 N 槽）。</param>
        /// <param name="ringYear">玩家本次实际吸到的环年（喂 MeetsMinYear）。</param>
        /// <param name="entries">本武魂授予池（官方 + 自定义，已按 owner 过滤）。</param>
        /// <param name="isLearned">已学判定（宿主注入；null 视为全未学）。</param>
        public static GrowthRouteGrantDecision Decide(
            string routeWuhunId,
            string[] routeSlots,
            string currentWuhunId,
            int ringOrder,
            int ringYear,
            IReadOnlyList<SkillGrantEntry> entries,
            Func<SkillGrantEntry, bool> isLearned)
        {
            if (string.IsNullOrEmpty(routeWuhunId)) return new GrowthRouteGrantDecision(GrowthRouteMiss.NoRoute, null);
            if (!string.Equals(routeWuhunId, currentWuhunId ?? "", StringComparison.Ordinal))
                return new GrowthRouteGrantDecision(GrowthRouteMiss.WrongWuhun, null);

            int ring = SkillGrantRules.EffectiveRingOrder(ringOrder);
            if (ring == SkillSlotRules.TrueBodySlot) return new GrowthRouteGrantDecision(GrowthRouteMiss.ReservedSlot, null);

            string skillId = GrowthRouteRules.GetSlot(routeSlots, ring);
            if (string.IsNullOrEmpty(skillId)) return new GrowthRouteGrantDecision(GrowthRouteMiss.EmptySlot, null);

            SkillGrantEntry entry = FindEntryById(entries, skillId);
            if (entry == null) return new GrowthRouteGrantDecision(GrowthRouteMiss.SkillNotFound, null);

            if (isLearned != null && isLearned(entry))
                return new GrowthRouteGrantDecision(GrowthRouteMiss.AlreadyLearned, null);

            if (!SkillGrantRules.MeetsMinYear(entry, ringYear))
                return new GrowthRouteGrantDecision(GrowthRouteMiss.MinYearUnmet, null);

            return new GrowthRouteGrantDecision(GrowthRouteMiss.None, entry);
        }

        /// <summary>在池里按 SkillId Ordinal 精确找第一条（未命中 / 池 null ⇒ null）。</summary>
        public static SkillGrantEntry FindEntryById(IReadOnlyList<SkillGrantEntry> entries, string skillId)
        {
            if (entries == null || string.IsNullOrEmpty(skillId)) return null;
            for (int i = 0; i < entries.Count; i++)
            {
                SkillGrantEntry e = entries[i];
                if (e != null && string.Equals(e.SkillId ?? "", skillId, StringComparison.Ordinal)) return e;
            }
            return null;
        }

        /// <summary>
        /// 宿主是否应对该失败原因打 AuditWarn（spec §3.3）：
        /// NoRoute / EmptySlot / WrongWuhun 属正常「没排路线」⇒ 不告警；其余失败不静默。
        /// </summary>
        public static bool IsAuditWarn(GrowthRouteMiss miss)
        {
            return miss != GrowthRouteMiss.None
                && miss != GrowthRouteMiss.NoRoute
                && miss != GrowthRouteMiss.EmptySlot
                && miss != GrowthRouteMiss.WrongWuhun;
        }

        /// <summary>
        /// B5 · M1（2026-12-23）：招牌名额豁免集 = 必定环 fixedSkillIds ∪ 路线已安排的非空槽 skillId。
        /// <para>理由：<see cref="SkillGrantRules.NeedsSignature"/> 的规则是「已学主动里只要有一个不在豁免集里 ⇒
        /// 招牌名额已兑现」——必定环直授的主动技靠 fixedSkillIds 豁免（招牌顺延到下一个随机主动位），
        /// 路线直授的主动技若不并进来就会像普通主动一样把武魂招牌名额永久吃掉。两者同口径即本函数。</para>
        /// <para>routeSlots 为 null / 空 / 无可用槽（无路线、applyRoute=false）⇒ 返回与 fixedSkillIds 等内容的清单
        /// （无路线时基线逐位不变）。不修改入参（返回新清单）。</para>
        /// </summary>
        public static List<string> SignatureExemptIds(ICollection<string> fixedSkillIds, string[] routeSlots)
        {
            var ids = new List<string>();
            if (fixedSkillIds != null)
            {
                foreach (string id in fixedSkillIds) ids.Add(id ?? "");
            }
            if (routeSlots != null)
            {
                for (int slot = 1; slot <= GrowthRouteRules.SlotCount && slot < routeSlots.Length; slot++)
                {
                    if (!GrowthRouteRules.IsRouteSlot(slot)) continue;
                    string id = routeSlots[slot];
                    if (!string.IsNullOrEmpty(id)) ids.Add(id);
                }
            }
            return ids;
        }

        /// <summary>失败原因中文短语单源（日志 / 面板灰字复用；命中返回空串）。</summary>
        public static string MissTextZh(GrowthRouteMiss miss)
        {
            switch (miss)
            {
                case GrowthRouteMiss.NoRoute: return "无路线";
                case GrowthRouteMiss.WrongWuhun: return "路线属于别的武魂";
                case GrowthRouteMiss.EmptySlot: return "路线该槽为空";
                case GrowthRouteMiss.ReservedSlot: return "第 7 魂技固定为武魂真身";
                case GrowthRouteMiss.SkillNotFound: return "技能定义已不存在";
                case GrowthRouteMiss.AlreadyLearned: return "技能已学会";
                case GrowthRouteMiss.MinYearUnmet: return "最低年份未达到";
                default: return "";
            }
        }
    }
}
