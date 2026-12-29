using System.Collections.Generic;
using UnityEngine;

namespace DouluoDalu
{
    /// <summary>
    /// A02（联机视觉 · Tier 1 收窄版）：远端领域边界的生命周期运行时。
    ///
    /// · <see cref="RegisterRemoteZone"/>（10 参旧签名转发 15 参新重载）建一个本机视觉宿主（子件 = 既有 <see cref="DdZoneBoundaryVfx"/>，
    ///   与本地领域边界同款呼吸环，零新渲染类；Wave 1 起另按需补 <see cref="ZoneCircleParticles"/> / <see cref="DdSkyfallVfx"/> /
    ///   <see cref="DdRemoteChannelShapeWire"/>）；接受有限正时长，以及 B-1 的 duration==0 无限存续哨兵；
    /// · <see cref="Tick"/> 每拍判 到期 / 施法者缺席或死亡 / 走远挂起（复用 <see cref="DdEntityLifecycleRules"/>
    ///   单源）并清场；无限域不按时间到期（只认施法者缺席/死亡 + 结束通知 + 退世界）；
    /// · <see cref="EndRemoteZone"/> 响应施法端的「区域结束」通知（领域提前结束：开关关闭/手动引爆/
    ///   魂力耗尽/死亡/销毁）；
    /// · <see cref="ResetOnExitWorld"/> 退出世界整清。
    ///
    /// 生命周期红线：除 B-1 无限域外，远端领域圈只认有限正时长；纯判据在 Core
    /// <see cref="SkillCastRangeRules"/>（xUnit 直测）。
    /// </summary>
    public static class RemoteCastAreaRuntime
    {
        /// <summary>远端领域边界条目（发送者 peer + zoneId 唯一配对）。</summary>
        private sealed class RemoteZoneEntry
        {
            public long SenderPeer;
            public int ZoneId;
            public Player Caster;
            public GameObject Host;
            public DdZoneBoundaryVfx Boundary;
            public ZoneCircleVfx Circle;
            /// <summary>Wave 1 #34：远端领域飘落粒子（与本地 DdPersistentZone 同一件；只给领域）。</summary>
            public ZoneCircleParticles Particles;
            /// <summary>Wave 1 #34：远端领域周期天降（与本地 DdPersistentZone 同一件；preset 命中四天降预设时造）。</summary>
            public DdSkyfallVfx Skyfall;
            /// <summary>Wave 1 #33：远端 cone/line 引导的外圈线框（圆引导/领域/陷阱恒 null）。</summary>
            public DdRemoteChannelShapeWire ShapeWire;
            public float SpawnAt;
            public float Duration;
            /// <summary>B-1：无限存续开关域（duration==0 哨兵）——不按时间到期，只认施法者缺席/死亡与结束通知。</summary>
            public bool Unbounded;
            public bool Shown = true;
        }

        private static readonly Dictionary<string, RemoteZoneEntry> s_zones = new Dictionary<string, RemoteZoneEntry>();

