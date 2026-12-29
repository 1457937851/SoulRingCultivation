using System;
using System.Collections.Generic;
using UnityEngine;

namespace DouluoDalu
{
    /// <summary>
    /// 单次选敌快照：只调用一次 <see cref="Character.GetAllCharacters"/>，
    /// 统一转成 Core 候选结构并维护 InstanceID → Character 映射。
    /// </summary>
    public sealed class SkillTargetSnapshot
    {
        public readonly List<TargetCandidate> Candidates;
        private readonly Dictionary<int, Character> _byId;

        private SkillTargetSnapshot(List<TargetCandidate> candidates, Dictionary<int, Character> byId)
        {
            Candidates = candidates;
            _byId = byId;
        }

        public static SkillTargetSnapshot Capture(Character caster)
        {
            var all = Character.GetAllCharacters();
            int cap = all != null ? all.Count : 0;
            var candidates = new List<TargetCandidate>(cap);
            var byId = new Dictionary<int, Character>(cap);
            bool casterPvp = caster != null && caster.IsPVPEnabled();

            if (all != null)
            {
                for (int i = 0; i < all.Count; i++)
                {
                    var c = all[i];
                    if (c == null || c.IsDead()) continue;

                    int id = c.GetInstanceID();
                    if (byId.ContainsKey(id)) continue;

                    bool isEnemy;
                    bool isFriendly;
                    bool isTamed;
                    Classify(caster, casterPvp, c, out isEnemy, out isFriendly, out isTamed);
                    // M8-06 G6 修复：驯服生物是第三类候选，**不得在快照层被丢**；
                    // 选不选它由 Core 的 creature_filter 决定（auto = 旧敌/友两分 ⇒ 基线零变化，
                    // 仅 tamed/all 可选中）。放行规则单源在 TargetAdmission（xUnit 锁定）。
                    if (!TargetAdmission.Admit(isEnemy, isFriendly, isTamed)) continue;

                    Vector3 p = c.transform.position;
                    bool isPlayer = c is Player;
                    float hp = c.GetHealthPercentage();
                    if (hp < 0f) hp = 0f;
                    if (hp > 1f) hp = 1f;
                    byId[id] = c;
                    candidates.Add(new TargetCandidate(
                        id, new DdVec3(p.x, p.y, p.z), isEnemy, isFriendly, isPlayer, isTamed, hp, c.GetLevel(),
                        MapFaction(c.GetFaction())));
                }
            }

            return new SkillTargetSnapshot(candidates, byId);
        }

        public bool TryGetCharacter(int id, out Character c)
        {
            return _byId.TryGetValue(id, out c) && c != null && !c.IsDead();
        }

        public static bool IsHostileEnemy(Character caster, Character target)
        {
            if (target == null || target.IsDead()) return false;
            if (caster != null && target == caster) return false;
            if (target is Player other)
            {
                // M8-14（魂技友伤总开关）：玩家敌我判定走 PvpRules 单源（开关关 = 全员友军）；
                // 生物不受开关影响（IsTamed 口径不变）。
                return PvpRules.AreHostile(caster != null && caster.IsPVPEnabled(), other.IsPVPEnabled(), SkillGovernanceConfig.SkillFriendlyFireEnabled());
            }
            return !target.IsTamed();
        }

        public static bool IsFriendlyTarget(Character caster, Character target)
        {
            if (target == null || target.IsDead()) return false;
            if (caster != null && target == caster) return true;
            if (target is Player other)
            {
                bool casterPvp = caster != null && caster.IsPVPEnabled();
                return PvpRules.AreFriendly(casterPvp, other.IsPVPEnabled(), SkillGovernanceConfig.SkillFriendlyFireEnabled());
            }
            return false;
        }

