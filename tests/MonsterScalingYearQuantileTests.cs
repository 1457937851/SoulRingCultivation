using System;
using System.IO;
using System.Runtime.CompilerServices;
using Xunit;

namespace DouluoDalu.Tests
{
    // 施工单 1 · 分位单源（NormalizeSkew / YearQuantile）离线锁：
    //   - YearQuantile 与现役 RollWeighted 完全同式同舍入（审察 B4：不加 NaN 兜底，恒等锁显式排除 NaN/Inf）；
    //   - 18 个真值（9 生态 × P90/P99）与 biome-year-table.tsv 逐格一致；
    //   - skew 敏感性（3→1：草原 P90 294→361；2.2→319）；
    //   - 边界（min==max / max<=min / p=0 / p=1 / p 越界钳 / 区间硬钳）；
    //   - RollWeighted 逐点不变；
    //   - MathF.Pow 白名单锁只限定本批文件（审察 B4），禁写全仓白名单断言。
    public sealed class MonsterScalingYearQuantileTests
    {
        private static readonly string[] NineBiomes =
        {
            "Meadows", "BlackForest", "Swamp", "Mountain", "Plains", "Mistlands", "Ashlands", "DeepNorth", "Ocean"
        };

        [Fact]
        public void YearQuantile_TruthTable_P90AndP99_AllNineBiomes_MatchReviewRecomputedValues()
        {
            // 期望值来源：审察报告 §2.7(b)（python 逐位模拟 float32 复算 + 20 万次蒙特卡洛交叉验证）
            // 与 biome-year-table.tsv 的 common_upper_p90_skew3 / common_upper_p99_skew3 列逐格一致。
            int[] p90 = { 294, 983, 3241, 9832, 17832, 63740, 240380, 409350, 17832 };
            int[] p99 = { 388, 1176, 3917, 11762, 19762, 78218, 293466, 445545, 19762 };
            float skew = MonsterScalingRules.DefaultYearSkew;
            Assert.Equal(3.0f, skew);
            Assert.Equal(0.90f, BiomeYearHudRules.CommonUpperPercentile);
            for (int i = 0; i < NineBiomes.Length; i++)
            {
                string key = NineBiomes[i];
                int min, max, emin, emax;
                Assert.True(MonsterScalingRules.TryGetDefaultBiomeRange(key, out min, out max, out emin, out emax), key);
                Assert.Equal(p90[i], MonsterScalingRules.YearQuantile(min, max, skew, 0.90f));
                Assert.Equal(p90[i], BiomeYearHudRules.CommonUpper(min, max, skew));
                Assert.Equal(p99[i], MonsterScalingRules.YearQuantile(min, max, skew, 0.99f));
            }
        }

        [Fact]
        public void YearQuantile_EqualsRollWeighted_BitForBit_OnFiniteSkews()
        {
            // 数学恒等：RollWeighted 的第 4 参是均匀随机数 u，YearQuantile 的第 4 参是累计概率 p；
            // 令 u = p，两者必须逐位相等（同一 p^skew 曲线反解，非另写近似）。
            // 审察 B4：NaN / Infinity 输入显式排除——现役 RollWeighted 对 NaN 本来就没有兜底
            // （NaN 比较为 false ⇒ skew 保持 NaN），属既有未定义边界，本单不改不锁。
            float[] skews = { -2.0f, 0f, 0.005f, 0.01f, 0.5f, 1.0f, 2.2f, 3.0f, 5.0f };
            float[] ps = { 0f, 0.01f, 0.1f, 0.25f, 0.5f, 0.75f, 0.9f, 0.95f, 0.99f, 1f };
            foreach (string key in NineBiomes)
            {
                int min, max, emin, emax;
                Assert.True(MonsterScalingRules.TryGetDefaultBiomeRange(key, out min, out max, out emin, out emax), key);
                foreach (float skew in skews)
                {
                    foreach (float p in ps)
                    {
                        int q = MonsterScalingRules.YearQuantile(min, max, skew, p);
                        int r = MonsterScalingRules.RollWeighted(min, max, skew, p);
                        Assert.Equal(r, q);
                        Assert.InRange(q, min, max);
                    }
                }
            }
        }

