using System;
using System.Collections.Generic;
using UnityEngine;

namespace DouluoDalu
{
    // ============================================================================================
    // 制作系统波 D · S1（共享骨架）——「制作工坊」宿主薄壳（三件套里的 ②）。
    //
    // 职责（刻意只有四件，越界即算范围蠕变）：
    //   ① `special_handler = craft_workshop` 的消费口 <see cref="Handle"/>：播表现 → 逐旗标登记能力
    //      → 人话提示 → return true（**钩子独占，不跑标准载荷**；与 WorldHookRuntime.Handle 同构）；
    //   ② 宿主读侧 <see cref="TryGet"/> / <see cref="IsOn"/>：Player → instanceID 的翻译 + 总开关门；
    //   ③ cfg → 数值（钳制与「哪个键驱动哪个能力」都在 Core <see cref="CraftAutomationRules"/>，本文件不写第二份）；
    //   ④ 退世界清场 <see cref="ClearAll"/>（挂 SkillSpecialHooks.ResetOnExitWorld）。
    //
    // 明确**不做**：任何原版方法补丁（D1-D7 的具体能力在后续片落的
    // `CraftWorkshopPatches.cs` 里）；任何每帧 ticker（活性判据是开关账本，不需要 tick）；
    // 任何 ZDO/RPC/存档写入（规格 §0.6：制作是纯本地系统）。
    // ============================================================================================

    /// <summary>`craft_workshop` 钩子的宿主门面（静态；能力账本在 Core <see cref="CraftWorkshopLedger"/>）。</summary>
    public static class CraftWorkshopRuntime
    {
        /// <summary>在册能力条目总数（探针/审计；含开关已失效但还没被清场的条目）。</summary>
        public static int ActiveEntryCount { get { return CraftWorkshopLedger.Count; } }

        /// <summary>
        /// 是否正处在一次制作动作内（D 波 S3 的 P3 维护；P4 写耐久标记、P8 建造折扣让位都读它）。
        /// <para>状态本体与清场都在补丁族（唯一 Harmony 面）<see cref="CraftWorkshopPatches.IsCraftScope"/> 里，
        /// 本属性只是给 W16 建造侧一个语义清晰的读口 —— 不让 P8 那一行去引用补丁类的内部状态。</para>
        /// </summary>
        public static bool IsCraftScope
        {
            get { return CraftWorkshopPatches.IsCraftScope; }
        }

        /// <summary>
        /// 总开关（cfg「天工锤制作总开关」，默认开）：关 = 既不登记也不再放行（双保险，
        /// 改动即时生效——已登记的条目在读出时被这里挡掉，无需等开关周期结束）。
        /// </summary>
        public static bool MasterEnabled
        {
            get
            {
                if (DouluoPlugin.CfgCraftMasterSwitch == null) return true;
                return DouluoPlugin.CfgCraftMasterSwitch.Value;
            }
        }

