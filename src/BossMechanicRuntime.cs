using System;
using System.Collections.Generic;
using UnityEngine;

namespace DouluoDalu
{
    // M5-04 切片 S3+S4：Boss 机制垄断运行时（幻影召唤 + 战场级齐射 + 屏震 + Zone + Flight）。
    //
    // 消费 S1 的 BossMechanicRules 真源规格，按 Kind 委托分派：
    //   * Summon = 两档：真 AI 单位（S02 召根 TentaRoot / S03 召软泥 / S06 召虫，BossSummonUnitRuntime：
    //      友方化+自主索敌+TTL 自毁；m14 起 S02 也真单位化，每次 5 只环形小簇 + 原版召根起手音）
    //      + 幻影（B15 分裂/B20 投虱：透明发光渲染 + 独立伤害 tick + 6~8s TTL + 同屏上限 3~5）；
    //   * Volley  = 多落点齐射（复用 SkillPrimitiveRunner.Execute 的 overrideAimPoint 多点循环 + DdNovaRing 落点；
    //      S01 落雷 / S02·S04 空中扇形散射为两套专属演出；
    //      m11 试点新增第三套「原版载体直放」：S05 槽3 改原版火焰光束 projectile_beam（见 DdVanillaBeam））；
    //   * Shake   = 屏震（GameCamera.instance.AddShake 收口，强度按 BossMechanicRules 钳制）；
    //   * Obstacle= 两路径：限时实体障碍（S02/S04/B27；S08 冰柱随 m16 真身槽重排退役，委托 S2 的
    //      BossObstacleRuntime.SpawnFor）+
    //      天降陨石（S05 新星/S07 雨，DdMeteorStrike 多波驱动）；
    //   * Zone    = 毒域/酸域持续伤害（S4 装配，DdBossZone 独立 tick；**K-zone 起 Summon 不再伴生 Zone**——
    //     旧 SpawnZoneCompanion 已删，S03_zone/S06_zone 条目与 DispatchZone 原语按 A8 清尸波暂留）；
    //   * Flight  = S04 拍翼续航（S4 装配，TickFlightHover 被动悬停，复用 03 滑翔口径的钳 0）。
    //
    // 红线（工单 issue 04 拍板 1/2/3/8/9 + recon §B/§C/§E）：
    //   - 幻影**非敌对 AI、不可指挥**：纯 MonoBehaviour 演出 + 独立伤害 tick，零 MonsterAI、零 ZDO、零存档污染；
    //     真 AI 单位（P0 片 4）不属本条：原版生物实例 + 友方化，见 BossSummonUnitRuntime；
    //   - 幻影**独立实现**，不依赖 M7-05 SpiritPhantom（复用 SpawnSpirit/ProcAssets 透明发光材质范式，程序化网格零 AssetBundle）；
    //   - 联机本地演出：齐射/地刺/屏震/幻影仅本人可见；远端复用 DdSkillCastVisual 广播的接口由 S4 映射接入（此处留 dispatch 入口）。
    //     例外：真单位召唤（S03/S06/S07 灰烬）是 ZDO 联网实体，经原版 ZDO 路由双端可见（P0 片 4）。
    //   - 零 CSV、怪物名只走 Core 表、禁空 catch。

    /// <summary>
    /// 机制分派结果（m8-s07-meteor 片 4）：bool 两态不够用了。陨石天降是**两步操作**——
    /// 第一次按只把玩家带进「武装选点态」（既不扣费也不进冷却，更不能报「释放失败」），
    /// 必须与「真的发动了」分开。其余机制永远只返回 <see cref="Failed"/> / <see cref="Done"/>（行为零变）。
    /// </summary>
    public enum BossMechanicDispatchResult
    {
        /// <summary>没发动（参数缺失 / 自身拒绝 / 落点被拒 / 演出起不来）。</summary>
        Failed = 0,
        /// <summary>真的发动了（伤害/演出已落地）。</summary>
        Done = 1,
        /// <summary>只进入了选点准备态（尚未发动）：宿主不应记 CD、也不应报失败。</summary>
        Armed = 2
    }

    public static class BossMechanicRuntime
    {
        // 机制数值唯一真源已收编至 BossMechanicRules（M5-13）：召唤/领域半径、伤害系数、tick 间隔、
        // MechanicCdSeconds、ShakeRadius 等一律读 Core 常量（BossMechanicRules.*），此处不再散写。

        // 同屏幻影登记表（键 = 施法者；仅本地，退出世界由 ResetOnExitWorld 清空）
        private static readonly Dictionary<Player, List<DdSummonPhantom>> s_phantoms =
            new Dictionary<Player, List<DdSummonPhantom>>();

        // 最近一次齐射实际落点数（只读探针 dd_bossmechanic 用；未齐射过为 0）
        private static int s_lastVolleyPoints;

        /// <summary>当前存活幻影总数（跨施法者合计；只读探针用）。</summary>
        public static int ActivePhantomCount
        {
            get
            {
                int total = 0;
                foreach (KeyValuePair<Player, List<DdSummonPhantom>> kv in s_phantoms)
                {
                    List<DdSummonPhantom> list = kv.Value;
                    if (list == null) continue;
                    for (int i = 0; i < list.Count; i++)
                    {
                        if (list[i] != null) total++;
                    }
                }
                return total;
            }
        }

        /// <summary>最近一次齐射实际落点数（只读探针用；未齐射过为 0）。</summary>
        public static int LastVolleyPointCount => s_lastVolleyPoints;

        /// <summary>当前场景中存活实体障碍数（只读探针用；含远端同步实例；障碍为限时 ZDO 实体）。</summary>
        public static int ActiveObstacleCount
        {
            get
            {
                DdBossObstacleBehaviour[] all = UnityEngine.Object.FindObjectsByType<DdBossObstacleBehaviour>(FindObjectsSortMode.None);
                return all == null ? 0 : all.Length;
            }
        }

        /// <summary>
        /// 按机制规格统一分派（S4 映射接入调用点）。Volley 需要借用一张 CSV 技能计划
        /// （<paramref name="volleyPlan"/>，S4 从对应 Boss 的借用行解析），其余类型忽略该参数。
        /// 片 4：陨石天降也用这张借用计划（落地 AoE 的载体），语义见 <see cref="DispatchMeteorDescent"/>。
        /// m11（V1 断环修复）：<paramref name="volleyPlan"/> **可为 null** —— 原版载体档自带
        /// <c>VanillaBeamProfile.BorrowSkillId</c>，DispatchVolley 会照 <see cref="DispatchMeteor"/> 同款先例
        /// 自行 <c>TryGetPlan</c> 兜底（此前「档里写了借用行、运行时却只认入参」= 写了没人消费的断环）。
        /// </summary>
        public static bool Dispatch(Player caster, SoulState soul, BossMechanicSpec spec, SkillPrimitivePlan volleyPlan = null)
        {
            return DispatchDetailed(caster, soul, spec, volleyPlan) == BossMechanicDispatchResult.Done;
        }

        /// <summary>
        /// 带三态结果的 <see cref="Dispatch"/>（片 4：只有陨石天降会返回 Armed）。
        ///
        /// **片 6.3 安全网**：任何 <see cref="BossMechanicDispatchResult.Failed"/> 都必须带一条**用户可见的具体原因**。
        /// 这里捕获进入时的 <see cref="SkillCastFailureFeedback.ReportSerial"/>，若内核一路都没报过（下面那些
        /// 只 <c>LogWarn</c> 的路径、以及将来新加的），就在这里补一条**点名机制键**的兜底提示：
        /// 宁可给一句「机制「S07_meteor」未能释放」也不要让玩家只看到「释放失败」（后者定位不了任何事）。
        /// 这层是**地板**而非主路径 —— 具体原因由各分派函数自己报（见各函数内 Report）。
        /// </summary>
        public static BossMechanicDispatchResult DispatchDetailed(Player caster, SoulState soul, BossMechanicSpec spec, SkillPrimitivePlan volleyPlan = null)
        {
            int serial = SkillCastFailureFeedback.ReportSerial;
            BossMechanicDispatchResult result = DispatchDetailedCore(caster, soul, spec, volleyPlan);
            if (result == BossMechanicDispatchResult.Failed && SkillCastFailureFeedback.ReportSerial == serial)
            {
                string key = spec.Key ?? "?";
                LogWarn("DispatchDetailed: 机制 " + key + " 失败但无人上报原因（片 6.3 安全网接管）");
                SkillCastFailureFeedback.Report(null, SkillCastFailure.CasterUnavailable, "机制「" + key + "」未能释放");
            }
            return result;
        }

        /// <summary>真正的分派内核（外层 <see cref="DispatchDetailed"/> 负责「失败必带原因」的安全网）。</summary>
        private static BossMechanicDispatchResult DispatchDetailedCore(Player caster, SoulState soul, BossMechanicSpec spec, SkillPrimitivePlan volleyPlan)
        {
            if (caster == null || soul == null)
            {
                LogWarn("Dispatch: caster/soul null");
                SkillCastFailureFeedback.Report(null, SkillCastFailure.CasterUnavailable, "施法者状态不可用");
                return BossMechanicDispatchResult.Failed;
            }
            if (string.IsNullOrEmpty(spec.Key))
            {
                LogWarn("Dispatch: spec.Key empty");
                SkillCastFailureFeedback.Report(null, SkillCastFailure.DataMissing, "机制键为空");
                return BossMechanicDispatchResult.Failed;
            }

            // m14 S04 片 2：咆哮演出（原版 dragon_taunt 无视觉 prefab，只有 sfx_dragon_scream + 动画）。
            // 为什么不写在 case Shake 里：咆哮是「与机制类型无关的演出层」（哪些键带咆哮由 Core 的 BossRoarRules
            // 单源决定），写成 kind 专属会让「咆哮」与「屏震」两个语义强行缠在一起（验收/扩展都要多绕一层）。
            // 未登记咆哮档的机制键在这里零日志零开销返回 false —— 旧机制行为逐位不变。
            BossRoarRuntime.TryPlay(caster, spec.Key);

            switch (spec.Kind)
            {
                case BossMechanicKind.Summon:
                    return DispatchSummon(caster, soul, spec) ? BossMechanicDispatchResult.Done : BossMechanicDispatchResult.Failed;
                case BossMechanicKind.Volley:
                    return DispatchVolley(caster, soul, spec, volleyPlan) ? BossMechanicDispatchResult.Done : BossMechanicDispatchResult.Failed;
                case BossMechanicKind.Obstacle:
                    {
                        // P0 片 2：S05 陨石新星 / S07 陨石雨改走天降多波驱动（真天降 + 落地瞬时砸伤）；
                        // 其余 Obstacle（S02 根须 / S04 冰锥 / B27 树根；S08 自 m16 起无 Obstacle）保持旧 SpawnFor
                        // 实体路径零变化。
                        BossMeteorProfile meteor = BossMechanicRules.MeteorProfileFor(spec.Key);
                        if (meteor.Enabled)
                        {
                            return DispatchMeteor(caster, soul, spec, meteor, volleyPlan) ? BossMechanicDispatchResult.Done : BossMechanicDispatchResult.Failed;
                        }
                        return BossObstacleRuntime.SpawnFor(caster, soul, spec) ? BossMechanicDispatchResult.Done : BossMechanicDispatchResult.Failed;
                    }
                case BossMechanicKind.Zone:
                    return DispatchZone(caster, soul, spec) ? BossMechanicDispatchResult.Done : BossMechanicDispatchResult.Failed;
                case BossMechanicKind.Nova:
                    // m14 S05 槽 1 火焰新星：原版 Aoe 载体（aoe_nova）直放，见 VanillaNovaRules / DdVanillaNova。
                    return DispatchNova(caster, soul, spec, volleyPlan) ? BossMechanicDispatchResult.Done : BossMechanicDispatchResult.Failed;
                case BossMechanicKind.MeteorDescent:
                    return DispatchMeteorDescent(caster, soul, spec, volleyPlan);
                case BossMechanicKind.Teleport:
                    return DispatchTeleport(caster, soul, spec);
                case BossMechanicKind.PierceArea:
                    return DispatchPierce(caster, soul, spec, volleyPlan);
                case BossMechanicKind.Flight:
                    // Flight 为被动（拍翼续航），不占槽位；经 TickFlightHover 装配，此处按无操作成功。
                    return BossMechanicDispatchResult.Done;
                case BossMechanicKind.Shake:
                    ShakeScreen(caster.transform.position, spec.ShakeStrength);
                    return BossMechanicDispatchResult.Done;
                default:
                    LogWarn("Dispatch: kind " + spec.Kind + " (key=" + spec.Key + ") 尚未装配运行时");
                    SkillCastFailureFeedback.Report(null, SkillCastFailure.DataMissing,
                        "机制「" + spec.Key + "」的类型 " + spec.Kind + " 尚未装配");
                    return BossMechanicDispatchResult.Failed;
            }
        }

