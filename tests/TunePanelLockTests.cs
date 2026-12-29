using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 单 C3（精调面板 UI）**宿主面源码锁**（两段投入版：伤害段 / CD 段各自一组步进键）。
    ///
    /// <para>为什么必须锁：TunePanel.cs 是 UI 层，tests 不引用宿主工程（只引用 Core）⇒ 「UI 不自算规则」
    /// 「写档只经两段写口」「模态入栈」这三条只能用文本断言钉住。锚点一律用方法签名/字面量调用点（不用行号）。</para>
    ///
    /// <para>锁面与工单验收一一对应：① 数值不自算（只调 TuneInvestmentRules/TuneInvestmentRuntime）
    /// ①c 按钮顺序 = −10 −1 数值 +1 +10（两段各一组） ② 写档只经 TrySetDamage/TrySetCooldown/TryReset
    /// ③ UiModalIds.TunePanel 存在且被 UiModalStack.Open 使用 ④ 条件闸灰显 + 门禁主句逐字
    /// ⑤ 热键/宿主接线 ⑥ 控制台入口 ⑦ 探针目录与宿主分派 ⑧ 变异自证（锁自称 ≠ 锁有效）
    /// ⑨ 显示锚点（消耗 / 允许投入上限 / 当前魂力上限 / 环位档名）。</para>
    /// </summary>
    public sealed class TunePanelLockTests
    {
        private const string PanelFile = "TunePanel.cs";

        /// <summary>用户指定门禁主句（逐字，含半角括号与无空格写法）。</summary>
        private const string GateSentence = "需要处于休息状态(脱战+休息中+契合度100%)";

        // ============================================================================================
        // 一、UI 层不自算规则
        // ============================================================================================

        /// <summary>
        /// 锁①：面板源码（已剥注释）**不得**出现规则兑换常量与上限公式形状 ——
        /// 0.005 / 0.01 是 TuneInvestmentRules 的兑换系数，Math.Min/Floor 是上限形状；
        /// 出现任何一个都意味着 UI 里长了第二份公式。
        /// </summary>
        [Fact]
        public void SourceLock01_PanelHasNoRuleArithmetic()
        {
            string code = StripComments(ReadSource("src", PanelFile));
            Assert.Empty(RuleArithmeticHits(code));
        }

        /// <summary>锁①-b：两段的读数 + 上限 + 消耗 + 环位名必须转调运行时/Core（正向锚点，防「删了调用点只看负向」的假绿）。</summary>
        [Fact]
        public void SourceLock01b_PanelCallsRuntimeForEveryNumber()
        {
            string code = StripComments(ReadSource("src", PanelFile));

            // 两段读口 + 两段上限
            Assert.Contains("TuneInvestmentRuntime.EntryOf(", code, StringComparison.Ordinal);
            Assert.Contains("TuneInvestmentRuntime.DamageInvestmentOf(", code, StringComparison.Ordinal);
            Assert.Contains("TuneInvestmentRuntime.CooldownInvestmentOf(", code, StringComparison.Ordinal);
            Assert.Contains("TuneInvestmentRuntime.MaxDamageInvestable(", code, StringComparison.Ordinal);
            Assert.Contains("TuneInvestmentRuntime.MaxCooldownInvestable(", code, StringComparison.Ordinal);
            Assert.Contains("TuneInvestmentRuntime.TotalInvestmentOf(", code, StringComparison.Ordinal);
            // 两段倍率 + CD 秒数 + 单发消耗
            Assert.Contains("TuneInvestmentRuntime.DamageMultiplier(", code, StringComparison.Ordinal);
            Assert.Contains("TuneInvestmentRuntime.CooldownMultiplier(", code, StringComparison.Ordinal);
            Assert.Contains("TuneInvestmentRuntime.CooldownSecondsOf(", code, StringComparison.Ordinal);
            Assert.Contains("TuneInvestmentRuntime.CostOf(", code, StringComparison.Ordinal);
            Assert.Contains("TuneInvestmentRuntime.RingYearOf(", code, StringComparison.Ordinal);
            // 环位档名走 Core 单源（词表 = MonsterScalingRules.RingTierNames，UI 禁自带 if 链）
            Assert.Contains("TuneInvestmentRules.RingLabel(", code, StringComparison.Ordinal);
            Assert.DoesNotContain("十年魂环", code);
            Assert.DoesNotContain("十万年魂环", code);
            // 规则提示行的百分比与 CD 上限也由 Core 常量拼出（禁在文案里另抄 0.5% / 1% / 50）
            Assert.Contains("TuneInvestmentRules.DamagePerSpirit", code, StringComparison.Ordinal);
            Assert.Contains("TuneInvestmentRules.CooldownPerSpirit", code, StringComparison.Ordinal);
            Assert.Contains("TuneInvestmentRules.MaxCooldownInvestment", code, StringComparison.Ordinal);
            Assert.Contains("TuneInvestmentRules.FullMastery", code, StringComparison.Ordinal);
        }

        /// <summary>
        /// 锁①-c：每技两段、每段四枚键，**顺序固定**为 −10 → −1 → 数值 → +1 → +10
        /// （工单硬要求；顺序错了玩家按 +10 会点到 −10）。
        /// </summary>
        [Fact]
        public void SourceLock01c_StepButtonsOrderAndCount()
        {
            string code = StripComments(ReadSource("src", PanelFile));
            string buildRow = SourceLockKit.ExtractMethodBody(code, "private Row BuildRow(LearnedSkill skill)");

            // 一技恰 8 枚步进键（伤害段 4 + CD 段 4）
            Assert.Equal(8, CountOf(buildRow, "MakeStepButton("));

            AssertOrdered(buildRow, "效果段步进键顺序",
                "TuneInvestmentRules.EffectSegmentLabel(TuneSkillKind.Damage)",
                "\"DmgStepMinus10\"",
                "\"DmgStepMinus1\"",
                "MakeStepValue(rt, \"DmgValue\"",
                "\"DmgStepPlus1\"",
                "\"DmgStepPlus10\"");

            AssertOrdered(buildRow, "CD 段步进键顺序",
                "BuildStepLineLabel(rt, topLeft, CooldownLineY, \"CD\")",
                "\"CdStepMinus10\"",
                "\"CdStepMinus1\"",
                "MakeStepValue(rt, \"CdValue\"",
                "\"CdStepPlus1\"",
                "\"CdStepPlus10\"");

            // 两段各自绑到对应的写口（串台会让 CD 键改伤害段）
            Assert.Contains("OnStepDamage(row,", buildRow, StringComparison.Ordinal);
            Assert.Contains("OnStepCooldown(row,", buildRow, StringComparison.Ordinal);
        }

        // ============================================================================================
        // 二、写档只经两段写口
        // ============================================================================================

        /// <summary>
        /// 锁②：面板**不得**直接碰 TuneTable，也不得自己 Save —— 写入唯一口是
        /// TuneInvestmentRuntime.TrySetDamage / TrySetCooldown / TryReset（内含已学/可精调/三门槛/钳制/落盘全链）。
        /// </summary>
        [Fact]
        public void SourceLock02_WritesGoThroughSegmentPortsOnly()
        {
            string code = StripComments(ReadSource("src", PanelFile));
            Assert.DoesNotContain("TuneTable", code);
            Assert.DoesNotContain(".Save(", code);
            Assert.DoesNotContain("TuneInvestmentRules.ParseTable(", code);
            Assert.DoesNotContain("TuneInvestmentRules.FormatTable(", code);
            // 旧单值写口必须彻底消失（拆两段后还在写它 = 又回到「一段管两件事」）
            Assert.DoesNotContain("TuneInvestmentRuntime.TrySet(", code);
            // 三处写点：伤害段步进 / CD 段步进 / 全部归零
            Assert.Equal(1, CountOf(code, "TuneInvestmentRuntime.TrySetDamage("));
            Assert.Equal(1, CountOf(code, "TuneInvestmentRuntime.TrySetCooldown("));
            Assert.Equal(1, CountOf(code, "TuneInvestmentRuntime.TryReset("));
        }

        // ============================================================================================
        // 三、模态入栈与 Esc 仲裁
        // ============================================================================================

        /// <summary>锁③：常量真源里有 TunePanel，面板引用它入栈/出栈，且不自建 Esc 轮询（Esc 归栈仲裁）。</summary>
        [Fact]
        public void SourceLock03_ModalIdConstExistsAndStackIsUsed()
        {
            string ids = ReadSource("src", "UiModalIds.cs");
            Assert.Contains("public const string TunePanel = \"TunePanel\";", ids, StringComparison.Ordinal);

            string code = StripComments(ReadSource("src", PanelFile));
            Assert.Contains("public const string ModalId = UiModalIds.TunePanel;", code, StringComparison.Ordinal);
            Assert.Contains("UiModalStack.Open(ModalId, Hide)", code, StringComparison.Ordinal);
            Assert.Contains("UiModalStack.Close(ModalId)", code, StringComparison.Ordinal);

            // Esc 必须由 UiModalStack 中央仲裁（AwakenPanel 契约）：面板内禁自建 Esc 轮询 / 禁关栈顶
            Assert.DoesNotContain("KeyCode.Escape", code);
            Assert.DoesNotContain("CloseTop(", code);
            Assert.DoesNotContain("TryCloseTopOnEscape", code);
        }

        /// <summary>锁③-b：打开面板不受条件闸影响（条件不满足也要能看见原因），闸门只落在按钮上。</summary>
        [Fact]
        public void SourceLock03b_ShowIsNotGatedByCanModify()
        {
            string code = ReadSource("src", PanelFile);
            string show = SourceLockKit.ExtractMethodBody(code, "public void Show()");
            Assert.Contains("UiModalStack.Open(ModalId, Hide)", show, StringComparison.Ordinal);
            // 打开路径里既不能问条件，也不能因为条件不满足就 return（否则玩家看不到原因）
            Assert.DoesNotContain("CanModify(", show);
            // 唯一允许的 return = 首行「未建好/无画布」守卫 ⇒ 计数锁死为 1；
            // 变成 2 就说明新增了一条「条件不满足就别开」的闸门早退（违背工单：要能看到原因）。
            Assert.Equal(1, CountOf(show, "return;"));
        }

        // ============================================================================================
        // 四、条件闸灰显 + 门禁文案
        // ============================================================================================

        /// <summary>
        /// 锁④：条件闸取 CanModify 的中文原因，并把它铺在门禁行上；8 枚步进键 + 归零键全部按闸门结果置 interactable
        /// （只用置灰表达只读，不拦打开）。
        /// </summary>
        [Fact]
        public void SourceLock04_GateGreysEveryButton()
        {
            string code = StripComments(ReadSource("src", PanelFile));
            Assert.Contains("TuneInvestmentRuntime.CanModify(soul, player, out reason)", code, StringComparison.Ordinal);
            // 8 枚步进键各自置 interactable（伤害段 −10/−1/+1/+10，CD 段 −10/−1/+1/+10）
            Assert.Contains("row.BtnDamageMinus10.interactable =", code, StringComparison.Ordinal);
            Assert.Contains("row.BtnDamageMinus1.interactable =", code, StringComparison.Ordinal);
            Assert.Contains("row.BtnDamagePlus1.interactable =", code, StringComparison.Ordinal);
            Assert.Contains("row.BtnDamagePlus10.interactable =", code, StringComparison.Ordinal);
            Assert.Contains("row.BtnCooldownMinus10.interactable =", code, StringComparison.Ordinal);
            Assert.Contains("row.BtnCooldownMinus1.interactable =", code, StringComparison.Ordinal);
            Assert.Contains("row.BtnCooldownPlus1.interactable =", code, StringComparison.Ordinal);
            Assert.Contains("row.BtnCooldownPlus10.interactable =", code, StringComparison.Ordinal);
            // 归零键同样受闸门（唯一置灰点在 SetResetAllEnabled）
            Assert.Contains("btnResetAll.interactable =", code, StringComparison.Ordinal);
            Assert.Equal(9, CountOf(code, ".interactable ="));
        }

        /// <summary>
        /// 锁④-b：门禁主句必须是用户指定那句（逐字），具体缺哪项只做后缀拼接。
        /// 反向锁：门禁行不得退化成「只显示 reason」（旧实现形态）。
        /// </summary>
        [Fact]
        public void SourceLock04b_GateMainTextIsTheUserSentence()
        {
            string code = StripComments(ReadSource("src", PanelFile));
            Assert.Contains("public const string GateMainText = \"" + GateSentence + "\";", code, StringComparison.Ordinal);
            // 门禁行 = 主句 + （有原因时）" · 原因"
            Assert.Contains("+ GateMainText", code, StringComparison.Ordinal);
            Assert.Contains("\" · \" + reason", code, StringComparison.Ordinal);
            // 旧形态（只有 reason）必须消失
            Assert.DoesNotContain("\"<color=#FF7A6B>\" + reason", code);
        }

        // ============================================================================================
        // 五、显示锚点（工单指定的四行信息）
        // ============================================================================================

        /// <summary>
        /// 锁⑤-a：每技四行的文案锚点 —— 名称槽位、伤害倍数、CD 秒数(倍数)、消耗、上限行、环位档名。
        /// 任何一个消失都说明界面信息被删（用户指定口径）。
        /// </summary>
        [Fact]
        public void SourceLock05a_RowTextAnchors()
        {
            string code = StripComments(ReadSource("src", PanelFile));
            Assert.Contains("\"（槽 \"", code, StringComparison.Ordinal);
            Assert.Contains("\"倍\"", code, StringComparison.Ordinal);
            Assert.Contains("\"秒\"", code, StringComparison.Ordinal);
            Assert.Contains("\"消耗 \"", code, StringComparison.Ordinal);
            // 上限行固定格式：允许投入上限 X/当前魂力上限 Y
            Assert.Contains("\" · 允许投入上限 \"", code, StringComparison.Ordinal);
            Assert.Contains("\"/当前魂力上限 \"", code, StringComparison.Ordinal);
            // 环位档名：Core 单源 RingLabel（含「魂环」二字的拼接也在 Core 侧）
            Assert.Contains("TuneInvestmentRules.RingLabel(year)", code, StringComparison.Ordinal);
            // 底部规则行两段说明
            Assert.Contains("上限=追平", code, StringComparison.Ordinal);
            Assert.Contains(" 点=减半", code, StringComparison.Ordinal);
            Assert.Contains("两段之和", code, StringComparison.Ordinal);
        }

        // ============================================================================================
        // 六、热键 / 宿主接线 / 本地化映射
        // ============================================================================================

        /// <summary>
        /// 锁⑥：[魂技] 精调面板键（默认 T）已绑定、映射表已登记、Update 里检测、宿主已挂、退世界关窗；
        /// 且热键检测必须在宿主创建之后（否则首帧 Instance 为 null，第一次按键吃掉不出窗）。
        /// </summary>
        [Fact]
        public void SourceLock06_HotkeyHostAndExitWorldAreWired()
        {
            string plugin = ReadSource("src", "DouluoDalu.cs");
            Assert.Contains("public static ConfigEntry<KeyboardShortcut> CfgTunePanelKey;", plugin, StringComparison.Ordinal);
            Assert.Contains("CfgTunePanelKey = BindLocal(\"魂技\", \"精调面板键\", new KeyboardShortcut(KeyCode.T)",
                plugin, StringComparison.Ordinal);
            Assert.Equal(1, CountOf(plugin, "ShortcutInput.IsDown(CfgTunePanelKey, typing)"));
            Assert.Equal(1, CountOf(plugin, "AddComponent<TunePanel>()"));
            Assert.Equal(1, CountOf(plugin, "TunePanel.Instance.Hide();"));

            int hostAt = plugin.IndexOf("AddComponent<TunePanel>()", StringComparison.Ordinal);
            int hotkeyAt = plugin.IndexOf("ShortcutInput.IsDown(CfgTunePanelKey", StringComparison.Ordinal);
            Assert.True(hostAt >= 0 && hotkeyAt > hostAt, "热键检测必须晚于 TunePanel 宿主创建（否则首帧吃键不出窗）");

            // cfg 本地化映射表登记（宿主每个 BindRule/BindLocal 新键必须在映射表里，否则 Map 表与 cfg 双源漂移）
            string mapping = ReadSource("src", "Core", "ConfigLocalizationRules.cs");
            Assert.Contains("new ConfigLocalizationMapping(\"Skills\", \"TunePanelKey\", \"魂技\", \"精调面板键\")",
                mapping, StringComparison.Ordinal);
        }

        // ============================================================================================
        // 七、控制台入口 / 探针目录
        // ============================================================================================

        /// <summary>锁⑦：dd_tuneui 注册恰 1 处（管理员档，与 dd_animui 同族），实现只做开/关。</summary>
        [Fact]
        public void SourceLock07_ConsoleEntryTogglesPanel()
        {
            string console = ReadSource("src", "ConsoleCommands.cs");
            Assert.Equal(1, CountOf(console, "RegisterAdminCheat(\"dd_tuneui\""));
            string body = SourceLockKit.ExtractMethodBody(console, "private static void DdTuneUi(");
            Assert.Contains("TunePanel.Instance.Toggle()", body, StringComparison.Ordinal);
            // 命令只管开关，不许在此直写精调表（写入唯一口仍是三处写口）
            Assert.DoesNotContain("TuneTable", body);
        }

        /// <summary>
        /// 锁⑧：探针目录登记了 tune 面板（UiModalIds 常量 ↔ 目录双向覆盖锁要求在目录里能找到 TunePanel），
        /// 宿主分派有 case "tune" 且取的是 TunePanel 的只读探针。
        /// </summary>
        [Fact]
        public void SourceLock08_ProbeCatalogAndHostDispatchKnowTune()
        {
            string catalog = ReadSource("src", "Core", "UiProbeCatalog.cs");
            Assert.Contains("new UiProbePanelSpec(\"tune\",", catalog, StringComparison.Ordinal);
            Assert.Contains("\"TunePanel\",              \"TunePanel\"", catalog, StringComparison.Ordinal);

            string console = ReadSource("src", "ConsoleCommands.cs");
            string facts = SourceLockKit.ExtractMethodBody(console, "private static UiProbePanelFacts CollectPanelFacts(");
            int at = facts.IndexOf("case \"tune\":", StringComparison.Ordinal);
            Assert.True(at >= 0, "CollectPanelFacts 缺 case \"tune\" 分支");
            int next = facts.IndexOf("case \"", at + 10, StringComparison.Ordinal);
            string block = next > at ? facts.Substring(at, next - at) : facts.Substring(at);
            Assert.Contains("TunePanel.Instance", block, StringComparison.Ordinal);
            Assert.Contains("ProbeRoot", block, StringComparison.Ordinal);
            Assert.Contains("ProbeShown", block, StringComparison.Ordinal);
        }

        // ============================================================================================
        // 八、变异自证（锁自称 ≠ 锁有效）
        // ============================================================================================

        /// <summary>
        /// 锁⑨：往面板源码副本里逐个注入违约形态，检测器必须发声（M1 兑换常量 / M1b 上限公式 /
        /// M1c UI 自算 CD / M2 直写 TuneTable / M3 自建 Esc 轮询 / M4 绕过两段写口）。
        /// 六条都抓不住 ⇒ 上面的锁其实是空转。
        /// </summary>
        [Fact]
        public void SourceLock09_MutationsAreCaught()
        {
            string code = StripComments(ReadSource("src", PanelFile));

            // M1：把「伤害倍率」写成 UI 自算
            string m1 = code + "\n// inject\nfloat dmg = 1f + 0.005f * damage;";
            Assert.NotEmpty(RuleArithmeticHits(m1));

            // M1-b：上限公式形状（Math.Min）
            string m1b = code + "\n// inject\nint cap = (int)Math.Min(spiritMax, catchUp);";
            Assert.NotEmpty(RuleArithmeticHits(m1b));

            // M1-c：UI 自己算 CD 秒数（把「秒数也走运行时」这条锁打穿）
            string m1c = code + "\n// inject\nfloat seconds = baseCd * (1f - 0.01f * cd);";
            Assert.NotEmpty(RuleArithmeticHits(m1c));

            // M2：绕过写口直写存档串
            string m2 = code + "\n// inject\nsoul.TuneTable = \"W01_A01a:10:0\";";
            Assert.Contains("TuneTable", m2, StringComparison.Ordinal);

            // M3：自建 Esc 轮询
            string m3 = code + "\n// inject\nif (Input.GetKeyDown(KeyCode.Escape)) Hide();";
            Assert.Contains("KeyCode.Escape", m3, StringComparison.Ordinal);

            // M4：回退到旧单值写口（L2 锁「DoesNotContain TrySet(」必须抓得住）
            string m4 = code + "\n// inject\nbool ok = TuneInvestmentRuntime.TrySet(soul, player, id, 10, out message);";
            Assert.Contains("TuneInvestmentRuntime.TrySet(", m4, StringComparison.Ordinal);

            // 反向：原始文本六条都干净（否则上面的注入断言不证明任何事）
            Assert.Empty(RuleArithmeticHits(code));
            Assert.DoesNotContain("TuneTable", code);
            Assert.DoesNotContain("KeyCode.Escape", code);
            Assert.DoesNotContain("TuneInvestmentRuntime.TrySet(", code);
        }

        // ============================================================================================
        // 工具
        // ============================================================================================

        /// <summary>UI 层出现这些字样即为「第二份公式」（0.005/0.01 = 兑换系数，Math.Min/Floor = 上限形状）。</summary>
        private static readonly string[] RuleArithmeticMarkers =
        {
            "0.005", "0.01", "Math.Min(", "Math.Floor(",
        };

        /// <summary>返回命中列表（合法调用点已在标记表里剔除，命中即违约）。</summary>
        private static List<string> RuleArithmeticHits(string code)
        {
            var hits = new List<string>();
            if (string.IsNullOrEmpty(code)) return hits;
            for (int i = 0; i < RuleArithmeticMarkers.Length; i++)
            {
                string marker = RuleArithmeticMarkers[i];
                if (code.IndexOf(marker, StringComparison.Ordinal) >= 0) hits.Add(marker);
            }
            return hits;
        }

        /// <summary>断言若干锚点在同一段文本里**按给出的先后顺序**出现（每个锚点都必须存在）。</summary>
        private static void AssertOrdered(string text, string label, params string[] anchors)
        {
            int previous = -1;
            for (int i = 0; i < anchors.Length; i++)
            {
                int at = text.IndexOf(anchors[i], StringComparison.Ordinal);
                Assert.True(at >= 0, label + "：缺锚点 " + anchors[i]);
                Assert.True(at > previous, label + "：锚点顺序错（" + anchors[i] + " 应晚于前一项）");
                previous = at;
            }
        }

        private static string StripComments(string text)
        {
            return SourceLockKit.StripComments(text.Replace("\r\n", "\n"));
        }

        private static int CountOf(string text, string needle)
        {
            int n = 0;
            int at = 0;
            while ((at = text.IndexOf(needle, at, StringComparison.Ordinal)) >= 0)
            {
                n++;
                at += needle.Length;
            }
            return n;
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            for (int i = 0; i < parts.Length; i++) path = Path.Combine(path, parts[i]);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
