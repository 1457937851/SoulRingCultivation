using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// fix 批 2（UI 小改批）锁：D-04 下拉 toggle 单点 guard / D-11 extra hint 恰一行 /
    /// D-15 年份下界文案去「（下界）」/ M-1 真身注释过期 / D-18 被动模式只读反射。
    /// <para>口径：全部按「源码锁 + 行为锁」双轨；源码锁走 <see cref="SourceLockKit"/>（剥离注释后断言），
    /// 行为锁走真实库/纯函数，禁锁字面量实现细节。</para>
    /// </summary>
    [Collection("StaticRuntimeState")]
    public sealed class FixBatch2UiSmallLockTests
    {
        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static string Src(params string[] parts)
        {
            return File.ReadAllText(Path.Combine(RepoRoot(), Path.Combine(parts))).Replace("\r\n", "\n");
        }

        private static int CountOf(string text, string needle)
        {
            int n = 0, i = 0;
            while ((i = text.IndexOf(needle, i, StringComparison.Ordinal)) >= 0) { n++; i += needle.Length; }
            return n;
        }

        // ============================================================================================
        // D-04 · 下拉触发器再点不关闭 ⇒ 单点 guard（同触发器收起 / 异触发器换列表）
        // ============================================================================================

        [Fact]
        public void D04_DropdownTrigger_SinglePointGuard_IsWired()
        {
            string panel = SourceLockKit.StripComments(Src("src", "SkillForgePanel.cs"));

            // ① 字段：内部交互态引用，声明恰 1（R5-1 静态引用基线已在同 commit 登记该字段）。
            Assert.Equal(1, CountOf(panel, "private static RectTransform s_dropdownTrigger;"));

            // ② 关闭路径必须清引用（否则「关掉后再点同一触发器」会被误判成「仍开着」）。
            string close = SourceLockKit.ExtractMethodBody(panel, "private static void CloseDropdown()");
            Assert.Contains("s_dropdownTrigger = null;", close);

            // ③ guard 在 OpenEnumDropdown 体内，且判定用「已开 + 同触发器」两条件 ⇒ 收起并 return。
            string open = SourceLockKit.ExtractMethodBody(panel, "private static void OpenEnumDropdown(");
            Assert.Contains("s_dropdownOverlay != null && s_dropdownOverlay.gameObject.activeSelf && s_dropdownTrigger == trigger", open);
            Assert.Contains("CloseDropdown();", open);
            Assert.Contains("s_dropdownTrigger = trigger;", open);
            // guard 必须在「清空旧选项 / 建 overlay」之前（否则会先重建列表再收起 = 闪一下）。
            Assert.True(open.IndexOf("s_dropdownTrigger == trigger", StringComparison.Ordinal)
                        < open.IndexOf("EnsureDropdownOverlay();", StringComparison.Ordinal),
                "guard 必须在 EnsureDropdownOverlay 之前");

            // ④ 9 个调用点 + 1 个定义 = 裸计数 10（禁裸断言 9：那会把定义行算漏）。
            // F11 第二改：伤害拆散「类型下拉」+1 调用点（BuildCompositionRow）⇒ 10 个调用点 + 1 定义 = 11。
            Assert.Equal(11, CountOf(panel, "OpenEnumDropdown("));
            Assert.Equal(1, CountOf(panel, "private static void OpenEnumDropdown("));

            // ⑤ D-19 阶段1 诊断探针（探针单：零生产判定改动，计数器只喂 dd_dropdowndiag）：
            //    锁口径 = 计数器只允许出现在「声明 / 两处入口自增 / 唯一读取点（快照读 + 清零）」这三类行；
            //    判定行（guard / if / 三元）出现计数器即红——诊断数据不许回头污染产品判定。
            Assert.Equal(1, CountOf(panel, "private static int s_dropdownCloseCalls;"));
            Assert.Equal(1, CountOf(panel, "private static int s_dropdownOpenCalls;"));
            Assert.Equal(1, CountOf(panel, "private static int s_dropdownLastCloseFrame = -1;"));
            Assert.Equal(1, CountOf(panel, "private static int s_dropdownLastOpenFrame = -1;"));
            // 亚帧调用序三字段（同帧内 Close/Open 先后唯一判据；EventSeq 单调不复位）。
            Assert.Equal(1, CountOf(panel, "private static int s_dropdownEventSeq;"));
            Assert.Equal(1, CountOf(panel, "private static int s_dropdownCloseSeq = -1;"));
            Assert.Equal(1, CountOf(panel, "private static int s_dropdownOpenSeq = -1;"));
            Assert.Equal(1, CountOf(panel, "s_dropdownCloseSeq = ++s_dropdownEventSeq;"));
            Assert.Equal(1, CountOf(panel, "s_dropdownOpenSeq = ++s_dropdownEventSeq;"));
            Assert.Equal(1, CountOf(panel, "s_dropdownCloseCalls++;"));
            Assert.Equal(1, CountOf(panel, "s_dropdownOpenCalls++;"));
            // 自增必须落在两个入口方法体内（防「计数器被挪到别处」的惰性摆设）。
            Assert.Contains("s_dropdownCloseCalls++;", close);
            Assert.Contains("s_dropdownOpenCalls++;", open);
            // 读取点唯一：全文件各 4 次 = 声明 + 自增 + 快照读 + 读后清零。
            Assert.Equal(4, CountOf(panel, "s_dropdownCloseCalls"));
            Assert.Equal(4, CountOf(panel, "s_dropdownOpenCalls"));
            string diag = SourceLockKit.ExtractMethodBody(panel, "public static DropdownDiagSnapshot ReadAndResetDropdownDiag()");
            Assert.Equal(1, CountOf(diag, "diag.CloseCalls = s_dropdownCloseCalls;"));
            Assert.Equal(1, CountOf(diag, "diag.OpenCalls = s_dropdownOpenCalls;"));
            Assert.Equal(1, CountOf(diag, "s_dropdownCloseCalls = 0;"));
            Assert.Equal(1, CountOf(diag, "s_dropdownOpenCalls = 0;"));
            Assert.Equal(1, CountOf(diag, "s_dropdownCloseSeq = -1;"));
            Assert.Equal(1, CountOf(diag, "s_dropdownOpenSeq = -1;"));
            Assert.Equal(0, CountOf(diag, "s_dropdownEventSeq = 0;"));   // 事件序号单调，禁随读取复位
            // 快照 API 自身也不得被生产面调用：全文件仅定义 1 次（唯一消费方 = ConsoleCommands 的 dd_dropdowndiag）。
            Assert.Equal(1, CountOf(panel, "ReadAndResetDropdownDiag("));
            Assert.Equal(1, CountOf(panel, "public struct DropdownDiagSnapshot"));
            // 判定面零消费：guard 区段（同一性判据 → EnsureDropdownOverlay 之前）不含任何计数器 / 帧号。
            int guardAt = open.IndexOf("s_dropdownTrigger == trigger", StringComparison.Ordinal);
            int ensureAt = open.IndexOf("EnsureDropdownOverlay();", StringComparison.Ordinal);
            Assert.True(guardAt >= 0 && ensureAt > guardAt, "guard 区段定位失败（D-19 锁基准）");
            string guardRegion = open.Substring(guardAt, ensureAt - guardAt);
            Assert.DoesNotContain("Calls", guardRegion);
            Assert.DoesNotContain("Frame", guardRegion);
            Assert.DoesNotContain("if (s_dropdownCloseCalls", close);
            Assert.DoesNotContain("if (s_dropdownOpenCalls", close);
            // 全文件计数器行禁进条件（if / 三元）——唯一允许的「=」是声明、快照读、清零。
            foreach (string line in panel.Split((char)10))
            {
                if (line.IndexOf("s_dropdownCloseCalls", StringComparison.Ordinal) < 0
                    && line.IndexOf("s_dropdownOpenCalls", StringComparison.Ordinal) < 0) continue;
                Assert.DoesNotContain("if (", line);
                Assert.DoesNotContain("? ", line);
            }
            // 新探针锚三面齐（目录登记 / 访问器 / 收起即合法缺失）——改一面必红。
            string catalog = SourceLockKit.StripComments(Src("src", "Core", "UiProbeCatalog.cs"));
            Assert.Contains("AddFixed(list, \"forge.dropdown.trigger\"", catalog);
            Assert.Contains("\"dropdown.trigger\");", catalog);
            Assert.Contains("case \"forge.dropdown.trigger\": return s_dropdownTrigger != null ? s_dropdownTrigger.GetComponent<Button>() : null;", panel);
            Assert.Contains("case \"dropdown.trigger\": return s_dropdownOverlay == null || !s_dropdownOverlay.gameObject.activeSelf;", panel);
            // 只读命令：注册恰 1（AdminCheat 门禁档），宿主侧唯一读取点恰 1，且解析侧不得直碰计数器字段。
            string console = SourceLockKit.StripComments(Src("src", "ConsoleCommands.cs"));
            Assert.Equal(1, CountOf(console, "RegisterAdminCheat(\"dd_dropdowndiag\""));
            Assert.Equal(1, CountOf(console, "SkillForgePanel.ReadAndResetDropdownDiag("));
            Assert.Equal(0, CountOf(console, "s_dropdownCloseCalls"));
            Assert.Equal(0, CountOf(console, "s_dropdownOpenCalls"));
        }

        // ============================================================================================
        // D-11 · 同卡两行 extra hint 冗余 ⇒ 删 subExtra（delivery.* 共用一个字典，两份恒同文）
        // ============================================================================================

        [Fact]
        public void D11_DeliveryExtraHint_RendersExactlyOneLine()
        {
            string panel = SourceLockKit.StripComments(Src("src", "SkillForgePanel.cs"));
            Assert.DoesNotContain("MetaSubExtraHint", panel);
            string extras = SourceLockKit.ExtractMethodBody(panel,
                "private static void BuildMetaDeliveryExtras(RectTransform content, SkillDefV3 def, ForgeVisibleContext ctx)");
            Assert.DoesNotContain("ExtraKeysSummary", extras);
            // common 版仍在（一卡恰一行；删的是子层那份）。
            Assert.Contains("MetaExtraHint", panel);
        }

        // ============================================================================================
        // D-15 · 设计年份下界提示尾「（下界）」删除（连括号；上界不动）
        // ============================================================================================

        [Fact]
        public void D15_LowerBoundNote_HasNoBracketTail_UpperBoundKept()
        {
            string src = SourceLockKit.StripComments(Src("src", "Core", "SkillForgeDesignYearRules.cs"));
            Assert.DoesNotContain("（下界）", src);                 // 注释与字面都不再出现
            Assert.Contains("（上界：换到年限更低的世界才有）", src); // 上界解释逐字保留

            int cap = SkillForgeIntegralRules.SlotCap(3);
            string lower = SkillForgeDesignYearRules.OverQuotaReasonNote(3, cap + 20);
            Assert.DoesNotContain("（下界）", lower);
            Assert.Contains("超额额外 +", lower);
            string upper = SkillForgeDesignYearRules.OverQuotaReasonNote(3, Math.Max(1, cap - 1));
            Assert.Contains("无超额额外（上界", upper);
        }

        // ============================================================================================
        // M-1 · TrueBodyInputRules 注释过期（双横扫借用行 = S08_A08a，与常量一致）
        // ============================================================================================

        [Fact]
        public void M1_TrueBodyComment_MatchesSweepConstants()
        {
            string src = Src("src", "Core", "TrueBodyInputRules.cs");
            Assert.Contains("双横扫 / 乱舞 `S08_A01` → **`S08_A08a`**", src);
            Assert.DoesNotContain("双横扫 / 乱舞 `S08_A01` → **`S08_A02a`", src);
            // 常量真值仍双 A08a（注释与常量同源，防只改注释不改常量）。
            string fk = Src("src", "Core", "FrozenKingSkillRules.cs");
            Assert.Contains("public const string SweepBorrowSkillId = \"S08_A08a\";", fk);
            Assert.Contains("public const string FlurryBorrowSkillId = \"S08_A08a\";", fk);
        }

        // ============================================================================================
        // D-18 · 被动模式改只读反射（尘拍板 = 甲）：不可编辑 + 派生单源 + 全库派生一致
        // ============================================================================================

        [Fact]
        public void D18_PassiveModeRow_IsReadonly_AndKeepsControlRowFamily()
        {
            string panel = SourceLockKit.StripComments(Src("src", "SkillForgePanel.cs"));

            // 不可编辑：容器行不再用可编辑控件工厂建 mode 行，改调专用只读行构建器。
            string container = SourceLockKit.ExtractMethodBody(panel,
                "private static void BuildPassiveContainerRows(RectTransform content, SkillDefV3 def)");
            Assert.Contains("BuildPassiveModeReadonlyRow(content, def, modeMeta);", container);
            Assert.DoesNotContain("BuildControl(modeMeta", container);

            string readonlyRow = SourceLockKit.ExtractMethodBody(panel,
                "private static void BuildPassiveModeReadonlyRow(RectTransform content, SkillDefV3 def, SkillDefFieldMeta modeMeta)");
            // 不可点且无点击回调（物理上不可编辑）。
            Assert.Contains("interactable = false", readonlyRow);
            Assert.DoesNotContain("onClick", readonlyRow);
            // 族籍保留（审察 B-7）：Control(Select) + Field + 入 s_controlRows，否则 forge.ctlselect 族下标错位。
            Assert.Contains("row.Control = SkillForgeFieldControls.BuildControl(modeMeta", readonlyRow);
            Assert.Contains("row.Field = \"mode\";", readonlyRow);
            Assert.Contains("s_controlRows.Add(row);", readonlyRow);

            // 派生单源：显示走 PassiveModeReflection（内部 ModeForTrigger），面板不再直读 def 的 mode。
            Assert.Contains("PassiveModeReflection.Text(", readonlyRow);
            Assert.DoesNotContain("GetValue(def, \"mode\")", panel);
        }

        [Fact]
        public void D18_BuiltinPassives_ModeIsFullyDerivedFromTrigger()
        {
            // 行为锁（全库）：504 条内置被动的 mode 必须逐条等于 ModeForTrigger(trigger)；
            // 任何一条对不上，说明「只读反射」会显示与数据不一致 ⇒ 本锁就是那条数据债的报警器。
            string path = Path.Combine(RepoRoot(), "data", CoreTableCatalog.BuiltinLibraryFiles[0]);
            SkillBaselineLoadResult loaded = SkillBaselineFile.Load(path);
            Assert.True(loaded.Ok, "v4 内置库载入失败：" + loaded.Status + " " + loaded.Error);

            int passives = 0;
            for (int i = 0; i < loaded.Defs.Count; i++)
            {
                SkillDefV3 def = loaded.Defs[i];
                if (def == null || def.Kind != SkillDefKind.Passive) continue;
                passives++;
                PassiveMode derived = SkillV2Enums.ModeForTrigger(def.PassiveTrigger);
                Assert.True(def.PassiveMode == derived,
                    def.SkillId + " 的 mode（" + def.PassiveMode + "）与生效条件派生值（" + derived + "）不一致");
                Assert.False(string.IsNullOrEmpty(PassiveModeReflection.Text(def.PassiveTrigger)));
                Assert.EndsWith(PassiveModeReflection.DerivedSuffix, PassiveModeReflection.Text(def.PassiveTrigger));
            }
            Assert.Equal(984, passives);
        }
    }
}
