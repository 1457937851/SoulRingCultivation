using System;
using System.Collections.Generic;
using UnityEngine;

namespace DouluoDalu
{
    // M13「召唤抽象 + 工坊并入」片 3：**通用真单位召唤服务**（从 m9 Boss 专属搬迁而来）。
    //
    // 为什么有这个文件：m9 落地的真单位系统（S03 召软泥 / S06 召虫 / S07 陨石雨灰烬）本来就是
    // 「85% 通用 + 15% Boss 专用」——生成 / 零掉落 / 友方化 / 年份墓碑 / TTL / 清扫器全与 Boss 无关，
    // 只有三处 Boss 耦合：①机制键→prefab 映射表 ②真身窗口判定 ③入口签名带 BossMechanicSpec。
    // 本波把通用部分整体搬到这里，Boss 侧瘦成薄适配器（`src/BossSummonUnitRuntime.cs`），
    // 工坊 `summon:unit=` 也走同一套生成/零掉落/清扫（尘裁决：B 彻底搬迁）。
    //
    // **命名债（如实登记，进 docs/参数契约.md §8.5）**：类名 `DdBossSummonUnit` / `DdBossSummonSweeper`
    // 沿用 m9 旧名未改——它们已被宿主接线（`DouluoDalu.cs:308` 挂清扫器）、既有源码锁文本与文档引用，
    // 改名的接线改动面 > 收益。**名字遗留、功能通用**：两个组件不读任何 Boss 状态（真身窗口是可选开关）。
    // 未来若做「召唤物 HUD / 指挥」再统一改名（届时同一 BOM 改）。
    //
    // 行为口径 = 自主参战（m9 尘拍板，原样继承）：友方化（不攻击玩家与友方）+ 自主索敌 + TTL 到点自毁。
    //
    // 友方化方案（原版机制，mod 侧零覆写、零 Harmony）：
    //   - 生成后对实例调 MonsterAI.MakeTame()（原版 public，反编译 MonsterAI.cs:225）：
    //     内部走 Character.SetTamed(true) → 既有原版 RPC「RPC_SetTamed」+ 既有 ZDO 键 ZDOVars.s_tamed。
    //     零新 RPC；只写既有 ZDO 键 s_tamed（不加新键）。客机 1 秒内经 Character.IsTamed 的 ZDO 回落路径收敛。
    //   - BaseAI.IsEnemy（BaseAI.cs:1204 反编译）tamed 早退块保证：tamed 单位对 Players/tamed/Dverger
    //     恒非敌（即使被打恼怒也不翻脸），对其它一切派系恒为敌 → 双向「不攻击玩家与友方、怪物会还手」。
    //   - MonsterAI.UpdateTarget 的静态目标分支带 `!m_character.IsTamed()` 门槛（MonsterAI.cs:271）→ 不打玩家建筑。
    //
    // 生命周期硬约束（三件套随搬迁一起通用，不再分 Boss/工坊）：
    //   - 零掉落双链（m9 裁决 1）：生成即关 CharacterDrop 的掉落开关，并同时清空掉落表
    //     （尸体链 Ragdoll.SpawnLoot 不读开关，两链一起堵死归零）——**工坊召唤同样零掉落**。
    //     **组件缺失即跳过**（m14 S02 起显式契约）：原版 TentaRoot / Tendril 无 CharacterDrop（天然零掉落）。
    //   - 寿命单一所有权（m14 S02）：生成即摘除原版 CharacterTimedDestruction（TentaRoot 18~20s /
    //     Tendril 9~12s，`triggerOnAwake=1`），由本系统的 TTL + 清扫器单源管寿命（见 Spawn 内注释）。
    //   - 年份墓碑：NeutralizeYear 封死 MonsterYear 年份缩放四链（原生属性）——**工坊召唤同样封死**，
    //     否则「年份随玩家魂环涨」= 数值失控。
    //   - ZDO.Persistent=false 生成即强制 + 每帧防守（防存档残留）；
    //   - TTL（Boss 真单位 6~30s/默认 30s，K-B14（ClampBossRealSummonTtl）；工坊 6~30s（ClampSummonTtlWorkshop）；旧幻影钳 ClampSummonTtl 6~8 仍服务幻影/回落。写 ZDO 到期键）+ 可选真身窗口收尾（Owner 端活读当前
    //     TrueBodyUntil）+ 施法者死亡 → Owner 端经 ZNetView.Destroy() 原版路由自毁，双端一致；
    //   - 退出世界 ResetOnExitWorld 清场；双端兜底 = 全域清扫器（详见 DdBossSummonSweeper 注释）。
    //
    // 两个**来源维度**的开关（本波新增，Boss 行为零变化）：
    //   - `bindTrueBodyWindow`：Boss 真身召唤传 true（= m9 现行语义：真身窗口收尾即收）；
    //     工坊传 false（只按 TTL，玩家切魂/收真身不牵连工坊召唤物）。
    //   - `registerInLedger`：工坊传 true（进 DdEntityHandleRuntime 账本，`DdEntityKind.Summon`，
    //     `MaxSummonsPerPlayer` 才看得见真单位）；Boss 适配层传 false（维持 m9 现状不计，
    //     不改 Boss 真身手感——尘裁决「账本仅工坊登记」）。
    //
    // 红线：零新 RPC、零新持久 ZDO 键；两条内存级 ZDO 键——dd_summon_unit_expire_net（TTL 到期）与
    // dd_quality（M1-b 年份质量，只写 `summon:unit=` 召唤体）——都写在 Persistent=false 的 ZDO 上，
    // 不落盘、不触发换包边界；字面量单源都在本文件；
    // 友方化只写既有原版键 s_tamed。零 CSV、零 cfg、不改原版 prefab（只在实例上 AddComponent 驱动组件）。

