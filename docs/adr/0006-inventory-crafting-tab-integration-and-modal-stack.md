# Tab 背包 `m_crafting` 五页签整合架构与 `UiModalStack` 分离

Status: accepted
Amended by M4-04 (2026-11-24)

我们决定将原本独立悬浮在屏幕外的 `CharSheetPanel`（魂师属性与魂环魂技）与 `BonePanel`（6 部位魂骨管理）直接整合挂载到 Valheim 原版 `InventoryGui.m_crafting`（背包右侧制作大框）顶部扩展出的同框五页签中（`制作 | 升级 | 魂师总览 | 魂环与魂技 | 魂骨`），原生共用原版背包的 `EventSystem`、点击拖拽与滚动输入；独立于背包之外的其他 Mod 弹窗（如「觉醒祭坛」`AwakenPanel`、版本/存档只读警示框 `AlertModal` 等）改由 `UiModalStack` 统一管理光标与 `Esc` 优先关闭，与原版背包完全隔离、互不抢锁。

## Context & Constraints

- **v0.81.1 双系统打架根因**：
  - 原 `CharSheetPanel` 与 `BonePanel` 各自创建独立 `Canvas` 与 `GraphicRaycaster`（`sortingOrder` 分别为 `460` / `500`），而原版 `InventoryGui` 的输入体系拦截了自定义 Canvas 上的点击，迫使 `CharSheetPanel` 在 `Update()` 手写 `HandleSwapClicks()` 射线与 `Button.onClick` 并存（导致单次点击既选中又立刻取消），且 `BonePanel` 不得不手写整套拖拽与悬停检测。
  - 打开 `Tab` 背包加工作台时，原版左侧 `m_player` / `m_container` 与右侧 `m_crafting` 在 `1920×1080` 下仅留出约 `400px` 狭缝，无法同时容纳信息日益增多的魂师面板（含 9 环每环词缀明细与 8 系抗性）和 `820×560` 的魂骨面板。
  - `CursorFreedom` 使用全局单布尔 `UiState.MouseUiOpen`，与 `AwakenPanel.Update()` 中强写 `Cursor.lockState = CursorLockMode.None` 叠加时，多面板开关极易卡死玩家视角或让输入穿透。

## Considered Options

1. **继续保持屏幕外独立 Overlay Canvas 浮窗（或在 `Tab` 右侧另开大弹窗）**：需长期对抗原版 `InventoryGui` 的输入拦截、多分辨率遮挡及双弹窗叠压，且仍要在自定义面板中重复造轮子处理点击与拖拽。
2. **彻底隐藏 `m_crafting` 并只放 Mod 界面**：直接破坏原版手搓与工作台制作/升级功能，玩家每次做物品还需关掉或切模式，极不自然。

## Consequences

- **`InventoryGui.m_crafting` 同框五页签整合**：在 `m_crafting` 顶部与原版 `m_tabCraft`（制作）、`m_tabUpgrade`（升级）并列扩展 `魂师总览`、`魂环与魂技`、`魂骨` 三个页签按钮（背包内存在可升级融合的更佳魂骨时，`魂骨` 页签显示金色 `↑` 提示角标）；切到 Mod 页签时暂隐原版配方与升级内部容器、在同框内展示对应 Mod 内容，点回 `制作` / `升级` 秒切回原版功能。
- **输入职责严格一分为二**：
  - **背包内嵌组（`CharSheetPanel` / `BonePanel` 子视图）**：完全依托 `InventoryGui` 生命周期与原生 `EventSystem`（支持 9 槽魂技鼠标拖拽互换与点击互换、滚动条、悬停 Tooltip），**禁止触碰 `CursorFreedom` 或调用 `GUIManager.BlockInput`**。
  - **独立模态弹窗组（`UiModalStack`）**：废除全局 `UiState.MouseUiOpen` 单布尔；凡独立弹窗（`AwakenPanel`、`AlertModal` 及调试工具窗）通过栈集合注册/注销自身 ID，`Count > 0` 时由 `CursorFreedom` 统一解锁鼠标并经 `PatchPlayerTakeInput` 阻断角色输入，按 `Esc` 优先弹出并销毁栈顶弹窗（不透传开启原版系统菜单）。
- **对代码组织的要求**：底层共用统一纯代码绘制原语与线性色彩 helper（`DdUiKit`），消除此前在四个界面文件中各自复制粘贴 `K(Color)`、`NewRect`、`NewText` 的重复实现。

