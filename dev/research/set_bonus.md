# Valheim 1.0 护甲套装加成（Set Bonus）实现分析与 `dd_soulbound` 补丁方案

- 分析对象：`E:\steam\steamapps\common\Valheim\valheim_Data\Managed\assembly_valheim.dll`
- 文件信息：2,577,920 字节，2026-11-13 10:42:05
- 程序集自报版本：`Version.CurrentVersion = 1.0.21`（`Version::.cctor` 中 `new GameVersion(1, 0, 21)`）
- 分析方式：Mono.Cecil 静态读取 + IL 反汇编 + 调用点扫描；**没有启动游戏，没有修改任何游戏文件**
- 约束遵守：`DouluoDaluMod\src` 未改动；只在本目录 `dev\tools` 增加了分析工具/输出，在 `dev\research` 写本报告
- 结论版本：本文所有签名与 IL 偏移均来自上述 DLL；游戏更新后需重新核对私有字段/方法名

---

## 0. 一句话结论

套装加成不在 `Player`，而在 **`Humanoid`**：

1. **`private Int32 Humanoid::GetSetCount(System.String setName)`** 负责统计件数：遍历 8 个已装备槽位，把 `ItemDrop.ItemData.m_shared.m_setName == setName` 的件数累加返回。
2. **`private Boolean Humanoid::HaveSetEffect(ItemDrop.ItemData item)`** 判断某件装备是否满足套装条件：`item` 有 `m_setStatusEffect`、`m_setName` 非空、`m_setSize > 1`，并且 `GetSetCount(item.m_shared.m_setName) >= item.m_shared.m_setSize`。
3. **`private Void Humanoid::UpdateEquipmentStatusEffects()`** 在装备变化时重建“装备状态效果集合”：对 7 个槽位调用 `HaveSetEffect`，满足则把该物品的 `m_shared.m_setStatusEffect` 加进 `SEMan`。
4. 实际应用是 **`SEMan.AddStatusEffect(statusEffect, false, 0, 0f, -1)`**；该重载会 `Clone()`、`Setup(character)`、`SetLevel(0, 0f)`，然后放进 `SEMan.m_statusEffects`。套装效果本身是一个 `StatusEffect`（通常是 `SE_Stats`）资产，由**真实套装件**提供，万能件不需要自带效果。
5. 补丁应挂在 **`Humanoid.GetSetCount` 的 Postfix**。这是唯一的“计数缝”，不需要重写 `HaveSetEffect` 或状态效果的增删逻辑。

本版本中**不存在** `Player.GetSetCount`、`Player.UpdateSetStatus`、`Player.SetStatus`、`Humanoid.m_setStatus`、`Humanoid.m_setCount` 这些旧版本/猜测符号；`Player.ApplyArmorDamageMods` 也不是套装逻辑，它只处理各件护甲 `m_damageModifiers` 的元素抗性。

---

## 1. 排查过程与工具

### 1.1 已有工具

- `TypeDump.exe <assembly> <out> [TypeName ...]`：导出程序集引用、全部类型、指定类型的字段/属性/方法签名（含 private）。
- `FieldRefScan.exe <assembly> <fieldName>`：扫描方法体中的字段引用。

已有输出 `dump_types.txt`、`dump2.txt` 等可复用。注意：**现有 `FieldRefScan` 只遍历顶层类型，不会递归到 `ItemDrop/ItemData` 这类嵌套类型**；本次另外写了递归版 `FieldRefScanAll` 复核，避免漏掉 `ItemData` 里的引用。

### 1.2 本次新增的分析工具（均在 `dev\tools`，不属于游戏文件）

| 工具 | 用途 |
|---|---|
| `ILDump.exe` | 按类型/方法输出 IL 指令、局部变量、异常处理子句 |
| `CallScan.exe` | 扫描所有方法体，列出对指定方法名的调用方（递归嵌套类型） |
| `FieldRefScanAll.exe` | 递归版字段引用扫描 |
| `MethodFind.exe` | 按方法名子串列出所有方法定义 |

这些工具的源码与输出都在 `dev\tools`，例如：

- `dump_sets.txt`：`Player / Humanoid / ItemData / ItemSets / StatusEffect / SEMan / Inventory` 等类型签名
- `il_getsetcount.txt`、`il_haveseteffect.txt`、`il_updateeqse.txt`、`il_setupequipment.txt`、`il_equipitem.txt`、`il_unequipitem.txt`、`il_settooltip.txt`
- `il_addse.txt`、`il_armormods.txt`、`il_getequipped.txt`

复核命令示例：

```powershell
$t = "E:\steam\steamapps\common\Valheim\DouluoDaluMod\dev\tools"
$dll = "E:\steam\steamapps\common\Valheim\valheim_Data\Managed\assembly_valheim.dll"
& "$t\ILDump.exe" $dll Humanoid GetSetCount
& "$t\ILDump.exe" $dll Humanoid HaveSetEffect
& "$t\CallScan.exe" $dll GetSetCount
```

---

## 2. 定位结论：候选类型逐一排除

