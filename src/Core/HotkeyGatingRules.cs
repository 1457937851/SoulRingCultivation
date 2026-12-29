namespace DouluoDalu
{
    // ============================================================================================
    // 游戏热键门禁纯规则（M8-05a 输入焦点安全修复；纯核心层，零 Unity / BepInEx / Harmony 引用）。
    // 根因：Player.TakeInput 补丁只拦原版输入，拦不住 DouluoDalu.Update 里自轮询的魂技键/食物键。
    // 当任意模态弹窗打开（UiModalStack.IsAnyOpen，含工坊搜索框聚焦时的 legacy InputField）时，
    // 打 z/b/n/j/k 会同时施放魂技/吃食物。这里把「打字中」与「模态打开」统一成一条可测的纯谓词。
    // 2026-12-16 补：打字判据扩成「控制台/聊天 + 原版命名框 + 本 mod 自己的文本框聚焦」（IsTextInputActive），
    // 由宿主主循环合成后喂给本类（不改 DouluoPlugin.IsTyping() 本体语义）。
    // ============================================================================================
    public static class HotkeyGatingRules
    {
        /// <summary>
        /// 游戏热键是否应被抑制：打字中（控制台/聊天/任意文本框）或任意模态弹窗打开时均抑制。
        /// 面板自身的开关键（F6 动作预览 / F7 声音预览）不走此门禁——它们需要在自身模态打开时仍能关闭。
        /// </summary>
        public static bool SuppressGameHotkeys(bool isTyping, bool anyModalOpen)
        {
            return isTyping || anyModalOpen;
        }

        /// <summary>
        /// 打字来源合并（热键门禁单源）：控制台/聊天聚焦 + 原版命名输入框（告示牌/传送门）+ 地图标记命名框 + 本 mod 自己的文本框聚焦。
        /// <para>为什么另起一条而不是改 <c>DouluoPlugin.IsTyping()</c>：IsTyping() 还被 CursorFreedom（Esc 仲裁）/ AwakenPanel /
        /// AnimBrowser / 引导通道等多处消费，它们各自语义是「键盘归属聊天/控制台」；热键抑制需要更宽的
        /// 「正在往任何文本框打字」面，因此只在主循环把三项事实喂进本谓词合成 typing，不改变 IsTyping() 本体。</para>
        /// </summary>
        public static bool IsTextInputActive(bool consoleOrChatFocused, bool vanillaTextInputVisible, bool modTextInputFocused)
        {
            return consoleOrChatFocused || vanillaTextInputVisible || modTextInputFocused;
        }
    }
}
