# DouluoDaluMod v0.81.1 全量现有功能盘点与“核心 / 鸡肋”现状报告

> **调研基准**：`E:\steam\steamapps\common\Valheim\DouluoDaluMod`（版本 `0.81.1`，源码 43 个 `.cs` 文件 / 18,583 行，数据表 5 个 `.csv`）  
> **调研纪律**：全部结论以第一手源码（`src/*.cs`）与现行数据表（`data/*.csv`）为准，不盲信 `docs/` 旧文档；凡文档与源码冲突处，均明确标出 **【文档与代码不一致】**。  
> **阅读对象**：Mod 主人「尘」—— 帮你把之前陆续堆进来的所有功能摊在桌面上，一眼看清“它到底干了啥、按什么键、生不生效、有没有坑、值不值得留”。

---

## 一、总览速查表

> 状态口径说明：
> - **真生效**：游戏里按得出来、有真实数值或机制效果（可能带局部小 Bug，会在第二章标清）。
> - **半成品**：框架在，但核心路径断了、漏了关键分支、或者只做了一半。
> - **重叠**：同一件事代码里并存 2~3 套互打架的实现。
> - **假功能**：表面有按钮/文案/特效，但底层没有对应机制或几乎零实际作用。
> - **仅开发用**：给开发/调动作/跑测试用的工具，不该裸露给普通联机玩家。

| 组别 | 系统 / 子功能 | 核心玩法简述（白话） | 触发按键 / 方式 | 实际代码状态 | 初步建议 |
|---|---|---|---|---|---|
| 1. 武魂基础 | 武魂觉醒与洗练（56 武魂） | P 键开面板抽武魂（器/兽/Boss），花铜锭洗练换武魂 | `P` 键 + `1/2/3/4` 或鼠标点击 | **真生效**（有同帧双切换隐患） | **核心保留**（修键位冲突） |
| 1. 武魂基础 | 契合度（Mastery） | 打怪/击杀攒 0~100%，提升武魂武器与魂技伤害（最高 +50%） | 击杀自动加；命中仅部分器武魂加 | **半成品**（兽/护甲/盾/工具命中不加；`PassiveScale` 死属性） | **核心保留**（补全触发条件） |
| 1. 武魂基础 | 器武魂模型档位（ModelTier） | 觉醒时随机决定一把固定外观（如木剑~金剑），不随等级变 | 觉醒自动 Roll | **真生效**（W21 名称与模型错位） | **建议简化**（定死路线：固定外观或随级进阶二选一） |
| 2. 器武魂 | 器武魂召唤 / 回收与防转移 | 按 U 召唤零重无限耐久的武魂装备，防丢弃/防进箱/防上架 | `U` 键 | **真生效**（W09 拳无法召唤导致放不出技能） | **核心保留**（补齐 W09 拳） |
| 2. 器武魂 | 护甲武魂（W11/12/13）与套装自适应 | 召唤头/胸/腿护甲，并伪装成“万能套装件”补齐原版 2+1 套装 | `U` 键召唤 + 被动生效 | **真生效**（召唤会误卸手持武器） | **核心保留**（修小瑕疵） |
| 2. 器武魂 | 弓 / 弩魂力弹药与射速成长 | 没箭时扣魂力白嫖射箭；随等级/魂环提拉弓速度，弩可限制单击 | 装备武魂弓/弩左键射击 | **真生效**（存在污染原版共享 Attack 的隐患） | **核心保留**（修共享对象污染） |
| 2. 器武魂 | 盾武魂（W18）格挡反击 | 选盾武魂后，原版格挡成功自动对攻击者弹一次反伤 | 格挡怪物攻击自动触发 | **真生效**（不拿盾也能触发） | **建议简化**（限定需持有武魂盾） |
| 3. 兽武魂 | 兽武魂附体（BeastForm + 爪击） | 按 U 变大变色、长胶囊耳爪、换强力徒手爪、禁穿装备武器 | `U` 键开关 | **半成品**（Boss 魂秒退爪；增伤 Buff 覆盖导致中途掉爪） | **核心保留**（先修 Boss 魂与爪击冲突） |
| 3. 兽武魂 | 局部兽化长尾巴（MorphTail） | 附体时在屁股后挂 3 节胶囊当尾巴，朝向未调好，默认关闭 | 配置 `[Beast] MorphTail` | **半成品**（默认关） | **可考虑砍掉** |
| 3. 兽武魂 | 武魂真身（70 级变身 + 虚影） | 70 级按 Y，25 秒伤害 +60% + 兽魂变对应怪物外观 / 器魂出悬浮剑影 | `Y` 键（CD 10 分钟） | **半成品**（Boss 魂不变身反而出剑影；UI 仍写 7 环解锁） | **核心保留**（统一 70 级口径 + 修 Boss 魂） |
| 4. 成长魂力 | 等级、每 10 级卡级、溢出经验、称号 | 1~99 级、十阶称号、每 10 级必须吸环突破、吸环给大笔经验 | 击杀 / 吸环自动结算 | **真生效**（击杀经验仍按原版星级非年份） | **核心保留** |
| 4. 成长魂力 | 魂力上限与回复 | 蓝条资源，驱动魂技/弓弩/引导/领域；升级回满 | 被动每秒回复 | **真生效** | **核心保留** |
| 5. 魂环 | 魂环掉落（悬浮模式 vs 物品模式） | 杀怪必掉魂环：物品模式进背包，悬浮模式飘在尸体上（联机强制物品） | 击杀掉落 + `G` 键 3 秒吸收 | **重叠 / 半成品**（悬浮模式漏做超限反噬检查） | **建议简化**（统一成单模式，建议只留物品模式） |
| 5. 魂环 | 9 槽上限、超限反噬、词缀继承 | 9 个槽各有年份上限，超限扣 30% 血；吸环永久继承血/攻/抗/体质 | `G` 键吸收 | **真生效**（悬浮模式绕过反噬） | **核心保留**（补悬浮/统一吸收入口） |
| 5. 魂环 | Jotunn 正规物品 + 旧存档迁移 | 注册 `DdSoulRing`/`DdSoulBone` 代替原版琥珀，并定时迁移老背包 | 自动后台运行（每 4 秒） | **真生效** | **核心保留**（联机必需） |
| 6. 怪物生态 | 怪物年份、精英怪与 20 种词缀 | 按地区 Roll 年份与 8% 精英，按对数曲线加血加攻，挂 20 种词缀 | 怪物出生自动写入 ZDO | **真生效**（个别词缀空壳如“敏锐”） | **核心保留**（删/补空壳词缀） |
| 6. 怪物生态 | 怪物头顶血条样式改造 | 把原版血条改两行（年份+词缀 / 名字），加宽血条、抬高警戒图标 | 自动生效（`ShowLabels` 控制） | **真生效** | **核心保留** |
| 7. 魂骨 | 魂骨 6 部位、K 面板、融合与剥离 | 万年怪 3% 掉，6 部位加血/攻 + 8 种特殊词条；剥离 5 秒锁+超重 | `K` 键面板 / `G` 键 / 背包点击 | **半成品（高危 Bug）**（剥离直接销毁骨头不退包；背包单击即融合无法搬运） | **核心保留**（必须先修这两个恶性 Bug） |
| 8. 魂技 | 9 槽主动/被动与换位 | 1 环 1 技共 9 位（55% 主动 / 45% 被动），Tab 面板可换按键顺序 | `Z X C V B N M , .` | **真生效**（换位按钮有双触发风险） | **核心保留** |
| 8. 魂技 | 20 个定制主动技能（W01/W02/W03） | 剑 9、斧 9、锤 2 个手写技能（含剑气斩、万剑归宗、斧刃风暴等） | 对应技能槽按键 | **半成品**（剑气斩近距离自吞伤害；只覆盖 3/56 武魂） | **核心保留**（修剑气斩 + 决定后续广度） |
| 8. 魂技 | 18 大类通用主动技能（504 技） | 靠技能名关键词把全部 504 个主动技归到 18 类自动实现效果 | 对应技能槽按键 | **半成品 / 含假功能**（召唤/净化/范围护甲近乎假功能；误截走全部兽魂） | **建议简化**（砍掉假大类，合并成 8~10 个扎实大类） |
| 8. 魂技 | 被动魂技映射（PassiveNative） | 把 504 个被动按名字规则折算成血/攻/抗/蓝/吸血 | 吸环自动生效 | **真生效（名不副实）**（夜视/穿墙/暴击/移速等全折算成纯面板数值） | **建议简化**（如实显示实际属性，别挂羊头卖狗肉） |
| 8. 魂技 | 引导与移动锁（万剑归宗 / 斧刃风暴） | 长按蓄力/持续转圈，松开结算；斧刃风暴锁移动，万剑归宗可走动 | 长按/松开技能键 | **真生效** | **核心保留** |
| 8. 魂技 | 动作编排（Choreo）+ 定格（AnimPin） | 3 层动作系统 + 动作表覆盖 + 冻结/片段循环定格组件 | 放技能自动触发 | **重叠 / 闲置**（`AnimPin` 零技能在用；`seg:` 解析有 Bug） | **建议简化**（砍掉未用的 AnimPin 或修完再启用） |
| 8. 魂技 | 音效表与自定义 WAV 热重载 | `skill_sounds.csv` 配原版音效或自制 WAV，支持热重载 | 放技能自动播放 | **真生效（利用率极低）**（全表仅 12 行，其中 2 行键名写错） | **建议简化**（留轻量映射即可） |
| 9. Buff | 三套并存 Buff / Debuff 体系 | 旧 `SoulState/SoulBuffs` + 新 `DdBuffs` + 原版 `SE_Stats` 三套同时跑 | 技能/魂骨自动挂 | **严重重叠**（互相覆盖 `anim.speed`、`ArmorPct/CooldownPct` 假项） | **强烈建议合并重构**（统一为 1 套） |
| 10. UI | HUD（技能栏 / 经验条 / 魂力条 / Buff 行） | 右下 9 格技能+经验条，中下动态魂力条+Buff 文字（左下旧面板已删） | 常驻屏幕 | **真生效**（残留 3 个死配置和死代码） | **核心保留**（清理死配置） |
| 10. UI | Tab 背包属性面板（CharSheetPanel） | 开 Tab 背包时贴边显示完整魂师面板 + 9 格技能换位 | `Tab` 打开背包自动显示 | **真生效**（有“路”字乱码、漏物理抗、真身条件写错） | **核心保留**（修 3 处显示 Bug） |
| 10. UI | F6 动作预览面板 / F7 声音预览面板 | 列出原版动画/音效，点一下播放并复制名字，专门用来填表挑素材 | `F6` / `F7` | **仅开发用**（F7 还把调试吸环键顶死了） | **隔离或砍掉**（正式联机默认关闭） |
| 10. UI | 隐藏 F10 测试选武魂窗（DrawSoulPicker） | 屏幕中央弹 IMGUI 列表，免费一键切换全 56 个武魂（含 Boss 魂） | `F10`（无任何开关限制！） | **仅开发用（联机作弊漏洞）** | **强烈建议砍掉 / 锁进调试开关** |
| 10. UI | 鼠标自由解锁（CursorFreedom） | 面板开着时放开鼠标并屏蔽角色操作 | 自动随面板生效 | **真生效**（多面板同开用单布尔会互抢） | **核心保留**（改为计数/状态汇总） |
| 11. 调试 | 123 个 `dd_*` 命令 + F7/F8/F9 + 自检 | 123 个控制台指令、3 个快捷键、启动自检 SelfTest、通宵验证 SelfVerify | F5 控制台 / F7~F9 | **仅开发用（联机零权限保护）** | **必须隔离**（正式版关默认调试键、给作弊命令加 `isCheat`） |

