using System;
using HarmonyLib;
using UnityEngine;

namespace DouluoDalu
{
    // 有动作引导期间：忽略移动方向设置。
    // 注：SetMoveDir 只被技能引导/怪物 AI 调用（SkillPrimitiveComponents.cs:1037 等），
    // 玩家常规移动输入走 PlayerController.FixedUpdate → Player.SetControls 直接写 m_moveDir，
    // 不经过 SetMoveDir（M5-05 切片 E 反编译核实 assembly_valheim.dll）。
    // 因此真锁玩家移动由 PatchChannelRootControls（Player.SetControls 清零 movedir）负责，
    // 本补丁仅兜底技能引导/怪物 AI 走 SetMoveDir 的那条旁路；交互/放置闸仍由 PatchCombatTakeInput 拦。
    [HarmonyPatch(typeof(Character), "SetMoveDir")]
    public static class PatchChannelRootMove
    {
        private static System.Reflection.FieldInfo s_moveDirField;
        static bool Prefix(Character __instance)
        {
            try
            {
                if (__instance == null || __instance != Player.m_localPlayer) return true;
                if (SkillProjectiles.IsRooting)
                {
                    SkillProjectiles.RootBlockedMoveDir++;
                    ZeroMoveDir(__instance);
                    return false;
                }
                return true;
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Channel] SetMoveDir failed: " + e.Message);
            }
            return true;
        }

        private static void ZeroMoveDir(Character __instance)
        {
            if (s_moveDirField == null)
            {
                s_moveDirField = typeof(Character).GetField("m_moveDir", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
            }
            if (s_moveDirField != null) s_moveDirField.SetValue(__instance, Vector3.zero);
        }
    }

