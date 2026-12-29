using System.Collections.Generic;
using UnityEngine;

namespace DouluoDalu
{
    // M13 片 3：Boss 召唤的**薄适配层**（通用部分已整体搬到 `src/SummonUnitRuntime.cs`）。
    //
    // 本文件只保留「Boss 专用」的三件事，其余全转发：
    //   ① 机制键 → prefab 映射（S02_summon→TentaRoot / S03_summon→Blob / S06_summon→Seeker，表在
    //      `BossMechanicRules`；S02 的「每次 5 只环形小簇 + 原版召根起手音」也由本层的 SpawnFor 承载）；
    //   ② S07 陨石雨灰烬的每波构成（1 近战 + 1 弓手 + 落点散布）；
    //   ③ 真身窗口语义（Boss 召唤物随真身窗口收尾即收 → `bindTrueBodyWindow: true`）。
    //
    // 三个转发开关（与本波新增的通用参数一一对应，Boss 侧行为零变化）：
    //   * `bindTrueBodyWindow: true` + `soul` —— m9 现行语义（真身窗口收尾即收）；
    //   * `registerInLedger: false` —— Boss 真身召唤**不进**实体账本（维持 m9 现状不计，
    //     不改 Boss 真身手感；尘裁决「账本仅工坊登记」）；
    //   * 零掉落 / 年份墓碑 / 清扫器 —— 都在 `SummonUnitRuntime.Spawn` 体内，搬迁即通用。
    //
    // **public API 逐字不变**：`SpawnFor` / `SpawnMeteorAshlands` / `ResetOnExitWorld` /
    // `ActiveUnitCount` / `ZdoExpireNetKey` 五个成员签名与取值与 m9 完全一致
    // （`BossMechanicRuntime.cs:273`、`:770`、`:1023` 三个调用点零改动）。
    //
    // 红线：零新 RPC、零新持久 ZDO 键；到期键 `dd_summon_unit_expire_net` 的**字面量单源在
    // `SummonUnitRuntime`**，本文件只做常量转发（同值，非第二份字面量）。
    // 类名/组件名 `DdBossSummonUnit` / `DdBossSummonSweeper` 为命名遗留，见 SummonUnitRuntime 头注释。

    /// <summary>Boss 真单位召唤适配层（S03 召软泥 / S06 召虫 / S07 陨石雨灰烬）。</summary>
    public static class BossSummonUnitRuntime
    {
        /// <summary>真单位 TTL 到期时刻（net 时间）的 ZDO 键——**转发**，字面量单源在 <see cref="SummonUnitRuntime.ZdoExpireNetKey"/>。</summary>
        public const string ZdoExpireNetKey = SummonUnitRuntime.ZdoExpireNetKey;

        /// <summary>当前存活真单位总数（跨施法者合计；只读探针用。转发 <see cref="SummonUnitRuntime.ActiveUnitCount"/>）。</summary>
        public static int ActiveUnitCount
        {
            get { return SummonUnitRuntime.ActiveUnitCount; }
        }

