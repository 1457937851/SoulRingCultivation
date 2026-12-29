using System.Collections.Generic;
using UnityEngine;

namespace DouluoDalu
{
    /// <summary>
    /// 联机表现 C · Wave 2：事件期视觉（`DdSkillFxEvent`，RPC 注册数 38）的唯一发送口与接收分派。
    /// <para>
    /// 载荷 = ZPackage{ int kind, string payload }（Core <see cref="SkillFxEventCodec"/> 编解码，fail-closed）。
    /// 发送守卫照 <c>CoopSyncManager.SendSkillCastVisualExBySkillId</c> 同款：单机零包 / 非本机施法者零包 /
    /// ZDOID 无效零包；每秒每发送者预算 <see cref="SkillFxEventLimits.MaxPacketsPerSecondPerSender"/> 包，
    /// 超限整包丢弃并只记一次 Debug（窗口随 <see cref="ResetOnExitWorld"/> 归零）。
    /// </para>
    /// <para>
    /// 纪律：本文件**零 catch**（Gate b 对新增文件是 actual&gt;0 即红）；接收只做「解析 + 分派」，
    /// 自身回环（`InvokeRoutedRPC(Everybody)` 会回显给本机）在 OnRpc 里按「施法者是本机玩家」跳过。
    /// 远端重建一律纯表现（不结算 / 不碰撞 / 不碰 SkillHitScope）。
    /// </para>
    /// </summary>
    public static class RemoteCastFxRuntime
    {
        private const float BudgetWindowSeconds = 1f;

        private static float s_budgetWindowStart;
        private static int s_budgetCount;
        private static bool s_budgetOverflowLogged;
        private static readonly HashSet<int> s_unknownKindLogged = new HashSet<int>();
        private static readonly HashSet<string> s_parseErrorLogged = new HashSet<string>();
        /// <summary>延迟播放中的 EventFx 宿主（当前唯一用途 = OverloadBurst 0.28s 蓄能延迟）；退世界清场必清。</summary>
        private static readonly List<DdDelayedFx> s_delayed = new List<DdDelayedFx>();

        /// <summary>
        /// 发送守卫（与 SendSkillCastVisualExBySkillId 同口径）：只发本机玩家施放、联机有 peer、ZDOID 有效时。
        /// 单机（含房主单人局域网）零包；非本机施法者零包。
        /// </summary>
        public static bool CanSend(Player caster)
        {
            if (caster == null || caster != Player.m_localPlayer) return false;
            if (ZRoutedRpc.instance == null || ZNet.instance == null) return false;
            if (ZNet.instance.GetPeerConnections() <= 0) return false;
            if (caster.GetZDOID().IsNone()) return false;
            return true;
        }

        private static bool TryConsumeBudget()
        {
            float now = Time.time;
            if (now - s_budgetWindowStart >= BudgetWindowSeconds)
            {
                s_budgetWindowStart = now;
                s_budgetCount = 0;
                s_budgetOverflowLogged = false;
            }
            if (s_budgetCount >= SkillFxEventLimits.MaxPacketsPerSecondPerSender)
            {
                if (!s_budgetOverflowLogged && DouluoPlugin.Log != null)
                {
                    s_budgetOverflowLogged = true;
                    DouluoPlugin.Log.LogDebug("[FxEvent] 事件包超过预算（" + SkillFxEventLimits.MaxPacketsPerSecondPerSender
                        + " 包/秒/发送者），本窗口后续事件已丢弃");
                }
                return false;
            }
            s_budgetCount++;
            return true;
        }

        /// <summary>唯一发包口（kind 闭集 + 守卫 + 预算全过才写 ZPackage 广播）。</summary>
        public static bool SendPacket(Player caster, int kind, string payload)
        {
            if (!SkillFxEventKind.IsKnown(kind)) return false;
            if (!CanSend(caster)) return false;
            if (string.IsNullOrEmpty(payload)) return false;
            if (!TryConsumeBudget()) return false;
            var pkg = new ZPackage();
            pkg.Write(kind);
            pkg.Write(payload);
            ZRoutedRpc.instance.InvokeRoutedRPC(ZRoutedRpc.Everybody, CoopSyncManager.RpcSkillFxEvent, pkg);
            return true;
        }

        /// <summary>广播一波弹道（kind 1）——发送点全走这里（编解码单源，绝不手拼文本）。</summary>
        public static void SendProjectileVolley(Player caster, SkillFxProjectileVolley volley)
        {
            if (volley == null) return;
            SendPacket(caster, SkillFxEventKind.ProjectileVolley, SkillFxEventCodec.SerializeVolley(volley));
        }

