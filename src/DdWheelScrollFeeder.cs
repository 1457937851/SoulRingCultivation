using UnityEngine;
using UnityEngine.UI;

namespace DouluoDalu
{
    // M8-20b：ScrollRect 滚轮兜底（MonoBehaviour，挂 ScrollRect 同 GameObject）。
    //
    // 根因：Valheim 1.0.21 新输入系统 InputSystemUIInputModule 的 scrollWheel 字段缺配，全游戏 UGUI
    // 收不到 OnScroll。本组件在 Update 里直接轮询滚轮并改写 ScrollRect.verticalNormalizedPosition，
    // 模块无关、零新依赖、零 Harmony，forge 两列表 + M4 原生背包 + 未来所有经 DdUiKit 创建的 ScrollRect 全受益。
    //
    // 方向与尺度（权威见 DdWheelScrollRules 注释）：
    // - 旧输入系统 Input.mouseScrollDelta.y 每格 ±1（向上滚 = 正）；新系统 ZInput.GetMouseScrollWheel() 向下滚 = 正，取反对齐。
    // - ScrollRect.scrollSensitivity 是「事件 tick（每格约 ±6）」口径，本组件输入是 ±1/格，故乘 6 折算像素/格。
    [RequireComponent(typeof(ScrollRect))]
    [DisallowMultipleComponent]
    public sealed class DdWheelScrollFeeder : MonoBehaviour
    {
        // 事件 tick → 每格滚轮折算因子：InputSystemUIInputModule.scrollDeltaPerTick 默认 6，
        // 即一格格轮 ≈ 6 个事件 tick；本组件输入是 ±1/格，乘此因子即得 scrollSensitivity 原生手感。
        private const float TickPerNotch = 6f;

        private ScrollRect _scrollRect;
        private RectTransform _viewport;
        private Camera _camera;
        private bool _resolved;

        private void Awake()
        {
            _scrollRect = GetComponent<ScrollRect>();
        }

        private void Update()
        {
            if (_scrollRect == null || !_scrollRect.isActiveAndEnabled) return;
            if (_scrollRect.viewport == null || _scrollRect.content == null) return;

            ResolveViewportIfNeeded();
            if (_viewport == null) return;

            // 指针不在 viewport 内不滚，避免多 ScrollRect 抢滚轮；面板关闭时 gameObject 不 active，Update 自然停。
            float wheelDelta = DdWheelScrollRules.NormalizeWheelDelta(Input.mouseScrollDelta.y, ZInput.GetMouseScrollWheel());
            bool pointerInside = RectTransformUtility.RectangleContainsScreenPoint(_viewport, Input.mousePosition, _camera);
            if (!DdWheelScrollRules.ShouldConsumeWheel(pointerInside, _scrollRect.vertical, _scrollRect.horizontal, wheelDelta)) return;

            // 横向滚动用宽度差、纵向用高度差（23 单：原误用 height 高度差致横向跳动）。
            float scrollable = _scrollRect.horizontal
                ? _scrollRect.content.rect.width - _viewport.rect.width
                : _scrollRect.content.rect.height - _viewport.rect.height;
            if (scrollable <= 0f) return;

            float sensitivity = _scrollRect.scrollSensitivity * TickPerNotch;
            float inc = DdWheelScrollRules.WheelToNormalizedDelta(wheelDelta, sensitivity, scrollable);

            if (_scrollRect.vertical)
            {
                _scrollRect.verticalNormalizedPosition = DdWheelScrollRules.ClampNormalized(_scrollRect.verticalNormalizedPosition, inc);
            }
            else if (_scrollRect.horizontal)
            {
                _scrollRect.horizontalNormalizedPosition = DdWheelScrollRules.ClampNormalized(_scrollRect.horizontalNormalizedPosition, inc);
            }
        }

        // viewport/camera 延迟解析：DdUiKit 在 AddComponent 之后才接线 viewport/content，故每帧惰性解析一次。
        private void ResolveViewportIfNeeded()
        {
            if (_resolved) return;
            _viewport = _scrollRect.viewport;
            if (_viewport == null) return;
            var canvas = _viewport.GetComponentInParent<Canvas>();
            _camera = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
            _resolved = true;
        }
    }
}
