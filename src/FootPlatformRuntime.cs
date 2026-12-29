using System;
using System.Collections.Generic;
using UnityEngine;

namespace DouluoDalu
{
    // ============================================================================================
    // C 波 · S6 · C6（脚下平台：空中漫步 / 水上行走）宿主运行时。
    //
    // 设计口径（c-wave-spec §6.3，A6 已拍板）：
    //   - **纯本地**：一块本机 GameObject（layer=piece），零 ZNetView / 零 ZDO / 零 RPC / 零 Destructible。
    //     别的客户端看不到板（只看到你「悬空」，位置由 owner 正常同步）；队友**踩不到**（板上站立只走本机物理）。
    //   - 生命周期复用 toggle 基座：开关开启期间板存在；`SkillToggleRuntime.IsActive(ownerId, skillId)` 假 ⇒ 自毁。
    //     扣魂/到期/关开关全由 SkillSystem.TickToggles 现有链处理，本文件不另写一份消耗账。
    //   - 算术单源 = Core `FootPlatformRules`（锚点解算 / 让位判定 / 下降门 / 跟随门 / 词表），
    //     本文件只做三件 Unity 才做得了的事：建本地 GameObject、每 FixedUpdate 写 transform、读 Crouch 输入。
    //   - G3 让位：地形顶面够到板顶（减容差）⇒ 关碰撞体（玩家继续站地形，不被顶飞）。
    //   - G4 下降：蹲键（Crouch）**按住**且不是站在真实地形上 ⇒ 以 descend_speed 下降；松开停住。
    // ============================================================================================

    /// <summary>脚下平台的宿主（静态门面：注册、每帧兜底、清场）。</summary>
    public static class FootPlatformRuntime
    {
        private static readonly Dictionary<int, FootPlatformPlate> s_active =
            new Dictionary<int, FootPlatformPlate>();

        // 板「消失」（关开关/到期/断魂/换魂/板自毁）后的坠落缓冲（truebody-words-fallcushion 任务 B，尘拍板）：
        // 按 ownerId 记三态（Idle/Armed/Active，纯规则单源 = Core FallCushionRules），只在 Armed/Active 时每帧干活。
        // 重施放（Handle 里 Remove 旧板 + 建新板）不算消失 ⇒ Handle / Tick 会取消缓冲；退世界 ClearAll 不挂缓冲。
        private static readonly Dictionary<int, FallCushionState> s_fallCushion =
            new Dictionary<int, FallCushionState>();

        /// <summary>当前在册的板数（审计/测试）。</summary>
        public static int ActiveCount { get { return s_active.Count; } }

        /// <summary>当前挂着坠落缓冲的 owner 数（审计；常态 0）。</summary>
        public static int FallCushionCount { get { return s_fallCushion.Count; } }

        /// <summary>
        /// `special_handler=foot_platform` 的消费口（<see cref="SkillPrimitiveRunner.TryInvokeSpecialHandler"/> 调用）。
        /// 施放 = 拆旧板 + 建新板（同技能重放即刷新）。载荷参数只从载荷块读（<see cref="FootPlatformPayload"/> 单源）。
        /// </summary>
        public static bool Handle(SkillExecutionContext ctx)
        {
            if (ctx == null || ctx.Caster == null || ctx.Soul == null || ctx.Plan == null) return false;
            Player caster = ctx.Caster;

            // 试放抑制态不动本体（与所有写本体状态的运行时同一条纪律：27g / 规格 §0.3-5）。
            if (!ForgePreviewRules.ShouldTouchLocalBody(SkillChoreography.SuppressFor(caster))) return true;

            FootPlatformSpec spec = FootPlatformPayload.ResolveFromPlan(ctx.Plan);
            int ownerId = caster.GetInstanceID();

            // 同一玩家重施 = 刷新（拆旧板防叠板）。
            Remove(ownerId);

            // 水上模式：游泳/涉水时施放 ⇒ 先把本地玩家抬到板顶（bug-footplatform-water，尘拍板「释放后浮上水面」）。
            // 顺序：先抬人（脚底落到板顶）再 Spawn —— Spawn 的初值锚点 = 脚底 − 板厚，抬后首帧板已在终位。
            TryLiftOntoWaterPlate(caster, spec);

            FootPlatformPlate plate = FootPlatformPlate.Spawn(caster, ownerId, ctx.Plan.SkillId, spec);
            if (plate != null)
            {
                s_active[ownerId] = plate;
                // 同技能重施放 = 刷新板（新板在 ⇒ 不算「平台消失」）⇒ 取消可能残留的坠落缓冲，
                // 别让一次重施放留下一个永久缓冲态（否则之后正常跳崖也免伤）。
                s_fallCushion.Remove(ownerId);
            }
            // 片 4c-3（A9）：本技若带 `toggle_origin=1`（v3 开关技迁移行）⇒ 向域活性账本 Enter；
            // 此后板的存活判定（只读 SkillToggleRuntime.IsActive 双源门面）就能看到「开着」；
            // 小 ticker 的 drain/到期把条目退掉 ⇒ IsActive 假 ⇒ FixedUpdate 自毁（现成轮询门保留作消费）。
            SkillSystem.FeedHookZoneActivity(ctx);
            return true;
        }