        /// <summary>广播一跳链跳（kind 2）：from/to 为本地实际弧线端点（已含 +1.2m 头高）。</summary>
        public static void SendChainHop(Player caster, string skillId, Vector3 from, Vector3 to, float duration, Color color)
        {
            var hop = new SkillFxChainHop
            {
                SkillId = skillId ?? "",
                From = ToDd(from),
                To = ToDd(to),
                Duration = duration,
                Rgb = SkillFxEventRules.PackRgb(color.r, color.g, color.b),
            };
            SendPacket(caster, SkillFxEventKind.ChainHop, SkillFxEventCodec.SerializeChainHop(hop));
        }

        /// <summary>广播一次位移首尾（kind 4）：from/to 为本地 fx_backstab / fx_crit 的实际落点（已含抬升）。</summary>
        public static void SendDashTrail(Player caster, string skillId, Vector3 from, Vector3 to)
        {
            var trail = new SkillFxDashTrail
            {
                SkillId = skillId ?? "",
                From = ToDd(from),
                To = ToDd(to),
            };
            SendPacket(caster, SkillFxEventKind.DashTrail, SkillFxEventCodec.SerializeDashTrail(trail));
        }

        /// <summary>广播一件“单点原版 prefab”事件（fxKind 1..4：fx_crit / vfx_HitSparks / fx_backstab / fx_dynamite_explosion）。</summary>
        public static void SendPointFx(Player caster, string skillId, int fxKind, Vector3 pos)
        {
            if (!SkillFxEventFxKind.IsKnown(fxKind)) return;
            var fx = new SkillFxVisualEvent
            {
                SkillId = skillId ?? "",
                FxKind = fxKind,
                PosA = ToDd(pos),
                PosB = ToDd(pos),
                Radius = 1f,
                Duration = 0.3f,
                Rgb = 0xFFFFFF,
                DelaySeconds = 0f,
            };
            SendPacket(caster, SkillFxEventKind.EventFx, SkillFxEventCodec.SerializeEventFx(fx));
        }

        /// <summary>广播一件带几何的事件（fxKind 1..9；radius/duration 一律发送端绝对值，远端不再乘任何系数）。</summary>
        public static void SendEventFx(Player caster, string skillId, int fxKind, Vector3 posA, Vector3 posB,
            float radius, float duration, Color color, float delaySeconds = 0f)
        {
            if (!SkillFxEventFxKind.IsKnown(fxKind)) return;
            var fx = new SkillFxVisualEvent
            {
                SkillId = skillId ?? "",
                FxKind = fxKind,
                PosA = ToDd(posA),
                PosB = ToDd(posB),
                Radius = radius,
                Duration = duration,
                Rgb = SkillFxEventRules.PackRgb(color.r, color.g, color.b),
                DelaySeconds = delaySeconds,
            };
            SendPacket(caster, SkillFxEventKind.EventFx, SkillFxEventCodec.SerializeEventFx(fx));
        }

        /// <summary>
        /// 广播一发陨石俯冲「燃烧岩块」皮肤（kind 5，联机表现 C · Wave 3 / #37）。
        /// airStart / landing 为发送端绝对值（本机已算好斜线起点与地面复核后的落点）；
        /// 守卫与预算全在 <see cref="SendPacket"/>（单机 / 非本机施法者零包）。
        /// 本 helper 不写本机玩家字面量（守卫靠 <see cref="CanSend"/>）。
        /// </summary>
        public static void SendMeteorDescent(Player caster, string skillId, Vector3 airStart, Vector3 landing, float duration)
        {
            var m = new SkillFxMeteorDescent
            {
                SkillId = skillId ?? "",
                AirStart = ToDd(airStart),
                LandPos = ToDd(landing),
                Duration = duration,
            };
            SendPacket(caster, SkillFxEventKind.MeteorDescent, SkillFxEventCodec.SerializeMeteorDescent(m));
        }

