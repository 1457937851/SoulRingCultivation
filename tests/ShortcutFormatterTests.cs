using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // 热键 HUD 角标文本契约：9 槽与开武魂/真身/吸收/放弃归属必须显示为玩家一眼能懂的短标签
    public sealed class ShortcutFormatterTests
    {
        [Fact]
        public void SingleLetterKey_ShowsAsItself()
        {
            Assert.Equal("Z", ShortcutFormatter.Format("Z", null));
            Assert.Equal("B", ShortcutFormatter.Format("B", new string[0]));
        }

        [Fact]
        public void DigitKeys_ShowAsPlainDigits()
        {
            Assert.Equal("1", ShortcutFormatter.Format("Alpha1", null));
            Assert.Equal("9", ShortcutFormatter.Format("Alpha9", null));
            Assert.Equal("0", ShortcutFormatter.Format("Alpha0", null));
        }

        [Fact]
        public void ShiftCombo_ShowsAsLShiftPlusKey()
        {
            Assert.Equal("LShift+E", ShortcutFormatter.Format("E", new[] { "LeftShift" }));
            Assert.Equal("RShift+E", ShortcutFormatter.Format("E", new[] { "RightShift" }));
        }

        [Fact]
        public void ControlCombo_ShowsAsCtrlPlusKey()
        {
            Assert.Equal("Ctrl+1", ShortcutFormatter.Format("Alpha1", new[] { "LeftControl" }));
            Assert.Equal("RCtrl+1", ShortcutFormatter.Format("Alpha1", new[] { "RightControl" }));
        }

        [Fact]
        public void AltCombo_ShowsAsAltPlusKey()
        {
            Assert.Equal("Alt+Z", ShortcutFormatter.Format("Z", new[] { "LeftAlt" }));
            Assert.Equal("RAlt+Z", ShortcutFormatter.Format("Z", new[] { "RightAlt" }));
        }

        [Fact]
        public void MultipleModifiers_KeepDeclaredOrder()
        {
            // 显示规则：修饰符按声明顺序排在主键之前；LeftShift 永远渲染成 LShift（与单修饰符一致，不做大小写猜测）
            Assert.Equal("Ctrl+LShift+Z", ShortcutFormatter.Format("Z", new[] { "LeftControl", "LeftShift" }));
            Assert.Equal("LShift+Ctrl+Z", ShortcutFormatter.Format("Z", new[] { "LeftShift", "LeftControl" }));
        }

        [Fact]
        public void PunctuationKeys_ShowReadableGlyphs()
        {
            Assert.Equal(",", ShortcutFormatter.Format("Comma", null));
            Assert.Equal(".", ShortcutFormatter.Format("Period", null));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("None")]
        public void UnboundKey_ShowsDash(string keyName)
        {
            Assert.Equal("-", ShortcutFormatter.Format(keyName, null));
        }

        [Fact]
        public void UnboundKey_IgnoresEmptyModifierSlots()
        {
            Assert.Equal("-", ShortcutFormatter.Format("None", new[] { "None", null }));
        }

        [Fact]
        public void UnknownKeyName_FallsBackToRawName()
        {
            Assert.Equal("F6", ShortcutFormatter.Format("F6", null));
        }

        [Fact]
        public void NullModifierEntries_AreSkipped()
        {
            Assert.Equal("LShift+E", ShortcutFormatter.Format("E", new[] { null, "LeftShift", "" }));
        }
    }
}
