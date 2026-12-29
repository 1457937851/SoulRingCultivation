using System;
using System.Collections.Generic;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // M7-05 切片二：武魂拟态（虚影替身）怪物音效 + 防重叠节流的 Core 纯函数测试。
    // 覆盖：叫声节流（窗口内跳/窗口外放/边界/零阈值/首次）、
    // 通用攻击 trigger 选型（禁猜名）、吼叫 clip 分类（禁猜名，关键词 + 回落）。
    // 切片十c：删魂技触发虚影后，攻击动画重启阈值/主动被动映射/攻击 clip 分类的纯函数与对应单测一并删除。
    public sealed class PhantomSkillTriggerTests
    {
        // ---------- 叫声节流（ShouldPlaySound） ----------

        [Fact]
        public void ShouldPlaySound_InsideThrottleWindow_Skips()
        {
            // 距上次叫声 0.3s < 0.8s 窗口 → 跳过（虚影照常显现）
            Assert.False(PhantomRules.ShouldPlaySound(0.3f, 0.8f));
        }

        [Fact]
        public void ShouldPlaySound_OutsideThrottleWindow_Allows()
        {
            Assert.True(PhantomRules.ShouldPlaySound(1.0f, 0.8f));
        }

        [Fact]
        public void ShouldPlaySound_ExactlyAtBoundary_Allows()
        {
            // 边界：>= 阈值即放行（含等于）
            Assert.True(PhantomRules.ShouldPlaySound(0.8f, 0.8f));
        }

        [Fact]
        public void ShouldPlaySound_ZeroThrottle_AlwaysAllows()
        {
            // 0 = 不节流，任何间隔（含 0）都放行
            Assert.True(PhantomRules.ShouldPlaySound(0f, 0f));
            Assert.True(PhantomRules.ShouldPlaySound(0f, -1f));
        }

        [Fact]
        public void ShouldPlaySound_FirstTimeNegativeElapsed_Allows()
        {
            // 首次（未记录，elapsed < 0）→ 放行
            Assert.True(PhantomRules.ShouldPlaySound(-1f, 0.8f));
        }

        [Fact]
        public void ShouldPlaySound_BogusClock_AllowsSafely()
        {
            // 时钟异常（NaN/Inf）→ 放行（安全侧，不吞音效）
            Assert.True(PhantomRules.ShouldPlaySound(float.NaN, 0.8f));
            Assert.True(PhantomRules.ShouldPlaySound(float.PositiveInfinity, 0.8f));
        }

        // ---------- 通用攻击 trigger 选型（禁猜名） ----------

        [Fact]
        public void PickAttackTrigger_PrefersFirstMeleeAttackTrigger()
        {
            Assert.Equal("attack", PhantomRules.PickAttackTrigger(new List<string> { "attack", "attack0" }));
        }

        [Fact]
        public void PickAttackTrigger_KeepsCustomAttackNames()
        {
            Assert.Equal("attack_bite", PhantomRules.PickAttackTrigger(new List<string> { "attack_bite", "attack_claw_left" }));
        }

        [Fact]
        public void PickAttackTrigger_SkipsTaunt()
        {
            // attack_taunt 是嘲讽非攻击招式，应被排除
            Assert.Equal("attack", PhantomRules.PickAttackTrigger(new List<string> { "attack_taunt", "attack" }));
        }

        [Fact]
        public void PickAttackTrigger_NoAttackTrigger_ReturnsNull()
        {
            Assert.Null(PhantomRules.PickAttackTrigger(new List<string> { "idle", "walk" }));
        }

        [Fact]
        public void PickAttackTrigger_EmptyOrNull_ReturnsNull()
        {
            Assert.Null(PhantomRules.PickAttackTrigger(new List<string>()));
            Assert.Null(PhantomRules.PickAttackTrigger(null));
        }

        [Fact]
        public void PickAttackTrigger_PreservesAnimatorDeclarationOrder()
        {
            // 多攻击 trigger 保序取第一个（真实 Animator 参数表声明顺序）
            Assert.Equal("swing_logv", PhantomRules.PickAttackTrigger(new List<string> { "swing_logv", "attack" }));
        }

        // ---------- 吼叫/攻击 clip 分类 ----------

        [Fact]
        public void PickRoarClip_PrefersIdleKeyword()
        {
            Assert.Equal("Wolf_idle", PhantomRules.PickRoarClip(new List<string> { "Wolf_idle", "Wolf_attack" }));
        }

        [Fact]
        public void PickRoarClip_FallsBackToFirstClip()
        {
            // 无吼叫关键词时回落首个非空 clip
            Assert.Equal("Wolf_attack", PhantomRules.PickRoarClip(new List<string> { "Wolf_attack" }));
            Assert.Equal("a", PhantomRules.PickRoarClip(new List<string> { "a", "b" }));
        }

        [Fact]
        public void PickRoarClip_EmptyOrNull_ReturnsNull()
        {
            Assert.Null(PhantomRules.PickRoarClip(new List<string>()));
            Assert.Null(PhantomRules.PickRoarClip(null));
        }

    }
}
