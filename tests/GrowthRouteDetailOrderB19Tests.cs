using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 可视化成长路线 · B19 数据锁（2026-12-23）：
    //   手写数字滞后修复（44 条 display_desc 以 v4 数据为真源回写，不翻 desc_auto）。
    //   ⚠ B20（2026-12-23 尘改口径）起，B19 的「详情版式顺序 / 手写小字标注 / 底栏加高」相关锁已被推翻并删除
    //     （选技详情只放徽章 + 数值明细；新锁见 GrowthRouteDetailB20Tests）。本文件只保留数据面两句锁。
    // ============================================================================================
    public sealed class GrowthRouteDetailOrderB19Tests
    {
        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static SkillBaselineLoadResult LoadShippedV4()
        {
            SkillBaselineLoadResult loaded = SkillBaselineFile.Load(Path.Combine(RepoRoot(), "data", "skill_baseline_v4.json"));
            Assert.Equal(SkillBaselineLoadStatus.Loaded, loaded.Status);
            Assert.True(loaded.Defs != null && loaded.Defs.Count > 1000);
            return loaded;
        }

        private static SkillDefV3 Find(string skillId)
        {
            foreach (SkillDefV3 d in LoadShippedV4().Defs)
            {
                if (d != null && string.Equals(d.SkillId, skillId, StringComparison.Ordinal)) return d;
            }
            return null;
        }

        // ---------------- 2. 手写数字滞后修复（B19 · 44 条 display_desc 回写，不翻 desc_auto） ----------------

        [Fact]
        public void ShippedV4_HandwrittenStaleNumbers_FixedToDataTruth()
        {
            // 尘点名的 8 条（9 行）
            // [规格同步 · 2026-12-25 组合拳批] 下列数字按组合拳新值同步（不是放宽：逐字仍钉死）
            Assert.Contains("5 秒内下一次攻击伤害 +83.867%", Find("W06_A02a").DisplayDesc, StringComparison.Ordinal);
            Assert.DoesNotContain("4.5 秒", Find("W06_A02a").DisplayDesc, StringComparison.Ordinal);
            Assert.DoesNotContain("+55%", Find("W06_A02a").DisplayDesc, StringComparison.Ordinal);
            Assert.Contains("4 秒内受击反弹 20% 伤害", Find("W12_A02a").DisplayDesc, StringComparison.Ordinal);
            Assert.Contains("5 秒内造成伤害的 28.083% 转化为生命（时间型）", Find("W19_A09a").DisplayDesc, StringComparison.Ordinal);
            Assert.Contains("5 秒内造成伤害的 28.083% 转化为生命（持续时间型）", Find("W20_A08b").DisplayDesc, StringComparison.Ordinal);
            string tiebi = Find("W20_A07a").DisplayDesc;
            Assert.Contains("防御 +30 点", tiebi, StringComparison.Ordinal);
            Assert.Contains("生命上限 +20", tiebi, StringComparison.Ordinal);
            Assert.Contains("6 秒内受到的伤害 -25%", tiebi, StringComparison.Ordinal);
            Assert.DoesNotContain("+14", tiebi, StringComparison.Ordinal);
            Assert.DoesNotContain("+19", tiebi, StringComparison.Ordinal);
            Assert.DoesNotContain("5.5 秒", tiebi, StringComparison.Ordinal);
            Assert.DoesNotContain("-20%", tiebi, StringComparison.Ordinal);
            Assert.Contains("5.123 倍钝击伤害", Find("W21_A04a").DisplayDesc, StringComparison.Ordinal);
            Assert.Contains("每秒消耗魂力上限的 0.2%", Find("W05_A02a").DisplayDesc, StringComparison.Ordinal);
            Assert.DoesNotContain("0.5 魂力", Find("W05_A02a").DisplayDesc, StringComparison.Ordinal);
            foreach (string id in new[] { "W03_A03a", "W21_A03a", "W04_A03a", "W21_A01a" })
            {
                Assert.Contains("接下来 20 次合格攻击有效", Find(id).DisplayDesc, StringComparison.Ordinal);
                Assert.DoesNotContain("开关", Find(id).DisplayDesc, StringComparison.Ordinal);
            }
            Assert.Contains("接下来 20 秒内", Find("W20_A05a").DisplayDesc, StringComparison.Ordinal);
            Assert.DoesNotContain("开关", Find("W20_A05a").DisplayDesc, StringComparison.Ordinal);

            // 仍为手写（不翻 desc_auto）—— 44 条全部
            foreach (string id in new[]
                     {
                         "W06_A02a", "W12_A02a", "W19_A09a", "W20_A08b", "W20_A07a", "W21_A04a", "W05_A02a", "W03_A03a", "W21_A03a",
                         "W04_A03a", "W20_A05a", "W21_A01a",
                         "W11_A03b", "W11_A08b", "W12_A02b", "W12_A06b", "W13_A08a", "W16_A01a", "W16_A03a", "W16_A04a", "W16_A05a",
                         "W16_A06a", "W16_A07a", "W16_A08a", "W19_A05a", "W19_A08b", "W19_A09b", "W20_A08a", "W21_A02a", "W21_A06a",
                         "W21_A07a", "W21_A08a",
                         "W19_A10a", "W19_A10b", "W19_A11a", "W19_A11b", "W20_A09a", "W20_A09b", "W20_A10a", "W20_A10b",
                         "W21_A10a", "W21_A10b", "W21_A11a", "W21_A11b",
                     })
            {
                SkillDefV3 d = Find(id);
                Assert.NotNull(d);
                Assert.False(d.DescAuto, id + " 必须保持手写（desc_auto=false）");
            }
        }

        [Fact]
        public void ShippedV4_NoHandwrittenDesc_LeftWithAbsolutePerSecondDrainOrFalseSwitchType()
        {
            SkillBaselineLoadResult loaded = LoadShippedV4();
            var bad = new List<string>();
            foreach (SkillDefV3 d in loaded.Defs)
            {
                if (d == null || d.DescAuto) continue;
                string desc = d.DisplayDesc ?? "";
                if (desc.Contains("每秒耗", StringComparison.Ordinal) || desc.Contains("魂力 2/秒", StringComparison.Ordinal))
                    bad.Add(d.SkillId + ": 绝对量每秒耗魂写法残留");
                if (desc.Contains("武器伤害 50%", StringComparison.Ordinal))
                    bad.Add(d.SkillId + ": 武器伤害 50% 残留（数据实为 0.92 倍）");
                if (desc.Contains("开关", StringComparison.Ordinal) && d.Delivery != SkillDelivery.PersistentZone)
                    bad.Add(d.SkillId + ": 非 persistent_zone 却写「开关」");
            }
            Assert.True(bad.Count == 0, string.Join("；", bad));
        }
    }
}
