using System;
using System.Collections.Generic;
using UnityEngine;

namespace DouluoDalu
{
    // 魂技通用造伤工具（工单 12 自 SkillCustom 迁出）：
    // DamageAt（两重载）/ PowerStrike 是 20 定制技并轨 V2 后仍然存活的公共宿主层工具，
    // 由 CombatPatches / SkillProjectiles / SkillSpecialHooks（死志护印反爆）/
    // TraversalRuntime（破土击飞 / 凌空砸震）等现网路径调用。
    // 全部命中均经 SkillHitScope 显式放行，并走唯一元素添头模型（CombatDamageApplier）。
    public static class SkillCombatHelpers
    {
        // 场景级球形造伤：逐目标写入 HitData 并施加元素异常状态；可选击退（stagger）与逐目标回调（如挂易伤/减速）
        private static int DamageAround(Player player, Vector3 center, float radius, SkillDamageResult dmg, bool stagger, Action<Character> onHit = null, bool requireLos = true)
        {
            int hits = 0;
            var snapshot = new List<Character>(Character.GetAllCharacters());
            using (SkillHitScope.Enter())
            {
                for (int i = 0; i < snapshot.Count; i++)
                {
                    var c = snapshot[i];
                    if (c == null || c is Player || c.IsDead()) continue;
                    // 收口片：范围判据与衰减因子同用水平距离（与选敌几何同口径），
                    // 消除「三维算进范围、水平算衰减到边缘」的口径缝隙（斜坡高低差大时差半档）。
                    float rx = c.transform.position.x - center.x;
                    float rz = c.transform.position.z - center.z;
                    if (Mathf.Sqrt(rx * rx + rz * rz) > radius) continue;
                    if (requireLos && !CanSee(player, c)) continue;

                    var hit = new HitData();
                    // R3a2：`falloff` 键机制已删（G3 范围衰减整删）⇒ 本路径恒全额写入（逐字段等价旧行为）。
                    CombatDamageApplier.WriteDamage(hit, dmg);
                    hit.m_point = c.transform.position + Vector3.up * 1.2f;
                    hit.m_dir = (c.transform.position - center).normalized;
                    hit.m_hitType = HitData.HitType.PlayerHit;
                    hit.m_skill = Skills.SkillType.ElementalMagic;
                    hit.SetAttacker(player);
                    c.Damage(hit);
                    CombatDamageApplier.ApplyElementStatus(c, dmg.ElementType);
                    if (stagger) TryStagger(c, player);
                    if (onHit != null) onHit(c);
                    hits++;
                }
            }
            return hits;
        }

        // 视线判定：从玩家眼睛到目标胸口做地形/静态遮挡 Linecast；判定失败（组件缺失等）一律按可见处理
        private static bool CanSee(Player player, Character c)
        {
            try
            {
                var view = player.m_eye != null ? player.m_eye : null;
                if (view == null) return true;
                Vector3 from = player.transform.position + Vector3.up * 1.5f;
                Vector3 to = c.transform.position + Vector3.up * 1.2f;
                RaycastHit hit;
                if (Physics.Linecast(from, to, out hit, LayerMask.GetMask("terrain", "static_solid", "piece")))
                {
                    if (hit.collider != null && hit.collider.GetComponentInParent<Character>() != null) return true;
                    float a = Vector3.Distance(from, to);
                    float b = Vector3.Distance(from, hit.point);
                    if (b < a - 0.6f) return false;
                }
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[CombatHelpers] CanSee failed: " + e.Message);
            }
            return true;
        }

        private static void TryStagger(Character c, Player player)
        {
            try
            {
                Vector3 dir = (c.transform.position - player.transform.position).normalized;
                c.Stagger(dir);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[CombatHelpers] TryStagger failed: " + e.Message);
            }
        }

        // 范围造伤（不看视线，适用于破土/砸地等封闭地形内命中）
        public static int DamageAt(Player player, Vector3 center, float radius, SkillDamageResult dmg, bool stagger, Action<Character> onHit = null)
        {
            return DamageAround(player, center, radius, dmg, stagger, onHit, requireLos: false);
        }

