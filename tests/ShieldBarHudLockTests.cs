using System;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 护盾 HUD 金框化 + 残留数字缺陷源码锁（纯源码锁，不引 Unity/BepInEx）：
    /// 1) 残留数字 60：盾归零必须隐藏 holder **且清空盾值文本**（历史缺陷：数字曾与条平级，只关条不关字）；
    /// 2) 盾值数字必须挂在 holder 之下（随 holder 一起隐藏）；且走**世界空间正立摆放**（LayoutTextUpright）：
    ///    世界旋转钉 identity + **双包围盒**（轨道 track 定横向与尺寸、金色区 holder 定竖向顶沿）——
    ///    原版血条轨道子树自带 Z 轴旋转，数字继承旋转会横躺 90°（本机真机截图已证实）；
    ///    数字曾贴条底、与原版 TMP 血量数字挤成一团，故竖向基准改取金色区上沿；
    /// 3) 四层绘制序锁：Text（垫底）→ Fill（高透明薄纱）→ Sheen（条内鎏金流光）→ Border（空心金框最上层）；
    /// 3b) 流光层：程序**斜向非对称**光带贴图（Repeat + 四维参数缓存，禁每帧新建）+ RawImage 拉伸铺满 holder + uvRect 滚动；
    ///     驱动组件走 Time.unscaledDeltaTime 且相位/呼吸算术单源到 ShieldSheenRules（v3.1：掠光匀速、wrap 走 WrapPhase 单源，不得回退到 EaseSweep / 速度起伏）；
    /// 4) 金框走 HollowSprite 空心九宫格 + Sliced，中心透明；薄纱走 RoundSprite + ShieldFillAlpha；
    /// 5) 色彩一律 DdUiKit.K() 口径（禁裸 color 赋值）；
    /// 6) 探针口径锁：DebugInfo 四字段格式不变、隐藏态 barWidth 回退 0（dd_shieldbar / 回归 F05 依赖）。
    /// 断言前统一先剔除注释（仓库教训：注释里写着同样字样会误命中）；方法体提取失败时显式失败，
    /// 绝不静默通过（防花括号截断债造成假绿）。
    /// </summary>
    public sealed class ShieldBarHudLockTests
    {
        private const string OverlayFile = "ShieldBarOverlay.cs";
        private const string UiKitFile = "DdUiKit.cs";
        private const string SheenFlowFile = "ShieldSheenFlow.cs";

        // ---------- 1. 残留数字缺陷：隐藏即清空文本 ----------

        [Fact]
        public void HideHolder_ClearsShieldText()
        {
            string src = StripComments(ReadSource("src", OverlayFile));
            string body = ExtractMethodBody(src, "private static void HideHolder()");
            Assert.NotEmpty(body);

            // 缺陷本体：只 SetActive(false) 不清文本 → 盾归零后残留上次数值（技能盾值几乎都是 60）。
            // 两条锁：文本清空 + holder 隐藏，缺一即为缺陷回归
            Assert.Contains("s_text.text = string.Empty;", Squeeze(body));
            Assert.Contains("s_holder.SetActive(false);", Squeeze(body));
        }

        [Fact]
        public void Tick_HiddenBranch_ComesFromSingleSourceView()
        {
            string src = StripComments(ReadSource("src", OverlayFile));
            string body = ExtractMethodBody(src, "public static void Tick(Player player, SoulState soul)");
            Assert.NotEmpty(body);
            string flat = Squeeze(body);

            // 显隐/比例/文本三件套全都来自 Core 单源纯函数（隐藏即空文本的不变量在 Core 侧由 xUnit 钉死）
            Assert.Contains("HudViewModel.ComputeShieldHud(", flat);
            Assert.Contains("if (!view.Visible)", flat);
            Assert.Contains("HideHolder();", flat);
            Assert.Contains("s_text.text = view.Text;", flat);

            // 反向锁：不得退回「只判盾值、文本另写」的旧写法
            Assert.DoesNotContain("if (shield <= 0f)", flat);
            Assert.DoesNotContain("HudViewModel.FormatShieldText(", flat);
        }

        [Fact]
        public void ShieldText_IsChildOfHolder()
        {
            string src = StripComments(ReadSource("src", OverlayFile));
            string body = Squeeze(ExtractMethodBody(src, "private static void Rebuild(Hud hud)"));
            Assert.NotEmpty(body);

            // 数字必须是 holder（rt）的子物体：随 holder 一起隐藏
            Assert.Contains("DdUiKit.NewText( rt, \"DouluoDalu_ShieldText\",", body);
            Assert.Contains("s_text = text;", body);

            // 反向锁：旧实现把数字平级挂到原版血条容器 parent 下（独立显隐 → 残留数字的根因）
            Assert.DoesNotContain("textGo.transform.SetParent(parent", body);
            Assert.DoesNotContain("DdUiKit.NewText( parent,", body);
        }

        // ---------- 2. 盾值数字布局：金色区顶部居中 + 描边投影 ----------

        [Fact]
        public void ShieldText_AnchoredTopCenterInsideGoldenArea()
        {
            string src = StripComments(ReadSource("src", OverlayFile));
            string body = Squeeze(ExtractMethodBody(src, "private static void Rebuild(Hud hud)"));
            Assert.NotEmpty(body);

            // UGUI 居中铁律：anchor 与 pivot 必须同步为 (0.5,1)（顶中），否则只有一侧居中；
            // 偏移取负 = 从金色区上沿往下内缩（ShieldTextTopOffset 单源）
            Assert.Contains(
                "DdUiKit.NewText( rt, \"DouluoDalu_ShieldText\", new Vector2(0.5f, 1f), new Vector2(0.5f, 1f)," +
                " new Vector2(0f, -ShieldTextTopOffset),",
                body);
            // 垂直贴金色区上沿 → 顶对齐文本锚 + 顶部内缩常量单源（数字从顶部往下排）
            Assert.Contains("TextAnchor.UpperCenter", body);

            // 反向锁：贴条底旧语义（LowerCenter + 底中 anchor/pivot + 正底部偏移）不得回归
            Assert.DoesNotContain("TextAnchor.LowerCenter", body);
            Assert.DoesNotContain("new Vector2(0.5f, 0f), new Vector2(0.5f, 0f)", body);
            Assert.DoesNotContain("new Vector2(0f, ShieldTextTopOffset)", body);

            // 反向锁：旧的条左上角外侧位置不得复现
            Assert.DoesNotContain("TextAnchor.LowerLeft", body);
            Assert.DoesNotContain("new Vector2(0f, 1f), new Vector2(0f, 0f), new Vector2(0f, 2f)", body);
            Assert.DoesNotContain("new Vector2(120f, 16f)", body);
        }

        [Fact]
        public void ShieldText_HasOutlineAndDeepShadow()
        {
            string src = StripComments(ReadSource("src", OverlayFile));
            string rebuild = Squeeze(ExtractMethodBody(src, "private static void Rebuild(Hud hud)"));
            string addShadow = Squeeze(ExtractMethodBody(src, "private static void AddShadow(Text t)"));
            Assert.NotEmpty(rebuild);
            Assert.NotEmpty(addShadow);

            // 仿原版血量数字三件套：亮色字（NewText 内走 K）+ 深描边 + 深投影
            Assert.Contains("DdUiKit.AddOutline(text, 0.85f);", rebuild);
            Assert.Contains("AddShadow(text);", rebuild);
            Assert.Contains("t.gameObject.AddComponent<Shadow>();", addShadow);
            Assert.Contains("shadow.effectColor = DdUiKit.K(ShieldTextShadowColor);", addShadow);
            Assert.Contains("shadow.effectDistance = new Vector2(1.5f, -1.5f);", addShadow);
        }

        // ---------- 3. 六层绘制序：Text（底）→ Fill → Halo → Mid → Core → Border（顶） ----------

        [Fact]
        public void Rebuild_RenderOrder_TextThenFillThenThreeSheensThenBorder()
        {
            string src = StripComments(ReadSource("src", OverlayFile));
            string body = ExtractMethodBody(src, "private static void Rebuild(Hud hud)");
            Assert.NotEmpty(body);

            int textAt = body.IndexOf("\"DouluoDalu_ShieldText\"", StringComparison.Ordinal);
            int fillAt = body.IndexOf("\"DouluoDalu_ShieldFill\"", StringComparison.Ordinal);
            int haloAt = body.IndexOf("\"DouluoDalu_ShieldSheenHalo\"", StringComparison.Ordinal);
            int midAt = body.IndexOf("\"DouluoDalu_ShieldSheenMid\"", StringComparison.Ordinal);
            int coreAt = body.IndexOf("\"DouluoDalu_ShieldSheenCore\"", StringComparison.Ordinal);
            int borderAt = body.IndexOf("\"DouluoDalu_ShieldBorder\"", StringComparison.Ordinal);

            // UGUI 按兄弟（创建）顺序绘制：先创建的在底下被后创建的盖住
            Assert.True(textAt >= 0, "未找到盾值数字创建点");
            Assert.True(fillAt > textAt, "薄纱必须建在数字之后（数字要垫在薄纱与金框之下）");
            Assert.True(haloAt > fillAt, "底晕层必须建在薄纱之后（要盖在金色薄纱之上才看得见）");
            Assert.True(midAt > haloAt, "中层必须建在底晕之后（中层压底晕）");
            Assert.True(coreAt > midAt, "核心带必须建在中层之后（核芯压中层）");
            Assert.True(borderAt > coreAt, "空心金框必须建在三层流光之后（金框压最上层，流光不得糊边）");

            // 反向锁：不得在创建后再用 SetAsFirstSibling / SetAsLastSibling / SetSiblingIndex 暗中换序，
            // 否则「创建序即绘制序」的约束被绕过，上面六条创建点位置断言变成假绿
            Assert.DoesNotContain("SetAsFirstSibling", body);
            Assert.DoesNotContain("SetAsLastSibling", body);
            Assert.DoesNotContain("SetSiblingIndex", body);
        }

        // ---------- 4. 金框走空心九宫格、薄纱走高透明金 ----------

        [Fact]
        public void Holder_IsPlainContainerAndChildrenInheritLayer()
        {
            string src = StripComments(ReadSource("src", OverlayFile));
            string body = Squeeze(ExtractMethodBody(src, "private static void Rebuild(Hud hud)"));
            Assert.NotEmpty(body);

            // holder 本体不得带 Image（旧实现把条画在 holder 上，与数字同层→层级不可分层）
            Assert.DoesNotContain("go.AddComponent<Image>()", body);
            // 三个原有子物体逐个继承 holder 层（防原版 HUD 画布走相机层掩码时子节点被剔除）
            Assert.Contains("text.gameObject.layer = go.layer;", body);
            Assert.Contains("fill.gameObject.layer = go.layer;", body);
            Assert.Contains("border.gameObject.layer = go.layer;", body);
            // 三层流光各自也必须继承 holder 层（漏了会随相机层掩码被静默剔除，只在本机看不见）：
            // v2 三层共用 CreateSheenLayer 工厂，层拷贝写在工厂里，故此处锁「工厂被 Rebuild 调三次」+ 工厂内的层拷贝
            Assert.Contains("var halo = CreateSheenLayer(rt, \"DouluoDalu_ShieldSheenHalo\",", body);
            Assert.Contains("var mid = CreateSheenLayer(rt, \"DouluoDalu_ShieldSheenMid\",", body);
            Assert.Contains("var core = CreateSheenLayer(rt, \"DouluoDalu_ShieldSheenCore\",", body);
            string factory = Squeeze(ExtractMethodBody(src, "private static RawImage CreateSheenLayer("));
            Assert.Contains("layer.gameObject.layer = parent.gameObject.layer;", factory);
        }

        [Fact]
        public void Border_UsesHollowSpriteSlicedStretchAnchors()
        {
            string src = StripComments(ReadSource("src", OverlayFile));
            string body = Squeeze(ExtractMethodBody(src, "private static void Rebuild(Hud hud)"));
            Assert.NotEmpty(body);

            // 金框按 (0,0)-(1,1) 跟随 holder 宽度拉伸（盾条随盾量伸缩即靠此）
            Assert.Contains(
                "DdUiKit.NewHollowImage( rt, \"DouluoDalu_ShieldBorder\", new Vector2(0f, 0f), new Vector2(1f, 1f),",
                body);
            // 厚度/圆角走类顶常量（端内验收微调项单源）
            Assert.Contains("ShieldBorderColor, ShieldCornerRadius, ShieldBorderThickness, false);", body);
        }

        [Fact]
        public void Fill_UsesRoundSpriteWithFillAlpha()
        {
            string src = StripComments(ReadSource("src", OverlayFile));
            string body = Squeeze(ExtractMethodBody(src, "private static void Rebuild(Hud hud)"));
            Assert.NotEmpty(body);

            Assert.Contains("DdUiKit.NewImage( rt, \"DouluoDalu_ShieldFill\",", body);
            Assert.Contains("ShieldFillColor, DdUiKit.RoundSprite(ShieldCornerRadius), Image.Type.Sliced, false);", body);
            Assert.Contains("new Vector2(0f, height),", body);
        }

        [Fact]
        public void Fill_LeftMiddleAnchorAndPivot_BorderFollowsHolder()
        {
            string src = StripComments(ReadSource("src", OverlayFile));
            string body = Squeeze(ExtractMethodBody(src, "private static void Rebuild(Hud hud)"));
            Assert.NotEmpty(body);

            // ADV-4 锚点锁：薄纱必须左缘起锚、垂直居中（anchor==pivot==(0,0.5)），宽度才只向右长；
            // 且锚点后紧跟锚点偏移 Vector2.zero——否则薄纱相对 holder 被静默位移
            Assert.Contains(
                "DdUiKit.NewImage( rt, \"DouluoDalu_ShieldFill\", new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), Vector2.zero,",
                body);
            // holder 自身锚点偏移归零：继承原版条锚点/枢轴后不额外平移（防整层被静默推离血条）
            Assert.Contains("rt.anchoredPosition = Vector2.zero;", body);
        }

        [Fact]
        public void Colors_DeriveFromNativeGoldAndGoThroughK()
        {
            string src = StripComments(ReadSource("src", OverlayFile));
            string flat = Squeeze(src);

            // 金色单源：不外写第二份金色字面量，从 DdUiKit.NativePaletteLegacy.Gold（亮金 0.95/0.83/0.52）派生
            Assert.Contains(
                "private static readonly Color ShieldBorderColor = new Color(DdUiKit.NativePaletteLegacy.Gold.r, DdUiKit.NativePaletteLegacy.Gold.g, DdUiKit.NativePaletteLegacy.Gold.b, 1f);",
                flat);
            Assert.Contains(
                "private static readonly Color ShieldFillColor = new Color(DdUiKit.NativePaletteLegacy.Gold.r, DdUiKit.NativePaletteLegacy.Gold.g, DdUiKit.NativePaletteLegacy.Gold.b, ShieldFillAlpha);",
                flat);

            // 反向锁：偏橙红的 PanelGold（0.92/0.55/0.20）不得回归——真机看它就是一条橙边不是金边；
            // 也不得绕开单源写裸金色字面量
            Assert.DoesNotContain("PanelGold", src);
            Assert.DoesNotContain("new Color(0.92f, 0.55f, 0.20f", flat);

            // 反向锁：Image.color 一律由 DdUiKit 工厂内部 K()，禁止直接裸赋值（会漏线性化 → 偏亮泛白）
            Assert.DoesNotContain(".color = ShieldBorderColor;", src);
            Assert.DoesNotContain(".color = ShieldFillColor;", src);
            Assert.DoesNotContain(".color = ShieldTextColor;", src);
        }

        [Fact]
        public void TuningConstants_HaveSingleSourceDeclarations()
        {
            string raw = ReadSource("src", OverlayFile);
            string src = StripComments(raw);

            Assert.Contains("private const float ShieldBorderThickness = 2f;", src);
            Assert.Contains("private const float ShieldCornerRadius = 4f;", src);
            Assert.Contains("private const float ShieldFillAlpha = 0.18f;", src);
            Assert.Contains("private const int ShieldTextFontSize = 12;", src);
            Assert.Contains("private const float ShieldTextTopOffset = 2f;", src);
            // 三层流光调参必须同样是类顶常量（改观感只改一行，不在建层代码里藏魔法数字）
            Assert.Contains("private const float SheenAxisDeadZone = 0.1f;", src);
            // halo：对称柔晕（lead = trail = 1.4）、不斜、最慢
            Assert.Contains("private const float SheenHaloLeadExponent = 1.4f;", src);
            Assert.Contains("private const float SheenHaloTrailExponent = 1.4f;", src);
            Assert.Contains("private const float SheenHaloStreak = 0.1f;", src);
            Assert.Contains("private const float SheenHaloSlope = 0f;", src);
            Assert.Contains("private const float SheenHaloPeriod = 3f;", src);
            Assert.Contains("private const float SheenHaloPhaseOffset = 0f;", src);
            Assert.Contains("private const float SheenHaloGoldScale = 0.85f;", src);
            Assert.Contains("private const float SheenHaloAlpha = 0.12f;", src);
            // mid：中度非对称（lead 7.0 锐头 / trail 2.5 长拖尾）+ 斜向 0.35
            Assert.Contains("private const float SheenMidLeadExponent = 7f;", src);
            Assert.Contains("private const float SheenMidTrailExponent = 2.5f;", src);
            Assert.Contains("private const float SheenMidStreak = 0.3f;", src);
            Assert.Contains("private const float SheenMidSlope = 0.35f;", src);
            Assert.Contains("private const float SheenMidPeriod = 2f;", src);
            Assert.Contains("private const float SheenMidPhaseOffset = 0.37f;", src);
            Assert.Contains("private const float SheenMidBrighten = 1.05f;", src);
            Assert.Contains("private const float SheenMidAlpha = 0.3f;", src);
            // core：强非对称（lead 12 锐头 / trail 1.2 长拖尾）+ 最斜 0.55 + 白热 lerp 0.65
            Assert.Contains("private const float SheenCoreLeadExponent = 12f;", src);
            Assert.Contains("private const float SheenCoreTrailExponent = 1.2f;", src);
            Assert.Contains("private const float SheenCoreStreak = 0.8f;", src);
            Assert.Contains("private const float SheenCoreSlope = 0.55f;", src);
            Assert.Contains("private const float SheenCorePeriod = 1.4f;", src);
            Assert.Contains("private const float SheenCorePhaseOffset = 0.71f;", src);
            Assert.Contains("private const float SheenCoreWhitening = 0.65f;", src);
            Assert.Contains("private const float SheenCoreAlpha = 0.55f;", src);
            // 方向锁（数值级，非文本级）：lead 侧 = 流动方向前方 = 锐利光头，trail 侧 = 后方长拖尾，
            //   而指数越大 = 越陡越窄、越小 = 越缓越长 → mid/core 必须 lead > trail（彗星形，前锐后拖）；
            //   halo 是不该有方向感的对称光池，两侧必须相等。
            //   把两组数字对调回旧口径（前缓后陡 = 倒流）时，这条锁会真红，不只是文本锁兜底。
            Assert.True(ConstFloat(src, "SheenMidLeadExponent") > ConstFloat(src, "SheenMidTrailExponent"),
                "mid 必须前锐后拖：lead 指数必须大于 trail 指数");
            Assert.True(ConstFloat(src, "SheenCoreLeadExponent") > ConstFloat(src, "SheenCoreTrailExponent"),
                "core 必须前锐后拖：lead 指数必须大于 trail 指数");
            Assert.Equal(ConstFloat(src, "SheenHaloLeadExponent"), ConstFloat(src, "SheenHaloTrailExponent"));
            Assert.Contains("private const float ShieldBurstEpsilon = 0.01f;", src);
            // 反向锁：v1 的单层参数（单周期 + 单 alpha + 单提亮）不得回归
            Assert.DoesNotContain("SheenFlowPeriod", src);
            Assert.DoesNotContain("ShieldSheenAlpha", src);
            Assert.DoesNotContain("ShieldSheenBrighten", src);
            // 反向锁：v2 的单一“光带指数”（对称余弦凸包）必须彻底消失——v3 两侧指数分开
            Assert.DoesNotContain("SheenHaloBandExponent", src);
            Assert.DoesNotContain("SheenMidBandExponent", src);
            Assert.DoesNotContain("SheenCoreBandExponent", src);
            // 反向锁：旧名（条底抬升语义）必须彻底消失——常量改名就是为了让名字与顶部内缩行为一致
            Assert.DoesNotContain("ShieldTextBottomOffset", src);

            // 端内验收微调项必须显式标注（观感类常量留给真机目检）——标注写在 /// 注释里，按原文计数
            // 33 = 32 个常量标注（5 既有视觉 + 1 闪光阀 + 1 轴死区 + v3 三层各 8 项）+ 1 处块头说明；
            // 取精确值：任一个常量丢掉标注就会变 32 → 立即变红
            Assert.True(CountOf(raw, "端内验收微调项") >= 33, "视觉常量须逐个标注「端内验收微调项」");
        }

        // ---------- 4b. 高度来源与数字排版常量消费锁（参数断链防线） ----------

        [Fact]
        public void Rebuild_HeightFallsBackToRectHeightWhenSizeDeltaIsZero()
        {
            string src = StripComments(ReadSource("src", OverlayFile));
            string body = Squeeze(ExtractMethodBody(src, "private static void Rebuild(Hud hud)"));
            Assert.NotEmpty(body);

            // MIN-2 高度来源防御退路：反编译证原版 GuiBar 只写横向 sizeDelta.x，纵向 sizeDelta 可能为 0
            // （实际高度靠 prefab 拉伸锚点）。裸读 sizeDelta.y 会得到 0 → 薄纱/金框整层高 0 看不见。
            // 锁整条退路表达式：有效正值才采信 sizeDelta.y，否则回退已布局 rect.height。
            Assert.Contains("float height = bar.sizeDelta.y > 0.5f ? bar.sizeDelta.y : bar.rect.height;", body);
            // 反向锁：不得退化成裸 sizeDelta.y 赋值（无退路）
            Assert.DoesNotContain("float height = bar.sizeDelta.y;", body);
            Assert.Contains("rt.sizeDelta = new Vector2(0f, height);", body);
        }

        [Fact]
        public void ShieldText_FontSizeConstantIsConsumedByNewText()
        {
            string src = StripComments(ReadSource("src", OverlayFile));
            string body = Squeeze(ExtractMethodBody(src, "private static void Rebuild(Hud hud)"));
            Assert.NotEmpty(body);

            // 消费锁：NewText 形参序 parent, name, anchor, pivot, anchoredPos, size, fontSize, color, ...
            // fontSize 必须由类顶常量供给，写死数字会让 ShieldTextFontSize 变成死参数（改了不生效）
            Assert.Contains("Vector2.zero, ShieldTextFontSize, ShieldTextColor,", body);
            Assert.DoesNotContain(", 14,", body);
        }

        [Fact]
        public void ShieldTextWidth_IsDeletedAndSizeComesFromTrackBounds()
        {
            string src = StripComments(ReadSource("src", OverlayFile));
            string body = Squeeze(ExtractMethodBody(src, "private static void Rebuild(Hud hud)"));
            Assert.NotEmpty(body);

            // 宽度已改由血条轨道世界包围盒决定（LayoutTextUpright），死常量必须彻底删除：
            // 反向锁——留着只会诱使后人回去改一个不影响任何像素的旋钮
            Assert.DoesNotContain("ShieldTextWidth", src);
            Assert.DoesNotContain("new Vector2(160f", body);

            // 正向锁：Rebuild 的 NewText 尺寸实参退成 Vector2.zero（随后由 LayoutTextUpright 覆盖）
            Assert.Contains("Vector2.zero, ShieldTextFontSize, ShieldTextColor,", body);
        }

        [Fact]
        public void ShieldTextColor_PositiveValueLock()
        {
            string src = StripComments(ReadSource("src", OverlayFile));
            Assert.NotEmpty(src);

            // 正向值锁（此前只有「禁 .color = ShieldTextColor;」负锁）：亮暖白字面量必须与声明处一致，
            // 且该常量必须真的被 NewText 消费——改声明值或改调用点都会红
            Assert.Contains(
                "private static readonly Color ShieldTextColor = new Color(1f, 0.96f, 0.82f, 1f);",
                Squeeze(src));
            string body = Squeeze(ExtractMethodBody(src, "private static void Rebuild(Hud hud)"));
            Assert.Contains(", ShieldTextColor,", body);
        }

        // ---------- 4c. 盾值数字世界空间正立摆放（横躺 90° 缺陷回归锁） ----------

        [Fact]
        public void LayoutTextUpright_ExistsAndCalledFromTickAfterWidthRefresh()
        {
            string src = StripComments(ReadSource("src", OverlayFile));
            Assert.Contains("private static void LayoutTextUpright(RectTransform track)", src);
            string layout = Squeeze(ExtractMethodBody(src, "private static void LayoutTextUpright(RectTransform track)"));
            Assert.NotEmpty(layout);

            // 生产装配点锁：布局必须真被 Tick 调用（“写了没人调”是仓库三大断环根因之一）
            string tick = Squeeze(ExtractMethodBody(src, "public static void Tick(Player player, SoulState soul)"));
            Assert.NotEmpty(tick);
            Assert.Contains("LayoutTextUpright(parent);", tick);

            // 顺序锁：必须排在宽度刷新之后（holder 改宽会连带挪动子节点世界位置，先摆后调就留一帧错位）
            int widthAt = tick.IndexOf("s_holderRect.sizeDelta = new Vector2(width, s_holderRect.sizeDelta.y);", StringComparison.Ordinal);
            int layoutAt = tick.IndexOf("LayoutTextUpright(parent);", StringComparison.Ordinal);
            Assert.True(widthAt >= 0, "Tick 未找到 holder 宽度刷新语句");
            Assert.True(layoutAt > widthAt, "LayoutTextUpright 必须在 holder/薄纱宽度刷新之后调用");

            // 反向锁：Tick 里不得就地改旋转/世界坐标（必须走单源方法，否则两处各摆一套会打架）
            Assert.DoesNotContain(".rotation =", tick);
            Assert.DoesNotContain(".position =", tick);
        }

        [Fact]
        public void LayoutTextUpright_PinsWorldRotationIdentityNoAngleCompensation()
        {
            string src = StripComments(ReadSource("src", OverlayFile));
            string body = Squeeze(ExtractMethodBody(src, "private static void LayoutTextUpright(RectTransform track)"));
            Assert.NotEmpty(body);

            // 缺陷本体：数字作为旋转子树的孩子继承旋转 → 屏幕上横躺 90°。
            // 解耦点：写 world 语义的 rotation（而非 localRotation/localEulerAngles）并钉成 identity
            Assert.Contains("textRect.rotation = Quaternion.identity;", body);

            // 反向锁：不得用角度硬补偿（-90/90/270）或改 local 旋转/角度（后者仍继承父旋转，等于没修）
            Assert.DoesNotContain("Quaternion.Euler", body);
            Assert.DoesNotContain("localRotation", body);
            Assert.DoesNotContain("localEulerAngles", body);
            Assert.DoesNotContain("eulerAngles", body);
        }

        [Fact]
        public void LayoutTextUpright_TrackBoundsForHorizontal_HolderTopForVertical()
        {
            string src = StripComments(ReadSource("src", OverlayFile));
            string body = Squeeze(ExtractMethodBody(src, "private static void LayoutTextUpright(RectTransform track)"));
            Assert.NotEmpty(body);

            // 双包围盒结构锁：横向基准 = 血条轨道（track），竖向基准 = 金色区域（holder，随盾量伸缩那层）
            Assert.Contains("private static readonly Vector3[] s_holderCorners = new Vector3[4];", Squeeze(src));
            Assert.Contains("track.GetWorldCorners(s_trackCorners);", body);
            Assert.Contains("s_holderRect.GetWorldCorners(s_holderCorners);", body);
            int trackBoxAt = body.IndexOf("track.GetWorldCorners(s_trackCorners);", StringComparison.Ordinal);
            int holderBoxAt = body.IndexOf("s_holderRect.GetWorldCorners(s_holderCorners);", StringComparison.Ordinal);
            Assert.True(trackBoxAt >= 0, "未找到轨道包围盒采样");
            Assert.True(holderBoxAt > trackBoxAt, "holder 包围盒必须在轨道包围盒之后采样（竖向基准取后者）");

            // GetWorldCorners 顺序无保证：两个包围盒都必须四角全取 min/max（只取 [0]/[2] 在镜像或旋转下会错箱）
            Assert.Contains("for (int i = 1; i < s_trackCorners.Length; i++)", body);
            Assert.Contains("if (s_trackCorners[i].x < minX) minX = s_trackCorners[i].x;", body);
            Assert.Contains("if (s_trackCorners[i].x > maxX) maxX = s_trackCorners[i].x;", body);
            Assert.Contains("if (s_trackCorners[i].y < minY) minY = s_trackCorners[i].y;", body);
            Assert.Contains("if (s_trackCorners[i].y > maxY) maxY = s_trackCorners[i].y;", body);

            // holder 包围盒只消费 Y（顶部）：四角取最大 Y，holder 缺失时退回轨道顶沿（不得退回轨道底）
            Assert.Contains("float topY = maxY;", body);
            Assert.Contains("topY = s_holderCorners[0].y;", body);
            Assert.Contains("if (s_holderCorners[i].y > topY) topY = s_holderCorners[i].y;", body);

            // 世界→本地反算：lossyScale 分量绝对值，且带 0 保护（分量 <1e-4 视为 1，防除爆）
            Assert.Contains("Vector3 scale = textRect.lossyScale;", body);
            Assert.Contains("float sx = Mathf.Abs(scale.x) < 1e-4f ? 1f : Mathf.Abs(scale.x);", body);
            Assert.Contains("float sy = Mathf.Abs(scale.y) < 1e-4f ? 1f : Mathf.Abs(scale.y);", body);
            // 宽高均取轨道包围盒（框内可用空间；宽度不随盾量缩窄而漂移，高度恒足，文本已 Overflow）
            Assert.Contains("textRect.sizeDelta = new Vector2((maxX - minX) / sx, (maxY - minY) / sy);", body);

            // 摆放：pivot 顶中心 + 水平居中于轨道 + 从金色区上沿往下内缩（世界量）= 正立且不依赖父节点朝向
            Assert.Contains("textRect.pivot = new Vector2(0.5f, 1f);", body);
            string place = PositionStatement(body);
            Assert.Contains("(minX + maxX) * 0.5f,", place);
            Assert.Contains("topY - ShieldTextTopOffset * sy,", place);

            // 反向锁：竖向基准不得退回轨道（minY 条底 / maxY 缺失 holder 的近似）、pivot 不得退回底中
            Assert.DoesNotContain("minY", place);
            Assert.DoesNotContain("maxY", place);
            Assert.DoesNotContain("textRect.pivot = new Vector2(0.5f, 0f);", body);
            Assert.DoesNotContain("minY + ShieldText", body);
            Assert.DoesNotContain("ShieldTextBottomOffset", body);

            // 反向锁：不得用 localScale/localPosition（继承父链旋转/缩放→退回旧缺陷），
            // 也不得把旧实现里“容器宽写死 + 高度取 Rebuild 的 height”那套搬回来
            Assert.DoesNotContain("localScale", body);
            Assert.DoesNotContain("localPosition", body);
            Assert.DoesNotContain("Mathf.Max(1f, height)", body);
        }

        // ---------- 4d. 条内鏏金流光：程序光带贴图 + RawImage uvRect 滚动 ----------

        [Fact]
        public void SheenTexture_RepeatWrappedBilinearNoMipAndCached()
        {
            string src = StripComments(ReadSource("src", UiKitFile));
            string body = Squeeze(ExtractMethodBody(src, "public static Texture2D SheenTexture(float leadExponent, float trailExponent, float streakAmount, float slope)"));
            Assert.NotEmpty(body);

            // 参数化四维缓存（v3）：值元组字典 + 命中先返回 + 生成后写回
            Assert.Contains("private static readonly Dictionary<(int Lead, int Trail, int Streak, int Slope), Texture2D> s_sheenTextures =", Squeeze(src));
            int cacheHitAt = body.IndexOf("if (s_sheenTextures.TryGetValue(key, out cached) && cached != null) return cached;", StringComparison.Ordinal);
            int createAt = body.IndexOf("var tex = new Texture2D(", StringComparison.Ordinal);
            Assert.True(cacheHitAt >= 0, "缺少参数化缓存命中早退");
            Assert.True(createAt > cacheHitAt, "new Texture2D 必须在缓存命中之后（否则每调用必新建）");
            Assert.Contains("s_sheenTextures[key] = tex;", body);

            // 尺寸 128×32（v3 提高纵向分辨率：斜边不出阶梯）、ARGB32、无 mipmap；Bilinear + Repeat（Repeat 是 uvRect 滚动无缝的前提）
            Assert.Contains("private const int SheenTextureWidth = 128;", src);
            Assert.Contains("private const int SheenTextureHeight = 32;", src);
            Assert.Contains("var tex = new Texture2D(w, h, TextureFormat.ARGB32, false);", body);
            Assert.Contains("tex.filterMode = FilterMode.Bilinear;", body);
            Assert.Contains("tex.wrapMode = TextureWrapMode.Repeat;", body);

            // v3 斜向：u = 像素中心，t = Repeat(u - slope·v)（Mathf.Repeat 是沿 U 无缝的前提）
            Assert.Contains("float u = (x + 0.5f) / w;", body);
            Assert.Contains("float t = Mathf.Repeat(u - skew * v, 1f);", body);
            // v3 非对称：到峰值距离 d + 两侧各自指数（t<0.5 侧 lead、另一侧 trail）
            Assert.Contains("float d = Mathf.Abs(Mathf.Repeat(t + 0.5f, 1f) - 0.5f) * 2f;", body);
            Assert.Contains("float p = (t < 0.5f) ? lead : trail;", body);
            Assert.Contains("float band = Mathf.Pow(Mathf.Clamp01(1f - d), p);", body);
            // 反向锁：对称余弦凸包（v2 口径）不得回归
            Assert.DoesNotContain("0.5f + 0.5f * Mathf.Cos(turn)", body);
            // 细流光条纹：7/13/23 整数倍频率（非整数倍会在 t=0/t=1 接缝处错位）
            Assert.Contains("float turn = 2f * Mathf.PI * t;", body);
            Assert.Contains("float ripple = 0.5f * Mathf.Cos(7f * turn + 1.7f)", body);
            Assert.Contains("+ 0.35f * Mathf.Cos(13f * turn + 4.1f)", body);
            Assert.Contains("+ 0.15f * Mathf.Cos(23f * turn + 2.3f);", body);
            Assert.Contains("float streakGain = 1f + streak * ripple;", body);
            // 沿 V 管状高光：中间亮、上下边缘淡到全透明
            Assert.Contains("float v = (y + 0.5f) / h;", body);
            Assert.Contains(
                "float vProfile = Mathf.Pow(Mathf.Clamp01(1f - Mathf.Abs(v - 0.5f) * 2f), SheenPipeExponent);",
                body);
            // RGB 恒白、只留 alpha 曲线（色调由 RawImage.color 经 K() 给，金色仍单源）
            Assert.Contains("pixels[y * w + x] = new Color(1f, 1f, 1f, Mathf.Clamp01(band * streakGain * vProfile));", body);
            // 上传后标记不可读（省一份常驻 CPU 副本）
            Assert.Contains("tex.Apply(false, true);", body);
        }

        [Fact]
        public void SheenTexture_NotCreatedOutsideTheCachedGenerator()
        {
            // 反向锁：“不每帧新建 Texture2D”必须在宿主侧也能坐实——
            // 两个 host 文件里出现 new Texture2D 就说明有人绕开缓存现建（返回 null 风险 + 泄漏）
            string overlay = StripComments(ReadSource("src", OverlayFile));
            string flow = StripComments(ReadSource("src", SheenFlowFile));
            Assert.DoesNotContain("new Texture2D", overlay);
            Assert.DoesNotContain("new Texture2D", flow);
            Assert.Contains("layer.texture = DdUiKit.SheenTexture(leadExponent, trailExponent, streakAmount, slope);", Squeeze(overlay));
        }

        [Fact]
        public void SheenLayers_AreRawImagesStretchedUnderHolder()
        {
            string src = StripComments(ReadSource("src", OverlayFile));
            string body = Squeeze(ExtractMethodBody(src, "private static void Rebuild(Hud hud)"));
            Assert.NotEmpty(body);

            // 三层共用 CreateSheenLayer 工厂：父 = holder(rt)、anchor (0,0)-(1,1) 拉伸铺满、偏移与尺寸全零、颜色由参数给
            string factory = Squeeze(ExtractMethodBody(src, "private static RawImage CreateSheenLayer("));
            Assert.NotEmpty(factory);
            Assert.Contains(
                "DdUiKit.NewRawImage( parent, name, new Vector2(0f, 0f), new Vector2(1f, 1f)," +
                " new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero, color);",
                factory);
            // 贴图来自参数化缓存生成器（四参：前缘/后缘指数 + 条纹 + 斜向）；uvRect 初始为 (0,0,1,1)（宽 1 = 一条光带横跨整条护盾条）
            Assert.Contains("layer.texture = DdUiKit.SheenTexture(leadExponent, trailExponent, streakAmount, slope);", factory);
            Assert.Contains("layer.uvRect = new Rect(0f, 0f, 1f, 1f);", factory);
            Assert.Contains("layer.gameObject.layer = parent.gameObject.layer;", factory);
            // 工厂签名锁：四参缺一不可（三层靠这四个参数拉开层次：四参少了哪一项，三层就会变成同一张图）
            Assert.Contains(
                "private static RawImage CreateSheenLayer( RectTransform parent, string name, Color color," +
                " float leadExponent, float trailExponent, float streakAmount, float slope)",
                Squeeze(src));

            // 反向锁：不得绕开工厂直接 AddComponent<RawImage>（会漏 K() 线性化 + 漏 raycastTarget=false）
            Assert.DoesNotContain("AddComponent<RawImage>()", body);
            Assert.DoesNotContain("AddComponent<RawImage>()", factory);

            // 生产装配点锁（“写了没人调”是仓库三大断环根因之一）：单一组件必须真被建，且三层各被 Bind 一次；
            // 方向符号取自 holder 局部 +X 的屏幕竖轴投影（取原始分量，Mathf.Sign 会丢幅值），三层共用同一符号
            Assert.Contains("var sheenFlow = go.AddComponent<ShieldSheenFlow>();", body);
            Assert.Contains("float localRightScreenY = rt.TransformDirection(Vector3.right).y;", body);
            Assert.Contains("float sheenScrollSign = ShieldSheenRules.UvScrollSign(localRightScreenY, SheenAxisDeadZone);", body);
            Assert.Contains("sheenFlow.Bind(ShieldSheenFlow.SlotHalo, halo, SheenHaloPeriod, SheenHaloPhaseOffset, sheenScrollSign);", body);
            Assert.Contains("sheenFlow.Bind(ShieldSheenFlow.SlotMid, mid, SheenMidPeriod, SheenMidPhaseOffset, sheenScrollSign);", body);
            Assert.Contains("sheenFlow.Bind(ShieldSheenFlow.SlotCore, core, SheenCorePeriod, SheenCorePhaseOffset, sheenScrollSign);", body);
            Assert.Contains("s_sheenFlow = sheenFlow;", body);
            // 反向锁：不得用 Mathf.Sign 丢掉幅值（|投影|<0.1 的横放死区会整体失效）
            Assert.DoesNotContain("Mathf.Sign(", body);
        }

        [Fact]
        public void SheenFlow_UsesUnscaledDeltaTimeAndCorePhaseSingleSource()
        {
            string src = StripComments(ReadSource("src", SheenFlowFile));
            Assert.Contains("[DisallowMultipleComponent]", src);

            string update = Squeeze(ExtractMethodBody(src, "private void Update()"));
            Assert.NotEmpty(update);
            // 非缩放时间源（暂停/慢动作也要走）+ 三层逐个推进（单一组件驱动三层）
            Assert.Contains("float dt = Time.unscaledDeltaTime;", update);
            Assert.Contains("ShieldSheenRules.BurstDecay(burstElapsed, BurstDuration)", update);
            Assert.Contains("Step(ref halo, dt, burst);", update);
            Assert.Contains("Step(ref mid, dt, burst);", update);
            Assert.Contains("Step(ref core, dt, burst);", update);

            // 逐层推进单源：image == null 早退 + 相位推进/相位规范化/呼吸全走 Core（host 不另写算式）
            string step = Squeeze(ExtractMethodBody(src, "private void Step(ref Layer layer, float dt, float burst)"));
            Assert.NotEmpty(step);
            Assert.Contains("if (layer.Image == null) return;", step);
            Assert.Contains("ShieldSheenRules.AdvancePhase(layer.Phase, dt * scrollSign, layer.Period)", step);
            // 正向锁（v3.1 匀速）：显示相位 = Core 的 wrap 单源叠本层偏移，host 不另写 % / Mathf.Repeat
            Assert.Contains("float shown = ShieldSheenRules.WrapPhase(layer.Phase + layer.PhaseOffset);", step);
            Assert.Contains("layer.Image.uvRect = new Rect(shown, 0f, 1f, 1f);", step);
            Assert.Contains("ShieldSheenRules.BreatheScale(", step);
            // 反向锁（v3.1 匀速）：速度起伏函数与它的振幅常量必须彻底消失（代码与注释都不留），
            // 否则“写了没人调”的死代码会复活成一台“调了没反应”的旋钮；
            // 同时扫一遍 Core 源文件，保证不是只在宿主层删干净、规则层还留一份
            Assert.DoesNotContain("EaseFlow", src);
            string rulesRaw = ReadSource("src", "Core", "ShieldSheenRules.cs");
            Assert.DoesNotContain("EaseFlow", rulesRaw);
            Assert.DoesNotContain("MaxFlowEaseAmplitude", rulesRaw);
            // 正向锁：wrap 仍是 Core 的 public 单源入口（AdvancePhase 与宿主侧 offset 叠加共用同一口径）
            Assert.Contains("public static float WrapPhase(float value)", StripComments(rulesRaw));
            // 反向锁：v2 的三角波缓动（扫到中点再回扫）必须彻底消失（代码与注释都不留）
            Assert.DoesNotContain("EaseSweep", src);

            // 反向锁：不得用 timeScale 影响的时间源；也不得在 host 侧另写 wrap/缓动/呼吸算式
            Assert.DoesNotContain("Time.deltaTime", src);
            Assert.DoesNotContain("Mathf.Repeat", src);
            Assert.DoesNotContain("Mathf.Sin(", src);
            Assert.DoesNotContain("% 1f", src);
            Assert.DoesNotContain("% 1.0f", src);
            // 每帧零分配：不 new 数组、不用 LINQ、不 foreach
            Assert.DoesNotContain("new [", src);
            Assert.DoesNotContain("foreach", src);

            // Bind 必须接收槽位 + 周期 + 相位偏移 + 方向符号，并把基准色从 RawImage 读回（K 线性化单源）
            string bind = Squeeze(ExtractMethodBody(src, "public void Bind(int slot, RawImage target, float cycleSeconds, float phaseOffset, float uvScrollSign)"));
            Assert.Contains("layer.Image = target;", bind);
            Assert.Contains("layer.Period = cycleSeconds;", bind);
            Assert.Contains("layer.PhaseOffset = phaseOffset;", bind);
            Assert.Contains("layer.Phase = 0f;", bind);
            Assert.Contains("layer.BaseColor = target != null ? target.color : Color.white;", bind);
            Assert.Contains("if (slot == SlotHalo) halo = layer;", bind);
            Assert.Contains("else if (slot == SlotMid) mid = layer;", bind);
            Assert.Contains("else if (slot == SlotCore) core = layer;", bind);
        }

        [Fact]
        public void SheenColors_DeriveFromNativeGoldPerLayer()
        {
            string src = StripComments(ReadSource("src", OverlayFile));
            string flat = Squeeze(src);

            // 金色单源：三层全部从 NativePalette.Gold 派生（不外写金色字面量），但各自取不同色阶：
            //   halo = Gold × 0.85（暗金）/ mid = Gold × 1.05（亮金）/ core = Gold → 白 lerp 0.55（白金）
            Assert.Contains("DdUiKit.NativePaletteLegacy.Gold.r * SheenHaloGoldScale,", flat);
            Assert.Contains("DdUiKit.NativePaletteLegacy.Gold.r * SheenMidBrighten,", flat);
            Assert.Contains("Mathf.Lerp(DdUiKit.NativePaletteLegacy.Gold.r, 1f, SheenCoreWhitening),", flat);
            // 三层 alpha 各取自己的基准常量（不是同一个 alpha 拄三份）
            Assert.Contains("SheenHaloAlpha);", flat);
            Assert.Contains("SheenMidAlpha);", flat);
            Assert.Contains("SheenCoreAlpha);", flat);
            // 反向锁：不得改成其他金色字样（PanelGold 偏橙红已在本类禁入）+ 不得绕开 K() 裸赋值颜色
            Assert.DoesNotContain("PanelGold", src);
            Assert.DoesNotContain(".color = ShieldSheen", src);
            Assert.DoesNotContain("ShieldSheenColor", src);
        }

        [Fact]
        public void SheenTexture_ParameterizedQuadSharesNoCache()
        {
            string src = StripComments(ReadSource("src", UiKitFile));
            string flat = Squeeze(src);

            // v3 参数化：签名带四个参数（前缘指数 + 后缘指数 + 条纹强度 + 斜向），缓存键是四维值元组
            Assert.Contains("public static Texture2D SheenTexture(float leadExponent, float trailExponent, float streakAmount, float slope)", flat);
            Assert.Contains("private static readonly Dictionary<(int Lead, int Trail, int Streak, int Slope), Texture2D> s_sheenTextures =", flat);
            Assert.Contains("var key = (Lead: Mathf.RoundToInt(lead * 100f), Trail: Mathf.RoundToInt(trail * 100f)," +
                " Streak: Mathf.RoundToInt(streak * 100f), Slope: Mathf.RoundToInt(skew * 100f));", flat);
            // 反向锁：不得用「乘一个数再相加」的拼接键（参数 ≥10 会把不同参数组串成同一桶）
            Assert.DoesNotContain("Lead * 1000", flat);
            Assert.DoesNotContain("Lead * 10000", flat);
            Assert.DoesNotContain("Band * 1000", flat);
            Assert.DoesNotContain("Band * 10000", flat);

            string body = Squeeze(ExtractMethodBody(src, "public static Texture2D SheenTexture(float leadExponent, float trailExponent, float streakAmount, float slope)"));
            Assert.NotEmpty(body);
            // 四个参数的钳位常量（上限下限都是硬约束：指数落 [1,40]、斜向落 [-2,2]）
            Assert.Contains("private const float SheenMinBandExponent = 1f;", src);
            Assert.Contains("private const float SheenMaxBandExponent = 40f;", src);
            Assert.Contains("private const float SheenMaxSlope = 2f;", src);
            // 脏参数先退化到安全档：NaN/±∞ 不进 pow，也不会造出第二张图
            Assert.Contains(
                "float lead = IsFiniteNumber(leadExponent) ? Mathf.Clamp(leadExponent, SheenMinBandExponent, SheenMaxBandExponent) : SheenMinBandExponent;",
                body);
            Assert.Contains(
                "float trail = IsFiniteNumber(trailExponent) ? Mathf.Clamp(trailExponent, SheenMinBandExponent, SheenMaxBandExponent) : SheenMinBandExponent;",
                body);
            Assert.Contains("float streak = IsFiniteNumber(streakAmount) ? Mathf.Clamp01(streakAmount) : 0f;", body);
            Assert.Contains("float skew = IsFiniteNumber(slope) ? Mathf.Clamp(slope, -SheenMaxSlope, SheenMaxSlope) : 0f;", body);
            int clampAt = body.IndexOf("float lead = IsFiniteNumber(leadExponent)", StringComparison.Ordinal);
            int keyAt = body.IndexOf("var key = (Lead: Mathf.RoundToInt(lead * 100f),", StringComparison.Ordinal);
            Assert.True(clampAt >= 0 && keyAt > clampAt, "缓存键必须建立在钳制之后（否则脏参数会另造一张图）");
            int skewAt = body.IndexOf("float skew = IsFiniteNumber(slope)", StringComparison.Ordinal);
            Assert.True(skewAt >= 0 && keyAt > skewAt, "斜向也必须在算键之前钳制（四个维度一视同仁）");

            // 三层各自一组参数：三处调用点都要出现且参数组互不相同（串用同一组就退回单层）
            // 实参顺序锁：lead 位必须串 SheenXxxLeadExponent、trail 位串 SheenXxxTrailExponent
            //   ——配合 TuningConstants_HaveSingleSourceDeclarations 的数值方向锁（lead > trail），
            //   两者合起来钉死「锋头拿到大指数、长尾拿到小指数」；把实参对调（trail 进 lead 位）这里必红。
            string overlay = Squeeze(StripComments(ReadSource("src", OverlayFile)));
            Assert.Contains(
                "var halo = CreateSheenLayer(rt, \"DouluoDalu_ShieldSheenHalo\", ShieldSheenHaloColor," +
                " SheenHaloLeadExponent, SheenHaloTrailExponent, SheenHaloStreak, SheenHaloSlope);",
                overlay);
            Assert.Contains(
                "var mid = CreateSheenLayer(rt, \"DouluoDalu_ShieldSheenMid\", ShieldSheenMidColor," +
                " SheenMidLeadExponent, SheenMidTrailExponent, SheenMidStreak, SheenMidSlope);",
                overlay);
            Assert.Contains(
                "var core = CreateSheenLayer(rt, \"DouluoDalu_ShieldSheenCore\", ShieldSheenCoreColor," +
                " SheenCoreLeadExponent, SheenCoreTrailExponent, SheenCoreStreak, SheenCoreSlope);",
                overlay);
        }

        [Fact]
        public void SheenFlow_BurstWiredIntoShieldRiseAndResetOnHide()
        {
            // 获盾闪光接线：Burst() 必须被生产代码调用（否则闪光永远只是个没人调的纯函数）
            string flow = StripComments(ReadSource("src", SheenFlowFile));
            string burst = Squeeze(ExtractMethodBody(flow, "public void Burst()"));
            Assert.NotEmpty(burst);
            Assert.Contains("burstElapsed = 0f;", burst);
            Assert.Contains("burstActive = true;", burst);

            string overlay = StripComments(ReadSource("src", OverlayFile));
            string tick = Squeeze(ExtractMethodBody(overlay, "public static void Tick(Player player, SoulState soul)"));
            Assert.NotEmpty(tick);
            // 盾值上升分支 → Burst()；每次 Tick 末尾更新基线
            Assert.Contains("if (s_sheenFlow != null && shield > s_lastShield + ShieldBurstEpsilon) s_sheenFlow.Burst();", tick);
            Assert.Contains("s_lastShield = shield;", tick);
            int riseAt = tick.IndexOf("shield > s_lastShield + ShieldBurstEpsilon", StringComparison.Ordinal);
            int baselineAt = tick.IndexOf("s_lastShield = shield;", StringComparison.Ordinal);
            Assert.True(riseAt >= 0 && baselineAt > riseAt, "基线更新必须排在盾值上升判定之后（否则同帧就把上升吃掉）");

            // HideHolder 必须把基线归零（否则重新出现时 0→盾值 被误判成获盾，白闪一下）
            string hide = Squeeze(ExtractMethodBody(overlay, "private static void HideHolder()"));
            Assert.Contains("s_lastShield = 0f;", hide);
        }

        [Fact]
        public void NewRawImage_DefaultsToNoRaycastAndAppliesK()
        {
            string src = StripComments(ReadSource("src", UiKitFile));
            string body = Squeeze(ExtractMethodBody(src, "public static RawImage NewRawImage("));
            Assert.NotEmpty(body);

            // 流光层靠工厂默认值做到 raycastTarget=false + K() 线性化（与全仓 Image 口径一致）
            // 签名默认值锁（参数名/顺序/默认值任一改动都会红——流光层调用的正是这套形参）：
            //   NewRawImage(parent, name, anchorMin, anchorMax, pivot, pos, size, color, raycastTarget = false)
            Assert.Contains(
                "public static RawImage NewRawImage( Transform parent, string name, Vector2 anchorMin, Vector2 anchorMax," +
                " Vector2 pivot, Vector2 pos, Vector2 size, Color color, bool raycastTarget = false)",
                Squeeze(src));
            Assert.Contains("img.color = K(color);", body);
            Assert.Contains("img.raycastTarget = raycastTarget;", body);
        }

        // ---------- 5. 探针 / 回归口径不变 ----------

        [Fact]
        public void DebugInfo_KeepsProbeContract()
        {
            string src = StripComments(ReadSource("src", OverlayFile));
            string body = Squeeze(ExtractMethodBody(src, "public static string DebugInfo()"));
            Assert.NotEmpty(body);

            // dd_shieldbar 与 dev/regression.ps1 F05 逐字匹配这四个字段
            Assert.Contains("barVisible={0} barWidth={1:0.0} barText={2} shield={3:0.0}", body);
            // 隐藏态 barWidth 必须回退 0（不得输出陈旧宽度）；可见态仍读 s_fill.rect.width
            Assert.Contains("float width = visible && s_fill != null ? s_fill.rect.width : 0f;", body);
        }

        [Fact]
        public void Tick_WritesWidthToHolderAndFill()
        {
            string src = StripComments(ReadSource("src", OverlayFile));
            string body = Squeeze(ExtractMethodBody(src, "public static void Tick(Player player, SoulState soul)"));
            Assert.NotEmpty(body);

            Assert.Contains("float width = Mathf.Max(0f, parent.rect.width * view.FillRatio);", body);
            // holder 宽驱动金框拉伸；薄纱自身宽 = 盾宽（探针读它，非拉伸锚点下 rect.width == sizeDelta.x）
            Assert.Contains("if (s_holderRect != null) s_holderRect.sizeDelta = new Vector2(width, s_holderRect.sizeDelta.y);", body);
            Assert.Contains("if (s_fill != null) s_fill.sizeDelta = new Vector2(width, s_fill.sizeDelta.y);", body);
        }

        [Fact]
        public void Tick_CatchLogsFirstErrorOnlyOnce()
        {
            string src = StripComments(ReadSource("src", OverlayFile));
            string body = Squeeze(ExtractMethodBody(src, "public static void Tick(Player player, SoulState soul)"));
            Assert.NotEmpty(body);

            // MIN-5 once 闩：宿主按 0.15s 节流调用，Rebuild 新增贴图生成面后同一异常会刷屏约 6.7 行/秒
            Assert.Contains("private static bool s_tickErrorLogged;", src);
            Assert.Contains("if (!s_tickErrorLogged)", body);
            Assert.Contains("s_tickErrorLogged = true;", body);

            // 顺序锁：先置闩再写日志（反过来：日志本身抛异常时闩永远置不上 → 回到每轮刷屏）
            int latchAt = body.IndexOf("s_tickErrorLogged = true;", StringComparison.Ordinal);
            int logAt = body.IndexOf("ShieldBarOverlay tick failed:", StringComparison.Ordinal);
            Assert.True(latchAt >= 0, "未找到 once 闩置位");
            Assert.True(logAt > latchAt, "必须先置 once 闩再写告警日志");
        }

        // ---------- 5b. 圆角距离算式单源（MIN-4） ----------

        [Fact]
        public void RoundSprite_ReusesRoundCornerDistanceSingleSource()
        {
            string src = StripComments(ReadSource("src", UiKitFile));
            string body = Squeeze(ExtractMethodBody(src, "public static Sprite RoundSprite(float radius = 5f)"));
            Assert.NotEmpty(body);

            // 圆角距离算式全局只许一份：RoundSprite 必须调用 RoundCornerDistance（与 HollowSprite 同源）
            Assert.Contains("float d = RoundCornerDistance(x, y, size, radius);", body);
            // 反向锁：内联 dx/dy/hypot 算式不得回归（两份算式一旦一边改半径口径，圆角形状静默不一致）
            Assert.DoesNotContain("Mathf.Sqrt(dx * dx + dy * dy)", body);
            Assert.DoesNotContain("if (x < radius) dx = radius - x;", body);
            // 单源函数本体仍存在（别把共用函数删了只留调用）
            Assert.Contains("private static float RoundCornerDistance(int x, int y, int size, float radius)", src);
        }

        // ---------- 6. DdUiKit 空心九宫格生成器 ----------

        [Fact]
        public void HollowSprite_CenterTransparentRingWithFullRectBorder()
        {
            string src = StripComments(ReadSource("src", UiKitFile));
            string body = Squeeze(ExtractMethodBody(src, "public static Sprite HollowSprite(float radius = 4f, float thickness = 2f)"));
            Assert.NotEmpty(body);

            // 环 = 实心外形 - 向内收缩 thickness 后的外形：中心必为 0（透明），边框带为 1（实心）
            Assert.Contains("float outer = Mathf.Clamp01(r - d + 0.5f);", body);
            Assert.Contains("float inner = Mathf.Clamp01((r - th) - d + 0.5f);", body);
            Assert.Contains("float a = Mathf.Clamp01(outer - inner);", body);
            // 厚度不得超过半径（否则内角半径 ≤0 退化成实心角块）
            Assert.Contains("float th = Mathf.Clamp(thickness, 1f, r);", body);
            // 九宫格边框恒为四边等宽 + FullRect，Sliced 拉伸不变形
            Assert.Contains("float border = Mathf.CeilToInt(r) + 1f;", body);
            Assert.Contains("new Vector4(border, border, border, border)", body);
            Assert.Contains("SpriteMeshType.FullRect", body);
            // 缓存键包含半径与厚度两个维度（防不同厚度互相串用贴图）
            Assert.Contains("s_hollowSprites.TryGetValue(key, out sprite)", body);
        }

        [Fact]
        public void HollowSprite_CacheKeyBuiltAfterClampFromClampedValues()
        {
            string src = StripComments(ReadSource("src", UiKitFile));
            string body = Squeeze(ExtractMethodBody(src, "public static Sprite HollowSprite(float radius = 4f, float thickness = 2f)"));
            Assert.NotEmpty(body);

            // 顺序锁：先钳制、后建键——键只许读钳后值 r/th
            string clamp = "float th = Mathf.Clamp(thickness, 1f, r);";
            int clampAt = body.IndexOf(clamp, StringComparison.Ordinal);
            int keyAt = body.IndexOf("var key = ", StringComparison.Ordinal);
            Assert.True(clampAt >= 0, "未找到厚度钳制语句");
            Assert.True(keyAt > clampAt, "缓存键必须在厚度钳制之后计算（键基于钳后值）");

            // 键表达式不得再读入参 thickness（钳前值），否则钳制区间内的等价参数会被拆成多份同图
            int keyEnd = body.IndexOf(';', keyAt);
            Assert.True(keyEnd > keyAt, "缓存键语句缺少分号");
            string keyExpr = body.Substring(keyAt, keyEnd - keyAt);
            Assert.DoesNotContain("thickness", keyExpr);
            Assert.Contains("Radius: Mathf.RoundToInt(r * 100f)", keyExpr);
            Assert.Contains("Thickness: Mathf.RoundToInt(th * 100f)", keyExpr);

            // 两维整数对键：结构上排除「厚度进位串进半径桶」（旧式 *1000 拼接 + 加法键不得回归）
            Assert.Contains("Dictionary<(int Radius, int Thickness), Sprite>", Squeeze(src));
            Assert.DoesNotContain("* 1000) + Mathf.RoundToInt", body);
        }

        [Fact]
        public void NewHollowImage_AppliesKAndSliced()
        {
            string src = StripComments(ReadSource("src", UiKitFile));
            string body = Squeeze(ExtractMethodBody(src, "public static Image NewHollowImage("));
            Assert.NotEmpty(body);

            Assert.Contains("img.sprite = HollowSprite(cornerRadius, thickness);", body);
            Assert.Contains("img.type = Image.Type.Sliced;", body);
            Assert.Contains("img.color = K(color);", body);
            Assert.Contains("img.raycastTarget = raycastTarget;", body);
        }

        // ---------- helpers ----------

        /// <summary>从已剥注释的源码里取出 <c>private const float X = 1.2f;</c> 的数值（供方向/大小关系的数值断言，不靠文本兜）。</summary>
        private static float ConstFloat(string strippedSource, string name)
        {
            string head = "private const float " + name + " = ";
            int at = strippedSource.IndexOf(head, StringComparison.Ordinal);
            Assert.True(at >= 0, "未找到常量声明：" + name);
            int start = at + head.Length;
            int end = strippedSource.IndexOf('f', start);
            Assert.True(end > start, "常量缺少 float 后缀（'f'）：" + name);
            string literal = strippedSource.Substring(start, end - start).Trim();
            return float.Parse(literal, CultureInfo.InvariantCulture);
        }

        private static int CountOf(string text, string needle)
        {
            int count = 0;
            int at = 0;
            while (true)
            {
                int hit = text.IndexOf(needle, at, StringComparison.Ordinal);
                if (hit < 0) return count;
                count++;
                at = hit + needle.Length;
            }
        }

        /// <summary>抽出 <c>textRect.position = new Vector3(...);</c> 整条语句（只锁世界摆放表达式的竖向基准）。</summary>
        private static string PositionStatement(string squeezedBody)
        {
            const string head = "textRect.position = new Vector3(";
            int at = squeezedBody.IndexOf(head, StringComparison.Ordinal);
            Assert.True(at >= 0, "未找到世界摆放语句：" + head);
            int end = squeezedBody.IndexOf(");", at, StringComparison.Ordinal);
            Assert.True(end > at, "世界摆放语句未闭合：" + head);
            return squeezedBody.Substring(at, end - at);
        }

        /// <summary>把任意连续空白（含换行）压成单个空格，便于对多行调用做整段字面量断言。</summary>
        private static string Squeeze(string text)
        {
            var sb = new StringBuilder(text.Length);
            bool prevWs = false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (char.IsWhiteSpace(c))
                {
                    if (!prevWs) sb.Append(' ');
                }
                else
                {
                    sb.Append(c);
                }
                prevWs = char.IsWhiteSpace(c);
            }
            return sb.ToString();
        }

        /// <summary>剔注释单源委托（tests/SourceLockKit.cs）：注释不进断言靶面，字符串/char 字面量原文保留。</summary>
        private static string StripComments(string text)
        {
            return SourceLockKit.StripComments(text);
        }

        /// <summary>按花括号配平切方法体；签名不存在或花括号不闭合时显式失败（不静默返回空串）。</summary>
        private static string ExtractMethodBody(string text, string signature)
        {
            // 单源实现见 tests/SourceLockKit.cs（花括号配对跳过字符串/注释/char 字面量）
            return SourceLockKit.ExtractMethodBody(text, signature);
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
