using System;
using System.Collections.Generic;
using UnityEngine;

namespace DouluoDalu
{
    // ============================================================================================
    // m16 片 3：S08 冰霜之王 槽 2「冰刺雨」——**范式 A 第四棒（路线 B：mod 自管撒布）**。
    //
    // 为什么是路线 B（取证钉死，禁改回直放）：
    //   原版链 = `tendrilspawn`-style Attack → `spawn_frozenking_spikerain`（SpawnAbility）→ 逐发实例化
    //   `projectile_spikes_frozenking`。而 `SpawnAbility.SetupProjectile` 调 `projectile.Setup(owner, vec*15, -1,
    //   null, null, null)`（反编译 `SpawnAbility.cs:311-321`）——**hitData 恒 null** ⇒ 直放该载体时子投射物只能吃
    //   prefab 自带的 4×100 伤害，**mod 的计划伤害注不进去**（m9 陨石范式同样问题，故那边也是自管撒布）。
    //   所以这里照 <see cref="DdQueenSpit"/> 的形状自建撒布器：逐发 `Instantiate` + `Setup` 注入武魂伤害。
    //
    // 与原版对齐的三件事（全部取证实测，见 <see cref="FrozenKingSkillRules"/>）：
    //   ① **生成位置**：施法者上方 15m（`groundOffset = 15`），在 r30（`spawnRadius = 30`）圆盘内散布；
    //   ② **初速**：**15 m/s 朝目标方向**（`SpawnAbility.m_projectileVelocity = 15`、`VelocityMax = 0`）——
    //      **不是零初速自由落体**；重力仍是 prefab 自带的 15（`m_gravity = 15`），所以轨迹是「斜射 + 下坠」。
    //      本类**刻意不加弹道抬升**（那是 m14 酸液抛物线的手感口径，与冰刺原版不同）；
    //   ③ **伤害**：发射时刻算一次计划总量 × <see cref="FrozenKingSkillRules.SpikeTotalPlanMultiplier"/>
    //      ÷ 发数，每发一份，类型组成等比还原（m17 起走六载体共用内核 <see cref="VanillaCarrierDoseRules"/>）；
    //
    // 与 <see cref="DdQueenSpit"/> 的差异面（都是载体固有事实，禁「为了统一」抹平）：
    //   * 生成点是**高空散布**而不是胸口；每发的**朝向各不相同**（各自朝目标）；
    //     原版的 ±3° 精度抖动来自 **SpawnAbility 的** `m_projectileAccuracy`（`Projectile.Setup` 本身不做散布），
    //     路线 B 不经过 SpawnAbility ⇒ 由本类用 Core 纯函数 `SpikeApplySpread` 自己抖（否则 20 发精确汇聚成一条线，
    //     比原版更准，观感失真 —— 三审 G4）；
    //   * prefab 自带 `m_spawnOnHit = null`（取证），仍**防守性置 null**（防资产日后改动静默孵化敌对单位）；
    //   * prefab 保留 `aoe = 5` 溅射与 `stayTTL = 1` 落地残留（原版手感），兜底销毁覆盖 ttl8 + 2s 余量 = 10s。
    //
    // 联机口径：实例化后**保留根 ZNetView**（`Awake` 建 ZDO ⇒ 原版同步链按同步距离把冰刺复制给队友，零新 RPC）；
    //   剥掉根 ZNetView 会让投射物原地不动、永不命中（m8-s07 片 5.1 踩过的坑）。
    //   本类自己的驱动 GameObject 没有 ZNetView（纯本地调度器），随 `Destroy(gameObject)` 收尾。
    //
    // 失败诚实：取件失败 / 缺 Projectile / 计划无伤害块 / 单发换算 ≤0 —— 全部 <see cref="WarnOnce"/> 告警
    //   并如实返回 false（不抛异常、不静默生成一堆 0 伤害的假冰刺）。
    // ============================================================================================

    /// <summary>冰刺雨撒布驱动（路线 B：逐发 Instantiate + Setup 注入武魂伤害）。</summary>
    public sealed class DdFrozenKingSpike : MonoBehaviour
    {
        /// <summary>已告警过的失败点（只吵一次：逐发重试失败时不刷屏）。</summary>
        private static readonly HashSet<string> s_warned = new HashSet<string>(StringComparer.Ordinal);

        private Player _caster;
        private FrozenKingSpikeProfile _profile;
        private HitData.DamageTypes _shotDamage;
        private Vector3 _aimCenter;
        private Vector3 _fallbackForward;
        private float _nextShotAt;
        private int _shotsFired;

