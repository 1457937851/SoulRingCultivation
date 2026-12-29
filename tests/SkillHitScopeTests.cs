using System;
using System.Threading.Tasks;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    public sealed class SkillHitScopeTests
    {
        [Fact]
        public void Enter_SetsIsActiveTrue_AndDisposeRestoresFalse()
        {
            Assert.False(SkillHitScope.IsActive);

            using (SkillHitScope.Enter())
            {
                Assert.True(SkillHitScope.IsActive);
                Assert.Equal(1, SkillHitScope.Depth);
            }

            Assert.False(SkillHitScope.IsActive);
            Assert.Equal(0, SkillHitScope.Depth);
        }

        [Fact]
        public void NestedEnter_TracksDepth_AndDoubleDisposeIsIdempotent()
        {
            var outer = SkillHitScope.Enter();
            Assert.Equal(1, SkillHitScope.Depth);

            var inner = SkillHitScope.Enter();
            Assert.Equal(2, SkillHitScope.Depth);
            Assert.True(SkillHitScope.IsActive);

            inner.Dispose();
            inner.Dispose();
            Assert.Equal(1, SkillHitScope.Depth);
            Assert.True(SkillHitScope.IsActive);

            outer.Dispose();
            outer.Dispose();
            Assert.Equal(0, SkillHitScope.Depth);
            Assert.False(SkillHitScope.IsActive);
        }

        [Fact]
        public void ExceptionInsideScope_RestoresIsActiveToFalse()
        {
            Assert.Throws<InvalidOperationException>((Action)(() =>
            {
                using (SkillHitScope.Enter())
                {
                    Assert.True(SkillHitScope.IsActive);
                    throw new InvalidOperationException("boom");
                }
            }));

            Assert.False(SkillHitScope.IsActive);
            Assert.Equal(0, SkillHitScope.Depth);
        }

        [Fact]
        public async Task ParallelTasks_AreIsolated()
        {
            Assert.False(SkillHitScope.IsActive);

            var t1 = Task.Run(async () =>
            {
                using (SkillHitScope.Enter())
                {
                    Assert.True(SkillHitScope.IsActive);
                    await Task.Delay(25);
                    Assert.True(SkillHitScope.IsActive);
                }
                Assert.False(SkillHitScope.IsActive);
            });

            var t2 = Task.Run(async () =>
            {
                await Task.Delay(10);
                Assert.False(SkillHitScope.IsActive);
            });

            await Task.WhenAll(t1, t2);
            Assert.False(SkillHitScope.IsActive);
        }
    }
}