        private static void Classify(Character caster, bool casterPvp, Character target, out bool isEnemy, out bool isFriendly, out bool isTamed)
        {
            isTamed = false;
            if (caster != null && target == caster)
            {
                isEnemy = false;
                isFriendly = true;
                return;
            }
            if (target is Player other)
            {
                // 单开 PvP 第三态保留：isEnemy/isFriendly 都 false（TargetAdmission 排除单开玩家，与 06 基线逐位一致）
                isFriendly = PvpRules.AreFriendly(casterPvp, other.IsPVPEnabled(), SkillGovernanceConfig.SkillFriendlyFireEnabled());
                isEnemy = PvpRules.AreHostile(casterPvp, other.IsPVPEnabled(), SkillGovernanceConfig.SkillFriendlyFireEnabled());
                return;
            }
            isFriendly = false;
            // G6：驯服生物既非友非敌，单独一类（旧口径在此被 !enemy && !friendly 丢弃）
            isTamed = target.IsTamed();
            isEnemy = !isTamed;
        }

        /// <summary>
        /// 原版派系 → Core 镜像（M8-R4-a/C26）。**全工程唯一引用 `Character.Faction` 的地方**
        /// （xUnit 源码锁）：新增派系必须同时改这里与 `Core/DdCreatureFaction`+`SkillCreatureFactionRules.Words`。
        /// 取值走 `Character.GetFaction()`（原版 public 取子，不直接读字段，避免旁路），
        /// 未知成员一律回 `None`（= 派系词选不到，不静默归到某个真派系）。
        /// </summary>
        public static DdCreatureFaction MapFaction(Character.Faction faction)
        {
            switch (faction)
            {
                case Character.Faction.Players: return DdCreatureFaction.Players;
                case Character.Faction.AnimalsVeg: return DdCreatureFaction.AnimalsVeg;
                case Character.Faction.ForestMonsters: return DdCreatureFaction.ForestMonsters;
                case Character.Faction.Undead: return DdCreatureFaction.Undead;
                case Character.Faction.Demon: return DdCreatureFaction.Demon;
                case Character.Faction.MountainMonsters: return DdCreatureFaction.MountainMonsters;
                case Character.Faction.SeaMonsters: return DdCreatureFaction.SeaMonsters;
                case Character.Faction.PlainsMonsters: return DdCreatureFaction.PlainsMonsters;
                case Character.Faction.Boss: return DdCreatureFaction.Boss;
                case Character.Faction.MistlandsMonsters: return DdCreatureFaction.MistlandsMonsters;
                case Character.Faction.Dverger: return DdCreatureFaction.Dverger;
                case Character.Faction.PlayerSpawned: return DdCreatureFaction.PlayerSpawned;
                case Character.Faction.TrainingDummy: return DdCreatureFaction.TrainingDummy;
                case Character.Faction.DeepNorth: return DdCreatureFaction.DeepNorth;
                default: return DdCreatureFaction.None;
            }
        }
    }

    /// <summary>一次宿主层选敌/地形查询的结果包。</summary>
    public sealed class SkillTargetSelection
    {
        public readonly IReadOnlyList<Character> Characters;
        public readonly IReadOnlyList<Character> EnemyCharacters;
        public readonly IReadOnlyList<Character> FriendlyCharacters;
        public readonly bool IsSphereQuery;
        public readonly Vector3 SphereCenter;
        public readonly float SphereRadius;
        public readonly Vector3 AimPoint;
        /// <summary>
        /// 为什么没选到目标（人话，空 = 无此情况）：超距拒绝 / 环境不符。
        /// 仅做**信息携带**，真正的提示出口归 08 单统一失败反馈（G14④）；不在这里 ShowMsg。
        /// </summary>
        public readonly string BlockedReason;
        /// <summary>本次选点是否被静默钳进射程（旧行为保留，现在可回显，G14③）。</summary>
        public readonly bool WasClamped;
        /// <summary>
        /// C27：本次落点是否因**跨域**（地牢/室内域 y&gt;3000 ↔ 室外）被吸附回施法者自身。
        /// 同 <see cref="BlockedReason"/> 一样本层只做**信息携带**（真实提示出口归 21 单瞄准反馈），
        /// 端内取证靠本字段与 `[TargetProvider]` 的 LogDebug。
        /// </summary>
        public readonly bool WasDomainSnapped;

