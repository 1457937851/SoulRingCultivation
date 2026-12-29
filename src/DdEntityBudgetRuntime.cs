using System;
using UnityEngine;

namespace DouluoDalu
{
    // ============================================================================================
    // M8-14c 实体预算宿主：把账本三类计数（DdEntityHandleRuntime.CountByOwner）聚合成快照，
    // 喂给 Core DdEntityBudgetRules 判定。施放前由 SkillSystem.CastSkill 调 AllowsPlannedCast。
    // 计数接口全部是 09/11/13d 已落地的只读接口（本文件零新增账本表，零分配走复用缓冲）。
    // ============================================================================================

    public static class DdEntityBudgetRuntime
    {
        /// <summary>
        /// 施放前预算门（与 10 单消耗/冷却前置门同一层）：计划将新增的实体 + 当前占用 判治理上限。
        /// 通过 = true；超预算 = false 且 <paramref name="detailZh"/> 是人话（OverBudget 提示 + 审计用）。
        /// </summary>
        public static bool AllowsPlannedCast(Player caster, SkillPrimitivePlan plan, out string detailZh)
        {
            detailZh = "";
            if (caster == null || plan == null) return true;   // 判不了就放行（不改旧行为）
            var add = DdEntityBudgetRules.PlannedAdd(plan);
            if (add.IsEmpty)
            {
                // 无实体类计划：仍按「当前占用是否已顶穿单类上限」判（域/陷阱类无预判路径，超了直接拒再放）
                add = new PlannedEntityAdd();
            }
            long uid;
            try
            {
                uid = CoopSyncManager.PeerIdOf(caster);
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[Budget] peer 解析失败（放行）：" + e.Message);
                return true;
            }
            if (uid == 0L) return true; // 本机身份不可解析：不误伤

            var cur = new DdEntityBudgetSnapshot
            {
                Summon = DdEntityHandleRuntime.CountByOwner(uid, DdEntityKind.Summon),
                Zone = DdEntityHandleRuntime.CountByOwner(uid, DdEntityKind.Zone),
                Trap = DdEntityHandleRuntime.CountByOwner(uid, DdEntityKind.Trap),
                Projectile = DdEntityHandleRuntime.CountByOwner(uid, DdEntityKind.Projectile),
            };

            DdEntityKind exceeded;
            var verdict = DdEntityBudgetRules.Allows(cur, SkillGovernanceConfig.Limits(), add, out detailZh, out exceeded);
            return verdict == DdEntityBudgetVerdict.Allowed;
        }
    }
}
