using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // 双层 Esc 仲裁纯规则单测（工单 01 切片 B）：
    // 覆盖「栈空不拦截」「打字不吞 Esc」「同帧只消费一次」「栈顶优先关闭后阻断同帧透传」。
    public sealed class EscArbitrationRulesTests
    {
        // ---------- 中央派发（第一层，CursorFreedom.Update） ----------

        [Fact]
        public void ShouldDispatchOnEscape_False_WhenStackEmpty_AllowsVanillaFlow()
        {
            Assert.False(EscArbitrationRules.ShouldDispatchOnEscape(false, false, 10, -1));
        }

        [Fact]
        public void ShouldDispatchOnEscape_False_WhenTyping_DoesNotSwallowChatEsc()
        {
            Assert.False(EscArbitrationRules.ShouldDispatchOnEscape(true, true, 10, -1));
        }

        [Fact]
        public void ShouldDispatchOnEscape_True_WhenOpenNotTypingAndFreshFrame()
        {
            Assert.True(EscArbitrationRules.ShouldDispatchOnEscape(true, false, 10, -1));
        }

        [Fact]
        public void ShouldDispatchOnEscape_False_WhenFrameAlreadyConsumed_PreventsDoubleClose()
        {
            // 本帧已被消费过（例如 Menu.Show Prefix 已关栈顶）→ 中央派发不得再关一层
            Assert.False(EscArbitrationRules.ShouldDispatchOnEscape(true, false, 10, 10));
        }

        [Fact]
        public void ShouldDispatchOnEscape_True_Again_OnNextFrame_ClosesNextTopOnly()
        {
            // 帧 10 消费一次后，帧 11 的新一次 Esc 才允许关下一层栈顶
            Assert.True(EscArbitrationRules.ShouldDispatchOnEscape(true, false, 11, 10));
        }

        // ---------- Menu.Show 阻断（第二层，MenuInputPatches.Prefix） ----------

        [Fact]
        public void ShouldBlockMenuShow_False_WhenStackEmptyAndNotConsumed_AllowsVanillaMenu()
        {
            Assert.False(EscArbitrationRules.ShouldBlockMenuShow(false, 10, -1));
        }

        [Fact]
        public void ShouldBlockMenuShow_True_WhenAnyOpen_BlocksVanillaMenuAndClosesTop()
        {
            Assert.True(EscArbitrationRules.ShouldBlockMenuShow(true, 10, -1));
        }

        [Fact]
        public void ShouldBlockMenuShow_True_WhenConsumedThisFrame_EvenIfStackNowEmpty_PreventsPassThrough()
        {
            // 中央派发刚关闭唯一栈顶（栈已空）→ 同一帧 Menu.Show 仍须被阻断，防 Esc 透传打开原版菜单
            Assert.True(EscArbitrationRules.ShouldBlockMenuShow(false, 10, 10));
        }

        [Fact]
        public void ShouldBlockMenuShow_False_NextFrame_AfterConsumption_ReallowsVanillaMenu()
        {
            Assert.False(EscArbitrationRules.ShouldBlockMenuShow(false, 11, 10));
        }
    }
}
