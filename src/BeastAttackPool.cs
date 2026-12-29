using System;
using System.Collections.Generic;
using UnityEngine;

namespace DouluoDalu
{
    // ============================================================================================
    // 真身攻击模板 P2 · 读池（宿主，**只读 prefab，永不出手**）
    //
    // 职责边界（与本文件同名的方法都只做这一件事）：
    //   · 从 `BeastFormRules.SpiritPrefab(soulId)` 取怪物 prefab，按原版 `GiveDefaultItems` 的**六档叠加**枚举武器池
    //     （default → shield → weapon → armor → sets → items，全空才回落 unarmed）；
    //   · 每件武器只读 `m_itemData.m_shared.m_attack`（**禁读 m_secondaryAttack**：端内实测 22 兽 + Boss
    //     的副手全是未配置默认值 `anim=""`，读了只会得到一堆假招）；
    //   · 产出 `MonsterAttackTemplate`（Core 值类型）+ 宿主侧 Unity 引用（`Attack` 原对象 / 武器 `ItemData`）；
    //   · 按 soulId 缓存，避免每次按键都走一遍 prefab 组件树。
    // **本文件绝不调用 `StartWithoutAnimation`**（那条链在 BeastAttackRuntime，且有「必须 Clone」的硬约束）。
    //
    // 缓存口径（规格 §七 P2-1「每次变身缓存一次」）：
    //   key = soulId（Ordinal，与全仓魂 id 口径一致）；值为**完整**池（招列表 + 运行时引用）或「确定为空」的池。
    //   失效：① `TrueBodyInput.Begin`（每次进真身重建，新 prefab 数据/新装配立即可见）；
    //        ② `TrueBodyInput.Reset`（收身/死亡/切魂/退世界 —— prefab 与世界一起没了，引用全部作废）。
    //   读池失败（ZNetScene 未就绪 / prefab 缺失）**不缓存**：那是环境未就绪，缓存成空池会让整场游戏都 0 招。
    // ============================================================================================

    /// <summary>
    /// 一条招的**宿主持有物**：Core 快照（值类型，可测）+ 两个 Unity 引用（执行用，不进 Core）。
    /// <para>`Source` 是怪物 prefab 上那份**共享** `Attack`（同一怪的所有实例共用它，活体怪物出招时会往里写
    /// `m_character` / `m_body` / 武器等私有字段）⇒ 只能当模板读，**执行前必须 <c>Source.Clone()</c>**，
    /// 理由与证据见 `BeastAttackRuntime` 头部注释。</para>
    /// </summary>
    internal sealed class BeastAttackEntry
    {
        /// <summary>Core 侧纯数据快照（几何/动画名/种类）。</summary>
        public readonly MonsterAttackTemplate Template;

        /// <summary>怪物 prefab 上那份共享 `Attack`（只读参考；执行前必须 Clone）。</summary>
        public readonly Attack Source;

        /// <summary>怪物那件隐形武器的 `ItemData`（`StartWithoutAnimation` 的 weapon 参数；也是伤害来源，P3 才换）。</summary>
        public readonly ItemDrop.ItemData Weapon;

        public BeastAttackEntry(in MonsterAttackTemplate template, Attack source, ItemDrop.ItemData weapon)
        {
            Template = template;
            Source = source;
            Weapon = weapon;
        }
    }

    /// <summary>一池（一只魂的怪物招全集）：<see cref="Templates"/> 给 P1 判据用，<see cref="Entries"/> 给执行用。</summary>
    internal sealed class BeastAttackPoolSet
    {
        /// <summary>按武器池顺序排好的模板（喂 `MonsterAttackTemplateRules.ResolveForSlot`）。</summary>
        public readonly List<MonsterAttackTemplate> Templates = new List<MonsterAttackTemplate>();

        /// <summary>与 <see cref="Templates"/> **一一对应**的宿主持有物（下标 = 模板的 Index）。</summary>
        public readonly List<BeastAttackEntry> Entries = new List<BeastAttackEntry>();

        /// <summary>本池来自哪个 prefab（日志与探针回显；空池也有值，便于归因）。</summary>
        public string PrefabName = "";

