using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 换皮片 2′（2026-12-07，规格 §片 2.3 + §8 P0-4 / P0-5）：换皮音效本地生效的执行面锁。
    ///
    /// 三段：
    ///   ① <see cref="SkillSoundOverrideRules"/>（Core 纯函数）：**空 sound_key 必须拒收**（P0-4 灾难级；
    ///      空串被当成「显式静音」会把所有没填音效的自定义技打成死寂）、同 id 覆盖、大小写不敏感、清空。
    ///   ② <c>SkillSounds</c> 宿主接线（源码锁，真机类依赖 UnityEngine 进不了测试进程）：
    ///      EnsureLoaded **灌完表现表后统一重放**登记簿（P0-5 的「dd_soundreload 一敲全丢」修复本体）、
    ///      注册走登记簿同一道空串守卫、清旧时同时摘活跃表。
    ///   ③ <c>SkillSystem.LoadCustomDefinitions</c> 注册点顺序（源码锁）：注册必须在**合并 + 冒牌 id 预检 +
    ///      Build** 之后、只走 <c>userDefs</c>（不得拿内置 def 覆盖表现表音效）、空库/异常两条回落路径同链清。
    /// </summary>
    public sealed class SkillSoundOverrideRulesTests
    {
        // ============================================================================================
        // 一、Core 登记簿（行为面）
        // ============================================================================================

        [Fact]
        public void TrySet_EmptySoundKey_IsRejected()
        {
            SkillSoundOverrideRules.Clear();
            // §8 P0-4：空串 = 「没填」，不是「显式静音」。注册了就会盖掉代码默认音效 ⇒ 必须拒收。
            Assert.False(SkillSoundOverrideRules.TrySet("dd_custom_silent", "", 1f, 1f));
            Assert.False(SkillSoundOverrideRules.TrySet("dd_custom_silent", "   ", 1f, 1f));
            Assert.False(SkillSoundOverrideRules.TrySet("dd_custom_silent", "\t", 1f, 1f));
            Assert.False(SkillSoundOverrideRules.TrySet("dd_custom_silent", null, 1f, 1f));
            Assert.Equal(0, SkillSoundOverrideRules.Count);
            Assert.Empty(SkillSoundOverrideRules.Snapshot());

            // 已登记的好音效不得被后来的空 sound_key 冲掉（改名/清空字段重存 = 退回默认音效，不是静音）
            Assert.True(SkillSoundOverrideRules.TrySet("dd_custom_kept", "sfx_sword_swing", 1f, 1f));
            Assert.False(SkillSoundOverrideRules.TrySet("dd_custom_kept", "", 1f, 1f));
            Assert.Equal("sfx_sword_swing", SkillSoundOverrideRules.Snapshot()[0].SoundRaw);
            SkillSoundOverrideRules.Clear();
        }

        [Fact]
        public void TrySet_EmptySkillId_IsRejected()
        {
            SkillSoundOverrideRules.Clear();
            Assert.False(SkillSoundOverrideRules.TrySet("", "sfx_sword_swing", 1f, 1f));
            Assert.False(SkillSoundOverrideRules.TrySet("   ", "sfx_sword_swing", 1f, 1f));
            Assert.False(SkillSoundOverrideRules.TrySet(null, "sfx_sword_swing", 1f, 1f));
            Assert.Equal(0, SkillSoundOverrideRules.Count);
            SkillSoundOverrideRules.Clear();
        }

        [Fact]
        public void TrySet_SameIdOverwritesInsteadOfAppending()
        {
            SkillSoundOverrideRules.Clear();
            Assert.True(SkillSoundOverrideRules.TrySet("dd_custom_a", "sfx_sword_swing", 0.5f, 1.2f));
            Assert.True(SkillSoundOverrideRules.TrySet("dd_custom_a", "file:dd_boom.wav", 0.9f, 0.8f));

            Assert.Equal(1, SkillSoundOverrideRules.Count);
            List<SkillSoundOverrideEntry> snap = SkillSoundOverrideRules.Snapshot();
            SkillSoundOverrideEntry entry = Assert.Single(snap);
            Assert.Equal("dd_custom_a", entry.SkillId);
            Assert.Equal("file:dd_boom.wav", entry.SoundRaw);   // 后写覆盖前写（定义库全量重载语义）
            Assert.Equal(0.9f, entry.Volume, 3);
            Assert.Equal(0.8f, entry.Pitch, 3);
            SkillSoundOverrideRules.Clear();
        }

        [Fact]
        public void TrySet_KeyIsOrdinalIgnoreCase_LikeHostMap()
        {
            // 与宿主 SkillSounds.MapBySkillId 同口径：先登记大小写变体，再按小写清 ⇒ 必须清得掉
            SkillSoundOverrideRules.Clear();
            Assert.True(SkillSoundOverrideRules.TrySet("DD_Custom_Case", "sfx_sword_swing", 1f, 1f));
            Assert.True(SkillSoundOverrideRules.Contains("dd_custom_case"));
            Assert.True(SkillSoundOverrideRules.Remove("dd_custom_case"));
            Assert.Equal(0, SkillSoundOverrideRules.Count);
            SkillSoundOverrideRules.Clear();
        }

        [Fact]
        public void Clear_And_Remove_DropEntries()
        {
            SkillSoundOverrideRules.Clear();
            Assert.True(SkillSoundOverrideRules.TrySet("dd_custom_a", "sfx_a", 1f, 1f));
            Assert.True(SkillSoundOverrideRules.TrySet("dd_custom_b", "sfx_b", 1f, 1f));
            Assert.Equal(2, SkillSoundOverrideRules.Count);

            Assert.True(SkillSoundOverrideRules.Remove("dd_custom_a"));
            Assert.False(SkillSoundOverrideRules.Remove("dd_custom_missing"));
            Assert.Equal(1, SkillSoundOverrideRules.Count);

            SkillSoundOverrideRules.Clear();
            Assert.Equal(0, SkillSoundOverrideRules.Count);
            Assert.Empty(SkillSoundOverrideRules.Snapshot());
        }

        [Fact]
        public void Snapshot_ReturnsDetachedCopies_SoReplayCanIterateWhileRegistryChanges()
        {
            SkillSoundOverrideRules.Clear();
            Assert.True(SkillSoundOverrideRules.TrySet("dd_custom_a", "sfx_a", 0.4f, 1.1f));
            List<SkillSoundOverrideEntry> snapshot = SkillSoundOverrideRules.Snapshot();

            // 改副本不得改到登记簿（重放期间调用方持有的是快照，不是活对象）
            snapshot[0].SoundRaw = "sfx_mutated";
            Assert.Equal("sfx_a", SkillSoundOverrideRules.Snapshot()[0].SoundRaw);

            // 快照取完后清空登记簿，快照内容仍在（清旧 + 重放两件事互不干扰）
            Assert.True(SkillSoundOverrideRules.TrySet("dd_custom_b", "sfx_b", 1f, 1f));
            SkillSoundOverrideRules.Clear();
            Assert.Equal(0, SkillSoundOverrideRules.Count);
            Assert.Single(snapshot);
            Assert.Equal("sfx_mutated", snapshot[0].SoundRaw);   // 副本自身的改动照旧保留（与登记簿无关）
        }

        // ============================================================================================
        // 二、SkillSounds 宿主接线（源码锁）：重放 / 空串守卫 / 清旧
        // ============================================================================================

        [Fact]
        public void SourceLock_EnsureLoaded_ReplaysOverridesAfterPresentationTable()
        {
            string sounds = SourceText("src", "SkillSounds.cs");
            string body = SourceLockKit.ExtractMethodBody(sounds, "public static void EnsureLoaded()");

            int clear = body.IndexOf("MapBySkillId.Clear();", StringComparison.Ordinal);
            int csv = body.IndexOf("LoadPresentationCsv();", StringComparison.Ordinal);
            int replay = body.IndexOf("ReplaySkillIdOverrides();", StringComparison.Ordinal);

            Assert.True(clear >= 0, "EnsureLoaded 必须先清表（否则重复装载会残留）");
            Assert.True(csv > clear, "表现表装载必须在清表之后");
            // §8 P0-5 的锁点：重放必须在灌表**之后**（先表后覆盖 = 玩家定义优先），删掉这行 ⇒ dd_soundreload 一敲全丢
            Assert.True(replay > csv, "EnsureLoaded 必须在灌完表现表后重放显式登记簿（否则 dd_soundreload 会把自定义音效全丢）");
            Assert.Equal(1, CountOccurrences(sounds, "ReplaySkillIdOverrides();"));
        }

        [Fact]
        public void SourceLock_ReplayReadsRegistrySnapshot_AndWritesHostMap()
        {
            string sounds = SourceText("src", "SkillSounds.cs");
            string replay = SourceLockKit.ExtractMethodBody(sounds, "private static int ReplaySkillIdOverrides()");

            Assert.Contains("SkillSoundOverrideRules.Snapshot()", replay);
            Assert.Contains("MapBySkillId[entry.SkillId] = spec;", replay);
            Assert.Contains("BuildSpec(entry.SoundRaw, entry.Volume, entry.Pitch)", replay);
            // 登记簿存原文、宿主负责解析/钳制（单一实现点）：重放里不得另写一份 Mathf.Clamp
            Assert.DoesNotContain("Clamp01(", replay);
            Assert.DoesNotContain("Clamp(", replay);
        }

        [Fact]
        public void SourceLock_RegisterSkillIdOverride_GoesThroughRegistryGuard()
        {
            string sounds = SourceText("src", "SkillSounds.cs");
            string body = SourceLockKit.ExtractMethodBody(sounds,
                "public static void RegisterSkillIdOverride(string skillId, string soundRaw, float volume = 1f, float pitch = 1f)");

            int guard = body.IndexOf("SkillSoundOverrideRules.TrySet(", StringComparison.Ordinal);
            int parse = body.IndexOf("BuildSpec(", StringComparison.Ordinal);
            Assert.True(guard >= 0, "注册必须经 Core 登记簿（空串守卫单源）");
            Assert.True(parse > guard, "守卫必须在解析/写入之前（否则 Parse(\"\") 已把 spec 造出来）");
            // 空串判据不得在宿主再码一份（单源在 SkillSoundOverrideRules.TrySet）
            Assert.DoesNotContain("IsNullOrWhiteSpace(soundRaw)", body);
            Assert.DoesNotContain("IsNullOrEmpty(soundRaw)", body);
        }

        [Fact]
        public void SourceLock_ClearSkillIdOverrides_EmptiesRegistryAndHostMap()
        {
            string sounds = SourceText("src", "SkillSounds.cs");
            string body = SourceLockKit.ExtractMethodBody(sounds, "public static void ClearSkillIdOverrides()");

            Assert.Contains("SkillSoundOverrideRules.Clear();", body);
            Assert.Contains("MapBySkillId.Remove(entry.SkillId)", body);
            // 摘掉覆盖后要把表现表值补回（覆盖 id 恰好也是表内 id 的极端情形），否则会留一个洞里
            Assert.Contains("LoadPresentationCsv();", body);
        }

        [Fact]
        public void SourceLock_ResolveChain_DoesNotTouchOverrideRegistry()
        {
            // 红线：不改 SkillSounds.Resolve 与登记簿的边界（覆盖只经 MapBySkillId 生效 ⇒ Resolve 里不得出现登记簿调用；
            // 候选键生成自 2026-12-24 器武魂音效修复起接入 PresentationKeyCandidates，锁在 PresentationResolveRulesTests）。
            string sounds = SourceText("src", "SkillSounds.cs");
            string resolve = SourceLockKit.ExtractMethodBody(sounds, "public static DdSoundSpec Resolve(string skillId");
            Assert.DoesNotContain("SkillSoundOverrideRules", resolve);
            Assert.Contains("OrbitVolleyRules.ResolveSoundKeys(", resolve);
            Assert.Contains("MapBySkillId.TryGetValue(key, out spec)", resolve);
        }

        [Fact]
        public void SourceLock_Reload_RebuildsThroughEnsureLoaded_SoOverridesSurviveSoundReload()
        {
            string sounds = SourceText("src", "SkillSounds.cs");
            string reload = SourceLockKit.ExtractMethodBody(sounds, "public static void Reload()");
            Assert.Contains("s_loaded = false;", reload);
            Assert.Contains("EnsureLoaded();", reload);
            // 控制台 dd_soundreload 的调用点仍在 ConsoleCommands（本片不动它；改线就说明有人绕开了重放路径）
            string console = SourceText("src", "ConsoleCommands.cs");
            Assert.Contains("SkillSounds.Reload();", console);
        }

        // ============================================================================================
        // 三、SkillSystem 注册点顺序（源码锁）
        // ============================================================================================

        [Fact]
        public void Host_RegistrationHappensAfterMergeAdmissionAndBuild()
        {
            string load = SourceLockKit.ExtractMethodBody(SourceText("src", "SkillSystem.cs"),
                "private static SkillCustomRegistryResult LoadCustomDefinitions()");

            int admission = load.IndexOf("SkillUserLibraryAdmission.RejectLintRed(", StringComparison.Ordinal);
            int merge = load.IndexOf("SkillBaselineMerge.Merge(", StringComparison.Ordinal);
            int build = load.IndexOf("SkillCustomGrantRegistry.Build(defs)", StringComparison.Ordinal);
            int register = load.IndexOf("SkillSounds.RegisterSkillIdOverride(", StringComparison.Ordinal);

            Assert.True(admission > 0, "缺少合并前冒牌 id 预检");
            Assert.True(merge > admission, "预检必须在合并之前");
            Assert.True(build > merge, "入池 Build 必须在合并之后");
            // 被准入层拒收的定义（冒牌基线形态 id）不得注册音效 ⇒ 注册点必须在预检与 Build 之后
            Assert.True(register > build, "音效注册必须在「预检 + 合并 + Build」之后（被拒定义不得注册音效）");
        }

        [Fact]
        public void Host_RegistersUserLibraryDefsOnly_NotBuiltinOnes()
        {
            string load = SourceLockKit.ExtractMethodBody(SourceText("src", "SkillSystem.cs"),
                "private static SkillCustomRegistryResult LoadCustomDefinitions()");

            // 只走 userDefs：内置库 1082 条音效的真源是表现表（2026-12-24 器武魂音效修复后内置技能按候选键命中表现表音效），
            // 拿内置 def 的 sound_key 去覆盖表就是第二次裁决 ⇒ 禁止。
            Assert.Contains("SkillSounds.RegisterSkillIdOverride(userDef.SkillId, userDef.SoundKey, userDef.Volume, userDef.Pitch);", load);
            Assert.Contains("for (int i = 0; i < userDefs.Count; i++)", load);

            // 每轮注册前先清旧登记（防已删/改名 id 残留）。
            // P1-2（2026-12-07 补审）：旧版用 `load.IndexOf(clear)` 取**首个** clear，而文件首个 clear 在「空库早退」分支
            // （Build 之前）——删掉真正那行（Build 之后、注册之前）测试照绿 = 假锁。现改为**按 Build 锚点向后搜**：
            // 必须存在一处 clear 落在 Build(defs) 之后、RegisterSkillIdOverride 之前。
            int build = load.IndexOf("SkillCustomGrantRegistry.Build(defs)", StringComparison.Ordinal);
            Assert.True(build > 0, "缺少入池 Build 锚点（本锁以它为基准向后找清旧）");
            int clearAfterBuild = load.IndexOf("SkillSounds.ClearSkillIdOverrides();", build, StringComparison.Ordinal);
            int register = load.IndexOf("SkillSounds.RegisterSkillIdOverride(", StringComparison.Ordinal);
            Assert.True(clearAfterBuild > build, "Build 之后必须再清一次旧登记（空库分支那次清不掉本轮已删/改名的 id）");
            Assert.True(register > clearAfterBuild, "每轮清旧必须在注册之前（否则改名的 id 会把上一轮音效赖在表里）");
        }

        [Fact]
        public void Host_EmptyLibraryAndExceptionPaths_ClearOverridesToo()
        {
            string load = SourceLockKit.ExtractMethodBody(SourceText("src", "SkillSystem.cs"),
                "private static SkillCustomRegistryResult LoadCustomDefinitions()");

            int emptyReturn = load.IndexOf("Catalog.RegisterCustomDefs(null);", StringComparison.Ordinal);
            Assert.True(emptyReturn > 0, "缺少空库回落分支");
            int clearAfterEmpty = load.IndexOf("SkillSounds.ClearSkillIdOverrides();", emptyReturn, StringComparison.Ordinal);
            Assert.True(clearAfterEmpty > emptyReturn, "空库分支必须同链清掉显式音效（不得留上一轮覆盖）");

            // 异常回落分支也必须清（catch 里的 RegisterCustomDefs(null) 是它的锚）
            int catchAt = load.IndexOf("catch (Exception e)", StringComparison.Ordinal);
            Assert.True(catchAt > 0, "缺少异常回落分支");
            int clearInCatch = load.IndexOf("SkillSounds.ClearSkillIdOverrides();", catchAt, StringComparison.Ordinal);
            Assert.True(clearInCatch > catchAt, "异常回落分支必须同链清掉显式音效");
        }

        // ---------------- 源码锁辅助 ----------------

        private static string SourceText(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static int CountOccurrences(string text, string needle)
        {
            int n = 0;
            int at = 0;
            while (true)
            {
                int hit = text.IndexOf(needle, at, StringComparison.Ordinal);
                if (hit < 0) return n;
                n++;
                at = hit + needle.Length;
            }
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            return Path.GetFullPath(Path.Combine(Path.GetDirectoryName(testFile), ".."));
        }
    }
}