        /// <summary>
        /// S02 召根 / S03 召软泥 / S06 召虫 / S08 召触手：单次施放召真单位（**每次几只**、**落点散布**由 Core 定档：
        /// K-B14「每次施放直接召满上限」⇒ 召根 15 只/15m、召软泥 3 只/1.2m、召虫 5 只/1.2m、召触手 9 只/15m）。
        /// 由 BossMechanicRuntime.DispatchSummon 在 Summon 分派时路由（B15 分裂/B20 投虱仍走幻影）。
        /// </summary>
        public static bool SpawnFor(Player caster, SoulState soul, BossMechanicSpec spec)
        {
            if (caster == null || soul == null)
            {
                LogWarn("SpawnFor: caster/soul null");
                return false;
            }
            if (spec.Kind != BossMechanicKind.Summon)
            {
                LogWarn("SpawnFor: spec kind=" + spec.Kind + " 不是 Summon (key=" + spec.Key + ")");
                return false;
            }

            string prefabName = BossMechanicRules.SummonUnitPrefabFor(spec.Key);
            if (string.IsNullOrEmpty(prefabName))
            {
                LogWarn("SpawnFor: key=" + spec.Key + " 无真单位 prefab 映射（幻影口径不该走本路径）");
                return false;
            }

            // 同源上限：召根走成组闸特例（15，尘裁决 B1），其余仍走幻影闸 3~5（旧行为零变化）。
            int cap = BossMechanicRules.SummonUnitCapFor(spec.Key, spec.SummonCap);
            float ttl = BossMechanicRules.ClampBossRealSummonTtl(BossMechanicRules.DefaultBossRealSummonTtlSeconds);
            Vector3 center = BossMechanicRuntime.SnapToGround(SkillProjectiles.AimPoint(caster));

            // 每次施放数量与散布（K-B14「每次施放直接召满上限」；S02=15/15m、S03 召软泥=3/1.2m、S06 召虫=5/1.2m、
            // S08 召触手=9/15m）：两者都是 Core 定档，与「同屏上限 cap」严格区分——cap = 同屏最多几只，perCast = 本次出几只。
            // 落点用成组盘面分布（ComputeSummonGroupOffsets）：count=1 或半径 0 时恒返回 {Zero}（非召唤键兜底）。
            int perCast = BossMechanicRules.SummonUnitPerCastFor(spec.Key);
            float spread = BossMechanicRules.SummonUnitSpreadRadiusFor(spec.Key);
            IReadOnlyList<DdVec3> offsets = BossMechanicRules.ComputeSummonGroupOffsets(perCast, spread);

            int spawned = 0;
            // K-B15（同一角色全局一批）：施放级清场一次——先把该角色之前所有现役 Boss 召唤单位（跨 sourceKey，
            // bind=true）立刻销毁，再生成新批。⚠ 必须留在生成循环外：SummonUnitRuntime.Spawn 逐只调用，
            // 放体内会自残同批新单位（K-B14 召满直接失效）；工坊 bind=false 单位不受影响。
            SummonUnitRuntime.EvictAllBossUnitsFor(caster);
            for (int i = 0; i < offsets.Count && i < perCast; i++)
            {
                DdVec3 off = offsets[i];
                Vector3 pos = BossMechanicRuntime.SnapToGround(new Vector3(center.x + off.X, center.y, center.z + off.Z));
                // Boss 语义：真身窗口参与收尾（bindTrueBodyWindow: true）+ 不进实体账本（registerInLedger: false）
                if (SummonUnitRuntime.Spawn(caster, prefabName, pos, cap, ttl, spec.Key,
                        bindTrueBodyWindow: true, windowSoul: soul, registerInLedger: false) != null)
                {
                    spawned++;
                }
            }

            // 原版召根起手音（m14 S02；门控单源在 Core，其余机制键一个音都不发）：在簇中心播一次
            if (spawned > 0 && ElderSkillFxRules.ShouldPlaySpawnRoots(soul.SoulId, spec.Key))
            {
                DdElderSkillFx.PlaySpawnRoots(center);
            }

            if (spawned == 0)
            {
                LogWarn("SpawnFor: key=" + spec.Key + " prefab=" + prefabName + " 一只都没生成（见上方 [SummonUnit] 告警）");
                return false;
            }
            if (DouluoPlugin.Log != null && perCast != 1)
            {
                DouluoPlugin.Log.LogInfo("[BossSummonUnit] spawn key=" + spec.Key + " perCast=" + perCast
                    + " spawned=" + spawned + " spread=" + spread.ToString("0.#") + " cap=" + cap);
            }
            return true;
        }

