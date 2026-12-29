using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 探针波 A（高 ROI 子集）测试：六组探针/字段的**行为锁 + 源码锁**。
    ///
    /// 分工（对应简报 §四.7「存在性锁 != 行为锁」）：
    ///   · 行为锁：C# 侧可离线驱动的部分 —— <see cref="ProbeFormatRules"/>（图标清单 / 词缀条数 / 体型 /
    ///     采样统计 / 段计划摘要）、<see cref="SkillDefProbeFormat"/>（定义子键展平）、
    ///     <see cref="SkillToggleRuntime"/>（累计扣租秒数 / 退出记录 / 带原因清场）、
    ///     <see cref="SkillCastProbeRuntime"/>（施放结果记录）。全部断**具体值/逐例分歧**。
    ///   · 源码锁：宿主装配（ConsoleCommands 的五个探针与两处字段扩展、SkillSystem 的五处接线）。
    ///     锁的是「注册档位 + 格式串逐字 + 顺序不变量」，因为 Unity 侧 ConsoleCommands 无法在 xUnit 里构造。
    ///
    /// 测试局限（如实登记，不得以源码锁替代端内验收）：探针在真实客户端里的取值（实例图标名、生物词缀、
    /// 队列条目、段摘要）由 W4 端内回归兑底；本波验证 = 编译 + xUnit + 源码锁。
    /// </summary>
    // 测试隔离：SkillToggleRuntime / SkillSegmentPlanRegistry / SkillCastProbeRuntime 均为跨类共享静态状态
    // （并入统一串行域 StaticRuntimeState，说明见 SkillControlDrTests.cs 同名注释）。
    [Collection("StaticRuntimeState")]
    public sealed class ProbeWaveATests 
    {

        // ============================================================================================
        // 一、dd_inv：实例级图标清单（空/单/多/缺 texture 逐例分歧）
        // ============================================================================================

        [Fact]
        public void IconCsv_EmptyIsExplicitNone_AndOrderIsStable()
        {
            Assert.Equal("none", ProbeFormatRules.IconCsv(null));
            Assert.Equal("none", ProbeFormatRules.IconCsv(new string[0]));
            Assert.Equal("dd_icon_bone_right_foot", ProbeFormatRules.IconCsv(new[] { "dd_icon_bone_right_foot" }));
            // 多图标：全量逗号分隔、保持数组原序（顺序稳定 = 顺序不同也必须逐字不同）
            Assert.Equal("dd_icon_a,dd_icon_b", ProbeFormatRules.IconCsv(new[] { "dd_icon_a", "dd_icon_b" }));
            Assert.Equal("dd_icon_b,dd_icon_a", ProbeFormatRules.IconCsv(new[] { "dd_icon_b", "dd_icon_a" }));
            // 数组里的空位不静默跳过：写 none（否则「第 2 个图标缺失」会长得像「只有一个图标」）
            Assert.Equal("dd_icon_a,none,dd_icon_c", ProbeFormatRules.IconCsv(new[] { "dd_icon_a", null, "dd_icon_c" }));
            Assert.Equal("dd_icon_a,none", ProbeFormatRules.IconCsv(new[] { "dd_icon_a", "" }));
        }

        // ============================================================================================
        // 二、词缀条数 / 词缀串 / 体型（dd_nearest / dd_affix / dd_affixstat 共用）
        // ============================================================================================

        [Theory]
        [InlineData("", 0)]
        [InlineData(null, 0)]
        [InlineData("flame", 1)]
        [InlineData("flame,frost", 2)]
        [InlineData("flame,frost,thunder,poison", 4)]
        [InlineData("flame,bogus", 1)]          // 未知 id 不计数（与战斗/HUD 同一份 FromCsv 解析单源）
        [InlineData("flame, flame", 1)]         // 重复 id 去重（FromCsv 单源口径）
        public void AffixCount_UsesRuntimeCsvParserSingleSource(string csv, int expected)
        {
            Assert.Equal(expected, ProbeFormatRules.AffixCount(csv));
        }

        [Fact]
        public void AffixCsvText_EmptyIsExplicitNone()
        {
            Assert.Equal("none", ProbeFormatRules.AffixCsvText(null));
            Assert.Equal("none", ProbeFormatRules.AffixCsvText(""));
            Assert.Equal("flame,frost", ProbeFormatRules.AffixCsvText("flame,frost"));
        }

        [Theory]
        [InlineData(1.15f, "1.15")]             // 精英体型判据值（SummonYearRules.EliteScale 拍板 ×1.15）
        [InlineData(1f, "1.00")]
        [InlineData(0.92f, "0.92")]
        public void Scale_TwoDecimals_StableFormat(float raw, string expected)
        {
            Assert.Equal(expected, ProbeFormatRules.Scale(raw));
        }

        [Fact]
        public void Scale_DirtyValueIsExplicitNone_NeverNaNText()
        {
            Assert.Equal("none", ProbeFormatRules.Scale(float.NaN));
            Assert.Equal("none", ProbeFormatRules.Scale(float.PositiveInfinity));
            Assert.Equal("none", ProbeFormatRules.TwoDecimals(float.NaN));
        }

        // ============================================================================================
        // 三、dd_affixstat：采样统计（min/max/avg + 逐只值）
        // ============================================================================================

        [Fact]
        public void AffixStatSummary_ComputesMinMaxAvg_AndKeepsSampleOrder()
        {
            var counts = new List<int> { 3, 4, 3, 4 };
            ProbeFormatRules.AffixStat stat = ProbeFormatRules.AffixStatSummary(counts);
            Assert.Equal("min=3 max=4 avg=3.50", stat.Text);
            Assert.Equal(3, stat.Min);
            Assert.Equal(4, stat.Max);
            Assert.Equal(3.5d, stat.Avg, 6);
            // 逐只值 = 采样顺序（不排序：排序会抹掉区间漂移的时间信息）
            Assert.Equal("3,4,3,4", ProbeFormatRules.AffixStatSamples(counts));
            // 单值也成立（低年份档常见形态）
            ProbeFormatRules.AffixStat single = ProbeFormatRules.AffixStatSummary(new List<int> { 0 });
            Assert.Equal("min=0 max=0 avg=0.00", single.Text);
            Assert.Equal(0, single.Min);
            Assert.Equal(0, single.Max);
            Assert.Equal("0", ProbeFormatRules.AffixStatSamples(new List<int> { 0 }));
        }

        [Fact]
        public void AffixStatSummary_EmptyInputIsBlank_NotEmptyCrash()
        {
            Assert.Equal("", ProbeFormatRules.AffixStatSummary(null).Text);
            Assert.Equal("", ProbeFormatRules.AffixStatSummary(new List<int>()).Text);
            Assert.Equal(0, ProbeFormatRules.AffixStatSummary(null).Min);
            Assert.Equal(0, ProbeFormatRules.AffixStatSummary(null).Max);
            Assert.Equal(0d, ProbeFormatRules.AffixStatSummary(null).Avg);
            Assert.Equal("", ProbeFormatRules.AffixStatSamples(null));
        }

        // ============================================================================================
        // 四、dd_caststate：planDigest（须能区分「第 2 段用自己的参数」与「抄第 1 段」）
        // ============================================================================================

        [Fact]
        public void PlanDigest_IsStableForSameRuntimeData()
        {
            SkillPrimitivePlan plan = Compile(MainDef("CUST_DG0"));
            string first = ProbeFormatRules.PlanDigest(plan, 1, null);
            string second = ProbeFormatRules.PlanDigest(plan, 1, null);
            Assert.Equal(first, second);
            Assert.Equal(8, first.Length);                       // 8 位小写十六进制
            Assert.Matches("^[0-9a-f]{8}$", first);
        }

        [Fact]
        public void PlanDigest_NullPlanIsExplicitNone()
        {
            Assert.Equal("none", ProbeFormatRules.PlanDigest(null, 1, null));
        }

        // ============================================================================================
        // 五、dd_skilldef：定义子键展平（值锁，含「回 {}」的 present=0 口径）
        // ============================================================================================


        [Fact]
        public void Flatten_ToggleBlock_ReportsValuesVerbatim()
        {
            var def = MainDef("CUST_FL1");
            def.Toggle = new SkillDefToggleV3
            {
                Enabled = true,
                DrainPerSec = 2f,
                DrainResource = SkillResourceKind.Stamina,
                MaxDuration = 8f,
                OffCdRatio = 0.5f,
            };
            def.Toggle.OffPayloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });
            List<string> lines = SkillDefProbeFormat.Flatten(def);
            Assert.Contains("toggle.present=1", lines);
            Assert.Contains("toggle.enabled=1", lines);
            Assert.Contains("toggle.drain_per_sec=2", lines);
            Assert.Contains("toggle.drain_resource=stamina", lines);
            Assert.Contains("toggle.max_duration=8", lines);
            Assert.Contains("toggle.off_cd_ratio=0.5", lines);
            Assert.Contains("toggle.off_payloads.count=1", lines);
        }

        [Fact]
        public void Flatten_NullDefinition_IsExplicitNotBlank()
        {
            List<string> lines = SkillDefProbeFormat.Flatten(null);
            Assert.Single(lines);
            Assert.Equal("def=none", lines[0]);
        }

        // ============================================================================================
        // 六、dd_togglestate：累计扣租秒数（卡帧不补扣的可观测形态）
        // ============================================================================================

        [Fact]
        public void ToggleRuntime_DrainChargedSeconds_AccumulatesOneTickAtMost_CardFrameDoesNotBackfill()
        {
            Assert.True(SkillToggleRuntime.Enter(901, "CUST_DRAIN", 3, "W01", 100f));
            float charged;
            // 未到拍子：不扣
            Assert.False(SkillToggleRuntime.TryCollectDrain(901, "CUST_DRAIN", 100.5f, out charged));
            Assert.Equal(0f, charged, 4);
            // 到点：恰好一拍
            Assert.True(SkillToggleRuntime.TryCollectDrain(901, "CUST_DRAIN", 101f, out charged));
            Assert.Equal(SkillToggleRules.DrainTickSeconds, charged, 4);
            SkillToggleState state;
            Assert.True(SkillToggleRuntime.TryGet(901, "CUST_DRAIN", out state));
            Assert.Equal(1f, state.DrainChargedSeconds, 4);
            // 卡帧 5 秒（101 → 107）：只补一拍 ⇒ 累计 2s << 经过 6s（这就是「不批量补扣」的机器证据）
            Assert.True(SkillToggleRuntime.TryCollectDrain(901, "CUST_DRAIN", 107f, out charged));
            Assert.True(SkillToggleRuntime.TryGet(901, "CUST_DRAIN", out state));
            Assert.Equal(2f, state.DrainChargedSeconds, 4);
            Assert.Equal(2, state.DrainTicks);
            // 快照同值透传（探针读的就是快照）
            var buffer = new List<SkillToggleSnapshot>(SkillToggleRuntime.MaxStatesPerOwner);
            Assert.Equal(1, SkillToggleRuntime.SnapshotActive(901, buffer, 107f));
            Assert.Equal(2f, buffer[0].DrainChargedSeconds, 4);
            Assert.Equal(3, buffer[0].Order);
        }

        [Fact]
        public void ToggleRuntime_ExitRecords_NewestFirstAndSurviveStateRemoval()
        {
            Assert.True(SkillToggleRuntime.Enter(902, "CUST_A", 1, "W01", 10f));
            Assert.True(SkillToggleRuntime.Enter(902, "CUST_B", 2, "W01", 10f));
            Assert.Equal(0, SkillToggleRuntime.ExitRecordCountForOwner(902));
            SkillToggleRuntime.Exit(902, "CUST_A");
            SkillToggleRuntime.NoteExit(902, "CUST_A", SkillToggleExitReason.Manual, 12f);
            SkillToggleRuntime.Exit(902, "CUST_B");
            SkillToggleRuntime.NoteExit(902, "CUST_B", SkillToggleExitReason.Exhausted, 13f);

            Assert.Equal(0, SkillToggleRuntime.CountForOwner(902));      // states=0 之后记录仍在
            var buffer = new List<SkillToggleExitRecord>();
            Assert.Equal(2, SkillToggleRuntime.CopyLastExits(902, buffer));
            Assert.Equal("CUST_B", buffer[0].SkillId);                   // At 降序 = 最近一次在前
            Assert.Equal(SkillToggleExitReason.Exhausted, buffer[0].Reason);
            Assert.Equal(13f, buffer[0].At, 4);
            Assert.Equal("CUST_A", buffer[1].SkillId);
            Assert.Equal(SkillToggleExitReason.Manual, buffer[1].Reason);
        }


        [Fact]
        public void ToggleRuntime_ClearAllKeepsExitRecords_UntilExplicitlyCleared()
        {
            SkillToggleRuntime.NoteExit(904, "CUST_E", SkillToggleExitReason.Death, 5f);
            Assert.Equal(1, SkillToggleRuntime.ExitRecordCountForOwner(904));
            // 裸 ClearAll 只清在册状态：lastExit 是「刚才为什么被关」的证据，退世界后仍要可读
            SkillToggleRuntime.ClearAll();
            Assert.Equal(1, SkillToggleRuntime.ExitRecordCountForOwner(904));
            SkillToggleRuntime.ClearExitRecords();
            Assert.Equal(0, SkillToggleRuntime.ExitRecordCountForOwner(904));
        }

        [Fact]
        public void ToggleRuntime_ExitRecordCap_PerOwnerEvictsOldest()
        {
            for (int i = 0; i < SkillToggleRuntime.MaxStatesPerOwner + 2; i++)
            {
                SkillToggleRuntime.NoteExit(905, "CUST_" + i, SkillToggleExitReason.Expired, 100f + i);
            }
            Assert.Equal(SkillToggleRuntime.MaxStatesPerOwner, SkillToggleRuntime.ExitRecordCountForOwner(905));
            var buffer = new List<SkillToggleExitRecord>();
            SkillToggleRuntime.CopyLastExits(905, buffer);
            Assert.Equal("CUST_" + (SkillToggleRuntime.MaxStatesPerOwner + 1), buffer[0].SkillId);
            Assert.DoesNotContain(buffer, r => r.SkillId == "CUST_0");    // 最旧的被淘汰（容量闸生效）
        }

        [Fact]
        public void ToggleRuntime_ExitRecordsArePerOwner_NoCrossTalk()
        {
            SkillToggleRuntime.NoteExit(906, "CUST_X", SkillToggleExitReason.SoulChanged, 7f);
            SkillToggleRuntime.NoteExit(907, "CUST_Y", SkillToggleExitReason.DefinitionGone, 8f);
            var buffer = new List<SkillToggleExitRecord>();
            Assert.Equal(1, SkillToggleRuntime.CopyLastExits(906, buffer));
            Assert.Equal("CUST_X", buffer[0].SkillId);
            Assert.Equal(1, SkillToggleRuntime.CopyLastExits(907, buffer));
            Assert.Equal("CUST_Y", buffer[0].SkillId);
        }

        // ============================================================================================
        // 七、dd_caststate：施放结果记录（SkillCastProbeRuntime）
        // ============================================================================================


        // ============================================================================================
        // 八、dd_castqueue：补放窗口剩余（remaining 派生值锁，链式断言 ≥ 0 与符号方向）
        // ============================================================================================

        [Theory]
        [InlineData(120.50f, 120.80f, 0.50f, "0.20")]    // 正常：剩 0.2s
        [InlineData(120.50f, 120.50f, 0.60f, "0.60")]    // 非默认窗口 + 刚按下 = 整窗
        [InlineData(120.50f, 121.00f, 0.50f, "0.00")]    // 恰好到期（等于 window）⇒ 0.00，不出现 -0.00
        [InlineData(120.50f, 130.00f, 0.50f, "0.00")]    // 过期已久 ⇒ 仍钳 0（不打印负数）
        [InlineData(120.50f, 120.75f, 1.25f, "1.00")]    // 非默认窗口 1.25：remaining 随窗口真值变（符号变异在此必红）
        public void CastQueueRemaining_ClampsAtZero_AndFollowsWindow(float pressAt, float now, float window, string expected)
        {
            Assert.Equal(expected, ProbeFormatRules.CastQueueRemainingText(pressAt, now, window));
        }

        [Fact]
        public void CastQueueRemaining_DirtyClockIsExplicitNone()
        {
            // 脏值不得冒充 0（会被读成「刚好过期」）也不得打 NaN 文本
            Assert.Equal("none", ProbeFormatRules.CastQueueRemainingText(float.NaN, 1f, 0.5f));
            Assert.Equal("none", ProbeFormatRules.CastQueueRemainingText(1f, float.NaN, 0.5f));
            Assert.Equal("none", ProbeFormatRules.CastQueueRemainingText(1f, 2f, float.NaN));
        }

        // ============================================================================================
        // 九、源码锁：宿主装配（注册档位 / 数据源 / 格式串逐字 / 顺序不变量）
        // ============================================================================================


        [Fact]
        public void SourceLock_DdInvReadsInstanceIcons_NotTemplateScan()
        {
            string body = ExtractMethodBody(StripComments(ReadSource("src", "ConsoleCommands.cs")),
                "private static void DdInv(Terminal.ConsoleEventArgs args)");
            Assert.Contains("it.m_shared.m_icons", body);                 // 实例级数组
            Assert.Contains("icon.texture != null ? icon.texture.name : icon.name", body);
            Assert.Contains("ProbeFormatRules.IconCsv(iconNames)", body);
            Assert.Contains("\" icon=\"", body);
            Assert.DoesNotContain("ObjectDB", body);                      // 禁拿模板扫描顶替实例图标
        }

        [Fact]
        public void SourceLock_NearestAndAffixEcho_ReportAffixCountAndCreatureScale()
        {
            string console = StripComments(ReadSource("src", "ConsoleCommands.cs"));
            string nearest = ExtractMethodBody(console, "private static void DdNearest(Terminal.ConsoleEventArgs args)");
            Assert.Contains("\" affixCount=\"", nearest);
            Assert.Contains("\" affixCsv=\"", nearest);
            Assert.Contains("\" scale=\"", nearest);
            Assert.Contains("ProbeFormatRules.Scale(best.transform.localScale.x)", nearest);   // 目标生物体型，非玩家

            string affix = ExtractMethodBody(console, "private static void DdAffix(Terminal.ConsoleEventArgs args)");
            Assert.Contains("dd: 用法 dd_affix stout,sharp", affix);                            // 用法行保留
            Assert.Contains("dd: affix 回显 affixCount=", affix);                               // 无参只读回显
            Assert.Contains("ProbeFormatRules.Scale(near.transform.localScale.x)", affix);
            Assert.Contains("info.AffixCsv = args.Args[1];", affix);                            // 写模式原样保留
            Assert.Contains("FindNearestNonPlayer(p)", affix);
            // 只读回显分支（用法行 → 写模式赋值之间）零 ZDO 读写：探针不得顺手写回任何键
            int usage = affix.IndexOf("dd: 用法 dd_affix stout,sharp", StringComparison.Ordinal);
            int write = affix.IndexOf("info.AffixCsv = args.Args[1];", StringComparison.Ordinal);
            Assert.True(usage >= 0 && write > usage, "dd_affix 的用法行/写模式锚点漂移");
            string readBranch = affix.Substring(usage, write - usage);
            Assert.DoesNotContain("ZDO", readBranch);
            Assert.DoesNotContain("DouluoPlugin.Cfg", readBranch);
        }

        [Fact]
        public void SourceLock_ToggleStateProbe_FormatStringsAndDataSources()
        {
            string console = StripComments(ReadSource("src", "ConsoleCommands.cs"));
            string body = ExtractMethodBody(console, "private static void DdToggleState(Terminal.ConsoleEventArgs args)");
            Assert.Contains("dd: togglestate states=", body);
            Assert.Contains("dd: togglestate state skillId=", body);
            Assert.Contains("\" order=\"", body);
            Assert.Contains("\" onSeconds=\"", body);
            Assert.Contains("\" activatedAt=\"", body);
            Assert.Contains("\" cdRemaining=\"", body);
            Assert.Contains("\" drainChargedSeconds=\"", body);
            Assert.Contains("dd: togglestate lastExit=", body);
            Assert.Contains("\" reason=\"", body);
            Assert.Contains("dd: togglestate lastExit=none", body);          // 空态显式
            // 数据源必须是运行时账本（禁从定义重算）
            Assert.Contains("SkillToggleRuntime.SnapshotActive(ownerId, s_toggleProbeScratch, now)", body);
            Assert.Contains("SkillToggleRuntime.CopyLastExits(ownerId, s_toggleExitProbeScratch)", body);
            Assert.Contains("soul.GetCooldown(snap.Order)", body);
        }

        [Fact]
        public void SourceLock_SkillDefProbe_ReadsRuntimeLibraryAndFlattensInCore()
        {
            string console = StripComments(ReadSource("src", "ConsoleCommands.cs"));
            string body = ExtractMethodBody(console, "private static void DdSkillDef(Terminal.ConsoleEventArgs args)");
            Assert.Contains("SkillDefinitionLookup.ListWithSource()", body);          // 无参列 id（S4：入池顺序 + 来源标注）
            Assert.Contains("SkillDefinitionLookup.FindWithSource(id, out fromBuiltin)", body); // 单条：统一定义回查 + 来源
            Assert.DoesNotContain("SkillForgeLibraryStore.", body);                    // S4：探针零直查用户库
            Assert.Contains("SkillDefV3Json.Serialize(def)", body);           // JSON 全文
            Assert.Contains("dd: skilldef id=\" + id + \" found=1 bytes=\"", body);
            Assert.Contains(" src=\" + (fromBuiltin ? \"builtin\" : \"user\")", body);  // S4：来源标注（行尾追加，不破前缀）
            Assert.Contains("dd: skilldef: id=\" + id + \" not found\"", body);   // 未知 id 显式
            Assert.Contains("dd: json| ", body);
            Assert.Contains("SkillDefProbeFormat.Flatten(def)", body);        // 展平口径在 Core（值锁在上面）
        }

        [Fact]
        public void SourceLock_AffixStatProbe_UsesRuntimeRollSingleSource_AndNoWorldChanges()
        {
            string console = StripComments(ReadSource("src", "ConsoleCommands.cs"));
            string body = ExtractMethodBody(console, "private static void DdAffixStat(Terminal.ConsoleEventArgs args)");
            Assert.Contains("Affix.Roll(year, elite).Count", body);           // 生成期同一份掷点函数（cfg 四键已绑）
            Assert.Contains("dd: affixstat year=", body);
            Assert.Contains("\" elite=\"", body);
            Assert.Contains("\" n=\"", body);
            Assert.Contains("dd: affixstat samples=", body);
            Assert.Contains("ProbeFormatRules.AffixStatSummary(counts)", body);      // 收敛签名：不再丢三个 out
            Assert.Contains("stat.Text", body);                                      // 返回值真被使用（不是半死签名）
            Assert.Contains("ProbeFormatRules.AffixStatSamples(counts)", body);
            Assert.Contains("dd: 用法 dd_affixstat <year> <n> [elite]", body);
            // 采样类探针不得构造/销毁世界实体（与 dd_testyear/dd_yearstat 同范式：零世界改动）
            Assert.DoesNotContain("Instantiate", body);
            Assert.DoesNotContain("ZNetScene", body);
            Assert.DoesNotContain("Destroy", body);
        }


        [Fact]
        public void SourceLock_SkillSystemWiring_RecordsToggleExitReasonsOnEveryChain()
        {
            string system = StripComments(ReadSource("src", "SkillSystem.cs"));
            // 手动关（唯一退 CD 路径）
            string off = ExtractMethodBody(system, "private static bool TryHandleToggleOff(");
            Assert.Contains("SkillToggleRuntime.NoteExit(ownerId, skillId, SkillToggleExitReason.Manual, now);", off);
            // 强制关（Expired/Exhausted/Death/SoulChanged/DefinitionGone 五因共用这一处）
            string force = ExtractMethodBody(system, "private static void ForceExitToggle(Player player, SoulState soul, string skillId, SkillToggleExitReason reason)");
            Assert.Contains("SkillToggleRuntime.NoteExit(player.GetInstanceID(), skillId, reason, Time.time);", force);
            // 三条清场链：两条定义链 = DefinitionGone，退世界 = WorldExit（原因不得混）。
            // 形态是「先 NoteAllActiveExits 记账，再原样 ClearAll()」——既有源码锁按 ClearAll() 字面量与
            // 出现次数（3 处）钉住清场链，故本波**不改那三条语句**，只在它们前面加一行只读记录。
            Assert.Equal(2, CountOf(system, "SkillToggleRuntime.NoteAllActiveExits(SkillToggleExitReason.DefinitionGone, Time.time);"));
            Assert.Equal(1, CountOf(system, "SkillToggleRuntime.NoteAllActiveExits(SkillToggleExitReason.WorldExit, Time.time);"));
            Assert.Equal(3, CountOf(system, "SkillToggleRuntime.ClearAll();"));      // 清场语句与计数原样保留
            int recordAt = system.IndexOf("SkillToggleRuntime.NoteAllActiveExits(SkillToggleExitReason.WorldExit, Time.time);", StringComparison.Ordinal);
            int clearAt = system.IndexOf("SkillToggleRuntime.ClearAll();", recordAt, StringComparison.Ordinal);
            Assert.True(recordAt > 0 && clearAt > recordAt, "退世界链必须先记录原因再清表（顺序反了就读不到原因）");
            // 退世界复位施放记录（防跨档残留）
            Assert.Contains("SkillCastProbeRuntime.Reset();", system);
            // 本波禁改日志级别：强制关闭仍是 LogDebug（装包 LogLevels 不含 Debug ⇒ 不靠它做判据）
            Assert.Contains("DouluoPlugin.Log.LogDebug(\"[Toggle] 强制关闭 \"", system);
        }

        [Fact]
        public void SourceLock_FailureFeedback_ExposesRawAndReportedReasons()
        {
            // 宿主工程不被 tests 引用（只引用 Core）⇒ 这两条只读出口只能用源码锁钉住
            string feedback = StripComments(ReadSource("src", "SkillCastFailureFeedback.cs"));
            Assert.Contains("public static SkillCastFailure LastReportedReason { get { return s_lastReason; } }", feedback);
            Assert.Contains("public static bool HasLastReport { get { return s_hasLast; } }", feedback);
            Assert.Contains("public static SkillCastFailure LastReportRawReason { get { return s_lastRawReason; } }", feedback);
            Assert.Contains("public static bool HasLastReportRaw { get { return s_hasRawReason; } }", feedback);
            string report = ExtractMethodBody(feedback, "public static bool Report(");
            int serial = report.IndexOf("ReportSerial++;", StringComparison.Ordinal);
            int raw = report.IndexOf("s_lastRawReason = reason;", StringComparison.Ordinal);
            Assert.True(serial >= 0 && raw > serial, "前节流原因必须紧随 ReportSerial++（连点被节流时仍能读到原因）");
            Assert.Equal(1, CountOf(report, "DouluoPlugin.ShowMsg("));      // 包办口径不变：仍是一次 ShowMsg
        }

        // ============================================================================================
        // 辅助：最小定义 / 计划编译（与 SkillSegmentPlanTests 同范式）
        // ============================================================================================

        private static SkillDefV3 MainDef(string skillId)
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = skillId,
                WuhunId = "W01",
                School = "强攻",
                Name = "探针测试技",
                Enabled = true,
                Targeting = SkillTargeting.Self,
                Delivery = SkillDelivery.Instant,
                Cd = 5f,
                CostSpirit = 10f,
                DefVersion = 3,
            };
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });
            return def;
        }

        private static SkillPrimitivePlan Compile(SkillDefV3 def)
        {
            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillDefV3Migrator.TryCompile(def, out plan, out error), error);
            Assert.NotNull(plan);
            return plan;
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

        private static string ExtractMethodBody(string text, string signature)
        {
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
    }
}
