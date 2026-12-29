using System;

namespace DouluoDalu
{
    /// <summary>
    /// S18（2026-12-17 尘拍板 B07）：法杖 7 档各一个独立魂耗键 + 弩从弓拆出独立键（纯规则，零 Unity 依赖）。
    ///
    /// 为什么按「档位」而不是按「武魂 id」切键：
    ///   mod 只有一只法杖武魂 W10，但觉醒时会随机定死 7 个档位（SoulModels.ZhNames["W10"] 下标 0..6：
    ///   火球杖/冰锥杖/雷电杖/集束杖/霜球杖/雷血杖/唤灵杖，对应 SoulWeaponTiers W10 的 7 个原版 prefab）。
    ///   键名 = 档位中文名 + "施法魂耗"，档位顺序真源是 SoulModels.NameAt("W10", tier)（xUnit 逐格对账）。
    ///
    /// 扣费口径（一次「出弹事件」= 一次 Attack.FireProjectileBurst 调用 = 扣 1 份）：
    ///   · 雷电杖：一次齐射 12 枚在同一调用内 ⇒ 只扣 1 份（不 ×12）；
    ///   · 集束杖：1 发命中/到寿后另分裂 12 碎片 ⇒ 只扣 1 份；
    ///   · 冰锥杖：按住连射每 0.2s 调一次 FireProjectileBurst ⇒ 每枚各扣 1 份（约 5 份/秒）；
    ///   · 霜球杖/唤灵杖：attackProjectile 是无 Projectile 组件的 AOE/召唤对象，但原版仍走 FireProjectileBurst
    ///     的 Instantiate 循环（Attack.cs 反编译 :847-950，不要求 Projectile 组件）⇒ 每次施放各 1 次调用、扣 1 份；
    ///   · 真身期弹数 +1 仍是同一次调用 ⇒ 仍扣 1 份（真身法杖 −50% 已由 SpendSpirit 折扣通道生效）。
    /// </summary>
    public static class WeaponSpiritCostRules
    {
        public const string StaffSoulId = "W10";
        public const string BowSoulId = "W07";
        public const string CrossbowSoulId = "W08";

        /// <summary>W10 的法杖档位数（与 SoulModels.ZhNames["W10"]、SoulWeaponTiers.WeaponFor("W10") 同长）。</summary>
        public const int StaffTierCount = 7;

        // ---------- 出厂默认值（2026-12-17 尘拍板：按原版 eitr ÷5 推算，cfg 键尘随时自调） ----------
        public const float DefaultFireballCost = 7f;       // 档 0 火球杖   StaffFireball（原版 eitr 35/发）
        public const float DefaultIceShardsCost = 1f;      // 档 1 冰锥杖   StaffIceShards（原版 eitr 5/每枚，按住连射 0.2s）
        public const float DefaultLightningCost = 8f;      // 档 2 雷电杖   StaffLightning（原版 25/次装填，12 弹齐射）
        public const float DefaultClusterbombCost = 6f;    // 档 3 集束杖   StaffClusterbomb（原版 30/发）
        public const float DefaultFrostOrbsCost = 15f;     // 档 4 霜球杖   StaffFrostOrbs（原版 100/发）
        public const float DefaultThunderBloodCost = 8f;   // 档 5 雷血杖   StaffThunderBlood（原版 40/发）
        public const float DefaultSpiritCallerCost = 15f;  // 档 6 唤灵杖   StaffSpiritCaller（原版 100/发）

        /// <summary>弩拆出的新键「弩每次射击魂耗」出厂值（尘拍板 5）。</summary>
        public const float DefaultCrossbowCost = 5f;

        /// <summary>旧键「每次射击魂耗」的出厂值（留给弓；键名/默认值都不动 ⇒ 无需迁移）。</summary>
        public const float DefaultBowCost = 5f;

        /// <summary>cfg 键名（[武魂武器] 节，BindRule）：下标 = W10 档位。</summary>
        public static readonly string[] TierCostKeys =
        {
            "火球杖施法魂耗",
            "冰锥杖施法魂耗",
            "雷电杖施法魂耗",
            "集束杖施法魂耗",
            "霜球杖施法魂耗",
            "雷血杖施法魂耗",
            "唤灵杖施法魂耗",
        };