    /// <summary>通用真单位召唤服务（生成 / 淘汰 / 清场 / 年份墓碑；Boss 与工坊共用）。</summary>
    public static class SummonUnitRuntime
    {
        /// <summary>
        /// 真单位 TTL 到期时刻（net 时间）的 ZDO 键（本机生成写入；窗口收尾由 Owner 本地活读，不写本键）。
        /// **字面量唯一真源在本行**：`BossSummonUnitRuntime.ZdoExpireNetKey` 是转发（值同源）。
        /// </summary>
        public const string ZdoExpireNetKey = "dd_summon_unit_expire_net";

        /// <summary>
        /// 年份质量倍率的**非持久** ZDO 键（M1-b，B4 方案①）：只写在 `Persistent=false` 的召唤体上
        /// （不落盘、不触发换包边界）。owner 侧读 DdMonsterInfo.QualityMult；客机非 owner 没有 DdMonsterInfo
        /// （MonsterYear.EnsureInfo 对 dd_year<=0 的客机直接 return null）⇒ MonsterYear.PatchGetMaxHealth
        /// 从本键回读，两端血条上限一致。**字面量唯一真源在本行**（写点在 Spawn，读点在 MonsterYear）。
        /// </summary>
        public const string ZdoQualityKey = "dd_quality";

        /// <summary>
        /// 无技能 id 时的兜底来源键（工坊 summon 的极端路径；与幻影侧 `dd_summon_phantom` 同类占位）。
        /// **字面量单源在本行**：`SkillPayloadExecutor` 与实体账本 stub 都引用本常量，禁两处各写一份。
        /// </summary>
        public const string FallbackSourceKey = "dd_summon_unit";

        // 同屏真单位登记表（键 = 施法者；仅本地，退出世界由 ResetOnExitWorld 清空）
        private static readonly Dictionary<Player, List<DdBossSummonUnit>> s_units =
            new Dictionary<Player, List<DdBossSummonUnit>>();

        /// <summary>当前存活真单位总数（跨施法者合计；只读探针用）。</summary>
        public static int ActiveUnitCount
        {
            get
            {
                int total = 0;
                foreach (KeyValuePair<Player, List<DdBossSummonUnit>> kv in s_units)
                {
                    List<DdBossSummonUnit> list = kv.Value;
                    if (list == null) continue;
                    for (int i = 0; i < list.Count; i++)
                    {
                        if (list[i] != null) total++;
                    }
                }
                return total;
            }
        }

