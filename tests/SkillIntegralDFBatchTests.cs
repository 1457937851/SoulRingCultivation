using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 积分-d 收尾批 · 单 2 · ③：全量 auto 旧文案回写（§6.2 / R8 / R9）
    //
    // 口径：范围 = **全部 desc_auto=true 行**（v3 440 / v4 439），跑 Generate 落 display_desc；
    // 验收断言 = 「auto 行 display_desc == Generate(def)」（等价批量 RefreshIfAuto），不是某个子集。
    // 禁翻 desc_auto=false；手写行（含 3 条处决行）一个字都不许动。
    // ============================================================================================
    [Collection("StaticRuntimeState")]
    public sealed class SkillIntegralDFBatchTests
    {
        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static IReadOnlyList<SkillDefV3> LoadV3()
        {
            string path = Path.Combine(RepoRoot(), "dev", "migration", "skill_baseline_v3.json");
            SkillBaselineLoadResult r = SkillBaselineFile.Load(path);
            Assert.True(r.Ok, "v3 源库载入失败：" + r.Status + " " + r.Error);
            return r.Defs;
        }

        private static IReadOnlyList<SkillDefV3> LoadV4()
        {
            string path = Path.Combine(RepoRoot(), "data", CoreTableCatalog.BuiltinLibraryFiles[0]);
            SkillBaselineLoadResult r = SkillBaselineFile.Load(path);
            Assert.True(r.Ok, "v4 内置库载入失败：" + r.Status + " " + r.Error);
            return r.Defs;
        }

        private static SkillDefV3 Find(IReadOnlyList<SkillDefV3> defs, string id)
        {
            for (int i = 0; i < defs.Count; i++)
            {
                if (string.Equals(defs[i].SkillId, id, StringComparison.Ordinal)) return defs[i];
            }
            Assert.Fail("库里找不到技能：" + id);
            return null;
        }

        // ---------------------------------------------------------------- 1. 全量 auto 等价（核心断言）

        [Fact]
        public void Writeback_V3_AllAutoRowsEqualRuntimeForm()
        {
            // 回写口径（§6.2 的「全量 auto」按**运行期形态**生成）：display_desc 的消费者是运行期/编辑器，
            // 它们看到的 def 是「v4 经适配器重组出的 v3 形态」（SkillBaselineFile.Load(v4)）。
            // 因此写回值 = Generate(运行期形态)；对 W01_A06a（v4 侧被翻 false）退回归档形态生成。
            IReadOnlyList<SkillDefV3> v3 = LoadV3();
            IReadOnlyList<SkillDefV3> v4 = LoadV4();
            Assert.Equal(1562, v3.Count);

            var runtimeGen = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int i = 0; i < v4.Count; i++)
            {
                if (v4[i].DescAuto) runtimeGen[v4[i].SkillId] = SkillForgeDescription.Generate(v4[i]);
            }

            int auto = 0, divergent = 0;
            var stale = new List<string>();
            for (int i = 0; i < v3.Count; i++)
            {
                SkillDefV3 d = v3[i];
                if (!d.DescAuto) continue;
                auto++;
                string v3Gen = SkillForgeDescription.Generate(d);
                string expected;
                if (!runtimeGen.TryGetValue(d.SkillId, out expected))
                {
                    expected = v3Gen;                 // W01_A06a：v4 侧非 auto ⇒ 按归档形态生成
                    Assert.Equal("W01_A06a", d.SkillId);
                }
                else if (!string.Equals(v3Gen, expected, StringComparison.Ordinal))
                {
                    divergent++;                      // 归档形态与运行期形态渲染不同的行（已知形状差，见报告）
                }
                if (!string.Equals(d.DisplayDesc, expected, StringComparison.Ordinal)) stale.Add(d.SkillId);
            }
            Assert.Equal(440, auto);                  // R9：v3 口径 440
            Assert.True(stale.Count == 0,
                "以下 auto 行的 display_desc 与运行期形态生成串不一致：" + string.Join(", ", stale));
            // 归档形态 ≠ 运行期形态的 22 行（toggle/zone 载体、reactive 两行等形状差）：
            // 它们的 v3 display_desc 按运行期形态写（运行时/编辑器看到的就是这一句）。
            // 复算说明（描述补全批 A）：262d8ed9 登记 26 行 → 本批 22 行。少的 4 行 =
            // W07_A02a / W10_A02a / W10_A03a / W10_A04a（归档 v3 把半径写在 delivery_params.radius、
            // v4 运行期形态写在 target_params.radius），区域半径读点改走运行期优先链后两形态渲染一致，
            // 形状差自然消失 —— 是**变好**（生成侧更贴近运行期），不是断言放宽。
            // 描述补全批 B 复算：22 → 23（①W15_A02a：归档 knockback 旧值 6 vs v4 修正值 1）
            // → **26**（②W01_A05a / W03_A08a / W05_A03a：归档 v3 的 zone 扣资源键（drain_spirit_pct /
            // drain_hp_pct）不住在 delivery_params，运行期形态才有 ⇒ 扣资源句只在运行期形态出现）。
            // 再 +1 = **27**（W04_A01a：归档 v3 的 dash 行没有 distance_mode 键（v4 显式写 fixed），
            // 所以归档形态不出「向前」状语、运行期形态出 —— 同一原因族：运行期形态才是权威）。
            // display_desc 一律按运行期形态写，这是数据形状差不是漏写。
            // 自动描述审计批（2026-12-22）：27 → **26**（stun 类减益不再渲染运行期忽略的 value：
            // 归档形态与运行期形态的眩晕数值行从「眩晕 +1 / 眩晕」两种渲染归一为同一句，形状差自然消失）。
            // 自动描述四条登记不修项（2026-12-22）：26 → **27**（debuff-dot 补倍率后 W06_A03a 露出既有数据形状差：
            // 归档 v3 的 empower.attack_payload 仍是旧 `value=6` 无 `scale` ⇒ 归档渲染回落 0.35×；运行期形态
            // 经迁移器折成 `scale=0.5` ⇒ 0.5×。运行期形态才是权威，display_desc 仍按运行期写，非漏写）。
            // [规格同步 · 2026-12-26 恢复持续扣魂] 恢复 41 条 drain ⇒ 3 行「zone 扣资源键只住运行期形态」
            // 的形状差（W01_A05a / W03_A08a / W05_A03a）回来 ⇒ 归档≠运行期渲染行数 24 → **27**。
            Assert.Equal(27, divergent);
        }

        [Fact]
        public void Writeback_V4_AllAutoRowsEqualGenerate()
        {
            IReadOnlyList<SkillDefV3> defs = LoadV4();
            int auto = 0;
            var stale = new List<string>();
            for (int i = 0; i < defs.Count; i++)
            {
                SkillDefV3 d = defs[i];
                if (!d.DescAuto) continue;
                auto++;
                if (!string.Equals(d.DisplayDesc, SkillForgeDescription.Generate(d), StringComparison.Ordinal))
                    stale.Add(d.SkillId);
            }
            Assert.Equal(439, auto);           // R9：v4 口径 439（唯一差异 W01_A06a）
            Assert.True(stale.Count == 0,
                "以下 v4 auto 行 display_desc 与 Generate 不一致：" + string.Join(", ", stale));
        }

        [Fact]
        public void Writeback_DescAutoFlagsAreUntouched()
        {
            // 禁翻 desc_auto=false：v4 439 条 auto 不变；W01_A06a 由迁移器确定性翻 false（不读源 desc）。
            IReadOnlyList<SkillDefV3> v4 = LoadV4();
            IReadOnlyList<SkillDefV3> v3 = LoadV3();
            int v4Auto = 0, v3Auto = 0;
            for (int i = 0; i < v4.Count; i++) if (v4[i].DescAuto) v4Auto++;
            for (int i = 0; i < v3.Count; i++) if (v3[i].DescAuto) v3Auto++;
            Assert.Equal(439, v4Auto);
            Assert.Equal(440, v3Auto);

            Assert.True(Find(v3, "W01_A06a").DescAuto, "v3 里 W01_A06a 仍是 auto（回写处理它）");
            Assert.False(Find(v4, "W01_A06a").DescAuto, "v4 里 W01_A06a 被迁移器翻 false（ApplyReactiveCounterFold）");
            // 3 条内置处决行手写：不许被回写碰
            Assert.False(Find(v4, "W05_A02a").DescAuto);
            Assert.False(Find(v4, "W05_A02b").DescAuto);
            Assert.False(Find(v4, "W06_A07a").DescAuto);
        }

        [Fact]
        public void Writeback_ManualRowsKeepV3TextVerbatim()
        {
            // 回写只动 auto 行：所有手写行（W01_A06a 除外——它 v3=auto/迁移器重写）在 v3→v4 之间逐字节相同。
            IReadOnlyList<SkillDefV3> v3 = LoadV3();
            IReadOnlyList<SkillDefV3> v4 = LoadV4();
            var diff = new List<string>();
            for (int i = 0; i < v4.Count; i++)
            {
                SkillDefV3 d4 = v4[i];
                if (d4.DescAuto) continue;
                // 两条「受击反击折算」行（B6-a）：适配器 ApplyReactiveCounterFold 确定性重写 desc（不读源），
                // 与 W01_A06a 同族 ⇒ 不属于回写污染，排除。
                if (string.Equals(d4.SkillId, "W01_A06a", StringComparison.Ordinal)) continue;
                if (string.Equals(d4.SkillId, "W19_A06a", StringComparison.Ordinal)) continue;
                SkillDefV3 d3 = Find(v3, d4.SkillId);
                if (!string.Equals(d3.DisplayDesc, d4.DisplayDesc, StringComparison.Ordinal))
                    diff.Add(d4.SkillId);
            }
            Assert.True(diff.Count == 0, "手写行被回写污染：" + string.Join(", ", diff));
        }

        // ---------------------------------------------------------------- 2. 陷阱抹平实证（旧串必须消失）

        [Fact]
        public void Writeback_ErasesLegacyTraps()
        {
            IReadOnlyList<SkillDefV3> v4 = LoadV4();

            // W18_A02a：旧串「99 次上限≈无限…最长 20 秒」不含「×」⇒ 子集口径永远抹不平（R8 实证）
            string w18 = Find(v4, "W18_A02a").DisplayDesc;
            // [规格同步 · 2026-12-25 组合拳批] W18_A02a parry duration 8→8.386 ⇒ 渲染「最长 8.39 秒」
            Assert.Contains("格挡必弹反：最长 8.39 秒内每次格挡必定弹反", w18);
            Assert.Contains("不限次数；开关可提前结束", w18);
            Assert.DoesNotContain("99", w18);
            Assert.DoesNotContain("最长 20 秒", w18);

            // W04_A07a：D1 补 charges 后渲染「8 秒内下一次」
            string w04 = Find(v4, "W04_A07a").DisplayDesc;
            Assert.Contains("格挡必弹反：8 秒内下一次格挡必定弹反", w04);

            // 赋能行：B 覆盖面补后，auto 行描述必须带 attack_payload 效果（旧串只有「附带效果」）
            string w01 = Find(v4, "W01_A11a").DisplayDesc;
            // [规格同步 · 2026-12-25 组合拳批] W01_A11a empower scale 0.8→1.075 ⇒ 渲染 1.08×
            Assert.Contains("附带效果：造成 1.08× 武器伤害（火焰）", w01);

            // 手写处决行不动：处决句只进 Generate（W05_A02b 是手写，回写不碰）
            Assert.DoesNotContain("（处决）", Find(v4, "W05_A02b").DisplayDesc);
        }
    }
}
