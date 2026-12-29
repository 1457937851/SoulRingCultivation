using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 积分片 a 翻面：G45 开关技在积分制的折入口径。
    ///
    /// 口径对照（G28 → 积分）：
    ///   ① 开启期 drain 从「成本折减」翻成**产分**（秒速扣资源 = 你付代价 ⇒ 系统给分）：
    ///      rate ÷ (该资源每点产分分母) × max(1, max_duration)；
    ///   ② off_payloads 仍按**最坏**折入，但折的是耗分（R4：取最坏 = 耗分取最坏）；
    ///   ③ off_cd_ratio 仍不预估（运行时条件收益），两档判分恒等；
    ///   ④ 无 toggle / enabled=false ⇒ 逐位零影响（内置 505 行 CSV 全无 toggle）。
    /// </summary>
    public sealed class SkillToggleBudgetTests
    {
        private static SkillDefV3 Def()
        {
            return new SkillDefV3 { Kind = SkillDefKind.Active, SkillId = "CUST_TB", DmgScale = 1f };
        }

        // ============================================================================================
        // 一、drain 产分项（四档 + 地板 + 脏值）
        // ============================================================================================

        [Fact]
        public void DrainCredit_AbsentToggle_IsZero()
        {
            Assert.Equal(0f, SkillForgeBudget.Estimate(Def()).Credits);
        }

        [Fact]
        public void DrainCredit_DisabledToggle_IsZero_EvenWithDrain()
        {
            var def = Def();
            def.Toggle = new SkillDefToggleV3 { Enabled = false, DrainPerSec = 5f, MaxDuration = 10f };
            Assert.Equal(0f, SkillForgeBudget.Estimate(def).Credits);
        }

        [Fact]
        public void DrainCredit_ZeroDrain_IsZero()
        {
            var def = Def();
            def.Toggle = new SkillDefToggleV3 { Enabled = true, DrainPerSec = 0f, MaxDuration = 10f };
            Assert.Equal(0f, SkillForgeBudget.Estimate(def).Credits);
        }

        [Theory]
        [InlineData(10f, 10f, 20f)]  // 10 点/秒 ÷ 5 × 10 秒
        [InlineData(10f, 1f, 2f)]    // 恰好到地板
        [InlineData(10f, 0.5f, 2f)]  // 不足 1s ⇒ 地板 1s（无限持续同款低估口径，lint 黄披露）
        [InlineData(10f, 0f, 2f)]    // 0 = 不限 ⇒ 地板 1s
        [InlineData(2.5f, 4f, 2f)]   // 2.5 ÷ 5 × 4
        public void DrainCredit_FloorAndWeight(float drain, float maxDuration, float expected)
        {
            var def = Def();
            def.Toggle = new SkillDefToggleV3 { Enabled = true, DrainPerSec = drain, MaxDuration = maxDuration };
            Assert.Equal(expected, SkillForgeBudget.Estimate(def).Credits, 3);
        }

        [Fact]
        public void DrainCredit_HpDrainUsesHpDenominator()
        {
            // 扣血每 2 点/秒 +1（Q3），比扣魂贵一档：同速率下产分更多。
            var spirit = Def();
            spirit.Toggle = new SkillDefToggleV3 { Enabled = true, DrainPerSec = 10f, MaxDuration = 10f };
            var hp = Def();
            hp.Toggle = new SkillDefToggleV3
            {
                Enabled = true,
                DrainPerSec = 10f,
                MaxDuration = 10f,
                DrainResource = SkillResourceKind.Hp,
            };
            Assert.Equal(20f, SkillForgeBudget.Estimate(spirit).Credits, 3);
            Assert.Equal(50f, SkillForgeBudget.Estimate(hp).Credits, 3);
            Assert.True(SkillForgeBudget.Estimate(hp).Credits > SkillForgeBudget.Estimate(spirit).Credits);
        }

        [Fact]
        public void DrainCredit_DirtyDrain_CountsAsZero()
        {
            var def = Def();
            def.Toggle = new SkillDefToggleV3 { Enabled = true, DrainPerSec = float.NaN, MaxDuration = 10f };
            Assert.Equal(0f, SkillForgeBudget.Estimate(def).Credits);
            def.Toggle.DrainPerSec = -5f;
            Assert.Equal(0f, SkillForgeBudget.Estimate(def).Credits);
            def.Toggle.DrainPerSec = 10f;
            Assert.Equal(20f, SkillForgeBudget.Estimate(def).Credits, 3); // 脏值不残留影响
        }

        // ============================================================================================
        // 二、off_payloads 按最坏折入耗分 + off_cd_ratio 不预估
        // ============================================================================================

        [Fact]
        public void OffPayloads_WorstCaseCostFolded()
        {
            var def = Def();
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });
            def.Payloads[0].Params["scale"] = "1";
            float mainOnly = SkillForgeBudget.Estimate(def).EffectCost;
            Assert.Equal(0f, mainOnly, 3); // scale 1.0 = 免费档

            def.Toggle = new SkillDefToggleV3 { Enabled = true };
            def.Toggle.OffPayloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });
            def.Toggle.OffPayloads[0].Params["scale"] = "2"; // 4 分
            Assert.Equal(4f, SkillForgeBudget.Estimate(def).EffectCost, 3);
        }

        [Fact]
        public void OffPayloads_WeakerThanMain_DoesNotLowerCost()
        {
            var def = Def();
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });
            def.Payloads[0].Params["scale"] = "3";   // 8 分
            def.Toggle = new SkillDefToggleV3 { Enabled = true };
            def.Toggle.OffPayloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });
            def.Toggle.OffPayloads[0].Params["scale"] = "1"; // 0 分
            Assert.Equal(8f, SkillForgeBudget.Estimate(def).EffectCost, 3);
        }

        [Fact]
        public void OffPayloads_NotFoldedWhenToggleDisabled()
        {
            var def = Def();
            def.Toggle = new SkillDefToggleV3 { Enabled = false };
            def.Toggle.OffPayloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });
            def.Toggle.OffPayloads[0].Params["scale"] = "9";
            Assert.Equal(0f, SkillForgeBudget.Estimate(def).EffectCost, 3);
        }

        [Fact]
        public void OffCdRatio_DoesNotChangeTheScore()
        {
            var def = Def();
            def.Toggle = new SkillDefToggleV3 { Enabled = true, OffCdRatio = 1f, DrainPerSec = 10f, MaxDuration = 1f };
            float full = SkillForgeBudget.Estimate(def).Total;
            def.Toggle.OffCdRatio = 0f;
            float none = SkillForgeBudget.Estimate(def).Total;
            // 退 CD 比是运行时条件收益，积分引擎不预估
            Assert.Equal(full, none, 3);
        }

        [Fact]
        public void OffPayloads_DoesNotRecurse()
        {
            // off 折算走 CostComponentWithPayloads ⇒ 递归终点必须跳过 off 折入（否则与自身互调无界/翻倍）
            var def = Def();
            def.Toggle = new SkillDefToggleV3 { Enabled = true };
            def.Toggle.OffPayloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });
            def.Toggle.OffPayloads[0].Params["scale"] = "2";
            Assert.Equal(4f, SkillForgeBudget.Estimate(def).EffectCost, 3);
            Assert.Equal(4f, SkillForgeBudget.Estimate(def).EffectCost, 3); // 多次求值确定性
        }

        // ============================================================================================
        // 二·b、off_payloads 半径折入（目标几何费率，取最坏不相加）
        // ============================================================================================

        [Fact]
        public void OffPayloads_RadiusOnly_GeometryCostFolded()
        {
            // 块内 radius=20 ⇒ (20−10)/5 = 2 分（免费档 10 米）
            var def = Def();
            Assert.Equal(0f, SkillForgeBudget.Estimate(def).Area, 3);
            def.Toggle = new SkillDefToggleV3 { Enabled = true };
            def.Toggle.OffPayloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });
            def.Toggle.OffPayloads[0].Params["radius"] = "20";
            Assert.Equal(2f, SkillForgeBudget.Estimate(def).Area, 3);
        }

        [Fact]
        public void OffPayloads_AreaTakesWorstNotSum()
        {
            var def = Def();
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });
            def.Payloads[0].Params["radius"] = "20";   // 2 分
            Assert.Equal(2f, SkillForgeBudget.Estimate(def).Area, 3);

            def.Toggle = new SkillDefToggleV3 { Enabled = true };
            def.Toggle.OffPayloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });
            def.Toggle.OffPayloads[0].Params["radius"] = "15"; // 1 分 ⇒ 取最坏仍 2
            Assert.Equal(2f, SkillForgeBudget.Estimate(def).Area, 3);

            def.Toggle.OffPayloads[0].Params["radius"] = "30"; // 4 分 ⇒ 升到 4（不是 2+4=6）
            Assert.Equal(4f, SkillForgeBudget.Estimate(def).Area, 3);
        }

        [Fact]
        public void OffPayloads_AreaNotFoldedWhenDisabled()
        {
            var def = Def();
            def.Toggle = new SkillDefToggleV3 { Enabled = false };
            def.Toggle.OffPayloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });
            def.Toggle.OffPayloads[0].Params["radius"] = "30";
            Assert.Equal(0f, SkillForgeBudget.Estimate(def).Area, 3);
        }

        // ============================================================================================
        // 三、内置 505 行：toggle 缺省零影响（可重跑的位级对账，不依赖黄金哈希常量）
        // ============================================================================================

        [Fact]
        public void Baseline505_DisabledToggleIsBitwiseIdentity()
        {
            var rows = LoadActiveRows();
            Assert.Equal(505, rows.Count);
            foreach (var row in rows)
            {
                SkillDefV3 def = SkillDefV3Migrator.FromActiveRowV2(row);
                Assert.Null(def.Toggle);
                SkillDefBudgetEstimate migrated = SkillForgeBudget.Estimate(def);

                def.Toggle = new SkillDefToggleV3
                {
                    Enabled = false,
                    DrainPerSec = 9f,
                    MaxDuration = 30f,
                    OffCdRatio = 0.9f,
                };
                SkillDefBudgetEstimate disabled = SkillForgeBudget.Estimate(def);
                AssertBits(migrated.Cost, disabled.Cost, row.SkillId);
                AssertBits(migrated.Damage, disabled.Damage, row.SkillId);
                AssertBits(migrated.Area, disabled.Area, row.SkillId);
                AssertBits(migrated.Total, disabled.Total, row.SkillId);
                AssertBits(migrated.Credits, disabled.Credits, row.SkillId);
            }
        }

        [Fact]
        public void Baseline505_DigestIsStableAcrossTwoRuns()
        {
            // 只锁**确定性**（同输入两跑同摘要）；跨片漂移由各分量单测覆盖，
            // 不再冻黄金哈希常量（积分片费率/占位仍在演进，冻常数等于每片重冻一次，噪声大于收益）。
            Assert.Equal(DigestOf505(), DigestOf505());
        }

        [Fact]
        public void Baseline505_ToggleNeutralDigestEqualsDefaultDigest()
        {
            var rows = LoadActiveRows();
            var sb = new StringBuilder(1 << 16);
            foreach (var row in rows)
            {
                SkillDefV3 def = SkillDefV3Migrator.FromActiveRowV2(row);
                def.Toggle = new SkillDefToggleV3 { Enabled = false, DrainPerSec = 4f, MaxDuration = 8f, OffCdRatio = 1f };
                sb.Append(row.SkillId ?? "").Append('=')
                  .Append(SkillForgeBudget.Estimate(def).Total.ToString("R", CultureInfo.InvariantCulture)).Append('\n');
            }
            Assert.Equal(DigestOf505(), Sha256(sb.ToString()));
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        private static string DigestOf505()
        {
            var rows = LoadActiveRows();
            var sb = new StringBuilder(1 << 16);
            foreach (var row in rows)
            {
                SkillDefV3 def = SkillDefV3Migrator.FromActiveRowV2(row);
                sb.Append(row.SkillId ?? "").Append('=')
                  .Append(SkillForgeBudget.Estimate(def).Total.ToString("R", CultureInfo.InvariantCulture)).Append('\n');
            }
            return Sha256(sb.ToString());
        }

        private static string Sha256(string text)
        {
            using (var sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(text));
                var sb = new StringBuilder(hash.Length * 2);
                for (int i = 0; i < hash.Length; i++) sb.Append(hash[i].ToString("x2", CultureInfo.InvariantCulture));
                return sb.ToString();
            }
        }

        private static void AssertBits(float expected, float actual, string id)
        {
            Assert.Equal(BitConverter.SingleToInt32Bits(expected), BitConverter.SingleToInt32Bits(actual));
        }

        private static List<ActiveSkillRowV2> LoadActiveRows()
        {
            var errors = new List<string>();
            var rows = SkillCsvV2Parser.ParseActiveCsv(
                new UTF8Encoding(false).GetString(File.ReadAllBytes(
                    Path.Combine(RepoRoot(), "data", "active_skill_defs.csv"))),
                "active_skill_defs.csv", errors);
            Assert.Empty(errors);
            return rows;
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
