# 魂环修炼 AI 辅助创作外放包（schema 包）

本包把「自定义技能定义（SkillDefV3）」的完整书写规范打包成 4 个纯数据文件（JSON + Markdown，零网络零依赖），
供玩家把规范喂给自己选用的对话 AI，让 AI 按规范直接生成技能定义 JSON（即「技能码」），再回游戏内导入。
AI 生成的是**数据定义**（非脚本、不在游戏内执行任何代码），导入 = 解码 → 编辑器双闸 lint 预检（黄非拦截）→ 填编辑器不落地；
保存即投稿时服务器侧净化钳制（ClampInPlace）+ 写门重判，钳制结果玩家可见（提示）。

> 本包由 `src/Core/SkillSchemaExporter.cs` 从 04 单元数据真源自动生成（单一真源，随版本同步），勿手改；
> 再生成命令：GateTool `gen-schema-pack <仓库根> <DouluoDalu.Core.dll 路径>`（`--check` 只校验不写盘）。

## 1. 文件清单

| 文件 | 作用 |
|---|---|
| schema.json | JSON Schema（draft 2020-12 方言）+ 枚举/prefab 白名单 + 预算规则 |
| vocabulary.md | 参数词汇表：字段表/参数键表/白名单/per-kind 必需键/预算规则 |
| examples.json | 3 个模板示例（规范化技能定义 JSON） |
| README.md | 本文件：如何喂 AI + prompt 模板 + 版本说明 |

## 2. 如何喂 AI

1. 把 schema.json、vocabulary.md、examples.json 三个文件的**全文**粘贴给对话 AI（一次全贴即可，无顺序要求）。
2. 用下面的 prompt 模板提出需求（中文或英文均可）。
3. AI 输出技能定义 JSON 后，**不要信任**——复制回游戏，导入时双闸逐字段 lint 预检（黄非拦截；含积分硬上限红 budget_over），
   保存即投稿时服务器侧净化钳制（ClampInPlace）+ 写门重判，钳制结果玩家可见（提示）。

## 3. prompt 模板

```text
你是 Valheim《魂环修炼》mod 的技能设计助手。我已提供 SkillDefV3 的 JSON Schema、
参数词汇表与模板示例。请只输出一个规范化的技能定义 JSON（对象，键序按 schema 的 properties）。
要求：skill_id 用 dd_custom_ 前缀的独立命名（不要写成 {武魂}_{A|P}{槽位} 这类基线形态，也不要与已有技能重名）；wuhun_id 用我指定的武魂；school 是六系之一
（强攻/敏攻/控制/防御/辅助/治疗）；所有枚举取值只许用 schema 白名单内的值；
参数键只许用 vocabulary.md 第 3 节列出的键；不要编造不存在的键或值。
我的需求：{在这里用一句话描述想要的技能，例如：单体高爆发火球，命中后减速敌人 3 秒}
```

## 4. 书写要点（与治理闸同口径）

- 每个字段可省略：省略 = 用 schema 中该字段的 default（缺省值）。
- 必填（lint 红拦截）：skill_id（非基线形态，建议 dd_custom_ 前缀；与基线/同库撞名另判红）、wuhun_id（归属武魂）、name（技能名）；主动技还必须填 school（六系）。
- 枚举取值只看 schema 白名单（x-enum-whitelists）与词汇表第 2 节；写错 = 红。
- targeting 白名单末尾的 `none` 与 delivery 白名单里的 `none` 都 = 阶段缺失（卡片流不完整），04 lint 判红，AI 不要选；
  delivery 白名单在 `none` **之后**还追加了第 11 项 `swing_launch`（挥砍释放）——那是正常形态、不是哨兵（序数稳定优先于「末尾是 none」）；
  白名单项数比 spec 旧口径（瞄准 8 / 投送 9）多出来的就是 `none`（两处各一个）与 `swing_launch`（delivery 一个）。
- 参数键只看词汇表第 3 节；每种 payload kind / delivery shape 的必需键见词汇表第 4 节，缺键 = 红。
- 预算（积分制，G28 已退役）：净分 = 剩余积分，可为负；剩余积分 < 0 = 红（保存 / 投稿 / 分享码导入拦截；施放不拦）；公式真源 = SkillForgeIntegralRules，完整公式见 vocabulary.md 第 5 节。
- def_version 请写当前值（见下方版本说明）；旧值读入走迁移器。
- JSON Schema 的权威语义 = 游戏内 04 lint；本包的 schema 是**描述性**文档（不设 required/additionalProperties 硬卡），
  最终判定以导入时的 lint 三色为准。

## 5. 示例说明

- examples.json 内 3 个示例（武器陨石/雷域处决/连锁雷链）全部通过 04 lint（xUnit 锁定），可作结构范本。
- 示例的 wuhun_id 填了占位值 `w01`，真实创建时换成玩家武魂；teaching_notes 讲解各示例的示范点。

## 6. 版本说明

- 外放包版本（x-schema-pack-version）：1。
- def_version 当前值：**3**（真源 SkillDefV3Migrator.CurrentDefVersion；新生成定义请写此值；字段缺省 1 只读 ≥1）。
- 本包随 04 元数据/枚举真源同步：真源加值而本包未重生成时，xUnit 锁与 GateTool --check 会红。

## 7. 导入与投稿链路（已实装：15a 导入 + v3.2 第 6 步保存即投稿）

- 导入（分享码 → 编辑器）：base64 解码 → 编辑器双闸 lint 预检（04 lint 三色，黄非拦截）→ 治理档 lint
  （skill_id 基线形态判红）→ 填编辑器（只填不落地，不入池）；导入零钳制——lint 预检不截断任何数值。
- 保存即投稿：房主/单人直接走 14 治理写服务（结构 → lint（含积分硬上限红 budget_over）→ limits → 入册 → 本地库写回，
  判据 = 积分剩余 < 0 ⇒ lint 红拒收，真源 SkillForgeIntegralRules）；客机先落本地库（作品保留）再投稿 RPC，服务器复用同一写门管线重判，
  回执经消息提示（投稿被拒不删本地作品）；保存即投稿时服务器侧净化钳制（ClampInPlace）+ 写门重判，
  钳制结果玩家可见（提示）。
- 审核队列已砍：投稿即入池、全服可见；房主事后可下架（被下架技能已学玩家施放会被快照门禁拒绝）。
- 技能码无信任豁免：AI 乱填 → lint 预检红拦黄非拦截 + 写门红字拒收/预算红字（玩家可见，说人话 + 建议值）；
  已入册定义由服务器侧净化钳制（ClampInPlace）+ 写门重判兜底，钳制结果玩家可见（提示）。

## 8. 零网络承诺

- 本包 4 个文件均为纯本地数据（JSON/Markdown），不含任何网址/网络记号；喂 AI 不需要本包联网。
- mod 本体亦零网络：AI 在 mod 外部由玩家自行选用。