        private static string ZoneKey(long senderPeer, int zoneId)
        {
            return senderPeer.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" +
                   zoneId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// 登记/刷新一个远端领域边界。只接受有限正时长与有效半径（其余直接不画——不留残留）。
        /// 视觉件 = 宿主 GameObject + 既有 <see cref="DdZoneBoundaryVfx"/> 子节点（与本地领域边界同款）；
        /// Slice 4c：同宿主再挂一枚远端旋转法阵 <see cref="ZoneCircleVfx"/>（kind="zone"）。
        /// Wave 1（联机表现 C）：另开 15 参重载 —— #34 补领域飘落粒子 + 周期天降；#33 引导圆心跟随 + cone/line 线框。
        /// outerRgb &lt; 0（旧包缺字段）⇒ 外圈回退用 color；element 空/非法 ⇒ 法阵自然回落中性徽章。
        /// 刷新旧条目（同 key 已在场）⇒ 瞬换不淡出。
        /// Slice 9a：zoneKind（0=领域 / 1=陷阱 / 2=引导，其余归一 0）→ 法阵 kind="zone"/"trap"/"channel"。
        /// <para>Wave 1（联机表现 C）：保留本 10 参签名（ZoneCircleRemoteLockTests 签名锁），转发新重载。</para>
        /// </summary>
        public static bool RegisterRemoteZone(long senderPeer, int zoneId, Player caster, Vector3 center,
            float radius, float duration, Color color, string element, int outerRgb, int zoneKind)
        {
            return RegisterRemoteZone(senderPeer, zoneId, caster, center, radius, duration, color, element,
                outerRgb, zoneKind, "", false, AimShapeKind.None, 0f, 0f);
        }

        /// <summary>
        /// 同 <see cref="RegisterRemoteZone(long, int, Player, Vector3, float, float, Color, string, int, int)"/>，
        /// 并带 Wave 1（联机表现 C）新增的纯远端重建输入（协议零改动，全部来自现有 33 段载荷/施放快照）：
        /// · <paramref name="preset"/>：本机解析后的主预设名（#34 周期天降判据 SkyfallRules.KindOf）；
        /// · <paramref name="followCaster"/>：引导圆心是否每帧跟施法者（#33，自体型选敌）；
        /// · <paramref name="shapeKind"/><paramref name="shapeB"/><paramref name="yawDeg"/>：
        ///   cone/line 引导的形状（#33；radius 复用为锥深度/线长，shapeB = 锥张角/线宽）；
        ///   非 Cone/Line ⇒ None（圆引导/领域/陷阱仍走原边界环 + 法阵）。
        /// </summary>
        public static bool RegisterRemoteZone(long senderPeer, int zoneId, Player caster, Vector3 center,
            float radius, float duration, Color color, string element, int outerRgb, int zoneKind,
            string preset, bool followCaster, AimShapeKind shapeKind, float shapeB, float yawDeg)
        {
            if (caster == null || caster == Player.m_localPlayer) return false;
            if (zoneId == 0 || !SkillCastRangeRules.IsFinite(radius) || radius <= 0f) return false;
            // B-1（F-08）：接受 duration==0 作「无限存续开关域」哨兵（签名不改，避 ZoneCircleRemoteLockTests 锁）；
            // 负/NaN/Inf 仍拒。有限域与旧口径逐位一致。
            if (!SkillCastRangeRules.IsFinite(duration) || duration < 0f) return false;
            bool unbounded = duration == 0f;
            float safeDuration = unbounded ? 0f : SkillCastRangeRules.SanitizeZoneDuration(duration);
            if (!unbounded && safeDuration <= 0f) return false;

            string key = ZoneKey(senderPeer, zoneId);
            RemoteZoneEntry old;
            if (s_zones.TryGetValue(key, out old))
            {
                // 刷新旧条目：瞬换不淡出（设计 §10 Q2）
                DestroyEntry(key, old);
            }

            // 2026-12-20 远端青蓝简化（尘拍板）：载荷 element/outerRgb 仍照收（协议兼容），但远端队友画法不再消费它们，
            // 统一青蓝简化样式（骨架双层反向转 + 外圈环带；无元素纹层/无元素徽章/无日月/无粒子/无天降）。
            Color teammateColor = new Color(ZoneCircleRules.TeammateColorR, ZoneCircleRules.TeammateColorG, ZoneCircleRules.TeammateColorB, 1f);

            // Slice 9a：区域类型 → 法阵骨架族（0=领域 / 1=陷阱 / 2=引导；归一与映射单源在 Core）
            int zoneKindNormalized = SkillCastRangeRules.NormalizeZoneKind(zoneKind);
            string circleKind = SkillCastRangeRules.ZoneCircleKindOf(zoneKind);
            bool channel = zoneKindNormalized == SkillCastRangeRules.ZoneKindChannel;
            // Wave 1 #33：cone/line 引导（形状由发送端显式传回；非法形状回落既有圆/领域分支）
            bool shapeWire = channel
                && (shapeKind == AimShapeKind.Cone || shapeKind == AimShapeKind.Line)
                && SkillCastRangeRules.IsFinite(shapeB) && shapeB > 0f;

            var host = new GameObject("dd_remote_zone_boundary");
            host.transform.position = center;
            float now = Time.time;
            DdZoneBoundaryVfx boundary = null;
            ZoneCircleVfx circle = null;
            DdRemoteChannelShapeWire shapeWireVfx = null;
            if (SkillGovernanceConfig.ZoneBoundaryVisible())
            {
                if (shapeWire)
                {
                    // Wave 1 #33：cone/line 引导远端外圈线框（不叠圆边界/法阵/粒子，与本地同口径）
                    shapeWireVfx = DdRemoteChannelShapeWire.Spawn(host.transform, shapeKind, radius, shapeB, yawDeg,
                        teammateColor, followCaster ? caster.transform : null);
                }
                else
                {
                    // 远端外圈 + 法阵均为青蓝简化版（只骨架双层 + 外圈环带；无纹层/徽章/日月/粒子/天降）。
                    boundary = DdZoneBoundaryVfx.Spawn(host.transform, radius, teammateColor);
                    circle = ZoneCircleVfx.SpawnTeammate(host.transform, radius, circleKind);
                }
            }
            // Slice 9b：引导（kind=2）远端径向软边揭幕 —— 初始化到进度 0，再由 DdRemoteChannelGrow 每帧用既有公共 API 驱动
            if (circle != null && zoneKindNormalized == SkillCastRangeRules.ZoneKindChannel)
            {
                circle.SetReveal(0f);
                circle.SetAlpha(ZoneCircleRules.ChannelCircleFadeInMinAlpha);
                var grow = host.AddComponent<DdRemoteChannelGrow>();
                grow.Circle = circle;
                grow.Duration = safeDuration;
                grow.SpawnAt = now;
                grow.Follower = followCaster ? caster.transform : null;
            }
            // Wave 1 #33：引导圆心跟随施法者（宿主每帧钉到施法者位置；线框/法阵作为子节点随之移动）
            if (channel && followCaster)
            {
                var follow = host.AddComponent<DdRemoteChannelFollow>();
                follow.Follower = caster.transform;
            }
            var entry = new RemoteZoneEntry
            {
                SenderPeer = senderPeer,
                ZoneId = zoneId,
                Caster = caster,
                Host = host,
                Boundary = boundary,
                Circle = circle,
                ShapeWire = shapeWireVfx,
                SpawnAt = now,
                Duration = safeDuration,
                Unbounded = unbounded,
                Shown = true,
            };
            s_zones[key] = entry;
            return true;
        }

        /// <summary>响应施法端的「区域结束」通知（领域提前结束：开关关闭/手动引爆/魂力耗尽/死亡/销毁）。</summary>
        public static bool EndRemoteZone(long senderPeer, int zoneId)
        {
            if (zoneId == 0) return false;
            string key = ZoneKey(senderPeer, zoneId);
            RemoteZoneEntry entry;
            if (!s_zones.TryGetValue(key, out entry)) return false;
            if (!SkillCastRangeRules.AreaEndMatches(senderPeer, zoneId, entry.SenderPeer, entry.ZoneId)) return false;
            // 结束通知：法阵先淡出（脱离宿主 0.5s 自毁），再销毁边界宿主（设计 §10 Q2）
            FadeEntry(key, entry);
            return true;
        }

        /// <summary>每拍清场/显隐（调用点 = CoopSyncManager.TickVisualMirror 的 0.25s 拍子内）。</summary>
        public static void Tick()
        {
            if (s_zones.Count == 0) return;
            if (ZNetScene.instance == null)
            {
                ResetOnExitWorld();
                return;
            }
            List<string> deadKeys = null;
            foreach (var kv in s_zones)
            {
                RemoteZoneEntry e = kv.Value;
                if (e == null || e.Host == null)
                {
                    if (deadKeys == null) deadKeys = new List<string>();
                    deadKeys.Add(kv.Key);
                    continue;
                }
                bool casterMissingOrDead = e.Caster == null || e.Caster.IsDead() || !IsCasterPresent(e.Caster);
                if (SkillCastRangeRules.ZoneShouldDespawn(Time.time, e.SpawnAt, e.Duration, casterMissingOrDead, e.Unbounded))
                {
                    if (deadKeys == null) deadKeys = new List<string>();
                    deadKeys.Add(kv.Key);
                    continue;
                }
                // 走远挂起：与本地领域同一份 64m 判据（DdEntityLifecycleRules.ShouldSuspend）。
                bool suspended = false;
                if (e.Caster != null)
                {
                    Vector3 cp = e.Caster.transform.position;
                    Vector3 hp = e.Host.transform.position;
                    float dx = cp.x - hp.x;
                    float dz = cp.z - hp.z;
                    suspended = DdEntityLifecycleRules.ShouldSuspend(Mathf.Sqrt(dx * dx + dz * dz));
                }
                bool shown = !suspended;
                if (shown != e.Shown)
                {
                    if (e.Boundary != null) e.Boundary.SetShown(shown);
                    if (e.Circle != null) e.Circle.SetShown(shown);
                    if (e.Particles != null) e.Particles.SetShown(shown);
                    if (e.Skyfall != null) e.Skyfall.SetShown(shown);
                    if (e.ShapeWire != null) e.ShapeWire.SetShown(shown);
                    e.Shown = shown;
                }
            }
            if (deadKeys != null)
            {
                for (int i = 0; i < deadKeys.Count; i++)
                {
                    RemoteZoneEntry e;
                    if (s_zones.TryGetValue(deadKeys[i], out e))
                    {
                        // 到期/施法者死亡/缺席清理：法阵淡出 + 边界宿主销毁（设计 §10 Q2）
                        FadeEntry(deadKeys[i], e);
                    }
                }
            }
        }

        /// <summary>
        /// 淡出式清理（设计 §10 Q2）：EndRemoteZone / Tick 到期·死亡 走这里 ——
        /// 先让法阵 <see cref="ZoneCircleVfx.BeginFade"/>（自己 SetParent(null) 脱离宿主、0.5s 淡出后自毁），
        /// 再销毁边界宿主（外圈立刻隐）。只允许在非卸载场景（Tick 已把退世界引到 ResetOnExitWorld）。
        /// </summary>
        private static void FadeEntry(string key, RemoteZoneEntry entry)
        {
            s_zones.Remove(key);
            if (entry == null) return;
            if (entry.Circle != null) entry.Circle.BeginFade();
            DestroyHost(entry);
        }

        /// <summary>瞬删（刷新旧条目专用，不淡出）。</summary>
        private static void DestroyEntry(string key, RemoteZoneEntry entry)
        {
            s_zones.Remove(key);
            DestroyHost(entry);
        }

        private static void DestroyHost(RemoteZoneEntry entry)
        {
            if (entry != null && entry.Host != null)
            {
                UnityEngine.Object.Destroy(entry.Host);
                entry.Host = null;
                entry.Boundary = null;
                entry.Circle = null;
                entry.Particles = null;
                entry.Skyfall = null;
                entry.ShapeWire = null;
            }
        }

        /// <summary>
        /// 远端引导（kind=2）径向揭幕 —— 每帧按 elapsed/duration 用公共 API
        /// SetReveal / SetAlpha 驱动法阵（真实尺寸不缩放；进度单源 ZoneCircleRules.ScaleForProgress；零分配；零 catch）。
        /// 自然到期/结束清场仍由 Tick / EndRemoteZone / 退世界（既有路径）。
        /// </summary>
        private sealed class DdRemoteChannelGrow : MonoBehaviour
        {
            public ZoneCircleVfx Circle;
            public float Duration;
            public float SpawnAt;
            /// <summary>Wave 1 #33：圆心跟随目标（非 null ⇒ 每帧把宿主钉到施法者位置；aim_point 锚点恒 null = 钉点）。</summary>
            public Transform Follower;

            void Update()
            {
                if (Follower != null) transform.position = Follower.position;
                if (Circle == null) return;
                float progress = Duration > 0f ? (Time.time - SpawnAt) / Duration : 1f;
                float grow = ZoneCircleRules.ScaleForProgress(progress);
                Circle.SetReveal(grow);
                Circle.SetAlpha(ZoneCircleRules.ChannelCircleFadeInMinAlpha + (1f - ZoneCircleRules.ChannelCircleFadeInMinAlpha) * grow);
            }
        }

        /// <summary>施法者实例是否仍在场（断线/退视野后 Unity 对象可能被销毁或不在玩家表里）。</summary>
        private static bool IsCasterPresent(Player caster)
        {
            if (caster == null) return false;
            var players = Player.GetAllPlayers();
            if (players == null) return false;
            for (int i = 0; i < players.Count; i++)
            {
                if (players[i] == caster) return true;
            }
            return false;
        }

        /// <summary>退出世界整清（远端圈宿主全部销毁 + 待发领域账清空）。退世界不淡出（直接删，卸载守卫由 Tick 的 ZNetScene 判空引到这里）。</summary>
        public static void ResetOnExitWorld()
        {
            foreach (var kv in s_zones)
            {
                RemoteZoneEntry e = kv.Value;
                if (e != null && e.Host != null) UnityEngine.Object.Destroy(e.Host);
            }
            s_zones.Clear();
            RemoteCastPayloadBuilder.ResetOnExitWorld();
        }
    }
}
