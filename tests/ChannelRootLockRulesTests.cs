using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// N11：引导 lock_move=1 真锁移动的「保留/清零」纯契约。
    /// 锁定 PatchChannelRootControls 的决策矩阵：移动/跳跃/翻滚/跑/蹲/自动跑清零，
    /// 攻击族/格挡族保留（供引导松手结算/格挡取消语义消费）。
    /// </summary>
    public sealed class ChannelRootLockRulesTests
    {
        [Fact]
        public void ShouldSuppress_MovementChannels_True()
        {
            Assert.True(ChannelRootLockRules.ShouldSuppress(RootLockChannel.Jump));
            Assert.True(ChannelRootLockRules.ShouldSuppress(RootLockChannel.Dodge));
            Assert.True(ChannelRootLockRules.ShouldSuppress(RootLockChannel.Run));
            Assert.True(ChannelRootLockRules.ShouldSuppress(RootLockChannel.AutoRun));
            Assert.True(ChannelRootLockRules.ShouldSuppress(RootLockChannel.Crouch));
        }

        [Fact]
        public void ShouldSuppress_AttackAndBlockChannels_False()
        {
            Assert.False(ChannelRootLockRules.ShouldSuppress(RootLockChannel.Attack));
            Assert.False(ChannelRootLockRules.ShouldSuppress(RootLockChannel.AttackHold));
            Assert.False(ChannelRootLockRules.ShouldSuppress(RootLockChannel.SecondaryAttack));
            Assert.False(ChannelRootLockRules.ShouldSuppress(RootLockChannel.SecondaryAttackHold));
            Assert.False(ChannelRootLockRules.ShouldSuppress(RootLockChannel.Block));
            Assert.False(ChannelRootLockRules.ShouldSuppress(RootLockChannel.BlockHold));
        }

        [Fact]
        public void Apply_ZeroesTrueInputWhenMatrixSuppresses()
        {
            // 矩阵判定为「清零」(suppress=true) 的通道：即使输入 true 也被清零
            Assert.False(ChannelRootLockRules.Apply(RootLockChannel.Jump, true));
            Assert.False(ChannelRootLockRules.Apply(RootLockChannel.Dodge, true));
            Assert.False(ChannelRootLockRules.Apply(RootLockChannel.Run, true));
            Assert.False(ChannelRootLockRules.Apply(RootLockChannel.AutoRun, true));
            Assert.False(ChannelRootLockRules.Apply(RootLockChannel.Crouch, true));
        }

        [Fact]
        public void Apply_PreservesAttackAndBlockInput()
        {
            // 矩阵 keep=false 的通道：输入原样保留（attack/block 供引导松手结算/格挡取消语义）
            Assert.True(ChannelRootLockRules.Apply(RootLockChannel.Attack, true));
            Assert.True(ChannelRootLockRules.Apply(RootLockChannel.AttackHold, true));
            Assert.True(ChannelRootLockRules.Apply(RootLockChannel.SecondaryAttack, true));
            Assert.True(ChannelRootLockRules.Apply(RootLockChannel.SecondaryAttackHold, true));
            Assert.True(ChannelRootLockRules.Apply(RootLockChannel.Block, true));
            Assert.True(ChannelRootLockRules.Apply(RootLockChannel.BlockHold, true));
            // keep 通道 false 输入仍为 false（不反向写 true）
            Assert.False(ChannelRootLockRules.Apply(RootLockChannel.Attack, false));
        }
    }
}
