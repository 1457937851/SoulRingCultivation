using System;

namespace DouluoDalu
{
    /// <summary>
    /// W10 法杖「多弹片均分」（Bug 02 · ADR-0007：「法杖 W10 单发面板 0.85×（多弹片技能按一次齐射总弹片数自动均分）」）。
    /// 口径：**一次出弹事件（一次 Attack.FireProjectileBurst）的总伤害 = 面板 D**（D 已含 ×0.85），
    /// 均分给本次出弹事件实际产生的全部弹片：总弹片数 = 攻方弹数（Attack.m_projectiles）× 母弹分裂数（Projectile.m_spawnCount，
    /// 仅当母弹把整份 hitData 原封继承给碎片且未开原版 divide 时计入）。
    /// 必禁：不得改 prefab 的 m_divideDamageBetweenProjectiles（共享 HitData 引用 ⇒ 1/12^n 逐发递减，Projectile.cs:830-836）。
    /// 纯规则：零 Unity 依赖、零 catch（供宿主补丁与 xUnit 共用）。
    /// </summary>
    public static class StaffMultiFragmentRules
    {
        public const string StaffSoulId = "W10";
        public const int TierCount = 7;

        // W10 现行 7 档「一次出弹事件的弹片总数」原版实读：
        //   0 火球=1 / 1 冰锥=1（连射的每一发是独立出弹事件）/ 2 雷电=12（Attack.m_projectiles）/
        //   3 集束=12（母弹 m_spawnCount）/ 4 霜球=1（辅助零伤害）/ 5 雷血=1 / 6 唤灵=1（辅助零伤害）
        private static readonly int[] FragmentsPerCast = { 1, 1, 12, 12, 1, 1, 1 };

        public static int ClampTier(int tierIndex) { return Math.Clamp(tierIndex, 0, TierCount - 1); }

        public static int FragmentsPerCastFor(int tierIndex) { return FragmentsPerCast[ClampTier(tierIndex)]; }

        public static bool IsMultiFragmentTier(string soulId, int tierIndex)
        {
            return soulId == StaffSoulId && FragmentsPerCastFor(tierIndex) > 1;
        }

        /// <summary>一次出弹事件的总弹片数。任一参数 &lt;= 1 / 非法一律夹到 1（绝不返回 &lt;= 0）。</summary>
        public static int VolleyFragmentCount(int attackProjectiles, int projectileSpawnCount,
            bool projectilesInheritHitData, bool divideDamageBetweenProjectiles)
        {
            int proj = attackProjectiles > 1 ? attackProjectiles : 1;
            bool motherSplits = projectilesInheritHitData && !divideDamageBetweenProjectiles && projectileSpawnCount > 1;
            int frag = motherSplits ? projectileSpawnCount : 1;
            return proj * frag;
        }

        /// <summary>均分系数：总弹片数 &gt; 1 ⇒ 1/N；否则 1（乘 1 = 原样）。</summary>
        public static float DivisionFactor(int volleyFragmentCount)
        {
            return volleyFragmentCount > 1 ? 1f / volleyFragmentCount : 1f;
        }
    }
}
