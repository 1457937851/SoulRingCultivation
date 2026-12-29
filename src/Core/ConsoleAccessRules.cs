namespace DouluoDalu
{
    // 控制台命令执行鉴权纯规则（第1档只读开放，第2/3档要求 devcommands 且仅限单人或房主端）
    public static class ConsoleAccessRules
    {
        public static bool CanExecute(bool isCheatCommand, bool devCommandsEnabled, bool isServerOrSingleplayer, out string denialReason)
        {
            if (!isCheatCommand)
            {
                denialReason = "";
                return true;
            }
            if (!isServerOrSingleplayer)
            {
                denialReason = "dd: 权限不足，此命令仅限单人模式或房主端使用";
                return false;
            }
            if (!devCommandsEnabled)
            {
                denialReason = "dd: 权限不足，请先输入 devcommands 启用作弊命令";
                return false;
            }
            denialReason = "";
            return true;
        }
    }
}
