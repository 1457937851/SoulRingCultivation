using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace DouluoDalu
{
    /// <summary>
    /// F5（2026-12-17）受损存档 / 运行期 NaN 体力自愈兜底。
    /// <para><b>只动 NaN</b>：原版 HUD 把 NaN 体力显示为 -2147483648（「体力变负」观感），且
    /// <c>Mathf.Clamp(NaN, 0, max)</c> 与 <c>NaN &lt; max</c> 比较恒 false ⇒ NaN 一旦进 <c>m_stamina</c>
    /// 就永久粘住、跨死亡/跨存档持久。这里在 <c>Player.Load</c> 后与低频 Tick 中检查
    /// <c>IsNaN(GetStamina/GetMaxStamina/GetHealth/GetMaxHealth)</c> 才复位，正常有限值绝不碰。</para>
    /// <para><b>零 try/catch</b>（Gate b catch 双棘轮硬约束）：字段缺失走显式判空 + 一次性告警。</para>
    /// </summary>
    internal static class PlayerStatNanResetRuntime
    {
        private const float TickIntervalSeconds = 1f;

        private static readonly FieldInfo s_staminaField = AccessTools.Field(typeof(Player), "m_stamina");
        private static bool s_fieldMissingWarned;
        private static bool s_staminaWarned;
        private static bool s_maxStaminaWarned;
        private static bool s_healthWarned;
        private static bool s_maxHealthWarned;
        private static float s_nextTickAt;

        /// <summary>低频 Tick（1s 一拍）：运行期任何来源再次写出 NaN 也能在 1s 内自愈。</summary>
        public static void Tick(Player player, float now)
        {
            if (player == null) return;
            if (now < s_nextTickAt) return;
            s_nextTickAt = now + TickIntervalSeconds;
            ResetIfNaN(player);
        }

        /// <summary>仅当对应字段是 NaN 才复位；返回是否发生过复位（正常玩家恒 false）。</summary>
        public static bool ResetIfNaN(Player player)
        {
            if (player == null) return false;
            bool changed = false;

            float maxHealth = player.GetMaxHealth();
            if (NanStatResetRules.NeedsReset(maxHealth))
            {
                float nextMaxHealth = NanStatResetRules.ResetMaxHealthIfNaN(maxHealth);
                player.SetMaxHealth(nextMaxHealth, false);
                LogResetOnce(ref s_maxHealthWarned, "maxHealth", maxHealth, nextMaxHealth);
                maxHealth = player.GetMaxHealth();
                if (!FiniteGuardRules.IsFinite(maxHealth) || maxHealth <= 0f) maxHealth = nextMaxHealth;
                changed = true;
            }

            float health = player.GetHealth();
            if (NanStatResetRules.NeedsReset(health))
            {
                float nextHealth = NanStatResetRules.ResetHealthIfNaN(health, maxHealth);
                player.SetHealth(nextHealth);
                LogResetOnce(ref s_healthWarned, "health", health, nextHealth);
                changed = true;
            }

            if (s_staminaField == null)
            {
                if (!s_fieldMissingWarned)
                {
                    s_fieldMissingWarned = true;
                    if (DouluoPlugin.Log != null)
                    {
                        DouluoPlugin.Log.LogWarning("[NanReset] Player.m_stamina 字段缺失，跳过体力 NaN 复位兜底");
                    }
                }
                return changed;
            }

            float maxStamina = player.GetMaxStamina();
            if (NanStatResetRules.NeedsReset(maxStamina))
            {
                float nextMaxStamina = NanStatResetRules.ResetMaxStaminaIfNaN(maxStamina);
                player.SetMaxStamina(nextMaxStamina, false);
                LogResetOnce(ref s_maxStaminaWarned, "maxStamina", maxStamina, nextMaxStamina);
                maxStamina = player.GetMaxStamina();
                if (!FiniteGuardRules.IsFinite(maxStamina) || maxStamina <= 0f) maxStamina = nextMaxStamina;
                changed = true;
            }

            float stamina = player.GetStamina();
            if (NanStatResetRules.NeedsReset(stamina))
            {
                float nextStamina = NanStatResetRules.ResetStaminaIfNaN(stamina, maxStamina);
                s_staminaField.SetValue(player, nextStamina);
                LogResetOnce(ref s_staminaWarned, "stamina", stamina, nextStamina);
                changed = true;
            }

            return changed;
        }

        private static void LogResetOnce(ref bool warned, string field, float before, float after)
        {
            if (warned) return;
            warned = true;
            if (DouluoPlugin.Log != null)
            {
                DouluoPlugin.Log.LogWarning("[NanReset] 检测到 " + field + " 为 NaN，已复位为 " + after + "（原值 " + before + "）");
            }
        }
    }

    [HarmonyPatch(typeof(Player), "Load")]
    public static class PatchNanResetPlayerLoad
    {
        [HarmonyPriority(Priority.Normal)]
        static void Postfix(Player __instance)
        {
            if (__instance != null && __instance == Player.m_localPlayer)
            {
                PlayerStatNanResetRuntime.ResetIfNaN(__instance);
            }
        }
    }
}
