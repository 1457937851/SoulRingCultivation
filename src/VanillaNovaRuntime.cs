using System;
using System.Collections.Generic;
using UnityEngine;

namespace DouluoDalu
{
    /// <summary>
    /// m14「原版载体直放」第三棒（范式 A 的 Aoe 变体）：S05 亚格鲁斯槽 1「火焰新星」。
    ///
    /// <para>
    /// <b>它做什么</b>：实例化原版 <c>aoe_nova</c>（原版 GoblinKing 新星武器的 <c>spawnTrig</c> 载体），
    /// 把「每秒 1 跳 / 10 秒 / 半径 10m」的落点判定、跳伤节拍、TTL 自毁**全部交给原版 <see cref="Aoe"/>**；
    /// 武魂伤害走 <c>Aoe.Setup(..., hitData, ...)</c> 注入（只填实例字段，不改原版资产）。
    /// 契约全文见 <see cref="VanillaNovaRules"/> 文件头（翻 <c>useAttackSettings</c> / 跳伤摊分 /
    /// 根 ZNetView 禁剥 / 蓝点光保真 / 友军伤害关闭 / 落点身前 4.51m）。
    /// </para>
    ///
    /// <para>
    /// <b>与 m11 光束 / m12 根刺的差别</b>：
    /// <list type="bullet">
    /// <item>载体是**落地型持续伤害**（<see cref="Aoe"/>），不是飞行投射物 ⇒ 没有连发循环、没有
    ///   「发射时刻算一次总量 ÷ 发数」的连发配平，改成一个静态入口 + 一次跳伤摊分（<c>计划总量 ÷ 跳数</c>）；</item>
    /// <item>生命周期**由原版 Aoe 自管**（<c>m_ttl</c> 到期自毁），<c>ScheduleDestroyTree</c> 只是 ttl+1s 兜底；</item>
    /// <item>命中在**后续多帧**逐跳发生（不是「发射后一枪」）⇒ <c>SkillHitScope</c> 早已退出，与 m11 同款
    ///   「借用行不得声明 <c>suppress_vanilla_ms</c>」纪律照旧（数据锁在 <c>VanillaNovaRulesTests</c>）。</item>
    /// </list>
    /// </para>
    ///
    /// <para>
    /// <b>伤害注入链（与 <c>SkillPayloadExecutor.ExecuteDamage</c> 同口径）</b>：
    /// 借用计划的效果块逐个解析系数（<see cref="SkillPayloadScaleRules.ComputePayloadCoeff"/>，交付倍率恒 1 ——
    /// 机制位不吃真身乘区）→ <see cref="CombatDamageApplier.ComputeSkillDamage"/>（多段组成按各自 payloadIndex 切段）
    /// → 求和得**计划总量** → <c>× TotalPlanMultiplier ÷ 跳数</c> 得**单跳** → 按比例还原每个伤害块（保类型组成）
    /// → 落进 <see cref="HitData"/>，由原版 Aoe 每跳把这份 HitData 抄进实例后再逐目标 <c>Character.Damage</c>。
    /// 借用行的 <c>dot</c> payload **不消费**（原版 Aoe 自己每跳一次，再挂 mod DoT 就是双写）。
    /// <b>m17 起这条链已收敛到 <see cref="VanillaCarrierDoseRules"/> 内核单源</b>（六载体共用），且本载体是唯一走
    /// <c>multiplyBeforeDivide = true</c>（先乘后除）的一份；上面这段描述的是语义与参数口径，不再有第二份实现。
    /// </para>
    ///
    /// <para>
    /// <b>失败诚实</b>：取件失败 / 缺 <see cref="Aoe"/> 组件 / 计划无伤害块 / 总量 ≤ 0 / 单跳 ≤ 0
    /// ——全部 <see cref="WarnOnce"/> 告警并如实返回 false（不抛异常、不静默生成一片 0 伤害的假火场）。
    /// </para>
    /// </summary>
    public static class DdVanillaNova
    {
        /// <summary>已告警过的失败点（只吵一次：反复施放失败时不刷屏）。</summary>
        private static readonly HashSet<string> s_warned = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>
        /// 火场中心（落点）解算单源：原版 <c>Attack</c> 的 Area 分支在
        /// <c>attackOrigin + up*m_attackHeight + forward*m_attackRange</c> 生成载体（反编译 <c>Attack.cs:1053</c>），
        /// 本方法照抄同一公式。朝向取施法者**水平**朝向（真身玩家的 <c>forward</c> 带俯仰，直接乘会把落点
        /// 顶进地面/天花；原版 Boss 的 forward 近似水平，拍平后与原版落点一致）。
        /// 拍平/退化回落/归一**不在这里再写一份**：单源 <see cref="DdHorizontalAim.Flatten"/>（m10 起既有，
        /// 吐息口部朝向也用它），本方法只做「拍平朝向 × 档内两个偏移量」的组装。
        /// 分派层（屏震取中心点）与 <see cref="Spawn"/> 共用本方法，禁两处各算一遍。
        /// </summary>
        public static Vector3 CenterFor(Player caster, VanillaNovaProfile profile)
        {
            if (caster == null) return Vector3.zero;
            Vector3 fwd = DdHorizontalAim.Flatten(caster.transform.forward, caster.transform.forward);
            return caster.transform.position + Vector3.up * profile.HeightMeters + fwd * profile.ForwardOffsetMeters;
        }

