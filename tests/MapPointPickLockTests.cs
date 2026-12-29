using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// M8 S07 重定位波片 1（m8-s07-meteor）地图选点入口源码锁（纯源码锁，不引 Unity/BepInEx）。
    ///
    /// 为什么需要锁：`src/MapPointPickRuntime.cs` 是宿主层（不在测试编译单元里，测试项目只引用 Core），
    /// 行为跑不到 xUnit；但下面几条**写错了就会真的伤到玩家**，必须离线钉住：
    /// 1) 中键 Postfix 必须 Postfix 且永不跳过原版（不许变 Prefix 返回 false 吞掉原版 SendPing）；
    /// 2) 三重守卫 `IsArmed → Minimap.IsOpen() → Minimap.InTextInput()` 齐且**顺序**不许乱
    ///    （先判武装再判地图开：未武装时连 Minimap 静态调用都不该走）；
    /// 3) 武装超时 30s 与「读属性即结算」不许丢（丢了 = 玩家点一次选点，之后每次中键都改落点）；
    /// 4) `dd_mappoint` 不许在 `ConsoleCommands.cs` 里加 try/catch（Gate b 棘轮 12>11 已红，再加必红）；
    /// 5) `SkillTargetProvider.MapPoint` 只读（Get 无 Set），写入仍然只走 `SetMapPoint` 单一入口。
    ///
    /// 断言前统一先剔注释（仓库既有教训：注释里写着同样的字样会误命中）。
    /// </summary>
    public sealed class MapPointPickLockTests
    {
        private const string RuntimeFile = "MapPointPickRuntime.cs";
        private const string CommandsFile = "ConsoleCommands.cs";

        // ---------- 1. 中键 Postfix：void、零形参、Postfix（不许 Prefix 吞原版） ----------

        [Fact]
        public void MiddleClick_PostfixSignature_NeverSkipsVanilla()
        {
            string src = StripComments(ReadSource("src", RuntimeFile));

            // 零形参：不引 UIInputHandler 类型（在 Utils 程序集，宿主层不必为此加引用）
            Assert.Contains("private static void OnMapMiddleClickPostfix()", src);

            string body = ExtractMethodBody(src, "private static void OnMapMiddleClickPostfix()");
            Assert.NotEmpty(body);

            // Postfix 不可能阻断原版（无返回值）；出现 return false 说明被人改成了 Prefix 语义
            Assert.DoesNotContain("return false", body);
            Assert.DoesNotContain("Prefix", body);

            // 挂接点必须是 postfix 参数
            Assert.Contains("harmony.Patch(middleClick, postfix: postfix);", src);
            Assert.DoesNotContain("prefix:", src);
        }

        // ---------- 2. 三重守卫齐 + 顺序（未武装 → 地图没开 → 文本输入） ----------

        [Fact]
        public void MiddleClick_Guards_InOrder()
        {
            string src = StripComments(ReadSource("src", RuntimeFile));
            string body = ExtractMethodBody(src, "private static void OnMapMiddleClickPostfix()");

            const string guardArm = "if (!IsArmed) return;";
            const string guardOpen = "if (!Minimap.IsOpen()) return;";
            const string guardText = "if (Minimap.InTextInput()) return;";

            int iArm = body.IndexOf(guardArm, StringComparison.Ordinal);
            int iOpen = body.IndexOf(guardOpen, StringComparison.Ordinal);
            int iText = body.IndexOf(guardText, StringComparison.Ordinal);

            Assert.True(iArm >= 0, "缺少武装守卫：未武装时中键必须零副作用");
            Assert.True(iOpen >= 0, "缺少大地图守卫：地图没开时不该改落点");
            Assert.True(iText >= 0, "缺少文本输入守卫：地图命名输入框里中键不该改落点");

            // 顺序：武装 → 地图开 → 非文本输入（反过来会让未武装的日常中键也去查 Minimap 静态态）
            Assert.True(iArm < iOpen, "守卫顺序错：IsArmed 必须最先判");
            Assert.True(iOpen < iText, "守卫顺序错：IsOpen 必须在 InTextInput 之前");

            // 守卫全部在写完落点之前：SetMapPoint 只在三条守卫之后出现
            int iWrite = body.IndexOf("SkillTargetProvider.SetMapPoint(", StringComparison.Ordinal);
            Assert.True(iWrite > iText, "SetMapPoint 必须在三重守卫之后");
        }

        // ---------- 3. 武装态：30s 超时 + 读属性即结算 ----------

        [Fact]
        public void ArmedMode_ThirtySecondTimeout_SettledOnRead()
        {
            string src = StripComments(ReadSource("src", RuntimeFile));

            Assert.Contains("public const float ArmTimeoutSeconds = 30f;", src);

            string getter = ExtractMethodBody(src, "public static bool IsArmed");
            Assert.NotEmpty(getter);
            Assert.Contains("Time.time - s_armedAt <= ArmTimeoutSeconds", getter);
            // 超时必须**自动置 false**（不能只返回 false 却留着 s_armed = true 的脏状态）
            Assert.Contains("s_armed = false;", getter);

            // 显式解除与施放消费都在
            Assert.Contains("public static void Disarm()", src);
            string consume = ExtractMethodBody(src, "public static bool TryConsumeOnCast()");
            Assert.NotEmpty(consume);
            Assert.Contains("s_armed = false;", consume);
            Assert.Contains("SkillTargetProvider.HasMapPoint", consume);
        }

        // ---------- 4. 反射自检 + 幂等 + 失败只降级 ----------

        [Fact]
        public void Install_SelfChecksAndDegradesWithoutThrowing()
        {
            string src = StripComments(ReadSource("src", RuntimeFile));

            string install = ExtractMethodBody(src, "public static void Install(Harmony harmony)");
            Assert.NotEmpty(install);

            // 幂等（重复 Install 不重复挂补丁）
            Assert.Contains("if (harmony == null || s_installed) return;", install);
            // 按名取原版方法，不写死 UIInputHandler 形参类型
            Assert.Contains("AccessTools.Method(typeof(Minimap), \"OnMapMiddleClick\")", install);
            // 坐标换算自检
            Assert.Contains("\"ScreenToWorldPoint\"", src);
            Assert.Contains("typeof(Vector3)", src);
            // 失败路径只 LogWarning，不许 throw
            Assert.DoesNotContain("throw ", install);
            Assert.Contains("LogWarning", install);

            // 自己手动挂（不在类上加 [HarmonyPatch]），否则会被 DouluoDalu.cs 的自动扫描多挂一次
            Assert.DoesNotContain("[HarmonyPatch", src);
        }

        [Fact]
        public void Install_IsWiredFromPluginStartup()
        {
            string plugin = StripComments(ReadSource("src", "DouluoDalu.cs"));
            Assert.Contains("MapPointPickRuntime.Install(harmony)", plugin);
            // 接线必须自带失败降级（单补丁失败不影响整个 mod 启动）
            Assert.Contains("MapPointPickRuntime install failed", plugin);
            // 与 MenuInputPatches 同一安装区（都在 Harmony 初始化之后）
            Assert.True(plugin.IndexOf("MapPointPickRuntime.Install(harmony)", StringComparison.Ordinal)
                > plugin.IndexOf("new Harmony(Guid)", StringComparison.Ordinal),
                "MapPointPickRuntime.Install 必须在 harmony 实例创建之后");
        }

        // ---------- 5. dd_mappoint：注册 + 无 try/catch（Gate b 棘轮）+ 只读回显 ----------

        [Fact]
        public void DdMapPoint_RegisteredAsAdminCheat_WithoutTryCatch()
        {
            string src = StripComments(ReadSource("src", CommandsFile));

            Assert.Contains("RegisterAdminCheat(\"dd_mappoint\"", src);

            string body = ExtractMethodBody(src, "private static void DdMapPoint(Terminal.ConsoleEventArgs args)");
            Assert.NotEmpty(body);

            // Gate b 棘轮（ConsoleCommands.cs 12>11 既有红）：本条命令一律不加 try/catch
            Assert.DoesNotContain("try", body);
            Assert.DoesNotContain("catch", body);

            // 两条写入路径：坐标设点 + 命令清点；无参走只读回显
            Assert.Contains("SkillTargetProvider.SetMapPoint(new Vector3(x, 0f, z))", body);
            Assert.Contains("SkillTargetProvider.SetMapPoint(null)", body);
            Assert.Contains("SkillTargetProvider.MapPoint", body);
            Assert.Contains("MapPointPickRuntime.Arm()", body);

            // 失败路径照既有 dd 命令的 Console 输出方式（t.AddString），不许 Console.instance 另起一套
            Assert.Contains("t.AddString(", body);
        }

        // ---------- 6. SkillTargetProvider：回显只读，写入仍只有一个入口 ----------

        [Fact]
        public void SkillTargetProvider_MapPointIsReadOnly_SingleWriteEntry()
        {
            string src = StripComments(ReadSource("src", "SkillTargetProvider.cs"));

            // 只读回显：get 有、set 无
            Assert.Contains("public static Vector3? MapPoint { get { return s_mapPoint; } }", src);
            Assert.DoesNotContain("MapPoint { set", src);

            // 写入仍然只走 SetMapPoint / ResetMapPoint 两处（唯一写入口不因本片新增读取口而扩散）
            Assert.Equal(2, CountOf(src, "s_mapPoint = "));
            Assert.Contains("public static void SetMapPoint(Vector3? point)", src);
            Assert.Contains("public static void ResetMapPoint()", src);
        }

        // ---------- 公共 helper（与 HudBarAlignLockTests 同款：剔注释 + 花括号配平切方法体） ----------

        private static int CountOf(string text, string needle)
        {
            int count = 0, i = 0;
            while ((i = text.IndexOf(needle, i, StringComparison.Ordinal)) >= 0)
            {
                count++;
                i += needle.Length;
            }
            return count;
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

        /// <summary>剔注释单源委托（tests/SourceLockKit.cs）：注释不进断言靶面，字符串/char 字面量原文保留。</summary>
        private static string StripComments(string text)
        {
            return SourceLockKit.StripComments(text);
        }

        /// <summary>按花括号配平切方法体；签名不存在或花括号不闭合时显式失败（不静默返回空串）。迁移后委托 tests/SourceLockKit.cs 单源（跳过字符串/注释/char 字面量里的花括号）。</summary>
        private static string ExtractMethodBody(string text, string signature)
        {
            return SourceLockKit.ExtractMethodBody(text, signature);
        }
    }
}
