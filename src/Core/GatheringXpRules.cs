using System;

namespace DouluoDalu
{
    /// <summary>
    /// 「采集也给斗罗等级经验」纯规则单源（零引擎/宿主依赖，可离线 xUnit 直测）。
    /// 口径（spec v2 §4）：
    ///   守恒单元 = 一个「血量池」：整棵树 = 砍树经验、整块 MineRock = 采石经验、
    ///   整条 MineRock5 = 矿脉经验（全部片区合计）、一次成功采摘 = 采摘经验。
    ///   每击按有效扣血比例发放：xp = 池总经验 × clamp(min(有效扣血, preHealth) / fullPool, 0, 1)；
    ///   有效扣血 = max(0, preHealth − max(0, postHealth))（原版扣血不钳 0，后血可为负 ⇒ 先把后血钳到 0）。
    /// 宿主（src/GatheringXpPatch.cs）只做 Unity 侧取值搬运，钳法/池算式/攻击者门全部在这里。
    /// </summary>
    public static class GatheringXpRules
    {
        // 出厂默认（宿主 BindRule 的 defaultValue 必须直接引用这 4 个常量，禁在宿主再写一份字面量）
        public const float DefaultTreeXp = 15f;   // 砍树经验：整棵 TreeBase
        public const float DefaultStoneXp = 10f;  // 采石经验：整块 MineRock（全部 hitArea 合计）
        public const float DefaultVeinXp = 300f;  // 矿脉经验：整条 MineRock5（全部 hitArea 合计）
        public const float DefaultPickXp = 3f;    // 采摘经验：每次成功收获（植物 Pickable）

        // 与 Valheim 原版命中类型枚举顺序逐值对齐（反编译 HitType：Undefined=0 … Structural=15 … CinderFire=20）
        public const byte HitTypeStructural = 15;
        public const byte HitTypeCinderFire = 20;

        /// <summary>配置/输入净化：非有限或 &lt;=0 → 0（&lt;=0 = 关闭该采集经验）。</summary>
        public static float SanitizePoolXp(float cfgValue)
        {
            if (IsNonFinite(cfgValue)) return 0f;
            if (cfgValue <= 0f) return 0f;
            return cfgValue;
        }

        /// <summary>
        /// 有效扣血（spec §4.2）：非有限 / preHealth&lt;=0 → 0；
        /// 否则 max(0, preHealth − max(0, postHealth))。原版扣血不钳 0（击毁一击后血可为负），
        /// 所以先把后血钳到 0 再作差 = 把有效扣血封顶在 preHealth，绝不把 overkill 算进有效伤害。
        /// </summary>
        public static float EffectiveDamage(float preHealth, float postHealth)
        {
            if (IsNonFinite(preHealth) || IsNonFinite(postHealth)) return 0f;
            if (preHealth <= 0f) return 0f;
            float clampedPost = postHealth > 0f ? postHealth : 0f;
            float delta = preHealth - clampedPost;
            return delta > 0f ? delta : 0f;
        }

        /// <summary>大矿脉：ZDO blob 前血 − 内存后血（与伤害版同源实现）。</summary>
        public static float XpForHealthDelta(float fullPool, float preHealth, float postHealth, float poolTotalXp)
        {
            if (IsNonFinite(fullPool) || fullPool <= 0f) return 0f;
            if (IsNonFinite(preHealth) || preHealth <= 0f) return 0f;
            float total = SanitizePoolXp(poolTotalXp);
            if (total <= 0f) return 0f;
            float effective = EffectiveDamage(preHealth, postHealth);
            float applied = effective < preHealth ? effective : preHealth;
            if (applied <= 0f) return 0f;
            float ratio = applied / fullPool;
            if (ratio <= 0f) return 0f;
            if (ratio > 1f) ratio = 1f;
            float xp = total * ratio;
            if (IsNonFinite(xp) || xp <= 0f) return 0f;
            return xp;
        }

        /// <summary>树 / 单体石：已知原版本次有效总伤害（post-resistance）⇒ post = pre − dmg 代入同一公式。</summary>
        public static float XpForEffectiveHit(float fullPool, float preHealth, float effectiveDamage, float poolTotalXp)
        {
            if (IsNonFinite(preHealth) || IsNonFinite(effectiveDamage)) return 0f;
            if (preHealth <= 0f) return 0f;
            return XpForHealthDelta(fullPool, preHealth, preHealth - effectiveDamage, poolTotalXp);
        }

        /// <summary>
        /// 大矿脉单片满血（Awake 初始化式单源）：perArea = base × (1 + max(0, worldLevel) × mult)。
        /// 对应反编译 MineRock5.cs:103：m_health + worldLevel × m_health × m_worldLevelMineHPMultiplier。
        /// </summary>
        public static float ComputeVeinPerAreaHealth(float baseHealth, int worldLevel, float mineHpMultiplier)
        {
            if (IsNonFinite(baseHealth) || baseHealth <= 0f) return 0f;
            if (IsNonFinite(mineHpMultiplier) || mineHpMultiplier <= 0f) return 0f;
            int level = worldLevel > 0 ? worldLevel : 0;
            float value = baseHealth * (1f + (float)level * mineHpMultiplier);
            if (IsNonFinite(value) || value <= 0f) return 0f;
            return value;
        }

        /// <summary>大矿脉满血池 = 片区数 × 单片满血。</summary>
        public static float ComputeVeinFullPool(int areaCount, float perAreaHealth)
        {
            if (areaCount <= 0) return 0f;
            if (IsNonFinite(perAreaHealth) || perAreaHealth <= 0f) return 0f;
            float value = (float)areaCount * perAreaHealth;
            if (IsNonFinite(value) || value <= 0f) return 0f;
            return value;
        }

        /// <summary>
        /// 大矿脉 prefix preHealth 取值：blob 为 null 或索引越界 → 回落单片满血 fallbackPerArea；
        /// 索引命中但值非有限或 &lt;=0 → 0（fail-closed，绝不回落到满血防超发）。
        /// </summary>
        public static float ResolveAreaPreHealth(float[] blobValues, int index, float fallbackPerArea)
        {
            float fallback = (!IsNonFinite(fallbackPerArea) && fallbackPerArea > 0f) ? fallbackPerArea : 0f;
            if (blobValues == null) return fallback;
            if (index < 0 || index >= blobValues.Length) return fallback;
            float value = blobValues[index];
            if (IsNonFinite(value) || value <= 0f) return 0f;
            return value;
        }

        /// <summary>
        /// 攻击者门（宿主把已解析事实传进来，规则层不碰游戏对象）：
        /// 必须 attacker 是玩家角色，且命中类型不是 Structural（矿脉塌方自伤）/ CinderFire（火场）。
        /// </summary>
        public static bool CanAttributeToPlayer(bool attackerIsPlayer, byte hitTypeRaw)
        {
            if (!attackerIsPlayer) return false;
            if (hitTypeRaw == HitTypeStructural) return false;
            if (hitTypeRaw == HitTypeCinderFire) return false;
            return true;
        }

        private static bool IsNonFinite(float value)
        {
            return float.IsNaN(value) || float.IsInfinity(value);
        }
    }
}
