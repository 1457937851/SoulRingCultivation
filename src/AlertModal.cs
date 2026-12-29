using System;
using UnityEngine;
using UnityEngine.UI;

namespace DouluoDalu
{
    // 通用警示弹窗（工单 01 切片 B）：原「升级只读警示弹窗」升格收口而来，
    // 由版本只读守卫与联机进房指纹拦截共用同一标准样式与生命周期。
    // 全部 UI 由 DdUiKit 统一构造（全屏遮罩 + 居中暗底金边面板 + 可滚动长正文 + 确认按钮），
    // 关闭由 UiModalStack 统一仲裁（入栈时注册 Hide 关闭回调，Esc 由 CursorFreedom/MenuInputPatches 双层仲裁）。
    public class AlertModal : MonoBehaviour
    {
        /// <summary>栈内模态 ID（统一引用 UiModalIds 常量）。</summary>
        public const string ModalId = UiModalIds.AlertModal;

        /// <summary>全局唯一实例（EnsureHost 幂等创建）。</summary>
        public static AlertModal Instance;

        private static bool s_pendingShow;
        private static int s_pendingSavedVersion;
        private static int s_pendingSupportedVersion = SoulSaveCodec.CurrentSchemaVersion;
        private static string s_pendingDetail = "";
        private static string s_pendingCustomTitle = "";
        private static bool s_pendingKeepAcrossDisconnect;

        private GameObject canvasGo;
        private Text titleText;
        private ScrollRect bodyScroll;
        private Text bodyText;
        private Button closeButton;
        private bool built;

        // 跨断线驻留纯规则（Show/Hide 对 KeepAcrossDisconnect 的复位语义见 AlertModalLifecycleRules）
        private readonly AlertModalLifecycleRules _lifecycle = new AlertModalLifecycleRules();

        /// <summary>弹窗当前是否处于显示状态。</summary>
        public bool IsShown { get { return _lifecycle.IsShown; } }

        // ---------- dd_uiprobe 面板级只读探针（B2；纯读取，绝不触发回调、绝不改状态） ----------

        /// <summary>dd_uiprobe 面板级探针：宿主根节点（画布 GO；未建返回 null）。</summary>
        public GameObject ProbeRoot { get { return canvasGo; } }

        /// <summary>dd_uiprobe 面板级探针：自建 Canvas（未建返回 null；无自建画布的宿主恒 null）。</summary>
        public Canvas ProbeCanvas { get { return canvasGo != null ? canvasGo.GetComponent<Canvas>() : null; } }

        /// <summary>dd_uiprobe 面板级探针：内容是否已构建（构建闩，纯读取）。</summary>
        public bool ProbeBuilt { get { return built; } }

        /// <summary>dd_uiprobe 面板级探针：内部可见态（规格 §1.3 逐面板口径，禁统一用 activeSelf &amp;&amp; built 替代）。</summary>
        public bool ProbeShown { get { return built && canvasGo != null && canvasGo.activeSelf; } }

        /// <summary>是否允许跨断线/换世界驻留（Hide 时自动复位）。</summary>
        public bool KeepAcrossDisconnect { get { return _lifecycle.KeepAcrossDisconnect; } }

        /// <summary>最近一次展示的存档版本（兼容旧字段）。</summary>
        public int SavedVersion { get; private set; }

        /// <summary>最近一次展示的支持版本（兼容旧字段）。</summary>
        public int SupportedVersion { get; private set; }

        /// <summary>幂等创建弹窗宿主 GameObject（DontDestroyOnLoad）。</summary>
        public static void EnsureHost()
        {
            if (Instance != null) return;
            try
            {
                var go = new GameObject("DouluoDalu_AlertHost");
                UnityEngine.Object.DontDestroyOnLoad(go);
                go.AddComponent<AlertModal>();
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[AlertModal] EnsureHost failed: " + e.Message);
            }
        }

