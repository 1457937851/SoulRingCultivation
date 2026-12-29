using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// C 波 · S5 · C5（援护）**源码锁**：规格 §5.6 明列的五条撤销/单点锁 + 两条本片自证锁。
    ///
    /// <para>为什么这一片特别需要撤销锁：R2 的方案（`allowParry=false` + 改 `ReceiveSharedDamage`）已经被 A5
    /// 整套撤销，但「撤销」只体现在**代码里没有它**——没有断言的话，下一个人照着旧规格把方案加回来，
    /// 回归面会悄悄扩大到核心防御链（`CombatPipeline`），而且不会有任何用例变红。这五条就是那道墙。</para>
    /// </summary>
    public sealed class AllyGuardLockTests
    {
        // ============================================================================================
        // 一、R2 方案撤销锁（规格 §5.6 ①②⑤）
        // ============================================================================================

        [Fact]
        public void AllowParry_DoesNotExistAnywhere()
        {
            // R3 撤 `allowParry` 形参：一旦回流，`ApplyDefenseMitigationBeforeShield` 的签名就变了，
            // 生命链接（W12_A05）与弹反核销顺序全被牵动（B3 论证过「强制 parried=false 会误核销弹反层」）
            List<string> hits = ScanSources("allowParry");
            Assert.True(hits.Count == 0, "allowParry 已按 A5 撤销，但出现在：" + string.Join("、", hits));
        }

        [Fact]
        public void ReceiveSharedDamage_NeverEntersTheDefensePipeline()
        {
            // 撤销锁：R2 想在这里插「真格挡判定」。现在必须继续直调 ApplyDamage（护盾/死志自己会走）
            string src = ReadSource("src", "AllyDamageShareRuntime.cs");
            string body = SourceLockKit.ExtractMethodBody(src, "public static void ReceiveSharedDamage(");

            Assert.DoesNotContain("ApplyDefenseMitigationBeforeShield(", body);
            Assert.Contains("local.ApplyDamage(shareHit", body);
        }

        [Fact]
        public void AllyGuardOffsetKey_NowhereInTheRepo()
        {
            // R3 撤 `ally_guard_offset` 键：偏移是代码常量（AllyGuardOffsetMeters），写了这个键就是走回头路
            var hits = new List<string>();
            hits.AddRange(ScanSources("ally_guard_offset"));
            hits.AddRange(ScanDataAndDocs("ally_guard_offset"));
            Assert.True(hits.Count == 0, "已撤销的旧键名仍出现在：" + string.Join("、", hits));
        }

        // ============================================================================================
        // 二、单点锁（规格 §5.6 ③④）
        // ============================================================================================

        [Fact]
        public void ApplyAllyBuff_DerivesChargesExactlyOnce()
        {
            string src = ReadSource("src", "CoopSyncManager.cs");
            string body = SourceLockKit.ExtractMethodBody(src, "private static void RPC_ApplyAllyBuff(");

            // 派生点唯一：两处派生 = 两条口径（一处按 maxStacks、一处按 value 之类）
            Assert.Equal(1, CountOf(body, "IsChargeOnlyStat("));
            Assert.Contains("Charges = SkillChargeRules.IsChargeOnlyStat(stat) ? Mathf.Max(1, maxStacks) : 0", body);
            // 包布局不变：不许在收端偷偷再读第 8 个字段（那就是换包）
            Assert.DoesNotContain("pkg.ReadInt()\n                pkg.ReadInt()", body);
        }

        [Fact]
        public void ExecuteAllyGuard_HasExactlyOneTravelInvulnerable()
        {
            string src = ReadSource("src", "TraversalRuntime.cs");
            string body = SourceLockKit.ExtractMethodBody(src, "private static bool ExecuteAllyGuard(");

            // 短无敌唯一一处（0.3s 防落地被围；与「两人各一层免伤」是两件事）
            Assert.Equal(1, CountOf(body, "SetTravelInvulnerable("));
            Assert.Contains("SetTravelInvulnerable(caster, 0.3f)", body);
            // 免疫发放不在宿主里硬编码（数据侧 apply_buff 是唯一处）
            Assert.DoesNotContain("StatusStat.HitImmune", body);
            Assert.DoesNotContain("ReceiveSharedDamage", body);
            Assert.DoesNotContain("ApplyDefenseMitigationBeforeShield(", body);
        }

        /// <summary>
        /// 规格 §5.6「不可瞬移四态 ⇒ 只发免疫」的可执行锁（宿主侧、离线无真 Player，只能钉源码）。
        /// 骑乘/附着/游泳/离地四态只关掉位移，载荷（`hit_immune`）必须**无条件**照发——
        /// 反过来（用 travelled 当载荷闸门）就是「船上按技能连免疫都拿不到」，G5 解耦被悄悄改回。
        /// </summary>
        [Fact]
        public void ExecuteAllyGuard_FourUntraversableStates_SkipTravelOnly()
        {
            string src = ReadSource("src", "TraversalRuntime.cs");
            string body = SourceLockKit.ExtractMethodBody(src, "private static bool ExecuteAllyGuard(");

            // ① 四态都在，且是同一布尔短路的整体（少一个 = 该态会瞬移）
            Assert.Contains("!caster.IsAttached() && !caster.IsAttachedToShip()", body);
            Assert.Contains("&& !caster.IsSwimming() && caster.IsOnGround()", body);
            Assert.Contains("if (guardMode == AllyGuardMode.AllyGuard && bodyMoveAllowed && canTravel)", body);

            // ② 位移全在 canTravel 之后；载荷与 travelled 无关（不受四态/落点失败拦截）
            int gate = body.IndexOf("bool canTravel =", StringComparison.Ordinal);
            int invul = body.IndexOf("SetTravelInvulnerable(caster, 0.3f)", StringComparison.Ordinal);
            int payload = body.IndexOf("ExecuteCorridorOrEndpointPayloads(ctx, from, to,", StringComparison.Ordinal);
            Assert.True(gate >= 0 && invul > gate, "短无敌必须只在「能瞬移」之后挂");
            Assert.Equal(1, CountOf(body, "ExecuteCorridorOrEndpointPayloads(ctx, from, to,"));
            Assert.True(payload > invul, "载荷必须在位移块之后无条件执行");
            // 载荷不受 travelled 闸门：方法里每个「if (travelled)」都只能是通知文案的 else-if——
            // 若有人把载荷包进 `if (travelled) { }`，会多出一个裸 if（本断言红）
            Assert.Equal(CountOf(body, "else if (travelled)"), CountOf(body, "if (travelled)"));
        }

        // ============================================================================================
        // 三、本片自证锁
        // ============================================================================================


        [Fact]
        public void AllyGuardOffsetConstant_IsSingleSourced()
        {
            // 1.2f 只准出现在 Core 常量一处：宿主写死数字 = 改常量不生效（两种口径同时存在）
            string core = ReadSource("src", "Core", "SkillWorldHookRules.cs");
            Assert.Contains("public const float AllyGuardOffsetMeters = 1.2f;", core);

            string runtime = ReadSource("src", "TraversalRuntime.cs");
            string body = SourceLockKit.ExtractMethodBody(runtime, "private static bool ExecuteAllyGuard(");
            Assert.DoesNotContain("1.2f", body);
        }

        // --------------------------------------------------------------------------------------------
        // 辅助
        // --------------------------------------------------------------------------------------------

        private static List<string> ScanSources(string needle)
        {
            var hits = new List<string>();
            string root = Path.Combine(RepoRoot(), "src");
            foreach (string file in Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories))
            {
                if (file.Replace('\\', '/').Contains("/obj/") || file.Replace('\\', '/').Contains("/bin/")) continue;
                string text = File.ReadAllText(file);
                if (text.IndexOf(needle, StringComparison.Ordinal) < 0) continue;
                hits.Add(Path.GetRelativePath(RepoRoot(), file).Replace('\\', '/'));
            }
            return hits;
        }

        private static List<string> ScanDataAndDocs(string needle)
        {
            var hits = new List<string>();
            string root = RepoRoot();
            string[] dirs = { "data", "docs", Path.Combine("dev", "ai-schema-pack") };
            for (int d = 0; d < dirs.Length; d++)
            {
                string dir = Path.Combine(root, dirs[d]);
                if (!Directory.Exists(dir)) continue;
                foreach (string file in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
                {
                    string lower = file.ToLowerInvariant();
                    if (!(lower.EndsWith(".json") || lower.EndsWith(".csv") || lower.EndsWith(".md"))) continue;
                    string text = File.ReadAllText(file);
                    if (text.IndexOf(needle, StringComparison.Ordinal) < 0) continue;
                    hits.Add(Path.GetRelativePath(root, file).Replace('\\', '/'));
                }
            }
            return hits;
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            for (int i = 0; i < parts.Length; i++) path = Path.Combine(path, parts[i]);
            Assert.True(File.Exists(path), "找不到源文件：" + path);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static int CountOf(string text, string needle)
        {
            int count = 0;
            int at = 0;
            while (true)
            {
                int hit = text.IndexOf(needle, at, StringComparison.Ordinal);
                if (hit < 0) return count;
                count++;
                at = hit + needle.Length;
            }
        }
    }
}
