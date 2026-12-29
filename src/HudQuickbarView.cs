using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace DouluoDalu
{
    // ================================================================================================
    // M6-11 HUD 六格半透明快捷栏（食物 3 + 箭矢 3），挂在 DouluoHud 既有 canvas（sort=400，不再新开 canvas）。
    // M6-14：改 2×3 布局（食物上行、箭矢下行），快捷键文案换紧凑缩写 + 字号缩档适配长组合键。
    // M6-15：行内紧凑（视觉位移动、语义槽位不变，X 走 CompactCellX、Y 仍按行）。
    // M6-16：血条吸附静默空转收口为固定锚点 (500,130)（AnchorLeftX/AnchorBottomY 正式化，删除吸附链路）。
    //
    // 数据源：FoodQuickbarRuntime 槽 0..5（只读复用其公开 API——EnsureLoaded / SlotItem / SlotStack，
    //         不改 Runtime 一行，不给 Runtime 加事件）。
    // 刷新：由 DouluoHud.Refresh 统一 0.15s 闸门驱动（DouluoDalu.hudTimer），本视图不自轮询；
    //       吃/射/放/取回后数量与显隐由下一轮 Refresh 自然覆盖，死亡/重登随 Runtime 数据同步。
    //
    // 布局：2 行×3 列（食物槽 0..2 上行、箭矢槽 3..5 下行），坐标由 HudQuickbarRules 单一真源；
    //       M6-15 行内紧凑：X 走 CompactCellX（同 row 有物格从左往右排、空槽不占位）、Y 仍按行；
    //       视觉位移动、语义槽位不变（图标/快捷键标签/数量仍按原槽位数据）。
    //       格内 = 半透明圆角底 + 物品图标（item.GetIcon()，运行时零新资源）+ 左上角快捷键小字
    //       （ShortcutFormatter.FormatCompact 读实际绑定，不硬编码）+ 右下角剩余数量小字；
    //       键名按内容字号缩档（HudQuickbarRules.KeyFontSize）保证不出格不压图标；
    //       空槽整格 SetActive(false)。所有 Graphic raycastTarget=false（M6-08 教训，HUD 绝不挡点击）。
    //
    // 定位：固定锚点 (500,130)（HudQuickbarRules.AnchorLeftX/AnchorBottomY），root 挂 canvas 左下锚、
    //       anchoredPosition 写在 CanvasScaler 参考系（1920×1080 match0.5），随分辨率一致缩放；1080p 下
    //       sf=1、参考系=屏幕像素，与尘端内目检确认的观感逐像素一致。不再依赖血条吸附（原吸附链路自上线起
    //       静默空转，M6-16 收口为正式固定锚点）。
    // ================================================================================================
    public sealed class HudQuickbarView : MonoBehaviour
    {
        private sealed class Cell
        {
            public RectTransform Root;
            public Image Icon;
            public Text Key;
            public Text Count;
        }

        private RectTransform canvasRoot;
        private RectTransform root;
        private Cell[] cells;
        private bool built;

        // 6 槽占用 / 堆叠扫描缓存（复用省去每轮 Refresh 的数组 GC）
        private readonly bool[] occupied = new bool[FoodQuickbarRules.TotalSlotCount];
        private readonly int[] stacks = new int[FoodQuickbarRules.TotalSlotCount];

        /// <summary>在 DouluoHud canvas 下构建六格（幂等，仅构建一次）。</summary>
        public void Build(Transform canvasRootTransform)
        {
            if (built) return;
            canvasRoot = canvasRootTransform as RectTransform;
            if (canvasRoot == null) return;

            root = DdUiKit.NewRect(canvasRoot, "Quickbar", new Vector2(0f, 0f), new Vector2(0f, 0f));
            root.anchoredPosition = new Vector2(HudQuickbarRules.AnchorLeftX, HudQuickbarRules.AnchorBottomY);
            root.sizeDelta = new Vector2(HudQuickbarRules.BarWidth, HudQuickbarRules.BarHeight);

            cells = new Cell[FoodQuickbarRules.TotalSlotCount];
            for (int i = 0; i < cells.Length; i++)
            {
                var cell = DdUiKit.NewRect(root, "c" + i, new Vector2(0f, 0f), new Vector2(0f, 0f));
                cell.anchoredPosition = new Vector2(HudQuickbarRules.CellX(i), HudQuickbarRules.CellY(i));
                cell.sizeDelta = new Vector2(HudQuickbarRules.CellSize, HudQuickbarRules.CellSize);

                // 金边描边（比底大一像素露边，同 DouluoHud 技能槽口径）
                var border = DdUiKit.NewBottomLeftImage(cell, "border", Vector2.zero,
                    new Vector2(HudQuickbarRules.CellSize, HudQuickbarRules.CellSize), DdUiKit.NativePaletteLegacy.HudSlotBorder);
                border.sprite = DdUiKit.RoundSprite(4f);
                border.type = Image.Type.Sliced;

                var bg = DdUiKit.NewBottomLeftImage(cell, "bg", Vector2.zero,
                    new Vector2(HudQuickbarRules.CellSize - 2f, HudQuickbarRules.CellSize - 2f), DdUiKit.NativePaletteLegacy.HudSlotBg);
                bg.sprite = DdUiKit.RoundSprite(3f);
                bg.type = Image.Type.Sliced;

                // 物品图标（GetIcon，运行时引用零新资源；不拦截射线）
                var icon = DdUiKit.NewImage(cell, "icon", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero,
                    new Vector2(HudQuickbarRules.CellSize - 8f, HudQuickbarRules.CellSize - 8f), Color.white, null, Image.Type.Simple, false);
                icon.preserveAspect = true;

                // 左上角快捷键小字（读实际绑定）
                var key = DdUiKit.NewBottomLeftText(cell, "key", Vector2.zero,
                    new Vector2(HudQuickbarRules.CellSize - 6f, 13f), 9);
                key.alignment = TextAnchor.UpperLeft;
                key.rectTransform.anchorMin = new Vector2(0f, 1f);
                key.rectTransform.anchorMax = new Vector2(0f, 1f);
                key.rectTransform.pivot = new Vector2(0f, 1f);
                key.rectTransform.anchoredPosition = new Vector2(3f, -2f);
                key.color = DdUiKit.K(DdUiKit.NativePaletteLegacy.HudKey);
                DdUiKit.AddOutline(key, 0.7f); // 与 Count 同参数描边（M6-11 收口）

                // 右下角剩余数量小字
                var count = DdUiKit.NewBottomLeftText(cell, "count", Vector2.zero,
                    new Vector2(HudQuickbarRules.CellSize - 6f, 13f), 9);
                count.alignment = TextAnchor.LowerRight;
                count.rectTransform.anchorMin = new Vector2(1f, 0f);
                count.rectTransform.anchorMax = new Vector2(1f, 0f);
                count.rectTransform.pivot = new Vector2(1f, 0f);
                count.rectTransform.anchoredPosition = new Vector2(-3f, 2f);
                count.color = DdUiKit.K(DdUiKit.NativePaletteLegacy.HudCount);
                DdUiKit.AddOutline(count, 0.7f);

                cells[i] = new Cell { Root = cell, Icon = icon, Key = key, Count = count };

                // 建格即隐藏：首帧不做紧凑位摆放，等首轮 Refresh 按占用决定显隐与紧凑 X，消掉旧语义位首帧窗口
                cell.gameObject.SetActive(false);
            }

            built = true;
        }

        /// <summary>刷新六格：由 DouluoHud.Refresh 统一 0.15s 闸门驱动（不自轮询）；位置为固定锚点（Build 摆一次，此处不重复）。</summary>
        public void Refresh()
        {
            try
            {
                if (!built || root == null) return;

                var player = Player.m_localPlayer;
                bool show = player != null;
                if (root.gameObject.activeSelf != show) root.gameObject.SetActive(show);
                if (!show) return;

                // 懒装载（切本地玩家/首次进入时从 m_customData 读回容器，否则 Live 恒空、格恒隐藏）
                FoodQuickbarRuntime.EnsureLoaded(player);

                // 先扫一遍 6 槽占用（行内紧凑真源：同 row 有物格从左往右排、空槽不占位）；
                // 顺手缓存 stack 到复用数组，逐格循环只读一次，避免 SlotStack 双读
                for (int i = 0; i < occupied.Length; i++)
                {
                    int stack = FoodQuickbarRuntime.SlotStack(i);
                    stacks[i] = stack;
                    occupied[i] = stack > 0;
                }

                for (int i = 0; i < cells.Length; i++)
                {
                    var cell = cells[i];
                    if (cell == null || cell.Root == null) continue;

                    int stack = stacks[i];
                    var view = HudQuickbarRules.ComputeCell(occupied, i, stack, BoundKeyLabel(i));

                    if (cell.Root.gameObject.activeSelf != view.Visible)
                        cell.Root.gameObject.SetActive(view.Visible);
                    if (!view.Visible) continue;

                    // 摆位：视觉列紧凑（X 变），Y 仍按行；语义槽位不变（图标/标签/数量仍按 i 槽数据）
                    Vector2 pos = new Vector2(view.X, view.Y);
                    if (cell.Root.anchoredPosition != pos) cell.Root.anchoredPosition = pos;

                    var item = FoodQuickbarRuntime.SlotItem(i);
                    if (cell.Icon != null)
                    {
                        Sprite icon = null;
                        if (item != null && item.m_shared != null)
                        {
                            try { icon = item.GetIcon(); }
                            catch (Exception e) { DouluoPlugin.Log.LogWarning("[HudQuickbar] icon fetch failed: " + e.Message); }
                        }
                        cell.Icon.sprite = icon;
                        cell.Icon.gameObject.SetActive(icon != null);
                    }
                    if (cell.Key != null)
                    {
                        if (cell.Key.text != view.KeyLabel) cell.Key.text = view.KeyLabel;
                        int fs = HudQuickbarRules.KeyFontSize(view.KeyLabel);
                        if (cell.Key.fontSize != fs) cell.Key.fontSize = fs;
                    }
                    if (cell.Count != null && cell.Count.text != view.CountText) cell.Count.text = view.CountText;
                }
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[HudQuickbar] refresh failed: " + e.Message);
            }
        }

        /// <summary>按槽读取实际绑定键文案：食物读 CfgFoodQuickKeys、箭矢读 CfgArrowQuickKeys；配置缺失才回退 Alt+1~Alt+6。
        /// 用 ShortcutFormatter.FormatCompact 紧凑缩写（Ctrl/Shift/Alt 不分左右），配合 KeyFontSize 缩档防溢出。</summary>
        private static string BoundKeyLabel(int slot)
        {
            if (!HudQuickbarRules.IsValidSlot(slot)) return ShortcutFormatter.EmptyLabel;
            int gi = HudQuickbarRules.GroupIndex(slot);
            var arr = HudQuickbarRules.IsArrowSlot(slot) ? DouluoPlugin.CfgArrowQuickKeys : DouluoPlugin.CfgFoodQuickKeys;
            if (arr == null || gi < 0 || gi >= arr.Length) return "Alt+" + (slot + 1);
            var entry = arr[gi];
            if (entry == null) return ShortcutFormatter.EmptyLabel;
            var sc = entry.Value;
            var mods = new List<string>();
            foreach (var k in sc.Modifiers)
            {
                if (k == KeyCode.None) continue;
                mods.Add(k.ToString());
            }
            return ShortcutFormatter.FormatCompact(sc.MainKey.ToString(), mods.ToArray());
        }

        // ---------- dd_uiprobe 元素级只读访问器（B5；纯读取，绝不触发回调、绝不改状态） ----------
        // 键面 = 规格附录 B：hud.quick{1..6}（节点名 c{i-1}，0 基 ↔ 键 1 基）。
        // 契约同 DouluoHud：返回原始字段引用；未知键 / 未建 → null；禁扫树 / 引用缓存 / 节点启停 / 交互态赋值。
        // 本视图无 Button（M6-08：全部 Graphic raycastTarget=false），interactable 归 Core 判 na。

        /// <summary>元素主矩形：hud.quick{i}（1 基）→ cells[i-1].Root；其余键 → null。</summary>
        public RectTransform ProbeElementRect(string key)
        {
            string family;
            int index;
            bool indexed;
            if (!UiProbeCatalog.TryParseElementKey(key, out family, out index, out indexed)) return null;
            if (!indexed || family != "hud.quick") return null;
            var cell = CellAt(index);
            return cell != null ? cell.Root : null;
        }

        /// <summary>元素主文本：hud.quick{i} → 快捷键小字 cells[i-1].Key；其余键 → null。</summary>
        public Text ProbeElementText(string key)
        {
            string family;
            int index;
            bool indexed;
            if (!UiProbeCatalog.TryParseElementKey(key, out family, out index, out indexed)) return null;
            if (!indexed || family != "hud.quick") return null;
            var cell = CellAt(index);
            return cell != null ? cell.Key : null;
        }

        /// <summary>族基数原始值：hud.quick → 格数组长度（未建 → 0）。</summary>
        public int ProbeCellCount { get { return cells != null ? cells.Length : 0; } }

        /// <summary>§3.3-2 证据：该格本轮是否占用（occupied[] 原始缓存，1 基）；越界 / 未建 → false。</summary>
        public bool ProbeCellOccupied(int slot)
        {
            if (slot < 1 || slot > occupied.Length) return false;
            return occupied[slot - 1];
        }

        /// <summary>该格本轮原始堆叠数（stacks[]，1 基）；越界 → 0。</summary>
        public int ProbeCellStack(int slot)
        {
            if (slot < 1 || slot > stacks.Length) return 0;
            return stacks[slot - 1];
        }

        /// <summary>1 基下标取 cell（越界 / 未建 → null）。</summary>
        private Cell CellAt(int slot)
        {
            if (cells == null || slot < 1 || slot > cells.Length) return null;
            return cells[slot - 1];
        }

        void OnDestroy()
        {
            built = false;
            cells = null;
            root = null;
            canvasRoot = null;
        }
    }
}
