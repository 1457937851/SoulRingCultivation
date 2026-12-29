using System;
using System.Collections.Generic;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace DouluoDalu
{
    // ============================================================================================
    // 工单 02：服主管理面板（独立模态 + 动态 sortingOrder + UiModalStack 出入栈幂等）。
    //
    // 骨架契约（M7-07 齿轮 r3a/r4/r5 复用）：
    //   - 独立全屏 Canvas（ScreenSpaceOverlay + CanvasScaler 1920x1080 + GraphicRaycaster），
    //     sortingOrder 运行时读 InventoryGui 真实值抬升（PhantomChoiceSorting.Raise：invGui+50），
    //     真实值 LogInfo 落盘供端内核对（禁猜值，齿轮 r5 教训）。
    //   - UiModalStack.Open(ModalId, Close) / Close 幂等；Esc 由 CursorFreedom/MenuInputPatches
    //     双层仲裁走栈顶（M7-07 r4 契约）；背包隐藏由 CraftingTabHost.OnInventoryHidden → HideIfOpen 强关。
    //   - raycastTarget=false 铁律：非交互件一律 false（交互件：按钮/输入框/行背景按钮例外）。
    //
    // 门禁：AdminPanelRules.CanExecute（RegisterAdminCheat 同源，devcommands 开 + 单人/房主端），
    //   不新增 cfg 键；门禁关闭时「管理」入口隐藏（与技能库治理「按钮常显+点击拦截」不同，工单范围条款）。
    //   门禁转关时已开面板 fail-closed 强关（RefreshEntryVisibility）。
    //
    // 操作执行（AdminOps，全部本机语义）：换魂/加环/加技/给经验/清技 + 另存为模板；
    //   目标玩家选择器列出在线玩家（阶段2 尘拍板：本机走本地同步路径；远程目标经 AdminRemoteRuntime 管理协议下发）。
    //   每步操作先鉴权、后执行、审计全量落盘（AdminAuditLog，ok/denied/failed 三态）。
    //
    // 模板库入口：本面板「模板库」页签内置「技能库治理」入口（SkillLibraryAdminPanel.BuildEntry 搬家，
    //   点击打开 14 单的独立面板）+ 另存为模板（浏览/启用/禁用/审核本体归 14 单，本单只入口+动作）。
    // ============================================================================================
    public static class AdminPanel
    {
        public const string ModalId = UiModalIds.AdminPanel;

        private const float PanelW = 960f;
        private const float PanelH = 720f;
        private const float LeftX = 16f;
        private const float LeftW = 330f;
        private const float RightX = 350f;
        private const float RightW = 578f;

        private static GameObject s_canvasGo;
        private static RectTransform s_overlay;
        private static RectTransform s_panelRoot;
        private static bool s_built;

        // 页签
        private static Button s_tabOps;
        private static TMP_Text s_tabOpsLabel;
        private static Button s_tabTemplates;
        private static TMP_Text s_tabTemplatesLabel;
        private static Button s_tabWorlds;
        private static TMP_Text s_tabWorldsLabel;
        private static Button s_tabAudit;
        private static TMP_Text s_tabAuditLabel;
        private static RectTransform s_rootOps;
        private static RectTransform s_rootTemplates;
        private static RectTransform s_rootWorlds;
        private static RectTransform s_rootAudit;
        private static int s_activeTab;
        private const int TabOps = 0;
        private const int TabTemplates = 1;
        private const int TabWorlds = 2;
        private const int TabAudit = 3;

        // 世界档案页签（第 3 页签；mp-world-store / spec-world-profiles-ui §4.3）
        private static TMP_Text s_worldHeaderText;
        private static TMP_Text s_worldStatusText;
        private static Button s_worldRefreshBtn;
        private static ScrollRect s_worldScroll;
        private static readonly List<GameObject> s_worldRowRoots = new List<GameObject>();
        private static GameObject s_rebindOverlay;
        private static TMP_Text s_rebindOldText;
        private static TMP_Text s_rebindWarnText;
        private static Button s_rebindConfirmBtn;
        private static Button s_rebindCancelBtn;
        private static ScrollRect s_rebindScroll;
        private static readonly List<GameObject> s_rebindRowRoots = new List<GameObject>();
        private static readonly List<string> s_rebindTargets = new List<string>();
        private static string s_rebindFromPid = "";
        private static string s_rebindPickedPid = "";

        // 世界档案行钮配色（尘拍板/样图指定值；不新增 NativePalette 常量；static readonly Color 不进静态引用基线）
        private static readonly Color WorldBtnUnbindBg = HexColor(0x3a, 0x58, 0x78);
        private static readonly Color WorldBtnUnbindFrame = HexColor(0x7b, 0xa4, 0xd4);
        private static readonly Color WorldBtnUnbindText = HexColor(0xdc, 0xec, 0xff);
        private static readonly Color WorldBtnClearBg = HexColor(0x6b, 0x4a, 0x24);
        private static readonly Color WorldBtnClearFrame = HexColor(0xc3, 0x9a, 0x55);
        private static readonly Color WorldBtnClearText = HexColor(0xff, 0xe9, 0xc8);
        private static readonly Color WorldBtnRebindBg = HexColor(0x4a, 0x35, 0x60);
        private static readonly Color WorldBtnRebindFrame = HexColor(0xa9, 0x8a, 0xd4);
        private static readonly Color WorldBtnRebindText = HexColor(0xe3, 0xd4, 0xff);
        private static readonly Color WorldBtnClearAccountBg = HexColor(0x5e, 0x2a, 0x22);
        private static readonly Color WorldBtnClearAccountFrame = HexColor(0xcf, 0x62, 0x55);
        private static readonly Color WorldBtnClearAccountText = HexColor(0xff, 0xd9, 0xd2);
        private static readonly Color WorldDangerBodyColor = new Color(1f, 0.60f, 0.56f, 1f);

        // 入口按钮（技能子页签；门禁关闭时隐藏）
        private static Button s_entryBtn;

        // 二次确认浮层（minor-3②；AwakenPanel 同构先例）
        private static GameObject s_confirmOverlay;
        private static TMP_Text s_confirmTitle;
        private static TMP_Text s_confirmBody;
        private static Action s_pendingConfirm;

        // 目标玩家（A06-c：条目绑定 peerId/Player 身份，同名加后缀；选中项按 peerId 恢复）
        private static ScrollRect s_playerScroll;
        private static List<AdminTargetBinding> s_playerBindings = new List<AdminTargetBinding>();
        private static readonly List<ListRow> s_playerRows = new List<ListRow>();
        private static int s_selectedPlayerIndex = -1;
        private static long s_selectedPlayerPeerId;
        private static TMP_Text s_targetText;

        // 远程快照区（A06-c：只读文本行；查询节流/超时占位）
        private static ScrollRect s_snapshotScroll;
        private static readonly List<ListRow> s_snapshotRows = new List<ListRow>();
        private static readonly AdminSnapshotQueryThrottle s_snapshotThrottle = new AdminSnapshotQueryThrottle();
        private static string s_snapshotStateKey = "";
        private static long s_snapshotQueryPeerId;
        private static float s_snapshotQueryRequestedAt = -1f;

        // 远程等待态（A06-c：发出禁用→回执/超时恢复）
        private static readonly AdminRemoteWaitState s_waitState = new AdminRemoteWaitState();
        private static bool s_opButtonsDisabled;

        // 换魂
        private static ScrollRect s_soulScroll;
        private static readonly List<WuhunDef> s_soulDefs = new List<WuhunDef>();
        private static readonly List<ListRow> s_soulRows = new List<ListRow>();
        private static int s_selectedSoulIndex = -1;
        private static TMP_Text s_soulSelText;

        // 加环 / 加技 / 给经验
        private static TMP_InputField s_yearField;
        private static TMP_InputField s_countField;
        private static TMP_InputField s_nameField;
        private static TMP_InputField s_xpField;
        private static string s_forceType = "";
        private static Button s_chipAuto;
        private static TMP_Text s_chipAutoLabel;
        private static Button s_chipActive;
        private static TMP_Text s_chipActiveLabel;
        private static Button s_chipPassive;
        private static TMP_Text s_chipPassiveLabel;

        // 清技
        private static ScrollRect s_skillsScroll;
        private static readonly List<ListRow> s_skillRows = new List<ListRow>();

        // 模板库
        private static ScrollRect s_templateScroll;
        private static readonly List<SkillDefV3> s_templateDefs = new List<SkillDefV3>();
        private static readonly List<ListRow> s_templateRows = new List<ListRow>();

        // 审计尾
        private static ScrollRect s_auditScroll;
        private static readonly List<ListRow> s_auditRows = new List<ListRow>();
        private static TMP_Text s_auditPathBadge;

        private sealed class ListRow
        {
            public RectTransform Root;
            // dd_uiprobe 波 2 族载体成员：行按钮原始引用（与 Root 同批赋值于 RebuildRows；禁第二真源）
            public Button Button;
            public Button RightButton;
        }

        private sealed class ListSpec
        {
            public string Label = "";
            public string Meta = "";
            public Color LabelColor = DdUiKit.NativePalette.BodyText;
            public Action<int> OnClick;
            public string RightLabel;
            public Action<int> OnRightClick;
        }

        private sealed class OpOutcome
        {
            public bool Ok;
            public string Detail;
        }

        // ============================================================================================
        // 焦点反馈（尘拍板 UI 小修）：所有可点/可选交互件肉眼可辨的 hover/pressed/selected 色差。
        // 不新造色：全部取自 DdUiKit.NativePalette 既有色系；normalColor 显式写为底色（NativeTab 同构），
        // 不靠 Selectable 默认 ColorTint 的近色（诊断 IL：默认激活仅 4% 变暗肉眼不可见）。
        // ============================================================================================

        private static ColorBlock FeedbackColors(Color baseColor, Color hoverTarget)
        {
            Color hover = Color.Lerp(baseColor, hoverTarget, 0.4f);
            return new ColorBlock
            {
                normalColor = baseColor,
                highlightedColor = hover,
                pressedColor = new Color(baseColor.r * 0.55f, baseColor.g * 0.55f, baseColor.b * 0.55f, baseColor.a),
                selectedColor = hover,
                disabledColor = new Color(baseColor.r * 0.8f, baseColor.g * 0.8f, baseColor.b * 0.8f, 0.6f),
                colorMultiplier = 1f,
                fadeDuration = 0.06f
            };
        }

        /// <summary>按钮 hover 亮化（金调）+ pressed 压下变暗；baseColor 传该按钮静息底色（面板内部按钮走 Reskin 色板）。</summary>
        private static void ApplyFeedback(Button btn, Color baseColor)
        {
            if (btn == null) return;
            btn.colors = FeedbackColors(baseColor, DdUiKit.NativePalette.FrameHi);
        }

        /// <summary>B35：角色界面入口钮（Legacy 皮肤）专用 hover —— 目标色取 Legacy.FrameHi，面板内部按钮仍走 ApplyFeedback。</summary>
        private static void ApplyEntryLegacyFeedback(Button btn, Color baseColor)
        {
            if (btn == null) return;
            btn.colors = FeedbackColors(baseColor, DdUiKit.NativePaletteLegacy.FrameHi);
        }

        /// <summary>列表行选中态底色（金调微亮，与静息 PlateTop 肉眼可辨）。</summary>
        private static Color RowSelectedBg()
        {
            return Color.Lerp(DdUiKit.NativePalette.PlateTop, DdUiKit.NativePalette.FrameHi, 0.3f);
        }

        /// <summary>#RRGGBB 上屏目标色 → 常量（与 NativePalette.Hex 同口径：常量本值即上屏值，K() 负责线性化）。</summary>
        private static Color HexColor(int r, int g, int b)
        {
            return new Color(r / 255f, g / 255f, b / 255f, 1f);
        }

        /// <summary>魂技类型中文（真身/主动/被动），未知类型原样保留不丢信息。</summary>
        private static string TypeZh(string type)
        {
            if (type == "truebody") return "真身";
            if (type == "active") return "主动";
            if (type == "passive") return "被动";
            return type ?? "";
        }

        // ============================================================================================
        // 入口按钮（技能子页签右上角「管理」，与魂技工坊/演出精调并排；门禁关闭时隐藏）
        // ============================================================================================

        public static void BuildEntry(RectTransform skillsView)
        {
            if (skillsView == null) return;
            var existing = skillsView.Find("AdminPanelEntry");
            if (existing != null) UnityEngine.Object.Destroy(existing.gameObject);

            // 入口 x 由 EntryButtonStrip 从右到左紧挨排布（Relayout 动态写 anchoredPosition.x；原固定锚点 w-264 与 float w 计算已移除）。
            // B35：角色界面入口钮与「属性/技能/魂骨」页签同一 Legacy 皮肤 + Legacy hover（字色由 DdTabButton 按态走，不再亮红）。
            var btn = DdUiKit.NativeTab(skillsView, "AdminPanelEntry", "管理",
                new Vector2(0f, 6f), new Vector2(84f, 24f), 11, out TMP_Text _,
                DdUiKit.UiSkinPalette.Legacy);
            if (btn == null) return;
            btn.navigation = new Navigation { mode = Navigation.Mode.None };
            btn.onClick.AddListener(Open);
            ApplyEntryLegacyFeedback(btn, btn.colors.normalColor);
            s_entryBtn = btn;
            EntryButtonStrip.Register((RectTransform)btn.transform, 84f, () => GateAllows());
            RefreshEntryVisibility();
        }

        /// <summary>入口显隐随门禁刷新（页签切换时由 CraftingTabHost.UpdateCharTabVisuals 调）；门禁转关时已开面板强关（fail-closed）。</summary>
        public static void RefreshEntryVisibility()
        {
            bool visible = GateAllows();
            if (s_entryBtn != null) s_entryBtn.gameObject.SetActive(visible);
            if (!visible && UiModalStack.IsOpen(ModalId)) HideIfOpen();
        }

        // ============================================================================================
        // 门禁（RegisterAdminCheat 同源；默认关 = devcommands 未开；单人/房主端开启后可见）
        // ============================================================================================

        private static bool GateAllows()
        {
            ReadGateInputs(out bool dev, out bool isServer, out bool isAdmin);
            return AdminPanelRules.EntryVisibleFor(dev, isServer, isAdmin);
        }

        private static bool GateAllows(out string denialReason)
        {
            ReadGateInputs(out bool dev, out bool isServer, out bool isAdmin);
            if (AdminPanelRules.EntryVisibleFor(dev, isServer, isAdmin))
            {
                denialReason = "";
                return true;
            }
            denialReason = !dev
                ? "请先输入 devcommands 启用作弊命令"
                : "仅服主/管理员可打开服主管理面板";
            return false;
        }

        private static void ReadGateInputs(out bool devCommandsEnabled, out bool isServerOrSingleplayer, out bool isAdminClient)
        {
            devCommandsEnabled = Terminal.m_cheat;
            try { isServerOrSingleplayer = ZNet.instance == null || ZNet.instance.IsServer(); }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[AdminPanel] ZNet 判定失败（fail-closed）：" + e.Message);
                isServerOrSingleplayer = false;
            }
            // forge-audit §4.6：客机 adminlist 管理员（Jotunn 由服务器按 adminlist 下发）也放行进面板。
            try
            {
                var sm = Jotunn.Managers.SynchronizationManager.Instance;
                isAdminClient = sm != null && sm.PlayerIsAdmin;
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[AdminPanel] 管理员判定失败（fail-closed）：" + e.Message);
                isAdminClient = false;
            }
        }

        /// <summary>
        /// forge-audit §4.6 页签级权限：客机管理员（!isServer && isAdminClient）隐藏 Ops/Templates/Worlds
        /// 三个 host 本地操作页签，并强制落「审核」页签。其余三页签操作是 host 本地写/远程管理指令，
        /// 客机管理员无权误触（§8 坑 1）。
        /// </summary>
        private static void ApplyTabPermission()
        {
            ReadGateInputs(out _, out bool isServer, out bool isAdmin);
            bool hostOnly = AdminPanelRules.HostOnlyTabsVisible(isServer);
            if (s_tabOps != null) s_tabOps.gameObject.SetActive(hostOnly);
            if (s_tabTemplates != null) s_tabTemplates.gameObject.SetActive(hostOnly);
            if (s_tabWorlds != null) s_tabWorlds.gameObject.SetActive(hostOnly);
            if (!hostOnly && isAdmin && s_activeTab != TabAudit) ShowTab(TabAudit);
        }

        private static string LocalPlayerName()
        {
            try
            {
                if (Player.m_localPlayer != null)
                {
                    string n = Player.m_localPlayer.GetPlayerName();
                    if (!string.IsNullOrEmpty(n)) return n;
                }
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[AdminPanel] 玩家名读取失败：" + e.Message);
            }
            return "(local)";
        }

        // ============================================================================================
        // 开 / 关（出入栈幂等）
        // ============================================================================================

        private static void Open()
        {
            if (!GateAllows(out string reason))
            {
                // 非管理员拒绝有日志（验收条款：拒绝留痕）
                AdminAuditLog.Log(AdminAuditRules.OpOpenDenied, LocalPlayerName(), "(self)", "-", AdminAuditRules.ResultDenied, reason);
                DouluoPlugin.ShowMsg("服主管理面板：" + reason);
                return;
            }
            if (s_overlay == null) BuildPanel();
            if (s_overlay == null) return;
            RaiseSortingAboveInventory();
            HideConfirm();
            HideRebindOverlay();
            ShowTab(s_activeTab);
            ApplyTabPermission();
            RefreshOpsTab();
            s_canvasGo.SetActive(true);
            UiModalStack.Open(ModalId, Close);
        }

        private static void Close()
        {
            HideConfirm();
            HideRebindOverlay();
            if (s_canvasGo != null) s_canvasGo.SetActive(false);
            UiModalStack.Close(ModalId);
        }

        /// <summary>背包隐藏/门禁转关/退世界共用：隐藏面板并出栈（幂等，M7-07 r4 契约）。</summary>
        public static void HideIfOpen()
        {
            Close();
        }

        // ============================================================================================
        // 操作编排（门禁 → 目标 → 执行 → 审计三态；全部本机语义，远程目标执行前拦截）
        // ============================================================================================

        private static AdminTargetBinding SelectedTargetBinding()
        {
            if (s_selectedPlayerIndex < 0 || s_selectedPlayerIndex >= s_playerBindings.Count) return null;
            return s_playerBindings[s_selectedPlayerIndex];
        }

        private static string SelectedTargetName()
        {
            AdminTargetBinding binding = SelectedTargetBinding();
            return binding != null ? binding.PlayerName : "";
        }

        private static string SelectedTargetLabel()
        {
            AdminTargetBinding binding = SelectedTargetBinding();
            return binding != null ? binding.DisplayLabel : SelectedTargetName();
        }

        private static long SelectedTargetPeerId()
        {
            AdminTargetBinding binding = SelectedTargetBinding();
            return binding != null ? binding.PeerId : 0L;
        }

        /// <summary>选中项是否本机：优先按绑定条目的 Player 身份（同名远程玩家不吃名字巧合）。</summary>
        private static bool SelectedTargetIsLocal()
        {
            AdminTargetBinding binding = SelectedTargetBinding();
            if (binding != null) return binding.IsLocal;
            return AdminPanelRules.TargetExecutableLocally(SelectedTargetName(), LocalPlayerName());
        }

        private static bool ExecuteAdminOp(string op, string param, Func<OpOutcome> work, Func<AdminRemoteOpRequest> remoteRequest = null)
        {
            string actor = LocalPlayerName();
            string targetName = SelectedTargetName();
            string auditTarget = AdminPanelRules.AuditTargetOf(targetName, actor);

            if (!GateAllows(out string reason))
            {
                AdminAuditLog.Log(op, actor, auditTarget, param, AdminAuditRules.ResultDenied, reason);
                DouluoPlugin.ShowMsg(reason);
                RefreshAuditRows();
                return false;
            }
            AdminTargetBinding selectedTarget = SelectedTargetBinding();
            bool localTarget = selectedTarget != null
                ? selectedTarget.IsLocal
                : AdminPanelRules.TargetExecutableLocally(targetName, actor);
            if (!localTarget)
            {
                // 阶段2（尘拍板）：远程目标不再一律拒绝 —— 经 AdminRemoteRuntime 管理协议下发（回执/超时审计在运行时）
                return ExecuteRemoteAdminOp(op, param, actor, targetName, auditTarget, remoteRequest, false);
            }

            OpOutcome outcome;
            try
            {
                outcome = work();
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogError("[AdminPanel] 操作执行异常：" + e.Message);
                AdminAuditLog.Log(op, actor, auditTarget, param, AdminAuditRules.ResultFailed, "执行异常：" + e.Message);
                DouluoPlugin.ShowMsg("操作执行异常：" + e.Message);
                RefreshAuditRows();
                return false;
            }
            if (outcome == null) outcome = new OpOutcome { Ok = false, Detail = "操作返回空结果" };
            string detail = outcome.Detail ?? "";
            AdminAuditLog.Log(op, actor, auditTarget, param,
                outcome.Ok ? AdminAuditRules.ResultOk : AdminAuditRules.ResultFailed, detail);
            DouluoPlugin.ShowMsg(detail);
            RefreshAuditRows();
            RefreshSkillRows();
            return outcome.Ok;
        }

        // 阶段2（尘拍板）：远程目标经管理协议（AdminRemoteRuntime → DdAdminRemoteOp / ddaop1）下发。
        // 本机路径仍走上方的同步 work()；本方法只做「确认浮层（不可逆 op）→ 准入/挂起/发包 → 拒绝弹原因+审计」。
        private static bool ExecuteRemoteAdminOp(string op, string param, string actor, string targetName, string auditTarget,
            Func<AdminRemoteOpRequest> remoteRequest, bool confirmed)
        {
            AdminRemoteOpRequest request = remoteRequest != null ? remoteRequest() : null;
            if (request == null) request = new AdminRemoteOpRequest { OpCode = AdminRemoteOps.OpUnknown };
            request.Confirmed = confirmed;
            long boundPeerId = SelectedTargetPeerId();
            AdminRemoteAdmission admission = AdminRemoteRuntime.TrySendRemoteOpToPeer(boundPeerId, targetName, actor, request, param, out long requestId);
            if (admission != null && admission.Route == AdminRemoteRoute.Reject && admission.Error == AdminRemoteErrorCode.ConfirmationMissing)
            {
                // 不可逆 op（换魂/清技全清/清技按技能）：复用现有确认浮层；A06-c 文案写明立即保存/不可撤销/具体后果
                ShowConfirm(AdminRemoteConfirmRules.ConfirmTitle,
                    AdminRemoteConfirmRules.BuildBody(request.OpCode, SelectedTargetLabel(), param),
                    delegate { ExecuteRemoteAdminOp(op, param, actor, targetName, auditTarget, remoteRequest, true); });
                return false;
            }
            if (admission == null || admission.Route != AdminRemoteRoute.Remote)
            {
                AdminRemoteErrorCode code = admission != null && admission.Error != AdminRemoteErrorCode.None
                    ? admission.Error : AdminRemoteErrorCode.InvalidParam;
                string detail = AdminRemoteAudit.DeniedDetail(code, admission != null ? admission.Detail : "远程通道未返回准入结果");
                AdminAuditLog.Log(op, actor, auditTarget, param, AdminAuditRules.ResultDenied, detail);
                DouluoPlugin.ShowMsg(detail);
                RefreshAuditRows();
                return false;
            }
            // A06-c 等待态：发出即禁用操作按钮直到回执/超时（AdminPanel.Tick 轮询挂起数回落恢复并刷新审计尾）
            if (s_waitState.Begin(boundPeerId, Time.time))
            {
                ApplyOpWaitUi(true);
            }
            DouluoPlugin.ShowMsg("远程指令已发出，等待「" + SelectedTargetLabel() + "」回执…");
            return true;
        }

        private static WuhunDef SelectedSoulDef()
        {
            if (s_selectedSoulIndex < 0 || s_selectedSoulIndex >= s_soulDefs.Count) return null;
            return s_soulDefs[s_selectedSoulIndex];
        }

        // ---------- 二次确认浮层（minor-3②：破坏性操作先确认；AwakenPanel 确认浮层同构先例，非新造机制） ----------

        private static void ShowConfirm(string title, string body, Action onYes, Color? bodyColor = null)
        {
            if (s_confirmOverlay == null) return;
            if (s_confirmTitle != null) s_confirmTitle.text = title;
            if (s_confirmBody != null)
            {
                s_confirmBody.text = body;
                // 改绑确认用红字（bodyColor，约定为已经 K() 线性化的上屏色：本方法直接 .color 赋值不经 NativeText 内部 K()，merger M-1）；其余调用回到白字（不泄漏上一次的红字）
                s_confirmBody.color = bodyColor ?? Color.white;
            }
            s_pendingConfirm = onYes;
            s_confirmOverlay.SetActive(true);
        }

        private static void HideConfirm()
        {
            s_pendingConfirm = null;
            if (s_confirmOverlay != null) s_confirmOverlay.SetActive(false);
        }

        private static void OnConfirmYes()
        {
            Action action = s_pendingConfirm;
            HideConfirm();
            if (action != null) action();
        }

        private static void OnConfirmNo()
        {
            HideConfirm();
        }

        private static void OnSwitchSoul()
        {
            WuhunDef def = SelectedSoulDef();
            string param = def != null ? def.Id : "-";
            if (SelectedTargetIsLocal() && IsDestructiveSwitch(def))
            {
                // 破坏性操作二次确认（minor-3②）：异武魂换魂=技能/魂环/冷却全清+可能同步降级
                ShowConfirm("换魂确认",
                    "目标武魂「" + def.Id + "」与当前武魂不同。\n执行换魂将清空全部技能、魂环与冷却，并可能降低角色等级（环清零→等级上限回落）。\n确定执行？",
                    delegate { ExecuteSwitchSoul(param, def); });
                return;
            }
            ExecuteSwitchSoul(param, def);
        }

        /// <summary>异武魂=破坏性换魂需确认；同武魂=仅档位重设不确认（对齐 dd_setsoul 口径，minor-3①）。判定失败按破坏性处理（宁多确认，勿静默全清）。</summary>
        private static bool IsDestructiveSwitch(WuhunDef def)
        {
            Player player = Player.m_localPlayer;
            if (player == null || def == null) return false;
            try
            {
                SoulState soul = SoulState.Ensure(player);
                return !string.Equals(soul.SoulId, def.Id, StringComparison.Ordinal);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[AdminPanel] 换魂同武魂判定失败：" + e.Message);
                return true;
            }
        }

        /// <summary>换魂唯一执行口（确认后与直行同路；必须经 ExecuteAdminOp 审计编排，a-4 接线锁钉死）。</summary>
        private static void ExecuteSwitchSoul(string param, WuhunDef def)
        {
            Player player = Player.m_localPlayer;
            ExecuteAdminOp(AdminAuditRules.OpSwitchSoul, param, () =>
            {
                if (player == null) return new OpOutcome { Ok = false, Detail = "不在世界中" };
                if (def == null) return new OpOutcome { Ok = false, Detail = "请先选择目标武魂" };
                SoulState soul = SoulState.Ensure(player);
                bool ok = AdminOps.RunSwitchSoul(soul, player, def, out string err, out bool tierOnly);
                return new OpOutcome
                {
                    Ok = ok,
                    Detail = ok
                        ? (tierOnly
                            ? "同武魂：仅重设档位（未清技能/魂环，对齐 dd_setsoul）"
                            : "已换魂为 " + def.Id + "（技能/魂环/冷却全清，01 原子序列）")
                        : err
                };
            }, () => def != null
                ? AdminRemoteOpRequest.ForSwitchSoul(0L, def.Id, false)
                : new AdminRemoteOpRequest { OpCode = AdminRemoteOps.OpSwitchSoul, WuhunId = "" });
        }

        private static void OnAddRing()
        {
            Player player = Player.m_localPlayer;
            string raw = s_yearField != null ? s_yearField.text ?? "" : "";
            string param = raw.Trim();
            ExecuteAdminOp(AdminAuditRules.OpAddRing, param, () =>
            {
                if (player == null) return new OpOutcome { Ok = false, Detail = "不在世界中" };
                if (!AdminPanelRules.TryParseYear(raw, out int year, out string err))
                {
                    return new OpOutcome { Ok = false, Detail = err };
                }
                SoulState soul = SoulState.Ensure(player);
                bool ok = AdminOps.AddRing(soul, year, out string detail);
                return new OpOutcome { Ok = ok, Detail = detail };
            }, () =>
            {
                if (!AdminPanelRules.TryParseYear(raw, out int remoteYear, out string _))
                {
                    return new AdminRemoteOpRequest { OpCode = AdminRemoteOps.OpAddRing, Year = 0 };
                }
                return AdminRemoteOpRequest.ForAddRing(0L, remoteYear, false);
            });
        }

        private static void OnLearnSkills()
        {
            Player player = Player.m_localPlayer;
            string raw = s_countField != null ? s_countField.text ?? "" : "";
            string param = raw.Trim() + "/" + s_forceType;
            ExecuteAdminOp(AdminAuditRules.OpLearnSkills, param, () =>
            {
                if (player == null) return new OpOutcome { Ok = false, Detail = "不在世界中" };
                if (!AdminPanelRules.TryParseSkillCount(raw, out int count, out string err))
                {
                    return new OpOutcome { Ok = false, Detail = err };
                }
                SoulState soul = SoulState.Ensure(player);
                bool ok = AdminOps.LearnSkills(soul, count, s_forceType, null, out string detail);
                return new OpOutcome { Ok = ok, Detail = detail };
            }, () =>
            {
                if (!AdminPanelRules.TryParseSkillCount(raw, out int remoteCount, out string _))
                {
                    return new AdminRemoteOpRequest { OpCode = AdminRemoteOps.OpLearnSkillsRandom, Count = 0, ForceType = s_forceType ?? "" };
                }
                return AdminRemoteOpRequest.ForLearnSkillsRandom(0L, remoteCount, s_forceType ?? "", false);
            });
        }

        private static void OnLearnByName()
        {
            Player player = Player.m_localPlayer;
            string raw = s_nameField != null ? s_nameField.text ?? "" : "";
            string param = raw.Trim();
            ExecuteAdminOp(AdminAuditRules.OpLearnSkills, param, () =>
            {
                if (player == null) return new OpOutcome { Ok = false, Detail = "不在世界中" };
                if (string.IsNullOrWhiteSpace(raw))
                {
                    return new OpOutcome { Ok = false, Detail = "技能名为空" };
                }
                SoulState soul = SoulState.Ensure(player);
                bool ok = AdminOps.LearnSkills(soul, 1, null, raw, out string detail);
                return new OpOutcome { Ok = ok, Detail = detail };
            }, () => AdminRemoteOpRequest.ForLearnSkillsByName(0L, raw, false));
        }

        private static void OnGrantXp()
        {
            Player player = Player.m_localPlayer;
            string raw = s_xpField != null ? s_xpField.text ?? "" : "";
            string param = raw.Trim();
            ExecuteAdminOp(AdminAuditRules.OpGrantXp, param, () =>
            {
                if (player == null) return new OpOutcome { Ok = false, Detail = "不在世界中" };
                if (!AdminPanelRules.TryParseXpAmount(raw, out int amount, out string err))
                {
                    return new OpOutcome { Ok = false, Detail = err };
                }
                SoulState soul = SoulState.Ensure(player);
                bool ok = AdminOps.GrantXp(soul, amount, out string detail);
                return new OpOutcome { Ok = ok, Detail = detail };
            }, () =>
            {
                if (!AdminPanelRules.TryParseXpAmount(raw, out int remoteAmount, out string _))
                {
                    return new AdminRemoteOpRequest { OpCode = AdminRemoteOps.OpGrantXp, XpAmount = 0 };
                }
                return AdminRemoteOpRequest.ForGrantXp(0L, remoteAmount, false);
            });
        }

        private static void OnClearAllSkills()
        {
            Player player = Player.m_localPlayer;
            ExecuteAdminOp(AdminAuditRules.OpClearSkillsAll, "all", () =>
            {
                if (player == null) return new OpOutcome { Ok = false, Detail = "不在世界中" };
                SoulState soul = SoulState.Ensure(player);
                bool ok = AdminOps.ClearAllSkills(soul, out string detail);
                return new OpOutcome { Ok = ok, Detail = detail };
            }, () => AdminRemoteOpRequest.ForClearAllSkills(0L, false));
        }

        private static void OnRemoveSkill(int index)
        {
            List<LearnedSkill> learned = CurrentLearned();
            string param = RemovalQuery(learned, index);
            ExecuteAdminOp(AdminAuditRules.OpClearSkillOne, param, () =>
            {
                if (learned == null || index < 0 || index >= learned.Count)
                {
                    return new OpOutcome { Ok = false, Detail = "请选择要移除的魂技" };
                }
                string query = RemovalQuery(learned, index);
                SoulState soul = SoulState.Ensure(Player.m_localPlayer);
                bool ok = AdminOps.RemoveSkillOne(soul, query, out string removed, out string detail);
                return new OpOutcome { Ok = ok, Detail = detail };
            }, () => AdminRemoteOpRequest.ForClearSkillOne(0L, param, false));
        }

        /// <summary>移除查询：技能ID优先（身份键；major-1——带词缀技能按显示名会永久匹配不上），旧档无 ID 回落显示名。</summary>
        private static string RemovalQuery(List<LearnedSkill> learned, int index)
        {
            if (learned == null || index < 0 || index >= learned.Count) return "";
            return string.IsNullOrEmpty(learned[index].SkillId) ? learned[index].DisplayName : learned[index].SkillId;
        }

        private static void OnSaveAsTemplate(int index)
        {
            SkillDefV3 def = index >= 0 && index < s_templateDefs.Count ? s_templateDefs[index] : null;
            string param = def != null ? def.SkillId ?? "" : "";
            ExecuteAdminOp(AdminAuditRules.OpSaveAsTemplate, param, () =>
            {
                if (def == null) return new OpOutcome { Ok = false, Detail = "请选择要另存为模板的定义" };
                bool ok = AdminOps.SaveAsTemplate(def, out string templateId, out string detail);
                return new OpOutcome { Ok = ok, Detail = detail };
            }, () => new AdminRemoteOpRequest { OpCode = AdminRemoteOps.OpSaveAsTemplate });
        }

        private static List<LearnedSkill> CurrentLearned()
        {
            Player player = Player.m_localPlayer;
            if (player == null) return null;
            SoulState soul = SoulState.Ensure(player);
            return SkillSystem.ParseLearned(soul.LearnedSkills);
        }

        // ============================================================================================
        // 刷新（目标列表 / 武魂列表 / 已学魂技 / 审计尾 / 模板库）
        // ============================================================================================

        private static void RefreshOpsTab()
        {
            RefreshPlayers();
            RefreshSouls();
            RefreshSkillRows();
            RefreshAuditRows();
        }

        private static void RefreshPlayers()
        {
            Player localPlayer = Player.m_localPlayer;
            List<Player> all;
            try { all = Player.GetAllPlayers(); }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[AdminPanel] 在线玩家列表读取失败：" + e.Message);
                all = new List<Player>();
            }
            // A06-c：按 Player/peerId 去重并绑定（不再按名字去重）；本机按 Player 引用识别，不与同名远程混
            var seenPeers = new HashSet<long>();
            var localEntries = new List<AdminTargetEntry>();
            var remoteEntries = new List<AdminTargetEntry>();
            for (int i = 0; i < all.Count; i++)
            {
                Player p = all[i];
                if (p == null) continue;
                string name = p.GetPlayerName();
                if (string.IsNullOrEmpty(name)) continue;
                long peerId = CoopSyncManager.PeerIdOf(p);
                if (peerId != 0L && !seenPeers.Add(peerId)) continue;
                bool isLocal = localPlayer != null && ReferenceEquals(p, localPlayer);
                var entry = new AdminTargetEntry { PlayerName = name, PeerId = peerId, IsLocal = isLocal };
                if (isLocal) localEntries.Add(entry);
                else remoteEntries.Add(entry);
            }
            // 本机置顶
            var entries = new List<AdminTargetEntry>(localEntries.Count + remoteEntries.Count);
            entries.AddRange(localEntries);
            entries.AddRange(remoteEntries);
            s_playerBindings = AdminTargetBindingRules.BuildBindings(entries);

            // 选中项按 peerId 恢复（刷新后不丢选中；未找到则回落本机/首项）
            int restored = AdminTargetBindingRules.IndexOfPeer(s_playerBindings, s_selectedPlayerPeerId);
            if (restored >= 0) s_selectedPlayerIndex = restored;
            else s_selectedPlayerIndex = s_playerBindings.Count > 0 ? 0 : -1;
            s_selectedPlayerPeerId = s_selectedPlayerIndex >= 0 ? s_playerBindings[s_selectedPlayerIndex].PeerId : 0L;

            var specs = new List<ListSpec>(s_playerBindings.Count);
            for (int i = 0; i < s_playerBindings.Count; i++)
            {
                int captured = i;
                AdminTargetBinding binding = s_playerBindings[i];
                specs.Add(new ListSpec
                {
                    Label = binding.DisplayLabel,
                    Meta = binding.IsLocal ? "本机（房主）" : "远程（仅在线队友 · 房主可远程操作）",
                    LabelColor = binding.IsLocal ? DdUiKit.NativePalette.Accent : DdUiKit.NativePalette.BodyText,
                    OnClick = delegate
                    {
                        s_selectedPlayerIndex = captured;
                        s_selectedPlayerPeerId = s_playerBindings[captured].PeerId;
                        RefreshTargetText();
                    }
                });
            }
            RebuildRows(s_playerRows, s_playerScroll, specs, 34f, LeftW, -1, false);
            RefreshTargetText();
        }

        private static void RefreshTargetText()
        {
            if (s_targetText == null) return;
            AdminTargetBinding binding = SelectedTargetBinding();
            if (binding == null || string.IsNullOrEmpty(binding.PlayerName))
            {
                s_targetText.text = "目标：未选择（默认本机）";
            }
            else if (binding.IsLocal)
            {
                s_targetText.text = "目标：本机（" + binding.DisplayLabel + "）";
            }
            else
            {
                s_targetText.text = "目标：" + binding.DisplayLabel + "（远程：仅房主可远程操作）";
                EnsureRemoteSnapshotQuery(binding);
            }
            RefreshRemoteSnapshotView();
        }

        /// <summary>A06-c：选中远程目标 → 触发只读快照查询（同 peer 节流 1 次/秒；查询挂起中不重发）。</summary>
        private static void EnsureRemoteSnapshotQuery(AdminTargetBinding binding)
        {
            if (binding == null || binding.IsLocal || binding.PeerId == 0L) return;
            if (AdminRemoteRuntime.IsSnapshotQueryPendingForPeer(binding.PeerId)) return;
            if (!s_snapshotThrottle.TryAcquire(binding.PeerId, Time.time)) return;
            s_snapshotQueryPeerId = binding.PeerId;
            s_snapshotQueryRequestedAt = Time.time;
            AdminRemoteRuntime.RequestSnapshotToPeer(binding.PeerId, binding.PlayerName, LocalPlayerName());
        }

        private static bool IsRemoteSnapshotTimedOut(long peerId)
        {
            if (peerId == 0L || s_snapshotQueryPeerId != peerId) return false;
            if (s_snapshotQueryRequestedAt < 0f) return false;
            if (AdminRemoteRuntime.IsSnapshotQueryPendingForPeer(peerId)) return false;
            return Time.time - s_snapshotQueryRequestedAt > AdminRemotePendingTable.DefaultTimeoutSeconds;
        }

        /// <summary>
        /// A06-c：远程快照区只读行（复用面板只读行样式 RebuildRows 非交互行，raycastTarget=false、无 Button、无 onClick）：
        /// 快照到达→武魂/等级/魂环年份/已学魂技（SoulSaveCodec.DecodeSkills）/冷却概要；未到→查询中…；超时→查询失败。
        /// </summary>
        private static void RefreshRemoteSnapshotView()
        {
            if (s_snapshotScroll == null) return;
            AdminTargetBinding binding = SelectedTargetBinding();
            AdminRemoteSnapshot snapshot = null;
            string stateKey;
            bool failed = false;
            bool waiting = false;
            if (binding == null || string.IsNullOrEmpty(binding.PlayerName))
            {
                stateKey = "none";
            }
            else if (binding.IsLocal)
            {
                stateKey = "local:" + binding.PeerId;
            }
            else if (binding.PeerId == 0L)
            {
                stateKey = "badpeer:" + binding.PlayerName;
                failed = true;
            }
            else if (AdminRemoteRuntime.TryGetRemoteSnapshotByPeer(binding.PeerId, out snapshot) && snapshot != null)
            {
                stateKey = "ready:" + binding.PeerId + ":" + snapshot.RequestId;
            }
            else if (IsRemoteSnapshotTimedOut(binding.PeerId))
            {
                stateKey = "failed:" + binding.PeerId;
                failed = true;
            }
            else
            {
                stateKey = "waiting:" + binding.PeerId;
                waiting = true;
            }
            if (stateKey == s_snapshotStateKey) return;
            s_snapshotStateKey = stateKey;

            var specs = new List<ListSpec>();
            if (stateKey == "none") specs.Add(ReadOnlySpec(AdminRemoteSnapshotFormatter.NoTargetText));
            else if (binding != null && binding.IsLocal) specs.Add(ReadOnlySpec(AdminRemoteSnapshotFormatter.LocalTargetText));
            else if (failed) specs.Add(ReadOnlySpec(AdminRemoteSnapshotFormatter.QueryFailedText));
            else if (waiting) specs.Add(ReadOnlySpec(AdminRemoteSnapshotFormatter.QueryWaitingText));
            else if (snapshot != null)
            {
                List<AdminRemoteSnapshotFormatter.Row> rows = AdminRemoteSnapshotFormatter.BuildRows(snapshot);
                for (int i = 0; i < rows.Count; i++)
                {
                    specs.Add(new ListSpec { Label = rows[i].Label, Meta = rows[i].Meta });
                }
            }
            RebuildRows(s_snapshotRows, s_snapshotScroll, specs, 30f, LeftW, -1, false);
        }

        private static ListSpec ReadOnlySpec(string text)
        {
            return new ListSpec { Label = text ?? "", Meta = "", LabelColor = DdUiKit.NativePalette.DimText };
        }

        private static void RefreshSouls()
        {
            s_soulDefs.Clear();
            for (int i = 0; i < WuhunData.All.Count; i++)
            {
                WuhunDef def = WuhunData.All[i];
                if (def == null || string.IsNullOrEmpty(def.Id)) continue;
                s_soulDefs.Add(def);
            }
            if (s_selectedSoulIndex < 0 || s_selectedSoulIndex >= s_soulDefs.Count)
            {
                s_selectedSoulIndex = s_soulDefs.Count > 0 ? 0 : -1;
            }

            var specs = new List<ListSpec>(s_soulDefs.Count);
            for (int i = 0; i < s_soulDefs.Count; i++)
            {
                int captured = i;
                WuhunDef def = s_soulDefs[i];
                specs.Add(new ListSpec
                {
                    // 主标签中文（单源 WuhunData.NameOf），代号降为 Meta——尘拍板 UI 小修
                    Label = WuhunData.NameOf(def.Id),
                    Meta = def.Id + " · " + (def.Category ?? ""),
                    // 点选即重建行：选中金底即时重画（闸门终核 1 行 minor）
                    OnClick = delegate { s_selectedSoulIndex = captured; RefreshSouls(); }
                });
            }
            RebuildRows(s_soulRows, s_soulScroll, specs, 30f, 400f, s_selectedSoulIndex, true);
            RefreshSoulSelText();
        }

        private static void RefreshSoulSelText()
        {
            if (s_soulSelText == null) return;
            WuhunDef def = SelectedSoulDef();
            s_soulSelText.text = def == null ? "未选择武魂" : "已选：" + def.Id + "　" + (def.Name ?? "");
        }

        private static void RefreshSkillRows()
        {
            List<LearnedSkill> learned = CurrentLearned();
            var specs = new List<ListSpec>();
            if (learned != null)
            {
                for (int i = 0; i < learned.Count; i++)
                {
                    int captured = i;
                    LearnedSkill s = learned[i];
                    if (s == null) continue;
                    specs.Add(new ListSpec
                    {
                        // 主标签中文名+中文类型（真身/主动/被动·槽N），代号/类型码降为 Meta
                        Label = s.DisplayName + "（" + TypeZh(s.Type) + " · 槽" + s.Slot + "）",
                        Meta = (string.IsNullOrEmpty(s.SkillId) ? s.WuhunId : s.SkillId) + " · 环" + s.RingYear,
                        RightLabel = "移除",
                        OnRightClick = OnRemoveSkill
                    });
                }
            }
            RebuildRows(s_skillRows, s_skillsScroll, specs, 30f, 400f, -1, false);
            if (s_opButtonsDisabled) ApplyOpWaitUi(true);
        }

        private static void RefreshAuditRows()
        {
            if (s_auditPathBadge != null)
            {
                s_auditPathBadge.gameObject.SetActive(string.IsNullOrEmpty(AdminAuditLog.ResolvePath()));
            }
            IReadOnlyList<string> lines = AdminAuditLog.RecentLines;
            var specs = new List<ListSpec>(lines.Count);
            for (int i = 0; i < lines.Count; i++)
            {
                specs.Add(new ListSpec
                {
                    Label = lines[i],
                    Meta = "",
                    LabelColor = DdUiKit.NativePalette.DimText
                });
            }
            RebuildRows(s_auditRows, s_auditScroll, specs, 26f, LeftW, -1, false);
        }

        private static void RefreshTemplatesTab()
        {
            s_templateDefs.Clear();
            List<SkillDefV3> defs;
            try { defs = SkillForgeLibraryStore.LoadAll(); }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[AdminPanel] 自定义定义库读取失败：" + e.Message);
                defs = new List<SkillDefV3>();
            }
            for (int i = 0; i < defs.Count; i++)
            {
                SkillDefV3 def = defs[i];
                if (def == null || string.IsNullOrEmpty(def.SkillId)) continue;
                s_templateDefs.Add(def);
            }

            var specs = new List<ListSpec>(s_templateDefs.Count);
            for (int i = 0; i < s_templateDefs.Count; i++)
            {
                SkillDefV3 def = s_templateDefs[i];
                specs.Add(new ListSpec
                {
                    // 主标签中文名（非空优先，空回落 SkillId），代号降为 Meta
                    Label = string.IsNullOrEmpty(def.Name) ? def.SkillId : def.Name,
                    Meta = def.SkillId + (string.IsNullOrEmpty(def.WuhunId) ? "" : " · " + def.WuhunId),
                    RightLabel = "另存为模板",
                    OnRightClick = OnSaveAsTemplate
                });
            }
            RebuildRows(s_templateRows, s_templateScroll, specs, 34f, 600f, -1, false);
        }

        // 通用行构建：可选交互（OnClick/右侧钮）行背景是按钮（hover 金调高亮、pressed 压下变暗）；
        // 选中行底色金调（RowSelectedBg）+ 主标签 Num 金；Name/Meta 分行（Name 上 Meta 下，不叠印）；
        // 非交互行（审计尾）不挂 Button、背景不挡点击。
        private static void RebuildRows(List<ListRow> rows, ScrollRect scroll, List<ListSpec> specs, float rowH, float listW, int selectedIndex, bool highlightSelected)
        {
            if (scroll == null || scroll.content == null) return;
            for (int i = 0; i < rows.Count; i++)
            {
                if (rows[i] != null && rows[i].Root != null) UnityEngine.Object.Destroy(rows[i].Root.gameObject);
            }
            rows.Clear();

            RectTransform content = scroll.content;
            content.sizeDelta = new Vector2(content.sizeDelta.x, Mathf.Max(specs.Count * rowH + 8f, 0f));
            for (int i = 0; i < specs.Count; i++)
            {
                ListSpec spec = specs[i];
                bool interactive = spec.OnClick != null || (!string.IsNullOrEmpty(spec.RightLabel) && spec.OnRightClick != null);
                bool hasRightBtn = !string.IsNullOrEmpty(spec.RightLabel) && spec.OnRightClick != null;
                var rowRoot = DdUiKit.NewRect(content, "Row" + i, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f));
                rowRoot.anchoredPosition = new Vector2(2f, -4f - i * rowH);
                rowRoot.sizeDelta = new Vector2(listW - 8f, rowH - 2f);
                // NativeScrollBox 的 VerticalLayoutGroup（childControlHeight=true）会把无 LayoutElement 的行压成 0 高
                var rowLayout = rowRoot.gameObject.AddComponent<LayoutElement>();
                rowLayout.preferredHeight = rowH - 2f;

                bool selected = highlightSelected && i == selectedIndex;
                Color baseBg = selected ? DdUiKit.UiReskin.SelRow : new Color(1f, 1f, 1f, 0.04f);   // B32：选中行 selRow（tokens §3）
                var bg = DdUiKit.NewImage(rowRoot, "Bg", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero,
                    baseBg, DdUiKit.RoundSprite(3f), Image.Type.Sliced, interactive);
                bg.rectTransform.anchorMin = Vector2.zero;
                bg.rectTransform.anchorMax = Vector2.one;
                bg.rectTransform.offsetMin = Vector2.zero;
                bg.rectTransform.offsetMax = Vector2.zero;

                Button rowBtn = null;
                if (interactive)
                {
                    var btn = rowRoot.gameObject.AddComponent<Button>();
                    btn.targetGraphic = bg;
                    btn.navigation = new Navigation { mode = Navigation.Mode.None };
                    ApplyFeedback(btn, baseBg);
                    if (spec.OnClick != null)
                    {
                        int captured = i;
                        btn.onClick.AddListener(delegate { spec.OnClick(captured); });
                    }
                    rowBtn = btn;
                }

                var nameText = DdUiKit.NativeText(rowRoot, "Name", new Vector2(6f, 0f), new Vector2(listW - 20f, 16f),
                    12, selected ? DdUiKit.NativePalette.Accent : spec.LabelColor, TextAnchor.MiddleLeft, false);
                if (nameText != null)
                {
                    nameText.text = spec.Label ?? "";
                    nameText.enableAutoSizing = false;
                    nameText.textWrappingMode = TextWrappingModes.NoWrap;
                    nameText.overflowMode = TextOverflowModes.Ellipsis;
                }
                if (!string.IsNullOrEmpty(spec.Meta))
                {
                    // Meta 分行（Name 下），与 Name 不叠印；右侧有动作钮时缩短宽度避让
                    float metaW = listW - 20f - (hasRightBtn ? 100f : 0f);
                    var metaText = DdUiKit.NativeText(rowRoot, "Meta", new Vector2(6f, 16f), new Vector2(metaW, 12f),
                        10, DdUiKit.NativePalette.DimText, TextAnchor.UpperLeft, false);
                    if (metaText != null)
                    {
                        metaText.text = spec.Meta;
                        metaText.enableAutoSizing = false;
                        metaText.textWrappingMode = TextWrappingModes.NoWrap;
                        metaText.overflowMode = TextOverflowModes.Ellipsis;
                    }
                }

                Button rowRightBtn = null;
                if (hasRightBtn)
                {
                    int captured = i;
                    var rightBtn = DdUiKit.NativeTab(rowRoot, "RightBtn", spec.RightLabel,
                        new Vector2(listW - 102f, 2f), new Vector2(92f, 24f), 10, out TMP_Text _);
                    if (rightBtn != null)
                    {
                        rightBtn.navigation = new Navigation { mode = Navigation.Mode.None };
                        rightBtn.onClick.AddListener(delegate { spec.OnRightClick(captured); });
                        ApplyFeedback(rightBtn, rightBtn.colors.normalColor);
                        rowRightBtn = rightBtn;
                    }
                }

                rows.Add(new ListRow { Root = rowRoot, Button = rowBtn, RightButton = rowRightBtn });
            }
        }

        // ============================================================================================
        // sortingOrder 动态抬升（齿轮 r5 范式：运行时读 InventoryGui 真实值，禁猜值；真实值日志留证）
        // ============================================================================================

        private static void RaiseSortingAboveInventory()
        {
            if (s_canvasGo == null) return;
            var gui = InventoryGui.instance;
            if (gui == null) return;
            Canvas guiCanvas;
            try { guiCanvas = gui.GetComponentInParent<Canvas>(); }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[AdminPanel] invGui canvas resolve failed: " + e.Message);
                return;
            }
            if (guiCanvas == null) return;
            var canvas = s_canvasGo.GetComponent<Canvas>();
            if (canvas == null) return;
            int target = PhantomChoiceSorting.Raise(guiCanvas.sortingOrder, PhantomChoiceSorting.Margin, PhantomChoiceSorting.Fallback);
            if (canvas.sortingOrder != target)
            {
                canvas.sortingOrder = target;
                DouluoPlugin.Log.LogInfo("[AdminPanel] sortingOrder=" + target
                    + " (invGui=" + guiCanvas.sortingOrder.ToString(CultureInfo.InvariantCulture) + ")");
            }
        }

        // ============================================================================================
        // 面板构建（独立全屏 Canvas，幂等；只建一次）
        // ============================================================================================

        private static void BuildPanel()
        {
            EnsureHost();
            if (s_built || s_canvasGo == null) return;

            s_overlay = DdUiKit.NewRect(s_canvasGo.transform, "AdminPanelOverlay", Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f));
            s_overlay.offsetMin = Vector2.zero;
            s_overlay.offsetMax = Vector2.zero;

            var backdrop = DdUiKit.NewBackdrop(s_overlay, "Backdrop", new Color(0f, 0f, 0f, 0.6f), true);
            var backdropBtn = backdrop.gameObject.AddComponent<Button>();
            backdropBtn.targetGraphic = backdrop;
            backdropBtn.onClick.AddListener(Close);
            s_backdropBtn = backdropBtn;

            s_panelRoot = DdUiKit.NewWoodCenteredPanel(s_overlay, "Panel", new Vector2(PanelW, PanelH), 5f, 4f);   // r27：木纹 + litpanel

            // B32：统一标题条（tokens §2：card 底 + cardBd 2px 金边 + 金标题 20 粗左对齐，中线 27）
            Text titleText;
            DdUiKit.NewTitleBar(s_panelRoot, PanelW, "服主管理", out titleText);

            var closeBtn = DdUiKit.NativeTab(s_panelRoot, "CloseBtn", "关闭",
                new Vector2(PanelW - 86f, 13f), new Vector2(64f, 28f), 12, out TMP_Text _);
            if (closeBtn != null)
            {
                closeBtn.navigation = new Navigation { mode = Navigation.Mode.None };
                closeBtn.onClick.AddListener(Close);
                ApplyFeedback(closeBtn, closeBtn.colors.normalColor);
                s_closeBtn = closeBtn;
            }

            DdUiKit.NativeDivider(s_panelRoot, "DivTitle", new Vector2(LeftX, 52f), PanelW - LeftX * 2f);

            // 页签行（B32：标题条下移 12 → y=58、高 28）
            s_tabOps = DdUiKit.NativeTab(s_panelRoot, "TabOps", "管理操作",
                new Vector2(LeftX, 58f), new Vector2(130f, 28f), 13, out s_tabOpsLabel);
            if (s_tabOps != null)
            {
                s_tabOps.navigation = new Navigation { mode = Navigation.Mode.None };
                s_tabOps.onClick.AddListener(delegate { ShowTab(TabOps); });
                ApplyFeedback(s_tabOps, s_tabOps.colors.normalColor);
            }
            s_tabTemplates = DdUiKit.NativeTab(s_panelRoot, "TabTemplates", "模板库",
                new Vector2(LeftX + 138f, 58f), new Vector2(130f, 28f), 13, out s_tabTemplatesLabel);
            if (s_tabTemplates != null)
            {
                s_tabTemplates.navigation = new Navigation { mode = Navigation.Mode.None };
                s_tabTemplates.onClick.AddListener(delegate { ShowTab(TabTemplates); });
                ApplyFeedback(s_tabTemplates, s_tabTemplates.colors.normalColor);
            }
            s_tabWorlds = DdUiKit.NativeTab(s_panelRoot, "TabWorlds", "世界档案",
                new Vector2(LeftX + 276f, 58f), new Vector2(130f, 28f), 13, out s_tabWorldsLabel);
            if (s_tabWorlds != null)
            {
                s_tabWorlds.navigation = new Navigation { mode = Navigation.Mode.None };
                s_tabWorlds.onClick.AddListener(delegate { ShowTab(TabWorlds); });
                ApplyFeedback(s_tabWorlds, s_tabWorlds.colors.normalColor);
            }
            s_tabAudit = DdUiKit.NativeTab(s_panelRoot, "TabAudit", L.T("admin_tab_audit"),
                new Vector2(LeftX + 414f, 58f), new Vector2(130f, 28f), 13, out s_tabAuditLabel);
            if (s_tabAudit != null)
            {
                s_tabAudit.navigation = new Navigation { mode = Navigation.Mode.None };
                s_tabAudit.onClick.AddListener(delegate { ShowTab(TabAudit); });
                ApplyFeedback(s_tabAudit, s_tabAudit.colors.normalColor);
            }

            // 页签内容容器
            // B32：页签行下移 12 ⇒ 三个页内容根同步下移（y=-98、高 PanelH-106=614；内容最底 Ops 588 / Worlds 584 仍在内）
            s_rootOps = DdUiKit.NewRect(s_panelRoot, "RootOps", new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f));
            s_rootOps.anchoredPosition = new Vector2(LeftX, -98f);
            s_rootOps.sizeDelta = new Vector2(PanelW - LeftX * 2f, PanelH - 106f);

            s_rootTemplates = DdUiKit.NewRect(s_panelRoot, "RootTemplates", new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f));
            s_rootTemplates.anchoredPosition = new Vector2(LeftX, -98f);
            s_rootTemplates.sizeDelta = new Vector2(PanelW - LeftX * 2f, PanelH - 106f);

            s_rootWorlds = DdUiKit.NewRect(s_panelRoot, "RootWorlds", new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f));
            s_rootWorlds.anchoredPosition = new Vector2(LeftX, -98f);
            s_rootWorlds.sizeDelta = new Vector2(PanelW - LeftX * 2f, PanelH - 106f);

            s_rootAudit = DdUiKit.NewRect(s_panelRoot, "RootAudit", new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f));
            s_rootAudit.anchoredPosition = new Vector2(LeftX, -98f);
            s_rootAudit.sizeDelta = new Vector2(PanelW - LeftX * 2f, PanelH - 106f);

            BuildOpsTab();
            BuildTemplatesTab();
            BuildWorldsTab();
            AdminPanelAuditTab.Build(s_rootAudit);
            BuildRebindOverlay();
            BuildConfirmOverlay();

            s_built = true;
            s_canvasGo.SetActive(false);
        }

        // ---------- 居中二次确认遮罩（AwakenPanel.BuildConfirmOverlay 同构：遮罩+居中盒+确认/取消两钮，置顶同层） ----------

        private static void BuildConfirmOverlay()
        {
            s_confirmOverlay = new GameObject("ConfirmOverlay", typeof(RectTransform));
            var rt = s_confirmOverlay.GetComponent<RectTransform>();
            rt.SetParent(s_overlay, false);
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            rt.SetAsLastSibling();

            DdUiKit.NewBackdrop(s_confirmOverlay.transform, "ConfirmBackdrop", new Color(0f, 0f, 0f, 0.82f), true);

            var box = DdUiKit.NewWoodCenteredPanel(s_confirmOverlay.transform, "ConfirmBox", new Vector2(560f, 280f), 5f, 4f);   // r27
            DdUiKit.PaintDialogBox(box);   // B32：弹窗盒 card + cardBd 2px（tokens §3）
            s_confirmTitle = DdUiKit.NativeText(box, "Title", new Vector2(20f, 16f), new Vector2(520f, 30f),
                20, DdUiKit.UiReskin.Gold, TextAnchor.MiddleCenter, false);
            if (s_confirmTitle != null) s_confirmTitle.fontStyle = FontStyles.Bold;
            s_confirmBody = DdUiKit.NativeText(box, "Body", new Vector2(20f, 56f), new Vector2(520f, 110f),
                15, DdUiKit.UiReskin.SubWarm, TextAnchor.UpperCenter, false);
            if (s_confirmBody != null)
            {
                s_confirmBody.enableAutoSizing = false;
                s_confirmBody.textWrappingMode = TextWrappingModes.Normal;
            }

            var yesBtn = DdUiKit.NewGlassButton(box, "BtnConfirmYes", new Vector2(-120f, -100f), new Vector2(200f, 44f),
                "确认执行", 16, true);
            if (yesBtn != null)
            {
                yesBtn.onClick.AddListener(OnConfirmYes);
                DdUiKit.PaintPrimaryButton(yesBtn);   // B32：确认 = 主按钮（btnPri + gold 2px + white 粗）
                ApplyFeedback(yesBtn, Color.white);   // ColorBlock 回到中性白底（乘色不压暗）
                s_confirmYesBtn = yesBtn;
            }
            var noBtn = DdUiKit.NewGlassButton(box, "BtnConfirmNo", new Vector2(120f, -100f), new Vector2(200f, 44f),
                "取消", 16, false);
            if (noBtn != null)
            {
                noBtn.onClick.AddListener(OnConfirmNo);
                DdUiKit.PaintSecondaryButton(noBtn);   // B32：取消 = 次按钮（btnDark + goldDim 1px + gold）
                ApplyFeedback(noBtn, Color.white);
                s_confirmNoBtn = noBtn;
            }

            s_confirmOverlay.SetActive(false);
        }

        private static void BuildOpsTab()
        {
            // ---- 左列：目标玩家 + 最近管理操作 ----
            var targetLabel = DdUiKit.NativeText(s_rootOps, "TargetLabel", new Vector2(0f, 0f), new Vector2(200f, 18f),
                13, DdUiKit.UiReskin.Ink, TextAnchor.MiddleLeft, false);
            if (targetLabel != null) targetLabel.text = "目标玩家";

            RectTransform playerContent;
            s_playerScroll = DdUiKit.NativeScrollBox(s_rootOps, "PlayerScroll",
                new Vector2(0f, 18f), new Vector2(LeftW, 190f), 4f, 4f, 4f, out playerContent,
                DdUiKit.NativePalette.ScrollWoodFill, plainEdge: true);
            s_playerScroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
            s_playerScroll.scrollSensitivity = 40f;

            s_targetText = DdUiKit.NativeText(s_rootOps, "TargetText", new Vector2(0f, 214f), new Vector2(LeftW, 18f),
                11, DdUiKit.UiReskin.Ink, TextAnchor.MiddleLeft, false);

            // A06-c：远程队友快照区（只读文本行；不入 uiprobe 目录，端内人工验收）
            var snapshotLabel = DdUiKit.NativeText(s_rootOps, "SnapshotLabel", new Vector2(0f, 238f), new Vector2(200f, 18f),
                13, DdUiKit.UiReskin.Ink, TextAnchor.MiddleLeft, false);
            if (snapshotLabel != null) snapshotLabel.text = "队友快照（只读）";

            RectTransform snapshotContent;
            s_snapshotScroll = DdUiKit.NativeScrollBox(s_rootOps, "SnapshotScroll",
                new Vector2(0f, 260f), new Vector2(LeftW, 160f), 4f, 4f, 4f, out snapshotContent,
                DdUiKit.NativePalette.ScrollWoodFill, plainEdge: true);
            s_snapshotScroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
            s_snapshotScroll.scrollSensitivity = 40f;

            var auditLabel = DdUiKit.NativeText(s_rootOps, "AuditLabel", new Vector2(0f, 428f), new Vector2(200f, 18f),
                13, DdUiKit.UiReskin.Ink, TextAnchor.MiddleLeft, false);
            if (auditLabel != null) auditLabel.text = "最近管理操作（新在前）";

            // A-4：审计落盘路径不可用时显角标（仅解析失败时可见，轻量）
            s_auditPathBadge = DdUiKit.NativeText(s_rootOps, "AuditPathBadge", new Vector2(208f, 428f), new Vector2(120f, 18f),
                11, DdUiKit.UiReskin.InkRed, TextAnchor.MiddleLeft, false);
            if (s_auditPathBadge != null)
            {
                s_auditPathBadge.text = "落盘不可用";
                s_auditPathBadge.gameObject.SetActive(false);
            }

            RectTransform auditContent;
            s_auditScroll = DdUiKit.NativeScrollBox(s_rootOps, "AuditScroll",
                new Vector2(0f, 448f), new Vector2(LeftW, 176f), 4f, 4f, 4f, out auditContent,
                DdUiKit.NativePalette.ScrollWoodFill, plainEdge: true);
            s_auditScroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
            s_auditScroll.scrollSensitivity = 40f;

            // ---- 右列：换魂 / 加环加技 / 清技 ----
            var soulLabel = DdUiKit.NativeText(s_rootOps, "SoulLabel", new Vector2(RightX, 0f), new Vector2(400f, 18f),
                13, DdUiKit.UiReskin.Ink, TextAnchor.MiddleLeft, false);
            if (soulLabel != null) soulLabel.text = "换魂（技能+魂环+冷却全清，01 原子序列）";

            RectTransform soulContent;
            s_soulScroll = DdUiKit.NativeScrollBox(s_rootOps, "SoulScroll",
                new Vector2(RightX, 18f), new Vector2(400f, 190f), 4f, 4f, 4f, out soulContent,
                DdUiKit.NativePalette.ScrollWoodFill, plainEdge: true);
            s_soulScroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
            s_soulScroll.scrollSensitivity = 40f;

            var switchBtn = DdUiKit.NativeTab(s_rootOps, "SwitchBtn", "执行换魂",
                new Vector2(RightX + 412f, 18f), new Vector2(166f, 30f), 12, out TMP_Text _);
            if (switchBtn != null)
            {
                switchBtn.navigation = new Navigation { mode = Navigation.Mode.None };
                switchBtn.onClick.AddListener(OnSwitchSoul);
                ApplyFeedback(switchBtn, switchBtn.colors.normalColor);
                s_switchSoulBtn = switchBtn;
            }

            s_soulSelText = DdUiKit.NativeText(s_rootOps, "SoulSelText", new Vector2(RightX, 214f), new Vector2(400f, 18f),
                11, DdUiKit.UiReskin.Ink, TextAnchor.MiddleLeft, false);

            DdUiKit.NativeDivider(s_rootOps, "DivOps1", new Vector2(RightX, 240f), RightW);

            var ringLabel = DdUiKit.NativeText(s_rootOps, "RingLabel", new Vector2(RightX, 248f), new Vector2(400f, 18f),
                13, DdUiKit.UiReskin.Ink, TextAnchor.MiddleLeft, false);
            if (ringLabel != null) ringLabel.text = "加环 / 加技（管理员语义：跳过等级门槛、震荡期仍拒绝）";

            // B34：120 宽放不下占位「年份 100-999999」（折两行溢出）⇒ 加宽到 160（右列 RightW=578 富余），按钮右移 40。
            s_yearField = BuildInputField(s_rootOps, "YearField", new Vector2(RightX, 268f), new Vector2(160f, 28f),
                "年份 " + AdminPanelRules.MinRingYear + "-" + AdminPanelRules.MaxRingYear);
            var ringBtn = DdUiKit.NativeTab(s_rootOps, "RingBtn", "加环",
                new Vector2(RightX + 170f, 268f), new Vector2(90f, 28f), 12, out TMP_Text _);
            if (ringBtn != null)
            {
                ringBtn.navigation = new Navigation { mode = Navigation.Mode.None };
                ringBtn.onClick.AddListener(OnAddRing);
                ApplyFeedback(ringBtn, ringBtn.colors.normalColor);
                s_addRingBtn = ringBtn;
            }

            s_countField = BuildInputField(s_rootOps, "CountField", new Vector2(RightX, 304f), new Vector2(90f, 28f),
                "数量 1-" + SkillSlotRules.MaxSlots);
            s_chipAuto = DdUiKit.NativeTab(s_rootOps, "ChipAuto", "自动",
                new Vector2(RightX + 100f, 304f), new Vector2(54f, 28f), 11, out s_chipAutoLabel);
            if (s_chipAuto != null)
            {
                s_chipAuto.navigation = new Navigation { mode = Navigation.Mode.None };
                s_chipAuto.onClick.AddListener(delegate { s_forceType = ""; RefreshTypeChips(); });
                ApplyFeedback(s_chipAuto, s_chipAuto.colors.normalColor);
            }
            s_chipActive = DdUiKit.NativeTab(s_rootOps, "ChipActive", "主动",
                new Vector2(RightX + 162f, 304f), new Vector2(54f, 28f), 11, out s_chipActiveLabel);
            if (s_chipActive != null)
            {
                s_chipActive.navigation = new Navigation { mode = Navigation.Mode.None };
                s_chipActive.onClick.AddListener(delegate { s_forceType = "active"; RefreshTypeChips(); });
                ApplyFeedback(s_chipActive, s_chipActive.colors.normalColor);
            }
            s_chipPassive = DdUiKit.NativeTab(s_rootOps, "ChipPassive", "被动",
                new Vector2(RightX + 224f, 304f), new Vector2(54f, 28f), 11, out s_chipPassiveLabel);
            if (s_chipPassive != null)
            {
                s_chipPassive.navigation = new Navigation { mode = Navigation.Mode.None };
                s_chipPassive.onClick.AddListener(delegate { s_forceType = "passive"; RefreshTypeChips(); });
                ApplyFeedback(s_chipPassive, s_chipPassive.colors.normalColor);
            }
            var learnBtn = DdUiKit.NativeTab(s_rootOps, "LearnBtn", "加技",
                new Vector2(RightX + 290f, 304f), new Vector2(90f, 28f), 12, out TMP_Text _);
            if (learnBtn != null)
            {
                learnBtn.navigation = new Navigation { mode = Navigation.Mode.None };
                learnBtn.onClick.AddListener(OnLearnSkills);
                ApplyFeedback(learnBtn, learnBtn.colors.normalColor);
                s_learnBtn = learnBtn;
            }

            s_nameField = BuildInputField(s_rootOps, "NameField", new Vector2(RightX, 340f), new Vector2(200f, 28f), "按名加技：技能名");
            var learnByNameBtn = DdUiKit.NativeTab(s_rootOps, "LearnByNameBtn", "按名加技",
                new Vector2(RightX + 210f, 340f), new Vector2(100f, 28f), 12, out TMP_Text _);
            if (learnByNameBtn != null)
            {
                learnByNameBtn.navigation = new Navigation { mode = Navigation.Mode.None };
                learnByNameBtn.onClick.AddListener(OnLearnByName);
                ApplyFeedback(learnByNameBtn, learnByNameBtn.colors.normalColor);
                s_learnByNameBtn = learnByNameBtn;
            }

            s_xpField = BuildInputField(s_rootOps, "XpField", new Vector2(RightX, 376f), new Vector2(200f, 28f),
                "给经验：" + AdminPanelRules.MinGrantXp + "-" + AdminPanelRules.MaxGrantXp);
            var xpBtn = DdUiKit.NativeTab(s_rootOps, "GrantXpBtn", "给经验",
                new Vector2(RightX + 210f, 376f), new Vector2(100f, 28f), 12, out TMP_Text _);
            if (xpBtn != null)
            {
                xpBtn.navigation = new Navigation { mode = Navigation.Mode.None };
                xpBtn.onClick.AddListener(OnGrantXp);
                ApplyFeedback(xpBtn, xpBtn.colors.normalColor);
                s_grantXpBtn = xpBtn;
            }

            DdUiKit.NativeDivider(s_rootOps, "DivOps2", new Vector2(RightX, 412f), RightW);

            var clearLabel = DdUiKit.NativeText(s_rootOps, "ClearLabel", new Vector2(RightX, 420f), new Vector2(400f, 18f),
                13, DdUiKit.UiReskin.Ink, TextAnchor.MiddleLeft, false);
            if (clearLabel != null) clearLabel.text = "清技（按玩家全清 / 按技能移除）";

            var clearAllBtn = DdUiKit.NativeTab(s_rootOps, "ClearAllBtn", "清空全部魂技",
                new Vector2(RightX, 440f), new Vector2(130f, 30f), 12, out TMP_Text _);
            if (clearAllBtn != null)
            {
                clearAllBtn.navigation = new Navigation { mode = Navigation.Mode.None };
                clearAllBtn.onClick.AddListener(OnClearAllSkills);
                ApplyFeedback(clearAllBtn, clearAllBtn.colors.normalColor);
                s_clearAllBtn = clearAllBtn;
            }

            RectTransform skillContent;
            s_skillsScroll = DdUiKit.NativeScrollBox(s_rootOps, "SkillsScroll",
                new Vector2(RightX, 478f), new Vector2(400f, 110f), 4f, 4f, 4f, out skillContent,
                DdUiKit.NativePalette.ScrollWoodFill, plainEdge: true);
            s_skillsScroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
            s_skillsScroll.scrollSensitivity = 40f;

            RefreshTypeChips();
        }

        private static void RefreshTypeChips()
        {
            DdUiKit.SetTabSelected(s_chipAuto, s_chipAutoLabel, s_forceType == "");
            DdUiKit.SetTabSelected(s_chipActive, s_chipActiveLabel, s_forceType == "active");
            DdUiKit.SetTabSelected(s_chipPassive, s_chipPassiveLabel, s_forceType == "passive");
        }

        // ============================================================================================
        // A06-c 面板 UI 拍子（DouluoDalu.Update 在 AdminRemoteRuntime.Tick 之后调用）：
        //   ① 等待态轮询：挂起数清零（回执/超时已被运行时回收）→ 恢复操作按钮 + 刷新审计尾；
        //   ② 远程快照轮询：快照到达/超时在已开面板即时重画（纯读取，不改状态机）。
        // ============================================================================================

        /// <summary>A06-c 面板 UI 拍子：纯读取轮询（等待态/快照）；面板未构建即返回。</summary>
        public static void Tick()
        {
            if (!s_built) return;
            AdminWaitTransition transition = s_waitState.Poll(AdminRemoteRuntime.PendingOpCount, Time.time);
            if (transition == AdminWaitTransition.Settled)
            {
                ApplyOpWaitUi(false);
                RefreshAuditRows();
                // 操作完成（回执/超时）：选中同一远程目标时强制重查快照（清该 peer 节流窗，结果到达后重画）
                AdminTargetBinding selected = SelectedTargetBinding();
                if (selected != null && !selected.IsLocal && selected.PeerId != 0L)
                {
                    s_snapshotThrottle.Forget(selected.PeerId);
                    if (s_canvasGo != null && s_canvasGo.activeSelf) EnsureRemoteSnapshotQuery(selected);
                }
            }
            if (s_canvasGo != null && s_canvasGo.activeSelf)
            {
                RefreshRemoteSnapshotView();
            }
            AdminPanelAuditTab.Tick();
        }

        /// <summary>A06-c 等待态 UI：禁用/恢复全部可发远程操作按钮（6 个操作按钮含 A06-e 给经验 + 已学魂技行内「移除」右钮）。</summary>
        private static void ApplyOpWaitUi(bool disabled)
        {
            s_opButtonsDisabled = disabled;
            if (s_switchSoulBtn != null) s_switchSoulBtn.interactable = !disabled;
            if (s_addRingBtn != null) s_addRingBtn.interactable = !disabled;
            if (s_learnBtn != null) s_learnBtn.interactable = !disabled;
            if (s_learnByNameBtn != null) s_learnByNameBtn.interactable = !disabled;
            if (s_grantXpBtn != null) s_grantXpBtn.interactable = !disabled;
            if (s_clearAllBtn != null) s_clearAllBtn.interactable = !disabled;
            for (int i = 0; i < s_skillRows.Count; i++)
            {
                ListRow row = s_skillRows[i];
                if (row != null && row.RightButton != null) row.RightButton.interactable = !disabled;
            }
        }

        private static void BuildTemplatesTab()
        {
            var info = DdUiKit.NativeText(s_rootTemplates, "Info", new Vector2(0f, 0f), new Vector2(640f, 20f),
                12, DdUiKit.UiReskin.InkDim, TextAnchor.MiddleLeft, false);
            if (info != null) info.text = "模板库治理：浏览/启用/禁用/审核本体归 14 单技能库页签；本页只提供入口与「另存为模板」动作。";

            // 入口搬家（02）：技能库治理入口从技能子页签搬进本面板「模板库」页签（点击打开 14 单独立面板）
            SkillLibraryAdminPanel.BuildEntry(s_rootTemplates);

            var saveAsLabel = DdUiKit.NativeText(s_rootTemplates, "SaveAsLabel", new Vector2(0f, 40f), new Vector2(700f, 18f),
                13, DdUiKit.UiReskin.Ink, TextAnchor.MiddleLeft, false);
            if (saveAsLabel != null) saveAsLabel.text = "另存为模板（自定义技能一键提升，H5 模板发现三来源③）";

            RectTransform templateContent;
            s_templateScroll = DdUiKit.NativeScrollBox(s_rootTemplates, "TemplateScroll",
                new Vector2(0f, 60f), new Vector2(600f, 320f), 4f, 4f, 4f, out templateContent,
                DdUiKit.NativePalette.ScrollWoodFill, plainEdge: true);
            s_templateScroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
            s_templateScroll.scrollSensitivity = 40f;

            var note = DdUiKit.NativeText(s_rootTemplates, "Note", new Vector2(0f, 392f), new Vector2(900f, 20f),
                11, DdUiKit.UiReskin.InkDim, TextAnchor.MiddleLeft, false);
            if (note != null) note.text = "模板写入 BepInEx/config/skillforge-templates/（SkillForgeTemplateStore 单源）；无自定义技能时列表为空。";
        }

        private static void ShowTab(int tab)
        {
            s_activeTab = tab;
            if (s_rootOps != null) s_rootOps.gameObject.SetActive(tab == TabOps);
            if (s_rootTemplates != null) s_rootTemplates.gameObject.SetActive(tab == TabTemplates);
            if (s_rootWorlds != null) s_rootWorlds.gameObject.SetActive(tab == TabWorlds);
            if (s_rootAudit != null) s_rootAudit.gameObject.SetActive(tab == TabAudit);
            DdUiKit.SetTabSelected(s_tabOps, s_tabOpsLabel, tab == TabOps);
            DdUiKit.SetTabSelected(s_tabTemplates, s_tabTemplatesLabel, tab == TabTemplates);
            DdUiKit.SetTabSelected(s_tabWorlds, s_tabWorldsLabel, tab == TabWorlds);
            DdUiKit.SetTabSelected(s_tabAudit, s_tabAuditLabel, tab == TabAudit);
            if (tab == TabTemplates) RefreshTemplatesTab();
            else if (tab == TabWorlds) RefreshWorldsTab();
            else if (tab == TabAudit) AdminPanelAuditTab.Refresh();
            else RefreshOpsTab();
        }

        // ============================================================================================
        // 世界档案页签（第 3 页签；mp-world-store / spec-world-profiles-ui §4.3）
        //   · 列表 + 4 颗行钮（解绑 / 清除档案 / 改绑·继承 / 清除该账号全部）；
        //   · 不可逆三操作均经 s_confirmOverlay 二次确认（改绑先弹木色选择弹窗，再叠确认弹窗）；
        //   · 文案单源在 Core 的 WorldProfileAdminRules（UI 只引用不拼字符串）；写操作全部走 WorldProfileAdminHost。
        // ============================================================================================

        private static void BuildWorldsTab()
        {
            s_worldHeaderText = DdUiKit.NativeText(s_rootWorlds, "WorldHeader", new Vector2(14f, 4f), new Vector2(600f, 22f),
                15, DdUiKit.UiReskin.Ink, TextAnchor.MiddleLeft, false);
            if (s_worldHeaderText != null) s_worldHeaderText.text = WorldProfileAdminRules.HeaderLineZh(0);

            // 范围说明行（监工补·尘拍 2026-12-20）：只管理本 Mod 成长数据；原版角色文件不受影响
            var scopeNote = DdUiKit.NativeText(s_rootWorlds, "WorldScopeNote", new Vector2(14f, 26f), new Vector2(760f, 18f),
                11, DdUiKit.UiReskin.InkDim, TextAnchor.MiddleLeft, false);
            if (scopeNote != null) scopeNote.text = WorldProfileAdminRules.ScopeNoteZh;

            s_worldStatusText = DdUiKit.NativeText(s_rootWorlds, "WorldStatus", new Vector2(768f, 4f), new Vector2(146f, 22f),
                13, DdUiKit.UiReskin.GreenLt, TextAnchor.MiddleRight, false);
            if (s_worldStatusText != null) s_worldStatusText.text = WorldProfileAdminRules.NotReadyLabelZh;

            // 列头（静态，7 枚；y=52 为范围说明行腾位）
            string[] headers =
            {
                WorldProfileAdminRules.ColumnOrdinalZh, WorldProfileAdminRules.ColumnNameZh,
                WorldProfileAdminRules.ColumnPlayerIdZh, WorldProfileAdminRules.ColumnTrustZh,
                WorldProfileAdminRules.ColumnLevelZh, WorldProfileAdminRules.ColumnLastSeenZh,
                WorldProfileAdminRules.ColumnStateZh
            };
            float[] headerX = { 14f, 58f, 138f, 268f, 400f, 620f, 730f };
            float[] headerW = { 40f, 78f, 126f, 126f, 100f, 100f, 60f };
            for (int i = 0; i < headers.Length; i++)
            {
                var col = DdUiKit.NativeText(s_rootWorlds, "WorldCol" + i, new Vector2(headerX[i], 52f), new Vector2(headerW[i], 16f),
                    11, DdUiKit.UiReskin.InkDim, TextAnchor.MiddleLeft, false);
                if (col != null) col.text = headers[i];
            }

            RectTransform worldContent;
            s_worldScroll = DdUiKit.NativeScrollBox(s_rootWorlds, "WorldScroll",
                new Vector2(0f, 70f), new Vector2(928f, 466f), 4f, 4f, 4f, out worldContent,
                DdUiKit.NativePalette.ScrollWoodFill, plainEdge: true);
            s_worldScroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
            s_worldScroll.scrollSensitivity = 40f;

            var footer1 = DdUiKit.NativeText(s_rootWorlds, "WorldFooter1", new Vector2(0f, 544f), new Vector2(800f, 20f),
                12, DdUiKit.UiReskin.InkDim, TextAnchor.MiddleLeft, false);
            if (footer1 != null) footer1.text = WorldProfileAdminRules.FooterNoteZh;
            var footer2 = DdUiKit.NativeText(s_rootWorlds, "WorldFooter2", new Vector2(0f, 564f), new Vector2(800f, 20f),
                11, DdUiKit.UiReskin.InkDim, TextAnchor.MiddleLeft, false);
            if (footer2 != null) footer2.text = WorldProfileAdminRules.FooterSubNoteZh;

            s_worldRefreshBtn = DdUiKit.NativeTab(s_rootWorlds, "WorldRefreshBtn", WorldProfileAdminRules.RefreshLabelZh,
                new Vector2(848f, 544f), new Vector2(80f, 28f), 12, out TMP_Text _);
            if (s_worldRefreshBtn != null)
            {
                s_worldRefreshBtn.navigation = new Navigation { mode = Navigation.Mode.None };
                s_worldRefreshBtn.onClick.AddListener(RefreshWorldsTab);
                ApplyFeedback(s_worldRefreshBtn, s_worldRefreshBtn.colors.normalColor);
                DdUiKit.SetTabButtonColors(s_worldRefreshBtn, WorldBtnUnbindBg, WorldBtnUnbindFrame);
                DdUiKit.PinTabLabelColor(s_worldRefreshBtn, WorldBtnUnbindText);
            }
        }

        private static void RefreshWorldsTab()
        {
            List<WorldProfileRow> rows = WorldProfileAdminHost.BuildRowsView();
            string detail = WorldProfileAdminHost.StatusDetailZh();
            if (s_worldHeaderText != null)
            {
                s_worldHeaderText.text = WorldProfileAdminRules.HeaderLineZh(rows.Count)
                    + (string.IsNullOrEmpty(detail) ? "" : "  ·  " + detail);
            }
            if (s_worldStatusText != null)
            {
                s_worldStatusText.text = WorldProfileAdminHost.StatusLabelZh();
                s_worldStatusText.color = DdUiKit.K(WorldProfileAdminHost.CanManage()
                    ? DdUiKit.UiReskin.GreenLt : DdUiKit.UiReskin.InkRed);   // B32：木面绿/红字改浅底可读档
            }
            if (s_worldRefreshBtn != null) s_worldRefreshBtn.interactable = true;
            RebuildWorldRows(rows);
        }

        /// <summary>世界档案行内文字（左对齐、单行省略）。</summary>
        private static void WorldRowText(RectTransform parent, string name, float x, float y, float w, float h,
            int fontSize, Color color, string text, bool bold = false)
        {
            var t = DdUiKit.NativeText(parent, name, new Vector2(x, y), new Vector2(w, h), fontSize, color, TextAnchor.MiddleLeft, false);
            if (t == null) return;
            t.text = text ?? "";
            if (bold) t.fontStyle = FontStyles.Bold;
            t.enableAutoSizing = false;
            t.textWrappingMode = TextWrappingModes.NoWrap;
            t.overflowMode = TextOverflowModes.Ellipsis;
        }

        /// <summary>归属徽章（胶囊底 + 居中粗体字；底取既有玻璃色，字色 trusted=Good / !trusted=Label）。</summary>
        private static void WorldTrustBadge(RectTransform parent, float x, float y, float w, float h, bool trusted, string text)
        {
            DdUiKit.NewImage(parent, "TrustBadgeBg", new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(x, -y), new Vector2(w, h),
                DdUiKit.UiReskin.ChipBg, DdUiKit.RoundSprite(8f), Image.Type.Sliced, false);   // B32：深 chip 底（浅底亮字对比不够）
            var t = DdUiKit.NativeText(parent, "TrustBadgeText", new Vector2(x, y), new Vector2(w, h), 13,
                trusted ? DdUiKit.UiReskin.OkLt : DdUiKit.UiReskin.Gold, TextAnchor.MiddleCenter, false);
            if (t == null) return;
            t.text = text ?? "";
            t.fontStyle = FontStyles.Bold;
            t.enableAutoSizing = false;
        }

        private static void RebuildWorldRows(List<WorldProfileRow> rows)
        {
            if (s_worldScroll == null || s_worldScroll.content == null) return;
            for (int i = 0; i < s_worldRowRoots.Count; i++)
            {
                if (s_worldRowRoots[i] != null) UnityEngine.Object.Destroy(s_worldRowRoots[i]);
            }
            s_worldRowRoots.Clear();

            RectTransform content = s_worldScroll.content;
            if (rows == null || rows.Count == 0)
            {
                var empty = DdUiKit.NativeText(content, "WorldEmpty", new Vector2(10f, 8f), new Vector2(600f, 22f),
                    12, DdUiKit.NativePalette.DimText, TextAnchor.MiddleLeft, false);
                if (empty != null) empty.text = WorldProfileAdminRules.EmptyListZh;
                content.sizeDelta = new Vector2(content.sizeDelta.x, 40f);
                return;
            }

            content.sizeDelta = new Vector2(content.sizeDelta.x, rows.Count * 104f + 8f);
            bool canManage = WorldProfileAdminHost.CanManage();
            for (int i = 0; i < rows.Count; i++)
            {
                WorldProfileRow row = rows[i];
                var rowRoot = DdUiKit.NewRect(content, "WRow" + i, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f));
                rowRoot.anchoredPosition = new Vector2(2f, -4f - i * 104f);
                rowRoot.sizeDelta = new Vector2(920f, 98f);
                // NativeScrollBox 的 VerticalLayoutGroup（childControlHeight=true）会把无 LayoutElement 的行压成 0 高
                var rowLayout = rowRoot.gameObject.AddComponent<LayoutElement>();
                rowLayout.preferredHeight = 98f;

                var bg = DdUiKit.NewImage(rowRoot, "Bg", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero,
                    new Color(1f, 1f, 1f, 0.04f), DdUiKit.RoundSprite(3f), Image.Type.Sliced, false);
                bg.rectTransform.anchorMin = Vector2.zero;
                bg.rectTransform.anchorMax = Vector2.one;
                bg.rectTransform.offsetMin = Vector2.zero;
                bg.rectTransform.offsetMax = Vector2.zero;

                WorldRowText(rowRoot, "Idx", 8f, 10f, 40f, 22f, 16, DdUiKit.NativePalette.BodyText,
                    "#" + row.Ordinal.ToString(CultureInfo.InvariantCulture), true);
                WorldRowText(rowRoot, "Name", 46f, 8f, 150f, 22f, 16, DdUiKit.NativePalette.Accent, row.DisplayName, true);
                WorldRowText(rowRoot, "Pid", 200f, 10f, 124f, 20f, 12, DdUiKit.NativePalette.DimText,
                    WorldProfileAdminRules.PlayerIdTextZh(row.PlayerId));
                WorldTrustBadge(rowRoot, 330f, 8f, 110f, 24f, row.Trusted, row.TrustedLabelZh);
                WorldRowText(rowRoot, "Lv", 470f, 10f, 60f, 22f, 15, DdUiKit.NativePalette.BodyText,
                    WorldProfileAdminRules.LvTextZh(row.Level));
                WorldRowText(rowRoot, "Bind", 730f, 10f, 70f, 22f, 14, DdUiKit.NativePalette.BodyText, row.BindingLabelZh);
                if (!string.IsNullOrEmpty(row.ConflictBadgeZh))
                {
                    WorldRowText(rowRoot, "Conflict", 800f, 8f, 100f, 24f, 12, DdUiKit.NativePalette.WarnRed,
                        row.ConflictBadgeZh, true);
                }
                WorldRowText(rowRoot, "Rings", 46f, 40f, 560f, 18f, 12, DdUiKit.NativePalette.BodyText, row.RingsLineZh);
                WorldRowText(rowRoot, "LastSeen", 620f, 40f, 220f, 18f, 12, DdUiKit.NativePalette.DimText,
                    WorldProfileAdminRules.LastSeenPrefixZh + row.LastSeenTextZh);
                if (!row.Trusted)
                {
                    WorldRowText(rowRoot, "UntrustedNote", 46f, 62f, 400f, 16f, 11,
                        DdUiKit.NativePalette.Label, WorldProfileAdminRules.UntrustedNoteZh);
                }
                if (row.DuplicatePlayerId)
                {
                    WorldRowText(rowRoot, "DupNote", 46f, 80f, 420f, 16f, 12,
                        DdUiKit.NativePalette.WarnRed, WorldProfileAdminRules.DupPlayerIdNoticeZh);
                }

                string capturedKey = row.Key;
                string capturedPlayerId = row.PlayerId;

                Button unbindBtn = DdUiKit.NativeTab(rowRoot, "UnbindBtn", WorldProfileAdminRules.UnbindBtnZh,
                    new Vector2(552f, 62f), new Vector2(56f, 24f), 11, out TMP_Text _);
                if (unbindBtn != null)
                {
                    unbindBtn.navigation = new Navigation { mode = Navigation.Mode.None };
                    unbindBtn.onClick.AddListener(delegate { OnWorldUnbind(capturedKey, capturedPlayerId); });
                    ApplyFeedback(unbindBtn, unbindBtn.colors.normalColor);
                    DdUiKit.SetTabButtonColors(unbindBtn, WorldBtnUnbindBg, WorldBtnUnbindFrame);
                    DdUiKit.PinTabLabelColor(unbindBtn, WorldBtnUnbindText);
                    DdUiKit.SetDisabledLookDim(unbindBtn);
                    unbindBtn.interactable = canManage && row.HasBinding;
                }

                Button clearProfileBtn = DdUiKit.NativeTab(rowRoot, "ClearProfileBtn", WorldProfileAdminRules.ClearProfileBtnZh,
                    new Vector2(616f, 62f), new Vector2(90f, 24f), 11, out TMP_Text _);
                if (clearProfileBtn != null)
                {
                    clearProfileBtn.navigation = new Navigation { mode = Navigation.Mode.None };
                    clearProfileBtn.onClick.AddListener(delegate { OnWorldClearProfile(capturedKey, capturedPlayerId); });
                    ApplyFeedback(clearProfileBtn, clearProfileBtn.colors.normalColor);
                    DdUiKit.SetTabButtonColors(clearProfileBtn, WorldBtnClearBg, WorldBtnClearFrame);
                    DdUiKit.PinTabLabelColor(clearProfileBtn, WorldBtnClearText);
                    DdUiKit.SetDisabledLookDim(clearProfileBtn);
                    clearProfileBtn.interactable = canManage;
                }

                Button rebindBtn = DdUiKit.NativeTab(rowRoot, "RebindBtn", WorldProfileAdminRules.RebindBtnZh,
                    new Vector2(714f, 62f), new Vector2(84f, 24f), 11, out TMP_Text _);
                if (rebindBtn != null)
                {
                    rebindBtn.navigation = new Navigation { mode = Navigation.Mode.None };
                    rebindBtn.onClick.AddListener(delegate { OnWorldRebindPick(capturedKey, capturedPlayerId); });
                    ApplyFeedback(rebindBtn, rebindBtn.colors.normalColor);
                    DdUiKit.SetTabButtonColors(rebindBtn, WorldBtnRebindBg, WorldBtnRebindFrame);
                    DdUiKit.PinTabLabelColor(rebindBtn, WorldBtnRebindText);
                    DdUiKit.SetDisabledLookDim(rebindBtn);
                    rebindBtn.interactable = canManage;
                }

                Button clearAccountBtn = DdUiKit.NativeTab(rowRoot, "ClearAccountBtn", WorldProfileAdminRules.ClearAccountBtnZh,
                    new Vector2(806f, 62f), new Vector2(106f, 24f), 11, out TMP_Text _);
                if (clearAccountBtn != null)
                {
                    clearAccountBtn.navigation = new Navigation { mode = Navigation.Mode.None };
                    clearAccountBtn.onClick.AddListener(delegate { OnWorldClearAccount(capturedKey); });
                    ApplyFeedback(clearAccountBtn, clearAccountBtn.colors.normalColor);
                    DdUiKit.SetTabButtonColors(clearAccountBtn, WorldBtnClearAccountBg, WorldBtnClearAccountFrame);
                    DdUiKit.PinTabLabelColor(clearAccountBtn, WorldBtnClearAccountText);
                    DdUiKit.SetDisabledLookDim(clearAccountBtn);
                    clearAccountBtn.interactable = canManage;
                }

                s_worldRowRoots.Add(rowRoot.gameObject);
            }
        }

        private static void OnWorldUnbind(string key, string playerId)
        {
            if (!WorldProfileAdminHost.CanManage()) return;
            string capturedPid = playerId;
            RunWorldOp(delegate { return WorldProfileAdminHost.Unbind(capturedPid, LocalPlayerName()); });
        }

        private static void OnWorldClearProfile(string key, string playerId)
        {
            if (!WorldProfileAdminHost.CanManage()) return;
            WorldProfileEntry entry = WorldProfileStore.FindProfile(key);
            string name = entry != null ? (entry.DisplayName ?? "") : "";
            string capturedPid = playerId;
            ShowConfirm(WorldProfileAdminRules.ConfirmClearProfileTitleZh,
                WorldProfileAdminRules.ConfirmClearProfileBodyZh(name, capturedPid),
                delegate { RunWorldOp(delegate { return WorldProfileAdminHost.ClearProfile(capturedPid, LocalPlayerName()); }); });
        }

        private static void OnWorldClearAccount(string key)
        {
            if (!WorldProfileAdminHost.CanManage()) return;
            WorldProfileEntry entry = WorldProfileStore.FindProfile(key);
            string token = entry != null ? (entry.Token ?? "") : "";
            int n = WorldAdminManageRules.CollectProfileKeysByToken(WorldProfileStore.Profiles, token).Count;
            ShowConfirm(WorldProfileAdminRules.ConfirmClearAccountTitleZh,
                WorldProfileAdminRules.ConfirmClearAccountBodyZh(WorldIdentityHost.MaskToken(token), n),
                delegate { RunWorldOp(delegate { return WorldProfileAdminHost.ClearAccountByToken(token, LocalPlayerName()); }); });
        }

        private static void OnWorldRebindPick(string key, string playerId)
        {
            if (!WorldProfileAdminHost.CanManage()) return;
            ShowRebindOverlay(key);
        }

        private static void ShowRebindOverlay(string fromKey)
        {
            if (s_rebindOverlay == null) return;
            WorldProfileEntry entry = WorldProfileStore.FindProfile(fromKey);
            if (entry == null) return;
            string pid = entry.PlayerId ?? "";
            s_rebindFromPid = pid;
            s_rebindPickedPid = "";
            SoulSaveData data = SoulSaveCodec.Decode(entry.Data);
            if (s_rebindOldText != null)
            {
                s_rebindOldText.text = WorldProfileAdminRules.RebindOldLineZh(entry.DisplayName ?? "", pid,
                    WorldProfileAdminRules.TrustedLabelZh(entry.Trusted), WorldProfileAdminRules.LvTextZh(data.Level));
            }
            if (s_rebindWarnText != null)
            {
                s_rebindWarnText.text = WorldProfileAdminRules.RebindWarnPickZh;
                s_rebindWarnText.color = DdUiKit.K(DdUiKit.NativePalette.WarnRed);
            }
            if (s_rebindConfirmBtn != null) s_rebindConfirmBtn.interactable = false;
            RebuildRebindTargetRows(pid);
            s_rebindOverlay.SetActive(true);
        }

        private static void HideRebindOverlay()
        {
            for (int i = 0; i < s_rebindRowRoots.Count; i++)
            {
                if (s_rebindRowRoots[i] != null) UnityEngine.Object.Destroy(s_rebindRowRoots[i]);
            }
            s_rebindRowRoots.Clear();
            s_rebindTargets.Clear();
            s_rebindPickedPid = "";
            s_rebindFromPid = "";
            if (s_rebindOverlay != null) s_rebindOverlay.SetActive(false);
        }

        private static void RebuildRebindTargetRows(string fromPid)
        {
            if (s_rebindScroll == null || s_rebindScroll.content == null) return;
            for (int i = 0; i < s_rebindRowRoots.Count; i++)
            {
                if (s_rebindRowRoots[i] != null) UnityEngine.Object.Destroy(s_rebindRowRoots[i]);
            }
            s_rebindRowRoots.Clear();
            s_rebindTargets.Clear();

            List<RebindTargetRow> targets = WorldProfileAdminHost.BuildRebindTargets(fromPid);
            RectTransform content = s_rebindScroll.content;
            if (targets == null || targets.Count == 0)
            {
                var none = DdUiKit.NativeText(content, "RebindNoTargets", new Vector2(6f, 4f), new Vector2(680f, 40f), 12,
                    DdUiKit.NativePalette.DimText, TextAnchor.UpperLeft, false);
                if (none != null)
                {
                    none.text = WorldProfileAdminRules.RebindNoTargetsZh;
                    none.textWrappingMode = TextWrappingModes.Normal;
                }
                content.sizeDelta = new Vector2(content.sizeDelta.x, 48f);
                return;
            }

            content.sizeDelta = new Vector2(content.sizeDelta.x, targets.Count * 30f + 8f);
            for (int i = 0; i < targets.Count; i++)
            {
                RebindTargetRow target = targets[i];
                string capturedPlayerId = target.PlayerId ?? "";
                s_rebindTargets.Add(capturedPlayerId);
                var rowRoot = DdUiKit.NewRect(content, "Cand" + i, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f));
                rowRoot.anchoredPosition = new Vector2(2f, -4f - i * 30f);
                rowRoot.sizeDelta = new Vector2(704f, 28f);
                var rowLayout = rowRoot.gameObject.AddComponent<LayoutElement>();
                rowLayout.preferredHeight = 28f;

                bool picked = target.State == RebindTargetState.Selectable
                    && string.Equals(capturedPlayerId, s_rebindPickedPid, StringComparison.Ordinal);
                string title = (picked ? WorldProfileAdminRules.RebindTargetSelectedPrefix : "") + target.Title;
                Button pickBtn = DdUiKit.NativeTab(rowRoot, "PickBtn", title, Vector2.zero, new Vector2(700f, 26f), 12, out TMP_Text pickLabel);
                if (pickBtn != null)
                {
                    pickBtn.navigation = new Navigation { mode = Navigation.Mode.None };
                    pickBtn.onClick.AddListener(delegate { OnRebindPickTarget(capturedPlayerId); });
                    ApplyFeedback(pickBtn, pickBtn.colors.normalColor);
                    if (target.State == RebindTargetState.Selectable)
                    {
                        pickBtn.interactable = true;
                        if (picked) DdUiKit.PinTabLabelColor(pickBtn, DdUiKit.NativePalette.Good);
                    }
                    else
                    {
                        pickBtn.interactable = false;
                        if (pickLabel != null) pickLabel.color = DdUiKit.K(DdUiKit.NativePalette.DimText);
                    }
                }
                s_rebindRowRoots.Add(rowRoot.gameObject);
            }
        }

        private static void OnRebindPickTarget(string pid)
        {
            if (string.IsNullOrEmpty(pid) || string.IsNullOrEmpty(s_rebindFromPid)) return;
            WorldProfileDocument doc = WorldProfileStore.Profiles;
            if (doc == null || doc.Profiles == null) return;
            WorldProfileEntry from = null;
            WorldProfileEntry cand = null;
            for (int i = 0; i < doc.Profiles.Count; i++)
            {
                WorldProfileEntry e = doc.Profiles[i];
                if (e == null) continue;
                if (from == null && string.Equals(e.PlayerId, s_rebindFromPid, StringComparison.Ordinal)) from = e;
                if (string.Equals(e.PlayerId, pid, StringComparison.Ordinal)) cand = e;
            }
            if (from == null || cand == null) return;
            if (WorldProfileAdminRules.EvaluateRebindTarget(from, cand) != RebindTargetState.Selectable) return;

            s_rebindPickedPid = pid;
            if (s_rebindWarnText != null)
            {
                s_rebindWarnText.text = WorldProfileAdminRules.ConfirmRebindBodyZh(
                    from.DisplayName ?? "", s_rebindFromPid, cand.DisplayName ?? "", pid);
                s_rebindWarnText.color = DdUiKit.K(WorldDangerBodyColor);
            }
            if (s_rebindConfirmBtn != null) s_rebindConfirmBtn.interactable = true;
            RebuildRebindTargetRows(s_rebindFromPid);
        }

        private static void OnRebindConfirm()
        {
            if (string.IsNullOrEmpty(s_rebindPickedPid) || string.IsNullOrEmpty(s_rebindFromPid)) return;
            string fromPid = s_rebindFromPid;
            string toPid = s_rebindPickedPid;
            string fromName = "";
            string toName = "";
            WorldProfileDocument doc = WorldProfileStore.Profiles;
            if (doc != null && doc.Profiles != null)
            {
                for (int i = 0; i < doc.Profiles.Count; i++)
                {
                    WorldProfileEntry e = doc.Profiles[i];
                    if (e == null) continue;
                    if (string.Equals(e.PlayerId, fromPid, StringComparison.Ordinal)) fromName = e.DisplayName ?? "";
                    if (string.Equals(e.PlayerId, toPid, StringComparison.Ordinal)) toName = e.DisplayName ?? "";
                }
            }
            ShowConfirm(WorldProfileAdminRules.ConfirmRebindTitleZh,
                WorldProfileAdminRules.ConfirmRebindBodyZh(fromName, fromPid, toName, toPid),
                delegate
                {
                    RunWorldOp(delegate { return WorldProfileAdminHost.Rebind(fromPid, toPid, LocalPlayerName()); });
                    HideRebindOverlay();
                },
                DdUiKit.K(WorldDangerBodyColor)); // merger M-1：ShowConfirm 直接 .color 赋值不经内部 K()，须先线性化才与改绑弹窗红字句同屏同色＝样图 #ff9a8f
        }

        /// <summary>世界档案写操作统一收口：执行 → 回显 → 刷新；写盘异常不静默（带日志的 catch）。</summary>
        private static void RunWorldOp(Func<string> action)
        {
            try
            {
                string message = action != null ? action() : "";
                DouluoPlugin.ShowMsg(message);
                RefreshWorldsTab();
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[AdminPanel] 世界档案操作失败：" + e.Message);
                DouluoPlugin.ShowMsg("世界档案操作失败：" + e.Message);
            }
        }

        // ---------- 改绑/继承选择弹窗（木色同族，非紫色主题；遮罩不挂钮，只能点「取消」关） ----------

        private static void BuildRebindOverlay()
        {
            s_rebindOverlay = new GameObject("RebindOverlay", typeof(RectTransform));
            var rt = s_rebindOverlay.GetComponent<RectTransform>();
            rt.SetParent(s_overlay, false);
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            rt.SetAsLastSibling();

            DdUiKit.NewBackdrop(s_rebindOverlay.transform, "RebindBackdrop", new Color(0f, 0f, 0f, 0.82f), true);

            var box = DdUiKit.NewWoodCenteredPanel(s_rebindOverlay.transform, "RebindBox", new Vector2(760f, 420f), 5f, 4f);
            DdUiKit.PaintDialogBox(box);   // B32：弹窗盒 card + cardBd 2px（tokens §3）

            var title = DdUiKit.NativeText(box, "RebindTitle", new Vector2(20f, 14f), new Vector2(720f, 26f),
                18, DdUiKit.UiReskin.Gold, TextAnchor.MiddleLeft, false);
            if (title != null) title.fontStyle = FontStyles.Bold;
            if (title != null) title.text = WorldProfileAdminRules.RebindPickerTitleZh;

            s_rebindOldText = DdUiKit.NativeText(box, "RebindOld", new Vector2(20f, 44f), new Vector2(720f, 20f),
                14, DdUiKit.NativePalette.BodyText, TextAnchor.MiddleLeft, false);

            var hint = DdUiKit.NativeText(box, "RebindHint", new Vector2(20f, 68f), new Vector2(720f, 18f),
                12, DdUiKit.NativePalette.DimText, TextAnchor.MiddleLeft, false);
            if (hint != null) hint.text = WorldProfileAdminRules.RebindPickHintZh;

            RectTransform rebindContent;
            s_rebindScroll = DdUiKit.NativeScrollBox(box, "RebindScroll",
                new Vector2(20f, 90f), new Vector2(720f, 190f), 4f, 4f, 4f, out rebindContent,
                DdUiKit.NativePalette.ScrollWoodFill, plainEdge: true);
            s_rebindScroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
            s_rebindScroll.scrollSensitivity = 40f;

            var note1 = DdUiKit.NativeText(box, "RebindNote1", new Vector2(20f, 288f), new Vector2(720f, 18f),
                12, DdUiKit.NativePalette.DimText, TextAnchor.MiddleLeft, false);
            if (note1 != null) note1.text = WorldProfileAdminRules.RebindPickNoteLine1Zh;
            var note2 = DdUiKit.NativeText(box, "RebindNote2", new Vector2(20f, 306f), new Vector2(720f, 18f),
                12, DdUiKit.NativePalette.BodyText, TextAnchor.MiddleLeft, false);
            if (note2 != null) note2.text = WorldProfileAdminRules.RebindPickNoteLine2Zh;

            s_rebindWarnText = DdUiKit.NativeText(box, "RebindWarn", new Vector2(20f, 332f), new Vector2(720f, 40f),
                13, DdUiKit.NativePalette.WarnRed, TextAnchor.UpperLeft, false);
            if (s_rebindWarnText != null)
            {
                s_rebindWarnText.text = WorldProfileAdminRules.RebindWarnPickZh;
                s_rebindWarnText.fontStyle = FontStyles.Bold;
                s_rebindWarnText.enableAutoSizing = false;
                s_rebindWarnText.textWrappingMode = TextWrappingModes.Normal;
            }

            s_rebindConfirmBtn = DdUiKit.NewGlassButton(box, "BtnRebindConfirm", new Vector2(-96f, -178f), new Vector2(180f, 40f),
                WorldProfileAdminRules.RebindConfirmBtnZh, 15, true);
            if (s_rebindConfirmBtn != null)
            {
                s_rebindConfirmBtn.onClick.AddListener(OnRebindConfirm);
                ApplyFeedback(s_rebindConfirmBtn, s_rebindConfirmBtn.targetGraphic != null
                    ? s_rebindConfirmBtn.targetGraphic.color : DdUiKit.K(DdUiKit.ButtonBlue));
                s_rebindConfirmBtn.interactable = false;
            }
            s_rebindCancelBtn = DdUiKit.NewGlassButton(box, "BtnRebindCancel", new Vector2(96f, -178f), new Vector2(140f, 40f),
                WorldProfileAdminRules.CancelLabelZh, 15, false);
            if (s_rebindCancelBtn != null)
            {
                s_rebindCancelBtn.onClick.AddListener(HideRebindOverlay);
                ApplyFeedback(s_rebindCancelBtn, s_rebindCancelBtn.targetGraphic != null
                    ? s_rebindCancelBtn.targetGraphic.color : DdUiKit.K(DdUiKit.ButtonBlue));
            }

            s_rebindOverlay.SetActive(false);
        }

        private static TMP_InputField BuildInputField(RectTransform parent, string name, Vector2 pos, Vector2 size, string placeholder)
        {
            var root = DdUiKit.NewRect(parent, name, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f));
            root.anchoredPosition = new Vector2(pos.x, -pos.y);
            root.sizeDelta = size;

            var bg = DdUiKit.NewImage(root, "Bg", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero,
                DdUiKit.UiReskin.SearchBg, DdUiKit.RoundSprite(4f), Image.Type.Sliced, true);   // B34：输入框底 searchBg（tokens §3）
            bg.rectTransform.anchorMin = Vector2.zero;
            bg.rectTransform.anchorMax = Vector2.one;
            bg.rectTransform.offsetMin = Vector2.zero;
            bg.rectTransform.offsetMax = Vector2.zero;
            DdUiKit.NewHollowImage(root, "Border", Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f),
                Vector2.zero, Vector2.zero, DdUiKit.UiReskin.InputBd, 4f, 1f, false);

            var text = DdUiKit.NativeText(root, "Text", new Vector2(8f, 0f), new Vector2(size.x - 16f, size.y),
                13, DdUiKit.UiReskin.White, TextAnchor.MiddleLeft, false);
            if (text != null)
            {
                text.enableAutoSizing = false;
                text.textWrappingMode = TextWrappingModes.NoWrap;
                text.overflowMode = TextOverflowModes.Ellipsis;
            }
            var ph = DdUiKit.NativeText(root, "Placeholder", new Vector2(8f, 0f), new Vector2(size.x - 16f, size.y),
                13, DdUiKit.UiReskin.PhCol, TextAnchor.MiddleLeft, false);
            if (ph != null)
            {
                ph.text = placeholder;
                ph.enableAutoSizing = false;
                ph.textWrappingMode = TextWrappingModes.NoWrap;
                ph.overflowMode = TextOverflowModes.Ellipsis;
            }
            if (text == null || ph == null)
            {
                UnityEngine.Object.Destroy(root.gameObject);
                return null;
            }
            text.text = "";
            var field = root.gameObject.AddComponent<TMP_InputField>();
            field.textComponent = text;
            field.placeholder = ph;
            field.image = bg;
            field.characterLimit = 24;
            field.lineType = TMP_InputField.LineType.SingleLine;
            // 焦点反馈（尘拍板 UI 小修）：金色光标/选区 + 聚焦时底色换金调、placeholder 变暗——
            // 默认仅 ColorTint 4% 变暗肉眼不可见（诊断 IL 结论）
            field.caretColor = DdUiKit.K(DdUiKit.NativePalette.Accent);
            field.caretWidth = 2;
            field.selectionColor = new Color(
                DdUiKit.K(DdUiKit.NativePalette.Accent).r, DdUiKit.K(DdUiKit.NativePalette.Accent).g,
                DdUiKit.K(DdUiKit.NativePalette.Accent).b, 0.35f);
            field.onSelect.AddListener(delegate { SetFieldFocusVisual(field, true); });
            field.onDeselect.AddListener(delegate { SetFieldFocusVisual(field, false); });
            return field;
        }

        /// <summary>输入框聚焦视觉：聚焦=底色金调（FrameWeak）+placeholder 变暗；失焦=还原静息色（与创建时同口径）。</summary>
        private static void SetFieldFocusVisual(TMP_InputField field, bool focused)
        {
            if (field == null || field.image == null) return;
            // B34：底色改为 tokens 输入框底 SearchBg，失焦还原同口径（K 后线性色，与 NewImage 创建时一致）
            field.image.color = focused
                ? DdUiKit.K(DdUiKit.NativePalette.FrameWeak)
                : DdUiKit.K(DdUiKit.UiReskin.SearchBg);
            if (field.placeholder != null)
            {
                Color ph = DdUiKit.K(DdUiKit.UiReskin.PhCol);
                field.placeholder.color = focused ? new Color(ph.r * 0.6f, ph.g * 0.6f, ph.b * 0.6f, ph.a) : ph;
            }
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
            s_canvasGo = new GameObject("DouluoDalu_AdminPanel");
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
                var es = new GameObject("DouluoDalu_AdminPanelEventSystem");
                es.AddComponent<UnityEngine.EventSystems.EventSystem>();
                es.AddComponent<UnityEngine.EventSystems.StandaloneInputModule>();
                UnityEngine.Object.DontDestroyOnLoad(es);
            }
        }

        // ---------- dd_uiprobe 波 2 元素级载体（追加于类尾，避免历史锚漂移） ----------
        // 一卡一字段（规格 §5.1）：声明恰 1 / 赋值恰 1 且在创建点 / 访问器只 return（禁第二真源、禁扫树、禁反射）。
        private static Button s_backdropBtn;      // admin.backdrop
        private static Button s_closeBtn;         // admin.close
        private static Button s_confirmYesBtn;    // admin.confirm.yes
        private static Button s_confirmNoBtn;     // admin.confirm.no
        private static Button s_switchSoulBtn;    // admin.switchsoul
        private static Button s_addRingBtn;       // admin.addring
        private static Button s_learnBtn;         // admin.learn
        private static Button s_learnByNameBtn;   // admin.learnbyname
        private static Button s_clearAllBtn;      // admin.clearall
        private static Button s_grantXpBtn;       // admin.grantxp（A06-e 给经验）

        // ---------- dd_uiprobe 元素级只读探针（B4；纯读取，绝不触发回调、绝不改状态） ----------
        // 置于类尾：新增成员不移动本文件既有 file:line 锚（规格/文档大量按行号引用）。

        /// <summary>dd_uiprobe 元素访问器：charsheet.entry.admin（管理入口（门禁型） / 节点 AdminPanelEntry，规格 §2.5 B 区）
        /// + admin 面板 19 条目（14 固定 admin.* 与 5 运行族 admin.*{i}，规格 §2.4-3）。
        /// 键解析走 UiProbeCatalog.TryParseElementKey **单一源**（族名 = 去 {i}；禁本文件自行切数字）。
        /// 未知 key 返回 null；未建即字段真 null；返回**原始字段引用**（被销毁时保留伪 null，不归一，规格 §2.3/§4.2）。
        /// 纯读取：绝不触发回调、绝不 SetActive、绝不改 interactable、不扫树/不反射/不缓存。</summary>
        public static Button ProbeElement(string key)
        {
            string family;
            int index;
            bool indexed;
            if (!UiProbeCatalog.TryParseElementKey(key, out family, out index, out indexed)) return null;
            if (key.StartsWith("admin.audit.", StringComparison.Ordinal))
            {
                return AdminPanelAuditTab.ProbeElement(key);
            }
            if (!indexed)
            {
                switch (key)
                {
                    case "charsheet.entry.admin": return s_entryBtn;
                    case "admin.backdrop": return s_backdropBtn;
                    case "admin.close": return s_closeBtn;
                    case "admin.tab.ops": return s_tabOps;
                    case "admin.tab.templates": return s_tabTemplates;
                    case "admin.tab.worlds": return s_tabWorlds;
                    case "admin.tab.audit": return s_tabAudit;
                    case "admin.confirm.yes": return s_confirmYesBtn;
                    case "admin.confirm.no": return s_confirmNoBtn;
                    case "admin.switchsoul": return s_switchSoulBtn;
                    case "admin.addring": return s_addRingBtn;
                    case "admin.chip.auto": return s_chipAuto;
                    case "admin.chip.active": return s_chipActive;
                    case "admin.chip.passive": return s_chipPassive;
                    case "admin.learn": return s_learnBtn;
                    case "admin.learnbyname": return s_learnByNameBtn;
                    case "admin.clearall": return s_clearAllBtn;
                    case "admin.grantxp": return s_grantXpBtn;
                    default: return null;
                }
            }
            switch (family)
            {
                case "admin.player": return RowButton(s_playerRows, index, false);
                case "admin.soul": return RowButton(s_soulRows, index, false);
                case "admin.skill": return RowButton(s_skillRows, index, false);
                case "admin.template": return RowButton(s_templateRows, index, false);
                case "admin.template.right": return RowButton(s_templateRows, index, true);
                default: return null;
            }
        }

        /// <summary>运行族行按钮取原始成员（0 基；越界 / 未建 / 该行非交互 ⇒ null）。只读，零缓存零写。</summary>
        private static Button RowButton(List<ListRow> rows, int index, bool right)
        {
            if (rows == null || index < 0 || index >= rows.Count) return null;
            ListRow row = rows[index];
            if (row == null) return null;
            return right ? row.RightButton : row.Button;
        }

        /// <summary>族基数原始值（运行族 5 个）：一律报行容器**实际长度**（未建 / 空 ⇒ 0；禁写死目录 Count）。</summary>
        public static int ProbeFamilyCount(string family)
        {
            switch (family)
            {
                case "admin.audit.row": return AdminPanelAuditTab.ProbeFamilyCount(family);
                case "admin.player": return s_playerRows.Count;
                case "admin.soul": return s_soulRows.Count;
                case "admin.skill": return s_skillRows.Count;
                case "admin.template": return s_templateRows.Count;
                case "admin.template.right": return s_templateRows.Count;
                default: return 0;
            }
        }

        /// <summary>dd_uiprobe 证据访问器 E4：二次确认浮层是否激活（转调 s_confirmOverlay.activeSelf 单一真源；
        /// 供 cond=overlay_closed 证据支，规格 §3.1b）。纯读取，零缓存零写。</summary>
        public static bool ProbeConfirmOverlayActive
        {
            get { return s_confirmOverlay != null && s_confirmOverlay.activeSelf; }
        }

        /// <summary>dd_uiprobe 门禁真值探针：照实返回 GateAllows() 原始真值（false=门禁关，act=0 属预期；判据归 Core，规格 §5.5）。</summary>
        public static bool ProbeGateAllows
        {
            get { return GateAllows(); }
        }
    }
}