| 候选 | 本版本实际情况 | 是否实现套装加成 |
|---|---|---|
| `Player` | 没有 `GetSetCount` / `UpdateSetStatus` / `SetStatus`；`UpdateStats` 只做食物、装备修正、环境 SE 等 | 否 |
| `Player.ApplyArmorDamageMods` | 只把 `m_chestItem / m_legItem / m_helmetItem / m_shoulderItem` 的 `m_shared.m_damageModifiers` 应用到 `HitData.DamageModifiers` | 否 |
| `Humanoid` | 有 `GetSetCount`、`HaveSetEffect`、`UpdateEquipmentStatusEffects`、`SetupEquipment` | **是** |
| `ItemDrop.ItemData` | 只是数据载体：`m_shared` 里有 `m_setName`、`m_setSize`、`m_setStatusEffect`；有 `GetSetStatusEffectTooltip`，但没有件数统计 | 否（提供数据） |
| `ItemDrop.ItemData.SharedData` | 套装字段所在处：`m_setName`、`m_setSize`、`m_setStatusEffect` | 数据定义 |
| `StatusEffect` / `SE_Stats` | 状态效果基类/数值实现；套装效果最终以 SE 形式存在 | 载体 |
| `SEMan` | 管理状态效果列表：`AddStatusEffect` / `RemoveStatusEffect` / 各种 `Modify...` / `ApplyArmorMods` | 应用/管理器 |
| `ItemSets` / `ItemSets.ItemSet` | 套装**注册表**：`TryGetSet` 给玩家发一套装备、`GetSetNames` 等；不是护甲件数加成逻辑 | 否（易混淆） |
| `Humanoid.ItemSet` | NPC 随机装备用的 `m_name + m_items` | 否（易混淆） |

### 2.1 为什么不是 `Player.GetEquipment()`

本版本 `MethodFind Equipment` 的全量结果里没有 `Player.GetEquipment()`，只有一堆 `GetEquipment*Modifier()` 和 `GetEquipmentWeight()`。装备关系是：

- `Humanoid.m_inventory`（`internal Inventory`）保存物品；
- `ItemDrop.ItemData.m_equipped` 标记该物品已装备；
- `Humanoid.EquipItem` 在装备时把物品写入 `m_leftItem / m_rightItem / m_chestItem / m_legItem / m_helmetItem / m_shoulderItem / m_utilityItem / m_trinketItem` 这些**槽位缓存字段**，并设 `m_equipped = true`；
- `Humanoid.UnequipItem` 清空对应槽位字段并设 `m_equipped = false`；
- `Humanoid.GetSetCount` **直接读这 8 个槽位缓存字段**，不直接遍历 `m_inventory`；
- `Player.EquipInventoryItems`（仅在 `Player.Load` 调用）通过 `Inventory.GetEquippedItems()` 找回 `m_equipped` 的物品，再逐个 `EquipItem`，失败则清 `m_equipped`；
- `Humanoid.UpdateEquipment`（`CustomFixedUpdate` 调用）只处理耐久、冰刀/冰鞋等，不负责槽位赋值。

因此补丁若用 `m_inventory` 遍历，必须自行判断“是否装备、是否在有效槽位”；直接用 8 个槽位字段最贴近原生语义。

---

## 3. 精确方法签名

以下均为 C# 视角（`ItemDrop.ItemData` 即 `ItemDrop` 的嵌套类 `ItemData`）：

| 方法 | 签名 | 可见性/静态 |
|---|---|---|
| `Humanoid.GetSetCount` | `private int GetSetCount(string setName)` | private，实例 |
| `Humanoid.HaveSetEffect` | `private bool HaveSetEffect(ItemDrop.ItemData item)` | private，实例 |
| `Humanoid.UpdateEquipmentStatusEffects` | `private void UpdateEquipmentStatusEffects()` | private，实例 |
| `Humanoid.SetupEquipment` | `private void SetupEquipment()` | private，实例 |
| `Humanoid.EquipItem` | `public bool EquipItem(ItemDrop.ItemData item, bool triggerEquipEffects)` | public，实例 |
| `Humanoid.UnequipItem` | `public void UnequipItem(ItemDrop.ItemData item, bool triggerEquipEffects)` | public，实例 |
| `Humanoid.GetInventory` | `public Inventory GetInventory()` | public，实例 |
| `Inventory.GetEquippedItems` | `public List<ItemDrop.ItemData> GetEquippedItems()` | public，实例 |
| `SEMan.AddStatusEffect` | `public StatusEffect AddStatusEffect(StatusEffect statusEffect, bool resetTime, int itemLevel, float skillLevel, short variant)` | public，实例 |
| `SEMan.RemoveStatusEffect` | `public bool RemoveStatusEffect(int nameHash, bool quiet)` | public，实例 |

### 3.1 `GetSetCount` 的 IL 语义

`il_getsetcount.txt` 显示它按固定顺序检查 8 个字段：

```
m_leftItem, m_rightItem, m_chestItem, m_legItem,
m_helmetItem, m_shoulderItem, m_utilityItem, m_trinketItem
```

每个槽位的逻辑完全一致：

```csharp
if (slotItem != null
    && string.op_Equality(slotItem.m_shared.m_setName, setName))
{
    num++;
}
```

等价伪代码：

```csharp
private int GetSetCount(string setName)
{
    int num = 0;
    if (m_leftItem != null && m_leftItem.m_shared.m_setName == setName) num++;
    if (m_rightItem != null && m_rightItem.m_shared.m_setName == setName) num++;
    if (m_chestItem != null && m_chestItem.m_shared.m_setName == setName) num++;
    if (m_legItem != null && m_legItem.m_shared.m_setName == setName) num++;
    if (m_helmetItem != null && m_helmetItem.m_shared.m_setName == setName) num++;
    if (m_shoulderItem != null && m_shoulderItem.m_shared.m_setName == setName) num++;
    if (m_utilityItem != null && m_utilityItem.m_shared.m_setName == setName) num++;
    if (m_trinketItem != null && m_trinketItem.m_shared.m_setName == setName) num++;
    return num;
}
```

