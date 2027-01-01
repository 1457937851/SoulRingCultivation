using System;

namespace DouluoDalu
{
    public struct IncomingDamagePacket
    {
        public float Generic;
        public float Blunt;
        public float Slash;
        public float Pierce;
        public float Chop;
        public float Pickaxe;
        public float Fire;
        public float Frost;
        public float Lightning;
        public float Poison;
        public float Spirit;

        public float TotalDamage =>
            Math.Max(0f, Generic) +
            Math.Max(0f, Blunt) +
            Math.Max(0f, Slash) +
            Math.Max(0f, Pierce) +
            Math.Max(0f, Chop) +
            Math.Max(0f, Pickaxe) +
            Math.Max(0f, Fire) +
            Math.Max(0f, Frost) +
            Math.Max(0f, Lightning) +
            Math.Max(0f, Poison) +
            Math.Max(0f, Spirit);

        public void ScaleAll(float factor)
        {
            float m = Math.Max(0f, factor);
            Generic *= m;
            Blunt *= m;
            Slash *= m;
            Pierce *= m;
            Chop *= m;
            Pickaxe *= m;
            Fire *= m;
            Frost *= m;
            Lightning *= m;
            Poison *= m;
            Spirit *= m;
        }
    }

    public sealed class PlayerDefenseProfile
    {
        public float ResBluntPct;
        public float ResSlashPct;
        public float ResPiercePct;
        public float ResChopPct;
        public float ResFirePct;
        public float ResFrostPct;
        public float ResLightningPct;
        public float ResPoisonPct;
        public float PassiveOrBoneResAllPct;
        public float ResistCapPct = 60f;
    }

    public readonly struct PlayerDefenseOutcome
    {
        public PlayerDefenseOutcome(
            IncomingDamagePacket mitigatedPacket,
            float postMitigationDamage,
            float shieldAbsorbed,
            float finalHealthDamage,
            float remainingShield)
        {
            MitigatedPacket = mitigatedPacket;
            PostMitigationDamage = postMitigationDamage;
            ShieldAbsorbed = shieldAbsorbed;
            FinalHealthDamage = finalHealthDamage;
            RemainingShield = remainingShield;
        }

        public IncomingDamagePacket MitigatedPacket { get; }
        public float PostMitigationDamage { get; }
        public float ShieldAbsorbed { get; }
        public float FinalHealthDamage { get; }
        public float RemainingShield { get; }
    }

    // 纯核心战斗管道：双端攻防算伤隔离、防御减伤顺序、护盾吸收顺序与护甲/冷却/动画速度合成
    public static class CombatPipeline
    {
        public static float ComputeBodyArmor(float vanillaArmor, float beastFlatArmor, float statusArmorPct)
        {
            float baseSum = Math.Max(0f, vanillaArmor + beastFlatArmor);
            float mult = Math.Max(0.1f, 1f + statusArmorPct / 100f);
            return baseSum * mult;
        }

        public static float ComputeCooldownWithCdr(float baseCd, float cdrPct)
        {
            float cd = Math.Max(0f, baseCd);
            float clampedCdr = Math.Clamp(cdrPct, 0f, StatusLedger.HardCooldownCapPct);
            return cd * (1f - clampedCdr / 100f);
        }

        public static float ComputePlayerMaxHealth(float vanillaMaxHp, float baseHpPct, float statusHpPct, float statusHpFlat)
        {
            float hp = Math.Max(0f, vanillaMaxHp);
            if (baseHpPct > 0f) hp *= 1f + baseHpPct / 100f;
            if (statusHpPct != 0f) hp *= Math.Max(0.1f, 1f + statusHpPct / 100f);
            if (statusHpFlat != 0f) hp = Math.Max(1f, hp + statusHpFlat);
            return hp;
        }

        /// <summary>
        /// M8 点数池波缺陷①（硬前提）：原版 <c>Character.SetMaxHealth(原始食物值)</c> 会绕过 Mod 的 GetMaxHealth 补丁
        /// 直接把当前血量钳回原版上限（食物 tick / 进身 / 附体瞬间都会触发）。血量改成**定值**后，器武魂也能靠
        /// form:weapon:hp 抬血，因此门禁不能再只看「真身期 OR 兽附体期」：只要账本上有任何生命加值（
        /// MaxHpPct 或 MaxHpFlat &gt; 0）就必须保护（前缀采样钳前血量，后缀只抬回被误钳掉的部分）。
        /// </summary>
        public static bool ShouldGuardSetMaxHealth(bool trueBodyActive, bool beastFormActive, float ledgerMaxHpPct, float ledgerMaxHpFlat)
        {
            if (trueBodyActive || beastFormActive) return true;
            return ledgerMaxHpPct > 0f || ledgerMaxHpFlat > 0f;
        }

