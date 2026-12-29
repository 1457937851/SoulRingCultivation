using System;
using System.Globalization;

namespace DouluoDalu
{
    // ================================================================================================
    // M6-11 HUD 六格半透明快捷栏纯核心规则（Core 层，离线可测）；M6-14 增补 2×3 布局与键名字号缩档；
    // M6-15 增补行内紧凑（视觉位移动、语义槽位不变）；M6-16 收口：血条吸附静默空转，六格固定锚点正式化。
    // 纯 netstandard2.1：不引用 UnityEngine / assembly_valheim / BepInEx / Harmony / Jotunn。
    //
    // 职责：
    //   1) 槽位索引归属（0..5 = 食物 3 + 箭矢 3，复用 FoodQuickbarRules / ArrowQuickbarRules 既有常量）；
    //   2) 槽 → 所属组 + 组内下标（宿主据此读 CfgFoodQuickKeys / CfgArrowQuickKeys 实际绑定，不硬编码 F 键）；
    //   3) 显隐 / 数量文本 / 快捷键文案 / 键名字号缩档 纯判定（宿主把 stack 与已格式化键名喂进来）；
    //   4) 布局参数（格尺寸/间距/背景透明度/固定锚点）+ 2×3 坐标（食物上行、箭矢下行）单一真源；
    //      行内紧凑（M6-15）：同 row 有物格从左往右排、空槽不占位，语义槽位不变。
    //
    // 联机口径：数据只读自 FoodQuickbarRuntime.Live[0..5]，无新 RPC；本层零状态、零副作用。
    // ================================================================================================
    public static class HudQuickbarRules
    {
        // ---------- 布局参数（1920×1080 参考分辨率，与 DouluoHud canvas 同缩放口径） ----------

        /// <summary>每格边长（px，32~40 建议区间内）。</summary>
        public const float CellSize = 34f;

        /// <summary>格间间距（px，水平与垂直同用）。</summary>
        public const float CellGap = 4f;

        /// <summary>格子背景底透明度（半透明不挡视线，0.3~0.5 区间）。</summary>
        public const float BackgroundAlpha = 0.38f;

        /// <summary>
        /// 六格条固定锚点：root 左下锚点距 canvas 左下角的 x 偏移（CanvasScaler 参考系 1920×1080，非屏幕像素）。
        /// M6-16 尘拍板：原血条吸附（Hud.m_healthBarFast 取角点）自 M6-11 上线起静默空转（目标 null/尺寸 0 走
        /// 早退、无日志），六格实际一直落在兜底位 (500,130)；尘端内目检确认该位置完美，遂将兜底位定为正式固定
        /// 锚点，不再依赖血条吸附。原血条右缘偏移量及血条吸附链路随本单删除。
        /// </summary>
        public const float AnchorLeftX = 500f;

        /// <summary>六格条固定锚点：root 左下锚点距 canvas 左下角的 y 偏移（口径同 AnchorLeftX）。</summary>
        public const float AnchorBottomY = 130f;

        // ---------- 2×3 布局（M6-14：食物 3 格在上、箭矢 3 格在下） ----------

        /// <summary>列数 = 组内下标 0..2。</summary>
        public const int CellColumns = 3;

        /// <summary>行数（0=食物上行，1=箭矢下行）。</summary>
        public const int CellRows = 2;

        /// <summary>
        /// 六格条总宽 = 3×CellSize + 2×CellGap = 110（px）。
        /// 仅用于 root 尺寸兜底；root 无整体底图、各格自带底图，行内紧凑后仍用固定 110 不影响布局。
        /// </summary>
        public const float BarWidth = CellColumns * CellSize + (CellColumns - 1) * CellGap;

        /// <summary>六格条总高 = 2×CellSize + 1×CellGap = 72（px）。</summary>
        public const float BarHeight = CellRows * CellSize + (CellRows - 1) * CellGap;

        // ---------- 槽位归属 ----------

        /// <summary>槽索引是否落在 6 格专用容器内（0..5）。</summary>
        public static bool IsValidSlot(int slot)
        {
            return slot >= 0 && slot < FoodQuickbarRules.TotalSlotCount;
        }

        public static bool IsFoodSlot(int slot)
        {
            return FoodQuickbarRules.IsFoodSlot(slot);
        }

        public static bool IsArrowSlot(int slot)
        {
            return ArrowQuickbarRules.IsArrowSlot(slot);
        }

        /// <summary>组内下标（0..2）：食物槽 = slot 本身；箭矢槽 = slot - ArrowSlotStart。</summary>
        public static int GroupIndex(int slot)
        {
            return IsArrowSlot(slot) ? slot - FoodQuickbarRules.ArrowSlotStart : slot;
        }

        /// <summary>槽所属行（0=食物上行，1=箭矢下行）。</summary>
        public static int RowOf(int slot)
        {
            return IsArrowSlot(slot) ? 1 : 0;
        }

