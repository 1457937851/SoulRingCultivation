using System;
using System.Reflection;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace DouluoDalu
{
    // ================================================================================================
    // M6-03 装备列视图：左列 7 槽（头盔/胸甲/腿甲/披风/武器/盾/腰带），显示当前装备 + 点击卸下回背包。
    // 穿戴仍走原版背包右键，本单不做拖拽穿戴。
    //
    // 读取：Humanoid 7 个 protected 装备字段（m_helmetItem/m_chestItem/m_legItem/m_shoulderItem/
    //       m_rightItem/m_leftItem/m_utilityItem）经 HarmonyLib.AccessTools.Field 反射读取（与 SkillSystem 同口径）。
    //       武器/盾不是单字段：武器=优先右手武器、其次左手武器；盾=左手 Shield（见 EquipmentColumnRules）。
    // 卸下：走原版 Humanoid.UnequipItem(item, triggerEquipEffects: true)（含原版音效/特效反馈），
    //       前置 p.IsItemEquiped(item) 防御（空槽 / 已非装备态点击无副作用）。
    // 联机：装备存在性/状态走原版 ZDO，本单只读显示 + 本地卸下，无新 RPC。
    //
    // 关键口径（取证自 assembly_valheim Humanoid/Inventory/ItemData 反编译）：
    //   原版 EquipItem 不搬动 item.m_gridPos——装备物品保留在背包格内，仅置 m_equipped=true；
    //   原版 UnequipItem 只清装备字段 + m_equipped=false，物品仍在原背包格。
    //   因此「卸下回背包」天然满足、无需空位保护（物品从未离开背包格）。
    //   spec §4 已按此取证更正（提交 64e7cc5）：装备占格、卸下无需空位，本实现天然兼容。
    //   TODO(端内验证)：实机复核占格口径（尤其腰带 Megingjord 是否占格），见工单 03 首步 Comments。
    //
    // 硬约束：复用 NativeSlot / NativePalette 工厂；禁纯黑平涂、禁新图片资源（图标来自物品自身
    //         GetIcon()，运行时引用零新资源）；所有 catch 必须带日志（Gate b 只降不升）。
    // ================================================================================================
    public sealed class CraftingTabEquipmentView
    {
        private sealed class EquipSlotWidget
        {
            public EquipSlotRole Role;
            public NativeSlot Slot;
            public Image Icon;
            public TMP_Text NameLabel;
        }

        private RectTransform _host;
        private DdTooltip _tooltip;
        private readonly EquipSlotWidget[] _slots = new EquipSlotWidget[EquipmentColumnRules.SlotCount];

        // M6-08 tooltip 卡死防护：记录当前悬停槽与 tooltip 是否在展示物品内容，
        // 供 Refresh 在「槽位清空」时判定隐藏（配合 DdTooltip 不再拦截射线 + 点击卸下即隐藏 + 页签切换即隐藏）。
        private int _hoveredIdx = -1;
        private bool _tooltipShowsItem;

        // Humanoid protected 装备字段反射缓存（与 SkillSystem 的 m_rightItem/m_leftItem 读取同口径）
        private static readonly FieldInfo s_helmetField = HarmonyLib.AccessTools.Field(typeof(Humanoid), "m_helmetItem");
        private static readonly FieldInfo s_chestField = HarmonyLib.AccessTools.Field(typeof(Humanoid), "m_chestItem");
        private static readonly FieldInfo s_legsField = HarmonyLib.AccessTools.Field(typeof(Humanoid), "m_legItem");
        private static readonly FieldInfo s_shoulderField = HarmonyLib.AccessTools.Field(typeof(Humanoid), "m_shoulderItem");
        private static readonly FieldInfo s_rightField = HarmonyLib.AccessTools.Field(typeof(Humanoid), "m_rightItem");
        private static readonly FieldInfo s_leftField = HarmonyLib.AccessTools.Field(typeof(Humanoid), "m_leftItem");
        private static readonly FieldInfo s_utilityField = HarmonyLib.AccessTools.Field(typeof(Humanoid), "m_utilityItem");

        /// <summary>宿主在 Tooltip 创建完成后挂接（与 CraftingTabAppearanceView.AttachTooltip 同实例）。</summary>
        public void AttachTooltip(DdTooltip tooltip)
        {
            _tooltip = tooltip;
        }

        /// <summary>
        /// 在 EquipHost 容器下构建装备列（顶部标题 + 7 槽自上而下）。左上点锚摆位，与 NativeSlot/NativeText 同一口径。
        /// </summary>
        public void Build(RectTransform host, float hostW, float hostH, float panelWidth)
        {
            if (host == null) return;
            _host = host;
            float s = CharSheetLayoutRules.ScaleFromWidth(panelWidth);

            const float headerH = 18f;
            const float gap = 4f;
            float nameH = Mathf.Clamp(14f * s, 12f, 16f);
            float slot = Mathf.Clamp(hostW - 4f, 30f, 52f);

            // 顶部标题「装备」
            var header = DdUiKit.NativeText(host, "Title",
                new Vector2(2f, 2f), new Vector2(hostW - 4f, headerH), 13,
                DdUiKit.NativePaletteLegacy.Gold, TextAnchor.MiddleCenter, false);
            if (header != null) header.text = EquipmentColumnRules.ColumnTitle(L.UseEnglish);

            float topY = headerH + 6f;
            for (int i = 0; i < EquipmentColumnRules.SlotCount; i++)
            {
                var role = EquipmentColumnRules.SlotOrder[i];
                var w = new EquipSlotWidget { Role = role };
                float y = topY + i * (slot + nameH + gap);

                // 方形槽：暗底金边 + Button 点击卸下 + 悬停 Tooltip；底部指示条空槽隐藏
                w.Slot = NativeSlot.Create(host, "Slot" + role,
                    new Vector2(0f, y), new Vector2(slot, slot),
                    DdUiKit.NativePaletteLegacy.Dim, DdUiKit.NativePaletteLegacy.Dim, 0f, true);

                // 图标叠在槽中央（物品自身 GetIcon，运行时引用零新资源；不拦截射线，点击落到底层 Button）
                w.Icon = DdUiKit.NewImage(w.Slot.Root, "Icon",
                    new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero,
                    new Vector2(slot - 6f, slot - 6f), Color.white, null, Image.Type.Simple, false);
                w.Icon.preserveAspect = true;
                w.Icon.gameObject.SetActive(false);

                // 名称小字：装备名（有装备）或部位名（空槽）
                w.NameLabel = DdUiKit.NativeText(host, "Name" + role,
                    new Vector2(0f, y + slot + 1f), new Vector2(slot, nameH), 10,
                    DdUiKit.NativePaletteLegacy.DimText, TextAnchor.MiddleCenter, false);
                if (w.NameLabel != null)
                {
                    w.NameLabel.enableAutoSizing = false;
                    w.NameLabel.textWrappingMode = TextWrappingModes.NoWrap;
                    w.NameLabel.overflowMode = TextOverflowModes.Ellipsis;
                }

                int idx = i;
                if (w.Slot.Button != null) w.Slot.Button.onClick.AddListener(delegate { OnSlotClicked(idx); });
                w.Slot.PointerEntered = delegate (PointerEventData e) { ShowSlotTooltip(idx); };
                w.Slot.PointerExited = delegate (PointerEventData e) { HideTooltip(); };

                _slots[i] = w;
            }
        }

        /// <summary>刷新 7 槽：读取 Humanoid 当前装备 → 图标 / 名称 / 边框高亮 / 指示条。</summary>
        public void Refresh()
        {
            var p = Player.m_localPlayer;
            if (p == null || _host == null || !_host.gameObject.activeInHierarchy) return;
            try
            {
                var right = GetFieldItem(p, s_rightField);
                var left = GetFieldItem(p, s_leftField);

                for (int i = 0; i < _slots.Length; i++)
                {
                    var w = _slots[i];
                    if (w == null) continue;
                    var item = ResolveItem(p, right, left, w.Role);
                    bool has = item != null && item.m_shared != null;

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

                    if (w.NameLabel != null)
                    {
                        w.NameLabel.text = has ? LocalizedName(item) : EquipmentColumnRules.DisplayName(w.Role, L.UseEnglish);
                        w.NameLabel.color = DdUiKit.K(has ? DdUiKit.NativePaletteLegacy.BodyText : DdUiKit.NativePaletteLegacy.DimText);
                    }

                    if (w.Slot != null)
                    {
                        w.Slot.SetFrame(has ? DdUiKit.NativePaletteLegacy.FrameHi : DdUiKit.NativePaletteLegacy.FrameWeak);
                        w.Slot.SetIndicator(has ? DdUiKit.NativePaletteLegacy.FrameHi : DdUiKit.NativePaletteLegacy.Dim, has ? 1f : 0f);
                        w.Slot.SetFilled(has);   // 尘：装备/放入后四角才亮金角框，空槽无金框
                    }
                }

                // M6-08：悬停的物品槽被外部清空（非本点击路径）→ 隐藏 tooltip，避免残留
                if (_hoveredIdx >= 0)
                {
                    var hw = _hoveredIdx < _slots.Length ? _slots[_hoveredIdx] : null;
                    if (hw != null)
                    {
                        var hoverItem = ResolveItem(p, right, left, hw.Role);
                        bool nowHas = hoverItem != null && hoverItem.m_shared != null;
                        if (EquipmentColumnRules.ShouldHideTooltipOnEmpty(_tooltipShowsItem, nowHas))
                            HideTooltip();
                    }
                }
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[CraftingTabs] equipment refresh failed: " + e.Message);
            }
        }

        // 按槽位角色从 Humanoid 归位当前装备（武器/盾走 EquipmentColumnRules 左右手判定）
        private ItemDrop.ItemData ResolveItem(Player p, ItemDrop.ItemData right, ItemDrop.ItemData left, EquipSlotRole role)
        {
            switch (role)
            {
                case EquipSlotRole.Weapon:
                {
                    var hand = EquipmentColumnRules.WeaponHand(
                        right != null && right.IsWeapon(),
                        left != null && left.IsWeapon());
                    return hand == EquipHand.Right ? right : (hand == EquipHand.Left ? left : null);
                }
                case EquipSlotRole.Shield:
                {
                    bool leftShield = left != null && left.m_shared != null
                        && left.m_shared.m_itemType == ItemDrop.ItemData.ItemType.Shield;
                    return EquipmentColumnRules.ShieldHand(leftShield) == EquipHand.Left ? left : null;
                }
                default:
                {
                    var fi = FieldFor(role);
                    return GetFieldItem(p, fi);
                }
            }
        }

        private static FieldInfo FieldFor(EquipSlotRole role)
        {
            switch (role)
            {
                case EquipSlotRole.Helmet: return s_helmetField;
                case EquipSlotRole.Chest: return s_chestField;
                case EquipSlotRole.Legs: return s_legsField;
                case EquipSlotRole.Shoulder: return s_shoulderField;
                case EquipSlotRole.Utility: return s_utilityField;
                default: return null;
            }
        }

        private static ItemDrop.ItemData GetFieldItem(Player p, FieldInfo fi)
        {
            if (p == null || fi == null) return null;
            return fi.GetValue(p) as ItemDrop.ItemData;
        }

        private void OnSlotClicked(int idx)
        {
            try
            {
                var w = idx >= 0 && idx < _slots.Length ? _slots[idx] : null;
                if (w == null) return;
                var p = Player.m_localPlayer;
                if (p == null) return;

                var right = GetFieldItem(p, s_rightField);
                var left = GetFieldItem(p, s_leftField);
                var item = ResolveItem(p, right, left, w.Role);
                if (item == null) return;
                if (!p.IsItemEquiped(item)) return;

                // M8 武魂装备纪律（m8-equipdiscipline）裁决②：甲系武魂（W11/W12/W13）开启期间，
                // 魂绑护甲不允许手动卸到背包（本 UI 就是确定的玩家操作帧 → 直接传 Manual，
                // 不依赖 Humanoid.UnequipItem 补丁的栈归并；两道闸门共用同一 Core 判据，禁第二套条件）。
                // 盾 W18 / 非甲件 / 非魂绑件均放行（尘明确裁决；有 Core 真值表测试锁）。
                var dsc = SoulState.Local;
                bool armorSoulActive = dsc != null && dsc.IsAwakened && dsc.SoulCategory == "weapon"
                    && EquipDisciplineRules.ShouldMonitorArmorSoul(dsc.SoulId);
                bool soulboundItem = SkillSystem.IsSoulboundItem(item);   // 单源（闸门 ADV-1：禁再拷一份 ContainsKey）
                if (EquipDisciplineRules.DenyManualUnequip(armorSoulActive, EquipCallOrigin.Manual,
                        soulboundItem, (int)item.m_shared.m_itemType))
                {
                    SkillSystem.ShowEquipDisciplineMsg(L.T("soul_armor_locked"));
                    return;
                }

                // M6-07 A 口径：满包禁卸仅对受管装备类型（护甲五件 + 腰带）生效 ——
                // 这些类型装备中隐藏（占哨兵位），卸下需回背包空位，背包满则拒绝并提示。
                // 武器/盾不哨兵、不隐藏，卸下走原版无空位需求（尘拍板：武器隐藏影响快捷栏手感；
                // 盾被迫卸下时满包会滞留哨兵消失，故盾也保持原版占格）。
                if (item.m_shared != null && EquipInventoryRules.IsManagedEquipType((int)item.m_shared.m_itemType))
                {
                    var inv = p.GetInventory();
                    if (inv != null && !inv.HaveEmptySlot())
                    {
                        DouluoPlugin.ShowMsg(EquipInventoryRules.InventoryFullMessage(L.UseEnglish));
                        return;
                    }
                }

                // 原版卸下（含音效/特效）；M6-07 起装备物品占哨兵位，卸下时由 UnequipItem 补丁分配真实格
                p.UnequipItem(item, true);
                MarkHostDirty();
                HideTooltip(); // M6-08：卸下后 tooltip 立即隐藏，避免「点击卸下回背包」残留
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[CraftingTabs] equipment unequip failed: " + e.Message);
            }
        }

        private static void MarkHostDirty()
        {
            if (CraftingTabHost.Instance != null) CraftingTabHost.Instance.MarkDirty();
        }

        // ---------- 悬停 Tooltip ----------

        private void ShowSlotTooltip(int idx)
        {
            var w = idx >= 0 && idx < _slots.Length ? _slots[idx] : null;
            if (w == null) return;
            if (_tooltip == null) return;

            _hoveredIdx = idx;

            var p = Player.m_localPlayer;
            if (p == null) { _tooltip.Hide(); return; }

            var right = GetFieldItem(p, s_rightField);
            var left = GetFieldItem(p, s_leftField);
            var item = ResolveItem(p, right, left, w.Role);

            bool hasItem = item != null && item.m_shared != null;
            _tooltipShowsItem = hasItem;

            if (hasItem)
            {
                string body = LocalizedDescription(item);
                string hint = EquipmentColumnRules.UnequipHint(L.UseEnglish);
                if (body.Length > 0) body += "\n" + hint;
                else body = hint;
                _tooltip.SetContent(LocalizedName(item), body);
            }
            else
            {
                _tooltip.SetContent(EquipmentColumnRules.DisplayName(w.Role, L.UseEnglish),
                    EquipmentColumnRules.EmptyHint(w.Role, L.UseEnglish));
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

        // 本地化物品名：m_shared.m_name 是本地化 token（$item_xxx），经原版 Localization 解析；品质 >1 追加 [N]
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
                DouluoPlugin.Log.LogWarning("[CraftingTabs] localize item name failed: " + e.Message);
            }
            if (item.m_quality > 1) name += "[" + item.m_quality + "]";
            return name;
        }

        // 本地化物品描述：m_shared.m_description 是本地化 token，经原版 Localization 解析；空白回退空串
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
                DouluoPlugin.Log.LogWarning("[CraftingTabs] localize item desc failed: " + e.Message);
            }
            return desc;
        }

        // ---------- dd_uiprobe 元素级只读访问器（B3；D 区 equip.slot{i} 七槽） ----------
        // 契约同 CraftingTabHost：返回当前字段原始引用（伪 null 原样返回，分类归 B6a），禁缓存、禁写任何状态。
        // 槽位走 _slots[i].Slot.Button 字段引用（节点名为 "Slot"+role，不是下标）；族 0 基 0..6。

        /// <summary>dd_uiprobe 元素级访问器：equip.slot{i}（0 基，i ∈ [0, SlotCount)）；未知 key/越界 ⇒ null。</summary>
        public Button ProbeElement(string key)
        {
            string family;
            int index;
            bool indexed;
            if (!UiProbeCatalog.TryParseElementKey(key, out family, out index, out indexed)) return null;
            if (!indexed || family != "equip.slot") return null;
            if (ReferenceEquals(_slots, null) || index < 0 || index >= _slots.Length) return null;
            var w = _slots[index];
            if (ReferenceEquals(w, null) || ReferenceEquals(w.Slot, null)) return null;
            return w.Slot.Button;
        }

        /// <summary>dd_uiprobe 元素级访问器：装备列无「无 Button 元素」⇒ 恒 null（该键集不存在）。</summary>
        public RectTransform ProbeElementRect(string key)
        {
            return null;
        }
    }
}