        public static float ComputeFallDamage(float baseFallDamage, float fallDmgReducePct)
        {
            if (baseFallDamage <= 0f) return 0f;
            float frac = Math.Clamp(fallDmgReducePct / 100f, 0f, 1f);
            return Math.Max(0f, baseFallDamage * (1f - frac));
        }

        /// <summary>
        /// 体力消耗乘率下限（0.1 = 最多只省 90%，实际仍付 10%）：批 3 · P1-14 从裸字面量下沉为具名常量。
        /// 写 -100/-180 也只到此（**不会免费**）；放开下界是平衡决策，未拍板前不动（见 docs/参数契约.md）。
        /// </summary>
        public const float StaminaCostMinMultiplier = 0.1f;

        /// <summary>体力消耗乘率上限（3 = 最多 ×3，即 +200%）；与下限同一处 clamp。</summary>
        public const float StaminaCostMaxMultiplier = 3f;

        public static float ComputeStaminaCost(float baseCost, float staminaCostPct)
        {
            if (baseCost <= 0f) return 0f;
            float mult = Math.Clamp(1f + staminaCostPct / 100f, StaminaCostMinMultiplier, StaminaCostMaxMultiplier);
            return baseCost * mult;
        }

        public static float ComputeStaminaRegenMultiplier(float baseMultiplier, float staminaRegenPct)
        {
            // F5（2026-12-17）有限性护栏：任一输入或结果非有限 ⇒ 乘率按 1（正常有限值逐位不变）。
            float candidate = Math.Max(0.1f, baseMultiplier + staminaRegenPct / 100f);
            return FiniteGuardRules.SanitizeRegenMultiplier(baseMultiplier, staminaRegenPct, candidate);
        }

        // --------------------------------------------------------------------------------------------
        // 批 3 · S2 · P1-10：伤害转护盾（`apply_buff:stat=life_shield_pct`）
        // --------------------------------------------------------------------------------------------

        /// <summary>
        /// 转换率上限（%）：100% = 造成的伤害等量变盾。再高就是「打一刀回满」的口子，
        /// 与既有吸血口径（`LifestealPct` 无硬上限但盾另受 archetype 帽约束）保持一致：
        /// 真正兑现的上限在 `DdBuffs.CurrentCaps` 的 `ShieldMaxCap`（80/110/130% 最大生命），
        /// 本常量只拦住「写 1000% 这种明显误填」。
        /// </summary>
        public const float MaxLifeShieldPct = 100f;

        /// <summary>
        /// 伤害转盾的**纯函数**：本次伤害 × 转换百分比 / 100，钳在 [0, 伤害 × <see cref="MaxLifeShieldPct"/>]。
        /// <para>中性：伤害 ≤ 0 / 转换率 ≤ 0 / NaN ⇒ **0**（调用方据此短路，不建 0 量盾条目）。</para>
        /// <para>与吸血的区别（禁合并）：吸血 `SetHealth` 回血，本函数产出的是**护盾量**，
        /// 由 `DdBuffs.ApplyShield` 挂账（同源 `Refresh` 取大，不累加）；转换出的盾
        /// **不携带 `shield_max_cap`**（B2 降级裁决，见 docs/参数契约.md 挂账节）。</para>
        /// </summary>
        public static float ComputeLifeShield(float damage, float lifeShieldPct)
        {
            if (float.IsNaN(damage) || damage <= 0f) return 0f;
            if (float.IsNaN(lifeShieldPct) || lifeShieldPct <= 0f) return 0f;
            float pct = Math.Min(lifeShieldPct, MaxLifeShieldPct);
            return damage * pct / 100f;
        }

        // --------------------------------------------------------------------------------------------
        // 批 3 · S3 · P1-3：弩射击间隔豁免（`attack_interval_pct`）
        // --------------------------------------------------------------------------------------------

        /// <summary>射击间隔豁免上限（%）：100 = 连发（完全不写 s_crossbowNext）；再高按 100 处理。</summary>
        public const float MaxAttackIntervalPct = 100f;