        /// <summary>prefab 上七处武器池字段的非空标志（原样留痕：端内判「为何少招」先看它）。</summary>
        public WeaponPoolTier Tiers = WeaponPoolTier.None;

        /// <summary>本池实际用了哪几档来源（Core 给的顺序 = 原版 GiveDefaultItems 顺序）。</summary>
        public readonly List<WeaponPoolSource> Sources = new List<WeaponPoolSource>();

        /// <summary>来源列表的一行可读串（`default+weapon+set`；空池 → `-`）。</summary>
        public string SourcesWire { get { return MonsterAttackTemplateRules.DescribeSources(Sources); } }

        /// <summary>招数（= 有效招个数，与 HUD 槽位数量同源）。</summary>
        public int Count { get { return Templates.Count; } }
    }

    /// <summary>
    /// 读池器（静态、无 MonoBehaviour）：`Get(soulId)` 是唯一入口，命中缓存直接返回同一个池实例。
    /// 全类零 try/catch（判空/早退），零反射，零写 prefab 字段（除了被 `StartWithoutAnimation` 写入的
    /// `m_lastAttackTime`，那是原版自己的行为）。
    /// </summary>
    internal static class BeastAttackPool
    {
        private static readonly Dictionary<string, BeastAttackPoolSet> s_cache =
            new Dictionary<string, BeastAttackPoolSet>(StringComparer.Ordinal);

        // 告警去重（同一魂同一条病态数据只喊一次；进真身/收身时清空 ⇒ 每次变身都会重新暴露一次）
        private static readonly HashSet<string> s_warned = new HashSet<string>(StringComparer.Ordinal);

        // 环境未就绪/未命中时返回的共享空池（**不缓存**：见文件头「读池失败不缓存」）
        private static readonly BeastAttackPoolSet s_empty = new BeastAttackPoolSet();

        /// <summary>清空缓存与告警去重（`TrueBodyInput.Begin` / `Reset` 调用；幂等）。</summary>
        public static void Reset()
        {
            s_cache.Clear();
            s_warned.Clear();
        }

        /// <summary>
        /// 取该魂的招池（可能为空池 = 这个魂没有可用怪物招）。**永不返回 null**。
        /// 只在读池成功时写缓存；环境未就绪（无 ZNetScene / prefab 缺失）返回共享空池且不写缓存。
        /// </summary>
        public static BeastAttackPoolSet Get(string soulId)
        {
            if (string.IsNullOrEmpty(soulId)) return s_empty;

            BeastAttackPoolSet cached;
            if (s_cache.TryGetValue(soulId, out cached)) return cached;

            BeastAttackPoolSet built = Build(soulId);
            if (built == null) return s_empty;
            s_cache[soulId] = built;
            return built;
        }

