# 视觉类工单截图留档与审核规范

> 来源：M7-01 范围 2（尘 2026-11-25 拍板「往精做」配套验收制度）。适用于一切改变实机观感的工单（部件/虚影/魂环/UI 预览等）。
> 病根背景：M4-02 规格门禁全绿但实机图仅 7/36——**单测锁得住"部件挂对了"，锁不住"看起来像不像"**，视觉质量必须靠实机帧+目检闭环。

## 1. 留档目录与命名

- 目录：`E:\tools\dd-backlog\shots-<里程碑单号>-<轮次>\`（轮次=proto/round1…/final），仓外留档不入 git。
- 文件名：`<武魂ID>_<kit或场景>_<视角>.png`（如 `s04_boss_drake_frost_back.png`）；场景帧用 `base_human`（基准人形）、`after_off`（关魂复原）等语义名。
- 每目录必含 `manifest.md`：逐只列 kit/parts/mounts（`dd_beastform status` 输出）+ 帧清单 + 当时 main HEAD。

## 2. 必拍帧

- **before/after 成对**：任何几何/材质改动前必须先拍 before（不可逆窗口，旧观感改后即永逝）；after 与 before 同机位同参数。
- 每只至少**背视+侧视**两帧；演出类（虚影/魂环）加序列帧（渐入/驻留/消散、浮起/亮起/回落）。
- 每轮必含 `base_human` + `after_off`。
- 参考帧：原版怪物参考按 `BeastFormRules.SpiritPrefab()` 映射拍（真身 Y 管线优先、spawn+ghost 辅助），带翼必拍展翅帧；参考=提取部件形状语言，非整兽复制。

## 3. 机位标准（对比帧必须同参数）

- 距离约 3m、机高约 1.5m、正对角色中心；背视/侧视两机位。
- 正午晴天（固定 env/时段），站立 idle 姿态。
- 拍图走唯一 Valheim 客户端串行，受 AGENTS.md「单机唯一客户端串行」约束（尘同时只推进一个窗口任务；拉起前进程检测，锁文件机制已废止）；新 worktree 复制 `.mtb`。

## 4. 审核流水线（三级，停机线硬约束）

1. **flash 初筛**（deepseek-flash，有视觉）：逐张对照缺陷清单，输出**结构化文字参数**（部位+现象+目标值，供无视觉的施工模型消费）；最多 **3 轮**自修，未过交 v4-pro/默认主模型接管。
2. **默认主模型终把关**（Qwen4-max，有视觉，亲自看图复核）：按工单验收标准逐帧过；连续 **2 轮**未过→**停机向尘汇报**，不无限循环。
3. **尘目检签字**：审美与"像不像"的最终裁决权在尘；**未签字不得 resolved**。可分批签，进度记工单 Comments。

## 5. 验收闭环

- 工单 Acceptance 必须列明帧清单与目检项；resolved 时 Comments 留档目录指针+签字记录。
- 规格门禁（xUnit/朝向/世界米口径）照旧保留，与视觉目检**互不替代**。
- 视觉克制总原则：不满屏粒子、发光按类别收敛；新增演出元素须评估与既有演出的堆叠度。

## 6. 方法学补录（实证教训）

1. **HUD 金边是 alpha 混合，不是纯色实心像素**：HUD 六格金边（`NativePalette.HudSlotBorder`）叠在半透明底/背景上，规格色 `RGB` 在截图里**不存在纯色像素**（每像素都被底图 alpha 混过）。自动检测金边**禁用纯色阈值匹配**，改为**暖色掩膜 + 节距验证**（金边相对底图有色相偏移，按格宽/间距验证周期性），并**变量隔离**（一次只变一个：底色/描边/透明度/位置），否则金边与明亮草地/暖色环境混在一起无法定性。
2. **运行中读 BepInEx 日志必须 `FileShare.ReadWrite` 共享读**：游戏进程持续持有 `LogOutput.log` 写句柄，普通独占读会 `IOException` 被拒；脚本/探针读日志时用 `FileStream(..., FileMode.Open, FileAccess.Read, FileShare.ReadWrite)`。
3. **按键注入前先 FocusGame；F1 与 ConfigurationManager 冲突**：自动化按键注入前必须把输入焦点拉回游戏窗口（`FocusGame`，新输入系统 ZInput 不吃 mouse_event/PostMessage 注入）；同时 `FoodQuick1` 旧默认 `F1` 曾与 BepInEx 配置管理器呼出热键撞键（2026-12-16 起默认改 `Alt+1~Alt+6`；但老 cfg 若保留了自定义的 F1 仍会撞键），改键或注入前先确认 `[按键]` 六键实际绑定，避免误开配置面板。
4. **窗口化跑图必须还原 PlayerPrefs（R-s1c ⑦）**：Unity 会把 `-screen-width/-screen-height/-screen-fullscreen` 这类 CLI 覆盖**写回**
   用户 PlayerPrefs（`HKCU\Software\IronGate\Valheim`）。visual-report-r4 §1.3 实证：一次窗口化把 `Fullscreen mode` 2→3、
   `Resolution` 3840×2054→2560×1440，退出后是人工逐值改回的。现口径：`dev/regression.ps1 -Windowed` 自动做
   「开工前 `reg export` 备份 → 写窗口化值 → finally 里 `reg import` 还原 + 三个 `Screenmanager …` 键逐值比对」，
   备份落在 `%TEMP%\dd-regression-prefs\`。手工跑窗口化时照同一顺序做：先 `reg export HKCU\Software\IronGate\Valheim <bak>.reg`，
   退出后 `reg import <bak>.reg` 再逐值比对（键名带 Unity 哈希后缀，禁硬编码）。
5. **主截图优先 `mtb shot`（帧缓冲），CU 桌面截图只作兜底（R-s1c ⑥）**：`dev/cu` 的 `Shot` 走 `CopyFromScreen`，
   窗口化/被遮挡/DPI 缩放时容易裁切错位；`mtb shot <name>` 直取帧缓冲并自带 black 检测（黑图直接失败）。
   `-WithOcr` 现以 `mtb shot` 为主、失败才退回 CU，OCR 仍由 CU 读 png。
