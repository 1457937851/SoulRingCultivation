# v1.0 角色存档 Schema 版本化、S1 分键存储与引用式数据推导

> ⚠ **已被世界存储（1.1.0）部分取代（2026-12-19 B11 文档批，横幅仅追加、原文一字不动）**：本文是 1.0 时代「角色存档 Schema 版本化 + S1 分键存储」的决策留档。1.1.0 起玩家魂数据载体从角色 `.fch` 的 `Player.m_customData` 搬到**世界存档** `<世界存档>/DouluoDalu/world_profiles.json`（每人 `data` 子对象仍是本文定义的 S1 15 键布局，schema 仍 3；`food` 魂肴族另立子对象），角色侧只剩 `dd_food_quickbar` + `dd_legacy_purged` 标记 + food 工作投影键；见 `.scratch/mp-world-store/spec.md` v2.1 与 `docs/参数契约.md` §25。

Status: accepted

我们决定从 v1.0 起在 `Player.m_customData` 引入显式版本号 `dd_schema_version = "1"`（并为封存魂环、魂骨物品扩展数据附加轻量化版本标识），采用 **S1 规范化分键登记格式**（零反射、纯文本/数值直读直写），将已吸魂环的原始 `[槽位 + 年份 + 词缀ID]` 与已学魂技的身份引用作为唯一持久化真相源，并在读档入口建立带“高版本只读防覆盖保护”的 `SchemaMigrator`；对没有 `dd_schema_version` 的 v0.81.1 开发期残留测试档不背负旧迁移包袱，直接重置为未觉醒初始状态。

## Context & Constraints

- **v0.81.1 无版本存储结构缺陷**：
  - 当前 `SoulState.Ensure` 散装读取 26 个无版本号的 `dd_*` 键，历史重构（如删除 `W14` 鞋子）只能硬编码补丁；
  - `dd_ring_years` 仅记录年份，各魂环带出的词缀明细在吸收后即丢失，结果被直接烘焙进 `dd_affix_hp` / `dd_affix_dmg` / `dd_phys` / `dd_res_*` 12 个累计键中——导致 UI 重构无法展示每一环的词缀明细，且后续调整词缀数值对已吸收的老角色无效；
  - `dd_skills` 将 `DmgScale`、`Cd`、`Spirit`、`EffectId` 等平衡数值快照直接写死进 `.fch` 角色文件，导致数据表 `data/skills.csv` 迭代更新（包括即将开展的 Ticket 09 原语升级）无法自动作用于现有存档角色；
  - 联机分发给朋友后可能出现“朋友未及时更新 Mod 却进入新版本房主世界或加载新版本存档”的跨版本读写风险。
- **Valheim 宿主与单 DLL 约束**：产物必须保持 `netstandard2.1` 且零第三方运行时依赖（不可引入 `Newtonsoft.Json` / `System.Text.Json`），且编解码器需驻留 `src/Core/`（零 Unity 引用）供 `xUnit` 毫秒级往返单测。

## Considered Options

1. **S2 单键全量 JSON 字符串包（例如 `dd_profile_json`）**：在 `DataContractJsonSerializer` 或手写 JSON 下将全部字段塞入单一键。在 Mono/Unity 环境下对成员重命名/缺失字段容错更脆弱，且单处格式损坏即可导致整份角色档案连带丢失。
2. **保留 `dd_affix_hp` 等累加字段与 `dd_skills` 数值快照**：看似读取最快，但会永久锁死已建成角色的数值，无法修复数值膨胀或切换 Ticket 09 原语化数据表，也无法还原 9 环各自的词缀明细。
3. **编写完整的 v0.81.1 → v1.0 兼容迁移器**：项目当前处于单人测试期、无须保留的正式玩家存档，维护无版本脏数据的猜测迁移逻辑纯属永久技术债。

## Consequences

- **S1 规范化分键布局**：`Player.m_customData` 按职责清晰分键存储（如 `dd_schema_version`、`dd_level`、`dd_exp`、`dd_spirit`、`dd_soul_id`、`dd_soul_category`、`dd_model_tier`、`dd_mastery`、`dd_rerolls`、`dd_rings`、`dd_skills`、`dd_bones`、`dd_cd`），全部采用 `CultureInfo.InvariantCulture` 与转义安全的纯 `Core` 编解码器 `SoulSaveCodec` 读写，删除冗余的 12 个 `dd_affix_*` / `dd_res_*` / `dd_phys` 累加持久化键以及过时的 `dd_soul_name`。
- **引用式存储与实时推导**：
  - **已吸魂环（`dd_rings`）**：持久化 `[Slot, Year, AffixIds]` 列表；每次读档及吸环时由当前 `AffixCatalog` 实时重算 `AffixHpPct`、`AffixDmgPct`、`PhysiqueBonus` 与 8 系抗性（Single Source of Truth）。
  - **已学魂技（`dd_skills`）**：仅持久化技能身份与出处（`WuhunId`、`SkillId/Name`、`Slot`、`Order`、`RingYear`、`Element`、`AffixCount`、`Prefix`），战斗倍率、冷却、魂力消耗、被动加成与原语组合一律在运行时查当前数据表；若未来技能改名或下线，由安全回退表映射而不会崩溃。
- **严格的版本边界与防坏档保护**：
  - `savedVersion < 1`（无 `dd_schema_version` 的 v0.81.1 测试遗留键）：直接清理重置为 v1.0 未觉醒魂师并记录警告日志；
  - `1 <= savedVersion < CurrentSchemaVersion`（v1.0 发布后的未来升级）：经 `SchemaMigrator` 步进执行 `v1 → v2 → ...` 纯函数迁移并先校验再落盘；
  - `savedVersion > CurrentSchemaVersion`（旧版客户端读取新版存档）：进入**保护性只读拒绝覆盖模式**，阻止 `Save()` 回写并向玩家弹窗提示升级 Mod。
- **角色持久化 vs 玩家 ZDO 彻底隔离**：`.fch` 存档保存完整养成状态；玩家联机 `ZDO` 仅按 ADR-0002 写入轻量展示位（血量倍率、开武魂标志、已吸魂环年份列表、兽化/真身状态位），两者不共用序列化格式。
