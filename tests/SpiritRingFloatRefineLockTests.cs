using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 2026-12-22 尘拍板「魂环浮起精细化」宿主接线源码锁（Core 规则真值表见 <see cref="SpiritRingFloatRulesTests"/>）：
    ///   · 浮起期间放大（pose.Scale 乘到盘面缩放，回落恢复 1×）；
    ///   · 浮起期间快速旋转（pose.SpinDegPerSecond 累加 _yaw，回落减速归位；仍显式写朝向防真身竖立姿态带入）；
    ///   · 发亮只靠魂环自身 glow 层亮度脉冲（ApplyFloatAlpha 的 glowPulse 通道）；
    ///   · 2026-12-22 真机反馈：柔光晕盘（float_halo 加法盘）已整块删除 —— 负锁宿主不得再出现 halo 接线/渲染器；
    ///   · 本地 / 远端共用同一宿主路径（SpiritRingFloat.OnSkillCast / OnRemoteSkillCast 都汇入 FloatForPlayer）。
    /// </summary>
    public sealed class SpiritRingFloatRefineLockTests
    {
        [Fact]
        public void SyncFloatUpState_AppliesScaleSpinAndGlowPulse_NoHalo()
        {
            string src = ReadStripped("src", "SoulRingVisual.cs");
            string body = SourceLockKit.ExtractMethodBody(src, "private void SyncFloatUpState()");
            // 放大：倍率乘到盘面缩放（回落 pose.Scale=1 ⇒ 恢复 1×）
            Assert.Contains("float floatScale = Mathf.Max(0.01f, pose.Scale);", body);
            Assert.Contains("lsx *= floatScale;", body);
            Assert.Contains("lsy *= floatScale;", body);
            Assert.Contains("lsz *= floatScale;", body);
            Assert.Contains("ApplyOwnDiscScale(lsx, lsy, lsz, _activeBandCenterNorm);", body);
            // 快转：自转角按姿态转速累加（回档仍由本控制器写，且显式水平朝向）
            Assert.Contains("_yaw = Mathf.Repeat(_yaw + pose.SpinDegPerSecond * Time.deltaTime, 360f);", body);
            Assert.Contains("transform.localRotation = Quaternion.Euler(0f, _yaw, 0f);", body);
            // 发亮只保留魂环自身 glow 层亮度脉冲
            Assert.Contains("float glowPulse = pose.GlowPulse;", body);
            Assert.Contains("ApplyFloatAlpha(pose.Alpha, glowPulse);", body);
            // 负锁：浮起路径不再有柔光晕盘跟随调用
            Assert.DoesNotContain("ApplyFloatHalo", body);
            Assert.DoesNotContain("Halo", body);
        }

        [Fact]
        public void FloatHalo_Removed_NoHaloArtifactsInHost()
        {
            // 2026-12-22 真机反馈「发光怎么是泛光？太丑了」：浮起柔光晕盘已整块删除（字段/方法/子物件名/姿态字段消费）
            string src = ReadStripped("src", "SoulRingVisual.cs");
            Assert.DoesNotContain("ApplyFloatHalo", src);
            Assert.DoesNotContain("EnsureFloatHalo", src);
            Assert.DoesNotContain("_haloGo", src);
            Assert.DoesNotContain("_haloT", src);
            Assert.DoesNotContain("_haloRenderer", src);
            Assert.DoesNotContain("_haloMaterial", src);
            Assert.DoesNotContain("_haloColorProp", src);
            Assert.DoesNotContain("_haloBaseTint", src);
            Assert.DoesNotContain("float_halo", src);
            Assert.DoesNotContain("HaloAlpha", src);
            Assert.DoesNotContain("HaloRadiusMeters", src);

            // 强制结束浮起（EndFloatUp）：只复位浮起状态，不再有光晕渲染器要关
            string end = SourceLockKit.ExtractMethodBody(src, "public void EndFloatUp()");
            Assert.Contains("_floatStartTime = -1f;", end);
            Assert.Contains("_floatMode = FloatMode.None;", end);
            Assert.DoesNotContain("_halo", end);

            // 魂环自身 glow 层的亮度脉冲保持（glow 加色材质 RGB × 脉冲强度，绝不被顺手删掉）
            string apply = SourceLockKit.ExtractMethodBody(src, "private void ApplyFloatAlpha(float alpha, float glowPulse)");
            Assert.Contains("float p = Mathf.Clamp01(glowPulse);", apply);
            Assert.Contains("g = new Color(g.r * p, g.g * p, g.b * p, g.a * a);", apply);
        }

        [Fact]
        public void LocalAndRemoteFloat_ShareOneHostPath()
        {
            string src = ReadStripped("src", "SpiritRingFloat.cs");
            string local = SourceLockKit.ExtractMethodBody(src, "public static void OnSkillCast(SoulState soul, LearnedSkill skill, Player player)");
            string remote = SourceLockKit.ExtractMethodBody(src, "public static void OnRemoteSkillCast(Player player, int order, int slot, int[] ringYears)");
            Assert.Contains("FloatForPlayer(player, index, ringCount, year);", local);
            Assert.Contains("FloatForPlayer(player, index, ringCount, year);", remote);
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static string ReadStripped(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            string raw = File.ReadAllText(path, Encoding.UTF8).Replace("\r\n", "\n");
            return SourceLockKit.StripComments(raw);
        }
    }
}
