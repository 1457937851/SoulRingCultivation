using System;
using System.Collections.Generic;
using UnityEngine;

namespace DouluoDalu
{
    // ============================================================================================
    // 「自身范围伤害」施放入口（PierceArea）。**m16 起按机制键参数化**，同一份实现服务两族：
    //   · S06 蜂后 槽 4「穿刺地面」（原版 SeekerQueen_PierceAOE）：兼容默认档，**行为逐位不变**——
    //     形状/张角/射程/演出/借用行/跳数全部从 `<see cref="FrozenKingSkillRules.PierceProfileFor"/>` 的
    //     S06 行取，而该行的数值又全部从 <see cref="QueenSkillRules"/> 常量派生（改一处不会两处漂移）；
    //   · S08 冰霜之王 右键「双横扫」+ 槽 1 旋风 / 槽 4 拳震 / 槽 5 乱舞 / 槽 6 冲撞：
    //     球形或扇形 + **按 clip Hit 时刻表的多跳**（取证 frozenking-forensics.md §gap-5）。
    //
    // 两条路径（判据单源 = <see cref="FrozenKingSkillRules.RequiresScheduledJumps"/>）：
    //   ① **同步链**（1 跳且首跳延迟 0）：选敌 → 结算 → 放演出，与 m14-s06-queen 的旧实现逐行同序，
    //      所以 S06 的观感/结算时序零变化；
    //   ② **调度链**（多跳 / 首跳有延迟）：先放演出（原版这些招的 start/trigger fx 都挂在起手帧），
    //      再由 <see cref="DdPierceAreaJumps"/> 按 Core 给的时刻表逐跳「重新选敌 → 结算」——
    //      原版 Area 攻击就是每个 `Hit` 动画事件跑一次 `OverlapSphereNonAlloc`（`Attack.cs:623/1049`），
    //      所以每跳都重新选敌比「一次性快照打满 N 次」更接近原版（目标跑开了就该落空）。
    //
    // 伤害口径：**每跳吃 1 份借用计划伤害**（<see cref="BossPierceAreaProfile.PlanMultiplierPerJump"/> = 1）——
    //   原版每个 `Hit` 事件都是一次**整份武器伤害**（取证 §gap-5：旋风 2 跳 × 820 / 拳震 3 跳 × 750）。
    //   机制位不吃真身增伤乘区（`s_monsterSkillCastActive` 只由 CSV 路径置），沿用 m5-04 起的既有口径。
    //
    // 与「原版数值」的差异（如实申报，属校准面而非缺陷）：
    //   ① 原版伤害是武器注入的整份值；本机制吃借用计划的份数（倍率单源在 Core 档，禁在宿主乘系数）；
    //   ② `chop/pickaxe` 会打坏树木/岩石 —— 本机制只做计划的伤害类型（不破地形，理由同 S06：避免玩家
    //      长期地图被削）；
    //   ③ 无目标也照样放演出（原版 Area 不管有没有人，地面照扎/气浪照出）。
    //
    // 联机口径：伤害走 `Character.Damage` → 原版 RPC_Damage（双端一致）；演出 prefab 保留根 ZNetView
    // ⇒ 原版同步链复制给队友，**零新 RPC / 零新持久 ZDO 键**。调度器 GameObject 是纯本地对象，无 ZNetView。
    // ============================================================================================

