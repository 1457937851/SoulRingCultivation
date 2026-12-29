using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.UI;

namespace DouluoDalu
{
    // 自建 HUD：按原版 Valheim 的排版/配色重做（工单 02 重构版）
    // - 魂力条：原版耐力条风格的细条（深色描边 + 蓝色填充），支持常驻/消耗显形双模式
    // - 技能栏：右下角 9 个原版风格方槽（动态热键缩写 / 灰锁 / 缺魂蓝底 / CDR 折算冷却遮罩）
    // - 左邻 U 徽章：武魂开启状态（真身态统一走 slot7 方槽，无 Y 双入口）
    // - 技能栏正上方：StatusLedger 驱动的程序化迷你几何「状态图标方格阵」
    // - 技能栏边缘：未觉醒柔和常驻提示（觉醒后自动隐藏）
    // - 整体施加本地 [战斗界面] 整体缩放 / 水平偏移 / 垂直偏移（个人偏好，不影响怪物血条 魂环.血条缩放）
    public class DouluoHud : MonoBehaviour
    {
        public static DouluoHud Instance;

        // 字体与圆角贴图实现已下沉至 DdUiKit（工单 01），此处仅保留兼容转发。
        public static Font UiFont
        {
            get { return DdUiKit.UiFont; }
            set { DdUiKit.UiFont = value; }
        }

        public static Transform CanvasRoot;

        private GameObject canvasGo;
        private RectTransform xpFill;
        private RectTransform xpTrack;
        // 2026-12-19 尘拍板：经验条左侧玩家等级（金色加粗）＋条内数值百分比（亮金 + 黑描边）
        private Text xpLevel;
        private Text xpText;
        private bool built;
        private bool visible = true;
        private bool inventoryMode;

        // M6-11：HUD 血条右侧六格半透明快捷栏（食物 3 + 箭矢 3），挂在同一 canvas（sort=400）
        private HudQuickbarView quickbar;

        // 准星下方极简引导计数（工单 03：纯计数/秒数，绝不出现按键指引字样）
        private Text channelCounter;

        // 屏幕中下吸收读条（常规 3.0s 金色平滑 / 越级 4.0s / 4 轮暗红脉冲闪烁）
        private RectTransform absorbBarRoot;
        private Image absorbFill;
        private Text absorbLabel;
        private bool absorbShockMode;
        // 吸收条几何单源（根宽/轨道宽/填充满宽 + 轨道/填充高；根高单独为 10f，不复用 AbsorbBarH）
        private const float AbsorbBarW = 420f;
        private const float AbsorbBarH = 8f;

        // 魂力条（自绘，原版耐力条风格的细条）
        private GameObject spiritBarRoot;
        private RectTransform skillBarRoot;
        private RectTransform xpBarRoot;
        private RectTransform spiritFillRect;

        // 状态图标方格阵（技能栏正上方，StatusLedger 驱动）
        private RectTransform gridRoot;
        private readonly List<GridCellWidget> gridWidgets = new List<GridCellWidget>();

        // U 徽章与未觉醒提示（均为技能栏子节点，随缩放/偏移/背包隐藏联动）
        private Image soulActivateBadgeBg;
        private Text soulActivateBadge;
        private Text awakenHint;

        // M8-17：技能栏槽数/经验条宽度随最大魂环数动态化（42 宽/格 + 5 间隔，6 环 = 6*42+5*5 = 277）
        private static int SlotCount { get { return SkillSlotRules.MaxSlots; } }
        private const float SlotSize = 42f;
        private const float SlotGap = 5f;
        private static float XpBarWidth { get { return SlotCount * SlotSize + (SlotCount - 1) * SlotGap; } }
        // 经验条条高单源（2026-12-19 加粗 4px→10px）：根 / 轨道 / 填充同高；锚仍 (1,0) 底对齐 ⇒ 加粗向上扩展
        private const float XpBarH = 10f;

        private Image[] slotBorder;
        private Image[] slotBg;
        private Image[] slotCdFill;
        private Text[] slotNum;
        private Text[] slotName;
        private Text[] slotCdText;
        // W2b-9b-2：赋能窗口徽章（剩余发数/倒计时；文本由 Core SkillEmpowerRules.BadgeText 出，HUD 只贴）
        private Text[] slotEmpBadge;

        void Awake()
        {
            Instance = this;
            try
            {
                Build();
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogError("HUD build failed: " + e);
            }
        }

        public static Font GetFont()
        {
            return DdUiKit.GetFont();
        }

        // ---------- 构建 ----------

        private void Build()
        {
            GetFont();

            canvasGo = new GameObject("DouluoDalu_HUD");
            canvasGo.transform.SetParent(transform, false);
            CanvasRoot = canvasGo.transform;

            var canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 400;

            var scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;

            BuildSkillBar();
            BuildBadges();
            BuildStatusGrid();
            BuildAwakenHint();
            BuildXpBar();
            BuildChannelCounter();
            BuildAbsorbBar();
            BuildQuickbar();

            built = true;
        }

        // M6-11：HUD 血条右侧六格半透明快捷栏（食物 3 + 箭矢 3），挂在既有 canvas，避免新开 canvas
        private void BuildQuickbar()
        {
            var qbGo = new GameObject("QuickbarHost");
            qbGo.transform.SetParent(canvasGo.transform, false);
            quickbar = qbGo.AddComponent<HudQuickbarView>();
            quickbar.Build(canvasGo.transform);
        }

        // ---------- 准星下方极简引导计数（工单 03） ----------

        private void BuildChannelCounter()
        {
            channelCounter = DdUiKit.NewText(
                canvasGo.transform, "ChannelCounter",
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new Vector2(0f, -66f),
                new Vector2(420f, 18f),
                13,
                new Color(0.95f, 0.93f, 0.85f, 0.92f),
                TextAnchor.MiddleCenter,
                HorizontalWrapMode.Overflow,
                VerticalWrapMode.Overflow,
                false);
            DdUiKit.AddOutline(channelCounter, 0.8f);
            channelCounter.gameObject.SetActive(false);
        }

        // ---------- 屏幕中下吸收读条（工单 03） ----------

        private void BuildAbsorbBar()
        {
            absorbBarRoot = DdUiKit.NewRect(canvasGo.transform, "AbsorbBar", new Vector2(0.5f, 0f), new Vector2(0.5f, 0f));
            absorbBarRoot.anchoredPosition = new Vector2(0f, 196f);
            absorbBarRoot.sizeDelta = new Vector2(AbsorbBarW, 10f);

            DdUiKit.NewImage(absorbBarRoot, "track", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero,
                new Vector2(AbsorbBarW, AbsorbBarH), new Color(0.05f, 0.05f, 0.06f, 0.75f), DdUiKit.RoundSprite(2f), Image.Type.Sliced, false);

            var fill = DdUiKit.NewImage(absorbBarRoot, "fill", new Vector2(0.5f, 0.5f), new Vector2(0f, 0.5f), Vector2.zero,
                new Vector2(0f, AbsorbBarH), new Color(0.98f, 0.84f, 0.30f, 0.95f), DdUiKit.RoundSprite(2f), Image.Type.Sliced, false);
            var frt = fill.rectTransform;
            // 锚点已在父左边缘，锚定位置必须为零；再减半宽会把填充整体左移 210px（双算）
            frt.anchorMin = new Vector2(0f, 0.5f);
            frt.anchorMax = new Vector2(0f, 0.5f);
            frt.pivot = new Vector2(0f, 0.5f);
            frt.anchoredPosition = Vector2.zero;
            absorbFill = fill;

            absorbLabel = DdUiKit.NewText(
                canvasGo.transform, "AbsorbLabel",
                new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
                new Vector2(0f, 214f),
                new Vector2(560f, 18f),
                13,
                new Color(0.98f, 0.9f, 0.6f, 0.95f),
                TextAnchor.MiddleCenter,
                HorizontalWrapMode.Overflow,
                VerticalWrapMode.Overflow,
                false);
            DdUiKit.AddOutline(absorbLabel, 0.8f);

            absorbBarRoot.gameObject.SetActive(false);
            absorbLabel.gameObject.SetActive(false);
        }

        // 右下：技能栏下方经验条（条左玩家等级 + 条内数值百分比；2026-12-19 加粗到 10px）
        private void BuildXpBar()
        {
            var root = DdUiKit.NewRect(canvasGo.transform, "XpBar", new Vector2(1f, 0f), new Vector2(1f, 0f));
            root.anchoredPosition = new Vector2(-18f, 84f);
            float w = XpBarWidth;
            root.sizeDelta = new Vector2(w, XpBarH);
            xpBarRoot = root;

            xpTrack = DdUiKit.NewBottomLeftImage(root, "XpTrack", new Vector2(0f, 0f), new Vector2(w, XpBarH), new Color(0.05f, 0.05f, 0.06f, 0.8f)).rectTransform;
            xpFill = DdUiKit.NewBottomLeftImage(root, "XpFill", new Vector2(0f, 0f), new Vector2(0f, XpBarH), new Color(0.98f, 0.84f, 0.30f, 0.95f)).rectTransform;

            // 条内居中数值 + 百分比（亮金 NativePalette.Num + 黑描边；建在 track/fill 之后 ⇒ 盖在填充之上）
            xpText = DdUiKit.NewText(
                root, "XpText",
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero,
                new Vector2(w, XpBarH),
                10,
                DdUiKit.NativePaletteLegacy.Num,
                TextAnchor.MiddleCenter,
                HorizontalWrapMode.Overflow,
                VerticalWrapMode.Overflow,
                false);
            DdUiKit.AddOutline(xpText, 0.9f);

            // 条左端外侧玩家等级：金色加粗「Lv.N」（不带称号、不带「级」字），右缘距条 6px
            xpLevel = DdUiKit.NewText(
                root, "XpLevel",
                new Vector2(0f, 0.5f), new Vector2(1f, 0.5f),
                new Vector2(-6f, 0f),
                new Vector2(72f, 16f),
                12,
                DdUiKit.NativePaletteLegacy.Num,
                TextAnchor.MiddleRight,
                HorizontalWrapMode.Overflow,
                VerticalWrapMode.Overflow,
                false);
            xpLevel.fontStyle = FontStyle.Bold;
        }

        // 右下：MaxSlots 个技能槽，仿原版快捷栏的方片样式
        private void BuildSkillBar()
        {
            float width = SlotCount * SlotSize + (SlotCount - 1) * SlotGap;
            var root = DdUiKit.NewRect(canvasGo.transform, "Skills", new Vector2(1f, 0f), new Vector2(1f, 0f));
            skillBarRoot = root;
            root.anchoredPosition = new Vector2(-18f, 96f);
            root.sizeDelta = new Vector2(width, SlotSize);

            slotBorder = new Image[SlotCount];
            slotBg = new Image[SlotCount];
            slotCdFill = new Image[SlotCount];
            slotNum = new Text[SlotCount];
            slotName = new Text[SlotCount];
            slotCdText = new Text[SlotCount];
            slotEmpBadge = new Text[SlotCount];

            for (int i = 0; i < SlotCount; i++)
            {
                float x = i * (SlotSize + SlotGap);
                var cell = DdUiKit.NewRect(root, "s" + i, new Vector2(0f, 0f), new Vector2(0f, 0f));
                cell.anchoredPosition = new Vector2(x, 0f);
                cell.sizeDelta = new Vector2(SlotSize, SlotSize);

                // 外圈描边（比底大一像素，露出金边）
                var border = DdUiKit.NewBottomLeftImage(cell, "border", Vector2.zero, new Vector2(SlotSize, SlotSize), new Color(0.92f, 0.82f, 0.55f, 0.22f));
                border.sprite = SlotSprite();
                border.type = Image.Type.Sliced;
                border.rectTransform.anchoredPosition = Vector2.zero;
                slotBorder[i] = border;

                var bg = DdUiKit.NewBottomLeftImage(cell, "bg", Vector2.zero, new Vector2(SlotSize - 2f, SlotSize - 2f), new Color(0.08f, 0.09f, 0.10f, 0.78f));
                bg.sprite = SlotSprite();
                bg.type = Image.Type.Sliced;
                slotBg[i] = bg;

                // 冷却遮罩（从下往上盖，高度按 CDR 折算后的真实总冷却比例）
                var fill = DdUiKit.NewBottomLeftImage(cell, "cd", new Vector2(0f, 0f), new Vector2(SlotSize - 2f, 0f), new Color(0f, 0f, 0f, 0.55f));
                fill.rectTransform.anchorMin = new Vector2(0.5f, 0f);
                fill.rectTransform.anchorMax = new Vector2(0.5f, 0f);
                fill.rectTransform.pivot = new Vector2(0.5f, 0f);
                fill.rectTransform.anchoredPosition = new Vector2(0f, 1f);
                slotCdFill[i] = fill;

                var num = DdUiKit.NewBottomLeftText(cell, "n", Vector2.zero, new Vector2(SlotSize - 6f, 14f), 10);
                num.alignment = TextAnchor.UpperLeft;
                num.rectTransform.anchorMin = new Vector2(0f, 1f);
                num.rectTransform.anchorMax = new Vector2(0f, 1f);
                num.rectTransform.pivot = new Vector2(0f, 1f);
                num.rectTransform.anchoredPosition = new Vector2(4f, -2f);
                num.text = (i + 1).ToString();
                num.color = DdUiKit.K(new Color(0.85f, 0.81f, 0.70f, 0.9f));
                slotNum[i] = num;

                var nameT = DdUiKit.NewBottomLeftText(cell, "t", Vector2.zero, new Vector2(SlotSize - 2f, SlotSize - 4f), 9);
                nameT.alignment = TextAnchor.MiddleCenter;
                nameT.horizontalOverflow = HorizontalWrapMode.Wrap;
                nameT.verticalOverflow = VerticalWrapMode.Overflow;
                nameT.color = DdUiKit.K(new Color(0.94f, 0.91f, 0.85f, 1f));
                DdUiKit.AddOutline(nameT, 0.75f);
                slotName[i] = nameT;

                var cdT = DdUiKit.NewBottomLeftText(cell, "cdt", Vector2.zero, new Vector2(SlotSize, SlotSize), 15);
                cdT.alignment = TextAnchor.MiddleCenter;
                cdT.color = DdUiKit.K(new Color(1f, 0.87f, 0.5f, 1f));
                DdUiKit.AddOutline(cdT, 0.75f);
                slotCdText[i] = cdT;

                // 赋能徽章：槽内左下角一枚 9 号小字（与「数字键位」错开在底部），默认隐藏 —— 只有活跃赋能窗口时才有内容。
                // 为什么另起一枚而不是拼进名字/冷却数字：名字是 Wrap（拼上去会掉行盖住数字），冷却数字是 Overflow
                // （拼上去会横向溢出到隔壁槽）。独立小字是唯一不动既有排版的位置。
                var empT = DdUiKit.NewBottomLeftText(cell, "emp", new Vector2(2f, 1f), new Vector2(38f, 11f), 9);
                empT.alignment = TextAnchor.LowerLeft;
                empT.color = DdUiKit.K(new Color(1f, 0.85f, 0.5f, 0.95f));
                DdUiKit.AddOutline(empT, 0.75f);
                empT.text = "";
                empT.gameObject.SetActive(false);
                slotEmpBadge[i] = empT;
            }
        }

