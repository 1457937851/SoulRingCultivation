namespace DouluoDalu
{
    // 兼容壳（工单 01 切片 B）：原「升级只读警示弹窗」（MonoBehaviour）已升格收口为通用 AlertModal。
    // 本壳保留既有公开静态入口与实例成员形状（ModalId / EnsureHost / ShowAlert / Instance），
    // 全部薄转发到 AlertModal，确保 CoopSyncManager / DouluoDalu / ConsoleCommands 的既有调用零改动编译运行。
    public static class UpgradeAlertModal
    {
        /// <summary>栈内模态 ID：已统一收口到 AlertModal（历史值 "UpgradeAlertModal" 不再单独入栈）。</summary>
        public const string ModalId = UiModalIds.AlertModal;

        /// <summary>转发到 AlertModal 的全局唯一实例（类型为 AlertModal，暴露 IsShown / KeepAcrossDisconnect / Hide 等实例成员）。</summary>
        public static AlertModal Instance
        {
            get { return AlertModal.Instance; }
        }

        /// <summary>幂等创建弹窗宿主（转发）。</summary>
        public static void EnsureHost()
        {
            AlertModal.EnsureHost();
        }

        /// <summary>弹出警示框（转发；参数名与旧签名逐字一致，保证命名实参调用兼容）。</summary>
        public static void ShowAlert(int savedVersion, int supportedVersion, string detail = "", string customTitle = "", bool keepAcrossDisconnect = false)
        {
            AlertModal.ShowAlert(savedVersion, supportedVersion, detail, customTitle, keepAcrossDisconnect);
        }
    }
}
