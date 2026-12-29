# 斗罗大陆 Mod（DouluoDalu 0.5.0）源码审查报告

- 审查范围：`src/*.cs`（11 个文件，约 4,000 行）；对照 `docs/斗罗大陆mod设计文档.md` 与 `data/skills.csv` / `data/wuhun.csv`
- 快照时间：**2026-11-18 17:53（Asia/Shanghai）**
  > 注意：审查期间源码仍在被并行修改（`SkillSystem.cs` 17:43、`MonsterYear.cs` 17:43、`ConsoleCommands.cs` 17:46）。本报告的行号以该快照为准；若行号漂移，请按每条给出的“代码锚点”定位。
- 运行环境：Valheim 1.0.21（network version 41）、Unity 6、BepInEx 5.4.23.3 / HarmonyX 2.9、`csc` .NET Framework 4.0（C# 5）
- 验证手段（不是纯文本猜测）：
  1. `dev/tools/TypeDump.exe` 导出 `assembly_valheim.dll` 类型签名（本机 TypeDump 运行失败，改用 `dev/tools` 中已有的 dump 文件 + Mono.Cecil 直接读 IL）；
  2. 用 Mono.Cecil 反汇编关键方法（`Character.Damage`、`CheckDeath`、`Character.GetMaxHealth`、`ItemData.Save/Clone/IsSameType`、`Inventory.AddItem/GetAllItems`、`CheatUtils.SetCheated`、`ZNetView.Awake/SetLocalScale` 等），下文标注“IL 已核对”的结论均有 IL 依据；
  3. 用与 `dev/build.ps1` 相同的引用和参数，把当前源码编译到 `%TEMP%`，确认 C# 5 兼容性并收集告警（3 条，见附录 B）；
  4. 只读分析，未修改任何源码。

---

## 0. 结论摘要

| 级别 | 数量 | 最严重的三条 |
|---|---|---|
| **P0** | 3 | ① 击杀奖励链（经验/魂环/魂骨/击杀契合）**永远不会触发**，因为挂在了 `Character.Damage` 上而死亡判定被推迟到 `CustomFixedUpdate`；② 魂环/魂骨用可堆叠的 `Amber` 承载，`ItemData.IsSameType` 只看名字不看 customData → 与普通琥珀合堆，魂环数据被吞或整堆变魂环；③ 武魂装备的数值/名称只存在于运行时克隆的 `SharedData`，存档/重载后回退原版，且刷新逻辑会跳过修复 |
| **P1** | 10 | `AddItem(..., cheated: true, ...)` 触发成就/作弊标记链（会写怪物 ZDO）；洗练后旧武魂装备与旧魂技残留；刷新时“先删后加”导致背包满/预制体名错误时装备永久丢失；`AffixHpPct`（魂环生命%）完全未生效；吸收流程忽略 `RemoveItem` 返回值且 `s_absorbRing` 跨世界残留；联机下伤害/击杀只在 ZDO owner 结算；`EnsureInfo` 只在 Awake 调用且无重试；真身直接改 `Player.transform.localScale`；按键不屏蔽 UI/控制台；调试命令未设 `isCheat/onlyAdmin` |
| **P2** | 约 20 | 性能（`GetMaxHealth` 每次 `GetComponent`+切字符串、标签每 0.15s 分配、每次命中 `Save()`）、过时 API、未使用字段、`LearnedSkills` 编码脆弱、`wuhun.csv` 双手武器列偏移、冷却不存档、UI 文案与交互细节等 |

**最需要先修的三条**：P0-1（核心循环直接失效）、P0-2（存档/物品数据污染）、P0-3（武魂装备数值不持久）。

---

## 1. P0 —— 会崩或核心功能失效

### P0-1 击杀奖励链永远不会执行：`Character.Damage` 不是死亡判定点

- **位置**：`src/DouluoDalu.cs:887-938`（`PatchCharacterDamage`），关键判断在 **`:908` `if (!__instance.IsDead())`**；奖励逻辑在 `:915-932`（杀契合、`SoulRing.DropRing`、`SkillSystem.DropBone`、`soul.AddExp`）
- **问题**：
  - **IL 已核对**：Valheim 1.0 的 `Character.Damage(HitData)` 只做三件事：`m_nview.IsValid()` 检查 → 设置 `hit.m_weakSpot` → `InvokeRPC("RPC_Damage")` → `ret`。**它本身不扣血、不死亡**（伤害在 owner 端的 `RPC_Damage → ApplyDamage` 里执行）。
  - **IL 已核对**：`Character.IsDead()` 直接返回私有字段 `m_isDead`；而 `m_isDead = true` 只发生在 `Character.CheckDeath()`，`CheckDeath` 全程序**只有一个调用点**：`Character.CustomFixedUpdate(dt)`（下一个物理帧）。
  - 因此 `Character.Damage` 的 Postfix 执行时，对“这一击把怪打死”的情况 `IsDead()` 仍然是 `false` → 进入 `:908` 的“未死亡”分支，只加命中契合后 `return`。**击杀经验、击杀 +0.5 契合、魂环掉落、魂骨掉落全部永不发生**。
  - 更糟的是 `__state = IsDead()`（`:890-893`）把“打到已经死了的怪”也排除掉了，所以连“补刀”都不会补发奖励。唯一能进击杀分支的情况几乎不存在。
  - 这解释了为什么 0.5.0 的验收记录都是 `dd_xp` / `dd_absorb` / `dd_dropring`：**真实击杀路径从未被自动化测试覆盖**，而新号升到 10 级后需要第 1 个魂环才能继续，实际游玩会卡死在 Lv.10。
- **建议修法（C# 5，最小改动）**：把 Prefix 的 `__state` 从“是否已死”改成“这一击之前的血量”，Postfix 用血量判断击杀；由于本地 RPC 是同步执行的（`ZRoutedRpc.InvokeRoutedRPC` 目标为本地 peer 时直接 `HandleRoutedRPC`，IL 已核对），单机下单帧内 `GetHealth()` 已被 `SetHealth` 更新为 0，可靠。

```csharp
[HarmonyPatch(typeof(Character), "Damage")]
public static class PatchCharacterDamage
{
    static void Prefix(Character __instance, out float __state)
    {
        __state = (__instance != null) ? __instance.GetHealth() : 0f;   // 打之前
    }

    static void Postfix(Character __instance, HitData hit, float __state)
    {
        try
        {
            if (__instance == null || hit == null) return;
            if (__state <= 0f) return;                 // 之前就已经死了，防止重复结算
            if (__instance is Player) return;

            var attacker = hit.GetAttacker();
            var player = attacker as Player;
            if (player == null || player != Player.m_localPlayer) return;
            var soul = SoulState.Ensure(player);

            if (__instance.GetHealth() > 0.01f)        // 没打死：只加命中契合
            {
                if (soul.IsAwakened && WeaponMatches(player, soul.SoulId)) soul.AddMastery(0.02f);
                return;
            }
            // 击杀：原有 915-932 行逻辑原样搬过来
        }
        catch (Exception e) { DouluoPlugin.Log.LogWarning("kill reward failed: " + e); }
    }
}
```

- **更稳的方案（可选）**：改挂 `Character.ApplyDamage(HitData, bool, bool, HitData.DamageModifier)`（public，IL 已核对：owner 端唯一统一扣血入口），Prefix 记 `GetHealth()`，Postfix 判断 `__state > 0 && GetHealth() <= 0.01f`，`hit.GetAttacker()` 直接可用；注意 `ApplyDamage` 只在 owner 端执行（联机限制见 P1-6）。不要用 `m_lastHit`：它是 `internal` 字段，跨程序集需要反射。
- **验收**：进世界，`dd_killnearest`，日志应出现经验/掉落；在此之前该命令永远不掉环。