        /// <summary>
        /// 读池主体：prefab → Humanoid → **六档叠加**取件（Core 单源）→ 逐件取 `m_shared.m_attack` → 有效招过滤。
        /// 返回 null 表示「环境未就绪」（不缓存）；返回空池表示「读完了，这魂确实没有可用招」（缓存）。
        /// </summary>
        private static BeastAttackPoolSet Build(string soulId)
        {
            string prefabName = BeastFormRules.SpiritPrefab(soulId);
            if (string.IsNullOrEmpty(prefabName))
            {
                WarnOnce("prefabname:" + soulId, "[AttackTemplate] 魂无 prefab 映射: soul=" + soulId);
                return new BeastAttackPoolSet();
            }

            var znet = ZNetScene.instance;
            if (znet == null) return null; // 世界未就绪：不缓存，等下一次按键再试

            var prefab = znet.GetPrefab(prefabName);
            if (prefab == null) return null; // prefab 池未加载（读档中）：同样不缓存

            var set = new BeastAttackPoolSet();
            set.PrefabName = prefabName;

            // 武器池挂在 `Humanoid` 上（`Humanoid.cs:42/50/54`）。绝大多数怪挂在根节点；
            // 少数 prefab 把实体化骨架放子节点，故兜一层 GetComponentInChildren（含未激活）。
            var humanoid = prefab.GetComponent<Humanoid>();
            if (humanoid == null) humanoid = prefab.GetComponentInChildren<Humanoid>(true);
            if (humanoid == null)
            {
                WarnOnce("humanoid:" + soulId, "[AttackTemplate] prefab 无 Humanoid（读不到武器池）: soul="
                    + soulId + " prefab=" + prefabName);
                return set;
            }

            // 六档叠加（原版 `GiveDefaultItems` 语义）：先从 prefab 读「哪几处非空」，
            // 再由 Core 单源决定枚举哪几档、按什么顺序（default → shield → weapon → armor → sets → items）。
            // 旧版是「择一」（default → set → unarmed）⇒ B10 骷髅的 `m_randomWeapon` 档永远读不到。
            WeaponPoolTier tiers = ReadTiers(humanoid);
            set.Tiers = tiers;
            set.Sources.AddRange(MonsterAttackTemplateRules.ResolvePoolSources(tiers));
            List<GameObject> items = CollectItems(humanoid, set.Sources);

            if (items.Count == 0)
            {
                WarnOnce("empty:" + soulId, "[AttackTemplate] 武器池为空: soul=" + soulId
                    + " prefab=" + prefabName + " tiers=" + tiers + " sources=" + set.SourcesWire);
                return set;
            }

            for (int i = 0; i < items.Count; i++) AppendWeapon(set, items[i], soulId, prefabName);

            if (set.Count == 0)
            {
                WarnOnce("nomoves:" + soulId, "[AttackTemplate] 池里没有有效招（全部动画名为空/被挡）: soul="
                    + soulId + " prefab=" + prefabName + " tiers=" + tiers + " sources=" + set.SourcesWire
                    + " weapons=" + items.Count);
                return set;
            }

            // 汇总一行（+ 每招一行）：端内验「招数/几何/种类」时，这是唯一需要看的两类日志。
            // `tiers`/`sources` 两列是本次六档改造的可观测面：少一档立刻能看出是读池没读到而不是 prefab 没武器。
            DouluoPlugin.Log.LogInfo("[AttackTemplate] pool soul=" + soulId + " prefab=" + prefabName
                + " tiers=" + tiers + " sources=" + set.SourcesWire
                + " weapons=" + items.Count + " moves=" + set.Count);
            for (int i = 0; i < set.Templates.Count; i++)
            {
                DouluoPlugin.Log.LogInfo("[AttackTemplate]   move " + set.Templates[i].ToString());
            }
            return set;
        }

        /// <summary>`m_randomSets` 第一套是否有条目（只取第一套：多套会在每次变身时换招，破坏按键肌肉记忆）。</summary>
        private static bool HasFirstRandomSet(Humanoid humanoid)
        {
            if (humanoid.m_randomSets == null || humanoid.m_randomSets.Length == 0) return false;
            var first = humanoid.m_randomSets[0];
            return first != null && first.m_items != null && first.m_items.Length > 0;
        }

        /// <summary>
        /// 读 prefab 上**七处武器池字段各自是否非空**（`Humanoid.cs:42-54`），原样交给 Core 判语义。
        /// 本方法只报事实、不排序、不挑选 —— 「该枚举哪几档」的唯一判据是
        /// <see cref="MonsterAttackTemplateRules.ResolvePoolSources"/>（探针也调本方法，保证两侧同源）。
        /// </summary>
        internal static WeaponPoolTier ReadTiers(Humanoid humanoid)
        {
            if (humanoid == null) return WeaponPoolTier.None;

            WeaponPoolTier tiers = WeaponPoolTier.None;
            if (HasAny(humanoid.m_defaultItems)) tiers |= WeaponPoolTier.DefaultItems;
            if (HasAny(humanoid.m_randomShield)) tiers |= WeaponPoolTier.RandomShield;
            if (HasAny(humanoid.m_randomWeapon)) tiers |= WeaponPoolTier.RandomWeapon;
            if (HasAny(humanoid.m_randomArmor)) tiers |= WeaponPoolTier.RandomArmor;
            if (HasFirstRandomSet(humanoid)) tiers |= WeaponPoolTier.RandomSets;
            if (HasAny(humanoid.m_randomItems)) tiers |= WeaponPoolTier.RandomItems;
            if (humanoid.m_unarmedWeapon != null) tiers |= WeaponPoolTier.UnarmedWeapon;
            return tiers;
        }

