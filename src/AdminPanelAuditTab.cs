using System;
using System.Collections.Generic;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace DouluoDalu
{
    // ============================================================================================
    // forge-audit（技能审核队列）§4.6：管理面板第 4 页签「审核」的 UI 全收口（Build / Refresh /
    // 动作回调 / 探针访问器）。AdminPanel.cs 只留挂载点（TabAudit 常量 + 页签钮 + s_rootAudit 根 +
    // ShowTab 显隐 + Tick 轮询委托），本文件控住主文件不再膨胀。
    //
    // 布局（样图 mockup-audit-v3.png，960×720 面板第 4 页签）：
    //   左列（约 372 宽）：搜索框 → 「待审/已审」两小 tab → 列表（待审行=技能名+提交者+提交时间；
    //     已审行=技能名+提交者+审核时间+✓通过/✗拒绝）→ 计数「待审 N 条」。
    //   右列（约 520 宽）：「技能详情」参数卡（技能名/类型/武魂/CD/魂力消耗/伤害倍率/描述）＋
    //     「归属设置」框（金色勾选框「设置为全服共享」+ 说明；已审视图只读展示 shared）。
    //   底部：「通过」（主钮）/「拒绝」（危钮）＋ 拒绝原因输入框（≤200 字）＋ 提示「通过后技能进入
    //     世界注册表，全服同步」。
    //
    // 数据源：host/单人 = SkillAuditQueueRuntime 本地直读（ListVisibleLocal / TryGetDetailLocal /
    //   TryApproveLocal / TryRejectLocal）；客机管理员 = RequestList / RequestDef / RequestAction
    //   （kind 1/2/3/4/5/6，选中行懒拉详情），回执在 Tick() 轮询后经 SkillAuditQueueRules 解析。
    // 时间显示：SkillAuditQueueRules.FormatUnixTime（unix 秒 → "MM-dd HH:mm"）。
    // 勾选初始值：覆写批准用 SkillAuditQueueRules.SharedCheckboxInitial（本地路径读
    //   SkillRegistrySyncRuntime.TryGetServerDefinitionOwner；客机路径用 kind 4 详情带 existing_owner）。
    // ============================================================================================
    public static class AdminPanelAuditTab
    {
        // 布局常量（相对 s_rootAudit 左上原点；s_rootAudit = 928×614）
        private const float ListColX = 0f;
        private const float ListColW = 372f;
        private const float RightColX = 396f;
        private const float RightColW = 520f;

        private const int MaxReasonChars = 200;

        // ---- 左列 ----
        private static TMP_InputField s_searchField;
        private static Button s_tabPending;
        private static TMP_Text s_tabPendingLabel;
        private static Button s_tabReviewed;
        private static TMP_Text s_tabReviewedLabel;
        private static ScrollRect s_listScroll;
        private static readonly List<GameObject> s_rowRoots = new List<GameObject>();
        private static readonly List<Button> s_rowButtons = new List<Button>();
        private static TMP_Text s_countText;
        private static TMP_Text s_listEmptyText;

        // ---- 右列详情 ----
        private static TMP_Text s_detailNameVal;
        private static TMP_Text s_detailTypeVal;
        private static TMP_Text s_detailWuhunVal;
        private static TMP_Text s_detailCdVal;
        private static TMP_Text s_detailSpiritVal;
        private static TMP_Text s_detailDmgVal;
        private static TMP_Text s_detailDescVal;

        // ---- 归属设置 ----
        private static Button s_sharedCheck;
        private static TMP_Text s_sharedMark;
        private static TMP_Text s_sharedDesc;

        // ---- 底部 ----
        private static Button s_approveBtn;
        private static Button s_rejectBtn;
        private static TMP_InputField s_reasonField;

        // ---- 状态 ----
        private static bool s_reviewedView;   // false = 待审视图；true = 已审视图
        private static List<AuditListItem> s_items = new List<AuditListItem>();
        private static string s_selectedSkillId = "";
        private static AuditListItem s_selectedItem;
        private static SkillDefV3 s_selectedDef;
        private static string s_selectedStatus = "";   // pending / reviewed / missing / ""（无选中）
        private static bool s_sharedChecked;

        // ---- 客机管理员接收态缓存（seq 检测变化；解析成对象后落地） ----
        private static long s_clientListSeq = -1;
        private static long s_clientDetailSeq = -1;
        private static long s_clientActionSeq = -1;
        private static bool s_clientLoading;
        private static float s_clientListRequestedAt = -1f;
        private const float ClientTimeoutSeconds = 5f;

        private static bool s_built;

        // ============================================================================================
        // 构建入口（AdminPanel.BuildPanel 在 s_rootAudit 上挂载一次）
        // ============================================================================================

        public static void Build(RectTransform root)
        {
            if (root == null || s_built) return;

            BuildLeftColumn(root);
            BuildRightColumn(root);
            BuildBottomBar(root);

            s_built = true;
        }

        private static void BuildLeftColumn(RectTransform root)
        {
            // 搜索框
            s_searchField = BuildInputField(root, "AuditSearch", new Vector2(ListColX, 0f), new Vector2(ListColW, 30f),
                L.T("admin_audit_search_ph"), 40);
            if (s_searchField != null)
            {
                s_searchField.onValueChanged.AddListener(delegate { Refresh(); });
            }

            // 「待审 / 已审」两小 tab
            s_tabPending = DdUiKit.NativeTab(root, "AuditTabPending", L.T("admin_audit_tab_pending"),
                new Vector2(ListColX, 38f), new Vector2(120f, 28f), 13, out s_tabPendingLabel);
            if (s_tabPending != null)
            {
                s_tabPending.navigation = new Navigation { mode = Navigation.Mode.None };
                s_tabPending.onClick.AddListener(delegate { SetView(false); });
                ApplyFeedback(s_tabPending, s_tabPending.colors.normalColor);
            }
            s_tabReviewed = DdUiKit.NativeTab(root, "AuditTabReviewed", L.T("admin_audit_tab_reviewed"),
                new Vector2(ListColX + 128f, 38f), new Vector2(120f, 28f), 13, out s_tabReviewedLabel);
            if (s_tabReviewed != null)
            {
                s_tabReviewed.navigation = new Navigation { mode = Navigation.Mode.None };
                s_tabReviewed.onClick.AddListener(delegate { SetView(true); });
                ApplyFeedback(s_tabReviewed, s_tabReviewed.colors.normalColor);
            }

            // 列表
            RectTransform listContent;
            s_listScroll = DdUiKit.NativeScrollBox(root, "AuditListScroll",
                new Vector2(ListColX, 74f), new Vector2(ListColW, 464f), 4f, 4f, 4f, out listContent,
                DdUiKit.NativePalette.ScrollWoodFill, plainEdge: true);
            s_listScroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
            s_listScroll.scrollSensitivity = 40f;

            // 计数行
            s_countText = DdUiKit.NativeText(root, "AuditCount", new Vector2(ListColX, 548f), new Vector2(ListColW, 22f),
                12, DdUiKit.UiReskin.Ink, TextAnchor.MiddleLeft, false);
        }

        private static void BuildRightColumn(RectTransform root)
        {
            // 技能详情标题
            var detailTitle = DdUiKit.NativeText(root, "AuditDetailTitle", new Vector2(RightColX, 0f), new Vector2(RightColW, 22f),
                15, DdUiKit.UiReskin.Ink, TextAnchor.MiddleLeft, false);
            if (detailTitle != null)
            {
                detailTitle.text = L.T("admin_audit_detail_title");
                detailTitle.fontStyle = FontStyles.Bold;
            }

            // 详情参数卡（深卡底 + 金边）
            var detailCard = DdUiKit.NewImage(root, "AuditDetailCard", new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(RightColX, 26f), new Vector2(RightColW, 250f),
                DdUiKit.UiReskin.Card, DdUiKit.RoundSprite(4f), Image.Type.Sliced, false);
            DdUiKit.NewHollowImage(detailCard.rectTransform, "Border", Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f),
                Vector2.zero, Vector2.zero, DdUiKit.UiReskin.CardBd, 4f, 1f, false);

            BuildDetailField(detailCard.rectTransform, "Name", L.T("admin_audit_detail_name"), 8f, out s_detailNameVal);
            BuildDetailField(detailCard.rectTransform, "Type", L.T("admin_audit_detail_type"), 32f, out s_detailTypeVal);
            BuildDetailField(detailCard.rectTransform, "Wuhun", L.T("admin_audit_detail_wuhun"), 56f, out s_detailWuhunVal);
            BuildDetailField(detailCard.rectTransform, "Cd", L.T("admin_audit_detail_cd"), 80f, out s_detailCdVal);
            BuildDetailField(detailCard.rectTransform, "Spirit", L.T("admin_audit_detail_spirit"), 104f, out s_detailSpiritVal);
            BuildDetailField(detailCard.rectTransform, "Dmg", L.T("admin_audit_detail_dmg"), 128f, out s_detailDmgVal);

            var descLabel = DdUiKit.NativeText(detailCard.rectTransform, "DescLabel", new Vector2(12f, 152f), new Vector2(100f, 20f),
                13, DdUiKit.NativePalette.DimText, TextAnchor.MiddleLeft, false);
            if (descLabel != null) descLabel.text = L.T("admin_audit_detail_desc");
            s_detailDescVal = DdUiKit.NativeText(detailCard.rectTransform, "DescValue", new Vector2(118f, 154f), new Vector2(388f, 86f),
                13, DdUiKit.NativePalette.BodyText, TextAnchor.UpperLeft, false);
            if (s_detailDescVal != null)
            {
                s_detailDescVal.enableAutoSizing = false;
                s_detailDescVal.textWrappingMode = TextWrappingModes.Normal;
            }

            // 归属设置框
            var ownTitle = DdUiKit.NativeText(root, "AuditOwnTitle", new Vector2(RightColX, 286f), new Vector2(RightColW, 22f),
                15, DdUiKit.UiReskin.Ink, TextAnchor.MiddleLeft, false);
            if (ownTitle != null)
            {
                ownTitle.text = L.T("admin_audit_ownership_title");
                ownTitle.fontStyle = FontStyles.Bold;
            }

            var ownBox = DdUiKit.NewImage(root, "AuditOwnBox", new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(RightColX, 310f), new Vector2(RightColW, 110f),
                DdUiKit.UiReskin.Card, DdUiKit.RoundSprite(4f), Image.Type.Sliced, false);
            DdUiKit.NewHollowImage(ownBox.rectTransform, "Border", Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f),
                Vector2.zero, Vector2.zero, DdUiKit.UiReskin.CardBd, 4f, 1f, false);

            BuildSharedCheck(ownBox.rectTransform);

            var sharedTitle = DdUiKit.NativeText(ownBox.rectTransform, "SharedTitle", new Vector2(46f, 12f), new Vector2(440f, 28f),
                17, DdUiKit.NativePalette.Gold, TextAnchor.MiddleLeft, false);
            if (sharedTitle != null)
            {
                sharedTitle.text = L.T("admin_audit_shared_label");
                sharedTitle.fontStyle = FontStyles.Bold;
            }

            s_sharedDesc = DdUiKit.NativeText(ownBox.rectTransform, "SharedDesc", new Vector2(12f, 48f), new Vector2(496f, 52f),
                12, DdUiKit.NativePalette.DimText, TextAnchor.UpperLeft, false);
            if (s_sharedDesc != null)
            {
                s_sharedDesc.text = L.T("admin_audit_shared_desc");
                s_sharedDesc.enableAutoSizing = false;
                s_sharedDesc.textWrappingMode = TextWrappingModes.Normal;
            }
        }

        private static void BuildDetailField(RectTransform card, string fieldName, string labelText, float y, out TMP_Text valueOut)
        {
            var label = DdUiKit.NativeText(card, fieldName + "Label", new Vector2(12f, y), new Vector2(100f, 20f),
                13, DdUiKit.NativePalette.DimText, TextAnchor.MiddleLeft, false);
            if (label != null) label.text = labelText;
            valueOut = DdUiKit.NativeText(card, fieldName + "Value", new Vector2(118f, y), new Vector2(390f, 20f),
                13, DdUiKit.NativePalette.BodyText, TextAnchor.MiddleLeft, false);
            if (valueOut != null)
            {
                valueOut.enableAutoSizing = false;
                valueOut.textWrappingMode = TextWrappingModes.NoWrap;
                valueOut.overflowMode = TextOverflowModes.Ellipsis;
            }
        }

        private static void BuildSharedCheck(RectTransform parent)
        {
            var root = DdUiKit.NewRect(parent, "SharedCheck", new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f));
            root.anchoredPosition = new Vector2(12f, -14f);
            root.sizeDelta = new Vector2(26f, 26f);

            var bg = DdUiKit.NewImage(root, "Bg", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero,
                DdUiKit.NativePalette.TabGlassIdle, DdUiKit.RoundSprite(4f), Image.Type.Sliced, true);
            bg.rectTransform.anchorMin = Vector2.zero;
            bg.rectTransform.anchorMax = Vector2.one;
            bg.rectTransform.offsetMin = Vector2.zero;
            bg.rectTransform.offsetMax = Vector2.zero;
            DdUiKit.NewHollowImage(root, "Border", Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f),
                Vector2.zero, Vector2.zero, DdUiKit.NativePalette.FrameHi, 4f, 1f, false);

            s_sharedMark = DdUiKit.NativeText(root, "Mark", new Vector2(0f, 0f), new Vector2(26f, 26f),
                16, DdUiKit.NativePalette.Gold, TextAnchor.MiddleCenter, false);
            if (s_sharedMark != null) s_sharedMark.text = "";

            var btn = root.gameObject.AddComponent<Button>();
            btn.targetGraphic = bg;
            btn.navigation = new Navigation { mode = Navigation.Mode.None };
            btn.onClick.AddListener(OnToggleShared);
            ApplyFeedback(btn, btn.colors.normalColor);
            s_sharedCheck = btn;
        }

        private static void BuildBottomBar(RectTransform root)
        {
            s_approveBtn = DdUiKit.NewGlassButton(root, "AuditApproveBtn",
                new Vector2(RightColX, 432f), new Vector2(120f, 44f), L.T("admin_audit_approve"), 15, false);
            if (s_approveBtn != null)
            {
                s_approveBtn.navigation = new Navigation { mode = Navigation.Mode.None };
                s_approveBtn.onClick.AddListener(OnApprove);
                DdUiKit.PaintPrimaryButton(s_approveBtn);
                ApplyFeedback(s_approveBtn, Color.white);
            }

            s_rejectBtn = DdUiKit.NewGlassButton(root, "AuditRejectBtn",
                new Vector2(RightColX + 132f, 432f), new Vector2(120f, 44f), L.T("admin_audit_reject"), 15, false);
            if (s_rejectBtn != null)
            {
                s_rejectBtn.navigation = new Navigation { mode = Navigation.Mode.None };
                s_rejectBtn.onClick.AddListener(OnReject);
                DdUiKit.PaintDangerButton(s_rejectBtn);
                ApplyFeedback(s_rejectBtn, Color.white);
            }

            s_reasonField = BuildInputField(root, "AuditReasonField",
                new Vector2(RightColX + 264f, 432f), new Vector2(256f, 44f), L.T("admin_audit_reason_ph"), MaxReasonChars);

            var hint = DdUiKit.NativeText(root, "AuditHint", new Vector2(RightColX, 486f), new Vector2(RightColW, 22f),
                12, DdUiKit.UiReskin.InkDim, TextAnchor.MiddleLeft, false);
            if (hint != null) hint.text = L.T("admin_audit_hint");
        }

        private static TMP_InputField BuildInputField(RectTransform parent, string name, Vector2 pos, Vector2 size, string placeholder, int charLimit)
        {
            var root = DdUiKit.NewRect(parent, name, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f));
            root.anchoredPosition = new Vector2(pos.x, -pos.y);
            root.sizeDelta = size;

            var bg = DdUiKit.NewImage(root, "Bg", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero,
                DdUiKit.UiReskin.SearchBg, DdUiKit.RoundSprite(4f), Image.Type.Sliced, true);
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
            field.characterLimit = charLimit;
            field.lineType = TMP_InputField.LineType.SingleLine;
            field.caretColor = DdUiKit.K(DdUiKit.NativePalette.Accent);
            field.caretWidth = 2;
            return field;
        }

        // ============================================================================================
        // 刷新（ShowTab 时由 AdminPanel 调；host 直读 / 客机发请求）
        // ============================================================================================

        public static void Refresh()
        {
            if (!s_built) return;
            if (IsServerOrSingle())
            {
                s_clientLoading = false;
                s_items = SkillAuditQueueRuntime.ListVisibleLocal();
                RebuildList();
                RefreshDetailLocal();
            }
            else
            {
                // 客机管理员：发列表请求，等 Tick 轮询回执
                s_clientLoading = true;
                s_clientListSeq = SkillAuditQueueRuntime.ListSequence;
                s_clientListRequestedAt = Time.time;
                SkillAuditQueueRuntime.RequestList();
                RebuildList();
            }
        }

        private static void RefreshDetailLocal()
        {
            if (string.IsNullOrEmpty(s_selectedSkillId))
            {
                ApplyDetail(null, null, "", "");
                return;
            }
            AuditListItem item;
            SkillDefV3 def;
            string status;
            if (!SkillAuditQueueRuntime.TryGetDetailLocal(s_selectedSkillId, out item, out def, out status))
            {
                ApplyDetail(null, null, "", "");
                return;
            }
            string existingOwner = "";
            if (status == "pending")
            {
                SkillRegistrySyncRuntime.TryGetServerDefinitionOwner(s_selectedSkillId, out existingOwner);
            }
            ApplyDetail(item, def, status, existingOwner);
        }

        private static void ApplyDetail(AuditListItem item, SkillDefV3 def, string status, string existingOwner)
        {
            s_selectedItem = item;
            s_selectedDef = def;
            s_selectedStatus = status ?? "";

            bool isPending = string.Equals(status, "pending", StringComparison.Ordinal);
            bool isReviewed = string.Equals(status, "reviewed", StringComparison.Ordinal);
            bool hasDetail = item != null && (isPending || isReviewed);

            if (s_detailNameVal != null) s_detailNameVal.text = item != null && !string.IsNullOrEmpty(item.Name) ? item.Name : (item != null ? item.SkillId : "");
            if (s_detailTypeVal != null) s_detailTypeVal.text = def != null ? TypeZh(def.Kind) : "";
            if (s_detailWuhunVal != null) s_detailWuhunVal.text = def != null ? def.WuhunId : "";
            if (s_detailCdVal != null) s_detailCdVal.text = def != null ? Fmt(def.Cd) + "s" : "";
            if (s_detailSpiritVal != null) s_detailSpiritVal.text = def != null ? Fmt(def.CostSpirit) : "";
            if (s_detailDmgVal != null) s_detailDmgVal.text = def != null ? Fmt(def.DmgScale) : "";
            if (s_detailDescVal != null)
            {
                s_detailDescVal.text = def != null && !string.IsNullOrEmpty(def.DisplayDesc)
                    ? def.DisplayDesc
                    : (isReviewed && item != null ? (item.Result + (string.IsNullOrEmpty(item.Reason) ? "" : "：" + item.Reason)) : L.T("admin_audit_detail_empty"));
            }

            // 归属设置：待审可勾（初始值按覆写批准规则）；已审只读展示当时 shared；无选中置灰
            if (isPending)
            {
                s_sharedChecked = SkillAuditQueueRules.SharedCheckboxInitial(existingOwner);
                SetSharedInteractable(true);
            }
            else if (isReviewed)
            {
                s_sharedChecked = item != null && item.Shared;
                SetSharedInteractable(false);
            }
            else
            {
                s_sharedChecked = false;
                SetSharedInteractable(false);
            }
            RefreshSharedVisual();

            if (s_approveBtn != null) s_approveBtn.interactable = isPending;
            if (s_rejectBtn != null) s_rejectBtn.interactable = isPending;
        }

        private static void SetSharedInteractable(bool interactable)
        {
            if (s_sharedCheck != null) s_sharedCheck.interactable = interactable;
        }

        private static void RefreshSharedVisual()
        {
            if (s_sharedMark != null) s_sharedMark.text = s_sharedChecked ? "✓" : "";
        }

        private static void SetView(bool reviewed)
        {
            if (s_reviewedView == reviewed) return;
            s_reviewedView = reviewed;
            s_selectedSkillId = "";
            s_selectedItem = null;
            s_selectedDef = null;
            s_selectedStatus = "";
            DdUiKit.SetTabSelected(s_tabPending, s_tabPendingLabel, !reviewed);
            DdUiKit.SetTabSelected(s_tabReviewed, s_tabReviewedLabel, reviewed);
            RebuildList();
            RefreshDetailLocal();
        }

        // ============================================================================================
        // 列表重建
        // ============================================================================================

        private static void RebuildList()
        {
            if (s_listScroll == null || s_listScroll.content == null) return;

            for (int i = 0; i < s_rowRoots.Count; i++)
            {
                if (s_rowRoots[i] != null) UnityEngine.Object.Destroy(s_rowRoots[i]);
            }
            s_rowRoots.Clear();
            s_rowButtons.Clear();

            DdUiKit.SetTabSelected(s_tabPending, s_tabPendingLabel, !s_reviewedView);
            DdUiKit.SetTabSelected(s_tabReviewed, s_tabReviewedLabel, s_reviewedView);

            string query = s_searchField != null ? (s_searchField.text ?? "").Trim() : "";
            var visible = new List<AuditListItem>();
            for (int i = 0; i < s_items.Count; i++)
            {
                AuditListItem item = s_items[i];
                if (item == null) continue;
                if (item.IsReviewed != s_reviewedView) continue;
                if (!SkillAuditQueueRules.MatchFilter(item, query)) continue;
                visible.Add(item);
            }

            if (s_countText != null)
            {
                s_countText.text = s_reviewedView
                    ? L.F("admin_audit_count_reviewed", visible.Count)
                    : L.F("admin_audit_count_pending", visible.Count);
            }

            if (s_listEmptyText != null)
            {
                UnityEngine.Object.Destroy(s_listEmptyText.gameObject);
                s_listEmptyText = null;
            }

            RectTransform content = s_listScroll.content;
            if (visible.Count == 0)
            {
                s_listEmptyText = DdUiKit.NativeText(content, "AuditListEmpty", new Vector2(10f, 8f), new Vector2(340f, 40f),
                    12, DdUiKit.NativePalette.DimText, TextAnchor.UpperLeft, false);
                if (s_listEmptyText != null)
                {
                    s_listEmptyText.text = s_clientLoading
                        ? L.T("admin_audit_loading")
                        : (s_reviewedView ? L.T("admin_audit_empty_reviewed") : L.T("admin_audit_empty_pending"));
                    s_listEmptyText.textWrappingMode = TextWrappingModes.Normal;
                }
                content.sizeDelta = new Vector2(content.sizeDelta.x, 48f);
                return;
            }

            content.sizeDelta = new Vector2(content.sizeDelta.x, visible.Count * 52f + 8f);
            for (int i = 0; i < visible.Count; i++)
            {
                AuditListItem item = visible[i];
                string capturedId = item.SkillId;
                var rowRoot = DdUiKit.NewRect(content, "AuditRow" + i, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f));
                rowRoot.anchoredPosition = new Vector2(2f, -4f - i * 52f);
                rowRoot.sizeDelta = new Vector2(ListColW - 8f, 48f);
                var rowLayout = rowRoot.gameObject.AddComponent<LayoutElement>();
                rowLayout.preferredHeight = 48f;

                bool selected = string.Equals(capturedId, s_selectedSkillId, StringComparison.Ordinal);
                Color baseBg = selected ? DdUiKit.UiReskin.SelRow : new Color(1f, 1f, 1f, 0.04f);
                var bg = DdUiKit.NewImage(rowRoot, "Bg", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero,
                    baseBg, DdUiKit.RoundSprite(3f), Image.Type.Sliced, true);
                bg.rectTransform.anchorMin = Vector2.zero;
                bg.rectTransform.anchorMax = Vector2.one;
                bg.rectTransform.offsetMin = Vector2.zero;
                bg.rectTransform.offsetMax = Vector2.zero;

                var rowBtn = rowRoot.gameObject.AddComponent<Button>();
                rowBtn.targetGraphic = bg;
                rowBtn.navigation = new Navigation { mode = Navigation.Mode.None };
                ApplyFeedback(rowBtn, baseBg);
                int capturedIdx = s_items.IndexOf(item);
                rowBtn.onClick.AddListener(delegate { OnRowClick(capturedId); });

                var nameText = DdUiKit.NativeText(rowRoot, "Name", new Vector2(6f, 2f), new Vector2(ListColW - 24f, 18f),
                    13, selected ? DdUiKit.NativePalette.Accent : DdUiKit.NativePalette.BodyText, TextAnchor.MiddleLeft, false);
                if (nameText != null)
                {
                    nameText.text = string.IsNullOrEmpty(item.Name) ? item.SkillId : item.Name;
                    nameText.enableAutoSizing = false;
                    nameText.textWrappingMode = TextWrappingModes.NoWrap;
                    nameText.overflowMode = TextOverflowModes.Ellipsis;
                }

                string meta = item.SubmitterName + " · " + SkillAuditQueueRules.FormatUnixTime(item.IsReviewed ? item.ReviewUnix : item.SubmitUnix);
                var metaText = DdUiKit.NativeText(rowRoot, "Meta", new Vector2(6f, 24f), new Vector2(ListColW - 90f, 18f),
                    11, DdUiKit.NativePalette.DimText, TextAnchor.MiddleLeft, false);
                if (metaText != null)
                {
                    metaText.text = meta;
                    metaText.enableAutoSizing = false;
                    metaText.textWrappingMode = TextWrappingModes.NoWrap;
                    metaText.overflowMode = TextOverflowModes.Ellipsis;
                }

                if (item.IsReviewed)
                {
                    bool approved = string.Equals(item.Result, SkillAuditQueueRules.ResultApproved, StringComparison.Ordinal);
                    var resultText = DdUiKit.NativeText(rowRoot, "Result", new Vector2(ListColW - 84f, 24f), new Vector2(78f, 18f),
                        11, approved ? DdUiKit.UiReskin.OkLt : DdUiKit.UiReskin.BadLt, TextAnchor.MiddleRight, false);
                    if (resultText != null)
                    {
                        resultText.text = approved ? L.T("admin_audit_result_approved") : L.T("admin_audit_result_rejected");
                        resultText.fontStyle = FontStyles.Bold;
                    }
                }

                s_rowRoots.Add(rowRoot.gameObject);
                s_rowButtons.Add(rowBtn);
            }
        }

        private static void OnRowClick(string skillId)
        {
            s_selectedSkillId = skillId;
            RebuildList();
            if (IsServerOrSingle())
            {
                RefreshDetailLocal();
            }
            else
            {
                // 客机：懒拉详情
                s_clientDetailSeq = SkillAuditQueueRuntime.DetailSequence;
                SkillAuditQueueRuntime.RequestDef(skillId);
                ApplyDetail(null, null, "", "");   // 加载中占位
            }
        }

        // ============================================================================================
        // 动作回调
        // ============================================================================================

        private static void OnToggleShared()
        {
            if (!string.Equals(s_selectedStatus, "pending", StringComparison.Ordinal)) return;
            s_sharedChecked = !s_sharedChecked;
            RefreshSharedVisual();
        }

        private static void OnApprove()
        {
            if (!string.Equals(s_selectedStatus, "pending", StringComparison.Ordinal) || string.IsNullOrEmpty(s_selectedSkillId))
            {
                DouluoPlugin.ShowMsg(L.T("admin_audit_no_selection"));
                return;
            }
            if (IsServerOrSingle())
            {
                string reasonZh;
                bool ok = SkillAuditQueueRuntime.TryApproveLocal(s_selectedSkillId, s_sharedChecked, out reasonZh);
                DouluoPlugin.ShowMsg(ok ? L.T("admin_audit_hint") : (reasonZh ?? ""));
                s_selectedSkillId = "";
                Refresh();
            }
            else
            {
                long reqId;
                if (SkillAuditQueueRuntime.RequestAction(s_selectedSkillId, true, s_sharedChecked, "", out reqId))
                {
                    s_clientActionSeq = SkillAuditQueueRuntime.ActionSequence;
                }
            }
        }

        private static void OnReject()
        {
            if (!string.Equals(s_selectedStatus, "pending", StringComparison.Ordinal) || string.IsNullOrEmpty(s_selectedSkillId))
            {
                DouluoPlugin.ShowMsg(L.T("admin_audit_no_selection"));
                return;
            }
            string reason = s_reasonField != null ? (s_reasonField.text ?? "").Trim() : "";
            if (IsServerOrSingle())
            {
                string reasonZh;
                bool ok = SkillAuditQueueRuntime.TryRejectLocal(s_selectedSkillId, reason, out reasonZh);
                DouluoPlugin.ShowMsg(ok ? L.T("admin_audit_reject") : (reasonZh ?? ""));
                s_selectedSkillId = "";
                Refresh();
            }
            else
            {
                long reqId;
                if (SkillAuditQueueRuntime.RequestAction(s_selectedSkillId, false, false, reason, out reqId))
                {
                    s_clientActionSeq = SkillAuditQueueRuntime.ActionSequence;
                }
            }
        }

        // ============================================================================================
        // 客机管理员轮询（AdminPanel.Tick 委托；纯读取回执 seq，不碰状态机）
        // ============================================================================================

        public static void Tick()
        {
            if (!s_built || IsServerOrSingle()) return;

            // 列表回执
            if (s_clientLoading && SkillAuditQueueRuntime.ListSequence != s_clientListSeq && SkillAuditQueueRuntime.HasListReply)
            {
                s_clientListSeq = SkillAuditQueueRuntime.ListSequence;
                s_clientLoading = false;
                ParseClientList();
                RebuildList();
            }
            else if (s_clientLoading && s_clientListRequestedAt >= 0f && Time.time - s_clientListRequestedAt > ClientTimeoutSeconds)
            {
                s_clientLoading = false;
                s_items = new List<AuditListItem>();
                RebuildList();
                DouluoPlugin.ShowMsg(L.T("admin_audit_old_server"));
            }

            // 详情回执
            if (SkillAuditQueueRuntime.DetailSequence != s_clientDetailSeq)
            {
                s_clientDetailSeq = SkillAuditQueueRuntime.DetailSequence;
                ParseClientDetail();
            }

            // 动作回执
            if (SkillAuditQueueRuntime.ActionSequence != s_clientActionSeq)
            {
                s_clientActionSeq = SkillAuditQueueRuntime.ActionSequence;
                DouluoPlugin.ShowMsg(SkillAuditQueueRuntime.LatestActionReasonZh);
                if (SkillAuditQueueRuntime.LatestActionOk)
                {
                    s_selectedSkillId = "";
                    Refresh();
                }
            }
        }

        private static void ParseClientList()
        {
            List<AuditListItem> items;
            string error;
            if (!SkillAuditQueueRules.TryParseItems(SkillAuditQueueRuntime.LatestListJson, out items, out error))
            {
                DouluoPlugin.Log.LogWarning("[AdminPanel] 审核列表解析失败：" + (error ?? ""));
                items = new List<AuditListItem>();
            }
            s_items = items;
        }

        private static void ParseClientDetail()
        {
            string status = SkillAuditQueueRuntime.LatestDetailStatus;
            if (string.Equals(status, "missing", StringComparison.Ordinal))
            {
                ApplyDetail(null, null, "", "");
                return;
            }
            AuditListItem item;
            string existingOwner;
            string error;
            if (!SkillAuditQueueRules.TryParseDetailMetadata(SkillAuditQueueRuntime.LatestDetailMetadataJson, out item, out existingOwner, out error))
            {
                ApplyDetail(null, null, "", "");
                return;
            }
            SkillDefV3 def = null;
            if (string.Equals(status, "pending", StringComparison.Ordinal) && !string.IsNullOrEmpty(SkillAuditQueueRuntime.LatestDetailDefJson))
            {
                SkillDefV3 parsed;
                string derr;
                if (SkillDefV3Json.TryDeserialize(SkillAuditQueueRuntime.LatestDetailDefJson, out parsed, out derr))
                {
                    def = parsed;
                }
            }
            ApplyDetail(item, def, status, existingOwner);
        }

        // ============================================================================================
        // 探针访问器（AdminPanelAuditTab 自有一份；admin.audit.* 元素 src 锚落本文件）
        // ============================================================================================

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
                    case "admin.audit.shared": return s_sharedCheck;
                    case "admin.audit.approve": return s_approveBtn;
                    case "admin.audit.reject": return s_rejectBtn;
                    default: return null;
                }
            }
            switch (family)
            {
                case "admin.audit.row": return RowButton(index);
                default: return null;
            }
        }

        private static Button RowButton(int index)
        {
            if (index < 0 || index >= s_rowButtons.Count) return null;
            return s_rowButtons[index];
        }

        public static int ProbeFamilyCount(string family)
        {
            switch (family)
            {
                case "admin.audit.row": return s_rowButtons.Count;
                default: return 0;
            }
        }

        // ============================================================================================
        // 工具
        // ============================================================================================

        private static bool IsServerOrSingle()
        {
            try { return ZNet.instance == null || ZNet.instance.IsServer(); }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[AdminPanel] ZNet 判定失败（fail-closed）：" + e.Message);
                return false;
            }
        }

        private static string TypeZh(SkillDefKind kind)
        {
            switch (kind)
            {
                case SkillDefKind.Passive: return L.T("admin_audit_type_passive");
                default: return L.T("admin_audit_type_active");
            }
        }

        private static string Fmt(float v)
        {
            if (float.IsNaN(v) || float.IsInfinity(v)) return "0";
            return v.ToString("0.##", CultureInfo.InvariantCulture);
        }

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

        private static void ApplyFeedback(Button btn, Color baseColor)
        {
            if (btn == null) return;
            btn.colors = FeedbackColors(baseColor, DdUiKit.NativePalette.FrameHi);
        }
    }
}
