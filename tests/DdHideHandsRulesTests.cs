using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// K 片「隐藏手持槽」测试：`dd_hidehands` 的**行为锁 + 源码锁**。
    ///
    /// 背景（ilspy 反编译已核）：原版在「上工作台 / 上床 / 游泳 / 进食」时调用
    /// `Humanoid.HideHandItems`（:1938）把两手持物搬进 `m_hiddenRightItem` / `m_hiddenLeftItem` 并清空手持槽，
    /// 离开时由 `ShowHandItems`（:1965，**protected**）搬回来。留包波 C 片施法门与 G 片 HUD 的「手持」判据
    /// 刻意**含隐藏槽**（`SkillSystem.IsHoldingSoulboundHandItem` 逐槽引用比较，不用 `GetCurrentWeapon`），
    /// 所以端内要验收「隐藏槽不瞬灰、不误拒施法」，就必须能精确复现那一刻——这是本命令存在的唯一理由。
    ///
    /// 分工（红线 7：存在性锁 != 行为锁）：
    ///  · 行为锁：<see cref="DdProbeRules.ParseHideHands"/> 全分支 + 回显文本逐字（含 &lt;none&gt; 回退）；
    ///  · 源码锁：宿主接线（admin cheat 注册 / 走原版 `HideHandItems` / 反射 `ShowHandItems` /
    ///    **禁直写 `m_hidden*` 字段**——直写绕过 `UnequipItem` / `SetupVisEquipment` / `equip_hip`，
    ///    测出来的是假路径），以及「隐藏槽仍算持有」这条判据没被顺手改掉。
    ///
    /// 测试局限（如实登记）：真正的搬槽只能在端内看（`dd_hidehands on` 后 `hiddenRight=` 应出现武器名、
    /// `handRight=` 变 &lt;none&gt;，且 HUD 不瞬灰 / 施法不误拒）。本文件证明的是「解析与文本口径正确 +
    /// 接线没被改坏 + 判据没被绕过」，不替代端内验收。
    /// </summary>
    public sealed class DdHideHandsRulesTests
    {
        // ============================================================================================
        // 一、ParseHideHands：全分支真值表（大小写 / 别名 / 空串 / 乱入）
        // ============================================================================================

        [Theory]
        [InlineData(null, DdHideHandsMode.Status)]        // 敲 dd_hidehands 不带参数 ⇒ 只看四槽现状
        [InlineData("", DdHideHandsMode.Status)]
        [InlineData("   ", DdHideHandsMode.Status)]       // 纯空白等同于没给参数（不报 bad）
        [InlineData("\t", DdHideHandsMode.Status)]
        [InlineData("on", DdHideHandsMode.On)]
        [InlineData("ON", DdHideHandsMode.On)]            // 端内敲大写不该报错
        [InlineData(" On ", DdHideHandsMode.On)]          // 前后空白容忍
        [InlineData("onright", DdHideHandsMode.OnRight)]  // 规范形
        [InlineData("ONRIGHT", DdHideHandsMode.OnRight)]
        [InlineData("on-right", DdHideHandsMode.OnRight)] // 手滑别名（连字符）
        [InlineData("On-Right", DdHideHandsMode.OnRight)]
        [InlineData("off", DdHideHandsMode.Off)]
        [InlineData("OFF", DdHideHandsMode.Off)]
        [InlineData("status", DdHideHandsMode.Status)]
        [InlineData(" STATUS ", DdHideHandsMode.Status)]
        public void ParseHideHands_AcceptsKnownModes(string raw, DdHideHandsMode expected)
        {
            Assert.Equal(expected, DdProbeRules.ParseHideHands(raw));
        }

        [Theory]
        [InlineData("on right")]      // 中间空格**不认**（否则「on 空格 right」会静默变成只收右手）
        [InlineData("on_right")]      // 下划线不认（只容忍连字符别名）
        [InlineData("onrightt")]
        [InlineData("onn")]
        [InlineData("1")]
        [InlineData("true")]
        [InlineData("offf")]
        [InlineData("显示")]
        [InlineData("hide")]
        [InlineData("dd_hidehands on")]   // 把整行当参数敲进来 ⇒ bad（命令只认第一个词）
        public void ParseHideHands_RejectsUnknownModes(string raw)
        {
            Assert.Equal(DdHideHandsMode.Bad, DdProbeRules.ParseHideHands(raw));
        }

        [Fact]
        public void HideHandsModeToken_CoversEveryMode()
        {
            // 回显 token 是端内 grep / 回归脚本的对照面 ⇒ 逐字钉死；OnRight 只回显规范形
            Assert.Equal("on", DdProbeRules.HideHandsModeToken(DdHideHandsMode.On));
            Assert.Equal("onright", DdProbeRules.HideHandsModeToken(DdHideHandsMode.OnRight));
            Assert.Equal("off", DdProbeRules.HideHandsModeToken(DdHideHandsMode.Off));
            Assert.Equal("status", DdProbeRules.HideHandsModeToken(DdHideHandsMode.Status));
            Assert.Equal("bad", DdProbeRules.HideHandsModeToken(DdHideHandsMode.Bad));
        }

        [Fact]
        public void HideHandsEmptySlot_IsAngleBracketNone()
        {
            // 与 ProbeFormatRules.NoneToken（"none"）分开：四槽用尖括号显式标记「这格空着」
            Assert.Equal("<none>", DdProbeRules.HideHandsEmptySlot);
            Assert.NotEqual(ProbeFormatRules.NoneToken, DdProbeRules.HideHandsEmptySlot);
        }

        // ============================================================================================
        // 二、HideHandsResultLine：四槽回显逐字（on 示例 / onright / off / status / 空槽回退）
        // ============================================================================================

        [Fact]
        public void HideHandsResultLine_On_ExactTokens()
        {
            // 任务给定的对标形态：右手剑被搬进隐藏槽，两手槽清空
            Assert.Equal(
                "dd: hidehands on result=True hiddenRight=武魂·青铜剑 hiddenLeft=<none> handRight=<none> handLeft=<none>",
                DdProbeRules.HideHandsResultLine(DdHideHandsMode.On, true,
                    "武魂·青铜剑", null, null, null));
        }

        [Fact]
        public void HideHandsResultLine_OnRight_KeepsLeftInHand()
        {
            // 「吃东西只收右手」：左手那件仍留在手持槽，隐藏左槽被原版显式清空
            Assert.Equal(
                "dd: hidehands onright result=True hiddenRight=武魂·青铜剑 hiddenLeft=<none> handRight=<none> handLeft=武魂·青铜盾",
                DdProbeRules.HideHandsResultLine(DdHideHandsMode.OnRight, true,
                    "武魂·青铜剑", null, null, "武魂·青铜盾"));
        }

        [Fact]
        public void HideHandsResultLine_EmptyHands_ReportsFalseHonestly()
        {
            // 原版 HideHandItems 空手返回 false（不是命令失败）⇒ 回显必须如实 result=False + 四槽全 <none>
            Assert.Equal(
                "dd: hidehands on result=False hiddenRight=<none> hiddenLeft=<none> handRight=<none> handLeft=<none>",
                DdProbeRules.HideHandsResultLine(DdHideHandsMode.On, false, null, null, null, null));
        }

        [Fact]
        public void HideHandsResultLine_Off_And_Status_ExactTokens()
        {
            // off：复原后物品应回到手持槽（此处只锁文本形状：隐藏槽仍报搬走前的内容 = 复原失败的自证面）
            Assert.Equal(
                "dd: hidehands off result=False hiddenRight=武魂·青铜剑 hiddenLeft=<none> handRight=<none> handLeft=<none>",
                DdProbeRules.HideHandsResultLine(DdHideHandsMode.Off, false,
                    "武魂·青铜剑", null, null, null));
            // status：四槽全有值（左/右手各一件且都藏在隐藏槽的中间态）也要逐格印全，不合并、不省略
            Assert.Equal(
                "dd: hidehands status result=True hiddenRight=武魂·青铜剑 hiddenLeft=武魂·青铜盾 handRight=<none> handLeft=<none>",
                DdProbeRules.HideHandsResultLine(DdHideHandsMode.Status, true,
                    "武魂·青铜剑", "武魂·青铜盾", null, null));
        }

        [Fact]
        public void HideHandsResultLine_EmptyStringFallsBackToNoneToo()
        {
            // 槽名取不到有两种形态（null / 空串），都必须回退 <none>（空串原样输出会变成 `hiddenRight=` 无从分辨）
            Assert.Equal(
                "dd: hidehands on result=True hiddenRight=<none> hiddenLeft=<none> handRight=<none> handLeft=<none>",
                DdProbeRules.HideHandsResultLine(DdHideHandsMode.On, true, "", "", "", ""));
        }

        // ============================================================================================
        // 三、HideHandsBadLine / HideHandsShowMissingLine：乱入值只回用法，反射缺失要说清原因
        // ============================================================================================

        [Fact]
        public void HideHandsBadLine_ExactTokens()
        {
            Assert.Equal("dd: hidehands bad arg=sleep（用法 on|onright|off|status）",
                DdProbeRules.HideHandsBadLine("sleep"));
            // 连参数都没有也走 <none> 回退（不出现空白的 `arg=`）
            Assert.Equal("dd: hidehands bad arg=<none>（用法 on|onright|off|status）",
                DdProbeRules.HideHandsBadLine(null));
            Assert.Equal("dd: hidehands bad arg=<none>（用法 on|onright|off|status）",
                DdProbeRules.HideHandsBadLine(""));
        }

        [Fact]
        public void HideHandsShowMissingLine_NamesTheReflectionTarget()
        {
            string line = DdProbeRules.HideHandsShowMissingLine();
            Assert.StartsWith("dd: hidehands off unavailable", line);
            Assert.Contains("Humanoid.ShowHandItems", line);
        }

        // ============================================================================================
        // 四、宿主接线锁：注册类别 / 只走原版方法 / 反射 ShowHandItems / 禁直写隐藏槽 / 零 catch
        // ============================================================================================

        [Fact]
        public void Host_HideHandsIsRegisteredAsAdminCheat()
        {
            string console = RawSource("src", "ConsoleCommands.cs");

            // 命令会搬动手持槽（有副作用）⇒ 必须是 RegisterAdminCheat（只读口不许有副作用）
            Assert.Contains(
                "RegisterAdminCheat(\"dd_hidehands\", \"DouluoDalu：dd_hidehands [on|onright|off|status] 模拟/复原原版隐藏手持槽（工作台/床/游泳/进食）\", DdHideHands);",
                console);
            Assert.DoesNotContain("RegisterReadOnly(\"dd_hidehands\"", console);
        }

        [Fact]
        public void Host_HideHandsGoesThroughVanillaMethods()
        {
            string body = SourceLockKit.ExtractMethodBody(
                RawSource("src", "ConsoleCommands.cs"),
                "private static void DdHideHands(Terminal.ConsoleEventArgs args)");

            // 只对本地玩家生效（隐藏槽是本地 Humanoid 的实例态；别人由服务器同步，这里不碰）
            Assert.Contains("Player.m_localPlayer", body);
            // on / onright 必须走原版 HideHandItems，且参数形状钉死（第二参数 animation=false：端内看槽不演动画）
            Assert.Contains("p.HideHandItems(false, false)", body);
            Assert.Contains("p.HideHandItems(true, false)", body);
            // off 走反射 protected ShowHandItems(bool,bool)（拿不到方法 ⇒ 报不可用，不抛）
            Assert.Contains("HarmonyLib.AccessTools.Method(typeof(Humanoid), \"ShowHandItems\", new[] { typeof(bool), typeof(bool) })", body);
            Assert.Contains("show.Invoke(p, new object[] { false, false })", body);
            Assert.Contains("DdProbeRules.HideHandsShowMissingLine()", body);
            // 解析 / 回显 / 报错文本全部单源在 Core（宿主不拼格式）
            Assert.Contains("DdProbeRules.ParseHideHands(", body);
            Assert.Contains("DdProbeRules.HideHandsResultLine(", body);
            Assert.Contains("DdProbeRules.HideHandsBadLine(", body);
            // 手持两槽复用施法门同一份反射单源（禁在探针里另写一份字段反射）
            Assert.Contains("PatchSoulAttackGate.GetRightItem(p)", body);
            Assert.Contains("PatchSoulAttackGate.GetLeftItem(p)", body);
            // 「手持」判据不许回落 GetCurrentWeapon（空手时会回 m_unarmedWeapon，爪子/防具场景污染读数）
            Assert.DoesNotContain("GetCurrentWeapon", body);
            // Gate b 双棘轮：新增命令零 catch（静默吞异常不可接受）
            Assert.DoesNotContain("catch", body);
        }

        [Fact]
        public void Host_HideHandsNeverWritesHiddenSlotsDirectly()
        {
            string body = SourceLockKit.ExtractMethodBody(
                RawSource("src", "ConsoleCommands.cs"),
                "private static void DdHideHands(Terminal.ConsoleEventArgs args)");

            // 硬约束：隐藏槽只能由原版方法搬运。直写会绕过 UnequipItem / SetupVisEquipment / equip_hip，
            // 端内测出来的「隐藏槽态」就是假的（这正是本命令要避免的事）
            Assert.DoesNotContain("SetValue", body);
            Assert.DoesNotContain("m_hiddenRightItem =", body);
            Assert.DoesNotContain("m_hiddenLeftItem =", body);
            Assert.DoesNotContain("m_hiddenRightItem=", body);
            Assert.DoesNotContain("m_hiddenLeftItem=", body);
        }

        [Fact]
        public void Host_HiddenSlotFieldsAreOnlyReadViaReflection()
        {
            string console = RawSource("src", "ConsoleCommands.cs");

            // 四槽回显的隐藏侧靠只读反射字段（GetValue），字段名与 SkillSystem 判据同一组
            Assert.Contains("HarmonyLib.AccessTools.Field(typeof(Humanoid), \"m_hiddenRightItem\")", console);
            Assert.Contains("HarmonyLib.AccessTools.Field(typeof(Humanoid), \"m_hiddenLeftItem\")", console);
            // 全文件层面同样禁直写（防止将来把写操作挪到辅助方法里绕开上面那条方法体锁）
            Assert.DoesNotContain("m_hiddenRightItem =", console);
            Assert.DoesNotContain("m_hiddenLeftItem =", console);
        }

        [Fact]
        public void SkillSystem_StillCountsHiddenSlotsAsHolding()
        {
            // 硬约束「不动留包波判据」：本命令只是复现隐藏槽态，前提是判据本身仍把隐藏槽算作持有。
            // 若这里被改成只比手持槽，端内会出现「隐藏槽瞬间变灰 / 施法被误拒」——本片也就不成立了。
            string body = SourceLockKit.ExtractMethodBody(
                RawSource("src", "SkillSystem.cs"),
                "private static bool IsHoldingSoulboundHandItem(Player player, ItemDrop.ItemData bound)");

            Assert.Contains("PatchSoulAttackGate.GetRightItem(player) == bound", body);
            Assert.Contains("PatchSoulAttackGate.GetLeftItem(player) == bound", body);
            Assert.Contains("ReferenceEquals(s_hiddenRightItemField.GetValue(player), bound)", body);
            Assert.Contains("ReferenceEquals(s_hiddenLeftItemField.GetValue(player), bound)", body);
        }

        // ============================================================================================
        // 工具
        // ============================================================================================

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