        private static bool HasAny(GameObject[] array)
        {
            return array != null && array.Length > 0;
        }

        private static bool HasAny(Humanoid.RandomItem[] array)
        {
            return array != null && array.Length > 0;
        }

        /// <summary>
        /// 读一件武器的主手招并（满足条件时）追加进池。
        /// 只认 `m_shared.m_attack`（副手 `m_secondaryAttack` 实测全空 ⇒ 一律忽略，这是端内铁律不是简化）。
        /// </summary>
        private static void AppendWeapon(BeastAttackPoolSet set, GameObject itemGo, string soulId, string prefabName)
        {
            if (itemGo == null) return;

            var drop = itemGo.GetComponent<ItemDrop>();
            if (drop == null)
            {
                WarnOnce("nodrop:" + soulId + ":" + itemGo.name, "[AttackTemplate] 武器条目无 ItemDrop: soul="
                    + soulId + " prefab=" + prefabName + " item=" + itemGo.name);
                return;
            }

            var data = drop.m_itemData;
            if (data == null || data.m_shared == null)
            {
                WarnOnce("noshared:" + soulId + ":" + drop.gameObject.name, "[AttackTemplate] 武器无 shared（工作坊实例未初始化？）: soul="
                    + soulId + " prefab=" + prefabName + " item=" + drop.gameObject.name);
                return;
            }

            Attack atk = data.m_shared.m_attack;
            if (atk == null)
            {
                WarnOnce("noattack:" + soulId + ":" + drop.gameObject.name, "[AttackTemplate] 条目无 m_attack（甲/帽/箭等非武器属正常，已跳过）: soul="
                    + soulId + " item=" + drop.gameObject.name);
                return;
            }

            // 出生时刻 Index 用「已入池条数」，保证 Index == 在 Templates/Entries 里的下标
            //（ResolveForSlot 按槽位下标取招，两条列表必须严格同序）。
            var template = new MonsterAttackTemplate(drop.gameObject.name, set.Templates.Count,
                atk.m_attackAnimation,
                atk.m_attackRange, atk.m_attackHeight, atk.m_attackAngle, atk.m_attackRayWidth,
                atk.m_attackProjectile != null, (int)atk.m_attackType,
                atk.m_attackChainLevels, atk.m_attackRandomAnimations);

            // 唯一硬门（P1 单源）：动画名为空 ⇒ 没有动作可播 ⇒ 对玩家就是死键。
            if (!MonsterAttackTemplateRules.IsUsable(in template)) return;

            // 宿主层额外挡一条「按下去必炸」的病态组合：`AttackType == Projectile` 但投射物 prefab 为空。
            // 原版 `Attack.cs:955` 直接 `Instantiate(m_attackProjectile, …)` 且**无空守卫** ⇒ Unity 报
            // "The Object you want to instantiate is null" 后紧跟 NRE。P1 的判据刻意不吞这条（保持事实），
            // 由读池层挡下（保命），并如实喊出来 —— 挡下与喊出同时做，才既不炸也不静默。
            if (MonsterAttackKind.IsProjectileKind((int)atk.m_attackType) && atk.m_attackProjectile == null)
            {
                WarnOnce("noproj:" + soulId + ":" + drop.gameObject.name,
                    "[AttackTemplate] 投射物招缺 prefab（原版无空守卫，已从池中剔除）: soul=" + soulId
                    + " item=" + drop.gameObject.name + " anim=" + atk.m_attackAnimation);
                return;
            }

            // —— 招池剔除（判据唯一真源＝Core `BeastAttackPoolFilterRules`）：宿主只把 prefab 事实读出来喂进去，
            //    禁另写一份判据。兽池三类（规格 §2.9 · K10，62→55：4 嘲讽 + 2 飞行开关 + 1 产卵；巨魔砸地
            //    生成物是 Aoe 无 SpawnAbility，按 P1「接」保留）＋ Boss 波四类（规格 §2.2.1：④a/b/c、⑤、⑥、⑦；
            //    ④c/⑤/⑦ 留池待接管、⑥ 冰球 IceBlocker 豁免、③ 酸液剥离白名单豁免）。
            BeastAttackPoolFacts facts = ReadPoolFacts(atk, data);
            BeastAttackPoolVerdict verdict = BeastAttackPoolFilterRules.Classify(facts);
            if (verdict != BeastAttackPoolVerdict.Keep)
            {
                DouluoPlugin.Log.LogInfo("[AttackTemplate] 剔除招 reason="
                    + BeastAttackPoolFilterRules.VerdictWire(verdict) + " soul=" + soulId
                    + " item=" + drop.gameObject.name + " anim=" + atk.m_attackAnimation);
                return;
            }

            // —— Boss 产品级剔出轮播（K-B13甲；规格 §2.2.3）：与机制判据分层，只 2 条（S07 原生陨石 #6/#9）。
            //    兽池（B01…）不会命中本表任何一条 ⇒ 兽池 55 零变化。
            if (BossPoolCarouselExclusions.IsExcluded(soulId, drop.gameObject.name))
            {
                DouluoPlugin.Log.LogInfo("[AttackTemplate] 剔除招 reason=carousel_exclusion soul=" + soulId
                    + " item=" + drop.gameObject.name + " anim=" + atk.m_attackAnimation
                    + " why=" + BossPoolCarouselExclusions.ReasonFor(soulId, drop.gameObject.name));
                return;
            }

            // —— 同 anim 去重（BA2 · T-B03；Core 单源 `BossPoolAnimDedupeRules`）：同一魂池内同一动画名
            //    只保留首条（按 prefab 武器池读入顺序 ⇒ S07 普通版 Fader_Fissure #0 先于 Intense #10，
            //    保普通版）。仅 Boss 魂生效；兽池（B01…）恒 false ⇒ 兽池 55 零变化（L-24）。
            if (BossPoolAnimDedupeRules.IsDuplicateAnimation(soulId, template.AnimationBase, set.Templates))
            {
                DouluoPlugin.Log.LogInfo("[AttackTemplate] 剔除招 reason=anim_dedupe soul=" + soulId
                    + " item=" + drop.gameObject.name + " anim=" + atk.m_attackAnimation);
                return;
            }

            // 标记类日志（不影响入池）：④c/⑤/⑦「留池＋待接管」（BA3 二级载体伤害接管）与 ③ 剥离白名单
            // 「剥离待接线」（BA4 池路径剥 m_spawnOnHit）。
            BeastAttackTakeoverPending pending = BeastAttackPoolFilterRules.ClassifyTakeoverPending(facts);
            if (pending != BeastAttackTakeoverPending.None)
            {
                DouluoPlugin.Log.LogInfo("[AttackTemplate] 待接管 pending="
                    + BeastAttackPoolFilterRules.PendingWire(pending) + " soul=" + soulId
                    + " item=" + drop.gameObject.name + " anim=" + atk.m_attackAnimation);
            }
            if (BeastAttackPoolFilterRules.IsStripPending(facts))
            {
                DouluoPlugin.Log.LogInfo("[AttackTemplate] 剥离待接线 projectile=" + facts.ProjectilePrefabName
                    + " soul=" + soulId + " item=" + drop.gameObject.name + " anim=" + atk.m_attackAnimation);
            }

            set.Templates.Add(template);
            set.Entries.Add(new BeastAttackEntry(in template, atk, data));
        }