        // 9 槽左侧紧邻的迷你状态徽章：U（武魂激活/附体）
        private void BuildBadges()
        {
            const float badgeW = 46f;
            const float badgeH = 20f;
            const float gap = 6f;

            // U 徽章：顶部对齐技能栏
            var uRoot = DdUiKit.NewRect(skillBarRoot, "SoulBadge", new Vector2(0f, 1f), new Vector2(0f, 1f));
            uRoot.anchoredPosition = new Vector2(-badgeW - gap, 0f);
            uRoot.sizeDelta = new Vector2(badgeW, badgeH);
            soulActivateBadgeBg = DdUiKit.NewImage(uRoot, "bg", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(badgeW, badgeH), new Color(0.16f, 0.17f, 0.19f, 0.9f), DdUiKit.RoundSprite(4f), Image.Type.Sliced, false);
            soulActivateBadge = DdUiKit.NewCenteredText(uRoot, "t", Vector2.zero, new Vector2(badgeW, badgeH), 11, Color.white);
            soulActivateBadge.color = DdUiKit.K(new Color(0.75f, 0.75f, 0.75f, 1f));
            soulActivateBadge.horizontalOverflow = HorizontalWrapMode.Overflow;
            DdUiKit.AddOutline(soulActivateBadge, 0.75f);
        }

        // 状态图标方格阵容器：技能栏正上方、右上角为原点（右对齐向左生长、向上折行）
        private void BuildStatusGrid()
        {
            gridRoot = DdUiKit.NewRect(skillBarRoot, "StatusGrid", new Vector2(1f, 1f), new Vector2(1f, 0f));
            gridRoot.anchoredPosition = new Vector2(0f, 6f);
            gridRoot.sizeDelta = Vector2.zero;
        }

        // 未觉醒柔和常驻提示：技能栏左上边缘，觉醒成功立即隐藏
        private void BuildAwakenHint()
        {
            awakenHint = DdUiKit.NewText(
                skillBarRoot, "AwakenHint",
                new Vector2(0f, 1f), new Vector2(0f, 0f),
                new Vector2(0f, SlotSize + 6f),
                new Vector2(560f, 16f),
                12,
                new Color(0.88f, 0.84f, 0.72f, 0.85f),
                TextAnchor.LowerLeft,
                HorizontalWrapMode.Overflow,
                VerticalWrapMode.Overflow,
                false);
            awakenHint.text = L.T("awaken_hint_altar");
            awakenHint.gameObject.SetActive(false);
        }

        // 圆角 9 宫格白图：方槽/条的统一底图（魂骨面板也复用）
        public static Sprite RoundSprite() { return DdUiKit.RoundSprite(); }

        private static Sprite SlotSprite() { return DdUiKit.RoundSprite(); }

        // ---------- 个人缩放 / 偏移（[战斗界面] 整体缩放 / 水平偏移 / 垂直偏移，均经 HudViewModel 钳制） ----------

        private void ApplyHudTransform()
        {
            float scale = HudViewModel.ClampScale(ReadFloatConfig(DouluoPlugin.CfgHudScaleLocal, 1f));
            float offX = HudViewModel.ClampOffset(ReadFloatConfig(DouluoPlugin.CfgHudOffsetX, 0f));
            float offY = HudViewModel.ClampOffset(ReadFloatConfig(DouluoPlugin.CfgHudOffsetY, 0f));

            if (skillBarRoot != null)
            {
                skillBarRoot.localScale = new Vector3(scale, scale, 1f);
                skillBarRoot.anchoredPosition = new Vector2(-18f + offX, 96f + offY);
            }
            if (xpBarRoot != null)
            {
                xpBarRoot.localScale = new Vector3(scale, scale, 1f);
                xpBarRoot.anchoredPosition = new Vector2(-18f + offX, 84f + offY);
            }
            if (spiritBarRoot != null)
            {
                spiritBarRoot.transform.localScale = new Vector3(scale, scale, 1f);
            }
            // 魂力条位置（含 offX/offY 与埃达上抬）统一在 UpdateSpiritBarPos 计算
        }

        private static float ReadFloatConfig(BepInEx.Configuration.ConfigEntry<float> entry, float fallback)
        {
            return entry != null ? entry.Value : fallback;
        }

        // ---------- 魂力条：直接复用原版耐力条的贴图（InputFieldBackground 底 + bar_gradient_16 渐变） ----------

        private const float SpiritBarW = 76f;
        private const float SpiritBarH = 16f;
        private bool spiritUsesVanillaSprites;
        private Text spiritValueText;

        private void EnsureSpiritBar()
        {
            if (spiritBarRoot != null && spiritUsesVanillaSprites) return;
            try
            {
                var hud = Hud.instance;
                if (hud == null || hud.m_staminaBar2Root == null) return;

                // 从原版耐力条上取贴图与配色：底图（InputFieldBackground + 原版黑透明度）+ 填充（bar_gradient_16）
                Sprite bgSprite = null, fillSprite = null;
                Color bgColor = new Color(0f, 0f, 0f, 0.28f);
                var imgs = hud.m_staminaBar2Root.GetComponentsInChildren<Image>(true);
                for (int i = 0; i < imgs.Length; i++)
                {
                    var img = imgs[i];
                    if (img == null || img.sprite == null) continue;
                    string sn = img.sprite.name;
                    if (sn == "bar_gradient_16") { if (fillSprite == null) fillSprite = img.sprite; }
                    else if (bgSprite == null) { bgSprite = img.sprite; bgColor = img.color; }
                }
                if (bgSprite == null || fillSprite == null) return;

                if (spiritBarRoot != null) { UnityEngine.Object.Destroy(spiritBarRoot); spiritBarRoot = null; }

                var holder = DdUiKit.NewRect(canvasGo.transform, "SpiritBar", new Vector2(0.5f, 0f), new Vector2(0.5f, 0f));
                holder.anchoredPosition = new Vector2(0f, DouluoPlugin.CfgSpiritBarBottom.Value);
                holder.sizeDelta = new Vector2(SpiritBarW, SpiritBarH);

                // 底：完全照抄原版耐力条的底图与透明度
                var bg = DdUiKit.NewBottomLeftImage(holder, "bg", Vector2.zero, new Vector2(SpiritBarW, SpiritBarH), bgColor);
                bg.sprite = bgSprite;
                bg.type = Image.Type.Sliced;
                Center(bg.rectTransform);

                // 填充：原版渐变贴图，换成魂力的蓝色
                var fill = DdUiKit.NewBottomLeftImage(holder, "fill", Vector2.zero, new Vector2(0f, SpiritBarH), new Color(0.45f, 0.72f, 1f, 1f));
                fill.sprite = fillSprite;
                fill.type = Image.Type.Simple;
                var frt = fill.rectTransform;
                frt.anchorMin = new Vector2(0f, 0.5f);
                frt.anchorMax = new Vector2(0f, 0.5f);
                frt.pivot = new Vector2(0f, 0.5f);
                frt.anchoredPosition = new Vector2(0f, 0f);
                spiritFillRect = frt;

                // 数值（原版耐力条也是在条内显示数字）：条内水平居中，竖直 +2px 抵消雅黑行盒的偏下观感
                // （居中须 alignment + anchor + pivot 三处同步；只改 alignment 会因 pivot 在右缘变成「居中偏左」）
                spiritValueText = DdUiKit.NewBottomLeftText(holder, "v", Vector2.zero, new Vector2(SpiritBarW, SpiritBarH), 11);
                spiritValueText.alignment = TextAnchor.MiddleCenter;
                spiritValueText.verticalOverflow = VerticalWrapMode.Overflow;
                spiritValueText.color = DdUiKit.K(new Color(1f, 0.97f, 0.9f, 1f));
                var vrt = spiritValueText.rectTransform;
                vrt.anchorMin = new Vector2(0.5f, 0.5f);
                vrt.anchorMax = new Vector2(0.5f, 0.5f);
                vrt.pivot = new Vector2(0.5f, 0.5f);
                vrt.anchoredPosition = new Vector2(0f, 2f);
                DdUiKit.AddOutline(spiritValueText, 0.75f);

                spiritBarRoot = holder.gameObject;
                spiritUsesVanillaSprites = true;
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("spirit bar build failed: " + e.Message);
            }
        }

        private static void Center(RectTransform rt)
        {
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            // pivot 必须一并居中：调用方 rect 由 NewBottomLeftImage 建出 pivot=(0,0)，
            // 只改锚点会让左下角钉在父中心，整体右移半宽/上移半高
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = Vector2.zero;
        }

        // 原版 HUD 的竖条堆叠顺序（同一基线 y=130，间距 23）：
        //   肾上腺素 -23 / 耐力 0 / 埃达之能 +23
        // 魂力条默认贴在耐力条上方；当埃达之能条或肾上腺素条（右上灰胶囊）任一显示时，
        // 整体再抬高 38 像素（HudViewModel.SpiritBarEitrLift），消掉与灰胶囊的 7px 碰撞重叠
        private void UpdateSpiritBarPos()
        {
            if (spiritBarRoot == null) return;
            var rt = (RectTransform)spiritBarRoot.transform;
            var hud = Hud.instance;
            bool eitrShown = hud != null && VanillaBarVisible(hud.m_eitrBarFast);
            bool adrenalineShown = hud != null
                && (VanillaBarVisible(hud.m_adrenalineBarFast)
                    || (hud.m_adrenalineBarFast == null && hud.m_adrenalineBarRoot != null
                        && hud.m_adrenalineBarRoot.gameObject.activeInHierarchy));
            float offX = HudViewModel.ClampOffset(ReadFloatConfig(DouluoPlugin.CfgHudOffsetX, 0f));
            float offY = HudViewModel.ClampOffset(ReadFloatConfig(DouluoPlugin.CfgHudOffsetY, 0f));
            float y = HudViewModel.ComputeSpiritBarBottomY(DouluoPlugin.CfgSpiritBarBottom.Value, offY, eitrShown || adrenalineShown);
            var target = new Vector2(offX, y);
            if (Vector2.Distance(rt.anchoredPosition, target) > 0.5f)
                rt.anchoredPosition = target;
        }

        private static bool VanillaBarVisible(GuiBar bar)
        {
            return bar != null && (bar.gameObject.activeInHierarchy || bar.GetSmoothValue() > 0.01f);
        }

        // 背包/制作界面打开时：只隐藏技能栏（含徽章/方格阵/提示）与经验条，魂力条保持原位不变；
        // 六格快捷栏同样豁免（尘 2026-11-26 拍板：制作时也要看食物/箭矢余量，左下不挡面板）——
        // 不再透传 SetInventoryMode 给六格，其显隐仅由总开关 CfgHud 经 SetVisible 链路控制。
        public void SetInventoryMode(bool on)
        {
            inventoryMode = on;
            try
            {
                if (skillBarRoot != null) skillBarRoot.gameObject.SetActive(!on);
                if (xpBarRoot != null) xpBarRoot.gameObject.SetActive(!on);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("HUD SetInventoryMode failed: " + e.Message);
            }
        }

        // ---------- dd_uiprobe 面板级只读探针（B2；纯读取，绝不触发回调、绝不改状态） ----------

        /// <summary>dd_uiprobe 面板级探针：宿主根节点（HUD 画布 GO；未建返回 null）。</summary>
        public GameObject ProbeRoot { get { return canvasGo; } }

        /// <summary>dd_uiprobe 面板级探针：自建 Canvas（未建返回 null）。</summary>
        public Canvas ProbeCanvas { get { return canvasGo != null ? canvasGo.GetComponent<Canvas>() : null; } }

        /// <summary>dd_uiprobe 面板级探针：内容是否已构建（构建闩，纯读取）。</summary>
        public bool ProbeBuilt { get { return built; } }

