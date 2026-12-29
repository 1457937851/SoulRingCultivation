using UnityEngine;

namespace DouluoDalu
{
    /// <summary>
    /// A02（联机视觉 · Tier 1 收窄版）发送侧装配：把本地本次施放的上下文折算成扩展载荷
    /// （真实落点/朝向/半径/角度/长度/wuhunId/余留圈形状/领域边界）。
    ///
    /// 两类数据来源：
    /// · 主预设几何 + 余留圈：直接从本次施放上下文（<see cref="SkillExecutionContext"/>）派生，
    ///   几何公式与 <see cref="SoulSkillFx.SpawnPresentationVfx"/> / <see cref="DdRangeLingerVfx.TryBuildRemoteShape"/>
    ///   同源（源码锁钉住两边关键表达式一致）；
    /// · 领域边界：来自 <see cref="DdPersistentZone"/> 生成时记账的真实值（<see cref="NoteLocalZoneSpawn"/>），
    ///   只有本地玩家施放的域会记账。
    ///
    /// 生命周期纯判据（能否画 / 何时清场）在 Core <see cref="SkillCastRangeRules"/>；接收侧运行时在
    /// <see cref="RemoteCastAreaRuntime"/>。
    /// </summary>
    public static class RemoteCastPayloadBuilder
    {
        /// <summary>本地刚生成领域时记下的真实参数（供同一次施放的 Ex 广播消费）。</summary>
        private sealed class PendingZone
        {
            public string SkillId = "";
            public int ZoneId;
            public Vector3 Center;
            public float Radius;
            public float Duration;
            // Slice 4c：远端法阵两字段（元素 wire 串 + 外圈年份色 0xRRGGBB；-1 = 缺省回退）
            public string Element = "";
            public int OuterRgb = -1;
            // Slice 9a：区域类型 0=领域 / 1=陷阱 / 2=引导
            public int ZoneKind;
            // Wave 1 #33：引导 cone/line 形状（借余留形状段携带；圆引导/领域/陷阱恒 None/0）
            public AimShapeKind ShapeKind = AimShapeKind.None;
            public float ShapeA;
            public float ShapeB;
        }

        private static PendingZone s_pendingZone;

        /// <summary>
        /// 本地领域生成记账（唯一调用点 = <see cref="DdPersistentZone"/> 的 Init 末尾）。
        /// 只记本地玩家施放的域：远端玩家在本机不生成 DdPersistentZone，本机也不会替别人广播。
        /// Slice 4c：同时记下元素（wire 串，单源）与外圈年份色 final color（D14 同源）。
        /// </summary>
        public static void NoteLocalZoneSpawn(string skillId, int zoneId, Vector3 center, float radius, float duration,
            string element, Color outerColor, int zoneKind,
            AimShapeKind shapeKind = AimShapeKind.None, float shapeA = 0f, float shapeB = 0f)
        {
            if (string.IsNullOrEmpty(skillId) || zoneId == 0) return;
            bool shapeCarrier = shapeKind == AimShapeKind.Cone || shapeKind == AimShapeKind.Line;
            s_pendingZone = new PendingZone
            {
                SkillId = skillId,
                ZoneId = zoneId,
                Center = center,
                Radius = radius,
                Duration = duration,
                Element = SkillCastRangeRules.NormalizeZoneElement(element),
                OuterRgb = ToRgbInt(outerColor),
                ZoneKind = SkillCastRangeRules.NormalizeZoneKind(zoneKind),
                ShapeKind = shapeCarrier ? shapeKind : AimShapeKind.None,
                ShapeA = shapeCarrier ? shapeA : 0f,
                ShapeB = shapeCarrier ? shapeB : 0f,
            };
        }

        /// <summary>消费待发领域参数（技能 id 必须匹配；不匹配也清掉，防串上下文）。</summary>
        private static bool TryConsumePendingZone(string skillId, out PendingZone zone)
        {
            zone = s_pendingZone;
            s_pendingZone = null;
            if (zone == null) return false;
            if (string.IsNullOrEmpty(skillId) || !string.Equals(zone.SkillId, skillId, System.StringComparison.OrdinalIgnoreCase))
                return false;
            return true;
        }

        /// <summary>退出世界清掉待发领域账（防残留串到下一次进世界）。</summary>
        public static void ResetOnExitWorld()
        {
            s_pendingZone = null;
        }