        /// <summary>
        /// 读一条招喂 Core 判据的**全部事实**（只读不写）：兽波三判据（攻击类型 / 飞行旗标 / 命中生成类别）
        /// ＋ Boss 波扩读（规格 §2.2.1）：
        ///   · 弹体**根组件**类别（SpawnAbility / TeleportAbility / TriggerSpawnAbility / Aoe / Projectile）
        ///     —— ④/⑦ 只看 `GetComponent&lt;T&gt;` 根，**禁 GetComponentInChildren**（子节点组件不算）；
        ///   · `SpawnAbility.m_spawnPrefab` 的生成物类别（Character / Projectile·Aoe 伤害载体）—— 分 ④a 与 ④c；
        ///   · 弹体根 `Aoe.m_useAttackSettings` —— ⑦（只对根是 Aoe 的读，bonemass_aoe=1 不误伤）；
        ///   · `Attack.m_spawnOnTrigger != null` —— ⑤；
        ///   · 三处 spawnOnHit 的**直接生成物**（禁递归）`ZNetView.m_persistent` 与名字 —— ⑥（+ IceBlocker 豁免）。
        /// 弹体 prefab 名去 `(Clone)` 后一并传入 —— ③ 剥离白名单按名比对。
        /// </summary>
        private static BeastAttackPoolFacts ReadPoolFacts(Attack atk, ItemDrop.ItemData data)
        {
            BeastAttackPoolFacts facts = BeastAttackPoolFacts.Basic((int)atk.m_attackType, atk.m_toggleFlying, ReadSpawnOnHitKind(atk, data.m_shared));

            facts.SpawnOnTriggerPresent = atk.m_spawnOnTrigger != null;

            ReadSpawnOnHitDirectTarget(atk, data.m_shared, ref facts);

            GameObject projectileGo = atk.m_attackProjectile;
            if (projectileGo != null)
            {
                facts.ProjectilePrefabName = BossPoolCarouselExclusions.NormalizePrefabName(projectileGo.name);

                // ④/⑦ 只看弹体根组件（GetComponent<T>，禁 GetComponentInChildren）
                SpawnAbility spawnAbility = projectileGo.GetComponent<SpawnAbility>();
                if (spawnAbility != null)
                {
                    facts.ProjectileRootKind = BeastAttackProjectileRootKind.SpawnAbility;
                    facts.SpawnedTargetKind = ClassifySpawnAbilityTargets(spawnAbility);
                }
                else if (projectileGo.GetComponent<TeleportAbility>() != null)
                {
                    facts.ProjectileRootKind = BeastAttackProjectileRootKind.TeleportAbility;
                }
                else if (projectileGo.GetComponent<TriggerSpawnAbility>() != null)
                {
                    facts.ProjectileRootKind = BeastAttackProjectileRootKind.TriggerSpawnAbility;
                }
                else
                {
                    Aoe aoe = projectileGo.GetComponent<Aoe>();
                    if (aoe != null)
                    {
                        facts.ProjectileRootKind = BeastAttackProjectileRootKind.Aoe;
                        facts.ProjectileAoeUseAttackSettings = aoe.m_useAttackSettings;
                    }
                    else if (projectileGo.GetComponent<Projectile>() != null)
                    {
                        facts.ProjectileRootKind = BeastAttackProjectileRootKind.Projectile;
                    }
                }
            }
            return facts;
        }