    /// <summary>自身范围伤害（PierceArea）的施放入口；参数全部来自 Core 档。</summary>
    public static class QueenPierceRuntime
    {
        /// <summary>
        /// 施放一次自身范围伤害。返回 true = 已处理（伤害与演出都走完/已排程；0 命中也是成功）。
        /// 返回 false = 前置失败（施法者/档/借用计划缺失），已按统一失败反馈上报原因。
        /// </summary>
        /// <param name="plan">借用的 CSV 伤害计划（**只消费 damage 块**）；null 视为数据缺失。</param>
        /// <param name="profile">Core 档（形状/几何/演出/跳数/槽位号）。</param>
        /// <param name="displayName">失败提示用的动作名（通常 = <see cref="BossPierceAreaProfile.ActionName"/>）。</param>
        public static bool Cast(Player caster, SoulState soul, SkillPrimitivePlan plan,
            BossPierceAreaProfile profile, string displayName)
        {
            if (caster == null || soul == null)
            {
                Report(displayName, "施法者状态不可用");
                return false;
            }
            if (!profile.Enabled)
            {
                // 档没启用 = 机制键没登记（表漂移）：必须显式报，不能静默放个空演出
                Report(displayName, "自身范围档未启用（该机制键未登记）");
                return false;
            }
            if (plan == null)
            {
                // 数据缺失 = 借用行没解析出来（CSV 被改名/槽位绑定漂移）：必须显式报
                Report(displayName, "伤害载体计划（" + profile.BorrowSkillId + "）未解析");
                return false;
            }

            Vector3 center = caster.transform.position;
            Vector3 forward = FlatForward(caster);

            if (!FrozenKingSkillRules.RequiresScheduledJumps(profile))
            {
                // ① 同步链（S06 与单跳招）：选敌 → 结算 → 演出，与旧实现逐行同序
                int affected = Strike(caster, soul, plan, profile);
                PlayFx(center, forward, profile);

                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogInfo("[QueenPierce] 施放 key=" + profile.ActionName
                        + " plan=" + plan.SkillId
                        + " arc=" + profile.ArcDegrees.ToString("0.##") + "deg"
                        + " reach=" + profile.ReachMeters.ToString("0.#") + "m"
                        + " radius=" + profile.RadiusMeters.ToString("0.#") + "m"
                        + " jumps=" + profile.JumpCount
                        + " affected=" + affected);
                }
                return true;
            }

            // ② 调度链（多跳）：起手帧先出演，随后按 Core 时刻表逐跳结算
            PlayFx(center, forward, profile);
            var go = new GameObject("dd_pierce_area_jumps");
            go.transform.position = center;
            DdPierceAreaJumps jumps = go.AddComponent<DdPierceAreaJumps>();
            jumps.Begin(caster, soul, plan, profile);

            if (DouluoPlugin.Log != null)
            {
                DouluoPlugin.Log.LogInfo("[QueenPierce] 排程施放 key=" + profile.ActionName
                    + " plan=" + plan.SkillId
                    + " jumps=" + profile.JumpCount
                    + " firstDelay=" + FrozenKingSkillRules.JumpDelay(profile, 0).ToString("0.###") + "s");
            }
            return true;
        }

        /// <summary>
        /// 单跳结算：选敌（Core 档形状）→ 走既有载荷管线（类型/克制/易伤/暴击/RPC_Damage 全部原版口径）。
        /// 返回本次命中数量。**不做**演出（演出由 <see cref="PlayFx"/> 单独负责，多跳只放一次）。
        /// </summary>
        internal static int Strike(Player caster, SoulState soul, SkillPrimitivePlan plan, BossPierceAreaProfile profile)
        {
            if (caster == null || soul == null || plan == null) return 0;

            Vector3 center = caster.transform.position;
            TargetingPlan shape = FrozenKingSkillRules.ToTargetingPlan(profile);
            SkillTargetSelection selection = SkillTargetProvider.SelectTargets(caster, shape);
            if (selection.Characters == null || selection.Characters.Count == 0) return 0;

            var ctx = new SkillExecutionContext
            {
                Caster = caster,
                Soul = soul,
                Plan = plan,
                Selection = selection,
                Origin = center,
                Forward = FlatForward(caster),
                AimPoint = SkillProjectiles.AimPoint(caster),
                MapPoint = null,                       // 自身范围招不吃地图点（自身为轴）
                DisplayName = profile.ActionName ?? "",
                EffectiveSlot = profile.EffectiveSlot   // 0 = 不指定（回落 plan.Slot）
            };

            // **只消费 damage 块**（三审 G1）：借用行 S08_A01 带 stun、S08_A07 带 taunt、S08_A08 带 dot，
            // 整行执行会把控制/持续伤害一并送出，而原版这三招（双横扫/拳震/旋风）**没有任何状态效果**。
            // 开关仍走同一条载荷管线 ⇒ 暴击/抗性/护盾/RPC_Damage 口径不变；S06 借用行 S06_A03 是纯伤害行，行为不变。
            return SkillPayloadExecutor.ExecutePayloads(
                ctx, selection.Characters, center + Vector3.up * profile.DamageOriginUpMeters,
                profile.PlanMultiplierPerJump, damageOnly: true);
        }

