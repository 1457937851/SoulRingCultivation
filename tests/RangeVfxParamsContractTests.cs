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
    /// 伤害范围可视化波次 G5（收口批 1）回归锁：**文档↔常量锁 + 线带造型「三份合一」负向锁**。
    ///
    /// <list type="number">
    /// <item><b>§17 文档↔常量</b>：`docs/参数契约.md` §17.1 常量表的每一行（常量名 ↔ 值）必须与 Core 常量逐位相等；
    ///   表行「含义」列**禁出现任何数字**（算例/端内测量值一律不准进表——这正是 §16 立过的规矩，
    ///   本节按同一范式复刻）。新增常量必须先在 <see cref="ExpectedConstant"/> 登记，否则计数锁红。</item>
    /// <item><b>三份合一</b>：`LineYSquash` / `LineCrossHalfSpan` 全仓声明**只许一份**（在 `AimFeedbackRules`）；
    ///   两个消费点（瞬时余留 / 引导指示器）必须引用单源，且禁再出现 `0.38f` / `0.25f` 字面量。
    ///   【规格同步 · Stage C】瞄准预览改用 band 贴图（skeleton_line）与带 UV 线带，不再消费旧垂直十字线带常量。</item>
    /// <item><b>玩家手册一句话</b>：引导技双层指示器的语义（内圈=进度、外圈=真实范围）必须在手册里能查到——
    ///   这是「所见即所伤」对玩家的承诺，删了就等于让玩家自己猜。</item>
    /// </list>
    ///
    /// 为什么另起文件而不塞进 RangeVfxTests：§17 收的是 G2/G3/G4/G8 **四片**的常量（四个不同 Core 文件），
    /// 塞进任一片的测试文件都会让「谁是这一节的机检真源」变得含糊。
    /// </summary>
    public sealed class RangeVfxParamsContractTests
    {
        // ============================================================================================
        // ① §17 文档↔常量锁
        // ============================================================================================

        [Fact]
        public void ParamsContractSection17_ConstantTableMatchesCoreConstants()
        {
            string table = ConstantTable17();

            // 表行格式「| `常量` / `常量` | 值 / 值 | 含义 |」——只读前两列（含义列不参与数值锁）
            int rows = 0;
            var names = new List<string>();
            foreach (string line in table.Replace("\r\n", "\n").Split('\n'))
            {
                if (!line.TrimStart().StartsWith("| `", StringComparison.Ordinal)) continue;
                string[] cells = line.Split('|');
                Assert.True(cells.Length >= 4, "§17.1 表行格式异常（少于三列）：" + line);
                var rowNames = BacktickedTokens(cells[1]);
                var rowValues = SlashSeparatedFloats(cells[2]);
                Assert.Equal(rowNames.Count, rowValues.Count);
                for (int i = 0; i < rowNames.Count; i++)
                {
                    // 期望值唯一真源 = Core 常量（本方法里的 switch 只是「名字 → 哪只常量」的映射表）
                    Assert.Equal(ExpectedConstant(rowNames[i]), rowValues[i], 4);
                    Assert.DoesNotContain(rowNames[i], names);   // 同名常量只许登记一次
                    names.Add(rowNames[i]);
                }
                rows++;
            }

            Assert.Equal(8, rows);
            Assert.Equal(18, names.Count);
        }

        [Fact]
        public void ParamsContractSection17_TableRowsCarryNoExamples()
        {
            // 「只钉常量、算例反向禁入」的机械实现：常量表的**含义列**不许出现任何数字。
            // 想写「前 70% 恒亮」这类算例，写进正文段落（不在锁面）；一旦塞进表行，锁立即红。
            string table = ConstantTable17();
            int checkedRows = 0;
            foreach (string line in table.Replace("\r\n", "\n").Split('\n'))
            {
                if (!line.TrimStart().StartsWith("| `", StringComparison.Ordinal)) continue;
                string[] cells = line.Split('|');
                var tail = new StringBuilder();
                for (int i = 3; i < cells.Length; i++) tail.Append(cells[i]).Append(' ');
                string meaning = tail.ToString();
                Assert.DoesNotContain("0", meaning);
                Assert.DoesNotContain("1", meaning);
                Assert.DoesNotContain("2", meaning);
                Assert.DoesNotContain("3", meaning);
                Assert.DoesNotContain("4", meaning);
                Assert.DoesNotContain("5", meaning);
                Assert.DoesNotContain("6", meaning);
                Assert.DoesNotContain("7", meaning);
                Assert.DoesNotContain("8", meaning);
                Assert.DoesNotContain("9", meaning);
                checkedRows++;
            }
            Assert.Equal(8, checkedRows);
        }

        [Fact]
        public void ParamsContractSection17_DeclaresSingleSourceAndBoundary()
        {
            // 文字存在性锁：单源落点、cfg 键、以及「端内未验证」的诚实登记必须写在节里（防后人误当已验收）
            string sec = Section17();
            Assert.Contains("AimFeedbackRules", sec);
            Assert.Contains("三份合一", sec);
            Assert.Contains("领域边界显示", sec);
            Assert.Contains("范围余留秒数", sec);
            Assert.Contains("范围余留并发上限", sec);
            Assert.Contains("自身增益光环显示", sec);
            Assert.Contains("施法瞄准模式", sec);
            Assert.Contains("不声称", sec);
        }

        // ============================================================================================
        // ② 线带造型「三份合一」负向锁
        // ============================================================================================

        [Fact]
        public void LineRibbonConstants_DeclaredExactlyOnce_InAimFeedbackRules()
        {
            string owner = "src/Core/AimFeedbackRules.cs";
            var declaring = new List<string>();
            foreach (string file in SourceFiles("src"))
            {
                string rel = RelativeToRepo(file);
                string code = SourceLockKit.StripComments(File.ReadAllText(file, Encoding.UTF8).Replace("\r\n", "\n"));
                Assert.False(code.Contains("const float LineYSquash =") && rel != owner,
                    "LineYSquash 只许在 " + owner + " 声明一份，发现第二份：" + rel);
                Assert.False(code.Contains("const float LineCrossHalfSpan =") && rel != owner,
                    "LineCrossHalfSpan 只许在 " + owner + " 声明一份，发现第二份：" + rel);
                Assert.False(code.Contains("static readonly float LineYSquash") && rel != owner,
                    "LineYSquash 的 readonly 变体也算第二份：" + rel);
                Assert.False(code.Contains("static readonly float LineCrossHalfSpan") && rel != owner,
                    "LineCrossHalfSpan 的 readonly 变体也算第二份：" + rel);
                if (code.Contains("const float LineYSquash =") || code.Contains("const float LineCrossHalfSpan =")) declaring.Add(rel);
            }
            Assert.Equal(new[] { owner }, declaring);
        }

        // 【规格同步 · Stage C】瞄准预览已换 skeleton_line 带 UV 线带（底部贴地，不再用旧垂直十字线带/抬升公式），
        // 消费点由三处收为两处（瞬时余留 + 引导双层指示器）。
        [Theory]
        [InlineData("src/RangeVfx.cs")]            // ① 瞬时技余留轮廓
        [InlineData("src/ChannelRangeVfx.cs")]     // ② 引导双层指示器
        public void LineRibbonConsumers_ReferenceSingleSource_AndCarryNoLiteral(string relative)
        {
            string code = SourceLockKit.StripComments(ReadRepoText(relative));
            Assert.Contains("AimFeedbackRules.LineYSquash", code);
            Assert.Contains("AimFeedbackRules.LineCrossHalfSpan", code);
            // 负向：消费点禁再写字面量（写回字面量 = 单源被绕过，改一处又忘另两处）
            Assert.DoesNotContain("0.38f", code);
            Assert.DoesNotContain("0.25f", code);
        }

        [Fact]
        public void AimPreview_StageC_NoLongerConsumesLegacyLineRibbonConstants()
        {
            // 【规格同步 · Stage C】瞄准预览只画 skeleton_line 贴地带（带 UV 线带网格），不得再回退旧垂直十字线带/菱形描边。
            string code = SourceLockKit.StripComments(ReadRepoText("src/AimFeedbackPreview.cs"));
            Assert.DoesNotContain("AimFeedbackRules.LineYSquash", code);
            Assert.DoesNotContain("AimFeedbackRules.LineCrossHalfSpan", code);
            Assert.DoesNotContain("ProcAssets.GetOrCreateLineRibbonMesh", code);
            Assert.DoesNotContain("ProcAssets.GetOrCreateConeSectorMesh", code);
            Assert.DoesNotContain("ProcAssets.GetOrCreateConeOutlineMesh", code);
            Assert.DoesNotContain("ProcAssets.GetOrCreateLineOutlineMesh", code);
        }

        [Fact]
        public void ChannelRangeRules_KeepsNoLineRibbonCopy()
        {
            // 引导规则类只保留「内/外圈 alpha + 进度换算」，线带造型常量的副本必须彻底消失
            string code = SourceLockKit.StripComments(ReadRepoText("src/Core/ChannelRangeRules.cs"));
            Assert.DoesNotContain("const float LineYSquash", code);
            Assert.DoesNotContain("const float LineCrossHalfSpan", code);
            Assert.DoesNotContain("0.38f", code);
            Assert.DoesNotContain("0.25f", code);
            // 迁移指针留着（防后人「以为丢了」再补一份回来）
            Assert.Contains("AimFeedbackRules.LineYSquash", ReadRepoText("src/Core/ChannelRangeRules.cs"));
        }

        [Fact]
        public void LineRibbonConstants_KeepContractValues()
        {
            // 值本身也是契约：抬升量 = 贴地间隙 + 半跨 × 压扁 × 带宽（这三种载体的贴地观感都挂在这两个数上）
            Assert.Equal(0.25f, AimFeedbackRules.LineYSquash);
            Assert.Equal(0.38f, AimFeedbackRules.LineCrossHalfSpan);
        }

        // ============================================================================================
        // ③ 玩家手册：引导技双层指示器一句话
        // ============================================================================================

        [Fact]
        public void PlayerManual_DocumentsChannelDualIndicator()
        {
            string manual = ReadRepoText("docs/玩家手册.md");
            Assert.Contains("内圈 = 引导进度，外圈 = 这一招的真实范围", manual);
            // 同一句里必须交代「外圈恒等于结算几何」——否则玩家会以为外圈也随进度长
            Assert.Contains("外圈恒等于实际结算几何", manual);
        }

        // ============================================================================================
        // §17 切片与解析工具（范式与 CameraLiftWiringLockTests §16 同源）
        // ============================================================================================

        /// <summary>取出 `docs/参数契约.md` 的 §17 全文（到下一个二级标题或文末为止）。</summary>
        private static string Section17()
        {
            string doc = ReadRepoText("docs/参数契约.md");
            int start = doc.IndexOf("## 17. 伤害范围可视化波次", StringComparison.Ordinal);
            Assert.True(start > 0, "参数契约.md 缺少 §17 标题（锁锚点失效，先修锚点再谈数值锁）");
            int next = doc.IndexOf("\n## ", start + 4, StringComparison.Ordinal);
            return next < 0 ? doc.Substring(start) : doc.Substring(start, next - start);
        }

        /// <summary>取 §17 内 17.1 常量表整段（从头到下一个 `### ` 标题）。</summary>
        private static string ConstantTable17()
        {
            string sec = Section17();
            int head = sec.IndexOf("### 17.1", StringComparison.Ordinal);
            Assert.True(head > 0, "§17 缺少 17.1 常量清单小节（锁锚点失效）");
            int next = sec.IndexOf("\n### ", head + 4, StringComparison.Ordinal);
            return next < 0 ? sec.Substring(head) : sec.Substring(head, next - head);
        }

        /// <summary>§17.1 常量名 → 期望值（唯一真源 = Core 常量；新增常量必须在这里登记，否则锁红）。</summary>
        private static float ExpectedConstant(string name)
        {
            switch (name)
            {
                // G2 领域常驻边界 + 瞬时技余留轮廓
                case "LingerSeconds": return RangeVfxBudgetRules.LingerSeconds;
                case "LingerHoldAlphaFraction": return RangeVfxBudgetRules.LingerHoldAlphaFraction;
                case "LingerAlpha": return RangeVfxBudgetRules.LingerAlpha;
                case "LingerMaxConcurrent": return RangeVfxBudgetRules.LingerMaxConcurrent;
                case "BoundaryAlpha": return RangeVfxBudgetRules.BoundaryAlpha;
                case "BoundaryBreathAmplitude": return RangeVfxBudgetRules.BoundaryBreathAmplitude;
                case "BoundaryBreathHz": return RangeVfxBudgetRules.BoundaryBreathHz;
                case "GroundGapMeters": return RangeVfxBudgetRules.GroundGapMeters;
                // G3 长按瞄准显示阈值
                case "AimShowDelay": return PreCastAimRules.AimShowDelay;
                // G4 引导双层指示器
                case "OuterAlpha": return ChannelRangeRules.OuterAlpha;
                case "InnerAlpha": return ChannelRangeRules.InnerAlpha;
                case "LineYSquash": return AimFeedbackRules.LineYSquash;
                case "LineCrossHalfSpan": return AimFeedbackRules.LineCrossHalfSpan;
                // G8 自身增益光环（注意：MaxAlpha 与 SpiritRingFloatRules.MaxAlpha 同名不同域，这里指光环那只）
                case "HaloRadiusMeters": return BuffHaloRules.HaloRadiusMeters;
                case "HaloHeightMeters": return BuffHaloRules.HaloHeightMeters;
                case "MaxAlpha": return BuffHaloRules.MaxAlpha;
                case "FadeInSec": return BuffHaloRules.FadeInSec;
                case "FadeOutSec": return BuffHaloRules.FadeOutSec;
                default: throw new Xunit.Sdk.XunitException("§17 常量表出现未登记的常量名：" + name);
            }
        }

        private static List<string> BacktickedTokens(string cell)
        {
            var parts = new List<string>(cell.Split('`'));
            var names = new List<string>();
            for (int i = 1; i < parts.Count; i += 2) names.Add(parts[i].Trim());
            return names;
        }

        private static List<float> SlashSeparatedFloats(string cell)
        {
            var list = new List<float>();
            foreach (string part in cell.Split('/'))
            {
                string token = part.Trim();
                if (token.Length == 0) continue;
                float v;
                Assert.True(float.TryParse(token, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out v), "§17.1 值不可解析：" + token);
                list.Add(v);
            }
            return list;
        }

        // ============================================================================================
        // IO 工具（与 RangeVfxTests / PreCastAimRulesTests 同口径：RepoRoot + 递归枚举）
        // ============================================================================================

        private static string ReadRepoText(string relative)
        {
            string path = Path.Combine(RepoRoot(), relative.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(path), "找不到文件：" + path);
            return File.ReadAllText(path, Encoding.UTF8).Replace("\r\n", "\n");
        }

        private static string RelativeToRepo(string absolute)
        {
            return Path.GetRelativePath(RepoRoot(), absolute).Replace('\\', '/');
        }

        private static List<string> SourceFiles(string relative)
        {
            var list = new List<string>();
            Collect(Path.Combine(RepoRoot(), relative), list);
            return list;
        }

        private static void Collect(string dir, List<string> sink)
        {
            if (!Directory.Exists(dir)) return;
            foreach (string file in Directory.GetFiles(dir, "*.cs")) sink.Add(file);
            foreach (string sub in Directory.GetDirectories(dir))
            {
                string name = Path.GetFileName(sub);
                if (name == "bin" || name == "obj") continue;
                Collect(sub, sink);
            }
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
