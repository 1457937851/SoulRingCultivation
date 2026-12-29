using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace DouluoDalu
{
    // ============================================================================================
    // P2 小机制片 B ①：瞄准型赋能的**原版弹道追踪**（`empower.homing` 的唯一宿主消费点）。
    //
    // 为什么需要这一层：`homing` 在库里一直是**纯弹道键**（`SkillProjectileExtras.Homing`），只被
    // 技能弹道 `DdPrimitiveProjectile` 消费 —— 而「接下来 N 次射击自动追踪」说的不是技能弹道，
    // 是**玩家手里的弓/弩射出的原版箭**。原版 `Projectile` 没有追踪字段（反射实证：81 个公开字段里
    // 无 homing/steering），所以只能在发射瞬间给弹体挂一个逐帧转向组件。
    //
    // 判据链（全部转调 Core，本文件零第二份窗口/过滤/钳制）：
    //   `Projectile.Setup` Postfix → 只认**本地玩家**射出的弹（owner == Player.m_localPlayer）
    //   → `SkillEmpowerRuntime.ResolveProjectileHoming`（活跃窗口 × 武器过滤 × 取最大速率，**只读不扣次**）
    //   → > 0 才挂 `DdProjectileHoming`。
    //
    // 三条纪律：
    //   ① **不扣次**：次数核销仍只在命中时走 `SkillEmpowerRuntime.TryConsume`（唯一扣次点）。追踪是
    //      「开窗期间每发弹都带」的弹道标记；空射不扣次与既有 empower 计数口径一致（赋能本来就按命中计）。
    //   ② **只碰本地玩家的弹**：远端玩家/怪物/召唤体的弹道零变化（多人下各自结算自己的窗口）。
    //   ③ **零新 ZDO / 零新 RPC**：纯本地组件，弹体销毁即消失；转向只改 `Projectile.m_vel`（原版私有字段，
    //      反射缓存单源，与 `PatchTrueBodyProjectileSetup` 同一写法）。
    //
    // 缺省契约：没有任何活跃窗口 / homing=0 / 非本地玩家 ⇒ 首行早退，原版弹道逐位旧行为。
    // ============================================================================================

    /// <summary>
    /// 原版弹体追踪组件（挂在 `Projectile` 实例上；弹体销毁即随之销毁）。
    ///
    /// 转向数学与技能弹道 `DdPrimitiveProjectile.SteerTowardNearestEnemy` 同口径：
    /// 向最近敌对目标（胸口 +1.1m）按 **速率上限** 旋转当前速度方向、**保持速率不变**；
    /// 搜索半径单源 <see cref="SkillProjectileExtras.HomingSearchRadius"/>。
    /// 找不到目标 / 速度已归零 / 反射字段缺失 ⇒ 本帧不转向（绝不清零速度、绝不发 NaN）。
    /// </summary>
    public sealed class DdProjectileHoming : MonoBehaviour
    {
        /// <summary>`Projectile.m_vel`（私有字段；与真身弹道补丁同一反射口径，缓存一次）。</summary>
        private static readonly FieldInfo s_velField = AccessTools.Field(typeof(Projectile), "m_vel");

        private Projectile m_projectile;
        private Character m_shooter;
        private float m_degPerSec;
        private float m_targetLift = 1.1f;

        /// <summary>挂载即初始化：<paramref name="degPerSec"/> 已由 Core 钳在 [0, 720]。</summary>
        public void Init(Character shooter, float degPerSec)
        {
            m_shooter = shooter;
            m_degPerSec = Mathf.Max(0f, degPerSec);
            m_projectile = GetComponent<Projectile>();
        }

        private void FixedUpdate()
        {
            if (m_degPerSec <= 0f || m_projectile == null || m_shooter == null || s_velField == null) return;
            try
            {
                var vel = (Vector3)s_velField.GetValue(m_projectile);
                float speed = vel.magnitude;
                if (speed < 0.01f) return;   // 已停住（命中/插地）：不再转向，交原版收尾
                Character target = FindNearestHostile();
                if (target == null) return;
                Vector3 to = target.transform.position + Vector3.up * m_targetLift - transform.position;
                if (to.sqrMagnitude < 1e-4f) return;
                Vector3 next = Vector3.RotateTowards(vel, to, m_degPerSec * Mathf.Deg2Rad * Time.fixedDeltaTime, 0f);
                if (next.sqrMagnitude < 1e-4f) return;
                s_velField.SetValue(m_projectile, next.normalized * speed);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[EmpowerHoming] steer failed: " + e.Message);
                m_degPerSec = 0f;   // 一次失败即停手：不在热路径逐帧刷日志
            }
        }

        /// <summary>最近敌对目标（按距弹体平方距离；半径单源，口径与技能弹道同一条）。</summary>
        private Character FindNearestHostile()
        {
            var all = Character.GetAllCharacters();
            if (all == null) return null;
            Character best = null;
            float bestSq = SkillProjectileExtras.HomingSearchRadius * SkillProjectileExtras.HomingSearchRadius;
            Vector3 self = transform.position;
            for (int i = 0; i < all.Count; i++)
            {
                Character c = all[i];
                if (c == null || c.IsDead()) continue;
                if (!SkillTargetSnapshot.IsHostileEnemy(m_shooter, c)) continue;
                float sq = (c.transform.position - self).sqrMagnitude;
                if (sq >= bestSq) continue;
                bestSq = sq;
                best = c;
            }
            return best;
        }
    }

    /// <summary>
    /// `Projectile.Setup` Postfix：本地玩家射出的弹体，若开窗期内带追踪通道 ⇒ 挂
    /// <see cref="DdProjectileHoming"/>。判据/速率全部来自 Core（`SkillEmpowerRuntime.ResolveProjectileHoming`）。
    /// </summary>
    [HarmonyPatch(typeof(Projectile), "Setup")]
    public static class PatchEmpowerHomingSetup
    {
        static void Postfix(Projectile __instance, Character owner, ItemDrop.ItemData item)
        {
            if (__instance == null || owner == null || item == null) return;
            // 只碰本地玩家的弹（远端/怪物弹道零变化）
            if (owner != Player.m_localPlayer) return;
            try
            {
                // 已挂过（同一实例重复 Setup）⇒ 不叠第二个组件（叠了会按两倍速率转）
                if (__instance.GetComponent<DdProjectileHoming>() != null) return;

                ItemDrop.ItemData.ItemType itemType = item.m_shared != null
                    ? item.m_shared.m_itemType : (ItemDrop.ItemData.ItemType)0;
                Skills.SkillType skillType = item.m_shared != null
                    ? item.m_shared.m_skillType : Skills.SkillType.None;
                float homing = SkillEmpowerRuntime.ResolveProjectileHoming(
                    owner.GetInstanceID(), Time.time, (int)skillType, (int)itemType);
                if (homing <= 0f) return;

                var comp = __instance.gameObject.AddComponent<DdProjectileHoming>();
                comp.Init(owner, homing);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[EmpowerHoming] Setup postfix failed: " + e.Message);
            }
        }
    }
}
