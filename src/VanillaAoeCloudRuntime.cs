using System;
using System.Collections.Generic;
using UnityEngine;

namespace DouluoDalu
{
    /// <summary>
    /// m14「S03 邪骨恶灵真身剩余技能原版对齐」运行时（片 3）：S03 真身**右键「毒雾」**从 mod 持续区域
    /// （程序化绿球 + 每 tick 全量载荷）换成**原版毒云载体直放** —— 直接把原版 `bonemass_aoe` 实例化，
    /// 半径/寿命/每跳间隔/毒绿视觉全部归原版 <see cref="Aoe"/> 自己，武魂伤害走「HitData 注入」而不是自造领域。
    /// 参数与六条契约全文见 <see cref="VanillaAoeCloudRules"/>。
    ///
    /// <para>
    /// <b>与 m11/m12（投射物载体）的结构差异（都是本载体的固有事实，禁为「统一」抹平）</b>：
    /// ① <b>没有驱动组件</b>：投射物需要逐发调度（连发间隔/散布/兜底销毁）才有一个 MonoBehaviour；
    ///   毒云是「一次性放下、原版自走」—— `Aoe` 自己进 `IMonoUpdater.Instances` 按 `m_hitInterval` 跳，
    ///   故本类是**纯静态入口**（零 MonoBehaviour、零 Update、零状态）。
    /// ② <b>伤害是「每跳一份」而不是「每发一份」</b>：`Aoe.Setup` 只写一次 `m_damage`，之后**每一跳**都拿这份
    ///   原样结算（`Aoe.OnHit` 里 `hitData.m_damage = GetDamage()`）。所以注入值 = 每跳伤害
    ///   （`VanillaAoeCloudRules.PerTickDamage` = 计划总量 × 8 ÷ 15），**不是**整场总量 —— 写错就会变成 15 倍伤害。
    ///   倍率 8 的来源：旧毒域 8 份；`m_skill=None`（与 S05 新星统一）不乘原版技能因子 ⇒ 无技能税、无需补偿，
    ///   即「保旧毒域总输出，dot 未复刻」。**m17 起这条链（遍历/累加/摊分/按块还原/失败文案）已收敛到
    ///   <see cref="VanillaCarrierDoseRules"/> 内核单源**（六载体共用，本类是其中一棒），下面的描述是语义与参数口径，
    ///   不再有第二份实现。
    /// ③ <b>不注册任何委托</b>：`Aoe` 自身无 `m_onHit` 通路，本类也不向实例注册回调 ⇒ 不存在 m11 那种
    ///   「驱动先销毁、投射物仍回调」的悬空面；唯一悬空面是施法者先死，而毒云是**放置型**（原版也不跟人），
    ///   故不判活、照常跳完（与原版行为一致）。
    /// </para>
    ///
    /// <para>
    /// <b>联机口径</b>：实例化后**保留根 ZNetView**（`Aoe.CustomFixedUpdate` 首行判 `IsOwner`；
    /// 根 ZNetView 建 ZDO ⇒ 原版同步链把毒云复制给同步距离内的队友，零新增 RPC）。生成走
    /// `ZNetScene.GetPrefab` + 非激活暂存实例化（激活前写字段安全，照 m11/m12 范式），销毁以**原版 ttl 自毁**
    /// （`ZNetScene.instance.Destroy`）为主，兜底 `ZNetDestroyUtil.ScheduleDestroyTree`（ttl+1s），
    /// 禁裸 `UnityEngine.Object.Destroy`。
    /// </para>
    ///
    /// <para>
    /// <b>存档残留防线（m14 微补 F1，与 §8.5 措辞对齐）</b>：激活前把实例 `ZNetView.m_persistent` 翻 false
    /// （`ZNetView.Awake:92` 会把它拷进新建 ZDO）。**不能写 `zdo.Persistent`**——staging 非激活时 ZDO 尚未创建，
    /// `nv.IsValid()` 恒 false，那种写法是死代码（本波修的就是这个）。
    /// </para>
    ///
    /// <para>
    /// <b>失败诚实</b>：取件失败（prefab 改名/移除）、缺 <c>Aoe</c> 组件、计划无伤害块、每跳伤害 ≤ 0
    /// ——全部 <see cref="WarnOnce"/> 告警并如实返回 false（不抛异常、不静默放出一片 0 伤害的假毒云）。
    /// </para>
    /// </summary>
    public static class VanillaAoeCloudRuntime
    {
        /// <summary>已告警过的失败点（只吵一次，防同一故障反复刷屏）。</summary>
        private static readonly HashSet<string> s_warned = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>手感漂移诊断是否已跑过（首检即止：漂移是 prefab 级事实）。</summary>
        private static bool s_feelDriftChecked;