        /// <summary>
        /// 由本次施放上下文装配扩展载荷。返回 null = 没有可用上下文（调用方走旧 5 段载荷回落）。
        /// 几何推导与 <see cref="SoulSkillFx.SpawnPresentationVfx"/> 同式（源码锁钉住两边关键表达式一致）。
        /// </summary>
        public static SkillCastRangePayload BuildRangePayload(Player player, string skillId)
        {
            SkillExecutionContext ctx = SkillSystem.LastCastContext;
            if (ctx == null || ctx.Plan == null || ctx.Caster == null || ctx.Caster != player)
            {
                s_pendingZone = null;
                return null;
            }

            var payload = new SkillCastRangePayload();
            TargetingPlan t = ctx.Plan.Targeting;
            DeliveryPlan d = ctx.Plan.Delivery;
            float mul = Mathf.Max(0.1f, ctx.RadiusMultiplier);
            float radius = (t.Radius > 0f ? t.Radius : (d.Radius > 0f ? d.Radius : (t.Range > 0f ? t.Range : 4.5f))) * mul;
            float length = (t.Length > 0f ? t.Length : (t.Range > 0f ? t.Range : (d.Distance > 0f ? d.Distance : 10f))) * mul;
            float angle = t.Angle > 0f ? t.Angle : 80f;

            Vector3 impactPos = ctx.Origin;
            if (t.Kind == SkillTargeting.EnemyCirclePoint || t.Kind == SkillTargeting.WorldTerrain)
            {
                impactPos = ctx.Selection != null && ctx.Selection.IsSphereQuery ? ctx.Selection.SphereCenter : ctx.AimPoint;
            }
            else if (t.Kind == SkillTargeting.EnemyFrontSingle && ctx.Selection != null && ctx.Selection.EnemyCharacters.Count > 0)
            {
                impactPos = ctx.Selection.EnemyCharacters[0].transform.position;
            }

            bool directionalLine = t.Kind == SkillTargeting.EnemyLine || t.Kind == SkillTargeting.EnemyFrontSingle;
            bool hasObstacleHook = ctx.Plan.SpecialHandler == SkillSpecialHandler.SpawnObstacle;
            string wid = !string.IsNullOrEmpty(ctx.Plan.WuhunId) ? ctx.Plan.WuhunId : (ctx.Soul != null ? ctx.Soul.SoulId : "");

            Vector3 forward = ctx.Forward;
            forward.y = 0f;
            if (forward.sqrMagnitude < 1e-4f) forward = Vector3.forward;
            forward.Normalize();
            float yawDeg = Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg;

            payload.Flags |= SkillCastRangeFlags.CastGeometry;
            if (directionalLine) payload.Flags |= SkillCastRangeFlags.DirectionalLine;
            if (hasObstacleHook) payload.Flags |= SkillCastRangeFlags.HasObstacleHook;
            payload.Impact = new DdVec3(impactPos.x, impactPos.y, impactPos.z);
            payload.YawDeg = yawDeg;
            payload.Radius = radius;
            payload.Angle = angle;
            payload.Length = length;
            payload.WuhunId = wid;
            payload.VfxRgb = ToRgbInt(ResolveLocalPresentationColor(ctx));
            // A-1（联机表现 A）：本机解析后的主 VFX 预设名随包（唯一真源 SoulSkillFx.ResolvePresetName，禁第二份推断）——
            // 远端旧语义只能从 def/行取预设，25 条 def+行双空主动技与覆盖层自定义预设远端不播主预设。
            payload.VfxPreset = SoulSkillFx.ResolvePresetName(ctx);
            // 立体范围特效远端（第 34 段 Element）：元素单源与本地 SpawnPresentationVfx 同链——
            // ctx.Element 优先，空则 SoulSkillFx.InferElementFromPlan(ctx.Plan)；清洗走 Core 单源。
            string castElement = !string.IsNullOrEmpty(ctx.Element) ? ctx.Element : SoulSkillFx.InferElementFromPlan(ctx.Plan);
            payload.Element = SkillCastRangeRules.NormalizeCastElement(castElement);

            // 范围余留圈：与本地 DdRangeLingerVfx.SpawnFor 同一套判据与几何（真正是否画由接收端标志位决定）。
            AimShapeKind shapeKind;
            DdVec3 lingerPos;
            float lingerA;
            float lingerB;
            float lingerSeconds;
            if (DdRangeLingerVfx.TryBuildRemoteShape(ctx, impactPos, out shapeKind, out lingerPos,
                    out lingerA, out lingerB, out lingerSeconds))
            {
                payload.Flags |= SkillCastRangeFlags.HasLinger;
                payload.LingerShape = shapeKind;
                payload.LingerPos = lingerPos;
                payload.LingerA = lingerA;
                payload.LingerB = lingerB;
                payload.LingerSeconds = lingerSeconds;
                // 锥/线的朝向与主预设同源（施放瞬间水平 forward）⇒ 复用 payload.YawDeg，不另立第二份 yaw。
            }

            // 领域边界（本地 DdPersistentZone 生成时记账的真实值）。
            PendingZone zone;
            if (TryConsumePendingZone(skillId, out zone))
            {
                payload.Flags |= SkillCastRangeFlags.HasZone;
                payload.ZoneId = zone.ZoneId;
                payload.ZoneCenter = new DdVec3(zone.Center.x, zone.Center.y, zone.Center.z);
                payload.ZoneRadius = zone.Radius;
                payload.ZoneDuration = zone.Duration;
                // B-1（F-08）：本地 duration=0 无限存续开关域 ⇒ 打 ZoneUnbounded 位（Sanitize 保留 0 时长并有几何/身份校验）
                if (zone.Duration == 0f) payload.Flags |= SkillCastRangeFlags.ZoneUnbounded;
                // Slice 4c：随包带出元素 wire 串与外圈年份色（缺省回落：空串 + -1）
                payload.ZoneElement = zone.Element;
                payload.OuterRgb = zone.OuterRgb;
                // Slice 9a：区域类型（0=领域 1=陷阱 2=引导）
                payload.ZoneKind = zone.ZoneKind;
                // Wave 1 #33：引导 cone/line 形状借余留形状段携带（零新段）。引导施放不会走常规余留圈
                // （ShouldSpawnLinger(isChannel) 恒 false）⇒ zoneKind=2 时余留形状段本来恒为空，借用零冲突。
                // 接收侧由 RemoteChannelVisualRules.IsChannelShapeCarrier 辨识：不重放余留圈，改建远端引导线框。
                if (zone.ShapeKind == AimShapeKind.Cone || zone.ShapeKind == AimShapeKind.Line)
                {
                    payload.Flags |= SkillCastRangeFlags.HasLinger;
                    payload.LingerShape = zone.ShapeKind;
                    payload.LingerPos = new DdVec3(zone.Center.x, zone.Center.y, zone.Center.z);
                    payload.LingerA = zone.ShapeA;
                    payload.LingerB = zone.ShapeB;
                    payload.LingerSeconds = RemoteChannelVisualRules.ChannelShapeCarrierSeconds;
                }
            }

            SkillCastRangeRules.Sanitize(payload);
            return payload;
        }

