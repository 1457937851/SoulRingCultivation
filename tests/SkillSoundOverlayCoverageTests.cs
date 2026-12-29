using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// M8-28 C04 xUnit 契约：演出覆盖层音效覆盖全部 8 个 <c>SkillSounds.Play</c> 调用点（弹道生成/命中/环绕齐射/格挡反击）。
    ///
    /// **可测边界（如实声明）**：插件层不能进测试进程（UnityEngine/BepInEx），所以「Play 真的放出覆盖层那个音」无法在这里听。
    /// 本文件锁三层可静态判定的事实：
    ///   ① **调用点**：src 下每一个 <c>SkillSounds.Play(</c> 实参都是 8 个，且末参是覆盖层取源（`OverlayText`）→ 参数断言；
    ///   ② **单一取源**：SoulState → 覆盖层文本只有一个公开入口（`SoulSkillFx.OverlayText(SoulState)`），
    ///      三个业务文件里不得再手抄 `PresOverlayText`；
    ///   ③ **缺省=旧行为**：7 参旧重载不再以空串丢弃覆盖层，覆盖层文本为空时 `PresentationOverlay.Apply` 原样返回基线字段
    ///      （纯核心真类断言）。
    /// **端内待验（明说未覆盖）**：真机上弹道生成/命中/环绕齐射/格挡反击四处音效是否随覆盖层开关切换、显式 none 是否真静音。
    /// </summary>
    public sealed class SkillSoundOverlayCoverageTests
    {
        // 只列本单实际接线的三个演出分支文件；SkillPrimitiveRunner 不在本单文件边界内（它原本就经局部 overlayText 变量传参）。
        private static readonly string[] OverlayAwareFiles =
        {
            "SkillProjectiles.cs",
            "OrbitVolleyRuntime.cs",
            "SkillSpecialHooks.cs"
        };

        // ---------------- ① 调用点参数断言：8 点全传 overlay ----------------

        [Fact]
        public void EveryPlayCallInPlugin_PassesOverlayTextAsEighthArgument()
        {
            var sites = PlayCallSites();
            Assert.True(sites.Count == 8, "SkillSounds.Play 调用点应为 8 处（1 主施放 + 7 演出分支），实测 " + sites.Count + "："
                + string.Join(" | ", sites.ConvertAll(s => s.File + "@" + s.Index).ToArray()));

            for (int i = 0; i < sites.Count; i++)
            {
                var site = sites[i];
                Assert.True(site.Args.Count == 8,
                    site.File + " 的调用只传了 " + site.Args.Count + " 个实参 → 覆盖层音效不生效：" + site.Text);
                Assert.Contains("overlaytext", site.Args[site.Args.Count - 1].ToLowerInvariant(), StringComparison.Ordinal);
            }
        }

        [Fact]
        public void SevenHistoricallySilentSites_AreTheOnesNowCarryingOverlay()
        {
            // 工单点名的 7 处（弹道生成 ×2、旧通道生成、齐射演出、环绕 spawn/fire、格挡反击）+ 主施放 1 处。
            string projectiles = ReadSource("SkillProjectiles.cs");
            Assert.Equal(2, CountOccurrences(projectiles,
                "SkillSounds.Play(ctx.Soul, ctx.Caster, ctx.Plan.SkillId, wid, rawName, \"\", null, SoulSkillFx.OverlayText(ctx.Soul));"));
            Assert.Equal(1, CountOccurrences(projectiles,
                "SkillSounds.Play(soul, player, resolved.SkillId, skill.WuhunId, resolved.Name, \"\", null, SoulSkillFx.OverlayText(soul));"));
            Assert.Equal(1, CountOccurrences(projectiles,
                "SkillSounds.Play(soul, player, sid, wid, baseName, suffix, fallbackHint, SoulSkillFx.OverlayText(soul));"));

            string orbit = ReadSource("OrbitVolleyRuntime.cs");
            Assert.Equal(1, CountOccurrences(orbit,
                "SkillSounds.Play(ctx.Soul, ctx.Caster, ctx.Plan.SkillId, ctx.Plan.WuhunId, baseName, \"spawn\", \"sfx_sword_swing\", SoulSkillFx.OverlayText(ctx.Soul));"));
            Assert.Equal(1, CountOccurrences(orbit,
                "SkillSounds.Play(_ctx.Soul, _ctx.Caster, _ctx.Plan.SkillId, _ctx.Plan.WuhunId, baseName, \"fire\", \"sfx_sword_hit\", SoulSkillFx.OverlayText(_ctx.Soul));"));

            string hooks = ReadSource("SkillSpecialHooks.cs");
            Assert.Equal(1, CountOccurrences(hooks,
                "SkillSounds.Play(soul, player, sid, wid, sname, \"counter\", \"sfx_metal_shield_blocked\", SoulSkillFx.OverlayText(soul));"));

            string runner = ReadSource("SkillPrimitiveRunner.cs");
            Assert.Equal(1, CountOccurrences(runner, "SkillSounds.Play(ctx.Soul, ctx.Caster, sid, ctx.Plan.WuhunId, baseName, \"\", null, overlayText);"));
        }

        [Fact]
        public void NoSevenArgumentPlayCallRemains_NoSilentOverlayDrop()
        {
            // 防复发：任何一处 7 参调用都会静默丢覆盖层（正是 C04 的成因）。
            var sites = PlayCallSites();
            for (int i = 0; i < sites.Count; i++)
            {
                Assert.False(sites[i].Args.Count == 7, "仍有 7 参调用（丢覆盖层）：" + sites[i].File + " " + sites[i].Text);
            }
        }

        // ---------------- ② 单一取源：SoulState → overlay 文本只有一个公开入口 ----------------

        [Fact]
        public void OverlayTextAccessor_IsPublicAndSingleSourced()
        {
            string fx = ReadSource("SoulSkillFx.cs");
            Assert.Contains("public static string OverlayText(SoulState soul)", fx, StringComparison.Ordinal);
            Assert.Contains("return soul != null ? soul.PresOverlayText : \"\";", fx, StringComparison.Ordinal);
            // R2-A-r2：SoulState 版是唯一公开入口；ctx 版收 private（外部业务文件全传 soul），
            // 否则两个公开重载都能收 null，调用点 OverlayText(null) 歧义。
            Assert.Contains("private static string OverlayText(SkillExecutionContext ctx)", fx, StringComparison.Ordinal);
            Assert.DoesNotContain("public static string OverlayText(SkillExecutionContext ctx)", fx, StringComparison.Ordinal);
        }

        [Fact]
        public void BusinessFiles_DoNotHandCopyPresOverlayText()
        {
            // 三个业务文件只经 SoulSkillFx.OverlayText 取覆盖层，不各自手写 null 判空（防「同语义两处各写」）。
            for (int i = 0; i < OverlayAwareFiles.Length; i++)
            {
                string src = ReadSource(OverlayAwareFiles[i]);
                Assert.DoesNotContain("PresOverlayText", src, StringComparison.Ordinal);
            }
        }

        [Fact]
        public void LegacySevenArgOverload_NoLongerDropsOverlay()
        {
            // 兼容重载保留（避免下游编译断裂），但内部从 soul 补取覆盖层，不再硬塞 ""。
            string sounds = ReadSource("SkillSounds.cs");
            Assert.Equal(2, CountOccurrences(sounds, "public static void Play(SoulState soul, Player player, string skillId, string wid, string name, string slotSuffix, string fallbackHint"));
            Assert.Contains("Play(soul, player, skillId, wid, name, slotSuffix, fallbackHint, SoulSkillFx.OverlayText(soul));", sounds, StringComparison.Ordinal);
            Assert.DoesNotContain("Play(soul, player, skillId, wid, name, slotSuffix, fallbackHint, \"\");", sounds, StringComparison.Ordinal);
        }

        // ---------------- ③ 缺省=旧行为（纯核心真类断言） ----------------

        [Fact]
        public void Apply_WithEmptyOverlayText_LeavesBaselineSoundUntouched()
        {
            var baseline = new SkillPresentationRowV2
            {
                SkillId = "W01-S01",
                SoundKey = "sfx_base_swing",
                Volume = 0.8f,
                Pitch = 1.1f
            };

            var eff = PresentationOverlay.Apply("W01-S01", baseline, "");
            Assert.Equal("sfx_base_swing", eff.SoundKey);
            Assert.Equal(0.8f, eff.Volume, 3);
            Assert.Equal(1.1f, eff.Pitch, 3);
        }

        [Fact]
        public void Apply_WithSoundOverlay_ReplacesSoundFieldsOnly()
        {
            var entry = new PresentationOverlayEntry
            {
                SkillId = "W01-S01",
                HasSound = true,
                SoundKey = "sfx_overlay_hit",
                Volume = 0.4f,
                Pitch = 1.35f
            };
            string overlayText = PresentationOverlay.Encode(new List<PresentationOverlayEntry> { entry });

            var baseline = new SkillPresentationRowV2
            {
                SkillId = "W01-S01",
                SoundKey = "sfx_base_swing",
                Volume = 1f,
                Pitch = 1f,
                AnimSpec = "slash1"
            };

            var eff = PresentationOverlay.Apply("W01-S01", baseline, overlayText);
            Assert.Equal("sfx_overlay_hit", eff.SoundKey);
            Assert.Equal(0.4f, eff.Volume, 3);
            Assert.Equal(1.35f, eff.Pitch, 3);
            // additive 覆盖：未设 HasAnim → 动作仍走基线
            Assert.Equal("slash1", eff.AnimSpec);
            // 基线对象不得被就地改写（共享缓存）
            Assert.Equal("sfx_base_swing", baseline.SoundKey);
        }

        // ---------------- ④ 真机音效路径源码锁（R2-A-r2） ----------------

        [Fact]
        public void ResolveWithOverlay_WithEmptyOverlay_FallsBackToBaselineResolve()
        {
            // SkillSounds 依赖 UnityEngine（Mathf/Parse），插件层不进测试进程 → 真机「空 overlay 播基线音」不可直测，
            // 只能按仓库源码锁范式（同本文件 ①②）钉住逻辑骨架：
            //   ① 覆盖层分支的准入门槛必须是 overlayText 非空（空 overlay 连表都不查）；
            //   ② 函数尾部无条件 return Resolve(...) → 空 overlay / 查不到条目 / 条目无 SoundKey 全部落基线。
            string body = MethodBody(ReadSource("SkillSounds.cs"), "public static DdSoundSpec ResolveWithOverlay(");

            int gate = body.IndexOf("if (!string.IsNullOrEmpty(overlayText)", StringComparison.Ordinal);
            int lookup = body.IndexOf("PresentationOverlay.TryGetEntry(", StringComparison.Ordinal);
            int fallback = body.LastIndexOf("return Resolve(skillId, wid, name, slotSuffix);", StringComparison.Ordinal);

            Assert.True(gate >= 0, "ResolveWithOverlay 缺「overlayText 非空」门槛 → 空 overlay 会误查覆盖层表：" + body);
            Assert.True(lookup > gate, "覆盖层查询必须在门槛之内（gate=" + gate + ", lookup=" + lookup + "）");
            Assert.True(fallback > lookup, "覆盖层未命中必须落基线 Resolve，且在查询之后（fallback=" + fallback + "）");
            Assert.Equal(1, CountOccurrences(body, "return Resolve(skillId, wid, name, slotSuffix);"));
            // 基线回落尾部不得自带 Parse/构造 spec（否则空 overlay 也会换音）
            Assert.DoesNotContain("Parse(", body.Substring(fallback), StringComparison.Ordinal);
        }

        // ---------------- 源码锁辅助 ----------------

        private sealed class PlayCallSite
        {
            public string File;
            public int Index;
            public string Text;
            public List<string> Args;
        }

        /// <summary>扫 src/*.cs 里所有 `SkillSounds.Play(` 调用，括号配平取实参。</summary>
        private static List<PlayCallSite> PlayCallSites()
        {
            var sites = new List<PlayCallSite>();
            string dir = Path.Combine(RepoRoot(), "src");
            foreach (string path in Directory.GetFiles(dir, "*.cs", SearchOption.AllDirectories))
            {
                string src = new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
                int from = 0;
                while (true)
                {
                    int at = src.IndexOf("SkillSounds.Play(", from, StringComparison.Ordinal);
                    if (at < 0) break;
                    int open = src.IndexOf('(', at);
                    int depth = 0;
                    int end = -1;
                    for (int i = open; i < src.Length; i++)
                    {
                        if (src[i] == '(') depth++;
                        else if (src[i] == ')')
                        {
                            depth--;
                            if (depth == 0) { end = i; break; }
                        }
                    }
                    Assert.True(end > open, "调用未闭合：" + path);
                    string inner = src.Substring(open + 1, end - open - 1);
                    sites.Add(new PlayCallSite
                    {
                        File = Path.GetFileName(path),
                        Index = at,
                        Text = src.Substring(at, end - at + 1),
                        Args = SplitTopLevelArgs(inner)
                    });
                    from = end + 1;
                }
            }
            return sites;
        }

        private static List<string> SplitTopLevelArgs(string inner)
        {
            var list = new List<string>();
            int depth = 0;
            bool inString = false;
            int start = 0;
            for (int i = 0; i < inner.Length; i++)
            {
                char c = inner[i];
                if (inString)
                {
                    if (c == '\\') { i++; continue; }
                    if (c == '"') inString = false;
                    continue;
                }
                if (c == '"') { inString = true; continue; }
                if (c == '(' || c == '[' || c == '{') depth++;
                else if (c == ')' || c == ']' || c == '}') depth--;
                else if (c == ',' && depth == 0)
                {
                    list.Add(inner.Substring(start, i - start).Trim());
                    start = i + 1;
                }
            }
            string tail = inner.Substring(start).Trim();
            if (tail.Length > 0) list.Add(tail);
            return list;
        }

        /// <summary>「签名 + 方法体」整块委托 tests/SourceLockKit.cs 单源（配平跳过字面量/注释花括号；签名缺失或不闭合照旧显式失败）。</summary>
        private static string MethodBody(string src, string signature)
        {
            return SourceLockKit.ExtractMethodBlockIncludingSignature(src, signature);
        }

        private static string ReadSource(string fileName)
        {
            string path = Path.Combine(RepoRoot(), "src", fileName);
            Assert.True(File.Exists(path), "找不到源文件：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        private static int CountOccurrences(string haystack, string needle)
        {
            int count = 0;
            int from = 0;
            while (true)
            {
                int at = haystack.IndexOf(needle, from, StringComparison.Ordinal);
                if (at < 0) return count;
                count++;
                from = at + needle.Length;
            }
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