        public SkillTargetSelection(
            IReadOnlyList<Character> characters,
            IReadOnlyList<Character> enemyCharacters,
            IReadOnlyList<Character> friendlyCharacters,
            bool isSphereQuery,
            Vector3 sphereCenter,
            float sphereRadius,
            Vector3 aimPoint,
            string blockedReason = "",
            bool wasClamped = false,
            bool wasDomainSnapped = false)
        {
            Characters = characters ?? Array.Empty<Character>();
            EnemyCharacters = enemyCharacters ?? Array.Empty<Character>();
            FriendlyCharacters = friendlyCharacters ?? Array.Empty<Character>();
            IsSphereQuery = isSphereQuery;
            SphereCenter = sphereCenter;
            SphereRadius = sphereRadius;
            AimPoint = aimPoint;
            BlockedReason = blockedReason ?? "";
            WasClamped = wasClamped;
            WasDomainSnapped = wasDomainSnapped;
        }

        /// <summary>没有选到任何角色（球形查询也不算）。</summary>
        public bool IsEmpty
        {
            get { return Characters.Count == 0 && !IsSphereQuery; }
        }
    }

    /// <summary>
    /// 宿主几何与地形查询桥：封装一次 <see cref="Character.GetAllCharacters"/> 快照并喂给 Core
    /// <see cref="SkillTargetQuery"/>；`world_terrain` 严格走 `Physics.OverlapSphere`。
    /// </summary>
    public static class SkillTargetProvider
    {
        public static Vector3 ResolveAimPoint(Player caster)
        {
            return SkillProjectiles.AimPoint(caster);
        }

        /// <summary>
        /// 批 3 · P1-16：本次施放的**主目标**（选区里的第一个敌方角色；无选区 / 空集 ⇒ null）。
        /// 唯一读法 = `ctx.Selection.EnemyCharacters[0]`（与 Player/RangeVfx 等既有调用点同源）；
        /// 本方法不另造选敌口径，只把“已选好的第一个人”公开成一个可复用单源（P1-16 与将来调用方共用）。
        /// 注：`TraversalRuntime.PrimaryTarget` 是 private（m10），本方法不转调它、也不把它改公开。
        /// </summary>
        public static Character PrimaryEnemyOf(SkillExecutionContext ctx)
        {
            if (ctx == null || ctx.Selection == null) return null;
            IReadOnlyList<Character> enemies = ctx.Selection.EnemyCharacters;
            return enemies != null && enemies.Count > 0 ? enemies[0] : null;
        }

        // ============================================================================================
        // G1 地图远程选点：值的来源承载（refine#4 P0-A 修的“空门”）
        //
        // 闸门原判：7 个 SelectTargets 调用点无一处传 mapPoint ⇒ useMapPoint 恒 false ⇒ Core 的
        // map_point 分支不可达。现在：
        //   · 值由本类的 s_mapPoint 承载（**唯一写入口** SetMapPoint，21 单选点 UI / 控制台一行接上即可）；
        //   · 选目标路径的调用点（Runner 施放快照 / Channel 引导重查 / Components 波次选敌）递进
        //     ResolveMapPoint(...) 的结果 —— 声明了 map_point 的技能才拿得到值（其余恒 null，零变化）；
        //   · 走廊/砸震/终点落点类查询（Components:1261/1282、TraversalRuntime:889/900）**不递**地图点：
        //     它们问的是“这条走廊里/这个落点周围有谁”，跟“我在哪张地图上点的目标”无关。
        // ============================================================================================

        private static Vector3? s_mapPoint;

        /// <summary>
        /// 写入/清除“当前地图选点”（<paramref name="point"/> 传 null 即清除）。
        /// 这是地图选点值的**唯一入口**：21 单选点 UI 确认后调本方法；未设置 = 关（旧行为）。
        /// </summary>
        public static void SetMapPoint(Vector3? point)
        {
            s_mapPoint = point;
        }

        /// <summary>当前是否已设置地图选点（调试/回显用）。</summary>
        public static bool HasMapPoint { get { return s_mapPoint.HasValue; } }

        /// <summary>
        /// 当前地图选点的**只读回显**（<c>null</c> = 未设置）。仅供探针/命令/提示读取，
        /// **写入仍然只走 <see cref="SetMapPoint"/>**（单一写入口不变）。
        /// </summary>
        public static Vector3? MapPoint { get { return s_mapPoint; } }

