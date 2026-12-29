using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace DouluoDalu
{
    // ================================================================================================
    // M6-04 食物快捷栏视图：预览右侧 QuickbarHost 下构建食物 3 格（左列 1 列 × 3 行，自上而下）。
    // 箭矢 3 格（右列）留给 M6-05。
    //
    // 交互（施工定，见工单 04 Comments）：
    //   * 放入：Alt+左键点击背包里的食物/蜜酒（见 FoodQuickbarPatches.PatchFoodQuickbarPutIn）；
    //   * 取回：左键点击已占槽位，物品放回背包（背包满则拒绝并提示，不丢失）；
    //   * 吃：默认 Alt+1/Alt+2/Alt+3（[按键] 食物快捷1-3，BindLocal 可改键）。
    //
    // 硬约束：复用 NativeSlot / NativePalette / NativeText 工厂；图标来自物品自身 GetIcon()
    //         （运行时引用零新图片资源）；禁纯黑平涂；所有 catch 必须带日志（Gate b 只降不升）。
    // ================================================================================================
    public sealed class CraftingTabFoodQuickbarView
    {
        private sealed class FoodSlotWidget
        {
            public NativeSlot Slot;
            public Image Icon;
            public TMP_Text CountLabel;
        }

        private RectTransform _host;
        private DdTooltip _tooltip;
        private readonly FoodSlotWidget[] _slots = new FoodSlotWidget[FoodQuickbarRules.FoodSlotCount];

        // M6-08 tooltip 卡死防护：记录当前悬停槽与 tooltip 是否在展示物品内容，
        // 供 Refresh 在「槽位清空」时判定隐藏（与装备列同口径）。
        private int _hoveredIdx = -1;
        private bool _tooltipShowsItem;

        public void AttachTooltip(DdTooltip tooltip)
        {
            _tooltip = tooltip;
        }

        /// <summary>在 QuickbarHost 下构建食物列（顶部标题 + 3 槽自上而下）。左上点锚摆位。</summary>
        public void Build(RectTransform host, float hostW, float hostH, float panelWidth)
        {
            if (host == null) return;
            _host = host;
            float s = CharSheetLayoutRules.ScaleFromWidth(panelWidth);

            const float headerH = 16f;
            const float gap = 4f;
            float quickSlot = Mathf.Clamp(44f * s, 36f, 50f);

            var header = DdUiKit.NativeText(host, "FoodTitle",
                new Vector2(2f, 2f), new Vector2(quickSlot - 4f, headerH), 12,
                DdUiKit.NativePaletteLegacy.Gold, TextAnchor.MiddleCenter, false);
            if (header != null) header.text = FoodQuickbarRulesTitle();

            float topY = headerH + 4f;
            for (int i = 0; i < FoodQuickbarRules.FoodSlotCount; i++)
            {
                var w = new FoodSlotWidget();
                float y = topY + i * (quickSlot + gap);

                w.Slot = NativeSlot.Create(host, "FoodSlot" + (i + 1),
                    new Vector2(0f, y), new Vector2(quickSlot, quickSlot),
                    DdUiKit.NativePaletteLegacy.Dim, DdUiKit.NativePaletteLegacy.Dim, 0f, true);

                // 图标叠在槽中央（物品自身 GetIcon，运行时引用零新资源；不拦截射线，点击落到底层 Button）
                w.Icon = DdUiKit.NewImage(w.Slot.Root, "Icon",
                    new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero,
                    new Vector2(quickSlot - 6f, quickSlot - 6f), Color.white, null, Image.Type.Simple, false);
                w.Icon.preserveAspect = true;
                w.Icon.gameObject.SetActive(false);

                // 右下角「数量/上限」角标（M6-10，对齐原版 InventoryGrid.m_amount：maxStackSize>1 才显示）
                w.CountLabel = DdUiKit.NativeText(w.Slot.Root, "Count",
                    new Vector2(2f, quickSlot - 14f), new Vector2(quickSlot - 4f, 12f), 10,
                    DdUiKit.NativePaletteLegacy.Num, TextAnchor.LowerRight, false);
                if (w.CountLabel != null)
                {
                    w.CountLabel.text = "";
                    w.CountLabel.gameObject.SetActive(false);
                    // M6-10 收口：最窄槽宽 36px 下 "100/100" 不得折行
                    w.CountLabel.textWrappingMode = TextWrappingModes.NoWrap;
                }

                int idx = i;
                if (w.Slot.Button != null) w.Slot.Button.onClick.AddListener(delegate { OnSlotClicked(idx); });
                w.Slot.PointerEntered = delegate (PointerEventData e) { ShowSlotTooltip(idx); };
                w.Slot.PointerExited = delegate (PointerEventData e) { HideTooltip(); };

                _slots[i] = w;
            }
        }

        /// <summary>刷新 3 槽：图标 / 堆叠角标 / 边框高亮；空槽显示快捷键 + 放入提示。</summary>
        public void Refresh()
        {
            if (_host == null || !_host.gameObject.activeInHierarchy) return;
            try
            {
                // 懒装载：首次打开/切本地玩家时从 m_customData 读回容器（否则 Live 缓存为空、槽位永远空）
                FoodQuickbarRuntime.EnsureLoaded(Player.m_localPlayer);
                for (int i = 0; i < _slots.Length; i++)
                {
                    var w = _slots[i];
                    if (w == null) continue;
                    var item = FoodQuickbarRuntime.SlotItem(i);
                    bool has = item != null && item.m_stack > 0;

                    if (w.Icon != null)
                    {
                        if (has)
                        {
                            var icon = item.GetIcon();
                            w.Icon.sprite = icon;
                            w.Icon.color = Color.white;
                            w.Icon.gameObject.SetActive(icon != null);
                        }
                        else
                        {
                            w.Icon.sprite = null;
                            w.Icon.gameObject.SetActive(false);
                        }
                    }

                    if (w.CountLabel != null)
                    {
                        int stack = has ? item.m_stack : 0;
                        int maxStack = has && item.m_shared != null ? item.m_shared.m_maxStackSize : 0;
                        string text = FoodQuickbarRules.CountText(stack, maxStack);
                        w.CountLabel.gameObject.SetActive(text != null);
                        if (text != null) w.CountLabel.text = text;
                    }

                    if (w.Slot != null)
                    {
                        w.Slot.SetFrame(has ? DdUiKit.NativePaletteLegacy.FrameHi : DdUiKit.NativePaletteLegacy.FrameWeak);
                        w.Slot.SetIndicator(has ? DdUiKit.NativePaletteLegacy.FrameHi : DdUiKit.NativePaletteLegacy.Dim, has ? 1f : 0f);
                        w.Slot.SetFilled(has);   // 尘：装备/放入后四角才亮金角框，空槽无金框
                        // 空槽显示快捷键（默认 Alt+1~3）提示归属
                        if (!has) w.Slot.SetLabel(HotkeyLabel(i), DdUiKit.NativePaletteLegacy.Dim);
                        else w.Slot.SetLabel("", DdUiKit.NativePaletteLegacy.Dim);
                    }
                }

                // M6-08：悬停的食物槽被外部清空（吃/取回等非本点击路径）→ 隐藏 tooltip，避免残留
                if (_hoveredIdx >= 0)
                {
                    var hoverItem = FoodQuickbarRuntime.SlotItem(_hoveredIdx);
                    bool nowHas = hoverItem != null && hoverItem.m_stack > 0;
                    if (FoodQuickbarRules.ShouldHideTooltipOnEmpty(_tooltipShowsItem, nowHas))
                        HideTooltip();
                }
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[CraftingTabs] food quickbar refresh failed: " + e.Message);
            }
        }

        private void OnSlotClicked(int idx)
        {
            try
            {
                var p = Player.m_localPlayer;
                if (p == null) return;
                bool removed = FoodQuickbarRuntime.RetrieveToInventory(p, idx);
                if (removed) HideTooltip(); // M6-08：取回成功后 tooltip 立即隐藏，避免残留
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[CraftingTabs] food quickbar retrieve failed: " + e.Message);
            }
        }

        // ---------- 悬停 Tooltip ----------

        private void ShowSlotTooltip(int idx)
        {
            var w = idx >= 0 && idx < _slots.Length ? _slots[idx] : null;
            if (w == null || _tooltip == null) return;

            _hoveredIdx = idx;

            var item = FoodQuickbarRuntime.SlotItem(idx);
            string hotkey = HotkeyLabel(idx);

            bool hasItem = item != null && item.m_stack > 0 && item.m_shared != null;
            _tooltipShowsItem = hasItem;

            if (hasItem)
            {
                string body = LocalizedDescription(item);
                string hint = hotkey + " " + L.T("quickbar_eat_hint") + "\n" + L.T("quickbar_retrieve_hint");
                if (body.Length > 0) body += "\n" + hint;
                else body = hint;
                _tooltip.SetContent(LocalizedName(item), body);
            }
            else
            {
                _tooltip.SetContent(L.T("quickbar_empty_title"),
                    hotkey + " " + L.T("quickbar_eat_hint") + "\n" + L.T("quickbar_putin_hint"));
            }
            if (w.Slot != null) _tooltip.ShowNear(w.Slot.Root);
        }

        private void HideTooltip()
        {
            _hoveredIdx = -1;
            _tooltipShowsItem = false;
            if (_tooltip != null) _tooltip.Hide();
        }

        // ---------- 文案 / 本地化 ----------

        private static string HotkeyLabel(int slot)
        {
            if (DouluoPlugin.CfgFoodQuickKeys == null || slot < 0 || slot >= DouluoPlugin.CfgFoodQuickKeys.Length)
                return "F" + (slot + 1);
            return ShortcutInput.Label(DouluoPlugin.CfgFoodQuickKeys[slot]);
        }

        private static string FoodQuickbarRulesTitle()
        {
            return L.UseEnglish ? "Food" : "食物";
        }

        private static string LocalizedName(ItemDrop.ItemData item)
        {
            if (item == null || item.m_shared == null) return "";
            string name = item.m_shared.m_name ?? "";
            try
            {
                var loc = Localization.instance;
                if (loc != null)
                {
                    string localized = loc.Localize(name);
                    if (!string.IsNullOrEmpty(localized)) name = localized;
                }
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[CraftingTabs] localize food name failed: " + e.Message);
            }
            if (item.m_quality > 1) name += "[" + item.m_quality + "]";
            return name;
        }

        private static string LocalizedDescription(ItemDrop.ItemData item)
        {
            if (item == null || item.m_shared == null) return "";
            string desc = item.m_shared.m_description ?? "";
            if (string.IsNullOrEmpty(desc)) return "";
            try
            {
                var loc = Localization.instance;
                if (loc != null)
                {
                    string localized = loc.Localize(desc);
                    if (!string.IsNullOrEmpty(localized)) desc = localized;
                }
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[CraftingTabs] localize food desc failed: " + e.Message);
            }
            return desc;
        }

        // ---------- dd_uiprobe 元素级只读访问器（B3；D 区 food.slot{i} 三格） ----------
        // 契约同 CraftingTabHost：返回当前字段原始引用（伪 null 原样返回，分类归 B6a），禁缓存、禁写任何状态。
        // 族按节点名 / 1 基登记（food.slot1 ⇒ 节点 "FoodSlot1" ⇒ _slots[0]）；下游回调实参是 0 基，探针不受其影响。

        /// <summary>dd_uiprobe 元素级访问器：food.slot{i}（1 基，i ∈ [1, FoodSlotCount]）；未知 key/越界 ⇒ null。</summary>
        public Button ProbeElement(string key)
        {
            string family;
            int index;
            bool indexed;
            if (!UiProbeCatalog.TryParseElementKey(key, out family, out index, out indexed)) return null;
            if (!indexed || family != "food.slot") return null;
            int i = index - 1;
            if (ReferenceEquals(_slots, null) || i < 0 || i >= _slots.Length) return null;
            var w = _slots[i];
            if (ReferenceEquals(w, null) || ReferenceEquals(w.Slot, null)) return null;
            return w.Slot.Button;
        }

        /// <summary>dd_uiprobe 元素级访问器：食物列无「无 Button 元素」⇒ 恒 null（该键集不存在）。</summary>
        public RectTransform ProbeElementRect(string key)
        {
            return null;
        }
    }
}