---

## 二、按游玩链路逐系统详盘

### 1. 武魂觉醒、洗练、契合度（Mastery）、器武魂模型档位（ModelTier）

#### 1.1 实际机制与代码依据
- **武魂库规模**：共 **56 个武魂** —— 器武魂 20 个（`W01`~`W13`、`W15`~`W21`，`W14` 鞋子已移除）、兽武魂 28 个（`B01`~`B28`）、Boss 武魂 8 个（`S01`~`S08`），定义于 `data/wuhun.csv` 及内嵌兜底表 `src/WuhunData.cs:33-91`。
  - **【文档与代码不一致】**：`docs/玩家手册.md:107` 仍写“57 个武魂、含鞋子武魂”；`src/WuhunData.cs:31` 源码注释自己也还写着“46 个武魂”。旧存档若仍是 `W14` 鞋子，读档时会被自动重 Roll 迁移（`src/DouluoDalu.cs:1178-1186`）。
  - `data/wuhun.csv` 里有 `base_panel_mult`、`growth_mult` 两列，但 `WuhunData.cs:109-117` **完全不读这两列**（全员 1.00，未启用）。
- **觉醒与概率**：角色首次进世界且未觉醒时，如果 `CfgAutoShowAwaken=true`（默认开），会自动弹一次觉醒面板（`src/DouluoDalu.cs:584-588`）；平时按 `P` 开关（`src/DouluoDalu.cs:579`）。面板内按 `1` 随机觉醒（**6% Boss 魂 / 47% 器武魂 / 47% 兽武魂**，`src/WuhunData.cs:135-141`）、`2` 定向兽武魂（不含 Boss）、`3` 定向器武魂（`src/AwakenPanel.cs:118-120`）。
  - **按键隐患**：`DouluoPlugin.Update()`（`src/DouluoDalu.cs:579`）和 `AwakenPanel.Update()`（`src/AwakenPanel.cs:101`）**两边都监听了 `KeyCode.P` 调 `Toggle()`**。若 `AwakenPanel` 碰巧比 `DouluoPlugin` 先执行，按一次 P 会在同一帧“打开又立刻关掉”；且玩家即便在配置文件里改了 `[Awaken] Key`，`AwakenPanel.cs:101` 仍写死了 `KeyCode.P`。
- **洗练**：已觉醒后按 `4` 或点按钮随机换武魂，消耗背包里的 **铜锭（`Copper`）**，花费 `10 × 2^(洗练次数)`（`src/DouluoDalu.cs:1107, 1326-1334`）。洗练可设等级上限 `[Awaken] MaxRerollLevel`（默认 `0` 不限，`src/DouluoDalu.cs:1320`）。洗练后**契合度减半**、**清空全部已学魂技（`LearnedSkills = ""`）**、**收回旧武魂装备**，但保留等级、魂环数和魂骨（`src/DouluoDalu.cs:1338-1352`）。
  - **【文档与代码不一致】**：`docs/玩家手册.md:155, 675` 仍写“洗练保留已学魂技、旧武魂装备不会自动消失”，与现行代码截然相反。
- **契合度（Mastery，0~100%）**：
  - 增长来源：击杀任意怪 `+0.5`（`src/DouluoDalu.cs:1546`）；攻击命中 `+0.02`（`src/DouluoDalu.cs:1488`）。
  - **【半成品缺口】**：命中加契合度前要过 `WeaponMatches()`（`src/DouluoDalu.cs:1576-1604`），而该函数**只映射了 `W01`~`W10` 和 `W19`~`W21`**。也就是说**护甲武魂（W11~W13）、工具武魂（W15~W17）、盾（W18）、全部 28 个兽武魂、全部 8 个 Boss 武魂，攻击命中永远不涨契合度**，只能靠补刀击杀硬攒！
  - 真实收益：武魂武器伤害 `+Mastery×0.35` 后再乘 `1 + MasteryPct×0.5`（最高约 +50%，`src/SkillSystem.cs:1610-1612`）；兽爪伤害与魂技伤害乘 `1 + MasteryPct×0.5`（`src/SkillSystem.cs:1150, 864`、`src/SkillCustom.cs:28`）。
  - 死代码：`SoulState.PassiveScale`（`src/DouluoDalu.cs:1100`）写着“武魂被动 50%→100%”，**全代码库零调用**。
- **器武魂模型档位（ModelTier）**：
  - 觉醒器武魂时，等概率从该武魂外观池里 Roll 一个固定档位（如 `W01` 剑从木剑到金剑 8 档等概率），并把显示名直接改成该模型名（`src/SoulModels.cs:56-69`、`src/DouluoDalu.cs:1251-1255`）。
  - **不再随等级升级外观**：`SoulModels.EffectiveTier` 直接返回固定 `ModelTier`（`src/SoulModels.cs:64-69`），注释也写了“档位模型固定后不再需要自动升级”（`src/DouluoDalu.cs:577`）。
  - **【文档与代码不一致】**：`docs/玩家手册.md:455`、`docs/项目交接.md:31` 仍写“按等级自动换档”。
  - **【真实 Bug】**：`W21`（双手锤）在 `src/SoulModels.cs:29` 写 `{"木巨锤", "鹿角巨锤", ...}`，而 `src/SkillSystem.cs:1478` 写 `{"SledgeStagbreaker", "SledgeWood", ...}`，**0 档和 1 档的名字与模型贴图颠倒了**。

---

### 2. 器武魂召唤/回收、护甲武魂、套装自适应、弓/弩魂力弹药机制

#### 2.1 召唤 / 回收与绑定保护
- **操作表现**：器武魂玩家按 `U` 键切换（`src/DouluoDalu.cs:562-566` → `src/SkillSystem.cs:1329-1350`）：背包里没有 `dd_soulbound` 装备就召唤一件并自动装备；已经有了就整件回收消失。
- **数值与特性**：完全清空原版装备数值，改由魂师公式接管：
  - 武器伤害 = `(8 + 等级×1.1 + 魂环×5 + 契合×0.35) × (1 + 契合%/2)`（`src/SkillSystem.cs:1610-1612`），伤害属性沿用借用模型的主伤害类型（斩/钝/刺/火/冰/雷/毒，`src/SkillSystem.cs:1532-1542`）。
  - 零重量、零价值、无耐久损耗、不可强化（最高品质 1），每 60 帧由 `EnsureSoulGear` 校验防读档回退（`src/DouluoDalu.cs:574`、`src/SkillSystem.cs:1916-1946`）。
  - 防作弊转移：4 个 Harmony 补丁拦截了**丢弃**（`PatchSoulDrop`）、**放箱子/交易**（`PatchSoulInvAddA/B`）、**挂物品架**（`PatchSoulStandGuard`）（`src/SkillSystem.cs:172-227`）。
- **【重大缺口：W09 拳武魂彻底残废】**：`WeaponTiers["W09"]` 是空数组（`src/SkillSystem.cs:1469`），按 `U` 会提示“该武魂暂不支持召唤”（`src/SkillSystem.cs:1347`）；而所有主动魂技释放前置 `IsSoulActive()` 对器武魂要求 `HasSoulbound(player) == true`（`src/SkillSystem.cs:730`），导致**抽到 W09 拳武魂的玩家既不能召唤装备，也一个主动魂技都放不出来！**
- **【局部瑕疵】**：
  - `W10`（法杖）召唤出的原版法杖没去掉 `m_attackEitr`（埃达消耗），前期没吃魔法食物时左键打不出去；且第 6 档 `StaffSpiritCaller` 原版 `m_damages` 全 0，被 `MainDamageType` 强行判成了斩击（`slash`）。
  - `SoulWeaponPrefabs.cs`（179 行）原本是想用 Jotunn 注册专属武魂武器 prefab 的“方案 A”，但 `SkillSystem.AddSoulItem`（`src/SkillSystem.cs:1572`）实际**直接生成原版 prefab**，导致 `SoulWeaponPrefabs.Get/Prefab/Bolt/ArrowTemplate/AmmoTemplate` 几乎整文件沦为**死代码**（全项目只有 `ItemPrefabForVisual()` 在 `SkillProjectiles.cs:204` 里当飞剑模型兜底用了一次，`EnsureBolts()` 自己也是零调用死方法）。

#### 2.2 护甲武魂（W11 头盔 / W12 胸甲 / W13 裤腿）与套装自适应
- **数值**：护甲值 = `4 + 等级×0.5 + 魂环×1.5`（`src/SkillSystem.cs:1746-1747`），走 `RefreshSoulArmor` 生成对应部位护甲（`src/SkillSystem.cs:1805-1851`）。
- **套装自适应（`PatchGetSetCount`）**：真正生效！补丁拦截 `Humanoid.GetSetCount`（`src/MonsterYear.cs:537-573`）：当玩家身上**恰好穿着 1 件武魂护甲**，且其他部位穿了某套原版套装的 `套装件数 - 1` 件（例如缺头盔时戴了武魂头盔）时，自动把套装计数 `+1` 激活完整套装效果。
- **代码脏迹**：
  - `ApplySoulArmorStats`（给护甲算属性的）里原封不动粘贴了一整段 40 行的**弓/弩拉弓速度计算代码**（`src/SkillSystem.cs:1750-1797`），对护甲永远不会触发。
  - `RefreshSoulArmor` 召唤护甲时（`src/SkillSystem.cs:1843`）照抄了武器逻辑，会顺手**卸掉玩家手里正拿着的非武魂武器**。