        // ============================================================================================
        // Teleport（m14-s06-queen）：真身槽 3「闪烁」
        // 与陨石天降同构：本方法只做分派 + 三态返回，位移本体全在
        // TraversalRuntime.TryCastMechanicBlink（复用 08 单的位移四态，不新造数学）。
        // ============================================================================================

        /// <summary>
        /// 真身槽 3 闪烁分派：位移由 <see cref="TraversalRuntime.TryCastMechanicBlink"/> 执行并自带失败反馈
        /// （死/骑乘/太近/未探索/被挡），这里只把 bool 翻成三态。
        /// <para>
        /// <b>CD 口径（微补片 G4 / V14，避免「注释说一套、账本做一套」）</b>：CD 长度仍是通用 6s
        /// （<see cref="BossMechanicRules.ResolveMechanicCdSeconds"/>），但**记账时机**由
        /// <see cref="BossMechanicRules.CommitsCooldownBeforeDispatch"/> 定为「分派成功后」——
        /// 即 `Done` 才记，`Failed`（落点被拒）**不记 CD**（= 尘裁决的拒绝退费）。所以此处返回
        /// `Failed` 不是「被拒也扣 6 秒」，而是「被拒什么都不花」，两种语义已由 Core 判据分家。
        /// </para>
        /// </summary>
        public static BossMechanicDispatchResult DispatchTeleport(Player caster, SoulState soul, BossMechanicSpec spec)
        {
            if (caster == null || soul == null)
            {
                LogWarn("DispatchTeleport: caster/soul null");
                SkillCastFailureFeedback.Report(null, SkillCastFailure.CasterUnavailable, "施法者状态不可用");
                return BossMechanicDispatchResult.Failed;
            }

            bool landed = TraversalRuntime.TryCastMechanicBlink(caster, soul, QueenSkillRules.TeleportActionName);
            return landed ? BossMechanicDispatchResult.Done : BossMechanicDispatchResult.Failed;
        }

        // ============================================================================================
        // PierceArea（m14-s06-queen 引入，m16 参数化）：S06 槽 4「穿刺地面」+ S08 右键/槽 1/4/5/6 五招。
        // 几何/演出/跳数全部在 Core 档（FrozenKingSkillRules.PierceProfileFor），本方法只做「取档 → 借用计划兜底 → 三态返回」，
        // 选敌与伤害在 QueenPierceRuntime 里（含多跳调度器 DdPierceAreaJumps）。
        // ============================================================================================

        /// <summary>
        /// 自身范围伤害分派。<paramref name="volleyPlan"/> = 真身映射里绑定的借用计划（S06 槽 4 = `S06_A03`，
        /// S08 各槽见 <see cref="BossMechanicRules"/>）；为 null 时按 Core 档里的借用 id 自行兜底解析
        /// （与光束/根刺/冰刺雨/陨石同一套「档里写了就必须有人消费」纪律）。
        /// </summary>
        public static BossMechanicDispatchResult DispatchPierce(
            Player caster, SoulState soul, BossMechanicSpec spec, SkillPrimitivePlan volleyPlan)
        {
            if (caster == null || soul == null)
            {
                LogWarn("DispatchPierce: caster/soul null");
                SkillCastFailureFeedback.Report(null, SkillCastFailure.CasterUnavailable, "施法者状态不可用");
                return BossMechanicDispatchResult.Failed;
            }

            // 按机制键取自档（S06 兼容默认行 / S08 五招各自一行）；未登记 = 表漂移，必须显式报。
            BossPierceAreaProfile profile = FrozenKingSkillRules.PierceProfileFor(spec.Key);
            if (!profile.Enabled)
            {
                LogWarn("DispatchPierce: key=" + spec.Key + " 未登记自身范围档（FrozenKingSkillRules.PierceProfileFor）");
                SkillCastFailureFeedback.Report(null, SkillCastFailure.DataMissing,
                    "机制「" + spec.Key + "」没有自身范围档");
                return BossMechanicDispatchResult.Failed;
            }

            SkillPrimitivePlan plan = volleyPlan;
            if (plan == null)
            {
                if (!SkillPrimitiveRunner.TryGetPlan(profile.BorrowSkillId, out plan) || plan == null)
                {
                    LogWarn("DispatchPierce: key=" + spec.Key + " 借用 CSV 技能计划缺失: " + profile.BorrowSkillId);
                    SkillCastFailureFeedback.Report(null, SkillCastFailure.DataMissing,
                        "伤害载体（" + profile.BorrowSkillId + "）未解析");
                    return BossMechanicDispatchResult.Failed;
                }
            }

            bool ok = QueenPierceRuntime.Cast(caster, soul, plan, profile, profile.ActionName);
            return ok ? BossMechanicDispatchResult.Done : BossMechanicDispatchResult.Failed;
        }

        /// <summary>
        /// 按 MechanicKey 解析并分派（S4 映射接入入口）。在 BossMechanicRules.MechanicFor(soulId) 中按 Key
        /// 精确匹配单条规格后委托 <see cref="Dispatch"/>；未知键落日志返回 false。
        /// 远端演出广播接口（DdSkillCastVisual，M7-05 合入后接入）在此处留标记，本单仅本地演出（拍板 2）。
        /// </summary>
        public static bool DispatchByKey(Player caster, SoulState soul, string mechanicKey, SkillPrimitivePlan volleyPlan = null)
        {
            return DispatchByKeyDetailed(caster, soul, mechanicKey, volleyPlan) == BossMechanicDispatchResult.Done;
        }

        /// <summary>带三态结果的 <see cref="DispatchByKey"/>（片 4：真身槽据此决定记不记 CD、报不报失败）。</summary>
        public static BossMechanicDispatchResult DispatchByKeyDetailed(Player caster, SoulState soul, string mechanicKey, SkillPrimitivePlan volleyPlan = null)
        {
            if (caster == null || soul == null)
            {
                LogWarn("DispatchByKey: caster/soul null");
                SkillCastFailureFeedback.Report(null, SkillCastFailure.CasterUnavailable, "施法者状态不可用");
                return BossMechanicDispatchResult.Failed;
            }
            if (string.IsNullOrEmpty(mechanicKey))
            {
                LogWarn("DispatchByKey: mechanicKey empty");
                SkillCastFailureFeedback.Report(null, SkillCastFailure.DataMissing, "真身槽位没有绑定机制键");
                return BossMechanicDispatchResult.Failed;
            }

            BossMechanicSpec found;
            if (!BossMechanicRules.TryGetSpec(soul.SoulId, mechanicKey, out found))
            {
                LogWarn("DispatchByKey: 未知机制键=" + mechanicKey + " (soul=" + soul.SoulId + ")");
                SkillCastFailureFeedback.Report(null, SkillCastFailure.DataMissing,
                    "机制键「" + mechanicKey + "」不在 " + (soul.SoulId ?? "?") + " 的机制表里");
                return BossMechanicDispatchResult.Failed;
            }

            BossMechanicDispatchResult result = DispatchDetailed(caster, soul, found, volleyPlan);
            BroadcastSkillCastVisual(caster, mechanicKey);
            return result;
        }

        // ============================================================================================
        // MeteorDescent（m8-s07-meteor 片 4）：真身槽 3「陨石天降」
        // 落点校验与俯冲演出**全部复用普通魂技那条链**（与片 2/3 的同一套：JudgedMarkedPointLanding →
        // MeteorDescentRuntime.TryBegin），本方法只做三件事：按 Core 判据分流（演出中拒绝 / 无落点武装 /
        // 有落点施放）+ 反馈 + 三态返回。
        // ============================================================================================

        /// <summary>
        /// 真身槽 3 陨石天降分派。落点校验/远程传送/演出全在 <see cref="TraversalRuntime.TryCastMeteorDescent"/>，
        /// 本方法只管「往哪个去向走」。
        /// <paramref name="landingPlan"/> = 真身映射借用的 CSV 计划（S07_A02「龙威」），只作落地 AoE 的载体
        /// （真身怪物技不落 CSV，无法给陨石单开一行；借用行与 S07_obstacle 陨石雨砸伤同源）。
        /// </summary>
        public static BossMechanicDispatchResult DispatchMeteorDescent(
            Player caster, SoulState soul, BossMechanicSpec spec, SkillPrimitivePlan landingPlan)
        {
            if (caster == null || soul == null)
            {
                LogWarn("DispatchMeteorDescent: caster/soul null");
                SkillCastFailureFeedback.Report(null, SkillCastFailure.CasterUnavailable, "施法者状态不可用");
                return BossMechanicDispatchResult.Failed;
            }

            // 去向判定单源在 Core。为什么「演出中」必须在这里再挡一次：真身槽键确实也过 SkillSystem.Cast 的
            // 陨石闸，但 `dd_bossmechanic cast` 这类旁路根本不进那条闸。
            // 片 6.1（B-9）：判据用 IsActive 而不是 IsLockingInput —— 后者在 Teleporting 阶段是 false
            //（传送在途我们不锁输入），会把「演出进行中」误判成没演出，让玩家在传送途中再按一发。
            MeteorTriggerAction action = MeteorDescentRules.ResolveTriggerAction(
                MeteorDescentRuntime.IsActive, Minimap.IsOpen(), SkillTargetProvider.HasMapPoint);

            switch (action)
            {
                case MeteorTriggerAction.RejectPerforming:
                    SkillCastFailureFeedback.Report(null, SkillCastFailure.CasterUnavailable, "陨石俯冲中");
                    return BossMechanicDispatchResult.Failed;

                case MeteorTriggerAction.RejectMapOpen:
                    // 地图盖满屏幕时开演 = 玩家只能看 UI 在飞。不扣费不进 CD，落点保留。
                    // 片 6.3（端内残余 bug）：以前这里只 ShowMsg，没走统一失败反馈 ⇒ ReportSerial 不变 ⇒
                    // 上层 TrueBodyInput 会再补一句「陨石天降 释放失败」，玩家看到「先关掉大地图」+「释放失败」两条。
                    // 现在走 Report（原因码用 CasterUnavailable = 「当前状态无法施放」，细节带上该做什么）。
                    SkillCastFailureFeedback.Report(null, SkillCastFailure.CasterUnavailable,
                        "先关掉大地图（M）再按 3 陨石俯冲");
                    return BossMechanicDispatchResult.Failed;

                case MeteorTriggerAction.ArmMapPointPick:
                    // 武装态可切换（第二次按 = 取消）：与普通魂技链（SkillSystem.CastSkill）同一套交互口径。
                    if (MapPointPickRuntime.IsArmed)
                    {
                        MapPointPickRuntime.Disarm();
                        DouluoPlugin.ShowMsg("陨石选点：已取消（再按 3 可重新开始选点）");
                    }
                    else
                    {
                        // 真身期提示写明键位（普通形态没有这个入口，别再让玩家去找「技能键」）。
                        MapPointPickRuntime.Arm("陨石选点：真身内打开大地图中键选落点（30 秒内有效），再按 3 施放");
                    }
                    return BossMechanicDispatchResult.Armed;

                default:
                    if (landingPlan == null)
                    {
                        LogWarn("DispatchMeteorDescent: 落地载荷载体计划缺失（借用 skill_id 未解析）");
                        SkillCastFailureFeedback.Report(null, SkillCastFailure.DataMissing, "落地载荷载体（S07_A02）未解析");
                        return BossMechanicDispatchResult.Failed;
                    }
                    bool ok = TraversalRuntime.TryCastMeteorDescent(caster, soul, landingPlan, "真身");
                    return ok ? BossMechanicDispatchResult.Done : BossMechanicDispatchResult.Failed;
            }
        }

