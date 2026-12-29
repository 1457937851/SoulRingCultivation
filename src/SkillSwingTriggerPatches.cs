using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

namespace DouluoDalu
{
    // ============================================================================================
    // S5b（2026-12-17）：挥砍触发（trigger_point=on_swing_end）的宿主触发钩子 —— 本形态的唯一发射点。
    //
    // 语义一句话：施放时只**武装窗口**（runner 的 `case SkillDelivery.Empower` 挥砍分支 →
    // `SkillSwingTriggerRuntime.Arm`），真正的发射发生在**之后每一刀挥完的那一刻** ——
    // `Attack.Stop()` 的 Postfix。空砍（进入过攻击动画）同样触发并扣次；次数/either 型扣次、
    // 纯时间型不扣次（扣次算术在 Core `SkillSwingTriggerRuntime.CollectStopLaunches`）。
    //
    // 来源：老 `SkillSwingLaunchPatches.cs`（4c8d08fa^）的 Prefix+Postfix 八道门；S5b 适配为
    //   「empower 的触发时机变体」：账本换成 SkillSwingTriggerRuntime、日志前缀 [SwingTrigger]、
    //   计划来源是加载期旁表编译的 attack_payload 计划（开窗时快照）。
    //
    // 为什么必须 Prefix + Postfix 成对（老代码实读 Attack.cs 结论，原样保留）：
    //   ① 空 Stop 二次触发：自然播完后 done 实例仍被 `m_currentAttack` 攥着，卸装备/连击会再调 Stop
    //      ⇒ 体在开头 `if (m_attackDone) return;` 就退了，但 Postfix 照触发；
    //   ② 空挥判据：`m_wasInAttack` 在体中段被重置 false ⇒ Postfix 已读不到「这一刀是否真的进入过动画」。
    //   ⇒ Prefix 只做事实捕获（体前两个私有字段进 `__state`），恒 `return true`，零行为改写；
    //     决策与发射只在 Postfix，且整段只读「业已结束的这一刀」，不改任何返回值。
    //
    // 零 catch（Gate b 双棘轮）：钩子体内全部是纯 null 守卫链；反射字段缺失（游戏版本改名）⇒
    //   一次性中文警告 + 保守早退（Done=true / WasInAttack=false / character=null）。
    //
    // 递归安全：SpawnLaunched 只创建弹体不同步产生 Character.Damage；弹体命中走子伤害计划且在
    //   SkillHitScope 内 ⇒ 命中赋能钩子 IsHitScopeActive 早退；子计划白名单不含 launch。
    //
    // 限流作用域（老 spec §8.6 原样）：一次 Stop 事件 = 一次发射事件 ⇒ 全部窗口 + 全部 launch 块
    //   共享 MaxLaunchesPerHit=4（靠 ctx.LaunchCountShared=true 跳过按块重置，本体仍是 LaunchesThisHit）。
    // ============================================================================================

    /// <summary>Attack.Stop Prefix→Postfix 事实载体（体前两个私有字段；缺省 = 保守方向）。</summary>
    public struct SwingTriggerStopState
    {
        /// <summary>体前 `m_attackDone`：true = 空 Stop（体在开头就 return 了）。</summary>
        public bool Done;

        /// <summary>体前 `m_wasInAttack`：false = 这一刀从未进入过攻击动画。</summary>
        public bool WasInAttack;
    }

    /// <summary>挥砍触发的唯一发射点：`Attack.Stop()` 的只读 Postfix（Priority.Low）。</summary>
    [HarmonyPatch(typeof(Attack), "Stop")]
    [HarmonyPriority(Priority.Low)]
    public static class PatchSwingTriggerStop
    {
        // ---------------- 反射缓存（AccessTools 静态字段；取不到 = null ⇒ 保守缺省，不崩） ----------------

        private static readonly FieldInfo s_attackDoneField = AccessTools.Field(typeof(Attack), "m_attackDone");
        private static readonly FieldInfo s_wasInAttackField = AccessTools.Field(typeof(Attack), "m_wasInAttack");
        private static readonly FieldInfo s_characterField = AccessTools.Field(typeof(Attack), "m_character");

        private static bool s_missingFieldsWarned;
        private static bool s_missingPlanWarned;

        /// <summary>上一次真正发射的 Attack 实例（引用相等去重；Attack 是普通 C# 类）。</summary>
        private static Attack s_lastHandledAttack;

