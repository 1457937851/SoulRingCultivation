# Valheim 1.0.21 + Jotunn 2.30.0 P2P 联机同步机制与现行缺陷查证报告

> **调研范围**：本机实测反汇编 `E:\steam\steamapps\common\Valheim\valheim_Data\Managed\assembly_valheim.dll` 与 `E:\steam\steamapps\common\Valheim\BepInEx\plugins\前置：Jotunn\Jotunn.dll`（使用 `Mono.Cecil` 读取真实方法签名与 IL 指令流），并逐行核对 `DouluoDaluMod/src/` 现行 v0.81.1 联机相关源码。
> **目标联机场景**：P2P 房主游戏内开房 + 朋友加入（不做独立专用服务器）。

---

## 1. 伤害、死亡与归属链（IL 实证与现有补丁冲突）

### 1.1 Valheim 1.0.21 真实伤害调用链（`assembly_valheim.dll` IL 实测）

通过 `Mono.Cecil` 核对 `Character` 四个核心方法的 IL 指令，P2P 联机下的真实执行端分布如下：

| 方法 | 真实签名 | 在哪一端执行 | IL 核心行为实证 |
|---|---|---|---|
| `Character.Damage` | `public void Damage(HitData hit)` | **调用方（攻击者所在端）** | 仅 3 步：`m_nview.IsValid()` → `FindWeakSpotIndex` 填 `hit.m_weakSpot` → `m_nview.InvokeRPC("RPC_Damage", hit)` 发往**受害者 ZDO Owner 端**。本身不扣血、不判死。 |
| `Character.RPC_Damage` | `private void RPC_Damage(long sender, HitData hit)` | **受害者 ZDO Owner 端** | 入口先检查 `m_nview.IsOwner()`；随后依次执行闪避无敌、PVP 校验、难度缩放、`SEMan.OnDamaged`、背刺、**`BlockAttack(hit, attacker)`**、`hit.m_statusEffectHash` 挂状态、弱点与抗性、`GetBodyArmor()` 与护甲减伤、最后调用 **`ApplyDamage`** 及元素持续伤害。 |
| `Character.ApplyDamage` | `public void ApplyDamage(HitData hit, bool showDamageText, bool triggerEffects, DamageModifier mod)` | **受害者 ZDO Owner 端** | 扣减血量（`SetHealth` 写入 ZDO）、飘伤害数字、作弊装备 ZDO 标记、击退/踉跄、触发 `OnDamaged` 与 `m_onDamaged` 事件。 |
| `Character.CheckDeath` | `private void CheckDeath()` | **受害者 ZDO Owner 端（下一物理帧 `CustomFixedUpdate`）** | 若 `!IsDead()` 且 `GetHealth() <= 0`，置 `m_isDead = true` 并调用 `OnDeath()`。 |

> **关键结论**：在 P2P 联机里，**玩家自己的 ZDO 归自己客户端所有**，**怪物 ZDO 归当前模拟它的端所有（通常是房主，或最先加载/靠近该区域的玩家）**。因此：
> - **“玩家打怪物”**：`monster.Damage(hit)` 跑在**玩家客户端**，而 `monster.RPC_Damage` → `ApplyDamage` → `CheckDeath` 跑在**怪物 Owner 端（往往是房主）**。
> - **“怪物打玩家”**：`player.Damage(hit)` 跑在**怪物 Owner 端（往往是房主）**，而 `player.RPC_Damage` → `BlockAttack` → `GetBodyArmor` → `ApplyDamage` 跑在**受害玩家自己的客户端**。

### 1.2 现行 v0.81.1 代码中因钩错执行端导致的全部联机缺陷