        /// <summary>
        /// 在 <paramref name="center"/>（调用方已贴地）放一片原版毒云。返回 false = 前置失败（已诚实告警）。
        /// 伤害在**施放时刻**算好并写进 HitData 的 `m_damage`（此后每跳原样结算，不吃真身乘区）。
        /// </summary>
        public static bool Spawn(Player caster, SoulState soul, SkillPrimitivePlan plan, Vector3 center, VanillaAoeCloudProfile profile)
        {
            if (caster == null || soul == null || plan == null)
            {
                WarnOnce("spawn-null", "caster/soul/plan 缺一，原版毒云未生成");
                return false;
            }
            if (!profile.Enabled || string.IsNullOrEmpty(profile.PrefabName))
            {
                WarnOnce("profile-disabled", "毒云档未启用（Enabled/PrefabName 非法），原版毒云未生成");
                return false;
            }
            if (ZNetScene.instance == null)
            {
                WarnOnce("no-znet-scene", "ZNetScene 不可用，原版毒云未生成");
                return false;
            }
            GameObject prefab = ZNetScene.instance.GetPrefab(profile.PrefabName);
            if (prefab == null)
            {
                WarnOnce("prefab-" + profile.PrefabName,
                    "原版 prefab 取件失败（资源改名/移除？）：" + profile.PrefabName + " —— 本次毒云未生成");
                return false;
            }

            HitData.DamageTypes damage;
            float planTotal;
            if (!TryBuildTickDamage(soul, plan, out damage, out planTotal)) return false;

            GameObject staging = new GameObject("dd_aoe_cloud_staging");
            staging.SetActive(false);   // 非激活暂存：Instantiate 出来的实例 Awake 不跑，字段可安全写
            try
            {
                GameObject go = UnityEngine.Object.Instantiate(prefab, center, Quaternion.identity, staging.transform);
                if (go == null)
                {
                    WarnOnce("instantiate-null", "Instantiate 返回 null，原版毒云未生成：" + profile.PrefabName);
                    return false;
                }
                go.transform.position = center;

                Aoe aoe = go.GetComponent<Aoe>();
                if (aoe == null)
                {
                    // 暂存父节点在 finally 里销毁即回收实例（零泄漏）；载体级故障不重试
                    WarnOnce("no-aoe", "prefab 缺 Aoe 组件（载体被换型？）：" + profile.PrefabName);
                    return false;
                }

                // 契约⑥：不涨原版技能级（m_skill=None 本就不涨；m_canRaiseSkill=false 保留作双保险，
                // Aoe 侧等价物；Projectile 侧靠 HitData.m_skillRaiseAmount=0）。同时确认注入前提仍然成立。
                aoe.m_canRaiseSkill = false;
                if (!aoe.m_useAttackSettings)
                {
                    // 取证是 1；若原版改成 0，Setup 就不再吃注入（会变成 0 伤害哑云）⇒ 显式翻回来并告警。
                    aoe.m_useAttackSettings = true;
                    WarnOnce("drift-useattacksettings",
                        "prefab 手感漂移：m_useAttackSettings=false（取证快照 true），已按注入需要翻回 true");
                }

                // 契约①b（m14 微补 F2）：**只打敌人** —— 旧 mod 毒域是 enemy-only，而原版 `Aoe` 的
                // `m_hitFriendly`/`m_hitProps` 默认都是 true（Aoe.cs:113/119）⇒ 直放会把**自己召的骷髅/软泥**
                // （tamed）、其它 tamed 友军与玩家建筑一起毒成筛子（行为回归）。
                // `m_hitFriendly=false` 对应 `Aoe.ShouldHit:490`（非敌人直接跳过）；
                // `m_hitProps=false` 同时裁掉 `Aoe.Awake:217` 的 rayMask 里的场景层与 `OnHit:686` 的道具分支。
                // 只填实例字段（不改 prefab），且**必须在激活前写**（rayMask 在 Awake 里一次性构筑）。
                aoe.m_hitFriendly = false;
                aoe.m_hitProps = false;

                // 存档残留防线（m14 微补 F1）：毒云 ttl 15s，若 prefab 的 ZNetView.m_persistent 为真，
                // ZDO 会在存档窗口内落盘成残留云。
                // **必须写 m_persistent 而不是 zdo.Persistent**：staging 非激活 ⇒ Awake 未跑、ZDO 尚未创建，
                // `nv.IsValid()` 恒 false（旧写法是死代码）；`ZNetView.Awake:92` 会把 m_persistent 拷进新建 ZDO
                // ⇒ 只能在激活前改字段（m13 SummonUnitRuntime 与本条同源范式，BoneWallRuntime 同口径）。
                var nv = go.GetComponent<ZNetView>();
                if (nv != null && nv.m_persistent)
                {
                    nv.m_persistent = false;
                    if (DouluoPlugin.Log != null)
                    {
                        DouluoPlugin.Log.LogInfo("[VanillaAoeCloud] prefab 的 ZNetView.m_persistent=true（取证未见），"
                            + "实例翻 false 防存档残留云");
                    }
                }

                HitData hit = BuildHitData(aoe, damage, caster);
                // hitNoise 传 -1（保持 prefab 自带 0）；velocity/item/ammo 与本载体无关（Aoe.Setup 不消费 velocity/hitNoise）。
                aoe.Setup(caster, Vector3.zero, -1f, hit, null, null);

                // 脱离非激活暂存 = 激活：ZNetView.Awake 当场建 ZDO（队友可见），Aoe.OnEnable 进 IMonoUpdater 开始跳。
                go.transform.SetParent(null, true);

                // 开场演出（武器 sharedFx.start）：爆发音画一次性直放，自带 3s 安全销毁。
                SkillSystem.SpawnVfxScaled(VanillaAoeCloudRules.StartFxPrefab, center, 1f, VanillaAoeCloudRules.MechanicKey);

                // 兜底销毁：原版 ttl 15s 自毁为主，这一步只兜「自毁没跑」的残余（重复销毁幂等）。
                ZNetDestroyUtil.ScheduleDestroyTree(go, VanillaAoeCloudRules.BackupLifetimeSeconds);

                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogInfo("[VanillaAoeCloud] 放云 prefab=" + profile.PrefabName
                        + " plan=" + plan.SkillId
                        + " planTotal=" + planTotal.ToString("0.##")
                        + " x" + profile.TotalPlanMultiplier.ToString("0.#") + "=" + (planTotal * profile.TotalPlanMultiplier).ToString("0.##")
                        + " perTick=" + VanillaAoeCloudRules.PerTickDamage(planTotal, VanillaAoeCloudRules.TickCount).ToString("0.###")
                        + " ticks=" + VanillaAoeCloudRules.TickCount
                        + " r=" + profile.RadiusMeters.ToString("0.#")
                        + " ttl=" + profile.TtlSeconds.ToString("0.#")
                        + " dmg=" + damage.GetTooltipString().Replace("\n", " "));
                }
                return true;
            }
            catch (Exception e)
            {
                // 禁静默：任何一步抛异常都要留痕（Gate b 双棘轮）
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[VanillaAoeCloud] 放云异常，本次毒云未生成：" + e.Message);
                return false;
            }
            finally
            {
                // 暂存父节点绝不泄漏（子物体已脱离，销毁父节点不会带走已激活的实例）
                ZNetDestroyUtil.SafeDestroyZNetTree(staging);
            }
        }