        /// <summary>cfg 出厂默认值：下标 = W10 档位（与 TierCostKeys 逐位对应）。</summary>
        public static readonly float[] DefaultTierCosts =
        {
            DefaultFireballCost,
            DefaultIceShardsCost,
            DefaultLightningCost,
            DefaultClusterbombCost,
            DefaultFrostOrbsCost,
            DefaultThunderBloodCost,
            DefaultSpiritCallerCost,
        };

        /// <summary>弩的独立键名（新键）。</summary>
        public const string CrossbowCostKey = "弩每次射击魂耗";

        /// <summary>弓的键名（旧键，键名字面量不改、只改描述语义）。</summary>
        public const string BowCostKey = "每次射击魂耗";

        public static int ClampTier(int tier)
        {
            return Math.Clamp(tier, 0, StaffTierCount - 1);
        }

        /// <summary>W10 档位 → 魂耗键名（越界钳到最近档，不抛）。</summary>
        public static string CostKeyForTier(int tier)
        {
            return TierCostKeys[ClampTier(tier)];
        }

        /// <summary>W10 档位 → 出厂默认魂耗（越界钳到最近档）。</summary>
        public static float DefaultCostForTier(int tier)
        {
            return DefaultTierCosts[ClampTier(tier)];
        }

        /// <summary>W08 用新键「弩每次射击魂耗」；其余（W07 弓）沿用旧键「每次射击魂耗」。</summary>
        public static string RangedCostKeyFor(string soulId)
        {
            return soulId == CrossbowSoulId ? CrossbowCostKey : BowCostKey;
        }

        /// <summary>
        /// 这次 Attack.FireProjectileBurst 要不要按 W10 法杖魂耗计费（宿主已先确认是本地玩家）。
        /// 判据与 PatchBowSpirit 的激活口径一致：已觉醒 + 武魂类别 + SoulId=W10 + 手持魂绑件（dd_soulbound）。
        /// 注意：**不按 itemType 判**——W10 的霜球杖/唤灵杖原版 itemType=22(TwoHandedWeaponLeft)，其余 5 档=14。
        /// </summary>
        public static bool ShouldChargeStaffBurst(string soulId, bool soulAwakened, string soulCategory, bool weaponSoulbound)
        {
            if (!soulAwakened) return false;
            if (soulCategory != "weapon") return false;
            if (soulId != StaffSoulId) return false;
            if (!weaponSoulbound) return false;
            return true;
        }

        /// <summary>
        /// 一次出弹事件（一次 FireProjectileBurst）扣几份：恒 1 份，与本次事件内弹数/projectiles 无关
        /// （雷电 12 弹齐射、集束 12 碎片、真身弹数 +1 都只扣 1 份；冰锥连射是每 0.2s 各自一次事件 ⇒ 自然每枚 1 份）。
        /// </summary>
        public static int ChargeUnitsPerBurst(int projectilesInBurst)
        {
            return 1;
        }

        /// <summary>魂力是否够付这次出弹（cost ≤ 0 = 免费放行；恰好等于余额 = 放行，与 PatchBowSpirit 旧判据 `Spirit &lt; cost` 等价）。</summary>
        public static bool HasEnoughSpirit(float spirit, float cost)
        {
            return cost <= 0f || spirit >= cost;
        }

        /// <summary>一次出弹事件的结算裁决（弓/弩与法杖共用同一份判据，保证「魂力不足」语义一致）。</summary>
        public enum BurstVerdict
        {
            /// <summary>免费（单价 ≤ 0 或折后被钳到 0）：放行、不扣。</summary>
            AllowFree = 0,

            /// <summary>够付：放行并扣 cost。</summary>
            AllowCharge = 1,

            /// <summary>魂力不足：拦下本次出弹（弓弩弹提示不射；法杖弹提示并终止本次施法）。</summary>
            BlockInsufficient = 2,
        }

        public static BurstVerdict DecideBurst(float spirit, float cost)
        {
            if (cost <= 0f) return BurstVerdict.AllowFree;
            return HasEnoughSpirit(spirit, cost) ? BurstVerdict.AllowCharge : BurstVerdict.BlockInsufficient;
        }
    }
}