| 缺陷 | 精确源码位置 | 联机下的实际后果 |
|---|---|---|
| **P0-1：远程玩家击杀奖励 RPC 彻底变死代码** | `src/DouluoDalu.cs:1608-1630`（`PatchApplyDamage`）与 `:1515-1542`（`RewardKill`） | `PatchApplyDamage.Postfix` 在 **`:1626`** 写了 `if (player == null \|\| player != Player.m_localPlayer) return;`，直接拦截了所有非本地玩家的击杀，导致 `RewardKill` 中 `:1522-1541` 为远程玩家发送 `DdKillReward` RPC 的整段代码**永远不可达**。结果：朋友击杀房主拥有的怪物后，**既不掉魂环/魂骨，也不给经验/契合度**。 |
| **P0-2：房主受击抗性/盾/弹反串到朋友身上，且朋友自身防御永不生效** | `src/MonsterYear.cs:377, 432-498`（`PatchScaleDamage` 挂在 `Character.Damage` Prefix） | ① `:432` 只写了 `if (__instance is Player)` 没判 `__instance == Player.m_localPlayer`，怪物（归房主）打朋友时，房主端先跑 `PatchScaleDamage`，把**房主的 `SoulState.Local`** 抗性、护盾、铁壁减伤、格挡必弹反错误套在了朋友身上！② `RPC_Damage` 发到朋友端后不会重走 `Character.Damage`，所以**朋友自己的抗性/护盾/弹反/铁壁减伤从未生效**。 |
| **P0-3：远程玩家「格挡反击」永不触发** | `src/SkillCounter.cs:7-36`（`PatchCounterAttack` 挂在 `Character.Damage` Postfix） | 同上：房主怪物打朋友时，`Character.Damage` 只在房主端执行，`__instance != Player.m_localPlayer` 直接返回；朋友端走 `RPC_Damage` 不触发 `Character.Damage`，因此朋友的 `W01 格挡反击` 在联机受击时**永远不触发**。 |
| **P0-4：玩家血量上限补丁串号** | `src/MonsterYear.cs:621-635`（`PatchGetMaxHealth`） | `:628-632` 对所有 `Player` 无条件乘算本地的 `SoulState.Local`（`AffixHpPct + BoneHpPct + PassiveHpPct`），漏了 `__instance == Player.m_localPlayer` 判断（紧挨着的 `:633` 兽化分支倒记得加了）。导致每个客户端看队友血条上限都会按**自己**的加成错算。 |
| **P1-1：4 个 `Character.Damage` 补丁零优先级声明** | `DouluoDalu.cs:1472`、`MonsterYear.cs:377`、`SkillCounter.cs:7`、`SkillDamageSuppress.cs:7` | 全库 `HarmonyPriority/Before/After` 为 0 处。`PatchSkillDamageSuppress`（拦伤害）和 `PatchScaleDamage`（消费 `ConsumeNextAttackPct` 一次增伤）同为 Prefix，若顺序倒置会导致被抑制的普攻提前吃掉下一次攻击增伤。 |
| **P1-2：盾反与护甲补丁仅在受害者自己端生效（正确但需保持一致）** | `MonsterYear.cs:576`（`Humanoid.BlockAttack`）、`BeastForm.cs:34` 与 `SoulBuffs.cs:169`（`Player.GetBodyArmor`） | IL 核实这两个方法均在 `RPC_Damage`（受害者 Owner 端）内部调用，且源码已判 `__instance == Player.m_localPlayer`，因此受害者防御类逻辑统一应迁入 **`Character.RPC_Damage` Prefix/Postfix（且限定 `__instance == Player.m_localPlayer && __instance.IsOwner()`）**。 |

---

## 2. `ZRoutedRpc` 与 Peer ID 精确查证

### 2.1 `assembly_valheim.dll` 真实类型签名

- **`ZRoutedRpc`**
  - `public static long Everybody`
  - `public void InvokeRoutedRPC(long targetPeerID, string methodName, params object[] parameters)`
  - `public void InvokeRoutedRPC(long targetPeerID, ZDOID targetZDO, string methodName, params object[] parameters)`
  - `public void Register<T1, T2, T3>(string name, Action<long, T1, T2, T3> f)`（1~4 参及 `ZPackage` 重载）