        /// <summary>
        /// 组装注入用 <see cref="HitData"/>。**关键**：`m_damage` 是**每跳**伤害（见类注释②）；
        /// 手感四值从 prefab 实例回填（`Aoe.Setup` 在 `m_useAttackSettings` 下整组覆盖
        /// `m_damage/m_blockable/m_dodgeable/m_attackForce/m_backstabBonus/…`，不回填就被 HitData 默认值抹平）。
        /// `m_skill = None` 与 S05 新星（VanillaNovaRuntime）统一口径（m14 合并裁决，禁同范式两处各写）：
        /// 不乘原版 `GetRandomSkillFactor`、不涨级 ⇒ 无技能税（倍率 8 保旧 8 份，见 Rules 契约①）；
        /// 实例 `m_canRaiseSkill=false` 保留作双保险（契约⑥）。
        /// `m_hitType = PlayerHit` 只是 HitData 的结构字段（原版 `Aoe.OnHit:719` 会用
        /// `m_hitTypeOverride` 或「attacker 是 Player/否则 EnemyHit」重算并覆盖它）⇒ **Aoe 侧不消费本值**，
        /// 声明它只为与 m11/m12 的 HitData 形态一致。
        /// </summary>
        private static HitData BuildHitData(Aoe aoe, HitData.DamageTypes damage, Player caster)
        {
            var hit = new HitData();
            hit.m_damage = damage;
            hit.m_blockable = aoe.m_blockable;
            hit.m_dodgeable = aoe.m_dodgeable;
            hit.m_pushForce = aoe.m_attackForce;
            hit.m_backstabBonus = aoe.m_backstabBonus;
            hit.m_hitType = HitData.HitType.PlayerHit;
            hit.m_skill = Skills.SkillType.None;   // 与 S05 新星统一：不乘原版技能因子、不涨级（无技能税）
            hit.m_skillRaiseAmount = 0f;   // 与 m11/m12 同语义（Aoe 侧真正生效的是 m_canRaiseSkill=false）
            hit.SetAttacker(caster);
            WarnFeelDrift(aoe);
            return hit;
        }

