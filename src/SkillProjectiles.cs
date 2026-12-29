using System;
using System.Collections.Generic;
using UnityEngine;

namespace DouluoDalu
{
    // 第二批：剑气斩（月牙剑气飞行物）、万剑归宗（长按引导飞剑）、斧刃风暴（长按引导旋风）
    public static class SkillProjectiles
    {
        public static readonly Color SlashColor = new Color(0.65f, 0.9f, 1f);

        // ---- 引导锁移动：有动作的引导技能期间禁用玩家输入 ----
        private static DdChannelBase s_rootChannel;
        public static bool IsRooting { get { return s_rootChannel != null && s_rootChannel.IsRooting; } }
        internal static void SetRootChannel(DdChannelBase c) { s_rootChannel = c; }
        internal static void ClearRootChannel(DdChannelBase c) { if (s_rootChannel == c) s_rootChannel = null; }
        public static int RootBlockedInput;
        public static int RootBlockedMoveDir;
        private static DdChannelBase s_channel;

        // ---- M8-10 慢移门（move_policy=slow）：锁移动只压速不封死，与 IsRooting 并列互斥 ----
        private static DdChannelBase s_slowChannel;
        internal static void SetSlowChannel(DdChannelBase c) { s_slowChannel = c; }
        internal static void ClearSlowChannel(DdChannelBase c) { if (s_slowChannel == c) s_slowChannel = null; }
        /// <summary>当前是否有「减速移动」引导（move_policy=slow）。</summary>
        public static bool IsSlowRooting { get { return s_slowChannel != null && s_slowChannel.IsSlowRooting; } }
        /// <summary>减速倍率（0.1..1；无慢移引导时为 1）。</summary>
        public static float SlowMoveMultiplier
        {
            get { return s_slowChannel != null && s_slowChannel.IsSlowRooting ? s_slowChannel.MoveSlowMultiplier : 1f; }
        }

        public static Color ElementColor(string element)
        {
            if (element == "fire") return new Color(1f, 0.55f, 0.2f);
            if (element == "frost") return new Color(0.55f, 0.8f, 1f);
            if (element == "lightning") return new Color(1f, 0.95f, 0.35f);
            if (element == "poison") return new Color(0.55f, 1f, 0.45f);
            return SlashColor;
        }

        // ---------- 剑气斩：月牙形飞行物 ----------
        public static void SpawnCrescent(Player player, SoulState soul, LearnedSkill skill, float speed, float radius)
        {
            try
            {
                if (player == null) return;
                Color col = ElementColor(skill.Element);
                // visual4 补（端内缺陷「月牙从脚底飞出」）：起手高度与飞行方向都走 Core 单源
                // CrescentFlightRules —— 腰高起手、**方向强制水平**、飞行期定高。
                // 旧实现的两个坑（禁回）：
                //   · 摆位吃 `player.transform.forward * 1.2f`：瞄准时 forward 带俯仰 ⇒ 这 1.2m 前移顺手把 y 一起压低；
                //   · 朝向与推进同样吃 `transform.forward` ⇒ 月牙一边从腰部飞出、一边往下扎，端内读作「从脚底飞出」。
                // 缩放 = 1（网格本身已按米建），朝向只做 LookRotation(**水平化后的** forward)，**禁**任何 Euler 倾角；
                // 飞行期也不滚转（2026-12-04 复闸 N-1：DdCrescentProjectile.Update 的 +720°/s 已删）。
                Vector3 flatFwd = DdHorizontalAim.Flatten(player.transform.forward, Vector3.forward);
                DdVec3 launchPos = CrescentFlightRules.LaunchPosition(
                    new DdVec3(player.transform.position.x, player.transform.position.y, player.transform.position.z),
                    new DdVec3(flatFwd.x, flatFwd.y, flatFwd.z),
                    CrescentFlightRules.LegacyForwardOffsetMeters);
                var go = new GameObject("dd_crescent_wave");
                go.transform.position = new Vector3(launchPos.X, launchPos.Y, launchPos.Z);
                go.transform.rotation = Quaternion.LookRotation(flatFwd, Vector3.up);
                go.transform.localScale = Vector3.one;

                var mf = go.AddComponent<MeshFilter>();
                mf.sharedMesh = CreateCrescentMesh(col);
                var mr = go.AddComponent<MeshRenderer>();
                // 月牙网格（CreateCrescentMesh）不写 UV ⇒ 必须用 UV 无关线框材质，否则整件采到透明纹素不可见
                // （端内目检「剑气斩飞行月牙看不到」根因；详见 ProcAssets.GetRangeWireMaterial 注释）。
                // tint 传白：色相已烘进顶点色（内缘亮青 / 外缘深蓝），再乘一次元素色会把色相平方掉。
                mr.sharedMaterial = ProcAssets.GetRangeWireMaterial(Color.white);

                var p = go.AddComponent<DdCrescentProjectile>();
                p.Init(player, soul, skill, speed, radius, new DdVec3(flatFwd.x, flatFwd.y, flatFwd.z), launchPos.Y);
                UnityEngine.Object.Destroy(go, 2.5f);
            }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("[Projectile] crescent failed: " + e.Message); }
        }

        // ============================================================================================
        // visual4 ①：剑气斩飞行月牙（细弧带新月）——**宿主侧只做一层薄适配器**
        //
        // 形状/顶点/顶点色全部归 Core <see cref="CrescentWaveRules"/>（弦长 1.4m、拱高 0.5m、R=0.74m、
        // 半张角 ≈71°、带厚 tmax 0.12m 收尖、板厚 0.05m、碗深 0.12m），这里只把纯浮点顶点表拷进 Unity 结构。
        //
        // 旧实现（已删，禁回）：
        //   · v1「两条同心圆弧拼大拱环」（外径 1.0 / 内径 0.52 / 张角 166°）⇒ 巨大竖直白拱环；
        //   · v2「沿 X 排 13 站点、每站点挤出竖直薄带 y±0.25」⇒ 端内实测是一块**大白板/领结**
        //     （形状错误发生在宿主侧构建循环里，源码锁拦不住，这正是本版把顶点生成整体搬进 Core 的原因）。
        //
        // 坐标系：+Z = 飞行方向、+X = 横向（弧顶在 +X）、+Y = 上；弧带在 XY 平面内、两端尖角略向 -Z 收（碗深）。
        // 不写 UV（网格走 ProcAssets.GetRangeWireMaterial 的线框材质，无 UV 纪律）。
        // ============================================================================================
        /// <summary>
        /// 按基色构建月牙网格：顶点色「内缘亮青 / 外缘深蓝 / 尖角淡出」全在 Core 单源
        /// （<see cref="CrescentWaveRules.BuildVertices"/>），本方法只做浮点 → Unity 结构的拷贝。
        /// <para><b>基色口径</b>：顶点色已承载「色相 × 亮度」，调用方**不要再把元素色传给 tint**
        /// （tint 传 Color.white 即让顶点色成为唯一色相来源）。两条既有消费点（挥砍弧光 / 通用弹道）
        /// 仍走自己的元素色 tint，所以本方法给它们传 Color.white 当基色，避免元素色被平方（色相偏移）。</para>
        /// </summary>
        private static Mesh CreateCrescentMesh(Color baseColor)
        {
            CrescentVertex[] src = CrescentWaveRules.BuildVertices(baseColor.r, baseColor.g, baseColor.b);
            int[] tribuf = CrescentWaveRules.BuildTriangles();

            var verts = new Vector3[src.Length];
            var colors = new Color[src.Length];
            for (int i = 0; i < src.Length; i++)
            {
                verts[i] = new Vector3(src[i].X, src[i].Y, src[i].Z);
                colors[i] = new Color(src[i].R, src[i].G, src[i].B, src[i].A);
            }

            var mesh = new Mesh();
            mesh.name = "dd_crescent";
            // 顶点数上限 1 万以内 ⇒ 直接用 32 位索引也无所谓；SetTriangles 会自动按顶点数选格式
            mesh.SetVertices(new List<Vector3>(verts));
            mesh.SetColors(new List<Color>(colors));
            mesh.SetTriangles(new List<int>(tribuf), 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        internal static Mesh GetOrCreateCrescentMesh()
        {
            // 白色基色 = 只保留「内亮外暗 + 尖角淡出」的亮度斜坡，色相交给调用方的元素色 tint
            return CreateCrescentMesh(Color.white);
        }

        /// <summary>
        /// melee-empower-qi 修复批：X 交叉码的**双片月牙网格**（spec §9-R2 12-05 晚修正：一道剑气 = 单弹体双网格）。
        /// 第二片 = 第一片在**网格局部空间**里再施加 <paramref name="secondBladeLocalRotation"/>（调用方算好的
        /// localFirst⁻¹ × localSecond）后的拷贝；根节点仍按第一片的 `look * Rz(roll) * Ry(90°)` 摆位，
        /// 所以两片在世界上恰好呈 ∓45° 交叉。
        /// 命中/伤害/贯穿仍只有 DdPrimitiveProjectile 一套（这是纯造型网格，不是第二个弹体/第二套命中）。
        /// </summary>
        internal static Mesh GetOrCreateDoubleCrescentMesh(Quaternion secondBladeLocalRotation)
        {
            Mesh single = GetOrCreateCrescentMesh();
            var combine = new CombineInstance[2];
            combine[0].mesh = single;
            combine[0].transform = Matrix4x4.identity;
            combine[1].mesh = single;
            combine[1].transform = Matrix4x4.Rotate(secondBladeLocalRotation);

            var mesh = new Mesh();
            mesh.name = "dd_crescent_cross";
            // mergeSubMeshes=true + useMatrices=true：两片烘成一张网格（顶点色/法线随变换一起带过去）
            mesh.CombineMeshes(combine, true, true);
            // 合成后的包围盒不靠 CombineMeshes 隐式维护（错界会被视锥剪掉，端内表现为「剑气看不见」）
            mesh.RecalculateBounds();
            return mesh;
        }

        // ---------- 引导类技能 ----------
        public static bool IsChannelSkill(LearnedSkill skill)
        {
            if (skill == null) return false;
            SkillPrimitivePlan plan;
            if (SkillPrimitiveRunner.TryGetPlan(skill, out plan))
            {
                return plan.Delivery.Kind == SkillDelivery.ChannelHold;
            }
            var resolved = SkillSystem.Resolve(skill);
            string n = resolved.Name == null ? "" : resolved.Name;
            return n == "万剑归宗" || n == "斧刃风暴";
        }

        public static bool IsChargeSkill(LearnedSkill skill) { return IsChannelSkill(skill); }

        // D14（Slice 4b）：引导外圈颜色 = 释放该引导的魂环年份色（六档单源 MonsterYearColorRules.RingBodyRgb；
        // 万年档按 Q6 提亮下限）；year<=0（未关联魂环 / 受击投送 Skill 可空）回退表现色 fallback（不报错）。
        private static Color ResolveChannelOuterRingColor(SkillExecutionContext ctx, Color fallback)
        {
            int year = SkillSystem.EffectiveRingYear(ctx.Soul, ctx.Skill);
            if (year > 0 && ZoneCircleRules.TryOuterRingColor(year, out float r, out float g, out float b))
            {
                return new Color(r, g, b, fallback.a);
            }
            return fallback;
        }

        // 圆引导法阵元素单源：ctx.Element（已含抽签）优先，空值走 SoulSkillFx.InferElementFromPlan（禁第三份推断）。
        private static string ResolveChannelCircleElement(SkillExecutionContext ctx)
        {
            return !string.IsNullOrEmpty(ctx.Element) ? ctx.Element : SoulSkillFx.InferElementFromPlan(ctx.Plan);
        }

        /// <summary>
        /// Slice 9b + Wave 1 #33：引导向远端可见（本地玩家）——复用领域同一条 Cast 广播 pending 机制：
        /// BeginPrimitiveChannel / BeginChargedSwordsFromContext 在 SkillSystem.CastSkill → Execute 内同步执行，
        /// 先于 Cast 末尾的 CoopSyncManager.SendSkillCastVisual（后者经 BuildRangePayload 消费本 pending）。
        /// 时长取 channel.ChannelMaxDuration 单源；
        /// · Circle：中心同外圈 CircleCenter 口径（AimPoint 优先），半径 = geo.Shape.Radius；
        /// · Cone/Line（Wave 1 #33）：中心 = 施法者锚点（锥/线锚点恒 Caster，与 AimFeedbackRules.ShapeOf 同源），
        ///   半径位复用为「锥深度（ProjectionDepthOf 单源，与本地指示器 ConeDepth 同式）/ 线长」，
        ///   shapeB = 锥张角/线宽（经 NoteLocalZoneSpawn 新可选参 → 载荷余留形状段携带，零新段）。
        /// </summary>
        private static void NoteChannelRemoteZone(DdChannelBase channel, SkillExecutionContext ctx, Color outerColor, string element)
        {
            if (channel == null || ctx == null || ctx.Caster == null || ctx.Plan == null) return;
            if (ctx.Caster != Player.m_localPlayer) return;
            RangeGeometry geo = channel.ChannelGeometry;
            if (geo == null || !geo.IsValid) return;
            AimShapeKind kind = geo.Shape.Kind;
            if (kind != AimShapeKind.Circle && kind != AimShapeKind.Cone && kind != AimShapeKind.Line) return;
            float duration = channel.ChannelMaxDuration;
            if (!(duration > 0f) || float.IsNaN(duration) || float.IsInfinity(duration)) return;
            Vector3 origin = new Vector3(geo.Origin.X, geo.Origin.Y, geo.Origin.Z);
            Vector3 center = origin;
            float radius;
            AimShapeKind shapeKind = AimShapeKind.None;
            float shapeB = 0f;
            if (kind == AimShapeKind.Circle)
            {
                radius = geo.Shape.Radius;
                if (!(radius > 0f) || float.IsNaN(radius) || float.IsInfinity(radius)) return;
                if (geo.Shape.Anchor == AimAnchorKind.AimPoint)
                {
                    Vector3 aim;
                    if (channel.TryGetChannelAimPoint(out aim)) center = aim;
                }
            }
            else if (kind == AimShapeKind.Cone)
            {
                // 锥深度 = ProjectionDepthOf(shape, 瞄准距离)（无限距锥钳幅与本地指示器 ConeDepth 单源同式）
                Vector3 aim;
                float aimDistance = 0f;
                if (channel.TryGetChannelAimPoint(out aim))
                {
                    float dx = origin.x - aim.x;
                    float dz = origin.z - aim.z;
                    aimDistance = Mathf.Sqrt(dx * dx + dz * dz);
                }
                radius = AimFeedbackRules.ProjectionDepthOf(geo.Shape, aimDistance);
                shapeB = geo.Shape.AngleDeg;
                if (!(radius > 0f) || float.IsNaN(radius) || float.IsInfinity(radius)) return;
                if (!(shapeB > 0f) || float.IsNaN(shapeB) || float.IsInfinity(shapeB)) return;
                shapeKind = AimShapeKind.Cone;
            }
            else
            {
                // 线：长度入半径位、宽度入 shapeB（均为 geo.Shape 已含 mul 的原值，禁再乘）
                radius = geo.Shape.Length;
                shapeB = geo.Shape.Width;
                if (!(radius > 0f) || float.IsNaN(radius) || float.IsInfinity(radius)) return;
                if (!(shapeB > 0f) || float.IsNaN(shapeB) || float.IsInfinity(shapeB)) return;
                shapeKind = AimShapeKind.Line;
            }
            int zoneId = channel.GetInstanceID();
            RemoteCastPayloadBuilder.NoteLocalZoneSpawn(ctx.Plan.SkillId, zoneId, center, radius, duration,
                element, outerColor, SkillCastRangeRules.ZoneKindChannel, shapeKind, radius, shapeB);
            channel.NoteRemoteZoneBroadcast(ctx.Plan.SkillId, zoneId);
        }

        public static void BeginPrimitiveChannel(SkillExecutionContext ctx)
        {
            if (ctx == null || ctx.Caster == null || ctx.Soul == null || ctx.Plan == null) return;
            try
            {
                if (s_channel != null) { s_channel.Cancel(); s_channel = null; }
                var go = new GameObject("dd_channel");
                var comp = go.AddComponent<DdPrimitiveChannel>();
                comp.InitFromPlan(ctx);
                s_channel = comp;
                // G4（R3/D4）：引导双层诚实指示器（外圈=真实范围边界、内圈=引导进度）；
                // 以 dd_channel GO 为父 ⇒ Release/Cancel/打断自动继承，无独立 TTL。
                // D14（Slice 4b）：外圈吃魂环年份色（year>0 → TryOuterRingColor；否则回退表现色）。
                Color channelColor = SoulSkillFx.ResolvePresentationColor(ctx);
                Color outerColor = ResolveChannelOuterRingColor(ctx, channelColor);
                string element = ResolveChannelCircleElement(ctx);
                DdChannelRangeIndicator.Spawn(comp, channelColor, outerColor, element);
                NoteChannelRemoteZone(comp, ctx, outerColor, element);
                string wid = ctx.Plan.WuhunId;
                string rawName = ctx.Resolved != null ? ctx.Resolved.Name : ctx.Plan.NameBase;
                try { SkillSounds.Play(ctx.Soul, ctx.Caster, ctx.Plan.SkillId, wid, rawName, "", null, SoulSkillFx.OverlayText(ctx.Soul)); }
                catch (Exception se) { DouluoPlugin.Log.LogWarning("[Channel] sound failed: " + se.Message); }
                SoulSkillFx.SpawnPresentationVfx(ctx);
                DouluoPlugin.Log.LogInfo("[Channel] start " + wid + "/" + rawName);
                DouluoPlugin.Log.LogInfo("[Choreo] " + wid + "/" + rawName + " channel");
                DouluoPlugin.ShowMsg(L.F("custom_channel_start", ctx.DisplayName));
            }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("[Channel] primitive begin failed: " + e.Message); }
        }

        public static void BeginChargedSwordsFromContext(SkillExecutionContext ctx)
        {
            if (ctx == null || ctx.Caster == null || ctx.Soul == null || ctx.Plan == null) return;
            try
            {
                if (s_channel != null) { s_channel.Cancel(); s_channel = null; }
                var go = new GameObject("dd_channel");
                var c = go.AddComponent<DdChargedSwords>();
                c.InitFromContext(ctx);
                s_channel = c;
                // G4（R3/D4）：万剑归宗 = 自身聚剑进度环（计数态内圈）+ 释放落点圆（外圈，几何来自 plan）；
                // 落点圆心由 DdChargedSwords.TryGetChannelAimPoint 每帧给，与 OnRelease 齐射同源。
                // D14（Slice 4b）：外圈吃魂环年份色（year>0 → TryOuterRingColor；否则回退表现色）。
                Color channelColor = SoulSkillFx.ResolvePresentationColor(ctx);
                Color outerColor = ResolveChannelOuterRingColor(ctx, channelColor);
                string element = ResolveChannelCircleElement(ctx);
                DdChannelRangeIndicator.Spawn(c, channelColor, outerColor, element);
                NoteChannelRemoteZone(c, ctx, outerColor, element);
                string wid = ctx.Plan.WuhunId;
                string rawName = ctx.Resolved != null ? ctx.Resolved.Name : ctx.Plan.NameBase;
                SkillSounds.Play(ctx.Soul, ctx.Caster, ctx.Plan.SkillId, wid, rawName, "", null, SoulSkillFx.OverlayText(ctx.Soul));
                SoulSkillFx.SpawnPresentationVfx(ctx);
                DouluoPlugin.Log.LogInfo("[Channel] start orbit_weapon_volley " + ctx.Plan.SkillId + " " + wid + "/" + rawName);
                DouluoPlugin.ShowMsg(L.F("custom_channel_start", ctx.DisplayName));
            }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("[Channel] orbit volley begin failed: " + e.Message); }
        }