        /// <summary>
        /// 每帧兜底（挂 <c>DouluoDalu.cs</c> 与 <c>TickToggles</c> 同拍；存活判定单源仍是
        /// <see cref="SkillToggleRuntime.IsActive"/>，本方法只清「玩家对象已换/已销毁」的悬空条目）。
        /// </summary>
        public static void Tick(Player player, SoulState soul)
        {
            if (player == null) { ClearAll(); return; }
            int ownerId = player.GetInstanceID();
            FootPlatformPlate plate;
            if (s_active.TryGetValue(ownerId, out plate) && (plate == null || plate.CasterRef != player))
            {
                s_active.Remove(ownerId);
            }
            // 坠落缓冲驱动（只有 Armed/Active 的 owner 才干活，常态首行早退零开销）
            TickFallCushion(player, ownerId);
        }

        /// <summary>
        /// 每帧驱动坠落缓冲（状态机单源 = Core <see cref="FallCushionRules"/>）：
        /// Armed（等离地）→ 离地且在空中 = Active（每帧把摔伤基准钉到当前 y）→ 落地/入水/死亡/附着/传送 = Idle。
        /// 钉法走 <see cref="CharacterAirAltitude.PinToCurrentHeight"/>（与真身飞行降落 / 水上抬升同一共享口，禁自反射）。
        /// </summary>
        private static void TickFallCushion(Player player, int ownerId)
        {
            FallCushionState state;
            if (!s_fallCushion.TryGetValue(ownerId, out state)) return;
            // 板还在（重施放/刷新后新板已接管）⇒ 不是「平台消失」，取消缓冲
            if (s_active.ContainsKey(ownerId)) { s_fallCushion.Remove(ownerId); return; }

            FallCushionState next = FallCushionRules.Step(state, Time.deltaTime,
                player.IsDead(), player.IsAttached(), player.IsTeleporting(),
                player.IsOnGround(), player.InLiquid(), player.IsSwimming());
            if (!FallCushionRules.IsEngaged(next.Phase))
            {
                s_fallCushion.Remove(ownerId);
                return;
            }
            // 只在「已离地且仍在空中」的帧钉基准（落地/水里/等离地那张帧乱动不得）
            if (FallCushionRules.ShouldPin(next.Phase)) CharacterAirAltitude.PinToCurrentHeight(player);
            s_fallCushion[ownerId] = next;
        }

        /// <summary>退世界清场（挂 <see cref="SkillSpecialHooks.ResetOnExitWorld"/>；本地 GameObject 不随场景卸载，必须摘干净）。</summary>
        public static void ClearAll()
        {
            foreach (KeyValuePair<int, FootPlatformPlate> kv in s_active)
            {
                if (kv.Value != null) UnityEngine.Object.Destroy(kv.Value.gameObject);
            }
            s_active.Clear();
            // 退世界不用缓冲（且注册表已清 ⇒ 随后 OnDestroy 的回摘不会误挂缓冲）
            s_fallCushion.Clear();
        }

        /// <summary>板自毁时回摘注册表（幂等；防字典残留悬空引用）。</summary>
        public static void NotifyDestroyed(int ownerId, FootPlatformPlate plate)
        {
            FootPlatformPlate current;
            if (s_active.TryGetValue(ownerId, out current) && current == plate)
            {
                s_active.Remove(ownerId);
                // 板真的以「消失」离场（关开关/到期/断魂/换魂/板自毁）⇒ 给施法者挂上坠落缓冲（等离地）。
                // 重施放走 Remove(ownerId)（先摘表、旧板 Destroy 延后到帧末才 OnDestroy）⇒ 这里 current 已是新板/无条目，
                // 不会走到本分支（另：Handle 建新板时与 Tick 也会主动取消残留缓冲）。
                ArmFallCushion(ownerId, plate);
            }
        }