        /// <summary>
        /// 手感值漂移诊断（只告警、不改行为）：Core 的手感/几何常量是取证快照，若原版改了则行为仍按 prefab 真值走，
        /// 但日志会指出「取证快照过期」。**m_useTriggers / m_hitCharacters 必须一起查**（m14 微补 F9）：
        /// 它们是「伤害通路是否存在」的开关（`m_useTriggers=true` 会把距离判定换成碰撞触发；
        /// `m_hitCharacters=false` 让云永不命中生物）——任一漂移都会把云变成**静默哑云**，
        /// 这类故障现场看不出，只能靠这条告警。首检即止（prefab 级事实）。
        /// </summary>
        private static void WarnFeelDrift(Aoe aoe)
        {
            if (aoe == null || s_feelDriftChecked) return;
            s_feelDriftChecked = true;
            if (aoe.m_blockable != VanillaAoeCloudRules.VanillaBlockable)
                WarnOnce("drift-blockable", "prefab 手感漂移：m_blockable=" + aoe.m_blockable + "（取证快照 false）");
            if (aoe.m_dodgeable != VanillaAoeCloudRules.VanillaDodgeable)
                WarnOnce("drift-dodgeable", "prefab 手感漂移：m_dodgeable=" + aoe.m_dodgeable + "（取证快照 true）");
            if (!Mathf.Approximately(aoe.m_attackForce, VanillaAoeCloudRules.VanillaAttackForce))
                WarnOnce("drift-force", "prefab 手感漂移：m_attackForce=" + aoe.m_attackForce + "（取证快照 0=无推力）");
            if (!Mathf.Approximately(aoe.m_backstabBonus, VanillaAoeCloudRules.VanillaBackstabBonus))
                WarnOnce("drift-backstab", "prefab 手感漂移：m_backstabBonus=" + aoe.m_backstabBonus + "（取证快照 4）");
            if (!Mathf.Approximately(aoe.m_radius, VanillaAoeCloudRules.RadiusMeters))
                WarnOnce("drift-radius", "prefab 手感漂移：m_radius=" + aoe.m_radius + "（取证快照 9）");
            if (!Mathf.Approximately(aoe.m_ttl, VanillaAoeCloudRules.TtlSeconds))
                WarnOnce("drift-ttl", "prefab 手感漂移：m_ttl=" + aoe.m_ttl + "（取证快照 15）");
            if (!Mathf.Approximately(aoe.m_hitInterval, VanillaAoeCloudRules.HitIntervalSeconds))
                WarnOnce("drift-interval", "prefab 手感漂移：m_hitInterval=" + aoe.m_hitInterval + "（取证快照 1）");
            // 伤害通路开关（F9）：这两个漂移会让云静默不出伤，必须单独喊
            if (aoe.m_useTriggers != VanillaAoeCloudRules.VanillaUseTriggers)
                WarnOnce("drift-usetriggers", "prefab 伤害通路漂移：m_useTriggers=" + aoe.m_useTriggers
                    + "（取证快照 false=距离判定；true 会换成碰撞触发，云可能完全不 tick 伤害）");
            if (aoe.m_hitCharacters != VanillaAoeCloudRules.VanillaHitCharacters)
                WarnOnce("drift-hitcharacters", "prefab 伤害通路漂移：m_hitCharacters=false（取证快照 true；"
                    + "false = 云永不命中生物 ⇒ 哑云）");
        }

