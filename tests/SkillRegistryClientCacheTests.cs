using System.Collections.Generic;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // B1（mp-world-store spec §7.2 / D10 / D14）：客机只读内存缓存 + 四守卫纯判据。
    public sealed class SkillRegistryClientCacheTests
    {
        private static SkillDefV3 Def(string id)
        {
            return new SkillDefV3 { Kind = SkillDefKind.Active, SkillId = id, Name = id, WuhunId = "W01" };
        }

        [Fact]
        public void Empty_IsNotReady_AndFindsNothing()
        {
            SkillRegistryClientCache c = SkillRegistryClientCache.Empty;
            Assert.False(c.Ready);
            Assert.Empty(c.Definitions);
            Assert.Equal(0, c.DefVersion);
            Assert.Equal("", c.AggregateHash);
            SkillDefV3 found;
            Assert.False(c.TryGet("dd_custom_x", out found));
            Assert.Null(found);
        }

        [Fact]
        public void Build_ExposesDefinitionsAndMetadata()
        {
            SkillRegistryClientCache c = SkillRegistryClientCache.Build(
                new List<SkillDefV3> { Def("dd_custom_a"), Def("dd_custom_b") }, 7, "abc123");
            Assert.True(c.Ready);
            Assert.Equal(2, c.Definitions.Count);
            Assert.Equal(7, c.DefVersion);
            Assert.Equal("abc123", c.AggregateHash);
            SkillDefV3 found;
            Assert.True(c.TryGet("dd_custom_a", out found));
            Assert.Equal("dd_custom_a", found.SkillId);
            Assert.False(c.TryGet("dd_custom_missing", out found));
            Assert.Null(found);
        }

        [Fact]
        public void Build_NullOrEmpty_IsNotReady()
        {
            Assert.False(SkillRegistryClientCache.Build(null, 3, "h").Ready);
            Assert.False(SkillRegistryClientCache.Build(new List<SkillDefV3>(), 3, null).Ready);
            SkillRegistryClientCache c = SkillRegistryClientCache.Build(new List<SkillDefV3>(), 0, null);
            Assert.Equal("", c.AggregateHash);
        }

        [Fact]
        public void Build_SkipsNullAndEmptyId_LastWinsOnDuplicate()
        {
            var list = new List<SkillDefV3>
            {
                null, Def(""), Def("dd_custom_dup"), Def("dd_custom_dup"), Def("dd_custom_ok")
            };
            SkillRegistryClientCache c = SkillRegistryClientCache.Build(list, 1, "h");
            Assert.Equal(2, c.Definitions.Count);
            SkillDefV3 found;
            Assert.True(c.TryGet("dd_custom_dup", out found));
            Assert.NotNull(found);
            Assert.False(c.TryGet("", out found));
            Assert.False(c.TryGet(null, out found));
        }

        [Fact]
        public void Build_CopiesSourceList_SoLaterMutationDoesNotLeakIn()
        {
            var source = new List<SkillDefV3> { Def("dd_custom_a") };
            SkillRegistryClientCache c = SkillRegistryClientCache.Build(source, 1, "h");
            source.Add(Def("dd_custom_b"));
            Assert.Single(c.Definitions);
            SkillDefV3 found;
            Assert.False(c.TryGet("dd_custom_b", out found));
        }

        [Fact]
        public void Rules_AllFourGuardsPass_ShouldFill()
        {
            Assert.True(SkillRegistryClientCacheRules.ShouldFill(1, true, 0, true));
            Assert.Equal("", SkillRegistryClientCacheRules.FailureReasonZh(3, true, 0, true));
        }

        [Theory]
        [InlineData(0, true, 0, true, "空")]
        [InlineData(-1, true, 0, true, "空")]
        [InlineData(2, false, 0, true, "路径")]
        [InlineData(2, true, 1, true, "校验失败")]
        [InlineData(2, true, 0, false, "组装不齐")]
        public void Rules_EachGuardBlocksFill(int count, bool pathOk, int failed, bool complete, string keyword)
        {
            Assert.False(SkillRegistryClientCacheRules.ShouldFill(count, pathOk, failed, complete));
            string reason = SkillRegistryClientCacheRules.FailureReasonZh(count, pathOk, failed, complete);
            Assert.Contains(keyword, reason);
        }

        [Fact]
        public void Rules_FixedGuardOrder_EmptyFirst()
        {
            // 四条守卫顺序固定：空册 → 路径 → 失败条 → 组装不齐
            string reason = SkillRegistryClientCacheRules.FailureReasonZh(0, false, 5, false);
            Assert.Equal(SkillRegistryClientCacheRules.GuardEmptyZh, reason);
            Assert.Equal(SkillRegistryClientCacheRules.GuardPathZh,
                SkillRegistryClientCacheRules.FailureReasonZh(1, false, 5, false));
            Assert.Equal(SkillRegistryClientCacheRules.GuardFailedZh,
                SkillRegistryClientCacheRules.FailureReasonZh(1, true, 5, false));
            Assert.Equal(SkillRegistryClientCacheRules.GuardIncompleteZh,
                SkillRegistryClientCacheRules.FailureReasonZh(1, true, 0, false));
        }
    }
}