---

### P0-2 魂环/魂骨用可堆叠的 Amber 承载，合堆后 customData 被吞或整堆变魂环

- **位置**：
  - `src/SoulRing.cs:13`（`CarrierPrefab = "Amber"`）、`:28-48`（`DropRing`：`drop.m_itemData.Clone()` → `m_customData["dd_year"]` → `ItemDrop.DropItem`）
  - `src/SkillSystem.cs:661-678`（`DropBone` 同样用 Amber + `dd_bone`）
  - `src/ConsoleCommands.cs:223`、`:421`（`dd_ring` / `dd_bone` 直接 `AddItem("Amber", ...)` 再写 customData）
- **问题（IL 已核对）**：
  - `ItemDrop.ItemData.IsSameType(other)` 只比较 `m_shared.m_name`、`m_worldLevel`，以及 `m_shared.m_maxQuality > 1` 时的 `m_quality`；**完全不比较 `m_customData`**。
  - `Amber` 的 `m_maxStackSize` > 1，因此：
    1. **拾取时**：背包里已有普通琥珀 → `Inventory.AddItem(itemData)` 合进已有堆，新物品的 `m_customData["dd_year"]` 被丢弃 → 魂环年份消失（变成普通琥珀）。
    2. **`dd_ring` / 掉落物**：若合进已有琥珀堆，`AddItem` 返回的是**已有堆的 ItemData**（`IL 已核对`：调用 `FindFreeStackItem` 后只把数量加到旧堆上，丢弃来件的 customData），随后 `item.m_customData["dd_year"] = ...` 会把**整堆**标记成魂环；`SoulRing.Absorb` 的 `inv.RemoveItem(ring, 1)` 只扣 1 个，剩下的琥珀仍然带着 `dd_year` → 无限魂环、可反复吸收。
  - `DropBone` 的 `dd_bone` 同理（骨与骨/骨与普通琥珀都会合堆，吸收后扣 1 个但整堆仍带 `dd_bone`）。
- **建议修法（按可靠性排序）**：
  1. **换成不可堆叠载体**：在 `DdDumpItems` 里输出所有 `m_shared.m_maxStackSize == 1` 的 prefab，选一个无害物品当载体（如某个 trophy/任务物品），并把 `SoulRing.CarrierPrefab` 改成它；这是改动量最小的根治方案。
  2. **魂环不进物品栏**：击杀时直接把年份写入 `Player.m_customData` 的 `dd_ring_bag`（如 `"423,764"`），`G` 键从 bag 里取；掉落物只作为“拾取提示”，拾取瞬间立即入 bag 并销毁物品。这样彻底绕开堆叠、交易、丢失问题，也符合“魂环随角色存档”的设计。
  3. **最低限度的防御**：`Absorb` 前要求 `ring.m_stack == 1`，否则先 `ItemData split = ring.Clone(); split.m_stack = 1;` 找一个空位插入再吸收；`DdRing` 改为找空位（`inv.GetEmptySlots()`/`FindEmptySlot`）并用 `AddItem(ItemData)` 加，不要用 `AddItem("Amber", ...)`。
- **验收**：背包先放 10 个普通 Amber，再 `dd_ring 423`，检查是否合堆、年份是否存在、吸收后剩余琥珀是否仍是魂环。

---

### P0-3 武魂装备的数值/名称只存在于运行时克隆的 `SharedData`，重载后回退；刷新逻辑还会跳过修复

- **位置**：`src/SkillSystem.cs:458-500`（`ApplySoulStats`，`:465` `item.m_shared = sd`）、`:540-560`（`ApplySoulArmorStats`，`:547`）、`:562-598`（`RefreshSoulArmor`，`:584` 提前 return）、`:600-631`（`RefreshSoulWeapon`，`:618` 提前 return）
- **问题（IL 已核对）**：
  - `ItemData.Save` 只写 `m_durability / m_dropPrefab / m_pickedUp / m_quality / m_customData / m_worldLevel / m_cheated`，**不写 `m_shared`**；`Load` 时 `m_shared` 从 prefab 重新取。
  - 因此 `ApplySoulStats` 克隆出来的 `m_shared`（自定义伤害、护甲、`m_name = "武魂·剑"`、`m_useDurability=false`、`m_maxQuality=1`）**只活在当前内存**。以下任一情况都会让装备变回原版数值 + 原版名字：
    - 退出重进 / 换世界 / 角色重载；
    - 把装备丢到地上再捡起（`ItemDrop` 的 ZDO 只存上述字段）；
    - 通过箱子/其他玩家传递。
  - 更糟的是刷新逻辑：`s_lastWeaponTier` 是新会话的 `-1`，进世界后第一次 `RefreshSoulWeapon(force:false)` 找到旧 `dd_soulbound` 物品，`oldPrefab == want` → **`:618` 直接 return，永远不会重新 `ApplySoulStats`**。于是“武魂武器”在重启后就是一把原版武器（可强化、可丢弃、可被其他系统当普通武器），只有升到下一档（约每 12 级）才会重新克隆一次。
  - 护甲同理（`:584` 的行为是 `HasSoulArmor = true; return;`）。
  - 附带：`m_durability = 1000f` 大于原版 `m_maxDurability`（如 100），虽然 `m_useDurability=false` 不掉耐久，但 tooltip/耐久条会显示 1000/100。
- **建议修法**：
  - **短期（C# 5，改动小）**：去掉两处提前 return，改成“每次都重新算一遍”，并在切档/进世界/装备变化时调用：
    ```csharp
    if (old != null)
    {
        string oldPrefab = old.m_dropPrefab != null ? old.m_dropPrefab.name : "";
        if (!force && oldPrefab == want)
        {
            ApplySoulStats(old, soul);   // 重载后把数值/名字补回来（幂等：以 prefab 的 shared 为基准重算）
            HasSoulArmor = true;
            return;
        }
        try { inv.RemoveItem(old, old.m_stack); } catch { }
    }
    ```
    并在 `DouluoPlugin.Update` 里加一个 1 秒节流的 `SkillSystem.SyncSoulEquipment(soul, player)`：遍历 `dd_soulbound` 物品，按当前 `SoulId/Level` 重新 `Apply*Stats`（同时处理“档位没变但数值被外部改掉”的情况）。
  - **长期（推荐）**：不要把数值写进 `SharedData`，改为**补丁计算**：`[HarmonyPatch(typeof(ItemDrop.ItemData), "GetDamage")]`、`"GetArmor"`、`"GetBlockPower"` / `"GetHoverName"` 的 Postfix 里，若 `m_customData.ContainsKey("dd_soulbound")` 则用 `SoulState` 覆盖结果。这样存档/网络/重载天然一致，也不需要 `CloneByFields`。代价是要处理质量/等级参数（`GetDamage(int quality, float worldLevel)` 等重载）。
  - 另外把“武魂装备当前档位”写进物品 customData（如 `dd_soul_prefab`），便于重载后判断是否需要换档。

---

## 2. P1 —— 明显 bug

### P1-1 `AddItem(..., cheated: true, ...)`：成就失效 + 每次命中把怪物 ZDO 标记为“作弊”