        [Fact]
        public void YearQuantile_SkewSensitivity_SingleSource()
        {
            // 审察端内判据：草原 skew 3→1，P90 从 294 变 361。
            Assert.Equal(294, MonsterScalingRules.YearQuantile(10, 400, 3.0f, 0.90f));
            Assert.Equal(361, MonsterScalingRules.YearQuantile(10, 400, 1.0f, 0.90f));
            // skew ≤ 0.01 归一为 1（与 RollWeighted 同口径）：0.005 / 0 / 负值 均得 361。
            Assert.Equal(361, MonsterScalingRules.YearQuantile(10, 400, 0.005f, 0.90f));
            Assert.Equal(361, MonsterScalingRules.YearQuantile(10, 400, 0f, 0.90f));
            Assert.Equal(361, MonsterScalingRules.YearQuantile(10, 400, -2f, 0.90f));
            // skew 2.2 得 319，与 3.0 的 294 不同（HUD 数字随「年份随机偏向」键实时变）。
            Assert.Equal(319, MonsterScalingRules.YearQuantile(10, 400, 2.2f, 0.90f));
            Assert.NotEqual(
                MonsterScalingRules.YearQuantile(10, 400, 3.0f, 0.90f),
                MonsterScalingRules.YearQuantile(10, 400, 2.2f, 0.90f));

            // NormalizeSkew 自身口径：<=0.01 → 1；>0.01 原样；NaN 保持 NaN（既有未定义边界，不兜底）。
            Assert.Equal(1f, MonsterScalingRules.NormalizeSkew(0.01f));
            Assert.Equal(1f, MonsterScalingRules.NormalizeSkew(0f));
            Assert.Equal(1f, MonsterScalingRules.NormalizeSkew(-3f));
            Assert.Equal(0.010001f, MonsterScalingRules.NormalizeSkew(0.010001f));
            Assert.Equal(3.0f, MonsterScalingRules.NormalizeSkew(3.0f));
            Assert.Equal(float.PositiveInfinity, MonsterScalingRules.NormalizeSkew(float.PositiveInfinity));
            Assert.True(float.IsNaN(MonsterScalingRules.NormalizeSkew(float.NaN)), "NaN 保持 NaN 属既有边界（不兜底）");
        }

        [Fact]
        public void YearQuantile_Boundaries_DegenerateRangeAndPercentileClamp()
        {
            // min==max 与 max<=min：与 RollWeighted 同口径回落 min。
            Assert.Equal(50, MonsterScalingRules.YearQuantile(50, 50, 3f, 0.5f));
            Assert.Equal(400, MonsterScalingRules.YearQuantile(400, 10, 3f, 0.5f));
            // p=0 → min；p=1 → max。
            Assert.Equal(10, MonsterScalingRules.YearQuantile(10, 400, 3f, 0f));
            Assert.Equal(400, MonsterScalingRules.YearQuantile(10, 400, 3f, 1f));
            // p 越界被钳到 [0,1]。
            Assert.Equal(10, MonsterScalingRules.YearQuantile(10, 400, 3f, -1f));
            Assert.Equal(400, MonsterScalingRules.YearQuantile(10, 400, 3f, 2f));
            // 区间硬钳：结果恒在 [min,max]（含贴近上限的 p）。
            Assert.InRange(MonsterScalingRules.YearQuantile(10, 400, 3f, 0.999999f), 10, 400);
            Assert.Equal(450000, MonsterScalingRules.YearQuantile(300000, 450000, 3f, 1f));
            Assert.Equal(300000, MonsterScalingRules.YearQuantile(300000, 450000, 3f, 0f));
        }

