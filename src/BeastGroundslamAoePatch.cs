using System;
using HarmonyLib;
using UnityEngine;

namespace DouluoDalu
{
    // ============================================================================================
    // 兽武魂真身重做 B2 · 巨魔砸地「接」（P1/K13/T-10，规格 v2.2 §2.13）
    // ＋ Boss 真身重做 BA3 · 二级载体伤害接管（规格 v1.1 §2.2.4 · M-B2/M-B4/T-B04/T-B09 · K-B13/Q4）
    //
    // 目标：原版 `Aoe.Setup`（反编译 `Aoe.cs:517`）与 `Projectile.Setup`（反编译 `Projectile.cs:408`）——
    //   `public void Setup(Character owner, Vector3 velocity, float hitNoise, HitData hitData, ItemDrop.ItemData item, ItemDrop.ItemData ammo)`
    // 各挂 **Postfix**。时机：生成物 Instantiate 之后同步调 Setup ⇒ Postfix 必在首帧结算之前，
    //   改完的 `m_damage` 就是 `Aoe.OnHit → GetDamage()` / `Projectile.OnHit` 读到的值。
    //
    // ★守卫三条件（认实例是生死线）：
    //   ① `owner == Player.m_localPlayer`（原版怪物自己放 ⇒ 出手者是怪物，不受影响）；
    //   ② `TrueBodyInput.IsActive`（非真身期一概不碰）；
    //   ③ 认实例＝Core 名单表 `BeastGroundslamAoeRules.TakeoverCarrierNames`（**8 个名字 ＝ 6 Boss 载体 ＋
    //      B2 砸地 troll_groundslam_aoe ＋ B17 砸地 trollsnow_groundslam_aoe**；去 `(Clone)` 后 Ordinal 相等，
    //      禁含子串，T-B09）。
    //      只认玩家会误改的原版 Aoe/Projectile 使用点（法杖霜球 `staff_FrostOrbs_aoe` / S03 毒雾 `bonemass_aoe` /
    //      武魂新星注入等）都不在名单 ⇒ 不被误改。
    //
    // ★T-B09 固定伤害判别（Core `ShouldRewriteAoe` / `ShouldRewriteProjectile` 单源）：
    //   · Aoe：`hitData == null || !m_useAttackSettings` 才改写（Flamebreath hitData≠null 但 useAttackSettings=0 ⇒
    //     仍接管；工坊/武魂注入 hitData≠null 且 useAttackSettings=1 ⇒ 跳过）；
    //   · Projectile：仅 `hitData == null` 才改写（保护工坊自定义陨石弹 catalog:164）。
    //
    // 换算（复用 B6，禁第二份公式）：
    //   总量 = `TrueBodyAttackDamageRules.TrueBodyAttackDamage(...)`（与 `BeastAttackRuntime.ApplyOurDamage` 同一
    //   爪伤公式单源；真身 +60% 由下游 `PatchCombatAttackScale` 乘 ⇒ 这里同样传零值哨兵
    //   `BeastAttackRuntime.TrueBodyBonusPctHandledDownstream`）；
    //   分配 = `BeastGroundslamAoeRules.ResolveForCarrier` → `TrueBodyDamageSplitRules.Resolve(...)`
    //   （工具分量口径：砸地类 true（B2 T-10 保留／B17 同口径）；6 个 Boss 载体 false，T-B04）；
    //   写回 = `SkillSystem.ToDamageTypes(split.Damage)`（12 字段转换单源）。
    //
    // 不改的东西：
    //   · 不碰 `CombatPatches.cs` 既有补丁链（本文件是独立 Harmony 补丁类，由 `DouluoDalu.cs` 反射扫 `[HarmonyPatch]` 自动挂）；
    //   · 不改原版 prefab 资产（只写这一份新生成实例的 `m_damage` 字段）；`m_useAttackSettings` 只读不写；
    //   · 零 try/catch（Gate b catch 计数零新增）。
    //
    // 联机副作用（P1 尘知情接受，写 CHANGELOG）：保留原版链 ⇒ 树/石/建筑（含队友基地木墙箱子）照打不分归属；
    // 附近敌对怪也打；队友玩家本人与驯养动物不打（原版阵营过滤）；只在出手者端跑一次（不双结算）。
    // 双端未实测（B 级源码读证）⇒ 已知未验。
    // ============================================================================================

    /// <summary>
    /// Aoe 与 Projectile 两条 Setup Postfix 共用的换算宿主（单源：只此一处调爪伤公式与 B6 分配器）。
    /// </summary>
    internal static class BeastTakeoverDamage
    {
        /// <summary>魂态缺失告警去重（fail-open：魂态取不到就沿用原版固定伤害，不瞎猜默认值）。</summary>
        private static bool s_warnedSoulMissing;