        /// <summary>
        /// 生成单只真单位（**两个来源共用**：Boss 适配层与工坊 `summon:unit=`）。
        /// 白名单校验 → ZNetScene 直取 → 同源淘汰腾位 → Instantiate（Owner 端执行，单位经 ZDO 路由同步；
        /// Persistent=false 只内存不同步存档）→ 零掉落双链 → 友方化（MakeTame）→ 年份墓碑（原生属性）
        /// → 挂生命周期驱动并登记（可选再进实体账本）。失败路径全部带日志，绝不静默。
        /// </summary>
        /// <param name="caster">施法者（生成端；登记表键 + 施法者死亡判据）。</param>
        /// <param name="prefabName">必须命中 <see cref="BossMechanicRules.IsAllowedSummonUnitPrefab"/>（安全锁）。</param>
        /// <param name="pos">调用方负责贴地（SnapToGround）。</param>
        /// <param name="cap">同源上限——**调用方已定档的 effective cap**（Boss = <see cref="BossMechanicRules.SummonUnitCapFor"/>，
        ///     召根特例 15；混召/工坊 = <see cref="BossMechanicRules.ClampSummonCap"/> / <see cref="SkillSummonRoster.CapFor"/> 域）。
        ///     宿主内部**不再二次钳制**（m14 回归 FAIL1：重钳会把 S02 的 15 压回 5）。</param>
        /// <param name="ttl">存续秒数（Configure 内按来源分域重钳：Boss 真单位 = <c>ClampBossRealSummonTtl</c> 6~30（K-B14）／工坊 = <c>ClampSummonTtlWorkshop</c> 6~30）。</param>
        /// <param name="sourceKey">同源淘汰键（Boss = 机制键 / 工坊 = 技能 id）——不同来源互不残杀。</param>
        /// <param name="bindTrueBodyWindow">true = 真身窗口收尾即收（Boss 语义）；false = 只按 TTL（工坊）。</param>
        /// <param name="windowSoul">真身窗口判据用的魂（bind=true 时必填；bind=false 时可为 null）。</param>
        /// <param name="registerInLedger">true = 进实体句柄账本（工坊）；false = 不计（Boss，维持 m9 现状）。</param>
        /// <param name="qualityMult">年份质量倍率（M1-b，B4 方案①；默认 1f = 不缩放）。非 1 时写入
        ///     DdMonsterInfo.QualityMult 与非持久 ZDO <see cref="ZdoQualityKey"/>，随后按新上限补满一次。
        ///     Boss 召唤不传（默认 1f）⇒ 逐位旧行为。</param>
        /// <returns>生成的驱动组件；失败（白名单/取件/Instantiate/非生物）返回 null。</returns>
        public static DdBossSummonUnit Spawn(
            Player caster,
            string prefabName,
            Vector3 pos,
            int cap,
            float ttl,
            string sourceKey,
            bool bindTrueBodyWindow,
            SoulState windowSoul,
            bool registerInLedger,
            float qualityMult = 1f)
        {
            if (caster == null)
            {
                LogWarn("Spawn: caster null (prefab=" + prefabName + ", key=" + sourceKey + ")");
                return null;
            }
            if (!BossMechanicRules.IsAllowedSummonUnitPrefab(prefabName))
            {
                LogWarn("Spawn: prefab=" + prefabName + " 不在白名单内，拒绝实例化 (key=" + sourceKey + ")");
                return null;
            }

            GameObject prefab = ZNetScene.instance != null ? ZNetScene.instance.GetPrefab(prefabName) : null;
            if (prefab == null)
            {
                LogWarn("Spawn: ZNetScene 缺 prefab=" + prefabName + " (key=" + sourceKey + ")");
                return null;
            }

            List<DdBossSummonUnit> list = GetOrCreateUnitList(caster);
            PruneDestroyed(list);
            EvictSameSource(list, sourceKey, cap, 1);

            GameObject go;
            try
            {
                go = UnityEngine.Object.Instantiate(prefab, pos, Quaternion.Euler(0f, UnityEngine.Random.Range(0f, 360f), 0f));
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[SummonUnit] Spawn: Instantiate(" + prefabName + ") 失败: " + e.Message);
                return null;
            }
            if (go == null)
            {
                LogWarn("Spawn: Instantiate(" + prefabName + ") 返回 null (key=" + sourceKey + ")");
                return null;
            }

            // 1) 存档残留防线：ZDO 立即置非持久（生物 prefab 原版多为 Persistent=true，必须先翻，
            //    防首个存档 tick 落盘；驱动组件每帧还会再压一次）。
            var nv = go.GetComponent<ZNetView>();
            if (nv != null && nv.IsValid())
            {
                ZDO zdo = nv.GetZDO();
                if (zdo != null) zdo.Persistent = false;
            }

            // 2) 友方化 + 零掉落 + 年份墓碑：三件事都在「拿到 Character 之后」同位置落地
            Character character = go.GetComponent<Character>();
            if (character != null)
            {
                // 尘裁决 1（2026-12-03）：召唤单位死亡零掉落——用原版公开 API 直接关掉落开关
                // （CharacterDrop.cs:57，OnDeath 判 m_dropsEnabled 才掉），不拦截 OnDeath、不改 prefab、不加 Harmony。
                // **组件缺失容忍（m14 S02 起显式契约）**：原版 TentaRoot / Tendril 等召唤物 prefab **本来就没有
                // CharacterDrop 组件**（取证 `boss-carrier-forensics.md` §二 TentaRoot 条：CharacterDrop=0）——
                // 它们天然零掉落。故此处只做「有则关、无则跳过」：**不报错、不打警告、不补组件**
                // （把「正常的原版 prefab 构成」当异常喊一遍只会污染日志；补挂 CharacterDrop 反而改原版行为）。
                var drop = go.GetComponent<CharacterDrop>();
                if (drop != null)
                {
                    drop.SetDropsEnabled(false);
                    drop.m_drops.Clear(); // 尸体链同堵：Ragdoll 消散时 SpawnLoot 不读 m_dropsEnabled，清空掉落表两链归零
                }

                // 寿命单一所有权（m14 S02）：原版 TentaRoot/Tendril 自带 CharacterTimedDestruction
                // （`triggerOnAwake=1`，TentaRoot 18~20s / Tendril 9~12s；取证 forensics §〇.4）——它在 Awake 里
                // InvokeRepeating 一个「ApplyDamage(99999)」自毁定时器。它与本系统的 TTL 是**两条互不知情的自毁链**：
                // 当前 mod TTL（Boss 真单位 6~30s / 工坊 6~30s，K-B14 分域）+ 清扫器恒先到期，所以原版定时器今天不会抢跑；
                // 但一旦 TTL 上限被放宽（或某只 prefab 的 timeoutMin 短于 TTL）就会出现「原版定时器先杀」与「双杀」两种不稳定态。
                // 本波起**生成即摘除该组件**（CancelInvoke 兜住已排队的重复调用 + Destroy 组件），
                // 寿命完全由 DdBossSummonUnit（TTL / 真身窗口 / 施法者死亡）与 DdBossSummonSweeper 单源管理。
                // 只摘本实例上的组件（克隆体），不改 prefab、不影响未被召唤的原版 TentaRoot。
                var timedDestruction = go.GetComponent<CharacterTimedDestruction>();
                if (timedDestruction != null)
                {
                    timedDestruction.CancelInvoke();
                    UnityEngine.Object.Destroy(timedDestruction);
                }

                MonsterAI ai = go.GetComponent<MonsterAI>();
                if (ai != null) ai.MakeTame();
                else character.SetTamed(true);
                NeutralizeYear(character);
                // M1-b（B4 方案①）：年份质量——墓碑封死 MonsterYear 四链之后，质量倍率走自己的独立通道：
                //   · DdMonsterInfo.QualityMult：owner 侧 GetMaxHealth / PatchCombatAttackScale 读它；
                //   · ZDO dd_quality（Persistent=false，不落盘）：客机非 owner 没有 DdMonsterInfo，
                //     MonsterYear.PatchGetMaxHealth 从本键回读同一倍率 ⇒ 两端血条上限一致。
                // 写完再 SetHealth(GetMaxHealth()) 一次：出生满血 = 质量后的新上限（不是 NeutralizeYear 那一刻的原版上限）。
                // 中性（1f，含全部 Boss 召唤）⇒ 零写入零额外调用，逐位旧行为。
                if (qualityMult != 1f)
                {
                    var qualityInfo = character.GetComponent<DdMonsterInfo>();
                    if (qualityInfo != null)
                    {
                        qualityInfo.QualityMult = qualityMult;
                        if (nv != null && nv.IsValid())
                        {
                            ZDO qualityZdo = nv.GetZDO();
                            if (qualityZdo != null) qualityZdo.Set(ZdoQualityKey, qualityMult);
                        }
                        character.SetHealth(character.GetMaxHealth());
                    }
                }
            }
            else
            {
                LogWarn("Spawn: prefab=" + prefabName + " 无 Character 组件（非生物），销毁实例");
                UnityEngine.Object.Destroy(go);
                return null;
            }

            // 3) 生命周期驱动：TTL + 可选真身窗口 + 施法者死亡 三约束（到期经原版 ZNetView.Destroy 路由双端自毁）
            var unit = go.GetComponent<DdBossSummonUnit>() ?? go.AddComponent<DdBossSummonUnit>();
            unit.Configure(caster, windowSoul, sourceKey, ttl, bindTrueBodyWindow, registerInLedger);
            list.Add(unit);

            if (DouluoPlugin.Log != null)
            {
                DouluoPlugin.Log.LogInfo("[SummonUnit] spawn key=" + sourceKey + " prefab=" + prefabName
                    + " cap=" + cap + " active=" + list.Count + " ttl=" + ttl.ToString("0.#")
                    + " window=" + (bindTrueBodyWindow ? "on" : "off")
                    + " ledger=" + (registerInLedger ? "on" : "off"));
            }
            return unit;
        }

