using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // P2 波 · 片 3 · P2-4「技能内背刺 + 敌人身后落点」——Core 8 例（p2-wave-spec §3.6）。
    // 规则单源 = SkillBackstabRules（旗标名/语义口子）+ SkillDisplacementRules（behind_target 值域与身后几何）；
    // 宿主接线（PassiveRuntime/CombatPatches/TraversalRuntime）由本文件内的源码锁钉住（tests 只引用 Core）。
    public sealed class SkillBackstabRulesTests
    {
        private const float Eps = 1e-4f;

        // ---------------- 行为用例 ----------------

        [Fact]
        public void ResolveBehindPoint_OppositeFacing()
        {
            // 目标在 (10,20) 朝北 (0,1)：身后 = 南侧 半径 1 + 1.2 余量 = 2.2m ⇒ (10, 17.8)
            DdVec3 p = SkillDisplacementRules.ResolveBehindPoint(10f, 20f, 0f, 1f, 15f, 1f);
            Assert.Equal(10f, p.X, 4);
            Assert.Equal(17.8f, p.Z, 4);

            // 朝东 (1,0)：身后在西 ⇒ x 减 2.2
            DdVec3 e = SkillDisplacementRules.ResolveBehindPoint(10f, 20f, 1f, 0f, 15f, 1f);
            Assert.Equal(7.8f, e.X, 4);
            Assert.Equal(20f, e.Z, 4);

            // 背距取 min(distance, radius + 1.2)：distance 只有 0.5 时贴得更近（不吃 15m）
            DdVec3 near = SkillDisplacementRules.ResolveBehindPoint(10f, 20f, 0f, 1f, 0.5f, 1f);
            Assert.Equal(19.5f, near.Z, 4);

            // 非归一朝向（0,4）结果与单位向量一致（内部归一）
            DdVec3 scaled = SkillDisplacementRules.ResolveBehindPoint(10f, 20f, 0f, 4f, 15f, 1f);
            Assert.Equal(17.8f, scaled.Z, 4);
        }

        [Fact]
        public void ResolveBehindPoint_ZeroDistance_NoNaN()
        {
            // 距离 0 ⇒ 原地（不是 NaN、不是负零穿屏）
            DdVec3 zero = SkillDisplacementRules.ResolveBehindPoint(3f, -4f, 0f, 1f, 0f, 1f);
            Assert.Equal(3f, zero.X, 4);
            Assert.Equal(-4f, zero.Z, 4);
            Assert.False(float.IsNaN(zero.X) || float.IsNaN(zero.Z));

            // 脏距离（NaN/负）⇒ 同样原地
            Assert.Equal(-4f, SkillDisplacementRules.ResolveBehindPoint(3f, -4f, 0f, 1f, float.NaN, 1f).Z, 4);
            Assert.Equal(-4f, SkillDisplacementRules.ResolveBehindPoint(3f, -4f, 0f, 1f, -3f, 1f).Z, 4);

            // 零朝向（未初始化的 forward）⇒ 原地，绝不 0/0 出 NaN
            DdVec3 noFacing = SkillDisplacementRules.ResolveBehindPoint(3f, -4f, 0f, 0f, 15f, 1f);
            Assert.Equal(3f, noFacing.X, 4);
            Assert.Equal(-4f, noFacing.Z, 4);
            Assert.False(float.IsNaN(noFacing.X) || float.IsNaN(noFacing.Z));

            // 半径脏值（NaN/负）⇒ 按 0 半径处理（仍留 1.2m 余量）
            DdVec3 dirtyRadius = SkillDisplacementRules.ResolveBehindPoint(0f, 0f, 0f, 1f, 15f, float.NaN);
            Assert.Equal(-1.2f, dirtyRadius.Z, 4);
        }

        [Fact]
        public void ResolveBehindPoint_KeepsHorizontalOnly()
        {
            // 纯水平：返回点 Y 恒 0（宿主自己贴目标 y，禁把目标高度混进几何）
            DdVec3 p = SkillDisplacementRules.ResolveBehindPoint(5f, 5f, 0.6f, 0.8f, 15f, 0.5f);
            Assert.Equal(0f, p.Y, 4);
            // 单位朝向 (0.6,0.8), 背距 = 0.5+1.2 = 1.7 ⇒ 目标点 - 1.02 / 1.36
            Assert.Equal(5f - 0.6f * 1.7f, p.X, 4);
            Assert.Equal(5f - 0.8f * 1.7f, p.Z, 4);
            Assert.True(Math.Abs(p.X) < 1000f && Math.Abs(p.Z) < 1000f);
        }

        [Fact]
        public void DestinationMode_BehindTarget_RoundTrip()
        {
            Assert.Equal("behind_target", SkillDisplacementRules.ToWire(SkillDestinationMode.BehindTarget));

            SkillDestinationMode parsed;
            Assert.True(SkillDisplacementRules.TryParseDestinationMode("behind_target", out parsed));
            Assert.Equal(SkillDestinationMode.BehindTarget, parsed);
            // 宽容口径与既有值一致：大小写/下划线/连字符不敏感
            Assert.True(SkillDisplacementRules.TryParseDestinationMode("BehindTarget", out parsed));
            Assert.Equal(SkillDestinationMode.BehindTarget, parsed);
            Assert.True(SkillDisplacementRules.TryParseDestinationMode("behind-target", out parsed));
            Assert.Equal(SkillDestinationMode.BehindTarget, parsed);
            // 枚举值新端点 = 6（旧 0..5 一个不挪，序列化/存档口径零漂移）
            Assert.Equal(6, (int)SkillDestinationMode.BehindTarget);
        }

        [Fact]
        public void DestinationModeWireNames_Count_8()
        {
            IReadOnlyList<string> names = SkillDisplacementRules.DestinationModeWireNames;
            Assert.Equal(8, names.Count);
            Assert.Equal("behind_target", names[names.Count - 1]);
            // 与 ToWire 逐项对称（防「词表加了、ToWire 忘了」）
            for (int i = 0; i < names.Count; i++)
            {
                SkillDestinationMode mode;
                Assert.True(SkillDisplacementRules.TryParseDestinationMode(names[i], out mode), names[i]);
                Assert.Equal(names[i], SkillDisplacementRules.ToWire(mode));
            }
            Assert.Contains("behind_target", SkillDisplacementRules.DestinationModeWireList);
            // delivery 域解析真吃得下（数据面 W06_A01a 的写法）
            SkillDisplacementSpec spec;
            string error;
            Assert.True(SkillDisplacementRules.TryResolve("distance=15;destination_mode=behind_target", out spec, out error), error);
            Assert.Equal(SkillDestinationMode.BehindTarget, spec.DestinationMode);
            Assert.True(spec.Teleports);
        }

        [Fact]
        public void ForcesBackstab_FlagName_Stable()
        {
            // 旗标名 = 数据侧 set_cooldown_or_flag 的 flag 原文（改名字就是换包，必须显式红）
            Assert.Equal("dd_force_backstab", SkillBackstabRules.FlagForceBackstab);
            Assert.True(SkillBackstabRules.ForcesBackstab(true));
            Assert.False(SkillBackstabRules.ForcesBackstab(false));
            // 语义口子：规则文件只认旗标布尔，不自己判位置/不写阈值
            string rules = SourceLockKit.StripComments(ReadSource("src", "Core", "SkillBackstabRules.cs"));
            Assert.DoesNotContain("0.5f", rules);
            Assert.DoesNotContain("ComputeBackstabDot", rules);
        }

        [Fact]
        public void BackstabThreshold_SingleSource()
        {
            // 阈值单源：PassiveEngine 的判据表达式就是唯一一份，规则文件与宿主运行时都禁抄 0.5f
            Assert.Equal(0.5f, PassiveEngineRules.BackstabDotThreshold);
            string engine = ReadSource("src", "Core", "PassiveEngine.cs");
            Assert.Contains("ev.HasBackstabFlag || ev.TargetFacingDot > PassiveEngineRules.BackstabDotThreshold", engine);
            Assert.Equal(0, CountOccurrences(engine, "TargetFacingDot > 0.5f"));

            string runtime = ReadSource("src", "SkillBackstabRuntime.cs");
            Assert.DoesNotContain("0.5f", runtime);
            Assert.Contains("SkillBackstabRules.FlagForceBackstab", runtime);

            // 死输入已接活：PassiveRuntime 里 `HasBackstabFlag = false` 必须清零
            string passive = ReadSource("src", "PassiveRuntime.cs");
            Assert.Equal(0, CountOccurrences(passive, "HasBackstabFlag = false"));
            Assert.Equal(1, CountOccurrences(passive, "HasBackstabFlag = SkillBackstabRuntime.IsForced(soul)"));

            // 强制背刺只喂既有判定：EvaluateAndApplyBackstab 调用点全仓 == 1（禁第二调用点 = 禁双结算）
            string allSrc = ReadAllSources();
            Assert.Equal(2, CountOccurrences(allSrc, "EvaluateAndApplyBackstab("));   // 1 定义 + 1 调用
            Assert.Equal(1, CountOccurrences(allSrc, "= PassiveRuntime.EvaluateAndApplyBackstab("));

            // `HasBackstabFlag = true` 只允许两处预览（PassiveRuntime 预览段 + RingArchiveAndBoneTabRules）
            Assert.Equal(1, CountOccurrences(passive, "HasBackstabFlag = true"));
            Assert.Equal(1, CountOccurrences(ReadSource("src", "Core", "RingArchiveAndBoneTabRules.cs"), "HasBackstabFlag = true"));
            Assert.Equal(2, CountOccurrences(allSrc, "HasBackstabFlag = true"));

            // 出伤核销点存在（一击一次）：消费调用在 CombatPatches 本地玩家分支
            Assert.Contains("SkillBackstabRuntime.ConsumeOnHit(soulAtk);", ReadSource("src", "CombatPatches.cs"));
        }

        [Fact]
        public void TeleportDestinationWireNames_Unchanged()
        {
            // teleport_targets 四态（to_caster 保留：拉人能力本体，尘 2026-12-09 推翻 C18）：
            // behind_target / to_throw_mark / to_marked_point_plain 都是**自身位移**目的地，禁被误放宽成「把别人传过去」
            IReadOnlyList<string> teleport = SkillDisplacementRules.TeleportDestinationWireNames;
            Assert.Equal(4, teleport.Count);
            Assert.Contains("to_caster", teleport);
            Assert.DoesNotContain("behind_target", teleport);
            Assert.DoesNotContain("none", teleport);
            Assert.DoesNotContain("to_throw_mark", teleport);
            Assert.DoesNotContain("to_marked_point_plain", teleport);
            for (int i = 0; i < teleport.Count; i++)
            {
                Assert.Contains(teleport[i], SkillDisplacementRules.DestinationModeWireNames);
            }

            // 宿主落点分支唯一：ResolveTeleportDestination 内 case BehindTarget 恰 1 处
            string traversal = ReadSource("src", "TraversalRuntime.cs");
            Assert.Equal(1, CountOccurrences(traversal, "case SkillDestinationMode.BehindTarget:"));
            string body = SourceLockKit.ExtractMethodBody(traversal,
                "private static Vector3 ResolveTeleportDestination(");
            Assert.Contains("case SkillDestinationMode.BehindTarget:", body);
            // 无主目标回落瞄准点 + 提示一次（T6：不整发拒绝）
            Assert.Contains("Character behind = PrimaryTarget(ctx);", body);
            Assert.Contains("L.F(\"traverse_behind_no_target\"", body);
            Assert.Contains("SkillDisplacementRules.ResolveBehindPoint(", body);
        }

        // ---------------- 助手 ----------------

        private static string ReadAllSources()
        {
            var sb = new StringBuilder();
            string srcRoot = Path.Combine(RepoRoot(), "src");
            foreach (string file in Directory.GetFiles(srcRoot, "*.cs", SearchOption.AllDirectories))
            {
                sb.Append(File.ReadAllText(file)).Append('\n');
            }
            return sb.ToString();
        }

        private static int CountOccurrences(string text, string needle)
        {
            if (string.IsNullOrEmpty(needle)) return 0;
            int count = 0;
            int idx = 0;
            while ((idx = text.IndexOf(needle, idx, StringComparison.Ordinal)) >= 0)
            {
                count++;
                idx += needle.Length;
            }
            return count;
        }

        private static string ReadSource(params string[] parts)
        {
            return File.ReadAllText(Path.Combine(RepoRoot(), Path.Combine(parts))).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