#### 2.3 弓（W07）/ 弩（W08）魂力弹药机制与盾（W18）反击
- **弓/弩魂力弹药（真生效）**：
  - `PatchBowDrawAmmo`（`Attack.StartDraw`）与 `PatchSoulAttackGate`（`Humanoid.StartAttack`）检查背包：W07 弓**有真箭优先用真箭，没真箭就把 `m_ammoType` 置空走魂力**；W08 弩始终走魂力（`src/SkillSystem.cs:92-149`）。
  - 开火瞬间 `PatchBowSpirit`（`Attack.ProjectileAttackTriggered`）在临时攻击实例上补上 `ArrowWood`/`BoltIron` 的投射物 prefab 并扣 `5` 点魂力（`CfgBowSpiritCost`），魂力不足则阻止发射（`src/SkillSystem.cs:16-86`）。
  - 射速成长：每级 `+0.4%`、每环 `+8%`，弓拉弓时间再乘 `0.5`（最快 0.25s）；弩取消装填改为单击间隔制（1 级 2.0s → 99 级 0.6s，再被魂环加速，最低 0.20s），默认不允许按住连发（`src/SkillSystem.cs:151-165, 1554-1569, 1650-1652`）。
  - **【隐藏 Bug：污染原版共享对象】**：`ApplySoulStats` 在 `src/SkillSystem.cs:1652-1653` 直接修改了 `sd.m_attack.m_drawDurationMin / m_reloadTime`，而直到 `src/SkillSystem.cs:1679` 才克隆 `sd.m_attack`！也就是说前两行**直接改坏了原版弓/弩 prefab 的共享 `Attack` 数据**（即使代码第 1664 行自己还写着警告“不要改共享 Attack，会污染所有原版弓”）。
  - **【文档与代码不一致】**：`docs/玩家手册.md:519-522` 仍写“魂力射箭尚未实装，需自备箭”。
- **盾武魂（W18）格挡反击**：`PatchBlockAttack`（`src/MonsterYear.cs:576-599`）在玩家成功格挡时，只要武魂是 `W18`，就反击 `15 + 等级×0.8 + 魂环×4` 伤害并飘字“盾反”。但代码**没检查玩家手里拿的是不是盾牌/武魂盾**，拿把剑格挡也会触发盾反。

---

### 3. 兽武魂附体（BeastForm）与武魂真身（BeastMorph）

#### 3.1 兽武魂附体（U 键）
- **实际游戏表现**：兽武魂（`B01`~`B28`）按 `U` 键进入开关式附体（`CfgBeastFormSeconds=0` 默认永久开启，收放冷却 `1s`，`src/BeastForm.cs:56-120`）：
  1. 体型放大（普通 ×1.15，巨魔/石巨人/冰巨魔/灰巨人 ×1.30，`src/BeastForm.cs:77-82`）；
  2. 全身模型蒙上一层元素色滤镜（`ApplyTint`，`src/BeastForm.cs:158-179`）；
  3. 局部兽化（`BeastMorph.ApplyPartial`，`src/BeastMorph.cs:118-167`）：头顶粘 2 个 Unity 原生**胶囊体**当耳朵/角、双手各粘 3 个小胶囊当爪子；尾巴默认关闭（`CfgMorphTail=false`，因为朝向没调好，`src/DouluoDalu.cs:309`）；
  4. 自动卸下武器，且 `PatchBeastEquip` 禁止附体期间装备任何武器/盾/护甲/饰品（`src/BeastForm.cs:9-33`）；
  5. 数值加成：护甲 `+15`（大型怪 `+25`，`PatchBeastArmor`）、最大生命 `+15%`（大型 `+25%`，`PatchGetMaxHealth`）、伤害 `+35%`（写入 `soul.DmgBuffUntil = float.MaxValue`）、徒手攻击替换成专属元素爪击（伤害 `(12 + 等级×0.8 + 魂环×4) × 种族倍率 × (1 + 契合%/2)`，命中播 `fx_backstab` 特效，`src/SkillSystem.cs:1140-1166`、`src/DouluoDalu.cs:1505-1511`）。
- **【三大严重 Bug】**：
  1. **Boss 武魂（`S01`~`S08`）彻底坏了！** `DouluoPlugin.Update()`（`src/DouluoDalu.cs:564`）只把 `SoulCategory == "beast"` 交给 `BeastForm.Toggle`，Boss 魂的分类是 `"boss"`，于是掉进了 `SkillSystem.ActivateSoulWeapon` 的 `else` 分支（`src/SkillSystem.cs:1351-1356`），开了 30 秒爪击；结果**同一帧紧接着的下一行** `SkillSystem.TickBeastForm`（`src/DouluoDalu.cs:571` → `src/SkillSystem.cs:1181-1185`）判断 `soul.SoulCategory != "beast"` 为真，**当场立刻把爪击关掉了！** 连锁后果：`IsSoulActive()` 永远为 `false`，**8 个 Boss 武魂按 U 无效且一个主动魂技都放不出来！**
  2. **放增益技能会把兽武魂爪击打没**：`BeastForm.Enter` 把 `soul.DmgBuffUntil` 设成永久（`float.MaxValue`），用来给 `TickBeastForm` 判断爪击是否继续存在（`src/BeastForm.cs:113`、`src/SkillSystem.cs:1184`）。只要玩家在附体时开一次武魂真身（把 `DmgBuffUntil` 覆盖成 25 秒）或用一次 `Transform` 类技能（覆盖成 15 秒），25 秒一到 `TickBeastForm` 就把爪击强行还原成普通空手拳头，即使附体还开着！
  3. **死代码与缩放回弹 Bug**：`BeastForm.cs:79, 99, 151-154` 里还在判断旧版 ID `B3*` 和 `B29~B32`（现行 Boss 魂早就改名叫 `S01~S08` 了，这些分支永远不命中）；`s_formScale` 字段永远是 `1f` 从未赋值（`src/BeastForm.cs:49, 195`），真身结束后调 `RefreshScale` 会把附体体型重置回 1 倍。
  - **【文档与代码不一致】**：`docs/项目交接.md:36` 称 BeastForm 有“攻速加成”，源码里**完全没有攻速加成**。

#### 3.2 武魂真身（Y 键，70 级）
- **实际表现**：达到 **70 级** 按 `Y` 键触发（冷却 10 分钟，持续 25 秒，`src/SkillSystem.cs:1295-1314`）：
  - 伤害 `+60%`（写进 `DmgBuffPct = 0.6f`）、体型 ×1.3；
  - 若为 `beast` 分类：调用 `BeastMorph.ApplyTrueForm`（`src/BeastMorph.cs:195-261`），隐藏玩家模型，把对应原版怪物的 `Visual` 克隆套在玩家身上并缩放到约 2 米高 + 染色（注意：克隆出来的只是静态/独立 Visual，不和玩家骨骼同步动作）；
  - 若不是 `beast` 或变身失败：调用 `SpawnSpirit`（`src/SkillSystem.cs:1249-1292`），在玩家身后 2.2 米浮现一个由 Unity 原生方块/胶囊拼出来的半透明“光剑/光斧”或“球头胶囊身虚影”（可由 `[Soul] TrueBodySpirit` 开关）。
- **【文档与 UI 不一致 + Bug】**：
  - `SkillSystem.TrueBody` 检查的是 **`soul.Level < 70`**（`src/SkillSystem.cs:1297`），但背包面板 `CharSheetPanel.cs:442` 仍写着 **`soul.RingsAbsorbed < 7`**！且 `docs/玩家手册.md:416` 仍写“7 环解锁不是 70 级”。
  - **Boss 武魂（`S01`~`S08`）开真身**：虽然 `SpiritPrefab` 里已经配好了 `S01~S08` 的 8 个 Boss 预制体（`src/SkillSystem.cs:1229-1236`），但 `TrueBody` 和 `ApplyTrueForm` 都硬写了 `soul.SoulCategory == "beast"`，把 `"boss"` 拒之门外；结果 Boss 魂开真身掉进 `SpawnSpirit` 的 `else` 分支，**背后浮现出一把大剑虚影**！

---

### 4. 等级、经验、每 10 级卡级、溢出经验、称号、魂力与回复

- **等级与称号**：1~99 级，每 10 级一称号（魂士 → 魂师 → 大魂师 → 魂尊 → 魂宗 → 魂王 → 魂帝 → 魂圣 → 魂斗罗 → 91+ 封号斗罗，`src/DouluoDalu.cs:1457-1470`）。升级所需经验 = `80 × level^1.35`（`src/DouluoDalu.cs:643-646`）。
- **每 10 级硬卡级**：等级上限 = `min(99, 10 × (已吸魂环数 + 1))`（`src/DouluoDalu.cs:648-653`）。达到当前上限时经验条最多存满 1 级经验，不再升级，必须吸环突破。
- **经验来源与溢出经验**：
  - 击杀经验：`10 + 5 × 怪物原版星级(GetLevel())`（`src/DouluoDalu.cs:1567`）。
    - **【文档/配置描述与代码不一致】**：配置 `CfgXpPerMonsterLevel` 注释写着“M2 起改为按年份”（`src/DouluoDalu.cs:199`），但代码到 v0.81.1 依然按原版怪物星级算，和年份毫无关系。
  - 魂环溢出经验：`年份 × 25 × (10 / max(10, 当前等级))`（`src/DouluoDalu.cs:655-658`），吸收魂环瞬间一次性注入并可连跳多级（不超过新上限）。
  - **【联机死代码 Bug】**：`PatchCharacterDamage.RewardKill`（`src/DouluoDalu.cs:1528-1541`）专门写了给远程联机玩家发 `DdKillReward` RPC 奖励经验/魂环的逻辑，但唯一调用它的 `PatchApplyDamage.Postfix`（`src/DouluoDalu.cs:1626`）在调用前就写了 `if (player != Player.m_localPlayer) return;` —— **把远程玩家全挡在门外了，整套 `DdKillReward` RPC 在联机时根本不可能触发！**
- **魂力与回复**：
  - 上限 = `50 + 等级×2 + 被动魂力 + 魂骨灵韵 + DdBuffs(SpiritMaxFlat)`（`src/DouluoDalu.cs:1007-1010`）。
  - 每秒回复 = `2 × (1 + 等级×0.04 + 魂环×0.10)`（满级满环约 11.7/秒，`src/DouluoDalu.cs:1013-1021`）；存活时每帧回复，升级时回满。
  - **【文档与代码不一致】**：`docs/玩家手册.md:208-211` 仍写固定每秒回 2 点且未提被动/魂骨加成。