        /// <summary>
        /// 年份墓碑（原生属性）：封死 MonsterYear 年份缩放四条链——EnsureInfo 早退（Init=true 永不重掷）、
        /// PatchGetMaxHealth 不乘 HpMult、PatchGetHoverName 不显年份、RewardKill 不掉环骨；
        /// 并把 Awake 期间已施加的精英体型/词缀移速除回去 + ZDO 三键归零 + 血量同步回原版上限。
        /// 恢复因子单源复用 SummonYearRules.ComputePurgeRestore（与 MonsterYear.PurgeYearForDebugDummy 同款）。
        /// 键名 dd_year/dd_elite/dd_affix 与 MonsterYear.EnsureInfo 写入同值（裸字面量，非消费 YearZdoKeys 单源；改键须两处同改）。
        /// </summary>
        private static void NeutralizeYear(Character c)
        {
            if (c == null) return;
            try
            {
                var nv = c.GetComponent<ZNetView>();
                var zdo = nv != null && nv.IsValid() ? nv.GetZDO() : null;

                // ZDO 年份三键归零（客机按 ZDO 读数，先清零再同步）
                if (zdo != null)
                {
                    zdo.Set("dd_year", 0);
                    zdo.Set("dd_elite", false);
                    zdo.Set("dd_affix", "");
                }

                var info = c.GetComponent<DdMonsterInfo>();
                if (info != null && info.Scaled)
                {
                    // Awake 已施加年份体型/精英体型/词缀移速 → 除回去（恢复因子单源；
                    // 年份体型与 EnsureInfo 同口径：按 info.Year/Elite 本地算，零新 RPC）
                    float yearScale = MonsterYear.YearBodyScaleFor(c, zdo, info.Year, info.Elite);
                    SummonYearRules.ComputePurgeRestore(info.Elite, yearScale, info.AffixCsv, out float scaleDiv, out float speedDiv);
                    if (scaleDiv > 0f && !Mathf.Approximately(scaleDiv, 1f)) c.transform.localScale = c.transform.localScale / scaleDiv;
                    if (!Mathf.Approximately(speedDiv, 1f)) c.m_speed /= speedDiv;
                }

                if (info == null) info = c.gameObject.AddComponent<DdMonsterInfo>();
                info.Year = 0;
                info.Elite = false;
                info.AffixCsv = "";
                info.Init = true;    // 链1：EnsureInfo 早退，永不重掷年份
                info.Scaled = true;  // 挡 EnsureInfo 的 Scaled 块再次放大
                info.RefreshCache(); // HpMult/DmgMult 落回 1 倍 + 空词缀 + 空 HUD 前缀

                // 延迟初始化组件：墓碑在场时它首帧即自毁（MonsterInitRules 判 info.Init）；显式销毁双保险
                var pending = c.GetComponent<DdMonsterInit>();
                if (pending != null) UnityEngine.Object.Destroy(pending);

                // 血量同步回原版上限（若 Awake 已按年份上限 SetHealth，此处回到原生满血）
                c.SetHealth(c.GetMaxHealth());
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[SummonUnit] NeutralizeYear failed: " + e.Message);
            }
        }

        private static List<DdBossSummonUnit> GetOrCreateUnitList(Player caster)
        {
            List<DdBossSummonUnit> list;
            if (!s_units.TryGetValue(caster, out list))
            {
                list = new List<DdBossSummonUnit>();
                s_units[caster] = list;
            }
            return list;
        }

        private static void PruneDestroyed(List<DdBossSummonUnit> list)
        {
            for (int i = list.Count - 1; i >= 0; i--)
            {
                if (list[i] == null) list.RemoveAt(i);
            }
        }