        // ---------- dd_uiprobe 元素级只读访问器（B5；纯读取，绝不触发回调、绝不改状态） ----------
        // 键面 = 规格附录 B A 区 22 键：hud.slot{1..N} / hud.quick{1..6} / hud.badge / hud.status /
        //        hud.hint / hud.channel / hud.absorb / hud.xp / hud.spirit。
        // 契约（B2 裁决 §2.4）：返回**原始当前字段引用**；未知键 / 未建 / 族越界 → null；**禁**把 Unity 伪 null
        //        归一成真 null（stale 证据归 B6a 接线侧用 ReferenceEquals 分类）；禁逐名找节点 / 递归取组件 /
        //        资源查找 / 引用字典缓存 / 节点启停 / 交互态赋值（规格 §2.3 三禁 + §4.3）；每次调用现取（D-7）。
        // 索引基（规格 §2.5 MIN-11）：hud.slot / hud.quick 键 1 基，节点名分别是 s{i-1} / c{i-1}（0 基）。
        // 槽位族无 Button：本区一律照实回原始 RectTransform / Text / Image 字段，interactable 归 Core 判 na。
        // 伪 null 口径（§4.2 与 §2.3 末条在此相交，逐字声明取哪条）：本区 5 个元素的主节点没有独立字段，只能由
        //        Text/Image 反查（hud.slot/hud.badge 取父节点，其余取其自身节点），因此用 `!= null` 守卫 ——
        //        取的是「§2.3 末条：访问器内不许抛异常」；而「已建后被销毁 ⇒ 回伪 null」这条证据面是
        //        `btn=stale`（依赖 Button 引用原样返回），本区类别是 bare_key_area / manual_hit、**无 Button**，
        //        元素级 stale 取证面不存在（本区类别 bare_key_area / manual_hit 无 Button 可作 btn=stale 证据）；
        //        面板级 stale 由 DouluoHud.ProbeStaleRef（波 2 新增）承担——只检长生命周期根/子树，
        //        排除 spiritBarRoot（有产品 Destroy 重建路径）；整体销毁仍靠 present=0 + census 对账。
        //        其余直接持有 RectTransform 的键（status/absorb/xp/quick 族）与 AnimBrowser/SoundBrowser 全体键
        //        都原样返回字段引用，零归一。

        /// <summary>元素主矩形（原始字段引用）。hud 22 键；未知键 / 未建 / 越界 → null。</summary>
        public RectTransform ProbeElementRect(string key)
        {
            string family;
            int index;
            bool indexed;
            if (!UiProbeCatalog.TryParseElementKey(key, out family, out index, out indexed)) return null;
            if (!indexed) family = key;
            switch (family)
            {
                case "hud.slot":
                {
                    // 槽容器节点 s{i-1} 未单独留存引用：取首个子图（border）的父节点，仍是原始节点而非新建字段。
                    Image border = ItemAt(slotBorder, index);
                    return border != null ? border.rectTransform.parent as RectTransform : null;
                }
                case "hud.quick":
                    return quickbar != null ? quickbar.ProbeElementRect(key) : null;
                case "hud.badge":
                {
                    Image badgeBg = soulActivateBadgeBg;
                    return badgeBg != null ? badgeBg.rectTransform.parent as RectTransform : null;
                }
                case "hud.status": return gridRoot;
                case "hud.hint": return awakenHint != null ? awakenHint.rectTransform : null;
                case "hud.channel": return channelCounter != null ? channelCounter.rectTransform : null;
                case "hud.absorb": return absorbBarRoot;
                case "hud.xp": return xpBarRoot;
                case "hud.spirit": return spiritBarRoot != null ? spiritBarRoot.transform as RectTransform : null;
                default: return null;
            }
        }

        /// <summary>元素主文本（原始 Text 引用）。hud.status / hud.xp 无文本字段 → null。</summary>
        public Text ProbeElementText(string key)
        {
            string family;
            int index;
            bool indexed;
            if (!UiProbeCatalog.TryParseElementKey(key, out family, out index, out indexed)) return null;
            if (!indexed) family = key;
            switch (family)
            {
                case "hud.slot": return ItemAt(slotName, index);
                case "hud.quick": return quickbar != null ? quickbar.ProbeElementText(key) : null;
                case "hud.badge": return soulActivateBadge;
                case "hud.hint": return awakenHint;
                case "hud.channel": return channelCounter;
                case "hud.absorb": return absorbLabel;
                case "hud.spirit": return spiritValueText;
                default: return null;
            }
        }

        /// <summary>族基数原始值（族入口模式）：hud.slot → 槽位数组长度；hud.quick → 快捷栏格数；其余 → 0。</summary>
        public int ProbeFamilyCount(string family)
        {
            switch (family)
            {
                case "hud.slot": return slotBorder != null ? slotBorder.Length : 0;
                case "hud.quick": return quickbar != null ? quickbar.ProbeCellCount : 0;
                default: return 0;
            }
        }

        // ---------- dd_uiprobe 桥 B3（波 2）：快捷栏占用/堆叠真源（只读，零缓存、零写） ----------

        /// <summary>dd_uiprobe 真源：hud.quick{i} 该格本轮是否占用（转调 HudQuickbarView.ProbeCellOccupied 的 occupied[] 原始缓存）。
        /// 1 基直用（hud.quick 目录 IndexBase=1），禁 ±1；越界/未建 ⇒ false。禁缓存、禁写。</summary>
        public bool ProbeCellOccupied(int slot) { return quickbar != null && quickbar.ProbeCellOccupied(slot); }

        /// <summary>dd_uiprobe 原始字段：hud.quick{i} 该格原始堆叠数（转调 HudQuickbarView.ProbeCellStack，1 基）；
        /// 越界/未建 ⇒ 0。本波零消费（预留，同 ProbeStatusWidgetTotal 零消费先例）。</summary>
        public int ProbeCellStack(int slot) { return quickbar != null ? quickbar.ProbeCellStack(slot) : 0; }

        // ---------- dd_uiprobe 面板级 stale 窄版（H1 波 2）：伪 null 判定（只读，零缓存、零写） ----------

        /// <summary>dd_uiprobe panel=hud 的面板级 stale（伪 null）判定（H1 窄版）。
        /// 只检「整面板生命周期内单次创建、只用 SetActive 控制显隐」的长生命周期根/子树。
        /// 排除 spiritBarRoot：它**有产品内 Destroy 重建路径**（EnsureSpiritBar 重建前 Destroy 后同句置 null、
        /// OnDestroy 再 Destroy）；**不与会重建的字段耦合**才是排除的真实理由——现实现 Destroy 后同句置 null
        /// ⇒ 纳入与否在重建路径上观测等价（不会假红），但若将来改成「先 Destroy、延后重建、不清引用」即会假红。
        /// 本探针**只**能检出「canvas 存活但某子树字段被销毁」；**整体销毁（canvasGo 也没了）结构性不可检**——
        /// 那时 present=0，absent 仍为 none，只能靠 present=0 + census found=0 间接判。</summary>
        public bool ProbeStaleRef
        {
            get
            {
                if (!built) return false;
                // canvasGo 项诚实登记：present 门槛 = ProbeRoot != null = canvasGo != null（ResolveAbsent 要求
                // present=1）⇒ canvasGo 被销毁时 present=0、absent 门先挡住 ⇒ 该项结构性不可观测（保留无害），
                // 仅当未来放宽 present 门槛才生效。
                return IsDestroyedButNotNull(canvasGo)
                    || IsDestroyedButNotNull(skillBarRoot) || IsDestroyedButNotNull(xpBarRoot)
                    || IsDestroyedButNotNull(gridRoot)     || IsDestroyedButNotNull(quickbar)
                    || IsDestroyedButNotNull(channelCounter) || IsDestroyedButNotNull(absorbBarRoot)
                    || IsDestroyedButNotNull(awakenHint)   || IsDestroyedButNotNull(soulActivateBadgeBg);
            }
        }

        // Unity 伪 null 判据（同 CraftingTabHost 私有先例，不同类各一份）：ReferenceEquals 为假、== null 为真 ⇒ 已被销毁。
        private static bool IsDestroyedButNotNull(UnityEngine.Object target)
        {
            return !ReferenceEquals(target, null) && target == null;
        }

        /// <summary>hud.slot{i} 判据附加原始字段：冷却遮罩 Image（高度 = CD 折算占比），1 基；越界 → null。</summary>
        public Image ProbeSlotCooldownFill(int slot) { return ItemAt(slotCdFill, slot); }

        /// <summary>hud.slot{i} 判据附加原始字段：槽号文本，1 基；越界 → null。</summary>
        public Text ProbeSlotNumberText(int slot) { return ItemAt(slotNum, slot); }

        /// <summary>hud.status 判据附加原始字段：状态格池总数（含回收的未激活格）。</summary>
        public int ProbeStatusWidgetTotal { get { return gridWidgets.Count; } }

        /// <summary>hud.status 判据附加原始字段：当前激活状态格数（逐格读 activeSelf，不扫树）。</summary>
        public int ProbeStatusWidgetActive
        {
            get
            {
                int n = 0;
                for (int i = 0; i < gridWidgets.Count; i++)
                {
                    var w = gridWidgets[i];
                    if (w != null && w.Root != null && w.Root.gameObject.activeSelf) n++;
                }
                return n;
            }
        }

        // ---- 条件隐藏原始证据（规格 §3.3-2 绑定表；宿主只读取值，判 ok/bad 归 Core ResolveVerdict） ----

        /// <summary>§3.3-2 证据：背包隐藏原始输入（SetInventoryMode 的当前值）。</summary>
        public bool ProbeInventoryMode { get { return inventoryMode; } }

        /// <summary>§3.3-2 证据：本地玩家存活（与 RefreshAwakenHint 内的 alive 同一读取点）。</summary>
        public bool ProbeLocalPlayerAlive { get { return Player.m_localPlayer != null && !Player.m_localPlayer.IsDead(); } }

        /// <summary>hud.hint 条件隐藏证据（§3.3-2）：**同一 Core 函数** HudViewModel.ComputeUnawakenedHintVisible
        /// 的原始返回值。awakened 由调用侧传 SoulState 当前真值（宿主不缓存 soul，避免第二份快照）。
        /// 禁绑 AwakenPanel.ProbeViewName：未建返回 "none" 会把未觉醒误判成已觉醒，且漏 alive 因子（R2-MAJ-2 已废）。</summary>
        public bool ProbeUnawakenedHintVisible(bool awakened)
        {
            return HudViewModel.ComputeUnawakenedHintVisible(awakened, ProbeLocalPlayerAlive);
        }

        /// <summary>§3.3-2 证据：引导进行中（与 RefreshChannelCounter 同源的只读查询）。</summary>
        public bool ProbeChannelActive
        {
            get { return SkillProjectiles.TryGetChannelProgress(out _, out _, out _, out _, out _); }
        }

        /// <summary>§3.3-2 证据：吸收进行中（与 RefreshAbsorbBar 同源的两条只读查询）。</summary>
        public bool ProbeAbsorbActive
        {
            get
            {
                if (DouluoPlugin.TryGetAbsorbBar(out _, out _, out _, out _, out _)) return true;
                return SoulRing.TryGetShockHud(out _, out _, out _, out _);
            }
        }

        /// <summary>1 基下标取数组原始项（越界 / 未建 → null；数组里那一项原样返回，不做伪 null 归一）。</summary>
        private static T ItemAt<T>(T[] items, int slot) where T : class
        {
            if (items == null || slot < 1 || slot > items.Length) return null;
            return items[slot - 1];
        }

        public bool IsVisible
        {
            get { return built && visible; }
        }

        public void SetVisible(bool value)
        {
            if (!built || canvasGo == null) return;
            if (visible == value) return;
            visible = value;
            canvasGo.SetActive(value);
            if (spiritBarRoot != null) spiritBarRoot.SetActive(false);
        }

        // ---------- 每帧数据刷新 ----------

        public void Refresh(SoulState soul)
        {
            if (!built || soul == null) return;
            try
            {
                EnsureSpiritBar();
                ApplyHudTransform();
                RefreshSpirit(soul);
                RefreshInfo(soul);
                RefreshSkills(soul);
                RefreshBadges(soul);
                RefreshStatusGrid(soul);
                RefreshAwakenHint(soul);
                RefreshChannelCounter();
                RefreshAbsorbBar();
                if (quickbar != null) quickbar.Refresh(); // M6-11 六格并回统一 0.15s 闸门，不自轮询
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("HUD refresh failed: " + e.Message);
            }
        }

        // ---------- 准星下方极简引导计数（工单 03：核心计数，严禁按键指引字样） ----------

        private void RefreshChannelCounter()
        {
            if (channelCounter == null) return;
            if (inventoryMode || Player.m_localPlayer == null)
            {
                if (channelCounter.gameObject.activeSelf) channelCounter.gameObject.SetActive(false);
                return;
            }

            string name;
            int count, maxCount;
            float elapsed, maxDuration;
            if (!SkillProjectiles.TryGetChannelProgress(out name, out count, out maxCount, out elapsed, out maxDuration))
            {
                if (channelCounter.gameObject.activeSelf) channelCounter.gameObject.SetActive(false);
                return;
            }

            var view = HudViewModel.FormatChannelCounter(name, count, maxCount, elapsed, maxDuration);
            if (view.Text.Length == 0)
            {
                if (channelCounter.gameObject.activeSelf) channelCounter.gameObject.SetActive(false);
                return;
            }
            channelCounter.text = view.Text;
            if (!channelCounter.gameObject.activeSelf) channelCounter.gameObject.SetActive(true);
        }

        // ---------- 屏幕中下吸收读条（工单 03：本地状态机优先，命令震荡会话回退） ----------

        private void RefreshAbsorbBar()
        {
            if (absorbBarRoot == null || absorbFill == null || absorbLabel == null) return;

            float elapsed, maxDuration;
            int round, totalRounds;
            bool isShock;
            bool active = DouluoPlugin.TryGetAbsorbBar(out elapsed, out maxDuration, out round, out totalRounds, out isShock);
            if (!active)
            {
                // 控制台 dd_absorbring ground 触发的震荡：读条与本地吸收完全同源同步
                active = SoulRing.TryGetShockHud(out elapsed, out maxDuration, out round, out totalRounds);
                isShock = true;
            }

            if (!active || elapsed < 0f || maxDuration <= 0f)
            {
                if (absorbBarRoot.gameObject.activeSelf) absorbBarRoot.gameObject.SetActive(false);
                if (absorbLabel.gameObject.activeSelf) absorbLabel.gameObject.SetActive(false);
                absorbShockMode = false;
                return;
            }

            float frac = Mathf.Clamp01(elapsed / maxDuration);
            absorbShockMode = isShock;
            absorbFill.rectTransform.sizeDelta = new Vector2(AbsorbBarW * frac, AbsorbBarH);
            absorbFill.color = isShock
                ? DdUiKit.K(new Color(0.55f, 0.10f, 0.10f, 0.95f))
                : DdUiKit.K(new Color(0.98f, 0.84f, 0.30f, 0.95f));
            absorbLabel.text = HudViewModel.FormatAbsorbBarLabel(isShock, round, totalRounds, elapsed, maxDuration);

            if (!absorbBarRoot.gameObject.activeSelf) absorbBarRoot.gameObject.SetActive(true);
            if (!absorbLabel.gameObject.activeSelf) absorbLabel.gameObject.SetActive(true);
        }

