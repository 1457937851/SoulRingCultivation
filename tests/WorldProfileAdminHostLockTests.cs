using System;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Xunit;

namespace DouluoDalu.Tests
{
    // 世界档案页签（mp-world-store / spec-world-profiles-ui §5.1 B）：宿主源码锁 + AdminPanel 源码锁。
    public sealed class WorldProfileAdminHostLockTests
    {
        private const string HostFile = "WorldProfileAdminHost.cs";
        private const string PanelFile = "AdminPanel.cs";

        // ---------- 1. 新宿主文件零异常拦截/零任务异步/不在 catch 基线 ----------

        [Fact]
        public void L1_NewHostFile_ZeroCatch_NoTaskThreadAsync_NotInCatchBaseline()
        {
            string baseline = ReadSource("dev", "baselines", "catch_baseline.json");
            string code = Stripped("src", HostFile);
            Assert.Empty(Regex.Matches(code, @"\bcatch\b"));
            Assert.Equal(0, CountOf(code, "Task.Run"));
            Assert.Equal(0, CountOf(code, "Thread"));
            Assert.Equal(0, CountOf(code, "async"));
            Assert.Equal(0, CountOf(code, "System.Threading"));
            Assert.DoesNotContain(HostFile, baseline);
            // 不出现任何令牌前缀字面（前缀单源在 WorldIdentityRules）
            Assert.DoesNotContain("\"steam:\"", code);
            Assert.DoesNotContain("\"local:\"", code);
            Assert.DoesNotContain("\"pf:\"", code);
            Assert.DoesNotContain("\"peer:\"", code);
            // 不写门禁判断（门禁单源 AdminPanelRules.CanExecute）
            Assert.DoesNotContain("Terminal.m_cheat", code);
            Assert.DoesNotContain("ZNet.instance", code);
        }

        // ---------- 2. Rebind 方法体顺序锁 ----------

        [Fact]
        public void L2_Rebind_BodyOrder_ValidateThenMarkDirtyThenBindingsThenAuditThenFlush()
        {
            string host = Stripped("src", HostFile);
            string rebind = SourceLockKit.ExtractMethodBody(host,
                "public static string Rebind(string fromPlayerId, string toPlayerId, string actor)");
            int apply = rebind.IndexOf("WorldProfileAdminRules.ApplyRebind(", StringComparison.Ordinal);
            int okGate = rebind.IndexOf("if (!o.Ok) return", StringComparison.Ordinal);
            int dirty = rebind.IndexOf("WorldProfileStore.MarkProfileDirty(o.ToKey)", StringComparison.Ordinal);
            int bindDirty = rebind.IndexOf("WorldProfileStore.MarkBindingsDirty()", StringComparison.Ordinal);
            int audit = rebind.IndexOf("AdminAuditLog.Log(WorldIdentityRules.AuditOpRebind,", StringComparison.Ordinal);
            int flush = rebind.IndexOf("WorldProfileRuntime.FlushForced();", StringComparison.Ordinal);
            Assert.True(apply > 0 && okGate > apply && dirty > okGate && bindDirty > dirty
                && audit > bindDirty && flush > audit,
                "Rebind 顺序：ApplyRebind → 拒绝早退 → MarkProfileDirty(o.ToKey) → MarkBindingsDirty → 审计 world_rebind → FlushForced");
            Assert.Contains("o.ToKey", rebind);
            Assert.Contains("if (o.UnboundRecorded) WorldProfileStore.MarkBindingsDirty();", rebind);
            // 审计 detail 带 fromKey/toKey/dataKeys/foodKeys/unbound，且不写完整令牌
            Assert.Contains("\"fromKey=\" + o.FromKey", rebind);
            Assert.Contains("\" toKey=\" + o.ToKey", rebind);
            Assert.Contains("\" dataKeys=\" + o.MovedDataKeys", rebind);
            Assert.Contains("\" foodKeys=\" + o.MovedFoodKeys", rebind);
            Assert.DoesNotContain("MaskToken", rebind);
            // 保存失败不谎报成功：MarkProfileDirty 失败分支走 failed 审计并回 SaveFailedZh
            string fail = SourceLockKit.ExtractMethodBody(host,
                "private static string FailRebind(string fromPlayerId, string toPlayerId, string actor, RebindOutcome o)");
            Assert.Contains("\"failed\"", fail);
            Assert.Contains("WorldProfileAdminRules.SaveFailedZh", fail);
        }

        // ---------- 3. Unbind：面板专用 reason + 成功才 FlushForced ----------

