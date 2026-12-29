using System;

namespace DouluoDalu
{
    /// <summary>
    /// Stage D（2026-12-20）：持续无实体效果 `damage_redirect` 的常驻法阵（荆棘领域等）纯核心判据。
    /// 纯核心：零 Unity / BepInEx / Harmony / Jotunn 引用，xUnit 直接编译断言。
    ///
    /// 渲染层（DdDamageRedirectAura）只消费这里的判据与 ZoneCircleRules / ZoneCircleVfx / DdZoneBoundaryVfx：
    ///   · 半径永远直接吃 profile.RadiusMeters（单源、不重算、不乘 RadiusMultiplier）；
    ///   · 到期判据 Time.time >= ExpireAt（与「profile 消失」同一收尾口径）；
    ///   · 换形/换元素/换环年份才重建视觉，同参数重登记只续期不闪屏。
    /// </summary>
    public static class DamageRedirectAuraRules
    {
        /// <summary>法阵骨架族（领域全套：骨架双层 + 日月 + 徽章；不挂粒子）。</summary>
        public const string ZoneKind = "zone";

        /// <summary>半径是否可用于建法阵（正有限值；非法不建，不静默画假形状）。</summary>
        public static bool IsUsableRadius(float radiusMeters)
        {
            return radiusMeters > 0f && !float.IsNaN(radiusMeters) && !float.IsInfinity(radiusMeters);
        }

        /// <summary>是否已到期：now &gt;= expireAt 即收尾；NaN 保守判到期。</summary>
        public static bool IsExpired(float now, float expireAt)
        {
            if (float.IsNaN(now) || float.IsNaN(expireAt)) return true;
            return now >= expireAt;
        }

        /// <summary>聚齐四类关闭源：玩家缺失 / 非本地玩家 / 玩家死亡 / 灵魂对象缺失或更换。</summary>
        public static bool ShouldClose(bool playerMissing, bool notLocalPlayer, bool playerDead, bool soulChanged)
        {
            return playerMissing || notLocalPlayer || playerDead || soulChanged;
        }

        /// <summary>重登记（Register 覆盖）后是否必须重建视觉：技能 / 半径 / 元素串 / 魂环年份任一变化。</summary>
        public static bool NeedsRebuild(float radiusMeters, string element, int ringYear, string skillId,
            float nextRadiusMeters, string nextElement, int nextRingYear, string nextSkillId)
        {
            if (!string.Equals(skillId ?? "", nextSkillId ?? "", StringComparison.Ordinal)) return true;
            if (Math.Abs(radiusMeters - nextRadiusMeters) > 1e-4f) return true;
            if (!string.Equals(element ?? "", nextElement ?? "", StringComparison.Ordinal)) return true;
            return ringYear != nextRingYear;
        }
    }
}
