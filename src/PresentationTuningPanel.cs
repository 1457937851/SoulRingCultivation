using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace DouluoDalu
{
    // ============================================================================================
    // M8-03 ui2 演出精调页签（独立模态，角色页技能子页签入口，管理员门禁默认房主/管理员）。
    // 按已学技能选动作/音效/特效，写入覆盖层 dd_pres_overlay（additive：只动改过的字段，缺省回落基线），
    // 试播/试听真机生效；「导出到真源」走 PresentationExportPanel 回流 data/skill_presentation.csv。
    // 覆盖层持久化走 SoulState.SetPresOverlayEntry（内部 Save() 落盘，重启仍在，不发包、不改指纹）。
    // ============================================================================================
    public static class PresentationTuningPanel
    {
        public const string ModalId = UiModalIds.PresentationTuning;

        private const float PanelW = 920f;
        private const float PanelH = 640f;
        private const float LeftX = 16f;
        private const float LeftW = 280f;
        private const float RightX = 316f;
        private const float RightW = 588f;

        private static GameObject s_canvasGo;
        private static RectTransform s_overlay;
        private static RectTransform s_panelRoot;

        private static ScrollRect s_skillScroll;
        private static readonly List<SkillRow> s_skillRows = new List<SkillRow>();

        private static TMP_Text s_editorName;
        private static Button s_animBtn;
        private static TMP_Text s_animBtnLabel;
        private static Button s_soundBtn;
        private static TMP_Text s_soundBtnLabel;
        private static Button s_vfxBtn;
        private static TMP_Text s_vfxBtnLabel;
        private static Slider s_volumeSlider;
        private static Slider s_pitchSlider;
        private static Slider s_vfxScaleSlider;
        private static TMP_InputField s_colorField;
        private static TMP_Text s_budgetText;
        private static TMP_Text s_status;
        private static bool s_suppressSlider;

        private static List<LearnedSkill> s_skills = new List<LearnedSkill>();
        private static int s_selectedIndex = -1;
        private static PresentationOverlayEntry s_entry;
        private static bool s_built;

        private sealed class SkillRow
        {
            public RectTransform Root;
            public Button Button;
            public Image Bg;
            public TMP_Text Name;
            public TMP_Text Meta;
        }

        // ============================================================================================
        // 入口按钮（技能子页签右上角，与魂技工坊入口并列，幂等）
        // ============================================================================================

        public static void BuildEntry(RectTransform skillsView)
        {
            if (skillsView == null) return;
            var existing = skillsView.Find("PresTuningEntry");
            if (existing != null) UnityEngine.Object.Destroy(existing.gameObject);

            // 入口 x 由 EntryButtonStrip 从右到左紧挨排布（Relayout 动态写 anchoredPosition.x；原固定锚点 w-172 与 float w 计算已移除）。
            // B35：角色界面入口钮与「属性/技能/魂骨」页签同一 Legacy 皮肤（字色交给 DdTabButton 按态走）。
            var btn = DdUiKit.NativeTab(skillsView, "PresTuningEntry", "演出精调",
                new Vector2(0f, 6f), new Vector2(76f, 24f), 11, out TMP_Text _,
                DdUiKit.UiSkinPalette.Legacy);
            if (btn == null) return;
            btn.navigation = new Navigation { mode = Navigation.Mode.None };
            btn.onClick.AddListener(Open);
            s_entryBtn = btn;
            EntryButtonStrip.Register((RectTransform)btn.transform, 76f, EntryVisible);
            RefreshEntryVisibility();
        }

        // ============================================================================================
        // 开 / 关（管理员门禁默认房主/管理员）
        // ============================================================================================

        private static void Open()
        {
            bool adminOnly = DouluoPlugin.CfgPresTuningAdminOnly != null && DouluoPlugin.CfgPresTuningAdminOnly.Value;
            if (!PresentationAccessRules.CanTune(adminOnly, IsHostOrAdmin()))
            {
                DouluoPlugin.ShowMsg("演出精调仅限房主/管理员使用");
                return;
            }
            if (s_overlay == null) BuildPanel();
            if (s_overlay == null) return;
            LoadSkills();
            RaiseSortingAboveInventory();
            Refresh();
            s_canvasGo.SetActive(true);
            UiModalStack.Open(ModalId, Close);
        }

        private static bool IsHostOrAdmin()
        {
            try
            {
                if (ZNet.instance != null && ZNet.instance.IsServer()) return true;
            }
            catch (Exception e) { if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[PresTuning] ZNet check failed: " + e.Message); }
            try
            {
                var sm = Jotunn.Managers.SynchronizationManager.Instance;
                if (sm != null && sm.PlayerIsAdmin) return true;
            }
            catch (Exception e) { if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[PresTuning] admin check failed: " + e.Message); }
            // fail-closed：默认仅房主/管理员可开（与注释:88 一致），异常判定一律拒绝放行
            return false;
        }

        private static void RaiseSortingAboveInventory()
        {
            if (s_canvasGo == null) return;
            var gui = InventoryGui.instance;
            if (gui == null) return;
            Canvas guiCanvas;
            try { guiCanvas = gui.GetComponentInParent<Canvas>(); }
            catch (Exception e) { if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[PresTuning] invGui canvas resolve failed: " + e.Message); return; }
            if (guiCanvas == null) return;
            var canvas = s_canvasGo.GetComponent<Canvas>();
            if (canvas == null) return;
            int target = PhantomChoiceSorting.Raise(guiCanvas.sortingOrder, PhantomChoiceSorting.Margin, PhantomChoiceSorting.Fallback);
            if (canvas.sortingOrder != target) canvas.sortingOrder = target;
        }

        private static void Close()
        {
            if (s_canvasGo != null) s_canvasGo.SetActive(false);
            UiModalStack.Close(ModalId);
        }

        public static void HideIfOpen()
        {
            Close();
        }

        // 入口显隐真源（RefreshEntryVisibility 与 EntryButtonStrip 可见性判断共用，避免两处口径漂移）。
        public static bool EntryVisible()
        {
            bool adminOnly = DouluoPlugin.CfgPresTuningAdminOnly != null && DouluoPlugin.CfgPresTuningAdminOnly.Value;
            return PresentationAccessRules.CanTune(adminOnly, IsHostOrAdmin());
        }

        // 入口显隐随门禁刷新（页签切换时由 CraftingTabHost.UpdateCharTabVisuals 调）；门禁转关时已开面板强关（fail-closed）。
        public static void RefreshEntryVisibility()
        {
            bool visible = EntryVisible();
            if (s_entryBtn != null) s_entryBtn.gameObject.SetActive(visible);
            if (!visible && UiModalStack.IsOpen(ModalId)) HideIfOpen();
        }

        // ============================================================================================
        // 面板构建（独立全屏 Canvas，幂等）
        // ============================================================================================

        private static void BuildPanel()
        {
            EnsureHost();
            if (s_built || s_canvasGo == null) return;

            s_overlay = DdUiKit.NewRect(s_canvasGo.transform, "PresTuningOverlay", Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f));
            s_overlay.offsetMin = Vector2.zero;
            s_overlay.offsetMax = Vector2.zero;

            var backdrop = DdUiKit.NewBackdrop(s_overlay, "Backdrop", new Color(0f, 0f, 0f, 0.6f), true);
            var backdropBtn = backdrop.gameObject.AddComponent<Button>();
            backdropBtn.targetGraphic = backdrop;
            backdropBtn.onClick.AddListener(Close);
            s_backdropBtn = backdropBtn;

            s_panelRoot = DdUiKit.NewWoodCenteredPanel(s_overlay, "Panel", new Vector2(PanelW, PanelH), 5f, 4f);   // r23：木纹 + litpanel

            // B32：统一标题条（tokens §2：card 底 + cardBd 2px 金边 + 金标题 20 粗左对齐，中线 27）
            Text titleText;
            DdUiKit.NewTitleBar(s_panelRoot, PanelW, "演出精调", out titleText);

            // B32：「正在编辑：<技能>」做成标题条里的 chip（原在右列 56 行的 EditorName），条内 x=134 / 宽 320
            s_editorName = DdUiKit.NewTitleChip(s_panelRoot, 134f, 320f, "未选择技能");
            if (s_editorName != null)
            {
                s_editorName.enableAutoSizing = false;
                s_editorName.textWrappingMode = TextWrappingModes.NoWrap;
                s_editorName.overflowMode = TextOverflowModes.Ellipsis;
            }

            // 右端链（tokens §2 对齐规则）：关闭 64×28 右缘 = PanelW-22；导出到真源 96×28 在其左 8px；均 y=13 高 28（中线 27）
            var exportBtn = DdUiKit.NativeTab(s_panelRoot, "ExportBtn", "导出到真源",
                new Vector2(PanelW - 190f, 13f), new Vector2(96f, 28f), 12, out TMP_Text _);
            if (exportBtn != null)
            {
                exportBtn.navigation = new Navigation { mode = Navigation.Mode.None };
                exportBtn.onClick.AddListener(delegate { PresentationExportPanel.Open(); });
                s_exportBtn = exportBtn;
            }

            var closeBtn = DdUiKit.NativeTab(s_panelRoot, "CloseBtn", "关闭",
                new Vector2(PanelW - 86f, 13f), new Vector2(64f, 28f), 12, out TMP_Text _);
            if (closeBtn != null)
            {
                closeBtn.navigation = new Navigation { mode = Navigation.Mode.None };
                closeBtn.onClick.AddListener(Close);
                s_closeBtn = closeBtn;
            }

            DdUiKit.NativeDivider(s_panelRoot, "DivTitle", new Vector2(LeftX, 52f), PanelW - LeftX * 2f);

            // 左栏：技能列表（B32：木面字改深墨 ink）
            var listLabel = DdUiKit.NativeText(s_panelRoot, "ListLabel", new Vector2(LeftX, 56f), new Vector2(LeftW, 20f),
                12, DdUiKit.UiReskin.Ink, TextAnchor.MiddleLeft, false);
            if (listLabel != null) listLabel.text = "已学魂技";

            RectTransform content;
            // r38：列表底 = ScrollWoodFill（深列表底盒），文字走白色系（B32 保留）
            s_skillScroll = DdUiKit.NativeScrollBox(s_panelRoot, "SkillScroll",
                new Vector2(LeftX, 80f), new Vector2(LeftW, PanelH - 96f), 4f, 4f, 4f, out content,
                DdUiKit.NativePalette.ScrollWoodFill, plainEdge: true);
            s_skillScroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
            s_skillScroll.scrollSensitivity = 40f;

            // 右栏：编辑器（B32 木面标签/预算行改 ink）
            s_budgetText = DdUiKit.NativeText(s_panelRoot, "BudgetText", new Vector2(RightX, 82f), new Vector2(RightW, 18f),
                11, DdUiKit.UiReskin.Ink, TextAnchor.MiddleLeft, false);
            if (s_budgetText != null) s_budgetText.richText = true;

            // 动作行
            var animLabel = DdUiKit.NativeText(s_panelRoot, "AnimLabel", new Vector2(RightX, 108f), new Vector2(80f, 24f),
                12, DdUiKit.UiReskin.Ink, TextAnchor.MiddleLeft, false);
            if (animLabel != null) animLabel.text = "动作";
            s_animBtn = DdUiKit.NativeTab(s_panelRoot, "AnimBtn", "点选动作",
                new Vector2(RightX + 88f, 106f), new Vector2(330f, 28f), 12, out s_animBtnLabel);
            if (s_animBtn != null)
            {
                s_animBtn.navigation = new Navigation { mode = Navigation.Mode.None };
                s_animBtn.onClick.AddListener(OnPickAnim);
            }
            var animPreview = DdUiKit.NativeTab(s_panelRoot, "AnimPreview", "试播",
                new Vector2(RightX + 426f, 106f), new Vector2(64f, 28f), 12, out TMP_Text _);
            if (animPreview != null)
            {
                animPreview.navigation = new Navigation { mode = Navigation.Mode.None };
                animPreview.onClick.AddListener(OnPreviewAnim);
                s_animPreviewBtn = animPreview;
            }

            // 音效行
            var soundLabel = DdUiKit.NativeText(s_panelRoot, "SoundLabel", new Vector2(RightX, 140f), new Vector2(80f, 24f),
                12, DdUiKit.UiReskin.Ink, TextAnchor.MiddleLeft, false);
            if (soundLabel != null) soundLabel.text = "音效";
            s_soundBtn = DdUiKit.NativeTab(s_panelRoot, "SoundBtn", "点选音效",
                new Vector2(RightX + 88f, 138f), new Vector2(330f, 28f), 12, out s_soundBtnLabel);
            if (s_soundBtn != null)
            {
                s_soundBtn.navigation = new Navigation { mode = Navigation.Mode.None };
                s_soundBtn.onClick.AddListener(OnPickSound);
            }
            var soundPreview = DdUiKit.NativeTab(s_panelRoot, "SoundPreview", "试听",
                new Vector2(RightX + 426f, 138f), new Vector2(64f, 28f), 12, out TMP_Text _);
            if (soundPreview != null)
            {
                soundPreview.navigation = new Navigation { mode = Navigation.Mode.None };
                soundPreview.onClick.AddListener(OnPreviewSound);
                s_soundPreviewBtn = soundPreview;
            }

            // 音量 / 音调
            var volLabel = DdUiKit.NativeText(s_panelRoot, "VolLabel", new Vector2(RightX, 174f), new Vector2(80f, 22f),
                12, DdUiKit.UiReskin.Ink, TextAnchor.MiddleLeft, false);
            if (volLabel != null) volLabel.text = "音量";
            s_volumeSlider = BuildSlider(s_panelRoot, "VolSlider", new Vector2(RightX + 88f, 174f), new Vector2(330f, 22f), 0f, 1f);
            if (s_volumeSlider != null)
                s_volumeSlider.onValueChanged.AddListener(delegate { OnVolumeChanged(); });

            var pitchLabel = DdUiKit.NativeText(s_panelRoot, "PitchLabel", new Vector2(RightX, 204f), new Vector2(80f, 22f),
                12, DdUiKit.UiReskin.Ink, TextAnchor.MiddleLeft, false);
            if (pitchLabel != null) pitchLabel.text = "音调";
            s_pitchSlider = BuildSlider(s_panelRoot, "PitchSlider", new Vector2(RightX + 88f, 204f), new Vector2(330f, 22f), 0.1f, 3f);
            if (s_pitchSlider != null)
                s_pitchSlider.onValueChanged.AddListener(delegate { OnPitchChanged(); });

            // 特效行
            var vfxLabel = DdUiKit.NativeText(s_panelRoot, "VfxLabel", new Vector2(RightX, 236f), new Vector2(80f, 24f),
                12, DdUiKit.UiReskin.Ink, TextAnchor.MiddleLeft, false);
            if (vfxLabel != null) vfxLabel.text = "特效";
            s_vfxBtn = DdUiKit.NativeTab(s_panelRoot, "VfxBtn", "点选特效",
                new Vector2(RightX + 88f, 234f), new Vector2(330f, 28f), 12, out s_vfxBtnLabel);
            if (s_vfxBtn != null)
            {
                s_vfxBtn.navigation = new Navigation { mode = Navigation.Mode.None };
                s_vfxBtn.onClick.AddListener(OnPickVfx);
            }
            var vfxPreview = DdUiKit.NativeTab(s_panelRoot, "VfxPreview", "试放",
                new Vector2(RightX + 426f, 234f), new Vector2(64f, 28f), 12, out TMP_Text _);
            if (vfxPreview != null)
            {
                vfxPreview.navigation = new Navigation { mode = Navigation.Mode.None };
                vfxPreview.onClick.AddListener(OnPreviewVfx);
                s_vfxPreviewBtn = vfxPreview;
            }

            // 特效颜色 / 缩放
            var colorLabel = DdUiKit.NativeText(s_panelRoot, "ColorLabel", new Vector2(RightX, 268f), new Vector2(80f, 22f),
                12, DdUiKit.UiReskin.Ink, TextAnchor.MiddleLeft, false);
            if (colorLabel != null) colorLabel.text = "特效颜色";
            s_colorField = BuildSearchField(s_panelRoot, "ColorField", new Vector2(RightX + 88f, 266f), new Vector2(330f, 26f));
            if (s_colorField != null)
            {
                s_colorField.characterLimit = 9;
                s_colorField.onEndEdit.AddListener(delegate { OnColorChanged(); });
                var ph = s_colorField.placeholder as TMP_Text;
                if (ph != null) ph.text = "#RRGGBB";
            }

            var scaleLabel = DdUiKit.NativeText(s_panelRoot, "ScaleLabel", new Vector2(RightX, 300f), new Vector2(80f, 22f),
                12, DdUiKit.UiReskin.Ink, TextAnchor.MiddleLeft, false);
            if (scaleLabel != null) scaleLabel.text = "特效缩放";
            s_vfxScaleSlider = BuildSlider(s_panelRoot, "VfxScaleSlider", new Vector2(RightX + 88f, 300f), new Vector2(330f, 22f), 0.5f, 2.5f);
            if (s_vfxScaleSlider != null)
                s_vfxScaleSlider.onValueChanged.AddListener(delegate { OnVfxScaleChanged(); });

            // 底部：保存 / 删除 + 状态
            var saveBtn = DdUiKit.NativeTab(s_panelRoot, "SaveBtn", "保存覆盖",
                new Vector2(RightX + 88f, 340f), new Vector2(120f, 30f), 12, out TMP_Text _);
            if (saveBtn != null)
            {
                saveBtn.navigation = new Navigation { mode = Navigation.Mode.None };
                saveBtn.onClick.AddListener(OnSave);
                s_saveBtn = saveBtn;
                // B32：主按钮档（btnPri 底 + gold 2px 边 + white 粗字）——NativeTab 走它的设色口
                DdUiKit.SetTabButtonColors(saveBtn, DdUiKit.UiReskin.BtnPri, DdUiKit.UiReskin.Gold);
                DdUiKit.PinTabLabelColor(saveBtn, DdUiKit.UiReskin.White);
            }
            var delBtn = DdUiKit.NativeTab(s_panelRoot, "DelBtn", "删除覆盖（回基线）",
                new Vector2(RightX + 216f, 340f), new Vector2(178f, 30f), 12, out TMP_Text _);
            if (delBtn != null)
            {
                delBtn.navigation = new Navigation { mode = Navigation.Mode.None };
                delBtn.onClick.AddListener(OnDelete);
                s_deleteBtn = delBtn;
                // B32：危险按钮档（btnDanger 底 + (216,130,112) 边 + white 粗字）
                DdUiKit.SetTabButtonColors(delBtn, DdUiKit.UiReskin.BtnDanger, DdUiKit.UiReskin.DangerBd);
                DdUiKit.PinTabLabelColor(delBtn, DdUiKit.UiReskin.White);
            }

            s_status = DdUiKit.NativeText(s_panelRoot, "Status", new Vector2(RightX, 378f), new Vector2(RightW, 30f),
                11, DdUiKit.UiReskin.InkDim, TextAnchor.UpperLeft, false);
            if (s_status != null)
            {
                s_status.enableAutoSizing = false;
                s_status.textWrappingMode = TextWrappingModes.Normal;
                s_status.overflowMode = TextOverflowModes.Ellipsis;
                s_status.text = "覆盖层只影响本机存档，不发包、不改指纹；导出到真源才会改 CSV（朋友需换整包）";
            }

            // UI 诚实度批（2026-12-08）：优先级提示（两侧都会静默失效，两个面板都得说）。
            // 本面板写的是覆盖层（dd_pres_overlay）：动作/音效确实压过技能定义；
            // 但特效反过来是定义侧胜出（SoulSkillFx.ResolvePresetName：plan.VfxPreset(=def) > 表现行）。
            // 纯文本标签，不新增静态字段 ⇒ 不进 uiprobe 访问器登记表。
            var priorityHint = DdUiKit.NativeText(s_panelRoot, "PriorityHint", new Vector2(RightX, 412f), new Vector2(RightW, 20f),
                11, DdUiKit.UiReskin.InkDim, TextAnchor.UpperLeft, false);
            if (priorityHint != null)
            {
                priorityHint.enableAutoSizing = false;
                priorityHint.textWrappingMode = TextWrappingModes.NoWrap;
                priorityHint.overflowMode = TextOverflowModes.Ellipsis;
                priorityHint.text = "动作/音效以本面板为准；特效以技能定义（工坊）为准，此处改特效可能无效";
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
            s_canvasGo = new GameObject("DouluoDalu_PresTuning");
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
                var es = new GameObject("DouluoDalu_PresTuningEventSystem");
                es.AddComponent<UnityEngine.EventSystems.EventSystem>();
                es.AddComponent<UnityEngine.EventSystems.StandaloneInputModule>();
                UnityEngine.Object.DontDestroyOnLoad(es);
            }
        }

        // ============================================================================================
        // 加载与刷新
        // ============================================================================================

        private static void LoadSkills()
        {
            s_skills.Clear();
            var soul = SoulState.Local;
            if (soul == null && Player.m_localPlayer != null) soul = SoulState.Ensure(Player.m_localPlayer);
            if (soul == null) return;
            s_skills = SkillSystem.ParseLearned(soul.LearnedSkills);
        }

        private static void Refresh()
        {
            RebuildSkillList();
            if (s_selectedIndex < 0 && s_skills.Count > 0) s_selectedIndex = 0;
            if (s_selectedIndex >= s_skills.Count) s_selectedIndex = s_skills.Count - 1;
            if (s_selectedIndex >= 0) LoadEntry(s_skills[s_selectedIndex]);
            else s_entry = null;
            RebuildEditor();
        }

        private static void RebuildSkillList()
        {
            for (int i = 0; i < s_skillRows.Count; i++)
            {
                if (s_skillRows[i] != null && s_skillRows[i].Root != null) UnityEngine.Object.Destroy(s_skillRows[i].Root.gameObject);
            }
            s_skillRows.Clear();
            if (s_skillScroll == null || s_skillScroll.content == null) return;

            for (int i = 0; i < s_skills.Count; i++)
            {
                s_skillRows.Add(BuildSkillRow(s_skillScroll.content, "SkillRow" + i, s_skills[i], i));
            }
        }

        private static SkillRow BuildSkillRow(RectTransform content, string name, LearnedSkill skill, int index)
        {
            var row = new SkillRow();
            const float rowH = 52f;
            row.Root = DdUiKit.NewRect(content, name, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f));
            row.Root.sizeDelta = new Vector2(0f, rowH);
            var le = row.Root.gameObject.AddComponent<LayoutElement>();
            le.minHeight = rowH;
            le.preferredHeight = rowH;

            row.Bg = DdUiKit.NewImage(row.Root, "Bg", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero,
                new Color(1f, 1f, 1f, 0f), DdUiKit.RoundSprite(3f), Image.Type.Sliced, true);
            row.Bg.rectTransform.anchorMin = Vector2.zero;
            row.Bg.rectTransform.anchorMax = Vector2.one;
            row.Bg.rectTransform.offsetMin = Vector2.zero;
            row.Bg.rectTransform.offsetMax = Vector2.zero;

            row.Name = DdUiKit.NativeText(row.Root, "Name", new Vector2(8f, 4f), new Vector2(LeftW - 16f, 20f),
                12, DdUiKit.NativePalette.BodyText, TextAnchor.MiddleLeft, false);   // 标准列表配方：白字
            if (row.Name != null)
            {
                row.Name.text = skill.DisplayName;
                row.Name.enableAutoSizing = false;
                row.Name.textWrappingMode = TextWrappingModes.NoWrap;
                row.Name.overflowMode = TextOverflowModes.Ellipsis;
            }

            row.Meta = DdUiKit.NativeText(row.Root, "Meta", new Vector2(8f, 28f), new Vector2(LeftW - 16f, 18f),
                10, DdUiKit.NativePalette.DimText, TextAnchor.MiddleLeft, false);    // 标准列表配方：灰字
            if (row.Meta != null)
            {
                row.Meta.text = "第" + skill.Order + "魂技 · " + (skill.Type == "passive" ? "被动" : "主动");
                row.Meta.enableAutoSizing = false;
                row.Meta.textWrappingMode = TextWrappingModes.NoWrap;
                row.Meta.overflowMode = TextOverflowModes.Ellipsis;
            }

            row.Button = row.Root.gameObject.AddComponent<Button>();
            row.Button.targetGraphic = row.Bg;
            row.Button.navigation = new Navigation { mode = Navigation.Mode.None };
            int idx = index;
            row.Button.onClick.AddListener(delegate { OnSelectSkill(idx); });
            return row;
        }

        private static void OnSelectSkill(int index)
        {
            if (index < 0 || index >= s_skills.Count) return;
            s_selectedIndex = index;
            LoadEntry(s_skills[index]);
            RebuildEditor();
        }

        private static void LoadEntry(LearnedSkill skill)
        {
            var soul = SoulState.Local;
            string sid = PresentationSkillId(skill);
            s_entry = null;
            if (soul != null && sid.Length > 0)
            {
                var e = soul.GetPresOverlayEntry(sid);
                s_entry = e != null ? e.Clone() : new PresentationOverlayEntry { SkillId = sid };
            }
        }

        private static string PresentationSkillId(LearnedSkill skill)
        {
            if (skill == null) return "";
            string id = SkillIdFormat.Normalize(skill.SkillId);
            if (SkillIdFormat.IsCanonical(id)) return id;
            string built = SkillIdFormat.Build(skill.WuhunId, skill.Type, skill.Slot);
            return built.Length > 0 ? built : id;
        }

        // ============================================================================================
        // 编辑器渲染与事件
        // ============================================================================================

        private static void RebuildEditor()
        {
            var skill = s_selectedIndex >= 0 && s_selectedIndex < s_skills.Count ? s_skills[s_selectedIndex] : null;
            if (s_editorName != null) s_editorName.text = skill != null ? "正在精调：" + skill.DisplayName : "未选择技能";
            // B32：左列选中行底 = selRow（tokens §3 选中行），其余行透出列表底盒
            for (int ri = 0; ri < s_skillRows.Count; ri++)
            {
                if (s_skillRows[ri] == null || s_skillRows[ri].Bg == null) continue;
                s_skillRows[ri].Bg.color = ri == s_selectedIndex ? DdUiKit.K(DdUiKit.UiReskin.SelRow) : new Color(1f, 1f, 1f, 0f);
            }

            string anim = s_entry != null && s_entry.HasAnim ? PresentationPicker.AnimSpecOrNone(s_entry.AnimSpec) : "";
            string snd = s_entry != null && s_entry.HasSound ? PresentationPicker.SoundKeyOrNone(s_entry.SoundKey) : "";
            string vfx = s_entry != null && s_entry.HasVfx ? s_entry.VfxPreset : "";

            if (s_animBtnLabel != null)
            {
                string suffix = anim.Length > 0 && anim != "none" && PresentationResourceCatalog.HasDisplacement(anim) ? "（带位移）" : "";
                s_animBtnLabel.text = anim.Length == 0 ? "点选动作（基线）" : (anim == "none" ? "无（不播）" : anim + suffix);
            }
            if (s_soundBtnLabel != null) s_soundBtnLabel.text = snd.Length == 0 ? "点选音效（基线）" : (snd == "none" ? "无（静音）" : snd);
            if (s_vfxBtnLabel != null) s_vfxBtnLabel.text = vfx.Length == 0 ? "点选特效（基线）" : vfx;

            float vol = s_entry != null && s_entry.HasSound ? s_entry.Volume : 1f;
            float pitch = s_entry != null && s_entry.HasSound ? s_entry.Pitch : 1f;
            float scale = s_entry != null && s_entry.HasVfx ? s_entry.VfxScale : 1f;
            string color = s_entry != null && s_entry.HasVfx && !string.IsNullOrEmpty(s_entry.VfxColor) ? s_entry.VfxColor : "#FFFFFF";

            SetSliderValue(s_volumeSlider, Mathf.Clamp01(vol));
            SetSliderValue(s_pitchSlider, Mathf.Clamp(pitch, 0.1f, 3f));
            SetSliderValue(s_vfxScaleSlider, scale > 0f ? Mathf.Clamp(scale, 0.5f, 2.5f) : 1f);
            if (s_colorField != null) s_colorField.text = color;

            RebuildBudget();
        }

        private static void RebuildBudget()
        {
            if (s_budgetText == null) return;
            s_budgetText.richText = true;
            if (s_entry == null)
            {
                s_budgetText.text = "";
                return;
            }
            var c = PresentationPicker.CountPresentation(
                s_entry.HasAnim ? s_entry.AnimSpec : "none",
                s_entry.HasSound ? s_entry.SoundKey : "none",
                s_entry.HasVfx ? s_entry.VfxPreset : "");
            string warn = c.Over ? "<color=#6E1414>（超预算，可保存）</color>" : "";   // B32：木面红字改深红
            s_budgetText.text = "预算 " + PresentationPicker.DescribeBudget(c) + warn;
        }

        private static void OnPickAnim()
        {
            if (s_entry == null) return;
            string current = s_entry.HasAnim ? s_entry.AnimSpec : "";
            PresentationResourcePicker.Open(PresentationPickerKind.Anim, current, "", 1f, delegate (PresentationPickResult r)
            {
                s_entry.AnimSpec = PresentationPicker.AnimSpecOrNone(r.Value);
                s_entry.HasAnim = true;
                RebuildEditor();
            });
        }

        private static void OnPickSound()
        {
            if (s_entry == null) return;
            string current = s_entry.HasSound ? s_entry.SoundKey : "";
            PresentationResourcePicker.Open(PresentationPickerKind.Sound, current, "", 1f, delegate (PresentationPickResult r)
            {
                s_entry.SoundKey = PresentationPicker.SoundKeyOrNone(r.Value);
                s_entry.HasSound = true;
                RebuildEditor();
            });
        }

        private static void OnPickVfx()
        {
            if (s_entry == null) return;
            string current = s_entry.HasVfx ? s_entry.VfxPreset : "";
            string color = s_entry.HasVfx ? s_entry.VfxColor : "#FFFFFF";
            float scale = s_entry.HasVfx ? s_entry.VfxScale : 1f;
            PresentationResourcePicker.Open(PresentationPickerKind.Vfx, current, color, scale, delegate (PresentationPickResult r)
            {
                s_entry.VfxPreset = r.Value == null ? "" : r.Value.Trim();
                s_entry.VfxColor = r.VfxColor == null ? "" : r.VfxColor.Trim();
                s_entry.VfxScale = r.VfxScale > 0f ? r.VfxScale : 1f;
                s_entry.HasVfx = true;
                RebuildEditor();
            });
        }

        private static void OnVolumeChanged()
        {
            if (s_entry == null || s_suppressSlider) return;
            s_entry.Volume = s_volumeSlider != null ? s_volumeSlider.value : 1f;
            RebuildBudget();
        }

        private static void OnPitchChanged()
        {
            if (s_entry == null || s_suppressSlider) return;
            s_entry.Pitch = s_pitchSlider != null ? s_pitchSlider.value : 1f;
            RebuildBudget();
        }

        private static void OnVfxScaleChanged()
        {
            if (s_entry == null || s_suppressSlider) return;
            s_entry.VfxScale = s_vfxScaleSlider != null ? s_vfxScaleSlider.value : 1f;
            RebuildBudget();
        }

        private static void OnColorChanged()
        {
            if (s_entry == null) return;
            s_entry.VfxColor = s_colorField != null ? (s_colorField.text ?? "").Trim() : "";
            RebuildBudget();
        }

        private static void OnPreviewAnim()
        {
            if (s_entry == null || !s_entry.HasAnim || string.IsNullOrEmpty(s_entry.AnimSpec)) return;
            string tok = PresentationResourceCatalog.FirstUnknownCastTrigger(s_entry.AnimSpec);
            if (tok != null)
            {
                DouluoPlugin.ShowMsg("动作含未知 Trigger：" + tok);
                return;
            }
            var spec = SkillActionParser.Parse(s_entry.AnimSpec);
            if (spec != null && !string.IsNullOrEmpty(spec.Trigger1)) SharedAnimRouter.Play(spec.Trigger1); // 22 单：预览克隆优先
            else DouluoPlugin.ShowMsg("该动作编排不含可试播的 Trigger");
        }

        private static void OnPreviewSound()
        {
            if (s_entry == null || !s_entry.HasSound || string.IsNullOrEmpty(s_entry.SoundKey)) return;
            if (s_entry.SoundKey == "none") { DouluoPlugin.ShowMsg("当前为静音（none）"); return; }
            SoundBrowser.PlaySound(s_entry.SoundKey);
        }

        private static void OnPreviewVfx()
        {
            if (s_entry == null || !s_entry.HasVfx || string.IsNullOrEmpty(s_entry.VfxPreset)) return;
            var p = Player.m_localPlayer;
            if (p == null) return;
            Color color = SoulSkillFx.ParseHexColor(s_entry.VfxColor, Color.white);
            Vector3 origin = p.transform.position + Vector3.up * 1.2f;
            Vector3 forward = p.transform.forward;
            SoulSkillFx.SpawnPresetVfx(p, s_entry.VfxPreset, color, s_entry.VfxScale > 0f ? s_entry.VfxScale : 1f,
                origin, forward, origin + forward * 3f, 4.5f, 80f, 10f, "", false, false);
        }

        private static void OnSave()
        {
            var soul = SoulState.Local;
            if (soul == null || s_entry == null || string.IsNullOrEmpty(s_entry.SkillId))
            {
                if (s_status != null) s_status.text = "无本地角色或未选择技能，无法保存";
                return;
            }
            if (s_entry.HasAnim)
            {
                string tok = PresentationResourceCatalog.FirstUnknownCastTrigger(s_entry.AnimSpec);
                if (tok != null)
                {
                    if (s_status != null) s_status.text = "动作含未知 Trigger：" + tok + "，未保存";
                    return;
                }
            }
            soul.SetPresOverlayEntry(s_entry);
            if (s_status != null) s_status.text = "✓ 已保存覆盖（重启仍在，仅本机存档）";
        }

        private static void OnDelete()
        {
            var soul = SoulState.Local;
            if (soul == null || s_entry == null || string.IsNullOrEmpty(s_entry.SkillId))
            {
                if (s_status != null) s_status.text = "无本地角色或未选择技能，无法删除";
                return;
            }
            soul.SetPresOverlayEntry(new PresentationOverlayEntry { SkillId = s_entry.SkillId });
            s_entry = new PresentationOverlayEntry { SkillId = s_entry.SkillId };
            RebuildEditor();
            if (s_status != null) s_status.text = "✓ 已删除覆盖，回落基线 presentation";
        }

        // ============================================================================================
        // 输入/滑条原语（复用范式）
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
            // B34：NewHollowImage 已按锚 0..1 拉伸铺满父节点，禁再写 localPosition=Vector3.zero
            // （会把 pivot 拉到父左上角原点 ⇒ 边框以左上角为中心摊开成幽灵框，B33 §3-①）。
            DdUiKit.NewHollowImage(root, "Border", Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f),
                Vector2.zero, Vector2.zero, DdUiKit.UiReskin.InputBd, 4f, 1f, false);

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
                ph.text = "#RRGGBB";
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
        // ---------- dd_uiprobe 元素级只读探针（B4；纯读取，绝不触发回调、绝不改状态） ----------
        // 置于类尾：新增成员不移动本文件既有 file:line 锚（规格/文档大量按行号引用）。

        /// <summary>入口按钮引用（BuildEntry 建/重建时更新；字段引用契约的载体，供 dd_uiprobe 读当前活实例）。</summary>
        private static Button s_entryBtn;

        // ---------- dd_uiprobe 波 2 元素级载体（追加于类尾，避免历史锚漂移） ----------
        // 一卡一字段（规格 §5.1）：声明恰 1 / 赋值恰 1 且在创建点 / 访问器只 return（禁第二真源、禁扫树、禁反射）。
        private static Button s_backdropBtn;      // prestuning.backdrop
        private static Button s_exportBtn;        // prestuning.export
        private static Button s_closeBtn;         // prestuning.close
        private static Button s_animPreviewBtn;   // prestuning.anim.preview
        private static Button s_soundPreviewBtn;  // prestuning.sound.preview
        private static Button s_vfxPreviewBtn;    // prestuning.vfx.preview
        private static Button s_saveBtn;          // prestuning.save
        private static Button s_deleteBtn;        // prestuning.delete

        /// <summary>dd_uiprobe 元素访问器：charsheet.entry.tuning（演出精调入口 / 节点 PresTuningEntry，规格 §2.5 B 区）
        /// + prestuning 面板 12 条目（11 固定 prestuning.* 与 1 运行族 prestuning.skill{i}，规格 §2.4-4）。
        /// 键解析走 UiProbeCatalog.TryParseElementKey **单一源**（族名 = 去 {i}；禁本文件自行切数字）。
        /// 未知 key 返回 null；未建即字段真 null；返回**原始字段引用**（被销毁时保留伪 null，不归一，规格 §2.3/§4.2）。
        /// 纯读取：绝不触发回调、绝不 SetActive、绝不改 interactable、不扫树/不反射/不缓存。</summary>
        public static Button ProbeElement(string key)
        {
            string family;
            int index;
            bool indexed;
            if (!UiProbeCatalog.TryParseElementKey(key, out family, out index, out indexed)) return null;
            if (!indexed)
            {
                switch (key)
                {
                    case "charsheet.entry.tuning": return s_entryBtn;
                    case "prestuning.backdrop": return s_backdropBtn;
                    case "prestuning.export": return s_exportBtn;
                    case "prestuning.close": return s_closeBtn;
                    case "prestuning.anim.pick": return s_animBtn;
                    case "prestuning.anim.preview": return s_animPreviewBtn;
                    case "prestuning.sound.pick": return s_soundBtn;
                    case "prestuning.sound.preview": return s_soundPreviewBtn;
                    case "prestuning.vfx.pick": return s_vfxBtn;
                    case "prestuning.vfx.preview": return s_vfxPreviewBtn;
                    case "prestuning.save": return s_saveBtn;
                    case "prestuning.delete": return s_deleteBtn;
                    default: return null;
                }
            }
            if (family == "prestuning.skill") return SkillRowButton(s_skillRows, index);
            return null;
        }

        /// <summary>运行族行按钮取原始成员（0 基；越界 / 未建 ⇒ null）。只读，零缓存零写。</summary>
        private static Button SkillRowButton(List<SkillRow> rows, int index)
        {
            if (rows == null || index < 0 || index >= rows.Count) return null;
            SkillRow row = rows[index];
            return row != null ? row.Button : null;
        }

        /// <summary>族基数原始值（运行族 1 个）：prestuning.skill → 行容器**实际长度**（未建 / 空 ⇒ 0；禁写死目录 Count）。</summary>
        public static int ProbeFamilyCount(string family)
        {
            if (family == "prestuning.skill") return s_skillRows.Count;
            return 0;
        }
    }
}