        /// <summary>
        /// 给选目标调用点用：技能声明了 `map_point=1` 且确有地图选点 → 返回该点；否则 null
        /// （= 走相机落点，逐字节旧行为）。判定与 Core 共用 <see cref="SkillMapPointRules.ShouldUseMapPoint"/>。
        /// </summary>
        public static Vector3? ResolveMapPoint(TargetingPlan targeting)
        {
            if (targeting == null) return null;
            return SkillMapPointRules.ShouldUseMapPoint(targeting.MapPoint, s_mapPoint.HasValue) ? s_mapPoint : null;
        }

        /// <summary>世界状态切换时清空地图选点（退出世界/换角色），避免把上局选点带过去。</summary>
        public static void ResetMapPoint()
        {
            s_mapPoint = null;
        }

        /// <summary>
        /// 选敌（含 M8-06 扩展）：环形内径 / 中心点三态 / 排序策略 / 类别掩码 / 视线遮挡 / 高度差 /
        /// 地图选点 / 超距行为 / 环境闸。**所有扩展键缺省 = 旧行为**；
        /// `mapPoint` 不传也等价于旧调用（新增参数全部可选）。
        /// </summary>
        public static SkillTargetSelection SelectTargets(
            Player caster,
            TargetingPlan targeting,
            float radiusMultiplier = 1f,
            Vector3? overrideOrigin = null,
            Vector3? overrideForward = null,
            Vector3? overridePoint = null,
            SkillTargetSnapshot existingSnapshot = null,
            Vector3? mapPoint = null)
        {
            if (caster == null || targeting == null)
            {
                return new SkillTargetSelection(
                    Array.Empty<Character>(), Array.Empty<Character>(), Array.Empty<Character>(),
                    false, Vector3.zero, 0f, Vector3.zero);
            }

            Vector3 origin = overrideOrigin ?? caster.transform.position;
            Vector3 forward = overrideForward ?? caster.transform.forward;
            // G1 地图远程选点：**只有技能声明了 map_point=1 才认地图点**（否则一律相机落点/显式给点），
            // 选点 UI 交互归 21 单；本层只消费结果并把它递进 Core 的点源解析（ResolvePointSource 二次把关）。
            bool useMapPoint = SkillMapPointRules.ShouldUseMapPoint(targeting.MapPoint, mapPoint.HasValue);
            Vector3 aimPoint = useMapPoint
                ? mapPoint.Value
                : (overridePoint ?? ResolveAimPoint(caster));

            // legacy 退役批·R2：G46 environment 机制删除 ⇒ 无环境门（= 未声明环境条件的旧行为）。

            // C27 落点域闸：相机射线（或地图点/显式给点）落到**另一个域**时吸附回自身。
            // 判据单源：`Character.InInterior(pos)` 原版就是 `pos.y > 3000f`（室内/地牢实例被整体抬到 y>3000），
            // 跨域比较复用 C31 的 `SkillDashPhysicsRules.IsDomainCrossing`（`SkillAimDomainRules` 内部转调，
            // 本文件禁写第二份阈值）。同域（正常游玩的全部情形）= 原样返回，旧行为逐字节不变。
            bool domainSnapped;
            DdVec3 resolvedAim = SkillAimDomainRules.Resolve(
                Character.InInterior(origin),
                Character.InInterior(aimPoint),
                new DdVec3(origin.x, origin.y, origin.z),
                new DdVec3(aimPoint.x, aimPoint.y, aimPoint.z),
                out domainSnapped);
            if (domainSnapped)
            {
                aimPoint = new Vector3(resolvedAim.X, resolvedAim.Y, resolvedAim.Z);
                // debug 级别才输出，不污染常规日志（端内取证：地牢内选外点应看到这一行）
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogDebug("[TargetProvider] 落点跨域（地牢/室内 y>3000 域），已吸附到施法者自身");
                }
            }

