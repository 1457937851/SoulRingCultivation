using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace DouluoDalu
{
    // ============================================================================================
    // forge-audit（技能审核队列）§4.7（玩家侧）：「我的投稿」折叠区。
    //
    // 挂载点：SkillForgePanel.BuildLeftColumn 在左栏最后（层级最后 ⇒ 盖在上层），顶部让位折叠头
    // （搜索框/类目/列表整体下移 32px，见 SkillForgePanel）。
    //
    // 结构（相对面板左栏原点）：
    //   · 折叠头（默认收起）＝「> 我的投稿」点击切换展开/收起；
    //   · 展开时头部右侧多一枚「刷新」小钮 + 下方一个固定高滚动列表（浮层覆盖搜索/类目/列表，不挤压既有布局）。
    //
    // 数据源：
    //   · host/单人 = SkillAuditQueueRuntime.ListVisibleLocal() 过滤到「本人」（submitter_owner == 本机角色 ID）；
    //     host/单人投稿恒直入池（不审自己），故「我的投稿」通常为空；
    //   · 客机 = SkillAuditQueueRuntime.RequestList()（kind 1，服务器侧自过滤仅本人），回执经
    //     SkillAuditQueueRules.TryParseItems 解析；回执/超时由本文件自带的轻量 MonoBehaviour 轮询
    //     （MySubmissionsPoller.Update → Tick），不占主插件 Update。
    // 行 = 技能名 + 状态（待审/✓通过/×拒绝） + 审核时间 + 拒绝原因（拒时，仅本人可见，服务器已过滤）。
    // ============================================================================================
    public static class SkillForgeMySubmissionsView
    {
        // 布局常量（相对 SkillForgePanel 左栏；与 SkillForgePanel.BuildLeftColumn 的让位偏移一致）
        private const float HeaderY = 56f;
        private const float HeaderH = 26f;
        private const float ContentY = 88f;
        private const float ContentH = 148f;
        private const float RowH = 52f;

        private const float ClientTimeoutSeconds = 5f;

        private static float s_leftW;

        // ---- 头部 ----
        private static Button s_headerBtn;
        private static TMP_Text s_headerLabel;
        private static Button s_refreshBtn;

        // ---- 内容 ----
        private static ScrollRect s_listScroll;
        private static readonly List<GameObject> s_rowRoots = new List<GameObject>();
        private static TMP_Text s_emptyText;

        // ---- 状态 ----
        private static bool s_expanded;
        private static List<AuditListItem> s_items = new List<AuditListItem>();
        private static bool s_clientLoading;
        private static bool s_offline;
        private static bool s_timedOut;
        private static long s_clientListSeq = -1;
        private static float s_clientListRequestedAt = -1f;

        private static bool s_built;

        // ============================================================================================
        // 构建（SkillForgePanel.BuildLeftColumn 末尾调用一次）
        // ============================================================================================

        public static void Build(RectTransform panelRoot, float leftX, float leftW)
        {
            if (panelRoot == null || s_built) return;
            s_leftW = leftW;

            // 折叠头（点击切换展开/收起；不做选中态，故不调 SetTabSelected）
            s_headerBtn = DdUiKit.NativeTab(panelRoot, "MySubHeader", "",
                new Vector2(leftX, HeaderY), new Vector2(leftW - 58f, HeaderH), 12, out s_headerLabel);
            if (s_headerBtn != null)
            {
                s_headerBtn.navigation = new Navigation { mode = Navigation.Mode.None };
                s_headerBtn.onClick.AddListener(Toggle);
            }

            // 「刷新」小钮（展开时才显示）
            s_refreshBtn = DdUiKit.NativeTab(panelRoot, "MySubRefresh", L.T("forge_my_submit_refresh"),
                new Vector2(leftX + leftW - 54f, HeaderY), new Vector2(54f, HeaderH), 12, out TMP_Text _);
            if (s_refreshBtn != null)
            {
                s_refreshBtn.navigation = new Navigation { mode = Navigation.Mode.None };
                s_refreshBtn.onClick.AddListener(Refresh);
            }

            // 列表（展开时才显示）
            RectTransform listContent;
            s_listScroll = DdUiKit.NativeScrollBox(panelRoot, "MySubScroll",
                new Vector2(leftX, ContentY), new Vector2(leftW, ContentH), 4f, 4f, 4f, out listContent,
                DdUiKit.NativePalette.ScrollWoodFill, plainEdge: true);
            if (s_listScroll != null)
            {
                s_listScroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
                s_listScroll.scrollSensitivity = 40f;
                // 轻量轮询器挂在列表 GO 上：展开时（activeInHierarchy）才跑，收起即停。
                s_listScroll.gameObject.AddComponent<MySubmissionsPoller>();
            }

            s_built = true;
            ApplyFold();   // 默认收起
        }

        // ============================================================================================
        // 折叠 / 刷新
        // ============================================================================================

        private static void Toggle()
        {
            s_expanded = !s_expanded;
            ApplyFold();
            if (s_expanded) Refresh();
        }

        private static void ApplyFold()
        {
            if (s_headerLabel != null) s_headerLabel.text = (s_expanded ? "v " : "> ") + L.T("forge_my_submit_title");
            if (s_refreshBtn != null) s_refreshBtn.gameObject.SetActive(s_expanded);
            if (s_listScroll != null) s_listScroll.gameObject.SetActive(s_expanded);
        }

        /// <summary>投稿已发出时由 SkillForgePanel.OnSaveToLibrary 调：若已展开则立即刷新一次。</summary>
        public static void NotifySubmitSent()
        {
            if (s_built && s_expanded) Refresh();
        }

        public static void Refresh()
        {
            if (!s_built) return;
            if (IsServerOrSingle())
            {
                s_clientLoading = false;
                s_offline = false;
                s_timedOut = false;
                s_items = ListOwnLocal();
                RebuildList();
            }
            else if (!ConnectedToServer())
            {
                s_offline = true;
                s_clientLoading = false;
                s_timedOut = false;
                s_items = new List<AuditListItem>();
                RebuildList();
            }
            else
            {
                s_offline = false;
                s_timedOut = false;
                s_clientLoading = true;
                s_clientListSeq = SkillAuditQueueRuntime.ListSequence;
                s_clientListRequestedAt = Time.realtimeSinceStartup;
                SkillAuditQueueRuntime.RequestList();
                RebuildList();   // 保留旧 items（若有），回执到达前不闪烁清空
            }
        }

        // ============================================================================================
        // 轮询（MySubmissionsPoller.Update → Tick；客机 + 展开态才处理回执/超时）
        // ============================================================================================

        public static void Tick()
        {
            if (!s_built || !s_expanded || IsServerOrSingle()) return;

            if (s_clientLoading && SkillAuditQueueRuntime.HasListReply
                && SkillAuditQueueRuntime.ListSequence != s_clientListSeq)
            {
                s_clientListSeq = SkillAuditQueueRuntime.ListSequence;
                s_clientLoading = false;
                ParseClientList();
                RebuildList();
            }
            else if (s_clientLoading && s_clientListRequestedAt >= 0f
                && Time.realtimeSinceStartup - s_clientListRequestedAt > ClientTimeoutSeconds)
            {
                s_clientLoading = false;
                s_timedOut = true;
                s_items = new List<AuditListItem>();
                RebuildList();
            }
        }

        private static void ParseClientList()
        {
            List<AuditListItem> items;
            string error;
            if (!SkillAuditQueueRules.TryParseItems(SkillAuditQueueRuntime.LatestListJson, out items, out error))
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[SkillForge] 我的投稿列表解析失败：" + (error ?? ""));
                items = new List<AuditListItem>();
            }
            s_items = items;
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

            if (s_emptyText != null)
            {
                UnityEngine.Object.Destroy(s_emptyText.gameObject);
                s_emptyText = null;
            }

            RectTransform content = s_listScroll.content;
            if (s_items == null || s_items.Count == 0)
            {
                string empty = ResolveEmptyText();
                if (!string.IsNullOrEmpty(empty))
                {
                    s_emptyText = DdUiKit.NativeText(content, "MySubEmpty", new Vector2(10f, 8f), new Vector2(s_leftW - 24f, 44f),
                        12, DdUiKit.NativePalette.DimText, TextAnchor.UpperLeft, false);
                    if (s_emptyText != null) s_emptyText.textWrappingMode = TextWrappingModes.Normal;
                }
                content.sizeDelta = new Vector2(content.sizeDelta.x, 52f);
                return;
            }

            content.sizeDelta = new Vector2(content.sizeDelta.x, s_items.Count * (RowH + 4f) + 8f);
            for (int i = 0; i < s_items.Count; i++)
            {
                BuildRow(content, "MySubRow" + i, s_items[i], i);
            }
        }

        private static void BuildRow(RectTransform content, string name, AuditListItem item, int index)
        {
            if (item == null) return;
            var rowRoot = DdUiKit.NewRect(content, name, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f));
            rowRoot.anchoredPosition = new Vector2(2f, -4f - index * (RowH + 4f));
            rowRoot.sizeDelta = new Vector2(s_leftW - 8f, RowH);
            var layout = rowRoot.gameObject.AddComponent<LayoutElement>();
            layout.preferredHeight = RowH;

            var bg = DdUiKit.NewImage(rowRoot, "Bg", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero, Vector2.zero, new Color(1f, 1f, 1f, 0.04f), DdUiKit.RoundSprite(3f), Image.Type.Sliced, true);
            bg.rectTransform.anchorMin = Vector2.zero;
            bg.rectTransform.anchorMax = Vector2.one;
            bg.rectTransform.offsetMin = Vector2.zero;
            bg.rectTransform.offsetMax = Vector2.zero;

            var nameText = DdUiKit.NativeText(rowRoot, "Name", new Vector2(6f, 2f), new Vector2(s_leftW - 24f, 18f),
                13, DdUiKit.NativePalette.BodyText, TextAnchor.MiddleLeft, false);
            if (nameText != null)
            {
                nameText.text = string.IsNullOrEmpty(item.Name) ? item.SkillId : item.Name;
                nameText.enableAutoSizing = false;
                nameText.textWrappingMode = TextWrappingModes.NoWrap;
                nameText.overflowMode = TextOverflowModes.Ellipsis;
            }

            string status;
            if (!item.IsReviewed)
            {
                status = L.T("forge_my_submit_pending");
            }
            else if (string.Equals(item.Result, SkillAuditQueueRules.ResultApproved, StringComparison.Ordinal))
            {
                status = L.T("forge_my_submit_approved");
            }
            else
            {
                status = L.T("forge_my_submit_rejected");
            }
            string time = SkillAuditQueueRules.FormatUnixTime(item.IsReviewed ? item.ReviewUnix : item.SubmitUnix);

            var metaText = DdUiKit.NativeText(rowRoot, "Meta", new Vector2(6f, 22f), new Vector2(s_leftW - 24f, 18f),
                11, DdUiKit.NativePalette.DimText, TextAnchor.MiddleLeft, false);
            if (metaText != null)
            {
                metaText.text = status + " · " + time;
                metaText.enableAutoSizing = false;
                metaText.textWrappingMode = TextWrappingModes.NoWrap;
                metaText.overflowMode = TextOverflowModes.Ellipsis;
            }

            // 拒绝且原因非空 ⇒ 第三行显示拒绝原因（只读展示，服务器已过滤仅本人可见）
            if (item.IsReviewed
                && !string.Equals(item.Result, SkillAuditQueueRules.ResultApproved, StringComparison.Ordinal)
                && !string.IsNullOrEmpty(item.Reason))
            {
                var reasonText = DdUiKit.NativeText(rowRoot, "Reason", new Vector2(6f, 40f), new Vector2(s_leftW - 24f, 12f),
                    10, DdUiKit.UiReskin.BadLt, TextAnchor.MiddleLeft, false);
                if (reasonText != null)
                {
                    reasonText.text = item.Reason;
                    reasonText.enableAutoSizing = false;
                    reasonText.textWrappingMode = TextWrappingModes.NoWrap;
                    reasonText.overflowMode = TextOverflowModes.Ellipsis;
                }
            }

            s_rowRoots.Add(rowRoot.gameObject);
        }

        private static string ResolveEmptyText()
        {
            if (IsServerOrSingle()) return L.T("forge_my_submit_empty");
            if (s_clientLoading) return "";
            if (s_timedOut) return L.T("forge_my_submit_timeout");
            if (s_offline) return L.T("forge_my_submit_offline");
            return L.T("forge_my_submit_empty");
        }

        // ============================================================================================
        // 工具
        // ============================================================================================

        private static List<AuditListItem> ListOwnLocal()
        {
            string ownerId = SkillOwnerIdentity.LocalOwnerId();
            List<AuditListItem> all = SkillAuditQueueRuntime.ListVisibleLocal();
            var mine = new List<AuditListItem>();
            for (int i = 0; i < all.Count; i++)
            {
                var it = all[i];
                if (it != null && string.Equals(it.SubmitterOwner ?? "", ownerId ?? "", StringComparison.Ordinal))
                    mine.Add(it);
            }
            return mine;
        }

        private static bool IsServerOrSingle()
        {
            try { return ZNet.instance == null || ZNet.instance.IsServer(); }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[SkillForge] ZNet 判定失败（fail-closed）：" + e.Message);
                return false;
            }
        }

        private static bool ConnectedToServer()
        {
            try
            {
                if (ZNet.instance == null || ZRoutedRpc.instance == null) return false;
                if (ZNet.instance.IsServer()) return false;
                ZNetPeer sp = ZNet.instance.GetServerPeer();
                return sp != null && sp.m_uid != 0L;
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[SkillForge] 服务器连接判定失败：" + e.Message);
                return false;
            }
        }
    }

    /// <summary>「我的投稿」回执/超时轮询（挂在列表 GO 上，展开时才 Update）。</summary>
    internal sealed class MySubmissionsPoller : MonoBehaviour
    {
        private void Update()
        {
            SkillForgeMySubmissionsView.Tick();
        }
    }
}