        /// <summary>
        /// 施放一次原版火焰新星。返回 false = 前置失败（已诚实告警），调用方据此按失败上报、不静默算作命中。
        /// 伤害与落点在**此刻**定下（施放时刻算伤害）；后续 10 跳共用同一份单跳数值，不逐跳重取属性
        /// （防同一次施放内账本/属性漂移导致总量不等值）。
        /// </summary>
        public static bool Spawn(Player caster, SoulState soul, SkillPrimitivePlan plan, Vector3 center, VanillaNovaProfile profile)
        {
            if (caster == null || soul == null || plan == null)
            {
                WarnOnce("spawn-null", "caster/soul/plan 缺一，原版火焰新星未生成");
                return false;
            }
            if (!profile.Enabled || string.IsNullOrEmpty(profile.PrefabName))
            {
                WarnOnce("profile-disabled", "新星档未启用（Enabled/PrefabName 非法），原版火焰新星未生成");
                return false;
            }

            GameObject prefab = VanillaAssetLookup.Resolve(profile.PrefabName);
            if (prefab == null)
            {
                // VanillaAssetLookup 已经告警过名字；这里补一句「本发降级」的语义
                WarnOnce("prefab-" + profile.PrefabName, "原版 prefab 取件失败（资源改名/移除？）：" + profile.PrefabName + " —— 本次施放降级为无火场");
                return false;
            }

            int ticks = VanillaNovaRules.TickCountFor(profile.TtlSeconds, profile.HitIntervalSeconds);
            HitData.DamageTypes tickDamage;
            float planTotal;
            float perTick;
            if (!TryBuildTickDamage(soul, plan, ticks, profile.TotalPlanMultiplier, out tickDamage, out planTotal, out perTick)) return false;

            GameObject staging = new GameObject("dd_nova_staging");
            staging.SetActive(false);   // 非激活暂存：Instantiate 出来的实例 Awake 不跑，实例字段可安全写
            try
            {
                GameObject go = UnityEngine.Object.Instantiate(prefab, staging.transform);
                if (go == null)
                {
                    WarnOnce("instantiate-null", "Instantiate 返回 null，新星未生成：" + profile.PrefabName);
                    return false;
                }

                Aoe aoe = go.GetComponent<Aoe>();
                if (aoe == null)
                {
                    WarnOnce("no-aoe", "prefab 缺 Aoe 组件：" + profile.PrefabName);
                    return false;
                }

                // 实例字段必须在**激活前**写（照 m11 改点光的先例）：
                // ① useAttackSettings 翻 1 —— 否则 Aoe.Setup 不会把注入的 HitData 抄进实例（永远 fire=100）；
                // ② 友军/自己/Owner 三连 —— 联机安全（见 VanillaNovaRules 文件头）。
                aoe.m_useAttackSettings = VanillaNovaRules.UseAttackSettings;
                aoe.m_hitFriendly = VanillaNovaRules.HitFriendly;
                aoe.m_hitEnemy = VanillaNovaRules.HitEnemy;
                aoe.m_hitOwner = VanillaNovaRules.HitOwner;

                // ③ 跳数语义实例钉住（m14 端内回归 FAIL2 收敛项）：
                //    伤害摊分的前提是「站满 = TickCountFor(ttl, hitInterval) 跳」，而原版 <see cref="Aoe"/> 的真实跳数
                //    完全由**它自己的实例字段**决定（`CustomFixedUpdate` 用 m_ttl 倒计时、m_hitInterval 节拍，
                //    ttl 归零时若 m_hitAfterTtl 再补一跳；Awake 还会在 m_ttlMax>0 时把 m_ttl 随机化）。
                //    不钉住 = 「算分按档内常量、出招按 prefab 资产」——资产一漂，总伤静默变，属单源断环。
                //    四个值全取 Core 档（禁本地字面量），只写实例字段，prefab 一字不动。
                aoe.m_ttl = profile.TtlSeconds;
                aoe.m_ttlMax = 0f;                 // 关掉 Awake 的 Random.Range(ttl, ttlMax)（跳数不随机）
                aoe.m_hitInterval = profile.HitIntervalSeconds;
                aoe.m_hitAfterTtl = VanillaNovaRules.HitAfterTtl;

                go.transform.position = center;

                // 脱离非激活暂存 = 激活（ZNetView.Awake 当场建 ZDO ⇒ 队友也能看到火场；
                // Aoe.OnEnable 把自己注册进跳伤驱动）。根网络面**绝不能剥**：剥了队友端收不到这个 ZDO。
                go.transform.SetParent(null, true);

                // 注入：owner 必传施法者（`Aoe.ShouldHit` 的阵营/友军判据与 `OnHit` 的 `hitData.SetAttacker(m_owner)`
                // 都从 `m_owner` 取，见反编译 `Aoe.cs:467-506` / `:709`）。
                // 第 3 参 hitNoise 传 -1：**`Aoe.Setup` 根本不消费它**（那是 `Projectile.Setup` 的语义，别照抄注释），
                // 传 -1 只为与 m11/m12 同形、避免误以为这里在「覆写噪声」。
                // weapon/ammo = null：非物品投射（Aoe 只在 item 非空时读品质/世界等级）。
                aoe.Setup(caster, caster.transform.forward, -1f, BuildHitData(profile, tickDamage), null, null);

                // 兜底销毁：ttl(10s) + 1s；原版 m_ttl 到期自毁为主（Aoe.CustomFixedUpdate 尾部 Destroy），
                // 这一步只兜「自毁没跑」的残余。
                ZNetDestroyUtil.ScheduleDestroyTree(go, VanillaNovaRules.BackupLifetimeSeconds);
            }
            catch (Exception e)
            {
                // 异常必须如实进日志（Gate b 禁静默 catch）。已激活的实例仍由原版 ttl 自毁兜住。
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[VanillaNova] 生成异常，本次施放降级：" + e.Message);
                return false;
            }
            finally
            {
                // 暂存父节点绝不泄漏（子物件已脱离，销毁父节点不会带走已激活的实例）
                ZNetDestroyUtil.SafeDestroyZNetTree(staging);
            }

            // 演出（范式 C）：原版新星视觉 + 原版吼声，都在火场中心。演出失败不影响伤害/生命周期。
            PlayPresentation(center);

            if (DouluoPlugin.Log != null)
            {
                DouluoPlugin.Log.LogInfo("[VanillaNova] 施放 prefab=" + profile.PrefabName
                    + " plan=" + plan.SkillId
                    + " planTotal=" + planTotal.ToString("0.##")
                    + " x" + profile.TotalPlanMultiplier.ToString("0.#") + " ticks=" + ticks
                    + " perTick=" + perTick.ToString("0.###")
                    + " radius=" + profile.RadiusMeters.ToString("0.#")
                    + " ttl=" + profile.TtlSeconds.ToString("0.#") + "s"
                    + " hitInterval=" + profile.HitIntervalSeconds.ToString("0.#") + "s"
                    + " hitAfterTtl=" + (VanillaNovaRules.HitAfterTtl ? "on" : "off")
                    + " center=" + center.x.ToString("0.0") + "," + center.y.ToString("0.0") + "," + center.z.ToString("0.0"));
            }
            return true;
        }

