using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace DouluoDalu
{
    // M3 觉醒面板（工单 06）：屏幕居中暗底金边圆角模态窗，规范接入 UiModalStack。
    // 三态视图无重叠切换：态 1 未觉醒三档奖池卡片 / 态 2 已觉醒洗练门禁与材料实时对比 /
    // 态 3 武魂降临结果卡；点【洗练】先弹居中 [确认洗练]/[取消] 二次确认，确认才扣料；
    // 从祭坛打开时离坛 > 6m 或阵亡自动关闭并干净出栈（Esc 由 UiModalStack 中央仲裁，面板不自建轮询）。
    // 全部 UI 由 DdUiKit 统一构造（全屏遮罩 + NewCenteredPanel + NewButton + NewText）。
    public class AwakenPanel : MonoBehaviour
    {
        public const string ModalId = UiModalIds.AwakenPanel;
        public static AwakenPanel Instance;

        private enum View
        {
            NotAwakened,
            Awakened,
            Result
        }

        private GameObject canvasGo;
        private RectTransform panel;
        private Text titleText;
        private Button btnClose;
        private Button btnResultOk;
        private Button btnConfirmYes;
        private Button btnConfirmNo;

        // 态 1：未觉醒（三档奖池卡片，整卡即按钮）
        private GameObject stateNotAwakened;
        private Button[] cardButtons;        // 整卡按钮：卡底 Bg 上的 Button（旧右下角 150×30 小按钮已移除）
        private Image[] cardBgImages;        // 卡底图（选中态改亮底）
        private Image[] cardBorderImages;    // 卡金边（选中态改亮金边框）
        private Text[] cardAwakenLabels;     // 卡内「觉醒」文字标签（纯视觉提示，raycastTarget=false）
        private int selectedCardIndex = -1;  // 当前选中卡索引（-1 = 未选）
        private Text[] cardTitles;
        private Text[] cardBodies;
        private AwakenRerollRules.AwakenPoolCardSpec[] cardSpecs;

        // 态 2：已觉醒（洗练门禁 + 材料实时对比）
        private GameObject stateAwakened;
        private Text soulInfoText;
        private Text materialsText;
        private Text blockedText;
        private Button btnReroll;

        // 态 3：武魂降临结果卡
        private GameObject stateResult;
        private Text resultSoulText;
        private Text resultCategoryText;
        private Text resultTierText;
        private Text resultNoteText;

        // 居中二次确认遮罩（态 2 洗练确认 与 态 1 奖池卡确认 共用同一份浮层 + 同一台 confirmFlow）
        private GameObject confirmOverlay;
        private Text confirmTitleText;
        private Text confirmBodyText;
        private TMP_Text confirmYesLabelText;   // B32：NewGlassButton 标签是 TMP（原 Text 恒 null ⇒ 文案不随用途切）

        private readonly AwakenRerollRules.RerollConfirmFlow confirmFlow = new AwakenRerollRules.RerollConfirmFlow();
        private AwakenRerollRules.AwakenResultCard resultCard;

        // 确认浮层本次服务哪一路（复用同一台状态机，只按用途分派确认/取消回调，零新状态机）
        private enum ConfirmPurpose
        {
            None,
            Reroll,
            PoolCard
        }

        private ConfirmPurpose confirmPurpose = ConfirmPurpose.None;
        private int pendingCardIndex = -1;

        // 选中态配色（sRGB 直观值，赋给 Image.color / Text.color 前经 DdUiKit.K 转线性，与全仓同口径）
        // B32：逐面板换肤——选中态按 tokens 行卡片：选中 = selRow 底 + gold 金边 + gold 字；未选 = card 底 + cardBd 边
        private static readonly Color CardSelectedBorder = DdUiKit.UiReskin.Gold;
        private static readonly Color CardSelectedBg = DdUiKit.UiReskin.SelRow;
        private static readonly Color CardSelectedLabel = DdUiKit.UiReskin.Gold;

        private bool built;
        private bool shown;
        private View view;

        // 从祭坛打开时的世界坐标（无坐标 = 控制台/兼容路径，不做离坛距离判定）
        private bool hasAltarPos;
        private Vector3 altarPos;
        // dd_awakenpanel 调试开关：置位后只豁免「离坛/无坐标」世界位置门（阵亡仍关）
        private bool autoCloseDisabled;

        // 材料实时读数节流（Refresh 由插件每帧调用，背包枚举每 0.25s 一次即可）
        private float nextMaterialRead;
        private int wood;
        private int stone;
        // 最近一次门禁判定（供数字键 4 快捷路径防误触；按钮路径由 interactable 同源把控）
        private bool canReroll;

        void Awake()
        {
            Instance = this;
            try { Build(); }
            catch (Exception e) { DouluoPlugin.Log.LogError("AwakenPanel build failed: " + e); }
        }

        private void Build()
        {
            DdUiKit.GetFont(); // 字体统一走 DdUiKit（NewText 内部也会兜底）

            canvasGo = new GameObject("DouluoDalu_Awaken");
            canvasGo.transform.SetParent(transform, false);

            var canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 501;

            var scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;

            // UI 按钮需要射线检测与 EventSystem（构建期先兜底一次；Show 时再按真实状态复核重建）
            canvasGo.AddComponent<GraphicRaycaster>();
            EnsureEventSystem();

            // 全屏遮罩：压暗背景并阻断点击穿透
            DdUiKit.NewBackdrop(canvasGo.transform, "Backdrop", new Color(0f, 0f, 0f, 0.55f), true);

            // 屏幕居中暗底金边圆角面板
            panel = DdUiKit.NewWoodCenteredPanel(canvasGo.transform, "Panel", new Vector2(760f, 620f), 6f, 4f);   // r23：木纹 + litpanel

            // B32：统一标题条（tokens §2：card 底 + cardBd 2px 金边 + 金标题 20 粗左对齐；原为木面居中 24 号）
            DdUiKit.NewTitleBar(panel, 760f, L.T("awaken_title"), out titleText);
            // B32：「关闭」从面板中部（336,282 居中偏右）挪进标题条右端（64×28，右内距 12）
            btnClose = DdUiKit.NewGlassButton(panel, "BtnClose", new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(1f, 1f),
                new Vector2(-22f, -13f), new Vector2(64f, 28f), L.T("close"), 12, false);
            btnClose.onClick.AddListener(Hide);
            DdUiKit.PaintSecondaryButton(btnClose);

            BuildStateNotAwakened(panel);
            BuildStateAwakened(panel);
            BuildStateResult(panel);
            BuildConfirmOverlay();

            built = true;
            canvasGo.SetActive(false);
            SwitchView(View.NotAwakened);
        }

        // ---------- D-2：EventSystem 可用性复核（每次 Show 重建/启用，失败只 LogWarning） ----------

        // 根因 C-4：EventSystem 只在 Build 判空补建一次；跨世界/场景切换时原版重建 EventSystem，
        // 面板持有的引用变 null 或输入模块失活 —— 按钮从此点不动。这里把判定改成三条件：
        // current==null || 无 BaseInputModule || isn'tActiveAndEnabled → 补建/启用。
        private void EnsureEventSystem()
        {
            try
            {
                var es = UnityEngine.EventSystems.EventSystem.current;
                if (es == null)
                {
                    CreateEventSystem();
                    return;
                }

                if (!es.isActiveAndEnabled) es.enabled = true;

                bool moduleOk = false;
                var modules = es.GetComponents<UnityEngine.EventSystems.BaseInputModule>();
                for (int i = 0; i < modules.Length; i++)
                {
                    var m = modules[i];
                    if (m == null) continue;
                    if (!m.isActiveAndEnabled) m.enabled = true;
                    if (m.isActiveAndEnabled) moduleOk = true;
                }

                if (!moduleOk)
                {
                    // 补模块前必须查重（G3）：仅当该 EventSystem 完全没有输入模块时才补；
                    // 已有但暂不可用（如宿主 GameObject 失活/暂时 disabled）时不补第二个——
                    // 否则镜像恢复后两份模块同时生效 = 双派发。
                    if (modules.Length == 0)
                    {
                        es.gameObject.AddComponent<UnityEngine.EventSystems.StandaloneInputModule>();
                    }
                    else
                    {
                        DouluoPlugin.Log.LogWarning("AwakenPanel EnsureEventSystem: 已有输入模块但均不可用（"
                            + modules.Length + " 个），不补建以防双派发");
                    }
                }

                if (!es.isActiveAndEnabled)
                {
                    DouluoPlugin.Log.LogWarning("AwakenPanel EnsureEventSystem: 现有 EventSystem 仍不可用（"
                        + es.name + "），鼠标/键盘事件可能不达面板");
                }
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("AwakenPanel EnsureEventSystem failed: " + e.Message);
            }
        }

        private static void CreateEventSystem()
        {
            var es = new GameObject("DouluoDalu_EventSystem");
            es.AddComponent<UnityEngine.EventSystems.EventSystem>();
            es.AddComponent<UnityEngine.EventSystems.StandaloneInputModule>();
            UnityEngine.Object.DontDestroyOnLoad(es);
        }

        // ---------- D-3：层序动态抬升（照 PhantomChoicePanel 范式，复用 PhantomChoiceSorting.Raise） ----------

        // 根因 C-5：硬编码 501 可能被高层 overlay（InventoryGui 等）压住 → 射线先被上层截走。
        // 运行时读 InventoryGui 真实 canvas 层序，target = max(501, invGui + Margin)；resolve 失败回退 501。
        private void RaiseSortingAboveInventory()
        {
            if (canvasGo == null) return;
            var canvas = canvasGo.GetComponent<Canvas>();
            if (canvas == null) return;

            Canvas guiCanvas = null;
            try
            {
                var gui = InventoryGui.instance;
                if (gui != null) guiCanvas = gui.GetComponentInParent<Canvas>();
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("AwakenPanel invGui canvas resolve failed: " + e.Message);
            }

            if (guiCanvas == null)
            {
                if (canvas.sortingOrder != 501) canvas.sortingOrder = 501; // InventoryGui 未就绪：回退原有层序
                return;
            }

            int target = PhantomChoiceSorting.Raise(guiCanvas.sortingOrder, PhantomChoiceSorting.Margin, 501);
            if (canvas.sortingOrder != target)
            {
                canvas.sortingOrder = target;
                DouluoPlugin.Log.LogInfo("[Awaken] sortingOrder=" + target
                    + " (invGui=" + guiCanvas.sortingOrder.ToString(System.Globalization.CultureInfo.InvariantCulture) + ")");
            }
        }

        // ---------- 态 1：未觉醒三档奖池卡片 ----------

        private void BuildStateNotAwakened(Transform parent)
        {
            stateNotAwakened = NewStateContainer(parent, "StateNotAwakened");

            cardSpecs = AwakenRerollRules.AwakenPoolSpecs.Cards;
            cardButtons = new Button[cardSpecs.Length];
            cardBgImages = new Image[cardSpecs.Length];
            cardBorderImages = new Image[cardSpecs.Length];
            cardAwakenLabels = new Text[cardSpecs.Length];
            cardTitles = new Text[cardSpecs.Length];
            cardBodies = new Text[cardSpecs.Length];

            // 面板 620 高：标题下方三张 700×160 卡片上移 + 间隙收紧 36→20（上 160 / 中 -20 / 下 -200），
            // 底部 y≈-575 留出提示行专属空间，绝不与任何卡片重叠
            float[] cardY = { 160f, -20f, -200f };
            for (int i = 0; i < cardSpecs.Length; i++)
            {
                var spec = cardSpecs[i];
                var card = DdUiKit.NewGlassPanel(stateNotAwakened.transform, "Card" + i,
                    new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                    new Vector2(0f, cardY[i]), new Vector2(700f, 160f), 5f, 3f);

                // 卡底「Bg」与金边「Border」是 NewPanel 自建的两个 Image（顺序：Border 先绘、Bg 后绘），
                // 选中特效直接改这两个 Image 的颜色，零新建节点。
                var bgTf = card.Find("Bg");
                var cardBg = bgTf != null ? bgTf.GetComponent<Image>() : null;
                var borderTf = card.Find("Border");
                cardBgImages[i] = cardBg;
                cardBorderImages[i] = borderTf != null ? borderTf.GetComponent<Image>() : null;

                cardTitles[i] = DdUiKit.NewText(card, "CardTitle", new Vector2(0f, 1f), new Vector2(0f, 1f),
                    new Vector2(16f, -12f), new Vector2(668f, 26f), 18, DdUiKit.UiReskin.Gold,
                    TextAnchor.MiddleLeft, HorizontalWrapMode.Overflow, VerticalWrapMode.Overflow, false);
                cardTitles[i].fontStyle = FontStyle.Bold;
                cardTitles[i].text = L.F(spec.TitleKey, spec.Total);

                cardBodies[i] = DdUiKit.NewText(card, "CardBody", new Vector2(0f, 1f), new Vector2(0f, 1f),
                    new Vector2(16f, -46f), new Vector2(668f, 56f), 14, DdUiKit.UiReskin.SubWarm,
                    TextAnchor.UpperLeft, HorizontalWrapMode.Wrap, VerticalWrapMode.Overflow, false);
                // D6（M5-01 切片 3/3b）：三卡正文占位符各不相同，按 PoolId 分派实参：
                // random 4 占位（{0}=Total {1}=器% {2}=兽% {3}=Boss%）；beast 1 占位（{0}=Total）；
                // weapon 1 占位（{0}=器武魂数）。beast 卡为纯兽池（不含 Boss），单占位与器卡同构。
                if (spec.PoolId == "random")
                    cardBodies[i].text = L.F(spec.BodyKey, spec.Total,
                        AwakenRerollRules.AwakenPoolSpecs.RandomWeaponPct,
                        AwakenRerollRules.AwakenPoolSpecs.RandomBeastPct,
                        AwakenRerollRules.AwakenPoolSpecs.RandomBossPct);
                else
                    cardBodies[i].text = L.F(spec.BodyKey, spec.Total);

                int idx = i; // 闭包固定索引
                // 整卡可点：Button 直接挂在卡片自带的「Bg」底图上（位于所有文字之下），点卡面任意位置都命中这里。
                // 注意：建卡走 NewGlassPanel，其 Bg 默认 raycastTarget=false（旧皮肤 NewPanel 曾是 true，2026-12-10 换肤时丢了）
                // ⇒ 必须在下面显式打开射线面；不要改 NewGlassPanel 默认值（结果卡 ResultCard 也用它，且不需要射线面）。
                // 卡内文字（标题/正文/「觉醒」标签）均 raycastTarget=false，不截射线；旧右下角 150×30【觉醒】小按钮已移除（需求 6）。
                if (cardBg != null)
                {
                    cardBg.raycastTarget = true;   // 新皮肤 Bg 默认不吃射线（见上），显式打开，否则 onClick 永远收不到
                    var cardBtn = cardBg.gameObject.AddComponent<Button>();
                    cardBtn.targetGraphic = cardBg;
                    cardBtn.onClick.AddListener(() => OnPoolCardClick(idx));
                    cardButtons[i] = cardBtn;
                }

                // B32：字样锚点修正——原 (0.5,0.5) + y=-124 落在 160 高卡片外 44px（tokens §6 要点 4）；
                // 改卡内右下角（anchor/pivot 右下，(-16,14)）并加重加粗金字（选中态 ApplyCardSelection 换色）。
                cardAwakenLabels[i] = DdUiKit.NewText(card, "CardAwakenLabel", new Vector2(1f, 0f),
                    new Vector2(1f, 0f), new Vector2(-16f, 14f), new Vector2(150f, 30f), 16, DdUiKit.UiReskin.Gold,
                    TextAnchor.MiddleRight, HorizontalWrapMode.Overflow, VerticalWrapMode.Overflow, false);
                cardAwakenLabels[i].fontStyle = FontStyle.Bold;
                cardAwakenLabels[i].text = L.T("awaken_btn");
            }

            ApplyCardSelection();

            DdUiKit.NewText(stateNotAwakened.transform, "Hint", new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -575f), new Vector2(700f, 24f), 13, DdUiKit.UiReskin.Ink,
                TextAnchor.MiddleCenter, HorizontalWrapMode.Overflow, VerticalWrapMode.Overflow, false)
                .text = L.T("awaken_choose_hint");
        }

        // ---------- 态 2：已觉醒洗练门禁与材料实时对比 ----------

        private void BuildStateAwakened(Transform parent)
        {
            stateAwakened = NewStateContainer(parent, "StateAwakened");

            soulInfoText = DdUiKit.NewText(stateAwakened.transform, "SoulInfo", new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -60f), new Vector2(700f, 72f), 17, DdUiKit.UiReskin.Ink,
                TextAnchor.MiddleCenter, HorizontalWrapMode.Wrap, VerticalWrapMode.Overflow, false);

            materialsText = DdUiKit.NewText(stateAwakened.transform, "Materials", new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -146f), new Vector2(700f, 34f), 16, DdUiKit.UiReskin.Ink,
                TextAnchor.MiddleCenter, HorizontalWrapMode.Overflow, VerticalWrapMode.Overflow, false);

            blockedText = DdUiKit.NewText(stateAwakened.transform, "Blocked", new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -184f), new Vector2(700f, 34f), 14, DdUiKit.UiReskin.InkDim,
                TextAnchor.MiddleCenter, HorizontalWrapMode.Wrap, VerticalWrapMode.Overflow, false);

            btnReroll = DdUiKit.NewGlassButton(stateAwakened.transform, "BtnReroll", new Vector2(0f, -244f),
                new Vector2(320f, 46f), L.T("reroll") + "　" + L.T("reroll_cost"), 16, true);
            btnReroll.onClick.AddListener(OnRerollClick);
            DdUiKit.PaintPrimaryButton(btnReroll);   // B32：主按钮 btnPri + gold 2px + white 粗

            // 提示行固定在最底部（y=-575，按钮之下）：绝不叠在【洗练】按钮上方
            DdUiKit.NewText(stateAwakened.transform, "Hint", new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -575f), new Vector2(700f, 24f), 13, DdUiKit.UiReskin.Ink,
                TextAnchor.MiddleCenter, HorizontalWrapMode.Overflow, VerticalWrapMode.Overflow, false)
                .text = L.T("awaken_reroll_hint");
        }

        // ---------- 态 3：武魂降临结果卡 ----------

        private void BuildStateResult(Transform parent)
        {
            stateResult = NewStateContainer(parent, "StateResult");

            var card = DdUiKit.NewGlassPanel(stateResult.transform, "ResultCard",
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new Vector2(0f, -136f), new Vector2(560f, 240f), 5f, 3f);
            // B32：结果卡按 tokens 行卡片上色（card 底 + cardBd 金边；改两张既有图，不动 NewGlassPanel 默认值）
            var resultBgTf = card.Find("Bg");
            var resultBgImg = resultBgTf != null ? resultBgTf.GetComponent<Image>() : null;
            if (resultBgImg != null) resultBgImg.color = DdUiKit.K(DdUiKit.UiReskin.Card);
            var resultBdTf = card.Find("Border");
            var resultBdImg = resultBdTf != null ? resultBdTf.GetComponent<Image>() : null;
            if (resultBdImg != null) resultBdImg.color = DdUiKit.K(DdUiKit.UiReskin.CardBd);

            resultSoulText = DdUiKit.NewText(card, "SoulName", new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -16f), new Vector2(520f, 40f), 24, DdUiKit.UiReskin.Gold,
                TextAnchor.MiddleCenter, HorizontalWrapMode.Overflow, VerticalWrapMode.Overflow, false);
            resultSoulText.fontStyle = FontStyle.Bold;

            resultCategoryText = DdUiKit.NewText(card, "Category", new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -64f), new Vector2(520f, 28f), 17, DdUiKit.UiReskin.White,
                TextAnchor.MiddleCenter, HorizontalWrapMode.Overflow, VerticalWrapMode.Overflow, false);

            resultTierText = DdUiKit.NewText(card, "Tier", new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -100f), new Vector2(520f, 28f), 17, DdUiKit.UiReskin.White,
                TextAnchor.MiddleCenter, HorizontalWrapMode.Overflow, VerticalWrapMode.Overflow, false);

            resultNoteText = DdUiKit.NewText(card, "TierNote", new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -138f), new Vector2(520f, 64f), 13, DdUiKit.UiReskin.SubWarm,
                TextAnchor.UpperCenter, HorizontalWrapMode.Wrap, VerticalWrapMode.Overflow, false);

            btnResultOk = DdUiKit.NewGlassButton(stateResult.transform, "BtnResultOk", new Vector2(0f, -286f),
                new Vector2(220f, 44f), L.T("result_ok"), 16, false);
            btnResultOk.onClick.AddListener(OnResultOk);
            DdUiKit.PaintPrimaryButton(btnResultOk);

            // 键盘提示（D-1）：结果卡内底部提示行，与鼠标【确认收起】同效
            DdUiKit.NewText(card, "KeyHint", new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -212f), new Vector2(520f, 20f), 13, DdUiKit.UiReskin.TextWarm,
                TextAnchor.MiddleCenter, HorizontalWrapMode.Overflow, VerticalWrapMode.Overflow, false)
                .text = L.T("awaken_result_hint");
        }

        // ---------- 居中二次确认遮罩 ----------

        private void BuildConfirmOverlay()
        {
            confirmOverlay = NewStateContainer(canvasGo.transform, "ConfirmOverlay");
            var rt = confirmOverlay.GetComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            rt.SetAsLastSibling();

            DdUiKit.NewBackdrop(confirmOverlay.transform, "ConfirmBackdrop", new Color(0f, 0f, 0f, 0.82f), true);

            var box = DdUiKit.NewWoodCenteredPanel(confirmOverlay.transform, "ConfirmBox", new Vector2(520f, 270f), 5f, 4f);   // r23：木纹 + litpanel
            // B32：弹窗盒皮肤（tokens §3：card 底 + cardBd 2px 金边；不再用 0.98 alpha 补丁）
            DdUiKit.PaintDialogBox(box);

            confirmTitleText = DdUiKit.NewText(box, "Title", new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -14f), new Vector2(460f, 32f), 20, DdUiKit.UiReskin.Gold,
                TextAnchor.MiddleCenter, HorizontalWrapMode.Overflow, VerticalWrapMode.Overflow, false);
            confirmTitleText.fontStyle = FontStyle.Bold;
            confirmTitleText.text = L.T("reroll_confirm_title");

            confirmBodyText = DdUiKit.NewText(box, "Body", new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -52f), new Vector2(460f, 70f), 15, DdUiKit.UiReskin.SubWarm,
                TextAnchor.MiddleCenter, HorizontalWrapMode.Wrap, VerticalWrapMode.Overflow, false);
            confirmBodyText.text = L.T("reroll_confirm_body");

            btnConfirmYes = DdUiKit.NewGlassButton(box, "BtnConfirmYes", new Vector2(-110f, -66f), new Vector2(200f, 44f),
                L.T("reroll_confirm_yes"), 16, true);
            btnConfirmYes.onClick.AddListener(OnConfirmYes);
            DdUiKit.PaintPrimaryButton(btnConfirmYes);
            // 确认钮文案随用途切换（洗练「确认洗练」/ 觉醒「确认觉醒」）：
            // B32：NewGlassButton 的标签是 TMP（挂在 root 的 Label 子节点），旧 GetComponentInChildren<Text> 恒 null ⇒
            // 改走 GlassButtonLabel 单源，确认钮文案才真能随用途切换。
            confirmYesLabelText = DdUiKit.GlassButtonLabel(btnConfirmYes);

            btnConfirmNo = DdUiKit.NewGlassButton(box, "BtnConfirmNo", new Vector2(110f, -66f), new Vector2(200f, 44f),
                L.T("reroll_confirm_no"), 16, false);
            btnConfirmNo.onClick.AddListener(OnConfirmNo);
            DdUiKit.PaintSecondaryButton(btnConfirmNo);

            // 键盘提示（D-1）：确认框底部提示行，与两枚鼠标按钮同效（5/回车=确认，6/退格=取消）
            DdUiKit.NewText(box, "KeyHint", new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -238f), new Vector2(460f, 20f), 13, DdUiKit.UiReskin.TextWarm,
                TextAnchor.MiddleCenter, HorizontalWrapMode.Overflow, VerticalWrapMode.Overflow, false)
                .text = L.T("reroll_confirm_hint");

            confirmOverlay.SetActive(false);
        }

        private static GameObject NewStateContainer(Transform parent, string name)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var rt = go.GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(760f, 620f);
            rt.anchoredPosition = Vector2.zero;
            return go;
        }

        // ---------- 三态视图切换 ----------

        private void SwitchView(View v)
        {
            view = v;
            if (stateNotAwakened != null) stateNotAwakened.SetActive(v == View.NotAwakened);
            if (stateAwakened != null) stateAwakened.SetActive(v == View.Awakened);
            if (stateResult != null) stateResult.SetActive(v == View.Result);
            if (titleText != null) titleText.text = v == View.Result ? L.T("result_title") : L.T("awaken_title");
        }

        // ---------- 交互回调 ----------

        // 整卡点击（需求 1）与键盘 1/2/3 的统一入口：**只选中 + 弹二次确认**，绝不在这里直接觉醒。
        // 真觉醒落在 ConfirmPoolCardAwaken（由确认浮层【确认觉醒】调起），沿用既有
        // PickCategoryForPool + SoulState.Awaken 后端，零伤害/奖池/成本改动。
        private void OnPoolCardClick(int index)
        {
            if (confirmFlow.IsPending) return;                       // 确认挂起期禁重复挂起
            if (cardSpecs == null || index < 0 || index >= cardSpecs.Length) return;
            var p = Player.m_localPlayer;
            if (p == null) return;

            SoulState s;
            try { s = SoulState.Ensure(p); }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("AwakenPanel pool card soul read failed: " + e.Message);
                return;
            }
            if (s == null) return;
            if (s.IsAwakened)
            {
                // 面板开着时被外部改态（联机同步/控制台）：不弹确认，按最新状态刷新成已觉醒视图
                RefreshNow();
                return;
            }

            var spec = cardSpecs[index];
            SelectCard(index); // 需求 2：选中特效（亮金边框 + 暖亮卡底 + 亮字）
            if (!confirmFlow.RequestConfirm()) return;
            confirmPurpose = ConfirmPurpose.PoolCard;
            pendingCardIndex = index;
            // 需求 3：参数化复用同一份确认浮层（标题/正文/确认钮文案随用途切）
            ShowConfirmOverlay(
                L.T("awaken_confirm_title"),
                L.F("awaken_confirm_body", AwakenConfirmCategoryName(spec)),
                L.T("awaken_confirm_yes"));
        }

        private void OnRerollClick()
        {
            if (confirmFlow.IsPending) return;
            if (!canReroll) return; // 门禁未过（置灰同源）：数字键 4 不弹确认框
            if (!confirmFlow.RequestConfirm()) return;
            confirmPurpose = ConfirmPurpose.Reroll;
            pendingCardIndex = -1;
            // 点【洗练】不直接扣料：先弹居中二次确认（与奖池卡确认共用浮层）。
            // 正文走洗练 v2 字面量（AwakenRerollRules.ConfirmBodyV2，逐项写明新后果；不改 Localization.cs ⇒ 仍 509 键）。
            ShowConfirmOverlay(L.T("reroll_confirm_title"), AwakenRerollRules.ConfirmBodyV2, L.T("reroll_confirm_yes"));
        }

        private void OnConfirmYes()
        {
            if (!confirmFlow.IsPending) return;
            if (confirmPurpose == ConfirmPurpose.PoolCard)
            {
                ConfirmPoolCardAwaken(); // 需求 4/5/8：选中卡那一路
                return;
            }

            var p = Player.m_localPlayer;
            SoulState s = null;
            try { if (p != null) s = SoulState.Ensure(p); }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("AwakenPanel confirm soul read failed: " + e.Message); }

            // 确认瞬间按最新读数重过门禁（材料不足/被规则锁则复位且零消耗）
            bool gate = false;
            if (s != null)
            {
                ReadMaterialsNow();
                bool allowAfterRing = DouluoPlugin.CfgAllowRerollAfterRing != null && DouluoPlugin.CfgAllowRerollAfterRing.Value;
                string reason;
                gate = AwakenRerollRules.CanReroll(true, s.IsReadOnly, s.RingsAbsorbed, allowAfterRing, wood, stone, out reason);
            }

            confirmOverlay.SetActive(false);
            ClearConfirmPurpose();
            if (!confirmFlow.Confirm(gate))
            {
                RefreshNow();
                return;
            }
            confirmFlow.Reset(); // 提交完成（无论成败）回到 Idle，允许下次洗练再请求

            bool ok = s != null && s.Reroll("random"); // 扣料与洗练由 SoulState.Reroll 内部完成（自身再校验一次门禁）
            if (ok) ShowResultCard(s);
            else RefreshNow(); // 失败原因已由 Reroll 内部弹消息
        }

        // 确认浮层【确认觉醒】（需求 4/5/8）：先按最新读数**重检仍处未觉醒态**，再按该卡类别随机觉醒。
        // 已觉醒 / 玩家消失 / 卡片索引失效 → 关浮层 + 状态机复位 + 按最新视图刷新（零消耗、零改动）。
        // 这里是唯一的真实觉醒消费点：后端仍是 PickCategoryForPool + SoulState.Awaken（逐字不改）。
        private void ConfirmPoolCardAwaken()
        {
            int index = pendingCardIndex;
            var p = Player.m_localPlayer;
            SoulState s = null;
            try { if (p != null) s = SoulState.Ensure(p); }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("AwakenPanel card confirm soul read failed: " + e.Message); }

            confirmOverlay.SetActive(false);
            // 需求 8：确认瞬间重读+重过门禁（照 OnConfirmYes 洗练路径的范式）
            if (s == null || s.IsAwakened || cardSpecs == null || index < 0 || index >= cardSpecs.Length)
            {
                confirmFlow.Reset();
                ClearConfirmPurpose();
                RefreshNow();
                return;
            }

            if (!confirmFlow.Confirm(true))
            {
                ClearConfirmPurpose();
                RefreshNow();
                return;
            }
            confirmFlow.Reset(); // 提交完成（无论成败）回到 Idle，允许下次再请求
            ClearConfirmPurpose();

            var spec = cardSpecs[index];
            // 定向卡直传 CategoryArg（兽卡="beast" 纯兽池，器卡="weapon"；随机卡="random" 由 WuhunData.Roll 内部拆权重）
            string category = AwakenRerollRules.AwakenPoolSpecs.PickCategoryForPool(spec, UnityEngine.Random.Range(0, spec.Total));
            WuhunDef def = s.Awaken(category);
            if (def == null)
            {
                // 失败（如只读保护）：Awaken 内部已弹原因，面板按最新状态回落
                RefreshNow();
                return;
            }
            ShowResultCard(s); // 需求 5：觉醒成功后照旧弹结果卡
        }

        private void OnConfirmNo()
        {
            if (!confirmFlow.IsPending) return;
            bool wasPoolCard = confirmPurpose == ConfirmPurpose.PoolCard;
            confirmFlow.Cancel(); // 取消：零消耗，状态复位
            ClearConfirmPurpose();
            confirmOverlay.SetActive(false);
            // 需求 4：取消后**保留该卡选中态**，也不刷新视图——再点同一张卡重弹确认，点别的卡切选中再弹
            if (wasPoolCard) return;
            RefreshNow(); // 洗练确认取消：回到态 2（已觉醒主视图）
        }

        // ---------- 选中态与确认浮层的参数化装配 ----------

        /// <summary>选中第 index 张奖池卡并刷新三卡视觉（-1 = 全部回落到未选中样式）。</summary>
        private void SelectCard(int index)
        {
            selectedCardIndex = index;
            ApplyCardSelection();
        }

        /// <summary>清空选中态（打开/关闭面板时用；取消确认与常规刷新不清，保留选中）。</summary>
        private void ClearCardSelection()
        {
            selectedCardIndex = -1;
            ApplyCardSelection();
        }

        /// <summary>选中特效：选中卡的金边改亮金、卡底改暖亮底、「觉醒」标签改亮字；其余卡回落原色。</summary>
        private void ApplyCardSelection()
        {
            if (cardBgImages == null) return;
            for (int i = 0; i < cardBgImages.Length; i++)
            {
                bool on = i == selectedCardIndex;
                if (cardBorderImages != null && cardBorderImages[i] != null)
                    cardBorderImages[i].color = DdUiKit.K(on ? CardSelectedBorder : DdUiKit.UiReskin.CardBd);
                if (cardBgImages[i] != null)
                    cardBgImages[i].color = DdUiKit.K(on ? CardSelectedBg : DdUiKit.UiReskin.Card);
                if (cardAwakenLabels != null && cardAwakenLabels[i] != null)
                    cardAwakenLabels[i].color = DdUiKit.K(on ? CardSelectedLabel : DdUiKit.UiReskin.Gold);
            }
        }

        /// <summary>
        /// 参数化复用同一份确认浮层（需求 3/6）：标题、正文与【确认】钮文案由调用方给，
        /// 状态机仍是 <see cref="AwakenRerollRules.RerollConfirmFlow"/> 那一台（禁自建第二套状态机）。
        /// </summary>
        private void ShowConfirmOverlay(string title, string body, string yesLabel)
        {
            if (confirmTitleText != null) confirmTitleText.text = title ?? "";
            if (confirmBodyText != null) confirmBodyText.text = body ?? "";
            if (confirmYesLabelText != null) confirmYesLabelText.text = yesLabel ?? "";
            if (confirmOverlay != null) confirmOverlay.SetActive(true);
        }

        /// <summary>本次确认服务哪一路的标记复位（不碰 confirmFlow 本身）。</summary>
        private void ClearConfirmPurpose()
        {
            confirmPurpose = ConfirmPurpose.None;
            pendingCardIndex = -1;
        }

        /// <summary>确认浮层正文里的类别名插值：直接用该卡自己的标题文案（已含池规模，如「定向兽武魂（22 种）」）。</summary>
        private static string AwakenConfirmCategoryName(AwakenRerollRules.AwakenPoolCardSpec spec)
        {
            return spec == null ? "" : L.F(spec.TitleKey, spec.Total);
        }

        private void OnResultOk()
        {
            resultCard = null;
            confirmFlow.Reset();
            SwitchView(View.Awakened);
            RefreshNow();
        }

        private void ShowResultCard(SoulState s)
        {
            resultCard = AwakenRerollRules.AwakenResultCard.Build(s.SoulId, s.SoulCategory, s.ModelTier);
            if (resultCard == null)
            {
                RefreshNow();
                return;
            }
            SwitchView(View.Result);
            resultSoulText.text = L.F("result_soul_line", resultCard.SoulName);
            resultCategoryText.text = L.F("result_category_line", resultCard.CategoryNameZh);
            resultTierText.text = L.F("result_tier_line", resultCard.VisualTierNameZh);
            resultNoteText.text = resultCard.TierNoteZh;
        }

        // ---------- 每帧：离坛/阵亡自动关闭 + 数字快捷键 ----------

        void Update()
        {
            if (!shown) return;

            // 面板内快捷数字键同样要挡打字穿透（聊天/控制台聚焦时不能误触）
            if (DouluoPlugin.IsTyping()) return;

            // 玩家阵亡 / null：立即自动关闭；从祭坛打开时离坛 > 6m 同样自动关闭（纯规则 ShouldAutoClose）。
            // 距离门前置 hasAltarPos：无坐标（控制台/调试路径）本来就不做距离判定。
            // autoCloseDisabled 仅由 dd_awakenpanel 置位，交给纯规则豁免「离坛/无坐标」世界位置门，阵亡仍关。
            var p = Player.m_localPlayer;
            bool isDead = p == null;
            if (!isDead)
            {
                try { isDead = p.IsDead(); }
                catch (Exception e) { DouluoPlugin.Log.LogWarning("AwakenPanel dead check failed: " + e.Message); }
            }
            bool distanceClose = hasAltarPos
                && AwakenRerollRules.ShouldAutoClose(true, DistanceToAltar(p), false, autoCloseDisabled);
            if (isDead || distanceClose)
            {
                Hide();
                return;
            }

            // D-1：快捷键路由下沉 Core 纯规则 AwakenPanelKeyRules.Map（view × confirmPending × key → 动作）。
            // 确认挂起期间不再无条件 return：Map 在 pending 时最高优先只认确认键（5/回车/小键盘回车=确认，
            // 6/退格=取消），因此【确认洗练】/【取消】/【确认收起】均有键盘通道，与鼠标按钮并存。
            var action = AwakenPanelKeyRules.Map(ToRuleView(view), confirmFlow.IsPending, ReadPressedKey());
            if (action == AwakenPanelKeyRules.Action.None) return;
            RunKeyAction(action);
        }

        /// <summary>宿主 View → Core 路由枚举（顺序固定，直接强转，零分支）。</summary>
        private static AwakenPanelKeyRules.View ToRuleView(View v)
        {
            return (AwakenPanelKeyRules.View)(int)v;
        }

        /// <summary>本帧按下的键（FirstKey 白名单；未按任何键返回 None）。</summary>
        private static AwakenPanelKeyRules.Key ReadPressedKey()
        {
            if (Input.GetKeyDown(KeyCode.Alpha1)) return AwakenPanelKeyRules.Key.Alpha1;
            if (Input.GetKeyDown(KeyCode.Alpha2)) return AwakenPanelKeyRules.Key.Alpha2;
            if (Input.GetKeyDown(KeyCode.Alpha3)) return AwakenPanelKeyRules.Key.Alpha3;
            if (Input.GetKeyDown(KeyCode.Alpha4)) return AwakenPanelKeyRules.Key.Alpha4;
            if (Input.GetKeyDown(KeyCode.Alpha5)) return AwakenPanelKeyRules.Key.Alpha5;
            if (Input.GetKeyDown(KeyCode.Alpha6)) return AwakenPanelKeyRules.Key.Alpha6;
            if (Input.GetKeyDown(KeyCode.Return)) return AwakenPanelKeyRules.Key.Return;
            if (Input.GetKeyDown(KeyCode.KeypadEnter)) return AwakenPanelKeyRules.Key.KeypadEnter;
            if (Input.GetKeyDown(KeyCode.Backspace)) return AwakenPanelKeyRules.Key.Backspace;
            return AwakenPanelKeyRules.Key.None;
        }

        /// <summary>动作消费点：与鼠标 onClick 回调同一组方法（零复制实现，两路同效）。</summary>
        private void RunKeyAction(AwakenPanelKeyRules.Action action)
        {
            switch (action)
            {
                case AwakenPanelKeyRules.Action.SelectCard0: OnPoolCardClick(0); break;
                case AwakenPanelKeyRules.Action.SelectCard1: OnPoolCardClick(1); break;
                case AwakenPanelKeyRules.Action.SelectCard2: OnPoolCardClick(2); break;
                case AwakenPanelKeyRules.Action.Reroll: OnRerollClick(); break;
                case AwakenPanelKeyRules.Action.ConfirmYes: OnConfirmYes(); break;
                case AwakenPanelKeyRules.Action.ConfirmNo: OnConfirmNo(); break;
                case AwakenPanelKeyRules.Action.ResultOk: OnResultOk(); break;
            }
        }

        private float DistanceToAltar(Player p)
        {
            if (p == null || !hasAltarPos) return 0f;
            return Vector3.Distance(p.transform.position, altarPos);
        }

        // ---------- 打开 / 关闭（公开签名与 M1 兼容） ----------

        public void Toggle()
        {
            if (!built || canvasGo == null) return;
            if (shown) Hide();
            else Show();
        }

        /// <summary>无祭坛坐标打开（dd_altarcheck / 控制台唤醒兼容入口）：不做离坛距离判定。</summary>
        public void Show()
        {
            if (!built || canvasGo == null) return;
            hasAltarPos = false;
            autoCloseDisabled = false;
            confirmFlow.Reset();
            ClearConfirmPurpose();
            ClearCardSelection();
            if (confirmOverlay != null) confirmOverlay.SetActive(false);
            nextMaterialRead = 0f; // 打开瞬间强制最新材料读数
            shown = true;
            canvasGo.SetActive(true);
            EnsureEventSystem();      // D-2：每次打开复核 EventSystem 可用性（跨世界丢失自愈）
            RaiseSortingAboveInventory(); // D-3：读 InventoryGui 真实层序动态抬升（失败回退 501）
            UiModalStack.Open(ModalId, Hide); // 注册关闭回调：Esc 栈顶仲裁只关本窗
            RefreshNow();
        }

        /// <summary>从祭坛交互打开：携带祭坛世界坐标，离坛 &gt; 6m 自动关闭按此坐标实时判定。</summary>
        public void ShowForAltar(Vector3 position)
        {
            ShowForAltar(position, false);
        }

        /// <summary>
        /// 从祭坛交互打开（带调试开关）：<paramref name="debugAutoCloseDisabled"/>=true 时禁用离坛自动关闭，
        /// 供端内测试在任何位置长时间看面板（阵亡仍关）。正式祭坛路径恒传 false（单参重载）。
        /// </summary>
        public void ShowForAltar(Vector3 position, bool debugAutoCloseDisabled)
        {
            Show();
            altarPos = position;
            hasAltarPos = true;
            autoCloseDisabled = debugAutoCloseDisabled;
        }

        /// <summary>
        /// dd_awakenpanel 调试专用打开：无需祭坛，以玩家当前位置为锚点并禁用离坛自动关闭
        /// （方便尘在任意地点测面板；阵亡、Esc、【关闭】仍正常收窗）。
        /// </summary>
        public void ShowForDebug(Vector3 position)
        {
            ShowForAltar(position, true);
        }

        public void Hide()
        {
            shown = false;
            hasAltarPos = false;
            autoCloseDisabled = false;
            confirmFlow.Reset();
            ClearConfirmPurpose();
            ClearCardSelection();
            if (confirmOverlay != null) confirmOverlay.SetActive(false);
            if (built && canvasGo != null) canvasGo.SetActive(false);
            UiModalStack.Close(ModalId);
        }

        /// <summary>插件每帧调用：仅面板可见时刷新三态内容（二次确认挂起期间冻结主面板刷新）。</summary>
        public void Refresh(SoulState soul)
        {
            if (!built || soul == null || !shown) return;
            if (confirmFlow.IsPending) return;
            RefreshView(soul);
        }

        private void RefreshNow()
        {
            SoulState soul = null;
            try
            {
                var p = Player.m_localPlayer;
                if (p != null) soul = SoulState.Ensure(p);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("AwakenPanel local soul read failed: " + e.Message);
            }
            if (soul != null) RefreshView(soul);
        }

        private void RefreshView(SoulState soul)
        {
            if (soul.IsAwakened)
            {
                if (view != View.Result) SwitchView(View.Awakened);
                if (view == View.Awakened) RefreshAwakenedView(soul);
            }
            else
            {
                confirmFlow.Reset();
                ClearConfirmPurpose();
                if (confirmOverlay != null) confirmOverlay.SetActive(false);
                SwitchView(View.NotAwakened);
            }
        }

        private void RefreshAwakenedView(SoulState soul)
        {
            ReadMaterialsIfDue();

            soulInfoText.text = L.F("awaken_soul_line", soul.SoulName, L.SoulCategoryName(soul.SoulCategory))
                + "\n" + L.F("awaken_mastery_line", soul.Mastery, soul.RingsAbsorbed, SkillSlotRules.MaxSlots);

            var check = AwakenRerollRules.CompareMaterials(wood, stone);
            string mat = L.F("reroll_materials_line", check.Wood, check.Stone);
            if (!check.IsEnough) mat += "　<color=#6E1414>" + check.ShortageTextZh + "</color>";   // B32：木面红改深红
            materialsText.text = mat;
            materialsText.fontStyle = FontStyle.Bold;

            bool allowAfterRing = DouluoPlugin.CfgAllowRerollAfterRing != null && DouluoPlugin.CfgAllowRerollAfterRing.Value;
            string reason;
            bool can = AwakenRerollRules.CanReroll(true, soul.IsReadOnly, soul.RingsAbsorbed, allowAfterRing, wood, stone, out reason);
            canReroll = can;
            // r37 换皮：木纹面板下原硬编码深灰 #8C939B 实测只有 2.7:1，改跟调色板 DimText（夜里木纹被 litpanel 压黑时仍 ≥4.5:1）
            blockedText.text = can ? "" : "<color=#483722>" + reason + "</color>";   // B32：木面次字 = tokens inkDim
            btnReroll.interactable = can; // 不足/被规则锁时按钮置灰，差额与阻塞原因由上方两行明示
        }

        // ---------- 材料实时读数（节流） ----------

        private void ReadMaterialsIfDue()
        {
            if (Time.realtimeSinceStartup < nextMaterialRead) return;
            nextMaterialRead = Time.realtimeSinceStartup + 0.25f;
            ReadMaterialsNow();
        }

        private void ReadMaterialsNow()
        {
            wood = 0;
            stone = 0;
            try
            {
                var p = Player.m_localPlayer;
                var inv = p != null ? p.GetInventory() : null;
                if (inv != null)
                {
                    wood = SoulState.CountPrefab(inv, AwakenRerollRules.RerollWoodPrefab);
                    stone = SoulState.CountPrefab(inv, AwakenRerollRules.RerollStonePrefab);
                }
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Awaken] read materials failed: " + e.Message);
            }
        }

        // ---------- 只读探针入口（dd_panelfocus / dd_panelclick 用；均为纯读取，不触发任何回调） ----------

        /// <summary>面板是否处于打开态（已建 + shown + canvas 激活），未建好返回 false。</summary>
        public bool ProbeShown
        {
            get { return built && shown && canvasGo != null && canvasGo.activeSelf; }
        }

        /// <summary>当前视图名（NotAwakened / Awakened / Result）；未建好返回 "none"。</summary>
        public string ProbeViewName
        {
            get { return built ? view.ToString() : "none"; }
        }

        /// <summary>二次确认是否挂起（只读）。</summary>
        public bool ProbeConfirmPending
        {
            get { return confirmFlow.IsPending; }
        }

        /// <summary>确认遮罩是否可见（只读）。</summary>
        public bool ProbeConfirmOverlayActive
        {
            get { return confirmOverlay != null && confirmOverlay.activeSelf; }
        }

        /// <summary>当前选中的奖池卡索引（-1 = 未选；只读，供 dd_awakenpanel / 端内回归断言选中特效）。</summary>
        public int ProbeSelectedCardIndex
        {
            get { return selectedCardIndex; }
        }

        /// <summary>本次确认浮层服务的用途（none / reroll / poolcard；小写，只读）。</summary>
        public string ProbeConfirmPurposeName
        {
            get
            {
                switch (confirmPurpose)
                {
                    case ConfirmPurpose.Reroll: return "reroll";
                    case ConfirmPurpose.PoolCard: return "poolcard";
                    default: return "none";
                }
            }
        }

        /// <summary>离坛自动关闭是否已被调试开关豁免（只读）。</summary>
        public bool ProbeAutoCloseDisabled
        {
            get { return autoCloseDisabled; }
        }

        // ---------- dd_uiprobe 面板级只读探针（B2；纯读取，绝不触发回调、绝不改状态） ----------

        /// <summary>dd_uiprobe 面板级探针：宿主根节点（画布 GO；未建返回 null）。</summary>
        public GameObject ProbeRoot { get { return canvasGo; } }

        /// <summary>dd_uiprobe 面板级探针：内容是否已构建（构建闩，纯读取）。</summary>
        public bool ProbeBuilt { get { return built; } }

        /// <summary>面板 Canvas（未建好返回 null）。</summary>
        public Canvas ProbeCanvas
        {
            get { return canvasGo != null ? canvasGo.GetComponent<Canvas>() : null; }
        }

        /// <summary>GraphicRaycaster（未建好返回 null）。</summary>
        public UnityEngine.UI.GraphicRaycaster ProbeRaycaster
        {
            get { return canvasGo != null ? canvasGo.GetComponent<UnityEngine.UI.GraphicRaycaster>() : null; }
        }

        /// <summary>按名取按钮（card0/card1/card2/reroll/confirm/cancel/result/close），未知名或未建好返回 null。
        /// 注意：card{i} 自「奖池卡可点化」起返回的是**整张卡的 Button**（挂在卡底 Bg 上），
        /// 不再是卡内右下角的小【觉醒】钮（已移除）。</summary>
        public Button ProbeButton(string name)
        {
            if (!built || name == null) return null;
            switch (name)
            {
                case "card0": return CardButtonAt(0);
                case "card1": return CardButtonAt(1);
                case "card2": return CardButtonAt(2);
                case "reroll": return btnReroll;
                case "confirm": return btnConfirmYes;
                case "cancel": return btnConfirmNo;
                case "result": return btnResultOk;
                case "close": return btnClose;
                default: return null;
            }
        }

        private Button CardButtonAt(int index)
        {
            if (cardButtons == null || index < 0 || index >= cardButtons.Length) return null;
            return cardButtons[index];
        }

        void OnDestroy()
        {
            UiModalStack.Close(ModalId);
            if (Instance == this) Instance = null;
        }

        // ---------- dd_uiprobe 波 2 元素级访问器（追加于类尾，避免历史锚漂移） ----------

        /// <summary>dd_uiprobe 元素访问器：awaken 6 键（波 2，规格 §2.4-8）：close / reroll / result /
        /// confirm.yes / confirm.no / card{i}。固定键与族键全部**转调**既有 ProbeButton 8 键先例（零新载体、
        /// 零重复 switch）；族键索引解析一律走 Core UiProbeCatalog.TryParseElementKey 单一源（宿主不二次解析）。
        /// 未知 key 返回 null；未建时 ProbeButton 内置 built 闩返回 null；返回**原始 Button 引用**（伪 null 原样返回，不归一）。
        /// 纯读取：绝不触发回调、绝不 SetActive、绝不改 interactable、不扫树/不反射/不缓存。</summary>
        public Button ProbeElement(string key)
        {
            string family;
            int index;
            bool indexed;
            if (UiProbeCatalog.TryParseElementKey(key, out family, out index, out indexed) && indexed)
            {
                return family == "awaken.card" ? ProbeButton("card" + index) : null;
            }
            switch (key)
            {
                case "awaken.close": return ProbeButton("close");
                case "awaken.reroll": return ProbeButton("reroll");
                case "awaken.result": return ProbeButton("result");
                case "awaken.confirm.yes": return ProbeButton("confirm");
                case "awaken.confirm.no": return ProbeButton("cancel");
                default: return null;
            }
        }
    }
}