        /// <summary>
        /// 把原版固定伤害 <paramref name="src"/> 换成按本地玩家属性算的总量（比例按载体资产原样搬运）。
        /// 返回 true 表示 <paramref name="rewritten"/> 可写回；false 表示沿用原版值（魂态不可用）。
        /// </summary>
        internal static bool TryRewrite(HitData.DamageTypes src, string carrierName, out HitData.DamageTypes rewritten)
        {
            rewritten = src;
            SoulState soul = SoulState.Local;
            if (soul == null)
            {
                // 与 BeastAttackRuntime.ApplyOurDamage 同口径 fail-open：魂态不可用 ⇒ 不换伤害（留原版值）并告警。
                if (!s_warnedSoulMissing)
                {
                    s_warnedSoulMissing = true;
                    DouluoPlugin.Log.LogWarning("[GroundslamAoe] 真身魂态不可用（本次沿用原版固定范围/弹体伤害）: aoe=" + carrierName);
                }
                return false;
            }

            // 资产 12 分量原样搬运（宿主不做任何比例/余数计算 —— 全在 Core `TrueBodyDamageSplitRules`）。
            var asset = new TrueBodyDamageVector(
                src.m_damage, src.m_blunt, src.m_slash, src.m_pierce, src.m_chop, src.m_pickaxe,
                src.m_fire, src.m_frost, src.m_lightning, src.m_poison, src.m_spirit, src.m_nonPlayer);

            // 总量：与 ApplyOurDamage 同一爪伤公式单源（禁第二份公式）；真身增伤由下游乘区负责，传零值哨兵。
            float total = TrueBodyAttackDamageRules.TrueBodyAttackDamage(
                soul.Level, soul.RingsAbsorbed, soul.MasteryPct, soul.SoulId, BeastAttackRuntime.TrueBodyBonusPctHandledDownstream);

            // 分配：复用 B6 TrueBodyDamageSplitRules（砸地类含劈/镐 T-10／B17 同口径；6 Boss 载体不含 T-B04）。
            TrueBodyDamageSplit split = BeastGroundslamAoeRules.ResolveForCarrier(in asset, total, soul.SoulId, carrierName);

            // 写回 12 分量（转换单源留在 SkillSystem.ToDamageTypes(TrueBodyDamageVector)）。
            rewritten = SkillSystem.ToDamageTypes(split.Damage);

            DouluoPlugin.Log.LogInfo("[GroundslamAoe] damage soul=" + soul.SoulId
                + " aoe=" + carrierName
                + " type=" + split.MainType
                + " split=" + TrueBodyDamageSplitRules.Describe(in split)
                + " dmg=" + total.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)
                + "(基础值,下游乘区另乘;includeTool=" + (BeastGroundslamAoeRules.UsesToolComponents(carrierName) ? "true" : "false") + ")"
                + " lv=" + soul.Level + " rings=" + soul.RingsAbsorbed
                + " mastery=" + soul.MasteryPct.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture));
            return true;
        }
    }

    [HarmonyPatch(typeof(Aoe), "Setup", new Type[]
    {
        typeof(Character), typeof(Vector3), typeof(float), typeof(HitData), typeof(ItemDrop.ItemData), typeof(ItemDrop.ItemData)
    })]
    public static class PatchBeastGroundslamAoe
    {
        private static void Postfix(Aoe __instance, Character owner, HitData hitData)
        {
            if (__instance == null || owner == null) return;

            string carrierName = __instance.gameObject != null ? __instance.gameObject.name : "";
            // 守卫三条件 ＋ T-B09 Aoe 判别全在 Core 单源判定（hitData==null || !useAttackSettings）。
            if (!BeastGroundslamAoeRules.ShouldRewriteAoe(owner == Player.m_localPlayer, TrueBodyInput.IsActive, carrierName, hitData == null, __instance.m_useAttackSettings)) return;

            HitData.DamageTypes rewritten;
            if (!BeastTakeoverDamage.TryRewrite(__instance.m_damage, carrierName, out rewritten)) return;
            __instance.m_damage = rewritten;
        }
    }

    [HarmonyPatch(typeof(Projectile), "Setup", new Type[]
    {
        typeof(Character), typeof(Vector3), typeof(float), typeof(HitData), typeof(ItemDrop.ItemData), typeof(ItemDrop.ItemData)
    })]
    public static class PatchBeastTakeoverProjectile
    {
        private static void Postfix(Projectile __instance, Character owner, HitData hitData)
        {
            if (__instance == null || owner == null) return;

            string carrierName = __instance.gameObject != null ? __instance.gameObject.name : "";
            // 守卫三条件 ＋ T-B09 Projectile 判别全在 Core 单源判定（仅 hitData==null）。
            if (!BeastGroundslamAoeRules.ShouldRewriteProjectile(owner == Player.m_localPlayer, TrueBodyInput.IsActive, carrierName, hitData == null)) return;

            HitData.DamageTypes rewritten;
            if (!BeastTakeoverDamage.TryRewrite(__instance.m_damage, carrierName, out rewritten)) return;
            __instance.m_damage = rewritten;
        }
    }
}
