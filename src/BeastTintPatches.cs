using System;
using HarmonyLib;
using UnityEngine;

namespace DouluoDalu
{
    // A05：兽武魂附体/真身期换装后补染的事件钩子（2026-12-17）。
    // 真因：原版 VisEquipment.UpdateEquipmentVisuals 在换装时 Object.Instantiate 新装备模型（AttachArmor / AttachItem），
    // 新 SkinnedMeshRenderer 没有任何 MaterialPropertyBlock，而 BeastTintFx 只在进附体那一刻贴过一次 ⇒ 颜色变回原色。
    // 这里在两个「新视觉实例创建」的唯一收口打 Postfix，只调用 BeastTintFx.NotifyEquipmentChanged（O(1) 记标记，
    // 不遍历 renderer / 不写材质）；真正的补染由既有拍子消费（本地 BeastForm.Tick 每帧 / 远端 TickVisualMirror 4Hz），
    // 无换装标记即早退 ⇒ 平时零遍历零材质写入（回应尘「会不会一直重复修改让玩家变卡」）。
    // 冲突评估：全仓无其它 VisEquipment 补丁（HarmonyPatch 清单无 VisEquipment 目标），默认优先级即可。
    // 目标签名取自本机反编译 assembly_valheim（E:/tools/dd-tmp/calib-vanilla-ilspy/VisEquipment.cs:1287 / :1348）。
    // 头发/胡须（AttachItem 的 hair/beard 也会触发）按 2026-12-17 尘拍板 Q10＝染发纳入染色：
    // 新发型实例由此钩子打补染标记，每帧覆盖另见下面的 SetupHairRenderer Postfix。
    [HarmonyPatch(typeof(VisEquipment), "AttachArmor", new Type[] { typeof(int), typeof(int), typeof(int) })]
    public static class PatchBeastTintAttachArmor
    {
        private static void Postfix(VisEquipment __instance)
        {
            BeastTintFx.NotifyEquipmentChanged(__instance);
        }
    }

    [HarmonyPatch(typeof(VisEquipment), "AttachItem", new Type[] { typeof(int), typeof(int), typeof(Transform), typeof(bool), typeof(bool), typeof(int) })]
    public static class PatchBeastTintAttachItem
    {
        private static void Postfix(VisEquipment __instance)
        {
            BeastTintFx.NotifyEquipmentChanged(__instance);
        }
    }

    // Q10 染发（2026-12-17 尘拍板：头发/胡须一起染）：原版 VisEquipment.UpdateColors → SetupHairRenderer
    // 每帧用玩家发色覆盖头发/胡须的 MaterialPropertyBlock，只在进入附体/换装那一刻写一次会被每帧盖回原发色，
    // 因此必须挂在其原版写入之后（Postfix）再补写兽色。
    // 早退与开关口径全在 BeastTintFx.OverlayHairTint：先 O(1) 查「该 VisEquipment 是否登记在染色态」，
    // 未登记（非附体/非真身，含所有普通玩家与所有未被染色的远端）立即返回，原版发色分毫不动；
    // 登记了才写 MPB（原版每帧盖 ⇒ 这是唯一每帧写的部位，身体/装备仍是事件驱动）。
    // 作用对象是 VisEquipment 实例本身（本地与远端玩家都走同一 UpdateColors），本地与队友视角同时覆盖。
    // 冲突评估：本文件另外两个补丁与全仓其余 HarmonyPatch 均无 VisEquipment 目标，无优先级冲突。
    // 目标签名按本机反编译 assembly_valheim（E:/tools/dd-tmp/calib-vanilla-ilspy/VisEquipment.cs:657）：
    // private void SetupHairRenderer(Renderer mr, Color hairHue)。
    [HarmonyPatch(typeof(VisEquipment), "SetupHairRenderer", new Type[] { typeof(Renderer), typeof(Color) })]
    public static class PatchBeastTintHairRenderer
    {
        private static void Postfix(VisEquipment __instance, Renderer mr)
        {
            BeastTintFx.OverlayHairTint(__instance, mr);
        }
    }
}
