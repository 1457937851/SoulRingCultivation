using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace DouluoDalu
{
    // ============================================================================================
    // M8 S07 重定位波（波次 m8-s07-meteor）片 1：大地图中键选点入口（纯宿主层，零 CSV / RPC / ZDO / cfg）。
    //
    // 定位：给「陨石天降」传送技（片 2 替换 S07_A03）准备**远程落点**的写入通道。本片只做入口本身：
    //   玩家/命令把选点模式「武装」→ 打开大地图 → 中键点地面 → 落点写进 SkillTargetProvider.SetMapPoint。
    //
    // **消费方（片 2 已接上）**：`SkillTargetProvider.SetMapPoint` 的写入者 = 本类的中键 Postfix + `dd_mappoint` 命令；
    // 施放侧消费在 `TraversalRuntime.ExecuteDashMove`（`ctx.MapPoint` → 落点），并在地图选点传送**成功落地后**
    // 调 `TryConsumeOnCast()` 解武装 + `SetMapPoint(null)` 清点（一发只吃一次；失败路径早退 ⇒ 点保留可重试）。
    // 片 1 当时只有写入者、没有消费方，那句「本片没有技能消费方」已随片 2 失效。
    //
    // 原版取证（Valheim 1.0.21，反编译 vanilla-proj/Minimap.cs）：
    //   · `public void OnMapMiddleClick(UIInputHandler handler)`（:2466）——原版中键 = Chat.SendPing；
    //     debug + cheat + Ctrl 时追加 DebugTeleport。
    //   · `private Vector3 ScreenToWorldPoint(Vector3 mousePos)`（:2370）——屏幕点 → 地图 uv → 世界坐标，
    //     **y 恒为 0**（由 MapPointToWorld 决定），落点高度必须由传送链自己补（片 2：ZoneSystem.GetSolidHeight）。
    //   · `public static bool IsOpen()` / `public static bool InTextInput()`（:482 / :495）均 public，
    //     `public RawImage m_mapImageLarge`（:152）也 public ⇒ 只有 ScreenToWorldPoint 需要反射。
    //
    // 红线：
    //   1) **Postfix 且永不跳过原版**：中键该发的 ping 照发（队友能看到标记），本类只**追加**落点写入；
    //      绝不改成 Prefix 返回 false 去吞原版行为。
    //   2) 三重守卫任何一条不满足就 return（未武装 / 地图没开 / 正在地图命名输入框打字），
    //      日常中键点地图零副作用 —— 不许让玩家每次中键都意外改落点。
    //   3) 反射缺失只打 Warning 不抛（`MenuInputPatches` 同款降级范式），失败时 dd_mappoint 仍然可用。
    //
    // 换包边界：无（纯代码 + Harmony，零 CSV / RPC / ZDO / cfg 键）。
    // ============================================================================================

    /// <summary>
    /// 「陨石天降」地图选点的武装态 + 中键 Postfix。武装 = 允许中键改写落点；超时 <see cref="ArmTimeoutSeconds"/> 秒
    /// 自动解除，施放/取消/命令均可显式解除。全部状态是本进程内存态（不写 ZDO、不同步队友）。
    /// </summary>
    public static class MapPointPickRuntime
    {
        /// <summary>武装态存活时长（秒）：到点自动解除，避免「点了选点忘了，之后每次中键都改落点」。</summary>
        public const float ArmTimeoutSeconds = 30f;

        private static bool s_installed;
        private static bool s_armed;
        private static float s_armedAt;

        /// <summary>反射缓存：Minimap.ScreenToWorldPoint(Vector3)（private；Install 自检与首次调用各兜一次）。</summary>
        private static MethodInfo s_screenToWorldPoint;
        private static bool s_warnedScreenToWorld;

        /// <summary>Install 是否成功挂上（只读探针，dd_mappoint 回显用）。</summary>
        public static bool IsInstalled { get { return s_installed; } }

        /// <summary>
        /// 当前是否处于武装选点态。<see cref="ArmTimeoutSeconds"/> 到点自动置 false（读属性即结算，无计时器对象）。
        /// </summary>
        public static bool IsArmed
        {
            get
            {
                if (!s_armed) return false;
                if (Time.time - s_armedAt <= ArmTimeoutSeconds) return true;
                s_armed = false;
                return false;
            }
        }

        /// <summary>
        /// 进入武装选点态并给玩家一条 HUD 提示（重复调用即刷新计时）。
        /// <paramref name="hint"/> = 可选自定义提示（片 4：真身槽 3 要把键位说成「再按 3」，
        /// 普通魂技链仍用默认文案——两处共用同一份武装态与同一条提示出口）。
        /// </summary>
        public static void Arm(string hint = null)
        {
            s_armed = true;
            s_armedAt = Time.time;
            // 片 3：这是玩家侧的**唯一入口提示**（技能键按下且无落点时会走到这里），
            // 文案必须把「先选点、再按一次技能键」两步说清，否则玩家会以为中键点完就自动施放。
            DouluoPlugin.ShowMsg(!string.IsNullOrEmpty(hint)
                ? hint
                : "陨石选点：打开大地图<b>中键</b>点地面，再按技能键施放（"
                    + ArmTimeoutSeconds.ToString("0", System.Globalization.CultureInfo.InvariantCulture) + " 秒内有效）");
        }

        /// <summary>解除武装态（施放 / 取消 / 退出地图 / 出世界都用它；可重入）。</summary>
        public static void Disarm()
        {
            s_armed = false;
        }

        /// <summary>
        /// 施放时消费武装态：武装中且已有落点 ⇒ 清武装并返回 true（这次施放吃到了地图选点）；
        /// 其余情况返回 false（未武装 / 武装了但还没点，调用方应继续提示选点）。
        /// **生产调用点**（片 2 接线）：`TraversalRuntime.ExecuteDashMove` 的地图选点传送成功落地分支——
        /// 它只负责「解武装」，清点由调用方紧接着 `SkillTargetProvider.SetMapPoint(null)` 负责（两件事分开，
        /// 因为 `dd_mappoint <x z>` 直接设点时本类并不一定处于武装态，那种情况也必须能被消费掉）。
        /// </summary>
        public static bool TryConsumeOnCast()
        {
            if (!IsArmed) return false;
            s_armed = false;
            return SkillTargetProvider.HasMapPoint;
        }

        /// <summary>
        /// 只读反射核实原版符号并挂 <c>Minimap.OnMapMiddleClick</c> Postfix（幂等）。
        /// 任何失败只打 Warning 降级，绝不抛（照 <see cref="MenuInputPatches.Install"/> 范式）。
        /// </summary>
        public static void Install(Harmony harmony)
        {
            if (harmony == null || s_installed) return;

            MethodInfo middleClick = null;
            try
            {
                // 不写死参数类型：OnMapMiddleClick(UIInputHandler) 的形参类型在 Utils 程序集，
                // 本类不需要引用它（Postfix 零形参由 Harmony 按名绑定），故按名取即可。
                middleClick = AccessTools.Method(typeof(Minimap), "OnMapMiddleClick");
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[MapPointPick] Minimap.OnMapMiddleClick reflection probe failed: " + e.Message);
                return;
            }

            if (middleClick == null)
            {
                DouluoPlugin.Log.LogWarning("[MapPointPick] Minimap.OnMapMiddleClick not found — 中键选点降级为仅 dd_mappoint（不挂接、不抛异常）");
                return;
            }

            // 反射自检：坐标换算方法必须存在，否则挂了也没用（提前告警，别让玩家点了没反应还查不到原因）
            s_screenToWorldPoint = TryResolveScreenToWorldPoint();
            if (s_screenToWorldPoint == null)
            {
                DouluoPlugin.Log.LogWarning("[MapPointPick] Minimap.ScreenToWorldPoint(Vector3) not found — 中键选点不可用（dd_mappoint 仍可用）");
            }

            try
            {
                var postfix = new HarmonyMethod(AccessTools.Method(typeof(MapPointPickRuntime), nameof(OnMapMiddleClickPostfix)));
                if (postfix == null || postfix.method == null)
                {
                    DouluoPlugin.Log.LogWarning("[MapPointPick] Postfix method resolve failed — 中键选点降级为仅 dd_mappoint");
                    return;
                }
                harmony.Patch(middleClick, postfix: postfix);
                s_installed = true;
                DouluoPlugin.Log.LogInfo("[MapPointPick] Minimap.OnMapMiddleClick postfix installed (map point pick armed mode).");
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[MapPointPick] OnMapMiddleClick hook failed: " + e.Message);
                s_installed = false;
            }
        }

        // Postfix：零形参（Harmony 允许省略原方法参数）。执行顺序 = 原版 SendPing 之后，
        // 所以队友照旧收到 ping，本类只追加「写落点」。
        private static void OnMapMiddleClickPostfix()
        {
            if (!IsArmed) return;              // 守卫 1：未武装（含 30s 超时自解）—— 日常中键完全零副作用
            if (!Minimap.IsOpen()) return;     // 守卫 2：大地图没开
            if (Minimap.InTextInput()) return; // 守卫 3：仍在文本输入态（原版中键会先 HidePinTextInput，这里再兜一道）

            Minimap map = Minimap.instance;
            if (map == null || map.m_mapImageLarge == null) return;

            Vector3 screen = ZInput.pointerPosition;
            // 点在有效地图图幅外（黑边/UI 其它区域）：原版换算会回落 Vector3.zero，这里先挡掉，避免写进假落点
            RectTransform rect = map.m_mapImageLarge.transform as RectTransform;
            if (rect == null || !RectTransformUtility.RectangleContainsScreenPoint(rect, screen, null)) return;

            Vector3 world;
            if (!TryScreenToWorldPoint(screen, out world))
            {
                DouluoPlugin.ShowMsg("陨石落点选取失败：地图坐标换算不可用（详见日志）");
                Disarm();
                return;
            }

            // ScreenToWorldPoint 的 y 恒为 0（原版 MapPointToWorld 口径）：这里只存 x/z，
            // 落地高度归传送链补算（片 2：area ready 后 ZoneSystem.GetSolidHeight + FindFloor）。
            Vector3 point = new Vector3(world.x, 0f, world.z);
            SkillTargetProvider.SetMapPoint(point);
            Disarm();
            DouluoPlugin.ShowMsg("已标记陨石落点（" + Fmt(point.x) + ", " + Fmt(point.z) + "），关地图后按技能键施放");
        }

        /// <summary>武装态超时结算在 <see cref="IsArmed"/> 的 getter 里完成（无计时器对象、无 Update）。</summary>
        private static MethodInfo TryResolveScreenToWorldPoint()
        {
            try
            {
                if (s_screenToWorldPoint == null)
                {
                    s_screenToWorldPoint = AccessTools.Method(typeof(Minimap), "ScreenToWorldPoint", new Type[] { typeof(Vector3) });
                }
            }
            catch (Exception e)
            {
                if (!s_warnedScreenToWorld)
                {
                    s_warnedScreenToWorld = true;
                    DouluoPlugin.Log.LogWarning("[MapPointPick] ScreenToWorldPoint resolve failed: " + e.Message);
                }
                return null;
            }
            return s_screenToWorldPoint;
        }

        private static bool TryScreenToWorldPoint(Vector3 screen, out Vector3 world)
        {
            world = Vector3.zero;

            MethodInfo mi = s_screenToWorldPoint != null ? s_screenToWorldPoint : TryResolveScreenToWorldPoint();
            if (mi == null)
            {
                if (!s_warnedScreenToWorld)
                {
                    s_warnedScreenToWorld = true;
                    DouluoPlugin.Log.LogWarning("[MapPointPick] Minimap.ScreenToWorldPoint(Vector3) unavailable — 中键选点不出落点");
                }
                return false;
            }

            Minimap map = Minimap.instance;
            if (map == null) return false;

            object raw;
            try
            {
                raw = mi.Invoke(map, new object[] { screen });
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[MapPointPick] ScreenToWorldPoint invoke failed: " + e.Message);
                return false;
            }

            if (!(raw is Vector3)) return false;
            world = (Vector3)raw;
            if (float.IsNaN(world.x) || float.IsNaN(world.z) || float.IsInfinity(world.x) || float.IsInfinity(world.z)) return false;
            return true;
        }

        private static string Fmt(float v)
        {
            return v.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
        }
    }
}