        // ============================================================================================
        // Summon：真单位（S02/S03/S06，BossSummonUnitRuntime）+ 幻影（B15/B20）两档
        // ============================================================================================

        public static bool DispatchSummon(Player caster, SoulState soul, BossMechanicSpec spec)
        {
            if (caster == null || soul == null)
            {
                LogWarn("DispatchSummon: caster/soul null");
                return false;
            }
            if (spec.Kind != BossMechanicKind.Summon)
            {
                LogWarn("DispatchSummon: spec kind=" + spec.Kind + " 不是 Summon (key=" + spec.Key + ")");
                return false;
            }

            int cap = BossMechanicRules.ClampSummonCap(spec.SummonCap);

            // m14 S03：骷髅混合召（原版 bonemass_spawn = Skeleton/Blob 逐只随机）——逐只走真单位链，
            // 不实例化 bonemass_spawn（它不友方化，会召出敌对单位）。K-zone 起全部召唤路径都不再伴生毒域/酸域。
            if (BossMechanicRules.MixedSummonUsesRealUnits(spec.Key))
            {
                return BossSummonUnitRuntime.SpawnMixedFor(caster, soul, spec) > 0;
            }

            if (BossMechanicRules.SummonUsesRealUnits(spec.Key))
            {
                // P0 片 4：真 AI 单位路径（S02 召根 TentaRoot / S03 召软泥 / S06 召虫）——友方化 + 自主索敌
                // + TTL 自毁，详见 BossSummonUnitRuntime（m14 起 S02 由幻影改真单位，每次 5 只 + 原版召根音）；
                // B15 分裂 / B20 投虱 仍走下方幻影路径。
                bool spawned = BossSummonUnitRuntime.SpawnFor(caster, soul, spec);
                return spawned;
            }

            List<DdSummonPhantom> list = GetOrCreatePhantomList(caster);
            PruneDestroyed(list);

            // 09 refine#2：腾位**只淘汰本机制来源**的幻影（此前无差别淘汰 list[0]，
            // 会把其它来源（另一个机制 key / payload 召唤）的幻影提前清掉）。
            // 口径单源 SkillSummonRoster.SelectEvictions；单召唤机制的武魂行为不变。
            EvictSameSource(list, spec.Key, cap, 1);

            Vector3 pos = ResolveSummonPosition(caster);
            Color color = PhantomColor(soul);

            var go = new GameObject("dd_summon_phantom");
            go.transform.position = pos;
            var phantom = go.AddComponent<DdSummonPhantom>();
            phantom.Init(caster, soul, spec.Key, color);
            list.Add(phantom);

            DdNovaRing.Spawn(pos, color, 2.0f, 0.4f);
            SkillSystem.SpawnVfx("vfx_HitSparks", pos + Vector3.up * 0.9f);

            if (DouluoPlugin.Log != null)
            {
                DouluoPlugin.Log.LogInfo("[BossMechanic] summon key=" + spec.Key + " cap=" + cap
                    + " active=" + list.Count + " ttl=" + BossMechanicRules.DefaultSummonTtlSeconds.ToString("0.#"));
            }

            return true;
        }

        /// <summary>
        /// M8-09：参数驱动的召唤（payload `summon` 的运行时消费端，**阶段 1 本地口径**）。
        /// 几个关键不变量（refine#2 修正后）：
        ///   * **本次出几只** = <see cref="SummonParams.EffectiveCount"/>（1~5）；**共享登记表上限** = 
        ///     <see cref="SkillSummonRoster.CapFor"/>（单源 <see cref="BossMechanicRules.ClampSummonCap"/> 3~5）——
        ///     两个数不得混用（混用会把「只召 1 只」误钳成 3 只）；
        ///   * 腾位**只淘汰同来源**幻影（payload 与机制召唤各算一源），绝不清其它来源（见 
        ///     <see cref="SkillSummonRoster.SelectEvictions"/>）；
        ///   * 排布用 <see cref="SkillEntityLayout.ComputeOffsets"/> 纯函数算偏移，零随机源漂移（同种子可复现）；
        ///   * 登销靠登记表 + OnDestroy 自动注销，不存在「下线残留 / 存栏膨胀」；
        ///   * 零 ZDO、零 RPC：召唤物只在本机可见（跟端同步归 13 单）。
        /// 返回实际生成数量（0 = 失败/被拒）。
        /// </summary>
        public static int SpawnSummons(
            Player caster,
            SoulState soul,
            SkillPrimitivePlan plan,
            SummonParams p,
            Vector3 center,
            int casterSeed,
            int skillSeed)
        {
            if (caster == null || soul == null || p == null) return 0;

            int spawnCount = p.EffectiveCount;                       // 本次出几只
            int cap = SkillSummonRoster.CapFor(spawnCount);           // 共享登记表上限（3~5）
            float ttl = p.EffectiveLifetime;
            float scale = p.EffectiveScale;

            string key = plan != null && !string.IsNullOrEmpty(plan.SkillId) ? plan.SkillId : "dd_summon_payload";
            Color color = PhantomColor(soul);

            List<DdSummonPhantom> list = GetOrCreatePhantomList(caster);
            PruneDestroyed(list);
            EvictSameSource(list, key, cap, spawnCount);

            IReadOnlyList<DdVec3> offsets = SkillEntityLayout.ComputeOffsets(p, casterSeed, skillSeed);
            int spawned = 0;
            for (int i = 0; i < offsets.Count; i++)
            {
                DdVec3 off = offsets[i];
                Vector3 pos = SnapToGround(center + new Vector3(off.X, 0f, off.Z));
                var go = new GameObject("dd_summon_phantom");
                go.transform.position = pos;
                var phantom = go.AddComponent<DdSummonPhantom>();
                phantom.Init(caster, soul, key, color, ttl, scale);
                list.Add(phantom);
                spawned++;

                DdNovaRing.Spawn(pos, color, 1.6f * scale, 0.35f);
                SkillSystem.SpawnVfxScaled("vfx_HitSparks", pos + Vector3.up * 0.9f, 1f, key);
            }

            if (DouluoPlugin.Log != null)
            {
                DouluoPlugin.Log.LogInfo("[Summon] payload key=" + key + " count=" + spawnCount + " cap=" + cap
                    + " spawned=" + spawned + " active=" + list.Count + " ttl=" + ttl.ToString("0.#")
                    + " scale=" + scale.ToString("0.##") + " formation=" + SkillFormationVocabulary.ToWire(p.Formation));
            }
            return spawned;
        }

        /// <summary>
        /// 09 refine#2：按「同来源」腾位（淘汰最老），返回实际淘汰个数。
        /// 口径单源在 <see cref="SkillSummonRoster.SelectEvictions"/>；本方法只负责按下标落地销毁。
        /// </summary>
        private static int EvictSameSource(List<DdSummonPhantom> list, string sourceKey, int cap, int incoming)
        {
            if (list == null || list.Count == 0) return 0;
            var keys = new List<string>(list.Count);
            for (int i = 0; i < list.Count; i++)
            {
                DdSummonPhantom ph = list[i];
                keys.Add(ph != null ? ph.SourceKey : "");
            }
            IReadOnlyList<int> evictions = SkillSummonRoster.SelectEvictions(keys, sourceKey, cap, incoming);
            if (evictions.Count == 0) return 0;
            // 倒序删，防下标位移
            for (int i = evictions.Count - 1; i >= 0; i--)
            {
                int index = evictions[i];
                if (index < 0 || index >= list.Count) continue;
                DdSummonPhantom victim = list[index];
                list.RemoveAt(index);
                if (victim != null) victim.ForceDestroy();
            }
            return evictions.Count;
        }

        private static List<DdSummonPhantom> GetOrCreatePhantomList(Player caster)
        {
            List<DdSummonPhantom> list;
            if (!s_phantoms.TryGetValue(caster, out list))
            {
                list = new List<DdSummonPhantom>();
                s_phantoms[caster] = list;
            }
            return list;
        }

        private static void PruneDestroyed(List<DdSummonPhantom> list)
        {
            for (int i = list.Count - 1; i >= 0; i--)
            {
                if (list[i] == null) list.RemoveAt(i);
            }
        }

        internal static void UnregisterPhantom(Player caster, DdSummonPhantom phantom)
        {
            if (caster == null || phantom == null) return;
            List<DdSummonPhantom> list;
            if (!s_phantoms.TryGetValue(caster, out list)) return;
            list.Remove(phantom);
            if (list.Count == 0) s_phantoms.Remove(caster);
        }

        private static Vector3 ResolveSummonPosition(Player caster)
        {
            Vector3 aim = SkillProjectiles.AimPoint(caster);
            return SnapToGround(aim);
        }

        private static Color PhantomColor(SoulState soul)
        {
            if (soul == null) return new Color(0.65f, 0.85f, 1f, 1f);
            string ct = BeastFormRules.ClawDamageType(soul.SoulId);
            switch (ct)
            {
                case "fire": return new Color(1f, 0.55f, 0.25f, 1f);
                case "frost": return new Color(0.6f, 0.85f, 1f, 1f);
                case "poison": return new Color(0.55f, 1f, 0.55f, 1f);
                case "lightning": return new Color(1f, 0.9f, 0.3f, 1f);
                case "blunt": return new Color(0.85f, 0.8f, 0.7f, 1f);
                default: return new Color(0.65f, 0.85f, 1f, 1f);
            }
        }

        // ============================================================================================
        // Volley：战场级多落点齐射（overrideAimPoint 消费）
        // ============================================================================================