        /// <summary>
        /// 弹出警示框。savedVersion/supportedVersion 用于默认文案；customTitle 非空时
        /// 正文直接采用 detail（联机拦截等场景）。keepAcrossDisconnect 为 true 时允许跨断线驻留。
        /// </summary>
        public static void ShowAlert(int savedVersion, int supportedVersion, string detail = "", string customTitle = "", bool keepAcrossDisconnect = false)
        {
            s_pendingSavedVersion = savedVersion;
            s_pendingSupportedVersion = supportedVersion;
            s_pendingDetail = detail ?? "";
            s_pendingCustomTitle = customTitle ?? "";
            s_pendingKeepAcrossDisconnect = keepAcrossDisconnect;
            s_pendingShow = true;

            if (Instance == null) EnsureHost();
            if (Instance != null && Instance.built)
            {
                Instance.ApplyAndShow(savedVersion, supportedVersion, s_pendingDetail, s_pendingCustomTitle, s_pendingKeepAcrossDisconnect);
            }
        }

        void Awake()
        {
            Instance = this;
            try
            {
                Build();
                if (s_pendingShow)
                {
                    ApplyAndShow(s_pendingSavedVersion, s_pendingSupportedVersion, s_pendingDetail, s_pendingCustomTitle, s_pendingKeepAcrossDisconnect);
                }
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogError("[AlertModal] Awake/Build failed: " + e);
            }
        }

        private void Build()
        {
            canvasGo = new GameObject("DouluoDalu_Alert");
            canvasGo.transform.SetParent(transform, false);

            var canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = PhantomChoiceSorting.Fallback; // A：520 硬编码可能被 InventoryGui 压住，改对齐 forge 兑底 + 运行时抬升

            var scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;

            canvasGo.AddComponent<GraphicRaycaster>();
            if (UnityEngine.EventSystems.EventSystem.current == null)
            {
                var es = new GameObject("DouluoDalu_EventSystem");
                es.AddComponent<UnityEngine.EventSystems.EventSystem>();
                es.AddComponent<UnityEngine.EventSystems.StandaloneInputModule>();
                UnityEngine.Object.DontDestroyOnLoad(es);
            }

            // 全屏遮罩：压暗背景并拦截点击穿透
            DdUiKit.NewBackdrop(canvasGo.transform, "Backdrop", new Color(0f, 0f, 0f, 0.55f), true);

            // 居中暗底金边圆角面板（B32：弹窗盒皮肤 = card 底 + cardBd 2px 金边，tokens §3）
            var panel = DdUiKit.NewWoodCenteredPanel(canvasGo.transform, "Panel", new Vector2(620f, 460f), 5f, 4f);   // r27
            DdUiKit.PaintDialogBox(panel);

            titleText = DdUiKit.NewText(panel, "Title", new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -14f), new Vector2(560f, 40f), 20, DdUiKit.UiReskin.Gold,
                TextAnchor.MiddleCenter, HorizontalWrapMode.Wrap, VerticalWrapMode.Overflow, false);
            titleText.fontStyle = FontStyle.Bold;
            titleText.text = "检测到高版本角色存档 — 已开启只读保护";

            // 长文案滚动区（垂直滚动条自动显隐）
            bodyScroll = DdUiKit.NewVerticalScrollView(panel, "BodyScroll",
                new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -64f), new Vector2(560f, 300f), 6f, 10f, DdUiKit.NativePalette.ScrollWoodFill);   // r38：独立面板滚动区底（木纹透出）

            bodyText = DdUiKit.NewText(bodyScroll.content, "Body", new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                Vector2.zero, new Vector2(540f, 0f), 15, DdUiKit.UiReskin.SubWarm,   // B32：深盒正文 subWarm（tokens §3 弹窗盒）
                TextAnchor.UpperLeft, HorizontalWrapMode.Wrap, VerticalWrapMode.Overflow, false);
            bodyText.text = "";

            closeButton = DdUiKit.NewGlassButton(panel, "BtnClose", new Vector2(0f, -186f), new Vector2(220f, 44f),
                "我知道了（Esc 关闭）", 16, false);
            closeButton.onClick.AddListener(Hide);
            DdUiKit.PaintPrimaryButton(closeButton);   // B32：主按钮 btnPri + gold 2px + white 粗（tokens §3）

