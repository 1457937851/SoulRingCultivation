namespace DouluoDalu
{
    // ============================================================================================
    // M8-03 ui3 演出精调管理员门禁纯规则（零 Unity / 零 IO）。
    // 口径与 02 单管理门禁同源：演出精调默认仅房主/管理员可开（配置 adminOnly=true），
    // 房主把配置关掉后所有玩家可开。isHostOrAdmin 由 UI 层用 ZNet.instance.IsServer() /
    // SynchronizationManager.Instance.PlayerIsAdmin 判定后传入，纯规则不碰运行时。
    // ============================================================================================
    public static class PresentationAccessRules
    {
        /// <summary>是否允许打开演出精调：adminOnly=false 所有玩家可开；true 仅房主/管理员。</summary>
        public static bool CanTune(bool adminOnly, bool isHostOrAdmin)
        {
            return !adminOnly || isHostOrAdmin;
        }
    }
}