---

### 5. 魂环系统（悬浮模式 vs 物品模式、吸收上限、反噬、词缀继承、Jotunn 迁移）

- **掉落与双模式切换**：击杀有年份的怪物 100% 掉魂环（`src/DouluoDalu.cs:1554`）。`[Rings] Mode` 支持两种形态（`src/SoulRing.cs:53-62`）：
  1. **`item`（物品模式，当前代码默认值）**：掉落成 Jotunn 注册的 `DdSoulRing` 真实物品（图标为程序绘制的彩色圆环，名如“魂环·350年”，可捡进背包带走）。客户端组件 `DdRingItemDecorator` 每 2.5 秒扫描 45 米内地面掉落物，给它套上发光地面圆环 + 水平尖刺悬浮魂环 + 3D 年份文字（`src/RingItemVisual.cs:7-48`、`src/SoulRingVisual.cs:12-94`）。
  2. **`floating`（悬浮模式，仅单人可用）**：不进背包，在尸体上方生成一个纯客户端 `DdRingPickup` 物体（同样带地面光环+水平尖刺环+年份文字）。**联机时强制退回 `item` 模式**（`InMultiplayer()` 检测连接数 > 0，`src/SoulRing.cs:42-62`）。
  - **【配置与代码不一致】**：`src/DouluoDalu.cs:236` 默认值是 **`"item"`**，但旁边中文说明写的是 **`floating=悬浮在尸体上方（默认）`**！
  - **【悬浮模式隐患】**：悬浮魂环永不消失（`SpawnTime` 记录了但从不清理），重进世界丢失，且无法带回家存箱子。
- **吸收流程、9 槽上限与反噬**：
  - 按 `G` 键读条 3 秒（无进度条，仅屏幕中心字提示），优先级：**背包魂环 → 3.5 米内悬浮魂环 → 背包魂骨**（`src/DouluoDalu.cs:484-528`）。
  - 9 槽理论上限：`423 / 764 / 1760 / 5000 / 12000 / 20000 / 50000 / 80000 / 100000` 年，可被体质词缀按 `+5%/个`（最高 `+50%`）放大（`src/DouluoDalu.cs:135, 1044-1047`、`src/Affix.cs:257`）。
  - **【重大漏洞：悬浮模式没有超限检查与反噬！】**：物品模式走 `SoulRing.Absorb()`（`src/SoulRing.cs:210-254`），超限会扣 30% 最大生命（最低留 1 血）并保留魂环；而**悬浮模式直接走 `SoulRing.AbsorbYear()`（`src/DouluoDalu.cs:524` → `src/SoulRing.cs:257-285`），完全没有 `year > cap` 判断！** 切到悬浮模式后，1 级第 1 环可以直接白嫖吸收十万年魂环零反噬。
- **词缀继承与魂技授予**：吸收成功后永久累加 `AffixHpPct`、`AffixDmgPct`、`PhysiqueBonus`、8 系抗性（受 `CfgResCap=60%` 封顶），并固定授予 **1 个魂技** + 注入溢出经验（`src/SoulRing.cs:265-272`）。
- **Jotunn 正规物品与迁移**：`JotunnItems.cs`（`src/JotunnItems.cs:21-197`）在 `ZNetScene.Awake` / `ObjectDB.Awake` 与 Jotunn 私有事件里双重保险注册 `DdSoulRing` 和 `DdSoulBone`（含手动补写 `m_namedPrefabs` 哈希以支持联机 ZDO 同步）。`DdItemMigration.Tick()` 每 4 秒扫背包，把老存档里用原版琥珀（`Amber`）假扮的魂环/魂骨无缝替换成正规 prefab（`src/DdItemMigration.cs:14-73`）。
- **冗余代码**：`SoulRing.cs` + `SoulRingVisual.cs` 里存在 **3 个重复的朝向相机脚本**（`DdWorldBillboard` 零使用、`DdBillboard` 零使用、`DdRingBillboard` 实际在用）；`DdRingHalo.Pillar` 从未赋值；`SoulRing.RingVfx` 常量未使用。

---

### 6. 怪物年份、精英怪、20 种词缀与怪物血条样式改造

- **年份与精英生成**：怪物 `Awake` 时（`PatchCharacterAwake`，`src/MonsterYear.cs:601-618`），由 ZDO owner 按所在生态群系配置区间加权随机（`Skew=2.2` 偏向低年份），8% 概率刷成精英怪（走更高年份段、体型 ×1.15、额外 +1~2 条词缀），写入 ZDO（`dd_year`/`dd_elite`/`dd_affix`）供联机同步（`src/MonsterYear.cs:237-368`）。
  - 强度曲线：血量倍率 = `1 + 0.35×log10(年份/10)`、伤害倍率 = `1 + 0.15×log10(年份/10)`，再与词缀倍率相乘，通过 `PatchGetMaxHealth` 与 `PatchScaleDamage` 真实生效（`src/MonsterYear.cs:258-271, 392, 639`）。
  - 死代码：`DdMonsterInit`（`src/MonsterYear.cs:170-182`）写了延迟重试初始化逻辑，但全代码库没有任何地方 `AddComponent<DdMonsterInit>()`。
- **20 种词缀现状（`src/Affix.cs:28-51`）**：
  - 按年份档位刷词缀数（十年 0-1、百年 1-2、千年 2-3、万年 3-4、十万年 4-5，精英 +1-2，上限 6 条）。
  - 真实有效的：4 元素词缀（烈焰/冰霜/雷电/剧毒）给怪物附带 **+15% 对应元素伤害**（`src/MonsterYear.cs:397-404`）、让魂技元素变异并加 20% 伤害（`src/SkillSystem.cs:440, 907`）、玩家继承对应 5% 元素抗；4 物理护甲词缀（铁壁/坚甲/铁鳞/韧皮/木肤）给怪加血、玩家继承对应 5% 物抗；壮硕/再生/锋利/狂怒/沉重/狡诈给怪和玩家加血/攻；迅捷/沉重改怪移速（`×1.2 / ×0.85`）。
  - **【空壳 / 名不副实词缀】**：
    - **`keen`（敏锐）**：怪物血 `0%`、攻 `0%`、移速无、继承全 `0`，**彻头彻尾的空气词缀**（`src/Affix.cs:44`）！
    - **`leech`（吸血）**：怪物只 `+5%` 攻、**怪物不会吸血**，玩家吸环**零继承**（`src/Affix.cs:40`）。
    - **`swift`（迅捷）**：怪物快 20%，玩家吸环**零继承**（`src/Affix.cs:33`）。
    - **`tough`（坚韧） / `giant`（巨力）**：玩家吸环只加 `+5%` 体质上限，没有任何血/攻/韧性继承。
- **怪物血条样式改造**：`PatchGetHoverName` 把名字改成两行（第一行亮色年份 + 浅灰蓝词缀，第二行怪名）；`PatchEnemyHudStyle` 挂在 `EnemyHud.UpdateHuds` 上，把血条整体放大 `1.15×`、血条横向拉宽 `1.6×`、名字上抬 `14px`、警戒/注意图标上抬 `40px`（`src/MonsterYear.cs:41-165`）。视觉效果真实生效且整洁。
- **【联机严重隐患】**：`PatchScaleDamage` 玩家受击分支（`src/MonsterYear.cs:432`）和 `PatchGetMaxHealth`（`src/MonsterYear.cs:625`）只判断了 `if (__instance is Player)`，**没判断 `== Player.m_localPlayer`**！联机时队友在你的客户端上会错用**你的 `SoulState.Local`** 算血量上限、抗性和格挡！

---

### 7. 魂骨系统（6 部位、K 面板、融合/剥离、惩罚、特殊词条）

- **掉落与 6 部位**：击杀 **≥ 10,000 年** 怪物有 **3%** 概率掉落（`src/SoulBone.cs:294-325`），随机头/躯干/左臂/右臂/左腿/右腿 6 部位，使用 Jotunn `DdSoulBone` prefab。
- **基础数值**：每部位基础不同（头偏血 6%/1%，躯干 4%/2%，双臂偏攻 2%/5%，双腿 3%/2%），叠加年份加成：`+min(20%, 年份×0.00025)` 血量、`+min(16%, 年份×0.00017)` 伤害（`src/SoulBone.cs:20-38, 69-90`）。
  - **【配置说明与代码不一致】**：`CfgBoneHpPerYear` 注释写着“4 万年前上限 10%”（`src/DouluoDalu.cs:276`），实际代码封顶是 **`20%`**（8 万年封顶）！
- **8 种特殊词条（`src/BoneSpecial.cs:28-38`）**：按掉落怪物名决定倾向（如狼/冰龙→寒霜，巨魔/石巨人→铁壁，蝙蝠/幽灵→嗜血），数值随年份从 1 倍涨到 **2 倍**（5 万年满）。
  - 全部 **8 种均已真实生效**：火/冰/雷/毒元素增伤（`src/MonsterYear.cs:419-422`；注：`DouluoDalu.cs:816` 注释仍旧写“暂只做显示预留”已过期）、嗜血吸血（`src/DouluoDalu.cs:1491`）、铁壁全抗（`src/MonsterYear.cs:509`）、灵韵加魂力上限（`src/DouluoDalu.cs:1009`）、疾风移速（`SkillCustom.ApplyBoneMove` 每 0.15s 维持 `SE_DdSelfSpeed`，`src/DouluoDalu.cs:603`）。
  - 小代码瑕疵：`BoneSpecial.Value`（`src/BoneSpecial.cs:69-75`）注释说“封顶 2.5 倍”，但 `Clamp(year, 0, 50000)/50000` 最多到 `2.0` 倍，`if (mul > 2.5f)` 永远达不到；`Roll()` 里 `"wraith"` 写了两次（`L87` 和 `L89`），第二个 `"soul"` 分支永远匹配不到怨灵。