- **`ZNet` & `ZNetPeer`**
  - `ZNet.IsServer()` / `ZNet.IsDedicated()` / `ZNet.GetUID()` / `ZNet.GetPeers()` / `ZNet.GetPeer(long uid)` / `ZNet.GetPeerByPlayerName(string name)`
  - `ZNetPeer` 字段：`public long m_uid`、`public ZDOID m_characterID`、`public string m_playerName`、`public Vector3 m_refPos`
- **`ZDO` & `ZDOID`**
  - `ZDO.GetOwner() -> long`（返回拥有该 ZDO 的客户端 Peer UID，即 `ZNetPeer.m_uid`）
  - `ZDO.m_uid` 为 `ZDOID`，其 `UserID` 属性（`long`）为创建者的 Peer UID
- **`Player`**
  - `public long GetPlayerID()` → **IL 实证**：直接调用 `m_nview.GetZDO().GetLong(ZDOVars.s_playerID, 0L)`！这是一个**跨会话持久的角色存档随机 ID**，与本次联机的网络 Peer UID（`ZNetPeer.m_uid`）**完全不是同一个数字**！
  - `public static List<Player> GetAllPlayers()`、`public static void GetPlayersInRange(Vector3 point, float range, List<Player> players)`

### 2.2 为什么 `DouluoDalu.cs:1536-1538` 的 RPC 即使取消死代码拦截也发不出去？

```csharp
// src/DouluoDalu.cs:1536-1538（现行错误写法）
long uid = player.GetPlayerID();   // ❌ 这是角色存档 ID，不是 ZNet Peer ID！
if (ZRoutedRpc.instance != null && uid != 0L)
    ZRoutedRpc.instance.InvokeRoutedRPC(uid, "DdKillReward", new object[] { year, affix, xpR });
```

**正确获取任意在线 `Player` 的 `targetPeerID` 的方式**：
1. **首选（O(1) 直接读 ZDO Owner）**：`long peerId = player.GetZDOID().UserID;` 或 `var zdo = player.m_nview.GetZDO(); long peerId = zdo != null ? zdo.GetOwner() : 0L;`（玩家的 ZDO 始终由该玩家客户端自己拥有，`GetOwner()` 就是其 `ZNetPeer.m_uid`；本地房主自身则为 `ZNet.GetUID()`）。
2. **兜底校验**：若需验证对方在线，可通过 `ZNet.instance.GetPeer(peerId) != null` 确认，或通过 `ZNet.instance.GetPeers()` 匹配 `peer.m_characterID == player.GetZDOID()` 取得 `peer.m_uid`。
3. **广播给所有客户端**：目标传 `ZRoutedRpc.Everybody`（常用于通知范围队友或全局特效）。

> **附加隐患**：`DouluoDalu.cs:360-369` 的 `s_rpcRegistered` 是静态 `bool`，**离开世界回到主菜单再重新建房/进房时，`ZRoutedRpc.instance` 会被销毁重建，但 `s_rpcRegistered` 从未在 `!inWorld` 分支重置为 `false`！** 导致同一次启动游戏内“退回主菜单再重进世界”后，自定义 RPC 注册全部丢失！

---

## 3. Jotunn 2.30.0 真实联机同步 API 查证（`Jotunn.dll` 实测）

`DouluoDalu.cs:18` 已经声明 `[BepInDependency("com.jotunn.jotunn")]`，但目前全项目仅用了 `PrefabManager`/`ItemManager`，**完全未启用 Jotunn 内置的配置同步与自定义 RPC 能力**。

实测本机 `Jotunn.dll`（`Version=2.30.0.0`）直接可用以下一级 API：

1. **房主配置强同步与防篡改锁（`ConfigurationManagerAttributes` + `SynchronizationManager`）**
   - 在 `Config.Bind(...)` 的 `ConfigDescription` 中附加 `new ConfigurationManagerAttributes { IsAdminOnly = true }`：
     - Jotunn 会自动在朋友加入 P2P 房主世界时，将房主所有标记 `IsAdminOnly = true` 的配置项值同步下发到朋友客户端；
     - 非管理员朋友在联机期间无法通过配置管理器篡改倍率、魂环上限、经验曲线、调试开关等核心平衡参数；
     - 断开联机回到单人后自动恢复朋友本地配置。
   - `SynchronizationManager.Instance.PlayerIsAdmin`：可直接用来判定控制台作弊命令权限（P2P 房主默认 `true`，加入的普通朋友默认 `false`，除非在房主 `adminlist.txt` 中）。
   - 事件：`SynchronizationManager.OnConfigurationSynchronized`（同步完成时触发重算 `RingCaps`、刷新缓存等）。