        public static bool DispatchVolley(Player caster, SoulState soul, BossMechanicSpec spec, SkillPrimitivePlan plan)
        {
            if (caster == null || soul == null)
            {
                LogWarn("DispatchVolley: caster/soul null");
                return false;
            }
            if (spec.Kind != BossMechanicKind.Volley)
            {
                LogWarn("DispatchVolley: spec kind=" + spec.Kind + " 不是 Volley (key=" + spec.Key + ")");
                return false;
            }
            // m11 V1：原版载体档自带借用行 ⇒ 入参 plan 为 null 时自行兜底解析（照 DispatchMeteor 先例同构）。
            // 非 beam 档（落雷/扇形/旧环状）语义不变：plan 仍必须由调用方提供。
            VanillaBeamProfile beamProfile = VanillaBeamRules.BeamProfileFor(spec.Key);
            if (plan == null && beamProfile.Enabled && !string.IsNullOrEmpty(beamProfile.BorrowSkillId))
            {
                if (!SkillPrimitiveRunner.TryGetPlan(beamProfile.BorrowSkillId, out plan) || plan == null)
                {
                    LogWarn("DispatchVolley: key=" + spec.Key + " 借用 CSV 技能计划缺失: " + beamProfile.BorrowSkillId);
                    return false;
                }
            }
            // m12：原版根刺弹幕档同样自带借用行（S02 借 S06_A03）⇒ 与 beam 同构兜底。
            // 为什么另起一段而不是合并取档：两根档的键互斥（RootBarrageRules 表与 VanillaBeamRules 表零重叠），
            // 但 plan==null 的调用方两条都要能兜住 —— 合并会把 m11 已验证的兜底语句改写（路径 A：m11 零触碰）。
            RootBarrageProfile rootBarrage = RootBarrageRules.RootBarrageProfileFor(spec.Key);
            if (plan == null && rootBarrage.Enabled && !string.IsNullOrEmpty(rootBarrage.BorrowSkillId))
            {
                if (!SkillPrimitiveRunner.TryGetPlan(rootBarrage.BorrowSkillId, out plan) || plan == null)
                {
                    LogWarn("DispatchVolley: key=" + spec.Key + " 借用 CSV 技能计划缺失: " + rootBarrage.BorrowSkillId);
                    return false;
                }
            }
            // m14-s06-queen：原版酸液弹幕档（S06 借 S06_A03）——与上两条同构兜底（三条档的键互斥）。
            QueenSpitProfile spit = QueenSkillRules.SpitProfileFor(spec.Key);
            if (plan == null && spit.Enabled && !string.IsNullOrEmpty(spit.BorrowSkillId))
            {
                if (!SkillPrimitiveRunner.TryGetPlan(spit.BorrowSkillId, out plan) || plan == null)
                {
                    LogWarn("DispatchVolley: key=" + spec.Key + " 借用 CSV 技能计划缺失: " + spit.BorrowSkillId);
                    return false;
                }
            }
            // m14：原版毒云载体档（S03 借 S03_A02）——同一套兜底，表与前三张互斥。
            VanillaAoeCloudProfile cloud = VanillaAoeCloudRules.CloudProfileFor(spec.Key);
            if (plan == null && cloud.Enabled && !string.IsNullOrEmpty(cloud.BorrowSkillId))
            {
                if (!SkillPrimitiveRunner.TryGetPlan(cloud.BorrowSkillId, out plan) || plan == null)
                {
                    LogWarn("DispatchVolley: key=" + spec.Key + " 借用 CSV 技能计划缺失: " + cloud.BorrowSkillId);
                    return false;
                }
            }
            // m16 S08：冰刺雨档（范略 A 第四棒路线 B，自管高空撒布）——同一套兜底，表与前四张互斥。
            FrozenKingSpikeProfile spike = FrozenKingSkillRules.SpikeProfileFor(spec.Key);
            if (plan == null && spike.Enabled && !string.IsNullOrEmpty(spike.BorrowSkillId))
            {
                if (!SkillPrimitiveRunner.TryGetPlan(spike.BorrowSkillId, out plan) || plan == null)
                {
                    LogWarn("DispatchVolley: key=" + spec.Key + " 借用 CSV 技能计划缺失: " + spike.BorrowSkillId);
                    return false;
                }
            }
            if (plan == null)
            {
                LogWarn("DispatchVolley: key=" + spec.Key + " 缺少借用 CSV 技能计划（调用方未提供，且本次机制键无自带 BorrowSkillId）");
                return false;
            }

            Vector3 center = SnapToGround(SkillProjectiles.AimPoint(caster));
            int count = BossMechanicRules.ClampVolleyCount(spec.VolleyCount);
            IReadOnlyList<DdVec3> offsets = BossMechanicRules.ComputeVolleyOffsets(count, BossMechanicRules.DefaultVolleySpread);
            Color color = PhantomColor(soul);

            // P0 片 1b：S01 雷电齐射改「自上而下落雷」演出（落点预告 → 延迟 → 雷击瞬时结算）。
            // 伤害计划（借用 S01_A09）不变，只把「即时环状落点 + 立即结算」换成落雷时间轴。
            bool skyStrike = BossMechanicRules.VolleyUsesLightningStrike(spec.Key);
            // P0 片 3：S02 根刺投射 / S04 冰晶弹幕改空中扇形散射投射物（借用投射行 + 扇角逐发 Execute）；
            // m11 试点：S05 槽3 改「原版载体直放」（原版 projectile_beam + HitData 注入，见 DdVanillaBeam）；
            // m12：S02 槽3 从扇形改「原版根刺弹幕直放」（gdking_root_projectile 25 连发，见 DdRootBarrage）；
            // 其余 Volley（B04 角挑）保持原环状落点 + 立即结算零变化；S08 冰刺雨走自管撒布（m16）。
            // 分支顺序（源码锁钉住）：skyStrike → beam → rootBarrage → spit → aoeCloud → spikeRain → fan → 旧环状回落
            // （spikeRain 键与前三／四张零重叠，且与 fan 互斥：S08 冰刺雨不在 VolleyFanProfileFor 表里）。
            BossVolleyFanProfile fan = BossMechanicRules.VolleyFanProfileFor(spec.Key);
            // beam 档已在方法入口解析（V1：借用行兜底要用），此处复用，禁止二次取档（防同语义两处各写）
            VanillaBeamProfile beam = beamProfile;

            int fired = 0;
            if (skyStrike)
            {
                for (int i = 0; i < offsets.Count; i++)
                {
                    Vector3 point = SnapToGround(new Vector3(center.x + offsets[i].X, center.y, center.z + offsets[i].Z));
                    // 多落点各挂一个落雷驱动：预告期内地面辉光+扩散环，到点雷击瞬时演出并结算同一张借用计划
                    DdSkyLightningStrike.Spawn(
                        caster, soul, plan, point, color,
                        BossMechanicRules.LightningStrikeTelegraphSeconds + i * BossMechanicRules.LightningStrikeStaggerSeconds);
                    fired++;
                }
            }
            else if (beam.Enabled)
            {
                // m11 原版载体直放：实例化原版 projectile_beam，20 连发 × 0.1s，命中即毁（原版保真）；
                // 伤害 = 借用计划总量 ÷ 发数（发射时刻算好，不吃真身乘区），减速在 m_onHit 后置补挂。
                // 发数取档内 BurstCount（不沿用 spec.VolleyCount —— 该键的「3 落点」语义已被本载体取代）。
                fired = DdVanillaBeam.Spawn(caster, soul, plan, center, beam) ? beam.BurstCount : 0;
            }
            else if (rootBarrage.Enabled)
            {
                // m12 原版根刺弹幕直放：实例化原版 gdking_root_projectile，25 连发 × 0.1s + 两轴散布抖动；
                // 伤害 = 借用计划总量 ÷ 发数 × 5（发射时刻算好，不吃真身乘区），无减速 / 零染色 /
                // 手感回填根刺值（force0 / 不可格挡 / 不可闪避 / backstab4）。
                // 发数取档内 BurstCount（不沿用 spec.VolleyCount —— 该键的「5 发扇形」语义已被本载体取代）。
                fired = DdRootBarrage.Spawn(caster, soul, plan, center, rootBarrage) ? rootBarrage.BurstCount : 0;
            }
            else if (spit.Enabled)
            {
                // m14 原版酸液弹幕直放（范式 A 第三棒）：实例化原版 SeekerQueen_projectile_spit，20 连发 × 0.1s +
                // 两轴散布 + 弹道抬升；**实例剥 m_spawnOnHit**（防敌对 SeekerBrood 孵化）。
                // 伤害 = 借用计划总量 ÷ 发数 × 1（发射时刻算好，不吃真身乘区）；aoe1.5 溅射 / 命中残留 1s /
                // 命中特效全由 prefab 自带（本类不改）。
                // 发数取档内 BurstCount（不沿用 spec.VolleyCount —— 虽两者眼下同为 20，语义归属必须是档）。
                fired = DdQueenSpit.Spawn(caster, soul, plan, center, spit) ? spit.BurstCount : 0;
            }
            else if (cloud.Enabled)
            {
                // m14 原版毒云直放：实例化原版 bonemass_aoe（r9 / ttl15 / 每跳1s），伤害 = 借用计划总量 × 8 ÷ 15 注入
                // （m_skill=None 与 S05 新星统一，无技能税；8 = 保旧毒域 8 份 ⇒ 站满 15 跳 = 旧毒域总输出）
                // （施放时刻算好，不吃真身乘区），零染色（prefab 自带毒绿点光+4×PS），零 SE（原版毒是伤害类型）。
                // 落点取瞄准点（单点一片云；spec.VolleyCount=1 的语义已被载体取代）。
                fired = VanillaAoeCloudRuntime.Spawn(caster, soul, plan, center, cloud) ? 1 : 0;
            }
            else if (spike.Enabled)
            {
                // m16 原版冰刺雨（路线 B：自管撒布）：从施法者上方 15m、r30 散布生成 projectile_spikes_frozenking，
                // 每发以 **15 m/s 朝目标初速**（原版非零初速）+ prefab 自带 gravity15 斜射下坠；
                // 伤害 = 借用计划总量 × 1 ÷ 20 逐发注入（发数取档内 ShotCount，不沿用 spec.VolleyCount）。
                fired = DdFrozenKingSpike.Spawn(caster, soul, plan, center, spike) ? spike.ShotCount : 0;
            }
            else if (fan.Enabled)
            {
                // 空中扇形散射：发数沿用 spec.VolleyCount，连发错峰 0.07s，每发按扇角 overrideAimPoint 结算
                // （弹道/命中/伤害全部走 DdPrimitiveProjectile 既有消费路径，零新弹道体系）
                DdVolleyFan.Spawn(caster, soul, plan, center, count, fan);
                fired = count;
            }
            else
            {
                for (int i = 0; i < offsets.Count; i++)
                {
                    Vector3 point = SnapToGround(new Vector3(center.x + offsets[i].X, center.y, center.z + offsets[i].Z));
                    DdNovaRing.Spawn(point, color, 1.6f, 0.35f);
                    // 多落点消费 overrideAimPoint：同一张计划在 N 个落点各执行一次（SkillPrimitiveRunner.Execute 免冷却/免魂耗）
                    SkillPrimitiveRunner.Execute(caster, soul, plan, null, point);
                    fired++;
                }
            }

            if (spec.ShakeStrength > 0f)
            {
                ShakeScreen(center, spec.ShakeStrength);
            }

            s_lastVolleyPoints = fired;
            if (DouluoPlugin.Log != null)
            {
                DouluoPlugin.Log.LogInfo("[BossMechanic] volley key=" + spec.Key + " points=" + fired
                    + " shake=" + spec.ShakeStrength.ToString("0.#"));
            }
            return fired > 0;
        }

        // ============================================================================================
        // Obstacle 天降陨石：S05 陨石新星 / S07 陨石雨（P0 片 2，替代旧一次性地面岩柱）
        // ============================================================================================

