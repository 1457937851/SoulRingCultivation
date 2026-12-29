using System;

namespace DouluoDalu
{
    // ============================================================================================
    // 联机表现 C · Boss 真身视觉补充批：模板招近战/范围「命中火花」远端同步判据单源（零 Unity）。
    //
    // 只覆盖「近战/范围」（MonsterAttackKind.Horizontal/Vertical/Area —— 走原版 DoMeleeAttack /
    // DoAreaAttack 在本机对每个 Character 调 Character.Damage 结算）；投射物/非攻击不发
    // （远程弹体已由原版 ZDO 载体可见，非攻击无命中）。每段结算（BeastAttackRuntime.Fire 的一次
    // Begin..End）最多 MaxSparksPerSegment 包 + 同段内 DedupeRadiusMeters 去重，防 AoE 刷屏。
    // ============================================================================================
    public static class TemplateAttackHitFxRules
    {
        /// <summary>每段（一次 Fire 结算窗口）最多发几包（合计上限，多了静默丢）。</summary>
        public const int MaxSparksPerSegment = 3;
        /// <summary>同段内两包火花的最小间距（米）；距离平方小于它则判重。</summary>
        public const float DedupeRadiusMeters = 0.5f;
        /// <summary>命中点缺失（零向量）时回落到受害者位置 + 该抬升（米）。</summary>
        public const float FallbackHitYOffsetMeters = 0.7f;
        /// <summary>远端重建的 fxKind（现役 EventFx 配方：vfx_HitSparks 单点）。</summary>
        public const int SparkFxKind = SkillFxEventFxKind.FxHitSparks;

        public static bool IsEligibleAttackType(int attackType)
        {
            return MonsterAttackKind.IsMeleeOrAreaKind(attackType);
        }

        public static bool CanSendMore(int alreadySent)
        {
            return alreadySent >= 0 && alreadySent < MaxSparksPerSegment;
        }

        public static bool IsDuplicate(DdVec3 a, DdVec3 b)
        {
            float dx = a.X - b.X;
            float dy = a.Y - b.Y;
            float dz = a.Z - b.Z;
            float r = DedupeRadiusMeters;
            return dx * dx + dy * dy + dz * dz < r * r;
        }
    }
}
