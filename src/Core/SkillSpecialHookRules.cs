using System;

namespace DouluoDalu
{
    // ============================================================================================
    // 工单 05 扩展钩子的**纯核心规则层**（零 Unity / BepInEx / Harmony / Jotunn 引用）。
    // 本文件收口「战斗侧」三个钩子：
    //   * `spawn_obstacle`     → BoneWallRules（物理骨墙：落点安全距 / 寿命 / 可击破血量）
    //   * `ally_damage_share`  → AllyDamageShareRules（生命链接：分摊比例 / 单人降级 / 防递归）
    //   * `death_ward_seal`    → DeathWardRules（死志护印：10 秒护印 + 一次致死免疫 + 反爆标记）
    // 宿主层只负责把 Unity 的 Vector3 / HitData / StatusLedger 翻译成这里的入参与出参。
    // ============================================================================================

    /// <summary>
    /// 骨墙落点解析结果。<see cref="DdVec3"/> 只带 Y 高度占位，宿主仍需在落点向下打射线贴地；
    /// 本结构只保证「水平落点」与「朝向」是物理安全的。
    /// </summary>
    public readonly struct BoneWallPlacement
    {
        public BoneWallPlacement(
            DdVec3 position,
            float facingYawDegrees,
            float horizontalDistanceFromCaster,
            bool pushedOutOfCaster,
            bool distanceClamped,
            bool isValid,
            string rejectReason)
        {
            Position = position;
            FacingYawDegrees = facingYawDegrees;
            HorizontalDistanceFromCaster = horizontalDistanceFromCaster;
            PushedOutOfCaster = pushedOutOfCaster;
            DistanceClamped = distanceClamped;
            IsValid = isValid;
            RejectReason = rejectReason ?? "";
        }

        /// <summary>最终落点：XZ 已钳制，Y 为宿主贴地射线的输入高度。</summary>
        public DdVec3 Position { get; }

        /// <summary>骨墙朝向（水平 yaw，度）：与 Unity <c>Quaternion.Euler(0, yaw, 0)</c> 同口径。</summary>
        public float FacingYawDegrees { get; }

        /// <summary>落点到施法者的水平距离（米）。</summary>
        public float HorizontalDistanceFromCaster { get; }

        /// <summary>是否触发了「避开施法者脚下」的最小安全距推出。</summary>
        public bool PushedOutOfCaster { get; }

        /// <summary>是否触发了最大施法距离截断。</summary>
        public bool DistanceClamped { get; }

        /// <summary>是否可施放；false 时 <see cref="RejectReason"/> 给出拒绝原因。</summary>
        public bool IsValid { get; }

        /// <summary>拒绝原因键（有效时为空串）。</summary>
        public string RejectReason { get; }
    }

    /// <summary>
    /// 物理骨墙（`special_handler = spawn_obstacle`，B10 / B28）的纯规则：
    /// 最大施法距离、避开施法者脚下的最小安全距、6~8 秒寿命窗口与可被攻击击破的血量曲线。
    /// </summary>
    public static class BoneWallRules
    {
        /// <summary>默认最大施法距离（米）：落点距施法者的**水平**距离硬上限。</summary>
        public const float MaxCastDistance = 18f;

        /// <summary>配置可覆盖的最大施法距离硬上限（米）：防止配置写歪变成全图施法。</summary>
        public const float MaxConfigurableCastDistance = 40f;

        /// <summary>最小安全距离（米）：落点距施法者水平距离小于它时必须沿前向推出，防把自己封死。</summary>
        public const float MinSafeDistanceFromCaster = 2f;

        /// <summary>骨墙寿命下限（秒）。</summary>
        public const float MinLifetimeSeconds = 6f;

        /// <summary>骨墙寿命上限（秒）。</summary>
        public const float MaxLifetimeSeconds = 8f;

        /// <summary>骨墙默认寿命（秒）。</summary>
        public const float DefaultLifetimeSeconds = 7f;

        /// <summary>骨墙基础血量（0 级 0 环 1 倍年份）。</summary>
        public const float BaseHp = 120f;

        /// <summary>每级追加血量：让高等级骨墙多挨几刀，但仍是「可被击破」的量级。</summary>
        public const float HpPerLevel = 12f;

        /// <summary>每吸收一环追加的血量百分比（6%）。</summary>
        public const float HpPerRingPct = 0.06f;