- **位置**：`src/SkillSystem.cs:587`、`:621`；`src/ConsoleCommands.cs:208`、`:223`、`:421`、`:589`
- **问题（TypeDump/IL 已核对）**：`Inventory.AddItem(string name, int stack, int quality, int variant, long crafterID, string crafterName, bool cheated, bool pickedUp)` —— **第 7 个参数是 `cheated`**，第 8 个才是 `pickedUp`。现在所有调用都传的是 `true, true`，即 `m_cheated = true`。后果：
  - `ItemData.m_cheated` 会被 `ItemData.Save` 写进存档，永久保留；
  - `Inventory.AnyCheatedItem()` 为 true → `Achievements.IsCheatedAtAll()` 为 true（成就被判定为作弊，Steam 成就不计入）；
  - `Character.ApplyDamage` 里：若攻击者是玩家且 `Inventory.CheatedDamagingItemEquipped()`（装备了带伤害的 cheated 物品）→ `CheatUtils.SetCheated(受击者 ZDO, true)`，即 `zdo.Set(ZDOVars.s_cheated, 2, false)`。**每次用武魂武器命中怪物，都会把该怪物的 ZDO 写上永久作弊标记**（随世界存档保存）；`PlayerProfile.s_bypassCheatChecks` 为 false 时无法避免。
- **建议修法**：第 7 个参数传 `false`：
  ```csharp
  var item = inv.AddItem(want, 1, 1, 0, 0L, "", false, true);  // cheated=false, pickedUp=true
  ```
  调试命令 `dd_give` 若确实想标记为作弊，再单独传 `true`（但建议默认 false，避免污染世界）。

### P1-2 洗练/换武魂后旧武魂装备残留，且旧武魂魂技仍可释放

- **位置**：`src/DouluoDalu.cs:263-274`（按 `SoulId` 分支决定调 `RefreshSoulWeapon` 还是 `RefreshSoulArmor`）；`src/SkillSystem.cs:562-631`（两个 Refresh 的查找范围不对称）；`src/SkillSystem.cs:253-262`（`Cast` 只按 slot 找技能，不校验 `WuhunId`）
- **问题**：
  - `RefreshSoulArmor` 只找 `Helmet/Chest/Legs` 类型的 `dd_soulbound`；`RefreshSoulWeapon` 找**任意** `dd_soulbound`（包括护甲）。
    - 从 W01（剑）洗成 W12（胸甲）：`RefreshSoulArmor` 找不到旧剑（类型不符）→ **旧剑永远留在背包/手上**；玩家同时拥有旧武魂武器和新武魂护甲。
    - 从 W11（头盔）洗成 W01（剑）：`RefreshSoulWeapon` 把正在穿的护甲当 `old` 删掉，再塞一把剑 → 玩家可能瞬间“裸奔”，且旧护甲数值丢失。
  - 洗练只改 `SoulId/Name/Category`，**不清 `dd_skills`**；`Cast(soul, player, slot)` 只按槽位找 `Type=="active"` 的技能，不检查 `skill.WuhunId`。所以旧武魂的主动技能会一直能放（名字/前缀、伤害都还在），与新武魂混用。
- **建议修法**：统一一个 `SoulEquipment.Sync(soul, player)`：
  ```csharp
  public static void SyncSoulEquipment(SoulState soul, Player player)
  {
      // 1) 先算出当前目标（武器 or 护甲 or 无）
      // 2) 遍历所有 dd_soulbound 物品：类型/部位/prefab 与目标不符的 RemoveItem
      // 3) 目标缺失则 AddItem + Apply*Stats + EquipItem（先加后删，见 P1-3）
  }
  ```
  在 `Awaken`/`Reroll`/`SetSoul`/进世界/升档时都调用它。
  技能侧：洗练时清空 `dd_skills`（或按 `soul.SoulId` 过滤，`PoolFallback` 映射也要算祖先 ID），`Cast` 里加：
  ```csharp
  if (!string.IsNullOrEmpty(skill.WuhunId) && skill.WuhunId != soul.SoulId
      && !SkillSystem.PoolFallbackContains(skill.WuhunId, soul.SoulId)) { ShowMsg("该魂技不属于当前武魂"); return false; }
  ```

### P1-3 刷新武魂装备“先删后加”：背包满/预制体名错误时装备永久丢失

- **位置**：`src/SkillSystem.cs:581-595`（先 `RemoveItem(old, old.m_stack)`，再 `AddItem(want, ...)`）、`:615-628` 同理
- **问题**：`AddItem` 失败（背包满、`want` 不存在于 `ObjectDB`）时返回 `null`，代码只判断 `if (item != null)`，**旧装备已经被删掉**，新装备没进来 → 玩家的武魂武器/护甲凭空消失；且 `player.EquipItem(item)` 的返回值被忽略。
  另外 `want` 来自 `WeaponTiers`/`ArmorTiers` 里的硬编码 prefab 名（如 `SwordNiedhogg`、`SwordGold`、`AxeGold`、`HelmetDNHeavy`、`ArmorDeepNorthHeavyChest`、`ArmorDeepNorthHeavylegs` 等）。除少量档位在 0.4.1/0.5.0 实测过（KnifeBlackMetal、KnifeChitin、ArmorPaddedCuirass），**其余名字未核对**；不存在时 `AddItem` 只会打一条 `Failed to find item prefab ...` 然后返回 null。
- **建议修法**：
  ```csharp
  var item = inv.AddItem(want, 1, 1, 0, 0L, "", false, true);
  if (item == null) { DouluoPlugin.ShowMsg("武魂装备生成失败（背包已满或预制体名错误：" + want + "）"); return; }
  item.m_customData["dd_soulbound"] = "1";
  ApplySoulStats(item, soul);
  if (!player.EquipItem(item)) DouluoPlugin.ShowMsg("武魂装备已放入背包（自动装备失败）");
  if (old != null) { try { inv.RemoveItem(old, old.m_stack); } catch { } }   // 成功后再删旧
  ```
  并在启动时用 `ObjectDB.instance.GetItemPrefab(name)` 逐个校验两张表，把缺失项写日志（或直接 `SelfTest` 里加一项）。
- **验证**：`dd_weaponinfo` 打印“目标/当前”；把背包塞满后升档，观察装备是否消失。

### P1-4 魂环生命%加成（`AffixHpPct`）完全未生效；被动技能完全无效

- **位置**：`src/DouluoDalu.cs:442`（字段）、`:635`/`:682`（读写）、`:559`（只用于 HUD 文本）；`src/MonsterYear.cs:262`（`PatchGetMaxHealth` 对 Player 直接 `return`）；`src/SkillSystem.cs:654-655`（魂骨 +4% 也是写进同一个未使用字段）
- **问题**：`AffixHpPct` 从未参与任何生命计算：`PatchGetMaxHealth` 的第一行就是 `if (__instance is Player) return;`。玩家吸收“壮硕/再生/铁壁”等魂环、以及吸收魂骨后的“生命 +4%”**全部只是 HUD 上的一串数字**，没有任何实际效果。同理 `SoulState.PassiveScale`（`:574-577`）没有任何调用点，`GrantFromRing` 学到的 `type=="passive"` 技能也从不参与任何数值（只有 `ActiveSkillCount` 统计主动技能）。
- **建议修法**：给 `PatchGetMaxHealth` 补玩家分支（注意只对本地玩家生效，避免联机把别人的血量按自己的魂环算）：
  ```csharp
  static void Postfix(Character __instance, ref float __result)
  {
      try
      {
          if (__instance is Player)
          {
              if (__instance != Player.m_localPlayer) return;
              var soul = SoulState.Local;
              if (soul != null && soul.AffixHpPct > 0f)
                  __result *= 1f + soul.AffixHpPct / 100f;
              return;
          }
          var info = __instance.GetComponent<DdMonsterInfo>();
          if (info != null && info.Year > 0)
              __result *= MonsterYear.HpMult(info.Year) * Affix.HpMultiplier(info.AffixCsv);
      }
      catch { }
  }
  ```
  同时 `SoulState.Ensure` 读档后、每次 `Affix*` 变化后，需要刷新一次玩家血量：Valheim 的 `Character.SetHealth` 只把传入值写进 ZDO（低血量会钳到 0，但**不会**自动向上补到新上限），所以魂环/魂骨加完上限后当前血量不会跟着涨，HUD 会显示“当前/更大上限”的空条。可在吸收/升级成功后按增量补血：
  ```csharp
  float before = player.GetMaxHealth();
  // ... 修改 AffixHpPct / PhysiqueBonus ...
  float after = player.GetMaxHealth();
  if (after > before) player.SetHealth(Mathf.Min(after, player.GetHealth() + (after - before)));
  ```
  被动技能建议至少接一个“全局加成”入口（伤害/减伤/移速），按 `PassiveScale` 缩放后在 `PatchScaleDamage` 里用。

