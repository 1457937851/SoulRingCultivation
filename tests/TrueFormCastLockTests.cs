using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// m15 片 3：真身施法动作锁窗的**锁移动**契约：
    /// ① Core 矩阵新增的「飞行保留跳跃」档（<see cref="ChannelRootLockRules.ApplyJump"/>）；
    /// ② 三锁源（陨石 / 施法 / 引导）共用同一张矩阵、同一落点，且顺序严格（陨石 → 施法 → slow 减速门 → 引导）；
    /// ③ 飞行让权（<c>TrueBodyFlight.InputBlockedByUi</c>）必须包含施法锁源，且**不碰 jump 通道**。
    ///
    /// <para>
    /// ②③ 是宿主程序集（引用 Unity）的行为，测试项目只引 Core ⇒ 源码锁；每条锁先
    /// <see cref="SourceLockKit.StripComments"/> 再匹配（注释里同名串会让锁假绿），并配变异真红。
    /// </para>
    /// </summary>
    public sealed class TrueFormCastLockTests
    {
        // ============================================================================================
        // ① Core：ApplyJump（飞行锁保留跳跃 = 防悬停断）
        // ============================================================================================

        [Fact]
        public void ApplyJump_ZeroesJump_ForGroundProfile()
        {
            Assert.False(ChannelRootLockRules.ApplyJump(true, false));
            Assert.False(ChannelRootLockRules.ApplyJump(false, false));
        }

        [Fact]
        public void ApplyJump_PreservesJump_ForFlightProfile()
        {
            // 飞行锁：原值透传（按住跳跃的悬停/上升不被打断），且不反向写 true
            Assert.True(ChannelRootLockRules.ApplyJump(true, true));
            Assert.False(ChannelRootLockRules.ApplyJump(false, true));
        }

        [Fact]
        public void ApplyJump_IsIdempotent_WhenMeteorLockAlreadyZeroedJump()
        {
            // 三锁源并存的零化幂等：已被清零的跳跃通道，再走飞行档（preserveJump=true）也**不得复活**
            bool onceZeroed = ChannelRootLockRules.ApplyJump(true, false);
            Assert.False(onceZeroed);
            Assert.False(ChannelRootLockRules.ApplyJump(onceZeroed, true));
        }

        [Fact]
        public void ApplyJump_DoesNotResurrectOtherLockedChannels()
        {
            // preserveJump 只对 Jump 生效；run/dodge/crouch 在飞行档下仍按矩阵清零（防垂直下潜漂移）
            Assert.False(ChannelRootLockRules.Apply(RootLockChannel.Run, true));
            Assert.False(ChannelRootLockRules.Apply(RootLockChannel.Dodge, true));
            Assert.False(ChannelRootLockRules.Apply(RootLockChannel.Crouch, true));
            Assert.False(ChannelRootLockRules.Apply(RootLockChannel.AutoRun, true));
            // 攻击族/格挡族照旧保留（Q3=②：LMB/RMB 靠 Tick 自闸，不靠 SetControls 攻击通道）
            Assert.True(ChannelRootLockRules.Apply(RootLockChannel.Attack, true));
            Assert.True(ChannelRootLockRules.Apply(RootLockChannel.Block, true));
        }

        // ============================================================================================
        // Core：三锁源共用矩阵的「整轮零化」快照（地面档 vs 飞行档）
        // ============================================================================================

        private static readonly RootLockChannel[] AllChannels =
        {
            RootLockChannel.Attack, RootLockChannel.AttackHold, RootLockChannel.SecondaryAttack,
            RootLockChannel.SecondaryAttackHold, RootLockChannel.Block, RootLockChannel.BlockHold,
            RootLockChannel.Jump, RootLockChannel.Crouch, RootLockChannel.Run, RootLockChannel.AutoRun,
            RootLockChannel.Dodge,
        };

        /// <summary>模拟 patch 的一轮清零（与 ApplyLockMatrix 同序：11 通道 + movedir + m_autoRun）。</summary>
        private static Dictionary<RootLockChannel, bool> LockOnce(Dictionary<RootLockChannel, bool> input, bool preserveJump)
        {
            var output = new Dictionary<RootLockChannel, bool>();
            for (int i = 0; i < AllChannels.Length; i++)
            {
                RootLockChannel ch = AllChannels[i];
                output[ch] = ch == RootLockChannel.Jump
                    ? ChannelRootLockRules.ApplyJump(input[ch], preserveJump)
                    : ChannelRootLockRules.Apply(ch, input[ch]);
            }
            return output;
        }

        private static Dictionary<RootLockChannel, bool> AllTrue()
        {
            var d = new Dictionary<RootLockChannel, bool>();
            for (int i = 0; i < AllChannels.Length; i++) d[AllChannels[i]] = true;
            return d;
        }

        [Fact]
        public void GroundProfile_ZeroesMovementFamily_KeepsAttackAndBlock()
        {
            var state = LockOnce(AllTrue(), preserveJump: false);
            Assert.False(state[RootLockChannel.Jump]);
            Assert.False(state[RootLockChannel.Crouch]);
            Assert.False(state[RootLockChannel.Run]);
            Assert.False(state[RootLockChannel.AutoRun]);
            Assert.False(state[RootLockChannel.Dodge]);
            Assert.True(state[RootLockChannel.Attack]);
            Assert.True(state[RootLockChannel.SecondaryAttack]);
            Assert.True(state[RootLockChannel.Block]);
        }

        [Fact]
        public void FlightProfile_KeepsJumpOnly_EverythingElseSameAsGround()
        {
            var ground = LockOnce(AllTrue(), preserveJump: false);
            var flight = LockOnce(AllTrue(), preserveJump: true);
            Assert.True(flight[RootLockChannel.Jump]);          // 唯一差异：跳跃保留（防悬停断）
            for (int i = 0; i < AllChannels.Length; i++)
            {
                RootLockChannel ch = AllChannels[i];
                if (ch == RootLockChannel.Jump) continue;
                Assert.True(ground[ch] == flight[ch], "地面/飞行两档只允许 Jump 通道有差异：" + ch);
            }
        }

        [Fact]
        public void LockingTwice_IsIdempotent_SoThreeLockSourcesNeverFight()
        {
            // 三锁源并存（同一帧内多个 Prefix 逻辑 / 连续两帧重复施加）必须零化幂等：
            // 第二次施加的结果与第一次逐通道相同（永不出现「锁A解了锁B」）。
            var first = LockOnce(AllTrue(), preserveJump: false);
            var second = LockOnce(first, preserveJump: false);
            for (int i = 0; i < AllChannels.Length; i++)
            {
                RootLockChannel ch = AllChannels[i];
                Assert.True(first[ch] == second[ch], "重复施加后结果必须不变：" + ch);
            }
            var flightTwice = LockOnce(LockOnce(AllTrue(), preserveJump: true), preserveJump: true);
            var flightOnce = LockOnce(AllTrue(), preserveJump: true);
            for (int i = 0; i < AllChannels.Length; i++)
            {
                RootLockChannel ch = AllChannels[i];
                Assert.True(flightOnce[ch] == flightTwice[ch], "飞行档重复施加同样必须幂等：" + ch);
            }
        }

        [Fact]
        public void ApplyJump_PredicateItself_IsNotATautology()
        {
            // 变异自证（纯谓词面）：把「保留」写成「清零」或反之，上面三条断言会立刻露馅
            Assert.True(ChannelRootLockRules.ApplyJump(true, true) != ChannelRootLockRules.ApplyJump(true, false));
        }

        // ============================================================================================
        // ② 源码锁：SkillChannelRoot 的第三锁源与顺序
        // ============================================================================================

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

        private static int CountOf(string haystack, string needle)
        {
            int count = 0;
            int i = 0;
            while (true)
            {
                int at = haystack.IndexOf(needle, i, StringComparison.Ordinal);
                if (at < 0) return count;
                count++;
                i = at + needle.Length;
            }
        }

        /// <summary>取 PatchChannelRootControls.Prefix 的方法体（文件里另有一个同名开头的方法，必须先切类）。</summary>
        private static string RootPrefixBody()
        {
            string src = SourceLockKit.StripComments(ReadSource("src", "SkillChannelRoot.cs"));
            int cls = src.IndexOf("public static class PatchChannelRootControls", StringComparison.Ordinal);
            Assert.True(cls > 0, "未找到 PatchChannelRootControls");
            return SourceLockKit.ExtractMethodBody(src.Substring(cls), "static void Prefix(Player __instance, ref Vector3 movedir");
        }

        private static string LockMatrixBody()
        {
            string src = SourceLockKit.StripComments(ReadSource("src", "SkillChannelRoot.cs"));
            return SourceLockKit.ExtractMethodBody(src, "private static void ApplyLockMatrix(Player instance, ref Vector3 movedir");
        }

        /// <summary>第三锁源顺序：陨石 → 施法 → slow 减速门 → 引导 root。</summary>
        private static bool LockSourceOrderInvariant(string prefixBody)
        {
            int meteor = prefixBody.IndexOf("if (MeteorDescentRuntime.IsLockingInput)", StringComparison.Ordinal);
            int castLock = prefixBody.IndexOf("if (TrueFormCastRuntime.IsLocking(__instance))", StringComparison.Ordinal);
            int slow = prefixBody.IndexOf("SkillProjectiles.IsSlowRooting", StringComparison.Ordinal);
            int rooting = prefixBody.IndexOf("if (!SkillProjectiles.IsRooting) return;", StringComparison.Ordinal);
            return meteor > 0 && castLock > meteor && slow > castLock && rooting > slow;
        }

        /// <summary>三锁源共用矩阵：三处都调 ApplyLockMatrix，且分支里没有手写第二份清零。</summary>
        private static bool SingleMatrixInvariant(string prefixBody, string matrixBody)
        {
            bool threeCalls = CountOf(prefixBody, "ApplyLockMatrix(__instance,") == 3;
            bool noHandZero = !prefixBody.Contains("jump = false")
                && !prefixBody.Contains("run = false")
                && !prefixBody.Contains("dodge = false")
                && !prefixBody.Contains("crouch = false")
                && !prefixBody.Contains("crouch = ChannelRootLockRules");
            bool matrixUsesCore = matrixBody.Contains("movedir = Vector3.zero;")
                && matrixBody.Contains("ChannelRootLockRules.Apply(RootLockChannel.Attack, attack)")
                && matrixBody.Contains("ChannelRootLockRules.ApplyJump(jump, preserveJump)")
                && matrixBody.Contains("instance.m_autoRun = false;");
            bool flightKeepsJump = prefixBody.Contains("preserveJump: __instance.m_flying");
            bool othersDoNot = CountOf(prefixBody, "preserveJump: false") == 2;
            return threeCalls && noHandZero && matrixUsesCore && flightKeepsJump && othersDoNot;
        }

        [Fact]
        public void RootPatch_ThirdLockSourceSitsBetweenMeteorAndSlowGate()
        {
            Assert.True(LockSourceOrderInvariant(RootPrefixBody()),
                "施法锁必须排在「陨石锁之后、slow 减速门之前」（排到 slow 之后会被降级成 ×0.6 减速，红队 A-1 同款）");
        }

        [Fact]
        public void RootPatch_MovedAfterSlowGate_Mutation_IsCaughtByLock()
        {
            string body = RootPrefixBody();
            Assert.True(LockSourceOrderInvariant(body), "正本必须先是绿的");

            const string anchor = "if (TrueFormCastRuntime.IsLocking(__instance))";
            int at = body.IndexOf(anchor, StringComparison.Ordinal);
            Assert.True(at > 0);
            // 变异：把整个施法锁分支（到其 return; 为止）挪到 slow 门之后
            int ret = body.IndexOf("return;", at, StringComparison.Ordinal);
            Assert.True(ret > at);
            int end = body.IndexOf("}", ret, StringComparison.Ordinal) + 1;
            string branch = body.Substring(at, end - at);
            string without = body.Remove(at, end - at);
            int slow = without.IndexOf("if (!SkillProjectiles.IsRooting) return;", StringComparison.Ordinal);
            Assert.True(slow > 0);
            string mutated = without.Insert(slow, branch + "\n                ");

            Assert.Contains(anchor, mutated);                                     // 自证变异真的发生（分支还在，位置变了）
            Assert.True(mutated.IndexOf(anchor, StringComparison.Ordinal) > mutated.IndexOf("SkillProjectiles.IsSlowRooting", StringComparison.Ordinal));
            Assert.False(LockSourceOrderInvariant(mutated), "施法锁挪到 slow 门之后，顺序锁必须判红");
        }

        [Fact]
        public void RootPatch_MissingCastLockBranch_Mutation_IsCaughtByLock()
        {
            string body = RootPrefixBody();
            string mutated = body.Replace("if (TrueFormCastRuntime.IsLocking(__instance))", "if (false)");

            Assert.DoesNotContain("if (TrueFormCastRuntime.IsLocking(__instance))", mutated);  // 自证变异真的发生
            Assert.False(LockSourceOrderInvariant(mutated), "删掉施法锁分支后，顺序锁必须判红");
        }

        [Fact]
        public void RootPatch_AllThreeSourcesShareOneMatrix_NoSecondCopy()
        {
            Assert.True(SingleMatrixInvariant(RootPrefixBody(), LockMatrixBody()),
                "三个锁源必须共用 ApplyLockMatrix（矩阵只在 Core ChannelRootLockRules），分支内禁手写清零；"
                + "且只有施法锁传 preserveJump: __instance.m_flying");
        }

        [Fact]
        public void RootPatch_HandZeroedBranch_Mutation_IsCaughtByLock()
        {
            string body = RootPrefixBody();
            string matrix = LockMatrixBody();
            Assert.True(SingleMatrixInvariant(body, matrix), "正本必须先是绿的");

            // 变异：在施法锁分支里手写第二份清零（= 矩阵两份各写的老毛病）
            string mutated = body.Replace("preserveJump: __instance.m_flying);",
                "preserveJump: __instance.m_flying);\n                    jump = false;\n                    run = false;");

            Assert.Contains("jump = false;", mutated);                            // 自证变异真的发生
            Assert.False(SingleMatrixInvariant(mutated, matrix), "分支里手写清零后，单矩阵锁必须判红");
        }

        // ============================================================================================
        // ③ 源码锁：飞行让权（InputBlockedByUi）
        // ============================================================================================

        private static string FlightBlockedBody()
        {
            string src = SourceLockKit.StripComments(ReadSource("src", "TrueBodyFlight.cs"));
            return SourceLockKit.ExtractMethodBody(src, "private static bool InputBlockedByUi(Player player)");
        }

        private static string FlightResolveBody()
        {
            string src = SourceLockKit.StripComments(ReadSource("src", "TrueBodyFlight.cs"));
            return SourceLockKit.ExtractMethodBody(src, "private static TrueBodyFlightMove ResolveInput(Player player, FlightState st)");
        }

        /// <summary>飞行让权：施法锁进让权面、root 让权未被顶掉、且绝不碰 jump 通道。</summary>
        private static bool FlightYieldInvariant(string blockedBody, string resolveBody)
        {
            bool castLock = blockedBody.Contains("TrueFormCastRuntime.IsLocking(player)");
            bool keepsRoot = blockedBody.Contains("SkillProjectiles.IsRooting");
            bool noJumpTouch = !blockedBody.Contains("jump") && !blockedBody.Contains("Jump");
            bool noMoveWrite = !blockedBody.Contains("m_moveDir") && !blockedBody.Contains("SetVelocity");
            bool calledWithPlayer = resolveBody.Contains("InputBlockedByUi(player)");
            return castLock && keepsRoot && noJumpTouch && noMoveWrite && calledWithPlayer;
        }

        [Fact]
        public void Flight_YieldsToCastLock_WithoutTouchingJump()
        {
            Assert.True(FlightYieldInvariant(FlightBlockedBody(), FlightResolveBody()),
                "飞行让权面必须包含真身施法锁（否则一起飞就绕过地面锁），且只抹 forward/backward/run —— 不清 jump（防悬停断）");
        }

        [Fact]
        public void Flight_MissingCastLockSource_Mutation_IsCaughtByLock()
        {
            string body = FlightBlockedBody();
            string resolve = FlightResolveBody();
            string mutated = body.Replace(" || TrueFormCastRuntime.IsLocking(player)", "");

            Assert.DoesNotContain("TrueFormCastRuntime.IsLocking(player)", mutated);   // 自证变异真的发生
            Assert.False(FlightYieldInvariant(mutated, resolve), "删掉飞行侧施法锁源后，让权锁必须判红");
        }

        [Fact]
        public void Flight_ClearingJumpChannel_Mutation_IsCaughtByLock()
        {
            string body = FlightBlockedBody();
            string resolve = FlightResolveBody();
            Assert.True(FlightYieldInvariant(body, resolve), "正本必须先是绿的");

            // 变异：飞行让权时顺手把 jump 通道清掉（= 悬停/上升被打断，Q6 明确禁止）
            string mutated = body.Replace("if (UiModalStack.IsAnyOpen) return true;",
                "if (UiModalStack.IsAnyOpen) return true;\n            if (TrueFormCastRuntime.IsLocking(player)) player.m_jumpHold = false;");

            Assert.Contains("m_jumpHold", mutated);                                // 自证变异真的发生
            Assert.False(FlightYieldInvariant(mutated, resolve), "飞行侧去清 jump 通道后，让权锁必须判红");
        }

        [Fact]
        public void Flight_ResolveInputMissingPlayerArg_Mutation_IsCaughtByLock()
        {
            string body = FlightBlockedBody();
            string resolve = FlightResolveBody();
            string mutated = resolve.Replace("InputBlockedByUi(player)", "InputBlockedByUi()");

            Assert.Contains("InputBlockedByUi()", mutated);                            // 自证变异真的发生
            Assert.False(FlightYieldInvariant(body, mutated), "让权判定丢了施法者参数后，让权锁必须判红");
        }

        // ============================================================================================
        // ④ 位移技不被冻（红线：dash/dash_move 照常位移）
        // ============================================================================================

        [Fact]
        public void RootPatch_DoesNotTouchTransform_SoDashStillMoves()
        {
            // 位移技（anim_spec 的 dash:/back:、dash_move 投送、S06 闪烁）直接写 transform，
            // 不经 SetControls ⇒ 锁移动期间照常位移。锁实现里不许出现任何位置直写（否则位移技会被冻）。
            string body = RootPrefixBody();
            string matrix = LockMatrixBody();
            Assert.DoesNotContain("transform.position", body);
            Assert.DoesNotContain("transform.position", matrix);
            Assert.DoesNotContain("MoveCharacterSafely", body);
            Assert.DoesNotContain("SetVelocity", body);
        }
    }
}
