using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// J 片「调试桥 · 伤害对照」测试：两件事的**行为锁 + 源码锁**。
    ///
    /// 背景（端内已实测）：`goto` / `tp` 被本地服务器（同进程 server:true）的位置权威挡掉——回显报成功，
    /// `dd_pos` 坐标一动不动，于是「附体增伤只在空手生效」这类判据做不成**同距离对照**。
    /// ① `dd_approach`（作弊命令，移动玩家）与 `dd_dummydist`（只读，读靶距）；
    /// ② `dev/install-local.ps1` 漏同步内置技能库 —— 缺 `Data/skill_baseline_v4.json` 时宿主降级成空库，
    ///    而 19 个武魂的 CSV 行已退役 ⇒ 装出来的包「一个技能都没有」。
    ///
    /// 分工（红线 7：存在性锁 != 行为锁）：
    ///  · 行为锁：<see cref="DdProbeRules"/> 的距离夹取真值表 / 解析拒绝面 / 三行回显文本逐字；
    ///  · 源码锁：宿主注册与接线（Unity 侧 ConsoleCommands 无法离线构造）、装机脚本的 LIB 入册与指纹口径。
    ///
    /// 测试局限（如实登记）：坐标/吸附/传送真值只能在端内读（`dd_approach 3` 后 `dd_pos` 应前移约 3m），
    /// 本文件证明的是「夹取边界与文本口径正确 + 接线没被改坏」。
    /// </summary>
    public sealed class DdProbeRulesTests
    {
        // ============================================================================================
        // 一、ClampApproach 真值表（缺省 / 负数 / 0 / 边界 20 / 超界 / 无穷）
        // ============================================================================================

        [Fact]
        public void ApproachConstants_AreLocked()
        {
            // 缺省 1.5 / 区间 [0, 20]：改这几个数 = 改端内操作习惯（也改回显），必须同步改本锁
            Assert.Equal(1.5f, DdProbeRules.ApproachDefaultMeters);
            Assert.Equal(0f, DdProbeRules.ApproachMinMeters);
            Assert.Equal(20f, DdProbeRules.ApproachMaxMeters);
        }

        [Theory]
        [InlineData(1.5f, 1.5f)]      // 缺省值本身（dd_approach 不带参数走的就是这条）
        [InlineData(3.5f, 3.5f)]      // 区间内原样（不做四舍五入，保留玩家给的精度）
        [InlineData(0f, 0f)]          // 下边界（原地吸附一次地面）
        [InlineData(20f, 20f)]        // 上边界**含**（20 必须照走，别把上界排成开区间）
        [InlineData(20.001f, 20f)]    // 刚越上界
        [InlineData(500f, 20f)]       // 远越上界（不是传送器）
        [InlineData(-3f, 0f)]         // 负数 ⇒ 夹到 0（不是「倒着走 3 米」）
        [InlineData(-0.001f, 0f)]     // 刚越下界
        [InlineData(float.PositiveInfinity, 20f)]   // +∞ ⇒ 上界（比较式自然夹住）
        [InlineData(float.NegativeInfinity, 0f)]    // -∞ ⇒ 下界
        public void ClampApproach_TruthTable(float requested, float expected)
        {
            Assert.Equal(expected, DdProbeRules.ClampApproach(requested));
        }

        [Fact]
        public void ClampApproach_NaN_FallsBackToDefault()
        {
            // NaN 绝不能进坐标运算（Vector3 一旦 NaN，玩家坐标会整条变 NaN 并写回 ZDO）⇒ 回落到缺省距离
            Assert.Equal(DdProbeRules.ApproachDefaultMeters, DdProbeRules.ClampApproach(float.NaN));
        }

        // ============================================================================================
        // 二、参数解析：接受什么 / 拒绝什么（拒绝面 = 命令回「这不是数字」，绝不猜距离动玩家）
        // ============================================================================================

        [Theory]
        [InlineData("3.5", 3.5f)]     // 小数点恒为 `.`（InvariantCulture；zh-CN 区域不会读成 35）
        [InlineData(" 3.5 ", 3.5f)]   // 前后空白容忍
        [InlineData("0", 0f)]
        [InlineData("-2", -2f)]       // 负数**解析成功**（越界由 ClampApproach 兜 ⇒ 回一句「已夹到 0」）
        [InlineData("1e1", 10f)]      // 指数记法（NumberStyles.Float 允许）
        public void TryParseApproachMeters_AcceptsNumbers(string raw, float expected)
        {
            float meters;
            Assert.True(DdProbeRules.TryParseApproachMeters(raw, out meters));
            Assert.Equal(expected, meters);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("abc")]
        [InlineData("3,5")]           // 逗号小数**不认**（认了会让 "3,5" 变成 3.5 或 35，两种都错）
        [InlineData("1.5m")]
        [InlineData("NaN")]           // 非有限值一律当「不是数字」
        [InlineData("Infinity")]
        public void TryParseApproachMeters_RejectsNonNumbers(string raw)
        {
            float meters;
            Assert.False(DdProbeRules.TryParseApproachMeters(raw, out meters));
        }

        // ============================================================================================
        // 三、越界提示：区间内不刷提示，越界必须写清「请求值 → 实际值 + 允许区间」
        // ============================================================================================

        [Fact]
        public void ApproachClampNotice_IsSilentInsideRange()
        {
            Assert.Null(DdProbeRules.ApproachClampNotice(3.5f, DdProbeRules.ClampApproach(3.5f)));
            Assert.Null(DdProbeRules.ApproachClampNotice(20f, DdProbeRules.ClampApproach(20f)));
            Assert.Null(DdProbeRules.ApproachClampNotice(0f, DdProbeRules.ClampApproach(0f)));
            // 只差浮点尾数（显示上都是两位小数同一值）⇒ 不提示，避免每发都刷一行噪声
            Assert.Null(DdProbeRules.ApproachClampNotice(3.50001f, 3.5f));
            // NaN 请求值本身没有可读请求值 ⇒ 不提示（解析层已拒，这里只是不炸）
            Assert.Null(DdProbeRules.ApproachClampNotice(float.NaN, 1.5f));
        }

        [Fact]
        public void ApproachClampNotice_ShowsRequestedClampedAndRange()
        {
            Assert.Equal("dd: approach meters=50.00 越界，已夹到 20.00（允许 0..20）",
                DdProbeRules.ApproachClampNotice(50f, DdProbeRules.ClampApproach(50f)));
            Assert.Equal("dd: approach meters=-3.00 越界，已夹到 0.00（允许 0..20）",
                DdProbeRules.ApproachClampNotice(-3f, DdProbeRules.ClampApproach(-3f)));
        }

        // ============================================================================================
        // 四、dd_approach 的两行回显（移动前 / 目标点）：逐字锁，端内可 grep 断言
        // ============================================================================================

        [Fact]
        public void ApproachFromLine_ExactTokens()
        {
            Assert.Equal("dd: approach from 12.50,5.00,-3.25", DdProbeRules.ApproachFromLine(12.5f, 5f, -3.25f));
        }

        [Fact]
        public void ApproachTargetLine_ExactTokens()
        {
            // 受理且在途（distant 传送的常态：这一帧 transform 还没动，落地在 UpdateTeleport 后续帧）
            Assert.Equal("dd: approach target 13.00,6.50,-3.25 dist=1.50 ok=1 pending=1",
                DdProbeRules.ApproachTargetLine(13f, 6.5f, -3.25f, 1.5f, true, true));
            // 被原版拒（在途残留 / 2s 传送冷却）：ok=0 pending=0 ⇒ 端内该等一秒重试，而不是以为「移动没生效」
            Assert.Equal("dd: approach target 13.00,6.50,-3.25 dist=20.00 ok=0 pending=0",
                DdProbeRules.ApproachTargetLine(13f, 6.5f, -3.25f, 20f, false, false));
        }

        [Fact]
        public void ApproachTargetLine_OkWithoutPending_IsExpressedHonestly()
        {
            // 非 distant（原地）路径若将来接进来：受理但已落位 ⇒ ok=1 pending=0，两个字段不合并
            Assert.EndsWith(" ok=1 pending=0", DdProbeRules.ApproachTargetLine(0f, 0f, 0f, 0f, true, false));
        }

        // ============================================================================================
        // 四·续、dd_tp 的三坐标解析 + 两行回显（回归起点稳健化 B）
        // ============================================================================================

        [Theory]
        [InlineData("-65.56", "33.24", "11.41", -65.56f, 33.24f, 11.41f)]
        [InlineData("0", "0", "0", 0f, 0f, 0f)]
        [InlineData("-1.5", "100.25", "-3", -1.5f, 100.25f, -3f)]
        public void TryParseTpCoords_AcceptsThreeNumbers(string xRaw, string yRaw, string zRaw, float x, float y, float z)
        {
            Assert.True(DdProbeRules.TryParseTpCoords(xRaw, yRaw, zRaw, out float px, out float py, out float pz));
            Assert.Equal(x, px);
            Assert.Equal(y, py);
            Assert.Equal(z, pz);
        }

        [Theory]
        [InlineData("", "33.24", "11.41")]
        [InlineData("-65.56", "", "11.41")]
        [InlineData("-65.56", "33.24", "")]
        [InlineData("abc", "33.24", "11.41")]
        [InlineData("NaN", "33.24", "11.41")]
        [InlineData("Infinity", "33.24", "11.41")]
        public void TryParseTpCoords_RejectsBadInput(string xRaw, string yRaw, string zRaw)
        {
            Assert.False(DdProbeRules.TryParseTpCoords(xRaw, yRaw, zRaw, out _, out _, out _));
        }

        [Fact]
        public void TpFromLine_ExactTokens()
        {
            Assert.Equal("dd: tp from -65.56,33.24,11.41", DdProbeRules.TpFromLine(-65.56f, 33.24f, 11.41f));
        }

        [Fact]
        public void TpTargetLine_ExactTokens()
        {
            Assert.Equal("dd: tp target -65.56,33.24,11.41 ok=1 pending=1",
                DdProbeRules.TpTargetLine(-65.56f, 33.24f, 11.41f, true, true));
            Assert.Equal("dd: tp target -65.56,33.24,11.41 ok=0 pending=0",
                DdProbeRules.TpTargetLine(-65.56f, 33.24f, 11.41f, false, false));
        }

        // ============================================================================================
        // 五、dd_dummydist 的回显（水平距离 / 高度差 / 靶血）
        // ============================================================================================

        [Fact]
        public void DummyDistanceLine_NoDummy_UsesSameTokenAsDummyHp()
        {
            Assert.Equal("dd: dummy=none", DdProbeRules.DummyDistanceLine(false, 0f, 0f, 0f, 0f));
        }

        [Fact]
        public void DummyDistanceLine_ExactTokens()
        {
            Assert.Equal("dd: dummy dist=4.00 hdist=1.50 hp=500.0/500.0",
                DdProbeRules.DummyDistanceLine(true, 4f, 1.5f, 500f, 500f));
            // 两位小数必须四舍五入到两位（4.567 → 4.57），不是截断
            Assert.Equal("dd: dummy dist=4.57 hdist=0.00 hp=12.5/100.0",
                DdProbeRules.DummyDistanceLine(true, 4.567f, 0f, 12.5f, 100f));
        }

        // ============================================================================================
        // 六、宿主接线锁：注册类别 / 传送通路 / 单源委托 / 零 catch / 不碰 dd_dummyhp 口径
        // ============================================================================================

        [Fact]
        public void Host_ApproachIsAdminCheat_DummyDistIsReadOnly()
        {
            string console = RawSource("src", "ConsoleCommands.cs");

            // dd_approach 会移动玩家 ⇒ 必须走 RegisterAdminCheat 的作弊门禁（只读口不许有副作用）
            Assert.Contains("RegisterAdminCheat(\"dd_approach\", ", console);
            Assert.DoesNotContain("RegisterReadOnly(\"dd_approach\"", console);
            // dd_dummydist 纯只读 ⇒ 必须登记成 RegisterReadOnly（作弊门禁会让端内判据不可复现）
            Assert.Contains("RegisterReadOnly(\"dd_dummydist\", ", console);
            Assert.DoesNotContain("RegisterAdminCheat(\"dd_dummydist\"", console);
        }

        [Fact]
        public void Host_TpIsAdminCheat_AndUsesVanillaTeleportToDistantFalse()
        {
            string console = RawSource("src", "ConsoleCommands.cs");

            // dd_tp 会移动玩家 ⇒ 必须走 RegisterAdminCheat 的作弊门禁（只读口不许有副作用）
            Assert.Contains("RegisterAdminCheat(\"dd_tp\", ", console);
            Assert.DoesNotContain("RegisterReadOnly(\"dd_tp\"", console);

            string body = SourceLockKit.ExtractMethodBody(console, "private static void DdTp(Terminal.ConsoleEventArgs args)");
            Assert.Contains("Player.m_localPlayer", body);
            // 位移通路必须是原版 Player.TeleportTo，且 distant=false（不进入 8s distant 态）
            Assert.Contains("p.TeleportTo(", body);
            Assert.Contains("p.TeleportTo(target, p.transform.rotation, false)", body);
            // 三坐标解析 / 两行回显 全部单源在 Core（禁在宿主再写一份边界）
            Assert.Contains("DdProbeRules.TryParseTpCoords(", body);
            Assert.Contains("DdProbeRules.TpFromLine(", body);
            Assert.Contains("DdProbeRules.TpTargetLine(", body);
            // Gate b 双棘轮：新增命令零 catch（静默吞异常不可接受）
            Assert.DoesNotContain("catch", body);
        }

        [Fact]
        public void Host_ApproachUsesVanillaTeleportTo_AndDelegatesAllRulesToCore()
        {
            string body = SourceLockKit.ExtractMethodBody(
                RawSource("src", "ConsoleCommands.cs"),
                "private static void DdApproach(Terminal.ConsoleEventArgs args)");

            // 只对本地玩家生效（本地玩家是位置权威；别人由服务器说了算，这里不碰）
            Assert.Contains("Player.m_localPlayer", body);
            // 位移通路必须是原版 Player.TeleportTo（goto/tp 走不通的原因正是它绕开了本地权威）
            Assert.Contains("p.TeleportTo(", body);
            // 距离解析 / 夹取 / 两行回显 全部单源在 Core（禁在宿主再写一份边界）
            Assert.Contains("DdProbeRules.TryParseApproachMeters(", body);
            Assert.Contains("DdProbeRules.ClampApproach(", body);
            Assert.Contains("DdProbeRules.ApproachClampNotice(", body);
            Assert.Contains("DdProbeRules.ApproachFromLine(", body);
            Assert.Contains("DdProbeRules.ApproachTargetLine(", body);
            Assert.DoesNotContain("1.5f", body);   // 缺省距离不许在宿主硬编码（改 Core 常量要能一处生效）
            // 地面吸附三级：四层射线 → ZoneSystem.GetGroundHeight → 保持原 y
            Assert.Contains("LayerMask.GetMask(\"terrain\", \"static_solid\", \"piece\", \"Default\")", body);
            Assert.Contains("Physics.Raycast(", body);
            Assert.Contains("ZoneSystem.instance.GetGroundHeight(", body);
            // Gate b 双棘轮：新增命令零 catch（静默吞异常不可接受）
            Assert.DoesNotContain("catch", body);
        }

        [Fact]
        public void Host_DummyDistReadsOnly_AndDelegatesFormattingToCore()
        {
            string body = SourceLockKit.ExtractMethodBody(
                RawSource("src", "ConsoleCommands.cs"),
                "private static void DdDummyDist(Terminal.ConsoleEventArgs args)");

            Assert.Contains("s_testDummy", body);
            Assert.Contains("DdProbeRules.DummyDistanceLine(", body);
            // 只读：不改靶血、不销毁、不传送、不写任何状态
            Assert.DoesNotContain("SetHealth", body);
            Assert.DoesNotContain("SetMaxHealth", body);
            Assert.DoesNotContain("Destroy", body);
            Assert.DoesNotContain("TeleportTo", body);
            Assert.DoesNotContain("catch", body);
        }

        [Fact]
        public void Host_DummyHpOutputFormatIsUntouched()
        {
            // 硬约束：dd_dummyhp 的字段序列被 dev/regression.ps1（hp=…/…）与 ProbeWaveB 锁定，J 片不许顺手改
            string body = SourceLockKit.ExtractMethodBody(
                RawSource("src", "ConsoleCommands.cs"),
                "private static void DdDummyHp(Terminal.ConsoleEventArgs args)");
            Assert.Contains("\"dd: dummy hp=\"", body);
            Assert.Contains("\" dead=\"", body);
            Assert.Contains("\" atkSlow=\"", body);
            Assert.Contains("\" animSpeed=\"", body);
            Assert.Contains("\" stunned=\"", body);
            Assert.Contains("\" stunLeft=\"", body);
            Assert.Contains("\"dd: dummy=none\"", body);
        }

        // ============================================================================================
        // 七、dev/install-local.ps1：内置技能库入册 + 四表解析不得误删
        // ============================================================================================

        [Fact]
        public void InstallLocal_ParsesBuiltinLibraryFilesFromCatalog()
        {
            string ps1 = ReadSource("dev", "install-local.ps1");

            Assert.Contains("function Get-BuiltinLibraryFiles", ps1);
            Assert.Contains(@"'BuiltinLibraryFiles\s*=\s*\{(?<body>[^}]*)\}'", ps1);
            Assert.Contains("$builtinLibraryFiles = Get-BuiltinLibraryFiles", ps1);
            // 与四表同一份真源（src\Core\CoreTableCatalog.cs），禁止手写文件名
            Assert.Equal(2, CountOf(ps1, @"Join-Path $root 'src\Core\CoreTableCatalog.cs'"));
        }

        [Fact]
        public void InstallLocal_BuiltinLibraryParseFailureOrEmpty_Throws()
        {
            string ps1 = ReadSource("dev", "install-local.ps1");
            int start = ps1.IndexOf("function Get-BuiltinLibraryFiles", StringComparison.Ordinal);
            Assert.True(start >= 0, "找不到 Get-BuiltinLibraryFiles");
            int end = ps1.IndexOf("Write-Output '### dev", start, StringComparison.Ordinal);
            Assert.True(end > start, "找不到函数结束边界");
            string fn = ps1.Substring(start, end - start);
            // 解析失败 / 结果为空 都要抛（与四表同等级：缺清单不能被静默当成「没有内置库」）
            Assert.Contains("throw", fn);
            Assert.True(CountOf(fn, "throw ") >= 2, "Get-BuiltinLibraryFiles 必须对「缺真源/解析失败/结果为空」至少三处抛错");
            Assert.Contains("$names.Count -lt 1", fn);
        }

        [Fact]
        public void InstallLocal_BuiltinLibraryIsSyncedAsRequiredLibEntry()
        {
            string ps1 = ReadSource("dev", "install-local.ps1");

            // Kind=LIB + Data/ 前缀 + 必装：漏任何一项都会重演「插件目录没有内置库 ⇒ 端内零技能」
            Assert.Contains(
                "$syncEntries.Add([pscustomobject]@{ Kind = 'LIB'; Relative = ('Data/' + $lib); Source = $src; Required = $true }) | Out-Null",
                ps1);
            // 入册必须发生在「data\ 下未纳入同步的文件」告警之前（否则它仍会被当未同步文件告警）
            Assert.True(ps1.IndexOf("Kind = 'LIB'", StringComparison.Ordinal) < ps1.IndexOf("$knownRel = @{}", StringComparison.Ordinal),
                "内置库入册必须早于 $knownRel 收集，否则仍落进「未纳入同步」告警");
        }

        [Fact]
        public void InstallLocal_FingerprintLoopCoversBuiltinLibrary()
        {
            string ps1 = ReadSource("dev", "install-local.ps1");

            // 指纹核对与四表同一趟（OK/MISMATCH + 计入 $mismatch）
            Assert.Contains("foreach ($table in ($coreTables + $builtinLibraryFiles)) {", ps1);
            Assert.Contains("$srcHash = Get-Sha256 (Join-Path $dataSrcDir $table)", ps1);
            Assert.Contains("$dstHash = Get-Sha256 (Join-Path $pluginDataDir $table)", ps1);
            Assert.Contains("$mismatch += $rel", ps1);
            // 统计口径也要能看见它（报告里一眼确认内置库被算进去）
            Assert.Contains("内置技能库: {0} 个（{1}）", ps1);
        }

        [Fact]
        public void InstallLocal_FourTableParsingStillPresent()
        {
            string ps1 = ReadSource("dev", "install-local.ps1");

            // 防误删：四表唯一真源解析与「恰 4 张」硬校原样保留（J 片只加内置库，不动四表口径）
            Assert.Contains("function Get-CoreTableFiles", ps1);
            Assert.Contains(@"'CoreTableFiles\s*=\s*\{(?<body>[^}]*)\}'", ps1);
            Assert.Contains("$coreTables = Get-CoreTableFiles", ps1);
            Assert.Contains("$names.Count -ne 4", ps1);
            Assert.Contains("Kind = 'CSV'", ps1);
        }

        // ============================================================================================
        // 工具
        // ============================================================================================

        private static int CountOf(string text, string token)
        {
            int count = 0;
            int index = 0;
            while (true)
            {
                index = text.IndexOf(token, index, StringComparison.Ordinal);
                if (index < 0) return count;
                count++;
                index += token.Length;
            }
        }

        private static string ReadSource(params string[] parts)
        {
            return RawSource(parts);
        }

        private static string RawSource(params string[] parts)
        {
            string path = Path.Combine(RepoRoot(), Path.Combine(parts));
            Assert.True(File.Exists(path), "找不到源文件：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        // 单测运行目录被重定向到 E:\tools\dotnet-home\test-bin，无法靠 cwd 找仓库；
        // 用 [CallerFilePath] 在编译期把本文件绝对路径烘进来，再回退一级拿到仓库根（仅离线门禁用）。
        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
