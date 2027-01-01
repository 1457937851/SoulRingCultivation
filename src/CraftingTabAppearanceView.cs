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
    // M4 工单 04 切片 B/D + M6-02 布局重排 + T2′ 左区改造 + r2 精修（按尘已确认样图 mockup-char-v2.png / mockup-bones.png）：
    // 常驻左区＝1-1-1 三大块：① 左块装备列（7 槽 + 底部「魂骨 N/6」摘要入口，保持现状）｜② 中块 3D 实时角色预览在上
    // ＋简化身份档案紧跟预览下方连成整块撑满高度（名称/称号·等级/武魂·流派＋设置齿轮（一组整体居中）/经验条/吸收提示，
    // 全部水平居中、左右等距）｜③ 右块食物/箭矢快捷栏在上＋魂环预览 3×3 在下（格加大 50px，格数 = RingArchiveRules.MaxRings；
    // 已吸＝年限染色圆环＋年份数字在环下方，未吸＝淡色空环＋序号环心）。
    // 右区＝魂骨页「合计 + 提示 + 3×2 原生暗石金框魂骨六部详情卡（r2 加高铺满右区，已装备卡左上图标槽显魂骨物品图标）
    // + 底部一键融合」（右区身份档案已撤除，齿轮改挂左区武魂行）。
    // 硬约束：全部复用 InventoryGui 原生 EventSystem；严禁 CursorFreedom / GUIManager.BlockInput /
    // 新建 EventSystem；所有 catch 必须带日志（Gate b 只降不升）；CharPreviewRig 绝不触碰 Camera.main。
    // ================================================================================================
    public sealed class CraftingTabAppearanceView
    {

        private sealed class NativeBoneCard
        {
            public RectTransform Root;
            public Image Frame;
            public Image Bg;
            public NativeSlot MiniSlot;
            public TMP_Text NameLabel;
            public TMP_Text YearLabel;
            public TMP_Text BonusLabel;
            public TMP_Text CompareLabel;
            public TMP_Text StatusLabel;
            public Button StripBtn;
            public TMP_Text StripLabel;
            public Image StripBg;
            public Image StripFrame;
            public Button FuseBtn;
            public TMP_Text FuseLabel;
            public Image FuseBg;
            public Image FuseFrame;
            // r2 样图②：左上图标槽（已装备显魂骨物品图标 / 未装备保持空槽）——记下建卡时默认底图态以便还原空槽
            public Image BadgeBg;
            public Sprite BadgeBgSprite;
            public Image.Type BadgeBgType;
            public Color BadgeBgColor;
            // 2026-12-30 第二批（魂骨被动/同源套装 UI）：右上角来源角标 + 6 同源强化徽章
            public TMP_Text SourceBadge;
            public TMP_Text EnhanceBadge;
        }

        // ---------- 常驻左区 ----------
        private RectTransform _leftRoot;
        private float _leftW;
        private float _leftH;
        private readonly NativeSlot[] _ringPreviewSlots = new NativeSlot[RingArchiveRules.MaxRings];
        // 简化身份块（左区中央列，原 9 魂环方槽位）：名称 / 称号·等级 / 武魂·流派＋设置齿轮 / 经验条 / 吸收提示
        private TMP_Text _idNameText;
        private TMP_Text _idTitleText;
        private TMP_Text _idWuhunText;
        private RectTransform _idGearRect;   // r2：设置齿轮根（BuildGear 建在武魂行容器内；仅重摆 x 与文字成组居中）
        private RectTransform _idXpFill;
        private TMP_Text _idXpText;
        private TMP_Text _idHintText;
        private float _idXpWidth;
        private float _idW;                  // 中块宽（CenterWuhunRow 组居中用的水平可用宽；= BuildLeftCommon 的 idW）
        private RectTransform _equipHost;
        private RectTransform _quickbarHost;
        private CraftingTabEquipmentView _equipmentView;
        private CraftingTabFoodQuickbarView _foodQuickbarView;
        private CraftingTabArrowQuickbarView _arrowQuickbarView;
        private RawImage _previewImage;
        private CharPreviewRig _previewRig;
        private Button _boneSummaryBtn;
        private TMP_Text _boneSummaryLabel;
        private Button _fuseAllBtn;
        private TMP_Text _fuseAllLabel;
        private Image _fuseAllBg;
        private Image _fuseAllFrame;

        // ---------- 右区魂骨详情卡（身份档案已撤） ----------
        private RectTransform _appearanceRoot;
        private TMP_Text _boneSummaryText;
        private TMP_Text _hintText;
        // 2026-12-30 第二批：魂骨页顶部同源区（样图 .scratch/mp-bone-passive-ui/mockup-boneui-1/2）
        private Image _boneSynergyBg;
        private TMP_Text _boneSynergyHeader;
        private TMP_Text _boneSynergyBadge;
        private TMP_Text _boneSynergyPicks;
        private RectTransform _bonesHost;
        private RectTransform _bonesContent;
        private readonly NativeBoneCard[] _boneCards = new NativeBoneCard[BoneCompareRules.MaxBoneSlots];

        // ---------- r2 样图口径（左区 1-1-1 三大块 · mockup-char-v2.png） ----------
        // ③ 右块魂环预览 3×3 加大：格 50px（样图格 50px / 环半径 20）、列距 3px、行距 = 格 + 环下年份行 + 4px
        private const float RingPreviewCell = 50f;
        private const float RingPreviewGap = 3f;
        private const float RingYearLabelH = 13f;
        private const float RingRowGap = 4f;
        private const float RingPreviewRowPitch = RingPreviewCell + RingYearLabelH + RingRowGap;
        // ② 中块简化身份档案（预览下方）行高：名称 20 / 称号·等级 16 / 武魂行（＋齿轮）22 / 经验条 14 / 吸环提示 34，行距 14
        private const float ArchiveNameH = 20f;
        private const float ArchiveTitleH = 16f;
        private const float ArchiveWuhunH = 22f;
        private const float ArchiveXpH = 14f;
        private const float ArchiveHintH = 34f;
        private const float ArchiveRowGap = 14f;
        private const float ArchiveBlockH = ArchiveNameH + ArchiveTitleH + ArchiveWuhunH + ArchiveXpH + ArchiveHintH
            + ArchiveRowGap * 4f;
        // 设置齿轮按钮（PhantomChoicePanel.BuildGear 硬编码 48×20）+ 与武魂文字的间隙（「文字＋按钮作为一组居中」口径）
        private const float GearButtonW = 48f;
        private const float GearTextGap = 5f;
        // r3（样图 mockup-rings-v3.png）：万年档环预览＝不透明深黑实心环。不透明剪影的 alpha 增益：ring.png 环体
        // alpha 多数在 0.25~0.95（细环 + 抗锯齿边），×4 后环体全部到 1（不透明实心、环纹清晰），透明底 a=0 不动。
        private const float RingOpaqueAlphaGain = 4f;

        // ---------- 共享 Tooltip（宿主挂接，与 9 槽换位/Tooltip 共用同一实例） ----------
        private DdTooltip _tooltip;

        // ---------- 公开绑定（供 CraftingTabHost / M6-03/04/05 填充占位列） ----------
        public RectTransform EquipHost { get { return _equipHost; } }
        public RectTransform QuickbarHost { get { return _quickbarHost; } }
        public RectTransform BonesContent { get { return _bonesContent; } }
        public RawImage PreviewImage { get { return _previewImage; } }
        public bool IsPreviewActive { get { return _previewRig != null && _previewRig.HasActiveRenderTexture; } }

        // ============================================================================================
        // 常驻左区构建（挂 _leftCommonRoot）
        // ============================================================================================

        /// <summary>
        /// 构建常驻左区（M6-02 布局重排 + T2′ 左区改造 + r2 精修＝样图 mockup-char-v2.png 的 1-1-1 三大块）：
        /// ① 左块 = 装备占位（03 填）+ 底部「魂骨 N/6」摘要入口（保持现状）；
        /// ② 中块 = 3D 预览（2:3）在上 + 简化身份档案紧跟预览下方（5 行：名称 / 称号·等级 / 武魂·流派＋设置齿轮 /
        ///    经验条 / 吸收提示；全部水平居中、左右等距，齿轮与武魂文字作为一组整体居中），连成整块撑满左区高度；
        /// ③ 右块 = 食物/箭矢快捷栏占位（04/05 填）在上 + 魂环预览在下（3×3 格加大 50px，格数 = RingArchiveRules.MaxRings，
        ///    J8；已吸＝年限染色圆环＋年份在环下，未吸＝淡色空环＋序号环心）。
        /// 魂骨槽 / 详情卡 / 一键融合 / ↑ 角标全部收口到「魂骨」子页签（见 BuildAppearanceView），左区常驻不再渲染。
        /// 槽位尺寸按 CharSheetLayoutRules.ScaleFromWidth(panelWidth) 自适应，预览保持严格 2:3。
        /// </summary>
        public void BuildLeftCommon(RectTransform leftRoot, float panelWidth)
        {
            if (leftRoot == null) return;
            _leftRoot = leftRoot;
            _leftW = Mathf.Max(120f, leftRoot.rect.width);
            _leftH = Mathf.Max(200f, leftRoot.rect.height);
            float s = CharSheetLayoutRules.ScaleFromWidth(panelWidth);
            float equipSlot = Mathf.Clamp(46f * s, 38f, 52f);
            float quickSlot = Mathf.Clamp(44f * s, 36f, 50f);
            const float quickGap = 4f;
            const float colGap = 8f;
            const float padX = 4f;
            const float padY = 6f;

            // 三列（左→右）：① 装备 ｜ ② 预览 + 简化身份档案 ｜ ③ 食物/箭矢 + 魂环预览
            // r2：右块宽 = max(快捷栏两列实宽, 魂环预览 3×3 格宽)（环格加大到 50px 后右块随格加宽）；
            //     中块宽 = 总宽去掉左右两块与缝隙（样图 1-1-1 三分），预览随中块宽/高自适应长高。
            float equipW = equipSlot;
            float quickbarW = quickSlot * 2f + quickGap;
            float ringGridW = RingPreviewCell * 3f + RingPreviewGap * 2f;
            float quickW = Mathf.Max(quickbarW, ringGridW);
            float centerX = padX + equipW + colGap;
            float centerW = Mathf.Max(120f, _leftW - padX * 2f - equipW - quickW - colGap * 2f);
            float quickX = centerX + centerW + colGap;

            // 1) 左列装备栏（M6-03 实装：显示当前装备 + 点击卸下回背包）+ 底部「魂骨 N/6」摘要入口
            _equipHost = DdUiKit.NewRect(_leftRoot, "EquipHost",
                new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f));
            _equipHost.anchoredPosition = new Vector2(padX, -padY);
            _equipHost.sizeDelta = new Vector2(equipW, _leftH - padY * 2f);
            float equipFullH = _leftH - padY * 2f;
            const float summaryH = 30f;
            float equipPanelH = equipFullH - summaryH - 6f;
            _equipmentView = new CraftingTabEquipmentView();
            _equipmentView.Build(_equipHost, equipW, equipPanelH, panelWidth);
            _boneSummaryBtn = NewLeftButton(_equipHost, "BoneSummaryEntry",
                new Vector2(2f, equipPanelH + 6f), new Vector2(equipW - 4f, summaryH), out _boneSummaryLabel);
            if (_boneSummaryBtn != null) _boneSummaryBtn.onClick.AddListener(delegate { OnBoneSummaryClicked(); });
            if (_boneSummaryLabel != null) _boneSummaryLabel.text = BoneSummaryEntryText(0);

            // 2) ② 中块：3D 实时角色预览在上（RawImage 与 RenderTexture(384×576) 保持严格 2:3 比例）。
            //    r2：取消旧 238px 宽度上限 ⇒ 预览吸收垂直空间自然长大（宽度/高度谁先顶到谁说了算）；
            //    档案块高度改为定量 ArchiveBlockH ⇒ 预览占满其余高度、档案紧跟预览下方（不再推到左区最底）。
            const float captionH = 16f;
            float previewTop = padY;
            float previewMaxH = Mathf.Max(140f, _leftH - previewTop - captionH - 6f - ArchiveBlockH - 8f - padY);
            float previewMaxW = Mathf.Min(centerW - 4f, 300f);
            float rawW = Mathf.Max(84f, Mathf.Min(previewMaxW - 6f, (previewMaxH - 6f) * (2f / 3f)));
            float rawH = rawW * 1.5f;
            float previewW = rawW + 6f;
            float previewH = rawH + 6f;
            float previewX = centerX + (centerW - previewW) * 0.5f;
            BuildPreviewPlate(new Vector2(previewX, previewTop), new Vector2(previewW, previewH));

            // 预览正下方说明小注（亮米金 TabIdleText，避免在暗底石板上过暗看不清）
            var caption = DdUiKit.NativeText(_leftRoot, "PreviewCaption",
                new Vector2(previewX, previewTop + previewH + 6f), new Vector2(previewW, captionH), 11,
                DdUiKit.NativePaletteLegacy.TabIdleText, TextAnchor.MiddleCenter, false);
            if (caption != null) caption.text = PreviewCaptionLabel();

            // 3) 简化身份档案（r2：紧跟预览下方、中块内水平居中、左右等距）：名称 / 称号·等级 / 武魂·流派＋设置齿轮
            //    （文字与齿轮作为一组整体居中，见 CenterWuhunRow）/ 经验条（条内数值）/ 吸收提示（一行放不下自动折两行居中）。
            //    文本内容由 RefreshLeftCommon 刷新。
            float idTopY = previewTop + previewH + 6f + captionH + 8f;
            float idW = centerW;
            _idW = idW;
            float rowNameY = idTopY;
            float rowTitleY = rowNameY + ArchiveNameH + ArchiveRowGap;
            float rowWuhunY = rowTitleY + ArchiveTitleH + ArchiveRowGap;
            float rowXpY = rowWuhunY + ArchiveWuhunH + ArchiveRowGap;
            float rowHintY = rowXpY + ArchiveXpH + ArchiveRowGap;
            _idNameText = DdUiKit.NativeText(_leftRoot, "IdName", new Vector2(centerX, rowNameY), new Vector2(idW, ArchiveNameH),
                14, DdUiKit.NativePaletteLegacy.BodyText, TextAnchor.MiddleCenter, false);
            _idTitleText = DdUiKit.NativeText(_leftRoot, "IdTitle", new Vector2(centerX, rowTitleY), new Vector2(idW, ArchiveTitleH),
                11, DdUiKit.NativePaletteLegacy.TabIdleText, TextAnchor.MiddleCenter, false);
            var wuhunRow = DdUiKit.NewRect(_leftRoot, "IdWuhunRow",
                new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f));
            wuhunRow.anchoredPosition = new Vector2(centerX, -rowWuhunY);
            wuhunRow.sizeDelta = new Vector2(idW, ArchiveWuhunH);
            _idWuhunText = DdUiKit.NativeText(wuhunRow, "IdWuhun", new Vector2(0f, 0f), new Vector2(idW, ArchiveWuhunH),
                11, DdUiKit.NativePaletteLegacy.BodyText, TextAnchor.MiddleLeft, false);
            // 组居中要量单行文字宽：钉 NoWrap（换行会让首选宽退化成折行后行宽，量不出整行宽）
            if (_idWuhunText != null) _idWuhunText.textWrappingMode = TextWrappingModes.NoWrap;
            // M7-05 齿轮：本命武魂演出自定义唯一入口，挂武魂行容器（PhantomChoicePanel.cs 零改动；BuildGear 位置公式
            // (cardSize.x - 52f, 2f)、48×20；x 由 CenterWuhunRow 按实测文字宽重摆，与文字成组居中）
            PhantomChoicePanel.BuildGear(wuhunRow, new Vector2(idW, ArchiveWuhunH));
            PhantomChoicePanel.BuildPanel();
            _idGearRect = wuhunRow.Find("PhantomChoiceGear") as RectTransform;
            // 经验条（条内居中数值）：轨道 + 填充（HUD BuildXpBar 范式：sizeDelta 宽度缩放；刷新在 RefreshLeftCommon）
            _idXpWidth = idW;
            DdUiKit.NewTopLeftImage(_leftRoot, "IdXpTrack", new Vector2(centerX, rowXpY), new Vector2(idW, ArchiveXpH),
                DdUiKit.NativePaletteLegacy.ScrollGlassFill, raycastTarget: false);
            var xpFill = DdUiKit.NewTopLeftImage(_leftRoot, "IdXpFill", new Vector2(centerX, rowXpY), new Vector2(0f, ArchiveXpH),
                DdUiKit.NativePaletteLegacy.Num, raycastTarget: false);
            _idXpFill = xpFill != null ? xpFill.rectTransform : null;
            _idXpText = DdUiKit.NativeText(_leftRoot, "IdXpText", new Vector2(centerX, rowXpY), new Vector2(idW, ArchiveXpH),
                9, DdUiKit.NativePaletteLegacy.TabActiveText, TextAnchor.MiddleCenter, false);
            // 吸环提示：r2 居中（样图两行居中；一行放不下由 TMP 自动折行，不改文案、零新键，C6 禁「路」字照旧）；动态上限行含富文本
            _idHintText = DdUiKit.NativeText(_leftRoot, "IdHint", new Vector2(centerX, rowHintY), new Vector2(idW, ArchiveHintH),
                10, DdUiKit.NativePaletteLegacy.Accent, TextAnchor.MiddleCenter, false);
            if (_idHintText != null) _idHintText.richText = true;   // S7：显式开富文本（<color> 标签只在视图层，本地化键值保持无标签）
            // 4) ③ 右块上：食物/箭矢快捷栏——食物 3 格（M6-04 实装，左列 1 列×3 行）；箭矢 3 格（右列 M6-05 实装）。
            //    两列视图内部以 x=0 / quickSlot+gap 固定摆位（逻辑零改动）⇒ 宿主整体在右块内水平居中。
            _quickbarHost = DdUiKit.NewRect(_leftRoot, "QuickbarHost",
                new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f));
            _quickbarHost.anchoredPosition = new Vector2(quickX + Mathf.Max(0f, (quickW - quickbarW) * 0.5f), -padY);
            _quickbarHost.sizeDelta = new Vector2(quickbarW, _leftH - padY * 2f);
            _foodQuickbarView = new CraftingTabFoodQuickbarView();
            _foodQuickbarView.Build(_quickbarHost, quickbarW, _leftH - padY * 2f, panelWidth);
            _arrowQuickbarView = new CraftingTabArrowQuickbarView();
            _arrowQuickbarView.Build(_quickbarHost, quickbarW, _leftH - padY * 2f, panelWidth, quickSlot + quickGap);

            // 5) ③ 右块下：魂环预览（r2 样图：分隔线 + 标题 + 3×3 格加大 50px）。格数 = RingArchiveRules.MaxRings
            //    （J8，默认 9）；已吸＝年限染色圆环＋年份在环下（PlaceRingLabel below），未吸＝淡色空环＋序号环心。
            float quickContentH = 16f + 4f + quickSlot * 3f + quickGap * 2f;
            float ringDividerY = padY + quickContentH + 8f;
            DdUiKit.NativeDivider(_leftRoot, "RingPreviewDivider",
                new Vector2(quickX + 2f, ringDividerY), Mathf.Max(20f, quickW - 4f), DdUiKit.UiSkinPalette.Legacy);
            var ringHeader = DdUiKit.NativeText(_leftRoot, "RingPreviewTitle",
                new Vector2(quickX, ringDividerY + 3f), new Vector2(quickW, 16f), 11,
                DdUiKit.NativePaletteLegacy.TabIdleText, TextAnchor.MiddleCenter, false);
            if (ringHeader != null) ringHeader.text = RingPreviewHeaderLabel();
            float ringPreviewTopY = ringDividerY + 3f + 16f + 4f;
            var ringPreviewHost = DdUiKit.NewRect(_leftRoot, "RingPreviewHost",
                new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f));
            ringPreviewHost.anchoredPosition = new Vector2(quickX, -ringPreviewTopY);
            ringPreviewHost.sizeDelta = new Vector2(quickW, Mathf.Max(60f, _leftH - ringPreviewTopY - padY));
            float gridX = Mathf.Max(0f, (quickW - ringGridW) * 0.5f);
            const float gridTop = 0f;
            for (int i = 0; i < RingArchiveRules.MaxRings; i++)
            {
                int col = i % 3;
                int row = i / 3;
                var ns = NativeSlot.Create(ringPreviewHost, "RingPreviewSlot" + (i + 1),
                    new Vector2(gridX + col * (RingPreviewCell + RingPreviewGap), gridTop + row * RingPreviewRowPitch),
                    new Vector2(RingPreviewCell, RingPreviewCell), DdUiKit.NativePaletteLegacy.Dim, DdUiKit.NativePaletteLegacy.Dim, 0f, true);
                _ringPreviewSlots[i] = ns;
                int slotNo = i + 1;
                ns.PointerEntered = delegate (PointerEventData e) { ShowRingTooltip(slotNo); };
                ns.PointerExited = delegate (PointerEventData e) { HideTooltip(); };
                PlaceRingLabel(ns, false);
            }
        }

        // 中央预览：「抠图」式——角色模型直接叠在面板背景上（尘 2026-12-08：好像扣出来一样）。
        // 结构不动：NativePlate 的 Frame/Bg 节点、四块 Vig* 节点全部保留（几何与层级原样），
        // 只把装饰层颜色的 α 归零 ⇒ 底板、1px 边框、四缘暗角视觉移除；相机/RenderTexture/角色定位一律不碰，
        // 所以预览不位移、不缩放、不变形，Bg 的 raycastTarget=true 也照旧吞掉预览区的残余点击。
        private void BuildPreviewPlate(Vector2 pos, Vector2 size)
        {
            var plate = DdUiKit.NativePlate(_leftRoot, "PreviewPlate",
                new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), pos, size);
            _previewImage = DdUiKit.NewRawImage(plate, "PreviewImg",
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new Vector2(0f, 0f), new Vector2(size.x - 6f, size.y - 6f), Color.white, false);

            // 底板与 1px 边框 α=0（视觉移除、射线面保留）
            HidePreviewChrome(plate, "Frame");
            HidePreviewChrome(plate, "Bg");

            // 极淡边缘暗角也归零（上/下 10px、左/右 8px）：四块 Vig* 的 RectTransform 全保留，只把颜色 α 设 0
            var vignette = new Color(0f, 0f, 0f, 0f);
            DdUiKit.NewImage(plate, "VigTop", new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, 0f), new Vector2(size.x - 6f, 10f), vignette, null, Image.Type.Simple, false);
            DdUiKit.NewImage(plate, "VigBot", new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
                new Vector2(0f, 0f), new Vector2(size.x - 6f, 10f), vignette, null, Image.Type.Simple, false);
            DdUiKit.NewImage(plate, "VigLeft", new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
                new Vector2(0f, 0f), new Vector2(8f, size.y - 6f), vignette, null, Image.Type.Simple, false);
            DdUiKit.NewImage(plate, "VigRight", new Vector2(1f, 0.5f), new Vector2(1f, 0.5f),
                new Vector2(0f, 0f), new Vector2(8f, size.y - 6f), vignette, null, Image.Type.Simple, false);
        }

        /// <summary>
        /// 把预览底板某个装饰子节点的颜色 α 归零：视觉移除但保留节点、几何与射线面（「抠图」效果的实现手段）。
        /// 只动 alpha，RGB 原样留回改退路；节点/组件缺失直接跳过（不抛、不留半个状态）。
        /// </summary>
        private static void HidePreviewChrome(Transform plate, string childName)
        {
            if (plate == null) return;
            var child = plate.Find(childName);
            if (child == null) return;
            var img = child.GetComponent<Image>();
            if (img == null) return;
            var c = img.color;
            img.color = new Color(c.r, c.g, c.b, 0f);
        }

        // 紧凑原生按钮（FrameStrong 描边 + button_tab 底 + NativeText 标签），样式与 NativeTab 同源
        private static Button NewLeftButton(Transform parent, string name, Vector2 pos, Vector2 size, out TMP_Text label)
        {
            var root = DdUiKit.NewRect(parent, name, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f));
            root.anchoredPosition = new Vector2(pos.x, -pos.y);
            root.sizeDelta = size;

            var frame = DdUiKit.NewImage(root, "Frame", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero,
                new Vector2(size.x + 2f, size.y + 2f), DdUiKit.NativePaletteLegacy.FrameStrong,
                DdUiKit.GetVanillaSprite("item_background") ?? DdUiKit.RoundSprite(3f), Image.Type.Sliced, false);
            frame.transform.SetAsFirstSibling();

            var bg = DdUiKit.NewImage(root, "Bg", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, size,
                DdUiKit.NativePaletteLegacy.ModeIdleBg,
                DdUiKit.GetVanillaSprite("button_tab") ?? DdUiKit.RoundSprite(3f), Image.Type.Sliced, true);

            var btn = root.gameObject.AddComponent<Button>();
            btn.targetGraphic = bg;
            btn.colors = new ColorBlock
            {
                normalColor = Color.white,
                highlightedColor = new Color(0.68f, 0.68f, 0.68f, 1f),
                pressedColor = new Color(0.45f, 0.45f, 0.45f, 1f),
                selectedColor = Color.white,
                disabledColor = new Color(0.62f, 0.62f, 0.62f, 0.85f),
                colorMultiplier = 1f,
                fadeDuration = 0.08f,
            };

            label = DdUiKit.NativeText(root, "Label", new Vector2(0f, 0f), size, 11,
                DdUiKit.NativePaletteLegacy.TabIdleText, TextAnchor.MiddleCenter, false);
            return btn;
        }

        // ============================================================================================
        // 右区魂骨页（挂 _viewAppearance；T2′ 起身份档案已撤，仅保留魂骨汇总/提示 + 3×2 原生暗石金框魂骨详情卡）
        // ============================================================================================

        /// <summary>
        /// 构建外观右区（T2′ 起纯骨化壳）：魂骨总览条 + 常驻左区交互提示；下半区构建 3×2（窄屏自动 2×3）
        /// 原生暗石金框六部魂骨详情卡与一键融合按钮。右区身份档案（标题/身份行/双卡/齿轮旧挂点）已撤除，
        /// 简化身份块与设置齿轮迁入左区常驻栏（见 BuildLeftCommon）。
        /// </summary>
        public void BuildAppearanceView(RectTransform view, float panelWidth)
        {
            if (view == null) return;
            _appearanceRoot = view;
            float w = Mathf.Max(120f, view.rect.width);
            float h = Mathf.Max(320f, view.rect.height);
            float s = CharSheetLayoutRules.ScaleFromWidth(panelWidth);
            // T3′ 魂骨页收尾：身份档案已撤（T2′），合计行/提示上移贴顶，骨区随之上移填满（原 rowY=66f 的顶部留白消除）
            float rowY = 8f;

            // 魂骨总览汇总条 + 常驻左区交互提示
            _boneSummaryText = DdUiKit.NativeText(view, "BoneSummary",
                new Vector2(12f, rowY), new Vector2(w - 24f, 20f), 12, DdUiKit.NativePaletteLegacy.Gold, TextAnchor.MiddleLeft, false);
            _hintText = DdUiKit.NativeText(view, "Hint",
                new Vector2(12f, rowY + 22f), new Vector2(w - 24f, 16f), 10,
                DdUiKit.NativePaletteLegacy.DimText, TextAnchor.MiddleLeft, false);

            // 2026-12-30 第二批：同源套装区（标题＋强化徽章 / 各组抽选行；样图 mockup-boneui-1/2）
            const float synH = 44f;
            float synY = rowY + 42f;
            _boneSynergyBg = DdUiKit.NewTopLeftImage(view, "BoneSynergyBg",
                new Vector2(12f, synY), new Vector2(w - 24f, synH), DdUiKit.NativePaletteLegacy.CardGlassFill, false);
            _boneSynergyHeader = CreateSingleLineTmp(view, "BoneSynergyHeader",
                new Vector2(20f, synY + 4f), new Vector2(Mathf.Max(80f, w - 40f - 118f), 16f), 11,
                DdUiKit.NativePaletteLegacy.Gold, TextAnchor.MiddleLeft, TextOverflowModes.Ellipsis);
            _boneSynergyBadge = CreateSingleLineTmp(view, "BoneSynergyBadge",
                new Vector2(w - 136f, synY + 4f), new Vector2(116f, 16f), 11,
                DdUiKit.NativePaletteLegacy.Accent, TextAnchor.MiddleRight, TextOverflowModes.Ellipsis);
            _boneSynergyPicks = CreateSingleLineTmp(view, "BoneSynergyPicks",
                new Vector2(20f, synY + 23f), new Vector2(w - 40f, 16f), 10,
                DdUiKit.NativePaletteLegacy.Good, TextAnchor.MiddleLeft, TextOverflowModes.Ellipsis);

            // 下半区：原生暗石金框魂骨六部详情卡（3×2，窄屏自动 2×3）
            float topH = synY + synH + 4f;
            DdUiKit.NativeDivider(view, "BonesDivider", new Vector2(12f, topH - 2f), w - 24f, DdUiKit.UiSkinPalette.Legacy);
            _bonesHost = DdUiKit.NewRect(view, "BonesHost", Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f));
            _bonesHost.offsetMin = Vector2.zero;
            _bonesHost.offsetMax = new Vector2(0f, -topH);
            _bonesContent = BuildNativeBonesArea(_bonesHost, w, Mathf.Max(220f, h - topH), s);
        }

        private RectTransform BuildNativeBonesArea(RectTransform host, float hostW, float hostH, float scale)
        {
            var content = DdUiKit.NewRect(host, "BonesContent", Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f));
            content.offsetMin = Vector2.zero;
            content.offsetMax = Vector2.zero;

            const float padX = 12f;
            float innerW = Mathf.Max(180f, hostW - padX * 2f);
            int cols = innerW >= 380f ? 3 : 2;
            int rows = (BoneCompareRules.MaxBoneSlots + cols - 1) / cols;
            const float gapX = 8f;
            const float gapY = 8f;
            const float gridTop = 8f;

            // 底部【一键融合最佳魂骨】（M6-02 随魂骨收口从左区移入右区），卡片区上方留足垂直空间
            const float fuseAllH = 26f;
            const float fuseAllPadBottom = 8f;
            float availH = Mathf.Max(180f, hostH - gridTop - fuseAllH - fuseAllPadBottom - 6f);
            float boneCardW = CharSheetLayoutRules.StatCardWidth(innerW, gapX, cols);
            // r2 样图（mockup-bones.png）：六卡加高铺满右区、两行直抵【一键融合】按钮上方——撤除旧 186px 高度上限，
            // 卡片高 = 可用高均分两行（下限 118 保留，极矮屏不塌）；卡片内「从底向上定位」布局照旧吃满高度。
            float boneCardH = Mathf.Max(118f, (availH - gapY * (rows - 1)) / rows);

            for (int i = 0; i < BoneCompareRules.MaxBoneSlots; i++)
            {
                int col = i % cols;
                int row = i / cols;
                float x = padX + col * (boneCardW + gapX);
                float y = gridTop + row * (boneCardH + gapY);
                _boneCards[i] = BuildNativeBoneCard(content, i, SoulBone.Slots[i],
                    new Vector2(x, y), new Vector2(boneCardW, boneCardH), scale);
            }

            // 底部一键融合（与各卡片「融合最佳」同源；标签态由 RefreshBoneCards 按 FuseAllText 刷新）
            _fuseAllBtn = NewNativeActionButton(content, "FuseAll",
                new Vector2(padX, hostH - fuseAllH - fuseAllPadBottom), new Vector2(innerW, fuseAllH),
                "", 10, out _fuseAllLabel, out _fuseAllBg, out _fuseAllFrame);
            if (_fuseAllBtn != null) _fuseAllBtn.onClick.AddListener(delegate { OnFuseAll(); });

            return content;
        }

        private NativeBoneCard BuildNativeBoneCard(
            RectTransform parent,
            int idx,
            string slot,
            Vector2 pos,
            Vector2 size,
            float scale)
        {
            var card = new NativeBoneCard();
            var panel = NativePanelCard.Create(parent, "BoneCard" + idx, pos, size, 0.48f);
            card.Root = panel.Root;
            card.Frame = panel.Frame;
            card.Bg = panel.Bg;

            // 头部：左侧迷你原生槽位徽标 + 右侧部位名与年份（加宽至右缘、年份字号<=11，确保 30,000年 / 100,000年 不截断）
            float slotSize = size.y >= 145f ? 30f : 26f;
            card.MiniSlot = NativeSlot.Create(card.Root, "BadgeSlot",
                new Vector2(6f, 5f), new Vector2(slotSize, slotSize), DdUiKit.NativePaletteLegacy.Dim, DdUiKit.NativePaletteLegacy.Dim, 0f, false);
            card.MiniSlot.SetLabelFontSize(slotSize >= 30f ? 10 : 8);
            // r2 样图②：记下默认槽底态（sprite / 类型 / 色，已过 DdUiKit.K 线性化）⇒ 未装备或图标缺失时按此还原成空槽
            card.BadgeBg = card.MiniSlot.Bg;
            card.BadgeBgSprite = card.MiniSlot.Bg != null ? card.MiniSlot.Bg.sprite : null;
            card.BadgeBgType = card.MiniSlot.Bg != null ? card.MiniSlot.Bg.type : Image.Type.Sliced;
            card.BadgeBgColor = card.MiniSlot.Bg != null ? card.MiniSlot.Bg.color : Color.white;
            if (card.MiniSlot.Bg != null) card.MiniSlot.Bg.raycastTarget = false;
            if (card.MiniSlot.Label != null)
            {
                card.MiniSlot.Label.enableAutoSizing = false;
                card.MiniSlot.Label.textWrappingMode = TextWrappingModes.NoWrap;
            }
            if (card.MiniSlot.CornerBadge != null)
            {
                card.MiniSlot.CornerBadge.enableAutoSizing = false;
                card.MiniSlot.CornerBadge.textWrappingMode = TextWrappingModes.NoWrap;
            }

            float textX = 6f + slotSize + 5f;
            // 2026-12-30 第二批：右上角预留角标宽度（来源角标 / 强化徽章），字段文字相应收窄防叠字
            float badgeW = Mathf.Min(96f, size.x * 0.40f);
            float textW = Mathf.Max(24f, size.x - textX - badgeW - 8f);
            int nameFont = Mathf.RoundToInt(Mathf.Clamp(12f * scale, 10f, 12f));
            int yearFont = Mathf.RoundToInt(Mathf.Clamp(11f * scale, 10f, 11f));
            card.NameLabel = CreateSingleLineTmp(card.Root, "Name",
                new Vector2(textX, 4f), new Vector2(textW, 16f), nameFont,
                DdUiKit.NativePaletteLegacy.Accent, TextAnchor.MiddleLeft, TextOverflowModes.Ellipsis);
            card.YearLabel = CreateSingleLineTmp(card.Root, "Year",
                new Vector2(textX, 20f), new Vector2(textW, 16f), yearFont,
                DdUiKit.NativePaletteLegacy.BodyText, TextAnchor.MiddleLeft, TextOverflowModes.Overflow);
            card.SourceBadge = CreateSingleLineTmp(card.Root, "SourceBadge",
                new Vector2(size.x - badgeW - 4f, 4f), new Vector2(badgeW, 14f), 9,
                DdUiKit.NativePaletteLegacy.Gold, TextAnchor.MiddleRight, TextOverflowModes.Ellipsis);
            card.EnhanceBadge = CreateSingleLineTmp(card.Root, "EnhanceBadge",
                new Vector2(size.x - badgeW - 4f, 19f), new Vector2(badgeW, 14f), 9,
                DdUiKit.NativePaletteLegacy.Accent, TextAnchor.MiddleRight, TextOverflowModes.Ellipsis);

            float divY = 5f + slotSize + 4f;
            Color fw = DdUiKit.NativePaletteLegacy.FrameWeak;
            DdUiKit.NewTopLeftImage(card.Root, "HeadDivider", new Vector2(6f, divY),
                new Vector2(size.x - 12f, 1f), new Color(fw.r, fw.g, fw.b, 0.55f), raycastTarget: false);

            // 从底向上定位：按钮行 → 状态行 → 背包最佳对比行 → 中间属性增益吃满剩余高度，任何尺寸绝不叠字
            float btnH = size.y >= 145f ? 21f : 19f;
            float btnY = size.y - btnH - 4f;
            float statusH = 13f;
            float statusY = btnY - statusH - 2f;
            float cmpH = 14f;
            float cmpY = statusY - cmpH - 1f;
            float bonusTop = divY + 4f;
            float bonusH = Mathf.Max(20f, cmpY - bonusTop - 2f);

            int bonusFont = size.y >= 145f ? 10 : 9;
            int metaFont = 9;
            card.BonusLabel = DdUiKit.NativeText(card.Root, "Bonus",
                new Vector2(6f, bonusTop), new Vector2(size.x - 12f, bonusH), bonusFont,
                DdUiKit.NativePaletteLegacy.Good, TextAnchor.UpperLeft, false);
            if (card.BonusLabel != null)
            {
                card.BonusLabel.enableAutoSizing = false;
                card.BonusLabel.textWrappingMode = TextWrappingModes.Normal;
                card.BonusLabel.overflowMode = TextOverflowModes.Ellipsis;
            }

            card.CompareLabel = CreateSingleLineTmp(card.Root, "Compare",
                new Vector2(6f, cmpY), new Vector2(size.x - 12f, cmpH), metaFont,
                DdUiKit.NativePaletteLegacy.DimText, TextAnchor.MiddleLeft, TextOverflowModes.Ellipsis);
            card.StatusLabel = CreateSingleLineTmp(card.Root, "Status",
                new Vector2(6f, statusY), new Vector2(size.x - 12f, statusH), metaFont,
                DdUiKit.NativePaletteLegacy.WarnText, TextAnchor.MiddleLeft, TextOverflowModes.Ellipsis);

            // 底部双原生按钮：左【剥离】 右【融合最佳】
            const float btnGap = 6f;
            float btnW = (size.x - 12f - btnGap) * 0.5f;
            int btnFont = size.y >= 145f ? 10 : 9;
            card.StripBtn = NewNativeActionButton(card.Root, "Strip",
                new Vector2(6f, btnY), new Vector2(btnW, btnH), L.T("bone_strip_btn"), btnFont,
                out card.StripLabel, out card.StripBg, out card.StripFrame);
            if (card.StripBtn != null)
            {
                card.StripBtn.onClick.AddListener(delegate { CraftingTabBoneView.StripBone(slot); });
            }

            card.FuseBtn = NewNativeActionButton(card.Root, "FuseBest",
                new Vector2(6f + btnW + btnGap, btnY), new Vector2(btnW, btnH), L.T("bone_fuse_best"), btnFont,
                out card.FuseLabel, out card.FuseBg, out card.FuseFrame);
            if (card.FuseBtn != null)
            {
                card.FuseBtn.onClick.AddListener(delegate { CraftingTabBoneView.FuseBestBone(slot); });
            }

            return card;
        }

        private static Button NewNativeActionButton(
            Transform parent,
            string name,
            Vector2 pos,
            Vector2 size,
            string label,
            int fontSize,
            out TMP_Text tmpLabel,
            out Image bgImg,
            out Image frameImg)
        {
            var root = DdUiKit.NewRect(parent, name, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f));
            root.anchoredPosition = new Vector2(pos.x, -pos.y);
            root.sizeDelta = size;

            var btnSprite = DdUiKit.GetVanillaSprite("button_small") ?? DdUiKit.GetVanillaSprite("button_tab") ?? DdUiKit.RoundSprite(3f);
            // 尘 2026-12-08 二次口径：边框改真 1px 空心环（HollowSprite，中心 alpha=0）。
            // 旧写法把 button_small 贴图拉到 size+2 整面当边，alpha 0.2 的底会把它透成一整片暗棕面，木纹看不见。
            frameImg = DdUiKit.NewImage(root, "Frame", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero,
                new Vector2(size.x + 2f, size.y + 2f), DdUiKit.NativePaletteLegacy.FrameWeak, DdUiKit.HollowSprite(3f, 1f), Image.Type.Sliced, false);
            frameImg.transform.SetAsFirstSibling();

            bgImg = DdUiKit.NewImage(root, "Bg", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, size,
                DdUiKit.NativePaletteLegacy.TabGlassIdle, btnSprite, Image.Type.Sliced, true);

            var btn = root.gameObject.AddComponent<Button>();
            btn.navigation = new Navigation { mode = Navigation.Mode.None };
            btn.targetGraphic = bgImg;
            btn.colors = new ColorBlock
            {
                normalColor = Color.white,
                highlightedColor = new Color(0.84f, 0.84f, 0.84f, 1f),
                pressedColor = new Color(0.64f, 0.64f, 0.64f, 1f),
                selectedColor = Color.white,
                disabledColor = new Color(0.78f, 0.78f, 0.78f, 0.90f),
                colorMultiplier = 1f,
                fadeDuration = 0.08f,
            };

            tmpLabel = CreateSingleLineTmp(root, "Label", Vector2.zero, size, fontSize,
                DdUiKit.NativePaletteLegacy.TabIdleText, TextAnchor.MiddleCenter, TextOverflowModes.Ellipsis);
            if (tmpLabel != null) tmpLabel.text = label ?? "";
            return btn;
        }

        private static TMP_Text CreateSingleLineTmp(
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

        /// <summary>宿主在 Tooltip 创建完成后挂接（悬停/点击提示共用实例）。</summary>
        public void AttachTooltip(DdTooltip tooltip)
        {
            _tooltip = tooltip;
            if (_equipmentView != null) _equipmentView.AttachTooltip(tooltip);
            if (_foodQuickbarView != null) _foodQuickbarView.AttachTooltip(tooltip);
            if (_arrowQuickbarView != null) _arrowQuickbarView.AttachTooltip(tooltip);
        }

        // ============================================================================================
        // 刷新
        // ============================================================================================

        /// <summary>
        /// 刷新常驻左区：简化身份档案（水平居中，齿轮随武魂行成组居中）、右列魂环预览（已吸环年份在环下）、
        /// 左列底部「魂骨 N/6」摘要入口计数；
        /// 并惰性创建/节流刷新 3D 预览（Character 模式左区可见时才创建相机）。魂骨槽/一键融合已收口到「魂骨」页。
        /// </summary>
        public void RefreshLeftCommon()
        {
            if (_leftRoot == null || !_leftRoot.gameObject.activeInHierarchy) return;
            try
            {
                var p = Player.m_localPlayer;
                if (p == null) return;
                var soul = SoulState.Ensure(p);

                // 简化身份块（左区中央列常驻）：名称 / 称号·等级 / 武魂·流派 / 经验条（条内居中数值）
                SetTmp(_idNameText, p.GetPlayerName());
                SetTmp(_idTitleText, SoulState.Title(soul.Level) + " " + L.T("hud_level") + soul.Level.ToString(CultureInfo.InvariantCulture));
                string soulName = soul.IsAwakened ? soul.SoulName : L.T("hud_notAwakened");
                string school = SchoolOf(soul);
                string wuhunLine = school.Length > 0
                    ? L.F("awaken_soul_line", soulName, school)
                    : L.F("result_soul_line", soulName);
                SetTmp(_idWuhunText, wuhunLine);
                CenterWuhunRow(wuhunLine);
                float need = SoulState.Need(soul.Level);
                float frac = need > 0f ? Mathf.Clamp01(soul.Exp / need) : 0f;
                if (_idXpFill != null) _idXpFill.sizeDelta = new Vector2(_idXpWidth * frac, ArchiveXpH);
                SetTmp(_idXpText, soul.Level >= soul.LevelCap
                    ? L.F("hud_exp_ring", soul.Exp.ToString("0", CultureInfo.InvariantCulture),
                        need.ToString("0", CultureInfo.InvariantCulture), soul.LevelCap)
                    : L.F("hud_exp", soul.Exp.ToString("0", CultureInfo.InvariantCulture),
                        need.ToString("0", CultureInfo.InvariantCulture), soul.LevelCap));
                // 动态可吸收上限（P6）：用「当前最大生命 + 当前 ShieldHP」作总承受量反解（~6.7Hz 随 0.15s 节流循环刷新）
                SetTmp(_idHintText, AbsorbHintText(soul, p.GetMaxHealth(), DdBuffs.Get(soul, StatusStat.ShieldHP)));

                // 魂环预览（右列下方，J8）：刷新上界 = min(活动 MaxRings, 构建数组长度)；shrink 时多余格隐藏，grow 不越界
                var rings = soul.Rings != null ? soul.Rings : new List<AbsorbedRingRecord>();
                int renderable = SkillSlotRules.RenderableSlots(_ringPreviewSlots.Length);
                for (int slot = 1; slot <= renderable; slot++)
                {
                    AbsorbedRingRecord ring = null;
                    for (int i = 0; i < rings.Count; i++)
                    {
                        if (rings[i] != null && rings[i].Slot == slot) { ring = rings[i]; break; }
                    }
                    var ns = _ringPreviewSlots[slot - 1];
                    if (ns == null) continue;
                    if (ns.Root != null) ns.Root.gameObject.SetActive(true);
                    if (ring != null && ring.Year > 0)
                    {
                        // 环预览 tint 口径（Y2）：非万年档仍走图标亮色变体 MonsterYear.TierColor(year)
                        //（与背包 SoulRing.cs:486-489 同一函数、同一缓存键 IconKeyRules.TintedCacheKey）；
                        // 与详情卡边框 MonsterYearColorRules.RingBodyRgb 故意不同源，禁「统一」。
                        // r3（尘拍板，样图 mockup-rings-v3.png）：**只改万年档（tier 3）** ＝ 不透明深黑 #09060F 实心环＋深黑年份。
                        // 根因：ResolveTinted 把 tint 当线性值乘进贴图字节 ⇒ 上屏被 sRGB 编码提亮（0.35 上屏≈160/255），
                        // 而 TierColor 万年档 (0.35,0.35,0.4) 是六档唯一暗档 ⇒ 被洗成淡灰蓝、几乎与空位难分。
                        // 改法：万年档不走 ResolveTinted，改「不透明剪影贴图（alpha 增益到 1）＋Image.color 走 DdUiKit.K 单源着色」
                        // ⇒ 上屏即 S19 本体墨黑（MonsterYear.HudTierColor→RingBodyRgb），环体不透明、环纹清晰。
                        // 不提亮、不加描边；其余五档 / 空位 / 详情卡边框 J2 / 布局 / 格序 / 文案零改动。
                        Color c;
                        if (MonsterScalingRules.RingTierIndex(ring.Year) == RingCardBorderRules.ReadableTierIndex)
                        {
                            c = DdUiKit.WithAlpha(MonsterYear.HudTierColor(ring.Year), 1f);
                            var opaqueIcon = ProcAssets.ResolveOpaqueSilhouette("ring", RingOpaqueAlphaGain,
                                () => ProcAssets.CreateIcon(false, c));
                            ns.SetIcon(opaqueIcon, c);
                        }
                        else
                        {
                            c = MonsterYear.TierColor(ring.Year);
                            var icon = ProcAssets.ResolveTinted("ring", c, () => ProcAssets.CreateIcon(false, c));
                            ns.SetIcon(icon, DdUiKit.NativePaletteLegacy.White);
                        }
                        // 年份数字（原始年份数字，不转简称）：≥5 位字号缩一档；万年档随 c＝墨黑（木底上清晰）
                        string yearText = ring.Year.ToString(CultureInfo.InvariantCulture);
                        ns.SetLabel(yearText, c);
                        ns.SetLabelFontSize(yearText.Length >= 5 ? 9 : 10);
                        ns.SetIndicator(c, 0f);
                        ns.SetFrame(DdUiKit.NativePaletteLegacy.FrameWeak);
                        PlaceRingLabel(ns, true);    // r2 样图③：年份数字移到圆环下方（不挡环）
                    }
                    else
                    {
                        // 空环＝同 ring.png 低 alpha 剪影＋环序号（J6）：低 alpha 取既有 NativePalette 常量（α=0.30），
                        // 不在视图层写 alpha 字面量。
                        var emptyIcon = ProcAssets.Resolve("ring", () => ProcAssets.CreateIcon(false, DdUiKit.NativePaletteLegacy.White));
                        ns.SetIcon(emptyIcon, DdUiKit.NativePaletteLegacy.HudSlotBorder);
                        ns.SetLabel(slot.ToString(CultureInfo.InvariantCulture), DdUiKit.NativePaletteLegacy.Dim);
                        ns.SetLabelFontSize(11);
                        ns.SetIndicator(DdUiKit.NativePaletteLegacy.Dim, 0f);
                        ns.SetFrame(DdUiKit.NativePaletteLegacy.FrameWeak);
                        PlaceRingLabel(ns, false);   // 未吸：序号仍在环心（NativeSlot 默认位）
                    }
                }
                for (int slot = renderable + 1; slot <= _ringPreviewSlots.Length; slot++)
                {
                    var ns = _ringPreviewSlots[slot - 1];
                    if (ns != null && ns.Root != null) ns.Root.gameObject.SetActive(false);
                }

                // 「魂骨 N/6」摘要入口计数（融合/剥离/详情全在「魂骨」子页签）
                if (_boneSummaryLabel != null)
                {
                    _boneSummaryLabel.text = BoneSummaryEntryText(SoulBone.Parse(soul.Bones).Count);
                }

                // 左列装备栏（M6-03）：显示当前装备 + 点击卸下回背包
                if (_equipmentView != null) _equipmentView.Refresh();

                // 右列食物快捷栏（M6-04）：图标/堆叠/空槽快捷键提示
                if (_foodQuickbarView != null) _foodQuickbarView.Refresh();

                // 右列箭矢快捷栏（M6-05）：图标/堆叠/选中槽金框/空槽快捷键提示
                if (_arrowQuickbarView != null) _arrowQuickbarView.Refresh();

                EnsurePreview(p);
                TickPreview();
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[CraftingTabs] left common refresh failed: " + e.Message);
            }
        }

        /// <summary>刷新右区魂骨页（外观页激活时由宿主调用）：魂骨汇总条 + 6 卡 + 一键融合；身份块刷新在 RefreshLeftCommon。</summary>
        public void RefreshAppearance()
        {
            try
            {
                var p = Player.m_localPlayer;
                if (p == null) return;
                var soul = SoulState.Ensure(p);

                // 魂骨总览汇总条：合计生命加成 / 伤害加成 / 已装备 N/6
                var equipped = SoulBone.Parse(soul.Bones);
                SetTmp(_boneSummaryText, L.F("bone_sum",
                    SoulBone.TotalHp(equipped).ToString("0", CultureInfo.InvariantCulture),
                    SoulBone.TotalDmg(equipped).ToString("0", CultureInfo.InvariantCulture), equipped.Count));

                // 常驻左区交互提示
                SetTmp(_hintText, LeftHintLabel());

                // 右区下半部：6 张原生暗石金框魂骨详情卡 + 一键融合（2026-12-30 第二批：同源区/角标/自带被动行）
                var synergyGroups = BonePassiveRuntime.EvaluateEquippedSameSource(soul);
                var boneCtx = PassiveRuntime.BuildContext(p, soul, Time.time < soul.TrueBodyUntil);
                RefreshBoneSynergy(synergyGroups, boneCtx);
                RefreshBoneCards(p, soul, equipped, synergyGroups, boneCtx);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[CraftingTabs] appearance view refresh failed: " + e.Message);
            }
        }

        // 顶部同源区刷新（标题 / 强化徽章 / 各组抽选行；文案单源 Core BonePassiveText）
        private void RefreshBoneSynergy(List<BoneSourceGroup> groups, PassiveContext ctx)
        {
            bool hasGroups = groups != null && groups.Count > 0;
            SetTmp(_boneSynergyHeader, BonePassiveText.BandHeader(groups));
            if (_boneSynergyHeader != null)
            {
                _boneSynergyHeader.color = DdUiKit.K(hasGroups
                    ? DdUiKit.NativePaletteLegacy.Gold
                    : DdUiKit.NativePaletteLegacy.DimText);
            }
            SetTmp(_boneSynergyBadge, BonePassiveText.BandBadge(groups));
            SetTmp(_boneSynergyPicks, BonePassiveText.BandPicks(groups, BonePassiveRuntime.ResolveSourceDisplayName, ctx));
        }

        private void RefreshBoneCards(Player p, SoulState soul, List<BoneEntry> equipped,
            List<BoneSourceGroup> synergyGroups, PassiveContext boneCtx)
        {
            var snapshots = CraftingTabBoneView.BuildSnapshots(p, soul);
            bool haveEmptySlot = CraftingTabBoneView.HasEmptySlot(p);
            // 6 块全同源（超额）的来源 token：该来源的 6 张卡加「强化 ×1.5」徽章与金边
            string enhancedSource = "";
            if (synergyGroups != null)
            {
                for (int g = 0; g < synergyGroups.Count; g++)
                {
                    if (synergyGroups[g] != null && synergyGroups[g].Enhanced) enhancedSource = synergyGroups[g].SourceToken;
                }
            }

            for (int i = 0; i < BoneCompareRules.MaxBoneSlots; i++)
            {
                var card = _boneCards[i];
                if (card == null) continue;
                string slot = SoulBone.Slots[i];
                var e = SoulBone.Get(equipped, slot);
                var snap = snapshots[i];
                bool upgrade = BoneCompareRules.CanUpgrade(snap);
                float cd = SoulBone.SlotCooldown(slot);

                bool enhancedCard = e != null && enhancedSource.Length > 0
                    && string.Equals(e.Source, enhancedSource, StringComparison.Ordinal);
                if (card.Frame != null)
                {
                    Color frameColor = enhancedCard
                        ? DdUiKit.NativePaletteLegacy.Gold
                        : (upgrade
                            ? DdUiKit.NativePaletteLegacy.FrameHi
                            : (e != null ? DdUiKit.NativePaletteLegacy.FrameStrong : DdUiKit.NativePaletteLegacy.FrameWeak));
                    card.Frame.color = DdUiKit.K(DdUiKit.WithAlpha(frameColor, DdUiKit.NativePaletteLegacy.GlassEdgeAlpha));
                }

                if (card.MiniSlot != null)
                {
                    if (e != null)
                    {
                        var tc = MonsterYear.HudTierColor(e.Year);
                        // r2 样图②：已装备卡左上图标槽 = 该魂骨物品图标（＝装备件 m_icons[0] 的同一单源产物），槽内不再写字；
                        // 年份文字仍走右侧 YearLabel（HudTierColor），底部指示条仍按年份档染色（信息不丢）。
                        SetBoneBadgeIcon(card, ResolveBoneItemIcon(slot));
                        card.MiniSlot.SetLabel("", tc);
                        card.MiniSlot.SetIndicator(tc, 1f);
                    }
                    else
                    {
                        // r2 样图②：未装备保持空槽（空方框，无字无图；部位名仍由旁侧 NameLabel 显示：头骨/躯干骨…）
                        RestoreBoneBadgeEmpty(card);
                        card.MiniSlot.SetLabel("", DdUiKit.NativePaletteLegacy.Dim);
                        card.MiniSlot.SetIndicator(upgrade ? DdUiKit.NativePaletteLegacy.Good : DdUiKit.NativePaletteLegacy.Dim, upgrade ? 0.6f : 0f);
                    }
                    card.MiniSlot.SetFrame(upgrade || e != null ? DdUiKit.NativePaletteLegacy.FrameHi : DdUiKit.NativePaletteLegacy.FrameWeak);
                    card.MiniSlot.SetCornerBadge(upgrade ? "↑" : "", DdUiKit.NativePaletteLegacy.Num);
                }

                SetTmp(card.NameLabel, SoulBone.SlotName(slot));

                // 2026-12-30 第二批：右上角来源角标（同源·来源名）+ 6 同源强化徽章
                if (e != null)
                {
                    SetTmp(card.SourceBadge, BonePassiveText.CardSourceBadge(e.Source, BonePassiveRuntime.ResolveSourceDisplayName));
                    SetTmp(card.EnhanceBadge, enhancedCard ? L.T("bone_syn_over_badge") : "");
                }
                else
                {
                    SetTmp(card.SourceBadge, "");
                    SetTmp(card.EnhanceBadge, "");
                }

                if (e != null)
                {
                    SetTmp(card.YearLabel, RingArchiveRules.YearText(e.Year));
                    if (card.YearLabel != null)
                    {
                        var c = MonsterYear.HudTierColor(e.Year);
                        card.YearLabel.color = DdUiKit.K(c);
                    }
                    string bonus = L.F("bone_hp_dmg",
                        e.HpPct.ToString("0", CultureInfo.InvariantCulture),
                        e.DmgPct.ToString("0", CultureInfo.InvariantCulture));
                    string sp = BoneSpecial.DisplayCsv(e.Affix, e.Year);
                    if (sp.Length > 0) bonus += "\n" + sp;
                    if (!string.IsNullOrEmpty(e.Passive))
                    {
                        PassiveSkillRowV2 prow;
                        string passiveLine = PassiveRuntime.TryGetRow(e.Passive, out prow)
                            ? BonePassiveText.CardPassiveLine(prow, e.Year, boneCtx)
                            : L.F("bone_card_passive", e.Passive);
                        if (passiveLine.Length > 0) bonus += "\n" + passiveLine;
                    }
                    SetTmp(card.BonusLabel, bonus);
                    if (card.BonusLabel != null) card.BonusLabel.color = DdUiKit.K(DdUiKit.NativePaletteLegacy.Good);
                }
                else
                {
                    SetTmp(card.YearLabel, NotEquippedLabel());
                    if (card.YearLabel != null) card.YearLabel.color = DdUiKit.K(DdUiKit.NativePaletteLegacy.DimText);
                    SetTmp(card.BonusLabel, "");
                }

                string bestLine = BoneCompareRules.BestBagLine(snap);
                SetTmp(card.CompareLabel, bestLine.Length > 0 ? bestLine : L.T("bone_best_none"));
                if (card.CompareLabel != null)
                {
                    card.CompareLabel.color = DdUiKit.K(upgrade ? DdUiKit.NativePaletteLegacy.Num : DdUiKit.NativePaletteLegacy.DimText);
                }

                if (cd > 0f)
                {
                    SetTmp(card.StatusLabel, BoneCompareRules.StripLockText(cd));
                    if (card.StatusLabel != null) card.StatusLabel.color = DdUiKit.K(DdUiKit.NativePaletteLegacy.WarnText);
                }
                else if (e != null && !haveEmptySlot)
                {
                    SetTmp(card.StatusLabel, BoneCompareRules.StripFullBagText());
                    if (card.StatusLabel != null) card.StatusLabel.color = DdUiKit.K(DdUiKit.NativePaletteLegacy.WarnText);
                }
                else
                {
                    SetTmp(card.StatusLabel, "");
                }

                // 【剥离】：仅在有骨、无锁、背包有空位时可点；其余置灰
                // 亮度口径（尘 2026-12-08 第 3 条）：文字两态都用亮米/亮金——DisabledText 在 70% 玻璃底上
                // 与底色几乎同亮度（端内采样 #B99375 vs #A28972），看着像「坏掉」；可点态再叠 FrameHi + 提亮底色，与「融合最佳」同档。
                if (e == null)
                {
                    SetActionButtonState(card.StripBtn, card.StripLabel, card.StripBg, card.StripFrame,
                        L.T("bone_strip_btn"), false, DdUiKit.NativePaletteLegacy.DisabledBg, DdUiKit.NativePaletteLegacy.FrameWeak, DdUiKit.NativePaletteLegacy.TabIdleText);
                }
                else if (cd > 0f)
                {
                    SetActionButtonState(card.StripBtn, card.StripLabel, card.StripBg, card.StripFrame,
                        L.T("bone_strip_btn"), false, DdUiKit.NativePaletteLegacy.LockBtnBg, DdUiKit.NativePaletteLegacy.LockFrameColor, DdUiKit.NativePaletteLegacy.WarnText);
                }
                else if (!haveEmptySlot)
                {
                    SetActionButtonState(card.StripBtn, card.StripLabel, card.StripBg, card.StripFrame,
                        L.T("bone_strip_btn"), false, DdUiKit.NativePaletteLegacy.DisabledBg, DdUiKit.NativePaletteLegacy.FrameWeak, DdUiKit.NativePaletteLegacy.TabIdleText);
                }
                else
                {
                    SetActionButtonState(card.StripBtn, card.StripLabel, card.StripBg, card.StripFrame,
                        L.T("bone_strip_btn"), true, DdUiKit.NativePaletteLegacy.StripBtnBg, DdUiKit.NativePaletteLegacy.FrameHi, DdUiKit.NativePaletteLegacy.TabActiveText);
                }

                // 【融合最佳】：存在可融合更优魂骨且部位锁结束才启用
                bool canFuse = upgrade && cd <= 0f;
                SetActionButtonState(card.FuseBtn, card.FuseLabel, card.FuseBg, card.FuseFrame,
                    L.T("bone_fuse_best"), canFuse,
                    canFuse ? DdUiKit.NativePaletteLegacy.TabGlassActive : DdUiKit.NativePaletteLegacy.DisabledBg,
                    canFuse ? DdUiKit.NativePaletteLegacy.FrameHi : DdUiKit.NativePaletteLegacy.FrameWeak,
                    canFuse ? DdUiKit.NativePaletteLegacy.TabActiveText : DdUiKit.NativePaletteLegacy.DisabledText);
            }

            // 底部一键融合（M6-02 随魂骨收口移入右区）：与各卡片「融合最佳」同源 BoneCompareRules.FuseAllText
            bool fuseAllEnabled;
            string fuseAllText = BoneCompareRules.FuseAllText(snapshots, out fuseAllEnabled);
            SetActionButtonState(_fuseAllBtn, _fuseAllLabel, _fuseAllBg, _fuseAllFrame,
                fuseAllText, fuseAllEnabled,
                fuseAllEnabled ? DdUiKit.NativePaletteLegacy.FuseBtnBg : DdUiKit.NativePaletteLegacy.DisabledBg,
                fuseAllEnabled ? DdUiKit.NativePaletteLegacy.FrameHi : DdUiKit.NativePaletteLegacy.FrameWeak,
                fuseAllEnabled ? DdUiKit.NativePaletteLegacy.TabActiveText : DdUiKit.NativePaletteLegacy.DisabledText);
        }

        private static void SetActionButtonState(
            Button btn,
            TMP_Text label,
            Image bg,
            Image frame,
            string text,
            bool enabled,
            Color bgColor,
            Color frameColor,
            Color textColor)
        {
            if (label != null)
            {
                label.text = text ?? "";
                label.color = DdUiKit.K(textColor);
            }
            if (btn != null) btn.interactable = enabled;
            if (bg != null) bg.color = DdUiKit.K(bgColor);
            if (frame != null) frame.color = DdUiKit.K(DdUiKit.WithAlpha(frameColor, DdUiKit.NativePaletteLegacy.GlassEdgeAlpha));
        }

        private static void SetTmp(TMP_Text t, string text)
        {
            if (t != null) t.text = text ?? "";
        }

        // ---------- 预览生命周期 ----------

        /// <summary>惰性创建预览相机装配（CharPreviewRig 挂在 RawImage 上，Release 后可重新初始化复用）。</summary>
        public void EnsurePreview(Player p)
        {
            if (p == null || _previewImage == null) return;
            if (_previewRig != null && !_previewRig.IsReleased && _previewRig.IsBoundTo(_previewImage, p.transform))
                return;
            var rig = _previewImage.GetComponent<CharPreviewRig>();
            if (rig == null) rig = _previewImage.gameObject.AddComponent<CharPreviewRig>();
            rig.Init(_previewImage, p.transform);
            _previewRig = rig;
        }

        /// <summary>节流刷新一帧预览（CharPreviewRig 内部按 0.15s 节流 + 隐藏时不渲染）。</summary>
        public void TickPreview()
        {
            if (_previewRig != null) _previewRig.TickPreview();
        }

        /// <summary>
        /// 释放预览资源：RawImage.texture 置空、Release 并 Destroy RenderTexture 与相机（零显存泄漏）。
        /// 幂等；背包关闭 / 切回 Craft 模式 / OnDestroy 时由宿主调用。
        /// </summary>
        public void ReleasePreview()
        {
            if (_previewRig != null)
            {
                _previewRig.Release();
                _previewRig = null;
            }
            if (_previewImage != null) _previewImage.texture = null;
        }

        // ---------- 交互（复用 CraftingTabBoneView 共用安全逻辑） ----------

        private void OnBoneSummaryClicked()
        {
            // 「魂骨 N/6」摘要入口：跳转「魂骨」子页签（融合/剥离/详情全在那里）
            var host = CraftingTabHost.Instance;
            if (host != null) host.OnCharTabClicked(CharTab.Appearance);
        }

        private void OnFuseAll()
        {
            CraftingTabBoneView.FuseAllBestBones();
        }

        // ---------- 悬停 Tooltip ----------

        private void ShowRingTooltip(int slot)
        {
            var soul = CurrentSoul();
            if (soul == null || _tooltip == null)
            {
                if (_tooltip != null) _tooltip.Hide();
                return;
            }
            var rings = soul.Rings != null ? soul.Rings : new List<AbsorbedRingRecord>();
            AbsorbedRingRecord ring = null;
            for (int i = 0; i < rings.Count; i++)
            {
                if (rings[i] != null && rings[i].Slot == slot) { ring = rings[i]; break; }
            }
            var learned = SkillSystem.ParseLearned(soul.LearnedSkills);
            var names = new List<string>();
            for (int i = 0; i < learned.Count; i++)
            {
                var l = learned[i];
                if (l == null) continue;
                // 归环口径单源在 Core（RingArchiveRules.SkillBelongsToRing）：真身条目恒挂第 7 环
                // （真身只由第 7 环授予，Order 只是学习序号），普通技能仍按 Order。
                // 曾经这里直接比 l.Order != slot：第 2 个学成的真身在外观页悬停仍显示到第 2 环下。
                if (!RingArchiveRules.SkillBelongsToRing(l.Type, l.Order, slot)) continue;
                var r = SkillSystem.Resolve(l);
                string nm = r != null && !string.IsNullOrEmpty(r.DisplayName) ? r.DisplayName : l.DisplayName;
                if (!string.IsNullOrEmpty(nm)) names.Add(nm);
            }
            string title = L.F("ring_archive_ring", slot);
            string body;
            if (ring != null)
            {
                // T4′b（R3/R6）：BuildRingRow 去 names 参（档案行不再拼「所授魂技」段，J10 技能页档案已撤）；
                // 归环名单行仍由本悬停自行拼出（SkillBelongsToRing 单源在本类恒有 ≥1 消费者，J7/B6）。
                body = RingArchiveRules.BuildRingRow(ring, Affix.ById).LineText;
                if (names.Count > 0)
                {
                    body += "\n" + L.F("ring_archive_skills", string.Join(" · ", names.ToArray()));
                }
            }
            else
            {
                body = RingArchiveRules.EmptyRingRow(slot).LineText + "\n" + EmptyRingHintLabel();
            }
            _tooltip.SetContent(title, body);
            if (_ringPreviewSlots[slot - 1] != null) _tooltip.ShowNear(_ringPreviewSlots[slot - 1].Root);
        }

        private void HideTooltip()
        {
            if (_tooltip != null) _tooltip.Hide();
        }

        private static SoulState CurrentSoul()
        {
            var p = Player.m_localPlayer;
            return p != null ? SoulState.Ensure(p) : null;
        }

        // ---------- 文案 helper ----------

        // 吸收提示行（J1 / P7 / O-3 · v2 2026-12-30 尘拍板，真源 .scratch/mp-shock-dynamic-cap/mockup-absorb-hint.md「v2 节」）：
        //   · 满环 ⇒「九环已满」；未达等级 ⇒ 显式等级门说明（P3 ②：与 GroundLootHoverFormatter.FormatLevelHint 同族句式）——两分支不动；
        //   · 主数值 = 当前状态下能吸收的上限 = 动态上限 D = max(E, 按 最大生命+当前 ShieldHP 反解的年份)（绿 #B8EBB8，只染数字）；
        //   · 括号段 = 加成来源拆解（整段含括号灰 #D8D8D8），顺序 基础 → 体质 → 血量/护盾，只列非零项；无任何加成时不写括号。
        //     样图四态：1 `…上限 423 年`；2 `…上限 634 年（基础 423 · 体质 +50%）`（单行）；
        //               3 `…上限 451 年` / `（基础 423 · 血量/护盾 +28 年）`（折在「（基础」前）；
        //               4 `…上限 700 年（基础 423` / `· 体质 +50% · 血量/护盾 +66 年）`（折在「· 体质」前）。
        // 模型（数字/出不出括号/折点）单源 = AbsorbHintRules.Build（Core，xUnit 直测）；动态上限单源 = SoulShockRules.DynamicAbsorbCap；
        // 年份显示单源 = ShockYearFormatRules（取整向下、≥10000 万简写、单位段自带「 年」/「 万年」）；
        // 文案/拆解/折行/染色全在视图层拼（双语字面量先例 PreviewCaptionLabel；本地化键值保持纯文本无标签、键数仍 574、
        // 模板里不写死折行）；颜色只用字面（禁 DdUiKit.HexTag：内部 K(c) 对 Legacy 常量预补偿会偏暗一档）。
        private const string HintGreenLiteral = "#B8EBB8";
        private const string HintGrayLiteral = "#D8D8D8";

        private static string AbsorbHintText(SoulState soul, float maxHp, float shieldHp)
        {
            if (soul == null) return "";
            if (soul.RingsAbsorbed >= RingArchiveRules.MaxRings) return L.T("charsheet_rings_full");
            if (!SoulProgression.CanAbsorbRingAtLevel(soul.Level, soul.RingsAbsorbed, SoulState.ConfiguredMaxLevel))
            {
                int required = SoulProgression.RequiredLevelForNextRing(soul.RingsAbsorbed, SoulState.ConfiguredMaxLevel);
                return L.F("charsheet_absorb_level_gate",
                    required.ToString(CultureInfo.InvariantCulture),
                    soul.AbsorbSlot.ToString(CultureInfo.InvariantCulture));
            }
            float baseCap = soul.AbsorbCap;                 // B：正常槽位上限（R 的分母，不含体质）
            float effCap = soul.AbsorbCapWithBonus;         // E：有效上限（含体质）
            int slot = soul.AbsorbSlot;
            float pool = SafePositive(maxHp) + SafePositive(shieldHp);
            float dynamicCap = SoulShockRules.DynamicAbsorbCap(effCap, pool, slot, baseCap);
            AbsorbHintBreakdown bd = AbsorbHintRules.Build(baseCap, effCap, dynamicCap);
            string mainToken = ColoredYearToken(bd.MainYear);
            if (bd.Segments == AbsorbHintSegments.NoneOnly) return L.F("charsheet_absorb_cap_single", mainToken);
            return AbsorbHintBothLine(mainToken, bd);
        }

        // 括号拆解行（状态 2/3/4 共用 both 模板）：拼 {1} 拆解文案 → 折行（视图层插）→ 整段括号包灰（字面 #D8D8D8）。
        private static string AbsorbHintBothLine(string mainToken, AbsorbHintBreakdown bd)
        {
            bool en = L.UseEnglish;
            const string sep = " · ";
            string baseSeg = (en ? "base " : "基础 ") + AbsorbHintRules.BaseSegmentNumber(bd.BaseYear);
            string physSeg = (en ? "physique +" : "体质 +") + bd.PhysiquePct.ToString(CultureInfo.InvariantCulture) + "%";
            string poolSeg = (en ? "health/shield +" : "血量/护盾 +")
                + ShockYearFormatRules.NumberText(bd.PoolDeltaYears) + YearUnitToken(bd.PoolDeltaYears);

            bool hasPhys = bd.Segments == AbsorbHintSegments.PhysiqueOnly || bd.Segments == AbsorbHintSegments.PhysiqueAndPool;
            bool hasPool = bd.Segments == AbsorbHintSegments.PoolOnly || bd.Segments == AbsorbHintSegments.PhysiqueAndPool;
            string plain;
            if (AbsorbHintRules.BreaksBeforePhysique(bd.Segments))
            {
                // 状态 4：折在「· 体质」前（行 2 以「· 体质」开头）
                plain = baseSeg + "\n· " + physSeg + sep + poolSeg;
            }
            else
            {
                var segs = new List<string>(3);
                segs.Add(baseSeg);
                if (hasPhys) segs.Add(physSeg);
                if (hasPool) segs.Add(poolSeg);
                plain = string.Join(sep, segs);
            }

            string line = L.F("charsheet_absorb_cap_both", mainToken, plain);
            bool statePoolOnly = AbsorbHintRules.BreaksBeforeOpenParen(bd.Segments);
            int open = line.IndexOf(en ? '(' : '（');
            if (statePoolOnly && open > 0) line = line.Insert(open, "\n");   // 状态 3：折在「（基础」前
            open = line.IndexOf(en ? '(' : '（');
            int close = line.LastIndexOf(en ? ')' : '）');
            if (open >= 0 && close > open)
            {
                line = line.Substring(0, open) + "<color=" + HintGrayLiteral + ">" + line.Substring(open, close - open + 1)
                    + "</color>" + line.Substring(close + 1);
            }
            return line;
        }

        // 年份 token（主数字染绿）：数字段包 <color=#B8EBB8>…</color>（含万简写的数字），单位段留基础色（金）。
        private static string ColoredYearToken(int year)
        {
            return "<color=" + HintGreenLiteral + ">" + ShockYearFormatRules.NumberText(year) + "</color>" + YearUnitToken(year);
        }

        // 单位段：中文走 Core 单源（「 年」/「 万年」，防「150.0万 年」双单位）；英文 <=10000 用 " yr"。
        private static string YearUnitToken(int year)
        {
            if (L.UseEnglish && !ShockYearFormatRules.IsWan(year)) return " yr";
            return ShockYearFormatRules.UnitText(year);
        }

        private static float SafePositive(float v)
        {
            if (!float.IsFinite(v) || v <= 0f) return 0f;
            return v;
        }

        // r2 样图②：武魂行「文字＋设置齿轮」作为一组在中块内水平居中（组宽＝实测单行文字宽 + 间隙 + 齿轮按钮宽 48）。
        // 文字宽走 TMP 首选宽（标签已钉 NoWrap ⇒ GetPreferredValues(text, 0, 0).x 即整行单行宽）；
        // fallback：TMP 不可用（_idWuhunText 或 _idGearRect 为 null）时保持旧布局（文字左对齐、齿轮原位），不抛不半套。
        private void CenterWuhunRow(string text)
        {
            if (_idWuhunText == null) return;
            try
            {
                float textW = _idWuhunText.GetPreferredValues(text ?? "", 0f, 0f).x;
                if (float.IsNaN(textW) || textW < 0f) textW = 0f;
                float maxTextW = Mathf.Max(0f, _idW - GearButtonW - GearTextGap);
                if (textW > maxTextW) textW = maxTextW;
                float groupW = textW + GearTextGap + GearButtonW;
                float startX = Mathf.Max(0f, (_idW - groupW) * 0.5f);
                var textRt = _idWuhunText.rectTransform;
                if (textRt != null)
                {
                    textRt.anchoredPosition = new Vector2(startX, textRt.anchoredPosition.y);
                    textRt.sizeDelta = new Vector2(Mathf.Max(1f, textW + 2f), textRt.sizeDelta.y);
                }
                if (_idGearRect != null)
                {
                    _idGearRect.anchoredPosition = new Vector2(startX + textW + GearTextGap, _idGearRect.anchoredPosition.y);
                }
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[CraftingTabs] wuhun row centering failed: " + e.Message);
            }
        }

        // r2 样图③：环预览标签两态摆位——已吸环的年份数字放到格下方（不挡圆环）；未吸环的序号回环心
        //（NativeSlot.Create 默认位：pos (0,2) / size (w, h-8)）。只动标签矩形，不碰图标/边框/指示条。
        private static void PlaceRingLabel(NativeSlot ns, bool below)
        {
            if (ns == null || ns.Label == null) return;
            var rt = ns.Label.rectTransform;
            if (rt == null) return;
            if (below)
            {
                rt.anchoredPosition = new Vector2(0f, -(RingPreviewCell + 1f));
                rt.sizeDelta = new Vector2(RingPreviewCell, RingYearLabelH);
            }
            else
            {
                rt.anchoredPosition = new Vector2(0f, -2f);
                rt.sizeDelta = new Vector2(RingPreviewCell, RingPreviewCell - 8f);
            }
        }

        // r2 样图②：魂骨物品图标（＝装备件 m_icons[0] 的同一单源产物）。单源在 SoulBone.TryRebuildItemVisual
        //（src/SoulBone.cs:232：ProcAssets.Resolve(IconKeyRules.BoneIconKey(slot), () => ProcAssets.CreateIcon(true, ProcAssets.BoneColor(slot)))），
        // 即背包/地面魂骨物品 m_icons[0] 的取值公式；已装备魂骨只存 CSV（soul.Bones：槽/年份/词缀）没有 ItemData 可读
        // ⇒ 图标槽按同一单源规则按部位解析（同参同缓存键，产物与背包同一 Sprite），禁另写图标公式或改染色。
        private static Sprite ResolveBoneItemIcon(string slot)
        {
            return ProcAssets.Resolve(IconKeyRules.BoneIconKey(slot), () => ProcAssets.CreateIcon(true, ProcAssets.BoneColor(slot)));
        }

        // 图标槽换图标（只在有装备时调用）：NativeSlot.SetIcon 把槽底换成 Simple 图标并过 DdUiKit.K 线性化。
        private static void SetBoneBadgeIcon(NativeBoneCard card, Sprite icon)
        {
            if (card == null || card.MiniSlot == null) return;
            if (icon == null)
            {
                RestoreBoneBadgeEmpty(card);
                return;
            }
            card.MiniSlot.SetIcon(icon, DdUiKit.NativePaletteLegacy.White);
        }

        // 还原空槽：按建卡时记下的默认底图 / 类型 / 色（K 已线性化）回写 Bg，不重建节点。
        private static void RestoreBoneBadgeEmpty(NativeBoneCard card)
        {
            if (card == null || card.BadgeBg == null) return;
            card.BadgeBg.sprite = card.BadgeBgSprite;
            card.BadgeBg.type = card.BadgeBgType;
            card.BadgeBg.color = card.BadgeBgColor;
        }

        // 流派分类（soul_weapon / soul_beast / soul_boss），未觉醒或未知回退空串
        private static string SchoolOf(SoulState soul)
        {
            try
            {
                if (soul == null || !soul.IsAwakened || string.IsNullOrEmpty(soul.SoulId)) return "";
                var def = WuhunData.ById(soul.SoulId);
                return def != null ? L.SoulCategoryName(def.Category) : "";
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[CraftingTabs] school lookup failed: " + e.Message);
                return "";
            }
        }

        // 外观档位/形态套件：档位名优先，form_kit 非空时并列（器武魂多档 / 兽武魂形态）；
        // form_kit 经 FormKitCatalog.DisplayName 翻译为中文显示名（英文模式保留原始 id），避免内部枚举名裸露。
        private static string AppearanceLabel(SoulState soul)
        {
            if (soul == null || !soul.IsAwakened || string.IsNullOrEmpty(soul.SoulId)) return "";
            var def = WuhunData.ById(soul.SoulId);
            int tier = SoulModels.EffectiveTier(soul);
            string tierName = SoulModels.NameAt(soul.SoulId, tier);
            string form = def != null && !string.IsNullOrEmpty(def.FormKit) ? def.FormKit : "";
            string formDisplay = L.UseEnglish ? form : FormKitCatalog.DisplayName(form);
            if (string.IsNullOrEmpty(formDisplay)) formDisplay = form;
            if (!string.IsNullOrEmpty(tierName) && !string.IsNullOrEmpty(formDisplay) && tierName != formDisplay)
                return tierName + " · " + formDisplay;
            return !string.IsNullOrEmpty(tierName) ? tierName : formDisplay;
        }

        // M4 切片 B 过渡文案（后续切片收编入 Localization.cs 时替换为 L.T key）
        private static string IdentityHeaderLabel()
        {
            return L.UseEnglish ? "Soul Identity & Archive" : "魂师身份与武魂档案";
        }

        // J5：右区魂骨页提示行改用既有键 char_hint（值随新布局重写，不新增键）；左区常驻、全 tab dump 可见
        private static string LeftHintLabel()
        {
            return L.T("char_hint");
        }

        private static string PreviewCaptionLabel()
        {
            return L.UseEnglish ? "Live character preview" : "实时角色预览";
        }

        // r2 样图③：右块「魂环预览」标题（硬编码双语，与 PreviewCaptionLabel 同族 ⇒ 零新 Localization 键）
        private static string RingPreviewHeaderLabel()
        {
            return L.UseEnglish ? "Ring preview" : "魂环预览";
        }

        private static string EmptyRingHintLabel()
        {
            return L.UseEnglish
                ? "Empty · absorb a soul ring to fill this slot"
                : "空魂环槽 · 吸收魂环后显示年份与来源";
        }

        private static string NotEquippedLabel()
        {
            return L.UseEnglish ? "Not Equipped" : "未装备";
        }

        // ---------- M6-02「魂骨 N/6」摘要入口 ----------

        private static string BoneSummaryEntryText(int equipped)
        {
            int n = Math.Clamp(equipped, 0, BoneCompareRules.MaxBoneSlots);
            return L.UseEnglish ? "Soul Bones " + n + "/6" : "魂骨 " + n + "/6";
        }

        // ---------- dd_uiprobe 元素级只读访问器（B3；C 区外观页 29 键） ----------
        // 契约同 CraftingTabHost：返回当前字段原始引用（伪 null 原样返回，分类归 B6a），禁缓存、禁写任何状态。
        // 本类由 CraftingTabHost._appearanceView 持有（实例宿主）⇒ 访问器为实例方法（B2 裁决 §2.4）。
        // 29 键 = appearance.summary 1 + appearance.fuseall 1 + appearance.ringslot{1..MaxRings}（右列环预览槽）
        //        + appearance.bonecard{0..MaxBoneSlots-1}.badge / .strip / .fuse 各一。

        /// <summary>dd_uiprobe 元素级访问器：外观页 29 个 Button 键（未知 key ⇒ null；纯读取，不触发回调）。</summary>
        public Button ProbeElement(string key)
        {
            if (key == null) return null;
            string family;
            int index;
            bool indexed;
            if (!UiProbeCatalog.TryParseElementKey(key, out family, out index, out indexed)) return null;
            if (!indexed)
            {
                switch (key)
                {
                    case "appearance.summary": return _boneSummaryBtn;
                    case "appearance.fuseall": return _fuseAllBtn;
                    default: return null;
                }
            }
            if (family == "appearance.ringslot") return RingSlotButton(index);
            if (family == "appearance.bonecard.badge") return BoneCardBadgeButton(index);
            if (family == "appearance.bonecard.strip") return BoneCardStripButton(index);
            if (family == "appearance.bonecard.fuse") return BoneCardFuseButton(index);
            return null;
        }

        /// <summary>dd_uiprobe 元素级访问器：外观页无「无 Button 元素」⇒ 恒 null（该键集不存在）。</summary>
        public RectTransform ProbeElementRect(string key)
        {
            return null;
        }

        // 魂环槽族（1 基：appearance.ringslot1 ⇒ 环预览 _ringPreviewSlots[0]）；越界 ⇒ null（family_overflow 判定归 B6a）
        private Button RingSlotButton(int slotNo)
        {
            int i = slotNo - 1;
            if (ReferenceEquals(_ringPreviewSlots, null) || i < 0 || i >= _ringPreviewSlots.Length) return null;
            var ns = _ringPreviewSlots[i];
            if (ReferenceEquals(ns, null)) return null;
            return ns.Button;
        }

        // 骨卡族（0 基：appearance.bonecard0.* ⇒ _boneCards[0]）；越界 ⇒ null
        private NativeBoneCard BoneCardAt(int idx)
        {
            if (ReferenceEquals(_boneCards, null) || idx < 0 || idx >= _boneCards.Length) return null;
            return _boneCards[idx];
        }

        private Button BoneCardBadgeButton(int idx)
        {
            var card = BoneCardAt(idx);
            if (ReferenceEquals(card, null) || ReferenceEquals(card.MiniSlot, null)) return null;
            return card.MiniSlot.Button;
        }

        private Button BoneCardStripButton(int idx)
        {
            var card = BoneCardAt(idx);
            return ReferenceEquals(card, null) ? null : card.StripBtn;
        }

        private Button BoneCardFuseButton(int idx)
        {
            var card = BoneCardAt(idx);
            return ReferenceEquals(card, null) ? null : card.FuseBtn;
        }

        /// <summary>dd_uiprobe 只读跳板：装备列视图实例（B6a 单点分派用；未建 ⇒ null；禁缓存）。</summary>
        public CraftingTabEquipmentView ProbeEquipmentView { get { return _equipmentView; } }

        /// <summary>dd_uiprobe 只读跳板：食物快捷栏视图实例（B6a 单点分派用；未建 ⇒ null；禁缓存）。</summary>
        public CraftingTabFoodQuickbarView ProbeFoodQuickbarView { get { return _foodQuickbarView; } }

        /// <summary>dd_uiprobe 只读跳板：箭矢快捷栏视图实例（B6a 单点分派用；未建 ⇒ null；禁缓存）。</summary>
        public CraftingTabArrowQuickbarView ProbeArrowQuickbarView { get { return _arrowQuickbarView; } }
    }

    // ================================================================================================
    // 中央 3D 实时角色预览装配：手动相机 + RenderTexture(384×576×24)，绝不触碰 Camera.main。
    // 相机 enabled=false、SolidColor 清屏（#161A1D）、allowHDR/allowMSAA/useOcclusionCulling 全关；
    // 临时层 31 隔离全身渲染：相机仅看 1 << 31，在 Render() 前收集玩家根节点下全部激活且启用的
    // 非 ParticleSystemRenderer（含角色装备、武器、Default 层 BeastMorph 兽化/真身部件），
    // 临时切至 layer 31 渲染完毕后于 finally 块立即还原原层——彻底隔绝周围墓碑/树木/怪物/队友。
    // Render() 仅由 TickPreview 于 Update 按 0.15s 节流触发；
    // Release 必须置空 RawImage.texture 并 Release+Destroy RenderTexture 与相机（零显存泄漏），幂等可重入。
    // ================================================================================================
    public sealed class CharPreviewRig : MonoBehaviour
    {
        private const int PreviewLayer = 31;

        private struct LayerBackup
        {
            public GameObject Go;
            public int OriginalLayer;
        }

        private RawImage _image;
        private Transform _player;
        private RenderTexture _rt;
        private Camera _cam;
        private GameObject _camObj;
        private float _nextTick;
        private bool _released;

        private readonly List<Renderer> _rendererScratch = new List<Renderer>(64);
        private readonly List<LayerBackup> _layerBackups = new List<LayerBackup>(64);
        private readonly HashSet<int> _seenGoIds = new HashSet<int>();

        public bool IsReleased { get { return _released; } }
        public bool HasActiveRenderTexture { get { return !_released && _rt != null && _rt.IsCreated() && _cam != null; } }

        public bool IsBoundTo(RawImage image, Transform player)
        {
            return _image == image && _player == player;
        }

        /// <summary>创建并初始化预览装配（挂在 RawImage 所在 GameObject 上）。</summary>
        public static CharPreviewRig Create(RawImage image, Transform player)
        {
            if (image == null) return null;
            var rig = image.gameObject.AddComponent<CharPreviewRig>();
            rig.Init(image, player);
            return rig;
        }

        /// <summary>初始化/重新绑定（Release 后重开预览复用同一组件，零重复 AddComponent）。</summary>
        public void Init(RawImage image, Transform player)
        {
            bool changed = _released || _image != image || _player != player;
            _image = image;
            _player = player;
            _released = false;
            if (changed) _nextTick = 0f;
        }

        void Update()
        {
            TickPreview();
        }

        /// <summary>
        /// 节流渲染一帧预览：背包不可见/面板隐藏/已释放时早退并清理；按 RefreshIntervalSeconds(0.15s) 节流，
        /// 摆位取 CharSheetLayoutRules.ComputePreviewPose(player.localScale.y)（体型放大自动放远不裁切）；
        /// 使用可复用缓存将玩家激活的非粒子 Renderer 临时切至 layer 31 渲染并在 finally 立即还原。
        /// </summary>
        public void TickPreview()
        {
            if (!InventoryGui.IsVisible())
            {
                if (!_released) Release();
                return;
            }
            if (_released || _player == null || _player.gameObject == null) return;
            if (_image == null || !_image.gameObject.activeInHierarchy) return;
            if (Time.unscaledTime < _nextTick) return;
            _nextTick = Time.unscaledTime + CharSheetLayoutRules.PreviewCameraParams.RefreshIntervalSeconds;
            try
            {
                EnsureCamera();
                CollectPreviewRenderers();
                try
                {
                    for (int i = 0; i < _layerBackups.Count; i++)
                    {
                        var b = _layerBackups[i];
                        if (b.Go != null) b.Go.layer = PreviewLayer;
                    }
                    PositionCamera();
                    ApplyUvAspect();
                    if (_cam != null && _rt != null)
                    {
                        _cam.targetTexture = _rt;
                        if (_image.texture != _rt) _image.texture = _rt;
                        _cam.Render();
                    }
                }
                finally
                {
                    for (int i = 0; i < _layerBackups.Count; i++)
                    {
                        var b = _layerBackups[i];
                        if (b.Go != null) b.Go.layer = b.OriginalLayer;
                    }
                    _layerBackups.Clear();
                    _rendererScratch.Clear();
                    _seenGoIds.Clear();
                }
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[CraftingTabs] preview tick failed: " + e.Message);
            }
        }

        private void CollectPreviewRenderers()
        {
            _rendererScratch.Clear();
            _layerBackups.Clear();
            _seenGoIds.Clear();
            if (_player == null || _player.gameObject == null) return;
            _player.gameObject.GetComponentsInChildren<Renderer>(true, _rendererScratch);
            for (int i = 0; i < _rendererScratch.Count; i++)
            {
                var r = _rendererScratch[i];
                if (r == null || !r.enabled) continue;
                if (r is ParticleSystemRenderer) continue;
                var go = r.gameObject;
                if (go == null || !go.activeInHierarchy) continue;
                if (!_seenGoIds.Add(go.GetInstanceID())) continue;
                _layerBackups.Add(new LayerBackup { Go = go, OriginalLayer = go.layer });
            }
        }

        /// <summary>公开释放别名（与 CraftingTabAppearanceView.ReleasePreview 口径一致）。</summary>
        public void ReleasePreview()
        {
            Release();
        }

        /// <summary>
        /// 释放全部预览资源：RawImage.texture 置空、相机 targetTexture 置空、Destroy 相机与
        /// RenderTexture（Release + Destroy，零显存泄漏）。幂等；重开预览走 Init 重新装配。
        /// </summary>
        public void Release()
        {
            _released = true;
            _nextTick = 0f;
            _layerBackups.Clear();
            _rendererScratch.Clear();
            _seenGoIds.Clear();
            if (_image != null) _image.texture = null;
            if (_cam != null) _cam.targetTexture = null;
            if (_camObj != null)
            {
                UnityEngine.Object.Destroy(_camObj);
                _camObj = null;
                _cam = null;
            }
            if (_rt != null)
            {
                if (RenderTexture.active == _rt) RenderTexture.active = null;
                _rt.Release();
                UnityEngine.Object.Destroy(_rt);
                _rt = null;
            }
        }

        void OnDisable()
        {
            if (!_released) Release();
        }

        void OnDestroy()
        {
            // 宿主重建 UI / 组件销毁时兜底清理，绝不残留 RenderTexture
            if (!_released) Release();
        }

        private void EnsureCamera()
        {
            if (_camObj != null) return;
            _camObj = new GameObject("DdCharPreviewCam");
            _cam = _camObj.AddComponent<Camera>();
            _cam.enabled = false; // 只手动 Render，绝不进渲染管线、绝不触碰 Camera.main
            _cam.clearFlags = CameraClearFlags.SolidColor;
            _cam.backgroundColor = new Color(0f, 0f, 0f, 0f); // 透明清屏：让身后面板底色透出（旧值 K(#161A1D) 上屏≈#010102 近黑，生 2026-12-08 目检）
            _cam.allowHDR = false;
            _cam.allowMSAA = false;
            _cam.useOcclusionCulling = false;

            // 专用预览层 31：仅在 Render() 瞬间把玩家自身激活的非粒子部件切至此层，周围墓碑/树木/怪物/队友 100% 剔除
            _cam.cullingMask = 1 << PreviewLayer;

            EnsureRt();
            if (_rt != null) _cam.targetTexture = _rt;
        }

        private void EnsureRt()
        {
            if (_rt != null) return;
            _rt = new RenderTexture(
                CharSheetLayoutRules.PreviewCameraParams.RenderWidth,
                CharSheetLayoutRules.PreviewCameraParams.RenderHeight,
                24, RenderTextureFormat.ARGB32);
            _rt.name = "dd_char_preview_rt";
            _rt.Create();
        }

        // 摆在玩家正前方回看正面；体型放大（兽化/真身）按 ComputePreviewPose 等比放远不裁切
        private void PositionCamera()
        {
            if (_camObj == null || _cam == null) return;
            var pose = CharSheetLayoutRules.PreviewCameraParams.ComputePreviewPose(_player.localScale.y);
            Vector3 pos = _player.position + _player.forward * pose.Distance + Vector3.up * pose.Height;
            Vector3 look = _player.position + Vector3.up * pose.LookTargetHeight;
            _camObj.transform.position = pos;
            _camObj.transform.rotation = Quaternion.LookRotation(look - pos);
            _cam.fieldOfView = pose.FieldOfView;
            _cam.nearClipPlane = pose.NearClip;
            _cam.farClipPlane = pose.FarClip;
        }

        // 保持 384×576 渲染纹理在任意屏幕/窄框 RawImage 比例下人物等比不压扁
        private void ApplyUvAspect()
        {
            if (_image == null) return;
            Rect r = _image.rectTransform.rect;
            if (r.width <= 1f || r.height <= 1f) return;
            float imgAspect = r.width / r.height;
            float rtAspect = (float)CharSheetLayoutRules.PreviewCameraParams.RenderWidth
                / CharSheetLayoutRules.PreviewCameraParams.RenderHeight;
            if (Mathf.Abs(imgAspect - rtAspect) < 0.005f)
            {
                _image.uvRect = new Rect(0f, 0f, 1f, 1f);
            }
            else if (imgAspect < rtAspect)
            {
                float w = imgAspect / rtAspect;
                _image.uvRect = new Rect((1f - w) * 0.5f, 0f, w, 1f);
            }
            else
            {
                float h = rtAspect / imgAspect;
                _image.uvRect = new Rect(0f, (1f - h) * 0.5f, 1f, h);
            }
        }
    }
}