要点：

- 它**不检查** `m_setStatusEffect`，也不检查 `m_setSize`；这些在 `HaveSetEffect` 里。
- 它**不检查** `m_itemType`，只看 `m_setName` 字符串相等；所以武器、盾、工具、饰品只要 `m_setName` 相同也会计数。
- `m_ammoItem` **不在**统计范围内。
- 参数名就是 `setName`（补丁注入时按名匹配）。
- 没有 null 判断 `setName`；`HaveSetEffect` 保证传入的是非空 `m_setName`（先检查 `.Length`）。

### 3.2 `HaveSetEffect` 的 IL 语义

`il_haveseteffect.txt` 的完整条件顺序（IL 偏移）：

1. `IL_0000`：`item == null` → `false`
2. `IL_0005`：`item.m_shared.m_setStatusEffect == null`（`UnityEngine.Object.op_Equality`）→ `false`
3. `IL_0018`：`item.m_shared.m_setName.Length == 0` → `false`
   - 注意：这里直接 `.Length`，如果 `m_setName` 为 null 会抛 `NullReferenceException`；游戏数据保证非 null，补丁代码仍应自行判空。
4. `IL_002A`：`item.m_shared.m_setSize <= 1` → `false`
5. `IL_003A`：`GetSetCount(item.m_shared.m_setName)`
6. `IL_004B`：与 `item.m_shared.m_setSize` 比较，`>=` 则 `true`，否则 `false`

等价伪代码：

```csharp
private bool HaveSetEffect(ItemDrop.ItemData item)
{
    if (item == null) return false;
    if (item.m_shared.m_setStatusEffect == null) return false;
    if (item.m_shared.m_setName.Length == 0) return false;
    if (item.m_shared.m_setSize <= 1) return false;
    return GetSetCount(item.m_shared.m_setName) >= item.m_shared.m_setSize;
}
```

因此“套装件数达到 `m_setSize`”只是触发条件；**效果本身来自某件真实套装件的 `m_setStatusEffect`**。如果只穿万能件、没有任何真实套装件提供 `m_setStatusEffect`，补丁也不会凭空产生效果。

### 3.3 `UpdateEquipmentStatusEffects` 的 IL 语义

`il_updateeqse.txt` 显示：

1. 新建 `HashSet<StatusEffect> desired`。
2. 对 **8 个槽位**（含 `m_trinketItem`）检查 `m_equipStatusEffect`，非空则加入 `desired`。
3. 对 **7 个槽位** 调用 `HaveSetEffect`：`m_leftItem / m_rightItem / m_chestItem / m_legItem / m_helmetItem / m_shoulderItem / m_utilityItem`。
   - **没有对 `m_trinketItem` 调用 `HaveSetEffect`**。也就是说，饰品位的套装件会计入 `GetSetCount`，但它自己的 `m_setStatusEffect` 永远不会通过这条路径被加上；这是原版实现的一个细节/怪癖。
4. 遍历旧的 `m_equipmentStatusEffects`：若某 SE 不在 `desired` 中，调用 `m_seman.RemoveStatusEffect(se.NameHash(), false)`。
5. 遍历 `desired`：若旧集合没有，调用：

```csharp
m_seman.AddStatusEffect(se, false, 0, 0f, -1);
```

6. `m_equipmentStatusEffects.Clear()`，再 `UnionWith(desired)`。

`SEMan.AddStatusEffect(StatusEffect, ...)` 的内部（`il_addse.txt`）：

- 先按 `NameHash()` 查重；已存在且 `resetTime == false` 时直接返回 `null`；
- `CanAdd(character)` 不通过则返回 `null`；
- `StatusEffect.Clone()` 一份副本；
- 加入 `m_statusEffects` 与 `m_statusEffectsHashSet`；
- `clone.Setup(m_character)`；
- `clone.SetLevel(itemLevel, skillLevel)`，这里传入的是 `0, 0f`，即**不按物品品质/技能等级缩放套装 SE**；
- 返回 clone。

`SEMan` 的数值方法会遍历 `m_statusEffects` 调用 `StatusEffect.Modify...`。例如护甲值：

```
Player.GetBodyArmor()
  -> 累加 m_chestItem / m_legItem / m_helmetItem / m_shoulderItem 的 GetArmor()
  -> m_seman.ApplyArmorMods(ref armor)
     -> 遍历 m_statusEffects，调用 StatusEffect.ModifyArmorMods(ref armor)
```

所以套装 SE 的加成最终通过 `SEMan` 的 modifier 体系生效，而不是直接改 `Player` 的字段。

---

## 4. 调用链

### 4.1 装备/卸下时

```
Player.Load
  -> Player.EquipInventoryItems()
     -> Inventory.GetEquippedItems()          // 取 m_equipped == true 的物品
     -> Humanoid.EquipItem(item, false)
        -> 写入 m_helmetItem / m_chestItem / ... 等槽位字段
        -> item.m_equipped = true
        -> Humanoid.SetupEquipment()
           -> Humanoid.UpdateEquipmentStatusEffects()
              -> for 7 slots: Humanoid.HaveSetEffect(slotItem)
                 -> Humanoid.GetSetCount(item.m_shared.m_setName)
                    -> 比较 8 个槽位的 m_shared.m_setName
              -> if true: SEMan.AddStatusEffect(item.m_shared.m_setStatusEffect,
                                                false, 0, 0f, -1)
              -> 移除不再需要的旧 SE（按 NameHash）
```