        /// <summary>骨墙血量硬上限：即使配置/等级写歪也不允许出现打不动的墙。</summary>
        public const int MaxBoneWallHp = 5000;

        /// <summary>施法者坐标非法（NaN / Infinity）。</summary>
        public const string RejectCasterNotFinite = "caster-not-finite";

        /// <summary>瞄准点坐标非法（NaN / Infinity）。</summary>
        public const string RejectAimNotFinite = "aim-not-finite";

        private const float Epsilon = 1e-4f;

        /// <summary>
        /// 把配置的「最大施法距离」收口成合法值：0 / NaN → 默认 18m；
        /// 小于最小安全距 → 抬到 2m；超过 40m → 压到硬上限。
        /// </summary>
        public static float ResolveMaxCastDistance(float configured)
        {
            if (float.IsNaN(configured) || configured <= 0f) return MaxCastDistance;
            if (float.IsPositiveInfinity(configured)) return MaxConfigurableCastDistance;
            return Math.Clamp(configured, MinSafeDistanceFromCaster, MaxConfigurableCastDistance);
        }

        /// <summary>寿命严钳在 6~8 秒；未配置或非法值回落默认 7 秒。</summary>
        public static float ClampLifetime(float requestedSeconds)
        {
            if (float.IsNaN(requestedSeconds) || requestedSeconds <= 0f) return DefaultLifetimeSeconds;
            return Math.Clamp(requestedSeconds, MinLifetimeSeconds, MaxLifetimeSeconds);
        }

        /// <summary>
        /// 解析骨墙落点：
        /// 1. 水平距离超过 <paramref name="maxDist"/> 时沿瞄准方向截断（<see cref="BoneWallPlacement.DistanceClamped"/>）；
        /// 2. 水平距离小于 <paramref name="minSafeDist"/> 时沿**施法者前向**推出到安全距
        ///    （前向退化则用瞄准方向，再退化用 +Z），避免把骨墙糊在自己脚下卡死；
        /// 3. 绝不产出 NaN：非有限入参直接判为不可施放。
        /// </summary>
        public static BoneWallPlacement ResolvePlacement(
            DdVec3 casterPos,
            DdVec3 casterForward,
            DdVec3 aimPos,
            float maxDist,
            float minSafeDist)
        {
            if (!IsFinite(casterPos)) return Reject(RejectCasterNotFinite);
            if (!IsFinite(aimPos)) return Reject(RejectAimNotFinite);

            float maxDistance = float.IsNaN(maxDist) || maxDist <= 0f ? MaxCastDistance : Math.Min(maxDist, MaxConfigurableCastDistance);
            float safeDistance = float.IsNaN(minSafeDist) || minSafeDist <= 0f ? MinSafeDistanceFromCaster : minSafeDist;
            // 最小安全距不允许突破最大施法距离（配置互斥时的兜底）
            safeDistance = Math.Min(safeDistance, maxDistance);

            float dx = aimPos.X - casterPos.X;
            float dz = aimPos.Z - casterPos.Z;
            float aimDistance = MathF.Sqrt(dx * dx + dz * dz);

            DdVec3 direction;
            float distance;
            bool pushedOut;
            float y;

            if (aimDistance < safeDistance)
            {
                // 防卡死：沿施法者前向（再退瞄准方向，再退 +Z）推出到最小安全距
                direction = casterForward.NormalizedHorizontal();
                if (direction.IsZero) direction = new DdVec3(dx, 0f, dz).NormalizedHorizontal();
                if (direction.IsZero) direction = new DdVec3(0f, 0f, 1f);
                distance = safeDistance;
                pushedOut = true;
                y = casterPos.Y; // 推出后的地面高度未知，交给宿主贴地射线重新取
            }
            else
            {
                direction = new DdVec3(dx / aimDistance, 0f, dz / aimDistance);
                distance = Math.Min(aimDistance, maxDistance);
                pushedOut = false;
                y = aimPos.Y;
            }

            bool clamped = aimDistance > maxDistance + Epsilon;
            float endX = casterPos.X + direction.X * distance;
            float endZ = casterPos.Z + direction.Z * distance;
            float yaw = MathF.Atan2(direction.X, direction.Z) * (180f / MathF.PI);

            return new BoneWallPlacement(
                new DdVec3(endX, y, endZ),
                yaw,
                distance,
                pushedOut,
                clamped,
                true,
                "");
        }