        /// <summary>槽所属列（组内下标 0..2）。</summary>
        public static int ColumnOf(int slot)
        {
            return GroupIndex(slot);
        }

        /// <summary>槽格左下角锚点 x（列下标 ×（格宽+间距），bottom-left 锚点口径）。</summary>
        public static float CellX(int slot)
        {
            return ColumnOf(slot) * (CellSize + CellGap);
        }

        /// <summary>槽格左下角锚点 y（食物上行在上、箭矢下行在下；bottom-left 锚点口径）。</summary>
        public static float CellY(int slot)
        {
            return (CellRows - 1 - RowOf(slot)) * (CellSize + CellGap);
        }

        // ---------- 行内紧凑（M6-15：同 row 有物格从左往右排，空槽不占位；视觉位移动、语义槽位不变） ----------

        /// <summary>
        /// 行内紧凑视觉列号：同 row 内排在它前面且有物的格数（0..2）。
        /// 空槽 / 非法槽 / occupied 数组长度不足 6 → -1（-1 时 CompactCellX 回退语义列，显隐仍由 stack 决定）。
        /// </summary>
        public static int CompactColumn(bool[] occupied, int slot)
        {
            if (occupied == null || occupied.Length < FoodQuickbarRules.TotalSlotCount) return -1;
            if (!IsValidSlot(slot) || !occupied[slot]) return -1;

            int row = RowOf(slot);
            int col = ColumnOf(slot);
            int visual = 0;
            for (int i = 0; i < FoodQuickbarRules.TotalSlotCount; i++)
            {
                if (RowOf(i) != row) continue;
                if (ColumnOf(i) < col && occupied[i]) visual++;
            }
            return visual;
        }

        /// <summary>紧凑后槽格左下角锚点 x = 视觉列 ×（格宽+间距）；空槽返回原语义列 X（宿主隐藏不摆位，值无害）。</summary>
        public static float CompactCellX(bool[] occupied, int slot)
        {
            int c = CompactColumn(occupied, slot);
            return c < 0 ? CellX(slot) : c * (CellSize + CellGap);
        }

        // ---------- 显隐 / 文本 ----------

        /// <summary>槽内有物且堆叠 &gt; 0 才显示该格（空槽整格隐藏）。</summary>
        public static bool IsVisible(int stack)
        {
            return stack > 0;
        }

        /// <summary>右下角剩余数量文本（空槽返回空串）。InvariantCulture 保证联机两端一致。</summary>
        public static string FormatCount(int stack)
        {
            return stack > 0 ? stack.ToString(CultureInfo.InvariantCulture) : "";
        }

        /// <summary>左上角快捷键文案：宿主已用 ShortcutFormatter.FormatCompact 格式化，此处仅兜底空串 → "-"。</summary>
        public static string FormatKeyLabel(string boundLabel)
        {
            return string.IsNullOrEmpty(boundLabel) ? ShortcutFormatter.EmptyLabel : boundLabel;
        }

        /// <summary>
        /// 键名框字号缩档：按缩写后键名字符数逐档回退，保证长键名（如 Ctrl+1 / Shift+1）在 28px 级
        /// 键名框内不出格、不压到物品图标。9 号基准、8 号六字符、7 号七字符、6 号兜底（病态多修饰组合）。
        /// </summary>
        public static int KeyFontSize(string boundLabel)
        {
            int len = string.IsNullOrEmpty(boundLabel) ? 0 : boundLabel.Length;
            if (len <= 5) return 9;
            if (len == 6) return 8;
            if (len == 7) return 7;
            return 6;
        }

        /// <summary>
        /// 单格纯视图模型：紧凑后 2×3 左下角锚点坐标 + 显隐 + 快捷键文案 + 数量文本。
        /// X 走行内紧凑（CompactCellX，视觉位移动）；Y 仍按行；KeyLabel/CountText 仍按本槽语义数据（第 3 格
        /// 物品显示在第 2 位但标签仍是它自己的绑定键），实现「视觉紧凑、语义槽位不变」。
        /// </summary>
        public static HudQuickbarCellView ComputeCell(bool[] occupied, int slot, int stack, string boundKeyLabel)
        {
            return new HudQuickbarCellView
            {
                X = CompactCellX(occupied, slot),
                Y = CellY(slot),
                Visible = IsVisible(stack),
                KeyLabel = FormatKeyLabel(boundKeyLabel),
                CountText = FormatCount(stack),
            };
        }
    }

    /// <summary>单个 HUD 六格格的纯视图模型（宿主 UGUI 层直接消费；X/Y 为紧凑后 2×3 布局左下角锚点坐标）。</summary>
    public struct HudQuickbarCellView
    {
        public float X;
        public float Y;
        public bool Visible;
        public string KeyLabel;
        public string CountText;
    }
}