        [Fact]
        public void L3_Unbind_UsesPanelReason_AndFlushesAfterSuccess()
        {
            string host = Stripped("src", HostFile);
            string unbind = SourceLockKit.ExtractMethodBody(host, "public static string Unbind(string playerId, string actor)");
            Assert.Contains("WorldIdentityHost.UnbindPlayer(playerId, WorldProfileAdminRules.PanelUnbindReason,", unbind);
            Assert.Contains("PanelUnbindReason", host);
            Assert.Contains("public const string PanelUnbindReason = \"panel_unbind\";",
                Stripped("src", "Core/WorldProfileAdminRules.cs"));
            int unbindCall = unbind.IndexOf("WorldIdentityHost.UnbindPlayer(", StringComparison.Ordinal);
            int earlyOut = unbind.IndexOf("if (!ok) return", StringComparison.Ordinal);
            int flush = unbind.IndexOf("WorldProfileRuntime.FlushForced();", StringComparison.Ordinal);
            Assert.True(unbindCall > 0 && earlyOut > unbindCall && flush > earlyOut, "解绑：失败早退 → 成功才 FlushForced");
            Assert.Contains("WorldProfileAdminRules.UnbindNotBoundZh", unbind);
            Assert.Contains("WorldProfileAdminRules.UnbindDoneZh(playerId)", unbind);
        }

        // ---------- 4. ClearProfile / ClearAccountByToken：选择复用 + 顺序锁 ----------

        [Fact]
        public void L4_ClearProfile_And_ClearAccount_OrderAndReuse()
        {
            string host = Stripped("src", HostFile);

            string one = SourceLockKit.ExtractMethodBody(host, "public static string ClearProfile(string playerId, string actor)");
            Assert.Contains("WorldAdminManageRules.CollectProfileKeysByPlayerId(doc, playerId)", one);
            Assert.Contains("WorldProfileStore.RemoveProfile(keys[i])", one);
            Assert.Contains("WorldIdentityRules.TryUnbind(bdoc, playerId, WorldAdminManageRules.PurgeReasonDd, nowUnix)", one);
            Assert.Contains("WorldProfileStore.MarkBindingsDirty();", one);
            Assert.Contains("AdminAuditLog.Log(WorldIdentityRules.AuditOpPurge,", one);
            Assert.Contains("WorldProfileRuntime.FlushForced();", one);
            int rm1 = one.IndexOf("WorldProfileStore.RemoveProfile(", StringComparison.Ordinal);
            int ub1 = one.IndexOf("WorldIdentityRules.TryUnbind(", StringComparison.Ordinal);
            int md1 = one.IndexOf("WorldProfileStore.MarkBindingsDirty();", StringComparison.Ordinal);
            int au1 = one.IndexOf("AdminAuditLog.Log(WorldIdentityRules.AuditOpPurge,", StringComparison.Ordinal);
            int fl1 = one.IndexOf("WorldProfileRuntime.FlushForced();", StringComparison.Ordinal);
            Assert.True(rm1 > 0 && ub1 > rm1 && md1 > ub1 && au1 > md1 && fl1 > au1,
                "清除档案顺序：RemoveProfile → TryUnbind → MarkBindingsDirty → 审计 world_purge → FlushForced");
            Assert.Contains("\"single\"", one);

            string batch = SourceLockKit.ExtractMethodBody(host, "public static string ClearAccountByToken(string token, string actor)");
            Assert.Contains("WorldAdminManageRules.CollectProfileKeysByToken(doc, token)", batch);
            Assert.Contains("WorldAdminManageRules.CollectBindingPlayerIdsByToken(bdoc, token)", batch);
            Assert.Contains("WorldProfileStore.RemoveProfile(keys[i])", batch);
            Assert.Contains("WorldIdentityRules.TryUnbind(bdoc, bindingIds[i], WorldAdminManageRules.PurgeReasonDd, nowUnix)", batch);
            Assert.Contains("WorldProfileStore.MarkBindingsDirty();", batch);
            Assert.Contains("AdminAuditLog.Log(WorldIdentityRules.AuditOpPurge,", batch);
            Assert.Contains("WorldProfileRuntime.FlushForced();", batch);
            int rm2 = batch.IndexOf("WorldProfileStore.RemoveProfile(", StringComparison.Ordinal);
            int ub2 = batch.IndexOf("WorldIdentityRules.TryUnbind(", StringComparison.Ordinal);
            int md2 = batch.IndexOf("WorldProfileStore.MarkBindingsDirty();", StringComparison.Ordinal);
            int au2 = batch.IndexOf("AdminAuditLog.Log(WorldIdentityRules.AuditOpPurge,", StringComparison.Ordinal);
            int fl2 = batch.IndexOf("WorldProfileRuntime.FlushForced();", StringComparison.Ordinal);
            Assert.True(rm2 > 0 && ub2 > rm2 && md2 > ub2 && au2 > md2 && fl2 > au2,
                "清除账号全部顺序：RemoveProfile → TryUnbind → MarkBindingsDirty → 审计 world_purge → FlushForced");
            Assert.Contains("\"token:\" + masked", batch);
            Assert.Contains("\"batch\"", batch);
            Assert.Contains("WorldIdentityHost.MaskToken(token)", batch);
        }

