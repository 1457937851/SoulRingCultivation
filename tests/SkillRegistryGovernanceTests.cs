using System;
using System.Collections.Generic;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // M8-14b 注册表治理集成锁：会话周期重拉（RequestResync 状态机）+ 新施放失败码人话覆盖。
    // 落盘/宿主路径（CommitServerWrite / LoadServerRegistry 钳制）离线不可测的部分走源码锁口径
    // （见本文件尾的 RuntimeSourceLocks）。
    // ============================================================================================
    public sealed class SkillRegistryGovernanceTests
    {
        private static SkillRegistryManifest ManifestOf(params string[] ids)
        {
            var manifest = new SkillRegistryManifest { DefVersion = 1 };
            for (int i = 0; i < ids.Length; i++)
            {
                manifest.Add(new SkillRegistryEntry(ids[i], new string('a', 64)));
            }
            return manifest;
        }

        private static SkillRegistrySyncSession SessionAtCompleted()
        {
            var session = new SkillRegistrySyncSession(ManifestOf());
            session.Tick(0f, out _);
            session.OnManifestReply(ManifestOf(), 0.1f); // 聚合一致 → 直接 Completed
            Assert.Equal(SkillRegistrySyncStage.Completed, session.Stage);
            return session;
        }

        // ============================================================================================
        // RequestResync：Completed 后可重开一轮；进行中/失败态不允许
        // ============================================================================================

        [Fact]
        public void RequestResync_FromCompleted_ReturnsToIdle_WithAdvancedVersion()
        {
            var session = SessionAtCompleted();
            var newLocal = ManifestOf("CUST_new");
            bool ok = session.RequestResync(newLocal, 7);
            Assert.True(ok);
            Assert.Equal(SkillRegistrySyncStage.Idle, session.Stage);
            Assert.Equal(7, session.ClientDefVersion);
            Assert.Same(newLocal, session.LocalManifest);
        }

        [Fact]
        public void RequestResync_ThenTick_RequestsManifestAgain()
        {
            var session = SessionAtCompleted();
            Assert.True(session.RequestResync(ManifestOf(), 3));
            SkillRegistryPullRequest request;
            var action = session.Tick(10f, out request);
            Assert.Equal(SkillRegistryTickAction.RequestManifest, action);
        }

        [Fact]
        public void RequestResync_WhilePulling_Rejected()
        {
            var session = new SkillRegistrySyncSession(ManifestOf());
            session.Tick(0f, out _);
            session.OnManifestReply(ManifestOf("CUST_a"), 0.1f); // 需要拉取 → Pulling
            Assert.Equal(SkillRegistrySyncStage.Pulling, session.Stage);
            Assert.False(session.RequestResync(ManifestOf(), 5));
            Assert.Equal(SkillRegistrySyncStage.Pulling, session.Stage);
        }

        [Fact]
        public void RequestResync_WhileIdle_Rejected()
        {
            var session = new SkillRegistrySyncSession(ManifestOf());
            Assert.Equal(SkillRegistrySyncStage.Idle, session.Stage);
            Assert.False(session.RequestResync(ManifestOf(), 5));
        }

        [Fact]
        public void RequestResync_NegativeVersion_ClampedToZero()
        {
            var session = SessionAtCompleted();
            Assert.True(session.RequestResync(ManifestOf(), -4));
            Assert.Equal(0, session.ClientDefVersion);
        }

        // ============================================================================================
        // 新施放失败码 → 人话非空（防「未知码兜底」吞掉新码）
        // ============================================================================================

        [Theory]
        [InlineData(SkillCastFailure.OverBudget)]
        [InlineData(SkillCastFailure.RateLimited)]
        [InlineData(SkillCastFailure.ConsentDeclined)]
        [InlineData(SkillCastFailure.RegistryRejected)]
        public void NewFailureCodes_HaveHumanText(SkillCastFailure code)
        {
            string text = SkillCastFailureRules.Describe(code, null);
            Assert.False(string.IsNullOrWhiteSpace(text));
            Assert.NotEqual("没能放出来", text); // 不能落进未知码兜底
        }

        [Theory]
        [InlineData(SkillCastFailure.OverBudget)]
        [InlineData(SkillCastFailure.RateLimited)]
        [InlineData(SkillCastFailure.ConsentDeclined)]
        [InlineData(SkillCastFailure.RegistryRejected)]
        public void NewFailureCodes_AreSilent(SkillCastFailure code)
        {
            // 信息性拒绝不响（与 NoSkillInSlot 同族显式表态）
            Assert.False(SkillCastFailureRules.WantsSound(code));
        }

        // ============================================================================================
        // 宿主源码锁：载入净化钳制 + 周期重拉 + 服务器写回（离线不可测部分按本仓范式读源码锁序）
        // ============================================================================================

        [Fact]
        public void Runtime_LoadServerRegistry_ClampsAndAudits()
        {
            string runtime = System.IO.File.ReadAllText(
                System.IO.Path.Combine(RepoRoot(), "src", "SkillRegistrySyncRuntime.cs"));
            int normalize = runtime.IndexOf("SkillRegistryMigration.NormalizeDefinitions", System.StringComparison.Ordinal);
            Assert.True(normalize >= 0, "LoadServerRegistry 缺规范化步骤");
            int clamp = runtime.IndexOf("ClampInPlace", System.StringComparison.Ordinal);
            Assert.True(clamp > normalize, "载入净化钳制必须位于规范化之后（先规范化再钳制）");
            Assert.Contains("DdGovernanceAudit.Log", runtime);
        }

        [Fact]
        public void Runtime_CompletedResync_UsesRequestResyncGate()
        {
            string runtime = System.IO.File.ReadAllText(
                System.IO.Path.Combine(RepoRoot(), "src", "SkillRegistrySyncRuntime.cs"));
            Assert.Contains("ResyncIntervalSeconds", runtime);
            int resyncCall = runtime.IndexOf("RequestResync", System.StringComparison.Ordinal);
            Assert.True(resyncCall >= 0, "周期重拉必须经 RequestResync（状态机门槛：仅 Completed 可重开）");
        }

        [Fact]
        public void Runtime_CommitServerWrite_ExistsAndPersists()
        {
            string runtime = System.IO.File.ReadAllText(
                System.IO.Path.Combine(RepoRoot(), "src", "SkillRegistrySyncRuntime.cs"));
            Assert.Contains("public static bool CommitServerWrite", runtime);
            int upsert = runtime.IndexOf("TryUpsert", System.StringComparison.Ordinal);
            int manifest = runtime.IndexOf("SkillRegistryManifestRules.Build(s_server.Definitions, s_server.DefVersion)", System.StringComparison.Ordinal);
            int write = runtime.IndexOf("AtomicWrite", System.StringComparison.Ordinal);
            Assert.True(upsert >= 0 && manifest > upsert && write > manifest,
                "写回顺序必须：TryUpsert → 重建清单 → 落盘（防清单与文件不一致）");
        }

        // ============================================================================================
        // P1-4 源码锁：治理档 lint options 三处同源（写门/入池门/编辑器都读同一 RuntimeLimits）
        // ============================================================================================

        [Fact]
        public void GovernanceLintOptions_HasAtLeastTwoProductionConsumers()
        {
            string catalog = System.IO.File.ReadAllText(
                System.IO.Path.Combine(RepoRoot(), "src", "Core", "SkillCatalog.cs"));
            string editing = System.IO.File.ReadAllText(
                System.IO.Path.Combine(RepoRoot(), "src", "Core", "SkillForgeEditing.cs"));
            // 入池门：Build 缺省回落读治理运行期限（不再 CustomLibrary 硬编码 10/30）
            Assert.Contains("SkillGovernanceRules.LintOptions(", catalog);
            Assert.Contains("SkillGovernanceRules.RuntimeLimits", catalog);
            Assert.DoesNotContain("lintOptions ?? SkillDefLintOptions.CustomLibrary", catalog);
            // 编辑器：BudgetLintOptions 读同一 RuntimeLimits（不再硬编码 DefaultThreshold）
            Assert.Contains("SkillGovernanceRules.RuntimeLimits", editing);
            Assert.DoesNotContain("BudgetThreshold = SkillForgeBudget.DefaultThreshold", editing);
            // 同步点：宿主 Limits() 现读 cfg 时写回 RuntimeLimits
            string config = System.IO.File.ReadAllText(
                System.IO.Path.Combine(RepoRoot(), "src", "SkillGovernanceConfig.cs"));
            Assert.Contains("SkillGovernanceRules.RuntimeLimits = v;", config);
        }

        [Fact]
        public void WriteService_ServerSideMirrorsLibraryAfterCommit()
        {
            // P1-2 源码锁：房主/单人写成功后必须同步本地库+重载消费面（否则禁用回滚、该技照旧能抽能放）
            string service = System.IO.File.ReadAllText(
                System.IO.Path.Combine(RepoRoot(), "src", "SkillRegistryWriteService.cs"));
            int commit = service.IndexOf("CommitServerWrite", System.StringComparison.Ordinal);
            int save = service.IndexOf("SkillForgeLibraryStore.Save(def)", StringComparison.Ordinal);
            int reload = service.IndexOf("SkillForgeLibraryStore.Reload()", StringComparison.Ordinal);
            int reloadDefs = service.IndexOf("SkillSystem.ReloadCustomDefinitions()", StringComparison.Ordinal);
            Assert.True(save > commit && reload > save && reloadDefs > reload,
                "写成功后必须 Save → Reload → ReloadCustomDefinitions（ApplyClientCache 同范式）");
        }

        private static string RepoRoot([System.Runtime.CompilerServices.CallerFilePath] string testFile = "")
        {
            string dir = System.IO.Path.GetDirectoryName(testFile);
            return System.IO.Path.GetFullPath(System.IO.Path.Combine(dir ?? ".", ".."));
        }
    }
}
