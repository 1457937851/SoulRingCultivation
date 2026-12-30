# 魂环修炼（DouluoDalu） · Soul Ring Cultivation

> ⚠️ **本 Mod 由 AI 全程开发** · This mod is developed entirely by AI

<details open>
<summary>🇨🇳 中文</summary>

**把武魂、魂环、魂技、魂骨与武魂真身搬进英灵神殿**——觉醒武魂、猎杀带年份的魂兽、吸收魂环突破等级上限，一路练到封号斗罗。

## 1. 武魂系统

在出生点附近的武魂祭坛按 **E** 免费觉醒，共 56 种武魂：器武魂召唤武器/护甲，兽武魂附体变身，稀有 Boss 武魂附体化本体。用腻了还能洗练换新。

- 觉醒三选一：随机全池（47% 器 / 47% 兽 / 6% Boss）、定向器武魂、定向兽武魂，全免费。
- 器武魂：按 **U** 召唤魂绑武器/护甲/工具，数值随等级、魂环、契合度成长。
- 兽武魂：按 **U** 附体，按等级获得成长加值；36 只兽/Boss 武魂各有专属物种被动。
- Boss 武魂：8 只原版 Boss，低概率出现，不必先打败它。
- 洗练：木材×10 + 石头×10，随机换新（可能出 Boss），代价是清空魂环魂技、等级钳回 10。
- 契合度：多打怪、长期用同一武魂会涨契合，最高约 +50% 伤害。

![武魂觉醒仪式面板](images/awaken.png)

## 2. 等级与魂力

魂力等级 1–99，每 10 级一道坎，必须吸一个魂环才能继续升级；吸满 9 环才解锁 99 级上限。魂力是施放技能的消耗资源，会持续自动回复。

- 等级上限由已吸魂环数决定：0 环 10 级、1 环 20 级……9 环 99 级。
- 经验来自击杀、吸收魂环与采集，低级吸高年份环能连跳多级。
- 魂力上限随等级成长、升级回满；魂技消耗魂力，战斗/脱战双速率自动回魂。

## 3. 魂环系统

击杀带年份的怪物 100% 掉落魂环（琥珀外观），按 **H** 吸收，等待约 3 秒进槽。魂环年份越高加成越高，9 个魂环位同时就是 9 个魂技位。

- 年份六档：十年/百年/千年/万年/十万年/百万年，各配一种颜色。
- 越级强吸会触发 4 轮灵魂震荡，扛过才进槽，溢出年份转成常驻魂力上限。
- 每吸 1 环自动习得 1 个魂技；万年以上怪物还有概率额外掉魂骨。

![角色页：魂环预览 3×3](images/charsheet-rings.png)

![全部魂环样式：六档年份颜色](images/rings-all-tiers.png)

## 4. 魂技系统

内置 1562 条魂技（578 主动 + 984 被动），覆盖伤害、位移、治疗、增益、召唤等类型。主动技放进 1–9 号槽，按 **Z B N J K L I O P** 释放。

- 每吸 1 环约 55% 概率给主动技、45% 给被动技，自动填进空槽。
- 魂技名带魂环词缀（如「剧毒剑气斩」），伤害/范围/冷却/耗魂逐技定义。
- 精调：投入魂力，把技能换成更高伤害或更短 CD。
- 年份质量：护盾、治疗、增益幅度、召唤物强度都随环年份放大。

![魂力精调面板](images/skill-tuning.png)

## 5. 成长路线

为当前武魂的 9 个魂技位提前指定「吸环必给哪个技能」，吸环不再看运气，按你规划的路线成长。

- 逐槽指定技能（第 7 槽固定为武魂真身，不可规划）。
- 已获得的槽不会被改动。
- 支持 6 个预设，方便切换不同套路。

![成长路线面板](images/growth-route.png)

## 6. 魂骨系统

六部位魂骨（头/躯干/双臂/双腿），由高年份怪物掉落，按 **H** 融合、可剥离。年份越高加成越高。

- 每块 +4% 伤害 +4% 生命，另有全抗/魂力/移速/吸血/元素伤害等特殊词条。
- 掉骨率：万年档 3%、十万年+ 必掉、精英「魂兽王」（精英 + 词缀 3~4 条）10%。
  - **灰烬之地 / 极北之地例外**：这两地普通怪 **3%**、精英 **100%**——怪物年份虽高，但普通怪**不是必掉**（设计上避免后期魂骨泛滥）。