卸下：

```
Humanoid.UnequipItem(item, triggerEquipEffects)
  -> 清空对应槽位字段
  -> item.m_equipped = false
  -> Humanoid.SetupEquipment()
     -> Humanoid.UpdateEquipmentStatusEffects()
```

`SetupEquipment` 在 `UpdateEquipmentStatusEffects` 之前还有一个 `m_nview.GetZDO() != null` 的判断（`IL_0034`），否则直接 `ret`；这是原版在 ZDO 尚未就绪时的保护逻辑。

### 4.2 运行时刷新时机

`UpdateEquipmentStatusEffects` **只在 `SetupEquipment` 中调用**，而 `SetupEquipment` 的调用方只有：

- `Humanoid.EquipItem`
- `Humanoid.UnequipItem`
- `Humanoid.SetBeard`
- `Humanoid.SetHair`

所以套装效果不是每帧重算，而是在装备变化（或改胡子/发型）时重算。若在运行时给**已经装备**的物品写入 `dd_soulbound`，必须重新触发一次装备刷新（重新穿脱该物品，或反射调用 `SetupEquipment`），否则要等到下一次装备变化才生效。

---

## 5. 数据模型与相关字段

`ItemDrop.ItemData.SharedData`（`dump_setdata.txt`）中与套装有关的字段：

| 字段 | 类型 | 含义 |
|---|---|---|
| `m_setName` | `string` | 套装名；非套装物品为 `""` |
| `m_setSize` | `int` | 触发套装效果所需的件数；`HaveSetEffect` 要求 `> 1` |
| `m_setStatusEffect` | `StatusEffect` | 达到件数后应用的套装状态效果 |

补充：

- `SharedData..ctor` 只把 `m_setName` 初始化为 `""`，**没有给 `m_setSize` 赋默认值**（默认 0），实际值由资产/prefab 序列化提供。
- `ItemData.m_customData` 在 `ItemData..ctor` 中初始化为 `new Dictionary<string,string>()`；`ItemData.Save/Load` 会序列化它；`ItemData.Clone` 会新建一个 `Dictionary` 并复制内容（不是共享引用）。因此 `dd_soulbound` 能随物品保存/复制。
- `ItemSets`（`UnityEngine.MonoBehaviour`，单例）和 `ItemSets.ItemSet` 是**套装注册表**：`TryGetSet(name, dropCurrentItems, itemLevelOverride, worldLevel)` 用于给玩家发放整套装备，`GetSetDictionary()` 等用于查询；它不参与护甲件数统计，也不是加成入口。
- `Humanoid.ItemSet` 只有 `m_name` 和 `m_items`，用于 NPC 随机套装，和护甲加成无关。

---

## 6. Harmony 补丁方案

### 6.1 挂点选择

**挂 `Humanoid.GetSetCount(string)` 的 Postfix。**

理由：

1. 它是唯一的件数统计函数，`HaveSetEffect` 只在这里取数；改这里能同时影响所有套装、所有槽位。
2. 不需要复制 `HaveSetEffect` 的 `m_setStatusEffect != null`、`m_setName` 非空、`m_setSize > 1` 等前置条件。
3. 不需要手动增删 `StatusEffect`；原版 `UpdateEquipmentStatusEffects` 仍按原逻辑读取 `HaveSetEffect` 的结果并应用/移除 SE。
4. 不修改 `SharedData` / `m_setName` / `m_setSize` 等共享资产，避免污染所有同模型物品。
5. 比 Transpiler 修改循环稳定得多；游戏更新时最多是私有方法/字段改名。

### 6.2 Postfix 参数

```csharp
[HarmonyPatch(typeof(Humanoid))]
[HarmonyPatch("GetSetCount")]
[HarmonyPatch(new Type[] { typeof(string) })]
internal static class HumanoidGetSetCountPatch
{
    [HarmonyPostfix]
    private static void Postfix(Humanoid __instance, string setName, ref int __result)
    {
        // ...
    }
}
```

- `Humanoid __instance`：被调用的 `Humanoid` 实例（玩家/NPC 都是 `Humanoid` 子类）。
- `string setName`：必须与目标方法参数名完全一致；`GetSetCount` 的参数名就是 `setName`。
- `ref int __result`：原方法返回值；Postfix 里可读可写。补丁只**上调**，不下调。
- 目标方法是 `private`，Harmony 仍可 patch；`[HarmonyPatch(new Type[] { typeof(string) })]` 用于精确锁定单参数重载（本版本只有一个）。

### 6.3 `dd_soulbound` 万能件的判定

同时满足：

1. `item != null && item.m_shared != null && item.m_customData != null`
2. `item.m_customData.TryGetValue("dd_soulbound", out flag) && flag == "1"`（按需求精确匹配 `"1"`；如想兼容 `"true"` 可另加）
3. `item.m_shared.m_itemType` 是 `ItemDrop.ItemData.ItemType.Helmet`、`Chest`、`Legs` 之一
4. 物品位于 8 个槽位字段之一（即真正装备中；仅在背包里不算）

> 按需求只把 `Helmet/Chest/Legs` 视为万能件；如果以后套装包含披风/肩甲（`Shoulder`），需要把 `Shoulder` 加进判定。`Hands` 目前不是 Valheim 护甲槽位，未纳入。

### 6.4 避免“混搭强行凑成套”的核心规则

