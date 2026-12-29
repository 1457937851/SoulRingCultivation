using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace DouluoDalu
{
    // ================================================================================================
    // M6-05 箭矢快捷栏视图：预览右侧 QuickbarHost 下构建箭矢 3 格（右列 1 列 × 3 行，自上而下）。
    // 与 M6-04 食物快捷栏（左列）并列同宿主；本视图只画箭矢区（槽 3..5）。
    //
    // 交互（施工定，见工单 05 Comments）：
    //   * 放入：Alt+左键点击背包里的箭矢（见 ArrowQuickbarPatches.PatchArrowQuickbarPutIn），
    //          同型自动合并栈、剩余放空槽；
    //   * 取回：左键点击已占槽位，物品放回背包（背包满则拒绝并提示，不丢失）；
    //   * 切箭：默认 Alt+4/Alt+5/Alt+6（[按键] 箭矢快捷1-3，BindLocal 可改键），选中该槽为当前取弹来源。
    //
    // 硬约束：复用 NativeSlot / NativePalette / NativeText 工厂；图标来自物品自身 GetIcon()
    //         （运行时引用零新图片资源）；禁纯黑平涂；所有 catch 必须带日志（Gate b 只降不升）。
    // ================================================================================================
    public sealed class CraftingTabArrowQuickbarView
    {
        private sealed class ArrowSlotWidget
        {
            public NativeSlot Slot;
            public Image Icon;
            public TMP_Text CountLabel;
        }

        private RectTransform _host;
        private DdTooltip _tooltip;
        private readonly ArrowSlotWidget[] _slots = new ArrowSlotWidget[FoodQuickbarRules.ArrowSlotCount];

        // M6-08 tooltip 卡死防护（与食物/装备列同口径）
        private int _hoveredIdx = -1;
        private bool _tooltipShowsItem;

        public void AttachTooltip(DdTooltip tooltip)
        {
            _tooltip = tooltip;
        }

        /// <summary>在 QuickbarHost 右列构建箭矢列（顶部标题 + 3 槽自上而下）。arrowX = 右列左缘 x。</summary>
        public void Build(RectTransform host, float hostW, float hostH, float panelWidth, float arrowX)
        {
            if (host == null) return;
            _host = host;
            float s = CharSheetLayoutRules.ScaleFromWidth(panelWidth);

            const float headerH = 16f;
            const float gap = 4f;
            float quickSlot = Mathf.Clamp(44f * s, 36f, 50f);

            var header = DdUiKit.NativeText(host, "ArrowTitle",
                new Vector2(arrowX + 2f, 2f), new Vector2(quickSlot - 4f, headerH), 12,
                DdUiKit.NativePaletteLegacy.Gold, TextAnchor.MiddleCenter, false);
            if (header != null) header.text = ArrowTitle();

            float topY = headerH + 4f;
            for (int i = 0; i < FoodQuickbarRules.ArrowSlotCount; i++)
            {
                var w = new ArrowSlotWidget();
                float y = topY + i * (quickSlot + gap);
                int slot = FoodQuickbarRules.ArrowSlotStart + i; // 3..5

                w.Slot = NativeSlot.Create(host, "ArrowSlot" + (i + 1),
                    new Vector2(arrowX, y), new Vector2(quickSlot, quickSlot),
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

                int idx = slot;
                if (w.Slot.Button != null) w.Slot.Button.onClick.AddListener(delegate { OnSlotClicked(idx); });
                w.Slot.PointerEntered = delegate (PointerEventData e) { ShowSlotTooltip(idx); };
                w.Slot.PointerExited = delegate (PointerEventData e) { HideTooltip(); };

                _slots[i] = w;
            }
        }

        /// <summary>刷新 3 槽：图标 / 堆叠角标 / 边框高亮（选中槽金框）；空槽显示快捷键提示。</summary>
        public void Refresh()
        {
            if (_host == null || !_host.gameObject.activeInHierarchy) return;
            try
            {
                FoodQuickbarRuntime.EnsureLoaded(Player.m_localPlayer);
                int selected = FoodQuickbarRuntime.SelectedArrowSlot;
                for (int i = 0; i < _slots.Length; i++)
                {
                    var w = _slots[i];
                    if (w == null) continue;
                    int slot = FoodQuickbarRules.ArrowSlotStart + i;
                    var item = FoodQuickbarRuntime.SlotItem(slot);
                    bool has = item != null && item.m_stack > 0;
                    bool isSelected = has && slot == selected;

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
                        if (isSelected)
                        {
                            w.Slot.SetFrame(DdUiKit.NativePaletteLegacy.Gold);
                            w.Slot.SetIndicator(DdUiKit.NativePaletteLegacy.Gold, 1f);
                        }
                        else if (has)
                        {
                            w.Slot.SetFrame(DdUiKit.NativePaletteLegacy.FrameHi);
                            w.Slot.SetIndicator(DdUiKit.NativePaletteLegacy.FrameHi, 1f);
                        }
                        else
                        {
                            w.Slot.SetFrame(DdUiKit.NativePaletteLegacy.FrameWeak);
                            w.Slot.SetIndicator(DdUiKit.NativePaletteLegacy.Dim, 0f);
                        }
                        // 空槽显示快捷键（默认 Alt+4~6）提示归属
                        if (!has) w.Slot.SetLabel(HotkeyLabel(i), DdUiKit.NativePaletteLegacy.Dim);
                        else w.Slot.SetLabel("", DdUiKit.NativePaletteLegacy.Dim);
                    }
                }

                // M6-08：悬停的箭矢槽被外部清空（射完/取回等非本点击路径）→ 隐藏 tooltip，避免残留
                if (_hoveredIdx >= 0)
                {
                    int hoverSlot = FoodQuickbarRules.ArrowSlotStart + _hoveredIdx;
                    var hoverItem = FoodQuickbarRuntime.SlotItem(hoverSlot);
                    bool nowHas = hoverItem != null && hoverItem.m_stack > 0;
                    if (FoodQuickbarRules.ShouldHideTooltipOnEmpty(_tooltipShowsItem, nowHas))
                        HideTooltip();
                }
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[CraftingTabs] arrow quickbar refresh failed: " + e.Message);
            }
        }

        private void OnSlotClicked(int slot)
        {
            try
            {
                var p = Player.m_localPlayer;
                if (p == null) return;
                bool removed = FoodQuickbarRuntime.RetrieveToInventory(p, slot);
                if (removed) HideTooltip(); // M6-08：取回成功后 tooltip 立即隐藏
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[CraftingTabs] arrow quickbar retrieve failed: " + e.Message);
            }
        }

        // ---------- 悬停 Tooltip ----------

        private void ShowSlotTooltip(int slot)
        {
            int i = slot - FoodQuickbarRules.ArrowSlotStart;
            var w = i >= 0 && i < _slots.Length ? _slots[i] : null;
            if (w == null || _tooltip == null) return;

            _hoveredIdx = i;

            var item = FoodQuickbarRuntime.SlotItem(slot);
            string hotkey = HotkeyLabel(i);

            bool hasItem = item != null && item.m_stack > 0 && item.m_shared != null;
            _tooltipShowsItem = hasItem;

            if (hasItem)
            {
                string body = LocalizedDescription(item);
                string hint = hotkey + " " + L.T("quickbar_arrow_switch_hint") + "\n" + L.T("quickbar_retrieve_hint");
                if (body.Length > 0) body += "\n" + hint;
                else body = hint;
                _tooltip.SetContent(LocalizedName(item) + " ×" + item.m_stack, body);
            }
            else
            {
                _tooltip.SetContent(L.T("quickbar_arrow_empty_title"),
                    hotkey + " " + L.T("quickbar_arrow_switch_hint") + "\n" + L.T("quickbar_arrow_putin_hint"));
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
            if (DouluoPlugin.CfgArrowQuickKeys == null || slot < 0 || slot >= DouluoPlugin.CfgArrowQuickKeys.Length)
                return "F" + (slot + 4);
            return ShortcutInput.Label(DouluoPlugin.CfgArrowQuickKeys[slot]);
        }

        private static string ArrowTitle()
        {
            return L.UseEnglish ? "Arrows" : "箭矢";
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
                DouluoPlugin.Log.LogWarning("[CraftingTabs] localize arrow name failed: " + e.Message);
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
                DouluoPlugin.Log.LogWarning("[CraftingTabs] localize arrow desc failed: " + e.Message);
            }
            return desc;
        }

        // ---------- dd_uiprobe 元素级只读访问器（B3；D 区 arrow.slot{i} 三格） ----------
        // 契约同 CraftingTabHost：返回当前字段原始引用（伪 null 原样返回，分类归 B6a），禁缓存、禁写任何状态。
        // 族按节点名 / 1 基登记（arrow.slot1 ⇒ 节点 "ArrowSlot1" ⇒ _slots[0]）；容器槽号 = ArrowSlotStart + i - 1。

        /// <summary>dd_uiprobe 元素级访问器：arrow.slot{i}（1 基，i ∈ [1, ArrowSlotCount]）；未知 key/越界 ⇒ null。</summary>
        public Button ProbeElement(string key)
        {
            string family;
            int index;
            bool indexed;
            if (!UiProbeCatalog.TryParseElementKey(key, out family, out index, out indexed)) return null;
            if (!indexed || family != "arrow.slot") return null;
            int i = index - 1;
            if (ReferenceEquals(_slots, null) || i < 0 || i >= _slots.Length) return null;
            var w = _slots[i];
            if (ReferenceEquals(w, null) || ReferenceEquals(w.Slot, null)) return null;
            return w.Slot.Button;
        }

        /// <summary>dd_uiprobe 元素级访问器：箭矢列无「无 Button 元素」⇒ 恒 null（该键集不存在）。</summary>
        public RectTransform ProbeElementRect(string key)
        {
            return null;
        }
    }
}