        /// <summary>
        /// C 波 · S4 · C3（伤害重定向）：对**已选好的目标列表**逐只结算同一份伤害（每只各吃全额）。
        ///
        /// <para><b>为什么需要它而不是直接用 <see cref="DamageAround"/>：</b>重定向的目标集是「半径内按距离升序取前 N 只」
        /// （选敌与截断已在 <see cref="DamageRedirectRuntime"/> 完成），不是「球内全部」。
        /// 硬拿球形重载去表达，就只能把半径缩到恰好函住第 N 只（几何上不成立），或者再写一份球形判定（第二份选敌口径）。</para>
        ///
        /// <para><b>零第二份伤害公式</b>：逐目标做的事与 <c>DamageAround</c> 完全同源 ——
        /// 同一个 <see cref="CombatDamageApplier.WriteDamage(HitData, SkillDamageResult)"/>、同一套 HitData 字段、
        /// 同一个 <see cref="SkillHitScope.Enter"/> 显式放行、同一个元素异常与踉跄工具。
        /// 唯一差别是「没有半径过滤，也没衰减因子」（目标已选好 ⇒ 每只都是全额）。</para>
        ///
        /// <para><b>源码锁</b>：<c>tests/DamageRedirectLockTests</c> 钉住「本方法内 <c>SkillHitScope.Enter()</c> 恰 1 处」
        /// —— 漏了它 ⇒ 转出去的伤害会被原版平砍压制窗吃掉（表现为怪不掉血且不报错）。</para>
        /// </summary>
        /// <param name="targets">已选好且已按距离排好的目标（本方法不再排序、不再截断）。</param>
        /// <param name="perTargetDmg">每只各吃的一份（吃满口径下 = 总量 × ratio，**不是均分后的值**）。</param>
        /// <returns>真正结算到的目标数（跳过空/已死/玩家后的实测值）。</returns>
        public static int DamageEach(Player player, IReadOnlyList<Character> targets, SkillDamageResult perTargetDmg, bool stagger)
        {
            if (player == null || targets == null || targets.Count == 0) return 0;
            int hits = 0;
            using (SkillHitScope.Enter())
            {
                for (int i = 0; i < targets.Count; i++)
                {
                    var c = targets[i];
                    if (c == null || c is Player || c.IsDead()) continue;
                    var hit = new HitData();
                    CombatDamageApplier.WriteDamage(hit, perTargetDmg);
                    hit.m_point = c.transform.position + Vector3.up * 1.2f;
                    hit.m_dir = (c.transform.position - player.transform.position).normalized;
                    hit.m_hitType = HitData.HitType.PlayerHit;
                    hit.m_skill = Skills.SkillType.ElementalMagic;
                    hit.SetAttacker(player);
                    c.Damage(hit);
                    CombatDamageApplier.ApplyElementStatus(c, perTargetDmg.ElementType);
                    if (stagger) TryStagger(c, player);
                    hits++;
                }
            }
            return hits;
        }

        // 原始数值重载：按 primaryOrElement 区分「元素变异」与「主伤害类型」两条 SkillDamageResult 构造路径
        public static int DamageAt(Player player, Vector3 center, float radius, float rawDamage, string primaryOrElement, bool stagger)
        {
            string norm = (primaryOrElement ?? "").Trim().ToLowerInvariant();
            bool isElem = norm == "fire" || norm == "frost" || norm == "lightning" || norm == "poison";
            var res = isElem
                ? new SkillDamageResult(rawDamage, "damage", rawDamage * ((DouluoPlugin.CfgElementBonusPct != null ? Mathf.Max(0f, DouluoPlugin.CfgElementBonusPct.Value) : 20f) / 100f), norm)
                : new SkillDamageResult(rawDamage, SkillDamageCalculator.NormalizePrimaryType(norm), 0f, "");
            return DamageAround(player, center, radius, res, stagger, requireLos: false);
        }

        // 高击退/高踉跄的一击（死志护印反爆、破土击飞）
        public static int PowerStrike(Player player, Vector3 center, float radius, SkillDamageResult dmg, float pushForce, float staggerMul, Action<Character> onHit = null)
        {
            int hits = 0;
            var snapshot = new List<Character>(Character.GetAllCharacters());
            using (SkillHitScope.Enter())
            {
                for (int i = 0; i < snapshot.Count; i++)
                {
                    var c = snapshot[i];
                    if (c == null || c is Player || c.IsDead()) continue;
                    if (Vector3.Distance(c.transform.position, center) > radius) continue;
                    var hit = new HitData();
                    CombatDamageApplier.WriteDamage(hit, dmg);
                    hit.m_point = c.transform.position + Vector3.up * 1.2f;
                    hit.m_dir = (c.transform.position - center).normalized;
                    hit.m_pushForce = pushForce;
                    hit.m_staggerMultiplier = staggerMul;
                    hit.m_hitType = HitData.HitType.PlayerHit;
                    hit.SetAttacker(player);
                    c.Damage(hit);
                    CombatDamageApplier.ApplyElementStatus(c, dmg.ElementType);
                    TryStagger(c, player);
                    if (onHit != null) onHit(c);
                    hits++;
                }
            }
            return hits;
        }
    }
}
