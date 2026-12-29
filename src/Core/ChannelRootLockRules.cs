namespace DouluoDalu
{
    // ================================================================================================
    // N11 引导 lock_move=1 真锁移动的「保留/清零」矩阵（零 Unity/BepInEx 引用，xUnit 直测）。
    // 根因与修法详见 SkillChannelRoot.PatchChannelRootControls 头注释（根因段单点收敛于彼处），
    // 本文件只负责「哪条 SetControls 通道清零 / 保留」的判定矩阵，Patch 与 xUnit 共用同一矩阵。
    // ================================================================================================

    /// <summary>
    /// Player.SetControls 的布尔控制通道（Vector3 movedir 单独处理，其清零是必然的）。
    /// </summary>
    public enum RootLockChannel
    {
        Attack,
        AttackHold,
        SecondaryAttack,
        SecondaryAttackHold,
        Block,
        BlockHold,
        Jump,
        Crouch,
        Run,
        AutoRun,
        Dodge,
    }

    /// <summary>
    /// 引导锁移动的通道判定矩阵：移动/跳跃/翻滚/跑/蹲/自动跑清零，攻击族/格挡族保留。
    /// </summary>
    public static class ChannelRootLockRules
    {
        /// <summary>该通道是否应清零（true=清零，false=保留）。</summary>
        public static bool ShouldSuppress(RootLockChannel channel)
        {
            switch (channel)
            {
                case RootLockChannel.Jump:
                case RootLockChannel.Crouch:
                case RootLockChannel.Run:
                case RootLockChannel.AutoRun:
                case RootLockChannel.Dodge:
                    return true;
                case RootLockChannel.Attack:
                case RootLockChannel.AttackHold:
                case RootLockChannel.SecondaryAttack:
                case RootLockChannel.SecondaryAttackHold:
                case RootLockChannel.Block:
                case RootLockChannel.BlockHold:
                default:
                    return false;
            }
        }

        /// <summary>把矩阵套用到单通道值：清零通道强制 false，保留通道原值返回（矩阵真单源，Patch 与 xUnit 共用）。</summary>
        public static bool Apply(RootLockChannel channel, bool value)
        {
            return ShouldSuppress(channel) ? false : value;
        }

        /// <summary>
        /// Jump 通道的锁应用（m15 起多一个「保留跳跃」档）：
        /// <paramref name="preserveJump"/> = true 时**原值透传**（飞行锁防悬停中断——
        /// 原版飞行/拍翼悬停靠 m_jumpHold 上升，清掉跳跃通道会让空中施法的悬停直接断掉）；
        /// false 时按矩阵清零（地面锁、陨石锁、引导锁全部走这一档）。
        /// 判据只在本文件一处，宿主不得自己写「if (m_flying) 不清跳跃」这类旁路。
        /// </summary>
        public static bool ApplyJump(bool value, bool preserveJump)
        {
            return preserveJump ? value : Apply(RootLockChannel.Jump, value);
        }
    }
}
