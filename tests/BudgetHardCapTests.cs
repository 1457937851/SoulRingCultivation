using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 【规格同步 · 2026-12-23 积分硬上限】尘拍板（B7 · T1）：
    //   剩余积分 < 0（余额不足）从「黄：仅参考不影响施放」改成**硬上限**——
    //   ① 保存（工坊 OnSaveToLibrary：LintForEdit(…, BudgetLintOptions()) 的 CanSave 红闸）
    //   ② 投稿（治理闸 Evaluate ② lint 红 → SkillRegistryWriteService 拒收 / 回执带原因）
    //   ③ 分享码导入（OnConfirmShareImport 的双闸 lint：编辑器口径 + 治理档口径）
    //   三处一律拦截；**施放不拦**（SkillSystem 只算分不拒绝，一行未动）；存量旧负分不做迁移/豁免。
    //
    // 本文件三层证据：
    //   A. 行为面（Core 纯函数可直测）：编辑器/导入两闸、用户库准入 RejectLintRed 的正/反例；
    //   B. 源码锁（宿主程序集 tests 载不进来）：面板保存/导入两处红闸顺序、写服务拒收、施放链不拒绝、面板无重黄专支；
    //   C. 既有测试锁同步见 SkillDefV3LintTests / SkillGovernanceRulesTests / ForgeIntegralPlayerTextLockTests /
    //      SkillForgeBudgetTests（均带 [规格同步 · 2026-12-23 积分硬上限] 标注）。
    // ============================================================================================
    public sealed class BudgetHardCapTests
    {
        // ---------------- 夹具 ----------------

        /// <summary>结构合法（过全部其它 lint 红门）但剩余积分为负的定义（DmgScale 10 + 三条 scale 10 伤害块）。</summary>
        private static SkillDefV3 OverBudgetActive(string skillId = "CUST_HARDCAP_PROBE")
        {
            SkillDefV3 def = BaseActive(skillId);
            def.DmgScale = 10f;
            for (int i = 0; i < 2; i++)
            {
                var p = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage };
                p.Params["scale"] = "10";
                def.Payloads.Add(p);
            }
            return def;
        }

        /// <summary>同样结构、但剩余积分充足的对照定义。</summary>
        private static SkillDefV3 HealthyActive(string skillId = "CUST_HARDCAP_HEALTHY")
        {
            return BaseActive(skillId);
        }

        private static SkillDefV3 BaseActive(string skillId)
        {
            var def = new SkillDefV3
            {
                SkillId = skillId,
                WuhunId = "W01",
                Name = "硬上限探针",
                School = "强攻",
                Kind = SkillDefKind.Active,
                // 零代价压力红门：主动须同时有 CD>0 与代价 → 探针统一 CD 5 + 魂力 10
                CostSpirit = 10f,
                Cd = 5f,
                Targeting = SkillTargeting.EnemyCone,
                Delivery = SkillDelivery.Instant,
            };
            def.TargetParams["radius"] = "5";
            def.TargetParams["range"] = "12";
            var payload = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage };
            payload.Params["scale"] = "1";
            def.Payloads.Add(payload);
            return def;
        }

        // ---------------- A1. 工坊保存闸（编辑器口径，含积分估值器） ----------------

        [Fact]
        public void EditorSaveGate_NegativeBudget_BlocksSave_HealthyPasses()
        {
            SkillDefV3 heavy = OverBudgetActive();
            Assert.True(SkillForgeBudget.Score(heavy).HasValue);
            Assert.True(SkillForgeBudget.Score(heavy).Value < 0f, "夹具失效：重定义剩余积分必须为负");

            SkillDefLintOptions opt = SkillForgeEditing.BudgetLintOptions();
            SkillDefLintReport r = SkillForgeEditing.LintForEdit(heavy, null, null, opt);
            Assert.False(r.CanSave);
            SkillDefLintIssue issue = r.Issues.Find(i => i.Code == SkillDefV3Lint.YBudgetOver);
            Assert.NotNull(issue);
            Assert.Equal(SkillDefLintSeverity.Red, issue.Severity);
            string intercept = SkillForgeEditing.InterceptionMessage(r);
            Assert.Contains("保存被拦截", intercept);
            Assert.Contains("余额不足", intercept);
            Assert.DoesNotContain("仅参考", intercept);

            SkillDefV3 light = HealthyActive();
            Assert.True(SkillForgeBudget.Score(light).Value >= 0f, "夹具失效：对照定义剩余积分必须 ≥ 0");
            SkillDefLintReport ok = SkillForgeEditing.LintForEdit(light, null, null, opt);
            Assert.True(ok.CanSave, "对照定义必须可保存：" + FirstRedText(ok));
            Assert.DoesNotContain(ok.Issues, i => i.Code == SkillDefV3Lint.YBudgetOver);
        }

        // ---------------- A2. 分享码导入双闸（编辑器口径 + 治理档口径） ----------------

        [Fact]
        public void ShareImportGates_NegativeBudget_BothReject_HealthyPasses()
        {
            SkillDefV3 heavy = OverBudgetActive();
            SkillDefLintReport editorGate = SkillForgeEditing.LintForEdit(heavy, null, null, SkillForgeEditing.BudgetLintOptions());
            SkillDefLintReport customGate = SkillDefV3Lint.LintSingle(heavy, SkillGovernanceRules.LintOptions(SkillGovernanceRules.RuntimeLimits));
            Assert.False(editorGate.CanSave);
            Assert.False(customGate.CanSave);
            Assert.Contains(customGate.Issues, i => i.Code == SkillDefV3Lint.YBudgetOver && i.Severity == SkillDefLintSeverity.Red);
            Assert.Contains("余额不足", SkillForgeEditing.InterceptionMessage(customGate));

            SkillDefV3 light = HealthyActive();
            Assert.True(SkillForgeEditing.LintForEdit(light, null, null, SkillForgeEditing.BudgetLintOptions()).CanSave);
            Assert.True(SkillDefV3Lint.LintSingle(light, SkillGovernanceRules.LintOptions(SkillGovernanceRules.RuntimeLimits)).CanSave);
        }

        // ---------------- A3. 用户库准入（加载/入池门的 RejectLintRed） ----------------

        [Fact]
        public void UserLibraryAdmission_NegativeBudget_RejectedWithReason_HealthyKept()
        {
            var rejections = new List<SkillUserLibraryAdmission.Rejection>();
            List<SkillDefV3> kept = SkillUserLibraryAdmission.RejectLintRed(
                new[] { OverBudgetActive(), HealthyActive() }, rejections);
            Assert.Single(kept);
            Assert.Equal("CUST_HARDCAP_HEALTHY", kept[0].SkillId);
            Assert.Single(rejections);
            Assert.Equal("CUST_HARDCAP_PROBE", rejections[0].SkillId);
            Assert.Equal(SkillDefV3Lint.YBudgetOver, rejections[0].Code);
            Assert.Contains("余额不足", rejections[0].ReasonZh);
            Assert.Contains("须 ≥ 0 才能保存", rejections[0].ReasonZh);
            Assert.DoesNotContain("仅参考", rejections[0].ReasonZh);
        }

        // ---------------- B1. 工坊保存：源码锁（lint CanSave 红闸在写服务之前） ----------------

        [Fact]
        public void SourceLock_PanelSave_GatedByLintRed_BeforeWriteService()
        {
            string panel = SourceLockKit.StripComments(File.ReadAllText(Path.Combine(RepoRoot(), "src", "SkillForgePanel.cs")));
            int start = panel.IndexOf("private static void OnSaveToLibrary()", StringComparison.Ordinal);
            Assert.True(start >= 0, "找不到 OnSaveToLibrary");
            int write = panel.IndexOf("SkillRegistryWriteService.TryWriteDefinition(def, out reason, out verdict)", start, StringComparison.Ordinal);
            Assert.True(write > start, "OnSaveToLibrary 里找不到写服务调用");
            string body = panel.Substring(start, write - start);
            // 编辑器口径双闸（都注入 SkillForgeBudget.Score）都必须在写服务之前拦下
            Assert.Contains("SkillForgeEditing.LintForEdit(def, s_workbench.BaselineSkillIds, s_workbench.CollectLibraryDefs(), SkillForgeEditing.BudgetLintOptions())", body);
            Assert.Contains("if (!report.CanSave)", body);
            Assert.Contains("ShowSaveInterception(report);", body);
            Assert.Contains("SkillDefV3Lint.LintSingle(def, SkillGovernanceRules.LintOptions(SkillGovernanceRules.RuntimeLimits))", body);
            Assert.Contains("if (!customGate.CanSave)", body);
        }

        // ---------------- B2. 分享码导入：源码锁（CanSave 红闸在 ApplyEditorDefinition 之前） ----------------

        [Fact]
        public void SourceLock_PanelShareImport_GatedByLintRed_BeforeApply()
        {
            string panel = SourceLockKit.StripComments(File.ReadAllText(Path.Combine(RepoRoot(), "src", "SkillForgePanel.cs")));
            int start = panel.IndexOf("private static void OnConfirmShareImport()", StringComparison.Ordinal);
            Assert.True(start >= 0, "找不到 OnConfirmShareImport");
            int apply = panel.IndexOf("s_workbench.ApplyEditorDefinition(def);", start, StringComparison.Ordinal);
            Assert.True(apply > start, "OnConfirmShareImport 里找不到 ApplyEditorDefinition");
            string body = panel.Substring(start, apply - start);
            Assert.Contains("SkillForgeEditing.LintForEdit(def, s_workbench.BaselineSkillIds, s_workbench.CollectLibraryDefs(), SkillForgeEditing.BudgetLintOptions())", body);
            Assert.Contains("if (!report.CanSave) { s_shareResult.text = ShareLintText(report); return; }", body);
            Assert.Contains("SkillDefV3Lint.LintSingle(def, SkillGovernanceRules.LintOptions(SkillGovernanceRules.RuntimeLimits))", body);
            Assert.Contains("if (!customGate.CanSave) { s_shareResult.text = ShareLintText(customGate); return; }", body);
        }

        // ---------------- B3. 投稿 / 写入：源码锁（不再有 accepted_budget_over） ----------------

        [Fact]
        public void SourceLock_WriteService_NegativeBudget_Rejected_NoAcceptedBudgetOver()
        {
            string write = SourceLockKit.StripComments(File.ReadAllText(Path.Combine(RepoRoot(), "src", "SkillRegistryWriteService.cs")));
            Assert.Contains("if (result.Verdict.BudgetOver)", write);
            Assert.Contains("result.Accepted = false;", write);
            Assert.Contains("result.ReasonZh = \"余额不足：剩余积分 \"", write);
            Assert.DoesNotContain("accepted_budget_over", write);
            Assert.DoesNotContain("BudgetNoteZh", write);
            Assert.DoesNotContain("仅参考", write);
            Assert.DoesNotContain("不影响施放", write);

            string sync = SourceLockKit.StripComments(File.ReadAllText(Path.Combine(RepoRoot(), "src", "SkillRegistrySyncRuntime.cs")));
            Assert.DoesNotContain("accepted_budget_over", sync);
            Assert.DoesNotContain("BudgetNoteZh", sync);
            Assert.Contains("if (!result.Accepted)", sync);
        }

        // ---------------- B4. 施放不拦：源码锁（SkillSystem 只算分不拒绝，一行未动） ----------------

        private static string CastBudgetBlock(string rawSkillSystem)
        {
            // 注：`// M8-10：放其他技能` 是注释，StripComments 后会消失 ⇒ 先按原文切段、再剔注释断代码。
            int start = rawSkillSystem.IndexOf("float? score = SkillForgeBudget.Score(budgetDef);", StringComparison.Ordinal);
            Assert.True(start >= 0, "找不到施放链积分判据");
            int end = rawSkillSystem.IndexOf("// M8-10：放其他技能", start, StringComparison.Ordinal);
            Assert.True(end > start, "找不到施放链判据段的下一个锚（M8-10 注释）");
            return SourceLockKit.StripComments(rawSkillSystem.Substring(start, end - start));
        }

        private static bool CastBlockHasNoReject(string block)
        {
            return block.Contains("score.Value < 0f")
                && block.Contains("s_auditedBudgetOverIds.Add(skill.SkillId ?? \"\")")
                && block.Contains("照常施放")
                && !block.Contains("return")
                && !block.Contains("SkillCastFailureFeedback")
                && !block.Contains("PlayerBudgetRules.Evaluate(");
        }

        [Fact]
        public void SourceLock_CastPath_NegativeBudget_DoesNotReject()
        {
            string block = CastBudgetBlock(File.ReadAllText(Path.Combine(RepoRoot(), "src", "SkillSystem.cs")));
            Assert.True(CastBlockHasNoReject(block), "施放链必须只算分不拒绝（只许一次性审计日志，禁止 return/失败提示）");
        }

        [Fact]
        public void SourceLock_CastPath_NegativeBudget_ReinjectedReject_IsCaught()
        {
            // 变异自证：把「只算分不拒绝」改成 return false ⇒ 锁必红
            string raw = File.ReadAllText(Path.Combine(RepoRoot(), "src", "SkillSystem.cs"));
            string mutated = raw.Replace(
                "DouluoPlugin.Log.LogWarning(\"[Skills] 额度闸已退役（只算分不拒绝）：\"",
                "return false; DouluoPlugin.Log.LogWarning(\"[Skills] 额度闸已退役（只算分不拒绝）：\"");
            Assert.True(mutated != raw, "变异自证：施放链日志锚未命中替换");
            Assert.False(CastBlockHasNoReject(CastBudgetBlock(mutated)), "施放链注入 return false 必须被锁判红");
        }

        // ---------------- B5. 面板：无重黄专支、负分走红 ----------------

        [Fact]
        public void SourceLock_PanelLintTag_NoHeavyYellowSpecialCase()
        {
            string panel = SourceLockKit.StripComments(File.ReadAllText(Path.Combine(RepoRoot(), "src", "SkillForgePanel.cs")));
            Assert.DoesNotContain("BudgetOverTagHex", panel);
            Assert.DoesNotContain("重黄", panel);
            Assert.DoesNotContain("仅参考", panel);
            Assert.DoesNotContain("不影响施放", panel);
            Assert.Contains("官方技标准分统一调整中", panel);
        }

        // ---------------- 工具 ----------------

        private static string FirstRedText(SkillDefLintReport report)
        {
            for (int i = 0; i < report.Issues.Count; i++)
            {
                if (report.Issues[i].Severity == SkillDefLintSeverity.Red) return report.Issues[i].Code + ": " + report.Issues[i].Message;
            }
            return "(无红)";
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
