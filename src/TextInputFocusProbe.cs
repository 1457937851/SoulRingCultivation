using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace DouluoDalu
{
    // 本 mod 文本框焦点探针（单点；2026-12-16 尘报「工坊打字热键泄漏」）。
    //
    // 判据：Unity EventSystem 当前选中的 UI 对象若挂 TMP_InputField 或 legacy InputField 且 isFocused
    // ⇒ 视为「正在往文本框里打字」。
    //
    // 为什么用 EventSystem 而不是逐处登记输入框：全仓两套控件共 8 个输入框——
    //   TMP_InputField：SkillForgePanel 搜索框/分享码/导入框、AdminPanel 三个、SkillLibraryAdminPanel 搜索框、
    //                   PresentationResourcePicker 搜索框/颜色框、PresentationTuningPanel 颜色框/搜索框；
    //   legacy InputField：SkillForgePanel.BuildControlInput / BuildRawInput（参数编辑行）。
    // 逐处登记必然漏，而 EventSystem.currentSelectedGameObject 是 Unity 的单一当前选中对象，
    // 两类 InputField 都继承 Selectable、聚焦时都会成为它 ⇒ 一次探针覆盖全部（含将来新增的）。
    //
    // 纯判定单源在 Core 的 HotkeyGatingRules.IsTextInputActive（离线可测）；本探针只喂「有没有 mod 文本框聚焦」这一事实。
    // 本方法不写 try/catch：EventSystem.current / currentSelectedGameObject 为 null 时按 Unity 惯例安全返回 false，
    // 不触发 catch 棘轮（Gate b）。
    public static class ModTextInputFocusProbe
    {
        /// <summary>当前是否有本 mod 的文本框（TMP_InputField / legacy InputField）处于聚焦态。</summary>
        public static bool AnyFocused()
        {
            EventSystem es = EventSystem.current;
            if (es == null) return false;
            GameObject selected = es.currentSelectedGameObject;
            if (selected == null) return false;
            TMP_InputField tmp = selected.GetComponent<TMP_InputField>();
            if (tmp != null && tmp.isFocused) return true;
            InputField legacy = selected.GetComponent<InputField>();
            if (legacy != null && legacy.isFocused) return true;
            return false;
        }
    }
}