        /// <summary>
        /// 组装注入用 <see cref="HitData"/>（逐字段对齐 <c>SkillPayloadExecutor.ExecuteDamage</c> 的收尾段 +
        /// m11 光束的同款纪律）。两处刻意口径 + 一处刻意不写：
        /// <list type="bullet">
        /// <item><c>m_skill = Skills.SkillType.None</c>：<see cref="Aoe"/> 在 <c>OnHit</c> 里对玩家 Owner 会乘
        ///   <c>GetRandomSkillFactor(m_skill)</c> 并在 <c>m_canRaiseSkill</c> 为真时 <c>RaiseSkill(m_skill)</c>
        ///   （反编译 <c>Aoe.cs:598-601 / :746-750</c>）——置 None 既不让随机技能因子二次放大已算好的计划伤害，
        ///   也不涨原版元素魔法等级（等价于 m11 光束把 <c>m_skillRaiseAmount</c> 置 0 的纪律；Aoe 没有 raise-amount 通道，
        ///   所以守卫只能是 m_skill 本身）。</item>
        /// <item>手感（可格挡/可闪避/推力/背刺）取自 Core 档的**取证常量**，不读 prefab 字段：本载体的
        ///   <c>Setup</c> 是整组覆盖，读 prefab 再回填等于多一层可能漂移的间接。</item>
        /// <item><b>刻意不写 <c>m_hitType</c> / <c>SetAttacker</c></b>：`Aoe.OnHit` 每个命中目标都会**重建**一份
        ///   HitData 并用 <c>m_owner</c> 自己填 <c>m_hitType</c>（`:712` 按 attacker 是玩家判 PlayerHit）与
        ///   <c>SetAttacker(m_owner)</c>（`:709`）——注入这两个字段**没有任何消费方**（`m_hitData` 只在
        ///   chain 生成时被复用，而 `aoe_nova` 的 `m_chainObj` 为空）。写了会让人误以为它在生效（死赋值）。</item>
        /// </list>
        /// </summary>
        private static HitData BuildHitData(VanillaNovaProfile profile, HitData.DamageTypes tickDamage)
        {
            var hit = new HitData();
            hit.m_damage = tickDamage;
            hit.m_blockable = profile.Blockable;
            hit.m_dodgeable = profile.Dodgeable;
            hit.m_pushForce = profile.AttackForce;
            hit.m_backstabBonus = profile.BackstabBonus;
            hit.m_skill = Skills.SkillType.None;   // 不乘原版技能因子、不涨原版等级（见方法注释）
            return hit;
        }