        // 震荡态暗红脉冲闪烁：每帧按 Time.time 正弦变色（0.15s 数据刷新之外仍平滑）
        void Update()
        {
            if (!built || !visible || absorbFill == null || !absorbShockMode) return;
            if (absorbBarRoot == null || !absorbBarRoot.gameObject.activeSelf) return;
            float pulse = 0.5f + 0.5f * Mathf.Sin(Time.time * 8f);
            absorbFill.color = DdUiKit.K(new Color(0.35f + 0.45f * pulse, 0.08f, 0.10f, 0.95f));
            if (absorbLabel != null && absorbLabel.gameObject.activeSelf)
            {
                absorbLabel.color = DdUiKit.K(new Color(1f, 0.30f + 0.35f * pulse, 0.28f, 1f));
            }
        }

        // 魂力条：和原版体力条一样，默认只在「魂力不满（正在消耗）」时显示，回满后 1.5s 隐藏；
        // [战斗界面] 魂力条常驻 = true 时改为常驻
        private float s_spiritShowUntil;
        private void RefreshSpirit(SoulState soul)
        {
            if (spiritBarRoot == null || spiritFillRect == null) return;
            float max = Mathf.Max(1f, soul.SpiritMax);
            float pct = Mathf.Clamp01(soul.Spirit / max);
            bool alwaysShow = DouluoPlugin.CfgSpiritBarAlwaysShow != null && DouluoPlugin.CfgSpiritBarAlwaysShow.Value;
            if (soul.Spirit < max - HudViewModel.SpiritBarRefillThreshold)
                s_spiritShowUntil = Time.time + HudViewModel.SpiritBarHideAfterRefillSeconds;
            bool show = visible && HudViewModel.ComputeSpiritBarShow(alwaysShow, soul.IsAwakened, soul.Spirit, max, s_spiritShowUntil, Time.time);
            if (spiritBarRoot.activeSelf != show) spiritBarRoot.SetActive(show);
            if (!show) return;
            spiritFillRect.sizeDelta = new Vector2(SpiritBarW * pct, SpiritBarH);
            if (spiritValueText != null) spiritValueText.text = Mathf.RoundToInt(soul.Spirit).ToString();
            UpdateSpiritBarPos();
        }

        private void RefreshInfo(SoulState soul)
        {
            // HUD 不再显示左下角属性块，只更新技能栏下方的经验条（左端等级 + 条内数值百分比）
            try
            {
                float need = SoulState.Need(soul.Level);
                bool maxLevel = soul.Level >= soul.LevelCap;
                float frac = maxLevel ? 1f : (need > 0f ? Mathf.Clamp01(soul.Exp / need) : 0f);
                // M8-17 G1：经验条宽度每帧跟随活动 MaxSlots（联机同步 shrink 后轨道与技能栏同步缩短，
                // 满经验填满整轨，而不是旧 418px 轨道的 66%；grow 反向拉长）。
                if (xpBarRoot != null) xpBarRoot.sizeDelta = new Vector2(XpBarWidth, XpBarH);
                if (xpTrack != null) xpTrack.sizeDelta = new Vector2(XpBarWidth, XpBarH);
                if (xpFill != null) xpFill.sizeDelta = new Vector2(XpBarWidth * frac, XpBarH);
                if (xpLevel != null) xpLevel.text = L.T("hud_level") + soul.Level.ToString(CultureInfo.InvariantCulture);
                if (xpText != null)
                {
                    if (maxLevel)
                    {
                        // 满级：条填满 + 条内只显满级字样（内联字面量，不新增本地化键 ⇒ 不碰 522 键计数锁）
                        xpText.text = L.UseEnglish ? "MAX" : "已满级";
                    }
                    else
                    {
                        int pct = Mathf.RoundToInt(frac * 100f);
                        xpText.text = string.Format(CultureInfo.InvariantCulture, "{0:0}/{1:0} {2:0}%", soul.Exp, need, pct);
                    }
                }
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("HUD RefreshInfo failed: " + e.Message);
            }
        }

        // ---------- U 徽章（实时读 [Controls] 缩写） ----------

        private void RefreshBadges(SoulState soul)
        {
            if (soulActivateBadge == null) return;
            var player = Player.m_localPlayer;

            bool soulActive = player != null && SkillSystem.IsSoulActive(soul, player);
            var u = HudViewModel.ComputeSoulActivateBadge(
                soul.IsAwakened, soulActive,
                ShortcutInput.Label(DouluoPlugin.CfgSoulActivateKey));
            switch (u.State)
            {
                case SoulActivateBadgeState.Active:
                    soulActivateBadgeBg.color = DdUiKit.K(new Color(0.52f, 0.42f, 0.16f, 0.95f));
                    soulActivateBadge.color = DdUiKit.K(new Color(1f, 0.9f, 0.6f, 1f));
                    soulActivateBadge.text = u.KeyLabel;
                    break;
                case SoulActivateBadgeState.Inactive:
                    soulActivateBadgeBg.color = DdUiKit.K(new Color(0.20f, 0.27f, 0.36f, 0.92f));
                    soulActivateBadge.color = DdUiKit.K(new Color(0.62f, 0.78f, 1f, 1f));
                    soulActivateBadge.text = u.KeyLabel;
                    break;
                default: // 未觉醒
                    soulActivateBadgeBg.color = DdUiKit.K(new Color(0.16f, 0.17f, 0.19f, 0.90f));
                    soulActivateBadge.color = DdUiKit.K(new Color(0.52f, 0.52f, 0.54f, 1f));
                    soulActivateBadge.text = u.KeyLabel;
                    break;
            }
        }

        // ---------- 状态图标方格阵（StatusLedger 驱动，程序化几何图标） ----------

        private sealed class GridCellWidget
        {
            public RectTransform Root;
            public Image Border;
            public Image Inner;     // 2026-12-16：格内衬底色（按 BorderKind 设，spec §2）
            public Image Arrow;     // 2026-12-16：右上角方向箭头（↑ 增益 / ↓ 减益；TrueBody·DeathSeal 隐藏）
            public Image Icon;
            public Text Seconds;
            public Text Label;
        }

        private GridCellWidget CreateGridCell()
        {
            float cell = StatusGridFormatter.CellSize;
            float labelH = StatusGridFormatter.LabelHeight;

            var root = DdUiKit.NewRect(gridRoot, "cell", Vector2.zero, new Vector2(1f, 0f));
            root.sizeDelta = new Vector2(cell, cell + labelH);

            var border = DdUiKit.NewImage(root, "border", new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(0f, labelH), new Vector2(cell, cell), Color.white, DdUiKit.RoundSprite(3f), Image.Type.Sliced, false);
            // 2026-12-16：inner（格内衬底色）随 BorderKind 换色 ⇒ 必须留引用给 RefreshStatusGrid（默认深灰初值不变）
            var inner = DdUiKit.NewImage(root, "inner", new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(2f, labelH + 2f), new Vector2(cell - 4f, cell - 4f), new Color(0.06f, 0.07f, 0.08f, 0.92f), DdUiKit.RoundSprite(2f), Image.Type.Sliced, false);

            // 三个子节点统一以「底边水平居中」为原点（anchor (0.5, 0)）：icon 与 seconds 落在 labelH..labelH+cell
            // 格框内，label 严格落在底部 0..labelH 标签带内（旧 anchor (0.5,0.5) 以总高 (cell+labelH) 中点为原点，
            // 导致 y 坐标整体上飘溢出格顶、label 跑进格内）
            var icon = DdUiKit.NewImage(root, "icon", new Vector2(0.5f, 0f), new Vector2(0.5f, 0.5f), new Vector2(0f, labelH + cell * 0.64f), new Vector2(cell - 12f, cell - 12f), Color.white, null, Image.Type.Simple, false);

            // 倒计时秒数：水平居中回单元格框内
            var seconds = DdUiKit.NewText(root, "sec", new Vector2(0.5f, 0f), new Vector2(0.5f, 0.5f), new Vector2(0f, labelH + cell * 0.24f), new Vector2(cell, 11f), 9, Color.white, TextAnchor.MiddleCenter, HorizontalWrapMode.Overflow, VerticalWrapMode.Overflow, false);
            DdUiKit.AddOutline(seconds, 0.8f);

            // 2026-12-16：右上角方向箭头（挂 root 右上角 anchor (1,1)，内缩 8px 居中）。三角 sprite 程序化生成，
            // 显隐与颜色由 RefreshStatusGrid 按 c.Border 决定（Buff* ↑ 亮绿 / Debuff* ↓ 亮红 / TrueBody·DeathSeal 隐藏）。
            var arrow = DdUiKit.NewImage(root, "arrow", new Vector2(1f, 1f), new Vector2(0.5f, 0.5f), new Vector2(-8f, -8f), new Vector2(12f, 12f), Color.white, null, Image.Type.Simple, false);
            arrow.gameObject.SetActive(false);

            // 格下短标签：底边原点下 labelH*0.5 即严格位于 0..labelH 标签带（≤5 字符标签，Overflow 不换行）
            var label = DdUiKit.NewText(root, "tag", new Vector2(0.5f, 0f), new Vector2(0.5f, 0.5f), new Vector2(0f, labelH * 0.5f), new Vector2(cell + 2f, labelH), 8, new Color(0.92f, 0.9f, 0.82f, 1f), TextAnchor.MiddleCenter, HorizontalWrapMode.Overflow, VerticalWrapMode.Overflow, false);
            DdUiKit.AddOutline(label, 0.75f);

            return new GridCellWidget { Root = root, Border = border, Inner = inner, Arrow = arrow, Icon = icon, Seconds = seconds, Label = label };
        }

        private static Color GridBorderColor(GridBorderKind kind)
        {
            switch (kind)
            {
                case GridBorderKind.BuffGold: return new Color(0.96f, 0.80f, 0.35f, 0.95f);
                case GridBorderKind.BuffGreen: return new Color(0.40f, 0.88f, 0.45f, 0.95f);
                case GridBorderKind.DebuffRed: return new Color(0.96f, 0.30f, 0.25f, 0.95f);
                case GridBorderKind.DebuffPurple: return new Color(0.72f, 0.42f, 0.96f, 0.95f);
                case GridBorderKind.TrueBody: return new Color(0.35f, 0.60f, 1f, 0.95f);    // r30：真身 → 蓝
                default: return new Color(0.95f, 0.95f, 0.95f, 0.95f); // DeathSeal → 纯白
            }
        }

        /// <summary>
        /// 2026-12-16（spec §2）：状态格内衬底色 —— 增益深墨绿 / 减益深暗红 / 控制类减益深紫 / 真身深蓝；
        /// 护印(DeathSeal)与未登记沿用原默认深灰（与 CreateGridCell 的 inner 初值同值），调用方统一过 DdUiKit.K。
        /// </summary>
        private static Color GridCellBackdrop(GridBorderKind kind)
        {
            switch (kind)
            {
                case GridBorderKind.BuffGreen:
                case GridBorderKind.BuffGold: return new Color32(18, 64, 40, 235);     // 深墨绿：增益（限时 / 永久）
                case GridBorderKind.DebuffRed: return new Color32(78, 20, 20, 235);    // 深暗红：普通减益
                case GridBorderKind.DebuffPurple: return new Color32(52, 24, 72, 235); // 深紫：控制类减益
                case GridBorderKind.TrueBody: return new Color32(24, 44, 84, 235);     // 深蓝：真身聚合
                default: return new Color(0.06f, 0.07f, 0.08f, 0.92f);                 // DeathSeal / 未登记：沿用现默认深灰
            }
        }

        /// <summary>
        /// r32：图标主色改为查 <see cref="IconRegistry.TintOf"/>（单一真源）；未登记形状回白色。
        /// 【新增形状】只需在 IconRegistry.KindTints 加一行，这里不用动。
        /// </summary>
        private static Color GridIconTint(GridIconKind kind)
        {
            uint rgba = IconRegistry.TintOf(kind);
            return new Color(
                ((rgba >> 24) & 0xFF) / 255f,
                ((rgba >> 16) & 0xFF) / 255f,
                ((rgba >> 8) & 0xFF) / 255f,
                (rgba & 0xFF) / 255f);
        }

