using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace DouluoDalu
{
    // 双层 Esc 仲裁的第二层（工单 01 切片 B）：Menu.Show() 动态 Harmony Prefix。
    // 挂接前先做只读反射核实原版符号：typeof(Menu).GetMethod("Show", ...) 必须存在才 Patch；
    // 反射失败或方法缺失时打 Warning 安全降级为不挂接且不抛异常（仅靠 CursorFreedom 中央派发）。
    // 语义：栈非空时关闭栈顶并阻断原版暂停菜单（不 Game.Pause）；本帧刚被中央派发消费过时同样阻断，
    // 防止同一帧 Esc 既关弹窗又打开原版菜单（同帧透传）。
    public static class MenuInputPatches
    {
        private static bool s_resolved;
        private static bool s_installed;

        /// <summary>
        /// 只读反射核实 Menu.Show 无参实例方法的真实符号并安全挂接 Prefix（幂等）。
        /// 任何失败仅降级（打 Warning），绝不抛异常。
        /// </summary>
        public static void Install(Harmony harmony)
        {
            if (harmony == null || s_installed) return;

            MethodInfo show = null;
            try
            {
                // 只读反射：不触发静态构造、不写死猜测成员，仅核实真实符号名
                show = typeof(Menu).GetMethod("Show",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                    null, Type.EmptyTypes, null);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[MenuInputPatches] Menu.Show reflection probe failed: " + e.Message);
                return;
            }

            if (show == null)
            {
                DouluoPlugin.Log.LogWarning("[MenuInputPatches] Menu.Show not found — Esc 仲裁降级为仅中央派发（不挂接、不抛异常）");
                return;
            }

            try
            {
                var prefix = new HarmonyMethod(AccessTools.Method(typeof(MenuInputPatches), nameof(Prefix)));
                if (prefix == null || prefix.method == null)
                {
                    DouluoPlugin.Log.LogWarning("[MenuInputPatches] Prefix method resolve failed — Esc 仲裁降级为仅中央派发");
                    return;
                }
                harmony.Patch(show, prefix: prefix);
                s_resolved = true;
                s_installed = true;
                DouluoPlugin.Log.LogInfo("[MenuInputPatches] Menu.Show modal arbitration installed.");
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[MenuInputPatches] Menu.Show hook failed: " + e.Message);
                s_resolved = false;
            }
        }

        // Prefix：栈非空 → 关栈顶并阻断原版菜单；本帧已被中央派发消费 → 阻断同帧透传；否则放行
        private static bool Prefix()
        {
            if (!s_resolved) return true;
            try
            {
                bool anyOpen = UiModalStack.IsAnyOpen;
                int frame = Time.frameCount;
                if (!EscArbitrationRules.ShouldBlockMenuShow(anyOpen, frame, CursorFreedom.s_escConsumedFrame))
                {
                    return true; // 栈空且本帧未被消费：放行原版暂停菜单
                }
                if (anyOpen)
                {
                    // 由 Prefix 关闭栈顶时同样标记消费帧，防止执行序更晚的中央派发同帧再关一层
                    CursorFreedom.MarkEscConsumed();
                    UiModalStack.CloseTop();
                }
                return false; // 阻断：不打开原版暂停菜单、不 Game.Pause()
            }
            catch (Exception e)
            {
                s_resolved = false;
                DouluoPlugin.Log.LogWarning("[MenuInputPatches] modal arbitration disabled: " + e.Message);
                return true;
            }
        }
    }
}