        /// <summary>两个落点之间的水平距离（米）。</summary>
        public static float HorizontalDistance(DdVec3 a, DdVec3 b)
        {
            return DdVec3.HorizontalDistance(a, b);
        }

        /// <summary>
        /// 可被攻击击破的血量曲线：基础 120 + 每级 12，再乘「环数 6%/环」与年份系数，
        /// 结果恒 <c>&gt; 0</c> 且不超过 <see cref="MaxBoneWallHp"/>。
        /// </summary>
        public static int ComputeBoneWallHp(int playerLevel, int ringsAbsorbed, float yearMultiplier)
        {
            int level = Math.Max(0, playerLevel);
            int rings = Math.Max(0, ringsAbsorbed);
            float year = float.IsNaN(yearMultiplier) || yearMultiplier <= 0f ? 1f : Math.Min(yearMultiplier, 5f);

            double ringScale = 1d + HpPerRingPct * rings;
            double raw = (BaseHp + (double)HpPerLevel * level) * ringScale * year;
            double clamped = Math.Clamp(raw, 1d, MaxBoneWallHp);
            return (int)Math.Round(clamped, MidpointRounding.AwayFromZero);
        }

        private static bool IsFinite(DdVec3 v)
        {
            return !float.IsNaN(v.X) && !float.IsInfinity(v.X)
                && !float.IsNaN(v.Y) && !float.IsInfinity(v.Y)
                && !float.IsNaN(v.Z) && !float.IsInfinity(v.Z);
        }

        private static BoneWallPlacement Reject(string reason)
        {
            return new BoneWallPlacement(DdVec3.Zero, 0f, 0f, false, false, false, reason);
        }
    }

    /// <summary>生命链接的施放形态：正常分摊、单人降级、或完全不放（目标时长为零）。</summary>
    public enum AllyShareMode
    {
        /// <summary>不放技能（时长为 0 / 非法）。</summary>
        None,
        /// <summary>正常分摊：半径内存在非 PvP 队友。</summary>
        ShareWithAlly,
        /// <summary>单人降级：自身等比例减伤 + 等额护盾。</summary>
        SelfGuard
    }

    /// <summary>生命链接（`ally_damage_share`）的施放计划。</summary>
    public readonly struct AllySharePlan
    {
        public AllySharePlan(AllyShareMode mode, float shareRatio, float selfDamageReductionPct, float selfShieldHp, float durationSeconds)
        {
            Mode = mode;
            ShareRatio = shareRatio;
            SelfDamageReductionPct = selfDamageReductionPct;
            SelfShieldHp = selfShieldHp;
            DurationSeconds = durationSeconds;
        }

        public AllyShareMode Mode { get; }

        /// <summary>钳制后的分摊比例（0~0.75）。</summary>
        public float ShareRatio { get; }

        /// <summary>降级时的自身减伤百分比（= 分摊比例 × 100）。</summary>
        public float SelfDamageReductionPct { get; }

        /// <summary>降级时的等额护盾血量（= 分摊比例 × 最大生命）。</summary>
        public float SelfShieldHp { get; }

        public float DurationSeconds { get; }

        public bool IsDegraded { get { return Mode == AllyShareMode.SelfGuard; } }
    }

    /// <summary>一次伤害转移的结算结果（队友自留 + 分摊者代受）。</summary>
    public readonly struct DamageShareSplit
    {
        public DamageShareSplit(float victimDamage, float sharedDamage, bool redirected, int nextDepth)
        {
            VictimDamage = victimDamage;
            SharedDamage = sharedDamage;
            Redirected = redirected;
            NextDepth = nextDepth;
        }

        /// <summary>受击队友自己承担的伤害。</summary>
        public float VictimDamage { get; }

        /// <summary>转移给分摊者的伤害。</summary>
        public float SharedDamage { get; }

        /// <summary>本次是否真的发生了转嫁（递归守卫关闭时为 false）。</summary>
        public bool Redirected { get; }

        /// <summary>下一次转嫁应携带的深度（未转嫁时保持不变）。</summary>
        public int NextDepth { get; }
    }