        private void RefreshStatusGrid(SoulState soul)
        {
            if (gridRoot == null) return;
            var cells = StatusGridFormatter.Format(soul.Ledger.GetHudEntries(Time.time));
            // 虚弱特殊机制图标（独立于账本条目，使毒虫/飞行/特殊 HUD 可见；图标灰=IconDim 口径）
            StatusGridFormatter.AppendMechanicCells(cells, TrueBodyWeakness.ActiveMechanic, TrueBodyWeakness.RemainingSeconds);
            AppendStatusEffectCellsFromPlayer(cells);   // r31：自定义 SE（SE_Dd*）动态入格
            while (gridWidgets.Count < cells.Count) gridWidgets.Add(CreateGridCell());
            for (int i = 0; i < gridWidgets.Count; i++)
            {
                var w = gridWidgets[i];
                bool active = i < cells.Count;
                if (w.Root != null && w.Root.gameObject.activeSelf != active) w.Root.gameObject.SetActive(active);
                if (!active) continue;
                var c = cells[i];
                w.Root.anchoredPosition = new Vector2(c.LocalX, c.LocalY);
                w.Border.color = DdUiKit.K(GridBorderColor(c.Border));
                // 2026-12-16：永久增益（BuffGold）金框加粗 —— 边框外扩 1px（尺寸 +2，位置各让 1px）
                float goldInflate = c.Border == GridBorderKind.BuffGold ? 2f : 0f;
                w.Border.rectTransform.anchoredPosition = new Vector2(-goldInflate * 0.5f, StatusGridFormatter.LabelHeight - goldInflate * 0.5f);
                w.Border.rectTransform.sizeDelta = new Vector2(StatusGridFormatter.CellSize + goldInflate, StatusGridFormatter.CellSize + goldInflate);
                // 2026-12-16：格内衬底色按 BorderKind（spec §2）
                w.Inner.color = DdUiKit.K(GridCellBackdrop(c.Border));
                // 2026-12-16：方向箭头 Buff* → ↑ 亮绿(160,245,175) / Debuff* → ↓ 亮红(255,150,140) / TrueBody·DeathSeal → 隐藏
                bool arrowUp = c.Border == GridBorderKind.BuffGreen || c.Border == GridBorderKind.BuffGold;
                bool showArrow = arrowUp || c.Border == GridBorderKind.DebuffRed || c.Border == GridBorderKind.DebuffPurple;
                if (w.Arrow.gameObject.activeSelf != showArrow) w.Arrow.gameObject.SetActive(showArrow);
                if (showArrow)
                {
                    w.Arrow.sprite = GridIconPainter.ArrowSprite(arrowUp);
                    w.Arrow.color = DdUiKit.K(arrowUp ? new Color32(160, 245, 175, 255) : new Color32(255, 150, 140, 255));
                }
                // 2026-12-16：图标优先播 PNG 白剪影（统一白，不再按属性 tint、不应用 IconDim）；
                // PNG 缺失/无键 ⇒ 回退旧程序化 GridIconPainter 形状 + 旧 tint（IconDim 压暗只在旧回退路径生效）
                Sprite pngSprite = string.IsNullOrEmpty(c.PngKey) ? null : ProcAssets.Resolve(c.PngKey, null);
                if (pngSprite != null)
                {
                    w.Icon.sprite = pngSprite;
                    w.Icon.color = Color.white;
                }
                else
                {
                    w.Icon.sprite = GridIconPainter.SpriteFor(c.Icon);
                    // r30：图标按语义上色（剪影仍是白色纹理，颜色在这里乘）；IconDim 时保色相压暗
                    Color tint = GridIconTint(c.Icon);
                    w.Icon.color = c.IconDim ? new Color(tint.r * 0.55f, tint.g * 0.55f, tint.b * 0.55f, 0.85f) : tint;
                }
                w.Seconds.text = c.SecondsText;
                w.Label.text = c.Label;
            }
        }

        /// <summary>SE 剩余时间读取失败只警告一次的闩（HUD 每帧扫描，防刷屏）。</summary>
        private static bool s_seRemainReadWarned;

        /// <summary>r31：扫描玩家身上生效的 SE，白名单过滤后追加成状态格（原版 Rested/Wet 等自动丢弃）。</summary>
        private static void AppendStatusEffectCellsFromPlayer(List<StatusGridCell> cells)
        {
            try
            {
                var p = Player.m_localPlayer;
                if (p == null || p.IsDead()) return;
                var sem = p.GetSEMan();
                if (sem == null) return;
                var list = sem.GetStatusEffects();
                if (list == null || list.Count == 0) return;
                var input = new List<StatusGridFormatter.StatusEffectHudInput>();
                for (int i = 0; i < list.Count; i++)
                {
                    var se = list[i];
                    if (se == null) continue;
                    // 白名单匹配必须用 prefab 名 se.name（SE_Dd*）；m_name 是本地化显示名（"加速"/"减速"）。
                    // 早先误用 m_name ⇒ 一条都匹配不上（r31 端内实测）。
                    string nm = !string.IsNullOrEmpty(se.name) ? se.name : se.m_name;
                    GridIconKind icon; GridBorderKind border; string label;
                    if (!StatusGridFormatter.TryMapStatusEffect(nm, out icon, out border, out label)) continue;   // 白名单外直接跳过
                    float remain = 0f;
                    try { remain = se.GetRemaningTime(); }
                    catch (Exception e)
                    {
                        remain = 0f;
                        if (!s_seRemainReadWarned)
                        {
                            s_seRemainReadWarned = true;
                            DouluoPlugin.Log.LogWarning("[HUD] SE 剩余时间读取失败 (" + nm + "): " + e.Message);
                        }
                    }
                    if (remain <= 0f || float.IsNaN(remain) || float.IsInfinity(remain)) remain = 0f;
                    input.Add(new StatusGridFormatter.StatusEffectHudInput { Name = nm, RemainingSeconds = remain });
                }
                StatusGridFormatter.AppendStatusEffectCells(cells, input);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[HUD] status effect scan failed: " + e.Message);
            }
        }

        private void RefreshAwakenHint(SoulState soul)
        {
            if (awakenHint == null) return;
            bool alive = Player.m_localPlayer != null && !Player.m_localPlayer.IsDead();
            bool show = HudViewModel.ComputeUnawakenedHintVisible(soul.IsAwakened, alive);
            if (awakenHint.gameObject.activeSelf != show) awakenHint.gameObject.SetActive(show);
        }

        // ---------- 程序化几何图标绘制（纯 Texture2D，零外部资源） ----------

        private static class GridIconPainter
        {
            private const int TexSize = 32;
            private static readonly Dictionary<GridIconKind, Sprite> s_sprites = new Dictionary<GridIconKind, Sprite>();
            private static readonly Dictionary<GridIconKind, Texture2D> s_textures = new Dictionary<GridIconKind, Texture2D>();

            public static Sprite SpriteFor(GridIconKind kind)
            {
                Sprite s;
                if (s_sprites.TryGetValue(kind, out s)) return s;
                Texture2D tex = Paint(kind);
                s = Sprite.Create(tex, new Rect(0f, 0f, TexSize, TexSize), new Vector2(0.5f, 0.5f));
                s_sprites[kind] = s;
                s_textures[kind] = tex;
                return s;
            }

            private const int ArrowTexSize = 16;
            private static readonly Sprite[] s_arrowSprites = new Sprite[2];
            private static readonly Texture2D[] s_arrowTextures = new Texture2D[2];

            /// <summary>
            /// 2026-12-16：状态格右上角方向箭头 sprite（up=true ↑ 增益 / false ↓ 减益）。
            /// 白色三角 + 短杆；颜色由 Image.color 乘（规格：↑ 亮绿(160,245,175) / ↓ 亮红(255,150,140)）。
            /// </summary>
            public static Sprite ArrowSprite(bool up)
            {
                int idx = up ? 0 : 1;
                if (s_arrowSprites[idx] != null) return s_arrowSprites[idx];
                Texture2D tex = PaintArrow(up);
                Sprite s = Sprite.Create(tex, new Rect(0f, 0f, ArrowTexSize, ArrowTexSize), new Vector2(0.5f, 0.5f));
                s_arrowSprites[idx] = s;
                s_arrowTextures[idx] = tex;
                return s;
            }

            public static void DestroyAll()
            {
                foreach (var tex in s_textures.Values)
                {
                    if (tex != null) UnityEngine.Object.Destroy(tex);
                }
                s_textures.Clear();
                s_sprites.Clear();
                for (int i = 0; i < s_arrowTextures.Length; i++)
                {
                    if (s_arrowTextures[i] != null) UnityEngine.Object.Destroy(s_arrowTextures[i]);
                    s_arrowTextures[i] = null;
                    s_arrowSprites[i] = null;
                }
            }

            private static Texture2D PaintArrow(bool up)
            {
                var tex = new Texture2D(ArrowTexSize, ArrowTexSize, TextureFormat.RGBA32, false);
                tex.filterMode = FilterMode.Bilinear;
                tex.wrapMode = TextureWrapMode.Clamp;
                var buf = new Color32[ArrowTexSize * ArrowTexSize];
                for (int y = 0; y < ArrowTexSize; y++)
                {
                    for (int x = 0; x < ArrowTexSize; x++)
                    {
                        // 2×2 子采样抗锯齿（与 Paint 同口径）
                        int hits = 0;
                        hits += HitArrow(up, (x + 0.25f) / ArrowTexSize, (y + 0.25f) / ArrowTexSize) ? 1 : 0;
                        hits += HitArrow(up, (x + 0.75f) / ArrowTexSize, (y + 0.25f) / ArrowTexSize) ? 1 : 0;
                        hits += HitArrow(up, (x + 0.25f) / ArrowTexSize, (y + 0.75f) / ArrowTexSize) ? 1 : 0;
                        hits += HitArrow(up, (x + 0.75f) / ArrowTexSize, (y + 0.75f) / ArrowTexSize) ? 1 : 0;
                        buf[y * ArrowTexSize + x] = new Color32(255, 255, 255, (byte)(hits * 64));
                    }
                }
                tex.SetPixels32(buf);
                tex.Apply(false, true);
                return tex;
            }

            /// <summary>箭头命中形：朝上 = 头部三角 + 短杆；朝下 = 垂直镜像（v → 1 - v）。</summary>
            private static bool HitArrow(bool up, float u, float v)
            {
                if (!up) v = 1f - v;
                if (InPoly(u, v, P(0.5f, 0.96f), P(0.06f, 0.50f), P(0.94f, 0.50f))) return true;
                return u >= 0.40f && u <= 0.60f && v >= 0.04f && v <= 0.56f;
            }

            private static Texture2D Paint(GridIconKind kind)
            {
                var tex = new Texture2D(TexSize, TexSize, TextureFormat.RGBA32, false);
                tex.filterMode = FilterMode.Bilinear;
                tex.wrapMode = TextureWrapMode.Clamp;
                var buf = new Color32[TexSize * TexSize];
                for (int y = 0; y < TexSize; y++)
                {
                    for (int x = 0; x < TexSize; x++)
                    {
                        // 2×2 子采样抗锯齿
                        int hits = 0;
                        hits += Hit(kind, (x + 0.25f) / TexSize, (y + 0.25f) / TexSize) ? 1 : 0;
                        hits += Hit(kind, (x + 0.75f) / TexSize, (y + 0.25f) / TexSize) ? 1 : 0;
                        hits += Hit(kind, (x + 0.25f) / TexSize, (y + 0.75f) / TexSize) ? 1 : 0;
                        hits += Hit(kind, (x + 0.75f) / TexSize, (y + 0.75f) / TexSize) ? 1 : 0;
                        buf[y * TexSize + x] = new Color32(255, 255, 255, (byte)(hits * 64));
                    }
                }
                tex.SetPixels32(buf);
                tex.Apply(false, true);
                return tex;
            }

