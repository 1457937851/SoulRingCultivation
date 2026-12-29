using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Xunit;

namespace DouluoDalu.Tests
{
    // B7（mp-world-store spec §7 / §8-B7 / D10 / P7 后半）：客机只读缓存 + 保存到本地 + .presync 退场宿主源码锁。
    // 宿主层离线跑不到（需 Unity/Valheim）⇒ 只能靠源码锁钉接线；纯判据直测见 SkillClientCacheSaveRulesTests。
    public sealed class ClientCacheReadonlyLockTests
    {
        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static string Src(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static int CountOf(string text, string needle)
        {
            int count = 0, at = 0;
            while ((at = text.IndexOf(needle, at, StringComparison.Ordinal)) >= 0)
            {
                count++;
                at += needle.Length;
            }
            return count;
        }

        [Fact]
        public void Lock_ApplyClientCache_FillsReadonlyCache_NoLocalLibraryWrite()
        {
            string runtime = SourceLockKit.StripComments(Src("src", "SkillRegistrySyncRuntime.cs"));
            string body = SourceLockKit.ExtractMethodBody(runtime, "private static void ApplyClientCache()");

            // 只填只读内存缓存（单源 Build），不写本地库文件、不产生 .presync.bak、不再本地库 Reload
            Assert.Contains("s_clientCache = SkillRegistryClientCache.Build(ordered, s_session.ServerDefVersion, s_session.ServerAggregateHash)", body);
            Assert.DoesNotContain("SkillForgeLibraryFile.AtomicWrite(cachePath", body);
            Assert.DoesNotContain("SkillForgeLibraryStore.Reload()", body);
            Assert.DoesNotContain("TryPresyncBackup", body);
            Assert.DoesNotContain("File.Exists(cachePath)", body);
            // 填缓存后必须刷新消费面（否则拖到重启才生效）
            int fillAt = body.IndexOf("SkillRegistryClientCache.Build(ordered", StringComparison.Ordinal);
            int consumersAt = body.IndexOf("SkillSystem.ReloadCustomDefinitions();", StringComparison.Ordinal);
            int stampAt = body.IndexOf("WriteClientStamp(s_session.ServerDefVersion, s_session.ServerAggregateHash)", consumersAt, StringComparison.Ordinal);
            Assert.True(fillAt >= 0 && consumersAt > fillAt && stampAt > consumersAt, "顺序必须：填缓存 → 消费面刷新 → 同步戳");
            // 守卫拦下/失败 ⇒ 空缓存（fail-closed，不留上一轮）
            Assert.Contains("s_clientCache = SkillRegistryClientCache.Empty;", body);
            // 四守卫仍在（语义 = 不填缓存）
            Assert.Contains("serverManifest == null || serverManifest.Count == 0", body);
            Assert.Contains("if (string.IsNullOrEmpty(cachePath))", body);
            Assert.Contains("if (s_session.FailedCount > 0)", body);
            Assert.Contains("if (!assembly.IsComplete)", body);
            // 对外只读属性 + 生命周期清空点
            Assert.Contains("public static SkillRegistryClientCache ClientCache", runtime);
            string reset = SourceLockKit.ExtractMethodBody(runtime, "public static void ResetOnExitWorld()");
            Assert.Contains("s_clientCache = SkillRegistryClientCache.Empty;", reset);
            string start = SourceLockKit.ExtractMethodBody(runtime, "private static bool StartClientSession()");
            Assert.Contains("s_clientCache = SkillRegistryClientCache.Empty;", start);
        }

        [Fact]
        public void Lock_LoadCustomDefinitions_RoleBranch_ClientNeverReadsLocalLibrary()
        {
            string system = SourceLockKit.StripComments(Src("src", "SkillSystem.cs"));
            string body = SourceLockKit.ExtractMethodBody(system, "private static SkillCustomRegistryResult LoadCustomDefinitions()");

            // 角色分支：客机只读服务器只读缓存（完全不读本地用户库文件）；单人/服务器进程仍读本地库
            Assert.Contains("bool clientRole = ZNet.instance != null && !ZNet.instance.IsServer();", body);
            Assert.Contains("SkillRegistryPlayRules.ClientCacheDefinitions(SkillRegistrySyncRuntime.ClientCache.Definitions)", body);
            Assert.Equal(1, CountOf(body, "SkillForgeLibraryStore.LoadAll()"));
            int branchAt = body.IndexOf("ClientCacheDefinitions(SkillRegistrySyncRuntime.ClientCache.Definitions)", StringComparison.Ordinal);
            int loadAllAt = body.IndexOf("SkillForgeLibraryStore.LoadAll()", StringComparison.Ordinal);
            Assert.True(branchAt > 0 && loadAllAt > branchAt, "本地库 LoadAll 只能落在非客机分支（客机分支不读本地库文件）");

            // 既有顺序锁不得调换：FilterDefsBySnapshot（作用于 userDefs）必须早于 Merge
            int filterAt = body.IndexOf("FilterDefsBySnapshot(", StringComparison.Ordinal);
            int mergeAt = body.IndexOf("SkillBaselineMerge.Merge(", StringComparison.Ordinal);
            Assert.True(filterAt >= 0 && mergeAt > filterAt, "FilterDefsBySnapshot 必须早于 Merge（顺序锁不得调换）");
            Assert.Contains("userDefs = SkillRegistryPlayRules.FilterDefsBySnapshot(userDefs, SkillRegistrySyncRuntime.PlayableSnapshot);", body);
        }

        [Fact]
        public void Lock_SaveToLocal_SingleWriteMouth_AndCollisionRefusalOrder()
        {
            string panel = SourceLockKit.StripComments(Src("src", "SkillForgePanel.cs"));
            string body = SourceLockKit.ExtractMethodBody(panel, "private static void OnSaveCacheDefToLocal(");

            // 碰撞探测单源（本地库 Find）→ 拒绝判据（Core 单源）→ 拒绝即提示改名并 return（禁覆盖、禁写）
            int findAt = body.IndexOf("SkillForgeLibraryStore.Find(skillId)", StringComparison.Ordinal);
            int canAt = body.IndexOf("SkillClientCacheSaveRules.CanSaveToLocal(skillId, existsInLocalLibrary, out rejectZh)", StringComparison.Ordinal);
            int promptAt = body.IndexOf("SetLintText(rejectZh)", StringComparison.Ordinal);
            int applyAt = body.IndexOf("SkillRegistryWriteService.ApplyLocalLibraryChange(SkillClientCacheSaveRules.ActionZh", StringComparison.Ordinal);
            int saveAt = body.IndexOf("SkillForgeLibraryStore.Save(cached)", StringComparison.Ordinal);
            Assert.True(findAt >= 0 && canAt > findAt && promptAt > canAt && applyAt > promptAt && saveAt > applyAt,
                "顺序必须：查本地库撞名 → Core 判据 → 拒绝提示(改名) → 写口 → Save");
            string between = body.Substring(canAt, applyAt - canAt);
            Assert.Contains("return;", between);                                   // 被拒分支必须提前返回（不落写）
            Assert.DoesNotContain("SkillForgeLibraryStore.Save(", between);          // 写只允许在写口里
            Assert.Contains("delegate { saved = SkillForgeLibraryStore.Save(cached); }, true);", body); // 写口单源 + 客机放行开关
        }

        [Fact]
        public void Lock_ApplyLocalLibraryChange_ClientFlagDefaultOff_AndStepsOrder()
        {
            string write = SourceLockKit.StripComments(Src("src", "SkillRegistryWriteService.cs"));
            Assert.Contains("public static void ApplyLocalLibraryChange(string actionZh, Action mutate, bool allowClientLocalSave = false)", write);
            string helper = SourceLockKit.ExtractMethodBody(write, "public static void ApplyLocalLibraryChange(");
            Assert.Contains("bool isServer = ZNet.instance != null && ZNet.instance.IsServer();", helper);
            Assert.Contains("if (!isServer && !allowClientLocalSave) return;", helper);    // 默认行为不变（非服务器默认仍拒）
            int mutate = helper.IndexOf("mutate();", StringComparison.Ordinal);
            int reload = helper.IndexOf("SkillForgeLibraryStore.Reload();", StringComparison.Ordinal);
            int consumers = helper.IndexOf("SkillSystem.ReloadCustomDefinitions();", StringComparison.Ordinal);
            Assert.True(mutate >= 0 && reload > mutate && consumers > reload, "写口顺序必须：mutate → Reload → ReloadCustomDefinitions");
            Assert.Equal(1, CountOf(write, "ApplyLocalLibraryChange(\"写回本地定义库\""));
        }

        [Fact]
        public void Lock_Panel_ClientCacheDefsLoaded_AndSaveButtonShownForServerCacheOnly()
        {
            string panel = SourceLockKit.StripComments(Src("src", "SkillForgePanel.cs"));
            string open = SourceLockKit.ExtractMethodBody(panel, "private static void Open()");
            int savedTemplatesAt = open.IndexOf("LoadSavedTemplates();", StringComparison.Ordinal);
            int cacheLoadAt = open.IndexOf("LoadClientCacheCustoms();", StringComparison.Ordinal);
            Assert.True(savedTemplatesAt >= 0 && cacheLoadAt > savedTemplatesAt, "客机缓存定义须在磁盘模板之后入目录（服务器优先）");

            string loader = SourceLockKit.ExtractMethodBody(panel, "private static void LoadClientCacheCustoms()");
            Assert.Contains("SkillRegistrySyncRuntime.ClientCache", loader);
            Assert.DoesNotContain("SkillForgeLibraryStore", loader);                         // 缓存加载不读本地库
            int lintAt = loader.IndexOf("SkillDefV3Lint.LintSingle(", StringComparison.Ordinal);
            int wrapAt = loader.IndexOf("SkillForgeEditing.WrapCustomForCatalog(", StringComparison.Ordinal);
            Assert.True(lintAt >= 0 && wrapAt > lintAt, "缓存定义入目录也须先过 lint 门");

            string row = SourceLockKit.ExtractMethodBody(panel, "private static PreviewRow BuildPreviewRow(RectTransform content, string name, SkillTemplate template)");
            int gateAt = row.IndexOf("SkillTemplateOriginRules.ShowsSaveToLocalButton(origin, fromClientCache)", StringComparison.Ordinal);
            int wireAt = row.IndexOf("saveLocalBtn.onClick.AddListener(delegate { OnSaveCacheDefToLocal(saveId); });", StringComparison.Ordinal);
            Assert.True(gateAt >= 0 && wireAt > gateAt, "保存到本地钮只在来源=服务器只读缓存时显示（门外不得注册）");
            Assert.Contains("SkillRegistrySyncRuntime.ClientCache.TryGet(originSkillId, out cachedDefForRow)", row);
            Assert.Contains("SkillTemplateOriginRules.SaveToLocalButtonLabel", row);
        }

        [Fact]
        public void Lock_PresyncBackupRetired_ConstantKeptAnnotated()
        {
            string runtime = Src("src", "SkillRegistrySyncRuntime.cs");
            Assert.DoesNotContain("TryPresyncBackup(", runtime);                 // 调用与定义均已退场
            Assert.DoesNotContain("ResolvePresyncBackupPath", runtime);          // 宿主不再解析该后缀
            string core = Src("src", "Core", "SkillRegistrySync.cs");
            Assert.Contains("public const string PresyncBackupSuffix = \".presync.bak\";", core);   // 常量保留
            Assert.Contains("ResolvePresyncBackupPath", core);
            Assert.Contains("1.1.0 起客机不再覆盖写本地库", core);               // 取代注
        }

        [Fact]
        public void Lock_NewCoreFile_ZeroCatch_ZeroThreading()
        {
            string code = SourceLockKit.StripComments(Src("src", "Core", "SkillClientCacheSaveRules.cs"));
            Assert.Empty(Regex.Matches(code, "\bcatch\b"));
            Assert.DoesNotContain("Task", code);
            Assert.DoesNotContain("Thread", code);
            Assert.DoesNotContain("async", code);
        }
    }
}