        /// <summary>
        /// S07 召灰烬：并入陨石雨演出（拍板 9），每波首颗落地时召 <see cref="BossMechanicRules.MeteorAshlandPerWave"/> 只
        /// （1 近战 Charred_Melee_Fader + 1 弓手 Charred_Archer_Fader，原版 Fader 战两种灰烬变体）。
        /// 由 DdMeteorStrike.Land 调用（仅 S07_obstacle 经 MeteorAshlandCountFor 非 0）；全场上限沿用
        /// <see cref="BossMechanicRules.MaxSummonCap"/>（5，同源淘汰）。返回实际生成数量。
        /// </summary>
        public static int SpawnMeteorAshlands(Player caster, SoulState soul, string mechanicKey, Vector3 impactPoint)
        {
            int perWave = BossMechanicRules.MeteorAshlandCountFor(mechanicKey);
            if (perWave <= 0) return 0;
            if (caster == null || soul == null)
            {
                LogWarn("SpawnMeteorAshlands: caster/soul null (key=" + mechanicKey + ")");
                return 0;
            }

            string[] prefabs = BossMechanicRules.MeteorAshlandPrefabs();
            float ttl = BossMechanicRules.ClampBossRealSummonTtl(BossMechanicRules.DefaultBossRealSummonTtlSeconds);
            IReadOnlyList<DdVec3> offsets = BossMechanicRules.ComputeObstacleOffsets(perWave, BossMechanicRules.MeteorAshlandSpreadRadiusMeters);

            int spawned = 0;
            for (int i = 0; i < offsets.Count && i < perWave; i++)
            {
                DdVec3 off = offsets[i];
                Vector3 pos = BossMechanicRuntime.SnapToGround(
                    new Vector3(impactPoint.x + off.X, impactPoint.y, impactPoint.z + off.Z));
                string prefabName = prefabs[i % prefabs.Length];
                // Boss 语义同 SpawnFor：真身窗口参与收尾 + 不进实体账本
                DdBossSummonUnit unit = SummonUnitRuntime.Spawn(caster, prefabName, pos,
                    BossMechanicRules.MaxSummonCap, ttl, mechanicKey,
                    bindTrueBodyWindow: true, windowSoul: soul, registerInLedger: false);
                if (unit != null) spawned++;
            }
            return spawned;
        }

