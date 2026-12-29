using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // B2（mp-world-store spec §2.3 / §2.4 / §2.6）：世界档案宿主层可提纯规则直测。
    // 覆盖：节流 5s 边界、P12-a 损坏决策（禁按空档跑）、P1-a 路径可用判据、只读人话/审计 op 单源。
    public sealed class WorldProfileStoreRulesTests
    {
        [Fact]
        public void FlushIntervalSeconds_IsFive()
        {
            Assert.Equal(5, WorldProfileStoreRules.FlushIntervalSeconds);
        }

        [Fact]
        public void DecideFileLoad_Missing_CreatesFreshEmptyOnly()
        {
            WorldFileLoadDecision d = WorldProfileStoreRules.DecideFileLoad(false, false);
            Assert.True(d.UseFreshEmpty);
            Assert.False(d.BackupCorrupt);
            Assert.False(d.EnterReadOnly);
            Assert.False(d.KeepDocumentNull);
        }

        [Fact]
        public void DecideFileLoad_Loaded_UsesExistingDocumentOnly()
        {
            WorldFileLoadDecision d = WorldProfileStoreRules.DecideFileLoad(true, true);
            Assert.False(d.UseFreshEmpty);
            Assert.False(d.BackupCorrupt);
            Assert.False(d.EnterReadOnly);
            Assert.False(d.KeepDocumentNull);
        }

        [Fact]
        public void DecideFileLoad_Corrupt_BacksUpAndReadOnly_NeverFreshEmpty()
        {
            // P12-a 核心：解析失败绝不返回「建空档」（禁按空档跑）。
            WorldFileLoadDecision d = WorldProfileStoreRules.DecideFileLoad(true, false);
            Assert.False(d.UseFreshEmpty);
            Assert.True(d.BackupCorrupt);
            Assert.True(d.EnterReadOnly);
            Assert.True(d.KeepDocumentNull);
        }

        [Fact]
        public void DecideFileLoad_KindOverload_MatchesBoolOverload()
        {
            WorldFileLoadDecision missing = WorldProfileStoreRules.DecideFileLoad(WorldFileLoadKind.Missing);
            Assert.True(missing.UseFreshEmpty);
            Assert.False(missing.EnterReadOnly);

            WorldFileLoadDecision loaded = WorldProfileStoreRules.DecideFileLoad(WorldFileLoadKind.Loaded);
            Assert.False(loaded.UseFreshEmpty);
            Assert.False(loaded.EnterReadOnly);

            WorldFileLoadDecision corrupt = WorldProfileStoreRules.DecideFileLoad(WorldFileLoadKind.Corrupt);
            Assert.False(corrupt.UseFreshEmpty);
            Assert.True(corrupt.BackupCorrupt);
            Assert.True(corrupt.EnterReadOnly);
            Assert.True(corrupt.KeepDocumentNull);
        }

        [Theory]
        [InlineData(false, false, true, false)]   // 缺失：只建空档
        [InlineData(true, true, false, false)]    // 成功：用文件
        [InlineData(true, false, false, true)]    // 损坏：只读不建空档
        public void DecideFileLoad_Invariants(bool exists, bool parseOk, bool freshEmpty, bool readOnly)
        {
            WorldFileLoadDecision d = WorldProfileStoreRules.DecideFileLoad(exists, parseOk);
            Assert.Equal(freshEmpty, d.UseFreshEmpty);
            Assert.Equal(readOnly, d.EnterReadOnly);
            // 不变量：建空档与进只读互斥；损坏时备份与只读必成对出现。
            Assert.False(d.UseFreshEmpty && d.EnterReadOnly);
            Assert.Equal(d.BackupCorrupt, d.EnterReadOnly);
        }

        [Fact]
        public void ShouldFlush_LastFlushZero_IsAlwaysDue()
        {
            Assert.True(WorldProfileStoreRules.ShouldFlush(0, 0));
            Assert.True(WorldProfileStoreRules.ShouldFlush(1000, 0));
            Assert.True(WorldProfileStoreRules.ShouldFlush(1000, -5));
        }

        [Theory]
        [InlineData(1000, 1000, false)] // 同秒：未到 5s
        [InlineData(1001, 1000, false)]
        [InlineData(1004, 1000, false)] // 4s：未到
        [InlineData(1005, 1000, true)]  // 恰 5s：到点
        [InlineData(1006, 1000, true)]
        [InlineData(999, 1000, true)]   // 时钟回拨：宁可多写一次也不拖延
        public void ShouldFlush_Boundary(long nowUnix, long lastFlushUnix, bool expected)
        {
            Assert.Equal(expected, WorldProfileStoreRules.ShouldFlush(nowUnix, lastFlushUnix));
        }

        [Theory]
        [InlineData(false, 1000, 0, false)]
        [InlineData(false, 1005, 1000, false)] // 到点但无脏标 ⇒ 不落盘
        [InlineData(true, 1004, 1000, false)]
        [InlineData(true, 1005, 1000, true)]
        [InlineData(true, 1000, 0, true)]
        public void ShouldFlush_WithDirtyFlag(bool anyDirty, long nowUnix, long lastFlushUnix, bool expected)
        {
            Assert.Equal(expected, WorldProfileStoreRules.ShouldFlush(anyDirty, nowUnix, lastFlushUnix));
        }

        [Fact]
        public void PathsAvailable_RequiresBothNonEmpty()
        {
            Assert.True(WorldProfileStoreRules.PathsAvailable("C:/w/DouluoDalu/world_profiles.json",
                                                              "C:/w/DouluoDalu/world_bindings.json"));
            Assert.False(WorldProfileStoreRules.PathsAvailable(null, "C:/w/b.json"));
            Assert.False(WorldProfileStoreRules.PathsAvailable("C:/w/p.json", null));
            Assert.False(WorldProfileStoreRules.PathsAvailable("", "C:/w/b.json"));
            Assert.False(WorldProfileStoreRules.PathsAvailable("C:/w/p.json", ""));
            Assert.False(WorldProfileStoreRules.PathsAvailable(null, null));
        }

        [Fact]
        public void ReadOnlyHintZh_MapsByReason()
        {
            Assert.Equal(WorldProfileStoreRules.HintCloudReadOnlyZh,
                WorldProfileStoreRules.ReadOnlyHintZh(WorldStoreReadOnlyReason.CloudPathUnavailable));
            Assert.Equal(WorldProfileStoreRules.HintProfilesCorruptZh,
                WorldProfileStoreRules.ReadOnlyHintZh(WorldStoreReadOnlyReason.ProfilesCorrupt));
            Assert.Equal(WorldProfileStoreRules.HintBindingsCorruptZh,
                WorldProfileStoreRules.ReadOnlyHintZh(WorldStoreReadOnlyReason.BindingsCorrupt));
            Assert.Equal("", WorldProfileStoreRules.ReadOnlyHintZh(WorldStoreReadOnlyReason.None));
            Assert.Equal("", WorldProfileStoreRules.ReadOnlyHintZh(WorldStoreReadOnlyReason.NotServer));
        }

        [Fact]
        public void ReadOnlyHints_AreHumanReadable_PerDecisions()
        {
            // P1-a：必须明确告知「不保存、也不读别的世界进度」，不回落角色侧。
            Assert.Contains("云端存档", WorldProfileStoreRules.HintCloudReadOnlyZh);
            Assert.Contains("不会保存", WorldProfileStoreRules.HintCloudReadOnlyZh);
            Assert.Contains("不会读取你在别的世界的进度", WorldProfileStoreRules.HintCloudReadOnlyZh);
            // P12-a：必须告知原件已备份为 .bak + 恢复/删除后重启世界。
            Assert.Contains(".bak", WorldProfileStoreRules.HintProfilesCorruptZh);
            Assert.Contains("恢复或删除", WorldProfileStoreRules.HintProfilesCorruptZh);
            Assert.Contains(".bak", WorldProfileStoreRules.HintBindingsCorruptZh);
        }

        [Fact]
        public void AuditOpAndLogConstants_AreSingleSource()
        {
            Assert.Equal("world_path_unavailable", WorldProfileStoreRules.AuditOpPathUnavailable);
            Assert.Equal("world_flush_failed", WorldProfileStoreRules.AuditOpFlushFailed);
            Assert.Equal("world_profile_corrupt", WorldProfileStoreRules.AuditOpCorruptReadOnly);
            Assert.Equal("path unavailable (cloud save) → fail-closed read-only",
                WorldProfileStoreRules.LogPathUnavailable);
            Assert.Contains("world_profiles.json", WorldProfileStoreRules.LogProfilesCorrupt);
            Assert.Contains("world_bindings.json", WorldProfileStoreRules.LogBindingsCorrupt);
        }

        [Fact]
        public void ReadOnlyReason_EnumValues_AreDistinct()
        {
            Assert.NotEqual(WorldStoreReadOnlyReason.None, WorldStoreReadOnlyReason.NotServer);
            Assert.NotEqual(WorldStoreReadOnlyReason.CloudPathUnavailable, WorldStoreReadOnlyReason.ProfilesCorrupt);
            Assert.NotEqual(WorldStoreReadOnlyReason.ProfilesCorrupt, WorldStoreReadOnlyReason.BindingsCorrupt);
        }
    }
}