            private static bool Hit(GridIconKind kind, float u, float v)
            {
                switch (kind)
                {
                    case GridIconKind.Sword:
                        if (DistSeg(u, v, 0.20f, 0.84f, 0.82f, 0.18f) <= 0.06f) return true;
                        if (DistSeg(u, v, 0.12f, 0.68f, 0.40f, 0.95f) <= 0.055f) return true;
                        return Dist(u, v, 0.20f, 0.84f) <= 0.08f;
                    case GridIconKind.Shield:
                        {
                            bool top = Dist(u, v, 0.5f, 0.45f) <= 0.33f;
                            bool tri = InPoly(u, v, P(0.19f, 0.42f), P(0.81f, 0.42f), P(0.5f, 0.84f));
                            if (!top && !tri) return false;
                            return Dist(u, v, 0.5f, 0.52f) > 0.15f; // 内挖空成盾形边框
                        }
                    case GridIconKind.Flame:
                        if (Dist(u, v, 0.5f, 0.60f) <= 0.17f) return true;
                        return InPoly(u, v, P(0.5f, 0.86f), P(0.36f, 0.28f), P(0.64f, 0.28f));
                    case GridIconKind.Frost:
                        for (int k = 0; k < 3; k++)
                        {
                            float ang = k * Mathf.PI / 3f;
                            float dx = Mathf.Cos(ang), dy = Mathf.Sin(ang);
                            float t = Mathf.Clamp((u - 0.5f) * dx + (v - 0.5f) * dy, -0.34f, 0.34f);
                            if (Dist(u, v, 0.5f + dx * t, 0.5f + dy * t) <= 0.035f) return true;
                            for (int s = -1; s <= 1; s += 2)
                            {
                                float bx = 0.5f + dx * 0.32f, by = 0.5f + dy * 0.32f;
                                if (DistSeg(u, v, bx, by, bx + dx * 0.10f + dy * 0.09f * s, by + dy * 0.10f - dx * 0.09f * s) <= 0.028f) return true;
                            }
                        }
                        return false;
                    case GridIconKind.Heart:
                        if (Dist(u, v, 0.38f, 0.62f) <= 0.16f) return true;
                        if (Dist(u, v, 0.62f, 0.62f) <= 0.16f) return true;
                        return InPoly(u, v, P(0.26f, 0.55f), P(0.74f, 0.55f), P(0.5f, 0.18f));
                    case GridIconKind.Clock:
                        {
                            float d = Dist(u, v, 0.5f, 0.5f);
                            if (d <= 0.40f && d >= 0.27f) return true;
                            if (DistSeg(u, v, 0.5f, 0.5f, 0.5f, 0.72f) <= 0.032f) return true;
                            return DistSeg(u, v, 0.5f, 0.5f, 0.68f, 0.55f) <= 0.032f;
                        }
                    case GridIconKind.Link:
                        {
                            float d0 = Dist(u, v, 0.36f, 0.5f);
                            float d1 = Dist(u, v, 0.64f, 0.5f);
                            return (d0 <= 0.26f && d0 >= 0.14f) || (d1 <= 0.26f && d1 >= 0.14f);
                        }
                    case GridIconKind.Seal:
                        {
                            float dx = Mathf.Max(Mathf.Abs(u - 0.5f) - 0.20f, 0f);
                            float dy = Mathf.Max(Mathf.Abs(v - 0.5f) - 0.20f, 0f);
                            float frame = Mathf.Sqrt(dx * dx + dy * dy);
                            bool outer = Mathf.Abs(u - 0.5f) <= 0.34f && Mathf.Abs(v - 0.5f) <= 0.34f;
                            bool inner = Mathf.Abs(u - 0.5f) <= 0.20f && Mathf.Abs(v - 0.5f) <= 0.20f;
                            if (outer && !inner) return true;
                            return Dist(u, v, 0.5f, 0.5f) <= 0.07f;
                        }
                    case GridIconKind.Bolt:
                        return InPoly(u, v, P(0.60f, 0.10f), P(0.28f, 0.54f), P(0.46f, 0.54f), P(0.38f, 0.90f), P(0.72f, 0.44f), P(0.52f, 0.44f));
                    case GridIconKind.Skull:
                        {
                            bool head = Dist(u, v, 0.5f, 0.50f) <= 0.27f;
                            bool jaw = u >= 0.34f && u <= 0.66f && v >= 0.60f && v <= 0.80f;
                            if (!head && !jaw) return false;
                            if (Dist(u, v, 0.40f, 0.46f) <= 0.065f) return false; // 眼眶挖空
                            return Dist(u, v, 0.60f, 0.46f) > 0.065f;
                        }
                    // ---------- r30：18 类语义图标（白色剪影，颜色由 GridIconTint 乘） ----------
                    case GridIconKind.Dmg:
                        if (DistSeg(u, v, 0.22f, 0.82f, 0.80f, 0.20f) <= 0.055f) return true;
                        if (DistSeg(u, v, 0.16f, 0.66f, 0.40f, 0.92f) <= 0.05f) return true;
                        return Dist(u, v, 0.22f, 0.82f) <= 0.075f;
                    case GridIconKind.Crit:
                        return InPoly(u, v, BurstPoly(8, 0.46f, 0.17f));
                    case GridIconKind.CritDmg:
                        // r31：星形缩小并移到左上，短刃收到 45° 右下角，二者不再重叠
                        if (InPoly(u, v, BurstPoly(8, 0.26f, 0.11f, 0.40f, 0.60f))) return true;
                        return DistSeg(u, v, 0.58f, 0.42f, 0.84f, 0.16f) <= 0.042f;
                    case GridIconKind.AtkSpeed:
                        return InPoly(u, v, P(0.40f, 0.08f), P(0.18f, 0.50f), P(0.32f, 0.50f), P(0.26f, 0.92f), P(0.48f, 0.44f), P(0.34f, 0.44f))
                            || InPoly(u, v, P(0.76f, 0.08f), P(0.54f, 0.50f), P(0.68f, 0.50f), P(0.62f, 0.92f), P(0.84f, 0.44f), P(0.70f, 0.44f));
                    case GridIconKind.Armor:
                        {
                            bool top = Dist(u, v, 0.5f, 0.44f) <= 0.31f;
                            bool tri = InPoly(u, v, P(0.21f, 0.42f), P(0.79f, 0.42f), P(0.5f, 0.86f));
                            return top || tri;
                        }
                    case GridIconKind.Block:
                        {
                            bool top = Dist(u, v, 0.5f, 0.44f) <= 0.31f;
                            bool tri = InPoly(u, v, P(0.21f, 0.42f), P(0.79f, 0.42f), P(0.5f, 0.86f));
                            if (!top && !tri) return false;
                            bool inner = Dist(u, v, 0.5f, 0.46f) <= 0.19f;
                            if (!inner) return true;
                            return DistSeg(u, v, 0.5f, 0.30f, 0.5f, 0.68f) <= 0.03f || DistSeg(u, v, 0.34f, 0.46f, 0.66f, 0.46f) <= 0.03f;
                        }
                    case GridIconKind.PhysRes:
                        return InPoly(u, v, P(0.26f, 0.30f), P(0.36f, 0.44f), P(0.48f, 0.30f), P(0.62f, 0.44f), P(0.74f, 0.30f), P(0.74f, 0.56f), P(0.5f, 0.86f), P(0.26f, 0.56f));
                    case GridIconKind.ElemRes:
                        {
                            bool top = Dist(u, v, 0.5f, 0.42f) <= 0.31f;
                            bool tri = InPoly(u, v, P(0.21f, 0.40f), P(0.79f, 0.40f), P(0.5f, 0.86f));
                            bool shield = top || tri;
                            bool flame = Dist(u, v, 0.5f, 0.52f) <= 0.09f || InPoly(u, v, P(0.5f, 0.74f), P(0.41f, 0.40f), P(0.59f, 0.40f));
                            if (flame) return true;
                            if (!shield) return false;
                            return !(Dist(u, v, 0.5f, 0.46f) <= 0.20f);
                        }
                    case GridIconKind.ResAll:
                        {
                            float d = Dist(u, v, 0.5f, 0.44f);
                            bool tri = InPoly(u, v, P(0.21f, 0.42f), P(0.79f, 0.42f), P(0.5f, 0.86f));
                            if (tri) return !InPoly(u, v, P(0.32f, 0.46f), P(0.68f, 0.46f), P(0.5f, 0.74f));
                            return d <= 0.32f && d > 0.22f;
                        }
                    case GridIconKind.Move:
                        {
                            if (InPoly(u, v, P(0.22f, 0.44f), P(0.52f, 0.38f), P(0.60f, 0.58f), P(0.78f, 0.62f), P(0.80f, 0.74f), P(0.22f, 0.74f))) return true;
                            return v >= 0.20f && v <= 0.28f && u >= 0.20f && u <= 0.80f;
                        }
                    case GridIconKind.Lifesteal:
                        if (Dist(u, v, 0.5f, 0.42f) <= 0.21f) return true;
                        return InPoly(u, v, P(0.5f, 0.90f), P(0.31f, 0.44f), P(0.69f, 0.44f));
                    case GridIconKind.Cdr:
                        {
                            // r31：上下横档 + 两个三角在腰部叠 8%（0.46~0.54），22px 下能看出沙漏而不是领结
                            if (v >= 0.84f && v <= 0.92f && u >= 0.22f && u <= 0.78f) return true;
                            if (v >= 0.08f && v <= 0.16f && u >= 0.22f && u <= 0.78f) return true;
                            if (InPoly(u, v, P(0.26f, 0.84f), P(0.74f, 0.84f), P(0.5f, 0.46f))) return true;
                            return InPoly(u, v, P(0.26f, 0.16f), P(0.74f, 0.16f), P(0.5f, 0.54f));
                        }
                    case GridIconKind.SelfSpeed:
                        {
                            if (InPoly(u, v, P(0.36f, 0.44f), P(0.60f, 0.38f), P(0.66f, 0.58f), P(0.84f, 0.62f), P(0.86f, 0.74f), P(0.36f, 0.74f))) return true;
                            if (v >= 0.24f && v <= 0.31f && u >= 0.34f && u <= 0.86f) return true;
                            if (v >= 0.82f && v <= 0.88f && u >= 0.12f && u <= 0.54f) return true;
                            return v >= 0.64f && v <= 0.70f && u >= 0.08f && u <= 0.46f;
                        }
                    case GridIconKind.Slow:
                        {
                            float d = Dist(u, v, 0.5f, 0.5f);
                            if (d > 0.42f) return false;
                            float d2 = Dist(u, v, 0.56f, 0.46f);
                            bool ring1 = d >= 0.31f && d <= 0.41f;
                            bool ring2 = d2 >= 0.17f && d2 <= 0.25f;
                            bool core = Dist(u, v, 0.44f, 0.54f) <= 0.07f;
                            return ring1 || ring2 || core;
                        }
                    case GridIconKind.SwordField:
                        {
                            float d = Dist(u, v, 0.5f, 0.5f);
                            if (d <= 0.41f && d >= 0.33f) return true;
                            for (int k = 0; k < 4; k++)
                            {
                                float ang = k * Mathf.PI / 2f + Mathf.PI / 4f;
                                float dx = Mathf.Cos(ang), dy = Mathf.Sin(ang);
                                if (DistSeg(u, v, 0.5f + dx * 0.16f, 0.5f + dy * 0.16f, 0.5f + dx * 0.40f, 0.5f + dy * 0.40f) <= 0.035f) return true;
                            }
                            return Dist(u, v, 0.5f, 0.5f) <= 0.06f;
                        }
                    case GridIconKind.Debuff:
                        {
                            bool head = Dist(u, v, 0.5f, 0.50f) <= 0.27f;
                            bool jaw = u >= 0.34f && u <= 0.66f && v >= 0.62f && v <= 0.82f;
                            if (!head && !jaw) return false;
                            if (Dist(u, v, 0.40f, 0.46f) <= 0.065f) return false;
                            return Dist(u, v, 0.60f, 0.46f) > 0.065f;
                        }
                    case GridIconKind.Food:
                        {
                            if (Dist(u, v, 0.38f, 0.64f) <= 0.24f) return true;
                            if (DistSeg(u, v, 0.52f, 0.52f, 0.80f, 0.24f) <= 0.055f) return true;
                            return Dist(u, v, 0.80f, 0.24f) <= 0.09f;
                        }
                    case GridIconKind.Unknown:   // r32：未登记 buff 的兜底问号（银色）
                        {
                            // 问号上钩：圆环缺右下 + 竖颈 + 底部点
                            float d = Dist(u, v, 0.5f, 0.68f);
                            if (d <= 0.20f && d >= 0.11f && !(u > 0.55f && v < 0.60f)) return true;
                            if (DistSeg(u, v, 0.60f, 0.60f, 0.50f, 0.44f) <= 0.045f) return true;
                            if (DistSeg(u, v, 0.50f, 0.44f, 0.50f, 0.34f) <= 0.045f) return true;
                            return Dist(u, v, 0.5f, 0.24f) <= 0.055f;
                        }
                    case GridIconKind.Elixir:
                        {
                            if (u >= 0.44f && u <= 0.56f && v >= 0.66f && v <= 0.86f) return true;
                            if (u >= 0.40f && u <= 0.60f && v >= 0.86f && v <= 0.93f) return true;
                            if (InPoly(u, v, P(0.42f, 0.66f), P(0.58f, 0.66f), P(0.76f, 0.20f), P(0.24f, 0.20f))) return true;
                            return Dist(u, v, 0.5f, 0.36f) <= 0.09f;
                        }
                    default: // Star（含资源类回退）
                        return InPoly(u, v, StarPoly());
                }
            }

            private static Vector2 P(float x, float y) { return new Vector2(x, y); }

            private static float Dist(float u, float v, float cx, float cy)
            {
                float dx = u - cx, dy = v - cy;
                return Mathf.Sqrt(dx * dx + dy * dy);
            }

            private static float DistSeg(float u, float v, float x0, float y0, float x1, float y1)
            {
                float dx = x1 - x0, dy = y1 - y0;
                float len2 = dx * dx + dy * dy;
                float t = len2 > 0.00001f ? Mathf.Clamp01(((u - x0) * dx + (v - y0) * dy) / len2) : 0f;
                float px = x0 + t * dx, py = y0 + t * dy;
                return Dist(u, v, px, py);
            }

            private static bool InPoly(float u, float v, params Vector2[] poly)
            {
                bool inside = false;
                int n = poly.Length;
                for (int i = 0, j = n - 1; i < n; j = i++)
                {
                    if (((poly[i].y > v) != (poly[j].y > v)) &&
                        (u < (poly[j].x - poly[i].x) * (v - poly[i].y) / (poly[j].y - poly[i].y) + poly[i].x))
                        inside = !inside;
                }
                return inside;
            }

            /// <summary>爆炸星形（尖角内外半径可调；r30）。</summary>
            private static Vector2[] BurstPoly(int points, float outer, float inner)
            {
                return BurstPoly(points, outer, inner, 0.5f, 0.5f);
            }

            /// <summary>爆炸星形（可指定圆心；r31：暴伤要星形偏心给短刃让位）。</summary>
            private static Vector2[] BurstPoly(int points, float outer, float inner, float cx, float cy)
            {
                var pts = new Vector2[points * 2];
                for (int i = 0; i < pts.Length; i++)
                {
                    float r = (i % 2 == 0) ? outer : inner;
                    float ang = -Mathf.PI / 2f + i * Mathf.PI / points;
                    pts[i] = new Vector2(cx + r * Mathf.Cos(ang), cy + r * Mathf.Sin(ang));
                }
                return pts;
            }

            private static Vector2[] StarPoly()
            {
                var pts = new Vector2[10];
                for (int i = 0; i < 10; i++)
                {
                    float r = (i % 2 == 0) ? 0.42f : 0.17f;
                    float ang = -Mathf.PI / 2f + i * Mathf.PI / 5f;
                    pts[i] = new Vector2(0.5f + r * Mathf.Cos(ang), 0.5f + r * Mathf.Sin(ang));
                }
                return pts;
            }
        }

        // 技能槽外边框颜色：火=红、冰=蓝、雷=黄、毒=绿；被动=亮灰；无元素=金色
        private static Color SkillSlotColor(LearnedSkill s)
        {
            if (s == null || s.Type != "active") return new Color(0.86f, 0.88f, 0.92f, 1f);
            if (s.Element == "fire") return new Color(0.96f, 0.30f, 0.24f, 1f);
            if (s.Element == "frost") return new Color(0.35f, 0.66f, 1f, 1f);
            if (s.Element == "lightning") return new Color(0.99f, 0.85f, 0.25f, 1f);
            if (s.Element == "poison") return new Color(0.42f, 0.90f, 0.40f, 1f);
            return new Color(0.95f, 0.85f, 0.55f, 1f);
        }

