using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace DouluoDalu
{
    // M7-05 齿轮：武魂界面「演出自定义」齿轮按钮 + 面板。
    // 齿轮挂在角色页外观页「本命武魂详情卡」右上角；点击弹出**独立全屏 Canvas 居中面板**（AlertModal 范式），
    // 列出当前武魂的真实声音 clip 名表 + pose trigger 名表（SpiritPhantom.ChoiceClipNames / ChoiceTriggerNames 真实枚举），
    // 选择后写 PhantomChoiceStore（本地 json）+ 立即 ForceVisualSync（写 ZDO 字节，联机可见）。
    //
    // 齿轮 r3a（P0 排版重叠修复）：面板从「外观页视图内绝对定位」改为「独立全屏遮罩层居中」（不再叠身份卡/魂骨总览/
    // 提示行），消除幽灵双重文字与提示行右裁断；接入 UiModalStack 让 Esc 先关面板。
    // 铁律（M6-08 根因）：除按钮 targetGraphic 与遮罩外，所有 Graphic raycastTarget=false。
    public static class PhantomChoicePanel
    {
        public const string ModalId = UiModalIds.PhantomChoice;

        private const float OptionH = 24f;

        private static GameObject s_canvasGo;
        private static RectTransform s_overlay;
        private static RectTransform s_panelRoot;
        private static TMP_Text s_titleText;
        private static TMP_Text s_sndHeader;
        private static TMP_Text s_poseHeader;
        private static TMP_Text s_hintText;
        private static ScrollRect s_sndScroll;
        private static ScrollRect s_poseScroll;
        private static readonly List<OptionBtn> s_sndOptions = new List<OptionBtn>();
        private static readonly List<OptionBtn> s_poseOptions = new List<OptionBtn>();
        private static Button s_resetBtn;
        private static Button s_saveBtn;
        // 齿轮r6：调参区（dy/scale 滑条 + 读数 + 恢复默认 + 隐藏/展开）
        private static RectTransform s_tuneArea;
        private static Slider s_dySlider;
        private static Slider s_scaleSlider;
        private static TMP_Text s_dyValue;
        private static TMP_Text s_scaleValue;
        private static Button s_tuneResetBtn;
        private static Button s_hideTuneBtn;
        private static Button s_showTuneBtn;
        private static bool s_tuneVisible;
        private static bool s_suppressSliderEvent;
        private static string s_tuneSoulId = "";
        private static bool s_built;

        private static string s_soulId = "";
        private static string[] s_sndNames = Array.Empty<string>();
        private static string[] s_poseNames = Array.Empty<string>();
        private static int s_sndSel;   // 0=自动，1..N=名表[_sndSel-1]
        private static int s_poseSel;  // 0=自动，1..N=名表[_poseSel-1]

        private sealed class OptionBtn
        {
            public RectTransform Row;
            public Button Button;
            public Image Bg;
            public TMP_Text Label;
        }

        /// <summary>齿轮按钮挂到本命武魂详情卡右上角（WuhunCard）。可重复调用（每次角色页重建在新卡片上重建按钮）。</summary>
        public static void BuildGear(Transform wuhunPlate, Vector2 cardSize)
        {
            if (wuhunPlate == null) return;
            var gearBtn = DdUiKit.NativeTab(wuhunPlate, "PhantomChoiceGear", "设置",
                new Vector2(cardSize.x - 52f, 2f), new Vector2(48f, 20f), 10, out TMP_Text _,
                DdUiKit.UiSkinPalette.Legacy);
            if (gearBtn == null) return;
            gearBtn.navigation = new Navigation { mode = Navigation.Mode.None };
            gearBtn.onClick.AddListener(Open);
            s_gearBtn = gearBtn;
        }

        /// <summary>面板与遮罩挂到独立全屏 Canvas（幂等，只建一次）。初始隐藏。</summary>
        public static void BuildPanel()
        {
            EnsureHost();
            if (s_built || s_canvasGo == null) return;

            s_overlay = DdUiKit.NewRect(s_canvasGo.transform, "PhantomChoiceOverlay", Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f));
            s_overlay.offsetMin = Vector2.zero;
            s_overlay.offsetMax = Vector2.zero;

            var backdrop = DdUiKit.NewBackdrop(s_overlay, "Backdrop", new Color(0f, 0f, 0f, 0.6f), true);
            var backdropBtn = backdrop.gameObject.AddComponent<Button>();
            backdropBtn.targetGraphic = backdrop;
            backdropBtn.onClick.AddListener(Close);
            s_backdropBtn = backdropBtn;

            s_panelRoot = DdUiKit.NewWoodCenteredPanel(s_overlay, "Panel", new Vector2(500f, 420f), 5f, 4f);   // r27

            // B32：统一标题条（tokens §2：card 底 + cardBd 2px 金边 + 金标题左对齐；条 y=8..46）
            var titleBar = DdUiKit.NewRect(s_panelRoot, "TitleBar", new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f));
            titleBar.anchoredPosition = new Vector2(10f, -8f);
            titleBar.sizeDelta = new Vector2(480f, 38f);
            var titleBarImg = titleBar.gameObject.AddComponent<Image>();
            titleBarImg.sprite = DdUiKit.RoundSprite(5f);
            titleBarImg.type = Image.Type.Sliced;
            titleBarImg.color = DdUiKit.K(DdUiKit.UiReskin.Card);
            titleBarImg.raycastTarget = false;
            DdUiKit.NewHollowImage(s_panelRoot, "TitleBarBorder", new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(10f, -8f), new Vector2(480f, 38f), DdUiKit.UiReskin.CardBd, 5f, 2f, false);

            s_titleText = DdUiKit.NativeText(s_panelRoot, "Title", new Vector2(26f, 13f), new Vector2(320f, 28f),
                15, DdUiKit.UiReskin.Gold, TextAnchor.MiddleLeft, false);
            if (s_titleText != null)
            {
                s_titleText.fontStyle = FontStyles.Bold;
                s_titleText.text = "武魂演出自定义";
            }

            // 齿轮r6：「展开调参」常显小按钮（收起态显示，展开态隐藏）；B32：挪进标题条右端（88×28，右内距 12）
            s_showTuneBtn = DdUiKit.NativeTab(s_panelRoot, "ShowTuneBtn", "展开调参",
                new Vector2(390f, 13f), new Vector2(88f, 28f), 11, out TMP_Text _);
            if (s_showTuneBtn != null)
            {
                s_showTuneBtn.navigation = new Navigation { mode = Navigation.Mode.None };
                s_showTuneBtn.onClick.AddListener(OnShowTune);
            }

            DdUiKit.NativeDivider(s_panelRoot, "DivTitle", new Vector2(12f, 52f), 476f);

            s_sndHeader = DdUiKit.NativeText(s_panelRoot, "SndHeader", new Vector2(12f, 56f), new Vector2(230f, 16f),
                12, DdUiKit.UiReskin.Ink, TextAnchor.MiddleLeft, false);
            if (s_sndHeader != null) s_sndHeader.text = "唤出声音";
            s_poseHeader = DdUiKit.NativeText(s_panelRoot, "PoseHeader", new Vector2(256f, 56f), new Vector2(230f, 16f),
                12, DdUiKit.UiReskin.Ink, TextAnchor.MiddleLeft, false);
            if (s_poseHeader != null) s_poseHeader.text = "亮相动作";

            s_sndScroll = DdUiKit.NewVerticalScrollView(s_panelRoot, "SndScroll",
                new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(12f, -76f), new Vector2(230f, 232f), 4f, 4f, DdUiKit.UiReskin.ListBg);   // B32：列表底盒 listBg
            s_poseScroll = DdUiKit.NewVerticalScrollView(s_panelRoot, "PoseScroll",
                new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(256f, -76f), new Vector2(230f, 232f), 4f, 4f, DdUiKit.UiReskin.ListBg);   // B32：列表底盒 listBg

            s_resetBtn = DdUiKit.NativeTab(s_panelRoot, "ResetBtn", "恢复默认",
                new Vector2(12f, 314f), new Vector2(110f, 28f), 11, out TMP_Text _);
            if (s_resetBtn != null)
            {
                s_resetBtn.navigation = new Navigation { mode = Navigation.Mode.None };
                s_resetBtn.onClick.AddListener(OnReset);
            }

            s_saveBtn = DdUiKit.NativeTab(s_panelRoot, "SaveBtn", "保存并关闭",
                new Vector2(250f, 314f), new Vector2(236f, 28f), 12, out TMP_Text _);
            if (s_saveBtn != null)
            {
                s_saveBtn.navigation = new Navigation { mode = Navigation.Mode.None };
                s_saveBtn.onClick.AddListener(OnSave);
                // B32：主按钮档（btnPri 底 + gold 边 + white 粗字）——NativeTab 的态色由 DdTabButton 管，走它的设色口
                DdUiKit.SetTabButtonColors(s_saveBtn, DdUiKit.UiReskin.BtnPri, DdUiKit.UiReskin.Gold);
                DdUiKit.PinTabLabelColor(s_saveBtn, DdUiKit.UiReskin.White);
            }

            s_hintText = DdUiKit.NativeText(s_panelRoot, "Hint", new Vector2(12f, 350f), new Vector2(476f, 48f),
                10, DdUiKit.UiReskin.InkDim, TextAnchor.UpperLeft, false);
            if (s_hintText != null)
            {
                s_hintText.enableAutoSizing = false;
                s_hintText.textWrappingMode = TextWrappingModes.Normal;
                s_hintText.overflowMode = TextOverflowModes.Ellipsis;
                s_hintText.text = "选择后保存；「自动」= 沿用默认自动选型。dy/scale 为本地微调，不同步给队友。";
            }

            BuildTuneArea();

            s_built = true;
            s_canvasGo.SetActive(false);
        }

        // 独立全屏 Canvas 宿主（幂等）：ScreenSpaceOverlay + CanvasScaler 1920×1080 + GraphicRaycaster，
        // sortingOrder 高于角色页面板与 AlertModal，确保盖住外观页且不与身份卡同层重叠。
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
            s_canvasGo = new GameObject("DouluoDalu_PhantomChoice");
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
                var es = new GameObject("DouluoDalu_PhantomChoiceEventSystem");
                es.AddComponent<UnityEngine.EventSystems.EventSystem>();
                es.AddComponent<UnityEngine.EventSystems.StandaloneInputModule>();
                UnityEngine.Object.DontDestroyOnLoad(es);
            }
        }

        private static void Open()
        {
            if (s_overlay == null) return;
            RaiseSortingAboveInventory();
            s_tuneVisible = !PhantomTuningStore.GetHidden();
            Refresh();
            ApplyTuneLayout();
            s_canvasGo.SetActive(true);
            UiModalStack.Open(ModalId, Close);
        }

        // 齿轮r5：运行时动态读 InventoryGui canvas 真实 sortingOrder（禁猜值），面板抬到 max(fallback, invGui+margin)。
        // 修「r3a 设 560 未压过角色页 → 面板被角色页盖 73% + 点击不达」。LogInfo 留证真实值供端内核对。
        private static void RaiseSortingAboveInventory()
        {
            if (s_canvasGo == null) return;
            var gui = InventoryGui.instance;
            if (gui == null) return;
            Canvas guiCanvas;
            try { guiCanvas = gui.GetComponentInParent<Canvas>(); }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("[PhantomChoice] invGui canvas resolve failed: " + e.Message); return; }
            if (guiCanvas == null) return;
            var canvas = s_canvasGo.GetComponent<Canvas>();
            if (canvas == null) return;
            int target = PhantomChoiceSorting.Raise(guiCanvas.sortingOrder, PhantomChoiceSorting.Margin, PhantomChoiceSorting.Fallback);
            if (canvas.sortingOrder != target)
            {
                canvas.sortingOrder = target;
                DouluoPlugin.Log.LogInfo("[PhantomChoice] sortingOrder=" + target
                    + " (invGui=" + guiCanvas.sortingOrder.ToString(System.Globalization.CultureInfo.InvariantCulture) + ")");
            }
        }

        private static void Close()
        {
            if (s_canvasGo != null) s_canvasGo.SetActive(false);
            UiModalStack.Close(ModalId);
        }

        /// <summary>隐藏面板并出栈（幂等）——背包隐藏（InventoryGui.Hide）与离开世界/断线两路共用。
        /// 齿轮r4：改走 Close（隐藏 + UiModalStack.Close 出栈），防背包隐藏后面板残留栈条目泄漏；
        /// 面板未打开时（栈无 PhantomChoice）调用同样安全（Close 幂等）。</summary>
        public static void HideIfOpen()
        {
            Close();
        }

        // ---------- 齿轮r6：调参区（dy/scale 滑条 + 读数 + 恢复默认 + 隐藏/展开） ----------

        private static void BuildTuneArea()
        {
            s_tuneArea = DdUiKit.NewRect(s_panelRoot, "TuneArea", new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f));
            s_tuneArea.anchoredPosition = new Vector2(0f, -242f);
            s_tuneArea.sizeDelta = new Vector2(500f, 100f);

            DdUiKit.NativeDivider(s_tuneArea, "DivTune", new Vector2(12f, 0f), 476f);

            var dyLabel = DdUiKit.NativeText(s_tuneArea, "DyLabel", new Vector2(12f, 8f), new Vector2(64f, 22f),
                11, DdUiKit.UiReskin.Ink, TextAnchor.MiddleLeft, false);
            if (dyLabel != null) dyLabel.text = "垂直偏移";
            s_dySlider = BuildSlider(s_tuneArea, "DySlider", new Vector2(80f, 10f), new Vector2(250f, 22f), -10f, 10f);
            s_dyValue = DdUiKit.NativeText(s_tuneArea, "DyValue", new Vector2(340f, 8f), new Vector2(140f, 22f),
                11, DdUiKit.UiReskin.Ink, TextAnchor.MiddleLeft, false);

            var scaleLabel = DdUiKit.NativeText(s_tuneArea, "ScaleLabel", new Vector2(12f, 38f), new Vector2(64f, 22f),
                11, DdUiKit.UiReskin.Ink, TextAnchor.MiddleLeft, false);
            if (scaleLabel != null) scaleLabel.text = "尺寸";
            s_scaleSlider = BuildSlider(s_tuneArea, "ScaleSlider", new Vector2(80f, 40f), new Vector2(250f, 22f), 0.2f, 5f);
            s_scaleValue = DdUiKit.NativeText(s_tuneArea, "ScaleValue", new Vector2(340f, 38f), new Vector2(140f, 22f),
                11, DdUiKit.UiReskin.Ink, TextAnchor.MiddleLeft, false);

            s_tuneResetBtn = DdUiKit.NativeTab(s_tuneArea, "TuneResetBtn", "重置调参",
                new Vector2(12f, 68f), new Vector2(110f, 28f), 11, out TMP_Text _);
            if (s_tuneResetBtn != null)
            {
                s_tuneResetBtn.navigation = new Navigation { mode = Navigation.Mode.None };
                s_tuneResetBtn.onClick.AddListener(OnTuneReset);
            }
            s_hideTuneBtn = DdUiKit.NativeTab(s_tuneArea, "HideTuneBtn", "隐藏调参",
                new Vector2(130f, 68f), new Vector2(110f, 28f), 11, out TMP_Text _);
            if (s_hideTuneBtn != null)
            {
                s_hideTuneBtn.navigation = new Navigation { mode = Navigation.Mode.None };
                s_hideTuneBtn.onClick.AddListener(OnHideTune);
            }

            if (s_dySlider != null) s_dySlider.onValueChanged.AddListener(OnDyChanged);
            if (s_scaleSlider != null) s_scaleSlider.onValueChanged.AddListener(OnScaleChanged);
        }

        // 手工构建 UGUI Slider（DdUiKit 无 Slider helper，禁猜符号）：track + fill + handle + Slider 组件。
        // raycastTarget 铁律：仅 handle true，track/fill false。
        private static Slider BuildSlider(RectTransform parent, string name, Vector2 pos, Vector2 size, float min, float max)
        {
            var root = DdUiKit.NewRect(parent, name, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f));
            root.anchoredPosition = new Vector2(pos.x, -pos.y);
            root.sizeDelta = size;

            var track = DdUiKit.NewRect(root, "Track", new Vector2(0f, 0.2f), new Vector2(1f, 0.8f), new Vector2(0.5f, 0.5f));
            track.offsetMin = Vector2.zero;
            track.offsetMax = Vector2.zero;
            var trackImg = track.gameObject.AddComponent<Image>();
            trackImg.color = DdUiKit.K(DdUiKit.UiReskin.SearchBg);   // B32：滑块轨道 searchBg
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

        // 两态布局：展开（500×500，滚动列表缩短 + 调参区显示）/ 收起（500×420，调参区隐藏 + 展开按钮显示）。
        private static void ApplyTuneLayout()
        {
            if (s_panelRoot == null) return;
            bool show = s_tuneVisible;
            s_panelRoot.sizeDelta = new Vector2(500f, show ? 500f : 420f);

            float listH = show ? 150f : 232f;
            SetRectHeight(s_sndScroll != null ? s_sndScroll.GetComponent<RectTransform>() : null, listH);
            SetRectHeight(s_poseScroll != null ? s_poseScroll.GetComponent<RectTransform>() : null, listH);

            float btnY = show ? 350f : 314f;
            float hintY = show ? 386f : 350f;
            SetRectY(s_resetBtn != null ? s_resetBtn.GetComponent<RectTransform>() : null, btnY);
            SetRectY(s_saveBtn != null ? s_saveBtn.GetComponent<RectTransform>() : null, btnY);
            SetRectY(s_hintText != null ? s_hintText.rectTransform : null, hintY);

            if (s_tuneArea != null) s_tuneArea.gameObject.SetActive(show);
            if (s_showTuneBtn != null) s_showTuneBtn.gameObject.SetActive(!show);
        }

        private static void SetRectY(RectTransform rt, float y)
        {
            if (rt == null) return;
            var ap = rt.anchoredPosition;
            rt.anchoredPosition = new Vector2(ap.x, -y);
        }

        private static void SetRectHeight(RectTransform rt, float h)
        {
            if (rt == null) return;
            var sd = rt.sizeDelta;
            rt.sizeDelta = new Vector2(sd.x, h);
        }

        private static void OnHideTune() { SetTuneVisible(false); }
        private static void OnShowTune() { SetTuneVisible(true); }

        private static void SetTuneVisible(bool visible)
        {
            s_tuneVisible = visible;
            PhantomTuningStore.SetHidden(!visible);
            ApplyTuneLayout();
        }

        // 滑条拖动：量化 → 写 store + ApplyTuneToLive（实时作用活跃虚影）；零 ZDO 同步。
        private static void OnDyChanged(float v)
        {
            if (s_suppressSliderEvent) return;
            if (string.IsNullOrEmpty(s_tuneSoulId)) { UpdateTuneValueLabels(PhantomRules.QuantizeTuneDy(v), null); return; }
            float dy = PhantomRules.QuantizeTuneDy(v);
            float scale = PhantomTuningStore.Get(s_tuneSoulId).Scale;
            PhantomTuningStore.Set(s_tuneSoulId, dy, null);
            SpiritPhantom.ApplyTuneToLive(s_tuneSoulId, dy, scale);
            UpdateTuneValueLabels(dy, null);
        }

        private static void OnScaleChanged(float v)
        {
            if (s_suppressSliderEvent) return;
            if (string.IsNullOrEmpty(s_tuneSoulId)) { UpdateTuneValueLabels(null, PhantomRules.QuantizeTuneScale(v)); return; }
            float scale = PhantomRules.QuantizeTuneScale(v);
            float dy = PhantomTuningStore.Get(s_tuneSoulId).Dy;
            PhantomTuningStore.Set(s_tuneSoulId, null, scale);
            SpiritPhantom.ApplyTuneToLive(s_tuneSoulId, dy, scale);
            UpdateTuneValueLabels(null, scale);
        }

        private static void OnTuneReset()
        {
            if (string.IsNullOrEmpty(s_tuneSoulId)) return;
            PhantomTuningStore.Reset(s_tuneSoulId);
            SpiritPhantom.ApplyTuneToLive(s_tuneSoulId, 0f, 1f);
            SetSliderValue(s_dySlider, 0f);
            SetSliderValue(s_scaleSlider, 1f);
            UpdateTuneValueLabels(0f, 1f);
        }

        // 调参区初始化（Refresh 时读当前武魂 tune 值）。
        private static void RefreshTune(string soulId)
        {
            s_tuneSoulId = soulId;
            if (string.IsNullOrEmpty(soulId)) return;
            PhantomTune tune = PhantomTuningStore.Get(soulId);
            SetSliderValue(s_dySlider, tune.Dy);
            SetSliderValue(s_scaleSlider, tune.Scale);
            UpdateTuneValueLabels(tune.Dy, tune.Scale);
        }

        private static void SetSliderValue(Slider slider, float v)
        {
            if (slider == null) return;
            s_suppressSliderEvent = true;
            slider.value = v;
            s_suppressSliderEvent = false;
        }

        private static void UpdateTuneValueLabels(float? dy, float? scale)
        {
            if (s_dyValue != null && dy.HasValue)
                s_dyValue.text = "dy=" + dy.Value.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "m";
            if (s_scaleValue != null && scale.HasValue)
                s_scaleValue.text = "scale=" + scale.Value.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + "×";
        }

        // 读取当前武魂 + 真实名表 + 当前选择，重建两列表。
        private static void Refresh()
        {
            s_soulId = "";
            s_sndNames = Array.Empty<string>();
            s_poseNames = Array.Empty<string>();
            s_sndSel = 0;
            s_poseSel = 0;

            var p = Player.m_localPlayer;
            if (p == null) return;
            SoulState soul;
            try { soul = SoulState.Ensure(p); }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("[PhantomChoice] SoulState.Ensure failed: " + e.Message); return; }
            if (soul == null || !soul.IsAwakened || string.IsNullOrEmpty(soul.SoulId))
            {
                SetHint("尚未觉醒武魂，无可配置的演出。");
                RebuildList(s_sndScroll, s_sndOptions, Array.Empty<string>(), 0, null);
                RebuildList(s_poseScroll, s_poseOptions, Array.Empty<string>(), 0, null);
                RefreshTune("");
                return;
            }
            if (!BeastFormRules.IsBeastLike(soul.SoulCategory))
            {
                SetHint("当前器武魂无虚影演出，无需配置。");
                RebuildList(s_sndScroll, s_sndOptions, Array.Empty<string>(), 0, null);
                RebuildList(s_poseScroll, s_poseOptions, Array.Empty<string>(), 0, null);
                RefreshTune("");
                return;
            }

            s_soulId = soul.SoulId;
            RefreshTune(s_soulId);
            s_sndNames = ToArray(SpiritPhantom.ChoiceClipNames(s_soulId));
            s_poseNames = ToArray(SpiritPhantom.ChoiceTriggerNames(s_soulId));

            PhantomChoice cur = PhantomChoiceStore.Get(s_soulId);
            s_sndSel = cur.IsAutoSnd ? 0 : PhantomChoiceCodec.IndexInList(s_sndNames, cur.SndName) + 1;
            s_poseSel = cur.IsAutoPose ? 0 : PhantomChoiceCodec.IndexInList(s_poseNames, cur.PoseName) + 1;
            // 索引越界（名表变化）回落自动
            if (s_sndSel < 0 || s_sndSel > s_sndNames.Length) s_sndSel = 0;
            if (s_poseSel < 0 || s_poseSel > s_poseNames.Length) s_poseSel = 0;

            SetHint(s_sndNames.Length > 0
                ? "声音 " + s_sndNames.Length + " 项 · 动作 " + s_poseNames.Length + " 项"
                : "该武魂未采集到可选 clip/trigger（自动仅播放默认吼叫）。");

            RebuildList(s_sndScroll, s_sndOptions, s_sndNames, s_sndSel, delegate (int i) { s_sndSel = i; });
            RebuildList(s_poseScroll, s_poseOptions, s_poseNames, s_poseSel, delegate (int i) { s_poseSel = i; });
        }

        private static void OnSave()
        {
            if (string.IsNullOrEmpty(s_soulId)) { Close(); return; }
            string sndName = s_sndSel == 0 ? "" : s_sndNames[s_sndSel - 1];
            string poseName = s_poseSel == 0 ? "" : s_poseNames[s_poseSel - 1];
            PhantomChoiceStore.Set(s_soulId, sndName, poseName);
            ForceSync();
            Close();
        }

        private static void OnReset()
        {
            if (string.IsNullOrEmpty(s_soulId)) { Close(); return; }
            PhantomChoiceStore.Reset(s_soulId);
            s_sndSel = 0;
            s_poseSel = 0;
            ForceSync();
            Close();
        }

        private static void ForceSync()
        {
            var p = Player.m_localPlayer;
            if (p == null) return;
            try { CoopSyncManager.ForceVisualSync(p, SoulState.Ensure(p)); }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("[PhantomChoice] force sync failed: " + e.Message); }
        }

        private static void SetHint(string msg)
        {
            if (s_hintText != null) s_hintText.text = msg ?? "";
        }

        private static string[] ToArray(IReadOnlyList<string> list)
        {
            if (list == null || list.Count == 0) return Array.Empty<string>();
            var arr = new string[list.Count];
            for (int i = 0; i < list.Count; i++) arr[i] = list[i] ?? "";
            return arr;
        }

        // 重建一个列表（首项固定「自动（默认）」；selected 项置选中态不可点）。
        private static void RebuildList(ScrollRect scroll, List<OptionBtn> list, string[] names, int selected, Action<int> onClick)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i] != null && list[i].Row != null) UnityEngine.Object.Destroy(list[i].Row.gameObject);
            }
            list.Clear();
            if (scroll == null || scroll.content == null) return;

            int total = names.Length + 1;
            for (int i = 0; i < total; i++)
            {
                string label = i == 0 ? "自动（默认）" : names[i - 1];
                OptionBtn ob = BuildOptionButton(scroll.content, "Opt" + i, label, i == selected);
                int idx = i;
                ob.Button.onClick.AddListener(delegate
                {
                    if (onClick != null) onClick(idx);
                    MarkSelected(list, idx);
                });
                list.Add(ob);
            }
        }

        private static void MarkSelected(List<OptionBtn> list, int selected)
        {
            for (int i = 0; i < list.Count; i++)
            {
                var ob = list[i];
                if (ob == null) continue;
                bool isSel = i == selected;
                if (ob.Button != null) ob.Button.interactable = !isSel;
                if (ob.Bg != null) ob.Bg.color = isSel ? DdUiKit.K(DdUiKit.UiReskin.SelRow) : new Color(1f, 1f, 1f, 0f);
                if (ob.Label != null)
                {
                    ob.Label.color = DdUiKit.K(DdUiKit.UiReskin.White);   // B32：深盒行字 white（tokens §3）
                }
            }
        }

        private static OptionBtn BuildOptionButton(RectTransform content, string name, string label, bool selected)
        {
            var ob = new OptionBtn();
            ob.Row = DdUiKit.NewRect(content, name, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f));
            ob.Row.sizeDelta = new Vector2(0f, OptionH);
            var le = ob.Row.gameObject.AddComponent<LayoutElement>();
            le.minHeight = OptionH;
            le.preferredHeight = OptionH;

            ob.Bg = DdUiKit.NewImage(ob.Row, "Bg", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero,
                selected ? DdUiKit.UiReskin.SelRow : new Color(1f, 1f, 1f, 0f),   // B32：选中行 selRow（tokens §3）
                DdUiKit.RoundSprite(4f), Image.Type.Sliced, true);
            ob.Bg.rectTransform.anchorMin = Vector2.zero;
            ob.Bg.rectTransform.anchorMax = Vector2.one;
            ob.Bg.rectTransform.offsetMin = Vector2.zero;
            ob.Bg.rectTransform.offsetMax = Vector2.zero;

            ob.Button = ob.Row.gameObject.AddComponent<Button>();
            ob.Button.targetGraphic = ob.Bg;
            Color idle = DdUiKit.NativePalette.White;          // r27：配色由 Bg 单点承载，ColorBlock 退化为明暗乘法
            Color active = DdUiKit.NativePalette.White;
            ob.Button.colors = new ColorBlock
            {
                normalColor = idle,
                highlightedColor = new Color(Mathf.Min(1f, idle.r * 1.16f), Mathf.Min(1f, idle.g * 1.16f), Mathf.Min(1f, idle.b * 1.16f), idle.a),
                pressedColor = new Color(idle.r * 0.82f, idle.g * 0.82f, idle.b * 0.82f, idle.a),
                selectedColor = active,
                disabledColor = active,
                colorMultiplier = 1f,
                fadeDuration = 0.1f,
            };
            ob.Button.interactable = !selected;

            ob.Label = DdUiKit.NativeText(ob.Row, "Label", Vector2.zero, new Vector2(0f, OptionH), 11,
                DdUiKit.UiReskin.White, TextAnchor.MiddleLeft, false);
            if (ob.Label != null)
            {
                ob.Label.text = label ?? "";
                ob.Label.enableAutoSizing = false;
                ob.Label.textWrappingMode = TextWrappingModes.NoWrap;
                ob.Label.overflowMode = TextOverflowModes.Ellipsis;
                // 撑满行宽（左右留 6px），文字左对齐
                ob.Label.rectTransform.anchorMin = Vector2.zero;
                ob.Label.rectTransform.anchorMax = Vector2.one;
                ob.Label.rectTransform.pivot = new Vector2(0.5f, 0.5f);
                ob.Label.rectTransform.offsetMin = new Vector2(6f, 0f);
                ob.Label.rectTransform.offsetMax = new Vector2(-6f, 0f);
            }
            return ob;
        }
        // ---------- dd_uiprobe 元素级只读探针（B4；纯读取，绝不触发回调、绝不改状态） ----------
        // 置于类尾：新增成员不移动本文件既有 file:line 锚（规格/文档大量按行号引用）。

        /// <summary>入口按钮引用（BuildGear 建/重建时更新；字段引用契约的载体，供 dd_uiprobe 读当前活实例）。</summary>
        private static Button s_gearBtn;

        /// <summary>dd_uiprobe 元素访问器：charsheet.gear（装备齿轮 / 节点 PhantomChoiceGear，规格 §2.5 B 区）+
        /// 波 2 phantomchoice 面板 8 条目（6 固定 + snd/pose 2 族，规格 §2.4-5）。
        /// 未知 key 返回 null；未建即字段真 null；返回**原始字段引用**（被销毁时保留伪 null，不归一，规格 §2.3/§4.2）。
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
                if (family == "phantomchoice.snd") return OptionButton(s_sndOptions, index);
                if (family == "phantomchoice.pose") return OptionButton(s_poseOptions, index);
                return null;
            }
            switch (key)
            {
                case "charsheet.gear": return s_gearBtn;
                case "phantomchoice.backdrop": return s_backdropBtn;
                case "phantomchoice.showtune": return s_showTuneBtn;
                case "phantomchoice.reset": return s_resetBtn;
                case "phantomchoice.save": return s_saveBtn;
                case "phantomchoice.tunereset": return s_tuneResetBtn;
                case "phantomchoice.hidetune": return s_hideTuneBtn;
                default: return null;
            }
        }

        // 族访问器（0 基；含「自动（默认）」哨兵）：phantomchoice.snd{i} / pose{i} ⇒ 行按钮；未建/越界 ⇒ null。
        private static Button OptionButton(List<OptionBtn> list, int index)
        {
            if (list == null || index < 0 || index >= list.Count) return null;
            var ob = list[index];
            return ob != null ? ob.Button : null;
        }

        /// <summary>dd_uiprobe 运行族报数（波 2 §2.2/§6.4）：返回行容器实际长度；未建 ⇒ 0；未知族 ⇒ 0。禁返回目录 Count。</summary>
        public static int ProbeFamilyCount(string family)
        {
            if (family == "phantomchoice.snd") return s_sndOptions.Count;
            if (family == "phantomchoice.pose") return s_poseOptions.Count;
            return 0;
        }

        // ---------- dd_uiprobe 桥 B7/B8（波 2）：音效/姿态选中态真源（只读，零缓存、零写） ----------

        /// <summary>dd_uiprobe 真源：phantomchoice.snd{i} 当前音效选中（0=自动哨兵 = 名表首项前一位，1..N=名表下标+1）。
        /// 与 RebuildList 的 0 基族（total = names.Length + 1，含自动项）完全对齐；只读、零缓存、零写。</summary>
        public static int ProbeActiveSound { get { return s_sndSel; } }

        /// <summary>dd_uiprobe 真源：phantomchoice.pose{i} 当前姿态选中（同上游标语义）。只读、零缓存、零写。</summary>
        public static int ProbeActivePose { get { return s_poseSel; } }

        // ---------- dd_uiprobe 波 2 元素级载体（追加于类尾，避免历史锚漂移） ----------

        /// <summary>dd_uiprobe 波 2 载体（键=phantomchoice.backdrop）：BuildPanel 创建点赋值恰 1，访问器只 return。</summary>
        private static Button s_backdropBtn;
    }
}