        /// <summary>同源腾位淘汰（口径单源 <see cref="SkillSummonRoster.SelectEvictionsForCap"}；只动同来源，绝不误清其它机制）。
        /// <para>
        /// <b>上限口径（m14 端内回归 FAIL1 修复点）</b>：<paramref name="cap"/> 是调用方**已定档的 effective cap**——
        /// Boss 真单位走 <see cref="BossMechanicRules.SummonUnitCapFor"/>（召根成组闸特例 15 / 其余幻影闸 3~5），
        /// 混召与工坊走 <see cref="BossMechanicRules.ClampSummonCap"/> 域。因此这里必须用
        /// <see cref="SkillSummonRoster.SelectEvictionsForCap"/>（直用），**禁止**再走会二次钳回 5 的
        /// <see cref="SkillSummonRoster.SelectEvictions"/>——否则 S02 一次施放 15 只的第 6 只开始就会被自己静默消灭。
        /// </para>
        /// </summary>
        private static int EvictSameSource(List<DdBossSummonUnit> list, string sourceKey, int cap, int incoming)
        {
            if (list == null || list.Count == 0) return 0;
            var keys = new List<string>(list.Count);
            for (int i = 0; i < list.Count; i++)
            {
                DdBossSummonUnit u = list[i];
                keys.Add(u != null ? u.SourceKey : "");
            }
            IReadOnlyList<int> evictions = SkillSummonRoster.SelectEvictionsForCap(keys, sourceKey, cap, incoming);
            if (evictions.Count == 0) return 0;
            // 倒序删，防下标位移
            for (int i = evictions.Count - 1; i >= 0; i--)
            {
                int index = evictions[i];
                if (index < 0 || index >= list.Count) continue;
                DdBossSummonUnit victim = list[index];
                list.RemoveAt(index);
                if (victim != null) victim.ForceDestroy();
            }
            return evictions.Count;
        }

        /// <summary>
        /// K-B15（2026-12-19 尘拍板「同一角色所有召唤全局一批」）：施放任一 Boss Summon 键前，把该角色（caster）
        /// 之前所有现役 Boss 召唤单位（**跨 sourceKey**）立刻销毁——由调用方 <c>BossSummonUnitRuntime.SpawnFor</c> /
        /// <c>SpawnMixedFor</c> 在生成循环外（施放级）各调一次（绝禁放进 <see cref="Spawn"/> 体内：Spawn 逐只调用，
        /// 放体内会自残同批新单位 = K-B14 召满直接失效）。
        /// <para>
        /// · 查找面 = 既有 <see cref="s_units"/>[caster]（与 UnregisterUnit/ResetOnExitWorld 同款，零新状态、不查账本）；
        /// · 过滤 = <see cref="DdBossSummonUnit.BindsTrueBodyWindow"/>==true（工坊 bind=false 单位跳过、永不触碰）；
        /// · 倒序 RemoveAt + ForceDestroy（与 EvictSameSource 同款删法，防下标位移）；不区分 sourceKey（两层职责正交：
        ///   本方法管「批互斥」，EvictSameSource 管「批内 cap」）。
        /// </para>
        /// </summary>
        internal static int EvictAllBossUnitsFor(Player caster)
        {
            if (caster == null) return 0;
            List<DdBossSummonUnit> list;
            if (!s_units.TryGetValue(caster, out list) || list == null) return 0;
            int evicted = 0;
            for (int i = list.Count - 1; i >= 0; i--)
            {
                DdBossSummonUnit u = list[i];
                if (u == null || !u.BindsTrueBodyWindow) continue;
                list.RemoveAt(i);
                u.ForceDestroy();
                evicted++;
            }
            if (list.Count == 0) s_units.Remove(caster);
            return evicted;
        }

        internal static void UnregisterUnit(Player caster, DdBossSummonUnit unit)
        {
            if (caster == null || unit == null) return;
            List<DdBossSummonUnit> list;
            if (!s_units.TryGetValue(caster, out list)) return;
            list.Remove(unit);
            if (list.Count == 0) s_units.Remove(caster);
        }

        /// <summary>退出世界/重生过渡清场：销毁所有存活真单位并清空登记表（防跨档泄漏）。</summary>
        public static void ResetOnExitWorld()
        {
            foreach (List<DdBossSummonUnit> list in s_units.Values)
            {
                if (list == null) continue;
                for (int i = list.Count - 1; i >= 0; i--)
                {
                    DdBossSummonUnit u = list[i];
                    if (u != null) u.ForceDestroy();
                }
            }
            s_units.Clear();
        }

        private static void LogWarn(string message)
        {
            if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[SummonUnit] " + message);
        }
    }