            float maxRange = targeting.Range * Mathf.Max(0.1f, radiusMultiplier);
            bool clamped = false;
            if (targeting.HasOverRange && maxRange > 0f)
            {
                // G14③ 超距：显式声明才改行为
                float dist = HorizontalDistance(origin, aimPoint);
                if (dist > maxRange && dist > 1e-4f)
                {
                    if (targeting.OverRange == SkillOverRangeMode.Reject)
                    {
                        return new SkillTargetSelection(
                            Array.Empty<Character>(), Array.Empty<Character>(), Array.Empty<Character>(),
                            false, origin, 0f, aimPoint,
                            "距离太远：选点超出射程 " + Mathf.RoundToInt(maxRange) + " 米",
                            false, domainSnapped);
                    }
                    aimPoint = ClampToRange(origin, aimPoint, maxRange);
                    clamped = true;
                }
            }
            else if (targeting.Kind == SkillTargeting.EnemyCirclePoint && overridePoint == null && targeting.Range > 0f)
            {
                // 旧行为（逐字节不变）：点选派心静默钳进射程；现在额外记录 WasClamped 供回显
                float dist = HorizontalDistance(origin, aimPoint);
                if (dist > maxRange && dist > 1e-4f)
                {
                    aimPoint = ClampToRange(origin, aimPoint, maxRange);
                    clamped = true;
                }
            }

            if (targeting.Kind == SkillTargeting.Self)
            {
                var selfList = caster.IsDead() ? Array.Empty<Character>() : new Character[] { caster };
                return new SkillTargetSelection(
                    selfList, Array.Empty<Character>(), selfList,
                    false, origin, 0f, aimPoint, "", false, domainSnapped);
            }

            TargetingPlan scaledPlan = ScalePlan(targeting, radiusMultiplier);
            SkillTargetSnapshot snapshot = existingSnapshot ?? SkillTargetSnapshot.Capture(caster);

            // center=target：以准星所指单位为中心（拿不到 ⇒ 交给 Core 回退到落点）
            bool hasCenterPoint = false;
            DdVec3 centerPoint = DdVec3.Zero;
            if (scaledPlan.Center == SkillTargetCenterMode.Target)
            {
                Character centerTarget = caster.GetHoverCreature();
                if (centerTarget != null)
                {
                    Vector3 cp = centerTarget.transform.position;
                    centerPoint = new DdVec3(cp.x, cp.y, cp.z);
                    hasCenterPoint = true;
                }
            }

            Func<DdVec3, DdVec3, bool> probe = null;
            if (scaledPlan.UsesLineOfSight) probe = (from, to) => HasLineOfSight(caster, from, to);

            var input = new TargetQueryInput(
                hasCenterPoint,
                centerPoint,
                probe,
                useMapPoint,
                useMapPoint ? new DdVec3(aimPoint.x, aimPoint.y, aimPoint.z) : DdVec3.Zero);

            TargetQueryResult coreResult = SkillTargetQuery.Select(
                scaledPlan,
                new DdVec3(origin.x, origin.y, origin.z),
                new DdVec3(forward.x, forward.y, forward.z),
                new DdVec3(aimPoint.x, aimPoint.y, aimPoint.z),
                snapshot.Candidates,
                input);

            var allSelected = new List<Character>(coreResult.Ids.Count);
            var enemies = new List<Character>();
            var friendlies = new List<Character>();

            for (int i = 0; i < coreResult.Ids.Count; i++)
            {
                Character ch;
                if (!snapshot.TryGetCharacter(coreResult.Ids[i], out ch)) continue;
                allSelected.Add(ch);
                if (SkillTargetSnapshot.IsFriendlyTarget(caster, ch))
                {
                    friendlies.Add(ch);
                }
                else if (SkillTargetSnapshot.IsHostileEnemy(caster, ch))
                {
                    enemies.Add(ch);
                }
            }

            Vector3 sphereCenter = coreResult.IsSphereQuery
                ? new Vector3(coreResult.SphereCenter.X, coreResult.SphereCenter.Y, coreResult.SphereCenter.Z)
                : (targeting.Kind == SkillTargeting.EnemyCirclePoint ? aimPoint : origin);

            return new SkillTargetSelection(
                allSelected,
                enemies,
                friendlies,
                coreResult.IsSphereQuery,
                sphereCenter,
                coreResult.IsSphereQuery ? coreResult.SphereRadius : scaledPlan.Radius,
                aimPoint,
                "",
                clamped,
                domainSnapped);
        }