        /// <summary>
        /// ⑥ 读三处 spawnOnHit（shared.m_spawnOnHit / atk.m_spawnOnHit / 弹体 Projectile.m_spawnOnHit）的
        /// **直接生成物**（禁递归——S06#4 酸液的直接靶 SeekerQueen_SpitSpawnAbility 自身无 ZNetView，
        /// 二级 SeekerBrood 不参与 ⑥）：带 ZNetView 且 m_persistent==true ⇒ 记入事实。多个持久直接靶用 `,`
        /// 连接名字（避免恰好命中单名豁免白名单）。
        /// </summary>
        private static void ReadSpawnOnHitDirectTarget(Attack atk, ItemDrop.ItemData.SharedData shared,
            ref BeastAttackPoolFacts facts)
        {
            List<string> persistentNames = null;
            AddPersistentDirectSpawnName(shared != null ? shared.m_spawnOnHit : null, ref persistentNames);
            AddPersistentDirectSpawnName(atk != null ? atk.m_spawnOnHit : null, ref persistentNames);
            if (atk != null && atk.m_attackProjectile != null)
            {
                Projectile proj = atk.m_attackProjectile.GetComponent<Projectile>();
                if (proj != null) AddPersistentDirectSpawnName(proj.m_spawnOnHit, ref persistentNames);
            }
            if (persistentNames == null || persistentNames.Count == 0) return;
            facts.SpawnOnHitDirectPersistent = true;
            facts.SpawnOnHitDirectName = persistentNames.Count == 1
                ? persistentNames[0]
                : string.Join(",", persistentNames.ToArray());
        }