        /// <summary>
        /// 天降陨石分派：按 <see cref="BossMechanicRules.MeteorProfileFor"/> 参数档拉起 <see cref="DdMeteorStrike"/> 多波驱动。
        /// 借用 CSV 计划（参数档 BorrowSkillId，S05 借 S05_A06 / S07 借 S07_A02；<paramref name="volleyPlan"/> 已有则优先）在
        /// 落地瞬时按 overrideAimPoint 结算；屏震沿用 spec.ShakeStrength（S05/S07 = ShakeHeavy 1.0）。
        /// </summary>
        public static bool DispatchMeteor(Player caster, SoulState soul, BossMechanicSpec spec, BossMeteorProfile profile, SkillPrimitivePlan volleyPlan)
        {
            if (caster == null || soul == null)
            {
                LogWarn("DispatchMeteor: caster/soul null");
                return false;
            }
            if (!profile.Enabled)
            {
                LogWarn("DispatchMeteor: key=" + spec.Key + " 未启用陨石驱动");
                return false;
            }

            SkillPrimitivePlan plan = volleyPlan;
            if (plan == null && !string.IsNullOrEmpty(profile.BorrowSkillId))
            {
                if (!SkillPrimitiveRunner.TryGetPlan(profile.BorrowSkillId, out plan) || plan == null)
                {
                    LogWarn("DispatchMeteor: key=" + spec.Key + " 借用 CSV 技能计划缺失: " + profile.BorrowSkillId);
                    return false;
                }
            }
            if (plan == null)
            {
                LogWarn("DispatchMeteor: key=" + spec.Key + " 缺少借用 CSV 技能计划（BossMeteorProfile.BorrowSkillId 需提供）");
                return false;
            }

            Vector3 center = SnapToGround(SkillProjectiles.AimPoint(caster));
            Color color = PhantomColor(soul);
            DdMeteorStrike.Spawn(caster, soul, plan, spec, profile, center, color);

            if (DouluoPlugin.Log != null)
            {
                DouluoPlugin.Log.LogInfo("[BossMechanic] meteor key=" + spec.Key
                    + " waves=" + profile.Waves + " perWave=" + profile.PerWaveCount
                    + " spread=" + profile.SpreadRadiusMeters.ToString("0.#")
                    + " fall=" + profile.FallSeconds.ToString("0.#")
                    + " residual=" + (profile.SpawnResidual ? "on" : "off")
                    + " borrow=" + profile.BorrowSkillId);
            }
            return true;
        }

        // ============================================================================================
        // Nova：原版 Aoe 载体直放（m14 S05 火焰新星）
        // ============================================================================================

        /// <summary>
        /// 原版 Aoe 载体分派（m14）：按 <see cref="VanillaNovaRules.NovaProfileFor"/> 参数档拉起
        /// <see cref="DdVanillaNova.Spawn"/>。借用 CSV 计划（档内 <c>BorrowSkillId</c>；<paramref name="volleyPlan"/>
        /// 已有则优先）只消费 <c>damage</c> 块；屏震沿用 spec.ShakeStrength（S05_nova = 轻）。
        /// 失败路径都能给出具体原因（档未启用 / 借用计划缺失 / 载体生成失败），不让外层安全网盖成「未能释放」。
        /// </summary>
        public static bool DispatchNova(Player caster, SoulState soul, BossMechanicSpec spec, SkillPrimitivePlan volleyPlan)
        {
            if (caster == null || soul == null)
            {
                LogWarn("DispatchNova: caster/soul null");
                return false;
            }
            if (spec.Kind != BossMechanicKind.Nova)
            {
                LogWarn("DispatchNova: spec kind=" + spec.Kind + " 不是 Nova (key=" + spec.Key + ")");
                return false;
            }

            VanillaNovaProfile profile = VanillaNovaRules.NovaProfileFor(spec.Key);
            if (!profile.Enabled)
            {
                LogWarn("DispatchNova: key=" + spec.Key + " 未启用原版 Aoe 载体档");
                SkillCastFailureFeedback.Report(null, SkillCastFailure.DataMissing,
                    "机制「" + spec.Key + "」没有可用的原版新星载体档");
                return false;
            }

            SkillPrimitivePlan plan = volleyPlan;
            if (plan == null && !string.IsNullOrEmpty(profile.BorrowSkillId))
            {
                if (!SkillPrimitiveRunner.TryGetPlan(profile.BorrowSkillId, out plan) || plan == null)
                {
                    LogWarn("DispatchNova: key=" + spec.Key + " 借用 CSV 技能计划缺失: " + profile.BorrowSkillId);
                    SkillCastFailureFeedback.Report(null, SkillCastFailure.DataMissing,
                        "新星伤害计划缺失（" + profile.BorrowSkillId + "）");
                    return false;
                }
            }
            if (plan == null)
            {
                LogWarn("DispatchNova: key=" + spec.Key + " 缺少借用 CSV 技能计划（VanillaNovaProfile.BorrowSkillId 需提供）");
                SkillCastFailureFeedback.Report(null, SkillCastFailure.DataMissing, "新星缺少伤害计划");
                return false;
            }

            Vector3 center = DdVanillaNova.CenterFor(caster, profile);
            if (!DdVanillaNova.Spawn(caster, soul, plan, center, profile))
            {
                // 具体原因已由 DdVanillaNova 逐条 LogWarning（取件/组件/伤害计划）；此处只补一条用户可见句。
                SkillCastFailureFeedback.Report(null, SkillCastFailure.DataMissing, "火焰新星载体未能生成");
                return false;
            }

            // 屏震：与火场落下同一帧、以火场中心为有感原点（演出 fx 的 CamShaker 已在克隆期剥离 ⇒ 震屏只有这一处来源）。
            if (spec.ShakeStrength > 0f) ShakeScreen(center, spec.ShakeStrength);

            if (DouluoPlugin.Log != null)
            {
                DouluoPlugin.Log.LogInfo("[BossMechanic] nova key=" + spec.Key
                    + " radius=" + profile.RadiusMeters.ToString("0.#")
                    + " ttl=" + profile.TtlSeconds.ToString("0.#")
                    + " shake=" + spec.ShakeStrength.ToString("0.##")
                    + " borrow=" + profile.BorrowSkillId);
            }
            return true;
        }

        // ============================================================================================
        // Zone：毒域/酸域持续伤害（S4 装配）
        // ============================================================================================

        public static bool DispatchZone(Player caster, SoulState soul, BossMechanicSpec spec)
        {
            if (caster == null || soul == null)
            {
                LogWarn("DispatchZone: caster/soul null");
                return false;
            }
            if (spec.Kind != BossMechanicKind.Zone)
            {
                LogWarn("DispatchZone: spec kind=" + spec.Kind + " 不是 Zone (key=" + spec.Key + ")");
                return false;
            }

            Vector3 center = SnapToGround(SkillProjectiles.AimPoint(caster));
            Color color = ZoneColor(spec.Key);

            var go = new GameObject("dd_boss_zone");
            go.transform.position = center;
            var zone = go.AddComponent<DdBossZone>();
            zone.Init(caster, soul, spec.Key, color);

            DdNovaRing.Spawn(center, color, BossMechanicRules.ZoneRadius, 0.5f);
            SkillSystem.SpawnVfx("vfx_HitSparks", center + Vector3.up * 0.6f);

            if (DouluoPlugin.Log != null)
            {
                DouluoPlugin.Log.LogInfo("[BossMechanic] zone key=" + spec.Key
                    + " radius=" + BossMechanicRules.ZoneRadius.ToString("0.#") + " ttl=" + BossMechanicRules.ZoneDurationSeconds.ToString("0.#"));
            }
            return true;
        }

        private static Color ZoneColor(string mechanicKey)
        {
            if (mechanicKey == "S03_zone") return new Color(0.45f, 1f, 0.4f, 1f);   // 毒域 绿
            if (mechanicKey == "S06_zone") return new Color(0.8f, 0.95f, 0.3f, 1f); // 酸域 黄绿
            return new Color(0.65f, 0.85f, 1f, 1f);
        }

        internal static string ZoneDamageType(string mechanicKey)
        {
            if (mechanicKey == "S03_zone") return "poison"; // 毒域
            if (mechanicKey == "S06_zone") return "pierce"; // 酸域（酸演出，§P4 穿刺）
            return "damage";
        }

        // ============================================================================================
        // Flight：S04 拍翼续航（S4 装配，被动）
        // ============================================================================================

        /// <summary>
        /// S04 拍翼续航（拍板 7 A 方案）：真身期飞行 Boss（S04）空中按住跳跃键时，垂直速度钳到 0（悬停）
        /// 而非 -2.2 滑翔下落；松开恢复滑翔。由 TrueBodyInput.Tick 每帧驱动（零 MonoBehaviour、零新物理字段）。
        /// </summary>
        public static void TickFlightHover(Player player, SoulState soul)
        {
            // M8 真身飞行波（简报 §2.6）：飞行态存续期间，垂直速度归原版 UpdateFlying 全权管辖 ——
            // 这里每帧写 vel.y=0 会与它抢同一个物理通道（飞行中抬头上升会被硬拽成平飞）。
            // 短路只影响「已起飞」的 S04；没起飞的 S04 照旧走下面整套拍翼悬停（旧行为与旧测试零变化）。
            if (TrueBodyFlight.IsFlying(player)) return;
            if (player == null || soul == null) return;
            if (!BossMechanicRules.HasMechanic(soul.SoulId, BossMechanicKind.Flight)) return;
            if (player.IsOnGround() || player.IsSwimming() || player.InDodge()) return;
            if (!ZInput.GetButton("Jump")) return;

            Vector3 vel = player.GetVelocity();
            if (vel.y < 0f)
            {
                vel.y = 0f;
                player.SetVelocity(vel);
            }
        }

        // ============================================================================================
        // 远端演出广播接口（M7-05 DdSkillCastVisual 合入后接入）
        // ============================================================================================

        /// <summary>
        /// 远端演出广播接口：M7-05 合入后替换为 CoopSyncManager.SendSkillCastVisual(player, order, slot)。
        /// 本单仅本地演出（拍板 2），此处为空壳 + 注释标记，保证 S4 不改 CoopSyncManager 也能编译。
        /// </summary>
        private static void BroadcastSkillCastVisual(Player caster, string mechanicKey)
        {
            // M7-05 接入点：远端复用 DdSkillCastVisual RPC（Everybody 广播，payload = 施放者 ZDOID + order + slot）。
            // Boss 机制无 CSV order/slot 语义，广播载荷需在 M7-05 合入时另行定标（或按 mechanicKey 本地重建）。
        }

        // ============================================================================================
        // Shake：屏震收口工具
        // ============================================================================================

        /// <summary>
        /// 屏震收口：GameCamera.instance.AddShake，强度按 <see cref="BossMechanicRules.ClampShakeStrength"/> 钳制，
        /// 半径固定 <see cref="BossMechanicRules.ShakeRadius"/>（玩家在落点附近才有感）。零资源、零风险。
        /// </summary>
        public static void ShakeScreen(Vector3 position, float strength)
        {
            try
            {
                float s = BossMechanicRules.ClampShakeStrength(strength);
                if (s <= 0f) return;
                var cam = GameCamera.instance;
                if (cam == null) return;
                cam.AddShake(position, BossMechanicRules.ShakeRadius, s, false);
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[BossMechanic] ShakeScreen failed: " + e.Message);
            }
        }

        // ============================================================================================
        // 清场
        // ============================================================================================

