using System;
using UnityEngine;

namespace DouluoDalu
{
    // 光标解锁与输入拦截仲裁（ADR-0006）：唯一判据是 UiModalStack.IsAnyOpen（旧全局布尔兼容别名已在工单 01 废除）。
    // 工单 01 切片 B：本类同时承担双层 Esc 仲裁的第一层——中央 Esc 派发：
    // 在 Update（执行序 10000，晚于原版 Menu.Update）检测本帧 Esc 按下，栈非空且不在聊天/控制台
    // 输入时只销毁栈顶弹窗并记录消费帧号；第二层（Menu.Show Prefix，见 MenuInputPatches）据此阻断
    // 同帧透传并防止同帧连关两个窗。
    [DefaultExecutionOrder(10000)]
    public class CursorFreedom : MonoBehaviour
    {
        public static CursorFreedom Instance;

        // 最近一次被 Esc 仲裁消费的帧号（-1 = 从未消费）；同一帧内 Esc 只允许消费一次
        internal static int s_escConsumedFrame = -1;

        void Awake() { Instance = this; }

        /// <summary>本帧是否已被 Esc 仲裁消费过（供 Menu.Show Prefix 判断是否阻断透传）。</summary>
        internal static bool EscConsumedThisFrame()
        {
            return s_escConsumedFrame == Time.frameCount;
        }

        /// <summary>当前输入是否被模态栈拦截（工单 09 黑盒探针只读访问器：与 Apply 的 block 判定同口径）。</summary>
        public static bool IsInputBlocked
        {
            get { return UiModalStack.IsAnyOpen || EscConsumedThisFrame(); }
        }

        /// <summary>标记本帧已消费 Esc（双层仲裁共用，防同帧连关/透传）。</summary>
        internal static void MarkEscConsumed()
        {
            s_escConsumedFrame = Time.frameCount;
        }

        void Update()
        {
            // 中央 Esc 派发（第一层）：只销毁栈顶；聊天/控制台聚焦时不吞 Esc
            if (Input.GetKeyDown(KeyCode.Escape)
                && EscArbitrationRules.ShouldDispatchOnEscape(
                    UiModalStack.IsAnyOpen,
                    DouluoPlugin.IsTyping(),
                    Time.frameCount,
                    s_escConsumedFrame))
            {
                s_escConsumedFrame = Time.frameCount;
                // 浮层优先收自身（如工坊下拉浮层）；未消费再关栈顶弹窗。
                if (!UiModalStack.TryConsumeEscapeByPreHandler())
                {
                    UiModalStack.TryCloseTopOnEscape();
                }
            }
            Apply();
        }

        void LateUpdate()
        {
            Apply();
        }

        private void Apply()
        {
            // 本帧刚消费过 Esc 时继续维持拦截到帧尾，防止同帧误透传
            bool block = UiModalStack.IsAnyOpen || EscConsumedThisFrame();
            if (s_lastBlock != block)
            {
                s_lastBlock = block;
                JotunnBlock(block);
            }
            if (!block) return;
            try
            {
                Cursor.visible = true;
                Cursor.lockState = CursorLockMode.None;
            }
            catch { }
        }

        private static bool s_lastBlock;

        private static void JotunnBlock(bool block)
        {
            try { Jotunn.Managers.GUIManager.BlockInput(block); }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("Jotunn BlockInput failed: " + e.Message); }
        }
    }
}