        /// <summary>
        /// 施放时刻算伤害（m17 起与其余五份载体**共用一份内核** <see cref="VanillaCarrierDoseRules"/>）：
        /// 借用计划每个 <c>damage</c> 块算满伤害、求和得计划总量、摊成**每跳**、按块等比还原、失败文案，
        /// 全在 Core。本载体差异面只剩参数：跳数取档内派生常量 <see cref="VanillaAoeCloudRules.TickCount"/>
        /// （15，不改形参）、倍率 <see cref="VanillaAoeCloudRules.TotalPlanMultiplier"/>（= 8，旧实现是函数内乘）、
        /// 次序 DivideThenMultiply、命名用「每跳」。
        /// <para>
        /// 只消费 <c>damage</c> 块（借用行的 dot 块在原版毒云上没有载体，原版 statusEffect 为空，见契约④）——
        /// 这个过滤随其余属性链一起搬到胶水 <see cref="DdVanillaCarrierDamage"/> 单源，宿主不再各写一份。
        /// </para>
        /// </summary>
        private static bool TryBuildTickDamage(SoulState soul, SkillPrimitivePlan plan, out HitData.DamageTypes damage, out float planTotal)
        {
            float perTick;   // 毒云不消费每跳值（只有 Spread 日志按档重算），只作为内核出参接收
            return DdVanillaCarrierDamage.TryBuildDose(
                soul, plan, VanillaAoeCloudRules.TickCount, VanillaAoeCloudRules.TickCount,
                VanillaAoeCloudRules.TotalPlanMultiplier, false, VanillaCarrierDoseNaming.PerTick,
                WarnOnce, out damage, out planTotal, out perTick);
        }

        private static void WarnOnce(string key, string message)
        {
            if (!s_warned.Add(key)) return;
            if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[VanillaAoeCloud] " + message);
        }
    }
}