        /// <summary>
        /// 广播一颗陨石雨落点（kind 7 BossMeteorStrike，Boss 真身视觉补充批）：
        /// target/fallSeconds/delaySeconds/color 均为发送端绝对值（delay = 同波错峰 i × Stagger）；
        /// 守卫与预算全在 <see cref="SendPacket"/>（单机 / 无 peer / 非本机施法者零包）。
        /// 本 helper 不写本机玩家字面量（守卫靠 <see cref="CanSend"/>）。
        /// </summary>
        public static void SendBossMeteorStrike(Player caster, string skillId, Vector3 target,
            float fallSeconds, float delaySeconds, Color color)
        {
            var m = new SkillFxBossMeteorStrike
            {
                SkillId = skillId ?? "",
                Target = ToDd(target),
                FallSeconds = fallSeconds,
                DelaySeconds = delaySeconds,
                Rgb = SkillFxEventRules.PackRgb(color.r, color.g, color.b),
            };
            SendPacket(caster, SkillFxEventKind.BossMeteorStrike, SkillFxEventCodec.SerializeBossMeteorStrike(m));
        }

        /// <summary>
        /// 接收入口（CoopSyncManager.RPC_SkillFxEvent 薄壳转发）。零 catch：判空早退 + Core fail-closed 解析。
        /// </summary>
        public static void OnRpc(long sender, ZPackage package)
        {
            if (package == null || ZNetScene.instance == null) return;
            int kind = package.ReadInt();
            string payload = package.ReadString();
            if (!SkillFxEventKind.IsKnown(kind))
            {
                if (s_unknownKindLogged.Add(kind) && DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogDebug("[FxEvent] 未知事件 kind=" + kind + "，已丢弃");
                }
                return;
            }
            SkillFxEventPacket packet;
            string error;
            if (!SkillFxEventCodec.TryParse(kind, payload, out packet, out error))
            {
                string key = kind + "|" + (error ?? "");
                if (s_parseErrorLogged.Add(key) && DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[FxEvent] 事件包不可用，已丢弃：" + (error ?? ""));
                }
                return;
            }
            Player caster = CoopSyncManager.FindPlayerByPeer(sender);
            // 本机不重播：Everyone 广播会回显给本机（与 RPC_SkillCastVisualEx 同款自收守卫）
            if (caster != null && caster == Player.m_localPlayer) return;
            // 施法者 soulId 取 ZDO 视觉镜像（禁 payload.WuhunId；caster 已离场 ⇒ 空串走兜底）
            string casterSoulId = caster != null ? (CoopSyncManager.ReadVisualZdo(caster).SoulId ?? "") : "";
            if (kind == SkillFxEventKind.ProjectileVolley)
            {
                RemoteCastProjectileRuntime.RegisterVolley(packet.Volley, casterSoulId);
            }
            else if (kind == SkillFxEventKind.ChainHop)
            {
                PlayChainHop(packet.ChainHop, casterSoulId);
            }
            else if (kind == SkillFxEventKind.EventFx)
            {
                PlayEventFx(packet.EventFx, casterSoulId);
            }
            else if (kind == SkillFxEventKind.DashTrail)
            {
                PlayDashTrail(packet.DashTrail, casterSoulId);
            }
            else if (kind == SkillFxEventKind.MeteorDescent)
            {
                RemoteCastMeteorRuntime.Register(packet.MeteorDescent, caster);
            }
            else if (kind == SkillFxEventKind.BossMeteorStrike)
            {
                RemoteCastBossMeteorRuntime.Register(packet.BossMeteorStrike, caster);
            }
        }

        // ============================================================================================
        // 远端重建（kind 2/3/4）：一律纯表现（不结算 / 不碰撞 / 不碰 SkillHitScope / 不写 ZDO）
        // ============================================================================================

        /// <summary>kind 2 链跳远端重建：与本地 <c>ExecuteAllImmediate</c> / <c>FireHop</c> 同口径（同两件视觉）。</summary>
        private static void PlayChainHop(SkillFxChainHop hop, string casterSoulId)
        {
            if (hop == null || ZNetScene.instance == null) return;
            Vector3 from = ToVec(hop.From);
            Vector3 to = ToVec(hop.To);
            SkillSystem.SpawnVfxScaled("fx_chainlightning_spread", from, 1f, hop.SkillId);
            SoulSkillFx.SpawnChainArc(from, to, UnpackColor(hop.Rgb), hop.Duration);
        }

        /// <summary>kind 4 位移首尾远端重建：起点 fx_backstab → 终点 fx_crit（与本地同两件原版 prefab）。</summary>
        private static void PlayDashTrail(SkillFxDashTrail trail, string casterSoulId)
        {
            if (trail == null || ZNetScene.instance == null) return;
            SkillSystem.SpawnVfxScaled("fx_backstab", ToVec(trail.From), 1f, trail.SkillId);
            SkillSystem.SpawnVfxScaled("fx_crit", ToVec(trail.To), 1f, trail.SkillId);
        }

