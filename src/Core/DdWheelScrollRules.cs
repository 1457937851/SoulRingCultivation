using System;

namespace DouluoDalu
{
    // M8-20b：forge 滚轮系统级兜底——滚轮数学纯函数（纯 Core 零 Unity，可测）。
    //
    // 根因（flash 确诊）：Valheim 1.0.21 新输入系统 InputSystemUIInputModule 的 scrollWheel
    // InputActionReference 缺配 → OnScrollCallback 永不触发 → 全游戏 UGUI 无 OnScroll（M4 原生背包同病）。
    // 修复法 B：ScrollRect 同 GameObject 挂 DdWheelScrollFeeder 轮询滚轮，本类提供可测的增量换算。
    //
    // 符号口径（关键，两套输入源方向相反）：
    // - 旧输入系统 Input.mouseScrollDelta.y：向上滚 = +1、向下滚 = -1（每格 ±1，Unity 旧 Input 约定，权威见
    //   InputSystem PR#1289「Input.mouseScrollDelta takes value -1 or 1」）。
    // - 新输入系统 ZInput.GetMouseScrollWheel()（= <Mouse>/scroll/y，Windows Standalone）：向上滚 = 负、向下滚 = 正
    //   （权威见 InputSystem issue#113）。
    // 统一收口到「向上滚 = 正」后再换算 normalizedPosition 增量（verticalNormalizedPosition 0=底/尾部，1=顶/头部）。
    public static class DdWheelScrollRules
    {
        /// <summary>
        /// 归一化滚轮增量到「向上滚 = 正」。优先旧输入系统（up 正）；其为 0 时回落新输入系统并取反
        /// （新系统 Windows 上向下滚为正，取反后向上滚为正，保证两源方向一致）。
        /// </summary>
        public static float NormalizeWheelDelta(float legacyDelta, float zInputDelta)
        {
            if (legacyDelta != 0f) return legacyDelta;
            return -zInputDelta;
        }

        /// <summary>
        /// 滚轮增量 → normalizedPosition 增量（clamp 前）。
        /// scrollableHeight = content 高 - viewport 高；≤0 表示内容装得下、不可滚，返回 0。
        /// sensitivity = 每格滚动的像素数（正数，由 DdWheelScrollFeeder 以 scrollSensitivity×6 折算）。
        /// </summary>
        public static float WheelToNormalizedDelta(float wheelDelta, float sensitivity, float scrollableHeight)
        {
            if (scrollableHeight <= 0f) return 0f;
            if (sensitivity <= 0f) return 0f;
            return wheelDelta * sensitivity / scrollableHeight;
        }

        /// <summary>当前值 + 增量后 clamp 到 [0,1]。</summary>
        public static float ClampNormalized(float current, float delta)
        {
            float v = current + delta;
            if (v < 0f) return 0f;
            if (v > 1f) return 1f;
            return v;
        }

        /// <summary>是否应消费本次滚轮：指针在框内、至少启用一个轴向、增量非零，三者缺一不可。</summary>
        public static bool ShouldConsumeWheel(bool pointerInside, bool verticalEnabled, bool horizontalEnabled, float wheelDelta)
        {
            if (!pointerInside) return false;
            if (!verticalEnabled && !horizontalEnabled) return false;
            return wheelDelta != 0f;
        }
    }
}
