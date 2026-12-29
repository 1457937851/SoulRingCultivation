using System.Collections.Generic;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // 进房握手：Mod 版本 + 核心数据文件内容指纹（SHA-256）双端一致才放行，仅本地 .wav 音效不参与
    // （全面工坊化波 0 · S5a 起，第一层指纹口径 = 四张核心 CSV **+ 内置技能库 JSON**）
    public sealed class HandshakeValidatorTests
    {
        // 与 Directory.Build.props 的单源 <ModVersion> 保持一致（1.0.0：1.0 封板首版；握手按 ModVersion 严格比对 ⇒ 拒收所有 0.99.x 旧包）
        private const string ModVersion = "1.0.0";

        // 四张核心数据表（直接消费 CoreTableCatalog.CoreTableFiles 唯一清单：wuhun / active / passive / presentation）：
        // 任意一张改动一个字符、或表集缺失/多出表，都必须让指纹变化。
        private static Dictionary<string, string> CoreCsvTables()
        {
            var tables = new Dictionary<string, string>(System.StringComparer.Ordinal);
            tables[CoreTableCatalog.CoreTableFiles[0]] = "wuhun_id|wuhun_name\nW01|剑\n";
            tables[CoreTableCatalog.CoreTableFiles[1]] = "skill_id|skill_name|power\nW01-A01|蓝银缠绕|12.5\n";
            tables[CoreTableCatalog.CoreTableFiles[2]] = "skill_id|skill_name|bonus\nW01-P01|坚韧|1.5\n";
            tables[CoreTableCatalog.CoreTableFiles[3]] = "skill_id|anim_spec|sound_key\nW01-A01|swing|hit_slash_light.wav\n";
            return tables;
        }

        private static HandshakeSnapshot Snapshot(string modVersion, string fingerprint)
        {
            return new HandshakeSnapshot { ModVersion = modVersion, CsvFingerprint = fingerprint };
        }

        [Fact]
        public void Validate_AllowsIdenticalVersionAndFingerprint()
        {
            string fp = HandshakeValidator.ComputeCoreCsvFingerprint(CoreCsvTables());

            var result = HandshakeValidator.Validate(Snapshot(ModVersion, fp), Snapshot(ModVersion, fp));

            Assert.True(result.IsValid);
            Assert.Equal("", result.ReasonZh);
        }

        [Fact]
        public void Validate_AcceptsFingerprintLetterCaseDifference()
        {
            string fp = HandshakeValidator.ComputeCoreCsvFingerprint(CoreCsvTables());

            var result = HandshakeValidator.Validate(Snapshot(ModVersion, fp), Snapshot(ModVersion, fp.ToUpperInvariant()));

            Assert.True(result.IsValid);
            Assert.Equal("", result.ReasonZh);
        }

        [Fact]
        public void Validate_BlocksModVersionMismatch_WithChineseReasonAndBothVersions()
        {
            var result = HandshakeValidator.Validate(
                Snapshot("0.90.0", "aaaa1111"),
                Snapshot("0.89.9", "aaaa1111"));

            Assert.False(result.IsValid);
            Assert.Contains("Mod 版本不一致", result.ReasonZh);
            Assert.Contains("房主 0.90.0", result.ReasonZh);
            Assert.Contains("本地 0.89.9", result.ReasonZh);
            Assert.Contains("请使用与房主相同的发布压缩包后再加入", result.ReasonZh);
        }

        [Fact]
        public void Validate_ReportsVersionMismatchBeforeFingerprintMismatch()
        {
            var result = HandshakeValidator.Validate(
                Snapshot("0.90.0", "aaaa1111"),
                Snapshot("0.89.9", "bbbb2222"));

            Assert.False(result.IsValid);
            Assert.Contains("Mod 版本不一致", result.ReasonZh);
            Assert.DoesNotContain("核心数据文件", result.ReasonZh);
        }

        [Fact]
        public void Validate_BlocksCoreCsvFingerprintMismatch_WithShortHashesAndChineseHint()
        {
            string serverFp = HandshakeValidator.ComputeCoreCsvFingerprint(CoreCsvTables());
            var clientTable = CoreCsvTables();
            clientTable["active_skill_defs.csv"] = "skill_id|skill_name|power\nW01-A01|蓝银缠绕|12.6\n"; // 单字符 5 -> 6
            string clientFp = HandshakeValidator.ComputeCoreCsvFingerprint(clientTable);

            var result = HandshakeValidator.Validate(Snapshot(ModVersion, serverFp), Snapshot(ModVersion, clientFp));

            Assert.False(result.IsValid);
            Assert.Contains("核心数据文件不一致", result.ReasonZh);
            Assert.Contains("Data/*.csv", result.ReasonZh);
            Assert.Contains("内置技能库", result.ReasonZh);
            Assert.Contains(serverFp.Substring(0, 8), result.ReasonZh);
            Assert.Contains(clientFp.Substring(0, 8), result.ReasonZh);
            Assert.Contains("请同步房主的发布包文件后重试", result.ReasonZh);
        }

        [Fact]
        public void Validate_BlocksWhenFingerprintIsEmptyOnEitherSide()
        {
            var missing = HandshakeValidator.Validate(Snapshot(ModVersion, ""), Snapshot(ModVersion, "abc12345"));
            Assert.False(missing.IsValid);
            Assert.Contains("核心数据文件", missing.ReasonZh);

            var alsoMissing = HandshakeValidator.Validate(Snapshot(ModVersion, "abc12345"), Snapshot(ModVersion, ""));
            Assert.False(alsoMissing.IsValid);
            Assert.Contains("核心数据文件", alsoMissing.ReasonZh);
        }

        [Fact]
        public void Validate_UsesWholeShortFingerprint_WithoutThrowingOnSlice()
        {
            var result = HandshakeValidator.Validate(Snapshot(ModVersion, "abc"), Snapshot(ModVersion, ""));

            Assert.False(result.IsValid);
            Assert.Contains("房主 abc", result.ReasonZh);
            Assert.Contains("本地 ", result.ReasonZh);
        }

        [Fact]
        public void Validate_TreatsNullSnapshotsAsEmptyInsteadOfThrowing()
        {
            var result = HandshakeValidator.Validate(null, Snapshot(ModVersion, "abc12345"));

            Assert.False(result.IsValid);
            Assert.Contains("Mod 版本不一致", result.ReasonZh);
            Assert.Contains("房主 ", result.ReasonZh);
            Assert.Contains(ModVersion, result.ReasonZh);
        }

        [Fact]
        public void ComputeCoreCsvFingerprint_Returns64CharLowercaseHex()
        {
            string fp = HandshakeValidator.ComputeCoreCsvFingerprint(CoreCsvTables());

            Assert.Equal(64, fp.Length);
            Assert.Matches("^[0-9a-f]{64}$", fp);
            Assert.Equal(fp, fp.ToLowerInvariant());
        }

        [Theory]
        [InlineData("wuhun.csv", "wuhun_id|wuhun_name\nW01|剑\n", "wuhun_id|wuhun_name\nW01|刀\n")]
        [InlineData("active_skill_defs.csv", "skill_id|skill_name|power\nW01-A01|蓝银缠绕|12.5\n", "skill_id|skill_name|power\nW01-A01|蓝银缠绕|12.3\n")]
        [InlineData("passive_skill_defs.csv", "skill_id|skill_name|bonus\nW01-P01|坚韧|1.5\n", "skill_id|skill_name|bonus\nW01-P01|坚韧|1.6\n")]
        [InlineData("skill_presentation.csv", "skill_id|anim_spec|sound_key\nW01-A01|swing|hit_slash_light.wav\n", "skill_id|anim_spec|sound_key\nW01-A01|swing|hit_slash_heavy.wav\n")]
        public void ComputeCoreCsvFingerprint_ChangesWhenAnySingleCsvCharacterChanges(string fileName, string original, string mutated)
        {
            var serverTable = CoreCsvTables();
            var clientTable = CoreCsvTables();
            serverTable[fileName] = original;
            clientTable[fileName] = mutated;

            string serverFp = HandshakeValidator.ComputeCoreCsvFingerprint(serverTable);
            string clientFp = HandshakeValidator.ComputeCoreCsvFingerprint(clientTable);

            Assert.NotEqual(serverFp, clientFp);
            Assert.False(HandshakeValidator.Validate(Snapshot(ModVersion, serverFp), Snapshot(ModVersion, clientFp)).IsValid);
        }

        [Fact]
        public void ComputeCoreCsvFingerprint_NormalizesCrlfToLf()
        {
            var crlf = new Dictionary<string, string> { { "wuhun.csv", "wuhun_id|wuhun_name\r\nW01|剑\r\n" } };
            var lf = new Dictionary<string, string> { { "wuhun.csv", "wuhun_id|wuhun_name\nW01|剑\n" } };

            Assert.Equal(
                HandshakeValidator.ComputeCoreCsvFingerprint(crlf),
                HandshakeValidator.ComputeCoreCsvFingerprint(lf));
        }

        [Fact]
        public void ComputeCoreCsvFingerprint_IgnoresNonCsvFiles_SoLocalWavSfxNeverBlocks()
        {
            var csvOnly = new Dictionary<string, string> { { "wuhun.csv", "wuhun_id|wuhun_name\nW01|剑\n" } };
            var csvPlusWav = new Dictionary<string, string>
            {
                { "wuhun.csv", "wuhun_id|wuhun_name\nW01|剑\n" },
                { "Sfx/soul_absorb.wav", "RIFF\x00\x01\x02" },
                { "Data/README.md", "# 数据表说明" },
            };

            Assert.Equal(
                HandshakeValidator.ComputeCoreCsvFingerprint(csvOnly),
                HandshakeValidator.ComputeCoreCsvFingerprint(csvPlusWav));
        }

        [Fact]
        public void ComputeCoreCsvFingerprint_IsInsensitiveToNameCaseWhitespaceAndEntryOrder()
        {
            var first = new Dictionary<string, string>
            {
                { "wuhun.csv", "a|1" },
                { "active_skill_defs.csv", "b|2" },
            };
            var second = new Dictionary<string, string>
            {
                { " active_skill_defs.CSV ", "b|2" },
                { "WUHUN.CSV", "a|1" },
            };

            Assert.Equal(
                HandshakeValidator.ComputeCoreCsvFingerprint(first),
                HandshakeValidator.ComputeCoreCsvFingerprint(second));
        }

        [Fact]
        public void ComputeCoreCsvFingerprint_ReturnsEmptyForNullInput()
        {
            Assert.Equal("", HandshakeValidator.ComputeCoreCsvFingerprint(null));
        }

        [Fact]
        public void ComputeCoreCsvFingerprint_SkipsBlankNamesAndTreatsNullContentAsEmpty()
        {
            var withBlankName = new Dictionary<string, string>
            {
                { "   ", "ignored" },
                { "wuhun.csv", null },
            };
            var onlyEmptyCsv = new Dictionary<string, string> { { "wuhun.csv", "" } };

            Assert.Equal(
                HandshakeValidator.ComputeCoreCsvFingerprint(onlyEmptyCsv),
                HandshakeValidator.ComputeCoreCsvFingerprint(withBlankName));
        }

        // ---- 工单 12 补强：指纹必须严格且仅涵盖四张新表（与 DataPaths.CoreTableFiles 同源） ----

        [Fact]
        public void ComputeCoreCsvFingerprint_ChangesWhenAnyCoreTableIsMissing()
        {
            string full = HandshakeValidator.ComputeCoreCsvFingerprint(CoreCsvTables());

            foreach (string name in CoreTableCatalog.CoreTableFiles)
            {
                var missingOne = CoreCsvTables();
                missingOne.Remove(name);
                string partial = HandshakeValidator.ComputeCoreCsvFingerprint(missingOne);

                Assert.NotEqual(full, partial);
                Assert.False(HandshakeValidator.Validate(Snapshot(ModVersion, full), Snapshot(ModVersion, partial)).IsValid);
            }
        }

        [Fact]
        public void CoreCsvTables_KeysMatchCoreTableCatalogExactlyInOrder()
        {
            var keys = new List<string>(CoreCsvTables().Keys);

            Assert.Equal(CoreTableCatalog.CoreTableFiles, keys.ToArray());
        }

        [Fact]
        public void ComputeCoreCsvFingerprint_ChangesWhenExtraCsvTableDriftsIn()
        {
            string full = HandshakeValidator.ComputeCoreCsvFingerprint(CoreCsvTables());

            var extra = CoreCsvTables();
            extra["legacy_skills.csv"] = "id,name\n1,旧技能\n"; // 旧表回流会改变表集 → 指纹必须变
            string drifted = HandshakeValidator.ComputeCoreCsvFingerprint(extra);

            Assert.NotEqual(full, drifted);
            Assert.False(HandshakeValidator.Validate(Snapshot(ModVersion, full), Snapshot(ModVersion, drifted)).IsValid);
        }

        // ---- M8-13b1：指纹分层第二层（运行时定义层，只提示不拒入） ----

        private static SkillDefV3 Def(string id, string name = null)
        {
            var def = new SkillDefV3 { Kind = SkillDefKind.Active, SkillId = id, Name = name ?? id };
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });
            def.Payloads[0].Params["scale"] = "1";
            return def;
        }

        private static HandshakeSnapshot SnapshotWithDefs(string modVersion, string fingerprint, string defsAggregate)
        {
            return new HandshakeSnapshot { ModVersion = modVersion, CsvFingerprint = fingerprint, DefinitionsAggregate = defsAggregate };
        }

        [Fact]
        public void ComputeDefinitionsAggregate_ReusesManifestAggregateSingleSource()
        {
            // 第二层哈希必须与定义同步链路的清单聚合哈希逐位同源（不另写公式）
            var defs = new List<SkillDefV3> { Def("CUST_A"), Def("CUST_B", "乙") };
            string viaHandshake = HandshakeValidator.ComputeDefinitionsAggregate(defs);
            string viaManifest = SkillRegistryManifestRules.Build(defs, 0).AggregateHash;

            Assert.Equal(viaManifest, viaHandshake);
            Assert.Equal(64, viaHandshake.Length);
            Assert.Equal(SkillRegistryHash.EmptyAggregateHash, HandshakeValidator.ComputeDefinitionsAggregate(null));
        }

        [Fact]
        public void ComputeDefinitionsAggregate_IsOrderInsensitiveButTracksAnyChange()
        {
            var a = Def("CUST_A", "甲");
            var b = Def("CUST_B", "乙");
            string baseline = HandshakeValidator.ComputeDefinitionsAggregate(new[] { a, b });

            Assert.Equal(baseline, HandshakeValidator.ComputeDefinitionsAggregate(new[] { b, a }));           // 书写顺序无关
            Assert.NotEqual(baseline, HandshakeValidator.ComputeDefinitionsAggregate(new[] { a, Def("CUST_B", "乙改") }));
            Assert.NotEqual(baseline, HandshakeValidator.ComputeDefinitionsAggregate(new[] { a }));
        }

        [Fact]
        public void Validate_DefinitionLayerMismatchNeverRejectsAndStaysInformational()
        {
            // 定义不一致 = 需要同步，不是拒入（拒入只能是版本/四表指纹）
            string fp = HandshakeValidator.ComputeCoreCsvFingerprint(CoreCsvTables());
            string host = HandshakeValidator.ComputeDefinitionsAggregate(new[] { Def("CUST_A") });
            string me = HandshakeValidator.ComputeDefinitionsAggregate(new[] { Def("CUST_A"), Def("CUST_B") });

            var result = HandshakeValidator.Validate(
                SnapshotWithDefs(ModVersion, fp, host),
                SnapshotWithDefs(ModVersion, fp, me));

            Assert.True(result.IsValid);                       // 不拒入
            Assert.Equal("", result.ReasonZh);
            Assert.True(result.DefinitionLayerCompared);
            Assert.True(result.DefinitionLayerMismatch);
            Assert.Contains(host.Substring(0, 8), result.DefinitionLayerSummaryZh);
            Assert.Contains(me.Substring(0, 8), result.DefinitionLayerSummaryZh);
            Assert.Contains("不影响进房", result.DefinitionLayerSummaryZh);
        }

        [Fact]
        public void Validate_DefinitionLayerMatchesOrIsAbsentOnOldEnd()
        {
            string fp = HandshakeValidator.ComputeCoreCsvFingerprint(CoreCsvTables());
            string agg = HandshakeValidator.ComputeDefinitionsAggregate(new[] { Def("CUST_A") });

            var same = HandshakeValidator.Validate(
                SnapshotWithDefs(ModVersion, fp, agg),
                SnapshotWithDefs(ModVersion, fp, agg.ToUpperInvariant()));   // 十六进制大小写无关
            Assert.True(same.IsValid);
            Assert.True(same.DefinitionLayerCompared);
            Assert.False(same.DefinitionLayerMismatch);
            Assert.Equal("", same.DefinitionLayerSummaryZh);

            // 旧端不带第二层（空串）：跳过比对，不报错、不影响 IsValid
            foreach (var oldEnd in new[] { "", null })
            {
                var legacy = HandshakeValidator.Validate(
                    SnapshotWithDefs(ModVersion, fp, oldEnd),
                    SnapshotWithDefs(ModVersion, fp, agg));
                Assert.True(legacy.IsValid);
                Assert.False(legacy.DefinitionLayerCompared);
                Assert.False(legacy.DefinitionLayerMismatch);
                Assert.Equal("", legacy.DefinitionLayerSummaryZh);
            }
        }

        [Fact]
        public void Validate_BaseLayersStillFailClosedBeforeDefinitionLayer()
        {
            // 第一层（版本/四表）不变：失败照旧拒入，且不去比第二层
            string fp = HandshakeValidator.ComputeCoreCsvFingerprint(CoreCsvTables());
            var versionMismatch = HandshakeValidator.Validate(
                SnapshotWithDefs("0.90.0", fp, "aaaa1111"),
                SnapshotWithDefs("0.89.9", fp, "bbbb2222"));
            Assert.False(versionMismatch.IsValid);
            Assert.False(versionMismatch.DefinitionLayerCompared);

            var csvMismatch = HandshakeValidator.Validate(
                SnapshotWithDefs(ModVersion, "aaaa1111", "aaaa1111"),
                SnapshotWithDefs(ModVersion, "bbbb2222", "bbbb2222"));
            Assert.False(csvMismatch.IsValid);
            Assert.False(csvMismatch.DefinitionLayerCompared);
        }

        // ---- 全面工坊化波 0 · S5a（规格 §7.3 / B2 核心修复）：内置技能库 JSON 必须真进指纹 ----
        //
        // 本组是「内置库进指纹」的**功能证据**（不是源码锁）：旧 `ComputeCoreCsvFingerprint` 只收 `.csv`，
        // json 键会被静默跳过——那意味着同版本手改/漏拷内置库完全不会被拦截。
        // 键名一律消费 `CoreTableCatalog.BuiltinLibraryFiles` 真源（禁手写文件名：GateTool 第 6 项与源码锁 L1 双查）。

        private static Dictionary<string, string> CoreDataFiles(string builtinJson)
        {
            var map = CoreCsvTables();
            map[CoreTableCatalog.BuiltinLibraryFiles[0]] = builtinJson;
            return map;
        }

        private const string BuiltinJsonSample =
            "{\n  \"version\": 1,\n  \"skills\": [\n    { \"skill_id\": \"W01_A01\", \"name\": \"蓝银缠绕\" }\n  ]\n}\n";

        [Fact]
        public void Fingerprint_IncludesJsonKey()
        {
            // H1：「进指纹」的真正证据——四表逐字节相同，只有内置库 JSON 不同 ⇒ 哈希必须不同。
            // 若新函数仍只收 `.csv`（B2 复发），两张 map 会被降维成同一份「四表指纹」而相等。
            string a = HandshakeValidator.ComputeCoreDataFingerprint(CoreDataFiles(BuiltinJsonSample));
            string b = HandshakeValidator.ComputeCoreDataFingerprint(
                CoreDataFiles(BuiltinJsonSample.Replace("蓝银缠绕", "蓝银囚笼")));

            Assert.NotEqual(a, b);

            // json 必须真参与拼接：带内置库的哈希不得等于「只有四表」的旧口径哈希。
            Assert.NotEqual(HandshakeValidator.ComputeCoreCsvFingerprint(CoreCsvTables()), a);

            // 端到端：只差内置库 ⇒ 握手拒入（第一层 fail-closed）。
            Assert.False(HandshakeValidator.Validate(Snapshot(ModVersion, a), Snapshot(ModVersion, b)).IsValid);
        }

        [Fact]
        public void Fingerprint_JsonByteChange_ChangesHash()
        {
            // H2：单字节改动也必须让哈希变——防「按 JSON 结构解析后只比 version」这类假敏感。
            string versionBump = BuiltinJsonSample.Replace("\"version\": 1", "\"version\": 2");
            Assert.Equal(BuiltinJsonSample.Length, versionBump.Length); // 等长证明只动了一个字符

            string baseline = HandshakeValidator.ComputeCoreDataFingerprint(CoreDataFiles(BuiltinJsonSample));
            Assert.NotEqual(baseline, HandshakeValidator.ComputeCoreDataFingerprint(CoreDataFiles(versionBump)));

            // 正文里的一个汉字替换（同样等长）也敏感：内容任何位置改动都不能被忽略。
            string nameOneChar = BuiltinJsonSample.Replace("\"蓝银缠绕\"", "\"蓝银缠统\"");
            Assert.Equal(BuiltinJsonSample.Length, nameOneChar.Length);
            Assert.NotEqual(baseline, HandshakeValidator.ComputeCoreDataFingerprint(CoreDataFiles(nameOneChar)));
        }

        [Fact]
        public void Fingerprint_OrderAndCrlfIndependent()
        {
            // H3：既有归一化语义不回归——键序无关、CRLF→LF 无关，内置库 json 享受同一套归一化。
            var crlf = CoreDataFiles(BuiltinJsonSample.Replace("\n", "\r\n"));
            var lf = CoreDataFiles(BuiltinJsonSample);

            Assert.Equal(
                HandshakeValidator.ComputeCoreDataFingerprint(crlf),
                HandshakeValidator.ComputeCoreDataFingerprint(lf));

            // 键序倒置 + 文件名大小写不同（内容逐字节相同）⇒ 哈希必须一致
            var reversed = new Dictionary<string, string>(System.StringComparer.Ordinal);
            var keys = new List<string>(lf.Keys);
            keys.Reverse();
            foreach (string key in keys) reversed[key.ToUpperInvariant()] = lf[key];

            Assert.Equal(
                HandshakeValidator.ComputeCoreDataFingerprint(lf),
                HandshakeValidator.ComputeCoreDataFingerprint(reversed));
        }
    }
}