- **K 键面板（`BonePanel.cs`）**：6 张卡片展示已装备与背包最好魂骨，支持鼠标点击、数字键 `1-6` 单槽融合/剥离、`R` 键一键融合、顶部拖拽、悬停 Tooltip（`src/BonePanel.cs:360-476`）。
- **【两个必须修的恶性 Bug】**：
  1. **“剥离”直接永久销毁魂骨，不会退回背包！** `Localization.cs:45` 的悬停提示明明写着“左键剥离（**退回背包**，5 秒锁定 + 超重）”，但 `SoulBone.Unequip()`（`src/SoulBone.cs:149-163`）只是从 `soul.Bones` 列表里删掉它，加上 5 秒部位锁定与 5 秒超重（`ApplyOverweight`），**根本没有把魂骨物品放回背包！** 玩家一点剥离，辛辛苦苦刷的十万年魂骨直接灰飞烟灭！
  2. **背包单击魂骨立刻融合，无法移动/存箱/丢弃！** `BoneUIPatches.cs:8-31` 拦截 `InventoryGui.OnSelectedItem` 时注释写着“双击直接融合”，但代码**完全没判断双击或修饰键** —— 只要玩家在背包里左键点一下魂骨（想拖到箱子里或挪格子），就立刻尝试融合并吞掉点击事件！
- **残留死代码**：`SkillSystem.DropBone`（`src/SkillSystem.cs:2036-2060`）是旧版琥珀+中文部位名的掉落代码，现已零调用。

---

### 8. 魂技系统（9 槽、20 定制 vs 18 大类、引导、格挡、地形、动作、音效）

#### 8.1 9 槽结构与学习机制
- **数据规模**：`data/skills.csv` 共 **1,008 条**（56 武魂 × 每武魂 9 主动 + 9 被动 = 504 主动 + 504 被动）。
- **学习规则**：每吸 1 环固定给 1 个魂技（`MaxSkills=9`，主动和被动共享 9 格，`src/SkillSystem.cs:424-527`），55% 概率主动 / 45% 概率被动；首次获得主动技时保底给技能表 1 号槽的招牌技能；名字继承魂环元素/词缀前缀，并记录 `RingYear`（授予该技能的魂环年份）。
- **伤害公式（v0.81.1 真实公式）**：
  $$\text{基础伤害} = (20 + \text{dmg\_scale} \times 35) \times \text{年限倍率} \times (1 + \text{契合度\%}/2) \times \text{武魂倍率}$$
  其中年限倍率 = `1 + min(100%, log10(年份/10) × 10%)`（十年 ×1.0、百年 ×1.1、千年 ×1.2、万年 ×1.3、十万年 ×1.4，`src/SkillSystem.cs:776-786`、`src/SkillCustom.cs:22-33`）。**魂师等级与魂环总数已彻底不再加魂技伤害**（旧参数废弃）。
  - **【文档与代码不一致】**：`docs/数值表.md:72-86` 仍展示旧版“等级+环数”伤害表；`docs/配置说明.md:107` 仍写 `DmgPerRingYear` 有效。
- **按键与换位**：`Z X C V B N M , .` 对应 1~9 槽；冷却按“获得序号 `Order`”存，在 Tab 面板里交换按键位置不重置冷却（`src/SkillSystem.cs:709-725, 826`）。

#### 8.2 三层技能执行链路（真实分派顺序！）
玩家按 `Z~.` 释放主动魂技时，实际执行顺序是（`src/SkillSystem.cs:824-927`）：
1. **第 1 层 — 引导技能（2 个）**：`SkillProjectiles.IsChannelSkill` 只认 **`万剑归宗`** 与 **`斧刃风暴`**（按技能名匹配，`src/SkillProjectiles.cs:89-94`）。
   - `万剑归宗`：无动作、可自由移动（`noAnim=true`），按住每 0.5 秒扣魂力召 1 把飞剑绕身（最多 12 把，直接克隆手持武器模型！），松手全部射向鼠标位置（`src/SkillProjectiles.cs:419-509`）。
   - `斧刃风暴`：有动作、通过 `SkillChannelRoot.cs`（补丁 `Player.TakeInput` 和 `Character.SetMoveDir`）**锁死玩家移动与输入**，每 0.5 秒扣魂力转圈砸伤（目标越少伤害越高，最多 15 秒），松手或再按结束进冷却（`src/SkillProjectiles.cs:512-555`）。
2. **第 2 层 — 20 个手写定制技能（`SkillCustom.cs` + 上面 2 个引导共 20 个）**：
   - 只覆盖了 3 个武魂：**W01 剑（全部 9 个主动）**、**W02 斧（全部 9 个主动）**、**W03 锤（仅 2 个：震地锤、雷霆重击）**（`src/SkillCustom.cs:416-625`）。
   - **【严重 Bug：`W01 剑气斩` 近距离打不出伤害！】**：`剑气斩` 在 `SkillCustom.cs:511` 设置了 `SuppressVanillaDamageUntil = Time.time + 0.9f;` 以屏蔽平砍伤害；`PatchSkillDamageSuppress`（`src/SkillDamageSuppress.cs:14-15`）会拦截玩家在这 0.9 秒内对怪物造成的所有伤害，除非 `SkillCustom.ProjectileHitActive == true` —— **但全代码库没有任何地方把 `ProjectileHitActive` 设成 `true`！** 月牙剑气飞速 20+ 米/秒，0.9 秒已经飞了 18 米，结果 **18 米以内的怪吃到的月牙剑气伤害全部被自己的防平砍补丁吞掉了！**
   - 其他偏差：`W02 狂暴冲锋` 按表应撞树停下并+5米，实际直接瞬移 10~12 米后炸落点周围地形；`W01 剑阵束缚` 按表应减攻速+移速，实际只减移速；`W20 双手斧` 虽然也有 `狂暴冲锋/断筋/战吼/铁壁/嗜血`，但因 `SkillCustom` 写死 `wid == "W02"`，双手斧吃不到定制实现。
3. **第 3 层 — 18 大类通用主动技能（`SkillArchetype.cs`）**：
   - `data/skill_archetypes.csv` 把 **全部 504 个主动技能** 100% 映射进了 0~16 类（`Other` 类为 **0 个**！）。
   - **【文档与代码不一致】**：`docs/魂技大类.md` 与 `SkillSystem.cs:814` 注释都声称“器武魂按大类实现”，但 `SkillArchetype.Cast` **没判断武魂类别，把所有兽武魂和 Boss 武魂也全截走了**！直接导致 `SkillSystem.cs:836-927` 那 90 行老技能逻辑（含 `SoulBuffs`、`W15 BreakRocks`、武魂专属 `line/dash/chain/burst/nova` 与 `SoulSkillFx` 形状特效）**成为 100% 不可达的死代码！**
   - **18 大类逐个核验（真假立判）**：
     - **真生效且体验不错**：`位移`（36 技，真插值位移 5~8m + 障碍截断）、`格挡`（56 技，10 秒内下次格挡必弹反）、`格挡反击`（4 技，必弹反 + 自动反击，注意和 W01 定制 `SkillCounter.cs` 是两套独立系统！）、`近战攻击`（140 技）、`范围伤害`（40 技）、`治疗`（17 技，含 HoT/友方回血）、`吸血`（13 技）、`范围减益`（16 技，8m 减速+易伤圈）、`控制`（53 技）、`地形破坏`（5 技，炸树炸矿，但关键词误伤把 `W15 矿脉感知/矿物精华` 也划进来了！）。
     - **半成品 / 假功能重灾区**：
       - **`召唤`（22 技，`SkillArchetype.cs:338-346`）—— 纯假功能**：只用原版球+胶囊生成一个**不会动、不攻击、不拉仇恨、零伤害的静态发光人形剪影**站桩 6 秒就消失！连 `W16 召唤工坊` 和 `B15 死亡分裂` 也是召出这个假人！
       - **`净化解控`（8 技，`SkillArchetype.cs:348-368`）—— 实战几乎无用**：只清 `SE_DdSlow` 和 `SE_DdSwordField`（只有玩家自己放给怪物的 debuff！），**不解原版的中毒、燃烧、冰霜、焦油、潮湿、寒冷**，PVE 正常打怪解了个寂寞。
       - **`范围增益`（5 技，`SkillArchetype.cs:288-294`）—— 半假功能**：只给自己加（不给队友加），而且挂的两个 Buff 里 `"armor"`（`DdStat.ArmorPct`）**没有任何 Hook 读取，完全无效**，实际只有元素抗性生效。
       - **`嘲讽聚怪`（27 技，`SkillArchetype.cs:317-336`）—— 名不副实**：不改怪物仇恨目标，护甲魂就是周围 10m 群体踉跄，武器魂就是单体踉跄 + 减速。
       - **`远程攻击`（20 技，`SkillArchetype.cs:228-236`）—— 半成品**：飞出的是 0.16m 小发光球，且第 233 行调用 `ApplyStatusByKeywords(player, null, all)` 传了 `null`，**所有远程技能附带的异常状态永远不生效**。
       - **`真身变身`（1 技 `W13 真身迅捷`，`SkillArchetype.cs:409-413`）—— 敷衍项**：不变身也不加速，就给 15 秒 `+30% DmgBuff`（且和兽魂爪击冲突）。

#### 8.3 被动魂技（`PassiveNative.cs`）
- 504 个被动技能通过 `s_Rules`（98 条关键词规则）+ `BaseOf`（25 个 `effect_id`）映射为固定数值加成，公式：`Base × 1.5(ValueScale) × 0.7^(加成类型数-1) × 0.7^(魂环词缀数-1)`（`src/DouluoDalu.cs:929-974`）。
- **真相提醒**：底层真实属性槽只有 **生命% / 伤害% / 全抗% / 8系单抗% / 魂力上限 / 吸血%** 这几项。技能名里花里胡哨的“暴击、攻速、破甲、移速、闪避、背击、反伤、削韧、夜视、寻矿、游泳、攀爬、滑翔、穿墙、团队光环”**全都没有真实机制，全部被悄悄折算成了加血、加伤或加蓝上限**（`src/PassiveNative.cs:19-20, 51-250`），但面板上仍用 `LabelKey` 显示“暴击+X% / 移速+X% / 闪避+X%”。

#### 8.4 动作编排、定格（AnimPin）与音效系统
- **动作链路**：① `data/skill_actions.csv`（从 Excel 同步，全表 1,005 行里**实际只填了 20 行**，其中 8 行还是“无动作”）→ ② `SkillChoreography`（按技能名/武魂/effect_id 自动配 2 段 Trigger + 前冲 + 格挡姿态）→ ③ `SoulSkillFx`（旧版按武魂轮换动作，仅在 `CfgCustomChoreography=false` 或 Trigger 不存在时兜底）。
- **定格与片段循环（`AnimPin.cs`）**：为引导技能写的冻结最后一帧（`hold`）与片段循环（`seg:a,b`）组件，**目前 0 个技能在使用**：
  - `data/skill_actions.csv` 里 `hold` 为 0 行、`seg:` 为 0 行；
  - `SkillProjectiles.cs:338` 为 `万剑归宗` 写的默认 `hold` 分支位于 `if (noAnim) return;` 之后，是**死代码**；
  - `SkillCustomActions.Parse`（`src/SkillCustomActions.cs:132, 148-156`）先全局把英文逗号 `,` 替换成了分号 `;`，导致后面 `seg:0.2,0.8` 根本拆不出逗号，**语法解析器本身就有 Bug**！
