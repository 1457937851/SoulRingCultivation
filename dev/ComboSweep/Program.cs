using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using DouluoDalu;

namespace DouluoDalu.ComboSweep
{
    internal static class Program
    {
        private static int Main(string[] args)
        {
            Console.OutputEncoding = Encoding.UTF8;
            string mode = args.Length > 0 && !args[0].StartsWith("--", StringComparison.Ordinal) ? args[0] : "estimate";
            string outDir = ArgValue(args, "--out") ?? Path.Combine(".scratch", "forge-combo-sweep");
            string layers = ArgValue(args, "--layers") ?? "L1A,L1P,L2,L3";
            int shardSize = int.Parse(ArgValue(args, "--shard-size") ?? "2000", CultureInfo.InvariantCulture);
            bool resume = HasFlag(args, "--resume");
            string repoRoot = ArgValue(args, "--repo") ?? FindRepoRoot();

            Console.WriteLine("mode=" + mode + " out=" + outDir + " layers=" + layers + " repo=" + repoRoot);

            switch (mode)
            {
                case "estimate": return Estimate(layers);
                case "bench": return Bench(layers);
                case "run": return Run(layers, outDir, shardSize, resume, repoRoot);
                case "builtin": return Builtin(outDir, repoRoot);
                case "schema": return SchemaCheck(outDir, repoRoot);
                case "dims": return Dims(ArgValue(args, "--branch") ?? "");
                case "run2": return Run2(outDir, shardSize, resume, repoRoot);
                default:
                    Console.Error.WriteLine("未知 mode: " + mode);
                    return 2;
            }
        }

        // ---------------- 用例流（按 --layers 过滤） ----------------

        private static IEnumerable<ComboCase> EnumerateAll(string layers)
        {
            var want = new HashSet<string>(layers.Split(','), StringComparer.Ordinal);
            if (want.Contains("L1A"))
                foreach (ComboCase c in Enumerate.L1Active()) yield return c;
            if (want.Contains("L1P"))
                foreach (ComboCase c in Enumerate.L1Passive()) yield return c;
            if (want.Contains("L2"))
                foreach (ComboCase c in Enumerate.L2()) yield return c;
            if (want.Contains("L3"))
                foreach (ComboCase c in Enumerate.L3()) yield return c;
            if (want.Contains("L4"))
                foreach (ComboCase c in Enumerate.L4()) yield return c;
            if (want.Contains("L5"))
            {
                L5Coverage l5cov = L5.BuildAll();
                foreach (ComboCase c in l5cov.Cases) yield return c;
            }
        }

        // ---------------- estimate ----------------

        private static int Estimate(string layers)
        {
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            var branches = new Dictionary<string, int>(StringComparer.Ordinal);
            int total = 0;
            var sw = Stopwatch.StartNew();
            foreach (ComboCase c in EnumerateAll(layers))
            {
                total++;
                Inc(counts, c.LayerTag);
                if (string.Equals(c.LayerTag, "L2", StringComparison.Ordinal)) Inc(branches, c.BranchLabel);
            }
            sw.Stop();
            Console.WriteLine("== ESTIMATE ==");
            foreach (var kv in counts) Console.WriteLine("  " + kv.Key + " = " + kv.Value);
            Console.WriteLine("  TOTAL = " + total + "  (枚举耗时 " + sw.ElapsedMilliseconds + " ms)");
            if (branches.Count > 0)
            {
                Console.WriteLine("-- L2 branches --");
                var keys = new List<string>(branches.Keys);
                keys.Sort(StringComparer.Ordinal);
                foreach (string k in keys) Console.WriteLine("  " + k + " = " + branches[k]);
            }
            if (Enumerate.Truncations.Count > 0)
            {
                Console.WriteLine("-- TRUNCATED branches --");
                foreach (var t in Enumerate.Truncations) Console.WriteLine("  " + t.Tag + " leaves=" + t.Leaves);
            }
            if (layers.Contains("L5") || layers.Contains("L4"))
            {
                Console.WriteLine("-- effect block full variants (L4) --");
                int vtot = 0;
                foreach (string k in Enumerate.EffectKindWires())
                {
                    int n = Enumerate.EffectInternalFull(k).Count;
                    vtot += n;
                    Console.WriteLine("  " + k + " = " + n);
                }
                Console.WriteLine("  VARIANT TOTAL = " + vtot);
            }
            if (layers.Contains("L5"))
            {
                L5Coverage cov = L5.BuildAll();
                Console.WriteLine("-- L5 coverage --");
                Console.WriteLine("  dims=" + cov.Dims.Count + " totalValuePairs=" + cov.TotalValuePairs + " reachable=" + cov.ReachablePairs
                    + " unreachable=" + cov.UnreachablePairs + " cases=" + cov.Cases.Count + " coveredPairs=" + cov.CoveredPairs
                    + " coveredNotReachable=" + cov.CoveredPairsNotReachable + " reachableNotCovered=" + cov.ReachablePairsNotCovered);
                foreach (var kv in cov.UnreachableReasons) Console.WriteLine("  unreachable " + kv.Key + " = " + kv.Value);
            }
            return 0;
        }