- **魂骨自带被动**：每次掉魂骨（不论年份）有 **5%** 概率自带 1 条被动（从全被动池随机抽，排除真身联动型；装备生效、卸下失效）。
- **同源套装**：装备中来自同一只怪（同源）的魂骨凑到 **3 块以上** → 触发该来源对应武魂的被动（按来源固定，不随穿脱变化）；**3+3 两组**各 1 条（共 2 条）；**6 块全同源**抽 2 条不同的且数值 **×1.5 强化**（同源被动最多 2 条，在角色页魂骨页与魂骨物品 tooltip 上都能看到）。
- 六部位独立记录与穿戴，没有 6 部位套装效果。

![角色页：魂骨页](images/soulbones.png)

## 7. 武魂真身

70 级解锁、按 **I**（第 7 魂技位）开启，是阶段性爆发大招（默认 300 秒，冷却 10 分钟）。不同武魂类别增益不同，兽/Boss 武魂化本体战力暴涨。

- 近战/弓弩/法杖/护甲/盾各有专属增益，兽/Boss 附体化本体。
- 6 只翼兽真身期可按 **Y** 飞行。
- 真身结束全主动技进冷却 + 短暂虚弱，别当免费逃生键。

## 8. 年份词缀怪物

世界里的怪物头顶带「年份 + 词缀」标签，年份越高越强、掉落越好；越往后期地图，怪物年份越高。

- 生命/伤害随年份对数增长，体型同步放大。
- 20 条词缀随机附加，精英额外多 1–2 条，更强更硬。
- 精英怪（默认 1%）年份更高、掉落更好，是越级发育的主要目标。

### 各地怪物年份分布（默认配置）

| 地区 | 普通怪年份 | 精英怪年份 |
|---|---:|---:|
| 青青草原 | 10–400 | 500–900 |
| 黑森林 | 400–1,200 | 1,500–2,500 |
| 沼泽 | 1,200–4,000 | 5,000–8,000 |
| 高山 | 4,000–12,000 | 15,000–25,000 |
| 平原 | 12,000–20,000 | 25,000–45,000 |
| 迷雾之地 | 20,000–80,000 | 90,000–150,000 |
| 灰烬之地 | 80,000–300,000 | 350,000–600,000 |
| 极北之地 | 300,000–450,000 | 500,000–1,500,000 |
| 海洋 | 12,000–20,000 | 25,000–35,000 |

- 掷年偏向低年份（越靠近区间下限越常见）；精英出现率默认 1%，精英另用「精英年份」区间。

<details>
<summary>查看全部 20 条词缀效果</summary>

| 词缀 | 怪物效果 | 魂环继承 |
|---|---|---|
| 壮硕 | 生命 +40% | 生命 +15%、体质 |
| 锋利 | 伤害 +25% | 伤害 +10% |
| 迅捷 | 移速 +20%、攻速 +20%、伤害 +10% | — |
| 坚韧 | 生命 +20% | 体质 |
| 狂怒 | 伤害 +15% | 伤害 +5% |
| 剧毒 | 伤害 +5%、命中附带中毒 | 毒抗 +5% |
| 冰霜 | 伤害 +5%、命中附带霜寒减速 | 冰抗 +5% |
| 烈焰 | 伤害 +5%、命中附带燃烧 | 火抗 +5% |
| 雷电 | 伤害 +5%、命中附带踉跄 + 额外雷伤 | 电抗 +5% |
| 吸血 | 伤害 +5%、命中回血（伤害 15%，上限最大生命 10%） | — |
| 巨力 | 伤害 +10% | 体质 |
| 再生 | 生命 +10% | 生命 +10%、体质 |
| 铁壁 | 生命 +20% | 钝击抗性 +5%、体质 |
| 敏锐 | 暴击 15%（×1.5） | — |
| 沉重 | 伤害 +40%、移速 −15% | 伤害 +15% |
| 狡诈 | 伤害 +10% | 伤害 +5% |
| 坚甲 | 生命 +15% | 钝击抗性 +5% |
| 铁鳞 | 生命 +15% | 斩击抗性 +5% |
| 韧皮 | 生命 +15% | 刺击抗性 +5% |
| 木肤 | 生命 +15% | 砍伐抗性 +5% |