补丁不是“看到标记就 +1”，而是采用**严格单件补位**：

1. 先统计**真实件数** `realCount`：槽位中 `m_setName == setName` 且**不是**万能件的数量。
2. 从这些真实件中读取 `setSize = m_shared.m_setSize`。
3. 只有当 **`realCount == setSize - 1`**（只差一件真实件）时才允许万能件补位。
4. 最多只补 **1 件**：即使身上有 2 件以上万能件，也只把结果提升到 `setSize`，不会叠加。
5. 结果只增不减：`if (patched > __result) __result = patched;`，保证不破坏原版已经成立的情况。

下表中的“万能 B/C”指该件自身的 `m_setName` 不是 A（或为空）；如果一件万能件本身就是 A 套装件，它会被计入 A 的真实件，这是原版语义（4 件真正的 A 套装件本来就能触发）。

这样：

| 装备组合（以 `setSize = 4` 为例） | `realCount` | 结果 | 是否触发 |
|---|---:|---:|---|
| 3 件真实 A + 1 件万能 B | 3 | 4 | 是（目标场景） |
| 2 件真实 A + 2 件万能 B/C | 2 | 原值（通常 2） | 否 |
| 2 件真实 A + 1 件万能 B + 1 件真实 C | 2 | 原值（通常 2） | 否 |
| 1 件真实 A + 3 件万能 | 1 | 原值 | 否 |
| 4 件真实 A + 1 件万能 | 4 | 原值 4 | 是（原版本来就成立） |
| 0 件真实 A，只有万能件 | 0 | 原值 | 否（没有真实件提供 `m_setStatusEffect`） |
| 没有万能件 | — | 原值 | 完全保持原版 |

`setSize = 3` 时同理：`2 件真实 A + 1 件万能` 可补到 3；`1 件真实 A + 2 件万能` 不补。这样“其余 3 件同套装”在 4 件套场景被严格表达为“其余 `setSize - 1` 件都是同一真实套装”。

这个规则天然避免了：

- 2+2 混搭（2 A + 2 B）被任意一方凑成 4；
- 多件万能件叠加，把 1 件真实件硬凑成整套；
- 万能件自己触发自己的套装效果（它自己的 `realCount` 通常为 0）。

> 如果还想更严格地禁止“任意其它真实套装件同时存在”（例如 3 A + 万能 + 另一套的武器），可以额外扫描 8 个槽位：只要存在非万能、`m_setName` 非空且不等于 `setName` 的物品就直接返回。该规则更保守，但可能误伤“套装武器/饰品本来就不属于护甲套”的配装；默认方案不启用，见第 9 节备选。

### 6.5 完整代码草案（C# 5，BepInEx 5 + HarmonyX）

> 如果现有 mod 已经有 `BaseUnityPlugin` 子类，只需要把 `HumanoidGetSetCountPatch` 类加进去，并在现有 `Awake()` 里调用 `harmony.PatchAll(typeof(HumanoidGetSetCountPatch));`。不要重复注册同一个 `BepInPlugin` GUID。

```csharp
using System;
using System.Reflection;
using BepInEx;
using HarmonyLib;

namespace DouluoDalu.SetBonus
{
    [BepInPlugin("com.douluodalu.setbonus", "DouluoDalu Set Bonus", "1.0.0")]
    public class SetBonusPlugin : BaseUnityPlugin
    {
        private void Awake()
        {
            Harmony harmony = new Harmony("com.douluodalu.setbonus");
            harmony.PatchAll(typeof(HumanoidGetSetCountPatch));
        }
    }

    [HarmonyPatch(typeof(Humanoid))]
    [HarmonyPatch("GetSetCount")]
    [HarmonyPatch(new Type[] { typeof(string) })]
    internal static class HumanoidGetSetCountPatch
    {
        private const string SoulboundKey = "dd_soulbound";

        // 与原生 GetSetCount 完全相同的 8 个槽位字段（顺序也一致）
        private static readonly FieldInfo[] SlotFields = new FieldInfo[]
        {
            AccessTools.Field(typeof(Humanoid), "m_leftItem"),
            AccessTools.Field(typeof(Humanoid), "m_rightItem"),
            AccessTools.Field(typeof(Humanoid), "m_chestItem"),
            AccessTools.Field(typeof(Humanoid), "m_legItem"),
            AccessTools.Field(typeof(Humanoid), "m_helmetItem"),
            AccessTools.Field(typeof(Humanoid), "m_shoulderItem"),
            AccessTools.Field(typeof(Humanoid), "m_utilityItem"),
            AccessTools.Field(typeof(Humanoid), "m_trinketItem")
        };

        [HarmonyPostfix]
        private static void Postfix(Humanoid __instance, string setName, ref int __result)
        {
            if (__instance == null || string.IsNullOrEmpty(setName)) return;

            int realCount = 0;
            int universalCount = 0;
            int setSize = 0;

            for (int i = 0; i < SlotFields.Length; i++)
            {
                FieldInfo field = SlotFields[i];
                if (field == null) continue; // 游戏更新导致字段改名时安全跳过

                ItemDrop.ItemData item = field.GetValue(__instance) as ItemDrop.ItemData;
                if (item == null || item.m_shared == null) continue;

                if (IsUniversalArmor(item))
                {
                    universalCount++;
                    continue;
                }

                if (string.Equals(item.m_shared.m_setName, setName, StringComparison.Ordinal))
                {
                    realCount++;
                    if (item.m_shared.m_setSize > setSize)
                        setSize = item.m_shared.m_setSize;
                }
            }

            // 没有万能件，或该套装的 setSize 无效：完全保持原生结果
            if (universalCount == 0 || setSize <= 1) return;

            // 只允许“只差一件真实件”时由万能件补位；多件万能件不叠加
            if (realCount != setSize - 1) return;

            int patched = realCount + 1; // == setSize
            if (patched > __result) __result = patched;
        }

        private static bool IsUniversalArmor(ItemDrop.ItemData item)
        {
            if (item == null || item.m_shared == null || item.m_customData == null)
                return false;

            string flag;
            if (!item.m_customData.TryGetValue(SoulboundKey, out flag))
                return false;
            if (flag != "1")
                return false;

            ItemDrop.ItemData.ItemType type = item.m_shared.m_itemType;
            return type == ItemDrop.ItemData.ItemType.Helmet
                || type == ItemDrop.ItemData.ItemType.Chest
                || type == ItemDrop.ItemData.ItemType.Legs;
        }
    }
}
```