- **音效表（`SkillSounds.cs` + `data/skill_sounds.csv`）**：支持原版 sfx prefab、`file:xxx.wav`（16-bit PCM WAV）、`random:...`、`none`，支持 `dd_soundreload` 热重载。框架写得很完整，但目前全表只配了 **12 行**（全是 W01 和 1 条 W02），其中 **`W01|嗜血`** 和 **`W01|铁壁`** 还是写错武魂 ID 的无效条目（`嗜血/铁壁` 属于 W02）。

---

### 9. Buff 与 Debuff 体系（三套并存与打架现场）

目前代码库里同时活着 **三套互不统一的 Buff / Debuff 体系**，互相重叠、互相漏算、甚至同帧互相覆盖：

| 体系 | 所在文件 / 存储位置 | 谁在写它 | 谁在读它（真实生效情况） | 存在的问题与打架点 |
|---|---|---|---|---|
| **第一套：旧直写字段 + `SoulBuffs.cs`** | `SoulState` 里的 24 个 `*Until/*Pct` 散装字段（`src/DouluoDalu.cs:859, 914-926`） | `BeastForm`、`TrueBody`、部分 `SkillCustom`（剑意护体/生命之剑/嗜血/铁壁/剑影步/格挡反击）、`SkillArchetype`（Guard/Counter/Transform） | `MonsterYear.cs`（伤害/抗性/格挡/弹反）、`DouluoDalu.cs`（吸血）、`SkillCounter.cs`（反击）、`SoulBuffs.PatchBuffArmor`（护甲） | ① **`BuffAtkSpeedUntil/Pct` 写了但全代码库零读取（彻底假 Buff）**；<br>② `SoulBuffs.cs` 本体因 `SkillArchetype` 全拦截，几乎不可达；<br>③ `SoulBuffs.ApplyTextBuffs` 漏写 `if (dmg)` 分支会返回空文案；<br>④ `DmgBuffUntil` 同时被兽附体、真身、增幅技能共用，**互相覆盖导致兽武魂中途掉爪**；<br>⑤ `BuffCritPct` 是假暴击（直接加进普通增伤%）。 |
| **第二套：第三批自研 `DdBuffs` / `DdEnemyDebuffs`** | `SoulState.CustomBuffs` 列表 + 挂在怪身上的 `DdAttackSlow`/`DdVulnerable`（`src/DdBuffs.cs`） | `SkillCustom`（剑心通明/剑影步/铁壁）、`SkillArchetype`（SelfBuff/Lifesteal/AoeBuff/Mobility/AoeDebuff/Control）、`dd_buffadd` | `DamagePct`、`CritChancePct/CritDamagePct`（真 2 倍暴击）、`AttackSpeedPct`（改 `Animator.speed`）、`BlockValueFlat`、`PhysResPct/ElemResPct`、`LifestealPct`、`SpiritMaxFlat`、`DdVulnerable`、`DdAttackSlow` | ① **`DdStat.ArmorPct`（护甲%）无人读取（彻底假 Buff！）**，`PatchBuffArmor` 只读第一套旧字段；<br>② **`DdStat.CooldownPct`（冷却缩减）无人读取（彻底假 Buff！）**，`SetCooldown/GetCooldown` 从不读它；<br>③ **`AttackSpeedCapPct` 配置被忽略**，`DdBuffs.Tick` 硬编码 `Clamp(0.3~2.5)`；<br>④ **改 `anim.speed` 三方互掐**：`DdBuffs.Tick` 每 0.15s 强行重设 `anim.speed`，直接打断 `DdTempoScale`（雷霆重击慢动作）和 `DdAnimPin`（定格 `speed=0`）！ |
| **第三套：原版 Valheim `SE_Stats` 状态效果** | `Character.GetSEMan()` 里的克隆状态：`SE_DdSelfSpeed`、`SE_DdSlow`、`SE_DdSwordField`、`Encumbered`（`src/SkillCustom.cs:208-303`、`src/DdBuffs.cs:249-269`、`src/SkillSystem.cs:1960`） | `SkillCustom.ApplySelfStats`、`ApplyBoneMove`、`DdBuffs.Apply("move")`、`DdSwordField`、`DdEnemyDebuffs.ApplySlow`、`SoulBone.Unequip` | Valheim 原版引擎结算移速/超重 | ① **`W01 剑影步` 对同一状态写了两遍**：先调 `ApplySelfStats`，下一行又调 `DdBuffs.Apply("move")`（内部再调一次 `ApplySelfStats`）；<br>② **魂骨疾风移速与技能移速撞车**：两者都用 `SE_DdSelfSpeed`，`ApplyBoneMove` 每 0.15s 检查只要剩余时间 `>1.5s` 就跳过，但技能加速结束后衔接粗暴；<br>③ **`W02 断筋`** 走私有 `SkillCustom.ApplySlow`（只减移速），不走 `DdEnemyDebuffs.ApplySlow`（减移速+减攻速）。 |

- **UI 显示割裂**：HUD 上方的 `BuffLine` 与 Tab 面板状态区调 `DdBuffs.Describe()`（`src/DdBuffs.cs:190-217`）：
  - `W02 铁壁` 同时写了第一套 `BuffBlockUntil` 和第二套 `DdBuffs("block")`，导致 **HUD 上重复显示两条“格挡值 +600”**！
  - 而 `DmgBuffUntil`（真身/兽化）、`BuffArmorUntil`、`BuffResUntil`、`BuffParryUntil`、`BuffCounterUntil` 等旧 Buff 则**完全不显示**在状态行里。
- **【文档与代码不一致】**：`docs/BuffDebuff体系设计_第三批.md` 声称“已在 0.69.0 实现”，里面列出的 `ArmorPct`、`CooldownPct`、`SpiritRegenPct`、`TrueBodyPowerPct`、`Attack.m_speedFactor`、HUD 8 个原版图标行、`DamageCapPct` 等 6 个配置项、以及第一批旧字段迁移，**大部分从未真正实现**。

---

### 10. UI / HUD / 全部面板

| 面板 / 元素 | 源码 | 触发方式 | 实际现状与问题 |
|---|---|---|---|
| **主 HUD（右下 9 技能槽 + 经验条 + 中下魂力条 + Buff 行）** | `src/DouluoHud.cs` | 常驻（开背包时隐藏技能栏/经验条，留魂力条） | **真生效**。原左下角属性文字块**已被彻底删除**，但 `DouluoHud.cs:18-24, 542-580` 仍留着死字段 `panel/line1~4/xpText` 与死方法 `CompactAffix/CompactPassive`，且留着 3 个死配置（`HUD.Left/Bottom/GapAboveHud`）。魂力条复用原版耐力条贴图，满蓝 1.5 秒自动隐藏，遇到埃达条自动上移 30px。 |
| **Tab 背包属性面板（CharSheetPanel）** | `src/CharSheetPanel.cs` | 按 `Tab` 开背包自动贴边 | **真生效，但有 4 处小毛病**：<br>① **乱码**：`L425-428` 把分隔符 `·` 存成了汉字 **`路`**（显示 `CD15 路 魂力 20`）；<br>② **真身解锁条件写错**：`L442` 检查 `RingsAbsorbed < 7`，与 70 级真身逻辑矛盾；<br>③ **漏显物理抗性**：`CompactAffix`（`L448-460`）只显示火/冰/雷/毒，漏了钝/斩/刺/砍 4 系词缀抗性；<br>④ **换位点击双监听**：既挂了 `Button.onClick`（`L105`）又在 `Update` 手写 `HandleSwapClicks()`（`L154`），EventSystem 生效时同一次点击可能既选中又立刻取消。 |
| **觉醒面板（AwakenPanel）** | `src/AwakenPanel.cs` | 首次自动弹 / `P` 键开关 | **真生效**，但 `AwakenPanel.Update`（`L101`）和 `DouluoPlugin.Update`（`L579`）重复监听 `P` 键（存在同帧开关冲突且无视改键配置）。 |
| **魂骨面板（BonePanel）** | `src/BonePanel.cs` | `K` 键开关 | **视觉做得最好**，支持拖拽、悬停提示、1~6 快捷键、R 一键融合；但核心按钮“剥离”背后调的 `SoulBone.Unequip` 会**直接删骨头不退包**。 |
| **F6 动作预览面板（AnimBrowser）** | `src/AnimBrowser.cs` | `F6` 键（`Ctrl+[` / `Ctrl+]` 缩放） | **纯开发工具**：列出 Player Animator 全部 Trigger/Bool，点击播放并复制名字到剪贴板。普通联机玩家完全不需要，误触还会弹框锁鼠标。 |
| **F7 声音预览面板（SoundBrowser）** | `src/SoundBrowser.cs` | `F7` 键（`Ctrl+[` / `Ctrl+]` 缩放） | **纯开发工具**：列出场景所有 `sfx_`/`fx_` 带 AudioSource 的 prefab，点播并复制名字。**还因为默认占了 `F7` 且提前 `return;`，把原来的 F7 调试吸环键彻底顶死了**（`src/DouluoDalu.cs:556-560, 623`）。 |
| **隐藏 F10 测试选武魂窗（DrawSoulPicker）** | `src/DouluoHud.cs:444-485` | `F10` 键（**不受任何配置控制！**） | **高危开发残留（联机超级作弊器）**：窗口标题直白写着“选择武魂（F10 开关，测试用）”，任何玩家按 F10 就能免费白嫖任选 56 个武魂（含 8 个 Boss 魂）；且再次按 `F10` 关闭时**不会把 `UiState.MouseUiOpen` 复原为 `false`**，导致鼠标卡死锁视角！**【文档与代码不一致】**：`docs/项目交接.md:28, 74` 误把 `AwakenPanel` 写成了 F10。 |
| **鼠标自由解锁（CursorFreedom）** | `src/CursorFreedom.cs` | 随 `UiState.MouseUiOpen` 自动触发 | 通过 Jotunn `GUIManager.BlockInput` + `PatchTakeInput` + `Cursor.lockState=None` 实现。缺点是全局只用 1 个 `bool MouseUiOpen`，同时开两个面板再关掉其中一个时，会把另一个面板的鼠标锁回去。 |