        /// <summary>退出世界/重生过渡清场：销毁所有存活幻影并清空登记表（防跨档泄漏）。</summary>
        public static void ResetOnExitWorld()
        {
            foreach (List<DdSummonPhantom> list in s_phantoms.Values)
            {
                if (list == null) continue;
                for (int i = list.Count - 1; i >= 0; i--)
                {
                    DdSummonPhantom p = list[i];
                    if (p != null) p.ForceDestroy();
                }
            }
            s_phantoms.Clear();
            // P0 片 4：真单位同步清场（含 ZDO 安全销毁）
            BossSummonUnitRuntime.ResetOnExitWorld();
            // m14 S04 片 2：冰障同步清场（非持久 ZDO，退出世界也会被 ZDO 回收，这里先清登记表防跨档引用）
            DragonIceBlockerRuntime.ResetOnExitWorld();
        }

        // ============================================================================================
        // 通用小工具
        // ============================================================================================

        internal static Vector3 SnapToGround(Vector3 candidate)
        {
            int groundMask = LayerMask.GetMask("terrain", "static_solid", "piece", "Default");
            if (groundMask == 0) groundMask = ~0;
            if (Physics.Raycast(candidate + Vector3.up * 6f, Vector3.down, out RaycastHit gh, 24f, groundMask, QueryTriggerInteraction.Ignore))
            {
                candidate.y = gh.point.y;
                return candidate;
            }
            if (ZoneSystem.instance != null && ZoneSystem.instance.GetGroundHeight(candidate, out float zh))
            {
                candidate.y = zh;
            }
            return candidate;
        }

        private static void LogWarn(string message)
        {
            if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[BossMechanic] " + message);
        }
    }

    /// <summary>
    /// Volley 空中扇形散射连发驱动（P0 片 3）：按扇角逐发调 SkillPrimitiveRunner.Execute（overrideAimPoint）
    /// 结算同一张借用投射计划——弹道/命中/伤害全部走 DdPrimitiveProjectile 既有消费路径，零新弹道体系；
    /// 连发错峰 <see cref="BossMechanicRules.VolleyFanStaggerSeconds"/>，施法者死亡/失效则取消后续发（已发投射物照常）。
    /// 发数 = spec.VolleyCount（BuildMechanics 单一真源），张角/瞄准距离 = <see cref="BossVolleyFanProfile"/>。零 ZDO、零 RPC。
    /// m10：另把 <see cref="BossVolleyFanProfile.ProjectilePrefab"/>（原版投射物造型，S04 = dragon_ice_projectile）
    /// 逐发透传为 <see cref="SkillExecutionContext.ProjectilePrefabOverride"/>（"" = 旧造型链零变化）。
    /// </summary>
    public sealed class DdVolleyFan : MonoBehaviour
    {
        private Player _caster;
        private SoulState _soul;
        private SkillPrimitivePlan _plan;
        private Vector3 _baseDir;
        private int _total;
        private float _spreadDeg;
        private float _aimDistance;
        private string _prefabOverride;
        private float _nextShotAt;
        private int _shotsFired;

        public static void Spawn(Player caster, SoulState soul, SkillPrimitivePlan plan, Vector3 aimCenter, int count, BossVolleyFanProfile profile)
        {
            // 基准方向：施法者胸口 → 瞄准点，水平化（扇形在水平面展开）
            Vector3 fwd = aimCenter - (caster.transform.position + Vector3.up * 1.15f);
            fwd.y = 0f;
            if (fwd.sqrMagnitude < 1e-4f) fwd = caster.transform.forward;
            fwd.y = 0f;
            if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
            fwd.Normalize();

            var go = new GameObject("dd_volley_fan");
            go.transform.position = caster.transform.position;
            var c = go.AddComponent<DdVolleyFan>();
            c._caster = caster;
            c._soul = soul;
            c._plan = plan;
            c._baseDir = fwd;
            c._total = Mathf.Max(1, count);
            c._spreadDeg = profile.SpreadDegrees;
            c._aimDistance = profile.AimDistanceMeters;
            c._prefabOverride = profile.ProjectilePrefab ?? ""; // m10：机制档原版投射物造型（"" = 程序化造型）
            c._nextShotAt = Time.time; // 第一发立即
        }

        void Update()
        {
            if (_caster == null || _caster.IsDead())
            {
                Destroy(gameObject); // 取消后续连发（已发投射物照常飞行结算）
                return;
            }
            if (_shotsFired >= _total)
            {
                Destroy(gameObject);
                return;
            }
            if (Time.time < _nextShotAt) return;

            FireShot(_shotsFired);
            _shotsFired++;
            _nextShotAt = Time.time + BossMechanicRules.VolleyFanStaggerSeconds;
        }

        private void FireShot(int index)
        {
            Vector3 chest = _caster.transform.position + Vector3.up * 1.15f;
            // 与 DdPrimitiveProjectile.SpawnVolley 同款扇角公式：t = i/(n-1)，中线左右对半分
            float t = _total > 1 ? index / (float)(_total - 1) : 0.5f;
            float angle = -_spreadDeg * 0.5f + _spreadDeg * t;
            Vector3 dir = Quaternion.AngleAxis(angle, Vector3.up) * _baseDir;
            Vector3 aimPoint = chest + dir * _aimDistance;
            // 同一张借用计划按扇角落点各执行一次（overrideAimPoint，免冷却/免魂耗）
            // m10：带机制档原版造型覆写（S04 = dragon_ice_projectile；其余键 "" = 旧造型链零变化）。
            // 造型覆写只挂在「带 ctx 出参」的重载上（5 参便捷重载保持旧缺省），本处不需 ctx，故丢弃。
            SkillPrimitiveRunner.Execute(_caster, _soul, _plan, null, out _, aimPoint, 0f, _prefabOverride);
        }
    }

    /// <summary>
    /// 天降陨石多波驱动（P0 片 2，范式仿 DdSkyLightningStrike）：波次调度 → 每颗落点预告（辉光标记+扩散环）→
    /// 程序化岩块从天空下落（自转）→ 落地瞬时结算借用 CSV 计划（overrideAimPoint，免冷却/免魂耗）→
    /// fx_fader_meteor_hit + 冲击环 + 每波首颗屏震 → 可选落地残留岩柱。
    /// 施法者死亡/失效：取消未落地陨石与预告（不结算），已落地残留独立 TTL 自毁。零 ZDO、零 RPC，仅本地演出+本地伤害路由。
    /// </summary>
    public sealed class DdMeteorStrike : MonoBehaviour
    {
        private sealed class Rock
        {
            public GameObject RockGo;        // 下落中的岩块（含 DdMeteorRockVisual 材质回收）
            public GameObject TelegraphGo;   // 落点预告标记（本驱动子物体，含 DdMeteorTelegraphVisual 材质回收）
            public Vector3 Target;
            public float StartAt;
            public float Duration;
        }

        private Player _caster;
        private SoulState _soul;
        private SkillPrimitivePlan _plan;
        private BossMeteorProfile _profile;
        private string _mechanicKey; // P0 片 4：MechanicKey（S07_obstacle 每波落地召灰烬判定）
        private float _shakeStrength;
        private Color _color;
        private float _nextWaveAt;
        private int _wavesSpawned;
        private int _landsInWave;
        private readonly List<Rock> _rocks = new List<Rock>();

        public static void Spawn(Player caster, SoulState soul, SkillPrimitivePlan plan, BossMechanicSpec spec, BossMeteorProfile profile, Vector3 center, Color color)
        {
            var go = new GameObject("dd_meteor_strike");
            go.transform.position = center;
            var c = go.AddComponent<DdMeteorStrike>();
            c._caster = caster;
            c._soul = soul;
            c._plan = plan;
            c._profile = profile;
            c._mechanicKey = spec.Key;
            c._shakeStrength = BossMechanicRules.ClampShakeStrength(spec.ShakeStrength);
            c._color = color;
            c._nextWaveAt = Time.time; // 第一波立即开落
            c._wavesSpawned = 0;
            c._landsInWave = 0;
        }

        void Update()
        {
            if (_caster == null || _caster.IsDead())
            {
                CancelPending(); // 取消未落地岩块与预告（不结算）；已落地残留独立 TTL 照常
                Destroy(gameObject);
                return;
            }

            float now = Time.time;

            // 波次调度：间隔到点放下一波
            if (_wavesSpawned < _profile.Waves && now >= _nextWaveAt)
            {
                SpawnWave(_wavesSpawned);
                _wavesSpawned++;
                _nextWaveAt = now + _profile.WaveIntervalSeconds;
            }

            // 岩块下落推进（倒序防移除下标位移）
            for (int i = _rocks.Count - 1; i >= 0; i--)
            {
                Rock r = _rocks[i];
                float t = (now - r.StartAt) / Mathf.Max(0.05f, r.Duration);
                if (t >= 1f)
                {
                    Land(r);
                    _rocks.RemoveAt(i);
                    continue;
                }
                if (r.RockGo != null)
                {
                    r.RockGo.transform.position = r.Target + Vector3.up * (BossMechanicRules.MeteorStartHeightMeters * (1f - t) + 0.15f);
                    r.RockGo.transform.Rotate(Vector3.up, 240f * Time.deltaTime, Space.Self);
                }
            }

            // 全部波次放完且所有岩块落地 → 整场演完（残留独立组件不受影响）
            if (_wavesSpawned >= _profile.Waves && _rocks.Count == 0)
            {
                Destroy(gameObject);
            }
        }

        private void SpawnWave(int waveIndex)
        {
            // 相邻波落点环相位错开 60°，同种子可复现（零随机源漂移）
            float phase = waveIndex * BossMechanicRules.MeteorWavePhaseStepDegrees;
            IReadOnlyList<DdVec3> offsets = BossMechanicRules.ComputeObstacleOffsets(
                _profile.PerWaveCount, _profile.SpreadRadiusMeters, phase);

            for (int i = 0; i < offsets.Count; i++)
            {
                Vector3 target = BossMechanicRuntime.SnapToGround(new Vector3(
                    transform.position.x + offsets[i].X, transform.position.y, transform.position.z + offsets[i].Z));

                // 落点预告：地面辉光标记（本驱动子物体）+ 扩散环（时长覆盖下落全程）
                GameObject telegraph = BuildTelegraph(target);
                DdNovaRing.Spawn(target, _color, 1.8f, _profile.FallSeconds + 0.35f);

                // 陨石块：程序化岩块挂天空起点，同波内错峰 0.2s
                GameObject rockGo = BuildMeteorRock(target);
                _rocks.Add(new Rock
                {
                    RockGo = rockGo,
                    TelegraphGo = telegraph,
                    Target = target,
                    StartAt = Time.time + i * BossMechanicRules.MeteorPerRockStaggerSeconds,
                    Duration = _profile.FallSeconds
                });

                // 联机表现 C · Boss 真身视觉补充批（kind 7）：一包一颗带错峰 delay，远端重建预告环/下落岩块/落地特效
                // （单机 / 无 peer 由 RemoteCastFxRuntime.CanSend 挡掉；本机视觉上方一字未改）。
                RemoteCastFxRuntime.SendBossMeteorStrike(_caster, _mechanicKey, target,
                    _profile.FallSeconds, i * BossMechanicRules.MeteorPerRockStaggerSeconds, _color);
            }
            _landsInWave = 0;
        }