2. **自定义可靠网络包（`NetworkManager.Instance.AddRPC` + `CustomRPC`）**
   - 签名：`CustomRPC AddRPC(string name, CoroutineHandler serverReceive, CoroutineHandler clientReceive)`
   - 支持压缩分片传输大 `ZPackage`（`SendPackage(long target, ZPackage)` / `SendPackage(List<ZNetPeer> peers, ZPackage)`），适合同步较大载荷（如组队掉落结算包、数据表哈希校验包）；轻量的数值通知（经验、Debuff、视觉触发）也可直接用 `ZRoutedRpc` 或 `ZDO` 字段。
3. **跨端可同步的状态效果注册（`ItemManager.Instance.AddStatusEffect`）**
   - 签名：`bool AddStatusEffect(CustomStatusEffect customStatusEffect)`
   - 注册进入 `ObjectDB` 后，即可用 `SEMan.AddStatusEffect(nameHash, ...)` 走原版 `RPC_AddStatusEffect` 自动同步到怪物/玩家 Owner 端（详见下节 4.4）。

---

## 4. 怪物年份、掉落物、Debuff 与视觉同步现状逐项盘点

### 4.1 怪物年份与词缀（`src/MonsterYear.cs`）
- **已做到**：`EnsureInfo`（`:330-369`）仅允许 `nv.IsOwner()` 掷骰生成 `dd_year`、`dd_elite`、`dd_affix` 并写入怪物 ZDO，理论上 ZDO 会自动复制到远程客户端。
- **存在 3 处联机缺陷**：
  1. **重试组件成了死代码**：`MonsterYear.cs:170` 专门写了 `DdMonsterInit`（等待 10 秒重试读取延迟同步到达的 ZDO），但**全项目没有任何地方调用 `AddComponent<DdMonsterInit>()`**！因此远程客户端加载怪物时，若 `Awake` 瞬间 ZDO 的 `dd_year` 尚未同步到达，怪物在远程端会保持无 `DdMonsterInfo` 状态（直到玩家准星扫到触发 `GetHoverName`），导致血量上限、精英 1.15 倍体型、移速与词缀显示延迟或错乱。
  2. **非 Owner 调 `SetHealth`**：`PatchCharacterAwake`（`:601-614`）未检查 `IsOwner()` 就执行 `__instance.SetHealth(__instance.GetMaxHealth())`，远程客户端不应改写非己方怪物血量。
  3. **词缀/年份生成依赖当前 Owner 的本地配置**：若房主与朋友未通过 Jotunn `IsAdminOnly` 同步 `[Years]` 与 `[Affixes]` 配置，当朋友先走到新区块成为怪物 Owner 时，会按朋友自己的本地配置刷出不一致年份的怪物。

