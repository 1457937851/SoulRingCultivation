using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// P2 波 · 片 1b · P2-8「高亮敌对生物」锁定测试（p2-wave-spec §6.6）。
    ///
    /// 分两层：
    /// ① 纯核心规则（SkillEagleEyeRules）：窗口判据三层（Armed / 白名单 / 时间·次数约束）+ 摘除判据；
    /// ② 源码锁：权威源唯一（SnapshotActive 1 处）、禁自持 TTL（无 `Time.time -`）、
    ///    对象/材质纪律（new GameObject 1 处、材质必销毁）、接线唯一（DouluoDalu 每拍调 1 处 + 退世界清 1 处）、
    ///    零旗标通道（两文件里 set_cooldown_or_flag / PeekFlag 计数 0）。
    /// 源码锁统一先剔注释（仓库教训：注释里的同样字样会误命中）。
    /// 本文件是「高亮不随窗口灭」「id 白名单漏」两条变异的证伪点。
    /// </summary>
    public sealed class SkillEagleEyeRulesTests
    {
        // ============================================================================================
        // ① 纯核心规则（规格 §6.6 用例 1-6）
        // ============================================================================================

        [Fact]
        public void IsHighlightWindow_TimeLimitedExpired_False()
        {
            // 时间窗：窗内亮、到点即灭（now == ExpireAt 也算灭：窗口到期是闭区间右端点之外）
            Assert.True(SkillEagleEyeRules.IsHighlightWindow(TimeWindow("W07_A05a", expireAt: 112f), 100f));
            Assert.True(SkillEagleEyeRules.IsHighlightWindow(TimeWindow("W07_A05a", expireAt: 112f), 111.9f));
            Assert.False(SkillEagleEyeRules.IsHighlightWindow(TimeWindow("W07_A05a", expireAt: 112f), 112f));
            Assert.False(SkillEagleEyeRules.IsHighlightWindow(TimeWindow("W07_A05a", expireAt: 112f), 200f));
            // 脏时钟 fail-closed（NaN 比较恒假 ⇒ 不亮，绝不「NaN 当无限长」）
            Assert.False(SkillEagleEyeRules.IsHighlightWindow(TimeWindow("W07_A05a", expireAt: 112f), float.NaN));
            // 未武装的条目恒不亮
            SkillEmpowerState none = SkillEmpowerState.None;
            Assert.False(SkillEagleEyeRules.IsHighlightWindow(none, 100f));
        }

        [Fact]
        public void IsHighlightWindow_ArmedButOtherSkill_False()
        {
            // 白名单生效：别的 empower 技（破军剑势 W01_A01a 之类）窗口开着也不得点亮
            Assert.False(SkillEagleEyeRules.IsHighlightWindow(TimeWindow("W01_A01a", expireAt: 112f), 100f));
            Assert.False(SkillEagleEyeRules.IsHighlightWindow(TimeWindow("", expireAt: 112f), 100f));
            // 白名单正控 + 逐字符 Ordinal（大小写不同即不在表内）
            Assert.True(SkillEagleEyeRules.IsHighlightWindow(TimeWindow("W07_A05a", expireAt: 112f), 100f));
            Assert.False(SkillEagleEyeRules.IsHighlightWindow(TimeWindow("w07_a05a", expireAt: 112f), 100f));
            Assert.True(SkillEagleEyeRules.IsHighlightSkill("W07_A05a"));
            Assert.Single(SkillEagleEyeRules.HighlightEmpowerSkillIds);
        }

        [Fact]
        public void IsHighlightWindow_CountLimitedRemainingZero_False()
        {
            // 次数窗：剩余 >0 亮，扣到 0 即灭（与时间窗同权）
            Assert.True(SkillEagleEyeRules.IsHighlightWindow(CountWindow("W07_A05a", remaining: 3), 100f));
            Assert.False(SkillEagleEyeRules.IsHighlightWindow(CountWindow("W07_A05a", remaining: 0), 100f));
            // 双不限窗口：Armed 即亮（灭它的责任人只有关闭路径，本层不猜时长）
            SkillEmpowerState forever = new SkillEmpowerState(
                true, "W07_A05a", 5, false, 0f, false, 0, WeaponFilter(), null, 0f, 0, 0f, 1f, 100f);
            Assert.True(SkillEagleEyeRules.IsHighlightWindow(forever, 9999f));
        }

        [Fact]
        public void AnyHighlightWindow_EmptyList_False()
        {
            Assert.False(SkillEagleEyeRules.AnyHighlightWindow(null, 100f));
            Assert.False(SkillEagleEyeRules.AnyHighlightWindow(new List<SkillEmpowerState>(), 100f));

            // 混窗：只有非白名单技在窗 ⇒ 不亮；只要有一条白名单技在窗 ⇒ 亮
            var others = new List<SkillEmpowerState>
            {
                TimeWindow("W01_A01a", 112f),
                TimeWindow("W01_A01b", 112f),
            };
            Assert.False(SkillEagleEyeRules.AnyHighlightWindow(others, 100f));
            others.Add(TimeWindow("W07_A05a", 112f));
            Assert.True(SkillEagleEyeRules.AnyHighlightWindow(others, 100f));
            // 三条都过期 ⇒ 又灭回去（权威 = 窗口，不是列表非空）
            Assert.False(SkillEagleEyeRules.AnyHighlightWindow(others, 200f));
        }

        [Fact]
        public void ShouldDrop_DeathAndBeyondKeep()
        {
            // 窗口灭 ⇒ 无条件摘（哪怕目标就在脚边、哪怕还活着）
            Assert.True(SkillEagleEyeRules.ShouldDrop(false, 0f, false));
            Assert.True(SkillEagleEyeRules.ShouldDrop(true, 0f, false));
            // 目标死 ⇒ 摘
            Assert.True(SkillEagleEyeRules.ShouldDrop(true, 5f, true));
            // 滞回：新建只认 20m，摘除要超出 24m
            Assert.False(SkillEagleEyeRules.ShouldDrop(false, SkillEagleEyeRules.RadiusMeters, true));
            Assert.False(SkillEagleEyeRules.ShouldDrop(false, SkillEagleEyeRules.KeepRadiusMeters, true));
            Assert.True(SkillEagleEyeRules.ShouldDrop(false, SkillEagleEyeRules.KeepRadiusMeters + 0.1f, true));
            // 两个半径必须拉开（等于就退化成无滞回，20m 边缘会每拍增删）
            Assert.True(SkillEagleEyeRules.KeepRadiusMeters > SkillEagleEyeRules.RadiusMeters);
        }

        [Fact]
        public void Constants_SingleSource()
        {
            Assert.Equal(20f, SkillEagleEyeRules.RadiusMeters);
            Assert.Equal(24f, SkillEagleEyeRules.KeepRadiusMeters);
            Assert.Equal(24, SkillEagleEyeRules.MaxMarkers);

            // 三个数只在 Core 规则里：宿主运行时不写第二份字面量（改一个数只改一处）。
            // KeepRadius 的消费点在 Core 的 ShouldDrop 里 —— 宿主只需要喂「当前水平距」，不该也拿不到这个数。
            string runtime = SourceLockKit.StripComments(ReadSource("src", "EnemyHighlightRuntime.cs"));
            Assert.Contains("SkillEagleEyeRules.RadiusMeters", runtime);
            Assert.Contains("SkillEagleEyeRules.MaxMarkers", runtime);
            Assert.DoesNotContain("KeepRadius", runtime);
            Assert.DoesNotContain("20f", runtime);
            Assert.DoesNotContain("24f", runtime);
            Assert.DoesNotContain("24;", runtime);
        }

        // ============================================================================================
        // ② 源码锁（权威源 / 不自持 TTL / 对象与材质纪律 / 接线唯一 / 零旗标通道）
        // ============================================================================================

        [Fact]
        public void SourceLock_AuthoritativeWindowOnly()
        {
            string rules = SourceLockKit.StripComments(ReadSource("src", "Core", "SkillEagleEyeRules.cs"));
            string runtime = SourceLockKit.StripComments(ReadSource("src", "EnemyHighlightRuntime.cs"));
            string plugin = SourceLockKit.StripComments(ReadSource("src", "DouluoDalu.cs"));

            // ① 权威源唯一：SnapshotActive 只在本运行时里调 1 处
            Assert.Equal(1, CountOccurrences(runtime, "SkillEmpowerRuntime.SnapshotActive("));
            Assert.Equal(0, CountOccurrences(rules, "SkillEmpowerRuntime."));

            // ② 禁自持 TTL：不得出现「记起始时刻再减」的形态（权威是窗口，不是本地倒计时）
            Assert.DoesNotContain("Time.time -", runtime);
            Assert.DoesNotContain("DateTime", runtime);
            Assert.DoesNotContain("Stopwatch", runtime);
            Assert.DoesNotContain("fireAt", runtime);
            Assert.DoesNotContain("remain", runtime);      // 连「剩余时长」的变量都不许有（那是第二份口径）

            // ⑤ 零旗标通道：证明本项不走 empower 永不执行的载荷（R1 方案已否决）
            Assert.DoesNotContain("set_cooldown_or_flag", rules);
            Assert.DoesNotContain("set_cooldown_or_flag", runtime);
            Assert.DoesNotContain("PeekFlag", rules);
            Assert.DoesNotContain("PeekFlag", runtime);

            // ④ 接线唯一：每拍 Tick 由 DouluoDalu 调 1 处，且落在 0.15s 节拍块内、BuffHalo 之后（同块同拍）
            int tickBlock = plugin.IndexOf("if (hudTimer >= 0.15f", StringComparison.Ordinal);
            Assert.True(tickBlock > 0, "找不到 0.15s 节拍块");
            int halo = plugin.IndexOf("BuffHaloRuntime.Tick(player, soul);", StringComparison.Ordinal);
            int eye = plugin.IndexOf("EnemyHighlightRuntime.Tick(player);", StringComparison.Ordinal);
            Assert.True(halo > tickBlock && eye > halo, "高亮对账必须在光环对账之后、同一块内");
            Assert.True(SourceLockKit.IsInsideBracedBlock(plugin, tickBlock, eye),
                "EnemyHighlightRuntime.Tick 不在 0.15s 节拍块内（会被每帧调或根本不被调）");
            Assert.Equal(1, CountOccurrences(plugin, "EnemyHighlightRuntime.Tick("));
            // 退世界清场唯一
            Assert.Equal(1, CountOccurrences(plugin, "EnemyHighlightRuntime.ResetOnExitWorld();"));

            // 纯视觉：零碰撞 / 零 ZDO / 零 RPC / 零结算 / 不碰 G2 文件面
            Assert.DoesNotContain("Collider", runtime);
            Assert.DoesNotContain("ZNetView", runtime);
            Assert.DoesNotContain("ZDO", runtime);
            Assert.DoesNotContain("RPC", runtime);
            Assert.DoesNotContain("SkillPrimitive", runtime);
            Assert.DoesNotContain("SoulSkillFx", runtime);
            // 敌对判据单源（禁自写一份敌我判定）
            Assert.Contains("SkillTargetSnapshot.IsHostileEnemy(player, c)", runtime);
        }

        [Fact]
        public void SourceLock_ObjectAndMaterialDiscipline()
        {
            string runtime = SourceLockKit.StripComments(ReadSource("src", "EnemyHighlightRuntime.cs"));

            // ③ 新建只在一处（CreateMarker），且每个标记的两份独占资源（GO + 材质）都必须被销毁
            Assert.Equal(1, CountOccurrences(runtime, "new GameObject("));
            Assert.Equal(1, CountOccurrences(runtime, "ProcAssets.GetGlowMaterial("));
            Assert.Equal(1, CountOccurrences(runtime, "ProcAssets.GetOrCreateUnitTorusMesh()"));
            Assert.Equal(2, CountOccurrences(runtime, "UnityEngine.Object.Destroy("));

            // 网格共享（禁每标记新建网格）；材质每标记一份 ⇒ 必须显式销毁
            Assert.Contains("filter.sharedMesh = ProcAssets.GetOrCreateUnitTorusMesh()", runtime);
            Assert.Contains("UnityEngine.Object.Destroy(marker.Mat)", runtime);
            Assert.Contains("UnityEngine.Object.Destroy(marker.Go)", runtime);

            // 窗口全灭时早退（T6 零开销：不许在无窗口时扫全表）
            int litAnchor = runtime.IndexOf("if (!lit)", StringComparison.Ordinal);
            int scan = runtime.IndexOf("Character.GetAllCharacters()", StringComparison.Ordinal);
            Assert.True(litAnchor > 0 && scan > litAnchor, "全表扫描必须排在「窗口亮不亮」判定之后");
        }

        // ============================================================================================
        // 夹具
        // ============================================================================================

        private static SkillEmpowerState TimeWindow(string skillId, float expireAt)
        {
            return new SkillEmpowerState(
                true, skillId, 5, true, expireAt, false, 0, WeaponFilter(), null, 0f, 0, 0f, 1f, 100f);
        }

        private static SkillEmpowerState CountWindow(string skillId, int remaining)
        {
            return new SkillEmpowerState(
                true, skillId, 5, false, 0f, true, remaining, WeaponFilter(), null, 0f, 0, 0f, 1f, 100f);
        }

        private static WeaponFilterSpec WeaponFilter()
        {
            return new WeaponFilterSpec(SkillDefWeaponFilter.Any, SkillWeaponHands.Any, 0);
        }

        private static int CountOccurrences(string text, string needle)
        {
            int count = 0;
            int at = 0;
            while (true)
            {
                int hit = text.IndexOf(needle, at, StringComparison.Ordinal);
                if (hit < 0) return count;
                count++;
                at = hit + needle.Length;
            }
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
    }
}