        private void Land(Rock r)
        {
            if (r.TelegraphGo != null) Destroy(r.TelegraphGo);
            if (r.RockGo != null) Destroy(r.RockGo);

            // 落地瞬时结算：同一张借用计划在落点执行一次（同落雷 overrideAimPoint 口径，免冷却/免魂耗）
            if (_caster != null && _soul != null && _plan != null)
            {
                SkillPrimitiveRunner.Execute(_caster, _soul, _plan, null, r.Target);
            }

            // 冲击演出：Fader 陨石命中 + 火花 + 冲击环
            SkillSystem.SpawnVfx("fx_fader_meteor_hit", r.Target + Vector3.up * 0.4f);
            SkillSystem.SpawnVfx("vfx_HitSparks", r.Target + Vector3.up * 0.7f);
            DdNovaRing.Spawn(r.Target, _color, 2.6f, 0.45f);

            // 每波首颗落地屏震一次（量级沿用 spec.ShakeStrength：S05/S07 = 1.0）
            if (_landsInWave == 0 && _shakeStrength > 0f)
            {
                BossMechanicRuntime.ShakeScreen(r.Target, _shakeStrength);
            }
            // P0 片 4：S07 召灰烬并入陨石雨（拍板 9）——每波首颗落地召 2 只真灰烬单位
            // （S05 陨石新星经 MeteorAshlandCountFor 恒 0 不召；友方化/TTL 自毁见 BossSummonUnitRuntime）。
            if (_landsInWave == 0 && _caster != null && !_caster.IsDead())
            {
                BossSummonUnitRuntime.SpawnMeteorAshlands(_caster, _soul, _mechanicKey, r.Target);
            }
            _landsInWave++;

            // 落地残留（可选；默认关，供后续按原版数值校准开启）
            if (_profile.SpawnResidual)
            {
                DdMeteorResidual.Spawn(r.Target, _color);
            }
        }

        private void CancelPending()
        {
            for (int i = _rocks.Count - 1; i >= 0; i--)
            {
                Rock r = _rocks[i];
                if (r.TelegraphGo != null) Destroy(r.TelegraphGo);
                if (r.RockGo != null) Destroy(r.RockGo);
            }
            _rocks.Clear();
        }

        private GameObject BuildTelegraph(Vector3 target)
        {
            return BuildTelegraphVisual(target, _color, transform);
        }

        // 联机表现 C · Boss 真身视觉补充批：预告辉光球体抽成静态单源（本机与远端重建共用同一套外观，零行为变更）。
        internal static GameObject BuildTelegraphVisual(Vector3 target, Color color, Transform parent)
        {
            var marker = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            UnityEngine.Object.Destroy(marker.GetComponent<Collider>());
            marker.name = "dd_meteor_telegraph";
            marker.transform.SetParent(parent, false);
            marker.transform.position = target + Vector3.up * 0.22f;
            marker.transform.localScale = new Vector3(1.2f, 0.4f, 1.2f);
            Material mat = ProcAssets.GetGlowMaterial(color);
            var vis = marker.AddComponent<DdMeteorTelegraphVisual>();
            vis.Mat = mat;
            var mr = marker.GetComponent<Renderer>();
            if (mat != null && mr != null) mr.sharedMaterial = mat;
            return marker;
        }

        internal static GameObject BuildMeteorRock(Vector3 target)
        {
            var go = new GameObject("dd_meteor_rock");
            go.transform.position = target + Vector3.up * BossMechanicRules.MeteorStartHeightMeters;

            var body = GameObject.CreatePrimitive(PrimitiveType.Cube);
            UnityEngine.Object.Destroy(body.GetComponent<Collider>());
            body.name = "meteor_body";
            body.transform.SetParent(go.transform, false);
            body.transform.localRotation = Quaternion.Euler(14f, 31f, 8f);
            body.transform.localScale = new Vector3(0.9f, 0.9f, 0.9f);
            Material mat = ProcAssets.GetMaterial(new Color(0.40f, 0.38f, 0.42f, 1f));
            var mr = body.GetComponent<Renderer>();
            if (mat != null && mr != null) mr.sharedMaterial = mat;

            var glow = GameObject.CreatePrimitive(PrimitiveType.Cube);
            UnityEngine.Object.Destroy(glow.GetComponent<Collider>());
            glow.name = "meteor_glow";
            glow.transform.SetParent(go.transform, false);
            glow.transform.localScale = new Vector3(1.08f, 1.08f, 1.08f);
            Material gmat = ProcAssets.GetGlowMaterial(new Color(1f, 0.55f, 0.25f, 0.9f));
            var gmr = glow.GetComponent<Renderer>();
            if (gmat != null && gmr != null) gmr.sharedMaterial = gmat;

            // 材质回收组件（GetGlowMaterial/GetMaterial 每次新建实例，随岩块销毁释放）
            var vis = go.AddComponent<DdMeteorRockVisual>();
            vis.BodyMat = mat;
            vis.GlowMat = gmat;
            return go;
        }

    }

    /// <summary>陨石块材质回收（P0 片 2）：随岩块销毁释放实例材质，防逐颗泄漏。</summary>
    public sealed class DdMeteorRockVisual : MonoBehaviour
    {
        public Material BodyMat;
        public Material GlowMat;

        void OnDestroy()
        {
            if (BodyMat != null) { Destroy(BodyMat); BodyMat = null; }
            if (GlowMat != null) { Destroy(GlowMat); GlowMat = null; }
        }
    }

    /// <summary>落点预告标记材质回收（P0 片 2）：随标记销毁释放实例材质。</summary>
    public sealed class DdMeteorTelegraphVisual : MonoBehaviour
    {
        public Material Mat;

        void OnDestroy()
        {
            if (Mat != null) { Destroy(Mat); Mat = null; }
        }
    }

    /// <summary>
    /// 陨石落地残留岩柱（P0 片 2，可选参数 SpawnResidual；默认关）：程序化灰岩柱视觉，
    /// TTL <see cref="BossMechanicRules.MeteorResidualTtlSeconds"/> 到期自毁。零 ZDO、零碰撞体（不挡路）。
    /// </summary>
    public sealed class DdMeteorResidual : MonoBehaviour
    {
        private Material _bodyMat;
        private Material _glowMat;
        private float _expireAt;

        public static void Spawn(Vector3 pos, Color color)
        {
            var go = new GameObject("dd_meteor_residual");
            go.transform.position = pos;

            var body = GameObject.CreatePrimitive(PrimitiveType.Cube);
            UnityEngine.Object.Destroy(body.GetComponent<Collider>());
            body.name = "residual_body";
            body.transform.SetParent(go.transform, false);
            body.transform.localPosition = new Vector3(0f, 0.55f, 0f);
            body.transform.localRotation = Quaternion.Euler(8f, 22f, 11f);
            body.transform.localScale = new Vector3(1.0f, 1.1f, 0.95f);
            Material mat = ProcAssets.GetMaterial(new Color(0.45f, 0.45f, 0.48f, 1f));
            var mr = body.GetComponent<Renderer>();
            if (mat != null && mr != null) mr.sharedMaterial = mat;

            var core = GameObject.CreatePrimitive(PrimitiveType.Cube);
            UnityEngine.Object.Destroy(core.GetComponent<Collider>());
            core.name = "residual_glow";
            core.transform.SetParent(go.transform, false);
            core.transform.localPosition = new Vector3(0f, 0.9f, 0f);
            core.transform.localScale = new Vector3(0.4f, 0.3f, 0.4f);
            Material gmat = ProcAssets.GetGlowMaterial(new Color(1f, 0.55f, 0.25f, 0.55f));
            var gmr = core.GetComponent<Renderer>();
            if (gmat != null && gmr != null) gmr.sharedMaterial = gmat;

            var c = go.AddComponent<DdMeteorResidual>();
            c._bodyMat = mat;
            c._glowMat = gmat;
            c._expireAt = Time.time + BossMechanicRules.MeteorResidualTtlSeconds;
        }

        void Update()
        {
            if (Time.time >= _expireAt) Destroy(gameObject);
        }

        void OnDestroy()
        {
            if (_bodyMat != null) { Destroy(_bodyMat); _bodyMat = null; }
            if (_glowMat != null) { Destroy(_glowMat); _glowMat = null; }
        }
    }

    /// <summary>
    /// S01 雷电齐射「自上而下落雷」演出驱动（P0 片 1b）：落点预告（地面辉光 + 扩散环）→ 延迟 →
    /// 雷击瞬时（天空→地面锯齿弧光 + 原版 fx_Lightning + 冲击环），雷击时刻才结算借用计划
    /// （<see cref="SkillPrimitiveRunner.Execute"/>，与原即时口径同一调用、同一伤害计划，免冷却/免魂耗）。
    /// 预告期施法者死亡/失效则取消（不落雷不结算）。零 ZDO、零 RPC，仅本地演出。
    /// </summary>
    public sealed class DdSkyLightningStrike : MonoBehaviour
    {
        private Player _caster;
        private SoulState _soul;
        private SkillPrimitivePlan _plan;
        private Vector3 _groundPoint;
        private Color _color;
        private float _strikeAt;
        private bool _struck;
        private Material _telegraphMat;

        public static void Spawn(Player caster, SoulState soul, SkillPrimitivePlan plan, Vector3 groundPoint, Color color, float delaySeconds)
        {
            float delay = Mathf.Clamp(delaySeconds, 0.1f, 5f);
            var go = new GameObject("dd_sky_lightning_strike");
            go.transform.position = groundPoint;

            // 落点预告：地面辉光标记（随驱动销毁自动回收，不另起生命周期组件）
            var marker = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            UnityEngine.Object.Destroy(marker.GetComponent<Collider>());
            marker.name = "dd_strike_telegraph";
            marker.transform.SetParent(go.transform, false);
            marker.transform.localPosition = new Vector3(0f, 0.22f, 0f);
            marker.transform.localScale = new Vector3(1.4f, 0.4f, 1.4f);
            Material mat = ProcAssets.GetGlowMaterial(color);
            var mr = marker.GetComponent<Renderer>();
            if (mat != null && mr != null) mr.sharedMaterial = mat;

            DdNovaRing.Spawn(groundPoint, color, 1.6f, delay);

            var c = go.AddComponent<DdSkyLightningStrike>();
            c._caster = caster;
            c._soul = soul;
            c._plan = plan;
            c._groundPoint = groundPoint;
            c._color = color;
            c._strikeAt = Time.time + delay;
            c._telegraphMat = mat;
        }

        void Update()
        {
            if (_struck) return;
            if (_caster == null || _caster.IsDead())
            {
                Destroy(gameObject); // 预告期施法者失效：取消，不落雷不结算
                return;
            }
            if (Time.time < _strikeAt) return;
            Strike();
        }

        private void Strike()
        {
            _struck = true;
            Vector3 sky = _groundPoint + Vector3.up * BossMechanicRules.LightningStrikeHeightMeters;
            SoulSkillFx.SpawnChainArc(sky, _groundPoint, _color, BossMechanicRules.LightningStrikeBoltSeconds);
            SkillSystem.SpawnVfx("fx_Lightning", _groundPoint + Vector3.up * 0.6f);
            DdNovaRing.Spawn(_groundPoint, _color, 2.2f, 0.38f);
            // 伤害计划不变：同一张借用计划在落点执行一次（与原即时口径同款调用）
            if (_caster != null && _soul != null && _plan != null)
            {
                SkillPrimitiveRunner.Execute(_caster, _soul, _plan, null, _groundPoint);
            }
            Destroy(gameObject);
        }

        void OnDestroy()
        {
            // GetGlowMaterial 每次新建实例：随驱动释放，防逐发雷击累积 GPU/内存泄漏（对齐 DdNovaRing 口径）
            if (_telegraphMat != null)
            {
                UnityEngine.Object.Destroy(_telegraphMat);
                _telegraphMat = null;
            }
        }
    }

    /// <summary>
    /// 幻影召唤实例：透明发光剪影 + 独立伤害 tick，6~8s TTL 到期自散。
    /// **非敌对 AI、不可指挥**：零 MonsterAI、零 ZDO、零碰撞体（不挡路、不会被怪打），纯演出 + 伤害。
    /// </summary>
    public sealed class DdSummonPhantom : MonoBehaviour, IEntityOpTarget
    {
        private Player _caster;
        private SoulState _soul;
        private LearnedSkill _skill;
        private float _expireAt;
        private float _nextTickAt;
        private bool _initialized;
        private float _visualScale = BossMechanicRules.SummonVisualScale;

