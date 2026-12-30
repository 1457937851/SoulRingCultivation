using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace DouluoDalu
{
    // ================================================================================================
    // M4 工单 04 切片 D：原生「技能」页（_viewSkills）+ 魂骨业务动作公共入口（供外观页复用）。
    //   1) 技能页（T4′ J10 重排）：`9槽魂技（真实数值）`
    //      · 3×3 原生 NativeSlot 双模交互换位格（Z/B/N、J/K/L、I/O/P；点击两下选中高亮金框互换
    //        + 拖拽直接互换 + 悬停 Tooltip 显示真实 CDR 冷却 / 耗魂 / 被动数值与真身联动）；
    //      · 3×3 九张详情卡（NativePanelCard）：槽键名＋技能名 / 环年份行（年份＋继承词缀）/
    //        介绍（Ellipsis 截断）/ 数值＋CD（主动 SkillTooltipBody、被动 PassivePreviewText、真身 TrueBodySummary）；
    //        边框色＝EffectiveRingYear → RingCardBorderRules（J2 万年档提亮下限），空槽灰卡灰边；
    //      · 魂环档案区与紧凑竖表已按 J10 整块撤除（本页零 ScrollRect，9 槽＋9 卡全可见）；
    //   2) 魂骨公共动作：StripBone（5s 部位锁 + 满包禁剥离保护 + 音效反馈）/ FuseBestBone /
    //      FuseAllBestBones / BuildSnapshots / HasEmptySlot / RefreshTabsAndBadge（金色 ↑ 角标）。
    // 硬约束：全程复用 InventoryGui 原生 EventSystem；严禁 CursorFreedom / GUIManager.BlockInput /
    //   新建 EventSystem；零新增空/静默 catch；TMP 零警告（enableAutoSizing=false + textWrappingMode）。
    // ================================================================================================
    public static class CraftingTabBoneView
    {

        private sealed class SkillDetailCard
        {
            public RectTransform Root;
            public Image Frame;
            public Image Bg;
            public TMP_Text Title;
            public TMP_Text Year;
            public TMP_Text Desc;
            public TMP_Text Stats;
        }

        private sealed class SkillsViewState
        {
            public RectTransform Content;
            public TMP_Text SkillHeader;
            public readonly NativeSlot[] SlotCards = new NativeSlot[SkillSlotSwapState.SlotCount];
            public TMP_Text SwapHint;
            public readonly SkillDetailCard[] DetailCards = new SkillDetailCard[SkillSlotSwapState.SlotCount];
            public SkillSlotSwapState Swap;
            public DdTooltip Tooltip;
            public Action<int, int> ExecuteSwap;
            public bool Built;
        }

        private static SkillsViewState s_skills;

        // ---------- 技能页构建（幂等：同一内容根不重建，宿主重建时按引用变化重建） ----------

        /// <summary>构建或复用原生「技能」页（魂环档案 + 9 槽双模换位格 + 九槽数值一览表）。</summary>
        public static RectTransform BuildSkillsView(
            RectTransform view,
            float panelWidth,
            SkillSlotSwapState swap,
            DdTooltip tooltip,
            Action<int, int> executeSwap)
        {
            if (view == null) return null;
            if (s_skills != null && s_skills.Content != null && ReferenceEquals(s_skills.Content.parent, view))
            {
                s_skills.Swap = swap;
                s_skills.Tooltip = tooltip;
                s_skills.ExecuteSwap = executeSwap;
                return s_skills.Content;
            }
            s_skills = new SkillsViewState
            {
                Swap = swap,
                Tooltip = tooltip,
                ExecuteSwap = executeSwap,
            };
            return BuildSkillsContent(view, panelWidth);
        }

        /// <summary>兼容入口：按默认宽构建技能页。</summary>
        public static RectTransform BuildRingsView(RectTransform view)
        {
            return BuildSkillsView(view, 1040f, null, null, null);
        }

        /// <summary>宿主创建/更新 Tooltip 后挂接。</summary>
        public static void AttachTooltip(DdTooltip tooltip)
        {
            if (s_skills != null) s_skills.Tooltip = tooltip;
        }

        /// <summary>宿主销毁时释放静态视图引用，避免跨局残留。</summary>
        public static void ResetViewState()
        {
            s_skills = null;
        }

        private static RectTransform BuildSkillsContent(RectTransform view, float panelWidth)
        {
            float w = Mathf.Max(220f, view.rect.width);
            float h = Mathf.Max(360f, view.rect.height);
            float s = CharSheetLayoutRules.ScaleFromWidth(panelWidth);

            const float padX = 12f;
            float innerW = Mathf.Max(180f, w - padX * 2f);

            var content = DdUiKit.NewRect(view, "Content", Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f));
            content.offsetMin = Vector2.zero;
            content.offsetMax = Vector2.zero;

            int headerFont = Mathf.RoundToInt(Mathf.Clamp(13f * s, 11f, 14f));
            int slotFont = Mathf.RoundToInt(Mathf.Clamp(11f * s, 9f, 11f));
            int hintFont = Mathf.RoundToInt(Mathf.Clamp(10f * s, 8f, 10f));

            // 垂直预算（T4′ J10 / Y5）：魂环档案区 + 大滚动框与紧凑竖表整块撤除后，全页只剩
            // 「9 槽网格 + 9 详情卡」两区、零 ScrollRect。默认 1920 画布 / panelW=1040 / h=607 / s≈1.1064：
            //   headerTop=8 → 标题 22 + 分隔线(25) ⇒ gridY=40；slotH=36；gridH=36*3+4*2=116 → 156；
            //   SwapHint 5px → 161（高 16）→ 177；cardsTop=182；卡片可用高 607-182-8=417；
            //   3 列卡宽 StatCardWidth(490, 6, 3) ≈ 159.3；3 行行距 8 ⇒ 卡高 (417-16)/3 ≈ 133.7；
            //   末行底 = 182 + 3*133.7 + 2*8 = 599（恰好留 8px 底边距）；全页无滚动、字号 ≥ 9px。
            float slotH = Mathf.Clamp(Mathf.Round(33f * s), 28f, 36f);
            const float slotGapX = 6f;
            const float slotGapY = 4f;
            float gridH = slotH * 3f + slotGapY * 2f;
            const float skillHeaderH = 32f; // 标题 22 + 分隔线 3 + 间距 7
            const float hintH = 16f;
            const float cardsTopGap = 5f;
            const float cardsBottomPad = 8f;
            const float cardGapX = 6f;
            const float cardGapY = 8f;
            const float headerTop = 8f;
            float gridY = headerTop + skillHeaderH;
            float hintY = gridY + gridH + 5f;
            float cardsTop = hintY + hintH + cardsTopGap;

            // 1) 标题：九槽魂技（真实数值）——宽度避开右上五入口按钮（魂技工坊 76 / 演出精调 76 / 管理 84 / 成长路线 84 / 魂力投入 84 + 4×间隙 + 右边距 12 ≈ 432）
            float headerW = Mathf.Max(90f, innerW - 440f);
            s_skills.SkillHeader = CreateSingleLineText(content, "SkillHeader",
                new Vector2(padX, headerTop), new Vector2(headerW, 22f), headerFont,
                DdUiKit.NativePaletteLegacy.Accent, TextAnchor.MiddleLeft, TextOverflowModes.Ellipsis);
            if (s_skills.SkillHeader != null) s_skills.SkillHeader.text = L.F("rings_section_skills", RingArchiveRules.MaxRings);
            DdUiKit.NativeDivider(content, "SkillDivider", new Vector2(padX, headerTop + 25f), innerW, DdUiKit.UiSkinPalette.Legacy);

            // 2) 3×3 双模换位格（9 槽网格，保留点击/拖拽换位与悬停 Tooltip）
            float slotW = CharSheetLayoutRules.StatCardWidth(innerW, slotGapX, 3);
            for (int i = 0; i < SkillSlotSwapState.SlotCount; i++)
            {
                int idx = i;
                int col = i % 3;
                int row = i / 3;
                float x = padX + col * (slotW + slotGapX);
                float y = gridY + row * (slotH + slotGapY);
                var ns = NativeSlot.Create(content, "SkillSlot" + i,
                    new Vector2(x, y), new Vector2(slotW, slotH), DdUiKit.NativePaletteLegacy.ActiveText, DdUiKit.NativePaletteLegacy.Dim, 0f, true);
                ConfigureSkillSlotVisuals(ns, slotW, slotH, slotFont);
                WireSkillSlotEvents(ns, idx);
                s_skills.SlotCards[i] = ns;
            }

            s_skills.SwapHint = CreateSingleLineText(content, "SwapHint",
                new Vector2(padX, hintY), new Vector2(innerW, hintH), hintFont,
                DdUiKit.NativePaletteLegacy.DimText, TextAnchor.MiddleLeft, TextOverflowModes.Ellipsis);

            // 3) 3×3 九张详情卡（T4′b J10）：纯展示卡（无点击/无拖拽，不加 uiprobe 新锚）；内容由 RefreshSkillDetailCards 刷新
            float cardW = CharSheetLayoutRules.StatCardWidth(innerW, cardGapX, 3);
            float cardAvail = Mathf.Max(84f, h - cardsTop - cardsBottomPad);
            float cardH = Mathf.Max(52f, (cardAvail - cardGapY * 2f) / 3f);
            for (int i = 0; i < SkillSlotSwapState.SlotCount; i++)
            {
                int col = i % 3;
                int row = i / 3;
                float x = padX + col * (cardW + cardGapX);
                float y = cardsTop + row * (cardH + cardGapY);
                s_skills.DetailCards[i] = BuildSkillDetailCard(content, i,
                    new Vector2(x, y), new Vector2(cardW, cardH), s);
            }

            s_skills.Content = content;
            s_skills.Built = true;
            return content;
        }

        private static SkillDetailCard BuildSkillDetailCard(
            Transform parent,
            int idx,
            Vector2 pos,
            Vector2 size,
            float panelScale)
        {
            var card = new SkillDetailCard();
            var panel = NativePanelCard.Create(parent, "SkillDetailCard" + idx, pos, size, 0.42f);
            card.Root = panel.Root;
            card.Frame = panel.Frame;
            card.Bg = panel.Bg;

            const float pad = 5f;
            float textW = Mathf.Max(24f, size.x - pad * 2f);
            int titleFont = Mathf.RoundToInt(Mathf.Clamp(11f * panelScale, 9f, 11f));
            const int metaFont = 9; // 全页最小字号：J10 预算禁 < 9px

            // 槽键名＋技能名（单行 Ellipsis）
            card.Title = DdUiKit.NativeText(card.Root, "Title",
                new Vector2(pad, 4f), new Vector2(textW, 15f), titleFont,
                DdUiKit.NativePaletteLegacy.Accent, TextAnchor.MiddleLeft, false);
            if (card.Title != null)
            {
                card.Title.enableAutoSizing = false;
                card.Title.textWrappingMode = TextWrappingModes.NoWrap;
                card.Title.overflowMode = TextOverflowModes.Ellipsis;
            }

            // 环年份行：年份文字＋继承词缀（单行 Ellipsis）
            card.Year = DdUiKit.NativeText(card.Root, "Year",
                new Vector2(pad, 19f), new Vector2(textW, 13f), metaFont,
                DdUiKit.NativePaletteLegacy.BodyText, TextAnchor.MiddleLeft, false);
            if (card.Year != null)
            {
                card.Year.enableAutoSizing = false;
                card.Year.textWrappingMode = TextWrappingModes.NoWrap;
                card.Year.overflowMode = TextOverflowModes.Ellipsis;
            }

            // 介绍（效果文本＋元素行）：固定 2 行几何上限（≈30px）+ Ellipsis，绝不溢出裁切
            card.Desc = DdUiKit.NativeText(card.Root, "Desc",
                new Vector2(pad, 33f), new Vector2(textW, 30f), metaFont,
                DdUiKit.NativePaletteLegacy.DimText, TextAnchor.UpperLeft, false);
            if (card.Desc != null)
            {
                card.Desc.enableAutoSizing = false;
                card.Desc.textWrappingMode = TextWrappingModes.Normal;
                card.Desc.overflowMode = TextOverflowModes.Ellipsis;
            }

            // 数值＋CD（主动 / 被动 / 真身）：吃满卡片余高，多行 Ellipsis
            float statsY = 64f;
            card.Stats = DdUiKit.NativeText(card.Root, "Stats",
                new Vector2(pad, statsY), new Vector2(textW, Mathf.Max(12f, size.y - statsY - 4f)), metaFont,
                DdUiKit.NativePaletteLegacy.Num, TextAnchor.UpperLeft, false);
            if (card.Stats != null)
            {
                card.Stats.enableAutoSizing = false;
                card.Stats.textWrappingMode = TextWrappingModes.Normal;
                card.Stats.overflowMode = TextOverflowModes.Ellipsis;
            }

            return card;
        }

        private static void ConfigureSkillSlotVisuals(NativeSlot ns, float slotW, float slotH, int slotFont)
        {
            if (ns == null) return;
            if (ns.Label != null)
            {
                ns.Label.enableAutoSizing = false;
                ns.Label.textWrappingMode = TextWrappingModes.NoWrap;
                ns.Label.overflowMode = TextOverflowModes.Ellipsis;
                ns.Label.alignment = TextAlignmentOptions.Left;
                ns.Label.rectTransform.anchoredPosition = new Vector2(6f, -2f);
                ns.Label.rectTransform.sizeDelta = new Vector2(Mathf.Max(16f, slotW - 42f), Mathf.Max(12f, slotH - 7f));
                ns.SetLabelFontSize(slotFont);
            }
            if (ns.CornerBadge != null)
            {
                ns.CornerBadge.enableAutoSizing = false;
                ns.CornerBadge.textWrappingMode = TextWrappingModes.NoWrap;
                ns.CornerBadge.overflowMode = TextOverflowModes.Overflow;
                ns.CornerBadge.alignment = TextAlignmentOptions.TopRight;
                ns.CornerBadge.fontSize = 9;
                ns.CornerBadge.rectTransform.anchoredPosition = new Vector2(slotW - 35f, -2f);
                ns.CornerBadge.rectTransform.sizeDelta = new Vector2(31f, 14f);
            }
        }

        private static void WireSkillSlotEvents(NativeSlot ns, int idx)
        {
            if (ns == null || ns.Root == null) return;

            var click = ns.Root.gameObject.AddComponent<SkillSlotClick>();
            click.SlotIndex = idx;
            click.Clicked = delegate (int slotIdx, bool dragging)
            {
                if (dragging) return; // 拖拽收尾的抬起绝不当作点击
                OnSlotClicked(slotIdx);
            };

            var drag = ns.Root.gameObject.AddComponent<DdDragAdapter>();
            drag.BeginDragging = delegate (PointerEventData e)
            {
                HideTooltip();
                OnSlotBeginDrag(idx);
            };
            drag.Dropped = delegate (PointerEventData e)
            {
                OnSlotDrop(idx);
            };
            drag.EndDragging = delegate (PointerEventData e)
            {
                OnSlotEndDrag();
            };

            ns.PointerEntered = delegate (PointerEventData e) { ShowSlotTooltip(idx); };
            ns.PointerExited = delegate (PointerEventData e) { HideTooltip(); };
        }

        private static TMP_Text CreateSingleLineText(
            Transform parent,
            string name,
            Vector2 pos,
            Vector2 size,
            int fontSize,
            Color color,
            TextAnchor align,
            TextOverflowModes overflow)
        {
            var tmp = DdUiKit.NativeText(parent, name, pos, size, fontSize, color, align, false);
            if (tmp != null)
            {
                tmp.enableAutoSizing = false;
                tmp.textWrappingMode = TextWrappingModes.NoWrap;
                tmp.overflowMode = overflow;
            }
            return tmp;
        }

        // ---------- 金色 ↑ 角标（任何页签 / 刚打开背包都实时准确；M6-02 起挂「魂骨」子页签按钮右上角） ----------

        public static void RefreshTabsAndBadge(CraftingTabHost host)
        {
            try
            {
                if (host == null) return;
                var p = Player.m_localPlayer;
                var soul = p != null ? SoulState.Ensure(p) : null;
                var badge = host.BonesTabBadge;
                if (badge != null) badge.gameObject.SetActive(BoneCompareRules.HasUpgradeBadge(BuildSnapshots(p, soul)));
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[CraftingTabs] tabs/badge refresh failed: " + e.Message);
            }
        }

        // ---------- 「技能」视图刷新 ----------

        /// <summary>刷新技能页全部内容：9 槽双模换位格与 9 张详情卡（T4′ J10；魂环档案与竖表已撤）。</summary>
        public static void RefreshSkillsView()
        {
            if (s_skills == null || !s_skills.Built) return;
            try
            {
                var p = Player.m_localPlayer;
                if (p == null) return;
                var soul = SoulState.Ensure(p);

                RefreshSlotCells(soul);
                RefreshSkillDetailCards(p, soul);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[CraftingTabs] skills view refresh failed: " + e.Message);
            }
        }

        /// <summary>兼容别名（转调 RefreshSkillsView）。</summary>
        public static void RefreshRingsView()
        {
            RefreshSkillsView();
        }

        private static void RefreshSlotCells(SoulState soul)
        {
            if (s_skills == null || soul == null) return;
            var learned = SkillSystem.ParseLearned(soul.LearnedSkills);
            var swap = s_skills.Swap;

            // M8-17 G1：刷新上界 = min(活动 MaxSlots, 构建数组长度)；shrink 时多余格隐藏，grow 不越界
            int renderable = SkillSlotRules.RenderableSlots(s_skills.SlotCards.Length);
            for (int i = 0; i < renderable; i++)
            {
                var ns = s_skills.SlotCards[i];
                if (ns == null) continue;
                if (ns.Root != null) ns.Root.gameObject.SetActive(true);
                int slot = i + 1;
                LearnedSkill found = null;
                for (int k = 0; k < learned.Count; k++)
                {
                    if (learned[k] != null && learned[k].Slot == slot) { found = learned[k]; break; }
                }

                string key = SkillSystem.KeyForSlot(slot);
                bool selected = swap != null && swap.Selected == i;
                bool dragSource = swap != null && swap.DragSource == i;

                if (found == null)
                {
                    ns.SetLabel(key + "  " + L.T("bone_empty"), DdUiKit.NativePaletteLegacy.Dim);
                    ns.SetIndicator(DdUiKit.NativePaletteLegacy.Dim, 0f);
                    ns.SetCornerBadge("", DdUiKit.NativePaletteLegacy.Dim);
                    ns.SetFrame((selected || dragSource) ? DdUiKit.NativePaletteLegacy.FrameHi : DdUiKit.NativePaletteLegacy.FrameWeak);
                    if (ns.Bg != null) ns.Bg.color = DdUiKit.K(dragSource ? DdUiKit.NativePaletteLegacy.DragSlotBg : (selected ? DdUiKit.NativePaletteLegacy.SelectedSlotBg : DdUiKit.NativePaletteLegacy.EmptySlotBg));
                }
                else
                {
                    bool passive = found.Type != "active";
                    // 武魂真身（Type=truebody）既不是主动也不是被动技能：徽标给「真身」，别落进「被动」兜底
                    bool trueBody = IsTrueBodyRecord(found);
                    var r = SkillSystem.Resolve(found);
                    string nm = r != null && !string.IsNullOrEmpty(r.DisplayName) ? r.DisplayName : found.DisplayName;
                    if (string.IsNullOrEmpty(nm)) nm = found.Name ?? "";

                    ns.SetLabel(key + " " + nm, trueBody
                        ? DdUiKit.NativePaletteLegacy.Accent
                        : (passive ? DdUiKit.NativePaletteLegacy.PassiveText : DdUiKit.NativePaletteLegacy.ActiveText));
                    ns.SetIndicator(trueBody
                        ? DdUiKit.NativePaletteLegacy.Accent
                        : (passive ? DdUiKit.NativePaletteLegacy.PassiveText : DdUiKit.NativePaletteLegacy.Num), 1f);
                    ns.SetCornerBadge(trueBody
                        ? L.T("skill_truebody")
                        : (passive ? L.T("skill_passive") : L.T("skill_active")),
                        trueBody
                            ? DdUiKit.NativePaletteLegacy.Accent
                            : (passive ? DdUiKit.NativePaletteLegacy.PassiveText : DdUiKit.NativePaletteLegacy.Accent));
                    ns.SetFrame((selected || dragSource) ? DdUiKit.NativePaletteLegacy.FrameHi : DdUiKit.NativePaletteLegacy.FrameStrong);
                    if (ns.Bg != null) ns.Bg.color = DdUiKit.K(dragSource ? DdUiKit.NativePaletteLegacy.DragSlotBg : (selected ? DdUiKit.NativePaletteLegacy.SelectedSlotBg : DdUiKit.NativePaletteLegacy.ActiveSlotBg));
                }
            }

            if (s_skills.SwapHint != null)
            {
                bool hasSel = swap != null && swap.HasSelection;
                s_skills.SwapHint.text = hasSel
                    ? L.F("skill_swap_pick", SkillSystem.KeyForSlot(swap.Selected + 1))
                    : L.T("char_swap_drag_hint");
                s_skills.SwapHint.color = DdUiKit.K(hasSel ? DdUiKit.NativePaletteLegacy.Num : DdUiKit.NativePaletteLegacy.DimText);
            }

            for (int i = renderable; i < s_skills.SlotCards.Length; i++)
            {
                var ns = s_skills.SlotCards[i];
                if (ns != null && ns.Root != null) ns.Root.gameObject.SetActive(false);
            }
        }

        private static void RefreshSkillDetailCards(Player p, SoulState soul)
        {
            var learned = SkillSystem.ParseLearned(soul.LearnedSkills);
            var passiveEntries = PassiveRuntime.GetEntries(soul);
            bool trueBodyActive = Time.time < soul.TrueBodyUntil;
            var ctx = PassiveRuntime.BuildContext(p, soul, trueBodyActive);
            float cdr = DdBuffs.Get(soul, StatusStat.CooldownPct);
            float elemPct = DouluoPlugin.CfgElementBonusPct != null ? Mathf.Max(0f, DouluoPlugin.CfgElementBonusPct.Value) : 20f;
            var rings = soul.Rings != null ? soul.Rings : new List<AbsorbedRingRecord>();

            // M8-17 G1：刷新上界 = min(活动 MaxSlots, 构建数组长度)；shrink 时多余卡隐藏，grow 不越界
            int renderable = SkillSlotRules.RenderableSlots(s_skills.DetailCards.Length);
            for (int slot = 1; slot <= renderable; slot++)
            {
                var card = s_skills.DetailCards[slot - 1];
                if (card == null) continue;
                if (card.Root != null) card.Root.gameObject.SetActive(true);

                LearnedSkill found = null;
                for (int i = 0; i < learned.Count; i++)
                {
                    if (learned[i] != null && learned[i].Slot == slot) { found = learned[i]; break; }
                }

                string key = SkillSystem.KeyForSlot(slot);
                if (found == null)
                {
                    // 空槽：灰卡灰边「空」（J3）；不给年份色、不调用 RingBodyRgb
                    if (card.Title != null)
                    {
                        card.Title.text = key + "  " + L.T("bone_empty");
                        card.Title.color = DdUiKit.K(DdUiKit.NativePaletteLegacy.Dim);
                    }
                    if (card.Year != null) card.Year.text = "";
                    if (card.Desc != null) card.Desc.text = "";
                    if (card.Stats != null) card.Stats.text = "";
                    if (card.Frame != null) card.Frame.color = DdUiKit.K(DdUiKit.NativePaletteLegacy.FrameWeak);
                    if (card.Bg != null) card.Bg.color = DdUiKit.K(DdUiKit.NativePaletteLegacy.EmptySlotBg);
                    continue;
                }

                var r = SkillSystem.Resolve(found);
                string name = r != null && !string.IsNullOrEmpty(r.DisplayName) ? r.DisplayName : found.DisplayName;
                if (string.IsNullOrEmpty(name)) name = found.Name ?? "";
                bool passive = found.Type != "active";
                string desc = r != null
                    ? (!string.IsNullOrEmpty(r.DisplayDesc) ? r.DisplayDesc : (r.EffectText ?? ""))
                    : "";
                string elementName = Affix.ElementName(found.Element);
                string cardDesc = desc;
                if (!string.IsNullOrEmpty(elementName) && elemPct > 0f)
                {
                    string elemLine = L.F("char_tip_element", elementName, elemPct.ToString("0", CultureInfo.InvariantCulture));
                    cardDesc = string.IsNullOrEmpty(cardDesc) ? elemLine : cardDesc + "\n" + elemLine;
                }

                // 环年份（B7）：真身由 RingYearFallbackOrder 恒回退第 7 环；year<=0 ⇒ 灰卡灰边，
                // 禁把 0 传进 RingBodyRgb（tier0 十年近白会把空槽画成十年环）。
                int year = SkillSystem.EffectiveRingYear(soul, found);
                int ringNo = SkillSlotRules.RingYearFallbackOrder(found.Type, found.Order, found.Slot);
                AbsorbedRingRecord ring = null;
                if (ringNo > 0)
                {
                    for (int i = 0; i < rings.Count; i++)
                    {
                        if (rings[i] != null && rings[i].Slot == ringNo) { ring = rings[i]; break; }
                    }
                }
                string affixJoined = "";
                if (ring != null && ring.AffixIds != null)
                {
                    var affixParts = new List<string>(ring.AffixIds.Count);
                    for (int i = 0; i < ring.AffixIds.Count; i++)
                    {
                        var def = Affix.ById(ring.AffixIds[i]);
                        if (def == null) continue;
                        string affix = RingArchiveRules.AffixInheritText(def);
                        if (!string.IsNullOrEmpty(affix)) affixParts.Add(affix);
                    }
                    if (affixParts.Count > 0)
                    {
                        affixJoined = L.F("ring_archive_affixes", string.Join(" · ", affixParts.ToArray()));
                    }
                }
                string yearLine = year > 0
                    ? L.F("skill_card_year", RingArchiveRules.YearText(year), RingArchiveRules.TierName(year))
                    : "";
                if (affixJoined.Length > 0)
                {
                    yearLine = yearLine.Length > 0 ? yearLine + CharSheetRules.SepSpaced + affixJoined : affixJoined;
                }

                Color titleColor;
                string cardBody;
                if (IsTrueBodyRecord(found))
                {
                    // 真身条目不在四表 CSV 池内，被动行查找永远找不回行；加成按档从 TrueBodyRules 现算（与悬停同一口径）
                    titleColor = DdUiKit.NativePaletteLegacy.Accent;
                    cardBody = TrueBodySummary(soul);
                    string stateHint = TrueBodyStateHint(soul);
                    if (!string.IsNullOrEmpty(stateHint))
                    {
                        cardBody = string.IsNullOrEmpty(cardBody) ? stateHint : cardBody + CharSheetRules.SepSpaced + stateHint;
                    }
                }
                else if (!passive)
                {
                    titleColor = DdUiKit.NativePaletteLegacy.ActiveText;
                    float baseCd = r != null && r.Cd > 0f ? r.Cd : 15f;
                    float spirit = r != null ? r.Spirit : 20f;
                    cardBody = CharSheetRules.SkillTooltipBody("", "", baseCd, cdr, spirit, "", 0f);
                }
                else
                {
                    titleColor = DdUiKit.NativePaletteLegacy.PassiveText;
                    PassiveSkillRowV2 row;
                    float ringYear;
                    int affixCount;
                    FindPassiveRow(found, passiveEntries, out row, out ringYear, out affixCount);
                    string preview = row != null ? SkillTableRules.PassivePreviewText(row, ringYear, affixCount, ctx) : "";
                    string note = SkillTableRules.TrueBodyLinkNote(row, soul.SoulId, trueBodyActive);
                    cardBody = string.IsNullOrEmpty(note)
                        ? preview
                        : (string.IsNullOrEmpty(preview) ? note : preview + CharSheetRules.SepSpaced + note);
                }

                if (card.Title != null)
                {
                    card.Title.text = key + "  " + name;
                    card.Title.color = DdUiKit.K(titleColor);
                }
                if (card.Year != null) card.Year.text = yearLine;
                if (card.Desc != null) card.Desc.text = cardDesc;
                if (card.Stats != null) card.Stats.text = cardBody;

                if (RingCardBorderRules.TryCardBorderRgb(year, out float br, out float bg, out float bb))
                {
                    // J2：万年档提亮下限在 Core（RingCardBorderRules）；其余五档逐位等于 RingBodyRgb。
                    // 色值全部来自 Core，无视图层字面量。
                    if (card.Frame != null) card.Frame.color = DdUiKit.K(new Color(br, bg, bb, 1f));
                    if (card.Bg != null) card.Bg.color = DdUiKit.K(DdUiKit.NativePaletteLegacy.CardGlassFill);
                }
                else
                {
                    // year<=0（记录缺年份 / 无关联魂环）：灰卡灰边（J3），禁传 0 进 RingBodyRgb
                    if (card.Frame != null) card.Frame.color = DdUiKit.K(DdUiKit.NativePaletteLegacy.FrameWeak);
                    if (card.Bg != null) card.Bg.color = DdUiKit.K(DdUiKit.NativePaletteLegacy.EmptySlotBg);
                }
            }
            for (int slot = renderable + 1; slot <= s_skills.DetailCards.Length; slot++)
            {
                var card = s_skills.DetailCards[slot - 1];
                if (card != null && card.Root != null) card.Root.gameObject.SetActive(false);
            }
        }

        // ---------- 9 槽双模换位交互 + 悬停 Tooltip ----------

        private static void OnSlotClicked(int idx)
        {
            try
            {
                if (s_skills == null || s_skills.Swap == null) return;
                var req = s_skills.Swap.TryClick(idx);
                if (req.IsValid && s_skills.ExecuteSwap != null)
                {
                    s_skills.ExecuteSwap(req.SlotA, req.SlotB);
                }
                RefreshSkillsView();
                MarkHostDirty();
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[CraftingTabs] skill slot click failed: " + e.Message);
            }
        }

        private static void OnSlotBeginDrag(int idx)
        {
            try
            {
                if (s_skills == null || s_skills.Swap == null) return;
                s_skills.Swap.TryBeginDrag(idx);
                RefreshSlotOnly();
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[CraftingTabs] skill slot begin drag failed: " + e.Message);
            }
        }

        private static void OnSlotDrop(int idx)
        {
            try
            {
                if (s_skills == null || s_skills.Swap == null) return;
                var req = s_skills.Swap.TryDrop(idx);
                if (req.IsValid && s_skills.ExecuteSwap != null)
                {
                    s_skills.ExecuteSwap(req.SlotA, req.SlotB);
                }
                RefreshSkillsView();
                MarkHostDirty();
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[CraftingTabs] skill slot drop failed: " + e.Message);
            }
        }

        private static void OnSlotEndDrag()
        {
            try
            {
                if (s_skills == null || s_skills.Swap == null) return;
                s_skills.Swap.EndDrag();
                RefreshSlotOnly();
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[CraftingTabs] skill slot end drag failed: " + e.Message);
            }
        }

        private static void RefreshSlotOnly()
        {
            var p = Player.m_localPlayer;
            if (p == null) return;
            RefreshSlotCells(SoulState.Ensure(p));
        }

        private static void ShowSlotTooltip(int idx)
        {
            if (s_skills == null || s_skills.Tooltip == null) return;
            var p = Player.m_localPlayer;
            if (p == null) { s_skills.Tooltip.Hide(); return; }
            var soul = SoulState.Ensure(p);
            var learned = SkillSystem.ParseLearned(soul.LearnedSkills);
            LearnedSkill found = null;
            for (int k = 0; k < learned.Count; k++)
            {
                if (learned[k] != null && learned[k].Slot == idx + 1) { found = learned[k]; break; }
            }
            if (found == null) { s_skills.Tooltip.Hide(); return; }

            var r = SkillSystem.Resolve(found);
            string school = r != null ? (r.School ?? "") : "";
            string displayName = r != null && !string.IsNullOrEmpty(r.DisplayName) ? r.DisplayName : found.DisplayName;
            string desc = r != null
                ? (!string.IsNullOrEmpty(r.DisplayDesc) ? r.DisplayDesc : (r.EffectText ?? ""))
                : "";
            string elementName = Affix.ElementName(found.Element);
            if (!string.IsNullOrEmpty(elementName) && !string.IsNullOrEmpty(desc))
            {
                desc = CharSheetRules.ElementEffect(elementName, desc);
            }

            float elemPct = DouluoPlugin.CfgElementBonusPct != null ? Mathf.Max(0f, DouluoPlugin.CfgElementBonusPct.Value) : 20f;
            bool passive = found.Type != "active";
            bool trueBody = IsTrueBodyRecord(found);
            string body;
            if (trueBody)
            {
                // 真身同样不走被动预览（FindPassiveRow 找不到真身行 → 以前会剩一个空 body +「[被动]」标题）
                body = TrueBodyTooltipText(soul);
            }
            else if (!passive)
            {
                float cdr = DdBuffs.Get(soul, StatusStat.CooldownPct);
                float baseCd = r != null && r.Cd > 0f ? r.Cd : 15f;
                float spirit = r != null ? r.Spirit : 20f;
                body = CharSheetRules.SkillTooltipBody(school, desc, baseCd, cdr, spirit, elementName, elemPct);
            }
            else
            {
                var sb = new StringBuilder();
                if (!string.IsNullOrEmpty(school)) sb.Append(L.F("char_tip_school", school)).Append('\n');
                if (!string.IsNullOrEmpty(desc)) sb.Append(L.F("char_tip_effect", desc)).Append('\n');
                PassiveSkillRowV2 row;
                float ringYear;
                int affixCount;
                FindPassiveRow(found, PassiveRuntime.GetEntries(soul), out row, out ringYear, out affixCount);
                bool tbActive = Time.time < soul.TrueBodyUntil;
                var ctx = PassiveRuntime.BuildContext(p, soul, tbActive);
                string preview = row != null ? SkillTableRules.PassivePreviewText(row, ringYear, affixCount, ctx) : "";
                string tbNote = SkillTableRules.TrueBodyLinkNote(row, soul.SoulId, tbActive);
                if (!string.IsNullOrEmpty(preview))
                {
                    sb.Append(L.T("passive_bonus")).Append(L.UseEnglish ? ": " : "：").Append(preview).Append('\n');
                }
                if (!string.IsNullOrEmpty(tbNote)) sb.Append(tbNote).Append('\n');
                if (!string.IsNullOrEmpty(elementName) && elemPct > 0f)
                {
                    sb.Append(L.F("char_tip_element", elementName, elemPct.ToString("0", CultureInfo.InvariantCulture)));
                }
                body = sb.ToString().TrimEnd('\n');
            }

            string title = L.F("skill_index", found.Order) + " " + displayName
                + (trueBody
                    ? " [" + L.T("skill_truebody") + "]"
                    : (passive ? " [" + L.T("skill_passive") + "]" : ""));
            s_skills.Tooltip.SetContent(title, body);
            var slotCard = idx >= 0 && idx < s_skills.SlotCards.Length ? s_skills.SlotCards[idx] : null;
            if (slotCard != null && slotCard.Root != null) s_skills.Tooltip.ShowNear(slotCard.Root);
        }

        private static void HideTooltip()
        {
            if (s_skills != null && s_skills.Tooltip != null) s_skills.Tooltip.Hide();
        }

        // ================================================================================================
        // 武魂真身专用渲染（Type=truebody）
        //   真身是固定标记条目（SkillSlotRules.TrueBodyType，不落四表 CSV 池）：SkillSystem.Resolve 只回透传
        //   fallback、FindPassiveRow 永远找不回行——旧代码把真身当普通被动渲染成「（被动）」+ 空描述，
        //   即玩家报障「真身为空 / 被标被动」的显示层根因。
        //   本节所有数值一律从 TrueBodyRules / CharSheetRules 现算（禁止在 UI 写第二份常量，有源码锁）。
        // ================================================================================================

        /// <summary>某条已学魂技是否武魂真身条目（比 SkillSlotRules.TrueBodyType 常量，不手抄 "truebody"）。</summary>
        private static bool IsTrueBodyRecord(LearnedSkill skill)
        {
            return skill != null && string.Equals(skill.Type, SkillSlotRules.TrueBodyType, StringComparison.Ordinal);
        }

        private static string TbNum(float value)
        {
            return value.ToString("0.#", CultureInfo.InvariantCulture);
        }

        /// <summary>真身账本加成 → 本地化标签键（空串 = 未登记，字面回退见 TrueBodyStatSegment）。</summary>
        private static string TrueBodyStatLabelKey(StatusStat stat)
        {
            switch (stat)
            {
                case StatusStat.DamagePct: return "tb_stat_dmg";
                case StatusStat.AttackSpeedPct: return "tb_stat_atk_speed";
                case StatusStat.LifestealPct: return "tb_stat_lifesteal";
                case StatusStat.CritChancePct: return "tb_stat_crit";
                case StatusStat.SpiritCostPct: return "tb_stat_spirit_cost";
                case StatusStat.DamageTakenPct: return "tb_stat_dmg_taken";
                case StatusStat.ReflectPct: return "tb_stat_reflect";
                case StatusStat.MaxHpPct: return "tb_stat_hp";
                case StatusStat.MoveSpeedPct: return "tb_stat_move";
                case StatusStat.KnockbackImmune: return "tb_stat_knockback_immune";
                default: return "";
            }
        }

        /// <summary>
        /// 单条账本加成 → 文案段。魂耗 / 受伤是「数越小越好」的乘率通道，写成 -N%；
        /// 免退是布尔语义只写名字；其余写成 +N%。值一律来自 TrueBodyStatSpec.Value。
        /// </summary>
        private static string TrueBodyStatSegment(TrueBodyStatSpec spec)
        {
            if (spec.Stat == StatusStat.KnockbackImmune) return L.T("tb_stat_knockback_immune");
            string labelKey = TrueBodyStatLabelKey(spec.Stat);
            // 未登记的 stat 字面回退到规则表自带的 DisplayName（宁可漏译也不静默丢掉一条加成）；
            // 新增 stat 漏登记由 tests/TrueBodyDisplayTests 的「规则表 stat ⊆ UI 标签表」锁拦住。
            string label = labelKey.Length > 0 ? L.T(labelKey) : spec.DisplayName;
            bool lowerIsBetter = spec.Stat == StatusStat.SpiritCostPct || spec.Stat == StatusStat.DamageTakenPct;
            return L.F(lowerIsBetter ? "tb_loss" : "tb_gain", label, TbNum(spec.Value));
        }

        /// <summary>辅助档团队光环段（半径与各项回复全部来自 SupportAuraSpec）。</summary>
        private static void AppendTrueBodyAura(List<string> parts, SupportAuraSpec aura)
        {
            parts.Add(L.F("tb_aura", TbNum(aura.Radius)));
            if (aura.HpRegen > 0f) parts.Add(L.F("tb_aura_hp", TbNum(aura.HpRegen)));
            if (aura.SpiritRegen > 0f) parts.Add(L.F("tb_aura_spirit", TbNum(aura.SpiritRegen)));
            if (aura.StaminaRegen > 0f) parts.Add(L.F("tb_aura_stamina", TbNum(aura.StaminaRegen)));
            if (aura.ResAllPct > 0f) parts.Add(L.F("tb_aura_res", TbNum(aura.ResAllPct)));
        }

        /// <summary>
        /// 武器字段通道 / 弹道规格 / 盾反窗口 / 食物数值段：
        /// 因子→百分点全由规则表因子换算（1-0.5=50、1.5-1=50、1.2-1=20），不在 UI 里写任何常数。
        /// </summary>
        private static void AppendTrueBodyWeapon(List<string> parts, string soulId, string category)
        {
            var weapon = TrueBodyRules.WeaponFactorsFor(soulId, category);
            if (weapon.ReloadMultiplier < 1f)
                parts.Add(L.F("tb_weapon_reload", TbNum((1f - weapon.ReloadMultiplier) * 100f)));
            if (weapon.BlockPowerMultiplier > 1f)
                parts.Add(L.F("tb_weapon_block", TbNum((weapon.BlockPowerMultiplier - 1f) * 100f)));
            if (weapon.ProjectilesExtra > 0) parts.Add(L.F("tb_weapon_shots", weapon.ProjectilesExtra));

            var proj = TrueBodyRules.ProjectileSpecFor(soulId, category);
            if (proj.HasValue)
            {
                if (proj.Value.SpeedMultiplier > 1f)
                    parts.Add(L.F("tb_proj_speed", TbNum((proj.Value.SpeedMultiplier - 1f) * 100f)));
                if (proj.Value.TtlMultiplier > 1f)
                    parts.Add(L.F("tb_proj_range", TbNum((proj.Value.TtlMultiplier - 1f) * 100f)));
                if (proj.Value.PierceTargetCount > 0)
                    parts.Add(L.F("tb_proj_pierce", proj.Value.PierceTargetCount));
            }

            var parry = TrueBodyRules.ParrySpecFor(soulId, category);
            if (parry.HasValue)
                parts.Add(L.F("tb_parry", TbNum(parry.Value.WindowExtensionSeconds), parry.Value.InitialCharges));

            var food = TrueBodyRules.FoodSpecFor(soulId, category);
            if (food.HasValue)
                parts.Add(L.F("tb_food", TbNum((food.Value.FoodValueMultiplier - 1f) * 100f)));
        }

        /// <summary>真身加成摘要（按 ArchetypeRules.Classify 分档现算，分隔符与被动行同口径）。</summary>
        private static string TrueBodySummary(SoulState soul)
        {
            var parts = new List<string>();
            var stats = TrueBodyRules.TrueBodyStatsFor(soul.SoulId, soul.SoulCategory);
            for (int i = 0; i < stats.Count; i++)
            {
                string seg = TrueBodyStatSegment(stats[i]);
                if (!string.IsNullOrEmpty(seg)) parts.Add(seg);
            }
            var aura = TrueBodyRules.SupportAuraFor(soul.SoulId, soul.SoulCategory);
            if (aura.HasValue) AppendTrueBodyAura(parts, aura.Value);
            AppendTrueBodyWeapon(parts, soul.SoulId, soul.SoulCategory);
            return string.Join("  ", parts.ToArray());
        }

        /// <summary>真身状态段：进行中 → 剩余秒数（复用 hud_truebody_on），否则 → 「Lv.70 开启」（等级取 CharSheetRules.TrueBodyLevel）。</summary>
        private static string TrueBodyStateHint(SoulState soul)
        {
            float remain = soul.TrueBodyUntil - Time.time;
            if (remain > 0f) return L.F("hud_truebody_on", remain.ToString("0", CultureInfo.InvariantCulture));
            return L.F("tb_open_hint", CharSheetRules.TrueBodyLevel);
        }

        /// <summary>紧凑一览表的真身行：`魂技7 武魂真身（真身）  伤害+60% 受伤-30% 反伤+20% · Lv.70 开启`。</summary>
        private static string TrueBodyLineText(string keyLabel, string name, SoulState soul)
        {
            string summary = TrueBodySummary(soul);
            string hint = TrueBodyStateHint(soul);
            if (!string.IsNullOrEmpty(hint))
            {
                summary = string.IsNullOrEmpty(summary) ? hint : summary + CharSheetRules.SepSpaced + hint;
            }
            return L.F("rings_skill_truebody", keyLabel ?? "", name ?? "", summary);
        }

        /// <summary>真身悬停内容：`真身加成：<摘要>` + 状态/门槛行（不再出现「[被动]」与空描述）。</summary>
        private static string TrueBodyTooltipText(SoulState soul)
        {
            var sb = new StringBuilder();
            string summary = TrueBodySummary(soul);
            if (!string.IsNullOrEmpty(summary)) sb.Append(L.F("tb_tip_bonus", summary)).Append('\n');
            sb.Append(TrueBodyStateHint(soul)).Append('\n');
            return sb.ToString().TrimEnd('\n');
        }

        // 在 PassiveRuntime.GetEntries 的 V2 条目里找回该已学被动对应的行（含吸收年份与词缀条数）
        private static void FindPassiveRow(
            LearnedSkill skill,
            IReadOnlyList<PassiveSkillEntry> entries,
            out PassiveSkillRowV2 row,
            out float ringYear,
            out int affixCount)
        {
            row = null;
            ringYear = 10f;
            affixCount = 1;
            if (skill == null || entries == null) return;
            for (int i = 0; i < entries.Count; i++)
            {
                var entry = entries[i];
                if (entry == null || entry.Row == null) continue;
                var r = entry.Row;
                bool idMatch = !string.IsNullOrEmpty(skill.SkillId) && string.Equals(r.SkillId, skill.SkillId, StringComparison.Ordinal);
                bool nameMatch = !string.IsNullOrEmpty(skill.WuhunId) && !string.IsNullOrEmpty(skill.Name)
                    && string.Equals(r.WuhunId, skill.WuhunId, StringComparison.Ordinal)
                    && string.Equals(r.NameBase, skill.Name, StringComparison.Ordinal);
                if (!idMatch && !nameMatch) continue;
                row = r;
                ringYear = entry.RingYear > 0f ? entry.RingYear : 10f;
                affixCount = entry.AffixCount > 0 ? entry.AffixCount : 1;
                return;
            }
        }

        // ---------- 魂骨公共快照与安全动作（供 CraftingTabAppearanceView 左/右两区共用） ----------

        /// <summary>构建 6 部位魂骨状态快照（已装备年份 vs 背包最高年份）。</summary>
        public static List<BoneSlotSnapshot> BuildSnapshots(Player p, SoulState soul)
        {
            var list = new List<BoneSlotSnapshot>(BoneCompareRules.MaxBoneSlots);
            var equipped = soul != null ? SoulBone.Parse(soul.Bones) : new List<BoneEntry>();
            for (int i = 0; i < BoneCompareRules.MaxBoneSlots; i++)
            {
                string slot = SoulBone.Slots[i];
                var e = SoulBone.Get(equipped, slot);
                var inv = p != null ? SoulBone.InventoryBones(p, slot) : null;
                int best = inv != null && inv.Count > 0 ? SoulBone.ItemYear(inv[0]) : 0;
                list.Add(new BoneSlotSnapshot
                {
                    Slot = slot,
                    EquippedYear = e != null ? e.Year : 0,
                    BestBagYear = best,
                });
            }
            return list;
        }

        /// <summary>检查本地玩家背包是否至少有一个空位（满包禁剥离保护）。</summary>
        public static bool HasEmptySlot(Player p)
        {
            try
            {
                var inv = p != null ? p.GetInventory() : null;
                return inv != null && inv.HaveEmptySlot();
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[CraftingTabs] inventory slot check failed: " + e.Message);
                return false;
            }
        }

        /// <summary>剥离指定部位魂骨：走 SoulBone.Unequip（5s 部位锁 + 满包禁剥离保护）+ 音效反馈 + 脏刷新。</summary>
        public static void StripBone(string slot)
        {
            try
            {
                var p = Player.m_localPlayer;
                if (p == null) return;
                var soul = SoulState.Ensure(p);
                string msg;
                bool ok = SoulBone.Unequip(soul, slot, out msg);
                if (ok) SkillSounds.PlayFile(p, "cleanse_chime.wav", 0.45f, 1.05f);
                if (!string.IsNullOrEmpty(msg)) DouluoPlugin.ShowMsg(msg);
                MarkHostDirty();
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[CraftingTabs] strip failed: " + e.Message);
            }
        }

        /// <summary>融合指定部位背包最佳魂骨：走 SoulBone.RegisterSlot + 音效反馈 + 脏刷新。</summary>
        public static void FuseBestBone(string slot)
        {
            try
            {
                var p = Player.m_localPlayer;
                if (p == null) return;
                var soul = SoulState.Ensure(p);
                string msg;
                int year = SoulBone.RegisterSlot(p, soul, slot, out msg);
                if (year > 0) SkillSounds.PlayFile(p, "buff_apply.wav", 0.50f, 1.05f);
                if (!string.IsNullOrEmpty(msg)) DouluoPlugin.ShowMsg(msg);
                MarkHostDirty();
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[CraftingTabs] fuse best failed: " + e.Message);
            }
        }

        /// <summary>一键融合所有更优魂骨：走 SoulBone.RegisterAll + 音效反馈 + 脏刷新。</summary>
        public static void FuseAllBestBones()
        {
            try
            {
                var p = Player.m_localPlayer;
                if (p == null) return;
                var soul = SoulState.Ensure(p);
                string msg;
                int count = SoulBone.RegisterAll(p, soul, out msg);
                if (count > 0) SkillSounds.PlayFile(p, "buff_apply.wav", 0.55f, 1.05f);
                if (!string.IsNullOrEmpty(msg)) DouluoPlugin.ShowMsg(msg);
                MarkHostDirty();
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[CraftingTabs] fuse all failed: " + e.Message);
            }
        }

        private static void MarkHostDirty()
        {
            if (CraftingTabHost.Instance != null) CraftingTabHost.Instance.MarkDirty();
        }

        // ---------- dd_uiprobe 元素级只读访问器（B3；E 区技能页 9 槽） ----------
        // 契约同 CraftingTabHost：返回当前字段原始引用（伪 null 原样返回，分类归 B6a），禁缓存、禁写任何状态。
        // 本类是静态宿主（s_skills 与 BuildSkillsView / ResetViewState 同一份视图状态）⇒ 静态访问器。

        /// <summary>dd_uiprobe 元素级访问器：skills.slot{i}（0 基，i ∈ [0, SlotCards.Length)）；未知 key/越界 ⇒ null。</summary>
        public static Button ProbeElement(string key)
        {
            string family;
            int index;
            bool indexed;
            if (!UiProbeCatalog.TryParseElementKey(key, out family, out index, out indexed)) return null;
            if (!indexed || family != "skills.slot") return null;
            var st = s_skills;
            if (ReferenceEquals(st, null) || ReferenceEquals(st.SlotCards, null)) return null;
            if (index < 0 || index >= st.SlotCards.Length) return null;
            var ns = st.SlotCards[index];
            if (ReferenceEquals(ns, null)) return null;
            return ns.Button;
        }

        /// <summary>dd_uiprobe 元素级访问器：技能页无「无 Button 元素」⇒ 恒 null（该键集不存在）。</summary>
        public static RectTransform ProbeElementRect(string key)
        {
            return null;
        }
    }
}
