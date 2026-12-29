using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 被动平衡重设计批 5（面层收口 · commit①）的**导出面与面板数据面锁**：
    /// ① schema 三节（`max_passive_effects` / `passive_count_factor` / `passive_effects`）与 Core 单源逐字对齐；
    /// ② vocabulary 里有「被动 effects 逐键帽与费率」表（含 attack_pct 别名行，防 AI 把它当免费口）；
    /// ③ 平衡面板「被动费率」**新区**：35 行、不与 DenominatorRows 共用、生效值随 cfg 覆盖与 α 变。
    ///
    /// <para>集合口径：③ 改 <see cref="PassiveEffectRates.RateOverrideResolver"/> / <c>AlphaResolver</c>
    /// 这两个进程级静态注入点 ⇒ 与其它静态账本测试串行。</para>
    /// </summary>
    [Collection("StaticRuntimeState")]
    public sealed class PassiveSchemaSurfaceBatchTests
    {
        // ============================================================================================
        // ① schema 三节
        // ============================================================================================

        [Fact]
        public void Schema_MaxPassiveEffects_IsTheSingleSourceConstant()
        {
            using (var doc = JsonDocument.Parse(ForgeSchemaExporter.BuildForgeSchemaJson()))
            {
                var root = doc.RootElement;
                Assert.Equal(SkillParamRules.MaxPassiveEffects, root.GetProperty("max_passive_effects").GetInt32());
                Assert.Equal(3, root.GetProperty("max_passive_effects").GetInt32());
            }
        }

        [Fact]
        public void Schema_CountFactor_MatchesParseLayerFunction()
        {
            using (var doc = JsonDocument.Parse(ForgeSchemaExporter.BuildForgeSchemaJson()))
            {
                JsonElement f = doc.RootElement.GetProperty("passive_count_factor");
                int keyCount = 0;
                foreach (JsonProperty _ in f.EnumerateObject()) keyCount++;
                Assert.Equal(SkillParamRules.MaxPassiveEffects, keyCount);
                for (int n = 1; n <= SkillParamRules.MaxPassiveEffects; n++)
                {
                    string key = n.ToString(CultureInfo.InvariantCulture);
                    Assert.Equal(PassiveSlotKeys.CountFactor(n), f.GetProperty(key).GetSingle(), 4);
                }
            }
        }

        [Fact]
        public void Schema_PassiveEffects_ThirtyFiveRows_MatchRateTableAndCaps()
        {
            using (var doc = JsonDocument.Parse(ForgeSchemaExporter.BuildForgeSchemaJson()))
            {
                JsonElement arr = doc.RootElement.GetProperty("passive_effects");
                Assert.Equal(PassiveEffectRates.All.Count, arr.GetArrayLength());
                Assert.Equal(35, arr.GetArrayLength());

                int i = 0;
                foreach (JsonElement row in arr.EnumerateArray())
                {
                    PassiveEffectRate core = PassiveEffectRates.All[i];
                    Assert.Equal(core.Wire, row.GetProperty("wire").GetString());
                    // 别名不进费率表（它不是独立费率行）：AI 拿 schema 不该看到第二个 damage_pct 级键
                    Assert.NotEqual("attack_pct", row.GetProperty("wire").GetString());
                    Assert.Equal(PassiveEffectRates.DefaultRate(core.Wire), row.GetProperty("rate").GetSingle(), 4);

                    float baseCap;
                    Assert.True(PassiveSlotKeys.TryGetDeclaredCapBase(core.Wire, out baseCap));
                    Assert.Equal(baseCap, row.GetProperty("base_cap").GetSingle(), 3);
                    Assert.Equal(core.DoseMaxBuiltin, row.GetProperty("dose_max_builtin").GetSingle(), 4);
                    Assert.Equal(core.StrengthEquiv, row.GetProperty("strength_equiv").GetSingle(), 4);
                    Assert.Equal(PassiveEffectRates.PricingWire(core.Pricing), row.GetProperty("pricing").GetString());

                    // 键序固定（生成器确定性输出；漂移即红）
                    var keys = new List<string>();
                    foreach (JsonProperty p in row.EnumerateObject()) keys.Add(p.Name);
                    Assert.Equal(new[] { "wire", "slot", "pricing", "base_cap", "rate", "dose_max_builtin", "strength_equiv", "note" },
                        keys.ToArray());
                    i++;
                }
            }
        }

        // ============================================================================================
        // ② vocabulary 的逐键约束表
        // ============================================================================================

        [Fact]
        public void Vocabulary_HasPassiveCapAndRateTable_WithAliasRow()
        {
            string vocab = SkillSchemaExporter.BuildVocabularyMd();
            Assert.Contains("被动 effects 逐键写侧帽与耗分费率", vocab);
            Assert.Contains("属性行数上限 3 行", vocab);

            // 每行键都在（含费率与帽现从单源取的证据：两处锚点值）
            Assert.Contains("| `damage_pct` |", vocab);
            Assert.Contains("| `armor_flat` |", vocab);
            float cap;
            Assert.True(PassiveSlotKeys.TryGetDeclaredCapBase("damage_pct", out cap));
            Assert.Contains("±" + cap.ToString("0.###", CultureInfo.InvariantCulture), vocab);
            Assert.Contains(PassiveEffectRates.DefaultRate("armor_flat").ToString("0.####", CultureInfo.InvariantCulture), vocab);

            // 别名行必须在：attack_pct 与 damage_pct 同槽，说明它不免费
            Assert.Contains("| `attack_pct` | 攻击加成（伤害同义） |", vocab);
            Assert.Contains("同槽累加", vocab);
        }

        // ============================================================================================
        // ③ 平衡面板「被动费率」新区
        // ============================================================================================

        [Fact]
        public void BalanceRules_PassiveRateRows_AreTheirOwnRegion()
        {
            IReadOnlyList<SkillBalancePassiveRateRow> rows = SkillIntegralBalanceRules.PassiveRateRows();
            Assert.Equal(35, rows.Count);
            for (int i = 0; i < rows.Count; i++)
            {
                Assert.Equal(PassiveEffectRates.All[i].Wire, rows[i].Wire);
                Assert.Equal(PassiveEffectRates.All[i].RatePerUnit, rows[i].CoreRate, 6);
                Assert.False(string.IsNullOrEmpty(rows[i].Label), rows[i].Wire + " 缺中文标签");
                Assert.NotEqual(rows[i].Wire, rows[i].Label);
            }

            // 与分母区**不同源**：分母 54 键 / 被动费率 35 槽，键集不同 ⇒ 复用 DenominatorRows 必红
            var denomWires = new HashSet<string>(StringComparer.Ordinal);
            IReadOnlyList<ForgeStatGroup> groups = SkillIntegralBalanceRules.Groups;
            for (int g = 0; g < groups.Count; g++)
            {
                IReadOnlyList<SkillBalanceDenominatorRow> dRows = SkillIntegralBalanceRules.DenominatorRows(groups[g]);
                for (int i = 0; i < dRows.Count; i++) denomWires.Add(dRows[i].Wire);
            }
            Assert.Equal(SkillIntegralBalanceRules.BoundDenominatorTotal(), denomWires.Count);
            Assert.NotEqual(rows.Count, denomWires.Count);
            // 2026-12-26：attack_pct 转正后已是分母绑定键；无分母不绑的仍是 Selector（damage_convert_type）与 Unpriced（block_stun）
            Assert.DoesNotContain("damage_convert_type", denomWires);
            Assert.DoesNotContain(SkillReactiveRules.BlockStunKey, denomWires);
            Assert.Contains("attack_pct", denomWires);
        }

        [Fact]
        public void BalanceRules_PassiveRateRows_FollowCfgOverridesAndAlpha()
        {
            Func<string, float?> oldRate = PassiveEffectRates.RateOverrideResolver;
            Func<float> oldAlpha = PassiveEffectRates.AlphaResolver;
            PassiveEffectRates.RateOverrideResolver = wire => wire == "damage_pct" ? 4f : (float?)null;
            PassiveEffectRates.AlphaResolver = () => 0.5f;
            try
            {
                IReadOnlyList<SkillBalancePassiveRateRow> rows = SkillIntegralBalanceRules.PassiveRateRows();
                SkillBalancePassiveRateRow damage = rows[0];
                for (int i = 0; i < rows.Count; i++)
                {
                    if (rows[i].Wire == "damage_pct") { damage = rows[i]; break; }
                }
                // 表值 1.0 不动；生效值 = 覆盖 4.0 × α 0.5 = 2.0
                Assert.Equal(1f, damage.CoreRate, 6);
                Assert.Equal(2f, damage.EffectiveRate, 6);
                Assert.Contains("α = 0.5", SkillIntegralBalanceRules.PassiveRateAlphaText());
            }
            finally
            {
                PassiveEffectRates.RateOverrideResolver = oldRate;
                PassiveEffectRates.AlphaResolver = oldAlpha;
            }
        }

        [Fact]
        public void BalanceRules_PassiveRateRegion_DoesNotDelegateToDenominatorRows()
        {
            // 源码锁：新区自己遍历 PassiveEffectRates.All，禁转调 DenominatorRows（那就是「复用分母区」）
            string code = ReadSource("src", "Core", "SkillIntegralBalanceRules.cs");
            int start = code.IndexOf("public static IReadOnlyList<SkillBalancePassiveRateRow> PassiveRateRows()", StringComparison.Ordinal);
            Assert.True(start > 0, "SkillIntegralBalanceRules 缺 PassiveRateRows（批 5 新区）");
            int end = code.IndexOf("public static string PassiveRateAlphaText()", start, StringComparison.Ordinal);
            Assert.True(end > start, "PassiveRateRows 之后缺 PassiveRateAlphaText（锚点漂移请同步本锁）");
            string body = code.Substring(start, end - start);
            Assert.Contains("PassiveEffectRates.All", body);
            Assert.DoesNotContain("DenominatorRows", body);
            Assert.DoesNotContain("ForgeStatVocabulary.All", body);
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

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