        // ---------- 5. 只读面：CanManage / 状态文案 / 行视图 ----------

        [Fact]
        public void L5_ReadOnlySurface_CanManage_Status_RowsAndTargets()
        {
            string host = Stripped("src", HostFile);
            string can = SourceLockKit.ExtractMethodBody(host, "public static bool CanManage()");
            Assert.Contains("WorldProfileStore.IsInitialized", can);
            Assert.Contains("WorldProfileStore.IsServerProcess", can);
            Assert.Contains("WorldProfileStore.IsWritable", can);
            string label = SourceLockKit.ExtractMethodBody(host, "public static string StatusLabelZh()");
            Assert.Contains("WorldProfileAdminRules.NotReadyLabelZh", label);
            Assert.Contains("WorldProfileAdminRules.ReadOnlyLabelZh", label);
            Assert.Contains("WorldProfileAdminRules.WritableLabelZh", label);
            string rows = SourceLockKit.ExtractMethodBody(host, "public static List<WorldProfileRow> BuildRowsView()");
            Assert.Contains("WorldProfileAdminRules.BuildRows(WorldProfileStore.Profiles, WorldProfileStore.Bindings,", rows);
            Assert.Contains("WorldProfileStore.NowUnixSeconds()", rows);
            Assert.Contains("TimeZoneInfo.Local.GetUtcOffset(", rows);
            string targets = SourceLockKit.ExtractMethodBody(host, "public static List<RebindTargetRow> BuildRebindTargets(string fromPlayerId)");
            Assert.Contains("WorldProfileAdminRules.BuildRebindTargets(WorldProfileStore.Profiles, fromPlayerId)", targets);
        }

        // ---------- 6. AdminPanel 源码锁：三态页签 + 两弹窗 + 二次确认收口 ----------

        [Fact]
        public void L6_AdminPanel_ThreeTabs_WorldsPage_AndConfirmFlow()
        {
            string panel = Stripped("src", PanelFile);
            Assert.Contains("\"TabWorlds\"", panel);
            Assert.Contains("\"世界档案\"", panel);
            Assert.Contains("private static void ShowTab(int tab)", panel);
            Assert.Contains("ShowTab(TabOps)", panel);
            Assert.Contains("ShowTab(TabTemplates)", panel);
            Assert.Contains("ShowTab(TabWorlds)", panel);
            Assert.Contains("LeftX + 276f", panel);
            int worldsBuild = panel.IndexOf("BuildWorldsTab();", StringComparison.Ordinal);
            int rebindBuild = panel.IndexOf("BuildRebindOverlay();", StringComparison.Ordinal);
            int confirmBuild = panel.IndexOf("BuildConfirmOverlay();", StringComparison.Ordinal);
            Assert.True(worldsBuild > 0 && rebindBuild > 0 && confirmBuild > 0
                && worldsBuild < confirmBuild && rebindBuild < confirmBuild,
                "BuildConfirmOverlay 必须最后调（改绑弹窗与确认弹窗都 SetAsLastSibling）");

            string showConfirm = SourceLockKit.ExtractMethodBody(panel,
                "private static void ShowConfirm(string title, string body, Action onYes, Color? bodyColor = null)");
            Assert.Contains("bodyColor ?? Color.white", showConfirm);

            string clearProfile = SourceLockKit.ExtractMethodBody(panel,
                "private static void OnWorldClearProfile(string key, string playerId)");
            Assert.Contains("ShowConfirm(", clearProfile);
            string clearAccount = SourceLockKit.ExtractMethodBody(panel,
                "private static void OnWorldClearAccount(string key)");
            Assert.Contains("ShowConfirm(", clearAccount);
            string rebindConfirm = SourceLockKit.ExtractMethodBody(panel, "private static void OnRebindConfirm()");
            Assert.Contains("ShowConfirm(", rebindConfirm);
            Assert.Contains("ConfirmRebindBodyZh", rebindConfirm);
            string unbind = SourceLockKit.ExtractMethodBody(panel,
                "private static void OnWorldUnbind(string key, string playerId)");
            Assert.DoesNotContain("ShowConfirm(", unbind);

            // 监听补（尘拍 2026-12-20）：范围说明行 + 列头/滚屏避让坐标；两颗清除钮区分文案单源
            Assert.Contains("WorldProfileAdminRules.ScopeNoteZh", panel);
            Assert.Contains("new Vector2(0f, 70f), new Vector2(928f, 466f)", panel);
            Assert.Contains("WorldProfileAdminRules.ClearProfileBtnZh", panel);
            Assert.Contains("WorldProfileAdminRules.ClearAccountBtnZh", panel);
        }

