using System;
using System.Reflection;
using HarmonyLib;

namespace DouluoDalu
{
    // mp-shock-worldstore 任务 1（2026-12-20）：灵魂震荡直接 SetHealth 致死 → Player.OnDeath 空引用导致黑屏卡死（主修）。
    //
    // 根因链（反编译依据 E:/tools/dd-tmp/diag-shockdeath-2026-12-20/all/）：
    //   · Character.SetHealth（Character.cs:3014-3037）只写 ZDO health，**不写** m_lastHit；
    //     死亡由 Character.CustomFixedUpdate → CheckDeath 触发 Player.OnDeath（Player.cs:3323-3459，仅 owner 执行）。
    //   · Player.OnDeath :3331 写 dead=true、:3332 广播 RPC_OnDeath（远端隐藏模型）之后，:3335 直接
    //     switch (m_lastHit.m_hitType) **无空判**；m_lastHit（Character.cs:468 字段，protected）唯一写点是
    //     Character.ApplyDamage（Character.cs:2462）。原版 switch 有 HitType.Undefined 对应 case（:3337-3339），给默认 HitData 无害。
    //   · SoulRing.TickShock（src/SoulRing.cs:958）是直接 p.SetHealth(...) 绕开 ApplyDamage 的真伤 ⇒ 本次生命内
    //     没挨过原版伤害、纯震荡震死时 m_lastHit == null → OnDeath 在 :3335 抛 NullReferenceException →
    //     后面的 CreateDeathEffects / CreateTombStone / RequestRespawn(10f) 全跳过 → 客机永久黑屏、无死亡界面、
    //     不能复活、旧角色对象不销毁（房主侧头顶空血条一直挂着），直到强退。
    //
    // 修复：OnDeath Prefix 里若 m_lastHit 为 null，则补一个 new HitData()（默认 m_hitType = HitType.Undefined）。
    // ★将来若有人把震荡改成走 Damage/RPC_Damage 也不要删此兜底，它同样兜住以后任何直接 SetHealth 致死的路径。
    [HarmonyPatch(typeof(Player), "OnDeath")]
    public static class DeathHitGuardPatch
    {
        // Character.m_lastHit 是 protected 实例字段（Character.cs:468），用 Harmony AccessTools 反射取，FieldInfo 缓存一次。
        private static readonly FieldInfo s_lastHitField = AccessTools.Field(typeof(Character), "m_lastHit");

        static void Prefix(Player __instance)
        {
            try
            {
                if (__instance == null) return;
                if (s_lastHitField == null)
                {
                    // 原版字段改名/缺失（反射探测失败）：无法兜底，记一次日志便于定位（不抛不崩）
                    if (DouluoPlugin.Log != null)
                        DouluoPlugin.Log.LogWarning("[DeathHitGuard] Character.m_lastHit 字段缺失，OnDeath 空值兜底未生效");
                    return;
                }
                if (s_lastHitField.GetValue(__instance) != null) return;
                s_lastHitField.SetValue(__instance, new HitData());
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                    DouluoPlugin.Log.LogWarning("[DeathHitGuard] OnDeath Prefix failed: " + e.Message);
            }
        }
    }
}