        /// <summary>
        /// 弩射击间隔的**纯函数**：<c>baseInterval × (1 - pct/100)</c>，pct 钳 [0,100]；
        /// 返回 **0 = 豁免**（本发不写 <c>s_crossbowNext</c> = 连发）。
        /// 中性：baseInterval ≤ 0 / NaN / pct ≤ 0 ⇒ 原值（无豁免可给，也不发明延长）；pct 为 NaN ⇒ 0%（脏值不回负）。
        /// </summary>
        public static float ComputeAttackInterval(float baseInterval, float intervalPct)
        {
            if (float.IsNaN(baseInterval) || baseInterval <= 0f) return baseInterval;
            if (float.IsNaN(intervalPct) || intervalPct <= 0f) return baseInterval;
            float pct = Math.Min(intervalPct, MaxAttackIntervalPct);
            return baseInterval * (1f - pct / 100f);
        }

        // 工单 07：rested 式生命回复乘率（与 ComputeStaminaRegenMultiplier 同口径：base + pct / 100f，下限 0.1f）。
        // 只放大原版食物 / Rested 等已有基础回复倍率，绝不凭空补血。
        public static float ComputeHpRegenMultiplier(float baseMultiplier, float hpRegenPct)
        {
            float candidate = Math.Max(0.1f, baseMultiplier + hpRegenPct / 100f);
            return FiniteGuardRules.SanitizeRegenMultiplier(baseMultiplier, hpRegenPct, candidate);
        }

        // 工单 07：rested 式魂力回复乘率（同口径同下限；flat 加法兼容由消费端另加 StatusStat.SpiritRegen 项完成）。
        public static float ComputeSpiritRegenMultiplier(float baseMultiplier, float spiritRegenPct)
        {
            float candidate = Math.Max(0.1f, baseMultiplier + spiritRegenPct / 100f);
            return FiniteGuardRules.SanitizeRegenMultiplier(baseMultiplier, spiritRegenPct, candidate);
        }

        public static float ComputeSwimSpeed(float baseSwimSpeed, float swimSpeedPct)
        {
            return Math.Max(0.1f, baseSwimSpeed * Math.Max(0.1f, 1f + swimSpeedPct / 100f));
        }

        public static float ComputeStaggerMultiplier(float baseStaggerMultiplier, float staggerPct)
        {
            float baseVal = baseStaggerMultiplier > 0f ? baseStaggerMultiplier : 1f;
            return Math.Max(0.1f, baseVal * Math.Max(0.1f, 1f + staggerPct / 100f));
        }

        public static float ComputeKnockbackForce(float baseForce, float knockbackPct)
        {
            if (baseForce <= 0f) return 0f;
            return baseForce * Math.Max(0.1f, 1f + knockbackPct / 100f);
        }

        // 工单 06（M5）切片 C：防御甲真身减伤独立乘区（与抗性独立、不混算、不受 60% 抗性封顶）。
        // 真身期定档 ≤30%（TrueBodyRules.DefenseDamageTakenPct）；通用消费端 cap 50%（StatusLedger 无此封顶，消费端自钳）。
        public const float DamageTakenCapPct = 50f;

        public static float ComputeDamageTakenMultiplier(float damageTakenPct, float capPct = DamageTakenCapPct)
        {
            if (damageTakenPct <= 0f) return 1f;
            float clamped = Math.Min(Math.Max(0f, damageTakenPct), Math.Max(0f, capPct));
            return 1f - clamped / 100f;
        }

        // 工单 06（M5）切片 C：反伤百分比合计（被动 on_hit_taken 借用 ReflectPct + 真身账本 ReflectPct），
        // 合计后封顶 100%，避免反射伤害超过受击伤害。
        public static float CombineReflectPct(float passiveReflectPct, float statusReflectPct)
        {
            float total = Math.Max(0f, passiveReflectPct) + Math.Max(0f, statusReflectPct);
            return Math.Min(100f, total);
        }

