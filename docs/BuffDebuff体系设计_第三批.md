> **实现状态：已在 0.69.0 实现**（src/DdBuffs.cs，说明见 docs/技能定制实现_第三批.md）。Curvature 等超出当前实现范围的部分见该文档「已知限制」。

# 自定义 Buff / Debuff 体系设计（第三批）

> 目标：第三批把「攻速、暴击、格挡值、减攻速、破甲、易伤」等原版没有的属性，用我们自己的 buff/debuff 体系补齐；
> 原版已有的（抗性、移速、护甲、燃烧/中毒/冰霜等状态）优先用原版接口。
> 本文是设计文档，代码在第三批实现（现有第一批的临时字段会在第三批迁移进来）。

---

## 一、原则

1. **原版优先**：能用原版字段/状态效果的，不自己造
   | 需求 | 原版能力 | 用法 |
   |---|---|---|
   | 物理/元素抗性 | `Character.Damage` 伤害类型 + `HitData.DamageModifier` | 已有：`SoulState.Res*` / `PassiveRes*` 在受伤时乘算 |
   | 移速减速 | `SE_Stats.m_speedModifier` | 克隆 `SE_Frost` 设值（第一批剑阵/断筋已用） |
   | 燃烧/冰霜/中毒 | `SE_Burning` / `SE_Frost` / `SE_Poison` | 直接 `SEMan.AddStatusEffect` |
   | 护甲 | `Player.GetBodyArmor` | Postfix 乘算（铁壁/护甲 buff 可用） |
   | 格挡动作/格挡判定 | `Player.IsBlocking()`、原版格挡伤害分支 | 只做判定，数值自己接管 |
   | 击退/踉跄 | `Character.Stagger`、`HitData.m_pushForce/m_staggerMultiplier` | 已有 |
2. **缺什么补什么**（原版无接口，需要自研）：
   - 攻击速度（玩家/敌人）
   - 暴击率、暴击伤害
   - 破甲（无视/削减护甲）
   - 易伤（受伤增加）
   - 格挡值精确强化
   - 减速中的「减攻速」部分
   - 持续伤害/持续治疗的自定义 tick（若原版 SE 不够灵活）
3. **一切可配置、可叠加、可显示**：数值进 config 表，叠加有规则，HUD/面板能看到剩余时间。

---

## 二、数据结构

### 2.1 Buff 定义（静态表）

```csharp
public enum DdStat
{
    DamagePct,        // 伤害%
    AttackSpeedPct,   // 攻速%
    CritChancePct,    // 暴击率%
    CritDamagePct,    // 暴击伤害% (额外)
    ArmorPct,         // 护甲%
    BlockValueFlat,   // 格挡值（点数）
    PhysResPct,       // 物理抗性%
    ElemResPct,       // 元素抗性%
    MoveSpeedPct,     // 移速%
    LifestealPct,     // 吸血%
    SpiritMaxFlat,    // 魂力上限
    SpiritRegenPct,   // 魂力回复%
    CooldownPct,      // 技能冷却缩减%
    TrueBodyPowerPct  // 真身强度%
}

public class DdBuffDef
{
    public string Id;             // "sword_ward" 等，唯一
    public string Name;           // 显示名（L 表 key 或中文）
    public DdStat Stat;           // 只影响一个主属性（多属性用多条 def）
    public float BaseValue;       // 基础值
    public float BaseSeconds;     // 基础时长
    public bool ScaleWithSpirit;  // 是否按 SpiritMul 缩放
    public int MaxStacks;         // 最大叠加层数（≤1 表示刷新不叠）
    public string StackRule;      // refresh / stack / strongest
    public string Icon;           // 可选用原版状态图标
}
```

### 2.2 运行时 Buff 实例（玩家）

```csharp
public class DdActiveBuff
{
    public string Id;
    public float Value;      // 已按魂力/层数算好的最终值
    public float ExpireAt;   // Time.time + 时长
    public int Stacks;
    public string Source;    // 来源技能名（用于显示）
}
```

- 玩家身上：`Dictionary<string, DdActiveBuff>`，同一 Id 按 `StackRule` 处理
- 属性聚合：`DdBuffs.Get(DdStat stat)` 把所有活跃 buff 的 Value 相加，各 hook 只读这个聚合值
- 过期：每 0.2s 清理一次；受击/攻击前也会检查时间

### 2.3 Debuff（敌人）

- **原版兼容类**（有 SE 字段的）：克隆 `SE_Stats`，设置：
  - 移速：`m_speedModifier`
  - 抗性/易伤：`m_mods`（`HitData.DamageModPair`，可做「对某伤害类型易伤/抗性」）
  - 持续伤害：`m_healthOverTime` + `m_healthOverTimeDuration`
  - 状态图标/名称：`m_name`、`m_tooltip`
- **自研类**（原版没有的：减攻速、破甲、受玩家伤害增加）：
  - `DdBuffManager` 维护 `Dictionary<Character, List<DdActiveDebuff>>`（本地）
  - 通过 Harmony 挂在 `Character.Damage`（受伤加成/破甲）、`Humanoid.StartAttack`/`Attack`（攻速）、`Character.GetSpeed`/`Move`（移速兜底）
  - 敌人死亡/消失时自动清理（`Character.OnDeath` patch）