### 4.2 魂环与魂骨掉落物（`src/SoulRing.cs`、`src/RingItemVisual.cs`、`src/SoulBone.cs`、`src/JotunnItems.cs`）
- **悬浮模式（`floating`）**：纯客户端 `new GameObject("dd_ring_pickup")`（`SoulRing.cs:111`），**无 `ZNetView`，联机完全不可见**。现行代码 `SoulRing.cs:56` 用 `!InMultiplayer()`（即 `ZNet.GetPeerConnections() > 0`）在联机时自动退化为物品模式（`DropRingItem`）。
- **物品模式（`item`）与魂骨掉落**：
  - `JotunnItems.cs:117-150` 已克隆注册独立不可堆叠 Prefab `dd_soul_ring`（`m_name = "魂环"`）与 `dd_soul_bone`（`m_name = "魂骨"`），写入 `ObjectDB` 和 `ZNetScene.m_namedPrefabs`，并通过 `ItemDrop.DropItem` 生成带 `ZNetView` 的世界掉落物；Valheim 的 `ItemDrop.SaveToZDO/LoadFromZDO` 会自动跨端同步 `m_customData`（`dd_year`、`dd_affix`、`dd_bone`、`dd_bone_year`）。
  - `RingItemVisual.cs`（`DdRingItemDecorator`）每 2.5 秒扫描附近 `ItemDrop`，给带 `dd_year` 的掉落物补画客户端地面光环 + 尖刺环 + 年份文字——只要两端都装了 Mod，**朋友也能看到地面光环与年份**。
  - **两处联机瑕疵**：
    1. `DropRingItem`（`SoulRing.cs:166-175`）把 `"魂环·8000年"` 和按年份着色的图标写在运行时克隆的 `m_shared` 上，**不会随 ZDO 同步**；朋友捡起房主掉落的魂环后，背包里看到的只是通用名字 `"魂环"` 与默认图标（除非补做 Tooltip/物品名动态补丁）。
    2. 远程客户端通过 `RPC_KillReward`（`DouluoDalu.cs:378-395`）原本是**绕过掉落物直接强制 `AbsorbYear` 自动吸收**，既不给玩家选择权，也完全不掉魂骨！

### 4.3 敌人 Debuff 跨端失效（`src/DdBuffs.cs`、`src/SkillCustom.cs`）
- **IL 实证核心根因**：`SEMan.AddStatusEffect(StatusEffect se, ...)`（对象重载）**完全不走网络 RPC，只在调用端本地添加**；只有 `SEMan.AddStatusEffect(int nameHash, ...)`（哈希重载）才会在 `!IsOwner()` 时自动发 `RPC_AddStatusEffect` 到目标 Owner 端！
- **现行代码全面踩坑**：
  - `DdBuffs.cs:257-264`（`DdEnemyDebuffs.ApplySlow`）、`SkillCustom.cs:292-301`（`ApplySlow`）、`SkillCustom.cs:695-704`（剑阵领域减速）全部用 `Object.Instantiate(baseSe)` 运行时克隆出未注册进 `ObjectDB` 的 `SE_DdSlow`/`SE_DdSwordField` 并调对象重载 → **朋友给房主怪物挂减速，房主端怪物移速纹丝不动！**
  - `DdAttackSlow`（`DdBuffs.cs:316`）与 `DdVulnerable`（`DdBuffs.cs:342`）是直接 `AddComponent` 挂在调用方客户端怪物对象上的普通 `MonoBehaviour`：
    - 朋友给怪物挂了“易伤 30%”或“攻速减慢”，房主端既不会减慢怪物攻速，房主攻击该怪物时 `DdEnemyDebuffs.VulnerabilityOf` 也读到 `0`（队友之间易伤不共享）。
  - **正确解法**：把减速/易伤/减攻速做成通过 Jotunn `ItemManager.AddStatusEffect` 注册进 `ObjectDB` 的正式 `StatusEffect`（按档位或 ZDO 字段存强度/到期时间），或者通过轻量 `ZRoutedRpc("DdApplyDebuff", targetZdoid, ...)` 路由到怪物 Owner 端（并把易伤值同步写到怪物 ZDO 或广播，让所有队友攻击都能吃到易伤！）。

### 4.4 视觉、音效与投射物同步现状