        // 单5（技能名实对齐波）：反伤伤害结算。改前是宿主里手写的 `Mathf.Max(1f, incoming * pct / 100f)`，
        // 现在下沉纯函数：无百分比（账本/被动合计为 0）或零伤害来袭时不反（返回 0），否则保底 1 点伤害。
        //
        // 硬化 A3（测试硬化批，与 M8 攻速波 GAP-3 同族口径）：入参非有限值（NaN/±Inf）时返回 0——不反比反得离谱安全。
        // 改前 NaN 落进来两关都拦不住：`incomingTotal <= 0f` 对 NaN 为 false（跳过），`raw > ReflectMinDamage` 对 NaN
        // 也为 false（false 分支＝返回保底 1 点），于是「算不出来的伤害」被伪装成「算出了 1 点」，制造无来由的假反伤；
        // ±Inf 更糟，会直接把 Inf 写进攻击者血量。口径：非有限值一律视为「不成立的反伤」，返回 0 不结算。
        public const float ReflectMinDamage = 1f;

        public static float ComputeReflectDamage(float incomingTotal, float reflectPct)
        {
            if (float.IsNaN(incomingTotal) || float.IsInfinity(incomingTotal)) return 0f;
            if (float.IsNaN(reflectPct) || float.IsInfinity(reflectPct)) return 0f;
            if (incomingTotal <= 0f) return 0f;
            if (reflectPct <= 0f) return 0f;
            float raw = incomingTotal * (reflectPct / 100f);
            return raw > ReflectMinDamage ? raw : ReflectMinDamage;
        }

        public static float ComputeAffinityGain(float baseAmount, float affinityGainPct)
        {
            if (baseAmount <= 0f) return 0f;
            return baseAmount * Math.Max(0.1f, 1f + affinityGainPct / 100f);
        }

        public static float ComputeHorizontalDot(float fwdX, float fwdZ, float dirX, float dirZ)
        {
            float fLenSq = fwdX * fwdX + fwdZ * fwdZ;
            float dLenSq = dirX * dirX + dirZ * dirZ;
            if (fLenSq <= 1e-6f || dLenSq <= 1e-6f) return 0f;
            float invF = 1f / MathF.Sqrt(fLenSq);
            float invD = 1f / MathF.Sqrt(dLenSq);
            return (fwdX * invF) * (dirX * invD) + (fwdZ * invF) * (dirZ * invD);
        }

        public static float ComputeAnimatorSpeed(float atkSpeedPct, float atkSpeedCapPct, float tempoMul)
        {
            return ComputeAnimatorSpeed(atkSpeedPct, atkSpeedCapPct, tempoMul, 0f);
        }

        public static float ComputeAnimatorSpeed(float atkSpeedPct, float atkSpeedCapPct, float tempoMul, float attackSlowPct)
        {
            float cappedAtkPct = Math.Min(atkSpeedPct, Math.Max(0f, atkSpeedCapPct));
            float atkMul = Math.Max(0.3f, 1f + cappedAtkPct / 100f);
            float tMul = Math.Max(0.1f, tempoMul);
            float clampedSlow = Math.Clamp(attackSlowPct, 0f, 95f);
            float slowMul = 1f - clampedSlow / 100f;
            float minFloor = clampedSlow > 0f ? 0.05f : 0.2f;
            return Math.Clamp(atkMul * tMul * slowMul, minFloor, 4.0f);
        }

        /// <summary>
        /// 是否需要把合成结果写进 Animator.speed。
        /// 零合成值（无攻速增益、无临时变速、无攻速减益）＝ 完全交还原版：
        /// Valheim 原版 CharacterAnimEvent 只在非攻击状态下把 speed 复位 1f，攻击剪辑会经 AnimationEvent
        /// 调 CharacterAnimEvent.Speed(float) 自行提速；Mod 若在每个 fixed 步无条件写回 1.00，会把剪辑提速抹平，
        /// 导致攻击动作比原版慢。因此零合成值时不写，让原版自己管。
        /// 负攻速（如真身退出虚弱 -15/-20/-35）必须仍然写，故用绝对值判定。
        /// </summary>
        public static bool ShouldWriteAnimatorSpeed(float atkSpeedPct, float tempoMul, float attackSlowPct)
        {
            return Math.Abs(atkSpeedPct) > 0.01f
                || Math.Abs(tempoMul - 1f) > 0.001f
                || attackSlowPct > 0.01f;
        }

        /// <summary>
        /// 把合成乘率乘进原版攻击剪辑自己设定的速度（CharacterAnimEvent.Speed(float) 的 AnimationEvent 值），
        /// 而不是覆盖它：剪辑设 2.0、攻速乘率 1.09 ⇒ 实写 2.18（整段等比例加速）。
        /// 零合成值（含 NaN 直通口径）原样返回剪辑值，与 ShouldWriteAnimatorSpeed 单源一致。
        /// </summary>
        public static float ScaleClipSpeed(float clipSpeedScale, float atkSpeedPct, float atkSpeedCapPct, float tempoMul, float attackSlowPct)
        {
            if (!ShouldWriteAnimatorSpeed(atkSpeedPct, tempoMul, attackSlowPct)) return clipSpeedScale;
            return clipSpeedScale * ComputeAnimatorSpeed(atkSpeedPct, atkSpeedCapPct, tempoMul, attackSlowPct);
        }