        /// <summary>
        /// `special_handler=craft_workshop` 的消费口（<see cref="SkillPrimitiveRunner.TryInvokeSpecialHandler"/> 调用）。
        /// 语义 = 表现 + 逐旗标登记 + 人话提示 + **return true**（钩子独占：标准载荷不执行，因此本钩子上的
        /// 非 `set_cooldown_or_flag` 载荷会被丢弃 —— lint 码 `craft_workshop_dead_payload` 当面说清）。
        /// </summary>
        public static bool Handle(SkillExecutionContext ctx)
        {
            if (ctx == null || ctx.Caster == null || ctx.Soul == null || ctx.Plan == null) return false;

            Player caster = ctx.Caster;
            // 表现先行（与 WorldHookRuntime / DeathWardRuntime 同序）：试放抑制态也要有演出。
            SkillPrimitiveRunner.PlayPresentation(ctx);

            // 试放抑制态不写本体账本（与所有写本体状态的运行时同一条纪律：27g / 规格 §0.3-5）。
            if (!ForgePreviewRules.ShouldTouchLocalBody(SkillChoreography.SuppressFor(caster))) return true;

            string displayName = string.IsNullOrEmpty(ctx.DisplayName) ? "制作工坊" : ctx.DisplayName;

            if (!MasterEnabled)
            {
                DouluoPlugin.ShowMsg(displayName + "：制作工坊已被配置停用（[武魂武器] 天工锤制作总开关）");
                Log("cast skipped: master switch off skill=" + Safe(ctx.Plan.SkillId));
                return true;
            }

            int ownerId = caster.GetInstanceID();
            string skillId = ctx.Plan.SkillId;
            float now = Time.time;

            int registered = 0;
            int worldHookOwned = 0;
            int unmapped = 0;
            List<string> appliedNames = null;

            // 片 4c-3（A9 / 尘拍 §6① 甲案）：先给**开关技迁移行**（`toggle_origin=1`）在场活性账本里开一条
            // （Source=Hook）—— 活性判据仍只有一个来源（双源门面的 IsActive，本文件不自己算）：
            // W16 六行又没有轮询执行者（B-new-5），所以 drain/duration 全靠小 ticker 承载。
            // 关域 / 到期 / 魂尽 / 换魂 / 死亡 ⇒ 小 ticker 退条目 + 清理链（含本账本 RemoveBySkill）⇒ 能力自动失效。
            SkillSystem.FeedHookZoneActivity(ctx);

            if (ctx.Plan.Payloads != null)
            {
                for (int i = 0; i < ctx.Plan.Payloads.Count; i++)
                {
                    PayloadPlan p = ctx.Plan.Payloads[i];
                    if (p == null || p.Kind != SkillPayloadKind.SetCooldownOrFlag) continue;

                    CraftFeature feature;
                    if (!CraftAutomationRules.TryParseFlag(p.FlagRaw, out feature))
                    {
                        unmapped++;
                        continue;
                    }

                    // 世界钩子族的两条（耐久倍率 / 制作省材）由 WorldHookRuntime.HandleW16 消费，
                    // 本钩子登记等同丢弃 —— 数出来单独提示（lint 同一条判据：craft_flag_wrong_family）。
                    if (!CraftAutomationRules.IsCraftWorkshopFeature(feature))
                    {
                        worldHookOwned++;
                        continue;
                    }

                    float value = ResolveValue(feature);
                    if (!CraftWorkshopLedger.Register(ownerId, feature, skillId, value, now)) continue;
                    registered++;
                    if (appliedNames == null) appliedNames = new List<string>(4);
                    appliedNames.Add(CraftAutomationRules.DisplayNameOf(feature));
                }
            }

            if (registered > 0)
            {
                string list = appliedNames != null ? string.Join("、", appliedNames.ToArray()) : "";
                DouluoPlugin.ShowMsg(displayName + "：" + list + " 已生效（关闭开关 / 魂力耗尽即结束）");
            }
            else if (worldHookOwned > 0)
            {
                DouluoPlugin.ShowMsg(displayName + "：该旗标归世界钩子（valheim_world_hook）消费，本技不生效");
            }
            else
            {
                DouluoPlugin.ShowMsg(displayName + "：没有可识别的制作能力旗标（检查效果块的 flag）");
            }

            Log("cast skill=" + Safe(skillId) + " registered=" + registered
                + " worldHookOwned=" + worldHookOwned + " unmapped=" + unmapped
                + " ledgerCount=" + CraftWorkshopLedger.Count);
            return true;
        }