        // ---------- 7. 调用面锁 + 单 catch 入口 ----------

        [Fact]
        public void L7_AdminPanel_WorldPage_CallsHostOnly_AndSingleLoggedCatch()
        {
            string panel = Stripped("src", PanelFile);
            Assert.DoesNotContain("WorldProfileStore.RemoveProfile(", panel);
            Assert.DoesNotContain("WorldIdentityRules.TryUnbind(", panel);

            string[] worldMethods =
            {
                "private static void BuildWorldsTab()",
                "private static void RefreshWorldsTab()",
                "private static void RebuildWorldRows(List<WorldProfileRow> rows)",
                "private static void OnWorldUnbind(string key, string playerId)",
                "private static void OnWorldClearProfile(string key, string playerId)",
                "private static void OnWorldClearAccount(string key)",
                "private static void OnWorldRebindPick(string key, string playerId)",
                "private static void ShowRebindOverlay(string fromKey)",
                "private static void HideRebindOverlay()",
                "private static void RebuildRebindTargetRows(string fromPid)",
                "private static void OnRebindPickTarget(string pid)",
                "private static void OnRebindConfirm()",
                "private static void RunWorldOp(Func<string> action)",
                "private static void BuildRebindOverlay()"
            };
            foreach (string sig in worldMethods)
            {
                string body = SourceLockKit.ExtractMethodBody(panel, sig);
                Assert.DoesNotContain("AdminAuditLog", body);
                Assert.DoesNotContain("WorldProfileStore.RemoveProfile(", body);
                Assert.DoesNotContain("WorldIdentityRules.", body);
            }
            // 写操作全部走 WorldProfileAdminHost（不直碰存储/审计）
            Assert.Contains("WorldProfileAdminHost.Unbind(",
                SourceLockKit.ExtractMethodBody(panel, "private static void OnWorldUnbind(string key, string playerId)"));
            Assert.Contains("WorldProfileAdminHost.ClearProfile(",
                SourceLockKit.ExtractMethodBody(panel, "private static void OnWorldClearProfile(string key, string playerId)"));
            Assert.Contains("WorldProfileAdminHost.ClearAccountByToken(",
                SourceLockKit.ExtractMethodBody(panel, "private static void OnWorldClearAccount(string key)"));
            Assert.Contains("WorldProfileAdminHost.Rebind(",
                SourceLockKit.ExtractMethodBody(panel, "private static void OnRebindConfirm()"));
            // 单一带日志 catch 入口（RunWorldOp）；其余新方法零 catch
            string run = SourceLockKit.ExtractMethodBody(panel, "private static void RunWorldOp(Func<string> action)");
            Assert.True(Regex.Matches(run, @"\bcatch\b").Count == 1, "RunWorldOp 应恰有一个带日志 catch");
            Assert.Contains("DouluoPlugin.Log.LogWarning(", run);
            foreach (string sig in worldMethods)
            {
                if (sig == "private static void RunWorldOp(Func<string> action)") continue;
                Assert.DoesNotContain("catch", SourceLockKit.ExtractMethodBody(panel, sig));
            }
            // 允许调 Core 规则（弹窗渲染/状态）
            Assert.Contains("WorldProfileAdminRules.", panel);
        }

        // ---------- 8. 目录锁 + 不动命令面 ----------

        [Fact]
        public void L8_Catalog_AdminTabWorlds_AndNoNewConsoleCommands()
        {
            string catalog = ReadSource("src", "Core", "UiProbeCatalog.cs");
            Assert.Contains("AddFixed(list, \"admin.tab.worlds\", \"admin\", UiProbeCategory.RealTab, \"A\", ExpectAlwaysEnabled, \"src/AdminPanel.cs:", catalog);
            string panel = Stripped("src", PanelFile);
            Assert.Contains("case \"admin.tab.worlds\": return s_tabWorlds;", panel);
            // 不动命令面：本批新文件与 AdminPanel 均不注册任何控制台命令（命令数当时仍 158；后 2026-12-21 +1 dd_worldrebind ⇒ 159）
            foreach (string rel in new[] { "Core/WorldProfileAdminRules.cs", HostFile, PanelFile })
            {
                string code = Stripped("src", rel);
                Assert.DoesNotContain("RegisterAdminCheat(", code);
                Assert.DoesNotContain("RegisterReadOnly(", code);
            }
        }

        // ---------- helpers ----------

        private static string Stripped(params string[] parts)
        {
            return SourceLockKit.StripComments(ReadSource(parts));
        }

        private static int CountOf(string text, string needle)
        {
            int count = 0, at = 0;
            while (true)
            {
                int hit = text.IndexOf(needle, at, StringComparison.Ordinal);
                if (hit < 0) return count;
                count++;
                at = hit + needle.Length;
            }
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