        /// <summary>
        /// 拉起一次高空冰刺雨。返回 false = 前置失败（已诚实告警），调用方据此按 0 发汇报。
        /// 伤害与目标点在这一刻定下（发射时刻算伤害），N 发共用同一份数值。
        /// </summary>
        public static bool Spawn(Player caster, SoulState soul, SkillPrimitivePlan plan, Vector3 aimCenter,
            FrozenKingSpikeProfile profile)
        {
            if (caster == null || soul == null || plan == null)
            {
                WarnOnce("spawn-null", "caster/soul/plan 缺一，冰刺雨未生成");
                return false;
            }
            if (!profile.Enabled || string.IsNullOrEmpty(profile.PrefabName) || profile.ShotCount <= 0)
            {
                WarnOnce("profile-disabled", "冰刺雨档未启用（Enabled/PrefabName/ShotCount 非法），冰刺雨未生成");
                return false;
            }
            // 档归一（三审 W9）：发数/间隔/高度/半径/初速全部过 Core 钳制后再用，
            // 脏档（999 发 / -5m 高度 / 0.0001s 间隔）不会被直接拿去循环。
            profile = FrozenKingSkillRules.NormalizeSpikeProfile(profile);
            if (ZNetScene.instance == null)
            {
                WarnOnce("no-znet-scene", "ZNetScene 不可用，冰刺雨未生成");
                return false;
            }
            if (ZNetScene.instance.GetPrefab(profile.PrefabName) == null)
            {
                WarnOnce("prefab-" + profile.PrefabName,
                    "原版 prefab 取件失败（资源改名/移除？）：" + profile.PrefabName + " —— 本发降级为无弹幕");
                return false;
            }

            HitData.DamageTypes damage;
            float planTotal;
            if (!TryBuildShotDamage(soul, plan, profile.ShotCount, out damage, out planTotal)) return false;

            // 起手演出（原版 `fx_frozenking_spikerain_summoning`，Chain swirls×2）：缺失只降级观感。
            FrozenKingSkillFx.SpawnCast(profile.FxPrefab, caster.transform.position, profile.FxLifetimeSeconds);

            Vector3 fallbackForward = DdHorizontalAim.Flatten(caster.transform.forward, Vector3.forward);
            var go = new GameObject("dd_frozenking_spike");
            go.transform.position = caster.transform.position;
            var spike = go.AddComponent<DdFrozenKingSpike>();
            spike._caster = caster;
            spike._profile = profile;
            spike._shotDamage = damage;
            spike._aimCenter = aimCenter;
            spike._fallbackForward = fallbackForward;
            spike._nextShotAt = Time.time;   // 第一发立即

            if (DouluoPlugin.Log != null)
            {
                DouluoPlugin.Log.LogInfo("[FrozenKingSpike] 施放 prefab=" + profile.PrefabName
                    + " plan=" + plan.SkillId
                    + " planTotal=" + planTotal.ToString("0.##")
                    + " x" + profile.TotalPlanMultiplier.ToString("0.#") + "="
                    + (planTotal * profile.TotalPlanMultiplier).ToString("0.##")
                    + " perShot=" + (FrozenKingSkillRules.SpikePerShotDamage(planTotal, profile.ShotCount)
                        * profile.TotalPlanMultiplier).ToString("0.###")
                    + " shots=" + profile.ShotCount + "x" + profile.ShotIntervalSeconds.ToString("0.##") + "s"
                    + " speed=" + profile.SpeedMetersPerSecond.ToString("0.#") + "m/s"
                    + " gravity=" + FrozenKingSkillRules.SpikeGravity.ToString("0.#")
                    + " from=+" + profile.SpawnHeightMeters.ToString("0.#") + "m r=" + profile.SpawnRadiusMeters.ToString("0.#") + "m");
            }
            return true;
        }

        void Update()
        {
            // 悬空面①（施法者先死/先失效）：取消后续连发（已发射的冰刺照常飞行结算）。
            if (_caster == null || _caster.IsDead())
            {
                Destroy(gameObject);
                return;
            }
            if (_shotsFired >= _profile.ShotCount)
            {
                Destroy(gameObject);
                return;
            }
            if (Time.time < _nextShotAt) return;

            FireShot();
            _shotsFired++;
            _nextShotAt = Time.time + _profile.ShotIntervalSeconds;
        }