        private static int s_lastHandledAttackId;
        private static readonly HashSet<int> s_duplicateStopReported = new HashSet<int>();
        private static readonly HashSet<int> s_fireClaimLogged = new HashSet<int>();

        private static readonly List<SkillEmpowerState> s_stopBuffer =
            new List<SkillEmpowerState>(SkillSwingTriggerRuntime.MaxStatesPerOwner);

        // ============================================================================================
        // Prefix：只捕获两个体前私有字段；恒 return true
        // ============================================================================================
        static bool Prefix(Attack __instance, out SwingTriggerStopState __state)
        {
            __state = default(SwingTriggerStopState);
            if (__instance == null)
            {
                __state.Done = true;
                return true;
            }

            WarnMissingFieldsOnce();

            __state.Done = s_attackDoneField == null || ReadBool(s_attackDoneField, __instance);
            __state.WasInAttack = s_wasInAttackField != null && ReadBool(s_wasInAttackField, __instance);
            return true;
        }

        // ============================================================================================
        // Postfix：八道门 → 逐窗口 ExecutePayloads
        // ============================================================================================
        static void Postfix(Attack __instance, SwingTriggerStopState __state)
        {
            // ① 全世界没有任何挥砍窗口 ⇒ 一次静态 int 读就退
            if (SkillSwingTriggerRuntime.Count == 0) return;

            // ② 主菜单 / 退世界途中
            Player player = Player.m_localPlayer;
            if (player == null) return;

            // ③ 空 Stop
            if (__state.Done) return;

            // ④ 怪物 / 远程玩家门
            if (ReadCharacter(__instance) != player) return;
            // ④′ 实例去重门（防御性冗余；防重放主力是门③）
            if (ReferenceEquals(__instance, s_lastHandledAttack))
            {
                LogDuplicateStopOnce(__state, RuntimeHelpers.GetHashCode(__instance));
                return;
            }

            // ⑤ 死亡门
            if (player.IsDead()) return;

            // ⑥ 空挥门（Start 成功但从未进入攻击动画：首帧前被硬直/闪避截断）
            //    注意：正常空砍空气（进入过攻击动画）WasInAttack=true ⇒ 过门 ⇒ 照样扣次照样发射。
            if (!__state.WasInAttack) return;

            // ⑦ 本击武器技能 + 账本结算（唯一扣次点在账本内）
            ItemDrop.ItemData weapon = __instance.GetWeapon();
            int skillType = weapon != null && weapon.m_shared != null
                ? (int)weapon.m_shared.m_skillType
                : (int)Skills.SkillType.None;
            int carried = SkillSwingTriggerRuntime.CollectStopLaunches(
                player.GetInstanceID(), Time.time, skillType, s_stopBuffer);
            if (carried == 0) return;

            // ⑦′ 认领本实例（去重位唯一写入点）
            s_lastHandledAttack = __instance;
            s_lastHandledAttackId = RuntimeHelpers.GetHashCode(__instance);
            LogFireClaimOnce(__state, s_lastHandledAttackId, carried, skillType);

            // ⑧ 共享计数清零（一次 Stop = 一次发射事件，全部窗口 + 全部 launch 块共享帽）
            int launchesThisStop = 0;
            for (int i = 0; i < carried; i++)
            {
                ExecuteWindow(player, __instance, s_stopBuffer[i], ref launchesThisStop);
                // 赋能·纯次数型（尘拍板）：次数用完那一刻（扣前快照剩余 1）才写完整 CD。
                if (SkillEmpowerRules.IsFinalCountConsume(s_stopBuffer[i]))
                {
                    SoulState swingSoul = SoulState.Local ?? SoulState.Ensure(player);
                    if (SkillSystem.ApplyEmpowerExhaustCooldown(swingSoul, s_stopBuffer[i].Order, s_stopBuffer[i].SkillId))
                        swingSoul.Save();
                }
            }
            s_stopBuffer.Clear();
        }