| 表现元素 | 源码位置 | 联机另一端能否看见/听见？ | 根因 |
|---|---|---|---|
| 魂环地面光环 & 悬浮年份（物品模式） | `RingItemVisual.cs:20-45` | **能看见** | 基于 ZDO 同步的 `ItemDrop` + 各客户端本地装饰 |
| 兽武魂局部兽化（耳/爪/尾/着色） | `BeastForm.cs`、`BeastMorph.cs:48-180` | **不能看见** | 纯本地 `Instantiate` 子物体，未写入玩家 ZDO，无跨端重建 |
| 武魂真身变身（替换玩家模型） | `BeastMorph.cs:195-275` | **不能看见** | `HidePlayerVisuals` 与 `Instantiate(vis, p.transform)` 全在本地执行，朋友看你仍是原版人类 |
| 武魂技能投射物（剑气斩/万剑归宗/通用弹道） | `SkillProjectiles.cs`、`SkillCategoryFx.cs` | **不能看见** | 纯本地 `GameObject` 驱动移动与碰撞，无 `ZNetView` 或视觉广播 RPC（但命中伤害通过 `c.Damage(hit)` 会同步扣血） |
| 技能 VFX 粒子 & 音效 | `SkillSystem.cs:602`、`SkillCustom.cs:328`、`SkillSounds.cs` | **部分能/多数不能** | `ZNetScene.GetPrefab` 后直接 `Instantiate`：带 `ZNetView` 的原版 fx/sfx 会同步，不带 `ZNetView` 的纯特效/WAV 音频只在本地播放 |
| 玩家动作编排 / 武器动画 | `SkillChoreography.cs`、`AnimPin.cs` | **部分能** | 原版 `ZSyncAnimation` 会同步标准 Trigger，但 `AnimPin` 强制修改 `Animator.speed`/片段定格仅本地生效 |

---

## 5. 新需求技术可行性评估：「组队共享击杀经验」+「魂环自选/掉落归属」

在 P2P 房主权威（实际应为 **怪物 ZDO Owner 结算**，因为 Valheim 区域模拟权在离怪最近的玩家端；怪物死在谁端就由谁的 `ApplyDamage` 触发一次唯一结算，再通知房主/全员）模型下，两项新需求完全可行：

### 5.1 组队共享击杀经验（技术抓手与可选规则）

**核心执行点**：在怪物死亡瞬间（`Character.ApplyDamage` Postfix，仅当 `victim.IsOwner()` 且血量首次跨过 0，天然保证**每只怪全服严格只结算一次**），直接调用 Valheim 原生 API：
`Player.GetPlayersInRange(victim.transform.position, shareRadius, list)`（已通过 IL 确认签名存在），筛选有效玩家（未死亡、在共享半径内、可选要求已觉醒），对本地玩家直接结算，对远程玩家按其 `player.m_nview.GetZDO().GetOwner()` 发定向 `ZRoutedRpc("DdShareKillXp", ...)`。

后续决策单（Ticket 07）需由尘拍板的规则选项：
- **共享范围**：近距离共享（如 40–60 米，鼓励一起打怪） vs 只要参与攻击过（需记伤害贡献表） vs 全图共享。
- **经验系数**：全员 100% 各自获得（最爽快、鼓励开黑） vs 击杀者 100% + 范围内队友 70%~80%。

### 5.2 魂环（及魂骨）自选与掉落归属（3 条可行技术路径对比）

| 方案 | 实现机制（Valheim P2P） | 优点 | 缺点 / 边界 |
|---|---|---|---|
| **方案 1：每人独立个人魂环（推荐用于防抢装/轻松开黑）** | 怪物死时，Owner 端向范围内每个队友发 `ZRoutedRpc("DdPersonalRingOffer", year, affix, pos)`；**每个玩家客户端在尸体处生成一份只对自己可见/可吸的“个人光环提示”（或发个人弹窗/快捷键自选吸收/放弃/收入背包）**，互不抢夺。 | 绝不抢魂环、人人都能按自己魂环槽和上限决定“吸收还是放弃”；完美支持原著“按需挑选合适年限魂环”体验，避免队友误吸/误捡。 | 需要为“放弃/超时清理”设明确时长（如 90 秒后自动消散）；不能把个人魂环丢给别人交易（除非同时允许转为可交易物品）。 |
| **方案 2：世界唯一物品掉落 + 归属保护/自选弹窗** | 仍通过 `ItemDrop.DropItem` 在世界只掉 **1 个** `dd_soul_ring` 物品，在 `m_customData` 写入 `dd_owner_id`（击杀者或队伍轮流分配）和 `dd_owner_expire`（如 30 秒保护期）；保护期内只有归属者能捡/吸，超时后全队可捡；捡入背包或按交互键弹出“吸收 / 保留 / 丢给队友”。 | 保留实体物品与队友间互相赠送/让环的交互感，贴近 Valheim 原版掉落直觉。 | 1 只高年份精英怪只产 1 个环，双人开黑需要商量让给谁；必须彻底解决“单击吸收/无法丢给队友”和重命名同步问题。 |
| **方案 3：混合模式（世界掉落物 + 自由拾取 + 吸收前明确二次确认）** | 掉 1 个可交易的 `dd_soul_ring`（无锁，或按人数额外概率多掉），但**把“拾取”和“吸收”彻底解耦**：捡进背包绝不自动吸收，背包里可自由拖拽/扔给队友，只有主动按吸收键或在面板点“吸收”才开始读条并先显示年份/词缀/是否超限反噬警告。 | 实现最简洁稳健、零 RPC 竞态、支持队友互相转交合适的年份魂环。 | 同一只怪默认只掉 1 个环，若要人手一份需配合“多人按人数倍增掉落”配置。 |

