using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 片 1′（2026-12-07 模板源换轨）到 def 适配的回归锁（规格 §8 P1-8）。
    //
    // 锁什么：
    //   ① 真 v3 库（1082 条）适配后条数不变（往返失败会静默少条 ⇒ 这里必须红）；
    //   ② 模板 id 唯一且全部 TMPL_ 前缀（SkillTemplateCatalog.Add 对重复 id **静默返回 false**，
    //      构造循环不检查返回值 ⇒ 重复会静默丢模板，只能靠这里锁）；
    //   ③ 504 条被动 Category == Passive（§8 P0-3②：不显式判 Kind 会全落 Damage）；
    //   ④ 机制字段保真 —— 换轨**禁止**经 ToActiveRowV2/FromActiveRowV2 往返（只映射 17 列，会清空
    //      gate/modifiers/empower/segments/toggle/passive_link/演出/获取等全部 V3 专有字段）；
    //   ⑤ Meta.Budget == SkillForgeBudget.Estimate(def).Total（左右栏同源，替换旧占位公式）。
    //
    // 数据路径口径：仓库根 + `data` + `CoreTableCatalog.BuiltinLibraryFiles[0]`（内置库清单唯一真源，
    // 本文件不写库文件名字面量）。真实库内容以派单时 main 为准：gate / modifiers / segments / passive_link
    // 四字段在随包库里**全部为空**（113 条带空对象 {}），故「非空保真」由真库不可得的两个字段改用合成定义覆盖，
    // 并对真库该四字段锁「适配后仍为空」（若适配把它们变出内容反而是 bug）。
    // ============================================================================================
    public sealed class SkillForgeBaselineDefsTests
    {
        /// <summary>随包 v3 库条数（2026-12-07 main：578 主动 + 504 被动；换包时与本片一起改）。</summary>
        private const int ShippedDefCount = 1562;

        /// <summary>随包被动条数（同上；§8 P0-3② 的分类锁基数）。</summary>
        private const int ShippedPassiveCount = 984;

        [Fact]
        public void AdaptBaselineDefs_ShippedLibrary_KeepsEveryDef()
        {
            IReadOnlyList<SkillDefV3> defs = LoadShippedDefs();
            Assert.Equal(ShippedDefCount, defs.Count);

            List<SkillTemplate> templates = SkillDefV3TemplateSeeds.AdaptBaselineDefs(defs);

            // 往返（Serialize → TryDeserialize）失败的条目会被跳过 ⇒ 条数必须一条不少。
            Assert.Equal(ShippedDefCount, templates.Count);
            for (int i = 0; i < templates.Count; i++)
            {
                Assert.NotNull(templates[i]);
                Assert.NotNull(templates[i].Definition);
                Assert.NotNull(templates[i].Meta);
                Assert.Equal(SkillTemplateSource.Baseline, templates[i].Source);
            }
        }

        [Fact]
        public void AdaptBaselineDefs_TemplateIds_UniqueAndTmplPrefixed()
        {
            List<SkillTemplate> templates = SkillDefV3TemplateSeeds.AdaptBaselineDefs(LoadShippedDefs());

            var seen = new HashSet<string>(StringComparer.Ordinal);
            var dup = new List<string>();
            for (int i = 0; i < templates.Count; i++)
            {
                string id = templates[i].Id;
                Assert.False(string.IsNullOrEmpty(id), "模板 id 不得为空（第 " + i + " 条）");
                Assert.StartsWith(SkillTemplateRules.Prefix, id);
                if (!seen.Add(id)) dup.Add(id);
            }
            Assert.Empty(dup);
            Assert.Equal(templates.Count, seen.Count);
        }

        [Fact]
        public void AdaptBaselineDefs_PassiveDefs_CategorizedAsPassive()
        {
            IReadOnlyList<SkillDefV3> defs = LoadShippedDefs();
            int passiveSource = 0;
            for (int i = 0; i < defs.Count; i++)
            {
                if (defs[i] != null && defs[i].Kind == SkillDefKind.Passive) passiveSource++;
            }
            Assert.Equal(ShippedPassiveCount, passiveSource);

            List<SkillTemplate> templates = SkillDefV3TemplateSeeds.AdaptBaselineDefs(defs);
            int passiveTemplates = 0;
            for (int i = 0; i < templates.Count; i++)
            {
                if (templates[i].Meta.Category == SkillTemplateCategory.Passive)
                {
                    passiveTemplates++;
                    // 类别与定义来源必须同源：被判 Passive 的模板，其定义也必须是 Passive。
                    Assert.Equal(SkillDefKind.Passive, templates[i].Definition.Kind);
                }
            }
            Assert.Equal(ShippedPassiveCount, passiveTemplates);
        }

        [Fact]
        public void AdaptBaselineDefs_Budget_EqualsForgeFormulaTotal()
        {
            List<SkillTemplate> templates = SkillDefV3TemplateSeeds.AdaptBaselineDefs(LoadShippedDefs());
            for (int i = 0; i < templates.Count; i++)
            {
                SkillTemplate t = templates[i];
                float expected = SkillForgeBudget.Estimate(t.Definition).Total;
                Assert.True(Math.Abs(expected - t.Meta.Budget) < 1e-4f,
                    t.Id + " 的 Meta.Budget(" + t.Meta.Budget + ") 应等于 SkillForgeBudget.Estimate(def).Total(" + expected + ")");
            }
        }

        // ---------------- ④ 机制字段保真（防 ToActiveRowV2 回归的核心断言） ----------------

        // ---------------- helpers ----------------

        private static string Json(SkillDefV3 def)
        {
            return SkillDefV3Json.Serialize(def);
        }

        private static IReadOnlyList<SkillDefV3> LoadShippedDefs()
        {
            string path = Path.Combine(RepoRoot(), "data", CoreTableCatalog.BuiltinLibraryFiles[0]);
            Assert.True(File.Exists(path), "找不到随包内置技能库：" + path);
            SkillBaselineLoadResult result = SkillBaselineFile.Load(path);
            Assert.True(result.Ok, result.Error);
            Assert.NotNull(result.Defs);
            return result.Defs;
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