        [Fact]
        public void RollWeighted_PointwiseUnchanged_AfterNormalizeSkewExtraction()
        {
            // 现有测试点（MonsterScalingRulesTests.RollWeighted_BiasesTowardLowerYearsWhenSkewExceedsOne）
            // ＋ 独立 float32 复算的钉值表（与审察 quantile.py 同法）。
            Assert.Equal(95, MonsterScalingRules.RollWeighted(10, 400, 2.2f, 0.5f));
            Assert.Equal(10, MonsterScalingRules.RollWeighted(10, 400, 3f, 0.1f));
            Assert.Equal(16, MonsterScalingRules.RollWeighted(10, 400, 3f, 0.25f));
            Assert.Equal(59, MonsterScalingRules.RollWeighted(10, 400, 3f, 0.5f));
            Assert.Equal(175, MonsterScalingRules.RollWeighted(10, 400, 3f, 0.75f));
            Assert.Equal(500, MonsterScalingRules.RollWeighted(400, 1200, 3f, 0.5f));
            Assert.Equal(318750, MonsterScalingRules.RollWeighted(300000, 450000, 3f, 0.5f));
            Assert.Equal(14400, MonsterScalingRules.RollWeighted(12000, 20000, 1f, 0.3f));
            // skew ≤ 0.01 归一为 1（0.01 / 0 / 负数 同值）。
            Assert.Equal(205, MonsterScalingRules.RollWeighted(10, 400, 0.01f, 0.5f));
            Assert.Equal(205, MonsterScalingRules.RollWeighted(10, 400, 0f, 0.5f));
            Assert.Equal(205, MonsterScalingRules.RollWeighted(10, 400, -2f, 0.5f));
            Assert.Equal(283, MonsterScalingRules.RollWeighted(10, 400, -1f, 0.7f));
        }

        [Fact]
        public void SourceLock_MathFPow_ScopedToBatchFiles_NotWholeRepo()
        {
            // 审察 B4：禁写「全仓只许某文件出现 MathF.Pow」——现役 SoulProgression.cs 等已有幂调用，会红。
            // 本锁只限定到本批新增/修改文件：
            //   ① BiomeYearHudRules.cs 不得出现任何幂调用（分位公式只走 MonsterScalingRules.YearQuantile）；
            //   ② MonsterScalingRules.cs 的 MathF.Pow( 恰 2 处（RollWeighted + YearQuantile，无第二份曲线）。
            string rules = SourceLockKit.StripComments(ReadSource("src", "Core", "BiomeYearHudRules.cs"));
            Assert.DoesNotContain("MathF.Pow", rules);
            Assert.DoesNotContain("Math.Pow", rules);

            string scaling = SourceLockKit.StripComments(ReadSource("src", "Core", "MonsterScalingRules.cs"));
            Assert.Equal(2, CountOf(scaling, "MathF.Pow("));
            Assert.DoesNotContain("Math.Pow(", scaling);

            string roll = SourceLockKit.ExtractMethodBody(scaling, "public static int RollWeighted(");
            string quantile = SourceLockKit.ExtractMethodBody(scaling, "public static int YearQuantile(");
            string norm = SourceLockKit.ExtractMethodBody(scaling, "public static float NormalizeSkew(");
            Assert.Equal(1, CountOf(roll, "MathF.Pow("));
            Assert.Equal(1, CountOf(quantile, "MathF.Pow("));
            Assert.DoesNotContain("MathF.Pow", norm);
            // 两方法共用 NormalizeSkew 单源归一。
            Assert.Contains("NormalizeSkew(skew)", roll);
            Assert.Contains("NormalizeSkew(skew)", quantile);
        }

        private static int CountOf(string text, string token)
        {
            int count = 0;
            int idx = 0;
            while ((idx = text.IndexOf(token, idx, StringComparison.Ordinal)) >= 0)
            {
                count++;
                idx += token.Length;
            }
            return count;
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            return File.ReadAllText(path);
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
