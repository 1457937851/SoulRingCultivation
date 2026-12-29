using System;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 脱战判定限频缓存（尘 2026-12-27 追加单「回魂点不要每帧全量扫 BaseAI」）· Core 单测。
    /// 钉住五件事：
    ///   ① TTL 过期重算（0.2s 边界；边界时刻算过期）；
    ///   ② 缓存键含 LastCombatAt（参战时间一变立即失效重算——进战是即时事件）；
    ///   ③ 玩家实例 ID / 魂 id 切换不串缓存；
    ///   ④ 脏入参（NaN/Inf 时间、非正/非有限 TTL）安全：不命中、不缓存、不留脏值；
    ///   ⑤ 性能账：60 帧/秒的循环里重算次数被限到 ~5 次/秒（≤ N/4）；被动 ticker 0.15s 写入时回魂点零重算。
    /// 纯 Core（零 Unity），只测缓存槽本身；「判定单源仍是 IsOutOfCombat」由 CombatSpiritRegenLockTests 源码锁钉住。
    /// </summary>
    public sealed class OutOfCombatCacheTests
    {
        private const int PlayerA = 1001;
        private const int PlayerB = 2002;
        private const string SoulA = "W01";
        private const string SoulB = "W02";

        [Fact]
        public void Empty_DoesNotHit()
        {
            var cache = new OutOfCombatCache();
            bool value;
            Assert.False(cache.HasCachedValue);
            Assert.False(cache.TryGet(10f, PlayerA, SoulA, -999f, out value));
            Assert.False(value);
        }

        [Fact]
        public void Store_ThenTryGet_HitsWithinTtl_AndMissesAtOrAfterBoundary()
        {
            var cache = new OutOfCombatCache();
            cache.Store(10f, PlayerA, SoulA, -999f, true);

            bool value;
            Assert.True(cache.TryGet(10f, PlayerA, SoulA, -999f, out value));
            Assert.True(value);
            Assert.True(cache.TryGet(10.199f, PlayerA, SoulA, -999f, out value));
            Assert.True(value);
            // 默认 TTL（0.2s）之后不命中（0.2f 二进制不可精确表示，边界用下方 TTL=0.25 的精确例钉）
            Assert.False(cache.TryGet(10.21f, PlayerA, SoulA, -999f, out value));
            Assert.False(cache.TryGet(10.5f, PlayerA, SoulA, -999f, out value));

            // 边界时刻（now - computedAt == TTL）算过期：用可精确表示的 0.25s
            var exact = new OutOfCombatCache();
            exact.TtlSeconds = 0.25f;
            exact.Store(0f, PlayerA, SoulA, -999f, true);
            Assert.True(exact.TryGet(0.2499f, PlayerA, SoulA, -999f, out value));
            Assert.False(exact.TryGet(0.25f, PlayerA, SoulA, -999f, out value));
        }

        [Fact]
        public void Store_KeepsBothValues()
        {
            var cache = new OutOfCombatCache();
            cache.Store(10f, PlayerA, SoulA, 9f, false);
            bool value;
            Assert.True(cache.TryGet(10.05f, PlayerA, SoulA, 9f, out value));
            Assert.False(value);

            cache.Store(10.1f, PlayerA, SoulA, 9f, true);
            Assert.True(cache.TryGet(10.15f, PlayerA, SoulA, 9f, out value));
            Assert.True(value);
        }

        [Fact]
        public void LastCombatAtChange_ImmediatelyInvalidates()
        {
            var cache = new OutOfCombatCache();
            cache.Store(10f, PlayerA, SoulA, -999f, true);

            bool value;
            // 同一时刻、TTL 内，但参战时间变了（刚进战）⇒ 必须重算，不得沿用脱战缓存
            Assert.False(cache.TryGet(10f, PlayerA, SoulA, 10f, out value));
            Assert.False(cache.TryGet(10.01f, PlayerA, SoulA, 10f, out value));
            // 重算后按新键写入：新键命中、旧键不再命中（单槽，不保留多条）
            cache.Store(10.02f, PlayerA, SoulA, 10f, false);
            Assert.True(cache.TryGet(10.03f, PlayerA, SoulA, 10f, out value));
            Assert.False(value);
            Assert.False(cache.TryGet(10.03f, PlayerA, SoulA, -999f, out value));
        }

        [Fact]
        public void PlayerOrSoulSwitch_DoesNotCrossCache()
        {
            var cache = new OutOfCombatCache();
            cache.Store(10f, PlayerA, SoulA, -999f, true);

            bool value;
            // 换玩家：不命中
            Assert.False(cache.TryGet(10.05f, PlayerB, SoulA, -999f, out value));
            // 换魂：不命中（大小写不同也算不同）
            Assert.False(cache.TryGet(10.05f, PlayerA, SoulB, -999f, out value));
            Assert.False(cache.TryGet(10.05f, PlayerA, "w01", -999f, out value));
            // 原键仍命中
            Assert.True(cache.TryGet(10.05f, PlayerA, SoulA, -999f, out value));
            Assert.True(value);
        }

        [Fact]
        public void NullSoulId_IsTreatedAsEmpty_AndDoesNotThrow()
        {
            var cache = new OutOfCombatCache();
            cache.Store(10f, PlayerA, null, -999f, true);
            bool value;
            Assert.True(cache.TryGet(10.05f, PlayerA, "", -999f, out value));
            Assert.True(value);
            Assert.True(cache.TryGet(10.05f, PlayerA, null, -999f, out value));
            Assert.False(cache.TryGet(10.05f, PlayerA, SoulA, -999f, out value));
        }

        [Fact]
        public void TimeRollback_Invalidates()
        {
            var cache = new OutOfCombatCache();
            cache.Store(100f, PlayerA, SoulA, -999f, true);
            bool value;
            // 时间回退（读档 / 切世界）⇒ 不命中，绝不把「未来」的缓存当成现在
            Assert.False(cache.TryGet(50f, PlayerA, SoulA, -999f, out value));
            Assert.False(cache.TryGet(99.9f, PlayerA, SoulA, -999f, out value));
        }

        [Fact]
        public void DirtyNow_DoesNotHit_AndStoreInvalidates()
        {
            var cache = new OutOfCombatCache();
            cache.Store(10f, PlayerA, SoulA, -999f, true);

            bool value;
            Assert.False(cache.TryGet(float.NaN, PlayerA, SoulA, -999f, out value));
            Assert.False(cache.TryGet(float.PositiveInfinity, PlayerA, SoulA, -999f, out value));
            Assert.False(cache.TryGet(float.NegativeInfinity, PlayerA, SoulA, -999f, out value));

            // NaN 时刻的 Store 不得写进脏值，且要清空旧值（宁可不缓存）
            cache.Store(float.NaN, PlayerA, SoulA, -999f, true);
            Assert.False(cache.HasCachedValue);
            Assert.False(cache.TryGet(10.05f, PlayerA, SoulA, -999f, out value));
        }

        [Fact]
        public void DirtyLastCombatAt_DoesNotHit_AndStoreInvalidates()
        {
            var cache = new OutOfCombatCache();
            cache.Store(10f, PlayerA, SoulA, -999f, true);

            bool value;
            Assert.False(cache.TryGet(10.05f, PlayerA, SoulA, float.NaN, out value));
            Assert.False(cache.TryGet(10.05f, PlayerA, SoulA, float.PositiveInfinity, out value));

            cache.Store(10.05f, PlayerA, SoulA, float.NaN, true);
            Assert.False(cache.HasCachedValue);
        }

        [Fact]
        public void DirtyTtl_NeverHits_AndStoreRefusesToCache()
        {
            foreach (float badTtl in new[] { 0f, -1f, float.NaN, float.PositiveInfinity, float.NegativeInfinity })
            {
                var cache = new OutOfCombatCache();
                cache.TtlSeconds = badTtl;
                cache.Store(10f, PlayerA, SoulA, -999f, true);
                bool value;
                Assert.False(cache.HasCachedValue);
                Assert.False(cache.TryGet(10f, PlayerA, SoulA, -999f, out value));
            }

            // 先正常存再被改脏 TTL：不命中（脏 TTL 不得把旧值当有效）
            var c2 = new OutOfCombatCache();
            c2.Store(10f, PlayerA, SoulA, -999f, true);
            c2.TtlSeconds = float.NaN;
            bool v2;
            Assert.False(c2.TryGet(10.01f, PlayerA, SoulA, -999f, out v2));
        }

        [Fact]
        public void Invalidate_Clears()
        {
            var cache = new OutOfCombatCache();
            cache.Store(10f, PlayerA, SoulA, -999f, true);
            cache.Invalidate();
            Assert.False(cache.HasCachedValue);
            bool value;
            Assert.False(cache.TryGet(10.01f, PlayerA, SoulA, -999f, out value));
            cache.Invalidate(); // 幂等
            Assert.False(cache.HasCachedValue);
        }

        [Fact]
        public void DefaultTtl_IsPinned_WithinTickerGranularity()
        {
            Assert.Equal(0.2f, OutOfCombatCache.DefaultTtlSeconds);
            // 口径：与被动脱战 ticker 0.15s 同粒度（不更粗，进战延迟可控）
            Assert.True(OutOfCombatCache.DefaultTtlSeconds >= 0.15f);
            Assert.True(OutOfCombatCache.DefaultTtlSeconds <= 0.25f);
            var cache = new OutOfCombatCache();
            Assert.Equal(OutOfCombatCache.DefaultTtlSeconds, cache.TtlSeconds);
        }

        [Fact]
        public void FrameLoop_ThrottlesRecompute_ToAtMostQuarterOfFrames()
        {
            // 复刻 PassiveRuntime.IsOutOfCombatCached 的协议：TryGet 命中直接用，未命中才 "重算" 再 Store。
            var cache = new OutOfCombatCache();
            const int frames = 600;            // 10 秒 @ 60fps
            const float dt = 1f / 60f;
            int computes = 0;
            for (int i = 0; i < frames; i++)
            {
                float now = i * dt;
                bool value;
                if (!cache.TryGet(now, PlayerA, SoulA, -999f, out value))
                {
                    computes++;
                    cache.Store(now, PlayerA, SoulA, -999f, true);
                }
            }
            // 改前：每帧 1 次 = 600 次；改后：~5 次/秒（0.2s 复查）⇒ 10 秒 ≈ 50 次
            Assert.True(computes <= 60, "computes=" + computes);
            Assert.True(computes >= 45, "computes=" + computes);
            Assert.True(computes * 4 <= frames, "computes=" + computes);
        }

        [Fact]
        public void PassiveTickerReuse_015sTick_MeansRegenPointNeverRecomputes()
        {
            // 复刻 PassiveRuntime.Tick 0.15s 条件块（每拍算一次 IsOutOfCombat 并 Store）+ 回魂点每帧 TryGet：
            // TTL 0.2s ≥ 0.15s ⇒ 回魂点整程命中缓存，零重算。
            var cache = new OutOfCombatCache();
            const int frames = 180;            // 3 秒 @ 60fps
            const float dt = 1f / 60f;
            float nextTickAt = 0f;
            int tickComputes = 0;
            int regenRecomputes = 0;
            for (int i = 0; i < frames; i++)
            {
                float now = i * dt;
                if (now >= nextTickAt)
                {
                    nextTickAt = now + 0.15f;
                    tickComputes++;
                    cache.Store(now, PlayerA, SoulA, -999f, true);
                }
                bool value;
                if (!cache.TryGet(now, PlayerA, SoulA, -999f, out value))
                {
                    regenRecomputes++;
                    cache.Store(now, PlayerA, SoulA, -999f, true);
                }
            }
            Assert.Equal(0, regenRecomputes);
            // 3 秒 / 0.15s ≈ 20 拍（首拍在 t=0）
            Assert.True(tickComputes >= 19 && tickComputes <= 22, "tickComputes=" + tickComputes);
        }
    }
}
