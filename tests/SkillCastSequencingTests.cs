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
    /// M8-10 refine#3（复查 30033）时序源码锁：这两条是**顺序类缺陷**（赋值时机 / 扣费先后），
    /// 纯数值规则测不出来，只能在源码层把「谁先谁后」钉死，防止后续重构悄悄倒置回来。
    /// 断言纯属结构：读 `src/*.cs` 原文做下标比较，不依赖 Unity 运行时。
    /// </summary>
    public sealed class SkillCastSequencingTests
    {
        // ============================================================================================
        // P0-1：首扣必须在「扣费那一刻」传给 Execute，通道 InitFromPlan 才读得到真值
        // ============================================================================================

        [Fact]
        public void P0_1_FirstDeduction_PassedIntoExecuteAtChargeMoment()
        {
            string skillSystem = ReadSource("src", "SkillSystem.cs");
            string channelBranch = ExtractMethodBody(skillSystem, "public static bool CastSkill");

            // 通道分支里：扣魂力 → 紧接着把同一个 holdCost 作为 castSpiritSpent 入参传给 Execute
            int deduct = channelBranch.IndexOf("soul.Spirit -= holdCost;", StringComparison.Ordinal);
            int execute = channelBranch.IndexOf("out channelCtx, null, holdCost);", StringComparison.Ordinal);
            Assert.True(deduct >= 0, "通道分支找不到魂力首扣语句（soul.Spirit -= holdCost）");
            Assert.True(execute >= 0, "通道分支的 Execute 调用没有把 holdCost 作为首扣入参传进去");
            Assert.True(deduct < execute, "首扣必须在 Execute 之前发生（否则通道建起来时读到 0）");

            // 后置赋值必须已被删除（旧写法：Execute 返回后再写 ctx.CastSpiritSpent）
            Assert.DoesNotContain("channelCtx.CastSpiritSpent =", skillSystem);
        }

        [Fact]
        public void P0_1_ContextTakesDeductionAtConstruction()
        {
            string runner = ReadSource("src", "SkillPrimitiveRunner.cs");

            // ctx 对象初始化器里就要把首扣写进去（构造即真值），而不是事后补
            Assert.Contains("CastSpiritSpent = castSpiritSpent > 0f ? castSpiritSpent : 0f", runner);

            // Execute 签名承接首扣（默认 0 = 非引导 / 无扣费路径零影响）
            Assert.Contains("float castSpiritSpent = 0f", runner);
        }

        [Fact]
        public void P0_1_ChannelReadsDeductionBeforeBegin()
        {
            string channel = ReadSource("src", "DdPrimitiveChannel.cs");

            // 通道 InitFromPlan 里：先把 ctx.CastSpiritSpent 记进退费基数，再 Begin
            int track = channel.IndexOf("TrackSpent(ctx.CastSpiritSpent);", StringComparison.Ordinal);
            int addSpent = channel.IndexOf("_sm.AddSpentSpirit(ctx.CastSpiritSpent);", StringComparison.Ordinal);
            int begin = channel.IndexOf("_sm.Begin(", StringComparison.Ordinal);
            Assert.True(track >= 0, "通道没有把首扣记进基类退费基数（TrackSpent）");
            Assert.True(addSpent >= 0, "通道没有把首扣记进状态机账本（AddSpentSpirit）");
            Assert.True(begin >= 0, "找不到 _sm.Begin 调用");
            Assert.True(begin < track, "首扣记录应在 Begin 之后同一段内完成（此时 ctx 已是真值）");

            // 单一来源：退费裁决读的是状态机/基类累计值，不另建一套
            Assert.Contains("ResolveInterrupt(matrix, src, spentSpirit)", ReadSource("src", "SkillProjectiles.cs"));
        }

        // ============================================================================================
        // P0-2：物品/体力/生命先扣，成功后才扣魂力（物品扣失败 ⇒ 魂力零扣）
        // ============================================================================================

        [Fact]
        public void P0_2_ItemPaidBeforeSpirit_BothBranches()
        {
            string src = ReadSource("src", "SkillSystem.cs");
            string castSkill = ExtractMethodBody(src, "public static bool CastSkill");

            // 通道分支
            int channelPay = castSkill.IndexOf("if (!PaySecondaryCosts(player, costs))", StringComparison.Ordinal);
            int channelDeduct = castSkill.IndexOf("soul.Spirit -= holdCost;", StringComparison.Ordinal);
            Assert.True(channelPay >= 0 && channelDeduct >= 0);
            Assert.True(channelPay < channelDeduct, "通道分支必须先扣物品/体力/生命，成功后才扣魂力（否则物品失败会白扣魂力）");

            // 普通分支（castCost）
            int normalPay = castSkill.IndexOf("if (!PaySecondaryCosts(player, costs))", channelPay + 1, StringComparison.Ordinal);
            int normalDeduct = castSkill.IndexOf("soul.Spirit -= castCost;", StringComparison.Ordinal);
            Assert.True(normalPay >= 0, "普通分支找不到 PaySecondaryCosts 真判");
            Assert.True(normalDeduct >= 0);
            Assert.True(normalPay < normalDeduct, "普通分支必须先扣物品/体力/生命，成功后才扣魂力");

            // 失败必须是人话拒绝（NoItem），不是静默
            Assert.Contains("SkillCastFailure.NoItem", src);
        }

        [Fact]
        public void P0_2_PaySecondaryCosts_ChargesItemFirst()
        {
            string src = ReadSource("src", "SkillSystem.cs");
            string body = ExtractMethodBody(src, "private static bool PaySecondaryCosts");

            int item = body.IndexOf("SoulState.ConsumePrefab", StringComparison.Ordinal);
            int stamina = body.IndexOf("UseStamina", StringComparison.Ordinal);
            int hp = body.IndexOf("SetHealth", StringComparison.Ordinal);
            Assert.True(item >= 0 && stamina >= 0 && hp >= 0);
            Assert.True(item < stamina, "物品要最先扣：扣不到时体力还没被扣（零半扣）");
            Assert.True(item < hp, "物品要最先扣：扣不到时生命还没被扣（零半扣）");
        }

        // ============================================================================================
        // 纯规则回归：预检用「打折后的魂力」而不是原值（避免魂力削减被动被误拒）
        // ============================================================================================

        [Fact]
        public void PreCheck_UsesDiscountedSpiritCost()
        {
            // 账单本体仍是原值口径；预检时由调用方传入 SpendSpirit 折算后的魂力（源码锁见下）
            SkillCostBundle raw = SkillCostRules.Resolve(null, 15f);
            Assert.Equal(15f, raw.Spirit, 3);
            Assert.Equal(SkillCostKind.None, SkillCostRules.Missing(raw, 15f, 0f, 1f, 0));

            string src = ReadSource("src", "SkillSystem.cs");
            Assert.Contains("SkillCostRules.Resolve(v2Plan.Extras, SpendSpirit(soul, v2Plan.SpiritCost))", src);
        }

        // ============================================================================================
        // refine#4（merger 30558）：docs 章节编号唯一性锁 —— 防止再次出现两单各写「## 7.」撞车
        // ============================================================================================

        [Fact]
        public void Docs_ChapterNumbersAreUniqueAndSequential()
        {
            string docs = ReadSource("docs", "参数契约.md");
            var numbers = new List<int>();
            using (var reader = new StringReader(docs))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    if (!line.StartsWith("## ", StringComparison.Ordinal)) continue;
                    int dot = line.IndexOf('.', 3);
                    if (dot < 0) continue;
                    int n;
                    if (!int.TryParse(line.Substring(3, dot - 3), out n)) continue;
                    numbers.Add(n);
                }
            }
            Assert.True(numbers.Count > 0, "docs/参数契约.md 没有识别到任何章标题");
            for (int i = 0; i < numbers.Count; i++)
            {
                Assert.Equal(i + 1, numbers[i]);   // 1..N 连续且唯一（重复编号 = 合并冲突没解干净）
            }

            // 本单章节：引导矩阵 + 消耗冷却经济 = §8（main 的 §7 状态反应表保留），子节 8.1~8.5 齐全
            Assert.Contains("## 8. 引导矩阵 + 消耗冷却经济", docs);
            Assert.Contains("## 7. 状态反应表", docs);
            for (int n = 1; n <= 5; n++)
            {
                Assert.Contains("### 8." + n + " ", docs);
            }
            // 自引必须指到新编号（旧 §7.x 自引已清）
            Assert.DoesNotContain("见 §7.", docs);
        }

        // ---------------- 帮助器 ----------------

        private static string ReadSource(params string[] parts)
        {
            string path = Path.Combine(RepoRoot(), Path.Combine(parts));
            Assert.True(File.Exists(path), "找不到源文件：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        private static string ExtractMethodBody(string source, string signature)
        {
            // 单源实现见 tests/SourceLockKit.cs（花括号配对跳过字符串/注释/char 字面量）
            return SourceLockKit.ExtractMethodBody(source, signature);
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