        // ---------- 真身攻击模板（P2）· HUD 取名 --------------------------------------------------------
        // 尘端内实测：巨魔真身 HUD 三个槽写着旧映射表的「Z 震地 / B 抓取 / N 山崩」，按下去只有槽 1 有招
        // （池第 3 招 troll_throw），槽 2/3 得到「该武魂真身没有第 N 招」——HUD 显示的与实际执行是两套东西。
        // 本段把真身期 HUD 名字改读**怪物 prefab 攻击池**，与执行侧（CastTemplateAttack →
        // MonsterAttackTimingRules.SlotIndexForKey → BeastAttackRuntime）同一把尺。
        // 三重门单源在 Core（HudTrueBodyAttackSlotRules.ShowsPoolName）：回退开关 && 适用范围 && 池非空。
        // 「池非空」这第三条不能省：执行侧池空时**整魂回落旧路径**，若 HUD 还按池显示就会 6 格全空而
        // 按键其实放得出旧技能——那只是把假话换了个方向。
        private static BeastAttackPoolSet TemplateAttackPoolForHud(SoulState soul)
        {
            if (soul == null) return null;
            bool applies = MonsterAttackTemplateRules.AppliesTo(soul.SoulId);
            // 不适用（Boss / 黑名单兽 / 器 / 辅助）就**不问池**：Get 未命中缓存时会真读一遍 prefab 组件树。
            BeastAttackPoolSet pool = applies ? BeastAttackPool.Get(soul.SoulId) : null;
            int count = pool != null ? pool.Count : 0;
            if (!HudTrueBodyAttackSlotRules.ShowsPoolName(TrueBodyInput.UseTemplateAttacks, applies, count)) return null;
            return pool;
        }

        /// <summary>
        /// 真身期一格按**池招**装配：槽 N → 池下标 N+1（左键占 0、右键占 1，Core 单源推导，本处不写死 2）。
        /// 池里没这一招 ⇒ 什么都不写（SkillName 保持 "" ⇒ ComputeSlot 落 Empty），与按键时那句
        /// 「该武魂真身没有第 N 招」+ 零消耗一一对应（规格 §五：怪物有几招就几招，不补不凑）。
        /// </summary>
        private static void FillTemplateSlot(HudSkillSlotInput input, BeastAttackPoolSet pool, int slot)
        {
            if (input == null || pool == null) return;
            string name = HudTrueBodyAttackSlotRules.ResolveName(pool.Templates, slot);
            if (name == null) return;   // 招数不够 / 名字空白：留空槽，绝不借别的招名顶上
            // 怪物 prefab 真名（SourceName）先查中文短名表，命中就用 ≤4 字中文；映射不到回落原名 ——
            // 回落是**有意**的：漏翻只会退化成改造前的截断显示（如 trol），绝不出现空格/乱码/崩。
            input.SkillName = MonsterAttackCnNameRules.ToCnName(name) ?? name;
            input.Type = "active";
            input.IsLocked = false;
            input.SpiritCost = 0f;      // 池招不耗魂力（与旧怪物技同口径，拍板 2）
            input.RemainingCd = TrueBodyInput.RemainingCdSeconds(slot);
            // 分母必须与执行侧记账同源（CooldownSecondsForSlot：左键节奏 0.9s / 右键 3.0s）。
            // 禁读 TrueBodyInput.BaseCdSeconds——那是旧映射的 CSV cd，模板招根本没有 CSV 行；
            // 混用会让环按「剩余 0.9 / 分母十几秒」画成几乎空的线（违反 T4-a E5「记账点与环分母同源」）。
            input.BaseCd = HudTrueBodyAttackSlotRules.ResolveBaseCdSeconds(slot);
            input.CdrPct = 0f;          // 池招不经 CDR（拍板 5）
        }

        // 槽位状态判定全部收敛到 Core 层 HudViewModel（灰锁 > 缺魂蓝底互斥、CDR 折算遮罩分母均有单测）
        private void RefreshSkills(SoulState soul)
        {
            if (slotBg == null) return;
            // B9（T-04/P3）：兽真身单行轮播——六槽环隐藏，改单行「普攻键＝轮播（当前第N/共M招）」。
            // 三重门与执行侧同源（TemplateAttackPoolForHud → HudTrueBodyAttackSlotRules.ShowsPoolName）：
            // Boss（AppliesTo 恒 false）/ 池空回落（B04 老档等）/ 回退开关关 ⇒ carouselPool==null
            // ⇒ 六槽环按旧路原样渲染（Boss 六槽环零波及，P4）。
            BeastAttackPoolSet carouselPool = TemplateAttackPoolForHud(soul);
            bool beastCarousel = TrueBodyInput.IsActive && carouselPool != null;
            // BA8（T-B07）：Boss 第三形态 = 左键轮播行（复用 HudBeastCarouselRules）＋六槽环只显示保留槽。
            // 门与兽侧同源（beastCarousel＝真身激活 ∧ 池非空），再叠 Boss 魂类判定（兽侧单行分支一字不动，P4）。
            bool bossCarousel = beastCarousel && HudTrueBodyAttackSlotRules.IsBossThirdForm(beastCarousel, soul.SoulId);
            var learned = SkillSystem.ParseLearned(soul.LearnedSkills);
            var player = Player.m_localPlayer;
            bool soulActive = soul.IsAwakened && player != null && SkillSystem.IsSoulActive(soul, player);
            float cdrPct = DdBuffs.Get(soul, StatusStat.CooldownPct);
            float spirit = soul.Spirit;

            // M8-17 G1：刷新上界 = min(活动 MaxSlots, 构建数组长度)——联机同步 shrink 时多余格逐帧隐藏不残留，
            // grow（活动 > 构建）时绝不越界（数组是启动时定长，改大需重启重建，文档已注明）。
            int renderable = SkillSlotRules.RenderableSlots(slotBg.Length);
            for (int i = 0; i < renderable; i++)
            {
                // 渲染前确保格可见（shrink 后再 grow 回来时，隐藏格需恢复）
                var cellGo = slotBorder[i] != null && slotBorder[i].transform.parent != null
                    ? slotBorder[i].transform.parent.gameObject : null;
                if (cellGo != null) cellGo.SetActive(true);

                int slot = i + 1;
                LearnedSkill found = null;
                for (int k = 0; k < learned.Count; k++)
                {
                    if (learned[k].Slot == slot) { found = learned[k]; break; }
                }

                // G44 层 1（12 单 c 片）：HUD 与 Cast 同源走槽重绑解析（Schema R12：防「槽显示 A、按下去放 B」）。
                // 下方真身期（第 0 层）怪物技显示分支优先于 found，与本解析正交（格 9：15s 照走，关真身仍生效）。
                if (found != null && SkillSlotRebindRuntime.TryResolve(soul, slot, out LearnedSkill rebound))
                {
                    found = rebound;
                }

                // M4 工单 08 切片 2：slot7 真身态专用分支——不调 Resolve（避免「按槽位放宽匹配」误取 CsvSlot7 普通技能数值），
                // 复用 slot7 方槽（真身）同款 HudViewModel.ComputeTrueBodyBadge 判定「锁定/就绪/激活倒计时/冷却」。
                if (found != null && SkillSlotRules.IsTrueBodySlot(slot, found.Type))
                {
                    RenderTrueBodySlot(i, slot, soul);
                    continue;
                }

                var input = new HudSkillSlotInput
                {
                    Slot = slot,
                    KeyLabel = SkillSystem.KeyForSlot(slot)
                };

                // M5-03 S3：真身期（兽/Boss 有映射）临时映射显示——slot 1-6 怪物技 + runtime CD 环，
                // slot 8/9 空槽；原主动魂技隐藏（拍板 3/7）。slot 7 已在上方 RenderTrueBodySlot 返回（倒计时）。
                if (TrueBodyInput.IsActive && slot != 7)
                {
                    if (slot >= 1 && slot <= TrueBodyInputRules.MonsterSlotCount)
                    {
                        // M5-04 S6：机制位（挂 MechanicKey）与 CSV 怪物技均显示中文名 + CD 环；
                        // 缺口位（SkillId 与 MechanicKey 双空）保持空槽。机制位 CD 分母 = 该机制自己的 CD（非 0）——
                        // 片 6：分母必须与账本同源（BossMechanicRules.ResolveMechanicCdSecondsForKey）；
                        // 写死 6s 会让 300s CD 的陨石天降环前 294 秒都满格（徒增看上去“卡住”的错觉）。
                        // T4-a（需求 truebody-v1 §E1/E5）：时长参数与记账点取**同一个快照**（TrueBodyInput.DurationSeconds），
                        // 否则默认 6s 档会变成「账本记 30s、环按 6s 画」（300s 真身下环前 24 秒都满格）。
                        TrueBodyInputBinding? binding = TrueBodyInputRules.SlotBinding(soul.SoulId, slot);
                        // P2 兽系真身攻击模板：名字改读怪物 prefab 池。优先级与执行侧
                        // TrueBodyInput.CastMonsterAttack 同序：机制位 → 模板招 → 旧映射表。
                        // 机制键今天只在 S 系（已被 AppliesTo 挡死），本条纯属口径对齐，防将来某只兽挂机制键。
                        BeastAttackPoolSet templatePool = TemplateAttackPoolForHud(soul);
                        if (templatePool != null && (binding == null || !binding.Value.IsMechanic))
                        {
                            FillTemplateSlot(input, templatePool, slot);
                        }
                        else if (binding != null && (binding.Value.IsMechanic || !binding.Value.IsGap))
                        {
                            input.SkillName = binding.Value.ActionName;
                            input.Type = "active";
                            input.IsLocked = false;
                            input.SpiritCost = 0f;  // 怪物技/机制位不耗魂力（拍板 2）
                            input.RemainingCd = TrueBodyInput.RemainingCdSeconds(slot);
                            input.BaseCd = binding.Value.IsMechanic
                                ? BossMechanicRules.ResolveMechanicCdSecondsForKey(soul.SoulId, binding.Value.MechanicKey, TrueBodyInput.DurationSeconds)
                                : TrueBodyInput.BaseCdSeconds(soul.SoulId, slot);
                            input.CdrPct = 0f;      // 怪物技不经 CDR（拍板 5）
                        }
                        // 缺口位 / slot 4-6 映射恒空：SkillName 保持 "" → ComputeSlot 落 Empty
                    }
                    // slot 8/9：SkillName 保持 "" → ComputeSlot 落 Empty（拍板 7 空槽，非灰锁）
                }
                else
                {
                    // 探针波 B 微补（J-1）：非真身装配**单源**（dd_hud 探针同调本函数），装配口径不再两份
                    HudSlotInputBuilder.FillNormalSlot(input, soul, found, soulActive, cdrPct, spirit);
                }
                var view = HudViewModel.ComputeSlot(input);

                switch (view.State)
                {
                    case HudSlotState.Empty:
                        slotBg[i].color = DdUiKit.K(new Color(0.07f, 0.08f, 0.09f, 0.55f));
                        slotBorder[i].color = DdUiKit.K(new Color(0.92f, 0.82f, 0.55f, 0.12f));
                        slotName[i].gameObject.SetActive(true);
                        slotName[i].text = "";
                        slotName[i].color = DdUiKit.K(new Color(0.55f, 0.55f, 0.55f, 1f));
                        slotCdText[i].text = "";
                        slotCdFill[i].rectTransform.sizeDelta = new Vector2(SlotSize - 2f, 0f);
                        slotNum[i].text = view.KeyLabel;
                        slotNum[i].color = DdUiKit.K(new Color(0.70f, 0.67f, 0.60f, 0.55f));
                        break;

                    case HudSlotState.Passive:
                        // 被动魂技：同样占一个魂技位，但没有按键/冷却，用「被」标记 + 灰蓝底区分
                        slotBg[i].color = DdUiKit.K(new Color(0.10f, 0.12f, 0.15f, 0.85f));
                        slotBorder[i].color = DdUiKit.K(new Color(0.86f, 0.88f, 0.92f, 0.95f));
                        slotNum[i].text = "被";
                        slotNum[i].color = DdUiKit.K(new Color(0.62f, 0.78f, 1f, 0.95f));
                        slotName[i].gameObject.SetActive(true);
                        slotName[i].text = ShortName(view.SkillName);
                        slotName[i].color = DdUiKit.K(new Color(0.82f, 0.88f, 0.98f, 1f));
                        slotCdText[i].text = "";
                        slotCdFill[i].rectTransform.sizeDelta = new Vector2(SlotSize - 2f, 0f);
                        break;

                    case HudSlotState.Locked:
                        // 未觉醒或未开启武魂：灰暗锁态（与缺魂蓝底互斥，锁优先）
                        slotBg[i].color = DdUiKit.K(new Color(0.10f, 0.10f, 0.11f, 0.85f));
                        slotBorder[i].color = DdUiKit.K(new Color(0.50f, 0.50f, 0.52f, 0.55f));
                        slotNum[i].text = view.KeyLabel;
                        slotNum[i].color = DdUiKit.K(new Color(0.55f, 0.53f, 0.48f, 0.7f));
                        slotName[i].gameObject.SetActive(true);
                        slotName[i].text = ShortName(view.SkillName);
                        slotName[i].color = DdUiKit.K(new Color(0.48f, 0.48f, 0.50f, 0.85f));
                        slotCdText[i].text = "";
                        slotCdFill[i].rectTransform.sizeDelta = new Vector2(SlotSize - 2f, 0f);
                        break;

                    case HudSlotState.Charging:
                        // 引导中：显示「引导」，引导结束前不进入冷却显示
                        slotBg[i].color = DdUiKit.K(new Color(0.20f, 0.16f, 0.07f, 0.9f));
                        slotBorder[i].color = DdUiKit.K(new Color(1f, 0.85f, 0.4f, 0.95f));
                        slotNum[i].text = view.KeyLabel;
                        slotNum[i].color = DdUiKit.K(new Color(1f, 0.9f, 0.6f, 1f));
                        slotName[i].gameObject.SetActive(true);
                        slotName[i].text = L.T("hud_channeling");
                        slotName[i].color = DdUiKit.K(new Color(1f, 0.9f, 0.55f, 1f));
                        slotCdText[i].text = "";
                        slotCdFill[i].rectTransform.sizeDelta = new Vector2(SlotSize - 2f, 0f);
                        break;

                    case HudSlotState.ToggledOn:
                        // 开关技开着（尘 2026-12-21 指定）：槽中居中显示「关」= 再按一次关闭；
                        // 开启期间不写冷却 ⇒ 不显示冷却数字/遮罩（关断/到期/耗尽时才开始冷却）。
                        slotBg[i].color = DdUiKit.K(new Color(0.22f, 0.15f, 0.05f, 0.92f));
                        slotBorder[i].color = DdUiKit.K(new Color(1f, 0.72f, 0.30f, 0.95f));
                        slotNum[i].text = view.KeyLabel;
                        slotNum[i].color = DdUiKit.K(new Color(0.88f, 0.83f, 0.68f, 0.95f));
                        slotName[i].gameObject.SetActive(false);
                        slotCdText[i].text = HudViewModel.ToggledOnMark;
                        slotCdFill[i].rectTransform.sizeDelta = new Vector2(SlotSize - 2f, 0f);
                        break;

                    case HudSlotState.Cooling:
                        // 冷却：名字让位，中间显示剩余秒数；遮罩分母 = CDR 折算后真实总冷却
                        if (view.IsInsufficientSpirit)
                            slotBg[i].color = DdUiKit.K(new Color(0.16f, 0.36f, 0.85f, 0.55f)); // 半透明蓝底
                        else
                            slotBg[i].color = DdUiKit.K(new Color(0.08f, 0.09f, 0.10f, 0.85f));
                        slotBorder[i].color = DdUiKit.K(WithAlpha(SkillSlotColor(found), 0.28f));
                        slotNum[i].text = view.KeyLabel;
                        slotNum[i].color = DdUiKit.K(new Color(0.88f, 0.83f, 0.68f, 0.95f));
                        slotName[i].gameObject.SetActive(false);
                        slotCdFill[i].rectTransform.sizeDelta = new Vector2(SlotSize - 2f, (SlotSize - 2f) * view.CooldownFill);
                        slotCdText[i].text = view.CooldownText;
                        break;

                    default: // Ready
                        if (view.IsInsufficientSpirit)
                            slotBg[i].color = DdUiKit.K(new Color(0.16f, 0.36f, 0.85f, 0.55f)); // 半透明蓝底
                        else
                            slotBg[i].color = DdUiKit.K(new Color(0.08f, 0.09f, 0.10f, 0.85f));
                        slotBorder[i].color = DdUiKit.K(WithAlpha(SkillSlotColor(found), 0.95f));
                        slotNum[i].text = view.KeyLabel;
                        slotNum[i].color = DdUiKit.K(new Color(0.88f, 0.83f, 0.68f, 0.95f));
                        slotName[i].gameObject.SetActive(true);
                        slotName[i].text = ShortName(view.SkillName);
                        slotName[i].color = DdUiKit.K(new Color(0.94f, 0.91f, 0.85f, 1f));
                        slotCdText[i].text = "";
                        slotCdFill[i].rectTransform.sizeDelta = new Vector2(SlotSize - 2f, 0f);
                        break;
                }
            }

            // 最后一轮：赋能徽章（W2b-9b-2）。放在状态机**之后**统一贴，因为窗口与槽状态互相独立
            // （冷却中窗口照样在走、锁态也可能是上个窗口的残影；按状态分叉就要写四份同样的代码）。
            // 读数口径：账本键 = (玩家 instance id, plan.SkillId) —— 与 Arm/TryConsume 同一把键，HUD 不另造 id。
            // TryPeek 只读不扣次（唯一扣次点仍只有 TryConsume）。
            // S5b（2026-12-17）：同格位还有第二种窗口徽章（trigger_point=on_swing_end 挥砍触发）。
            // 门控一次静态 int 读：全世界一条挥砍窗口都没有时，六格循环里一次字典查找都不做（无窗口零开销）。
            bool swingAny = SkillSwingTriggerRuntime.Count > 0;
            for (int i = 0; i < renderable; i++)
            {
                if (slotEmpBadge[i] == null) continue;
                string badge = "";
                int slot = i + 1;
                if (player != null && soul.IsAwakened)
                {
                    LearnedSkill empSkill = null;
                    for (int k = 0; k < learned.Count; k++)
                    {
                        if (learned[k].Slot == slot) { empSkill = learned[k]; break; }
                    }
                    if (empSkill != null && !string.IsNullOrEmpty(empSkill.SkillId))
                    {
                        float now = Time.time;
                        SkillEmpowerState empState;
                        if (SkillEmpowerRuntime.TryPeek(player.GetInstanceID(), empSkill.SkillId, now, out empState))
                        {
                            badge = SkillEmpowerRules.BadgeText(empState, now);
                        }
                        else if (swingAny)
                        {
                            // 同型并列查挥砍窗口账本（文本仍由 Core SkillEmpowerRules.BadgeText 单源出：
                            // 禁第二份「还剩几次/几秒」口径，否则会与账本扣次分叉）。
                            // 同一技能只能落在两本账之一（trigger_point 分流）⇒ 不会同时命中；else-if 钉成 empower 优先。
                            SkillEmpowerState swingState;
                            if (SkillSwingTriggerRuntime.TryPeek(player.GetInstanceID(), empSkill.SkillId, now, out swingState))
                                badge = SkillEmpowerRules.BadgeText(swingState, now);
                        }
                    }
                }
                bool show = badge.Length > 0;
                if (slotEmpBadge[i].gameObject.activeSelf != show) slotEmpBadge[i].gameObject.SetActive(show);
                if (show) slotEmpBadge[i].text = badge;
            }

            // 隐藏构建期存在但超出活动 MaxSlots 的陈旧格（shrink 语义：HUD 真六格）
            for (int i = renderable; i < slotBg.Length; i++)
            {
                if (slotBorder[i] != null && slotBorder[i].transform.parent != null)
                    slotBorder[i].transform.parent.gameObject.SetActive(false);
            }

            // B9（T-04/P3）：兽真身单行轮播的显隐——六槽环（槽 1~6）隐藏并改显单行轮播；
            // 只隐藏 MonsterSlotCount（＝6）格，槽 7（真身方槽）照常渲染；Boss / 非兽模板 / 池空回落走 else
            // 分支，六槽环原样显示（Boss 六槽环保留，P4）。
            // BA8（T-B07）：Boss 第三形态复用同一条轮播行——六槽环只隐藏**非保留槽**（BossRetainedSlotFilter，
            // K-B13 保留清单单源）；保留槽仍显示（机制名/CD 在上方 mechanism 分支已装配，口径不变），
            // S01/S04/S05 无保留槽 ⇒ 六槽环全隐藏（与第三形态一致）。
            if (beastCarousel)
            {
                EnsureBeastCarouselLine();
                for (int i = 0; i < renderable && i < TrueBodyInputRules.MonsterSlotCount && i < slotBorder.Length; i++)
                {
                    if (bossCarousel && HudTrueBodyAttackSlotRules.BossRetainedSlotFilter(soul.SoulId, i + 1)) continue;
                    var hiddenCell = slotBorder[i] != null && slotBorder[i].transform.parent != null
                        ? slotBorder[i].transform.parent.gameObject : null;
                    if (hiddenCell != null) hiddenCell.SetActive(false);
                }
                beastCarouselLine.text = HudBeastCarouselRules.FormatLine(TrueBodyInput.ComboNextIndex, carouselPool.Count);
                if (!beastCarouselLine.gameObject.activeSelf) beastCarouselLine.gameObject.SetActive(true);
            }
            else if (beastCarouselLine != null && beastCarouselLine.gameObject.activeSelf)
            {
                beastCarouselLine.gameObject.SetActive(false);
            }
        }