### P1-5 吸收魂环流程：忽略 `RemoveItem` 返回值 + `s_absorbRing` 跨世界残留 → 白嫖魂环

- **位置**：`src/SoulRing.cs:91-98`（`inv.RemoveItem(ring, 1)` 的返回值被丢弃，随后无条件 `RingsAbsorbed++`）；`src/DouluoDalu.cs:176-183`（离开世界时只清 `SoulState.Local`，**不清 `s_absorbRing`**）、`:237-245`（3 秒计时后直接 `Absorb`，不校验物品是否还在背包）
- **问题**：以下情况都会“没有消耗魂环却增加环数”：
  1. 按 G 开始 3 秒读条后立刻退出世界/重进（`s_absorbRing` 是插件实例字段，跨世界存活；计时用的是 `Time.time`，重进时早已到期）；
  2. 3 秒内把魂环丢地上/放进箱子/交易走；
  3. 魂环因合堆被合并/拆分（见 P0-2）。
- **建议修法**：
  ```csharp
  // DouluoPlugin.Update 的 !inWorld 分支
  s_absorbRing = null;
  s_absorbEnd = 0f;

  // SoulRing.Absorb 里，动手之前先确认物品仍在背包且只有 1 个
  var inv = p.GetInventory();
  if (inv == null || !inv.ContainsItem(ring)) { Msg("魂环已不在背包中"); return false; }
  if (ring.m_stack != 1) { Msg("魂环堆叠异常，请拆分成单个再吸收"); return false; }
  ...
  if (!inv.RemoveItem(ring, 1)) { Msg("魂环移除失败"); return false; }   // 失败就不要加环
  ```

### P1-6 联机：伤害/击杀只在 ZDO owner 端结算，远程玩家没有经验/掉落/抗性

- **位置**：`src/DouluoDalu.cs:902-904`（用 `hit.GetAttacker() == Player.m_localPlayer` 判断）、`:908`（死亡判断）、`src/MonsterYear.cs:148-171`（玩家受击抗性用 `SoulState.Local`）
- **问题（IL 已核对）**：
  - `Character.Damage` 把伤害 RPC 给 **ZDO 的 owner**（`ZNetView.InvokeRPC` 无参重载取 `m_zdo.GetOwner()`）。玩家攻击时，调用发生在攻击者客户端；实际扣血/死亡在 owner（通常是房主）端。房主端的 `Character.Damage` **不会被再次调用**（`RPC_Damage` 直接走 `ApplyDamage`），所以：
    - 远程客户端击杀怪物：攻击者客户端 `IsDead()` 为 false（且没有 P0-1 的修复也一样），房主端没有 Postfix → **客户端拿不到经验/魂环/魂骨**；
    - 只有房主自己击杀时才会结算。
  - 抗性/护盾同理：`PatchScaleDamage` 的 `__instance is Player` 分支在**调用者**（怪物 AI 的 owner，通常是房主）客户端执行，用的是房主的 `SoulState.Local`；受害者的客户端收到的是已经序列化好的 `HitData`，走 `RPC_Damage → ApplyDamage`，**不会再次经过 Damage 补丁** → 远程玩家的抗性/护盾根本不生效，而且如果房主自己是受害者，房主的抗性会被错误地套到任意 Player 上。
- **建议修法**：
  - 若定位为单机 Mod：在 README/启动日志明确“仅单机”，并跳过联机结算；
  - 若要联机：把“击杀奖励”改成自定义 RPC（本环境已装 Jotunn，日志里有 `Jotunn.Managers.NetworkManager Registering 2 custom RPCs`，可用 `Jotunn.Managers.NetworkManager` 注册；或直接 `ZRoutedRpc`）——owner 端判定击杀后，把 `attackerPeerID` 对应的玩家作为目标发 RPC，由该玩家客户端写自己的 `m_customData`；
  - 抗性改为在**受害者自己的客户端**处理：patch `Character.RPC_Damage`（private）或用 `Character.ApplyDamage` 的 Prefix 在 `IsOwner()` 端（受害者即 owner）应用 `SoulState.Ensure(受害者)` 的抗性。

### P1-7 `MonsterYear.EnsureInfo` 只在 `Character.Awake` 调用，失败无重试 → 客户端缺年份/缺 HP 加成/缺标签

- **位置**：`src/MonsterYear.cs:85-126`（`EnsureInfo`，`:100` `if (!nv.IsOwner()) return null;`）、`:234-253`（`PatchCharacterAwake` 是唯一调用点）、`:255-271`（`PatchGetMaxHealth` 没有懒初始化）
- **问题**：
  - `Character.Awake` 的 Postfix 只跑一次。若此刻 `ZNetView.IsValid()` 为 false（`ZNetView.Awake` 尚未消费静态 `m_initZDO`，取决于 prefab 组件顺序）或 `nv.IsOwner()` 为 false（联机客户端上，ZDO owner 是房主），`EnsureInfo` 直接返回 null，**之后再也没有机会创建 `DdMonsterInfo`**。
  - 后果：该怪物永远没有年份标签、`PatchGetMaxHealth` 不加成（客户端看到的血条上限与房主不一致）、`PatchScaleDamage` 不加成伤害、死亡也不掉环。
  - 单机下 `ZNetScene.CreateObject` 用 `Instantiate(prefab, zdo.GetPosition(), zdo.GetRotation())` 并提前设置 `ZNetView.m_initZDO`（IL 已核对），所以 Awake 里通常能拿到 ZDO/坐标——但这是**依赖 prefab 组件顺序**的隐式契约，换 prefab/换版本就会坏。
- **建议修法**：在 `PatchGetMaxHealth`（或 `MonsterLabels.Update` 扫描时）加懒重试：
  ```csharp
  var info = __instance.GetComponent<DdMonsterInfo>();
  if (info == null) info = MonsterYear.EnsureInfo(__instance);   // 幂等：有 dd_year 就只创建组件
  ```
  并把 `EnsureInfo` 的 `if (!nv.IsOwner()) return null;` 改成“非 owner 时如果 ZDO 里已有 `dd_year`，也允许创建组件（只读）”；`DdMonsterInfo` 里缓存 `HpMult/DmgMult/AffixText`，避免每次 `GetMaxHealth` 重新算（见 P2-3）。

### P1-8 武魂真身直接改 `Player.transform.localScale`

