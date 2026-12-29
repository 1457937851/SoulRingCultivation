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
    /// 04d 片：SkillDefV3 模板库（数据模型 + 三来源 + 另存为 + 降型编译 + 目录索引筛选）xUnit 契约。
    /// 覆盖：模板 JSON 往返、元数据齐全、三来源（基线 505 / 原型种子≥12 / 另存为防撞）、
    /// ≥12 种子降型 TryCompile 全过、目录索引筛选。
    /// </summary>
    public sealed class SkillDefV3TemplatesTests
    {
        private const string ActiveFile = "active_skill_defs.csv";

        // ============================================================================================
        // 模板 JSON 往返
        // ============================================================================================

        [Fact]
        public void Template_Json_Roundtrip_PreservesCanonicalForm()
        {
            var template = BuildArchetypes()[0];
            string json = SkillDefV3TemplateJson.Serialize(template);

            SkillTemplate back;
            string error;
            Assert.True(SkillDefV3TemplateJson.TryDeserialize(json, out back, out error), error);

            Assert.Equal(json, SkillDefV3TemplateJson.Serialize(back));
        }

        [Fact]
        public void Template_Json_Roundtrip_PreservesValues()
        {
            var template = BuildArchetypes()[0];
            string json = SkillDefV3TemplateJson.Serialize(template);

            SkillTemplate back;
            string error;
            Assert.True(SkillDefV3TemplateJson.TryDeserialize(json, out back, out error), error);

            Assert.Equal(template.Id, back.Id);
            Assert.Equal(template.Source, back.Source);
            Assert.Equal(template.Meta.Category, back.Meta.Category);
            Assert.Equal(template.Meta.School, back.Meta.School);
            Assert.Equal(template.Meta.Preview, back.Meta.Preview);
            Assert.Equal(template.Meta.Budget, back.Meta.Budget);
            Assert.Equal(template.Meta.Tags, back.Meta.Tags);
            Assert.Equal(template.Interaction.AimFeedback, back.Interaction.AimFeedback);
            Assert.Equal(template.Interaction.DistanceMode, back.Interaction.DistanceMode);
            Assert.Equal(template.Interaction.CastMode, back.Interaction.CastMode);
            Assert.Equal(template.Interaction.FailFeedback, back.Interaction.FailFeedback);
            // 内嵌定义无损
            Assert.Equal(SkillDefV3Json.Serialize(template.Definition), SkillDefV3Json.Serialize(back.Definition));
        }

        [Fact]
        public void Template_Json_Rejects_Truncated()
        {
            string json = SkillDefV3TemplateJson.Serialize(BuildArchetypes()[0]);
            string truncated = json.Substring(0, json.Length - 2);

            SkillTemplate back;
            string error;
            Assert.False(SkillDefV3TemplateJson.TryDeserialize(truncated, out back, out error));
            Assert.NotNull(error);
        }

        [Fact]
        public void Template_Json_Parses_SpacesBetweenKeyAndValue()
        {
            // 旧手写 Reader 的 Expect 不 SkipWs，导致 `"id" : "x"` 带空格冒号解析失败；收口到 MiniJson 后必须通过。
            SkillTemplate back;
            string error;
            Assert.True(SkillDefV3TemplateJson.TryDeserialize("{\"id\" : \"TMPL_x\"}", out back, out error), error);
            Assert.Equal("TMPL_x", back.Id);
        }

        [Fact]
        public void Template_Json_Rejects_NullDefinition()
        {
            var template = BuildArchetypes()[0];
            template.Definition = null;
            Assert.Throws<ArgumentException>(() => SkillDefV3TemplateJson.Serialize(template));
        }

        [Fact]
        public void Template_Json_Rejects_NullMeta()
        {
            var template = BuildArchetypes()[0];
            template.Meta = null;
            Assert.Throws<ArgumentException>(() => SkillDefV3TemplateJson.Serialize(template));
        }

        // ============================================================================================
        // 元数据齐全（模板 = 定义 + 元数据 + 交互细节默认包）
        // ============================================================================================

        [Fact]
        public void Archetype_Templates_HaveCompleteMetadata()
        {
            var list = BuildArchetypes();
            Assert.True(list.Count >= 12, "原型模式种子模板应 ≥12，实际 " + list.Count);

            foreach (var t in list)
            {
                Assert.True(SkillTemplateRules.IsValidTemplateId(t.Id), t.Id);
                Assert.NotNull(t.Definition);
                Assert.Equal(SkillDefKind.Active, t.Definition.Kind);
                Assert.False(string.IsNullOrEmpty(t.Definition.School), t.Id + " 缺流派");
                Assert.False(string.IsNullOrEmpty(t.Meta.School), t.Id + " 元数据缺流派");
                Assert.True(Enum.IsDefined(typeof(SkillTemplateCategory), t.Meta.Category), t.Id + " 类别非法");
                Assert.True(t.Meta.Tags.Count > 0, t.Id + " 缺标签");
                Assert.False(string.IsNullOrEmpty(t.Meta.Preview), t.Id + " 缺预览描述");
                Assert.True(t.Meta.Budget >= 0f, t.Id + " 预算分负值");
                Assert.True(Enum.IsDefined(typeof(SkillTemplateAimFeedback), t.Interaction.AimFeedback));
                Assert.True(Enum.IsDefined(typeof(SkillTemplateDistanceMode), t.Interaction.DistanceMode));
                Assert.True(Enum.IsDefined(typeof(SkillTemplateCastMode), t.Interaction.CastMode));
                Assert.True(Enum.IsDefined(typeof(SkillTemplateFailFeedback), t.Interaction.FailFeedback));
                Assert.True(SkillTemplateRules.HasConsistentSchool(t), t.Id + " Meta.School 与 Definition.School 漂移");
            }
        }

        [Fact]
        public void Baseline_Templates_HaveConsistentSchool()
        {
            var templates = SkillDefV3TemplateSeeds.AdaptBaselineActive(LoadActiveRows());
            Assert.Equal(505, templates.Count);
            foreach (var t in templates)
            {
                Assert.True(SkillTemplateRules.HasConsistentSchool(t), t.Id + " Meta.School 与 Definition.School 漂移");
            }
        }

        // ============================================================================================
        // 三来源
        // ============================================================================================

        [Fact]
        public void Baseline_Adaptation_Produces505_UniqueTemplates()
        {
            var rows = LoadActiveRows();
            Assert.Equal(505, rows.Count);

            var templates = SkillDefV3TemplateSeeds.AdaptBaselineActive(rows);
            Assert.Equal(505, templates.Count);

            var ids = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < templates.Count; i++)
            {
                var t = templates[i];
                Assert.True(SkillTemplateRules.IsValidTemplateId(t.Id), t.Id);
                Assert.True(ids.Add(t.Id), "模板 ID 重复：" + t.Id);
                Assert.Equal(rows[i].School, t.Meta.School);
                Assert.True(Enum.IsDefined(typeof(SkillTemplateCategory), t.Meta.Category));
                Assert.True(t.Meta.Budget >= 0f);
                Assert.Equal(SkillTemplateSource.Baseline, t.Source);
                Assert.NotNull(t.Definition);
                Assert.Equal(rows[i].SkillId, t.Definition.SkillId);
            }
        }

        [Fact]
        public void Archetypes_AtLeast12()
        {
            Assert.True(BuildArchetypes().Count >= 12);
        }

        [Fact]
        public void SaveAsTemplate_FillsMetadata_And_MirrorsSchool()
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "CUST_SAVE_TEST",
                School = "强攻",
                Name = "存模板",
                DisplayDesc = "预览",
                DmgScale = 1.5f,
                Cd = 4f,
                CostSpirit = 20f
            };

            SkillTemplate template;
            string error;
            Assert.True(SkillDefV3TemplateSeeds.TrySaveAsTemplate(def, new SkillTemplateMeta(), new SkillTemplateInteraction(),
                new HashSet<string>(StringComparer.Ordinal), out template, out error), error);

            Assert.Equal("TMPL_SAVE_TEST", template.Id);
            Assert.Equal(SkillTemplateSource.SaveAs, template.Source);
            Assert.Equal("强攻", template.Meta.School);
            Assert.Equal("预览", template.Meta.Preview);
            // 积分片 a：Meta.Budget = 积分引擎剩余积分（单源，可负）
            Assert.Equal(SkillForgeBudget.Estimate(def).Total, template.Meta.Budget, 3);
        }

        [Fact]
        public void SaveAsTemplate_NegativeSentinel_UsesG28Formula()
        {
            // 显式标记「未估值」= 负值（SkillTemplateMeta 契约）：回填必须是 G28 真值，不是旧占位估算。
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "CUST_NEG_SENTINEL",
                School = "强攻",
                DmgScale = 1f,
                CostSpirit = 4f
            };

            SkillTemplate template;
            string error;
            var meta = new SkillTemplateMeta { Budget = -1f };
            Assert.True(SkillDefV3TemplateSeeds.TrySaveAsTemplate(def, meta, null,
                new HashSet<string>(StringComparer.Ordinal), out template, out error), error);

            Assert.Equal(SkillForgeBudget.Estimate(def).Total, template.Meta.Budget);
        }

        [Fact]
        public void CatalogBudget_MatchesRightColumn_WhenNetScoreIsZero()
        {
            var zero = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "CUST_ZERO_NET",
                School = "强攻",
                DmgScale = 1.5f,
                Cd = 4f,
                CostSpirit = 20f
            };

            string error;
            var card = SkillForgeEditing.WrapCustomForCatalog(zero, null, out error);
            Assert.NotNull(card);
            Assert.Equal(SkillForgeBudget.Estimate(zero).Total, card.Meta.Budget, 3);
        }

        [Fact]
        public void CatalogBudget_MatchesRightColumn_WhenNetScoreIsPositive()
        {
            var strong = new SkillDefV3 { Kind = SkillDefKind.Active, SkillId = "CUST_STRONG", School = "强攻", DmgScale = 1f };
            strong.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });
            strong.Payloads[0].Params["scale"] = "2";

            string error;
            var card = SkillForgeEditing.WrapCustomForCatalog(strong, null, out error);
            Assert.NotNull(card);
            Assert.Equal(SkillForgeBudget.Estimate(strong).Total, card.Meta.Budget, 3);
        }

        [Fact]
        public void SaveAsTemplate_CollisionProof_Id()
        {
            var def = new SkillDefV3 { SkillId = "CUST_DUP" };
            var existing = new HashSet<string>(StringComparer.Ordinal);

            SkillTemplate a, b, c;
            string error;
            Assert.True(SkillDefV3TemplateSeeds.TrySaveAsTemplate(def, new SkillTemplateMeta(), new SkillTemplateInteraction(), existing, out a, out error), error);
            existing.Add(a.Id);
            Assert.True(SkillDefV3TemplateSeeds.TrySaveAsTemplate(def, new SkillTemplateMeta(), new SkillTemplateInteraction(), existing, out b, out error), error);
            existing.Add(b.Id);
            Assert.True(SkillDefV3TemplateSeeds.TrySaveAsTemplate(def, new SkillTemplateMeta(), new SkillTemplateInteraction(), existing, out c, out error), error);

            Assert.Equal("TMPL_DUP", a.Id);
            Assert.Equal("TMPL_DUP_2", b.Id);
            Assert.Equal("TMPL_DUP_3", c.Id);
            Assert.NotEqual(a.Id, b.Id);
            Assert.NotEqual(b.Id, c.Id);
        }

        [Fact]
        public void SaveAsTemplate_Rejects_EmptySkillId()
        {
            SkillTemplate template;
            string error;
            Assert.False(SkillDefV3TemplateSeeds.TrySaveAsTemplate(new SkillDefV3 { SkillId = "" },
                new SkillTemplateMeta(), new SkillTemplateInteraction(),
                new HashSet<string>(StringComparer.Ordinal), out template, out error));
            Assert.Null(template);
            Assert.Contains("skill_id", error);
        }

        // ============================================================================================
        // 降型编译（≥12 种子 + 基线代表 → V3 → V2 → TryCompile 全过）
        // ============================================================================================

        [Fact]
        public void Archetype_Templates_Downcast_TryCompile_AllPass()
        {
            var list = BuildArchetypes();
            Assert.True(list.Count >= 12);

            // #4（delivery=empower）在本测试里保留「schema-only 不进降型编译集」口径（不扩本测试的覆盖面）：
            // W2b-5a 已开闸（零主载荷可编译）、W2b-5b 已接命中钩子；empower 的可编译/可注册/可消费由
            // SkillEmpowerRulesTests 的端到端锁覆盖。其余种子必须全过。
            int compiled = 0;
            int skippedEmpower = 0;
            foreach (var t in list)
            {
                if (t.Definition != null && t.Definition.Delivery == SkillDelivery.Empower)
                {
                    skippedEmpower++;
                    continue;
                }
                SkillPrimitivePlan plan;
                string error;
                Assert.True(SkillDefV3Downcast.TryCompile(t.Definition, out plan, out error),
                    t.Id + " 降型编译失败：" + error);
                Assert.NotNull(plan);
                compiled++;
            }
            Assert.True(compiled >= 12, "除 empower 外应≥12 种子降型编译全过，实际 " + compiled);
            Assert.Equal(1, skippedEmpower); // 恰好 1 个 empower schema-only 模板被移出降型编译集
        }

        [Fact]
        public void Baseline_Representative_Downcast_TryCompile_All505_Pass()
        {
            // 基线适配后每个模板的定义降型编译全过（与 04a 的 505 降型契约同源，此处锁模板包装不破坏定义）
            var templates = SkillDefV3TemplateSeeds.AdaptBaselineActive(LoadActiveRows());
            Assert.Equal(505, templates.Count);

            int compiled = 0;
            foreach (var t in templates)
            {
                SkillPrimitivePlan plan;
                string error;
                Assert.True(SkillDefV3Downcast.TryCompile(t.Definition, out plan, out error),
                    t.Id + " 降型编译失败：" + error);
                compiled++;
            }
            Assert.Equal(505, compiled);
        }

        // ============================================================================================
        // 目录索引筛选
        // ============================================================================================

        private static SkillTemplateCatalog BuildCatalog()
        {
            var catalog = new SkillTemplateCatalog();
            foreach (var t in BuildArchetypes())
            {
                Assert.True(catalog.Add(t), "模板 ID 加入失败：" + t.Id);
            }
            return catalog;
        }

        [Fact]
        public void Catalog_Add_Deduplicates_ById()
        {
            var catalog = new SkillTemplateCatalog();
            var t = BuildArchetypes()[0];
            Assert.True(catalog.Add(t));
            Assert.False(catalog.Add(t)); // 重复 ID 拒绝
            Assert.Single(catalog.Templates);
        }

        [Fact]
        public void Catalog_Add_Rejects_InvalidId()
        {
            var catalog = new SkillTemplateCatalog();
            var t = BuildArchetypes()[0];
            var bad = new SkillTemplate { Id = "not_tmpl", Definition = t.Definition, Meta = t.Meta, Interaction = t.Interaction };
            Assert.False(catalog.Add(bad));
            Assert.Empty(catalog.Templates);
        }

        [Fact]
        public void Catalog_Filter_ByCategory()
        {
            var catalog = BuildCatalog();
            var result = catalog.Filter(new SkillTemplateQuery { Category = SkillTemplateCategory.Displacement });
            Assert.Equal(2, result.Count); // teleport_arrow_self + dash_charge
            foreach (var t in result) Assert.Equal(SkillTemplateCategory.Displacement, t.Meta.Category);
        }

        [Fact]
        public void Catalog_Filter_BySchool()
        {
            var catalog = BuildCatalog();
            var result = catalog.Filter(new SkillTemplateQuery { School = "强攻" });
            Assert.True(result.Count >= 1);
            foreach (var t in result) Assert.Equal("强攻", t.Meta.School);
        }

        [Fact]
        public void Catalog_Filter_ByTags()
        {
            var catalog = BuildCatalog();
            var q = new SkillTemplateQuery();
            q.Tags.Add("火");
            var result = catalog.Filter(q);
            Assert.True(result.Count >= 2); // weapon_meteor / teleport_arrow_self / attack_empower_fire
            foreach (var t in result) Assert.Contains("火", t.Meta.Tags);
        }

        [Fact]
        public void Catalog_Filter_BySource()
        {
            var catalog = BuildCatalog();
            var result = catalog.Filter(new SkillTemplateQuery { Source = SkillTemplateSource.Archetype });
            Assert.Equal(catalog.Count, result.Count); // 目录里只有 archetype 来源
        }

        [Fact]
        public void Catalog_Filter_ByText()
        {
            var catalog = BuildCatalog();
            var result = catalog.Filter(new SkillTemplateQuery { Text = "雷" });
            Assert.True(result.Count >= 2); // 领域处决·雷泽囚笼 + 连锁雷链（名称/预览含"雷"）
            foreach (var t in result)
            {
                bool hit = t.Id.IndexOf("雷", StringComparison.Ordinal) >= 0 ||
                           (t.Definition != null && t.Definition.Name.IndexOf("雷", StringComparison.Ordinal) >= 0) ||
                           t.Meta.Preview.IndexOf("雷", StringComparison.Ordinal) >= 0;
                Assert.True(hit, t.Id);
            }
        }

        [Fact]
        public void Catalog_Filter_ByCombined()
        {
            var catalog = BuildCatalog();
            var q = new SkillTemplateQuery
            {
                Category = SkillTemplateCategory.Damage,
                School = "强攻",
                Text = "雷"
            };
            var result = catalog.Filter(q);
            Assert.Single(result); // 连锁雷链
            Assert.Equal("TMPL_chain_lightning", result[0].Id);
        }

        [Fact]
        public void Catalog_Find_ReturnsNull_WhenMissing()
        {
            var catalog = BuildCatalog();
            Assert.Null(catalog.Find("TMPL_missing"));
            Assert.NotNull(catalog.Find("TMPL_weapon_meteor"));
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        private static List<SkillTemplate> BuildArchetypes()
        {
            return SkillDefV3TemplateSeeds.BuildArchetypes();
        }

        private static List<ActiveSkillRowV2> LoadActiveRows()
        {
            var errors = new List<string>();
            var rows = SkillCsvV2Parser.ParseActiveCsv(ReadDataText(ActiveFile), ActiveFile, errors);
            Assert.Empty(errors);
            return rows;
        }

        private static string ReadDataText(string name)
        {
            string path = Path.Combine(RepoRoot(), "data", name);
            Assert.True(File.Exists(path), "找不到数据文件：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }

    /// <summary>
    /// R3-b/C09：另存为模板落盘（一模板一文件）xUnit 契约。
    /// 覆盖：写盘字节 == 规范化输出、读回再序列化逐字节一致（往返无损）、用户自选类别/标签/预览往返不丢、
    ///       同 ID 重写=覆盖且无 .tmp 残留、目录缺失=空、坏文件/缺 definition 跳过且不动旧字节、
    ///       文件名转义无路径分隔符（防穿越）、非 TMPL_ 前缀拒写。
    /// </summary>
    public sealed class SkillForgeTemplateFileTests : IDisposable
    {
        private static readonly Encoding s_utf8 = new UTF8Encoding(false);
        private readonly string _dir;

        public SkillForgeTemplateFileTests()
        {
            _dir = Path.Combine(Path.GetTempPath(), "douluo_tmpl_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
        }

        public void Dispose()
        {
            try { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); } catch (Exception) { }
        }

        /// <summary>造一个「另存为」模板：类别/标签/预览/预算/交互包全部是用户自选值（不是派生值）。</summary>
        private static SkillTemplate UserTemplate(string skillId, SkillTemplateCategory category, params string[] tags)
        {
            var def = new SkillDefV3 { Kind = SkillDefKind.Active, SkillId = skillId, WuhunId = "W01", School = "强攻", Name = "自选技" };
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });
            def.Payloads[0].Params["scale"] = "1.5";

            var meta = new SkillTemplateMeta
            {
                Category = category,
                School = "强攻",
                Preview = "我自己写的预览描述",
                Budget = 12.5f
            };
            for (int i = 0; i < tags.Length; i++) meta.Tags.Add(tags[i]);

            var interaction = new SkillTemplateInteraction
            {
                AimFeedback = SkillTemplateAimFeedback.Highlight,
                DistanceMode = SkillTemplateDistanceMode.AimPoint,
                CastMode = SkillTemplateCastMode.Channel,
                FailFeedback = SkillTemplateFailFeedback.Audio
            };

            SkillTemplate template;
            string error;
            Assert.True(SkillDefV3TemplateSeeds.TrySaveAsTemplate(def, meta, interaction, new HashSet<string>(StringComparer.Ordinal), out template, out error), error);
            return template;
        }

        [Fact]
        public void TemplateFile_WriteThenRead_ByteIdentical()
        {
            var template = UserTemplate("CUST_我的技能", SkillTemplateCategory.Area, "雷", "范围");
            string canonical = SkillDefV3TemplateJson.Serialize(template);

            SkillForgeTemplateFile.AtomicWrite(_dir, template, s_utf8);

            string path = SkillForgeTemplateFile.PathFor(_dir, template.Id);
            Assert.True(File.Exists(path));
            Assert.Equal(canonical, File.ReadAllText(path, s_utf8));   // 写盘字节 == 规范化输出
            Assert.Empty(Directory.GetFiles(_dir, "*.tmp"));

            List<string> warnings;
            var loaded = SkillForgeTemplateFile.LoadDirectory(_dir, s_utf8, out warnings);
            Assert.Empty(warnings);
            Assert.Single(loaded);
            // 读回再序列化逐字节一致（规范形自洽，不含时戳/随机量）
            Assert.Equal(canonical, SkillDefV3TemplateJson.Serialize(loaded[0]));
        }

        [Fact]
        public void TemplateFile_Roundtrip_PreservesUserChosenMeta()
        {
            // 这条就是 C09 的用户可见承诺：重启后「用户自选类别/标签/预览/预算/交互包」不丢
            var template = UserTemplate("CUST_自选", SkillTemplateCategory.Creation, "创造", "图腾", "土");
            SkillForgeTemplateFile.AtomicWrite(_dir, template, s_utf8);

            List<string> warnings;
            var loaded = SkillForgeTemplateFile.LoadDirectory(_dir, s_utf8, out warnings);
            Assert.Empty(warnings);
            Assert.Single(loaded);
            var back = loaded[0];

            Assert.Equal(template.Id, back.Id);
            Assert.Equal(SkillTemplateSource.SaveAs, back.Source);
            Assert.Equal(SkillTemplateCategory.Creation, back.Meta.Category);
            Assert.Equal("强攻", back.Meta.School);
            Assert.Equal("我自己写的预览描述", back.Meta.Preview);
            Assert.Equal(12.5f, back.Meta.Budget);
            Assert.Equal(new[] { "创造", "图腾", "土" }, back.Meta.Tags);
            Assert.Equal(SkillTemplateAimFeedback.Highlight, back.Interaction.AimFeedback);
            Assert.Equal(SkillTemplateDistanceMode.AimPoint, back.Interaction.DistanceMode);
            Assert.Equal(SkillTemplateCastMode.Channel, back.Interaction.CastMode);
            Assert.Equal(SkillTemplateFailFeedback.Audio, back.Interaction.FailFeedback);
            Assert.Equal(SkillDefV3Json.Serialize(template.Definition), SkillDefV3Json.Serialize(back.Definition));
        }

        [Fact]
        public void TemplateFile_SameIdRewrite_UpsertsOneFile_NoTmpLeft()
        {
            var first = UserTemplate("CUST_A", SkillTemplateCategory.Damage);
            SkillForgeTemplateFile.AtomicWrite(_dir, first, s_utf8);

            var second = UserTemplate("CUST_A", SkillTemplateCategory.Debuff, "改过的标签");
            SkillForgeTemplateFile.AtomicWrite(_dir, second, s_utf8);   // 同 ID = 同文件名 = 覆盖

            Assert.Single(Directory.GetFiles(_dir, "*.json"));
            Assert.Empty(Directory.GetFiles(_dir, "*.tmp"));

            List<string> warnings;
            var loaded = SkillForgeTemplateFile.LoadDirectory(_dir, s_utf8, out warnings);
            Assert.Empty(warnings);
            Assert.Single(loaded);
            Assert.Equal(SkillTemplateCategory.Debuff, loaded[0].Meta.Category);
            Assert.Equal(new[] { "改过的标签" }, loaded[0].Meta.Tags);
        }

        [Fact]
        public void TemplateFile_MultipleTemplates_AllLoaded_DeterministicOrder()
        {
            var a = UserTemplate("CUST_B", SkillTemplateCategory.Buff);
            var b = UserTemplate("CUST_A", SkillTemplateCategory.Damage);
            SkillForgeTemplateFile.AtomicWrite(_dir, a, s_utf8);
            SkillForgeTemplateFile.AtomicWrite(_dir, b, s_utf8);

            List<string> warnings;
            var loaded = SkillForgeTemplateFile.LoadDirectory(_dir, s_utf8, out warnings);
            Assert.Empty(warnings);
            Assert.Equal(2, loaded.Count);
            // 文件名字典序 → 结果确定（不依赖目录项返回顺序）
            Assert.Equal(b.Id, loaded[0].Id);
            Assert.Equal(a.Id, loaded[1].Id);
        }

        [Fact]
        public void TemplateFile_MissingDirectory_EmptyNoWarning()
        {
            string missing = Path.Combine(_dir, "nope");
            List<string> warnings;
            var loaded = SkillForgeTemplateFile.LoadDirectory(missing, s_utf8, out warnings);
            Assert.Empty(loaded);
            Assert.Empty(warnings);
        }

        [Fact]
        public void TemplateFile_CorruptFile_SkippedKeepsBytes()
        {
            string corrupt = "{\"id\":\"TMPL_broken\",\"definition\":{";
            string path = Path.Combine(_dir, "TMPL_broken.json");
            File.WriteAllText(path, corrupt, s_utf8);

            List<string> warnings;
            var loaded = SkillForgeTemplateFile.LoadDirectory(_dir, s_utf8, out warnings);
            Assert.Empty(loaded);
            Assert.Single(warnings);
            Assert.Contains("TMPL_broken.json", warnings[0]);
            // 不删不改：旧字节原样留在盘上，可人工修复
            Assert.Equal(corrupt, File.ReadAllText(path, s_utf8));
            Assert.Empty(Directory.GetFiles(_dir, "*.bak"));
        }

        [Fact]
        public void TemplateFile_TemplateWithoutDefinition_Skipped()
        {
            // 有 id 没 definition 的模板=空壳，读回也没有可编辑定义，跳过并告警（不崩、不当空模板入库）
            File.WriteAllText(Path.Combine(_dir, "TMPL_shell.json"), "{\"id\":\"TMPL_shell\"}", s_utf8);

            List<string> warnings;
            var loaded = SkillForgeTemplateFile.LoadDirectory(_dir, s_utf8, out warnings);
            Assert.Empty(loaded);
            Assert.Single(warnings);
            Assert.Contains("definition", warnings[0]);
        }

        [Fact]
        public void TemplateFile_EncodeFileName_NoSeparatorsAndInjective()
        {
            // 用户 skill_id 可能带路径分隔符/点/空格：文件名必须留在目录内且不同 ID 不撞名
            string[] ids =
            {
                "TMPL_CUST_a/b",
                "TMPL_CUST_a\\b",
                "TMPL_CUST_a..\\..\\b",
                "TMPL_CUST_a_b",
                "TMPL_中文",
                "TMPL_x.y",
                "TMPL_x%y"
            };
            var names = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < ids.Length; i++)
            {
                string name = SkillForgeTemplateFile.EncodeFileName(ids[i]);
                Assert.EndsWith(SkillForgeTemplateFile.Extension, name);
                Assert.DoesNotContain("/", name);
                Assert.DoesNotContain("\\", name);
                Assert.DoesNotContain(":", name);
                Assert.True(names.Add(name), "文件名撞名：" + name);   // 单射

                string full = SkillForgeTemplateFile.PathFor(_dir, ids[i]);
                Assert.Equal(_dir, Path.GetDirectoryName(full));       // 不穿越出模板目录
            }
        }

        [Fact]
        public void TemplateFile_AtomicWrite_RejectsNonTemplateId()
        {
            var template = UserTemplate("CUST_A", SkillTemplateCategory.Damage);
            template.Id = "CUST_A";   // 非 TMPL_ 前缀：拒绝落盘，避免与技能 ID 命名空间混淆
            Assert.Throws<ArgumentException>(() => SkillForgeTemplateFile.AtomicWrite(_dir, template, s_utf8));
            Assert.Empty(Directory.GetFiles(_dir, "*.json"));
        }

        [Fact]
        public void TemplateFile_AtomicWrite_RejectsNullDefinition()
        {
            var template = UserTemplate("CUST_A", SkillTemplateCategory.Damage);
            template.Definition = null;
            Assert.Throws<ArgumentException>(() => SkillForgeTemplateFile.AtomicWrite(_dir, template, s_utf8));
            Assert.Empty(Directory.GetFiles(_dir, "*.json"));
        }

        // ---------------- 加载合并规则（磁盘真值 vs 目录现有条目） ----------------

        [Fact]
        public void Merge_NoPrior_Adds()
        {
            var disk = UserTemplate("CUST_NEW", SkillTemplateCategory.Area);
            Assert.Equal(SkillForgeTemplateMergeAction.Add, SkillForgeTemplateMerge.Decide(null, disk));
        }

        [Fact]
        public void Merge_SameSaveAsEntry_OverrideInPlace_UserMetaWins()
        {
            // 场景：定义库重启后包裹出的同 ID 条目（类别由启发式派生）+ 磁盘模板（用户自选类别）→ 磁盘赢
            var derived = UserTemplate("CUST_X", SkillTemplateCategory.Damage);   // 派生值：伤害
            var disk = UserTemplate("CUST_X", SkillTemplateCategory.Creation, "我的标签"); // 用户自选：创造
            Assert.Equal(SkillForgeTemplateMergeAction.OverrideInPlace, SkillForgeTemplateMerge.Decide(derived, disk));

            SkillForgeTemplateMerge.Apply(derived, disk);
            Assert.Equal(SkillTemplateCategory.Creation, derived.Meta.Category);
            Assert.Equal(new[] { "我的标签" }, derived.Meta.Tags);
            Assert.Equal("我自己写的预览描述", derived.Meta.Preview);
            Assert.Equal(SkillTemplateSource.SaveAs, derived.Source);
        }

        [Fact]
        public void Merge_BuiltinTemplateIdCollision_Skips_NoClobber()
        {
            // 内置（基线/原型）条目永不被磁盘模板覆盖（否则内置展示会变成用户定义）
            var builtin = UserTemplate("CUST_B", SkillTemplateCategory.Area);
            builtin.Source = SkillTemplateSource.Baseline;
            var disk = UserTemplate("CUST_B", SkillTemplateCategory.Damage);

            Assert.Equal(SkillForgeTemplateMergeAction.Skip, SkillForgeTemplateMerge.Decide(builtin, disk));
        }

        [Fact]
        public void Merge_DiskInvalid_Skips()
        {
            Assert.Equal(SkillForgeTemplateMergeAction.Skip, SkillForgeTemplateMerge.Decide(null, null));

            var noId = UserTemplate("CUST_C", SkillTemplateCategory.Damage);
            noId.Id = "";
            Assert.Equal(SkillForgeTemplateMergeAction.Skip, SkillForgeTemplateMerge.Decide(null, noId));

            var noDef = UserTemplate("CUST_D", SkillTemplateCategory.Damage);
            noDef.Definition = null;
            Assert.Equal(SkillForgeTemplateMergeAction.Skip, SkillForgeTemplateMerge.Decide(null, noDef));
        }
    }
}
