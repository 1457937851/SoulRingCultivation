using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace DouluoDalu
{
    /// <summary>
    /// B 波 · B4：**作物系统 patch 宿主**（范围种植 / 自动整地 + 一键对齐 / 密集生长门）。
    ///
    /// <para><b>三件事，三段搬运</b>：本类只做「取 Unity 真值 → 问 <see cref="CropPatchRules"/> → 落一笔」的搬运，
    /// 一格判别都不自己写。判别侧的变异（步长下限、MaxCells、放行表）因此在离线 xUnit 就能打红，
    /// 端内只剩「搬运有没有接通」这一件观感项。</para>
    ///
    /// <para><b>防刷资源硬门（本片最高危项）</b>：原版 <c>Player.PlacePiece</c> **本身不扣资源**
    /// （扣费在键鼠路径的 <c>ConsumeResources</c>）。范围种植必须自己补这一刀，且顺序钉死为
    /// **先放置成功、后扣种子**——反过来就是「放置失败也扣」（玩家白亏）或「扣了但没种下」（同族）。
    /// 顺序锁在 <c>CropPatchRulesTests</c>（源码字面量 <c>IndexOf</c> 比较），端内再人工核一次。</para>
    ///
    /// <para><b>为什么批量种植不写地形</b>：整地直接用**原版 <c>cultivate</c> piece**（`TerrainModifier` 在
    /// `PlacePiece` 内由 <c>SetTriggerOnPlaced</c> 触发），所以地形改动天然走原版联网链路（ZDO 地形高度图），
    /// 本类零地形 RPC、零自写高度图。这是规格 §3.1 实读结论，也是「不新增换包边界」的前提。</para>
    ///
    /// <para><b>客机边界（拍板 #4）</b>：作物 owner = 种植者，`Plant.UpdateHealth` 在每个客户端都跑，但
    /// **只有 owner 的 <c>m_status</c> 决定它长不长**。所以生长门只对 <c>nview.IsOwner()</c> 的作物写
    /// ⇒ 客机对自己的田生效、对队友的田不生效（队友的光环育不了你的田 = 本轮已拍板接受的边界）。</para>
    /// </summary>
    public static class CropPatchRuntime
    {
        /// <summary>对齐窗口的活状态（单槽：新施覆盖旧；<see cref="AlignmentWindowActive"/> 是唯一读口）。</summary>
        private static bool s_alignActive;
        private static Vector3 s_alignOrigin;
        private static float s_alignYaw;
        private static float s_alignUntil;

        /// <summary>
        /// 「正在执行本模组自己的放置」抑制计数（&gt;0 ⇒ <c>Player.PlacePiece</c> 前缀不吸附）。
        /// 用计数而不是 bool：批量种植里若将来出现嵌套放置（例如整地内部再调一次），bool 会被内层提前清掉。
        /// </summary>
        private static int s_internalPlaceDepth;

        private static GameObject s_cultivatePrefab;
        private static bool s_cultivatePrefabResolved;

        /// <summary>批量种植的结果（宿主与调用方之间唯一的账本，全部为「已发生的事实」）。</summary>
        public struct BulkPlantReport
        {
            /// <summary>已种下并已扣种子的格数。</summary>
            public int Planted;

            /// <summary>跳过格数（打不到地面 / 0.35m 净空不干净）。**这些格一颗种子都没扣**。</summary>
            public int Skipped;

            /// <summary>因种子耗尽而没种的剩余格数（0 = 全部格都处理过）。</summary>
            public int SeedShort;

            /// <summary>网格候选总格数（截断 <see cref="CropPatchRules.MaxCells"/> 之后）。</summary>
            public int Cells;

            /// <summary>整条施放的前置拒绝原因；<see cref="CropPlantReject.None"/> = 真的动手了。</summary>
            public CropPlantReject Reject;
        }

        /// <summary>
        /// 退世界/重生过渡清场：对齐窗口 + 内部放置抑制计数 + 预制体缓存。
        /// **必须清对齐窗口**：旧世界的格子原点带到新世界会让「刚进档的第一次手动种植」凭空跳到老坐标。
        /// </summary>
        public static void ClearAll()
        {
            s_alignActive = false;
            s_alignOrigin = Vector3.zero;
            s_alignYaw = 0f;
            s_alignUntil = 0f;
            s_internalPlaceDepth = 0;
            s_cultivatePrefab = null;
            s_cultivatePrefabResolved = false;
        }

        // ============================================================================================
        // 一、对齐窗口（B4 · T4）
        // ============================================================================================

        /// <summary>
        /// 开启对齐窗口：窗口内玩家的**手动**作物种植落点吸到 <paramref name="origin"/> 起算的 1.5m 网格
        /// （与本次整地网格同原点、同朝向，所以「铺过的地 + 吸过的点」是同一套格子）。
        /// </summary>
        /// <param name="origin">网格原点（施法点 = 施法者位置）。</param>
        /// <param name="yawDeg">网格朝向（施法者 yaw）。</param>
        /// <param name="seconds">窗口秒数（≤0 ⇒ 用 <see cref="CropPatchRules.AlignWindowSeconds"/>）。</param>
        public static void OpenAlignWindow(Vector3 origin, float yawDeg, float seconds)
        {
            s_alignOrigin = origin;
            s_alignYaw = yawDeg;
            s_alignUntil = Time.time + (seconds > 0f ? seconds : CropPatchRules.AlignWindowSeconds);
            s_alignActive = true;
        }

        /// <summary>对齐窗口当前是否有效（**唯一读口**：过期即假并顺手关窗，不留半开状态）。</summary>
        public static bool AlignmentWindowActive
        {
            get
            {
                if (!s_alignActive) return false;
                if (Time.time < s_alignUntil) return true;
                s_alignActive = false;
                return false;
            }
        }

        /// <summary>
        /// <c>Player.PlacePiece</c> 前缀的落点修正（B4 · T4）：窗口有效且放的是作物 ⇒ 吸附；否则**原值不动**。
        /// 吸附后**重新打一次地面**取 Y：只吸 XZ 会让斜坡上的落点悬空/入土（原版种植对贴地很敏感）。
        /// 打不到地面时保留玩家自己的落点（玩家能选中这个位置，说明他自己已经验过一遍）。
        /// </summary>
        /// <returns>是否真的改了 <paramref name="pos"/>（探针/日志用）。</returns>
        internal static bool TryAlign(ref Vector3 pos, Piece piece)
        {
            try
            {
                bool pieceIsPlant = piece != null && piece.GetComponent<Plant>() != null;
                if (!CropPatchRules.ShouldAlign(AlignmentWindowActive, pieceIsPlant, s_internalPlaceDepth > 0)) return false;

                DdVec3 snapped = CropPatchRules.SnapToGrid(
                    ToDd(pos), ToDd(s_alignOrigin), s_alignYaw, CropPatchRules.AlignStepMeters);
                var target = new Vector3(snapped.X, pos.y, snapped.Z);
                Vector3 grounded;
                // 只吸 XZ、重打一次地面取 Y（只吸 XZ 会让斜坡上的落点悬空/入土）
                if (TryResolveGround(target, GroundMask, out grounded)) target = new Vector3(target.x, grounded.y, target.z);
                pos = target;
                return true;
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[B4] place align failed: " + e.Message);
                return false;
            }
        }

        // ============================================================================================
        // 二、范围种植（B4 · T1/T2/T3）
        // ============================================================================================

        /// <summary>
        /// 一次性把选中作物按网格种满半径（B4 · T1）。逐格：种子够 → 打地面 → 净空 → 放置 → **放置成功才扣种子**。
        /// </summary>
        /// <param name="player">施法者（本地玩家；客机本地发起即生效 = 拍板 #4）。</param>
        /// <param name="center">网格圆心（施法点）。</param>
        /// <param name="radius">水平半径（米）。</param>
        public static BulkPlantReport TryBulkPlant(Player player, Vector3 center, float radius)
        {
            var report = new BulkPlantReport { Reject = CropPlantReject.NoSelection };
            if (player == null) return report;

            Piece piece = player.GetSelectedPiece();
            // 预制体模板：判「是不是作物」必须看模板（选中件在建造菜单里就是 prefab 实例本身）
            Plant template = piece != null ? piece.GetComponent<Plant>() : null;
            // 前置三级判定：没选中 → 不是作物 → 没种子（顺序钉死在 Core，提示才不会张冠李戴）
            report.Reject = CropPatchRules.ClassifyReject(
                piece != null,
                template != null,
                piece != null && player.HaveRequirements(piece, Player.RequirementMode.CanBuild));
            if (report.Reject != CropPlantReject.None) return report;

            float yaw = player.transform.eulerAngles.y;
            // 密集档只在光环覆盖施法点时启用：步长 < 2·growRadius ⇒ 原版必判 NoSpace ⇒ 没有光环就是一片长不熟的田
            bool dense = AuraCovers(center);
            float step = CropPatchRules.ResolveStep(template.m_growRadius, dense);
            List<DdVec3> cells = CropPatchRules.BuildGrid(ToDd(center), yaw, radius, step, CropPatchRules.MaxCells);
            report.Cells = cells.Count;
            if (cells.Count == 0) return report;

            int requiredSeeds = RequiredSeedCount(piece);
            Quaternion rot = Quaternion.Euler(0f, yaw, 0f);

            for (int i = 0; i < cells.Count; i++)
            {
                // 种子闸放在最前：耗尽即停，剩余格既不种也不扣（T1 的「即停」语义）
                if (!CropPatchRules.CanPlantMore(AffordableCellCount(piece, requiredSeeds)))
                {
                    report.SeedShort = cells.Count - i;
                    break;
                }

                Vector3 wanted = ToVector(cells[i]);
                Vector3 ground;
                bool hasGround = TryResolveGround(wanted, GroundMask, out ground);
                bool free = hasGround && IsCellFree(ground);
                if (CropPatchRules.ClassifyCell(hasGround, free) != CropCellVerdict.Plant)
                {
                    report.Skipped++;
                    continue;
                }

                // 顺序硬门：先放置；放置抛错 ⇒ 这一格算跳过且**一颗种子都不扣**
                bool placed = false;
                s_internalPlaceDepth++;
                try
                {
                    player.PlacePiece(piece, ground, rot, false);
                    placed = true;
                }
                catch (Exception e)
                {
                    if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[B4] bulk place failed: " + e.Message);
                }
                finally
                {
                    s_internalPlaceDepth--;
                }
                if (!placed)
                {
                    report.Skipped++;
                    continue;
                }

                // 只有走到这里才扣：放置成功 ⇒ 这一格的种子是真的花掉了
                player.ConsumeResources(piece.m_resources, 0, -1, 1);
                report.Planted++;
            }

            return report;
        }

        // ============================================================================================
        // 三、自动整地（B4 · T4）
        // ============================================================================================

        /// <summary>
        /// 用**原版 <c>cultivate</c> piece** 在半径内按 3m 网格铺一遍（B4 · T4「自动整地」）。
        /// 取不到预制体时返回 0 + <paramref name="prefabMissing"/> = true（调用方据此判整发失败）。
        /// </summary>
        /// <param name="player">施法者（只用来取朝向；地形改动本身由原版联网）。</param>
        /// <param name="center">网格圆心。</param>
        /// <param name="radius">水平半径（米）。</param>
        /// <param name="prefabMissing">预制体缺失（原版资源不在 ⇒ 不能假装整过地）。</param>
        /// <returns>实际落地的整地件数。</returns>
        public static int AutoTill(Player player, Vector3 center, float radius, out bool prefabMissing)
        {
            prefabMissing = false;
            if (player == null) return 0;
            Piece piece = ResolveCultivatePiece();
            if (piece == null)
            {
                prefabMissing = true;
                return 0;
            }

            float yaw = player.transform.eulerAngles.y;
            List<DdVec3> cells = CropPatchRules.BuildGrid(
                ToDd(center), yaw, radius, CropPatchRules.TileStepMeters, CropPatchRules.MaxCells);

            int tilled = 0;
            for (int i = 0; i < cells.Count; i++)
            {
                Vector3 ground;
                if (!TryResolveGround(ToVector(cells[i]), GroundMask, out ground)) continue;
                s_internalPlaceDepth++;
                try
                {
                    player.PlacePiece(piece, ground, Quaternion.Euler(0f, yaw, 0f), false);
                    tilled++;
                }
                catch (Exception e)
                {
                    if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[B4] cultivate place failed: " + e.Message);
                }
                finally
                {
                    s_internalPlaceDepth--;
                }
            }
            return tilled;
        }

        /// <summary>
        /// 取原版整地件：<c>cultivate</c> → <c>cultivate_v2</c>（规格 §3.3 的两级回落）。
        /// 结果缓存（成功才缓存；失败下次重试，避免一次空手就把功能永久关死）。
        /// </summary>
        private static Piece ResolveCultivatePiece()
        {
            if (s_cultivatePrefabResolved && s_cultivatePrefab != null)
            {
                Piece cached = s_cultivatePrefab.GetComponent<Piece>();
                if (cached != null) return cached;
                s_cultivatePrefab = null;
                s_cultivatePrefabResolved = false;
            }

            GameObject prefab = ZNetScene.instance != null ? ZNetScene.instance.GetPrefab("cultivate") : null;
            if (prefab == null && ZNetScene.instance != null) prefab = ZNetScene.instance.GetPrefab("cultivate_v2");
            if (prefab == null) return null;
            if (prefab.GetComponent<Piece>() == null) return null;
            s_cultivatePrefab = prefab;
            s_cultivatePrefabResolved = true;
            return prefab.GetComponent<Piece>();
        }

        // ============================================================================================
        // 四、生长门（B4 · T5/T6）：`Plant.UpdateHealth` 之后置
        // ============================================================================================

        /// <summary>
        /// 该株是否落在有效光环内。**读的是 <see cref="WorldHookRuntime"/> 那一份三元组**
        /// （<c>ActivateW17FertilityBonus</c> 写的中心/半径/到期）——本类**不存第二份**，
        /// 否则「加速用一份、豁免用另一份」就会在光环过期边界上打架。
        /// </summary>
        public static bool AuraCovers(Vector3 point)
        {
            Vector3 center;
            float radius;
            float untilNet;
            if (!WorldHookRuntime.TryGetW17Aura(out center, out radius, out untilNet)) return false;
            return CropPatchRules.AuraCovers(ToDd(center), radius, ToDd(point), SoulRing.NetNow(), untilNet);
        }

        /// <summary>
        /// `Plant.UpdateHealth` 的后置：光环内五态强制健康（B4 · T5）。
        /// 三道闸，任何一道不放行都不写字段：
        /// ① 总开关关 ⇒ 零行为零查询（T11）；② 不是本机拥有的作物 ⇒ 不写（客机边界，拍板 #4）；
        /// ③ <see cref="CropPatchRules.ShouldForceHealthy"/> 不放行 ⇒ 不写（七态白名单）。
        /// </summary>
        internal static void ForceHealthyInAura(Plant plant)
        {
            if (plant == null) return;
            if (DouluoPlugin.CfgEnabled != null && !DouluoPlugin.CfgEnabled.Value) return;

            ZNetView nv = plant.GetComponent<ZNetView>();
            if (nv == null || !nv.IsValid() || !nv.IsOwner()) return;

            CropPlantStatus status;
            if (!CropPatchRules.TryParseStatus((int)plant.GetStatus(), out status)) return;
            if (!CropPatchRules.ShouldForceHealthy(status, AuraCovers(plant.transform.position))) return;

            PlantStatusRef(plant) = Plant.Status.Healthy;
        }

        /// <summary>
        /// `m_status` 的唯一写入句柄（全仓仅此一处 <c>AccessTools.FieldRefAccess&lt;Plant</c>）。
        /// 为什么必须走字段而不是 `GetStatus()`：<c>Grow()</c> 直接读 <c>m_status</c>，改 getter 不生效（规格 §3.1）。
        /// </summary>
        private static readonly AccessTools.FieldRef<Plant, Plant.Status> PlantStatusRef =
            AccessTools.FieldRefAccess<Plant, Plant.Status>("m_status");

        // ============================================================================================
        // 五、每帧巡检（挂在插件 Update 的 CfgEnabled 早退之前，须自己兜住「不在世界」）
        // ============================================================================================

        /// <summary>
        /// 每帧巡检：对齐窗口过期关窗；退世界/总开关关 ⇒ 整清。
        /// 为什么不能只靠 <see cref="SkillSpecialHooks.ResetOnExitWorld"/>：那条链在
        /// `if (!CfgEnabled.Value) return;` **之后**，总开关一关就整链丢失（CameraLift/LinkLineVfx 同族教训）。
        /// </summary>
        public static void Tick()
        {
            bool inWorld = ZNetScene.instance != null && Player.m_localPlayer != null;
            bool cfgOn = DouluoPlugin.CfgEnabled == null || DouluoPlugin.CfgEnabled.Value;
            if (!inWorld || !cfgOn)
            {
                if (s_alignActive || s_internalPlaceDepth != 0 || s_cultivatePrefabResolved) ClearAll();
                return;
            }

            if (s_alignActive && Time.time >= s_alignUntil) s_alignActive = false;
        }

        // ============================================================================================
        // 六、宿主内部辅助（射线 / 净空 / 计数）
        // ============================================================================================

        /// <summary>地面层遮罩（规格 §3.3：`terrain|static_solid|piece`）。</summary>
        private static int GroundMask
        {
            get { return LayerMask.GetMask("terrain", "static_solid", "piece"); }
        }

        /// <summary>
        /// 净空层遮罩：地面三层 + <c>Default</c>（岩石/树/矿脉都在 Default，规格只列三层时石头会「看不见」）。
        /// </summary>
        private static int ObstacleMask
        {
            get { return LayerMask.GetMask("terrain", "static_solid", "piece", "Default"); }
        }

        /// <summary>从 <paramref name="wanted"/> 上方 6m 往下打 8m 找地面（找不到 ⇒ 悬空/水面/洞外 ⇒ 不种）。</summary>
        private static bool TryResolveGround(Vector3 wanted, int mask, out Vector3 ground)
        {
            ground = wanted;
            Vector3 from = wanted + Vector3.up * CropPatchRules.GroundProbeUpMeters;
            RaycastHit hit;
            if (!Physics.Raycast(from, Vector3.down, out hit, CropPatchRules.GroundProbeUpMeters + CropPatchRules.GroundProbeDownMeters,
                    mask, QueryTriggerInteraction.Ignore))
                return false;
            // 水面以下不种：原版海平面是常量 30（`ZoneSystem.c_WaterLevel`），水下作物在原版判 NotCultivated，
            // 而光环又会把它强判 Healthy ⇒ 会长出一片泡在水里的田。这条闸就是补这个缝的。
            if (hit.point.y <= ZoneSystem.c_WaterLevel + 0.2f) return false;
            ground = hit.point;
            return true;
        }

        /// <summary>0.35m 净空是否干净（有石头/树/建筑/其它实体 ⇒ 脏）。</summary>
        private static bool IsCellFree(Vector3 ground)
        {
            Vector3 probe = ground + Vector3.up * CropPatchRules.CellClearanceMeters;
            return !Physics.CheckSphere(probe, CropPatchRules.CellClearanceMeters, ObstacleMask,
                QueryTriggerInteraction.Ignore);
        }

        /// <summary>
        /// 单格消耗的种子数：取 `piece.m_resources` 里**所有**需求的 `GetAmount(0)` 之和
        /// （作物件通常只有一条「1 颗种子」，这里不假设只有一条——加成的自定义件也不该白送）。
        /// </summary>
        private static int RequiredSeedCount(Piece piece)
        {
            if (piece == null || piece.m_resources == null) return 0;
            int total = 0;
            for (int i = 0; i < piece.m_resources.Length; i++)
            {
                Piece.Requirement req = piece.m_resources[i];
                if (req == null || req.m_resItem == null) continue;
                int amount = req.GetAmount(0);
                if (amount > 0) total += amount;
            }
            return total;
        }

        /// <summary>
        /// 背包里「够种几格」：逐需求求最紧的那一条（<see cref="CropPatchRules.AffordableCells"/>
        /// 的 min —— 两条材料都缺时，能种几格由更紧的那条决定）。无需求 ⇒ <see cref="int.MaxValue"/>。
        /// </summary>
        private static int AffordableCellCount(Piece piece, int requiredSeeds)
        {
            if (requiredSeeds <= 0) return int.MaxValue;
            Player player = Player.m_localPlayer;
            if (player == null || player.GetInventory() == null || piece == null || piece.m_resources == null) return 0;

            int best = int.MaxValue;
            for (int i = 0; i < piece.m_resources.Length; i++)
            {
                Piece.Requirement req = piece.m_resources[i];
                if (req == null || req.m_resItem == null) continue;
                int amount = req.GetAmount(0);
                if (amount <= 0) continue;
                int owned = player.GetInventory().CountItems(req.m_resItem.m_itemData.m_shared.m_name);
                int afford = CropPatchRules.AffordableCells(owned, amount);
                if (afford < best) best = afford;
            }
            return best == int.MaxValue ? 0 : best;
        }

        private static DdVec3 ToDd(Vector3 v)
        {
            return new DdVec3(v.x, v.y, v.z);
        }

        private static Vector3 ToVector(DdVec3 v)
        {
            return new Vector3(v.X, v.Y, v.Z);
        }
    }

    // ---------------- B4 作物系统 Harmony 补丁（三处，全部"只此一处"） ----------------

    /// <summary>
    /// B4 · 片 2：生长门。`Plant.UpdateHealth` 是**唯一**设置 <c>m_status</c> 的地方
    /// （群系/耕地/过热/过冷/屋顶/间距/贴墙七类拒绝全在里面），所以只需这一个后置，
    /// 不去另挂 <c>HaveGrowSpace</c> / <c>Heightmap.IsCultivated</c>（那是第二套口径）。
    /// </summary>
    [HarmonyPatch(typeof(Plant), "UpdateHealth")]
    public static class PatchB4PlantUpdateHealth
    {
        [HarmonyPriority(Priority.Normal)]
        static void Postfix(Plant __instance)
        {
            try
            {
                CropPatchRuntime.ForceHealthyInAura(__instance);
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[B4] Plant.UpdateHealth postfix failed: " + e.Message);
            }
        }
    }

    /// <summary>
    /// B4 · 片 1：种植落点吸附。`Player.PlacePiece` 的 <c>pos</c> 是**唯一**能改落点的时机
    /// （再晚一步就已经 Instantiate 落地）。窗口外/非作物/本模组自己放置 ⇒ 原值不动（逐位旧行为）。
    /// </summary>
    [HarmonyPatch(typeof(Player), "PlacePiece")]
    public static class PatchB4PlacePieceAlign
    {
        [HarmonyPriority(Priority.Normal)]
        static void Prefix(Piece piece, ref Vector3 pos)
        {
            try
            {
                CropPatchRuntime.TryAlign(ref pos, piece);
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[B4] Player.PlacePiece prefix failed: " + e.Message);
            }
        }
    }
}