- **位置**：`src/SkillSystem.cs:339`（`player.transform.localScale = new Vector3(1.3f, 1.3f, 1.3f)`）、`:351`（`TickTrueBody` 恢复成 `Vector3.one`）
- **问题**：
  - Valheim 1.0 的 `ZNetView` 用 ZDO 的 `s_scaleHash/s_scaleScalarHash` 同步物体缩放（`ZNetView.Awake` 会 `set_localScale`，`SetLocalScale` 才会 `SyncScale` 写 ZDO，IL 已核对）。直接改 `transform.localScale`：本机生效但**不会同步给其他玩家**；某些 prefab 上 `ZNetView.Awake` 若晚于 `Character.Awake` 还会被覆盖回 ZDO 的缩放。
  - 放大 Player 根节点会同时放大 `CapsuleCollider`（碰撞体变宽变高，可能卡门/卡地形）和摄像机挂点（`m_eye/m_head` 是子节点，视角抬高），但 `GetRadius()/GetHeight()` 返回的是未缩放的 collider 字段 → 交互距离与碰撞体不一致。
  - 恢复用 `Vector3.one` 会覆盖其他系统对玩家缩放的修改；玩家在真身期间死亡/退出世界时恢复路径也不完整。
- **建议修法**：
  ```csharp
  private static Vector3 s_origScale = Vector3.one;
  public static void TrueBody(...) {
      var vis = player.GetVisual();          // Character.GetVisual() 是 public
      if (vis != null) { s_origScale = vis.transform.localScale; vis.transform.localScale = s_origScale * 1.3f; }
      // 或者 nview.SetLocalScale(...) 走网络同步
  }
  public static void TickTrueBody(...) {
      var vis = player.GetVisual();
      if (vis != null) vis.transform.localScale = s_origScale;
  }
  ```
  并在 `Player.OnDeath`/离开世界时强制恢复。

### P1-9 按键不屏蔽 UI/控制台/聊天，且 9 个魂技键 + Y/U/F7-F9 全部硬编码

- **位置**：`src/DouluoDalu.cs:221`（G）、`:248-259`（Z X C V B N M , .）、`:258-259`（Y/U）、`:296-317`（F7/F8/F9）；`src/AwakenPanel.cs:113-120`（1/2/3/4）、`:101`（每帧解锁光标）
- **问题**：
  - Valheim 控制台（F5）打开时 `UnityEngine.Input` 仍然有键值：输入 `dd_xp` 会触发 X 槽技能，输入 `dd_truebody` 里的 `u`/`y` 会开真身/附体，输入 `dd_reroll` 会触发技能…… 聊天/改名/告示牌输入同样。`P`（默认觉醒键）也会在输入时开关面板。
  - 无 `TextInput.IsVisible()` / `Menu.IsVisible()` / `InventoryGui.IsVisible()` / `Hud.InRadial()` 判断（这些 API 都已用 Cecil 确认存在）。
  - 硬编码键位与原版冲突：`M` 是地图、`X` 是坐下、`Z` 是收/持武器（不同版本可能略有差异），`B/N/,/.` 也各有绑定；魂技释放（`SkillSystem.Cast`）没有“空槽不提示”的节流，误按时每按一次弹一条“魂技槽 N 为空”。
- **建议修法**：在 `Update` 开头加：
  ```csharp
  private static bool UiBlocksInput()
  {
      if (Menu.IsVisible()) return true;
      if (TextInput.IsVisible()) return true;
      if (InventoryGui.IsVisible()) return true;
      if (Hud.InRadial()) return true;
      if (Terminal.instance != null)
      {
          var win = Traverse.Create(Terminal.instance).Field("m_chatWindow").GetValue<RectTransform>();
          if (win != null && win.gameObject.activeInHierarchy) return true;
      }
      return false;
  }
  ```
  9 个魂技键改为 `ConfigEntry<KeyCode>`（默认避开 `M/X/Z`），并要求按住 `Alt`/`Ctrl` 修饰键；空槽提示加 1 秒节流。

### P1-10 调试命令未设置 `isCheat / onlyAdmin / hideBehindDevCommands`

- **位置**：`src/ConsoleCommands.cs:42-105`（所有 `new Terminal.ConsoleCommand(..., false, false, false, false, false, false, null, false, false, false)`）
- **问题（TypeDump 已核对）**：构造函数 13 个参数，顺序为 `(command, description, action, isCheat, isNetwork, onlyServer, isSecret, allowInDevBuild, hideBehindDevCommands, optionsFetcher, alwaysRefreshTabOptions, remoteCommand, onlyAdmin)`。当前全部传 `false` → `isCheat=false` 意味着**不需要 `devcommands` 就能执行**；`onlyAdmin=false` 意味着联机时**任何装了 Mod 的客户端**都能执行 `dd_give`/`dd_xp`/`dd_setsoul`/`dd_killnearest`（绕过作弊限制、直接刷物品/经验/武魂）。
- **建议修法**：写一个工厂方法，调试类命令一律 `isCheat=true`，只读类命令保持 false：
  ```csharp
  private static Terminal.ConsoleCommand Cmd(string name, string desc, Terminal.ConsoleEvent ev, bool cheat)
  {
      return new Terminal.ConsoleCommand(name, desc, ev,
          cheat, false, false, false, true, true, null, false, false, cheat);
  }
  ```
  `dd_give/dd_xp/dd_setsoul/dd_ring/dd_bone/dd_dropring/dd_killnearest/dd_affix/dd_truebody/dd_weapon/dd_cast/dd_absorb*` 全部 `cheat:true`。

---

## 3. P2 —— 潜在问题 / 性能 / 可维护性

### 3.1 性能

| # | 位置 | 问题 | 建议 |
|---|---|---|---|
| P2-1 | `MonsterYear.cs:262-267` | `PatchGetMaxHealth` 每次都 `GetComponent<DdMonsterInfo>()` + `Affix.HpMultiplier`（内部 `Split(',')` + `List` + 线性 `ById`）。`GetMaxHealth` 在战斗/HUD/`GetHealth` 里被高频调用（每个怪每帧多次），每次都有字符串/列表分配 | 在 `DdMonsterInfo` 里缓存 `HpMult/DmgMult/AffixText`（创建时算一次）；`GetMaxHealth` 里只读缓存 |
| P2-2 | `MonsterYear.cs:139-147` | `PatchScaleDamage` 每次命中都 `Affix.DmgMultiplier(info.AffixCsv)`（再分配一次 List） | 同上，用 `info.DmgMult` |
| P2-3 | `MonsterLabels.cs:51-89` | 每 0.15s `new List<Character>` + 排序（比较器里每个比较算 2 次 `Vector3.Distance`）+ 每个标签 `Affix.Display`（Split+List+Join）+ `Camera.main` 查找 + `GetComponent<Canvas>` | 复用静态 `List`；按 `ZDOID`/`Character` 缓存 `DdMonsterInfo` 和词缀文本；`Camera.main` 缓存；距离用 `sqrMagnitude` 比较；标签只更新变化的文本 |
| P2-4 | `DouluoDalu.cs:480-489`、`DouluoHud.cs:236` | `ActiveSkillCount` 每次 HUD 刷新都 `ParseLearned`（`Split(';')` + List + `Split('|')` × N）；`Bones.Split(',')` 同样 | `SoulState` 里缓存解析结果，`LearnedSkills/Bones` 变化时置脏 |
| P2-5 | `DouluoDalu.cs:796-802`（`AddMastery` → `Save`）、`SkillSystem.cs:307`（每次施法 `Save`） | 每次命中/每次施法都把 24 个键写进 `m_customData`（大量 `ToString` + 字典写入） | 标记脏，按 1~2 秒或关键事件（升级/吸收/退出世界）统一 `Save()` |
| P2-6 | `MonsterYear.cs:196-232`（`PatchGetSetCount`） | 每次 `GetSetCount` 调用都 `GetAllItems()` + 全背包遍历；`GetSetCount` 会被装备/套装 tooltip/移动加成一帧多次调用 | 用 `Inventory.GetEquippedItems()` 只遍历已装备；或加帧内缓存（`Time.frameCount`） |
| P2-7 | `MonsterYear.cs:114-124` | `EnsureInfo` 里 `Affix.Roll`（`new List<AffixDef>(All)` + 结果 List）每个怪生成时两次分配 | 可接受；若怪量极大可改成静态数组 + 洗牌 |

