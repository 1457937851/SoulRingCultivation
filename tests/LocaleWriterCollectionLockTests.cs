using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 防复发机器锁·候选①（flaky 甲-A 根治批登记）：**`L.UseEnglish` 的写方必须挂
    /// `[Collection("StaticRuntimeState")]`**。
    ///
    /// 背景：`L.UseEnglish` 是进程级静态状态（LocaleState 已并入 `StaticRuntimeState` 集合来串行化写方）。
    /// 集合只挡「同集合内串行」，挡不住「新写的测试类忘了挂集合」——那会重新打开跨集合竞态
    /// （表现为：单类恒绿、全量偶红、完成序一变就换人红）。
    ///
    /// **本条锁只管写方**（`L.UseEnglish =`）。间接读方（读 `L.T(...)` 但从不写开关的类）检测不到，
    /// 那属 `forge-g21` N-3 已裁定的 Core 中期方案（`ThreadStatic`/`AsyncLocal`），**不在源码锁能力内，
    /// 本批不扩**——宁要一把诚实的小锁，不要一把自称覆盖读方的假锁。
    /// </summary>
    public sealed class LocaleWriterCollectionLockTests
    {
        private const string CollectionAttribute = "[Collection(\"StaticRuntimeState\")]";

        /// <summary>写方判据：`L.UseEnglish =`（负向断言排除 `==`）。</summary>
        private static readonly Regex WriterRx = new Regex(@"L\.UseEnglish\s*=(?!=)", RegexOptions.Compiled);

        /// <summary>类声明锚点（只用于定位「写方所在的最内层类」）。</summary>
        private static readonly Regex ClassRx = new Regex(@"\bclass\s+([A-Za-z_][A-Za-z0-9_]*)", RegexOptions.Compiled);

        [Fact]
        public void AllLocaleWriters_AreInStaticRuntimeStateCollection()
        {
            var violations = new List<string>();
            int files = 0;
            int writers = 0;

            foreach (string path in TestSourceFiles())
            {
                files++;
                string text = File.ReadAllText(path);
                int fileWriters;
                violations.AddRange(FindViolations(Path.GetFileName(path), text, out fileWriters));
                writers += fileWriters;
            }

            Assert.True(violations.Count == 0,
                "L.UseEnglish 写方漏挂 [Collection(\"StaticRuntimeState\")]（跨集合并发会打开竞态）：\n  "
                + string.Join("\n  ", violations));
            // 覆盖率自锁：抽取/变更把扫描打空时，这里必须红，不许静默变绿
            Assert.True(files >= 400, "扫到的测试文件只有 " + files + " 个（< 400），疑似目录/通配失效");
            Assert.True(writers >= 20, "扫到的 L.UseEnglish 写方只有 " + writers + " 处（< 20），疑似判据失效");
        }

        [Fact]
        public void PositiveControl_KnownWriterFileIsDetectedAndClean()
        {
            string path = Path.Combine(RepoRoot(), "tests", "UnarmedHudLockTests.cs");
            Assert.True(File.Exists(path), "正控制靶文件缺失：" + path);
            int writers;
            var violations = FindViolations("UnarmedHudLockTests.cs", File.ReadAllText(path), out writers);
            Assert.True(writers > 0, "正控制失败：已知写方文件没被识别出任何写方（判据失效、锁会假绿）");
            Assert.Empty(violations);
        }

        [Fact]
        public void NegativeControl_RemovingCollectionAttributeMakesLockRed()
        {
            string path = Path.Combine(RepoRoot(), "tests", "UnarmedHudLockTests.cs");
            string text = File.ReadAllText(path);
            // 只在内存里摘掉集合标注（不写盘）：锁必须立刻报红，否则「命中却没检」= 假锁
            string mutated = text.Replace(CollectionAttribute + "\r\n", "")
                                 .Replace(CollectionAttribute + "\n", "")
                                 .Replace(CollectionAttribute, "");
            Assert.NotEqual(text, mutated);
            int writers;
            var violations = FindViolations("UnarmedHudLockTests.cs(mutated)", mutated, out writers);
            Assert.True(writers > 0, "变体里写方应仍在");
            Assert.NotEmpty(violations);

            // 变异靶还原对照组：原始文本必须仍然是 0 违规（防「判据恒红」的假绿变体）
            var original = FindViolations("UnarmedHudLockTests.cs", text, out writers);
            Assert.Empty(original);
        }

        [Fact]
        public void DoubleEqualsAndComments_AreNotWriters()
        {
            // `==` 是读比较，不是写；注释里的示例也不是写（237 处 L.UseEnglish 里大量是注释/断言）
            string readOnly = "class Sample\r\n{\r\n    void M() { bool x = L.UseEnglish == true; }\r\n}\r\n";
            int writers;
            Assert.Empty(FindViolations("readonly.cs", readOnly, out writers));
            Assert.Equal(0, writers);

            string commented = "class Sample\r\n{\r\n    // L.UseEnglish = false; 示例\r\n    /* L.UseEnglish = true; */\r\n}\r\n";
            Assert.Empty(FindViolations("commented.cs", commented, out writers));
            Assert.Equal(0, writers);

            string readerOnly = "class Sample\r\n{\r\n    string M() { return L.T(\"x\"); }\r\n}\r\n";
            Assert.Empty(FindViolations("reader.cs", readerOnly, out writers));
            Assert.Equal(0, writers);

            // 真写方（无集合）必须被抓 —— 与上面三条构成正反对照
            string writer = "class Sample\r\n{\r\n    void M() { L.UseEnglish = false; }\r\n}\r\n";
            var hit = FindViolations("writer.cs", writer, out writers);
            Assert.Equal(1, writers);
            Assert.Single(hit);
        }

        // ============================================================================================
        // 判据（纯函数，便于正反控制复用）
        // ============================================================================================

        /// <summary>
        /// 返回该文件里「写方所在类没挂 `[Collection("StaticRuntimeState")]`」的违规描述。
        /// 定位方式：写方位置 → 它之前**最近**的 class 声明 = 最内层类；该类的特性区段
        /// = （上一个 class 声明之后 .. 本 class 声明之前）。注释先剔（`SourceLockKit` 单源），
        /// 免得解释性注释把锁弄成假红。
        /// </summary>
        internal static List<string> FindViolations(string fileName, string text, out int writerCount)
        {
            var violations = new List<string>();
            writerCount = 0;
            if (string.IsNullOrEmpty(text)) return violations;

            // 两套等长靶面（索引可直接互用）：
            //   `code`      = 纯代码（剔注释 + 屏蔽字符串/字符字面量）⇒ 只用来找写方
            //                 （测试自己也常把 `L.UseEnglish = false` 写成字面量去断言别人，不屏蔽就是假红）；
            //   `codeNoCmt` = 只剔注释 ⇒ 用来找 `[Collection("StaticRuntimeState")]`，
            //                 因为那条特性里本身就带字符串字面量，被屏蔽后就认不出来了。
            string codeNoCmt = SourceLockKit.StripComments(text);
            string code = SourceLockKit.MaskStringLiterals(codeNoCmt);

            var classStarts = new List<int>();
            var classNames = new List<string>();
            foreach (Match m in ClassRx.Matches(code))
            {
                classStarts.Add(m.Index);
                classNames.Add(m.Groups[1].Value);
            }

            foreach (Match w in WriterRx.Matches(code))
            {
                writerCount++;
                int classSlot = -1;
                for (int i = 0; i < classStarts.Count; i++)
                {
                    if (classStarts[i] < w.Index) classSlot = i;
                    else break;
                }
                if (classSlot < 0)
                {
                    violations.Add(fileName + ":" + LineOf(code, w.Index) + " 写方不在任何 class 内（无法定位集合归属）");
                    continue;
                }
                int regionStart = classSlot > 0 ? classStarts[classSlot - 1] : 0;
                string attributeRegion = codeNoCmt.Substring(regionStart, classStarts[classSlot] - regionStart);
                if (attributeRegion.IndexOf(CollectionAttribute, StringComparison.Ordinal) >= 0) continue;
                violations.Add(fileName + ":" + LineOf(code, w.Index) + " 类 " + classNames[classSlot]
                               + " 写了 L.UseEnglish 却没有 [Collection(\"StaticRuntimeState\")]");
            }
            return violations;
        }

        private static int LineOf(string code, int index)
        {
            int line = 1;
            for (int i = 0; i < index && i < code.Length; i++) if (code[i] == '\n') line++;
            return line;
        }

        private static IEnumerable<string> TestSourceFiles()
        {
            string dir = Path.Combine(RepoRoot(), "tests");
            Assert.True(Directory.Exists(dir), "tests 目录不存在：" + dir);
            string[] files = Directory.GetFiles(dir, "*.cs", SearchOption.TopDirectoryOnly);
            Array.Sort(files, StringComparer.Ordinal);
            return files;
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
