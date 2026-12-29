using System;

namespace DouluoDalu
{
    // M5-11 切片 A：器真身弹道 & 辅助食物 纯数学规则（零 Unity / BepInEx 依赖，可离线单测）。
    //
    // 数值唯一真源 = m5-proposal-tables.md §H + 监工拍板 P1~P5；宿主 patch 禁止散写数字。
    // 弹速/射程/穿透走 Projectile.Setup/OnHit 补丁（切片 B）；弹数走 Attack 字段（切片 B）；食物走 GetTotalFoodValue（切片 C）。
    // 本文件只含纯函数：宿主 patch 把实例字段参数化传入，返回改造后的值，Core 不触碰 Unity 类型。

    /// <summary>真身期弹道规格（弓弩/法杖武器普攻弹道；null = 该档无弹道强化）。</summary>
    public readonly struct TrueBodyProjectileSpec
    {
        public TrueBodyProjectileSpec(float speedMultiplier, float ttlMultiplier, int pierceTargetCount)
        {
            SpeedMultiplier = speedMultiplier;
            TtlMultiplier = ttlMultiplier;
            PierceTargetCount = pierceTargetCount;
        }

        /// <summary>弹速因子：1.2 = +20%，作用于 Projectile.m_vel（probe P3）。</summary>
        public float SpeedMultiplier { get; }

        /// <summary>射程因子：1.15 = +15%，作用于 Projectile.m_ttl（射程 = m_ttl × m_vel，probe B3）。</summary>
        public float TtlMultiplier { get; }

        /// <summary>穿透总目标数：4 = base 1 + 3（共 4 个目标，probe P1）。0 = 不穿透。</summary>
        public int PierceTargetCount { get; }
    }

    /// <summary>辅助真身食物规格（只放大 hp/stamina/eitr 上限，不含 m_foodRegen）。</summary>
    public readonly struct TrueBodyFoodSpec
    {
        public TrueBodyFoodSpec(float foodValueMultiplier)
        {
            FoodValueMultiplier = foodValueMultiplier;
        }

        /// <summary>食物数值因子：1.25 = +25%，只作用于三值上限（probe P2，regen 走独立通道不进本规格）。</summary>
        public float FoodValueMultiplier { get; }
    }

    public static class TrueBodyProjectileRules
    {
        // ---------- 数值定档（m5-proposal-tables.md §H + 监工拍板 P1~P3） ----------
        public const float ProjectileSpeedMultiplier = 1.2f;   // 弹速 +20%
        public const float ProjectileTtlMultiplier = 1.15f;    // 射程 m_ttl ×1.15
        public const int PierceTargetCount = 4;                // 穿透共 4 目标（base 1 + 3）
        public const int ProjectileCountExtra = 1;             // 弹数 +1（加法，每发全额伤害）
        public const float FoodValueMultiplier = 1.25f;        // 食物数值 +25%（不含 regen）

        // ---------- 弹道纯数学 ----------

        /// <summary>弹速：base ×1.2。</summary>
        public static float ApplyVelocity(float baseVelocity) => baseVelocity * ProjectileSpeedMultiplier;

        /// <summary>射程（寿命）：base ×1.15。</summary>
        public static float ApplyTtl(float baseTtl) => baseTtl * ProjectileTtlMultiplier;

        /// <summary>弹数：base +1（加法，不按弹数均摊伤害）。</summary>
        public static int ApplyProjectileCount(int baseCount) => baseCount + ProjectileCountExtra;

        // ---------- 食物纯数学（P2：只放大食物贡献，基值与 regen 不动） ----------

        /// <summary>食物数值：base ×1.25（三值上限口径）。</summary>
        public static float ApplyFoodValue(float baseValue) => baseValue * FoodValueMultiplier;

        /// <summary>
        /// 只放大食物贡献部分（总值 − 基值），基值保留；eitr 基值 = 0 故等价直接乘。
        /// 不含 m_foodRegen（regen 走 UpdateFood regen 段独立通道，probe P2）。
        /// </summary>
        public static float ApplyFoodContribution(float baseValue, float totalValue)
            => baseValue + (totalValue - baseValue) * FoodValueMultiplier;

        // ---------- 穿透计数纯数学（供宿主 DdProjectilePierce 参数化调用，切片 B） ----------

        /// <summary>
        /// 穿透额度消耗（P1：共 PierceTargetCount=4 个目标，base 1 + 3）。
        /// isNewTarget = 该角色是否首次命中（宿主用 HashSet&lt;Character&gt; 判重，防多 collider 双结算 R3）。
        /// 返回 true = 额度耗尽（这是最后一个目标，应销毁）；重复目标不消耗额度返回 false。
        /// </summary>
        public static bool ConsumePierceTarget(ref int remaining, bool isNewTarget)
        {
            if (!isNewTarget || remaining <= 0) return false;
            remaining--;
            return remaining <= 0;
        }

        // ---------- scope 判定纯函数（供宿主 Projectile.Setup/OnHit patch 参数化调用） ----------

        /// <summary>
        /// 弹道强化 scope：仅「本地玩家 + 真身激活 + 武器普攻弹道」三者同时成立（P4 红线：不 buff 远端/魂技/非真身）。
        /// 宿主 patch 把实例字段（owner == Player.m_localPlayer、Time.time &lt; TrueBodyUntil、item 是武器普攻来源）
        /// 参数化为 bool 传入，Core 不依赖 Unity。
        /// </summary>
        public static bool IsLocalPlayerTrueBodyWeaponAttack(bool isLocalPlayer, bool trueBodyActive, bool isWeaponAttack)
            => isLocalPlayer && trueBodyActive && isWeaponAttack;

        /// <summary>
        /// 食物强化 scope：仅「本地玩家 + 真身激活 + SupportFood 档（W22）」三者同时成立（P2 红线：不 buff 远端/非真身/非辅助食物档）。
        /// 宿主 patch 把实例字段（__instance == Player.m_localPlayer、Time.time &lt; TrueBodyUntil、FoodSpecFor 有值）
        /// 参数化为 bool 传入，Core 不依赖 Unity。
        /// </summary>
        public static bool IsLocalPlayerTrueBodySupportFood(bool isLocalPlayer, bool trueBodyActive, bool isSupportFood)
            => isLocalPlayer && trueBodyActive && isSupportFood;
    }
}