    /// <summary>
    /// 真单位生命周期驱动（挂生成实例）：TTL + 可选真身窗口 + 施法者死亡 三约束，Owner 端经
    /// ZNetView.Destroy() 原版路由自毁（双端一致）。ZDO 到期键 <see cref="SummonUnitRuntime.ZdoExpireNetKey"/>
    /// 只承载 TTL 到期（net 时间，非持久不落盘）；**真身窗口只在 bindTrueBodyWindow=true 时参与判据**
    /// （Boss 语义；工坊传 false = 只按 TTL），且由 Owner 端活读当前 TrueBodyUntil 判定
    /// （覆盖切魂/提前收尾把 TrueBodyUntil 写 0 的路径，见 Update），不跨端。**本组件由生成端 AddComponent
    /// 到实例、未挂 prefab**：远端客户端实例上不存在本组件，Start 的 `!_configured` 恢复分支实际不可达
    /// （防御保留）。**双端兜底 = 全域清扫器 <see cref="DdBossSummonSweeper"/>**（2026-12-03 尘裁决 3）：
    /// 所有客户端常驻清扫组件纯读 ZDO 到期键判死刑，不依赖生成端内存组件，换主后新 Owner 自动接管，
    /// Owner 断线残留已根治（原「端内观察项」撤）。零新 RPC、零新持久 ZDO 键。
    ///
    /// **类名遗留说明**：本类名沿用 m9 的 `DdBossSummonUnit`（现由 Boss 与工坊共用），改名会牵动宿主接线与
    /// 既有源码锁文本，收益不抵代价 —— 命名债已登记 §8.5，功能与 Boss 无关（真身窗口是可选开关）。
    ///
    /// **实体账本（本波新增，仅工坊登记）**：`Configure(..., registerInLedger: true)` 时实现
    /// <see cref="IEntityOpTarget"/> 并登记到 <see cref="DdEntityHandleRuntime"/>（`DdEntityKind.Summon`），
    /// 使 `MaxSummonsPerPlayer` 看得见真单位；Boss 适配层传 false（维持 m9 现状不计，不改 Boss 真身手感）。
    /// 操作面只支持 Recall（收回 = ForceDestroy）：真单位不引爆（无自带载荷）、不迁移（AI 自主走位）。
    /// </summary>
    public sealed class DdBossSummonUnit : MonoBehaviour, IEntityOpTarget
    {
        private Player _caster;
        private string _sourceKey = "";
        private ZNetView _nview;
        private bool _configured;
        private bool _destroying;
        private float _expireAtLocal;
        private float _expireAtNet;
        private float _spawnedAt;
        private string _windowSoulId = ""; // 生成时武魂 id（G2：活读窗口判据用，切魂即收）
        private bool _hadWindowAtSpawn;    // 生成时是否处于真身窗口（否 → 仅 TTL 兑底）
        private bool _bindTrueBodyWindow;  // 来源开关：Boss=true（真身窗口收尾即收）/ 工坊=false（只按 TTL）
        private int _handle;               // 实体句柄账本句柄（0 = 未登记；仅工坊来源登记）

        internal string SourceKey { get { return _sourceKey; } }

        /// <summary>真身窗口绑定开关（true = Boss 真单位域 / false = 工坊域；K-B15 跨键清场过滤条件，只读）。</summary>
        internal bool BindsTrueBodyWindow { get { return _bindTrueBodyWindow; } }

        // ---------- IEntityOpTarget（账本二次操作面；掩码只含 Recall）----------

        /// <summary>操作面自述掩码：真单位只支持「收回」（登记掩码取交集）。</summary>
        public DdEntityOpMask SupportedOps { get { return DdEntityOpMask.Recall; } }

        /// <summary>是否存活（Unity 假 null 语义 + 自毁中标记）。</summary>
        public bool IsAlive { get { return this != null && !_destroying; } }

        /// <summary>活位置（距离/挂起判定用；真单位会自主走位，禁按生成点快照）。</summary>
        public DdVec3 Position
        {
            get
            {
                Vector3 p = transform.position;
                return new DdVec3(p.x, p.y, p.z);
            }
        }

        /// <summary>引爆：真单位掩码不含 Detonate（AI 无自带载荷），空实现。</summary>
        public void Detonate() { }

        /// <summary>收回：走与 TTL 到期同一条自毁路由（ForceDestroy）。</summary>
        public void Recall() { ForceDestroy(); }

        /// <summary>迁移：真单位掩码不含 Relocate（AI 自主走位，挪了会打断寻敌），空实现。</summary>
        public void Relocate(Vector3 dest) { }

        // ---------- 生命周期 ----------

        public void Configure(Player caster, SoulState soul, string sourceKey, float ttlSeconds,
            bool bindTrueBodyWindow, bool registerInLedger)
        {
            _configured = true;
            _spawnedAt = Time.time;
            _caster = caster;
            _sourceKey = string.IsNullOrEmpty(sourceKey) ? "" : sourceKey.Trim();
            _bindTrueBodyWindow = bindTrueBodyWindow;

            // 来源分域重钳：工坊真单位（bind=false）走 6~30（ClampSummonTtlWorkshop）；Boss 真单位（bind=true）走
            // Boss 真单位专属域 6~30（ClampBossRealSummonTtl，K-B14 2026-12-19 尘拍板 TTL 7→30 秒，T-B12 分域）。
            // 分域信号用现有 bindTrueBodyWindow（唯一工坊调用点传 false、Boss 四个调用点传 true）；
            // 旧 ClampSummonTtl 6~8 一字不动（仍服务幻影/工坊回落，禁顺手改）。
            float ttl = bindTrueBodyWindow
                ? BossMechanicRules.ClampBossRealSummonTtl(ttlSeconds)
                : BossMechanicRules.ClampSummonTtlWorkshop(ttlSeconds);
            // TTL 快照（唯一写进 ZDO 到期键的约束）；真身窗口不在生成时快照，改由 Update 活读
            // SoulState.Local 的 TrueBodyUntil 判定（G2：覆盖 EndTrueBody 提前收尾把 TrueBodyUntil 写 0 的路径）。
            _expireAtLocal = Time.time + ttl;
            _expireAtNet = SoulRing.NetNow() + ttl;
            // 生成时是否处于真身窗口：bind=true 且当时处于窗口 → 窗口收尾参与判据（活读）；
            // bind=false（工坊）或当时无窗口（探针等旁路）→ 仅 TTL 兑底。
            _windowSoulId = bindTrueBodyWindow && soul != null ? soul.SoulId : "";
            _hadWindowAtSpawn = bindTrueBodyWindow && soul != null && soul.TrueBodyUntil > Time.time;

            var nv = GetComponent<ZNetView>();
            if (nv != null && nv.IsValid())
            {
                ZDO zdo = nv.GetZDO();
                if (zdo != null)
                {
                    zdo.Persistent = false;
                    zdo.Set(SummonUnitRuntime.ZdoExpireNetKey, _expireAtNet);
                }
            }

            if (registerInLedger)
            {
                // 账本登记（照幻影 DdSummonPhantom.Init 范式）：真单位没有 SkillExecutionContext，
                // 这里构造最小上下文，skillId 走 ctx.Skill.SkillId（= sourceKey），Plan 缺省 null。
                var skillStub = new LearnedSkill
                {
                    WuhunId = soul != null ? soul.SoulId : "",
                    SkillId = string.IsNullOrEmpty(_sourceKey) ? SummonUnitRuntime.FallbackSourceKey : _sourceKey,
                    Name = "召唤单位",
                    Type = "active",
                    Slot = 1,
                    Order = 1
                };
                var entityCtx = new SkillExecutionContext { Caster = caster, Soul = soul, Skill = skillStub };
                _handle = DdEntityHandleRuntime.Register(entityCtx, DdEntityKind.Summon, this, _expireAtLocal,
                    DdEntityOpMask.Recall);
            }
        }