> **体质**：每吸收一个带体质词缀的魂环，魂环吸收上限 +5%（累计最多 +50%）。「—」表示当前版本没有对应的可继承效果。

</details>

## 9. 自定义技能系统

技能工坊是可视化编辑器，自己设计/定制技能；服主治理技能库，玩家投稿进审核队列由服主审核。

- 工坊：可视化编辑伤害、范围、冷却、耗魂、特效与音效。
- 审核队列：玩家投稿 → 待审 → 服主审核 → 勾选「设置为全服共享」定归属。
- 服主/管理员投稿直入池；普通玩家投稿需审核（可在配置关闭）。

![魂技工坊](images/skill-forge.png)

<details>
<summary>服主管理（管理员功能）</summary>

**服主管理面板**——管理操作 / 模板库 / 世界档案 / 审核 4 个页签，房主的一站式后台。

![服主管理面板](images/admin-panel.png)

- **技能库治理**：在模板库页签里浏览、启用/禁用、审核全服共享的技能模板。
- **技能审核队列**：玩家的投稿进入「待审」，房主审核通过并勾选「全服共享」后定归属。

</details>

## 10. 世界档案

你的成长进度存在世界里，换一个世界就是一份新进度。

- 等级/魂环/魂技/魂骨/熟练度/精调都按世界存档。
- 世界可复制备份；想重置就删 `world_profiles.json`。
- 只有食物/箭矢快捷栏等操作习惯留在角色存档。

> ⚠️ **开服（房主）请注意**：务必保证所有玩家安装的 Mod 版本与数据包**完全一致**（四张数据表 + 内置技能库逐字节一致），否则可能导致进度数据丢失。

## 11. 联机

进房握手校验版本与数据指纹，所有人必须装同一个版本、同一套数据包。

- 版本 + 数据指纹不一致会被拒绝进房。
- 房主规则统一同步，客机实时拉到新定义。
- 建议关闭「跨平台游戏」，SteamID 归属证明才真正生效。

## 安装要求

- 游戏：英灵神殿（Valheim）PC / Steam 版。
- 前置：BepInEx 5.4.22+ + Jotunn 2.30.0+（注意不是 BepInEx 6）。
- 安装：把 `plugins` 与 `Data` 一起放进 `BepInEx/plugins/DouluoDalu/`，确认 DLL 与 Data 直接可见、不要多套一层。

## 联机提示

- 所有玩家整包同版本：四张数据表 + 内置技能库 `skill_baseline_v4.json` 必须字节一致，别只拷 CSV。
- 联机前备份 `characters` 和 `worlds` 存档。

</details>

<details>
<summary>🇬🇧 English</summary>

**Brings martial spirits, soul rings, soul skills, soul bones, and True Body forms into Valheim** — awaken a spirit, hunt year-tagged soul beasts, absorb soul rings to raise your level cap, and climb all the way to Titled Douluo.

## 1. Martial Spirits (Wuhun)

Press **E** at the spirit altar near your spawn to awaken for free, choosing among 56 spirits: Tool Spirits summon weapons/armor, Beast Spirits transform you, and rare Boss Spirits turn you into a boss-like form. You can reroll when you want a change.

- Three free choices: full random pool (47% tool / 47% beast / 6% boss), targeted tool spirit, or targeted beast spirit.
- Tool Spirits: press **U** to summon a bound weapon/armor/tool whose stats scale with level, rings, and affinity.
- Beast Spirits: press **U** to transform and gain level-based bonuses; 36 beast/boss spirits each have a unique species trait.
- Boss Spirits: the 8 bosses of the base game, rare drops — no need to defeat them first.
- Reroll: 10 Wood + 10 Stone, gives a random new spirit (boss possible) but clears your rings/skills and clamps level back to 10.
- Affinity: fighting a lot and sticking with one spirit raises affinity, up to roughly +50% damage.

![Spirit awakening ritual panel](images/awaken.png)

## 2. Levels & Soul Power

Soul power levels run 1–99, with a hard gate every 10 levels — you must absorb a soul ring to advance, and only 9 rings unlock the level-99 cap. Soul power is the resource for casting skills and regenerates automatically.

- Level cap is set by absorbed rings: 0 rings = level 10, 1 ring = 20 … 9 rings = 99.
- XP comes from kills, absorbing rings, and gathering; absorbing a high-year ring early can skip several levels.
- Max soul power grows with level and refills on level-up; skills cost soul power.

