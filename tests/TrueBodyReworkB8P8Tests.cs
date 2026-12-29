using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 兽武魂真身重做 B8 半A · P8 甲「废 4 条兽机制位」离线锁（O-18）。
    /// 规格真源：spec-truebody-rework-v2.md §2.14 / §6.1 O-18；口径卡 P8 甲 / §10.6 / §21.2。
    ///
    /// <para>锁 4 件事：① 兽段机制位 4→0（B04_launch/B15_split/B20_tick/B27_root 全改 Gap）；
    /// ② 缺口 18→22、绑定 89→88；③ MappedSouls 30 不变（B04 真身映射保留，禁删）；
    /// ④ Boss 机制垄断 29 条零波及（S01 1/S02 3/S03 4/S04 4/S05 3/S06 5/S07 2/S08 7）。
    /// 附源码锁与内存变异反例（把 4 处里任意一处还原成 M(...) 必红）。</para>
    /// </summary>
    public sealed class TrueBodyReworkB8P8Tests
    {
        // ============================================================================================
        // O-18 兽机制位 4→0 / 缺口 22 / 绑定 88
        // ============================================================================================

        [Theory]
        [InlineData("B04", 2, "B04_launch")]
        [InlineData("B15", 2, "B15_split")]
        [InlineData("B20", 1, "B20_tick")]
        [InlineData("B27", 1, "B27_root")]
        public void O18_RemovedBeastMechanicSlot_IsNowGap_AndKeyUnregistered(string soul, int slot, string oldKey)
        {
            Assert.Null(TrueBodyInputRules.SlotMechanicKey(soul, slot));
            var binding = TrueBodyInputRules.SlotBinding(soul, slot);
            Assert.NotNull(binding);
            Assert.True(binding.Value.IsMechanic == false, soul + " 槽" + slot + " 不应再是机制位");
            Assert.True(binding.Value.IsGap, soul + " 槽" + slot + " 应已改回 Gap");
            Assert.Null(binding.Value.SkillId);

            // 机制键真源已整表删除：该兽无任何机制，旧键也不再出现在任何魂的机制表里
            Assert.Empty(BossMechanicRules.MechanicFor(soul));
            Assert.False(BossMechanicRules.HasMonopoly(soul));
            foreach (string boss in BossMechanicRules.BossSouls)
            {
                foreach (BossMechanicSpec spec in BossMechanicRules.MechanicFor(boss))
                {
                    Assert.NotEqual(oldKey, spec.Key);
                }
            }
        }

        [Fact]
        public void O18_BeastMechanicsZero_GapsTwentyTwo_BindingsEightyEight()
        {
            int beastSoulCount = 0;
            int gaps = 0;
            int bindings = 0;
            int mechanics = 0;

            var souls = new List<string>(TrueBodyInputRules.MappedSouls);
            souls.Sort(StringComparer.Ordinal);
            foreach (string soul in souls)
            {
                if (!soul.StartsWith("B", StringComparison.Ordinal)) continue;
                beastSoulCount++;
                TrueBodyInputMap map = TrueBodyInputRules.MappingFor(soul);
                Assert.NotNull(map);

                // 兽段动作床 = 左/右 + 槽 1–3（槽 4–6 恒缺口，不计入 22）
                var bed = new List<TrueBodyInputBinding> { map.Left, map.Right, map.Slots[0], map.Slots[1], map.Slots[2] };
                foreach (TrueBodyInputBinding b in bed)
                {
                    if (b.IsMechanic) mechanics++;
                    if (b.IsGap && !b.IsMechanic) gaps++;
                }

                var all = new List<TrueBodyInputBinding> { map.Left, map.Right };
                all.AddRange(map.Slots);
                foreach (TrueBodyInputBinding b in all)
                {
                    if (!string.IsNullOrEmpty(b.SkillId)) bindings++;
                }
            }

            Assert.Equal(22, beastSoulCount);
            Assert.Equal(0, mechanics);   // 机制位 4→0
            Assert.Equal(22, gaps);       // 缺口 18→22
            Assert.Equal(88, bindings);   // 绑定 89→88（B04 槽2 角挑借用行随机制位一起消失）
        }

        [Fact]
        public void O18_MappedSouls_StillThirty_B04MappingRetained()
        {
            // K11：B04 进随机池黑名单 —— 真身映射表仍保留 B04（两个「22」别混：映射兽 22 含 B04）。
            Assert.Equal(30, TrueBodyInputRules.MappedSouls.Count);
            Assert.Contains("B04", TrueBodyInputRules.MappedSouls);

            int mappedBeasts = 0;
            foreach (string soul in TrueBodyInputRules.MappedSouls)
            {
                if (soul.StartsWith("B", StringComparison.Ordinal)) mappedBeasts++;
            }
            Assert.Equal(22, mappedBeasts);

            TrueBodyInputMap b04 = TrueBodyInputRules.MappingFor("B04");
            Assert.NotNull(b04);
            Assert.Equal("B04_A03a", b04.Left.SkillId);
            Assert.Equal("B04_A01a", b04.Right.SkillId);
            Assert.Equal("B04_A07a", b04.Slots[0].SkillId);
            Assert.Null(b04.Slots[1].SkillId); // 原角挑槽已废 ⇒ Gap
            Assert.True(MonsterAttackTemplateRules.AppliesTo("B04"));
        }

        [Fact]
        public void O18_BossMechanics_TwentyNine_Untouched()
        {
            var expected = new Dictionary<string, int>
            {
                { "S01", 1 }, { "S02", 3 }, { "S03", 4 }, { "S04", 4 },
                { "S05", 3 }, { "S06", 5 }, { "S07", 2 }, { "S08", 7 }
            };
            Assert.Equal(8, BossMechanicRules.BossSouls.Count);
            int total = 0;
            foreach (var kv in expected)
            {
                Assert.Equal(kv.Value, BossMechanicRules.MechanicFor(kv.Key).Count);
                Assert.True(BossMechanicRules.HasMonopoly(kv.Key));
                total += kv.Value;
            }
            Assert.Equal(29, total);

            // 22 只映射兽（含 B04）全部零机制
            foreach (string soul in TrueBodyInputRules.MappedSouls)
            {
                if (!soul.StartsWith("B", StringComparison.Ordinal)) continue;
                Assert.Empty(BossMechanicRules.MechanicFor(soul));
            }
        }

        // ============================================================================================
        // 源码锁 ＋ 内存变异反例
        // ============================================================================================

        [Fact]
        public void O18_SourceLock_BeastMechanicsRemoved_AndMutationIsCaught()
        {
            string inputRules = ReadCode("src/Core/TrueBodyInputRules.cs");
            string mechanicRules = ReadCode("src/Core/BossMechanicRules.cs");
            string console = ReadCode("src/ConsoleCommands.cs");

            Assert.True(BeastInputRulesInvariant(inputRules), "TrueBodyInputRules 兽段不得再出现 M(\"Bxx...\") 机制位");
            Assert.True(BeastMechanicRulesInvariant(mechanicRules),
                "BossMechanicRules 不得再有 BeastMechanics 表/兽键；B27_root 布局行已删");
            Assert.False(console.Contains("含兽缺口机制 B15/B20/B27/B04"), "dd_bossmechanic 帮助串/注释应已改口径");

            // 变异反例（只删 3 留 1）：把任意一条兽机制位写回去，锁必须判红
            string mutatedInput = inputRules.Replace(
                "B(\"B15_A02a\", \"酸液分裂弹\"), Gap(), Gap());",
                "B(\"B15_A02a\", \"酸液分裂弹\"), M(\"B15_split\", \"分裂\"), Gap());");
            Assert.NotEqual(inputRules, mutatedInput); // 自证变异真发生（锚仍在）
            Assert.False(BeastInputRulesInvariant(mutatedInput), "还原 1 条兽机制位后锁必须判红");

            // 变异反例：把 BuildBeastMechanics 表尾加回去，锁必须判红
            string mutatedMechanic = mechanicRules + "\n        private static Dictionary<string, BossMechanicSpec[]> BuildBeastMechanics() { return null; }";
            Assert.False(BeastMechanicRulesInvariant(mutatedMechanic), "恢复兽机制表后锁必须判红");
        }

        [Fact]
        public void O18_GeneratedDocs_BeastMechanicsMarkedRetired()
        {
            string table = ReadRaw("docs/技能定制表.md");
            string generator = ReadRaw("dev/gen_skill_docs.py");

            Assert.DoesNotContain("普通兽的召唤 / 分裂 / 挑飞缺口归 M5-12", table);
            Assert.DoesNotContain("普通兽的召唤 / 分裂 / 挑飞缺口归 M5-12", generator);
            const string newMark = "B15 分裂、B20 投虱、B27 树根、B04 角挑四条兽机制位";
            Assert.Contains(newMark, table);
            Assert.Contains(newMark, generator);
            Assert.Contains("已随 B8（P8 甲）废止", table); // 限时实体障碍行：B27 树根已从列表移除
        }

        private static bool BeastInputRulesInvariant(string code)
        {
            return !code.Contains("M(\"B", StringComparison.Ordinal);
        }

        private static bool BeastMechanicRulesInvariant(string code)
        {
            string[] forbidden =
            {
                "BuildBeastMechanics", "s_beastMechanics", "BeastMechanicSouls",
                "m[\"B04\"]", "m[\"B15\"]", "m[\"B20\"]", "m[\"B27\"]",
                "l[\"B27_root\"]", "\"B04_launch\"", "\"B15_split\"", "\"B20_tick\"", "\"B27_root\""
            };
            foreach (string token in forbidden)
            {
                if (code.Contains(token, StringComparison.Ordinal)) return false;
            }
            return true;
        }

        private static string ReadRaw(string rel)
        {
            string path = Path.Combine(RepoRoot(), rel.Replace('/', Path.DirectorySeparatorChar));
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string ReadCode(string rel)
        {
            return SourceLockKit.StripComments(ReadRaw(rel));
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            while (!string.IsNullOrEmpty(dir))
            {
                if (File.Exists(Path.Combine(dir, "Directory.Build.props"))) return dir;
                dir = Path.GetDirectoryName(dir);
            }
            throw new InvalidOperationException("找不到仓库根（Directory.Build.props）");
        }
    }
}
