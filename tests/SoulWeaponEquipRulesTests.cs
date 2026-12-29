using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // N1 修单（器武魂真实装备失败）：锁死装备六门禁诊断与反射兜底决策的纯规则（含无效快照安全链路）。
    // 器武魂留包波 F1：门禁里的「兽附体态」已删除（附体不再禁持械），故不再有附体专用诊断串/兜底拦截用例。
    public sealed class SoulWeaponEquipRulesTests
    {
        [Fact]
        public void DescribeFailedGates_SingleGate_ReturnsThatGateOnly()
        {
            Assert.Equal("已在装备槽", SoulWeaponEquipRules.DescribeFailedGates(new SoulWeaponEquipRules.GateSnapshot { IsValid = true, AlreadyEquipped = true }));
            Assert.Equal("不在背包", SoulWeaponEquipRules.DescribeFailedGates(new SoulWeaponEquipRules.GateSnapshot { IsValid = true, NotInInventory = true }));
            Assert.Equal("攻击中", SoulWeaponEquipRules.DescribeFailedGates(new SoulWeaponEquipRules.GateSnapshot { IsValid = true, InAttack = true }));
            Assert.Equal("翻滚中", SoulWeaponEquipRules.DescribeFailedGates(new SoulWeaponEquipRules.GateSnapshot { IsValid = true, InDodge = true }));
            Assert.Equal("游泳中", SoulWeaponEquipRules.DescribeFailedGates(new SoulWeaponEquipRules.GateSnapshot { IsValid = true, Swimming = true }));
            Assert.Equal("耐久耗尽", SoulWeaponEquipRules.DescribeFailedGates(new SoulWeaponEquipRules.GateSnapshot { IsValid = true, DurabilityBroken = true }));
        }

        [Fact]
        public void DescribeFailedGates_MultipleGates_JoinsInFixedOrder()
        {
            var g = new SoulWeaponEquipRules.GateSnapshot { IsValid = true, InAttack = true, DurabilityBroken = true };
            Assert.Equal("攻击中; 耐久耗尽", SoulWeaponEquipRules.DescribeFailedGates(g));
        }

        [Fact]
        public void DescribeFailedGates_AllGreen_ReturnsEmpty()
        {
            Assert.Equal("", SoulWeaponEquipRules.DescribeFailedGates(new SoulWeaponEquipRules.GateSnapshot { IsValid = true }));
        }

        [Fact]
        public void DescribeFailedGates_NullSnapshot_ReturnsMissingMarker()
        {
            Assert.Equal("门禁快照缺失", SoulWeaponEquipRules.DescribeFailedGates(null));
        }

        [Fact]
        public void DescribeFailedGates_InvalidSnapshot_ReturnsUnavailable()
        {
            Assert.Equal("快照不可用", SoulWeaponEquipRules.DescribeFailedGates(new SoulWeaponEquipRules.GateSnapshot()));
        }

        [Fact]
        public void BuildEquipFailureMessage_AllGreen_NamesExternalRewrite()
        {
            Assert.Equal("六门禁全绿（疑似第三方改写 EquipItem）",
                SoulWeaponEquipRules.BuildEquipFailureMessage(new SoulWeaponEquipRules.GateSnapshot { IsValid = true }));
            Assert.Equal("耐久耗尽",
                SoulWeaponEquipRules.BuildEquipFailureMessage(new SoulWeaponEquipRules.GateSnapshot { IsValid = true, DurabilityBroken = true }));
        }

        [Fact]
        public void BuildEquipFailureMessage_InvalidSnapshot_ReturnsUnavailable()
        {
            Assert.Equal("快照不可用", SoulWeaponEquipRules.BuildEquipFailureMessage(new SoulWeaponEquipRules.GateSnapshot()));
        }

        [Fact]
        public void ShouldAttemptFallback_AllGreenAndSoulbound_ReturnsTrue()
        {
            Assert.True(SoulWeaponEquipRules.ShouldAttemptFallback(new SoulWeaponEquipRules.GateSnapshot { IsValid = true }, true));
        }

        [Fact]
        public void ShouldAttemptFallback_NonSoulbound_AlwaysFalse()
        {
            Assert.False(SoulWeaponEquipRules.ShouldAttemptFallback(new SoulWeaponEquipRules.GateSnapshot { IsValid = true }, false));
        }

        [Fact]
        public void ShouldAttemptFallback_TransientGates_BlockFallback()
        {
            Assert.False(SoulWeaponEquipRules.ShouldAttemptFallback(new SoulWeaponEquipRules.GateSnapshot { IsValid = true, InAttack = true }, true));
            Assert.False(SoulWeaponEquipRules.ShouldAttemptFallback(new SoulWeaponEquipRules.GateSnapshot { IsValid = true, InDodge = true }, true));
            Assert.False(SoulWeaponEquipRules.ShouldAttemptFallback(new SoulWeaponEquipRules.GateSnapshot { IsValid = true, Swimming = true }, true));
        }

        [Fact]
        public void ShouldAttemptFallback_NotInInventory_BlocksFallback()
        {
            Assert.False(SoulWeaponEquipRules.ShouldAttemptFallback(new SoulWeaponEquipRules.GateSnapshot { IsValid = true, NotInInventory = true }, true));
        }

        [Fact]
        public void ShouldAttemptFallback_InvalidSnapshot_ReturnsFalse()
        {
            Assert.False(SoulWeaponEquipRules.ShouldAttemptFallback(new SoulWeaponEquipRules.GateSnapshot(), true));
        }

        [Fact]
        public void ShouldAttemptFallback_NullSnapshot_ReturnsFalse()
        {
            Assert.False(SoulWeaponEquipRules.ShouldAttemptFallback(null, true));
        }
    }
}