        public static int EncodeSlowLevel(float slowPct)
        {
            if (float.IsNaN(slowPct) || slowPct <= 0f) return 0;
            float clamped = Math.Clamp(slowPct, 0f, 95f);
            int encoded = (int)Math.Round(clamped * 100f);
            return Math.Clamp(Math.Max(1, encoded), 1, 9500);
        }

        public static float DecodeSlowPct(int itemLevel)
        {
            return Math.Clamp(itemLevel / 100f, 0f, 95f);
        }

        public static float MergeDebuffPctAndExpiry(
            float existingPct,
            float existingUntil,
            float incomingPct,
            float incomingSeconds,
            float now,
            out float nextUntil)
        {
            bool existingAlive = existingUntil > now && existingPct > 0f;
            float basePct = existingAlive ? existingPct : 0f;
            float baseUntil = existingAlive ? existingUntil : 0f;

            if (incomingPct <= 0f || incomingSeconds <= 0f)
            {
                nextUntil = baseUntil;
                return basePct;
            }

            float candidateUntil = now + Math.Max(0.2f, incomingSeconds);
            nextUntil = Math.Max(baseUntil, candidateUntil);
            return Math.Max(basePct, incomingPct);
        }

        public static float EvaluatePlayerAttackMultiplier(
            StatusLedger ledger,
            float baseBonusPct,
            bool isSuppressed,
            float now,
            out float consumedNextPct,
            string excludeSourcePrefix = null)
        {
            consumedNextPct = 0f;
            if (isSuppressed) return 1f;

            // F2（附体增伤条件化）：excludeSourcePrefix 缺省 null ⇒ 转调 GetStat ⇒ 与改动前**逐位等价**；
            // 传 BeastFormRules.SourcePrefix（`form:beast:`）时只在 DamagePct 这一维跳过该来源：
            // 魂骨/词缀/技能 buff 的伤害加值与上限口径一律不动，NextAttackPct 等其它维不读本参数。
            float dmgPct = ledger != null
                ? ledger.GetStatExcludingSourcePrefix(StatusStat.DamagePct, excludeSourcePrefix, now)
                : 0f;
            // B 批（D-43 双算修复，2026-12-14）：本发**先读汇总、后扣次** —— 与上面的 DamagePct 完全同序
            // （M5·P0-7「先取值、后扣次 ⇒ 本发仍吃加成」）。汇总里已含「本发将被核销的那一层」，
            // 因此核销只负责把层用掉（副作用），**不再提供数值**。
            float nextAtkPct = ledger != null ? ledger.GetStat(StatusStat.NextAttackPct, now) : 0f;
            if (ledger != null)
            {
                // 仅诊断/观测：唯一生产调用点（CombatPatches 的出伤前缀）声明后不使用它。
                consumedNextPct = ledger.ConsumeCharge(StatusStat.NextAttackPct, now);
                // M5（P0-7）：damage_pct 的次数核销 = 本次**出伤事件**（先取值、后扣次 ⇒ 本发仍吃加成）。
                // 与 next_attack_pct 同口径：本函数只在本地玩家为攻击者的 Character.Damage 里跑 ⇒ 挥空不扣次。
                SkillChargeRules.TryConsumeFor(ledger, StatusStat.DamagePct, SkillChargeTrigger.OutgoingAttack, now);
            }
            // **加回即双算**：consumedNextPct 不得出现在本行 —— 汇总已含该层，再加一次就是同一条目算两遍
            // （实测：next_attack_pct 次数=3 / 值=60 会得 220 而非 160；damage_pct 因顺序相反从不双算）。
            float totalPct = baseBonusPct + dmgPct + nextAtkPct;
            return Math.Max(0.05f, 1f + totalPct / 100f);
        }

        // m8-flatmitigation：固定减伤的零除保护（总伤极小时不让 ε 反向放大减免；总伤 > N 时除法精确）。
        // m8-cleanup：public → private（零外部消费——本波全仓复核，宿主与测试都不引用该常量）。
        private const float FlatMitigationEpsilon = 1e-4f;