> 多人限制：debuff 目前是本地计算（和现有伤害计算一致），将来可把关键 debuff 用 ZDO custom data 同步。

---

## 三、生效点（Hook 清单）

| 属性 | 生效方式 | Hook |
|---|---|---|
| 伤害% | 玩家造成伤害时乘算 | 现有 `MonsterYear` 玩家攻击分支 + `DdBuffs.Get(DamagePct)` |
| 攻速% | 玩家：`Animator.speed` + `Attack.m_speedFactor`/攻击冷却修正；敌人：`Humanoid.StartAttack`/`Attack` 时间缩放 | `Attack` 组件（反射改 `m_speedFactor`）或 patch `Humanoid.StartAttack` |
| 暴击率/暴击伤害 | 玩家造成伤害时自己掷骰：`Random.value < critPct` → 伤害 ×(2 + critDmg) | `MonsterYear` 攻击分支（或 `Character.Damage` prefix） |
| 护甲% | `GetBodyArmor` Postfix ×(1+pct) | 现有 `PatchBuffArmor` 扩展 |
| 格挡值 | 格挡时按 `blockValue/(blockValue+1000)` 减伤（接管原版格挡解析） | `Character.Damage` prefix 判断 `IsBlocking` |
| 物理/元素抗性 | 受伤乘算 | 现有 `MonsterYear` 玩家受伤分支 |
| 移速 | 玩家：`SE_Stats` 克隆；敌人：同上 | 原版 SE |
| 吸血 | 造成伤害后回血 | 现有 `PatchCharacterDamage` |
| 魂力上限/回复 | `SpiritMax`/`SpiritRegenPerSecond` 计算时加 buff | `SoulState` 属性 |
| CD 缩减 | `GetCooldown` 计算时按剩余时间比例 | `SoulState.GetCooldown` |
| 真身强度 | 真身伤害/体型系数 | `SkillSystem.TrueBody` |

**特别注意**：攻速、暴击、破甲、格挡值、减攻速这 5 项是第三批的核心，其他都是把第一批的临时字段迁移进来。

---

## 四、叠加与衰减

1. 同 Id：`refresh`（刷新时长取最长、数值取最大）或 `stack`（叠层，每层按定义增加），由 `DdBuffDef.StackRule` 决定
2. 不同 Id 的同类属性：直接相加，但每个属性有硬上限（config）：
   - 伤害% ≤ 300、攻速% ≤ 100、暴击率 ≤ 100、物理/元素抗性 ≤ 80、吸血 ≤ 100、移速% ≤ 60
3. 魂力缩放：`value = Base × (ScaleWithSpirit ? SpiritMul : 1)`，`SpiritMul = 1 + SpiritMax/1000`
4. 同类 debuff 叠加：取最强 + 其他按 50% 折算（避免无限减速）

---

## 五、显示

- **HUD**：魂力条上方新增一行自定义 buff 图标（最多 8 个），图标用原版状态图标，右下角显示剩余秒数
- **背包属性面板**：新增「状态」页签，列出所有活跃 buff/debuff（名称、数值、剩余时间、来源技能）
- **命令**：`dd_buffs` 打印当前 buff；`dd_buff <id>` 手动加；`dd_clearbuffs` 清空

---

## 六、配置（新增 `[增益效果]` 分组）

```ini
[增益效果]
自定义增益开关 = true
MaxBuffsShown = 8
DamageCapPct = 300
攻速上限 = 100
暴击率上限 = 100
PhysResCapPct = 80
ElemResCapPct = 80
LifestealCapPct = 100
SpiritScalePer1000 = 1.0   ; SpiritMul = 1 + SpiritMax/1000 * 该系数
```

各技能 buff 的具体数值仍放在 `DdBuffDefs` 静态表里，便于和 Excel 定制表对应。

---

## 七、实施步骤（第三批拆解）

1. **Step 1｜骨架**：`DdBuffDef/ActiveBuff/Manager` + `dd_buffs` 命令 + 属性聚合；把第一批的 `BuffPhysRes/BuffElemRes/BuffLifesteal/BuffBlock` 迁移进来
2. **Step 2｜玩家 buff 生效**：伤害%、暴击、攻速（Animator + Attack 组件）、护甲、格挡值、CD 缩减、魂力上限
3. **Step 3｜敌人 debuff**：移速减速（原版 SE）→ 减攻速/破甲/易伤（自研）
4. **Step 4｜显示**：HUD 图标行 + 背包状态页
5. **Step 5｜回归**：`dd_buff` 断言、伤害/暴击/减速数值对比、多人基本检查
6. **Step 6｜文档**：最终版本文档 + 配置说明 + 技能定制表对应关系

---

## 八、与 Excel 定制表的关系

- Excel 的「需要实现的效果」里只要出现「攻速/暴击/减攻速/破甲/易伤/格挡值」这类关键词 → 第三批统一用 `DdBuffDef` 实现
- 每个技能的 buff 参数会由 `DdBuffDefs` 静态表 + 技能→buff 映射表决定，映射表可从 Excel 再生成
- 用户新增技能时，只需要在 Excel 描述效果，第三批体系会按关键词/显式 id 挂 buff