## 3. Soul Rings

Killing any year-tagged monster drops a soul ring (Amber) 100% of the time, absorbed with **H** after about 3 seconds. Higher ring years give stronger bonuses; your 9 ring slots are also your 9 skill slots.

- Six year tiers — ten/hundred/thousand/ten-thousand/hundred-thousand/million — each with its own color.
- Over-absorbing a too-old ring triggers 4 rounds of "soul shock"; surviving grants bonus max soul power from the overflow.
- Each absorbed ring teaches one skill; ten-thousand-year monsters may also drop a soul bone.

![Character sheet: 3×3 soul ring preview](images/charsheet-rings.png)

![All soul ring styles: six year-tier colors](images/rings-all-tiers.png)

## 4. Soul Skills

1562 built-in skills (578 active + 984 passive) spanning damage, movement, healing, buffs, and summons. Actives fill slots 1–9, cast with **Z B N J K L I O P**.

- Each absorbed ring has ~55% chance to grant an active and 45% a passive, auto-filling an empty slot.
- Skill names inherit ring affixes (e.g. "Venom Sword Qi Slash"); damage, range, cooldown, and cost are defined per skill.
- Tuning: invest soul power to trade a skill into higher damage or a shorter cooldown.
- Ring year scales shields, heals, buff strength, and summon power.

![Soul power tuning panel](images/skill-tuning.png)

## 5. Growth Route

Pre-plan which skill each of your 9 skill slots will grant when you absorb a ring, so progression follows your chosen route instead of luck.

- Assign a skill per slot (slot 7 is always the True Body form, not plannable).
- Already-earned slots are never changed.
- Six presets let you switch between builds.

![Growth route panel](images/growth-route.png)

## 6. Soul Bones

Six-part soul bones (head/torso/arms/legs) drop from high-year monsters; fuse with **H**, removable at will. Higher years mean bigger bonuses.