        /// <summary>
        /// 固定减伤（<see cref="StatusStat.DamageTakenFlat"/>）的**等比缩放因子**：
        /// <c>scale = max(0, 总伤 − N) / max(总伤, ε)</c>。
        /// <para>· N ≤ 0 ⇒ 1（无减伤，零影响）；总伤 ≤ N ⇒ 0（整份伤害归零，含各分量）。</para>
        /// <para>· 多类型伤害共用**同一个** scale ⇒ 各分量同比例缩小，伤害类型分布不变
        ///   （保分布；禁「按分量依次扣」那种先扣物理、后扣元素的偏袒口径）。</para>
        /// <para>· 非有限入参（NaN/±Inf）⇒ 1（不结算，绝不把 Inf/NaN 乘进伤害分量）；与 ComputeReflectDamage 同口径。</para>
        /// </summary>
        public static float ComputeFlatMitigationScale(float totalDamage, float flatReduction)
        {
            if (float.IsNaN(totalDamage) || float.IsInfinity(totalDamage)) return 1f;
            if (float.IsNaN(flatReduction) || float.IsInfinity(flatReduction)) return 1f;
            float total = Math.Max(0f, totalDamage);
            float flat = Math.Max(0f, flatReduction);
            if (flat <= 0f) return 1f;
            if (total <= flat) return 0f;
            return (total - flat) / Math.Max(total, FlatMitigationEpsilon);
        }