        /// <summary>在指定球心与半径内收集敌方与友方（单次快照）。</summary>
        public static SkillTargetSelection QuerySphereCharacters(Player caster, Vector3 center, float radius)
        {
            if (caster == null || radius <= 0f)
            {
                return new SkillTargetSelection(
                    Array.Empty<Character>(), Array.Empty<Character>(), Array.Empty<Character>(),
                    false, center, 0f, center);
            }

            SkillTargetSnapshot snapshot = SkillTargetSnapshot.Capture(caster);
            var centerDd = new DdVec3(center.x, center.y, center.z);
            var all = new List<Character>();
            var enemies = new List<Character>();
            var friendlies = new List<Character>();

            for (int i = 0; i < snapshot.Candidates.Count; i++)
            {
                TargetCandidate cand = snapshot.Candidates[i];
                if (DdVec3.HorizontalDistance(centerDd, cand.Position) > radius) continue;
                // G6：快照现在带驯服第三类，但球形查询的调用方（溅射/区域/盟友分担）都按旧敌/友口径造伤，
                // 这里继续不把驯服生物放进 all/enemies/friendlies —— **基线零变化**；
                // 驯服选择只走 SelectTargets + creature_filter=tamed/all 的正规选敌通道。
                if (!cand.IsEnemy && !cand.IsFriendlyNonPvp) continue;
                Character ch;
                if (!snapshot.TryGetCharacter(cand.Id, out ch)) continue;
                all.Add(ch);
                if (cand.IsFriendlyNonPvp) friendlies.Add(ch);
                else if (cand.IsEnemy) enemies.Add(ch);
            }

            return new SkillTargetSelection(all, enemies, friendlies, false, center, radius, center);
        }

        /// <summary>
        /// `world_terrain` / `break_terrain` 唯一物理球形地形破坏桥：
        /// 严格使用 <see cref="Physics.OverlapSphere"/> + <see cref="HashSet{T}"/> 去重（绝不做场景全扫描），
        /// 覆盖 `MineRock5` / `MineRock` / `Destructible` / `TreeBase` / `TreeLog`。
        /// </summary>
        public static int DamageTerrain(Player player, Vector3 center, float radius, float damage, string damageTypeRaw = null, SkillTerrainMask mask = SkillTerrainMask.All)
        {
            // B 波 B1 落点 0（审察 M11）：整段包 `SkillHitScope.Enter()`。
            // 为什么必须：`ExecuteBreakTerrain` 不包 scope，而 `SkillHitScope.Enter` 全仓只在角色伤害环里
            // ⇒ 今天 `SkillHitScope.IsActive` 对 break_terrain 路径**恒假**；本段见实后，
            // ① 地形伤害期间赋能/2 号增伤钩子会早退（破土伤害不当「一次命中」），
            // ② B1 地形特攻前缀也早退（T6：技能自带的 5000 点破土伤害不再乘倍）。
            // 为什么包在本方法而不是两个调用方：这里是地形伤害的**单源**（`ExecuteBreakTerrain` 与
            // `WorldHookRuntime.HandleW15` 的震碎同一个入口）；包在此处两边自动同质，不会漏一边。
            // 代价：scope 是 AsyncLocal<int> 计数（`src/Core/SkillHitScope.cs`），零分配；多层嵌套只加减计数。
            using (SkillHitScope.Enter())
            {
                int n = 0;
                try
                {
                    float safeRadius = Mathf.Max(0.5f, radius);
                    float safeDmg = Mathf.Max(1f, damage);
                    string normType = string.IsNullOrEmpty(damageTypeRaw) ? "" : damageTypeRaw.Trim().ToLowerInvariant();
                    var visited = new HashSet<int>();
                    // G9 类别掩码：缺省 All = 旧行为（树/石/矿/可破坏物球内全吃）
                    bool allowTree = SkillTerrainMaskRules.Allows(mask, SkillTerrainMask.Tree);
                    bool allowLog = SkillTerrainMaskRules.Allows(mask, SkillTerrainMask.Log);
                    bool allowRockBig = SkillTerrainMaskRules.Allows(mask, SkillTerrainMask.RockBig);
                    bool allowRock = SkillTerrainMaskRules.Allows(mask, SkillTerrainMask.Rock);
                    bool allowDestructible = SkillTerrainMaskRules.Allows(mask, SkillTerrainMask.Destructible);
                    var cols = Physics.OverlapSphere(center, safeRadius);
                    if (cols == null) return 0;

                    for (int i = 0; i < cols.Length; i++)
                    {
                        var col = cols[i];
                        if (col == null) continue;

                        var tree = col.GetComponentInParent<TreeBase>();
                        if (tree != null && allowTree && visited.Add(tree.GetInstanceID()))
                        {
                            if (tree.GetComponent<ZNetView>() != null)
                            {
                                var hit = BuildTerrainHit(player, center, tree.transform.position + Vector3.up * 1f, safeDmg, normType, "chop");
                                tree.Damage(hit);
                                n++;
                            }
                            continue;
                        }

                        var treeLog = col.GetComponentInParent<TreeLog>();
                        if (treeLog != null && allowLog && visited.Add(treeLog.GetInstanceID()))
                        {
                            var nvLog = treeLog.GetComponent<ZNetView>();
                            if (nvLog == null || nvLog.IsValid())
                            {
                                var hit = BuildTerrainHit(player, center, treeLog.transform.position + Vector3.up * 0.6f, safeDmg, normType, "chop");
                                treeLog.Damage(hit);
                                n++;
                            }
                            continue;
                        }

                        var rock5 = col.GetComponentInParent<MineRock5>();
                        if (rock5 != null && allowRockBig && visited.Add(rock5.GetInstanceID()))
                        {
                            var hit = BuildTerrainHit(player, center, rock5.transform.position + Vector3.up * 1f, safeDmg, normType, "pickaxe");
                            rock5.Damage(hit);
                            n++;
                            continue;
                        }

                        var rock = col.GetComponentInParent<MineRock>();
                        if (rock != null && allowRock && visited.Add(rock.GetInstanceID()))
                        {
                            var hit = BuildTerrainHit(player, center, rock.transform.position + Vector3.up * 1f, safeDmg, normType, "pickaxe");
                            rock.Damage(hit);
                            n++;
                            continue;
                        }

                        var dest = col.GetComponentInParent<Destructible>();
                        if (dest != null && allowDestructible && visited.Add(dest.GetInstanceID()))
                        {
                            var hit = BuildTerrainHit(player, center, dest.transform.position + Vector3.up * 1f, safeDmg, normType, "blunt");
                            dest.Damage(hit);
                            n++;
                        }
                    }
                }
                catch (Exception e)
                {
                    if (DouluoPlugin.Log != null)
                    {
                        DouluoPlugin.Log.LogWarning("[TargetProvider] terrain damage failed: " + e.Message);
                    }
                }
                return n;
            }
        }

