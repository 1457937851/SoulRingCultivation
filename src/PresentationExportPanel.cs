using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace DouluoDalu
{
    // ============================================================================================
    // M8-03 ui3 CSV 回流导出确认（独立模态）。
    // 把覆盖层 dd_pres_overlay 显式回流成 data/skill_presentation.csv 的新内容：
    //   读 CSV 真源 → PresentationCsvExporter.ApplyOverlays 生成行差异预览 → 人工确认写盘 →
    //   提示跑 dev/check.ps1（写盘后四表指纹变化，朋友需换整包）。覆盖层本身只影响本机存档，不发包。
    // 只更新真源里已存在的 skill_id 行；CUST_ 等不在真源的技能走 skipped 跳过（不造孤儿行）。
    // ============================================================================================
    public static class PresentationExportPanel
    {
        public const string ModalId = UiModalIds.PresentationExport;

        private const float PanelW = 820f;
        private const float PanelH = 620f;

        private static GameObject s_canvasGo;
        private static RectTransform s_overlay;
        private static RectTransform s_panelRoot;
        private static ScrollRect s_listScroll;
        private static TMP_Text s_summary;
        private static TMP_Text s_status;
        private static bool s_built;

        private static List<PresentationCsvChange> s_changes = new List<PresentationCsvChange>();
        private static List<string> s_skipped = new List<string>();
        private static string s_newText = "";

        public static void Open()
        {
            if (s_overlay == null) BuildPanel();
            if (s_overlay == null) return;
            Compute();
            RaiseSortingAboveInventory();
            Rebuild();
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
            catch (Exception e) { if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[PresExport] invGui canvas resolve failed: " + e.Message); return; }
            if (guiCanvas == null) return;
            var canvas = s_canvasGo.GetComponent<Canvas>();
            if (canvas == null) return;
            int target = PhantomChoiceSorting.Raise(guiCanvas.sortingOrder,
                PhantomChoiceSorting.Margin + PhantomChoiceSorting.ModalDelta * 2,
                PhantomChoiceSorting.Fallback + PhantomChoiceSorting.ModalDelta * 2);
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

        // ============================================================================================
        // 差异计算（纯函数 PresentationCsvExporter.ApplyOverlays 已由 xUnit 覆盖）
        // ============================================================================================

        private static void Compute()
        {
            s_changes.Clear();
            s_skipped.Clear();
            s_newText = "";
            var soul = SoulState.Local;
            if (soul == null && Player.m_localPlayer != null) soul = SoulState.Ensure(Player.m_localPlayer);
            var entries = soul != null ? PresentationOverlay.Decode(soul.PresOverlayText) : new List<PresentationOverlayEntry>();

            string csvText = ReadCsv();
            if (csvText == null)
            {
                if (s_summary != null) s_summary.text = "无法读取 data/skill_presentation.csv";
                return;
            }

            List<PresentationCsvChange> changes;
            List<string> skipped;
            string error;
            string newText = PresentationCsvExporter.ApplyOverlays(csvText, entries, out changes, out skipped, out error);
            if (newText == null)
            {
                if (s_summary != null) s_summary.text = "导出失败：" + (error ?? "未知错误");
                return;
            }
            s_changes = changes;
            s_skipped = skipped;
            s_newText = newText;
        }

        private static string ReadCsv()
        {
            try
            {
                string path = DataPaths.DataFile("skill_presentation.csv");
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
                byte[] bytes = File.ReadAllBytes(path);
                string text;
                string decodeErr;
                if (!SkillCsvV2Parser.TryDecodeUtf8(bytes, "skill_presentation.csv", out text, out decodeErr)) return null;
                return text;
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[PresExport] read csv failed: " + e.Message);
                return null;
            }
        }

        // ============================================================================================
        // 面板构建
        // ============================================================================================

        private static void BuildPanel()
        {
            EnsureHost();
            if (s_built || s_canvasGo == null) return;

            s_overlay = DdUiKit.NewRect(s_canvasGo.transform, "PresExportOverlay", Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f));
            s_overlay.offsetMin = Vector2.zero;
            s_overlay.offsetMax = Vector2.zero;

            var backdrop = DdUiKit.NewBackdrop(s_overlay, "Backdrop", new Color(0f, 0f, 0f, 0.6f), true);
            var backdropBtn = backdrop.gameObject.AddComponent<Button>();
            s_backdropBtn = backdropBtn;   // dd_uiprobe 波 2 载体赋值（创建点，规格 §5.1②）
            backdropBtn.targetGraphic = backdrop;
            backdropBtn.onClick.AddListener(Close);

            s_panelRoot = DdUiKit.NewWoodCenteredPanel(s_overlay, "Panel", new Vector2(PanelW, PanelH), 5f, 4f);   // r27：木纹 + litpanel

            // B32：统一标题条（tokens §2：card 底 + cardBd 2px 金边 + 金标题 20 粗左对齐）
            Text titleText;
            DdUiKit.NewTitleBar(s_panelRoot, PanelW, "导出到真源 · 行差异预览", out titleText, 20, 420f);

            var closeBtn = DdUiKit.NativeTab(s_panelRoot, "CloseBtn", "关闭",
                new Vector2(PanelW - 86f, 13f), new Vector2(64f, 28f), 12, out TMP_Text _);
            if (closeBtn != null)
            {
                s_closeBtn = closeBtn;   // dd_uiprobe 波 2 载体赋值（创建点，规格 §5.1②）
                closeBtn.navigation = new Navigation { mode = Navigation.Mode.None };
                closeBtn.onClick.AddListener(Close);
            }

            DdUiKit.NativeDivider(s_panelRoot, "DivTitle", new Vector2(16f, 52f), PanelW - 32f);

            s_summary = DdUiKit.NativeText(s_panelRoot, "Summary", new Vector2(16f, 58f), new Vector2(PanelW - 32f, 24f),
                12, DdUiKit.UiReskin.Ink, TextAnchor.MiddleLeft, false);
            if (s_summary != null)
            {
                s_summary.enableAutoSizing = false;
                s_summary.textWrappingMode = TextWrappingModes.NoWrap;
                s_summary.overflowMode = TextOverflowModes.Ellipsis;
            }

            RectTransform content;
            s_listScroll = DdUiKit.NativeScrollBox(s_panelRoot, "DiffScroll",
                new Vector2(16f, 90f), new Vector2(PanelW - 32f, 394f), 4f, 4f, 4f, out content,
                DdUiKit.NativePalette.ScrollWoodFill, plainEdge: true);   // r38：独立面板列表底
            s_listScroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
            s_listScroll.scrollSensitivity = 40f;

            s_status = DdUiKit.NativeText(s_panelRoot, "Status", new Vector2(16f, 494f), new Vector2(PanelW - 32f, 28f),
                11, DdUiKit.UiReskin.InkDim, TextAnchor.UpperLeft, false);
            if (s_status != null)
            {
                s_status.enableAutoSizing = false;
                s_status.textWrappingMode = TextWrappingModes.Normal;
                s_status.overflowMode = TextOverflowModes.Ellipsis;
                s_status.text = "写盘后四表指纹变化，朋友需换整包；覆盖层本身只影响本机存档";
            }

            var writeBtn = DdUiKit.NativeTab(s_panelRoot, "WriteBtn", "确认写入",
                new Vector2(PanelW - 16f - 192f, 536f), new Vector2(88f, 30f), 12, out TMP_Text _);
            if (writeBtn != null)
            {
                s_writeBtn = writeBtn;   // dd_uiprobe 波 2 载体赋值（创建点，规格 §5.1②）
                writeBtn.navigation = new Navigation { mode = Navigation.Mode.None };
                writeBtn.onClick.AddListener(OnWrite);
                // B32：主按钮档（btnPri + gold 2px + white 粗）
                DdUiKit.SetTabButtonColors(writeBtn, DdUiKit.UiReskin.BtnPri, DdUiKit.UiReskin.Gold);
                DdUiKit.PinTabLabelColor(writeBtn, DdUiKit.UiReskin.White);
            }

            var cancelBtn = DdUiKit.NativeTab(s_panelRoot, "CancelBtn", "取消",
                new Vector2(PanelW - 16f - 96f, 536f), new Vector2(88f, 30f), 12, out TMP_Text _);
            if (cancelBtn != null)
            {
                s_cancelBtn = cancelBtn;   // dd_uiprobe 波 2 载体赋值（创建点，规格 §5.1②）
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
            s_canvasGo = new GameObject("DouluoDalu_PresExport");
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
                var es = new GameObject("DouluoDalu_PresExportEventSystem");
                es.AddComponent<UnityEngine.EventSystems.EventSystem>();
                es.AddComponent<UnityEngine.EventSystems.StandaloneInputModule>();
                UnityEngine.Object.DontDestroyOnLoad(es);
            }
        }

        // ============================================================================================
        // 刷新与写盘
        // ============================================================================================

        private static void Rebuild()
        {
            if (s_listScroll == null || s_listScroll.content == null) return;
            for (int i = s_listScroll.content.childCount - 1; i >= 0; i--)
            {
                var child = s_listScroll.content.GetChild(i);
                if (child != null) UnityEngine.Object.Destroy(child.gameObject);
            }

            int skipCount = s_skipped != null ? s_skipped.Count : 0;
            string skipText = skipCount > 0 ? "，跳过（真源无此行）" + skipCount + " 个：" + string.Join(", ", s_skipped.ToArray()) : "";
            if (s_summary != null) s_summary.text = "将更新 " + s_changes.Count + " 行" + skipText;

            if (s_changes.Count == 0)
            {
                var empty = DdUiKit.NativeText(s_listScroll.content, "Empty", new Vector2(8f, 4f), new Vector2(PanelW - 48f, 40f),
                    12, DdUiKit.UiReskin.SubWarm, TextAnchor.UpperLeft, false);
                if (empty != null)
                {
                    empty.enableAutoSizing = false;
                    empty.textWrappingMode = TextWrappingModes.Normal;
                    empty.overflowMode = TextOverflowModes.Overflow;
                    empty.text = "无差异（覆盖层未命中真源任何 skill_id，或与真源一致），无需导出";
                }
                return;
            }

            for (int i = 0; i < s_changes.Count; i++)
            {
                BuildChangeRow(s_listScroll.content, "Change" + i, s_changes[i]);
            }
        }

        private static void BuildChangeRow(RectTransform content, string name, PresentationCsvChange change)
        {
            var root = DdUiKit.NewRect(content, name, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f));
            root.sizeDelta = new Vector2(0f, 54f);
            var le = root.gameObject.AddComponent<LayoutElement>();
            le.minHeight = 54f;
            le.preferredHeight = 54f;

            var bg = DdUiKit.NewImage(root, "Bg", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero,
                DdUiKit.UiReskin.RowWarm, DdUiKit.RoundSprite(6f), Image.Type.Sliced, false);   // B32：列表行底 rowWarm（tokens §3）
            bg.rectTransform.anchorMin = Vector2.zero;
            bg.rectTransform.anchorMax = Vector2.one;
            bg.rectTransform.offsetMin = Vector2.zero;
            bg.rectTransform.offsetMax = Vector2.zero;

            var text = DdUiKit.NativeText(root, "Text", new Vector2(8f, 4f), new Vector2(PanelW - 48f, 48f),
                10, DdUiKit.UiReskin.SubWarm, TextAnchor.UpperLeft, false);
            if (text != null)
            {
                text.enableAutoSizing = false;
                text.textWrappingMode = TextWrappingModes.Normal;
                text.overflowMode = TextOverflowModes.Overflow;
                text.text = "行 " + change.Line + " · " + change.SkillId + "\n旧 " + change.OldLine + "\n新 " + change.NewLine;
            }
        }

        private static void OnWrite()
        {
            if (string.IsNullOrEmpty(s_newText))
            {
                if (s_status != null) s_status.text = "无可写入的新内容";
                return;
            }
            try
            {
                string path = DataPaths.DataFile("skill_presentation.csv");
                if (string.IsNullOrEmpty(path))
                {
                    if (s_status != null) s_status.text = "无法解析 CSV 路径";
                    return;
                }
                SkillForgeLibraryFile.AtomicWrite(path, s_newText, new UTF8Encoding(false));
                if (s_status != null) s_status.text = "✓ 已写入 " + s_changes.Count + " 行。请跑 dev/check.ps1；指纹已变，朋友需换整包";
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[PresExport] write csv failed: " + e.Message);
                if (s_status != null) s_status.text = "写盘失败：" + e.Message;
            }
        }

        // ---------- dd_uiprobe 波 2 元素级载体与访问器（追加于类尾，避免历史锚漂移） ----------

        // dd_uiprobe 波 2 载体（键=presexport.backdrop）
        private static Button s_backdropBtn;
        // dd_uiprobe 波 2 载体（键=presexport.close）
        private static Button s_closeBtn;
        // dd_uiprobe 波 2 载体（键=presexport.write）
        private static Button s_writeBtn;
        // dd_uiprobe 波 2 载体（键=presexport.cancel）
        private static Button s_cancelBtn;

        /// <summary>dd_uiprobe 元素访问器：presexport 4 键（波 2，规格 §2.4-9）：backdrop / close / write / cancel。
        /// 未知 key 返回 null；未建即字段真 null；返回**原始字段引用**（被销毁时保留伪 null，不归一，规格 §2.3/§4.2）。
        /// 纯读取：绝不触发回调、绝不 SetActive、绝不改 interactable、不扫树/不反射/不缓存。</summary>
        public static Button ProbeElement(string key)
        {
            switch (key)
            {
                case "presexport.backdrop": return s_backdropBtn;
                case "presexport.close": return s_closeBtn;
                case "presexport.write": return s_writeBtn;
                case "presexport.cancel": return s_cancelBtn;
                default: return null;
            }
        }
    }
}
