using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// UI 结构探针波 B6b：**源码接线锁 69 例**（规格 `ui-probe-wave-spec.md` §7.3 九组 3+7+2+15+15+14+7+3+3）
    /// + 24 条源码侧变异自测（M6–M28 含 M22a/M22b；**不新增 [Fact]**，全部作为所属锁例内的追加断言）。
    ///
    /// 口径（规格 §7.1 可测边界）：xUnit 只能读 `src/*.cs` 文本断言，运行时 UI 真值靠 `dd_uiprobe` 端内取证（B7）。
    /// 锁锚：B6a 报告 §8 定稿锚 + 裁决 §3 证据，本文件一律按 **内容锚** 定位（行号会漂）；`src` 锚是例外——
    /// 目录里的 `file:line` 是编译期常量，锁它指向的行确实含创建调用。
    ///
    /// 变异纪律（规格 §7.4）：变异**不落盘**，一律在内存副本上做字符串替换，再断言「同一把锁在副本上判红」；
    /// 每条变异另做括号/花括号配平检查，作为「变异自身可编译」的语法面证据（warnings-as-errors 连未用变量
    /// 都炸，M7 教训 ⇒ 变异不得写成 CS0168/括号失配类非法代码）。
    ///
    /// B6a 裁决 §1.5 锁设计约束（必守）：
    ///   ① Core 纯函数判据矩阵测试照常全量（B1 的 193 例，本文件零改动）；
    ///   ② 宿主接线锁**诚实锁近似形状**：`ResolveSelectedTab` / `ComputeConditionalHidden` 的近似支在 B6a
    ///      接线侧，本文件不写任何「端内 verdict 能检出选中残留 / 占用误隐藏」的断言；
    ///   ③ 数链不变：68 + 15 = 83；
    ///   ④ `hud.status` 只锁 `ProbeStatusWidgetTotal` 零消费，**禁**断言 `ProbeStatusWidgetActive` 被
    ///      ConsoleCommands 消费（格数判据归 B7，探针输出无格数承载面）。
    /// </summary>
    public sealed class UiProbeWiringLockTests
    {
        // ============================================================================================
        // 零、只读源码缓存与通用助手
        // ============================================================================================

        private static readonly Dictionary<string, string> SourceCache =
            new Dictionary<string, string>(StringComparer.Ordinal);

        /// <summary>规格 §6.3：宿主方法体禁自拼的行前缀（M16 的判据面）。</summary>
        private const string LinePrefix = "dd: uiprobe";

        private static string Src(params string[] parts)
        {
            string key = string.Join("/", parts);
            string cached;
            if (SourceCache.TryGetValue(key, out cached)) return cached;
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            string text = File.ReadAllText(path).Replace("\r\n", "\n");
            SourceCache[key] = text;
            return text;
        }

        private static string Host()
        {
            return Src("src", "ConsoleCommands.cs");
        }

        private static string CoreRules()
        {
            return Src("src", "Core", "UiProbeRules.cs");
        }

        private static string CoreCatalog()
        {
            return Src("src", "Core", "UiProbeCatalog.cs");
        }

        private static List<string> AllSrcRelativePaths()
        {
            var paths = new List<string>();
            string root = Path.Combine(RepoRoot(), "src");
            foreach (string file in Directory.GetFiles(root, "*.cs", SearchOption.TopDirectoryOnly))
                paths.Add(Path.Combine("src", Path.GetFileName(file)));
            string core = Path.Combine(root, "Core");
            if (Directory.Exists(core))
            {
                foreach (string file in Directory.GetFiles(core, "*.cs", SearchOption.TopDirectoryOnly))
                    paths.Add(Path.Combine("src", "Core", Path.GetFileName(file)));
            }
            paths.Sort(StringComparer.Ordinal);
            return paths;
        }

        private static string AllSrcText()
        {
            List<string> files = AllSrcRelativePaths();
            var sb = new StringBuilder();
            for (int i = 0; i < files.Count; i++)
            {
                sb.Append("\n// ==== ").Append(files[i]).Append(" ====\n");
                sb.Append(Src(files[i]));
            }
            return sb.ToString();
        }

        private static int CountOf(string text, string needle)
        {
            int count = 0;
            int at = 0;
            while ((at = text.IndexOf(needle, at, StringComparison.Ordinal)) >= 0)
            {
                count++;
                at += needle.Length;
            }
            return count;
        }

        private static string StripComments(string text)
        {
            return SourceLockKit.StripComments(text);
        }

        private static string MethodBody(string text, string signature)
        {
            return SourceLockKit.ExtractMethodBody(text, signature);
        }

        /// <summary>
        /// 单次字符串替换（规格 §7.4 变异纪律）：锚必须恰 1 次命中，否则变异无从谈起（Assert 直接红）。
        /// 副本只存在于内存，绝不落盘（`git checkout --` 会抹未提交改动的旧教训）。
        /// </summary>
        private static string MutateOnce(string text, string from, string to)
        {
            Assert.Equal(1, CountOf(text, from));
            return text.Replace(from, to);
        }

        /// <summary>
        /// 变异副本的「自身能编译」语法面证据：括号/花括号配平（跳过字符串、字符字面量与注释）。
        /// 只做配平不作类型检查——目的是排除把变异写成括号失配这类「锁红是因为代码非法」的假证据。
        /// </summary>
        private static void AssertBalanced(string snippet)
        {
            int paren = 0;
            int brace = 0;
            int i = 0;
            while (i < snippet.Length)
            {
                char c = snippet[i];
                if (c == '"')
                {
                    i++;
                    while (i < snippet.Length && snippet[i] != '"')
                    {
                        if (snippet[i] == '\\') i++;
                        i++;
                    }
                    i++;
                    continue;
                }
                if (c == '\'')
                {
                    i++;
                    while (i < snippet.Length && snippet[i] != '\'')
                    {
                        if (snippet[i] == '\\') i++;
                        i++;
                    }
                    i++;
                    continue;
                }
                if (c == '/' && i + 1 < snippet.Length && snippet[i + 1] == '/')
                {
                    int nl = snippet.IndexOf('\n', i);
                    i = nl < 0 ? snippet.Length : nl;
                    continue;
                }
                if (c == '/' && i + 1 < snippet.Length && snippet[i + 1] == '*')
                {
                    int close = snippet.IndexOf("*/", i, StringComparison.Ordinal);
                    i = close < 0 ? snippet.Length : close + 2;
                    continue;
                }
                if (c == '(') paren++;
                else if (c == ')') paren--;
                else if (c == '{') brace++;
                else if (c == '}') brace--;
                i++;
            }
            Assert.Equal(0, paren);
            Assert.Equal(0, brace);
        }

        private static bool BodyHasLinePrefix(string body)
        {
            return CountOf(body, LinePrefix) > 0;
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        // ============================================================================================
        // 一、注册（3 例）：只读注册 / 非 AdminCheat / 无别名（M23）
        // ============================================================================================

        [Fact]
        public void SourceLock_CommandIsRegisteredAsReadOnlyExactlyOnce()
        {
            // 规格 §7.3 注册组①：`RegisterReadOnly("dd_uiprobe"` 存在且恰 1 处。
            Assert.True(HasReadOnlyRegistration(Host()), "dd_uiprobe 必须以 RegisterReadOnly 注册且恰 1 处");
            Assert.Equal(1, CountOf(Host(), "RegisterReadOnly(\"dd_uiprobe\""));

            // 变异 M23：RegisterReadOnly → RegisterAdminCheat ⇒ 注册锁必红。
            string mutated = MutateOnce(Host(), "RegisterReadOnly(\"dd_uiprobe\"", "RegisterAdminCheat(\"dd_uiprobe\"");
            AssertBalanced(mutated);
            Assert.False(HasReadOnlyRegistration(mutated), "M23 存活：注册方式改成 AdminCheat 后注册锁没抓住");
        }

        [Fact]
        public void SourceLock_CommandIsNotRegisteredAsAdminCheat()
        {
            // 规格 §7.3 注册组②：只读探针不进作弊命令面。
            Assert.Equal(0, CountOf(AllSrcText(), "RegisterAdminCheat(\"dd_uiprobe\""));
        }

        [Fact]
        public void SourceLock_CommandHasNoAliasOrSecondRegistration()
        {
            // 规格 §7.3 注册组③：无别名 —— 全 src 里 "dd_uiprobe" 字面量只允许出现在唯一注册点。
            string all = AllSrcText();
            Assert.Equal(1, CountOf(all, "\"dd_uiprobe\""));
            Assert.Equal(1, CountOf(Host(), "\"dd_uiprobe\""));
            Assert.Equal(0, CountOf(all, "\"dd_uiprobe_"));
        }

        private static bool HasReadOnlyRegistration(string text)
        {
            return CountOf(text, "RegisterReadOnly(\"dd_uiprobe\"") == 1
                   && CountOf(text, "RegisterAdminCheat(\"dd_uiprobe\"") == 0;
        }

        // ============================================================================================
        // 二、分层（7 例）：9 builder 调用点 / 宿主零前缀 / 单一消费点 / Core 零 catch / Core 零引擎引用
        //                    / reason 常量 17 + 新格式零新增常量 + Core 变异敏感性 M1–M5
        //                    / 子命令 arg 守卫阈值（B7-D1，一例锁全 8 子命令，M27）
        // ============================================================================================

        [Fact]
        public void SourceLock_HostCallsAllNineCoreBuilders()
        {
            // 规格 §6.2 builder 清单 9 条（B1 4 + B2 追认 2 + B6a 3）：宿主只喂事实、行由 Core 拼。
            string host = Host();
            string[] builders =
            {
                "PanelLine", "ElementLine", "FailLine", "LayersLine", "LifecycleLine",
                "CensusLine", "PanelsSummaryLine", "CatsLine", "PathLine",
            };
            for (int i = 0; i < builders.Length; i++)
            {
                Assert.True(CountOf(host, "UiProbeRules." + builders[i] + "(") >= 1,
                    "宿主缺少 Core builder 调用点：" + builders[i]);
            }
            // 调用点都在唯一命令宿主里（禁第二份行拼装/第二个命令体）。
            Assert.Equal(0, CountOf(CoreRules(), "UiProbeRules.PanelLine("));
        }

        [Fact]
        public void SourceLock_HostMethodBodiesCarryNoLinePrefixLiteral()
        {
            // 规格 §6.3：行前缀只在 Core builder 里出现（M16）。
            string host = Host();
            for (int i = 0; i < ProbeMethods.Length; i++)
            {
                string body = MethodBody(host, "private static void " + ProbeMethods[i] + "(");
                Assert.False(BodyHasLinePrefix(body), "宿主方法体自拼了行前缀：" + ProbeMethods[i]);
            }
            Assert.Equal(0, CountOf(host, LinePrefix));

            // 变异 M16：在 DdUiProbePanels 体首插一行自拼前缀 ⇒ 禁前缀锁必红。
            string body0 = MethodBody(host, "private static void DdUiProbePanels(");
            string mutatedBody = MutateOnce(body0, "var panels = UiProbeCatalog.Panels;",
                "t.AddString(\"dd: uiprobe el=\" + count);\n                var panels = UiProbeCatalog.Panels;");
            AssertBalanced(mutatedBody);
            Assert.True(BodyHasLinePrefix(mutatedBody), "M16 存活：宿主自拼前缀没被禁前缀锁抓住");
        }

        [Fact]
        public void SourceLock_ElementDispatchHasSingleConsumptionPoint()
        {
            // 规格 §10 B6b 行：单一消费点 `CountOccurrences==1` 三处 + present 判定单源。
            string host = Host();
            // ① 元素分派：ResolveElementAccess 定义 1 + 调用 2（B6a §5.1 唯一分派点，禁第二份 key→字段分派）。
            Assert.Equal(1, CountOf(host, "private static UiProbeElementAccess ResolveElementAccess("));
            Assert.Equal(3, CountOf(host, "ResolveElementAccess("));
            // ② 单元素探测：ProbeElement(spec, …) 定义 1，全部经它取字段（4 个调用点）。
            Assert.Equal(1, CountOf(host, "private static UiProbeElementState ProbeElement("));
            Assert.Equal(4, CountOf(host, "= ProbeElement(spec,"));
            // ③ 面板取数：CollectPanelFacts 定义 1 + 调用 5（面板行 / 元素行 / lifecycle / census / path）。
            Assert.Equal(1, CountOf(host, "private static UiProbePanelFacts CollectPanelFacts("));
            Assert.Equal(6, CountOf(host, "CollectPanelFacts("));
            // present 判定单源（D-1 假绿边角）：present 布尔只有 DdUiProbeElementPresent 一处算。
            Assert.Equal(1, CountOf(host, "private static bool DdUiProbeElementPresent("));

            // ---- 波 2 真源锁（取代波 1 近似形状锁，规格 §5.4-3 / §7.2#1）。**锁接线形状，不声称检出力**：
            // tab_selected 支只从宿主桥取真源（7 个符号覆盖 8 桥 9 方法；ProbeActiveCharTab 一条覆盖三键），
            // inverse 支仍读**公开** `CraftingTabHost.Instance.IsCharacterModeActive`（真源独立），
            // hud.quick 支只读 `host.ProbeCellOccupied(index)`（占用缓存与 act 无派生关系 ⇒ 非循环判据）。
            // 近似支（interactable == false）与旧签名（bool? interactable）已删，用 DoesNotContain 钉死。
            string resolveTab = MethodBody(host, "private static bool ResolveSelectedTab(UiProbeElementSpec element, int index)");
            Assert.Contains("CraftingTabHost.ProbeActiveCharTab", resolveTab);
            Assert.Contains("ProbeActiveDetailTab", resolveTab);
            Assert.Contains("SkillForgePanel.ProbeCategorySelected", resolveTab);
            // 批 C P3a：forge.tier{i} 族退役 ⇒ 宿主桥不再有 ProbeTierSelected 支
            Assert.DoesNotContain("ProbeTierSelected", resolveTab);
            Assert.Contains("PresentationResourcePicker.ProbeActiveCategory", resolveTab);
            Assert.Contains("PhantomChoicePanel.ProbeActiveSound", resolveTab);
            Assert.Contains("PhantomChoicePanel.ProbeActivePose", resolveTab);
            Assert.Contains("UiProbeCatalog.ExpectAlwaysEnabled", resolveTab);              // 保留波 1 :308（MIN-14）
            Assert.Contains("UiProbeCatalog.ExpectTabSelectedInverse", resolveTab);        // 保留波 1 :309（MIN-14）
            Assert.Contains("CraftingTabHost.Instance.IsCharacterModeActive", resolveTab); // inverse 支真源不变
            Assert.DoesNotContain("interactable == false", resolveTab);                    // 近似支已删
            Assert.DoesNotContain("bool? interactable", resolveTab);                       // 旧签名已删
            string condHidden = MethodBody(host, "private static void ComputeConditionalHidden(");
            Assert.Contains("case \"hud.quick\":", condHidden);
            Assert.Contains("host.ProbeCellOccupied(index)", condHidden);
            Assert.Contains("conditionalHidden = !host.ProbeCellOccupied(", condHidden);
            Assert.DoesNotContain("conditionalHidden = !act;", condHidden);
            Assert.Contains("conditionalHidden ? \"slot_empty\" : null", condHidden);

            // ---- HUD stale 窄版（波 2 W2-B；规格 §4.1-§4.3 + §7.3「HUD stale 窄版」行）：
            //      ① DouluoHud 内 ProbeStaleRef 恰 1（StripComments 后计 = 唯一代码声明；⑩ 注释里的提法不计）；
            //      ② 9 个长生命周期字段逐项入判（全部单次创建 + 仅 SetActive，规格 §4.1 清单）；
            //      ③ spiritBarRoot 排除（有产品 Destroy 重建路径；真实理由 = 不与会重建的字段耦合）；
            //      ④ case "hud" 装配 facts.StaleRef = host.ProbeStaleRef 恰 1（面板行 absent 的唯一观测面）。
            string hud = Src("src", "DouluoHud.cs");
            Assert.Equal(1, CountOf(StripComments(hud), "ProbeStaleRef"));
            Assert.Equal(1, CountOf(hud, "public bool ProbeStaleRef"));
            string staleBody = MethodBody(hud, "public bool ProbeStaleRef");
            string[] staleFields =
            {
                "canvasGo", "skillBarRoot", "xpBarRoot", "gridRoot", "quickbar",
                "channelCounter", "absorbBarRoot", "awakenHint", "soulActivateBadgeBg",
            };
            for (int i = 0; i < staleFields.Length; i++)
            {
                Assert.Contains("IsDestroyedButNotNull(" + staleFields[i] + ")", staleBody);
            }
            Assert.DoesNotContain("IsDestroyedButNotNull(spiritBarRoot)", hud);
            string collectFacts = MethodBody(host, "private static UiProbePanelFacts CollectPanelFacts(");
            Assert.Equal(1, CountOf(collectFacts, "facts.StaleRef = host.ProbeStaleRef;"));
            int hudCaseAt = collectFacts.IndexOf("case \"hud\":", StringComparison.Ordinal);
            Assert.True(hudCaseAt >= 0, "CollectPanelFacts 缺 case \"hud\" 分支");
            int nextCaseAt = collectFacts.IndexOf("case \"", hudCaseAt + 10, StringComparison.Ordinal);
            Assert.True(nextCaseAt > hudCaseAt, "case \"hud\" 后没有下一个 case（结构异常）");
            string hudCaseBlock = collectFacts.Substring(hudCaseAt, nextCaseAt - hudCaseAt);
            Assert.Contains("facts.StaleRef = host.ProbeStaleRef;", hudCaseBlock);

            // ---- B7-D2（裁决 §2.3 / R7-1）：hud.spirit 满值自隐藏支。并入本例（R5-2 并入先例，零新增 [Fact]）：
            //      与 RefreshSpirit（`DouluoHud.cs:774-783`）同源输入 + Core 常量单源阈值（禁魔法数 0.5f）
            //      + `!act` 门（宽限期 act=1 ⇒ cond=none）+ `Mathf.Max(1f, …)` 防 max=0。
            Assert.True(SpiritBranchShapeHolds(condHidden), "hud.spirit 支缺失或与 RefreshSpirit 不同源（B7-D2 回归）");

            // 变异 M28：把 spirit 支的 cond token 篡改成 "none" ⇒ 上面的形状锁必红
            //（删整支同样必红：predicate 以 `case "hud.spirit":` 定位，定位失败直接 false）。
            string m28 = MutateOnce(condHidden, "cond = conditionalHidden ? \"spirit_full\" : null;",
                "cond = conditionalHidden ? \"none\" : null;");
            AssertBalanced(m28);
            Assert.False(SpiritBranchShapeHolds(m28), "M28 存活：spirit_full 篡改成 none 后形状锁没抓住");

            // ---- 波 2 W2-F：证据访问器 E1-E3 + ProbeFeatureOff（26 区段）存在恰 1（规格 §3.1b / §6.3 / §9 F 行） ----
            // 闭 W2-E 的「边界冲突」：三访问器与 skillforge 区段谓词由 F 微补丁补齐，此处钉死存在性与消费面。
            string forge = Src("src", "SkillForgePanel.cs");
            Assert.Equal(1, CountOf(forge, "public static bool ProbeTrialEntryVisible"));
            Assert.Equal(1, CountOf(forge, "public static bool ProbeClearConfirmOverlayActive"));
            Assert.Equal(1, CountOf(forge, "public static bool ProbeShareOverlayActive"));
            Assert.Equal(1, CountOf(forge, "public static bool ProbeFeatureOff(string section)"));
            // E4/E5（C2/C3 交付，本批同表复核）：各恰 1 定义 + 转调现有真源（s_confirmOverlay / CategoryNames）。
            Assert.Equal(1, CountOf(Src("src", "AdminPanel.cs"), "public static bool ProbeConfirmOverlayActive"));
            Assert.Equal(1, CountOf(Src("src", "PresentationResourcePicker.cs"), "public static int ProbeActiveCategoryCount"));
            // 三访问器一律转调现有私有真源（禁第二份状态）：TrialCastVisible / s_confirmOverlay / s_shareOverlay。
            Assert.Contains("return TrialCastVisible;", MethodBody(forge, "public static bool ProbeTrialEntryVisible"));
            Assert.Contains("s_confirmOverlay != null && s_confirmOverlay.gameObject.activeSelf",
                MethodBody(forge, "public static bool ProbeClearConfirmOverlayActive"));
            Assert.Contains("s_shareOverlay != null && s_shareOverlay.gameObject.activeSelf",
                MethodBody(forge, "public static bool ProbeShareOverlayActive"));
            // 证据支消费（ConsoleCommands 唯一两处）：trial / clearconfirm / share 三支 + feature_off 单源分派。
            string condPanel = MethodBody(host, "private static void ComputeConditionalHiddenPanel(");
            Assert.Contains("SkillForgePanel.ProbeTrialEntryVisible", condPanel);
            Assert.Contains("SkillForgePanel.ProbeClearConfirmOverlayActive", condPanel);
            Assert.Contains("SkillForgePanel.ProbeShareOverlayActive", condPanel);
            Assert.Contains("\"trial_hidden\"", condPanel);
            Assert.True(CountOf(condPanel, "\"overlay_closed\"") >= 2);
            Assert.Contains("SkillForgePanel.ProbeFeatureOff(section)", MethodBody(host, "private static bool ComputeFeatureOff("));
            // 26 区段「目录登记集合 == switch 字面集合」双锁（杀「只补几支就交差」）：缺一支或多一支都红。
            var sectionsInCatalog = new HashSet<string>(StringComparer.Ordinal);
            foreach (UiProbeElementSpec spec in UiProbeCatalog.Elements)
            {
                if (string.Equals(spec.Panel, "skillforge", StringComparison.Ordinal)
                    && !string.IsNullOrEmpty(spec.FeatureSection))
                {
                    sectionsInCatalog.Add(spec.FeatureSection);
                }
            }
            string featureOffBody = MethodBody(host, "private static bool ComputeFeatureOff(");
            string featureOffSwitch = MethodBody(forge, "public static bool ProbeFeatureOff(string section)");
            var sectionsInSwitch = new HashSet<string>(StringComparer.Ordinal);
            Match sm = Regex.Match(featureOffSwitch, "case \"([a-z_.]+)\":");
            while (sm.Success)
            {
                sectionsInSwitch.Add(sm.Groups[1].Value);
                sm = sm.NextMatch();
            }
            // 批 C P3b（19 编辑器归位·56 锚逐区段处置）独立复算：
            //   目录区段 25 → **11**（13 假功能区段整体退役 + embedded 唯二锚的宿主编辑器三处全撤后无卡载体）；
            //   宿主 switch 26 → **13**（11 目录区段 + phase 死 case 保留 + embedded 死 case 保留）。
            // 批 C P3c（撤专家 raw）：`payload` / `stageparam` 两个区段随旧字典编辑器的七个锚一起**从目录消失**
            // （区段 id 只剩宿主 switch 里的死 case）⇒ 目录区段 11 → 9；switch 仍 13（死 case 白名单已登记）。
            // R-s2 s2e：+1 区段 libraryreject（拒收门红字行）⇒ 目录区段 9 → 10、switch 13 → 14。
            // D-19 阶段1 诊断探针：+1 区段 dropdown.trigger（触发器只在浮层展开期在册）⇒ 目录 10 → 11、switch 14 → 15。
            Assert.Equal(11, sectionsInCatalog.Count);
            Assert.Equal(15, sectionsInSwitch.Count);
            // 区段退役白名单：目录已无该区段的登记条目，但宿主 switch 仍留 case（死代码，不参与判红）。
            //   先例 = phase（片 4a 相位卡退役）；批 C P3b 追加 13 假功能区段 + embedded（共 15）。
            var retiredSections = new HashSet<string>(StringComparer.Ordinal)
            {
                "phase",
                // 13 假功能（只撤 UI 编辑面；机制代码 13/13 活，删除动作归退役批）
                "gate", "year", "slotreplace", "truebody", "environment", "interruptmatrix", "segment",
                "modifier", "combo", "castqueue", "resconvert", "emptycast", "passivelink",
                // embedded：「内嵌载荷行助手」三宿主（empower 卡版无该助手 / empty_cast 退役 / toggle 退役）
                // 全撤后无任何卡载体 ⇒ 诚retired（R2 记 12 的前提是 embedded 有载体，本片实读不成立）。
                "embedded",
                // 批 C P3c（撤专家 raw）：`payload` / `stageparam` 两个区段锚（添加参数行 / 旧倍率行 / 旧参数行）
                // 随宿主方法整簇删除 ⇒ 目录零条目；宿主 switch 的 case 与 phase/embedded 同口径保留（死代码，
                // 谓词仍指向真实卡视图，不参与判红）。
                "payload", "stageparam",
            };
            foreach (string section in sectionsInCatalog)
            {
                Assert.True(sectionsInSwitch.Contains(section), "ProbeFeatureOff 缺区段：" + section);
            }
            foreach (string section in sectionsInSwitch)
            {
                Assert.True(sectionsInCatalog.Contains(section) || retiredSections.Contains(section),
                    "ProbeFeatureOff 多出未登记区段：" + section);
            }
            Assert.Contains("return SkillForgePanel.ProbeFeatureOff(section);", featureOffBody);

            // ---- 波 2 W2-F：族基数单一消费点（§2.2 末条 / §7.3）：ConsoleCommands 内 FamilyCount 直调恰 1 ----
            Assert.Equal(1, CountOf(host, "UiProbeCatalog.FamilyCount("));
            Assert.Equal(1, CountOf(host, "private static int ResolveFamilyCount("));
            Assert.Equal(5, CountOf(host, "ResolveFamilyCount("));      // 定义 1 + 调用 4（census / els-cats / els-all / 面板行）
            Assert.Contains("return UiProbeCatalog.FamilyCount(", MethodBody(host, "private static int ResolveFamilyCount("));

            // ---- 波 2 W2-F 变异 M29-M32（每条锁至少一变异，全部副本字符串替换、可编译、真抓）----
            // M29（MAJ-8 可编译形）：forge.cat 支求真源被换成 `return index == 0;` ⇒ 7 真源 Contains 必红。
            Assert.True(ResolveTabShapeHolds(resolveTab), "ResolveSelectedTab 真源形状不符（M29 基准）");
            string m29 = MutateOnce(resolveTab, "return SkillForgePanel.ProbeCategorySelected(index);", "return index == 0;");
            AssertBalanced(m29);
            Assert.False(ResolveTabShapeHolds(m29), "M29 存活：forge.cat 真源被替成 index == 0 后没抓住");
            // M30：hud.quick 支退回 act 派生（循环判据）⇒ condHidden 侧必红。
            Assert.True(HudQuickShapeHolds(condHidden), "hud.quick 支形状不符（M30 基准）");
            string m30 = MutateOnce(condHidden, "conditionalHidden = !host.ProbeCellOccupied(index);",
                "conditionalHidden = !act;");
            AssertBalanced(m30);
            Assert.False(HudQuickShapeHolds(m30), "M30 存活：hud.quick 退回 !act 派生后没抓住");
            // M31：ProbeStaleRef 字段清单里 soulActivateBadgeBg 换回 spiritBarRoot ⇒ 排除锁必红。
            Assert.True(StaleFieldListHolds(staleBody), "ProbeStaleRef 字段清单不符（M31 基准）");
            string m31 = MutateOnce(staleBody, "IsDestroyedButNotNull(soulActivateBadgeBg)",
                "IsDestroyedButNotNull(spiritBarRoot)");
            AssertBalanced(m31);
            Assert.False(StaleFieldListHolds(m31), "M31 存活：spiritBarRoot 混进字段清单后没抓住");
            // M32：删 `case "hud"` 的 facts.StaleRef 装配 ⇒ 恰 1 断言必红（面板行 absent 失去唯一观测面）。
            string m32 = MutateOnce(collectFacts, "facts.StaleRef = host.ProbeStaleRef;", "");
            AssertBalanced(m32);
            Assert.Equal(0, CountOf(m32, "facts.StaleRef = host.ProbeStaleRef;"));
            Assert.Equal(1, CountOf(collectFacts, "facts.StaleRef = host.ProbeStaleRef;"));
            // M36：ConsoleCommands 内多调一次 UiProbeCatalog.FamilyCount( ⇒ 单一消费点锁必红。
            string m36 = MutateOnce(host,
                "return UiProbeCatalog.FamilyCount(element.Family, maxSlots, ProbeHostFamilyCount(element.Panel, element.Family));",
                "UiProbeCatalog.FamilyCount(element.Family, maxSlots, 0);\n            return UiProbeCatalog.FamilyCount(element.Family, maxSlots, ProbeHostFamilyCount(element.Panel, element.Family));");
            AssertBalanced(m36);
            Assert.Equal(2, CountOf(m36, "UiProbeCatalog.FamilyCount("));
        }

        // W2-F：`ResolveSelectedTab` 真源形状 predicate（锁与变异 M29 **共用**同一 predicate）。
        private static bool ResolveTabShapeHolds(string resolveTab)
        {
            return resolveTab.Contains("CraftingTabHost.ProbeActiveCharTab")
                && resolveTab.Contains("ProbeActiveDetailTab")
                && resolveTab.Contains("SkillForgePanel.ProbeCategorySelected")
                // 批 C P3a：forge.tier{i} 族退役 ⇒ 宿主桥**不得**再有 ProbeTierSelected 支（反向锁）
                && !resolveTab.Contains("ProbeTierSelected")
                && resolveTab.Contains("PresentationResourcePicker.ProbeActiveCategory")
                && resolveTab.Contains("PhantomChoicePanel.ProbeActiveSound")
                && resolveTab.Contains("PhantomChoicePanel.ProbeActivePose")
                && resolveTab.Contains("UiProbeCatalog.ExpectAlwaysEnabled")
                && resolveTab.Contains("UiProbeCatalog.ExpectTabSelectedInverse")
                && resolveTab.Contains("CraftingTabHost.Instance.IsCharacterModeActive")
                && !resolveTab.Contains("interactable == false")
                && !resolveTab.Contains("bool? interactable");
        }

        // W2-F：`hud.quick` 支形状 predicate（占用真源与 act 无派生关系；锁与变异 M30 共用）。
        private static bool HudQuickShapeHolds(string condHidden)
        {
            return condHidden.Contains("case \"hud.quick\":")
                && condHidden.Contains("host.ProbeCellOccupied(index)")
                && condHidden.Contains("conditionalHidden = !host.ProbeCellOccupied(")
                && !condHidden.Contains("conditionalHidden = !act;")
                && condHidden.Contains("conditionalHidden ? \"slot_empty\" : null");
        }

        // W2-F：`ProbeStaleRef` 9 字段清单 predicate（spiritBarRoot 被排除；锁与变异 M31 共用）。
        private static bool StaleFieldListHolds(string staleBody)
        {
            string[] fields =
            {
                "canvasGo", "skillBarRoot", "xpBarRoot", "gridRoot", "quickbar",
                "channelCounter", "absorbBarRoot", "awakenHint", "soulActivateBadgeBg",
            };
            for (int i = 0; i < fields.Length; i++)
            {
                if (!staleBody.Contains("IsDestroyedButNotNull(" + fields[i] + ")")) return false;
            }
            return !staleBody.Contains("IsDestroyedButNotNull(spiritBarRoot)");
        }

        /// <summary>
        /// B7-D2（裁决 §2.3 / R7-1）：`hud.spirit` 满值自隐藏支形状（**锁与变异共用同一 predicate**）。
        /// 要点：① 阈值只引用 Core 常量 `HudViewModel.SpiritBarRefillThreshold`（禁魔法数 0.5f）；
        /// ② `!act` 门 ⇒ cond 只挂 act=0 行（宽限期 act=1 cond=none）；③ `!alwaysShow` ⇒ 常驻态被隐藏仍判 bad
        /// （假绿防线）；④ `Mathf.Max(1f, …)` 与 RefreshSpirit 同形防 max=0；⑤ 不读私有 `s_spiritShowUntil`
        /// （不可读，`!act` 门已覆盖宽限期）。
        /// </summary>
        private static bool SpiritBranchShapeHolds(string body)
        {
            int at = body.IndexOf("case \"hud.spirit\":", StringComparison.Ordinal);
            if (at < 0) return false;
            string tail = body.Substring(at);
            return tail.Contains("var soul = SoulState.Local;")
                && tail.Contains("DouluoPlugin.CfgSpiritBarAlwaysShow != null && DouluoPlugin.CfgSpiritBarAlwaysShow.Value")
                && tail.Contains("bool awakened = soul != null && soul.IsAwakened;")
                && tail.Contains("float max = soul != null ? Mathf.Max(1f, soul.SpiritMax) : 1f;")
                && tail.Contains("bool full = soul != null && soul.Spirit >= max - HudViewModel.SpiritBarRefillThreshold;")
                && tail.Contains("conditionalHidden = !act && awakened && !alwaysShow && full;")
                && tail.Contains("cond = conditionalHidden ? \"spirit_full\" : null;")
                && CountOf(tail, "0.5f") == 0;
        }

        [Fact]
        public void SourceLock_CoreFilesHaveZeroCatch()
        {
            // 规格 §6.4 / §6.1：Core 两新文件都不在 Gate b 基线 ⇒ 一个 catch 都不许（M18）。
            string core = CoreRules();
            Assert.Equal(0, CountOf(StripComments(core), "catch"));
            Assert.Equal(0, CountOf(StripComments(CoreCatalog()), "catch"));

            string withCatch = MutateOnce(core, "if (cfgOff) return ReasonAbsentCfgOff;",
                "if (cfgOff) { try { } catch { } return ReasonAbsentCfgOff; }");
            AssertBalanced(withCatch);
            Assert.True(CountOf(StripComments(withCatch), "catch") > 0, "M18 存活：Core 加 catch 后零 catch 锁没抓住");
        }

        [Fact]
        public void SourceLock_CoreFilesReferenceNoEngineAssembly()
        {
            // 规格 §6.1：Core 零 UnityEngine / BepInEx / Valheim 引用（分层硬边界）。
            string[] forbidden = { "using UnityEngine", "using BepInEx", "UnityEngine.", "BepInEx.", "Valheim." };
            string core = CoreRules() + "\n" + CoreCatalog();
            for (int i = 0; i < forbidden.Length; i++)
            {
                Assert.Equal(0, CountOf(core, forbidden[i]));
            }
        }

        [Fact]
        public void SourceLock_ReasonTableStaysEighteenAndNewBuildersAddNoReason()
        {
            // 波 2 §6.3：reason 表 17 → 18（+ absent_feature_off，元素级第六成因）；
            // builder 三格式**禁新增 reason 常量**（新增语义必须先加常量，波 1 §6.2 口径不变）。
            Assert.Equal(18, UiProbeRules.ReasonTable.Count);
            Assert.Equal(18, CountOf(CoreRules(), "public const string Reason"));

            // 五个 builder（含追认两条与 B6a 三格式）只允许**各一行一个前缀**，且不属任何 reason
            //（禁新增 reason 常量，规格 §6.2 共同硬约束）。
            string[] builders =
            {
                "PanelsSummaryLine", "CatsLine", "PathLine", "LifecycleLine", "CensusLine",
            };
            for (int i = 0; i < builders.Length; i++)
            {
                string body = MethodBody(CoreRules(), "public static string " + builders[i] + "(");
                Assert.Equal(1, CountOf(body, LinePrefix));
                Assert.Equal(0, CountOf(body, "Reason"));
            }

            // ---- Core 纯函数变异敏感性 M1–M5（规格 §7.4；不新增 [Fact]。B1 的 Core 测试文件在本批冻结，
            //      故随本「Core 纪律」例落地，逐条证明对应行为锁能抓）。
            AssertCoreMutationSensitivity();
        }

        /// <summary>
        /// M1–M5：Core 是编译后的纯函数，测试内不能执行「变异副本」，故按两级证据落：
        /// ① 变异锚在真实源码里恰 1 次命中（Replace 成功、副本配平）；② 该函数对判别输入的**真实返回值已被
        /// B1/本批断言钉死**，而变异后的锚文本指向另一个返回值 ⇒ 原断言必红（锁自称≠锁有效）。
        /// </summary>
        private static void AssertCoreMutationSensitivity()
        {
            string core = CoreRules();

            // M1 ParseSub：panels / panel 两支互换 ⇒ 解析组对 "panels"→Panels 的断言必红。
            string m1 = MutateOnce(core, "case \"panels\": return UiProbeSub.Panels;",
                "case \"panels\": return UiProbeSub.Panel;");
            AssertBalanced(m1);
            Assert.Contains("case \"panels\": return UiProbeSub.Panel;", m1);
            Assert.Equal(UiProbeRules.UiProbeSub.Panels, UiProbeRules.ParseSub("panels"));
            Assert.Equal(UiProbeRules.UiProbeSub.Panel, UiProbeRules.ParseSub("panel"));

            // M2 ResolveAbsent：not_built / build_failed 两个返回互换 ⇒ absent 组成因 token 断言必红。
            string m2 = MutateOnce(core, "return present ? ReasonAbsentBuildFailed : ReasonAbsentNotBuilt;",
                "return present ? ReasonAbsentNotBuilt : ReasonAbsentBuildFailed;");
            AssertBalanced(m2);
            Assert.Contains("return present ? ReasonAbsentNotBuilt : ReasonAbsentBuildFailed;", m2);
            Assert.Equal(UiProbeRules.ReasonAbsentBuildFailed,
                UiProbeRules.ResolveAbsent(false, true, 1, false, true, false));
            Assert.Equal(UiProbeRules.ReasonAbsentNotBuilt,
                UiProbeRules.ResolveAbsent(false, true, 0, false, false, false));

            // M3 ResolveVerdict：decorative_button 分支不再判 chains≠none ⇒ 判据矩阵对「未登记接线」的断言必红。
            const string decorativeBranch =
                "if (!IsNoChains(chains)) return VerdictBad;\n                    if (interactable != true) return VerdictBad;\n                    if (shown && !act) return VerdictBad;";
            string m3 = MutateOnce(core, decorativeBranch,
                "if (interactable != true) return VerdictBad;\n                    if (shown && !act) return VerdictBad;");
            AssertBalanced(m3);
            Assert.Equal(UiProbeRules.VerdictBad, UiProbeRules.ResolveVerdict(
                UiProbeCategory.DecorativeButton, true, true, "A", true, false,
                UiProbeRules.UiProbeTabRule.AlwaysEnabled, true, false));

            // M4 ResolveSortRel：期望写死「inv+50」（附录 C-9 的错误口径）⇒ sortRel 组必红。
            string m4 = MutateOnce(core, "int expected = PhantomChoiceSorting.Raise(invGuiSort.Value, margin, fallback);",
                "int expected = invGuiSort.Value + 50;");
            AssertBalanced(m4);
            Assert.Contains("int expected = invGuiSort.Value + 50;", m4);
            // 判别输入：fallback 主导（inv=100, margin=50, fallback=400）⇒ 正确期望 400，裸 delta 得 150。
            Assert.Equal("1", UiProbeRules.ResolveSortRel(400, 100, 50, 400));
            Assert.Equal("0", UiProbeRules.ResolveSortRel(150, 100, 50, 400));

            // M5 ElementLine：interactable 三元用 BoolToken(默认 false) 输出 0 而非 na ⇒ 行拼装组必红。
            string m5 = MutateOnce(core, ".Append(\" interactable=\").Append(InteractableToken(fields.Interactable))",
                ".Append(\" interactable=\").Append(InteractableToken(fields.Interactable ?? false))");
            AssertBalanced(m5);
            Assert.Contains("fields.Interactable ?? false", m5);
            var noButton = new UiProbeRules.UiProbeElementFields
            {
                Key = "hud.badge",
                Category = UiProbeCategory.BareKeyArea,
                Chains = "none",
                Expect = "struct_only",
                Verdict = UiProbeRules.VerdictOk,
                Act = true,
                Interactable = null,
                ButtonState = "present",
                Src = "src/DouluoHud.cs:332",
            };
            Assert.Contains("interactable=na", UiProbeRules.ElementLine(noButton));
        }

        [Fact]
        public void SourceLock_SubcommandArgGuardsMatchArgvConvention()
        {
            // B7-D1（裁决 §1.2 / §1.4）：`int count = args.Length` **含命令名**（argv[0]），子命令在 argv[1]，
            // 子命令参数从 argv[2] 起 ⇒「子命令后零参数」的 panels / layers 守卫必须是 `count > 2`。
            // 修复前这两处误写 `count > 1`（显式 `dd_uiprobe panels` / `dd_uiprobe layers` 恒 bad_args）；
            // 其余 6 子命令阈值当日正确但同样无锁——一例锁全 8 个（防未来回归、防改计数约定绕过守卫）。
            string host = Host();
            Assert.Contains("int count = args.Length;", host);
            Assert.Contains("string rawSub = count > 1 ? argv[1] : null;", host);

            // ① 零额外参数族（panels / layers）：只允许 `count > 2`。
            string panels = MethodBody(host, "private static void DdUiProbePanels(");
            Assert.True(ZeroArgGuardHolds(panels), "panels 守卫应为 count > 2（B7-D1）");
            string layers = MethodBody(host, "private static void DdUiProbeLayers(");
            Assert.True(ZeroArgGuardHolds(layers), "layers 守卫应为 count > 2（B7-D1）");

            // ② 单参数族（panel / lifecycle / census / path）：`< 3` 缺参 + `> 3` 多余参。
            string[] singleArg = { "DdUiProbePanel", "DdUiProbeLifecycle", "DdUiProbeCensus", "DdUiProbePath" };
            for (int i = 0; i < singleArg.Length; i++)
            {
                string single = MethodBody(host, "private static void " + singleArg[i] + "(");
                Assert.Equal(1, CountOf(single, "if (count < 3)"));
                Assert.Equal(1, CountOf(single, "if (count > 3)"));
            }

            // ③ els：`< 3` + `> 4` + count==4 的 mode 白名单（all|cats）。
            string els = MethodBody(host, "private static void DdUiProbeEls(");
            Assert.Equal(1, CountOf(els, "if (count < 3)"));
            Assert.Equal(1, CountOf(els, "if (count > 4)"));
            Assert.Contains("if (count == 4 && mode != \"all\" && mode != \"cats\")", els);

            // ④ el：`< 4` 缺参 + `> 4` 多余参（el 要 panelKey + elementKey）。
            string el = MethodBody(host, "private static void DdUiProbeEl(");
            Assert.Equal(1, CountOf(el, "if (count < 4)"));
            Assert.Equal(1, CountOf(el, "if (count > 4)"));

            // ⑤ 分派面：8 子命令分派各 1 处（改计数约定 / 复制分支的变异路径也走这里）。
            Assert.Equal(1, CountOf(host, "case UiProbeRules.UiProbeSub.Panels: DdUiProbePanels("));

            // 变异 M27：副本把 panels 守卫改回 `count > 1` ⇒ ① 的断言必红。
            string m27 = MutateOnce(panels, "if (count > 2)", "if (count > 1)");
            AssertBalanced(m27);
            Assert.False(ZeroArgGuardHolds(m27), "M27 存活：panels 守卫退回 count > 1 后阈值锁没抓住");
        }

        /// <summary>
        /// B7-D1 零额外参数族守卫形状（**锁与变异共用同一 predicate**）：`if (count > 2)` 恰 1 处、
        /// 不得出现 `if (count > 1)`（后者 = 把 count 当成「不含命令名」的 off-by-one 写法）。
        /// </summary>
        private static bool ZeroArgGuardHolds(string body)
        {
            return CountOf(body, "if (count > 2)") == 1 && CountOf(body, "if (count > 1)") == 0;
        }

        // ============================================================================================
        // 三、catch 日志（2 例）：9 方法各 1 catch 且块内必含 DouluoPlugin.Log（M17）+ catch 只打日志
        // ============================================================================================

        [Fact]
        public void SourceLock_EveryProbeMethodCatchesOnceAndLogs()
        {
            // 规格 §6.3：每个 DdUiProbe* 体内恰 1 个 catch (Exception e) 且块内必含 DouluoPlugin.Log。
            string host = Host();
            for (int i = 0; i < ProbeMethods.Length; i++)
            {
                string body = MethodBody(host, "private static void " + ProbeMethods[i] + "(");
                Assert.Equal(1, CountOf(body, "catch (Exception"));
                Assert.True(EveryCatchLogs(body), "catch 块缺 DouluoPlugin.Log：" + ProbeMethods[i]);
            }

            // 变异 M17：把 DdUiProbeCensus 的 catch 日志整行删掉 ⇒ 日志锁必红。
            string census = MethodBody(host, "private static void DdUiProbeCensus(");
            int logAt = census.IndexOf("DouluoPlugin.Log", StringComparison.Ordinal);
            Assert.True(logAt > 0, "census 的 catch 里找不到 DouluoPlugin.Log");
            int lineStart = census.LastIndexOf('\n', logAt) + 1;
            int lineEnd = census.IndexOf('\n', logAt);
            string mutBody = census.Substring(0, lineStart) + census.Substring(lineEnd + 1);
            AssertBalanced(mutBody);
            Assert.False(EveryCatchLogs(mutBody), "M17 存活：catch 去掉日志后日志锁没抓住");
        }

        [Fact]
        public void SourceLock_CatchBlocksEmitNoConsoleLine()
        {
            // 规格 §6.3 R4-2：catch 只打日志，禁在 catch 里自拼控制台行（与禁前缀锁同源）。
            string host = Host();
            int catches = 0;
            for (int i = 0; i < ProbeMethods.Length; i++)
            {
                string body = MethodBody(host, "private static void " + ProbeMethods[i] + "(");
                catches += CountOf(body, "catch (Exception");
            }
            Assert.Equal(ProbeMethods.Length, catches);
            for (int i = 0; i < ProbeMethods.Length; i++)
            {
                string body = MethodBody(host, "private static void " + ProbeMethods[i] + "(");
                string block = CatchBlocks(body);
                Assert.False(BodyHasLinePrefix(block), "catch 块自拼控制台行：" + ProbeMethods[i]);
                Assert.Equal(0, CountOf(block, "t.AddString"));
            }
        }

        private static bool EveryCatchLogs(string body)
        {
            int at = 0;
            int n = 0;
            while ((at = body.IndexOf("catch (", at, StringComparison.Ordinal)) >= 0)
            {
                int open = body.IndexOf('{', at);
                Assert.True(open > at, "catch 后没有块");
                int end = SourceLockKit.FindMatchingBrace(body, open);
                Assert.True(end > open, "catch 块花括号不闭合");
                string block = body.Substring(open, end - open + 1);
                if (!block.Contains("DouluoPlugin.Log")) return false;
                n++;
                at = end;
            }
            return n >= 1;
        }

        private static string CatchBlocks(string body)
        {
            var sb = new StringBuilder();
            int at = 0;
            while ((at = body.IndexOf("catch (", at, StringComparison.Ordinal)) >= 0)
            {
                int open = body.IndexOf('{', at);
                int end = SourceLockKit.FindMatchingBrace(body, open);
                sb.Append(body.Substring(open, end - open + 1));
                at = end;
            }
            return sb.ToString();
        }

        private static readonly string[] ProbeMethods =
        {
            "DdUiProbe", "DdUiProbePanels", "DdUiProbePanel", "DdUiProbeLifecycle", "DdUiProbeCensus",
            "DdUiProbeEls", "DdUiProbeEl", "DdUiProbePath", "DdUiProbeLayers",
        };

        // ============================================================================================
        // 四、访问器覆盖 + src 锚校验（20 例，MIN-16，逐宿主文件一例；波 2 W2-F +5 例：
        //    AwakenPanel / PresentationResourcePicker / SkillLibraryAdminPanel / PresentationExportPanel / AlertModal）
        //
        // 每例：① 该文件在目录里拥有的条目（按 Src 文件归属派生，族折叠成 1 次断言）；
        //       ② 逐条目 `src` 锚行读源码，断言行内含创建调用 token（M21 的检出面）；
        //       ③ 目录 ↔ 访问器双向对账（M19 删族留 case = extra / M20 加键无 case = missing）。
        // ============================================================================================

        private static readonly string[] CreationTokens =
        {
            "DdUiKit.NewRect(", "DdUiKit.NewText(", "DdUiKit.NativeTab(", "DdUiKit.NativePlate(",
            "DdUiKit.NewTopLeftImage(", "DdUiKit.NewTopLeftText(", "NativeSlot.Create(",
            "NewLeftButton(", "NewNativeActionButton(", "BuildRightView(", "BuildVanillaEntryTab(",   // r19：原版风入口钮工厂
            // r23：四面板统一新皮肤引入的木纹面板 / 玻璃卡片 / 玻璃按钮三工厂（与 DdUiKit.NewPanel/NewButton 同签名）
            "NewWoodCenteredPanel(", "NewWoodPanel(", "NewGlassPanel(", "NewGlassButton(",
            // 波 2 §5.4-2（实读订正）：遮罩/分享层的 Button 是 `AddComponent<Button>()`（9 遮罩 + 5 行族创建点），
            // 确认钮/觉醒钮是 `DdUiKit.NewButton(`（10 固定 + awaken.card 族）；裸 `NativeTab`/`Button` 会退化为恒真，禁用。
            "DdUiKit.NewButton(", "AddComponent<Button>(",
            // 2026-12-19 配色语义统一（尘拍方案 A）：工坊面板动作钮一律经 ForgeTab 工厂创建
            // （= DdUiKit.NativeTab + SetActionButtonLook），锚行 token 相应多一个（追加在尾，不动既有下标）。
            "ForgeTab(",
        };

        // ============================================================================================
        // 三点五、同面板同 src 共享白名单（波 2 §5.4-1 B-7 升级 + 裁决 A-1 第 7 组）
        //
        // 每组成员 = 该 (panel, src) 上的**精确、有序**目录键集合；断言「数量 + 键名全等」双锁：
        //   · 白名单行上的第 N+1 个搭便车错锚键 ⇒ 集合不等 ⇒ 红；
        //   · 未登记的新共享行 ⇒ 循环内唯一性断言直接红（禁静默豁免，规格 §5.4-1 末条）。
        // 条数：波 2 规格 29 + 裁决 A-1 补第 7 组 2 成员 = 31 → 批 C P3b 收 3 组 → 28
        // → 批 C P3c 撤「新增键值」三组 → **25**（4 组留存：meta 行 5 键 / finisher+toggle 2 键 / 控制行拾取 2 键 /
        // admin 4 族 / phantomchoice 2 族 —— 逐条见下表）。
        // ============================================================================================

        private sealed class SameSrcGroup
        {
            public readonly string Panel;
            public readonly string Src;
            public readonly string[] Keys;

            public SameSrcGroup(string panel, string src, string[] keys)
            {
                Panel = panel;
                Src = src;
                Keys = keys;
            }
        }

        private static readonly SameSrcGroup[] SameSrcSharedGroups =
        {
            // 1-3「新增键值」行三组：批 C P3c（撤专家 raw）随助手 BuildAddKeyValueRow 整簇删除 ⇒ 三组白名单
            // 与六个目录条目一并退役（本表 7 组 → 4 组；同源共享行不再存在，别处也别再新登记）。
            // 3b 批 C P3b 归位：退 3 重复/保留 3 归卡后，这 6 个键不再有专属载体字段，
            // 而由卡片的 meta 行按钮承载（Select 行 / Toggle 行两个创建点）——同锚共享必须登记。
            // 本组 src 锚 = BuildMetaFieldRow 的 Select 行创建点（行号由 reanchor 工具维护，禁在此写死旧数字），**同时**是 forge.metarow{i} 族的锚 ⇒ 5 条共锚。
            // D-19 阶段1：+ forge.dropdown.trigger（触发器 = 该行 Select 按钮本体）⇒ 6 条共锚；
            // 成员顺序 = 目录登记顺序（断言逐位比对；新锚登记在 backdrop 之后 ⇒ 排首位）。
            new SameSrcGroup("skillforge", "src/SkillForgePanel.cs:6270", new[]
            {
                "forge.dropdown.trigger",
                "forge.channel.move", "forge.channel.release", "forge.empower.on", "forge.empower.type", "forge.metarow{i}",
            }),
            new SameSrcGroup("skillforge", "src/SkillForgePanel.cs:6293", new[]
            {
                "forge.finisher.on", "forge.toggle.on",
            }),
            // 4 控制行拾取：同一创建语句按 control.Field 二选一赋值（2 键 1 行）。
            new SameSrcGroup("skillforge", "src/SkillForgePanel.cs:2120", new[]
            {
                "forge.pick.anim_spec", "forge.pick.sound_key",
            }),
            // 5 服主管理 4 族共用同一行创建助手（RebuildRows 的 AddComponent<Button>() 行）。
            new SameSrcGroup("admin", "src/AdminPanel.cs:1085", new[]
            {
                "admin.player{i}", "admin.soul{i}", "admin.skill{i}", "admin.template{i}",
            }),
            // 6 武魂演出 2 族共用 BuildOptionButton 的 AddComponent<Button>() 行（CreationOrderExempt 家族）。
            new SameSrcGroup("phantomchoice", "src/PhantomChoicePanel.cs:613", new[]
            {
                "phantomchoice.snd{i}", "phantomchoice.pose{i}",
            }),
            // 7（B7 · T4/N11，2026-12-23）成长路线保存到预设浮层：6 行钮共用 for 循环里同一 NewGlassButton 创建行 / 6 清除钮同理。
            new SameSrcGroup("growth", "src/GrowthRoutePanel.cs:1767", new[]
            {
                "growth.presetpick.row1", "growth.presetpick.row2", "growth.presetpick.row3",
                "growth.presetpick.row4", "growth.presetpick.row5", "growth.presetpick.row6",
            }),
            new SameSrcGroup("growth", "src/GrowthRoutePanel.cs:1775", new[]
            {
                "growth.presetpick.clear1", "growth.presetpick.clear2", "growth.presetpick.clear3",
                "growth.presetpick.clear4", "growth.presetpick.clear5", "growth.presetpick.clear6",
            }),
            // 8（裁决 A-1）批 C P3b 已退役：种类行助手 BuildEmbeddedPayloadKindRow 的三宿主
            //   （empower / empty_cast / toggle 编辑器）随 19 编辑器归位全撤 ⇒ forge.embedded.kind 与
            //   forge.toggle.offpayload{i} 两条目一并摘除，本共享组整条删除（不留空壳）。
        };

        /// <summary>该 (panel, src) 是否登记为共享行白名单。</summary>
        private static bool IsSameSrcSharedGroup(string panel, string src)
        {
            for (int i = 0; i < SameSrcSharedGroups.Length; i++)
            {
                if (string.Equals(SameSrcSharedGroups[i].Panel, panel, StringComparison.Ordinal)
                    && string.Equals(SameSrcSharedGroups[i].Src, src, StringComparison.Ordinal))
                {
                    return true;
                }
            }
            return false;
        }

        private static List<UiProbeElementSpec> EntriesOwnedBy(string fileName)
        {
            var result = new List<UiProbeElementSpec>();
            IList<UiProbeElementSpec> all = UiProbeCatalog.Elements;
            for (int i = 0; i < all.Count; i++)
            {
                UiProbeElementSpec spec = all[i];
                string file = spec.Src.Split(':')[0];
                if (string.Equals(Path.GetFileName(file), fileName + ".cs", StringComparison.Ordinal))
                {
                    result.Add(spec);
                }
            }
            return result;
        }

        private static string AccessorBodies(string fileText)
        {
            var sb = new StringBuilder();
            string[] signatures =
            {
                "public static Button ProbeElement(string key)",
                "public static RectTransform ProbeElementRect(string key)",
                "public Button ProbeElement(string key)",
                "public RectTransform ProbeElementRect(string key)",
                "public static Button ProbeElementRect(string key)",
            };
            for (int i = 0; i < signatures.Length; i++)
            {
                if (fileText.IndexOf(signatures[i], StringComparison.Ordinal) >= 0)
                {
                    sb.Append(MethodBody(fileText, signatures[i]));
                }
            }
            return sb.ToString();
        }

        private static bool AccessorKnowsKey(string fileName, string familyOrKey)
        {
            string bodies = AccessorBodies(Src("src", fileName + ".cs"));
            return bodies.Contains("\"" + familyOrKey + "\"");
        }

        /// <summary>目录文本里是否登记了该条目（固定键用全键，族用含 <c>{i}</c> 的目录键形）。</summary>
        private static bool CatalogHasEntry(string catalogText, string key)
        {
            return catalogText.Contains("\"" + key + "\"");
        }

        /// <summary>
        /// M20 的检出面（missing 方向）：目录文本里登记的每个元素键，都必须能在某宿主访问器里找到对应键。
        /// 目录是注册表真源，访问器缺 case = 运行时 `census missing`（规格 §3.5 extra/missing 双向）。
        /// </summary>
        private static bool CatalogKeysCoveredByAccessors(string catalogText)
        {
            var keys = new List<string>();
            Match m = Regex.Match(catalogText, "Add(?:Fixed|Family)\\(list,\\s*\"([^\"]+)\"");
            while (m.Success)
            {
                keys.Add(m.Groups[1].Value);
                m = m.NextMatch();
            }
            Assert.True(keys.Count >= 40, "目录文本解析失败（只解出 " + keys.Count + " 条）");
            for (int i = 0; i < keys.Count; i++)
            {
                string probe = keys[i].Replace(UiProbeElementSpec.IndexPlaceholder, string.Empty);
                if (!AccessorUnionKnowsKey(probe)) return false;
            }
            return true;
        }

        // 波 2 §7.2 #5：15 → 20（+ C3 三面板 + C4 两面板；不改 ⇒ CatalogKeysCoveredByAccessors 真实树断言直接红）。
        private static readonly string[] ElementHostFiles =
        {
            "DouluoHud", "HudQuickbarView", "CraftingTabHost", "CraftingTabAppearanceView",
            "CraftingTabBoneView", "CraftingTabEquipmentView", "CraftingTabFoodQuickbarView",
            "CraftingTabArrowQuickbarView", "CraftingTabStatsView", "SkillForgePanel",
            "PresentationTuningPanel", "AdminPanel", "AdminPanelAuditTab", "PhantomChoicePanel", "AnimBrowser", "SoundBrowser",
            "AwakenPanel", "PresentationResourcePicker", "SkillLibraryAdminPanel", "PresentationExportPanel",
            "AlertModal",
            // 数值配置批 b：积分平衡页自成一文件（页内容 400+ 行），探针访问器就在它自己身上
            "IntegralBalanceView",
            // [规格同步 · 2026-12-23 成长路线B4] 成长路线面板（growth / growth.picker / growth.warn + charsheet.entry.growth）
            "GrowthRoutePanel",
        };

        private static bool AccessorUnionKnowsKey(string familyOrKey)
        {
            for (int i = 0; i < ElementHostFiles.Length; i++)
            {
                if (AccessorKnowsKey(ElementHostFiles[i], familyOrKey)) return true;
            }
            return false;
        }

        /// <summary>`file:line` 锚行是否含创建调用 token（规格 §1.3「src 锚语义 = 语句首行」）。</summary>
        private static bool AnchorLineHasCreation(string srcSpec)
        {
            string file;
            string line;
            if (!TryReadAnchorLine(srcSpec, out file, out line)) return false;
            return AnchorLineContainsCreation(line);
        }

        private static bool TryReadAnchorLine(string srcSpec, out string file, out string line)
        {
            file = null;
            line = null;
            string[] parts = srcSpec.Split(':');
            if (parts.Length != 2) return false;
            int lineNo;
            if (!int.TryParse(parts[1], out lineNo) || lineNo <= 0) return false;
            string[] lines = Src(parts[0]).Split('\n');
            if (lineNo > lines.Length) return false;
            file = parts[0];
            line = lines[lineNo - 1];
            return true;
        }

        // ============================================================================================
        // 三点二、src 锚失败的自解释诊断（锚漂移是**最常见**的红因，报错必须直接给出修法）
        //
        // 背景：`UiProbeCatalog` 的 `src` 锚是编译期常量行号，宿主类内**任何增删行**都会让其后
        // 所有锚整体偏移。历史教训：上一片为了不动锚，被迫「废方法不删 + 新逻辑放类外」。
        // 所以锚锁报红时不能只说「锚行不含创建调用」，必须同时说清「跑哪条命令重排」。
        // 重排工具：`dev/uiprobe_reanchor.py`（行 diff 精确平移 + 邻近创建行兜底 + 写盘后自验）。
        // ============================================================================================

        /// <summary>锚体检 / 重排命令（失败信息与诊断锁共用同一串，防两处文案漂移）。</summary>
        private const string AnchorReanchorCmd =
            "修复：python dev/uiprobe_reanchor.py --apply --base <改面板前的提交>（体检：python dev/uiprobe_reanchor.py --check）";

        /// <summary>单行是否含创建调用 token（<see cref="AnchorLineHasCreation"/> 的行级内核）。</summary>
        private static bool AnchorLineContainsCreation(string line)
        {
            if (line == null) return false;
            for (int i = 0; i < CreationTokens.Length; i++)
            {
                if (line.Contains(CreationTokens[i])) return true;
            }
            return false;
        }

        /// <summary>
        /// 在 `lineNo` 附近（±<paramref name="window"/> 行）找最近的「含创建调用 token」的行号（1 基；0 = 没有）。
        /// 等距时取上侧（语句起点在上方更常见）。纯函数，合成文本可测（不依赖真实面板文件）。
        /// </summary>
        private static int FindNearestCreationLine(string[] lines, int lineNo, int window)
        {
            if (lines == null || lines.Length == 0) return 0;
            for (int d = 0; d <= window; d++)
            {
                int up = lineNo - 1 - d;
                int down = lineNo - 1 + d;
                if (up >= 0 && AnchorLineContainsCreation(lines[up])) return up + 1;
                if (down != up && down < lines.Length && AnchorLineContainsCreation(lines[down])) return down + 1;
                if (up < 0 && down >= lines.Length) break;
            }
            return 0;
        }

        /// <summary>锚体检失败时的可执行修复指引：锚值 + 最近创建行 + 重排命令。</summary>
        private static string AnchorMissHint(string srcSpec)
        {
            string file;
            string line;
            if (!TryReadAnchorLine(srcSpec, out file, out line))
                return "（锚不可读：文件缺失或行号越界）" + AnchorReanchorCmd;
            string[] parts = srcSpec.Split(':');
            int lineNo = int.Parse(parts[1]);
            int nearest = FindNearestCreationLine(Src(file).Split('\n'), lineNo, 200);
            return "（锚已漂移：宿主类内增删行导致行号整体偏移。最近创建行 = :" + nearest
                 + "）" + AnchorReanchorCmd;
        }

        private static void AssertFileCoversCatalog(string fileName)
        {
            List<UiProbeElementSpec> entries = EntriesOwnedBy(fileName);
            Assert.True(entries.Count >= 1, "目录里没有归属 " + fileName + " 的条目（覆盖缺项）");
            string text = Src("src", fileName + ".cs");
            Assert.True(AccessorBodies(text).Length > 0, fileName + " 缺 ProbeElement/ProbeElementRect 访问器");

            for (int i = 0; i < entries.Count; i++)
            {
                UiProbeElementSpec spec = entries[i];
                string probe = spec.IsFamily ? spec.Family : spec.Key;      // 族折叠成 1 次断言
                Assert.True(AccessorKnowsKey(fileName, probe), fileName + " 访问器缺键：" + probe);
                Assert.True(AnchorLineHasCreation(spec.Src), fileName + " 的 src 锚不含创建调用：" + spec.Key + " → " + spec.Src + AnchorMissHint(spec.Src));
                // 目录 ↔ 访问器双向对账（M19 删族留 case = extra；M20 加键无 case = missing）。
                Assert.Equal(CatalogHasEntry(CoreCatalog(), spec.Key), AccessorKnowsKey(fileName, probe));
            }

            // 同一面板内不得两条条目共用一个 src 锚行（错锚的最低检出面）；共享行只能来自
            // SameSrcSharedGroups 白名单，且成员集合必须**与登记逐字全等**（波 2 §5.4-1 B-7 双锁）。
            var seen = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int i = 0; i < entries.Count; i++)
            {
                string key = entries[i].Panel + "|" + entries[i].Src;
                Assert.False(seen.ContainsKey(key) && !IsSameSrcSharedGroup(entries[i].Panel, entries[i].Src),
                    "同面板两条条目共用一个未登记的 src 锚：" + entries[i].Src
                    + "（若刚重排过锚，通常是 SameSrcSharedGroups 白名单 src 未跟随；" + AnchorReanchorCmd + "）");
                seen[key] = entries[i].Key;
            }

            var panelsHere = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < entries.Count; i++) panelsHere.Add(entries[i].Panel);
            for (int g = 0; g < SameSrcSharedGroups.Length; g++)
            {
                SameSrcGroup group = SameSrcSharedGroups[g];
                if (!panelsHere.Contains(group.Panel)) continue;      // 该组面板归别的宿主文件例
                var actual = new List<string>();
                IList<UiProbeElementSpec> all = UiProbeCatalog.Elements;
                for (int i = 0; i < all.Count; i++)
                {
                    if (string.Equals(all[i].Panel, group.Panel, StringComparison.Ordinal)
                        && string.Equals(all[i].Src, group.Src, StringComparison.Ordinal))
                    {
                        actual.Add(all[i].Key);
                    }
                }
                Assert.Equal(group.Keys.Length, actual.Count);
                for (int i = 0; i < group.Keys.Length; i++)
                {
                    Assert.Equal(group.Keys[i], actual[i]);
                }
            }
        }

        [Fact]
        public void SrcAnchorMissDiagnostic_NamesReanchorToolAndNearestCreationLine()
        {
            // 锁的是「锚锁报红时人能不能自己修」这件事（本单 P0：131 条硬锚枷锁解锁）：
            //   ① 失败文案里必须出现 `dev/uiprobe_reanchor.py` 与 `--apply --base`；
            //   ② 必须指出最近创建行行号（“漂移到哪去了”不用人肉数行）；
            //   ③ 不得把非创建行误报成创建行（否则指引反向坑人）。
            Assert.Contains("dev/uiprobe_reanchor.py", AnchorReanchorCmd);
            Assert.Contains("--apply --base", AnchorReanchorCmd);
            Assert.Contains("dev/uiprobe_reanchor.py --check", AnchorReanchorCmd);

            // 合成文本（零文件依赖）：第 20 行是创建行，其余是普通行 ⇒ 最近创建行必是 20。
            var lines = new string[40];
            for (int i = 0; i < lines.Length; i++) lines[i] = "            // 普通行 " + i;
            lines[19] = "            var btn = " + CreationTokens[0] + "parent, \"X\");";
            Assert.Equal(20, FindNearestCreationLine(lines, 1, 200));
            Assert.Equal(20, FindNearestCreationLine(lines, 40, 200));
            Assert.Equal(20, FindNearestCreationLine(lines, 20, 200));
            Assert.Equal(0, FindNearestCreationLine(new[] { "// 无", "// 创建" }, 1, 50));
            // 上下等距都命中 ⇒ 取上侧（语句起点在上方更常见，与既有错锚洁癖一致）。
            var tie = new[]
            {
                "            // 无",
                "            var a = " + CreationTokens[0] + "parent, \"A\");",
                "            // 中间行",
                "            var b = " + CreationTokens[0] + "parent, \"B\");",
            };
            Assert.Equal(2, FindNearestCreationLine(tie, 3, 10));

            // 真实树集成：第 1 行是 using ⇒ 不含创建调用；提示必须给出重排命令。
            string realSpec = "src/SkillForgePanel.cs:1";
            Assert.False(AnchorLineHasCreation(realSpec));
            string hint = AnchorMissHint(realSpec);
            Assert.Contains("dev/uiprobe_reanchor.py", hint);
            Assert.Contains("最近创建行", hint);
            Assert.Contains("锚已漂移", hint);
            // 超界锚（行号 > 文件行数）也必须给命令，不得只报一句“缺锚”。
            string unreadable = AnchorMissHint("src/SkillForgePanel.cs:999999");
            Assert.Contains("dev/uiprobe_reanchor.py", unreadable);
            Assert.Contains("锚不可读", unreadable);

            // 反向：真锚上不得出现“锚已漂移”假红文案（诊断不得影响正常路径）。
            Assert.True(AnchorLineHasCreation("src/SkillForgePanel.cs:308"));
        }

        [Fact]
        public void AccessorCoverage_DouluoHud()
        {
            AssertFileCoversCatalog("DouluoHud");
            // hud.status 的格数判据归属（B6b 派单硬约束 4）：只锁 `ProbeStatusWidgetTotal` 零消费；
            // **禁**断言 `ProbeStatusWidgetActive` 被 ConsoleCommands 消费（格数判据归 B7，探针输出无格数承载面）。
            Assert.Equal(0, CountOf(Host(), "ProbeStatusWidgetTotal"));
            // B3 桥 ProbeCellStack 本波零消费（预留原始字段；同 ProbeStatusWidgetTotal 先例，MIN-13）：
            // 在 ConsoleCommands 消费它 = 第二份占用/堆叠判据来源 ⇒ 锁红。
            Assert.Equal(0, CountOf(Host(), "ProbeCellStack"));

            // 变异 M20：目录加一条 hud.foo 但访问器无 case ⇒ 目录↔访问器对账必红（missing 方向）。
            Assert.True(CatalogKeysCoveredByAccessors(CoreCatalog()), "真实树上目录条与访问器对账就不成立");
            string m20 = MutateOnce(CoreCatalog(), "return list.ToArray();",
                "AddFixed(list, \"hud.foo\", \"hud\", UiProbeCategory.BareKeyArea, \"none\", ExpectStructOnly, \"src/DouluoHud.cs:332\");\n            return list.ToArray();");
            AssertBalanced(m20);
            Assert.True(CatalogHasEntry(m20, "hud.foo"));
            Assert.False(CatalogKeysCoveredByAccessors(m20), "M20 存活：目录加键无 case 没被抓");
        }

        [Fact]
        public void AccessorCoverage_HudQuickbarView()
        {
            AssertFileCoversCatalog("HudQuickbarView");
        }

        [Fact]
        public void AccessorCoverage_CraftingTabHost()
        {
            AssertFileCoversCatalog("CraftingTabHost");
            // 变异 M21：src 锚改成错误行号（:520 无创建调用）⇒ 锚锁必红。
            // [规格同步 · 2026-12-23 成长路线B4] CraftingTabHost 增行后原错锚 :521 落到创建行上 ⇒ 改用同文件 :520（空行/无创建）
            string m21 = MutateOnce(CoreCatalog(), "\"src/CraftingTabHost.cs:630\"", "\"src/CraftingTabHost.cs:520\"");
            AssertBalanced(m21);
            Assert.Contains("\"src/CraftingTabHost.cs:520\"", m21);
            Assert.True(AnchorLineHasCreation("src/CraftingTabHost.cs:630"));
            Assert.False(AnchorLineHasCreation("src/CraftingTabHost.cs:520"), "M21 存活：src 错锚没被抓");
        }

        [Fact]
        public void AccessorCoverage_CraftingTabAppearanceView()
        {
            AssertFileCoversCatalog("CraftingTabAppearanceView");
        }

        [Fact]
        public void AccessorCoverage_CraftingTabBoneView()
        {
            AssertFileCoversCatalog("CraftingTabBoneView");
        }

        [Fact]
        public void AccessorCoverage_CraftingTabEquipmentView()
        {
            AssertFileCoversCatalog("CraftingTabEquipmentView");
        }

        [Fact]
        public void AccessorCoverage_CraftingTabFoodQuickbarView()
        {
            AssertFileCoversCatalog("CraftingTabFoodQuickbarView");
        }

        [Fact]
        public void AccessorCoverage_CraftingTabArrowQuickbarView()
        {
            AssertFileCoversCatalog("CraftingTabArrowQuickbarView");
        }

        [Fact]
        public void AccessorCoverage_CraftingTabStatsView()
        {
            AssertFileCoversCatalog("CraftingTabStatsView");
        }

        [Fact]
        public void AccessorCoverage_SkillForgePanel()
        {
            AssertFileCoversCatalog("SkillForgePanel");
        }

        [Fact]
        public void AccessorCoverage_PresentationTuningPanel()
        {
            AssertFileCoversCatalog("PresentationTuningPanel");
        }

        [Fact]
        public void AccessorCoverage_AdminPanel()
        {
            AssertFileCoversCatalog("AdminPanel");
        }

        [Fact]
        public void AccessorCoverage_AdminPanelAuditTab()
        {
            // forge-audit §4.6：审核页签 UI 独立成文件，探针访问器（ProbeElement/ProbeFamilyCount）落在本文件。
            AssertFileCoversCatalog("AdminPanelAuditTab");
        }

        [Fact]
        public void AccessorCoverage_PhantomChoicePanel()
        {
            AssertFileCoversCatalog("PhantomChoicePanel");
        }

        [Fact]
        public void AccessorCoverage_AnimBrowser()
        {
            AssertFileCoversCatalog("AnimBrowser");
        }

        [Fact]
        public void AccessorCoverage_SoundBrowser()
        {
            AssertFileCoversCatalog("SoundBrowser");
            // 变异 M19：目录删掉 sound.grid{i} 族但访问器仍留 case ⇒ 对账必红（extra 方向）。
            string m19 = MutateOnce(CoreCatalog(), "\"sound.grid{i}\", \"soundbrowser\"", "\"sound.gridx{i}\", \"soundbrowser\"");
            AssertBalanced(m19);
            Assert.True(CatalogHasEntry(CoreCatalog(), "sound.grid{i}"));
            Assert.False(CatalogHasEntry(m19, "sound.grid{i}"), "M19 存活：目录删族后没被抓");
            Assert.True(AccessorKnowsKey("SoundBrowser", "sound.grid"));
            Assert.NotEqual(CatalogHasEntry(m19, "sound.grid{i}"), AccessorKnowsKey("SoundBrowser", "sound.grid"));
        }

        // ---- 波 2 W2-F：5 个新覆盖例（规格 §8.1 #1-#5）。每例 = 真实树「目录 → 访问器命中 + src 锚含创建 token
        //      + 目录↔访问器双向对账 + 同面板同 src 精确成员」全部经 AssertFileCoversCatalog 一次走完（M19/M20 检出面）。 ----

        [Fact]
        public void AccessorCoverage_AwakenPanel()
        {
            AssertFileCoversCatalog("AwakenPanel");
            // 规格 §2.4-8：5 固定键走 ProbeButton 转调（禁第二份 8 键 switch 实现）+ card{i} 族走 cardButtons。
            string text = Src("src", "AwakenPanel.cs");
            Assert.Contains("ProbeButton(", MethodBody(text, "public Button ProbeElement(string key)"));
            Assert.Contains("\"card\" +", MethodBody(text, "public Button ProbeElement(string key)"));
        }

        [Fact]
        public void AccessorCoverage_PresentationResourcePicker()
        {
            AssertFileCoversCatalog("PresentationResourcePicker");
            // 5 固定键 + 2 族（prespicker.cat 16 槽 / prespicker.row{i}）。
            Assert.Equal(7, EntriesOwnedBy("PresentationResourcePicker").Count);
        }

        [Fact]
        public void AccessorCoverage_SkillLibraryAdminPanel()
        {
            AssertFileCoversCatalog("SkillLibraryAdminPanel");
            // 7 条目（5 固定 + 2 族）：entry 归 G（区段 entry，真源 AdminPanel.ProbeBuilt）。
            // 数值配置批 b：本文件再 +1 族（`skilllibadmin.page{i}`，页面切换芯片）⇒ 8；
            // 积分平衡页的 9 族 src 归 `IntegralBalanceView.cs`，由该文件的访问器覆盖例单独断言。
            Assert.Equal(8, EntriesOwnedBy("SkillLibraryAdminPanel").Count);
        }

        [Fact]
        public void AccessorCoverage_PresentationExportPanel()
        {
            AssertFileCoversCatalog("PresentationExportPanel");
            Assert.Equal(4, EntriesOwnedBy("PresentationExportPanel").Count);
        }

        [Fact]
        public void AccessorCoverage_AlertModal()
        {
            AssertFileCoversCatalog("AlertModal");
            Assert.Single(EntriesOwnedBy("AlertModal"));
        }

        // [规格同步 · 2026-12-23 成长路线B4] 成长路线面板（growth 5 固定 + picker 11 固定 + warn 2 固定 +
        // charsheet.entry.growth 1 + 6 族 = 25 条目）
        // [规格同步 · 2026-12-23 成长路线B7] +13 固定（growth.presetpick 6 行 + 6 清除 + 取消）⇒ 25 + 13 = 38 条目
        [Fact]
        public void AccessorCoverage_GrowthRoutePanel()
        {
            AssertFileCoversCatalog("GrowthRoutePanel");
            Assert.Equal(38, EntriesOwnedBy("GrowthRoutePanel").Count);
        }


        // ============================================================================================
        // 五、接线锁 188 处（15 例，逐 onClick 文件一例；规格 §5.2 A1/A2/A3 锁法与附录 A 登记）
        //
        // 每例断言：① 该文件 `onClick.AddListener` 计数 = 附录 A 登记数；② 逐处「字段 + 语句跨度内含目标
        // 表达式」（目标含捕获变量，M7/M8 的检出面）；③ A2 创建点索引 < 注册点索引（顺序锁，4 处例外逐处登记）
        // + A 链禁别名（RemoveAllListeners / onClick = new / onClick.Invoke，M24）。
        // ============================================================================================

        private sealed class Registration
        {
            public int Start;
            public int End;
            public string Field;
        }

        private static List<Registration> ParseRegistrations(string text)
        {
            var list = new List<Registration>();
            int at = 0;
            const string needle = ".onClick.AddListener(";
            while (true)
            {
                int hit = text.IndexOf(needle, at, StringComparison.Ordinal);
                if (hit < 0) break;
                int open = hit + needle.Length - 1;
                int end = CallEnd(text, open);
                Assert.True(end > open, "注册调用括号不闭合 @" + hit);
                int start = hit;
                while (start > 0 && IsIdentifierChar(text[start - 1])) start--;
                list.Add(new Registration { Start = start, End = end, Field = text.Substring(start, hit - start) });
                at = end;
            }
            return list;
        }

        private static bool IsIdentifierChar(char c)
        {
            return char.IsLetterOrDigit(c) || c == '_' || c == '.';
        }

        /// <summary>从 `(` 起做括号配平（跳过字符串/字符/注释），返回配平 `)` 的下标。</summary>
        private static int CallEnd(string text, int open)
        {
            int depth = 0;
            int i = open;
            while (i < text.Length)
            {
                char c = text[i];
                if (c == '"')
                {
                    i++;
                    while (i < text.Length && text[i] != '"')
                    {
                        if (text[i] == '\\') i++;
                        i++;
                    }
                    i++;
                    continue;
                }
                if (c == '\'')
                {
                    i++;
                    while (i < text.Length && text[i] != '\'')
                    {
                        if (text[i] == '\\') i++;
                        i++;
                    }
                    i++;
                    continue;
                }
                if (c == '/' && i + 1 < text.Length && text[i + 1] == '/')
                {
                    int nl = text.IndexOf('\n', i);
                    i = nl < 0 ? text.Length : nl;
                    continue;
                }
                if (c == '/' && i + 1 < text.Length && text[i + 1] == '*')
                {
                    int close = text.IndexOf("*/", i, StringComparison.Ordinal);
                    i = close < 0 ? text.Length : close + 2;
                    continue;
                }
                if (c == '(') depth++;
                else if (c == ')')
                {
                    depth--;
                    if (depth == 0) return i;
                }
                i++;
            }
            return -1;
        }

        /// <summary>
        /// 顺序锁例外（4 处，逐处登记）：字段不是在注册点之前由本文件创建语句赋值的。
        ///   · `PhantomChoicePanel.ob.Button` —— 创建助手 `BuildOptionButton` 定义在文件后部（赋值文本 :592 后于
        ///     注册 :550，运行时创建先于注册）；
        ///   · `w.Slot.Button`（equip/food/arrow 三个视图）—— `NativeSlot.Create` 在 `DdUiKit` 里建 Button，
        ///     本文件只见 `w.Slot = NativeSlot.Create(...)`，字段表达式 `w.Slot.Button` 自身不出现 ` = `。
        ///   N-4（B6b 裁决 §2.2）：按 (file, field) **对**精确豁免，禁用字段名全局豁免——
        ///   将来他文件新增同名字段注册不得被静默放行。
        /// </summary>
        private static bool CreationOrderExempt(string file, string field)
        {
            if (string.Equals(file, "PhantomChoicePanel", StringComparison.Ordinal)
                && string.Equals(field, "ob.Button", StringComparison.Ordinal)) return true;
            bool slotView = string.Equals(file, "CraftingTabEquipmentView", StringComparison.Ordinal)
                            || string.Equals(file, "CraftingTabFoodQuickbarView", StringComparison.Ordinal)
                            || string.Equals(file, "CraftingTabArrowQuickbarView", StringComparison.Ordinal);
            return slotView && string.Equals(field, "w.Slot.Button", StringComparison.Ordinal);
        }

        /// <summary>
        /// 接线锁主判据（**锁与变异共用同一 predicate**：变异章要证的就是「这把锁在副本上真会红」）。
        /// = 计数 + 字段序 + 语句跨度内目标表达式（目标含捕获变量）。
        /// </summary>
        private static bool WiringAnchorsHold(string fileText, string[] expected)
        {
            if (CountOf(fileText, "onClick.AddListener") != expected.Length) return false;
            List<Registration> regs = ParseRegistrations(fileText);
            if (regs.Count != expected.Length) return false;
            for (int i = 0; i < expected.Length; i++)
            {
                int bar = expected[i].IndexOf('|');
                if (bar <= 0) return false;
                string field = expected[i].Substring(0, bar);
                string anchor = expected[i].Substring(bar + 1);
                if (!string.Equals(field, regs[i].Field, StringComparison.Ordinal)) return false;
                string statement = fileText.Substring(regs[i].Start, regs[i].End - regs[i].Start + 1);
                if (!statement.Contains(anchor)) return false;
            }
            return true;
        }

        /// <summary>A2 顺序锁：创建点索引 &lt; 注册点索引（4 处例外逐处登记在 <see cref="CreationOrderExempt"/>）。</summary>
        private static bool CreationOrderHolds(string file, string fileText, string[] expected)
        {
            List<Registration> regs = ParseRegistrations(fileText);
            for (int i = 0; i < expected.Length; i++)
            {
                int bar = expected[i].IndexOf('|');
                string field = expected[i].Substring(0, bar);
                if (CreationOrderExempt(file, field)) continue;
                int created = fileText.IndexOf(field + " = ", StringComparison.Ordinal);
                if (created < 0 || created >= regs[i].Start) return false;
            }
            return true;
        }

        /// <summary>A 链禁别名（规格 §5.3）：禁 RemoveAllListeners / 禁重新挂 UnityEvent / 禁直调 Invoke。</summary>
        private static bool NoRegistrationAliases(string fileText)
        {
            return CountOf(fileText, "RemoveAllListeners") == 0
                   && CountOf(fileText, "onClick = new") == 0
                   && CountOf(fileText, ".onClick.Invoke") == 0;
        }

        private static int TotalWiringEntries()
        {
            return RegSkillForgePanel.Length + RegAdminPanel.Length + RegPresentationTuningPanel.Length
                   + RegPhantomChoicePanel.Length + RegPresentationResourcePicker.Length
                   + RegSkillLibraryAdminPanel.Length + RegAwakenPanel.Length + RegCraftingTabHost.Length
                   + RegCraftingTabAppearanceView.Length + RegPresentationExportPanel.Length
                   + RegAlertModal.Length + RegCraftingTabArrowQuickbarView.Length
                   + RegCraftingTabEquipmentView.Length + RegCraftingTabFoodQuickbarView.Length
                   + RegCraftingTabStatsView.Length;
        }

        private static void AssertWiringFile(string file, string[] expected)
        {
            string text = Src("src", file + ".cs");
            Assert.Equal(expected.Length, CountOf(text, "onClick.AddListener"));
            Assert.True(WiringAnchorsHold(text, expected), file + " 接线锁不符（计数 / 字段序 / 目标表达式）");
            Assert.True(CreationOrderHolds(file, text, expected), file + " 有注册点先于创建点（A2 顺序锁）");
            Assert.True(NoRegistrationAliases(text), file + " 出现 A 链禁用别名");
            // A 链创建点唯一（规格 §5.3）：该文件 **裸 AddComponent<Button>() 数 = 附录 C-15 登记数**
            // （工厂内建的按钮不在文件面，DdUiKit 三工厂单列）。
            Assert.Equal(BareButtonCount(file), CountOf(text, "AddComponent<Button>()"));
        }

        /// <summary>逐文件裸 <c>AddComponent&lt;Button&gt;()</c> 基线（规格 §5.3 创建点唯一锁）。</summary>
        private static int BareButtonCount(string file)
        {
            switch (file)
            {
                case "SkillForgePanel": return 6;
                case "AdminPanel": return 2;
                case "PresentationTuningPanel": return 2;
                case "PhantomChoicePanel": return 2;
                case "PresentationResourcePicker": return 2;
                case "SkillLibraryAdminPanel": return 2;
                // 奖池卡可点化：三张卡各自把自己的 Bg 变成整卡按钮（循环里 1 处裸 AddComponent）
                case "AwakenPanel": return 1;
                case "CraftingTabAppearanceView": return 2;
                // r19：「角色」入口钮不再走 NativeTab 玻璃工厂，改为裸建原版风按钮（1 处 AddComponent<Button>）
                case "CraftingTabHost": return 1;
                case "PresentationExportPanel": return 1;
                default: return 0;
            }
        }

        private static readonly string[] RegSkillForgePanel =
        {
            // 批 C P3b（19 编辑器归位）：19 个专用编辑器的注册点随 UI 撤除一并退役（表按源码注册序机械重生成）。
            // 批 C P3c（撤专家 raw）：11 个注册点同批退役——旧字典编辑器的「添加参数行」(key/v/添加 ×2 槽 = 6)、
            // 效果块旧倍率行 1（kindBtn）+ 旧效果块参数行 4（kind/参数行/删键），65 → 54。
            "btn|Open",
            "backdropBtn|Close",
            "closeBtn|Close",
            "btn|OnCategoryClicked(idx)",
            "s_pagePrevBtn|OnPagePrev",
            "s_pageNextBtn|OnPageNext",
            "s_libraryRejectBtn|OnLibraryRejectClick",
            "s_trialBtn|OnTrial",
            "s_saveAsBtn|OnSaveAs",
            "s_copyCustomBtn|OnCopyAsCustom",
            "s_saveBtn|OnSaveToLibrary",
            "s_undoBtn|OnUndo",
            "s_redoBtn|OnRedo",
            "s_clearBtn|OnClearCards",
            "addPayloadBtn|OnAddPayload",
            "s_descAutoBtn|OnToggleDescAuto",
            "exportShareBtn|OnExportShare",
            "importShareBtn|OnImportShare",
            "btnYes|OnConfirmClear",
            "btnNo|OnCancelClear",
            // F11 第 12 条：左栏模板删除按钮（本地可自删；服务器置灰仅房主可删）
            "deleteBtn|OnDeleteTemplate(deleteId)",
            // B7（D10 / spec §7.3）：来源=服务器只读缓存的定义带「保存到本地」钮（客机显式落本地库）
            "saveLocalBtn|OnSaveCacheDefToLocal(saveId)",
            "row.Button|OnSelectTemplate(id)",
            "selectBtn|OnSelectCard(selKind",
            "removeBtn|OnRemovePayload(idx)",
            "removeBtn|OnRemoveStageCard(stageKind)",
            "leftBtn|OnMovePayload(idx",
            "rightBtn|OnMovePayload(idx",
            "row.Button|OpenPickerFor(captured)",
            "s_animLoopToggleBtn|OnAnimLoopToggle",
            "row.Button|OnControlCycle(row)",
            "row.Button|OpenSelectDropdown(row)",
            "backdropBtn|CloseDropdown",
            "btn|OnDropdownOptionPicked(capturedWire)",
            "head.Button|toggle();",
            "slotBtn|def.Slot = SkillForgeDesignYearRules.ClampSlot(parsed);",
            "phaseBtn|string cur = SkillForgeEditing.GetPhaseHookPhase(def",
            "del|SkillForgeEditing.RemovePhaseHook(def",
            "onRow.Button|bool next = !SkillForgeEditing.SkillForgeControlDrEditor.G",
            "area.FullPreviewBtn|OnAnimLoopFullPreview",
            "area.ClearSegBtn|OnAnimLoopClearSeg",
            "backdropBtn|OnCloseShare",
            "closeBtn|OnCloseShare",
            "exportBtn|RefreshShareExport",
            "copyBtn|OnCopyShareCode",
            "pasteBtn|OnPasteShareCode",
            "importBtn|OnConfirmShareImport",
            "addStatBtn|OpenEnumDropdown(addStatBtn.GetComponent<RectTransform>()",
            "addBtn|OnPassiveEffectAdd(def, addRow)",
            "row.Button|OnPassiveEffectRename(def, row, capturedKey, wire)",
            "delBtn|ForgePanelLayerMap.TryWritePassiveEffect(def, captured, \"\")",
            "metaSelectBtn|OpenMetaEnumDropdown(row",
            "metaToggleBtn|OnMetaToggleCycle(row",
            "row.Button|SkillV2Enums.ToWire(def.Payloads[idx].Kind)",
            "head.Button|ForgePanelLayerMap.TryWrite(def, layer, meta.Field, index, next)",
            // F11 第二改：伤害拆散每段「类型下拉」（11 种单源 DamageTypeOptions）
            "row.Button|OpenEnumDropdown(row.Button.GetComponent<RectTransform>(), typeLabel, typeWires, typeNow,",
            // 增删段批（2026-12-18 尘需求）：伤害拆散「＋ 加一段 / － 删一段」两个按钮（源码序紧接类型下拉之后）
            "addSegBtn|TryAddCompositionSegment(displayRows, out nextRows)",
            "removeSegBtn|TryRemoveLastCompositionSegment(raw, displayRows, out newRaw, out newRows)",
            "row.Button|ForgePanelLayerMap.TryWriteCompositeProjectileShape(def, \"shape_kind\", wire)",
            "row.Button|ForgePanelLayerMap.TryWriteCompositeProjectileShape(def, \"shape\", wire)",
        };

        private static readonly string[] RegAdminPanel =
        {
            "btn|Open",
            "btn|spec.OnClick(captured)",
            "rightBtn|spec.OnRightClick(captured)",
            "backdropBtn|Close",
            "closeBtn|Close",
            "s_tabOps|ShowTab(TabOps)",
            "s_tabTemplates|ShowTab(TabTemplates)",
            // world-profiles-ui：三态页签 + 世界档案页 9 处新注册点（+1 页签 / +1 刷新 / +4 行钮 / +1 候选行 / +2 改绑弹窗钮）⇒ 18 → 27。
            "s_tabWorlds|ShowTab(TabWorlds)",
            "s_tabAudit|ShowTab(TabAudit)",
            "yesBtn|OnConfirmYes",
            "noBtn|OnConfirmNo",
            "switchBtn|OnSwitchSoul",
            "ringBtn|OnAddRing",
            "s_chipAuto|s_forceType = \"\"",
            "s_chipActive|s_forceType = \"active\"",
            "s_chipPassive|s_forceType = \"passive\"",
            "learnBtn|OnLearnSkills",
            "learnByNameBtn|OnLearnByName",
            "xpBtn|OnGrantXp",
            "clearAllBtn|OnClearAllSkills",
            "s_worldRefreshBtn|RefreshWorldsTab",
            "unbindBtn|OnWorldUnbind(capturedKey, capturedPlayerId)",
            "clearProfileBtn|OnWorldClearProfile(capturedKey, capturedPlayerId)",
            "rebindBtn|OnWorldRebindPick(capturedKey, capturedPlayerId)",
            "clearAccountBtn|OnWorldClearAccount(capturedKey)",
            "pickBtn|OnRebindPickTarget(capturedPlayerId)",
            "s_rebindConfirmBtn|OnRebindConfirm",
            "s_rebindCancelBtn|HideRebindOverlay",
        };

        private static readonly string[] RegPresentationTuningPanel =
        {
            "btn|Open",
            "backdropBtn|Close",
            "exportBtn|PresentationExportPanel.Open()",
            "closeBtn|Close",
            "s_animBtn|OnPickAnim",
            "animPreview|OnPreviewAnim",
            "s_soundBtn|OnPickSound",
            "soundPreview|OnPreviewSound",
            "s_vfxBtn|OnPickVfx",
            "vfxPreview|OnPreviewVfx",
            "saveBtn|OnSave",
            "delBtn|OnDelete",
            "row.Button|OnSelectSkill(idx)",
        };

        private static readonly string[] RegPhantomChoicePanel =
        {
            "gearBtn|Open",
            "backdropBtn|Close",
            "s_showTuneBtn|OnShowTune",
            "s_resetBtn|OnReset",
            "s_saveBtn|OnSave",
            "s_tuneResetBtn|OnTuneReset",
            "s_hideTuneBtn|OnHideTune",
            "ob.Button|if (onClick != null) onClick(idx)",
        };

        private static readonly string[] RegPresentationResourcePicker =
        {
            "backdropBtn|Close",
            "closeBtn|Close",
            "btn|OnCategoryClicked(idx)",
            "confirmBtn|OnConfirm",
            "noneBtn|OnNone",
            "cancelBtn|Close",
            "row.Button|OnRowClicked(v)",
        };

        private static readonly string[] RegSkillLibraryAdminPanel =
        {
            "btn|Open",
            "backdropBtn|Close",
            "closeBtn|Close",
            // 数值配置批 b（spec §19 四）：页面切换芯片（技能库 / 积分平衡）——文件内注册序在 chip 之前
            "pageBtn|SwitchPage((SkillLibPage)captured)",
            "chip|s_filter = (SkillLibraryFilter)captured",
            "s_toggleBtn|OnToggleSelected",
            "s_removeBtn|OnClickRemoveSelected",
            "btn|SelectRow(captured)",
        };

        private static readonly string[] RegAwakenPanel =
        {
            "btnClose|Hide",
            // 奖池卡可点化（2026-12-08）：整卡即按钮（挂在卡底 Bg 上的 Button），旧小【觉醒】钮已移除
            "cardBtn|() => OnPoolCardClick(idx)",
            "btnReroll|OnRerollClick",
            // S16（2026-12-17 尘拍板）：删 S11 误加的【清空武魂】按钮（btnClearSoul|OnClearSoulClick 回退）
            "btnResultOk|OnResultOk",
            "btnConfirmYes|OnConfirmYes",
            "btnConfirmNo|OnConfirmNo",
        };

        private static readonly string[] RegCraftingTabHost =
        {
            "_charEntryButton|EnterCharacterMode()",
            "_modeCraftBtn|ExitCharacterMode()",
            "_modeCharBtn|EnterCharacterMode()",
            "_tabAppearanceBtn|OnCharTabClicked(CharTab.Appearance)",
            "_tabSkillsBtn|OnCharTabClicked(CharTab.Skills)",
            "_tabAttributesBtn|OnCharTabClicked(CharTab.Attributes)",
        };

        private static readonly string[] RegCraftingTabAppearanceView =
        {
            "_boneSummaryBtn|OnBoneSummaryClicked()",
            "_fuseAllBtn|OnFuseAll()",
            "card.StripBtn|CraftingTabBoneView.StripBone(slot)",
            "card.FuseBtn|CraftingTabBoneView.FuseBestBone(slot)",
        };

        private static readonly string[] RegPresentationExportPanel =
        {
            "backdropBtn|Close",
            "closeBtn|Close",
            "writeBtn|OnWrite",
            "cancelBtn|Close",
        };

        private static readonly string[] RegAlertModal =
        {
            "closeButton|Hide",
        };

        private static readonly string[] RegCraftingTabArrowQuickbarView =
        {
            "w.Slot.Button|OnSlotClicked(idx)",
        };

        private static readonly string[] RegCraftingTabEquipmentView =
        {
            "w.Slot.Button|OnSlotClicked(idx)",
        };

        private static readonly string[] RegCraftingTabFoodQuickbarView =
        {
            "w.Slot.Button|OnSlotClicked(idx)",
        };

        private static readonly string[] RegCraftingTabStatsView =
        {
            "btn|OnDetailTabClicked(tab)",
        };

        [Fact]
        public void Wiring_SkillForgePanel_AllRegistrationsLocked()
        {
            AssertWiringFile("SkillForgePanel", RegSkillForgePanel);
            // 194 总账：15 张表合计 = 附录 A 登记数（片 1b 分页两枚按钮 +2：188 → 190；片 2′ 复制为自定义 +1 ⇒ 191；
            // 片 5b-1 五层导航 +3：主动/被动分流 + meta 选择/开关渲染器 ⇒ 194；片 5b-2 效果块 meta 编辑器 +2、
            // 被动属性多行 +4、造型成对写 +2 ⇒ 202）。
            // 批 C P1（2026-12-11）：相位「＋添加」注册点随死代码编辑器删除 ⇒ 204 → 203
            // 批 C P3a（2026-12-11 单档化）：−2（三档页签 OnTierClicked / 主动被动页签 OnKindSplitClicked）
            // +1（基础卡身份/演出折叠组组头按钮，一处注册两处调用）⇒ 203 → 202
            // 批 C P3b（19 编辑器归位）：本文件注册点随编辑器撤除 124 → 65（差 59），总账 202 → 143。
            // 批 C P3c（撤专家 raw）：11 个注册点（添加参数行 6 + 旧倍率行 1 + 旧效果块参数行 4）退役 ⇒ 143 − 11 = 132。
            // R-s2 s2e：+1 注册点（s_libraryRejectBtn|OnLibraryRejectClick）⇒ 132 + 1 = 133。
            // B05 祭坛清空武魂（2026-12-17）：AwakenPanel +1 注册点（btnClearSoul|OnClearSoulClick）⇒ 133 + 1 = 134。
            // S16（2026-12-17 尘拍板：洗错了——不是新增清空武魂，是把【洗练】改成清技+清环+换武魂+等级钳10）：
            // 删【清空武魂】按钮（btnClearSoul|OnClearSoulClick 回退）⇒ 134 − 1 = 133。
            // A06-e 服主管理面板「给经验」行（2026-12-17 尘需求）：AdminPanel +1 注册点（xpBtn|OnGrantXp）⇒ 133 + 1 = 134。
            // F11（2026-12-17 12 项链第六）：SkillForgePanel +2 注册点（左栏模板删除钮 deleteBtn；伤害拆散类型下拉 row.Button）⇒ 134 + 2 = 136。
            // B7（world-store 客机只读缓存 + 保存到本地）：SkillForgePanel +1 注册点（左栏服务器缓存行「保存到本地」钮 saveLocalBtn）⇒ 136 + 1 = 137。
            // 增删段批（2026-12-18 尘需求）：SkillForgePanel +2 注册点（伤害拆散「＋ 加一段」addSegBtn / 「－ 删一段」removeSegBtn）⇒ 137 + 2 = 139。
            // world-profiles-ui（2026-12-20 尘需求）：AdminPanel +9 注册点（第 3 页签「世界档案」）⇒ 139 + 9 = 148；
            // 同批把 docs/项目交接.md 里停在 137 的旧计数一并改成实值 148（两边统一）。
            // [规格同步 · 2026-12-27 forge-audit] AdminPanel +1 注册点（s_tabAudit|ShowTab(TabAudit)，第 4 页签「审核」）⇒ 148 + 1 = 149。
            Assert.Equal(149, TotalWiringEntries());

            // 变异 M8：循环捕获变量 captured → 常量 0（保持可编译）⇒ 捕获变量锁必红。
            string m8 = MutateOnce(Src("src", "SkillForgePanel.cs"), "OpenPickerFor(captured)", "OpenPickerFor(0)");
            AssertBalanced(m8);
            Assert.False(WiringAnchorsHold(m8, RegSkillForgePanel), "M8 存活：捕获变量换成常量后没被抓");
        }

        [Fact]
        public void Wiring_AdminPanel_AllRegistrationsLocked()
        {
            AssertWiringFile("AdminPanel", RegAdminPanel);
            // 变异 M24：在某注册点前插一行 RemoveAllListeners() ⇒ A 链禁别名锁必红。
            string m24 = MutateOnce(Src("src", "AdminPanel.cs"),
                "            btn.onClick.AddListener(Open);",
                "            btn.onClick.RemoveAllListeners();\n            btn.onClick.AddListener(Open);");
            AssertBalanced(m24);
            Assert.False(NoRegistrationAliases(m24), "M24 存活：RemoveAllListeners 没被禁别名锁抓住");
        }

        [Fact]
        public void Wiring_PresentationTuningPanel_AllRegistrationsLocked()
        {
            AssertWiringFile("PresentationTuningPanel", RegPresentationTuningPanel);
        }

        [Fact]
        public void Wiring_PhantomChoicePanel_AllRegistrationsLocked()
        {
            AssertWiringFile("PhantomChoicePanel", RegPhantomChoicePanel);
        }

        [Fact]
        public void Wiring_PresentationResourcePicker_AllRegistrationsLocked()
        {
            AssertWiringFile("PresentationResourcePicker", RegPresentationResourcePicker);
        }

        [Fact]
        public void Wiring_SkillLibraryAdminPanel_AllRegistrationsLocked()
        {
            AssertWiringFile("SkillLibraryAdminPanel", RegSkillLibraryAdminPanel);
        }

        [Fact]
        public void Wiring_AwakenPanel_AllRegistrationsLocked()
        {
            AssertWiringFile("AwakenPanel", RegAwakenPanel);
        }

        [Fact]
        public void Wiring_CraftingTabHost_AllRegistrationsLocked()
        {
            AssertWiringFile("CraftingTabHost", RegCraftingTabHost);
        }

        [Fact]
        public void Wiring_CraftingTabAppearanceView_AllRegistrationsLocked()
        {
            AssertWiringFile("CraftingTabAppearanceView", RegCraftingTabAppearanceView);
            // 变异 M6 / M7（规格 §7.4）：删一处 strip 注册行 ⇒ 计数锁红；目标名换 FuseBestBone ⇒ 目标名锁红。
            string text = Src("src", "CraftingTabAppearanceView.cs");
            string m6 = MutateOnce(text,
                "                card.StripBtn.onClick.AddListener(delegate { CraftingTabBoneView.StripBone(slot); });\n",
                string.Empty);
            AssertBalanced(m6);
            Assert.Equal(3, CountOf(m6, "onClick.AddListener"));
            Assert.False(WiringAnchorsHold(m6, RegCraftingTabAppearanceView), "M6 存活：删注册行后计数锁没抓住");
            string m7 = MutateOnce(text, "CraftingTabBoneView.StripBone(slot)", "CraftingTabBoneView.FuseBestBone(slot)");
            AssertBalanced(m7);
            Assert.False(WiringAnchorsHold(m7, RegCraftingTabAppearanceView), "M7 存活：目标名换了没被抓");
        }

        [Fact]
        public void Wiring_PresentationExportPanel_AllRegistrationsLocked()
        {
            AssertWiringFile("PresentationExportPanel", RegPresentationExportPanel);
        }

        [Fact]
        public void Wiring_AlertModal_AllRegistrationsLocked()
        {
            AssertWiringFile("AlertModal", RegAlertModal);
        }

        [Fact]
        public void Wiring_CraftingTabArrowQuickbarView_AllRegistrationsLocked()
        {
            AssertWiringFile("CraftingTabArrowQuickbarView", RegCraftingTabArrowQuickbarView);
        }

        [Fact]
        public void Wiring_CraftingTabEquipmentView_AllRegistrationsLocked()
        {
            AssertWiringFile("CraftingTabEquipmentView", RegCraftingTabEquipmentView);
        }

        [Fact]
        public void Wiring_CraftingTabFoodQuickbarView_AllRegistrationsLocked()
        {
            AssertWiringFile("CraftingTabFoodQuickbarView", RegCraftingTabFoodQuickbarView);
        }

        [Fact]
        public void Wiring_CraftingTabStatsView_AllRegistrationsLocked()
        {
            AssertWiringFile("CraftingTabStatsView", RegCraftingTabStatsView);
        }


        // ============================================================================================
        // 六、四链路（14 例）：B 3 / C 5 / D 6（规格 §5.3）
        // ============================================================================================

        [Fact]
        public void SourceLock_ChainB_ClickHandlerClassIsSealedAndSingle()
        {
            // B 链路①：组件类名 + IPointerClickHandler 实现 + OnPointerClick 恰 1 个实现（类住在槽位视图宿主）。
            string bone = Src("src", "CraftingTabBoneView.cs");
            string tabHost = Src("src", "CraftingTabHost.cs");
            Assert.Contains("public sealed class SkillSlotClick : MonoBehaviour, IPointerClickHandler", tabHost);
            Assert.Equal(1, CountOf(tabHost, "OnPointerClick"));
            Assert.Equal(0, CountOf(bone, "class SkillSlotClick"));
        }

        [Fact]
        public void SourceLock_ChainB_SingleMountPointAndClickTarget()
        {
            // B 链路②：全仓唯一挂载点（N 槽由循环展开）+ Clicked 目标 = OnSlotClicked。
            string bone = Src("src", "CraftingTabBoneView.cs");
            Assert.Equal(1, CountOf(AllSrcText(), "AddComponent<SkillSlotClick>()"));
            Assert.Equal(1, CountOf(bone, "AddComponent<SkillSlotClick>()"));
            string wire = MethodBody(bone, "private static void WireSkillSlotEvents(");
            Assert.Contains("click.Clicked = delegate", wire);
            Assert.Contains("OnSlotClicked(slotIdx)", wire);
        }

        [Fact]
        public void SourceLock_ChainB_DraggingGuardAndNoOnClickInWireSlotEvents()
        {
            // B 链路③：dragging 守卫必须在（拖拽收尾的抬起不许当点击）+ 该断言面禁 onClick（双链重复触发）。
            string bone = Src("src", "CraftingTabBoneView.cs");
            string wire = MethodBody(bone, "private static void WireSkillSlotEvents(");
            Assert.Contains("if (dragging) return;", wire);
            Assert.Contains("Clicked(SlotIndex, eventData != null && eventData.dragging)", Src("src", "CraftingTabHost.cs"));
            Assert.Equal(0, CountOf(wire, "onClick.AddListener"));

            // 变异 M9：去掉 dragging 守卫（写成空块，参数仍被使用 ⇒ 可编译）。
            string m9 = MutateOnce(wire, "if (dragging) return;", "if (dragging) { }");
            AssertBalanced(m9);
            Assert.False(m9.Contains("if (dragging) return;"), "M9 存活：dragging 守卫删掉后没被抓");

            // 变异 M10：在 WireSkillSlotEvents 体尾插一行 onClick 注册 ⇒ 禁 onClick 锁必红。
            string m10 = MutateOnce(wire, "ns.PointerExited = delegate (PointerEventData e) { HideTooltip(); };",
                "ns.PointerExited = delegate (PointerEventData e) { HideTooltip(); };\n" +
                "            ns.Root.gameObject.GetComponent<Button>().onClick.AddListener(delegate { OnSlotClicked(idx); });");
            AssertBalanced(m10);
            Assert.True(CountOf(m10, "onClick.AddListener") > 0, "M10 存活：双链重复触发没被抓");
        }

        [Fact]
        public void SourceLock_ChainC_DragAdapterSingleMount()
        {
            // C 链路①：全仓 AddComponent<DdDragAdapter>() 恰 1（槽位链唯一挂载点）。
            Assert.Equal(1, CountOf(AllSrcText(), "AddComponent<DdDragAdapter>()"));
            Assert.Equal(1, CountOf(Src("src", "CraftingTabBoneView.cs"), "AddComponent<DdDragAdapter>()"));

            // 变异 M11：换成自实现拖拽组件 ⇒ 挂载点计数 0 ⇒ 锁红。
            string m11 = MutateOnce(Src("src", "CraftingTabBoneView.cs"),
                "AddComponent<DdDragAdapter>()", "AddComponent<SelfMadeDragHandler>()");
            AssertBalanced(m11);
            Assert.Equal(0, CountOf(m11, "AddComponent<DdDragAdapter>()"));
        }

        [Fact]
        public void SourceLock_ChainC_HoverAdapterSingleMount()
        {
            // C 链路②：全仓 AddComponent<DdHoverAdapter>() 恰 1，且挂在 NativeSlot.Create（唯一挂 hover 处）。
            Assert.Equal(1, CountOf(AllSrcText(), "AddComponent<DdHoverAdapter>()"));
            string kit = Src("src", "DdUiKit.cs");
            Assert.Equal(1, CountOf(kit, "AddComponent<DdHoverAdapter>()"));
            string create = MethodBody(kit, "public static NativeSlot Create(");
            Assert.Contains("AddComponent<DdHoverAdapter>()", create);
        }

        [Fact]
        public void SourceLock_ChainC_ThreeDragCallbacksWired()
        {
            // C 链路③：三回调各 1 + 目标方法名（BeginDragging / Dropped / EndDragging）。
            string wire = MethodBody(Src("src", "CraftingTabBoneView.cs"), "private static void WireSkillSlotEvents(");
            Assert.Equal(1, CountOf(wire, "drag.BeginDragging ="));
            Assert.Equal(1, CountOf(wire, "drag.Dropped ="));
            Assert.Equal(1, CountOf(wire, "drag.EndDragging ="));
            Assert.Contains("OnSlotBeginDrag(idx)", wire);
            Assert.Contains("OnSlotDrop(idx)", wire);
            Assert.Contains("OnSlotEndDrag()", wire);
        }

        [Fact]
        public void SourceLock_ChainC_BoneViewHasNoSelfDragHandler()
        {
            // C 链路④：槽位链文件零 IDragHandler 自实现。**禁做全仓 IDragHandler 锁**（PreviewCloneRig /
            // AnimLoopDrag 是既有合法实现，全仓锁开局即红，规格 §5.3 C 末条）。
            Assert.Equal(0, CountOf(Src("src", "CraftingTabBoneView.cs"), "IDragHandler"));
            Assert.True(CountOf(AllSrcText(), "IDragHandler") >= 3, "全仓 IDragHandler 合法实现不见了（锁面基准漂移）");
        }

        [Fact]
        public void SourceLock_ChainC_DragCallbacksDoNotDuplicateClickAction()
        {
            // C 链路⑤：拖拽三回调不得把点击动作再做一次（`OnSlotClicked` 在挂接体内只允许点击链 1 处）。
            string wire = MethodBody(Src("src", "CraftingTabBoneView.cs"), "private static void WireSkillSlotEvents(");
            Assert.Equal(1, CountOf(wire, "OnSlotClicked("));
        }

        [Fact]
        public void SourceLock_ChainD_AnimBrowserFiveHitTests()
        {
            // D 链路①：判定函数存在（恰 5 处 RectangleContainsScreenPoint）+ 鼠标左键入口恰 1。
            string file = Src("src", "AnimBrowser.cs");
            Assert.Equal(5, CountOf(file, "RectTransformUtility.RectangleContainsScreenPoint("));
            Assert.Equal(1, CountOf(file, "Input.GetMouseButtonDown(0)"));
        }

        [Fact]
        public void SourceLock_ChainD_SoundBrowserFiveHitTests()
        {
            string file = Src("src", "SoundBrowser.cs");
            Assert.Equal(5, CountOf(file, "RectTransformUtility.RectangleContainsScreenPoint("));
            Assert.Equal(1, CountOf(file, "Input.GetMouseButtonDown(0)"));
        }

        [Fact]
        public void SourceLock_ChainD_AnimBrowserHitOrderIsCloseCatPrevNextGrid()
        {
            // D 链路②：命中顺序锁（close → cat → prev → next → grid）。
            string body = MethodBody(Src("src", "AnimBrowser.cs"), "void Update()");
            Assert.True(HitOrderIsCloseCatPrevNextGrid(body), "AnimBrowser 命中顺序被改动");

            // 变异 M13：prev / next 两条命中行互换（含行首缩进，整行交换）⇒ 顺序锁必红。
            const string prevLine = "if (prevRect != null && RectTransformUtility.RectangleContainsScreenPoint(prevRect, mp, null)) { page--; Refresh(); return; }";
            const string nextLine = "if (nextRect != null && RectTransformUtility.RectangleContainsScreenPoint(nextRect, mp, null)) { page++; Refresh(); return; }";
            string m13 = MutateOnce(body, prevLine + "\n                " + nextLine,
                nextLine + "\n                " + prevLine);
            AssertBalanced(m13);
            Assert.False(HitOrderIsCloseCatPrevNextGrid(m13), "M13 存活：prev/next 顺序互换后没被抓");
        }

        [Fact]
        public void SourceLock_ChainD_SoundBrowserHitOrderIsCloseCatPrevNextGrid()
        {
            string body = MethodBody(Src("src", "SoundBrowser.cs"), "void Update()");
            Assert.True(HitOrderIsCloseCatPrevNextGrid(body), "SoundBrowser 命中顺序被改动");
        }

        private static bool HitOrderIsCloseCatPrevNextGrid(string body)
        {
            int close = body.IndexOf("closeRect != null &&", StringComparison.Ordinal);
            int cat = body.IndexOf("catRects[i]", StringComparison.Ordinal);
            int prev = body.IndexOf("prevRect != null &&", StringComparison.Ordinal);
            int next = body.IndexOf("nextRect != null &&", StringComparison.Ordinal);
            int grid = body.IndexOf("gridRects[i]", StringComparison.Ordinal);
            return close >= 0 && close < cat && cat < prev && prev < next && next < grid;
        }

        [Fact]
        public void SourceLock_ChainD_IsTypingGuardInBothWindows()
        {
            // D 链路③：输入框聚焦时不命中（IsTyping 守卫），两窗必备。
            string anim = MethodBody(Src("src", "AnimBrowser.cs"), "void Update()");
            string sound = MethodBody(Src("src", "SoundBrowser.cs"), "void Update()");
            Assert.Contains("if (DouluoPlugin.IsTyping()) return;", anim);
            Assert.Contains("if (DouluoPlugin.IsTyping()) return;", sound);

            // 变异 M12：删掉 AnimBrowser 的 IsTyping 守卫（写成等价空块，可编译）⇒ 锁红。
            string m12 = MutateOnce(anim, "if (DouluoPlugin.IsTyping()) return;", "if (DouluoPlugin.IsTyping()) { }");
            AssertBalanced(m12);
            Assert.False(m12.Contains("if (DouluoPlugin.IsTyping()) return;"), "M12 存活：IsTyping 守卫删掉后没被抓");
        }

        [Fact]
        public void SourceLock_ChainD_BothWindowsCarryNoButton()
        {
            // D 链路④：手写命中窗禁加 Button（加了就是双链）；既有 `catch { }` 本波不许改也不许新增。
            string anim = Src("src", "AnimBrowser.cs");
            string sound = Src("src", "SoundBrowser.cs");
            Assert.Equal(0, CountOf(anim, "AddComponent<Button>()"));
            Assert.Equal(0, CountOf(sound, "AddComponent<Button>()"));
            // 既有空 catch 基线（Gate b 在案，本波不许改也不许新增）。
            Assert.Equal(8, CountOf(anim, "catch { }"));
            Assert.Equal(6, CountOf(sound, "catch { }"));

            // 变异 M26：给 AnimBrowser 加一处 AddComponent<Button>() ⇒ 零 Button 锁必红。
            string m26 = MutateOnce(anim, "if (!Input.GetMouseButtonDown(0)) return;",
                "gameObject.AddComponent<Button>();\n            if (!Input.GetMouseButtonDown(0)) return;");
            AssertBalanced(m26);
            Assert.True(CountOf(m26, "AddComponent<Button>()") > 0, "M26 存活：命中窗被加 Button 后没被抓");
        }

        // ============================================================================================
        // 七、生命周期（7 例）：NeedsRebuild 8 项 + 父变 2 项 + `!_built` 闩 + rebuild 自增恰 1
        //                      + R5-1 禁静态引用缓存锁 + Dictionary< 零新增 + ShieldBar 探针只读
        // ============================================================================================

        [Fact]
        public void SourceLock_LifecycleNeedsRebuildChecksAllEightFields()
        {
            // 规格 §7.3 生命周期组：8 项引用**按字段名逐项**（数数锁会漏，M14 锁的就是「删掉一项」）。
            string body = MethodBody(Src("src", "CraftingTabHost.cs"), "private bool NeedsRebuild(InventoryGui gui)");
            string[] fields =
            {
                "_charEntryButton", "_charSheetPanel", "_leftCommonRoot", "_viewAppearance",
                "_viewSkills", "_viewAttributes", "_appearanceView", "_statsView",
            };
            for (int i = 0; i < fields.Length; i++)
            {
                Assert.Contains("if (" + fields[i] + " == null", body);
            }

            // 变异 M14：整行删掉 `_statsView` 一项（仍可编译）⇒ 字段名锁必红。
            string m14 = MutateOnce(body, "            if (_statsView == null) return true;\n", string.Empty);
            AssertBalanced(m14);
            Assert.False(m14.Contains("_statsView"), "M14 存活：删掉 _statsView 检查后没被抓");
        }

        [Fact]
        public void SourceLock_LifecycleNeedsRebuildChecksTwoParentChanges()
        {
            // 父变两项（m_tabUpgrade 的父 / m_inventoryRoot）按字段名逐项。
            string body = MethodBody(Src("src", "CraftingTabHost.cs"), "private bool NeedsRebuild(InventoryGui gui)");
            Assert.Contains("gui.m_tabUpgrade != null && _tabParent != gui.m_tabUpgrade.transform.parent", body);
            Assert.Contains("gui.m_inventoryRoot != null && _charSheetPanel.parent != gui.m_inventoryRoot.transform", body);
        }

        [Fact]
        public void SourceLock_LifecycleBuiltLatchIsSingleWrite()
        {
            // `!_built` 闩：NeedsRebuild 首判；`_built` 只在 BuildUi 末尾置真，全文无置假（重建靠销毁/重挂）。
            string host = Src("src", "CraftingTabHost.cs");
            string needs = MethodBody(host, "private bool NeedsRebuild(InventoryGui gui)");
            Assert.Contains("if (!_built) return true;", needs);
            Assert.Equal(1, CountOf(host, "_built = true;"));
            Assert.Equal(0, CountOf(host, "_built = false;"));
        }

        [Fact]
        public void SourceLock_LifecycleRebuildCounterIncrementsOnceInBuildUi()
        {
            // 规格 §4.4：rebuild 计数器唯一自增点在 BuildUi 体内（B2 交付的纯观测量）。
            string host = Src("src", "CraftingTabHost.cs");
            string build = MethodBody(host, "private void BuildUi(InventoryGui gui)");
            Assert.Equal(1, CountOf(build, "_rebuildCount++"));
            Assert.Equal(1, CountOf(host, "_rebuildCount++"));
        }

        private static readonly Regex StaticRefFieldPattern = new Regex(
            "^[ \\t]*(?:private|public|internal|protected)?[ \\t]*static[ \\t]+(?:Button|RectTransform|Image|GameObject|TMP_Text|Text)[ \\t]+([A-Za-z_][A-Za-z0-9_]*)[ \\t]*(?:=|;)",
            RegexOptions.Multiline);

        private static List<string> StaticRefFieldNames(string text)
        {
            var names = new List<string>();
            Match m = StaticRefFieldPattern.Match(StripComments(text));
            while (m.Success)
            {
                names.Add(m.Groups[1].Value);
                m = m.NextMatch();
            }
            return names;
        }

        /// <summary>R5-1 逐文件静态引用字段基线（`e47507e` 树既存 + 3 个合法单字段载体）。</summary>
        private static readonly string[] StaticRefFieldBaseline =
        {
            "DouluoHud|",
            "HudQuickbarView|",
            "CraftingTabHost|",
            "CraftingTabAppearanceView|",
            "CraftingTabBoneView|",
            "CraftingTabEquipmentView|",
            "CraftingTabFoodQuickbarView|",
            "CraftingTabArrowQuickbarView|",
            "CraftingTabStatsView|",
            "SkillForgePanel|s_canvasGo,s_overlay,s_panelRoot,s_pagePrevBtn,s_pageNextBtn,s_pageLabel,s_libraryRejectBtn,s_libraryRejectLabel,s_editorName,s_cardContent,s_previewCard,s_previewTitle,s_previewCanvasGo,s_lintText,s_trialResult,s_emptyHint,s_trialBtn,s_saveAsBtn,s_copyCustomBtn,s_saveBtn,s_saveBtnLabel,s_undoBtn,s_redoBtn,s_animLoopRowLabel,s_animLoopToggleBtn,s_animLoopToggleLabel,s_clearBtn,s_descAutoBtn,s_descPreview,s_budgetText,s_confirmOverlay,s_shareOverlay,s_shareResult,s_dropdownCanvasGo,s_dropdownOverlay,s_dropdownList,s_dropdownContent,s_dropdownScrollBox,s_dropdownTrigger,s_dropdownTriggerLabel,s_entryBtn,s_backdropBtn,s_closeBtn,s_addPayloadBtn,s_flowLabel,s_shareExportBtn,s_shareImportBtn,s_clearYesBtn,s_clearNoBtn,s_dropdownBackdropBtn,s_shareBackdropBtn,s_shareCloseBtn,s_shareWriteBtn,s_shareCopyBtn,s_sharePasteBtn,s_shareImportGoBtn,s_pickAnimBtn,s_pickSoundBtn,s_controlDrOnBtn",
            "PresentationTuningPanel|s_canvasGo,s_overlay,s_panelRoot,s_editorName,s_animBtn,s_animBtnLabel,s_soundBtn,s_soundBtnLabel,s_vfxBtn,s_vfxBtnLabel,s_budgetText,s_status,s_entryBtn,s_backdropBtn,s_exportBtn,s_closeBtn,s_animPreviewBtn,s_soundPreviewBtn,s_vfxPreviewBtn,s_saveBtn,s_deleteBtn",
            "AdminPanel|s_canvasGo,s_overlay,s_panelRoot,s_tabOps,s_tabOpsLabel,s_tabTemplates,s_tabTemplatesLabel,s_tabWorlds,s_tabWorldsLabel,s_tabAudit,s_tabAuditLabel,s_rootOps,s_rootTemplates,s_rootWorlds,s_rootAudit,s_worldHeaderText,s_worldStatusText,s_worldRefreshBtn,s_rebindOverlay,s_rebindOldText,s_rebindWarnText,s_rebindConfirmBtn,s_rebindCancelBtn,s_entryBtn,s_confirmOverlay,s_confirmTitle,s_confirmBody,s_targetText,s_soulSelText,s_chipAuto,s_chipAutoLabel,s_chipActive,s_chipActiveLabel,s_chipPassive,s_chipPassiveLabel,s_auditPathBadge,s_backdropBtn,s_closeBtn,s_confirmYesBtn,s_confirmNoBtn,s_switchSoulBtn,s_addRingBtn,s_learnBtn,s_learnByNameBtn,s_clearAllBtn,s_grantXpBtn",
            "PhantomChoicePanel|s_canvasGo,s_overlay,s_panelRoot,s_titleText,s_sndHeader,s_poseHeader,s_hintText,s_resetBtn,s_saveBtn,s_tuneArea,s_dyValue,s_scaleValue,s_tuneResetBtn,s_hideTuneBtn,s_showTuneBtn,s_gearBtn,s_backdropBtn",
            "PresentationResourcePicker|s_canvasGo,s_overlay,s_panelRoot,s_status,s_vfxArea,s_backdropBtn,s_closeBtn,s_confirmBtn,s_noneBtn,s_cancelBtn",
            "SkillLibraryAdminPanel|s_canvasGo,s_overlay,s_panelRoot,s_statsText,s_detailTitle,s_detailBudget,s_detailClamp,s_detailWhitelist,s_toggleBtn,s_toggleBtnLabel,s_removeBtn,s_removeBtnLabel,s_auditTail,s_entryBtn,s_backdropBtn,s_closeBtn",
            "PresentationExportPanel|s_canvasGo,s_overlay,s_panelRoot,s_summary,s_status,s_backdropBtn,s_closeBtn,s_writeBtn,s_cancelBtn",
            "AwakenPanel|",
            "AlertModal|",
            "AnimBrowser|",
            "SoundBrowser|",
            "ConsoleCommands|",
        };

        [Fact]
        public void SourceLock_LifecycleNoStaticReferenceCacheFieldAdded()
        {
            // R5-1 判据 1 + 判据 3（规格 §10「R5-1 禁静态引用缓存锁精确判据」块逐字落地）：
            //   扫描面 = 15 宿主文件 + 探针宿主 ConsoleCommands.cs（缓存只可能出现在这两处）；
            //   判据 1 = 逐文件静态引用字段名集合必须**等于**基线（`e47507e` 既存 + 3 载体），新增即红；
            //   判据 3 = 3 个单字段载体必须过「声明恰 1 / 赋值恰 1 且在创建点 / 访问器只 return」三断言。
            for (int i = 0; i < StaticRefFieldBaseline.Length; i++)
            {
                string[] parts = StaticRefFieldBaseline[i].Split('|');
                string actual = string.Join(",", StaticRefFieldNames(Src("src", parts[0] + ".cs")).ToArray());
                Assert.Equal(parts[1], actual);
            }

            // ---- 波 2 §5.3 / §7.3「载体三断言」**表驱动**（取代波 1 的 3 处逐项调用，不新增 [Fact]）----
            // 表 = file|field|创建方法签名；110 行 = 波 1 三载体（s_entryBtn ×2 + s_gearBtn）+ 波 2 的 107 个新载体
            //（= §5.1 的 106 + 裁决 A-1 补键载体 s_toggleOffPayloadAddBtn）。访问器签名对 107 个新载体同一
            //（SkillForgePanel/…Panel 的固定键 switch `public static Button ProbeElement(string key)`）。
            string badCarrier;
            Assert.True(StaticCarrierTableHoldsAll(out badCarrier), "载体三断言不符（声明恰 1 / 赋值恰 1 且在创建方法体内 / 访问器只 return）：" + badCarrier);
            // 批 C P1（2026-12-11）：s_phaseAddBtn 载体退役 ⇒ 110 → 109（波 2 的 107 个新载体 −1）
            // 批 C P3b（19 编辑器归位）：19 编辑器撤 UI ⇒ 52 个专属载体字段同批退役（109 → 57）。
            // R-s2 s2e：+1 载体 s_libraryRejectBtn ⇒ 50 + 1 = 51。
            // A06-e 给经验（2026-12-17 尘需求）：+1 载体 s_grantXpBtn（admin.grantxp）⇒ 51 + 1 = 52。
            // world-profiles-ui：+1 载体 s_tabWorlds（admin.tab.worlds，第 3 页签）⇒ 52 + 1 = 53。
            // [规格同步 · 2026-12-27 forge-audit] +1 载体 s_tabAudit（admin.tab.audit，第 4 页签）⇒ 53 + 1 = 54。
            Assert.Equal(54, StaticCarrierTable.Length);

            // 变异 MIN-1（B6b 裁决 §1.3(b)）：把唯一赋值**挪出创建点**（BuildGear 删行 → BuildPanel 内赋值；
            // 全文件赋值数仍为 1、访问器未污染、声明未变）⇒ 判据 3② 位置断言必红，防白名单被滥用为惰性缓存。
            string moved = MutateOnce(Src("src", "PhantomChoicePanel.cs"),
                "\n            s_gearBtn = gearBtn;\n", "\n");
            moved = MutateOnce(moved, "public static void BuildPanel()\n        {\n",
                "public static void BuildPanel()\n        {\n            s_gearBtn = null;\n");
            AssertBalanced(moved);
            Assert.Equal(1, CountOf(moved, "private static Button s_gearBtn;"));
            Assert.Equal(1, CountOf(moved, "s_gearBtn = "));
            Assert.False(StaticCarrierHolds(moved, "s_gearBtn", "public static Button ProbeElement(string key)",
                "public static void BuildGear(Transform wuhunPlate, Vector2 cardSize)"),
                "MIN-1 存活：唯一赋值被挪出创建方法体后判据 3② 没抓住");

            // 变异 M34（波 2 §8.2）：把 admin 的 s_learnBtn 赋值从创建方法 BuildOpsTab 挪到 BuildPanel
            // （全文件赋值仍恰 1、声明未变、访问器未污染）⇒ 判据 3② 位置断言必红，防「恰 1 赋值」被当创建点证据。
            string admin = Src("src", "AdminPanel.cs");
            Assert.True(StaticCarrierHolds(admin, "s_learnBtn", CarrierAccessorSignature, "private static void BuildOpsTab()"));
            string m34 = MutateOnce(admin, "\n                s_learnBtn = learnBtn;\n", "\n");
            m34 = MutateOnce(m34, "private static void BuildPanel()\n        {\n",
                "private static void BuildPanel()\n        {\n            s_learnBtn = null;\n");
            AssertBalanced(m34);
            Assert.Equal(1, CountOf(m34, "private static Button s_learnBtn;"));
            Assert.Equal(1, CountOf(m34, "s_learnBtn = "));   // 全文件赋值仍恰 1（正是判据 3② 要补的那道）
            Assert.False(StaticCarrierHolds(m34, "s_learnBtn", CarrierAccessorSignature, "private static void BuildOpsTab()"),
                "M34 存活：唯一赋值被挪出创建方法体后判据 3② 没抓住");

            // 变异 M15：探针宿主里插一行 `private static Button _cache;` ⇒ 判据 1 必红（白名单外一律红）。
            string host = Host();
            string m15 = MutateOnce(host, "        private static void RegisterReadOnly(",
                "        private static Button _cache;\n        private static void RegisterReadOnly(");
            AssertBalanced(m15);
            var names = StaticRefFieldNames(m15);
            Assert.True(names.Contains("_cache"), "M15 存活：探针里加 static Button _cache 没被 R5-1 判据 1 抓住");
            Assert.Empty(StaticRefFieldNames(host));
        }

        /// <summary>
        /// 判据 3 载体三断言 predicate（锁与变异**共用同一 predicate**：真文本须真、把赋值挪出创建点的副本须假）。
        /// ② 位置断言（MIN-1，B6b 裁决 §1.3(b)）：规格判据 3②「赋值点恰在创建点成功路径」不能只锁「全文件恰 1」，
        /// 否则惰性赋值 / 探针驱动赋值挪出创建点后 ①②③ 仍可全过。
        /// </summary>
        private static bool StaticCarrierHolds(string text, string field, string accessorSignature, string creationSignature)
        {
            string creation = MethodBody(text, creationSignature);
            string body = MethodBody(text, accessorSignature);
            return CountOf(text, "private static Button " + field + ";") == 1      // ① 声明恰 1
                && CountOf(text, field + " = ") == 1                               // ② 全文件赋值恰 1
                && CountOf(creation, field + " = ") == 1                           // ②' 赋值恰在创建方法体内
                && CountOf(body, field) == 1                                       // ③ 访问器只 return
                && body.Contains("return " + field + ";")
                && CountOf(body, "Dictionary") == 0
                && CountOf(body, "transform.Find") == 0;
        }

        /// <summary>波 2 载体访问器签名（107 个新载体全部由 `ProbeElement(string key)` 固定键 switch 返回；零 Dictionary/零扫树）。</summary>
        private const string CarrierAccessorSignature = "public static Button ProbeElement(string key)";

        /// <summary>
        /// 波 2 §5.3 / §7.3「载体三断言」表（**表驱动，不新增 [Fact]**）：file|field|创建方法签名。
        /// 110 行 = 波 1 三载体 + 波 2 的 107 个新载体（§5.1 的 106 + 裁决 A-1 的 s_toggleOffPayloadAddBtn）。
        /// 行值由 D 批落盘后实读生成（赋值所在方法体经花括号配平推导），任何「赋值挪出创建方法」即红。
        /// </summary>
        private static readonly string[] StaticCarrierTable =
        {
            "SkillForgePanel|s_backdropBtn|public static void BuildPanel()",
            "SkillForgePanel|s_closeBtn|public static void BuildPanel()",
            "SkillForgePanel|s_addPayloadBtn|private static void BuildRightColumn()",
            "SkillForgePanel|s_shareExportBtn|private static void BuildRightColumn()",
            "SkillForgePanel|s_shareImportBtn|private static void BuildRightColumn()",
            "SkillForgePanel|s_clearYesBtn|private static void BuildClearConfirmOverlay()",
            "SkillForgePanel|s_clearNoBtn|private static void BuildClearConfirmOverlay()",
            "SkillForgePanel|s_dropdownBackdropBtn|private static void EnsureDropdownOverlay()",
            "SkillForgePanel|s_shareBackdropBtn|private static void BuildShareOverlay()",
            "SkillForgePanel|s_shareCloseBtn|private static void BuildShareOverlay()",
            "SkillForgePanel|s_shareWriteBtn|private static void BuildShareOverlay()",
            "SkillForgePanel|s_shareCopyBtn|private static void BuildShareOverlay()",
            "SkillForgePanel|s_sharePasteBtn|private static void BuildShareOverlay()",
            "SkillForgePanel|s_shareImportGoBtn|private static void BuildShareOverlay()",
            "SkillForgePanel|s_pickAnimBtn|private static void BuildControlRow(RectTransform content, string name, SkillForgeControl control)",
            "SkillForgePanel|s_pickSoundBtn|private static void BuildControlRow(RectTransform content, string name, SkillForgeControl control)",
            // 批 C P3c（撤专家 raw）：七个旧编辑器载体（s_addPayload/s_addDict 六枚 + s_payloadScaleKindBtn）
            // 随 BuildAddKeyValueRow / BuildPayloadScaleRow 整簇删除 ⇒ 三元组退役（57 → 50）。
            // 批 C P1（2026-12-11）：s_phaseAddBtn / BuildPhaseHooksEditor 已删（死代码及其失效载体）⇒ 三元组退役
            "SkillForgePanel|s_controlDrOnBtn|private static void BuildControlDrEditor(RectTransform content, SkillDefV3 def)",
            "SkillForgePanel|s_libraryRejectBtn|private static void BuildLeftColumn()",
            "AdminPanel|s_backdropBtn|private static void BuildPanel()",
            "AdminPanel|s_closeBtn|private static void BuildPanel()",
            "AdminPanel|s_confirmYesBtn|private static void BuildConfirmOverlay()",
            "AdminPanel|s_confirmNoBtn|private static void BuildConfirmOverlay()",
            "AdminPanel|s_switchSoulBtn|private static void BuildOpsTab()",
            "AdminPanel|s_addRingBtn|private static void BuildOpsTab()",
            "AdminPanel|s_learnBtn|private static void BuildOpsTab()",
            "AdminPanel|s_learnByNameBtn|private static void BuildOpsTab()",
            "AdminPanel|s_clearAllBtn|private static void BuildOpsTab()",
            "AdminPanel|s_grantXpBtn|private static void BuildOpsTab()",
            "AdminPanel|s_tabWorlds|private static void BuildPanel()",
            "AdminPanel|s_tabAudit|private static void BuildPanel()",
            "PresentationTuningPanel|s_backdropBtn|private static void BuildPanel()",
            "PresentationTuningPanel|s_exportBtn|private static void BuildPanel()",
            "PresentationTuningPanel|s_closeBtn|private static void BuildPanel()",
            "PresentationTuningPanel|s_animPreviewBtn|private static void BuildPanel()",
            "PresentationTuningPanel|s_soundPreviewBtn|private static void BuildPanel()",
            "PresentationTuningPanel|s_vfxPreviewBtn|private static void BuildPanel()",
            "PresentationTuningPanel|s_saveBtn|private static void BuildPanel()",
            "PresentationTuningPanel|s_deleteBtn|private static void BuildPanel()",
            "PhantomChoicePanel|s_backdropBtn|public static void BuildPanel()",
            "PresentationResourcePicker|s_backdropBtn|private static void BuildPanel()",
            "PresentationResourcePicker|s_closeBtn|private static void BuildPanel()",
            "PresentationResourcePicker|s_confirmBtn|private static void BuildPanel()",
            "PresentationResourcePicker|s_noneBtn|private static void BuildPanel()",
            "PresentationResourcePicker|s_cancelBtn|private static void BuildPanel()",
            "SkillLibraryAdminPanel|s_entryBtn|public static void BuildEntry(RectTransform skillsView)",
            "SkillLibraryAdminPanel|s_backdropBtn|private static void BuildPanel()",
            "SkillLibraryAdminPanel|s_closeBtn|private static void BuildPanel()",
            "PresentationExportPanel|s_backdropBtn|private static void BuildPanel()",
            "PresentationExportPanel|s_closeBtn|private static void BuildPanel()",
            "PresentationExportPanel|s_writeBtn|private static void BuildPanel()",
            "PresentationExportPanel|s_cancelBtn|private static void BuildPanel()",
            "SkillForgePanel|s_entryBtn|public static void BuildEntry(RectTransform skillsView)",
            "PresentationTuningPanel|s_entryBtn|public static void BuildEntry(RectTransform skillsView)",
            "PhantomChoicePanel|s_gearBtn|public static void BuildGear(Transform wuhunPlate, Vector2 cardSize)",
        };

        /// <summary>表驱动载体三断言（逐行过 `StaticCarrierHolds`；首个不符行回传，便于定位）。</summary>
        private static bool StaticCarrierTableHoldsAll(out string firstBad)
        {
            firstBad = null;
            for (int i = 0; i < StaticCarrierTable.Length; i++)
            {
                string[] parts = StaticCarrierTable[i].Split('|');
                Assert.Equal(3, parts.Length);
                if (!StaticCarrierHolds(Src("src", parts[0] + ".cs"), parts[1], CarrierAccessorSignature, parts[2]))
                {
                    firstBad = StaticCarrierTable[i];
                    return false;
                }
            }
            return true;
        }

        private static void AssertStaticCarrier(string file, string field, string accessorSignature, string creationSignature)
        {
            Assert.True(StaticCarrierHolds(Src("src", file + ".cs"), field, accessorSignature, creationSignature),
                file + "." + field + " 载体断言不符（声明恰 1 / 赋值恰 1 且在创建方法体内 / 访问器只 return）");
        }

        [Fact]
        public void SourceLock_LifecycleNoDictionaryIndexAdded()
        {
            // R5-1 判据 2：`Dictionary<` 新增行零命中（无豁免）⇒ 等价实现 = 逐文件计数等于基线计数。
            // N-5（B6b 裁决 §7）：计数在**去注释**文本上做——注释里写 `Dictionary<` 不得误红，
            // 也不得被「删代码补注释」配平（计数基线 16/16 与去注释口径实测一致，无需改基线）。
            // 基线 11 → 13（dd_clearsoul 片）：新增第 3 个身份切换装配点，与 dd_setsoul 同构需 1 行回滚快照
            // （Dictionary<int, float> prevCooldowns）+ 1 行清项重建（new Dictionary<int, float>()）——两行都是
            // 「新装配点镜像」而非影子索引；本锁意图（界面/生命周期层不得新增影子字典索引）不受影响。
            string[] baseline =
            {
            "DouluoHud|4",
            "HudQuickbarView|0",
            "CraftingTabHost|2",
            "CraftingTabAppearanceView|0",
            "CraftingTabBoneView|0",
            "CraftingTabEquipmentView|0",
            "CraftingTabFoodQuickbarView|0",
            "CraftingTabArrowQuickbarView|0",
            "CraftingTabStatsView|0",
            // 批 C P3c（撤专家 raw）：6 → 2（删除的添加行草稿槽 2 枚 + 旧字典编辑器内的 4 处，均为「渲染期临时
            // 容器」而非影子索引；本锁意图不变——生命周期/界面层仍不得**新增**字典索引）。
            "SkillForgePanel|2",
            "PresentationTuningPanel|0",
            "AdminPanel|0",
            "PhantomChoicePanel|0",
            "AnimBrowser|0",
            "SoundBrowser|0",
            "ConsoleCommands|9",   // B8（world-store spec §9.5）dd_schemacheck 重写为世界档案权威态：删掉 4 个内存自检字典
            //（legacyDict/v1Dict/futureDict/futureSnap）⇒ 13→9（收紧非放宽：本锁意图=界面/生命周期层不新增影子字典索引）
            };
            for (int i = 0; i < baseline.Length; i++)
            {
                string[] parts = baseline[i].Split('|');
                Assert.Equal(int.Parse(parts[1]), CountOf(StripComments(Src("src", parts[0] + ".cs")), "Dictionary<"));
            }

            // 影子字典变异（M15 同族判据 2）：在 CraftingTabBoneView 加一行影子索引 ⇒ 判据 2 必红。
            string bone = Src("src", "CraftingTabBoneView.cs");
            string mutated = "        private static readonly Dictionary<string, Button> s_index = new Dictionary<string, Button>();\n" + bone;
            AssertBalanced(mutated);
            Assert.True(CountOf(StripComments(mutated), "Dictionary<") > CountOf(StripComments(bone), "Dictionary<"));
        }

        [Fact]
        public void SourceLock_ShieldBarProbeIsReadOnly()
        {
            // 规格 §7.3 生命周期组末项：ShieldBarOverlay 探针只读不写。
            string file = Src("src", "ShieldBarOverlay.cs");
            string[] members =
            {
                "ProbePresent", "ProbeBuilt", "ProbeShown", "ProbeWidth", "ProbeText", "ProbeRoot", "ProbeCanvas",
            };
            for (int i = 0; i < members.Length; i++)
            {
                Assert.Equal(1, CountOf(file, members[i]));
            }
            Assert.Equal(members.Length, CountOf(file, "Probe"));
            Assert.Equal(0, CountOf(file, " set "));
            Assert.Equal(0, CountOf(file, "ProbeElement"));   // 面板级只有，无元素级访问器
        }

        // ============================================================================================
        // 八、禁反射 / 禁扫树（3 例，M25）
        // ============================================================================================

        [Fact]
        public void SourceLock_SourceNeverReadsPersistentEventCount()
        {
            // 规格 §2.1 禁反射②：代码注册的监听不在持久绑定里，GetPersistentEventCount 恒 0 ⇒ 禁用作证据。
            Assert.Equal(0, CountOf(AllSrcText(), "GetPersistentEventCount"));
        }

        [Fact]
        public void SourceLock_SourceNeverTouchesUnityEventInternals()
        {
            // 规格 §2.1 禁反射：不进 Unity 内部结构（InvokableCallList.m_Calls）。
            Assert.Equal(0, CountOf(AllSrcText(), "m_Calls"));
        }

        [Fact]
        public void SourceLock_SourceNeverScansTreeForButtons()
        {
            // 规格 §2.1 禁扫全树①：GetComponentsInChildren<Button>（复数 + Button）全仓零命中。
            Assert.Equal(0, CountOf(AllSrcText(), "GetComponentsInChildren<Button>"));

            // 变异 M25：在 DdUiProbe 体内加 GetComponentsInChildren<Button>() ⇒ 禁扫树锁必红。
            string probe = MethodBody(Host(), "private static void DdUiProbe(Terminal.ConsoleEventArgs args)");
            string m25 = MutateOnce(probe, "string rawSub = count > 1 ? argv[1] : null;",
                "gameObject.GetComponentsInChildren<Button>();\n                string rawSub = count > 1 ? argv[1] : null;");
            AssertBalanced(m25);
            Assert.True(CountOf(m25, "GetComponentsInChildren<Button>") > 0, "M25 存活：扫树调用没被禁扫树锁抓住");
        }

        // ============================================================================================
        // 九、D-5（3 例）：Arrow 特性在 Prefix 前一行 / Food 同 / Bone 零 HarmonyPriority（M22a/M22b）
        // ============================================================================================

        [Fact]
        public void SourceLock_HarmonyPriority_ArrowDeclaresExplicitNormal()
        {
            // 规格 §5.4：按行切片断言（禁全文件计数）。
            string text = Src("src", "ArrowQuickbarPatches.cs");
            Assert.True(PrefixPrecededByPriority(text, "PatchArrowQuickbarPutIn"));

            // 变异 M22b：删掉特性行 ⇒ 锁必红。
            string m = MutateOnce(text, "        [HarmonyPriority(Priority.Normal)]\n", string.Empty);
            AssertBalanced(m);
            Assert.False(PrefixPrecededByPriority(m, "PatchArrowQuickbarPutIn"), "M22b 存活：删 Arrow 特性行后没被抓");
        }

        [Fact]
        public void SourceLock_HarmonyPriority_FoodDeclaresExplicitNormal()
        {
            // 该文件另有一处 Normal（PatchFoodQuickbarDeath）⇒ 只锁 PutIn 的 Prefix 前一行，禁全文件计数。
            string text = Src("src", "FoodQuickbarPatches.cs");
            Assert.True(PrefixPrecededByPriority(text, "PatchFoodQuickbarPutIn"));
            Assert.Equal(2, CountOf(text, "[HarmonyPriority(Priority.Normal)]"));
        }

        [Fact]
        public void SourceLock_HarmonyPriority_BoneDeclaresNone()
        {
            // 规格 §5.4：Bone 侧锁「没有特性」（缺省 = Normal；加任何优先级 = 行为面变动，必须红）。
            string text = Src("src", "BoneUIPatches.cs");
            Assert.Equal(0, CountOf(text, "HarmonyPriority"));

            // 变异 M22a：给 PatchBoneQuickFuse.Prefix 加 [HarmonyPriority(Priority.High)] ⇒ 锁必红。
            string m = MutateOnce(text, "        static bool Prefix(",
                "        [HarmonyPriority(Priority.High)]\n        static bool Prefix(");
            AssertBalanced(m);
            Assert.True(CountOf(m, "HarmonyPriority") > 0, "M22a 存活：Bone 加优先级后没被抓");
        }

        /// <summary>该类内的 `static bool Prefix` 前一行必须恰为 <c>[HarmonyPriority(Priority.Normal)]</c>。</summary>
        private static bool PrefixPrecededByPriority(string fileText, string className)
        {
            string block = SourceLockKit.ExtractBracedBlockAfter(fileText, "class " + className, className + " 类体");
            int prefix = block.IndexOf("static bool Prefix(", StringComparison.Ordinal);
            if (prefix <= 0) return false;
            int prev = block.LastIndexOf('\n', prefix - 1);
            if (prev <= 0) return false;
            int prevStart = block.LastIndexOf('\n', prev - 1);
            if (prevStart < 0) prevStart = 0;
            string prevLine = block.Substring(prevStart, prev - prevStart).Trim();
            return string.Equals(prevLine, "[HarmonyPriority(Priority.Normal)]", StringComparison.Ordinal);
        }
    }
}
