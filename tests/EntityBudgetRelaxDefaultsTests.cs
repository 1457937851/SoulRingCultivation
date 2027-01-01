using System;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// mp-client-restrict-relax（R9 / R5）：实体预算与传送限速的新默认值字面锁（防将来被默默改回旧值）。
    /// </summary>
    public sealed class EntityBudgetRelaxDefaultsTests
    {
        [Fact]
        public void EntityBudgetDefaults_AreRelaxed_8_6_6_16_24()
        {
            SkillGovernanceLimitValues d = SkillGovernanceLimitValues.Defaults;
            Assert.Equal(8, d.MaxSummonsPerPlayer);
            Assert.Equal(6, d.MaxZonePerPlayer);
            Assert.Equal(6, d.MaxTrapPerPlayer);
            Assert.Equal(16, d.MaxProjectilePerPlayer);
            Assert.Equal(24, d.MaxEntityTotalPerPlayer);
            // 单次施放上限不动（R9 只抬每玩家预算）
            Assert.Equal(5, d.MaxSummonsPerSkillCast);
            Assert.Equal(12, d.MaxProjectilesPerCast);
        }

        [Fact]
        public void TeleportRequestRateDefault_Is8Per10s()
        {
            SkillGovernanceLimitValues d = SkillGovernanceLimitValues.Defaults;
            Assert.Equal(8, d.TeleportRequestsPerWindow);
            Assert.Equal(10f, d.TeleportRequestWindowSeconds);
            // 单次施放目标数上限不动（R5 已登记：一次 8 目标施法用满额度）
            Assert.Equal(8, d.FriendlyTeleportMaxTargets);
        }
    }
}