        /// <summary>
        /// 演出（范式 C 直放，名字/寿命全部来自 Core 档；空名 = 本招无原版演出）。
        /// <para>
        /// **两条朝向口径分家**（三审 G2/G3，防泛化顺手改掉 S06 观感）：
        /// ① `profile.FxUsesPrefabOrientation = true`（S06 穿刺地面）⇒ 走**旧路径** `QueenSkillFx.SpawnPierceGround`：
        ///    与 prefab 朝向原样直放，与 m14 落地时逐位一致（不带施法者 forward）；
        /// ② 其余（S08 锁链/冰环族）⇒ 走 `FrozenKingSkillFx.SpawnPierceArea`：按施法者前向摆（原版跟着 boss 甩出去）。
        /// </para>
        /// </summary>
        private static void PlayFx(Vector3 center, Vector3 forward, BossPierceAreaProfile profile)
        {
            if (string.IsNullOrEmpty(profile.FxPrefab)) return;
            Vector3 fxPos = center + forward * profile.FxForwardOffsetMeters;
            if (profile.FxUsesPrefabOrientation)
            {
                QueenSkillFx.SpawnPierceGround(fxPos);
                return;
            }
            FrozenKingSkillFx.SpawnPierceArea(profile, fxPos, forward);
        }

        /// <summary>施法者前向水平化（全仓单源 <see cref="DdHorizontalAim.Flatten"/>，禁这里另写一套）。</summary>
        private static Vector3 FlatForward(Player caster)
        {
            return DdHorizontalAim.Flatten(caster.transform.forward, caster.transform.forward);
        }

        private static void Report(string displayName, string detail)
        {
            if (DouluoPlugin.Log != null)
            {
                DouluoPlugin.Log.LogWarning("[QueenPierce] " + (displayName ?? "") + " 未能释放：" + detail);
            }
            SkillCastFailureFeedback.Report(displayName, SkillCastFailure.DataMissing, detail);
        }
    }

    /// <summary>
    /// 多跳自身范围伤害的调度器（S08 旋风 2 跳 / 拳震 3 跳 / 乱舞 4 跳等）。
    /// 每跳都重新选敌再结算（原版 Area 每个 Hit 事件跑一次球形判定）；时刻表单源在 Core。
    /// 悬空面：施法者死亡/被销毁 ⇒ 立刻停止后续跳（已结算的照常生效）。
    /// </summary>
    public sealed class DdPierceAreaJumps : MonoBehaviour
    {
        private Player _caster;
        private SoulState _soul;
        private SkillPrimitivePlan _plan;
        private BossPierceAreaProfile _profile;
        private float _startedAt;
        private int _nextJump;
        private int _maxJumps = 1;

        /// <summary>开始按档排程（首跳按 <see cref="BossPierceAreaProfile.JumpDelaysSeconds"/>[0] 延迟）。</summary>
        public void Begin(Player caster, SoulState soul, SkillPrimitivePlan plan, BossPierceAreaProfile profile)
        {
            _caster = caster;
            _soul = soul;
            _plan = plan;
            _profile = profile;
            // 跳数上限走 Core 钳制（三审 W2：ClampJumpCount 原先零消费点）；
            // 档里写错（0 或 99 跳）也不会把调度器拖成无限循环或一次都不放。
            _maxJumps = FrozenKingSkillRules.ClampJumpCount(profile.JumpCount);
            _startedAt = Time.time;
            _nextJump = 0;
        }

        void Update()
        {
            if (_caster == null || _soul == null || _plan == null)
            {
                Destroy(gameObject);
                return;
            }
            // 悬空面：施法者死亡 ⇒ 不继续（原版动画会被打断，本实现等价于「后续跳全部作废」）
            if (_caster.IsDead())
            {
                Destroy(gameObject);
                return;
            }
            if (_nextJump >= _maxJumps)
            {
                Destroy(gameObject);
                return;
            }

            float due = _startedAt + FrozenKingSkillRules.JumpDelay(_profile, _nextJump);
            if (Time.time < due) return;

            int affected = QueenPierceRuntime.Strike(_caster, _soul, _plan, _profile);
            if (DouluoPlugin.Log != null)
            {
                DouluoPlugin.Log.LogInfo("[QueenPierce] 跳 " + (_nextJump + 1) + "/" + _maxJumps
                    + " key=" + _profile.ActionName + " t=" + (Time.time - _startedAt).ToString("0.###") + "s"
                    + " affected=" + affected);
            }
            _nextJump++;
        }
    }
}
