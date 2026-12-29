using System;
using System.Collections.Generic;
using UnityEngine;

namespace DouluoDalu
{
    // ============================================================================================
    // P2 波 · 片 2 · P2-1「隐形 / 烟幕遮蔽」——宿主运行时（发布端 + 观察端只读判据）。
    //
    // 所有判据与常量的**数字/字面量单源**在 Core SkillConcealRules（本文件禁写第二份四键字面量、
    // 禁写租约/节拍时长字面量——源码锁 ④⑥ 钉死）。
    // 本文件只干三件事：
    //   ① 发布端：每 0.5s 一拍，把「本地隐形 / 遮住我的圆 / 无」三态写进**自己**玩家 ZDO 的四键；
    //   ② 观察端 O(1)：读**目标自己**的 ZDO 现算（IsAbsolutelyConcealed / BlocksSightBySmoke），
    //      不枚举其他玩家、不依赖任何本地域对象（队友端零域对象也能判，T9）；
    //   ③ 域表：自己造的烟幕（DdPersistentZone 登记/注销）作为发布端的候选圆之一。
    //
    // 时间基准：UntilAt 一律网络时钟（SoulRing.NetNow() = ZNet.GetTimeSeconds）；
    // 域的 _expireAt 是 Time.time 口径 ⇒ 登记时换算（偏移取登记瞬间，域存续 ≤10s 内漂移可忽略）。
    // ============================================================================================

    /// <summary>
    /// 隐形/烟幕的宿主运行时。挂 <c>DouluoDalu.Update</c> 的 in-world 分支（Tick）、
    /// 退世界分支（Reset）、<c>CombatPatches</c> 出伤核销点（OnOutgoingAttack）。
    /// </summary>
    public static class SkillConcealRuntime
    {
        private sealed class LocalZone
        {
            public int Handle;
            public float X;
            public float Z;
            public float Radius;
            public float UntilAt;   // 网络时钟域
        }

        private static readonly List<LocalZone> s_localZones = new List<LocalZone>();
        private static int s_nextHandle = 1;
        private static float s_nextPublishAt;
        private static bool s_hasPublished;
        private static bool s_publishedConcealed;

        // ---------------- 本地域表（自己造的烟幕；只有施法者端登记） ----------------

        /// <summary>
        /// 登记自己造的烟幕域（DdPersistentZone.Init / 恢复挂起时调用）。返回句柄，0 语义不存在。
        /// <paramref name="expireAtTimeTime"/> 是域到期时刻（Time.time 口径），此处换算进网络时钟域。
        /// </summary>
        public static int RegisterLocalZone(float x, float z, float radius, float expireAtTimeTime)
        {
            var zone = new LocalZone
            {
                Handle = s_nextHandle++,
                X = x,
                Z = z,
                Radius = radius,
                UntilAt = SoulRing.NetNow() + Mathf.Max(0f, expireAtTimeTime - Time.time)
            };
            s_localZones.Add(zone);
            return zone.Handle;
        }

        /// <summary>注销本地域（DdPersistentZone.OnDestroy / 挂起时调用；句柄 0 幂等）。</summary>
        public static void UnregisterLocalZone(int handle)
        {
            if (handle == 0) return;
            for (int i = s_localZones.Count - 1; i >= 0; i--)
            {
                if (s_localZones[i].Handle == handle)
                {
                    s_localZones.RemoveAt(i);
                    return;
                }
            }
        }

        /// <summary>退世界清（域表 + 发布状态；ZDO 四键不写——租约 1.5s 自失效，T7）。</summary>
        public static void Reset()
        {
            s_localZones.Clear();
            s_nextPublishAt = 0f;
            s_hasPublished = false;
            s_publishedConcealed = false;
        }

        // ---------------- 发布端（只写本地玩家自己的 ZDO） ----------------

        /// <summary>
        /// 每 0.5s 一拍（本地 Time.time 节拍；租约长度/网络时刻用 NetNow）。挂在主 Update in-world 分支。
        /// </summary>
        public static void Tick(Player player, SoulState soul)
        {
            if (player == null || soul == null) return;
            if (Time.time < s_nextPublishAt) return;
            s_nextPublishAt = Time.time + SkillConcealRules.PublishIntervalSeconds;
            Publish(player, soul);
        }

