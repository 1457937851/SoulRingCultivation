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
    /// legacy 退役批 · R3b：`damage`/`dot:flat=`（固定点数伤害）**机制已删**。
    ///
    /// <para>删除依据：v4 零行（W08_A01a/b 的 flat 15 已由 R1b 按 A11 甲案**折算进 scale**：2.79→3.09 /
    /// 1.89→2.19）、active CSV 零残留、不计价、meta 表外只读面随机制删。</para>
    ///
    /// <para>本文件由原「机制 6 例」翻面为**退役锁**：
    /// ① 语法层仍**留口**（v3 冻结件仍写 flat=15，不能整条定义编译失败）但计划里没有载体
    ///   （反射证明 PayloadPlan 已无 Flat/HasFlat 字段）；② 规则类与消费点源码零残留；
    /// ③ 数据层折算值不回退（scale 3.09/2.19 锁在 GapClear2DataShapeTests，这里锁「键在 v4 不存在」）。</para>
    /// </summary>
    public sealed class SkillFlatDamageTests
    {
        // ============================================================================================
        // ① 语法层留口但无载体：flat 能编译（v3 冻结件需要），计划里却没有定值伤害入口
        // ============================================================================================

        [Fact]
        public void Flat_CompilesButHasNoCarrierInPlan()
        {
            var positives = new[]
            {
                "damage:scale=1,flat=15",
                "damage:scale=1,flat=0",
                "dot:scale=1,flat=30,duration=4"
            };
            foreach (string raw in positives)
            {
                SkillPrimitivePlan plan;
                string error;
                Assert.True(SkillPrimitivePlan.TryCompile(Row(raw), out plan, out error), raw + " 应被留口放行：" + error);
                Assert.True(plan.Payloads[0].RawParams.Has("flat"), raw + " 的原文应原样承接");
            }

            // 无载体（机制删的硬判据，反射锁）
            Assert.Null(typeof(PayloadPlan).GetField("Flat"));
            Assert.Null(typeof(PayloadPlan).GetField("HasFlat"));
        }

        [Fact]
        public void StaggerFlat_ChannelSurvives()
        {
            // 削韧定值（stagger_flat）是**另一条**通道，仍在册且有载体（两条定值通道禁混同）
            Assert.True(SkillParamRules.IsPayloadKeyConsumedByKind(SkillPayloadKind.Damage, "stagger_flat"));
            Assert.NotNull(typeof(PayloadPlan).GetField("StaggerFlat"));
        }

        // ============================================================================================
        // ② 源码零残留：规则类文件已删、执行端两处加值点已摘
        // ============================================================================================

        [Fact]
        public void SkillFlatDamageRules_AreGoneFromSource()
        {
            Assert.False(File.Exists(Path.Combine(RepoRoot(), "src", "Core", "SkillFlatDamageRules.cs")),
                "SkillFlatDamageRules.cs 应已删除（机制删）");

            string executor = ReadSource("src/SkillPayloadExecutor.cs");
            Assert.Equal(0, CountOf(executor, "SkillFlatDamageRules"));
            Assert.Equal(0, CountOf(executor, "HasFlat"));

            string plan = ReadSource("src/Core/SkillPrimitivePlan.cs");
            Assert.Equal(0, CountOf(plan, "HasFlat"));
            // 削韧定值通道不受影响（同一「定值族」里只删了伤害那条）
            Assert.True(CountOf(plan, "HasStaggerFlat") > 0, "stagger_flat 通道被误删");
        }

        // ============================================================================================
        // ③ 数据层：flat 键在 v4 全库不存在（折算已完成，禁回添）
        // ============================================================================================

        [Fact]
        public void Flat_Key_AbsentFromBuiltinLibrary()
        {
            string v4 = ReadSource("data/skill_baseline_v4.json");
            Assert.Equal(0, CountOf(v4, "\"flat\""));
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        private static ActiveSkillRowV2 Row(string payloadRaw)
        {
            List<SkillPayloadSpec> payloads;
            string error;
            Assert.True(SkillParamSyntax.TryParsePayloadList(payloadRaw, out payloads, out error), error);

            return new ActiveSkillRowV2
            {
                SkillId = "CUST_S2_FLAT",
                WuhunId = "W08",
                Slot = 1,
                NameBase = "S2折算",
                School = "强攻",
                Targeting = SkillTargeting.Self,
                TargetParams = SkillParamMap.Empty,
                Delivery = SkillDelivery.Instant,
                DeliveryParams = SkillParamMap.Empty,
                Payloads = payloads
            };
        }

        private static int CountOf(string text, string needle)
        {
            int count = 0;
            int i = 0;
            while ((i = text.IndexOf(needle, i, StringComparison.Ordinal)) >= 0)
            {
                count++;
                i += needle.Length;
            }
            return count;
        }

        private static string ReadSource(string relativePath)
        {
            string path = Path.Combine(RepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(path), "找不到源码文件：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