### 3.2 健壮性 / 编译

| # | 位置 | 问题 | 建议 |
|---|---|---|---|
| P2-8 | `ConsoleCommands.cs:321` | `Object.FindObjectsOfType<ItemDrop>()` 在 Unity 6 已 `[Obsolete]`（CS0618），且全场景扫描很慢 | `FindObjectsByType<ItemDrop>(FindObjectsSortMode.None)`；只在调试命令里用，问题不大 |
| P2-9 | `SkillSystem.cs:430-431` | 未使用字段 `s_sharedFields`/`s_attackFields`（CS0169） | 删除 |
| P2-10 | `DouluoDalu.cs:319-322` 等 | 大量 `catch (Exception e) { Log.LogWarning("... " + e.Message); }` 丢栈；`SoulState.Write`/`Read` 的 `catch {}` 完全静默 | 至少 `e` 整体输出（`LogWarning(e)`）；保留关键路径的堆栈，便于线上排查 |
| P2-11 | `DouluoDalu.cs:237-245` | `s_absorbRing` 是 `ItemDrop.ItemData`，跨帧持有；物品被合堆/销毁后引用仍非空（Unity 对象析构时 `== null` 才成立，`ItemData` 是纯 C# 对象，永远不会变 null） | 见 P1-5；只存 `ItemData` 的引用 + 每帧 `ContainsItem` 校验 |
| P2-12 | `DouluoDalu.cs:300-317`、`:855-870` | F8/F9/`DebugAbsorbRing` 里 `MessageHud.instance.ShowMessage` 未判空（同文件其他位置都有判空）；`DebugAbsorbRing` 先 `RingsAbsorbed++`/`Save()` 再弹消息，消息 NRE 时状态已改 | 统一走 `DouluoPlugin.ShowMsg`；先做完整校验再改状态 |
| P2-13 | `SkillSystem.cs:311-327` | `DamageArea` 的 `HitData` 只填了 `m_damage.m_damage` 和 attacker，没填 `m_point/m_dir/m_skill/m_hitType/m_staggerMultiplier`。`ApplyDamage` 用 `hit.m_point` 显示伤害数字 → 数字会出现在世界原点（(0,0,0)），命中特效也在原点；不填 `m_skill` 则不加武器技能经验 | 至少 `hit.m_point = c.transform.position + Vector3.up * 1.2f; hit.m_dir = (c.transform.position - center).normalized; hit.m_hitType = HitData.HitType.PlayerHit`（枚举名以实际为准）；`hit.m_skill = Skills.SkillType.ElementalMagic` 之类 |
| P2-14 | `SkillSystem.cs:314` | `Character.GetAllCharacters()` 返回**内部静态列表** `s_characters`（IL 已核对）。`DamageArea` 造成伤害可能触发死亡/召唤 → 列表在遍历中被修改（`for` 用 `Count` 每次重读，新增会被“顺带打一下”，移除会跳过） | 先 `var chars = new List<Character>(Character.GetAllCharacters());` 再遍历 |
| P2-15 | `SkillSystem.cs:229-251` | `SpawnVfx` 用 `ZNetScene.instance.GetPrefab(name)` + `Object.Instantiate` + `Destroy(go, 3f)`。若该 prefab 带 `ZNetView`，无 ZDO 直接实例化会产生网络错误/“Double Znetview”类日志；`Destroy` 网络对象也可能报错；`VfxFor` 里的 `vfx_Potion_health_medium`/`fx_shield_start`/`fx_Adrenaline1`/`fx_backstab`/`fx_dynamite_explosion`/`fx_fenring_icenova`/`fx_crit` 名字**未经核对**（`dd_dumpeffects` 命令刚加，建议先用它导出真实名单） | 用 `EffectList`/原版 `TimedDestruction` 的 VFX prefab；找不到时静默跳过；`Instantiate` 后对带 `ZNetView` 的 prefab 用 `ZNetScene` 的正式创建流程 |
| P2-16 | `AwakenPanel.cs:54-60` | 若面板构建时 `EventSystem.current == null` 就自建 `EventSystem + StandaloneInputModule`；之后游戏自己的 EventSystem 加载 → 场景里两个 EventSystem（Unity 会警告，UI 输入可能异常） | 只在确认游戏 EventSystem 不存在且不会创建时自建；或改为监听 `EventSystem.current` 懒加 `StandaloneInputModule` |
| P2-17 | `AwakenPanel.cs:101` | 面板显示期间每帧 `Cursor.lockState = None; Cursor.visible = true;`，关闭时未恢复 | 关闭时恢复 `CursorLockMode.Locked`（或记录原状态）；用 `Player.m_localPlayer` 的输入锁而不是每帧强改 |
| P2-18 | `DouluoHud.cs:186-192` | `SetVisible(false)` 关掉的是整个 Canvas，而怪物标签（`LabelTexts`）是同一 Canvas 的子物体 → **`CfgHud=false` 时 `CfgRingLabels=true` 也不显示标签** | 标签放到独立 Canvas（或独立 CanvasGroup），与 HUD 的显隐解耦 |
| P2-19 | `DouluoHud.cs:208-210` | `soul.LevelCap + 10`：9 环时 `LevelCap=99`，满级显示“需吸收魂环解锁 Lv.109” | 满级单独文案；`Mathf.Min(LevelCap + 10, CfgMaxLevel)` |
| P2-20 | `DouluoHud.cs:245-248` | `OnDestroy` 只清 `Instance`，不清 `LabelTexts/LabelRects`。若 Host 被销毁后重建，两个静态列表会积累已销毁的 `Text`（Unity 伪 null），`MonsterLabels.Update` 每 0.15s 抛 `MissingReferenceException`（被 catch 但会刷日志） | `OnDestroy` 里 `LabelTexts.Clear(); LabelRects.Clear();` |
| P2-21 | `DouluoHud.cs:44-57` | 字体只靠系统字体 `Microsoft YaHei/SimHei/SimSun/Arial`；Proton/Linux、精简版 Windows 上会全部缺失，回退 `LegacyRuntime.ttf` **不含 CJK** → 中文全是方块（不崩，但 UI 不可读） | 随插件附带一个中文 TTF（`Font.CreateDynamicFontFromOSFont` 之外用 `AssetBundle`/`Resources` 加载），或改用 TMP + 自带 SDF 字体（设计文档本来就是 TMP 方案） |
| P2-22 | `DouluoDalu.cs:172-178` | `CfgEnabled=false` 时直接 `return`，HUD 不会隐藏（上次的可见状态保留）；`CfgHudLeft/CfgHudBottom/CfgRingCaps` 只在 `BindConfig`/`Build` 时读取，改配置必须重启 | 关闭总开关时 `SetVisible(false)`+`AwakenPanel.Hide()`；配置项加 `SettingChanged` 回调 |
| P2-23 | `DouluoDalu.cs:90-94` | `CfgSelfTest` 默认 `true`，每次启动跑 16 条自检并写日志 | 默认改 `false`，只在 `dd_selftest` 时跑 |

