using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace DouluoDalu
{
    // ============================================================================================
    // M8-03 ui1 演出资源选择器（点选模态，尘要的「点点点自选动作 + 试播」）。
    // 独立模态（UiModalStack + 动态 sortingOrder，PhantomChoicePanel / SkillForgePanel 先例）：
    //   · 三种模式：Anim（110 人形白名单 Trigger，生物动画天然不出现）/ Sound（sfx_*/fx_* prefab）/ Vfx（19 预设 + 颜色 + 缩放滑条）。
    //   · 点选列表行 = 真机试播（Animator.SetTrigger / SoundBrowser.PlaySound（staged 克隆纯本地试听）/ SoulSkillFx.SpawnPresetVfx）+ 选中高亮。
    //   · 「确认选择」回填值并关闭（Vfx 连颜色/缩放一起回填）；「无」写 "none"（vfx 写空串）。
    // 铁律：除按钮 targetGraphic/遮罩/输入框/滚动遮罩/滑条把手外，所有 Graphic raycastTarget=false。
    // ============================================================================================

    public enum PresentationPickerKind
    {
        Anim,
        Sound,
        Vfx
    }

    /// <summary>点选结果：Value 为动作/音效/预设名；Vfx 模式另带颜色（#RRGGBB）与缩放。</summary>
    public sealed class PresentationPickResult
    {
        public string Value = "";
        public string VfxColor = "";
        public float VfxScale = 1f;
    }

    public static class PresentationResourcePicker
    {
        public const string ModalId = UiModalIds.PresentationPicker;

        private const float PanelW = 780f;
        private const float PanelH = 620f;
        private const int CategorySlotCount = 16; // 分类页签槽位（含空槽；§2.2 CountFromPrespickerCatSlots 真源）

        private static GameObject s_canvasGo;
        private static RectTransform s_overlay;
        private static RectTransform s_panelRoot;

        private static TMP_InputField s_searchField;
        private static readonly List<Button> s_catBtns = new List<Button>();
        private static readonly List<TMP_Text> s_catLabels = new List<TMP_Text>();
        private static ScrollRect s_listScroll;
        private static readonly List<Row> s_rows = new List<Row>();
        private static TMP_Text s_status;

        private static TMP_InputField s_colorField;
        private static Slider s_scaleSlider;
        private static bool s_suppressSlider;
        private static RectTransform s_vfxArea;

        private static PresentationPickerKind s_kind = PresentationPickerKind.Anim;
        private static int s_cat;
        private static string s_search = "";
        private static string s_current = "";
        private static string s_vfxColor = "#FFFFFF";
        private static float s_vfxScale = 1f;
        private static Action<PresentationPickResult> s_onSelect;
        private static List<string> s_soundNames = new List<string>();
        private static bool s_built;

        private sealed class Row
        {
            public RectTransform Root;
            public Button Button;
            public TMP_Text Label;
            public Image Bg;          // B32：选中行底色（selRow）需要回刷
            public string Value;      // B32：当前行原始值（与 s_current 比对判选中）
        }

        // ============================================================================================
        // 开 / 关
        // ============================================================================================

        public static void Open(PresentationPickerKind kind, string currentValue, string currentVfxColor, float currentVfxScale, Action<PresentationPickResult> onSelect)
        {
            if (s_overlay == null) BuildPanel();
            if (s_overlay == null) return;
            s_kind = kind;
            s_cat = 0;
            s_search = "";
            s_current = currentValue ?? "";
            s_vfxColor = string.IsNullOrWhiteSpace(currentVfxColor) ? "#FFFFFF" : currentVfxColor.Trim();
            s_vfxScale = currentVfxScale > 0f ? Mathf.Clamp(currentVfxScale, 0.5f, 2.5f) : 1f;
            s_onSelect = onSelect;
            if (s_kind == PresentationPickerKind.Sound) GatherSounds();
            RaiseSortingAboveInventory();
            Refresh();
            s_canvasGo.SetActive(true);
            UiModalStack.Open(ModalId, Close);
        }

        private static void RaiseSortingAboveInventory()
        {
            if (s_canvasGo == null) return;
            var gui = InventoryGui.instance;
            if (gui == null) return;
            Canvas guiCanvas;
            try { guiCanvas = gui.GetComponentInParent<Canvas>(); }
            catch (Exception e) { if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[PresPicker] invGui canvas resolve failed: " + e.Message); return; }
            if (guiCanvas == null) return;
            var canvas = s_canvasGo.GetComponent<Canvas>();
            if (canvas == null) return;
            int target = PhantomChoiceSorting.Raise(guiCanvas.sortingOrder,
                PhantomChoiceSorting.Margin + PhantomChoiceSorting.ModalDelta,
                PhantomChoiceSorting.Fallback + PhantomChoiceSorting.ModalDelta);
            if (canvas.sortingOrder != target) canvas.sortingOrder = target;
        }

        private static void Close()
        {
            if (s_canvasGo != null) s_canvasGo.SetActive(false);
            UiModalStack.Close(ModalId);
            s_onSelect = null;
        }

        public static void HideIfOpen()
        {
            Close();
        }

        // ============================================================================================
        // 面板构建（独立全屏 Canvas，幂等）
        // ============================================================================================

        private static void BuildPanel()
        {
            EnsureHost();
            if (s_built || s_canvasGo == null) return;

            s_overlay = DdUiKit.NewRect(s_canvasGo.transform, "PresPickerOverlay", Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f));
            s_overlay.offsetMin = Vector2.zero;
            s_overlay.offsetMax = Vector2.zero;

            var backdrop = DdUiKit.NewBackdrop(s_overlay, "Backdrop", new Color(0f, 0f, 0f, 0.6f), true);
            var backdropBtn = backdrop.gameObject.AddComponent<Button>();
            backdropBtn.targetGraphic = backdrop;
            backdropBtn.onClick.AddListener(Close);
            s_backdropBtn = backdropBtn;

            s_panelRoot = DdUiKit.NewWoodCenteredPanel(s_overlay, "Panel", new Vector2(PanelW, PanelH), 5f, 4f);   // r27：木纹 + litpanel

            // B32：统一标题条（tokens §2：card 底 + cardBd 2px 金边 + 金标题 20 粗左对齐）
            Text titleText;
            DdUiKit.NewTitleBar(s_panelRoot, PanelW, "演出资源选择器", out titleText);

            var closeBtn = DdUiKit.NativeTab(s_panelRoot, "CloseBtn", "关闭",
                new Vector2(PanelW - 86f, 13f), new Vector2(64f, 28f), 12, out TMP_Text _);
            s_closeBtn = closeBtn;
            if (closeBtn != null)
            {
                closeBtn.navigation = new Navigation { mode = Navigation.Mode.None };
                closeBtn.onClick.AddListener(Close);
            }

            DdUiKit.NativeDivider(s_panelRoot, "DivTitle", new Vector2(16f, 52f), PanelW - 32f);

            s_searchField = BuildSearchField(s_panelRoot, "SearchField", new Vector2(16f, 60f), new Vector2(PanelW - 32f, 28f));
            if (s_searchField != null)
            {
                s_searchField.onValueChanged.AddListener(delegate { s_search = s_searchField.text ?? ""; RebuildList(); });
            }

            // 分类页签：4 列 × 4 行（16 槽，动画/音效各 13 类）
            const float catW = (PanelW - 32f - 8f * 3f) / 4f;
            const float catH = 22f;
            const float catGapY = 5f;
            float catTop = 96f;
            for (int i = 0; i < CategorySlotCount; i++)
            {
                int col = i % 4;
                int row = i / 4;
                var btn = DdUiKit.NativeTab(s_panelRoot, "CatBtn" + i, "",
                    new Vector2(16f + col * (catW + 8f), catTop + row * (catH + catGapY)),
                    new Vector2(catW, catH), 11, out TMP_Text label);
                if (btn == null) { s_catBtns.Add(null); s_catLabels.Add(null); continue; }
                btn.navigation = new Navigation { mode = Navigation.Mode.None };
                int idx = i;
                btn.onClick.AddListener(delegate { OnCategoryClicked(idx); });
                s_catBtns.Add(btn);
                s_catLabels.Add(label);
            }

            // 列表
            RectTransform content;
            s_listScroll = DdUiKit.NativeScrollBox(s_panelRoot, "ListScroll",
                new Vector2(16f, 210f), new Vector2(PanelW - 32f, 270f), 4f, 4f, 4f, out content,
                DdUiKit.NativePalette.ScrollWoodFill, plainEdge: true);   // r38：独立面板列表底
            s_listScroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
            s_listScroll.scrollSensitivity = 40f;

            // VFX 专用：颜色 + 缩放滑条（仅 Vfx 模式显示）
            s_vfxArea = DdUiKit.NewRect(s_panelRoot, "VfxArea", new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f));
            s_vfxArea.anchoredPosition = new Vector2(16f, -488f);
            s_vfxArea.sizeDelta = new Vector2(PanelW - 32f, 56f);

            var colorLabel = DdUiKit.NativeText(s_vfxArea, "ColorLabel", new Vector2(0f, 4f), new Vector2(90f, 22f),
                12, DdUiKit.UiReskin.Ink, TextAnchor.MiddleLeft, false);
            if (colorLabel != null) colorLabel.text = "特效颜色";

            s_colorField = BuildSearchField(s_vfxArea, "ColorField", new Vector2(96f, 0f), new Vector2(160f, 26f));
            if (s_colorField != null)
            {
                s_colorField.characterLimit = 9;
                s_colorField.onValueChanged.AddListener(delegate { s_vfxColor = s_colorField.text ?? ""; });
            }
            var colorPh = s_colorField != null ? s_colorField.placeholder as TMP_Text : null;
            if (colorPh != null) colorPh.text = "#RRGGBB";

            var scaleLabel = DdUiKit.NativeText(s_vfxArea, "ScaleLabel", new Vector2(276f, 4f), new Vector2(60f, 22f),
                12, DdUiKit.UiReskin.Ink, TextAnchor.MiddleLeft, false);
            if (scaleLabel != null) scaleLabel.text = "缩放";

            s_scaleSlider = BuildSlider(s_vfxArea, "ScaleSlider", new Vector2(340f, 0f), new Vector2(260f, 22f), 0.5f, 2.5f);
            if (s_scaleSlider != null)
            {
                s_scaleSlider.onValueChanged.AddListener(delegate { if (!s_suppressSlider) s_vfxScale = s_scaleSlider.value; });
            }
            s_vfxArea.gameObject.SetActive(false);

            s_status = DdUiKit.NativeText(s_panelRoot, "Status", new Vector2(16f, 548f), new Vector2(PanelW - 32f, 22f),
                11, DdUiKit.UiReskin.InkDim, TextAnchor.MiddleLeft, false);
            if (s_status != null)
            {
                s_status.enableAutoSizing = false;
                s_status.textWrappingMode = TextWrappingModes.NoWrap;
                s_status.overflowMode = TextOverflowModes.Ellipsis;
            }

            // 底部按钮：确认选择 / 无 / 取消
            var confirmBtn = DdUiKit.NativeTab(s_panelRoot, "ConfirmBtn", "确认选择",
                new Vector2(PanelW - 16f - 288f, 574f), new Vector2(88f, 28f), 12, out TMP_Text _);
            s_confirmBtn = confirmBtn;
            if (confirmBtn != null)
            {
                confirmBtn.navigation = new Navigation { mode = Navigation.Mode.None };
                confirmBtn.onClick.AddListener(OnConfirm);
                // B32：主按钮档（btnPri + gold 2px + white 粗）
                DdUiKit.SetTabButtonColors(confirmBtn, DdUiKit.UiReskin.BtnPri, DdUiKit.UiReskin.Gold);
                DdUiKit.PinTabLabelColor(confirmBtn, DdUiKit.UiReskin.White);
            }

            var noneBtn = DdUiKit.NativeTab(s_panelRoot, "NoneBtn", "无（不播）",
                new Vector2(PanelW - 16f - 192f, 574f), new Vector2(88f, 28f), 12, out TMP_Text _);
            s_noneBtn = noneBtn;
            if (noneBtn != null)
            {
                noneBtn.navigation = new Navigation { mode = Navigation.Mode.None };
                noneBtn.onClick.AddListener(OnNone);
            }

            var cancelBtn = DdUiKit.NativeTab(s_panelRoot, "CancelBtn", "取消",
                new Vector2(PanelW - 16f - 96f, 574f), new Vector2(88f, 28f), 12, out TMP_Text _);
            s_cancelBtn = cancelBtn;
            if (cancelBtn != null)
            {
                cancelBtn.navigation = new Navigation { mode = Navigation.Mode.None };
                cancelBtn.onClick.AddListener(Close);
            }

            s_built = true;
            s_canvasGo.SetActive(false);
        }

        // ---------- dd_uiprobe 面板级只读探针（B2；纯读取，绝不触发回调、绝不改状态） ----------

        /// <summary>dd_uiprobe 面板级探针：宿主根节点（画布 GO；未建返回 null）。</summary>
        public static GameObject ProbeRoot { get { return s_canvasGo; } }

        /// <summary>dd_uiprobe 面板级探针：自建 Canvas（未建返回 null）。</summary>
        public static Canvas ProbeCanvas { get { return s_canvasGo != null ? s_canvasGo.GetComponent<Canvas>() : null; } }

        /// <summary>dd_uiprobe 面板级探针：内容是否已构建（构建闩，纯读取）。</summary>
        public static bool ProbeBuilt { get { return s_built; } }

        /// <summary>dd_uiprobe 面板级探针：内部可见态（规格 §1.3 逐面板口径）。</summary>
        public static bool ProbeShown { get { return s_built && s_canvasGo != null && s_canvasGo.activeSelf; } }

        private static void EnsureHost()
        {
            if (s_canvasGo != null) return;
            s_canvasGo = new GameObject("DouluoDalu_PresPicker");
            UnityEngine.Object.DontDestroyOnLoad(s_canvasGo);

            var canvas = s_canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = PhantomChoiceSorting.Fallback;

            var scaler = s_canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;

            s_canvasGo.AddComponent<GraphicRaycaster>();
            if (UnityEngine.EventSystems.EventSystem.current == null)
            {
                var es = new GameObject("DouluoDalu_PresPickerEventSystem");
                es.AddComponent<UnityEngine.EventSystems.EventSystem>();
                es.AddComponent<UnityEngine.EventSystems.StandaloneInputModule>();
                UnityEngine.Object.DontDestroyOnLoad(es);
            }
        }

        // ============================================================================================
        // 刷新
        // ============================================================================================

        private static void Refresh()
        {
            RefreshCategories();
            RebuildList();
            if (s_vfxArea != null) s_vfxArea.gameObject.SetActive(s_kind == PresentationPickerKind.Vfx);
            if (s_kind == PresentationPickerKind.Vfx)
            {
                if (s_colorField != null) s_colorField.text = s_vfxColor;
                SetSliderValue(s_scaleSlider, s_vfxScale);
            }
            if (s_searchField != null) s_searchField.text = s_search;
        }

        private static IReadOnlyList<string> CategoryNames()
        {
            if (s_kind == PresentationPickerKind.Anim) return PresentationResourceCatalog.AnimCategoryNames;
            if (s_kind == PresentationPickerKind.Sound) return PresentationResourceCatalog.SoundCategoryNames;
            return new string[] { "全部" };
        }

        private static void RefreshCategories()
        {
            var names = CategoryNames();
            for (int i = 0; i < s_catBtns.Count; i++)
            {
                var btn = s_catBtns[i];
                if (btn == null) continue;
                bool visible = i < names.Count;
                btn.gameObject.SetActive(visible);
                if (!visible) continue;
                var label = s_catLabels[i];
                if (label != null) label.text = names[i];
                btn.interactable = s_cat != i;
            }
        }

        private static void OnCategoryClicked(int index)
        {
            var names = CategoryNames();
            if (index < 0 || index >= names.Count) return;
            s_cat = index;
            RefreshCategories();
            RebuildList();
        }

        private static void RebuildList()
        {
            for (int i = 0; i < s_rows.Count; i++)
            {
                if (s_rows[i] != null && s_rows[i].Root != null) UnityEngine.Object.Destroy(s_rows[i].Root.gameObject);
            }
            s_rows.Clear();
            if (s_listScroll == null || s_listScroll.content == null) return;

            List<string> list;
            if (s_kind == PresentationPickerKind.Anim) list = PresentationPicker.FilterAnimTriggers(s_cat, s_search);
            else if (s_kind == PresentationPickerKind.Sound) list = PresentationPicker.FilterSounds(s_soundNames, s_cat, s_search);
            else list = PresentationPicker.FilterVfx(s_search);

            for (int i = 0; i < list.Count; i++)
            {
                s_rows.Add(BuildRow(s_listScroll.content, "Row" + i, list[i]));
            }
            if (s_status != null)
            {
                string kindName = s_kind == PresentationPickerKind.Anim ? "动作" : (s_kind == PresentationPickerKind.Sound ? "音效" : "特效预设");
                s_status.text = "共 " + list.Count + " 个" + kindName + " · 点选即可试播试听";
            }
        }

        private static Row BuildRow(RectTransform content, string name, string value)
        {
            var row = new Row();
            const float rowH = 30f;
            row.Root = DdUiKit.NewRect(content, name, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f));
            row.Root.sizeDelta = new Vector2(0f, rowH);
            var le = row.Root.gameObject.AddComponent<LayoutElement>();
            le.minHeight = rowH;
            le.preferredHeight = rowH;

            bool sel = !string.IsNullOrEmpty(s_current) && string.Equals(s_current, value, StringComparison.Ordinal);
            var bg = DdUiKit.NewImage(row.Root, "Bg", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero,
                sel ? DdUiKit.UiReskin.SelRow : new Color(1f, 1f, 1f, 0f), DdUiKit.RoundSprite(6f), Image.Type.Sliced, true);   // B32：选中行 selRow
            row.Bg = bg;
            row.Value = value;
            bg.rectTransform.anchorMin = Vector2.zero;
            bg.rectTransform.anchorMax = Vector2.one;
            bg.rectTransform.offsetMin = Vector2.zero;
            bg.rectTransform.offsetMax = Vector2.zero;

            row.Label = DdUiKit.NativeText(row.Root, "Label", new Vector2(8f, 2f), new Vector2(PanelW - 48f, rowH - 4f),
                12, DdUiKit.UiReskin.White, TextAnchor.MiddleLeft, false);           // B32：深列表底盒上白字
            if (row.Label != null)
            {
                string display = s_kind == PresentationPickerKind.Anim && PresentationResourceCatalog.HasDisplacement(value) ? value + "（带位移）" : value;
                row.Label.text = display;
                row.Label.enableAutoSizing = false;
                row.Label.textWrappingMode = TextWrappingModes.NoWrap;
                row.Label.overflowMode = TextOverflowModes.Ellipsis;
            }

            row.Button = row.Root.gameObject.AddComponent<Button>();
            row.Button.targetGraphic = bg;
            row.Button.navigation = new Navigation { mode = Navigation.Mode.None };
            string v = value;
            row.Button.onClick.AddListener(delegate { OnRowClicked(v); });
            return row;
        }

        /// <summary>B32：点选后把选中行底色刷成 selRow（其余透出列表底盒）。</summary>
        private static void PaintRowSelection()
        {
            for (int i = 0; i < s_rows.Count; i++)
            {
                Row r = s_rows[i];
                if (r == null || r.Bg == null) continue;
                bool sel = !string.IsNullOrEmpty(s_current) && string.Equals(s_current, r.Value, StringComparison.Ordinal);
                r.Bg.color = sel ? DdUiKit.K(DdUiKit.UiReskin.SelRow) : new Color(1f, 1f, 1f, 0f);
            }
        }

        private static void OnRowClicked(string value)
        {
            s_current = value;
            PaintRowSelection();
            if (s_kind == PresentationPickerKind.Anim)
            {
                SharedAnimRouter.Play(value); // 22 单：预览克隆存活则打克隆，否则回落真玩家
                if (s_status != null) s_status.text = "已试播动作：" + value;
            }
            else if (s_kind == PresentationPickerKind.Sound)
            {
                bool ok = SoundBrowser.PlaySound(value);
                if (s_status != null) s_status.text = (ok ? "已试听音效：" : "未找到音效：") + value;
            }
            else
            {
                TryPreviewVfx(value);
                if (s_status != null) s_status.text = "已选中特效预设：" + value;
            }
        }

        private static void OnConfirm()
        {
            var result = new PresentationPickResult();
            if (s_kind == PresentationPickerKind.Vfx)
            {
                result.Value = s_current;
                result.VfxColor = s_colorField != null ? (s_colorField.text ?? "").Trim() : s_vfxColor;
                result.VfxScale = s_scaleSlider != null ? s_scaleSlider.value : s_vfxScale;
            }
            else
            {
                result.Value = s_current;
            }
            var cb = s_onSelect;
            Close();
            if (cb != null) cb(result);
        }

        private static void OnNone()
        {
            var result = new PresentationPickResult();
            result.Value = s_kind == PresentationPickerKind.Vfx ? "" : "none";
            result.VfxColor = "";
            result.VfxScale = 1f;
            var cb = s_onSelect;
            Close();
            if (cb != null) cb(result);
        }

        // ============================================================================================
        // 试播试听（真机，端内验证）
        // ============================================================================================

        private static void TryPreviewVfx(string preset)
        {
            var p = Player.m_localPlayer;
            if (p == null || string.IsNullOrEmpty(preset)) return;
            Color color = SoulSkillFx.ParseHexColor(s_colorField != null ? (s_colorField.text ?? "").Trim() : s_vfxColor, Color.white);
            float scale = s_scaleSlider != null ? s_scaleSlider.value : 1f;
            Vector3 origin = p.transform.position + Vector3.up * 1.2f;
            Vector3 forward = p.transform.forward;
            SoulSkillFx.SpawnPresetVfx(p, preset, color, scale, origin, forward,
                origin + forward * 3f, 4.5f, 80f, 10f, "", false, false);
        }

        private static void GatherSounds()
        {
            s_soundNames.Clear();
            try
            {
                var scene = ZNetScene.instance;
                if (scene == null || scene.m_prefabs == null) return;
                for (int i = 0; i < scene.m_prefabs.Count; i++)
                {
                    var go = scene.m_prefabs[i];
                    if (go == null || string.IsNullOrEmpty(go.name)) continue;
                    if (!go.name.StartsWith("sfx", StringComparison.OrdinalIgnoreCase)
                        && !go.name.StartsWith("fx_", StringComparison.OrdinalIgnoreCase)) continue;
                    if (go.GetComponent<AudioSource>() == null) continue;
                    s_soundNames.Add(go.name);
                }
                s_soundNames.Sort(StringComparer.OrdinalIgnoreCase);
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[PresPicker] gather sounds failed: " + e.Message);
            }
        }

        // ============================================================================================
        // 输入/滑条原语（复用 SkillForgePanel / PhantomChoicePanel 范式）
        // ============================================================================================

        private static TMP_InputField BuildSearchField(RectTransform parent, string name, Vector2 pos, Vector2 size)
        {
            var root = DdUiKit.NewRect(parent, name, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f));
            root.anchoredPosition = new Vector2(pos.x, -pos.y);
            root.sizeDelta = size;

            var bg = DdUiKit.NewImage(root, "Bg", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero,
                DdUiKit.UiReskin.SearchBg, DdUiKit.RoundSprite(4f), Image.Type.Sliced, true);   // B32：输入框底 searchBg（tokens §3）
            bg.rectTransform.anchorMin = Vector2.zero;
            bg.rectTransform.anchorMax = Vector2.one;
            bg.rectTransform.offsetMin = Vector2.zero;
            bg.rectTransform.offsetMax = Vector2.zero;

            var text = DdUiKit.NativeText(root, "Text", new Vector2(8f, 0f), new Vector2(size.x - 16f, size.y),
                13, DdUiKit.UiReskin.White, TextAnchor.MiddleLeft, false);
            if (text != null)
            {
                text.text = "";
                text.enableAutoSizing = false;
                text.textWrappingMode = TextWrappingModes.NoWrap;
                text.overflowMode = TextOverflowModes.Ellipsis;
            }

            var ph = DdUiKit.NativeText(root, "Placeholder", new Vector2(8f, 0f), new Vector2(size.x - 16f, size.y),
                13, DdUiKit.UiReskin.PhCol, TextAnchor.MiddleLeft, false);
            if (ph != null)
            {
                ph.text = "搜索…";
                ph.enableAutoSizing = false;
                ph.textWrappingMode = TextWrappingModes.NoWrap;
                ph.overflowMode = TextOverflowModes.Ellipsis;
            }

            if (text == null || ph == null)
            {
                UnityEngine.Object.Destroy(root.gameObject);
                return null;
            }

            var field = root.gameObject.AddComponent<TMP_InputField>();
            field.textComponent = text;
            field.placeholder = ph;
            field.image = bg;
            field.characterLimit = 48;
            field.lineType = TMP_InputField.LineType.SingleLine;
            return field;
        }

        // 手工构建 UGUI Slider（DdUiKit 无 Slider helper，PhantomChoicePanel 范式）；raycastTarget 铁律：仅 handle true。
        private static Slider BuildSlider(RectTransform parent, string name, Vector2 pos, Vector2 size, float min, float max)
        {
            var root = DdUiKit.NewRect(parent, name, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f));
            root.anchoredPosition = new Vector2(pos.x, -pos.y);
            root.sizeDelta = size;

            var track = DdUiKit.NewRect(root, "Track", new Vector2(0f, 0.2f), new Vector2(1f, 0.8f), new Vector2(0.5f, 0.5f));
            track.offsetMin = Vector2.zero;
            track.offsetMax = Vector2.zero;
            var trackImg = track.gameObject.AddComponent<Image>();
            trackImg.color = DdUiKit.K(DdUiKit.UiReskin.SearchBg);   // B32：轨道 searchBg
            trackImg.sprite = DdUiKit.RoundSprite(3f);
            trackImg.type = Image.Type.Sliced;
            trackImg.raycastTarget = false;

            var fillArea = DdUiKit.NewRect(root, "FillArea", Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f));
            fillArea.offsetMin = new Vector2(6f, 0f);
            fillArea.offsetMax = new Vector2(-6f, 0f);
            var fill = DdUiKit.NewRect(fillArea, "Fill", new Vector2(0f, 0.3f), new Vector2(0f, 0.7f), new Vector2(0f, 0.5f));
            fill.offsetMin = Vector2.zero;
            fill.offsetMax = Vector2.zero;
            var fillImg = fill.gameObject.AddComponent<Image>();
            fillImg.color = DdUiKit.K(DdUiKit.UiReskin.CardBd);   // B32：已填段 cardBd
            fillImg.sprite = DdUiKit.RoundSprite(2f);
            fillImg.type = Image.Type.Sliced;
            fillImg.raycastTarget = false;

            var handleArea = DdUiKit.NewRect(root, "HandleArea", Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f));
            handleArea.offsetMin = new Vector2(8f, 0f);
            handleArea.offsetMax = new Vector2(-8f, 0f);
            var handle = DdUiKit.NewRect(handleArea, "Handle", new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0.5f, 0.5f));
            handle.sizeDelta = new Vector2(16f, 16f);
            var handleImg = handle.gameObject.AddComponent<Image>();
            handleImg.color = DdUiKit.K(DdUiKit.UiReskin.Gold);   // B32：滑块 gold
            handleImg.sprite = DdUiKit.RoundSprite(8f);
            handleImg.type = Image.Type.Sliced;
            handleImg.raycastTarget = true;

            var slider = root.gameObject.AddComponent<Slider>();
            slider.fillRect = fill;
            slider.handleRect = handle;
            slider.targetGraphic = handleImg;
            slider.direction = Slider.Direction.LeftToRight;
            slider.minValue = min;
            slider.maxValue = max;
            slider.wholeNumbers = false;
            return slider;
        }

        private static void SetSliderValue(Slider slider, float v)
        {
            if (slider == null) return;
            s_suppressSlider = true;
            slider.value = v;
            s_suppressSlider = false;
        }

        // ---------- dd_uiprobe 桥 B6（波 2）：分类选中态真源（只读，零缓存、零写） ----------

        /// <summary>dd_uiprobe 真源：prespicker.cat{i} 当前分类下标（读 s_cat；与产品侧 interactable = s_cat != i 同源）。
        /// 只读、零缓存、零写；面板未建时 s_cat 保持默认 0。</summary>
        public static int ProbeActiveCategory { get { return s_cat; } }

        // ---------- dd_uiprobe 波 2 元素级探针（W2-C3；纯读取，绝不触发回调、绝不改状态） ----------

        /// <summary>dd_uiprobe 元素访问器（波 2 §2.4-6，7 条目 = 5 固定 + cat/row 2 族）。
        /// 未知 key 返回 null；未建即字段真 null；返回**原始字段引用**（伪 null 保留，不归一，规格 §2.3/§4.2）。
        /// 纯读取：绝不触发回调、绝不 SetActive、绝不改 interactable、不扫树/不反射/不缓存。</summary>
        public static Button ProbeElement(string key)
        {
            if (key == null) return null;
            string family;
            int index;
            bool indexed;
            if (!UiProbeCatalog.TryParseElementKey(key, out family, out index, out indexed)) return null;
            if (indexed)
            {
                if (family == "prespicker.cat") return index >= 0 && index < s_catBtns.Count ? s_catBtns[index] : null;
                if (family == "prespicker.row")
                {
                    if (index < 0 || index >= s_rows.Count || s_rows[index] == null) return null;
                    return s_rows[index].Button;
                }
                return null;
            }
            switch (key)
            {
                case "prespicker.backdrop": return s_backdropBtn;
                case "prespicker.close": return s_closeBtn;
                case "prespicker.confirm": return s_confirmBtn;
                case "prespicker.none": return s_noneBtn;
                case "prespicker.cancel": return s_cancelBtn;
                default: return null;
            }
        }

        /// <summary>dd_uiprobe 运行族报数（波 2 §2.2/§6.4）：行容器实际长度；未建 ⇒ 0；未知族 ⇒ 0。禁返回目录 Count。</summary>
        public static int ProbeFamilyCount(string family)
        {
            if (family == "prespicker.row") return s_rows.Count;
            return 0;
        }

        /// <summary>dd_uiprobe 证据访问器 E5（波 2 §3.1b）：当前模式下有效分类数（Anim 13 / Sound 13 / Vfx 1）。
        /// 隐藏槽判据 cond=feature_off 真源（index ≥ 本值 ⇒ 空槽）；转调 CategoryNames()，零缓存零写。</summary>
        public static int ProbeActiveCategoryCount { get { return CategoryNames().Count; } }

        // ---------- dd_uiprobe 波 2 元素级载体（追加于类尾，避免历史锚漂移） ----------

        /// <summary>dd_uiprobe 波 2 载体（键=prespicker.backdrop）：BuildPanel 创建点赋值恰 1，访问器只 return。</summary>
        private static Button s_backdropBtn;

        /// <summary>dd_uiprobe 波 2 载体（键=prespicker.close）：同上。</summary>
        private static Button s_closeBtn;

        /// <summary>dd_uiprobe 波 2 载体（键=prespicker.confirm）：同上。</summary>
        private static Button s_confirmBtn;

        /// <summary>dd_uiprobe 波 2 载体（键=prespicker.none）：同上。</summary>
        private static Button s_noneBtn;

        /// <summary>dd_uiprobe 波 2 载体（键=prespicker.cancel）：同上。</summary>
        private static Button s_cancelBtn;
    }
}