        // M4 工单 08 切片 2：slot7 真身态槽位渲染（锁定/就绪/激活倒计时/冷却），
        // 复用 slot7 方槽（真身）同款 HudViewModel.ComputeTrueBodyBadge 判定；真身冷却遮罩无「总冷却分母」输入，
        // 只显示剩余秒数、不填充遮罩（真身 600s 口径由 SkillSystem.TrueBody 维护，HUD 不另写 magic number）。
        private void RenderTrueBodySlot(int i, int slot, SoulState soul)
        {
            var tb = HudViewModel.ComputeTrueBodyBadge(
                soul.Level, soul.TrueBodyUntil, soul.TrueBodyReady,
                SkillSystem.KeyForSlot(slot), Time.time);
            string keyLabel = string.IsNullOrEmpty(tb.KeyLabel) ? "-" : tb.KeyLabel;

            switch (tb.State)
            {
                case TrueBodyBadgeState.ActiveCountdown:
                    slotBg[i].color = DdUiKit.K(new Color(0.55f, 0.30f, 0.08f, 0.95f));
                    slotBorder[i].color = DdUiKit.K(new Color(1f, 0.85f, 0.5f, 1f));
                    slotNum[i].text = keyLabel;
                    slotNum[i].color = DdUiKit.K(new Color(1f, 0.9f, 0.6f, 1f));
                    // 激活倒计时：名字让位，中间只显示剩余秒数（对齐 Cooldown 惯例，避免「武24s身」重叠）
                    slotName[i].gameObject.SetActive(false);
                    slotCdText[i].text = Mathf.CeilToInt(tb.RemainingSeconds) + "s";
                    slotCdFill[i].rectTransform.sizeDelta = new Vector2(SlotSize - 2f, 0f);
                    break;
                case TrueBodyBadgeState.Cooldown:
                    slotBg[i].color = DdUiKit.K(new Color(0.08f, 0.09f, 0.10f, 0.85f));
                    slotBorder[i].color = DdUiKit.K(new Color(1f, 0.85f, 0.5f, 0.28f));
                    slotNum[i].text = keyLabel;
                    slotNum[i].color = DdUiKit.K(new Color(0.88f, 0.83f, 0.68f, 0.95f));
                    slotName[i].gameObject.SetActive(false);
                    slotCdText[i].text = Mathf.CeilToInt(tb.RemainingSeconds) + "s";
                    slotCdFill[i].rectTransform.sizeDelta = new Vector2(SlotSize - 2f, 0f);
                    break;
                case TrueBodyBadgeState.LockedBelow70:
                    slotBg[i].color = DdUiKit.K(new Color(0.10f, 0.10f, 0.11f, 0.85f));
                    slotBorder[i].color = DdUiKit.K(new Color(0.50f, 0.50f, 0.52f, 0.55f));
                    slotNum[i].text = keyLabel;
                    slotNum[i].color = DdUiKit.K(new Color(0.55f, 0.53f, 0.48f, 0.7f));
                    slotName[i].gameObject.SetActive(true);
                    slotName[i].text = ShortName(SkillSlotRules.TrueBodyName);
                    slotName[i].color = DdUiKit.K(new Color(0.48f, 0.48f, 0.50f, 0.85f));
                    slotCdText[i].text = "";
                    slotCdFill[i].rectTransform.sizeDelta = new Vector2(SlotSize - 2f, 0f);
                    break;
                default: // Ready
                    slotBg[i].color = DdUiKit.K(new Color(0.08f, 0.09f, 0.10f, 0.85f));
                    slotBorder[i].color = DdUiKit.K(new Color(0.95f, 0.85f, 0.55f, 0.95f));
                    slotNum[i].text = keyLabel;
                    slotNum[i].color = DdUiKit.K(new Color(0.88f, 0.83f, 0.68f, 0.95f));
                    slotName[i].gameObject.SetActive(true);
                    slotName[i].text = ShortName(SkillSlotRules.TrueBodyName);
                    slotName[i].color = DdUiKit.K(new Color(0.94f, 0.91f, 0.85f, 1f));
                    slotCdText[i].text = "";
                    slotCdFill[i].rectTransform.sizeDelta = new Vector2(SlotSize - 2f, 0f);
                    break;
            }
        }

        private static Color WithAlpha(Color c, float alpha)
        {
            c.a = alpha;
            return c;
        }

        // 槽位最多显示 4 个字，长名字截断
        private static string ShortName(string name)
        {
            if (string.IsNullOrEmpty(name)) return "";
            if (name.Length <= HudViewModel.SkillNameMaxChars) return name;
            return name.Substring(0, HudViewModel.SkillNameMaxChars);
        }

        void OnDestroy()
        {
            if (spiritBarRoot != null) UnityEngine.Object.Destroy(spiritBarRoot);
            GridIconPainter.DestroyAll();
            if (Instance == this) Instance = null;
        }

        // B9（T-04/P3）：兽真身单行轮播文本（六槽环隐藏后唯一的招式指引；懒创建，首次启用时才建节点）。
        // 位置＝技能栏正下方右对齐；文案单源在 Core `HudBeastCarouselRules.FormatLine`（宿主不得自己拼）。
        // 为什么字段放类尾：DouluoHud 前 400 行有 uiprobe 行号锚（UiProbeCatalog），类内前部增删行会整体平移锚。
        private Text beastCarouselLine;

        private void EnsureBeastCarouselLine()
        {
            if (beastCarouselLine != null) return;
            beastCarouselLine = DdUiKit.NewText(
                skillBarRoot, "BeastCarousel",
                new Vector2(1f, 0f), new Vector2(1f, 0f),
                new Vector2(0f, -20f),
                new Vector2(560f, 16f),
                12,
                new Color(0.95f, 0.90f, 0.70f, 0.95f),
                TextAnchor.MiddleRight,
                HorizontalWrapMode.Overflow,
                VerticalWrapMode.Overflow,
                false);
            DdUiKit.AddOutline(beastCarouselLine, 0.75f);
            beastCarouselLine.gameObject.SetActive(false);
        }
    }
}
