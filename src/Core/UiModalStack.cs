using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // 模态弹窗栈仲裁底座（ADR-0006）：维护弹窗的真实入栈先后顺序，
    // 供 Esc 仲裁按「栈顶优先」销毁弹窗并阻断事件向原版暂停菜单透传。
    // 纯核心实现：不引用 UnityEngine，供离线 xUnit 直接断言。
    public static class UiModalStack
    {
        // 有序栈：索引 0 为栈底，末尾为栈顶；同一 ModalId 只保留一个条目（重复打开＝移到栈顶）
        private static readonly List<string> s_openModals = new List<string>();
        // ModalId → 关闭动作；动作在弹窗离开栈时触发（Clear 硬重置不触发）
        private static readonly Dictionary<string, Action> s_closeActions = new Dictionary<string, Action>(StringComparer.Ordinal);
        private static readonly object s_lock = new object();

        /// <summary>栈内是否还有任意弹窗（光标解锁与输入拦截的唯一判据）。</summary>
        public static bool IsAnyOpen
        {
            get
            {
                lock (s_lock)
                {
                    return s_openModals.Count > 0;
                }
            }
        }

        /// <summary>当前打开的弹窗数量（同一 ID 只计一次）。</summary>
        public static int Count
        {
            get
            {
                lock (s_lock)
                {
                    return s_openModals.Count;
                }
            }
        }

        /// <summary>栈顶弹窗的 ModalId；栈空时为 null。</summary>
        public static string TopModalId
        {
            get
            {
                lock (s_lock)
                {
                    return s_openModals.Count == 0 ? null : s_openModals[s_openModals.Count - 1];
                }
            }
        }

        /// <summary>从栈底到栈顶的打开顺序只读快照（数组拷贝，调用方改动不影响内部状态）。</summary>
        public static IReadOnlyList<string> OpenOrder
        {
            get
            {
                lock (s_lock)
                {
                    return s_openModals.ToArray();
                }
            }
        }

        /// <summary>指定 ModalId 是否正在栈中。</summary>
        public static bool IsOpen(string modalId)
        {
            if (string.IsNullOrEmpty(modalId)) return false;
            lock (s_lock)
            {
                return s_openModals.Contains(modalId);
            }
        }

        /// <summary>入栈；重复打开同一弹窗时将其移到栈顶，不产生重复条目，也不改变已注册的关闭动作。</summary>
        public static void Open(string modalId)
        {
            Open(modalId, null);
        }

        /// <summary>
        /// 入栈并绑定关闭动作（重复打开时用新动作替换旧动作；onClose 传 null 表示保留旧动作）。
        /// 关闭动作在该弹窗离开栈时触发一次（Close / CloseTop），Clear 硬重置不触发。
        /// 注意：回调内不得抛异常。
        /// </summary>
        public static void Open(string modalId, Action onClose)
        {
            if (string.IsNullOrEmpty(modalId)) return;
            lock (s_lock)
            {
                int index = s_openModals.IndexOf(modalId);
                if (index >= 0)
                {
                    s_openModals.RemoveAt(index);
                }
                s_openModals.Add(modalId);
                if (onClose != null)
                {
                    s_closeActions[modalId] = onClose;
                }
            }
        }

        /// <summary>
        /// 注册/替换某 ModalId 的关闭动作（弹窗尚未入栈时也可预先注册，入栈后生效）。
        /// onClose 传 null 表示注销该动作。
        /// </summary>
        public static void RegisterCloseAction(string modalId, Action onClose)
        {
            if (string.IsNullOrEmpty(modalId)) return;
            lock (s_lock)
            {
                if (onClose == null)
                {
                    s_closeActions.Remove(modalId);
                }
                else
                {
                    s_closeActions[modalId] = onClose;
                }
            }
        }

        /// <summary>
        /// 移除指定 ModalId（若在栈中）并触发其注册的关闭动作；
        /// 不在栈中或再次 Close 时为空操作，不会重复触发动作。
        /// </summary>
        public static void Close(string modalId)
        {
            if (string.IsNullOrEmpty(modalId)) return;
            Action action = null;
            lock (s_lock)
            {
                int index = s_openModals.IndexOf(modalId);
                if (index < 0) return;
                s_openModals.RemoveAt(index);
                s_closeActions.TryGetValue(modalId, out action);
                s_closeActions.Remove(modalId);
            }
            if (action != null)
            {
                action();
            }
        }

        /// <summary>关闭栈顶弹窗并触发其关闭动作；栈空时返回 false 且无任何副作用。</summary>
        public static bool CloseTop()
        {
            Action action = null;
            lock (s_lock)
            {
                if (s_openModals.Count == 0) return false;
                string topId = s_openModals[s_openModals.Count - 1];
                s_openModals.RemoveAt(s_openModals.Count - 1);
                s_closeActions.TryGetValue(topId, out action);
                s_closeActions.Remove(topId);
            }
            if (action != null)
            {
                action();
            }
            return true;
        }

        /// <summary>
        /// Esc 仲裁的纯核心判定入口：栈空时返回 false（不拦截，放行原版菜单）；
        /// 栈非空时只销毁栈顶弹窗并返回 true（调用方据此阻断事件透传）。
        /// 直接委托 CloseTop：同一把锁内完成“判空 + 弹栈”，消除 IsAnyOpen 与 CloseTop 两步之间的理论竞态。
        /// </summary>
        public static bool TryCloseTopOnEscape()
        {
            return CloseTop();
        }

        // ---------------- Esc 预处理器（浮层优先收自身，如工坊下拉浮层） ----------------

        private static Func<bool> s_escPreHandler;

        /// <summary>注册/注销 Esc 预处理器（null 注销）。处理器返回 true 表示已消费本帧 Esc，不再关栈顶弹窗。</summary>
        public static void RegisterEscPreHandler(Func<bool> handler)
        {
            s_escPreHandler = handler;
        }

        /// <summary>调用 Esc 预处理器：返回 true 表示浮层已消费 Esc（调用方应跳过关栈顶）。</summary>
        public static bool TryConsumeEscapeByPreHandler()
        {
            var h = s_escPreHandler;
            return h != null && h();
        }

        /// <summary>硬重置：清空全栈与全部关闭动作，不触发任何回调（断线/换世界时使用）。</summary>
        public static void Clear()
        {
            lock (s_lock)
            {
                s_openModals.Clear();
                s_closeActions.Clear();
            }
        }
    }
}
