using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace DouluoDalu
{
    // W16 天工锤「建造实耗记账」运行时：
    //  - 主动技 → 开启天工造物省材状态（StatusLedger: skill:W16:build）+ 修复 15m 内己方建筑 + 少量工程护盾
    //  - 建造扣料 Prefix（Player.ConsumeResources）→ 按木石折算实扣，并把「实扣多少」写进新建筑的 dd_spent_res
    //  - 建造门槛（Player.HaveRequirements）→ 按折算后的数量判断「我到底够不够」
    //  - 拆毁/被怪打碎（Piece.DropResources）→ 若有 dd_spent_res 则严格按实耗返还，跳过原版按全额配方返还
    public static class W16BuildRuntime
    {
        public const string BuildBuffSourceKey = "skill:W16:build";
        public const float RepairRadius = 15f;
        public const float EngineerShieldPct = 0.10f;
        public const float EngineerShieldSeconds = 10f;

        // 刚刚落地的新建筑（Piece.SetCreator 是唯一能拿到「实例」而不是 prefab 的钩子）
        private static Piece s_pendingPiece;
        private static float s_pendingFrame = -1f;
        private static int s_lastCastFrame = -1;
        private static SoulState s_lastCastSoul;

        public static void ResetCastDedupe()
        {
            s_lastCastFrame = -1;
            s_lastCastSoul = null;
        }

        // 同帧幂等保护：同一帧内同一个魂的重复增补只执行一次
        private static bool TryDedupeThisCast(SoulState soul)
        {
            if (s_lastCastFrame == Time.frameCount && ReferenceEquals(s_lastCastSoul, soul)) return false;
            s_lastCastFrame = Time.frameCount;
            s_lastCastSoul = soul;
            return true;
        }

        // 上一次 ConsumeResources 的快照：Prefix 折算 + Postfix/Finalizer 还原，避免污染共享的 prefab m_resources
        private static int[] s_origAmounts;
        private static Piece.Requirement[] s_patchedReq;
        private static BuildRequirementSnapshot[] s_consumeSnapshots;
        private static float s_consumeScale = 1f;
        private static bool s_discountedThisConsume;

        // 省材是否生效：认任意玩家账本里活跃的 build_cost_scale_pct 状态（W16 本人主动技、队友光环 buff 都算），
        // 不再要求是 W16 本人——队友拿到光环 buff 后建造同样真实减料。
        public static bool IsDiscountActive(Player player, SoulState soul)
        {
            if (player == null || soul == null) return false;
            if (soul.IsReadOnly) return false;
            float scale, remaining;
            return TryResolveBuildDiscount(soul, out scale, out remaining);
        }

        // 解析省材折扣：遍历账本 HUD 条目，取 BuildCostScalePct 最大值（避免 GetStat 求和叠加），
        // 返回折算系数 scale（1 = 无折扣）与剩余秒数。认任何玩家的 buff。
        public static bool TryResolveBuildDiscount(SoulState soul, out float scale, out float remainingSeconds)
        {
            scale = 1f;
            remainingSeconds = 0f;
            if (soul == null) return false;
            float pct;
            if (!W16BuildAccounting.ResolveBuildDiscount(soul.Ledger.GetHudEntries(Time.time), out pct, out remainingSeconds))
            {
                return false;
            }
            scale = W16BuildAccounting.ClampScale(pct / 100f);
            return true;
        }

        // 省材折算系数：账本 buff（payload 驱动）优先；无活跃 buff 时回落配置（A01/A07 无 apply_buff 数值来源时走这里）。
        public static float ResolveScale(SoulState soul)
        {
            float scale, remaining;
            if (TryResolveBuildDiscount(soul, out scale, out remaining)) return scale;
            float v = DouluoPlugin.CfgW16BuildWoodStoneScale != null ? DouluoPlugin.CfgW16BuildWoodStoneScale.Value : 0.5f;
            return W16BuildAccounting.ClampScale(v);
        }

        public static float WoodStoneScale
        {
            get
            {
                var p = Player.m_localPlayer;
                var soul = p != null ? (SoulState.Local ?? SoulState.Ensure(p)) : null;
                return ResolveScale(soul);
            }
        }

        public static float BuffSeconds
        {
            get
            {
                float v = DouluoPlugin.CfgW16BuildBuffSeconds != null ? DouluoPlugin.CfgW16BuildBuffSeconds.Value : 20f;
                return Mathf.Clamp(v, 1f, 600f);
            }
        }

        // 当前玩家是否应当在建造时打折（Host 参考值 = 本地玩家自己的状态）
        public static bool DiscountActiveForLocalPlayer()
        {
            var p = Player.m_localPlayer;
            if (p == null) return false;
            var soul = SoulState.Ensure(p);
            return IsDiscountActive(p, soul);
        }

        // ---------- 主动技：省材状态 + 修复 + 工程护盾（拆分为三个可独立门控的增补） ----------

        // 完整包：省材 buff + 15m 满修 + 工程护盾（W16_A01 天工造物，旗标 w16_repair_all）
        public static void OnActiveSkillCast(SoulState soul, Player player, string skillName, float repairRadius)
        {
            if (soul == null || player == null) return;
            if (!TryDedupeThisCast(soul)) return;

            ApplyBuildDiscountBuff(soul, skillName);
            RepairNearbyAndShield(soul, player, repairRadius);
            DouluoPlugin.Log.LogInfo("[W16] full build/repair cast: " + skillName);
        }

        // 省材 buff（W16_A03 免费建造，旗标 w16_build）
        public static void ApplyBuildDiscountBuff(SoulState soul, string skillName)
        {
            if (soul == null) return;
            float scale = ResolveScale(soul);
            float seconds = BuffSeconds;
            soul.Ledger.Apply(new StatusRequest
            {
                SourceKey = BuildBuffSourceKey,
                DisplayName = L.T("w16_build_buff"),
                SourceLabel = skillName,
                Stat = StatusStat.BuildCostScalePct,
                Value = scale * 100f,
                Duration = seconds
            }, Time.time);

            DouluoPlugin.ShowMsg(L.F("w16_build_buff_on", seconds.ToString("0")));
            DouluoPlugin.Log.LogInfo("[W16] build buff on seconds=" + seconds.ToString("0")
                + " scale=" + scale);
        }

        // 15m 满修 + 工程护盾（W16_A02 修复，旗标 w16_repair；W16_A01 随完整包触发）
        public static void RepairNearbyAndShield(SoulState soul, Player player, float requestedRadius)
        {
            if (soul == null || player == null) return;
            float repairRadius = WorldHookRules.ResolveRepairRadius(requestedRadius > 0f ? requestedRadius : RepairRadius);
            int repaired = RepairNearbyPieces(player, repairRadius);
            float shield = WorldHookRules.ComputeEngineerShieldHp(player.GetMaxHealth());
            DdBuffs.ApplyShield(soul, player, "skill:W16:shield", L.T("w16_build_buff"), shield, EngineerShieldSeconds);

            if (repaired > 0) DouluoPlugin.ShowMsg(L.F("w16_repair_done", repaired));
            DouluoPlugin.Log.LogInfo("[W16] repair+shield repaired=" + repaired + " shield=" + shield.ToString("0"));
        }

        // 修复半径内「己方建筑」到满耐久（只认本机玩家为建造者的 Piece）
        public static int RepairNearbyPieces(Player player, float radius)
        {
            int repaired = 0;
            try
            {
                var all = WearNTear.GetAllInstances();
                if (all == null) return 0;
                Vector3 center = player.transform.position;
                for (int i = 0; i < all.Count; i++)
                {
                    var wnt = all[i];
                    if (wnt == null) continue;
                    if (Vector3.Distance(wnt.transform.position, center) > radius) continue;
                    var piece = wnt.GetComponent<Piece>();
                    if (piece == null || !piece.IsPlacedByPlayer()) continue;
                    if (wnt.GetHealthPercentage() >= 0.999f) continue;
                    if (wnt.Repair()) repaired++;
                }
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[W16] repair nearby failed: " + e.Message);
            }
            return repaired;
        }

        // ---------- 建造：拼接后的实耗与 ZDO 落盘 ----------

        // HaveRequirements 的折算判定：返回 true 表示「已经给出结论」，Harmony Prefix 直接 return false 跳过原版
        public static bool TryEvaluateDiscountedRequirements(Player player, Piece piece, Player.RequirementMode mode, out bool result)
        {
            result = false;
            if (player == null || piece == null) return false;
            if (mode != Player.RequirementMode.CanBuild) return false;
            if (piece.m_resources == null || piece.m_resources.Length == 0) return false;

            // ---- 与 Valheim 1.0.21 原版 HaveRequirements 完全等价的工作台 / DLC 门槛（先于折扣判定，Unity 对象必须用 == null） ----
            // 省材折扣绝不绕过原版门槛：需要工作台而范围内无站（且未开 NoWorkbench 全局钥匙）、或所需 DLC 未安装时，
            // 一律直接给出「不能建造」的结论（与原版拦截结果等价）。判定规则在 Core（WorldHookBuildGateRules）可离线单测。
            bool requiresStation = piece.m_craftingStation != null;
            bool stationInRange = true;
            if (requiresStation)
            {
                stationInRange = CraftingStation.HaveBuildStationInRange(
                    piece.m_craftingStation.m_name, player.transform.position) != null;
            }
            bool noWorkbenchKey = ZoneSystem.instance != null
                && ZoneSystem.instance.GetGlobalKey(GlobalKeys.NoWorkbench);
            bool requiresDlc = !string.IsNullOrEmpty(piece.m_dlc);
            bool dlcInstalled = true;
            if (requiresDlc)
            {
                // DLCMan.instance == null 时按「未安装」保守拦截（与原版 IsDLCInstalled 不可用时的安全口径一致）
                dlcInstalled = DLCMan.instance != null && DLCMan.instance.IsDLCInstalled(piece.m_dlc);
            }
            if (!WorldHookBuildGateRules.VanillaBuildGatesPassed(
                    requiresStation, stationInRange, noWorkbenchKey, requiresDlc, dlcInstalled))
            {
                result = false;
                return true;
            }

            var soul = SoulState.Ensure(player);
            if (!IsDiscountActive(player, soul)) return false;

            float scale = ResolveScale(soul);
            var need = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < piece.m_resources.Length; i++)
            {
                var req = piece.m_resources[i];
                if (req == null || req.m_resItem == null) continue;
                int amount = W16BuildAccounting.ComputeActualCost(req.m_resItem.gameObject.name, req.GetAmount(0), true, scale);
                if (amount <= 0) continue;
                string name = req.m_resItem.gameObject.name;
                int existing;
                if (need.TryGetValue(name, out existing)) need[name] = existing + amount;
                else need[name] = amount;
            }
            if (need.Count == 0) return false;

            var inv = player.GetInventory();
            if (inv == null)
            {
                result = false;
                return true;
            }
            foreach (var kv in need)
            {
                if (SoulState.CountPrefab(inv, kv.Key) < kv.Value)
                {
                    result = false;
                    return true;
                }
            }
            result = true;
            return true;
        }

        // ConsumeResources Prefix：把 Piece.Requirement.m_amount 临时折算成实扣值，并记录原始需求快照
        // 注意：绝不能在这里清理 s_pendingPiece，因为 Piece.SetCreator 刚在上一瞬间记录了当前建造实例
        public static void BeginConsume(Piece.Requirement[] requirements, int qualityLevel)
        {
            ResetConsumeSnapshotState();
            // [D-wave S3] P8（D3 让位）：制作动作内的 `Player.ConsumeResources` 归制作折扣算（P6 在
            // `Piece.Requirement.GetAmount` 上折算一次）；这里必须让位，否则木石会被「建造折扣 × 制作折扣」
            // 叠乘（规格 §3.2 G6）。放在清快照之后：先把上一轮的脏快照还原掉，再决定让不让位。
            if (CraftWorkshopRuntime.IsCraftScope) return;
            if (requirements == null || requirements.Length == 0) return;

            var player = Player.m_localPlayer;
            if (player == null) return;
            var soul = SoulState.Ensure(player);
            if (!IsDiscountActive(player, soul)) return;

            float scale = ResolveScale(soul);
            int q = qualityLevel > 0 ? qualityLevel : 0;
            var orig = new int[requirements.Length];
            var snapshots = new BuildRequirementSnapshot[requirements.Length];
            bool touched = false;

            for (int i = 0; i < requirements.Length; i++)
            {
                orig[i] = requirements[i] != null ? requirements[i].m_amount : -1;
            }
            s_origAmounts = orig;
            s_patchedReq = requirements;

            for (int i = 0; i < requirements.Length; i++)
            {
                var req = requirements[i];
                if (req == null || req.m_resItem == null) continue;
                string prefab = req.m_resItem.gameObject.name;
                int perUnit = req.GetAmount(q);
                snapshots[i] = new BuildRequirementSnapshot(prefab, perUnit, req.m_recover);
                if (!W16BuildAccounting.IsWoodOrStoneMaterial(prefab)) continue;
                int discountedPerUnit = W16BuildAccounting.ComputeActualCost(prefab, perUnit, true, scale);
                if (discountedPerUnit == perUnit) continue;
                req.m_amount = discountedPerUnit;
                touched = true;
            }
            if (!touched)
            {
                ResetConsumeSnapshotState();
                return;
            }
            s_consumeSnapshots = snapshots;
            s_consumeScale = scale;
            s_discountedThisConsume = true;
            DouluoPlugin.Log.LogInfo("[W16] consume discounted scale=" + scale + " reqs=" + requirements.Length);
        }

        // ConsumeResources Postfix：先还原共享 prefab 数据，再依据原始快照复用 Core 规则写建筑 ZDO
        public static void EndConsume(Piece.Requirement[] requirements, int qualityLevel)
        {
            try
            {
                var pending = TakePendingPiece();
                bool discounted = s_discountedThisConsume;
                var snapshots = s_consumeSnapshots;
                float scale = s_consumeScale;
                RestoreConsumeAmounts();
                if (discounted && pending != null)
                {
                    if (snapshots != null && snapshots.Length > 0)
                    {
                        WriteSpentResources(pending, snapshots, scale);
                    }
                    else if (requirements != null && requirements.Length > 0)
                    {
                        WriteSpentResources(pending, requirements, qualityLevel);
                    }
                }
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[W16] EndConsume failed: " + e.Message);
            }
            finally
            {
                ForceRestoreConsumeState();
            }
        }

        private static void ResetConsumeSnapshotState()
        {
            RestoreConsumeAmounts();
            s_discountedThisConsume = false;
            s_consumeSnapshots = null;
            s_consumeScale = 1f;
        }

        public static void ForceRestoreConsumeState()
        {
            ResetConsumeSnapshotState();
            ClearPendingPiece();
        }

        private static void RestoreConsumeAmounts()
        {
            if (s_patchedReq == null || s_origAmounts == null) return;
            try
            {
                for (int i = 0; i < s_patchedReq.Length && i < s_origAmounts.Length; i++)
                {
                    if (s_patchedReq[i] == null || s_origAmounts[i] < 0) continue;
                    s_patchedReq[i].m_amount = s_origAmounts[i];
                }
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[W16] restore amounts failed: " + e.Message);
            }
            s_patchedReq = null;
            s_origAmounts = null;
        }

        // 记录刚落地的建筑实例（Piece.SetCreator 的 Postfix 调用）
        public static void RememberPlacedPiece(Piece piece)
        {
            if (piece == null) return;
            s_pendingPiece = piece;
            s_pendingFrame = Time.frameCount;
        }

        private static Piece TakePendingPiece()
        {
            // 只接受「同一帧内」的配对：跨帧说明这不是本次建造，直接丢弃避免误记账
            var piece = s_pendingPiece;
            s_pendingPiece = null;
            if (piece == null || Time.frameCount - s_pendingFrame > 1f) return null;
            return piece;
        }

        public static void ClearPendingPiece()
        {
            s_pendingPiece = null;
            s_pendingFrame = -1f;
        }

        // 把可回收材料（m_recover == true）的实扣数量写入建筑 ZDO（联机同步，任意端拆毁都按同一份数据返还）
        public static void WriteSpentResources(Piece piece, Piece.Requirement[] requirements, int qualityLevel)
        {
            if (piece == null || requirements == null || requirements.Length == 0) return;
            var snapshots = new BuildRequirementSnapshot[requirements.Length];
            int q = qualityLevel > 0 ? qualityLevel : 0;
            for (int i = 0; i < requirements.Length; i++)
            {
                var req = requirements[i];
                if (req == null || req.m_resItem == null) continue;
                snapshots[i] = new BuildRequirementSnapshot(
                    req.m_resItem.gameObject.name,
                    req.GetAmount(q),
                    req.m_recover);
            }
            WriteSpentResources(piece, snapshots, WoodStoneScale);
        }

        public static void WriteSpentResources(Piece piece, IReadOnlyList<BuildRequirementSnapshot> snapshots, float scale)
        {
            if (piece == null || snapshots == null || snapshots.Count == 0) return;
            bool shouldRecord;
            var spent = W16BuildAccounting.ComputeRecoverableSpent(snapshots, true, scale, out shouldRecord);
            if (!shouldRecord || spent.Count == 0) return;

            string encoded = W16BuildAccounting.SerializeSpentResources(spent);
            var nview = piece.GetComponent<ZNetView>();
            if (nview == null || !nview.IsValid())
            {
                DouluoPlugin.Log.LogWarning("[W16] placed piece has no valid ZNetView, spent not recorded: " + piece.m_name);
                return;
            }
            nview.GetZDO().Set(W16BuildAccounting.SpentResourcesKey, encoded);
            DouluoPlugin.Log.LogInfo("[W16] spent recorded piece=" + piece.m_name + " spent=" + encoded);
        }

        // ---------- 拆毁返还 ----------

        // 有 dd_spent_res 时按实耗返还；返回 true 表示「已经处理完，必须跳过原版」。
        // 铁律：绝不引入「全额返还窗口」之类的超量返还路径，拆造刷材零容忍（工单 10）。
        public static bool TryRefundSpentResources(Piece piece)
        {
            if (piece == null) return false;
            try
            {
                // 全球无消耗模式下一件不返（与原版 Piece.DropResources 第一行语义保持一致）
                if (ZoneSystem.instance != null && ZoneSystem.instance.GetGlobalKey(piece.FreeBuildKey())) return false;

                var nview = piece.GetComponent<ZNetView>();
                if (nview == null || !nview.IsValid()) return false;
                var zdo = nview.GetZDO();
                string raw = zdo.GetString(W16BuildAccounting.SpentResourcesKey, "");
                if (string.IsNullOrEmpty(raw)) return false;

                var refund = W16BuildAccounting.ParseSpentResources(raw);
                if (refund.Count == 0)
                {
                    DouluoPlugin.Log.LogWarning("[W16] dd_spent_res unparsable, falling back to vanilla: " + raw);
                    return false;
                }

                int dropped = 0;
                foreach (var kv in refund)
                {
                    if (SpawnRefund(kv.Key, kv.Value, piece)) dropped++;
                }
                // 清空记账：同一建筑反复触发不会重复返还
                zdo.Set(W16BuildAccounting.SpentResourcesKey, "");
                DouluoPlugin.Log.LogInfo("[W16] refund by spent resources (" + dropped + " stacks): " + raw);
                return true;
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[W16] TryRefundSpentResources failed: " + e.Message);
                return false;
            }
        }

        private static bool SpawnRefund(string prefabName, int amount, Piece piece)
        {
            try
            {
                if (string.IsNullOrEmpty(prefabName) || amount <= 0) return false;
                var prefab = ObjectDB.instance != null ? ObjectDB.instance.GetItemPrefab(prefabName) : null;
                if (prefab == null)
                {
                    DouluoPlugin.Log.LogWarning("[W16] refund prefab missing: " + prefabName);
                    return false;
                }
                Vector3 pos = piece.transform.position + Vector3.up * Mathf.Max(0.4f, piece.m_returnResourceHeightOffset);
                int remaining = amount;
                int maxStack = 1;
                var drop = prefab.GetComponent<ItemDrop>();
                if (drop != null && drop.m_itemData != null && drop.m_itemData.m_shared != null)
                    maxStack = Mathf.Max(1, drop.m_itemData.m_shared.m_maxStackSize);

                int guard = 0;
                while (remaining > 0 && guard++ < 200)
                {
                    var go = UnityEngine.Object.Instantiate(prefab, pos, Quaternion.identity);
                    var item = go.GetComponent<ItemDrop>();
                    if (item == null)
                    {
                        ZNetDestroyUtil.SafeDestroyZNet(go);
                        DouluoPlugin.Log.LogWarning("[W16] refund prefab has no ItemDrop: " + prefabName);
                        return false;
                    }
                    int stack = Mathf.Min(remaining, maxStack);
                    item.SetStack(stack);
                    remaining -= stack;
                }
                return true;
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[W16] SpawnRefund failed for " + prefabName + ": " + e.Message);
                return false;
            }
        }

        // 供 dd_w16test 使用的账本自检：实扣 == ZDO 记账
        public static string DescribeSpent(Piece piece)
        {
            if (piece == null) return "piece=none";
            var nview = piece.GetComponent<ZNetView>();
            if (nview == null || !nview.IsValid()) return "piece=" + piece.m_name + " zdo=none";
            string raw = nview.GetZDO().GetString(W16BuildAccounting.SpentResourcesKey, "");
            return "piece=" + piece.m_name + " spent=" + (string.IsNullOrEmpty(raw) ? "none" : raw);
        }
    }

    // 建造/维修 0 耐力补丁：仅在 W16 主动省材状态生效期间返回 0，绝不绕过金属与工作台门槛
    [HarmonyPatch(typeof(Player), "GetBuildStamina")]
    public static class PatchW16BuildStamina
    {
        [HarmonyPriority(Priority.Normal)]
        static bool Prefix(Player __instance, ref float __result)
        {
            try
            {
                if (__instance == null || __instance != Player.m_localPlayer) return true;
                var soul = SoulState.Local ?? SoulState.Ensure(__instance);
                if (W16BuildRuntime.IsDiscountActive(__instance, soul))
                {
                    __result = 0f;
                    return false;
                }
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[W16] GetBuildStamina prefix failed: " + e.Message);
                }
            }
            return true;
        }
    }

    // 建造门槛：按折算后的木石数量判断，否则省材状态下手上有 5 木也放不下 10 木的墙
    // （工作台 / DLC 等原版门槛已在 TryEvaluateDiscountedRequirements 内完全等价补齐）
    [HarmonyPatch(typeof(Player), "HaveRequirements", new Type[] { typeof(Piece), typeof(Player.RequirementMode) })]
    public static class PatchW16HaveRequirements
    {
        [HarmonyPriority(Priority.Normal)]
        static bool Prefix(Player __instance, Piece piece, Player.RequirementMode mode, ref bool __result)
        {
            try
            {
                bool result;
                if (W16BuildRuntime.TryEvaluateDiscountedRequirements(__instance, piece, mode, out result))
                {
                    __result = result;
                    return false;
                }
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[W16] HaveRequirements prefix failed: " + e.Message);
            }
            return true;
        }
    }

    // 唯一真正扣料的收口：Prefix 折算、Postfix 还原并把实耗写进建筑 ZDO；Finalizer 兜底防异常脏写共享 prefab
    [HarmonyPatch(typeof(Player), "ConsumeResources")]
    public static class PatchW16ConsumeResources
    {
        [HarmonyPriority(Priority.Normal)]
        static void Prefix(Piece.Requirement[] requirements, int qualityLevel)
        {
            try { W16BuildRuntime.BeginConsume(requirements, qualityLevel); }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[W16] ConsumeResources prefix failed: " + e.Message);
                W16BuildRuntime.ForceRestoreConsumeState();
            }
        }

        static void Postfix(Piece.Requirement[] requirements, int qualityLevel)
        {
            W16BuildRuntime.EndConsume(requirements, qualityLevel);
        }

        [HarmonyFinalizer]
        static Exception Finalizer(Exception __exception)
        {
            W16BuildRuntime.ForceRestoreConsumeState();
            return __exception;
        }
    }

    // 落盘侧：Piece.SetCreator 是唯一能拿到「刚建成的实例」（PlacePiece 的参数还只是 prefab）
    [HarmonyPatch(typeof(Piece), "SetCreator")]
    public static class PatchW16PieceSetCreator
    {
        [HarmonyPriority(Priority.Normal)]
        static void Postfix(Piece __instance)
        {
            try { W16BuildRuntime.RememberPlacedPiece(__instance); }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("[W16] SetCreator postfix failed: " + e.Message); }
        }
    }

    // 返还侧唯一收口：玩家拆毁 / 怪物打碎 / 巢穴摧毁都会走到这里
    [HarmonyPatch(typeof(Piece), "DropResources")]
    public static class PatchW16DropResources
    {
        [HarmonyPriority(Priority.Normal)]
        static bool Prefix(Piece __instance)
        {
            try
            {
                if (W16BuildRuntime.TryRefundSpentResources(__instance)) return false;
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[W16] DropResources prefix failed: " + e.Message);
            }
            return true;
        }
    }
}