        /// <summary>
        /// 世界钩子族（`valheim_world_hook` 的 `HandleW16`）的登记口：由 D2/D3 的两条旗标
        /// （<see cref="CraftAutomationRules.FlagDurabilityX2"/> / <see cref="CraftAutomationRules.FlagCraftCostScale"/>）调用，
        /// 把能力记进同一份账本（活性仍挂开关态，六条失效白拿）。
        /// <para><b>只收世界钩子族的能力</b>：`craft_workshop` 的四条（NoStation/InstantCraft/UpgradeCap/SelfGearMax）
        /// 必须由 <see cref="Handle"/> 从自己的载荷里登记 —— 走错门会让「钩子独占 + 载荷逐旗标登记」这条单源语义分叉。</para>
        /// </summary>
        public static bool RegisterFromCast(SkillExecutionContext ctx, CraftFeature feature)
        {
            if (ctx == null || ctx.Caster == null || ctx.Soul == null || ctx.Plan == null) return false;
            if (feature == CraftFeature.None) return false;
            if (CraftAutomationRules.IsCraftWorkshopFeature(feature)) return false;   // 走错族：拒绝登记
            if (!MasterEnabled) return false;                                          // 总开关双向门的登记侧

            float value = ResolveValue(feature);
            bool ok = CraftWorkshopLedger.Register(ctx.Caster.GetInstanceID(), feature, ctx.Plan.SkillId, value, Time.time);
            Log("world-hook register skill=" + Safe(ctx.Plan.SkillId) + " feature=" + feature + " value=" + value + " ok=" + ok);
            return ok;
        }

        /// <summary>
        /// 宿主读侧（唯一入口）：该玩家此刻是否具备某种制作能力；<paramref name="value"/> = 生效数值。
        /// 活性判据 = 能力账本条目 **且** 对应技能仍在开关态（六条失效路径白送，见 Core 账本注释）。
        /// </summary>
        public static bool TryGet(Player player, CraftFeature feature, out float value)
        {
            value = 0f;
            if (player == null || feature == CraftFeature.None) return false;
            if (!MasterEnabled) return false;

            string skillId;
            return CraftWorkshopLedger.TryGet(player.GetInstanceID(), feature, Time.time, out value, out skillId);
        }

        /// <summary>轻量版：只问「在不在」（不关心数值）。</summary>
        public static bool IsOn(Player player, CraftFeature feature)
        {
            float value;
            return TryGet(player, feature, out value);
        }

        /// <summary>该玩家当前生效的能力条数（探针用）。</summary>
        public static int CountOn(Player player)
        {
            if (player == null) return 0;
            int ownerId = player.GetInstanceID();
            int n = 0;
            for (int i = 0; i < CraftAutomationRules.CraftWorkshopFeatures.Count; i++)
            {
                CraftFeature feature = CraftAutomationRules.CraftWorkshopFeatures[i];
                float value;
                if (CraftWorkshopLedger.TryGet(ownerId, feature, Time.time, out value, out _)) n++;
            }
            return n;
        }

        /// <summary>退世界 / 定义库卸载清场（挂 <see cref="SkillSpecialHooks.ResetOnExitWorld"/>；返回清掉的条数）。</summary>
        public static int ClearAll()
        {
            return CraftWorkshopLedger.ClearAll();
        }

        /// <summary>cfg → 能力数值（钳制与映射单源 = Core <see cref="CraftAutomationRules.ResolveFeatureValue"/>）。</summary>
        private static float ResolveValue(CraftFeature feature)
        {
            int bonus = DouluoPlugin.CfgCraftUpgradeBonus != null
                ? DouluoPlugin.CfgCraftUpgradeBonus.Value
                : CraftAutomationRules.DefaultUpgradeBonus;
            float durability = DouluoPlugin.CfgCraftDurabilityMultiplier != null
                ? DouluoPlugin.CfgCraftDurabilityMultiplier.Value
                : CraftAutomationRules.DefaultDurabilityMultiplier;
            float costScale = DouluoPlugin.CfgCraftCostScale != null
                ? DouluoPlugin.CfgCraftCostScale.Value
                : CraftAutomationRules.DefaultCostScale;
            return CraftAutomationRules.ResolveFeatureValue(feature, bonus, durability, costScale);
        }

        private static string Safe(string s)
        {
            return string.IsNullOrEmpty(s) ? "-" : s;
        }

        private static void Log(string message)
        {
            if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogInfo("[CraftWorkshop] " + message);
        }
    }
}
