using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 兽武魂真身重做 B10 文档单离线锁（2 条；新增量符合 B10 规格「~2 条」）。
    /// 规格真源：spec-truebody-rework-v2.md §2.12；build-plan-truebody-rework-v2.md B10。
    ///
    /// <para>① 历史台账横幅字节级自证：manifest（`.scratch/mp-a13-keys/b10-history-banner-manifest.json`）
    /// 记录每个文件 B10 开工前（`0272b2e9`）与当前的 sha256；本锁复算两者，并按统一插入规则
    /// 「每条插入 = [含 <c>&lt;!-- B10-INSERT --&gt;</c> 的横幅行, 空行]」把当前文件里的插入块删掉后，
    /// 要求逐字节等于旧文件（删一句历史正文、或改一个旧行号都会红）。覆盖：
    /// ③ 类历史台账 7 文件（276 处命名审计命中）＋ ② 类 A13 活文档 3 文件（353 处）。</para>
    ///
    /// <para>★A′ 口径（2026-12-19 尘拍板）：manifest 10 个文件中 9 个历史台账维持严格字节冻结（判据一字未改）；
    /// 唯一活文档 `docs/参数契约.md` 改用「git 修定参照 4a55fee9 的 blob」＋「原文行按序保留（子序列，
    /// 允许插新行／行尾追加注）＋11 个横幅逐字完好」——别窗合法登记式追加必绿，删历史正文／改旧行中部／
    /// 删横幅必红；manifest 的 new/old 双哈希继续对参照强制（防参照被换）。</para>
    ///
    /// <para>② check-doc-stale 计数快照锁（`.scratch/mp-a13-keys/check-doc-stale-b10.txt` 的 SUMMARY 计数）
    /// ＋ 活文档新口径锚（玩家手册 §3.6.2 / 参数契约 §15 订正注 / 生成器与技能定制表）。
    /// 注意：check-doc-stale 不挂 Gate a-f（恒 exit 0），这里只锁「当时跑出来的快照没被悄悄改」，
    /// 不是「文档不会再陈旧」的保证。</para>
    /// </summary>
    public sealed class TrueBodyReworkB10DocsLockTests
    {
        private const string Mark = "<!-- B10-INSERT -->";

        /// <summary>B10 收口合并笔（main 历史）。活文档 `docs/参数契约.md` 的「B10 时点原文」以该修定的 git blob
        /// 为参照（`git show 4a55fee9:docs/参数契约.md` 自证 == manifest new_sha256，剥横幅后 == old_sha256）。
        /// A′ 口径（2026-12-19 尘拍板）：参照用 git 修定 blob，零 golden 大文件。</summary>
        private const string B10MergeCommit = "4a55fee9dfa2cd01231de5b9f1933c60b820850f";

        /// <summary>manifest 10 文件中唯一的活文档：允许别窗合法登记式追加（插新行／旧行行尾追加注），
        /// 但 B10 原文每行按序保留＋11 个横幅逐字完好（A′ 口径）；其余 9 个历史台账保持严格字节冻结。</summary>
        private const string LiveDocPath = "docs/参数契约.md";

        [Fact]
        public void B10_HistoricalLedger_BannersInsertedOnly_OriginalByteIdentical()
        {
            string manifestPath = Path.Combine(RepoRoot(), ".scratch", "mp-a13-keys", "b10-history-banner-manifest.json");
            Assert.True(File.Exists(manifestPath), "缺少 B10 横幅自证 manifest：" + manifestPath);

            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(manifestPath));
            JsonElement root = doc.RootElement;
            Assert.Equal(Mark, root.GetProperty("mark").GetString());
            Assert.Equal("0272b2e9", root.GetProperty("base_commit").GetString());

            JsonElement files = root.GetProperty("files");
            Assert.Equal(10, files.GetArrayLength()); // 7 历史台账 + 3 A13 活文档

            int historyHits = 0, a13Hits = 0, historyFiles = 0, a13Files = 0;
            foreach (JsonElement f in files.EnumerateArray())
            {
                string rel = f.GetProperty("path").GetString();
                string oldSha = f.GetProperty("old_sha256").GetString();
                string newSha = f.GetProperty("new_sha256").GetString();
                int blocks = f.GetProperty("inserted_blocks").GetInt32();
                string cls = f.TryGetProperty("audit_class", out JsonElement ac) ? ac.GetString() : "";
                if (cls.StartsWith("③", StringComparison.Ordinal)) { historyFiles++; historyHits += f.GetProperty("audit_hits").GetInt32(); }
                else if (cls.StartsWith("②", StringComparison.Ordinal)) { a13Files++; a13Hits += f.GetProperty("audit_hits").GetInt32(); }

                string live = Normalize(File.ReadAllText(Path.Combine(RepoRoot(), rel.Replace('/', Path.DirectorySeparatorChar))));
                Assert.NotEqual(oldSha, newSha);

                if (rel == LiveDocPath)
                {
                    // ★A′ 活文档判据（2026-12-19 尘拍板）：docs/参数契约.md 是活文档，别窗对它做的合法登记式追加
                    // （整行插入／旧行行尾追加注）必须绿；删历史正文、改旧行中部、删横幅仍必红。
                    // 参照＝B10 收口合并笔的 git 修定 blob（不是当前工作树）；manifest 的 new/old 双哈希继续对参照强制。
                    string refText = Normalize(GitShowBlob(B10MergeCommit + ":" + rel));
                    Assert.Equal(newSha, Sha256Hex(refText)); // 参照必须就是 B10 时点原文（参照被换即红）

                    string refRestored = StripInserted(refText, out int refRemoved);
                    Assert.Equal(blocks, refRemoved);
                    Assert.Equal(oldSha, Sha256Hex(refRestored)); // 参照剥横幅后 == B10 开工前原文

                    string liveRestored = StripInserted(live, out int liveRemoved);
                    Assert.Equal(blocks, liveRemoved); // 11 个横幅块一个不能少

                    AssertOriginalLinesPreservedInOrder(refRestored, liveRestored, rel);
                    AssertInsertedBannersIntact(refText, live, blocks, rel);
                }
                else
                {
                    // 9 个历史台账：判据一字不改——当前字节 == new_sha256 ∧ 剥横幅后字节 == old_sha256。
                    Assert.Equal(newSha, Sha256Hex(live)); // 当前文件 == manifest 记录的新态（manifest 未被悄悄改）

                    string restored = StripInserted(live, out int removed);
                    Assert.Equal(blocks, removed);
                    Assert.Equal(oldSha, Sha256Hex(restored)); // 删掉插入块后逐字节 == B10 开工前原文（历史正文一字不动）
                }

                Assert.Contains(Mark, live);
                Assert.True(live.Contains("B10 退场横幅") || live.Contains("B10 作废横幅"), rel + " 缺少 B10 横幅文字");
            }

            Assert.Equal(7, historyFiles);
            Assert.Equal(3, a13Files);
            Assert.Equal(276, historyHits); // 命名审计 ③类 276 处（参数契约 33 + .scratch 243）
            Assert.Equal(353, a13Hits);     // ②类 A13 活文档 md 353 处（另 2 个 TSV 纯数据表 51 处不加行）
        }

        [Fact]
        public void B10_DocStaleSnapshot_AndLiveDocs_CarryNewTrueBodyCaliber()
        {
            // ---- ① check-doc-stale 计数快照（B10 实跑，-OutFile 落盘）----
            string report = File.ReadAllText(Path.Combine(RepoRoot(), ".scratch", "mp-a13-keys", "check-doc-stale-b10.txt"));
            Assert.Contains("=== SUMMARY ===", report);
            Assert.Contains("class 1: 1 条", report);
            Assert.Contains("class 7: 8 条", report);   // Gate b 白名单旧行号锚（既有漂移，非 B10 引入）
            Assert.Contains("class 8: 5 条", report);
            Assert.Contains("docs 旧五表名命中文件数 = 9，命中行数 = 24", report); // class3 只 INFO 不 WARN
            Assert.Contains("旧名黑名单命中合计 = 0", report);
            Assert.Contains("注册表命令数 = 155", report);
            Assert.Contains("U+5B88 U+5FA1(误写)(U+5FA1) 命中文件数 = 0", report);
            Assert.DoesNotContain("class 2:", report);
            Assert.DoesNotContain("class 3:", report);
            Assert.DoesNotContain("class 5:", report);

            // ---- ② 玩家手册：§3.6.2 新段在位；旧「22 处错配」口径已撤 ----
            string manual = Normalize(Read("docs", "玩家手册.md"));
            Assert.Contains("#### 3.6.2 兽武魂真身期按键：普攻键（鼠标左键，轮播整池）＋ Y 飞行（2026-12-18 重做）", manual);
            Assert.Contains("鼠标中键、以及 Z / B / N / J / K / L 这六个槽键，在兽武魂真身下什么都不做", manual);
            Assert.Contains("视角转向、开背包/面板不受影响", manual);
            Assert.Contains("下一招 1 次", manual);
            Assert.Contains("**0.6 秒**", manual);
            Assert.Contains("冷却统一 0.9 秒", manual);
            Assert.Contains("早到约 0.37~1.6 秒", manual);
            Assert.Contains("多段招按段结算", manual);
            Assert.Contains("50 钝 / 50 劈 / 30 镐", manual);
            Assert.Contains("联机时会把队友基地的树、木墙、箱子等可破坏物一起打到（不区分归属）", manual);
            Assert.Contains("4 条兽机制位已废", manual);
            Assert.Contains("Boss 武魂真身不受影响", manual);
            Assert.Contains("S07 青焰龙王不能飞（2026-12-03 移除）", manual); // S07 五行 Boss 语境保留（抽 1 行）
            Assert.DoesNotContain("真身键位已知错配", manual);
            Assert.DoesNotContain("真身键位里有 22 处绑到与技能名不符的招", manual);

            // ---- ③ 参数契约：§15 Boss 槽位表原样保留 + B10 订正注（右键=鼠标中键）----
            string contract = Normalize(Read("docs", "参数契约.md"));
            Assert.Contains("| 右键 | 双横扫 | `S08_sweep` | `enemy_cone` 90° / 10m |", contract);
            Assert.Contains("**B10 订正注（2026-12-18 追加；上表与口径原文一字未动）**", contract);
            Assert.Contains("物理键实际是**鼠标中键**", contract);

            // ---- ④ 生成器与生成物同口径（Gate f 仍由 check.ps1 做逐字节复算）----
            string gen = Normalize(Read("dev", "gen_skill_docs.py"));
            string table = Normalize(Read("docs", "技能定制表.md"));
            foreach (string anchor in new[]
            {
                "兽武魂真身（2026-12-18 重做；口径卡 K1/P3/P4/P8/K11）",
                "上限 8.0s 并加三道防护",
                "排队深度 1",
                "注（2026-12-18 B10 追加）",
            })
            {
                Assert.Contains(anchor, gen);
                Assert.Contains(anchor, table);
            }
        }

        // ============================================================================================
        // 工具
        // ============================================================================================

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static string Read(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string p in parts) path = Path.Combine(path, p);
            return File.ReadAllText(path);
        }

        private static string Normalize(string text)
        {
            return text.Replace("\r\n", "\n");
        }

        /// <summary>按 B10 插入规则（[含标记的横幅行, 空行] 两行）把插入块删掉；删后应逐字节等于旧文件。</summary>
        private static string StripInserted(string normalizedText, out int removedBlocks)
        {
            string[] lines = normalizedText.Split('\n');
            var sb = new StringBuilder();
            int i = 0;
            bool first = true;
            removedBlocks = 0;
            while (i < lines.Length)
            {
                if (lines[i].Contains(Mark, StringComparison.Ordinal))
                {
                    Assert.True(i + 1 < lines.Length, "插入规则被破坏：标记行后缺少空行（行 " + (i + 1) + "）");
                    Assert.Equal(string.Empty, lines[i + 1]);
                    i += 2;
                    removedBlocks++;
                }
                else
                {
                    if (!first) sb.Append('\n');
                    sb.Append(lines[i]);
                    first = false;
                    i++;
                }
            }
            return sb.ToString();
        }

        /// <summary>
        /// A′ 活文档判据（第 1 半）：参照原文（B10 时点、剥横幅后）的每一行，必须按序在 live 的同一行序列里
        /// 找到「逐字全等」或「行尾追加注」的对应行（match = actual == expected || actual.StartsWith(expected, Ordinal)）。
        /// · 允许在任意两行之间插入新行（有序子序列，不要求连续）；
        /// · 允许在一行末尾追加任意文字（前缀匹配），不允许改行中部或删行；
        /// · 空行只与空行匹配（否则空串 StartsWith 恒真，会吞掉后面任何正文行）；
        /// · 贪心取「最早的可行匹配」：匹配关系只依赖 (live[i], ref[j])，若存在任一合法匹配，
        ///   贪心第 j 个用掉的下标不会大于它，余下可用区间只会更大 ⇒ 贪心必不漏匹配；
        /// · 末尾换行在 Split('\n') 里产生的末尾空串不是正文行，比较前去掉。
        /// </summary>
        private static void AssertOriginalLinesPreservedInOrder(string refRestored, string liveRestored, string rel)
        {
            string[] refLines = SplitContentLines(refRestored);
            string[] liveLines = SplitContentLines(liveRestored);
            int r = 0;
            for (int i = 0; i < liveLines.Length && r < refLines.Length; i++)
            {
                string expected = refLines[r];
                string actual = liveLines[i];
                bool match = expected.Length == 0
                    ? actual.Length == 0
                    : actual.Length >= expected.Length && actual.StartsWith(expected, StringComparison.Ordinal);
                if (match) r++;
            }
            if (r != refLines.Length)
            {
                string missing = refLines[r];
                if (missing.Length > 80) missing = missing.Substring(0, 80);
                Assert.Fail(rel + " 的 B10 历史原文被删改：参照第 " + (r + 1) + "/" + refLines.Length +
                    " 行在 live 中按序找不到（行文=" + missing + "）");
            }
        }

        /// <summary>
        /// A′ 活文档判据（第 2 半）：参照里每条含 mark 的横幅行（共 blocks 条）必须在 live 中逐字存在，
        /// 且其后紧跟空行（保持「[横幅行, 空行]」插入规则结构）；篡改横幅文字即红。
        /// </summary>
        private static void AssertInsertedBannersIntact(string refText, string live, int blocks, string rel)
        {
            var expected = new List<string>();
            foreach (string line in refText.Split('\n'))
            {
                if (line.Contains(Mark, StringComparison.Ordinal)) expected.Add(line);
            }
            Assert.Equal(blocks, expected.Count);

            string[] liveLines = live.Split('\n');
            foreach (string banner in expected)
            {
                bool found = false;
                for (int i = 0; i + 1 < liveLines.Length; i++)
                {
                    if (string.Equals(liveLines[i], banner, StringComparison.Ordinal) && liveLines[i + 1].Length == 0)
                    {
                        found = true;
                        break;
                    }
                }
                string preview = banner.Length > 60 ? banner.Substring(0, 60) : banner;
                Assert.True(found, rel + " 的 B10 横幅行被删改或其后空行缺失：" + preview);
            }
        }

        private static string[] SplitContentLines(string normalizedText)
        {
            string[] lines = normalizedText.Split('\n');
            if (lines.Length > 0 && lines[lines.Length - 1].Length == 0)
            {
                Array.Resize(ref lines, lines.Length - 1);
            }
            return lines;
        }

        /// <summary>
        /// 取 git 修定 blob 文本（A′ 活文档参照用；测试里调 git＝本轮新引入的测试模式，已在报告登记）。
        /// 依赖：测试在仓库内 git 工作树（含 linked worktree，共用同一对象库）下运行、git 在 PATH 中、
        /// 历史含钉死的 B10 合并笔。失败即测试红（不回落、不换参照）。
        /// </summary>
        private static string GitShowBlob(string spec)
        {
            var psi = new ProcessStartInfo
            {
                FileName = "git",
                WorkingDirectory = RepoRoot(),
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = new UTF8Encoding(false),
                StandardErrorEncoding = new UTF8Encoding(false),
            };
            psi.ArgumentList.Add("show");
            psi.ArgumentList.Add(spec); // "<commit>:<path>"（path 含中文；ArgumentList 负责转义）

            using Process proc = Process.Start(psi);
            Assert.NotNull(proc);
            string stdout = proc.StandardOutput.ReadToEnd(); // 读到底＝等 git 写完并退出
            string stderr = proc.StandardError.ReadToEnd();
            if (!proc.WaitForExit(30000))
            {
                proc.Kill(true);
                Assert.Fail("git show 超时（30s）：" + spec);
            }
            Assert.True(proc.ExitCode == 0, "git show 失败（exit " + proc.ExitCode + "）：" + spec + "；stderr=" + stderr.Trim());
            return stdout;
        }

        private static string Sha256Hex(string s)
        {
            using SHA256 sha = SHA256.Create();
            byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(s));
            var sb = new StringBuilder(hash.Length * 2);
            foreach (byte b in hash) sb.Append(b.ToString("x2"));
            return sb.ToString();
        }
    }
}
