namespace DouluoDalu
{
    // 双层 Esc 仲裁的纯核心判定（工单 01 切片 B）。
    // 场景：UiModalStack 非空时按 Esc 只销毁栈顶弹窗并阻断事件向原版暂停菜单透传；
    // 同一帧内 Esc 只能被消费一次（防止中央派发与 Menu.Show Prefix 同帧连关两个窗）。
    // 纯核心结构：不引用 UnityEngine，供离线 xUnit 直接断言。
    public static class EscArbitrationRules
    {
        /// <summary>
        /// 中央派发判定（CursorFreedom.Update，第一层）：栈非空、不在聊天/控制台输入、
        /// 且本帧尚未被任何一侧消费过 Esc 时才应关闭栈顶。
        /// </summary>
        public static bool ShouldDispatchOnEscape(bool anyOpen, bool typing, int frame, int lastConsumedFrame)
        {
            return anyOpen && !typing && frame != lastConsumedFrame;
        }

        /// <summary>
        /// Menu.Show 阻断判定（MenuInputPatches.Prefix，第二层）：栈非空（应关栈顶并阻断原版菜单）
        /// 或本帧已被中央派发消费过（阻断同帧透传）时为 true；栈空且本帧未被消费时放行原版菜单。
        /// </summary>
        public static bool ShouldBlockMenuShow(bool anyOpen, int frame, int lastConsumedFrame)
        {
            return anyOpen || frame == lastConsumedFrame;
        }
    }
}