- Each piece gives +4% damage and +4% health, plus special mods like all-resistance, spirit, move speed, lifesteal, or elemental damage.
- Drop rates: 3% at ten-thousand years, guaranteed at hundred-thousand years and above, 10% from elite "soul-beast kings" (elite with 3–4 affixes).
  - **Ashlands / Deep North exception**: normal monsters 3%, elites 100% — despite their high years, normal monsters are **not** guaranteed to drop a bone (by design, so late-game bones don't flood).
- **Innate passive**: every bone drop (any year) has a 5% chance to carry one random passive (drawn from the full passive pool except true-body-link passives; active while equipped).
- **Same-source set**: equip 3+ bones from the same source monster → grants that source spirit's passive (fixed per source). Two groups of 3+ each grant 1 passive (2 total); 6 bones from one source grant 2 distinct passives with values boosted ×1.5 (at most 2 same-source passives; shown on the soul bone page and item tooltips).
- Each slot is tracked and equipped independently; no 6-part set bonus.

![Character sheet: soul bone page](images/soulbones.png)

## 7. True Body Form

Unlocks at level 70, triggered with **I** (skill slot 7) — a burst ultimate (300s by default, 10-minute cooldown). Each spirit category gets different bonuses, and beast/boss spirits turn you into your true beast form.

- Melee, bow/crossbow, staff, armor, and shield each have unique bonuses; beast/boss spirits transform your body.
- Six winged spirits can fly during the form (press **Y** to take off).
- Ending the form puts all active skills on cooldown plus a brief weakness — not a free escape.

## 8. Year-Tagged Monsters

Monsters show a "year + affix" tag; higher years mean stronger monsters and better drops. The further into the world you go, the higher the years.

- Health and damage scale logarithmically with year; size grows too.
- 20 random affixes apply, elites get 1–2 extra and hit harder.
- Elites (1% by default) carry higher years and better loot — your main leapfrog target.

### Monster year ranges by biome (defaults)

| Biome | Normal monsters | Elites |
|---|---:|---:|
| Meadows | 10–400 | 500–900 |
| Black Forest | 400–1,200 | 1,500–2,500 |
| Swamp | 1,200–4,000 | 5,000–8,000 |
| Mountain | 4,000–12,000 | 15,000–25,000 |
| Plains | 12,000–20,000 | 25,000–45,000 |
| Mistlands | 20,000–80,000 | 90,000–150,000 |
| Ashlands | 80,000–300,000 | 350,000–600,000 |
| Deep North | 300,000–450,000 | 500,000–1,500,000 |
| Ocean | 12,000–20,000 | 25,000–35,000 |

- Rolls skew toward the lower end of each range; elites (1% chance) use their own higher range.

<details>
<summary>View all 20 affix effects</summary>

| Affix | On monsters | Inherited by ring |
|---|---|---|
| Stout | Health +40% | Health +15%, physique |
| Sharp | Damage +25% | Damage +10% |
| Swift | Move speed +20%, attack speed +20%, damage +10% | — |
| Tough | Health +20% | Physique |
| Frenzied | Damage +15% | Damage +5% |
| Venomous | Damage +5%, applies Poison on hit | Poison resistance +5% |
| Frost | Damage +5%, applies Frost (chill/slow) on hit | Frost resistance +5% |
| Flame | Damage +5%, applies Burning on hit | Fire resistance +5% |
| Thunder | Damage +5%, applies stagger + bonus lightning damage on hit | Lightning resistance +5% |
| Leeching | Damage +5%, heals on hit (15% of damage, capped at 10% max health) | — |
| Giant Strength | Damage +10% | Physique |
| Regenerating | Health +10% | Health +10%, physique |
| Iron Wall | Health +20% | Blunt resistance +5%, physique |
| Keen | Crit 15% (×1.5) | — |
| Heavy | Damage +40%, move speed −15% | Damage +15% |
| Cunning | Damage +10% | Damage +5% |
| Plated | Health +15% | Blunt resistance +5% |
| Iron Scale | Health +15% | Slash resistance +5% |
| Tough Hide | Health +15% | Pierce resistance +5% |
| Bark Skin | Health +15% | Chop resistance +5% |

> **Physique**: each absorbed ring with a physique affix raises your ring absorption cap by +5% (max +50%). "—" means no inheritable effect in the current version.

</details>

## 9. Custom Skill System

The Skill Forge is a visual editor to design and tune your own skills; hosts govern the skill library, and player submissions go through a review queue.

- Forge: visually edit damage, range, cooldown, cost, effects, and sound.
- Review queue: submit → pending → host review → check "share server-wide" to set ownership.
- Hosts/admins submit straight to the pool; normal players need review (can be disabled).

![Skill Forge editor](images/skill-forge.png)

<details>
<summary>Host management (admin tools)</summary>

**Host admin panel** — a one-stop backend for the host, with four tabs: Operations / Templates / World Profiles / Review.

![Host admin panel](images/admin-panel.png)

- **Skill library governance**: browse, enable/disable, and review server-shared skill templates in the Templates tab.
- **Skill review queue**: player submissions land in "pending"; the host approves and checks "share server-wide" to set ownership.

</details>

## 10. World Profiles

Your progression lives in the world — a new world means a fresh start.

- Level, rings, skills, bones, mastery, and tuning are all stored per world.
- Worlds can be copied for backup; delete `world_profiles.json` to reset.
- Only your food/arrow quickbar habits stay in the character save.

> ⚠️ **Hosts, please note**: make sure every player runs the **exact same** mod version and data pack (four data tables + built-in skill library, byte-identical), or their progression data may be lost.

## 11. Multiplayer

Joining a lobby checks version and data fingerprint — everyone must be on the same version and data pack.

- Mismatched version or data fingerprint is rejected at the door.
- Host rules sync to all clients in real time.
- Turn off "crossplay" so SteamID ownership proof actually applies.

## Requirements

- Game: Valheim, PC/Steam edition.
- Prerequisites: BepInEx 5.4.22+ + Jotunn 2.30.0+ (not BepInEx 6).
- Install: place `plugins` and `Data` inside `BepInEx/plugins/DouluoDalu/` — the DLL and Data folder must be directly visible, no extra nesting.

## Multiplayer Notes

- Everyone must be on the same full pack: the four data tables plus the built-in skill library `skill_baseline_v4.json` must match byte-for-byte — don't copy only the CSVs.
- Back up your `characters` and `worlds` saves before going online.

</details>

## 下载 / Download

- **GitHub Releases**：https://github.com/1457937851/SoulRingCultivation/releases
- **Thunderstore（雷霆网）**：https://thunderstore.io/c/valheim/p/（mod 发布后填写完整地址）
- **Nexus Mods（N 网）**：（发布后填写）

> 本 Mod 由 AI 全程开发 · This mod is developed entirely by AI