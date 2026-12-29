namespace DouluoDalu
{
    // 通用警示弹窗（AlertModal）跨断线驻留纯规则（工单 01 切片 A）。
    // 忠实建模既有 UpgradeAlertModal 的 Show/Hide 语义：
    //   Show(keepAcrossDisconnect) → 打开并记录「跨断线驻留」意愿；
    //   Hide() → 关闭并同时复位驻留标记（防止陈旧标记泄漏到下一次打开）；
    //   断线/换世界时仅当「已显示 且 标记驻留」才保留弹窗（调用方什么都不做），
    //   否则调用方应 Hide 并清空 UiModalStack。
    // 纯核心结构：不引用 UnityEngine，供离线 xUnit 直接断言。
    public sealed class AlertModalLifecycleRules
    {
        /// <summary>弹窗当前是否处于显示状态。</summary>
        public bool IsShown { get; private set; }

        /// <summary>是否允许弹窗跨断线/换世界驻留（Hide 时自动复位为 false）。</summary>
        public bool KeepAcrossDisconnect { get; private set; }

        /// <summary>打开弹窗并设定本次展示的跨断线驻留意愿。</summary>
        public void Show(bool keepAcrossDisconnect)
        {
            KeepAcrossDisconnect = keepAcrossDisconnect;
            IsShown = true;
        }

        /// <summary>关闭弹窗，并同步复位跨断线驻留标记。</summary>
        public void Hide()
        {
            IsShown = false;
            KeepAcrossDisconnect = false;
        }

        /// <summary>
        /// 断线/换世界时的判定：true 表示弹窗应跨断线驻留（调用方不做清理）；
        /// false 表示调用方应 Hide 并清空模态栈。
        /// </summary>
        public bool ShouldSurviveDisconnect()
        {
            return IsShown && KeepAcrossDisconnect;
        }
    }
}