        void Awake()
        {
            _nview = GetComponent<ZNetView>();
            if (_spawnedAt <= 0f) _spawnedAt = Time.time;
        }

        void Start()
        {
            if (_nview == null) _nview = GetComponent<ZNetView>();
            if (_nview != null && _nview.IsValid())
            {
                ZDO zdo = _nview.GetZDO();
                if (zdo != null)
                {
                    zdo.Persistent = false;
                    if (!_configured)
                    {
                        // 不可达防御分支：本组件未挂 prefab，远端/换主实例上不存在 → 此分支不会被执行；
                        // 双端 TTL 一致靠 Owner 端 ZNetView.Destroy 路由。保留为本地兜底。
                        _expireAtNet = zdo.GetFloat(SummonUnitRuntime.ZdoExpireNetKey, 0f);
                        float remain = _expireAtNet > 0f
                            ? Math.Max(0f, _expireAtNet - SoulRing.NetNow())
                            : BossMechanicRules.DefaultSummonTtlSeconds;
                        _expireAtLocal = Time.time + remain;
                    }
                }
            }
            else if (!_configured)
            {
                // 不可达防御分支（同 ZDO 分支注释）：仅本地兜底，正常路径不经此。
                _expireAtLocal = Time.time + BossMechanicRules.DefaultSummonTtlSeconds;
                _expireAtNet = SoulRing.NetNow() + BossMechanicRules.DefaultSummonTtlSeconds;
            }
        }

        void Update()
        {
            if (_destroying) return;

            if (_nview == null || !_nview.IsValid())
            {
                if (Time.time >= _expireAtLocal)
                {
                    _destroying = true;
                    ZNetDestroyUtil.SafeDestroyZNet(gameObject);
                }
                return;
            }

            ZDO zdo = _nview.GetZDO();
            if (zdo != null && zdo.Persistent)
            {
                zdo.Persistent = false; // 存档残留防线：任何路径翻回持久都立即压回
            }

            if (!_nview.IsOwner()) return;

            // G2：真身窗口活读（生成端 Owner 在线时）：切魂/提前收尾把 TrueBodyUntil 写 0、或窗口自然到期
            // → 单位立即自毁；同一魂同帧重开窗口（先 EndTrueBody 再 TrueBody）时单位随新窗口续命，属可接受语义。
            // 来源开关：bindTrueBodyWindow=false（工坊召唤）时恒 false ⇒ 只按 TTL，不跟玩家真身窗口。
            bool windowEnded = false;
            if (_bindTrueBodyWindow && _hadWindowAtSpawn)
            {
                SoulState local = SoulState.Local;
                windowEnded = local == null
                    || !string.Equals(local.SoulId, _windowSoulId, StringComparison.Ordinal)
                    || local.TrueBodyUntil <= 0f
                    || Time.time >= local.TrueBodyUntil;
            }

            if (_caster == null || _caster.IsDead()
                || Time.time >= _expireAtLocal
                || SoulRing.NetNow() >= _expireAtNet
                || windowEnded)
            {
                _destroying = true;
                SkillSystem.SpawnVfx("vfx_HitSparks", transform.position + Vector3.up * 0.9f);
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogInfo("[SummonUnit] despawn key=" + _sourceKey
                        + " age=" + (Time.time - _spawnedAt).ToString("0.0"));
                }
                _nview.Destroy();
            }
        }

        internal void ForceDestroy()
        {
            if (_destroying) return;
            _destroying = true;
            ZNetDestroyUtil.SafeDestroyZNet(gameObject);
        }

