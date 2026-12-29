using System;
using System.Collections.Generic;
using System.Linq;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 需求 truebody-v1 §A1「开身失败必须回滚窗口」的离线单测：
    /// 宿主 SkillSystem.TrueBody 只执行，**「要回滚哪些步骤」的判定唯一真源** = TrueBodyRollbackRules.PlanFor。
    /// 这里锁的是判定本身（零 Unity 依赖），宿主接线由 TrueBodyT1WiringLockTests 的源码锁覆盖。
    /// </summary>
    public sealed class TrueBodyRollbackRulesTests
    {
        private static readonly TrueBodyOpenStage[] AllStages =
            (TrueBodyOpenStage[])Enum.GetValues(typeof(TrueBodyOpenStage));

        [Fact]
        public void PlanFor_NoneStage_RestoresWindowOnly()
        {
            // 只写了窗口就失败 ⇒ 除了「窗口还原」什么都不许动（此时账本/视觉/血量全没碰过，
            // 多清一步就是越权：CleanSpirit 会把别人的剪影一起清掉）
            var plan = TrueBodyRollbackRules.PlanFor(TrueBodyOpenStage.None);
            Assert.Equal(new[] { TrueBodyRollbackStep.RestoreWindow }, plan.ToArray());
        }

        [Fact]
        public void PlanFor_EveryStage_StartsWithRestoreWindow()
        {
            foreach (var stage in AllStages)
            {
                var plan = TrueBodyRollbackRules.PlanFor(stage);
                Assert.NotNull(plan);
                Assert.NotEmpty(plan);
                // 先停倒计时是恒第一动作：后续步骤再炸，玩家也不会看到一个空转的真身窗口
                Assert.Equal(TrueBodyRollbackStep.RestoreWindow, plan[0]);
            }
        }

        [Fact]
        public void PlanFor_EveryStage_HasNoDuplicateStep()
        {
            foreach (var stage in AllStages)
            {
                var plan = TrueBodyRollbackRules.PlanFor(stage);
                Assert.Equal(plan.Count, plan.Distinct().Count());
            }
        }

        [Fact]
        public void PlanFor_LedgerStage_RemovesLedgerButTouchesNoVisual()
        {
            var plan = TrueBodyRollbackRules.PlanFor(TrueBodyOpenStage.Ledger);
            Assert.Contains(TrueBodyRollbackStep.RemoveLedger, plan);
            // 账本段失败时视觉/体型/被动/飞行一概还没动过
            Assert.DoesNotContain(TrueBodyRollbackStep.ClearMorph, plan);
            Assert.DoesNotContain(TrueBodyRollbackStep.ClearSpirit, plan);
            Assert.DoesNotContain(TrueBodyRollbackStep.ResetScale, plan);
            Assert.DoesNotContain(TrueBodyRollbackStep.EndPassive, plan);
            Assert.DoesNotContain(TrueBodyRollbackStep.UnmountFlight, plan);
            Assert.DoesNotContain(TrueBodyRollbackStep.ResetWeaponFactor, plan);
            Assert.DoesNotContain(TrueBodyRollbackStep.RestoreHealth, plan);
        }

        [Fact]
        public void PlanFor_HealthStage_RemovesLedgerBeforeRestoringHealth()
        {
            var plan = TrueBodyRollbackRules.PlanFor(TrueBodyOpenStage.Health);
            Assert.Contains(TrueBodyRollbackStep.RemoveLedger, plan);
            Assert.Contains(TrueBodyRollbackStep.RestoreHealth, plan);
            // 顺序红线：必须先撤 form:truebody: 账本（MaxHp 回落）再钳血，否则钳的是旧上限
            int removeLedger = plan.ToList().IndexOf(TrueBodyRollbackStep.RemoveLedger);
            int restoreHealth = plan.ToList().IndexOf(TrueBodyRollbackStep.RestoreHealth);
            Assert.True(removeLedger >= 0 && restoreHealth > removeLedger,
                "撤账必须先于血量还原（撤账后上限才回落）");
        }

        [Fact]
        public void PlanFor_WeaponStage_ResetsWeaponChannelFactor()
        {
            var plan = TrueBodyRollbackRules.PlanFor(TrueBodyOpenStage.Weapon);
            // 通道因子既是静态量、又已烘进物品数据 ⇒ 必须有「归 1 + 重刷」这一步（否则装填×0.5/格挡×1.5 会残留）。
            // 顺序口径（以 PlanFor 实际为准，勿凭记忆）：ResetWeaponFactor 排在 RemoveLedger **之前**
            // （对齐 EndTrueBody 收尾次序），所以这里只断言「在窗口还原之后」，不断言「在撤账之后」。
            Assert.Contains(TrueBodyRollbackStep.ResetWeaponFactor, plan);
            Assert.True(plan.ToList().IndexOf(TrueBodyRollbackStep.ResetWeaponFactor)
                > plan.ToList().IndexOf(TrueBodyRollbackStep.RestoreWindow));
        }

        [Fact]
        public void PlanFor_MorphStage_ClearsMorphAndSpiritButNoLaterStep()
        {
            var plan = TrueBodyRollbackRules.PlanFor(TrueBodyOpenStage.Morph);
            Assert.Contains(TrueBodyRollbackStep.ClearMorph, plan);
            // 兜底剪影是场景对象（25s 后自毁），失败路径必须主动清，否则跟着玩家飘
            Assert.Contains(TrueBodyRollbackStep.ClearSpirit, plan);
            // 体型在 Morph 之前就已写入 ⇒ 必须缩回
            Assert.Contains(TrueBodyRollbackStep.ResetScale, plan);
            // Morph 之后才发生的步骤一律不得提前执行
            Assert.DoesNotContain(TrueBodyRollbackStep.ClearWeaponGlow, plan);
            Assert.DoesNotContain(TrueBodyRollbackStep.EndPassive, plan);
            Assert.DoesNotContain(TrueBodyRollbackStep.ResetInput, plan);
            Assert.DoesNotContain(TrueBodyRollbackStep.UnmountFlight, plan);
        }

        [Fact]
        public void PlanFor_WeaknessStage_ClearsSnapshotWithoutPunishingPlayer()
        {
            var plan = TrueBodyRollbackRules.PlanFor(TrueBodyOpenStage.Weakness);
            Assert.Contains(TrueBodyRollbackStep.ClearWeaknessSnapshot, plan);
            // 反向前置：虚弱快照段之前不许出现「清虚弱」（没记快照就清是空转，且语义错位）
            Assert.DoesNotContain(TrueBodyRollbackStep.ClearWeaknessSnapshot,
                TrueBodyRollbackRules.PlanFor(TrueBodyOpenStage.Input));
        }

        [Fact]
        public void PlanFor_NotifyStage_CoversEveryRollbackStep()
        {
            // 最后一步失败 = 所有步骤都可能已经动过 ⇒ 13 个回滚动作必须一个不少
            var plan = TrueBodyRollbackRules.PlanFor(TrueBodyOpenStage.Notify);
            var all = (TrueBodyRollbackStep[])Enum.GetValues(typeof(TrueBodyRollbackStep));
            Assert.Equal(all.Length, plan.Count);
            foreach (var step in all) Assert.Contains(step, plan);
        }

        [Fact]
        public void PlanFor_IsMonotonic_AcrossStageOrder()
        {
            // 位点越靠后，回滚集合只增不减（同一步在更后面的位点绝不会消失）
            for (int i = 1; i < AllStages.Length; i++)
            {
                var prev = TrueBodyRollbackRules.PlanFor(AllStages[i - 1]).ToHashSet();
                var cur = TrueBodyRollbackRules.PlanFor(AllStages[i]).ToHashSet();
                Assert.True(prev.IsSubsetOf(cur),
                    $"位点 {AllStages[i]} 的回滚集合必须是 {AllStages[i - 1]} 的超集");
            }
        }

        [Theory]
        [InlineData(-5)]
        [InlineData(999)]
        public void PlanFor_OutOfRangeStage_ClampsInsteadOfThrowing(int raw)
        {
            var plan = TrueBodyRollbackRules.PlanFor((TrueBodyOpenStage)raw);
            Assert.NotEmpty(plan);
            Assert.Equal(TrueBodyRollbackStep.RestoreWindow, plan[0]);
            if (raw > 0) Assert.Equal(((TrueBodyRollbackStep[])Enum.GetValues(typeof(TrueBodyRollbackStep))).Length, plan.Count);
            else Assert.Single(plan);
        }

        [Theory]
        // 需求总则 4-b / A1 修订口径：可降级 = 纯表现步骤；其余一律致命（失败必须整体回滚）
        [InlineData(TrueBodyOpenStage.Scale, true)]
        [InlineData(TrueBodyOpenStage.Vfx, true)]
        [InlineData(TrueBodyOpenStage.Morph, true)]
        [InlineData(TrueBodyOpenStage.Glow, true)]
        [InlineData(TrueBodyOpenStage.None, false)]
        [InlineData(TrueBodyOpenStage.Ledger, false)]
        [InlineData(TrueBodyOpenStage.Health, false)]
        [InlineData(TrueBodyOpenStage.Weapon, false)]
        [InlineData(TrueBodyOpenStage.Passive, false)]
        [InlineData(TrueBodyOpenStage.Input, false)]
        [InlineData(TrueBodyOpenStage.Weakness, false)]
        [InlineData(TrueBodyOpenStage.Glide, false)]
        [InlineData(TrueBodyOpenStage.Flight, false)]
        [InlineData(TrueBodyOpenStage.Notify, false)]
        public void IsDegradable_OnlyPurePresentationStages(TrueBodyOpenStage stage, bool expected)
        {
            Assert.Equal(expected, TrueBodyRollbackRules.IsDegradable(stage));
        }

        [Fact]
        public void IsDegradable_CoversEveryStageValue_NoUnclassifiedFallthrough()
        {
            // 防后人给枚举加位点却没归类：可降级集合必须真属于枚举，且每个值都有明确归类（Theory 已逐值覆盖）。
            foreach (var stage in AllStages)
            {
                bool degradable = TrueBodyRollbackRules.IsDegradable(stage);
                // 致命步骤里绝不能出现「账本/血量/武器/被动/输入/飞行」这类状态型位点
                if (stage == TrueBodyOpenStage.Ledger || stage == TrueBodyOpenStage.Health
                    || stage == TrueBodyOpenStage.Weapon || stage == TrueBodyOpenStage.Passive
                    || stage == TrueBodyOpenStage.Input || stage == TrueBodyOpenStage.Glide
                    || stage == TrueBodyOpenStage.Flight)
                {
                    Assert.False(degradable, "致命步骤不得被判为可降级：" + stage);
                }
            }
        }

        [Fact]
        public void ReasonCategory_IsNonEmptyAndDistinctPerStage_ForPlayerFacingText()
        {
            var seen = new Dictionary<TrueBodyOpenStage, string>();
            foreach (var stage in AllStages)
            {
                string cat = TrueBodyRollbackRules.ReasonCategory(stage);
                Assert.False(string.IsNullOrWhiteSpace(cat));
                seen[stage] = cat;
            }
            // None/Ledger 共用「增益账本」（同一个 prefix 段）；其余每个位点都必须有自己的可读类别，
            // 否则玩家看到的失败提示会张冠李戴（排查时也没法从 HUD 反推位点）
            Assert.Equal(seen[TrueBodyOpenStage.None], seen[TrueBodyOpenStage.Ledger]);
            var distinctOther = seen.Where(kv => kv.Key != TrueBodyOpenStage.None)
                .Select(kv => kv.Value).ToList();
            Assert.Equal(distinctOther.Count, distinctOther.Distinct().Count());
        }

        [Theory]
        [InlineData(0f, 100f, 0f)]        // 进身前本来就没真身 ⇒ 回滚后仍是 0
        [InlineData(50f, 100f, 0f)]       // 过期时间戳 ⇒ 归一成 0（非零过期值会让 TickTrueBody 立刻判「到期」→ 罚虚弱+全CD）
        [InlineData(150f, 100f, 150f)]    // 未来时间戳 ⇒ 原样保留（防御性：理论上进不来）
        [InlineData(float.NaN, 100f, 0f)] // NaN ⇒ 0（安全侧）
        public void NormalizeUntilForRestore_NeverLeavesExpiredNonZeroTimestamp(float prev, float now, float expected)
        {
            Assert.Equal(expected, TrueBodyRollbackRules.NormalizeUntilForRestore(prev, now), 4);
        }

        [Fact]
        public void PlayerMessage_SaysFailedRolledBackAndCooldownNotConsumed()
        {
            foreach (var stage in AllStages)
            {
                string msg = TrueBodyRollbackRules.PlayerMessage(stage);
                Assert.Contains("武魂真身", msg);
                Assert.Contains("开启失败", msg);
                Assert.Contains("已完整回滚", msg);
                // 玩家最关心的一条：失败不白吃 600s 冷却
                Assert.Contains("冷却未消耗", msg);
                Assert.Contains(TrueBodyRollbackRules.ReasonCategory(stage), msg);
            }
        }
    }
}
