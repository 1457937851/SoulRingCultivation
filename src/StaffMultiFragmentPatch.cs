using HarmonyLib;

namespace DouluoDalu
{
    // Bug 02（2026-12-31）：法杖多弹片/多弹齐射按「一次出弹事件」的实际弹片总数均分。
    // ADR-0007：「法杖 W10 单发面板 0.85×（多弹片技能按一次齐射总弹片数自动均分）」——面板 D 已含 ×0.85，
    //   一次出弹事件总伤 = D（真身期弹数 +1 也并入均分：一次出弹事件总伤不变，只是弹数变多、分散覆盖）。
    // 挂点：Attack.ModifyDamage —— FireProjectileBurst 循环内每发投射物恰调一次（Attack.cs:994），
    //   hitData 是每发 new 出来的独立对象（Attack.cs:956）⇒ 原地 Modify 安全；在乘任何倍率之前除法（线性等价）。
    //   DoAreaAttack / 近战两个调用点无投射物 prefab（m_attackProjectile == null）⇒ 早退；即便有，单弹也算出 1 不改数。
    // 门：与 PatchStaffSpirit 同一单源 WeaponSpiritCostRules.ShouldChargeStaffBurst（本地玩家 + 已觉醒 + weapon 类 + 魂绑 + W10）。
    // 零 catch（Gate b 棘轮）；反射字段缓存同 PatchStaffSpirit。
    [HarmonyLib.HarmonyPatch(typeof(Attack), "ModifyDamage")]
    public static class PatchStaffMultiFragment
    {
        private static readonly System.Reflection.FieldInfo s_weaponField =
            HarmonyLib.AccessTools.Field(typeof(Attack), "m_weapon");

        static void Prefix(Attack __instance, HitData hitData)
        {
            if (__instance == null || hitData == null) return;
            var p = Player.m_localPlayer;
            if (p == null) return;
            if (__instance.m_attackProjectile == null) return;
            if (s_weaponField == null) return;
            var weapon = s_weaponField.GetValue(__instance) as ItemDrop.ItemData;
            if (weapon == null || weapon.m_shared == null || weapon.m_customData == null) return;
            bool soulbound = weapon.m_customData.ContainsKey("dd_soulbound");
            if (!soulbound) return;
            var soul = SoulState.Local ?? SoulState.Ensure(p);
            if (soul == null) return;
            if (!WeaponSpiritCostRules.ShouldChargeStaffBurst(soul.SoulId, soul.IsAwakened, soul.SoulCategory, soulbound)) return;
            // 攻方：Attack.m_projectiles（雷电 12）；母弹：m_attackProjectile 上的 Projectile 组件（集束 spawnCount 12，public 字段）
            var proj = __instance.m_attackProjectile.GetComponent<Projectile>();
            int spawnCount = proj != null ? proj.m_spawnCount : 1;
            bool inherit = proj != null && proj.m_projectilesInheritHitData;
            bool divide = proj != null && proj.m_divideDamageBetweenProjectiles;
            int volley = StaffMultiFragmentRules.VolleyFragmentCount(__instance.m_projectiles, spawnCount, inherit, divide);
            if (volley <= 1) return;
            hitData.m_damage.Modify(StaffMultiFragmentRules.DivisionFactor(volley));
        }
    }
}
