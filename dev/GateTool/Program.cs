using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace GateTool
{
    internal static class Program
    {
        private sealed class CatchCounts
        {
            public int Empty { get; set; }
            public int Silent { get; set; }
        }

        private sealed class CatchBaselineFile
        {
            public int Version { get; set; } = 1;
            public Dictionary<string, CatchCounts> Files { get; set; } = new Dictionary<string, CatchCounts>(StringComparer.OrdinalIgnoreCase);
        }

        private sealed class AnimTriggerBaselineParameter
        {
            public string Name { get; set; }
            public string Type { get; set; }
        }

        private sealed class AnimTriggerBaselineFile
        {
            public int Version { get; set; } = 1;
            public List<AnimTriggerBaselineParameter> Parameters { get; set; } = new List<AnimTriggerBaselineParameter>();
        }

        private static readonly HashSet<string> AllowedPluginRefs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "netstandard",
            "BepInEx",
            "0Harmony",
            "Jotunn",
            "assembly_valheim",
            "assembly_utils",
            "assembly_guiutils",
            "UnityEngine",
            "UnityEngine.CoreModule",
            "UnityEngine.UI",
            "UnityEngine.UIModule",
            "UnityEngine.TextRenderingModule",
            "UnityEngine.IMGUIModule",
            "UnityEngine.InputLegacyModule",
            "UnityEngine.PhysicsModule",
            "UnityEngine.AnimationModule",
            "UnityEngine.AudioModule",
            "UnityEngine.ParticleSystemModule",
            "UnityEngine.ImageConversionModule",
            // 工单 04 第 0 步：只读排版探针需要强类型读取 TMPro.TMP_Text（原版自带 DLL，Private=false 不进发布包）
            "Unity.TextMeshPro",
            "UnityEngine.TextCoreFontEngineModule",
            "SoftReferenceableAssets"
        };

        private static readonly HashSet<string> ForbiddenCoreRefs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "BepInEx",
            "0Harmony",
            "Jotunn",
            "assembly_valheim",
            "assembly_utils",
            "assembly_guiutils"
        };

        private static readonly HashSet<string> LogMethodNames = new HashSet<string>(StringComparer.Ordinal)
        {
            "Log",
            "LogInfo",
            "LogWarning",
            "LogError",
            "LogDebug",
            "LogFatal",
            "LogMessage",
            "WriteLine"
        };

        private static int Main(string[] args)
        {
            if (args.Length == 0)
            {
                Console.Error.WriteLine("Usage: GateTool <inspect-catches|check-pe|check-catches|check-data-v2|check-table-whitelist|gen-schema-pack|gen-forge-schema> ...");
                Console.Error.WriteLine("  check-data-v2 <repoRoot> <coreDllPath> [dataDir]  (四表 + 16-bit PCM `.wav` 校验，唯一数据门禁)");
                Console.Error.WriteLine("  check-table-whitelist <repoRoot> <coreDllPath>  (四表 + 内置库第二清单互审：Core 真源 ↔ 源码/脚本/回归断言)");
                Console.Error.WriteLine("  gen-schema-pack <repoRoot> <coreDllPath> [--check]  (M8-18a AI 外放包生成/同步校验，落点 dev/ai-schema-pack/)");
                Console.Error.WriteLine("  gen-forge-schema <repoRoot> <coreDllPath> [--check]  (工坊五层模型参数元数据外放生成/同步校验，落点 dev/ai-schema-pack/forge-schema.json)");
                Console.Error.WriteLine("  migrate-forge-library <repoRoot> <coreDllPath> [--check]  (v3 归档库 → 五层模型库：源 dev/migration/skill_baseline_v3.json，产物 data/skill_baseline_v4.json + 迁移报告；--check 只比 json 字节)");
                Console.Error.WriteLine("  integral-diagnostics <repoRoot> <coreDllPath> [--check]  (积分分账诊断旁路产物 dev/diagnostics/integral.tsv；--check 只比字节)");
                return 2;
            }

            string cmd = args[0];
            bool update = args.Contains("--update-baseline");
            if (cmd == "inspect-catches") return InspectCatches(args[1]);
            if (cmd == "check-pe") return CheckPe(args[1], args[2], args[3]);
            if (cmd == "check-catches") return CheckCatches(args[1], args[2], update);
            // 旧 check-data（5 表 + 孤儿音效基线）已随工单 12 退役：保留命令名为 check-data-v2 的兼容别名，
            // 忽略旧第 3 位置参数（原 sound_orphan_baseline.json 路径，不再读取），统一走四表 + `.wav` 校验。
            if (cmd == "check-data")
            {
                string[] v2AliasArgs = args.Length > 2
                    ? new[] { "check-data-v2", args[1], args[2] }
                    : args;
                return CheckDataV2(v2AliasArgs);
            }
            if (cmd == "check-data-v2") return CheckDataV2(args);
            if (cmd == "check-table-whitelist") return CheckTableWhitelist(args);
            if (cmd == "gen-schema-pack") return GenSchemaPack(args);
            if (cmd == "gen-forge-schema") return GenForgeSchema(args);
            if (cmd == "migrate-forge-library") return MigrateForgeLibrary(args);
            if (cmd == "integral-diagnostics") return IntegralDiagnostics(args);

            Console.Error.WriteLine("Unknown command: " + cmd);
            return 2;
        }

        private static List<string> EnumerateSourceFiles(string srcDir)
        {
            return Directory.GetFiles(srcDir, "*.cs", SearchOption.AllDirectories)
                .Where(p =>
                {
                    string norm = p.Replace('\\', '/');
                    return !norm.Contains("/bin/") && !norm.Contains("/obj/");
                })
                .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        private static bool HasLoggingInvocation(BlockSyntax block)
        {
            foreach (var inv in block.DescendantNodes().OfType<InvocationExpressionSyntax>())
            {
                string methodName = null;
                if (inv.Expression is MemberAccessExpressionSyntax ma)
                    methodName = ma.Name.Identifier.ValueText;
                else if (inv.Expression is IdentifierNameSyntax id)
                    methodName = id.Identifier.ValueText;

                if (methodName != null && LogMethodNames.Contains(methodName))
                    return true;
            }
            return false;
        }

        private static int InspectCatches(string repoRoot)
        {
            string srcDir = Path.Combine(repoRoot, "src");
            var files = EnumerateSourceFiles(srcDir);
            int total = 0, empty = 0, silent = 0, logged = 0;
            foreach (string file in files)
            {
                string rel = Path.GetRelativePath(repoRoot, file).Replace('\\', '/');
                var tree = CSharpSyntaxTree.ParseText(File.ReadAllText(file, Encoding.UTF8));
                var catches = tree.GetRoot().DescendantNodes().OfType<CatchClauseSyntax>().ToList();
                int fEmpty = 0, fSilent = 0, fLogged = 0;
                foreach (var c in catches)
                {
                    total++;
                    if (c.Block == null || c.Block.Statements.Count == 0)
                    {
                        fEmpty++; empty++;
                    }
                    else if (!HasLoggingInvocation(c.Block))
                    {
                        fSilent++; silent++;
                        int line = c.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
                        Console.WriteLine($"SILENT {rel}:{line}: {c.Block.ToString().Replace("\r", "").Replace("\n", " ")}");
                    }
                    else
                    {
                        fLogged++; logged++;
                    }
                }
                if (fEmpty > 0 || fSilent > 0)
                {
                    Console.WriteLine($"FILE {rel}: empty={fEmpty} silent={fSilent} logged={fLogged}");
                }
            }
            Console.WriteLine($"SUMMARY total={total} empty={empty} silent={silent} logged={logged}");
            return 0;
        }

        private static int CheckPe(string pluginDllPath, string coreDllPath, string expectedVersion)
        {
            if (!File.Exists(pluginDllPath)) { Console.Error.WriteLine("Missing DLL: " + pluginDllPath); return 1; }
            if (!File.Exists(coreDllPath)) { Console.Error.WriteLine("Missing Core DLL: " + coreDllPath); return 1; }

            var fvi = FileVersionInfo.GetVersionInfo(pluginDllPath);
            if (fvi.FileVersion == null || !fvi.FileVersion.StartsWith(expectedVersion + ".", StringComparison.Ordinal))
            {
                Console.Error.WriteLine($"FileVersion mismatch: expected {expectedVersion}.x, got {fvi.FileVersion}");
                return 1;
            }
            if (!string.Equals(fvi.ProductVersion, expectedVersion, StringComparison.Ordinal))
            {
                Console.Error.WriteLine($"ProductVersion mismatch: expected {expectedVersion}, got {fvi.ProductVersion}");
                return 1;
            }

            using (var fs = File.OpenRead(pluginDllPath))
            using (var pe = new PEReader(fs))
            {
                var md = pe.GetMetadataReader();
                var refs = new Dictionary<string, Version>(StringComparer.OrdinalIgnoreCase);
                foreach (var h in md.AssemblyReferences)
                {
                    var ar = md.GetAssemblyReference(h);
                    string name = md.GetString(ar.Name);
                    refs[name] = ar.Version;
                    if (name.Equals("System.Runtime", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("System.Private.CoreLib", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("mscorlib", StringComparison.OrdinalIgnoreCase))
                    {
                        Console.Error.WriteLine($"Forbidden runtime reference in DouluoDalu.dll: {name} {ar.Version}");
                        return 1;
                    }
                    if (!AllowedPluginRefs.Contains(name))
                    {
                        Console.Error.WriteLine($"Unexpected assembly reference in DouluoDalu.dll: {name} {ar.Version}");
                        return 1;
                    }
                }

                if (!refs.TryGetValue("netstandard", out var nsVer) || nsVer != new Version(2, 1, 0, 0))
                {
                    Console.Error.WriteLine($"Expected netstandard 2.1.0.0 reference, got {(refs.ContainsKey("netstandard") ? refs["netstandard"].ToString() : "MISSING")}");
                    return 1;
                }

                string tfm = ReadTargetFramework(md);
                if (!string.Equals(tfm, ".NETStandard,Version=v2.1", StringComparison.Ordinal))
                {
                    Console.Error.WriteLine($"TargetFramework mismatch: expected '.NETStandard,Version=v2.1', got '{tfm ?? "MISSING"}'");
                    return 1;
                }

                if (!HasCustomAttribute(md, "BepInEx", "BepInPlugin"))
                {
                    Console.Error.WriteLine("Missing [BepInPlugin] custom attribute on DouluoDalu.dll");
                    return 1;
                }
            }

            using (var fsCore = File.OpenRead(coreDllPath))
            using (var peCore = new PEReader(fsCore))
            {
                var mdCore = peCore.GetMetadataReader();
                string coreTfm = ReadTargetFramework(mdCore);
                if (!string.Equals(coreTfm, ".NETStandard,Version=v2.1", StringComparison.Ordinal))
                {
                    Console.Error.WriteLine($"Core TargetFramework mismatch: expected '.NETStandard,Version=v2.1', got '{coreTfm ?? "MISSING"}'");
                    return 1;
                }
                foreach (var h in mdCore.AssemblyReferences)
                {
                    var ar = mdCore.GetAssemblyReference(h);
                    string name = mdCore.GetString(ar.Name);
                    if (ForbiddenCoreRefs.Contains(name) || name.StartsWith("UnityEngine", StringComparison.OrdinalIgnoreCase))
                    {
                        Console.Error.WriteLine($"Forbidden host reference in DouluoDalu.Core.dll: {name}");
                        return 1;
                    }
                }
            }

            Console.WriteLine($"PE OK -> {Path.GetFileName(pluginDllPath)} (TFM=.NETStandard,Version=v2.1, netstandard=2.1.0.0, FileVer={fvi.FileVersion}, ProductVer={fvi.ProductVersion}, [BepInPlugin]=OK, Core=isolated)");
            return 0;
        }

        private static string ReadTargetFramework(MetadataReader md)
        {
            var asmDef = md.GetAssemblyDefinition();
            foreach (var h in asmDef.GetCustomAttributes())
            {
                var ca = md.GetCustomAttribute(h);
                if (!IsAttributeNamed(md, ca, "System.Runtime.Versioning", "TargetFrameworkAttribute")) continue;
                var br = md.GetBlobReader(ca.Value);
                if (br.ReadUInt16() != 0x0001) continue;
                return br.ReadSerializedString();
            }
            return null;
        }

        private static bool HasCustomAttribute(MetadataReader md, string ns, string typeName)
        {
            foreach (var h in md.CustomAttributes)
            {
                var ca = md.GetCustomAttribute(h);
                if (IsAttributeNamed(md, ca, ns, typeName)) return true;
            }
            return false;
        }

        private static bool IsAttributeNamed(MetadataReader md, CustomAttribute ca, string expectedNs, string expectedName)
        {
            if (ca.Constructor.Kind == HandleKind.MemberReference)
            {
                var mr = md.GetMemberReference((MemberReferenceHandle)ca.Constructor);
                if (mr.Parent.Kind == HandleKind.TypeReference)
                {
                    var tr = md.GetTypeReference((TypeReferenceHandle)mr.Parent);
                    return md.GetString(tr.Namespace) == expectedNs && md.GetString(tr.Name) == expectedName;
                }
                if (mr.Parent.Kind == HandleKind.TypeDefinition)
                {
                    var td = md.GetTypeDefinition((TypeDefinitionHandle)mr.Parent);
                    return md.GetString(td.Namespace) == expectedNs && md.GetString(td.Name) == expectedName;
                }
            }
            return false;
        }

        private static int CheckCatches(string repoRoot, string baselinePath, bool updateBaseline)
        {
            string srcDir = Path.Combine(repoRoot, "src");
            var files = EnumerateSourceFiles(srcDir);
            var actual = new SortedDictionary<string, CatchCounts>(StringComparer.OrdinalIgnoreCase);
            var locations = new Dictionary<string, (List<int> EmptyLines, List<int> SilentLines)>(StringComparer.OrdinalIgnoreCase);

            int totalEmpty = 0, totalSilent = 0;
            foreach (string file in files)
            {
                string rel = Path.GetRelativePath(repoRoot, file).Replace('\\', '/');
                var tree = CSharpSyntaxTree.ParseText(File.ReadAllText(file, Encoding.UTF8));
                var emptyLines = new List<int>();
                var silentLines = new List<int>();
                foreach (var c in tree.GetRoot().DescendantNodes().OfType<CatchClauseSyntax>())
                {
                    int line = c.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
                    if (c.Block == null || c.Block.Statements.Count == 0) emptyLines.Add(line);
                    else if (!HasLoggingInvocation(c.Block)) silentLines.Add(line);
                }
                actual[rel] = new CatchCounts { Empty = emptyLines.Count, Silent = silentLines.Count };
                locations[rel] = (emptyLines, silentLines);
                totalEmpty += emptyLines.Count;
                totalSilent += silentLines.Count;
            }

            CatchBaselineFile baseline = null;
            if (File.Exists(baselinePath))
            {
                baseline = JsonSerializer.Deserialize<CatchBaselineFile>(File.ReadAllText(baselinePath, Encoding.UTF8));
            }

            if (baseline == null)
            {
                if (!updateBaseline)
                {
                    Console.Error.WriteLine($"Catch baseline missing: {baselinePath}. Run with -UpdateBaseline to initialize.");
                    return 1;
                }
                SaveCatchBaseline(baselinePath, actual);
                Console.WriteLine($"CATCH BASELINE INITIALIZED -> {baselinePath} (files={actual.Count}, empty={totalEmpty}, silent={totalSilent})");
                return 0;
            }

            bool failed = false;
            var canTighten = new List<string>();
            foreach (var kv in actual)
            {
                CatchCounts limit;
                if (!baseline.Files.TryGetValue(kv.Key, out limit))
                {
                    limit = new CatchCounts { Empty = 0, Silent = 0 };
                }

                if (kv.Value.Empty > limit.Empty)
                {
                    failed = true;
                    Console.Error.WriteLine($"FAIL empty catch increased in {kv.Key}: actual={kv.Value.Empty} > baseline={limit.Empty} (lines: {string.Join(",", locations[kv.Key].EmptyLines)})");
                }
                if (kv.Value.Silent > limit.Silent)
                {
                    failed = true;
                    Console.Error.WriteLine($"FAIL silent catch increased in {kv.Key}: actual={kv.Value.Silent} > baseline={limit.Silent} (lines: {string.Join(",", locations[kv.Key].SilentLines)})");
                }
                if (kv.Value.Empty < limit.Empty || kv.Value.Silent < limit.Silent)
                {
                    canTighten.Add($"{kv.Key} (empty {limit.Empty}->{kv.Value.Empty}, silent {limit.Silent}->{kv.Value.Silent})");
                }
            }

            if (failed) return 1;

            if (updateBaseline)
            {
                SaveCatchBaseline(baselinePath, actual);
                Console.WriteLine($"CATCH BASELINE UPDATED -> {baselinePath} (empty={totalEmpty}, silent={totalSilent})");
            }
            else
            {
                Console.WriteLine($"CATCH RATCHET OK -> empty={totalEmpty}, silent={totalSilent} (files={actual.Count})");
                if (canTighten.Count > 0)
                {
                    Console.WriteLine("INFO: catch baseline can be tightened with -UpdateBaseline: " + string.Join("; ", canTighten));
                }
            }
            return 0;
        }

        private static void SaveCatchBaseline(string baselinePath, SortedDictionary<string, CatchCounts> actual)
        {
            string dir = Path.GetDirectoryName(baselinePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var bf = new CatchBaselineFile();
            foreach (var kv in actual)
            {
                if (kv.Value.Empty > 0 || kv.Value.Silent > 0)
                {
                    bf.Files[kv.Key] = kv.Value;
                }
            }
            var json = JsonSerializer.Serialize(bf, new JsonSerializerOptions
            {
                WriteIndented = true,
                Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
            });
            File.WriteAllText(baselinePath, json + Environment.NewLine, new UTF8Encoding(false));
        }

        private static List<string> SplitLines(string text)
        {
            var list = new List<string>();
            using (var sr = new StringReader(text))
            {
                string line;
                while ((line = sr.ReadLine()) != null) list.Add(line);
            }
            return list;
        }

        // ============================================================================================
        // check-data-v2：M2 四表强类型门禁（数据/表现/音频全链路，不碰旧 5 表路径）
        // ============================================================================================

        /// <summary>`check-data-v2 &lt;repoRoot&gt; &lt;coreDllPath&gt; [dataDir]`，未传 dataDir 时默认 `&lt;repoRoot&gt;/data`。</summary>
        private static int CheckDataV2(string[] args)
        {
            var positional = args.Skip(1).Where(a => !a.StartsWith("--", StringComparison.Ordinal)).ToArray();
            if (positional.Length < 2)
            {
                Console.Error.WriteLine("Usage: GateTool check-data-v2 <repoRoot> <coreDllPath> [dataDir]");
                return 2;
            }
            string dataDir = positional.Length > 2 ? positional[2] : null;
            return CheckDataV2(positional[0], positional[1], dataDir);
        }

        private static int CheckDataV2(string repoRoot, string coreDllPath, string dataDirOverride)
        {
            string dataDir = string.IsNullOrWhiteSpace(dataDirOverride) ? Path.Combine(repoRoot, "data") : dataDirOverride;
            Console.WriteLine($"CHECK-DATA-V2 -> dataDir={dataDir}, coreDll={coreDllPath}");

            if (!Directory.Exists(dataDir))
            {
                Console.Error.WriteLine("FAIL 数据目录不存在: " + dataDir);
                return 1;
            }
            if (!File.Exists(coreDllPath))
            {
                Console.Error.WriteLine("FAIL Missing Core DLL: " + coreDllPath);
                return 1;
            }

            var coreAsm = Assembly.LoadFrom(coreDllPath);

            // 四表白名单：从 Core 唯一真源 CoreTableCatalog.CoreTableFiles 反射读取（不再硬编码 FourTableNames）
            string[] tableNames = ReadCoreTableCatalog(coreAsm);
            if (tableNames == null) return 1;

            var errors = new List<string>();
            var raw = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            foreach (string name in tableNames)
            {
                string p = Path.Combine(dataDir, name);
                if (!File.Exists(p))
                {
                    errors.Add($"缺少四表文件 {name}（预期路径 {p}）");
                    continue;
                }
                raw[name] = File.ReadAllBytes(p);
            }
            if (errors.Count > 0)
            {
                foreach (var e in errors) Console.Error.WriteLine("FAIL " + e);
                Console.Error.WriteLine($"DATA-V2 无法开检：{dataDir} 下需要 {string.Join(", ", tableNames)}");
                return 1;
            }

            Type validatorType = coreAsm.GetType("DouluoDalu.FourCsvValidator");
            Type sourceType = coreAsm.GetType("DouluoDalu.FourCsvSourceData");
            Type optionsType = coreAsm.GetType("DouluoDalu.FourCsvValidatorOptions");
            Type reportType = coreAsm.GetType("DouluoDalu.FourCsvValidationReport");
            Type parserType = coreAsm.GetType("DouluoDalu.SkillCsvV2Parser");
            if (validatorType == null || sourceType == null || optionsType == null || reportType == null || parserType == null)
            {
                Console.Error.WriteLine("FAIL Core DLL 缺少四表校验类型（需要 DouluoDalu.Core 包含 FourCsvValidator / FourCsvSourceData / FourCsvValidatorOptions / FourCsvValidationReport / SkillCsvV2Parser）");
                return 1;
            }

            var sourceFromBytes = sourceType.GetMethod("FromBytes", BindingFlags.Public | BindingFlags.Static, null,
                new[] { typeof(byte[]), typeof(byte[]), typeof(byte[]), typeof(byte[]) }, null);
            var optionsFull = FindStaticMethod2(optionsType, "Full", typeof(Func<string, bool>), typeof(Func<string, bool>));
            var validateMethod = validatorType.GetMethod("Validate", BindingFlags.Public | BindingFlags.Static, null,
                new[] { sourceType, optionsType }, null);
            var normalizeSoundKey = parserType.GetMethod("NormalizeSoundKey", BindingFlags.Public | BindingFlags.Static, null,
                new[] { typeof(string) }, null);
            var isPrefabSoundKey = parserType.GetMethod("IsVanillaPrefabSoundKey", BindingFlags.Public | BindingFlags.Static, null,
                new[] { typeof(string) }, null);
            var pcmMethod = validatorType.GetMethod("IsValidPcm16Wav", BindingFlags.Public | BindingFlags.Static, null,
                new[] { typeof(byte[]), typeof(string).MakeByRefType() }, null);
            var errorsField = reportType.GetField("Errors", BindingFlags.Public | BindingFlags.Instance);
            if (sourceFromBytes == null || optionsFull == null || validateMethod == null
                || normalizeSoundKey == null || isPrefabSoundKey == null || pcmMethod == null || errorsField == null)
            {
                Console.Error.WriteLine("FAIL Core DLL 缺少 check-data-v2 依赖的公开入口（FourCsvSourceData.FromBytes / FourCsvValidatorOptions.Full(Func<string,bool>, Func<string,bool>) / FourCsvValidator.Validate / SkillCsvV2Parser.NormalizeSoundKey / SkillCsvV2Parser.IsVanillaPrefabSoundKey / FourCsvValidator.IsValidPcm16Wav）");
                return 1;
            }

            // 1) 表现表引用的 `.wav`：物理存在性交给核心跨表规则（只报一条），这里只补 16-bit PCM 容器可读性
            string soundsDir = Path.Combine(dataDir, "Sounds");
            var onDisk = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (Directory.Exists(soundsDir))
            {
                foreach (string f in Directory.GetFiles(soundsDir, "*.wav", SearchOption.TopDirectoryOnly))
                {
                    onDisk[Path.GetFileName(f)] = f;
                }
            }
            else
            {
                errors.Add($"缺少音频目录 {soundsDir}（表现表 sound_key 必须能落到磁盘）");
            }

            var referenced = new List<string>();
            var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var prefabKeys = new HashSet<string>(StringComparer.Ordinal);
            var columnsField = parserType.GetField("PresentationColumns", BindingFlags.Public | BindingFlags.Static);
            var columns = columnsField == null ? null : columnsField.GetValue(null) as string[];
            string presentationHeader = columns == null ? null : string.Join("|", columns);
            // 编码/表头/列数问题由核心解析器报错，这里只负责把 sound_key 列取出来
            foreach (string line in SplitLines(Encoding.UTF8.GetString(raw["skill_presentation.csv"])))
            {
                if (line.Length == 0) continue;
                if (presentationHeader != null && string.Equals(line, presentationHeader, StringComparison.Ordinal)) continue;
                var cols = line.Split('|');
                if (cols.Length < 4) continue;
                string rawKey = cols[3].Trim();
                // 2026-12-24 兽/首領音效批：原版 prefab 键（sfx_* / Enemy_*）不是自建 wav，不进 wav 盘面核对
                if ((bool)isPrefabSoundKey.Invoke(null, new object[] { rawKey }))
                {
                    prefabKeys.Add(rawKey);
                    continue;
                }
                string key = (string)normalizeSoundKey.Invoke(null, new object[] { rawKey });
                if (string.IsNullOrEmpty(key)) continue;
                if (seenKeys.Add(key)) referenced.Add(key);
            }

            var verifiedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string key in referenced)
            {
                string wavPath;
                if (!onDisk.TryGetValue(key, out wavPath)) continue; // 缺失由核心跨表规则统一报
                var pcmArgs = new object[] { File.ReadAllBytes(wavPath), null };
                bool pcmOk = (bool)pcmMethod.Invoke(null, pcmArgs);
                if (!pcmOk)
                {
                    errors.Add($"音频 Sounds/{key} 不是可播放的 16-bit PCM WAV：{pcmArgs[1]}");
                }
                else
                {
                    verifiedKeys.Add(key);
                }
            }

            // 非技能通用变身音效白名单：从 Core 唯一真源 MorphAudioCatalog.MorphSoundFiles 反射读取（m4-02 切片 C1）。
            // 这些 .wav 不走 skill_presentation.csv（附体/武魂真身代码直播），豁免孤儿报错；
            // 但反向门禁：清单内每个文件必须真实存在且通过 16-bit PCM 校验（防误删后运行时静默无声）。
            string[] morphFiles = ReadMorphAudioCatalog(coreAsm);
            if (morphFiles == null) return 1;
            var morphSet = new HashSet<string>(morphFiles, StringComparer.OrdinalIgnoreCase);
            int morphPcmOk = 0;
            foreach (string f in morphFiles)
            {
                string wavPath;
                if (!onDisk.TryGetValue(f, out wavPath))
                {
                    errors.Add($"变身音效 Sounds/{f} 不存在：MorphAudioCatalog.MorphSoundFiles 已声明但 data/Sounds 缺失（运行时将静默无声）");
                    continue;
                }
                var morphPcmArgs = new object[] { File.ReadAllBytes(wavPath), null };
                bool morphPcmOkOne = (bool)pcmMethod.Invoke(null, morphPcmArgs);
                if (!morphPcmOkOne)
                {
                    errors.Add($"变身音效 Sounds/{f} 不是可播放的 16-bit PCM WAV：{morphPcmArgs[1]}");
                    continue;
                }
                morphPcmOk++;
                verifiedKeys.Add(f);
            }

            // 非技能事件音效白名单（2026-12-19 升级音效）：从 Core 唯一真源 EventAudioCatalog.EventSoundFiles 反射读取。
            // 同样不走 skill_presentation.csv（升级回调代码直播）⇒ 豁免孤儿报错，且反向门禁存在性与 16-bit PCM 校验。
            string[] eventFiles = ReadEventAudioCatalog(coreAsm);
            if (eventFiles == null) return 1;
            var eventSet = new HashSet<string>(eventFiles, StringComparer.OrdinalIgnoreCase);
            int eventPcmOk = 0;
            foreach (string f in eventFiles)
            {
                string wavPath;
                if (!onDisk.TryGetValue(f, out wavPath))
                {
                    errors.Add($"事件音效 Sounds/{f} 不存在：EventAudioCatalog.EventSoundFiles 已声明但 data/Sounds 缺失（运行时将静默无声）");
                    continue;
                }
                var eventPcmArgs = new object[] { File.ReadAllBytes(wavPath), null };
                bool eventPcmOkOne = (bool)pcmMethod.Invoke(null, eventPcmArgs);
                if (!eventPcmOkOne)
                {
                    errors.Add($"事件音效 Sounds/{f} 不是可播放的 16-bit PCM WAV：{eventPcmArgs[1]}");
                    continue;
                }
                eventPcmOk++;
                verifiedKeys.Add(f);
            }

            // 非技能零引用占位音效白名单（2026-12-24 器武魂音效批）：从 Core 唯一真源 PlaceholderAudioCatalog 反射读取。
            // silence.wav 原是归零期占位（被 181 条 W 主动行引用）；本批全部 W 主动行换真实音效后它变成零引用，
            // 保留文件但登记为合法占位 => 豁免孤儿报错，且反向门禁存在性与 16-bit PCM 校验。
            string[] placeholderFiles = ReadPlaceholderAudioCatalog(coreAsm);
            if (placeholderFiles == null) return 1;
            var placeholderSet = new HashSet<string>(placeholderFiles, StringComparer.OrdinalIgnoreCase);
            foreach (string f in placeholderFiles)
            {
                string wavPath;
                if (!onDisk.TryGetValue(f, out wavPath))
                {
                    errors.Add($"占位音效 Sounds/{f} 不存在：PlaceholderAudioCatalog.PlaceholderSoundFiles 已声明但 data/Sounds 缺失");
                    continue;
                }
                var placeholderPcmArgs = new object[] { File.ReadAllBytes(wavPath), null };
                bool placeholderPcmOk = (bool)pcmMethod.Invoke(null, placeholderPcmArgs);
                if (!placeholderPcmOk)
                {
                    errors.Add($"占位音效 Sounds/{f} 不是可播放的 16-bit PCM WAV：{placeholderPcmArgs[1]}");
                }
            }

            // 退役零引用技能音效白名单（2026-12-24 兽/首領音效批）：B/S 324 条主动行改用原版 prefab 键后失引用的 10 个 wav。
            // 从 Core 唯一真源 RetiredAudioCatalog 反射读取，与占位白名单同范式（豁免孤儿 + 反向存在性与 PCM 校验）。
            string[] retiredFiles = ReadRetiredAudioCatalog(coreAsm);
            if (retiredFiles == null) return 1;
            var retiredSet = new HashSet<string>(retiredFiles, StringComparer.OrdinalIgnoreCase);
            foreach (string f in retiredFiles)
            {
                string wavPath;
                if (!onDisk.TryGetValue(f, out wavPath))
                {
                    errors.Add($"退役音效 Sounds/{f} 不存在：RetiredAudioCatalog.RetiredSoundFiles 已声明但 data/Sounds 缺失");
                    continue;
                }
                var retiredPcmArgs = new object[] { File.ReadAllBytes(wavPath), null };
                bool retiredPcmOk = (bool)pcmMethod.Invoke(null, retiredPcmArgs);
                if (!retiredPcmOk)
                {
                    errors.Add($"退役音效 Sounds/{f} 不是可播放的 16-bit PCM WAV：{retiredPcmArgs[1]}");
                }
            }

            // 反向孤儿检查（零孤儿零漏检）：盘面存在但未被 skill_presentation.csv 任何行引用、
            // 也不在 MorphAudioCatalog / EventAudioCatalog / PlaceholderAudioCatalog / RetiredAudioCatalog 白名单并集内的 .wav 立刻报错
            foreach (var kv in onDisk)
            {
                if (!seenKeys.Contains(kv.Key) && !morphSet.Contains(kv.Key) && !eventSet.Contains(kv.Key)
                    && !placeholderSet.Contains(kv.Key) && !retiredSet.Contains(kv.Key))
                {
                    errors.Add($"孤儿音频文件 Sounds/{kv.Key}：未被 skill_presentation.csv 任何行引用（data/Sounds 不得残留无引用 .wav）");
                }
            }

            // 统计口径：wav= 为「表现表引用 ∪ 变身白名单 ∪ 事件白名单 ∪ 零引用占位白名单 ∪ 退役白名单」并集
            var allWavKeys = new HashSet<string>(referenced, StringComparer.OrdinalIgnoreCase);
            foreach (string f in morphFiles) allWavKeys.Add(f);
            foreach (string f in eventFiles) allWavKeys.Add(f);
            foreach (string f in placeholderFiles) allWavKeys.Add(f);
            foreach (string f in retiredFiles) allWavKeys.Add(f);

            // 1.5) anim_spec 动作名白名单（M4 工单 05）：运行时 Animator Trigger 基线缺失 → WARN 跳过（bootstrap 态），
            // 存在 → 注入 AnimTriggerExists 委托，未知 token 由核心跨表规则报 FAIL。
            string animBaselinePath = Path.Combine(repoRoot, "dev", "baselines", "anim_triggers_baseline.json");
            Func<string, bool> animTriggerExists = null;
            if (!File.Exists(animBaselinePath))
            {
                Console.WriteLine("WARN anim_triggers_baseline.json 缺失（bootstrap 态）：跳过 anim_spec 动作名白名单校验。请端内执行 dd_animdump 采集后回填到 dev/baselines/。");
            }
            else
            {
                var animTriggerSet = ReadAnimTriggerSet(animBaselinePath);
                if (animTriggerSet == null)
                {
                    Console.WriteLine("WARN anim_triggers_baseline.json 解析失败：跳过 anim_spec 动作名白名单校验。");
                }
                else
                {
                    animTriggerExists = name => animTriggerSet.Contains(name);
                }
            }

            // 2) 四表 + 跨表规则（UTF-8 无 BOM / LF / 主键 / 外键 / 4 档 / .wav 存在性 / 重名防退化 / 动作名白名单）
            Func<string, bool> wavExists = name => onDisk.ContainsKey(name);
            object options = optionsFull.Invoke(null, new object[] { wavExists, animTriggerExists });
            // 2.1) 2026-12-24 器武魂音效批：表现表新增 19 条 v4-only 主动基行（13 条 W 槽 10~12/槽 10 + 6 条 SHARED_*）。
            // 从随包内置库实测派生「v4 有主动定义但主被动 CSV 无行」的基 ID 闭集，注入校验器（不手写常量，防数据/门禁漂移）。
            string[] extraPresentationIds = DeriveV4OnlyActiveBaseIds(dataDir, raw["active_skill_defs.csv"], raw["passive_skill_defs.csv"], errors);
            if (extraPresentationIds == null) return 1;
            var extraField = optionsType.GetField("ExtraPresentationSkillIds", BindingFlags.Public | BindingFlags.Instance);
            if (extraField == null)
            {
                Console.Error.WriteLine("FAIL Core DLL 的 FourCsvValidatorOptions 缺少 ExtraPresentationSkillIds 字段");
                return 1;
            }
            extraField.SetValue(options, extraPresentationIds);
            object source = sourceFromBytes.Invoke(null, new object[]
            {
                raw["wuhun.csv"], raw["active_skill_defs.csv"], raw["passive_skill_defs.csv"], raw["skill_presentation.csv"]
            });
            object report = validateMethod.Invoke(null, new[] { source, options });
            var reportErrors = (List<string>)errorsField.GetValue(report);
            if (reportErrors != null) errors.AddRange(reportErrors);

            if (errors.Count > 0)
            {
                foreach (var e in errors) Console.Error.WriteLine("FAIL " + e);
                Console.Error.WriteLine($"DATA-V2 FAIL ({errors.Count} 项, wav 引用 {referenced.Count} 个)");
                return 1;
            }

            int animKnown = ReadIntField(reportType, report, "AnimTriggerKnownCount");
            int animUnknown = ReadIntField(reportType, report, "AnimTriggerUnknownCount");
            string animStat = animTriggerExists == null
                ? "anim_triggers=skipped(baseline missing)"
                : $"anim_triggers={animKnown + animUnknown}(known={animKnown}, unknown={animUnknown})";
            Console.WriteLine("DATA-V2 CHECK OK -> wuhun=" + ReadIntField(reportType, report, "WuhunCount")
                + ", active=" + ReadIntField(reportType, report, "ActiveCount")
                + ", passive=" + ReadIntField(reportType, report, "PassiveCount")
                + ", presentation=" + ReadIntField(reportType, report, "PresentationCount")
                + $", wav={allWavKeys.Count}(16-bit PCM verified={verifiedKeys.Count})"
                + $", prefabSound={prefabKeys.Count}"
                + $", morphWav={morphFiles.Length}(16-bit PCM verified={morphPcmOk})"
                + $", eventWav={eventFiles.Length}(16-bit PCM verified={eventPcmOk})"
                + ", " + animStat);
            return 0;
        }

        private static MethodInfo FindStaticMethod2(Type type, string name, Type parameterType1, Type parameterType2)
        {
            foreach (var m in type.GetMethods(BindingFlags.Public | BindingFlags.Static))
            {
                if (!string.Equals(m.Name, name, StringComparison.Ordinal)) continue;
                var ps = m.GetParameters();
                if (ps.Length == 2 && ps[0].ParameterType == parameterType1 && ps[1].ParameterType == parameterType2) return m;
            }
            return null;
        }

        private static int ReadIntField(Type reportType, object report, string fieldName)
        {
            var field = reportType.GetField(fieldName, BindingFlags.Public | BindingFlags.Instance);
            if (field == null) return -1;
            object value = field.GetValue(report);
            return value is int ? (int)value : -1;
        }

        // ============================================================================================
        // check-table-whitelist：四表白名单四方互审（M3 工单 09）+ 内置库第二清单互审（波 0 · S1b）
        // 以 Core 真源 `CoreTableCatalog.CoreTableFiles` 为基准，核对源码转发、构建/门禁脚本引用
        // 与端内回归指纹断言字符串，任一处顺序或集合漂移立即失败。
        // ============================================================================================

        /// <summary>`check-table-whitelist &lt;repoRoot&gt; &lt;coreDllPath&gt;`。</summary>
        private static int CheckTableWhitelist(string[] args)
        {
            var positional = args.Skip(1).Where(a => !a.StartsWith("--", StringComparison.Ordinal)).ToArray();
            if (positional.Length < 2)
            {
                Console.Error.WriteLine("Usage: GateTool check-table-whitelist <repoRoot> <coreDllPath>");
                return 2;
            }
            return CheckTableWhitelist(positional[0], positional[1]);
        }

        private static int CheckTableWhitelist(string repoRoot, string coreDllPath)
        {
            string[] truth = ReadCoreTableCatalog(coreDllPath);
            if (truth == null) return 1;
            Console.WriteLine($"TABLE-WHITELIST TRUTH -> [{string.Join(", ", truth)}]");

            string[] iconTruth = ReadIconCatalog(coreDllPath);
            if (iconTruth == null) return 1;
            Console.WriteLine($"ICON-WHITELIST TRUTH -> [{string.Join(", ", iconTruth)}]");

            string[] vfxTruth = ReadVfxCatalog(coreDllPath);
            if (vfxTruth == null) return 1;
            Console.WriteLine($"VFX-WHITELIST TRUTH -> [{string.Join(", ", vfxTruth)}]");

            // 全面工坊化波 0 · S1b：内置技能库第二清单（`Data/` 下非 CSV 的随包只读资产）。
            // 与四表**分开读、分开校**：四表必须恰 4 张 CSV，内置库是另一条口径（不进四表、但进 Gate e 必含清单）。
            string[] builtinTruth = ReadBuiltinLibraryCatalog(coreDllPath);
            if (builtinTruth == null) return 1;
            Console.WriteLine($"BUILTIN-LIBRARY TRUTH -> [{string.Join(", ", builtinTruth)}]");

            var failures = new List<string>();

            // 1) 源码真源必须与编译后 Core DLL 完全一致（顺序 + 集合）
            string catalogPath = Path.Combine(repoRoot, "src", "Core", "CoreTableCatalog.cs");
            if (!File.Exists(catalogPath))
            {
                failures.Add("缺少唯一真源文件 src/Core/CoreTableCatalog.cs");
            }
            else
            {
                var srcNames = ExtractQuotedNames(File.ReadAllText(catalogPath, Encoding.UTF8));
                if (!SameSequence(truth, srcNames))
                {
                    failures.Add("src/Core/CoreTableCatalog.cs 源码清单与 DLL 不一致: src=[" + string.Join(",", srcNames) + "]");
                }
            }

            // 2) DataPaths.cs 必须原样转发（不得再手写数组）
            string dataPathsPath = Path.Combine(repoRoot, "src", "DataPaths.cs");
            if (!File.Exists(dataPathsPath))
            {
                failures.Add("缺少 src/DataPaths.cs");
            }
            else
            {
                string dataPathsText = File.ReadAllText(dataPathsPath, Encoding.UTF8);
                if (!Regex.IsMatch(dataPathsText, @"CoreTableFiles\s*=\s*CoreTableCatalog\.CoreTableFiles"))
                {
                    failures.Add("src/DataPaths.cs 未转发 CoreTableCatalog.CoreTableFiles（必须写 public static readonly string[] CoreTableFiles = CoreTableCatalog.CoreTableFiles;）");
                }
            }

            // 3) FourCsvValidator.cs 默认文件名必须消费真源
            string validatorPath = Path.Combine(repoRoot, "src", "Core", "FourCsvValidator.cs");
            if (!File.Exists(validatorPath))
            {
                failures.Add("缺少 src/Core/FourCsvValidator.cs");
            }
            else if (!File.ReadAllText(validatorPath, Encoding.UTF8).Contains("CoreTableCatalog.CoreTableFiles", StringComparison.Ordinal))
            {
                failures.Add("src/Core/FourCsvValidator.cs 的 FourCsvSourceData 默认文件名未消费 CoreTableCatalog.CoreTableFiles");
            }

            // 4) dev/build.ps1 与 dev/check.ps1：必须从 CoreTableCatalog.cs 解析清单（禁止手写白名单数组）
            CheckScriptConsumesCatalog(Path.Combine(repoRoot, "dev", "build.ps1"), "dev/build.ps1", "csvFiles", failures);
            CheckScriptConsumesCatalog(Path.Combine(repoRoot, "dev", "check.ps1"), "dev/check.ps1", "dataNames", failures);

            // 5) dev/regression.ps1 的 `[Coop] fingerprint inputs=[...]` 断言字符串必须与真源顺序 + 集合完全一致。
            //    全面工坊化波 0 · S5a（规格 §7.3 第 3 条）：指纹清单自本片起 = 四张核心 CSV **+ 内置库 JSON**
            //    （内置库参与 SHA-256 后，幂等回归的启动日志断言也必须逐位跟上，否则端内先红）。
            var fingerprintTruth = truth.Concat(builtinTruth).ToArray();
            string regressionPath = Path.Combine(repoRoot, "dev", "regression.ps1");
            if (!File.Exists(regressionPath))
            {
                failures.Add("缺少 dev/regression.ps1");
            }
            else
            {
                var fpMatch = Regex.Match(File.ReadAllText(regressionPath, Encoding.UTF8), @"fingerprint inputs=\[(?<inputs>[^\]]*)\]");
                if (!fpMatch.Success)
                {
                    failures.Add("dev/regression.ps1 缺少 '[Coop] fingerprint inputs=[...]' 断言字符串");
                }
                else
                {
                    var asserted = fpMatch.Groups["inputs"].Value.Split(',').Select(s => s.Trim()).Where(s => s.Length > 0).ToArray();
                    if (!SameSequence(fingerprintTruth, asserted))
                    {
                        failures.Add("dev/regression.ps1 指纹断言输入清单与真源（四表 + 内置库）不一致: asserted=[" + string.Join(",", asserted) + "] expected=[" + string.Join(",", fingerprintTruth) + "]");
                    }
                }
            }

            // 6) 指纹单测必须消费真源（禁止手写四表数组，也禁止手写内置库文件名）
            string handshakeTestsPath = Path.Combine(repoRoot, "tests", "HandshakeValidatorTests.cs");
            if (!File.Exists(handshakeTestsPath))
            {
                failures.Add("缺少 tests/HandshakeValidatorTests.cs");
            }
            else
            {
                string hsText = File.ReadAllText(handshakeTestsPath, Encoding.UTF8);
                if (!hsText.Contains("CoreTableCatalog.CoreTableFiles", StringComparison.Ordinal))
                {
                    failures.Add("tests/HandshakeValidatorTests.cs 未消费 CoreTableCatalog.CoreTableFiles（仍手写四表清单）");
                }
                if (Regex.IsMatch(hsText, @"new\[\]\s*\{\s*""wuhun\.csv"""))
                {
                    failures.Add("tests/HandshakeValidatorTests.cs 仍存在手写四表数组");
                }
                // 本片新增：内置库那边同样只能走真源（手写文件名就是第二套清单，且会让 GateTool 第 5 项
                // 与源码锁 L1 的双向互审失去意义）。
                if (!hsText.Contains("CoreTableCatalog.BuiltinLibraryFiles", StringComparison.Ordinal))
                {
                    failures.Add("tests/HandshakeValidatorTests.cs 未消费 CoreTableCatalog.BuiltinLibraryFiles（内置库未进指纹单测）");
                }
                foreach (string builtinName in builtinTruth)
                {
                    if (hsText.Contains("\"" + builtinName + "\"", StringComparison.Ordinal))
                    {
                        failures.Add("tests/HandshakeValidatorTests.cs 手写内置库文件名 \"" + builtinName + "\"（必须消费 CoreTableCatalog.BuiltinLibraryFiles）");
                    }
                }
            }

            // 7) docs/技能定制表.md §三可用动作清单 ↔ 运行时 Animator Trigger 基线（M4 工单 05）。
            // 基线缺失 → WARN 跳过（bootstrap 态）；存在 → 文档每个纯 Trigger 名必须命中基线，否则文档漂移即 FAIL。
            int animDocCount = 0;
            int animDocMissing = 0;
            string animBaselinePath = Path.Combine(repoRoot, "dev", "baselines", "anim_triggers_baseline.json");
            if (!File.Exists(animBaselinePath))
            {
                Console.WriteLine("WARN anim_triggers_baseline.json 缺失（bootstrap 态）：跳过文档 §三清单 ↔ 运行时基线核对。请端内执行 dd_animdump 采集后回填。");
            }
            else
            {
                var animTriggerSet = ReadAnimTriggerSet(animBaselinePath);
                if (animTriggerSet == null)
                {
                    Console.WriteLine("WARN anim_triggers_baseline.json 解析失败：跳过文档 §三清单核对。");
                }
                else
                {
                    foreach (string name in ExtractDocTriggerNames(Path.Combine(repoRoot, "docs", "技能定制表.md")))
                    {
                        animDocCount++;
                        if (!animTriggerSet.Contains(name))
                        {
                            animDocMissing++;
                            failures.Add("docs/技能定制表.md §三动作名 '" + name + "' 不存在于运行时 Animator Trigger 基线（文档漂移，请复核或重新 dd_animdump 采集）");
                        }
                    }
                }
            }

            // 8) M4 工单 09：自绘图标清单互审（键数以 Core 真源 `IconCatalog.IconKeys` 为准）。以该真源为基准，
            // 核对源码清单、build.ps1 / check.ps1 均从 IconCatalog.cs 解析（禁止手写白名单数组）。
            string iconCatalogPath = Path.Combine(repoRoot, "src", "Core", "IconCatalog.cs");
            if (!File.Exists(iconCatalogPath))
            {
                failures.Add("缺少唯一真源文件 src/Core/IconCatalog.cs");
            }
            else
            {
                var iconSrcNames = ExtractIconKeys(File.ReadAllText(iconCatalogPath, Encoding.UTF8));
                if (!SameSequence(iconTruth, iconSrcNames))
                {
                    failures.Add("src/Core/IconCatalog.cs 源码清单与 DLL 不一致: src=[" + string.Join(",", iconSrcNames) + "]");
                }
            }

            CheckScriptConsumesIconCatalog(Path.Combine(repoRoot, "dev", "build.ps1"), "dev/build.ps1", "iconKeys", failures);
            CheckScriptConsumesIconCatalog(Path.Combine(repoRoot, "dev", "check.ps1"), "dev/check.ps1", "iconKeys", failures);

            // 9) 全面工坊化波 0 · S1b：内置技能库第二清单互审 + 文件本身「存在 + 结构可解析 + skills 数组合法」。
            //    防三件事：① 第二份文件名清单（D1 裁决要求唯一真源）；② 打包/门禁脚本漏拷或漏校；
            //    ③ 随包 json 根本不是可被运行期接受的库（宁可打包期红，不要端内 LogError 后技能整批消失）。
            CheckBuiltinLibraryWhitelist(repoRoot, coreDllPath, builtinTruth, failures);

            // 10) 旋转法阵随包素材清单互审（data/Vfx 14 键 = 常驻 8：骨架 3 + 元素徽章 5；瞬时纹样 2：skeleton_line/skeleton_cone；元素纹层 4：element_fire/frost/lightning/poison；键数跟 VfxCatalog.ExpectedKeyCount 同源）。
            //     以 Core 真源 `VfxCatalog.VfxKeys` 为基准：源码清单与 DLL 逐序一致、build.ps1 / check.ps1 均从
            //     VfxCatalog.cs 解析（禁止手写白名单数组）、data/Vfx 目录与键集双向一致（少图/游离图均 FAIL）。
            string vfxCatalogPath = Path.Combine(repoRoot, "src", "Core", "VfxCatalog.cs");
            if (!File.Exists(vfxCatalogPath))
            {
                failures.Add("缺少唯一真源文件 src/Core/VfxCatalog.cs");
            }
            else
            {
                var vfxSrcNames = ExtractVfxKeys(File.ReadAllText(vfxCatalogPath, Encoding.UTF8));
                if (!SameSequence(vfxTruth, vfxSrcNames))
                {
                    failures.Add("src/Core/VfxCatalog.cs 源码清单与 DLL 不一致: src=[" + string.Join(",", vfxSrcNames) + "]");
                }
            }

            CheckScriptConsumesVfxCatalog(Path.Combine(repoRoot, "dev", "build.ps1"), "dev/build.ps1", "vfxKeys", failures);
            CheckScriptConsumesVfxCatalog(Path.Combine(repoRoot, "dev", "check.ps1"), "dev/check.ps1", "vfxKeys", failures);

            string vfxDir = Path.Combine(repoRoot, "data", "Vfx");
            if (!Directory.Exists(vfxDir))
            {
                failures.Add("缺少法阵素材目录 data/Vfx");
            }
            else
            {
                foreach (string key in vfxTruth)
                {
                    if (!File.Exists(Path.Combine(vfxDir, key + ".png")))
                    {
                        failures.Add("缺少法阵素材文件 data/Vfx/" + key + ".png");
                    }
                }
                string[] vfxPngs = Directory.GetFiles(vfxDir, "*.png");
                if (vfxPngs.Length != vfxTruth.Length)
                {
                    failures.Add("data/Vfx 下 png 张数 (" + vfxPngs.Length + ") 与 VfxCatalog.VfxKeys 键数 (" + vfxTruth.Length + ") 不一致");
                }
                foreach (string p in vfxPngs)
                {
                    string name = Path.GetFileNameWithoutExtension(p);
                    bool known = false;
                    foreach (string key in vfxTruth)
                    {
                        if (string.Equals(key, name, StringComparison.Ordinal)) { known = true; break; }
                    }
                    if (!known) failures.Add("data/Vfx 存在清单外游离 png: " + Path.GetFileName(p));
                }
            }

            if (failures.Count > 0)
            {
                foreach (string f in failures) Console.Error.WriteLine("FAIL " + f);
                Console.Error.WriteLine($"TABLE-WHITELIST FAIL ({failures.Count} 项漂移)");
                return 1;
            }

            Console.WriteLine($"TABLE-WHITELIST OK -> 四表白名单与 CoreTableCatalog.CoreTableFiles 顺序/集合完全一致（{truth.Length} 张）；icons={iconTruth.Length} 键与 IconCatalog.IconKeys 顺序/集合完全一致；vfx={vfxTruth.Length} 键与 VfxCatalog.VfxKeys 顺序/集合完全一致且 data/Vfx 双向一致；builtin={builtinTruth.Length} 个与 CoreTableCatalog.BuiltinLibraryFiles 一致且随包文件结构/版本/skills 数组可接受；fingerprint-inputs={fingerprintTruth.Length}（四表 + 内置库）；anim-doc={animDocCount}(missing={animDocMissing})");
            return 0;
        }

        // ============================================================================================
        // 全面工坊化波 0 · S1b：内置技能库第二清单互审（`check-table-whitelist` 第 9 项）
        // 形制对照既有八项：DLL 真源 → 源码字面 → 宿主转发（DataPaths）→ 打包/门禁脚本消费 → 随包文件本身。
        // 为什么单独一项而不是塞进四表那几项：四表口径必须恰 4 张 CSV（少一张/多一张各是另一回事），
        // 内置库是「非 CSV 随包资产」的独立清单（D1 裁决），两类漂移的根因不同，合并检查会互相污染报错。
        // ============================================================================================
        private static void CheckBuiltinLibraryWhitelist(string repoRoot, string coreDllPath, string[] truth, List<string> failures)
        {
            // 9-a) 源码真源必须与编译后 Core DLL 完全一致（顺序 + 集合）。
            string catalogPath = Path.Combine(repoRoot, "src", "Core", "CoreTableCatalog.cs");
            if (!File.Exists(catalogPath))
            {
                failures.Add("缺少唯一真源文件 src/Core/CoreTableCatalog.cs（内置库第二清单）");
            }
            else
            {
                var srcNames = ExtractBuiltinLibraryFiles(File.ReadAllText(catalogPath, Encoding.UTF8));
                if (!SameSequence(truth, srcNames))
                {
                    failures.Add("src/Core/CoreTableCatalog.cs 的 BuiltinLibraryFiles 与 DLL 不一致: src=[" + string.Join(",", srcNames) + "]");
                }
            }

            // 9-b) 宿主必须原样转发（不得再写一份清单/文件名）。
            string dataPathsPath = Path.Combine(repoRoot, "src", "DataPaths.cs");
            if (!File.Exists(dataPathsPath))
            {
                failures.Add("缺少 src/DataPaths.cs（内置库清单转发面）");
            }
            else if (!Regex.IsMatch(File.ReadAllText(dataPathsPath, Encoding.UTF8), @"BuiltinLibraryFiles\s*=\s*CoreTableCatalog\.BuiltinLibraryFiles"))
            {
                failures.Add("src/DataPaths.cs 未转发 CoreTableCatalog.BuiltinLibraryFiles（必须写 public static readonly string[] BuiltinLibraryFiles = CoreTableCatalog.BuiltinLibraryFiles;）");
            }

            // 9-c) 打包（build.ps1）与打包门（check.ps1）都从真源解析，禁手写文件名（D1：硬编码文件名 = 破「禁手写白名单」）。
            CheckScriptConsumesBuiltinCatalog(Path.Combine(repoRoot, "dev", "build.ps1"), "dev/build.ps1", failures);
            CheckScriptConsumesBuiltinCatalog(Path.Combine(repoRoot, "dev", "check.ps1"), "dev/check.ps1", failures);

            // 9-d) 随包文件本身：存在 + 结构可解析 + skills 数组合法（且必须被运行期准入函数接受）。
            // 为什么连「运行期准入」一并校：运行期对内置库是「拒载该条 / 整份降级 + LogError」的宽容口径，
            // 单靠它会把坏资产放出门；打包期硬拦才是正确层位（规格 §6.4「别只靠运行期」同因）。
            Type baselineFileType = null;
            MethodInfo tryParse = null;
            int currentVersion = 0;
            try
            {
                Assembly coreAsm = Assembly.LoadFrom(coreDllPath);
                baselineFileType = coreAsm.GetType("DouluoDalu.SkillBaselineFile");
                if (baselineFileType == null)
                {
                    failures.Add("Core DLL 缺少类型 DouluoDalu.SkillBaselineFile（内置库编解码，波 0 · S1a）");
                }
                else
                {
                    var versionField = baselineFileType.GetField("CurrentVersion", BindingFlags.Public | BindingFlags.Static);
                    if (versionField == null)
                    {
                        failures.Add("DouluoDalu.SkillBaselineFile 缺少 public const CurrentVersion（库版本上限单源）");
                    }
                    else
                    {
                        object raw = versionField.IsLiteral ? versionField.GetRawConstantValue() : versionField.GetValue(null);
                        if (raw is int) currentVersion = (int)raw;
                        else failures.Add("SkillBaselineFile.CurrentVersion 不是 int（反射取值=" + (raw == null ? "null" : raw.GetType().Name) + "）");
                    }
                    tryParse = baselineFileType.GetMethod("TryParse", BindingFlags.Public | BindingFlags.Static);
                    if (tryParse == null)
                    {
                        failures.Add("DouluoDalu.SkillBaselineFile 缺少 public static TryParse(string, out List<SkillDefV3>, out string)");
                    }
                }
            }
            catch (Exception e)
            {
                failures.Add("加载 Core DLL 反射内置库编解码失败: " + e.Message);
            }

            string dataDir = Path.Combine(repoRoot, "data");
            foreach (string name in truth)
            {
                string label = "data/" + name;
                string filePath = Path.Combine(dataDir, name);
                if (!File.Exists(filePath))
                {
                    failures.Add("内置技能库文件缺失（随包资产不在 data/ 下，端内会 LogError 并整批丢技能）: " + label);
                    continue;
                }

                string json;
                try
                {
                    json = File.ReadAllText(filePath, Encoding.UTF8);
                }
                catch (Exception e)
                {
                    failures.Add("内置技能库文件读取失败: " + label + " -> " + e.Message);
                    continue;
                }

                // ① 结构：顶层对象 + skills 必须是数组且成员皆为对象 + version（若有）是整数且不高于当前支持版本。
                //    （缺 skills 键时运行期 codec 仍会「成功返回空库」，所以这条必须显式断言，不能只靠 TryParse。）
                try
                {
                    using (var doc = JsonDocument.Parse(json))
                    {
                        JsonElement root = doc.RootElement;
                        if (root.ValueKind != JsonValueKind.Object)
                        {
                            failures.Add(label + " 顶层不是 JSON 对象（内置库格式必须与用户库同源：{\"skills\":[...],\"version\":N}）");
                        }
                        else
                        {
                            JsonElement skills;
                            if (!root.TryGetProperty("skills", out skills))
                            {
                                failures.Add(label + " 缺少 skills 键（运行期会当成空库，静默丢技能）");
                            }
                            else if (skills.ValueKind != JsonValueKind.Array)
                            {
                                failures.Add(label + " 的 skills 不是数组（实为 " + skills.ValueKind + "）");
                            }
                            else
                            {
                                int index = 0;
                                foreach (JsonElement item in skills.EnumerateArray())
                                {
                                    if (item.ValueKind != JsonValueKind.Object)
                                    {
                                        failures.Add(label + " skills[" + index + "] 不是对象（实为 " + item.ValueKind + "）");
                                        break;
                                    }
                                    index++;
                                }
                            }

                            JsonElement versionElement;
                            if (root.TryGetProperty("version", out versionElement))
                            {
                                int declared;
                                if (versionElement.ValueKind != JsonValueKind.Number || !versionElement.TryGetInt32(out declared))
                                {
                                    failures.Add(label + " 的 version 不是整数（实为 " + versionElement.ValueKind + "）");
                                }
                                else if (currentVersion > 0 && declared > currentVersion)
                                {
                                    failures.Add(label + " 声明 version=" + declared + " 高于当前支持版本 " + currentVersion);
                                }
                            }
                        }
                    }
                }
                catch (JsonException e)
                {
                    failures.Add(label + " JSON 解析失败: " + e.Message);
                }

                // ② 运行期准入（**同一份函数**，禁止在 GateTool 另写一套定义级判据）。
                if (tryParse != null)
                {
                    try
                    {
                        object[] argv = new object[] { json, null, null };
                        bool ok = (bool)tryParse.Invoke(null, argv);
                        if (!ok)
                        {
                            string reason = argv[2] as string;
                            failures.Add(label + " 被运行期准入拒收（SkillBaselineFile.TryParse）: " + (string.IsNullOrEmpty(reason) ? "(无错误文案)" : reason));
                        }
                    }
                    catch (Exception e)
                    {
                        Exception inner = e.InnerException ?? e;
                        failures.Add(label + " 运行时准入调用异常: " + inner.Message);
                    }
                }
            }
        }

        private static void CheckScriptConsumesBuiltinCatalog(string scriptPath, string label, List<string> failures)
        {
            if (!File.Exists(scriptPath))
            {
                failures.Add("缺少 " + label);
                return;
            }
            string text = File.ReadAllText(scriptPath, Encoding.UTF8);
            if (!text.Contains("CoreTableCatalog.cs", StringComparison.Ordinal))
            {
                failures.Add(label + " 未从 src/Core/CoreTableCatalog.cs 解析内置库清单（禁止手写文件名）");
            }
            if (!Regex.IsMatch(text, @"function\s+Get-BuiltinLibraryFiles"))
            {
                failures.Add(label + " 缺少 Get-BuiltinLibraryFiles 函数（照 Get-CoreTableFiles 形制：解析 + 断言不是 1 个）");
            }
            if (!Regex.IsMatch(text, @"\$\w+\s*=\s*Get-BuiltinLibraryFiles"))
            {
                failures.Add(label + " 未调用 Get-BuiltinLibraryFiles 取内置库清单");
            }
            if (Regex.IsMatch(text, @"[""']skill_baseline_v4\.json[""']"))
            {
                failures.Add(label + " 仍手写内置库文件名（必须改为解析 CoreTableCatalog.cs 的 BuiltinLibraryFiles）");
            }
        }

        // 全面工坊化波 0 · S1b：读取 Core 真源 `CoreTableCatalog.BuiltinLibraryFiles`（内置库第二清单）。
        private static string[] ReadBuiltinLibraryCatalog(string coreDllPath)
        {
            if (!File.Exists(coreDllPath))
            {
                Console.Error.WriteLine("FAIL Missing Core DLL: " + coreDllPath);
                return null;
            }
            Assembly coreAsm;
            try
            {
                coreAsm = Assembly.LoadFrom(coreDllPath);
            }
            catch (Exception e)
            {
                Console.Error.WriteLine("FAIL 加载 Core DLL 失败: " + e.Message);
                return null;
            }
            return ReadBuiltinLibraryCatalog(coreAsm);
        }

        private static string[] ReadBuiltinLibraryCatalog(Assembly coreAsm)
        {
            try
            {
                Type catalogType = coreAsm.GetType("DouluoDalu.CoreTableCatalog");
                if (catalogType == null)
                {
                    Console.Error.WriteLine("FAIL Core DLL 缺少类型 DouluoDalu.CoreTableCatalog");
                    return null;
                }
                var field = catalogType.GetField("BuiltinLibraryFiles", BindingFlags.Public | BindingFlags.Static);
                if (field == null)
                {
                    Console.Error.WriteLine("FAIL DouluoDalu.CoreTableCatalog 缺少 public static BuiltinLibraryFiles 字段（波 0 · S1a）");
                    return null;
                }
                var value = field.GetValue(null) as string[];
                if (value == null || value.Length == 0)
                {
                    Console.Error.WriteLine("FAIL CoreTableCatalog.BuiltinLibraryFiles 为空或类型不是 string[]");
                    return null;
                }
                return value;
            }
            catch (Exception e)
            {
                Console.Error.WriteLine("FAIL 反射读取 CoreTableCatalog.BuiltinLibraryFiles 失败: " + e.Message);
                return null;
            }
        }

        private static string[] ReadCoreTableCatalog(string coreDllPath)
        {
            if (!File.Exists(coreDllPath))
            {
                Console.Error.WriteLine("FAIL Missing Core DLL: " + coreDllPath);
                return null;
            }
            Assembly coreAsm;
            try
            {
                coreAsm = Assembly.LoadFrom(coreDllPath);
            }
            catch (Exception e)
            {
                Console.Error.WriteLine("FAIL 加载 Core DLL 失败: " + e.Message);
                return null;
            }
            return ReadCoreTableCatalog(coreAsm);
        }

        private static string[] ReadCoreTableCatalog(Assembly coreAsm)
        {
            try
            {
                Type catalogType = coreAsm.GetType("DouluoDalu.CoreTableCatalog");
                if (catalogType == null)
                {
                    Console.Error.WriteLine("FAIL Core DLL 缺少类型 DouluoDalu.CoreTableCatalog");
                    return null;
                }
                var field = catalogType.GetField("CoreTableFiles", BindingFlags.Public | BindingFlags.Static);
                if (field == null)
                {
                    Console.Error.WriteLine("FAIL DouluoDalu.CoreTableCatalog 缺少 public static CoreTableFiles 字段");
                    return null;
                }
                var value = field.GetValue(null) as string[];
                if (value == null || value.Length == 0)
                {
                    Console.Error.WriteLine("FAIL CoreTableCatalog.CoreTableFiles 为空或类型不是 string[]");
                    return null;
                }
                return value;
            }
            catch (Exception e)
            {
                Console.Error.WriteLine("FAIL 反射读取 CoreTableCatalog.CoreTableFiles 失败: " + e.Message);
                return null;
            }
        }

        private static string[] ReadVfxCatalog(string coreDllPath)
        {
            if (!File.Exists(coreDllPath))
            {
                Console.Error.WriteLine("FAIL Missing Core DLL: " + coreDllPath);
                return null;
            }
            Assembly coreAsm;
            try
            {
                coreAsm = Assembly.LoadFrom(coreDllPath);
            }
            catch (Exception e)
            {
                Console.Error.WriteLine("FAIL 加载 Core DLL 失败: " + e.Message);
                return null;
            }
            return ReadVfxCatalog(coreAsm);
        }

        private static string[] ReadVfxCatalog(Assembly coreAsm)
        {
            try
            {
                Type catalogType = coreAsm.GetType("DouluoDalu.VfxCatalog");
                if (catalogType == null)
                {
                    Console.Error.WriteLine("FAIL Core DLL 缺少类型 DouluoDalu.VfxCatalog");
                    return null;
                }
                var field = catalogType.GetField("VfxKeys", BindingFlags.Public | BindingFlags.Static);
                if (field == null)
                {
                    Console.Error.WriteLine("FAIL DouluoDalu.VfxCatalog 缺少 public static VfxKeys 字段");
                    return null;
                }
                var value = field.GetValue(null) as string[];
                if (value == null || value.Length == 0)
                {
                    Console.Error.WriteLine("FAIL VfxCatalog.VfxKeys 为空或类型不是 string[]");
                    return null;
                }
                // Slice 13：键数硬断言改从 VfxCatalog.ExpectedKeyCount 同源核对（不写第二份硬编码数字）。
                var expectedField = catalogType.GetField("ExpectedKeyCount", BindingFlags.Public | BindingFlags.Static);
                if (expectedField == null || !expectedField.IsLiteral)
                {
                    Console.Error.WriteLine("FAIL DouluoDalu.VfxCatalog 缺少 public const int ExpectedKeyCount");
                    return null;
                }
                int expectedCount = Convert.ToInt32(expectedField.GetRawConstantValue());
                if (value.Length != expectedCount)
                {
                    Console.Error.WriteLine("FAIL VfxCatalog.VfxKeys 长度(" + value.Length + ") != ExpectedKeyCount(" + expectedCount + ")");
                    return null;
                }
                return value;
            }
            catch (Exception e)
            {
                Console.Error.WriteLine("FAIL 反射读取 VfxCatalog.VfxKeys 失败: " + e.Message);
                return null;
            }
        }

        private static string[] ReadIconCatalog(string coreDllPath)
        {
            if (!File.Exists(coreDllPath))
            {
                Console.Error.WriteLine("FAIL Missing Core DLL: " + coreDllPath);
                return null;
            }
            Assembly coreAsm;
            try
            {
                coreAsm = Assembly.LoadFrom(coreDllPath);
            }
            catch (Exception e)
            {
                Console.Error.WriteLine("FAIL 加载 Core DLL 失败: " + e.Message);
                return null;
            }
            return ReadIconCatalog(coreAsm);
        }

        private static string[] ReadIconCatalog(Assembly coreAsm)
        {
            try
            {
                Type catalogType = coreAsm.GetType("DouluoDalu.IconCatalog");
                if (catalogType == null)
                {
                    Console.Error.WriteLine("FAIL Core DLL 缺少类型 DouluoDalu.IconCatalog");
                    return null;
                }
                var field = catalogType.GetField("IconKeys", BindingFlags.Public | BindingFlags.Static);
                if (field == null)
                {
                    Console.Error.WriteLine("FAIL DouluoDalu.IconCatalog 缺少 public static IconKeys 字段");
                    return null;
                }
                var value = field.GetValue(null) as string[];
                if (value == null || value.Length == 0)
                {
                    Console.Error.WriteLine("FAIL IconCatalog.IconKeys 为空或类型不是 string[]");
                    return null;
                }
                return value;
            }
            catch (Exception e)
            {
                Console.Error.WriteLine("FAIL 反射读取 IconCatalog.IconKeys 失败: " + e.Message);
                return null;
            }
        }

        // 以 Core 真源 `EventAudioCatalog.EventSoundFiles` 为基准读取非技能事件音效白名单（2026-12-19 升级音效）
        private static string[] ReadEventAudioCatalog(Assembly coreAsm)
        {
            try
            {
                Type catalogType = coreAsm.GetType("DouluoDalu.EventAudioCatalog");
                if (catalogType == null)
                {
                    Console.Error.WriteLine("FAIL Core DLL 缺少类型 DouluoDalu.EventAudioCatalog");
                    return null;
                }
                var field = catalogType.GetField("EventSoundFiles", BindingFlags.Public | BindingFlags.Static);
                if (field == null)
                {
                    Console.Error.WriteLine("FAIL DouluoDalu.EventAudioCatalog 缺少 public static EventSoundFiles 字段");
                    return null;
                }
                var value = field.GetValue(null) as string[];
                if (value == null || value.Length == 0)
                {
                    Console.Error.WriteLine("FAIL EventAudioCatalog.EventSoundFiles 为空或类型不是 string[]");
                    return null;
                }
                return value;
            }
            catch (Exception e)
            {
                Console.Error.WriteLine("FAIL 反射读取 EventAudioCatalog.EventSoundFiles 失败: " + e.Message);
                return null;
            }
        }

        // 2026-12-24 器武魂音效批：从随包内置库 `data/skill_baseline_v4.json` 实测派生「v4 有主动定义但主被动 CSV 无行」的基 ID 闭集。
        // 口径与 Core `SkillIdFormat.StripVariantSuffix` 一致（去掉末尾连续小写字母变体后缀）；`type!=active` 不计。
        // 解析失败/文件缺失 → 返回 null（调用方直接 fail，不静默降级成空集）。
        private static string[] DeriveV4OnlyActiveBaseIds(string dataDir, byte[] activeCsv, byte[] passiveCsv, List<string> errors)
        {
            string v4Path = Path.Combine(dataDir, "skill_baseline_v4.json");
            if (!File.Exists(v4Path))
            {
                errors.Add($"缺少随包内置库 {v4Path}（无法派生 v4-only 主动基 ID 闭集）");
                return null;
            }
            var owned = new HashSet<string>(StringComparer.Ordinal);
            foreach (byte[] csv in new[] { activeCsv, passiveCsv })
            {
                foreach (string line in SplitLines(Encoding.UTF8.GetString(csv)))
                {
                    if (line.Length == 0) continue;
                    int bar = line.IndexOf('|');
                    string id = (bar > 0 ? line.Substring(0, bar) : line).Trim();
                    if (id.Length == 0 || string.Equals(id, "skill_id", StringComparison.Ordinal)) continue;
                    owned.Add(id);
                }
            }
            var extra = new HashSet<string>(StringComparer.Ordinal);
            try
            {
                using (JsonDocument doc = JsonDocument.Parse(File.ReadAllText(v4Path, Encoding.UTF8)))
                {
                    if (!doc.RootElement.TryGetProperty("skills", out JsonElement skills) || skills.ValueKind != JsonValueKind.Array)
                    {
                        errors.Add("skill_baseline_v4.json 缺 skills 数组（无法派生 v4-only 主动基 ID 闭集）");
                        return null;
                    }
                    foreach (JsonElement el in skills.EnumerateArray())
                    {
                        if (!el.TryGetProperty("type", out JsonElement typeEl) || typeEl.ValueKind != JsonValueKind.String) continue;
                        if (!string.Equals(typeEl.GetString(), "active", StringComparison.Ordinal)) continue;
                        if (!el.TryGetProperty("skill_id", out JsonElement idEl) || idEl.ValueKind != JsonValueKind.String) continue;
                        string baseId = Regex.Replace(idEl.GetString() ?? "", "[a-z]+$", "");
                        if (baseId.Length == 0 || owned.Contains(baseId)) continue;
                        extra.Add(baseId);
                    }
                }
            }
            catch (Exception e)
            {
                errors.Add("skill_baseline_v4.json 解析失败（无法派生 v4-only 主动基 ID 闭集）: " + e.Message);
                return null;
            }
            var list = new List<string>(extra);
            list.Sort(StringComparer.Ordinal);
            return list.ToArray();
        }

        // 以 Core 真源 `RetiredAudioCatalog.RetiredSoundFiles` 为基准读取退役零引用音效白名单（2026-12-24 兽/首領音效批）
        private static string[] ReadRetiredAudioCatalog(Assembly coreAsm)
        {
            try
            {
                Type catalogType = coreAsm.GetType("DouluoDalu.RetiredAudioCatalog");
                if (catalogType == null)
                {
                    Console.Error.WriteLine("FAIL Core DLL 缺少类型 DouluoDalu.RetiredAudioCatalog");
                    return null;
                }
                var field = catalogType.GetField("RetiredSoundFiles", BindingFlags.Public | BindingFlags.Static);
                if (field == null)
                {
                    Console.Error.WriteLine("FAIL DouluoDalu.RetiredAudioCatalog 缺少 public static RetiredSoundFiles 字段");
                    return null;
                }
                var value = field.GetValue(null) as string[];
                if (value == null || value.Length == 0)
                {
                    Console.Error.WriteLine("FAIL RetiredAudioCatalog.RetiredSoundFiles 为空或类型不是 string[]");
                    return null;
                }
                return value;
            }
            catch (Exception e)
            {
                Console.Error.WriteLine("FAIL 反射读取 RetiredAudioCatalog.RetiredSoundFiles 失败: " + e.Message);
                return null;
            }
        }

        // 以 Core 真源 `PlaceholderAudioCatalog.PlaceholderSoundFiles` 为基准读取零引用占位音效白名单（2026-12-24 器武魂音效批）
        private static string[] ReadPlaceholderAudioCatalog(Assembly coreAsm)
        {
            try
            {
                Type catalogType = coreAsm.GetType("DouluoDalu.PlaceholderAudioCatalog");
                if (catalogType == null)
                {
                    Console.Error.WriteLine("FAIL Core DLL 缺少类型 DouluoDalu.PlaceholderAudioCatalog");
                    return null;
                }
                var field = catalogType.GetField("PlaceholderSoundFiles", BindingFlags.Public | BindingFlags.Static);
                if (field == null)
                {
                    Console.Error.WriteLine("FAIL DouluoDalu.PlaceholderAudioCatalog 缺少 public static PlaceholderSoundFiles 字段");
                    return null;
                }
                var value = field.GetValue(null) as string[];
                if (value == null || value.Length == 0)
                {
                    Console.Error.WriteLine("FAIL PlaceholderAudioCatalog.PlaceholderSoundFiles 为空或类型不是 string[]");
                    return null;
                }
                return value;
            }
            catch (Exception e)
            {
                Console.Error.WriteLine("FAIL 反射读取 PlaceholderAudioCatalog.PlaceholderSoundFiles 失败: " + e.Message);
                return null;
            }
        }

        // 以 Core 真源 `MorphAudioCatalog.MorphSoundFiles` 为基准读取非技能变身音效白名单（m4-02 切片 C1）
        private static string[] ReadMorphAudioCatalog(Assembly coreAsm)
        {
            try
            {
                Type catalogType = coreAsm.GetType("DouluoDalu.MorphAudioCatalog");
                if (catalogType == null)
                {
                    Console.Error.WriteLine("FAIL Core DLL 缺少类型 DouluoDalu.MorphAudioCatalog");
                    return null;
                }
                var field = catalogType.GetField("MorphSoundFiles", BindingFlags.Public | BindingFlags.Static);
                if (field == null)
                {
                    Console.Error.WriteLine("FAIL DouluoDalu.MorphAudioCatalog 缺少 public static MorphSoundFiles 字段");
                    return null;
                }
                var value = field.GetValue(null) as string[];
                if (value == null || value.Length == 0)
                {
                    Console.Error.WriteLine("FAIL MorphAudioCatalog.MorphSoundFiles 为空或类型不是 string[]");
                    return null;
                }
                return value;
            }
            catch (Exception e)
            {
                Console.Error.WriteLine("FAIL 反射读取 MorphAudioCatalog.MorphSoundFiles 失败: " + e.Message);
                return null;
            }
        }

        // 读取 dev/baselines/anim_triggers_baseline.json，返回全部 Trigger 参数名（大小写敏感）。解析失败返回 null。
        private static HashSet<string> ReadAnimTriggerSet(string baselinePath)
        {
            try
            {
                var baseline = JsonSerializer.Deserialize<AnimTriggerBaselineFile>(File.ReadAllText(baselinePath, Encoding.UTF8));
                var set = new HashSet<string>(StringComparer.Ordinal);
                if (baseline == null || baseline.Parameters == null) return set;
                foreach (var p in baseline.Parameters)
                {
                    if (p == null || string.IsNullOrEmpty(p.Name)) continue;
                    if (string.Equals(p.Type, "Trigger", StringComparison.OrdinalIgnoreCase)) set.Add(p.Name);
                }
                return set;
            }
            catch (Exception e)
            {
                Console.WriteLine("WARN 读取 anim_triggers_baseline.json 失败: " + e.Message);
                return null;
            }
        }

        // 提取 docs/技能定制表.md §三可用动作清单里的「纯 Trigger 名」token。
        // 带 `(...)` 注解（如 bow_aim(hold) / block(hold bool: blocking)）的是 Bool/持续姿态，不属纯 Trigger 清单，跳过。
        private static List<string> ExtractDocTriggerNames(string mdPath)
        {
            var names = new List<string>();
            if (!File.Exists(mdPath)) return names;
            string text = File.ReadAllText(mdPath, Encoding.UTF8);
            int start = text.IndexOf("## 三、可用动作清单", StringComparison.Ordinal);
            if (start < 0) return names;
            int end = text.IndexOf("## 四", start, StringComparison.Ordinal);
            if (end < 0) end = text.Length;
            string section = text.Substring(start, end - start);
            var tokenRegex = new Regex(@"([a-zA-Z_][a-zA-Z0-9_]*)(?:\(([^)]*)\))?");
            foreach (string line in section.Split('\n'))
            {
                if (line.IndexOf('|') < 0) continue;
                var cells = line.Split('|');
                if (cells.Length < 3) continue;
                string actions = cells[2].Trim();
                if (actions.Length == 0 || actions.StartsWith("可用动作", StringComparison.Ordinal)) continue;
                if (actions.Replace("-", "").Length == 0) continue; // 分隔行 |---|---|
                foreach (Match m in tokenRegex.Matches(actions))
                {
                    if (m.Groups[2].Value.Length > 0) continue; // 带注解的 Bool/持续姿态
                    names.Add(m.Groups[1].Value);
                }
            }
            return names;
        }

        private static List<string> ExtractQuotedNames(string text)
        {
            var list = new List<string>();
            var m = Regex.Match(text, @"CoreTableFiles\s*=\s*\{(?<body>[^}]*)\}");
            if (m.Success)
            {
                foreach (Match q in Regex.Matches(m.Groups["body"].Value, "\"([^\"]+)\""))
                {
                    list.Add(q.Groups[1].Value);
                }
            }
            return list;
        }

        private static List<string> ExtractVfxKeys(string text)
        {
            var list = new List<string>();
            var m = Regex.Match(text, @"VfxKeys\s*=\s*\{(?<body>[^}]*)\}");
            if (m.Success)
            {
                foreach (Match q in Regex.Matches(m.Groups["body"].Value, "\"([^\"]+)\""))
                {
                    list.Add(q.Groups[1].Value);
                }
            }
            return list;
        }

        private static List<string> ExtractIconKeys(string text)
        {
            var list = new List<string>();
            var m = Regex.Match(text, @"IconKeys\s*=\s*\{(?<body>[^}]*)\}");
            if (m.Success)
            {
                foreach (Match q in Regex.Matches(m.Groups["body"].Value, "\"([^\"]+)\""))
                {
                    list.Add(q.Groups[1].Value);
                }
            }
            return list;
        }

        // 全面工坊化波 0 · S1b：从 CoreTableCatalog.cs 源码字面提取内置库第二清单（与四表提取同形制）。
        private static List<string> ExtractBuiltinLibraryFiles(string text)
        {
            var list = new List<string>();
            var m = Regex.Match(text, @"BuiltinLibraryFiles\s*=\s*\{(?<body>[^}]*)\}");
            if (m.Success)
            {
                foreach (Match q in Regex.Matches(m.Groups["body"].Value, "\"([^\"]+)\""))
                {
                    list.Add(q.Groups[1].Value);
                }
            }
            return list;
        }

        private static bool SameSequence(IReadOnlyList<string> a, IReadOnlyList<string> b)
        {
            if (a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++)
            {
                if (!string.Equals(a[i], b[i], StringComparison.Ordinal)) return false;
            }
            return true;
        }

        private static void CheckScriptConsumesCatalog(string scriptPath, string label, string varName, List<string> failures)
        {
            if (!File.Exists(scriptPath))
            {
                failures.Add("缺少 " + label);
                return;
            }
            string text = File.ReadAllText(scriptPath, Encoding.UTF8);
            if (!text.Contains("CoreTableCatalog.cs", StringComparison.Ordinal))
            {
                failures.Add(label + " 未从 src/Core/CoreTableCatalog.cs 解析四表清单（禁止手写白名单数组）");
            }
            if (Regex.IsMatch(text, @"\$" + Regex.Escape(varName) + @"\s*=\s*@\(\s*'wuhun\.csv'"))
            {
                failures.Add(label + " 仍手写 $" + varName + " 白名单数组（必须改为解析 CoreTableCatalog.cs）");
            }
        }

        private static void CheckScriptConsumesIconCatalog(string scriptPath, string label, string varName, List<string> failures)
        {
            if (!File.Exists(scriptPath))
            {
                failures.Add("缺少 " + label);
                return;
            }
            string text = File.ReadAllText(scriptPath, Encoding.UTF8);
            if (!text.Contains("IconCatalog.cs", StringComparison.Ordinal))
            {
                failures.Add(label + " 未从 src/Core/IconCatalog.cs 解析图标键清单（禁止手写白名单数组）");
            }
            if (Regex.IsMatch(text, @"\$" + Regex.Escape(varName) + @"\s*=\s*@\(\s*'bone_head'"))
            {
                failures.Add(label + " 仍手写 $" + varName + " 白名单数组（必须改为解析 IconCatalog.cs）");
            }
        }

        private static void CheckScriptConsumesVfxCatalog(string scriptPath, string label, string varName, List<string> failures)
        {
            if (!File.Exists(scriptPath))
            {
                failures.Add("缺少 " + label);
                return;
            }
            string text = File.ReadAllText(scriptPath, Encoding.UTF8);
            if (!text.Contains("VfxCatalog.cs", StringComparison.Ordinal))
            {
                failures.Add(label + " 未从 src/Core/VfxCatalog.cs 解析法阵素材键清单（禁止手写白名单数组）");
            }
            if (Regex.IsMatch(text, @"\$" + Regex.Escape(varName) + @"\s*=\s*@\(\s*'skeleton_zone'"))
            {
                failures.Add(label + " 仍手写 $" + varName + " 白名单数组（必须改为解析 VfxCatalog.cs）");
            }
        }

        // ============================================================================================
        // gen-schema-pack：M8-18a AI 辅助创作外放包生成/同步校验（产物落点 dev/ai-schema-pack/）
        // ============================================================================================

        /// <summary>`gen-schema-pack &lt;repoRoot&gt; &lt;coreDllPath&gt; [--check]`：
        /// 反射调用 DouluoDalu.SkillSchemaExporter.BuildAllFiles 生成 4 个外放包产物；
        /// `--check` 只逐字节比对不写盘（与 Gate f 的 gen_skill_docs --check 同范式）。</summary>
        private static int GenSchemaPack(string[] args)
        {
            var positional = args.Skip(1).Where(a => !a.StartsWith("--", StringComparison.Ordinal)).ToArray();
            if (positional.Length < 2)
            {
                Console.Error.WriteLine("Usage: GateTool gen-schema-pack <repoRoot> <coreDllPath> [--check]");
                return 2;
            }
            // 未知 `--` 选项必须报错退出（防拼错如 --chek 静默落回写盘模式改写产物）；只认 --check。
            var unknown = args.Skip(1)
                .Where(a => a.StartsWith("--", StringComparison.Ordinal) && !string.Equals(a, "--check", StringComparison.Ordinal))
                .ToArray();
            if (unknown.Length > 0)
            {
                Console.Error.WriteLine("Unknown option(s) for gen-schema-pack: " + string.Join(" ", unknown));
                Console.Error.WriteLine("Usage: GateTool gen-schema-pack <repoRoot> <coreDllPath> [--check]");
                return 2;
            }
            bool check = args.Contains("--check");
            return GenSchemaPack(positional[0], positional[1], check);
        }

        private static int GenSchemaPack(string repoRoot, string coreDllPath, bool check)
        {
            if (!File.Exists(coreDllPath))
            {
                Console.Error.WriteLine("FAIL Missing Core DLL: " + coreDllPath);
                return 1;
            }

            var coreAsm = Assembly.LoadFrom(coreDllPath);
            Type exporterType = coreAsm.GetType("DouluoDalu.SkillSchemaExporter");
            if (exporterType == null)
            {
                Console.Error.WriteLine("FAIL Core DLL 缺少 DouluoDalu.SkillSchemaExporter（需要 M8-18a 外放包生成器）");
                return 1;
            }
            var buildAll = exporterType.GetMethod("BuildAllFiles", BindingFlags.Public | BindingFlags.Static);
            if (buildAll == null || buildAll.ReturnType != typeof(Dictionary<string, string>))
            {
                Console.Error.WriteLine("FAIL SkillSchemaExporter.BuildAllFiles 签名不符（期望 static Dictionary<string,string> BuildAllFiles()）");
                return 1;
            }
            var files = (Dictionary<string, string>)buildAll.Invoke(null, null);
            if (files == null || files.Count == 0)
            {
                Console.Error.WriteLine("FAIL SkillSchemaExporter.BuildAllFiles 返回空产物");
                return 1;
            }

            string outDir = Path.Combine(repoRoot, "dev", "ai-schema-pack");
            if (!check)
            {
                Directory.CreateDirectory(outDir);
            }

            bool ok = true;
            foreach (var kv in files)
            {
                string path = Path.Combine(outDir, kv.Key);
                if (check)
                {
                    if (!File.Exists(path))
                    {
                        Console.Error.WriteLine("FAIL 产物缺失: " + path);
                        ok = false;
                        continue;
                    }
                    string onDisk = File.ReadAllText(path, Encoding.UTF8);
                    if (!string.Equals(onDisk, kv.Value, StringComparison.Ordinal))
                    {
                        Console.Error.WriteLine("FAIL 产物不同步（重生成：GateTool gen-schema-pack <repoRoot> <coreDll>）: " + path);
                        ok = false;
                    }
                }
                else
                {
                    File.WriteAllText(path, kv.Value, new UTF8Encoding(false));
                    Console.WriteLine("WROTE " + path);
                }
            }

            if (check)
            {
                Console.WriteLine(ok ? "GEN-SCHEMA-PACK OK (--check)" : "GEN-SCHEMA-PACK FAIL");
            }
            else
            {
                Console.WriteLine("GEN-SCHEMA-PACK WROTE " + files.Count + " files -> " + outDir);
            }
            return ok ? 0 : 1;
        }

        // ============================================================================================
        // gen-forge-schema：工坊五层模型参数元数据外放生成/同步校验（产物落点 dev/ai-schema-pack/forge-schema.json）
        // ============================================================================================

        /// <summary>`gen-forge-schema &lt;repoRoot&gt; &lt;coreDllPath&gt; [--check]`：
        /// 反射调用 DouluoDalu.ForgeSchemaExporter.BuildForgeSchemaJson 生成单个外放产物；
        /// `--check` 只逐字节比对不写盘（与 gen-schema-pack 同范式）。</summary>
        private static int GenForgeSchema(string[] args)
        {
            var positional = args.Skip(1).Where(a => !a.StartsWith("--", StringComparison.Ordinal)).ToArray();
            if (positional.Length < 2)
            {
                Console.Error.WriteLine("Usage: GateTool gen-forge-schema <repoRoot> <coreDllPath> [--check]");
                return 2;
            }
            // 未知 `--` 选项必须报错退出（防拼错如 --chek 静默落回写盘模式改写产物）；只认 --check。
            var unknown = args.Skip(1)
                .Where(a => a.StartsWith("--", StringComparison.Ordinal) && !string.Equals(a, "--check", StringComparison.Ordinal))
                .ToArray();
            if (unknown.Length > 0)
            {
                Console.Error.WriteLine("Unknown option(s) for gen-forge-schema: " + string.Join(" ", unknown));
                Console.Error.WriteLine("Usage: GateTool gen-forge-schema <repoRoot> <coreDllPath> [--check]");
                return 2;
            }
            bool check = args.Contains("--check");
            return GenForgeSchema(positional[0], positional[1], check);
        }

        private static int GenForgeSchema(string repoRoot, string coreDllPath, bool check)
        {
            if (!File.Exists(coreDllPath))
            {
                Console.Error.WriteLine("FAIL Missing Core DLL: " + coreDllPath);
                return 1;
            }

            var coreAsm = Assembly.LoadFrom(coreDllPath);
            Type exporterType = coreAsm.GetType("DouluoDalu.ForgeSchemaExporter");
            if (exporterType == null)
            {
                Console.Error.WriteLine("FAIL Core DLL 缺少 DouluoDalu.ForgeSchemaExporter（需要工坊参数元数据导出器）");
                return 1;
            }
            var build = exporterType.GetMethod("BuildForgeSchemaJson", BindingFlags.Public | BindingFlags.Static);
            if (build == null || build.ReturnType != typeof(string) || build.GetParameters().Length != 0)
            {
                Console.Error.WriteLine("FAIL ForgeSchemaExporter.BuildForgeSchemaJson 签名不符（期望 static string BuildForgeSchemaJson()）");
                return 1;
            }
            var text = (string)build.Invoke(null, null);
            if (string.IsNullOrEmpty(text))
            {
                Console.Error.WriteLine("FAIL ForgeSchemaExporter.BuildForgeSchemaJson 返回空文本");
                return 1;
            }

            string outDir = Path.Combine(repoRoot, "dev", "ai-schema-pack");
            string path = Path.Combine(outDir, "forge-schema.json");
            if (!check)
            {
                Directory.CreateDirectory(outDir);
                File.WriteAllText(path, text, new UTF8Encoding(false));
                Console.WriteLine("WROTE " + path);
                Console.WriteLine("GEN-FORGE-SCHEMA WROTE 1 file -> " + outDir);
                return 0;
            }

            if (!File.Exists(path))
            {
                Console.Error.WriteLine("FAIL 产物缺失: " + path);
                Console.Error.WriteLine("GEN-FORGE-SCHEMA FAIL");
                return 1;
            }
            string onDisk = File.ReadAllText(path, Encoding.UTF8);
            if (!string.Equals(onDisk, text, StringComparison.Ordinal))
            {
                Console.Error.WriteLine("FAIL 产物不同步（重生成：GateTool gen-forge-schema <repoRoot> <coreDll>）: " + path);
                Console.Error.WriteLine("GEN-FORGE-SCHEMA FAIL");
                return 1;
            }

            Console.WriteLine("GEN-FORGE-SCHEMA OK (--check)");
            return 0;
        }

        // ============================================================================================
        // migrate-forge-library：v3 归档库 → 五层模型库（源 dev/migration/skill_baseline_v3.json，产物 data/ 随包库）
        //
        // 铁律（规格 §1 第 4 项 / E21/E22）：
        //   1) 报告由 Core 的 ForgeMigrationReport.BuildMarkdown 生成（禁手写、禁时间戳，确定性）；
        //   2) `--check` **只比对 json 字节**（E21）；报告不同步不在此门拦（报告是审计文本，不是数据产物）；
        //      报告自己另有测试侧字节锁（ForgeStagedArtifactTests.MigrationReport_OnDisk_EqualsRegenerated）；
        //   3) 源与产物路径一律反射 ForgeSkillMigrator 的 Source/Staged/Report 常量，禁在本文件手写路径；
        //      产物文件名必须等于随包内置库名（CoreTableCatalog.BuiltinLibraryFiles[0]）；
        //   4) 片 4a-2 搬库后：源是归档的 v3（只在仓库里），产物**就是**随包内置库（进 zip、进进房指纹）。
        // ============================================================================================

        /// <summary>`migrate-forge-library &lt;repoRoot&gt; &lt;coreDllPath&gt; [--check]` 参数解析。</summary>
        private static int MigrateForgeLibrary(string[] args)
        {
            var positional = args.Skip(1).Where(a => !a.StartsWith("--", StringComparison.Ordinal)).ToArray();
            if (positional.Length < 2)
            {
                Console.Error.WriteLine("Usage: GateTool migrate-forge-library <repoRoot> <coreDllPath> [--check]");
                return 2;
            }
            var unknown = args.Skip(1)
                .Where(a => a.StartsWith("--", StringComparison.Ordinal) && !string.Equals(a, "--check", StringComparison.Ordinal))
                .ToArray();
            if (unknown.Length > 0)
            {
                Console.Error.WriteLine("Unknown option(s) for migrate-forge-library: " + string.Join(" ", unknown));
                Console.Error.WriteLine("Usage: GateTool migrate-forge-library <repoRoot> <coreDllPath> [--check]");
                return 2;
            }
            bool check = args.Contains("--check");
            return MigrateForgeLibrary(positional[0], positional[1], check);
        }

        private static int MigrateForgeLibrary(string repoRoot, string coreDllPath, bool check)
        {
            if (!File.Exists(coreDllPath))
            {
                Console.Error.WriteLine("FAIL Missing Core DLL: " + coreDllPath);
                return 1;
            }

            Assembly coreAsm = Assembly.LoadFrom(coreDllPath);

            Type catalogType = coreAsm.GetType("DouluoDalu.CoreTableCatalog");
            if (catalogType == null)
            {
                Console.Error.WriteLine("FAIL Core DLL 缺少 DouluoDalu.CoreTableCatalog（内置库清单真源）");
                return 1;
            }
            FieldInfo builtinField = catalogType.GetField("BuiltinLibraryFiles", BindingFlags.Public | BindingFlags.Static);
            var builtinList = builtinField == null ? null : builtinField.GetValue(null) as System.Collections.IList;
            if (builtinList == null || builtinList.Count == 0)
            {
                Console.Error.WriteLine("FAIL CoreTableCatalog.BuiltinLibraryFiles 取不到内置库清单");
                return 1;
            }
            string libraryName = builtinList[0] as string;
            if (string.IsNullOrEmpty(libraryName))
            {
                Console.Error.WriteLine("FAIL CoreTableCatalog.BuiltinLibraryFiles[0] 不是文件名字符串");
                return 1;
            }

            Type migratorType = coreAsm.GetType("DouluoDalu.ForgeSkillMigrator");
            if (migratorType == null)
            {
                Console.Error.WriteLine("FAIL Core DLL 缺少 DouluoDalu.ForgeSkillMigrator（片 3b 迁移器）");
                return 1;
            }
            MethodInfo migrate = migratorType.GetMethod("TryMigrateLibrary", BindingFlags.Public | BindingFlags.Static);
            if (migrate == null || migrate.ReturnType != typeof(bool) || migrate.GetParameters().Length != 4)
            {
                Console.Error.WriteLine("FAIL ForgeSkillMigrator.TryMigrateLibrary 签名不符（期望 static bool TryMigrateLibrary(string, out string, out ForgeMigrationReport, out string)）");
                return 1;
            }

            string stagedRelative = ReadLiteral(migratorType, "StagedRelativePath");
            string reportRelative = ReadLiteral(migratorType, "ReportRelativePath");
            string sourceRelative = ReadLiteral(migratorType, "SourceRelativePath");
            if (string.IsNullOrEmpty(stagedRelative) || string.IsNullOrEmpty(reportRelative) || string.IsNullOrEmpty(sourceRelative))
            {
                Console.Error.WriteLine("FAIL ForgeSkillMigrator 缺少 SourceRelativePath / StagedRelativePath / ReportRelativePath 常量（源与产物落点单源）");
                return 1;
            }

            // 片 4a-2（A3）搬库互锁：产物落点必须就是随包内置库文件名（CoreTableCatalog.BuiltinLibraryFiles[0]），
            // 否则「生成的 v4」与「发出去的库」就是两份东西。
            string stagedName = Path.GetFileName(stagedRelative.Replace('/', Path.DirectorySeparatorChar));
            if (!string.Equals(stagedName, libraryName, StringComparison.Ordinal))
            {
                Console.Error.WriteLine("FAIL staged 产物文件名（" + stagedName + "）与随包内置库（" + libraryName + "）不一致（搬库落点漂移）");
                return 1;
            }

            // 搬库后源 = `dev/migration/skill_baseline_v3.json`（归档的老 v3 库，ForgeSkillMigrator.SourceRelativePath 单源）；
            // data/ 下只有 v4 成品，不能再当源（可重放源不带在包里）。
            string sourcePath = Path.Combine(repoRoot, sourceRelative.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(sourcePath))
            {
                Console.Error.WriteLine("FAIL 找不到迁移源文件（归档的老 v3 库）: " + sourcePath);
                return 1;
            }
            string sourceText = File.ReadAllText(sourcePath, Encoding.UTF8);

            object[] callArgs = { sourceText, null, null, null };
            bool ok;
            try
            {
                ok = (bool)migrate.Invoke(null, callArgs);
            }
            catch (TargetInvocationException ex)
            {
                Console.Error.WriteLine("FAIL 迁移器抛出异常: " + (ex.InnerException == null ? ex.Message : ex.InnerException.Message));
                return 1;
            }
            if (!ok)
            {
                Console.Error.WriteLine("FAIL 迁移失败（整库回退，未写出任何产物）: " + (callArgs[3] as string));
                return 1;
            }

            string stagedText = callArgs[1] as string;
            object report = callArgs[2];
            if (string.IsNullOrEmpty(stagedText) || report == null)
            {
                Console.Error.WriteLine("FAIL 迁移器返回成功但产物为空");
                return 1;
            }

            string stagedPath = Path.Combine(repoRoot, stagedRelative.Replace('/', Path.DirectorySeparatorChar));
            string reportPath = Path.Combine(repoRoot, reportRelative.Replace('/', Path.DirectorySeparatorChar));

            if (check)
            {
                if (!File.Exists(stagedPath))
                {
                    Console.Error.WriteLine("FAIL staged 产物缺失: " + stagedPath);
                    Console.Error.WriteLine("MIGRATE-FORGE-LIBRARY FAIL");
                    return 1;
                }
                string onDisk = File.ReadAllText(stagedPath, Encoding.UTF8);
                if (!string.Equals(onDisk, stagedText, StringComparison.Ordinal))
                {
                    Console.Error.WriteLine("FAIL staged 产物不同步（重生成：GateTool migrate-forge-library <repoRoot> <coreDll>）: " + stagedPath);
                    Console.Error.WriteLine("MIGRATE-FORGE-LIBRARY FAIL");
                    return 1;
                }
                Console.WriteLine("MIGRATE-FORGE-LIBRARY OK (--check)");
                return 0;
            }

            string reportText = BuildMigrationReportMarkdown(report);
            Directory.CreateDirectory(Path.GetDirectoryName(stagedPath));
            Directory.CreateDirectory(Path.GetDirectoryName(reportPath));
            File.WriteAllText(stagedPath, stagedText, new UTF8Encoding(false));
            File.WriteAllText(reportPath, reportText, new UTF8Encoding(false));
            Console.WriteLine("WROTE " + stagedPath);
            Console.WriteLine("WROTE " + reportPath);
            Console.WriteLine("MIGRATE-FORGE-LIBRARY WROTE (staged " + stagedText.Length.ToString(System.Globalization.CultureInfo.InvariantCulture) + " chars)");
            return 0;
        }

        // ============================================================================================
        // integral-diagnostics：积分分账诊断**旁路**产物（积分-d 收尾批 · 单 2 / 规格 §7）
        //
        // 为什么必须旁路：`SkillDefV3Lint.PackagingGateOptions()` 刻意不注入 BudgetEstimator
        // （注入后库黄 143→221，多 78 条 budget_over）⇒ 库级门禁不含任何预算判据；
        // 本产物只做「看得见」的审计表，不参与放行/拒载。
        //
        // 产物：dev/diagnostics/integral.tsv（19 数据列 + M7 标记，按 skill_id 序，UTF-8 无 BOM，LF）。
        // `--check` 只比字节（漂移 ⇒ 红），不写任何文件。
        // ============================================================================================

        private const string IntegralDiagnosticsRelativePath = "dev/diagnostics/integral.tsv";

        /// <summary>
        /// M7 深削 14 行（标准-b 施工报告登记：只到原值 &lt; 30%，高环精调加不回；
        /// UX 禁写「可完全加回」）。本表只用于诊断打标，不参与任何计价。
        /// </summary>
        private static readonly string[] IntegralM7Rows =
        {
            "W02_A05a", "W20_A05a",
            "S01_A07a", "S02_A07a", "S03_A07a", "S04_A07a",
            "S05_A07a", "S06_A07a", "S07_A07a", "S08_A07a",
            "B08_A07a", "B11_A07a",
            "W06_A03a", "W15_A01a"
        };

        /// <summary>`integral-diagnostics &lt;repoRoot&gt; &lt;coreDllPath&gt; [--check]` 参数解析。</summary>
        private static int IntegralDiagnostics(string[] args)
        {
            var positional = args.Skip(1).Where(a => !a.StartsWith("--", StringComparison.Ordinal)).ToArray();
            if (positional.Length < 2)
            {
                Console.Error.WriteLine("Usage: GateTool integral-diagnostics <repoRoot> <coreDllPath> [--check]");
                return 2;
            }
            var unknown = args.Skip(1)
                .Where(a => a.StartsWith("--", StringComparison.Ordinal) && !string.Equals(a, "--check", StringComparison.Ordinal))
                .ToArray();
            if (unknown.Length > 0)
            {
                Console.Error.WriteLine("Unknown option(s) for integral-diagnostics: " + string.Join(" ", unknown));
                Console.Error.WriteLine("Usage: GateTool integral-diagnostics <repoRoot> <coreDllPath> [--check]");
                return 2;
            }
            return IntegralDiagnostics(positional[0], positional[1], args.Contains("--check"));
        }

        private static int IntegralDiagnostics(string repoRoot, string coreDllPath, bool check)
        {
            if (!File.Exists(coreDllPath))
            {
                Console.Error.WriteLine("FAIL Missing Core DLL: " + coreDllPath);
                return 1;
            }

            Assembly coreAsm;
            try
            {
                coreAsm = Assembly.LoadFrom(coreDllPath);
            }
            catch (Exception e)
            {
                Console.Error.WriteLine("FAIL 加载 Core DLL 失败: " + e.Message);
                return 1;
            }

            string[] builtin = ReadBuiltinLibraryCatalog(coreAsm);
            if (builtin == null || builtin.Length == 0) return 1;

            Type baselineType = coreAsm.GetType("DouluoDalu.SkillBaselineFile");
            Type rulesType = coreAsm.GetType("DouluoDalu.SkillForgeIntegralRules");
            if (baselineType == null || rulesType == null)
            {
                Console.Error.WriteLine("FAIL Core DLL 缺少 SkillBaselineFile / SkillForgeIntegralRules");
                return 1;
            }

            MethodInfo load = baselineType.GetMethod("Load", BindingFlags.Public | BindingFlags.Static,
                null, new[] { typeof(string) }, null);
            MethodInfo estimate = null;
            foreach (MethodInfo m in rulesType.GetMethods(BindingFlags.Public | BindingFlags.Static))
            {
                if (string.Equals(m.Name, "Estimate", StringComparison.Ordinal) && m.GetParameters().Length == 1)
                {
                    estimate = m;
                    break;
                }
            }
            if (load == null || estimate == null)
            {
                Console.Error.WriteLine("FAIL 反射签名不符：需要 SkillBaselineFile.Load(string) 与 SkillForgeIntegralRules.Estimate(def)");
                return 1;
            }

            string libraryPath = Path.Combine(repoRoot, "data", builtin[0]);
            if (!File.Exists(libraryPath))
            {
                Console.Error.WriteLine("FAIL 找不到随包内置库: " + libraryPath);
                return 1;
            }

            string text;
            try
            {
                object result = load.Invoke(null, new object[] { libraryPath });
                object okValue = result.GetType().GetProperty("Ok").GetValue(result);
                if (!(okValue is bool) || !(bool)okValue)
                {
                    object err = result.GetType().GetProperty("Error").GetValue(result);
                    Console.Error.WriteLine("FAIL 内置库载入失败: " + (err as string));
                    return 1;
                }
                var defs = result.GetType().GetProperty("Defs").GetValue(result) as System.Collections.IEnumerable;
                if (defs == null)
                {
                    Console.Error.WriteLine("FAIL SkillBaselineLoadResult.Defs 不是可枚举集合");
                    return 1;
                }
                text = BuildIntegralDiagnosticsText(estimate, defs);
            }
            catch (TargetInvocationException e)
            {
                Console.Error.WriteLine("FAIL 积分诊断反射调用抛出: "
                    + (e.InnerException == null ? e.Message : e.InnerException.Message));
                return 1;
            }
            catch (InvalidOperationException e)
            {
                Console.Error.WriteLine("FAIL 积分诊断读取字段失败: " + e.Message);
                return 1;
            }

            string target = Path.Combine(repoRoot, IntegralDiagnosticsRelativePath.Replace('/', Path.DirectorySeparatorChar));
            if (check)
            {
                if (!File.Exists(target))
                {
                    Console.Error.WriteLine("FAIL 诊断产物缺失（重生成：GateTool integral-diagnostics <repoRoot> <coreDllPath>）: " + target);
                    Console.Error.WriteLine("INTEGRAL-DIAGNOSTICS FAIL");
                    return 1;
                }
                string onDisk = File.ReadAllText(target, Encoding.UTF8);
                if (!string.Equals(onDisk, text, StringComparison.Ordinal))
                {
                    Console.Error.WriteLine("FAIL 诊断产物不同步（重生成：GateTool integral-diagnostics <repoRoot> <coreDllPath>）: " + target);
                    Console.Error.WriteLine("INTEGRAL-DIAGNOSTICS FAIL");
                    return 1;
                }
                Console.WriteLine("INTEGRAL-DIAGNOSTICS OK (--check)");
                PrintIntegralRollup(text);
                return 0;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(target));
            File.WriteAllText(target, text, new UTF8Encoding(false));
            Console.WriteLine("WROTE " + target);
            Console.WriteLine("INTEGRAL-DIAGNOSTICS WROTE (" + (text.Split('\n').Length - 2) + " rows)");
            PrintIntegralRollup(text);
            return 0;
        }

        /// <summary>反射构建 TSV 正文（19 数据列 + M7；按 skill_id 序 ⇒ 确定性）。</summary>
        private static string BuildIntegralDiagnosticsText(MethodInfo estimate, System.Collections.IEnumerable defs)
        {
            var m7 = new HashSet<string>(IntegralM7Rows, StringComparer.Ordinal);
            var rows = new List<string[]>();
            foreach (object def in defs)
            {
                if (def == null) continue;
                object est = estimate.Invoke(null, new[] { def });
                string id = (string)ReflectMember(def, "SkillId");

                string[] cols =
                {
                    id,
                    ReflectMember(def, "Kind").ToString(),
                    Convert.ToInt32(ReflectMember(def, "Slot"), CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture),
                    Convert.ToInt32(ReflectMember(est, "DesignYear"), CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture),
                    Tsd(ReflectMember(est, "Total")),
                    Tsd(ReflectMember(est, "Quota")),
                    Tsd(ReflectMember(est, "BaseQuota")),
                    Tsd(ReflectMember(est, "YearQuota")),
                    Tsd(ReflectMember(est, "OverQuota")),
                    Tsd(ReflectMember(est, "Credits")),
                    Tsd(ReflectMember(est, "Cost")),
                    Tsd(ReflectMember(est, "EffectCost")),
                    Tsd(ReflectMember(est, "GeometryCost")),
                    Tsd(ReflectMember(est, "TriggerCost")),
                    Tsd(ReflectMember(est, "RootCost")),
                    Tsd(ReflectMember(est, "BoostCost")),
                    Tsd(ReflectMember(est, "StructuralCost")),
                    Tsd(ReflectMember(est, "StructuralShortfall")),
                    Tsd(ReflectMember(est, "BoostOverflow")),
                    m7.Contains(id) ? "M7" : ""
                };
                rows.Add(cols);
            }
            rows.Sort((a, b) => string.CompareOrdinal(a[0], b[0]));

            var sb = new StringBuilder();
            sb.Append("skill_id\tkind\tslot\tdesign_year\ttotal\tquota\tbase\tyear\tover\tcredits\tcost\teffect\tgeometry\ttrigger\troot\tboost_cost\tstructural_cost\tshortfall\tboost_overflow\tm7\n");
            for (int i = 0; i < rows.Count; i++)
            {
                sb.Append(string.Join("\t", rows[i])).Append('\n');
            }
            return sb.ToString();
        }

        /// <summary>打印汇总行（人读；不进产物文件，避免任何非确定性入字节）。</summary>
        private static void PrintIntegralRollup(string text)
        {
            string[] lines = text.Split('\n');
            int active = 0, negative = 0;
            double minActive = double.MaxValue, minPassive = double.MaxValue;
            int b1 = 0, b2 = 0, b3 = 0, b4 = 0, b5 = 0;
            for (int i = 1; i < lines.Length; i++)
            {
                if (lines[i].Length == 0) continue;
                string[] c = lines[i].Split('\t');
                if (c.Length < 5) continue;
                double total = double.Parse(c[4], CultureInfo.InvariantCulture);
                if (string.Equals(c[1], "Active", StringComparison.Ordinal))
                {
                    active++;
                    if (total < 0) negative++;
                    if (total < minActive) minActive = total;
                    if (total < 1) b1++;
                    else if (total < 3) b2++;
                    else if (total < 10) b3++;
                    else if (total < 50) b4++;
                    else b5++;
                }
                else if (total < minPassive)
                {
                    minPassive = total;
                }
            }
            Console.WriteLine("INTEGRAL-ROLLUP active=" + active + " negative=" + negative
                + " minActive=" + minActive.ToString("0.####", CultureInfo.InvariantCulture)
                + " minPassive=" + minPassive.ToString("0.####", CultureInfo.InvariantCulture)
                + " margins[0.5,1)=" + b1 + " [1,3)=" + b2 + " [3,10)=" + b3 + " [10,50)=" + b4 + " >=50=" + b5);
        }

        /// <summary>反射读实例成员（字段优先，其次属性）；缺失即抛（禁静默 0）。</summary>
        private static object ReflectMember(object instance, string name)
        {
            Type t = instance.GetType();
            FieldInfo field = t.GetField(name, BindingFlags.Public | BindingFlags.Instance);
            if (field != null) return field.GetValue(instance);
            PropertyInfo prop = t.GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
            if (prop != null) return prop.GetValue(instance);
            throw new InvalidOperationException(t.Name + " 缺少成员 " + name);
        }

        private static string Tsd(object value)
        {
            return Convert.ToSingle(value, CultureInfo.InvariantCulture).ToString("0.####", CultureInfo.InvariantCulture);
        }

        /// <summary>反射读 `public const string`（产物落点常量单源在 Core）。</summary>
        private static string ReadLiteral(Type type, string name)
        {
            FieldInfo field = type.GetField(name, BindingFlags.Public | BindingFlags.Static);
            return field == null ? null : field.GetValue(null) as string;
        }

        /// <summary>反射调 ForgeMigrationReport.BuildMarkdown（报告生成器单源在 Core，禁在 GateTool 手写）。</summary>
        private static string BuildMigrationReportMarkdown(object report)
        {
            MethodInfo build = report.GetType().GetMethod("BuildMarkdown", BindingFlags.Public | BindingFlags.Instance);
            if (build == null)
            {
                throw new InvalidOperationException("ForgeMigrationReport 缺少 BuildMarkdown（报告生成器单源缺失）");
            }
            return (string)build.Invoke(report, null);
        }
    }
}