### 6.6 编译验证

已用游戏目录现成的引用做过**只编译、不运行**的验证：

```powershell
$g = "E:\steam\steamapps\common\Valheim"
$t = "$g\DouluoDaluMod\dev\tools"
& "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe" `
  /nologo /target:library /out:"$t\patch_probe\SetBonusPatch.dll" `
  /r:"$g\BepInEx\core\BepInEx.dll" `
  /r:"$g\BepInEx\core\0Harmony.dll" `
  /r:"$g\valheim_Data\Managed\assembly_valheim.dll" `
  /r:"$g\valheim_Data\Managed\UnityEngine.CoreModule.dll" `
  /r:"$g\valheim_Data\Managed\UnityEngine.dll" `
  /r:"$g\valheim_Data\Managed\netstandard.dll" `
  "$t\patch_probe\SetBonusPatch.cs"
```

结果：`EXIT=0`，编译通过。注意这只是符号/语法验证，**没有启动游戏，也没有验证 Harmony 注入后的运行时行为**。

---

## 7. 运行时行为推演

以 4 件套、玩家穿 3 件真实 A + 1 件标记为 `dd_soulbound` 的 B 头盔为例：

1. `EquipItem(B头盔)` 把 B 写入 `m_helmetItem`，`m_equipped = true`，调用 `SetupEquipment`。
2. `UpdateEquipmentStatusEffects` 对 7 个槽位逐个调用 `HaveSetEffect`。
3. 对真实 A 胸甲：`HaveSetEffect` 先确认它有 `m_setStatusEffect`、`m_setName = "A"`、`m_setSize = 4`，然后调用 `GetSetCount("A")`。
4. 原生计数：3 件 A（因为 B 的 `m_setName` 不是 A，不计）；Postfix 额外统计：`realCount = 3`、`universalCount = 1`、`setSize = 4`，满足 `3 == 4 - 1`，把 `__result` 从 3 提升到 4。
5. `HaveSetEffect` 返回 `true`，A 胸甲的 `m_setStatusEffect` 被 `SEMan.AddStatusEffect` 克隆并应用。
6. B 头盔自己如果也有 `m_setName = "B"`、`m_setSize = 4`、`m_setStatusEffect = B`，它自己的 `HaveSetEffect` 调用 `GetSetCount("B")` 时 `realCount(B) = 0`，Postfix 不补位，因此 B 的套装效果不会单独触发（避免“万能件自带效果”双重收益）。

如果 B 头盔没有自己的 `m_setStatusEffect`，它只是纯补位件；A 的效果仍然由 3 件真实 A 提供。

---

## 8. 风险与注意事项

