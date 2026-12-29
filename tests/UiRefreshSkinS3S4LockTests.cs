using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// UI 翻新阶段 1 · S3（控件原语）+ S4（DdTooltip 换皮 + legacy 配色对齐）的执行面锁。
    ///
    /// 口径同 <see cref="UiRefreshSkinLockTests"/>：tests 工程只引用 Core（无 UnityEngine / TMP），
    /// 所以靶面是 <c>src/DdUiKit.cs</c> 原文（注释已剥），锁的是「签名 / 贴图键 / 常量 / raycast 规则 / 几何常量」，
    /// 运行时行为（真实渲染、射线命中、字体观感）不在 xUnit 里断言，属端内实测项。
    ///
    /// 覆盖：
    ///   ① 三原语存在性 + 关键参数：Sliced / tint 系数 1.16·0.82 / 字号 16·12 / raycast 规则；
    ///   ② 三原语**不自挂** adapter（DdHoverAdapter / DdDragAdapter / DdWheelScrollFeeder），且阶段 1 零面板消费；
    ///   ③ NativeScrollBox 几何常量逐字未变（7px = -10/-3、viewport 4/-13、padding/spacing、Fitter、direction、handleRect），
    ///      且未向 NewVerticalScrollView 的 ScrollbarWidth=10 对齐；
    ///   ④ NativeScrollTrack 只碰 sprite（禁写 offset/sizeDelta/padding/spacing/direction/value/raycast/color）；
    ///   ⑤ DdTooltip：原版贴图（selection_frame / woodpanel_info_180）+ NativeText 雅黑 + raycastTarget=false；
    ///   ⑥ legacy 三色（PanelGold/PanelDark/ButtonBlue）取值锁 + 符号名/类型仍在 + 工厂仍指向常量；
    ///   ⑦ K() 线性化单点不变（三处 Pow）。
    /// </summary>
    public sealed class UiRefreshSkinS3S4LockTests
    {
        private const string KitFile = "DdUiKit.cs";

        // ============================================================================================
        // S3 · NativeButton
        // ============================================================================================

        [Fact]
        public void ImagePaths_MustApplyK_LegacyTextToo()
        {
            // 口径（2026-12-08 端内实测定案）：UGUI 把顶点色当线性值、上屏时做线性→sRGB 编码，
            // 所以 Image 必须 img.color = K(常量) 才能上屏 = 常量；去掉 K 会整体过亮 ≈2.7×（实测面板
            // #25292C → #6C7171 = encode(常量)）。本锁反向钉住：Image 侧必须过 K，不得裸赋值。
            string code = KitCode();
            Assert.Contains("img.color = K(color);", Body("public static Image NewImage("));
            Assert.Contains("img.color = K(color);", Body("public static RawImage NewRawImage("));
            // 反向：这几处裸赋值一律不许回来
            Assert.DoesNotContain("img.color = ButtonBlue;", code);
            Assert.DoesNotContain("FrameImage.color = active ?", code);
            Assert.DoesNotContain("BgImage.color = active ?", code);
            Assert.DoesNotContain("trackImg.color = NativePalette.BronzeTrack;", code);
            Assert.DoesNotContain("handleImg.color = NativePalette.FrameHi;", code);
            Assert.DoesNotContain("Frame.color = color;", code);
            Assert.DoesNotContain("Indicator.color = color;", code);
            // 文字路径同样经 K（TMP/legacy Text 实测精确；两边口径一致）
            Assert.Contains("tmp.color = K(color);", Body("public static TMP_Text NativeText("));
            Assert.Contains("t.color = K(color);", Body("public static Text NewText("));
            Assert.Contains("Label.color = DdUiKit.K(color);", code);
            Assert.Contains("public static Color K(Color c)", code);
        }
        [Fact]
        public void NativeButton_Exists_WithSmallAndGoldFrameSwitches()
        {
            string sig = "public static Button NativeButton(";
            Assert.Contains(sig, KitCode());

            string full = MethodWithSignature(sig);
            string body = Body(sig);
            // 大/小两档 + 可选金边开关（默认都关，阶段 2 面板按需打开）
            Assert.Contains("bool small = false,", full);
            Assert.Contains("bool goldFrame = false)", full);
            Assert.Contains("Action onClick,", full);
            // 贴图：大档 button / 小档 button_small（都是探针实捕获键）
            Assert.Contains("var vanilla = GetVanillaSprite(small ? \"button_small\" : \"button\");", body);
            // 九宫格拉伸：帧（不拦射线）+ 底（拦射线）各一次
            Assert.Equal(2, CountOf(body, "Image.Type.Sliced"));
            Assert.Contains("Image.Type.Sliced, true);", body);
            // tint 范式：Brighten 1.16 / Darken 0.82（不找变体图）
            Assert.Contains("highlightedColor = Brighten(NativePalette.White, 1.16f),", body);
            Assert.Contains("pressedColor = Darken(NativePalette.White, 0.82f),", body);
            Assert.DoesNotContain("button_highlight", body);
            Assert.DoesNotContain("button_pressed", body);
            Assert.DoesNotContain("button_disabled", body);
            // 字号两档：16 / 12（常量单源）
            Assert.Contains("public const int NativeButtonFontSize = 16;", KitCode());
            Assert.Contains("public const int NativeButtonSmallFontSize = 12;", KitCode());
            Assert.Contains("small ? NativeButtonSmallFontSize : NativeButtonFontSize,", body);
            // 文本走 NativeText（雅黑）+ 居中
            Assert.Contains("var label = NativeText(root, \"Label\", Vector2.zero, size,", body);
            Assert.Contains("NativePalette.TabIdleText, TextAnchor.MiddleCenter, false);", body);
            // 底色统一大钮未激活底（参考图 #383E43，DisplayHex 预反演）：贴图缺失时 RoundSprite 纯色兜底同色，不会白底白字
            Assert.Contains("Color baseColor = NativePalette.ModeIdleBg;", body);
            // goldFrame 用页签激活档金框 #AD6707（参考图金色单线）
            Assert.Contains("NativePalette.TabActiveFrame, sprite, Image.Type.Sliced, false);", body);
            // 点击回调直接挂 Button.onClick（不经反射/不扫树）
            Assert.Contains("btn.onClick.AddListener(delegate { onClick(); });", body);
        }

        // ============================================================================================
        // S3 · NativeTextField
        // ============================================================================================

        [Fact]
        public void NativeTextField_SpriteChainAndRaycastRules()
        {
            string sig = "public static TMP_InputField NativeTextField(";
            Assert.Contains(sig, KitCode());

            string full = MethodWithSignature(sig);
            string body = Body(sig);
            // 默认参数（不改签名）：字符上限 24 / 字号常量
            Assert.Contains("string placeholder,", full);
            Assert.Contains("int characterLimit = 24,", full);
            // 贴图链：InputFieldBackground → item_background → RoundSprite(3f)（永不 null）
            Assert.Contains("var vanilla = GetVanillaSprite(\"InputFieldBackground\");", body);
            Assert.Contains("if (vanilla == null) vanilla = GetVanillaSprite(\"item_background\");", body);
            Assert.Contains("vanilla ?? RoundSprite(3f), Image.Type.Sliced, true);", body);

            // raycast 规则：只有底板（输入面）true，文本/占位两层 false
            Assert.Contains("fontSize, NativePalette.BodyText, TextAnchor.MiddleLeft, false);", body);
            Assert.Contains("fontSize, NativePalette.DimText, TextAnchor.MiddleLeft, false);", body);
            Assert.Equal(1, CountOf(body, "Image.Type.Sliced, true);"));

            // 占位色 DimText（派单指定）+ 内容色 BodyText
            Assert.Contains("fontSize, NativePalette.DimText,", body);

            // TMP_InputField 接线：textComponent / placeholder / image / 单行
            Assert.Contains("field.textComponent = text;", body);
            Assert.Contains("field.placeholder = ph;", body);
            Assert.Contains("field.image = bg;", body);
            Assert.Contains("field.lineType = TMP_InputField.LineType.SingleLine;", body);
            // 字体链整体失败时销毁根并返回 null（调用方容忍），不得留半个空框
            Assert.Contains("UnityEngine.Object.Destroy(root.gameObject);", body);
            // 字号默认档常量单源
            Assert.Contains("public const int NativeTextFieldFontSize = 13;", KitCode());
        }

        // ============================================================================================
        // S3 · NativeScrollTrack（只换贴图）+ NativeScrollBox 几何逐字不动
        // ============================================================================================

        [Fact]
        public void NativeScrollTrack_OnlySwapsSprites_NeverTouchesGeometryOrColor()
        {
            string sig = "public static void NativeScrollTrack(Scrollbar scrollbar)";
            Assert.Contains(sig, KitCode());
            string body = Body(sig);

            Assert.Contains("var track = scrollbar.GetComponent<Image>();", body);
            Assert.Contains("track.sprite = ScrollTrackSprite();", body);
            Assert.Contains("var handle = scrollbar.handleRect;", body);
            Assert.Contains("handleImage.sprite = ScrollHandleSprite();", body);
            Assert.Equal(2, CountOf(body, "Image.Type.Sliced"));

            // 只碰 sprite/type：几何、颜色、射线、滚动量一律禁写
            Assert.DoesNotContain(".offsetMin", body);
            Assert.DoesNotContain(".offsetMax", body);
            Assert.DoesNotContain(".sizeDelta", body);
            Assert.DoesNotContain(".padding", body);
            Assert.DoesNotContain(".spacing", body);
            Assert.DoesNotContain(".direction", body);
            Assert.DoesNotContain(".value", body);
            Assert.DoesNotContain(".raycastTarget", body);
            Assert.DoesNotContain(".color", body);
        }

        [Fact]
        public void ScrollTrackAndHandleSpriteChains_UseCapturedKeysOnly()
        {
            Assert.Contains("private static readonly string[] ScrollTrackSpriteKeys = { \"Background\", \"panel_separator\" };", KitCode());
            Assert.Contains("private static readonly string[] ScrollHandleSpriteKeys = { \"UISprite\", \"BraidLineHorisontalMedium\" };", KitCode());
            // 两个取图器都走 FirstVanillaSprite（全缺 ⇒ RoundSprite(2f)，永不 null）
            Assert.Contains("return FirstVanillaSprite(ScrollTrackSpriteKeys, 2f);", KitCode());
            Assert.Contains("return FirstVanillaSprite(ScrollHandleSpriteKeys, 2f);", KitCode());
        }

        [Fact]
        public void NativeScrollBox_GeometryConstantsUnchanged_AndConsumesScrollTrack()
        {
            string sig = "public static ScrollRect NativeScrollBox(";
            string code = KitCode();
            Assert.Contains(sig, code);
            string body = Body(sig);

            // 冻结面几何：① 解字面量全文件恰 1 处（审察指定口径）；② 更强一层：靶面 = NativeScrollBox 方法体，
            // 每条「lhs = …」在体内**恰 1 次赋值**且值逐字等于冻结口径 —— 这样「保留原句 + 事后追加覆盖（换个数）」
            // 也会红（否则只数同值字面量会被换值的覆盖句绕过）。
            AssertExactlyOnce(code, "scrollbar.offsetMin = new Vector2(-10f, 4f);");
            AssertExactlyOnce(code, "scrollbar.offsetMax = new Vector2(-3f, -4f);");
            AssertExactlyOnce(code, "viewport.offsetMin = new Vector2(4f, 4f);");
            AssertExactlyOnce(code, "viewport.offsetMax = new Vector2(-13f, -4f);");
            AssertExactlyOnce(code, "layout.padding = new RectOffset(2, 2, (int)padTop, (int)padBottom);");
            AssertExactlyOnce(code, "scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.Permanent;");

            AssertSingleAssignment(body, "scrollbar.offsetMin", "scrollbar.offsetMin = new Vector2(-10f, 4f);");
            AssertSingleAssignment(body, "scrollbar.offsetMax", "scrollbar.offsetMax = new Vector2(-3f, -4f);");
            AssertSingleAssignment(body, "viewport.offsetMin", "viewport.offsetMin = new Vector2(4f, 4f);");
            AssertSingleAssignment(body, "viewport.offsetMax", "viewport.offsetMax = new Vector2(-13f, -4f);");
            AssertSingleAssignment(body, "layout.padding", "layout.padding = new RectOffset(2, 2, (int)padTop, (int)padBottom);");
            AssertSingleAssignment(body, "layout.spacing", "layout.spacing = spacing;");
            AssertSingleAssignment(body, "fitter.verticalFit", "fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;");
            AssertSingleAssignment(body, "sb.handleRect", "sb.handleRect = handle;");
            AssertSingleAssignment(body, "sb.direction", "sb.direction = Scrollbar.Direction.BottomToTop;");
            AssertSingleAssignment(body, "scroll.verticalScrollbarVisibility", "scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.Permanent;");
            AssertSingleAssignment(body, "handle.offsetMin", "handle.offsetMin = new Vector2(0.5f, 1f);");
            AssertSingleAssignment(body, "handle.offsetMax", "handle.offsetMax = new Vector2(-0.5f, -1f);");
            AssertSingleAssignment(body, "slidingArea.offsetMin", "slidingArea.offsetMin = Vector2.zero;");
            AssertSingleAssignment(body, "slidingArea.offsetMax", "slidingArea.offsetMax = Vector2.zero;");
            AssertSingleAssignment(body, "content.anchoredPosition", "content.anchoredPosition = Vector2.zero;");
            AssertSingleAssignment(body, "content.sizeDelta", "content.sizeDelta = Vector2.zero;");

            // 不得向 NewVerticalScrollView 的 ScrollbarWidth=10 对齐（两者无关）
            Assert.DoesNotContain("ScrollbarWidth", body);

            // 只换贴图：皮肤调用点存在，且仍在 feeder 之前（feeder 必须是最后挂的）
            int skin = body.IndexOf("NativeScrollTrack(sb);", StringComparison.Ordinal);
            int feeder = body.IndexOf("AddComponent<DdWheelScrollFeeder>()", StringComparison.Ordinal);
            Assert.True(skin > 0, "NativeScrollBox 未消费 NativeScrollTrack（贴图就有两套口径）");
            Assert.True(feeder > skin, "feeder 必须仍在皮肤调用之后挂载");
            AssertExactlyOnce(body, "NativeScrollTrack(sb);");
            // 颜色不动：轨道 BronzeTrack、滑块 FrameHi 仍是建好时那对
            AssertContainsOnce(code, "trackImg.color = K(p.BronzeTrack);");   // B31：NativeScrollBox 改用 skin 句柄
            AssertContainsOnce(code, "handleImg.color = K(p.FrameHi);");   // B31：同上
        }

        // ============================================================================================
        // S3 · 新原语不自挂 adapter + 阶段 1 零面板消费 + 物品格只复核
        // ============================================================================================

        [Fact]
        public void NewPrimitives_NeverMountAdapters_NorConsumedByAnyPanel()
        {
            string kit = KitCode();
            string[] primitives =
            {
                "public static Button NativeButton(",
                "public static TMP_InputField NativeTextField(",
                "public static void NativeScrollTrack(Scrollbar scrollbar)",
            };
            for (int i = 0; i < primitives.Length; i++)
            {
                string body = Body(primitives[i]);
                Assert.DoesNotContain("AddComponent<DdHoverAdapter>()", body);
                Assert.DoesNotContain("AddComponent<DdDragAdapter>()", body);
                Assert.DoesNotContain("AddComponent<DdWheelScrollFeeder>()", body);
            }

            // 冻结面的恰 N 处锁不因本切片变化（明细由 ShieldBarHudLockTests / UiProbeWiringLockTests /
            // SkillCardFlowWheelScrollTests 断言；这里做同轮快照，红了说明有人在新原语里挂了 adapter）
            Assert.Equal(2, CountOf(kit, "AddComponent<DdWheelScrollFeeder>()"));
            Assert.Equal(1, CountOf(kit, "AddComponent<DdHoverAdapter>()"));
            Assert.Equal(1, CountOf(AllSrcText(), "AddComponent<DdDragAdapter>()"));

            // 阶段 1 无消费：任何面板都不许调这些新原语（运行时射线面/布局零变化）
            string[] consumers = { "NativeButton(", "NativeTextField(", "NativeScrollTrack(", "TooltipFrameSprite(", "TooltipBgSprite(" };
            string otherSrc = AllSrcTextExceptKit();
            for (int i = 0; i < consumers.Length; i++)
            {
                Assert.Equal(0, CountOf(otherSrc, consumers[i]));
            }
        }

        [Fact]
        public void NativeSlot_SingleImplementation_PureFillKeepsHoverAndSelectableFrame()
        {
            // 参考图面板内槽位：纯色暗底 #282E31、无金边。槽位不再用 CardSprite 贴图（白 tint 贴图发亮发木）。
            // 保留：HoverAdapter 唯一挂载点、Button.targetGraphic = Bg、SetFrame 换金框（选中态 FrameHi）能力。
            string create = Body("public static NativeSlot Create(");
            // 槽位底改为：与面板同源木纹 + litpanel（跟随昼夜）+ 深色 tint；缺贴图/材质回落 SlotFill 纯色
            // 尘口径：槽位 = 半透明灰底 + 近透明暗边；空槽无金框，SetFilled(true) 才点四角金角框
            Assert.Contains("Vector2.zero, size, DdUiKit.NativePaletteLegacy.SlotGlassFill, slotSprite, Image.Type.Sliced, true);", create);
            Assert.Contains("slot.Corners = new Image[4][];", create);
            Assert.Contains("public void SetFilled(bool filled)", KitCode());
            Assert.Contains("if (img.gameObject.activeSelf != filled) img.gameObject.SetActive(filled);",
                Body("public void SetFilled(bool filled)"));
            Assert.DoesNotContain("CardSprite", create);
            Assert.Contains("slot.Button.targetGraphic = slot.Bg;", create);
            Assert.Contains("AddComponent<DdHoverAdapter>()", create);
            Assert.Equal(1, CountOf(KitCode(), "public static NativeSlot Create("));
            // SetFrame 选中金框能力保留（颜色单源，内部走 K；边色再统一降到玻璃边档，0.5 底下才透得出木纹）
            string setFrame = Body("public void SetFrame(Color color)");
            Assert.Contains("Frame.color = DdUiKit.K(DdUiKit.WithAlpha(color, DdUiKit.NativePalette.GlassEdgeAlpha));", setFrame);
        }

        // ============================================================================================
        // S4 · DdTooltip 换皮（原版贴图 + 雅黑 + 不拦射线）
        // ============================================================================================

        [Fact]
        public void Tooltip_BuildUsesVanillaSpritesAndNativeText_AndNeverBlocksRaycast()
        {
            string body = Body("private void Build(Vector2 size)");

            // 边框 = selection_frame（Sliced）、底 = woodpanel_info_180（Sliced）；两层都 raycastTarget=false
            Assert.Contains("DdUiKit.TooltipFrameSprite()", body);
            Assert.Contains("DdUiKit.TooltipBgSprite()", body);
            Assert.Equal(2, CountOf(body, "Image.Type.Sliced, false);"));
            Assert.DoesNotContain("raycastTarget = true", body);
            Assert.DoesNotContain("raycastTarget: true", body);
            // 不再用 legacy 圆角边框/NewText（换皮前口径）
            Assert.DoesNotContain("DdUiKit.NewBorder(", body);
            Assert.DoesNotContain("DdUiKit.NewText(", body);

            // 标题/正文走 NativeText（雅黑），配色 Num / BodyText
            Assert.Contains("DdUiKit.NativeText(_root, \"Title\",", body);
            Assert.Contains("DdUiKit.NativeText(_root, \"Body\",", body);
            Assert.Contains("DdUiKit.NativePaletteLegacy.Num, TextAnchor.MiddleLeft, false);", body);   // B31：DdTooltip 角色专用 ⇒ Legacy
            Assert.Contains("DdUiKit.NativePaletteLegacy.BodyText, TextAnchor.UpperLeft, false);", body);   // B31

            // 尘 2026-12-08 第 1 条：Tooltip 底必须接与面板同源的 litpanel（否则不随昼夜）
            Assert.Contains("var tipBg = DdUiKit.NewImage(_root, \"Bg\",", body);
            Assert.Contains("DdUiKit.ApplyLitPanelMaterial(tipBg);", body);
            // 只给底接材质；边框仍隔离（selection_frame 金色不应被木纹光照染色）
            Assert.DoesNotContain("ApplyLitPanelMaterial(border)", body);
        }

        [Fact]
        public void TooltipSpriteChains_UseCapturedKeysOnly()
        {
            Assert.Contains("private static readonly string[] TooltipFrameSpriteKeys = { \"selection_frame\" };", KitCode());
            Assert.Contains("private static readonly string[] TooltipBgSpriteKeys = { \"woodpanel_info_180\", \"woodpanel_crafting_240\" };", KitCode());
            Assert.Contains("return FirstVanillaSprite(TooltipFrameSpriteKeys, 5f);", KitCode());
            Assert.Contains("return FirstVanillaSprite(TooltipBgSpriteKeys, 5f);", KitCode());
            // 两个出口都永不 null（FirstVanillaSprite 末尾回 RoundSprite）
            Assert.DoesNotContain("return null", Body("public static Sprite TooltipFrameSprite()"));
            Assert.DoesNotContain("return null", Body("public static Sprite TooltipBgSprite()"));
        }

        // ============================================================================================
        // S4 · legacy 三色对齐原版系（符号名/类型不变，工厂仍指向常量）
        // ============================================================================================

        [Fact]
        public void LegacyColorConstants_KeepSymbolsAndMatchVanillaFamily()
        {
            string code = KitCode();
            // 取值锁（防止后续无意回改到旧值）：金边 → FrameHi 系；底 → 参考图面板底 #25292C（DisplayHex 预反演）；按钮 → 中性暖灰
            Assert.Contains("public static readonly Color PanelGold = new Color(0.890f, 0.620f, 0.325f, 0.92f);", code);
            Assert.Contains("public static readonly Color PanelDark = DisplayHex(\"#25292C\");", code);
            Assert.Contains("public static readonly Color ButtonBlue = new Color(0.420f, 0.345f, 0.235f, 0.96f);", code);

            // 符号名与 Color 类型不变（调用面广）；旧值（偏橙红/偏蓝/近黑）不得回归
            Assert.Equal(1, CountOf(code, "public static readonly Color PanelGold ="));
            Assert.Equal(1, CountOf(code, "public static readonly Color PanelDark ="));
            Assert.Equal(1, CountOf(code, "public static readonly Color ButtonBlue ="));
            Assert.DoesNotContain("new Color(0.92f, 0.55f, 0.20f", code);
            Assert.DoesNotContain("new Color(0.24f, 0.34f, 0.48f", code);
            Assert.DoesNotContain("new Color(0.084f, 0.098f, 0.108f", code);
        }

        [Fact]
        public void LegacyFactories_StillPointAtConstants_AndSignaturesGainedNoParameters()
        {
            string code = KitCode();
            // NewPanel：边框 PanelGold / 底 PanelDark（默认参数指向常量，不写裸字面量）
            string panel = MethodWithSignature("public static RectTransform NewPanel(");
            Assert.Contains("cornerRadius, PanelGold);", panel);
            Assert.Contains("Vector2.zero, size, PanelDark,", panel);
            Assert.Contains("float cornerRadius = 5f,", panel);
            Assert.Contains("float borderThickness = 4f)", panel);

            // NewBorder：仍由调用方给色（无默认色参数），签名不变
            Assert.Contains(
                "public static Image NewBorder(Transform parent, string name, Vector2 anchoredPos, Vector2 size, float cornerRadius, Color color, bool raycastTarget = false)",
                code);

            // NewButton：按钮底仍取 ButtonBlue（不加新参数）
            Assert.Contains("img.color = K(ButtonBlue);", code);
            Assert.Contains("public static Button NewButton(Transform parent, string name, Vector2 anchoredPos, Vector2 size, string label, int fontSize = 16, bool goldBorder = false)", code);
        }

        [Fact]
        public void IndependentWoodPanels_NoLitPanel_LightWoodFallback_EdgeFullyTransparent()
        {
            // r38（尘 2026-12-11 拍板）：独立画布面板（觉醒/工坊/管理/精调/技能库/演出/选择器/浏览器/告警/幻影）
            // 三条硬口径，缺一条就复现「整页发黑 + 不透明橙框」：
            //   ① 面板底**不接 litpanel**（独立画布光照弱 ⇒ 整页黑）；
            //   ② 贴图缓存空时回落 FallbackWood 浅木 #A08C74，**绝不回落 FallbackWoodDark**（发黑主因）；
            //   ③ 外框 Border 颜色 α = 0（节点保留，只归零颜色）。
            // 角色面板 NativePlate 不在本锁范围（用户已确认它没问题，见 SlotCardAndPlateBackgrounds 一条）。
            //
            // 【B32 · 逐面板换肤第二轮新口径】面板底改**平涂 wood(#B9A077) 圆角纯色** + **woodDk(#6B5638) 外框**：
            //   原因：原版木纹贴图上屏 ≈(165,107,67)，tokens §5 的对比度数字建立在平涂 wood 上；
            //   木纹底上金字 2.9:1 / 白字 3.4:1。原「木纹贴图 / FallbackWood 回落 / 边框 α=0」三条已被取代，
            //   但反假绿断言保留：不得接 litpanel、不得回落 FallbackWoodDark、不得加 Veil/Base 罩。
            string wood = Body("public static RectTransform NewWoodPanel(");
            Assert.Contains("NewImage(root, \"Bg\", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, size,", wood);
            Assert.Contains("UiReskin.Wood, RoundSprite(cornerRadius), Image.Type.Sliced, true);", wood);
            Assert.DoesNotContain("ApplyLitPanelMaterial", wood);
            Assert.DoesNotContain("FallbackWoodDark", wood);
            Assert.DoesNotContain("PanelSprite()", wood);
            Assert.DoesNotContain("NewImage(root, \"Veil\"", wood);
            Assert.DoesNotContain("NewImage(root, \"Base\"", wood);
            // 边框：节点照建（圆心锚 + 外扩 6 ⇒ 3px），颜色取 tokens 外框 woodDk
            Assert.Contains("var border = NewBorder(root, \"Border\", Vector2.zero,", wood);
            Assert.Contains("new Vector2(size.x + 6f, size.y + 6f), cornerRadius,", wood);
            Assert.Contains("UiReskin.WoodDk);", wood);
            Assert.Contains("public static readonly Color Wood = Reskin(\"#B9A077\");", KitCode());
            Assert.Contains("public static readonly Color WoodDk = Reskin(\"#6B5638\");", KitCode());
            // 居中版只是转发，两个工厂共用同一配方
            string centered = Body("public static RectTransform NewWoodCenteredPanel(");
            Assert.Contains("return NewWoodPanel(parent, name, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),", centered);

            // 两个独立浏览器（动作/声音）是自建 Panel+Border，B32 同样改平涂 wood + woodDk 3px 边（不再取木纹贴图）
            string[] browsers = { "AnimBrowser", "SoundBrowser" };
            for (int i = 0; i < browsers.Length; i++)
            {
                string src = File.ReadAllText(Path.Combine(RepoRoot(), "src", browsers[i] + ".cs"));
                Assert.Contains("DdUiKit.UiReskin.Wood", src);
                Assert.Contains("DdUiKit.UiReskin.WoodDk", src);
                Assert.Contains("DdUiKit.NewHollowImage(panel, \"TitleBarBorder\"", src);
                Assert.DoesNotContain("DdUiKit.ApplyLitPanelMaterial(bgImg);", src);
                Assert.DoesNotContain("DdUiKit.PanelSprite();", src);
            }

            // 全部独立面板的滚动框都走 ScrollWoodFill + plainEdge（只归零 Frame 颜色，不改滚动逻辑）
            string[] listPanels = { "AdminPanel", "SkillForgePanel", "SkillLibraryAdminPanel", "PresentationExportPanel",
                                     "PresentationResourcePicker", "PresentationTuningPanel", "IntegralBalanceView" };
            for (int i = 0; i < listPanels.Length; i++)
            {
                string src = File.ReadAllText(Path.Combine(RepoRoot(), "src", listPanels[i] + ".cs"));
                Assert.Contains("DdUiKit.NativePalette.ScrollWoodFill", src);
                Assert.DoesNotContain("DdUiKit.NativePalette.ScrollGlassFill", src);
                Assert.Contains("plainEdge: true", src);
            }

            // 角色面板：属性页列表仍走 ScrollGlassFill（本批不动属性页）。
            // T4′（J10，尘 12-18 01:2x 补拍）：技能页魂环档案区（滚动框 + 9 行）与紧凑竖表（滚动框 + 9 行）
            // 整块撤除 ⇒ 技能页零滚动容器，原「BoneView 也走 ScrollGlassFill」判据的宿主已不存在。
            // 迁移不放宽：换成更强的「技能页零滚动框」判据，钉住 J10 的产品结果（9 槽 + 9 卡全可见、全页无滚动）。
            // 注意 BoneView 注释里出现「ScrollRect」字样（:20/:118），裸 DoesNotContain 会假红 ⇒ 走剥注释代码面
            // （SourceLockKit.StripComments，本文件 UpdateModeVisuals 段已有同一用法先例）。
            string statsView = File.ReadAllText(Path.Combine(RepoRoot(), "src", "CraftingTabStatsView.cs"));
            string boneView = File.ReadAllText(Path.Combine(RepoRoot(), "src", "CraftingTabBoneView.cs"));
            Assert.Contains("DdUiKit.NativePaletteLegacy.ScrollGlassFill", statsView);
            Assert.DoesNotContain("ScrollRect", SourceLockKit.StripComments(boneView));
            Assert.DoesNotContain("DdUiKit.NativePalette.ScrollGlassFill", boneView);
            Assert.DoesNotContain("DdUiKit.NativePalette.ScrollWoodFill", boneView);
            Assert.DoesNotContain("plainEdge", statsView);
            Assert.DoesNotContain("plainEdge", boneView);
        }

        [Fact]
        public void SlotCardAndPlateBackgrounds_UseReferencePureColors()
        {
            // 参考图：卡片纯色近黑 #171A1D（无边框无高光）、面板内槽位暗色 #282E31（无金边）、面板底 #25292C。
            // 全部弃贴图改纯色 RoundSprite：贴图本色无法坐实，白 tint 会发亮发木（或兜底白块），
            // 纯色 + DisplayHex 预反演才能逐值对齐参考图。人物预览相机透明清屏口径不变。
            string slot = Body("public static NativeSlot Create(");
            Assert.Contains("Vector2.zero, size, DdUiKit.NativePaletteLegacy.SlotGlassFill, slotSprite, Image.Type.Sliced, true);", slot);
            Assert.Contains("slot.Corners = new Image[4][];", slot);
            Assert.Contains("NativePaletteLegacy.SlotShadowEdge,", slot);   // B31：NativeSlot 角色专用 ⇒ Legacy
            Assert.DoesNotContain("CardSprite", slot);
            Assert.DoesNotContain("BronzeSlot", slot);

            string card = Body("public static NativePanelCard Create(");
            // 尘口径：卡片 = 半透明灰（子页不再自建木纹/独立背景）
            Assert.Contains("Vector2.zero, size, DdUiKit.NativePaletteLegacy.CardGlassFill,", card);   // B31：NativePanelCard 角色专用
            Assert.DoesNotContain("ApplyLitPanelMaterial(card.Bg)", card);
            Assert.Contains("public static readonly Color CardGlassFill =", KitCode());
            Assert.Contains("public static readonly Color SlotGlassFill =", KitCode());
            Assert.DoesNotContain("CardSprite", card);
            Assert.DoesNotContain("NativePalette.Bronze, cardSprite", card);
            // 顶部高光带 α=0（参考图卡片无高光；端内实测卡片仍偏暖，先把这层金 tint 摘掉做 A/B）
            Assert.Contains("BronzeHi.b, 0f));", card);

            string plate = Body("public static RectTransform NativePlate(");
            // 面板底改原版灰木纹原色（尘拍板）：候选链单源 PanelSprite()，tint 用 White（K(White)=White 不压暗），
            // 全缺资产时才回落 PanelDark 纯色 —— 两条路都必须在方法体里显式可见
            Assert.Contains("var plateSprite = PanelSprite();", plate);
            // r37（尘拍板终局口径）：面板底 = 原版木纹 + **接回 litpanel**（跟随昼夜，夜里自然变黑）；
            // 浅木 Base 与白色提亮罩(Veil) 全删 —— 提亮罩上屏发白、木纹质感丢，且强迫文字翻深（尘否决）。
            Assert.Contains("vanillaPlate ? NativePaletteLegacy.White : NativePaletteLegacy.FallbackWoodDark, plateSprite, Image.Type.Sliced, true);", plate);
            Assert.Contains("ApplyLitPanelMaterial(bgImg);", plate);
            Assert.DoesNotContain("NewImage(root, \"Base\"", plate);
            Assert.DoesNotContain("PanelWoodBase", plate);
            Assert.DoesNotContain("PanelVeil", plate);
            Assert.DoesNotContain("NewImage(root, \"Veil\"", plate);
            Assert.DoesNotContain("GetVanillaSprite(\"item_background\") ?? RoundSprite(5f), Image.Type.Sliced, true);", plate);

            // r35-B：面板底**不再**挂 litpanel（旧断言已作废，见上）；材质工具本身仍保留给 tooltip 等用
            string lit = Body("public static void ApplyLitPanelMaterial(Image img)");
            // ① 优先复用记住的原版共享材质（只读：赋给 img，绝不给它自己赋值）
            Assert.Contains("if (s_litPanelMaterial != null)", lit);
            Assert.Contains("img.material = s_litPanelMaterial;", lit);
            // ② 反污染：共享材质上一律不许写参数/贴图（改它会连原版 UI 一起改）
            Assert.DoesNotContain("s_litPanelMaterial.SetFloat(", lit);
            Assert.DoesNotContain("s_litPanelMaterial.SetColor(", lit);
            Assert.DoesNotContain("s_litPanelMaterial.SetTexture(", lit);
            Assert.DoesNotContain("s_litPanelMaterial.mainTexture", lit);
            // ③ 兜底才允许新建材质并设参数（参数照抄原版 1.0 / 0.2 / 0.37）
            Assert.Contains("Shader.Find(\"Custom/LitGui\")", lit);
            Assert.Contains("mat.SetFloat(\"_Lighting\", LitPanelLighting);", lit);
            Assert.Contains("mat.SetFloat(\"_LightingSaturation\", LitPanelSaturation);", lit);
            Assert.Contains("mat.SetFloat(\"_Brightness\", LitPanelBrightness);", lit);
            Assert.Contains("private const float LitPanelBrightness = 0.37f;", KitCode());
            // ④ 抓材质那步也必须只读：只记住引用，不写原版 Image
            string scan = Body("private static void ScanSpriteTree(Component root)");
            Assert.Contains("s_litPanelMaterial = img.material;", scan);
            Assert.DoesNotContain("img.material =", scan);

            // 滚动区底：r38（尘 2026-12-11 拍板「滚动框内部不要全黑，要透出木纹」）
            // 默认由 CardFill 不透明纯黑换成 ScrollWoodFill（极轻半透）；角色面板技能页/属性页仍显式传
            // ScrollGlassFill（深色标准列表底，用户已确认角色面板没问题，本批不动）。
            string scrollBox = Body("public static ScrollRect NativeScrollBox(");
            // 可选参在签名里（Body() 从第一个 '{' 起切，不含参数表）⇒ 签名断言打在全文件剥注释面上
            Assert.Contains("out RectTransform contentOut,", KitCode());
            Assert.Contains("Color? bgColor = null,", KitCode());
            Assert.Contains("bool plainEdge = false,", KitCode());
            Assert.Contains("UiSkinPalette skin = null)", KitCode());   // B31：共享工厂加色板句柄（角色传 Legacy）
            Assert.Contains("bgColor ?? p.ScrollWoodFill, RoundSprite(3f), Image.Type.Sliced, true);", scrollBox);
            Assert.DoesNotContain("bgColor ?? NativePalette.CardFill", scrollBox);
            Assert.DoesNotContain("PanelSprite()", scrollBox);
            Assert.DoesNotContain("NativePalette.Bronze,", scrollBox);
            // r38：plainEdge 只把 Frame 颜色 α 归零，节点照建、几何不变
            Assert.Contains("plainEdge ? WithAlpha(p.FrameWeak, NativePalette.IndependentPanelEdgeAlpha) : p.FrameWeak,", scrollBox);
            Assert.Contains("public const float IndependentPanelEdgeAlpha = 0f;", KitCode());
            // B31：旧 ScrollWoodFill 原值只留在 NativePaletteLegacy（角色冻结色板）里。
            Assert.Contains("ScrollWoodFill = new Color(0.06f, 0.05f, 0.04f, 0.22f);", PaletteClass(KitCode(), "NativePaletteLegacy"));
            // bgColor 可选参必须有真实消费者（只加参数没人用 = 假绿）：T4′（J10）后技能页零滚动框，
            // 显式传 ScrollGlassFill 的消费者只剩属性页一处（仍成立 ⇒ 反假绿意图未丢）；
            // 技能页改钉「不得再出现滚动容器」（完整三条判据见 IndependentWoodPanels_NoLitPanel_… 锁，禁在此另立口径）。
            string statsViewSrc = File.ReadAllText(Path.Combine(RepoRoot(), "src", "CraftingTabStatsView.cs")).Replace("\r\n", "\n");
            string boneViewSrc = File.ReadAllText(Path.Combine(RepoRoot(), "src", "CraftingTabBoneView.cs")).Replace("\r\n", "\n");
            Assert.Contains("DdUiKit.NativePaletteLegacy.ScrollGlassFill", statsViewSrc);
            Assert.DoesNotContain("DdUiKit.NativePalette.ScrollGlassFill", boneViewSrc);
            Assert.DoesNotContain("NativeScrollBox(", boneViewSrc);

            // 人物预览：渲染纹理相机必须透明清屏，否则 RT 黑底把面板盖住
            string code = File.ReadAllText(Path.Combine(RepoRoot(), "src", "CraftingTabAppearanceView.cs")).Replace("\r\n", "\n");
            Assert.Contains("_cam.backgroundColor = new Color(0f, 0f, 0f, 0f);", code);
            Assert.DoesNotContain("DdUiKit.K(new Color32(0x16, 0x1A, 0x1D, 0xFF))", code);
        }

        [Fact]
        public void NativeTab_UsesPureFillAndGoldFrame_WithWhiteColorBlock()
        {
            // 参考图口径（2026-12-08 端内实测定案）：页签底是均匀纯色，未激活冷灰 #464D53 / 激活暖棕金 #463A1D，
            // 激活更暗更饱和（L 30.0%→19.4%，S 8.5%→41.4%），不靠提亮区分两态。
            // 旧实现 button_tab 贴图 × K(tint) × ColorBlock 三次乘算后两态上屏只差 1~9/255
            // （实测未激活 #0D0D00 / 激活 #0D1616，肉眼分不出选中态）⇒ 弃贴图：纯色 RoundSprite + Image.color 单点承载。
            string code = KitCode();
            string raw = Kit();
            int first = raw.IndexOf("public static Button NativeTab(", StringComparison.Ordinal);
            Assert.True(first >= 0, "找不到 NativeTab 重载");
            string defaultTab = SourceLockKit.StripComments(
                SourceLockKit.ExtractMethodBody(raw, "public static Button NativeTab(", first));
            string customTab = SourceLockKit.StripComments(
                SourceLockKit.ExtractMethodBody(raw, "public static Button NativeTab(", first + 1));

            // ① 默认重载：参考图色对直传（贴图/tint/棕铜兜底三条路都收掉）
            Assert.Contains("NativePalette.TabGlassIdle, NativePalette.TabGlassActive);", defaultTab);
            Assert.DoesNotContain("GetVanillaSprite", defaultTab);
            Assert.DoesNotContain("Tint", defaultTab);
            // 文字不发白/不变色：默认重载不碰 tmpLabel.color
            Assert.DoesNotContain("tmpLabel.color", defaultTab);

            // ② 自定义色对重载（模式切换行 Mode* 色对）：底=纯色圆角图，外框=1px 空心环
            Assert.DoesNotContain("button_tab", customTab);
            Assert.Contains("var pure = RoundSprite(3f);", customTab);
            // 底=纯色圆角图（唯一一处）；外框=真 1px 空心环（中心 alpha=0）——
            // 页签底已 50% 透明，底板式外框会把木纹整片遮住（2026-12-08 三次口径）
            Assert.Equal(1, CountOf(customTab, "pure, Image.Type.Sliced,"));
            Assert.Contains("idleBg, pure, Image.Type.Sliced, true);", customTab);
            Assert.Contains("idleFrame, HollowSprite(3f, 1f), Image.Type.Sliced, false);", customTab);

            // ③ ColorBlock 四态一律白色系：配色只由 Image.color 承载，ColorBlock 只剩明暗乘法
            Assert.Contains("normalColor = p.White,", customTab);
            Assert.Contains("highlightedColor = Brighten(p.White, 1.16f),", customTab);
            Assert.Contains("pressedColor = Darken(p.White, 0.82f),", customTab);
            Assert.Contains("selectedColor = p.White,", customTab);
            Assert.Contains("disabledColor = p.White,", customTab);
            // ④ 页签字色由 DdTabButton 按态切（r37：未选中暖灰白 / 选中暖白近白），创建时即给未选中档
            Assert.Contains("fontSize, p.TabGlassIdleText,", customTab);
            // fix 批 1 · D-13：字色三元的**态色档**不变（未选中暖灰白 / 选中暖白），但外层加「外部钉色优先」守卫
            // （拒收红行 WarnRed 不能被态切换刷成米白）。故断言拆成两段：守卫 + 态色档原文。
            Assert.Contains("LabelText.color = K(PinLabelColor ? PinnedLabelColor", code);
            Assert.Contains(": (active ? p.TabGlassActiveText : p.TabGlassIdleText));", code);
            // 反向锁：页签字禁回深墨（夜里 litpanel 把木纹压黑，深墨字必消失）
            Assert.DoesNotContain("LabelText.color = K(active ? NativePalette.Accent : NativePalette.BodyText);", code);

            // ⑤ 两态上屏目标：常量即上屏值（K() 已线性化），±2/255
            // B31：页签底两常量已归 NativePaletteLegacy（角色界面冻结色板）⇒ 在 Legacy 类块里取值断言。
            string legacyCode = PaletteClass(code, "NativePaletteLegacy");
            AssertDisplayOnScreen(legacyCode, "TabIdleBg", 0x46, 0x4D, 0x53);
            AssertDisplayOnScreen(legacyCode, "TabActiveBg", 0x46, 0x3A, 0x1D);
            // 激活必须比未激活更暗且更暖（R 通道保满、G/B 压得更狠）
            Assert.True(0x3A < 0x4D, "激活 G 通道应低于未激活（更暗）");
            Assert.True(0x1D < 0x53, "激活 B 通道应低于未激活（更暗更饱和）");

            // ⑥ 不引入变体图（原版只有同一张 button_tab，且此处已完全不用）
            Assert.DoesNotContain("button_tab_hover", code);
            Assert.DoesNotContain("button_tab_selected", code);
        }

        [Fact]
        public void AppearancePreview_IsCutoutOverPanel_ChromeAlphaZeroButNodesKept()
        {
            // 尘 2026-12-08：中央预览的「角色直接显示在背景上、像抠出来一样」——
            // 底板 Frame、Bg 与四块 Vig* 暗角全部把颜色 α 归零（视觉移除），但节点/几何/射线面一律保留：
            // 只删装饰层、绝不动相机/RenderTexture/角色定位，预览不位移不缩放不变形。
            string code = File.ReadAllText(Path.Combine(RepoRoot(), "src", "CraftingTabAppearanceView.cs")).Replace("\r\n", "\n");
            Assert.Contains("private static void HidePreviewChrome(Transform plate, string childName)", code);
            Assert.Contains("HidePreviewChrome(plate, \"Frame\");", code);
            Assert.Contains("HidePreviewChrome(plate, \"Bg\");", code);
            Assert.Contains("img.color = new Color(c.r, c.g, c.b, 0f);", code);
            // 四块暗角节点仍在（只改颜色 α）：
            Assert.Contains("\"VigTop\"", code);
            Assert.Contains("\"VigBot\"", code);
            Assert.Contains("\"VigLeft\"", code);
            Assert.Contains("\"VigRight\"", code);
            Assert.Contains("var vignette = new Color(0f, 0f, 0f, 0f);", code);
            // 相机侧既有约定不变：透明清屏 + 只手动 Render（绝不进渲染管线）
            Assert.Contains("_cam.backgroundColor = new Color(0f, 0f, 0f, 0f);", code);
            Assert.Contains("_cam.enabled = false;", code);
            // 预览矩形仍是 RT 内缩 6px 的 2:3 框（删装饰层不动定位/尺寸）
            Assert.Contains("new Vector2(size.x - 6f, size.y - 6f), Color.white, false);", code);
        }

        [Fact]
        public void GlassFills_UseSingleAlphaSource_NoHandWrittenAlpha()
        {
            // 尘 2026-12-08 三次口径（推翻同日本轮早先的「大面积底一律不透明」与二次口径的 80%）：
            // 控件底一律 50% 透明（GlassAlpha=0.5）；边框 GlassEdgeAlpha=0.80 单独加实，轮廓靠边框而不靠底色，
            // 木纹与昼夜色必须透上来。旧结论成立的前提是「面板底=近黑纯色 + 背后 item_background 金 tint」；
            // 现在大底是原版木纹 + litpanel，透上来的正是要的底色，旧结论不再适用。
            string code = KitCode();
            // 旧纯色 token 仍是单参 DisplayHex（α 1.0）——它们只作缺贴图时的兜底，不改口径
            Assert.Contains("public static readonly Color PanelDark = DisplayHex(\"#25292C\");", code);
            Assert.Contains("public static readonly Color CardFill = DisplayHex(\"#171A1D\");", code);
            Assert.Contains("public static readonly Color SlotFill = DisplayHex(\"#282E31\");", code);
            Assert.DoesNotContain("PanelDark = DisplayHex(\"#25292C\", 0.96f);", code);
            // α 单源：两个常量必须存在且为 0.5（底）/ 0.80（边）
            Assert.Contains("public const float GlassAlpha = 0.50f;", code);
            Assert.Contains("public const float GlassEdgeAlpha = 0.80f;", code);
            // 玻璃底一律引用 GlassAlpha（含技能页 9 槽 / 6 骨槽运行时换色的四态）
            Assert.Contains("SlotGlassFill = new Color(0.10f, 0.10f, 0.11f, GlassAlpha);", code);
            Assert.Contains("CardGlassFill = new Color(0.13f, 0.13f, 0.14f, GlassAlpha);", code);
            Assert.Contains("TabGlassIdle = new Color(0.16f, 0.16f, 0.17f, GlassAlpha);", code);
            // 选中暖金：r37 改**深琥珀金 + 固定 α 0.92**（原 (1,0.72,0.15)α0.5 上屏是亮黄，白字只有 ≈2:1；
            // 与 ScrollListAlpha 同理：这一档刻意不跟 GlassAlpha 走，否则白字对比随全局 α 漂）
            Assert.Contains("TabGlassActive = new Color(0.55f, 0.35f, 0.06f, 0.92f);", code);
            Assert.DoesNotContain("TabGlassActive = new Color(1f, 0.72f, 0.15f, GlassAlpha);", code);
            // 列表底（技能页/属性页/工坊列表）：r37 由「浅灰米」翻成**半透深棕黑**（白字系口径）
            // 仍用**固定 α**（不引用 GlassAlpha）：信息密集区必须稳定，否则白字对比随全局 α 漂
            Assert.Contains("public const float ScrollListAlpha = 0.78f;", code);
            Assert.Contains("ScrollGlassFill = new Color(0.10f, 0.09f, 0.08f, ScrollListAlpha);", code);
            Assert.DoesNotContain("ScrollGlassFill = new Color(0.10f, 0.09f, 0.08f, GlassAlpha);", code);
            Assert.Contains("ActiveSlotBg = new Color(0.14f, 0.16f, 0.18f, GlassAlpha);", code);
            Assert.Contains("EmptySlotBg = new Color(0.09f, 0.10f, 0.12f, GlassAlpha);", code);
            Assert.Contains("SelectedSlotBg = new Color(0.28f, 0.22f, 0.10f, GlassAlpha);", code);
            Assert.Contains("DragSlotBg = new Color(0.36f, 0.27f, 0.10f, GlassAlpha);", code);
            // 边档：卡片/槽位边常量 + 帧赋值漏斗都走 GlassEdgeAlpha
            Assert.Contains("SlotShadowEdge = new Color(0.06f, 0.06f, 0.06f, GlassEdgeAlpha);", code);
            Assert.Contains("CardGlassEdge = new Color(0.05f, 0.05f, 0.06f, GlassEdgeAlpha);", code);
            Assert.Contains("TabIdleFrame = DisplayHex(\"#AD841E\", GlassEdgeAlpha);", code);
            Assert.Contains("DdUiKit.WithAlpha(color, DdUiKit.NativePalette.GlassEdgeAlpha)", code);
            // 反向：玻璃层旧裸 α 不得回归（0.60/0.80/0.62/0.92/0.96/1f 四态）
            Assert.DoesNotContain("SlotGlassFill = new Color(0.10f, 0.10f, 0.11f, 0.60f);", code);
            Assert.DoesNotContain("CardGlassFill = new Color(0.13f, 0.13f, 0.14f, 0.80f);", code);
            Assert.DoesNotContain("TabGlassIdle = new Color(0.16f, 0.16f, 0.17f, 0.62f);", code);
            Assert.DoesNotContain("EmptySlotBg = new Color(0.09f, 0.10f, 0.12f, 0.88f);", code);
            Assert.DoesNotContain("ActiveSlotBg = new Color(0.14f, 0.16f, 0.18f, 1f);", code);
        }

        [Fact]
        public void BoneCardStripButton_MatchesFuseBrightness()
        {
            // 尘 2026-12-08 第 3 条：骨卡「剥离」可用态要与「融合最佳」一样亮 ——
            // 文字与边框取同一档（TabActiveText / FrameHi），底色保留冷灰语义色相但提到同亮度。
            // 旧实现：FrameStrong（暗棕）+ TabIdleText（米灰）+ 暗灰底 (0.18,0.21,0.24)，上屏看着像 disabled。
            string appr = File.ReadAllText(Path.Combine(RepoRoot(), "src", "CraftingTabAppearanceView.cs")).Replace("\r\n", "\n");
            Assert.Contains("L.T(\"bone_strip_btn\"), true, DdUiKit.NativePaletteLegacy.StripBtnBg, DdUiKit.NativePaletteLegacy.FrameHi, DdUiKit.NativePaletteLegacy.TabActiveText);", appr);
            // 融合最佳仍是同一对（对照不得漂移，否则两边又不同亮）
            Assert.Contains("canFuse ? DdUiKit.NativePaletteLegacy.FrameHi : DdUiKit.NativePaletteLegacy.FrameWeak,", appr);
            Assert.Contains("canFuse ? DdUiKit.NativePaletteLegacy.TabActiveText : DdUiKit.NativePaletteLegacy.DisabledText);", appr);
            // 底色：r37 回退深冷灰（浅色档是 r35 配浅底用的，木纹+光照底上白字压不住浅色钮）；
            // α 仍走 GlassAlpha 单源
            string code = KitCode();
            Assert.Contains("StripBtnBg = new Color(0.18f, 0.21f, 0.24f, GlassAlpha);", code);
            Assert.DoesNotContain("StripBtnBg = new Color(0.70f, 0.74f, 0.80f", code);
            // 不可用两态：文字也用亮米（DisabledText 在 70% 玻璃底上与底色同亮度⇒看着像坏掉）
            Assert.Equal(2, CountOf(appr, "L.T(\"bone_strip_btn\"), false, DdUiKit.NativePaletteLegacy.DisabledBg, DdUiKit.NativePaletteLegacy.FrameWeak, DdUiKit.NativePaletteLegacy.TabIdleText);"));
            Assert.DoesNotContain("L.T(\"bone_strip_btn\"), false, DdUiKit.NativePaletteLegacy.DisabledBg, DdUiKit.NativePaletteLegacy.FrameWeak, DdUiKit.NativePaletteLegacy.DisabledText);", appr);
            // 锁定态仍走红字语义（不跟着提亮）
            Assert.Contains("L.T(\"bone_strip_btn\"), false, DdUiKit.NativePaletteLegacy.LockBtnBg, DdUiKit.NativePaletteLegacy.LockFrameColor, DdUiKit.NativePaletteLegacy.WarnText);", appr);
            // 左列入口钮不再借用剥离底色（否则会被一起提白）
            Assert.DoesNotContain("StripBtnBg, btnSprite", appr);
        }

        [Fact]
        public void BodyTextFamily_StaysLight_NoInkOnWoodPanels()
        {
            // r37（尘拍板终局口径）：面板底 = 原版木纹 + litpanel（夜里变黑）⇒ 文字整族必须是**白色系**；
            // 深墨 Ink* 常量只保留（可能还有浅色纸面场景），**任何木纹面板都不得再消费**（夜里必消失）。
            string code = KitCode();
            // ① 四个墨色常量仍在（保留但禁用；均走 DisplayHex 恒等口径）
            Assert.Contains("public static readonly Color InkText = DisplayHex(\"#2A2118\");", code);
            Assert.Contains("public static readonly Color InkDim = DisplayHex(\"#4A3E33\");", code);
            Assert.Contains("public static readonly Color InkGold = DisplayHex(\"#4A3005\");", code);
            Assert.Contains("public static readonly Color InkBlue = DisplayHex(\"#1E2A38\");", code);
            // ② 白色系整族（取值锁：改口径必须改这里，不允许静默漂移）
            Assert.Contains("public static readonly Color BodyText = new Color(0.949f, 0.949f, 0.949f, 1f);", code);   // #F2F2F2
            Assert.Contains("public static readonly Color ActiveText = new Color(0.96f, 0.90f, 0.74f, 1f);", code);
            Assert.Contains("public static readonly Color PassiveText = new Color(0.61f, 0.78f, 1f, 1f);", code);
            Assert.Contains("public static readonly Color Accent = Hex(\"#FFD98C\");", code);
            Assert.Contains("public static readonly Color DimText = DisplayHex(\"#D8D8D8\");", code);
            // ③ 全仓零 Ink* 消费（木纹面板一个都不能漏）
            string all = AllSrcText();
            Assert.DoesNotContain("NativePalette.InkText", all);
            Assert.DoesNotContain("NativePalette.InkDim", all);
            Assert.DoesNotContain("NativePalette.InkGold", all);
            Assert.DoesNotContain("NativePalette.InkRed", all);
            Assert.DoesNotContain("NativePalette.InkGood", all);

            // ④ 技能页 9 详情卡（T4′/J10 迁移）：魂环档案区 + 紧凑竖表已整块撤除，其「深底 + 白/亮字」配方由
            //    9 张 NativePanelCard 详情卡承接 —— 底 CardGlassFill / 空槽 EmptySlotBg（同一深色玻璃档），
            //    字整族亮色：标题按身份 Accent（真身）/ ActiveText（主动）/ PassiveText（被动），
            //    年份行 BodyText，介绍 DimText，数值+CD Num，空槽标题 Dim。
            //    原「两表底 = ScrollGlassFill」判据随宿主删除；ScrollGlassFill 的唯一消费者只剩属性页（下面保留）。
            string bone = File.ReadAllText(Path.Combine(RepoRoot(), "src", "CraftingTabBoneView.cs"));
            Assert.Contains("titleColor = DdUiKit.NativePaletteLegacy.Accent;", bone);        // 真身行亮金
            Assert.Contains("titleColor = DdUiKit.NativePaletteLegacy.ActiveText;", bone);    // 主动行
            Assert.Contains("titleColor = DdUiKit.NativePaletteLegacy.PassiveText;", bone);   // 被动行亮蓝
            Assert.Contains("DdUiKit.NativePaletteLegacy.BodyText, TextAnchor.MiddleLeft, false);", bone);   // 年份行白字
            Assert.Contains("DdUiKit.NativePaletteLegacy.DimText, TextAnchor.UpperLeft, false);", bone);     // 介绍
            Assert.Contains("DdUiKit.NativePaletteLegacy.Num, TextAnchor.UpperLeft, false);", bone);         // 数值 + CD 亮金
            Assert.Contains("card.Title.color = DdUiKit.K(DdUiKit.NativePaletteLegacy.Dim);", bone);         // 空槽灰字
            // 底：深色玻璃档（「亮字」判据的另一半；只锁字不锁底 = 放宽）
            Assert.Contains("card.Bg.color = DdUiKit.K(DdUiKit.NativePaletteLegacy.CardGlassFill);", bone);
            Assert.Equal(2, CountOf(bone, "card.Bg.color = DdUiKit.K(DdUiKit.NativePaletteLegacy.EmptySlotBg);"));
            // R6/J2 口径：六档年份色只上**边框**（万年档提亮下限在 Core RingCardBorderRules）；
            // 禁把它写到年份**文字**上 —— 万年档本体是墨黑 #09060F，一旦上文字就是「墨黑正文压深底」，
            // 正是本锁要防的失效模式（现态 card.Year.color 零命中，本条钉住它不许出现）。
            Assert.DoesNotContain("card.Year.color", bone);
            // J10：技能页零滚动框（档案/竖表两个滚动框随宿主删除）；反向锁：不得再出现深底/墨色
            Assert.DoesNotContain("ScrollGlassFill", bone);
            Assert.Contains("DdUiKit.NativePaletteLegacy.ScrollGlassFill", File.ReadAllText(Path.Combine(RepoRoot(), "src", "CraftingTabStatsView.cs")));
            Assert.DoesNotContain("ListDarkFill", bone);
            Assert.DoesNotContain("NativePalette.InkText", bone);
            Assert.DoesNotContain("NativePalette.InkBlue", bone);
            Assert.DoesNotContain("DarkenLineColors", bone);
            // 全仓不再有 ListDarkFill（常量本身已删）
            Assert.DoesNotContain("ListDarkFill", KitCode());
            // ScrollGlassFill 的标准配方注释必须在（后续界面照抄这条口径）
            Assert.Contains("标准列表底（全仓统一配方", Kit());   // 注释在源码面（KitCode 已剥注释）

            // ④ 属性明细（第 1 条尾单复核）：该区底实测 #79705F 中灰，方向是「提亮」而非压黑：
            // 名字列 White（4.89:1）不动，备注/数值换中灰底专用亮字（原 DimText 2.36 / Accent 2.83 不达标）
            string detail = Body("public static NativeDetailRow Create(");
            Assert.Contains("fontSize, DdUiKit.NativePaletteLegacy.White, TextAnchor.MiddleLeft", detail);
            Assert.Contains("noteFontSize, DdUiKit.NativePaletteLegacy.DetailNoteText, TextAnchor.MiddleLeft", detail);
            Assert.Contains("fontSize, DdUiKit.NativePaletteLegacy.DetailValueText, TextAnchor.MiddleRight", detail);
            Assert.DoesNotContain("NativePalette.DimText, TextAnchor.MiddleLeft", detail);
            Assert.DoesNotContain("NativePalette.Accent, TextAnchor.MiddleRight", detail);
            Assert.DoesNotContain("NativePalette.InkText, TextAnchor.MiddleLeft", detail);
            // 两个提亮常量（取值锁）
            Assert.Contains("public static readonly Color DetailNoteText = DisplayHex(\"#F5F2EB\");", code);
            Assert.Contains("public static readonly Color DetailValueText = DisplayHex(\"#FFF6E0\");", code);

            // ⑤ 影响面锁：NativeDetailRow.Create 只被属性页消费一次（否则改墨会污染其他深底页）
            Assert.Equal(1, CountOf(AllSrcText(), "NativeDetailRow.Create("));
        }

        [Fact]
        public void FourOverlayPanels_UseNewSkin_WoodGlassWhiteTextAndScrollFill()
        {
            // 尘 2026-12-08（r23）→ r37 口径 → B32 换肤第二轮新口径：觉醒 / 魂力精调 / 技能库治理 / 演出精调 四面板
            // 全部走统一标题条（card + cardBd 2px + 金标题左对齐）+ 面板平涂木底（工厂）+ 浅底墨字（UiReskin.Ink）。
            string[] panels = { "AwakenPanel", "TunePanel", "SkillLibraryAdminPanel", "PresentationTuningPanel" };
            for (int i = 0; i < panels.Length; i++)
            {
                string src = File.ReadAllText(Path.Combine(RepoRoot(), "src", panels[i] + ".cs"));
                Assert.Contains("DdUiKit.NewWoodCenteredPanel(", src);            // 面板底：工厂平涂 wood + woodDk 边
                Assert.DoesNotContain("DdUiKit.NewCenteredPanel(", src);          // 不再用深色 PanelDark 底
                Assert.Contains("DdUiKit.NewTitleBar(", src);                     // B32：统一标题条
                Assert.Contains("DdUiKit.UiReskin.Ink", src);                      // B32：木面字改深墨 ink
                Assert.DoesNotContain("new Color(1f, 0.72f, 0.32f", src);         // B32：硬编码橙标题已清除（木纹上 1.7:1）
            }

            // 玻璃卡片 / 玻璃按钮（觉醒、精调两个自建按钮的面板；B32：弹窗盒走 PaintDialogBox / 主次按钮走 Paint*Button）
            string awaken = File.ReadAllText(Path.Combine(RepoRoot(), "src", "AwakenPanel.cs"));
            Assert.Contains("DdUiKit.NewGlassPanel(", awaken);
            Assert.Contains("DdUiKit.NewGlassButton(", awaken);
            Assert.Contains("DdUiKit.PaintDialogBox(", awaken);
            Assert.Contains("DdUiKit.PaintPrimaryButton(", awaken);
            string tune = File.ReadAllText(Path.Combine(RepoRoot(), "src", "TunePanel.cs"));
            Assert.Contains("DdUiKit.NewGlassButton(", tune);
            Assert.Contains("DdUiKit.NewTitleBar(", tune);
            Assert.Contains("DdUiKit.PaintDialogBox(", tune);
            Assert.Contains("DdUiKit.UiReskin.Card", tune);            // 行卡片 = card 底

            // 两个列表页接 r38 独立面板列表底（ScrollWoodFill）+ 描边归零（B32 未改这两条）
            string lib = File.ReadAllText(Path.Combine(RepoRoot(), "src", "SkillLibraryAdminPanel.cs"));
            Assert.Contains("DdUiKit.NativePalette.ScrollWoodFill, plainEdge: true", lib);
            Assert.DoesNotContain("DdUiKit.NativePalette.ScrollGlassFill", lib);
            string pres = File.ReadAllText(Path.Combine(RepoRoot(), "src", "PresentationTuningPanel.cs"));
            Assert.Contains("DdUiKit.NativePalette.ScrollWoodFill, plainEdge: true", pres);
            Assert.DoesNotContain("DdUiKit.NativePalette.ScrollGlassFill", pres);

            // 反向锁（B32 改口径）：四面板不得再用旧深墨常量 NativePalette.Ink*（那套是 B31 占位、未预补偿）
            string[] inkTokens = { "NativePalette.InkText", "NativePalette.InkDim", "NativePalette.InkGold", "NativePalette.InkBlue" };
            for (int i = 0; i < panels.Length; i++)
            {
                string src = File.ReadAllText(Path.Combine(RepoRoot(), "src", panels[i] + ".cs"));
                for (int k = 0; k < inkTokens.Length; k++)
                    Assert.DoesNotContain(inkTokens[k], src);
            }

            // 标准列表配方（深底盒行仍走 BodyText/DimText/Accent）：B32 仅保留在深列表底上的行字
            Assert.Contains("? DdUiKit.NativePalette.Accent", lib);
            Assert.Contains("DdUiKit.NativePalette.DimText : DdUiKit.NativePalette.BodyText)", lib);
            Assert.Contains("DdUiKit.NativePalette.ScrollWoodFill, plainEdge: true", lib);
            Assert.Contains("12, DdUiKit.NativePalette.BodyText, TextAnchor.MiddleLeft, false);", pres);
            Assert.Contains("10, DdUiKit.NativePalette.DimText, TextAnchor.MiddleLeft, false);", pres);
        }

        [Fact]
        public void EntryTabLabelColor_FollowsMode_FromClonedVanillaColors()
        {
            // 尘 2026-12-08（r20）：「角色」入口钮是原版页签行的第 3 颗，字色必须与原版「当前/非当前」同约定：
            // 进角色页 = 当前页签（金）／回工艺合成 = 非当前页签（灰）。两档色都来自建造时的现场克隆。
            string host = File.ReadAllText(Path.Combine(RepoRoot(), "src", "CraftingTabHost.cs"));

            // ① 两档色字段存在，且默认值是中性白（不是写死的原版色）
            Assert.Contains("private Color _entryColorCurrent = Color.white;", host);
            Assert.Contains("private Color _entryColorIdle = Color.white;", host);

            // ② 克隆时从模板／取色源各自接出（当前色 ← m_tabCraft，非当前色 ← m_tabUpgrade）
            Assert.Contains("Button entryTemplate = gui.m_tabCraft != null ? gui.m_tabCraft : gui.m_tabUpgrade;", host);
            Assert.Contains("Button entryColorSrc = gui.m_tabCraft != null ? gui.m_tabUpgrade : gui.m_tabCraft;", host);
            Assert.Contains("out entryColorCurrent, out entryColorIdle);", host);
            Assert.Contains("_entryColorCurrent = entryColorCurrent;", host);
            Assert.Contains("_entryColorIdle = entryColorIdle;", host);

            // ③ 模式切换点双向切字色（正：character=true 取 current；反：false 取 idle）
            string mode = SourceLockKit.ExtractMethodBody(host, "private void UpdateModeVisuals()");
            Assert.Contains("if (_charEntryLabel != null) _charEntryLabel.color = character ? _entryColorCurrent : _entryColorIdle;", mode);

            // ④ 反向锁：宿主文件里不得出现写死的原版字色（金色 / 灰色）
            string hostCode = SourceLockKit.StripComments(host);   // 反向锁看代码面（注释里允许写原版色号做说明）
            Assert.DoesNotContain("FFB75C", hostCode);
            Assert.DoesNotContain("D8D8D8", hostCode);
        }

        [Fact]
        public void RightViewBackdrop_IsOpaqueCardFill_NoWoodTimesBronze()
        {
            // 右区子视图容器底：原 K(Bronze α0.5) × PanelSprite 木纹是全仓最后一处「木纹 × 棕铜」叠乘，
            // 右区大面积暖棕即来自此。改 CardFill + RoundSprite（与 NativeScrollBox 同法）。
            string host = File.ReadAllText(Path.Combine(RepoRoot(), "src", "CraftingTabHost.cs")).Replace("\r\n", "\n");
            // 尘口径：子页不自建背景，只留全透明射线面吞点击
            Assert.Contains("img.color = DdUiKit.K(new Color(0f, 0f, 0f, 0f));", host);
            Assert.DoesNotContain("DdUiKit.NativePalette.CardFill);", host);
            // 子页只留全透明射线面，不挂任何贴图（限 BuildRightView 方法体：新增的原版风入口钮会用 img.sprite）
            Assert.DoesNotContain("img.sprite =", SourceLockKit.ExtractMethodBody(host, "private RectTransform BuildRightView("));
            // 反向：木纹 × 棕铜的旧组合不得回来
            Assert.DoesNotContain("DdUiKit.NativePalette.Bronze.b, 0.5f)", host);
            Assert.DoesNotContain("img.sprite = DdUiKit.PanelSprite();", host);
            // 射线规则不变：容器底仍吞掉底层残余点击
            Assert.Contains("img.raycastTarget = true;", host);
        }

        [Fact]
        public void ModeRow_Interactable_FollowsSubTabConvention()
        {
            // 当前模式页签 = interactable=false（DdTabButton 走 Disabled=激活态），另一颗保持可点。
            // 旧写法两处都反了：当前模式页签拿到 Idle 色且仍可点、另一颗拿到 Active 色却被禁用。
            string host = File.ReadAllText(Path.Combine(RepoRoot(), "src", "CraftingTabHost.cs")).Replace("\r\n", "\n");
            string mode = SourceLockKit.StripComments(
                SourceLockKit.ExtractMethodBody(host, "private void UpdateModeVisuals()"));
            Assert.Contains("if (_modeCraftBtn != null) _modeCraftBtn.interactable = character;", mode);
            Assert.Contains("if (_modeCharBtn != null) _modeCharBtn.interactable = !character;", mode);
            // 与子页签同构（同一约定单源，防再次反向）
            string charTab = SourceLockKit.StripComments(
                SourceLockKit.ExtractMethodBody(host, "private void UpdateCharTabVisuals()"));
            Assert.Contains("_tabAppearanceBtn.interactable = active != CharTab.Appearance;", charTab);
            // 文字色口径不变：选中 = ActiveText
            Assert.Contains("SetNativeTabLabel(_modeCharLabel, character,", mode);
            // 探针目录也必须跟同一约定：旧值 ExpectTabSelectedInverse 把这条 bug 当成正确口径钉住了，
            // 改成正常约定后 uiprobe 才判 ok（反了会报「选中页签还能再点」）
            string catalog = File.ReadAllText(Path.Combine(RepoRoot(), "src", "Core", "UiProbeCatalog.cs")).Replace("\r\n", "\n");
            Assert.Contains("\"charsheet.mode.craft\", \"charsheet\", UiProbeCategory.RealTab, \"A\", ExpectTabSelected,", catalog);
            Assert.Contains("\"charsheet.mode.char\", \"charsheet\", UiProbeCategory.RealTab, \"A\", ExpectTabSelected,", catalog);
            Assert.DoesNotContain("\"charsheet.mode.char\", \"charsheet\", UiProbeCategory.RealTab, \"A\", ExpectTabSelectedInverse", catalog);
        }

        [Fact]
        public void CharSheetTabs_KeepLightTextOnDarkFill()
        {
            // 尘口径 2026-12-08：页签/模式钮 = 半透明深灰底（未激活）+ 暖金底（激活），字一律橙→亮金。
            // 两态都必须用 TabGlass* 字色（深底/黄底上都要读得出）。
            string host = File.ReadAllText(Path.Combine(RepoRoot(), "src", "CraftingTabHost.cs")).Replace("\r\n", "\n");
            Assert.Equal(5, CountOf(host, "DdUiKit.NativePaletteLegacy.TabGlassIdleText, DdUiKit.NativePaletteLegacy.TabGlassActiveText);"));
            // 旧 Mode* 字色pair 已退出宿主（模式行与子页签统一玻璃口径）
            Assert.DoesNotContain("DdUiKit.NativePalette.ModeIdleText, DdUiKit.NativePalette.ModeActiveText", host);

            string stats = File.ReadAllText(Path.Combine(RepoRoot(), "src", "CraftingTabStatsView.cs")).Replace("\r\n", "\n");
            Assert.Contains("? DdUiKit.NativePaletteLegacy.TabActiveText", stats);
            Assert.Contains(": DdUiKit.NativePaletteLegacy.TabIdleText);", stats);
        }

        [Fact]
        public void K_StaysSingleSourceLinearization()
        {
            string code = KitCode();
            string body = Body("public static Color K(Color c)");
            Assert.Contains("Mathf.Pow(Mathf.Clamp01(c.r), 2.2f),", body);
            Assert.Contains("Mathf.Pow(Mathf.Clamp01(c.g), 2.2f),", body);
            Assert.Contains("Mathf.Pow(Mathf.Clamp01(c.b), 2.2f),", body);
            Assert.Equal(3, CountOf(body, "Mathf.Pow(Mathf.Clamp01("));
            // 全文件「按 R/G/B 通道线性化」的 2.2 句只有 K 这一份（SheenTexture 的 Clamp01(1f - d) 不在此列）
            Assert.Equal(3, CountOf(code, "Mathf.Pow(Mathf.Clamp01(c."));
        }

        // ============================================================================================
        // 助手（注释剥离 / 方法体抽取 / 字面量扫描都走 tests/SourceLockKit 单源实现）
        // ============================================================================================

        private static string Kit()
        {
            return File.ReadAllText(Path.Combine(RepoRoot(), "src", KitFile)).Replace("\r\n", "\n");
        }

        private static string KitCode()
        {
            return SourceLockKit.StripComments(Kit());
        }

        private static string Body(string signature)
        {
            return SourceLockKit.StripComments(SourceLockKit.ExtractMethodBody(Kit(), signature));
        }

        /// <summary>方法签名 + 方法体整块（查默认参数/开关时用；Body 不含形参表）。</summary>
        private static string MethodWithSignature(string signature)
        {
            return SourceLockKit.StripComments(SourceLockKit.ExtractMethodBlockIncludingSignature(Kit(), signature));
        }

        /// <summary>全 src（含 DdUiKit.cs）剥注释后的文本。</summary>
        private static string AllSrcText()
        {
            return ScanSrc(null);
        }

        /// <summary>除 DdUiKit.cs 以外的 src 文本（剥注释、跳过 bin/obj）。</summary>
        private static string AllSrcTextExceptKit()
        {
            return ScanSrc(KitFile);
        }

        private static string ScanSrc(string skipFileName)
        {
            string srcRoot = Path.Combine(RepoRoot(), "src");
            var sb = new System.Text.StringBuilder();
            foreach (string file in Directory.GetFiles(srcRoot, "*.cs", SearchOption.AllDirectories))
            {
                string norm = file.Replace('\\', '/');
                if (norm.Contains("/bin/") || norm.Contains("/obj/")) continue;
                if (skipFileName != null && string.Equals(Path.GetFileName(file), skipFileName, StringComparison.Ordinal)) continue;
                sb.Append(SourceLockKit.StripComments(File.ReadAllText(file).Replace("\r\n", "\n")));
                sb.Append('\n');
            }
            Assert.True(sb.Length > 1000, "src 扫描结果异常（文本过短）");
            return sb.ToString();
        }

        private static int CountOf(string text, string needle)
        {
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(needle)) return 0;
            int n = 0, i = 0;
            while ((i = text.IndexOf(needle, i, StringComparison.Ordinal)) >= 0)
            {
                n++;
                i += needle.Length;
            }
            return n;
        }

        /// <summary>恰 1 处字面量（封死同值重复；换值覆盖由 AssertSingleAssignment 负责）。</summary>
        private static void AssertExactlyOnce(string text, string needle)
        {
            int n = CountOf(text, needle);
            Assert.True(n == 1, "「" + needle + "」应恰 1 处（实际 " + n + " 处）");
        }

        /// <summary>
        /// 指定靶面内「lhs = …」恰 1 次赋值，且该次值逐字等于冻结口径：
        /// 多出任何第二条赋值（哪怕换成别的数）都会红，这才是「保留原句 + 事后追加覆盖」的真正拦网。
        /// </summary>
        private static void AssertSingleAssignment(string text, string lhs, string expected)
        {
            Assert.Contains(expected, text);
            int n = CountOf(text, lhs + " =");
            Assert.True(n == 1, "「" + lhs + "」应恰 1 次赋值（实际 " + n + " 次）——多出即事后覆盖");
        }

        /// <summary>
        /// B31：取指定调色板类（"NativePalette" 换肤新值 / "NativePaletteLegacy" 角色冻结旧值）的类体（剥注释后）。
        /// </summary>
        private static string PaletteClass(string code, string className)
        {
            string head = "public static class " + className + "\n";
            int start = code.IndexOf(head, StringComparison.Ordinal);
            Assert.True(start >= 0, "找不到调色板类：" + className);
            string next = className == "NativePalette" ? "public sealed class UiSkinPalette" : "public static class NativePalette";
            int end = code.IndexOf(next, start + head.Length, StringComparison.Ordinal);
            Assert.True(end > start, "找不到调色板类结尾：" + className);
            return code.Substring(start, end - start);
        }

        /// <summary>解析「field = DisplayHex("#RRGGBB")」常量，断言常量逐通道等于目标上屏色（±2/255）。</summary>
        private static void AssertDisplayOnScreen(string code, string field, int r, int g, int b)
        {
            string anchor = field + " = DisplayHex(\"#";
            int i = code.IndexOf(anchor, StringComparison.Ordinal);
            Assert.True(i >= 0, "找不到常量定义：" + field + " = DisplayHex(\"#RRGGBB\")");
            i += anchor.Length;
            Assert.True(i + 6 <= code.Length, "常量色值过短：" + field);
            string hex = code.Substring(i, 6);
            int cr = Convert.ToInt32(hex.Substring(0, 2), 16);
            int cg = Convert.ToInt32(hex.Substring(2, 2), 16);
            int cb = Convert.ToInt32(hex.Substring(4, 2), 16);
            AssertOnScreen(field, cr, cg, cb, r, g, b);
        }

        /// <summary>上屏值断言：常量即上屏值（K() 已线性化，端内实测），直接逐通道比对，容差 ±2/255。</summary>
        private static void AssertOnScreen(string field, int cr, int cg, int cb, int r, int g, int b)
        {
            Assert.True(Math.Abs(cr - r) <= 2, field + " R 通道与参考图上屏值不一致：常量 " + cr + "，目标 " + r);
            Assert.True(Math.Abs(cg - g) <= 2, field + " G 通道与参考图上屏值不一致：常量 " + cg + "，目标 " + g);
            Assert.True(Math.Abs(cb - b) <= 2, field + " B 通道与参考图上屏值不一致：常量 " + cb + "，目标 " + b);
        }

        /// <summary>颜色等单点赋值：存在且恰 1 处。</summary>
        private static void AssertContainsOnce(string text, string needle)
        {
            AssertExactlyOnce(text, needle);
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