        // ---------------- bench ----------------

        private static int Bench(string layers)
        {
            var sw = Stopwatch.StartNew();
            int n = 0;
            int perLayer = 60;
            var perTag = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (ComboCase c in EnumerateAll(layers))
            {
                if (perTag.TryGetValue(c.LayerTag, out int k) && k >= perLayer) continue;
                perTag[c.LayerTag] = k + 1;
                Evaluator.Evaluate(c);
                n++;
                if (sw.ElapsedMilliseconds > 60000) break;
            }
            sw.Stop();
            double ms = sw.Elapsed.TotalMilliseconds;
            Console.WriteLine("== BENCH == evaluated=" + n + " elapsed=" + ms.ToString("0.0", CultureInfo.InvariantCulture)
                + "ms perCase=" + (n > 0 ? (ms / n).ToString("0.###", CultureInfo.InvariantCulture) : "n/a") + "ms");
            foreach (var kv in perTag) Console.WriteLine("  " + kv.Key + " n=" + kv.Value);
            return 0;
        }

        // ---------------- run ----------------

        private static int Run(string layers, string outDir, int shardSize, bool resume, string repoRoot)
        {
            string rawDir = Path.Combine(outDir, "raw");
            Directory.CreateDirectory(rawDir);

            // 恢复账：已完成的 shard 直接跳过（相同用例顺序 ⇒ 相同 shard 边界）
            var done = new HashSet<int>();
            foreach (string f in Directory.GetFiles(rawDir, "shard-*.done")) 
            {
                string name = Path.GetFileNameWithoutExtension(f);
                int idx;
                if (int.TryParse(name.Substring("shard-".Length), NumberStyles.Integer, CultureInfo.InvariantCulture, out idx)) done.Add(idx);
            }
            Console.WriteLine("resume=" + resume + " completedShards=" + done.Count);

            var swAll = Stopwatch.StartNew();
            int total = 0, evaluated = 0, skipped = 0;
            int shardIdx = -1;
            var buf = new List<string>(shardSize);
            var layerCounts = new Dictionary<string, int>(StringComparer.Ordinal);

            using (IEnumerator<ComboCase> it = EnumerateAll(layers).GetEnumerator())
            {
                while (it.MoveNext())
                {
                    if (total % shardSize == 0)
                    {
                        if (buf.Count > 0) { FlushShard(rawDir, shardIdx, buf); buf.Clear(); }
                        shardIdx++;
                    }
                    total++;
                    if (resume && done.Contains(shardIdx)) { skipped++; continue; }
                    EvalRow row = Evaluator.Evaluate(it.Current);
                    buf.Add(ToJsonLine(row));
                    evaluated++;
                    Inc(layerCounts, row.layer);
                    if (evaluated % 200 == 0)
                        Console.WriteLine("  progress: total=" + total + " evaluated=" + evaluated + " lastLayer=" + row.layer
                            + " elapsed=" + swAll.Elapsed.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture) + "s");
                }
                if (buf.Count > 0) { FlushShard(rawDir, shardIdx, buf); buf.Clear(); }
            }
            swAll.Stop();
            Console.WriteLine("== RUN DONE == totalCases=" + total + " evaluatedNew=" + evaluated + " skippedByResume=" + skipped
                + " elapsed=" + swAll.Elapsed.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture) + "s shards=" + (shardIdx + 1));
            foreach (var kv in layerCounts) Console.WriteLine("  evaluated " + kv.Key + " = " + kv.Value);
            if (Enumerate.Truncations.Count > 0)
            {
                Console.WriteLine("-- TRUNCATED branches --");
                foreach (var t in Enumerate.Truncations) Console.WriteLine("  " + t.Tag + " leaves=" + t.Leaves);
            }
            MergeShards(rawDir, Path.Combine(outDir, "details.jsonl.gz"));
            Console.WriteLine("merged -> " + Path.Combine(outDir, "details.jsonl.gz"));
            return 0;
        }

        private static void FlushShard(string rawDir, int shardIdx, List<string> lines)
        {
            string path = Path.Combine(rawDir, "shard-" + shardIdx.ToString("00000", CultureInfo.InvariantCulture) + ".jsonl.gz");
            using (var fs = File.Create(path))
            using (var gz = new GZipStream(fs, CompressionLevel.Optimal))
            using (var w = new StreamWriter(gz, new UTF8Encoding(false)))
            {
                for (int i = 0; i < lines.Count; i++) w.Write(lines[i] + "\n");
            }
            File.WriteAllText(Path.ChangeExtension(path, ".done"), lines.Count.ToString(CultureInfo.InvariantCulture));
            Console.WriteLine("  shard " + shardIdx.ToString("00000", CultureInfo.InvariantCulture) + " written lines=" + lines.Count);
        }

        private static void MergeShards(string rawDir, string outFile)
        {
            var shards = new List<string>(Directory.GetFiles(rawDir, "shard-*.jsonl.gz"));
            shards.Sort(StringComparer.Ordinal);
            using (var fs = File.Create(outFile))
            using (var gz = new GZipStream(fs, CompressionLevel.Optimal))
            using (var w = new StreamWriter(gz, new UTF8Encoding(false)))
            {
                foreach (string s in shards)
                {
                    using (var f2 = File.OpenRead(s))
                    using (var gz2 = new GZipStream(f2, CompressionMode.Decompress))
                    using (var r = new StreamReader(gz2, Encoding.UTF8))
                    {
                        string line;
                        while ((line = r.ReadLine()) != null) w.Write(line + "\n");
                    }
                }
            }
        }

        private static int Dims(string branchTag)
        {
            foreach (ComboCase c in Enumerate.L2())
            {
                if (branchTag.Length > 0 && !c.BranchLabel.Contains(branchTag)) continue;
                string fields = "";
                for (int i = 0; i < c.Extras.Count; i++) fields += (i == 0 ? "" : ",") + c.Extras[i].Field + "=" + c.Extras[i].Value;
                foreach (BlockSpec b in c.Blocks)
                    for (int i = 0; i < b.Fields.Count; i++)
                        fields += (fields.Length == 0 ? "" : ",") + b.Fields[i].Field + "=" + b.Fields[i].Value;
                Console.WriteLine(c.BranchLabel + "  ::  " + fields);
                if (branchTag.Length == 0) break;
            }
            return 0;
        }

        // ---------------- 第 2 轮：L4 + L5（含签名去重、分片写盘、覆盖自证） ----------------

        private static int Run2(string outDir, int shardSize, bool resume, string repoRoot)
        {
            string rawDir = Path.Combine(outDir, "raw-l4l5");
            Directory.CreateDirectory(rawDir);
            var swAll = Stopwatch.StartNew();
            var sigL4 = new HashSet<string>(StringComparer.Ordinal);
            var done = new HashSet<int>();
            foreach (string f in Directory.GetFiles(rawDir, "l4-*.done"))
            {
                string name = Path.GetFileNameWithoutExtension(f);
                int idx;
                if (int.TryParse(name.Substring(3), NumberStyles.Integer, CultureInfo.InvariantCulture, out idx)) done.Add(idx);
            }
            foreach (int idx in done)
            {
                string sigPath = Path.Combine(rawDir, "l4-" + idx.ToString("00000", CultureInfo.InvariantCulture) + ".sigs.gz");
                if (!File.Exists(sigPath)) continue;
                using (var fs = File.OpenRead(sigPath))
                using (var gz = new GZipStream(fs, CompressionMode.Decompress))
                using (var r = new StreamReader(gz, Encoding.UTF8))
                {
                    string line;
                    while ((line = r.ReadLine()) != null) { if (line.Length > 0) sigL4.Add(line); }
                }
            }
            Console.WriteLine("run2 resume=" + resume + " completedL4Shards=" + done.Count + " restoredSigs=" + sigL4.Count);

            long totalL4 = 0, evalL4 = 0;
            int shardIdx = -1;
            var buf = new List<string>(shardSize);
            var sigBuf = new List<string>(shardSize);
            foreach (ComboCase c in Enumerate.L4())
            {
                if (totalL4 % shardSize == 0)
                {
                    if (buf.Count > 0) { Flush2(rawDir, "l4", shardIdx, buf, sigBuf); buf.Clear(); sigBuf.Clear(); }
                    shardIdx++;
                }
                totalL4++;
                if (resume && done.Contains(shardIdx)) continue;
                string sig;
                EvalRow row = Evaluator.Evaluate(c, true, out sig);
                buf.Add(ToJsonLine(row));
                sigBuf.Add(sig ?? "");
                if (!string.IsNullOrEmpty(sig)) sigL4.Add(sig);
                evalL4++;
                if (evalL4 % 20000 == 0)
                    Console.WriteLine("  L4 progress total=" + totalL4 + " evaluated=" + evalL4
                        + " elapsed=" + swAll.Elapsed.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture) + "s");
            }
            if (buf.Count > 0) { Flush2(rawDir, "l4", shardIdx, buf, sigBuf); buf.Clear(); sigBuf.Clear(); }
            Console.WriteLine("L4 done: total=" + totalL4 + " evaluatedNew=" + evalL4 + " sigs=" + sigL4.Count
                + " elapsed=" + swAll.Elapsed.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture) + "s");

            var sw5 = Stopwatch.StartNew();
            L5Coverage cov = L5.BuildAll();
            sw5.Stop();
            Console.WriteLine("L5 build: dims=" + cov.Dims.Count + " totalValuePairs=" + cov.TotalValuePairs
                + " reachable=" + cov.ReachablePairs + " unreachable=" + cov.UnreachablePairs + " cases=" + cov.Cases.Count
                + " coveredPairs=" + cov.CoveredPairs + " coveredNotReachable=" + cov.CoveredPairsNotReachable
                + " reachableNotCovered=" + cov.ReachablePairsNotCovered
                + " elapsed=" + sw5.Elapsed.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture) + "s");
            WriteL5Coverage(outDir, cov);

            int l5Candidates = cov.Cases.Count, dropL4 = 0, dropSelf = 0, evalL5 = 0;
            var seenL5 = new HashSet<string>(StringComparer.Ordinal);
            var buf5 = new List<string>(shardSize);
            int s5 = 0;
            foreach (ComboCase c in cov.Cases)
            {
                string sig;
                EvalRow row = Evaluator.Evaluate(c, true, out sig);
                if (!string.IsNullOrEmpty(sig) && sigL4.Contains(sig)) { dropL4++; continue; }
                if (!string.IsNullOrEmpty(sig) && !seenL5.Add(sig)) { dropSelf++; continue; }
                buf5.Add(ToJsonLine(row));
                evalL5++;
                if (buf5.Count >= shardSize) { Flush2(rawDir, "l5", s5, buf5, null); buf5.Clear(); s5++; }
            }
            if (buf5.Count > 0) { Flush2(rawDir, "l5", s5, buf5, null); buf5.Clear(); s5++; }
            Console.WriteLine("L5 done: candidates=" + l5Candidates + " droppedAsL4Dup=" + dropL4 + " droppedAsSelfDup=" + dropSelf + " evaluated=" + evalL5);

            var shards = new List<string>();
            shards.AddRange(Directory.GetFiles(rawDir, "l4-*.jsonl.gz"));
            shards.AddRange(Directory.GetFiles(rawDir, "l5-*.jsonl.gz"));
            shards.Sort(StringComparer.Ordinal);
            string outFile = Path.Combine(outDir, "details-l4l5.jsonl.gz");
            using (var fs = File.Create(outFile))
            using (var gz = new GZipStream(fs, CompressionLevel.Optimal))
            using (var w = new StreamWriter(gz, new UTF8Encoding(false)))
            {
                foreach (string sfile in shards)
                {
                    using (var f2 = File.OpenRead(sfile))
                    using (var gz2 = new GZipStream(f2, CompressionMode.Decompress))
                    using (var r = new StreamReader(gz2, Encoding.UTF8))
                    {
                        string line;
                        while ((line = r.ReadLine()) != null) w.Write(line + "\n");
                    }
                }
            }
            swAll.Stop();
            Console.WriteLine("== RUN2 DONE == elapsed=" + swAll.Elapsed.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture)
                + "s merged -> " + outFile);

            var sb = new StringBuilder();
            sb.Append("{\n");
            sb.Append("  \"l4Total\": ").Append(totalL4).Append(",\n");
            sb.Append("  \"l4Evaluated\": ").Append(evalL4).Append(",\n");
            sb.Append("  \"l5Dims\": ").Append(cov.Dims.Count).Append(",\n");
            sb.Append("  \"l5TotalValuePairs\": ").Append(cov.TotalValuePairs).Append(",\n");
            sb.Append("  \"l5ReachablePairs\": ").Append(cov.ReachablePairs).Append(",\n");
            sb.Append("  \"l5UnreachablePairs\": ").Append(cov.UnreachablePairs).Append(",\n");
            sb.Append("  \"l5CoveredPairs\": ").Append(cov.CoveredPairs).Append(",\n");
            sb.Append("  \"l5CoveredPairsNotReachable\": ").Append(cov.CoveredPairsNotReachable).Append(",\n");
            sb.Append("  \"l5ReachablePairsNotCovered\": ").Append(cov.ReachablePairsNotCovered).Append(",\n");
            sb.Append("  \"l5CandidateCases\": ").Append(l5Candidates).Append(",\n");
            sb.Append("  \"l5DroppedAsL4Dup\": ").Append(dropL4).Append(",\n");
            sb.Append("  \"l5DroppedAsSelfDup\": ").Append(dropSelf).Append(",\n");
            sb.Append("  \"l5Evaluated\": ").Append(evalL5).Append(",\n");
            sb.Append("  \"elapsedSeconds\": ").Append(swAll.Elapsed.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture)).Append("\n}\n");
            File.WriteAllText(Path.Combine(outDir, "round2-summary.json"), sb.ToString(), new UTF8Encoding(false));
            return 0;
        }

        private static void Flush2(string rawDir, string prefix, int idx, List<string> lines, List<string> sigs)
        {
            string stem = prefix + "-" + idx.ToString("00000", CultureInfo.InvariantCulture);
            string path = Path.Combine(rawDir, stem + ".jsonl.gz");
            using (var fs = File.Create(path))
            using (var gz = new GZipStream(fs, CompressionLevel.Optimal))
            using (var w = new StreamWriter(gz, new UTF8Encoding(false)))
            {
                for (int i = 0; i < lines.Count; i++) w.Write(lines[i] + "\n");
            }
            if (sigs != null)
            {
                string sp = Path.Combine(rawDir, stem + ".sigs.gz");
                using (var fs = File.Create(sp))
                using (var gz = new GZipStream(fs, CompressionLevel.Optimal))
                using (var w = new StreamWriter(gz, new UTF8Encoding(false)))
                {
                    for (int i = 0; i < sigs.Count; i++) w.Write(sigs[i] + "\n");
                }
            }
            File.WriteAllText(Path.Combine(rawDir, stem + ".done"), lines.Count.ToString(CultureInfo.InvariantCulture));
            Console.WriteLine("  " + stem + " written lines=" + lines.Count);
        }

        private static void WriteL5Coverage(string outDir, L5Coverage cov)
        {
            var sb = new StringBuilder();
            sb.Append("{\n");
            sb.Append("  \"dimCount\": ").Append(cov.Dims.Count).Append(",\n");
            sb.Append("  \"totalValuePairs\": ").Append(cov.TotalValuePairs).Append(",\n");
            sb.Append("  \"reachablePairs\": ").Append(cov.ReachablePairs).Append(",\n");
            sb.Append("  \"unreachablePairs\": ").Append(cov.UnreachablePairs).Append(",\n");
            sb.Append("  \"coveredPairs\": ").Append(cov.CoveredPairs).Append(",\n");
            sb.Append("  \"coveredPairsNotReachable\": ").Append(cov.CoveredPairsNotReachable).Append(",\n");
            sb.Append("  \"reachablePairsNotCovered\": ").Append(cov.ReachablePairsNotCovered).Append(",\n");
            sb.Append("  \"caseCount\": ").Append(cov.Cases.Count).Append(",\n");
            sb.Append("  \"dims\": [\n");
            for (int i = 0; i < cov.Dims.Count; i++)
            {
                if (i > 0) sb.Append(",\n");
                sb.Append("    {\"layer\": ").Append(Js(cov.Dims[i].Layer)).Append(", \"field\": ").Append(Js(cov.Dims[i].Field))
                  .Append(", \"valueCount\": ").Append(cov.Dims[i].Values.Count).Append("}");
            }
            sb.Append("\n  ],\n  \"unreachableReasons\": {\n");
            var rkeys = new List<string>(cov.UnreachableReasons.Keys);
            rkeys.Sort(StringComparer.Ordinal);
            for (int i = 0; i < rkeys.Count; i++)
            {
                if (i > 0) sb.Append(",\n");
                sb.Append("    ").Append(Js(rkeys[i])).Append(": ").Append(cov.UnreachableReasons[rkeys[i]]);
            }
            sb.Append("\n  },\n  \"unreachableSamples\": [\n");
            for (int i = 0; i < cov.UnreachableSamples.Count; i++)
            {
                if (i > 0) sb.Append(",\n");
                sb.Append("    ").Append(Js(cov.UnreachableSamples[i]));
            }
            sb.Append("\n  ]\n}\n");
            File.WriteAllText(Path.Combine(outDir, "l5-coverage.json"), sb.ToString(), new UTF8Encoding(false));
            Console.WriteLine("written " + Path.Combine(outDir, "l5-coverage.json"));
        }

        // ---------------- builtin 1082 落格 ----------------

        private static int Builtin(string outDir, string repoRoot)
        {
            Directory.CreateDirectory(outDir);
            string path = Path.Combine(repoRoot, "data", "skill_baseline_v4.json");
            string json = File.ReadAllText(path, Encoding.UTF8);
            List<SkillDefV3> defs;
            string err;
            if (!SkillBaselineFile.TryParse(json, out defs, out err))
            {
                Console.Error.WriteLine("内置库解析失败: " + err);
                return 1;
            }
            Console.WriteLine("builtin defs = " + defs.Count);
            var cells = new Dictionary<string, int>(StringComparer.Ordinal);
            var cellDetails = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            int active = 0, passive = 0;
            foreach (SkillDefV3 def in defs)
            {
                if (def.Kind == SkillDefKind.Passive)
                {
                    passive++;
                    string t = SkillV2Enums.ToWire(def.PassiveTrigger);
                    Inc(cells, "P|" + t);
                    continue;
                }
                active++;
                string target = SkillV2Enums.ToWire(def.Targeting);
                string trigger = ForgePanelLayerMap.ResolveTriggerKind(def);
                string delivery = ForgePanelLayerMap.ResolveDeliveryKind(def);
                string effKindList = SweepOps.DescribeEffects(def);
                string[] effs = effKindList.Length == 0 ? new[] { "(none)" } : effKindList.Split(',');
                foreach (string e in effs)
                {
                    string cellKey = target + "|" + trigger + "|" + delivery + "|" + e;
                    Inc(cells, "A|" + cellKey);
                    List<string> list;
                    if (!cellDetails.TryGetValue(cellKey, out list)) { list = new List<string>(); cellDetails[cellKey] = list; }
                    if (list.Count < 5) list.Add(def.SkillId);
                }
            }
            Console.WriteLine("active=" + active + " passive=" + passive + " distinctCells=" + cells.Count);
            var sb = new StringBuilder();
            sb.Append("{\n  \"total\": ").Append(defs.Count).Append(",\n  \"active\": ").Append(active)
              .Append(",\n  \"passive\": ").Append(passive).Append(",\n  \"cells\": {\n");
            bool first = true;
            var keys = new List<string>(cells.Keys);
            keys.Sort(StringComparer.Ordinal);
            foreach (string k in keys)
            {
                if (!first) sb.Append(",\n");
                first = false;
                sb.Append("    ").Append(Js(k)).Append(": ").Append(cells[k]);
            }
            sb.Append("\n  },\n  \"examples\": {\n");
            first = true;
            var dkeys = new List<string>(cellDetails.Keys);
            dkeys.Sort(StringComparer.Ordinal);
            foreach (string k in dkeys)
            {
                if (!first) sb.Append(",\n");
                first = false;
                sb.Append("    ").Append(Js(k)).Append(": [");
                List<string> l = cellDetails[k];
                for (int i = 0; i < l.Count; i++) { if (i > 0) sb.Append(", "); sb.Append(Js(l[i])); }
                sb.Append("]");
            }
            sb.Append("\n  }\n}\n");
            string outPath = Path.Combine(outDir, "builtin-cells.json");
            File.WriteAllText(outPath, sb.ToString(), new UTF8Encoding(false));
            Console.WriteLine("written " + outPath);
            return 0;
        }

        // ---------------- schema ↔ Core meta 对照 ----------------

        private static int SchemaCheck(string outDir, string repoRoot)
        {
            Directory.CreateDirectory(outDir);
            string path = Path.Combine(repoRoot, "dev", "ai-schema-pack", "forge-schema.json");
            var lines = new List<string>();
            lines.Add("# forge-schema.json ↔ ForgeFieldMetaTable 对照");
            using (JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path, Encoding.UTF8)))
            {
                JsonElement root = doc.RootElement;
                int fieldCount = root.GetProperty("field_count").GetInt32();
                lines.Add("- schema field_count = " + fieldCount + "；Core ForgeFieldMetaTable.All.Count = " + ForgeFieldMetaTable.All.Count);
                var schemaFields = new Dictionary<string, (string layer, string vis, List<string> vals)>(StringComparer.Ordinal);
                int schemaTotal = 0;
                foreach (JsonElement layer in root.GetProperty("layers").EnumerateArray())
                {
                    string layerName = layer.GetProperty("layer").GetString();
                    foreach (JsonElement f in layer.GetProperty("fields").EnumerateArray())
                    {
                        string fname = f.GetProperty("field").GetString();
                        string key = layerName + "/" + fname;
                        var vals = new List<string>();
                        if (f.TryGetProperty("enum_values", out JsonElement ev) && ev.ValueKind == JsonValueKind.Array)
                            foreach (JsonElement e in ev.EnumerateArray()) vals.Add(e.GetProperty("wire").GetString());
                        string vis = f.TryGetProperty("visible_when", out JsonElement vw) && vw.ValueKind == JsonValueKind.String ? vw.GetString() : null;
                        schemaFields[key] = (layerName, vis, vals);
                        schemaTotal++;
                    }
                }
                lines.Add("- schema 逐层字段合计 = " + schemaTotal);
                // 逐条比对 Core meta
                int metaMissingInSchema = 0, schemaMissingInMeta = 0, enumDiff = 0, visDiff = 0;
                foreach (ForgeFieldMeta m in ForgeFieldMetaTable.All)
                {
                    string key = m.Layer + "/" + m.Field;
                    (string layer, string vis, List<string> vals) sf;
                    if (!schemaFields.TryGetValue(key, out sf))
                    {
                        metaMissingInSchema++;
                        lines.Add("  [meta 有 / schema 无] " + key);
                        continue;
                    }
                    var mv = new List<string>();
                    for (int i = 0; i < m.EnumValues.Length; i++) mv.Add(m.EnumValues[i].Wire);
                    mv.Sort(StringComparer.Ordinal);
                    var sv = new List<string>(sf.vals);
                    sv.Sort(StringComparer.Ordinal);
                    if (string.Join(",", mv) != string.Join(",", sv))
                    {
                        enumDiff++;
                        lines.Add("  [枚举不一致] " + key + " :: meta=[" + string.Join(",", mv) + "] schema=[" + string.Join(",", sv) + "]");
                    }
                    if ((m.VisibleWhen ?? "") != (sf.vis ?? ""))
                    {
                        visDiff++;
                        lines.Add("  [visible_when 不一致] " + key + " :: meta=" + (m.VisibleWhen ?? "<null>") + " :: schema=" + (sf.vis ?? "<null>"));
                    }
                }
                foreach (string key in schemaFields.Keys)
                {
                    bool found = false;
                    foreach (ForgeFieldMeta m in ForgeFieldMetaTable.All)
                        if ((m.Layer + "/" + m.Field) == key) { found = true; break; }
                    if (!found)
                    {
                        schemaMissingInMeta++;
                        lines.Add("  [schema 有 / meta 无] " + key);
                    }
                }
                lines.Add("- meta 有 schema 无 = " + metaMissingInSchema + "；schema 有 meta 无 = " + schemaMissingInMeta
                    + "；枚举不一致 = " + enumDiff + "；visible_when 不一致 = " + visDiff);
            }
            string outPath = Path.Combine(outDir, "schema-check.md");
            File.WriteAllLines(outPath, lines, new UTF8Encoding(false));
            foreach (string l in lines) Console.WriteLine(l);
            return 0;
        }

        // ---------------- 工具 ----------------

        private static string ToJsonLine(EvalRow r)
        {
            var sb = new StringBuilder(512);
            sb.Append('{');
            Field(sb, "key", r.key, true);
            Field(sb, "layer", r.layer, false);
            Field(sb, "branch", r.branch, false);
            Field(sb, "target", r.target, false);
            Field(sb, "trigger", r.trigger, false);
            Field(sb, "delivery", r.delivery, false);
            Field(sb, "effect", r.effect, false);
            Field(sb, "state", r.state, false);
            Field(sb, "writeFail", r.writeFail, false);
            Field(sb, "matrix", r.matrix, false);
            Field(sb, "readback", r.readback, false);
            Field(sb, "lintWorst", r.lintWorst, false);
            Field(sb, "redCodes", r.redCodes, false);
            Field(sb, "yellowCodes", r.yellowCodes, false);
            Field(sb, "govOk", r.govOk, false);
            Field(sb, "govCode", r.govCode, false);
            Field(sb, "compBlock", r.compBlock, false);
            Field(sb, "compileOk", r.compileOk, false);
            Field(sb, "compileErr", r.compileErr, false);
            Field(sb, "passiveOk", r.passiveOk, false);
            Field(sb, "passiveErr", r.passiveErr, false);
            Field(sb, "excType", r.excType, false);
            Field(sb, "excMsg", r.excMsg, false);
            Field(sb, "note", r.note, false);
            sb.Append('}');
            return sb.ToString();
        }

        private static void Field(StringBuilder sb, string name, string value, bool first)
        {
            if (!first) sb.Append(',');
            sb.Append('"').Append(name).Append("\":").Append(Js(value));
        }

        private static string Js(string s)
        {
            if (s == null) return "null";
            var sb = new StringBuilder(s.Length + 8);
            sb.Append('"');
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
            return sb.ToString();
        }

        private static void Inc(Dictionary<string, int> d, string k)
        {
            int v;
            d.TryGetValue(k, out v);
            d[k] = v + 1;
        }

        private static string ArgValue(string[] args, string name)
        {
            for (int i = 0; i + 1 < args.Length; i++)
                if (string.Equals(args[i], name, StringComparison.Ordinal)) return args[i + 1];
            return null;
        }

        private static bool HasFlag(string[] args, string name)
        {
            for (int i = 0; i < args.Length; i++)
                if (string.Equals(args[i], name, StringComparison.Ordinal)) return true;
            return false;
        }

        private static string FindRepoRoot()
        {
            string dir = AppContext.BaseDirectory;
            while (!string.IsNullOrEmpty(dir))
            {
                if (File.Exists(Path.Combine(dir, "DouluoDalu.csproj"))) return dir;
                DirectoryInfo parent = Directory.GetParent(dir);
                dir = parent == null ? null : parent.FullName;
            }
            return Directory.GetCurrentDirectory();
        }
    }
}