            built = true;
            canvasGo.SetActive(false);
        }

        private void ApplyAndShow(int savedVersion, int supportedVersion, string detail, string customTitle = "", bool keepAcrossDisconnect = false)
        {
            s_pendingShow = false;
            SavedVersion = savedVersion;
            SupportedVersion = supportedVersion;

            if (titleText != null)
            {
                titleText.text = !string.IsNullOrEmpty(customTitle) ? customTitle : "角色存档版本过高（已开启只读保护）";
            }
            if (bodyText != null)
            {
                if (!string.IsNullOrEmpty(customTitle))
                {
                    bodyText.text = !string.IsNullOrEmpty(detail) ? detail : "客户端与房主版本或核心数据表不一致，已阻止进入世界。";
                }
                else
                {
                    string msg = string.Format(
                        "检测到当前角色存档版本为 v{0}，高于当前 Mod 支持的最高版本 v{1}。\n\n"
                        + "为防止旧版 Mod 覆盖写坏您的角色数据，系统已自动进入【只读防覆盖保护模式】：\n"
                        + "• 本局不会向您的角色存档写入任何更改（所有保存操作均已拦截）。\n"
                        + "• 请尽快退出游戏并将《魂环修炼》Mod 升级至最新版本后再继续游玩。",
                        savedVersion,
                        supportedVersion);
                    if (!string.IsNullOrEmpty(detail))
                    {
                        msg += "\n\n详情：" + detail;
                    }
                    bodyText.text = msg;
                }
            }
            Show(keepAcrossDisconnect);
        }

        /// <summary>打开弹窗（默认不跨断线驻留）。</summary>
        public void Show()
        {
            Show(false);
        }

        /// <summary>打开弹窗并设定本次展示的跨断线驻留意愿。</summary>
        public void Show(bool keepAcrossDisconnect)
        {
            if (!built || canvasGo == null) return;
            _lifecycle.Show(keepAcrossDisconnect);
            RaiseSortingAboveInventory();
            canvasGo.SetActive(true);
            UiModalStack.Open(ModalId, Hide);
        }

        /// <summary>A 首开不渲染：运行时读 InventoryGui 真实 sortingOrder 抬升（对齐 PhantomChoiceSorting.Raise），首开不再被压。</summary>
        private void RaiseSortingAboveInventory()
        {
            if (canvasGo == null) return;
            var gui = InventoryGui.instance;
            if (gui == null) return;
            Canvas guiCanvas;
            try { guiCanvas = gui.GetComponentInParent<Canvas>(); }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("[AlertModal] invGui canvas resolve failed: " + e.Message); return; }
            if (guiCanvas == null) return;
            var canvas = canvasGo.GetComponent<Canvas>();
            if (canvas == null) return;
            // A 模态层级抬升（M8-20）：AlertModal 与 forge 同用 Raise(inv+50,560) 会得同值，同序覆盖顺序不定。
            // 此处额外 +ModalDelta 保证弹窗恒高于 forge/PhantomChoicePanel；其他使用方（UpgradeAlertModal/CoopSync/ConsoleCommands）
            // 均转发到本方法，单点生效不破坏。
            int target = PhantomChoiceSorting.Raise(guiCanvas.sortingOrder,
                PhantomChoiceSorting.Margin + PhantomChoiceSorting.ModalDelta,
                PhantomChoiceSorting.Fallback + PhantomChoiceSorting.ModalDelta);
            if (canvas.sortingOrder != target) canvas.sortingOrder = target;
        }

        /// <summary>关闭弹窗（幂等）：复位驻留标记、隐藏画布并出栈。</summary>
        public void Hide()
        {
            s_pendingShow = false;
            s_pendingKeepAcrossDisconnect = false;
            _lifecycle.Hide();
            if (built && canvasGo != null) canvasGo.SetActive(false);
            UiModalStack.Close(ModalId);
        }

        void OnDestroy()
        {
            UiModalStack.Close(ModalId);
            if (Instance == this) Instance = null;
        }

        // ---------- dd_uiprobe 波 2 元素级访问器（追加于类尾，避免历史锚漂移） ----------

        /// <summary>dd_uiprobe 元素访问器：alert.close（波 2，规格 §2.4-9；载体复用既有 closeButton 字段，零新载体）。
        /// 未知 key 返回 null；未建即字段真 null；返回**原始字段引用**（被销毁时保留伪 null，不归一，规格 §2.3/§4.2）。
        /// 纯读取：绝不触发回调、绝不 SetActive、绝不改 interactable、不扫树/不反射/不缓存。</summary>
        public Button ProbeElement(string key)
        {
            if (key != "alert.close") return null;
            return closeButton;
        }
    }
}
