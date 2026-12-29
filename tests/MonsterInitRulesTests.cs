using System;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // Bug #13：延迟怪物年份初始化（DdMonsterInit）
    //  1) 10 秒重试窗口按 Time.deltaTime 累计的真实秒数算，不是 10 帧；
    //  2) 只有「EnsureInfo 失败 + 身上有 ZNetView + 尚未挂过」才挂组件；
    //  3) 延迟赋年成功后必须同步当前血量到新上限（与 Awake 路径一致）。
    public sealed class MonsterInitRulesTests
    {
        [Fact]
        public void KeepRetrying_WithinWindow_WhenInfoStillMissing()
        {
            Assert.True(MonsterInitRules.ShouldKeepRetrying(0f, false));
            Assert.True(MonsterInitRules.ShouldKeepRetrying(1.5f, false));
            Assert.True(MonsterInitRules.ShouldKeepRetrying(9.99f, false));
        }

        [Fact]
        public void StopRetrying_WhenInfoReady()
        {
            Assert.False(MonsterInitRules.ShouldKeepRetrying(0f, true));
            Assert.False(MonsterInitRules.ShouldKeepRetrying(5f, true));
        }

        [Fact]
        public void StopRetrying_WhenWindowElapsed()
        {
            Assert.False(MonsterInitRules.ShouldKeepRetrying(MonsterInitRules.RetryWindowSeconds, false));
            Assert.False(MonsterInitRules.ShouldKeepRetrying(10.5f, false));
        }

        [Fact]
        public void RetryWindow_IsTenRealSeconds_NotTenFrames()
        {
            // 60fps 下 10 帧只有约 0.167 秒；按帧计数会在 10 帧就销毁组件，年份永远补不上
            Assert.Equal(10f, MonsterInitRules.RetryWindowSeconds);
            float elapsed = 0f;
            for (int frame = 0; frame < 10; frame++) elapsed += 1f / 60f;
            Assert.True(MonsterInitRules.ShouldKeepRetrying(elapsed, false));
        }

        [Fact]
        public void Attach_OnlyWhenMissingAndNetViewPresentAndNotAttached()
        {
            Assert.True(MonsterInitRules.ShouldAttachDelayedInit(true, true, false));
            // EnsureInfo 成功：不需要延迟组件
            Assert.False(MonsterInitRules.ShouldAttachDelayedInit(false, true, false));
            // 没有 ZNetView（非联网实体）挂了也永远成功不了
            Assert.False(MonsterInitRules.ShouldAttachDelayedInit(true, false, false));
            // 已经挂过：绝不重复叠加两个 DdMonsterInit
            Assert.False(MonsterInitRules.ShouldAttachDelayedInit(true, true, true));
        }

        [Fact]
        public void SyncHealth_OnlyForPositiveYear()
        {
            Assert.True(MonsterInitRules.ShouldSyncHealthOnInit(1));
            Assert.True(MonsterInitRules.ShouldSyncHealthOnInit(423));
            Assert.False(MonsterInitRules.ShouldSyncHealthOnInit(0));
            Assert.False(MonsterInitRules.ShouldSyncHealthOnInit(-5));
        }
    }
}