        private static HitData BuildTerrainHit(Player player, Vector3 center, Vector3 point, float damage, string overrideType, string defaultType)
        {
            var hit = new HitData();
            string effective = string.IsNullOrEmpty(overrideType) ? defaultType : overrideType;
            switch (effective)
            {
                case "chop": hit.m_damage.m_chop = damage; break;
                case "pickaxe": hit.m_damage.m_pickaxe = damage; break;
                case "slash": hit.m_damage.m_slash = damage; break;
                case "pierce": hit.m_damage.m_pierce = damage; break;
                default: hit.m_damage.m_blunt = damage; break;
            }
            // 同时保留默认材质维度以确保树木/矿脉不会因 type=blunt 等写法而免疫
            if (defaultType == "chop" && hit.m_damage.m_chop <= 0f) hit.m_damage.m_chop = damage;
            else if (defaultType == "pickaxe" && hit.m_damage.m_pickaxe <= 0f) hit.m_damage.m_pickaxe = damage;

            hit.m_toolTier = 100;
            hit.m_point = point;
            Vector3 d = point - center;
            d.y = 0f;
            hit.m_dir = d.sqrMagnitude > 1e-4f ? d.normalized : Vector3.forward;
            hit.m_hitType = HitData.HitType.PlayerHit;
            if (player != null) hit.SetAttacker(player);
            return hit;
        }