        internal static void ClearActiveChannel(DdChannelBase c)
        {
            if (s_channel == c) s_channel = null;
        }

        public static void BeginChannel(SoulState soul, Player player, LearnedSkill skill)
        {
            try
            {
                if (s_channel != null) { s_channel.Cancel(); s_channel = null; }
                var resolved = SkillSystem.Resolve(skill);
                var go = new GameObject("dd_channel");
                DdChannelBase comp;
                if (resolved.Name == "万剑归宗")
                {
                    var c = go.AddComponent<DdChargedSwords>();
                    c.Init(soul, player, skill);
                    comp = c;
                }
                else
                {
                    var c = go.AddComponent<DdWhirlwindChannel>();
                    c.Init(soul, player, skill);
                    comp = c;
                }
                s_channel = comp;
                try { SkillSounds.Play(soul, player, resolved.SkillId, skill.WuhunId, resolved.Name, "", null, SoulSkillFx.OverlayText(soul)); }
                catch (Exception se) { DouluoPlugin.Log.LogWarning("[Channel] sound failed: " + se.Message); }
                DouluoPlugin.Log.LogInfo("[Channel] start " + skill.WuhunId + "/" + resolved.Name);
                DouluoPlugin.Log.LogInfo("[Choreo] " + skill.WuhunId + "/" + resolved.Name + " channel");
                DouluoPlugin.ShowMsg(L.F("custom_channel_start", resolved.Name));
            }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("[Channel] begin failed: " + e.Message); }
        }

        public static void BeginCharge(SoulState soul, Player player, LearnedSkill skill) { BeginChannel(soul, player, skill); }

        // 引导技「按下同一槽位」的统一入口：
        //  - 0.4 秒防误触窗口内的第二次按下直接忽略（点按开启时手抖不会自毁引导）
        //  - 过窗后再按 = 提前结算（万剑归宗齐射 / 斧刃风暴收招）
        // 返回 true 表示这次按下已被引导流程消费（不再走普通施法）
        public static bool TryPressChannel(SoulState soul, Player player, int slot)
        {
            if (s_channel == null) return false;
            if (s_channel.Slot != slot) return false;
            var decision = s_channel.EvaluatePress(Time.time);
            if (decision == ChannelPressDecision.IgnoreGuard)
            {
                DouluoPlugin.Log.LogInfo("[Channel] press within 0.4s guard window ignored slot=" + slot);
                return true;
            }
            ReleaseChannel(soul, player, slot);
            return true;
        }

        public static bool ReleaseChannel(SoulState soul, Player player, int slot)
        {
            if (s_channel == null) return false;
            var c = s_channel;
            if (c.Slot != slot) return false;
            s_channel = null;
            DouluoPlugin.Log.LogInfo("[Channel] release slot=" + slot);
            c.Release();
            return true;
        }

        public static bool ReleaseCharge(SoulState soul, Player player, int slot) { return ReleaseChannel(soul, player, slot); }

        public static void CancelChannel()
        {
            if (s_channel == null) return;
            var c = s_channel;
            s_channel = null;
            DouluoPlugin.Log.LogInfo("[Channel] cancel slot=" + c.Slot);
            c.Cancel();
        }

        // 右键 / Esc / 翻滚取消入口（由 DdChannelBase 每帧探测）
        public static void CancelChannelByInput()
        {
            CancelChannel();
        }

        /// <summary>
        /// M8-10：外部通知当前引导一个打断源命中（如「放其他技能」= cast_other）。
        /// 是否真打断由引导矩阵在通道下一帧裁决（未声明该源 ⇒ 不打断，旧行为零变化）。
        /// </summary>
        public static void NotifyChannelInterrupt(SkillChannelInterruptSource source)
        {
            if (s_channel == null) return;
            s_channel.NotifyInterrupt(source);
        }

        public static void CancelCharge() { CancelChannel(); }

        public static bool IsCharging { get { return s_channel != null; } }

        public static int CurrentSlot { get { return s_channel != null ? s_channel.Slot : -1; } }

        /// <summary>探针波 B：当前引导通道的只读句柄（null = 无引导）。dd_channelstate 的扣魂字段经它取值。</summary>
        public static bool TryGetActiveChannel(out DdChannelBase channel)
        {
            channel = s_channel;
            return channel != null;
        }

        // 准星下方极简引导计数数据快照（工单 03，只读）：
        //   count/maxCount > 0 → 计数态（万剑归宗已聚飞剑）；否则 → 持续秒数态（斧刃风暴）
        public static bool TryGetChannelProgress(out string displayName, out int count, out int maxCount, out float elapsed, out float maxDuration)
        {
            displayName = "";
            count = 0;
            maxCount = 0;
            elapsed = 0f;
            maxDuration = 0f;
            if (s_channel == null) return false;
            try
            {
                DdChannelBase c = s_channel;
                displayName = c.ChannelName;
                elapsed = Time.time - c.StartedAt;

                var swords = c as DdChargedSwords;
                if (swords != null)
                {
                    count = swords.SwordCount;
                    maxCount = swords.MaxSwordCount;
                    maxDuration = swords.MaxChannelSeconds;
                    return true;
                }

                var whirl = c as DdWhirlwindChannel;
                if (whirl != null)
                {
                    maxDuration = whirl.MaxChannelSeconds;
                    return true;
                }

                var prim = c as DdPrimitiveChannel;
                if (prim != null)
                {
                    SkillChannelStateMachine sm = prim.StateMachine;
                    count = sm.HitCount;
                    maxCount = sm.TickInterval > 0f ? Mathf.CeilToInt(sm.MaxDuration / sm.TickInterval) : 0;
                    elapsed = sm.Elapsed(Time.time);
                    maxDuration = sm.MaxDuration;
                    return true;
                }
                return false;
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Channel] progress snapshot failed: " + e.Message);
                return false;
            }
        }

        // G43（M8-13e）：引导状态位采集单真源（只读）。与 TryGetChannelProgress 的关键差异：
        // 不按三个子类分别 as 取时长，而是统一走 DdChannelBase 的只读访问器（ChannelSkillId /
        // ChannelMaxDuration），对全部现有与未来子类通用——skill_id 空或时长无效 → false（发送侧不发包）。
        public static bool TryGetChannelState(out string skillId, out int order, out int slot, out float elapsed, out float maxDuration)
        {
            skillId = "";
            order = -1;
            slot = -1;
            elapsed = 0f;
            maxDuration = 0f;
            if (s_channel == null) return false;
            try
            {
                DdChannelBase c = s_channel;
                skillId = c.ChannelSkillId;
                order = c.ChannelOrder;
                slot = c.Slot;
                elapsed = Time.time - c.StartedAt;
                maxDuration = c.ChannelMaxDuration;
                return !string.IsNullOrEmpty(skillId) && maxDuration > 0f && !float.IsNaN(maxDuration);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Channel] state snapshot failed: " + e.Message);
                return false;
            }
        }

        // 鼠标指向的世界坐标（2026-12-20 尘拍板：凹凸地形上旧「射线打谁算谁」会被近处凸起/物件/自身截住 ⇒ 体感像卡住）。
        // 现口径（预览与结算同读本方法，禁第二条定位逻辑）：
        //   ① 准星悬停活体角色（非施法者本人）⇒ 水平坐标取该角色的水平位置（保住「点谁打谁」：
        //      纯平面投影会把落在敌人胸口的射线继续推到脚下参考面，落点被甩到敌人身后地面）；
        //      高度取敌人身上射线命中点（约 1.0~1.4m）**不贴地**（2026-12-20 尘二次拍板 B 案：贴地会把落点降到脚下地面，
        //      飞剑/投射物在约 6~11m 外朝地面俯冲撞地打空）；
        //   ② 否则 ⇒ 相机射线与「施法者脚下高度」水平面求交，取交点水平坐标（与任何 collider 无关，不会被遮挡卡住）；
        //   ③ 只有②地面的产物高度向下采样贴地（物理射线 terrain/static_solid/piece/Default → 高度图 → 兜底）；
        //   ④ 既有 fallback 原值保留：控制台/UI 打开 ⇒ 正前方 15m + 抬 1.15m；射线朝天/近平/超距 ⇒ ray.origin + ray.direction * 25f。
        // 判定与数学全在 Core AimPointRules；本方法只取数（相机射线 / 悬停角色 / 贴地射线）。
        public static Vector3 AimPoint(Player player)
        {
            if (player != null && (DouluoPlugin.IsTyping() || UiModalStack.IsAnyOpen))
            {
                return player.transform.position + player.transform.forward * AimPointRules.ModalForwardDistance + Vector3.up * AimPointRules.ModalUpOffset;
            }
            try
            {
                var cam = Camera.main;
                if (cam != null)
                {
                    Ray ray = cam.ScreenPointToRay(Input.mousePosition);
                    // 参考面高度 = 施法者脚下高度；施法者为空（引导组件拆帧等理论边界）时退 0 = 海平面，仍按相机射线投影
                    float planeY = player != null ? player.transform.position.y : 0f;

                    // ① 悬停活体角色：水平位置取角色本人、高度取敌人身上命中点（B 案：不贴地，否则飞剑/投射物远处先撞地）
                    Vector3 hitPoint;
                    Character hover = ResolveAimHoverCharacter(ray, player, out hitPoint);
                    if (hover != null)
                    {
                        Vector3 anchor = hover.transform.position;
                        DdVec3 resolved = AimPointRules.SolveCharacterAnchor(
                            new DdVec3(anchor.x, anchor.y, anchor.z),
                            new DdVec3(hitPoint.x, hitPoint.y, hitPoint.z));
                        return new Vector3(resolved.X, resolved.Y, resolved.Z);
                    }

                    // ② 相机射线 × 参考平面（施法者脚下高度）求交
                    AimPointSolution sol = AimPointRules.Solve(
                        new DdVec3(ray.origin.x, ray.origin.y, ray.origin.z),
                        new DdVec3(ray.direction.x, ray.direction.y, ray.direction.z),
                        planeY);
                    if (sol.Branch == AimPointBranch.RayFallback)
                    {
                        // ③ 旧口径原值（不贴地）：ray.origin + ray.direction * 25f，逐位一致
                        return ray.origin + ray.direction * AimPointRules.RayFallbackDistance;
                    }
                    // ④ 在水平落点上向下采样贴地（拿不到就保留参考面高度，不硬钳）
                    return SnapAimPointToGround(sol.Point.X, sol.Point.Z, planeY, planeY);
                }
            }
            catch { }
            return player != null ? player.transform.position + player.transform.forward * 15f : Vector3.zero;
        }

        // AimPoint 的悬停角色探测：单条相机射线（与旧射线同界 80m、同掩码=全层）；最近命中是活体非施法者角色才认。
        // 命中点 hit.point 经 out 传出作落点高度（B 案：不贴地）；不认时 hitPoint = default。
        private static Character ResolveAimHoverCharacter(Ray ray, Player caster, out Vector3 hitPoint)
        {
            hitPoint = default(Vector3);
            RaycastHit hit;
            if (!Physics.Raycast(ray, out hit, AimPointRules.MaxRayDistance)) return null;
            if (hit.collider == null) return null;
            Character ch = hit.collider.GetComponentInParent<Character>();
            bool isSelf = ch != null && ReferenceEquals(ch, caster);
            if (!AimPointRules.ShouldAnchorToCharacter(ch != null, isSelf, ch != null && ch.IsDead())) return null;
            hitPoint = hit.point;
            return ch;
        }

        // AimPoint 的贴地采样：在 (x,z) 处自「参考高度 + 2m」向下探 26m（四层地面掩码，不含 character/item 层 ⇒ 不会落在怪物头顶），
        // 未命中回落 ZoneSystem 高度图，再不行保留 fallbackY。三档优先级单源 AimPointRules.ResolveGroundY。
        private static Vector3 SnapAimPointToGround(float x, float z, float referenceY, float fallbackY)
        {
            int groundMask = LayerMask.GetMask("terrain", "static_solid", "piece", "Default");
            if (groundMask == 0) groundMask = ~0;
            Vector3 probe = new Vector3(x, AimPointRules.GroundProbeStartY(referenceY), z);
            RaycastHit hit;
            bool rayHit = Physics.Raycast(probe, Vector3.down, out hit, AimPointRules.GroundProbeLengthMeters, groundMask, QueryTriggerInteraction.Ignore);
            bool hasZone = false;
            float zoneY = 0f;
            if (!rayHit && ZoneSystem.instance != null)
            {
                hasZone = ZoneSystem.instance.GetGroundHeight(new Vector3(x, referenceY, z), out zoneY);
            }
            AimGroundSource source;
            float y = AimPointRules.ResolveGroundY(rayHit, rayHit ? hit.point.y : 0f, hasZone, zoneY, fallbackY, out source);
            return new Vector3(x, y, z);
        }

        // 悬浮飞剑视觉：优先克隆玩家当前手里武器的真实模型（大小和武器等大），
        // 没有武器时退回 ObjectDB 里的剑模型，最后才用程序化轮廓。
        public static GameObject CreateSwordVisual(Transform parent, Color color)
        {
            return CreateSwordVisual(parent, color, 1f);
        }

        /// <summary>
        /// 同上，但按 <paramref name="weaponScale"/>（`weapon_scale` 参数，G8 武器尺寸）缩放武器模型：
        /// 1 = 原尺寸（旧行为，逐位一致）；区间已由 <see cref="SkillProjectileExtras"/> 钳制。
        /// </summary>
        public static GameObject CreateSwordVisual(Transform parent, Color color, float weaponScale)
        {
            return CreateSwordVisual(parent, color, weaponScale, "");
        }

        /// <summary>
        /// 同上，且可钉死武器模型（`weapon_prefab` 参数，R4-b/C28）：<paramref name="weaponPrefab"/> 非空且
        /// 命中白名单时**优先用它**，不再看手里那把武器；空串 = 未设 = 逐位回到旧链路
        /// （手持武器 → 武魂兜底 → 程序化轮廓）。
        /// </summary>
        public static GameObject CreateSwordVisual(Transform parent, Color color, float weaponScale, string weaponPrefab)
        {
            return CreateSwordVisual(parent, color, weaponScale, weaponPrefab,
                SoulState.Local != null ? SoulState.Local.SoulId : "", allowLocalHeldWeapon: true);
        }

        /// <summary>
        /// 联机表现 C · Wave 2（批 B）：`CreateSwordVisual` 的参数化重载。
        /// <paramref name="allowLocalHeldWeapon"/> = true 时逐位保留旧链路（背包魂绑武器 / 当前手持武器），
        /// <paramref name="soulId"/> 替代 `SoulState.Local.SoulId`（武魂兜底武器名）；
        /// 远端（`allowLocalHeldWeapon:false`）**绝不**读接收端玩家的手持武器与接收端魂师，
        /// 只走 `weaponPrefab`（白名单内）→ `FallbackWeaponPrefab(soulId)` → 武魂兜底 → 程序化兜底。
        /// </summary>
        internal static GameObject CreateSwordVisual(
            Transform parent, Color color, float weaponScale, string weaponPrefab, string soulId, bool allowLocalHeldWeapon)
        {
            var root = new GameObject("dd_sword_visual");
            root.transform.SetParent(parent, false);
            try
            {
                bool got = false;
                // 首选（R4-b/C28）：`weapon_prefab` 钉死的原版武器模型（白名单外一律不采信，回退旧链路）
                if (!string.IsNullOrEmpty(weaponPrefab) && SkillVanillaWeaponCatalog.IsWhitelisted(weaponPrefab))
                {
                    var zns = ZNetScene.instance;
                    var pinned = zns != null ? zns.GetPrefab(weaponPrefab) : null;
                    if (pinned != null) got = CloneRenderers(pinned.transform, root.transform, color, includeVfx: false);
                }
                if (allowLocalHeldWeapon)
                {
                    // 次选 A（G 片，cast-gate 规格 §5-5）：**背包里的魂绑武器**优先 —— 留包即可之后手上常拿着普通铁剑，
                    // 若照抄手里的剑，剑气就变成「铁剑形状的剑气」。取件走 `FindSoulboundHandItem`（dd_soulbound + 手持类型，
                    // 含 Tool；与施法门/HUD/光膜同源）。正手持时本路由返回 false，交给下面那条旧链路（活体视觉保真更高）。
                    var p = Player.m_localPlayer;
                    if (!got && p != null) got = CloneSoulboundBagWeapon(p, root.transform, color);
                    // 次选 B：克隆玩家当前装备的武器（手里那把）的真实模型（旧链路，逐字保留）
                    if (!got && p != null)
                    {
                        try
                        {
                            var cur = p.GetCurrentWeapon();
                            if (cur != null)
                            {
                                var drops = p.GetComponentsInChildren<ItemDrop>(true);
                                for (int i = 0; i < drops.Length; i++)
                                {
                                    var d = drops[i];
                                    if (d == null || d.m_itemData == null) continue;
                                    if (!object.ReferenceEquals(d.m_itemData, cur)) continue;
                                    got = CloneRenderers(d.transform, root.transform, color, includeVfx: false);
                                    break;
                                }
                            }
                        }
                        catch { }
                    }
                }
                if (!got)
                {
                    // 兜底：按武魂类型从 ZNetScene 取真实武器模型（手里没武器时）
                    var prefab = FallbackWeaponPrefab(soulId);
                    if (prefab != null) got = CloneRenderers(prefab.transform, root.transform, color, includeVfx: false);
                }
                if (!got)
                {
                    var visual = ProcAssets.CreateWeaponSpirit(root.transform, color, false);
                    if (visual != null) { visual.transform.localPosition = Vector3.zero; }
                    else
                    {
                        var blade = GameObject.CreatePrimitive(PrimitiveType.Cube);
                        blade.transform.SetParent(root.transform, false);
                        blade.transform.localScale = new Vector3(0.10f, 1.4f, 0.03f);
                        var r = blade.GetComponent<Renderer>();
                        if (r != null) r.material = ProcAssets.GetMaterial(color);
                        var col = blade.GetComponent<Collider>();
                        if (col != null) UnityEngine.Object.Destroy(col);
                    }
                }
                // 统一缩放到武器大小（G8：weapon_scale=1 时保持旧行为，即 new Vector3(1,1,1)）
                // P1：NaN/钳制口径只走 SkillProjectileExtras.ResolveWeaponScale 单源
                root.transform.localScale = Vector3.one * SkillProjectileExtras.ResolveWeaponScale(weaponScale);
            }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("[SwordVisual] failed: " + e.Message); }
            return root;
        }

        /// <summary>weapon_scale 单源收口在 <see cref="SkillProjectileExtras.ResolveWeaponScale"/>（refine#2 P1），此处不再另留副本。</summary>

        private static readonly HashSet<string> s_missingVanillaPrefab = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>
        /// 原版投射物造型接入（M8-07）：从白名单 prefab **只取视觉元件**——MeshFilter/MeshRenderer，
        /// 以及 m10 片 2.5 起纳入的 ParticleSystem(+Renderer) 与 Light(+LightFlicker)；
        /// **不实例化整个 prefab**（避开 ZNetView/Projectile 组件自派伤害、避免克隆出僵尸 ZDO），
        /// 克隆出来的视觉元件挂到自造弹道根节点下；命中与伤害仍走 DdPrimitiveProjectile
        /// = ADR-0005「弹道造型与伤害分离」。
        ///
        /// **缩放契约（refine#2 P0）**：本方法**不设任何缩放**，克隆子节点保持 prefab 原始尺度；
        /// 尺寸只由调用方在弹道根节点应用一次（子节点继承根缩放），否则会变成平方倍率。
        /// 返回 false = 没接上（未白名单/prefab 取不到/无模型），调用方回退程序化造型。
        /// </summary>
        public static bool AttachVanillaProjectileVisual(Transform parent, string prefabName, Color color)
        {
            if (parent == null || string.IsNullOrEmpty(prefabName)) return false;
            if (!SkillVanillaProjectileCatalog.IsWhitelisted(prefabName)) return false;
            // includeVfx=true：投射物造型整件保真（网格 + 粒子 + 点光）
            // 片 4c-4：原版投射物模型自带 +Z 前向（火球朝前）⇒ 不传朝向校正（identity，与设计 §33.2 一致）
            return AttachWhitelistedVisual(parent, prefabName, color,
                "[PrimitiveProjectile] 原版造型 '" + prefabName + "' 在本版本取不到（ZNetScene 未登记），已回退自造弹道造型", includeVfx: true);
        }

        /// <summary>
        /// 原版**武器**造型接入（R4-b/C28，`weapon_prefab` 键）：与投射物造型同一套契约——
        /// 克隆视觉元件（网格 / 粒子 / 点光，见 <see cref="CloneRenderers"/>）到名为
        /// <see cref="SkillProjectileExtras.VanillaVisualHolderName"/> 的子节点（销毁时同一个材质回收点），
        /// **不设任何缩放**（尺寸只由弹道根节点单点应用），
        /// 值域单源 <see cref="SkillVanillaWeaponCatalog"/>（白名单外一律 false，调用方回退旧造型链路）。
        /// 返回 false = 没接上（未白名单 / ZNetScene 未登记 / 无模型）。
        /// </summary>
        public static bool AttachVanillaWeaponVisual(Transform parent, string weaponPrefab, Color color)
        {
            if (parent == null || string.IsNullOrEmpty(weaponPrefab)) return false;
            if (!SkillVanillaWeaponCatalog.IsWhitelisted(weaponPrefab)) return false;
            // includeVfx=false：武器造型保持 m10 片 2.5 之前的旧口径（只网格），本片不扩武器链（见 CloneRenderers 注释）
            // 片 4c-4（设计 §33.2/§35.6）：原版武器模型 +Y = 剑尖（竖直握持），投射物根节点 LookRotation ⇒ +Z 对齐飞行方向；
            // 不校正就「天降剑横躺、平飞剑竖飞」。角度单源 = ForgeShapeCatalog.OrientationFixOf(KindWeapon)（−90，绕本地 X）。
            // 只走武器路径：原版投射物（上）不传；骨墙单件 CloneVanillaVisualTo 自有朝向、**不共用**本校正。
            return AttachWhitelistedVisual(parent, weaponPrefab, color,
                "[PrimitiveProjectile] 原版武器造型 '" + weaponPrefab + "' 在本版本取不到（ZNetScene 未登记），已回退自造弹道造型", includeVfx: false,
                orientationFixDegX: ForgeShapeCatalog.OrientationFixOf(ForgeShapeCatalog.KindWeapon));
        }

        /// <summary>
        /// 两张白名单（投射物造型 / 武器造型）**共用**的挂载实现：白名单判定在调用方、这里只做
        /// 「取 prefab → 挂 holder → 克隆渲染器」。抽出来是因为两份逻辑只差一句日志（同语义两处各写 = 断环根因）。
        /// <paramref name="includeVfx"/> = 是否连同粒子/点光一起克隆（m10 片 2.5）：投射物造型 true，武器造型 false。
        /// <paramref name="orientationFixDegX"/> = holder 绕**本地 X** 的朝向校正角（片 4c-4）：武器路径吃
        /// <see cref="ForgeShapeCatalog.OrientationFixOf"/>（−90）；null = identity（原版投射物；骨墙单件不走本参数）。
        /// </summary>
        private static bool AttachWhitelistedVisual(Transform parent, string prefabName, Color color, string missingMessage, bool includeVfx, float? orientationFixDegX = null)
        {
            try
            {
                var zns = ZNetScene.instance;
                if (zns == null) return false;
                var prefab = zns.GetPrefab(prefabName);
                if (prefab == null)
                {
                    if (s_missingVanillaPrefab.Add(prefabName) && DouluoPlugin.Log != null)
                    {
                        DouluoPlugin.Log.LogWarning(missingMessage);
                    }
                    return false;
                }

                var holder = new GameObject(SkillProjectileExtras.VanillaVisualHolderName);
                holder.transform.SetParent(parent, false);
                holder.transform.localPosition = Vector3.zero;
                // 片 4c-4：武器路径的 −90 校正（+Y 剑尖 → +Z 飞行方向），未传 = identity（零校正）
                holder.transform.localRotation = orientationFixDegX.HasValue
                    ? Quaternion.Euler(orientationFixDegX.Value, 0f, 0f)
                    : Quaternion.identity;
                // 缩放不在这里设：尺寸由弹道根节点单点应用（防平方倍率，refine#2 P0）
                if (!CloneRenderers(prefab.transform, holder.transform, color, includeVfx))
                {
                    UnityEngine.Object.Destroy(holder);
                    return false;
                }
                return true;
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[PrimitiveProjectile] 原版造型 '" + prefabName + "' 接入失败：" + e.Message);
                return false;
            }
        }

        /// <summary>
        /// 把**单个原版件**（单网格货品/世界道具，如骨件 <c>LargeBone</c>/<c>Skull1</c>/<c>Skull2</c>）克隆到 <paramref name="parent"/>
        /// 下的一个新 holder（G6a 新增的公共包装器；G6b 多部件件走整节点路线，不经这里）。
        /// <para>
        /// 与两张白名单接入器（<see cref="AttachVanillaProjectileVisual"/> / <see cref="AttachVanillaWeaponVisual"/>
        /// = <c>ZNetScene.GetPrefab</c> 单级取件 + 白名单）的区别：本函数走
        /// <see cref="VanillaAssetLookup.Resolve"/> **三级取件**（注册表 → <c>m_prefabs</c> 列表 → 已加载资产全扫），
        /// 因为世界道具/货品类资产常见「被引用但未注册」（取证见 <c>VanillaFxClone.cs</c> 类头）。
        /// </para>
        /// <para>
        /// 纪律（与两张白名单接入器同一套）：<b>不实例化整个 prefab</b>（否则 ZNetView/ItemDrop/Projectile 一并进来，
        /// 僵尸 ZDO + 自派伤害）；只克隆渲染器（<see cref="CloneRenderers"/>，<c>includeVfx: false</c> = 单网格口径）；
        /// 材质一律由 <see cref="CloneTintedMaterial"/> 换成独立实例。**不设任何缩放**——尺寸由调用方（骨墙摆位）单点决定。
        /// </para>
        /// 返回 holder（已挂到 <paramref name="parent"/> 下，位置/旋转归零）；返回 <c>null</c> = 没接上
        /// （名空/取件落空/无渲染器/异常）——取件落空时告警由 <see cref="VanillaAssetLookup.Resolve"/> 与
        /// <see cref="WarnVisualCloneOnce"/> 各报一次（同一个 prefab 名不刷屏），调用方只负责决定回落。
        /// </summary>
        public static GameObject CloneVanillaVisualTo(Transform parent, string prefabName, Color color)
        {
            if (parent == null || string.IsNullOrEmpty(prefabName)) return null;
            try
            {
                GameObject prefab = VanillaAssetLookup.Resolve(prefabName);
                if (prefab == null) return null;   // Resolve 已告警一次（按 prefab 名去重）

                // 洋红第一环自检（G6a 端内第 1 轮 FAIL 后补）：源 prefab 的渲染器若没有材质槽，
                // CloneRenderers 要么整件跳过、要么走 ProcAssets 兜底 —— 两种都得在日志里说清楚是哪一环，
                // 而不是让端内看到一片洋红却没有一行线索（第 1 轮正是「无回落告警 + 无洋红告警」的盲区）。
                WarnSourceMaterialSlotsOnce(prefab, prefabName);

                var holder = new GameObject("vanilla_" + prefabName);
                holder.transform.SetParent(parent, false);
                holder.transform.localPosition = Vector3.zero;
                holder.transform.localRotation = Quaternion.identity;
                // 单网格口径：骨件没有粒子/点光需求，includeVfx=false 与武器造型同一条口径
                bool cloned = CloneRenderers(prefab.transform, holder.transform, color, includeVfx: false);
                if (!cloned)
                {
                    UnityEngine.Object.Destroy(holder);
                    WarnVisualCloneOnce("vanilla-piece:" + prefabName,
                        "[VanillaVisual] 原版件 '" + prefabName + "' 取到了 prefab 但含零个可克隆渲染器（网格缺失），已丢弃该件");
                    return null;
                }
                // 洋红第二环自检：克隆出来的每个渲染器材质必须「非空 + shader 可用 + 不是 Unity 默认材质」
                ValidateClonedMaterials(holder, "原版件 '" + prefabName + "'");
                return holder;
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[VanillaVisual] 原版件 '" + prefabName + "' 克隆失败：" + e.Message);
                }
                return null;
            }
        }

        /// <summary>
        /// 洋红防线 · 源件自检（G6a 端内第 1 轮 FAIL 后补）：<paramref name="prefab"/> 子树里有渲染器**没有材质槽**时
        /// 点名报一次。空材质槽会让 <see cref="CloneRenderers"/> 走 <see cref="ProcAssets.GetMaterial"/> 兜底或整件跳过，
        /// 都是「看起来少了一件 / 颜色不对」的源头，必须落在日志里（一次，按 prefab 名去重）。
        /// </summary>
        private static void WarnSourceMaterialSlotsOnce(GameObject prefab, string prefabName)
        {
            if (prefab == null) return;
            int empty = 0;
            var renderers = prefab.GetComponentsInChildren<MeshRenderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                var r = renderers[i];
                if (r == null) continue;
                Material[] mats = r.sharedMaterials;
                if (mats == null || mats.Length == 0) { empty++; continue; }
                for (int m = 0; m < mats.Length; m++)
                {
                    if (mats[m] == null) { empty++; break; }
                }
            }
            if (empty <= 0) return;
            WarnVisualCloneOnce("srcmat:" + prefabName,
                "[VanillaVisual] 源 prefab '" + prefabName + "' 有 " + empty + " 个渲染器材质槽为空：克隆会走 ProcAssets 兜底或整件跳过（不是取件失败）");
        }

        /// <summary>
        /// 洋红防线 · 克隆件体检（G6a 端内第 1 轮 FAIL 后补；调用点：单件克隆包装器、骨墙实例视觉与其出生 1s 复检）。
        /// 逐个渲染器验「材质非空 → shader 非空 → shader 受支持 → 不是 Unity 内置默认材质」，坏在哪一环就点名报哪一环，
        /// 每个（标签 + 环节）只报一次。返回 <c>false</c> = 至少发现一处问题（**只诊断不改造**：改造材质会把
        /// 「哪一环坏了」这条唯一线索一起抹掉）。
        /// <para>
        /// 与 <c>EikthyrFx.MaterialProblemOf</c> 的关系（如实）：那是「整节点实例化」路径的两档判据（缺材质 / shader 不可用）；
        /// 本条是「克隆材质」路径的四档（多出「回落到 Unity 默认材质」与「无渲染器」两档，并带标签去重）。两处语义域不同，
        /// 未合并（合并要动 m14 已验证文件），但前两档判据逐字同义，改口径时两处一起看。
        /// </para>
        /// </summary>
        public static bool ValidateClonedMaterials(GameObject root, string label)
        {
            if (root == null) return true;
            if (string.IsNullOrEmpty(label)) label = "克隆视觉";
            try
            {
                var renderers = root.GetComponentsInChildren<Renderer>(true);
                if (renderers.Length == 0)
                {
                    WarnVisualCloneOnce("mat:" + label + ":no-renderer",
                        "[VanillaVisual] " + label + " 子树里一个渲染器都没有（网格全丢）——端内若见「什么都不显示」先查此处");
                    return false;
                }
                for (int i = 0; i < renderers.Length; i++)
                {
                    var r = renderers[i];
                    if (r == null) continue;
                    Material[] mats = r.sharedMaterials;
                    if (mats == null || mats.Length == 0)
                    {
                        WarnVisualCloneOnce("mat:" + label + ":no-slot",
                            "[VanillaVisual] " + label + " 的渲染器 " + r.name + " 没有任何材质槽（Unity 会画成洋红）");
                        return false;
                    }
                    for (int m = 0; m < mats.Length; m++)
                    {
                        string problem = MaterialProblemOf(mats[m]);
                        if (problem == null) continue;
                        WarnVisualCloneOnce("mat:" + label + ":" + problem,
                            "[VanillaVisual] " + label + " 的渲染器 " + r.name + " " + problem
                            + "（Unity 会画成洋红；端内若见洋红先查此处，而不是先怀疑取件）");
                        return false;
                    }
                }
                return true;
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[VanillaVisual] 材质体检异常（" + label + "）：" + e.Message);
                return false;
            }
        }

        /// <summary>洋红判据单源（四档；正常返回 null）。</summary>
        private static string MaterialProblemOf(Material mat)
        {
            if (mat == null) return "材质为空";
            Shader shader = mat.shader;
            if (shader == null) return "shader 为空";
            if (!shader.isSupported) return "shader 不受支持（" + shader.name + "）";
            string name = mat.name;
            if (!string.IsNullOrEmpty(name) && name.IndexOf("Default-Material", StringComparison.Ordinal) >= 0)
                return "回落到 Unity 内置默认材质";
            return null;
        }

        /// <summary>
        /// 回收 <see cref="AttachVanillaProjectileVisual"/> 每发克隆出来的 Material（弹道销毁时调用）。
        /// m10 片 2.5：回收口从 MeshRenderer 扩到全类型 <see cref="Renderer"/>（粒子/拖尾/线渲染器一并覆盖）。
        /// **可以盲扫全类型 <see cref="Renderer"/> 的前提**：进 holder 的每个渲染器，材质都已由
        /// <see cref="CloneTintedMaterial"/> 换成了独立实例（两条克隆路径共用这一处口径）——所以这里 Destroy 的
        /// 永远是我们自己的副本；反过来，若某个渲染器还指着**原版共享材质**，这一下就把游戏资产删了
        /// （材质污染事故的反面），两条克隆路径都不许绕过实例化。
        /// **不碰 `PSR.trailMaterial`**：那是 getter 就地实例化型 API（无 shared 变体），读一下就会多一份副本，
        /// 而我们从来不写 trail 材质 ⇒ 保持共享既无泄漏也无污染（详见 <see cref="InstanceRendererMaterials"/>）。
        /// </summary>
        public static void DestroyClonedMaterials(GameObject root)
        {
            if (root == null) return;
            var renderers = root.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                var r = renderers[i];
                if (r == null) continue;
                Material[] mats = r.sharedMaterials;
                if (mats != null)
                {
                    for (int m = 0; m < mats.Length; m++)
                    {
                        if (mats[m] != null) UnityEngine.Object.Destroy(mats[m]);
                    }
                }
            }
        }

        /// <summary>
        /// G6b（伤害范围可视化波次）实体障碍换皮专用入口：把一棵**已经整节点克隆好**的子树里每个渲染器的材质
        /// 换成独立实例并按元素色上色，口径**单源**在本文件唯一的材质克隆处 <see cref="InstanceRendererMaterials"/>。
        /// <para>
        /// 为什么需要它：整节点子树克隆（<c>src/VanillaStructureClone.cs</c>）在自己的文件里，拿不到本文件 private 的
        /// <see cref="CloneTintedMaterial"/>；再写一份染色配方 = 同语义两处各写（断环根因），故只开一个薄入口。
        /// </para>
        /// <para>
        /// <b>返回值契约（回收账的根据）</b>：返回**本次真正 new 出来的实例列表**（调用前后逐渲染器做引用对比得出），
        /// 调用方只需把这份列表交给自己的回收组件。绝不能让调用方事后「盲扫渲染器回收」——
        /// 岩（灰岩）走原版共享材质 <c>mat_fader_meteor</c>，盲扫会把游戏资产删掉。
        /// </para>
        /// <para>
        /// 内部吞掉换材质过程中的异常（<b>不静默</b>：写日志）并照常返回已实例化的那部分：中途失败时调用方仍能
        /// 按列表回收，不会留下「已换了一半、没人认领」的孤儿材质。
        /// </para>
        /// </summary>
        public static Material[] InstanceClonedMaterials(GameObject root, Color color)
        {
            var owned = new List<Material>();
            if (root == null) return owned.ToArray();

            var renderers = root.GetComponentsInChildren<Renderer>(true);
            var before = new Material[renderers.Length][];
            for (int i = 0; i < renderers.Length; i++)
            {
                before[i] = renderers[i] != null ? renderers[i].sharedMaterials : null;
            }

            try
            {
                InstanceRendererMaterials(root, color);
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[Obstacle] 克隆件材质实例化中途失败（已实例化的部分照常回收）：" + e.Message);
                }
            }

            // 引用对比收集：只有「换之前不是这一个是实例」的才算我们 new 的（原版共享材质绝不会被收走）
            for (int i = 0; i < renderers.Length; i++)
            {
                var r = renderers[i];
                if (r == null) continue;
                Material[] after = r.sharedMaterials;
                if (after == null) continue;
                Material[] prev = before[i];
                for (int m = 0; m < after.Length; m++)
                {
                    Material mat = after[m];
                    if (mat == null) continue;
                    if (prev != null && m < prev.Length && ReferenceEquals(prev[m], mat)) continue;
                    owned.Add(mat);
                }
            }
            return owned.ToArray();
        }

        /// <summary>
        /// G 片（cast-gate 规格 §5-5）：按**背包**里的魂绑手持件克隆剑气虚影模型。
        /// 返回 false = 不该由本路由接管，调用方继续走旧链路（手持活体视觉 → 武魂兜底 prefab → 程序化轮廓）。
        ///
        /// 三条早退各对应一类正常情形：
        ///   · 背包里根本没有魂绑手持件（没开武魂 / 兽武魂）⇒ 旧链路口径零变化；
        ///   · 那件此刻正拿在手上 ⇒ 让位给下面的活体克隆（实例上可能带原版染色/附魔粒子，比 prefab 更保真）；
        ///   · 件上取不到 prefab（`m_dropPrefab` 空且 `dd_prefab` 也解析不出）⇒ 宁可回落旧链路，不造空视觉。
        /// prefab 解析顺序与 `SkillSystem.BaseShared`（武魂数值的干净基准）完全一致：先 `m_dropPrefab`，
        /// 再 `m_customData["dd_prefab"]` 走 ObjectDB —— 两处口径分叉会让「虚影拿的模型」与「数值基准的模型」不是同一把。
        /// </summary>
        private static bool CloneSoulboundBagWeapon(Player p, Transform dst, Color color)
        {
            if (p == null || dst == null) return false;
            var bound = SkillSystem.FindSoulboundHandItem(p);
            if (bound == null) return false;
            if (object.ReferenceEquals(bound, p.GetCurrentWeapon())) return false;

            GameObject prefab = bound.m_dropPrefab;
            if (prefab == null && bound.m_customData != null
                && bound.m_customData.ContainsKey("dd_prefab") && ObjectDB.instance != null)
            {
                prefab = ObjectDB.instance.GetItemPrefab(bound.m_customData["dd_prefab"]);
            }
            if (prefab == null) return false;
            return CloneRenderers(prefab.transform, dst, color, includeVfx: false);
        }

        /// <summary>
        /// 武魂兜底武器模型（手里没拿武器时用）：候选顺序单源 = <see cref="SkillVanillaWeaponCatalog.FallbackPreferenceFor"/>，
        /// 取第一个**白名单内且 ZNetScene 真实登记**的 prefab；全取不到就回退白名单里的剑（旧实现收尾行为）。
        /// 注（R4-b/C28）：以前这四行名字数组硬编码在这里，等于白名单之外的第二真源；现改指名表进目录文件，
        /// 本函数只负责「按序捡第一个存在的」，并在白名单外跳过（不拿脏名去 GetPrefab）。
        /// </summary>
        private static GameObject FallbackWeaponPrefab(string soulId)
        {
            var zns = ZNetScene.instance;
            if (zns == null) return null;
            string wid = soulId ?? "";
            var candidates = SkillVanillaWeaponCatalog.FallbackPreferenceFor(wid);
            for (int i = 0; i < candidates.Count; i++)
            {
                string name = candidates[i];
                if (!SkillVanillaWeaponCatalog.IsWhitelisted(name)) continue;   // 白名单外一律不采信
                var go = zns.GetPrefab(name);
                if (go != null) return go;
            }
            return zns.GetPrefab(SkillVanillaWeaponCatalog.LastResortPrefab);
        }

        // ============================================================================================
        // m10 龙母演出对齐波 片 2.5：原版造型接入器扩「粒子 + 点光」
        // --------------------------------------------------------------------------------------------
        // 片 1 只克隆 MeshFilter/MeshRenderer，于是 dragon_ice_projectile 的 flames / sparcs_world 两个
        // ParticleSystem 与 Point light(Light+LightFlicker) 全被丢掉：冰晶本体保真了，火光/火花/点光没进来。
        // 本片把这两类视觉元件一并克隆，ADR-0005「造型与伤害分离」的纪律一个字不改：
        //   · 仍然**不实例化整份 prefab**，只按「最外层视觉节点」整节点实例化（ParticleSystem 节点 / Light 节点），
        //     节点里混进的 Projectile / ZNetView / ZSyncTransform / TimedDestruction / CamShaker / Aoe /
        //     HitArea / Destructible / Collider / Rigidbody 一律在**非激活 staging 里 DestroyImmediate 剥离**
        //     （范式照 DdDragonBreathFx / BeastTrueFormAnim.PrepareClone）：激活时这些组件物理不存在
        //     ⇒ 不派伤害、不建 ZDO、不自毁、不接管物理。
        //   · 为什么不像网格那样手搓组件：ParticleSystem 的模块（main/emission/shape/velocity/rotation/…）
        //     是 struct + MinMaxCurve + 纹理/网格引用，手抄一遍既抄不全又必漏字段；整节点实例化 = 让 Unity
        //     自己的序列化复制干活，这才是「全保真」唯一诚实的做法。
        // ============================================================================================

        /// <summary>
        /// 整节点克隆时**必须剥离**的交互组件类型名（Ordinal 精确匹配 Unity 类型名；四个都在本版本
        /// `assembly_valheim.dll`（Valheim 1.0.21）实证存在）：<c>Projectile</c>（自带 m_damage / m_aoe /
        /// m_statusEffect，会自己派伤害）、<c>Aoe</c>、<c>HitArea</c>、<c>Destructible</c>。
        /// 联网/限时/震屏三项不另抄一份——直接沿用 <see cref="DragonBreathFxRules.ShouldStripComponent"/> 的
        /// 既有名单单源（`DragonBreathFxRules.CloneStrippedComponentNames` = ZNetView / ZSyncTransform /
        /// TimedDestruction / CamShaker；m10 片 2.5 三审 S6 已把名单名从 PlayerSide… 泛化为 Clone…，
        /// 因为整节点克隆同样消费它），本表只补「投射物造型」这一侧独有的交互组件
        /// （同语义两处各写 = 断环根因）。
        /// 物理组件不按名字列：Unity 侧用 <see cref="Collider"/> / <see cref="Rigidbody"/> 基类判定，覆盖全部子类。
        /// </summary>
        private static readonly string[] s_strippedOnVisualClone =
        {
            "Projectile", "Aoe", "HitArea", "Destructible"
        };

        /// <summary>整节点克隆的“没接上”告警去重表（key = 元件 label；见 <see cref="WarnVisualCloneOnce"/>）。</summary>
        private static readonly HashSet<string> s_warnedVisualClone = new HashSet<string>(StringComparer.Ordinal);

        // 把 src 下的原版**视觉元件**复制到 dst：网格（MeshFilter+MeshRenderer）→ 粒子系统 → 点光。
        // 三条路径都只借造型：交互组件一律不进来（名单见 s_strippedOnVisualClone / StripInteractiveComponents）。
        // includeVfx（m10 片 2.5）：true = 连粒子/点光一起克隆（投射物造型）；false = 只网格（武器造型）。
        // 为何武器链不扩：武器造型有一条“克隆玩家手里的活物件”（ItemDrop 实例，CreateSwordVisual）的路径，
        // 那里的子树不是资产 prefab 子节点而是运行中实例，整节点克隆的不可控面更大；而本波的需求全在投射物侧，
        // 所以武器链保持片 2.5 之前的旧口径（零差异），影响面收敛到只投射物造型这一条。
        private static bool CloneRenderers(Transform src, Transform dst, Color color, bool includeVfx)
        {
            if (src == null || dst == null) return false;
            int n = 0;
            try
            {
                // ① 网格（M8-07 既有链路，逐字节等价：几何/缩放/材质口径全部原样）
                var mfs = src.GetComponentsInChildren<MeshFilter>(true);
                for (int i = 0; i < mfs.Length; i++)
                {
                    var mf = mfs[i];
                    if (mf == null || mf.sharedMesh == null) continue;
                    // 已经会被「最外层粒子/点光节点」整节点带走的子网格不重复克隆（否则同一条网格挂两份）；
                    // 只在 includeVfx 时有意义——武器链不克隆粒子/点光，那些网格仍要照旧单独克隆
                    if (includeVfx && HasVisualAncestorUnder(mf.transform, src)) continue;
                    var sourceRenderer = mf.GetComponent<MeshRenderer>();
                    if (sourceRenderer == null || sourceRenderer.sharedMaterials == null || sourceRenderer.sharedMaterials.Length == 0) continue;
                    var go = new GameObject("part_" + i);
                    go.transform.SetParent(dst, false);
                    go.transform.localPosition = Vector3.zero;
                    go.transform.localRotation = Quaternion.identity;
                    // 保留源模型自身缩放（武器在手里通常有父级缩放，直接重置会变大）
                    Vector3 lossy = mf.transform.lossyScale;
                    go.transform.localScale = (Mathf.Abs(lossy.x) + Mathf.Abs(lossy.y) + Mathf.Abs(lossy.z) > 0.001f) ? lossy : Vector3.one;
                    var copy = go.AddComponent<MeshFilter>();
                    copy.sharedMesh = mf.sharedMesh;
                    var mr = go.AddComponent<MeshRenderer>();
                    var mats = new Material[sourceRenderer.sharedMaterials.Length];
                    for (int m = 0; m < mats.Length; m++)
                    {
                        mats[m] = CloneTintedMaterial(sourceRenderer.sharedMaterials[m], color);
                    }
                    mr.sharedMaterials = mats;
                    n++;
                }

                // ② 粒子系统（m10 片 2.5）：flames / sparcs_world 这类，整节点克隆才保得住模块、曲线与拖尾
                if (includeVfx)
                {
                    // 同一个 GameObject 上既有粒子又有点光（或有两盏灯）时**只克隆一次**：
                    // 整节点实例化会把同节点的兄弟组件一起带走，再克隆一遍就是双重渲染 + 双重光线。
                    var clonedOwners = new HashSet<GameObject>();
                    var pss = src.GetComponentsInChildren<ParticleSystem>(true);
                    for (int i = 0; i < pss.Length; i++)
                    {
                        var ps = pss[i];
                        if (ps == null) continue;
                        if (!IsCloneCandidateNode(ps.transform, src)) continue;
                        if (!clonedOwners.Add(ps.gameObject)) continue;
                        if (CloneParticleSystemNode(ps, src, dst, color)) n++;
                    }

                    // ③ 点光（m10 片 2.5）：Point light(Light+LightFlicker)，光参数原样继承，只换材质实例
                    var lights = src.GetComponentsInChildren<Light>(true);
                    for (int i = 0; i < lights.Length; i++)
                    {
                        var light = lights[i];
                        if (light == null) continue;
                        if (!IsCloneCandidateNode(light.transform, src)) continue;
                        if (!clonedOwners.Add(light.gameObject)) continue;
                        if (CloneLightNode(light, src, dst, color)) n++;
                    }
                }
            }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("[SwordVisual] clone failed: " + e.Message); }
            return n > 0;
        }

        /// <summary>
        /// 该节点是否值得「整节点克隆」。<c>false</c> 两种：
        /// ① 它就是 prefab 根：根按约定携带 Projectile/ZNetView，且根下的网格已由网格路径单独克隆，
        ///    整根再拷贝一份会得到两套网格 / 两盏灯（白名单 44 条全是有 Projectile 的投射物 prefab）；
        /// ② 它已被更外层的视觉节点（同子树里带 ParticleSystem / Light 的祖先）整体带走：
        ///    整节点实例化连子树一起复制，不跳过就会出现同一套粒子/光挂两份（重复渲染 + 材质多克隆一份）。
        /// </summary>
        private static bool IsCloneCandidateNode(Transform node, Transform prefabRoot)
        {
            if (node == null || prefabRoot == null) return false;
            if (node == prefabRoot) return false;
            return !HasVisualAncestorUnder(node, prefabRoot);
        }

        /// <summary>
        /// 节点与 prefab 根之间（不含两端）是否已存在「视觉节点」祖先（带 ParticleSystem 或 Light）——
        /// 这类祖先会被整节点实例化，子树已经跟着走了；网格/粒子/点光三条路径都用这一处判据。
        /// </summary>
        private static bool HasVisualAncestorUnder(Transform node, Transform prefabRoot)
        {
            if (node == null) return false;
            Transform p = node.parent;
            while (p != null && p != prefabRoot)
            {
                if (p.GetComponent<ParticleSystem>() != null) return true;
                if (p.GetComponent<Light>() != null) return true;
                p = p.parent;
            }
            return false;
        }

        /// <summary>
        /// 克隆一个 ParticleSystem 节点（连同它的 <see cref="ParticleSystemRenderer"/> 子树）。
        /// 材质在 staging 里已换成独立实例（见 <see cref="InstanceRendererMaterials"/>）；`playOnAwake` 不是 true 的
        /// prefab 在激活后不会自己发射，这里再显式 <c>Play(true)</c> 兜底（含子发射器；已经在放的不会被重启）。
        /// </summary>
        private static bool CloneParticleSystemNode(ParticleSystem ps, Transform srcRoot, Transform dst, Color color)
        {
            if (ps == null) return false;
            var clone = CloneVisualNode(ps.gameObject, srcRoot, dst, "particles", color);
            if (clone == null) return false;
            var systems = clone.GetComponentsInChildren<ParticleSystem>(true);
            for (int i = 0; i < systems.Length; i++)
            {
                var sys = systems[i];
                if (sys != null && !sys.isPlaying) sys.Play(true);
            }
            return true;
        }

        /// <summary>
        /// 克隆一个 Light 节点（实证结构：`Point light` = Light + LightFlicker 同节点）。
        /// 光的 cullingMask / 亮度 / 颜色 / 范围 / 阴影全部原样继承——本方法一个字都不动光参数
        /// （整节点实例化天然保真，改参数就等于「不是原版造型」）。
        /// <see cref="LightFlicker"/> 是 MonoBehaviour，其 `m_light` 在本版本 `assembly_valheim.dll` 里是
        /// **private 非序列化字段**，由 `Awake` 里 `m_light = GetComponent&lt;Light&gt;()` 自绑；所以同节点实例化后
        /// 引用天然自洽，不需要反射修引用、也不需要剥离重挂（引用自检的剥离口见
        /// <see cref="StripOrphanLightFlickers"/>，只管「节点上根本没光」这种不可能自洽的畸形结构）。
        /// </summary>
        private static bool CloneLightNode(Light light, Transform srcRoot, Transform dst, Color color)
        {
            if (light == null) return false;
            var clone = CloneVisualNode(light.gameObject, srcRoot, dst, "light", color);
            if (clone == null) return false;
            // 克隆里连一盏可绑的光都没有 ⇒ 这份克隆没有意义（正常 prefab 走不到这里）；诚实报一次名字，不静默吐
            if (clone.GetComponentsInChildren<Light>(true).Length == 0)
            {
                UnityEngine.Object.Destroy(clone);
                WarnVisualCloneOnce("light", "[PrimitiveProjectile] 原版点光节点 " + srcRoot.name
                    + " 克隆后不含 Light，已丢弃该克隆（这一发没有点光，其余造型不变）");
                return false;
            }
            return true;
        }

        /// <summary>
        /// 「最外层视觉节点」整节点克隆四步：非激活 staging 实例化 → <see cref="PrepareVisualClone"/> → 摆到 dst
        /// → 销毁 staging（克隆体已脱离父节点，不会被连带带走）。返回 null = 没克隆成功。
        /// **剥离必须发生在激活之前**：激活那一刻 Awake 就跑，ZNetView 会建 ZDO、Projectile 会起弹道、
        /// TimedDestruction 会开始倒计时——那时再 DestroyImmediate 已经晚了一步。
        /// </summary>
        private static GameObject CloneVisualNode(GameObject srcNode, Transform srcRoot, Transform dst, string label, Color color)
        {
            if (srcNode == null || srcRoot == null || dst == null) return null;
            GameObject staging = new GameObject("dd_vanilla_visual_staging");
            staging.SetActive(false);
            try
            {
                // ① 父级 inactive ⇒ 实例化出来的 Awake/OnEnable 挂起，剥离才有意义
                var clone = UnityEngine.Object.Instantiate(srcNode, staging.transform, false);
                if (clone == null)
                {
                    // 诚实报名字（同一 label 只喊一次）：实例化失败不该静默退化成「少了粒子/少了光」
                    WarnVisualCloneOnce(label, "[PrimitiveProjectile] 原版视觉节点（" + label + "）实例化失败，已跳过该元件");
                    return null;
                }
                clone.name = "vanilla_" + label;

                // ② 剥离交互组件 + LightFlicker 引用自检 + 材质一律换实例（全部发生在激活之前）
                PrepareVisualClone(clone, color);

                // ③ 保真摆放：位置/朝向/尺寸取「相对本 prefab 根」的变换（源节点嵌套多深都对）；
                //    尺寸口径与网格克隆一致——用最终 lossyScale，免得父链缩放丢一次
                Matrix4x4 rel = srcRoot.worldToLocalMatrix * srcNode.transform.localToWorldMatrix;
                clone.transform.SetParent(dst, false);
                clone.transform.localPosition = rel.GetColumn(3);
                clone.transform.localRotation = rel.rotation;
                Vector3 lossy = rel.lossyScale;
                clone.transform.localScale = (Mathf.Abs(lossy.x) + Mathf.Abs(lossy.y) + Mathf.Abs(lossy.z) > 0.001f) ? lossy : Vector3.one;
                return clone;
            }
            finally
            {
                // 绝不泄漏 staging：克隆体已在 ③ 脱离父节点
                if (staging != null) UnityEngine.Object.Destroy(staging);
            }
        }

        /// <summary>克隆体在 staging 里（激活前）的三件准备：剥交互组件 → LightFlicker 引用自检 → 材质实例化。</summary>
        private static void PrepareVisualClone(GameObject clone, Color color)
        {
            StripInteractiveComponents(clone);
            StripOrphanLightFlickers(clone);
            InstanceRendererMaterials(clone, color);
        }

        /// <summary>
        /// 整节点克隆的“没接上”告警去重（m10 片 2.5 三审 S7）：按 label（particles / light）去重，
        /// 同一个元件名只喊一次——扇形 7 连发不得把日志刷成一片；同时先判 <c>Log == null</c> 再占槽，
        /// 免得日志通道不可用时把去重槽白吃掉（后续该喊的再也喊不出）。
        /// </summary>
        private static void WarnVisualCloneOnce(string label, string message)
        {
            if (DouluoPlugin.Log == null) return;
            if (!s_warnedVisualClone.Add(label ?? "")) return;
            DouluoPlugin.Log.LogWarning(message);
        }

        /// <summary>
        /// 在**非激活** staging 里同步剥离「会自己派伤害 / 自己联网 / 自己定时销毁 / 自己接管物理」的组件。
        /// 三类判据：① 联网/限时/震屏名单（单源 <see cref="DragonBreathFxRules.ShouldStripComponent"/>）；
        /// ② 本造型路径独有的交互组件（<see cref="s_strippedOnVisualClone"/>）；
        /// ③ Unity 物理基类 <see cref="Collider"/> / <see cref="Rigidbody"/>（含全部子类，不按名字列，免得漏 Box/Sphere/Mesh）。
        /// </summary>
        private static void StripInteractiveComponents(GameObject go)
        {
            if (go == null) return;
            var comps = go.GetComponentsInChildren<Component>(true);
            for (int i = comps.Length - 1; i >= 0; i--)
            {
                var c = comps[i];
                if (c == null) continue;
                bool interactive = c is Collider || c is Rigidbody || IsStrippedTypeName(c.GetType().Name);
                if (!interactive) continue;
                UnityEngine.Object.DestroyImmediate(c);
            }
        }

        /// <summary>
        /// 类型名是否在剥离名单里：先查本表，再查 <see cref="DragonBreathFxRules.ShouldStripComponent"/>
        /// （联网/限时/震屏的名单单源 `DragonBreathFxRules.CloneStrippedComponentNames` 在那里，
        /// 绝不在本文件重抄一遍）。Ordinal 精确匹配 Unity 类型名。
        /// </summary>
        private static bool IsStrippedTypeName(string typeName)
        {
            if (string.IsNullOrEmpty(typeName)) return false;
            for (int i = 0; i < s_strippedOnVisualClone.Length; i++)
            {
                if (string.Equals(s_strippedOnVisualClone[i], typeName, StringComparison.Ordinal)) return true;
            }
            return DragonBreathFxRules.ShouldStripComponent(typeName);
        }

        /// <summary>
        /// <see cref="LightFlicker"/> 引用自检：本版本 `assembly_valheim.dll` 实证 `Awake` 里做
        /// `m_light = GetComponent&lt;Light&gt;()` 且 `m_light` 是 private 非序列化字段（实例化不会把引用带过来），
        /// 于是「节点上没有 Light」的 flicker 在激活瞬间就会 NRE（`m_light.intensity`）。这类不可能自洽的
        /// flicker 在激活前直接剥掉；正常的 Light+Flicker 同节点结构一个都不会被动。
        /// </summary>
        private static void StripOrphanLightFlickers(GameObject go)
        {
            if (go == null) return;
            var flickers = go.GetComponentsInChildren<LightFlicker>(true);
            for (int i = flickers.Length - 1; i >= 0; i--)
            {
                var f = flickers[i];
                if (f == null) continue;
                if (f.GetComponent<Light>() != null) continue;   // 同节点有光 → Awake 自绑定，引用自洽
                UnityEngine.Object.DestroyImmediate(f);          // 无光可绑 → 剥掉（绝不去驱动别人的光）
            }
        }

        /// <summary>
        /// 把子树里**每个渲染器**的材质都换成独立实例 + 元素色口径。
        /// 做到「每个渲染器」而不只挑 MeshRenderer/ParticleSystemRenderer，是为了让回收点
        /// <see cref="DestroyClonedMaterials"/> 能盲扫全类型 Renderer：只要有一个渲染器还指着**原版共享材质**，
        /// 那一下 Destroy 就把游戏资产删了（洋红/材质污染事故的反面）。
        ///
        /// <b>粒子拖尾材质（`ParticleSystemRenderer.trailMaterial`）故意不碰</b>（三审 G5 落地口径）：
        /// 本版本 `UnityEngine.ParticleSystemModule` 里**只有 `trailMaterial`、没有 `trailSharedMaterial`**
        /// （Metadata 实证：`get_trailMaterial` / `set_trailMaterial` / `set_oldTrailMaterial` 三个成员），
        /// 而 `trailMaterial` 的 getter 会先就地实例化一份原版材质副本再返回——我们若照 getter 读再赋值，
        /// 那份副本当场变孤儿（没人 Destroy）。我们从不写 trail 材质，所以「保持指向原版共享材质」
        /// 既无泄漏也无污染，拖尾还正好保留原版作者配色（比再调一遍色更保真）。
        /// </summary>
        private static void InstanceRendererMaterials(GameObject go, Color color)
        {
            if (go == null) return;
            var renderers = go.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                var r = renderers[i];
                if (r == null) continue;
                Material[] mats = r.sharedMaterials;
                if (mats != null && mats.Length > 0)
                {
                    var copies = new Material[mats.Length];
                    for (int m = 0; m < mats.Length; m++) copies[m] = CloneTintedMaterial(mats[m], color);
                    r.sharedMaterials = copies;
                }
            }
        }

        /// <summary>
        /// 材质实例单源（网格造型与粒子造型共用这一处，防「同语义两处各写」）：
        /// 永远出**独立实例**（绝不写进原版共享材质 = 材质污染/洋红事故的唯一根因），
        /// 再按元素色上色：_Color 保留 30% 原色、_EmissionColor = 元素色 ×0.35；属性名先 HasProperty 再写。
        /// 缺材质时直接用 <see cref="ProcAssets.GetMaterial"/>：它每次调用都 `new Material(...)`（不是缓存，
        /// 三审 G4 实证），本身就是可安全 Destroy 的独立实例——再包一层 `new Material(fallback)` 只会多出
        /// 一份没人回收的孤儿副本。
        /// </summary>
        private static Material CloneTintedMaterial(Material baseMat, Color color)
        {
            Material mat = baseMat != null ? new Material(baseMat) : ProcAssets.GetMaterial(color);
            if (mat == null) return null;
            try
            {
                if (mat.HasProperty("_Color"))
                {
                    Color c = mat.GetColor("_Color");
                    mat.SetColor("_Color", new Color(color.r * 0.7f + c.r * 0.3f, color.g * 0.7f + c.g * 0.3f, color.b * 0.7f + c.b * 0.3f, c.a));
                }
                if (mat.HasProperty("_EmissionColor"))
                {
                    mat.EnableKeyword("_EMISSION");
                    mat.SetColor("_EmissionColor", color * 0.35f);
                }
            }
            catch { }
            return mat;
        }

        public static void StartCooldown(SoulState soul, LearnedSkill skill)
        {
            StartCooldown(soul, skill, null);
        }

        public static void StartCooldown(SoulState soul, LearnedSkill skill, float? overrideCd)
        {
            try
            {
                if (soul != null && skill != null)
                {
                    float cd = overrideCd.HasValue ? overrideCd.Value : SkillSystem.Resolve(skill).Cd;
                    // 单 C2 精调（魂力投入）不在本行乘：CD 乘区收口在 SoulState.SetCooldown（唯一写 CD 点）——
                    // 引导释放与本处同样走那个口，两条路径口径天然一致，无需在这里再乘一次（否则 = 双算）。
                    soul.SetCooldown(skill.Order, cd);
                    soul.Save();
                }
            }
            catch { }
        }
    }

    // 引导类技能基类：
    //  - 点按开启（按下即进入引导，不再依赖 GetKeyUp 松手释放）
    //  - 0.4 秒防误触：窗口内的第二次按下被忽略（由 SkillProjectiles.TryPressChannel 判定）
    //  - 过窗后再按同一槽位 = 提前结算
    //  - 右键 / Esc / 翻滚 = 取消
    //  - 长按超过防误触窗口后再松手（含组合键任一修饰键先松）= 正常结算，绝不卡到超时
    public abstract class DdChannelBase : MonoBehaviour
    {
        protected SoulState soul;
        protected Player player;
        protected LearnedSkill skill;
        protected ResolvedSkill resolvedSkill;
        protected Animator anim;
        protected float expireAt;
        protected float nextAnim;
        protected string animTrigger = "swing_longsword1";
        protected float animInterval = 0.7f;
        protected bool s_finished;
        protected bool rooting;     // 有动作引导：引导期间锁住移动
        protected bool suppressAnim; // 27b A3：通道创建时快照的试放抑制态（不活读静态旗标，避免试放 finally 复位后循环动画照打本体）
        /// <summary>M8-10：本条引导的矩阵快照（move_policy / turn_policy / release_mode / channel.min / 打断矩阵）。</summary>
        protected SkillChannelMatrix matrix = SkillChannelMatrix.Legacy;
        /// <summary>M8-10：引导期已消耗魂力（首扣 + 逐 tick drain），打断退费比例的计算基数。</summary>
        protected float spentSpirit;
        /// <summary>
        /// 持续扣魂停回（尘拍板 2026-12-27）：本引导是否向 SpiritDrainRuntime 落过持续扣魂条目
        /// （只有真正逐拍/按把扣魂的引导子类才落；不扣魂的引导不落，不误伤回魂）。键 = "channel:" + GetInstanceID()。
        /// </summary>
        private bool _spiritDrainNoted;
        private int _spiritDrainOwnerId;

        /// <summary>记一拍持续扣魂（引导按住扣魂的唯一落账口；由子类在真正扣魂的同一处调用）。</summary>
        protected void NoteOngoingSpiritDrain(float tickIntervalSeconds)
        {
            if (player == null) return;
            _spiritDrainOwnerId = player.GetInstanceID();
            _spiritDrainNoted = true;
            SpiritDrainRuntime.Note(_spiritDrainOwnerId, "channel:" + GetInstanceID(), Time.time, tickIntervalSeconds);
        }

        /// <summary>引导结束（Release / Cancel / OnDestroy）⇒ 摘掉持续扣魂条目（幂等；结束当帧立即恢复回魂）。</summary>
        protected void ClearOngoingSpiritDrain()
        {
            if (!_spiritDrainNoted) return;
            _spiritDrainNoted = false;
            SpiritDrainRuntime.Clear(_spiritDrainOwnerId, "channel:" + GetInstanceID());
        }
        /// <summary>M8-10：挂起的打断源（-1 = 无；矩阵判定在下一帧消费）。</summary>
        private int _pendingInterrupt = -1;
        /// <summary>M8-10（08 记债）：引导循环段的片段调度计划（hold:/seg:）；无效 = 旧 SetTrigger 路径。</summary>
        protected DdAnimClipPlan loopClip = DdAnimClipPlan.None;
        private bool loopClipStarted;
        public bool IsRooting { get { return rooting && !s_finished; } }
        /// <summary>M8-10：是否处于「减速移动」引导（move_policy=slow 且未结束）。</summary>
        public bool IsSlowRooting { get { return matrix.MovePolicy == SkillChannelMovePolicy.Slow && !s_finished; } }
        /// <summary>M8-10：慢移倍率（仅 slow 档有意义）。</summary>
        public float MoveSlowMultiplier { get { return SkillChannelMatrixRules.MoveMultiplier(matrix.MovePolicy, matrix.MoveSlowMultiplier); } }
        /// <summary>M8-10：本条引导的矩阵（只读快照）。</summary>
        public SkillChannelMatrix Matrix { get { return matrix; } }
        public int Slot { get; protected set; }
        public float StartedAt { get; protected set; }

        /// <summary>
        /// 探针波 B：本条引导已实扣累计魂力（= 基类 spentSpirit 账本，与 M8-10 退费基数同账）。
        /// **口径订正（Spec 微补 m-1）**：本类（DdChargedSwords / 万剑归宗）**只记逐 tick drain，不含施放首扣**
        /// —— 首扣入账只在 primitive 通道（`DdPrimitiveChannel.InitFromPlan` 的 TrackSpent(ctx.CastSpiritSpent)）。
        /// 斧刃风暴类走逐 pulse。判据读「本条引导累计实扣」即可，别假设它含首扣。
        /// </summary>
        public float SpentSpirit { get { return spentSpirit; } }

        /// <summary>
        /// 探针波 B（W2b#1）：本条引导的扣魂曲线只读快照（基准魂力 / 曲线倍数 / 刷剑间隔）。
        /// 基类无逐 tick 扣魂 ⇒ 返回 false（探针显式打 0.00，禁静默空输出）；DdChargedSwords 覆盖回真实三量。
        /// 只读，不参与任何判定。
        /// </summary>
        public virtual bool TryGetDrainProbe(out float baseCost, out float curveMultiplier, out float tickInterval)
        {
            baseCost = 0f;
            curveMultiplier = 0f;
            tickInterval = 0f;
            return false;
        }

        /// <summary>
        /// G43（M8-13e）：本条引导的技能 id（只读真源暴露，resolvedSkill 优先、回落 learned skill）。
        /// 引导状态位发送侧只从这里读 skill_id，禁止在链路里另写第二份解析。
        /// </summary>
        public string ChannelSkillId
        {
            get { return resolvedSkill != null && !string.IsNullOrEmpty(resolvedSkill.SkillId) ? resolvedSkill.SkillId : (skill != null ? skill.SkillId : ""); }
        }

        /// <summary>G43（M8-13e）：本条引导的魂技序号（Order；-1 = 未知），供状态位载荷冗余排障段用。</summary>
        public int ChannelOrder
        {
            get { return skill != null ? skill.Order : -1; }
        }

        /// <summary>
        /// G43（M8-13e）：本条引导的最大维持时长（秒）。基类按 expireAt 推算，
        /// 对全部子类（万剑归宗 / 斧刃风暴 / 原语引导）通用——三个子类都在 Begin/Init 时把 expireAt
        /// 设成真实结束时刻；不学 TryGetChannelProgress 的三个 as 写法（未来新引导子类会静默不报状态）。
        /// </summary>
        public virtual float ChannelMaxDuration
        {
            get { return Mathf.Max(0f, expireAt - StartedAt); }
        }

        /// <summary>引导技显示名（万剑归宗 / 斧刃风暴等），供 HUD 准星计数使用。</summary>
        public virtual string ChannelName
        {
            get { return resolvedSkill != null && !string.IsNullOrEmpty(resolvedSkill.Name) ? resolvedSkill.Name : (skill != null ? skill.Name : ""); }
        }

        // ==============================================================================================
        // G4（R3/D4「引导双层诚实指示」）：三个只读访问器 + 一个结束态标记。
        // 口径（规格书 §5-G4-1）：新代码**禁 `as DdChargedSwords` / `as DdWhirlwindChannel` /
        // `as DdPrimitiveChannel` 判子类**（G43 教训：按子类 as 取值的写法对未来的新引导子类静默失效），
        // 一律走这里的虚访问器。渲染侧（src/ChannelRangeVfx.cs）是唯一消费方。
        // ==============================================================================================

        /// <summary>
        /// 无几何时的共享退化快照（IsValid=false）：静态缓存，避免每秒 60 次为「不画」造对象。
        /// </summary>
        private static readonly RangeGeometry NoChannelGeometry =
            RangeGeometryRules.Build(null, 1f, DdVec3.Zero, DdVec3.Zero);

        /// <summary>
        /// G4：本条引导的**真实范围几何**（G1 <see cref="RangeGeometry"/> 单源快照，**已含 mul**，禁再乘禁钳制）。
        /// 基类默认 IsValid=false = **不画**：无 ctx 的旧兜底路径（`BeginChannel` / <see cref="DdWhirlwindChannel"/>）
        /// 没有可信几何，宁可什么都不画，也不画一个尺寸编造出来的假圈（「所见即所伤」的反面）。
        /// 覆写要点：DdPrimitiveChannel 吃 `_ctx.Plan + _ctx.RadiusMultiplier`（ctx 在生产路径存活）；
        /// DdChargedSwords 吃 InitFromContext 的专用快照二键（**不是** `_v2Ctx`，它生产恒 null）。
        /// </summary>
        public virtual RangeGeometry ChannelGeometry
        {
            get { return NoChannelGeometry; }
        }

        /// <summary>
        /// G4：引导进度 0..1（D4 内圈的**唯一**驱动量）。基类口径 = elapsed / <see cref="ChannelMaxDuration"/>，
        /// 钳 [0,1]；时长无效（≤0/NaN/Infinity）⇒ 0，**禁谎报满进度**（换算单源 <see cref="ChannelRangeRules"/>）。
        /// 万剑归宗覆写为计数态（SwordCount / MaxSwordCount）。
        /// </summary>
        public virtual float ChannelProgress01
        {
            get { return ChannelRangeRules.ProgressFromElapsed(Time.time - StartedAt, ChannelMaxDuration); }
        }

        /// <summary>
        /// G4：本引导是否有「落点语义」（万剑归宗：齐射落点在释放瞬间的准星点）。
        /// 基类默认 false = 只有以自身为锚的边界，没有落点圆。
        /// 覆写方必须与真实结算**同源**：DdChargedSwords 走 <see cref="SkillProjectiles.AimPoint"/>，
        /// 与 OnRelease 齐射方向是同一个调用（不是第二条射线解析）。
        /// </summary>
        public virtual bool TryGetChannelAimPoint(out Vector3 aimPoint)
        {
            aimPoint = Vector3.zero;
            return false;
        }

        /// <summary>
        /// G4：宿主引导是否已结束（Release / Cancel / 打断当帧即真）。
        /// 指示器据此隐藏——**不给自己建 TTL**（宿主 `Destroy(gameObject, 2f)` 的 2s 尾巴里也不许留着画）。
        /// </summary>
        public bool ChannelFinished { get { return s_finished; } }

        /// <summary>Slice 4b：挂在本通道上的范围指示器（用于结束/打断时通知外圈隐 + 法阵淡出；无则 null）。</summary>
        private DdChannelRangeIndicator _rangeIndicator;

        /// <summary>Slice 9b：本引导已向远端登记的区域（仅 Circle 几何 + 本地玩家）；0/空 = 未登记，不发结束通知。</summary>
        private int _remoteZoneId;
        private string _remoteZoneSkillId = "";
        private bool _remoteZoneEndSent;

        internal void NoteRemoteZoneBroadcast(string skillId, int zoneId)
        {
            _remoteZoneId = zoneId;
            _remoteZoneSkillId = skillId ?? "";
        }

        /// <summary>Slice 9b：引导结束/打断 → 通知远端清场（幂等；未登记过则静默跳过）。</summary>
        internal void NotifyRemoteZoneEnd()
        {
            if (_remoteZoneId == 0 || _remoteZoneEndSent) return;
            _remoteZoneEndSent = true;
            CoopSyncManager.SendRemoteZoneEnd(player, _remoteZoneSkillId, _remoteZoneId);
        }

        /// <summary>
        /// Slice 9b / 审察 B2 兜底：引导对象被直接销毁（未经 Release/Cancel）时通知远端清场。
        /// 放在宿主组件自己的 OnDestroy 里（组件自身 OnDestroy 内 this 必活），避开子指示器 OnDestroy 里
        /// 父组件可能 fake-null 的时序不确定；幂等双闸在 NotifyRemoteZoneEnd 内。
        /// </summary>
        protected virtual void OnDestroy()
        {
            NotifyRemoteZoneEnd();
            // 持续扣魂停回：引导组件被外部销毁（未经 Release/Cancel）时的兜底摘账（幂等）。
            ClearOngoingSpiritDrain();
        }

        internal void BindRangeIndicator(DdChannelRangeIndicator indicator)
        {
            _rangeIndicator = indicator;
        }

        private readonly ChannelHoldTracker holdTracker = new ChannelHoldTracker();
        protected BepInEx.Configuration.KeyboardShortcut shortcutSlot;

        internal virtual ChannelPressDecision EvaluatePress(float now)
        {
            return ChannelInputRules.DecidePress(true, now - StartedAt);
        }

        protected virtual float? CooldownOverrideSeconds { get { return null; } }

        protected void ConfigureLockMove(bool lockMove, string skillId = null, string fallbackAnimTrigger = null)
        {
            // M8-10 单源：move_policy（矩阵）与 lock_move（delivery 参数）合成一个移动门，口径见 SkillChannelMatrixRules.ResolveMoveGate
            SkillChannelMovePolicy policy = SkillChannelMatrixRules.ResolveMoveGate(lockMove, matrix);
            // 27c：试放抑制态（通道快照 suppressAnim）下移动门不作用本体（真引导仍锁、试放不锁移动）
            rooting = SkillChannelMatrixRules.NeedsRootChannel(policy) && ForgePreviewRules.ShouldTouchLocalBody(suppressAnim);
            if (policy == SkillChannelMovePolicy.Slow && ForgePreviewRules.ShouldTouchLocalBody(suppressAnim))
            {
                SkillProjectiles.SetSlowChannel(this);
            }
            else
            {
                SkillProjectiles.ClearSlowChannel(this);
            }
            if (!rooting)
            {
                SkillProjectiles.ClearRootChannel(this);
                if (policy != SkillChannelMovePolicy.Slow) return; // 自由移动：无循环动画也无减速
            }
            else
            {
                SkillProjectiles.SetRootChannel(this);
            }
            SkillPresentationRowV2 pres = null;
            if (!string.IsNullOrEmpty(skillId)) SoulSkillFx.TryGetPresentation(skillId, out pres);
            if (pres != null && !string.IsNullOrEmpty(pres.AnimSpec))
            {
                var parsed = SkillActionParser.Parse(pres.AnimSpec);
                if (parsed != null && !parsed.ExplicitNone && !string.IsNullOrEmpty(parsed.Trigger1))
                {
                    animTrigger = parsed.Trigger1;
                    // M8-10（08 记债）：hold:/seg: 走片段调度（引导循环不再每 ≥0.35s SetTrigger 抢动作）
                    loopClip = SkillActionParser.ResolveClipPlan(parsed, channelClipSeconds);
                    nextAnim = Time.time;
                    return;
                }
            }
            var spec = skill != null && resolvedSkill != null ? SkillCustomActions.GetAction(skill.WuhunId, resolvedSkill.Name) : null;
            if (spec != null && !string.IsNullOrEmpty(spec.Trigger1))
            {
                animTrigger = spec.Trigger1;
                loopClip = SkillActionParser.ResolveClipPlan(spec, channelClipSeconds);
            }
            else if (!string.IsNullOrEmpty(fallbackAnimTrigger)) animTrigger = fallbackAnimTrigger;
            nextAnim = Time.time;
        }

        /// <summary>M8-10：引导片段调度用的片长（秒）；子类可在 <see cref="ConfigureLockMove"/> 之前设成真实 duration。</summary>
        protected float channelClipSeconds;

        /// <summary>27b A3（P0）：快照试放抑制态（player 已赋值后调用）。PlayLoopAnim 消费本快照，不活读静态旗标。先快照后配置：ConfigureLockMove 依赖本快照，调用前不得消费 suppressAnim。</summary>
        protected void CaptureSuppressState()
        {
            suppressAnim = SkillChoreography.SuppressFor(player);
        }

        public virtual void Init(SoulState soul, Player player, LearnedSkill skill)
        {
            this.soul = soul;
            this.player = player;
            this.skill = skill;
            this.resolvedSkill = SkillSystem.Resolve(skill);
            Slot = skill.Slot;
            StartedAt = Time.time;
            expireAt = Time.time + 20f;
            try { anim = player != null ? player.GetComponentInChildren<Animator>() : null; }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("[Channel] animator lookup failed: " + e.Message); }
            shortcutSlot = SkillSystem.ShortcutForSlot(Slot);
            holdTracker.Reset();

            // 移动锁定统一来自原语计划 DeliveryPlan.LockMove（去除旧中文名硬判）+ M8-10 矩阵 move_policy
            SkillPrimitivePlan plan;
            bool lockMove = SkillPrimitiveRunner.TryGetPlan(skill, out plan) ? plan.Delivery.LockMove : true;
            string sid = plan != null ? plan.SkillId : (resolvedSkill != null ? resolvedSkill.SkillId : null);
            if (plan != null)
            {
                ApplyMatrix(plan.ChannelMatrix);
                channelClipSeconds = plan.Delivery.ChannelDuration;
            }
            CaptureSuppressState();
            ConfigureLockMove(lockMove, sid);
        }

        /// <summary>
        /// M8-10：挂上引导矩阵（null = 回旧行为）。子类在 <see cref="ConfigureLockMove"/> 之前调用，
        /// 让移动门/释放时机/打断矩阵都基于同一个快照（不活读定义，防定义热改漂移）。
        /// </summary>
        protected void ApplyMatrix(SkillChannelMatrix m)
        {
            matrix = m ?? SkillChannelMatrix.Legacy;
        }

        /// <summary>M8-10：记一笔已消耗魂力（打断退费基数；首扣由施放入口记，逐 tick drain 由通道记）。</summary>
        protected void TrackSpent(float amount)
        {
            if (amount > 0f) spentSpirit += amount;
        }

        /// <summary>
        /// M8-10：外部通知一个打断源命中（受击/削韧/移动/放其他技能/死亡/切区）。
        /// 这里只排队，是否真打断由矩阵在下一帧的 <see cref="ConsumePendingInterrupt"/> 统一裁决（不在钩子里做业务）。
        /// </summary>
        public void NotifyInterrupt(SkillChannelInterruptSource source)
        {
            if (_pendingInterrupt < 0) _pendingInterrupt = (int)source;
        }

        /// <summary>
        /// 消费挂起的打断源；返回 true = 引导已被打断（调用方必须立即 return，不再跑本帧其余逻辑）。
        /// 口径（单源 <see cref="SkillChannelMatrixRules.ResolveInterrupt"/>）：未声明该源 ⇒ 不打断；
        /// 打断时按 refund_ratio 退魂力；still_release / release_on_interrupt ⇒ 走 Release（发终段），否则走 Cancel。
        /// </summary>
        protected bool ConsumePendingInterrupt()
        {
            if (_pendingInterrupt < 0) return false;
            SkillChannelInterruptSource src = (SkillChannelInterruptSource)_pendingInterrupt;
            _pendingInterrupt = -1;
            SkillChannelSettle settle = SkillChannelMatrixRules.ResolveInterrupt(matrix, src, spentSpirit);
            if (settle.Reason != SkillChannelSettleReason.Interrupted) return false;
            RefundSpirit(settle.RefundSpirit);
            if (settle.EmitFinal) Release();
            else Cancel();
            return true;
        }

        /// <summary>退还魂力（夹到上限；失败不抛，只记日志）。</summary>
        protected void RefundSpirit(float amount)
        {
            if (amount <= 0f || soul == null) return;
            try
            {
                float max = Mathf.Max(1f, soul.SpiritMax);
                soul.Spirit = Mathf.Min(max, soul.Spirit + amount);
                soul.Save();
                DouluoPlugin.ShowMsg(L.F("custom_channel_refund", amount.ToString("0")));
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Channel] refund failed: " + e.Message);
            }
        }

        // ---- M8-10 打断源轮询（受击/削韧/移动/死亡/切区；「放其他技能」由施放入口主动 NotifyInterrupt） ----
        private float _lastHealth = -1f;
        private Vector3 _lastPos;
        private bool _hasPos;
        private float _nextZoneCheckAt;
        private Vector2s _zoneKey;
        private bool _hasZone;

        /// <summary>
        /// 每帧轮询可观测的打断源，命中就 <see cref="NotifyInterrupt"/> 排队（裁决仍在 ConsumePendingInterrupt）。
        /// 旧行为矩阵（matrix.IsLegacy）直接返回 —— 基线引导技零开销零风险。
        /// </summary>
        protected void PollInterruptSources(float now)
        {
            if (matrix.IsLegacy || player == null) return;
            try
            {
                if (player.IsDead())
                {
                    NotifyInterrupt(SkillChannelInterruptSource.Death);
                    return;
                }
                float hp = player.GetHealth();
                if (_lastHealth >= 0f && hp < _lastHealth - 0.01f) NotifyInterrupt(SkillChannelInterruptSource.Hit);
                _lastHealth = hp;

                if (player.IsStaggering()) NotifyInterrupt(SkillChannelInterruptSource.Stagger);

                Vector3 pos = player.transform.position;
                if (_hasPos && matrix.MovePolicy == SkillChannelMovePolicy.Locked)
                {
                    if ((pos - _lastPos).sqrMagnitude > 0.0004f) NotifyInterrupt(SkillChannelInterruptSource.Move);
                }
                _lastPos = pos;
                _hasPos = true;

                // 切区：每 0.25 秒采一次区块坐标（不每帧算，避免无谓开销）
                if (now >= _nextZoneCheckAt)
                {
                    _nextZoneCheckAt = now + 0.25f;
                    Vector2s key = ZoneSystem.GetZone(pos);
                    if (_hasZone && (key.x != _zoneKey.x || key.y != _zoneKey.y))
                    {
                        NotifyInterrupt(SkillChannelInterruptSource.ZoneChange);
                    }
                    _zoneKey = key;
                    _hasZone = true;
                }
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Channel] interrupt poll failed: " + e.Message);
            }
        }

        // 每帧输入仲裁：取消优先级高于「长按松手结算」，避免同帧先结算再取消刷出双份效果
        protected bool TickChannelInput()
        {
            if (s_finished) return true;
            float now = Time.time;

            // M8-10（P1-4）：矩阵覆盖基类通道（万剑归宗蓄力 / 斧刃风暴等按名走的老通道也真吃矩阵）
            // 旧行为矩阵（无 interrupt_matrix / release_mode=on_release / min=0）⇒ 不打断、松手即结算 = 逐字节旧路径
            if (!matrix.IsLegacy)
            {
                PollInterruptSources(now);
                if (ConsumePendingInterrupt()) return true;
            }

            if (ShortcutInput.IsChannelCancelPressed())
            {
                DouluoPlugin.ShowMsg(L.F("custom_channel_cancel", resolvedSkill != null ? resolvedSkill.Name : skill.Name));
                Cancel();
                return true;
            }
            // 「仍按住」是反向判定：主键或任一修饰键抬起都算松手 ⇒ 组合键先松修饰键也不会卡死
            bool comboHeld = ShortcutInput.IsComboHeld(shortcutSlot, DouluoPlugin.IsTyping());
            if (holdTracker.Tick(now - StartedAt, comboHeld))
            {
                if (matrix.IsLegacy)
                {
                    Release();          // 旧行为：松手即结算
                    return true;
                }
                SkillChannelSettle settle = SkillChannelMatrixRules.ResolveSettle(
                    matrix.ReleaseMode, matrix.MinSeconds, now - StartedAt, true, false);
                if (settle.Reason == SkillChannelSettleReason.ReleasedTooShort)
                {
                    DouluoPlugin.ShowMsg(L.T("custom_channel_too_short"));
                    Cancel();           // 未过最短有效时间 ⇒ 本次引导作废（不发终段）
                    return true;
                }
                if (settle.EmitFinal)
                {
                    Release();
                    return true;
                }
                if (!holdCompleteHinted)
                {
                    holdCompleteHinted = true;
                    DouluoPlugin.ShowMsg(L.T("custom_channel_hold_complete"));   // on_complete：松手不结束
                }
            }
            return false;
        }

        private bool holdCompleteHinted;

        /// <summary>
        /// M8-10：结算点的充能层数 + 冷却 + 冷却组**单源收口**（引导技在 Release 成功时调用；Cancel/打断不扣层）。
        /// 口径：
        ///   · extras 缺失（CSV 基线行）⇒ 逐字节旧行为：无论成功取消都写一次 CD；
        ///   · extras 存在：<paramref name="consumeCharge"/> 为真才扣 1 层；层数未尽不进 CD；
        ///     耗尽（或有层数时取消）才写 CD，并按冷却组把同组技一起冷静。
        /// </summary>
        protected void SettleChargesAndCooldown(bool consumeCharge)
        {
            SkillPrimitivePlan plan = null;
            if (skill != null) SkillPrimitiveRunner.TryGetPlan(skill, out plan);
            SkillRuntimeExtras extras = plan != null ? plan.Extras : null;

            if (extras == null)
            {
                SkillProjectiles.StartCooldown(soul, skill, CooldownOverrideSeconds);
                return;
            }

            // 单源：结算扣层裁决在 Core（SkillCostRules.SettleCharge），运行时不另写一套
            bool exhausted = SkillCastStateRuntime.SettleCharge(soul, skill.Order, extras, consumeCharge);
            if (exhausted)
            {
                // legacy 退役批·R2：G24 连招窗口机制删除 ⇒ 恒走满 CD（= 无窗口旧路径）。
                SkillProjectiles.StartCooldown(soul, skill, CooldownOverrideSeconds);
                SkillSystem.ApplyCooldownGroup(soul, plan, skill.Order);
            }

        }

        protected void PlayLoopAnim()
        {
            // M8-10（08 记债）：有 hold:/seg: 片段语义时，循环段改按片段计划调度（只启一次，不反复抢动作）
            if (loopClip.IsValid && !loopClipStarted)
            {
                loopClipStarted = true;
                if (!suppressAnim && SkillChoreography.TryStartChannelLoopClip(player, loopClip)) return;
                // 状态缺失/被抑制 ⇒ 回退旧 SetTrigger 路径（不连续重试，避免每帧造 runner）
            }
            if (loopClipStarted && loopClip.IsValid) return; // 已是片段调度：不再 SetTrigger 抢动作
            if (!rooting && matrix.MovePolicy != SkillChannelMovePolicy.Slow) return;  // 无动作引导：不播动作
            if (anim == null) return;
            // 27b A3（P0）：消费创建时快照的抑制态（试放 finally 复位静态旗标后通道循环动画不得照打本体）
            if (suppressAnim) return;
            if (Time.time < nextAnim) return;
            nextAnim = Time.time + Mathf.Max(0.35f, animInterval);
            try { anim.SetTrigger(animTrigger); } catch { }
        }

        protected bool Finished { get { return s_finished; } }

        public virtual void Release()
        {
            if (s_finished) return;
            s_finished = true;
            // 持续扣魂停回：引导正常结束当帧立即恢复回魂（尾巴 0 帧）。
            ClearOngoingSpiritDrain();
            // Slice 4b：结束当帧通知指示器（外圈隐 + 法阵走 0.5s 淡出，脱离宿主后自行收尾）
            if (_rangeIndicator != null) _rangeIndicator.NotifyHostFinished();
            // Slice 9b：引导结束 → 通知远端清场（幂等）
            NotifyRemoteZoneEnd();
            SkillProjectiles.ClearActiveChannel(this);
            SkillProjectiles.ClearRootChannel(this);
            SkillProjectiles.ClearSlowChannel(this);
            try { OnRelease(); } catch (Exception e) { DouluoPlugin.Log.LogWarning("[Channel] release failed: " + e.Message); }
            // P0-2：引导「正常结算」才是消耗充能层的时点（打断/取消不扣层，解「打断永久少层」）
            SettleChargesAndCooldown(true);
            UnityEngine.Object.Destroy(gameObject, 2f);
        }

        public virtual void Cancel()
        {
            if (s_finished) return;
            s_finished = true;
            // 持续扣魂停回：引导打断/取消当帧立即恢复回魂（尾巴 0 帧）。
            ClearOngoingSpiritDrain();
            // Slice 4b：打断/取消同帧 Destroy 前先通知（外圈隐 + 法阵脱离宿主走 0.5s 淡出）
            if (_rangeIndicator != null) _rangeIndicator.NotifyHostFinished();
            // Slice 9b：打断/取消 → 通知远端清场（幂等）
            NotifyRemoteZoneEnd();
            SkillProjectiles.ClearActiveChannel(this);
            SkillProjectiles.ClearRootChannel(this);
            SkillProjectiles.ClearSlowChannel(this);
            try { OnCancel(); } catch { }
            // 取消/打断不扣层；只有「层数本来就空了」才保留旧 CD 口径
            SettleChargesAndCooldown(false);
            UnityEngine.Object.Destroy(gameObject);
        }

        protected abstract void OnRelease();
        protected virtual void OnCancel() { }

        protected void SpawnDamagePulse(float radius, float dmgMul, bool fewerTargetsMore)
        {
            try
            {
                int count = 0;
                var snapshot = new List<Character>(Character.GetAllCharacters());
                for (int i = 0; i < snapshot.Count; i++)
                {
                    var c = snapshot[i];
                    if (c == null || c is Player || c.IsDead()) continue;
                    if (Vector3.Distance(c.transform.position, player.transform.position) > radius) continue;
                    count++;
                }
                float mul = dmgMul;
                if (fewerTargetsMore) mul *= Mathf.Lerp(2.2f, 1f, Mathf.Clamp01((count - 1) / 4f));
                var dmg = CombatDamageApplier.ComputeSkillDamage(soul, skill, mul, "slash");
                SkillCombatHelpers.DamageAt(player, player.transform.position, radius, dmg, false);
                if (count > 0)
                {
                    SkillSystem.SpawnVfx("fx_crit", player.transform.position + player.transform.up * 1.2f);
                    // 联机表现 C · Wave 2（批 E · P2）：旧旋风脉冲 fx_crit 远端重建（legacy 无 ctx ⇒ skillId 空串）
                    RemoteCastFxRuntime.SendPointFx(player, "",
                        SkillFxEventFxKind.FxCrit, player.transform.position + player.transform.up * 1.2f);
                }
            }
            catch { }
        }
    }

    // 万剑归宗蓄力：每 0.5 秒 +1 把飞剑（扣魂力），松手全部飞向鼠标位置
    public class DdChargedSwords : DdChannelBase
    {
        private readonly List<GameObject> swords = new List<GameObject>();
        private float nextSpawn;
        private SkillExecutionContext _v2Ctx;
        private int _maxWeapons = OrbitVolleyRules.MaxVolleyCount;
        // G8/P1：本技 weapon_scale / weapon_prefab 只在 InitFromContext 解析一次缓存（飞剑循环不再每把重解整串）
        private float _weaponScale = 1f;
        // R4-b/C28：`weapon_prefab` 钉死的飞剑模型（空串 = 未设 = 手持/武魂兜底旧链路）
        private string _weaponPrefab = "";
        // W2b-1（B7 channel.drain 运行时·闸门 B-1 处置方案 2）：引导扣魂曲线的**专用承接三键**。
        // 为何不用 _v2Ctx：本类 Init() 会把 _v2Ctx 清成 null，而 InitFromContext 先赋 _v2Ctx = ctx 再调 Init()
        //   ⇒ 生产路径上 _v2Ctx 恒 null（既有裁决 91d2da28，“死代码实为既有平衡承重”）。
        //   曲线若挂在 _v2Ctx 上就永不生效（闸门 B-1），故在 InitFromContext 里一次性快照到本三键。
        // 缺省中性（kind=Linear / rate=0 / cap=0）⇒ Evaluate 恰 1.0f ⇒ 与旧标量位级相同。
        private SkillDefCurveKind _drainCurveKind = SkillDefCurveKind.Linear;
        private float _drainRate;
        private float _drainCap;
        // 探针波 B（W2b#1）：最近一拍**实扣魂力**（既有 drainCost 变量的副本，零行为变更）。
        // 为什么缓存实扣、不在探针里复算曲线：`SkillChannelCurveRules.Evaluate` 在本文件必须恰 1 处
        // （SkillChannelDrainWiringLockTests / ChannelRangeVfxTests 双向计数钉住）；读「真正扣掉的那一笔」
        // 既是最真的运行时段，也不新增求值点。
        private float _probeLastTickCost;
        // G4（R3/D4 双层指示器）：引导几何的**专用快照二键**（选敌计划 + mul）。
        // 为何不用 _v2Ctx：与上面 drain 三键**同一个坑**——本类 Init() 把 _v2Ctx 清成 null，
        //   InitFromContext 先赋后调 Init() ⇒ 生产路径 _v2Ctx 恒 null（裁决 91d2da28）。
        //   几何若挂 _v2Ctx ⇒ 指示器永不显示（静默失效，闸门 B-1 同款）。故在 InitFromContext 里快照。
        private TargetingPlan _channelPlan;
        private float _channelRadiusMul = 1f;

        /// <summary>已聚飞剑数量（HUD 准星计数）。</summary>
        public int SwordCount { get { return swords.Count; } }

        /// <summary>飞剑上限（默认 12，数据表可配）。</summary>
        public int MaxSwordCount { get { return _maxWeapons; } }

        /// <summary>本引导最大时长（秒）。</summary>
        public float MaxChannelSeconds { get { return Mathf.Max(0f, expireAt - StartedAt); } }

        /// <summary>
        /// 探针波 B（W2b#1）：扣魂曲线只读快照。三量口径：
        /// baseCost = Max(5, Spirit)（与 drain 表达式的基准逐字一致）；
        /// curveMultiplier = 最近一拍实扣 ÷ baseCost（Core `ProbeFormatRules.DrainMultiplierFromLastTick`）
        ///   —— 注意这是**总倍数 = 曲线 × 魂耗折价**，不是纯曲线值（Spec 微补 M-2）；
        /// tickInterval = ResolveTickInterval()（与刷剑间隔同一函数）。
        /// 首个 tick 之前实扣为 0 ⇒ 倍数 0.00（探针显式零值，不假装曲线已生效）。
        /// 覆盖面：只有本类（万剑归宗类通道）覆盖本方法；斧刃风暴/primitive 通道走基类 false（Spec m-3）。
        /// </summary>
        public override bool TryGetDrainProbe(out float baseCost, out float curveMultiplier, out float tickInterval)
        {
            baseCost = resolvedSkill != null ? Mathf.Max(5f, resolvedSkill.Spirit) : 0f;
            curveMultiplier = ProbeFormatRules.DrainMultiplierFromLastTick(_probeLastTickCost, baseCost);
            tickInterval = ResolveTickInterval();
            return true;
        }

        /// <summary>
        /// 刷剑间隔**单源**（Update 与探针共用；禁两处各写一份 ⇒ 三大断环根因）。
        /// 生产路径 `_v2Ctx` 恒 null（Init 清空）⇒ 实际恒 0.5s，与抽取前逐位相同。
        /// </summary>
        private float ResolveTickInterval()
        {
            return (_v2Ctx != null && _v2Ctx.Plan.Delivery.TickInterval > 0f)
                ? Mathf.Max(0.15f, _v2Ctx.Plan.Delivery.TickInterval)
                : 0.5f;
        }

        protected override float? CooldownOverrideSeconds
        {
            get { return _v2Ctx != null && _v2Ctx.Plan != null ? (float?)_v2Ctx.Plan.Cd : null; }
        }

        public override void Init(SoulState soul, Player player, LearnedSkill skill)
        {
            base.Init(soul, player, skill);
            animInterval = 0.65f;
            nextSpawn = 0f;
            expireAt = Time.time + 20f;
            _v2Ctx = null;
            // W2b-1：曲线三键随实例初始化回到中性（无 Extras 的旧链路 ⇒ 倍数 1，零漂移）
            _drainCurveKind = SkillDefCurveKind.Linear;
            _drainRate = 0f;
            _drainCap = 0f;
            _probeLastTickCost = 0f;
            // G4：几何快照回中性（null ⇒ ChannelGeometry 走基类 IsValid=false，不画假圈）
            _channelPlan = null;
            _channelRadiusMul = 1f;
            _maxWeapons = OrbitVolleyRules.MaxVolleyCount;
            if (SkillCustomActions.GetAction(skill.WuhunId, resolvedSkill.Name) == null) animTrigger = "swing_longsword1";
        }

        public void InitFromContext(SkillExecutionContext ctx)
        {
            _v2Ctx = ctx ?? throw new ArgumentNullException("ctx");
            Init(ctx.Soul, ctx.Caster, ctx.Skill);
            if (ctx.EffectiveSlot > 0) Slot = ctx.EffectiveSlot;
            ConfigureLockMove(ctx.Plan.Delivery.LockMove, ctx.Plan.SkillId);
            float maxDur = ctx.Plan.Delivery.ChannelDuration > 0f ? ctx.Plan.Delivery.ChannelDuration : 20f;
            expireAt = StartedAt + Mathf.Max(1f, maxDur);
            _maxWeapons = ctx.Plan.Delivery.Count > 0
                ? OrbitVolleyRules.ClampVolleyCount(ctx.Plan.Delivery.Count)
                : OrbitVolleyRules.MaxVolleyCount;
            // refine#2 P1：整串只解一次（不用 _v2Ctx：Init() 会清它，这里直接用形参 ctx 更稳）
            string rawParams = ctx.Plan.Delivery != null ? ctx.Plan.Delivery.RawParams : null;
            SkillProjectileExtras extras = SkillProjectileExtras.Parse(rawParams);
            _weaponScale = extras.WeaponScale;
            _weaponPrefab = extras.WeaponPrefab;
            // W2b-1（B7·方案 2）：引导扣魂曲线三键在这里快照（不能用 _v2Ctx 承接：Init() 刚把它清了）。
            SkillDefCurveV3 drainCurve = ctx.Plan.Extras?.Channel?.Drain;
            _drainCurveKind = drainCurve != null ? drainCurve.Kind : SkillDefCurveKind.Linear;
            _drainRate = drainCurve != null ? drainCurve.Rate : 0f;
            _drainCap = drainCurve != null ? drainCurve.Cap : 0f;
            // G4（R3/D4）：引导几何二键快照（同上，从形参 ctx 快照，不读 _v2Ctx）。
            _channelPlan = ctx.Plan.Targeting;
            _channelRadiusMul = ctx.RadiusMultiplier;
        }

        /// <summary>
        /// G4：真实范围几何 = 快照 plan + mul（万剑归宗：enemy_circle_point radius=3 ⇒ 圆半径 3×mul，
        /// 锚点类型 AimPoint ⇒ 圆心由 <see cref="TryGetChannelAimPoint"/> 每帧给）。
        /// 快照缺失（旧无 plan 链路）⇒ 基类 IsValid=false，不画。
        /// </summary>
        public override RangeGeometry ChannelGeometry
        {
            get
            {
                if (_channelPlan == null || player == null) return base.ChannelGeometry;
                Vector3 origin = player.transform.position;
                Vector3 forward = player.transform.forward;
                return RangeGeometryRules.Build(
                    _channelPlan,
                    _channelRadiusMul,
                    new DdVec3(origin.x, origin.y, origin.z),
                    new DdVec3(forward.x, forward.y, forward.z));
            }
        }

        /// <summary>
        /// G4：落点 = **释放瞬间的准星点**（和 OnRelease 齐射方向同源同调用：
        /// 两处都走 <see cref="SkillProjectiles.AimPoint"/>，不得另写第二条射线解析）。
        /// </summary>
        public override bool TryGetChannelAimPoint(out Vector3 aimPoint)
        {
            if (player == null) { aimPoint = Vector3.zero; return false; }
            aimPoint = SkillProjectiles.AimPoint(player);
            return true;
        }

        /// <summary>G4：计数态进度（已聚飞剑 / 上限）——比秒数更贴「这发能打几把」的真实预期。</summary>
        public override float ChannelProgress01
        {
            get { return ChannelRangeRules.ProgressFromCount(swords.Count, _maxWeapons); }
        }

        void Update()
        {
            if (Finished) return;
            if (soul == null || player == null || Time.time > expireAt) { Release(); return; }
            if (Player.m_localPlayer != player) { Cancel(); return; }
            if (TickChannelInput()) return;

            PlayLoopAnim();

            float interval = ResolveTickInterval();

            if (Time.time >= nextSpawn && swords.Count < _maxWeapons)
            {
                nextSpawn = Time.time + interval;
                // W2b-1（B7 channel.drain 运行时·方案 2）：每把飞剑的扣魂 = 生产基准 × 曲线倍数。
                // 基准 = Mathf.Max(5f, resolvedSkill.Spirit)（W01_A02: spirit_cost=15 ⇒ 15/把 × 12 把 = 180，与改前逐位相同）；
                // 曲线三键由 InitFromContext 快照（_v2Ctx 被 Init() 清空，读它就不生效——闸门 B-1）；
                // 横轴 = 已引导秒数（Time.time - StartedAt）。
                // 不乘 interval：基准是「每把」单价而非每秒速率，乘 0.5 会把生产基准砍半（平衡变更）。
                // 未配置（无快照 / 曲线缺省 / rate=0 且 cap=0）⇒ 倍数恰 1.0f ⇒ 乘积与旧标量位级相同；
                // rate=0 且 cap<1 时求值器返回 cap（设计 §6.3 边界，运行时不为它特例）。
                float drainMul = SkillChannelCurveRules.Evaluate(_drainCurveKind, _drainRate, _drainCap, Time.time - StartedAt);
                float drain = Mathf.Max(5f, resolvedSkill.Spirit) * drainMul;
                float drainCost = SkillSystem.SpendSpirit(soul, drain);
                if (soul.Spirit < drainCost) { DouluoPlugin.ShowMsg(L.T("custom_charge_nospirit")); Release(); return; }
                soul.Spirit -= drainCost;
                // 持续扣魂停回（尘拍板 2026-12-27）：飞剑引导按把扣魂 = 「持续扣魂」⇒ 落账（拍子间隔同刷剑间隔）。
                NoteOngoingSpiritDrain(ResolveTickInterval());
                // P1-4：打断退费基数要含引导期 drain（基类单源）；W2b-1：记的是曲线缩放后的实扣额
                TrackSpent(drainCost);
                _probeLastTickCost = drainCost;   // 探针波 B：与 TrackSpent 同一变量，零行为变更
                try { soul.Save(); } catch { }
                SpawnOne();
                // 召唤音效：OrbitVolleyRules.ResolveSoundKeys 优先按 skill_id 索引，回落 wuhunId|skillName#spawn
                PlayVolleySound("spawn", "sfx_sword_swing");
            }
            for (int i = 0; i < swords.Count; i++)
            {
                if (swords[i] == null) continue;
                float ang = Time.time * 2.2f + i * Mathf.PI * 2f / Mathf.Max(1, swords.Count);
                Vector3 pos = player.transform.position + Vector3.up * 1.35f
                    + new Vector3(Mathf.Cos(ang) * 1.0f, Mathf.Sin(Time.time * 3f + i) * 0.2f, Mathf.Sin(ang) * 1.0f);
                swords[i].transform.position = pos;
                // 环绕时剑尖朝下（模型 +Y 为剑尖，绕本地 Z 翻 180°）
                swords[i].transform.rotation = Quaternion.Euler(0f, ang * Mathf.Rad2Deg, 180f);
            }
        }

        private void PlayVolleySound(string suffix, string fallbackHint)
        {
            string sid = _v2Ctx != null && _v2Ctx.Plan != null && !string.IsNullOrEmpty(_v2Ctx.Plan.SkillId)
                ? _v2Ctx.Plan.SkillId
                : (resolvedSkill != null && !string.IsNullOrEmpty(resolvedSkill.SkillId) ? resolvedSkill.SkillId : (skill != null ? skill.SkillId : ""));
            string wid = _v2Ctx != null && _v2Ctx.Plan != null && !string.IsNullOrEmpty(_v2Ctx.Plan.WuhunId)
                ? _v2Ctx.Plan.WuhunId
                : (skill != null && !string.IsNullOrEmpty(skill.WuhunId) ? skill.WuhunId : "W01");
            string baseName = resolvedSkill != null && !string.IsNullOrEmpty(resolvedSkill.Name)
                ? resolvedSkill.Name
                : (_v2Ctx != null && _v2Ctx.Plan != null ? _v2Ctx.Plan.NameBase : (skill != null ? skill.Name : ""));
            SkillSounds.Play(soul, player, sid, wid, baseName, suffix, fallbackHint, SoulSkillFx.OverlayText(soul));
        }

        private void SpawnOne()
        {
            try
            {
                Color col = _v2Ctx != null && string.IsNullOrEmpty(_v2Ctx.Element)
                    ? SoulSkillFx.ResolvePresentationColor(_v2Ctx)
                    : SkillProjectiles.ElementColor(skill.Element);
                var go = SkillProjectiles.CreateSwordVisual(null, col, _weaponScale, _weaponPrefab);
                go.transform.position = player.transform.position + Vector3.up * 1.35f;
                swords.Add(go);
            }
            catch { }
        }

        protected override void OnRelease()
        {
            if (swords.Count == 0) { DouluoPlugin.ShowMsg(L.T("custom_charge_none")); return; }
            Vector3 aim = SkillProjectiles.AimPoint(player);
            float spd = (_v2Ctx != null && _v2Ctx.Plan != null && _v2Ctx.Plan.Delivery.Speed > 0f)
                ? Mathf.Max(8f, _v2Ctx.Plan.Delivery.Speed)
                : 24f;
            SkillPrimitivePlan plan = _v2Ctx != null ? _v2Ctx.Plan : null;
            Color col = _v2Ctx != null && string.IsNullOrEmpty(_v2Ctx.Element)
                ? SoulSkillFx.ResolvePresentationColor(_v2Ctx)
                : SkillProjectiles.ElementColor(skill.Element);

            for (int i = 0; i < swords.Count; i++)
            {
                var sw = swords[i];
                if (sw == null) continue;
                Vector3 dir = (aim - sw.transform.position).normalized;
                if (i > 0)
                {
                    dir = Quaternion.Euler(UnityEngine.Random.Range(-6f, 6f), UnityEngine.Random.Range(-6f, 6f), 0f) * dir;
                }
                var proj = sw.AddComponent<DdSwordProjectile>();
                proj.Init(player, soul, skill, plan, dir, spd);
                // 联机表现 C · Wave 2（批 C）：每把飞剑一发事件包（最终方向已含随机抖动，远端无法复现）。
                RemoteCastFxRuntime.SendProjectileVolley(player, new SkillFxProjectileVolley
                {
                    SkillId = plan != null ? plan.SkillId : (skill != null ? skill.SkillId : ""),
                    SpawnPos = new DdVec3(sw.transform.position.x, sw.transform.position.y, sw.transform.position.z),
                    Dir = new DdVec3(dir.x, dir.y, dir.z),
                    Up = new DdVec3(0f, 1f, 0f),
                    Count = 1,
                    Speed = spd,
                    MaxDist = Mathf.Min(SkillFxEventLimits.MaxMaxDist, spd * 1.6f),
                    LifeSeconds = 1.6f,
                    VisualShape = ProjectileVisualShape.Sword,
                    Prefab = "",
                    WeaponPrefab = _weaponPrefab,
                    WeaponScale = _weaponScale,
                    VfxScale = 1f,
                    Rgb = SkillFxEventRules.PackRgb(col.r, col.g, col.b),
                });
            }
            // 发射音效：OrbitVolleyRules.ResolveSoundKeys 优先按 skill_id 索引，回落 wuhunId|skillName#fire
            PlayVolleySound("fire", "sfx_sword_hit");
            DouluoPlugin.ShowMsg(L.F("custom_charge_fire", swords.Count));
            swords.Clear();
        }

        protected override void OnCancel()
        {
            for (int i = 0; i < swords.Count; i++) if (swords[i] != null) UnityEngine.Object.Destroy(swords[i]);
            swords.Clear();
        }

        protected override void OnDestroy()
        {
            base.OnDestroy();
            if (!Finished) OnCancel();
        }
    }

    // 斧刃风暴：长按引导，每 0.5 秒范围伤害；目标越少伤害越高；最多 15 秒；松开/再按结束
    public class DdWhirlwindChannel : DdChannelBase
    {
        private float nextPulse;

        /// <summary>本引导最大时长（秒，固定 15s）。</summary>
        public float MaxChannelSeconds { get { return Mathf.Max(0f, expireAt - StartedAt); } }

        /// <summary>
        /// G4：本通道是**无 ctx 的旧兜底路径**（仅无 plan 的中文名分派可达，CSV 技不走它），
        /// 脉冲半径硬编码 5.5f 且不吃 RadiusMultiplier ⇒ **没有可信几何**，恒 IsValid=false 不画。
        /// 显式覆写而不是默默继承：让后来的子类作者看到「这条路径被判为不可画」是**有意决定**，
        /// 不是漏接（登记残留：R9，本波次不修）。
        /// </summary>
        public override RangeGeometry ChannelGeometry
        {
            get { return base.ChannelGeometry; }
        }

        public override void Init(SoulState soul, Player player, LearnedSkill skill)
        {
            base.Init(soul, player, skill);
            expireAt = Time.time + 15f;
            animInterval = 0.75f;
            nextPulse = 0f;
            if (SkillCustomActions.GetAction(skill.WuhunId, resolvedSkill.Name) == null) animTrigger = "battleaxe_attack2";
        }

        void Update()
        {
            if (Finished) return;
            if (soul == null || player == null || Time.time > expireAt) { Release(); return; }
            if (Player.m_localPlayer != player) { Cancel(); return; }
            if (TickChannelInput()) return;
            PlayLoopAnim();
            if (Time.time >= nextPulse)
            {
                nextPulse = Time.time + 0.5f;
                // 引导期间持续消耗魂力（每次脉冲），魂力不足自动结束
                float cost = SkillSystem.SpendSpirit(soul, Mathf.Max(3f, resolvedSkill.Spirit * 0.15f));
                if (soul.Spirit < cost)
                {
                    DouluoPlugin.ShowMsg(L.T("custom_charge_nospirit"));
                    Release();
                    return;
                }
                soul.Spirit -= cost;
                // 持续扣魂停回（尘拍板 2026-12-27）：斧刃风暴逐 pulse 扣魂 = 「持续扣魂」⇒ 落账（拍子间隔 0.5s 同 nextPulse）。
                NoteOngoingSpiritDrain(0.5f);
                TrackSpent(cost);        // P1-4：打断退费基数要含引导期 pulse 扣费（基类单源）
                try { soul.Save(); } catch { }
                float pulseRadius = PassiveRuntime.ScaleSkillRadius(soul, skill, 5.5f, PassiveScopeTags.Aoe);
                SpawnDamagePulse(pulseRadius, 0.55f, true);
                try { DdNovaRing.Spawn(player.transform.position, new Color(1f, 0.75f, 0.35f), pulseRadius * 0.82f, 0.35f); RemoteCastFxRuntime.SendEventFx(player, "", SkillFxEventFxKind.ElementRing, player.transform.position, player.transform.position, pulseRadius * 0.82f, 0.35f, new Color(1f, 0.75f, 0.35f), 0f); } catch { }
            }
        }

        protected override void OnRelease()
        {
            DouluoPlugin.ShowMsg(L.F("custom_channel_end", resolvedSkill != null ? resolvedSkill.Name : skill.Name));
            try { DdNovaRing.Spawn(player.transform.position, new Color(1f, 0.75f, 0.35f), 6f, 0.5f); RemoteCastFxRuntime.SendEventFx(player, "", SkillFxEventFxKind.ElementRing, player.transform.position, player.transform.position, 6f, 0.5f, new Color(1f, 0.75f, 0.35f), 0f); } catch { }
        }
    }

    // 月牙剑气飞行物
    public class DdCrescentProjectile : MonoBehaviour
    {
        private Player player;
        private SoulState soul;
        private LearnedSkill skill;
        private float speed = 22f;
        private float hitRadius = 1.8f;
        private float expireAt;
        private bool s_hit;
        private float nextTrail;
        /// <summary>水平飞行方向（Core 单源 <see cref="CrescentFlightRules.Horizontalize"/> 的产物，y 恒 0）。</summary>
        private DdVec3 _flatDir;
        /// <summary>起手世界 y：飞行全程保持不变（定高平飞）。</summary>
        private float _launchY;

        public void Init(Player player, SoulState soul, LearnedSkill skill, float speed, float radius, DdVec3 flatDir, float launchY)
        {
            this.player = player;
            this.soul = soul;
            this.skill = skill;
            this.speed = speed;
            this.hitRadius = radius;
            this._flatDir = flatDir;
            this._launchY = launchY;
            expireAt = Time.time + 1.4f;
        }

        void Update()
        {
            if (s_hit || Time.time > expireAt) { Destroy(gameObject); return; }
            // 定高平飞（Core 单源）：只按水平方向推进，y 恒等于起手高度。
            // 旧写法 `+= transform.forward * speed * dt` 吃的是摆位朝向 —— 只要摆位那一步的方向带过俯仰，
            // 整条月牙就会一路往下沉；禁地形贴合，月牙不做地面跟随。
            DdVec3 nextPos = CrescentFlightRules.Advance(
                new DdVec3(transform.position.x, transform.position.y, transform.position.z),
                _flatDir,
                speed * Time.deltaTime,
                _launchY);
            transform.position = new Vector3(nextPos.X, nextPos.Y, nextPos.Z);
            // visual3 收尾（复闸 N-1）：**不再绕飞行轴滚转**。旧实现每帧 +720°/s（`Rotate(0,0,720·dt)`），
            // 而月牙是竖直薄带（凹口朝前）⇒ 滚转会让它高速自旋成「一团转动的白影」，正是端内读作
            // 「巨大白色拱环」的元凶之一。平飞不转 = 新月朝向稳定、玩家能看清「凹口朝前切开」。
            // 口径与 Core CrescentWaveRules 的「平飞不旋转」一致；朝向只在生成时由 LookRotation 定一次。
            if (Time.time >= nextTrail)
            {
                nextTrail = Time.time + 0.05f;
                try { SkillSystem.SpawnVfx("vfx_HitSparks", transform.position); } catch { }
            }

            var snapshot = new List<Character>(Character.GetAllCharacters());
            for (int i = 0; i < snapshot.Count; i++)
            {
                var c = snapshot[i];
                if (c == null || c is Player || c.IsDead()) continue;
                if (Vector3.Distance(c.transform.position + Vector3.up * 1.2f, transform.position) > hitRadius) continue;
                HitSnapshot(c);
                s_hit = true;
                break;
            }
        }

        private void HitSnapshot(Character target)
        {
            try
            {
                var dmg = CombatDamageApplier.ComputeSkillDamage(soul, skill, 1.3f, "slash");
                string element = skill.Element == null ? "" : skill.Element;
                float splashRadius = PassiveRuntime.ScaleSkillRadius(soul, skill, 2.6f);
                int n = SkillCombatHelpers.DamageAt(player, target.transform.position, splashRadius, dmg, false);
                SkillSystem.SpawnVfx("vfx_HitSparks", target.transform.position + Vector3.up * 1.2f);
                DdNovaRing.Spawn(target.transform.position, SkillProjectiles.ElementColor(element), 3f, 0.3f);
                // 联机表现 C · Wave 2（批 E · P2）：legacy 月牙命中远端重建（vfx_HitSparks@+1.2 + 环@target.pos）
                RemoteCastFxRuntime.SendEventFx(player, "", SkillFxEventFxKind.CrescentHit,
                    target.transform.position + Vector3.up * 1.2f, target.transform.position, 3f, 0.3f,
                    SkillProjectiles.ElementColor(element), 0f);
                DouluoPlugin.Log.LogInfo("[Projectile] crescent hit " + (target != null ? target.name : "?") + " hits=" + n);
            }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("[Projectile] crescent hit failed: " + e.Message); }
        }
    }

    // 蓄力后飞出的单把飞剑
    public class DdSwordProjectile : MonoBehaviour
    {
        private Player player;
        private SoulState soul;
        private LearnedSkill skill;
        private SkillPrimitivePlan plan;
        private Vector3 dir;
        private float speed = 24f;
        private float expireAt;
        private bool s_hit;

        public void Init(Player player, SoulState soul, LearnedSkill skill, Vector3 dir, float speed)
        {
            Init(player, soul, skill, null, dir, speed);
        }

        public void Init(Player player, SoulState soul, LearnedSkill skill, SkillPrimitivePlan plan, Vector3 dir, float speed)
        {
            this.player = player;
            this.soul = soul;
            this.skill = skill;
            this.plan = plan;
            this.dir = dir.sqrMagnitude > 1e-4f ? dir.normalized : Vector3.forward;
            this.speed = speed;
            expireAt = Time.time + 1.6f;
            // 飞行时剑尖指向飞行方向（模型 +Y 为剑尖）
            transform.rotation = Quaternion.FromToRotation(Vector3.up, this.dir);
        }

        void Update()
        {
            if (s_hit || Time.time > expireAt) { Destroy(gameObject); return; }
            float step = speed * Time.deltaTime;
            Vector3 prev = transform.position;
            transform.position = prev + dir * step;
            // 保持剑尖朝前，不再自旋

            var snapshot = new List<Character>(Character.GetAllCharacters());
            for (int i = 0; i < snapshot.Count; i++)
            {
                var c = snapshot[i];
                if (c == null || c is Player || c.IsDead()) continue;
                if (Vector3.Distance(c.transform.position + Vector3.up * 1.2f, transform.position) > 1.6f) continue;
                try
                {
                    var dmg = CombatDamageApplier.ComputeSkillDamage(soul, skill, plan, 1.1f, ResolveDamageType());
                    SkillCombatHelpers.DamageAt(player, c.transform.position, 2.2f, dmg, false);
                    SkillSystem.SpawnVfx("fx_crit", c.transform.position + Vector3.up * 1.2f);
                    // 联机表现 C · Wave 2（批 E · P1）：飞剑命中 fx_crit 远端重建（legacy 路径 skillId 空串）
                    RemoteCastFxRuntime.SendPointFx(player, "",
                        SkillFxEventFxKind.FxCrit, c.transform.position + Vector3.up * 1.2f);
                }
                catch (Exception e) { DouluoPlugin.Log.LogWarning("[Projectile] sword hit failed: " + e.Message); }
                s_hit = true;
                Destroy(gameObject);
                return;
            }

            // 碰撞实心地形/墙体/骨墙时销毁（允许骨墙阻挡飞剑）
            int wallMask = LayerMask.GetMask("terrain", "static_solid", "piece");
            if (wallMask != 0 && Physics.SphereCast(prev, 0.16f, dir, out RaycastHit wh, step, wallMask, QueryTriggerInteraction.Ignore))
            {
                var dest = wh.collider != null ? wh.collider.GetComponentInParent<Destructible>() : null;
                if (dest != null && soul != null && (skill != null || plan != null))
                {
                    try
                    {
                        var dmg = CombatDamageApplier.ComputeSkillDamage(soul, skill, plan, 1.1f, ResolveDamageType());
                        var hit = new HitData();
                        CombatDamageApplier.WriteDamage(hit, dmg);
                        hit.m_point = wh.point;
                        hit.m_dir = dir;
                        hit.m_hitType = HitData.HitType.PlayerHit;
                        if (player != null) hit.SetAttacker(player);
                        dest.Damage(hit);
                    }
                    catch (Exception de) { DouluoPlugin.Log.LogWarning("[Projectile] sword obstacle hit failed: " + de.Message); }
                }
                SkillSystem.SpawnVfx("vfx_HitSparks", wh.point);
                s_hit = true;
                Destroy(gameObject);
            }
        }

        private string ResolveDamageType()
        {
            if (plan != null && plan.Payloads != null)
            {
                for (int i = 0; i < plan.Payloads.Count; i++)
                {
                    var p = plan.Payloads[i];
                    if (p != null && (p.Kind == SkillPayloadKind.Damage || p.Kind == SkillPayloadKind.Dot) && p.HasDamageType)
                    {
                        return SkillDamageTypeVocabulary.ToWire(p.DamageType);
                    }
                }
            }
            return "pierce";
        }
    }

}
