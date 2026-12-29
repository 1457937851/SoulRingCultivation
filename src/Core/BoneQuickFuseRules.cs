using System;

namespace DouluoDalu
{
    // 背包魂骨快捷融合的「防单击误触」规则（Bug #2）
    // 纯 netstandard2.1：不引用 UnityEngine / BepInEx / Harmony / Jotunn，供离线 xUnit 锁定行为。
    // 产品口径：
    //   * 单击永远放行 => 原版整理 / 存箱 / 丢弃 / 拖拽 / 使用全部不受影响；
    //   * 只有「同一魂骨在 <= 0.35 秒内双击」或「Shift/Alt + 左键」才拦截并快捷融合；
    //   * Ctrl 刻意不参与融合：箱子里 Ctrl+左键是原版快捷存箱，必须保持可用；
    //   * 箱子等外部容器网格一律放行（存箱 / 拿取）。
    public enum BoneFuseDecision
    {
        PassThrough = 0,  // 放行给原版处理
        QuickFuse,        // 拦截并执行快捷融合
    }

    // 双击窗口记录器：触发后立即重置，避免第 3 下连击被误判为又一次双击
    public sealed class BoneDoubleClickTracker
    {
        public const float WindowSeconds = 0.35f;

        // 浮点边界容差：使“恰好 0.35 秒”稳定判为命中（float 减法会引入 1e-7 级误差）
        private const float Epsilon = 0.0001f;

        private string _lastKey;
        private float _lastTime;
        private bool _hasLast;

        public string LastKey { get { return _lastKey ?? ""; } }
        public bool HasPendingClick { get { return _hasLast; } }

        public void Reset()
        {
            _hasLast = false;
            _lastKey = null;
            _lastTime = 0f;
        }

        // 同一物品在窗口内第二次点击 => true 并重置记录；否则登记本次点击并返回 false
        public bool Register(string key, float nowSeconds)
        {
            string k = key ?? "";
            float dt = nowSeconds - _lastTime;
            bool hit = _hasLast && _lastKey == k && dt >= 0f && dt <= WindowSeconds + Epsilon;
            if (hit)
            {
                Reset();
                return true;
            }
            _hasLast = true;
            _lastKey = k;
            _lastTime = nowSeconds;
            return false;
        }

        // 正在拖拽同一格拾起的魂骨时，只核验是否命中上一笔待确认双击（无论命中或超时都清空，避免放回格子误记为新首击）
        public bool ConfirmDoubleClick(string key, float nowSeconds)
        {
            string k = key ?? "";
            float dt = nowSeconds - _lastTime;
            bool hit = _hasLast && _lastKey == k && dt >= 0f && dt <= WindowSeconds + Epsilon;
            Reset();
            return hit;
        }
    }

    public static class BoneQuickFuseRules
    {
        public const float DoubleClickWindow = BoneDoubleClickTracker.WindowSeconds;

        // 魂骨点击身份：部位 + 年份 + 特殊 + 背包格坐标 (x, y)
        // 必须纳入格位坐标，防止 0.35s 内把同外观两颗魂骨跨格换位时误融第二颗
        public static string ItemKey(string slot, int year, string affix, int gridX, int gridY)
        {
            return (slot ?? "") + "|" + year + "|" + (affix ?? "") + "|" + gridX + "," + gridY;
        }

        // Shift / Alt 无论何时都触发融合（前提：未正在拖拽其他物品）；Ctrl 保留给原版快捷存箱，不参与融合
        public static bool IsFuseModifier(bool shiftHeld, bool altHeld)
        {
            return shiftHeld || altHeld;
        }

        public static BoneFuseDecision Decide(
            bool isBoneItem,
            bool insidePlayerInventory,
            bool hasDraggedItem,
            bool draggingSameItem,
            bool fuseModifierHeld,
            bool doubleClickHit)
        {
            if (!isBoneItem) return BoneFuseDecision.PassThrough;
            if (!insidePlayerInventory) return BoneFuseDecision.PassThrough;
            // 拖拽任何物品期间不劫持修饰键点击，放行原版放回/交换
            if (fuseModifierHeld && !hasDraggedItem) return BoneFuseDecision.QuickFuse;
            // 双击融合：要么未拖拽，要么拖拽的正是首击刚拾起的同一件魂骨
            if (doubleClickHit && (!hasDraggedItem || draggingSameItem)) return BoneFuseDecision.QuickFuse;
            return BoneFuseDecision.PassThrough;
        }
    }
}