## 2026-11-24 修订（M4 工单 04：IA 甲双模式原生石质角色页重构）

按 M4 工单 04（`refs/charsheet-target.png` 定案），原 M3「`m_crafting` 顶部五页签并列」信息架构演进为 **信息架构方案甲（IA 甲）**：将魂师界面从原版右侧制作框的窄栏拥挤中解放出来，重组为原版深色石质底 + 金/铜描边 + 原生 TMP 字体的同框原生大面板，同时完整保留 `UiModalStack` 隔离边界与全部既有交互能力：

- **双模式切换 × 常驻左区 × 三子页签布局**：
  - **顶层双模式（`SheetMode.Craft` | `SheetMode.Character`）**：
    - **`Craft`（工艺合成）模式**：原版 `InventoryGui.m_crafting`（`570×650`）完全保持原样，仅在其页签行可见最右原版页签（`m_tabCraft` / `m_tabUpgrade`）右侧 `+6px` 接出唯一原生风格切入按钮「角色」（`DdCharEntryTab`），绝不挤占原版页签空间。
    - **`Character`（角色）模式**：压制原版 9 个制作容器与 20 个右侧详情节点（沿用 M3 工单 10 核实的 `DetailFieldInfos` 快照）并完整隐藏 `m_crafting.gameObject`（`UpdateCraftingPanel` Prefix 拦防 + `Update` 逐帧 `EnsureCraftingHidden()` 兜底），改为在 `InventoryGui.m_inventoryRoot` 下呈现独立原生石质金铜面板 `_charSheetPanel`（基准尺寸 `1040×690`，宽按 `Mathf.Max(320f, Mathf.Min(1040f, invRootW - 680f))` 自适应，窄屏自动收窄以保证左侧 `m_player` 背包区永不重叠）；面板左上为「`工艺合成 | 角色`」模式切换按钮，点回「工艺合成」或重开背包（`SetupCrafting`）即按快照 100% 干净还原 `m_crafting`。
  - **常驻左区（`_leftCommonRoot`）**：跨子页签常驻展示 **左侧 9 魂环槽（5+4 两竖列，含年份简称与色调条）+ 中央 3D 实时角色预览 + 右侧 6 魂骨槽（2 列 × 3 行，右上挂载 `CharSheetBadge` 金色 `↑` 可升级角标）+ 底部【一键融合最佳魂骨】**；切右侧子页签时左区保持常驻不销毁。
  - **右区三子页签（`CharTab`：`外观 Appearance` | `技能 Skills` | `属性 Attributes`）**：
    - `外观`：上半区展示魂师身份与武魂/魂力真身档案卡，下半区重组原蓝底魂骨卡片为 `3×2`（窄屏自适应 `2×3`）原生暗石金框六部魂骨详情卡（完整保留 `5s` 剥离锁、满包禁剥离、背包最佳对比与【一键融合最佳魂骨】）。
    - `技能`：上半区以原生滚动框逐环展示 `1~9` 环档案（年份着色、继承词缀、所授魂技），下半区提供 `3×3` `NativeSlot` 双模式换位格（点击两下高亮互换 + 拖拽直换 + CDR 真实冷却 Tooltip）及九槽真实数值一览表。
    - `属性`：由纯核心 `CharStatsViewModel` 驱动（`CultureInfo.InvariantCulture` 统一格式化），展示等级称号与 3 簇摘要、5 张主数值卡、3 张次级防御/战斗卡、`4×2` 八系抗性卡（`CharSheetRules.ResistTable` 全列 `当前总值% / 上限%`），以及 `伤害 | 防御 | 其他` 三等分子页签滚动明细。
- **原生资产复用与无资产兜底**：
  - `DdUiKit.CaptureVanillaAssets(gui)` 惰性提取原版 `gui.m_playerName`（含 Norse + NotoSansSC 回退链与原生 Outline 材质）作为 `NativeText` TMP 克隆模板，并从 `m_crafting` 与 `m_playerGrid.m_elementPrefab` 缓存原版 Sprite（`woodpanel_crafting_240`、`button_tab`、`item_background`、`panel_separator` 等）；缺少模板或 Sprite 时平滑退回 `TMP_Settings.defaultFontAsset` / 纯代码 `RoundSprite`（零 AssetBundle、玩家侧零新增运行时依赖）。