1. **私有 API 版本脆弱性**：`GetSetCount` 是 private，8 个槽位字段也是 internal/private 命名；游戏更新（尤其 1.0.x 小版本）可能改名。代码里对 `FieldInfo == null` 做了跳过，但字段全部改名时补丁会静默失效；建议在 `Awake` 里检查 `SlotFields` 是否有 null 并打日志。
2. **JIT 内联风险**：`GetSetCount` 很小，Mono JIT 可能内联到 `HaveSetEffect`。Harmony 在启动时 patch，通常早于调用点 JIT；但仍应在实机验证。若发现不生效，可改为 patch `HaveSetEffect`（备选）或用 `MethodImplOptions.NoInlining` 的间接调用方案（不建议改游戏程序集）。
3. **多人游戏/专用服务器**：`UpdateEquipmentStatusEffects` 的 `SEMan.AddStatusEffect(StatusEffect, ...)` 重载本身不发送 RPC（另一条按 `nameHash` 的重载才发 RPC）。套装 SE 是在**拥有该 Humanoid 的客户端**上计算的；`dd_soulbound` 存在 `ItemData.m_customData` 中，随物品保存/复制，但专用服务器是否执行到同一 `EquipItem` 路径、是否拥有相同 `m_*Item` 缓存，需要实机验证。建议至少测试：主机、客机、专用服务器三种环境。
4. **运行时给已装备物品加标记不会立即生效**：只在 `SetupEquipment` 时重算。写入 `m_customData["dd_soulbound"] = "1"` 后，需要重新穿脱该物品，或反射调用 `Humanoid.SetupEquipment()` 强制刷新。
5. **严格规则可能不符合“多件万能件”玩法**：当前只允许补 1 件（`realCount == setSize - 1`）。如果希望 2 件万能件也能补 2 件，需要放宽为 `realCount >= 1` 并 `Math.Min(universalCount, setSize - realCount)`；但这会重新引入“2+2 凑套”的风险，建议做成配置项并默认关闭。
6. **只覆盖 Helmet/Chest/Legs**：按需求实现。若某些套装把披风（`Shoulder`）也算作套件，万能件无法替代披风；把 `Shoulder` 加入 `IsUniversalArmor` 即可，但也会把披风纳入万能件范围。
7. **饰品位怪癖**：`GetSetCount` 会统计 `m_trinketItem`，但 `UpdateEquipmentStatusEffects` 不对饰品位调用 `HaveSetEffect`。因此真实套装件放饰品位会计数但不会自己应用 SE；万能件按需求只限 Helmet/Chest/Legs，不受此影响。
8. **工具提示/UI 不显示件数进度**：`ItemData.GetSetStatusEffectTooltip` 只调用 `m_setStatusEffect.GetTooltipString()`，不显示 `GetSetCount` 进度；补丁不会改变 UI。若需要“4/4”显示，需要额外 patch tooltip，属于可选需求。
9. **反射开销**：每次 `GetSetCount` 做 8 次 `FieldInfo.GetValue`；只在装备变化时调用（7 次/次装备刷新），开销可忽略。不要把它改成每帧调用。
10. **共享资产安全**：补丁只读 `m_shared`，不修改 `m_setName/m_setSize/m_setStatusEffect`，不会影响同 prefab 的其他物品或 NPC。
11. **`m_setSize` 数据一致性**：代码取匹配真实件中最大的 `m_setSize`；正常套装所有件应一致。若资产配置不一致，行为可能和原生单件判断略有差异；应在数据侧保证一致。
12. **`m_customData` 空值**：`ItemData..ctor` 会初始化，`Load` 也会赋值，但旧存档/第三方工具可能造出 null；代码已判空。

---

## 9. 备选方案

### 9.1 备选 A：Postfix `Humanoid.HaveSetEffect`

```csharp
[HarmonyPatch(typeof(Humanoid), "HaveSetEffect")]
[HarmonyPostfix]
static void Postfix(Humanoid __instance, ItemDrop.ItemData item, ref bool __result)
{
    if (__result) return;
    // 重新实现 item 非空、m_setStatusEffect、m_setName、m_setSize 条件，
    // 再用与 6.4 相同的 realCount/universalCount 规则判断。
}
```

缺点：要重复原生前置条件；如果漏掉某个条件（例如 `m_setSize > 1`），会产生原版不会出现的效果。不如 `GetSetCount` 干净。

### 9.2 备选 B：Prefix `UpdateEquipmentStatusEffects` 临时“伪造”套装件

在 prefix 里临时把万能件的 `m_shared.m_setName` 改成目标套装名，原方法结束后再改回。

缺点：`m_shared` 是共享资产，同一 prefab 的所有物品/NPC 都会受影响；并发/异常时可能恢复失败；**强烈不建议**。

### 9.3 备选 C：Transpiler 修改 `GetSetCount` 循环

在 IL 里插入“万能件计数”。缺点：IL 与游戏版本强耦合，字段/编译器优化变化都会导致失败；维护成本最高。

### 9.4 备选 D：不改 `GetSetCount`，自己检测组合并加自定义 SE

在 `EquipItem/UnequipItem` 后检测“3 件真实 A + 1 件万能”，然后 `SEMan.AddStatusEffect(customSetSE, ...)`。

缺点：要自己处理“何时移除”“与原生 SE 重名/重复”“原版套装 SE 的数值来源”等问题；兼容性差，除非要做完全自定义的套装系统，否则不推荐。

### 9.5 备选 E：不用反射，改用 `Inventory.GetEquippedItems()`

```csharp
List<ItemDrop.ItemData> equipped = __instance.GetInventory().GetEquippedItems();
```

优点：全 public API，不需要 8 个私有字段名。
缺点：`GetEquippedItems` 返回所有 `m_equipped == true` 的物品（包括 `m_ammoItem` 等原生 `GetSetCount` 不统计的槽位），和原生“只数 8 槽”不完全等价；还需要处理 `GetInventory() == null`。如果不想依赖私有字段，可作为简化版，但建议过滤 `m_itemType`/槽位，或接受极小偏差。

### 9.6 更严格的“禁止任何其它套装件”变体

在 6.4 的 `realCount` 统计之后加：

```csharp
// 可选：只要存在非万能、非空 setName 且不等于 setName 的装备，就放弃补位
for (int i = 0; i < SlotFields.Length; i++)
{
    FieldInfo f = SlotFields[i];
    if (f == null) continue;
    ItemDrop.ItemData it = f.GetValue(__instance) as ItemDrop.ItemData;
    if (it == null || it.m_shared == null || IsUniversalArmor(it)) continue;
    string other = it.m_shared.m_setName;
    if (!string.IsNullOrEmpty(other) &&
        !string.Equals(other, setName, StringComparison.Ordinal))
        return;
}
```

这会阻止“3 A + 万能 + 另一套武器/饰品”的配装；是否启用取决于你对“混搭”的定义。默认方案只保证“补位后该套装的真实件数恰好是 `setSize - 1`”，已经能阻止 2+2 和多万能件硬凑。

---

## 10. 关键证据摘要

### 10.1 `GetSetCount` 的入口与计数

