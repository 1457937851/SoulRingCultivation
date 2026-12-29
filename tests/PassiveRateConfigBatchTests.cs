using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 被动平衡重设计批 3b（面层与治理开关）的**锁**：① 加成项/设计年份三行只在主动渲染
    /// （when common.type = active，UI 第二层）；② cfg「治理-被动费率」段**只覆盖费率值、不长第二套表**；
    /// ③ 生效费率 = （cfg 覆盖 ?? 表值）× α，Text/Cost/Estimate 三面同数。
    ///
    /// <para>集合口径：本类读写 <see cref="PassiveEffectRates.RateOverrideResolver"/> /
    /// <see cref="PassiveEffectRates.AlphaResolver"/> 进程级静态注入点 ⇒ 必须与其它静态账本测试串行。</para>
    /// </summary>
    [Collection("StaticRuntimeState")]
    public sealed class PassiveRateConfigBatchTests
    {
        // ============================================================================================
        // ① when common.type = active（审察漏洞 3 的 UI 第二层）
        // ============================================================================================

        [Fact]
        public void When_CommonBoostAndDesignYearRows_AreActiveOnly()
        {
            string[] fields = { "boost_kind", "boost_points", "over_absorb_year" };
            for (int i = 0; i < fields.Length; i++)
            {
                ForgeFieldMeta meta = Row(fields[i]);
                Assert.Equal("common.type = active", meta.VisibleWhen);
            }

            // 语义：主动可见、被动不可见（求值器是面板与文档共用的同一实现）
            for (int i = 0; i < fields.Length; i++)
            {
                ForgeFieldMeta meta = Row(fields[i]);
                Assert.True(Visible(meta, "active"), fields[i] + " 在主动必须可见");
                Assert.False(Visible(meta, "passive"), fields[i] + " 在被动必须隐藏（被动不接受加成项/设计年份）");
            }

            // 派生行 boost_total 是 Hidden（不渲染），不加 when —— 加了也只是噪音；这里锁住它没被误加。
            ForgeFieldMeta total = Row("boost_total");
            Assert.Equal(ForgeControlKind.Hidden, total.Control);
        }

        [Fact]
        public void When_ExpressionIsTheExistingLiteral_NoNewDistinctExpression()
        {
            // L5 锁（ForgeFieldMetaTableTests：29 distinct）已经钉住总数；这里再钉「用的是现成字面量」，
            // 防止有人写 "common.type=active"（少空格）或 "type = active" 另立一份等价表达式。
            ForgeVisibleContext ctx = ForgeVisibleContext.FromMetaDefaults();
            ctx.Set(ForgeFieldMetaTable.LayerCommon, "type", "passive");
            bool visible;
            string error;
            Assert.True(ForgeVisibleWhenEvaluator.TryEvaluate(ForgeFieldMetaTable.LayerCommon,
                Row("boost_kind").VisibleWhen, ctx, out visible, out error), error);
            Assert.False(visible);
        }

        // ============================================================================================
        // ② cfg 覆盖：只覆盖值，不覆盖表（单源铁律）
        // ============================================================================================

        [Fact]
        public void NoResolver_EffectiveRateIsExactlyTheTableValue()
        {
            WithResolvers(null, null, () =>
            {
                for (int i = 0; i < PassiveEffectRates.All.Count; i++)
                {
                    PassiveEffectRate row = PassiveEffectRates.All[i];
                    Assert.Equal(row.RatePerUnit, PassiveEffectRates.DefaultRate(row.Wire), 6);
                    Assert.Equal(row.RatePerUnit, PassiveEffectRates.Rate(row.Wire), 6);
                    Assert.Equal(PassiveEffectRates.DefaultAlpha, PassiveEffectRates.Alpha, 6);
                }
            });
        }

        [Fact]
        public void CfgOverride_ReachesRateTextAndCost_AndAliasInherits()
        {
            WithResolvers(wire => wire == "damage_pct" ? 2f : (float?)null, null, () =>
            {
                // ① 费率与文案：damage_pct 2.0 分/单位
                Assert.Equal(2f, PassiveEffectRates.Rate("damage_pct"), 6);
                Assert.Contains("−2 分", PassiveEffectRates.Text("damage_pct"));
                Assert.DoesNotContain("−1 分", PassiveEffectRates.Text("damage_pct"));

                // ② **别名继承**：attack_pct 没有自己的 cfg 键，跟着 damage_pct 走（禁两个键管一个槽）
                Assert.Equal(2f, PassiveEffectRates.Rate("attack_pct"), 6);
                Assert.Equal(PassiveEffectRates.Text("damage_pct"), PassiveEffectRates.Text("attack_pct"));

                // ③ 计价跟随（Estimate 走 PassiveEffectRates.Cost）：10% × 2.0 = 20 分
                SkillDefV3 def = PassiveDef("damage_pct", "10");
                Assert.Equal(20f, PassiveEffectRates.Cost(def), 4);
                Assert.Equal(20f, SkillForgeBudget.Estimate(def).Cost, 4);

                // ④ 未覆盖的行一律仍是表值（覆盖是逐键的，不是全局开关）
                Assert.Equal(PassiveEffectRates.DefaultRate("armor_flat"), PassiveEffectRates.Rate("armor_flat"), 6);
            });
        }

        [Fact]
        public void CfgOverride_DirtyValuesFallBackToTable_NeverFree()
        {
            float[] dirty = { 0f, -1f, float.NaN, float.PositiveInfinity, float.NegativeInfinity };
            for (int i = 0; i < dirty.Length; i++)
            {
                float bad = dirty[i];
                WithResolvers(wire => wire == "damage_pct" ? bad : (float?)null, null, () =>
                {
                    // 费率为 0 等于白送强度 ⇒ 脏值必须回落表值 1.0，而不是当成免费
                    Assert.Equal(1f, PassiveEffectRates.Rate("damage_pct"), 6);
                    Assert.Equal(10f, PassiveEffectRates.Cost(PassiveDef("damage_pct", "10")), 4);
                });
            }
        }

        [Fact]
        public void Alpha_ScalesRateTextAndCost_AndDirtyAlphaFallsBackToOne()
        {
            WithResolvers(null, () => 1.5f, () =>
            {
                Assert.Equal(1.5f, PassiveEffectRates.Rate("damage_pct"), 6);
                Assert.Contains("−1.5 分", PassiveEffectRates.Text("damage_pct"));
                Assert.Equal(15f, PassiveEffectRates.Cost(PassiveDef("damage_pct", "10")), 4);
            });

            // 覆盖 × α 是同向乘法（覆盖 2.0、α 0.5 ⇒ 回到 1.0）
            WithResolvers(wire => wire == "damage_pct" ? 2f : (float?)null, () => 0.5f, () =>
            {
                Assert.Equal(1f, PassiveEffectRates.Rate("damage_pct"), 6);
            });

            float[] dirty = { 0f, -2f, float.NaN, float.PositiveInfinity };
            for (int i = 0; i < dirty.Length; i++)
            {
                float bad = dirty[i];
                WithResolvers(null, () => bad, () =>
                {
                    Assert.Equal(PassiveEffectRates.DefaultAlpha, PassiveEffectRates.Alpha, 6);
                    Assert.Equal(10f, PassiveEffectRates.Cost(PassiveDef("damage_pct", "10")), 4);
                });
            }
        }

        [Fact]
        public void CfgBinding_IteratesTheSingleSourceTable_AndCarriesNoSecondTable()
        {
            string body = BindPassiveRatesBody();

            // 键集来自费率单源表，缺省来自行值 ⇒ 不可能与表漂移
            Assert.Contains("PassiveEffectRates.All", body);
            Assert.Contains("row.RatePerUnit", body);
            Assert.Contains("治理-被动费率", body);
            Assert.Contains("PassiveEffectRates.DefaultAlpha", body);

            // 禁第二套表：本方法内不许出现费率数字字面量（1.5f / 0.5f …）—— 出现即「另一份表」
            Assert.False(Regex.IsMatch(body, @"\b\d+(\.\d+)?f\b"),
                "BindPassiveRates 里出现费率数字字面量 ⇒ cfg 层另立了第二套费率表（单源铁律）：\n" + body);

            // 也不许自带一份键→值字典（键集必须来自 PassiveEffectRates.All）
            Assert.DoesNotContain("new System.Collections.Generic.Dictionary", body);
            Assert.DoesNotContain("new Dictionary", body);
        }

        [Fact]
        public void CfgKeySpace_IsCanonicalWiresOnly_NoAliasKey()
        {
            var wires = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < PassiveEffectRates.All.Count; i++) wires.Add(PassiveEffectRates.All[i].Wire);

            Assert.Equal(35, wires.Count);
            Assert.DoesNotContain("attack_pct", wires);
            Assert.Contains("damage_pct", wires);
            // 每个 wire 都能反查回自己的槽（键空间 = 表行 = 槽）
            for (int i = 0; i < PassiveEffectRates.All.Count; i++)
            {
                PassiveSlot slot;
                Assert.True(PassiveSlotKeys.TryResolve(PassiveEffectRates.All[i].Wire, out slot));
                Assert.Equal(PassiveEffectRates.All[i].Wire, PassiveSlotKeys.WireName(slot));
            }
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        private static ForgeFieldMeta Row(string field)
        {
            IReadOnlyList<ForgeFieldMeta> all = ForgeFieldMetaTable.All;
            for (int i = 0; i < all.Count; i++)
            {
                if (all[i].Layer == ForgeFieldMetaTable.LayerCommon && all[i].Field == field) return all[i];
            }
            Assert.Fail("common 层缺字段：" + field);
            return null;
        }

        private static bool Visible(ForgeFieldMeta meta, string commonType)
        {
            ForgeVisibleContext ctx = ForgeVisibleContext.FromMetaDefaults();
            ctx.Set(ForgeFieldMetaTable.LayerCommon, "type", commonType);
            bool visible;
            string error;
            Assert.True(ForgeVisibleWhenEvaluator.TryEvaluate(meta.Layer, meta.VisibleWhen, ctx, out visible, out error), error);
            return visible;
        }

        /// <summary>临时挂/拆两个静态注入点（用完必还原；本类挂 StaticRuntimeState 集合串行）。</summary>
        private static void WithResolvers(Func<string, float?> rate, Func<float> alpha, Action action)
        {
            Func<string, float?> oldRate = PassiveEffectRates.RateOverrideResolver;
            Func<float> oldAlpha = PassiveEffectRates.AlphaResolver;
            PassiveEffectRates.RateOverrideResolver = rate;
            PassiveEffectRates.AlphaResolver = alpha;
            try
            {
                action();
            }
            finally
            {
                PassiveEffectRates.RateOverrideResolver = oldRate;
                PassiveEffectRates.AlphaResolver = oldAlpha;
            }
        }

        private static SkillDefV3 PassiveDef(string key, string value)
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Passive,
                SkillId = "dd_custom_ratecfg",
                WuhunId = "W01",
                Name = "费率样本",
                Enabled = true,
                DefVersion = PassiveDefParamRules.ContainerDefVersion,
                PassiveMode = PassiveMode.Permanent,
                PassiveTrigger = PassiveTrigger.None,
                PassiveChance = 1f
            };
            def.PassiveEffects[key] = value;
            return def;
        }

        private static string BindPassiveRatesBody()
        {
            string code = ReadSource("src", "SkillGovernanceConfig.cs");
            int start = code.IndexOf("public static void BindPassiveRates(", StringComparison.Ordinal);
            Assert.True(start > 0, "SkillGovernanceConfig 缺 BindPassiveRates（批 3b cfg 段）");
            int end = code.IndexOf("/// <summary>α 键名", start, StringComparison.Ordinal);
            Assert.True(end > start, "BindPassiveRates 之后缺「α 键名」声明（锚点漂移请同步本锁）");
            return code.Substring(start, end - start);
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
