using System;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 批 3 · S3 · P1-3：弩射击间隔豁免（`attack_interval_pct`，连弩）。
    ///
    /// 锁面（规格 §4.1 五例）：
    ///   ① 纯函数缩放（60 ⇒ ×0.4）；
    ///   ② 100 ⇒ 返回 0（豁免 = 不写 s_crossbowNext = 连发）；
    ///   ③ 钳 [0,100]（负/脏 ⇒ 原值不发明延长；>100 按 100）；
    ///   ④ 触发维 ShotFired（新枚举 = Core 枚举不是 JSON 键）；
    ///   ⑤ ShouldConsume 归属自检（ShotFired 只认 AttackIntervalPct，其余维互斥）。
    /// </summary>
    public sealed class SkillCrossbowIntervalTests
    {
        [Fact]
        public void Interval_PercentScales()
        {
            Assert.Equal(0.8f, CombatPipeline.ComputeAttackInterval(2.0f, 60f), 4);
            Assert.Equal(1.1f, CombatPipeline.ComputeAttackInterval(2.0f, 45f), 4);
            Assert.Equal(0f, CombatPipeline.ComputeAttackInterval(0.55f, 100f), 4);   // 下限间隔也能豁免
        }

        [Fact]
        public void Interval_HundredIsZero()
        {
            // 100 = 完全不写 s_crossbowNext（连发）；门内以 interval > 0 判是否写
            Assert.Equal(0f, CombatPipeline.ComputeAttackInterval(1.7f, 100f));
        }

        [Fact]
        public void Interval_ClampedAtZeroAndHundred()
        {
            // 负值/NaN：原值返回（无豁免可给，也不发明延长——中性方向）
            Assert.Equal(1.7f, CombatPipeline.ComputeAttackInterval(1.7f, 0f));
            Assert.Equal(1.7f, CombatPipeline.ComputeAttackInterval(1.7f, -50f));
            Assert.Equal(1.7f, CombatPipeline.ComputeAttackInterval(1.7f, float.NaN));
            // 超 100 钳 100（连发）
            Assert.Equal(0f, CombatPipeline.ComputeAttackInterval(1.7f, 250f));
            // 基础间隔 ≤ 0 恒原样（0.55 下限在 CrossbowInterval 里收口，本函数不发明）
            Assert.Equal(0f, CombatPipeline.ComputeAttackInterval(0f, 60f));
        }

        [Fact]
        public void TriggerOf_AttackInterval_IsShotFired()
        {
            Assert.Equal(SkillChargeTrigger.ShotFired, SkillChargeRules.TriggerOf(StatusStat.AttackIntervalPct));
            Assert.Equal(7, (int)SkillChargeTrigger.ShotFired);   // 枚举位（Core 枚举不是 JSON 键）
            // 有消费点 ⇒ charges_without_consumer 不再命中本 stat
            Assert.True(SkillChargeRules.HasConsumer(StatusStat.AttackIntervalPct));
            // 词表侧：双向解析 + 末位追加
            Assert.Equal("attack_interval_pct", SkillBuffVocabulary.ToWire(StatusStat.AttackIntervalPct));
            StatusStat stat;
            Assert.True(SkillBuffVocabulary.TryParse("attack_interval_pct", out stat));
            Assert.Equal(StatusStat.AttackIntervalPct, stat);
        }

        [Fact]
        public void ShouldConsume_IntervalOwnership()
        {
            // 归属自检：ShotFired 维只认 AttackIntervalPct；其它维不越权
            Assert.True(SkillChargeRules.ShouldConsume(StatusStat.AttackIntervalPct, SkillChargeTrigger.ShotFired));
            Assert.False(SkillChargeRules.ShouldConsume(StatusStat.AttackIntervalPct, SkillChargeTrigger.OutgoingAttack));
            Assert.False(SkillChargeRules.ShouldConsume(StatusStat.AttackSpeedPct, SkillChargeTrigger.ShotFired));
            Assert.False(SkillChargeRules.ShouldConsume(StatusStat.NextAttackPct, SkillChargeTrigger.ShotFired));
        }
    }
}
