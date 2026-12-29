using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// M8-05a 输入焦点门禁纯规则：模态弹窗打开或打字中时抑制游戏热键（魂技键/食物键）。
    /// </summary>
    [Collection("ModalStack")]
    public sealed class HotkeyGatingRulesTests : System.IDisposable
    {
        public HotkeyGatingRulesTests()
        {
            UiModalStack.Clear();
        }

        public void Dispose()
        {
            UiModalStack.Clear();
        }

        [Fact]
        public void SuppressGameHotkeys_False_WhenNoTypingAndNoModal()
        {
            Assert.False(HotkeyGatingRules.SuppressGameHotkeys(false, false));
        }

        [Fact]
        public void SuppressGameHotkeys_True_WhenTyping()
        {
            Assert.True(HotkeyGatingRules.SuppressGameHotkeys(true, false));
        }

        [Fact]
        public void SuppressGameHotkeys_True_WhenModalOpen()
        {
            // 核心修复点：模态打开（即使不处于打字状态）也必须抑制游戏热键。
            Assert.True(HotkeyGatingRules.SuppressGameHotkeys(false, true));
        }

        [Fact]
        public void SuppressGameHotkeys_True_WhenBoth()
        {
            Assert.True(HotkeyGatingRules.SuppressGameHotkeys(true, true));
        }

        [Fact]
        public void SuppressGameHotkeys_IntegratesWithModalStack()
        {
            Assert.False(HotkeyGatingRules.SuppressGameHotkeys(false, UiModalStack.IsAnyOpen));

            UiModalStack.Open("SkillForge");
            Assert.True(HotkeyGatingRules.SuppressGameHotkeys(false, UiModalStack.IsAnyOpen));

            UiModalStack.Close("SkillForge");
            Assert.False(HotkeyGatingRules.SuppressGameHotkeys(false, UiModalStack.IsAnyOpen));
        }

        [Fact]
        public void SuppressGameHotkeys_GatesSoulActivateUKey_SameAsSkillKeys()
        {
            // B1：U 键开武魂（SoulActivate）与魂技键同走 SuppressGameHotkeys——任意模态打开时同样抑制。
            Assert.True(HotkeyGatingRules.SuppressGameHotkeys(false, true));
            Assert.False(HotkeyGatingRules.SuppressGameHotkeys(false, false));
        }

        // ---------- 2026-12-16：打字来源合并（控制台/聊天 + 原版命名框 + 本 mod 文本框聚焦） ----------

        [Theory]
        [InlineData(false, false, false, false)]
        [InlineData(true, false, false, true)]   // 控制台/聊天
        [InlineData(false, true, false, true)]   // 原版命名框（告示牌/传送门/地图标记）
        [InlineData(false, false, true, true)]   // 本 mod 文本框（工坊搜索框等）
        [InlineData(true, true, true, true)]
        [InlineData(true, false, true, true)]
        [InlineData(false, true, true, true)]
        public void IsTextInputActive_TruthTable(bool consoleOrChat, bool vanillaTextInput, bool modTextInput, bool expected)
        {
            Assert.Equal(expected, HotkeyGatingRules.IsTextInputActive(consoleOrChat, vanillaTextInput, modTextInput));
        }

        [Fact]
        public void IsTextInputActive_FeedsSuppressGameHotkeys_EvenWithoutModal()
        {
            // 工坊搜索框聚焦（modTextInput=true）但假如模态栈为空：合成后的 typing 仍应让热键被抑。
            bool typing = HotkeyGatingRules.IsTextInputActive(false, false, true);
            Assert.True(typing);
            Assert.True(HotkeyGatingRules.SuppressGameHotkeys(typing, UiModalStack.IsAnyOpen));
            // 三项均假且无模态 ⇒ 不抑制（正常游玩不受影响）
            bool idle = HotkeyGatingRules.IsTextInputActive(false, false, false);
            Assert.False(HotkeyGatingRules.SuppressGameHotkeys(idle, UiModalStack.IsAnyOpen));
        }
    }
}
