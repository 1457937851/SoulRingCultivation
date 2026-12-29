using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // B1（mp-world-store spec §2.1）：世界档案路径常量与解析。
    public sealed class WorldProfilePathsTests
    {
        [Fact]
        public void FileNames_FollowContract()
        {
            Assert.Equal("world_profiles.json", WorldProfilePaths.ProfilesFileName);
            Assert.Equal("world_bindings.json", WorldProfilePaths.BindingsFileName);
            Assert.Equal(".bak", WorldProfilePaths.CorruptBackupSuffix);
            Assert.Equal("DouluoDalu", WorldProfilePaths.FolderName);
        }

        [Fact]
        public void ResolveProfilesPath_WindowsAbsolute()
        {
            Assert.Equal("C:/saves/worlds_local/MyWorld/DouluoDalu/world_profiles.json",
                WorldProfilePaths.ResolveProfilesPath("C:/saves/worlds_local/MyWorld"));
        }

        [Fact]
        public void ResolveBindingsPath_WindowsAbsolute()
        {
            Assert.Equal("C:/saves/worlds_local/MyWorld/DouluoDalu/world_bindings.json",
                WorldProfilePaths.ResolveBindingsPath("C:/saves/worlds_local/MyWorld"));
        }

        [Fact]
        public void Resolve_UnixAbsolute_And_TrailingSlash()
        {
            Assert.Equal("/srv/worlds/W1/DouluoDalu/world_profiles.json",
                WorldProfilePaths.ResolveProfilesPath("/srv/worlds/W1"));
            Assert.Equal("/srv/worlds/W1/DouluoDalu/world_profiles.json",
                WorldProfilePaths.ResolveProfilesPath("/srv/worlds/W1/"));
            Assert.Equal("/srv/worlds/W1/DouluoDalu/world_bindings.json",
                WorldProfilePaths.ResolveBindingsPath("/srv/worlds/W1/"));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("worlds_local/MyWorld")]
        [InlineData("C:worlds_local/MyWorld")]
        [InlineData("relative/dir")]
        public void ResolveProfilesPath_EmptyOrNonAbsolute_ReturnsNull(string dir)
        {
            Assert.Null(WorldProfilePaths.ResolveProfilesPath(dir));
            Assert.Null(WorldProfilePaths.ResolveBindingsPath(dir));
        }

        [Fact]
        public void ResolveCorruptBackupPath_AppendsBak()
        {
            string p = WorldProfilePaths.ResolveProfilesPath("C:/saves/W");
            Assert.Equal(p + ".bak", WorldProfilePaths.ResolveCorruptBackupPath(p));
            Assert.Null(WorldProfilePaths.ResolveCorruptBackupPath(null));
            Assert.Null(WorldProfilePaths.ResolveCorruptBackupPath(""));
        }

        [Fact]
        public void SameFolderAsRegistry_UnderDouluoDalu()
        {
            string registry = SkillRegistryPaths.ResolveRegistryPath("C:/saves/W");
            string profiles = WorldProfilePaths.ResolveProfilesPath("C:/saves/W");
            Assert.NotNull(registry);
            Assert.NotNull(profiles);
            Assert.Equal(registry.Substring(0, registry.LastIndexOf('/')), profiles.Substring(0, profiles.LastIndexOf('/')));
        }
    }
}
