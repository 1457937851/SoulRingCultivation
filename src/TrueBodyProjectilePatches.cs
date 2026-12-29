using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace DouluoDalu
{
    // M5-11 切片 B：器真身弹道补丁（弹速/射程/穿透）。
    //
    // 数值真源 = TrueBodyProjectileRules + TrueBodyRules.ProjectileSpecFor（Core 纯数学，切片 A）；
    // 宿主补丁不散写任何数字。
    //
    // scope 红线（监工拍板 P4）：仅「本地玩家 + 真身激活 + 武魂武器普攻弹道」三者同时成立才强化。
    //   - 远端弹道：owner != Player.m_localPlayer，Setup postfix 首行即挡；
    //   - 魂技弹道：走 DdPrimitiveProjectile（不继承 Projectile），天然不进本补丁；即便将来魂技复用
    //     vanilla Projectile，其 item 也非 dd_soulbound 武魂武器，同样被挡；
    //   - 非真身：TrueBodyUntil 判定 + ProjectileSpecFor 无档返回 null。
    //
    // 穿透实现：Setup 打标 m_onlyStopOnTerrain=true + m_stayAfterHitDynamic=true（原版已有七成结构，
    // probe B3：角色命中不置 m_didHit/不改 ttl、不销毁，直到撞地形或额度耗尽）；OnHit 按 Character
    // 去重计数（防大怪多 collider 双结算，R3），额度 = PierceTargetCount（共 4 目标，P1），耗尽后
    // 手动销毁。计数状态挂在弹道实例组件 DdProjectilePierce 上（非静态全局，多弹道互不串号）。

    /// <summary>穿透状态组件：挂在被打标弹道实例上，记录剩余额度与真身到期时间。</summary>
    public sealed class DdProjectilePierce : MonoBehaviour
    {
        // 还可命中的角色数（含首个）；初始 = TrueBodyProjectileRules.PierceTargetCount
        public int Remaining;
        // 真身到期时间戳：过期后本弹道停止穿透（R6 尾巴回收）
        public float TrueBodyUntil;
        private readonly HashSet<Character> m_hit = new HashSet<Character>();

        /// <summary>
        /// 登记一次「新角色」命中：返回 true 表示额度耗尽（这是最后一个目标，应销毁）。
        /// 同一 Character 再次命中返回 false（去重，R3）；额度纯数学在 TrueBodyProjectileRules.ConsumePierceTarget。
        /// </summary>
        public bool RegisterHit(Character ch)
        {
            if (ch == null) return false;
            bool isNew = m_hit.Add(ch);
            return TrueBodyProjectileRules.ConsumePierceTarget(ref Remaining, isNew);
        }
    }

    [HarmonyPatch(typeof(Projectile), "Setup")]
    public static class PatchTrueBodyProjectileSetup
    {
        // m_vel 是私有字段（probe B1），用缓存 FieldInfo 读写（仅真身武魂武器弹道会走到写路径）
        private static readonly FieldInfo s_velField = AccessTools.Field(typeof(Projectile), "m_vel");

        static void Postfix(Projectile __instance, Character owner, Vector3 velocity, ItemDrop.ItemData item)
        {
            try
            {
                // —— scope 红线（P4）：本地玩家 + 真身激活 + 武魂武器普攻弹道，三者同时成立才强化 ——
                // 判定收敛到 Core 纯函数（切片 F）：单测锁的是 Core 真源，宿主必须调它而非内联另写一套，
                // 否则会出现「单测绿、生产路径没走到」的虚假保障。
                bool isLocalPlayer = owner != null && owner == Player.m_localPlayer;
                bool isWeaponAttack = item != null && item.m_customData != null
                    && item.m_customData.ContainsKey("dd_soulbound");
                // 远端/怪物弹道不触碰 SoulState（scope 早退零成本）；本地玩家才 Ensure
                var soul = isLocalPlayer ? SoulState.Ensure(owner as Player) : null;
                bool trueBodyActive = soul != null && soul.TrueBodyUntil > 0f && Time.time < soul.TrueBodyUntil;
                if (!TrueBodyProjectileRules.IsLocalPlayerTrueBodyWeaponAttack(isLocalPlayer, trueBodyActive, isWeaponAttack))
                    return;   // 只本地玩家 + 武魂武器普攻 + 真身激活；远端/魂技/原版武器/非真身不动
                var spec = TrueBodyRules.ProjectileSpecFor(soul.SoulId, soul.SoulCategory);
                if (!spec.HasValue) return;   // 非弓/弩/法杖档，无弹道强化

                var s = spec.Value;
                if (s.SpeedMultiplier != 1f && s_velField != null)
                {
                    var vel = (Vector3)s_velField.GetValue(__instance);
                    s_velField.SetValue(__instance, new Vector3(
                        TrueBodyProjectileRules.ApplyVelocity(vel.x),
                        TrueBodyProjectileRules.ApplyVelocity(vel.y),
                        TrueBodyProjectileRules.ApplyVelocity(vel.z))); // 弹速 ×1.2（弓弩，probe P3；真源=Core 纯函数）
                }
                if (s.TtlMultiplier != 1f)
                    __instance.m_ttl = TrueBodyProjectileRules.ApplyTtl(__instance.m_ttl); // 射程 ×1.15（法杖；射程 = ttl × vel）
                if (s.PierceTargetCount > 0)
                {
                    // 穿透打标：角色命中不停、直到撞地形（m_stayAfterHitStatic 保持默认 false）或额度耗尽
                    __instance.m_onlyStopOnTerrain = true;
                    __instance.m_stayAfterHitDynamic = true;
                    var st = __instance.gameObject.AddComponent<DdProjectilePierce>();
                    st.Remaining = s.PierceTargetCount;
                    st.TrueBodyUntil = soul.TrueBodyUntil;
                }
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[TrueBodyProjectile] Setup postfix failed: " + e);
            }
        }
    }

    [HarmonyPatch(typeof(Projectile), "OnHit")]
    public static class PatchTrueBodyProjectileOnHit
    {
        static void Postfix(Projectile __instance, Collider collider)
        {
            try
            {
                if (!__instance.TryGetComponent<DdProjectilePierce>(out var st)) return; // 早退零成本（R5）
                if (Time.time >= st.TrueBodyUntil) { StopNow(__instance); return; }      // 真身过期：本命中即终点（R6）
                if (collider == null) return;
                var go = Projectile.FindHitObject(collider);   // 原版公开解析器（处理 character collider）
                if (go == null) return;
                var ch = go.GetComponent<Character>();
                if (ch == null) return;         // 只有角色消耗穿透额度；地形/静态物由原版 m_stayAfterHitStatic 收尾
                if (!st.RegisterHit(ch)) return; // 同角色去重（R3）
                StopNow(__instance);             // 第 PierceTargetCount 个目标：原版已结算伤害/特效，手动销毁收尾
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[TrueBodyProjectile] OnHit postfix failed: " + e);
            }
        }

        private static void StopNow(Projectile p)
        {
            p.m_stayAfterHitDynamic = false;
            if (ZNetScene.instance != null) ZNetScene.instance.Destroy(p.gameObject);
        }
    }
}
