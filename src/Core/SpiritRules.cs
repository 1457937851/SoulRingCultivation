using System;

namespace DouluoDalu
{
    // 纯领域规则层：魂力上限与回复基线（宿主只负责把配置与被动/魂骨加成叠加上去）
    public static class SpiritRules
    {
        // ADR-0007：W07 弓 / W08 弩专享魂力上限 +30%、魂力回复 +35%（实箭不耗魂力的前提是魂力够用）
        public const float BowCrossbowMaxMultiplier = 1.30f;
        public const float BowCrossbowRegenMultiplier = 1.35f;

        // 回复曲线的出厂系数（单真源）：宿主 BindRule 默认值、ConfigDefaultMigrationRules 迁移目标、
        // 魂力回复 getter 兜底都引用这两个常量，禁止在任一处再拄一份字面量。
        // 降回复方案 B（2026-12-07 尘拍板）：每级 +4% -> +1.5%、每环 +10% -> +4%。
        // D21 魂力回速①（2026-12-17 尘批准 · 12 项堆叠链 F9）：每级 +1.5% -> +0.5%
        // （99 级 9 环 8.535 -> 5.565/s，−35%；每环 +4% 不动；cfg 迁移版本 10 -> 11）。
        public const float DefaultRegenPerLevel = 0.005f;
        public const float DefaultRegenPerRing = 0.04f;

        // ★方向 A「脱战快回 / 战斗慢回」（尘拍板 2026-12-26；2026-12-27 修正为「只折基础」）：
        // 自动回魂在战斗中基础部分 ×0.5、脱战 ×1.0（不变）；定值加成（StatusStat.SpiritRegen 的 flat，
        // 被动/光环给的 X/s）在战斗中照旧 100% 给、不折。
        // 只作用于宿主唯一自动回魂点（DouluoDalu.cs Update 里 soul.Spirit += CombatAutoRegenPerSecond(...) × dt）：
        //   - 不进 cfg（不暴露配置键，常量单源在这里）；
        //   - 不进 SpiritRegenPerSecond getter（面板/探针/属性显示仍是原值）；
        //   - 不动其它回魂通道（命中回魂 / 技能回魂 / 食物 / 升级回满 / 退费 / 命令）。
        // 「战斗中」= 非脱战；脱战口径复用 PassiveOutOfCombatRules（20 米内无被激怒敌人 + 距上次参战 ≥6 秒）。
        public const float InCombatAutoRegenFactor = 0.5f;
        public const float OutOfCombatAutoRegenFactor = 1f;

        // 自动回魂的战况乘率（单源）：战斗中 ×0.5、脱战 ×1.0（尘拍板 2026-12-26）
        public static float AutoRegenMultiplier(bool inCombat)
        {
            return inCombat ? InCombatAutoRegenFactor : OutOfCombatAutoRegenFactor;
        }

        // 自动回魂每秒加魂（只折基础）：基础段（等级/环/武魂倍率/百分比通道）吃战况乘率，
        // 定值段（被动/光环给的 X/s）战斗中照旧 100% 给。
        // 末尾 Math.Max(0f, …) 与 SpiritRegenPerSecond getter 的下限钳制一致 ⇒ 脱战时结果 == getter 原值。
        public static float CombatAutoRegenPerSecond(float basePerSecond, float flatPerSecond, bool inCombat)
        {
            return Math.Max(0f, basePerSecond * AutoRegenMultiplier(inCombat) + flatPerSecond);
        }

        // ★持续扣魂停回（尘拍板 2026-12-27）：「持续扣除魂力的时候，魂力不能回复」。
        //   - 只停宿主唯一自动回魂线（DouluoDalu.cs Update 那条每秒自动回复）；
        //   - 完全停：持续扣魂进行中 = 0（不打折、不 ×0.5，连定值段一起停）；
        //   - 其它回魂通道（命中回魂 / 技能回魂 / 食物 / 升级回满 / 退费 / 命令）照旧；
        //   - 不进 SpiritRegenPerSecond getter（面板/探针/属性显示仍是原值）、不进 cfg。
        // 「持续扣魂」判定/记录单源 = SpiritDrainRuntime（只由开关/领域每秒 drain 与引导按住扣魂落账，
        // 一次性施放消耗 cost_spirit 不算）。
        public static bool AutoRegenAllowedWhileDraining(bool sustainedDrainActive)
        {
            return !sustainedDrainActive;
        }

        // 带「持续扣魂停回门」的自动回魂每秒加魂（宿主唯一回魂点调用）：
        // 持续扣魂中 ⇒ 0；否则照旧走 CombatAutoRegenPerSecond（战斗只折基础 / 脱战满速）。
        public static float AutoRegenPerSecondWithDrainGate(float basePerSecond, float flatPerSecond, bool inCombat, bool sustainedDrainActive)
        {
            if (!AutoRegenAllowedWhileDraining(sustainedDrainActive)) return 0f;
            return CombatAutoRegenPerSecond(basePerSecond, flatPerSecond, inCombat);
        }

        // M2 基线：Lv.1 起 82.5 上限，Lv.99 达 327.5（80 + 2.5 × 等级）
        public static float BaseMax(int level, float baseSpirit = 80f, float perLevel = 2.5f)
        {
            return baseSpirit + Math.Max(0, level) * perLevel;
        }

        // 回复：baseRegen × (1 + 0.005 × 等级 + 0.04 × 已吸环数)，系数最低按 0.1 兜底避免负回复
        public static float BaseRegenPerSecond(
            int level,
            int ringsAbsorbed,
            float baseRegen = 3.0f,
            float perLevel = DefaultRegenPerLevel,
            float perRing = DefaultRegenPerRing)
        {
            float mult = 1f + Math.Max(0, level) * perLevel + Math.Max(0, ringsAbsorbed) * perRing;
            return baseRegen * MathF.Max(0.1f, mult);
        }

        // 弓弩专享魂力上限倍率（其余武魂 1.00）
        public static float MaxMultiplierForSoul(string soulId)
        {
            return IsBowOrCrossbow(soulId) ? BowCrossbowMaxMultiplier : 1f;
        }

        // 弓弩专享魂力回复倍率（其余武魂 1.00）
        public static float RegenMultiplierForSoul(string soulId)
        {
            return IsBowOrCrossbow(soulId) ? BowCrossbowRegenMultiplier : 1f;
        }

        // 把等级基线乘上武魂专属上限倍率（负值按 0 处理）
        public static float ApplySoulMaxBonus(float baseMax, string soulId)
        {
            return Math.Max(0f, baseMax) * MaxMultiplierForSoul(soulId);
        }

        // 把等级基线乘上武魂专属回复倍率（负值按 0 处理）
        public static float ApplySoulRegenBonus(float baseRegen, string soulId)
        {
            return Math.Max(0f, baseRegen) * RegenMultiplierForSoul(soulId);
        }

        public static bool IsBowOrCrossbow(string soulId)
        {
            if (string.IsNullOrEmpty(soulId)) return false;
            string id = soulId.Trim();
            return string.Equals(id, "W07", StringComparison.Ordinal)
                || string.Equals(id, "W08", StringComparison.Ordinal);
        }
    }
}
