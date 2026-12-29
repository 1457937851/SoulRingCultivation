using System;
using System.Collections.Generic;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace DouluoDalu
{
    // 单 C3：精调（= 魂力投入）面板 —— 屏幕居中暗底金边模态窗，规范接入 UiModalStack（ADR-0006）。
    //
    // 两段口径（2026-12-07 修订）：投入拆成「伤害段 / CD 段」，两行各一组步进键，玩家自己分配；
    //   伤害段：上限 = 追平高环 ∩ 魂力上限，每点 +0.5% 伤害；
    //   CD 段：上限 50 点（−1%/点，50 点 = 减半即地板），再投无收益。
    //
    // 效果段按类型显示（P1，2026-12-07 尘拍板）：「伤害段」在位移技上放大**距离**、在治疗技上放大**治疗量**，
    //   因此该行段名/读数按 Core TuneInvestmentRules.ClassifyForTune 的类型分支显示；
    //   未支持类型（增益/减益/功能等）**整行不渲染**，只留 CD 段 + 灰字提示「仅可调 CD」。
    //
    // 分层纪律（本文件是**纯展示层**，三条硬约束）：
    //   ① 一切数值（上限 / 倍率 / CD 秒数 / 单发消耗 / 环位名 / 条件）都转调 Core 的 TuneInvestmentRules 与宿主的
    //      TuneInvestmentRuntime，本文件不写第二份公式（不出现 ×0.005 / ×0.01 / Math.Min 之类的规则常量）；
    //   ② 一切写入只经 TuneInvestmentRuntime.TrySetDamage / TrySetCooldown / TryReset（内含「已学/可精调/三门槛/钳制/落盘」全链），
    //      本文件绝不直接摸 soul.TuneTable；
    //   ③ 条件不满足时面板照常打开（让玩家看到原因），只把 8 枚步进键与【全部归零】灰显成只读。
    //
    // 布局（参照 AwakenPanel 的居中骨架：Backdrop → NewCenteredPanel → NewText/NewButton，
    // 因其内容更长而按「一技四行」放大，数值依据写在尺寸常量旁注释里）：
    //   顶部固定：标题 / 一行状态（魂力上限 · 已投入 · 契合度）/ 门禁行（满足=绿字，不满足=红字主句+原因）
    //   中部滚动：每个可精调已学主动技一个块（四行）——
    //             ① 技能名（槽 3）
    //             ② 效果段 [−10][−1] 60 [+1][+10]   按类型显示：伤害 ⇒ 1.29倍 / 距离 ⇒ +30%（基础 12 米 → 15.6 米）/
    //                治疗量 ⇒ +30%（基础 45 → 58.5）；未支持类型整行不渲染（位置改显灰字提示）
    //             ③ CD   [−10][−1] 40 [+1][+10]   5.0秒(0.50倍)
    //             ④ 消耗 78 · 允许投入上限 58/当前魂力上限 327 · 10万年魂环
    //             ⑤ （可缺省）该行上一次写入失败的人话原因（红字，成功即清空）
    //   底部固定：【全部归零】（居中二次确认）+【关闭】+ 提示行（上次操作结果，或静态规则说明）
    //
    // Esc 由 UiModalStack 中央仲裁（Show 时 Open(ModalId, Hide) 注册本窗关闭回调）；
    // 面板内**不自建** Esc 轮询，也不抢栈顶（AwakenPanel 同款契约）。
    public class TunePanel : MonoBehaviour
    {
        public const string ModalId = UiModalIds.TunePanel;
        public static TunePanel Instance;

        // ---------------- 入口按钮（角色页技能子页签右上角第 5 颗；排在「成长路线」左侧） ----------------

        private static Button s_entryBtn;

        /// <summary>在技能子页签右上角挂「魂力投入」入口（与工坊/演出精调/管理/成长路线并排，排在成长路线左侧；幂等）。</summary>
        public static void BuildEntry(RectTransform skillsView)
        {
            if (skillsView == null) return;
            var existing = skillsView.Find("TuneEntry");
            if (existing != null) UnityEngine.Object.Destroy(existing.gameObject);

            // 入口 x 由 EntryButtonStrip 从右到左紧挨排布（Relayout 动态写 anchoredPosition.x；原固定锚点 w-440 与 float w 计算已移除）。
            var btn = DdUiKit.NativeTab(skillsView, "TuneEntry", "魂力投入",
                new Vector2(0f, 6f), new Vector2(84f, 24f), 11, out TMP_Text _,
                DdUiKit.UiSkinPalette.Legacy);
            if (btn == null) return;
            btn.navigation = new Navigation { mode = Navigation.Mode.None };
            btn.onClick.AddListener(Open);
            s_entryBtn = btn;
            EntryButtonStrip.Register((RectTransform)btn.transform, 84f, () => true);
        }

        private static void Open()
        {
            if (Instance == null)
            {
                var go = new GameObject("DouluoDalu_TuneHost");
                UnityEngine.Object.DontDestroyOnLoad(go);
                go.AddComponent<TunePanel>();
            }
            if (Instance != null) Instance.Show();
        }

        // ---------------- 布局常量 ----------------
        // 依据 AwakenPanel：面板 760×620 / 标题 y=-14 高 40 / 底部按钮距底 25 起 / 遮罩 alpha 0.55。
        // 本面板一技四行（最多 9 个主动技），故纵向 620→700、横向 760→960：
        //   顶部固定区占 136（标题 54 + 状态 30 + 门禁 42 + 间隙 10）；
        //   中部滚动区 458 高 ⇒ 一屏约 3.1 块（块高 138 + 间距 6），9 技可滚；
        //   底部固定区占 106（按钮 18..62 + 两行提示 66..98）。
        private const float PanelW = 960f;
        private const float PanelH = 700f;
        // 一块 = 四行主文字（名 24 + 伤害 30 + CD 30 + 消耗 30）+ 一行可缺省的错误红字 + 上下内边距
        // 纵向占位核算：名 −6..−30 / 伤害 −32..−58 / CD −62..−88 / 消耗 −92..−114 / 原因 −116..−134 ⇒ 块高 138 不溢流且不压行
        private const float RowH = 138f;
        // 块内三行基线（相对块顶部）：伤害 −32 / CD −62（名 −6 / 消耗 −92 / 原因 −116）
        private const float DamageLineY = -32f;
        private const float CooldownLineY = -62f;
        // 步进区横向：标签 14..58 · [−10] 62..108 · [−1] 112..152 · 数值 158..214 · [+1] 214..254 · [+10] 258..304 · 读数 314..
        private const float StepValueX = 158f;
        private const float StepStatsX = 314f;
        // 行宽 = 滚动区 896 − 滚动条位 14（DdUiKit.ScrollbarWidth 10 + 间隙 4）− content 左右内边距 2×8
        private const float RowW = 866f;
        private const float ScrollH = 458f;
        private const float ScrollTop = -130f;
        // 每帧刷新的读档节流：面板内容依赖魂力/契合度/战斗状态/被动账本，0.2s 一拍足够（AwakenPanel 材料读数同款节流）
        private const float RefreshInterval = 0.2f;

        private GameObject canvasGo;
        private RectTransform panel;
        private Text statusText;
        private Text gateText;
        private Text footerText;
        private RectTransform content;
        private Button btnResetAll;
        private Button btnClose;
        private Button btnCloseBottom;   // B32：底部主按钮「关闭」（标题条右端另有 64×28 关闭）

        // 居中二次确认（【全部归零】之上弹一层，与 AwakenPanel 的洗练确认同构）
        private GameObject confirmOverlay;
        private Text confirmBodyText;

        // 行内规则说明的单行文本（数字全部从 Core 常量拼出来，禁在 UI 里再抄一份 0.5% / 1% 字面量）
        private string ruleHint = "";

        /// <summary>
        /// 门禁主句（用户指定文案，逐字不改）。条件不满足时显示这句；具体缺哪项拼在后面（· 原因）。
        /// 为什么主句固定：玩家看到的第一行必须是「怎样才能调」，细节原因只做补充。
        /// </summary>
        public const string GateMainText = "需要处于休息状态(脱战+休息中+契合度100%)";

        /// <summary>
        /// 未支持类型（增益/减益/功能等）效果段的提示（用户口径：效果段暂不生效，仅可调 CD）。
        /// 与效果段整行互斥显示（那个位置不渲染步进键，只渲染这句话）。
        /// </summary>
        public const string UnsupportedHintText = "本技能暂不支持效果强化（仅可调 CD）";

        // 一块 = 一个可精调的已学主动技（四行）；文本/按钮引用缓存后原地改字（不重建 GameObject）
        private sealed class Row
        {
            public LearnedSkill Skill;
            public GameObject Root;
            public Text NameText;
            // 两段各一套：数值文本 + 倍率/秒数文本
            public Text DamageValueText;
            public Text DamageStatsText;
            public Text CooldownValueText;
            public Text CooldownStatsText;
            public Text CostText;
            public Text NoteText;
            // 效果段那一行的全部节点（段名 + 四枚步进键 + 数值 + 读数）：未支持类型整行停活（不渲染）
            public readonly List<GameObject> EffectNodes = new List<GameObject>();
            /// <summary>效果段的段名词（伤害 / 距离 / 治疗量，文本由 Core 给）。</summary>
            public Text EffectLabelText;
            /// <summary>未支持类型的灰字提示（与效果段整行互斥显示）。</summary>
            public Text EffectHintText;
            // 步进键顺序与界面上从左到右一致：−10 / −1 / +1 / +10（伤害段、CD 段各一组）
            public Button BtnDamageMinus10;
            public Button BtnDamageMinus1;
            public Button BtnDamagePlus1;
            public Button BtnDamagePlus10;
            public Button BtnCooldownMinus10;
            public Button BtnCooldownMinus1;
            public Button BtnCooldownPlus1;
            public Button BtnCooldownPlus10;
        }

        private readonly List<Row> rows = new List<Row>();
        // null 而非 ""：首次刷新必须无条件建行（否则「零可精调技」时空态提示永远不会出现）
        private string rowSignature;

        private bool built;
        private bool shown;
        private bool canModify;
        private float nextRefreshAt;
        // 底部提示行的临时结果（成功操作后的摘要；空 = 显示静态规则说明）
        private string notice = "";

        void Awake()
        {
            Instance = this;
            try { Build(); }
            catch (Exception e) { DouluoPlugin.Log.LogError("[Tune] 面板构建失败：" + e); }
        }

        // ---------------------------------------------------------------- 构建

        private void Build()
        {
            DdUiKit.GetFont(); // 字体统一走 DdUiKit（NewText 内部也会兜底）

            canvasGo = new GameObject("DouluoDalu_Tune");
            canvasGo.transform.SetParent(transform, false);

            var canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 501;

            var scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;

            // 按钮需要射线检测与 EventSystem（构建期先兜底一次；Show 时再按真实状态复核）
            canvasGo.AddComponent<GraphicRaycaster>();
            EnsureEventSystem();

            // 全屏遮罩：压暗背景并阻断点击穿透（AwakenPanel 同款 alpha 0.55）
            DdUiKit.NewBackdrop(canvasGo.transform, "Backdrop", new Color(0f, 0f, 0f, 0.55f), true);

            panel = DdUiKit.NewWoodCenteredPanel(canvasGo.transform, "Panel", new Vector2(PanelW, PanelH), 6f, 4f);   // B32：平涂 wood + woodDk 边（工厂口径）

            // B32：统一标题条（tokens §2/§3：card 底 + cardBd 2px 金边 + 金标题 20 粗左对齐，中线 27）
            // 标题从「居中木面硬编码橙 (1f,0.72f,0.32f)（木纹上 1.7:1）」换成标题条内左对齐金字。
            Text titleText;
            DdUiKit.NewTitleBar(panel, PanelW, "精调 · 魂力投入", out titleText);

            // B32：标题条右端「关闭」（64×28，右内距 12 → 右缘 = PanelW-22；与条内控件同中线 27）
            btnClose = DdUiKit.NewGlassButton(panel, "BtnClose", new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(1f, 1f),
                new Vector2(-22f, -13f), new Vector2(64f, 28f), "关闭", 12, false);
            btnClose.onClick.AddListener(Hide);
            DdUiKit.PaintSecondaryButton(btnClose);

            // 状态行 / 门禁行：B32 浅底（木面）字改深墨（tokens §1.2 ink）；门禁绿/红改浅底可读档
            statusText = DdUiKit.NewText(panel, "Status", new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -52f), new Vector2(900f, 26f), 15, DdUiKit.UiReskin.Ink,
                TextAnchor.MiddleCenter, HorizontalWrapMode.Overflow, VerticalWrapMode.Overflow, false);
            statusText.text = "—";

            gateText = DdUiKit.NewText(panel, "Gate", new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -82f), new Vector2(900f, 40f), 13, DdUiKit.UiReskin.Ink,
                TextAnchor.MiddleCenter, HorizontalWrapMode.Wrap, VerticalWrapMode.Overflow, false);

            // B32：滚动区底透明（行本身是深卡片，卡片间露出木面，与样图一致）
            content = DdUiKit.NewVerticalScrollView(panel, "List",
                new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, ScrollTop), new Vector2(896f, ScrollH), 6f, 8f, new Color(0f, 0f, 0f, 0f)).content;

            // B32：底部两钮 = 全部归零（次按钮 btnDark+gold）/ 关闭（主按钮 btnPri+gold 2px+white 粗）
            btnResetAll = DdUiKit.NewGlassButton(panel, "BtnResetAll", new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
                new Vector2(0.5f, 0f), new Vector2(-118f, 18f), new Vector2(210f, 44f), "全部归零", 16, false);
            btnResetAll.onClick.AddListener(OnResetAllClick);
            DdUiKit.PaintSecondaryButton(btnResetAll);

            btnCloseBottom = DdUiKit.NewGlassButton(panel, "BtnCloseBottom", new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
                new Vector2(0.5f, 0f), new Vector2(118f, 18f), new Vector2(210f, 44f), "关闭", 16, false);
            btnCloseBottom.onClick.AddListener(Hide);
            DdUiKit.PaintPrimaryButton(btnCloseBottom);

            // 底部提示行：两行（第 1 行 = 效果段类型口径；第 2 行 = 两段兑换与消耗口径）；B32 木面 → inkDim
            footerText = DdUiKit.NewText(panel, "Footer", new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
                new Vector2(0f, 66f), new Vector2(900f, 32f), 12, DdUiKit.UiReskin.InkDim,
                TextAnchor.MiddleCenter, HorizontalWrapMode.Wrap, VerticalWrapMode.Overflow, false);

            BuildConfirmOverlay();

            ruleHint = BuildRuleHint();
            built = true;
            canvasGo.SetActive(false);
        }

        /// <summary>
        /// 规则说明（两行，两段口径 + 效果段类型口径）：数字全部从 Core 常量拼出来（禁在 UI 里再抄一份 0.5% / 1% 字面量），
        /// 类型口径也由 Core 的段名单源拼出（伤害 / 距离 / 治疗量，不在 UI 里另写一套）。
        /// 为何不放悬停 tooltip：全仓 `AddComponent&lt;DdHoverAdapter&gt;()` 恰 1 处是既有源码锁的硬约束
        /// （唯一 mount 点 = DdUiKit.NativeSlot.Create），面板里再挂一个会直接撞锁；故走固定提示行。
        /// </summary>
        private static string BuildRuleHint()
        {
            string dmg = (TuneInvestmentRules.DamagePerSpirit * 100f).ToString("0.##", CultureInfo.InvariantCulture);
            string cd = (TuneInvestmentRules.CooldownPerSpirit * 100f).ToString("0.##", CultureInfo.InvariantCulture);
            string maxCd = TuneInvestmentRules.MaxCooldownInvestment.ToString(CultureInfo.InvariantCulture);
            return "效果段：" + TuneInvestmentRules.KindLabel(TuneSkillKind.Damage) + "技="
                    + TuneInvestmentRules.EffectSegmentLabel(TuneSkillKind.Damage) + " · "
                    + TuneInvestmentRules.KindLabel(TuneSkillKind.Displacement) + "技="
                    + TuneInvestmentRules.EffectSegmentLabel(TuneSkillKind.Displacement) + " · "
                    + TuneInvestmentRules.KindLabel(TuneSkillKind.Heal) + "技="
                    + TuneInvestmentRules.EffectSegmentLabel(TuneSkillKind.Heal)
                    + "（" + TuneInvestmentRules.KindLabel(TuneSkillKind.Unsupported) + "技能效果段不生效，仅可调 CD）\n"
                + "伤害 +" + dmg + "%/点（上限=追平） · CD −" + cd + "%/点（上限 " + maxCd + " 点=减半）"
                + " · 单发魂力 = 基础 + 两段之和";
        }

        private void BuildConfirmOverlay()
        {
            confirmOverlay = new GameObject("ConfirmOverlay", typeof(RectTransform));
            var rt = (RectTransform)confirmOverlay.transform;
            rt.SetParent(canvasGo.transform, false);
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            rt.SetAsLastSibling();

            DdUiKit.NewBackdrop(confirmOverlay.transform, "ConfirmBackdrop", new Color(0f, 0f, 0f, 0.82f), true);

            var box = DdUiKit.NewWoodCenteredPanel(confirmOverlay.transform, "ConfirmBox", new Vector2(600f, 280f), 5f, 4f);   // r23
            // B32：弹窗盒皮肤（tokens §3：card 底 + cardBd 2px 金边；实色不再需要 0.98 alpha 补丁）
            DdUiKit.PaintDialogBox(box);

            Text confirmTitle = DdUiKit.NewText(box, "Title", new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -16f), new Vector2(540f, 34f), 20, DdUiKit.UiReskin.Gold,
                TextAnchor.MiddleCenter, HorizontalWrapMode.Overflow, VerticalWrapMode.Overflow, false);
            confirmTitle.text = "确认全部归零";
            confirmTitle.fontStyle = FontStyle.Bold;

            confirmBodyText = DdUiKit.NewText(box, "Body", new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -56f), new Vector2(540f, 84f), 15, DdUiKit.UiReskin.SubWarm,
                TextAnchor.UpperCenter, HorizontalWrapMode.Wrap, VerticalWrapMode.Overflow, false);

            Button btnConfirmYes = DdUiKit.NewGlassButton(box, "BtnConfirmYes", new Vector2(-120f, -70f), new Vector2(200f, 44f),
                "确认归零", 16, true);
            btnConfirmYes.onClick.AddListener(OnConfirmResetAll);
            DdUiKit.PaintPrimaryButton(btnConfirmYes);

            Button btnConfirmNo = DdUiKit.NewGlassButton(box, "BtnConfirmNo", new Vector2(120f, -70f), new Vector2(200f, 44f),
                "取消", 16, false);
            btnConfirmNo.onClick.AddListener(OnCancelResetAll);
            DdUiKit.PaintSecondaryButton(btnConfirmNo);

            confirmOverlay.SetActive(false);
        }

        // ---------------- EventSystem 可用性复核（AwakenPanel D-2 同款：跨世界原版重建 EventSystem 会丢输入） ----------------

        private void EnsureEventSystem()
        {
            try
            {
                var es = UnityEngine.EventSystems.EventSystem.current;
                if (es == null) { CreateEventSystem(); return; }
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
                    // 补模块前必须查重：已有模块但暂不可用（宿主失活）时不补第二个，否则恢复后双派发
                    if (modules.Length == 0) es.gameObject.AddComponent<UnityEngine.EventSystems.StandaloneInputModule>();
                    else DouluoPlugin.Log.LogWarning("[Tune] EnsureEventSystem：已有输入模块但均不可用（"
                        + modules.Length + " 个），不补建以防双派发");
                }
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Tune] EnsureEventSystem 失败：" + e.Message);
            }
        }

        private static void CreateEventSystem()
        {
            var es = new GameObject("DouluoDalu_EventSystem");
            es.AddComponent<UnityEngine.EventSystems.EventSystem>();
            es.AddComponent<UnityEngine.EventSystems.StandaloneInputModule>();
            UnityEngine.Object.DontDestroyOnLoad(es);
        }

        // ---------------- 层序抬升（AwakenPanel D-3 同款：读 InventoryGui 真实层序，失败回退 501） ----------------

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
                DouluoPlugin.Log.LogWarning("[Tune] InventoryGui canvas 解析失败：" + e.Message);
            }

            if (guiCanvas == null)
            {
                if (canvas.sortingOrder != 501) canvas.sortingOrder = 501; // InventoryGui 未就绪：回退原有层序
                return;
            }

            int target = PhantomChoiceSorting.Raise(guiCanvas.sortingOrder, PhantomChoiceSorting.Margin, 501);
            if (canvas.sortingOrder != target) canvas.sortingOrder = target;
        }

        // ---------------------------------------------------------------- 打开 / 关闭

        public void Toggle()
        {
            if (!built || canvasGo == null) return;
            if (shown) Hide();
            else Show();
        }

        public void Show()
        {
            if (!built || canvasGo == null) return;
            notice = "";
            if (confirmOverlay != null) confirmOverlay.SetActive(false);
            shown = true;
            canvasGo.SetActive(true);
            EnsureEventSystem();
            RaiseSortingAboveInventory();
            UiModalStack.Open(ModalId, Hide); // 注册关闭回调：Esc 栈顶仲裁只关本窗
            nextRefreshAt = 0f;               // 打开瞬间强制一次最新读数 + 建行
            RefreshAll();
        }

        public void Hide()
        {
            shown = false;
            notice = "";
            if (confirmOverlay != null) confirmOverlay.SetActive(false);
            if (built && canvasGo != null) canvasGo.SetActive(false);
            UiModalStack.Close(ModalId);
        }

        void OnDestroy()
        {
            UiModalStack.Close(ModalId);
            if (Instance == this) Instance = null;
        }

        // ---------------------------------------------------------------- 每帧：阵亡自动关闭 + 节流刷新

        void Update()
        {
            if (!shown) return;

            // 玩家阵亡 / 离场：立即自动关闭（面板不能留在尸体或读条画面上；AwakenPanel 同口径）
            var p = Player.m_localPlayer;
            bool dead = p == null;
            if (!dead)
            {
                try { dead = p.IsDead(); }
                catch (Exception e) { DouluoPlugin.Log.LogWarning("[Tune] 死亡检测失败：" + e.Message); }
            }
            if (dead) { Hide(); return; }

            if (Time.realtimeSinceStartup < nextRefreshAt) return;
            nextRefreshAt = Time.realtimeSinceStartup + RefreshInterval;
            RefreshAll();
        }

        // ---------------------------------------------------------------- 刷新（纯读）

        private static List<LearnedSkill> TunableSkills(SoulState soul)
        {
            var result = new List<LearnedSkill>();
            if (soul == null) return result;
            var learned = SkillSystem.ParseLearned(soul.LearnedSkills);
            for (int i = 0; i < learned.Count; i++)
            {
                // 只看「可精调」：被动与真身由 TuneInvestmentRuntime.IsTunable 单源判定（UI 不自己认 Type）
                if (TuneInvestmentRuntime.IsTunable(learned[i])) result.Add(learned[i]);
            }
            // 按槽位排序（同槽再按获得顺序），让面板顺序与 HUD 技能栏一致
            result.Sort(delegate (LearnedSkill a, LearnedSkill b)
            {
                if (a.Slot != b.Slot) return a.Slot.CompareTo(b.Slot);
                return a.Order.CompareTo(b.Order);
            });
            return result;
        }

        private static string SignatureOf(List<LearnedSkill> skills)
        {
            if (skills == null || skills.Count == 0) return "";
            string s = "";
            for (int i = 0; i < skills.Count; i++) s += skills[i].SkillId + ",";
            return s;
        }

        private void RefreshAll()
        {
            if (!built) return;

            var player = Player.m_localPlayer;
            SoulState soul = null;
            try
            {
                if (player != null) soul = SoulState.Ensure(player);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Tune] 读取魂力状态失败：" + e.Message);
            }

            if (soul == null)
            {
                statusText.text = "—";
                gateText.text = "<color=#6E1414>不在世界中，无法读取魂力状态</color>";   // B32：木面红字改深红（对比 5.05:1）
                canModify = false;
                SetResetAllEnabled(false);
                return;
            }

            var skills = TunableSkills(soul);
            string signature = SignatureOf(skills);
            if (!string.Equals(signature, rowSignature, StringComparison.Ordinal))
            {
                RebuildRows(skills);
                rowSignature = signature;
            }

            string reason;
            canModify = TuneInvestmentRuntime.CanModify(soul, player, out reason);

            int total = 0;
            for (int i = 0; i < skills.Count; i++) total += TuneInvestmentRuntime.TotalInvestmentOf(soul, skills[i]);

            statusText.text = "魂力上限 " + Fmt1(soul.SpiritMax)
                + " · 已投入 " + total.ToString(CultureInfo.InvariantCulture)
                + " · 契合度 " + Fmt1(soul.Mastery) + "%";

            if (canModify)
            {
                gateText.text = "<color=#063418>可调整（脱战 · 休息中 · 契合度 "
                    + Fmt1(TuneInvestmentRules.FullMastery) + "%）</color>";   // B32：木面绿字 = tokens greenLt
            }
            else
            {
                // 主句固定为用户指定文案，具体缺哪项拼在后面（原因原文来自 TuneInvestmentRuntime.CanModify，不另拼）
                gateText.text = "<color=#6E1414>" + GateMainText
                    + (string.IsNullOrEmpty(reason) ? "" : " · " + reason) + "</color>";
            }

            for (int i = 0; i < rows.Count; i++) ApplyRow(rows[i], soul, canModify);

            SetResetAllEnabled(canModify && total > 0);
            footerText.text = notice.Length > 0 ? notice : ruleHint;
        }

        private void ApplyRow(Row row, SoulState soul, bool can)
        {
            if (row == null || row.Skill == null) return;
            LearnedSkill skill = row.Skill;

            // 全部读数转调运行时单口（禁在 UI 里重算倍率 / 秒数 / 消耗 / 上限）
            TuneEntry entry = TuneInvestmentRuntime.EntryOf(soul, skill);
            int maxDamage = TuneInvestmentRuntime.MaxDamageInvestable(soul, skill);
            int maxCooldown = TuneInvestmentRuntime.MaxCooldownInvestable(soul, skill);
            int year = TuneInvestmentRuntime.RingYearOf(soul, skill);

            row.NameText.text = skill.DisplayName + "（槽 " + skill.Slot.ToString(CultureInfo.InvariantCulture) + "）";

            // 效果段按技能类型显示（类型单源 = TuneInvestmentRuntime.KindOf → Core.ClassifyForTune）：
            // 伤害 ⇒ 伤害倍数 / 位移 ⇒ 距离 + 基础→精调后米数 / 治疗 ⇒ 治疗量 + 基础→精调后数值；
            // 未支持 ⇒ 整行节点停活（不渲染），原位置改显灰字提示（效果段不生效、仍可调 CD）。
            TuneSkillKind kind = TuneInvestmentRuntime.KindOf(skill);
            bool showEffect = TuneInvestmentRules.HasEffectSegment(kind);
            for (int i = 0; i < row.EffectNodes.Count; i++)
            {
                GameObject node = row.EffectNodes[i];
                if (node != null) node.SetActive(showEffect);
            }
            if (row.EffectHintText != null) row.EffectHintText.gameObject.SetActive(!showEffect);
            if (row.EffectLabelText != null) row.EffectLabelText.text = TuneInvestmentRules.EffectSegmentLabel(kind);

            row.DamageValueText.text = entry.Damage.ToString(CultureInfo.InvariantCulture);
            row.DamageStatsText.text = FormatEffectStats(soul, skill, kind);

            row.CooldownValueText.text = entry.Cooldown.ToString(CultureInfo.InvariantCulture);
            row.CooldownStatsText.text = FormatCooldownStats(soul, skill);

            float baseCost;
            string costText = TryBaseSpiritCost(skill, out baseCost)
                ? Fmt1(TuneInvestmentRuntime.CostOf(soul, skill, baseCost))
                : "—";
            row.CostText.text = "消耗 " + costText
                + (showEffect
                    ? " · 允许投入上限 " + maxDamage.ToString(CultureInfo.InvariantCulture)
                        + "/当前魂力上限 " + Fmt1(soul.SpiritMax)
                    : " · 效果段不可调（CD 段上限 " + maxCooldown.ToString(CultureInfo.InvariantCulture) + "）")
                + " · " + TuneInvestmentRules.RingLabel(year);

            bool rowWritable = can && maxDamage > 0;
            row.BtnDamageMinus10.interactable = can && entry.Damage > 0;
            row.BtnDamageMinus1.interactable = can && entry.Damage > 0;
            row.BtnDamagePlus1.interactable = rowWritable && entry.Damage < maxDamage;
            row.BtnDamagePlus10.interactable = rowWritable && entry.Damage < maxDamage;
            // CD 段与伤害段的上限彼此独立（CD 段固定 50，不受追平/魂力钳制）
            row.BtnCooldownMinus10.interactable = can && entry.Cooldown > 0;
            row.BtnCooldownMinus1.interactable = can && entry.Cooldown > 0;
            row.BtnCooldownPlus1.interactable = can && entry.Cooldown < maxCooldown;
            row.BtnCooldownPlus10.interactable = can && entry.Cooldown < maxCooldown;
            PaintStepLabel(row.BtnDamageMinus10);
            PaintStepLabel(row.BtnDamageMinus1);
            PaintStepLabel(row.BtnDamagePlus1);
            PaintStepLabel(row.BtnDamagePlus10);
            PaintStepLabel(row.BtnCooldownMinus10);
            PaintStepLabel(row.BtnCooldownMinus1);
            PaintStepLabel(row.BtnCooldownPlus1);
            PaintStepLabel(row.BtnCooldownPlus10);
        }

        /// <summary>
        /// 效果段的读数（三型三口径，全部转调 Core / 运行时单口，UI 不乘任何东西）：
        ///   伤害 ⇒ `1.30倍`（既有显示）；
        ///   位移 ⇒ `+30%（基础 12 米 → 15.6 米）`（两数都来自 TryDashDistancePreview，含 6 米地板）；
        ///   治疗 ⇒ `+30%（基础 45 → 58.5）`（两数都来自 TryHealAmountPreview）。
        /// 取不到基础值时只显示百分比（与 CD 行「取不到基础 CD 就只显示倍率」同一条纪律：绝不猜数）。
        /// </summary>
        private static string FormatEffectStats(SoulState soul, LearnedSkill skill, TuneSkillKind kind)
        {
            float multiplier = TuneInvestmentRuntime.DamageMultiplier(soul, skill);
            string percent = TuneInvestmentRules.PercentDeltaText(multiplier);

            if (kind == TuneSkillKind.Displacement)
            {
                float beforeMeters;
                float afterMeters;
                if (!TuneInvestmentRuntime.TryDashDistancePreview(soul, skill, out beforeMeters, out afterMeters)) return percent;
                return percent + "（基础 " + Fmt1(beforeMeters) + " 米 → " + Fmt1(afterMeters) + " 米）";
            }

            if (kind == TuneSkillKind.Heal)
            {
                float beforeAmount;
                float afterAmount;
                if (!TuneInvestmentRuntime.TryHealAmountPreview(soul, skill, out beforeAmount, out afterAmount)) return percent;
                return percent + "（基础 " + Fmt1(beforeAmount) + " → " + Fmt1(afterAmount) + "）";
            }

            return multiplier.ToString("0.00", CultureInfo.InvariantCulture) + "倍";
        }

        /// <summary>CD 段显示「5.0秒(0.50倍)」；取不到基础 CD 就只显示倍率（绝不猜一个秒数）。</summary>
        private static string FormatCooldownStats(SoulState soul, LearnedSkill skill)
        {
            float multiplier = TuneInvestmentRuntime.CooldownMultiplier(soul, skill);
            string ratio = "(" + multiplier.ToString("0.00", CultureInfo.InvariantCulture) + "倍)";
            float baseCd;
            if (!TryBaseCooldown(skill, out baseCd)) return ratio;
            float seconds = TuneInvestmentRuntime.CooldownSecondsOf(soul, skill, baseCd);
            return seconds.ToString("0.0", CultureInfo.InvariantCulture) + "秒" + ratio;
        }

        /// <summary>技能基础 CD 秒数（来自执行计划；取不到就只显示倍率，绝不在 UI 里猜一个数）。</summary>
        private static bool TryBaseCooldown(LearnedSkill skill, out float cooldown)
        {
            cooldown = 0f;
            SkillPrimitivePlan plan;
            if (!SkillPrimitiveRunner.TryGetPlan(skill, out plan) || plan == null) return false;
            cooldown = plan.Cd;
            return true;
        }

        /// <summary>技能基础魂力消耗（来自执行计划；取不到就显示「—」，绝不在 UI 里猜一个数）。</summary>
        private static bool TryBaseSpiritCost(LearnedSkill skill, out float cost)
        {
            cost = 0f;
            SkillPrimitivePlan plan;
            if (!SkillPrimitiveRunner.TryGetPlan(skill, out plan) || plan == null) return false;
            cost = plan.SpiritCost;
            return true;
        }

        private static void PaintStepLabel(Button btn)
        {
            if (btn == null) return;
            // B32：NewGlassButton 的标签是 TMP（Label 在 root 下，GlassButtonLabel 单源取），
            // 旧 GetComponentInChildren<Text> 恒 null ⇒ 步进钮可点/置灰字色以前没生效。
            TMP_Text tmp = DdUiKit.GlassButtonLabel(btn);
            if (tmp != null)
            {
                tmp.color = DdUiKit.K(btn.interactable ? DdUiKit.UiReskin.Gold : DdUiKit.UiReskin.GoldDim);
                return;
            }
            var label = btn.GetComponentInChildren<Text>();
            if (label == null) return;
            label.color = DdUiKit.K(btn.interactable ? DdUiKit.UiReskin.Gold : DdUiKit.UiReskin.GoldDim);
        }

        private void SetResetAllEnabled(bool on)
        {
            if (btnResetAll == null) return;
            btnResetAll.interactable = on;
            PaintStepLabel(btnResetAll);
        }

        private static string Fmt1(float value)
        {
            return value.ToString("0.#", CultureInfo.InvariantCulture);
        }

        // ---------------------------------------------------------------- 行重建

        private void RebuildRows(List<LearnedSkill> skills)
        {
            for (int i = content.childCount - 1; i >= 0; i--)
            {
                var child = content.GetChild(i).gameObject;
                child.SetActive(false);   // 先停活：Destroy 延迟到帧末，不留 ghost 参与布局
                Destroy(child);
            }
            rows.Clear();

            if (skills == null || skills.Count == 0)
            {
                rows.Add(BuildEmptyRow());
                return;
            }
            for (int i = 0; i < skills.Count; i++) rows.Add(BuildRow(skills[i]));
        }

        private Row BuildEmptyRow()
        {
            var row = new Row();
            var go = new GameObject("RowEmpty", typeof(RectTransform), typeof(LayoutElement));
            var rt = (RectTransform)go.transform;
            rt.SetParent(content, false);
            rt.sizeDelta = new Vector2(RowW, 40f);
            var le = go.GetComponent<LayoutElement>();
            le.preferredHeight = 40f;
            row.Root = go;
            // B32：空态行没有行卡片底（直接落在木面上）→ 用浅底次字 inkDim（不是深盒的 subWarm）
            row.NameText = DdUiKit.NewText(rt, "Empty", new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
                new Vector2(14f, 0f), new Vector2(RowW - 28f, 24f), 14, DdUiKit.UiReskin.InkDim,
                TextAnchor.MiddleLeft, HorizontalWrapMode.Overflow, VerticalWrapMode.Overflow, false);
            row.NameText.text = "尚无可精调的魂技（被动与武魂真身不参与精调；先吸收魂环学主动技）";
            return row;
        }

        private Row BuildRow(LearnedSkill skill)
        {
            var row = new Row();
            row.Skill = skill;

            var go = new GameObject("Row_" + skill.SkillId, typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            var rt = (RectTransform)go.transform;
            rt.SetParent(content, false);
            rt.sizeDelta = new Vector2(RowW, RowH);
            var bg = go.GetComponent<Image>();
            bg.sprite = DdUiKit.RoundSprite(6f);
            bg.type = Image.Type.Sliced;
            bg.color = DdUiKit.K(DdUiKit.UiReskin.Card);   // B32：行卡片 = card 底（tokens §3 行卡片）
            bg.raycastTarget = false;
            // B32：行卡片弱边 (118,100,72) 1.5px（HollowSprite 拉伸贴合行尺寸）
            DdUiKit.NewHollowImage(rt, "RowBorder", new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(0.5f, 0.5f),
                Vector2.zero, Vector2.zero, DdUiKit.UiReskin.ClearBd, 6f, 1.5f, false);
            var le = go.GetComponent<LayoutElement>();
            le.preferredHeight = RowH;
            row.Root = go;

            Vector2 topLeft = new Vector2(0f, 1f);

            // 第 ① 行：技能名（槽 N）——B32 深卡上的标题金
            row.NameText = DdUiKit.NewText(rt, "Name", topLeft, topLeft,
                new Vector2(14f, -6f), new Vector2(300f, 24f), 16, DdUiKit.UiReskin.Gold,
                TextAnchor.MiddleLeft, HorizontalWrapMode.Overflow, VerticalWrapMode.Overflow, false);
            row.NameText.fontStyle = FontStyle.Bold;

            // 第 ② 行：效果段（段名 → −10 −1 数值 +1 +10 → 读数）。
            // 段名与读数都按技能类型走（Core 单源）：伤害 ⇒ 伤害倍数；位移 ⇒ 距离 + 基础→精调后米数；
            // 治疗 ⇒ 治疗量 + 基础→精调后数值。未支持类型时本行节点由 ApplyRow 整批停活（不渲染），
            // 原位置改显灰字提示。
            row.EffectLabelText = BuildStepLineLabel(rt, topLeft, DamageLineY,
                TuneInvestmentRules.EffectSegmentLabel(TuneSkillKind.Damage));
            row.BtnDamageMinus10 = MakeStepButton(rt, "DmgStepMinus10", 62f, DamageLineY, 46f, "−10", delegate { OnStepDamage(row, -10); });
            row.BtnDamageMinus1 = MakeStepButton(rt, "DmgStepMinus1", 112f, DamageLineY, 40f, "−1", delegate { OnStepDamage(row, -1); });
            row.DamageValueText = MakeStepValue(rt, "DmgValue", DamageLineY);
            row.BtnDamagePlus1 = MakeStepButton(rt, "DmgStepPlus1", 214f, DamageLineY, 40f, "+1", delegate { OnStepDamage(row, 1); });
            row.BtnDamagePlus10 = MakeStepButton(rt, "DmgStepPlus10", 258f, DamageLineY, 46f, "+10", delegate { OnStepDamage(row, 10); });
            row.DamageStatsText = MakeStepStats(rt, "DmgStats", DamageLineY);

            row.EffectNodes.Add(row.EffectLabelText.gameObject);
            row.EffectNodes.Add(row.BtnDamageMinus10.gameObject);
            row.EffectNodes.Add(row.BtnDamageMinus1.gameObject);
            row.EffectNodes.Add(row.DamageValueText.gameObject);
            row.EffectNodes.Add(row.BtnDamagePlus1.gameObject);
            row.EffectNodes.Add(row.BtnDamagePlus10.gameObject);
            row.EffectNodes.Add(row.DamageStatsText.gameObject);

            // 未支持类型的提示（与效果段整行互斥；构建期默认停活，ApplyRow 按类型切换）
            row.EffectHintText = DdUiKit.NewText(rt, "EffectHint", topLeft, topLeft,
                new Vector2(14f, DamageLineY), new Vector2(RowW - 28f, 26f), 13, DdUiKit.UiReskin.TextWarm,
                TextAnchor.MiddleLeft, HorizontalWrapMode.Overflow, VerticalWrapMode.Overflow, false);
            row.EffectHintText.text = UnsupportedHintText;
            row.EffectHintText.gameObject.SetActive(false);

            // 第 ③ 行：CD 段（同布局：−10 −1 数值 +1 +10 → 秒数(倍数)）
            BuildStepLineLabel(rt, topLeft, CooldownLineY, "CD");
            row.BtnCooldownMinus10 = MakeStepButton(rt, "CdStepMinus10", 62f, CooldownLineY, 46f, "−10", delegate { OnStepCooldown(row, -10); });
            row.BtnCooldownMinus1 = MakeStepButton(rt, "CdStepMinus1", 112f, CooldownLineY, 40f, "−1", delegate { OnStepCooldown(row, -1); });
            row.CooldownValueText = MakeStepValue(rt, "CdValue", CooldownLineY);
            row.BtnCooldownPlus1 = MakeStepButton(rt, "CdStepPlus1", 214f, CooldownLineY, 40f, "+1", delegate { OnStepCooldown(row, 1); });
            row.BtnCooldownPlus10 = MakeStepButton(rt, "CdStepPlus10", 258f, CooldownLineY, 46f, "+10", delegate { OnStepCooldown(row, 10); });
            row.CooldownStatsText = MakeStepStats(rt, "CdStats", CooldownLineY);

            // 第 ④ 行：消耗 · 允许投入上限/当前魂力上限 · 环位档名
            row.CostText = DdUiKit.NewText(rt, "Cost", topLeft, topLeft,
                new Vector2(14f, -92f), new Vector2(RowW - 28f, 22f), 13, DdUiKit.UiReskin.TextWarm,
                TextAnchor.MiddleLeft, HorizontalWrapMode.Overflow, VerticalWrapMode.Overflow, false);
            row.CostText.text = "—";

            // 第 ⑤ 行：上一次写入失败的人话原因（红字，成功即清空）
            row.NoteText = DdUiKit.NewText(rt, "Note", topLeft, topLeft,
                new Vector2(14f, -116f), new Vector2(RowW - 28f, 18f), 12, DdUiKit.UiReskin.BadLt,
                TextAnchor.MiddleLeft, HorizontalWrapMode.Overflow, VerticalWrapMode.Overflow, false);
            row.NoteText.text = "";

            return row;
        }

        /// <summary>
        /// 步进区的行内标签（左侧「伤害 / 距离 / 治疗量 / CD」）。三行共用同一套 x/字号，改版式只改本处与常量。
        /// 返回 Text：效果段那一段的标签要按技能类型换字（未支持类型连它一起停活）。
        /// </summary>
        private static Text BuildStepLineLabel(RectTransform rt, Vector2 topLeft, float y, string label)
        {
            Text text = DdUiKit.NewText(rt, "Label_" + label, topLeft, topLeft,
                new Vector2(14f, y), new Vector2(60f, 26f), 14, DdUiKit.UiReskin.SubWarm,
                TextAnchor.MiddleLeft, HorizontalWrapMode.Overflow, VerticalWrapMode.Overflow, false);
            text.text = label;
            return text;
        }

        /// <summary>步进区中间的当前值（数字显示位置：两枚减键与两枚加键之间）。</summary>
        private static Text MakeStepValue(RectTransform rt, string name, float y)
        {
            Text text = DdUiKit.NewText(rt, name, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(StepValueX, y + 1f), new Vector2(56f, 26f), 17, DdUiKit.UiReskin.Gold,
                TextAnchor.MiddleCenter, HorizontalWrapMode.Overflow, VerticalWrapMode.Overflow, false);
            text.fontStyle = FontStyle.Bold;
            text.text = "0";
            return text;
        }

        /// <summary>步进区右侧的读数（伤害倍率 / CD 秒数(倍数)）。</summary>
        private static Text MakeStepStats(RectTransform rt, string name, float y)
        {
            Text text = DdUiKit.NewText(rt, name, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(StepStatsX, y), new Vector2(300f, 26f), 14, DdUiKit.UiReskin.SubWarm,
                TextAnchor.MiddleLeft, HorizontalWrapMode.Overflow, VerticalWrapMode.Overflow, false);
            text.text = "—";
            return text;
        }

        private static Button MakeStepButton(RectTransform parent, string name, float x, float y, float width, string label, Action onClick)
        {
            var topLeft = new Vector2(0f, 1f);
            var btn = DdUiKit.NewGlassButton(parent, name, topLeft, topLeft, topLeft,
                new Vector2(x, y), new Vector2(width, 26f), label, 13, false);
            if (onClick != null) btn.onClick.AddListener(delegate { onClick(); });
            DdUiKit.PaintSecondaryButton(btn);   // B32：步进钮 = btnDark 底 + goldDim 1px 边 + gold 字
            return btn;
        }

        // ---------------------------------------------------------------- 写入（唯一口：TuneInvestmentRuntime.TrySetDamage / TrySetCooldown / TryReset）

        /// <summary>伤害段步进（基准取「有效伤害段」，运行时再钳一次）。</summary>
        private void OnStepDamage(Row row, int delta)
        {
            ApplyStep(row, false, delta);
        }

        /// <summary>CD 段步进（基准取「有效 CD 段」，运行时再钳一次）。</summary>
        private void OnStepCooldown(Row row, int delta)
        {
            ApplyStep(row, true, delta);
        }

        /// <summary>两段步进的共同实现：读当前有效段 → 写同一段（另一段不动） → 回显。</summary>
        private void ApplyStep(Row row, bool cooldownSegment, int delta)
        {
            if (row == null || row.Skill == null) return;

            var player = Player.m_localPlayer;
            SoulState soul = null;
            try
            {
                if (player != null) soul = SoulState.Ensure(player);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Tune] 读取魂力状态失败：" + e.Message);
            }
            if (soul == null) { SetRowNote(row, "读取魂力状态失败"); return; }

            // 基准取「有效段值」（运行时已按当前魂力上限/环年份钳过），再由写口二次钳制
            int current = cooldownSegment
                ? TuneInvestmentRuntime.CooldownInvestmentOf(soul, row.Skill)
                : TuneInvestmentRuntime.DamageInvestmentOf(soul, row.Skill);
            string message;
            bool ok = cooldownSegment
                ? TuneInvestmentRuntime.TrySetCooldown(soul, player, row.Skill.SkillId, current + delta, out message)
                : TuneInvestmentRuntime.TrySetDamage(soul, player, row.Skill.SkillId, current + delta, out message);
            if (ok)
            {
                TuneEntry entry = TuneInvestmentRuntime.EntryOf(soul, row.Skill);
                SetRowNote(row, "");
                // 段名按技能类型取（位移技写「伤害段」会让玩家看不懂），词表仍归 Core。
                string segmentName = TuneInvestmentRules.EffectSegmentLabel(TuneInvestmentRuntime.KindOf(row.Skill));
                notice = cooldownSegment
                    ? "「" + row.Skill.DisplayName + "」CD 段 "
                        + entry.Cooldown.ToString(CultureInfo.InvariantCulture) + "/"
                        + TuneInvestmentRuntime.MaxCooldownInvestable(soul, row.Skill).ToString(CultureInfo.InvariantCulture)
                    : "「" + row.Skill.DisplayName + "」" + segmentName + " "
                        + entry.Damage.ToString(CultureInfo.InvariantCulture) + "/"
                        + TuneInvestmentRuntime.MaxDamageInvestable(soul, row.Skill).ToString(CultureInfo.InvariantCulture);
            }
            else
            {
                // 失败原因（写口的中文人话）落在本行红字上；不弹窗、不打断其它行
                SetRowNote(row, message);
                notice = "";
            }
            nextRefreshAt = 0f; // 写后立刻重读（下一帧 Update 也会再刷一次）
            RefreshAll();
        }

        private void SetRowNote(Row row, string text)
        {
            if (row != null && row.NoteText != null) row.NoteText.text = text ?? "";
        }

        private void OnResetAllClick()
        {
            if (!canModify) return;   // 条件不满足时按钮已灰显；这里再兜一道，防键盘/连点路径
            var player = Player.m_localPlayer;
            var soul = LocateSoul(player);
            if (soul == null) return;
            int count = TunableSkills(soul).Count;
            if (count <= 0) return;

            if (confirmBodyText != null)
            {
                confirmBodyText.text = "将把 " + count.ToString(CultureInfo.InvariantCulture)
                    + " 个魂技的两段投入（效果段 / CD 段）全部归零：\n"
                    + "效果段（" + TuneInvestmentRules.EffectSegmentLabel(TuneSkillKind.Damage) + " / "
                    + TuneInvestmentRules.EffectSegmentLabel(TuneSkillKind.Displacement) + " / "
                    + TuneInvestmentRules.EffectSegmentLabel(TuneSkillKind.Heal)
                    + "）、冷却与单发魂力均回到基础值。\n"
                    + "（投入只是分配，归零不返还、也不额外扣除魂力）";
            }
            if (confirmOverlay != null) confirmOverlay.SetActive(true);
        }

        private void OnCancelResetAll()
        {
            if (confirmOverlay != null) confirmOverlay.SetActive(false);
        }

        private void OnConfirmResetAll()
        {
            if (confirmOverlay != null) confirmOverlay.SetActive(false);

            var player = Player.m_localPlayer;
            var soul = LocateSoul(player);
            if (soul == null) { notice = "全部归零失败：读取魂力状态失败"; RefreshAll(); return; }

            var skills = TunableSkills(soul);
            int ok = 0;
            int failed = 0;
            string firstFailure = "";
            for (int i = 0; i < skills.Count; i++)
            {
                string message;
                if (TuneInvestmentRuntime.TryReset(soul, player, skills[i].SkillId, out message)) ok++;
                else
                {
                    failed++;
                    if (firstFailure.Length == 0) firstFailure = message;
                }
            }

            notice = failed == 0
                ? "已全部归零（" + ok.ToString(CultureInfo.InvariantCulture) + " 项）"
                : "全部归零：成功 " + ok.ToString(CultureInfo.InvariantCulture)
                    + " 项 / 失败 " + failed.ToString(CultureInfo.InvariantCulture) + " 项 —— " + firstFailure;
            nextRefreshAt = 0f;
            RefreshAll();
        }

        private static SoulState LocateSoul(Player player)
        {
            if (player == null) return null;
            try { return SoulState.Ensure(player); }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Tune] 读取魂力状态失败：" + e.Message);
                return null;
            }
        }

        // ---------------------------------------------------------------- 只读探针（dd_uiprobe 面板级取数用；纯读，不触发回调）

        /// <summary>是否正在显示（已建 + shown + 画布激活）。</summary>
        public bool IsShown { get { return built && shown && canvasGo != null && canvasGo.activeSelf; } }

        /// <summary>dd_uiprobe 面板级探针：宿主根节点（画布 GO；未建返回 null）。</summary>
        public GameObject ProbeRoot { get { return canvasGo; } }

        /// <summary>dd_uiprobe 面板级探针：构建闩（纯读）。</summary>
        public bool ProbeBuilt { get { return built; } }

        /// <summary>dd_uiprobe 面板级探针：本窗是否显示中（纯读）。</summary>
        public bool ProbeShown { get { return IsShown; } }

        /// <summary>dd_uiprobe 面板级探针：面板 Canvas（未建返回 null）。</summary>
        public Canvas ProbeCanvas { get { return canvasGo != null ? canvasGo.GetComponent<Canvas>() : null; } }
    }
}
