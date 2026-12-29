using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 成长路线 · B8（2026-12-23）：dd_growthroute 控制台驱动口。
    //   · 纯规则（src/Core/GrowthRouteConsoleRules.cs）离线直测：args 分派、回显文案、状态行；
    //   · 宿主面（src/ConsoleCommands.cs / src/GrowthRoutePanel.cs）只能源码锁：tests 不引插件工程。
    //
    // 为什么需要这条命令：B8 之前只有只读探针（dd_uiprobe 的 growth/growth.picker/growth.warn +
    //   dd_worldprofiles 末行 growth 摘要），端内验证没法「设路线 / 存读预设 / 清路线 / 开面板」。
    // 纪律：零新增 catch（Gate b 棘轮）；注册行与实现都落 Gate b 末锚之后（行号锚零平移）；
    //   写落盘只走 GrowthRouteRuntime 正式写口（set = UI「改草稿→保存」同一写口 TrySaveRoute）。
    // ============================================================================================
    public sealed class GrowthRouteConsoleRulesTests
    {
        // ========================================================================================
        // 一、args 分派（纯函数）
        // ========================================================================================

        [Fact]
        public void Parse_NoArgs_Or_OnlyCommandName_IsStatus()
        {
            Assert.Equal(GrowthRouteConsoleAction.Status, GrowthRouteConsoleRules.Parse(null).Action);
            Assert.Equal(GrowthRouteConsoleAction.Status, GrowthRouteConsoleRules.Parse(new string[0]).Action);
            Assert.Equal(GrowthRouteConsoleAction.Status, GrowthRouteConsoleRules.Parse(new[] { "dd_growthroute" }).Action);
        }

        [Fact]
        public void Parse_Open()
        {
            GrowthRouteConsoleCommand c = GrowthRouteConsoleRules.Parse(new[] { "dd_growthroute", "open" });
            Assert.Equal(GrowthRouteConsoleAction.Open, c.Action);
            // 多写参数不静默当成功
            GrowthRouteConsoleCommand bad = GrowthRouteConsoleRules.Parse(new[] { "dd_growthroute", "open", "1" });
            Assert.Equal(GrowthRouteConsoleAction.Invalid, bad.Action);
            Assert.Equal(GrowthRouteConsoleRules.UsageZh, bad.ErrorZh);
        }

        [Fact]
        public void Parse_SetSlot_SkillId_And_ClearToken()
        {
            GrowthRouteConsoleCommand c = GrowthRouteConsoleRules.Parse(new[] { "dd_growthroute", "set", "2", "W01_A01a" });
            Assert.Equal(GrowthRouteConsoleAction.SetSlot, c.Action);
            Assert.Equal(2, c.Slot);
            Assert.Equal("W01_A01a", c.SkillId);

            // clear（大小写不敏感）= 空串（清该槽）
            GrowthRouteConsoleCommand clr = GrowthRouteConsoleRules.Parse(new[] { "dd_growthroute", "set", "5", "CLEAR" });
            Assert.Equal(GrowthRouteConsoleAction.SetSlot, clr.Action);
            Assert.Equal(5, clr.Slot);
            Assert.Equal("", clr.SkillId);

            // 第 7 槽是合法 int ⇒ 交给运行时回「不可排入路线」（本层不重复同一条文案）
            GrowthRouteConsoleCommand no7 = GrowthRouteConsoleRules.Parse(new[] { "dd_growthroute", "set", "7", "W01_A01a" });
            Assert.Equal(GrowthRouteConsoleAction.SetSlot, no7.Action);
            Assert.Equal(7, no7.Slot);
            Assert.Equal("W01_A01a", no7.SkillId);
        }

        [Fact]
        public void Parse_SetSlot_BadShape_IsInvalidWithSetUsage()
        {
            string[][] bads =
            {
                new[] { "dd_growthroute", "set" },
                new[] { "dd_growthroute", "set", "2" },
                new[] { "dd_growthroute", "set", "x", "W01_A01a" },
                new[] { "dd_growthroute", "set", "0", "W01_A01a" },
                new[] { "dd_growthroute", "set", "10", "W01_A01a" },
                new[] { "dd_growthroute", "set", "-1", "W01_A01a" },
            };
            foreach (string[] a in bads)
            {
                GrowthRouteConsoleCommand c = GrowthRouteConsoleRules.Parse(a);
                Assert.Equal(GrowthRouteConsoleAction.Invalid, c.Action);
                Assert.Equal(GrowthRouteConsoleRules.SetUsageZh, c.ErrorZh);
            }
        }

        [Fact]
        public void Parse_ClearRoute()
        {
            Assert.Equal(GrowthRouteConsoleAction.ClearRoute,
                GrowthRouteConsoleRules.Parse(new[] { "dd_growthroute", "clear" }).Action);
            GrowthRouteConsoleCommand extra = GrowthRouteConsoleRules.Parse(new[] { "dd_growthroute", "clear", "2" });
            Assert.Equal(GrowthRouteConsoleAction.Invalid, extra.Action);
        }

        [Fact]
        public void Parse_Preset_ThreeOps()
        {
            GrowthRouteConsoleCommand save = GrowthRouteConsoleRules.Parse(new[] { "dd_growthroute", "preset", "save", "3" });
            Assert.Equal(GrowthRouteConsoleAction.PresetSave, save.Action);
            Assert.Equal(3, save.PresetIndex);

            GrowthRouteConsoleCommand apply = GrowthRouteConsoleRules.Parse(new[] { "dd_growthroute", "preset", "apply", "1" });
            Assert.Equal(GrowthRouteConsoleAction.PresetApply, apply.Action);
            Assert.Equal(1, apply.PresetIndex);

            GrowthRouteConsoleCommand clr = GrowthRouteConsoleRules.Parse(new[] { "dd_growthroute", "preset", "clear", "6" });
            Assert.Equal(GrowthRouteConsoleAction.PresetClear, clr.Action);
            Assert.Equal(6, clr.PresetIndex);

            // 越界数字（0 / 7）原样透给运行时（由它回「预设编号超出范围（1..6）」）
            GrowthRouteConsoleCommand zero = GrowthRouteConsoleRules.Parse(new[] { "dd_growthroute", "preset", "save", "0" });
            Assert.Equal(GrowthRouteConsoleAction.PresetSave, zero.Action);
            Assert.Equal(0, zero.PresetIndex);
            GrowthRouteConsoleCommand seven = GrowthRouteConsoleRules.Parse(new[] { "dd_growthroute", "preset", "apply", "7" });
            Assert.Equal(GrowthRouteConsoleAction.PresetApply, seven.Action);
            Assert.Equal(7, seven.PresetIndex);
        }

        [Fact]
        public void Parse_Preset_BadShape_IsInvalidWithPresetUsage()
        {
            string[][] bads =
            {
                new[] { "dd_growthroute", "preset" },
                new[] { "dd_growthroute", "preset", "save" },
                new[] { "dd_growthroute", "preset", "save", "x" },
                new[] { "dd_growthroute", "preset", "drop", "1" },
                new[] { "dd_growthroute", "preset", "", "1" },
            };
            foreach (string[] a in bads)
            {
                GrowthRouteConsoleCommand c = GrowthRouteConsoleRules.Parse(a);
                Assert.Equal(GrowthRouteConsoleAction.Invalid, c.Action);
                Assert.Equal(GrowthRouteConsoleRules.PresetUsageZh, c.ErrorZh);
            }
        }

        [Fact]
        public void Parse_UnknownSub_IsInvalidWithUsage_NoSilentSuccess()
        {
            GrowthRouteConsoleCommand c = GrowthRouteConsoleRules.Parse(new[] { "dd_growthroute", "panels" });
            Assert.Equal(GrowthRouteConsoleAction.Invalid, c.Action);
            Assert.Equal(GrowthRouteConsoleRules.UsageZh, c.ErrorZh);
            Assert.True(c.ErrorZh.StartsWith("dd: ", StringComparison.Ordinal), "回显必须带 dd: 前缀");
        }

        [Fact]
        public void NormalizeSkillArg_Trims_And_MapsClearToEmpty()
        {
            Assert.Equal("", GrowthRouteConsoleRules.NormalizeSkillArg(null));
            Assert.Equal("", GrowthRouteConsoleRules.NormalizeSkillArg(""));
            Assert.Equal("", GrowthRouteConsoleRules.NormalizeSkillArg("   "));
            Assert.Equal("", GrowthRouteConsoleRules.NormalizeSkillArg("clear"));
            Assert.Equal("", GrowthRouteConsoleRules.NormalizeSkillArg("Clear"));
            Assert.Equal("W06_A01a", GrowthRouteConsoleRules.NormalizeSkillArg("  W06_A01a "));
        }

        // ========================================================================================
        // 二、只读状态文案
        // ========================================================================================

        private static GrowthRouteConsoleStatus SampleStatus()
        {
            var st = new GrowthRouteConsoleStatus
            {
                HasPlayer = true,
                Awakened = true,
                WuhunId = "W01",
                CurrentPresetIndex = 3,
                HasClientSnapshot = false,
            };
            GrowthRouteRules.SetSlot(st.Slots, 2, "W01_A01a");
            GrowthRouteRules.SetSlot(st.Slots, 5, "W01_CUSTOM_UNKNOWN");
            var p1 = new GrowthRoutePreset { WuhunId = "W01" };
            GrowthRouteRules.SetSlot(p1.Slots, 2, "W01_A01a");
            st.Presets[1] = p1;
            st.Presets[3] = new GrowthRoutePreset { WuhunId = "W01" };
            GrowthRouteRules.SetSlot(st.Presets[3].Slots, 4, "W01_A04a");
            for (int i = 1; i <= GrowthRouteRules.MaxPresets; i++)
                if (st.Presets[i] == null) st.Presets[i] = new GrowthRoutePreset();
            return st;
        }

        [Fact]
        public void FormatStatus_PrintsWuhun_Slots_WithNames_Presets_PresetAndSnap()
        {
            Func<string, string> nameOf = id => id == "W01_A01a" ? "烈焰斩" : "";
            List<string> lines = GrowthRouteConsoleRules.FormatStatus(SampleStatus(), nameOf);

            Assert.Equal("dd: growthroute wuhun=W01 slots=2 currentPreset=3 hasClientSnapshot=0", lines[0]);
            Assert.Contains("dd: growthroute slot2=W01_A01a(烈焰斩)", lines);
            // 名字查不到 ⇒ "?"（不猜、不编名字）
            Assert.Contains("dd: growthroute slot5=W01_CUSTOM_UNKNOWN(?)", lines);
            Assert.Contains("dd: growthroute preset1=W01 slot2=W01_A01a", lines);
            Assert.Contains("dd: growthroute preset2=(空)", lines);
            Assert.Contains("dd: growthroute preset3=W01 slot4=W01_A04a", lines);
            Assert.Contains("dd: growthroute preset6=(空)", lines);
            // 槽 7 永不出现（路线不含真身槽）
            Assert.DoesNotContain(lines, l => l.StartsWith("dd: growthroute slot7=", StringComparison.Ordinal));
            Assert.Equal(1 + 2 + GrowthRouteRules.MaxPresets, lines.Count);
        }

        [Fact]
        public void FormatStatus_NoSlots_PrintsEmptyMarker_And_NullNameResolverSafe()
        {
            var st = new GrowthRouteConsoleStatus { HasPlayer = true, Awakened = true, WuhunId = "W01", HasClientSnapshot = true };
            for (int i = 0; i <= GrowthRouteRules.MaxPresets; i++) st.Presets[i] = new GrowthRoutePreset();
            List<string> lines = GrowthRouteConsoleRules.FormatStatus(st, null);
            Assert.Equal("dd: growthroute wuhun=W01 slots=0 currentPreset=0 hasClientSnapshot=1", lines[0]);
            Assert.Equal("dd: growthroute slot=(无)", lines[1]);

            // 有槽 + nameOf 为 null ⇒ 名字列 "(?)"，不抛
            var st2 = new GrowthRouteConsoleStatus { HasPlayer = true, Awakened = true, WuhunId = "W01" };
            GrowthRouteRules.SetSlot(st2.Slots, 1, "W01_A01a");
            for (int i = 0; i <= GrowthRouteRules.MaxPresets; i++) st2.Presets[i] = new GrowthRoutePreset();
            List<string> lines2 = GrowthRouteConsoleRules.FormatStatus(st2, null);
            Assert.Contains("dd: growthroute slot1=W01_A01a(?)", lines2);
        }

        [Fact]
        public void FormatStatus_NotInWorld_Or_NotAwakened_ShowsFriendlyMarkers()
        {
            var st = new GrowthRouteConsoleStatus { HasPlayer = false, Awakened = false };
            for (int i = 0; i <= GrowthRouteRules.MaxPresets; i++) st.Presets[i] = new GrowthRoutePreset();
            List<string> lines = GrowthRouteConsoleRules.FormatStatus(st, null);
            Assert.Contains("inWorld=0", lines[0]);
            Assert.Contains("dd: growthroute wuhun=(无) slots=0 currentPreset=0 hasClientSnapshot=0", lines);

            var st2 = new GrowthRouteConsoleStatus { HasPlayer = true, Awakened = false, WuhunId = "W01" };
            for (int i = 0; i <= GrowthRouteRules.MaxPresets; i++) st2.Presets[i] = new GrowthRoutePreset();
            List<string> lines2 = GrowthRouteConsoleRules.FormatStatus(st2, null);
            // 未觉醒 ⇒ wuhun 显示 "(无)"（不把陈旧的 WuhunId 当当前武魂）
            Assert.Contains("dd: growthroute wuhun=(无) slots=0 currentPreset=0 hasClientSnapshot=0", lines2);
        }

        [Fact]
        public void FormatPreset_Empty_And_Occupied()
        {
            Assert.Equal("(空)", GrowthRouteConsoleRules.FormatPreset(null));
            Assert.Equal("(空)", GrowthRouteConsoleRules.FormatPreset(new GrowthRoutePreset()));
            // WuhunId 有值但一槽都没有 ⇒ 也算空（GrowthRouteRules.IsEmptyPreset 口径）
            Assert.Equal("(空)", GrowthRouteConsoleRules.FormatPreset(new GrowthRoutePreset { WuhunId = "W01" }));
            var p = new GrowthRoutePreset { WuhunId = "B04" };
            GrowthRouteRules.SetSlot(p.Slots, 1, "B04_A01a");
            GrowthRouteRules.SetSlot(p.Slots, 9, "B04_A09a");
            Assert.Equal("B04 slot1=B04_A01a slot9=B04_A09a", GrowthRouteConsoleRules.FormatPreset(p));
        }

        // ========================================================================================
        // 三、写口回显（诚实口径）
        // ========================================================================================

        [Fact]
        public void DescribeSetResult_Ok_Same_Failed_And_SilentlyUnchanged()
        {
            Assert.Equal("dd: growthroute set ok=True slot2=W01_A01a",
                GrowthRouteConsoleRules.DescribeSetResult(2, "W01_A01a", "W01_A01a", true, null));

            // 清槽成功
            Assert.Equal("dd: growthroute set ok=True slot2=(空)",
                GrowthRouteConsoleRules.DescribeSetResult(2, "", "", true, null));

            // 运行时拒（如第 7 槽 / 已获得槽 / id 非法）⇒ 透传它的人话
            Assert.Equal("dd: growthroute set 失败 slot7 <- W01_A01a：第 7 魂技固定为武魂真身，不可排入路线",
                GrowthRouteConsoleRules.DescribeSetResult(7, "W01_A01a", "", false, "第 7 魂技固定为武魂真身，不可排入路线"));

            // 保存 ok 但该槽实际没变（已获得槽保留现状）⇒ 必须明说，不得报「已改」
            string unchanged = GrowthRouteConsoleRules.DescribeSetResult(2, "W01_A02a", "W01_A01a", true, null);
            Assert.Contains("ok=True 但 slot2 仍为 W01_A01a", unchanged);
            Assert.Contains("未按请求改动", unchanged);

            // 运行时没给原因也不允许空尾
            Assert.Contains("运行时未给原因", GrowthRouteConsoleRules.DescribeSetResult(3, "x", "", false, null));
            Assert.Contains("运行时未给原因", GrowthRouteConsoleRules.DescribeSetResult(3, "x", "", false, ""));
        }

        [Fact]
        public void FormatPresetResult_And_ClearResult_And_RouteWire_And_OpenResult()
        {
            Assert.Equal("dd: growthroute preset save 3 ok=True",
                GrowthRouteConsoleRules.FormatPresetResult("preset save", 3, true, null));
            Assert.Equal("dd: growthroute preset apply 2 失败：第 2 位预设为空",
                GrowthRouteConsoleRules.FormatPresetResult("preset apply", 2, false, "第 2 位预设为空"));
            Assert.Contains("运行时未给原因",
                GrowthRouteConsoleRules.FormatPresetResult("preset clear", 9, false, null));

            Assert.Equal("dd: growthroute clear ok=8 fail=0", GrowthRouteConsoleRules.FormatClearResult(8, 0, ""));
            Assert.Equal("dd: growthroute clear ok=0 fail=8：世界档案只读",
                GrowthRouteConsoleRules.FormatClearResult(0, 8, "世界档案只读"));

            Assert.Equal("dd: growthroute route=(空)", GrowthRouteConsoleRules.FormatRouteWire(null));
            Assert.Equal("dd: growthroute route=(空)", GrowthRouteConsoleRules.FormatRouteWire(""));
            Assert.Equal("dd: growthroute route=W01|2=W01_A01a", GrowthRouteConsoleRules.FormatRouteWire("W01|2=W01_A01a"));

            Assert.Equal("dd: growthroute open instance=1 shown=1", GrowthRouteConsoleRules.FormatOpenResult(true, true));
            Assert.Equal("dd: growthroute open instance=0 shown=0", GrowthRouteConsoleRules.FormatOpenResult(false, false));
        }

        // ========================================================================================
        // 四、新 Core 文件纪律（零 catch / 零线程异步 / 零 Unity）
        // ========================================================================================

        [Fact]
        public void CoreRulesFile_ZeroCatch_NoAsync_NoUnity()
        {
            string code = SourceLockKit.StripComments(ReadRaw("src/Core/GrowthRouteConsoleRules.cs"));
            Assert.Empty(Regex.Matches(code, @"\bcatch\b"));
            Assert.Equal(0, CountOf(code, "Task.Run"));
            Assert.Equal(0, CountOf(code, "Thread"));
            Assert.Equal(0, CountOf(code, "async"));
            Assert.Equal(0, CountOf(code, "UnityEngine"));
            Assert.Equal(0, CountOf(code, "BepInEx"));
        }

        // ========================================================================================
        // 五、宿主面源码锁（ConsoleCommands / GrowthRoutePanel）
        // ========================================================================================

        [Fact]
        public void SourceLock_CommandRegistered_AsAdminCheat_Once_AfterGateBAnchors()
        {
            string raw = ReadRaw("src/ConsoleCommands.cs").Replace("\r\n", "\n");
            string code = SourceLockKit.StripComments(raw);

            Assert.Equal(1, CountOf(code, "RegisterAdminCheat(\"dd_growthroute\""));
            Assert.Equal(0, CountOf(code, "RegisterReadOnly(\"dd_growthroute\""));

            int lastAnchor = raw.IndexOf("return \"probeFailed(\" + e.Message + \")\";", StringComparison.Ordinal);
            int regMethod = raw.IndexOf("public static void RegisterWorldAdminCommands()", StringComparison.Ordinal);
            int reg = raw.IndexOf("RegisterAdminCheat(\"dd_growthroute\"", StringComparison.Ordinal);
            int handler = raw.IndexOf("private static void DdGrowthRoute(Terminal.ConsoleEventArgs args)", StringComparison.Ordinal);
            Assert.True(lastAnchor > 0, "Gate b 末锚缺失");
            Assert.True(regMethod > lastAnchor, "RegisterWorldAdminCommands 必须在末锚之后");
            Assert.True(reg > regMethod, "dd_growthroute 注册行必须落在 RegisterWorldAdminCommands 内（末锚之后）");
            Assert.True(handler > lastAnchor, "DdGrowthRoute 实现必须落在 Gate b 末锚之后（行号锚零平移）");
            Assert.Contains(", DdGrowthRoute);", code);

            // 命令数：68 只读 + 97 管理 = 165（2026-12-27 回归起点稳健化 B +1 管理 dd_tp；2026-12-28 forge-audit +2 只读 +2 管理）
            var ro = new HashSet<string>(StringComparer.Ordinal);
            var ad = new HashSet<string>(StringComparer.Ordinal);
            foreach (Match m in Regex.Matches(code, "RegisterReadOnly\\(\"(dd_[A-Za-z0-9_]+)\"")) ro.Add(m.Groups[1].Value);
            foreach (Match m in Regex.Matches(code, "RegisterAdminCheat\\(\"(dd_[A-Za-z0-9_]+)\"")) ad.Add(m.Groups[1].Value);
            Assert.Equal(68, ro.Count);
            Assert.Equal(97, ad.Count);
            Assert.Equal(165, ro.Count + ad.Count);
            Assert.Empty(ro.Intersect(ad));
            Assert.Contains("dd_growthroute", ad);
        }

        [Fact]
        public void SourceLock_Handler_ZeroCatch_CallsRuntimePorts_And_PanelOpenForConsole()
        {
            string code = SourceLockKit.StripComments(ReadRaw("src/ConsoleCommands.cs").Replace("\r\n", "\n"));
            string body = SourceLockKit.ExtractMethodBody(code,
                "private static void DdGrowthRoute(Terminal.ConsoleEventArgs args)");
            Assert.Empty(Regex.Matches(body, @"\bcatch\b"));
            Assert.Contains("GrowthRouteConsoleRules.Parse(args.Args)", body);
            Assert.Contains("GrowthRoutePanel.OpenForConsole();", body);
            // UI「改草稿 → 保存」同一写口 + 运行时正式写口
            Assert.Contains("GrowthRouteRuntime.TrySaveRoute(soul, draft, out message)", body);
            Assert.Contains("GrowthRouteRuntime.TryClearRouteSlot(soul, slot, out message)", body);
            Assert.Contains("GrowthRouteRuntime.TrySaveCurrentRouteAsPreset(soul, cmd.PresetIndex, out message)", body);
            Assert.Contains("GrowthRouteRuntime.TryApplyPreset(soul, cmd.PresetIndex, out message)", body);
            Assert.Contains("GrowthRouteRuntime.TryClearPreset(soul, cmd.PresetIndex, out message)", body);
            // 不直接摸世界档案 / 客机快照（只能经 GrowthRouteRuntime）
            Assert.DoesNotContain("WorldProfileStore", body);
            Assert.DoesNotContain("s_clientGrowth", body);
            // 不在世界友好回显（不 NRE）：先判 Player.m_localPlayer
            Assert.Contains("Player.m_localPlayer", body);
            Assert.Contains("GrowthRouteConsoleRules.NotInWorldZh", body);

            string status = SourceLockKit.ExtractMethodBody(code,
                "private static void DdGrowthRouteStatus(Terminal t)");
            Assert.Empty(Regex.Matches(status, @"\bcatch\b"));
            Assert.Contains("GrowthRouteRuntime.CurrentRoute(soul)", status);
            Assert.Contains("GrowthRouteRuntime.CurrentPresetIndex(soul)", status);
            Assert.Contains("GrowthRouteRuntime.PresetAt(soul, i)", status);
            Assert.Contains("GrowthRouteRuntime.HasClientSnapshot", status);
            Assert.Contains("GrowthRouteConsoleRules.FormatStatus(st, GrowthRouteConsoleSkillName)", status);

            string name = SourceLockKit.ExtractMethodBody(code,
                "private static string GrowthRouteConsoleSkillName(string skillId)");
            Assert.Contains("SkillSystem.TryGetDefSnapshot(skillId, out def)", name);
            Assert.Empty(Regex.Matches(name, @"\bcatch\b"));

            // 变异自证：把 set 改成直接调 TrySetRouteSlot（不是本批口径）⇒ 本锁判红
            string mutated = body.Replace("GrowthRouteRuntime.TrySaveRoute(soul, draft, out message)", "GrowthRouteRuntime.TrySetRouteSlot(soul, 1, \"x\", out message)");
            Assert.NotEqual(body, mutated);
            Assert.DoesNotContain("GrowthRouteRuntime.TrySaveRoute(", mutated);
        }

        [Fact]
        public void SourceLock_PanelOpenForConsole_CallsOpen_ZeroCatch_AndNoLineShiftBeforeIt()
        {
            string raw = ReadRaw("src/GrowthRoutePanel.cs").Replace("\r\n", "\n");
            string code = SourceLockKit.StripComments(raw);

            Assert.Contains("public static void OpenForConsole()", code);
            string body = SourceLockKit.ExtractMethodBody(code, "public static void OpenForConsole()");
            Assert.Contains("InventoryGui.instance.Show(null, 0)", body);   // 与 SkillLibraryAdminPanel.OpenForConsole 先例同源
            Assert.Contains("Open();", body);
            Assert.Empty(Regex.Matches(body, @"\bcatch\b"));
            // 整文件零 catch（面板既有额度 0）
            Assert.Empty(Regex.Matches(code, @"\bcatch\b"));

            // OpenForConsole 追加在类尾：位于既有探针访问器之后（保证既有行号锚零平移）
            int clearHidden = raw.IndexOf("public static bool ProbePresetPickClearHidden(int index)", StringComparison.Ordinal);
            int openForConsole = raw.IndexOf("public static void OpenForConsole()", StringComparison.Ordinal);
            Assert.True(clearHidden > 0 && openForConsole > clearHidden,
                "OpenForConsole 必须追加在既有探针访问器之后（否则行号锚平移）");

            // 变异自证：抽掉 InventoryGui.Show（输入环境不对齐）⇒ 判据判红
            string mutated = body.Replace("InventoryGui.instance.Show(null, 0);", "");
            Assert.NotEqual(body, mutated);
            Assert.DoesNotContain("InventoryGui.instance.Show(null, 0)", mutated);
        }

        [Fact]
        public void SourceLock_SkillLibPrecedent_StillOpensInventoryBeforeOpen()
        {
            // 先例对照（防本批把先例也改坏）：SkillLibraryAdminPanel.OpenForConsole 仍是「先 Show 背包再 Open」
            string code = SourceLockKit.StripComments(ReadRaw("src/SkillLibraryAdminPanel.cs").Replace("\r\n", "\n"));
            string body = SourceLockKit.ExtractMethodBody(code, "public static void OpenForConsole()");
            int show = body.IndexOf("InventoryGui.instance.Show(null, 0)", StringComparison.Ordinal);
            int open = body.IndexOf("Open();", StringComparison.Ordinal);
            Assert.True(show > 0 && open > show);
        }

        // ========================================================================================
        // 工具
        // ========================================================================================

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

        private static string ReadRaw(string relPath)
        {
            string path = Path.Combine(RepoRoot(), relPath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(path), "找不到源码：" + path);
            return File.ReadAllText(path);
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