        private static TargetingPlan ScalePlan(TargetingPlan p, float mul)
        {
            float m = Mathf.Max(0.1f, mul);
            if (Mathf.Approximately(m, 1f)) return p;
            // M8-06：缩放半径时必须把 06 扩展选项原样带过去，否则高级档被动缩放会把
            // 环形/排序/过滤/时机悄悄丢回旧行为（静默瞒天过海）。
            var options = new TargetingOptions(
                p.Center,
                p.SortBy,
                p.CreatureFilter,
                p.IncludePlayers,
                p.LineOfSight,
                p.MapPoint,
                p.TargetingPhase,
                p.OverRange,
                p.HasOverRange);
            return new TargetingPlan(
                p.Kind,
                p.Radius > 0f ? p.Radius * m : 0f,
                p.Angle,
                p.HasAngle,
                p.Range > 0f ? p.Range * m : 0f,
                p.Length > 0f ? p.Length * m : 0f,
                p.Width > 0f ? p.Width * m : 0f,
                options);
        }

        // ---------------- M8-06 运行时候选/环境/视线/超距 辅助 ----------------

        /// <summary>水平（XZ）距离：与 Core 选敌几何同口径。</summary>
        private static float HorizontalDistance(Vector3 a, Vector3 b)
        {
            float dx = a.x - b.x;
            float dz = a.z - b.z;
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        /// <summary>把选点沿水平方向钳进射程（保留原高度）——旧实现的同口径版本。</summary>
        private static Vector3 ClampToRange(Vector3 origin, Vector3 aimPoint, float maxRange)
        {
            Vector3 delta = aimPoint - origin;
            Vector3 flat = new Vector3(delta.x, 0f, delta.z);
            float dist = flat.magnitude;
            if (dist <= 1e-4f) return aimPoint;
            Vector3 clampedPoint = origin + flat * (maxRange / dist);
            clampedPoint.y = aimPoint.y;
            return clampedPoint;
        }

        /// <summary>
        /// 视线判定（G11 `line_of_sight`）：施法者胸高 → 目标胸腔做 terrain/static_solid/piece Linecast，
        /// 命中角色或遮挡不到 0.6m 均按可见（与 `SkillCombatHelpers.CanSee` 同口径）。
        /// </summary>
        private static bool HasLineOfSight(Player caster, DdVec3 from, DdVec3 to)
        {
            if (caster == null) return true;
            var fromV = new Vector3(from.X, from.Y + 1.5f, from.Z);
            var toV = new Vector3(to.X, to.Y + 1.2f, to.Z);
            RaycastHit hit;
            if (Physics.Linecast(fromV, toV, out hit, LayerMask.GetMask("terrain", "static_solid", "piece")))
            {
                if (hit.collider != null && hit.collider.GetComponentInParent<Character>() != null) return true;
                float all = Vector3.Distance(fromV, toV);
                float hitDist = Vector3.Distance(fromV, hit.point);
                if (hitDist < all - 0.6f) return false;
            }
            return true;
        }



        /// <summary>
        /// G5/D10 选目标时机的宿主入口：返回 true = 本次该重查目标，false = 沿用快照。
        /// 未声明 `targeting_phase` 的技能返回 `legacyDefault`（= 调用点现有行为，零变化）。
        /// 已接线（收口片）：<c>DdPrimitiveChannel.ResolvePulseSelection</c> 的两个查询点——
        /// 引导每 tick（<see cref="SkillTargetMoment.ChannelTick"/>，旧行为=重查）与释放
        /// （<see cref="SkillTargetMoment.Release"/>，旧行为=不重查）；快照复用走 <c>SelectTargets</c> 的
        /// `existingSnapshot` 参数。施放时刻（<see cref="SkillTargetMoment.CastStart"/>）不查询本方法——
        /// 施法路径本身必然先选一次快照，无需再问。
        /// </summary>
        public static bool ShouldRefreshTargets(
            TargetingPlan plan,
            SkillTargetMoment moment,
            bool isFirstChannelTick = false,
            bool legacyDefault = true)
        {
            if (plan == null) return legacyDefault;
            SkillTargetRefreshVerdict verdict = SkillTargetingPhaseRules.Decide(plan.TargetingPhase, moment, isFirstChannelTick);
            if (verdict == SkillTargetRefreshVerdict.Defer) return legacyDefault;
            return verdict == SkillTargetRefreshVerdict.Refresh;
        }
    }
}