        private static int ToRgbInt(Color c)
        {
            int r = Mathf.Clamp(Mathf.RoundToInt(c.r * 255f), 0, 255);
            int g = Mathf.Clamp(Mathf.RoundToInt(c.g * 255f), 0, 255);
            int b = Mathf.Clamp(Mathf.RoundToInt(c.b * 255f), 0, 255);
            return (r << 16) | (g << 8) | b;
        }

        /// <summary>
        /// 本地 SpawnPresentationVfx 同一口径的表现色（含「无显式元素时从 plan 伤害块推断元素」的兜底）：
        /// 颜色单源仍走 SoulSkillFx.ResolveVfxColor + SkillPresentationResolveRules.DecideVfxColor，不另写三元链。
        /// </summary>
        private static Color ResolveLocalPresentationColor(SkillExecutionContext ctx)
        {
            string sid;
            SkillPresentationRowV2 row = SoulSkillFx.EffectivePresentation(ctx, out sid);
            string inferred = "";
            if (string.IsNullOrEmpty(ctx.Element) && ctx.Plan != null && ctx.Plan.Payloads != null)
            {
                for (int i = 0; i < ctx.Plan.Payloads.Count; i++)
                {
                    PayloadPlan p = ctx.Plan.Payloads[i];
                    if (p != null && (p.Kind == SkillPayloadKind.Damage || p.Kind == SkillPayloadKind.Dot) && p.HasDamageType)
                    {
                        inferred = SkillDamageTypeVocabulary.ToWire(p.DamageType);
                        break;
                    }
                }
            }
            Color fallback = SkillProjectiles.ElementColor(!string.IsNullOrEmpty(ctx.Element) ? ctx.Element : inferred);
            return SoulSkillFx.ResolveVfxColor(ctx, row, fallback);
        }
    }
}