- **中央 3D 实时角色预览（`CharPreviewRig`）生命周期**：
  - 独立创建一个 `Camera.enabled = false` 的手动渲染相机（`DdCharPreviewCam`，**绝不触碰 `Camera.main`**），临时层 31 隔离：Render 瞬间切玩家激活非粒子部件至层 31，finally 还原，`cullingMask=1<<31`（绝不包含 `Default` 层雾粒子）；取景参数 距离 2.85 / FOV 42° / far 5.5，根据 `CharSheetLayoutRules.ComputePreviewPose(player.localScale.y)` 在兽化或武魂真身放大体型时等比放远相机距离与 `farClipPlane`（最大 `2.2×`），保持人物完整不裁切。
  - 在 `Update()` 中通过 `TickPreview()` 按 `0.15s`（`RefreshIntervalSeconds`）节流渲染 `384×576` `RenderTexture`；当背包不可见（`InventoryGui.Hide`）、切回 `Craft` 模式、`OnDisable` 或 `OnDestroy` 时，幂等执行 `Release()` 置空 `RawImage.texture` 与相机 `targetTexture`，并 `Release()` + `Destroy()` 销毁 `RenderTexture` 与相机对象，杜绝显存泄漏。
- **`dd_charsheet` 旧名别名与回归向后兼容策略**：
  - 核心层 `CraftingTabState` 升级为 `SheetMode × CharTab` 双层状态机，并通过 `CraftingTabMapping` 与 `CharSheetTabNames` 维护旧五页签名到新 IA 的稳定映射：**`Overview → Attributes`、`Rings → Skills`、`Bones → Appearance`**（`Craft` / `Upgrade` 映射回 `SheetMode.Craft`）。
  - `dd_charsheet tab <name>` 同时接受新子页签名（`Appearance` / `Skills` / `Attributes`）与旧别名（`Overview` / `Rings` / `Bones`），输入旧别名时在 `tabOk=<输入规范名>` 后回显 `mapped=<新子页签名>`；`ProbeExportText` 同时遍历 `TMP_Text` 与 Legacy `Text`；`ProbeBadgeInfo` 读取常驻左区的 `CharSheetBadge`（保持 `badgeActive=` / `badgeText=` 输出口径不变），保证 `dev/regression.ps1` `F11` / `-WithOcr` 既有断言与新 IA 断言无缝并存。
- **输入边界不变**：整个 IA 甲原生角色页仍严格隶属背包内嵌组，完全复用 `InventoryGui` 原生 `EventSystem`，严禁触碰 `CursorFreedom` 或 `GUIManager.BlockInput`；独立弹窗仍归 `UiModalStack` 管辖。

> 注（2026-12-18 D6/T1′）：视觉序改 属性|技能|魂骨、默认子页签改属性，CharTab 枚举序未变；T4′/J10 撤技能页环档案区与竖表。

## 2026-11-26 修订（M6 角色页与 HUD 快捷栏）

M6 在 IA 甲面板上落地「装备列 + 食物/箭矢快捷栏」，并把快捷栏投影到战斗 HUD 常驻六格。以下决策入本 ADR：

- **HUD 六格固定锚点（M6-16）**：M6-11 起的六格条血条吸附逻辑（`Hud.m_healthBarFast` 取角点）自上线起**静默空转**（目标 null/尺寸 0 走早退、无日志），六格实际一直落在兜底位 `(500,130)`；尘端内目检确认该位置完美，遂拍板**将 `(500,130)` 定为正式固定锚点**（CanvasScaler 参考系 1920×1080、match0.5，随分辨率一致缩放），删除血条吸附链路与 `BarRightGap`，不再依赖任何运行时元素。锚点常量 `AnchorLeftX/AnchorBottomY` 收口到 Core 层 `HudQuickbarRules` 单一真源。
- **行内紧凑「视觉位移动、语义槽位不变」（M6-15）**：HUD 六格同行按「有物格从左往右排、空槽不占位」紧凑，但槽的快捷键标签/数量/图标仍按原槽位数据渲染——位置是纯视觉、数据语义不随位移动。
- **`raycastTarget=false` 铁律（M6-08 根因）**：HUD 与角色页快捷栏所有 `Graphic`（图标/键名/数量/底图/金边）一律 `raycastTarget=false`，杜绝 UI 元素拦截点击造成 tooltip 卡死/输入穿透——HUD 与角色页面板**绝不挡点击**。
- **`NativePalette.HudSlot*` 收口**：HUD 六格与角色页快捷栏的描边/底色/键名/数量配色统一收口到 `NativePalette` 的 `HudSlot*` 色常量族（不再散落魔法色值），保证金边描边与 DouluoHud 技能槽同口径。