---

### 11. 调试、验证与开发辅助功能

- **123 个 `dd_*` 控制台命令（`src/ConsoleCommands.cs`，2,809 行，占全 Mod 代码量 15%！）**：
  - 实际为 **123 次注册 / 121 个不重复命令**（`dd_ringitems` 在 `L183` & `L303`、`dd_dropring` 在 `L185` & `L305` **各重复注册了两次**）。
  - 按用途分类：
    - 状态/信息查看（~28 个）：`dd_state`, `dd_hud`, `dd_skills`, `dd_bonestate`, `dd_resist`, `dd_passives`, `dd_buffinfo`, `dd_buffs`, `dd_weaponinfo`, `dd_shotrate`, `dd_nearest`, `dd_pos`, `dd_speed`, `dd_atkspeed`, `dd_channelstate`, `dd_archetypes` 等；
    - **高危作弊 / 改存档指令（~27 个）**：`dd_give`（直接写着“绕过作弊限制”）、`dd_xp`, `dd_absorb`, `dd_setsoul`, `dd_awaken`, `dd_reroll`, `dd_mastery`, `dd_ring`, `dd_dropring`, `dd_dropringitem`, `dd_spawnring`, `dd_absorbring`, `dd_bone`, `dd_fusebone`, `dd_unequipbone`, `dd_learnskill`, `dd_learnbyname`, `dd_clearskills`, `dd_clearcd`, `dd_spiritfull`, `dd_setspirit`, `dd_buffadd`, `dd_killnearest`, `dd_eat3`, `dd_clearinv`, `dd_setyear`, `dd_affix`；
    - 动作/音效/热重载调参工具（~23 个）：`dd_animui`, `dd_animplay`, `dd_animscale`, `dd_animhold`, `dd_animholdat`, `dd_animseg`, `dd_soundui`, `dd_soundplay`, `dd_soundscale`, `dd_soundreload`, `dd_actionreload`, `dd_archetypereload`, `dd_archexport`, `dd_sfxscan`, `dd_sfxplay`, `dd_swordspeed` 等；
    - 一次性开发期排版/查对象/抓截图残留命令（~43 个）：`dd_labeltest`, `dd_labelinfo`, `dd_hudtree`, `dd_hudbars`, `dd_hudrects`, `dd_showstamina`, `dd_formtest`, `dd_bones`, `dd_scan`, `dd_fxlist`, `dd_dumpitems`, `dd_recipes`, `dd_dumpeffects`, `dd_dumpse`, `dd_members`, `dd_prefabscan`, `dd_creatures`, `dd_se`, `dd_tptree`, `dd_tpback`, `dd_terrain`, `dd_terrainhit`, `dd_settest`, `dd_equiptest`, `dd_invopen`, `dd_invclose`, `dd_ringdebug`, `dd_yearstat`, `dd_cleanup` 等；
    - 自动化测试（2 个）：`dd_selftest`, `dd_verify`。
  - **【联机严重安全问题】**：**全部 123 个命令的 `isCheat` 参数都是 `false`！** 也就是说你把 Mod 打包发给朋友联机，任何朋友打开 F5 控制台输入 `dd_give Flametal 999`、`dd_xp 999999`、`dd_killnearest`、`dd_setsoul S07`，**不需要开启 `devcommands` 也不用房主权限，直接秒刷神装和满级！**
- **F7 / F8 / F9 调试快捷键（`src/DouluoDalu.cs:610-632`）**：
  - `[Debug] EnableDebugKeys` **默认值竟是 `true`**！普通玩家按 `F8` 直接白嫖 `+5000 经验`，按 `F9` 直接满蓝！
  - `F7` 模拟吸 500 年魂环因为被 `SoundBrowser`（同为 `F7`）抢先拦截并 `return;`（`src/DouluoDalu.cs:556-560`），默认配置下根本按不出来。
- **启动自检 `SelfTest`（`src/DouluoDalu.cs:675-788`）**：20 多项纯数学/解析断言，默认每次开游戏自动跑一遍写日志（`RunSelfTest=true`），轻量无害。
- **通宵自动验证 `SelfVerify`（`src/SelfVerify.cs`，791 行，`dd_verify [section]`）**：10 个分组的运行时快照-修改-还原验证。
  - **隐患**：`Deep` 分组里的第 7 项测试（`src/SelfVerify.cs:704, 710`）在 **Unity 主线程里调用了 `Thread.Sleep(1500)` + `Thread.Sleep(1200)`**，不仅会直接卡死游戏画面 2.7 秒，而且主线程睡着期间 `DdSwordField.Update()` 根本不会跑，测试本身逻辑就是自相矛盾的。

---

## 三、问题汇总清单

### A. 明显重叠或过度复杂的设计（合并 / 简化候选）

1. **三套 Buff / Debuff 体系并存打架**（最优先整理）
   - 现状：`SoulState` 24 个散装字段 + `SoulBuffs.cs`、自研 `DdBuffs.cs`、原版 `SE_Stats` 三套各自为政，导致攻速改 `Animator.speed` 三方互掐、护甲/CD 假 Buff、铁壁 HUD 重复显示、兽武魂中途掉爪。
   - 建议：**废除 `SoulBuffs.cs` 与散装临时字段**，把所有临时增幅统一收进 1 套精简的 `DdBuffs`（只保留真有 Hook 的属性，删掉假属性），`BeastForm` 独立管爪击状态不再借用 `DmgBuffUntil`。
2. **魂环双模式（`floating` 悬浮 vs `item` 物品）并存**
   - 现状：联机已经强制 `item` 模式，且 `item` 模式在地上同样有发光尖刺魂环和年份文字；`floating` 模式只剩单人用，还漏了超限反噬检查、不能存包、重进就丢。
   - 建议：**只保留 `item` 物品模式**（把“吸环”流程彻底统一到唯一入口），砍掉 `DdRingPickup` 悬浮分支，单人联机体验完全一致。
3. **主动魂技四层叠床架屋（引导 + 20 定制 + 18 大类 + 90 行死掉的旧逻辑）**
   - 现状：`SkillSystem.CastSkill` 的旧分支和 `SoulSkillFx` 已被 `SkillArchetype` 100% 架空；`SkillArchetype` 18 个大类里有 5~6 个是假功能或名不副实（召唤假人、无效净化、无效范围护甲、无状态远程、假嘲讽）；`SkillCounter.cs` 和 `SkillArchetype.DoParry` 做了两套格挡反击。
   - 建议：**删掉 `SkillSystem.CastSkill` 死代码与 `SoulBuffs.cs`**；把两套格挡反击合二为一；把 18 大类精简为 8~10 个“每个都真有效、真好玩”的扎实大类（砍掉/重做召唤假人、只清自己技能的净化、空壳真身变身）。
4. **动作系统三层叠加 + 未启用的定格组件**
   - 现状：`SkillCustomActions`（只填了 20 行）+ `SkillChoreography` + `SoulSkillFx` + `AnimPin`（0 行使用，且 `seg:` 解析坏了）。
   - 建议：确定是否还打算手工填完 1,008 行 Excel 动作表；如果只精雕细琢核心武器，保留 `SkillChoreography` + 简洁覆盖表，先把没用的 `AnimPin` 拆出去。
5. **三套朝向相机组件 + 两套旧版掉落/预制体残骸**
   - 现状：`DdWorldBillboard` / `DdBillboard` / `DdRingBillboard` 三个功能一样的脚本；`SoulWeaponPrefabs.cs` 整文件几乎死代码；`SkillSystem.DropBone` 旧版琥珀掉落死代码；`DouluoHud.cs` 残留旧左下角面板死代码；`DdMonsterInit` 死组件。
   - 建议：一轮代码大扫除直接清理干净。
6. **被动魂技“假标签真折算”**
   - 现状：504 个被动写着夜视/穿墙/滑翔/闪避/暴击/移速，底层全折算成 HP%/DMG%/抗性/蓝上限，玩家看着面板会产生预期落差。
   - 建议：要么面板直接诚实标注实际加的属性，要么精简被动池，只做真正实现的属性维度。

---

### B. 疑似鸡肋或仅开发期残留的功能（砍掉 / 隔离候选）

| 序号 | 功能 / 代码 | 源码位置 | 现状诊断 | 建议 |
|---|---|---|---|---|
| 1 | **F10 隐藏选武魂作弊窗** | `src/DouluoHud.cs:444-485` | 不受任何配置开关保护，联机人人可按 F10 免费切 56 武魂，按 F10 关还会卡死鼠标 | **立刻砍掉**（测试走控制台命令即可） |
| 2 | **123 个零权限 `dd_*` 控制台命令** | `src/ConsoleCommands.cs` | 全部 `isCheat=false`；其中 40+ 个是一次性排版/抓图残留，还有 2 个重复注册 | **瘦身 + 隔离**：作弊类设 `isCheat=true`，一次性开发探测命令（如 `dd_hudtree`/`dd_eat3`/`dd_tptree`/`dd_tpback`）删除或归入 `#if DEBUG` |
| 3 | **默认开启的 F7/F8/F9 调试键** | `src/DouluoDalu.cs:217, 610-632` | 默认 `EnableDebugKeys=true`，玩家按 F8/F9 白嫖经验回蓝；F7 还被 F7 声音面板撞死 | **默认值改 `false`**（或合并进调试构建） |
| 4 | **F6 动作浏览器 / F7 声音浏览器** | `src/AnimBrowser.cs`, `src/SoundBrowser.cs` | 纯给开发者挑素材复制名字的内部工具，占用了玩家常用功能键 F6/F7 | **默认热键改为 `KeyCode.None`**（需要调表时自己再开），不打扰联机朋友 |
| 5 | **局部兽化长尾巴（MorphTail）** | `src/BeastMorph.cs:142-158` | 3 节粗糙原生胶囊，朝向没调好，默认关着 | **砍掉** |
| 6 | **召唤类大类（22 个技能）** | `src/SkillArchetype.cs:338-346` | 召出一个球头胶囊身的静态假人站桩 6 秒，零互动零伤害 | **砍掉该分类**（改归入范围伤害/增益）或以后真做召唤物 |
| 7 | **净化解控类大类（8 个技能）** | `src/SkillArchetype.cs:348-368` | 只清玩家自己放的 `SE_DdSlow`，不清原版毒/火/冰/焦油，实战 0 作用 | **改清原版异常状态**，否则就是纯鸡肋 |
| 8 | **空壳词缀“敏锐”与半空壳“吸血/迅捷”** | `src/Affix.cs:33, 40, 44` | “敏锐”对怪对人全 0 效果；“吸血”怪不吸血人零继承 | **补效果或直接删掉“敏锐”** |
| 9 | **`AnimPin.cs` 动作定格/片段循环** | `src/AnimPin.cs` | 当前 0 个技能使用，且 `seg:` 配置解析已坏 | **暂砍或修复后按需引入** |
| 10 | **`SoulWeaponPrefabs.cs` 方案 A 预制体层** | `src/SoulWeaponPrefabs.cs` | 除 1 个兜底视觉方法外整文件已被放弃 | **删掉废弃代码**，把 15 行兜底视觉迁走 |
| 11 | **过期的 `docs/玩家手册.md` 随 zip 分发** | `docs/玩家手册.md`（v0.5.0/0.58） | 打包进发布 zip 发给朋友，但里面一半以上内容和 v0.81.1 是反的（如说不需要 Jotunn、说 7 环开真身、说洗练留魂技） | **发布前务必重写或精简为准确手册** |

