using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 批 3 · S3 · P1-6：`distance_mode=input_direction`（移动方向位移，瞬步跟 WASD）。
    ///
    /// 锁面：
    ///   ① 词表/解析：wire 表含 input_direction + 双向解析（值与 <see cref="SkillDistanceMode"/> 闭集一致）；
    ///   ② 距离解算：input_direction 的距离 = 上限（方向分支不碰距离语义）；
    ///   ③ 方向谓词（M6 核心锁）：<see cref="SkillDisplacementRules.ShouldUseInputDirection"/> 是 Core 唯一谓词，
    ///      同一 plan 形状下 aim_point / fixed / to_target 三值必须恒 false（防「只判投送形态」回归成 R1 的错）；
    ///   ④ 源码锁：<c>GetMoveDir(</c> 在 src/ 只有 1 处（唯一读点）；ResolveDashDir 内无 "input_direction" 字面量。
    /// </summary>
    public sealed class SkillInputDirectionTests
    {
        [Fact]
        public void WireNames_HasInputDirection()
        {
            Assert.Contains("input_direction", SkillDisplacementRules.DistanceModeWireNames);
            Assert.Equal(4, SkillDisplacementRules.DistanceModeWireNames.Count);
            Assert.Equal("input_direction", SkillDisplacementRules.ToWire(SkillDistanceMode.InputDirection));

            SkillDistanceMode mode;
            Assert.True(SkillDisplacementRules.TryParseDistanceMode("input_direction", out mode));
            Assert.Equal(SkillDistanceMode.InputDirection, mode);
            Assert.True(SkillDisplacementRules.TryParseDistanceMode("input-direction", out mode));
            Assert.Equal(SkillDistanceMode.InputDirection, mode);
        }

        [Fact]
        public void ParseInputDirection()
        {
            SkillDisplacementSpec spec;
            string error;
            Assert.True(SkillDisplacementRules.TryResolve("distance_mode=input_direction", out spec, out error), error);
            Assert.True(spec.HasDistanceMode);
            Assert.Equal(SkillDistanceMode.InputDirection, spec.DistanceMode);

            // 下划线/连字符/混合大小写宽容口径与其余三态一致（NormalizeToken 剥非字母数字再小写）；
            // 注意：参数语法层只放行小写标识符（[a-z_][a-z0-9_]*），宽容形态只能直调 TryParseDistanceMode
            SkillDistanceMode mode;
            Assert.True(SkillDisplacementRules.TryParseDistanceMode("Input_Direction", out mode));
            Assert.Equal(SkillDistanceMode.InputDirection, mode);
            Assert.True(SkillDisplacementRules.TryParseDistanceMode("input-direction", out mode));
            Assert.Equal(SkillDistanceMode.InputDirection, mode);
            Assert.True(SkillDisplacementRules.TryResolve("distance_mode=inputdirection", out spec, out error), error);
            Assert.Equal(SkillDistanceMode.InputDirection, spec.DistanceMode);

            // 非法值仍拒（不静默回落 fixed）
            Assert.False(SkillDisplacementRules.TryResolve("distance_mode=wasd", out spec, out error));
            Assert.NotNull(error);
        }

        [Fact]
        public void ResolveTravelDistance_InputDirection_UsesCap()
        {
            // 方向分支不碰距离：距离 = 上限（与 fixed 同解），不受瞄准点/目标距离影响
            float resolved = SkillDisplacementRules.ResolveTravelDistance(
                SkillDistanceMode.InputDirection, configuredMax: 8f, aimDistance: 3f, targetDistance: 2f, contactStopDistance: 0f);
            Assert.Equal(8f, resolved);

            // 短于下限仍归 0（原地）
            Assert.Equal(0f, SkillDisplacementRules.ResolveTravelDistance(
                SkillDistanceMode.InputDirection, 0.2f, 0f, 0f, 0f));
        }

        [Fact]
        public void DirectionPredicate_TrueOnlyForInputDirection()
        {
            // M6 核心锁：同一 plan 形状（dash_move）下，aim_point / fixed / to_target 三条都必须 false；
            // 非 dash_move 投送即使写了 input_direction 也必须 false（共享投送键不越权消费）。
            var input = new SkillDisplacementSpec(SkillDistanceMode.InputDirection, true, SkillDestinationMode.None, false);
            var aim = new SkillDisplacementSpec(SkillDistanceMode.AimPoint, true, SkillDestinationMode.None, false);
            var fixedSpec = new SkillDisplacementSpec(SkillDistanceMode.Fixed, true, SkillDestinationMode.None, false);
            var toTarget = new SkillDisplacementSpec(SkillDistanceMode.ToTarget, true, SkillDestinationMode.None, false);
            var unwritten = new SkillDisplacementSpec(SkillDistanceMode.InputDirection, false, SkillDestinationMode.None, false);

            Assert.True(SkillDisplacementRules.ShouldUseInputDirection(SkillDelivery.DashMove, input));
            Assert.False(SkillDisplacementRules.ShouldUseInputDirection(SkillDelivery.DashMove, aim));
            Assert.False(SkillDisplacementRules.ShouldUseInputDirection(SkillDelivery.DashMove, fixedSpec));
            Assert.False(SkillDisplacementRules.ShouldUseInputDirection(SkillDelivery.DashMove, toTarget));
            Assert.False(SkillDisplacementRules.ShouldUseInputDirection(SkillDelivery.DashMove, unwritten));

            foreach (SkillDelivery delivery in new[] { SkillDelivery.Instant, SkillDelivery.Projectile, SkillDelivery.ChannelHold,
                SkillDelivery.Empower, SkillDelivery.PersistentZone, SkillDelivery.ReactiveWindow })
            {
                Assert.False(SkillDisplacementRules.ShouldUseInputDirection(delivery, input), delivery + " 不应消费 input_direction");
            }

            // 源码锁（同一例内）：① GetMoveDir 唯一读点（src/ 全目录只出现 1 次——ResolveDashDir 的分支内）；
            // ② ResolveDashDir 内禁 "input_direction" 字面量：方向分支必须经 TryResolve + 谓词单源。
            string components = Code("src", "SkillPrimitiveComponents.cs");
            Assert.Equal(1, CountOf(components, "GetMoveDir("));
            string dirBody = SourceLockKit.ExtractMethodBody(components, "public static Vector3 ResolveDashDir(");
            Assert.DoesNotContain("input_direction", dirBody);
            Assert.Contains("SkillDisplacementRules.ShouldUseInputDirection(", dirBody);
            Assert.Contains("SkillDisplacementRules.TryResolve(", dirBody);
        }

        private static string Code(string folder, string file, [CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            string root = Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
            string full = Path.Combine(root, folder, file);
            Assert.True(File.Exists(full), "找不到源码：" + full);
            return SourceLockKit.StripComments(File.ReadAllText(full));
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
    }
}