        private static void AddPersistentDirectSpawnName(GameObject directSpawn, ref List<string> names)
        {
            if (directSpawn == null) return;
            ZNetView view = directSpawn.GetComponent<ZNetView>();
            if (view == null || !view.m_persistent) return;
            if (names == null) names = new List<string>(1);
            names.Add(BossPoolCarouselExclusions.NormalizePrefabName(directSpawn.name));
        }

        /// <summary>
        /// ④a/④c 判别：读 `SpawnAbility.m_spawnPrefab` 里直接生成物的根组件 —— 含 `Character`（Humanoid 派生）
        /// ⇒ 刷敌对怪；只有 `Projectile` / `Aoe` ⇒ 伤害载体；其它 ⇒ 保守留池待接管。任一生成物是 Character
        /// 即判 Character（最保守：宁剔不留给敌对怪）。
        /// </summary>
        private static BeastAttackSpawnedTargetKind ClassifySpawnAbilityTargets(SpawnAbility spawnAbility)
        {
            GameObject[] prefabs = spawnAbility.m_spawnPrefab;
            if (prefabs == null || prefabs.Length == 0) return BeastAttackSpawnedTargetKind.Other;
            bool any = false;
            bool damageCarrier = false;
            for (int i = 0; i < prefabs.Length; i++)
            {
                GameObject spawned = prefabs[i];
                if (spawned == null) continue;
                any = true;
                if (spawned.GetComponent<Character>() != null) return BeastAttackSpawnedTargetKind.Character;
                if (spawned.GetComponent<Projectile>() != null || spawned.GetComponent<Aoe>() != null) damageCarrier = true;
            }
            if (!any) return BeastAttackSpawnedTargetKind.Other;
            return damageCarrier ? BeastAttackSpawnedTargetKind.DamageCarrier : BeastAttackSpawnedTargetKind.Other;
        }

        /// <summary>
        /// 读一条招「命中时生成」的事实（喂 `BeastAttackPoolFilterRules.Classify`；**只读不写**）。
        /// 三处原版生成源逐一问：武器共享数据 `m_spawnOnHit`（近战命中后生成，例：troll_groundslam_aoe）、
        /// `Attack.m_spawnOnHit`（原版 `Attack.cs:999-1002` 写进弹体）、弹体 prefab 自带的 `Projectile.m_spawnOnHit`
        /// （例：gjall_egg_projectile → gjall_egg_spawn）。任一处生成物带 `SpawnAbility` ⇒ 判 SpawnAbility；
        /// 只生别的东西（Aoe / Destructible）⇒ Other；都没有 ⇒ None。
        /// </summary>
        private static BeastAttackSpawnOnHitKind ReadSpawnOnHitKind(Attack atk, ItemDrop.ItemData.SharedData shared)
        {
            bool any = false;
            if (shared != null && shared.m_spawnOnHit != null)
            {
                if (HasSpawnAbility(shared.m_spawnOnHit)) return BeastAttackSpawnOnHitKind.SpawnAbility;
                any = true;
            }
            if (atk != null && atk.m_spawnOnHit != null)
            {
                if (HasSpawnAbility(atk.m_spawnOnHit)) return BeastAttackSpawnOnHitKind.SpawnAbility;
                any = true;
            }
            if (atk != null && atk.m_attackProjectile != null)
            {
                Projectile proj = atk.m_attackProjectile.GetComponent<Projectile>();
                if (proj != null && proj.m_spawnOnHit != null)
                {
                    if (HasSpawnAbility(proj.m_spawnOnHit)) return BeastAttackSpawnOnHitKind.SpawnAbility;
                    any = true;
                }
            }
            return any ? BeastAttackSpawnOnHitKind.Other : BeastAttackSpawnOnHitKind.None;
        }