        /// <summary>把一个「本次要释放」的窗口打成载荷（ctx 形状照抄命中钩子）。</summary>
        private static void ExecuteWindow(
            Player player, Attack attack, SkillEmpowerState window, ref int launchesThisStop)
        {
            SkillPrimitivePlan plan = window.AttackPayloadPlan;
            if (plan == null)
            {
                WarnMissingPlanOnce();
                return;
            }
            SoulState soul = SoulState.Local ?? SoulState.Ensure(player);
            if (soul == null) return;

            Vector3 origin = player.transform.position;
            var ctx = new SkillExecutionContext
            {
                Caster = player,
                Soul = soul,
                Plan = plan,
                Selection = new SkillTargetSelection(
                    Array.Empty<Character>(), Array.Empty<Character>(), Array.Empty<Character>(),
                    false, origin, 0f, origin),
                Origin = origin,
                Forward = player.transform.forward,
                AimPoint = origin,
                DisplayName = "",
                EffectiveSlot = plan.Slot > 0 ? plan.Slot : 1,
                HitWasRanged = false,
                LaunchesThisHit = launchesThisStop,
                LaunchCountShared = true,
                AttackInstance = attack
            };
            SkillPayloadExecutor.ExecutePayloads(ctx, Array.Empty<Character>(), origin, 1f);
            launchesThisStop = ctx.LaunchesThisHit;
        }

        // ---------------- 反射读取（纯 null 守卫） ----------------

        private static Humanoid ReadCharacter(Attack attack)
        {
            if (attack == null || s_characterField == null) return null;
            return s_characterField.GetValue(attack) as Humanoid;
        }

        private static bool ReadBool(FieldInfo field, object instance)
        {
            if (field == null || instance == null) return false;
            object value = field.GetValue(instance);
            return value is bool && (bool)value;
        }

        private static void WarnMissingFieldsOnce()
        {
            if (s_missingFieldsWarned) return;
            string missing = "";
            if (s_attackDoneField == null) missing += " Attack.m_attackDone";
            if (s_wasInAttackField == null) missing += " Attack.m_wasInAttack";
            if (s_characterField == null) missing += " Attack.m_character";
            if (missing.Length == 0) return;
            s_missingFieldsWarned = true;
            if (DouluoPlugin.Log != null)
            {
                DouluoPlugin.Log.LogWarning(
                    "[SwingTrigger] 原版攻击字段缺失（游戏版本改名？）：" + missing.Trim()
                    + "；挥砍触发将保守早退（m_attackDone 按 true、m_wasInAttack 按 false、m_character 按 null）"
                    + "——宁可不发，也不双发/不空挥发。请按 Attack.cs 现行字段名同步 SkillSwingTriggerPatches 的反射缓存。");
            }
        }

        private static void WarnMissingPlanOnce()
        {
            if (s_missingPlanWarned) return;
            s_missingPlanWarned = true;
            if (DouluoPlugin.Log != null)
            {
                DouluoPlugin.Log.LogWarning(
                    "[SwingTrigger] 窗口的开窗计划快照为空（账本条目与本文件版本不一致？），本次挥砍不释放；"
                    + "重新施放该技能即可重建窗口。");
            }
        }

        private static void LogDuplicateStopOnce(SwingTriggerStopState state, int attackId)
        {
            if (!s_duplicateStopReported.Add(attackId)) return;
            if (DouluoPlugin.Log == null) return;
            DouluoPlugin.Log.LogWarning(
                "[SwingTrigger] 重复 Stop 被去重：attackId=" + attackId
                + " done=" + (state.Done ? "1" : "0") + " wasInAttack=" + (state.WasInAttack ? "1" : "0")
                + "（同一实例二次 Stop，可能是原版结束路径重复调用）");
        }

        private static void LogFireClaimOnce(SwingTriggerStopState state, int attackId, int carried, int skillType)
        {
            if (!s_fireClaimLogged.Add(attackId)) return;
            if (DouluoPlugin.Log == null) return;
            DouluoPlugin.Log.LogInfo(
                "[SwingTrigger] 认领 attackId=" + attackId + " 窗口=" + carried
                + " 武器技能=" + skillType + " done=" + (state.Done ? "1" : "0")
                + " wasInAttack=" + (state.WasInAttack ? "1" : "0"));
        }

        /// <summary>退世界清场（挂 SkillPrimitiveRunner.ResetOnExitWorld 既有链）；警告去重位不退。</summary>
        public static void ResetOnExitWorld()
        {
            s_lastHandledAttack = null;
            s_lastHandledAttackId = 0;
            s_duplicateStopReported.Clear();
            s_fireClaimLogged.Clear();
        }
    }
}
