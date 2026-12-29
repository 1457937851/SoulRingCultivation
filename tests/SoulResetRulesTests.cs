using System;
using System.Collections.Generic;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // 工单 01：换魂语义统一 + 原子序列核心。
    // 四契约：序列步骤顺序 / 全清范围 / 保留环变体差异 / 失败不 Save（失败路径必须验证未落盘）；
    // 另锁旧档 schema v3 读路径不受本单影响（SoulSaveCodec 未被改动，本测试钉住 v3 契约）。
    public sealed class SoulResetRulesTests
    {
        // ---------- 契约 1：序列步骤顺序 ----------

        [Fact]
        public void Order_FullClear_IsDetachCollectEndClearRebindApplySave()
        {
            Assert.Equal(new[]
            {
                SoulResetRules.StepDetachBeast,
                SoulResetRules.StepCollectSoulbound,
                SoulResetRules.StepEndTrueBody,
                SoulResetRules.StepClearRebinds,
                SoulResetRules.StepApplySoulId,
                SoulResetRules.StepSave
            }, SoulResetRules.FullClearOrder);
        }

        [Fact]
        public void Order_PreserveRings_InsertsHookBetweenApplyAndSave()
        {
            Assert.Equal(new[]
            {
                SoulResetRules.StepDetachBeast,
                SoulResetRules.StepCollectSoulbound,
                SoulResetRules.StepEndTrueBody,
                SoulResetRules.StepClearRebinds,
                SoulResetRules.StepApplySoulId,
                SoulResetRules.StepPreservedRingsHook,
                SoulResetRules.StepSave
            }, SoulResetRules.PreserveRingsOrder);
        }

        // ---------- 契约 2：全清范围 ----------

        [Fact]
        public void Scope_FullClear_CoversSkillsRingsCooldowns()
        {
            var scope = SoulResetRules.ScopeFor(SoulResetRules.Variant.FullClear);
            Assert.True(scope.HasFlag(SoulResetRules.ClearScope.Skills));
            Assert.True(scope.HasFlag(SoulResetRules.ClearScope.Rings));
            Assert.True(scope.HasFlag(SoulResetRules.ClearScope.Cooldowns));
            Assert.Equal(SoulResetRules.FullClearScope, scope);
        }

        [Fact]
        public void Scope_PreserveRings_ClearsSkillsKeepsRingsAndCooldowns()
        {
            var scope = SoulResetRules.ScopeFor(SoulResetRules.Variant.PreserveRings);
            Assert.True(scope.HasFlag(SoulResetRules.ClearScope.Skills));
            Assert.False(scope.HasFlag(SoulResetRules.ClearScope.Rings));
            Assert.False(scope.HasFlag(SoulResetRules.ClearScope.Cooldowns));
            Assert.Equal(SoulResetRules.PreserveRingsScope, scope);
        }

        // ---------- 契约 3：保留环变体差异（数值单源） ----------

        [Fact]
        public void Mastery_FullClearUnchanged_PreserveRingsHalved()
        {
            Assert.Equal(80f, SoulResetRules.ApplyMastery(80f, SoulResetRules.Variant.FullClear), 3);
            Assert.Equal(40f, SoulResetRules.ApplyMastery(80f, SoulResetRules.Variant.PreserveRings), 3);
        }

        [Fact]
        public void RerollDelta_FullClearZero_PreserveRingsOne()
        {
            Assert.Equal(0, SoulResetRules.RerollDeltaFor(SoulResetRules.Variant.FullClear));
            Assert.Equal(1, SoulResetRules.RerollDeltaFor(SoulResetRules.Variant.PreserveRings));
        }

        [Fact]
        public void Plan_IsDerivedFromSingleSourceConstants()
        {
            var full = SoulResetRules.BuildPlan(SoulResetRules.Variant.FullClear);
            var keep = SoulResetRules.BuildPlan(SoulResetRules.Variant.PreserveRings);

            Assert.Equal(SoulResetRules.FullClearScope, full.Scope);
            Assert.Equal(SoulResetRules.PreserveRingsScope, keep.Scope);
            Assert.Equal(SoulResetRules.FullClearMasteryMultiplier, full.MasteryMultiplier);
            Assert.Equal(SoulResetRules.PreserveRingsMasteryMultiplier, keep.MasteryMultiplier);
            Assert.Equal(SoulResetRules.FullClearRerollDelta, full.RerollDelta);
            Assert.Equal(SoulResetRules.PreserveRingsRerollDelta, keep.RerollDelta);
            Assert.Equal(SoulResetRules.FullClearOrder, full.Steps);
            Assert.Equal(SoulResetRules.PreserveRingsOrder, keep.Steps);
        }

        // ---------- 契约 4：失败不 Save / 步骤机可观测 ----------

        private sealed class RecordingActions : SoulResetRules.ISoulResetActions
        {
            public readonly List<string> Calls = new List<string>();
            public int SaveCalls;
            public int HookCalls;
            public int CompensateCalls;
            public string LastCompensateStep;
            public Func<string, bool> FailAt; // step -> 是否失败

            public bool DetachBeast() { return Run(SoulResetRules.StepDetachBeast); }
            public bool CollectSoulboundGear() { return Run(SoulResetRules.StepCollectSoulbound); }
            public bool EndTrueBody() { return Run(SoulResetRules.StepEndTrueBody); }
            public bool ClearSlotRebinds() { return Run(SoulResetRules.StepClearRebinds); }
            public bool ApplySoulIdentity() { return Run(SoulResetRules.StepApplySoulId); }
            public bool OnPreservedRings() { HookCalls++; return Run(SoulResetRules.StepPreservedRingsHook); }
            public bool Save() { SaveCalls++; return Run(SoulResetRules.StepSave); }
            public void Compensate(string failedStep) { CompensateCalls++; LastCompensateStep = failedStep; }

            private bool Run(string step)
            {
                Calls.Add(step);
                return FailAt == null || !FailAt(step);
            }
        }

        private sealed class RecordingAudit : SoulResetRules.ISoulResetAudit
        {
            public readonly List<string> Began = new List<string>();
            public readonly List<string> Done = new List<string>();
            public readonly List<string> Failed = new List<string>();
            public int HookFired;
            public readonly List<string> CompensateFailures = new List<string>();

            public void OnStepBegin(string step) { Began.Add(step); }
            public void OnStepDone(string step) { Done.Add(step); }
            public void OnStepFailed(string step) { Failed.Add(step); }
            public void OnHookFired() { HookFired++; }
            public void OnCompensateFailed(string step, string message) { CompensateFailures.Add(step + ":" + message); }
        }

        [Fact]
        public void Execute_FullClear_RunsStepsInOrder_SaveExactlyOnce()
        {
            var actions = new RecordingActions();
            var audit = new RecordingAudit();
            var result = SoulResetRules.Execute(SoulResetRules.Variant.FullClear, actions, audit);

            Assert.True(result.Success);
            Assert.Equal("", result.FailedStep);
            Assert.Equal(new List<string>(SoulResetRules.FullClearOrder), actions.Calls);
            Assert.Equal(new List<string>(SoulResetRules.FullClearOrder), new List<string>(result.Trace));
            Assert.Equal(1, actions.SaveCalls);
            Assert.Equal(0, actions.HookCalls);
            Assert.Equal(0, actions.CompensateCalls);
            Assert.Empty(audit.Failed);
        }

        [Fact]
        public void Execute_PreserveRings_FiresHookBeforeSave_FullClearNeverFires()
        {
            var keep = new RecordingActions();
            var keepAudit = new RecordingAudit();
            var keepResult = SoulResetRules.Execute(SoulResetRules.Variant.PreserveRings, keep, keepAudit);

            Assert.True(keepResult.Success);
            Assert.Equal(1, keep.HookCalls);
            Assert.Equal(1, keepAudit.HookFired);
            // 钩子严格落在 apply 之后、save 之前
            int hookIndex = keep.Calls.IndexOf(SoulResetRules.StepPreservedRingsHook);
            int applyIndex = keep.Calls.IndexOf(SoulResetRules.StepApplySoulId);
            int saveIndex = keep.Calls.IndexOf(SoulResetRules.StepSave);
            Assert.True(hookIndex > applyIndex && hookIndex < saveIndex,
                "补发钩子必须落在改 SoulId 之后、Save 之前（顺序 " + string.Join(">", keep.Calls) + "）");

            var full = new RecordingActions();
            var fullAudit = new RecordingAudit();
            SoulResetRules.Execute(SoulResetRules.Variant.FullClear, full, fullAudit);
            Assert.Equal(0, full.HookCalls);
            Assert.Equal(0, fullAudit.HookFired);
            Assert.DoesNotContain(SoulResetRules.StepPreservedRingsHook, full.Calls);
        }

        [Fact]
        public void Execute_StepFailure_AbortsWithoutSave_CompensatesWithFailedStep()
        {
            var actions = new RecordingActions();
            actions.FailAt = step => step == SoulResetRules.StepCollectSoulbound;
            var audit = new RecordingAudit();

            var result = SoulResetRules.Execute(SoulResetRules.Variant.FullClear, actions, audit);

            Assert.False(result.Success);
            Assert.Equal(SoulResetRules.StepCollectSoulbound, result.FailedStep);
            // 后续步骤（含 Save）一律未执行 ⇒ 失败路径绝不落盘
            Assert.Equal(0, actions.SaveCalls);
            Assert.Equal(new[] { SoulResetRules.StepDetachBeast, SoulResetRules.StepCollectSoulbound }, actions.Calls.ToArray());
            Assert.Equal(1, actions.CompensateCalls);
            Assert.Equal(SoulResetRules.StepCollectSoulbound, actions.LastCompensateStep);
            Assert.Equal(new[] { SoulResetRules.StepCollectSoulbound }, audit.Failed.ToArray());
        }

        [Fact]
        public void Execute_SaveFailure_IsFailureAndCompensates_NoSecondSave()
        {
            var actions = new RecordingActions();
            actions.FailAt = step => step == SoulResetRules.StepSave;
            var result = SoulResetRules.Execute(SoulResetRules.Variant.FullClear, actions, new RecordingAudit());

            Assert.False(result.Success);
            Assert.Equal(SoulResetRules.StepSave, result.FailedStep);
            Assert.Equal(1, actions.SaveCalls); // 只尝试了一次，失败后未重试、未落盘
            Assert.Equal(1, actions.CompensateCalls);
            Assert.Equal(SoulResetRules.StepSave, actions.LastCompensateStep);
        }

        [Fact]
        public void Execute_HookFailure_AbortsBeforeSave_Compensates()
        {
            var actions = new RecordingActions();
            actions.FailAt = step => step == SoulResetRules.StepPreservedRingsHook;
            var result = SoulResetRules.Execute(SoulResetRules.Variant.PreserveRings, actions, new RecordingAudit());

            Assert.False(result.Success);
            Assert.Equal(SoulResetRules.StepPreservedRingsHook, result.FailedStep);
            Assert.Equal(0, actions.SaveCalls); // 钩子失败 → Save 不执行
            Assert.Equal(1, actions.CompensateCalls);
        }

        [Fact]
        public void Execute_CompensateThrows_ReportsToAudit_ResultStillFailure()
        {
            var audit = new RecordingAudit();
            var result = SoulResetRules.Execute(SoulResetRules.Variant.FullClear, new ThrowingCompensateActions(), audit);

            Assert.False(result.Success);
            Assert.Single(audit.CompensateFailures);
            Assert.Contains("boom", audit.CompensateFailures[0]);
        }

        private sealed class ThrowingCompensateActions : SoulResetRules.ISoulResetActions
        {
            public bool DetachBeast() { return false; }
            public bool CollectSoulboundGear() { return false; }
            public bool EndTrueBody() { return false; }
            public bool ClearSlotRebinds() { return false; }
            public bool ApplySoulIdentity() { return false; }
            public bool OnPreservedRings() { return false; }
            public bool Save() { return false; }
            public void Compensate(string failedStep) { throw new InvalidOperationException("boom"); }
        }

        [Fact]
        public void Execute_NullPlan_Throws()
        {
            Assert.Throws<ArgumentNullException>(() => SoulResetRules.Execute((SoulResetRules.Plan)null, new RecordingActions(), null));
        }

        [Fact]
        public void Execute_NullActions_Throws()
        {
            Assert.Throws<ArgumentNullException>(() => SoulResetRules.Execute(SoulResetRules.BuildPlan(SoulResetRules.Variant.FullClear), null, null));
        }

        [Fact]
        public void DelegateActions_MissingHandler_IsStepFailure_NotSilentSuccess()
        {
            var adapter = new SoulResetRules.DelegateActions(); // 全部未接线
            Assert.False(adapter.DetachBeast());
            Assert.False(adapter.CollectSoulboundGear());
            Assert.False(adapter.EndTrueBody());
            Assert.False(adapter.ClearSlotRebinds());
            Assert.False(adapter.ApplySoulIdentity());
            Assert.False(adapter.OnPreservedRings());
            Assert.False(adapter.Save());
        }

        // ---------- MAJ-1：全清变体后「等级 ≤ LevelCap」恒成立（SoulProgression 仓库口径） ----------

        [Fact]
        public void FullClearVariant_LevelAlwaysAtOrBelowLevelCap()
        {
            int capZeroRings = SoulProgression.LevelCap(0, 99);
            Assert.Equal(10, capZeroRings); // 0 环上限 = 10*(0+1)

            for (int level = 1; level <= 99; level++)
            {
                float exp = level * 37.5f + 12f;
                bool lowered = SoulResetRules.SyncLevelAfterFullClear(level, exp, 99, out int newLevel, out float newExp);

                // 仓库不变式：全清变体（环=0）后角色等级必须 ≤ LevelCap(0, maxLevel)
                Assert.True(newLevel <= capZeroRings,
                    "等级同步后仍超上限：level=" + level + " -> " + newLevel + " cap=" + capZeroRings);
                Assert.Equal(level > capZeroRings, lowered);
                if (lowered)
                {
                    Assert.Equal(capZeroRings, newLevel);
                    Assert.Equal(0f, newExp); // dd_trimrings 口径：降级时 Exp 清零
                }
                else
                {
                    Assert.Equal(level, newLevel);
                    Assert.Equal(exp, newExp, 3);
                }
            }

            // Tester 实况：Lv95 换魂 → Lv10（0 环上限），Exp 清零
            SoulResetRules.SyncLevelAfterFullClear(95, 1234.5f, 99, out int clamped, out float clampedExp);
            Assert.Equal(10, clamped);
            Assert.Equal(0f, clampedExp);

            // maxLevel 参数钳制生效：配置上限低于默认 10*(0+1) 时以配置为准
            SoulResetRules.SyncLevelAfterFullClear(30, 99f, 5, out int clamped2, out float exp2);
            Assert.Equal(5, clamped2); // cap = min(10, 5) = 5
            Assert.Equal(0f, exp2);
        }

        // ---------- 旧档兼容：schema v3 读路径不受本单影响 ----------

        [Fact]
        public void LegacySchemaV3_ReadPath_StillParsesSoulIdRingsSkillsCooldowns()
        {
            var source = new Dictionary<string, string>
            {
                { SoulSaveCodec.KeySchemaVersion, "3" },
                { SoulSaveCodec.KeyLevel, "42" },
                { SoulSaveCodec.KeyExp, "1234.5" },
                { SoulSaveCodec.KeySpirit, "138.75" },
                { SoulSaveCodec.KeySoulId, "B18" },
                { SoulSaveCodec.KeySoulCategory, "beast" },
                { SoulSaveCodec.KeyModelTier, "2" },
                { SoulSaveCodec.KeyMastery, "67.25" },
                { SoulSaveCodec.KeyRerolls, "3" },
                { SoulSaveCodec.KeyRings, "1|423|stout;2|1760|flame,sharp" },
                { SoulSaveCodec.KeySkills, "B18|B18_active_1|魔虎爪|active|1|1|423||1||" },
                { SoulSaveCodec.KeyCooldowns, "1:5.5;4:12.0" }
            };

            var data = SoulSaveCodec.Decode(source, defaultSpirit: 50f, persistCooldowns: true);

            Assert.Equal("B18", data.SoulId);
            Assert.Equal("beast", data.SoulCategory);
            Assert.Equal(2, data.ModelTier);
            Assert.Equal(42, data.Level);
            Assert.Equal(67.25f, data.Mastery, 3);
            Assert.Equal(2, data.Rings.Count);
            Assert.Equal(423, data.Rings[0].Year);
            Assert.Equal(1760, data.Rings[1].Year);
            Assert.Equal(new[] { "stout" }, data.Rings[0].AffixIds);
            Assert.Equal(new[] { "flame", "sharp" }, data.Rings[1].AffixIds);
            Assert.Single(data.Skills);
            Assert.Equal("B18_active_1", data.Skills[0].SkillId);
            Assert.Equal("1:5.5;4:12.0", data.CooldownsText);
        }

        // ---------- 洗练 v2（2026-12-17 尘拍板）：新增 Variant.FullClearReroll ----------

        [Fact]
        public void Order_FullClearReroll_SameAsFullClear_NoHookStep()
        {
            // 洗练 v2 环/技能全清 ⇒ 无「保留环钩子」步（与旧 PreserveRings 的 7 步区分）
            Assert.Equal(new[]
            {
                SoulResetRules.StepDetachBeast,
                SoulResetRules.StepCollectSoulbound,
                SoulResetRules.StepEndTrueBody,
                SoulResetRules.StepClearRebinds,
                SoulResetRules.StepApplySoulId,
                SoulResetRules.StepSave
            }, SoulResetRules.FullClearRerollOrder);
            Assert.Equal(SoulResetRules.BuildPlan(SoulResetRules.Variant.FullClearReroll).Steps, SoulResetRules.FullClearRerollOrder);
            Assert.DoesNotContain(SoulResetRules.StepPreservedRingsHook, SoulResetRules.FullClearRerollOrder);
        }

        [Fact]
        public void Scope_FullClearReroll_ClearsSkillsRingsCooldowns()
        {
            var scope = SoulResetRules.ScopeFor(SoulResetRules.Variant.FullClearReroll);
            Assert.True(scope.HasFlag(SoulResetRules.ClearScope.Skills));
            Assert.True(scope.HasFlag(SoulResetRules.ClearScope.Rings));
            Assert.True(scope.HasFlag(SoulResetRules.ClearScope.Cooldowns));
            Assert.Equal(SoulResetRules.FullClearRerollScope, scope);
            Assert.Equal(SoulResetRules.FullClearScope, scope);
            // 反向：旧 PreserveRings 变体仍保留环保冷却（历史变体单测不被误改）
            var old = SoulResetRules.ScopeFor(SoulResetRules.Variant.PreserveRings);
            Assert.False(old.HasFlag(SoulResetRules.ClearScope.Rings));
            Assert.False(old.HasFlag(SoulResetRules.ClearScope.Cooldowns));
        }

        [Fact]
        public void MasteryAndRerollDelta_FullClearReroll_HalvedAndPlusOne()
        {
            // 尘拍板保留项：契合减半、洗练次数 +1
            Assert.Equal(0.5f, SoulResetRules.MasteryMultiplierFor(SoulResetRules.Variant.FullClearReroll));
            Assert.Equal(40f, SoulResetRules.ApplyMastery(80f, SoulResetRules.Variant.FullClearReroll), 3);
            Assert.Equal(1, SoulResetRules.RerollDeltaFor(SoulResetRules.Variant.FullClearReroll));
            Assert.Equal(SoulResetRules.FullClearRerollRerollDelta, 1);
        }

        [Fact]
        public void Plan_FullClearReroll_IsDerivedFromSingleSourceConstants()
        {
            var plan = SoulResetRules.BuildPlan(SoulResetRules.Variant.FullClearReroll);
            Assert.Equal(SoulResetRules.FullClearRerollScope, plan.Scope);
            Assert.Equal(SoulResetRules.FullClearRerollMasteryMultiplier, plan.MasteryMultiplier);
            Assert.Equal(SoulResetRules.FullClearRerollRerollDelta, plan.RerollDelta);
            Assert.Equal(SoulResetRules.FullClearRerollOrder, plan.Steps);
            Assert.Equal(SoulResetRules.Variant.FullClearReroll, plan.Variant);
        }

        [Fact]
        public void LevelClamp_ThreeBranches_Under10Unchanged_At10Unchanged_Above10To10()
        {
            // 洗练 v2 复用 SyncLevelAfterFullClear（LevelCap(0)=10）：高于 10 变 10（Exp 清零）、低于 10 不变、=10 不变
            Assert.False(SoulResetRules.SyncLevelAfterFullClear(1, 50f, 99, out int lv1, out float exp1));
            Assert.Equal(1, lv1);
            Assert.Equal(50f, exp1);

            Assert.False(SoulResetRules.SyncLevelAfterFullClear(7, 12.5f, 99, out int lv7, out float exp7));
            Assert.Equal(7, lv7);
            Assert.Equal(12.5f, exp7);

            Assert.False(SoulResetRules.SyncLevelAfterFullClear(10, 99f, 99, out int lv10, out float exp10));
            Assert.Equal(10, lv10);
            Assert.Equal(99f, exp10);

            Assert.True(SoulResetRules.SyncLevelAfterFullClear(11, 100f, 99, out int lv11, out float exp11));
            Assert.Equal(10, lv11);
            Assert.Equal(0f, exp11);

            Assert.True(SoulResetRules.SyncLevelAfterFullClear(95, 1234.5f, 99, out int lv95, out float exp95));
            Assert.Equal(10, lv95);
            Assert.Equal(0f, exp95);
        }

        [Fact]
        public void Execute_FullClearReroll_EndTrueBodyFailure_SkipsClearApplySave_Compensates()
        {
            // 真身退到一半失败（最重要角例）：清槽/清项/落盘全不执行，只停机补偿
            var actions = new RecordingActions();
            actions.FailAt = step => step == SoulResetRules.StepEndTrueBody;
            var audit = new RecordingAudit();

            var result = SoulResetRules.Execute(SoulResetRules.Variant.FullClearReroll, actions, audit);

            Assert.False(result.Success);
            Assert.Equal(SoulResetRules.StepEndTrueBody, result.FailedStep);
            Assert.Equal(new[]
            {
                SoulResetRules.StepDetachBeast,
                SoulResetRules.StepCollectSoulbound,
                SoulResetRules.StepEndTrueBody
            }, actions.Calls.ToArray());
            Assert.Equal(1, actions.CompensateCalls);
            Assert.Equal(SoulResetRules.StepEndTrueBody, actions.LastCompensateStep);
            Assert.Equal(0, actions.SaveCalls);
        }

        [Fact]
        public void Execute_FullClearReroll_SaveFailure_Compensates_NoSecondSave()
        {
            var actions = new RecordingActions();
            actions.FailAt = step => step == SoulResetRules.StepSave;

            var result = SoulResetRules.Execute(SoulResetRules.Variant.FullClearReroll, actions, new RecordingAudit());

            Assert.False(result.Success);
            Assert.Equal(SoulResetRules.StepSave, result.FailedStep);
            Assert.Equal(1, actions.SaveCalls); // 只尝试一次，失败后不重试、不二次落盘
            Assert.Equal(1, actions.CompensateCalls);
            Assert.Equal(SoulResetRules.StepSave, actions.LastCompensateStep);
            Assert.Equal(0, actions.HookCalls);
        }

        [Fact]
        public void DescribeFinalState_RerollV2Terminal_Rings0Skills0TrueBody0()
        {
            // 洗练 v2 终态（清技含 slot7 真身标记条目 + 清环）：LearnedSkills 整串清空 ⇒ 真身条目也不在
            var before = new List<SkillRefRecord>
            {
                SkillSlotRules.NewTrueBodyRecord("W01"),
                new SkillRefRecord { WuhunId = "W01", SkillId = "W01_A01", Name = "甲", Type = "active", Slot = 1, Order = 1 }
            };
            string encoded = SoulSaveCodec.EncodeSkills(before);
            Assert.Contains("truebody=1", SoulResetRules.DescribeFinalState("W01", 9, encoded));

            // 清项（Skills 分支 = LearnedSkills = ""）后的终态：环 0、技能 0、真身槽 0
            string after = SoulResetRules.DescribeFinalState("W02", 0, "");
            Assert.Equal("[SoulReset] final wuhun=W02 rings=0 skills=0 ids= truebody=0", after);
        }
    }
}
