using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace DouluoDalu
{
    public sealed class DdDeathSettled : MonoBehaviour
    {
        public bool Settled;
    }

    public static class CombatStats
    {
        public static int DeathSettlementCount;
        public static string LastDeathVictim = "";
    }

    // 1. 攻击者端 Character.Damage：First 门禁（SkillHitScope 放行/拦截平砍）→ Normal 增伤/暴击/易伤 → Postfix 全 55 武魂命中反馈
    [HarmonyPatch(typeof(Character), "Damage")]
    public static class PatchCombatDamageGate
    {
        [HarmonyPriority(Priority.First)]
        static bool Prefix(Character __instance, HitData hit)
        {
            try
            {
                if (SkillHitScope.IsActive) return true;
                if (Time.time >= SkillHitScope.SuppressVanillaDamageUntil) return true;
                var attacker = hit != null ? hit.GetAttacker() : null;
                var player = attacker as Player;
                if (player == null || player != Player.m_localPlayer) return true;
                if (__instance == null || __instance is Player) return true;
                return false;
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Combat] Damage gate failed: " + e.Message);
                return true;
            }
        }
    }

    [HarmonyPatch(typeof(Character), "Damage")]
    public static class PatchCombatAttackScale
    {
        [HarmonyPriority(Priority.Normal)]
        static void Prefix(Character __instance, HitData hit, bool __runOriginal)
        {
            if (!__runOriginal || hit == null) return;
            try
            {
                var attacker = hit.GetAttacker();
                if (attacker != null && !(attacker is Player))
                {
                    var info = attacker.GetComponent<DdMonsterInfo>();
                    // M1-b（B4）：年份 gate 扩为「有年份 **或** 有质量倍率」——召唤体走年份墓碑（Year=0）
                    // 但带自己的质量通道（QualityMult）；普通怪 QualityMult 恒 1 ⇒ 逐位旧行为。
                    if (info != null && (info.Year > 0 || info.QualityMult != 1f))
                    {
                        ScaleHit(hit, info.DmgMult * info.QualityMult);
                        // 群系精英伤害倍率（F-06 + F-19：有下一地区的 7 群系 = 1；DeepNorth/Ocean/未知走 cfg 保底；仅带年份的精英）
                        if (info.Year > 0 && info.Elite) ScaleHit(hit, MonsterYear.EliteDmgMult(info.Elite, info.BiomeKey));
                        float total = hit.m_damage.GetTotalDamage();
                        if (total > 0f && !string.IsNullOrEmpty(info.AffixCsv))
                        {
                            // 词缀战斗行为统一读实时 AffixCsv（不塞 RefreshCache，dd_affix 设完即生效）。
                            // keen 敏锐：怪物暴击 15% × 1.5。掷骰在 host（攻击者端）完成、烘进 HitData 载荷，零同步。
                            string affixCsv = info.AffixCsv;
                            float critMul = MonsterAffixCombatRules.CritMultiplier(affixCsv, UnityEngine.Random.value);
                            if (critMul > 1f)
                            {
                                ScaleHit(hit, critMul);
                                total = hit.m_damage.GetTotalDamage();
                            }
                            var d = hit.m_damage;
                            if (affixCsv.Contains("flame")) d.m_fire += total * 0.15f;
                            if (affixCsv.Contains("frost")) d.m_frost += total * 0.15f;
                            // thunder：雷电伤害加成 15% → 20%（ShockLightningBonusPct 单源，仅 thunder 命中读）
                            if (affixCsv.Contains("thunder")) d.m_lightning += total * (MonsterAffixCombatRules.ShockLightningBonusPct(affixCsv) / 100f);
                            if (affixCsv.Contains("poison")) d.m_poison += total * 0.15f;
                            hit.m_damage = d;

                            // 状态/感电是「对玩家施加」性质：只对玩家受害者生效（怪物互殴只吃伤害加成）。
                            if (__instance is Player)
                            {
                                // thunder 感电（方案 A）：踉跄倍率 ×1.5 —— 必须带 m_staggerMultiplier > 0 门，
                                // 否则 ComputeStaggerMultiplier 会把「本无踉跄」的攻击凭空乘出 1.5（同 :153-155 玩家侧范式）。
                                float shockMul = MonsterAffixCombatRules.ShockStaggerMultiplier(affixCsv);
                                if (shockMul > 1f && hit.m_staggerMultiplier > 0f)
                                {
                                    hit.m_staggerMultiplier = CombatPipeline.ComputeStaggerMultiplier(
                                        hit.m_staggerMultiplier, MonsterAffixCombatRules.ShockStaggerBonusPct);
                                }
                                // poison/flame/frost：各自独立判断，命中的每种元素各挂一次原版 SE（Poison/Burning/Frost）。
                                // 不用 Affix.ElementOf（只返回首个命中元素）⇒ 同时带 flame+frost 的怪两种状态都能挂上。
                                // thunder 无原版持久的雷电状态，走上面硬直+雷伤，不在此处挂 SE。
                                // 已知边界：攻击端（host）施加，玩家闪避/弹反的减免结算在受害者端，闪避/弹反时状态仍会被挂上。
                                if (affixCsv.Contains("poison")) CombatDamageApplier.ApplyElementStatus(__instance, "poison");
                                if (affixCsv.Contains("flame")) CombatDamageApplier.ApplyElementStatus(__instance, "fire");
                                if (affixCsv.Contains("frost")) CombatDamageApplier.ApplyElementStatus(__instance, "frost");
                            }

                            // leech 吸血：在暴击与元素添头都写完**之后**按最终伤害结算（含暴击/元素，攻击者端近似、
                            // 不含受害者防御减免；怪物 owner=host，本端 SetHealth 即权威，零 RPC/零新 ZDO 键）。
                            float leechHeal = MonsterAffixCombatRules.LifestealHeal(affixCsv, hit.GetTotalDamage(), attacker.GetMaxHealth());
                            if (leechHeal > 0f && !attacker.IsDead())
                            {
                                attacker.SetHealth(Mathf.Min(attacker.GetMaxHealth(), attacker.GetHealth() + leechHeal));
                            }
                        }
                    }
                    return;
                }

                if (attacker is Player && attacker == Player.m_localPlayer)
                {
                    // 反伤内部跳伤不得消耗下一次攻击加成、触发背击/二次暴击或重复放大
                    if (PassiveRuntime.IsProcessingReflect) return;
                    var attackerPlayer = attacker as Player;
                    var soulAtk = SoulState.Local ?? SoulState.Ensure(attackerPlayer);
                    if (soulAtk == null) return;

                    // P2 波 · 片 2 · P2-1：出伤即解除隐形态（T2）——任何一次伤害结算都算「攻击暴露位置」；
                    // 挥空不进本补丁（与 attack_speed_pct 核销同口径），隐形保留。
                    SkillConcealRuntime.OnOutgoingAttack(attackerPlayer, soulAtk);

                    bool hitEnemy = __instance != null && !(__instance is Player);
                    BackstabRollBonus backstab = default(BackstabRollBonus);
                    if (hitEnemy)
                    {
                        PassiveRuntime.NotifyCombatActivity(soulAtk, Time.time);
                        backstab = PassiveRuntime.EvaluateAndApplyBackstab(attackerPlayer, soulAtk, __instance, hit);
                        // P2-4：强制背刺是一次性状态——本次出伤已消费，不论判定是否成立都不留到下一发。
                        SkillBackstabRuntime.ConsumeOnHit(soulAtk);
                    }

                    // F2（附体增伤条件化）：附体生效 ∧ 手持非徒手武器 ⇒ 攻击乘区**跳过** `form:beast:dmg`
                    // （换回空手立即恢复）。账本条目仍在（属性面板/HUD 加值照旧显示），只影响本乘区读取；
                    // 其它维度（Hp/Armor/Stamina…）与别的伤害来源（魂骨/词缀/技能 buff）一律不动。
                    // **全仓唯一判定点**：兽形真值（BeastForm.Active）+ 徒手真值（IsWieldingNonUnarmedWeapon）
                    // 只在这里取，别处禁再造一份（源码锁 BeastFormDamageConditionTests）。
                    bool excludeFormDmg = BeastFormRules.ShouldExcludeFormDamage(
                        BeastForm.Active, IsWieldingNonUnarmedWeapon(attackerPlayer));
                    float consumedNext;
                    float mul = CombatPipeline.EvaluatePlayerAttackMultiplier(
                        soulAtk.Ledger, soulAtk.DamageBonusPct, isSuppressed: false, Time.time, out consumedNext,
                        excludeSourcePrefix: excludeFormDmg ? BeastFormRules.SourcePrefix : null);
                    if (backstab.Triggered && backstab.DamagePct != 0f)
                    {
                        mul *= Mathf.Max(0.1f, 1f + backstab.DamagePct / 100f);
                    }
                    ScaleHit(hit, mul);

                    // P0-3（元素转换，尘 2026-12-08 拍板全做）：把武器伤害的一部分**从原类型搬到目标元素**（净增 0）。
                    //
                    // 位置（命门）：放在总伤乘区之后、**一切按类型选择的处理之前**（下面四段 Bone*Flat 元素放大+定值追加、
                    // 以及后面的破甲只打物理四类）。理由：转换 = 改了武器的伤害类型分布，之后所有「按类型算」的环节
                    // 都应该把搬过去的那份当成新元素（敌方的冰抗/火抗、魂骨的元素追加、破甲不作用冰伤……）；
                    // 若放到后面，就会出现「先把冰伤加成乘在原火伤上、再把冰伤搬出去」这类双重标准。
                    // 总伤不变 ⇒ 与总伤乘区的先后顺序数值上等价，放这里只为可读。
                    //
                    // 两道门（禁内联，全部走 ElementConvertRules）：
                    //   ① `SkillHitScope.IsActive` ⇒ 技能自身伤害**不转**（技能伤害的成分由技能组成决定）；
                    //   ② 账本没配转换 / 只配一半（缺 type）/ type 越界 ⇒ 不转（见 TryResolveElementConversion）。
                    // 取强不叠：多条转换只取百分比最大的一组（两条 30% 不是 60%，否则 100% 上限会被叠穿）。
                    // 次数型（`attack_charges=N`）：本发已吃转换，算完再核销 —— 与 damage_pct / attack_speed_pct 同口径。
                    float convertPct;
                    ElementConvertElement convertElement;
                    if (soulAtk.Ledger.TryResolveElementConversion(Time.time, out convertPct, out convertElement)
                        && ElementConvertRules.ShouldConvert(SkillHitScope.IsActive, convertPct, convertElement))
                    {
                        ApplyElementConversion(hit, convertPct, convertElement);
                        // 两个 stat 同步扣次（TriggerOf 把两条都挂在 OutgoingAttack 维）：
                        // 只扣 pct 会留下一枚孤立的 type 条目（HUD 还挂着「转冰」但已不生效）。
                        SkillChargeRules.TryConsumeFor(soulAtk.Ledger, StatusStat.DamageConvertPct,
                            SkillChargeTrigger.OutgoingAttack, Time.time);
                        SkillChargeRules.TryConsumeFor(soulAtk.Ledger, StatusStat.DamageConvertType,
                            SkillChargeTrigger.OutgoingAttack, Time.time);
                    }

                    // 魂骨元素词条（烈焰/寒霜/雷霆/剧毒）＝百分比放大 + 定值追加两者都要（2026-12-29 尘拍板）：
                    // 已有该元素伤害时 = 原值 ×(1+v/100) + v；原本没有该元素伤害时 = 0 + v（仍吃到定值）。
                    // v = BoneSpecial.Value(def, year)（0 年 6，5 万年封顶 12）；百分比部分上限 +200%（Mathf.Min(2f, …) 沿用旧口径）。
                    // Q7（2026-12-31 尘拍板：彻底止血）：W10 辅助档（霜球/唤灵）的命中本身零伤害（原版 m_damages 全 0、
                    // mod 不注伤害），不得再被魂骨元素定值从 0 拖出伤害——否则带元素魂骨的玩家用霜球杖，
                    // 只命中自己/友方的 AOE 仍会自伤。双条件缺一不可：
                    //   ① 辅助档单源 SoulWeaponRules.IsStaffSupportTier（禁另写一份判据）；
                    //   ② 本发在魂骨追加之前的总伤已 <= 0（防误伤：玩家持其它常规武器平砍有非零伤害 ⇒ 魂骨定值照常生效）。
                    bool skipBoneFlatForSupportStaff = SoulWeaponRules.IsStaffSupportTier(soulAtk.SoulId, SoulModels.EffectiveTier(soulAtk))
                        && hit.m_damage.GetTotalDamage() <= 0f;
                    if (!skipBoneFlatForSupportStaff)
                    {
                        if (soulAtk.BoneFireFlat > 0f)
                        {
                            hit.m_damage.m_fire *= 1f + Mathf.Min(2f, soulAtk.BoneFireFlat / 100f);
                            hit.m_damage.m_fire += soulAtk.BoneFireFlat;
                        }
                        if (soulAtk.BoneFrostFlat > 0f)
                        {
                            hit.m_damage.m_frost *= 1f + Mathf.Min(2f, soulAtk.BoneFrostFlat / 100f);
                            hit.m_damage.m_frost += soulAtk.BoneFrostFlat;
                        }
                        if (soulAtk.BoneLightningFlat > 0f)
                        {
                            hit.m_damage.m_lightning *= 1f + Mathf.Min(2f, soulAtk.BoneLightningFlat / 100f);
                            hit.m_damage.m_lightning += soulAtk.BoneLightningFlat;
                        }
                        if (soulAtk.BonePoisonFlat > 0f)
                        {
                            hit.m_damage.m_poison *= 1f + Mathf.Min(2f, soulAtk.BonePoisonFlat / 100f);
                            hit.m_damage.m_poison += soulAtk.BonePoisonFlat;
                        }
                    }

                    float critMul = DdBuffs.RollCritMultiplier(soulAtk, backstab.CritChancePct, backstab.CritDamagePct);
                    if (critMul > 1f) ScaleHit(hit, critMul);

                    float staggerPct = soulAtk.Ledger.GetStat(StatusStat.StaggerPct, Time.time) + backstab.StaggerPct;
                    if (staggerPct != 0f && hit.m_staggerMultiplier > 0f)
                    {
                        hit.m_staggerMultiplier = CombatPipeline.ComputeStaggerMultiplier(hit.m_staggerMultiplier, staggerPct);
                    }

                    float knockbackPct = soulAtk.Ledger.GetStat(StatusStat.KnockbackPct, Time.time) + backstab.KnockbackPct;
                    if (knockbackPct != 0f && hit.m_pushForce > 0f)
                    {
                        hit.m_pushForce = CombatPipeline.ComputeKnockbackForce(hit.m_pushForce, knockbackPct);
                    }

                    // M2（P0-4 / B5 无甲转易伤）：目标易伤 + 破甲。**取强不叠的唯一裁决点**在此（禁 1.4×1.3 连乘）。
                    // 有甲世界（Game.m_worldLevel > 0）破甲由受击 owner 端削 ac 结算（UsesArmorPath 单源），这里恒 0；
                    // 无甲世界（默认世界，原版根本不调 ApplyArmor）破甲按易伤结算，且只作用于物理四类。
                    float vuln = DdEnemyDebuffs.VulnerabilityOf(__instance);
                    float armorBreak = ArmorBreakRules.UsesArmorPath(Game.m_worldLevel)
                        ? 0f
                        : DdEnemyDebuffs.ArmorBreakOf(__instance);
                    float physVuln = ArmorBreakRules.EffectiveVulnPct(vuln, armorBreak);
                    // 两段作用于不相交分量集合；brk==0 时两乘数相同、每分量只乘一次 ⇒ 与拆前逐位等价。
                    ScaleHitRest(hit, ArmorBreakRules.ComponentMultiplier(vuln));
                    ScaleHitPhysical(hit, ArmorBreakRules.ComponentMultiplier(physVuln));

                    // P2 小机制片 B ②：**开关期处决窗口**（斩马型）——`toggle` 与 `finisher_window` 同时启用的定义，
                    // 窗口只在**开关态**期间生效（开关关/魂力尽/死亡/换魂/退世界 ⇒ 自动停，零额外清场代码）。
                    // 作用面 = 本地玩家的**非技能伤害**（技能载荷有自己的 P2-3 执行链：`SkillHitScope` 内不重复判，
                    // 否则同一发斩击会被判两次、且与 P2-3 的免疫口径分叉）。
                    // 判据/倍率/致伤额全部转调 Core（`SkillToggleFinisherRules` → `SkillFinisherRules` 单源），
                    // 本处只喂三样宿主事实：目标血量、原版硬直布尔、Boss/精英/玩家免疫三布尔。
                    if (hitEnemy && !SkillHitScope.IsActive && !__instance.IsDead()
                        && SkillTargetSnapshot.IsHostileEnemy(attackerPlayer, __instance))
                    {
                        SkillToggleFinisherHit finisher = SkillToggleFinisherRules.EvaluateForOwner(
                            attackerPlayer.GetInstanceID(), Time.time,
                            __instance.GetHealth(), __instance.GetMaxHealth(), __instance.IsStaggering());
                        if (finisher.Active)
                        {
                            float finisherTotal = hit.GetTotalDamage();
                            if (finisherTotal > 0f)
                            {
                                if (finisher.Factor != 1f) ScaleHit(hit, finisher.Factor);
                                finisherTotal = hit.GetTotalDamage();
                                // 免疫口径单源（与 P2-3 逐字同一条）：技能走 `SkillPayloadExecutor.IsEliteTarget`，
                                // 这里回读同一个 `CaptureTargetTags`（禁另写一份 ReadElite）。
                                bool immune = SkillFinisherRules.IsExecuteImmune(
                                    __instance.IsBoss(),
                                    (__instance.GetComponent<DdMonsterInfo>() != null && __instance.GetComponent<DdMonsterInfo>().Elite),
                                    __instance is Player);
                                float lethal = finisher.Execute && !immune
                                    ? SkillFinisherRules.LethalDamage(__instance.GetHealth(), SkillFinisherRules.LethalDamageFactor)
                                    : 0f;
                                if (lethal > 0f && finisherTotal > 0f)
                                {
                                    // 致死额替掉本发伤害（仍走原版伤害链，保住掉落/击杀归属/经验）；不可挡/不可闪。
                                    ScaleHit(hit, lethal / finisherTotal);
                                    hit.m_blockable = false;
                                    hit.m_dodgeable = false;
                                }
                            }
                        }
                    }

                    // M5（P0-7）：attack_speed_pct 的次数核销 = 本次**伤害结算事件**（增伤结算完之后）。
                    // 与 next_attack_pct / damage_pct 同口径：挥空不进本补丁 ⇒ 不扣次；
                    // 最后一次用尽即条目移除，必须重同步动画速度（否则攻速停在最后一发的值上）。
                    if (SkillChargeRules.TryConsumeFor(soulAtk.Ledger, StatusStat.AttackSpeedPct,
                            SkillChargeTrigger.OutgoingAttack, Time.time))
                    {
                        StatusRuntimeAdapter.SyncAnimatorSpeed(attackerPlayer, soulAtk);
                    }

                    // 缺口清账波 3：`attack_stamina_cost_pct` 的次数核销 = 本次**伤害结算事件**。
                    // 与既有出伤维 stat **同处同口径、不加特殊门**（一次伤害结算扣 1 次：AoE 一刀 3 敌扣 3 次，
                    // 技能伤害也扣次——这是出伤维的统一约定）。
                    // 与折扣读点（`PatchPassiveUseStamina`）分家的理由：折扣在**任何**体力支出上都生效
                    //（奔跑/跳跃/翻滚/格挡/技能），但「接下来 N 次攻击」的次数只能由攻击消耗；
                    // 因此“折扣泄漏到奔跑上、不扣次”是登记边界（比 `stamina_cost_pct` 的「泄漏且扣次」严格更轻）。
                    // 位置：放在伤害全部结算完之后（与 attack_speed_pct 同段），保证“本发已吃到折扣”才扣次。
                    SkillChargeRules.TryConsumeFor(soulAtk.Ledger, StatusStat.AttackStaminaCostPct,
                        SkillChargeTrigger.OutgoingAttack, Time.time);
                }
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Combat] Attack scale failed: " + e.Message);
            }
        }

        static void Postfix(Character __instance, HitData hit, bool __runOriginal)
        {
            if (!__runOriginal || hit == null) return;
            try
            {
                if (__instance == null || __instance is Player || __instance.IsDead()) return;
                var player = hit.GetAttacker() as Player;
                if (player == null || player != Player.m_localPlayer) return;
                if (PassiveRuntime.IsProcessingReflect) return;

                float totalDmg = hit.GetTotalDamage();
                if (totalDmg <= 0f) return;

                var soul = SoulState.Ensure(player);
                PassiveRuntime.NotifyCombatActivity(soul, Time.time);

                // 有效命中后全 55 个当前武魂通用触发命中契合度与吸血
                if (soul.IsAwakened)
                {
                    soul.AddMastery(DouluoPlugin.CfgMasteryHit.Value);
                }

                // 被动单源化（记债①）：被动吸血只走账本（下方 DdBuffs.Get 全来源合成），旧镜像门控恒为 0 已删
                float totalLifesteal = soul.BoneLifesteal
                    + DdBuffs.Get(soul, StatusStat.LifestealPct) / 100f;
                if (totalLifesteal > 0f)
                {
                    float heal = totalDmg * totalLifesteal;
                    player.SetHealth(Mathf.Min(player.GetMaxHealth(), player.GetHealth() + heal));
                }

                // 批 3 · S2 · P1-10：伤害转护盾（`apply_buff:stat=life_shield_pct` 的**唯一消费点**）。
                // 位置：吸血行**旁边**（同口同源 —— 都是「本地玩家造成一次有效伤害」的结算尾），语义不同：
                //   吸血 = SetHealth 回血；本段 = 按比例把本次伤害挂成**护盾池**（`ApplyShield`，不与生命互相替代）。
                // 口径：
                //   ① 转换量单源 `CombatPipeline.ComputeLifeShield`（≤0/NaN ⇒ 0，调用方短路不建 0 量条目）；
                //   ② 存续取该 stat 条目的剩余时长（`StatusLedger.TryMaxExpiresAtForStat`），取不到回落单源常量
                //      `SkillEntityParamKeys.DefaultShieldDurationSeconds`（10s）；
                //   ③ 同源 `Refresh` = 取大不累加（重击不会把盾滚成无限）；
                //   ④ **不传 `shield_max_cap`**（B2 降级裁决：转换盾恒吃 archetype 帽 `CurrentCaps`）——
                //      源码锁：本文件不得出现「盾上限覆盖百分比」的取值表达式（计数 0）。
                // 联机：本补丁只处理「攻击者 = 本地玩家」的命中 ⇒ 转换/挂盾全在施法者本机账本，与吸血同源自洽。
                float lifeShieldPct = DdBuffs.Get(soul, StatusStat.LifeShieldPct);
                if (lifeShieldPct > 0f)
                {
                    float shieldAmount = CombatPipeline.ComputeLifeShield(totalDmg, lifeShieldPct);
                    if (shieldAmount > 0f)
                    {
                        float nowShield = Time.time;
                        float shieldUntil;
                        float shieldSeconds = soul.Ledger.TryMaxExpiresAtForStat(StatusStat.LifeShieldPct, nowShield, out shieldUntil)
                            ? Mathf.Max(0.5f, shieldUntil - nowShield)
                            : SkillEntityParamKeys.DefaultShieldDurationSeconds;
                        DdBuffs.ApplyShield(soul, player, "dd:lifeshield", "伤害转盾", shieldAmount, shieldSeconds,
                            ShieldRefreshMode.Refresh);
                    }
                }

                PassiveRuntime.TriggerOnHit(player, soul, __instance, hit, totalDmg);

                if (SkillSystem.ClawsActive)
                {
                    ItemDrop.ItemData cur = player.GetCurrentWeapon();
                    if (cur == null) SkillSystem.SpawnVfx("fx_backstab", __instance.transform.position + Vector3.up * 1.1f);
                }
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Combat] Hit feedback failed: " + e.Message);
            }
        }

        // F2（附体增伤条件化）：当前手持的是不是「非徒手武器」。
        // 判据 = **引用比较**：`player.GetCurrentWeapon()` 与原版徒手件 `player.m_unarmedWeapon.m_itemData`
        // 是同一实例 ⇒ 空手（拳/爪）；是别的实例 ⇒ 手持武器/工具。
        // 依据（端内取证，见 `SkillSystem.IsHoldingSoulboundHandItem` 的注释）：GetCurrentWeapon() 在空手时会
        // **回落** m_unarmedWeapon；爪击不换实例（ApplyClawShared 只替换 m_itemData.m_shared）⇒ 爪态仍判空手。
        // 已知窄边：上工作台/床/游泳/吃东西时原版把手持搬进 m_hidden*Item、此处读不到手持件 ⇒ 落空手；
        // 但这三种状态都出不了刀（工作台/床无攻击、游泳不能攻击），误判无实际后果。
        private static bool IsWieldingNonUnarmedWeapon(Player player)
        {
            if (player == null) return false;
            ItemDrop.ItemData current = player.GetCurrentWeapon();
            if (current == null) return false;
            ItemDrop.ItemData unarmed = player.m_unarmedWeapon != null ? player.m_unarmedWeapon.m_itemData : null;
            return !ReferenceEquals(current, unarmed);
        }

        /// <summary>
        /// P0-3（元素转换）的**唯一宿主适配点**：`HitData.HitDataDamage` ⇄ <see cref="AttackDamageComponents"/> 的
        /// 11 字段对拷，算术全部在 Core（<see cref="ElementConvertRules.Convert"/>），本方法不算任何公式。
        /// 字段名一一对应（`m_damage` ↔ `Generic`），与既有 <see cref="ScaleHit"/> 的 11 字段表同源。
        /// </summary>
        internal static void ApplyElementConversion(HitData hit, float pct, ElementConvertElement element)
        {
            if (hit == null) return;
            var d = hit.m_damage;
            var components = new AttackDamageComponents
            {
                Generic = d.m_damage,
                Blunt = d.m_blunt,
                Slash = d.m_slash,
                Pierce = d.m_pierce,
                Chop = d.m_chop,
                Pickaxe = d.m_pickaxe,
                Fire = d.m_fire,
                Frost = d.m_frost,
                Lightning = d.m_lightning,
                Poison = d.m_poison,
                Spirit = d.m_spirit
            };
            if (ElementConvertRules.Convert(ref components, pct, element) <= 0f) return;
            d.m_damage = components.Generic;
            d.m_blunt = components.Blunt;
            d.m_slash = components.Slash;
            d.m_pierce = components.Pierce;
            d.m_chop = components.Chop;
            d.m_pickaxe = components.Pickaxe;
            d.m_fire = components.Fire;
            d.m_frost = components.Frost;
            d.m_lightning = components.Lightning;
            d.m_poison = components.Poison;
            d.m_spirit = components.Spirit;
            hit.m_damage = d;
        }

        internal static void ScaleHit(HitData hit, float m)
        {
            if (hit == null || m < 0f || Mathf.Approximately(m, 1f)) return;
            var d = hit.m_damage;
            d.m_damage *= m;
            d.m_blunt *= m;
            d.m_slash *= m;
            d.m_pierce *= m;
            d.m_chop *= m;
            d.m_pickaxe *= m;
            d.m_fire *= m;
            d.m_frost *= m;
            d.m_lightning *= m;
            d.m_poison *= m;
            d.m_spirit *= m;
            hit.m_damage = d;
        }

        /// <summary>
        /// 物理四类分量乘区（M2 / P0-4 无甲转易伤专用）：`blunt` / `slash` / `pierce` / `chop`。
        /// 与 <see cref="ScaleHitRest"/> **分量不相交**（两者并集 = <see cref="ScaleHit"/> 的全部 11 个字段），
        /// 因此「两段各乘一次」与「一次 <see cref="ScaleHit"/>」在乘数相同时逐位等价。
        /// 口径理由：破甲 = 破甲胄/劈甲，只让物理打击吃到破口；`vuln` 才是全类型乘区（规格 §2.3-4c）。
        /// </summary>
        internal static void ScaleHitPhysical(HitData hit, float m)
        {
            if (hit == null || m < 0f || Mathf.Approximately(m, 1f)) return;
            var d = hit.m_damage;
            d.m_blunt *= m;
            d.m_slash *= m;
            d.m_pierce *= m;
            d.m_chop *= m;
            hit.m_damage = d;
        }

        /// <summary>
        /// 物理四类之外的其余分量乘区（与 <see cref="ScaleHitPhysical"/> 分量不相交）：
        /// 无类型 `damage` / `pickaxe` / `fire` / `frost` / `lightning` / `poison` / `spirit`。
        /// 破甲转易伤**不**作用于此（元素/毒/精神不该因破甲变高）。
        /// </summary>
        internal static void ScaleHitRest(HitData hit, float m)
        {
            if (hit == null || m < 0f || Mathf.Approximately(m, 1f)) return;
            var d = hit.m_damage;
            d.m_damage *= m;
            d.m_pickaxe *= m;
            d.m_fire *= m;
            d.m_frost *= m;
            d.m_lightning *= m;
            d.m_poison *= m;
            d.m_spirit *= m;
            hit.m_damage = d;
        }
    }

    /// <summary>
    /// 本地玩家防御档案（`PlayerDefenseProfile`）的唯一构造处：
    /// 受击补丁 `PatchCombatVictimDefense` 与只读探针 `dd_resistcap` 共用，保证口径不漂移。
    /// 抗性上限按武魂流派取 60%（常规）或 70%（W11~W13 / W18），唯一出处是 `ArchetypeRules.ResistCapPct`。
    /// </summary>
    internal static class CombatDefenseProfiles
    {
        public static PlayerDefenseProfile BuildLocalPlayerDefenseProfile(Player player, SoulState soul)
        {
            SoulState s = soul ?? (player != null ? SoulState.Ensure(player) : null);
            float baseResCap = DouluoPlugin.CfgResCap != null ? DouluoPlugin.CfgResCap.Value : 60f;
            float resCap = BalanceClampRules.ResistCapPct(ArchetypeRules.ResistCapPct(s != null ? s.SoulId : null, baseResCap));
            // 被动单源化（记债①）：被动抗性只走账本（消费端 CombatPipeline 逐维叠加 DdBuffs.Get），
            // 本档案只汇总魂环词缀 Res* 与魂骨 BoneResAll；旧 (v2 ? 0f : Passive*) 门控恒为 0，已随镜像字段删除。
            return new PlayerDefenseProfile
            {
                ResBluntPct = s != null ? s.ResBlunt : 0f,
                ResSlashPct = s != null ? s.ResSlash : 0f,
                ResPiercePct = s != null ? s.ResPierce : 0f,
                ResChopPct = s != null ? s.ResChop : 0f,
                ResFirePct = s != null ? s.ResFire : 0f,
                ResFrostPct = s != null ? s.ResFrost : 0f,
                ResLightningPct = s != null ? s.ResLightning : 0f,
                ResPoisonPct = s != null ? s.ResPoison : 0f,
                PassiveOrBoneResAllPct = s != null ? s.BoneResAll : 0f,
                ResistCapPct = resCap
            };
        }
    }

    // 2. 受害者 Owner 端 Character.RPC_Damage：格挡必弹反消费与反击（全清分支）→ 固定减伤 → 8 系抗性（含全抗同层相加）→ 真身减伤 → 铁壁格挡值减伤
    [HarmonyPatch(typeof(Character), "RPC_Damage")]
    public static class PatchCombatVictimDefense
    {
        [HarmonyPriority(Priority.Normal)]
        static bool Prefix(Character __instance, long sender, HitData hit)
        {
            try
            {
                var player = __instance as Player;
                if (player == null || player != Player.m_localPlayer) return true;
                if (!player.IsOwner()) return true;
                if (hit == null || player.IsDead() || player.IsDodgeInvincible() || player.InGodMode() || player.IsTeleporting()) return true;
                if (TraversalRuntime.IsTravelInvulnerable(player))
                {
                    hit.m_damage = new HitData.DamageTypes();
                    return false;
                }

                var soul = SoulState.Ensure(player);
                // 单5（技能名实对齐波 §1.6-3）：反伤独立钩子，挂在受击被动管线**之外**、防御减伤写回之前，
                // 只依赖账本 ReflectPct（buff/真身）+ on_hit_taken 被动 damage_pct 合计。
                // 先调反射再调被动管线：被动条目缺失/未触发/概率未过以及被动管线自身异常，都不影响反伤结算。
                PassiveRuntime.TriggerReflectOnHitTaken(player, soul, hit);
                PassiveRuntime.TriggerOnHitTaken(player, soul, hit);

                // 防御档案唯一构造处：受击补丁与 dd_resistcap 探针共用，避免两处口径漂移
                PlayerDefenseProfile profile = CombatDefenseProfiles.BuildLocalPlayerDefenseProfile(player, soul);

                var d = hit.m_damage;
                var packet = new IncomingDamagePacket
                {
                    Generic = d.m_damage,
                    Blunt = d.m_blunt,
                    Slash = d.m_slash,
                    Pierce = d.m_pierce,
                    Chop = d.m_chop,
                    Pickaxe = d.m_pickaxe,
                    Fire = d.m_fire,
                    Frost = d.m_frost,
                    Lightning = d.m_lightning,
                    Poison = d.m_poison,
                    Spirit = d.m_spirit
                };

                bool parried;
                // C 波 · S3 · C8（闪身步）：先读「这一层会不会真被核销」，**真正的核销发生在下一行调用内部**。
                // 为什么要提前读：管道返回时条目可能已被用尽而移除（Charges 归零即 RemoveAt），
                // 事后就分不清「这次免了」与「本来就没层」。时钟只读一次，与管道同一个 now。
                float defenseNow = Time.time;
                bool willNegate = soul.Ledger != null
                    && soul.Ledger.HasActiveCharge(StatusStat.HitImmune, defenseNow);
                // 片 B6-b（乙案）：`counterDmg` 位改 discard —— 反击伤害已由受击投送接管（账本不写 CounterAttack），
                // 管道仍产出它（Core 纯函数签名不动，CombatPipelineTests 直测它），只是本宿主不再消费。
                var mitigated = CombatPipeline.ApplyDefenseMitigationBeforeShield(
                    packet, soul.Ledger, profile, player.IsBlocking(), defenseNow, out parried, out _);

                if (parried)
                {
                    var attacker = hit.GetAttacker();
                    if (attacker != null && !(attacker is Player))
                    {
                        try { attacker.Stagger((attacker.transform.position - player.transform.position).normalized); }
                        catch (Exception se) { DouluoPlugin.Log.LogWarning("[Combat] Parry stagger failed: " + se.Message); }

                        // C 波 S1（C10）盾反眩晕：本窗口配了 `block_stun` ⇒ 把攻击者定住 S 秒。
                        // 三个口径必须守住：
                        //  ① **先取值、后核销**（顺序是命门）：`TryConsumeFor` 会扣层/用尽即移条目，
                        //     先扣再读就永远是 0；
                        //  ② **只在 ApplyStun 真施加成功时核销**：目标已死/被驯服/本端无 AI 时 ApplyStun 早退，
                        //     不报「白扣一层窗口」（与 Parry 同一层数的语义不变）；
                        //  ③ **攻击者身份过滤**：本段与踉跄共用同一道「非玩家」门（队友误触不眩晕；
                        //     ApplyStun 内部对 player/tamed/dead 还有一次同口径早退）。
                        // 眩晕时长口径（未写/0 ⇒ 跳过、脏值 ⇒ 0、超顶 ⇒ 钳到上限）单源在 Core 规则内，
                        // 本段不重算也不另写常量。
                        float blockStunNow = Time.time;
                        float blockStun = SkillReactiveRules.EffectiveBlockStunSeconds(
                            soul.Ledger.GetStat(StatusStat.BlockStun, blockStunNow));
                        if (blockStun > 0f && DdEnemyDebuffs.ApplyStun(attacker, player, blockStun))
                        {
                            SkillChargeRules.TryConsumeFor(soul.Ledger, StatusStat.BlockStun, SkillChargeTrigger.Block, blockStunNow);
                        }
                    }
                    // 片 B6-b（乙案）· 账本解耦防双倍（规格 §4 裁决③）：
                    // 反击伤害**不再**在账本里折成 counterDmg、也不再打 4 米泛型 AoE（旧写法 DamageAt 打攻击者
                    // 周围所有敌、类型恒泛型）—— 由受击投送 `SkillReactiveDelivery` 按施放时存下的计划执行：
                    // targets = 攻击者、单体、类型按 payload、走 ExecuteDamage 既有链零第二份公式。
                    // 账本只剩 Parry 免伤（`CombatPipeline` 步骤 0 的判据，撤了格挡免伤手感就崩）+ 剩余次数。
                    // on_block 档的触发点就在这里：弹反成立、踉跄/眩晕处理完之后、整份伤害归零之前。
                    SkillReactiveDelivery.Trigger(player, soul, attacker, SkillHitTiming.OnBlock, Time.time);
                    // B10 盾牌弹反（尘拍板 C）：mod 弹反窗口同样触发 W18 固定反击 + 弹字；
                    // 与入口甲共用 ShieldParryCounter.TryTriggerShieldCounter（同一次受击去重防双发；
                    // 击前采样体力与「必须是盾牌」——此刻尚未走原版 BlockAttack，体力还是击前值）。
                    ShieldParryCounter.TryTriggerShieldCounter(
                        player, hit, attacker, soul, ShieldParryCounter.SampleModParryWindow(player));
                    SkillSystem.SpawnVfx("fx_crit", player.transform.position + Vector3.up * 1.2f);
                    hit.m_damage = new HitData.DamageTypes();
                    return false;
                }

                d.m_damage = mitigated.Generic;
                d.m_blunt = mitigated.Blunt;
                d.m_slash = mitigated.Slash;
                d.m_pierce = mitigated.Pierce;
                d.m_chop = mitigated.Chop;
                d.m_pickaxe = mitigated.Pickaxe;
                d.m_fire = mitigated.Fire;
                d.m_frost = mitigated.Frost;
                d.m_lightning = mitigated.Lightning;
                d.m_poison = mitigated.Poison;
                d.m_spirit = mitigated.Spirit;
                hit.m_damage = d;

                // M5（P0-7）：受击类次数（damage_taken_pct / damage_taken_flat）在**减伤写回之后**核销一次——
                // 两个 stat 共用这一行（同一个受击事件）。顺序是命门：放到减伤计算之前的话，
                // 最后一条次数会先被扣掉、本次受击就吃不到减伤（变异 M5-4）。
                // 口径：按「受击事件」扣（减到 0 也算受了一次），不按有效伤害 >0 过滤。
                float chargeNow = Time.time;
                SkillChargeRules.TryConsumeFor(soul.Ledger, StatusStat.DamageTakenPct, SkillChargeTrigger.IncomingHit, chargeNow);
                SkillChargeRules.TryConsumeFor(soul.Ledger, StatusStat.DamageTakenFlat, SkillChargeTrigger.IncomingHit, chargeNow);

                // 片 B6-b（乙案）：on_damage 档的受击投送触发点——**受击维核销之后**（本发受击自己的
                // damage_taken 次数先扣完再算反击，反击是出伤不是再一次受击）、Blink/重定向之前。
                // 无活跃受击计划 ⇒ 立即返回（普通受击零变化零提示）。
                SkillReactiveDelivery.Trigger(player, soul, hit.GetAttacker(), SkillHitTiming.OnDamage, chargeNow);

                // C 波 · S3 · C8（闪身步）：免伤层真被核销了 ⇒ 往输入方向闪一段（§8.3-2）。
                // 位置在 hit.m_damage 写回之后（位移不改伤害，但必须在所有早退分支之后）。
                // `!parried` 是**不变式护栏**而非活分支：弹反已在上面 return false（弹反是事件、不消耗保命层），
                // 这条写在这里是为了让「弹反优先不闪」与规格 §8.6 用例④同源可读，将来谁挪动那段 return 会当场显形。
                if (willNegate && !parried)
                {
                    BlinkOnHitRuntime.TryBlink(player, soul, hit.GetAttacker(), chargeNow);
                }

                // C 波 · S4 · C3（伤害重定向）：**顺序是命门**（规格 §3.3-4）——
                // 必须在①减伤写回与②次数核销之后（否则转出去的量会吃掉护盾/次数）、
                // ③生命链接分摊之前（否则链接会按「已缩小的伤害」再分一次，两个受益人叠乘顺序反了）。
                // 单消费点：全仓只有这一处调 TryRedirect（源码锁 tests/DamageRedirectLockTests 钉住行号早于下面的
                // AllyDamageShareRuntime.TryRedirectIncomingDamage）。
                DamageRedirectRuntime.TryRedirect(player, soul, hit);

                // 生命链接（仅受害者 Owner 端）：按 ShareDepth 拆分来袭伤害，经 CoopSyncManager 转发保护者
                AllyDamageShareRuntime.TryRedirectIncomingDamage(player, hit);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Combat] RPC_Damage defense failed: " + e.Message);
            }
            return true;
        }
    }

    // 2b. M2（P0-4 破甲）有甲路径：受击入口捕获「当前正在结算的 HitData 实例」（同一性判据的材料）。
    // 只在 Character.RPC_Damage 期间有效（受击 owner 端）；[ThreadStatic] + 嵌套计数，与下面的 ApplyArmor 拦截配对。
    [HarmonyPatch(typeof(Character), "RPC_Damage")]
    public static class PatchCombatArmorBreakCapture
    {
        [ThreadStatic] internal static HitData s_currentHit;
        [ThreadStatic] internal static Character s_currentVictim;
        [ThreadStatic] private static int s_depth;

        [HarmonyPriority(Priority.First)]
        static void Prefix(Character __instance, HitData hit)
        {
            s_depth++;
            s_currentHit = hit;
            s_currentVictim = __instance;
        }

        static void Postfix()
        {
            s_depth--;
            if (s_depth > 0) return;
            s_depth = 0;
            s_currentHit = null;
            s_currentVictim = null;
        }
    }

    // 2c. M2（P0-4 破甲）有甲路径：**只改 ac 入参**，原版 HitData.DamageTypes.ApplyArmor 的公式
    //（Clamp01(dmg/(4ac)) 与 dmg-ac 两支）一字不动执行 —— 禁第二份护甲公式。
    // 归因订正（规格审察 M1-major）：格挡走 Humanoid.BlockAttack 里 hit.m_damage.Clone() 之后的
    // HitData.DamageTypes.ApplyArmor(timedBlockBonus)，**不会**命中本补丁；同一性判据是纵深防御
    //（防未来在 RPC_Damage 之外新增 hit.ApplyArmor(...) 调用点被误削），不是为格挡而设。
    // 本补丁只在有甲世界有意义：worldLevel==0 时原版根本不调 ApplyArmor，由无甲转易伤路径接棒（两路径互斥）。
    [HarmonyPatch(typeof(HitData), "ApplyArmor", typeof(float))]
    public static class PatchCombatArmorBreak
    {
        [HarmonyPriority(Priority.Normal)]
        static void Prefix(HitData __instance, ref float ac)
        {
            try
            {
                if (__instance == null) return;
                if (!ReferenceEquals(__instance, PatchCombatArmorBreakCapture.s_currentHit)) return;
                var victim = PatchCombatArmorBreakCapture.s_currentVictim;
                if (victim == null) return;
                var comp = victim.gameObject.GetComponent<DdArmorBreak>();
                if (comp == null) return;
                float pct = comp.CurrentPct;
                if (pct <= 0f) return;
                ac = ArmorBreakRules.ReduceArmor(ac, pct);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Combat] Armor break failed: " + e.Message);
            }
        }
    }

    /// <summary>
    /// C 波 · S2 · C1（免死金牌）：`Character.ApplyDamage` 的 Prefix→Postfix 事实载体。
    ///
    /// <para><b>为什么从 float 升成结构体</b>（规格 B1）：回血必须挂在 Postfix（原版结算之后，血恰为 1），
    /// 而 Postfix 需要知道「这一次是不是被护印拦下的」。一个 float 装不下两个事实：
    /// <see cref="HealthBefore"/> 是既有用途（怪物死亡结算的「受击前还活着」门），
    /// <see cref="WardSaved"/> 是本片新增的「本次已免死」。
    /// **既有 hit.m_damage 改写与反爆调用逐字不动**（规格 R1：删反爆 = 两定义强度腰斩）。</para>
    /// </summary>
    public struct WardHitState
    {
        /// <summary>体前血量（= 旧 <c>__state</c> 的语义，零变化）。</summary>
        public float HealthBefore;

        /// <summary>本次 `ApplyDamage` 被死志护印拦下（Prefix 置位，只有 Postfix 读）。</summary>
        public bool WardSaved;
    }

    // 3. ApplyDamage：玩家受害 Owner 端扣减 ShieldHP 护盾池 + 怪物 Owner 端唯一一次死亡奖励结算
    [HarmonyPatch(typeof(Character), "ApplyDamage")]
    public static class PatchCombatApplyDamage
    {
        [HarmonyPriority(Priority.Normal)]
        static void Prefix(Character __instance, HitData hit, out WardHitState __state)
        {
            __state = new WardHitState();
            __state.HealthBefore = __instance != null ? __instance.GetHealth() : 0f;
            if (__instance == null || hit == null) return;
            try
            {
                var player = __instance as Player;
                if (player == null || player != Player.m_localPlayer || !player.IsOwner()) return;
                if (player.IsDead() || player.InGodMode() || player.IsTeleporting()) return;
                if (TraversalRuntime.IsTravelInvulnerable(player))
                {
                    hit.m_damage = new HitData.DamageTypes();
                    return;
                }

                var soul = SoulState.Local ?? SoulState.Ensure(player);
                float incoming = hit.GetTotalDamage();
                if (incoming <= 0f) return;

                var absorb = soul.Ledger.AbsorbWithShield(incoming, Time.time);
                if (absorb.Absorbed > 0f)
                {
                    if (absorb.RemainingDamage <= 0.0001f)
                    {
                        hit.m_damage = new HitData.DamageTypes();
                    }
                    else
                    {
                        PatchCombatAttackScale.ScaleHit(hit, absorb.RemainingDamage / incoming);
                    }
                    DouluoPlugin.Log.LogInfo(
                        "[Shield] absorbed=" + absorb.Absorbed.ToString("0.0")
                        + " remainDmg=" + absorb.RemainingDamage.ToString("0.0")
                        + " remainShield=" + absorb.RemainingShield.ToString("0.0"));
                    // R3a2：`shatter` / `shatter_radius` 键机制已删 ⇒ 破盾触发（表现 + 参数化伤害）整删，
                    // 护盾吸收日志保留原样（只记 absorbed/remainDmg/remainShield）。
                }

                // 死志护印（ShieldHP 黄盾消耗之后）：保底 1 血免疫这一次致死，并立即引爆强力范围反爆
                float postShield = hit.GetTotalDamage();
                if (postShield > 0f)
                {
                    float now = Time.time;
                    bool hasWard = soul.Ledger.HasActiveCharge(StatusStat.DeathWard, now);
                    DeathWardOutcome wardOutcome = DeathWardRules.TryTriggerLethalSave(hasWard, player.GetHealth(), postShield);
                    if (wardOutcome.Triggered)
                    {
                        if (wardOutcome.ConsumedCharge)
                        {
                            // 机制补齐波批 1 · M8 收口（C 波 S2 顺手，**零行为变化**）：
                            // 此前直调 `Ledger.ConsumeCharge` 绕过了「触发维归属自检」——若将来把 death_ward
                            // 改挂到别的维，这里会静默继续扣。改走唯一核销入口后，归属不符即停手
                            // （返回 false 而不是默默扣一次）。
                            SkillChargeRules.TryConsumeFor(soul.Ledger, StatusStat.DeathWard, SkillChargeTrigger.Lethal, now);
                        }
                        hit.m_damage = new HitData.DamageTypes();
                        if (wardOutcome.AppliedDamage > 0.0001f)
                        {
                            hit.m_damage.m_damage = wardOutcome.AppliedDamage;
                        }
                        else
                        {
                            player.SetHealth(Mathf.Max(player.GetHealth(), wardOutcome.RemainingHp));
                        }
                        // C 波 · S2 · C1：只置标志，**不在 Prefix 里回血**（规格 B1：原版还未结算，见 WardHitState 注释）。
                        // 反爆仍在此处按原逻辑执行（规格 R1：该调用点与参数逐字不动）。
                        __state.WardSaved = true;
                        if (wardOutcome.TriggerCounterExplosion)
                        {
                            DeathWardRuntime.TriggerCounterExplosion(player, soul);
                        }
                    }
                }
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Combat] Shield absorb failed: " + e.Message);
            }
        }

        [HarmonyPriority(Priority.Normal)]
        static void Postfix(Character __instance, HitData hit, WardHitState __state)
        {
            try
            {
                // C 波 · S2 · C1（免死金牌）：护印保命之后的载荷段。
                // **必须在下面「只处理怪物死亡结算」的早退之前**（规格 §1.6④ 顺序锁）：
                // 早退第一句就是 `__instance is Player`，插在后面等于对玩家永不执行。
                // 此刻原版 ApplyDamage 已结算完（两条分支后血都恰为 1）⇒ 回血才不会被同一笔伤害吃掉（规格 B1）。
                if (__state.WardSaved && __instance is Player wardOwner && wardOwner == Player.m_localPlayer)
                {
                    var wardSoul = SoulState.Local ?? SoulState.Ensure(wardOwner);
                    DeathWardSaveRuntime.OnSaved(wardOwner, wardSoul, Time.time);
                }

                if (__instance == null || __instance is Player) return;
                if (__state.HealthBefore <= 0f) return;
                if (__instance.GetHealth() > 0.001f) return;
                if (!__instance.IsOwner()) return;

                var settled = __instance.GetComponent<DdDeathSettled>();
                if (settled != null && settled.Settled) return;
                if (settled == null) settled = __instance.gameObject.AddComponent<DdDeathSettled>();
                settled.Settled = true;

                CombatStats.DeathSettlementCount++;
                CombatStats.LastDeathVictim = __instance.m_name ?? "";

                var attacker = hit != null ? hit.GetAttacker() : null;
                var player = attacker as Player;
                if (player == null) return;

                // 15b on-kill：与击杀奖励同一结算点（DdDeathSettled 一次闸之内）触发本地玩家击杀被动。
                // 独立包裹纪律（对齐 block/dodge 钩子）：被动管线自身异常只告警，不影响击杀奖励结算。
                if (player == Player.m_localPlayer)
                {
                    var killerSoul = SoulState.Local ?? SoulState.Ensure(player);
                    try
                    {
                        PassiveRuntime.TriggerOnKill(player, killerSoul);
                    }
                    catch (Exception e)
                    {
                        DouluoPlugin.Log.LogWarning("[Combat] on-kill passive failed: " + e.Message);
                    }
                }

                PatchCharacterDamage.RewardKill(__instance, hit, player);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Combat] ApplyDamage death reward failed: " + e.Message);
            }
        }
    }

    // 4. Player.GetBodyArmor 单一收口补丁：(原版护甲 + 兽附体固定护甲) × (1 + 状态护甲%)
    [HarmonyPatch(typeof(Player), "GetBodyArmor")]
    public static class PatchCombatBodyArmor
    {
        [HarmonyPriority(Priority.Normal)]
        static void Postfix(Player __instance, ref float __result)
        {
            try
            {
                if (__instance == null || __instance != Player.m_localPlayer) return;
                // 固定护甲与百分比护甲均只从 StatusLedger 读取（form:beast: 源），不再有旁路静态字段
                var soul = SoulState.Local;
                float beastFlat = soul != null ? soul.Ledger.GetStat(StatusStat.ArmorFlat, Time.time) : 0f;
                float statusArmorPct = soul != null ? DdBuffs.Get(soul, StatusStat.ArmorPct) : 0f;
                __result = CombatPipeline.ComputeBodyArmor(__result, beastFlat, statusArmorPct);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Combat] GetBodyArmor failed: " + e.Message);
            }
        }
    }

    // 5. Player.TakeInput 单一收口补丁：弹窗栈 > 引导施法硬直
    [HarmonyPatch(typeof(Player), "TakeInput")]
    public static class PatchCombatTakeInput
    {
        [HarmonyPriority(Priority.First)]
        static bool Prefix(Player __instance, ref bool __result)
        {
            try
            {
                if (__instance == null || __instance != Player.m_localPlayer) return true;
                if (UiModalStack.IsAnyOpen)
                {
                    __result = false;
                    return false;
                }
                if (SkillProjectiles.IsRooting)
                {
                    SkillProjectiles.RootBlockedInput++;
                    __result = false;
                    return false;
                }
                // 虚弱眩晕脉冲：锁输入（攻击/跳跃等全部动作），脉冲外正常（recon D1 推荐 A）。
                if (WeaknessControl.IsStunned)
                {
                    __result = false;
                    return false;
                }
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Input] TakeInput failed: " + e.Message);
            }
            return true;
        }
    }

    // 6. Character.ApplyPushback(Vector3, float)：兽/Boss 真身期间免疫击退（本地账本 KnockbackImmune 消费点）。
    // probe 结论：assembly_valheim.dll 全局命名空间 Character，public void ApplyPushback(Vector3 dir, float pushForce)
    // 是 m_pushForce 的唯一写入点（另有一私有重载 ApplyPushback(HitData) 内部转调此公开方法，一并被本前缀拦截）。
    [HarmonyPatch(typeof(Character), "ApplyPushback", typeof(Vector3), typeof(float))]
    public static class PatchTrueBodyKnockbackImmune
    {
        [HarmonyPriority(Priority.Normal)]
        static bool Prefix(Character __instance)
        {
            try
            {
                if (__instance == null || !(__instance is Player)) return true;
                var player = (Player)__instance;
                if (player != Player.m_localPlayer) return true; // 远端玩家本地重建，账本本地消费，不同步此补丁
                var soul = SoulState.Local;
                if (soul == null) return true;
                return soul.Ledger.GetStat(StatusStat.KnockbackImmune, Time.time) <= 0f;
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Combat] TrueBody knockback-immune gate failed: " + e.Message);
                return true;
            }
        }
    }

    // 7. W2b-5b / B4 + B3：赋能命中钩子 —— 本地玩家的**武器命中**携带 empower.attack_payload（唯一发射点）。
    //    消费链（单源，逐环均可审核）：防递归（SkillHitScope）→ 玩家/目标门 → SkillEmpowerRuntime.CollectCarryHits
    //    （SnapshotActive → WeaponQualifies（B3）→ TryConsume（唯一扣次点；所有窗口同帽 Triggered 达 10 耗尽））→ 逐条 ExecutePayloads。
    //    为什么挂 `Character.Damage` 的 Postfix（命中口径）：设计 §3.2 定的是「命中才扣次」——若挂弓的
    //    ProjectileAttackTriggered（释放口径），脱靶箭也会白扣一发（spec 原文“弓释放”已登记为边界）；
    //    而 `__runOriginal=false`（平砍压制/被前置门禁拦掉）不产生命中，也不消耗赋能。
    //    与 m17 内核不冲突：1 号补丁占 Prefix(First) 平砍门禁、2 号补丁占 Normal 增伤/命中反馈，
    //    本补丁只加一个 Postfix(Low) 读“业已落地的这一击”，不改写任何伤害数值。
    [HarmonyPatch(typeof(Character), "Damage")]
    public static class PatchCombatEmpowerHit
    {
        // 主线程单发命中期间复用（CollectCarryHits 每次先 Clear；嵌套命中在 IsActive 处早退，不碰本缓冲）
        private static readonly List<SkillEmpowerState> s_carry =
            new List<SkillEmpowerState>(SkillEmpowerRuntime.MaxStatesPerOwner);
        private static readonly List<Character> s_targets = new List<Character>(1);
        // M4（P0-6）：empower.hit_radius > 0 时的并集结果缓冲（原目标 ∪ 球查敌对）。
        // 与 s_targets 分开：UnionPrimaryFirst 先 Clear(buffer)，别名会让「原目标」在拼接前被清掉。
        private static readonly List<Character> s_union = new List<Character>(4);
        // 弹射链（empower.bounce_count / bounce_radius）：选中集合 + 逐候选的水平距离（与候选**同下标平行**，
        // 两者在同一段里成对填/用 ⇒ 不存在第二份距离真源）。三个缓冲都只在主线程单发命中期间复用。
        private static readonly List<Character> s_bounced = new List<Character>(SkillBounceRules.BounceCountMax);
        private static readonly List<float> s_bounceDistances = new List<float>(16);

        [HarmonyPriority(Priority.Low)]
        static void Postfix(Character __instance, HitData hit, bool __runOriginal)
        {
            if (!__runOriginal || hit == null || __instance == null) return;
            try
            {
                // 防递归（第一道，必须最先判）：技能载荷伤害统一包在 SkillHitScope 里 ⇒ 这里早退，
                // 否则 attack_payload 的伤害会再触发一次赋能（自我喂养/无限递归）。
                if (SkillHitScope.IsActive) return;

                // 只算本地玩家打出去的击；取 Remote 玩家的命中不消耗本机账本（赋能态是纯本地战术态）。
                var attacker = hit.GetAttacker();
                var player = attacker as Player;
                if (player == null || player != Player.m_localPlayer) return;
                // 只排除自伤；目标已死/非敌对交给载荷执行器的 IsHostileEnemy 判据（
                // 钩子层提前判 IsDead 会让单机（RPC 立即结算）与客机（延迟）的击杀帧口径分叉）。
                if (__instance == player) return;

                // B3：`hit.m_skill` 是“这一击用的武器技能”的逐击真值（箭矢落地时仍带 Bows）。
                // 徒手/环境伤害 = Unarmed/None ⇒ WeaponQualifies 对三条过滤都返回 false（不算“有武器的一击”）。

                // melee-empower-qi S3 限流作用域裁决（spec §3.1.7）：语义是「**单次命中事件**内 launch 总发射数
                // 封顶 4」，不是「每个赋能各 4」。所以计数在这里（钩子入口，先于 CollectCarryHits）**清零一次**，
                // 随后逐条赋能共用它；执行器 ExecutePayloads 批入口不再清零（否则每条赋能又各自满额）。
                int launchesThisHit = 0;

                // 批 3 · P1-13：itemType 只喂 hands 门（Any 时零影响）；无武器 ⇒ 0 = None。
                // `hit.m_skill` 是逐击真值、itemType 取当前手持武器（弓击时仍是弓），二者口径不冲突。
                var currentWeapon = player.GetCurrentWeapon();
                int itemType = (currentWeapon != null && currentWeapon.m_shared != null)
                    ? (int)currentWeapon.m_shared.m_itemType : 0;

                int carried = SkillEmpowerRuntime.CollectCarryHits(
                    player.GetInstanceID(), Time.time, (int)hit.m_skill, itemType, s_carry);
                for (int i = 0; i < carried; i++)
                {
                    ExecuteAttackPayload(player, __instance, hit, s_carry[i], ref launchesThisHit);
                    // 赋能·纯次数型（尘拍板）：次数用完那一刻（扣前快照剩余 1）才写完整 CD；
                    // 非最后一下不写；超时到期/被 Remove/死亡/换魂/退世界不经过这里 ⇒ 不写。
                    if (SkillEmpowerRules.IsFinalCountConsume(s_carry[i]))
                    {
                        SoulState carrySoul = SoulState.Local ?? SoulState.Ensure(player);
                        if (SkillSystem.ApplyEmpowerExhaustCooldown(carrySoul, s_carry[i].Order, s_carry[i].SkillId))
                            carrySoul.Save();
                    }
                }
                s_carry.Clear();
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Empower] hit hook failed: " + e.Message);
            }
        }

        /// <summary>
        /// 把一次“合格攻击”携带的载荷打进**被命中的那个目标**（缺省不重新选敌：赋能是“这次命中附伤”，
        /// 不改写原版选敌结果）。载荷 ctx 的装配全在 <see cref="BuildPayloadContext" />（含 Skill 位的按 <c>plan.SkillId</c>
        /// 反查，以及为何必须填 —— 见那里的说明）；本方法只管「打谁 / 打几次 / 要不要弹」。
        /// <para>
        /// 两个 S3 事实入口：<c>hit.m_ranged</c>（远程命中闸，spec §3.2.5）与
        /// <paramref name="launchesThisHit"/>（**本次命中事件共享**的 launch 计数，spec §3.1.7）——
        /// 后者按 ref 传入传出：一次命中携带多条 launch 赋能时它们共用同一个计数，总帽才是 4。
        ///
        /// M4（P0-6）`empower.hit_radius`：开窗快照的半径 &gt; 0 时，以**命中点**为球心补选敌对目标，
        /// 载荷目标集合 = 原目标 ∪ 球查敌对（并集去重、原目标优先）。球查为空/原目标已死/半径写小都只能
        /// 加人不能减人（原目标永远在集合里）；扣次仍是一次命中一次（唯一扣次点在 CollectCarryHits，早于本方法）。
        /// </para>
        /// </summary>
        private static void ExecuteAttackPayload(
            Player player, Character target, HitData hit, SkillEmpowerState used, ref int launchesThisHit)
        {
            SkillPrimitivePlan basePlan = used.AttackPayloadPlan;
            if (basePlan == null) return;
            SoulState soul = SoulState.Local ?? SoulState.Ensure(player);
            if (soul == null) return;

            // M1 年份质量（M1-b 插点 4/4，B3 命中钩子）：载荷计划不随施放插点走（它是加载期旁表快照），
            // 命中时才按「该技当前所在魂环」叠质量层——used.Order 回查学习记录取环年（赋能态只存 Order/SkillId）。
            // 旁表计划（SkillEmpowerPayloadRegistry）零写：ApplyForYear 只重建新实例，原快照引用不动。
            SkillPrimitivePlan plan = SkillRingQualityRules.ApplyForYear(
                basePlan,
                SkillSystem.EffectiveRingYear(soul, SkillSystem.FindLearnedByOrder(soul, used.Order)),
                SkillSystem.SkillQualityStepPct,
                SkillSystem.SkillQualityCapPct,
                SkillSystem.SkillQualityYearEnabled);
            if (plan == null) return;

            Vector3 center = target.transform.position;

            s_targets.Clear();
            s_targets.Add(target);

            // M4（P0-6）empower.hit_radius：命中点球查补选敌对目标。
            // · 集合 = 原目标 ∪ 球查敌对（并集去重、原目标优先）⇒ 球查为空时只剩原目标，绝不吞掉原目标那一份；
            // · 只取 EnemyCharacters：球查本身已按旧敌/友口径排除驯服（SkillTargetProvider 口径，规格 T3），
            //   这里再排除友军/中立 —— 只有「敌对」上载荷，治疗/友方分担类载荷的既有口径不变；
            // · 只按**水平距离**判定（SkillTargetProvider.QuerySphereCharacters 既有口径，规格 T7 已登记）；
            // · 本批**不做距离衰减**（falloff 形态门不可达，规格 §4.2 T6 / §6 挂账）。
            // · 次数不随目标数变化：扣次已在本方法之前由 CollectCarryHits 完成（一次命中一次）。
            IReadOnlyList<Character> payloadTargets = s_targets;
            if (SkillEmpowerTargetRules.IsSplashActive(used.HitRadius))
            {
                SkillTargetSelection sphere = SkillTargetProvider.QuerySphereCharacters(player, center, used.HitRadius);
                if (sphere != null)
                {
                    SkillEmpowerTargetRules.UnionPrimaryFirst(s_targets, sphere.EnemyCharacters, s_union);
                    payloadTargets = s_union;
                }
            }

            SkillExecutionContext ctx = BuildPayloadContext(player, soul, plan, payloadTargets, center, hit, launchesThisHit);
            SkillPayloadExecutor.ExecutePayloads(ctx, payloadTargets, center, 1f);
            // 回写：本块发了几把剑气要让下一条赋能知道（否则每条又各自满额 = 总帽失效）
            launchesThisHit = ctx.LaunchesThisHit;

            // 弹射链（empower.bounce_count / bounce_radius）：主载荷（原目标 ∪ 命中半径并集）**落地之后**，
            // 再把同一份 attack_payload 打在「命中点周围最近 N 名」上。判据与选敌全在 ExecuteBouncePayloads 里
            // （那里一处 IsBounceActive 决定要不要弹；未配置 ⇒ 逐位旧路径：本行 call 当场返回）。
            ExecuteBouncePayloads(player, soul, plan, payloadTargets, center, hit, used, ref launchesThisHit);
        }

        /// <summary>
        /// 载荷执行的 ctx 装配（**单源**）：主载荷与弹射段共用一份，禁第二套字段清单 —— 两处各写一遍必然漂移
        /// （漏承接一个字段 = 弹射段静默少吃了「远程命中事实」/「本击 launch 计数」，端内表现为「弹射偶尔不发射」）。
        /// <para>
        /// <b>Skill 位必须填</b>（2026-12-07 修正，旧写法留空已废）：<see cref="CombatDamageApplier.ComputeSkillDamage(SoulState, LearnedSkill, SkillPrimitivePlan, float, string)" />
        /// 的「技能来源倍率」＝ <c>skill != null ? SkillSystem.SkillYearMultiplier(soul, skill) : 1f</c>，
        /// 再乘 <see cref="TuneInvestmentRuntime.DamageMultiplier" />（同样要拿到 skill 才不是中性 1f）。
        /// Skill 位留空 ⇒ 两道倍率恒 1f，端内可观察的两条后果：
        /// <list type="number">
        /// <item>empower 的 attack_payload 伤害**完全不随魂环年份缩放**：单 B 环系数设计（技能伤害一律吃
        ///   <see cref="SkillSystem.SkillYearMultiplier" /> → <c>ArchetypeRules.RingYearCoefficient</c>）在载荷上不生效，
        ///   十年环与百万年环打出同一份伤害。</item>
        /// <item>精调（魂力投入）的效果段打不到载荷上：面板写着「伤害 ×1.30」，实际恒 1f —— 面板与实际分叉。</item>
        /// </list>
        /// 取值来源：钩子入口 <see cref="ExecuteAttackPayload" /> 手上只有 <c>used.Order</c> 与旁表计划（<c>used.AttackPayloadPlan</c>），
        /// **没有 LearnedSkill**；故按 <c>plan.SkillId</c> 走 <see cref="TuneInvestmentRuntime.FindLearned" /> 反查已学列表
        /// （与 <see cref="TuneInvestmentRuntime.TuneSkillOf" /> 同一单源回退口径，绝不猜 Order / Slot）。
        /// 查不到（定义已删 / 换魂瞬间已学列表里没有这一条）⇒ null ⇒ 回落 <c>yearMult = 1f</c> 的旧行为：
        /// fail-open，绝不因为查不到学记录就吞掉载荷。
        /// 弹射段**不另填**：它复用本方法，自动跟着生效。
        /// </para>
        /// </summary>
        private static SkillExecutionContext BuildPayloadContext(
            Player player,
            SoulState soul,
            SkillPrimitivePlan plan,
            IReadOnlyList<Character> targets,
            Vector3 center,
            HitData hit,
            int launchesThisHit)
        {
            return new SkillExecutionContext
            {
                Caster = player,
                Soul = soul,
                Plan = plan,
                // 技能来源倍率的唯一挂点（环系数 + 精调都读它；null = 查不到学记录 ⇒ 回落 1f 旧行为）。
                Skill = TuneInvestmentRuntime.FindLearned(soul, plan.SkillId),
                Selection = new SkillTargetSelection(
                    targets, targets, Array.Empty<Character>(), false, center, 0f, center),
                Origin = center,
                Forward = player.transform.forward,
                AimPoint = center,
                DisplayName = "",                                  // 表现文案回落「魂技」/ wire stat（旧行为）
                EffectiveSlot = plan.Slot > 0 ? plan.Slot : 1,
                // 远程命中事实（弓/弩/法杖/投掷矛命中恒 true）：launch 块据此静默跳过，其它 kind 不受影响。
                HitWasRanged = hit != null && hit.m_ranged,
                // 本击共享计数：多条赋能依次执行时只增不减（清零点是钩子入口那一处）
                LaunchesThisHit = launchesThisHit
            };
        }

        /// <summary>
        /// 弹射链的执行段（empower.bounce_count / bounce_radius 的唯一消费点）。
        ///
        /// 口径（逐条对应用例，规格 §弹射链）：
        ///   · **生效判据只有一处**：<see cref="SkillBounceRules.IsBounceActive"/>（名数与半径都 &gt; 0）；
        ///     未声明/半成品 ⇒ 当场返回 ⇒ 载荷只打在 <paramref name="settled"/> 上 = **逐位旧行为**。
        ///   · **候选集**：以命中点为球心、半径 = 链跳范围，复用既有单源 <see cref="SkillTargetProvider.QuerySphereCharacters"/>。
        ///     它按「水平距离 ≤ 半径」收候选、只把敌对方放进 <c>EnemyCharacters</c>（驯服生物从不进该列表）⇒
        ///     敌友/驯服判据不在这里重写一份（规格 T3/T7 的既有口径）。
        ///   · **不吃已经吃过的**：<paramref name="settled"/>（原目标 ∪ 命中半径并集）整份排除 ——
        ///     不是只排原目标：并集里那些已经吃过主载荷，再被弹一次就是一箭两份伤害（近战命中的绝大多数情况都会踩到）。
        ///   · **最近 N 名**：距离逐候选算 <see cref="DdVec3.HorizontalDistance"/>（与球查同一距离口径，绝不引入第二套 3D 距离），
        ///     排序/去重/名数上限全在 <see cref="SkillBounceRules.SelectNearest"/>（纯规则，真值表在 xUnit）。
        ///   · **次数仍一次命中扣 1**：扣次的唯一入口是钩子入口的 CollectCarryHits（早于本方法），本方法**不认识次数**。
        ///   · **零新 RPC / 零新 ZDO**：全部本地结算（与 hit_radius 并集同一条），伤害仍走 Character.Damage 原链。
        /// </summary>
        private static void ExecuteBouncePayloads(
            Player player,
            SoulState soul,
            SkillPrimitivePlan plan,
            IReadOnlyList<Character> settled,
            Vector3 center,
            HitData hit,
            SkillEmpowerState used,
            ref int launchesThisHit)
        {
            // 唯一生效判据（纯规则单源）：名数 ≤ 0 或半径 ≤ 0/非有限 ⇒ 不弹射 ⇒ 旧路径。
            if (!SkillBounceRules.IsBounceActive(used.BounceCount, used.BounceRadius)) return;

            SkillTargetSelection nearby = SkillTargetProvider.QuerySphereCharacters(player, center, used.BounceRadius);
            if (nearby == null || nearby.EnemyCharacters == null || nearby.EnemyCharacters.Count == 0) return;

            // 距离数组与候选**同下标**（同一段里成对填/用）：候选 i 的水平距离就是 s_bounceDistances[i]。
            var centerDd = new DdVec3(center.x, center.y, center.z);
            s_bounceDistances.Clear();
            for (int i = 0; i < nearby.EnemyCharacters.Count; i++)
            {
                Vector3 p = nearby.EnemyCharacters[i].transform.position;
                s_bounceDistances.Add(DdVec3.HorizontalDistance(centerDd, new DdVec3(p.x, p.y, p.z)));
            }

            int picked = SkillBounceRules.SelectNearest(
                settled, nearby.EnemyCharacters, s_bounceDistances, used.BounceCount, used.BounceRadius, s_bounced);
            if (picked <= 0)
            {
                s_bounceDistances.Clear();
                return;   // 球内只有已经吃过的目标（常见：近战贴脸）⇒ 这一发不弹，安静返回
            }

            SkillExecutionContext bounceCtx = BuildPayloadContext(player, soul, plan, s_bounced, center, hit, launchesThisHit);
            SkillPayloadExecutor.ExecutePayloads(bounceCtx, s_bounced, center, 1f);
            // 回写共享 launch 计数：弹射段也是「本次命中事件」的一部分（cap 是单次命中总发射数，不是每段各 4）
            launchesThisHit = bounceCtx.LaunchesThisHit;

            // 选中集合是共享缓冲：用完即清，防下一条赋能读到上一条的残留（缓冲生命周期与 s_union 同一条纪律）。
            s_bounced.Clear();
            s_bounceDistances.Clear();
        }
    }

    // 8. 联机表现 C · Boss 真身视觉补充批：模板招近战/范围「命中火花」远端同步。
    //    只读「业已落地的这一击」：attacker == 模板招施法者 ∧ 结算窗口内（TemplateAttackHitFx 标记）→
    //    RemoteCastFxRuntime.SendPointFx(FxHitSparks)（零新 RPC，复用 DdSkillFxEvent）。
    //    不改写任何伤害数值；非近战/范围在 BeastAttackRuntime.Fire 的 Begin 门就被筛掉；
    //    单机 / 无 peer 由 CanSend 挡。零 catch（Gate b 红线：调用体全程判空早退）。
    [HarmonyPatch(typeof(Character), "Damage")]
    public static class PatchCombatTemplateHitFx
    {
        [HarmonyPriority(Priority.Low)]
        static void Postfix(Character __instance, HitData hit, bool __runOriginal)
        {
            if (!__runOriginal || hit == null || __instance == null) return;
            TemplateAttackHitFx.OnCharacterDamaged(__instance, hit);
        }
    }
}
