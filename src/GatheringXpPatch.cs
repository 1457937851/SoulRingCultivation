using System;
using System.Collections;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace DouluoDalu
{
    /// <summary>
    /// 「采集也给斗罗等级经验」宿主接线（spec v2 §5）：4 个独立 Harmony 补丁类 + 统一发奖口。
    ///   树 TreeBase.RPC_Damage / 单体石 MineRock.RPC_Hit / 大矿脉 MineRock5.DamageArea / 植物 Pickable.RPC_Pick
    /// 口径：只给采集者本人（本地直发 AddExp / 远端复用既有 DdShareKillXp，零新增 RPC）；
    /// 零 ZDO 写入（只读血量/片区数）；不改原版技能经验、不碰 W15/W17 既有补丁；门与池算式全在 GatheringXpRules。
    /// </summary>
    internal static class GatheringXpHost
    {
        internal const string LabelTree = "采集·砍树";
        internal const string LabelStone = "采集·采石";
        internal const string LabelVein = "采集·矿脉";
        internal const string LabelPick = "采集·采摘";

        internal static bool s_warnedAreaCount;
        internal static bool s_warnedBlobDecode;
        internal static bool s_warnedSenderUnresolved;
        internal static bool s_warnedPeerUnresolved;

        private static readonly FieldInfo MineRockAreasField = typeof(MineRock).GetField(
            "m_hitAreas", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo MineRock5AreasField = typeof(MineRock5).GetField(
            "m_hitAreas", BindingFlags.Instance | BindingFlags.NonPublic);

        internal static void LogWarning(string message)
        {
            if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[GatherXp] " + message);
        }

        // ---------- cfg 现读（每次命中现读并过 Core 净化；<=0 = 关闭该采集经验） ----------

        internal static float TreeXp()
        {
            return GatheringXpRules.SanitizePoolXp(DouluoPlugin.CfgXpGatherTree != null ? DouluoPlugin.CfgXpGatherTree.Value : GatheringXpRules.DefaultTreeXp);
        }

        internal static float StoneXp()
        {
            return GatheringXpRules.SanitizePoolXp(DouluoPlugin.CfgXpGatherStone != null ? DouluoPlugin.CfgXpGatherStone.Value : GatheringXpRules.DefaultStoneXp);
        }

        internal static float VeinXp()
        {
            return GatheringXpRules.SanitizePoolXp(DouluoPlugin.CfgXpGatherVein != null ? DouluoPlugin.CfgXpGatherVein.Value : GatheringXpRules.DefaultVeinXp);
        }

        internal static float PickXp()
        {
            return GatheringXpRules.SanitizePoolXp(DouluoPlugin.CfgXpGatherPick != null ? DouluoPlugin.CfgXpGatherPick.Value : GatheringXpRules.DefaultPickXp);
        }

        // ---------- 统一发奖（镜像 DdShareKillXp 接收端门槛：!IsDead && IsAwakened） ----------

        internal static void TryGrant(Player attacker, float xp, string label)
        {
            if (attacker == null || !(xp > 0f)) return;
            if (attacker.IsDead()) return;
            if (attacker == Player.m_localPlayer)
            {
                var soul = SoulState.Ensure(attacker);
                if (soul == null || !soul.IsAwakened) return;
                soul.AddExp(xp);
                return;
            }
            long peer = CoopSyncManager.PeerIdOf(attacker);
            if (peer == 0L || ZRoutedRpc.instance == null)
            {
                if (!s_warnedPeerUnresolved)
                {
                    s_warnedPeerUnresolved = true;
                    LogWarning("无法解析采集者 peerId 或 ZRoutedRpc 未就绪，本次经验未发放（label=" + label + "）");
                }
                return;
            }
            ZRoutedRpc.instance.InvokeRoutedRPC(peer, "DdShareKillXp", xp, 0f, label);
        }

        // ---------- 反射读口（失败一律 fail-closed：0 / false，绝不回落「1 块」） ----------

        internal static int ReadHitAreaCount(MineRock rock)
        {
            try
            {
                if ((object)rock == null || MineRockAreasField == null) return 0;
                var areas = MineRockAreasField.GetValue(rock) as Collider[];
                return areas != null ? areas.Length : 0;
            }
            catch (Exception e)
            {
                LogWarning("MineRock 片区数读取异常（fail-closed）：" + e.Message);
                return 0;
            }
        }

        internal static int ReadHitAreaCount(MineRock5 vein)
        {
            try
            {
                if ((object)vein == null || MineRock5AreasField == null) return 0;
                var areas = MineRock5AreasField.GetValue(vein) as IList;
                return areas != null ? areas.Count : 0;
            }
            catch (Exception e)
            {
                LogWarning("MineRock5 片区数读取异常（fail-closed）：" + e.Message);
                return 0;
            }
        }

        internal static bool ReadHitAreaHealth(MineRock5 vein, int hitAreaIndex, out float health)
        {
            health = 0f;
            try
            {
                if ((object)vein == null || MineRock5AreasField == null) return false;
                var areas = MineRock5AreasField.GetValue(vein) as IList;
                if (areas == null || hitAreaIndex < 0 || hitAreaIndex >= areas.Count) return false;
                object area = areas[hitAreaIndex];
                if (area == null) return false;
                FieldInfo healthField = area.GetType().GetField("m_health", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (healthField == null) return false;
                object raw = healthField.GetValue(area);
                if (!(raw is float)) return false;
                health = (float)raw;
                return true;
            }
            catch (Exception e)
            {
                LogWarning("MineRock5 片区血量读取异常（fail-closed）：" + e.Message);
                return false;
            }
        }
    }

    // ---------------- 树（TreeBase.RPC_Damage） ----------------

    [HarmonyPatch(typeof(TreeBase), "RPC_Damage")]
    public static class PatchGatherXpTreeRpcDamage
    {
        public struct TreeState
        {
            public bool Valid;
            public float PreHealth;
            public float FullPool;
            public int MinToolTier;
        }

        [HarmonyPriority(Priority.Normal)]
        private static void Prefix(TreeBase __instance, out TreeState __state)
        {
            __state = default(TreeState);
            try
            {
                if (__instance == null) return;
                var nv = __instance.GetComponent<ZNetView>();
                if (nv == null || !nv.IsValid() || !nv.IsOwner()) return;
                ZDO zdo = nv.GetZDO();
                if (zdo == null) return;
                float fullPool = __instance.m_health;
                if (!(fullPool > 0f)) return;
                float preHealth = zdo.GetFloat("health", fullPool);
                if (!(preHealth > 0f)) return;
                __state.Valid = true;
                __state.PreHealth = preHealth;
                __state.FullPool = fullPool;
                __state.MinToolTier = __instance.m_minToolTier;
            }
            catch (Exception e)
            {
                GatheringXpHost.LogWarning("TreeBase.RPC_Damage prefix failed: " + e.Message);
            }
        }

        [HarmonyPriority(Priority.Normal)]
        private static void Postfix(HitData hit, TreeState __state)
        {
            try
            {
                if (!__state.Valid || hit == null) return;
                Player attacker = hit.GetAttacker() as Player;
                if (!GatheringXpRules.CanAttributeToPlayer(attacker != null, (byte)hit.m_hitType)) return;
                if (attacker == null) return;
                if (!hit.CheckToolTier(__state.MinToolTier, true)) return;
                float totalDamage = hit.GetTotalDamage();
                if (!(totalDamage > 0f)) return;
                float xp = GatheringXpRules.XpForEffectiveHit(__state.FullPool, __state.PreHealth, totalDamage, GatheringXpHost.TreeXp());
                GatheringXpHost.TryGrant(attacker, xp, GatheringXpHost.LabelTree);
            }
            catch (Exception e)
            {
                GatheringXpHost.LogWarning("TreeBase.RPC_Damage postfix failed: " + e.Message);
            }
        }
    }

    // ---------------- 单体石（MineRock.RPC_Hit，键名大写 "Health"+i） ----------------

    [HarmonyPatch(typeof(MineRock), "RPC_Hit")]
    public static class PatchGatherXpMineRockRpcHit
    {
        public struct MineRockState
        {
            public bool Valid;
            public float PreHealth;
            public float FullPool;
            public int MinToolTier;
        }

        [HarmonyPriority(Priority.Normal)]
        private static void Prefix(MineRock __instance, int hitAreaIndex, out MineRockState __state)
        {
            __state = default(MineRockState);
            try
            {
                if (__instance == null) return;
                var nv = __instance.GetComponent<ZNetView>();
                if (nv == null || !nv.IsValid() || !nv.IsOwner()) return;
                int areaCount = GatheringXpHost.ReadHitAreaCount(__instance);
                if (areaCount <= 0)
                {
                    if (!GatheringXpHost.s_warnedAreaCount)
                    {
                        GatheringXpHost.s_warnedAreaCount = true;
                        GatheringXpHost.LogWarning("MineRock 片区数读取失败（fail-closed，本次不给经验）");
                    }
                    return;
                }
                if (hitAreaIndex < 0 || hitAreaIndex >= areaCount) return;
                ZDO zdo = nv.GetZDO();
                if (zdo == null) return;
                float perHealth = __instance.GetHealth();
                float fullPool = perHealth * areaCount;
                if (!(perHealth > 0f) || !(fullPool > 0f)) return;
                float preHealth = zdo.GetFloat("Health" + hitAreaIndex, perHealth);
                if (!(preHealth > 0f)) return;
                __state.Valid = true;
                __state.PreHealth = preHealth;
                __state.FullPool = fullPool;
                __state.MinToolTier = __instance.m_minToolTier;
            }
            catch (Exception e)
            {
                GatheringXpHost.LogWarning("MineRock.RPC_Hit prefix failed: " + e.Message);
            }
        }

        [HarmonyPriority(Priority.Normal)]
        private static void Postfix(HitData hit, MineRockState __state)
        {
            try
            {
                if (!__state.Valid || hit == null) return;
                Player attacker = hit.GetAttacker() as Player;
                if (!GatheringXpRules.CanAttributeToPlayer(attacker != null, (byte)hit.m_hitType)) return;
                if (attacker == null) return;
                if (!hit.CheckToolTier(__state.MinToolTier)) return;
                float totalDamage = hit.GetTotalDamage();
                if (!(totalDamage > 0f)) return;
                float xp = GatheringXpRules.XpForEffectiveHit(__state.FullPool, __state.PreHealth, totalDamage, GatheringXpHost.StoneXp());
                GatheringXpHost.TryGrant(attacker, xp, GatheringXpHost.LabelStone);
            }
            catch (Exception e)
            {
                GatheringXpHost.LogWarning("MineRock.RPC_Hit postfix failed: " + e.Message);
            }
        }
    }

    // ---------------- 大矿脉（MineRock5.DamageArea；P1-1：前缀解码 ZDO health blob） ----------------

    [HarmonyPatch(typeof(MineRock5), "DamageArea")]
    public static class PatchGatherXpMineRock5DamageArea
    {
        public struct VeinState
        {
            public bool Valid;
            public float PreHealth;
            public float FullPool;
        }

        [HarmonyPriority(Priority.Normal)]
        private static void Prefix(MineRock5 __instance, int hitAreaIndex, out VeinState __state)
        {
            __state = default(VeinState);
            try
            {
                if (__instance == null) return;
                var nv = __instance.GetComponent<ZNetView>();
                if (nv == null || !nv.IsValid() || !nv.IsOwner()) return;

                int areaCount = GatheringXpHost.ReadHitAreaCount(__instance);
                if (areaCount <= 0)
                {
                    if (!GatheringXpHost.s_warnedAreaCount)
                    {
                        GatheringXpHost.s_warnedAreaCount = true;
                        GatheringXpHost.LogWarning("MineRock5 片区数读取失败（fail-closed，本次不给经验）");
                    }
                    return;
                }
                if (hitAreaIndex < 0 || hitAreaIndex >= areaCount) return;

                ZDO zdo = nv.GetZDO();
                if (zdo == null) return;

                float mineHpMult = Game.instance != null ? Game.instance.m_worldLevelMineHPMultiplier : 0f;
                float perArea = GatheringXpRules.ComputeVeinPerAreaHealth(__instance.m_health, Game.m_worldLevel, mineHpMult);
                float fullPool = GatheringXpRules.ComputeVeinFullPool(areaCount, perArea);
                if (!(fullPool > 0f)) return;

                // 前缀必须解码 ZDO 里 LoadHealth() 会读到的真值（不能直读内存血量：所有权转移后内存可滞后 ≤10s ⇒ 超发）。
                float[] blob = null;
                string blobText = zdo.GetString(ZDOVars.s_health);
                if (!string.IsNullOrEmpty(blobText))
                {
                    try
                    {
                        ZPackage pkg = new ZPackage(Convert.FromBase64String(blobText));
                        int count = pkg.ReadInt();
                        if (count > 0)
                        {
                            blob = new float[count];
                            for (int i = 0; i < count; i++) blob[i] = pkg.ReadSingle();
                        }
                        else
                        {
                            blob = new float[0];
                        }
                    }
                    catch (Exception e)
                    {
                        if (!GatheringXpHost.s_warnedBlobDecode)
                        {
                            GatheringXpHost.s_warnedBlobDecode = true;
                            GatheringXpHost.LogWarning("MineRock5 血量 blob 解码失败（fail-closed，本次不给经验）：" + e.Message);
                        }
                        return;
                    }
                }

                float preHealth = GatheringXpRules.ResolveAreaPreHealth(blob, hitAreaIndex, perArea);
                if (!(preHealth > 0f)) return;
                __state.Valid = true;
                __state.PreHealth = preHealth;
                __state.FullPool = fullPool;
            }
            catch (Exception e)
            {
                GatheringXpHost.LogWarning("MineRock5.DamageArea prefix failed: " + e.Message);
            }
        }

        [HarmonyPriority(Priority.Normal)]
        private static void Postfix(MineRock5 __instance, int hitAreaIndex, HitData hit, VeinState __state)
        {
            try
            {
                if (!__state.Valid || hit == null) return;
                Player attacker = hit.GetAttacker() as Player;
                if (!GatheringXpRules.CanAttributeToPlayer(attacker != null, (byte)hit.m_hitType)) return;
                if (attacker == null) return;
                float postHealth;
                if (!GatheringXpHost.ReadHitAreaHealth(__instance, hitAreaIndex, out postHealth)) return;
                float xp = GatheringXpRules.XpForHealthDelta(__state.FullPool, __state.PreHealth, postHealth, GatheringXpHost.VeinXp());
                GatheringXpHost.TryGrant(attacker, xp, GatheringXpHost.LabelVein);
            }
            catch (Exception e)
            {
                GatheringXpHost.LogWarning("MineRock5.DamageArea postfix failed: " + e.Message);
            }
        }
    }

    // ---------------- 植物拾取 / 耕地收获（Pickable.RPC_Pick，owner 端唯一成功提交点） ----------------

    [HarmonyPatch(typeof(Pickable), "RPC_Pick")]
    public static class PatchGatherXpPickableRpcPick
    {
        public struct PickableState
        {
            public bool Valid;
            public bool IsBotanical;
        }

        [HarmonyPriority(Priority.Normal)]
        private static void Prefix(Pickable __instance, out PickableState __state)
        {
            __state = default(PickableState);
            try
            {
                if (__instance == null) return;
                var nv = __instance.GetComponent<ZNetView>();
                if (nv == null || !nv.IsValid() || !nv.IsOwner()) return;
                if (__instance.GetPicked()) return;
                __state.Valid = true;
                __state.IsBotanical = WorldHookRuntime.IsBotanicalPickable(__instance);
            }
            catch (Exception e)
            {
                GatheringXpHost.LogWarning("Pickable.RPC_Pick prefix failed: " + e.Message);
            }
        }

        [HarmonyPriority(Priority.Normal)]
        private static void Postfix(long sender, PickableState __state)
        {
            try
            {
                if (!__state.Valid || !__state.IsBotanical) return;
                Player picker = CoopSyncManager.FindPlayerByPeer(sender);
                if (picker == null)
                {
                    if (!GatheringXpHost.s_warnedSenderUnresolved)
                    {
                        GatheringXpHost.s_warnedSenderUnresolved = true;
                        GatheringXpHost.LogWarning("Pickable.RPC_Pick 无法反查采集者（sender=" + sender + "），本次不给经验");
                    }
                    return;
                }
                GatheringXpHost.TryGrant(picker, GatheringXpHost.PickXp(), GatheringXpHost.LabelPick);
            }
            catch (Exception e)
            {
                GatheringXpHost.LogWarning("Pickable.RPC_Pick postfix failed: " + e.Message);
            }
        }
    }
}
