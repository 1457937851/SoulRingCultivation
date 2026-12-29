using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace DouluoDalu
{
    /// <summary>
    /// 工单 05 切片 B 统一入口：在插件启动 / 首用前将 6 大扩展钩子处理器注册进
    /// <see cref="SkillPrimitiveRunner.RegisterSpecialHandler"/>，并集中管理世界退出清理。
    /// </summary>
    public static class SkillSpecialHooks
    {
        private static bool s_registeredOnce;

        public static void EnsureRegistered()
        {
            if (s_registeredOnce) return;
            s_registeredOnce = true;
            RegisterAll();
        }

        public static void RegisterAll()
        {
            SkillPrimitiveRunner.RegisterSpecialHandler(SkillSpecialHandler.SpawnObstacle, BoneWallRuntime.Handle);
            // 模块组装化批 B5b：战斗 4 值硬退役 → 不再登记（DeathWardSeal / SpecialTraversal /
            // AllyDamageShare / OrbitWeaponVolley）。四个 Handle 方法**保留为死代码**（锁定⑫
            // 是源码文本锁：`DeathWardSaveLockTests:365` 抽 `public static bool Handle` 方法体），
            // 方法删除与锁定翻面归退役批（裁决⑥）；增益机制本身仍在用：
            //   · DeathWardRuntime.TriggerCounterExplosion 由 CombatPatches 反炸消费（apply_buff death_ward 驱动）
            //   · AllyDamageShareRuntime 由 payload 侧（SkillPayloadExecutor.ExecuteAllyDamageShare）直调
            //   · TraversalRuntime.TryDispatchForm 由 runner 的 DashMove 分支直调
            SkillPrimitiveRunner.RegisterSpecialHandler(SkillSpecialHandler.ValheimWorldHook, WorldHookRuntime.Handle);
            SkillPrimitiveRunner.RegisterSpecialHandler(SkillSpecialHandler.ConjureFood, SoulFoodRuntime.HandleConjureFood);
            // C 波 · S6（C6/C7）：脚下平台 / 多段跳（7 → 9；两种都是纯本地机制，零 ZDO/RPC）
            SkillPrimitiveRunner.RegisterSpecialHandler(SkillSpecialHandler.FootPlatform, FootPlatformRuntime.Handle);
            SkillPrimitiveRunner.RegisterSpecialHandler(SkillSpecialHandler.AirJump, AirJumpRuntime.Handle);
            // D 波 · S1：制作工坊（9 → 10；能力状态挂开关态，零 ZDO/RPC/存档 —— 见 CraftWorkshopRuntime）
            SkillPrimitiveRunner.RegisterSpecialHandler(SkillSpecialHandler.CraftWorkshop, CraftWorkshopRuntime.Handle);

            if (DouluoPlugin.Log != null)
            {
                DouluoPlugin.Log.LogInfo("[SpecialHooks] registered 6 M2 special handlers (spawn_obstacle, valheim_world_hook, conjure_food, foot_platform, air_jump, craft_workshop)");
            }
        }

        public static void ResetOnExitWorld()
        {
            AllyDamageShareRuntime.ClearAll();
            TraversalRuntime.ClearAll();
            WorldHookRuntime.ClearAll();
            DeathWardRuntime.ClearAll();
            SoulFoodRuntime.ClearAll();
            // B 波 B3：连线视觉不随场景卸载（本地 GameObject + 实例材质）⇒ 必须在这个统一清场口摘干净，
            // 否则回主菜单后再进档会看到一条上一局的绿线（与 DdNovaRing 同族的残影风险）。
            LinkLineVfx.ClearAll();
            W16BuildRuntime.ResetCastDedupe();
            // C 波 S3（C8）：闪身步的闪烁规格（CWT 弱键）— 退世界/重生的确定性清场口。
            BlinkOnHitRuntime.ClearAll();
            // C 波 S2（C1）：免死触发载荷计划（CWT 弱键）— 同一清场口，防旧档的计划串新档的护印。
            DeathWardSaveRuntime.ClearAll();
            // B 波 B4：作物系统的对齐窗口 / 内部放置抑制计数 / 整地预制体缓存（同上：不随场景卸载）
            CropPatchRuntime.ClearAll();
            // B 波 T：投掷回手账本（同时把待回包的投掷件还给玩家——原件已从背包摘出，不清就直接没了）
            // + 飞雷神的投掷落点（30s 有效，跨档不得继承）。
            ThrowReturnRuntime.ClearAll();
            // C 波 S4（C3）：伤害重定向规格（CWT 弱键）— 同一清场口，防旧档的荆棘领域串新档。
            DamageRedirectRuntime.ClearAll();
            // C 波 S6（C6/C7）：平台本地 GameObject（零 ZDO，残影风险同 DdNovaRing）与多段跳次数表必须摘干净，
            // 否则回主菜单后再进档会看到上一局的板 / 带上一局的剩余次数。
            FootPlatformRuntime.ClearAll();
            AirJumpRuntime.ClearAll();
            // D 波 · S1：制作工坊能力账本（纯本地内存，零 ZDO/存档）——退世界/重生整清。
            // 活性本就挂在开关账本上（SkillToggleRuntime.ClearAll 在先），这里是第二道保险：
            // 免得「开关账本已清、能力账本还留着旧 skillId」的残留让下一局的同名技能误捡到上一局的数值。
            CraftWorkshopRuntime.ClearAll();
            // D 波 · S3：制作作用域 / 当前配方引用（P3/P7 的静态态）——同一清场口摘掉，
            // 免得回主菜单再进档时上一局的制作折扣或配方的 requirement 引用还挂着。
            CraftWorkshopPatches.ResetCraftScope();
            // D 波 · S4：两个「原版对象的字段被瞬态改过」的面 —— D4 的四个时长字段（`InventoryGui`）
            // 与 D5 的共享品质上限（`ItemDrop.ItemData.SharedData.m_maxQuality`，**共享 prefab 资产**）。
            // 正常路径每帧都还原（Postfix + Finalizer），这里是第三道保险：漏还原 = 下一局制作永久瞬时 /
            // 全服所有该物品永久 +1 品质上限（规格 §4.8 R1 / §5.8 R1）。
            CraftWorkshopPatches.ForceRestoreCraftFieldScopes();
        }
    }

    /// <summary>
    /// 工单 05 钩子 3：`death_ward_seal`（死志护印）宿主运行时。
    /// - 主动施放：立刻打出范围骨爆/毒溅（经 `SkillHitScope.Enter()` + `CombatDamageApplier`）
    ///   并写入 <see cref="DeathWardRules.CreateWardStatusRequest"/>（10 秒、1 次）。
    /// - 致死拦截：由 `CombatPatches.PatchCombatApplyDamage` 在 `AbsorbWithShield` 之后调用
    ///   <see cref="DeathWardRules.TryTriggerLethalSave"/>，保底 1 血免疫一次致死并触发 <see cref="TriggerCounterExplosion"/>。
    /// </summary>
    public static class DeathWardRuntime
    {
        private sealed class WardCastProfile
        {
            // legacy 退役批·R2：`DeathWardRuntime.Handle` 死方法删除后本 profile 无写入口（B5b 已摘注册，
            // 运行时恒不创建）⇒ 两引用字段显式初始化为 null（保留读取分支，行为与删除前逐位一致）。
            public LearnedSkill Skill = null;
            public SkillPrimitivePlan Plan = null;
            public string DisplayName = "死志护印";
            public string Element = "";
            public string PrimaryType = "poison";
            public float Radius = 6f;
        }

        private static readonly ConditionalWeakTable<SoulState, WardCastProfile> s_profiles =
            new ConditionalWeakTable<SoulState, WardCastProfile>();

        private static bool s_exploding;

        public static void ClearAll()
        {
            s_exploding = false;
        }


        public static void TriggerCounterExplosion(Player player, SoulState soul)
        {
            if (player == null || soul == null || s_exploding) return;
            s_exploding = true;
            try
            {
                WardCastProfile profile;
                s_profiles.TryGetValue(soul, out profile);

                float radius = profile != null ? Mathf.Clamp(profile.Radius * 1.35f, 7f, 12f) : 8f;
                string primaryType = profile != null ? profile.PrimaryType : "poison";
                string elem = profile != null ? profile.Element : "poison";

                SkillDamageResult counterDmg;
                if (profile != null && (profile.Skill != null || profile.Plan != null))
                {
                    counterDmg = CombatDamageApplier.ComputeSkillDamage(soul, profile.Skill, profile.Plan, 2.2f, primaryType);
                }
                else
                {
                    float raw = SkillDamageCalculator.SkillPower(soul.Level, soul.RingsAbsorbed) * 2.2f;
                    float elemPct = DouluoPlugin.CfgElementBonusPct != null ? Mathf.Max(0f, DouluoPlugin.CfgElementBonusPct.Value) : 20f;
                    counterDmg = new SkillDamageResult(raw, primaryType, raw * (elemPct / 100f), elem);
                }

                Vector3 center = player.transform.position;
                int hits = SkillCombatHelpers.PowerStrike(player, center, radius, counterDmg, 32f, 3.5f);

                SkillSystem.SpawnVfx("fx_dynamite_explosion", center + Vector3.up * 0.5f);
                SkillSystem.SpawnVfx("fx_crit", center + Vector3.up * 1.2f);
                DdNovaRing.Spawn(center, new Color(0.75f, 0.35f, 0.95f, 1f), radius, 0.55f);

                string sid = profile != null && profile.Plan != null ? profile.Plan.SkillId : "";
                // 联机表现 C · Wave 3（#32）：死志护印反爆的远端重建（fxKind 7 TrapExplosion + fxKind 1 FxCrit）
                RemoteCastFxRuntime.SendEventFx(player, sid, SkillFxEventFxKind.TrapExplosion,
                    center, center + Vector3.up * 0.5f, radius, 0.55f, new Color(0.75f, 0.35f, 0.95f, 1f), 0f);
                RemoteCastFxRuntime.SendPointFx(player, sid, SkillFxEventFxKind.FxCrit, center + Vector3.up * 1.2f);
                string wid = soul.SoulId ?? "";
                string sname = profile != null && profile.Plan != null ? profile.Plan.NameBase : "死志护印";
                SkillSounds.Play(soul, player, sid, wid, sname, "counter", "sfx_metal_shield_blocked", SoulSkillFx.OverlayText(soul));

                DouluoPlugin.ShowMsg("死志护印触发！保底 1 血免疫致死并反爆（命中 " + hits + " 个目标，伤害 " + counterDmg.TotalDamage.ToString("0") + "）");
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogInfo("[DeathWard] lethal save triggered! counterDmg=" + counterDmg.TotalDamage.ToString("0")
                        + " hits=" + hits + " radius=" + radius.ToString("0.#"));
                }
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[DeathWard] counter explosion failed: " + e.Message);
                }
            }
            finally
            {
                s_exploding = false;
            }
        }

        private static string ResolveBlastType(SkillExecutionContext ctx)
        {
            if (ctx != null && ctx.Plan != null && ctx.Plan.Payloads != null)
            {
                for (int i = 0; i < ctx.Plan.Payloads.Count; i++)
                {
                    PayloadPlan p = ctx.Plan.Payloads[i];
                    if (p != null && (p.Kind == SkillPayloadKind.Damage || p.Kind == SkillPayloadKind.Dot) && p.HasDamageType)
                    {
                        return SkillDamageTypeVocabulary.ToWire(p.DamageType);
                    }
                }
            }
            if (ctx != null && !string.IsNullOrEmpty(ctx.Element))
            {
                return ctx.Element.Trim().ToLowerInvariant();
            }
            return "poison";
        }
    }
}
