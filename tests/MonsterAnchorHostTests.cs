using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 怪物年份体系二期 issue 01：宿主接线源码锁（宿主层带 Unity 依赖，离线测不了行为，用真实文本子串钉位置）。
    /// 四条不变量：
    ///   ① 取名路径唯一：EnsureInfo 用预制体资产名（GetPrefab(hash).name），绝不混 m_name 本地化 token；
    ///   ② 单一合并点：MonsterAnchorRules.ApplyAnchor 全仓只允许 RollYear 里一处调用；
    ///   ③ 写回不变：EnsureInfo 仍恰写 dd_year / dd_elite / dd_affix 三键（零新 ZDO 键）；
    ///   ④ 旧签名保持：生态级 Range/RollYear 语义不变（dd_yearstat / dd_testyear 不传 prefab 时零变化）。
    /// </summary>
    public sealed class MonsterAnchorHostTests
    {
        // ---------- 14. 枚举 ↔ Core 表键九对（含 AshLands ↔ "Ashlands" 坑） ----------

        [Fact]
        public void BiomeKeyMapping_NinePairs()
        {
            string source = ReadSource("src", "MonsterYear.cs");

            var expected = new[]
            {
                "(Heightmap.Biome.Meadows, \"Meadows\")",
                "(Heightmap.Biome.BlackForest, \"BlackForest\")",
                "(Heightmap.Biome.Swamp, \"Swamp\")",
                "(Heightmap.Biome.Mountain, \"Mountain\")",
                "(Heightmap.Biome.Plains, \"Plains\")",
                "(Heightmap.Biome.Mistlands, \"Mistlands\")",
                "(Heightmap.Biome.AshLands, \"Ashlands\")",   // 坑：枚举名 AshLands ≠ 表键 "Ashlands"
                "(Heightmap.Biome.DeepNorth, \"DeepNorth\")",
                "(Heightmap.Biome.Ocean, \"Ocean\")",
            };

            foreach (string pair in expected)
            {
                Assert.Contains("new KeyValuePair<Heightmap.Biome, string>" + pair, source);
            }
            // 恰九对，不多不少（多出来的映射会让锚点老家键与 cfg 键漂移）
            Assert.Equal(9, CountOf(source, "new KeyValuePair<Heightmap.Biome, string>("));

            // 九对里的表键必须都是 Core 现成生态键（否则锚点老家解析不出区间 → 静默回草地兜底）
            Assert.Equal(9, MonsterScalingRules.DefaultBiomeRanges.Count);
            foreach (string pair in expected)
            {
                string key = pair.Substring(pair.IndexOf(", \"", StringComparison.Ordinal) + 3);
                key = key.Substring(0, key.IndexOf('"'));
                Assert.True(MonsterScalingRules.DefaultBiomeRanges.ContainsKey(key), "映射键不在 Core 九键里：" + key);
            }
        }

        // ---------- 15. 取名路径：预制体内部名，禁 m_name token ----------

        [Fact]
        public void SourceLock_EnsureInfo_UsesPrefabAssetName_NotLocalizationToken()
        {
            string body = EnsureInfoBody();

            // 真实 API：ZNetScene.GetPrefab(hash) 拿到预制体本体，取其资产名（= ZNetScene 注册键）。
            // 如实说明：工单原写的 ZNetScene.GetPrefabName(hash) 在 assembly_valheim.dll 里不存在
            //（编译期已实测 CS1061；只有 GetPrefabNames()/GetPrefabHash(string)），故用这条等价真名路径。
            Assert.Contains("ZNetScene.instance.GetPrefab(zdo.GetPrefab())", body);
            Assert.Contains("prefab.name", body);
            // 禁用项：本地化 token / 实例名去后缀 / 实例名
            Assert.DoesNotContain("m_name", body);
            Assert.DoesNotContain("(Clone)", body);
            Assert.DoesNotContain("gameObject.name", body);
            // 取名必须发生在掷年之前（否则 RollYear 拿不到 prefabName，锚点不生效）
            int idxName = body.IndexOf("prefab.name", StringComparison.Ordinal);
            int idxRoll = body.IndexOf("RollYear(biome, prefabName, out elite)", StringComparison.Ordinal);
            Assert.True(idxRoll >= 0, "EnsureInfo 未把 prefabName 传给 RollYear（锚点接线断了）");
            Assert.True(idxName < idxRoll, "prefab 名必须在 RollYear 之前取好");
        }

        // ---------- 16. 单一合并点 ----------

        [Fact]
        public void SourceLock_SingleMergePoint_ApplyAnchorOnceInRollYear()
        {
            // 全仓（src/**）只允许一处 MonsterAnchorRules.ApplyAnchor 调用
            string srcRoot = Path.Combine(RepoRoot(), "src");
            int total = 0;
            foreach (string file in Directory.GetFiles(srcRoot, "*.cs", SearchOption.AllDirectories))
            {
                total += CountOf(File.ReadAllText(file).Replace("\r\n", "\n"), "MonsterAnchorRules.ApplyAnchor(");
            }
            Assert.Equal(1, total);

            // S17 ③：区间解析抽到 ResolveYearRange（掷年与年份体型归一化共用一份），ApplyAnchor 仍全仓唯一。
            string body = ExtractMethodBody(ReadSource("src", "MonsterYear.cs"),
                "public static void ResolveYearRange(Heightmap.Biome biome, string prefabName,");
            Assert.Contains("MonsterAnchorRules.ApplyAnchor(", body);
            // 合并之后才掷年：RollYear 先调 ResolveYearRange（合并点），再 RollWeighted
            string rollBody = ExtractMethodBody(ReadSource("src", "MonsterYear.cs"),
                "public static int RollYear(Heightmap.Biome biome, string prefabName, out bool elite)");
            Assert.Contains("ResolveYearRange(biome, prefabName,", rollBody);
            int idxResolve = rollBody.IndexOf("ResolveYearRange(", StringComparison.Ordinal);
            int idxRoll = rollBody.IndexOf("RollWeighted(", StringComparison.Ordinal);
            Assert.True(idxResolve >= 0 && idxRoll > idxResolve, "合并点必须在加权掷年之前");
        }

        [Fact]
        public void SourceLock_AnchorMergeReadsCfgExplicitBeforeMerge()
        {
            string body = ExtractMethodBody(ReadSource("src", "MonsterYear.cs"),
                "public static void ResolveYearRange(Heightmap.Biome biome, string prefabName,");

            int idxAnchor = body.IndexOf("MonsterAnchorRules.TryGetAnchor(prefabName, out anchor)", StringComparison.Ordinal);
            int idxExplicit = body.IndexOf("MonsterAnchorRules.IsExplicitOverride(cfgSpec, defaultSpec)", StringComparison.Ordinal);
            int idxApply = body.IndexOf("MonsterAnchorRules.ApplyAnchor(", StringComparison.Ordinal);

            Assert.True(idxAnchor >= 0, "ResolveYearRange 未按 prefabName 查锚点");
            Assert.True(idxExplicit >= 0, "ResolveYearRange 未判 cfg 是否显式（拍板：cfg 显式 > 怪种锚点）");
            Assert.True(idxApply >= 0, "ResolveYearRange 未调用唯一合并点");
            Assert.True(idxAnchor < idxApply, "锚点查询必须在合并之前");
            Assert.True(idxExplicit < idxApply, "cfg 显式判定必须在合并之前（否则显式 cfg 压不过锚点）");
            // 生态默认串必须来自 Core 单源（禁在宿主另抄一份默认串比较）
            Assert.Contains("MonsterScalingRules.TryGetDefaultBiomeRange(biomeKey, out defaultSpec)", body);

            // 生态键只算一次（2026-12-02 第 2 次拍板后：cfg 显式判定与 Cap 生效判定共用同一份，
            // 防「两处各算」导致 cfg 显式判定与 Cap 判定看到不同生态）
            Assert.Contains("string biomeKey = BiomeKey(biome);", body);
            Assert.DoesNotContain("BiomeKey(biome), out defaultSpec", body);   // 不得回退成内联调用
            Assert.Equal(1, CountOf(body, "BiomeKey(biome)"));

            // Cap 生态参数必须真的透传给唯一合并点（否则全部生态都会被当成非草原而直通，
            // 草原的钳制机制静默失效——这是本次口径变更最容易漏的断链）
            int idxBiomeKey = body.IndexOf("string biomeKey = BiomeKey(biome);", StringComparison.Ordinal);
            int idxApplyCall = body.IndexOf("MonsterAnchorRules.ApplyAnchor(hasAnchor, anchor, cfgExplicit, biomeKey,", StringComparison.Ordinal);
            Assert.True(idxBiomeKey >= 0, "ResolveYearRange 未算出生生态键");
            Assert.True(idxApplyCall >= 0, "ResolveYearRange 未把 biomeKey 透传给 ApplyAnchor");
            Assert.True(idxBiomeKey < idxApplyCall, "生态键必须在合并之前算好");
        }

        // ---------- 17. 写回三键不变（零新 ZDO） ----------

        [Fact]
        public void SourceLock_WritebackStillThreeZdoKeys()
        {
            string body = EnsureInfoBody();

            Assert.Equal(3, CountOf(body, "zdo.Set("));
            Assert.Contains("zdo.Set(\"dd_year\", year)", body);
            Assert.Contains("zdo.Set(\"dd_elite\", elite)", body);
            Assert.Contains("zdo.Set(\"dd_affix\",", body);
            // 客机路径一行不动：延迟重试仍只读 ZDO（锚点发生在 owner 掷年瞬间，天然同步）
            Assert.DoesNotContain("RPC_", body);
        }

        // ---------- 旧签名/旧调用点语义保持 ----------

        [Fact]
        public void SourceLock_LegacySignaturesKeptAndDelegate()
        {
            string source = ReadSource("src", "MonsterYear.cs");
            Assert.Contains("public static int[] Range(Heightmap.Biome biome, out int eliteMin, out int eliteMax)\n", source);
            Assert.Contains("public static int RollYear(Heightmap.Biome biome, out bool elite)", source);

            string rangeBody = ExtractMethodBody(source, "public static int[] Range(Heightmap.Biome biome, out int eliteMin, out int eliteMax)");
            Assert.Contains("return Range(biome, out eliteMin, out eliteMax, out ignored);", rangeBody);

            string rollBody = ExtractMethodBody(source, "public static int RollYear(Heightmap.Biome biome, out bool elite)");
            Assert.Contains("return RollYear(biome, null, out elite);", rollBody);

            // cfg 原文只在一处读（TryGetCfgSpec），Range 不再自己重复一份 switch → 防「同语义两处各写」
            Assert.Equal(1, CountOf(source, "switch (biome)"));
            Assert.DoesNotContain("CfgYearRangeAshlands != null", ExtractMethodBody(source,
                "public static int[] Range(Heightmap.Biome biome, out int eliteMin, out int eliteMax, out string cfgSpec)"));
        }

        [Fact]
        public void SourceLock_DdTestYearTakesOptionalPrefab_DdYearStatUnchanged()
        {
            string source = ReadSource("src", "ConsoleCommands.cs");

            string testYear = ExtractMethodBody(source, "private static void DdTestYear(Terminal.ConsoleEventArgs args)");
            Assert.Contains("string prefabName = args.Length > 3 ? args.Args[3] : null;", testYear);
            Assert.Contains("MonsterYear.RollYear(biome, prefabName, out elite)", testYear);

            string yearStat = ExtractMethodBody(source, "private static void DdYearStat(Terminal.ConsoleEventArgs args)");
            // dd_yearstat 旧语义零变化：仍走生态级重载
            Assert.Contains("int y = MonsterYear.RollYear(biome, out elite);", yearStat);
            Assert.DoesNotContain("prefabName", yearStat);
        }

        // ---------- helpers ----------

        private static string EnsureInfoBody()
        {
            // 方法体里有 "dd_year" 等字符串但不含花括号，可直接用花括号配平抽取
            return ExtractMethodBody(ReadSource("src", "MonsterYear.cs"), "public static DdMonsterInfo EnsureInfo(Character c)");
        }

        private static string ExtractMethodBody(string text, string signature)
        {
            // 单源实现见 tests/SourceLockKit.cs（花括号配对跳过字符串/注释/char 字面量）
            return SourceLockKit.ExtractMethodBody(text, signature);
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

        private static int CountOf(string text, string needle)
        {
            int count = 0;
            int at = 0;
            while (true)
            {
                int hit = text.IndexOf(needle, at, StringComparison.Ordinal);
                if (hit < 0) return count;
                count++;
                at = hit + needle.Length;
            }
        }
    }
}
