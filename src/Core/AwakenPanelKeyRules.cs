namespace DouluoDalu
{
    // ============================================================================================
    // 觉醒面板键盘路由纯规则（纯 Core：零 UnityEngine / BepInEx / Jotunn 引用，离线可测）。
    //
    // 修「鼠标点不动 → 洗练死路」：AwakenPanel 原本把数字快捷键写成 if 链，且二次确认期间
    // 一条 `if (confirmFlow.IsPending) return;` 把全部数字键屏蔽——确认框【确认洗练】/【取消】与
    // 结果卡【确认收起】只有鼠标通道。这里把「视图 × 是否确认挂起 × 按键 → 动作」下沉成一张
    // 纯真值表，宿主 Update 只负责把 Unity KeyCode 翻成本枚举再消费动作，快捷键与鼠标两条路并存。
    //
    // 优先级（写死、不可被视图绕过）：确认挂起 > 视图。任何视图下只要确认框在，只认确认键，
    // 1/2/3/4 一律 None（防确认期误触奖池卡/重复洗练）；Esc 不在此表内——整窗关闭由 UiModalStack
    // 中央仲裁，面板不自建轮询（ADR-0006）。
    //
    // 2026-12-08「奖池卡可点化」：未觉醒态 1/2/3 的语义由「直接觉醒」改为「选中该卡 + 弹二次确认」
    // （整卡可点同一回调节点），因此动作名由 PoolCardN 改为 SelectCardN —— 名字即行为，
    // 避免后人读 PoolCard0 误以为它已经觉醒。真值表形状（66 格 / 22 非 None）逐字不变。
    // ============================================================================================
    public static class AwakenPanelKeyRules
    {
        /// <summary>面板三态视图（与宿主 AwakenPanel.View 一一对应，顺序固定）。</summary>
        public enum View
        {
            NotAwakened = 0,
            Awakened = 1,
            Result = 2
        }

        /// <summary>参与路由的按键白名单（宿主把 KeyCode 翻到这里，未知键归 Other）。</summary>
        public enum Key
        {
            None = 0,
            Alpha1,
            Alpha2,
            Alpha3,
            Alpha4,
            Alpha5,
            Alpha6,
            Return,
            KeypadEnter,
            Backspace,
            Other
        }

        /// <summary>路由动作（None = 本帧无动作，宿主直接返回）。</summary>
        public enum Action
        {
            None = 0,
            SelectCard0,
            SelectCard1,
            SelectCard2,
            Reroll,
            ConfirmYes,
            ConfirmNo,
            ResultOk
        }

        /// <summary>
        /// 纯路由：确认挂起时最高优先只认确认键（5/回车/小键盘回车=确认，6/退格=取消），
        /// 否则按视图取动作（未觉醒 1/2/3=选中该奖池卡并弹二次确认，已觉醒 4=洗练，
        /// 结果卡 回车/小键盘回车/5=收起）。
        /// </summary>
        public static Action Map(View view, bool confirmPending, Key key)
        {
            if (confirmPending)
            {
                switch (key)
                {
                    case Key.Alpha5:
                    case Key.Return:
                    case Key.KeypadEnter:
                        return Action.ConfirmYes;
                    case Key.Alpha6:
                    case Key.Backspace:
                        return Action.ConfirmNo;
                    default:
                        return Action.None;
                }
            }

            switch (view)
            {
                case View.NotAwakened:
                    switch (key)
                    {
                        case Key.Alpha1: return Action.SelectCard0;
                        case Key.Alpha2: return Action.SelectCard1;
                        case Key.Alpha3: return Action.SelectCard2;
                        default: return Action.None;
                    }
                case View.Awakened:
                    switch (key)
                    {
                        case Key.Alpha4: return Action.Reroll;
                        default: return Action.None;
                    }
                case View.Result:
                    switch (key)
                    {
                        case Key.Return:
                        case Key.KeypadEnter:
                        case Key.Alpha5:
                            return Action.ResultOk;
                        default: return Action.None;
                    }
                default:
                    return Action.None;
            }
        }
    }
}