        /// <summary>M8-09：本幻影的**来源键**（payload = 技能 id / 机制 = 机制键）。
        /// 登记表淘汰只动同来源（见 <see cref="SkillSummonRoster"/>）。</summary>
        internal string SourceKey { get; private set; } = "";

        /// <summary>G36（13 单范围 6）：本幻影在实体句柄账本里的句柄（0 = 未登记）。</summary>
        private int _handle;

        public void Init(Player caster, SoulState soul, string mechanicKey, Color color)
        {
            Init(caster, soul, mechanicKey, color, BossMechanicRules.DefaultSummonTtlSeconds, BossMechanicRules.SummonVisualScale);
        }

        /// <summary>
        /// M8-09：带存续/尺寸参数的初始化（payload `summon` 消费路径）。
        /// 两个参数都先过 BossMechanicRules / SummonParams 的钳制，零非法值透传。
        /// </summary>
        public void Init(Player caster, SoulState soul, string mechanicKey, Color color, float ttlSeconds, float visualScale)
        {
            _caster = caster;
            _soul = soul;
            _skill = new LearnedSkill
            {
                WuhunId = soul != null ? soul.SoulId : "",
                SkillId = string.IsNullOrEmpty(mechanicKey) ? "dd_summon_phantom" : mechanicKey,
                Name = "幻影召唤",
                Type = "active",
                Slot = 1,
                Order = 1
            };
            float ttl = BossMechanicRules.ClampSummonTtl(ttlSeconds);
            _visualScale = SummonParams.ClampScale(visualScale);
            SourceKey = string.IsNullOrEmpty(mechanicKey) ? "" : mechanicKey.Trim();
            _expireAt = Time.time + ttl;
            _nextTickAt = Time.time + 0.2f; // 首次 tick 稍延迟，给出现演出一点时间
            _initialized = true;
            BuildVisual(color);

            // G36：实体句柄账本登记（本机 owner 权威 L1）。幻影没有 SkillExecutionContext，
            // 构造最小上下文：skillId 走 ctx.Skill.SkillId（= SourceKey），Plan 缺省 null。
            var entityCtx = new SkillExecutionContext { Caster = caster, Soul = soul, Skill = _skill };
            _handle = DdEntityHandleRuntime.Register(entityCtx, DdEntityKind.Summon, this, _expireAt,
                DdEntityOpMask.Detonate | DdEntityOpMask.Recall);
        }

        private void BuildVisual(Color color)
        {
            GameObject vis = ProcAssets.CreateBeastSilhouette(transform, color, _visualScale);
            ProcAssets.MakeTransparent(vis, 0.45f);

            // 发光核心：加色混合辉光球，强化「幻影发光」
            var core = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            UnityEngine.Object.Destroy(core.GetComponent<Collider>());
            core.name = "dd_phantom_glow_core";
            core.transform.SetParent(transform, false);
            core.transform.localPosition = new Vector3(0f, 1.0f * _visualScale, 0f);
            core.transform.localScale = new Vector3(0.6f, 0.6f, 0.6f) * _visualScale;
            Material glow = ProcAssets.GetGlowMaterial(color);
            var mr = core.GetComponent<Renderer>();
            if (glow != null && mr != null) mr.material = glow;
        }

        void Update()
        {
            if (!_initialized) return;

            // G36：销毁判定走 Core 单源（施法者死亡/到期**优先于挂起**）
            if (_caster == null
                || DdEntityLifecycleRules.ShouldDespawn(Time.time, _expireAt, _caster == null || _caster.IsDead()))
            {
                SkillSystem.SpawnVfx("vfx_HitSparks", transform.position + Vector3.up * 0.9f);
                Destroy(gameObject);
                return;
            }

            // G36：走远/换区冻结 —— 挂起期禁 tick 伤害；TTL 照常走（上面已判）。
            if (DdEntityLifecycleRules.ShouldSuspend(CasterDistanceMeters())) return;

            if (Time.time < _nextTickAt) return;
            _nextTickAt = Time.time + BossMechanicRules.SummonTickInterval;
            TickDamage();
        }

        private void TickDamage()
        {
            if (_soul == null || _caster == null) return;

            SkillTargetSelection sel = SkillTargetProvider.QuerySphereCharacters(_caster, transform.position, BossMechanicRules.SummonRadius);
            if (sel.EnemyCharacters.Count == 0) return;

            SkillDamageResult dmg = CombatDamageApplier.ComputeSkillDamage(
                _soul, _skill, BossMechanicRules.SummonDamageCoeff, "damage");

            using (SkillHitScope.Enter())
            {
                for (int i = 0; i < sel.EnemyCharacters.Count; i++)
                {
                    Character c = sel.EnemyCharacters[i];
                    if (!SkillTargetSnapshot.IsHostileEnemy(_caster, c)) continue;

                    var hit = new HitData();
                    CombatDamageApplier.WriteDamage(hit, dmg);
                    hit.m_point = c.transform.position + Vector3.up * 1.2f;
                    Vector3 dir = c.transform.position - transform.position;
                    dir.y = 0f;
                    hit.m_dir = dir.sqrMagnitude > 1e-4f ? dir.normalized : transform.forward;
                    hit.m_staggerMultiplier = 0.5f; // 幻影轻度踉跄，不击退
                    hit.m_hitType = HitData.HitType.PlayerHit;
                    hit.m_skill = Skills.SkillType.ElementalMagic;
                    hit.SetAttacker(_caster);
                    c.Damage(hit);
                }
            }
        }

        internal void ForceDestroy()
        {
            if (this == null) return;
            Destroy(gameObject);
        }

        void OnDestroy()
        {
            DdEntityHandleRuntime.Unregister(_handle);
            _handle = 0;
            if (_caster != null) BossMechanicRuntime.UnregisterPhantom(_caster, this);
        }

        // ---------------- G36 IEntityOpTarget ----------------

        public DdEntityOpMask SupportedOps { get { return DdEntityOpMask.Detonate | DdEntityOpMask.Recall; } }

        public bool IsAlive { get { return this != null && _initialized; } }

        public DdVec3 Position
        {
            get { return new DdVec3(transform.position.x, transform.position.y, transform.position.z); }
        }

        /// <summary>引爆 = 提前打一发 tick 伤害再销毁（提案 §4.3-3：与自然 tick 共用 TickDamage，口径单源）。</summary>
        public void Detonate()
        {
            if (_caster != null) TickDamage();
            Destroy(gameObject);
        }

        public void Recall()
        {
            Destroy(gameObject);
        }

        public void Relocate(Vector3 dest)
        {
            // G36：召唤不支持迁移（SupportedOps 已排除 Relocate；判据会先拒 NotSupported，本方法不会被执行到）。
        }

        private float CasterDistanceMeters()
        {
            if (_caster == null) return float.PositiveInfinity;
            return DdVec3.HorizontalDistance(
                new DdVec3(_caster.transform.position.x, _caster.transform.position.y, _caster.transform.position.z),
                new DdVec3(transform.position.x, transform.position.y, transform.position.z));
        }
    }

    /// <summary>
    /// Boss 毒域/酸域实例（S4 装配）：定点持续伤害域，镜像 DdPersistentZone 的周期 tick 口径。
    /// 非 AI、零 ZDO、零碰撞体（不挡路、不会被怪打），纯演出 + 持续伤害；TTL 到期自散，施法者死亡即清场。
    /// </summary>
    public sealed class DdBossZone : MonoBehaviour
    {
        private Player _caster;
        private SoulState _soul;
        private LearnedSkill _skill;
        private string _damageType;
        private Color _color;
        private float _expireAt;
        private float _nextTickAt;
        private float _nextRingAt;
        private bool _initialized;

        public void Init(Player caster, SoulState soul, string mechanicKey, Color color)
        {
            _caster = caster;
            _soul = soul;
            _color = color;
            _damageType = BossMechanicRuntime.ZoneDamageType(mechanicKey);
            _skill = new LearnedSkill
            {
                WuhunId = soul != null ? soul.SoulId : "",
                SkillId = string.IsNullOrEmpty(mechanicKey) ? "dd_boss_zone" : mechanicKey,
                Name = mechanicKey == "S03_zone" ? "毒域" : "酸域",
                Type = "active",
                Slot = 1,
                Order = 1
            };
            _expireAt = Time.time + BossMechanicRules.ZoneDurationSeconds;
            _nextTickAt = Time.time + 0.3f; // 首次 tick 稍延迟，给展开演出一点时间
            _nextRingAt = Time.time;
            _initialized = true;
            BuildVisual();
        }

        private void BuildVisual()
        {
            // 地面辉光雾球（纯程序化，零 AssetBundle）
            var core = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            UnityEngine.Object.Destroy(core.GetComponent<Collider>());
            core.name = "dd_boss_zone_core";
            core.transform.SetParent(transform, false);
            core.transform.localPosition = new Vector3(0f, 0.3f, 0f);
            float r = BossMechanicRules.ZoneRadius * 0.8f;
            core.transform.localScale = new Vector3(r, 0.5f, r);
            Material glow = ProcAssets.GetGlowMaterial(_color);
            var mr = core.GetComponent<Renderer>();
            if (glow != null && mr != null) mr.material = glow;
        }

        void Update()
        {
            if (!_initialized) return;

            if (_caster == null || _caster.IsDead() || Time.time >= _expireAt)
            {
                SkillSystem.SpawnVfx("vfx_HitSparks", transform.position + Vector3.up * 0.5f);
                Destroy(gameObject);
                return;
            }

            float now = Time.time;
            if (now >= _nextRingAt)
            {
                _nextRingAt = now + 0.75f;
                DdNovaRing.Spawn(transform.position, _color, BossMechanicRules.ZoneRadius * 0.8f, 0.5f);
            }

            if (now < _nextTickAt) return;
            _nextTickAt = now + BossMechanicRules.ZoneTickInterval;
            TickDamage();
        }

        private void TickDamage()
        {
            if (_soul == null || _caster == null) return;

            SkillTargetSelection sel = SkillTargetProvider.QuerySphereCharacters(_caster, transform.position, BossMechanicRules.ZoneRadius);
            if (sel.EnemyCharacters.Count == 0) return;

            SkillDamageResult dmg = CombatDamageApplier.ComputeSkillDamage(
                _soul, _skill, BossMechanicRules.ZoneDamageCoeff, _damageType);

            using (SkillHitScope.Enter())
            {
                for (int i = 0; i < sel.EnemyCharacters.Count; i++)
                {
                    Character c = sel.EnemyCharacters[i];
                    if (!SkillTargetSnapshot.IsHostileEnemy(_caster, c)) continue;

                    var hit = new HitData();
                    CombatDamageApplier.WriteDamage(hit, dmg);
                    hit.m_point = c.transform.position + Vector3.up * 1.2f;
                    Vector3 dir = c.transform.position - transform.position;
                    dir.y = 0f;
                    hit.m_dir = dir.sqrMagnitude > 1e-4f ? dir.normalized : transform.forward;
                    hit.m_staggerMultiplier = 0.3f; // 域内轻踉跄，不击退
                    hit.m_hitType = HitData.HitType.PlayerHit;
                    hit.m_skill = Skills.SkillType.ElementalMagic;
                    hit.SetAttacker(_caster);
                    c.Damage(hit);
                }
            }
        }
    }
}