        /// <summary>生成物 prefab 上有没有 `SpawnAbility`（有 ⇒ 命中会真的孵出怪物）。</summary>
        private static bool HasSpawnAbility(GameObject prefab)
        {
            if (prefab == null) return false;
            return prefab.GetComponent<SpawnAbility>() != null
                || prefab.GetComponentInChildren<SpawnAbility>(true) != null;
        }

        /// <summary>
        /// 把来源列表机械翻译成**实际要枚举的武器 prefab 序列**（按给定顺序追加；null 条目跳过）。
        /// 每档取多少件见 `WeaponPoolSource` 的逐成员说明：
        /// default=全部、shield/weapon/armor=索引 0、set=第一套全部、items=全部（不判 chance）、unarmed=单件。
        /// <para>**不去重**：同一 prefab 若同时出现在两档（如 default + randomWeapon），会出现两招同源。
        /// 这是「逐一取 prefab」的直接后果，也比静默吞掉一件更好查；真要合并得先拍板。</para>
        /// <para>空/假空 prefab 一律跳过（Unity 的已销毁对象 `== null` 为真，直接跳过不抛）。</para>
        /// </summary>
        internal static List<GameObject> CollectItems(Humanoid humanoid, IReadOnlyList<WeaponPoolSource> sources)
        {
            var items = new List<GameObject>(8);
            if (humanoid == null || sources == null) return items;

            for (int i = 0; i < sources.Count; i++)
            {
                switch (sources[i])
                {
                    case WeaponPoolSource.DefaultItems:
                        AppendAll(items, humanoid.m_defaultItems);
                        break;
                    case WeaponPoolSource.RandomShield:
                        AppendFirst(items, humanoid.m_randomShield);
                        break;
                    case WeaponPoolSource.RandomWeapon:
                        AppendFirst(items, humanoid.m_randomWeapon);
                        break;
                    case WeaponPoolSource.RandomArmor:
                        AppendFirst(items, humanoid.m_randomArmor);
                        break;
                    case WeaponPoolSource.RandomSet:
                        if (HasFirstRandomSet(humanoid)) AppendAll(items, humanoid.m_randomSets[0].m_items);
                        break;
                    case WeaponPoolSource.RandomItem:
                        AppendRandomItems(items, humanoid.m_randomItems);
                        break;
                    case WeaponPoolSource.UnarmedWeapon:
                        if (humanoid.m_unarmedWeapon != null) AppendOne(items, humanoid.m_unarmedWeapon.gameObject);
                        break;
                }
            }
            return items;
        }

        private static void AppendAll(List<GameObject> items, GameObject[] from)
        {
            if (from == null) return;
            for (int i = 0; i < from.Length; i++) AppendOne(items, from[i]);
        }

        /// <summary>随机单件档：原版从档里随机抽 1 件（`Random.Range`，先 InitState 固定种子）；我们固定取索引 0（确定性）。</summary>
        private static void AppendFirst(List<GameObject> items, GameObject[] from)
        {
            if (from == null || from.Length == 0) return;
            AppendOne(items, from[0]);
        }

        /// <summary>`m_randomItems` **全取**：不按 `m_chance` 掷骰、不按 itemType 去重（确定性优先，见 Core 注释）。</summary>
        private static void AppendRandomItems(List<GameObject> items, Humanoid.RandomItem[] from)
        {
            if (from == null) return;
            for (int i = 0; i < from.Length; i++)
            {
                var entry = from[i];
                if (entry == null) continue;
                AppendOne(items, entry.m_prefab);
            }
        }

        private static void AppendOne(List<GameObject> items, GameObject go)
        {
            if (go == null) return;
            items.Add(go);
        }

        /// <summary>同一条病态数据只喊一次（key 建议写「现象:魂:对象」）。</summary>
        private static void WarnOnce(string key, string message)
        {
            if (!s_warned.Add(key)) return;
            DouluoPlugin.Log.LogWarning(message);
        }
    }
}