        /// <summary>kind 3 事件小特效：delaySeconds &gt; 0 ⇒ 交 DdDelayedFx 到点再放；否则立即按配方播。</summary>
        private static void PlayEventFx(SkillFxVisualEvent fx, string casterSoulId)
        {
            if (fx == null || ZNetScene.instance == null) return;
            if (fx.DelaySeconds > 0f)
            {
                var go = new GameObject("dd_remote_delayed_fx");
                var delayed = go.AddComponent<DdDelayedFx>();
                delayed.Init(fx, fx.DelaySeconds);
                s_delayed.Add(delayed);
                return;
            }
            PlayEventFxImmediate(fx);
        }

        /// <summary>
        /// 按 Core 配方表 <see cref="SkillFxEventRules.RecipeOf"/> 立即播放一件 EventFx（DdDelayedFx 到点也回调这里）。
        /// 几何/半径/时长/颜色全部取包内绝对值；配方表外的 fxKind 静默丢弃（fail-closed）。
        /// </summary>
        internal static void PlayEventFxImmediate(SkillFxVisualEvent e)
        {
            if (e == null || ZNetScene.instance == null) return;
            SkillFxEventRecipe recipe = SkillFxEventRules.RecipeOf(e.FxKind);
            if (recipe == null) return;
            if (recipe.HasPrefab)
            {
                Vector3 prefabPos = ToVec(recipe.PrefabAtPosB ? e.PosB : e.PosA);
                if (recipe.PrefabYOffsetMeters != 0f) prefabPos.y += recipe.PrefabYOffsetMeters;
                SkillSystem.SpawnVfxScaled(recipe.PrefabName, prefabPos, 1f, e.SkillId);
            }
            if (recipe.HasRing)
            {
                DdNovaRing.Spawn(ToVec(recipe.RingAtPosB ? e.PosB : e.PosA), UnpackColor(e.Rgb), e.Radius, e.Duration);
            }
        }

        internal static void UntrackDelayed(DdDelayedFx fx)
        {
            if (fx != null) s_delayed.Remove(fx);
        }

        private static DdVec3 ToDd(Vector3 v) { return new DdVec3(v.x, v.y, v.z); }

        private static Vector3 ToVec(DdVec3 v) { return new Vector3(v.X, v.Y, v.Z); }

        private static Color UnpackColor(int rgb)
        {
            float r, g, b;
            SkillFxEventRules.UnpackRgb(rgb, out r, out g, out b);
            return new Color(r, g, b, 1f);
        }

        /// <summary>退世界清场：预算窗口 + 去重日志表归零 + 销毁延迟待播宿主（远端弹体由 RemoteCastProjectileRuntime 清）。</summary>
        public static void ResetOnExitWorld()
        {
            s_budgetWindowStart = 0f;
            s_budgetCount = 0;
            s_budgetOverflowLogged = false;
            s_unknownKindLogged.Clear();
            s_parseErrorLogged.Clear();
            for (int i = s_delayed.Count - 1; i >= 0; i--)
            {
                DdDelayedFx d = s_delayed[i];
                if (d != null) UnityEngine.Object.Destroy(d.gameObject);
            }
            s_delayed.Clear();
        }
    }

    /// <summary>
    /// EventFx 延迟宿主（当前唯一用途 = OverloadBurst 蓄能 0.28s 延迟）。零 catch：只计时，到点回调
    /// <see cref="RemoteCastFxRuntime.PlayEventFxImmediate"/> 后自毁；世界已卸载（ZNetScene 判空）直接自毁。
    /// </summary>
    public sealed class DdDelayedFx : MonoBehaviour
    {
        private SkillFxVisualEvent _event;
        private float _fireAt;
        private bool _fired;

        public void Init(SkillFxVisualEvent e, float delaySeconds)
        {
            _event = e;
            _fireAt = Time.time + Mathf.Max(0f, delaySeconds);
        }

        void Update()
        {
            if (_fired) return;
            if (ZNetScene.instance == null)
            {
                Destroy(gameObject);
                return;
            }
            if (Time.time < _fireAt) return;
            _fired = true;
            RemoteCastFxRuntime.PlayEventFxImmediate(_event);
            Destroy(gameObject);
        }

        void OnDestroy()
        {
            RemoteCastFxRuntime.UntrackDelayed(this);
        }
    }
}