    /// <summary>
    /// 生命链接（`ally_damage_share`）的纯规则：
    /// 有合格队友时按比例分摊队友所受伤害；单人或周围无队友时**自动降级**为
    /// 自身等比例减伤 + 等额护盾，确保单人游玩绝不浪费技能槽。
    /// </summary>
    public static class AllyDamageShareRules
    {
        /// <summary>默认分摊比例（35%）。</summary>
        public const float DefaultShareRatio = 0.35f;

        /// <summary>分摊比例上限（75%）：再多就会变成「一个队友替另一个队友抗几乎全部伤害」。</summary>
        public const float MaxShareRatio = 0.75f;

        /// <summary>默认链接半径（米）。</summary>
        public const float DefaultRadiusMeters = 15f;

        /// <summary>
        /// 最大转嫁深度：只允许转嫁一层。
        /// A 保护 B、B 又保护 A 时，深度 1 之后绝不再转，从根上断开互相分摊的死循环。
        /// </summary>
        public const int MaxShareDepth = 1;

        /// <summary>把分摊比例钳到 (0, 0.75]：非法/未配置值回落到默认 35%，绝不产生「分摊 0 伤害」的空技能。</summary>
        public static float ClampShareRatio(float shareRatio)
        {
            if (float.IsNaN(shareRatio) || shareRatio <= 0f) return DefaultShareRatio;
            if (float.IsPositiveInfinity(shareRatio)) return MaxShareRatio;
            return Math.Min(shareRatio, MaxShareRatio);
        }

        /// <summary>队友是否具备「被分摊」资格：活着、非 PvP 敌对、且在半径内。</summary>
        public static bool IsEligibleAlly(bool casterPvpEnabled, bool allyPvpEnabled, bool allyDead, float distanceMeters, float radiusMeters)
        {
            if (allyDead) return false;
            if (float.IsNaN(distanceMeters)) return false;
            if (!CoopRules.AreFriendly(casterPvpEnabled, allyPvpEnabled)) return false;

            float radius = float.IsNaN(radiusMeters) || radiusMeters <= 0f ? DefaultRadiusMeters : radiusMeters;
            return distanceMeters <= radius;
        }

        /// <summary>
        /// 施放瞬间决定形态：半径内有合格队友 → 正常分摊；否则 → 自身降级保护。
        /// 时长为零/非法时不施放（返回 <see cref="AllyShareMode.None"/>）。
        /// </summary>
        public static AllySharePlan EvaluateCastMode(bool hasFriendlyAlliesInRange, float shareRatio, float durationSeconds, float maxHealth)
        {
            float duration = NormalizeDuration(durationSeconds);
            if (duration <= 0f) return new AllySharePlan(AllyShareMode.None, 0f, 0f, 0f, 0f);

            float ratio = ClampShareRatio(shareRatio);
            if (hasFriendlyAlliesInRange)
            {
                return new AllySharePlan(AllyShareMode.ShareWithAlly, ratio, 0f, 0f, duration);
            }

            float health = float.IsNaN(maxHealth) || maxHealth < 0f ? 0f : maxHealth;
            return new AllySharePlan(AllyShareMode.SelfGuard, ratio, ratio * 100f, ratio * health, duration);
        }

        /// <summary>
        /// 结算一次来袭伤害：按比例把 <paramref name="shareRatio"/> 转给分摊者。
        /// <paramref name="shareDepth"/> 达到 <see cref="MaxShareDepth"/> 时直接不转嫁（队友全额自受），
        /// 这是护盾/护主链路的递归熔断点。
        /// </summary>
        public static DamageShareSplit SplitIncomingDamage(float incomingDamage, float shareRatio, int shareDepth)
        {
            if (float.IsNaN(incomingDamage) || incomingDamage <= 0f)
            {
                return new DamageShareSplit(0f, 0f, false, Math.Max(0, shareDepth));
            }

            int depth = Math.Max(0, shareDepth);
            if (depth >= MaxShareDepth) return new DamageShareSplit(incomingDamage, 0f, false, depth);

            float ratio = ClampShareRatio(shareRatio);
            float shared = incomingDamage * ratio;
            return new DamageShareSplit(incomingDamage - shared, shared, true, depth + 1);
        }

        private static float NormalizeDuration(float durationSeconds)
        {
            if (float.IsNaN(durationSeconds) || durationSeconds <= 0f) return 0f;
            return durationSeconds;
        }
    }

