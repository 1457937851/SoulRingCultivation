using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    public sealed class ConsoleAccessRulesTests
    {
        [Theory]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public void ReadOnlyCommand_IsAlwaysAllowed(bool devEnabled, bool isServerOrSingle)
        {
            string reason;
            bool ok = ConsoleAccessRules.CanExecute(false, devEnabled, isServerOrSingle, out reason);

            Assert.True(ok);
            Assert.Equal(string.Empty, reason);
        }

        [Fact]
        public void CheatCommand_RequiresServerOrSingleplayer_EvenIfDevCommandsEnabled()
        {
            string reason;
            bool ok = ConsoleAccessRules.CanExecute(true, true, false, out reason);

            Assert.False(ok);
            Assert.Contains("房主", reason);
        }

        [Fact]
        public void CheatCommand_RequiresDevCommandsEnabled_InSingleplayerOrHost()
        {
            string reason;
            bool ok = ConsoleAccessRules.CanExecute(true, false, true, out reason);

            Assert.False(ok);
            Assert.Contains("devcommands", reason);
        }

        [Fact]
        public void CheatCommand_Succeeds_WhenDevCommandsAndServerAuthorityArePresent()
        {
            string reason;
            bool ok = ConsoleAccessRules.CanExecute(true, true, true, out reason);

            Assert.True(ok);
            Assert.Equal(string.Empty, reason);
        }
    }
}