        public static IncomingDamagePacket ApplyDefenseMitigationBeforeShield(
            IncomingDamagePacket packet,
            StatusLedger ledger,
            PlayerDefenseProfile profile,
            bool isBlocking,
            float now,
            out bool parried,
            out float counterDamage,
            // C 波 · S3 · C8：诊断探针（`dd_resistcap`）专用开关。**默认可消费**，只有只读探针传 false——
            // 否则一条「看看我抗性封顶多少」的调试命令会白喰掉玩家一层保命（它就是真实管道，
            // 而免伤层是管道里第一个“有副作用”的步骤；既有 parry 分支因探针传 isBlocking:false 天然不碰）。
            bool consumeHitImmune = true)
        {
            parried = false;
            counterDamage = 0f;

            var p = profile ?? new PlayerDefenseProfile();
            var caps = new StatusCaps { ResistCapPct = p.ResistCapPct };

            // 0. 必弹反消费与反击（**全清分支**：命中即整份伤害归零且不再进任何减伤步骤——
            //    它是「事件」而不是「减伤层」；固定减伤等步骤放在它之后，弹反那次不必赊算一遍缩放）。
            // 门槛用 `HasActiveStat`（不是 `HasActiveCharge`，积分-d 单 1a）：parry 现在有两种形态——
            //   ① 写了 `attack_charges` ⇒ 次数型条目（Q4 次数型，如 W04_A07a/受击反应四行），每次格挡扣 1 次；
            //   ② 不写 ⇒ 非次数型 duration 窗口（如 W18_A02a「领域 8 秒格挡必弹反」）——
            //      本谓词只看「条目还在不在」，核销仍走 `ConsumeCharge`，而 `TryConsumeCharge` 对非次数型
            //      条目（`!e.IsChargeBased`）直接跳过 ⇒ 期间**每次格挡都弹反**、不限次数，到期 Tick 即清。
            // 归属/语义都不变：CounterAttack 子支仍按次数型闭集（下面的 HasActiveCharge/ConsumeCharge 不动）。
            if (isBlocking && ledger != null && ledger.HasActiveStat(StatusStat.Parry, now))
            {
                ledger.ConsumeCharge(StatusStat.Parry, now);
                parried = true;
                if (ledger.HasActiveCharge(StatusStat.CounterAttack, now))
                {
                    counterDamage = ledger.ConsumeCharge(StatusStat.CounterAttack, now);
                }
                return default(IncomingDamagePacket);
            }

            // 0.5 C 波 · S3 · C8（闪身步）：一次性受击免伤层（`HitImmune`）——**任意伤害整份归零**并核销 1 层。
            // 两道顺序锁（规格 §8.6 锁②，两向都有实战后果）：
            //   **必须在弹反之后**：弹反是「事件」（命中即整份归零），若先扣免疫层就是「白扣一层保命」；
            //   **必须在固定减伤之前**：免疫层若排在 flat 之后，flat 会先把伤害吃掉一部分再扣层，
            //   作者的「免一次」变成了「免一次但本来也不疼」，而且层数无从追回。
            // 语义上本支与弹反的区别：弹反是判定结果（不消耗保命资源），本支是**资源**（一层换一次归零）。
            // 无条目 / 层已用尽 ⇒ 本支不进入（`HasActiveCharge` 只看次数型条目的 Charges>0）⇒ 逐位旧行为、零开销。
            if (consumeHitImmune && ledger != null && ledger.HasActiveCharge(StatusStat.HitImmune, now))
            {
                // 核销与归零必须同生同灭：`TryConsumeFor` 内含「本维归属」自检（ShouldConsume），
                // 归属表被误改时它返回 false ⇒ **不归零**（退回旧行为），而不是「白白免伤且永不扣层」。
                if (SkillChargeRules.TryConsumeFor(ledger, StatusStat.HitImmune, SkillChargeTrigger.IncomingHit, now))
                {
                    return default(IncomingDamagePacket);
                }
            }

            // 1. 固定减伤（DamageTakenFlat）：在任何抗性/护甲/格挡**之前**先按点数抵扣总伤，再等比缩放全部分量。
            //    scale = max(0, 总伤 − N) / max(总伤, ε)；总伤 ≤ N ⇒ 整份伤害归零（含各分量）。
            //    为什么必须等比缩放（而不是按分量依次扣）：多类型伤害（如 30 斩 + 20 霜）若依次扣，
            //    先扣的物理分量会把 N 吃光、霜伤一点不少 ⇒ 减伤强度随伤害分布漂移（偏袒物理）。
            //    代价：N 是「总伤量级的点数」，不是每个分量各扣 N。
            //    顺序后果：本步削的是**原始伤害**，先于抗性 60% 封顶与格挡 cut；副作用 = 各分量等比削小，
            //    原版踉跄条（Stagger）累积同步减轻。
            var d = packet;
            if (ledger != null)
            {
                float flat = ledger.GetStat(StatusStat.DamageTakenFlat, now);
                // 单一门禁（m8-cleanup 收敛固定减伤波 m-6 同族双重门禁）：宿主不再预判 if (flat > 0f)，
                // 「平/负值不结算」统一由 ComputeFlatMitigationScale 的 flat <= 0f ⇒ 1f 裁决，
                // 同一语义只留一处（宿主若再拷一份，两处将来改一边就会静默偏移）。
                float ratio = ComputeFlatMitigationScale(d.TotalDamage, flat);
                if (ratio <= 0f) d = default(IncomingDamagePacket);
                else if (ratio < 1f) d.ScaleAll(ratio);
            }

            float capFrac = BalanceClampRules.ResistCapFraction(p.ResistCapPct);
            float statusPhysRes = ledger != null ? ledger.GetStat(StatusStat.PhysResPct, now, caps) : 0f;
            float statusElemRes = ledger != null ? ledger.GetStat(StatusStat.ElemResPct, now, caps) : 0f;
            float statusFireRes = ledger != null ? ledger.GetStat(StatusStat.FireResPct, now, caps) : 0f;
            float statusFrostRes = ledger != null ? ledger.GetStat(StatusStat.FrostResPct, now, caps) : 0f;
            float statusLightningRes = ledger != null ? ledger.GetStat(StatusStat.LightningResPct, now, caps) : 0f;
            float statusPoisonRes = ledger != null ? ledger.GetStat(StatusStat.PoisonResPct, now, caps) : 0f;

            // 2. 8 系分类抗性（词缀 + 被动 + 魂骨 + 状态 + **全抗**，同层相加后统一受 ResCap 封顶）
            //    全抗并入八系同层相加（2026-12-30 尘拍板）：旧口径把全抗另乘一层 (1-全抗) ⇒ 单系 60% + 全抗 30%
            //    实际免伤 1-(1-0.6)(1-0.3)=72%（超过 60% 上限）；现口径 8 系各系 = 单系通道 + 物理/元素通道 + 全抗，
            //    一起相加后只吃一道 capFrac 封顶（60% / 70%），上限是硬顶而非「每层各封一次」。
            //    resAllTotal = 魂骨全抗（profile.PassiveOrBoneResAllPct）+ 账本全抗（被动/状态，GetStat 自带本系封顶）。
            float statusResAll = ledger != null ? ledger.GetStat(StatusStat.ResAllPct, now, caps) : 0f;
            float resAllTotal = p.PassiveOrBoneResAllPct + statusResAll;

            d.Blunt *= 1f - Math.Min(capFrac, Math.Max(0f, (p.ResBluntPct + statusPhysRes + resAllTotal) / 100f));
            d.Slash *= 1f - Math.Min(capFrac, Math.Max(0f, (p.ResSlashPct + statusPhysRes + resAllTotal) / 100f));
            d.Pierce *= 1f - Math.Min(capFrac, Math.Max(0f, (p.ResPiercePct + statusPhysRes + resAllTotal) / 100f));
            d.Chop *= 1f - Math.Min(capFrac, Math.Max(0f, (p.ResChopPct + statusPhysRes + resAllTotal) / 100f));

            d.Fire *= 1f - Math.Min(capFrac, Math.Max(0f, (p.ResFirePct + statusElemRes + statusFireRes + resAllTotal) / 100f));
            d.Frost *= 1f - Math.Min(capFrac, Math.Max(0f, (p.ResFrostPct + statusElemRes + statusFrostRes + resAllTotal) / 100f));
            d.Lightning *= 1f - Math.Min(capFrac, Math.Max(0f, (p.ResLightningPct + statusElemRes + statusLightningRes + resAllTotal) / 100f));
            d.Poison *= 1f - Math.Min(capFrac, Math.Max(0f, (p.ResPoisonPct + statusElemRes + statusPoisonRes + resAllTotal) / 100f));

            // 3. 真身减伤独立乘区（工单 06 切片 C）：在抗性之后、格挡之前，乘 (1 - min(DamageTakenPct, cap)/100)。
            // 与抗性（含已并入八系的全抗）独立不混算，不受抗性 60% 封顶（真身期 ≤30%，消费端 cap 50%）。
            // （原步骤 3「全抗独立乘区」已并入步骤 2 同层相加，步骤号顺延。）
            float damageTakenPct = ledger != null ? ledger.GetStat(StatusStat.DamageTakenPct, now) : 0f;
            if (damageTakenPct > 0f)
            {
                d.ScaleAll(ComputeDamageTakenMultiplier(damageTakenPct));
            }

            // 4. 铁壁格挡值减伤 + 被动格挡减伤百分比（block_reduce_pct）
            if (isBlocking && ledger != null)
            {
                float blockVal = ledger.GetStat(StatusStat.BlockValueFlat, now, caps);
                if (blockVal > 0f)
                {
                    float cut = Math.Clamp(blockVal / (blockVal + 1000f), 0f, 0.9f);
                    d.ScaleAll(1f - cut);
                }
                float blockReducePct = ledger.GetStat(StatusStat.BlockReducePct, now, caps);
                if (blockReducePct > 0f)
                {
                    float reduceFrac = Math.Clamp(blockReducePct / 100f, 0f, 0.9f);
                    d.ScaleAll(1f - reduceFrac);
                }
            }

            return d;
        }