        /// <summary>
        /// 单发：非激活暂存实例化（挂起 Awake ⇒ 激活前可安全写字段）→ 防守性剥 `m_spawnOnHit` → 构造 HitData →
        /// <c>Setup(初速向量)</c> → 脱离暂存即激活（建立 ZDO，队友可见）→ 兜底定时销毁。
        /// </summary>
        private void FireShot()
        {
            if (_caster == null) return;   // 悬空面②（同 Update 首行；再挡一次防同帧内施法者被销毁）
            GameObject prefab = ZNetScene.instance != null ? ZNetScene.instance.GetPrefab(_profile.PrefabName) : null;
            if (prefab == null)
            {
                WarnOnce("prefab-" + _profile.PrefabName, "原版 prefab 取件失败（逐发重试中）：" + _profile.PrefabName);
                return;
            }

            // ① 生成点 = 施法者上方 15m + 半径 30m 圆盘内的均匀随机点（sqrt 保证面积均匀，不扎堆圆心）
            Vector3 basePosition = _caster.transform.position + Vector3.up * _profile.SpawnHeightMeters;
            float radius = _profile.SpawnRadiusMeters;
            Vector3 scatter = Vector3.zero;
            if (radius > 0f)
            {
                float r = radius * Mathf.Sqrt(UnityEngine.Random.value);
                float theta = UnityEngine.Random.value * Mathf.PI * 2f;
                scatter = new Vector3(Mathf.Cos(theta) * r, 0f, Mathf.Sin(theta) * r);
            }
            Vector3 origin = basePosition + scatter;

            // ② 初速方向：生成点 → 目标点，长度恒 15（Core 纯函数，Y 分量随几何走，不加抬升）
            var from = new DdVec3(origin.x, origin.y, origin.z);
            var to = new DdVec3(_aimCenter.x, _aimCenter.y, _aimCenter.z);
            var fallback = new DdVec3(_fallbackForward.x, 0f, _fallbackForward.z);
            DdVec3 velocity = FrozenKingSkillRules.SpikeLaunchVelocity(from, to, fallback);
            // 原版 ±3° 精度抖动（SpawnAbility.m_projectileAccuracy = 3）：锥内面积均匀取点，
            // 只改方向不改初速大小（Core 纯函数，随机数由宿主给两枚 [0,1) 抽样）。
            velocity = FrozenKingSkillRules.SpikeApplySpread(velocity, FrozenKingSkillRules.SpikeAccuracyDegrees,
                UnityEngine.Random.value, UnityEngine.Random.value);
            Vector3 shotVelocity = new Vector3(velocity.X, velocity.Y, velocity.Z);
            if (shotVelocity.sqrMagnitude <= 1e-6f) shotVelocity = _fallbackForward * _profile.SpeedMetersPerSecond;
            Quaternion rot = Quaternion.LookRotation(shotVelocity);

            GameObject staging = new GameObject("dd_frozenking_spike_staging");
            staging.SetActive(false);   // 非激活暂存：Instantiate 出来的实例 Awake 不跑，字段可安全写
            try
            {
                GameObject go = UnityEngine.Object.Instantiate(prefab, staging.transform);
                if (go == null)
                {
                    WarnOnce("instantiate-null", "Instantiate 返回 null，发射中止：" + _profile.PrefabName);
                    _shotsFired = _profile.ShotCount;
                    return;
                }
                go.transform.position = origin;
                go.transform.rotation = rot;

                Projectile proj = go.GetComponent<Projectile>();
                if (proj == null)
                {
                    WarnOnce("no-projectile", "prefab 缺 Projectile 组件：" + _profile.PrefabName);
                    _shotsFired = _profile.ShotCount;
                    return;
                }

                // ★防守性剥离：取证该 prefab 的 `m_spawnOnHit` 本来就是 null（无孵化链），但资产一旦被改成
                // 「命中孵化」就是玩家按一发就往脚边刷怪 —— 与 S06 酸液同一处命门，同样在 Setup 之前剥干净。
                // **为什么必须在 Setup 之前**（照 QueenSpitRuntime 同条注释的反编译依据）：`Projectile.Setup` 会读
                // `m_spawnOnHit != null && m_onlySpawnedProjectilesDealDamage` ⇒ `m_damage.Modify(0f)`
                // （`Projectile.cs:438`）；先剥再注入，才是「纯伤害弹」。
                proj.m_spawnOnHit = null;

                HitData hit = BuildHitData(proj);
                // hitNoise = -1 ⇒ 保留 prefab 自带噪声（取证 hitNoise = 12）；weapon/ammo = null（非物品投射）。
                // owner 必传施法者：原版友军筛选靠 owner 判定敌我，owner=null 会跳过筛选 ⇒ 可能误伤自己/队友。
                proj.Setup(_caster, shotVelocity, -1f, hit, null, null);

                // 本体不改 prefab 的 aoe(5) / stayTTL(1) / rayRadius(1)：那是原版手感，
                // 兜底销毁已按 ttl8 + 2s 覆盖（FrozenKingSkillRules.SpikeBackupLifetimeSeconds）。
                go.transform.SetParent(null, true);

                ZNetDestroyUtil.ScheduleDestroyTree(go, FrozenKingSkillRules.SpikeBackupLifetimeSeconds);
            }
            catch (Exception e)
            {
                // 熔断：Instantiate/Setup 任一步抛异常时不再每 0.05s 重试（20 发逐发重试会把日志打爆）。
                if (DouluoPlugin.Log != null)
                    DouluoPlugin.Log.LogWarning("[FrozenKingSpike] 发射异常，本发熔断并停止后续连发：" + e.Message);
                _shotsFired = _profile.ShotCount;
            }
            finally
            {
                ZNetDestroyUtil.SafeDestroyZNetTree(staging);
            }
        }