```
=== Humanoid::GetSetCount ===
SIG private System.Int32 GetSetCount(System.String setName)
  IL_0000 ldc.i4.0
  IL_0001 stloc.0
  ...
  IL_0002 ldarg.0; ldfld Humanoid::m_leftItem; brfalse ...
  IL_0010 ldfld ItemDrop/ItemData::m_shared
  IL_0015 ldfld ItemDrop/ItemData/SharedData::m_setName
  IL_001A ldarg.1
  IL_001B call System.String::op_Equality(String, String)
  ...
  IL_0122 ldloc.0
  IL_0123 ret
```

8 个槽位依次为 `m_leftItem`、`m_rightItem`、`m_chestItem`、`m_legItem`、`m_helmetItem`、`m_shoulderItem`、`m_utilityItem`、`m_trinketItem`。

### 10.2 `HaveSetEffect` 的前置条件

```
IL_0000 ldarg.1; brtrue ...
IL_0005 ldfld ItemDrop/ItemData::m_shared
IL_000B ldfld ...::m_setStatusEffect
IL_0011 call UnityEngine.Object::op_Equality
IL_0018 ... m_setName; callvirt System.String::get_Length()
IL_002A ... m_setSize; ldc.i4.1; bgt ...
IL_003A call Humanoid::GetSetCount(String)
IL_004B ldfld ...::m_setSize
IL_0056 blt ...
```

### 10.3 `UpdateEquipmentStatusEffects` 的应用调用

```
IL_02D8 ldarg.0; ldfld Character::m_seman
IL_02DE ldloc.2
IL_02DF callvirt StatusEffect::NameHash()
IL_02E4 ldc.i4.0
IL_02E5 callvirt SEMan::RemoveStatusEffect(Int32, Boolean)

IL_0323 ldarg.0; ldfld Character::m_seman
IL_0329 ldloc.3
IL_032A ldc.i4.0      // resetTime = false
IL_032B ldc.i4.0      // itemLevel = 0
IL_032C ldc.r4 0      // skillLevel = 0f
IL_0331 ldc.i4.m1     // variant = -1
IL_0332 callvirt SEMan::AddStatusEffect(StatusEffect, Boolean, Int32, Single, Int16)
```

### 10.4 调用方扫描结果

```
=== callers of GetSetCount ===
Humanoid::HaveSetEffect  [call] -> Humanoid::GetSetCount

=== callers of HaveSetEffect ===
Humanoid::UpdateEquipmentStatusEffects (7 次)

=== callers of UpdateEquipmentStatusEffects ===
Humanoid::SetupEquipment

=== callers of SetupEquipment ===
Humanoid::EquipItem
Humanoid::UnequipItem
Humanoid::SetBeard
Humanoid::SetHair
```

这组结果直接证明：`GetSetCount` 的唯一调用方是 `HaveSetEffect`，而 `HaveSetEffect` 的唯一调用方是 `UpdateEquipmentStatusEffects`；补丁挂 `GetSetCount` 可以覆盖所有套装触发路径。

---

## 11. 最小验证清单（建议实机/服务器测试）

1. 不装任何万能件：现有套装行为、tooltip、状态效果图标与补丁前完全一致。
2. 3 件真实套装 A + 1 件标记万能件（Helmet/Chest/Legs 各试一次）：A 的套装 SE 出现，属性生效。
3. 2 件 A + 2 件万能件：不触发 A。
4. 2 件 A + 1 件万能 + 1 件 B：不触发 A（4 件套）。
5. 3 件 A + 1 件万能 + 1 件 B 武器/饰品：按默认规则 A 仍可触发；若启用 9.6 的严格变体则应被阻止。
6. 万能件自身带有 `m_setName/m_setSize/m_setStatusEffect`：确认它不会单独触发自己的套装效果，也不会和 A 的效果叠加。
7. 卸下一件真实 A：A 的 SE 立即移除。
8. 重新登录/读档：`dd_soulbound` 仍在物品上，套装效果仍按规则触发。
9. 专用服务器：客户端 HUD/属性与服务器伤害计算一致（重点）。
10. 游戏更新后：确认 `GetSetCount`、8 个槽位字段名仍存在，补丁日志无 null 字段警告。

---

## 12. 结论

- **实现位置**：`Humanoid.GetSetCount(string)`（private instance），由 `Humanoid.HaveSetEffect(ItemData)` 调用，最终由 `Humanoid.UpdateEquipmentStatusEffects()` 在 `SetupEquipment` 后应用 `m_shared.m_setStatusEffect`。
- **不是** `Player.GetSetCount` / `UpdateSetStatus` / `m_setStatus`；这些符号在本版本不存在。
- **状态效果应用**：`SEMan.AddStatusEffect(se, false, 0, 0f, -1)`，SE 被 clone/setup/setLevel 后加入 `SEMan.m_statusEffects`；旧 SE 按 `NameHash` 移除。
- **补丁挂点**：`Humanoid.GetSetCount` 的 Harmony Postfix，参数 `(Humanoid __instance, string setName, ref int __result)`。
- **万能件规则**：仅 `dd_soulbound == "1"` 且 `ItemType ∈ {Helmet, Chest, Legs}` 的已装备物品；仅当真实同套装件数正好是 `setSize - 1` 时补 1 件；只增不减；不修改共享资产。
- **防混搭**：严格“只差一件”条件，天然阻止 2+2、多万能件叠加和万能件自触发；如需禁止任何其它套装件同穿，可启用 9.6 的可选严格检查。

---

*报告结束。分析过程未启动游戏、未修改游戏文件、未修改 `DouluoDaluMod\src`。*
