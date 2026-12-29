using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// G45 开关技 · G27-C1 片：**G43 状态位联动**（t 型 / 零新协议）。
    ///
    /// 锁面：
    ///   ① 总开关翻转（<see cref="SkillStateBitLimits.ToggleEmitEnabled"/> = true）且发送守卫真消费它；
    ///   ② t 型载荷契约（value 0/1，其余拒收；同一七段格式、同一 ddcaststate1 版本头）；
    ///   ③ 远端表开关条目：value=1 落表可见 / value=0 结束沿摘除 / TTL 过期降级 / 空桶回收；
    ///   ④ 发送侧采集真源是 <see cref="SkillToggleRuntime"/>；接收侧从「暂丢弃」改为落表；
    ///   ⑤ 头顶标签渲染开关行（复用既有标签管线，零新 UI）。
    ///
    /// 说明：发送/接收引擎在 Unity 层（Player/ZRoutedRpc），这里只锁结构与纯 Core 可见面。
    /// </summary>
    [Collection("StaticRuntimeState")]
    public sealed class SkillToggleStateBitTests
    {
        // ============================================================================================
        // 一、总开关 + 签名 + 载荷
        // ============================================================================================

        [Fact]
        public void ToggleEmit_IsEnabled()
        {
            Assert.True(SkillStateBitLimits.ToggleEmitEnabled);
        }

        [Fact]
        public void ToggleSignature_IsStableAndDistinct()
        {
            Assert.Equal("t:CUST_X:3", SkillStateBitRules.ToggleSignature("CUST_X", 3));
            Assert.NotEqual(SkillStateBitRules.ToggleSignature("CUST_X", 3), SkillStateBitRules.ToggleSignature("CUST_X", 4));
            Assert.NotEqual(SkillStateBitRules.ToggleSignature("CUST_X", 3), SkillStateBitRules.ToggleSignature("CUST_Y", 3));
            Assert.Equal("t::0", SkillStateBitRules.ToggleSignature(null, 0));
        }

        [Theory]
        [InlineData(1, true)]
        [InlineData(0, true)]
        [InlineData(2, false)]
        [InlineData(-1, false)]
        public void TogglePayload_ValueOnlyZeroOrOne(int value, bool parses)
        {
            string payload = SkillStateBitPayload.Serialize(SkillStateBitType.Toggle, "CUST_X", 3, 0, value, 0);
            SkillStateBitType type;
            string skillId;
            int order, slot, gotValue, max;
            string error;
            bool ok = SkillStateBitPayload.TryParse(payload, out type, out skillId, out order, out slot, out gotValue, out max, out error);
            Assert.Equal(parses, ok);
            if (!parses)
            {
                Assert.Contains("开关位 value", error);
                return;
            }
            Assert.Equal(SkillStateBitType.Toggle, type);
            Assert.Equal("CUST_X", skillId);
            Assert.Equal(3, order);
            Assert.Equal(value, gotValue);
        }

        [Fact]
        public void TogglePayload_TypeCharIsT_AndProtocolHeaderUnchanged()
        {
            string payload = SkillStateBitPayload.Serialize(SkillStateBitType.Toggle, "CUST_X", 1, 0, 1, 0);
            string[] parts = payload.Split('\t');   // 七段以 	 分隔（载荷层私有常量，此处按协议原文断言）
            Assert.Equal(7, parts.Length);          // ddcaststate1 七段不变（零协议变更）
            Assert.Equal("t", parts[1]);
            Assert.Equal('t', SkillStateBitPayload.ToChar(SkillStateBitType.Toggle));
        }

        // ============================================================================================
        // 二、远端表：开关条目生命周期
        // ============================================================================================

        [Fact]
        public void RemoteTable_ApplyToggleOnOffLifecycle()
        {
            var table = new RemoteCastStateTable();
            table.ApplyToggle(7, "CUST_X", 3, 0, 1, 100f);
            RemotePlayerCastState st = table.Snapshot()[0];
            Assert.Equal(7, st.PlayerId);
            Assert.True(st.Toggles.ContainsKey(3));
            Assert.True(st.Toggles[3].IsVisible);
            Assert.True(st.HasVisibleStateBits);
            Assert.Equal(1, table.PlayerCount);

            // 结束沿（value=0）⇒ 摘条目 + 空桶回收（不再占位）
            table.ApplyToggle(7, "CUST_X", 3, 0, 0, 101f);
            Assert.Equal(0, table.PlayerCount);
        }

        [Fact]
        public void RemoteTable_ToggleAloneIsVisibleState()
        {
            // 只有开关位、没有引导/充能 ⇒ 仍要显示标签（HasVisibleStateBits 三源任一）
            var table = new RemoteCastStateTable();
            table.ApplyToggle(5, "CUST_Y", 1, 0, 1, 10f);
            Assert.True(table.Snapshot()[0].HasVisibleStateBits);
            table.RemoveToggle(5, 1);
            Assert.Equal(0, table.PlayerCount);
        }

        [Fact]
        public void RemoteTable_ToggleGoesStaleAfterTtl_ThenReappearsOnRefresh()
        {
            var table = new RemoteCastStateTable();
            table.ApplyToggle(9, "CUST_Z", 2, 0, 1, 100f);
            table.SweepStale(100f + SkillStateBitLimits.ReceiveTtlSeconds + 1f);
            RemotePlayerCastState st = table.Snapshot()[0];
            Assert.True(st.Toggles[2].Stale);
            Assert.False(st.Toggles[2].IsVisible);
            Assert.False(st.HasVisibleStateBits);

            // 心跳/变化沿重收 ⇒ 清 Stale（丢包自愈）
            table.ApplyToggle(9, "CUST_Z", 2, 0, 1, 200f);
            Assert.True(table.Snapshot()[0].Toggles[2].IsVisible);
        }

        [Fact]
        public void RemoteTable_ToggleDoesNotDisturbChannelOrCharge()
        {
            var table = new RemoteCastStateTable();
            table.ApplyCharge(1, "CUST_C", 4, 2, 1, 3, 10f);
            table.ApplyToggle(1, "CUST_T", 5, 0, 1, 10f);
            RemotePlayerCastState st = table.Snapshot()[0];
            Assert.True(st.Charges.ContainsKey(4));
            Assert.True(st.Toggles.ContainsKey(5));
            table.RemoveToggle(1, 5);
            Assert.True(st.Charges.ContainsKey(4));   // 摘开关不连坐充能
            Assert.Equal(1, table.PlayerCount);
        }

        // ============================================================================================
        // 三、发送/接收接线（源码锁：Unity 层引擎跑不了，锁结构）
        // ============================================================================================

        [Fact]
        public void SendEngine_CollectsFromToggleLedger_AndConsumesTheGate()
        {
            string src = StripComments(ReadSource("src/SkillStateBitRuntime.cs"));
            Assert.Contains("SendToggleBits(now);", src, StringComparison.Ordinal);
            string body = SourceLockKit.ExtractMethodBodyCode(src, "private static void SendToggleBits");
            Assert.Contains("SkillToggleRuntime.SnapshotActive(", body, StringComparison.Ordinal);
            Assert.Contains("SkillStateBitRules.ToggleSignature(", body, StringComparison.Ordinal);
            Assert.Contains("SkillStateBitType.Toggle", body, StringComparison.Ordinal);
            // 结束沿：上一拍有、这一拍没有 ⇒ 发 value=0
            Assert.Contains("s_prevToggleRefs", body, StringComparison.Ordinal);
            // 总开关在发包口真消费（不是注释里说一句）
            string packet = SourceLockKit.ExtractMethodBodyCode(src, "private static bool SendPacket");
            Assert.Contains("SkillStateBitLimits.ToggleEmitEnabled", packet, StringComparison.Ordinal);
        }

        [Fact]
        public void ReceiveEngine_AppliesToggleInsteadOfDiscarding()
        {
            string src = StripComments(ReadSource("src/SkillStateBitRuntime.cs"));
            Assert.Contains("s_table.ApplyToggle(", src, StringComparison.Ordinal);
            Assert.Contains("s_table.RemoveToggle(", src, StringComparison.Ordinal);
            Assert.DoesNotContain("本版本不消费", src, StringComparison.Ordinal);
            // 自收守卫仍在 Apply 之前（自己的开关位不能落进远端表）
            int selfGuard = src.IndexOf("caster == Player.m_localPlayer", StringComparison.Ordinal);
            int apply = src.IndexOf("s_table.ApplyToggle(", StringComparison.Ordinal);
            Assert.True(selfGuard > 0 && apply > selfGuard, "自收守卫必须早于落表");
        }

        [Fact]
        public void LabelView_RendersToggleRows()
        {
            string src = StripComments(ReadSource("src/TeammateStateLabelView.cs"));
            Assert.Contains("st.Toggles.Values", src, StringComparison.Ordinal);
            Assert.Contains("RemoteToggleEntry", src, StringComparison.Ordinal);
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        private static string FileText(string path)
        {
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        private static string ReadSource(string relativePath)
        {
            string path = Path.Combine(RepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(path), "找不到源文件：" + path);
            return FileText(path);
        }

        private static string StripComments(string text)
        {
            return SourceLockKit.StripComments(text);
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
