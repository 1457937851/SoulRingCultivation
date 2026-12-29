using System;
using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace DouluoDalu.Tests
{
    // B2（mp-world-store spec §8-B2 测试列 / §2.6 / §2.3 / §2.4）：世界档案宿主层源码锁。
    // 宿主文件 src/WorldProfileStore.cs 碰原版符号（ZNet/Utils/World）⇒ 离线 xUnit 不能引用插件程序集，
    // 只能靠源码锁钉语义：无后台任务/线程/异步、零 catch、服务器判据单源、原子写复用、损坏只读先后序、
    // 云端 fail-closed 不回落角色侧、GetWorldUID() 全 src 恰 1 处。
    public sealed class WorldProfileStoreLockTests
    {
        private const string StoreFile = "WorldProfileStore.cs";

        [Fact]
        public void WorldProfileStore_NoTaskRun_NoThread_NoAsync()
        {
            string store = Stripped(StoreFile);
            Assert.Equal(0, CountOf(store, "Task.Run"));
            Assert.Equal(0, CountOf(store, "Thread"));
            Assert.Equal(0, CountOf(store, "async"));
            Assert.Equal(0, CountOf(store, "System.Threading"));

            string rules = Stripped("Core", "WorldProfileStoreRules.cs");
            Assert.Equal(0, CountOf(rules, "Task.Run"));
            Assert.Equal(0, CountOf(rules, "Thread"));
            Assert.Equal(0, CountOf(rules, "async"));
        }

        [Fact]
        public void WorldProfileStore_ZeroCatch_AndAbsentFromCatchBaseline()
        {
            string store = Stripped(StoreFile);
            string rules = Stripped("Core", "WorldProfileStoreRules.cs");
            Assert.Empty(Regex.Matches(store, @"\bcatch\b"));
            Assert.Empty(Regex.Matches(rules, @"\bcatch\b"));

            // Gate b 新文件额度 0：两份新文件都不在 catch_baseline.json 里。
            string baseline = ReadSource("dev", "baselines", "catch_baseline.json");
            Assert.DoesNotContain("WorldProfileStore.cs", baseline);
            Assert.DoesNotContain("WorldProfileStoreRules.cs", baseline);
        }

        [Fact]
        public void WorldProfileStore_ServerGate_SingleSourceIsIsServer_NoLocalPlayerCheck()
        {
            string store = Stripped(StoreFile);
            Assert.Equal(1, CountOf(store, "ZNet.instance.IsServer()"));
            Assert.Equal(0, CountOf(store, "m_localPlayer"));
            Assert.Equal(0, CountOf(store, "GetLocalPlayer"));
            // 客机必须在解析路径之前返回（spec §2.4 第 5 条：客机根本不解析路径）。
            string ensure = MethodBody(store, "public static void EnsureWorld()");
            int notServer = ensure.IndexOf("WorldStoreReadOnlyReason.NotServer", StringComparison.Ordinal);
            int resolve = ensure.IndexOf("WorldProfilePaths.ResolveProfilesPath", StringComparison.Ordinal);
            Assert.True(notServer >= 0, "EnsureWorld 必须对非服务器进程置 NotServer");
            Assert.True(resolve > notServer, "非服务器进程返回必须早于路径解析（客机不解析路径）");
        }

        [Fact]
        public void WorldProfileStore_CloudFailClosed_NoCharacterSideFallback()
        {
            string store = Stripped(StoreFile);
            Assert.Contains("CloudPathUnavailable", store);
            Assert.Equal(0, CountOf(store, "m_customData"));
            Assert.Equal(0, CountOf(store, "SoulState"));
            Assert.Equal(0, CountOf(store, "SkillOwnerIdentity"));
            string ensure = MethodBody(store, "public static void EnsureWorld()");
            int cloud = ensure.IndexOf("EnterCloudReadOnly()", StringComparison.Ordinal);
            int load = ensure.IndexOf("LoadProfiles(", StringComparison.Ordinal);
            Assert.True(cloud >= 0 && load > cloud, "路径不可用必须 fail-closed 返回，早于任何文件加载");
        }

        [Fact]
        public void WorldProfileStore_Corrupt_BackupAndReadOnly_NeverEmptyRun()
        {
            string store = Stripped(StoreFile);

            string profiles = MethodBody(store, "private static WorldProfileDocument LoadProfiles(string path)");
            Assert.Contains("MarkReadOnly(", profiles);
            Assert.Contains("BackupCorruptFile(path)", profiles);
            Assert.True(profiles.IndexOf("MarkReadOnly(", StringComparison.Ordinal)
                        < profiles.IndexOf("BackupCorruptFile(path)", StringComparison.Ordinal),
                "先置只读状态位，再复制 .bak（复制抛异常时状态已是 fail-closed）");
            Assert.Contains("decision.KeepDocumentNull ? null : doc", profiles);
            Assert.Equal(1, CountOf(profiles, "new WorldProfileDocument()"));
            Assert.True(profiles.IndexOf("new WorldProfileDocument()", StringComparison.Ordinal)
                        < profiles.IndexOf("TryParse(", StringComparison.Ordinal),
                "空文档只在文件不存在分支创建（解析失败禁按空档跑）");

            string bindings = MethodBody(store, "private static WorldBindingsDocument LoadBindings(string path)");
            Assert.Contains("MarkReadOnly(", bindings);
            Assert.Contains("BackupCorruptFile(path)", bindings);
            Assert.True(bindings.IndexOf("MarkReadOnly(", StringComparison.Ordinal)
                        < bindings.IndexOf("BackupCorruptFile(path)", StringComparison.Ordinal));
            Assert.Contains("decision.KeepDocumentNull ? null : doc", bindings);
            Assert.Equal(1, CountOf(bindings, "new WorldBindingsDocument()"));
            Assert.True(bindings.IndexOf("new WorldBindingsDocument()", StringComparison.Ordinal)
                        < bindings.IndexOf("TryParseBindings(", StringComparison.Ordinal));
        }

        [Fact]
        public void WorldProfileStore_ReusesAtomicWrite_NoSecondWriter()
        {
            string store = Stripped(StoreFile);
            Assert.Equal(2, CountOf(store, "SkillForgeLibraryFile.AtomicWrite("));
            Assert.Equal(0, CountOf(store, "File.Replace("));
            Assert.Equal(0, CountOf(store, "File.Move("));
            Assert.Equal(0, CountOf(store, "File.WriteAllText("));
            Assert.Equal(0, CountOf(store, "File.WriteAllBytes("));
            // 路径实证写法对齐注册表（存档根 + 世界名 → World.GetSaveDirectory）。
            Assert.Contains("Utils.GetSaveDataPath(", store);
            Assert.Contains("World.GetSaveDirectory(", store);
        }

        [Fact]
        public void WorldProfileStore_PathsAndCodec_SingleSourceNoLiterals()
        {
            string store = Stripped(StoreFile);
            Assert.Contains("WorldProfilePaths.ResolveProfilesPath", store);
            Assert.Contains("WorldProfilePaths.ResolveBindingsPath", store);
            Assert.Contains("WorldProfilePaths.ResolveCorruptBackupPath", store);
            Assert.Contains("WorldProfileDocumentCodec.Serialize(", store);
            Assert.Contains("WorldProfileDocumentCodec.SerializeBindings(", store);
            Assert.Contains("WorldProfileDocumentCodec.TryParse(", store);
            Assert.Contains("WorldProfileDocumentCodec.TryParseBindings(", store);
            // 文件名单源在 Core WorldProfilePaths（宿主不得另写字面量）。
            Assert.Equal(0, CountOf(store, "\"world_profiles.json\""));
            Assert.Equal(0, CountOf(store, "\"world_bindings.json\""));
        }

        [Fact]
        public void WorldProfileStore_DirtyFlags_ClearedOnlyAfterWrite()
        {
            string store = Stripped(StoreFile);
            string flush = MethodBody(store, "public static bool FlushNow(long nowUnix)");
            Assert.True(flush.IndexOf("if (!CanWrite()) return false;", StringComparison.Ordinal) >= 0,
                "只读/非服务器/不可写一律不写盘");
            int wp = flush.IndexOf("AtomicWrite(s_profilesPath", StringComparison.Ordinal);
            int clr = flush.IndexOf("s_dirtyKeys.Clear()", StringComparison.Ordinal);
            int wb = flush.IndexOf("AtomicWrite(s_bindingsPath", StringComparison.Ordinal);
            int bclr = flush.IndexOf("s_bindingsDirty = false", StringComparison.Ordinal);
            Assert.True(wp >= 0 && clr > wp, "档案脏标只在原子写成功后清（抛异常后保留待重试）");
            Assert.True(wb >= 0 && bclr > wb, "绑定表脏标只在原子写成功后清");
            Assert.Contains("if (s_dirtyKeys.Count > 0)", flush);
            Assert.Contains("if (s_bindingsDirty && s_bindings != null)", flush);
        }

        [Fact]
        public void WorldProfileStore_ReadOnlyRefusesCreateAndWrite()
        {
            string store = Stripped(StoreFile);

            string canWrite = MethodBody(store, "private static bool CanWrite()");
            Assert.Contains("s_serverProcess", canWrite);
            Assert.Contains("!s_readOnly", canWrite);
            Assert.Contains("s_profiles != null", canWrite);

            string create = MethodBody(store, "public static WorldProfileEntry GetOrCreateProfile(");
            Assert.True(create.IndexOf("if (!CanWrite() || string.IsNullOrEmpty(key)) return null;", StringComparison.Ordinal) >= 0,
                "只读态拒绝建空档（P12-a 禁按空档跑）");
            Assert.True(create.IndexOf("CanWrite()", StringComparison.Ordinal)
                        < create.IndexOf("CreateEmptyProfile(", StringComparison.Ordinal));

            string markProfile = MethodBody(store, "public static bool MarkProfileDirty(string key)");
            Assert.True(markProfile.IndexOf("CanWrite()", StringComparison.Ordinal) >= 0);
            string markBindings = MethodBody(store, "public static bool MarkBindingsDirty()");
            Assert.True(markBindings.IndexOf("CanWrite()", StringComparison.Ordinal) >= 0);
        }

        [Fact]
        public void WorldProfileStore_Tick_UsesCoreThrottleRule_AndFlushNow()
        {
            string store = Stripped(StoreFile);
            string tick = MethodBody(store, "public static bool Tick(long nowUnix)");
            Assert.Contains("WorldProfileStoreRules.ShouldFlush(true, nowUnix, s_lastFlushUnix)", tick);
            Assert.Contains("FlushNow(nowUnix)", tick);
            Assert.Contains("HasPendingWrites", tick);
        }

        [Fact]
        // B6（spec §5.5 单源统一）：GetWorldUID() 取值迁到宿主注入点 DouluoDalu.cs（Awake 赋 ItemWorldStampRules.CurrentWorldUidProvider），
        // SoulFoodRuntime.CurrentWorldUid 转调 Core 单源 ⇒ 全 src 仍恰 1 处（按预留口子同步目标文件）。
        public void GetWorldUID_AcrossSrc_ExactlyOnce_InHostInjectionPoint()
        {
            string srcDir = Path.Combine(RepoRoot(), "src");
            int total = 0;
            string foundFile = null;
            foreach (string file in Directory.GetFiles(srcDir, "*.cs", SearchOption.AllDirectories))
            {
                string norm = file.Replace('\\', '/');
                if (norm.Contains("/bin/") || norm.Contains("/obj/")) continue;
                string code = SourceLockKit.StripComments(File.ReadAllText(file));
                int hits = CountOf(code, "GetWorldUID()");
                if (hits == 0) continue;
                total += hits;
                foundFile = norm.Substring(norm.IndexOf("/src/", StringComparison.Ordinal) + 1);
            }
            Assert.Equal(1, total);
            Assert.Equal("src/DouluoDalu.cs", foundFile);
        }

        // ---------------- 工具 ----------------

        private static string Stripped(params string[] parts)
        {
            string path = RepoRoot();
            path = Path.Combine(path, "src");
            foreach (string part in parts) path = Path.Combine(path, part);
            return SourceLockKit.StripComments(File.ReadAllText(path).Replace("\r\n", "\n"));
        }

        private static string MethodBody(string strippedSource, string signature)
        {
            return SourceLockKit.ExtractMethodBody(strippedSource, signature);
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