---

### C. 107 个配置项里的死配置与不一致项（逐条审计）

通过静态扫描 `src/DouluoDalu.cs` 全部 **107** 个 `ConfigEntry` 定义及其在全部 43 个 `.cs` 文件中的每一次引用，审计结果如下：

#### C.1 彻底零引用的死配置（8 项，改了绝对无效）

| # | 配置分组 & 键名 | 字段名 & 绑定行号 | 默认值 | 原因说明 |
|---|---|---|---|---|
| 1 | `[HUD] Left` | `CfgHudLeft` (`src/DouluoDalu.cs:208`) | `20f` | 左下角 HUD 面板已删，全代码库 0 引用 |
| 2 | `[HUD] Bottom` | `CfgHudBottom` (`src/DouluoDalu.cs:209`) | `150f` | 同上，0 引用 |
| 3 | `[HUD] GapAboveHud` | `CfgHudGap` (`src/DouluoDalu.cs:210`) | `10f` | 同上，0 引用 |
| 4 | `[Skills] DmgPerLevel` | `CfgSkillDmgPerLevel` (`src/DouluoDalu.cs:280`) | `2f` | 代码已标“已废弃”，0 引用 |
| 5 | `[Skills] DmgPerRing` | `CfgSkillDmgPerRing` (`src/DouluoDalu.cs:282`) | `10f` | 代码已标“已废弃”，0 引用 |
| 6 | `[Skills] DmgPerRingYear` | `CfgSkillDmgPerYear` (`src/DouluoDalu.cs:283`) | `25f` | 代码已标“已废弃”，0 引用（但 `docs/配置说明.md:107` 仍称其有效） |
| 7 | `[Skills] PassiveBonusPct` | `CfgPassiveBonus` (`src/DouluoDalu.cs:286`) | `4f` | **未标废弃的隐形死配置**：已被 `PassiveNative.cs` 取代，0 引用 |
| 8 | `[Buffs] AttackSpeedCapPct` | `CfgBuffAtkSpeedCapPct` (`src/DouluoDalu.cs:301`) | `100f` | **未标废弃的隐形死配置**：`DdBuffs.Tick` (`src/DdBuffs.cs:152`) 硬编码上限 `2.5f`(+150%)，根本没读此项，0 引用 |

#### C.2 实际不可达 / 假生效的“僵尸配置”（7 项）

以下 7 项只在 `SoulBuffs.cs` 中引用；由于 `data/skill_archetypes.csv` 已将全部 504 个主动技归入 0~16 类（`Other` 为 0），`SkillSystem.CastSkill` 的 `SoulBuffs` 路径在正常游戏中**永远不会被执行**，因此这 7 项配置在实战中全部处于**僵尸失效状态**：

| # | 配置分组 & 键名 | 字段名 & 绑定行号 | 默认值 | 额外问题 |
|---|---|---|---|---|
| 9 | `[Skills] BuffSeconds` | `CfgBuffSeconds` (`src/DouluoDalu.cs:290`) | `12f` | 仅 `SoulBuffs.cs` 读；`DdBuffs` 用自己写死的 `BaseSeconds` |
| 10 | `[Skills] BuffNextAttackPct` | `CfgBuffNextPct` (`src/DouluoDalu.cs:291`) | `60f` | 仅 `SoulBuffs.cs` 读；定制技能 `剑影步` 自己硬编码 `60f * mul` |
| 11 | `[Skills] BuffCritPct` | `CfgBuffCritPct` (`src/DouluoDalu.cs:292`) | `25f` | 仅 `SoulBuffs.cs` 读；且是折算成平伤的假暴击 |
| 12 | `[Skills] BuffAttackSpeedPct` | `CfgBuffAtkSpeedPct` (`src/DouluoDalu.cs:293`) | `20f` | **双重死亡**：不仅 `SoulBuffs` 路径不可达，写入的 `soul.BuffAtkSpeedPct` 全代码库也零读取 |
| 13 | `[Skills] BuffArmorPct` | `CfgBuffArmorPct` (`src/DouluoDalu.cs:294`) | `20f` | 仅 `SoulBuffs.cs` 读；`DdBuffs("armor")` 不走它 |
| 14 | `[Skills] BuffResPct` | `CfgBuffResPct` (`src/DouluoDalu.cs:295`) | `15f` | 仅 `SoulBuffs.cs` 读 |
| 15 | `[Skills] BuffDamagePct` | `CfgBuffDmgPct` (`src/DouluoDalu.cs:296`) | `20f` | 仅 `SoulBuffs.cs` 读（`ApplyTextBuffs` 里还漏了处理 `dmg`） |

#### C.3 与代码行为、注释或文档明显不一致的配置项（10 项）

| # | 配置分组 & 键名 | 绑定行号 | 不一致点详情 |
|---|---|---|---|
| 16 | `[Rings] Mode` | `src/DouluoDalu.cs:236` | 默认值填的是 `"item"`，但同行的说明文字写“**`floating=悬浮在尸体上方（默认）`**”；且联机时强制退回 `item`。 |
| 17 | `[UI] SoundBrowserKey` vs `[Debug] EnableDebugKeys` | `src/DouluoDalu.cs:217, 234` | 两者默认都占 **`KeyCode.F7`**，声音面板在 `Update` 前面截胡并 `return;`，导致调试键说明里的“F7 吸环”默认永远按不出来。 |
| 18 | `[Awaken] Key` | `src/DouluoDalu.cs:220` | 虽支持自定义按键，但 `AwakenPanel.cs:101` 硬编码了 `Input.GetKeyDown(KeyCode.P)`，改键后 `P` 键仍能触发，不改键则两边重复监听。 |
| 19 | `[Leveling] XpPerMonsterLevel` | `src/DouluoDalu.cs:199` | 说明写“**M2 起改为按年份**”，代码实际仍乘 `victim.GetLevel()`（原版星级 1/2/3，`src/DouluoDalu.cs:1567`）。 |
| 20 | `[SoulBone] HpPerYear` | `src/DouluoDalu.cs:276` | 说明写“**4 万年前上限 10%**”，实际代码封顶是 `Mathf.Min(20f, Year * perYear)`，即 **8 万年上限 20%**（`src/SoulBone.cs:25`）。 |
| 21 | `[Affixes] ResistCap` | `src/DouluoDalu.cs:238` | 默认 `60f`，但只封顶了魂环抗性与被动抗性的**各自累加**；真正受击减伤时 `MonsterYear.cs:453` 用硬编码 `0.8f`(80%) 封顶两者的和，全抗用硬编码 `0.5f`(50%) 封顶，实际单系上限最高能到 80% 而非 60%。 |
| 22 | `[UI] HideHudInInventory` | `src/DouluoDalu.cs:212` | 说明写“隐藏左下角 HUD 属性面板”，实际左下角早已删除，它现在隐藏的是**右下角 9 格技能栏和经验条**（`src/DouluoHud.cs:402-406`）。 |
| 23 | `[Soul] BeastFormCooldown` | `src/DouluoDalu.cs:308` | 代码在 `BeastForm.cs:90, 136` 硬写了 `Mathf.Min(1f, ...)`，玩家把配置改成大于 1 秒（比如 10 秒）会被静默截断成 1 秒。 |
| 24 | `[Soul] TrueBodySpirit` | `src/DouluoDalu.cs:305` | 说明仍写“关闭可避免一条 CharacterAnimEvent 报错”，但现在 `SpawnSpirit` 早就改成纯程序几何体不会触发该报错，且只对非兽武魂生效。 |
| 25 | `[Mastery] PerHit` | `src/DouluoDalu.cs:303` | 仅对 `W01~W10` 与 `W19~W21` 生效，其余 43 个武魂（含全部兽魂、Boss 魂、护甲/盾/工具）命中完全不触发此配置。 |

> **附：`docs/配置说明.md` 严重滞后**（停留在 v0.66.3，仅记录了约 77 项，漏掉了现行 107 项里的 30 项：包括全部 9 个 `[Years]` 群系范围、`[Rings] Caps`、`[Affixes] CountsByTier`、`[UI] AnimBrowserScale/SoundBrowserKey/SoundBrowserScale`、`[Skills] YearMulStepPct/YearMulMaxPct/PersistCooldowns`、`[Buffs] Enabled/CritCapPct/AttackSpeedCapPct` 等）。

---

## 结语：给「尘」的优先裁决建议

在动手改任何新内容前，建议优先按下面顺序做一次“减法 + 止血”：
1. **先止血 6 个真影响玩与联机的恶性 Bug**：① 魂骨剥离销毁骨头 & 背包单击误融合；② Boss 武魂（S01~S08）开不了武魂/放不了技能/真身出大剑；③ W09 拳武魂放不了技能；④ W01 剑气斩近距离自吞伤害；⑤ 联机安全（砍 F10 选武魂、关默认 F8/F9、给作弊 `dd_*` 加 `isCheat=true`）与联机多人错读本地 `SoulState.Local`/远程击杀 RPC 死代码；⑥ 弓弩 `ApplySoulStats` 污染原版共享 `Attack`。
2. **再拍板 5 个核心设计取舍**：① 魂环只留 `item` 模式砍掉 `floating`；② 三套 Buff 合并为一套；③ 18 技能大类瘦身砍假功能（召唤假人/无效净化）；④ F6/F7 开发面板和冗余 `dd_*` 命令隔离出正式游玩；⑤ 统一清理 15 个死/僵尸配置项与重写发给朋友的《玩家手册》。