### 3.3 存档 / 数据一致性

| # | 位置 | 问题 | 建议 |
|---|---|---|---|
| P2-24 | `SkillSystem.cs:41-45`、`:122-140` | `LearnedSkills` 用分号分技能、竖线分字段，**没有转义**。当前 `skills.csv` 828 行已核对：不含分号/竖线，技能名不含逗号（全表 18 列、无引号），所以**现在不会冲突**；但任何后续数据里出现分号/竖线会静默截断，且 `FromSaved` 只用 `p.Length < 6` 兜底 | 改成 `Escape/Unescape`（替换反斜杠+分号/竖线），或直接改用 `ZPackage`/JSON 存到 `m_customData`；`SaveLearned` 里过滤非法字符 |
| P2-25 | `SkillSystem.cs:203-208` | 9 个槽用满后 `while (SlotUsed(...) && slot < 9)` 退出时 `slot==9`，新技能仍然写进槽 9 → 槽 9 有两个技能，`Cast` 永远只放第一个，后学的技能不可用且仍占存档 | 满槽时拒绝（返回 null 并提示“魂技槽已满”），或按 8 个槽上限设计 |
| P2-26 | `DouluoDalu.cs:450-463` | `Cooldowns/TrueBodyUntil/TrueBodyReady/DmgBuff*/ShieldUntil` 全部是运行时字段，不写 `m_customData` → **重登后所有冷却（含真身 10 分钟 CD）重置**，可反复“开真身→重登→再开” | 把 `TrueBodyReady`（绝对 `Time.time` 无意义，改存剩余秒数/UTC 时间戳）和槽位 CD 写进 `m_customData`，`Ensure` 时恢复 |
| P2-27 | `DouluoDalu.cs:504-517`、`SoulRing.cs:71-89` | `AbsorbSlot` 只按 `RingsAbsorbed` 递增，不校验等级；1 级玩家只要有 9 个高年份魂环就能连吸 9 个（等级上限直接到 99），与设计“每 10 级 1 环”不符 | `Absorb` 增加 `if (soul.Level < SoulMath.LevelCap(soul.RingsAbsorbed, max) ) return false;` 之类的等级门槛（或要求 `Level >= 10*(RingsAbsorbed+1)`） |
| P2-28 | `SoulRing.cs:78-89` | 反噬只扣 30% 最大生命，没有设计里的“昏迷 3 秒”；`SetHealth` 在 owner 端才生效（联机客户端扣血无效） | 用 `Player.Stagger`/`SEMan.AddStatusEffect("SE_Stagger")` 或 `Character.FreezeFrame(3f)`；扣血改为 `p.UseHealth(...)` 或 RPC |
| P2-29 | `DouluoDalu.cs:524-538`、`Affix.cs:145-157` | `AddResistance` 统一 `Min(60, ...)`，没有“防御系武魂上限 80%”的特例；`Affix.ApplyToSoul` 只实装生命/伤害/抗性/体质，`keen/leech/swift/frenzy/...` 对玩家无任何效果 | 在 `SoulState` 里加 `ResCap`（按武魂类别 60/80），`AddResistance` 用实例 cap；未实装词缀在 `BonusText`/tooltip 里标注“未生效”或补效果 |
| P2-30 | `DouluoDalu.cs:670-695`、`:617-656` | `Ensure` 读档后只做 `Level > LevelCap` 钳制，**没有**做“环数 vs `dd_ring_years` 条数”“技能槽重复”“Bones 部位重复”等一致性修复 | 读档后跑一次 `Validate()`：环数=年份条数、技能按槽去重、`Bones` 去重；发现异常写日志并修复 |
| P2-31 | `WuhunData.cs:110-115` | `wuhun.csv` 实际列是 `wuhun_id,wuhun_category,wuhun_name,alias,two_handed,base_panel_mult,growth_mult`，代码读 `parts[5]` 当 `two_handed`（**应为 `parts[4]`**）。W19/W20/W21 的 `1,1.35,1.20` 里 `parts[5]="1.35"` → `int.TryParse` 失败 → **全表 `TwoHanded` 永远 false**；`base_panel_mult`/`growth_mult`（设计里双手武器 ×1.35 面板、×1.20 成长）根本没有字段读取 | 修正索引为 `parts[4]`；给 `WuhunDef` 加 `BasePanelMult/GrowthMult` 并在 `ApplySoulStats` 里乘到 `dmg`/成长上；`Alias/TwoHanded` 目前无人使用，实现或删除 |
| P2-32 | `DouluoDalu.cs:579-582` | `RerollCost = base * (int)Math.Pow(growth, count)`：`growth=2` 时第 31 次洗练 `2^31` 溢出为 `int.MinValue`/负数 → 材料检查恒通过，洗练免费 | 用 `long`/`float` 计算并 `Min(maxCost, ...)`，或 `count` 上限 |

### 3.4 UI / 交互

| # | 位置 | 问题 | 建议 |
|---|---|---|---|
| P2-33 | `DouluoDalu.cs:139`（`ShowMsg`） | `ShowMessage(..., showDespiteHiddenHUD:false, log:false)`：打开背包/菜单（HUD 隐藏）时，吸收/升级/反噬提示**看不到**；也不写日志 | 第 5 个参数改 `true`（HUD 隐藏时仍显示），第 6 个 `false` 可保留 |
| P2-34 | `DouluoDalu.cs:248-262` | 死亡状态下仍可施放技能/开真身（只对回魂力做了 `IsDead` 判断） | 统一在技能/真身入口加 `if (player.IsDead()) return;` |
| P2-35 | `AwakenPanel.cs:122-136` | 面板显示时左键点击会做一次 Raycast 并写 `LogInfo`（调试残留），每次点击都分配 `PointerEventData/List<RaycastResult>` | 删除或改为 `CfgDebugKeys` 控制 |
| P2-36 | `DouluoHud.cs:203` | 标题行 `武魂：{0}（{1}） {2} {3:0.#}%` 在 1920×1080 下 282 宽、字号 15，中文名较长时溢出（`horizontalOverflow=Overflow`，会压到右侧） | 拆两行或缩短（“未觉醒”时隐藏契合度部分） |
| P2-37 | `ConsoleCommands.cs:260` | `dd_nearest` 打印 `best.m_name`（本地化 key，如 `$enemy_greyling`） | `Localization.instance.Localize(best.m_name)` |

### 3.5 未实现 / 与设计文档的偏差（非 bug，但会影响验收）

- **双手武器 1.35 面板 / 1.20 成长**：数据表有列，代码无字段（见 P2-31）。
- **武魂护甲套装自适应**：`MonsterYear.cs:195-232` 已新增 `PatchGetSetCount`（目标类型 `Humanoid`，签名 `private int GetSetCount(string setName)`，**IL 已核对正确**）；但 `SkillSystem.HasSoulArmor` 只置 true 从不复位（`SkillSystem.cs:510/584/593`），`AnySoulArmorEquipped`（`:512-530`）无人调用。当前因为 Postfix 里还会按 `m_equipped` 重新数 `soulArmors == 1`，静态标志失效暂时不致命；建议删掉静态标志，Postfix 直接用 `AnySoulArmorEquipped(__instance)`，并加 1 帧缓存（P2-6）。
- **套装效果“万能套装件”**：只在 `__result == setSize - 1` 时 +1，若玩家穿 1 件真套装 + 武魂甲，`__result=1`、`setSize-1=2` → 不加成（符合“混搭不强行凑套”）；但穿 2 件真套装 + 武魂甲时 `__result=2` → 3 ✓。逻辑与设计一致，保留。
- **每吸收 1 环全抗 +1%、同源 ×1.25、魂环魂力点转化、防御系抗性上限 80%、武魂试炼 +10 契合、魂骨 6 部位套装效果、弓/弩耗魂力、武魂装备不可强化/不可丢弃拦截、吸收成功率（50% 安全线→35%）与昏迷**：均未实现。
- **被动魂技**：`GrantFromRing` 会给被动（`type=="passive"`），但没有任何代码消费（`PassiveScale` 全局未被调用）→ 玩家看到的“习得 XXX（被动）”没有任何数值效果（见 P1-4）。

