using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace DouluoDalu
{
    // ============================================================================================
    // Boss 真身重做 B14 修 A · 酸液出手点窄门 Prefix（宿主接线，判据单源在 Core
    // `TrueFormAttackOriginRules`）
    //
    // 挂点：`Attack.GetAttackOrigin`（private 实例方法，无参，返回 Transform；反编译 Attack.cs:812-819）。
    //   原版逻辑：`m_attackOriginJoint.Length > 0` ⇒ `Utils.FindChild(m_character.GetVisual().transform, joint)`，
    //   否则返回 `m_character.transform`。B14 病灶＝玩家真身克隆体挂在玩家根下（是 m_visual 的兄弟），
    //   从 m_visual 出发永远找不到 `PukePoint` ⇒ 返回 null ⇒ 调用方 `attackOrigin.position` NRE。
    //
    // 窄门（三条全满足才出手；否则 return true 走原版，零触碰别处）：
    //   ① 本地玩家：`m_character == Player.m_localPlayer`（m_character 是 private Humanoid，反编译 :287
    //      ⇒ 缓存 FieldInfo 读，先例 SkillSystem.PatchStaffSpirit / ArrowQuickbarPatches）；
    //   ② 真身激活：`TrueBodyInput.IsActive`（与 BA4 剥离同口径；非真身期原版路径一字不动）；
    //   ③ joint 非空：`m_attackOriginJoint`（public 字段）非空 —— 把 22 兽＋其余 Boss 招＋玩家原版武器排除在外。
    //
    // 出手逻辑：`BeastMorph.TrueFormDriver(local)` 拿挂在真身克隆体（`dd_trueform_*`）上的驱动 ⇒
    //   `Utils.FindChild(driver.transform, joint)` 在克隆体整棵子树找同名骨骼 ⇒ 找到 ⇒ `__result = 骨骼`
    //   并 `return false` 跳过原版；找不到（克隆体/骨骼缺失）⇒ `__result = local.transform`
    //   （回落玩家根，绝不空引用）并 WarnOnce 去重告警（同一关节名只喊一次，禁刷屏）。
    //
    // 覆盖面：`GetAttackOrigin` 同时被投射物 `GetProjectileSpawnPoint`（:823）／近战/范围/DoNonAttack 等消费
    //   ⇒ 一处修好全路径；未来任何带 joint 的招一并兜住（判据不含任何招式/关节名字面量）。
    //
    // 红线：零 try/catch（Gate b 棘轮）；零数值/零数据/零 RPC/零 prefab 资产写；不碰 BA4 剥离、
    //   不碰 QueenSpitRuntime、不碰兽侧（joint 全空）/工坊/原版武器既有行为。
    // ============================================================================================

    /// <summary>
    /// <c>Attack.GetAttackOrigin</c> 的窄门 Prefix：本地玩家真身期、关节名非空 ⇒ 在真身克隆体子树找同名骨骼，
    /// 找不到回落玩家根（WarnOnce）。
    /// </summary>
    [HarmonyPatch(typeof(Attack), "GetAttackOrigin")]
    public static class PatchTrueFormAttackOrigin
    {
        // m_character 是 private Humanoid（反编译 Attack.cs:287）：缓存 FieldInfo（不每帧反射查找）。
        private static readonly FieldInfo s_characterField = AccessTools.Field(typeof(Attack), "m_character");

        // WarnOnce 去重（按关节名；同一关节只喊一次）。会话内常驻，量级＝关节名种类数（极小）。
        private static readonly HashSet<string> s_warned = new HashSet<string>(StringComparer.Ordinal);

        private static bool Prefix(Attack __instance, ref Transform __result)
        {
            if (__instance == null) return true;
            var local = Player.m_localPlayer;
            if (local == null) return true;
            if (s_characterField == null) return true;

            var character = s_characterField.GetValue(__instance) as Humanoid;
            string joint = __instance.m_attackOriginJoint;
            bool isLocalPlayer = ReferenceEquals(character, local);
            bool trueBodyActive = TrueBodyInput.IsActive;

            // 窄门判据单源在 Core（本地玩家 ∧ 真身激活 ∧ joint 非空）；不满足 ⇒ 原版路径原样。
            if (!TrueFormAttackOriginRules.ShouldPatch(isLocalPlayer, trueBodyActive, joint)) return true;

            // 在真身克隆体（挂在玩家根下的 dd_trueform_* 子树）上找同名骨骼；克隆体不在场 ⇒ bone 保持 null。
            var driver = BeastMorph.TrueFormDriver(local);
            Transform bone = null;
            if (driver != null) bone = Utils.FindChild(driver.transform, joint);

            TrueFormAttackOriginPlan plan = TrueFormAttackOriginRules.Resolve(isLocalPlayer, trueBodyActive, joint,
                bone != null);
            if (plan == TrueFormAttackOriginPlan.UseCloneJoint)
            {
                __result = bone;
                return false;
            }
            if (plan == TrueFormAttackOriginPlan.FallbackPlayerRoot)
            {
                // 找不到克隆体/骨骼：回落玩家根（绝不 NRE），告警按关节名去重（禁每帧刷屏）。
                WarnOnce(joint, "[TrueForm] GetAttackOrigin 未在真身克隆体找到同名骨骼（回落玩家根）: joint=" + joint
                    + " clone=" + (driver != null ? "present" : "missing"));
                __result = local.transform;
                return false;
            }
            return true;
        }

        private static void WarnOnce(string key, string message)
        {
            if (!s_warned.Add(key)) return;
            DouluoPlugin.Log.LogWarning(message);
        }
    }
}