        /// <summary>挂坠落缓冲（只在板确实消失时调；施法者已不在则无事发生）。</summary>
        private static void ArmFallCushion(int ownerId, FootPlatformPlate plate)
        {
            if (plate == null) return;
            Player caster = plate.CasterRef;
            if (caster == null) return;
            s_fallCushion[ownerId] = FallCushionRules.Arm();
        }

        private static void Remove(int ownerId)
        {
            FootPlatformPlate old;
            if (s_active.TryGetValue(ownerId, out old) && old != null)
            {
                UnityEngine.Object.Destroy(old.gameObject);
            }
            s_active.Remove(ownerId);
        }

        /// <summary>
        /// 水上模式施放瞬间把本地玩家抬到板顶（尘拍板：瞬间抬上去，不做平滑上浮动画）。
        /// <para>为什么需要：板顶 = 静水面 + <see cref="FootPlatformRules.WaterSurfaceOffsetMeters"/> + 板厚（≈ 水面 + 0.27），
        /// 而游泳时眼位只在水面上方约 0.31m ⇒ 板卡在眼位附近，`GameCamera` 遮挡射线把镜头拉到第一人称。</para>
        /// <para>判据单源 = <see cref="FootPlatformRules.ShouldLiftOntoPlate"/>；位移走仓内现成单源
        /// （<see cref="SkillDashSweep.MoveCharacterSafely"/> 写 transform + rb + 清速度，
        /// <see cref="CharacterAirAltitude.PinToCurrentHeight"/> 钉摔伤基准），不走原版传送（有冷却门/延迟/回滚弹窗）。
        /// 只改 y，x/z 与朝向不动。守卫（死亡/传送/附着/坐姿/试放）任一成立就不动玩家。</para>
        /// </summary>
        private static void TryLiftOntoWaterPlate(Player caster, FootPlatformSpec spec)
        {
            if (spec.Mode != FootPlatformMode.Water) return;
            if (caster != Player.m_localPlayer) return;
            if (caster.IsDead() || caster.IsTeleporting() || caster.IsAttached() || caster.IsSitting()) return;

            Vector3 pos = caster.transform.position;
            float waterY = FootPlatformPlate.ResolveStaticWaterLevelY(pos + Vector3.up * 0.1f);
            bool hasWater = FootPlatformRules.HasValidWater(waterY);
            // 板底锚点走既有 Core 单源；抬人时不让地面参与（groundY 不读、hasGround=false），
            // 岸上/浅滩由 ShouldLiftOntoPlate 的 inLiquid 门挡住。
            float anchorY = FootPlatformRules.ResolveAnchorY(spec.Mode, pos.y, waterY, 0f, spec.Thickness, false);
            float plateTop = FootPlatformRules.PlateTopY(anchorY, spec.Thickness);
            bool inLiquid = caster.InLiquid() || caster.IsSwimming();
            if (!FootPlatformRules.ShouldLiftOntoPlate(spec.Mode, hasWater, inLiquid, pos.y, plateTop)) return;

            SkillDashSweep.MoveCharacterSafely(caster, new Vector3(pos.x, plateTop, pos.z));
            CharacterAirAltitude.PinToCurrentHeight(caster);
        }
    }

    /// <summary>
    /// 一块本地平台（挂在自建的 Cube 上）。每 FixedUpdate：
    /// ① 存活自检（caster 悬空 / 开关关 ⇒ 自毁）；② 锚点解算 + 让位；③ 蹲下降；④ 水平平滑跟随；⑤ 小环视觉。
    /// </summary>
    public sealed class FootPlatformPlate : MonoBehaviour
    {
        private Player _caster;
        private int _ownerId;
        private string _skillId;
        private FootPlatformSpec _spec = new FootPlatformSpec();
        private Collider _collider;
        private float _descendOffset;
        private float _nextRingAt;

        /// <summary>宿主兜底 tick 用的引用回查。</summary>
        public Player CasterRef { get { return _caster; } }

        /// <summary>射线命中缓冲（RaycastNonAlloc 零 GC；板只有一个，8 条足够）。</summary>
        private static readonly RaycastHit[] s_hitBuffer = new RaycastHit[8];

        /// <summary>地面掩码惰性解析（与 DdPersistentZone.Spawn 同一族）。</summary>
        private static int s_groundMask = -1;

        private static int GroundMask
        {
            get
            {
                if (s_groundMask < 0)
                {
                    s_groundMask = LayerMask.GetMask("terrain", "static_solid", "piece", "Default");
                }
                return s_groundMask;
            }
        }