        /// <summary>
        /// S03 骷髅混合召（m14）：按原版 `bonemass_spawn` 口径逐只**独立随机**从
        /// <see cref="BossMechanicRules.MixedSummonPrefabsFor"/> 的池（Skeleton/Blob）里抽，每只都走
        /// <see cref="SummonUnitRuntime.Spawn"/> 的真单位链（白名单 → 零掉落双链 → MakeTame 友方化 → TTL）。
        ///
        /// <para>
        /// <b>为什么不直放原版投掷载体</b>：原版链是 throw 投射物 →`m_spawnOnHit = bonemass_spawn`→ SpawnAbility，
        /// 而 **SpawnAbility 不友方化**——直放会召出敌对 Skeleton/Blob 打玩家。所以本事只取「召什么/召几只」的语义，
        /// 生成全走范式 B 真单位路径（不实例化 bonemass_spawn、不碰 throw 的 m_spawnOnHit）。
        /// </para>
        ///
        /// <para>
        /// 数量：每只 1 次 <see cref="SummonUnitRuntime.Spawn"/>，共 <see cref="BossMechanicRules.MixedSummonPerCast"/> 只
        /// （K-B14「每次施放直接召满上限」⇒ = <see cref="BossMechanicRules.MixedSummonCap"/> 4 只，裁量依据见该常量注释）；
        /// 同源上限 = <see cref="BossMechanicRules.ClampSummonCap"/>
        /// （spec.SummonCap = <see cref="BossMechanicRules.MixedSummonCap"/> 4，超限先逃同源旧单位）。
        /// 不带毒域伴生（毒域仍绑「召软泥」槽——原版 throw 不带毒云）。
        /// </para>
        ///
        /// 返回实际生成数量（取件/白名单失败的个体计入 0，不静默）。
        /// </summary>
        public static int SpawnMixedFor(Player caster, SoulState soul, BossMechanicSpec spec)
        {
            if (caster == null || soul == null)
            {
                LogWarn("SpawnMixedFor: caster/soul null");
                return 0;
            }
            if (spec.Kind != BossMechanicKind.Summon)
            {
                LogWarn("SpawnMixedFor: spec kind=" + spec.Kind + " 不是 Summon (key=" + spec.Key + ")");
                return 0;
            }
            IReadOnlyList<string> pool = BossMechanicRules.MixedSummonPrefabsFor(spec.Key);
            if (pool.Count == 0)
            {
                LogWarn("SpawnMixedFor: key=" + spec.Key + " 无混合召 prefab 池（非混合召键不该走本路径）");
                return 0;
            }

            int cap = BossMechanicRules.ClampSummonCap(spec.SummonCap);
            float ttl = BossMechanicRules.ClampBossRealSummonTtl(BossMechanicRules.DefaultBossRealSummonTtlSeconds);
            Vector3 center = BossMechanicRuntime.SnapToGround(SkillProjectiles.AimPoint(caster));

            // 落点均布：单源 Core 纯函数（宿主不再自己写黄金角/半径字面量）
            IReadOnlyList<DdVec3> offsets = BossMechanicRules.ComputeObstacleOffsets(
                BossMechanicRules.MixedSummonPerCast, BossMechanicRules.MixedSummonSpreadRadiusMeters);

            int spawned = 0;
            // K-B15（同一角色全局一批）：施放级清场一次（与 SpawnFor 同款；说明见 SpawnFor / EvictAllBossUnitsFor）。
            // ⚠ 必须留在生成循环外（Spawn 逐只调用，放体内会自残本批新单位）。
            SummonUnitRuntime.EvictAllBossUnitsFor(caster);
            for (int i = 0; i < BossMechanicRules.MixedSummonPerCast; i++)
            {
                // 原版口径 = 逐只独立随机（不是固定 1+1）；落点逐只微散，防两只重叠卡位。
                string prefabName = BossMechanicRules.MixedSummonPrefabAt(spec.Key, UnityEngine.Random.Range(0, int.MaxValue));
                if (string.IsNullOrEmpty(prefabName))
                {
                    LogWarn("SpawnMixedFor: 第 " + i + " 只取名为空（池=" + pool.Count + "）");
                    continue;
                }
                DdVec3 offset = i < offsets.Count ? offsets[i] : DdVec3.Zero;
                Vector3 pos = BossMechanicRuntime.SnapToGround(center + new Vector3(offset.X, 0f, offset.Z));
                // Boss 语义同 SpawnFor：真身窗口参与收尾 + 不进实体账本
                DdBossSummonUnit unit = SummonUnitRuntime.Spawn(caster, prefabName, pos, cap, ttl, spec.Key,
                    bindTrueBodyWindow: true, windowSoul: soul, registerInLedger: false);
                if (unit != null) spawned++;
            }

            if (DouluoPlugin.Log != null)
            {
                DouluoPlugin.Log.LogInfo("[BossSummonUnit] mixed spawn key=" + spec.Key + " spawned=" + spawned
                    + " perCast=" + BossMechanicRules.MixedSummonPerCast + " cap=" + cap
                    + " ttl=" + ttl.ToString("0.#"));
            }
            return spawned;
        }

        /// <summary>退出世界/重生过渡清场（转发 <see cref="SummonUnitRuntime.ResetOnExitWorld"/>）：
        /// 销毁所有存活真单位并清空登记表（Boss 与工坊召唤物同表，一并清）。</summary>
        public static void ResetOnExitWorld()
        {
            SummonUnitRuntime.ResetOnExitWorld();
        }

        private static void LogWarn(string message)
        {
            if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[BossSummonUnit] " + message);
        }
    }
}
