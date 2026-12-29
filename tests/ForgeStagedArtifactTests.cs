using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 片 3b staged 产物的字节锁（规格 §1 第 5 项）+ 片 4a-2 搬库后的落点锁
    //
    // 三条锁（搬库后口径）：
    //   1) data/ 的随包库逐字节 == 当场由 Core 迁移器从**归档源**（dev/migration/skill_baseline_v3.json）生成的结果
    //      （禁手改、禁陈旧）；
    //   2) 文本形态（单行 / 无 BOM / 无尾换行 / version 2）—— 与现役库同形；
    //   3) 现役读侧**接纳**它（version 2 == CurrentVersion 2）：搬库后随包库就是 v4，读侧经适配器还原成 1082 条。
    // 本类只读文件，无静态可变状态 ⇒ 不挂 [Collection]。
    // ============================================================================================
    public sealed class ForgeStagedArtifactTests
    {
        private static readonly Encoding Utf8NoBom = new UTF8Encoding(false);

        [Fact]
        public void StagedJson_OnDisk_EqualsFreshMigration_ByteForByte()
        {
            string stagedPath = RepoFile(ForgeSkillMigrator.StagedRelativePath);
            Assert.True(File.Exists(stagedPath), "缺少随包 v4 库（生成：GateTool migrate-forge-library <root> <coreDll>）: " + stagedPath);

            string sourcePath = RepoFile(ForgeSkillMigrator.SourceRelativePath);
            Assert.True(File.Exists(sourcePath), "缺少归档的 v3 迁移源: " + sourcePath);
            string source = Utf8NoBom.GetString(File.ReadAllBytes(sourcePath));

            string fresh;
            ForgeMigrationReport report;
            string error;
            Assert.True(ForgeSkillMigrator.TryMigrateLibrary(source, out fresh, out report, out error), error);

            byte[] onDisk = File.ReadAllBytes(stagedPath);
            byte[] expected = Utf8NoBom.GetBytes(fresh);
            Assert.Equal(expected.Length, onDisk.Length);
            for (int i = 0; i < onDisk.Length; i++)
            {
                if (onDisk[i] != expected[i])
                {
                    Assert.Fail("随包 v4 库与迁移器输出不一致（首个差异字节 @" + i + "）—— 禁手改，重跑 GateTool migrate-forge-library");
                }
            }
        }

        [Fact]
        public void StagedJson_Shape_IsSingleLineNoBomNoTrailingNewlineVersionTwo()
        {
            string path = RepoFile(ForgeSkillMigrator.StagedRelativePath);
            byte[] bytes = File.ReadAllBytes(path);
            Assert.False(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF, "随包 v4 库必须 UTF-8 无 BOM");
            string text = Utf8NoBom.GetString(bytes);
            Assert.DoesNotContain("\r", text);
            Assert.DoesNotContain("\n", text);
            Assert.StartsWith("{\"skills\":[", text);
            Assert.EndsWith("\"version\":2}", text);

            List<ForgeJsonValue> defs;
            int version;
            string error;
            Assert.True(ForgeSkillJson.TryParseLibrary(text, out defs, out version, out error), error);
            Assert.Equal(2, version);
            Assert.Equal(1562, defs.Count);
            for (int i = 0; i < defs.Count; i++) Assert.Equal(4, defs[i].IntOr("def_version", 0));
        }

        [Fact]
        public void StagedJson_ExecuteIsDamageAttribute_NoStandaloneExecuteBlock()
        {
            // 片 4a-1R（尘裁决二）数据面负锁：随包库里**没有** execute 块，处决属性只以 damage 块上的
            // execute=1 出现，且恰三条（W05_A02a marker / W05_A02b / W06_A07a）。
            string text = Utf8NoBom.GetString(File.ReadAllBytes(RepoFile(ForgeSkillMigrator.StagedRelativePath)));
            Assert.DoesNotContain("\"kind\":\"execute\"", text);

            List<ForgeJsonValue> defs;
            int version;
            string error;
            Assert.True(ForgeSkillJson.TryParseLibrary(text, out defs, out version, out error), error);

            var rows = new List<string>();
            for (int i = 0; i < defs.Count; i++)
            {
                ForgeJsonValue blocks = defs[i].Member("payloads");
                if (blocks == null || blocks.Kind != ForgeJsonValue.ValueKind.Array) continue;
                for (int b = 0; b < blocks.Items.Count; b++)
                {
                    ForgeJsonValue block = blocks.Items[b];
                    ForgeJsonValue prms = block.Member("params");
                    if (prms == null || !prms.Has("execute")) continue;
                    Assert.Equal("damage", block.StringOr("kind", ""));    // 只许挂 damage 块
                    if (!string.Equals(prms.StringOr("execute", ""), "1", StringComparison.Ordinal)) continue;
                    Assert.True(prms.Has("hp_threshold"), "execute=1 必须带处决线");
                    Assert.InRange(prms.NumberOr("hp_threshold", -1), 0.0001, SkillFinisherRules.DefaultHpThreshold);
                    Assert.InRange(prms.NumberOr("scale", -1),
                        SkillFinisherRules.MultiplierMin, SkillFinisherRules.MultiplierMax);
                    rows.Add(defs[i].StringOr("skill_id", ""));
                }
            }
            rows.Sort(StringComparer.Ordinal);
            Assert.Equal(new[] { "W05_A02a", "W05_A02b", "W06_A07a" }, rows);
        }

        [Fact]
        public void StagedJson_IsAcceptedByCurrentReader_AfterLibraryMove()
        {
            // 片 4a-2 搬库翻面：CurrentVersion=2 ⇒ version=2 的随包库**合法接纳**（这才是搬库的目的）。
            // 用户库双轨不变：version=1 的老库在 CurrentVersion=2 下仍照常解析（读向无需迁移）。
            string path = RepoFile(ForgeSkillMigrator.StagedRelativePath);
            string text = Utf8NoBom.GetString(File.ReadAllBytes(path));

            List<SkillDefV3> defs;
            string error;
            // 片 4a-2：v4 是五层模型库 ⇒ 走内置库边界（适配器），不是用户库 codec
            Assert.True(SkillBaselineFile.TryParse(text, out defs, out error), error);
            Assert.Equal(1562, defs.Count);
            Assert.Equal(2, SkillForgeLibraryCodec.CurrentVersion);

            // 版本门仍只拒更高版本：2 之上照旧整份拒收（超版本文案必须带出具体版本号）
            List<SkillDefV3> tooNew;
            string tooNewError;
            Assert.False(SkillForgeLibraryCodec.TryParse("{\"skills\":[],\"version\":3}", out tooNew, out tooNewError));
            Assert.Contains("3", tooNewError);
        }

        [Fact]
        public void MigrationReport_OnDisk_EqualsRegenerated_AndIsDeterministic()
        {
            string root = RepoRoot();
            string reportPath = Path.Combine(root, "dev", "migration", "迁移报告.md");
            Assert.True(File.Exists(reportPath), "缺少迁移报告: " + reportPath);

            string source = Utf8NoBom.GetString(File.ReadAllBytes(RepoFile(ForgeSkillMigrator.SourceRelativePath)));
            string staged;
            ForgeMigrationReport report;
            string error;
            Assert.True(ForgeSkillMigrator.TryMigrateLibrary(source, out staged, out report, out error), error);

            string expected = report.BuildMarkdown();
            string onDisk = Utf8NoBom.GetString(File.ReadAllBytes(reportPath));
            Assert.Equal(expected, onDisk);
            Assert.Equal(expected, report.BuildMarkdown()); // 幂等：无时间戳 ⇒ 两次生成同一份

            Assert.Contains("## 4. 逐条变更清单", onDisk);
            Assert.Contains("| desc 影响 |", onDisk);
            Assert.DoesNotContain("2026-", onDisk);
        }

        [Fact]
        public void MigrationFolder_ContainsExactlyTheTwoArtifacts()
        {
            string dir = Path.Combine(RepoRoot(), "dev", "migration");
            Assert.True(Directory.Exists(dir), "缺少 dev/migration 目录");
            var names = new List<string>();
            foreach (string file in Directory.GetFiles(dir))
            {
                names.Add(Path.GetFileName(file));
            }
            names.Sort(StringComparer.Ordinal);
            Assert.Equal(new List<string> { "skill_baseline_v3.json", "迁移报告.md" }, names);
        }

        private static string RepoFile(string relativePath)
        {
            return Path.Combine(RepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
