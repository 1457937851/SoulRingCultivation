using System;
using System.Collections.Generic;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace DouluoDalu
{
    // ============================================================================================
    // 可视化成长路线（Growth Route）· B4（2026-12-23，spec §6 / §9 B4）UI 面板。
    //
    // 单文件承载三套界面（同一 MonoBehaviour 宿主，三块独立 Canvas）：
    //   ① 主面板（ModalId = UiModalIds.GrowthRoute）：9 槽位四态（已获得 / 已安排 / 空槽 / 第 7 槽锁）
    //      + 保存 / 保存到预设 / × + 保存 toast + 右下预设条（有预设才显示，≤6）；草稿语义：面板内编辑只改草稿，
    //      点「保存」才经 GrowthRouteRuntime.TrySaveRoute 提交（spec §6.3 / Q11）。
    //   ② 选技层（子画布 growth.picker）：官方/自定义 Tab、搜索、只看可选（默认开）、全部/主动/被动、
    //      全部收起/展开、按预设档位分段（默认折叠不符合档位、▶ 当前槽位档）、行内只写效果（预设档位值 → 本槽值）、
    //      灰行原因（GrowthRoutePickRules）、变体兄弟提示、共 N 项、底部已选 + 取消/确认放入（spec §6.4）。
    //   ③ 年份不匹配弹窗（子画布 growth.warn）：黄横幅 + 4 列简表 + 小注 + 低→高小黄字 + [取消][仍要放入]（spec §6.5）。
    //
    // 分层纪律（本文件是**纯展示层**）：
    //   · 一切数字（上限年 / 环系数 / 年份质量层 / 预览值 / 差值方向）只转调 Core 单源
    //     GrowthRoutePreviewRules / GrowthRoutePickRules / GrowthRouteForgeRules / GrowthRouteModel，
    //     本文件不写第二份公式；
    //   · 一切写入只经 GrowthRouteRuntime（TrySaveRoute / TrySaveSlotsAsPreset / TryApplyPreset /
    //     TryClearPreset；TrySaveCurrentRouteAsPreset 当前零调用方，保留供脚本/未来使用），
    //     本文件绝不直接摸 WorldProfileEntry.Growth / soul 存档字段；
    //   · 读取选技池走 SkillSystem.GrantPoolViewOf（与吸环授予同一份），面板不自开第二套池装配；
    //   · 零 catch（Gate b 新文件额度 0）：所有失败走运行时返回值 + 人话 message。
    //
    // Esc 契约：UiModalStack.Open(ModalId, Hide) 入栈；内层浮层（选技 / 预设选择浮层 / 年份弹窗）经全局 Esc 预处理器
    // 优先收自身（UiModalStack.RegisterEscPreHandler 全局单槽 → 本面板注册 SkillForgePanel.ConsumeDropdownEscape，
    // 由它先收工坊下拉、再尾链 GrowthRoutePanel.ConsumeEscPreHandler()）。
    // ============================================================================================
    public class GrowthRoutePanel : MonoBehaviour
    {
        public const string ModalId = UiModalIds.GrowthRoute;
        public static GrowthRoutePanel Instance;

        // ---------------- 布局常量（v4 样图 1100×920 等比收敛到 1080 参考分辨率内的 1040×780） ----------------
        private const float PanelW = 1040f;
        private const float PanelH = 780f;
        private const float RowH = 58f;
        private const float RowSpacing = 6f;
        private const float PickerW = 1000f;
        // B20（2026-12-23 尘改口径）：详情只放徽章 + 数值明细（最多 3 行）⇒ 面板尺寸回到 720（B19 的 840 只为装下长描述）
        private const float PickerH = 720f;
        private const float WarnW = 900f;
        private const float WarnH = 480f;
        private const int SortFallbackMain = 560;
        private const int SortFallbackPicker = 590;
        private const int SortFallbackWarn = 600;
        private const float RefreshInterval = 0.25f;
        private const float ToastSeconds = 2.5f;
        // B5 · M2：年份弹窗固定件基准坐标（行区撑高时整组下移 extra；回弹时重算回基准）
        private const float WarnRowsTopY = -116f;
        private const float WarnFootnoteY = -276f;
        private const float WarnLowHintY = -318f;
        private const float WarnAfterY = -352f;
        private const float WarnButtonY = -404f;
        // B5 · M3：预设选择浮层尺寸
        private const float PresetPickW = 560f;
        private const float PresetPickH = 400f;
        // B5 · m7：选技行三列几何（B20 后：预览列右边界 310+390=700 < 状态列左界 900-10-170=720 ⇒ 零重叠）
        private const float PickerRowW = 900f;
        private const float PickerPreviewX = 310f;
        private const float PickerPreviewW = 390f;
        private const float PickerStatusW = 170f;
        // B15（2026-12-23）：类别徽章（「主动·伤害」等 4~5 字）列宽——名称收窄到 140、徽章 156..234、档位列 238..284 < 预览列 286
        // B20（2026-12-23 尘改口径）：类型徽章要带「形态」词（主动·伤害·赋能 = 8 字）⇒ 类型列加宽 78→100，
        // 档位/预览列相应右移；预览列宽 420→390（预览内容/逻辑不变；列宽仍有零重叠：156+100=256 ≤ 260、260+46=306 ≤ 310、310+390=700 ≤ 720）
        private const float PickerTypeX = 156f;
        private const float PickerTypeW = 100f;
        private const float PickerTierX = 260f;
        private const float PickerTierW = 46f;
        // B15：自绘悬停悬浮框（面板同底色 ColWood + 金边 ColCardBd + 深墨字 ColInk；宽 520，高按文本自适应）
        private const float PickerTooltipW = 520f;
        private const int PickerRowPreviewMaxItems = 2;
        // B16（2026-12-23）：选技层底部固定详情栏（常驻显示当前选中行）。底部重排（tl 锚，y 向下为负）：
        //   B20（2026-12-23 尘改口径）重排（详情只放数值明细，最长 3 行）——面板回 720，底部两钮回 -644（B13 原位）：
        //   滚动区 -158..-466（高 308）→ 已选行 -472..-492 → 已选提示 -494..-512 → 详情区 -520..-636（高 116，
        //   正文可视高 116-34=82 canvas ÷ 实测行高 14.36 ≈ 5.7 行 ⇒ 全库最长 3 行（SHARED_WARCRY）留裕）→ 底部两钮 -644..-674。
        //   各控件 y 区间零重叠由 B20 源码锁钉住。
        private const float PickerScrollTopY = -158f;
        private const float PickerScrollH = 308f;
        private const float PickerSelectedY = -472f;
        private const float PickerSelectedNoteY = -494f;
        private const float PickerDetailY = -520f;
        private const float PickerDetailH = 116f;
        // B16：悬浮框跟随鼠标的偏移（不盖光标，右下 +16px；放不下翻到左/上）
        private const float PickerTooltipMouseOffset = 16f;

        // ---------------- 文案常量（逐字取 v4 样图 / spec） ----------------
        public const string TitleText = "成长路线";
        public const string HintLeftText = "切换武魂会清空当前路线（可在「保存到预设」里存 / 读）";
        public const string HintPersistText = "路线随世界存档保存（同世界共用）";
        public const string SaveToastText = "✓ 已记住 · 成长路线已保存";
        public const string SavePresetLabel = "保存到预设";
        public const string SaveLabel = "保存";
        public const string PickerBtnPickText = "点击选择技能";
        public const string PickerBtnChangeText = "已安排 · 点击更换";
        public const string AcquiredPillText = "✓ 已获得 · 不可改";
        public const string LockedPillText = "固定 · 不可改";
        public const string EmptySlotNameText = "槽位空";
        public const string TrueBodyNameText = "武魂真身";
        public const string TrueBodyTagText = "固定 · 不参与路线";
        public const string TrueBodyLockLineText = "锁定不可改（第 7 魂技固定为武魂真身）";
        public const string PresetBarLabelText = "预设:";
        public const string LegendLine1 = "状态：金边实心＋金徽＝已获得（锁定不可改） ｜ 棕底金边＝已安排（点击更换；右侧 × ＝清除安排·清回空槽） ｜ 凹槽＝空槽（点击选择） ｜ 锁＝武魂真身（固定）";
        public const string LegendLine2 = "上限＝含体质加成的实际吸纳上限（绿数字＝上限年 与 体质加成量）；预览按「体质后上限年」算；预设档位/年份同取体质后上限年。";
        // B5 · m9（spec §3.1 末句）：主面板图例补「按吸收环序绑定」小字（技能页换序后 Slot ≠ 环序，路线仍按环序取）
        // B6 · N5：错字「授与」→「授予」（spec §11 与 mockup-notes v5 均记作「授予」）
        public const string LegendLine3 = "路线按吸收环序绑定：第 N 环 → 第 N 格（技能页换过序时以环序为准，授予仍落最小空位）。";
        // B5 · M3：保存到预设浮层文案
        public const string PresetPickTitleText = "保存到预设 —— 选一个位置";
        public const string PresetPickHintText = "点空位直接存入；点已占用位置需再点一次确认覆盖（不再自动覆盖预设 1）；右侧「清除」删掉该预设。";
        public const string PresetClearLabel = "清除";
        // B5 · n1：折叠三角（样图 v4 画 ▾/▸ 矢量，但字体无此二字形 ⇒ 保留 ASCII v/>：
        // 全仓字形锁 UxBatch20261215Tests.D20_NoRenderableMissingGlyph_Literals_InCode 明禁代码态出现 ▾/▸）
        public const string TierTriangleExpanded = "v ";
        public const string TierTriangleCollapsed = "> ";
        public const string PickerLegendText = "预览 = 预设档位值 → 本槽值（↑ 升 / ↓ 降）；档位名「第N档 · 上限 X 年」取体质后上限年；默认只展开「符合」的档位（≤ 当前槽位档）；已勾「只看可选」时灰行不显示。";
        public const string PickerOnlyOutHint = "高于本槽 → 入槽后数值缩小 ↓ · 点段头展开";
        public const string PickerOnlyInHint = "低于本槽 → 入槽后数值放大 ↑";
        public const string PickerCurrentTierText = "▶ 当前槽位档 · 打开时自动聚焦在此";
        public const string PickerMatchText = "与本槽匹配";
        public const string PickerConfirmText = "确认放入";
        public const string PickerCancelText = "取消";
        public const string PickerTabOfficialText = "官方";
        public const string PickerTabCustomText = "自定义";
        public const string PickerFilterAllText = "全部";
        public const string PickerFilterActiveText = "主动";
        public const string PickerFilterPassiveText = "被动";
        public const string PickerCollapseAllText = "全部收起";
        public const string PickerExpandAllText = "全部展开";
        public const string PickerOnlyPickableText = "只看可选（默认开）";
        public const string PickerNoneSelectedText = "已选：（未选择）";

        // ---------------- 配色（B11 起：Col* 常量存「预补偿输入值」= Comp(样图 sRGB 目标色)，进 Image/Text 前仍统一过 DdUiKit.K） ----------------
        // B11 · 2026-12-23：真机实测（尘 Win+Shift+S 截图 vs mtb shot）——游戏里 Image.color / Text.color 传什么就显示什么
        //   （值×255 直接上屏，不再做 sRGB 编码），而 DdUiKit.K(c) = c^2.2 线性化会把每个过 K 的颜色压暗成 (sRGB/255)^2.2
        //   （例：木底 (185,160,119) 上屏成 (126,91,50)）。故本面板所有「给 .color / 经 NewText/NewImage/NewHollowImage/
        //   NewGlassButton/NewVerticalScrollView/PaintGlassButton/Outline 最终过 K() 的 sRGB 目标色」一律先经 Comp（逐通道
        //   t^(1/2.2)、alpha 不变）预补偿，使 K(Comp(t)) == t ⇒ 真机上屏色 == 样图 sRGB 目标色。富文本 <color=#RRGGBB>
        //   不走 K ⇒ Hex* 保持样图原值，禁补偿。DdUiKit.K 全局语义不动（其它面板依赖）。

        /// <summary>样图 sRGB 目标色 → 预补偿输入值（逐通道 t^(1/2.2)，alpha 不变）；与 DdUiKit.K（c^2.2）互逆：K(Comp(t)) == t。</summary>
        private static Color Comp(Color srgb)
        {
            return new Color(
                Mathf.Pow(Mathf.Clamp01(srgb.r), 1f / 2.2f),
                Mathf.Pow(Mathf.Clamp01(srgb.g), 1f / 2.2f),
                Mathf.Pow(Mathf.Clamp01(srgb.b), 1f / 2.2f),
                srgb.a);
        }

        // B10 · 2026-12-23（尘端内反馈「配色完全不一样、很多字看不清」）：逐屏对齐 mockup v4 调色板真源
        //   .scratch/mp-growth-route/mockups/draw-mockups.ps1 顶部（$wood/$woodDk/$panel/$tabOn/$card/$cardBd/$gold/
        //   $goldDim/$ink/$inkDim/$white/$subWarm/$slotBg/$slotSub/$planBg/$chipBg/$warnCol/$infoCol/$badCol/$okCol/
        //   $upCol/$dnCol/$sameCol/$greenDk/$greenLt/$bannerY/$bannerB）。括号内 = 样图 RGB/255 sRGB 目标；B11 起经 Comp 预补偿，K(常量) 才是真机上屏值。
        private static readonly Color ColWood = Comp(new Color(0.725f, 0.627f, 0.467f, 1f));        // $wood(185,160,119) 主面板/选技底（样图外框填充色）
        private static readonly Color ColWoodDk = Comp(new Color(0.420f, 0.337f, 0.220f, 1f));      // $woodDk(107,86,56) 外框/空槽边
        private static readonly Color ColTabOn = Comp(new Color(0.627f, 0.384f, 0.176f, 1f));       // $tabOn(160,98,45) 主按钮/激活页签
        private static readonly Color ColCard = Comp(new Color(0.290f, 0.231f, 0.157f, 1f));        // $card(74,59,40) 标题条/已获得行/预设浮层/弹窗底
        private static readonly Color ColCardBd = Comp(new Color(0.788f, 0.647f, 0.353f, 1f));      // $cardBd(201,165,90) 金边
        private static readonly Color ColGold = Comp(new Color(0.941f, 0.816f, 0.502f, 1f));        // $gold(240,208,128) 金标题/金字
        private static readonly Color ColGoldDim = Comp(new Color(0.667f, 0.580f, 0.412f, 1f));     // $goldDim(170,148,105) 暗金
        private static readonly Color ColInk = Comp(new Color(0.227f, 0.173f, 0.110f, 1f));         // $ink(58,44,28) 深墨（浅底字）
        private static readonly Color ColLockedText = Comp(new Color(0.769f, 0.690f, 0.533f, 1f));  // $goldDim(170,148,105) 提亮档 (196,176,136)：锁定行深底 5.99:1
        private static readonly Color ColWhite = Comp(new Color(0.922f, 0.882f, 0.804f, 1f));       // $white(235,225,205)
        private static readonly Color ColSubWarm = Comp(new Color(0.816f, 0.761f, 0.659f, 1f));     // $subWarm(208,194,168)
        // 空槽凹槽底：样图 $slotBg(146,124,88) 的提亮档 (172,150,112)——保「浅棕凹槽 + 深墨字」观感，同时把深墨字对比 3.37→4.72:1
        private static readonly Color ColEmptyRowBg = Comp(new Color(0.675f, 0.588f, 0.439f, 1f));
        private static readonly Color ColPlanBg = Comp(new Color(0.345f, 0.275f, 0.188f, 1f));      // $planBg(88,70,48) 已安排行底
        private static readonly Color ColChipBg = Comp(new Color(0.220f, 0.176f, 0.122f, 1f));      // $chipBg(56,45,31) 胶囊/小按钮底
        private static readonly Color ColBtnDarkBg = Comp(new Color(0.361f, 0.290f, 0.196f, 1f));   // 样图 (92,74,50) 次按钮/徽章底
        private static readonly Color ColBadEmptyBg = Comp(new Color(0.698f, 0.620f, 0.478f, 1f));  // 样图 (120,104,76) 提亮档 (178,158,122)：墨色序号 5.18:1
        private static readonly Color ColBadLockedBg = Comp(new Color(0.275f, 0.227f, 0.165f, 1f)); // 样图 (70,58,42) 锁定行徽章底
        private static readonly Color ColClearBd = Comp(new Color(0.463f, 0.392f, 0.282f, 1f));     // 样图 (118,100,72) ✕ 清除钮边
        private static readonly Color ColClearText = Comp(new Color(0.690f, 0.596f, 0.431f, 1f));   // 样图 (176,152,110) ✕ 清除钮字
        private static readonly Color ColPickBtnBg = Comp(new Color(0.698f, 0.612f, 0.463f, 1f));   // 样图 (166,144,106) 提亮档 (178,156,118)：墨字 5.08:1
        private static readonly Color ColPickBtnBd = Comp(new Color(0.376f, 0.306f, 0.204f, 1f));   // 样图 (96,78,52) 空槽选择钮边
        private static readonly Color ColSameCol = Comp(new Color(0.635f, 0.596f, 0.525f, 1f));     // $sameCol(162,152,134) 灰行字提亮档（深底 ≥4.5:1）
        private static readonly Color ColBadCol = Comp(new Color(0.871f, 0.463f, 0.361f, 1f));      // $badCol(222,118,92)
        private static readonly Color ColOkCol = Comp(new Color(0.494f, 0.769f, 0.518f, 1f));       // $okCol(126,196,132)
        private static readonly Color ColWarnBannerBd = Comp(new Color(0.667f, 0.471f, 0.102f, 1f)); // $bannerB(170,120,26)
        private static readonly Color ColToastBg = Comp(new Color(0.165f, 0.275f, 0.180f, 1f));     // 样图 toast 底 (42,70,46)
        private static readonly Color ColListBg = Comp(new Color(0.204f, 0.165f, 0.118f, 1f));      // 样图选技列表底板 (52,42,30)
        private static readonly Color ColTierNormalBg = Comp(new Color(0.329f, 0.267f, 0.180f, 1f)); // 样图展开段头底 (84,68,46)
        private static readonly Color ColTierCollapsedBg = Comp(new Color(0.275f, 0.227f, 0.165f, 1f)); // 样图收起段头底 (70,58,42)
        private static readonly Color ColTierCollapsedBd = Comp(new Color(0.439f, 0.369f, 0.259f, 1f)); // 样图收起段头边 (112,94,66)
        private static readonly Color ColTableBg = Comp(new Color(0.235f, 0.188f, 0.133f, 1f));     // 样图弹窗表区底 (60,48,34)
        private static readonly Color ColTableBd = Comp(new Color(0.431f, 0.361f, 0.251f, 1f));     // 样图弹窗表区边 (110,92,64)
        private static readonly Color ColTableText = Comp(new Color(0.910f, 0.871f, 0.792f, 1f));   // 样图表正文 (232,222,202)
        private static readonly Color ColSearchBg = Comp(new Color(0.227f, 0.180f, 0.125f, 1f));    // 样图搜索框底 (58,46,32)
        private static readonly Color ColCancelBg = Comp(new Color(0.424f, 0.353f, 0.243f, 1f));    // 样图弹窗取消钮底 (120,102,74) 微压暗档 (108,90,62)：白字 5.11:1
        private static readonly Color ColTextWarm = Comp(new Color(0.784f, 0.729f, 0.627f, 1f));    // 样图 (200,186,160) 深底说明字
        private static readonly Color ColTextFootnote = Comp(new Color(0.745f, 0.698f, 0.620f, 1f)); // 样图小注提亮档 (190,178,158)（原 (160,148,128) 对深卡只有 3.6:1）
        private static readonly Color ColTextLowHint = Comp(new Color(0.886f, 0.745f, 0.439f, 1f)); // 样图 (226,190,112) 低→高黄小字
        private static readonly Color ColCardAcquired = Comp(new Color(0.290f, 0.231f, 0.157f, 1f)); // 已获得行底 = $card（金边金徽）
        private static readonly Color ColCardEmpty = Comp(new Color(0.675f, 0.588f, 0.439f, 1f));   // 空槽行底 = $slotBg 提亮档（浅棕凹槽）
        private static readonly Color ColCardLocked = Comp(new Color(0.235f, 0.192f, 0.137f, 1f));  // 锁真身行底 样图 (60,49,35)
        private static readonly Color ColWarnBanner = Comp(new Color(0.965f, 0.769f, 0.282f, 1f));  // $bannerY(246,196,72)
        private static readonly Color ColRowWarm = Comp(new Color(0.259f, 0.196f, 0.137f, 1f));     // 选技行·主动偏暖 (66,50,35)
        private static readonly Color ColRowCool = Comp(new Color(0.212f, 0.216f, 0.231f, 1f));     // 选技行·被动偏冷 (54,55,59)
        private static readonly Color ColRowBlocked = Comp(new Color(0.188f, 0.153f, 0.110f, 1f));  // 选技灰行 (48,39,28)
        private static readonly Color ColRowSelected = Comp(new Color(0.408f, 0.322f, 0.196f, 1f)); // 选技已选行 (104,82,50)
        private static readonly Color ColGreenText = Comp(new Color(0.494f, 0.769f, 0.518f, 1f));   // $okCol(126,196,132) toast 文字
        // B5 · m6：选技层「当前槽位档」段头高亮（样图 v4：暗金底 #6A542C + 金边 + 左金条 + 金字）
        private static readonly Color ColTierCurrentBg = Comp(new Color(0.415f, 0.329f, 0.173f, 1f));
        // B7 · T2（2026-12-23，mockup v4 注释「当前 1 用暗橙加粗」）：预设条当前预设数字色（样图 RGB 142,78,26）
        private static readonly Color ColPresetCurrent = Comp(new Color(0.557f, 0.306f, 0.102f, 1f));

        // 富文本色（与 Core GrowthTextStyle 一一对应；面板只负责把 Style 转成 <color> 标签）
        // 深底档（已安排行 planBg / 弹窗卡 card / 选技行）与浅底档（空槽凹槽 / 选技浅木底：样图 $greenLt #0A4820 的加深档 #063416，浅底 4.87~5.53:1）两套
        private const string HexGreen = "#7ED88C";
        private const string HexGreenLt = "#063416";
        private const string HexUp = "#86E092";
        private const string HexDown = "#F47A68";
        private const string HexWarnOrange = "#F49E46";
        private const string HexInfoBlue = "#94CEEC";
        private const string HexHintYellow = "#F6C448";

        // ---------------- 主面板节点引用 ----------------
        private GameObject canvasGo;
        private RectTransform panel;
        private Text titleText;
        private Text wuhunChipText;
        private Text hintText;
        private Text toastText;
        private RectTransform toastBg;
        private Text legendText;
        private RectTransform presetBarRoot;
        private Text persistNoteText;
        // B5 · M3：预设选择浮层（主面板内子层，不进 UiModalStack；B7 · T4/N11 起 13 个交互件已登记探针 growth.presetpick.*）
        private RectTransform presetPickRoot;
        private Text presetPickStatusText;
        private readonly Button[] presetPickRows = new Button[GrowthRouteRules.MaxPresets + 1];
        private readonly Button[] presetPickClearButtons = new Button[GrowthRouteRules.MaxPresets + 1];
        private Button presetPickCancelButton;
        private bool presetPickOpen;
        private int presetPickConfirmIndex;
        private Text presetBarLabel;
        private Button btnClose;
        private Button btnSave;
        private Button btnSavePreset;

        private sealed class SlotRow
        {
            public int Slot;
            public RectTransform Root;
            public Image Bg;
            public Image Border;
            public Image BadgeBg;
            public Text BadgeText;
            public Text SlotLabel;
            public Text NameText;
            public Text TypeText;
            public Text ChipText;
            public Text Line2;
            public Text Line3;
            public Button PickBtn;
            public Button ClearBtn;
        }

        private readonly List<SlotRow> rows = new List<SlotRow>();
        private readonly List<Button> activeClearButtons = new List<Button>();
        private readonly List<Button> activePresetButtons = new List<Button>();

        // ---------------- 选技层节点引用 ----------------
        private GameObject pickerCanvasGo;
        private RectTransform pickerPanel;
        private Text pickerTitleText;
        private Text pickerDescText;
        private Text pickerCapText;
        private RectTransform pickerSearchRoot;
        private TMP_InputField pickerSearchField;
        private Button btnPickerClose;
        private Button btnOnlyPickable;
        private Button btnTabOfficial;
        private Button btnTabCustom;
        private Button btnFilterAll;
        private Button btnFilterActive;
        private Button btnFilterPassive;
        private Button btnCollapseAll;
        private Button btnExpandAll;
        private Text pickerLegendText;
        private Text pickerCountText;
        private ScrollRect pickerScroll;
        private RectTransform pickerContent;
        private Text pickerSelectedText;
        private Text pickerSelectedNote;
        private Button btnPickerCancel;
        private Button btnPickerConfirm;
        private readonly List<Button> pickerRowButtons = new List<Button>();
        private readonly List<Button> pickerTierButtons = new List<Button>();
        private readonly RectTransform[] pickerTierHeaders = new RectTransform[GrowthRouteRules.SlotArrayLength];
        // B15：选技行悬停悬浮框（挂在 pickerCanvasGo 根下、不在滚动 mask 内，否则被裁）
        private RectTransform pickerTooltipRoot;
        private Image pickerTooltipBg;
        private Text pickerTooltipTitle;
        private Text pickerTooltipBody;
        // B16：底部固定详情栏（当前选中行：标题 + 完整描述 + 本槽生效数值行；未选中时显示占位）
        private Text pickerDetailTitle;
        private Text pickerDetailBody;

        // ---------------- 年份弹窗节点引用 ----------------
        private GameObject warnCanvasGo;
        private RectTransform warnPanel;
        private Text warnBannerText;
        private Text warnOnlyHintText;
        private Text warnNoteText;
        private Text warnTableHeaderText;
        private RectTransform warnRowsRoot;
        private RectTransform warnRowsBox;
        private Image warnRowsBoxImg;
        private RectTransform warnRowsBoxBorder;
        private Text warnFootnoteText;
        private Text warnLowToHighText;
        private Text warnAfterText;
        private Button btnWarnCancel;
        private Button btnWarnConfirm;
        // B5 · M2：两个按钮的根 Rect（NewGlassButton 的 Button 挂在子节点 Bg 上，位移要改根节点）
        private RectTransform warnCancelRect;
        private RectTransform warnConfirmRect;

        // ---------------- 状态 ----------------
        private bool built;
        private bool shown;
        private bool readOnly;
        private string[] draftSlots = GrowthRouteRules.CreateEmptySlotArray();
        private string draftWuhunId = "";
        private bool draftDirty;
        private string toast = "";
        private float toastUntil;
        private float nextRefreshAt;

        // 选技池快照（打开面板时取一次：spec §6.4 一屏一次，禁按行重读盘）
        private readonly List<SkillSystem.GrantPoolViewEntry> poolView = new List<SkillSystem.GrantPoolViewEntry>();
        private string poolWuhunId = "";

        // 选技层状态
        private bool pickerOpen;
        private int pickerSlot;
        private bool pickerTabCustom;
        private bool pickerOnlyPickable = true;
        private int pickerFilter;
        private string pickerSearch = "";
        private string pickerSelectedId = "";
        private readonly bool[] pickerTierExpanded = new bool[GrowthRouteRules.SlotArrayLength];

        // 年份弹窗状态
        private bool warnOpen;
        private GrowthMismatchDialog pendingWarn;
        private string pendingWarnSkillId = "";

        // ---------------- 入口按钮（角色页技能子页签右上角第 4 颗；Q1 = A） ----------------

        private static Button s_entryBtn;

        /// <summary>在技能子页签右上角挂「成长路线」入口（与工坊/演出精调/管理并排，排在它们左侧；幂等）。</summary>
        public static void BuildEntry(RectTransform skillsView)
        {
            if (skillsView == null) return;
            var existing = skillsView.Find("GrowthRouteEntry");
            if (existing != null) UnityEngine.Object.Destroy(existing.gameObject);

            // 入口 x 由 EntryButtonStrip 从右到左紧挨排布（Relayout 动态写 anchoredPosition.x；隐藏不占位、可见贴紧）。
            // 原固定右对齐锚点（forge w-88 / tuning w-172 / admin w-264 / growthroute w-352 / tune w-440）与 float w 计算已移除。
            // B35：角色界面入口钮与「属性/技能/魂骨」页签同一 Legacy 皮肤（字色交给 DdTabButton 按态走）。
            var btn = DdUiKit.NativeTab(skillsView, "GrowthRouteEntry", "成长路线",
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
                var go = new GameObject("DouluoDalu_GrowthRouteHost");
                UnityEngine.Object.DontDestroyOnLoad(go);
                go.AddComponent<GrowthRoutePanel>();
            }
            if (Instance != null) Instance.Show();
        }

        // ============================================================================================
        // 构建（一次）
        // ============================================================================================

        void Awake()
        {
            Instance = this;
            Build();
        }

        private void Build()
        {
            DdUiKit.GetFont();

            canvasGo = new GameObject("DouluoDalu_GrowthRoute");
            canvasGo.transform.SetParent(transform, false);
            SetupCanvas(canvasGo, SortFallbackMain);
            EnsureEventSystem();

            DdUiKit.NewBackdrop(canvasGo.transform, "Backdrop", new Color(0f, 0f, 0f, 0.55f), true);
            panel = DdUiKit.NewWoodCenteredPanel(canvasGo.transform, "Panel", new Vector2(PanelW, PanelH), 6f, 4f);
            PaintPanelSkin(panel, ColWood, ColWoodDk, 6f, 4f);

            BuildHeader();
            BuildSlotList();
            BuildFooter();
            BuildPickerCanvas();
            BuildWarnCanvas();
            BuildPresetPicker();

            // 全局 Esc 预处理器单槽：注册工坊的链式处理器（它先收工坊下拉、再尾链 GrowthRoutePanel.ConsumeEscPreHandler）。
            UiModalStack.RegisterEscPreHandler(SkillForgePanel.ConsumeDropdownEscape);

            built = true;
            canvasGo.SetActive(false);
        }

        // ============================================================================================
        // B10 · 2026-12-23：换肤助手（只改本面板实例与按钮皮肤，不动 DdUiKit 全局 r38 独立面板口径）
        // ============================================================================================

        /// <summary>
        /// 独立面板换肤：Bg 由「原版浅木纹贴图（偏白）」改为纯色圆角 <paramref name="fill"/>（样图 $wood）；
        /// Border 由 r38 的 α=0 改为可见 <paramref name="border"/> 环（borderExtra = 外扩像素，4 ⇒ 2px 边）。
        /// </summary>
        private static void PaintPanelSkin(RectTransform root, Color fill, Color border, float radius, float borderExtra)
        {
            if (root == null) return;
            var bg = root.Find("Bg") as RectTransform;
            if (bg != null)
            {
                var bgImg = bg.GetComponent<Image>();
                if (bgImg != null)
                {
                    bgImg.sprite = DdUiKit.RoundSprite(radius);
                    bgImg.type = Image.Type.Sliced;
                    bgImg.color = DdUiKit.K(fill);
                }
            }
            var borderRt = root.Find("Border") as RectTransform;
            if (borderRt != null)
            {
                var borderImg = borderRt.GetComponent<Image>();
                if (borderImg != null) borderImg.color = DdUiKit.K(border);
                if (borderExtra > 0f && root.sizeDelta.x > 0f && root.sizeDelta.y > 0f)
                    borderRt.sizeDelta = new Vector2(root.sizeDelta.x + borderExtra, root.sizeDelta.y + borderExtra);
            }
        }

        /// <summary>
        /// 玻璃按钮逐态换色（底 / 边 / 字；不改 NewGlassButton 全局皮肤）。无 Border 节点的按钮按需补 1px 空心边（仅建一次）；
        /// keepDisabledTint = true 时把 ColorBlock.disabledColor 归白（非交互胶囊保持样图配色，不压灰）。
        /// </summary>
        private static void PaintGlassButton(Button btn, Color fill, Color? border, Color labelColor, bool bold = false, bool keepDisabledTint = false)
        {
            if (btn == null) return;
            Image bg = btn.GetComponent<Image>();
            if (bg != null) bg.color = DdUiKit.K(fill);
            Transform root = btn.transform.parent;
            if (root != null)
            {
                Transform borderTr = root.Find("Border");
                if (borderTr == null && border.HasValue)
                {
                    var rt = root as RectTransform;
                    Vector2 size = rt != null ? rt.sizeDelta : new Vector2(1f, 1f);
                    Image added = DdUiKit.NewHollowImage(root, "Border", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                        Vector2.zero, new Vector2(size.x + 2f, size.y + 2f), border.Value, 4f, 1f, false);
                    if (added != null) added.transform.SetAsFirstSibling();
                }
                else if (borderTr != null)
                {
                    var bimg = borderTr.GetComponent<Image>();
                    if (bimg != null)
                    {
                        if (border.HasValue) bimg.color = DdUiKit.K(border.Value);
                        else bimg.enabled = false;
                    }
                }
                TMP_Text label = DdUiKit.GlassButtonLabel(btn);
                if (label != null)
                {
                    label.color = DdUiKit.K(labelColor);
                    label.fontStyle = bold ? FontStyles.Bold : FontStyles.Normal;
                }
            }
            ColorBlock cb = btn.colors;
            cb.disabledColor = keepDisabledTint ? Color.white : new Color(0.62f, 0.62f, 0.62f, 0.85f);
            btn.colors = cb;
        }

        private static void SetupCanvas(GameObject go, int sortingOrder)
        {
            var canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = sortingOrder;
            var scaler = go.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;
            go.AddComponent<GraphicRaycaster>();
        }

        private void BuildHeader()
        {
            var tl = new Vector2(0f, 1f);
            var tr = new Vector2(1f, 1f);

            // B30（2026-12-23 尘）：标题条左右与面板内容区对齐（左/右各 16 = Hint / Legend / PersistNote 同一内边），
            // 不再内缩 10「挂中间」。条高 38、顶距 8 ⇒ 垂直中线 = 8 + 38/2 = 27；栏内控件一律高 28、顶距 13 ⇒
            // 中线 27（上下各留 5）⇒ 标题 / 武魂 chip / 保存 / 保存到预设 / × 全部落在同一垂直中线上。
            // 左右内边距对称（左 16 == 右 16）、按钮间距 8、标题框与 chip 间距 12（不重叠）。
            const float barX = 16f;
            const float barY = -8f;
            const float barH = 38f;
            const float ctlY = -13f;
            const float ctlH = 28f;
            const float padX = 16f;
            const float titleW = 96f;
            const float chipW = 214f;
            const float chipGap = 12f;
            const float closeW = 36f;
            const float presetW = 116f;
            const float saveW = 76f;
            const float btnGap = 8f;
            const float closeRight = barX + padX;
            const float presetRight = closeRight + closeW + btnGap;
            const float saveRight = presetRight + presetW + btnGap;

            // B10：标题条（样图：深棕 $card 底 + 金边 $cardBd 2px）
            var titleBar = DdUiKit.NewRect(panel, "TitleBar", tl, tl, tl);
            titleBar.anchoredPosition = new Vector2(barX, barY);
            titleBar.sizeDelta = new Vector2(PanelW - barX * 2f, barH);
            var titleBarImg = titleBar.gameObject.AddComponent<Image>();
            titleBarImg.sprite = DdUiKit.RoundSprite(5f);
            titleBarImg.type = Image.Type.Sliced;
            titleBarImg.color = DdUiKit.K(ColCard);
            titleBarImg.raycastTarget = false;
            DdUiKit.NewHollowImage(panel, "TitleBarBorder", tl, tl, tl, new Vector2(barX, barY), new Vector2(PanelW - barX * 2f, barH), ColCardBd, 5f, 2f, false);

            titleText = DdUiKit.NewText(panel, "Title", tl, tl, new Vector2(barX + padX, ctlY), new Vector2(titleW, ctlH), 20,
                ColGold, TextAnchor.MiddleLeft,
                HorizontalWrapMode.Overflow, VerticalWrapMode.Overflow, false);
            titleText.text = TitleText;

            // B10：武魂 chip（样图：深棕底 + 暗金边，暖白字）
            float chipX = barX + padX + titleW + chipGap;
            var chipBg = DdUiKit.NewRect(panel, "WuhunChipBg", tl, tl, tl);
            chipBg.anchoredPosition = new Vector2(chipX, ctlY);
            chipBg.sizeDelta = new Vector2(chipW, ctlH);
            var chipBgImg = chipBg.gameObject.AddComponent<Image>();
            chipBgImg.sprite = DdUiKit.RoundSprite(4f);
            chipBgImg.type = Image.Type.Sliced;
            chipBgImg.color = DdUiKit.K(ColBtnDarkBg);
            chipBgImg.raycastTarget = false;
            DdUiKit.NewHollowImage(panel, "WuhunChipBorder", tl, tl, tl, new Vector2(chipX, ctlY), new Vector2(chipW, ctlH), ColGoldDim, 4f, 1f, false);

            wuhunChipText = DdUiKit.NewText(panel, "WuhunChip", tl, tl, new Vector2(chipX + 12f, ctlY), new Vector2(300f, ctlH), 13,
                ColWhite, TextAnchor.MiddleLeft,
                HorizontalWrapMode.Overflow, VerticalWrapMode.Overflow, false);
            wuhunChipText.text = "当前武魂：—";

            btnClose = DdUiKit.NewGlassButton(panel, "BtnClose", tr, tr, tr, new Vector2(-closeRight, ctlY), new Vector2(closeW, ctlH), "×", 16, false);
            btnClose.onClick.AddListener(Hide);
            PaintGlassButton(btnClose, ColBtnDarkBg, ColGoldDim, ColGold, true);

            btnSavePreset = DdUiKit.NewGlassButton(panel, "BtnSavePreset", tr, tr, tr, new Vector2(-presetRight, ctlY), new Vector2(presetW, ctlH), SavePresetLabel, 12, false);
            btnSavePreset.onClick.AddListener(OnSavePresetClick);
            PaintGlassButton(btnSavePreset, ColBtnDarkBg, ColGoldDim, ColGold, true);

            btnSave = DdUiKit.NewGlassButton(panel, "BtnSave", tr, tr, tr, new Vector2(-saveRight, ctlY), new Vector2(saveW, ctlH), SaveLabel, 12, true);
            btnSave.onClick.AddListener(OnSaveClick);
            PaintGlassButton(btnSave, ColTabOn, ColGold, ColWhite, true);

            hintText = DdUiKit.NewText(panel, "Hint", tl, tl, new Vector2(16f, -48f), new Vector2(560f, 20f), 12,
                ColInk, TextAnchor.MiddleLeft,
                HorizontalWrapMode.Overflow, VerticalWrapMode.Overflow, false);
            hintText.text = HintLeftText;

            toastBg = DdUiKit.NewRect(panel, "ToastBg", tl, tl, tl);
            toastBg.anchoredPosition = new Vector2(586f, -46f);
            toastBg.sizeDelta = new Vector2(300f, 22f);
            var toastImg = toastBg.gameObject.AddComponent<Image>();
            toastImg.sprite = DdUiKit.RoundSprite(4f);
            toastImg.type = Image.Type.Sliced;
            toastImg.color = DdUiKit.K(ColToastBg);
            toastImg.raycastTarget = false;
            DdUiKit.NewHollowImage(toastBg, "ToastBorder", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(300f, 22f), ColOkCol, 4f, 1f, false);
            toastBg.gameObject.SetActive(false);

            toastText = DdUiKit.NewText(panel, "Toast", tl, tl, new Vector2(586f, -46f), new Vector2(300f, 22f), 12,
                ColGreenText, TextAnchor.MiddleCenter, HorizontalWrapMode.Overflow, VerticalWrapMode.Overflow, false);
            toastText.text = "";

            persistNoteText = DdUiKit.NewText(panel, "PersistNote", tr, tr, new Vector2(-16f, -48f), new Vector2(220f, 20f), 11,
                ColInk, TextAnchor.MiddleRight,
                HorizontalWrapMode.Overflow, VerticalWrapMode.Overflow, false);
            persistNoteText.text = HintPersistText;
        }

        private void BuildSlotList()
        {
            const float scrollH = 578f;
            var scroll = DdUiKit.NewVerticalScrollView(panel, "SlotList",
                new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -74f), new Vector2(PanelW - 44f, scrollH), RowSpacing, 8f, new Color(0f, 0f, 0f, 0f));
            RectTransform content = scroll.content;
            const float rowW = PanelW - 44f - 14f - 16f;
            for (int slot = 1; slot <= GrowthRouteRules.SlotCount; slot++) rows.Add(BuildSlotRow(content, slot, rowW));
        }

        private SlotRow BuildSlotRow(RectTransform content, int slot, float rowW)
        {
            var row = new SlotRow { Slot = slot };
            var go = new GameObject("SlotRow" + slot, typeof(RectTransform), typeof(LayoutElement));
            var rt = (RectTransform)go.transform;
            rt.SetParent(content, false);
            rt.sizeDelta = new Vector2(rowW, RowH);
            var le = go.GetComponent<LayoutElement>();
            le.preferredHeight = RowH;
            le.minHeight = RowH;
            row.Root = rt;

            // B10：行边框 2px（样图逐态：已获得 $cardBd / 已安排 $goldDim / 空槽与锁 $woodDk）
            var borderRect = DdUiKit.NewRect(go.transform, "RowBorder", Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f));
            borderRect.offsetMin = Vector2.zero;
            borderRect.offsetMax = Vector2.zero;
            row.Border = borderRect.gameObject.AddComponent<Image>();
            row.Border.sprite = DdUiKit.HollowSprite(4f, 2f);
            row.Border.type = Image.Type.Sliced;
            row.Border.color = DdUiKit.K(ColWoodDk);
            row.Border.raycastTarget = false;

            var bgRect = DdUiKit.NewRect(go.transform, "RowBg", Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f));
            bgRect.offsetMin = Vector2.zero;
            bgRect.offsetMax = Vector2.zero;
            row.Bg = bgRect.gameObject.AddComponent<Image>();
            row.Bg.sprite = DdUiKit.RoundSprite(4f);
            row.Bg.type = Image.Type.Sliced;
            row.Bg.color = DdUiKit.K(ColCard);
            row.Bg.raycastTarget = false;

            var tl = new Vector2(0f, 1f);
            var tr = new Vector2(1f, 1f);

            row.BadgeBg = DdUiKit.NewImage(rt, "BadgeBg", tl, tl, new Vector2(10f, -12f), new Vector2(34f, 34f),
                ColBtnDarkBg, DdUiKit.RoundSprite(4f), Image.Type.Sliced, false);
            row.BadgeText = DdUiKit.NewText(rt, "Badge", tl, tl, new Vector2(10f, -12f), new Vector2(34f, 34f), 15,
                ColGold, TextAnchor.MiddleCenter,
                HorizontalWrapMode.Overflow, VerticalWrapMode.Overflow, false);
            row.BadgeText.text = slot.ToString(CultureInfo.InvariantCulture);

            row.SlotLabel = DdUiKit.NewText(rt, "SlotLabel", tl, tl, new Vector2(52f, -8f), new Vector2(80f, 22f), 12,
                ColWhite, TextAnchor.MiddleLeft,
                HorizontalWrapMode.Overflow, VerticalWrapMode.Overflow, false);
            row.SlotLabel.text = "第" + slot.ToString(CultureInfo.InvariantCulture) + "魂技";

            row.NameText = DdUiKit.NewText(rt, "Name", tl, tl, new Vector2(136f, -4f), new Vector2(170f, 22f), 16,
                ColWhite, TextAnchor.MiddleLeft,
                HorizontalWrapMode.Overflow, VerticalWrapMode.Overflow, false);
            row.NameText.text = "";

            row.TypeText = DdUiKit.NewText(rt, "TypeTag", tl, tl, new Vector2(310f, -8f), new Vector2(46f, 18f), 11,
                ColGold, TextAnchor.MiddleLeft,
                HorizontalWrapMode.Overflow, VerticalWrapMode.Overflow, false);
            row.TypeText.text = "";

            row.ChipText = DdUiKit.NewText(rt, "Chip", tl, tl, new Vector2(360f, -8f), new Vector2(360f, 18f), 11,
                ColGold, TextAnchor.MiddleLeft,
                HorizontalWrapMode.Overflow, VerticalWrapMode.Overflow, false);
            row.ChipText.text = "";

            row.Line2 = DdUiKit.NewText(rt, "Line2", tl, tl, new Vector2(136f, -24f), new Vector2(560f, 18f), 12,
                ColSubWarm, TextAnchor.MiddleLeft,
                HorizontalWrapMode.Overflow, VerticalWrapMode.Overflow, false);
            row.Line2.supportRichText = true;
            row.Line2.text = "";

            row.Line3 = DdUiKit.NewText(rt, "Line3", tl, tl, new Vector2(136f, -42f), new Vector2(690f, 15f), 11,
                ColSubWarm, TextAnchor.MiddleLeft,
                HorizontalWrapMode.Overflow, VerticalWrapMode.Overflow, false);
            row.Line3.supportRichText = true;
            row.Line3.text = "";

            int captured = slot;
            row.PickBtn = DdUiKit.NewGlassButton(rt, "PickBtn", tr, tr, tr, new Vector2(-40f, -16f), new Vector2(176f, 26f), PickerBtnPickText, 12, false);
            row.PickBtn.onClick.AddListener(delegate { OnPickClicked(captured); });
            PaintGlassButton(row.PickBtn, ColPickBtnBg, ColPickBtnBd, ColInk, true);

            row.ClearBtn = DdUiKit.NewGlassButton(rt, "ClearBtn", tr, tr, tr, new Vector2(-8f, -17f), new Vector2(24f, 24f), "×", 12, false);
            row.ClearBtn.onClick.AddListener(delegate { OnClearClicked(captured); });
            PaintGlassButton(row.ClearBtn, ColChipBg, ColClearBd, ColClearText);

            return row;
        }

        private void BuildFooter()
        {
            var bl = new Vector2(0f, 0f);
            var br = new Vector2(1f, 0f);
            legendText = DdUiKit.NewText(panel, "Legend", bl, bl, new Vector2(16f, 40f), new Vector2(PanelW - 32f, 58f), 11,
                ColInk, TextAnchor.LowerLeft,
                HorizontalWrapMode.Wrap, VerticalWrapMode.Overflow, false);
            legendText.text = LegendLine1 + "\n" + LegendLine2 + "\n" + LegendLine3;

            presetBarRoot = DdUiKit.NewRect(panel, "PresetBar", br, br, br);
            presetBarRoot.anchoredPosition = new Vector2(-16f, 12f);
            presetBarRoot.sizeDelta = new Vector2(320f, 22f);

            presetBarLabel = DdUiKit.NewText(presetBarRoot, "PresetLabel", new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
                new Vector2(0f, 0f), new Vector2(64f, 20f), 12, ColInk, TextAnchor.MiddleLeft,
                HorizontalWrapMode.Overflow, VerticalWrapMode.Overflow, false);
            presetBarLabel.text = PresetBarLabelText;
            presetBarRoot.gameObject.SetActive(false);
        }

        private void BuildPickerCanvas()
        {
            pickerCanvasGo = new GameObject("DouluoDalu_GrowthRoutePicker");
            pickerCanvasGo.transform.SetParent(transform, false);
            SetupCanvas(pickerCanvasGo, SortFallbackPicker);
            DdUiKit.NewBackdrop(pickerCanvasGo.transform, "PickerBackdrop", new Color(0f, 0f, 0f, 0.6f), true);
            pickerPanel = DdUiKit.NewWoodCenteredPanel(pickerCanvasGo.transform, "PickerPanel", new Vector2(PickerW, PickerH), 6f, 4f);
            PaintPanelSkin(pickerPanel, ColWood, ColWoodDk, 6f, 4f);

            var tl = new Vector2(0f, 1f);
            var tr = new Vector2(1f, 1f);

            // B10：选技层标题条（样图：深棕 $card 底 + 金边 $cardBd）
            var pickerTitleBar = DdUiKit.NewRect(pickerPanel, "PickerTitleBar", tl, tl, tl);
            pickerTitleBar.anchoredPosition = new Vector2(10f, -8f);
            pickerTitleBar.sizeDelta = new Vector2(PickerW - 20f, 36f);
            var pickerTitleBarImg = pickerTitleBar.gameObject.AddComponent<Image>();
            pickerTitleBarImg.sprite = DdUiKit.RoundSprite(5f);
            pickerTitleBarImg.type = Image.Type.Sliced;
            pickerTitleBarImg.color = DdUiKit.K(ColCard);
            pickerTitleBarImg.raycastTarget = false;
            DdUiKit.NewHollowImage(pickerPanel, "PickerTitleBarBorder", tl, tl, tl, new Vector2(10f, -8f), new Vector2(PickerW - 20f, 36f), ColCardBd, 5f, 2f, false);

            pickerTitleText = DdUiKit.NewText(pickerPanel, "PickerTitle", tl, tl, new Vector2(16f, -10f), new Vector2(760f, 28f), 18,
                ColGold, TextAnchor.MiddleLeft,
                HorizontalWrapMode.Overflow, VerticalWrapMode.Overflow, false);
            pickerTitleText.text = "";

            btnPickerClose = DdUiKit.NewGlassButton(pickerPanel, "BtnPickerClose", tr, tr, tr, new Vector2(-12f, -10f), new Vector2(36f, 26f), "×", 14, false);
            btnPickerClose.onClick.AddListener(ClosePicker);
            PaintGlassButton(btnPickerClose, ColBtnDarkBg, ColGoldDim, ColGold, true);

            pickerDescText = DdUiKit.NewText(pickerPanel, "PickerDesc", tl, tl, new Vector2(16f, -46f), new Vector2(620f, 18f), 11,
                ColInk, TextAnchor.MiddleLeft,
                HorizontalWrapMode.Overflow, VerticalWrapMode.Overflow, false);
            pickerDescText.text = "";

            pickerCapText = DdUiKit.NewText(pickerPanel, "PickerCap", tr, tr, new Vector2(-16f, -46f), new Vector2(340f, 18f), 11,
                ColInk, TextAnchor.MiddleRight,
                HorizontalWrapMode.Overflow, VerticalWrapMode.Overflow, false);
            pickerCapText.supportRichText = true;
            pickerCapText.text = "";

            btnTabOfficial = DdUiKit.NewGlassButton(pickerPanel, "TabOfficial", tl, tl, tl, new Vector2(16f, -70f), new Vector2(96f, 26f), PickerTabOfficialText, 12, false);
            btnTabOfficial.onClick.AddListener(delegate { OnPickerTab(false); });
            btnTabCustom = DdUiKit.NewGlassButton(pickerPanel, "TabCustom", tl, tl, tl, new Vector2(118f, -70f), new Vector2(96f, 26f), PickerTabCustomText, 12, false);
            btnTabCustom.onClick.AddListener(delegate { OnPickerTab(true); });

            pickerSearchRoot = DdUiKit.NewRect(pickerPanel, "SearchBox", tl, tl, tl);
            pickerSearchRoot.anchoredPosition = new Vector2(16f, -104f);
            pickerSearchRoot.sizeDelta = new Vector2(300f, 26f);
            pickerSearchField = BuildSearchField(pickerSearchRoot, pickerSearchRoot.sizeDelta);
            if (pickerSearchField != null)
                pickerSearchField.onValueChanged.AddListener(delegate { OnPickerSearchChanged(); });

            btnOnlyPickable = DdUiKit.NewGlassButton(pickerPanel, "OnlyPickable", tl, tl, tl, new Vector2(328f, -104f), new Vector2(160f, 26f), PickerOnlyPickableText, 12, false);
            btnOnlyPickable.onClick.AddListener(OnToggleOnlyPickable);

            btnFilterAll = DdUiKit.NewGlassButton(pickerPanel, "FilterAll", tl, tl, tl, new Vector2(496f, -104f), new Vector2(58f, 26f), PickerFilterAllText, 12, false);
            btnFilterAll.onClick.AddListener(delegate { OnPickerFilter(0); });
            btnFilterActive = DdUiKit.NewGlassButton(pickerPanel, "FilterActive", tl, tl, tl, new Vector2(558f, -104f), new Vector2(58f, 26f), PickerFilterActiveText, 12, false);
            btnFilterActive.onClick.AddListener(delegate { OnPickerFilter(1); });
            btnFilterPassive = DdUiKit.NewGlassButton(pickerPanel, "FilterPassive", tl, tl, tl, new Vector2(620f, -104f), new Vector2(58f, 26f), PickerFilterPassiveText, 12, false);
            btnFilterPassive.onClick.AddListener(delegate { OnPickerFilter(2); });

            btnCollapseAll = DdUiKit.NewGlassButton(pickerPanel, "CollapseAll", tl, tl, tl, new Vector2(688f, -104f), new Vector2(72f, 26f), PickerCollapseAllText, 11, false);
            btnCollapseAll.onClick.AddListener(OnCollapseAllTiers);
            PaintGlassButton(btnCollapseAll, ColBtnDarkBg, ColGoldDim, ColGold);
            btnExpandAll = DdUiKit.NewGlassButton(pickerPanel, "ExpandAll", tl, tl, tl, new Vector2(764f, -104f), new Vector2(72f, 26f), PickerExpandAllText, 11, false);
            btnExpandAll.onClick.AddListener(OnExpandAllTiers);
            PaintGlassButton(btnExpandAll, ColBtnDarkBg, ColGoldDim, ColGold);

            pickerLegendText = DdUiKit.NewText(pickerPanel, "PickerLegend", tl, tl, new Vector2(16f, -136f), new Vector2(PickerW - 200f, 16f), 10,
                ColInk, TextAnchor.MiddleLeft,
                HorizontalWrapMode.Overflow, VerticalWrapMode.Overflow, false);
            pickerLegendText.text = PickerLegendText;

            pickerCountText = DdUiKit.NewText(pickerPanel, "PickerCount", tr, tr, new Vector2(-16f, -136f), new Vector2(160f, 16f), 11,
                ColInk, TextAnchor.MiddleRight,
                HorizontalWrapMode.Overflow, VerticalWrapMode.Overflow, false);
            pickerCountText.text = "";

            // B16：滚动区收缩让位给底部固定详情栏（-158..-492）
            pickerScroll = DdUiKit.NewVerticalScrollView(pickerPanel, "PickerList",
                tl, tl, tl, new Vector2(16f, PickerScrollTopY), new Vector2(PickerW - 32f, PickerScrollH), 4f, 6f, ColListBg);
            pickerContent = pickerScroll.content;

            pickerSelectedText = DdUiKit.NewText(pickerPanel, "PickerSelected", tl, tl, new Vector2(16f, PickerSelectedY), new Vector2(640f, 20f), 13,
                ColInk, TextAnchor.MiddleLeft,
                HorizontalWrapMode.Overflow, VerticalWrapMode.Overflow, false);
            pickerSelectedText.text = PickerNoneSelectedText;

            pickerSelectedNote = DdUiKit.NewText(pickerPanel, "PickerSelectedNote", tl, tl, new Vector2(16f, PickerSelectedNoteY), new Vector2(700f, 18f), 11,
                ColInk, TextAnchor.MiddleLeft,
                HorizontalWrapMode.Overflow, VerticalWrapMode.Overflow, false);
            pickerSelectedNote.text = "";

            // B16：底部固定详情栏（深棕底 ColCard + 金边 ColCardBd，与标题条同观感；标题 + 完整描述 + 本槽生效数值行）
            var pickerDetailBox = DdUiKit.NewRect(pickerPanel, "PickerDetailBox", tl, tl, tl);
            pickerDetailBox.anchoredPosition = new Vector2(16f, PickerDetailY);
            pickerDetailBox.sizeDelta = new Vector2(PickerW - 32f, PickerDetailH);
            var pickerDetailBg = pickerDetailBox.gameObject.AddComponent<Image>();
            pickerDetailBg.sprite = DdUiKit.RoundSprite(4f);
            pickerDetailBg.type = Image.Type.Sliced;
            pickerDetailBg.color = DdUiKit.K(ColCard);
            pickerDetailBg.raycastTarget = false;
            DdUiKit.NewHollowImage(pickerDetailBox, "Border", Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f),
                Vector2.zero, Vector2.zero, ColCardBd, 4f, 2f, false);
            pickerDetailTitle = DdUiKit.NewText(pickerDetailBox, "Title", tl, tl, new Vector2(12f, -6f),
                new Vector2(PickerW - 56f, 20f), 13, ColGold, TextAnchor.MiddleLeft,
                HorizontalWrapMode.Overflow, VerticalWrapMode.Overflow, false);
            pickerDetailTitle.fontStyle = FontStyle.Bold;
            pickerDetailTitle.raycastTarget = false;
            pickerDetailTitle.text = PickerNoneSelectedText;
            pickerDetailBody = DdUiKit.NewText(pickerDetailBox, "Body", tl, tl, new Vector2(12f, -28f),
                new Vector2(PickerW - 56f, PickerDetailH - 34f), 11, ColWhite, TextAnchor.UpperLeft,
                HorizontalWrapMode.Wrap, VerticalWrapMode.Truncate, false);
            pickerDetailBody.raycastTarget = false;
            pickerDetailBody.text = "";

            // B19：底部两钮随面板长高下移（720 → 840 ⇒ y -644 → -756）；B20：面板回 720 ⇒ 两钮回 B13 原位 -644（x 不变，间隙 14）
            btnPickerCancel = DdUiKit.NewGlassButton(pickerPanel, "BtnPickerCancel", tr, tr, tr, new Vector2(-206f, -644f), new Vector2(96f, 30f), PickerCancelText, 13, false);
            btnPickerCancel.onClick.AddListener(ClosePicker);
            PaintGlassButton(btnPickerCancel, ColEmptyRowBg, ColWoodDk, ColInk, true);
            btnPickerConfirm = DdUiKit.NewGlassButton(pickerPanel, "BtnPickerConfirm", tr, tr, tr, new Vector2(-64f, -644f), new Vector2(128f, 30f), PickerConfirmText, 13, true);
            btnPickerConfirm.onClick.AddListener(OnPickerConfirm);
            PaintGlassButton(btnPickerConfirm, ColTabOn, ColCardBd, ColWhite, true);

            // B15：悬停悬浮框挂在 pickerCanvasGo 根下（不在 pickerScroll 滚动 mask 内）
            BuildPickerTooltip(pickerCanvasGo.transform);

            pickerCanvasGo.SetActive(false);
        }

        private static TMP_InputField BuildSearchField(RectTransform root, Vector2 size)
        {
            var bg = DdUiKit.NewImage(root, "Bg", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero,
                ColSearchBg, DdUiKit.RoundSprite(3f), Image.Type.Sliced, true);
            bg.rectTransform.anchorMin = Vector2.zero;
            bg.rectTransform.anchorMax = Vector2.one;
            bg.rectTransform.offsetMin = Vector2.zero;
            bg.rectTransform.offsetMax = Vector2.zero;

            var text = DdUiKit.NativeText(root, "Text", new Vector2(8f, 0f), new Vector2(size.x - 16f, size.y),
                12, Comp(DdUiKit.NativePaletteLegacy.BodyText), TextAnchor.MiddleLeft, false);
            if (text != null)
            {
                text.text = "";
                text.enableAutoSizing = false;
                text.textWrappingMode = TextWrappingModes.NoWrap;
                text.overflowMode = TextOverflowModes.Ellipsis;
            }
            var placeholder = DdUiKit.NativeText(root, "Placeholder", new Vector2(8f, 0f), new Vector2(size.x - 16f, size.y),
                12, Comp(DdUiKit.NativePaletteLegacy.DimText), TextAnchor.MiddleLeft, false);
            if (placeholder != null)
            {
                placeholder.text = "搜索魂技名 / skill_id…";
                placeholder.enableAutoSizing = false;
                placeholder.textWrappingMode = TextWrappingModes.NoWrap;
                placeholder.overflowMode = TextOverflowModes.Ellipsis;
            }
            if (text == null || placeholder == null) return null;

            var field = root.gameObject.AddComponent<TMP_InputField>();
            field.textComponent = text;
            field.placeholder = placeholder;
            field.image = bg;
            field.characterLimit = 48;
            field.lineType = TMP_InputField.LineType.SingleLine;
            return field;
        }

        private void BuildWarnCanvas()
        {
            warnCanvasGo = new GameObject("DouluoDalu_GrowthRouteWarn");
            warnCanvasGo.transform.SetParent(transform, false);
            SetupCanvas(warnCanvasGo, SortFallbackWarn);
            DdUiKit.NewBackdrop(warnCanvasGo.transform, "WarnBackdrop", new Color(0f, 0f, 0f, 0.72f), true);
            warnPanel = DdUiKit.NewWoodCenteredPanel(warnCanvasGo.transform, "WarnPanel", new Vector2(WarnW, WarnH), 6f, 4f);
            // B10：弹窗 = 样图深棕卡 $card 底 + 金边 $cardBd（borderExtra = 0：Border 保持原尺寸 +2，FillWarnDialog 靠它同步加高）
            PaintPanelSkin(warnPanel, ColCard, ColCardBd, 6f, 0f);

            var tl = new Vector2(0f, 1f);
            var tr = new Vector2(1f, 1f);

            // 顶部黄横幅（深墨字；样图 $bannerY 底 + $bannerB 边）
            var bannerBg = DdUiKit.NewRect(warnPanel, "BannerBg", tl, tl, tl);
            bannerBg.anchoredPosition = new Vector2(14f, -14f);
            bannerBg.sizeDelta = new Vector2(WarnW - 28f, 44f);
            var bannerImg = bannerBg.gameObject.AddComponent<Image>();
            bannerImg.sprite = DdUiKit.RoundSprite(4f);
            bannerImg.type = Image.Type.Sliced;
            bannerImg.color = DdUiKit.K(ColWarnBanner);
            bannerImg.raycastTarget = false;
            DdUiKit.NewHollowImage(bannerBg, "BannerBorder", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(WarnW - 28f, 44f), ColWarnBannerBd, 4f, 2f, false);

            warnBannerText = DdUiKit.NewText(bannerBg, "BannerText", new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
                new Vector2(14f, 0f), new Vector2(WarnW - 56f, 40f), 15, ColInk, TextAnchor.MiddleLeft,
                HorizontalWrapMode.Overflow, VerticalWrapMode.Overflow, false);
            warnBannerText.text = "";

            warnOnlyHintText = DdUiKit.NewText(warnPanel, "OnlyHint", tl, tl, new Vector2(20f, -66f), new Vector2(520f, 18f), 11,
                ColTextWarm, TextAnchor.MiddleLeft,
                HorizontalWrapMode.Overflow, VerticalWrapMode.Overflow, false);
            warnOnlyHintText.text = GrowthRoutePreviewRules.OnlyHintNoteZh;

            warnNoteText = DdUiKit.NewText(warnPanel, "RightNote", tr, tr, new Vector2(-20f, -66f), new Vector2(360f, 18f), 11,
                ColTextWarm, TextAnchor.MiddleRight,
                HorizontalWrapMode.Overflow, VerticalWrapMode.Overflow, false);
            warnNoteText.text = "";

            warnTableHeaderText = DdUiKit.NewText(warnPanel, "TableHeader", tl, tl, new Vector2(20f, -92f), new Vector2(WarnW - 40f, 20f), 12,
                ColGold, TextAnchor.MiddleLeft,
                HorizontalWrapMode.Wrap, VerticalWrapMode.Overflow, false);
            warnTableHeaderText.text = "";

            // B10：表区底框（样图深棕底 (60,48,34) + 边 (110,92,64)；随行数撑高，见 FillWarnDialog）
            warnRowsBox = DdUiKit.NewRect(warnPanel, "RowsBox", tl, tl, tl);
            warnRowsBox.anchoredPosition = new Vector2(14f, WarnRowsTopY + 6f);
            warnRowsBox.sizeDelta = new Vector2(WarnW - 28f, GrowthRoutePreviewRules.MismatchRowsBaseHeight + 12f);
            warnRowsBoxImg = warnRowsBox.gameObject.AddComponent<Image>();
            warnRowsBoxImg.sprite = DdUiKit.RoundSprite(5f);
            warnRowsBoxImg.type = Image.Type.Sliced;
            warnRowsBoxImg.color = DdUiKit.K(ColTableBg);
            warnRowsBoxImg.raycastTarget = false;
            warnRowsBoxBorder = DdUiKit.NewHollowImage(warnPanel, "RowsBoxBorder", tl, tl, tl, new Vector2(14f, WarnRowsTopY + 6f),
                new Vector2(WarnW - 28f, GrowthRoutePreviewRules.MismatchRowsBaseHeight + 12f), ColTableBd, 5f, 1.5f, false).rectTransform;

            warnRowsRoot = DdUiKit.NewRect(warnPanel, "RowsRoot", tl, tl, tl);
            warnRowsRoot.anchoredPosition = new Vector2(20f, WarnRowsTopY);
            warnRowsRoot.sizeDelta = new Vector2(WarnW - 40f, GrowthRoutePreviewRules.MismatchRowsBaseHeight);

            warnFootnoteText = DdUiKit.NewText(warnPanel, "Footnote", tl, tl, new Vector2(20f, WarnFootnoteY), new Vector2(WarnW - 40f, 34f), 10,
                ColTextFootnote, TextAnchor.UpperLeft,
                HorizontalWrapMode.Wrap, VerticalWrapMode.Overflow, false);
            warnFootnoteText.text = "";

            warnLowToHighText = DdUiKit.NewText(warnPanel, "LowToHighHint", tl, tl, new Vector2(20f, WarnLowHintY), new Vector2(WarnW - 40f, 22f), 11,
                ColTextLowHint, TextAnchor.MiddleLeft,
                HorizontalWrapMode.Wrap, VerticalWrapMode.Overflow, false);
            warnLowToHighText.text = "";

            warnAfterText = DdUiKit.NewText(warnPanel, "AfterText", tl, tl, new Vector2(20f, WarnAfterY), new Vector2(WarnW - 40f, 22f), 11,
                ColTextWarm, TextAnchor.MiddleLeft,
                HorizontalWrapMode.Overflow, VerticalWrapMode.Overflow, false);
            warnAfterText.text = "";

            btnWarnCancel = DdUiKit.NewGlassButton(warnPanel, "BtnWarnCancel", tr, tr, tr, new Vector2(-280f, WarnButtonY), new Vector2(110f, 34f), GrowthRoutePreviewRules.CancelLabelZh, 14, true);
            btnWarnCancel.onClick.AddListener(OnWarnCancel);
            PaintGlassButton(btnWarnCancel, ColCancelBg, ColGoldDim, ColWhite, true);
            btnWarnConfirm = DdUiKit.NewGlassButton(warnPanel, "BtnWarnConfirm", tr, tr, tr, new Vector2(-140f, WarnButtonY), new Vector2(126f, 34f), GrowthRoutePreviewRules.ConfirmLabelZh, 14, true);
            btnWarnConfirm.onClick.AddListener(OnWarnConfirm);
            PaintGlassButton(btnWarnConfirm, ColTabOn, ColGold, ColWhite, true);
            warnCancelRect = btnWarnCancel.transform.parent as RectTransform;
            warnConfirmRect = btnWarnConfirm.transform.parent as RectTransform;

            warnCanvasGo.SetActive(false);
        }

        // ============================================================================================
        // 打开 / 关闭
        // ============================================================================================

        public void Toggle()
        {
            if (!built || canvasGo == null) return;
            if (shown) Hide();
            else Show();
        }

        public void Show()
        {
            if (!built || canvasGo == null) return;
            toast = "";
            shown = true;
            canvasGo.SetActive(true);
            EnsureEventSystem();
            RaiseSorting();
            UiModalStack.Open(ModalId, Hide);
            ClosePickerQuiet();
            CloseWarnQuiet();
            ReloadPoolSnapshot();
            ReloadDraft();
            nextRefreshAt = 0f;
            RefreshAll();
        }

        public void Hide()
        {
            ClosePickerQuiet();
            CloseWarnQuiet();
            ClosePresetPickerQuiet();
            shown = false;
            toast = "";
            if (built && canvasGo != null) canvasGo.SetActive(false);
            UiModalStack.Close(ModalId);
        }

        /// <summary>背包隐藏 / 退世界同契约：已开则关（内部走 Hide → UiModalStack.Close 出栈）。</summary>
        public static void HideIfOpen()
        {
            var inst = Instance;
            if (inst != null && inst.shown) inst.Hide();
        }

        void OnDestroy()
        {
            UiModalStack.Close(ModalId);
            if (Instance == this) Instance = null;
        }

        void Update()
        {
            if (!shown) return;

            var p = Player.m_localPlayer;
            bool dead = p == null;
            if (!dead) dead = p.IsDead();
            if (dead) { Hide(); return; }

            if (Time.realtimeSinceStartup < nextRefreshAt) return;
            nextRefreshAt = Time.realtimeSinceStartup + RefreshInterval;
            RefreshAll();
        }

        private void EnsureEventSystem()
        {
            var es = UnityEngine.EventSystems.EventSystem.current;
            if (es == null)
            {
                var go = new GameObject("DouluoDalu_EventSystem");
                go.AddComponent<UnityEngine.EventSystems.EventSystem>();
                go.AddComponent<UnityEngine.EventSystems.StandaloneInputModule>();
                UnityEngine.Object.DontDestroyOnLoad(go);
                return;
            }
            if (!es.isActiveAndEnabled) es.enabled = true;
            var modules = es.GetComponents<UnityEngine.EventSystems.BaseInputModule>();
            bool moduleOk = false;
            for (int i = 0; i < modules.Length; i++)
            {
                var m = modules[i];
                if (m == null) continue;
                if (!m.isActiveAndEnabled) m.enabled = true;
                if (m.isActiveAndEnabled) moduleOk = true;
            }
            if (!moduleOk && modules.Length == 0)
                es.gameObject.AddComponent<UnityEngine.EventSystems.StandaloneInputModule>();
        }

        private static int ReadInventorySortingOrder()
        {
            var gui = InventoryGui.instance;
            if (gui == null) return 0;
            var c = gui.GetComponentInParent<Canvas>();
            return c != null ? c.sortingOrder : 0;
        }

        private void RaiseSorting()
        {
            int inv = ReadInventorySortingOrder();
            ApplyOrder(canvasGo, PhantomChoiceSorting.Raise(inv, PhantomChoiceSorting.Margin, SortFallbackMain));
            ApplyOrder(pickerCanvasGo, PhantomChoiceSorting.Raise(inv, 80, SortFallbackPicker));
            ApplyOrder(warnCanvasGo, PhantomChoiceSorting.Raise(inv, 90, SortFallbackWarn));
        }

        private static void ApplyOrder(GameObject go, int order)
        {
            if (go == null) return;
            var c = go.GetComponent<Canvas>();
            if (c != null && c.sortingOrder != order) c.sortingOrder = order;
        }

        // ============================================================================================
        // Esc 预处理器（由 SkillForgePanel.ConsumeDropdownEscape 尾链调用；返回 true = 已消费本帧 Esc）
        // ============================================================================================

        public static bool ConsumeEscPreHandler()
        {
            var inst = Instance;
            if (inst == null || !inst.shown) return false;
            // B5 · M3：层序 年份弹窗 → 预设选择浮层 → 选技层（最内层先收）
            if (inst.warnOpen) { inst.OnWarnCancel(); return true; }
            if (inst.presetPickOpen) { inst.ClosePresetPicker(); return true; }
            if (inst.pickerOpen) { inst.ClosePicker(); return true; }
            return false;
        }

        // ============================================================================================
        // 数据快照（只读）
        // ============================================================================================

        private static SoulState CurrentSoul()
        {
            var player = Player.m_localPlayer;
            if (player == null) return SoulState.Local;
            return SoulState.Ensure(player);
        }

        private static string WuhunIdOf(SoulState soul)
        {
            return soul != null ? (soul.SoulId ?? "") : "";
        }

        private void ReloadPoolSnapshot()
        {
            poolView.Clear();
            poolWuhunId = WuhunIdOf(CurrentSoul());
            if (poolWuhunId.Length == 0) return;
            List<SkillSystem.GrantPoolViewEntry> view;
            if (SkillSystem.GrantPoolViewOf(poolWuhunId, out view) && view != null)
            {
                for (int i = 0; i < view.Count; i++)
                {
                    if (view[i] != null) poolView.Add(view[i]);
                }
            }
        }

        private void ReloadDraft()
        {
            SoulState soul = CurrentSoul();
            draftWuhunId = WuhunIdOf(soul);
            draftSlots = GrowthRouteRules.CreateEmptySlotArray();
            draftDirty = false;
            if (soul == null || !soul.IsAwakened) return;
            GrowthRouteState route = GrowthRouteRuntime.CurrentRoute(soul);
            if (route == null) return;
            for (int slot = 1; slot <= GrowthRouteRules.SlotCount; slot++)
                draftSlots[slot] = GrowthRouteRules.GetSlot(route.Slots, slot);
        }

        private GrowthRouteState DraftRouteState()
        {
            var state = new GrowthRouteState { WuhunId = draftWuhunId ?? "" };
            for (int slot = 1; slot <= GrowthRouteRules.SlotCount; slot++)
                GrowthRouteRules.SetSlot(state.Slots, slot, GrowthRouteRules.GetSlot(draftSlots, slot));
            return state;
        }

        private static List<GrowthRouteLearnedRef> BuildLearnedRefs(List<SkillRefRecord> learned)
        {
            var list = new List<GrowthRouteLearnedRef>();
            if (learned == null) return list;
            for (int i = 0; i < learned.Count; i++)
            {
                SkillRefRecord r = learned[i];
                if (r == null) continue;
                list.Add(new GrowthRouteLearnedRef
                {
                    SkillId = r.SkillId ?? "",
                    Name = r.Name ?? "",
                    AliasName = "",
                    Slot = r.Slot
                });
            }
            return list;
        }

        private static SkillRefRecord FindLearnedAtSlot(List<SkillRefRecord> learned, int slot)
        {
            if (learned == null) return null;
            for (int i = 0; i < learned.Count; i++)
            {
                if (learned[i] != null && learned[i].Slot == slot) return learned[i];
            }
            return null;
        }

        private static int RingYearAtSlot(SoulState soul, int slot, int fallback)
        {
            if (soul != null && soul.Rings != null)
            {
                for (int i = 0; i < soul.Rings.Count; i++)
                {
                    AbsorbedRingRecord ring = soul.Rings[i];
                    if (ring != null && ring.Slot == slot) return ring.Year;
                }
                if (slot >= 1 && slot <= soul.Rings.Count && soul.Rings[slot - 1] != null)
                    return soul.Rings[slot - 1].Year;
            }
            return fallback;
        }

        private static int RawCap(int slot)
        {
            return SkillForgeIntegralRules.SlotCap(slot);
        }

        private static int BonusCap(SoulState soul, int slot)
        {
            int raw = RawCap(slot);
            if (soul == null) return raw;
            float v = soul.AbsorbCapWithBonusForSlot(slot);
            if (float.IsNaN(v) || float.IsInfinity(v) || v < 0f) return raw;
            return (int)v;
        }

        private SkillSystem.GrantPoolViewEntry FindPoolView(string skillId)
        {
            if (string.IsNullOrEmpty(skillId)) return null;
            for (int i = 0; i < poolView.Count; i++)
            {
                if (poolView[i] != null && string.Equals(poolView[i].SkillId, skillId, StringComparison.Ordinal))
                    return poolView[i];
            }
            return null;
        }

        private static string TypeZh(string type)
        {
            if (string.Equals(type, "active", StringComparison.Ordinal)) return "主动";
            if (string.Equals(type, "passive", StringComparison.Ordinal)) return "被动";
            if (string.Equals(type, "truebody", StringComparison.Ordinal)) return "真身";
            return "";
        }

        private static string SkillDisplayNameOf(SkillRefRecord r)
        {
            if (r == null) return "";
            string prefix = r.Prefix ?? "";
            string name = r.Name ?? "";
            return prefix.Length > 0 ? prefix + name : name;
        }

        // ---------------- 富文本转换（Core runs → <color> 标签；绿色只染数字由 Core 保证） ----------------

        private static string RichColor(string text, string hex)
        {
            if (string.IsNullOrEmpty(text)) return "";
            return "<color=" + hex + ">" + text + "</color>";
        }

        private static string StyleHex(GrowthTextStyle style, bool lightBg)
        {
            switch (style)
            {
                // B10：绿数字分两档——深底用 $greenDk(#7ED88C)，浅底（空槽 $slotBg）用样图 $greenLt(#0A4820)
                case GrowthTextStyle.YearNumberGreen: return lightBg ? HexGreenLt : HexGreen;
                case GrowthTextStyle.Up: return HexUp;
                case GrowthTextStyle.Down: return HexDown;
                case GrowthTextStyle.WarnOrange: return HexWarnOrange;
                case GrowthTextStyle.InfoBlue: return HexInfoBlue;
                case GrowthTextStyle.HintYellow: return HexHintYellow;
                default: return null;
            }
        }

        // B10：lightBg = true ⇒ 绿数字切浅底深绿档；普通字不带色（继承 Text.color，调用方按行底设）
        private static string RunsToRich(IReadOnlyList<GrowthTextRun> runs, bool lightBg = false)
        {
            if (runs == null || runs.Count == 0) return "";
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < runs.Count; i++)
            {
                GrowthTextRun run = runs[i];
                string hex = StyleHex(run.Style, lightBg);
                if (hex == null) sb.Append(run.Text);
                else sb.Append(RichColor(run.Text, hex));
            }
            return sb.ToString();
        }

        private static string AppendSegment(string existing, string extra)
        {
            if (string.IsNullOrEmpty(extra)) return existing ?? "";
            if (string.IsNullOrEmpty(existing)) return extra;
            return existing + "   " + extra;
        }

        // ============================================================================================
        // 刷新（纯读 + 只改草稿）
        // ============================================================================================

        private void RefreshAll()
        {
            if (!built) return;

            SoulState soul = CurrentSoul();
            string wuhunId = WuhunIdOf(soul);
            if (!string.Equals(wuhunId, draftWuhunId, StringComparison.Ordinal))
            {
                ReloadPoolSnapshot();
                ReloadDraft();
            }
            if (!string.Equals(wuhunId, poolWuhunId, StringComparison.Ordinal) && wuhunId.Length > 0)
            {
                ReloadPoolSnapshot();
            }

            bool awakened = soul != null && soul.IsAwakened;
            readOnly = soul == null || soul.IsReadOnly || WorldProfileRuntime.IsReadOnly;

            titleText.text = TitleText;
            wuhunChipText.text = awakened
                ? "当前武魂：" + soul.SoulName + "（" + soul.SoulId + "）"
                : "当前武魂：未觉醒";

            if (readOnly)
            {
                string hint = WorldProfileRuntime.ReadOnlyHintZh;
                hintText.text = string.IsNullOrEmpty(hint) ? "只读：当前不可修改成长路线" : hint;
            }
            else if (!awakened)
            {
                hintText.text = "尚未觉醒武魂 —— 觉醒后才能安排成长路线";
            }
            else
            {
                hintText.text = HintLeftText;
            }

            bool toastAlive = toast.Length > 0 && Time.realtimeSinceStartup < toastUntil;
            if (!toastAlive) toast = "";
            toastText.text = toast;
            if (toastBg != null) toastBg.gameObject.SetActive(toastAlive);
            // B5 · m4：toast 胶囊与右上「路线随世界存档保存」小字区间重叠 82px ⇒ toast 期间隐藏右侧小字（互斥）
            if (persistNoteText != null) persistNoteText.gameObject.SetActive(!toastAlive);

            btnSave.interactable = !readOnly && awakened && draftDirty;
            btnSavePreset.interactable = !readOnly && awakened;
            btnClose.interactable = true;

            UpdateRows(soul, awakened);
            RefreshPresetBar(soul, awakened);

            if (pickerOpen) RefreshPickerHeader();
            if (presetPickOpen) RefreshPresetPicker();
        }

        private void SetToast(string text)
        {
            toast = text ?? "";
            toastUntil = Time.realtimeSinceStartup + ToastSeconds;
            if (toastText != null) toastText.text = toast;
            if (toastBg != null) toastBg.gameObject.SetActive(toast.Length > 0);
            if (persistNoteText != null) persistNoteText.gameObject.SetActive(string.IsNullOrEmpty(toast));
        }

        private void UpdateRows(SoulState soul, bool awakened)
        {
            List<SkillRefRecord> learned = soul != null && !string.IsNullOrEmpty(soul.LearnedSkills)
                ? SkillSystem.ParseSkillRefs(soul.LearnedSkills)
                : new List<SkillRefRecord>();
            List<GrowthRouteLearnedRef> learnedRefs = BuildLearnedRefs(learned);
            GrowthRouteState route = DraftRouteState();
            var poolEntries = new List<SkillGrantEntry>();
            for (int i = 0; i < poolView.Count; i++)
            {
                if (poolView[i] != null && poolView[i].Entry != null) poolEntries.Add(poolView[i].Entry);
            }

            activeClearButtons.Clear();
            for (int i = 0; i < rows.Count; i++)
            {
                SlotRow row = rows[i];
                int slot = row.Slot;

                // 第 7 槽：永锁武魂真身（不参与路线）
                if (slot == GrowthRouteRules.TrueBodySlot)
                {
                    ApplyRowLocked(row);
                    DdUiKit.SetGlassButtonShown(row.ClearBtn, false);
                    continue;
                }

                SkillRefRecord acq = FindLearnedAtSlot(learned, slot);
                if (acq != null)
                {
                    ApplyRowAcquired(row, soul, acq);
                    DdUiKit.SetGlassButtonShown(row.ClearBtn, false);
                    continue;
                }

                string sid = GrowthRouteRules.GetSlot(draftSlots, slot);
                if (string.IsNullOrEmpty(sid))
                {
                    ApplyRowEmpty(row, soul, slot, awakened);
                    DdUiKit.SetGlassButtonShown(row.ClearBtn, false);
                    continue;
                }

                int targetBonus = BonusCap(soul, slot);
                ApplyRowArranged(row, soul, slot, sid, targetBonus, route, poolEntries, learnedRefs, awakened);
                bool showClear = !readOnly;
                DdUiKit.SetGlassButtonShown(row.ClearBtn, showClear);
                row.ClearBtn.interactable = showClear;
                if (showClear) activeClearButtons.Add(row.ClearBtn);
            }
        }

        private void ApplyRowLocked(SlotRow row)
        {
            // B10：锁定行（样图：深棕 (60,49,35) 底 + $woodDk 边；徽章/名/上限行 $goldDim，落在深底上都是亮色）
            row.Bg.color = DdUiKit.K(ColCardLocked);
            row.Border.color = DdUiKit.K(ColWoodDk);
            row.BadgeBg.color = DdUiKit.K(ColBadLockedBg);
            row.BadgeText.color = DdUiKit.K(ColLockedText);
            row.SlotLabel.color = DdUiKit.K(ColLockedText);
            row.NameText.text = TrueBodyNameText;
            row.NameText.color = DdUiKit.K(ColLockedText);
            row.TypeText.text = TrueBodyTagText;
            row.TypeText.color = DdUiKit.K(ColGold);
            row.ChipText.text = "";
            row.Line2.text = TrueBodyLockLineText;
            row.Line2.color = DdUiKit.K(ColLockedText);
            row.Line3.text = "";
            SetButtonLabel(row.PickBtn, LockedPillText);
            PaintGlassButton(row.PickBtn, ColChipBg, ColWoodDk, ColGoldDim, false, true);
            row.PickBtn.interactable = false;
        }

        private void ApplyRowAcquired(SlotRow row, SoulState soul, SkillRefRecord acq)
        {
            int year = RingYearAtSlot(soul, row.Slot, acq.RingYear);
            // B10：已获得行（样图：$card 底 + 金边 $cardBd + 金底墨字徽章 + 金字；右侧胶囊金底墨字）
            row.Bg.color = DdUiKit.K(ColCardAcquired);
            row.Border.color = DdUiKit.K(ColCardBd);
            row.BadgeBg.color = DdUiKit.K(ColGold);
            row.BadgeText.color = DdUiKit.K(ColInk);
            row.SlotLabel.color = DdUiKit.K(ColGold);
            row.NameText.text = SkillDisplayNameOf(acq);
            row.NameText.color = DdUiKit.K(ColGold);
            row.TypeText.text = TypeZh(acq.Type);
            row.TypeText.color = DdUiKit.K(ColGold);
            row.ChipText.text = "";
            // v4：已获得行不显示上限/体质句；年份数字不染绿
            row.Line2.text = "已获得 · 实际环年 " + year.ToString(CultureInfo.InvariantCulture) + " 年";
            row.Line2.color = DdUiKit.K(ColSubWarm);
            row.Line3.text = "";
            SetButtonLabel(row.PickBtn, AcquiredPillText);
            PaintGlassButton(row.PickBtn, ColGold, ColCardBd, ColInk, true, true);
            row.PickBtn.interactable = false;
        }

        private void ApplyRowEmpty(SlotRow row, SoulState soul, int slot, bool awakened)
        {
            // B10：空槽行（样图：浅棕凹槽 $slotBg 底 + $woodDk 边 + 深墨字；绿数字走浅底档深绿 #0A4820）
            row.Bg.color = DdUiKit.K(ColCardEmpty);
            row.Border.color = DdUiKit.K(ColWoodDk);
            row.BadgeBg.color = DdUiKit.K(ColBadEmptyBg);
            row.BadgeText.color = DdUiKit.K(ColInk);
            row.SlotLabel.color = DdUiKit.K(ColInk);
            row.NameText.text = EmptySlotNameText;
            row.NameText.color = DdUiKit.K(ColInk);
            row.TypeText.text = "";
            row.ChipText.text = "";
            int raw = RawCap(slot);
            int bonus = BonusCap(soul, slot);
            row.Line2.text = RunsToRich(GrowthRoutePreviewRules.BuildCapLineRuns(raw, bonus), true);
            row.Line2.color = DdUiKit.K(ColInk);
            row.Line3.text = "";
            SetButtonLabel(row.PickBtn, PickerBtnPickText);
            PaintGlassButton(row.PickBtn, ColPickBtnBg, ColPickBtnBd, ColInk, true);
            row.PickBtn.interactable = !readOnly && awakened;
        }

        private void ApplyRowArranged(SlotRow row, SoulState soul, int slot, string skillId, int targetBonus,
            GrowthRouteState route, List<SkillGrantEntry> poolEntries, List<GrowthRouteLearnedRef> learnedRefs, bool awakened)
        {
            SkillSystem.GrantPoolViewEntry view = FindPoolView(skillId);
            // B10：已安排行（样图：$planBg(88,70,48) 底 + $goldDim 边；徽章深棕底金字；名 $white；上限行 $subWarm + 深底绿 $greenDk）
            row.Bg.color = DdUiKit.K(ColPlanBg);
            row.Border.color = DdUiKit.K(ColGoldDim);
            row.BadgeBg.color = DdUiKit.K(ColBtnDarkBg);
            row.BadgeText.color = DdUiKit.K(ColGold);
            row.SlotLabel.color = DdUiKit.K(ColWhite);

            int raw = RawCap(slot);
            if (view == null)
            {
                // 定义缺失（SkillNotFound）：路线残留旧条目
                row.NameText.text = skillId;
                row.NameText.color = DdUiKit.K(Comp(DdUiKit.NativePaletteLegacy.WarnText));
                row.TypeText.text = "";
                row.TypeText.color = DdUiKit.K(ColGold);
                row.ChipText.text = "";
                row.Line2.text = RichColor("定义已不存在", HexDown);
                row.Line2.color = DdUiKit.K(ColSubWarm);
                row.Line3.text = "";
            }
            else
            {
                int presetSlot = SkillForgeDesignYearRules.ClampSlot(view.Slot);
                int presetBonus = BonusCap(soul, presetSlot);
                SkillDefV3 def = view.Def;
                row.NameText.text = string.IsNullOrEmpty(view.Name) ? view.SkillId : view.Name;
                row.NameText.color = DdUiKit.K(ColWhite);
                row.TypeText.text = TypeZh(view.Type);
                row.TypeText.color = DdUiKit.K(ColGold);
                row.ChipText.color = DdUiKit.K(ColGold);
                // v4：chip 的年份取「预设档位体质后上限年」
                row.ChipText.text = "预设 第" + presetSlot.ToString(CultureInfo.InvariantCulture) + "档 · "
                    + GrowthRoutePreviewRules.FormatYear(presetBonus);
                row.Line2.text = RunsToRich(GrowthRoutePreviewRules.BuildCapLineRuns(raw, targetBonus));
                row.Line2.color = DdUiKit.K(ColSubWarm);

                IReadOnlyList<GrowthTextRun> advice = def != null
                    ? GrowthRoutePreviewRules.BuildSlotAdviceRunsForSkill(def, slot, presetBonus, targetBonus,
                        SkillSystem.SkillQualityStepPct, SkillSystem.SkillQualityCapPct, SkillSystem.SkillQualityYearEnabled)
                    : new GrowthTextRun[0];
                string line3 = RunsToRich(advice);
                if (view.Entry != null)
                {
                    GrowthRouteVariantHint vh = GrowthRoutePickRules.VariantSiblingHint(
                        view.Entry, slot, route, poolEntries, learnedRefs);
                    if (vh.HasSibling)
                        line3 = AppendSegment(line3, RichColor(vh.HintZh, HexHintYellow));
                }
                // 反向灰字：原必定技被路线覆盖（spec §5.1 末段）
                for (int i = 0; i < poolEntries.Count; i++)
                {
                    SkillGrantEntry pe = poolEntries[i];
                    if (pe == null || pe.FixedRing != slot) continue;
                    if (string.Equals(pe.SkillId ?? "", skillId, StringComparison.Ordinal)) continue;
                    string fixedName = string.IsNullOrEmpty(pe.Name) ? pe.SkillId : pe.Name;
                    line3 = AppendSegment(line3, GrowthRouteForgeRules.CoveredFixedHintZh(fixedName));
                    break;
                }
                row.Line3.text = line3;
            }

            SetButtonLabel(row.PickBtn, PickerBtnChangeText);
            PaintGlassButton(row.PickBtn, ColChipBg, ColGoldDim, ColGold, true);
            row.PickBtn.interactable = !readOnly && awakened;
        }

        /// <summary>
        /// B6 · N2：玻璃按钮（NewGlassButton）把 Button 挂在 Bg 上、Label 是 Bg 的兄弟 ⇒ 旧写法
        /// GetComponentInChildren&lt;TMP_Text&gt;() 恒 null（所有按钮文案更新静默失效）。统一走 DdUiKit 单源。
        /// </summary>
        private static void SetButtonLabel(Button btn, string text)
        {
            if (btn == null) return;
            DdUiKit.SetGlassButtonLabel(btn, text);
        }

        private string presetSignature = "";

        private void RefreshPresetBar(SoulState soul, bool awakened)
        {
            // 签名缓存：预设集合/所属武魂/可用门/当前预设未变 ⇒ 不重建按钮（防 0.25s 节流刷新每拍销毁重建）
            string sig = "";
            bool any = false;
            int currentPreset = soul != null ? GrowthRouteRuntime.CurrentPresetIndex(soul) : 0;
            if (soul != null && soul.IsAwakened)
            {
                for (int index = 1; index <= GrowthRouteRules.MaxPresets; index++)
                {
                    GrowthRoutePreset preset = GrowthRouteRuntime.PresetAt(soul, index);
                    if (GrowthRouteRules.IsEmptyPreset(preset)) continue;
                    any = true;
                    sig += index.ToString(CultureInfo.InvariantCulture) + ":" + (preset.WuhunId ?? "") + ";";
                }
            }
            sig += "|ro=" + (readOnly ? "1" : "0") + "|aw=" + (awakened ? "1" : "0")
                + "|cur=" + currentPreset.ToString(CultureInfo.InvariantCulture);
            if (string.Equals(sig, presetSignature, StringComparison.Ordinal))
            {
                if (presetBarRoot != null) presetBarRoot.gameObject.SetActive(any);
                return;
            }
            presetSignature = sig;

            for (int i = 0; i < activePresetButtons.Count; i++)
            {
                if (activePresetButtons[i] != null) Destroy(activePresetButtons[i].gameObject);
            }
            activePresetButtons.Clear();

            if (soul != null && soul.IsAwakened)
            {
                // B12：预设条右对齐贴右下——把盒子宽度缩到内容宽（右锚不变），内容在盒内左对齐 ⇒ 整体右对齐。
                // 内容 = "预设:" 标签(64) + 数字钮(首钮 x=68、每钮 26 宽 + 30 间距) ⇒ 右缘 = 68 + (count-1)*30 + 26。
                int count = 0;
                for (int index = 1; index <= GrowthRouteRules.MaxPresets; index++)
                {
                    GrowthRoutePreset preset = GrowthRouteRuntime.PresetAt(soul, index);
                    if (GrowthRouteRules.IsEmptyPreset(preset)) continue;
                    count++;
                }
                if (presetBarRoot != null)
                    presetBarRoot.sizeDelta = new Vector2(96f + (float)(count - 1) * 32f, 24f);

                float x = 68f;
                for (int index = 1; index <= GrowthRouteRules.MaxPresets; index++)
                {
                    GrowthRoutePreset preset = GrowthRouteRuntime.PresetAt(soul, index);
                    if (GrowthRouteRules.IsEmptyPreset(preset)) continue;
                    int captured = index;
                    Button b = DdUiKit.NewGlassButton(presetBarRoot, "Preset" + index,
                        new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
                        new Vector2(x, 0f), new Vector2(28f, 24f), index.ToString(CultureInfo.InvariantCulture), 12, false);
                    x += 32f;
                    if (b == null) continue;
                    // B13 · 2026-12-23（尘端内反馈「预设数字不好点」）：预设号改成小卡片（有底/边框、像小按钮，可点范围
                    // 28×24+，hover 由 ColorBlock 提亮、当前档暗橙加粗 + 金边）。旧实现透明底 + 下划线纯文字难点。
                    PaintGlassButton(b, ColPickBtnBg, ColPickBtnBd, ColInk);
                    TMP_Text presetIdleLabel = DdUiKit.GlassButtonLabel(b);
                    if (presetIdleLabel != null)
                    {
                        presetIdleLabel.richText = true;
                        presetIdleLabel.text = index.ToString(CultureInfo.InvariantCulture);
                    }
                    // B7 · T2（2026-12-23）：当前生效的预设号 = 暗橙加粗（样图 v4 注释）；label 单源走 DdUiKit.GlassButtonLabel
                    if (index == currentPreset)
                    {
                        TMP_Text presetLabel = DdUiKit.GlassButtonLabel(b);
                        if (presetLabel != null)
                        {
                            presetLabel.color = DdUiKit.K(ColPresetCurrent);
                            presetLabel.fontStyle = FontStyles.Bold;
                        }
                        // 当前预设卡金边（底不变、边换金）
                        Transform root = b.transform.parent;
                        if (root != null)
                        {
                            Transform borderTr = root.Find("Border");
                            if (borderTr != null)
                            {
                                Image bimg = borderTr.GetComponent<Image>();
                                if (bimg != null) bimg.color = DdUiKit.K(ColCardBd);
                            }
                        }
                    }
                    b.onClick.AddListener(delegate { OnPresetClicked(captured); });
                    bool usable = !readOnly && awakened
                        && string.Equals(preset.WuhunId ?? "", soul.SoulId ?? "", StringComparison.Ordinal);
                    b.interactable = usable;
                    activePresetButtons.Add(b);
                }
            }
            if (presetBarRoot != null) presetBarRoot.gameObject.SetActive(any);
        }

        // ============================================================================================
        // 主面板交互（写草稿 / 保存 / 预设）
        // ============================================================================================

        private void OnPickClicked(int slot)
        {
            if (slot == GrowthRouteRules.TrueBodySlot) return;
            if (readOnly) return;
            SoulState soul = CurrentSoul();
            if (soul == null || !soul.IsAwakened)
            {
                SetToast("尚未觉醒武魂");
                RefreshAll();
                return;
            }
            OpenPicker(slot);
        }

        private void OnClearClicked(int slot)
        {
            if (readOnly) return;
            if (!GrowthRouteRules.IsRouteSlot(slot)) return;
            SoulState soul = CurrentSoul();
            if (soul != null && FindLearnedAtSlot(SkillSystem.ParseSkillRefs(soul.LearnedSkills ?? ""), slot) != null) return;
            GrowthRouteRules.SetSlot(draftSlots, slot, "");
            draftDirty = true;
            SetToast("已清空第" + slot.ToString(CultureInfo.InvariantCulture) + "魂技的安排（点「保存」生效）");
            RefreshAll();
        }

        private void OnSaveClick()
        {
            if (readOnly) { SetToast(ReadOnlyHint()); return; }
            SoulState soul = CurrentSoul();
            if (soul == null) { SetToast("不在世界中，无法保存"); return; }
            string message;
            if (GrowthRouteRuntime.TrySaveRoute(soul, draftSlots, out message))
            {
                draftDirty = false;
                ReloadDraft();
                SetToast(SaveToastText);
            }
            else
            {
                SetToast(string.IsNullOrEmpty(message) ? "保存失败" : message);
            }
            RefreshAll();
        }

        private void OnSavePresetClick()
        {
            if (readOnly) { SetToast(ReadOnlyHint()); return; }
            SoulState soul = CurrentSoul();
            if (soul == null) { SetToast("不在世界中，无法保存预设"); return; }
            if (!soul.IsAwakened) { SetToast("尚未觉醒武魂"); return; }
            // B5 · M3/m5（2026-12-23）：不再自动选第一个空位、不再 6 位满时静默覆盖预设 1，也不再把脏草稿顺手提交成当前路线。
            // 改为弹 1..6 选择浮层（显示各格所属武魂；占用格需再点一次确认覆盖；每格带「清除」删预设）。
            OpenPresetPicker();
        }

        // ---------------- B5 · M3：保存到预设选择浮层（1..6，含覆盖确认 + 清除） ----------------

        private void BuildPresetPicker()
        {
            var backdrop = DdUiKit.NewRect(panel, "PresetPickBackdrop", Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f));
            backdrop.offsetMin = Vector2.zero;
            backdrop.offsetMax = Vector2.zero;
            var backdropImg = backdrop.gameObject.AddComponent<Image>();
            backdropImg.color = new Color(0f, 0f, 0f, 0.55f);
            backdropImg.raycastTarget = true;
            presetPickRoot = backdrop;

            var box = DdUiKit.NewRect(backdrop, "Box", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f));
            box.anchoredPosition = Vector2.zero;
            box.sizeDelta = new Vector2(PresetPickW, PresetPickH);
            var boxImg = box.gameObject.AddComponent<Image>();
            boxImg.sprite = DdUiKit.RoundSprite(4f);
            boxImg.type = Image.Type.Sliced;
            boxImg.color = DdUiKit.K(ColCard);
            boxImg.raycastTarget = true;
            // B10：浮层金边（样图深棕卡 + 金边 $cardBd）
            DdUiKit.NewHollowImage(box, "BoxBorder", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(PresetPickW, PresetPickH), ColCardBd, 4f, 2f, false);

            var tl = new Vector2(0f, 1f);
            Text title = DdUiKit.NewText(box, "Title", tl, tl, new Vector2(16f, -12f), new Vector2(PresetPickW - 32f, 24f), 15,
                ColGold, TextAnchor.MiddleLeft,
                HorizontalWrapMode.Overflow, VerticalWrapMode.Overflow, false);
            title.text = PresetPickTitleText;

            presetPickStatusText = DdUiKit.NewText(box, "Hint", tl, tl, new Vector2(16f, -40f), new Vector2(PresetPickW - 32f, 18f), 11,
                ColSubWarm, TextAnchor.MiddleLeft,
                HorizontalWrapMode.Wrap, VerticalWrapMode.Overflow, false);
            presetPickStatusText.text = PresetPickHintText;

            for (int i = 1; i <= GrowthRouteRules.MaxPresets; i++)
            {
                int captured = i;
                float y = -68f - (i - 1) * 44f;
                Button row = DdUiKit.NewGlassButton(box, "PresetRow" + i, tl, tl, tl,
                    new Vector2(16f, y), new Vector2(PresetPickW - 100f, 36f), "", 13, false);
                if (row != null)
                {
                    row.onClick.AddListener(delegate { OnPresetPickRowClicked(captured); });
                    PaintGlassButton(row, ColBtnDarkBg, ColGoldDim, ColWhite);
                    presetPickRows[i] = row;
                }
                Button clear = DdUiKit.NewGlassButton(box, "PresetClear" + i, tl, tl, tl,
                    new Vector2(PresetPickW - 72f, y), new Vector2(48f, 36f), PresetClearLabel, 12, false);
                if (clear != null)
                {
                    clear.onClick.AddListener(delegate { OnPresetPickClearClicked(captured); });
                    PaintGlassButton(clear, ColChipBg, ColClearBd, ColBadCol);
                    presetPickClearButtons[i] = clear;
                }
            }

            Button cancel = DdUiKit.NewGlassButton(box, "PresetPickCancel", new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(1f, 0f),
                new Vector2(-16f, 12f), new Vector2(96f, 30f), PickerCancelText, 13, false);
            if (cancel != null)
            {
                cancel.onClick.AddListener(ClosePresetPicker);
                PaintGlassButton(cancel, ColEmptyRowBg, ColWoodDk, ColInk, true);
            }
            presetPickCancelButton = cancel;

            presetPickRoot.gameObject.SetActive(false);
        }

        private void OpenPresetPicker()
        {
            if (presetPickRoot == null) return;
            presetPickConfirmIndex = 0;
            presetPickOpen = true;
            presetPickRoot.gameObject.SetActive(true);
            presetPickRoot.SetAsLastSibling();
            RefreshPresetPicker();
        }

        private void ClosePresetPicker()
        {
            ClosePresetPickerQuiet();
            RefreshAll();
        }

        private void ClosePresetPickerQuiet()
        {
            presetPickOpen = false;
            presetPickConfirmIndex = 0;
            if (presetPickRoot != null) presetPickRoot.gameObject.SetActive(false);
        }

        private static string PresetWuhunText(SoulState soul, string wuhunId)
        {
            string id = wuhunId ?? "";
            if (soul != null && string.Equals(id, soul.SoulId ?? "", StringComparison.Ordinal))
                return (soul.SoulName ?? "") + "（" + id + "）";
            return id + " · 非当前武魂";
        }

        private void RefreshPresetPicker()
        {
            if (presetPickRoot == null) return;
            SoulState soul = CurrentSoul();
            for (int i = 1; i <= GrowthRouteRules.MaxPresets; i++)
            {
                Button row = presetPickRows[i];
                Button clear = presetPickClearButtons[i];
                GrowthRoutePreset preset = soul != null ? GrowthRouteRuntime.PresetAt(soul, i) : new GrowthRoutePreset();
                bool occupied = !GrowthRouteRules.IsEmptyPreset(preset);
                string index = i.ToString(CultureInfo.InvariantCulture);
                string label;
                if (!occupied)
                {
                    label = "预设 " + index + " · 空位（点击存入）";
                }
                else
                {
                    label = "预设 " + index + " · " + PresetWuhunText(soul, preset.WuhunId) + " · "
                        + GrowthRouteRules.CountAssigned(preset.Slots).ToString(CultureInfo.InvariantCulture) + " 个技能";
                    label = presetPickConfirmIndex == i
                        ? "⚠ " + label + " —— 再点一次确认覆盖（原预设将被替换）"
                        : label + "（点击覆盖）";
                }
                if (row != null)
                {
                    SetButtonLabel(row, label);
                    row.interactable = !readOnly;
                }
                if (clear != null)
                {
                    bool show = occupied && !readOnly;
                    DdUiKit.SetGlassButtonShown(clear, show);
                    clear.interactable = show;
                }
            }
        }

        private void OnPresetPickRowClicked(int index)
        {
            if (readOnly) { SetToast(ReadOnlyHint()); return; }
            SoulState soul = CurrentSoul();
            if (soul == null) { SetToast("不在世界中，无法保存预设"); return; }
            if (!soul.IsAwakened) { SetToast("尚未觉醒武魂"); RefreshPresetPicker(); return; }
            GrowthRoutePreset preset = GrowthRouteRuntime.PresetAt(soul, index);
            bool occupied = !GrowthRouteRules.IsEmptyPreset(preset);
            if (occupied && presetPickConfirmIndex != index)
            {
                // 覆盖确认：占用的位置必须再点一次（不再静默覆盖预设 1）
                presetPickConfirmIndex = index;
                RefreshPresetPicker();
                return;
            }
            string message;
            if (GrowthRouteRuntime.TrySaveSlotsAsPreset(soul, index, draftSlots, out message))
            {
                ClosePresetPickerQuiet();
                SetToast((occupied ? "✓ 已覆盖预设 " : "✓ 已保存到预设 ") + index.ToString(CultureInfo.InvariantCulture));
            }
            else
            {
                SetToast(string.IsNullOrEmpty(message) ? "保存预设失败" : message);
            }
            RefreshAll();
        }

        private void OnPresetPickClearClicked(int index)
        {
            if (readOnly) { SetToast(ReadOnlyHint()); return; }
            SoulState soul = CurrentSoul();
            if (soul == null) { SetToast("不在世界中"); return; }
            string message;
            if (GrowthRouteRuntime.TryClearPreset(soul, index, out message))
            {
                if (presetPickConfirmIndex == index) presetPickConfirmIndex = 0;
                SetToast("✓ 已清除预设 " + index.ToString(CultureInfo.InvariantCulture));
                RefreshPresetPicker();
            }
            else
            {
                SetToast(string.IsNullOrEmpty(message) ? "清除预设失败" : message);
            }
            RefreshAll();
        }

        private void OnPresetClicked(int index)
        {
            if (readOnly) { SetToast(ReadOnlyHint()); return; }
            SoulState soul = CurrentSoul();
            if (soul == null) { SetToast("不在世界中"); return; }
            string message;
            if (GrowthRouteRuntime.TryApplyPreset(soul, index, out message))
            {
                ReloadDraft();
                SetToast("✓ 已载入预设 " + index.ToString(CultureInfo.InvariantCulture));
            }
            else
            {
                SetToast(string.IsNullOrEmpty(message) ? "载入预设失败" : message);
            }
            RefreshAll();
        }

        private static string ReadOnlyHint()
        {
            string hint = WorldProfileRuntime.ReadOnlyHintZh;
            return string.IsNullOrEmpty(hint) ? "只读：当前不可修改成长路线" : hint;
        }

        // ============================================================================================
        // 选技层（子画布 growth.picker）
        // ============================================================================================

        private void OpenPicker(int slot)
        {
            if (pickerCanvasGo == null) return;
            pickerSlot = slot;
            pickerTabCustom = false;
            pickerOnlyPickable = true;   // 默认开（v4）
            pickerFilter = 0;
            pickerSearch = "";
            if (pickerSearchField != null) pickerSearchField.text = "";
            string cur = GrowthRouteRules.GetSlot(draftSlots, slot);
            pickerSelectedId = cur ?? "";
            for (int k = 1; k <= GrowthRouteRules.SlotCount; k++)
                pickerTierExpanded[k] = GrowthRoutePickRules.DefaultExpanded(k, slot);

            pickerOpen = true;
            pickerCanvasGo.SetActive(true);
            EnsureEventSystem();
            RefreshPickerHeader();
            RebuildPickerRows();
            RefreshPickerFooter();
            ScrollPickerToTier(slot);
        }

        private void ClosePicker()
        {
            ClosePickerQuiet();
            RefreshAll();
        }

        private void ClosePickerQuiet()
        {
            // B15：旧行随关闭销毁不会触发 PointerExit ⇒ 主动收掉悬浮框
            HidePickerTooltip();
            // B16：关闭即重置选中，底部固定详情栏回落占位（下次打开由 OpenPicker 重新填）
            pickerSelectedId = "";
            RefreshPickerFooter();
            pickerOpen = false;
            if (pickerCanvasGo != null && pickerCanvasGo.activeSelf) pickerCanvasGo.SetActive(false);
        }

        private void RefreshPickerHeader()
        {
            SoulState soul = CurrentSoul();
            int targetBonus = BonusCap(soul, pickerSlot);
            int raw = RawCap(pickerSlot);
            int delta = targetBonus - raw;
            string slotText = pickerSlot.ToString(CultureInfo.InvariantCulture);

            pickerTitleText.text = "选择魂技 · 第" + slotText + "魂技（上限 "
                + GrowthRoutePreviewRules.FormatYear(targetBonus) + "）";
            pickerDescText.text = "为第 " + slotText + " 魂技预先安排技能：吸第 " + slotText
                + " 环时必给这个技能（路线优先于招牌 / 随机 / 必定环）；空槽走老规则。";
            // B10：上限行铺在浅木底 ⇒ 绿数字走浅底深绿档 HexGreenLt（样图 $greenLt），普通字 ColInk
            pickerCapText.text = "本槽上限 " + RichColor(GrowthRoutePreviewRules.YearNumberText(targetBonus), HexGreenLt)
                + GrowthRoutePreviewRules.YearUnitWithNian(targetBonus) + "（体质加成 "
                + RichColor(GrowthRoutePreviewRules.BonusNumberText(delta), HexGreenLt)
                + GrowthRoutePreviewRules.BonusUnitText(delta) + "）· 预览按此上限年算";

            SetButtonLabel(btnOnlyPickable, (pickerOnlyPickable ? "[✓] " : "[  ] ") + PickerOnlyPickableText);
            SetButtonLabel(btnTabOfficial, PickerTabOfficialText);
            SetButtonLabel(btnTabCustom, PickerTabCustomText);
            PaintGlassButton(btnOnlyPickable, pickerOnlyPickable ? ColTabOn : ColEmptyRowBg, pickerOnlyPickable ? ColCardBd : ColWoodDk,
                pickerOnlyPickable ? ColWhite : ColInk, pickerOnlyPickable);
            SetTabHighlight(btnTabOfficial, !pickerTabCustom);
            SetTabHighlight(btnTabCustom, pickerTabCustom);
            SetTabHighlight(btnFilterAll, pickerFilter == 0);
            SetTabHighlight(btnFilterActive, pickerFilter == 1);
            SetTabHighlight(btnFilterPassive, pickerFilter == 2);

            btnPickerConfirm.interactable = !string.IsNullOrEmpty(pickerSelectedId) && !readOnly;
            btnPickerCancel.interactable = true;
            btnPickerClose.interactable = true;
        }

        // B10：激活 = 样图 $tabOn(160,98,45) 橙棕底 + 金边 + 白字；未激活 = 凹槽 $slotBg 浅棕底 + $woodDk 边 + 墨字
        //   （样图未激活页签白字对 $tabOff 只有 2.9:1，这里按可读优先改墨字）
        private static void SetTabHighlight(Button btn, bool active)
        {
            if (btn == null) return;
            PaintGlassButton(btn, active ? ColTabOn : ColEmptyRowBg, active ? ColCardBd : ColWoodDk, active ? ColWhite : ColInk, active);
        }

        private void OnPickerTab(bool custom)
        {
            pickerTabCustom = custom;
            RefreshPickerHeader();
            RebuildPickerRows();
        }

        private void OnPickerSearchChanged()
        {
            // B12 · 2026-12-23：OpenPicker 里 pickerSearchField.text="" 会触发 onValueChanged ⇒ 在 pickerOpen 置 true
            // 之前先 RebuildPickerRows 一次（用的是尚未重置的旧 pickerTierExpanded），随后 OpenPicker 又显式重建一次
            // ⇒ 同一帧两次重建。此处挡掉「选技层未打开」时的回调（重置文本不再重建，交给 OpenPicker 显式重建一次）。
            if (!pickerOpen) return;
            pickerSearch = pickerSearchField != null ? (pickerSearchField.text ?? "") : "";
            RebuildPickerRows();
        }

        private void OnToggleOnlyPickable()
        {
            pickerOnlyPickable = !pickerOnlyPickable;
            RefreshPickerHeader();
            RebuildPickerRows();
        }

        private void OnPickerFilter(int filter)
        {
            pickerFilter = filter;
            RefreshPickerHeader();
            RebuildPickerRows();
        }

        private void OnCollapseAllTiers()
        {
            for (int k = 1; k <= GrowthRouteRules.SlotCount; k++) pickerTierExpanded[k] = false;
            RebuildPickerRows();
        }

        private void OnExpandAllTiers()
        {
            for (int k = 1; k <= GrowthRouteRules.SlotCount; k++) pickerTierExpanded[k] = true;
            RebuildPickerRows();
        }

        private void OnTierHeaderClicked(int tier)
        {
            pickerTierExpanded[tier] = !pickerTierExpanded[tier];
            float pos = pickerScroll != null ? pickerScroll.verticalNormalizedPosition : 1f;
            RebuildPickerRows();
            if (pickerScroll != null) pickerScroll.verticalNormalizedPosition = pos;
        }

        private void OnPickerRowClicked(string skillId)
        {
            pickerSelectedId = skillId ?? "";
            RefreshPickerHeader();
            RebuildPickerRows();
            RefreshPickerFooter();
        }

        private void OnPickerConfirm()
        {
            if (string.IsNullOrEmpty(pickerSelectedId)) return;
            SkillSystem.GrantPoolViewEntry view = FindPoolView(pickerSelectedId);
            SoulState soul = CurrentSoul();
            if (view == null) { SetToast("定义已不存在，无法放入"); ClosePicker(); return; }
            int presetSlot = SkillForgeDesignYearRules.ClampSlot(view.Slot);
            if (presetSlot != pickerSlot && view.Def != null)
            {
                float presetYear = BonusCap(soul, presetSlot);
                float targetYear = BonusCap(soul, pickerSlot);
                pendingWarn = GrowthRoutePreviewRules.BuildMismatchDialog(view.Def, pickerSlot, presetYear, targetYear,
                    SkillSystem.SkillQualityStepPct, SkillSystem.SkillQualityCapPct, SkillSystem.SkillQualityYearEnabled);
                pendingWarnSkillId = pickerSelectedId;
                OpenWarn();
                return;
            }
            ApplyPickToDraft(pickerSelectedId);
            ClosePicker();
        }

        private void ApplyPickToDraft(string skillId)
        {
            if (!GrowthRouteRules.IsRouteSlot(pickerSlot)) return;
            GrowthRouteRules.SetSlot(draftSlots, pickerSlot, skillId);
            draftDirty = true;
            SkillSystem.GrantPoolViewEntry view = FindPoolView(skillId);
            string name = view != null && !string.IsNullOrEmpty(view.Name) ? view.Name : (skillId ?? "");
            SetToast("第" + pickerSlot.ToString(CultureInfo.InvariantCulture) + "魂技 已放入「" + name + "」（点「保存」生效）");
        }

        private bool PickerRowPassesFilters(SkillSystem.GrantPoolViewEntry v, int tier)
        {
            if (v == null) return false;
            if (v.IsCustom != pickerTabCustom) return false;
            bool active = string.Equals(v.Type, "active", StringComparison.Ordinal);
            if (pickerFilter == 1 && !active) return false;
            if (pickerFilter == 2 && active) return false;
            if (tier != SkillForgeDesignYearRules.ClampSlot(v.Slot)) return false;
            if (pickerSearch.Length > 0)
            {
                string q = pickerSearch.Trim();
                if (q.Length > 0)
                {
                    string name = v.Name ?? "";
                    string id = v.SkillId ?? "";
                    if (name.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0
                        && id.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0) return false;
                }
            }
            return true;
        }

        private void RebuildPickerRows()
        {
            if (pickerContent == null) return;
            // B15：切 tab / 搜索 / 折叠 / 点行都走本重建，旧行被 Destroy 不会发 PointerExit ⇒ 先收悬浮框
            HidePickerTooltip();
            for (int i = pickerContent.childCount - 1; i >= 0; i--)
            {
                var child = pickerContent.GetChild(i).gameObject;
                child.SetActive(false);
                Destroy(child);
            }
            pickerRowButtons.Clear();
            pickerTierButtons.Clear();
            for (int k = 0; k < pickerTierHeaders.Length; k++) pickerTierHeaders[k] = null;

            SoulState soul = CurrentSoul();
            GrowthRouteState route = DraftRouteState();
            List<SkillRefRecord> learnedRecords = soul != null && !string.IsNullOrEmpty(soul.LearnedSkills)
                ? SkillSystem.ParseSkillRefs(soul.LearnedSkills)
                : new List<SkillRefRecord>();
            List<GrowthRouteLearnedRef> learnedRefs = BuildLearnedRefs(learnedRecords);
            var poolEntries = new List<SkillGrantEntry>();
            for (int i = 0; i < poolView.Count; i++)
            {
                if (poolView[i] != null && poolView[i].Entry != null) poolEntries.Add(poolView[i].Entry);
            }

            int targetBonus = BonusCap(soul, pickerSlot);
            int targetRaw = RawCap(pickerSlot);
            int total = 0;

            for (int tier = 1; tier <= GrowthRouteRules.SlotCount; tier++)
            {
                var inTier = new List<SkillSystem.GrantPoolViewEntry>();
                for (int i = 0; i < poolView.Count; i++)
                {
                    if (PickerRowPassesFilters(poolView[i], tier)) inTier.Add(poolView[i]);
                }
                if (inTier.Count == 0) continue;

                var visible = new List<SkillSystem.GrantPoolViewEntry>();
                var statuses = new List<GrowthRoutePickStatus>();
                for (int i = 0; i < inTier.Count; i++)
                {
                    GrowthRoutePickStatus status = GrowthRoutePickRules.Evaluate(
                        inTier[i].Entry, pickerSlot, route, learnedRefs, targetRaw, targetBonus, inTier[i].Def, null);
                    if (!GrowthRoutePickRules.IsRowVisible(status, pickerOnlyPickable)) continue;
                    visible.Add(inTier[i]);
                    statuses.Add(status);
                }
                total += visible.Count;
                if (visible.Count == 0) continue;

                bool expanded = tier >= 1 && tier < pickerTierExpanded.Length ? pickerTierExpanded[tier] : true;
                BuildTierHeader(tier, visible.Count, expanded, targetBonus, soul);
                if (!expanded) continue;

                int tierBonus = BonusCap(soul, tier);
                for (int i = 0; i < visible.Count; i++)
                {
                    BuildPickerRow(visible[i], statuses[i], tier, tierBonus, targetBonus, route, poolEntries, learnedRefs);
                }
            }

            pickerCountText.text = "共 " + total.ToString(CultureInfo.InvariantCulture) + " 项";
        }

        private void BuildTierHeader(int tier, int count, bool expanded, int targetBonus, SoulState soul)
        {
            int tierBonus = BonusCap(soul, tier);
            // B5 · m6/n1：三角保留 ASCII `v `/`> `（字体无 ▾/▸，全仓字形锁 D20 明禁代码态出现；见常量注与 notes v5-3）；当前槽位档段头暗金高亮 + 金边 + 左金条 + 金字
            string title = (expanded ? TierTriangleExpanded : TierTriangleCollapsed) + "第 " + tier.ToString(CultureInfo.InvariantCulture) + " 档 · 上限 "
                + GrowthRoutePreviewRules.FormatYear(tierBonus)
                + (expanded ? "" : "（已收起 · " + count.ToString(CultureInfo.InvariantCulture) + " 项）");
            string right;
            bool current = GrowthRoutePickRules.IsCurrentTier(tier, pickerSlot);
            if (current)
                right = PickerCurrentTierText;
            else if (tier < pickerSlot)
                right = "符合（≤ 第 " + pickerSlot.ToString(CultureInfo.InvariantCulture) + " 档）· "
                    + PickerOnlyInHint;
            else
                right = PickerOutHintText(targetBonus);

            // B13 · 2026-12-23（尘端内反馈「段头比技能行窄、文字居中像段头才是技能行」）：旧实现用 NewGlassButton
            // （Bg 是 Root 的固定尺寸子节点，Root 被 VerticalLayoutGroup 撑满宽时 Bg 仍停在 PickerRowW 宽 ⇒ 段头比行窄；
            // Label 是 MiddleCenter ⇒ 标题与右提示挤在中间）。改为与行同构：根节点自带 Image 底（随 Root 撑满宽），
            // 左标题 + 右提示两个独立 Text；LayoutElement 与 pickerTierHeaders 都挂/存根节点（B12 修过的同一条纪律）。
            var go = new GameObject("TierHeader", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            var rt = (RectTransform)go.transform;
            rt.SetParent(pickerContent, false);
            rt.sizeDelta = new Vector2(PickerRowW, 28f);
            var le = go.GetComponent<LayoutElement>();
            le.preferredHeight = 28f;
            le.minHeight = 28f;

            // B10：段头三态对齐样图——当前档 暗金底金边金字 / 展开 深棕底金字 / 收起 棕底暗金字
            var bg = go.GetComponent<Image>();
            bg.sprite = DdUiKit.RoundSprite(3f);
            bg.type = Image.Type.Sliced;
            bg.color = DdUiKit.K(current ? ColTierCurrentBg : !expanded ? ColTierCollapsedBg : ColTierNormalBg);
            bg.raycastTarget = true;

            Button btn = go.AddComponent<Button>();
            btn.targetGraphic = bg;
            btn.navigation = new Navigation { mode = Navigation.Mode.None };
            int captured = tier;
            btn.onClick.AddListener(delegate { OnTierHeaderClicked(captured); });
            pickerTierButtons.Add(btn);

            var tl = new Vector2(0f, 1f);
            var tr = new Vector2(1f, 1f);

            // 左侧标题（三角 + 第 N 档 · 上限 X 年 [+ 已收起 · k 项]）
            Color titleColor = current ? ColGold : !expanded ? ColLockedText : ColGold;
            Text titleText = DdUiKit.NewText(rt, "Title", tl, tl, new Vector2(12f, 0f), new Vector2(440f, 28f), 12,
                titleColor, TextAnchor.MiddleLeft, HorizontalWrapMode.Overflow, VerticalWrapMode.Overflow, false);
            titleText.text = title;
            titleText.raycastTarget = false;

            // 右侧提示（当前档 ▶ / 符合·低于 / 高于本槽）
            Color hintColor = current ? ColGold : ColLockedText;
            Text hintText = DdUiKit.NewText(rt, "Hint", tr, tr, new Vector2(-12f, 0f), new Vector2(460f, 28f), 10,
                hintColor, TextAnchor.MiddleRight, HorizontalWrapMode.Overflow, VerticalWrapMode.Overflow, false);
            hintText.text = right;
            hintText.raycastTarget = false;

            if (current)
            {
                // 金边：Outline 效果在 Image 四边各描 2px（廉价、无新网格层）；金色取样图 $gold
                var outline = go.AddComponent<Outline>();
                outline.effectColor = DdUiKit.K(ColGold);
                outline.effectDistance = new Vector2(2f, -2f);
                // 左侧金条 4×28（贴按钮左边）
                DdUiKit.NewImage(rt, "TierGoldBar", new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
                    new Vector2(0f, 0f), new Vector2(4f, 28f), ColGold, null, Image.Type.Simple, false);
            }
            else if (!expanded)
            {
                // 收起档 1px 边（样图 (112,94,66)）
                var borderRt = DdUiKit.NewRect(rt, "TierBorder", Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f));
                borderRt.offsetMin = Vector2.zero;
                borderRt.offsetMax = Vector2.zero;
                var borderImg = borderRt.gameObject.AddComponent<Image>();
                borderImg.sprite = DdUiKit.HollowSprite(3f, 1f);
                borderImg.type = Image.Type.Sliced;
                borderImg.color = DdUiKit.K(ColTierCollapsedBd);
                borderImg.raycastTarget = false;
            }

            if (tier >= 0 && tier < pickerTierHeaders.Length) pickerTierHeaders[tier] = rt;
        }

        private static string PickerOutHintText(int targetBonus)
        {
            return "高于本槽（" + GrowthRoutePreviewRules.FormatYear(targetBonus) + "）· " + PickerOnlyOutHint;
        }

        private void BuildPickerRow(SkillSystem.GrantPoolViewEntry v, GrowthRoutePickStatus status, int tier,
            int tierBonus, int targetBonus, GrowthRouteState route, List<SkillGrantEntry> poolEntries,
            List<GrowthRouteLearnedRef> learnedRefs)
        {
            bool blocked = status != null && status.IsBlocked;
            bool selected = !blocked && string.Equals(v.SkillId ?? "", pickerSelectedId ?? "", StringComparison.Ordinal);

            var go = new GameObject("PickRow", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            var rt = (RectTransform)go.transform;
            rt.SetParent(pickerContent, false);
            rt.sizeDelta = new Vector2(PickerRowW, 30f);
            var le = go.GetComponent<LayoutElement>();
            le.preferredHeight = 30f;
            le.minHeight = 30f;
            var bg = go.GetComponent<Image>();
            bg.sprite = DdUiKit.RoundSprite(3f);
            bg.type = Image.Type.Sliced;
            bg.color = DdUiKit.K(selected ? ColRowSelected
                : blocked ? ColRowBlocked
                : string.Equals(v.Type, "active", StringComparison.Ordinal) ? ColRowWarm : ColRowCool);
            bg.raycastTarget = true;

            Button rowBtn = go.AddComponent<Button>();
            rowBtn.targetGraphic = bg;
            rowBtn.navigation = new Navigation { mode = Navigation.Mode.None };
            rowBtn.interactable = !blocked;
            string capturedId = v.SkillId ?? "";
            if (!blocked) rowBtn.onClick.AddListener(delegate { OnPickerRowClicked(capturedId); });
            pickerRowButtons.Add(rowBtn);

            var tl = new Vector2(0f, 1f);
            var tr = new Vector2(1f, 1f);

            Text name = DdUiKit.NewText(rt, "Name", tl, tl, new Vector2(12f, -5f), new Vector2(140f, 20f), 13,
                blocked ? ColSameCol : ColWhite, TextAnchor.MiddleLeft,
                HorizontalWrapMode.Overflow, VerticalWrapMode.Overflow, false);
            name.text = string.IsNullOrEmpty(v.Name) ? (v.SkillId ?? "") : v.Name;
            name.raycastTarget = false;

            // B15：类型列改成「主动·伤害」类别徽章（Core 单源 GrowthRoutePickRules.PickerTypeBadgeZh）
            string typeBadge = GrowthRoutePickRules.PickerTypeBadgeZh(v.Type, v.Def);
            Text type = DdUiKit.NewText(rt, "Type", tl, tl, new Vector2(PickerTypeX, -5f), new Vector2(PickerTypeW, 20f), 11,
                blocked ? ColSameCol
                    : string.Equals(v.Type, "active", StringComparison.Ordinal) ? Comp(DdUiKit.NativePaletteLegacy.ActiveText) : Comp(DdUiKit.NativePaletteLegacy.PassiveText),
                TextAnchor.MiddleLeft, HorizontalWrapMode.Overflow, VerticalWrapMode.Overflow, false);
            type.text = typeBadge;
            type.raycastTarget = false;

            Text tierText = DdUiKit.NewText(rt, "Tier", tl, tl, new Vector2(PickerTierX, -5f), new Vector2(PickerTierW, 20f), 11,
                blocked ? ColSameCol : ColLockedText, TextAnchor.MiddleLeft,
                HorizontalWrapMode.Overflow, VerticalWrapMode.Overflow, false);
            tierText.text = "第" + tier.ToString(CultureInfo.InvariantCulture) + "档";
            tierText.raycastTarget = false;

            Text preview = DdUiKit.NewText(rt, "Preview", tl, tl, new Vector2(PickerPreviewX, -5f), new Vector2(PickerPreviewW, 20f), 11,
                blocked ? ColSameCol : ColSubWarm, TextAnchor.MiddleLeft,
                HorizontalWrapMode.Overflow, VerticalWrapMode.Overflow, false);
            preview.supportRichText = true;
            preview.text = BuildRowPreviewRich(v.Def, tierBonus, targetBonus);
            preview.raycastTarget = false;

            string statusText;
            string statusHex;
            if (blocked)
            {
                statusText = status != null ? status.TextZh : "";
                statusHex = HexDown;
            }
            else if (selected)
            {
                statusText = "已选";
                statusHex = HexHintYellow;
            }
            else
            {
                statusText = "可选";
                statusHex = null;
            }
            if (!blocked && v.Entry != null && !string.IsNullOrEmpty(v.Entry.VariantGroup))
            {
                GrowthRouteVariantHint vh = GrowthRoutePickRules.VariantSiblingHint(v.Entry, pickerSlot, route, poolEntries, learnedRefs);
                if (vh.HasSibling) statusText = statusText + " · " + vh.HintZh;
            }

            Text statusLabel = DdUiKit.NewText(rt, "Status", tr, tr, new Vector2(-10f, -5f), new Vector2(PickerStatusW, 20f), 11,
                statusHex != null ? ColBadCol : ColSameCol,
                TextAnchor.MiddleRight, HorizontalWrapMode.Overflow, VerticalWrapMode.Overflow, false);
            statusLabel.supportRichText = statusHex != null;
            statusLabel.text = statusHex != null ? RichColor(statusText, statusHex) : statusText;
            statusLabel.raycastTarget = false;

            // B15：整行悬停 → 自绘悬浮框显示「技能名 · 类型徽章」标题 + 详情正文（灰行同样可悬停）
            // B16：详情正文加「本槽生效数值（上限 <本槽上限年> 年）：…」（BuildSkillPreview.TargetText，与行内预览同源）
            // B18：自动描述按本槽上限年**悬停时即时重生成**（GrowthRouteAutoDescRules.BuildSlotDescription）
            // B20（2026-12-23 尘改口径）：详情**只放徽章 + 数值明细**（不再放 display_desc 介绍长文）；正文由 Core 单源
            //      GrowthRoutePreviewRules.BuildSlotDetailText 现算（悬停回调里算，不预生成、不缓存）。
            string rowName = string.IsNullOrEmpty(v.Name) ? (v.SkillId ?? "") : v.Name;
            string tipTitle = typeBadge.Length > 0 ? rowName + " · " + typeBadge : rowName;
            SkillDefV3 hoverDef = v.Def;
            int hoverPresetYear = tierBonus;
            int hoverTargetYear = targetBonus;
            var hover = go.AddComponent<GrowthPickerRowHover>();
            hover.PointerEntered = delegate (PointerEventData e) { ShowPickerTooltip(rt, tipTitle, BuildPickerDetailBody(hoverDef, hoverPresetYear, hoverTargetYear)); };
            hover.PointerExited = delegate (PointerEventData e) { HidePickerTooltip(); };
        }

        // ============================================================================================
        // B15（2026-12-23 尘拍板）：选技行悬停悬浮框（自绘，面板同底色 ColWood + 金边 ColCardBd + 深墨字 ColInk）
        //   · 不用原版木纹 DdTooltip 外观；颜色全部走面板 Comp 常量 + DdUiKit.K（真机上屏 = 样图 sRGB）。
        //   · 所有 Image/Text raycastTarget=false ⇒ 不抢行的 PointerEnter/Exit，不会闪烁或吞点击。
        //   · 定位复刻 DdTooltip.ShowNear 的防出屏思路：贴在行右侧，放不下改贴左侧，最后钳进画布。
        // ============================================================================================

        private void BuildPickerTooltip(Transform parent)
        {
            var go = new GameObject("PickerTooltip", typeof(RectTransform));
            pickerTooltipRoot = (RectTransform)go.transform;
            pickerTooltipRoot.SetParent(parent, false);
            pickerTooltipRoot.anchorMin = new Vector2(0.5f, 0.5f);
            pickerTooltipRoot.anchorMax = new Vector2(0.5f, 0.5f);
            pickerTooltipRoot.pivot = new Vector2(0.5f, 0.5f);
            pickerTooltipRoot.sizeDelta = new Vector2(PickerTooltipW, 80f);
            pickerTooltipRoot.anchoredPosition = Vector2.zero;

            // 底：面板同底色 ColWood，圆角实心
            var bgRt = DdUiKit.NewRect(pickerTooltipRoot, "Bg", Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f));
            bgRt.offsetMin = Vector2.zero;
            bgRt.offsetMax = Vector2.zero;
            pickerTooltipBg = bgRt.gameObject.AddComponent<Image>();
            pickerTooltipBg.sprite = DdUiKit.RoundSprite(4f);
            pickerTooltipBg.type = Image.Type.Sliced;
            pickerTooltipBg.color = DdUiKit.K(ColWood);
            pickerTooltipBg.raycastTarget = false;

            // 四周细金边（2px 空心圆角框）
            DdUiKit.NewHollowImage(pickerTooltipRoot, "Border", Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f),
                Vector2.zero, Vector2.zero, ColCardBd, 4f, 2f, false);

            pickerTooltipTitle = DdUiKit.NewText(pickerTooltipRoot, "Title", new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(14f, -10f), new Vector2(PickerTooltipW - 28f, 22f), 14, ColInk,
                TextAnchor.MiddleLeft, HorizontalWrapMode.Overflow, VerticalWrapMode.Overflow, false);
            pickerTooltipTitle.fontStyle = FontStyle.Bold;
            pickerTooltipTitle.raycastTarget = false;

            pickerTooltipBody = DdUiKit.NewText(pickerTooltipRoot, "Body", new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(14f, -38f), new Vector2(PickerTooltipW - 28f, 40f), 12, ColInk,
                TextAnchor.UpperLeft, HorizontalWrapMode.Wrap, VerticalWrapMode.Overflow, false);
            pickerTooltipBody.raycastTarget = false;

            // B16：每帧跟随鼠标（小 MonoBehaviour 只在 tooltip 节点上；显隐仍由 PointerEnter/Exit 与 HidePickerTooltip 控制）
            var follower = go.AddComponent<GrowthPickerTooltipFollower>();
            follower.Follow = UpdatePickerTooltipFollow;

            go.SetActive(false);
        }

        private void ShowPickerTooltip(RectTransform rowRt, string title, string body)
        {
            if (pickerTooltipRoot == null || rowRt == null) return;
            pickerTooltipTitle.text = title ?? "";
            pickerTooltipBody.text = body ?? "";
            float bodyH = Mathf.Ceil(pickerTooltipBody.preferredHeight);
            if (bodyH < 18f) bodyH = 18f;
            if (bodyH > 420f) bodyH = 420f;
            pickerTooltipBody.rectTransform.sizeDelta = new Vector2(PickerTooltipW - 28f, bodyH);
            float w = PickerTooltipW;
            float h = 38f + bodyH + 12f;
            pickerTooltipRoot.sizeDelta = new Vector2(w, h);

            pickerTooltipRoot.gameObject.SetActive(true);
            pickerTooltipRoot.SetAsLastSibling();

            var canvas = pickerTooltipRoot.GetComponentInParent<Canvas>();
            var canvasRect = canvas != null ? canvas.transform as RectTransform : null;
            if (canvasRect == null)
            {
                pickerTooltipRoot.anchoredPosition = Vector2.zero;
                return;
            }
            Camera cam = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
            Rect rect = canvasRect.rect;
            float halfW = w * 0.5f + 8f;
            float halfH = h * 0.5f + 8f;
            float minX = rect.xMin + halfW;
            float maxX = rect.xMax - halfW;
            float minY = rect.yMin + halfH;
            float maxY = rect.yMax - halfH;
            if (maxX < minX) { float m = (minX + maxX) * 0.5f; minX = m; maxX = m; }
            if (maxY < minY) { float m = (minY + maxY) * 0.5f; minY = m; maxY = m; }

            Vector3[] corners = new Vector3[4];
            rowRt.GetWorldCorners(corners);
            Vector2 rightScreen = RectTransformUtility.WorldToScreenPoint(null, (corners[2] + corners[3]) * 0.5f);
            Vector2 leftScreen = RectTransformUtility.WorldToScreenPoint(null, (corners[0] + corners[1]) * 0.5f);
            Vector2 centerScreen = RectTransformUtility.WorldToScreenPoint(null, rowRt.position);
            Vector2 rightLocal;
            Vector2 leftLocal;
            Vector2 centerLocal;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(canvasRect, rightScreen, cam, out rightLocal)) rightLocal = Vector2.zero;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(canvasRect, leftScreen, cam, out leftLocal)) leftLocal = Vector2.zero;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(canvasRect, centerScreen, cam, out centerLocal)) centerLocal = Vector2.zero;

            // 优先贴行右侧；右侧放不下改贴左侧（左也放不下就钳进画布左边）
            float x = rightLocal.x + 12f + w * 0.5f;
            if (x > maxX)
            {
                float leftCandidate = leftLocal.x - 12f - w * 0.5f;
                x = leftCandidate >= minX ? leftCandidate : Mathf.Clamp(leftCandidate, minX, maxX);
            }
            float y = Mathf.Clamp(centerLocal.y, minY, maxY);
            pickerTooltipRoot.anchoredPosition = new Vector2(x, y);
            // B16：显示即按鼠标实时位置贴位（之后由 GrowthPickerTooltipFollower.Update 每帧跟随）
            UpdatePickerTooltipFollow();
        }

        /// <summary>B16：悬浮框跟随鼠标（+16px 右下不盖光标；右/下放不下翻到左/上；最后 Mathf.Clamp 钳进画布）。</summary>
        private void UpdatePickerTooltipFollow()
        {
            if (pickerTooltipRoot == null || !pickerTooltipRoot.gameObject.activeSelf) return;
            var canvas = pickerTooltipRoot.GetComponentInParent<Canvas>();
            var canvasRect = canvas != null ? canvas.transform as RectTransform : null;
            if (canvasRect == null) return;
            Camera cam = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
            Vector2 mouseScreen = new Vector2(Input.mousePosition.x, Input.mousePosition.y);
            Vector2 local;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(canvasRect, mouseScreen, cam, out local)) return;
            Rect rect = canvasRect.rect;
            float w = pickerTooltipRoot.sizeDelta.x;
            float h = pickerTooltipRoot.sizeDelta.y;
            float halfW = w * 0.5f + 8f;
            float halfH = h * 0.5f + 8f;
            float minX = rect.xMin + halfW;
            float maxX = rect.xMax - halfW;
            float minY = rect.yMin + halfH;
            float maxY = rect.yMax - halfH;
            if (maxX < minX) { float m = (minX + maxX) * 0.5f; minX = m; maxX = m; }
            if (maxY < minY) { float m = (minY + maxY) * 0.5f; minY = m; maxY = m; }
            float x = local.x + PickerTooltipMouseOffset + w * 0.5f;
            if (x > maxX) x = local.x - PickerTooltipMouseOffset - w * 0.5f;
            float y = local.y - PickerTooltipMouseOffset - h * 0.5f;
            if (y < minY) y = local.y + PickerTooltipMouseOffset + h * 0.5f;
            x = Mathf.Clamp(x, minX, maxX);
            y = Mathf.Clamp(y, minY, maxY);
            pickerTooltipRoot.anchoredPosition = new Vector2(x, y);
        }

        /// <summary>B20（2026-12-23 尘改口径）：选技层详情正文（悬停悬浮框 + 底部固定详情栏共用）= **只放数值明细**：
        /// 「本槽生效数值（上限 X 年）：…」（全部预览项逐项，带 ↑↓，不截断）+ 不缩放项（冷却/魂力/持续时长…，无箭头）。
        /// **不再显示技能介绍长文（display_desc / 自动描述）**，B19 的手写小字标注也随之下线（手写/自动同样不放）。
        /// 数值全部来自 Core 单源 GrowthRoutePreviewRules.BuildSlotDetailText；不缓存、不预生成。</summary>
        private static string BuildPickerDetailBody(SkillDefV3 def, int presetBonusYear, int targetBonusYear)
        {
            return GrowthRoutePreviewRules.BuildSlotDetailText(def, presetBonusYear, targetBonusYear,
                SkillSystem.SkillQualityStepPct, SkillSystem.SkillQualityCapPct, SkillSystem.SkillQualityYearEnabled);
        }

        private void HidePickerTooltip()
        {
            if (pickerTooltipRoot != null && pickerTooltipRoot.gameObject.activeSelf) pickerTooltipRoot.gameObject.SetActive(false);
        }

        /// <summary>
        /// 行内效果预览（只写效果数值：预设档位值 → 本槽值；不变行只写数值不写箭头）。
        /// B5 · m7（2026-12-23）：预览列宽收到 420px ⇒ 最多写 2 项，其余折成「…等 N 项」（完整明细在年份弹窗）。
        /// </summary>
        private static string BuildRowPreviewRich(SkillDefV3 def, int presetYear, int targetYear)
        {
            if (def == null) return "";
            List<GrowthPreviewItem> items = GrowthRoutePreviewRules.BuildSkillPreview(def, presetYear, targetYear,
                SkillSystem.SkillQualityStepPct, SkillSystem.SkillQualityCapPct, SkillSystem.SkillQualityYearEnabled);
            if (items.Count == 0) return "";
            var sb = new System.Text.StringBuilder();
            int shown = items.Count > PickerRowPreviewMaxItems ? PickerRowPreviewMaxItems : items.Count;
            for (int i = 0; i < shown; i++)
            {
                if (i > 0) sb.Append(" · ");
                GrowthPreviewItem it = items[i];
                sb.Append(it.Label).Append(' ').Append(it.PresetText);
                if (it.Direction == GrowthDirection.Same)
                {
                    // Same：只写数值（v4 口径：显示本槽值）
                    // PresetText 与 TargetText 相同，写一个即可
                    continue;
                }
                string hex = it.Direction == GrowthDirection.Up ? HexUp : HexDown;
                string arrow = it.Direction == GrowthDirection.Up ? " ↑" : " ↓";
                sb.Append(RichColor(" → " + it.TargetText + arrow, hex));
            }
            if (items.Count > shown)
                sb.Append(" · …等 ").Append(items.Count.ToString(CultureInfo.InvariantCulture)).Append(" 项");
            return sb.ToString();
        }

        private void RefreshPickerFooter()
        {
            SoulState soul = CurrentSoul();
            int targetBonus = BonusCap(soul, pickerSlot);
            // B16：底部固定详情栏随选中行同步刷新（选中行变化 / 打开选技层 / 关闭重置都走这里）
            RefreshPickerDetail(pickerSelectedId, targetBonus);
            if (string.IsNullOrEmpty(pickerSelectedId))
            {
                pickerSelectedText.text = PickerNoneSelectedText;
                pickerSelectedNote.text = "";
                SetButtonLabel(btnPickerConfirm, PickerConfirmText);
                btnPickerConfirm.interactable = false;
                return;
            }
            SkillSystem.GrantPoolViewEntry view = FindPoolView(pickerSelectedId);
            string name = view != null && !string.IsNullOrEmpty(view.Name) ? view.Name : pickerSelectedId;
            int presetSlot = view != null ? SkillForgeDesignYearRules.ClampSlot(view.Slot) : pickerSlot;
            int presetBonus = BonusCap(soul, presetSlot);
            pickerSelectedText.text = "已选：" + name + "（预设 第 " + presetSlot.ToString(CultureInfo.InvariantCulture)
                + " 档 · " + GrowthRoutePreviewRules.FormatYear(presetBonus) + "）";
            bool mismatch = presetSlot != pickerSlot;
            pickerSelectedNote.text = "与第" + pickerSlot.ToString(CultureInfo.InvariantCulture) + "魂技（上限 "
                + GrowthRoutePreviewRules.FormatYear(targetBonus) + "）"
                + (mismatch ? "不匹配 —— 点「确认放入」会先弹出对比明细" : "匹配 —— 点「确认放入」直接放入");
            btnPickerConfirm.interactable = !readOnly;
        }

        /// <summary>B16：刷新底部固定详情栏（标题 = 技能名 · 类别徽章；正文 = 完整描述 + 本槽生效数值行）。
        /// 未选中（skillId 空）显示占位「已选：（未选择）」语义、不显示描述。</summary>
        private void RefreshPickerDetail(string skillId, int targetBonus)
        {
            if (pickerDetailTitle == null || pickerDetailBody == null) return;
            if (string.IsNullOrEmpty(skillId))
            {
                pickerDetailTitle.text = PickerNoneSelectedText;
                pickerDetailBody.text = "";
                return;
            }
            SkillSystem.GrantPoolViewEntry view = FindPoolView(skillId);
            string name = view != null && !string.IsNullOrEmpty(view.Name) ? view.Name : skillId;
            SkillDefV3 def = view != null ? view.Def : null;
            string badge = view != null ? GrowthRoutePickRules.PickerTypeBadgeZh(view.Type, def) : "";
            pickerDetailTitle.text = badge.Length > 0 ? name + " · " + badge : name;
            // B18：详情正文走即时重生成（自动描述按本槽上限年；手写描述原样）；B19：统一版式；B20（尘改口径）：只放徽章 + 数值明细，不再放介绍长文
            int presetBonus = view != null
                ? BonusCap(CurrentSoul(), SkillForgeDesignYearRules.ClampSlot(view.Slot))
                : targetBonus;
            pickerDetailBody.text = BuildPickerDetailBody(def, presetBonus, targetBonus);
        }

        private void ScrollPickerToTier(int tier)
        {
            if (pickerScroll == null || pickerContent == null) return;
            RectTransform header = tier >= 0 && tier < pickerTierHeaders.Length ? pickerTierHeaders[tier] : null;
            if (header == null) return;
            Canvas.ForceUpdateCanvases();
            UnityEngine.UI.LayoutRebuilder.ForceRebuildLayoutImmediate(pickerContent);
            RectTransform viewport = pickerScroll.viewport;
            float viewH = viewport != null ? viewport.rect.height : 0f;
            float contentH = pickerContent.rect.height;
            float offset = Mathf.Max(0f, -header.anchoredPosition.y - 4f);
            float maxScroll = Mathf.Max(0.01f, contentH - viewH);
            pickerScroll.verticalNormalizedPosition = Mathf.Clamp01(1f - offset / maxScroll);
        }

        // ============================================================================================
        // 年份不匹配弹窗（子画布 growth.warn）
        // ============================================================================================

        private void OpenWarn()
        {
            if (warnCanvasGo == null || pendingWarn == null) return;
            // B15：年份弹窗盖在选技层上，先收掉悬停悬浮框
            HidePickerTooltip();
            warnOpen = true;
            FillWarnDialog(pendingWarn);
            warnCanvasGo.SetActive(true);
            RaiseSorting();
        }

        private void CloseWarnQuiet()
        {
            warnOpen = false;
            pendingWarn = null;
            pendingWarnSkillId = "";
            if (warnCanvasGo != null && warnCanvasGo.activeSelf) warnCanvasGo.SetActive(false);
        }

        private void OnWarnCancel()
        {
            CloseWarnQuiet();
        }

        private void OnWarnConfirm()
        {
            string id = pendingWarnSkillId;
            CloseWarnQuiet();
            if (!string.IsNullOrEmpty(id))
            {
                ApplyPickToDraft(id);
                ClosePicker();
            }
        }

        private void FillWarnDialog(GrowthMismatchDialog d)
        {
            warnBannerText.text = d.BannerText;
            warnOnlyHintText.text = string.IsNullOrEmpty(d.OnlyHintNoteZh) ? GrowthRoutePreviewRules.OnlyHintNoteZh : d.OnlyHintNoteZh;
            warnNoteText.text = d.RightNoteText;
            warnTableHeaderText.text = GrowthRoutePreviewRules.ColumnValueZh + " ｜ " + d.HeaderPresetText
                + " ｜ " + d.HeaderTargetText + " ｜ " + GrowthRoutePreviewRules.ColumnChangeZh;

            for (int i = warnRowsRoot.childCount - 1; i >= 0; i--)
            {
                var child = warnRowsRoot.GetChild(i).gameObject;
                child.SetActive(false);
                Destroy(child);
            }

            // B5 · M2（2026-12-23）：行区按行数撑高（内置 SHARED_WARCRY 达 11 行 + 不缩放行 = 12 行，旧固定 150px 会压住脚注/黄小字/说明）。
            // 高度单源 GrowthRoutePreviewRules.MismatchRowsHeight；extra 把脚注及其下所有固定件整组下移，弹窗同步加高。
            int rowCount = d.Rows.Count + (d.UnscaledItems != null && d.UnscaledItems.Count > 0 ? 1 : 0);
            float rowsH = GrowthRoutePreviewRules.MismatchRowsHeight(rowCount);
            float extra = rowsH - GrowthRoutePreviewRules.MismatchRowsBaseHeight;
            warnRowsRoot.anchoredPosition = new Vector2(20f, WarnRowsTopY);
            warnRowsRoot.sizeDelta = new Vector2(WarnW - 40f, rowsH);
            // B10：表区底框与边框同步撑高（顶锚固定在 WarnRowsTopY + 6）
            if (warnRowsBox != null) warnRowsBox.sizeDelta = new Vector2(WarnW - 28f, rowsH + 12f);
            if (warnRowsBoxBorder != null) warnRowsBoxBorder.sizeDelta = new Vector2(WarnW - 28f, rowsH + 12f);
            if (warnPanel != null)
            {
                warnPanel.sizeDelta = new Vector2(WarnW, WarnH + extra);
                // B6 · N1：木底 Bg / 边框 Border 是 NewWoodPanel 建的「中心锚 + 固定 sizeDelta」子节点，不随父面板长高；
                // 弹窗内固定件又全是顶锚 ⇒ 上移 extra/2 相对木底错位（12 行时黄横幅浮出木框、两按钮突出框底 29px）。同父面板一起加高。
                var warnBg = warnPanel.Find("Bg") as RectTransform;
                if (warnBg != null) warnBg.sizeDelta = new Vector2(WarnW, WarnH + extra);
                var warnBorder = warnPanel.Find("Border") as RectTransform;
                if (warnBorder != null) warnBorder.sizeDelta = new Vector2(WarnW + 2f, WarnH + extra + 2f);
            }
            if (warnFootnoteText != null) warnFootnoteText.rectTransform.anchoredPosition = new Vector2(20f, WarnFootnoteY - extra);
            if (warnLowToHighText != null) warnLowToHighText.rectTransform.anchoredPosition = new Vector2(20f, WarnLowHintY - extra);
            if (warnAfterText != null) warnAfterText.rectTransform.anchoredPosition = new Vector2(20f, WarnAfterY - extra);
            if (warnCancelRect != null) warnCancelRect.anchoredPosition = new Vector2(-280f, WarnButtonY - extra);
            if (warnConfirmRect != null) warnConfirmRect.anchoredPosition = new Vector2(-140f, WarnButtonY - extra);

            float y = 0f;
            for (int i = 0; i < d.Rows.Count; i++)
            {
                GrowthPreviewItem it = d.Rows[i];
                string change;
                if (it.Direction == GrowthDirection.Same)
                {
                    change = "";
                }
                else
                {
                    string arrow = it.Direction == GrowthDirection.Up ? "↑ 升 " : "↓ 降 ";
                    change = arrow + it.DeltaText;
                }
                AddWarnRow(y, it.Label, it.PresetText, it.TargetText, change,
                    it.Direction == GrowthDirection.Up ? HexUp : (it.Direction == GrowthDirection.Down ? HexDown : null));
                // B6 · N10：行距转调 Core 单源 MismatchRowPitch（与 MismatchRowsHeight 同源，不再写裸 24f）
                y -= GrowthRoutePreviewRules.MismatchRowPitch;
            }
            if (d.UnscaledItems != null && d.UnscaledItems.Count > 0)
            {
                string items = string.Join(" / ", d.UnscaledItems.ToArray());
                AddWarnRow(y, "不随环年缩放", items, items, "", null);
                y -= GrowthRoutePreviewRules.MismatchRowPitch;
            }

            warnFootnoteText.text = d.FootnoteText;
            bool lowToHigh = !string.IsNullOrEmpty(d.LowToHighHint);
            warnLowToHighText.text = lowToHigh ? ("⚠ " + d.LowToHighHint) : "";
            warnLowToHighText.gameObject.SetActive(lowToHigh);
            warnAfterText.text = "放入后：第" + d.TargetSlot.ToString(CultureInfo.InvariantCulture) + "魂技路线 = "
                + d.SkillName + "（之后可在「成长路线」主面板点开随时更换）。";
            SetButtonLabel(btnWarnCancel, string.IsNullOrEmpty(d.CancelLabelZh) ? GrowthRoutePreviewRules.CancelLabelZh : d.CancelLabelZh);
            SetButtonLabel(btnWarnConfirm, string.IsNullOrEmpty(d.ConfirmLabelZh) ? GrowthRoutePreviewRules.ConfirmLabelZh : d.ConfirmLabelZh);
        }

        private void AddWarnRow(float y, string label, string presetText, string targetText, string change, string changeHex)
        {
            var tl = new Vector2(0f, 1f);
            const float labelX = 0f;
            const float presetX = 200f;
            const float targetX = 400f;
            const float changeX = 600f;
            const float colW = 190f;

            // B10：样图深底表——标签/变化列 (232,222,202)，预设/本槽两列暖白加粗
            Text l = DdUiKit.NewText(warnRowsRoot, "RowLabel", tl, tl, new Vector2(labelX, y), new Vector2(colW, 20f), 12,
                ColTableText, TextAnchor.MiddleLeft, HorizontalWrapMode.Overflow, VerticalWrapMode.Overflow, false);
            l.text = label ?? "";
            Text p = DdUiKit.NewText(warnRowsRoot, "RowPreset", tl, tl, new Vector2(presetX, y), new Vector2(colW, 20f), 12,
                ColWhite, TextAnchor.MiddleLeft, HorizontalWrapMode.Overflow, VerticalWrapMode.Overflow, false);
            p.fontStyle = FontStyle.Bold;
            p.text = presetText ?? "";
            Text t = DdUiKit.NewText(warnRowsRoot, "RowTarget", tl, tl, new Vector2(targetX, y), new Vector2(colW, 20f), 12,
                ColWhite, TextAnchor.MiddleLeft, HorizontalWrapMode.Overflow, VerticalWrapMode.Overflow, false);
            t.fontStyle = FontStyle.Bold;
            t.text = targetText ?? "";
            Text c = DdUiKit.NewText(warnRowsRoot, "RowChange", tl, tl, new Vector2(changeX, y), new Vector2(colW, 20f), 12,
                ColTableText, TextAnchor.MiddleLeft, HorizontalWrapMode.Overflow, VerticalWrapMode.Overflow, false);
            c.fontStyle = FontStyle.Bold;
            c.supportRichText = changeHex != null;
            c.text = changeHex != null ? RichColor(change, changeHex) : (change ?? "");
        }

        // ============================================================================================
        // 只读探针（dd_uiprobe；纯读，不触发回调）
        // ============================================================================================

        private static Button ProbeAt(List<Button> list, int index)
        {
            if (list == null || index < 0 || index >= list.Count) return null;
            return list[index];
        }

        /// <summary>dd_uiprobe 元素访问器（Button 键）。未知键 ⇒ null；纯读取、零写、零扫树。</summary>
        public static Button ProbeElement(string key)
        {
            var inst = Instance;
            if (inst == null || key == null) return null;
            string family;
            int index;
            bool indexed;
            if (UiProbeCatalog.TryParseElementKey(key, out family, out index, out indexed) && indexed)
            {
                switch (family)
                {
                    case "growth.slot.pick":
                        return index >= 1 && index <= inst.rows.Count ? inst.rows[index - 1].PickBtn : null;
                    case "growth.slot.clear": return ProbeAt(inst.activeClearButtons, index);
                    case "growth.preset": return ProbeAt(inst.activePresetButtons, index);
                    case "growth.picker.row": return ProbeAt(inst.pickerRowButtons, index);
                    case "growth.picker.tier": return ProbeAt(inst.pickerTierButtons, index);
                    default: return null;
                }
            }
            switch (key)
            {
                case "charsheet.entry.growth": return s_entryBtn;
                case "growth.close": return inst.btnClose;
                case "growth.save": return inst.btnSave;
                case "growth.savepreset": return inst.btnSavePreset;
                case "growth.picker.onlypickable": return inst.btnOnlyPickable;
                case "growth.picker.tab.official": return inst.btnTabOfficial;
                case "growth.picker.tab.custom": return inst.btnTabCustom;
                case "growth.picker.filter.all": return inst.btnFilterAll;
                case "growth.picker.filter.active": return inst.btnFilterActive;
                case "growth.picker.filter.passive": return inst.btnFilterPassive;
                case "growth.picker.collapseall": return inst.btnCollapseAll;
                case "growth.picker.expandall": return inst.btnExpandAll;
                case "growth.picker.cancel": return inst.btnPickerCancel;
                case "growth.picker.confirm": return inst.btnPickerConfirm;
                case "growth.warn.cancel": return inst.btnWarnCancel;
                case "growth.warn.confirm": return inst.btnWarnConfirm;
                // B7 · T4/N11（2026-12-23）：保存到预设浮层 13 个交互件（6 行 + 6 清除 + 取消）
                case "growth.presetpick.cancel": return inst.presetPickCancelButton;
                case "growth.presetpick.row1": return inst.presetPickRows[1];
                case "growth.presetpick.row2": return inst.presetPickRows[2];
                case "growth.presetpick.row3": return inst.presetPickRows[3];
                case "growth.presetpick.row4": return inst.presetPickRows[4];
                case "growth.presetpick.row5": return inst.presetPickRows[5];
                case "growth.presetpick.row6": return inst.presetPickRows[6];
                case "growth.presetpick.clear1": return inst.presetPickClearButtons[1];
                case "growth.presetpick.clear2": return inst.presetPickClearButtons[2];
                case "growth.presetpick.clear3": return inst.presetPickClearButtons[3];
                case "growth.presetpick.clear4": return inst.presetPickClearButtons[4];
                case "growth.presetpick.clear5": return inst.presetPickClearButtons[5];
                case "growth.presetpick.clear6": return inst.presetPickClearButtons[6];
                default: return null;
            }
        }

        /// <summary>dd_uiprobe 元素访问器（Rect 键：无 Button 的容器/文本）。未知键 ⇒ null；纯读。</summary>
        public static RectTransform ProbeElementRect(string key)
        {
            var inst = Instance;
            if (inst == null || key == null) return null;
            string family;
            int index;
            bool indexed;
            if (UiProbeCatalog.TryParseElementKey(key, out family, out index, out indexed) && indexed)
            {
                if (string.Equals(family, "growth.slot", StringComparison.Ordinal))
                {
                    if (index < 1 || index > inst.rows.Count) return null;
                    return inst.rows[index - 1].Root;
                }
                return null;
            }
            switch (key)
            {
                case "growth.title": return inst.titleText != null ? inst.titleText.rectTransform : null;
                case "growth.toast": return inst.toastText != null ? inst.toastText.rectTransform : null;
                case "growth.picker.searchbox": return inst.pickerSearchRoot;
                default: return null;
            }
        }

        /// <summary>宿主运行族基数报数（growth.slot.clear / growth.preset / growth.picker.row / growth.picker.tier）。</summary>
        public static int ProbeFamilyCount(string family)
        {
            var inst = Instance;
            if (inst == null) return -1;
            switch (family)
            {
                case "growth.slot.clear": return inst.activeClearButtons.Count;
                case "growth.preset": return inst.activePresetButtons.Count;
                case "growth.picker.row": return inst.pickerRowButtons.Count;
                case "growth.picker.tier": return inst.pickerTierButtons.Count;
                default: return -1;
            }
        }

        /// <summary>是否正在显示（已建 + shown + 画布激活）。</summary>
        public bool IsShown { get { return built && shown && canvasGo != null && canvasGo.activeSelf; } }

        /// <summary>dd_uiprobe 面板级探针：宿主根节点（主画布 GO；未建返回 null）。</summary>
        public GameObject ProbeRoot { get { return canvasGo; } }

        /// <summary>dd_uiprobe 面板级探针：构建闩（纯读）。</summary>
        public bool ProbeBuilt { get { return built; } }

        /// <summary>dd_uiprobe 面板级探针：主面板是否显示中（纯读）。</summary>
        public bool ProbeShown { get { return IsShown; } }

        /// <summary>dd_uiprobe 面板级探针：主面板 Canvas（未建返回 null）。</summary>
        public Canvas ProbeCanvas { get { return canvasGo != null ? canvasGo.GetComponent<Canvas>() : null; } }

        /// <summary>dd_uiprobe 子画布探针：选技层根节点（未建返回 null）。</summary>
        public static GameObject ProbePickerRoot { get { var i = Instance; return i != null ? i.pickerCanvasGo : null; } }

        /// <summary>dd_uiprobe 子画布探针：选技层 Canvas。</summary>
        public static Canvas ProbePickerCanvas
        {
            get
            {
                var i = Instance;
                return i != null && i.pickerCanvasGo != null ? i.pickerCanvasGo.GetComponent<Canvas>() : null;
            }
        }

        /// <summary>dd_uiprobe 子画布探针：选技层是否显示中（纯读）。</summary>
        public static bool ProbePickerShown
        {
            get
            {
                var i = Instance;
                return i != null && i.pickerCanvasGo != null && i.pickerCanvasGo.activeSelf;
            }
        }

        /// <summary>dd_uiprobe 子画布探针：年份弹窗根节点（未建返回 null）。</summary>
        public static GameObject ProbeWarnRoot { get { var i = Instance; return i != null ? i.warnCanvasGo : null; } }

        /// <summary>dd_uiprobe 子画布探针：年份弹窗 Canvas。</summary>
        public static Canvas ProbeWarnCanvas
        {
            get
            {
                var i = Instance;
                return i != null && i.warnCanvasGo != null ? i.warnCanvasGo.GetComponent<Canvas>() : null;
            }
        }

        /// <summary>dd_uiprobe 子画布探针：年份弹窗是否显示中（纯读）。</summary>
        public static bool ProbeWarnShown
        {
            get
            {
                var i = Instance;
                return i != null && i.warnCanvasGo != null && i.warnCanvasGo.activeSelf;
            }
        }

        /// <summary>dd_uiprobe 证据访问器（B7 · T4/N11）：保存到预设浮层是否打开（与 presetPickOpen 同源）。</summary>
        public static bool ProbePresetPickShown
        {
            get
            {
                var i = Instance;
                return i != null && i.presetPickOpen;
            }
        }

        /// <summary>
        /// dd_uiprobe 证据访问器（B7 · T4/N11）：预设浮层第 <paramref name="index"/> 格「清除」钮是否被占用门隐藏。
        /// 真源 = 与 <see cref="RefreshPresetPicker"/> 的 show 同谓词（占用 && !只读）；空位/只读 ⇒ true（钮 SetActive(false)）。
        /// </summary>
        public static bool ProbePresetPickClearHidden(int index)
        {
            var i = Instance;
            if (i == null || index < 1 || index > GrowthRouteRules.MaxPresets) return true;
            if (i.readOnly) return true;
            SoulState soul = CurrentSoul();
            GrowthRoutePreset preset = soul != null ? GrowthRouteRuntime.PresetAt(soul, index) : new GrowthRoutePreset();
            return GrowthRouteRules.IsEmptyPreset(preset);
        }

        // ============================================================================================
        // 控制台入口（B8，2026-12-23，dd_growthroute open）
        //   · 照 SkillLibraryAdminPanel.OpenForConsole 先例：先开原版背包（InventoryGui.Show）把面板放在
        //     与按钮入口相同的输入环境（光标与输入屏蔽可用），再走既有 Open()（建宿主 → Show 入模态栈）；
        //   · 无本地玩家/未觉醒武魂也能开（Show → ReloadDraft/RefreshAll 全按空态安全渲染；Update 发现
        //     玩家为 null 会自行 Hide，不在世界不会停留）；
        //   · 零 catch（本文件 catch 额度 0，Gate b）：只做判空，异常交给既有调用方纪律。
        //   · 追加在类尾 ⇒ 本文件既有探针锚（行号）零平移。
        // ============================================================================================

        /// <summary>控制台兜底入口（dd_growthroute open）：与面板按钮入口同源（Open → Show）。</summary>
        public static void OpenForConsole()
        {
            if (InventoryGui.instance != null && !InventoryGui.IsVisible())
            {
                InventoryGui.instance.Show(null, 0);
            }
            Open();
        }
    }

    /// <summary>
    /// B15：选技行悬停适配器（PointerEnter / PointerExit → 自绘悬浮框）。
    /// 为什么不复用 DdUiKit.DdHoverAdapter：全仓 AddComponent&lt;DdHoverAdapter&gt;() 恰 1 处（NativeSlot.Create）
    /// 是既有源码锁的硬约束，这里用最小自建组件（零 catch / 零日志 / 不抢 Button 点击）。
    /// </summary>
    public sealed class GrowthPickerRowHover : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        public Action<PointerEventData> PointerEntered;
        public Action<PointerEventData> PointerExited;

        public void OnPointerEnter(PointerEventData eventData)
        {
            if (PointerEntered != null) PointerEntered(eventData);
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            if (PointerExited != null) PointerExited(eventData);
        }
    }

    /// <summary>
    /// B16：悬浮框跟随鼠标（只在 tooltip 节点自身 Update 里回调，节点隐藏时 Unity 不调 Update ⇒ 零额外开销）。
    /// 零 catch / 零日志；显隐仍由 B15 的 PointerEnter/Exit 与 HidePickerTooltip 控制。
    /// </summary>
    public sealed class GrowthPickerTooltipFollower : MonoBehaviour
    {
        public Action Follow;

        void Update()
        {
            if (Follow != null) Follow();
        }
    }
}