        /// <summary>
        /// 组装注入用 <see cref="HitData"/>（与 <see cref="DdQueenSpit"/> 同口径）。
        /// <b>关键</b>：<c>m_skillRaiseAmount = 0f</c> —— 原版 <c>Projectile.Setup</c> 会把它抄进
        /// <c>m_raiseSkillAmount</c>，命中帧据此 <c>RaiseSkill(skill, 0)</c>；不置 0 就会白涨原版元素魔法等级。
        /// <b>手感回填</b>：<c>Setup</c> 用 HitData 整组覆盖 blockable/dodgeable/pushForce/backstabBonus，
        /// 不回填就被 HitData 默认值抹平 ⇒ 取 prefab 实例的原版真值。
        /// </summary>
        private HitData BuildHitData(Projectile proj)
        {
            var hit = new HitData();
            hit.m_damage = _shotDamage;
            hit.m_blockable = proj.m_blockable;
            hit.m_dodgeable = proj.m_dodgeable;
            hit.m_pushForce = proj.m_attackForce;
            hit.m_backstabBonus = proj.m_backstabBonus;
            hit.m_hitType = HitData.HitType.PlayerHit;
            hit.m_skill = Skills.SkillType.ElementalMagic;
            hit.m_skillRaiseAmount = 0f;
            hit.SetAttacker(_caster);
            // 手感漂移诊断（`WarnFeelDrift` 那一套）：**本波不做**。理由是它只在「档里存了一份手感快照」
            // 时才有意义（S06 酸液档存了 force/blockable/dodgeable/backstab 四值）；冰刺雨的档里不存手感值，
            // 一律现取 prefab 实例真值，没有「快照 vs 实测」可对——加了就是空对空告警。
            return hit;
        }

        /// <summary>
        /// 发射时刻算伤害（m17 起与其余五份载体**共用一份内核** <see cref="VanillaCarrierDoseRules"/>：
        /// 遍历 → 累加 → 摊分 → 按块等比还原 → 失败文案全在 Core，本宿主只剩「按档传参」这一层）。
        /// 本载体的差异面只剩参数：发数取档内 <c>ShotCount</c>（<c>NormalizeSpikeProfile</c> 钳 1..25）、
        /// 平衡倍率 <see cref="FrozenKingSkillRules.SpikeTotalPlanMultiplier"/>（= 1）、次序 DivideThenMultiply。
        /// </summary>
        private static bool TryBuildShotDamage(SoulState soul, SkillPrimitivePlan plan, int shotCount,
            out HitData.DamageTypes damage, out float planTotal)
        {
            float perShot;   // 冰刺雨不消费单发值（日志在 Spawn 里按档重算），只作为内核出参接收
            return DdVanillaCarrierDamage.TryBuildDose(
                soul, plan, shotCount, FrozenKingSkillRules.SpikeShotCount,
                FrozenKingSkillRules.SpikeTotalPlanMultiplier, false, VanillaCarrierDoseNaming.PerShot,
                WarnOnce, out damage, out planTotal, out perShot);
        }

        private static void WarnOnce(string key, string message)
        {
            if (!s_warned.Add(key)) return;
            if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[FrozenKingSpike] " + message);
        }
    }
}