        /// <summary>
        /// 演出：原版新星视觉（<c>fx_goblinking_nova</c>）+ 原版吼声（<c>fx_goblinking_vo_nova</c>，纯音频）。
        /// 两者都经 <see cref="DdVanillaFxClone"/> 走「staging → 剥离联网/限时/震屏 → 定位 → 激活」，
        /// 存活 <see cref="VanillaNovaRules.PresentFxLifetimeSeconds"/> 后统一回收。
        /// **点光保真蓝色，本方法刻意零染色代码**（尘取证裁决：原版新星就是蓝紫，别调火橙）。
        /// </summary>
        private static void PlayPresentation(Vector3 center)
        {
            DdVanillaFxClone.SpawnAt(VanillaNovaRules.FxPrefab, center, Quaternion.identity, VanillaNovaRules.PresentFxLifetimeSeconds);
            DdVanillaFxClone.SpawnAt(VanillaNovaRules.VoicePrefab, center, Quaternion.identity, VanillaNovaRules.PresentFxLifetimeSeconds);
        }

        /// <summary>
        /// 施放时刻算伤害（m17 起与其余五份载体**共用一份内核** <see cref="VanillaCarrierDoseRules"/>）：
        /// 借用计划每个 <c>damage</c> 块算满伤害、求和得计划总量、摊成**单跳**、按块等比还原、失败文案，
        /// 全在 Core。本载体差异面只剩参数：跳数取形参 <paramref name="ticks"/>（档内派生）、
        /// 回落跳数取 <see cref="VanillaNovaRules.TickCountFor"/>(ttl, interval)、倍率 <paramref name="totalPlanMultiplier"/>、
        /// **次序 MultiplyThenDivide**（全仓唯一：旧实现是 <c>effective = 总量 × 倍率</c> 后 <c>PerTickDamage</c> 除，
        /// 与其余五份「先除后乘」位级不同，见内核 <c>multiplyBeforeDivide</c>）、命名用「单跳」。
        /// <para>
        /// 合成 <see cref="LearnedSkill"/> 与 <c>SkillPrimitiveRunner.Execute</c> 内部「无 skill 时按计划合成」同构
        /// （同一行借用计划）⇒ 年份乘区 / 元素口径与旧路径逐项一致，总量口径才真的「等值」。
        /// </para>
        /// </summary>
        private static bool TryBuildTickDamage(SoulState soul, SkillPrimitivePlan plan, int ticks,
            float totalPlanMultiplier, out HitData.DamageTypes damage, out float planTotal, out float perTick)
        {
            return DdVanillaCarrierDamage.TryBuildDose(
                soul, plan, ticks, VanillaNovaRules.TickCountFor(VanillaNovaRules.TtlSeconds, VanillaNovaRules.HitIntervalSeconds),
                totalPlanMultiplier, true, VanillaCarrierDoseNaming.SingleTick,
                WarnOnce, out damage, out planTotal, out perTick);
        }

        private static void WarnOnce(string key, string message)
        {
            if (!s_warned.Add(key)) return;
            if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[VanillaNova] " + message);
        }
    }
}