        /// <summary>
        /// 建板：Cube primitive（自带 BoxCollider + MeshRenderer），层选型 piece → static_solid → 0
        /// （与 BoneWallRuntime.ResolveWallLayer 同一族）。缩放 = 板宽 × 板厚 × 板宽。
        /// **零 ZNetView / 零 ZDO**：这是「队友踩不到」的机制保证（规格 §6.4 联机口径）。
        /// </summary>
        public static FootPlatformPlate Spawn(Player caster, int ownerId, string skillId, FootPlatformSpec spec)
        {
            if (caster == null) return null;

            int layer = LayerMask.NameToLayer("piece");
            if (layer < 0) layer = LayerMask.NameToLayer("static_solid");
            if (layer < 0) layer = 0;

            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = "dd_foot_platform";
            go.layer = layer;
            // 初值口径 = air 锚点（脚底 − 板厚）→ 板中心（Core 单源）：首帧板顶正好落在脚底；
            // 不再把板中心直接放到脚底（那会让板顶先高出脚底 +板厚/2）。
            Vector3 spawnPos = caster.transform.position;
            float spawnThickness = FootPlatformRules.ClampThickness(spec.Thickness);
            float spawnAnchorY = spawnPos.y - spawnThickness;
            go.transform.position = new Vector3(
                spawnPos.x,
                FootPlatformRules.PlateCenterY(spawnAnchorY, spawnThickness),
                spawnPos.z);
            go.transform.localScale = new Vector3(
                FootPlatformRules.PlateWidthMeters,
                spec.Thickness,
                FootPlatformRules.PlateWidthMeters);

            // 半透明薄片视觉（发光材质；关视觉走 cfg，板本体照常工作）。
            MeshRenderer mr = go.GetComponent<MeshRenderer>();
            if (mr != null)
            {
                Material mat = ProcAssets.GetGlowMaterial(new Color(0.45f, 0.85f, 0.95f, 0.55f));
                if (mat != null) mr.sharedMaterial = mat;
            }

            var plate = go.AddComponent<FootPlatformPlate>();
            plate._caster = caster;
            plate._ownerId = ownerId;
            plate._skillId = skillId ?? "";
            plate._spec = spec;
            plate._collider = go.GetComponent<Collider>();
            plate._nextRingAt = Time.time + FootPlatformRules.RingIntervalSeconds;
            return plate;
        }

