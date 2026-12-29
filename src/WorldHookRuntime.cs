using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace DouluoDalu
{
    /// <summary>
    /// 工单 05 钩子 5：`valheim_world_hook`（W15 碎矿加产 / W16 工程护盾与 0 耐力 / W17 催熟增产）宿主运行时。
    /// </summary>
    public static class WorldHookRuntime
    {
        public const string ZdoW15BonusUntilKey = "dd_w15_until";
        public const string ZdoW17BonusUntilKey = "dd_w17_until";
        public const string ZdoPlayerLevelKey = "dd_level";
        public const string ZdoPlayerRingsKey = "dd_rings";
        public const string ZdoPlantAccelKey = "dd_w17_accel";
        public const string ZdoPickableBonusKey = "dd_w17_bonus";

        private static readonly FieldInfo MineRock5NviewField = typeof(MineRock5).GetField(
            "m_nview", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo MineRock5AreasField = typeof(MineRock5).GetField(
            "m_hitAreas", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo MineRockNviewField = typeof(MineRock).GetField(
            "m_nview", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo DestructibleNviewField = typeof(Destructible).GetField(
            "m_nview", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo DestructibleDestroyedField = typeof(Destructible).GetField(
            "m_destroyed", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo PickableNviewField = typeof(Pickable).GetField(
            "m_nview", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo PickablePickedField = typeof(Pickable).GetField(
            "m_picked", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo PlantNviewField = typeof(Plant).GetField(
            "m_nview", BindingFlags.Instance | BindingFlags.NonPublic);

        private static float s_w15BonusUntilNet;
        private static float s_w17BonusUntilNet;
        private static float s_w17LocalAccel = 1f;
        private static Vector3 s_w17AuraCenter;
        private static float s_w17AuraRadius = 15f;
        private static bool s_w15BreakingNow;

        /// <summary>
        /// W15 震碎（`DamageTerrain` 的那一次 5000 点地形伤害）正在进行中。
        /// B 波 B1 新增只读包装：地形特攻前缀（`src/TerrainBonusPatch.cs`）需要在此时早退，
        /// 否则技能自带的破土伤害会被自己的特攻窗口乘一份（T6：破土伤害不该再乘）。
        /// 为什么不直接把字段改 internal：也要防外部写入（该标志只能由 `HandleW15` 的 try/finally 置位与清零）。
        /// </summary>
        internal static bool IsW15Shattering { get { return s_w15BreakingNow; } }

        private static Pickable s_pendingPickable;
        private static int s_pendingPickFrame = -1;
        private static Player s_pendingPickPlayer;

        public static void ClearAll()
        {
            s_w15BonusUntilNet = 0f;
            s_w17BonusUntilNet = 0f;
            s_w17LocalAccel = 1f;
            s_w17AuraCenter = Vector3.zero;
            s_w15BreakingNow = false;
            s_pendingPickable = null;
            s_pendingPickFrame = -1;
            s_pendingPickPlayer = null;
        }

        public static float W15BonusUntilNet(SoulState soul)
        {
            if (soul == null || soul.SoulId != "W15") return 0f;
            return s_w15BonusUntilNet;
        }

        public static float W17BonusUntilNet(SoulState soul)
        {
            if (soul == null || soul.SoulId != "W17") return 0f;
            return s_w17BonusUntilNet;
        }

        /// <summary>
        /// B4：生长门要读的**唯一**光环三元组（中心 / 半径 / 到期）。与 <see cref="GetPlantAcceleration"/> 是同一份字段
        /// —— 作物加速与作物生长豁免必须对同一片几何成立，禁在别处再存第二份。
        /// <para>`untilNet` ≤ 0 表示本机从没开过光环（调用方据此早退，零距离计算）。</para>
        /// </summary>
        internal static bool TryGetW17Aura(out Vector3 center, out float radius, out float untilNet)
        {
            center = s_w17AuraCenter;
            radius = s_w17AuraRadius;
            untilNet = s_w17BonusUntilNet;
            return untilNet > 0f;
        }

        public static void ActivateW15OreBonus(SoulState soul, Player player, float durationSeconds = 12f)
        {
            if (soul == null || soul.SoulId != "W15") return;
            float dur = Mathf.Max(2f, durationSeconds);
            float candidate = SoulRing.NetNow() + dur;
            if (candidate > s_w15BonusUntilNet) s_w15BonusUntilNet = candidate;
            SyncPlayerWorldHookZdo(player, soul);
        }

        public static void ActivateW17FertilityBonus(SoulState soul, Player player, Vector3 center, float radius, float durationSeconds = 25f)
        {
            if (soul == null || soul.SoulId != "W17") return;
            float dur = Mathf.Max(4f, durationSeconds);
            float candidate = SoulRing.NetNow() + dur;
            if (candidate > s_w17BonusUntilNet) s_w17BonusUntilNet = candidate;
            s_w17LocalAccel = WorldHookRules.ComputeGrowAcceleration(soul.Level, soul.RingsAbsorbed);
            s_w17AuraCenter = center;
            s_w17AuraRadius = Mathf.Max(4f, radius);
            SyncPlayerWorldHookZdo(player, soul);
        }

        private static void SyncPlayerWorldHookZdo(Player player, SoulState soul)
        {
            if (player == null || soul == null) return;
            var nv = player.GetComponent<ZNetView>();
            if (nv == null || !nv.IsValid() || !nv.IsOwner()) return;
            var zdo = nv.GetZDO();
            if (zdo == null) return;
            zdo.Set(ZdoPlayerLevelKey, soul.Level);
            zdo.Set(ZdoPlayerRingsKey, soul.RingsAbsorbed);
            if (soul.SoulId == "W15") zdo.Set(ZdoW15BonusUntilKey, s_w15BonusUntilNet);
            if (soul.SoulId == "W17") zdo.Set(ZdoW17BonusUntilKey, s_w17BonusUntilNet);
        }

        public static bool Handle(SkillExecutionContext ctx)
        {
            if (ctx == null || ctx.Caster == null || ctx.Soul == null || ctx.Plan == null) return false;

            string wid = ctx.Soul.SoulId ?? "";
            bool handled;
            switch (wid)
            {
                case "W15":
                    SkillPrimitiveRunner.PlayPresentation(ctx);
                    handled = HandleW15(ctx);
                    break;
                case "W16":
                    // 光环技（allies_radius）放行标准投送，表现也交回标准路径避免双播；其余由钩子独占结算
                    if (ctx.Plan.Targeting.Kind != SkillTargeting.AlliesRadius)
                    {
                        SkillPrimitiveRunner.PlayPresentation(ctx);
                    }
                    handled = HandleW16(ctx);
                    break;
                case "W17":
                    SkillPrimitiveRunner.PlayPresentation(ctx);
                    handled = HandleW17(ctx);
                    break;
                default:
                    if (DouluoPlugin.Log != null)
                    {
                        DouluoPlugin.Log.LogInfo("[WorldHook] non-world-hook soul '" + wid + "' falling back to standard payloads");
                    }
                    return false;
            }
            // 片 4c-3（A9）：只有**钩子独占并且成功落地**的才算「开着」。
            // 喂入必须按 `toggle_origin=1` 标记键判别（在 FeedHookZoneActivity 内部）——
            // 本钩子另有 7 条非 toggle 行共用（W15_A06a/A07a、W16_A10a、W17_A02a/A03a/A04a/A07a），
            // 无条件喂会让一次性世界钩子永久挂着活性。
            if (handled) SkillSystem.FeedHookZoneActivity(ctx);
            return handled;
        }

        // ---------------- W15 碎岩镐：震碎矿岩 + 7 类矿脉白名单 Owner 端加产 ----------------

        private static bool HandleW15(SkillExecutionContext ctx)
        {
            // 半径优先读取 BreakTerrain 负载自身的 Radius；没有碎矿负载则回落到 targeting / delivery
            PayloadPlan breakPlan = FindPayload(ctx.Plan, SkillPayloadKind.BreakTerrain);
            float baseRadius;
            if (breakPlan != null && breakPlan.Radius > 0f)
            {
                baseRadius = breakPlan.Radius;
            }
            else if (ctx.Plan.Targeting.Radius > 0f)
            {
                baseRadius = ctx.Plan.Targeting.Radius;
            }
            else if (ctx.Plan.Delivery.Radius > 0f)
            {
                baseRadius = ctx.Plan.Delivery.Radius;
            }
            else
            {
                baseRadius = 9f;
            }
            float radius = baseRadius * Mathf.Max(0.1f, ctx.RadiusMultiplier);
            Vector3 center = ctx.Plan.Targeting.Kind == SkillTargeting.EnemyCirclePoint ? ctx.AimPoint : ctx.Origin;

            // 先结算除 BreakTerrain 外的标准负载（旗标在此写入），钩子再消费旗标决定增补
            ExecuteNonTerrainPayloads(ctx, center, radius, skipBreakTerrain: true);

            // 修复 W15_A06 矿脉感知误碎 9m 矿石：只有计划含 BreakTerrain 负载或目标是 world_terrain 才允许震矿
            bool shouldShatter = breakPlan != null || ctx.Plan.Targeting.Kind == SkillTargeting.WorldTerrain;
            int broken = 0;
            if (shouldShatter)
            {
                s_w15BreakingNow = true;
                try
                {
                    broken = SkillTargetProvider.DamageTerrain(ctx.Caster, center, radius, 5000f, "pickaxe");
                }
                finally
                {
                    s_w15BreakingNow = false;
                }
            }

            // 旗标 w15_ore_bonus 作为钩子门控开关：只有声明它的碎矿技（W15_A01 矿脉震击 / W15_A07 矿物精华）
            // 才开启矿脉额外产出窗口；纯增益技（如 W15_A06 矿脉感知）不得白拿加产。
            float flagValue;
            if (SkillPrimitiveRunner.TryConsumeFlag(ctx.Soul, "w15_ore_bonus", out flagValue))
            {
                // B 波 D 片：窗口秒数走单源 HookDurationRules（投送时长 > 载荷 `duration` > 12f 兜底）。
                // 载荷键 = `set_cooldown_or_flag{duration}`：instant 形态无投送参数位，这是唯一的合法载体。
                // 不写 duration 的旧定义逐位旧行为（恒 12f）。
                float bonusDur = HookDurationRules.Resolve(
                    ctx.Plan.Delivery.Duration,
                    ctx.Plan.Payloads,
                    12f,
                    HookDurationRules.MinWindowSeconds,
                    HookDurationRules.MaxWindowSeconds);
                ActivateW15OreBonus(ctx.Soul, ctx.Caster, bonusDur);
            }

            if (shouldShatter)
            {
                SkillSystem.SpawnVfx("fx_dynamite_explosion", center + Vector3.up * 0.4f);
                DdNovaRing.Spawn(center, new Color(0.95f, 0.72f, 0.30f, 1f), radius, 0.4f);
                // 联机表现 C · Wave 3（#32）：碎岩镐震矿爆炸的远端重建（复用 fxKind 7 TrapExplosion）
                RemoteCastFxRuntime.SendEventFx(ctx.Caster, ctx.Plan.SkillId, SkillFxEventFxKind.TrapExplosion,
                    center, center + Vector3.up * 0.4f, radius, 0.4f, new Color(0.95f, 0.72f, 0.30f, 1f), 0f);
            }

            float mult = WorldHookRules.ComputeOreYieldMultiplier(ctx.Soul.Level, ctx.Soul.RingsAbsorbed);
            if (shouldShatter)
            {
                DouluoPlugin.ShowMsg(ctx.DisplayName + "：震碎 " + broken + " 处矿岩（矿产倍率 ×" + mult.ToString("0.00") + "）");
            }
            else
            {
                DouluoPlugin.ShowMsg(ctx.DisplayName + "：已生效");
            }
            if (DouluoPlugin.Log != null)
            {
                DouluoPlugin.Log.LogInfo("[W15] world hook shatter=" + broken + " yieldMult=" + mult.ToString("0.00"));
            }
            return true;
        }

        private static PayloadPlan FindPayload(SkillPrimitivePlan plan, SkillPayloadKind kind)
        {
            if (plan == null || plan.Payloads == null) return null;
            for (int i = 0; i < plan.Payloads.Count; i++)
            {
                PayloadPlan p = plan.Payloads[i];
                if (p != null && p.Kind == kind) return p;
            }
            return null;
        }

        // ---------------- W16 天工锤：省木石 + 0 耐力 + 15m 维修 + 工程护盾 ----------------

        private static bool HandleW16(SkillExecutionContext ctx)
        {
            // 面向队友的标准负载（如 W16_A09 工坊之辉 / W16_A06 巧工省料光环）绝不吞掉：
            // 交回 SkillPrimitiveRunner 正常结算队友负载（persistent_zone 光环照常展开）；
            // 这两条技能不带旗标负载，不存在旗标写后不读。
            if (HasAllyOrSelfStandardPayloads(ctx))
            {
                return false;
            }

            float radius = WorldHookRules.ResolveRepairRadius(ctx.Plan.Targeting.Radius > 0f ? ctx.Plan.Targeting.Radius : ctx.Plan.Delivery.Radius);
            Vector3 center = ctx.Plan.Targeting.Kind == SkillTargeting.EnemyCirclePoint ? ctx.AimPoint : ctx.Origin;

            // 先结算标准负载（旗标在此写入），再消费旗标决定钩子增补（旗标即门控开关，绝不写后不读）
            ExecuteNonTerrainPayloads(ctx, center, radius, skipBreakTerrain: false);

            float flagValue;
            if (SkillPrimitiveRunner.TryConsumeFlag(ctx.Soul, "w16_repair_all", out flagValue))
            {
                // W16_A01 天工造物：省材 buff + 15m 满修 + 工程护盾完整包
                W16BuildRuntime.OnActiveSkillCast(ctx.Soul, ctx.Caster, ctx.DisplayName, radius);
            }
            else if (SkillPrimitiveRunner.TryConsumeFlag(ctx.Soul, "w16_repair", out flagValue))
            {
                // W16_A02 修复：只做满修 + 工程护盾，不送省材 buff
                W16BuildRuntime.RepairNearbyAndShield(ctx.Soul, ctx.Caster, radius);
            }
            else if (SkillPrimitiveRunner.TryConsumeFlag(ctx.Soul, "w16_build", out flagValue))
            {
                // W16_A03 免费建造：只开省材 buff，不送满修护盾
                W16BuildRuntime.ApplyBuildDiscountBuff(ctx.Soul, ctx.DisplayName);
            }
            else if (SkillPrimitiveRunner.TryConsumeFlag(ctx.Soul, "w16_refund", out flagValue))
            {
                // W16_A07 拆除返还：维持原有天工锤完整包（省材 buff + 满修 + 工程护盾）；
                // 拆除材料 100% 返还由原版 Piece.DropResources 全额返还 + dd_spent_res 实耗记账覆盖，
                // 绝不引入全额返还窗口破坏工单 10 防刷铁律
                W16BuildRuntime.OnActiveSkillCast(ctx.Soul, ctx.Caster, ctx.DisplayName, radius);
            }

            // D 波 · S3：D2 天工造物（耐久倍率）与 D3 省材建造（制作省材）的能力旗标。
            // 刻意**不**接在下面那条 else-if 链上：这两条是「开关期持续态」，允许与修复/建造旗标同时出现
            // （W16_A03a 的数据 = w16_repair_all + w16_durability_x2），吞掉任何一条都会让技能半残。
            // 能力值走 cfg（钳制单源在 Core），活性挂开关账本 ⇒ 关开关/魂尽/死亡/换魂/退世界/定义卸载六条白拿。
            if (SkillPrimitiveRunner.TryConsumeFlag(ctx.Soul, CraftAutomationRules.FlagDurabilityX2, out flagValue))
            {
                CraftWorkshopRuntime.RegisterFromCast(ctx, CraftFeature.DurabilityX2);
            }
            if (SkillPrimitiveRunner.TryConsumeFlag(ctx.Soul, CraftAutomationRules.FlagCraftCostScale, out flagValue))
            {
                CraftWorkshopRuntime.RegisterFromCast(ctx, CraftFeature.CraftCostScale);
            }
            return true;
        }

        // 技能自身带有面向队友的有效负载时不得由钩子独占（避免吞掉标准原语结算）
        private static bool HasAllyOrSelfStandardPayloads(SkillExecutionContext ctx)
        {
            return ctx != null && ctx.Plan != null
                && ctx.Plan.Targeting.Kind == SkillTargeting.AlliesRadius;
        }

        // ---------------- W17 丰饶耙：催熟 Plant + Pickable.RPC_Pick 增产种子果实 ----------------

        private static bool HandleW17(SkillExecutionContext ctx)
        {
            float baseRadius = ctx.Plan.Targeting.Radius > 0f
                ? ctx.Plan.Targeting.Radius
                : (ctx.Plan.Delivery.Radius > 0f ? ctx.Plan.Delivery.Radius : 12f);
            float radius = baseRadius * Mathf.Max(0.1f, ctx.RadiusMultiplier);
            Vector3 center = ctx.Plan.Targeting.Kind == SkillTargeting.EnemyCirclePoint ? ctx.AimPoint : ctx.Origin;
            // B 波 D 片：生长/丰饶光环秒数走单源 HookDurationRules（投送时长 > 载荷 `duration` > 25f 兜底）。
            // 与 W15 读点同一口径（禁第二套优先级）；不写 duration 的旧定义逐位旧行为（恒 25f）。
            float buffDur = HookDurationRules.Resolve(
                ctx.Plan.Delivery.Duration,
                ctx.Plan.Payloads,
                25f,
                HookDurationRules.MinWindowSeconds,
                HookDurationRules.MaxWindowSeconds);

            // 先结算标准负载（旗标在此写入），再消费旗标决定增补（旗标即门控开关，绝不写后不读）
            ExecuteNonTerrainPayloads(ctx, center, radius, skipBreakTerrain: false);

            float flagValue;
            bool wantsRipen = SkillPrimitiveRunner.TryConsumeFlag(ctx.Soul, "w17_ripen", out flagValue);
            bool wantsHarvest = SkillPrimitiveRunner.TryConsumeFlag(ctx.Soul, "w17_harvest", out flagValue);
            bool wantsSeed = SkillPrimitiveRunner.TryConsumeFlag(ctx.Soul, "w17_seed", out flagValue);
            bool wantsFertile = SkillPrimitiveRunner.TryConsumeFlag(ctx.Soul, "w17_fertile", out flagValue);
            // B 波 B4：作物系统两条惰性旗标（A04a 批量种植 / A07a 简易种植）。
            // 铁律（审察 B5）：旗标**必须成对**——定义里写了 handler、宿主里既有 TryConsume 又有分支，
            // 缺任一处就是「写了没人读」的静默零效果。数据侧由 tests/CropPatchDataTests.cs 锁死。
            bool wantsBulkPlant = SkillPrimitiveRunner.TryConsumeFlag(ctx.Soul, "dd_pending_w17_bulk_plant", out flagValue);
            bool wantsSimplePlant = SkillPrimitiveRunner.TryConsumeFlag(ctx.Soul, "dd_pending_w17_simple_plant", out flagValue);
            if (!wantsRipen && !wantsHarvest && !wantsSeed && !wantsFertile
                && !wantsBulkPlant && !wantsSimplePlant)
            {
                return true;
            }

            // 旗标语义：w17_harvest 丰收领域 = 催熟 + 采集增产 + 生长光环；w17_ripen = 仅催熟；
            //            w17_seed = 仅采集增产；w17_fertile = 仅生长光环（30 秒肥沃土地）
            // B4：dd_pending_w17_bulk_plant / dd_pending_w17_simple_plant **不参与**这三态
            //     （不会顺带催熟/增产；范围种植只种植，自动整地只整地）。
            bool anyLegacyFlag = wantsRipen || wantsHarvest || wantsSeed || wantsFertile;
            bool doAura = wantsHarvest || wantsFertile;
            bool doMature = wantsRipen || wantsHarvest;
            bool doBless = wantsSeed || wantsHarvest;
            // B 波 · B5：催熟**强度**也按旗标分档——丰收领域（w17_harvest）= 一次全熟（Mature），
            // 作物成熟（w17_ripen）= 温和催熟（Ripen，逐位旧行为）。
            // 两个旗标同时被写（同一发里既 harvest 又 ripen）时取更强者：语义上「全熟」已覆盖「催熟」，
            // 而反过来会让「丰收领域」在自定义技能里被一个多余的 ripen 悄悄降级。
            CropAdvance advanceMode = wantsHarvest ? CropAdvance.Mature : CropAdvance.Ripen;
            if (doAura)
            {
                ActivateW17FertilityBonus(ctx.Soul, ctx.Caster, center, radius, buffDur);
            }
            float accel = WorldHookRules.ComputeGrowAcceleration(ctx.Soul.Level, ctx.Soul.RingsAbsorbed);

            int plantsAccelerated = 0;
            int plantsMatured = 0;
            int pickablesBlessed = 0;
            int sampleBonus = ComputePickableExtraYield(1, ctx.Soul.Level, ctx.Soul.RingsAbsorbed);

            var seenPlants = new HashSet<int>();
            var seenPicks = new HashSet<int>();
            // B 波 B4：只带两条新旗标的定义（纯种植类）**不做世界查询**（T11「零查询」口径）。
            // 四旗标旧路径的查询范围与参数逐位不变。
            Collider[] cols = (doMature || doBless)
                ? Physics.OverlapSphere(center, radius, ~0, QueryTriggerInteraction.Collide)
                : null;
            if (cols != null)
            {
                for (int i = 0; i < cols.Length; i++)
                {
                    Collider col = cols[i];
                    if (col == null) continue;

                    Plant plant = col.GetComponentInParent<Plant>();
                    if (doMature && plant != null && seenPlants.Add(plant.GetInstanceID()))
                    {
                        ZNetView nv = GetPlantNview(plant);
                        if (nv == null || !nv.IsValid() || nv.IsOwner())
                        {
                            bool matured;
                            if (ApplyPlantAccelerationOnOwner(plant, accel, ctx.Soul.Level, ctx.Soul.RingsAbsorbed, out matured, advanceMode))
                            {
                                plantsAccelerated++;
                                if (matured) plantsMatured++;
                            }
                        }
                        else
                        {
                            long owner = nv.GetZDO().GetOwner();
                            if (owner != 0L)
                            {
                                CoopSyncManager.SendFertilizePlant(owner, nv.GetZDO().m_uid, accel, advanceMode);
                                plantsAccelerated++;
                            }
                        }
                    }

                    Pickable pick = col.GetComponentInParent<Pickable>();
                    if (doBless && pick != null && seenPicks.Add(pick.GetInstanceID()) && !pick.GetPicked() && IsBotanicalPickable(pick))
                    {
                        int extra = ComputePickableExtraYield(pick.m_amount, ctx.Soul.Level, ctx.Soul.RingsAbsorbed);
                        if (extra > 0)
                        {
                            ZNetView nv = GetPickableNview(pick);
                            if (nv == null || !nv.IsValid() || nv.IsOwner())
                            {
                                if (ApplyPickableBonusOnOwner(pick, extra)) pickablesBlessed++;
                            }
                            else
                            {
                                long owner = nv.GetZDO().GetOwner();
                                if (owner != 0L)
                                {
                                    CoopSyncManager.SendBlessPickable(owner, nv.GetZDO().m_uid, extra);
                                    pickablesBlessed++;
                                }
                            }
                        }
                    }
                }
            }

            // ---------------------------------------------------------------------------------
            // B 波 B4 · 片 1：范围种植 / 自动整地（两条惰性旗标的落点）
            // 无副作用铁律：两条分支都不参与 doAura/doMature/doBless 三态，也不会顺带催熟/增产。
            // 圆心口径：**尊重选点计划的中心模式**——`world_terrain` 的球形查询中心（SphereCenter）才是
            // 玩家看到的那一圈；`self` 等其余形态回落到上面那个 center（= 施法者位置）。
            // 旧四旗标路径不读它 ⇒ 催熟/增产/光环逐位不变（A03a 的「绕自身 10m」口径零变更）。
            // ---------------------------------------------------------------------------------
            Vector3 plantCenter = ctx.Selection != null && ctx.Selection.IsSphereQuery
                ? ctx.Selection.SphereCenter
                : center;
            BulkPlantOutcome(ctx, wantsBulkPlant, anyLegacyFlag, plantCenter, radius);
            SimplePlantOutcome(ctx, wantsSimplePlant, anyLegacyFlag, plantCenter, radius);

            if (!anyLegacyFlag) return true;

            SkillSystem.SpawnVfx("vfx_Potion_health_medium", center + Vector3.up * 0.6f);
            DdNovaRing.Spawn(center, new Color(0.45f, 0.95f, 0.45f, 1f), radius, 0.45f);
            // 联机表现 C · Wave 3（#32）：催熟/增产世界钩子的远端重建（fxKind 11 PotionRing）
            RemoteCastFxRuntime.SendEventFx(ctx.Caster, ctx.Plan.SkillId, SkillFxEventFxKind.PotionRing,
                center, center + Vector3.up * 0.6f, radius, 0.45f, new Color(0.45f, 0.95f, 0.45f, 1f), 0f);
            DouluoPlugin.ShowMsg(ctx.DisplayName + "：催熟 " + plantsAccelerated + " 株作物（成熟 " + plantsMatured
                + "，生长×" + accel.ToString("0.0") + "），" + pickablesBlessed + " 处采集增产 +" + sampleBonus);
            if (DouluoPlugin.Log != null)
            {
                DouluoPlugin.Log.LogInfo("[W17] world hook accel=" + accel.ToString("0.00")
                    + " plants=" + plantsAccelerated + " matured=" + plantsMatured
                    + " pickables=" + pickablesBlessed + " bonus=" + sampleBonus);
            }
            return true;
        }

        /// <summary>
        /// B4 · T1/T3：批量种植分支。只做「调宿主 → 报账 / 说人话」，判别全在 <see cref="CropPatchRules"/>。
        /// <para><b>整发失败的口径</b>（T3「不扣资源、不进 CD」）：没选中 / 选到建材 / 一颗种子都没有 ⇒
        /// 置 <c>ctx.RefundOnReject</c>。这条标志本就是「本次施放被整发作废」的唯一表达方式
        /// （既有的唯一生产者是地图选点拒绝），消费端 <c>SkillSystem.CastSkill</c> 会退魂力、不写冷却、不扣层。
        /// **只在「这一发什么旧旗标都没吃」时才置**：既催熟又种地的组合技里，催熟那半已经真发生了，不能整发退费。</para>
        /// </summary>
        private static void BulkPlantOutcome(SkillExecutionContext ctx, bool wants, bool anyLegacyFlag, Vector3 center, float radius)
        {
            if (!wants) return;

            CropPatchRuntime.BulkPlantReport report = CropPatchRuntime.TryBulkPlant(ctx.Caster, center, radius);
            if (report.Reject != CropPlantReject.None)
            {
                string why;
                switch (report.Reject)
                {
                    case CropPlantReject.NoSelection: why = "先手持培植器选中一种作物种子"; break;
                    case CropPlantReject.NotAPlant: why = "手里选的是建材，不是作物"; break;
                    case CropPlantReject.NoSeeds: why = "背包里没有这种种子"; break;
                    default: why = "条件不满足"; break;
                }
                DouluoPlugin.ShowMsg(ctx.DisplayName + "：批量种植失败——" + why);
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogInfo("[B4] bulk plant rejected: " + report.Reject);
                // 整发没发生 ⇒ 退魂力 + 不进 CD（只在这一发没有别的机制真落地时才能整发作废）
                if (!anyLegacyFlag) ctx.RefundOnReject = true;
                return;
            }

            var sb = new System.Text.StringBuilder();
            sb.Append(ctx.DisplayName).Append("：批量种植 ").Append(report.Planted).Append(" 株");
            if (report.Skipped > 0) sb.Append("，跳过 ").Append(report.Skipped).Append(" 格");
            if (report.SeedShort > 0) sb.Append("，种子不足剩 ").Append(report.SeedShort).Append(" 格");
            if (report.Planted == 0 && report.Cells > 0) sb.Append("（一格也没种下）");
            DouluoPlugin.ShowMsg(sb.ToString());
            if (DouluoPlugin.Log != null)
            {
                DouluoPlugin.Log.LogInfo("[B4] bulk plant cells=" + report.Cells + " planted=" + report.Planted
                    + " skipped=" + report.Skipped + " seedShort=" + report.SeedShort);
            }
        }

        /// <summary>
        /// B4 · T4：简易种植分支——原版 <c>cultivate</c> 铺格（真整地，走原版地形联网） + 开 30s 对齐窗口。
        /// 预制体取不到时同样按「整发作废」处理（不能假装整过地，也不能白收魂力和 CD）。
        /// </summary>
        private static void SimplePlantOutcome(SkillExecutionContext ctx, bool wants, bool anyLegacyFlag, Vector3 center, float radius)
        {
            if (!wants) return;

            bool prefabMissing;
            int tilled = CropPatchRuntime.AutoTill(ctx.Caster, center, radius, out prefabMissing);
            if (prefabMissing)
            {
                DouluoPlugin.ShowMsg(ctx.DisplayName + "：简易种植失败——找不到原版整地件（cultivate）");
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[B4] cultivate prefab missing");
                if (!anyLegacyFlag) ctx.RefundOnReject = true;
                return;
            }

            // 对齐窗口原点 = 本次整地网格原点（同一个圆心、同一个 yaw）⇒ 铺过的地与吸过的点是同一套格子
            float yaw = ctx.Caster != null ? ctx.Caster.transform.eulerAngles.y : 0f;
            CropPatchRuntime.OpenAlignWindow(center, yaw, CropPatchRules.AlignWindowSeconds);
            DouluoPlugin.ShowMsg(ctx.DisplayName + "：简易种植——整地 " + tilled + " 块，"
                + CropPatchRules.AlignWindowSeconds.ToString("0") + " 秒内手动种植自动对齐 "
                + CropPatchRules.AlignStepMeters.ToString("0.0") + " 米网格");
            if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogInfo("[B4] auto till cells=" + tilled);
        }

        /// <summary>
        /// 在 **owner 本机**推一株作物的生长进度（B 波 · B5 起按档位分两路）。
        /// <para><b>mode 缺省 = <see cref="CropAdvance.Ripen"/></b>：单机/房主/旧调用点留空即逐位旧行为，只有
        /// <c>HandleW17</c>（单机）与 <c>RPC_FertilizePlant</c>（客机→owner）两个调用点显式传值。
        /// 源码锁在 <c>CropMaturityRulesTests</c>：两个调用点都必须显式传 mode。</para>
        /// <para><b>Mature 档的两个关键点</b>（规格 §4.3，审察 M2）：① 回拨量 = growTime；② 已生长时间**不再乘 accel**
        /// （否则 accel=3 时会把「已生长」伪造成 3 倍 growTime，判熟碰巧对，但交给 <c>Plant.UpdateHealth</c>
        /// 的时间是假的）。两步都由 <see cref="CropMaturityRules"/> 算，本方法不再碰 0.25/1.0 这类常数。</para>
        /// </summary>
        /// <param name="mode">催熟档位；缺省温和催熟（旧行为）。</param>
        internal static bool ApplyPlantAccelerationOnOwner(Plant plant, float accel, int level, int rings, out bool matured,
            CropAdvance mode = CropAdvance.Ripen)
        {
            matured = false;
            if (plant == null) return false;
            try
            {
                float clampedAccel = CropMaturityRules.ClampAccel(accel);
                ZNetView nv = GetPlantNview(plant);
                if (nv != null && nv.IsValid() && !nv.IsOwner()) return false;

                ZDO zdo = (nv != null && nv.IsValid()) ? nv.GetZDO() : null;
                long nowTicks = ZNet.instance != null ? ZNet.instance.GetTime().Ticks : DateTime.UtcNow.Ticks;
                double elapsedSec = 0d;
                // 生长时间与判熟门槛**同一个值**（B5 前这两处各写了一遍同样的下限收口，改一处忘一处就会错位）。
                float growTime = CropMaturityRules.SanitizeGrowTime(plant.m_growTimeMax, plant.m_growTime);

                if (zdo != null)
                {
                    zdo.Set(ZdoPlantAccelKey, clampedAccel);
                    long plantTicks = zdo.GetLong("plantTime", 0L);
                    if (plantTicks <= 0L) plantTicks = nowTicks;

                    double advanceSec = CropMaturityRules.AdvanceSeconds(mode, growTime, clampedAccel);
                    long newTicks = Math.Max(1L, plantTicks - TimeSpan.FromSeconds(advanceSec).Ticks);
                    zdo.Set("plantTime", newTicks);
                    // 回写后读回的**真实**已生长秒数（可能带原有进度），再按档位缩放：Ripen 乘 accel、Mature 恒 1。
                    elapsedSec = CropMaturityRules.ScaleElapsedSeconds(
                        mode, new TimeSpan(nowTicks - newTicks).TotalSeconds, clampedAccel);
                }

                plant.UpdateHealth(elapsedSec);
                if (plant.GetStatus() == Plant.Status.Healthy)
                {
                    float reqGrow = growTime;
                    if (elapsedSec >= reqGrow)
                    {
                        GameObject grown = plant.Grow();
                        if (grown != null)
                        {
                            matured = true;
                            int extra = ComputePickableExtraYield(1, level, rings);
                            var grownPick = grown.GetComponentInChildren<Pickable>();
                            if (grownPick != null && extra > 0 && IsBotanicalPickable(grownPick))
                            {
                                ApplyPickableBonusOnOwner(grownPick, extra);
                            }
                        }
                    }
                }
                return true;
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[W17] ApplyPlantAcceleration failed: " + e.Message);
                return false;
            }
        }

        internal static bool ApplyPickableBonusOnOwner(Pickable pickable, int bonus)
        {
            if (pickable == null || bonus <= 0) return false;
            try
            {
                ZNetView nv = GetPickableNview(pickable);
                if (nv == null || !nv.IsValid() || !nv.IsOwner()) return false;
                ZDO zdo = nv.GetZDO();
                if (zdo == null) return false;
                int clamped = Mathf.Clamp(bonus, 1, WorldHookRules.MaxExtraSeedPerHarvest);
                int prev = zdo.GetInt(ZdoPickableBonusKey, 0);
                if (clamped > prev) zdo.Set(ZdoPickableBonusKey, clamped);
                return true;
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[W17] ApplyPickableBonus failed: " + e.Message);
                return false;
            }
        }

        public static float GetPlantAcceleration(Plant plant)
        {
            if (plant == null) return 1f;
            float zdoAccel = 1f;
            ZNetView nv = GetPlantNview(plant);
            ZDO zdo = (nv != null && nv.IsValid()) ? nv.GetZDO() : null;
            if (zdo != null)
            {
                zdoAccel = Mathf.Clamp(zdo.GetFloat(ZdoPlantAccelKey, 1f), 1f, WorldHookRules.MaxGrowAcceleration);
            }

            float auraAccel = 1f;
            if (SoulRing.NetNow() < s_w17BonusUntilNet && s_w17LocalAccel > 1f)
            {
                if (Vector3.Distance(plant.transform.position, s_w17AuraCenter) <= s_w17AuraRadius)
                {
                    auraAccel = Mathf.Clamp(s_w17LocalAccel, 1f, WorldHookRules.MaxGrowAcceleration);
                }
            }
            return Mathf.Max(zdoAccel, auraAccel);
        }

        internal static void RecordLocalInteract(Pickable pickable, Humanoid character)
        {
            var player = character as Player;
            if (pickable == null || player == null || player != Player.m_localPlayer) return;
            s_pendingPickable = pickable;
            s_pendingPickFrame = Time.frameCount;
            s_pendingPickPlayer = player;
        }

        internal static int ResolveAndConsumePickableBonus(Pickable pickable, long senderPeerId)
        {
            if (pickable == null || !IsBotanicalPickable(pickable)) return 0;

            ZNetView nv = GetPickableNview(pickable);
            if (nv == null || !nv.IsValid() || !nv.IsOwner()) return 0;
            ZDO zdo = nv.GetZDO();

            int zdoBonus = 0;
            if (zdo != null)
            {
                zdoBonus = zdo.GetInt(ZdoPickableBonusKey, 0);
                if (zdoBonus > 0) zdo.Set(ZdoPickableBonusKey, 0);
            }

            int pickerBonus = 0;
            if (Time.frameCount - s_pendingPickFrame <= 1 && s_pendingPickable == pickable && s_pendingPickPlayer != null)
            {
                s_pendingPickable = null;
                s_pendingPickFrame = -1;
                Player localPicker = s_pendingPickPlayer;
                s_pendingPickPlayer = null;
                if (localPicker == Player.m_localPlayer && SoulState.Local != null
                    && SoulState.Local.SoulId == "W17" && SoulRing.NetNow() < s_w17BonusUntilNet)
                {
                    pickerBonus = ComputePickableExtraYield(pickable.m_amount, SoulState.Local.Level, SoulState.Local.RingsAbsorbed);
                }
            }
            else
            {
                Player remote = FindPlayerByPeerId(senderPeerId);
                if (remote != null)
                {
                    if (remote == Player.m_localPlayer && SoulState.Local != null)
                    {
                        if (SoulState.Local.SoulId == "W17" && SoulRing.NetNow() < s_w17BonusUntilNet)
                        {
                            pickerBonus = ComputePickableExtraYield(pickable.m_amount, SoulState.Local.Level, SoulState.Local.RingsAbsorbed);
                        }
                    }
                    else
                    {
                        var pnv = remote.GetComponent<ZNetView>();
                        ZDO pzdo = (pnv != null && pnv.IsValid()) ? pnv.GetZDO() : null;
                        if (pzdo != null && pzdo.GetString(PlayerVisualZdoCodec.KeySoulId, "") == "W17"
                            && SoulRing.NetNow() < pzdo.GetFloat(ZdoW17BonusUntilKey, 0f))
                        {
                            int lvl = pzdo.GetInt(ZdoPlayerLevelKey, 1);
                            int rings = pzdo.GetInt(ZdoPlayerRingsKey, 0);
                            pickerBonus = ComputePickableExtraYield(pickable.m_amount, lvl, rings);
                        }
                    }
                }
            }

            return Mathf.Clamp(Mathf.Max(zdoBonus, pickerBonus), 0, WorldHookRules.MaxExtraSeedPerHarvest);
        }

        private static int ComputePickableExtraYield(int rawAmount, int level, int rings)
        {
            int direct = WorldHookRules.ComputeExtraSeedCount(rawAmount, level, rings);
            if (direct > 0) return direct;
            // 原版单个萝卜/浆果 m_amount=1 时使用基准 4 映射保证 W17 丰饶增产稳定给到 +1~+2（仍受 MaxExtraSeedPerHarvest 封顶）
            return rawAmount > 0 ? WorldHookRules.ComputeExtraSeedCount(Math.Max(4, rawAmount), level, rings) : 0;
        }

        public static bool IsBotanicalPickable(Pickable pickable)
        {
            if (pickable == null) return false;
            if (pickable.m_harvestable) return true;

            GameObject item = pickable.m_itemPrefab;
            if (item != null)
            {
                var drop = item.GetComponent<ItemDrop>();
                if (drop != null && drop.m_itemData != null && drop.m_itemData.m_shared != null)
                {
                    if (drop.m_itemData.m_shared.m_itemType == ItemDrop.ItemData.ItemType.Consumable)
                    {
                        return true;
                    }
                }
                string itemName = item.name ?? "";
                if (HasBotanicalKeyword(itemName)) return true;
            }

            string nodeName = Utils.GetPrefabName(pickable.gameObject);
            return HasBotanicalKeyword(nodeName);
        }

        private static bool HasBotanicalKeyword(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            return name.IndexOf("Seed", StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("Berry", StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("Carrot", StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("Turnip", StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("Onion", StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("Barley", StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("Flax", StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("Mushroom", StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("Dandelion", StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("Thistle", StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("Vine", StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("JotunPuffs", StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("Magecap", StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("Cone", StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("Acorn", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        // ---------------- W15 Owner 端额外矿物生成 ----------------

        internal static void TrySpawnExtraOreOnOwner(string prefabName, DropTable dropTable, Vector3 dropOrigin, HitData hit)
        {
            if (dropTable == null || hit == null || string.IsNullOrEmpty(prefabName)) return;
            if (!WorldHookRules.IsOreNodePrefab(prefabName)) return;

            int level;
            int rings;
            if (!TryResolveW15Attacker(hit, out level, out rings)) return;

            List<GameObject> sampleDrops = dropTable.GetDropList();
            int baseCount = sampleDrops != null ? sampleDrops.Count : 0;
            int extraCount = WorldHookRules.ComputeExtraOreCount(prefabName, baseCount, level, rings);
            if (extraCount <= 0 || sampleDrops == null || sampleDrops.Count == 0) return;

            // 优先产出非普通石头的金属矿石条目（如 CopperOre / TinOre / ScrapIron / Obsidian）；若全是石头则原样产出
            var preferred = new List<GameObject>();
            for (int i = 0; i < sampleDrops.Count; i++)
            {
                GameObject g = sampleDrops[i];
                if (g == null) continue;
                string gName = Utils.GetPrefabName(g);
                if (!string.Equals(gName, "Stone", StringComparison.OrdinalIgnoreCase))
                {
                    preferred.Add(g);
                }
            }
            List<GameObject> pool = preferred.Count > 0 ? preferred : sampleDrops;
            if (pool.Count == 0) return;

            int spawned = 0;
            for (int i = 0; i < extraCount; i++)
            {
                GameObject itemPrefab = pool[i % pool.Count];
                if (itemPrefab == null) continue;
                Vector3 offset = new Vector3(UnityEngine.Random.Range(-0.45f, 0.45f), 0.35f + i * 0.08f, UnityEngine.Random.Range(-0.45f, 0.45f));
                UnityEngine.Object.Instantiate(itemPrefab, dropOrigin + offset, Quaternion.identity);
                spawned++;
            }

            if (spawned > 0 && DouluoPlugin.Log != null)
            {
                DouluoPlugin.Log.LogInfo("[W15] owner spawned " + spawned + " extra ore from " + prefabName + " (lv=" + level + ", rings=" + rings + ")");
            }
        }

        private static bool TryResolveW15Attacker(HitData hit, out int level, out int rings)
        {
            level = 0;
            rings = 0;
            if (hit == null) return false;
            var attacker = hit.GetAttacker() as Player;
            if (attacker == null) return false;

            if (attacker == Player.m_localPlayer && SoulState.Local != null)
            {
                if (SoulState.Local.SoulId != "W15") return false;
                if (!s_w15BreakingNow && SoulRing.NetNow() > s_w15BonusUntilNet) return false;
                level = SoulState.Local.Level;
                rings = SoulState.Local.RingsAbsorbed;
                return true;
            }

            var nv = attacker.GetComponent<ZNetView>();
            ZDO zdo = (nv != null && nv.IsValid()) ? nv.GetZDO() : null;
            if (zdo == null) return false;
            if (zdo.GetString(PlayerVisualZdoCodec.KeySoulId, "") != "W15") return false;
            if (SoulRing.NetNow() > zdo.GetFloat(ZdoW15BonusUntilKey, 0f)) return false;
            level = zdo.GetInt(ZdoPlayerLevelKey, 1);
            rings = zdo.GetInt(ZdoPlayerRingsKey, 0);
            return true;
        }

        private static void ExecuteNonTerrainPayloads(SkillExecutionContext ctx, Vector3 center, float radius, bool skipBreakTerrain)
        {
            if (ctx.Plan.Payloads == null || ctx.Plan.Payloads.Count == 0) return;
            IReadOnlyList<Character> targets = ctx.Selection != null ? ctx.Selection.Characters : Array.Empty<Character>();
            if (targets.Count == 0 && ctx.Plan.Targeting.Kind == SkillTargeting.WorldTerrain)
            {
                targets = SkillTargetProvider.QuerySphereCharacters(ctx.Caster, center, radius).EnemyCharacters;
            }

            if (!skipBreakTerrain)
            {
                SkillPayloadExecutor.ExecutePayloads(ctx, targets, center, 1f);
                return;
            }

            SkillPayloadExecutor.ExecutePayloads(
                ctx, targets, center, 1f, skipDirectDamageForReactive: false, skipAllyDamageShare: false, skipBreakTerrain: true);
        }

        private static Player FindPlayerByPeerId(long peerId)
        {
            if (peerId == 0L) return null;
            var all = Player.GetAllPlayers();
            if (all == null) return null;
            for (int i = 0; i < all.Count; i++)
            {
                Player p = all[i];
                if (p != null && CoopSyncManager.PeerIdOf(p) == peerId) return p;
            }
            return null;
        }

        internal static ZNetView GetMineRock5Nview(MineRock5 mr)
        {
            return mr != null && MineRock5NviewField != null ? MineRock5NviewField.GetValue(mr) as ZNetView : null;
        }

        internal static Vector3 GetMineRock5AreaCenter(MineRock5 mr, int idx, HitData hit)
        {
            if (hit != null && hit.m_point != Vector3.zero) return hit.m_point;
            if (mr != null && MineRock5AreasField != null)
            {
                var list = MineRock5AreasField.GetValue(mr) as System.Collections.IList;
                if (list != null && idx >= 0 && idx < list.Count && list[idx] != null)
                {
                    var colField = list[idx].GetType().GetField("m_collider", BindingFlags.Instance | BindingFlags.Public);
                    var col = colField != null ? colField.GetValue(list[idx]) as Collider : null;
                    if (col != null) return col.bounds.center;
                }
            }
            return mr != null ? mr.transform.position + Vector3.up * 0.5f : Vector3.zero;
        }

        internal static ZNetView GetMineRockNview(MineRock mr)
        {
            return mr != null && MineRockNviewField != null ? MineRockNviewField.GetValue(mr) as ZNetView : null;
        }

        internal static ZNetView GetDestructibleNview(Destructible d)
        {
            return d != null && DestructibleNviewField != null ? DestructibleNviewField.GetValue(d) as ZNetView : null;
        }

        internal static bool GetDestructibleDestroyed(Destructible d)
        {
            return d != null && DestructibleDestroyedField != null && (bool)DestructibleDestroyedField.GetValue(d);
        }

        internal static ZNetView GetPickableNview(Pickable p)
        {
            return p != null && PickableNviewField != null ? PickableNviewField.GetValue(p) as ZNetView : null;
        }

        internal static bool GetPickablePicked(Pickable p)
        {
            return p != null && PickablePickedField != null && (bool)PickablePickedField.GetValue(p);
        }

        internal static ZNetView GetPlantNview(Plant plant)
        {
            return plant != null && PlantNviewField != null ? PlantNviewField.GetValue(plant) as ZNetView : null;
        }
    }

    // ---------------- W15 Owner 端矿脉加产 Harmony 补丁 ----------------

    [HarmonyPatch(typeof(MineRock5), "DamageArea")]
    public static class PatchW15MineRock5DamageArea
    {
        [HarmonyPriority(Priority.Normal)]
        static void Postfix(MineRock5 __instance, int hitAreaIndex, HitData hit, bool __result)
        {
            try
            {
                if (!__result || __instance == null) return;
                var nv = WorldHookRuntime.GetMineRock5Nview(__instance);
                if (nv == null || !nv.IsValid() || !nv.IsOwner()) return;
                string prefabName = Utils.GetPrefabName(__instance.gameObject);
                Vector3 pos = WorldHookRuntime.GetMineRock5AreaCenter(__instance, hitAreaIndex, hit);
                WorldHookRuntime.TrySpawnExtraOreOnOwner(prefabName, __instance.m_dropItems, pos, hit);
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[W15] MineRock5.DamageArea postfix failed: " + e.Message);
                }
            }
        }
    }

    [HarmonyPatch(typeof(MineRock), "RPC_Hit")]
    public static class PatchW15MineRockRpcHit
    {
        [HarmonyPriority(Priority.Normal)]
        static void Prefix(MineRock __instance, int hitAreaIndex, out float __state)
        {
            __state = 0f;
            try
            {
                if (__instance == null) return;
                var nv = WorldHookRuntime.GetMineRockNview(__instance);
                if (nv == null || !nv.IsValid() || !nv.IsOwner()) return;
                ZDO zdo = nv.GetZDO();
                if (zdo == null) return;
                __state = zdo.GetFloat("health" + hitAreaIndex, __instance.m_health);
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[W15] MineRock.RPC_Hit prefix failed: " + e.Message);
                }
            }
        }

        static void Postfix(MineRock __instance, HitData hit, int hitAreaIndex, float __state)
        {
            try
            {
                if (__state <= 0f || __instance == null) return;
                var nv = WorldHookRuntime.GetMineRockNview(__instance);
                if (nv == null || !nv.IsValid() || !nv.IsOwner()) return;
                ZDO zdo = nv.GetZDO();
                if (zdo == null) return;
                float afterHp = zdo.GetFloat("health" + hitAreaIndex, __instance.m_health);
                if (afterHp > 0f) return;
                string prefabName = Utils.GetPrefabName(__instance.gameObject);
                Vector3 pos = (hit != null && hit.m_point != Vector3.zero) ? hit.m_point : __instance.transform.position + Vector3.up * 0.5f;
                WorldHookRuntime.TrySpawnExtraOreOnOwner(prefabName, __instance.m_dropItems, pos, hit);
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[W15] MineRock.RPC_Hit postfix failed: " + e.Message);
                }
            }
        }
    }

    [HarmonyPatch(typeof(Destructible), "RPC_Damage")]
    public static class PatchW15DestructibleRpcDamage
    {
        public struct DestructibleState
        {
            public bool WasOwner;
            public bool WasDestroyed;
            public string PrefabName;
            public Vector3 DropPos;
            public DropTable DropTable;
        }

        [HarmonyPriority(Priority.Normal)]
        static void Prefix(Destructible __instance, out DestructibleState __state)
        {
            __state = default(DestructibleState);
            try
            {
                if (__instance == null) return;
                var nv = WorldHookRuntime.GetDestructibleNview(__instance);
                if (nv == null || !nv.IsValid() || !nv.IsOwner()) return;
                string prefabName = Utils.GetPrefabName(__instance.gameObject);
                if (!WorldHookRules.IsOreNodePrefab(prefabName)) return;
                var dod = __instance.GetComponent<DropOnDestroyed>();
                if (dod == null || dod.m_dropWhenDestroyed == null) return;

                __state.WasOwner = true;
                __state.WasDestroyed = WorldHookRuntime.GetDestructibleDestroyed(__instance);
                __state.PrefabName = prefabName;
                __state.DropPos = __instance.transform.position + Vector3.up * Mathf.Max(0.4f, dod.m_spawnYOffset);
                __state.DropTable = dod.m_dropWhenDestroyed;
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[W15] Destructible.RPC_Damage prefix failed: " + e.Message);
                }
            }
        }

        static void Postfix(Destructible __instance, HitData hit, DestructibleState __state)
        {
            try
            {
                if (!__state.WasOwner || __state.WasDestroyed || __state.DropTable == null) return;
                bool destroyedNow = __instance == null || WorldHookRuntime.GetDestructibleDestroyed(__instance);
                if (!destroyedNow)
                {
                    var nv = WorldHookRuntime.GetDestructibleNview(__instance);
                    if (nv == null || !nv.IsValid()) destroyedNow = true;
                    else
                    {
                        ZDO zdo = nv.GetZDO();
                        if (zdo != null && zdo.GetFloat("health", __instance.m_health) <= 0f) destroyedNow = true;
                    }
                }
                if (!destroyedNow) return;

                WorldHookRuntime.TrySpawnExtraOreOnOwner(__state.PrefabName, __state.DropTable, __state.DropPos, hit);
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[W15] Destructible.RPC_Damage postfix failed: " + e.Message);
                }
            }
        }
    }

    // ---------------- W17 作物催熟与采集增产 Harmony 补丁 ----------------

    [HarmonyPatch(typeof(Plant), "TimeSincePlanted")]
    public static class PatchW17PlantTimeSincePlanted
    {
        [HarmonyPriority(Priority.Normal)]
        static void Postfix(Plant __instance, ref double __result)
        {
            try
            {
                if (__instance == null || __result <= 0d) return;
                float accel = WorldHookRuntime.GetPlantAcceleration(__instance);
                if (accel > 1f)
                {
                    __result *= accel;
                }
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[W17] Plant.TimeSincePlanted postfix failed: " + e.Message);
                }
            }
        }
    }

    [HarmonyPatch(typeof(Pickable), "Interact")]
    public static class PatchW17PickableInteract
    {
        [HarmonyPriority(Priority.Normal)]
        static void Prefix(Pickable __instance, Humanoid character)
        {
            try
            {
                WorldHookRuntime.RecordLocalInteract(__instance, character);
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[W17] Pickable.Interact prefix failed: " + e.Message);
                }
            }
        }
    }

    [HarmonyPatch(typeof(Pickable), "RPC_Pick")]
    public static class PatchW17PickableRpcPick
    {
        [HarmonyPriority(Priority.Normal)]
        static void Prefix(Pickable __instance, long sender, ref int bonus)
        {
            try
            {
                if (__instance == null || WorldHookRuntime.GetPickablePicked(__instance)) return;
                int extra = WorldHookRuntime.ResolveAndConsumePickableBonus(__instance, sender);
                if (extra > 0)
                {
                    bonus += extra;
                    if (DouluoPlugin.Log != null)
                    {
                        DouluoPlugin.Log.LogInfo("[W17] Pickable.RPC_Pick bonus +" + extra + " -> totalBonus=" + bonus);
                    }
                }
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[W17] Pickable.RPC_Pick prefix failed: " + e.Message);
                }
            }
        }
    }
}
