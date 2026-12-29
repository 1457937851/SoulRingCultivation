using System;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 伤害数字分色 · 多人全端同步（保底版乙）离线测试：
    ///   A. 纯规则（DamageNumberColorCoopRules.cs）：配对键相等/归零、色号与文本校验、发送门/接收门、配对队列
    ///      （FIFO/过期/容量/Clear/清过期不累积）——全部可离线证伪。
    ///   B. 宿主源码锁（DamageNumberColorCoop.cs / CoopSyncManager.cs）：补丁 D 的 Prefix 快照 + Postfix 发包
    ///      （阻断 1 修复的永久锁）、补丁 C 的 Prefix 快照 HadContext、只改 RGB、不造第二条飘字、catch 带日志、
    ///      RPC 注册位次与计数、旧 F13 文件仍零协议。
    /// </summary>
    public sealed class DamageNumberColorCoopRulesTests
    {
        // ============================ A. 纯规则 ============================

        [Fact]
        public void Key_SameFloatsAndText_AreEqual_AndAnyChannelDiffers()
        {
            var a = DamageNumberTextKey.Create(0, 1.5f, -2.25f, 3.75f, "12.5");
            var b = DamageNumberTextKey.Create(0, 1.5f, -2.25f, 3.75f, "12.5");
            Assert.True(a.Equals(b));
            Assert.True(a.Equals((object)b));
            Assert.Equal(a.GetHashCode(), b.GetHashCode());

            // 任一通道不同 ⇒ 不等
            Assert.False(a.Equals(DamageNumberTextKey.Create(1, 1.5f, -2.25f, 3.75f, "12.5")));  // textType
            Assert.False(a.Equals(DamageNumberTextKey.Create(0, 1.6f, -2.25f, 3.75f, "12.5")));  // x
            Assert.False(a.Equals(DamageNumberTextKey.Create(0, 1.5f, -2.26f, 3.75f, "12.5")));  // y
            Assert.False(a.Equals(DamageNumberTextKey.Create(0, 1.5f, -2.25f, 3.76f, "12.5")));  // z
            Assert.False(a.Equals(DamageNumberTextKey.Create(0, 1.5f, -2.25f, 3.75f, "12.6")));  // text

            // text 为 null 视同空串
            var n1 = DamageNumberTextKey.Create(0, 0f, 0f, 0f, null);
            var n2 = DamageNumberTextKey.Create(0, 0f, 0f, 0f, string.Empty);
            Assert.True(n1.Equals(n2));
            Assert.Equal(string.Empty, n1.Text);
            Assert.Equal(n1.GetHashCode(), n2.GetHashCode());
        }

        [Fact]
        public void Key_NegativeZeroNormalized()
        {
            var neg = DamageNumberTextKey.Create(0, -0f, 0f, -0f, "1");
            var pos = DamageNumberTextKey.Create(0, 0f, 0f, 0f, "1");
            Assert.True(neg.Equals(pos));
            Assert.Equal(pos.GetHashCode(), neg.GetHashCode());
            // 归一后字段位模式都是 +0.0f（BitConverter 逐字节比）
            Assert.Equal(BitConverter.GetBytes(0f), BitConverter.GetBytes(neg.X));
            Assert.Equal(BitConverter.GetBytes(0f), BitConverter.GetBytes(neg.Z));
        }

        [Theory]
        [InlineData(1, true)]
        [InlineData(2, true)]
        [InlineData(3, true)]
        [InlineData(4, true)]
        [InlineData(5, true)]
        [InlineData(0, false)]   // 物理白不传不收
        [InlineData(6, false)]
        [InlineData(-1, false)]
        [InlineData(999, false)]
        public void IsValidTint_Only1To5(int tint, bool expected)
        {
            Assert.Equal(expected, DamageNumberColorCoopRules.IsValidTint(tint));
        }

        [Theory]
        [InlineData(0, true)]
        [InlineData(7, true)]
        [InlineData(3, true)]
        [InlineData(-1, false)]
        [InlineData(8, false)]
        public void IsValidTextType_Only0To7(int textType, bool expected)
        {
            Assert.Equal(expected, DamageNumberColorCoopRules.IsValidTextType(textType));
        }

        [Fact]
        public void IsValidText_NonEmptyBounded()
        {
            Assert.False(DamageNumberColorCoopRules.IsValidText(null));
            Assert.False(DamageNumberColorCoopRules.IsValidText(string.Empty));
            Assert.True(DamageNumberColorCoopRules.IsValidText("0"));
            Assert.True(DamageNumberColorCoopRules.IsValidText(new string('9', 64)));
            Assert.False(DamageNumberColorCoopRules.IsValidText(new string('9', 65)));
            Assert.Equal(64, DamageNumberColorCoopRules.MaxTextLength);
        }

        [Fact]
        public void ShouldSend_AllGates_EachGateFlipsFalse()
        {
            // 全满足 ⇒ true
            Assert.True(DamageNumberColorCoopRules.ShouldSend(true, true, true, 1, 0, "12.5"));
            // 四道门逐个翻 false 都必须 false
            Assert.False(DamageNumberColorCoopRules.ShouldSend(false, true, true, 1, 0, "12.5")); // 无上下文
            Assert.False(DamageNumberColorCoopRules.ShouldSend(true, false, true, 1, 0, "12.5")); // cfg 关
            Assert.False(DamageNumberColorCoopRules.ShouldSend(true, true, false, 1, 0, "12.5")); // 无 peer（单机）
            // 色号非法：物理白 0 不发、越界不发
            Assert.False(DamageNumberColorCoopRules.ShouldSend(true, true, true, 0, 0, "12.5"));
            Assert.False(DamageNumberColorCoopRules.ShouldSend(true, true, true, 6, 0, "12.5"));
            // TextType 越界
            Assert.False(DamageNumberColorCoopRules.ShouldSend(true, true, true, 1, 8, "12.5"));
            Assert.False(DamageNumberColorCoopRules.ShouldSend(true, true, true, 1, -1, "12.5"));
            // text 非法
            Assert.False(DamageNumberColorCoopRules.ShouldSend(true, true, true, 1, 0, ""));
            Assert.False(DamageNumberColorCoopRules.ShouldSend(true, true, true, 1, 0, null));
            Assert.False(DamageNumberColorCoopRules.ShouldSend(true, true, true, 1, 0, new string('9', 65)));
        }

        [Fact]
        public void ShouldHandleRemote_SenderIsSelfSkipped_CfgOffSkipped_InvalidValuesSkipped()
        {
            Assert.True(DamageNumberColorCoopRules.ShouldHandleRemote(false, true, 1, 0, "12.5"));
            Assert.False(DamageNumberColorCoopRules.ShouldHandleRemote(true, true, 1, 0, "12.5"));   // 自己发的包
            Assert.False(DamageNumberColorCoopRules.ShouldHandleRemote(false, false, 1, 0, "12.5")); // cfg 关
            Assert.False(DamageNumberColorCoopRules.ShouldHandleRemote(false, true, 0, 0, "12.5"));  // 物理白不收
            Assert.False(DamageNumberColorCoopRules.ShouldHandleRemote(false, true, 6, 0, "12.5"));  // 越界
            Assert.False(DamageNumberColorCoopRules.ShouldHandleRemote(false, true, 1, 8, "12.5"));  // TextType 越界
            Assert.False(DamageNumberColorCoopRules.ShouldHandleRemote(false, true, 1, 0, ""));      // 空文本
            Assert.False(DamageNumberColorCoopRules.ShouldHandleRemote(false, true, 1, 0, new string('9', 65)));
        }

        [Fact]
        public void PairQueue_TakeMatchesAndRemoves()
        {
            var q = new DamageNumberPairQueue<int>(DamageNumberColorCoopRules.MaxPendingEntries, 2f);
            var key = DamageNumberTextKey.Create(0, 1f, 2f, 3f, "42");
            q.Add(key, 3, 0f);
            Assert.Equal(1, q.Count);
            int payload;
            Assert.True(q.TryTake(key, 0.5f, out payload));
            Assert.Equal(3, payload);
            Assert.Equal(0, q.Count);
            Assert.False(q.TryTake(key, 0.5f, out payload)); // 一条只配一次
            Assert.Equal(0, payload);
        }

        [Fact]
        public void PairQueue_FifoAmongDuplicatesSameKey()
        {
            var q = new DamageNumberPairQueue<int>(DamageNumberColorCoopRules.MaxPendingEntries, 2f);
            var key = DamageNumberTextKey.Create(0, 1f, 2f, 3f, "42");
            q.Add(key, 10, 0f);
            q.Add(key, 20, 0.1f);
            int payload;
            Assert.True(q.TryTake(key, 0.2f, out payload));
            Assert.Equal(10, payload); // 先入队那条先被取
            Assert.True(q.TryTake(key, 0.3f, out payload));
            Assert.Equal(20, payload);
            Assert.False(q.TryTake(key, 0.4f, out payload));
        }

        [Fact]
        public void PairQueue_ExpiresAfterTtl()
        {
            var q = new DamageNumberPairQueue<int>(DamageNumberColorCoopRules.MaxPendingEntries, DamageNumberColorCoopRules.PendingTtlSeconds);
            var key = DamageNumberTextKey.Create(0, 1f, 2f, 3f, "42");
            q.Add(key, 3, 0f);
            Assert.True(q.TryTake(key, 2f, out _)); // 恰好 2.0s 未过期（now - addedAt == ttl 不算过期）
            q.Add(key, 3, 0f);
            int payload;
            Assert.False(q.TryTake(key, 2.5f, out payload)); // 2.5s ⇒ 过期取不到
            Assert.Equal(0, payload);
            Assert.Equal(0, q.Count);
        }

        [Fact]
        public void PairQueue_CapacityDropsOldest()
        {
            var q = new DamageNumberPairQueue<int>(2, 10f);
            var k1 = DamageNumberTextKey.Create(0, 1f, 0f, 0f, "1");
            var k2 = DamageNumberTextKey.Create(0, 2f, 0f, 0f, "2");
            var k3 = DamageNumberTextKey.Create(0, 3f, 0f, 0f, "3");
            q.Add(k1, 1, 0f);
            q.Add(k2, 2, 0.1f);
            q.Add(k3, 3, 0.2f); // 容量 2 满 ⇒ 丢最旧 k1
            Assert.Equal(2, q.Count);
            int payload;
            Assert.False(q.TryTake(k1, 0.3f, out payload));
            Assert.True(q.TryTake(k2, 0.3f, out payload));
            Assert.Equal(2, payload);
            Assert.True(q.TryTake(k3, 0.3f, out payload));
            Assert.Equal(3, payload);
        }

        [Fact]
        public void PairQueue_Clear()
        {
            var q = new DamageNumberPairQueue<int>(4, 10f);
            var key = DamageNumberTextKey.Create(0, 1f, 2f, 3f, "42");
            q.Add(key, 3, 0f);
            q.Add(DamageNumberTextKey.Create(0, 9f, 2f, 3f, "7"), 4, 0f);
            q.Clear();
            Assert.Equal(0, q.Count);
            int payload;
            Assert.False(q.TryTake(key, 0.1f, out payload));
        }

        [Fact]
        public void PairQueue_TakePrunesExpiredOthers_NoAccumulation()
        {
            var q = new DamageNumberPairQueue<int>(DamageNumberColorCoopRules.MaxPendingEntries, 2f);
            for (int i = 0; i < 50; i++)
            {
                q.Add(DamageNumberTextKey.Create(0, i, 0f, 0f, i.ToString()), i, 0f);
            }
            Assert.Equal(50, q.Count);
            // t=10s 时全部过期：一次 TryTake 未命中就会把它们清掉，不累积
            int payload;
            Assert.False(q.TryTake(DamageNumberTextKey.Create(0, 999f, 0f, 0f, "999"), 10f, out payload));
            Assert.Equal(0, q.Count);
        }

        [Fact]
        public void PairQueue_ConstructorClampsBadArguments()
        {
            var q = new DamageNumberPairQueue<int>(0, -5f);
            var key = DamageNumberTextKey.Create(0, 0f, 0f, 0f, "1");
            q.Add(key, 1, 1f);
            q.Add(key, 2, 1f); // 容量被钳制为 1 ⇒ 只剩最新一条
            Assert.Equal(1, q.Count);
            int payload;
            Assert.True(q.TryTake(key, 1f, out payload));
            Assert.Equal(2, payload);
        }

        // ============================ B. 宿主源码锁 ============================

        /// <summary>
        /// #14（rev2 重写，对应审察阻断 1）：补丁 D = Prefix 快照 + Postfix 只拿快照发包。
        /// 变异自证口径：若把 Postfix 改成读 PatchDdDamageColorCapture.HasPending，下面的
        /// DoesNotContain("HasPending") 必须红（把「Postfix 再读 live 上下文」这个错形态永久锁死）。
        /// </summary>
        [Fact]
        public void SourceLock_SendPatch_PrefixSnapshotPostfixSend()
        {
            string code = SourceLockKit.StripComments(ReadSource("src", "DamageNumberColorCoop.cs"));
            // ShowText 补丁只有 1 个、显式参数类型数组防三重载 AmbiguousMatch
            Assert.Equal(1, CountOf(code, "[HarmonyPatch(typeof(DamageText), \"ShowText\""));
            Assert.Contains("new[] { typeof(DamageText.TextType), typeof(Vector3), typeof(string), typeof(bool) })", code);
            // 全文件 InvokeRoutedRPC 恰 1 次，且是 Everybody 广播
            Assert.Equal(1, CountOf(code, "InvokeRoutedRPC("));
            Assert.Equal(1, CountOf(code, "InvokeRoutedRPC(ZRoutedRpc.Everybody"));

            string prefixBody = SourceLockKit.ExtractMethodBody(
                code, "private static void Prefix(DamageText.TextType type, Vector3 pos, string text, out SendState __state)");
            // 全部判定/快照都在 Prefix（此刻 HasPending 仍为 true、补丁 B 的 Consume 还没跑）
            Assert.Contains("HasPending", prefixBody);
            Assert.Contains("ResolvePending(", prefixBody);
            Assert.Contains("ShouldSend(", prefixBody);
            Assert.Contains("GetPeerConnections()", prefixBody);
            Assert.Contains("CfgDamageNumberColor", prefixBody);
            Assert.DoesNotContain("InvokeRoutedRPC", prefixBody);

            string postfixBody = SourceLockKit.ExtractMethodBody(code, "private static void Postfix(SendState __state)");
            // ★ 阻断 1 永久锁：Postfix 只能看 __state 快照，绝不得再读 live 上下文
            Assert.Contains("__state.Valid", postfixBody);
            Assert.Contains("InvokeRoutedRPC(ZRoutedRpc.Everybody", postfixBody);
            Assert.DoesNotContain("HasPending", postfixBody);
            Assert.DoesNotContain("ResolvePending", postfixBody);
        }

        /// <summary>#15：严禁双份数字——本文件不得调用任何生成飘字的原版方法。</summary>
        [Fact]
        public void SourceLock_NeverCreatesSecondText()
        {
            string code = SourceLockKit.StripComments(ReadSource("src", "DamageNumberColorCoop.cs"));
            Assert.DoesNotContain(".ShowText(", code);
            Assert.DoesNotContain(".AddInworldText(", code);
            Assert.DoesNotContain("Instantiate(", code);
            Assert.DoesNotContain("m_worldTexts.Add", code);
        }

        /// <summary>#16：接收端自收跳过（ZNet.GetUID）、cfg 门、值校验（ShouldHandleRemote）。</summary>
        [Fact]
        public void SourceLock_Receive_SkipsSelf_ChecksCfg_ChecksTint()
        {
            string code = SourceLockKit.StripComments(ReadSource("src", "DamageNumberColorCoop.cs"));
            string body = SourceLockKit.ExtractMethodBody(
                code, "internal static void OnRpcDamageNumberTint(long sender, int tint, int textType, Vector3 pos, string text)");
            Assert.Contains("ZNet.GetUID()", body);
            Assert.Contains("sender == selfUid", body);
            Assert.Contains("CfgDamageNumberColor", body);
            Assert.Contains("ShouldHandleRemote(", body);
        }

        /// <summary>#17：Paint 只染原版白、只改 RGB（第 4 参原样带回当前 alpha），不写 alpha 字段。</summary>
        [Fact]
        public void SourceLock_Paint_OnlyRgb_KeepsAlpha_OnlyVanillaWhite()
        {
            string code = SourceLockKit.StripComments(ReadSource("src", "DamageNumberColorCoop.cs"));
            string body = SourceLockKit.ExtractMethodBody(code, "private static void Paint(TMP_Text textField, int tint)");
            int whiteCheck = body.IndexOf("IsVanillaWhite(", StringComparison.Ordinal);
            int writeColor = body.IndexOf("textField.color = new Color(", StringComparison.Ordinal);
            Assert.True(whiteCheck > 0 && writeColor > whiteCheck, "必须先过 IsVanillaWhite 再改色");
            Assert.Equal(1, body.Split(new[] { "new Color(" }, StringSplitOptions.None).Length - 1);
            Assert.Contains("c.a);", body);
            Assert.DoesNotContain(".a =", body);
        }

        /// <summary>
        /// #18（rev2，对应审察建议 1）：补丁 C 在 Prefix 快照 HasPending 进 __state.HadContext，
        /// Postfix 只看快照、不读 live 值（两个 Postfix 谁先跑不保证）。
        /// </summary>
        [Fact]
        public void SourceLock_PatchC_UsesPrefixCapturedHadContext()
        {
            string code = SourceLockKit.StripComments(ReadSource("src", "DamageNumberColorCoop.cs"));
            Assert.Equal(1, CountOf(code, "[HarmonyPatch(typeof(DamageText), \"AddInworldText\")]"));
            string prefixBody = SourceLockKit.ExtractMethodBody(
                code, "private static void Prefix(DamageText __instance, DamageText.TextType type, Vector3 pos, string text, bool mySelf, out CaptureState __state)");
            Assert.Contains("PatchDdDamageColorCapture.HasPending", prefixBody);
            Assert.Contains("__state.HadContext", prefixBody);

            string postfixBody = SourceLockKit.ExtractMethodBody(code, "private static void Postfix(DamageText __instance, CaptureState __state)");
            Assert.Contains("__state.HadContext", postfixBody);
            Assert.DoesNotContain("HasPending", postfixBody);
            Assert.Contains("GetPeerConnections() <= 0) return;", postfixBody);
            Assert.Contains("list.Count != __state.Count + 1", postfixBody);
            Assert.Contains("IsVanillaWhite(", postfixBody);
            Assert.Contains("OnRemoteTextCreated(", postfixBody);
        }

        /// <summary>#19：所有 catch 都带日志（Gate b 零空 catch/沉默 catch）；Core 文件零 catch。</summary>
        [Fact]
        public void SourceLock_EveryCatchLogs()
        {
            string code = SourceLockKit.StripComments(ReadSource("src", "DamageNumberColorCoop.cs"));
            int catches = CountOf(code, "catch (Exception");
            int logs = CountOf(code, "DouluoPlugin.Log.LogWarning(");
            Assert.True(catches >= 6, "预期至少 6 处 catch（D Prefix/Postfix + C Prefix/Postfix + 两条队列入口各一）");
            Assert.Equal(catches, logs);

            string core = SourceLockKit.StripComments(ReadSource("src", "Core", "DamageNumberColorCoopRules.cs"));
            Assert.Equal(0, CountOf(core, "catch"));
        }

        /// <summary>#20：新 Core 纯文件零 Unity / 零线程 / 零异步。</summary>
        [Fact]
        public void SourceLock_CorePure_ZeroUnity()
        {
            string core = SourceLockKit.StripComments(ReadSource("src", "Core", "DamageNumberColorCoopRules.cs"));
            Assert.DoesNotContain("UnityEngine", core);
            Assert.DoesNotContain("using Unity", core);
            Assert.DoesNotContain("System.Threading", core);
            Assert.DoesNotContain("Task.Run", core);
            Assert.DoesNotContain("async ", core);
            Assert.DoesNotContain("HarmonyPatch", core);
            Assert.DoesNotContain("ThreadStatic", core);
        }

        /// <summary>#21/#23：RPC 注册位次（注册段末位、既有 33 条不动）、薄壳转发、退世界 Reset 接线。</summary>
        [Fact]
        public void SourceLock_RpcRegistration_CountsAndTail_AndResetOnExitWorldWired()
        {
            string coop = SourceLockKit.StripComments(ReadSource("src", "CoopSyncManager.cs"));
            Assert.Equal(1, CountOf(coop, "public const string RpcDamageNumberTint = \"DdDamageNumberTint\";"));
            Assert.Equal(1, CountOf(coop, "Register<int, int, Vector3, string>(RpcDamageNumberTint, RPC_DamageNumberTint)"));

            string ensure = SourceLockKit.ExtractMethodBody(coop, "public static void EnsureWorldRpcs()");
            int ack = ensure.IndexOf("Register<ZPackage>(WorldMutationRuntime.RpcMutationAck, RPC_WorldMutationAck)", StringComparison.Ordinal);
            int reg = ensure.IndexOf("Register<int, int, Vector3, string>(RpcDamageNumberTint, RPC_DamageNumberTint)", StringComparison.Ordinal);
            int done = ensure.IndexOf("s_worldRpcsRegistered = true;", StringComparison.Ordinal);
            Assert.True(ack > 0 && reg > ack && done > reg,
                "新 RPC 必须追加在既有注册段末位（WorldMutationAck 之后、置标志之前），不打乱既有行序");

            // 薄壳：纯转发，零自带 try/catch
            string handler = SourceLockKit.ExtractMethodBody(
                coop, "private static void RPC_DamageNumberTint(long sender, int tint, int textType, Vector3 pos, string text)");
            Assert.Contains("DamageNumberColorCoopRuntime.OnRpcDamageNumberTint(sender, tint, textType, pos, text);", handler);
            Assert.DoesNotContain("catch", handler);

            // 退世界清理：两条配对队列随世界卸载整清
            string reset = SourceLockKit.ExtractMethodBody(coop, "public static void ResetOnExitWorld()");
            Assert.Contains("DamageNumberColorCoopRuntime.Reset();", reset);
        }

        /// <summary>#22：既有 F13 文件（补丁 A/B）仍零协议——新 RPC 全在本单新文件里。</summary>
        [Fact]
        public void SourceLock_ExistingF13File_StillZeroRpc()
        {
            string code = SourceLockKit.StripComments(ReadSource("src", "DamageNumberColorPatches.cs"));
            Assert.DoesNotContain("InvokeRoutedRPC", code);
            Assert.DoesNotContain("ZRoutedRpc", code);
            Assert.DoesNotContain("Register<", code);
        }

        /// <summary>#24：禁字面 0L 发包（与 tests/SkillCoopSyncRulesTests.cs:464-466 同口径，不剔注释）。</summary>
        [Fact]
        public void SourceLock_NoLiteral0LInvoke()
        {
            Assert.DoesNotContain("InvokeRoutedRPC(0L", ReadSource("src", "CoopSyncManager.cs"));
            Assert.DoesNotContain("InvokeRoutedRPC(0L", ReadSource("src", "DamageNumberColorCoop.cs"));
        }

        private static int CountOf(string text, string needle)
        {
            int n = 0, i = 0;
            while ((i = text.IndexOf(needle, i, StringComparison.Ordinal)) >= 0) { n++; i += needle.Length; }
            return n;
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            Assert.True(File.Exists(path), "找不到源文件：" + path);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