> **魂骨同理**：因为魂骨稀缺且分 6 个部位，很适合与魂环共用同一套归属/交易原则（尤其要先修复 `SoulBone.cs:149` 剥离销毁与 `BoneUIPatches.cs:8` 单击误融合两个恶性 Bug）。

---

## 6. 高危联机漏洞速查表（按优先级）

| 级别 | 问题 | 精确位置 | 影响 |
|---|---|---|---|
| **P0** | 远程击杀奖励 RPC 死代码 + `GetPlayerID()` 误当 Peer ID | `DouluoDalu.cs:1626, 1522-1541` | 朋友杀怪永远零经验、零魂环、零魂骨 |
| **P0** | 受击减伤/抗性/弹反挂在 `Character.Damage` 且漏判 `m_localPlayer` | `MonsterYear.cs:377, 432-498` | 房主防御串到朋友头上；朋友自身抗性/弹反永不生效 |
| **P0** | `PatchGetMaxHealth` 对所有玩家套本地 `SoulState.Local` | `MonsterYear.cs:628-632` | 玩家之间血量上限互相串号 |
| **P0** | 格挡反击挂在 `Character.Damage` Postfix | `SkillCounter.cs:7-36` | 朋友被房主怪物攻击时格挡反击永不触发 |
| **P0** | `F10` 无开关白嫖武魂面板 + 123 个零权限作弊命令 + 默认开启 F8/F9 | `DouluoHud.cs:444-485`、`ConsoleCommands.cs`、`DouluoDalu.cs:204` | 任何联机客户端可随时作弊刷满配、切换 Boss 武魂 |
| **P1** | 敌人减速/攻速减慢/易伤纯本地挂载，不跨端同步 | `DdBuffs.cs:257-264, 316, 342`、`SkillCustom.cs:292-301, 695-704` | 朋友给怪物挂减速/易伤对房主怪物无效且队友不共享 |
| **P1** | `s_rpcRegistered` 退回主菜单重进不重置 | `DouluoDalu.cs:360-369, 412-422` | 同一游戏进程二次开房/进房自定义 RPC 静默失效 |
| **P1** | `DdMonsterInit` 延迟重试组件从未挂载 + 非 Owner 写血量 | `MonsterYear.cs:170, 601-614` | 远程客户端怪物年份/精英缩放初始化不稳定 |
| **P1** | 107 项配置未使用 Jotunn `IsAdminOnly` 同步 | `DouluoDalu.cs:179-306` | 房主与朋友配置不一致时怪物年份/伤害/倍率分裂 |
| **P2** | 兽化、真身变身、剑气/飞剑投射物、自定义 WAV 音效纯本地创建 | `BeastMorph.cs:195-275`、`SkillProjectiles.cs`、`SkillCategoryFx.cs` | 朋友看不见你的变身外观与技能飞行物 |
| **P2** | 魂环物品的年份名/着色图标写在未同步的运行时 `m_shared` 上 | `SoulRing.cs:166-175` | 朋友捡起魂环后背包只显示通用名 `"魂环"` |