    // M5-05 切片 E：虚弱眩晕脉冲真实输入闸。
    // 反编译实证：玩家每帧移动/攻击由 PlayerController.FixedUpdate 读输入后调 Player.SetControls 写入
    // m_moveDir / m_attack / m_blocking 等（assembly_valheim.dll Player.SetControls:6676 直接赋值 m_moveDir），
    // 不经过 Character.SetMoveDir，也不经过 Player.TakeInput（后者只门控 Player.Update 的交互/放置）。
    // 因此眩晕锁必须 patch Player.SetControls：脉冲内把 movedir 与全部动作参数清零、关自动跑，
    // 让原方法继续执行（m_moveDir 被写成零、m_attack/m_blocking 复位），真实锁住移动+攻击。
    // 仅本地玩家（本地施加本地消费，不跨网同步此门禁）。
    [HarmonyPatch(typeof(Player), "SetControls")]
    public static class PatchWeaknessStunControls
    {
        // SetControls(Vector3 movedir, bool attack, bool attackHold, bool secondaryAttack,
        //   bool secondaryAttackHold, bool block, bool blockHold, bool jump, bool crouch,
        //   bool run, bool autoRun, bool dodge = false)
        static void Prefix(Player __instance, ref Vector3 movedir, ref bool attack, ref bool attackHold,
            ref bool secondaryAttack, ref bool secondaryAttackHold, ref bool block, ref bool blockHold,
            ref bool jump, ref bool crouch, ref bool run, ref bool autoRun, ref bool dodge)
        {
            try
            {
                if (__instance == null || __instance != Player.m_localPlayer) return;
                if (!WeaknessControl.IsStunned) return;
                movedir = Vector3.zero;
                attack = false;
                attackHold = false;
                secondaryAttack = false;
                secondaryAttackHold = false;
                block = false;
                blockHold = false;
                jump = false;
                crouch = false;
                run = false;
                autoRun = false;
                dodge = false;
                // 关自动跑（Player 公开字段）：防 SetControls 内 else if(m_autoRun) 分支把 m_moveDir 写成 lookDir
                // 而让玩家在脉冲内继续自动前进。
                __instance.m_autoRun = false;
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Weakness] SetControls failed: " + e.Message);
            }
        }
    }

    // N11：正式引导 lock_move=1 真锁移动修复（既有缺陷，非 27 引入）。根因段单点收敛于此处。
    // 根因：PatchChannelRootMove 只打 Character.SetMoveDir，玩家常规移动走
    // PlayerController.FixedUpdate → Player.SetControls 直写 m_moveDir，绕过 SetMoveDir，
    // 故 rooting=true 时 W 键仍位移（端内 W02_A09 实测 3.58m）。
    // 修法照 PatchWeaknessStunControls 范式：IsRooting 时 prefix Player.SetControls 清零移动通道；
    // 攻击族/格挡族保留（供引导松手结算/格挡取消语义消费），跳跃/翻滚照原版 stagger 范式
    // （assembly_valheim.dll Player.UpdateDodge 的 !IsStaggering() 门控）清零。
    // 保留/清零矩阵见 ChannelRootLockRules.Apply（纯逻辑，xUnit 直测），Patch 对 11 通道统一消费。
    // autoRun/m_autoRun 仅「本调用内」抑制（防 SetControls 内 m_autoRun 分支把 m_moveDir 写成 lookDir
    // 抵消清零），Postfix 还原玩家自动跑偏好（调用内抑制、调用后还原）。
    // lock_move=0 通道 ConfigureLockMove 置 rooting=false 并 ClearRootChannel → IsRooting=false，
    // 试放抑制态 rooting=false，均零影响（27 链不碰）。仅本地玩家（不跨网同步此门禁）。
    // 与 PatchWeaknessStunControls 并存：两者同为 SetControls Prefix 且都只写零/假，永不写回真值，
    // 顺序无关（叠加零化幂等）；被保留的 attack/block 在眩晕时由眩晕补丁覆盖为零，眩晕严格优先。
    [HarmonyPatch(typeof(Player), "SetControls")]
    public static class PatchChannelRootControls
    {
        public struct RootLockState
        {
            public bool Suppressed;   // 本次调用是否进入引导锁（Postfix 据此决定是否还原）
            public bool PrevAutoRun;  // 进入引导锁前的 m_autoRun（调用后还原用）
        }

        // 三个锁源共用的「清零矩阵应用」单点（m15 抽出）：矩阵本身只在 Core ChannelRootLockRules，
        // 本方法只负责把 11 条通道 + movedir + m_autoRun 按同一口径落一遍（禁在分支里手写第二份清零）。
        // preserveJump：飞行锁保留 Jump 通道（防悬停断，m15 Q6），其余锁源恒 false。
        private static void ApplyLockMatrix(Player instance, ref Vector3 movedir,
            ref bool attack, ref bool attackHold, ref bool secondaryAttack, ref bool secondaryAttackHold,
            ref bool block, ref bool blockHold, ref bool jump, ref bool crouch, ref bool run,
            ref bool autoRun, ref bool dodge, bool preserveJump)
        {
            movedir = Vector3.zero;
            attack = ChannelRootLockRules.Apply(RootLockChannel.Attack, attack);
            attackHold = ChannelRootLockRules.Apply(RootLockChannel.AttackHold, attackHold);
            secondaryAttack = ChannelRootLockRules.Apply(RootLockChannel.SecondaryAttack, secondaryAttack);
            secondaryAttackHold = ChannelRootLockRules.Apply(RootLockChannel.SecondaryAttackHold, secondaryAttackHold);
            block = ChannelRootLockRules.Apply(RootLockChannel.Block, block);
            blockHold = ChannelRootLockRules.Apply(RootLockChannel.BlockHold, blockHold);
            jump = ChannelRootLockRules.ApplyJump(jump, preserveJump);
            crouch = ChannelRootLockRules.Apply(RootLockChannel.Crouch, crouch);
            run = ChannelRootLockRules.Apply(RootLockChannel.Run, run);
            autoRun = ChannelRootLockRules.Apply(RootLockChannel.AutoRun, autoRun);
            dodge = ChannelRootLockRules.Apply(RootLockChannel.Dodge, dodge);
            // 调用内抑制自动跑：置 false 让原方法走 if(!m_autoRun) 分支按 movedir 计算 m_moveDir，
            // 并跳过 else if(m_autoRun) 分支（否则把 m_moveDir 写成 lookDir 抵消清零）。
            instance.m_autoRun = false;
        }

        static void Prefix(Player __instance, ref Vector3 movedir, ref bool attack, ref bool attackHold,
            ref bool secondaryAttack, ref bool secondaryAttackHold, ref bool block, ref bool blockHold,
            ref bool jump, ref bool crouch, ref bool run, ref bool autoRun, ref bool dodge,
            out RootLockState __state)
        {
            __state = default(RootLockState);
            try
            {
                if (__instance == null || __instance != Player.m_localPlayer) return;

                // m8-s07-meteor 片 3 / 片 3.1（红队 A-1）：「陨石天降」演出期的锁**最先判**。
                // 为什么必须在 slow 门之前：慢速门把 movedir 乘 0.6 后 return，如果它先执行，
                // 演出期的锁就被降级成「×0.6 减速」——玩家在空中还能被引导技推着移动（观感与位移双错）。
                // 清零矩阵与引导 root 锁**完全一致**（同一套 ChannelRootLockRules.Apply），只是锁源不同。
                if (MeteorDescentRuntime.IsLockingInput)
                {
                    __state.Suppressed = true;
                    __state.PrevAutoRun = __instance.m_autoRun;
                    ApplyLockMatrix(__instance, ref movedir, ref attack, ref attackHold, ref secondaryAttack,
                        ref secondaryAttackHold, ref block, ref blockHold, ref jump, ref crouch, ref run,
                        ref autoRun, ref dodge, preserveJump: false);
                    return;
                }

                // m15 片 3（真身演出协调）：「施法动作锁」= **第三锁源**，排在陨石演出之后、slow 减速门之前。
                // 为什么排在陨石之后：陨石是「位置所有权被演出接管」的最强态，两锁同时成立时以陨石为准
                //   （顺序只是语义优先级，两边都是全锁，行为差异为零）。
                // 为什么必须排在 slow 之前：同 A-1 的教训——排到 slow 之后就会被降级成 ×0.6 减速。
                // 锁窗时长/条件全在 TrueFormCastRuntime（时间戳自净，不依赖本补丁存活）；本处只消费。
                if (TrueFormCastRuntime.IsLocking(__instance))
                {
                    __state.Suppressed = true;
                    __state.PrevAutoRun = __instance.m_autoRun;
                    // 飞行锁保留跳跃通道（尘裁决 Q6：清 jump 会让悬停断）；地面锁照矩阵清零。
                    // crouch 防御性清零（三审 G10）：仓内没有「飞行下潜走 crouch 通道」的取证，
                    //   这里只是不让潜行/下蹲姿态在施法动作期间混进移动通道（与矩阵其余移动通道同口径），
                    //   不是靠「下潜会产生垂直位移」这个未实证的理由。
                    ApplyLockMatrix(__instance, ref movedir, ref attack, ref attackHold, ref secondaryAttack,
                        ref secondaryAttackHold, ref block, ref blockHold, ref jump, ref crouch, ref run,
                        ref autoRun, ref dodge, preserveJump: __instance.m_flying);
                    return;
                }

                // M8-10：move_policy=slow 的减速移动门（与锁移动互斥；只压位移不封动作）
                if (!SkillProjectiles.IsRooting && SkillProjectiles.IsSlowRooting)
                {
                    __state.Suppressed = true;
                    __state.PrevAutoRun = __instance.m_autoRun;
                    movedir *= SkillProjectiles.SlowMoveMultiplier;
                    // 减速档不充疾跑/自动跑（否则 movedir 会被写到全速，抵消减速）
                    run = ChannelRootLockRules.Apply(RootLockChannel.Run, run);
                    autoRun = ChannelRootLockRules.Apply(RootLockChannel.AutoRun, autoRun);
                    __instance.m_autoRun = false;
                    return; // 攻击/格挡/跳跃等动作通道不动（减速不是锁死）
                }

                if (!SkillProjectiles.IsRooting) return;
                __state.Suppressed = true;
                __state.PrevAutoRun = __instance.m_autoRun;
                // 引导 root 锁（第一锁源）：同一矩阵、同一落点（m15 起与陨石/施法锁共用 ApplyLockMatrix）
                ApplyLockMatrix(__instance, ref movedir, ref attack, ref attackHold, ref secondaryAttack,
                    ref secondaryAttackHold, ref block, ref blockHold, ref jump, ref crouch, ref run,
                    ref autoRun, ref dodge, preserveJump: false);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Channel] SetControls root lock failed: " + e.Message);
            }
        }

        static void Postfix(Player __instance, RootLockState __state)
        {
            try
            {
                if (__instance == null || !__state.Suppressed) return;
                __instance.m_autoRun = __state.PrevAutoRun; // 调用后还原玩家自动跑偏好
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Channel] SetControls root lock restore failed: " + e.Message);
            }
        }
    }
}
