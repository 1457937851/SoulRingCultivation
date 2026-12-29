using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace DouluoDalu
{
    /// <summary>
    /// 通用原语弹道组件（`projectile`）：支持 `linear` / `spread` / `pierce` / `splash` / `crescent`。
    /// 线段扫掠防穿模 + 实心障碍停止 + 统一进入 `SkillHitScope` 与 `CombatDamageApplier`。
    /// </summary>
    public sealed class DdPrimitiveProjectile : MonoBehaviour, IEntityOpTarget
    {
        private SkillExecutionContext _ctx;
        private Vector3 _dir;
        private float _speed;
        private float _maxDistance;
        private float _traveled;
        private float _hitRadius;
        private float _splashRadius;
        private bool _pierce;
        private bool _isSplash;
        private bool _isCrescent;
        /// <summary>
        /// 月牙起手世界 y（非月牙时不参与）：每帧定高推进的唯一基准。
        /// 取值点 = Configure 里「摆位已完成」那一刻的 transform.y（见 <see cref="CrescentFlightRules"/>）。
        /// </summary>
        private float _launchY;
        private Vector3 _casterChestOrigin;
        private bool _firstSweepPending;
        private Color _vfxColor;
        private Material _vfxMat;
        private float _expireAt;
        private float _nextTrailAt;
        private bool _done;
        // M8-14（§8.12 第 5 条「Projectile 无生产者」顺带接单）：账本登记句柄（预算计数消费 CountByOwner）。
        private int _handle;
        // ---- 07 弹道参数包（全缺省时以下字段全为「不参与」态） ----
        // 退役批 R3a：`gravity` / `homing` / `bounce` / 数值 `lifetime` 四键机制已删（不使用 pile，v4 0 行）。
        private bool _failBurst;
        private bool _burstDone;
        private Vector3 _velocity;
        /// <summary>
        /// W2b-7/B9：存续是否绑施法者引导窗口（生成瞬间快照 = lifetime=whileChanneling **且**那时确实有引导）。
        /// false（含「声明了但生成时无引导」的回落态）= 完全旧行为：只吃 _expireAt 数值 TTL。
        /// </summary>
        private bool _whileChanneling;
        /// <summary>
        /// 探针波 B（dd_fields）：`lifetime` 的**声明形态**快照（whileChanneling / seconds / default）。
        /// 只读诊断用：`whileChanneling` 声明但生成时无引导 ⇒ 本字段仍报 whileChanneling、绑定位报 0，
        /// 正好把「声明了却回落成数值 TTL」这一态显式化（零行为变更）。
        /// </summary>
        private string _probeLifetimeMode = "default";
        private readonly HashSet<int> _hitIds = new HashSet<int>();
        /// <summary>
        /// melee-empower-qi S2（S5a 恢复）：贴脸免判距离（米，spec §3.3.2 第一道 = **权威判据**）。
        /// 0（缺省）= 硬闸关闭 ⇒ 既有 21 条 projectile 基线与全部既有调用点**逐位不变**。
        /// 量的是「施法者脚底 vs 目标脚底」的水平距离，不是「出生点 vs 目标中心」（刀锋在身前 1m
        /// 不会把 1.5m 圈悄悄缩成 0.5m）。判据本体在 Core：<see cref="SkillQiGeometryRules.ShouldSkipByMinDistance"/>。
        /// </summary>
        private float _minDistance;
        /// <summary>
        /// melee-empower-qi S2（S5a 恢复）：命中时改用哪份计划执行（null = 走 <see cref="_ctx"/> 的 Plan = 既有口径）。
        /// launch_projectile 的弹体必须执行**子伤害计划**（只含单 Damage 块），否则重放载体计划会无限递归（spec §3.1.4）。
        /// </summary>
        private SkillPrimitivePlan _executePlan;

        // ---- 批 3 · P1-16：天降弹道落点跟踪（全缺省 = 旧行为：出生帧冻结落点）----
        /// <summary>跟踪目标（null = 不跟踪）；只有 `fall=1` 且施放时选区有主目标才注入。</summary>
        private Character _fallTarget;
        /// <summary>本发是否开启跟踪（目标死亡/超锁定半径/目标销毁后置 false = 冻结最后有效落点）。</summary>
        private bool _fallTracking;
        /// <summary>跟踪预算圆心 = 施放瞬间目标水平位置；与当前目标位置的位移 &gt; _fallLockRadius 即冻结。</summary>
        private Vector3 _fallLockOrigin;
        /// <summary>锁定半径（米；≤ 0 = 不限，取 targeting.range 的 0 哨兵语义）。</summary>
        private float _fallLockRadius;
        /// <summary>本发相对跟随落点的水平偏移（环形/线性错开）；单发为 0。</summary>
        private Vector3 _fallOffset;
        /// <summary>当前落点（含地面 y）；冻结后不再变化，也是每帧位移的基准。</summary>
        private Vector3 _fallLanding;

        /// <summary>
        /// 发一波投射物。
        /// <para>D22/F10：<paramref name="countOverride"/> &gt; 0 = 蓄力齐放一次放完的已蓄把数
        /// （上限已由 <see cref="SkillChargeReleaseRules.ResolveReleaseShots"/> 钳好；多弹仍走同一 12° 总弧散开）；
        /// 缺省 0 = 旧行为（吃投送 `count`，缺省 1）。</para>
        /// </summary>
        public static void SpawnVolley(SkillExecutionContext ctx, int countOverride = 0)
        {
            if (ctx == null || ctx.Caster == null) return;
            DeliveryPlan d = ctx.Plan.Delivery;
            // 退役批 R3a：`pattern` / `spread_deg` 机制已删；多射弹自动散开（总弧 12°）是保留面（D3）。
            int count = countOverride > 0 ? countOverride : (d.Count > 0 ? d.Count : 1);
            float spreadDeg = SkillVolleyLayoutRules.ResolveSpreadDeg(count);

            // 水平朝向：兜底那一步也必须拍平 —— ctx.Caster.transform.forward 在瞄准时带俯仰（跟着镜头压低），
            // 直接拿来当弹道方向会让「瞄准几乎竖直」的场合反手把弹道扎向地面。
            Vector3 fwd = ctx.Forward;
            fwd.y = 0f;
            if (fwd.sqrMagnitude < 1e-4f)
            {
                fwd = ctx.Caster.transform.forward;
                fwd.y = 0f;
            }
            if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
            fwd.Normalize();

            // 07 弹道参数包：从 delivery_params 原文二次解析（缺省 = 旧行为，逐字段等于 SkillProjectileExtras.Default）
            SkillProjectileExtras extras = SkillProjectileExtras.Parse(d.RawParams);
            WarnRejectedPrefab(extras);

            Vector3 chestOrigin = ctx.Caster.transform.position + Vector3.up * 1.15f;
            Vector3 spawnPos = chestOrigin + fwd * 0.65f;
            bool falling = extras.Fall;
            if (falling)
            {
                // G7 垂直下落：落点先向下吸附地面，再从落点正上方 spawn_height 米处砸下来
                Vector3 landing = SnapToGroundBelow(ctx.AimPoint, FallSnapLift, FallSnapDrop);
                spawnPos = landing + Vector3.up * extras.EffectiveSpawnHeight;
            }
            else if (extras.SpawnHeight > 0f)
            {
                // 只抬出生点（配 gravity 即抛物线）；朝向不动，旧直线弹道零影响
                spawnPos += Vector3.up * extras.SpawnHeight;
            }

            // 批 3 · P1-16：落下弹道的主目标（选区第一个敌人）与锁定半径（targeting.range；0 = 不限）。
            // 非落下 / 无目标 ⇒ null + 全程不跟踪（逐位旧行为：出生帧冻结落点）。
            Character fallTarget = falling ? SkillTargetProvider.PrimaryEnemyOf(ctx) : null;
            float fallLockRadius = fallTarget != null && ctx.Plan.Targeting != null ? ctx.Plan.Targeting.Range : 0f;

            Vector3 baseDir;
            if (falling)
            {
                baseDir = Vector3.down;
            }
            else if (ctx.Plan.Targeting.Kind == SkillTargeting.EnemyLine)
            {
                Vector3 aimDir = ctx.AimPoint - spawnPos;
                if (DouluoPlugin.IsTyping()
                    || UiModalStack.IsAnyOpen
                    || aimDir.sqrMagnitude < 0.04f
                    || aimDir.normalized.y < -0.10f
                    || Vector3.Dot(aimDir.normalized, fwd) < 0.35f)
                {
                    baseDir = fwd;
                }
                else
                {
                    baseDir = aimDir.normalized;
                }
            }
            else
            {
                baseDir = ctx.AimPoint - spawnPos;
                if (baseDir.sqrMagnitude < 0.04f) baseDir = fwd;
                baseDir.Normalize();
            }

            float[] angleOffsetsDeg;
            float[] ringDx;
            float[] ringDz;
            // 联机表现 C · Wave 2（批 B）：扇面散角与天降落点环偏移走 Core 单源（本地与远端同源，防两端漂移）
            SkillVolleyLayoutRules.Layout(count, spreadDeg, SkillVolleyLayoutRules.FallRingRadiusMeters, falling,
                out angleOffsetsDeg, out ringDx, out ringDz);
            int spawned = 0;
            for (int i = 0; i < count; i++)
            {
                Vector3 dir = Quaternion.AngleAxis(angleOffsetsDeg[i], Vector3.up) * baseDir;
                // 天降弹道绕垂直轴转角没意义：Layout 已按落点周围小圆环算出错开偏移（非天降 / 单发恒 0）
                Vector3 shotSpawn = spawnPos + new Vector3(ringDx[i], 0f, ringDz[i]);
                // 批 3 · P1-16：只有落下弹道 + 选区有主目标才开跟踪；多弹共用同一跟随落点，
                // 各自带着自身的环/线性偏移（fallOffset），所以错开不会被跟随“收成一团”。
                bool spawnedThis = SpawnSingle(ctx, chestOrigin, shotSpawn, dir, extras, null,
                    fallTarget, fallLockRadius, shotSpawn - spawnPos);
                if (spawnedThis) spawned++;
            }
            if (spawned == count)
            {
                // 联机表现 C · Wave 2（批 C）：整波一发事件包；有失败就不发（fail-closed，远端不出现本地没有的鬼影）
                float eventSpeed = SkillVolleyLayoutRules.ResolveSpeed(d);
                float eventMaxDist = SkillVolleyLayoutRules.ResolveMaxDist(d, ctx.Plan.Targeting, extras.Fall, extras.EffectiveSpawnHeight);
                int eventShape = d.Pierce
                    ? ProjectileVisualShape.LanceTip
                    : (d.SplashRadius > 0f ? ProjectileVisualShape.SphereBig : ProjectileVisualShape.Sphere);
                string eventPrefab = extras.HasPrefab
                    ? extras.Prefab
                    : (!string.IsNullOrEmpty(ctx.ProjectilePrefabOverride) ? ctx.ProjectilePrefabOverride : "");
                Color eventCol = SoulSkillFx.ResolvePresentationColor(ctx);
                RemoteCastFxRuntime.SendProjectileVolley(ctx.Caster, new SkillFxProjectileVolley
                {
                    SkillId = ctx.Plan.SkillId,
                    SpawnPos = new DdVec3(spawnPos.x, spawnPos.y, spawnPos.z),
                    Dir = new DdVec3(baseDir.x, baseDir.y, baseDir.z),
                    Up = new DdVec3(0f, 1f, 0f),
                    Count = count,
                    SpreadDeg = spreadDeg,
                    RingRadius = falling && count > 1 ? SkillVolleyLayoutRules.FallRingRadiusMeters : 0f,
                    Speed = eventSpeed,
                    MaxDist = eventMaxDist,
                    LifeSeconds = SkillVolleyLayoutRules.ResolveLifeSeconds(extras.WhileChanneling && SkillProjectiles.IsCharging, eventMaxDist, eventSpeed),
                    VisualShape = eventShape,
                    RollDeg = 0f,
                    SpinFlags = 0,
                    SecondRollDeg = 0f,
                    Prefab = eventPrefab,
                    WeaponPrefab = extras.WeaponPrefab,
                    WeaponScale = extras.WeaponScale,
                    VfxScale = SoulSkillFx.ResolvePresentationScale(ctx),
                    Rgb = SkillFxEventRules.PackRgb(eventCol.r, eventCol.g, eventCol.b),
                });
            }
        }

        /// <summary>
        /// melee-empower-qi S2：`launch_projectile` 的**发射入口**（唯一的第二调用方；与 SpawnVolley 共用
        /// SpawnSingle 造型链 / Configure / Update / OnHitCharacter，**禁第二份弹体实现**——spec §4.3）。
        /// <para><b>与 SpawnVolley 的四处差异</b>（全部由 launch 参数包与本方法的显式入参决定）：
        /// ① 出生点/朝向/up 由 Core <see cref="SkillQiGeometryRules"/> 算好传进来（不是胸口 + ctx.AimPoint 推出来）；
        /// ② 投送读**子计划**的 Delivery（speed/distance/radius/pierce），不是载体计划的 Instant 位；
        /// ③ 造型按 `pattern`（缺省按方向：H/V/D/U/R/X→月牙，T→枪尖），并在挂网格时施加基础旋转（绕本地 Y 90°，恒）+ 初始滚转；
        /// ④ `min_distance` 硬闸 + 第一帧扫掠起点前移（spec §3.3.2 两道）。</para>
        /// <para><b><paramref name="secondRollDeg"/>（X 交叉码专用）</b>：有效角度 ⇒ 在**同一 GameObject** 上再挂一片
        /// 同款月牙网格（该滚转角），**不新建第二个弹体、不加第二套命中**（命中/伤害/贯穿/去重仍只有本组件一套；
        /// spec §9-R2 12-05 晚修正）。缺省 <see cref="float.NaN"/> = 无第二片（其它方向的单发结构一字不动）。</para>
        /// 返回是否成功发射（失败已打说人话日志；宿主据它累加限流计数）。
        /// </summary>
        public static bool SpawnLaunched(
            SkillExecutionContext ctx,
            SkillPrimitivePlan childPlan,
            Vector3 origin,
            Vector3 forward,
            Vector3 up,
            SkillLaunchParams launch,
            float rollDeg,
            Vector3 firstSweepStart,
            string resolvedDirection = null,
            float secondRollDeg = float.NaN)
        {
            if (ctx == null || ctx.Caster == null || childPlan == null || childPlan.Delivery == null || launch == null) return false;
            try
            {
                DeliveryPlan d = childPlan.Delivery;
                // 造型：`pattern` 显式值强制覆写；缺省按方向（t ⇒ 枪尖 / 其余 ⇒ 月牙）
                bool lance = string.Equals(launch.Pattern, SkillLaunchParams.PatternLance, StringComparison.Ordinal);
                bool crescentForced = string.Equals(launch.Pattern, SkillLaunchParams.PatternCrescent, StringComparison.Ordinal);
                // 方向以**解析后**的码为准（null = 参数包原文）：`direction=auto` 在 S2 兜底 h、S3 接映射后可能落到 t，
                // 造型必须跟解析结果走，否则 auto→t 的直刺会错拿月牙网格（S3 陷阱预拆）。
                string direction = string.IsNullOrEmpty(resolvedDirection) ? launch.Direction : resolvedDirection;
                bool tip = string.Equals(direction, SkillLaunchParams.DirectionT, StringComparison.Ordinal);
                bool crescent = !lance && (crescentForced || !tip);

                var shot = new LaunchShot
                {
                    ChildPlan = childPlan,
                    Forward = forward.sqrMagnitude > 1e-6f ? forward.normalized : forward,
                    Up = up.sqrMagnitude > 1e-6f ? up.normalized : Vector3.up,
                    RollDeg = rollDeg,
                    SecondRollDeg = secondRollDeg,   // X 交叉码：同一弹体上的第二片（NaN = 无）
                    Crescent = crescent,
                    ApplyBaseSpin = crescent,   // 枪尖网格不需要站侧立（它本来就沿本地 Z 拉长）
                    MinDistance = launch.MinDistance,
                    Prefab = launch.Prefab        // 已过白名单归一；"" = 程序化造型（白名单外由宿主打一次人话日志）
                };

                // 弹体自身的扩展参数包从**子计划**的 delivery_params 原文解析：子计划只带 speed/distance/radius/pierce，
                // 故这里得到的是「全缺省」包（无重力/追踪/弹射/下落/存续键）= 水平直飞的剑气
                SkillProjectileExtras extras = SkillProjectileExtras.Parse(d.RawParams);
                bool spawned = SpawnSingle(ctx, firstSweepStart, origin, shot.Forward, extras, shot);
                if (spawned)
                {
                    // 联机表现 C · Wave 2（批 C）：launch 命中触发发射每发 1 包（时机与几何只有发送端知道）
                    float eventSpeed = SkillVolleyLayoutRules.ResolveSpeed(d);
                    float eventMaxDist = SkillVolleyLayoutRules.ResolveMaxDist(d, ctx.Plan.Targeting, extras.Fall, extras.EffectiveSpawnHeight);
                    int eventShape = shot.Crescent
                        ? (shot.HasSecondBlade ? ProjectileVisualShape.CrescentDouble : ProjectileVisualShape.Crescent)
                        : ProjectileVisualShape.LanceTip;
                    string eventPrefab = extras.HasPrefab
                        ? extras.Prefab
                        : (!string.IsNullOrEmpty(shot.Prefab) ? shot.Prefab : (ctx.ProjectilePrefabOverride ?? ""));
                    Color eventCol = SoulSkillFx.ResolvePresentationColor(ctx);
                    RemoteCastFxRuntime.SendProjectileVolley(ctx.Caster, new SkillFxProjectileVolley
                    {
                        SkillId = !string.IsNullOrEmpty(childPlan.SkillId) ? childPlan.SkillId : ctx.Plan.SkillId,
                        SpawnPos = new DdVec3(origin.x, origin.y, origin.z),
                        Dir = new DdVec3(shot.Forward.x, shot.Forward.y, shot.Forward.z),
                        Up = new DdVec3(shot.Up.x, shot.Up.y, shot.Up.z),
                        Count = 1,
                        SpreadDeg = 0f,
                        RingRadius = 0f,
                        Speed = eventSpeed,
                        MaxDist = eventMaxDist,
                        LifeSeconds = SkillVolleyLayoutRules.ResolveLifeSeconds(extras.WhileChanneling && SkillProjectiles.IsCharging, eventMaxDist, eventSpeed),
                        VisualShape = eventShape,
                        RollDeg = shot.RollDeg,
                        SpinFlags = (shot.ApplyBaseSpin ? 1 : 0) | (shot.HasSecondBlade ? 2 : 0),
                        SecondRollDeg = shot.HasSecondBlade ? shot.SecondRollDeg : 0f,
                        Prefab = eventPrefab,
                        WeaponPrefab = extras.WeaponPrefab,
                        WeaponScale = extras.WeaponScale,
                        VfxScale = SoulSkillFx.ResolvePresentationScale(ctx),
                        Rgb = SkillFxEventRules.PackRgb(eventCol.r, eventCol.g, eventCol.b),
                    });
                }
                return spawned;
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[LaunchQi] spawn failed: " + e.Message);
                }
                return false;
            }
        }

        /// <summary>
        /// launch_projectile 单发的几何/造型附加信息（null = 既有 SpawnVolley 口径，逐位不变）。
        /// </summary>
        private sealed class LaunchShot
        {
            public SkillPrimitivePlan ChildPlan;
            public Vector3 Forward;
            public Vector3 Up;
            public float RollDeg;
            /// <summary>第二片网格的绕飞行轴滚转角（度）；NaN = 无第二片（只有 X 交叉码给它值）。</summary>
            public float SecondRollDeg = float.NaN;
            public bool Crescent;
            public bool ApplyBaseSpin;
            public float MinDistance;
            public string Prefab = "";

            /// <summary>本发是否要在同一弹体上再挂一片月牙网格（X 交叉码：两片 ∓45°）。</summary>
            public bool HasSecondBlade { get { return !float.IsNaN(SecondRollDeg); } }
        }

        private static bool SpawnSingle(SkillExecutionContext ctx, Vector3 chestOrigin, Vector3 spawnPos, Vector3 dir, SkillProjectileExtras extras, LaunchShot shot = null,
            Character fallTarget = null, float fallLockRadius = 0f, Vector3 fallOffset = default(Vector3))
        {
            try
            {
                DeliveryPlan d = shot != null ? shot.ChildPlan.Delivery : ctx.Plan.Delivery;
                // 退役批 R3a：造型只剩 launch_projectile 载荷域（shot.Crescent）与溅射半径判据；S5a 恢复 launch 运行期。
                bool isCrescent = shot != null && shot.Crescent;
                bool isSplash = shot == null && d.SplashRadius > 0f;
                bool pierce = d.Pierce;

                Color col = SoulSkillFx.ResolvePresentationColor(ctx);
                float vfxScale = SoulSkillFx.ResolvePresentationScale(ctx);
                var go = new GameObject(isCrescent ? "dd_primitive_crescent" : "dd_primitive_proj");
                go.transform.position = spawnPos;
                // visual3 ③：月牙弹道单独压到腰部高度直线飞出（其它弹道保持原出生点 = 胸口）。
                // 口径与 SpawnCrescent 同一 Core 单源 MeleeFxRules.MeleeFxHeight；y 取施法者脚底 + 高度，
                // 不吃 chestOrigin 的 1.15m（否则月牙会从下巴飞出去，端内实测读作「飘在头顶」）。
                // S2：launch 出去的剑气**不**走这条（出生点已由 Core 几何定死：H/V/D/U/R/X 腰部、T 随手骨骼；
                //     而赋能语境下 ctx.Origin 是**被命中目标**的位置，拿它当脚底会把剑气瞬移到目标身上）。
                if (isCrescent && shot == null)
                {
                    spawnPos.y = CrescentFlightRules.LaunchHeightWorld(ctx.Origin.y);
                    go.transform.position = spawnPos;
                }
                Quaternion look = shot != null
                    ? Quaternion.LookRotation(shot.Forward, shot.Up)
                    : Quaternion.LookRotation(dir, Vector3.up);
                go.transform.rotation = look;

                // 07：白名单原版造型优先（只借模型：命中/伤害仍走本组件的自造弹道 = ADR-0005 正交原则）
                // 缩放只在根节点应用这一处（子节点继承根缩放；造型内部不再乘倍率，refine#2 P0）
                // m10 龙母演出对齐波：造型选取优先级 = CSV `prefab` → 机制档覆写（真身 S04 冰晶弹幕）→ 程序化回退
                string visualPrefab = "";
                string visualSource = VisualSourceProcedural;
                if (extras.HasPrefab)
                {
                    visualPrefab = extras.Prefab;
                    visualSource = VisualSourceCsv;
                }
                else if (shot != null && !string.IsNullOrEmpty(shot.Prefab))
                {
                    // melee-empower-qi S2：`launch_projectile` 自己的 `prefab` 键（已经过白名单归一）——
                    // 它同样是作者写的定义层键，所以造型来源计为 csv档；插在「投送域 prefab」之后、
                    // 「机制档覆写」之前（机制档是代码层的真身演出强制，不得被作者载荷键顶掉）。
                    visualPrefab = shot.Prefab;
                    visualSource = VisualSourceCsv;
                }
                else if (!string.IsNullOrEmpty(ctx.ProjectilePrefabOverride))
                {
                    visualPrefab = ctx.ProjectilePrefabOverride;
                    visualSource = VisualSourceMechanic;
                }

                // 联机表现 C · Wave 2（批 B）：造型整体抽单源 SkillProjectileVisualBuilder（本地 / 远端共用，防两份漂移）
                int shape;
                if (isCrescent) shape = shot.HasSecondBlade ? ProjectileVisualShape.CrescentDouble : ProjectileVisualShape.Crescent;
                else if (pierce || (shot != null && !shot.Crescent)) shape = ProjectileVisualShape.LanceTip;
                else shape = isSplash ? ProjectileVisualShape.SphereBig : ProjectileVisualShape.Sphere;
                var visualSpec = new ProjectileVisualSpec
                {
                    Color = col,
                    VfxScale = vfxScale,
                    Shape = shape,
                    Prefab = visualPrefab,
                    WeaponPrefab = extras.WeaponPrefab,
                    WeaponScale = extras.WeaponScale,
                    RollDeg = shot != null ? shot.RollDeg : 0f,
                    ApplyBaseSpin = shot != null && shot.ApplyBaseSpin,
                    HasSecondBlade = shot != null && shot.HasSecondBlade,
                    SecondRollDeg = shot != null && shot.HasSecondBlade ? shot.SecondRollDeg : 0f,
                    CasterSoulId = "",
                };
                Material mat;
                bool viaPrefab;
                bool viaWeapon;
                bool vanillaVisual = SkillProjectileVisualBuilder.BuildProjectileVisual(go, visualSpec, out mat, out viaPrefab, out viaWeapon);
                if (visualPrefab.Length > 0 && !viaPrefab)
                {
                    // 白名单外 / 本版本取不到：Attach 内部已打说人话警告，这里只把记账口径改回程序化回退
                    visualSource = VisualSourceProcedural;
                    visualPrefab = "";
                }
                // R4-b/C28：没选投射物造型时，`weapon_prefab` 可把原版**武器模型**当天降造型（武器陨石）
                if (!viaPrefab && viaWeapon)
                {
                    // weapon_prefab 也是 CSV 键：造型来源仍记 csv
                    visualSource = VisualSourceCsv;
                    visualPrefab = extras.WeaponPrefab;
                }
                LogVisualSourceOnce(visualSource, visualPrefab);

                // S2：基础旋转（绕本地 Y 90°）把月牙弧带站成侧立（含飞行轴）⇒ 1.4m 弦始终可见；
                // 再绕飞行轴（摆位后的本地 Z）给一个**静态**初始滚转角（V=0 / H=90 / D=−45 / U=+45）。
                // 组合顺序 = look * Rz(roll) * Ry(90)：先站侧立、再在弧带平面内滚转（＝绕飞行轴滚转），飞行全程不再旋转。
                // 原版克隆件（vanillaVisual）不加这两个旋转：它自带作者朝向，转了反而侧躺。
                if (shot != null && !vanillaVisual)
                {
                    Quaternion local = shot.ApplyBaseSpin
                        ? Quaternion.Euler(0f, 0f, shot.RollDeg) * Quaternion.Euler(0f, SkillQiGeometryRules.BaseSpinYDeg, 0f)
                        : Quaternion.Euler(0f, 0f, shot.RollDeg);
                    go.transform.rotation = look * local;
                }

                float speed = SkillVolleyLayoutRules.ResolveSpeed(d);
                float maxDist = SkillVolleyLayoutRules.ResolveMaxDist(d, ctx.Plan.Targeting, extras.Fall, extras.EffectiveSpawnHeight);
                float radiusMult = Mathf.Max(0.1f, ctx.RadiusMultiplier);
                // hit_radius=0 是「未设」哨兵：回退旧默认命中半径，绝不当 0 半径实算
                float hitRadius = (extras.HasHitRadiusOverride
                    ? extras.HitRadius
                    : (d.Radius > 0f ? d.Radius : (isCrescent ? 1.8f : 1.3f))) * radiusMult;
                float splashRadius = (d.SplashRadius > 0f ? d.SplashRadius : (d.Radius > 0f ? d.Radius : 3.0f)) * radiusMult;

                var comp = go.AddComponent<DdPrimitiveProjectile>();
                // G7：天降弹道不能从脑口起扫（脑口→落点上方会扫到一整条线上的目标），扫掠起点直接用出生点
                comp.Configure(ctx, extras.Fall ? spawnPos : chestOrigin, dir, speed, maxDist, hitRadius, splashRadius, pierce, isSplash, isCrescent, col, mat, extras,
                    shot != null ? shot.MinDistance : 0f);
                // 批 3 · P1-16：落下弹道且施放时有主目标 ⇒ 开跟踪（跟踪只动水平；竖直仍由地面吸附决定）。
                // 落点基准 = 出生点反推（含本发的环形/线性偏移），多弹因此共享同一跟随点但保持错开。
                if (extras.Fall && fallTarget != null)
                {
                    comp._fallTarget = fallTarget;
                    comp._fallTracking = true;
                    comp._fallLockOrigin = fallTarget.transform.position;
                    comp._fallLockRadius = fallLockRadius;
                    comp._fallOffset = fallOffset;
                    comp._fallLanding = spawnPos - Vector3.up * extras.EffectiveSpawnHeight;
                }
                // S2：弹体命中执行**子伤害计划**（null = 既有口径）——见 ExecuteHitPayloads 的换 Plan 处
                if (shot != null) comp._executePlan = shot.ChildPlan;
                return true;
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[PrimitiveProjectile] spawn failed: " + e.Message);
                }
                return false;
            }
        }

        private void Configure(
            SkillExecutionContext ctx,
            Vector3 chestOrigin,
            Vector3 dir,
            float speed,
            float maxDistance,
            float hitRadius,
            float splashRadius,
            bool pierce,
            bool isSplash,
            bool isCrescent,
            Color vfxColor,
            Material vfxMat,
            SkillProjectileExtras extras,
            float minDistance = 0f)
        {
            _ctx = ctx;
            _casterChestOrigin = chestOrigin;
            _firstSweepPending = true;
            // melee-empower-qi S2：贴脸免判距离（缺省 0 = 硬闸关闭 ⇒ 既有 21 条 projectile 逐位不变）
            _minDistance = minDistance > 0f && !float.IsNaN(minDistance) ? minDistance : 0f;
            // 月牙：方向在这里再兜一次底（强制水平），并把起手高度记下来供每帧定高推进用。
            // 双保险的理由：SpawnVolley 已拍平过一次，但 Configure 也可能被别的来路喂方向；
            // y 读的是**摆位后**的 transform（也就是 SpawnSingle 的 isCrescent 分支刚写入的起手高度）。
            if (isCrescent)
            {
                DdVec3 flatDir = CrescentFlightRules.Horizontalize(
                    new DdVec3(dir.x, dir.y, dir.z),
                    new DdVec3(ctx.Forward.x, ctx.Forward.y, ctx.Forward.z));
                _dir = new Vector3(flatDir.X, flatDir.Y, flatDir.Z);
            }
            else
            {
                _dir = dir.normalized;
            }
            _launchY = transform.position.y;
            _speed = speed;
            _maxDistance = Mathf.Max(1f, maxDistance);
            _hitRadius = Mathf.Max(0.4f, hitRadius);
            _splashRadius = Mathf.Max(0.5f, splashRadius);
            _pierce = pierce;
            _isSplash = isSplash;
            _isCrescent = isCrescent;
            _vfxColor = vfxColor;
            _vfxMat = vfxMat;

            SkillProjectileExtras e = extras ?? SkillProjectileExtras.Default;
            _failBurst = e.Fall;   // G7：下落弹道落地必炸（不管有没有写 splash_radius）
            _velocity = _dir * _speed;
            // W2b-7/B9：lifetime=whileChanneling → 存续绑引导窗口。生成瞬间没有活跃引导 ⇒ **回落**旧缺省
            // （射程/速度 + 0.35s）；绑定态另给 MaxLifetime 保守帽（防无限存续）。
            // 退役批 R3a：数值 lifetime 路径已删（0 = 自然到期）。
            _whileChanneling = e.WhileChanneling && SkillProjectiles.IsCharging;
            _probeLifetimeMode = e.WhileChanneling ? "whileChanneling" : "default";
            float lifeSeconds = SkillChannelLifetimeRules.BoundSeconds(
                _whileChanneling, 0f, (_maxDistance / _speed) + 0.35f);
            _expireAt = Time.time + lifeSeconds;

            // M8-14：Projectile 生产者补齐（账本登记，预算计数消费；操作掩码 None = 不支持引爆/收回/迁移）。
            // 安全阀口径：expireAt 已由上方生命周期给，账本淘汰不销毁对象（与召唤/域同族）。
            _handle = DdEntityHandleRuntime.Register(_ctx, DdEntityKind.Projectile, this, _expireAt, DdEntityOpMask.None);
        }

        // ---------------- 探针波 B（dd_fields）：只读出口（不参与任何判定） ----------------

        /// <summary>探针波 B：存续是否真绑施法者引导窗口（生成瞬间快照）。</summary>
        public bool ProbeChannelBound { get { return _whileChanneling; } }

        /// <summary>探针波 B：`lifetime` 声明形态（whileChanneling / seconds / default）。</summary>
        public string ProbeLifetimeMode { get { return _probeLifetimeMode; } }

        /// <summary>探针波 B：到期时刻（Time.time 口径）。</summary>
        public float ProbeExpireAt { get { return _expireAt; } }

        /// <summary>探针波 B：施法者是否本地玩家（owner=self/other 判据）。</summary>
        public bool ProbeOwnedByLocalPlayer
        {
            get { return _ctx != null && _ctx.Caster != null && _ctx.Caster == Player.m_localPlayer; }
        }

        /// <summary>探针波 B：产出本弹道的技能 id（无上下文 ⇒ 空串）。</summary>
        public string ProbeSkillId
        {
            get { return _ctx != null && _ctx.Plan != null ? _ctx.Plan.SkillId : ""; }
        }

        // ---------------- M8-14 IEntityOpTarget（掩码 None：判据先拒 NotSupported，三操作空实现） ----------------

        public DdEntityOpMask SupportedOps { get { return DdEntityOpMask.None; } }

        public bool IsAlive { get { return this != null && !_done; } }

        public DdVec3 Position
        {
            get
            {
                Vector3 p = transform.position;
                return new DdVec3(p.x, p.y, p.z);
            }
        }

        public void Detonate() { }

        public void Recall() { }

        public void Relocate(Vector3 dest) { }

        void Update()
        {
            if (_done || _ctx == null || _ctx.Caster == null || _ctx.Soul == null || Time.time > _expireAt || _traveled >= _maxDistance
                || SkillChannelLifetimeRules.ExpiredByChannel(_whileChanneling, SkillProjectiles.IsCharging))
            {
                // G7：天降弹道没走到地面（超时/超射程）也在当前位置炸开，不能白落地
                if (!_done && _failBurst && !_burstDone && _ctx != null && _ctx.Caster != null)
                {
                    _burstDone = true;
                    TriggerSplash(transform.position);
                }
                Destroy(gameObject);
                return;
            }

            // 批 3 · P1-16：落下弹道逐帧把落点跟到主目标（只动水平；y 由地面吸附单源决定）。
            // 放在位移解算之前：本帧的 x/z 位移与下一段扫掠起点用的是同一个新位置。
            if (_fallTracking) TrackFallLanding();

            // 退役批 R3a：重力/追踪积分分支已删 ⇒ 恒走旧直线步进（数值逐位一致）。
            Vector3 moveDir = _dir;
            float step = Mathf.Min(_speed * Time.deltaTime, _maxDistance - _traveled);
            Vector3 prevPos = transform.position;
            Vector3 sweepStart = _firstSweepPending ? _casterChestOrigin : prevPos;
            _firstSweepPending = false;
            Vector3 nextPos = prevPos + moveDir * step;
            // 月牙：每帧定高推进（Core 单源）——只改 X/Z，y 恒等于起手高度。
            // **禁**地形贴合 / **禁** SnapToGround：月牙是腰部平飞的弧带，任何一次 y 跟随都会当场
            // 退化成「贴地 / 从脚底飞出」（端内缺陷根因，见 CrescentFlightRules 头注释）。
            if (_isCrescent)
            {
                DdVec3 pinnedPos = CrescentFlightRules.Advance(
                    new DdVec3(prevPos.x, prevPos.y, prevPos.z),
                    new DdVec3(moveDir.x, moveDir.y, moveDir.z),
                    step,
                    _launchY);
                nextPos = new Vector3(pinnedPos.X, pinnedPos.Y, pinnedPos.Z);
            }

            // visual3 收尾（复闸 N-1）：月牙分支**不再绕飞行轴滚转**（旧 +720°/s 会把竖直新月转成一团白影）。
            // 其它弹道（球/枪尖/原版克隆件）本来就不滚，本处删除后全族「飞行不自旋」口径一致。
            if (Time.time >= _nextTrailAt)
            {
                _nextTrailAt = Time.time + 0.06f;
                SkillSystem.SpawnVfx("vfx_HitSparks", prevPos);
            }

            // 1) 线段扫掠检测敌方目标（含贴身起手段防近距漏判 + 防高速隧道穿透）
            var all = Character.GetAllCharacters();
            if (all != null)
            {
                var snapshot = new List<Character>(all);
                for (int i = 0; i < snapshot.Count; i++)
                {
                    Character c = snapshot[i];
                    if (!SkillTargetSnapshot.IsHostileEnemy(_ctx.Caster, c)) continue;
                    int cid = c.GetInstanceID();
                    if (_hitIds.Contains(cid)) continue;

                    // melee-empower-qi S2（spec §3.3.2 第一道）：**贴脸硬闸**——
                    // 放在「_hitIds 去重之后、距离判定之前」是有意的：被闸掉的目标**不进** _hitIds，
                    // 它跑出 min_distance 圈后仍可被后续帧正常命中（否则一次贴脸就把这个目标永久免疫）。
                    // 判据本体在 Core：水平 XZ、脚底对脚底、严格小于（d == min_distance 允许命中）。
                    // minDistance == 0 ⇒ 短路不进 Core（既有 21 条 projectile 零开销零漂移）。
                    if (_minDistance > 0f)
                    {
                        Vector3 casterPos = _ctx.Caster.transform.position;
                        Vector3 targetPos = c.transform.position;
                        if (SkillQiGeometryRules.ShouldSkipByMinDistance(
                                new DdVec3(casterPos.x, casterPos.y, casterPos.z),
                                new DdVec3(targetPos.x, targetPos.y, targetPos.z),
                                _minDistance))
                        {
                            continue;
                        }
                    }

                    Vector3 targetCenter = c.transform.position + Vector3.up * 1.1f;
                    Vector3 closest = ClosestPointOnSegment(sweepStart, nextPos, targetCenter);
                    if (Vector3.Distance(closest, targetCenter) > _hitRadius) continue;

                    _hitIds.Add(cid);
                    OnHitCharacter(c, closest);
                    if (!_pierce)
                    {
                        _done = true;
                        Destroy(gameObject);
                        return;
                    }
                }
            }

            // 2) 检测地形/实心墙体阻挡
            int wallMask = LayerMask.GetMask("terrain", "static_solid", "piece");
            if (wallMask != 0 && Physics.SphereCast(prevPos, 0.18f, moveDir, out RaycastHit wallHit, step, wallMask, QueryTriggerInteraction.Ignore))
            {
                if (_isSplash || _failBurst)
                {
                    _burstDone = true;
                    TriggerSplash(wallHit.point);
                }
                else
                {
                    // m14 S04 片 2：原版冰球撞地形/墙体也要孵化冰障（原版 onTerrain / onWearNTear 均开）。
                    // 放在“非溅射”分支：溅射弹（_isSplash/_failBurst）不是本片载体，不参与孵化。
                    TrySpawnIceBlocker(wallHit.point);
                }
                _done = true;
                Destroy(gameObject);
                return;
            }

            transform.position = nextPos;
            _traveled += step;
        }

        /// <summary>
        /// melee-empower-qi S2：命中执行载荷。
        /// <para>既有弹道（SpawnVolley 及其余全部调用点）：<see cref="_executePlan"/> 恒 null ⇒ 直接走 <c>_ctx.Plan</c>，
        /// 与改造前**逐位一致**（额外成本 = 一次 null 判断）。</para>
        /// <para>launch_projectile 的剑气：<see cref="_executePlan"/> = 子伤害计划（只含单 Damage 块）——
        /// 执行期把 <c>_ctx.Plan</c> 临时换成它、执行完立刻换回（try/finally）。
        /// 为什么不是造一个新 ctx：附伤链的同一条 ctx 还承载 Soul/Skill/Origin/ActualHits 等事实，
        /// 复制一份会让「真实命中受体」记录丢失（试放回显会少一块），临时换 Plan 不动其余任何字段。</para>
        /// </summary>
        private void ExecuteHitPayloads(IReadOnlyList<Character> targets, Vector3 center)
        {
            if (_executePlan == null)
            {
                SkillPayloadExecutor.ExecutePayloads(_ctx, targets, center, 1f);
                return;
            }
            SkillPrimitivePlan saved = _ctx.Plan;
            _ctx.Plan = _executePlan;
            try
            {
                SkillPayloadExecutor.ExecutePayloads(_ctx, targets, center, 1f);
            }
            finally
            {
                _ctx.Plan = saved;
            }
        }

        private void OnHitCharacter(Character target, Vector3 hitPos)
        {
            try
            {
                if (_isSplash || _failBurst)
                {
                    _burstDone = true;
                    TriggerSplash(target.transform.position);
                    if (_failBurst)
                    {
                        _done = true;
                        Destroy(gameObject);
                    }
                    return;
                }

                ExecuteHitPayloads(new Character[] { target }, target.transform.position);
                SkillSystem.SpawnVfx(_isCrescent ? "vfx_HitSparks" : "fx_crit", hitPos);
                if (_isCrescent)
                {
                    DdNovaRing.Spawn(target.transform.position, _vfxColor, 2.5f, 0.3f);
                    // 联机表现 C · Wave 2（批 E · P0）：月牙命中远端重建（vfx_HitSparks@hitPos + 环@target.pos）
                    RemoteCastFxRuntime.SendEventFx(_ctx != null ? _ctx.Caster : null, ProbeSkillId,
                        SkillFxEventFxKind.CrescentHit, hitPos, target.transform.position, 2.5f, 0.3f, _vfxColor, 0f);
                }
                else
                {
                    // 联机表现 C · Wave 2（批 E · P0）：普通弹体命中 fx_crit 远端重建
                    RemoteCastFxRuntime.SendPointFx(_ctx != null ? _ctx.Caster : null, ProbeSkillId,
                        SkillFxEventFxKind.FxCrit, hitPos);
                }
                // m14 S04 片 2：原版冰球命中敌人也孵化冰障（原版 onChars=1）。
                // 判据全在 Core（DragonIceBlockerRules.ShouldSpawnOnHit），非冰球弹道在这里是两次字符串比较即返回。
                TrySpawnIceBlocker(hitPos);
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[PrimitiveProjectile] hit failed: " + e.Message);
                }
            }
        }

        void OnDestroy()
        {
            // M8-14：账本反注销（幂等；对象销毁与账本登记同生命周期）
            if (_handle != 0) { DdEntityHandleRuntime.Unregister(_handle); _handle = 0; }
            // 原版造型是每发克隆的 MeshRenderer + Material，跟随弹道一起回收，不留材质泄漏
            Transform vanilla = transform.Find(SkillProjectileExtras.VanillaVisualHolderName);
            if (vanilla != null)
            {
                SkillProjectiles.DestroyClonedMaterials(vanilla.gameObject);
            }
            if (_vfxMat != null)
            {
                UnityEngine.Object.Destroy(_vfxMat);
                _vfxMat = null;
            }
        }

        /// <summary>
        /// m14 S04 片 2：命中点的冰障孵化尝试。判据/上限/寿命全在 Core 与 DragonIceBlockerRuntime，
        /// 本方法只把 ctx 里的三样事实（施法者 / 施法者武魂 / 机制层造型覆写）递过去。
        /// 非 S04 冰球弹道时 ShouldSpawnOnHit 在两次字符串比较后返回 false（零开销、零日志）。
        /// </summary>
        private void TrySpawnIceBlocker(Vector3 hitPoint)
        {
            if (_ctx == null) return;
            DragonIceBlockerRuntime.TrySpawnOnHit(_ctx.Caster, _ctx.Soul, _ctx.ProjectilePrefabOverride, hitPoint);
        }

        private void TriggerSplash(Vector3 center)
        {
            try
            {
                SkillTargetSelection sel = SkillTargetProvider.QuerySphereCharacters(_ctx.Caster, center, _splashRadius);
                ExecuteHitPayloads(sel.EnemyCharacters, center);
                SkillSystem.SpawnVfxScaled("vfx_HitSparks", center + Vector3.up * 1.0f, 1f,
                    _ctx.Plan != null ? _ctx.Plan.SkillId : null);
                DdNovaRing.Spawn(center, SkillProjectiles.ElementColor(_ctx.Element), _splashRadius, 0.35f);
                // 联机表现 C · Wave 2（批 E · P0）：溅射/落地爆裂远端重建（vfx_HitSparks@center+up + 环@center）
                RemoteCastFxRuntime.SendEventFx(_ctx != null ? _ctx.Caster : null, ProbeSkillId,
                    SkillFxEventFxKind.SplashRing, center, center + Vector3.up * 1.0f, _splashRadius, 0.35f,
                    SkillProjectiles.ElementColor(_ctx.Element), 0f);
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[PrimitiveProjectile] splash failed: " + e.Message);
                }
            }
        }

        // ---------------- 07 弹道参数包辅助（重力/追踪/落地/原版造型） ----------------

        /// <summary>落地吸附的向上抬升距离（米）。</summary>
        private const float FallSnapLift = 8f;
        /// <summary>落地吸附的最大下探距离（米）。</summary>
        private const float FallSnapDrop = 32f;
        /// <summary>`homing` 追踪目标搜索半径（米）。</summary>
        private const float HomingSearchRadius = SkillProjectileExtras.HomingSearchRadius;

        private static readonly HashSet<string> s_warnedPrefab = new HashSet<string>(StringComparer.Ordinal);

        // m10 龙母演出对齐波：造型来源标记（说人话日志口径的三档，与选取优先级一一对应）
        /// <summary>造型来源：CSV `prefab` / `weapon_prefab` 键指定。</summary>
        private const string VisualSourceCsv = "csv";
        /// <summary>造型来源：机制档覆写（<see cref="SkillExecutionContext.ProjectilePrefabOverride"/>，真身 S04 冰晶弹幕）。</summary>
        private const string VisualSourceMechanic = "mechanic";
        /// <summary>造型来源：程序化回退（未指定 / 白名单外 / 本版本取不到）。</summary>
        private const string VisualSourceProcedural = "procedural";

        private static readonly HashSet<string> s_loggedVisualSource = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>
        /// 造型来源说一次人话（m10）：同一「来源 + prefab」组合只吵一次（照 <see cref="SkillProjectiles"/> 里
        /// `s_missingVanillaPrefab` 的去重口径），否则扇形 7 连发会把日志刷成一片。
        /// 三审 S4 两条修正：① 程序化回退是常态路径（绝大多数行根本没有原版造型）→ 不记日志，
        /// 免得把真问题淹在噪音里；② 先判 <c>Log == null</c> 再占去重槽——原实现先 Add 后判 Log，
        /// 日志通道不可用那次就把槽白吃了，之后同一组合再也喊不出来。
        /// </summary>
        private static void LogVisualSourceOnce(string source, string prefab)
        {
            if (source == VisualSourceProcedural) return;
            if (DouluoPlugin.Log == null) return;
            string key = source + "|" + (prefab ?? "");
            if (!s_loggedVisualSource.Add(key)) return;
            string how = source == VisualSourceMechanic ? "机制档覆写" : "CSV prefab 键指定";
            string named = string.IsNullOrEmpty(prefab) ? "" : " prefab=" + prefab;
            DouluoPlugin.Log.LogInfo("[PrimitiveProjectile] 弹道造型 source=" + source + named + "（" + how + "）");
        }

        /// <summary>
        /// 批 3 · P1-16：天降弹道的逐帧落点跟踪（**本文件唯一 ShouldFollow 消费点**）。
        /// <para>· 目标死亡/销毁 / 超出锁定半径 ⇒ 置 _fallTracking=false（**冻结最后有效落点**，不追尸体）；</para>
        /// <para>· 存活且在半径内 ⇒ 新落点 = 目标当前水平位置 + 本发偏移，y 由 SnapToGroundBelow 在该水平位置重取；</para>
        /// <para>· 只把 transform 的 x/z 平移到新落点（y 不动 —— 降落仍由每帧向下位移 + 地面扫掠完成，防抖）；</para>
        /// <para>· 水平位移限速 = max(_speed, 8) m/s，防目标瞬移把弹体一把拽过去。</para>
        /// </summary>
        private void TrackFallLanding()
        {
            Character target = _fallTarget;
            if (target == null || target.IsDead())
            {
                _fallTracking = false;
                return;
            }

            Vector3 targetPos = target.transform.position;
            float dx = targetPos.x - _fallLockOrigin.x;
            float dz = targetPos.z - _fallLockOrigin.z;
            float moved = Mathf.Sqrt(dx * dx + dz * dz);
            if (!SkillFallLandingRules.ShouldFollow(true, true, moved, _fallLockRadius))
            {
                _fallTracking = false;
                return;
            }

            // 跟随落点 = 目标当前水平位置 + 本发偏移；y 在“新水平位置”上重取地面（只算一次向下射线，不做重力扫掠）。
            Vector3 want = new Vector3(targetPos.x + _fallOffset.x, _fallLanding.y, targetPos.z + _fallOffset.z);
            Vector3 grounded = SnapToGroundBelow(want, FallSnapLift, FallSnapDrop);
            DdVec3 resolved = SkillFallLandingRules.Resolve(
                new DdVec3(grounded.x, grounded.y, grounded.z),
                new DdVec3(want.x, targetPos.y, want.z),
                true);
            Vector3 next = new Vector3(resolved.X, resolved.Y, resolved.Z);
            Vector3 delta = new Vector3(next.x - _fallLanding.x, 0f, next.z - _fallLanding.z);
            float maxStep = Mathf.Max(_speed, 8f) * Time.deltaTime;
            if (delta.magnitude > maxStep) delta = delta.normalized * maxStep;
            _fallLanding = new Vector3(_fallLanding.x + delta.x, next.y, _fallLanding.z + delta.z);
            transform.position += delta;
        }

        /// <summary>落地吸附：向下射线找地面（与 BossMechanicRuntime.SnapToGround 同层掩码同口径）。</summary>
        private static Vector3 SnapToGroundBelow(Vector3 point, float lift, float drop)
        {
            int groundMask = LayerMask.GetMask("terrain", "static_solid", "piece", "Default");
            if (groundMask == 0) groundMask = ~0;
            if (Physics.Raycast(point + Vector3.up * lift, Vector3.down, out RaycastHit hit, lift + drop, groundMask, QueryTriggerInteraction.Ignore))
            {
                point.y = hit.point.y;
                return point;
            }
            if (ZoneSystem.instance != null && ZoneSystem.instance.GetGroundHeight(point, out float groundY))
            {
                point.y = groundY;
            }
            return point;
        }

        /// <summary>原版造型不在白名单时说一次人话（同一脏值只吵一次，不刷屏）。</summary>
        private static void WarnRejectedPrefab(SkillProjectileExtras extras)
        {
            if (extras == null) return;
            // 两个符号键（`prefab` / `weapon_prefab`）被拒同口径：各只叫一次，文案来自各自白名单目录
            WarnRejectedOnce(extras.HasRejectedPrefab, extras.PrefabRaw, SkillVanillaProjectileCatalog.ParamKey,
                SkillVanillaProjectileCatalog.RejectMessage);
            WarnRejectedOnce(extras.HasRejectedWeaponPrefab, extras.WeaponPrefabRaw, SkillVanillaWeaponCatalog.ParamKey,
                SkillVanillaWeaponCatalog.RejectMessage);
        }

        private static void WarnRejectedOnce(bool rejected, string raw, string key, Func<string, string> message)
        {
            if (!rejected) return;
            // 去重键带上键名：两个键的取值就算写法相同也各叫一次（不互相消音）
            if (!s_warnedPrefab.Add(key + "=" + raw)) return;
            if (DouluoPlugin.Log != null)
            {
                DouluoPlugin.Log.LogWarning("[PrimitiveProjectile] " + message(raw));
            }
        }

        /// <summary>`homing`：把当前速度方向按每秒转向速率向最近敌人转（超不出 _homing 度/秒）。</summary>
        private static Vector3 ClosestPointOnSegment(Vector3 a, Vector3 b, Vector3 p)
        {
            Vector3 ab = b - a;
            float lenSq = ab.sqrMagnitude;
            if (lenSq <= 1e-6f) return a;
            float t = Mathf.Clamp01(Vector3.Dot(p - a, ab) / lenSq);
            return a + ab * t;
        }
    }

    /// <summary>带跳间隔的连锁弹射组件（`chain_jump`：`interval &gt; 0` 时逐跳执行）。</summary>
    public sealed class DdPrimitiveChain : MonoBehaviour
    {
        private SkillExecutionContext _ctx;
        private int _maxHops;
        private float _jumpRadius;
        private float _interval;
        private int _currentHop;
        private float _nextHopAt;
        private Vector3 _lastPos;
        private Character _nextTarget;
        private readonly HashSet<int> _visited = new HashSet<int>();

        public static void Execute(SkillExecutionContext ctx)
        {
            if (ctx == null || ctx.Caster == null) return;
            DeliveryPlan d = ctx.Plan.Delivery;
            int maxHops = Mathf.Max(1, d.ChainCount);
            float jumpRadius = (d.Radius > 0f ? d.Radius : 8f) * Mathf.Max(0.1f, ctx.RadiusMultiplier);
            float interval = Mathf.Max(0f, d.Interval);

            Character first = PickFirstTarget(ctx, jumpRadius);
            if (first == null) return;

            if (interval <= 0.01f)
            {
                ExecuteAllImmediate(ctx, first, maxHops, jumpRadius);
                return;
            }

            var go = new GameObject("dd_primitive_chain");
            var comp = go.AddComponent<DdPrimitiveChain>();
            comp.Init(ctx, first, maxHops, jumpRadius, interval);
        }

        private static Character PickFirstTarget(SkillExecutionContext ctx, float fallbackRadius)
        {
            if (ctx.Selection != null && ctx.Selection.EnemyCharacters.Count > 0)
            {
                return ctx.Selection.EnemyCharacters[0];
            }
            SkillTargetSelection near = SkillTargetProvider.QuerySphereCharacters(ctx.Caster, ctx.Origin, fallbackRadius);
            Character best = null;
            float bestDist = float.MaxValue;
            for (int i = 0; i < near.EnemyCharacters.Count; i++)
            {
                Character c = near.EnemyCharacters[i];
                float d = Vector3.Distance(c.transform.position, ctx.Origin);
                if (d < bestDist)
                {
                    bestDist = d;
                    best = c;
                }
            }
            return best;
        }

        private static Character PickNextTarget(Player caster, Vector3 fromPos, float radius, HashSet<int> visited)
        {
            SkillTargetSelection near = SkillTargetProvider.QuerySphereCharacters(caster, fromPos, radius);
            Character best = null;
            float bestDist = float.MaxValue;
            for (int i = 0; i < near.EnemyCharacters.Count; i++)
            {
                Character c = near.EnemyCharacters[i];
                int id = c.GetInstanceID();
                if (visited.Contains(id)) continue;
                float d = Vector3.Distance(c.transform.position, fromPos);
                if (d < bestDist)
                {
                    bestDist = d;
                    best = c;
                }
            }
            return best;
        }

        /// <summary>
        /// 链跳视觉单源（本地播放 + 远端广播同一处）：立即跳与逐跳两处共用，禁写两份。
        /// 发送只在本地两件视觉之后（失败路径/早退分支不发；单机由 <see cref="RemoteCastFxRuntime.CanSend"/> 拦下）。
        /// </summary>
        private static void PlayChainHopVisual(SkillExecutionContext ctx, Vector3 fromPos, Vector3 toPos, Color color)
        {
            SkillSystem.SpawnVfx("fx_chainlightning_spread", fromPos);
            SoulSkillFx.SpawnChainArc(fromPos, toPos, color, 0.35f);
            RemoteCastFxRuntime.SendChainHop(ctx != null ? ctx.Caster : null,
                ctx != null && ctx.Plan != null ? ctx.Plan.SkillId : "", fromPos, toPos, 0.35f, color);
        }

        private static void ExecuteAllImmediate(SkillExecutionContext ctx, Character first, int maxHops, float jumpRadius)
        {
            var visited = new HashSet<int>();
            Vector3 lastPos = ctx.Origin + Vector3.up * 1.2f;
            Color col = SoulSkillFx.ResolvePresentationColor(ctx);
            Character current = first;

            for (int hop = 0; hop < maxHops && current != null; hop++)
            {
                visited.Add(current.GetInstanceID());
                float scale = SkillDamageScaling.ChainHopScale(hop);
                SkillPayloadExecutor.ExecutePayloads(ctx, new Character[] { current }, current.transform.position, scale);
                Vector3 nextPos = current.transform.position + Vector3.up * 1.2f;
                PlayChainHopVisual(ctx, lastPos, nextPos, col);
                lastPos = nextPos;
                current = PickNextTarget(ctx.Caster, current.transform.position, jumpRadius, visited);
            }
        }

        private void Init(SkillExecutionContext ctx, Character first, int maxHops, float jumpRadius, float interval)
        {
            _ctx = ctx;
            _maxHops = maxHops;
            _jumpRadius = jumpRadius;
            _interval = interval;
            _lastPos = ctx.Origin + Vector3.up * 1.2f;
            _nextTarget = first;
            FireHop();
        }

        void Update()
        {
            if (_ctx == null || _ctx.Caster == null || _ctx.Soul == null || _currentHop >= _maxHops)
            {
                Destroy(gameObject);
                return;
            }
            if (Time.time < _nextHopAt) return;
            FireHop();
        }

        private void FireHop()
        {
            if (_nextTarget == null || _nextTarget.IsDead())
            {
                Destroy(gameObject);
                return;
            }

            try
            {
                _visited.Add(_nextTarget.GetInstanceID());
                float scale = SkillDamageScaling.ChainHopScale(_currentHop);
                SkillPayloadExecutor.ExecutePayloads(_ctx, new Character[] { _nextTarget }, _nextTarget.transform.position, scale);
                Vector3 targetPos = _nextTarget.transform.position + Vector3.up * 1.2f;
                PlayChainHopVisual(_ctx, _lastPos, targetPos, SoulSkillFx.ResolvePresentationColor(_ctx));
                _lastPos = targetPos;
                _currentHop++;

                if (_currentHop >= _maxHops)
                {
                    Destroy(gameObject);
                    return;
                }

                _nextTarget = PickNextTarget(_ctx.Caster, _nextTarget.transform.position, _jumpRadius, _visited);
                if (_nextTarget == null)
                {
                    Destroy(gameObject);
                    return;
                }
                _nextHopAt = Time.time + _interval;
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[PrimitiveChain] hop failed: " + e.Message);
                }
                Destroy(gameObject);
            }
        }
    }

    /// <summary>持续伤害负载组件（`dot` / `apply_debuff:stat=dot`）。</summary>
    public sealed class DdPrimitiveDot : MonoBehaviour
    {
        private sealed class DotEntry
        {
            public string SourceKey;
            public Player Attacker;
            public SkillDamageResult TickDamage;
            public string ExtraElement;
            public float Interval;
            public float NextTickAt;
            public float ExpireAt;
        }

        private Character _target;
        private readonly List<DotEntry> _entries = new List<DotEntry>();

        public static void Apply(
            Character target,
            Player attacker,
            string sourceKey,
            SkillDamageResult tickDamage,
            float duration,
            float interval,
            string extraElement)
        {
            if (target == null || target.IsDead() || duration <= 0f) return;
            try
            {
                var comp = target.gameObject.GetComponent<DdPrimitiveDot>();
                if (comp == null) comp = target.gameObject.AddComponent<DdPrimitiveDot>();
                comp._target = target;
                comp.AddOrRefresh(sourceKey ?? "dot", attacker, tickDamage, duration, Mathf.Max(0.2f, interval), extraElement);
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[PrimitiveDot] apply failed: " + e.Message);
                }
            }
        }

        private void AddOrRefresh(
            string sourceKey,
            Player attacker,
            SkillDamageResult tickDamage,
            float duration,
            float interval,
            string extraElement)
        {
            float now = Time.time;
            for (int i = 0; i < _entries.Count; i++)
            {
                DotEntry e = _entries[i];
                if (string.Equals(e.SourceKey, sourceKey, StringComparison.Ordinal))
                {
                    e.Attacker = attacker;
                    e.TickDamage = tickDamage;
                    e.Interval = interval;
                    e.ExtraElement = extraElement;
                    e.ExpireAt = Mathf.Max(e.ExpireAt, now + duration);
                    return;
                }
            }
            _entries.Add(new DotEntry
            {
                SourceKey = sourceKey,
                Attacker = attacker,
                TickDamage = tickDamage,
                ExtraElement = extraElement,
                Interval = interval,
                NextTickAt = now + interval,
                ExpireAt = now + duration
            });
        }

        void Update()
        {
            if (_target == null) _target = GetComponent<Character>();
            if (_target == null || _target.IsDead() || _entries.Count == 0)
            {
                Destroy(this);
                return;
            }

            float now = Time.time;
            for (int i = _entries.Count - 1; i >= 0; i--)
            {
                DotEntry e = _entries[i];
                if (now < e.NextTickAt)
                {
                    if (now >= e.ExpireAt) _entries.RemoveAt(i);
                    continue;
                }

                e.NextTickAt = now + e.Interval;
                DealDotTick(e);

                if (now >= e.ExpireAt || _target == null || _target.IsDead())
                {
                    _entries.RemoveAt(i);
                }
            }

            if (_entries.Count == 0)
            {
                Destroy(this);
            }
        }

        private void DealDotTick(DotEntry e)
        {
            if (_target == null || _target.IsDead()) return;
            try
            {
                using (SkillHitScope.Enter())
                {
                    var hit = new HitData();
                    CombatDamageApplier.WriteDamage(hit, e.TickDamage);
                    hit.m_point = _target.transform.position + Vector3.up * 1.1f;
                    hit.m_dir = Vector3.up;
                    hit.m_hitType = HitData.HitType.PlayerHit;
                    hit.m_skill = Skills.SkillType.ElementalMagic;
                    if (e.Attacker != null) hit.SetAttacker(e.Attacker);
                    _target.Damage(hit);
                    SkillPayloadExecutor.ApplyElementalStatuses(_target, e.TickDamage.ElementType, e.ExtraElement);
                }
            }
            catch (Exception ex)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[PrimitiveDot] tick failed: " + ex.Message);
                }
            }
        }
    }

    /// <summary>
    /// 持续域 / 踩踏陷阱组件（`persistent_zone`）：
    /// 支持常规 `tick_interval` 周期域与 `trigger_on_enter=1` 潜伏踩踏陷阱模式。
    /// </summary>
    public sealed class DdPersistentZone : MonoBehaviour, IEntityOpTarget
    {
        private SkillExecutionContext _ctx;
        private float _radius;
        private float _tickInterval;
        private bool _triggerOnEnter;
        private bool _allyZone;
        /// <summary>
        /// 区域跟随恢复批（zone-follow，2026-12-20 尘拍板）：本域是否每帧贴施法者位置（含 Y，无平滑插值）。
        /// 运行期兜底：烟幕遮蔽域（payload 带 dd_smoke_conceal）在 Init 里强制 false（禁跟随，§4.5）。
        /// </summary>
        private bool _followCaster;
        /// <summary>
        /// W2b-7/B9：本域存续是否绑施法者引导窗口（生成瞬间快照 = lifetime=whileChanneling **且**那时确实有引导）。
        /// false = 完全旧行为（只吃 _expireAt = now + duration）。
        /// </summary>
        private bool _whileChanneling;
        /// <summary>
        /// 片 4c-1（B8）：持续域每秒扣除**上限的百分比**（三条通路互不覆盖，0 = 不扣）。
        /// 结算数学单源 <see cref="SkillZoneDrainRules.PerSecond"/>，付费能力判据单源
        /// <see cref="SkillZoneDrainRules.CanAfford"/>（hp 维必须留 <see cref="SkillCostRules.MinHpRemain"/>）。
        /// </summary>
        private float _drainSpiritPct;
        private float _drainHpPct;
        private float _drainStaminaPct;
        /// <summary>片 4c-1（A8）：关域载荷（`timing=on_end`）是否已结算过（防 Destroy 重入时双结算）。</summary>
        private bool _endPayloadsSettled;
        private Color _vfxColor;
        private int _remainingTriggers;
        private float _armAt;
        private float _nextTickAt;
        private float _nextDrainAt;
        private float _expireAt;
        /// <summary>G36（13 单范围 6）：本实体在实体句柄账本里的句柄（0 = 未登记）。</summary>
        private int _handle;
        /// <summary>
        /// 伤害范围可视化波次 G2：常驻真实半径边界（宿主子节点）。null = 本域没画（cfg 关 / 生成失败），
        /// 挂起联动与销毁都按 null 安全跳过。半径真源是上面的 `_radius` 字段（图省事别在视觉处再算一遍）。
        /// </summary>
        private DdZoneBoundaryVfx _boundary;
        /// <summary>
        /// D14（外圈改魂环年份色）：边界环专用颜色。year&gt;0 ⇒ ZoneCircleRules.TryOuterRingColor（单源
        /// MonsterYearColorRules.RingBodyRgb，万年档 Q6 提亮下限）+ 沿用 _vfxColor.a；year&lt;=0 ⇒ 回退 _vfxColor。
        /// `_vfxColor` 本身语义不动（脉冲环 / 天降件继续吃它）。
        /// </summary>
        private Color _boundaryColor;
        /// <summary>
        /// Slice 11：陷阱引爆冲击波色（元素色单源 `SkillProjectiles.ElementColor(zoneElement)`；
        /// 元素为空时回退魂环年份色 `_boundaryColor`，不用表现色 `_vfxColor`）。
        /// </summary>
        private Color _shockColor;
        /// <summary>
        /// 旋转法阵组件（Slice 3）：与边界同挂在 `ZoneBoundaryVisible()` 开关下、宿主子节点；
        /// null = 未生成（开关关 / 类型未知），挂起联动与淡出都按 null 安全跳过。
        /// </summary>
        private ZoneCircleVfx _circle;
        /// <summary>
        /// 旋转法阵飘落粒子（Slice 4a）：只给「领域」（!_triggerOnEnter），挂宿主子节点；
        /// 独立 cfg 开关（ZoneCircleParticlesVisible，每人自选默认开）；null = 未生成（开关关 / 陷阱）。
        /// </summary>
        private ZoneCircleParticles _particles;
        /// <summary>P2-7：周期天降件（宿主子节点）。null = 本域不是天降四预设之一（无天降演出）。</summary>
        private DdSkyfallVfx _skyfall;
        /// <summary>P2-1：本域在烟幕本地域表里的句柄（0 = 未登记/不是烟幕域）。</summary>
        private int _smokeHandle;

        /// <summary>
        /// 片 4c-3（A-new-2 方案 a）：本域是否进了域活性账本，以及它在账本里的实体身份令牌。
        /// 只有 `delivery_params` 带 `toggle_origin=1` 的开关技迁移行才为真（44 行里的 35 条 Spawn 行）。
        /// </summary>
        private bool _zoneLedgerEntered;
        private int _zoneToken;

        /// <summary>
        /// 开关结束原因（尘 2026-12-21 拍板 A）：只有手动关 / 自然到期 / 资源耗尽写完整 CD；
        /// 默认 None = 不写（死亡 / 换魂 / 定义卸载 / 出世界 / 场景卸载）。由各结束点在销毁前写入，
        /// 判定与写 CD 单源 = <see cref="SkillToggleRules.ShouldStartCooldownOnExit"/> /
        /// <see cref="SkillSystem.ApplyToggleEndCooldown"/>。
        /// </summary>
        private SkillToggleExitReason _toggleExitReason = SkillToggleExitReason.None;

        /// <summary>
        /// 小机制片 A（缺口 G14）：本机存活域实例表。存在的唯一目的是回应「开关关闭 ⇒ 该技的域整体解散」——
        /// 原版域只认自己那条 `duration` 的到期，不知道开关已退（详见 `DdEntityLifecycleRules.ShouldRecallOnToggleOff`）。
        /// 入表 = `Init` 末尾，出表 = `OnDestroy`（域被任何路径销毁时都自然出表，不另写一份清账）。
        /// 零 ZDO / 零 RPC：只服务本机开关态。
        /// </summary>
        private static readonly List<DdPersistentZone> s_live = new List<DdPersistentZone>(16);

        /// <summary>
        /// 解散「该施法者名下、本技能」的全部存活域（开关关闭路径唯一调用点：`SkillSystem.RemoveToggleOwnedState`）。
        /// 判据单源 = <see cref="DdEntityLifecycleRules.ShouldRecallOnToggleOff"/>（施法者 instance id + 技能 id 双匹配）；
        /// 销毁走 Unity 的 `Destroy` ⇒ `OnDestroy` 反注销领域表 / 实体账本 / 烟幕登记（复用既有销毁路径，不另写清账）。
        /// 返回被解散的域个数（0 = 本技没有存活域，幂等）。
        /// </summary>
        public static int RecallOwnedBy(Player caster, string skillId)
        {
            if (caster == null || string.IsNullOrEmpty(skillId)) return 0;
            int casterId = caster.GetInstanceID();
            int destroyed = 0;
            for (int i = s_live.Count - 1; i >= 0; i--)
            {
                DdPersistentZone zone = s_live[i];
                if (zone == null)
                {
                    s_live.RemoveAt(i);
                    continue;
                }
                if (!DdEntityLifecycleRules.ShouldRecallOnToggleOff(
                        zone.CasterInstanceId, zone.ProbeSkillId, casterId, skillId)) continue;
                // 先出表再销毁：Unity 的 Destroy 是延迟到帧末执行，同帧重复调用不得把同一个域算两次
                //（OnDestroy 的 Remove 对已不在表内的元素是安全空操作）。
                s_live.RemoveAt(i);
                destroyed++;
                // Slice 3（审察 A3 / Q2）：静态解散路径也必须走统一离场出口（先淡出再 Destroy），
                // 不再裸 Destroy(zone.gameObject)；内部仍走既有 Destroy(gameObject) ⇒ OnDestroy 反注销照旧。
                zone.BeginFadeAndDestroy();
            }
            return destroyed;
        }

        /// <summary>产出本域的施法者 instance id（无上下文 ⇒ 0；只读出口，供解散判据用）。</summary>
        public int CasterInstanceId
        {
            get { return _ctx != null && _ctx.Caster != null ? _ctx.Caster.GetInstanceID() : 0; }
        }

        public static void Spawn(SkillExecutionContext ctx)
        {
            if (ctx == null || ctx.Caster == null) return;
            DeliveryPlan d = ctx.Plan.Delivery;
            TargetingPlan t = ctx.Plan.Targeting;

            Vector3 center = ctx.Origin;
            // 区域跟随恢复批（zone-follow §5.2）：计划层已把「远程选点 + follow」归一为 false（TryBuildDelivery），
            // 此处 `!d.FollowCaster &&` 仅作防御 ⇒ 目标=远程选点恒用 AimPoint + 贴地；跟随域走 ctx.Origin（施法者处）。
            if (!d.FollowCaster && t.Kind == SkillTargeting.EnemyCirclePoint)
            {
                center = ctx.AimPoint;
                if (Physics.Raycast(center + Vector3.up * 3f, Vector3.down, out RaycastHit gh, 15f,
                        LayerMask.GetMask("terrain", "static_solid", "piece", "Default"), QueryTriggerInteraction.Ignore))
                {
                    center.y = gh.point.y + 0.05f;
                }
            }

            float baseRadius = d.Radius > 0f ? d.Radius : (t.Radius > 0f ? t.Radius : 5f);
            float radius = baseRadius * Mathf.Max(0.1f, ctx.RadiusMultiplier);
            // 片 4c-1（A7/B15）：`duration=0` ⇒ **无限存续**（18 条 toggle 迁移域保活；v3 里靠 SkillToggleRuntime
            // 绑开关窗，v4 无 toggle 层 ⇒ 由域自己永生，到期只剩手动关 / RecallOwnedBy / owner 死亡 / 退世界四条通道）。
            // 只放行**严格 0**：负值/脏值仍吃 0.5s 地板（旧防护不动），故 0 是唯一「哨兵输入」。
            float duration = d.Duration == 0f ? 0f : Mathf.Max(0.5f, d.Duration);
            float tickInterval = SkillZoneTimingRules.ResolveTickInterval(d.TickInterval);
            // W2b-7/B9：`lifetime=whileChanneling` → 本域存续绑引导窗口（生成瞬间无引导 ⇒ 回落 duration 旧口径，不永生）。
            // 只认枚举 token：数值 lifetime 仍归 projectile 专属口径（zone 的时长键一直是 duration；双写优先级见工单报告登记）。
            bool whileChanneling = SkillProjectileExtras.DeclaresWhileChannelingLifetime(d.RawParams)
                                   && SkillProjectiles.IsCharging;

            var go = new GameObject(d.TriggerOnEnter ? "dd_primitive_trap" : "dd_primitive_zone");
            go.transform.position = center;
            var zone = go.AddComponent<DdPersistentZone>();
            zone.Init(
                ctx,
                radius,
                duration,
                tickInterval,
                d.TriggerOnEnter,
                Mathf.Max(0f, d.Delay),
                d.Charges > 0 ? d.Charges : 1,
                whileChanneling,
                d.DrainSpiritPct,
                d.DrainHpPct,
                d.DrainStaminaPct,
                d.FollowCaster);

            // 片 4c-1（Q11/A8）：施放时结算 on_cast 块一次。
            // 陷阱不走这里（B-new-4：on_cast 块仍由 FireTrap 触发时结算，:1753 唯一结算路径锁不动）。
            zone.SettleCastPayloads();
        }

        /// <summary>
        /// 片 4c-1（Q11/A8/B-new-4）：`timing=on_cast` 块在施放时结算一次。
        /// <para>目标面 = 本次施放的 <see cref="SkillExecutionContext.Selection"/>（与 v3 瞬发投送同一份选敌结果），
        /// 不是域心球查 —— 这 41 条迁移行原文都是 `instant` 投送，它们要保的就是「施放那一刻对选中目标结算一次」。</para>
        /// <para>陷阱不用（<c>_triggerOnEnter</c> 直接返回）：它的 on_cast 块仍由 FireTrap 在触发时结算。</para>
        /// </summary>
        private void SettleCastPayloads()
        {
            if (_triggerOnEnter) return;
            if (_ctx == null || _ctx.Plan == null || _ctx.Caster == null) return;
            if (!SkillZoneTimingRules.HasAnyPayloadFor(_ctx.Plan.Payloads, SkillPayloadTimingPhase.OnCast)) return;
            IReadOnlyList<Character> targets = _ctx.Selection != null ? _ctx.Selection.Characters : null;
            SkillPayloadExecutor.ExecutePayloads(_ctx, targets, transform.position, 1f,
                timing: SkillPayloadTimingPhase.OnCast);
        }

        // ---------------- 探针波 B（dd_fields）：只读出口（不参与任何判定） ----------------

        /// <summary>探针波 B：存续是否真绑施法者引导窗口（生成瞬间快照）。</summary>
        public bool ProbeChannelBound { get { return _whileChanneling; } }

        /// <summary>探针波 B：到期时刻（Time.time 口径）。</summary>
        public float ProbeExpireAt { get { return _expireAt; } }

        /// <summary>探针波 B：进域即触发（陷阱）还是常驻域。</summary>
        public bool ProbeIsTrap { get { return _triggerOnEnter; } }

        /// <summary>探针波 B：真实作用半径。</summary>
        public float ProbeRadius { get { return _radius; } }

        /// <summary>区域跟随恢复批（zone-follow）：本域是否每帧跟随施法者（dd_fields 的 follow= 列）。</summary>
        public bool ProbeFollowCaster { get { return _followCaster; } }

        /// <summary>探针波 B：施法者是否本地玩家（owner=self/other 判据）。</summary>
        public bool ProbeOwnedByLocalPlayer
        {
            get { return _ctx != null && _ctx.Caster != null && _ctx.Caster == Player.m_localPlayer; }
        }

        /// <summary>探针波 B：产出本域的技能 id（无上下文 ⇒ 空串）。</summary>
        public string ProbeSkillId
        {
            get { return _ctx != null && _ctx.Plan != null ? _ctx.Plan.SkillId : ""; }
        }

        private void Init(
            SkillExecutionContext ctx,
            float radius,
            float duration,
            float tickInterval,
            bool triggerOnEnter,
            float delay,
            int trapCharges,
            bool whileChanneling,
            float drainSpiritPct = 0f,
            float drainHpPct = 0f,
            float drainStaminaPct = 0f,
            bool followCaster = false)
        {
            _ctx = ctx;
            // 区域跟随恢复批（zone-follow §4.5）：烟幕遮蔽域禁跟随的运行期兜底（绕过 lint 的旧库/手改档也绝不跟随）。
            _followCaster = followCaster && !HasSmokeConcealPayload();
            if (followCaster && !_followCaster)
            {
                DouluoPlugin.Log.LogWarning("[ZoneFollow] 烟幕域禁止跟随（smoke_zone_follow_forbidden）；已忽略 follow_caster=1");
            }
            _radius = radius;
            _tickInterval = tickInterval;
            _triggerOnEnter = triggerOnEnter;
            _allyZone = ctx.Plan.Targeting.Kind == SkillTargeting.AlliesRadius;
            _drainSpiritPct = SkillZoneDrainRules.SanitizePct(drainSpiritPct);
            _drainHpPct = SkillZoneDrainRules.SanitizePct(drainHpPct);
            _drainStaminaPct = SkillZoneDrainRules.SanitizePct(drainStaminaPct);
            _whileChanneling = whileChanneling;
            _vfxColor = SoulSkillFx.ResolvePresentationColor(ctx);
            // D14：外圈真实边界改用释放该技能的魂环年份色（六档单源 MonsterYearColorRules.RingBodyRgb；
            // 万年档按 Q6 提亮下限）；year<=0（未关联魂环 / 受击投送 Skill 可空）回退表现色 _vfxColor。
            _boundaryColor = _vfxColor;
            int ringYear = SkillSystem.EffectiveRingYear(ctx.Soul, ctx.Skill);
            if (ringYear > 0 && ZoneCircleRules.TryOuterRingColor(ringYear, out float ringR, out float ringG, out float ringB))
            {
                _boundaryColor = new Color(ringR, ringG, ringB, _vfxColor.a);
            }
            // Slice 4c：元素单源（法阵徽章 + 远端扩展载荷共用）——ctx.Element（已含抽签）优先，
            // 空值用 SoulSkillFx.InferElementFromPlan 单一推断入口（禁第三份推断）。
            string zoneElement = !string.IsNullOrEmpty(ctx.Element) ? ctx.Element : SoulSkillFx.InferElementFromPlan(ctx.Plan);
            // Slice 11：冲击波色 = 元素色单源（与法阵同色）；元素空→回退年份色 _boundaryColor（非 _vfxColor）
            _shockColor = string.IsNullOrEmpty(zoneElement) ? _boundaryColor : SkillProjectiles.ElementColor(zoneElement);
            _remainingTriggers = Mathf.Max(1, trapCharges);
            float now = Time.time;
            _armAt = now + delay;
            _nextTickAt = _armAt;
            _nextDrainAt = now + 1f;
            // W2b-7/B9：绑定态用 MaxLifetime 保守帽（与弹道同一顶帽）；否则 now + duration 逐位不变。
            // 片 4c-1（A7）：`duration == 0`（Spawn 层已把「严格 0」原样传进来）⇒ **+∞ 哨兵** = 永不自动到期。
            // 哨兵只在本分支落，**绝不回流进 BoundSeconds**：那条路的有限契约（防永生安全带）与
            // `SkillEntityLifetimeTests.BoundSeconds_NeverReturnsNonFinite` 锁一字不动。
            // 绑定引导（whileChanneling）优先：那条通道的收尾判据是 ExpiredByChannel，仍走有限上界。
            _expireAt = duration == 0f && !_whileChanneling
                ? float.PositiveInfinity
                : now + SkillChannelLifetimeRules.BoundSeconds(_whileChanneling, 0f, duration);
            // R3a2：`field_tag` / `field_finisher` 机制已删 ⇒ 领域标签登记表（DdFieldRuntime）整删。
            // G36：实体句柄账本登记（本机 owner 权威 L1；唯一写入口 DdEntityHandleRuntime）。
            // 陷阱支持引爆/收回；持续域另加迁移。领域登记与实体账本是两件事，注销路径**不合并**。
            _handle = DdEntityHandleRuntime.Register(ctx, _triggerOnEnter ? DdEntityKind.Trap : DdEntityKind.Zone, this, _expireAt,
                _triggerOnEnter
                    ? (DdEntityOpMask.Detonate | DdEntityOpMask.Recall)
                    : (DdEntityOpMask.Detonate | DdEntityOpMask.Recall | DdEntityOpMask.Relocate));

            // G2（伤害范围可视化 R1）：常驻真实边界。半径**原样吃 `_radius`**（= 真实作用半径，已含 mul）；
            // 陷阱同等待遇（边界 = 引爆半径）。子节点 ⇒ follow_caster 自动跟随、宿主 Destroy 自动销毁、
            // 挂起期由 Update 的同一份 ShouldSuspend 判定 SetActive(false)。视觉件不入实体账本/领域表。
            if (SkillGovernanceConfig.ZoneBoundaryVisible())
            {
                _boundary = DdZoneBoundaryVfx.Spawn(transform, _radius, _boundaryColor);
                // 旋转法阵（Slice 3）：同挂在领域边界开关下（关=边界与法阵一起关）；按类型选骨架族（陷阱/领域）；
                // 元素取 Init 顶部算好的单源 zoneElement（Slice 4c：与远端载荷共用同一份）。
                _circle = ZoneCircleVfx.Spawn(transform, _radius, _triggerOnEnter ? "trap" : "zone", zoneElement);
            }

            // 旋转法阵飘落粒子（Slice 4a）：**只给领域**（!_triggerOnEnter；陷阱/引导不给粒子）；
            // 独立 cfg 开关（每人自选，默认开；与边界显示开关互不联动）；
            // Slice 5（规格 §3.5）：粒子 tint = 元素色单源 SkillProjectiles.ElementColor(zoneElement)（与法阵同色），
            // 不再用表现色 _vfxColor（_vfxColor 仍供脉冲环/天降件使用，语义不变）。
            if (!_triggerOnEnter && SkillGovernanceConfig.ZoneCircleParticlesVisible())
            {
                _particles = ZoneCircleParticles.Spawn(transform, _radius, SkillProjectiles.ElementColor(zoneElement));
            }

            // P2-7：周期天降件唯一挂点（spec §5.3-3）。preset 取值走 SoulSkillFx.ResolvePresetName 单一链，
            // 在 Init 取一次存进字段（禁每帧重算）；不是天降四预设 ⇒ 不造件（旧行为零变化）。
            string skyPreset = SoulSkillFx.ResolvePresetName(ctx);
            SkyfallKind skyKind = SkyfallRules.KindOf(skyPreset);
            if (skyKind != SkyfallKind.None)
            {
                _skyfall = DdSkyfallVfx.Spawn(transform, _radius, _vfxColor, skyKind, SkyfallRules.IntervalOf(skyKind));
            }

            // P2-1：烟幕域登记（只有施法者端需要；队友端靠 ZDO 采纳，不靠域对象）。
            // 判据与 SkillConcealRules.FlagSmokeConceal 同源：载荷带 set_cooldown_or_flag 且 flag 命中。
            if (HasSmokeConcealPayload())
            {
                _smokeHandle = SkillConcealRuntime.RegisterLocalZone(
                    transform.position.x, transform.position.z, _radius, _expireAt);
            }

            // 小机制片 A（缺口 G14）：入存活表（与上面三笔登记同一处 = 域“从此刻起存在”，出表在 OnDestroy）。
            s_live.Add(this);

            // 片 4c-3（A-new-2 方案 a / 四审 A-new-1 乙案）：**开关技迁移行**（`toggle_origin=1`，44 行 = 35 Spawn + 9 钩子）
            // 生成域时向域活性账本 Enter —— 这是 v4 开关技「开着」的唯一载体（v4 无 extras.toggle）：
            // 9 个被动消费点（工坊活性 / 斩马窗口 / HUD 锁豁免 / 状态位 …）经双源门面自动重接。
            // 原 16 非 toggle zone 行不带此键 ⇒ 不喂（正常 duration 域不需要 toggle 活性）；
            // Token = 本域实体身份（同技多域共存时 Exit 配对校验，见 SkillZoneActivityRuntime.Exit）。
            if (ctx.Plan.Delivery != null && ctx.Plan.Delivery.ToggleOrigin)
            {
                _zoneToken = GetInstanceID();
                _zoneLedgerEntered = SkillZoneActivityRuntime.Enter(
                    ctx.Caster.GetInstanceID(),
                    ProbeSkillId,
                    ctx.Skill != null ? ctx.Skill.Order : ctx.EffectiveSlot,
                    ctx.Soul != null ? (ctx.Soul.SoulId ?? "") : "",
                    now,
                    SkillZoneActivitySource.Zone,
                    _zoneToken);
            }

            // A02（联机视觉 Tier 1）：本地玩家施放的域把真实落点/半径/时长记账，供同一次施放的 Ex 广播带给远端
            // （远端只画边界圈，不建实体、不跑结算；时长 0=无限存续不画远端圈，见 RemoteCastAreaRuntime）。
            if (ctx.Caster == Player.m_localPlayer)
            {
                RemoteCastPayloadBuilder.NoteLocalZoneSpawn(ProbeSkillId, GetInstanceID(), transform.position, _radius, duration, zoneElement, _boundaryColor, _triggerOnEnter ? 1 : 0);
            }
        }

        /// <summary>本计划载荷里是否带烟幕旗标（P2-1；flag 名常量单源在 SkillConcealRules）。</summary>
        private bool HasSmokeConcealPayload()
        {
            if (_ctx == null || _ctx.Plan == null || _ctx.Plan.Payloads == null) return false;
            for (int i = 0; i < _ctx.Plan.Payloads.Count; i++)
            {
                PayloadPlan p = _ctx.Plan.Payloads[i];
                if (p == null || p.Kind != SkillPayloadKind.SetCooldownOrFlag) continue;
                if (p.FlagRaw != null
                    && string.Equals(p.FlagRaw.Trim(), SkillConcealRules.FlagSmokeConceal, StringComparison.Ordinal))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// 统一离场出口（Slice 3 / 审察 A3 + Q2）：先让旋转法阵开始淡出（脱离宿主 + 0.5s 淡出尾），再销毁宿主本体。
        /// 所有实例内显式销毁点与静态 RecallOwnedBy 都走本方法；OnDestroy 另有带卸载守卫的兜底。
        /// 幂等：ZoneCircleVfx.BeginFade 内部有 _fading 守卫，重复调用为安全空操作。
        /// </summary>
        private void BeginFadeAndDestroy()
        {
            if (_circle != null) _circle.BeginFade();
            // 持续扣魂停回：域结束当帧立即恢复回魂（不拖到 Destroy 帧末）。
            ClearSpiritDrain();
            Destroy(gameObject);
        }

        /// <summary>本域在 SpiritDrainRuntime 里的源键（每实体一条，同技多域共存互不清对方）。</summary>
        private string ZoneDrainKey { get { return "zone:" + GetInstanceID(); } }

        /// <summary>域结束（任何销毁路径）⇒ 摘掉持续扣魂条目（幂等）。</summary>
        private void ClearSpiritDrain()
        {
            SpiritDrainRuntime.Clear(CasterInstanceId, ZoneDrainKey);
        }

        void OnDestroy()
        {
            // 旋转法阵淡出兜底（Slice 3）：覆盖不走 BeginFadeAndDestroy 的销毁路径（换魂清理 / 退世界 / 宿主被连带销毁）。
            // 卸载守卫：退世界/切场景时 ZNetScene.instance 已空 ⇒ 不进入淡出（直接随宿主销毁，防离场对象/材质泄漏到下一场景）；
            // 已走统一出口的路径（BeginFade 内部幂等）再次调用是安全空操作。
            if (_circle != null && ZNetScene.instance != null) _circle.BeginFade();
            // 持续扣魂停回：任何销毁路径（到期 / 手动关 / RecallOwnedBy / owner 死亡 / 场景卸载）都摘账。
            ClearSpiritDrain();
            s_live.Remove(this);
            // 片 4c-3：域结束（到期 / 手动关 / RecallOwnedBy / owner 死亡 / 场景卸载）⇒ 域活性账本 Exit。
            // Exit 带 Token 校验：同技多域的旧实体不得把后来者顶进来的条目清掉。
            //
            // 「谁成功摘条目谁清理」协议（审察裁决书偏离 2 理由更正 —— 旧表述「Exit 返 true 才清理」不完整）：
            // · **换魂**：清理**不是**靠这里——换魂链在 ClearSkillOwnedStateForSoulChange 步②
            //   **无条件**对每个快照条目跑 CleanupSkillOwnedState（含 Zone 条目）。那一刻条目已被步②摘掉，
            //   而 Unity 的 Destroy 延迟到帧末 ⇒ 本 OnDestroy 里的 Exit 实际返 false ⇒ 清理跳过 = **防双清**，
            //   不是「清理靠 Exit 返 true」。C-a 的实质意图（换魂清理永不跳过）由步②的无条件调用满足。
            // · **域自身结束**（到期/手动关/RecallOwnedBy/死亡/卸载）：条目还在表里 ⇒ Exit 返 true ⇒ 这里跑清理。
            // · **退世界/库重载**：bare-clear 先清了账本 ⇒ 返 false ⇒ 不跑逐条清理（C 级七审② 平价口径）。
            if (_zoneLedgerEntered)
            {
                _zoneLedgerEntered = false;
                if (SkillZoneActivityRuntime.Exit(CasterInstanceId, ProbeSkillId, _zoneToken))
                {
                    SkillSystem.CleanupSkillOwnedState(_ctx != null ? _ctx.Caster : null, _ctx != null ? _ctx.Soul : null, ProbeSkillId);
                    // 尘 2026-12-21 拍板 A：域开关结束写完整 CD（自然到期 / 资源耗尽 ⇒ 写；死亡 / 换魂 /
                    // 定义卸载 / 出世界 / 场景卸载 ⇒ 原因不属三类之一 ⇒ 不写，由 Core ShouldStartCooldownOnExit 裁决）。
                    if (_ctx != null)
                    {
                        int order = _ctx.Skill != null ? _ctx.Skill.Order : _ctx.EffectiveSlot;
                        if (SkillSystem.ApplyToggleEndCooldown(_ctx.Soul, _ctx.Plan, order, _toggleExitReason))
                            _ctx.Soul.Save();
                    }
                }
                _zoneToken = 0;
            }
            DdEntityHandleRuntime.Unregister(_handle);
            _handle = 0;
            // P2-1：烟幕域注销（句柄 0 = 未登记，安全幂等）
            if (_smokeHandle != 0)
            {
                SkillConcealRuntime.UnregisterLocalZone(_smokeHandle);
                _smokeHandle = 0;
            }
            // A02（联机视觉 Tier 1）：本域结束（任何销毁路径）→ 通知远端立刻清掉边界圈
            // （领域提前结束/自然到期/施法者死亡都不留残留）。
            if (_ctx != null && _ctx.Caster == Player.m_localPlayer)
            {
                CoopSyncManager.SendRemoteZoneEnd(_ctx.Caster, ProbeSkillId, GetInstanceID());
            }
        }

        void Update()
        {
            // G36：销毁判定走 Core 单源（施法者死亡/到期**优先于挂起**）
            if (_ctx == null || _ctx.Soul == null
                || SkillChannelLifetimeRules.ExpiredByChannel(_whileChanneling, SkillProjectiles.IsCharging)
                || DdEntityLifecycleRules.ShouldDespawn(Time.time, _expireAt, _ctx.Caster == null || _ctx.Caster.IsDead()))
            {
                // 片 4c-1（A8）：自然到期/施法者死亡 = 关域 ⇒ on_end 块结算一次。
                // SettleEndPayloads 内部自行判「施法者已死 ⇒ 不结算」（对尸首跑治疗/伤害无意义）。
                // 开关结束原因（尘 2026-12-21 拍板 A）：施法者死亡/上下文丢失 ⇒ Death（不写 CD）；否则到期 ⇒ Expired（写完整 CD）。
                _toggleExitReason = (_ctx == null || _ctx.Caster == null || _ctx.Caster.IsDead())
                    ? SkillToggleExitReason.Death
                    : SkillToggleExitReason.Expired;
                SettleEndPayloads();
                BeginFadeAndDestroy();
                return;
            }

            // 区域跟随恢复批（zone-follow §5.2）：跟随域每帧全贴施法者位置（含 Y，无平滑插值；空判补安全）。
            // 位置在销毁早退之后、挂起判定之前 ⇒ 跟随域水平距恒 0、永不挂起，结算/选敌/视觉都用新位置。
            if (_followCaster && _ctx.Caster != null)
            {
                transform.position = _ctx.Caster.transform.position;
            }

            // G36（R2 缺陷修复）：走远/换区冻结 —— 挂起期禁结算载荷、禁 drain、禁视觉环；TTL 照常走（上面已判）。
            // G2（伤害范围可视化）：挂起判定**只算这一份**（`suspended`），结算早退与边界显隐共用同一个布尔 ——
            // 禁止在视觉侧再写第二份距离/阈值判定（两份判定一旦漂移，就会出现「域还在打人但边界没了」）。
            bool suspended = DdEntityLifecycleRules.ShouldSuspend(CasterDistanceMeters());
            SetBoundaryVisible(!suspended);
            // 旋转法阵挂起联动（Slice 3 / 审察 B3）：消费同一份 suspended 布尔（禁写第二份距离判定）。
            if (_circle != null) _circle.SetShown(!suspended);
            // 飘落粒子挂起联动（Slice 4a）：同一份 suspended 布尔；null 安全。
            if (_particles != null) _particles.SetShown(!suspended);
            // P2-7 / P2-1：天降件显隐与烟幕域登记共用上面这一份 suspended 布尔（禁写第二份距离判定）；
            // 挂起 = 停雨 + 幕停遮，恢复 = 再登记（位置用当前 transform.position，域到期自己结束）。
            if (_skyfall != null) _skyfall.SetShown(!suspended);
            SetSmokeRegistered(!suspended);
            if (suspended)
            {
                return;
            }

            float now = Time.time;
            if (now >= _nextDrainAt && HasAnyDrainChannel())
            {
                _nextDrainAt = now + 1f;
                if (!ChargeDrainTick())
                {
                    // C40 / R1e-r2：持续域（陷阱/领域）drain 失败改专用键 custom_spirit_exhausted：
                    // 「蓄力」措辞在持续域误导（这里没有蓄力动作），故不复用蓄力路径的键。
                    // 仍走 L.T 单源（英文环境可切）；行为零变化：提示 + 自毁。
                    // 片 4c-1（B8）：三条通道（旧定值魂力 / 魂力 pct / 生命 pct / 体力 pct）共用一个失败边界。
                    DouluoPlugin.ShowMsg(_ctx.DisplayName + "：" + L.T("custom_spirit_exhausted"));
                    // 开关结束原因（尘 2026-12-21 拍板 A）：资源耗尽 ⇒ 写完整 CD
                    _toggleExitReason = SkillToggleExitReason.Exhausted;
                    BeginFadeAndDestroy();
                    return;
                }
            }

            if (now < _armAt) return;

            if (_triggerOnEnter)
            {
                SkillTargetSelection probe = SkillTargetProvider.QuerySphereCharacters(_ctx.Caster, transform.position, _radius);
                IReadOnlyList<Character> triggerList = _allyZone ? probe.FriendlyCharacters : probe.EnemyCharacters;
                if (triggerList.Count == 0) return;

                // 踏入即刻引爆全量负载（与手动引爆共用 FireTrap：伤害/减免口径单源，提案 §5.4）
                // B-new-4：陷阱的 on_cast 块**不在 Spawn 结算**，就在这里（触发时）一次 —— FireTrap 仍走
                // phase=All（"触发时一次"本就是陷阱的全部语义，per_tick 块也按 1 跳结算）。
                FireTrap(probe.Characters);
                return;
            }

            if (now < _nextTickAt) return;
            _nextTickAt = now + _tickInterval;

            // 片 4c-1（Q11/A8）：自然跳只结算 PerTick 阶段（显式 per_tick + 缺键态旧行为）。
            // on_cast 块在 Spawn 已结算一次（不再每跳续杯）；on_end 块在本域结束时结算。
            PulseAll();
        }

        // G36：对圈内全部目标结算一次全量载荷（自然 tick 与手动引爆共用；口径 = 圈内全目标、乘数 1f）。
        // 片 4c-1（Q11/A8）：自然跳只走 PerTick 阶段；手动引爆（Detonate）仍走 phase=All（"提前引爆 = 一次全量脉冲"）。
        private void PulseAll(SkillPayloadTimingPhase phase = SkillPayloadTimingPhase.PerTick)
        {
            if (!SkillZoneTimingRules.HasAnyPayloadFor(_ctx.Plan.Payloads, phase)) return;
            SkillTargetSelection sel = SkillTargetProvider.QuerySphereCharacters(_ctx.Caster, transform.position, _radius);
            SkillPayloadExecutor.ExecutePayloads(_ctx, sel.Characters, transform.position, 1f, timing: phase);
        }

        /// <summary>
        /// 片 4c-1（A8）：关域载荷（`timing=on_end`）结算一次。调用点 = 自然到期、手动引爆、手动收回；
        /// **不挂 OnDestroy**（退世界/切场景时销毁会跟着跑，那是另一套语义）。幂等：<c>_endPayloadsSettled</c> 防双结算。
        /// </summary>
        private void SettleEndPayloads()
        {
            if (_endPayloadsSettled || _ctx == null || _ctx.Plan == null) return;
            _endPayloadsSettled = true;
            if (_ctx.Caster == null || _ctx.Caster.IsDead()) return;
            if (!SkillZoneTimingRules.HasAnyPayloadFor(_ctx.Plan.Payloads, SkillPayloadTimingPhase.OnEnd)) return;
            SkillTargetSelection sel = SkillTargetProvider.QuerySphereCharacters(_ctx.Caster, transform.position, _radius);
            SkillPayloadExecutor.ExecutePayloads(_ctx, sel.Characters, transform.position, 1f,
                timing: SkillPayloadTimingPhase.OnEnd);
        }

        /// <summary>
        /// 片 4c-1（B8）：本域是否声明了任何扣量通道（三条 pct；legacy 定值魂力通道已随退役批 R3b 删除），
        /// 否则跳过一次每秒段。
        /// </summary>
        private bool HasAnyDrainChannel()
        {
            return SkillZoneDrainRules.HasAnyPct(_drainSpiritPct, _drainHpPct, _drainStaminaPct);
        }

        /// <summary>
        /// 片 4c-1（B8）：收一拍扣量。返回 false = 付不起 ⇒ 调用方解散本域（单一失败边界）。
        /// 顺序：旧定值魂力（v3 用户库）→ 魂力 pct → 生命 pct → 体力 pct。每维先判能否付，再扣。
        /// 结算数学单源 <see cref="SkillZoneDrainRules.PerSecond"/>；付费能力单源
        /// <see cref="SkillZoneDrainRules.CanAfford"/>（hp 维必须留 <see cref="SkillCostRules.MinHpRemain"/>）。
        /// </summary>
        private bool ChargeDrainTick()
        {
            SoulState soul = _ctx.Soul;
            Player caster = _ctx.Caster;
            bool soulChanged = false;

            // ① 魂力 pct：百分比按上限算，折扣仍走 SpendSpirit（与施放扣费同一减免口径）。
            // （legacy 定值魂力通道 `drain_per_sec` 已随退役批 R3b 删除，v4 零行。）
            if (_drainSpiritPct > 0f)
            {
                float cost = SkillSystem.SpendSpirit(soul, SkillZoneDrainRules.PerSecond(_drainSpiritPct, soul.SpiritMax));
                if (cost > 0f)
                {
                    if (soul.Spirit < cost) return false;
                    soul.Spirit -= cost;
                    soulChanged = true;
                    // 持续扣魂停回（尘拍板 2026-12-27）：领域的每秒魂力 drain 是「持续扣魂」⇒ 在真正扣魂的同一处落账；
                    // 结束（OnDestroy / BeginFadeAndDestroy）显式 Clear。拍子间隔 = 本域 drain 拍（Update 里 now + 1f）。
                    SpiritDrainRuntime.Note(CasterInstanceId, ZoneDrainKey, Time.time, 1f);
                }
            }

            // ③ 生命 pct：绝不扣死（CanAfford 内含 MinHpRemain 地板）；付不起 ⇒ 解散。
            if (_drainHpPct > 0f && caster != null)
            {
                float need = SkillZoneDrainRules.PerSecond(_drainHpPct, caster.GetMaxHealth());
                if (need > 0f)
                {
                    if (!SkillZoneDrainRules.CanAfford(need, caster.GetHealth(), SkillResourceKind.Hp)) return false;
                    float target = caster.GetHealth() - need;
                    if (target < SkillCostRules.MinHpRemain) target = SkillCostRules.MinHpRemain;
                    caster.SetHealth(target);
                }
            }

            // ④ 体力 pct：付不起 ⇒ 解散（B16：本条为工坊暴露的体力通道补消费，现数据 0 条 ⇒ 零行为漂移）。
            if (_drainStaminaPct > 0f && caster != null)
            {
                float need = SkillZoneDrainRules.PerSecond(_drainStaminaPct, caster.GetMaxStamina());
                if (need > 0f)
                {
                    if (!SkillZoneDrainRules.CanAfford(need, caster.GetStamina(), SkillResourceKind.Stamina)) return false;
                    caster.UseStamina(need);
                }
            }

            if (soulChanged) soul.Save();
            return true;
        }

        // G36：陷阱引爆唯一结算路径（踏入引爆与 IEntityOpTarget.Detonate 都调它，提案 §5.4 禁止另写一份 ExecutePayloads）：
        // 载荷 + 次数递减；次数用尽走法阵超载爆炸演出（或法阵未开时旧爆炸），未尽则普通爆炸并重新武装。
        private void FireTrap(IReadOnlyList<Character> victims)
        {
            SkillPayloadExecutor.ExecutePayloads(_ctx, victims, transform.position, 1f);
            _remainingTriggers--;
            if (_remainingTriggers <= 0)
            {
                // 片 4c-1（A8）：陷阱次数用尽 = 关域 ⇒ on_end 块结算一次。
                SettleEndPayloads();
                BeginOverloadAndDestroy();
                return;
            }
            // 次数未尽（再武装）：普通一次性爆炸（颜色同样改冲击波色）
            PlayTrapExplosionFx();
            _armAt = Time.time + _tickInterval;
        }

        /// <summary>普通一次性爆炸演出（次数未尽再武装 / 法阵未开回退）；颜色 = _shockColor（非 _vfxColor）。</summary>
        private void PlayTrapExplosionFx()
        {
            SkillSystem.SpawnVfx("fx_dynamite_explosion", transform.position + Vector3.up * 0.3f);
            DdNovaRing.Spawn(transform.position, _shockColor, _radius, ZoneCircleRules.OverloadBurstShockwaveSeconds);
            // 联机表现 C · Wave 2（批 E · P0）：陷阱普通爆炸远端重建（fx_dynamite@+0.3 + 环@位置）
            RemoteCastFxRuntime.SendEventFx(_ctx != null ? _ctx.Caster : null, ProbeSkillId,
                SkillFxEventFxKind.TrapExplosion, transform.position, transform.position + Vector3.up * 0.3f,
                _radius, ZoneCircleRules.OverloadBurstShockwaveSeconds, _shockColor, 0f);
        }

        /// <summary>
        /// Slice 11：陷阱引爆 / 手动引爆的「法阵超载爆炸」统一出口：先让法阵脱离宿主跑三阶段
        /// （闪白时刻才出冲击波 + fx_dynamite_explosion），再 Destroy 宿主；法阵未开时保留旧直接爆炸。
        /// </summary>
        private void BeginOverloadAndDestroy()
        {
            if (_circle != null) _circle.BeginOverloadBurst(_shockColor);
            else PlayTrapExplosionFx();
            // 联机表现 C · Wave 2（批 E · P1）：法阵超载爆炸远端镜像 —— 闪白时刻延迟 0.28s 后同刻出环 + fx_dynamite
            if (_circle != null)
            {
                RemoteCastFxRuntime.SendEventFx(_ctx != null ? _ctx.Caster : null, ProbeSkillId,
                    SkillFxEventFxKind.OverloadBurst, transform.position, transform.position + Vector3.up * 0.3f,
                    ProbeRadius, ZoneCircleRules.OverloadBurstShockwaveSeconds, _shockColor,
                    ZoneCircleRules.OverloadBurstChargeSeconds);
            }
            Destroy(gameObject);
        }

        // ---------------- G36 IEntityOpTarget ----------------

        public DdEntityOpMask SupportedOps
        {
            get
            {
                return _triggerOnEnter
                    ? (DdEntityOpMask.Detonate | DdEntityOpMask.Recall)
                    : (DdEntityOpMask.Detonate | DdEntityOpMask.Recall | DdEntityOpMask.Relocate);
            }
        }

        public bool IsAlive { get { return this != null && _ctx != null; } }

        public DdVec3 Position
        {
            get { return new DdVec3(transform.position.x, transform.position.y, transform.position.z); }
        }

        public void Detonate()
        {
            if (_ctx == null || _ctx.Caster == null)
            {
                BeginOverloadAndDestroy();
                return;
            }
            if (!_triggerOnEnter)
            {
                // 周期域：提前引爆 = 一次全量脉冲 + 爆炸演出，然后销毁（后续 tick 不再发生；提案 §5.2 平衡口径）
                // 片 4c-1：手动引爆是「一次全量脉冲」⇒ phase=All（on_cast 已在 Spawn 结算过，但这是手动提前引爆语义，
                // 与自然跳（只 PerTick）不同；与历史逐位一致）。
                PulseAll(SkillPayloadTimingPhase.All);
                // 片 4c-1（A8）：提前引爆也算「关域」⇒ on_end 块结算一次。
                SettleEndPayloads();
                // 尘 2026-12-21 拍板 A：手动引爆周期域 = 玩家主动结束 ⇒ 写完整 CD
                _toggleExitReason = SkillToggleExitReason.Manual;
                // Slice 11：手动引爆与陷阱同口径走法阵超载爆炸（爆炸演出在闪白时刻）
                BeginOverloadAndDestroy();
                return;
            }
            // 陷阱：与踏入引爆共用 FireTrap（空圈也引爆 —— 手动引爆的语义就是「提前」，提案 §5.2）
            SkillTargetSelection probe = SkillTargetProvider.QuerySphereCharacters(_ctx.Caster, transform.position, _radius);
            FireTrap(probe.Characters);
        }

        public void Recall()
        {
            // 片 4c-1（A8）：手动收回 = 关域 ⇒ on_end 块结算一次（幂等守卫在方法内）。
            // 尘 2026-12-21 拍板 A：手动收回 = 玩家主动结束 ⇒ 写完整 CD
            _toggleExitReason = SkillToggleExitReason.Manual;
            SettleEndPayloads();
            BeginFadeAndDestroy();
        }

        public void Relocate(Vector3 dest)
        {
            // 区域跟随恢复批（zone-follow §5.3）：跟随域下一帧 Update 会被贴回施法者位置（不特殊处理）。
            transform.position = dest;
        }

        /// <summary>
        /// G2：边界显隐（挂起期隐藏、恢复自动显）。判定由调用方（Update 的 `suspended`）算好传进来，
        /// 本方法不碰距离/阈值；无边界（cfg 关）时整段空转。
        /// </summary>
        private void SetBoundaryVisible(bool visible)
        {
            if (_boundary == null) return;
            _boundary.SetShown(visible);
        }

        /// <summary>
        /// P2-1：烟幕域登记/注销（挂起期注销、恢复再登记）。判定由调用方（Update 的 `suspended`）
        /// 算好传进来；非烟幕域（句柄恒 0）时整段空转。登记时的到期时刻换算由 SkillConcealRuntime 做。
        /// </summary>
        private void SetSmokeRegistered(bool registered)
        {
            if (_smokeHandle == 0 && !registered && !HasSmokeConcealPayload()) return;
            if (registered)
            {
                if (_smokeHandle != 0) return;   // 已登记：幂等
                _smokeHandle = SkillConcealRuntime.RegisterLocalZone(
                    transform.position.x, transform.position.z, _radius, _expireAt);
            }
            else if (_smokeHandle != 0)
            {
                SkillConcealRuntime.UnregisterLocalZone(_smokeHandle);
                _smokeHandle = 0;
            }
        }

        private float CasterDistanceMeters()
        {
            if (_ctx == null || _ctx.Caster == null) return float.PositiveInfinity;
            return DdVec3.HorizontalDistance(
                new DdVec3(_ctx.Caster.transform.position.x, _ctx.Caster.transform.position.y, _ctx.Caster.transform.position.z),
                new DdVec3(transform.position.x, transform.position.y, transform.position.z));
        }
    }

    /// <summary>
    /// `dash_move` 真物理碰撞分步扫掠引擎：
    /// 使用 <see cref="Physics.CapsuleCastAll"/> 与地面射线逐步扫掠，遇到墙体/建筑/陡坡/怪物或悬崖虚空边缘立即安全停止。
    /// </summary>
    public static class SkillDashSweep
    {
        private static readonly FieldInfo BodyField = typeof(Character).GetField(
            "m_body", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

        public struct StepOutcome
        {
            public Vector3 EndPosition;
            public bool Blocked;
            public Character HitCharacter;
            public float MovedDistance;
        }

        public static void Execute(SkillExecutionContext ctx)
        {
            if (ctx == null || ctx.Caster == null) return;
            DeliveryPlan d = ctx.Plan.Delivery;
            // 距离收口（2026-12-07 拍板「环系数配套」，与 TraversalRuntime 的位移三处**同一条**收口）：
            // 作者写了 `distance` ⇒ 基距离先过 TraversalRules.ResolveMaxDistance（1..40m 单源钳制），
            // 再乘本技能环系数并按 6 米地板兜底 —— 单源是 TraversalRuntime.EffectiveDashDistance
            //（内含 TraversalRules.ScaleDashDistance），本类**不再写第二份** 乘系数/地板。
            // 作者未写/非法 `distance` ⇒ 保留旧兜底 0.5m 且**不缩放**（与 ExecuteSkyDive 的 `: 8f`、
            // ExecuteBurrowAmbush 的 `: 8f` 同口径；否则「没写距离」会凭空变成 6 米地板位移）。
            float maxDist = d.DashDistance > 0f
                ? TraversalRuntime.EffectiveDashDistance(ctx)
                : Mathf.Max(0.5f, d.DashDistance);
            Vector3 startPos = ctx.Origin;
            Vector3 dir = ResolveDashDir(ctx);

            // 27c：试放抑制态跳过本体位移（真 dash 仍位移），扫掠伤害对靶保留；逐帧 dash 组件降为一次性幻影扫掠。Execute 同步单帧内活读 SuppressFor 安全（跨帧组件须走创建时快照口径）
            bool applyBodyMove = ForgePreviewRules.ShouldTouchLocalBody(SkillChoreography.SuppressFor(ctx.Caster));

            if (d.Speed > 0f && applyBodyMove)
            {
                var go = new GameObject("dd_primitive_dash");
                var comp = go.AddComponent<DdPrimitiveDash>();
                comp.Init(ctx, dir, maxDist, d.Speed);
                return;
            }

            Vector3 cur = startPos;
            float totalMoved = 0f;
            Character collidedEnemy = null;
            int steps = SkillDashPhysicsRules.ComputeStepCount(maxDist);
            float stepSize = maxDist / steps;

            for (int i = 0; i < steps; i++)
            {
                StepOutcome step = TryAdvanceStep(ctx.Caster, cur, dir, stepSize);
                cur = step.EndPosition;
                totalMoved += step.MovedDistance;
                if (step.HitCharacter != null) collidedEnemy = step.HitCharacter;
                if (step.Blocked) break;
            }

            if (applyBodyMove)
            {
                MoveCharacterSafely(ctx.Caster, cur);
                SkillSystem.SpawnVfx("fx_backstab", startPos + Vector3.up * 1f);
                SkillSystem.SpawnVfx("fx_crit", cur + Vector3.up * 0.9f);
                // 联机表现 C · Wave 2（批 D，decisions §10#2）：位移首尾一包（终点时刻发）
                RemoteCastFxRuntime.SendDashTrail(ctx.Caster, ctx.Plan != null ? ctx.Plan.SkillId : "",
                    startPos + Vector3.up * 1f, cur + Vector3.up * 0.9f);
                // M8-13b2（工单 13 范围 4）：位移执行完向服务器报一笔事后审计（单机/房主自身/远端玩家均零包）。
                // 为何放在 MoveCharacterSafely 之后：审计的是「真正改写了 transform 的那一次位移」，
                // 试放抑制态（applyBodyMove=false）不动本体，也就无需报。
                CoopSyncManager.ReportDashAudit(ctx.Caster as Player, startPos, cur, ctx.Plan.SkillId);
            }
            ApplyDashPayloads(ctx, startPos, cur, dir, totalMoved, collidedEnemy);
        }

        public static Vector3 ResolveDashDir(SkillExecutionContext ctx)
        {
            Vector3 dir = ctx.Forward;
            // 批 3 · S3 · P1-6：distance_mode=input_direction ⇒ 方向 = 归一化水平移动输入（无输入回朝向）。
            // 谓词单源 = SkillDisplacementRules.ShouldUseInputDirection（判「dash_move + 显式写了 input_direction」），
            // 距离语义经 SkillDisplacementRules.TryResolve 同一解析单源（DeliveryPlan 无 distance 强类型字段），
            // 宿主零字面量比较；GetMoveDir() 是 Character 公开方法（本文件是 src/ 唯一读点）。
            if (ctx.Plan != null && ctx.Plan.Delivery != null)
            {
                SkillDisplacementSpec spec;
                string ignoredError;
                if (SkillDisplacementRules.TryResolve(ctx.Plan.Delivery.RawParams, out spec, out ignoredError)
                    && SkillDisplacementRules.ShouldUseInputDirection(ctx.Plan.Delivery.Kind, spec))
                {
                    dir = DdHorizontalAim.Flatten(ctx.Caster.GetMoveDir(), ctx.Forward);
                }
            }
            if (ctx.Plan.Targeting.Kind == SkillTargeting.EnemyCirclePoint)
            {
                dir = ctx.AimPoint - ctx.Origin;
            }
            else if (ctx.Plan.Targeting.Kind == SkillTargeting.EnemyFrontSingle && ctx.Selection.EnemyCharacters.Count > 0)
            {
                dir = ctx.Selection.EnemyCharacters[0].transform.position - ctx.Origin;
            }
            dir.y = 0f;
            if (dir.sqrMagnitude < 1e-4f)
            {
                dir = ctx.Caster.transform.forward;
                dir.y = 0f;
            }
            return dir.sqrMagnitude > 1e-4f ? dir.normalized : Vector3.forward;
        }

        /// <param name="passThroughMonsters">
        /// C 波 · S3 · C8（闪身步）：<c>true</c> ⇒ **角色层不参与阻挡**（可穿怪），墙/地形/建筑照常阻挡。
        /// 缺省 <c>false</c> = 逐位旧行为（冲撞/默认 dash/逐帧组件/位移解算**四条调用路径**一字不改）。
        /// 为何做成可选参而不是新扫掠函数：规格 §8.3-3 明令「禁复制扫掠函数（单源）」——
        /// 穿怪只是「角色层判定跳过」一个谓词的区别，抄一份扫掠就是把墙/水面/跨域三道门各维护两遍。
        /// **全仓唯一传 true 的调用点** = <see cref="BlinkOnHitRuntime"/>（源码锁钉住）。
        /// </param>
        public static StepOutcome TryAdvanceStep(Character caster, Vector3 currentPos, Vector3 dir, float stepDistance, bool passThroughMonsters = false)
        {
            var outcome = new StepOutcome
            {
                EndPosition = currentPos,
                Blocked = false,
                HitCharacter = null,
                MovedDistance = 0f
            };
            if (caster == null || stepDistance <= 0f) return outcome;

            float charRadius = Mathf.Clamp(caster.GetRadius(), 0.35f, 0.7f);
            float charHeight = Mathf.Clamp(caster.GetHeight(), 1.5f, 2.2f);
            float probeRadius = charRadius * 0.85f;
            float lowOff = Mathf.Max(probeRadius + 0.1f, SkillDashPhysicsRules.StepClearance);
            float highOff = Mathf.Max(lowOff + 0.15f, charHeight - probeRadius);

            Vector3 p1 = currentPos + Vector3.up * lowOff;
            Vector3 p2 = currentPos + Vector3.up * highOff;

            int obstacleMask = LayerMask.GetMask("terrain", "static_solid", "piece", "Default", "Default_small", "character", "character_net");
            if (obstacleMask == 0) obstacleMask = ~0;
            int terrainLayer = LayerMask.NameToLayer("terrain");

            RaycastHit[] hits = Physics.CapsuleCastAll(
                p1, p2, probeRadius, dir, stepDistance + 0.1f, obstacleMask, QueryTriggerInteraction.Ignore);

            float minBlockDist = float.MaxValue;
            Character blockingChar = null;

            if (hits != null)
            {
                for (int i = 0; i < hits.Length; i++)
                {
                    RaycastHit h = hits[i];
                    if (h.collider == null || h.collider.isTrigger) continue;
                    if (h.collider.transform.IsChildOf(caster.transform)) continue;
                    Character hitChar = h.collider.GetComponentInParent<Character>();
                    if (hitChar == caster) continue;
                    // C 波 · S3 · C8：闪烁可穿怪——角色层直接跳过（地面落差/墙体/水面门全都照旧生效，
                    // “不可穿墙”不靠这一行而是靠下面同一发 CapsuleCast 对地形/建筑的命中）。
                    if (passThroughMonsters && hitChar != null) continue;

                    bool isTerrain = terrainLayer >= 0 && h.collider.gameObject.layer == terrainLayer;
                    if (SkillDashPhysicsRules.IsWalkableTerrainSlope(isTerrain, h.normal.y)) continue;

                    if (h.distance < minBlockDist)
                    {
                        minBlockDist = h.distance;
                        blockingChar = hitChar;
                    }
                }
            }

            float allowedAdvance = stepDistance;
            bool blocked = false;
            if (minBlockDist < float.MaxValue)
            {
                allowedAdvance = Mathf.Min(stepDistance, SkillDashPhysicsRules.ComputeSafeAdvance(minBlockDist));
                blocked = true;
            }

            Vector3 candidate = currentPos + dir * allowedAdvance;

            // 防掉虚空 / 陡崖校验：探测落点下方是否有实心地面且高差在安全区间
            int groundMask = LayerMask.GetMask("terrain", "static_solid", "piece", "Default");
            if (groundMask == 0) groundMask = ~0;
            bool hasGround = Physics.Raycast(
                candidate + Vector3.up * SkillDashPhysicsRules.GroundProbeUp,
                Vector3.down,
                out RaycastHit groundHit,
                SkillDashPhysicsRules.GroundProbeDistance,
                groundMask,
                QueryTriggerInteraction.Ignore);

            if (!SkillDashPhysicsRules.IsGroundStepSafe(hasGround, currentPos.y, groundHit.point.y))
            {
                outcome.EndPosition = currentPos;
                outcome.Blocked = true;
                outcome.HitCharacter = blockingChar;
                outcome.MovedDistance = 0f;
                return outcome;
            }

            candidate.y = groundHit.point.y + 0.05f;

            // M8-R3-c-r3/G2：水面 / 地牢域门（C31 缺口补在 dash 引擎侧）。
            // 判定与取值全部复用前单同一对纯函数 + 同一个水面取值函数（见 IsLandingUnsafe），不另写一份。
            // 落点非法 ⇒ 沿用上面「防掉虚空」的同一拦截口径：停在上一个安全点（Blocked=true、MovedDistance=0），
            // 调用方 break（R3-c-r4 订正：TryAdvanceStep 共 **4 条调用路径**——默认 dash 循环 / 逐帧组件 /
            // ExecuteCharge / ResolveDisplacementTarget——四路都只经本方法步进，自动继承本拦截口径）。
            // 缺省 = 旧行为：干地 + 同域时两条判定恒 false（基线 39 行 dash_move 全在干地），位移结果逐位不变。
            if (IsLandingUnsafe(currentPos, candidate, groundHit.point.y, groundMask))
            {
                outcome.EndPosition = currentPos;
                outcome.Blocked = true;
                outcome.HitCharacter = blockingChar;
                outcome.MovedDistance = 0f;
                return outcome;
            }

            outcome.EndPosition = candidate;
            outcome.Blocked = blocked;
            outcome.HitCharacter = blockingChar;
            outcome.MovedDistance = allowedAdvance;
            return outcome;
        }

        /// <summary>
        /// 起点侧「到底算不算站在地面上」的判定容差（米）：只有脚下地面与站位 y 相差 ≤ 本值时，才认为角色
        /// 真的站在那块地面上，从而拿地面真值做起点侧水位判定。取值 = 落点吸附的 `+0.05f` 抬升 + 体表微沉余量。
        /// 超出本值（悬空 / 下落中 / 游泳漂浮）⇒ 退回站位 y，与 `ResolveSafeGroundedDestination` 的 `startPos.y`
        /// 口径逐字一致（否则「脚下是深水」会把空中冲刺也放行，比落点吸附更宽松 = 新分岔）。
        /// </summary>
        private const float StartGroundSnapMeters = 0.1f;

        /// <summary>
        /// M8-R3-c-r3/G2：冲刺步进落点的水面 / 地牢（室内）域门 —— 把 C31 在
        /// <see cref="TraversalRuntime.ResolveSafeGroundedDestination"/> 里的两道门接到 dash 引擎
        /// （本方法是 `TryAdvanceStep` 内唯一的门入口；R3-c-r4 订正：`TryAdvanceStep` 有 **4 条调用路径**，
        /// 不是两条——默认 `dash_move` 循环、逐帧 `DdPrimitiveDash.Update`、冲撞 `TraversalRuntime.ExecuteCharge`、
        /// 位移解算 `TraversalRuntime.ResolveDisplacementTarget`，四路都按 `step.Blocked ⇒ break` 收口
        /// （逐帧路的字面写法是 `if (step.Blocked) { stopped = true; break; }`，语义同 break）。
        /// 判据全部是 Core 纯函数（xUnit 直测），本函数只负责「取真值」：
        /// <list type="bullet">
        /// <item>域门：<see cref="SkillDashPhysicsRules.IsDomainCrossing"/> —— 原版 `Character.InInterior(pos)` 就是
        ///   `pos.y &gt; 3000`（地牢内部件整体抬到该偏移域），跨过之后地面/墙体射线换了一套坐标系；</item>
        /// <item>水面门：<see cref="SkillDashPhysicsRules.IsUnderwaterLanding"/> —— 原版膝深 0.4m。
        ///   **起点已在深水里 ⇒ 本步放行**（与 `ResolveSafeGroundedDestination` 的 `waterGate` 同语义：
        ///   游泳中释放冲刺不能被自己钉在原地，这是「缺省=旧行为」的必要条件）。</item>
        /// </list>
        /// R3-c-r4 入参口径统一（此前同一判据存在两种取值 = 同语义断环隐患）：
        /// <list type="bullet">
        /// <item>**落点侧统一取地面真值**：<paramref name="landingGroundY"/> = 贴地射线命中点 `groundHit.point.y`，
        ///   与 `ResolveSafeGroundedDestination` 传 `groundHit.point.y` 完全同口径；**不是**吸附后的 `candidate.y`
        ///   （那含 `+0.05f` 防穿地抬升，用它判水等于给水面门偷偷放宽 5cm——0.4~0.45m 深的水沟会一边拦一边放）。</item>
        /// <item>**域门侧两边严格等价**：跨域立即拦 ⇒ `currentPos` 的域永不翻转，逐步判 == 用起点判。</item>
        /// <item>**起点侧也喂地面真值**（R3-c-r5/N1 修：r4 只统一了落点侧，起点侧仍取 `currentPos.y`，而步 2 起的
        ///   `currentPos` 是上一步已接受的落点 `y = groundHit.point.y + 0.05f`（含同一个 +5cm 抬升）⇒ 涉水站位
        ///   水深恰在 0.40~0.45m 带内时，步 1 判「已在深水」放行、步 2 起判 0.37m「非深水」而截断 ≈1 步（r4 自引入）。
        ///   现取 `startGroundY` = 当前站位脚下**同一发贴地射线的命中点 y**：首步 = 调用方起点地面高，后续步 =
        ///   上一步落点地面高（= 上一步的 `groundHit.point.y`；同 x/z / 同 mask / 同帧静态几何 ⇒ 逐值相同），
        ///   语义等价于「调用方逐趟维护 `lastGroundY`」而不必改 4 条调用路径的签名（`TraversalRuntime` 零改动）。
        ///   只在「站在那块地面上」时才用地面真值（`|站位 y − 脚下地面 y| ≤ StartGroundSnapMeters=0.1m`，容差覆盖
        ///   0.05m 抬升 + 体表微沉/微起伏）：射线未命中（虚空）或站位明显高于脚下地面（悬空 / 下落中 / 游泳漂浮）
        ///   ⇒ 退回 `currentPos.y` = 落点吸附的 `startPos.y` 口径（这条兜底把「起点悬空时比落点吸附更宽松」的分岔
        ///   一并关掉：脚下是深水不等于人已在水里）。</item>
        /// <item>**与落点吸附对齐到哪一格**：`ResolveSafeGroundedDestination` 取循环不变的 `startPos.y` 作 `waterGate`，
        ///   本函数取「逐步脚下地面真值」⇒ 唯一可观察分岔：一次冲刺内「水里起步 → 先踏上岸 → 又落回深水」（此时本函数的
        ///   起点侧看的是岸 = 干，于是拦；落点吸附整趟闸门关闭而放行）。其余场景（干地起步 / 水里起步 / 干地落点 /
        ///   0.40~0.45m 涉水带 / 悬空起步）两路真值一致 —— 带内涉水起步**整趟放行** = 与落点吸附一致。
        ///   边界真值表见 `TraversalLandingSafetyTests.R3cR5_*`。</item>
        /// <item>返回值刻意压成单 bool：跨域与落水在 4 条调用路径上走**同一**拦截口径（`Blocked=true` +
        ///   停在上一个安全点 + `break`），与 `ResolveSafeGroundedDestination` 两道门各自 `break` 等价。</item>
        /// </list>
        /// 成本：干地每步只多一次 `TraversalRuntime.ResolveWaterSurface`（其内部一次原版取水调用），
        /// 与前单落点吸附每步一次同量级；逐帧组件每帧只走 1~2 步。只有**落点已判在水下**的步才多一发起点侧
        /// 向下射线（干地 / 无水 / 抬升前的早退分支不发），故新增开销落在水面附近而非全量步进。
        /// </summary>
        private static bool IsLandingUnsafe(
            Vector3 currentPos, Vector3 candidate, float landingGroundY, int groundMask)
        {
            if (SkillDashPhysicsRules.IsDomainCrossing(
                    Character.InInterior(currentPos), Character.InInterior(candidate)))
            {
                return true;
            }

            // 干地落点直接放行：不浪费一次起点取水（逐帧路径下这能省一半开销）。
            // R3-c-r4：水位判定喂 `landingGroundY`（地面真值，与 ResolveSafeGroundedDestination 同口径），
            // 不再喂吸附后的 candidate.y（含 +0.05f 抬升 = 偷偷给水面门放宽 5cm）。
            if (!SkillDashPhysicsRules.IsUnderwaterLanding(landingGroundY, TraversalRuntime.ResolveWaterSurface(candidate)))
            {
                return false;
            }

            // 起点侧（与 waterGate 同组合，仅短路顺序不同：先判便宜的落点）：起点已在深水 ⇒ 整道门关闭。
            // R3-c-r5/N1：喂「当前站位脚下地面真值」而不是 currentPos.y —— 步 2 起 currentPos 是上一步已接受的落点
            // （y = groundHit.point.y + 0.05f），拿它判水会把 0.40~0.45m 涉水带误判成「非深水」而截断（见 XML 注释）。
            // 同一发贴地射线的口径（GroundProbeUp / GroundProbeDistance / mask 全部复用）；射线未命中（虚空）或站位
            // 明显离地（> StartGroundSnapMeters：悬空 / 下落 / 游泳漂浮）⇒ 退回站位 y（= 落点吸附的 startPos.y 口径）。
            float startGroundY = currentPos.y;
            if (Physics.Raycast(
                    currentPos + Vector3.up * SkillDashPhysicsRules.GroundProbeUp,
                    Vector3.down,
                    out RaycastHit startHit,
                    SkillDashPhysicsRules.GroundProbeDistance,
                    groundMask,
                    QueryTriggerInteraction.Ignore)
                && Mathf.Abs(currentPos.y - startHit.point.y) <= StartGroundSnapMeters)
            {
                startGroundY = startHit.point.y;
            }

            return !SkillDashPhysicsRules.IsUnderwaterLanding(
                startGroundY, TraversalRuntime.ResolveWaterSurface(currentPos));
        }

        public static void MoveCharacterSafely(Character caster, Vector3 dest)
        {
            if (caster == null) return;
            caster.transform.position = dest;
            try
            {
                var rb = BodyField != null ? BodyField.GetValue(caster) as Rigidbody : null;
                if (rb != null)
                {
                    rb.position = dest;
                    rb.linearVelocity = Vector3.zero;
                }
                caster.SetMoveDir(Vector3.zero);
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[DashSweep] MoveCharacterSafely failed: " + e.Message);
                }
            }
        }

        internal static void ApplyDashPayloads(
            SkillExecutionContext ctx,
            Vector3 startPos,
            Vector3 endPos,
            Vector3 dir,
            float movedDistance,
            Character collidedEnemy)
        {
            if (ctx == null || ctx.Caster == null) return;
            TargetingPlan t = ctx.Plan.Targeting;

            if (t.Kind == SkillTargeting.Self)
            {
                SkillPayloadExecutor.ExecutePayloads(ctx, new Character[] { ctx.Caster }, endPos, 1f);
                return;
            }

            if (t.Kind == SkillTargeting.EnemyLine)
            {
                float actualLen = Mathf.Clamp(movedDistance + 1.0f, 1.0f, Mathf.Max(1.0f, t.Length * ctx.RadiusMultiplier));
                var linePlan = new TargetingPlan(
                    SkillTargeting.EnemyLine, 0f, 0f, false, 0f, actualLen, t.Width);
                SkillTargetSelection sel = SkillTargetProvider.SelectTargets(
                    ctx.Caster, linePlan, 1f, startPos, dir, endPos);
                var list = new List<Character>(sel.Characters);
                if (collidedEnemy != null && SkillTargetSnapshot.IsHostileEnemy(ctx.Caster, collidedEnemy) && !list.Contains(collidedEnemy))
                {
                    list.Add(collidedEnemy);
                }
                SkillPayloadExecutor.ExecutePayloads(ctx, list, endPos, 1f);
                return;
            }

            if (t.Kind == SkillTargeting.WorldTerrain)
            {
                var sphereSel = new SkillTargetSelection(
                    Array.Empty<Character>(), Array.Empty<Character>(), Array.Empty<Character>(),
                    true, endPos, t.Radius * ctx.RadiusMultiplier, endPos);
                ctx.Selection = sphereSel;
                SkillPayloadExecutor.ExecutePayloads(ctx, Array.Empty<Character>(), endPos, 1f);
                return;
            }

            SkillTargetSelection endSel = SkillTargetProvider.SelectTargets(
                ctx.Caster, t, ctx.RadiusMultiplier, endPos, dir, endPos);
            var endList = new List<Character>(endSel.Characters);
            if (collidedEnemy != null && SkillTargetSnapshot.IsHostileEnemy(ctx.Caster, collidedEnemy) && !endList.Contains(collidedEnemy))
            {
                endList.Add(collidedEnemy);
            }
            SkillPayloadExecutor.ExecutePayloads(ctx, endList, endPos, 1f);
        }
    }

    /// <summary>逐帧物理碰撞前冲组件（当 `dash_move` 显式配置了 `speed` 时启用）。</summary>
    public sealed class DdPrimitiveDash : MonoBehaviour
    {
        private SkillExecutionContext _ctx;
        private Vector3 _dir;
        private Vector3 _startPos;
        private float _remainingDist;
        private float _totalMoved;
        private float _speed;
        private Character _collidedEnemy;
        private float _expireAt;

        public void Init(SkillExecutionContext ctx, Vector3 dir, float maxDist, float speed)
        {
            _ctx = ctx;
            _dir = dir;
            _startPos = ctx.Origin;
            _remainingDist = maxDist;
            _speed = Mathf.Max(5f, speed);
            _expireAt = Time.time + (maxDist / _speed) + 0.5f;
            SkillSystem.SpawnVfx("fx_backstab", _startPos + Vector3.up * 1f);
        }

        void Update()
        {
            if (_ctx == null || _ctx.Caster == null || _ctx.Caster.IsDead() || Time.time > _expireAt || _remainingDist <= 0.01f)
            {
                Finish();
                return;
            }

            float frameDist = Mathf.Min(_remainingDist, _speed * Time.deltaTime);
            int subSteps = SkillDashPhysicsRules.ComputeStepCount(frameDist);
            float subDist = frameDist / subSteps;
            Vector3 cur = _ctx.Caster.transform.position;
            bool stopped = false;

            for (int i = 0; i < subSteps; i++)
            {
                SkillDashSweep.StepOutcome step = SkillDashSweep.TryAdvanceStep(_ctx.Caster, cur, _dir, subDist);
                cur = step.EndPosition;
                _totalMoved += step.MovedDistance;
                _remainingDist -= step.MovedDistance;
                if (step.HitCharacter != null) _collidedEnemy = step.HitCharacter;
                if (step.Blocked)
                {
                    stopped = true;
                    break;
                }
            }

            SkillDashSweep.MoveCharacterSafely(_ctx.Caster, cur);

            if (stopped || _remainingDist <= 0.01f)
            {
                Finish();
            }
        }

        private void Finish()
        {
            if (_ctx != null && _ctx.Caster != null)
            {
                Vector3 endPos = _ctx.Caster.transform.position;
                SkillSystem.SpawnVfx("fx_crit", endPos + Vector3.up * 0.9f);
                // 联机表现 C · Wave 2（批 D，decisions §10#2）：逐帧 dash 在 Finish 发一包（起点远端滞后 ≤0.5s 属接受）
                RemoteCastFxRuntime.SendDashTrail(_ctx.Caster, _ctx.Plan != null ? _ctx.Plan.SkillId : "",
                    _startPos + Vector3.up * 1f, endPos + Vector3.up * 0.9f);
                SkillDashSweep.ApplyDashPayloads(_ctx, _startPos, endPos, _dir, _totalMoved, _collidedEnemy);
                // M8-13b2：逐帧 dash 同样在「收尾（真正走完）时」报一笔事后审计（只报一次，不是每帧）
                CoopSyncManager.ReportDashAudit(_ctx.Caster as Player, _startPos, endPos, _ctx.Plan.SkillId);
            }
            Destroy(gameObject);
        }
    }
}