        private void FixedUpdate()
        {
            if (_caster == null)
            {
                FootPlatformRuntime.NotifyDestroyed(_ownerId, this);
                UnityEngine.Object.Destroy(gameObject);
                return;
            }

            // ① 开关态判定单源：开关关闭（手动/到期/魂尽/死亡/换魂，全由 toggle ticker 关）⇒ 板消失、恢复原版重力。
            if (!SkillToggleRuntime.IsActive(_ownerId, _skillId))
            {
                FootPlatformRuntime.NotifyDestroyed(_ownerId, this);
                UnityEngine.Object.Destroy(gameObject);
                return;
            }

            Vector3 pos = _caster.transform.position;
            float footY = pos.y;

            // ② 地面探测（让位与「真实地形」判定的输入）：从脚底上方 0.3 向下 4 米，跳过板自己的碰撞体。
            bool hasGround = false;
            float groundY = footY;
            int hitCount = Physics.RaycastNonAlloc(
                pos + Vector3.up * 0.3f, Vector3.down, s_hitBuffer, 4f, GroundMask, QueryTriggerInteraction.Ignore);
            float bestDist = float.MaxValue;
            for (int i = 0; i < hitCount; i++)
            {
                if (s_hitBuffer[i].collider == _collider) continue;
                if (s_hitBuffer[i].distance < bestDist)
                {
                    bestDist = s_hitBuffer[i].distance;
                    groundY = s_hitBuffer[i].point.y;
                    hasGround = true;
                }
            }

            // ③ 站在真实地形上（不是站在板上）⇒ 下降偏移归零（板贴地让位，防「走开悬崖边掉到旧板高度」）。
            bool onRealGround = FootPlatformRules.IsOnRealGround(hasGround, footY, groundY);
            if (onRealGround) _descendOffset = 0f;

            // ④ G4 下降：蹲按住且非真实地形（站在地上不降，否则松手时板已沉到脚下深处）。
            if (FootPlatformRules.ShouldDescend(ZInput.GetButton("Crouch"), onRealGround))
            {
                _descendOffset += _spec.DescendSpeed * Time.fixedDeltaTime;
            }

            // ⑤ 锚点解算（Core 单源；water 无水体回落 air、地面高过锚点则贴地——见 FootPlatformRules.ResolveAnchorY）。
            // 取的是「静水面」（WaterVolume 基准面，不含浪），不再用带浪的 GetLiquidLevel 返回值。
            float liquid = ResolveStaticWaterLevelY(pos + Vector3.up * 0.1f);
            float anchorY = FootPlatformRules.ResolveAnchorY(
                _spec.Mode, footY, liquid, groundY, _spec.Thickness, hasGround) - _descendOffset;
            if (!FootPlatformRules.IsWritableAnchor(anchorY)) return;

            // ⑥ G3 让位：地形顶面够到板顶 ⇒ 关碰撞体（玩家站地形）；否则开。
            float plateTop = anchorY + _spec.Thickness;
            bool yield = FootPlatformRules.ShouldYieldToTerrain(
                plateTop, hasGround ? groundY : plateTop - 1f, FootPlatformRules.TerrainYieldToleranceMeters);
            if (_collider != null && _collider.enabled != !yield) _collider.enabled = !yield;

            // ⑦ 水平跟随：MoveTowards 平滑（禁每帧瞬移，规格 R1）；落后超阈值才吸附（冲刺/瞬移/被击飞）。
            Vector3 cur = transform.position;
            float dx = pos.x - cur.x;
            float dz = pos.z - cur.z;
            float hDist = Mathf.Sqrt(dx * dx + dz * dz);
            float targetX;
            float targetZ;
            if (FootPlatformRules.ShouldSnapFollow(hDist))
            {
                targetX = pos.x;
                targetZ = pos.z;
            }
            else if (hDist > 1e-4f)
            {
                float t = Mathf.Min(1f, FootPlatformRules.FollowSpeedMetersPerSecond * Time.fixedDeltaTime / hDist);
                targetX = cur.x + dx * t;
                targetZ = cur.z + dz * t;
            }
            else
            {
                targetX = cur.x;
                targetZ = cur.z;
            }
            // 板底锚点 → 碰撞盒中心（Core 单源）：Cube 的 BoxCollider 以 transform 为中心，
            // 直接把板底 anchorY 写进 y 会让真实顶面低半个板厚（bug-footplatform 根因）。
            float centerY = FootPlatformRules.PlateCenterY(anchorY, _spec.Thickness);
            transform.position = new Vector3(targetX, centerY, targetZ);

            // ⑧ 视觉小环（每 0.5s 一圈，cfg 可关）。
            if (DouluoPlugin.CfgFootPlatformVfx != null && DouluoPlugin.CfgFootPlatformVfx.Value
                && Time.time >= _nextRingAt)
            {
                _nextRingAt = Time.time + FootPlatformRules.RingIntervalSeconds;
                DdNovaRing.Spawn(
                    // transform.position 现在是板中心（不是板底）：抬半个板厚 + 0.05，小环仍落在「板顶 + 0.05」原世界高度。
                    transform.position + Vector3.up * (_spec.Thickness * 0.5f + 0.05f),
                    new Color(0.45f, 0.85f, 0.95f, 0.9f),
                    FootPlatformRules.RingRadiusMeters,
                    FootPlatformRules.RingDurationSeconds);
            }
        }

        private void OnDestroy()
        {
            // 双重保险：宿主 Destroy 路径已摘表，这里保证「板被外部销毁」时注册表也不残留。
            FootPlatformRuntime.NotifyDestroyed(_ownerId, this);
        }

        /// <summary>
        /// 读该点的水面高度（静水面单源，bug-footplatform-water）：
        /// 命中 `WaterVolume` ⇒ `vol.transform.position.y + vol.m_surfaceOffset`（原版 `GetWaterSurface` 的基准面，不含波浪；
        /// 海面 = 30）；没命中（焦油 `LiquidSurface` 或无水体）⇒ 回落旧的 `Floating.GetLiquidLevel(point, 0f)`。
        /// 回落/有效性判据在 Core <see cref="FootPlatformRules.ResolveStaticWaterLevel"/>。
        /// <para>注意：`Floating.GetWaterLevel` 的**返回值**带全浪，这里只取它填出来的 `vol` 引用（传 null 进去 ⇒ 做点包含查询）。</para>
        /// </summary>
        internal static float ResolveStaticWaterLevelY(Vector3 point)
        {
            WaterVolume vol = null;
            Floating.GetWaterLevel(point, ref vol);
            if (vol != null)
            {
                return FootPlatformRules.ResolveStaticWaterLevel(
                    true, vol.transform.position.y, vol.m_surfaceOffset, FootPlatformRules.NoWaterLevel);
            }
            float liquid = Floating.GetLiquidLevel(point, 0f);
            return FootPlatformRules.ResolveStaticWaterLevel(false, 0f, 0f, liquid);
        }
    }
}
