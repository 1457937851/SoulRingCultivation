using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // M5-03 切片 S2：真身输入接管 + 进出场的 Core 纯数学锁（TrueBodyRules 新增三项）。
    // 权威 = m5-03-recon.md §E/§D3-4 + 监工拍板 5/11。
    // 说明：满血顺序（SetHealth 在账本后）、Cast 真身分流、禁武器早退均为宿主运行时行为，端内验证；本文件只锁可纯测的 Core 部分。
    public sealed class TrueBodyInputS2RulesTests
    {
        // ---------- 600f 下沉（拍板 5） ----------

        [Fact]
        public void CooldownSeconds_IsSixHundred()
        {
            Assert.Equal(600f, TrueBodyRules.CooldownSeconds, 3);
        }

        // ---------- 结束全 CD：原值不经 CDR（拍板 5） ----------

        [Theory]
        [InlineData(15f, 15f)]
        [InlineData(30f, 30f)]
        [InlineData(0f, 0f)]
        [InlineData(-3f, 0f)]
        [InlineData(1.5f, 1.5f)]
        public void EndAllCooldownSeconds_RawValueClampsNegativeToZero(float input, float expected)
        {
            Assert.Equal(expected, TrueBodyRules.EndAllCooldownSeconds(input), 3);
        }

        [Fact]
        public void EndAllCooldownSeconds_RawIsLongerThanCdrDiscounted()
        {
            // 「全 CD 不经 CDR」的契约：原值 cd 恒大于等于 CDR 折扣后的 cd（CDR>0 时严格更短=更宽容），
            // 真身结束惩罚用原值，绝不走 SetCooldown 的 CDR 折扣。
            const float cd = 15f;
            const float cdrPct = 30f;
            float raw = TrueBodyRules.EndAllCooldownSeconds(cd);
            float discounted = CombatPipeline.ComputeCooldownWithCdr(cd, cdrPct);
            Assert.Equal(cd, raw, 3);
            Assert.True(raw > discounted, "原值 CD 应长于 CDR 折扣后的 CD（否则不经 CDR 无惩罚语义）");
        }

        // ---------- 怪物技伤害乘区：吃账本 DamagePct（拍板 11） ----------

        [Theory]
        [InlineData(0f, 1f)]
        [InlineData(-10f, 1f)]
        [InlineData(60f, 1.6f)]
        [InlineData(50f, 1.5f)]
        [InlineData(100f, 2f)]
        [InlineData(200f, 3f)]
        public void MonsterSkillDamageMultiplier_OnePlusPctOverHundred(float pct, float expected)
        {
            Assert.Equal(expected, TrueBodyRules.MonsterSkillDamageMultiplier(pct), 3);
        }
    }
}
