using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// F12（D27 item11）新锁：即死开关关闭不清空 / 2A 越界回弹+红字 / lint 与写门与超帽改看 Enabled&amp;&amp;Execute /
    /// 编辑器 lint 方言单修 / 五层打开即死补 cost=15 / 面板写 false 入口。
    /// 全部纯 Core 行为断言（不读进程级静态注入面 ⇒ 不挂 [Collection]）。
    /// </summary>
    public sealed class FixBatchF12FinisherTests
    {
        // ============================================================================================
        // 一、① 关闭不清空：off 写 Enabled=false，其余窗口键 verbatim 不删字典
        // ============================================================================================

        [Fact]
        public void ExecuteToggleOff_WritesEnabledFalse_AndKeepsOtherKeysVerbatim()
        {
            SkillDefV3 def = DefWithBlockScale("1");
            def.FinisherWindow = new SkillDefFinisherWindowV3
            {
                Enabled = true,
                Trigger = SkillFinisherTrigger.LowHp,
                Execute = true,
                HpThreshold = 0.15f,
                Multiplier = 3f,
                Cost = 15f
            };

            // 走面板同一条写入口（meta effect.damage.execute = "0"）
            Assert.True(ForgePanelLayerMap.TryWrite(def, ForgeFieldMetaTable.LayerEffectDamage, "execute", "0"));
            Assert.False(def.FinisherWindow.Execute);
            Assert.False(def.FinisherWindow.Enabled);   // F12：关开关同时拨 Enabled=false
            // 其余键 verbatim（禁删字典 ≠ 禁改值）
            Assert.Equal(SkillFinisherTrigger.LowHp, def.FinisherWindow.Trigger);
            Assert.Equal(0.15f, def.FinisherWindow.HpThreshold);
            Assert.Equal(3f, def.FinisherWindow.Multiplier);
            Assert.Equal(15f, def.FinisherWindow.Cost);
            Assert.False(ForgePanelLayerMap.IsExecuteWindowActive(def));

            // 关态 execute 读 0、hp_threshold 不可读
            string v;
            Assert.True(ForgePanelLayerMap.TryRead(def, ForgeFieldMetaTable.LayerEffectDamage, "execute", out v));
            Assert.Equal("0", v);
            Assert.False(ForgePanelLayerMap.TryRead(def, ForgeFieldMetaTable.LayerEffectDamage, "hp_threshold", out v));

            // 再打开：可重建（块 scale 仍 "1" ∈ [0.5,3]），cost 保持 15
            Assert.True(ForgePanelLayerMap.TryWrite(def, ForgeFieldMetaTable.LayerEffectDamage, "execute", "1"));
            Assert.True(def.FinisherWindow.Enabled);
            Assert.True(def.FinisherWindow.Execute);
            Assert.Equal(SkillFinisherTrigger.LowHp, def.FinisherWindow.Trigger);
            Assert.Equal(15f, def.FinisherWindow.Cost);
        }

        [Fact]
        public void ExecuteToggleOff_NoWindow_StillReturnsTrue_NoAlloc()
        {
            SkillDefV3 def = DefWithBlockScale("1");
            Assert.True(ForgePanelLayerMap.TryWriteExecuteToggle(def, false));
            Assert.Null(def.FinisherWindow);
        }

        // ============================================================================================
        // 二、② 2A：块 scale 不在 [0.5,3] ⇒ 拒绝切换（回弹）+ 红字原因；不静默丢成 1 / 不钉 "1"
        // ============================================================================================

        [Theory]
        [InlineData("5")]
        [InlineData("4.0")]
        [InlineData("0.25")]
        [InlineData("0")]
        [InlineData("-2")]
        [InlineData("abc")]
        public void ExecuteToggleOn_OutOfRangeScale_RejectsWithoutMutating_AndGivesReason(string scale)
        {
            SkillDefV3 def = DefWithBlockScale(scale);

            string error;
            Assert.False(ForgePanelLayerMap.TryWriteExecuteToggle(def, true, out error));
            Assert.Null(def.FinisherWindow);                       // 不建/不改窗口
            Assert.Equal(scale, def.Payloads[0].Params["scale"]);   // 不钉 "1"（不静默丢倍率）
            Assert.Contains("处决倍率上限3", error);                 // 红字文案要点
            Assert.Contains("0.5", error);
            Assert.Contains("3", error);

            // TryWrite 派生槽同口径拒绝（面板走这里也是 false）
            Assert.False(ForgePanelLayerMap.TryWrite(def, ForgeFieldMetaTable.LayerEffectDamage, "execute", "1"));
            Assert.Null(def.FinisherWindow);
            Assert.Equal(scale, def.Payloads[0].Params["scale"]);
        }

        [Theory]
        [InlineData("0.5")]
        [InlineData("1")]
        [InlineData("2.5")]
        [InlineData("3")]
        public void ExecuteToggleOn_InRangeScale_AdoptsMultiplier_AndPinsBlockToOne(string scale)
        {
            SkillDefV3 def = DefWithBlockScale(scale);
            string error;
            Assert.True(ForgePanelLayerMap.TryWriteExecuteToggle(def, true, out error));
            Assert.Equal("", error);
            Assert.Equal(float.Parse(scale, System.Globalization.CultureInfo.InvariantCulture), def.FinisherWindow.Multiplier);
            Assert.Equal("1", def.Payloads[0].Params["scale"]);
            Assert.Equal(SkillFinisherRules.ExecuteMinCost, def.FinisherWindow.Cost);
        }

        [Fact]
        public void ExecuteToggleOn_MissingScaleKey_TreatedAsNeutralAndPinsOne()
        {
            SkillDefV3 def = new SkillDefV3 { Kind = SkillDefKind.Active, SkillId = "dd_custom_f12_noscale" };
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });
            Assert.True(ForgePanelLayerMap.TryWriteExecuteToggle(def, true, out string error));
            Assert.Equal("", error);
            Assert.Equal("1", def.Payloads[0].Params["scale"]);
            Assert.Equal(1f, def.FinisherWindow.Multiplier);
        }

        // ============================================================================================
        // 三、附带：五层打开即死补 cost=15（否则 lint 红 finisher_execute_cost_low）
        // ============================================================================================

        [Fact]
        public void ExecuteToggleOn_FillsExecuteMinCost_KeepsHigherDeclaredCost()
        {
            SkillDefV3 def = DefWithBlockScale("2");
            Assert.True(ForgePanelLayerMap.TryWriteExecuteToggle(def, true));
            Assert.Equal(SkillFinisherRules.ExecuteMinCost, def.FinisherWindow.Cost);
            Assert.Equal(15f, def.FinisherWindow.Cost);
            // 补完地板后不再撞 finisher_execute_cost_low 红
            SkillDefLintReport report = SkillDefV3Lint.LintSingle(def);
            Assert.DoesNotContain(report.Issues, i => i.Code == SkillDefV3Lint.RFinisherExecuteCostLow);

            // 已有更高声明 cost 不被压低
            SkillDefV3 rich = DefWithBlockScale("2");
            rich.FinisherWindow = new SkillDefFinisherWindowV3
            {
                Enabled = false,
                Trigger = SkillFinisherTrigger.LowHp,
                Execute = false,
                HpThreshold = 0.2f,
                Multiplier = 1f,
                Cost = 40f
            };
            Assert.True(ForgePanelLayerMap.TryWriteExecuteToggle(rich, true));
            Assert.Equal(40f, rich.FinisherWindow.Cost);
        }

        // ============================================================================================
        // 四、③ lint 改看 Enabled&&Execute：off / 旧残留不再报黄/红；激活即死才报
        // ============================================================================================

        [Fact]
        public void Lint_ResidualEnabledWithoutExecute_ReportsNoFinisherIssue_ActiveStillYellows()
        {
            // 解码同形：群体（enemy_line）+ 0.3 超群体帽 0.1 + Enabled=true / Execute=false
            SkillDefV3 residual = GroupDef("dd_custom_f12_residual", enabled: true, execute: false, hp: 0.3f);
            SkillDefLintOptions builtinDialect = SkillGovernanceRules.LintOptions(SkillGovernanceLimitValues.Defaults, false);

            SkillDefLintReport residualReport = SkillDefV3Lint.LintSingle(residual, builtinDialect);
            Assert.DoesNotContain(residualReport.Issues, i => i.Field != null && i.Field.StartsWith("finisher_window", StringComparison.Ordinal));
            Assert.True(residualReport.CanSave);

            // 正向对照：同一份 + Execute=true ⇒ 仍出内置方言黄码（不是把判据整个删掉）
            SkillDefV3 active = GroupDef("dd_custom_f12_active", enabled: true, execute: true, hp: 0.3f);
            SkillDefLintReport activeReport = SkillDefV3Lint.LintSingle(active, builtinDialect);
            Assert.Contains(activeReport.Issues, i => i.Code == SkillDefV3Lint.YFinisherThresholdGroupCap
                && i.Severity == SkillDefLintSeverity.Yellow);
        }

        [Fact]
        public void WriteGate_ResidualEnabledWithoutExecute_IsAccepted_ActiveOverCapStillRejected()
        {
            SkillDefV3 residual = GroupDef("dd_custom_f12_gate_residual", enabled: true, execute: false, hp: 0.3f);
            SkillGovernanceVerdict ok = SkillGovernanceRules.Evaluate(residual, 0, SkillGovernanceLimitValues.Defaults, true);
            Assert.True(ok.Accepted, "关闭即死的旧残留不应再被写门处决线帽红拒：" + SkillGovernanceRules.ComposeRejectMessage(ok));

            SkillDefV3 active = GroupDef("dd_custom_f12_gate_active", enabled: true, execute: true, hp: 0.3f);
            SkillGovernanceVerdict rejected = SkillGovernanceRules.Evaluate(active, 0, SkillGovernanceLimitValues.Defaults, true);
            Assert.False(rejected.Accepted);
            Assert.Equal(SkillGovernanceRejectCode.FinisherThreshold, rejected.Code);
        }

        // ============================================================================================
        // 五、③ 编辑器 lint 方言单修 + 管理库自定义实判 + 面板源码锁
        // ============================================================================================

        [Fact]
        public void EditorBudgetLintOptions_SetsCustomSkillIdShape_NoBuiltinDialectYellow()
        {
            SkillDefLintOptions options = SkillForgeEditing.BudgetLintOptions();
            Assert.True(options.RequireCustomSkillIdShape);
            Assert.False(options.RejectBaselineVariantShape); // 只开 id 形态旗标，不动变体形态红（内置模板可编辑）

            // 自定义技能超群体帽（Execute=true）在编辑器口径下不再出内置方言黄码
            SkillDefV3 active = GroupDef("dd_custom_f12_editor_dialect", enabled: true, execute: true, hp: 0.3f);
            SkillDefLintReport editorReport = SkillDefV3Lint.LintSingle(active, options);
            Assert.DoesNotContain(editorReport.Issues, i => i.Code == SkillDefV3Lint.YFinisherThresholdGroupCap);

            // 方言旗标真的生效：规范基线形态 id 在编辑器口径下判红（自定义不得占基线名）
            SkillDefV3 baselineName = DefWithBlockScale("1");
            baselineName.SkillId = "W01_A03";
            SkillDefLintReport badId = SkillDefV3Lint.LintSingle(baselineName, options);
            Assert.Contains(badId.Issues, i => i.Code == SkillDefV3Lint.RSkillIdBaselineShape
                && i.Severity == SkillDefLintSeverity.Red);
        }

        [Fact]
        public void SourceLocks_F12_SingleSourcesPinned()
        {
            string map = SourceLockKit.StripComments(Src("src", "Core", "ForgePanelLayerMap.cs"));
            Assert.Contains("window.Execute = false;", map);
            Assert.Contains("window.Enabled = false;", map);
            Assert.Contains("SkillFinisherRules.ExecuteMinCost", map);
            Assert.Contains("处决倍率上限3", map);
            Assert.Contains("TryWriteExecuteToggle(SkillDefV3 def, bool on, out string error)", map);

            string lint = SourceLockKit.StripComments(Src("src", "Core", "SkillDefV3Lint.cs"));
            Assert.Contains("if (window == null || !window.Enabled || !window.Execute) return;", lint);

            string gate = SourceLockKit.StripComments(Src("src", "Core", "SkillGovernanceRules.cs"));
            Assert.Contains("def.FinisherWindow != null && def.FinisherWindow.Enabled && def.FinisherWindow.Execute", gate);

            string balance = SourceLockKit.StripComments(Src("src", "Core", "SkillIntegralBalanceRules.cs"));
            Assert.Contains("window.Enabled && window.Execute && window.HpThreshold > 0f", balance);
            Assert.Contains("!SkillUserLibraryAdmission.IsBaselineIdShape(def.SkillId)", balance);
            Assert.DoesNotContain("TryCheckFinisherThreshold(def, window.HpThreshold, v, false,", balance);

            string editing = SourceLockKit.StripComments(Src("src", "Core", "SkillForgeEditing.cs"));
            string budget = SourceLockKit.ExtractMethodBody(editing, "public static SkillDefLintOptions BudgetLintOptions()");
            Assert.Contains("RequireCustomSkillIdShape = true,", budget);

            string panel = SourceLockKit.StripComments(Src("src", "SkillForgePanel.cs"));
            string toggleBody = SourceLockKit.ExtractMethodBody(panel, "private static void OnMetaToggleCycle(");
            Assert.Contains("TryWriteExecuteToggle(def, !on, out writeError)", toggleBody);
            Assert.Contains("SetRowError(row, string.IsNullOrEmpty(writeError) ? \"当前组合下不可写\" : writeError)", toggleBody);
        }

        // ============================================================================================
        // 夹具
        // ============================================================================================

        private static SkillDefV3 DefWithBlockScale(string scale)
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "dd_custom_f12_fixture",
                WuhunId = "W01",
                School = "强攻",
                Name = "F12 夹具",
                Cd = 5f,
                CostSpirit = 10f
            };
            var block = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage };
            block.Params["scale"] = scale;
            block.Params["type"] = "slash";
            def.Payloads.Add(block);
            return def;
        }

        /// <summary>群体形态（enemy_line ⇒ H10 Group，群体帽 0.1）夹具；写门其余门全过。</summary>
        private static SkillDefV3 GroupDef(string id, bool enabled, bool execute, float hp)
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = id,
                WuhunId = "W01",
                School = "强攻",
                Name = "F12 群体夹具",
                CostSpirit = 10f,
                Cd = 5f,
                Targeting = SkillTargeting.EnemyLine,
                Delivery = SkillDelivery.PersistentZone,
                FinisherWindow = new SkillDefFinisherWindowV3
                {
                    Enabled = enabled,
                    Trigger = SkillFinisherTrigger.LowHp,
                    Execute = execute,
                    HpThreshold = hp,
                    Multiplier = 1f,
                    Cost = execute ? 15f : 0f
                }
            };
            def.TargetParams["angle"] = "45";
            def.TargetParams["range"] = "8";
            def.DeliveryParams["duration"] = "5";
            var block = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage };
            block.Params["scale"] = "1";
            block.Params["type"] = "slash";
            def.Payloads.Add(block);
            return def;
        }

        private static string Src(params string[] parts)
        {
            string root = RepoRoot();
            foreach (string part in parts) root = Path.Combine(root, part);
            return File.ReadAllText(root).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