        void OnDestroy()
        {
            if (_handle != 0)
            {
                DdEntityHandleRuntime.Unregister(_handle);
                _handle = 0;
            }
            if (_caster != null) SummonUnitRuntime.UnregisterUnit(_caster, this);
        }
    }

    // 残余敌对化风险排查结论（m9 书面记录，原样继承）：
    //   1) tamed 早退块在 BaseAI.IsEnemy 的最前判定，先于 faction switch 与 aggravated 分支 →
    //      玩家攻击/激怒本单位也不会翻脸（IsEnemy(tamed, player) 恒 false）。风险：无。
    //   2) 客机收敛窗口 ~1s（Character.IsTamed 每 1s 从 ZDO 读 s_tamed）；AI 只在 Owner 端运行，
    //      且 Owner 端 SetTamed 立即生效 → 该窗口内不存在以未收敛 tamed 状态驱动 AI 的路径。风险：无。
    //   3) HuntPlayer 回落（FindEnemy 无敌人时返回最近玩家）会被 UpdateTarget 的
    //      `!IsEnemy(m_targetCreature)` 复检清掉（MonsterAI.cs:300）。风险：无。
    //   4) 本单位被怪物攻击会正常掉血/死亡（tamed 生物原版语义）；**死亡零掉落**（尘裁决 2026-12-03）：
    //      生成即关闭 CharacterDrop 掉落（原版公开 API，CharacterDrop.cs:57），不拦截 OnDeath。
    //   5) 玩家武器物理扫到本单位会误伤（原版 tamed 宠物同款友伤），属原版语义；mod 技能面
    //      经 SkillTargetSnapshot（isEnemy = !IsTamed）不会自动选中本单位。风险：低，端内目检。
    //   6) 本单位与玩家死灵法杖的 PlayerSpawned 骷髅：两者都 tamed（Skeleton_Friendly 出生即 m_tamed=true），
    //      BaseAI.IsEnemy 的 tamed 早退块（BaseAI.cs:1212-1216）对「同 tamed」双向豁免 → 实际不互殴。
    //   7) Owner 断线退出（非正常退世界）已根治（2026-12-03 尘裁决 3）：全域清扫器 DdBossSummonSweeper
    //      挂所有客户端、判据全来自 ZDO 到期键（不依赖本组件），换主后新 Owner 的清扫器自动接管销毁。
    //      施法者死亡/窗口收尾在 Owner 在线时由本组件毫秒级响应，断线场景由清扫器按到期兜底（≤TTL）。

    /// <summary>
    /// 全域清扫器（2026-12-03 尘裁决 3：玩家离线自动清除，根治）：常驻组件（DontDestroyOnLoad，所有客户端
    /// 各挂一个），周期 <see cref="SweepIntervalSeconds"/> 遍历 <see cref="Character.GetAllCharacters"/>：
    /// 判据全部来自 ZDO——到期键 <see cref="SummonUnitRuntime.ZdoExpireNetKey"/> > 0 且 NetNow 已到期 +
    /// 本端 IsOwner + 非玩家 + 单位未死；命中即 <see cref="ZNetView.Destroy"/>（原版路由，双端一致）。
    /// 不依赖生成端内存组件 → Owner 断线换主后，新 Owner 的清扫器自动接管，残留根治。
    /// 施法者死亡/真身窗口收尾仍由 DdBossSummonUnit 在 Owner 在线时毫秒级响应（清扫器只判到期，不加扩判）。
    /// 先收集后销毁：禁在遍历 Character 容器期间增删容器。零新 RPC、零新持久 ZDO 键。
    ///
    /// **类名遗留说明**：沿用 m9 的 `DdBossSummonSweeper`（宿主 `DouluoDalu.cs:308` 已接线 + 源码锁文本），
    /// 功能与 Boss 无关——工坊召唤的真单位同样由它兜底清除（同一 ZDO 到期键判据）。
    /// </summary>
    public sealed class DdBossSummonSweeper : MonoBehaviour
    {
        /// <summary>清扫周期（秒；尘裁决 3 建议 2s）。</summary>
        public const float SweepIntervalSeconds = 2f;

        private static DdBossSummonSweeper s_instance;
        private float _nextSweepAt;

        /// <summary>幂等挂常驻清扫组件（DouluoDalu.Awake 接线；重复调用零副作用）。</summary>
        public static void EnsureAttached()
        {
            if (s_instance != null) return;
            var go = new GameObject("dd_summon_unit_sweeper");
            UnityEngine.Object.DontDestroyOnLoad(go);
            s_instance = go.AddComponent<DdBossSummonSweeper>();
        }

        void Update()
        {
            if (Time.time < _nextSweepAt) return;
            _nextSweepAt = Time.time + SweepIntervalSeconds;
            Sweep();
        }

        private static void Sweep()
        {
            if (ZNetScene.instance == null || ZDOMan.instance == null) return;

            var chars = Character.GetAllCharacters();
            if (chars == null || chars.Count == 0) return;

            float now = SoulRing.NetNow();
            List<ZNetView> condemned = null;
            for (int i = 0; i < chars.Count; i++)
            {
                Character c = chars[i];
                if (c == null || c is Player || c.IsDead()) continue;

                var nv = c.GetComponent<ZNetView>();
                if (nv == null || !nv.IsValid() || !nv.IsOwner()) continue;
                ZDO zdo = nv.GetZDO();
                if (zdo == null) continue;

                float expire = zdo.GetFloat(SummonUnitRuntime.ZdoExpireNetKey, 0f);
                if (expire <= 0f || now < expire) continue;

                if (condemned == null) condemned = new List<ZNetView>();
                condemned.Add(nv);
            }

            // 先收集后销毁：禁在遍历 Character 容器期间增删容器
            if (condemned == null) return;
            for (int i = 0; i < condemned.Count; i++)
            {
                ZNetView nv = condemned[i];
                if (nv != null && nv.IsValid()) nv.Destroy();
            }
        }
    }
}