    /// <summary>一次致命伤拦截的结算结果。</summary>
    public readonly struct DeathWardOutcome
    {
        public DeathWardOutcome(bool triggered, bool consumedCharge, float appliedDamage, float absorbedDamage, float remainingHp, bool triggerCounterExplosion)
        {
            Triggered = triggered;
            ConsumedCharge = consumedCharge;
            AppliedDamage = appliedDamage;
            AbsorbedDamage = absorbedDamage;
            RemainingHp = remainingHp;
            TriggerCounterExplosion = triggerCounterExplosion;
        }

        /// <summary>是否拦下了一次致命伤。</summary>
        public bool Triggered { get; }

        /// <summary>是否核销了 1 次护印（只在真正拦截时为 true）。</summary>
        public bool ConsumedCharge { get; }

        /// <summary>实际扣血（拦截时只扣到「剩 1 血」，不会清零）。</summary>
        public float AppliedDamage { get; }

        /// <summary>被护印吃掉的伤害（= 原伤害 - 实际扣血）。</summary>
        public float AbsorbedDamage { get; }

        /// <summary>结算后血量：拦截时恒为 <see cref="DeathWardRules.MinGuaranteedHp"/>。</summary>
        public float RemainingHp { get; }

        /// <summary>是否需要触发强力反爆。</summary>
        public bool TriggerCounterExplosion { get; }
    }

    /// <summary>
    /// 死志护印（`special_handler = death_ward_seal`）的纯规则：
    /// 10 秒护印、仅免疫**一次**致命伤、拦截后保底 1 血并标记反爆。
    /// 判定输入是「护盾吸收之后」的残留伤害，因此盾量足够时不会白吃护印。
    /// </summary>
    public static class DeathWardRules
    {
        /// <summary>护印持续时长（秒）。</summary>
        public const float DefaultDurationSeconds = 10f;

        /// <summary>护印次数：一次致命伤就核销完毕。</summary>
        public const int DefaultCharges = 1;

        /// <summary>拦截后保底血量。</summary>
        public const float MinGuaranteedHp = 1f;

        /// <summary>是否应该拦截：已有护印次数 + 人还活着 + 本次伤害确实致命（<c>&gt;= 当前血量</c>）。</summary>
        public static bool ShouldTrigger(bool hasActiveCharge, float currentHp, float incomingDamage)
        {
            if (!hasActiveCharge) return false;
            if (float.IsNaN(currentHp) || float.IsNaN(incomingDamage)) return false;
            if (currentHp <= 0f) return false;
            if (incomingDamage <= 0f) return false;
            return incomingDamage >= currentHp;
        }

        /// <summary>
        /// 结算一次伤害：致命伤且护印可用 → 核销 1 次 + 保底 1 血 + 标记反爆；
        /// 非致命伤 → 不消耗护印、不反爆；无护印 → 原样承受。
        /// </summary>
        public static DeathWardOutcome TryTriggerLethalSave(bool hasActiveCharge, float currentHp, float incomingDamage)
        {
            float hp = float.IsNaN(currentHp) ? 0f : Math.Max(0f, currentHp);
            float incoming = float.IsNaN(incomingDamage) ? 0f : Math.Max(0f, incomingDamage);

            if (ShouldTrigger(hasActiveCharge, hp, incoming))
            {
                // 护印只吃掉「会把血打到 1 以下」的那部分，结果血量恰好 = 1
                float applied = Math.Max(0f, hp - MinGuaranteedHp);
                float guaranteedHp = hp - applied;
                if (guaranteedHp < MinGuaranteedHp) guaranteedHp = MinGuaranteedHp;
                return new DeathWardOutcome(true, true, applied, incoming - applied, guaranteedHp, true);
            }

            float remaining = Math.Max(0f, hp - incoming);
            return new DeathWardOutcome(false, false, incoming, 0f, remaining, false);
        }

        /// <summary>构造挂到 <see cref="StatusLedger"/> 的护印请求：<see cref="StatusStat.DeathWard"/> + 1 次 + 10 秒。</summary>
        public static StatusRequest CreateWardStatusRequest(string sourceKey, string displayName, string sourceLabel)
        {
            return new StatusRequest
            {
                SourceKey = sourceKey ?? "",
                DisplayName = displayName ?? "死志护印",
                SourceLabel = sourceLabel ?? "",
                Stat = StatusStat.DeathWard,
                Value = MinGuaranteedHp,
                Duration = DefaultDurationSeconds,
                Charges = DefaultCharges
            };
        }
    }
}