---

## 4. 附录 A：关键 Valheim 1.0 API 核对结果（本报告的判断依据）

| 调用点 | 实际签名 / IL 结论 | 影响 |
|---|---|---|
| `Character.Damage(HitData)` | `public virtual void`；只做 `IsValid` → `m_weakSpot` → `InvokeRPC("RPC_Damage")` → `ret` | **P0-1**：Postfix 里 `IsDead()` 恒 false |
| `Character.IsDead()` | `return m_isDead` | 同上 |
| `Character.CheckDeath()` | private，唯一调用点 `CustomFixedUpdate` | 死亡延迟到下一个物理帧 |
| `Character.GetMaxHealth()` | `public float`，**非 virtual**；优先返回 ZDO `s_maxHealth` | 补丁可挂（所有调用进同一方法），但每次 `GetComponent` 有成本 |
| `Character.Awake` | `internal virtual`；`Humanoid.Awake`/`Player.Awake` 都 `base.Awake()` | `PatchCharacterAwake` 对所有角色生效 |
| `Character.GetAllCharacters()` | 返回内部静态 `s_characters`（非副本） | P2-14 |
| `MessageHud.ShowMessage` | `(MessageType, string, int, Sprite, bool showDespiteHiddenHUD, bool log)` 6 参数 | 现有调用参数个数正确；建议第 5 个传 true |
| `Inventory.AddItem(string,...)` | `(string, int stack, int quality, int variant, long crafterID, string crafterName, bool cheated, bool pickedUp)` | **第 7 个是 cheated**（P1-1） |
| `Inventory.GetAllItems()` | `return m_inventory`（内部实时列表） | 遍历时不要同时增删（现有代码多数先收集后删，基本安全） |
| `ItemData.Clone()` | `MemberwiseClone` + `new Dictionary<>(m_customData)` | customData 是深拷贝，**不会污染 prefab** ✓ |
| `ItemData.IsSameType` | 只比 `m_shared.m_name`、`m_worldLevel`、`m_quality`（maxQuality>1 时） | **不看 customData**（P0-2） |
| `ItemData.Save` | 不写 `m_shared` | **P0-3** |
| `Player.m_customData` | 字段存在；`Player.Save`/`Player.Load` 的 IL 都读写它 | 存档持久化成立 ✓ |
| `Player.EquipItem` | `(ItemData, bool triggerEquipEffects = true)` | 1 参数调用可编译 ✓；但返回值应检查 |
| `Humanoid.GetSetCount` | `private int GetSetCount(string setName)`（在 Humanoid 上，不在 Player 上） | 新补丁 `[HarmonyPatch(typeof(Humanoid), "GetSetCount")]` **目标正确** ✓ |
| `ZNetView.SetLocalScale` / `ZNetView.Awake` | ZDO `s_scaleHash/s_scaleScalarHash`；Awake 里 `set_localScale`，SetLocalScale 才 `SyncScale()` | 直接改 `transform.localScale` 不同步/可能被覆盖（P1-8） |
| `ZRoutedRpc.InvokeRoutedRPC` | 目标 peer == 本地时**同步** `HandleRoutedRPC`，否则 `RouteRPC` | 单机下 `Damage → RPC_Damage → ApplyDamage` 同步；但 `CheckDeath` 不在其中 |
| `CheatUtils.SetCheated` | `zdo.Set(ZDOVars.s_cheated, 2, false)` | P1-1 的“世界作弊标记” |
| `Achievements.IsCheatedAtAll` | `IsWorldCheated() \|\| 本地玩家 Inventory.AnyCheatedItem() \|\| Game.isModded` | P1-1 |
| `Heightmap.FindBiome(Vector3)` | `public static` | 调用合法 ✓ |
| `ZDO` 字符串键 API | `GetInt/GetBool/GetString/Set` 均有 `string` 重载 | `dd_year/dd_elite/dd_affix` 用法正确 ✓ |
| `ItemDrop.DropItem` | `public static ItemDrop DropItem(ItemData, int, Vector3, Quaternion)` | 用法正确 ✓ |
| `ObjectDB.GetItemPrefab(string)` | 存在；找不到返回 null | `Amber` 载体/预置名失败时静默 |
| `Attack.DoMeleeAttack` | 每个目标在循环内 `new HitData()` | `PatchScaleDamage` 的原地乘算**不会**跨目标叠加（无需担心多目标叠伤） |
| `Terminal.ConsoleCommand` | 13 参数，第 4 个 `isCheat`，第 9 个 `hideBehindDevCommands`，最后 `onlyAdmin` | P1-10 |

## 5. 附录 B：C# 5 编译验证

用 `dev/build.ps1` 同款引用 + `C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe`（C# 5）把当前源码编译到 `%TEMP%`：**`LASTEXIT=0`，0 error，3 warning**：

```
ConsoleCommands.cs(321,25): warning CS0618: UnityEngine.Object.FindObjectsOfType<T>() 已过时
SkillSystem.cs(430,54): warning CS0169: 从不使用字段 DouluoDalu.SkillSystem.s_sharedFields
SkillSystem.cs(431,54): warning CS0169: 从不使用字段 DouluoDalu.SkillSystem.s_attackFields
```

- 源码中**没有**使用 `?.`、`$"..."`、`nameof`、表达式体成员、`out var`、局部函数、元组、`=>` 等 C# 6+ 语法（已全文检索确认），C# 5 兼容性良好。
- 唯一需要留意的“伪 C# 6”写法：`string.Join(";", parts.ToArray())` 在 .NET 4.0 下已有 `IEnumerable<string>` 重载，但这里用 `ToArray()` 也合法；`Out` 参数、`delegate` 匿名方法、`List<T>` 初始化器都符合 C# 5。

## 6. 附录 C：建议修复顺序

1. **P0-1**（击杀链）：一行判定修改 + 验收脚本，先让核心循环跑通（否则后续平衡/数值测试全部无意义）。
2. **P0-2**（Amber 合堆）：换载体或改 bag 存储；这是唯一会“无限刷魂环/丢档”的问题。
3. **P1-1**（cheated）：把 6 处 `AddItem` 调用的第 7 个参数改 false，10 分钟可完成，但能避免世界存档被永久标记。
4. **P1-3/P1-2**（先删后加 + 旧装备残留）：一起改成一个 `SyncSoulEquipment`。
5. **P0-3/P1-4**（数值持久化 + 生命%生效）：短期去 early-return + 每 1 秒重算；长期改补丁计算。
6. **P1-5/P1-9/P1-10**（吸收校验、输入屏蔽、命令权限）：独立小改动，风险低。
7. **P1-6/P1-7/P1-8**（联机、懒初始化、缩放）：按是否需要联机决定优先级。
8. **P2**：先做 P2-1/P2-2/P2-3（性能热点）和 P2-8/P2-9（告警清理），其余按版本迭代。
