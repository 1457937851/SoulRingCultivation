using System;
using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace DouluoDalu.Tests
{
    // B3（mp-world-store spec §8-B3 测试列 / §3.2 前缀陷阱 / §3.4 退化链 / §3.6 审计）：
    // 身份宿主层 src/WorldIdentityHost.cs 的源码锁。宿主碰 ZNetPeer/UserInfo/ZNet.m_onlineBackend，
    // 离线 xUnit 不能引用插件程序集 ⇒ 语义靠源码锁钉死；判据本体在 Core（WorldIdentityChainRulesTests 直测）。
    public sealed class WorldIdentityHostLockTests
    {
        private const string HostFile = "WorldIdentityHost.cs";

        [Fact]
        public void Host_NoTaskRun_NoThread_NoAsync_ZeroCatch_AndNotInCatchBaseline()
        {
            string host = Stripped(HostFile);
            Assert.Equal(0, CountOf(host, "Task.Run"));
            Assert.Equal(0, CountOf(host, "Thread"));
            Assert.Equal(0, CountOf(host, "async"));
            Assert.Equal(0, CountOf(host, "System.Threading"));
            Assert.Empty(Regex.Matches(host, @"\bcatch\b"));

            string baseline = ReadSource("dev", "baselines", "catch_baseline.json");
            Assert.DoesNotContain("WorldIdentityHost.cs", baseline);
        }

        [Fact]
        public void PrefixTrap_NoPlatformUserIDToString_AnywhereInSrc()
        {
            // ★spec §3.2：本地身份取值禁用 PlatformUserID.ToString()（Steam 返回 "V"+SteamID64，与 socket 裸串不等）。
            // 全 src 剔注释后不出现 PlatformUserID（本层走反射读 boxed m_userID，不引用 Splatform 类型）。
            int platformUserIdHits = 0;
            foreach (string pair in SrcFilesWithCode())
            {
                string code = pair.Substring(pair.IndexOf('\n') + 1);
                platformUserIdHits += CountOf(code, "PlatformUserID");
            }
            Assert.Equal(0, platformUserIdHits);

            string host = Stripped(HostFile);
            Assert.Equal(0, CountOf(host, "ToString()"));
            Assert.Contains("\"m_userID\"", host);
            Assert.Contains("UserInfoUserIdFieldName", host);
        }

        [Fact]
        public void LocalPlatformId_ReadByReflection_NoSplatformCsprojReference()
        {
            string host = Stripped(HostFile);
            string body = SourceLockKit.ExtractMethodBody(host, "private static string ReadLocalPlatformUserId()");
            Assert.Contains("UserInfo.GetLocalUser()", body);
            Assert.Contains("typeof(UserInfo).GetField(UserInfoUserIdFieldName", body);
            Assert.Contains("boxedUserId.GetType().GetField(PlatformRawUserIdFieldName", body);
            Assert.Contains("as string", body);
            Assert.Contains("if (game.GetPlayerProfile() == null) return null;", body);
            Assert.DoesNotContain("ToString", body);

            // Splatform 二选一 = 反射（不加 csproj 引用）⇒ Gate a check-pe 的 AllowedPluginRefs 白名单零变动。
            string csproj = ReadSource("DouluoDalu.csproj");
            Assert.DoesNotContain("Splatform", csproj);
        }

        [Fact]
        public void BackendCheck_SingleSource_ZNetOnlineBackend_OnlyInHost()
        {
            int total = 0;
            string onlyFile = null;
            foreach (string pair in SrcFilesWithCode())
            {
                int nl = pair.IndexOf('\n');
                string path = pair.Substring(0, nl);
                string code = pair.Substring(nl + 1);
                int hits = CountOf(code, "ZNet.m_onlineBackend");
                if (hits == 0) continue;
                total += hits;
                onlyFile = path;
            }
            Assert.Equal(1, total);
            Assert.Equal("src/WorldIdentityHost.cs", onlyFile);
        }

        [Fact]
        public void Host_IsOnlyPlaceTouching_UserInfo_SteamSocket_SocketAccess()
        {
            foreach (string symbol in new[] { "UserInfo", "ZSteamSocket", "m_socket", "OnlineBackendType" })
            {
                foreach (string pair in SrcFilesWithCode())
                {
                    int nl = pair.IndexOf('\n');
                    string path = pair.Substring(0, nl);
                    string code = pair.Substring(nl + 1);
                    if (CountOf(code, symbol) == 0) continue;
                    Assert.Equal("src/WorldIdentityHost.cs", path);
                }
            }
        }

        [Fact]
        public void Host_ReusesSkillOwnerIdentity_NoThirdPlayerIdRead()
        {
            string host = Stripped(HostFile);
            Assert.Contains("SkillOwnerIdentity.LocalOwnerId()", host);
            Assert.Contains("SkillOwnerIdentity.PeerOwnerId(peer)", host);
            Assert.Equal(0, CountOf(host, "GetPlayerID("));
            Assert.Equal(0, CountOf(host, "m_playerID"));
            Assert.Equal(0, CountOf(host, "m_characterID"));
            Assert.Equal(0, CountOf(host, "GetPlayerProfile().GetPlayerID"));
        }

        [Fact]
        public void ResolveLocal_StepOrder_ZNetReady_First_ThenPlayerId_ThenPlatformId_ThenCoreJudge()
        {
            string host = Stripped(HostFile);
            string body = SourceLockKit.ExtractMethodBody(host, "public static WorldIdentityRules.WorldIdentityToken ResolveLocal()");
            int znet = body.IndexOf("if (ZNet.instance == null) return Unresolved();", StringComparison.Ordinal);
            int pid = body.IndexOf("SkillOwnerIdentity.LocalOwnerId()", StringComparison.Ordinal);
            int plat = body.IndexOf("ReadLocalPlatformUserId()", StringComparison.Ordinal);
            int core = body.IndexOf("WorldIdentityRules.ResolveIdentityToken(", StringComparison.Ordinal);
            Assert.True(znet >= 0, "STEP1：ZNet 未就绪必须直接未解析");
            Assert.True(pid > znet && plat > pid && core > plat, "取值顺序：ZNet 闸 → playerID → 平台身份 → Core 判据");
            Assert.Contains("true, BackendName(), true, false, null, platformUserId, playerId", body);
        }

        [Fact]
        public void ResolvePeer_StepOrder_PeerReadyAndPlayerId_BeforeCoreJudge()
        {
            string host = Stripped(HostFile);
            string body = SourceLockKit.ExtractMethodBody(host, "public static WorldIdentityRules.WorldIdentityToken ResolvePeer(ZNetPeer peer)");
            int znet = body.IndexOf("if (ZNet.instance == null) return Unresolved();", StringComparison.Ordinal);
            int nullPeer = body.IndexOf("if (peer == null) return Unresolved();", StringComparison.Ordinal);
            int ready = body.IndexOf("if (!peer.IsReady()) return Unresolved();", StringComparison.Ordinal);
            int pid = body.IndexOf("SkillOwnerIdentity.PeerOwnerId(peer)", StringComparison.Ordinal);
            int steam = body.IndexOf("peer.m_socket is ZSteamSocket", StringComparison.Ordinal);
            int core = body.IndexOf("WorldIdentityRules.ResolveIdentityToken(", StringComparison.Ordinal);
            Assert.True(znet >= 0 && nullPeer > znet && ready > nullPeer && pid > ready && steam > pid && core > steam,
                "STEP1 闸 → peer 非空 → IsReady（RPC_PeerInfo 完成）→ playerID → socket 类型 → Core 判据");
            Assert.Contains("false, socketIsSteam, hostName, null, playerId", body);
        }

        [Fact]
        public void BackendName_MapsSteamworksAndPlayFab_UnknownIsNull()
        {
            string host = Stripped(HostFile);
            string body = SourceLockKit.ExtractMethodBody(host, "private static string BackendName()");
            Assert.Contains("OnlineBackendType.Steamworks", body);
            Assert.Contains("OnlineBackendType.PlayFab", body);
            Assert.Contains("return WorldIdentityRules.BackendSteamworks;", body);
            Assert.Contains("return WorldIdentityRules.BackendPlayFab;", body);
            Assert.Contains("return null;", body);
        }

        [Fact]
        public void BindOrVerify_UsesStoreBindings_AndDirtyFlag_NoOwnWriter()
        {
            string host = Stripped(HostFile);
            string body = SourceLockKit.ExtractMethodBody(host, "public static WorldIdentityRules.WorldBindDecision BindOrVerify(");
            int server = body.IndexOf("WorldProfileStore.IsServerProcess", StringComparison.Ordinal);
            int writable = body.IndexOf("WorldProfileStore.IsWritable", StringComparison.Ordinal);
            int bindings = body.IndexOf("WorldBindingsDocument doc = WorldProfileStore.Bindings;", StringComparison.Ordinal);
            int docNull = body.IndexOf("if (doc == null) return", StringComparison.Ordinal);
            int apply = body.IndexOf("WorldIdentityRules.ApplyBinding(", StringComparison.Ordinal);
            int dirty = body.IndexOf("WorldProfileStore.MarkBindingsDirty()", StringComparison.Ordinal);
            Assert.True(server >= 0 && writable > server && bindings > writable && docNull > bindings && apply > docNull && dirty > apply,
                "只读态先判（非服务器/不可写/Bindings null）→ Core 判据落表 → 标脏（B2 移交 #6）");
            Assert.Contains("if (!WorldProfileStore.MarkBindingsDirty())", body);
            Assert.Equal(0, CountOf(host, "AtomicWrite"));
            Assert.Equal(0, CountOf(host, "File."));
            Assert.Equal(0, CountOf(host, "WorldProfileDocumentCodec"));
            Assert.Equal(0, CountOf(host, "\"world_bindings.json\""));
            Assert.Equal(0, CountOf(host, "\"world_profiles.json\""));
        }

        [Fact]
        public void BindOrVerify_FirstBind_CreatesEmptyProfile_Conflict_NeverTouchesProfile()
        {
            string host = Stripped(HostFile);
            string body = SourceLockKit.ExtractMethodBody(host, "public static WorldIdentityRules.WorldBindDecision BindOrVerify(");
            int conflict = body.IndexOf("if (decision == WorldIdentityRules.WorldBindDecision.Conflict)", StringComparison.Ordinal);
            int create = body.IndexOf("WorldProfileStore.GetOrCreateProfile(", StringComparison.Ordinal);
            Assert.True(conflict >= 0 && create > conflict, "冲突分支必须先返回，建空档案只在首绑分支");

            string conflictBlock = SourceLockKit.ExtractBracedBlockAfter(body,
                "if (decision == WorldIdentityRules.WorldBindDecision.Conflict)", "冲突分支");
            Assert.Contains("return decision;", conflictBlock);
            Assert.DoesNotContain("GetOrCreateProfile", conflictBlock);
            Assert.DoesNotContain("MarkProfileDirty", conflictBlock);
            Assert.Contains("WorldIdentityRules.AuditOpBindConflict", conflictBlock);

            string firstBlock = SourceLockKit.ExtractBracedBlockAfter(body,
                "if (decision == WorldIdentityRules.WorldBindDecision.FirstBind)", "首绑分支");
            Assert.Contains("WorldIdentityRules.AuditOpBindFirst", firstBlock);
            Assert.Contains("WorldProfileStore.GetOrCreateProfile(", firstBlock);
            Assert.Contains("out created", firstBlock);
            Assert.Contains("if (created)", firstBlock);
            Assert.Contains("WorldIdentityRules.AuditOpProfileCreate", firstBlock);
        }

        [Fact]
        public void UnbindPlayer_UsesCoreTryUnbind_DirtyFlag_Audit_KeepsProfile()
        {
            string host = Stripped(HostFile);
            string body = SourceLockKit.ExtractMethodBody(host, "public static bool UnbindPlayer(");
            int guard = body.IndexOf("WorldProfileStore.IsServerProcess", StringComparison.Ordinal);
            int doc = body.IndexOf("WorldBindingsDocument doc = WorldProfileStore.Bindings;", StringComparison.Ordinal);
            int tryUnbind = body.IndexOf("WorldIdentityRules.TryUnbind(doc, playerId", StringComparison.Ordinal);
            int dirty = body.IndexOf("WorldProfileStore.MarkBindingsDirty()", StringComparison.Ordinal);
            int audit = body.IndexOf("WorldIdentityRules.AuditOpUnbind", StringComparison.Ordinal);
            Assert.True(guard >= 0 && doc > guard && tryUnbind > doc && dirty > tryUnbind && audit > dirty,
                "只读先判 → 取 Bindings → Core TryUnbind（写 unbound[]）→ 标脏 → 审计");
            Assert.DoesNotContain("Profiles.Remove", body);
            Assert.DoesNotContain("GetOrCreateProfile", body);
        }

        [Fact]
        public void AuditOps_SingleSourceInCore_NoLiteralsInHost()
        {
            string host = Stripped(HostFile);
            foreach (string literal in new[] { "\"world_bind_first\"", "\"world_bind_conflict\"", "\"world_profile_create\"", "\"world_unbind\"" })
            {
                Assert.DoesNotContain(literal, host);
            }
            Assert.Contains("AdminAuditLog.Log(op, actor, target, param, result, detail)", host);
            Assert.Contains("WorldIdentityRules.AuditOpBindFirst", host);
            Assert.Contains("WorldIdentityRules.AuditOpBindConflict", host);
            Assert.Contains("WorldIdentityRules.AuditOpProfileCreate", host);
            Assert.Contains("WorldIdentityRules.AuditOpUnbind", host);
        }

        [Fact]
        public void MaskToken_SourceLock_ShowsOnlyLastFour()
        {
            // 测试工程不引用插件程序集（宿主不可直测）⇒ 掩码口径用源码锁：宿主只转发 Core 单源，实现在 Core。
            string host = Stripped(HostFile);
            string body = SourceLockKit.ExtractMethodBody(host, "public static string MaskToken(string token)");
            Assert.Contains("return WorldAdminManageRules.MaskToken(token);", body);
            Assert.DoesNotContain("new string('*'", body);
            string core = SourceLockKit.StripComments(ReadSource("src", "Core", "WorldAdminManageRules.cs"));
            string coreBody = SourceLockKit.ExtractMethodBody(core, "public static string MaskToken(string token)");
            Assert.Contains("if (string.IsNullOrEmpty(token)) return \"\";", coreBody);
            Assert.Contains("return new string('*', token.Length - 4) + token.Substring(token.Length - 4);", coreBody);
            Assert.Contains("if (token.Length <= 4) return new string('*', token.Length);", coreBody);
        }

        [Fact]
        public void Host_NeverTouches_FourTables_S1KeysOrCharacterSide()
        {
            string host = Stripped(HostFile);
            Assert.Equal(0, CountOf(host, "m_customData"));
            Assert.Equal(0, CountOf(host, "SoulSaveCodec"));
            Assert.Equal(0, CountOf(host, "S1PlayerKeys"));
            Assert.Equal(0, CountOf(host, "GetWorldUID"));
            Assert.Equal(0, CountOf(host, "FlushNow"));
            Assert.Equal(0, CountOf(host, "Task"));
        }

        [Fact]
        public void Host_NoTryBlock_AndCoreJudgeIsTheOnlyDecisionSource()
        {
            string host = Stripped(HostFile);
            Assert.Empty(Regex.Matches(host, @"\btry\b"));
            // ResolveLocal + ResolvePeer 各调一次 Core 判据（本层不做任何 token 拼接）。
            Assert.Equal(2, CountOf(host, "WorldIdentityRules.ResolveIdentityToken("));
            Assert.Equal(0, CountOf(host, "\"steam:\""));
            Assert.Equal(0, CountOf(host, "\"local:\""));
            Assert.Equal(0, CountOf(host, "\"peer:\""));
            Assert.Equal(0, CountOf(host, "\"pf:\""));
        }

        // ---------------- 工具 ----------------

        private static string Stripped(params string[] parts)
        {
            string path = RepoRoot();
            path = Path.Combine(path, "src");
            foreach (string part in parts) path = Path.Combine(path, part);
            return SourceLockKit.StripComments(File.ReadAllText(path).Replace("\r\n", "\n"));
        }

        /// <summary>src 下每个 .cs 一条「相对路径\n剔注释源码」（剔除 bin/obj）。</summary>
        private static string[] SrcFilesWithCode()
        {
            string srcDir = Path.Combine(RepoRoot(), "src");
            var list = new System.Collections.Generic.List<string>();
            foreach (string file in Directory.GetFiles(srcDir, "*.cs", SearchOption.AllDirectories))
            {
                string norm = file.Replace((char)92, '/');
                if (norm.Contains("/bin/") || norm.Contains("/obj/")) continue;
                string rel = norm.Substring(norm.IndexOf("/src/", StringComparison.Ordinal) + 1);
                list.Add(rel + "\n" + SourceLockKit.StripComments(File.ReadAllText(file)));
            }
            return list.ToArray();
        }

        private static int CountOf(string text, string needle)
        {
            int count = 0;
            int idx = 0;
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
