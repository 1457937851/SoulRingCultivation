using System;
using HarmonyLib;
using UnityEngine;

namespace DouluoDalu
{
    // M5-05 切片 C：虚弱特殊机制引擎钩子（眩晕间歇双闸 + 显形 IsSneaking）。
    //
    // 机制 flag 由切片 B（TrueBodyWeakness）登记进 s_activeMechanic / s_weaknessUntil，
    // ActiveMechanic / RemainingSeconds 已含「到期自动失效」判定（recon F 自清），本类只消费。
    // 眩晕 = 间歇锁输入：PatchCombatTakeInput（锁攻击）+ PatchChannelRootMove（锁移动）双闸，
    //       脉冲节奏用 Core 纯函数 TrueBodyWeaknessRules.IsStunPulseActive（0.5s 锁 / 1.5s 周期 / 共 3 次，E7 不缩放）。
    // 显形 = Character.IsSneaking() prefix 返回 false（毒虫虚弱窗内潜行失效），本地玩家专用。
    // 仅本地玩家：宿主状态是「本地施加本地消费」，远端玩家本地重建账本，不跨网同步此门禁。
    public static class WeaknessControl
    {
        /// <summary>当前是否处于眩晕锁输入脉冲内（仅毒虫虚弱窗内可能为 true）。</summary>
        public static bool IsStunned
        {
            get
            {
                var mechanic = TrueBodyWeakness.ActiveMechanic;
                if ((mechanic & WeaknessMechanic.Stun) == 0) return false;

                // T4-a §E10（尘 2026-12-07 拍板）：elapsed 的分母必须是**本次实际施加的虚弱窗长**，
                // 不是任何剖面常量。旧实现写 `VenomDurationSeconds(6) - RemainingSeconds`，
                // 公式改 10 + d×3%（300s 真身 ⇒ 19s）后会算出 6 − 19 = −13 → 钳 0 →
                // IsStunPulseActive(0) 恒 true ⇒ **整段 19 秒持续锁揌入**（功能反向损坏）。
                // 真源：TrueBodyWeakness.WeaknessDurationSeconds（OnEnded 写 s_weaknessUntil 的同一个值）。
                float elapsed = TrueBodyWeakness.WeaknessDurationSeconds - TrueBodyWeakness.RemainingSeconds;
                if (elapsed < 0f) elapsed = 0f;
                return TrueBodyWeaknessRules.IsStunPulseActive(elapsed);
            }
        }

        /// <summary>当前是否处于显形（潜行失效）窗内（仅毒虫虚弱窗内可能为 true）。</summary>
        public static bool IsRevealed =>
            (TrueBodyWeakness.ActiveMechanic & WeaknessMechanic.Reveal) != 0;
    }

    // 显形：潜行失效。prefix 强制 IsSneaking 返回 false——玩家仍可蹲（不动动画状态机），
    // 但潜行伤害加成/隐匿判定/潜行耐力语义全部失效，符合「蹲着也藏不住」的显形语义（recon D2 推荐 A）。
    [HarmonyPatch(typeof(Character), "IsSneaking")]
    public static class PatchWeaknessReveal
    {
        [HarmonyPriority(Priority.Normal)]
        static bool Prefix(Character __instance, ref bool __result)
        {
            try
            {
                if (__instance == null || __instance != Player.m_localPlayer) return true;
                if (!WeaknessControl.IsRevealed) return true;
                __result = false;
                return false;
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Weakness] IsSneaking failed: " + e.Message);
            }
            return true;
        }
    }
}
