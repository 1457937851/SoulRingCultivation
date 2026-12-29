using System;
using System.IO;
using System.Runtime.CompilerServices;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 持续域（persistent_zone）**周期性脉冲环已删除**的负锁（原 C 波 S6 三把正锁规格驱动反转）。
    ///
    /// <para>历史：旧实现 `_nextRingAt` 每 0.75s（陷阱 1.1s）在 0.9R/0.65R 冒一圈 <c>DdNovaRing</c>。
    /// 尘拍板（Slice 10）：该周期脉冲环「不明所以」且与旋转法阵重叠，**整段已删**；由旋转法阵（带呼吸外圈环带）取代。
    /// 一次性爆炸（`FireTrap` 的 `fx_dynamite_explosion` + 一次 `DdNovaRing`、`Detonate` 爆炸环）保留。</para>
    ///
    /// <para>[规格同步 · 原 3 锁反转] 原锁①钉 0.75f 间隔、锁②钉推进行后 DdNovaRing.Spawn、锁③钉 0.9R——
    /// 现全部改为「不再存在」负锁；注释写明「尘拍板：周期脉冲环被旋转法阵取代已删（原 3 锁反转）」。</para>
    /// </summary>
    public sealed class ZoneRingVisualLockTests
    {
        // 尘拍板：周期脉冲环被旋转法阵取代已删（原 3 锁反转）。
        /// <summary>锁①（反转）：无周期脉冲状态与间隔推进（_nextRingAt / 0.75f / 1.1f 分支全删）。</summary>
        [Fact]
        public void SourceLock01_PeriodicRingIntervalRemoved()
        {
            string body = ZoneClassBody();
            Assert.DoesNotContain("_nextRingAt", body);
            Assert.DoesNotContain("0.75f", body);
            Assert.DoesNotContain("1.1f", body);
            Assert.DoesNotContain("_triggerOnEnter ? 0.4f : 0.5f", body);
        }

        // 尘拍板：周期脉冲环被旋转法阵取代已删（原 3 锁反转）。
        /// <summary>锁②（反转）：类体内不再有周期 DdNovaRing；仅保留陷阱引爆的一次性爆炸环（恰 1 处）。</summary>
        [Fact]
        public void SourceLock02_PeriodicNovaRingRemoved_OnlyOneShotTrapExplosionKept()
        {
            string body = ZoneClassBody();
            Assert.DoesNotContain("visualRadius", body);
            Assert.Equal(1, CountOf(body, "DdNovaRing.Spawn("));
            Assert.Contains("DdNovaRing.Spawn(transform.position, _shockColor, _radius, ZoneCircleRules.OverloadBurstShockwaveSeconds);", body);   // FireTrap 一次性引爆（Slice 11 改元素色冲击波）
            // [规格同步 · Slice 11] 冲击波不得再用表现色 _vfxColor（元素色单源/回退年份色 _shockColor）
            Assert.DoesNotContain("DdNovaRing.Spawn(transform.position, _vfxColor", body);
        }

        // 尘拍板：周期脉冲环被旋转法阵取代已删（原 3 锁反转）。
        /// <summary>锁③（反转）：周期环的 0.9R/0.65R 视觉半径表达式已删。</summary>
        [Fact]
        public void SourceLock03_PeriodicRingVisualRadiusRemoved()
        {
            string body = ZoneClassBody();
            Assert.DoesNotContain("_radius * 0.9f", body);
            Assert.DoesNotContain("_radius * 0.65f", body);
            Assert.DoesNotContain("visualRadius", body);
        }

        // ============================================================================================
        // 工具
        // ============================================================================================

        /// <summary>只取 DdPersistentZone 类体（剔注释，避免其它类的 DdNovaRing 干扰）。</summary>
        private static string ZoneClassBody()
        {
            string text = SourceLockKit.StripComments(ReadSource("src", "SkillPrimitiveComponents.cs"));
            int start = text.IndexOf("public sealed class DdPersistentZone", StringComparison.Ordinal);
            Assert.True(start >= 0, "找不到 DdPersistentZone");
            int end = text.IndexOf("public static class SkillDashSweep", start, StringComparison.Ordinal);
            Assert.True(end > start, "找不到 DdPersistentZone 类尾锚点");
            return text.Substring(start, end - start);
        }

        private static int CountOf(string text, string needle)
        {
            int n = 0;
            int i = 0;
            while (true)
            {
                int at = text.IndexOf(needle, i, StringComparison.Ordinal);
                if (at < 0) return n;
                n++;
                i = at + needle.Length;
            }
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            for (int i = 0; i < parts.Length; i++) path = Path.Combine(path, parts[i]);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
