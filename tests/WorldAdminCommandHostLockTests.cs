using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace DouluoDalu.Tests
{
    // B8（mp-world-store spec §4.3 B / §3.5 / §8-B8 / §9.5）：命令面适配的宿主源码锁。
    //   L1 新文件零 catch / 零线程异步；L2 19 命令请求链接线（RegisterAdminCheat 后钩子 + FlushForced）；
    //   L3 3 条新管理命令注册与落点（锚后）+ 宿主落点；L3c dd_worldrebind（第 4 条，端内测试入口批）；
    //   L4 dd_schemacheck 重写口径；L5 命令计数锁 165（68 只读 + 97 管理）+ docs/check-doc-stale 同步；
    //   L6 回显字面不变抽锁。
    public sealed class WorldAdminCommandHostLockTests
    {
        private const string HostFile = "WorldAdminCommandHost.cs";

        [Fact]
        public void L1_NewFiles_ZeroCatch_NoTaskThreadAsync_NotInCatchBaseline()
        {
            string[] files =
            {
                "WorldAdminCommandHost.cs",
                "Core/AdminWorldCommandRules.cs",
                "Core/WorldAdminManageRules.cs",
                "Core/WorldSchemaCheckRules.cs"
            };
            string baseline = ReadSource("dev", "baselines", "catch_baseline.json");
            foreach (string rel in files)
            {
                string code = Stripped("src", rel);
                Assert.Empty(Regex.Matches(code, @"\bcatch\b"));
                Assert.Equal(0, CountOf(code, "Task.Run"));
                Assert.Equal(0, CountOf(code, "Thread"));
                Assert.Equal(0, CountOf(code, "async"));
                Assert.Equal(0, CountOf(code, "System.Threading"));
                Assert.DoesNotContain(Path.GetFileName(rel), baseline);
            }
        }

        [Fact]
        public void L2_RegisterAdminCheat_PostHook_WiredToAllWorldDataCommands()
        {
            string console = Stripped("src", "ConsoleCommands.cs");
            string reg = SourceLockKit.ExtractMethodBody(console,
                "private static void RegisterAdminCheat(string name, string desc, Terminal.ConsoleEvent handler)");
            Assert.Contains("handler(args); WorldAdminCommandHost.AfterWorldDataCommand(name);", reg);

            string host = Stripped("src", HostFile);
            string after = SourceLockKit.ExtractMethodBody(host, "public static void AfterWorldDataCommand(string commandName)");
            int guard = after.IndexOf("if (!AdminWorldCommandRules.IsWorldDataCommand(commandName)) return;", StringComparison.Ordinal);
            int route = after.IndexOf("AdminWorldCommandRules.DecideRoute(isServer)", StringComparison.Ordinal);
            int flushGate = after.IndexOf("AdminWorldCommandRules.ShouldFlushAfterServerCommand(isServer, WorldProfileStore.IsWritable)", StringComparison.Ordinal);
            int flush = after.IndexOf("WorldProfileRuntime.FlushForced();", StringComparison.Ordinal);
            Assert.True(guard > 0 && route > guard && flushGate > route && flush > flushGate,
                "后钩子：仅 19 条 → 路由判定 → 服务器支且可写才 FlushForced");
            Assert.Contains("AdminWorldCommandRoute.ServerDirect", after);
            Assert.Contains("AdminWorldCommandRules.HasMutationOp(commandName)", after);
            // 客机支不得重复发送（B4/B5 Commit→OnClientCommit 差量链已发；再发 = 同一变更应用两遍）
            Assert.DoesNotContain("StartNextStrong", after);
            Assert.DoesNotContain("SendMutation", after);
            Assert.DoesNotContain("InvokeRoutedRPC", after);

            // 宿主判服务器支：已初始化优先 WorldProfileStore.IsServerProcess；未初始化按 ZNet 兜底
            string srv = SourceLockKit.ExtractMethodBody(host, "public static bool IsServerProcess()");
            Assert.Contains("if (WorldProfileStore.IsInitialized) return WorldProfileStore.IsServerProcess;", srv);
            Assert.Contains("ZNet.instance == null || ZNet.instance.IsServer()", srv);
        }

        [Fact]
        public void L2b_All19Commands_RegisteredAsAdminCheat_MatchingCoreTable()
        {
            string console = Stripped("src", "ConsoleCommands.cs");
            int tableCount = AdminWorldCommandRules.WorldDataCommandNames.Length;
            Assert.Equal(19, tableCount);
            foreach (string name in AdminWorldCommandRules.WorldDataCommandNames)
            {
                Assert.Contains("RegisterAdminCheat(\"" + name + "\"", console);
                Assert.DoesNotContain("RegisterReadOnly(\"" + name + "\"", console);
            }
            // dd_learnskill 原本零落盘（GrantFromRing 不 Save）⇒ B8 补单次 Save() 收尾才进请求链
            string learn = SourceLockKit.ExtractMethodBody(console,
                "private static void DdLearnSkill(Terminal.ConsoleEventArgs args)");
            Assert.Contains("soul.Save();", learn);
            Assert.Equal(1, CountOf(learn, "Save()"));
        }

        [Fact]
        public void L3_ThreeNewCommands_RegisteredAfterAnchors_AndHandlers()
        {
            string console = ReadSource("src", "ConsoleCommands.cs").Replace("\r\n", "\n");
            int lastAnchor = console.IndexOf("return \"probeFailed(\" + e.Message + \")\";", StringComparison.Ordinal);
            Assert.True(lastAnchor > 0, "末锚（旧 :4530 catch）缺失");
            int regMethod = console.IndexOf("public static void RegisterWorldAdminCommands()", StringComparison.Ordinal);
            int r1 = console.IndexOf("RegisterAdminCheat(\"dd_worldprofiles\"", StringComparison.Ordinal);
            int r2 = console.IndexOf("RegisterAdminCheat(\"dd_worldunbind\"", StringComparison.Ordinal);
            int r3 = console.IndexOf("RegisterAdminCheat(\"dd_worldpurge\"", StringComparison.Ordinal);
            Assert.True(regMethod > lastAnchor && r1 > regMethod && r2 > r1 && r3 > r2,
                "3 条新管理命令注册行必须落在末锚之后（减 Gate b 12 锚漂移面）");
            Assert.DoesNotContain("RegisterReadOnly(\"dd_worldprofiles\"", console);
            Assert.DoesNotContain("RegisterReadOnly(\"dd_worldunbind\"", console);
            Assert.DoesNotContain("RegisterReadOnly(\"dd_worldpurge\"", console);
            Assert.Contains(", DdWorldProfiles);", console);
            Assert.Contains(", DdWorldUnbind);", console);
            Assert.Contains(", DdWorldPurge);", console);

            // 启动装配：同一既有 try 内注册（零新增 catch 子句）
            string main = Stripped("src", "DouluoDalu.cs");
            Assert.Contains("try { ConsoleCommands.Register(); ConsoleCommands.RegisterWorldAdminCommands(); }", main);

            // dd_worldpurge 不可逆二次确认：缺 confirm 回显 ConfirmRequiredZh 且不调 Purge
            string consoleStripped = Stripped("src", "ConsoleCommands.cs");
            string purgeCmd = SourceLockKit.ExtractMethodBody(consoleStripped,
                "private static void DdWorldPurge(Terminal.ConsoleEventArgs args)");
            int confirmGate = purgeCmd.IndexOf("WorldAdminManageRules.IsConfirmToken(", StringComparison.Ordinal);
            int doPurge = purgeCmd.IndexOf("WorldAdminCommandHost.Purge(byToken, value)", StringComparison.Ordinal);
            Assert.True(confirmGate > 0 && doPurge > confirmGate, "confirm 门必须在调用 Purge 之前");
            Assert.Contains("WorldAdminManageRules.ConfirmRequiredZh", purgeCmd);
            Assert.Contains("WorldAdminManageRules.TryParsePurgeTarget(", purgeCmd);
        }

        [Fact]
        public void L3c_DdWorldRebind_AdminCheat_AfterPurge_ConfirmGate_CallsProfileAdminHostRebind()
        {
            // 端内测试入口批（2026-12-21）：dd_worldrebind <fromPlayerID> <toPlayerID> confirm
            string console = ReadSource("src", "ConsoleCommands.cs").Replace("\r\n", "\n");
            int lastAnchor = console.IndexOf("return \"probeFailed(\" + e.Message + \")\";", StringComparison.Ordinal);
            int regMethod = console.IndexOf("public static void RegisterWorldAdminCommands()", StringComparison.Ordinal);
            int r3 = console.IndexOf("RegisterAdminCheat(\"dd_worldpurge\"", StringComparison.Ordinal);
            int r4 = console.IndexOf("RegisterAdminCheat(\"dd_worldrebind\"", StringComparison.Ordinal);
            Assert.True(regMethod > lastAnchor && r4 > r3 && r3 > regMethod,
                "dd_worldrebind 必须注册在 dd_worldpurge 之后（仍在 Gate b 末锚之后）");
            Assert.Contains(", DdWorldRebind);", console);
            Assert.DoesNotContain("RegisterReadOnly(\"dd_worldrebind\"", console);

            string stripped = Stripped("src", "ConsoleCommands.cs");
            string body = SourceLockKit.ExtractMethodBody(stripped,
                "private static void DdWorldRebind(Terminal.ConsoleEventArgs args)");
            int usage = body.IndexOf("WorldAdminManageRules.UsageRebindZh", StringComparison.Ordinal);
            int confirmGate = body.IndexOf("WorldAdminManageRules.IsConfirmToken(", StringComparison.Ordinal);
            int confirmMsg = body.IndexOf("WorldAdminManageRules.ConfirmRebindRequiredZh", StringComparison.Ordinal);
            int call = body.IndexOf("WorldProfileAdminHost.Rebind(args.Args[1], args.Args[2], WorldAdminManageRules.ActorConsole)", StringComparison.Ordinal);
            Assert.True(usage > 0 && confirmGate > usage && confirmMsg > confirmGate && call > confirmMsg,
                "dd_worldrebind 顺序：参数不足回用法 → confirm 门 ─ 缺 confirm 不落改动 → 调 WorldProfileAdminHost.Rebind");
            Assert.Contains("WorldAdminManageRules.IsConfirmToken(args.Args[args.Length - 1])", body);
            Assert.DoesNotContain("catch", body);
        }

        [Fact]
        public void L3b_Host_ThreeCommands_StoreAndIdentityAndAuditWiring()
        {
            string host = Stripped("src", HostFile);

            string profiles = SourceLockKit.ExtractMethodBody(host, "public static List<string> BuildProfilesLines()");
            Assert.Contains("WorldProfileStore.Profiles", profiles);
            Assert.Contains("WorldIdentityHost.MaskToken(e.Token)", profiles);
            Assert.Contains("WorldAdminManageRules.FormatProfileLine(", profiles);
            Assert.Contains("WorldAdminManageRules.CountConflicts(bdoc, e.PlayerId)", profiles);
            Assert.Contains("SoulSaveCodec.Decode(e.Data)", profiles);
            Assert.DoesNotContain("RemoveProfile", profiles);
            Assert.DoesNotContain("MarkProfileDirty", profiles);

            string unbind = SourceLockKit.ExtractMethodBody(host, "public static string Unbind(string playerId)");
            Assert.Contains("WorldIdentityHost.UnbindPlayer(playerId, WorldAdminManageRules.UnbindReasonDd,", unbind);
            int ubFlush = unbind.IndexOf("WorldProfileRuntime.FlushForced();", StringComparison.Ordinal);
            Assert.True(ubFlush > 0, "解绑成功必须强制落盘");

            string purge = SourceLockKit.ExtractMethodBody(host, "public static string Purge(bool byToken, string value)");
            Assert.Contains("WorldAdminManageRules.CollectProfileKeysByToken(doc, value)", purge);
            Assert.Contains("WorldAdminManageRules.CollectProfileKeysByPlayerId(doc, value)", purge);
            Assert.Contains("WorldAdminManageRules.CollectBindingPlayerIdsByToken(bdoc, value)", purge);
            Assert.Contains("WorldProfileStore.RemoveProfile(keys[i])", purge);
            Assert.Contains("WorldIdentityRules.TryUnbind(bdoc, bindingIds[i], WorldAdminManageRules.PurgeReasonDd, nowUnix)", purge);
            Assert.Contains("WorldProfileStore.MarkBindingsDirty();", purge);
            Assert.Contains("AdminAuditLog.Log(WorldIdentityRules.AuditOpPurge,", purge);
            Assert.Contains("WorldIdentityHost.MaskToken(value)", purge);
            int dirty = purge.IndexOf("WorldProfileStore.MarkBindingsDirty();", StringComparison.Ordinal);
            int audit = purge.IndexOf("AdminAuditLog.Log(WorldIdentityRules.AuditOpPurge,", StringComparison.Ordinal);
            int pFlush = purge.IndexOf("WorldProfileRuntime.FlushForced();", StringComparison.Ordinal);
            Assert.True(dirty > 0 && audit > dirty && pFlush > audit, "purge 顺序：标脏 → 审计 → 强制落盘");
            // 合并不做（P4-b）
            Assert.DoesNotContain("Merge", purge);

            // Store 新方法：移除条目 + 记脏（整文件落盘）
            string store = Stripped("src", "WorldProfileStore.cs");
            string rm = SourceLockKit.ExtractMethodBody(store, "public static bool RemoveProfile(string key)");
            Assert.Contains("s_profiles.Profiles.RemoveAt(idx);", rm);
            Assert.Contains("s_dirtyKeys.Add(key);", rm);
            Assert.Contains("if (!CanWrite() || string.IsNullOrEmpty(key)) return false;", rm);
        }

        [Fact]
        public void L4_DdSchemaCheck_RewrittenToWorldProfileAuthority()
        {
            string console = Stripped("src", "ConsoleCommands.cs");
            string body = SourceLockKit.ExtractMethodBody(console, "private static void DdSchemaCheck(Terminal.ConsoleEventArgs args)");
            Assert.Contains("WorldProfileRuntime.LocalProfileKey", body);
            Assert.Contains("WorldProfileStore.FindProfile(localKey) != null", body);
            Assert.Contains("LegacyCharacterPurgeRules.IsPurged(p.m_customData)", body);
            Assert.Contains("WorldSchemaCheckRules.CountLegacyRemovedKeys(p.m_customData)", body);
            Assert.Contains("WorldSchemaCheckRules.PurgeSelfCheck()", body);
            Assert.Contains("WorldSchemaCheckRules.InitProfileSelfCheck()", body);
            Assert.Contains("WorldSchemaCheckRules.CorruptReadOnlySelfCheck()", body);
            Assert.Contains("WorldSchemaCheckRules.Format(", body);
            // 旧口径（读角色侧 m_customData 版本 + 内存 SchemaMigrator 自检 + 升级弹窗）不再在命令体内
            Assert.DoesNotContain("LegacyRemovedKeys[", body);
            Assert.DoesNotContain("SchemaMigrator.LoadAndMigrate", body);
            Assert.DoesNotContain("UpgradeAlertModal", body);
            Assert.DoesNotContain("KeySchemaVersion", body);
            // 既有 catch 复用：命令体仍恰 1 个 catch（零新增）
            int catchCount = Regex.Matches(body, @"\bcatch\b").Count;
            Assert.Equal(1, catchCount);
        }

        [Fact]
        public void L5_CommandCount165_ReadOnly68_Admin97_DocsAndStaleCheckSynced()
        {
            string code = Stripped("src", "ConsoleCommands.cs");
            var ro = new HashSet<string>(StringComparer.Ordinal);
            var ad = new HashSet<string>(StringComparer.Ordinal);
            foreach (Match m in Regex.Matches(code, "RegisterReadOnly\\(\"(dd_[A-Za-z0-9_]+)\"")) ro.Add(m.Groups[1].Value);
            foreach (Match m in Regex.Matches(code, "RegisterAdminCheat\\(\"(dd_[A-Za-z0-9_]+)\"")) ad.Add(m.Groups[1].Value);
            Assert.Equal(68, ro.Count);
            // 2026-12-27 回归起点稳健化 B：+1 管理 dd_tp ⇒ 94→95 / 160→161；
            // 2026-12-28 forge-audit 端内验证驱动口：+2 只读 dd_auditlist/dd_auditdetail +2 管理 dd_auditapprove/dd_auditreject ⇒ 161→165
            Assert.Equal(97, ad.Count);
            Assert.Equal(165, ro.Count + ad.Count);
            Assert.Empty(ro.Intersect(ad));
            Assert.Contains("dd_worldprofiles", ad);
            Assert.Contains("dd_worldunbind", ad);
            Assert.Contains("dd_worldpurge", ad);
            Assert.Contains("dd_worldrebind", ad);
            Assert.Contains("dd_growthroute", ad);
            Assert.Contains("dd_auditlist", ro);
            Assert.Contains("dd_auditdetail", ro);
            Assert.Contains("dd_auditapprove", ad);
            Assert.Contains("dd_auditreject", ad);

            string doc = ReadSource("docs", "项目交接.md");
            Assert.Contains("165 个 `dd_*` 命令（97 管理级 + 68 只读级", doc);
            Assert.Contains("`RegisterAdminCheat(\"dd_` 97 = 165", doc);
            Assert.Contains("／dd_* 命令 **165**（68 只读 + 97 管理）／", doc);
            Assert.DoesNotContain("155 个 `dd_*` 命令", doc);
            Assert.DoesNotContain("**155**（66 只读 + 89 管理）", doc);
            Assert.DoesNotContain("158 个 `dd_*` 命令（92 管理级", doc);
            Assert.DoesNotContain("159 个 `dd_*` 命令（93 管理级", doc);
            Assert.DoesNotContain("160 个 `dd_*` 命令", doc);
            Assert.DoesNotContain("161 个 `dd_*` 命令", doc);
            string stale = ReadSource("dev", "check-doc-stale.ps1");
            Assert.Contains("（期望 165 = 68 只读 + 97 管理）", stale);
            Assert.DoesNotContain("（期望 155 = 66 只读 + 89 管理）", stale);
            Assert.DoesNotContain("（期望 158 = 66 只读 + 92 管理）", stale);
            Assert.DoesNotContain("（期望 159 = 66 只读 + 93 管理）", stale);
            Assert.DoesNotContain("（期望 160 = 66 只读 + 94 管理）", stale);
            Assert.DoesNotContain("（期望 161 = 66 只读 + 95 管理）", stale);
        }

        [Fact]
        public void L6_NineteenCommands_ReplyLiterals_UnchangedSampled()
        {
            // 命令名与回显字面不变（spec §4.3 B / §9.5：220 条带 dd_ 回归断言的前提）——抽 19 条各取关键回显串
            string console = ReadSource("src", "ConsoleCommands.cs").Replace("\r\n", "\n");
            string[] echoAnchors =
            {
                "t.AddString(\"dd: +\" + amount + \" 经验 -> \" + s.Level + \" 级\");",                           // dd_xp
                "t.AddString(\"dd: 契合度 = \" + s.Mastery.ToString(\"0.#\"));",                                 // dd_mastery
                "t.AddString(\"dd: 吸收被拒（原因见屏幕提示：只读保护 / 魂环槽已满 / 灵魂震荡中）\");",                 // dd_absorb
                "t.AddString(\"dd: cooldowns cleared (incl. truebody + beastform)\");",                          // dd_clearcd
                "t.AddString(\"dd: spirit=\" + soul.Spirit.ToString(\"0\") + \"/\" + soul.SpiritMax.ToString(\"0\"));", // dd_setspirit
                "t.AddString(\"dd: spirit=\" + s.Spirit.ToString(\"0\") + \"/\" + s.SpiritMax.ToString(\"0\"));",          // dd_spiritfull
                "t.AddString(\"dd: swapped skill slot \" + from + \" <-> \" + to);",                             // dd_moveskill
                "t.AddString(\"dd: swap failed (empty slot?)\");",                                               // dd_moveskill
                "t.AddString(\"dd: 已清空魂技（0/\" + SkillSlotRules.MaxSlots + \"）\");",                        // dd_clearskills
                "t.AddString(\"dd: trimrings rings=\" + s.RingsAbsorbed + \"/\" + SkillSlotRules.MaxSlots + \" lv=\" + s.Level + \"/\" + s.LevelCap);", // dd_trimrings
                "t.AddString(\"dd: 用法 dd_setsoul B18\");"                                                       // dd_setsoul
            };
            foreach (string anchor in echoAnchors)
            {
                Assert.Contains(anchor, console);
            }
        }

        // ---------------- 工具 ----------------

        private static string Stripped(params string[] parts)
        {
            return SourceLockKit.StripComments(ReadSource(parts).Replace("\r\n", "\n"));
        }

        private static int CountOf(string text, string needle)
        {
            int count = 0, idx = 0;
            while (true)
            {
                int hit = text.IndexOf(needle, idx, StringComparison.Ordinal);
                if (hit < 0) return count;
                count++;
                idx = hit + needle.Length;
            }
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([System.Runtime.CompilerServices.CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