        public static PlayerDefenseOutcome ResolveIncomingPlayerHit(
            IncomingDamagePacket packet,
            StatusLedger ledger,
            PlayerDefenseProfile profile,
            bool isBlocking,
            float now,
            out bool parried,
            out float counterDamage)
        {
            var mitigated = ApplyDefenseMitigationBeforeShield(
                packet, ledger, profile, isBlocking, now, out parried, out counterDamage);

            float postMitigation = mitigated.TotalDamage;
            if (parried || postMitigation <= 0f || ledger == null)
            {
                float shieldLeft = ledger != null ? ledger.GetStat(StatusStat.ShieldHP, now) : 0f;
                return new PlayerDefenseOutcome(mitigated, postMitigation, 0f, postMitigation, shieldLeft);
            }

            // 5. 先扣 ShieldHP 护盾池再扣真实生命
            var absorb = ledger.AbsorbWithShield(postMitigation, now);
            var afterShield = mitigated;
            if (absorb.RemainingDamage <= 0f)
            {
                afterShield = default(IncomingDamagePacket);
            }
            else if (postMitigation > 0f && absorb.Absorbed > 0f)
            {
                afterShield.ScaleAll(absorb.RemainingDamage / postMitigation);
            }

            return new PlayerDefenseOutcome(
                afterShield,
                postMitigation,
                absorb.Absorbed,
                absorb.RemainingDamage,
                absorb.RemainingShield);
        }
    }
}