        private static void Publish(Player player, SoulState soul)
        {
            ZDO zdo = OwnZdo(player);
            if (zdo == null) return;
            float now = SoulRing.NetNow();

            // 候选圆①：自己造的烟幕（已过期的不可信）
            var own = new List<ConcealCircle>(s_localZones.Count);
            for (int i = 0; i < s_localZones.Count; i++)
            {
                LocalZone z = s_localZones[i];
                if (!SkillConcealRules.IsLeaseActive(z.UntilAt, now)) continue;
                own.Add(new ConcealCircle(z.X, z.Z, z.Radius, z.UntilAt));
            }

            // 候选圆②：其他玩家 ZDO 上仍在租约内且 radius>0 的圆（≤8 人、0.5s 一次，开销可忽略）
            var peers = new List<ConcealCircle>(4);
            List<Player> all = Player.GetAllPlayers();
            for (int i = 0; i < all.Count; i++)
            {
                Player p = all[i];
                if (p == null || p == player) continue;
                ZDO pz = OwnZdo(p);
                if (pz == null) continue;
                float until = pz.GetFloat(SkillConcealRules.KeyUntil, 0f);
                if (!SkillConcealRules.IsLeaseActive(until, now)) continue;
                float radius = pz.GetFloat(SkillConcealRules.KeyRadius, 0f);
                if (SkillConcealRules.IsAbsolute(radius)) continue;   // 绝对隐形不构成可采用的圆
                peers.Add(new ConcealCircle(
                    pz.GetFloat(SkillConcealRules.KeyCx, 0f),
                    pz.GetFloat(SkillConcealRules.KeyCz, 0f),
                    radius, until));
            }

            ConcealSelfState st = SkillConcealRules.ResolveSelf(
                SkillPrimitiveRunner.PeekFlag(soul, SkillConcealRules.FlagStealth),
                player.transform.position.x,
                player.transform.position.z,
                now,
                SkillConcealRules.LeaseSeconds,
                own,
                peers);

            if (!st.Concealed)
            {
                // 清态只写一次（后续未遮蔽拍不重复写 ZDO，零同步抖动）；有遮蔽史 ⇒ 立即清残影
                if (!s_hasPublished || s_publishedConcealed)
                {
                    WriteZdo(zdo, 0f, 0f, 0f, 0f);
                    s_publishedConcealed = false;
                    s_hasPublished = true;
                }
                return;
            }
            WriteZdo(zdo, st.UntilAt, st.Cx, st.Cz, st.Radius);
            s_publishedConcealed = true;
            s_hasPublished = true;
        }

        private static void WriteZdo(ZDO zdo, float until, float x, float z, float radius)
        {
            zdo.Set(SkillConcealRules.KeyUntil, until);
            zdo.Set(SkillConcealRules.KeyCx, x);
            zdo.Set(SkillConcealRules.KeyCz, z);
            zdo.Set(SkillConcealRules.KeyRadius, radius);
        }

        private static ZDO OwnZdo(Player player)
        {
            ZNetView nv = player.GetComponent<ZNetView>();
            return nv != null ? nv.GetZDO() : null;
        }

        // ---------------- 解除时机（CombatPatches 出伤核销点唯一调用） ----------------

        /// <summary>
        /// 出伤即解除（T2）：本地玩家造成一次伤害结算 ⇒ 清 dd_stealth 旗标 + 同帧把四键写 0。
        /// 烟幕**不清**：幕是位置语义不是姿态语义，攻击不暴露「幕内」状态。
        /// </summary>
        public static void OnOutgoingAttack(Player player, SoulState soul)
        {
            if (player == null || soul == null) return;
            SkillPrimitiveRunner.TryConsumeFlag(soul, SkillConcealRules.FlagStealth, out _);
            ZDO zdo = OwnZdo(player);
            if (zdo != null)
            {
                WriteZdo(zdo, 0f, 0f, 0f, 0f);
                s_publishedConcealed = false;
                s_hasPublished = true;
            }
        }

        // ---------------- 观察端（三处 Harmony Postfix 的唯一判据来源，O(1) 只读目标 ZDO） ----------------

        /// <summary>
        /// 绝对隐形（radius&lt;=0 且租约有效）——<c>Player.GetStealthFactor</c> Postfix 判据。
        /// 烟幕（radius&gt;0）**不走这里**（否则烟幕变绝对隐身，T4 破）。
        /// </summary>
        public static bool IsAbsolutelyConcealed(Player player)
        {
            if (player == null) return false;
            ZDO zdo = OwnZdo(player);
            if (zdo == null) return false;
            if (!SkillConcealRules.IsLeaseActive(zdo.GetFloat(SkillConcealRules.KeyUntil, 0f), SoulRing.NetNow())) return false;
            return SkillConcealRules.IsAbsolute(zdo.GetFloat(SkillConcealRules.KeyRadius, 0f));
        }

        /// <summary>
        /// 烟幕遮蔽（radius&gt;0 且租约有效且观察者在圆外）——静态 <c>BaseAI.CanSeeTarget(Transform…)</c> Postfix 判据。
        /// 目标一侧已自证「我在幕内」（它发布的圆必然包含它自己），这里只拿观察者水平位置比一次。
        /// </summary>
        public static bool BlocksSightBySmoke(Vector3 observerPos, Character target)
        {
            if (target == null) return false;
            ZNetView nv = target.GetComponent<ZNetView>();
            if (nv == null) return false;
            ZDO zdo = nv.GetZDO();
            if (zdo == null) return false;
            if (!SkillConcealRules.IsLeaseActive(zdo.GetFloat(SkillConcealRules.KeyUntil, 0f), SoulRing.NetNow())) return false;
            float radius = zdo.GetFloat(SkillConcealRules.KeyRadius, 0f);
            if (SkillConcealRules.IsAbsolute(radius)) return false;
            return SkillConcealRules.BlocksSight(
                observerPos.x, observerPos.z,
                zdo.GetFloat(SkillConcealRules.KeyCx, 0f),
                zdo.GetFloat(SkillConcealRules.KeyCz, 0f),
                radius);
        }
    }
}
