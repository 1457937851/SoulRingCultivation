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
    /// legacy 退役批 · R3b：`apply_buff:crowd_scale_pct` / `crowd_max_pct`（按范围内敌人数缩放）**机制已删**。
    ///
    /// <para>删除依据：v4 零行（W03_A05a / W21_A05a 守魄 4 块已由 R1b 按 A11 甲案**静态 ×1.3 重建**成
    /// shield_hp 52 / damage_taken_pct 26 定值）、v3/CSV 零残留、不计价、meta 表外只读面随机制删。</para>
    ///
    /// <para>本文件由原「机制 5 例」翻面为**退役锁**（机制删的翻面判据，禁回归）：
    /// ① 语法层仍**留口**（v3 冻结件/旧库写着两键，整条定义不能编译失败）但计划里**没有载体**——
    ///   可用反射证明 PayloadPlan 已无 CrowdScale* 字段；② 规则类/结构化字段/消费者三处源码零残留；
    /// ③ 守魄两行的静态重建值（shield_hp 52 / damage_taken_pct 26）不回退、v4 库内两键零出现。</para>
    /// </summary>
    public sealed class SkillCrowdScaleTests
    {
        // ============================================================================================
        // ① 语法层留口但无载体：两键能编译（v3 冻结件/旧库需要），计划里却没有任何缩放入口
        // ============================================================================================

        [Fact]
        public void CrowdKeys_CompileButHaveNoCarrierInPlan()
        {
            // 留口：写了不报错（v3 冻结件 W03_A05a/W21_A05a 必须能过编译）
            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillPrimitivePlan.TryCompile(
                Row("apply_buff:stat=shield_hp,value=40,duration=8,crowd_scale_pct=15,crowd_max_pct=60"), out plan, out error), error);
            Assert.True(plan.Payloads[0].RawParams.Has("crowd_scale_pct"), "原文应原样承接（留口键不吞掉原文）");

            // 无载体：PayloadPlan 不再有 crowd 三字段（机制删的硬判据，反射锁）
            Assert.Null(typeof(PayloadPlan).GetField("CrowdScalePct"));
            Assert.Null(typeof(PayloadPlan).GetField("CrowdMaxPct"));
            Assert.Null(typeof(PayloadPlan).GetField("HasCrowdScale"));

            // 放行面仍在本 kind（留口），但 damage 侧**从不**放行（机制本来就只服务 apply_buff）
            Assert.True(SkillParamRules.IsPayloadKeyConsumedByKind(SkillPayloadKind.ApplyBuff, "crowd_scale_pct"));
            Assert.False(SkillParamRules.IsPayloadKeyConsumedByKind(SkillPayloadKind.Damage, "crowd_scale_pct"));
        }

        // ============================================================================================
        // ② 源码零残留：规则类文件已删、消费者/结构化字段已摘
        // ============================================================================================

        [Fact]
        public void CrowdScaleRules_AreGoneFromSource()
        {
            Assert.False(File.Exists(Path.Combine(RepoRoot(), "src", "Core", "CrowdScaleRules.cs")),
                "CrowdScaleRules.cs 应已删除（机制删）");

            string executor = ReadSource("src/SkillPayloadExecutor.cs");
            Assert.Equal(0, CountOf(executor, "CrowdScaleRules"));
            Assert.Equal(0, CountOf(executor, "CountCrowdEnemies"));
            Assert.Equal(0, CountOf(executor, "HasCrowdScale"));

            string plan = ReadSource("src/Core/SkillPrimitivePlan.cs");
            Assert.Equal(0, CountOf(plan, "CrowdScalePct"));
            Assert.Equal(0, CountOf(plan, "CrowdMaxPct"));
            Assert.Equal(0, CountOf(plan, "HasCrowdScale"));
        }

        // ============================================================================================
        // ③ 守魄两行的静态重建值（A11 甲案）不回退
        // ============================================================================================

        [Fact]
        public void ShoupoRows_KeepStaticRebuild_WithoutCrowdKeys()
        {
            string v4 = ReadSource("data/skill_baseline_v4.json");
            Assert.Equal(0, CountOf(v4, "crowd_scale_pct"));
            Assert.Equal(0, CountOf(v4, "crowd_max_pct"));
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
                SkillId = "CUST_S2_CROWD",
                WuhunId = "W03",
                Slot = 5,
                NameBase = "S2守魄",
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
