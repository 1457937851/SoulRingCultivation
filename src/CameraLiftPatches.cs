using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace DouluoDalu
{
    // ================================================================================================
    // m18 真身相机抬高（片 2，行为生效）。挂载点：Harmony Postfix **GameCamera.GetOffsetedEyePos()**
    // （private 无参返回 Vector3；反编译 GameCamera.cs:750 定义、唯一调用点 GameCamera.cs:334 ⇒
    //  抬高的是「相机轴心 pivot」，随后 GetCameraPosition 的 CollideRay2 仍以该 pivot 为射线起点，
    //  碰撞/贴墙/水面逻辑全部免费沿用，本补丁一帧都不碰）。
    //
    // 为什么只改 __result、绝不写原版相机字段（尘裁决与技术方案 A）：
    //   · m_distance / m_3rdOffset / m_fpsOffset 是原版缩放与状态机共同维护的量，写进去会和滚轮缩放、
    //     战斗相机、船只相机、第一人称切换互相打架，退出真身还要精确回滚；
    //   · 只加返回值 ⇒ 真身结束（世界高账本清空）目标归零，SmoothDamp 0.35s 平滑回原机位，
    //     死亡/传送/退世界/异常全部天然安全，零残留。
    //
    // 四个必做缓解（摸底 R 清单）都落在这里：
    //   R1 顶棚/洞穴：两路 SphereCast(m_blockCameraMask)——① 沿 +up 量头顶净空，预算「总上升量」
    //      （lift + 后撤的向上分量，G3：低头时后撤带向上分量，只钳 lift 会顶穿天花板）；
    //      ② 沿后撤方向量自身净空（贴墙/贴岩时把后撤压进净空内，否则原版 CollideRay2 会把距离压到 0）；
    //   R2 第一人称：反射读 private m_distance，m_distance ≤ 0 时按**严格下限** max(back, 1.2m) 后撤
    //      （G1，2026-12-04 尘拍板；叠加式会突破 14m 封顶）；
    //   R3 抖动：lift/back 全走 SmoothDamp（0.35s），不做二值开关；
    //   R7 反射失配：AccessTools 静态缓存 + 空判 + 一次 warning + 不抬升降级（绝不崩）。
    // R6（陨石天降演出压制）由 MeteorDescentRuntime 调 CameraLiftRules.Suppress/Release 计数入口。
    // 只影响本地玩家（Player.m_localPlayer）：GetOffsetedEyePos 只服务本机 GameCamera，客机零影响、零 RPC。
    // ================================================================================================
    [HarmonyPatch(typeof(GameCamera), "GetOffsetedEyePos")]
    public static class PatchCameraLiftEyePos
    {
        // R7：反射字段静态缓存（不每帧 GetField），解析失败只 warning 一次并永久走「不抬升」分支。
        private static readonly FieldInfo s_distanceField =
            AccessTools.Field(typeof(GameCamera), "m_distance");

        private static bool s_warnedDistanceField;

        // 平滑状态（全静态：本补丁只服务 Player.m_localPlayer；换玩家/长暂停由 Postfix 内的
        // 玩家 id + 调用间隔守卫重置，防把旧偏移带到新场景）。
        private static float s_lift;
        private static float s_back;
        private static float s_liftVel;
        private static float s_backVel;
        private static int s_boundPlayerId;
        private static float s_lastCallUnscaledTime = NeverCalledUnscaledTime;

        // 「从未被调用过」的哨兵时刻（unsclacedTime 口径，极小值）：保证第一帧 `now - 哨兵 > 守卫` 恒成立。
        private const float NeverCalledUnscaledTime = -999f;

        [HarmonyPostfix]
        private static void Postfix(GameCamera __instance, ref Vector3 __result)
        {
            Player player = Player.m_localPlayer;
            if (__instance == null || player == null || player.m_eye == null)
            {
                ResetSmoothing();
                return;
            }

            // 换玩家（重生/换世界后 instanceID 变）或长暂停（超过守卫间隔没被调用：读档、窗口冻结）⇒
            // 归零重来，绝不把上一场景的 8m 抬升带进新场景。
            int pid = player.GetInstanceID();
            float now = Time.unscaledTime;
            if (pid != s_boundPlayerId || now - s_lastCallUnscaledTime > CameraLiftRules.StaleCallGuardSeconds)
            {
                s_boundPlayerId = pid;
                ResetSmoothing();
            }
            s_lastCallUnscaledTime = now;

            // R7：m_distance 反射不可用 ⇒ 一次 warning，本帧与以后都不抬升（没有它无法判断第一人称，
            // 宁可不抬也不猜）。第三人称与第一人称共用这一个读取点。
            float distance;
            if (!TryReadDistance(__instance, out distance))
            {
                ResetSmoothing();
                return;
            }

            // 眼位与视轴只取一次：后撤探测方向与最终写入方向必须是同一个（禁两处各取一份）。
            Vector3 eye = player.m_eye.position;
            Vector3 forward = player.m_eye.forward;

            float targetLift = 0f;
            float targetBack = 0f;
            float height;
            bool hasHeight = BeastMorph.TryGetTrueFormWorldHeight(player, out height);
            if (hasHeight && !CameraLiftRules.Suppressed && CameraLiftRules.ShouldLift(true, height))
            {
                targetLift = CameraLiftRules.LiftMeters(height);
                // R2 第一人称门（必须先于 R1 地形门）：G1 起后撤量是**严格下限** max(back, 1.2m)，
                // fpsGate 由 Core 的 ComposedBackMeters 内部消费（本补丁不自己拼 max，也不叠加）。
                targetBack = CameraLiftRules.ComposedBackMeters(height, distance);

                // dd_camtune 端内覆盖（非 cfg；仅真身期生效，退世界由 ResetOnExitWorld 清）。
                // 回归期调参须先征询监工，不擅自改默认常量。
                if (CameraLiftRules.TuneActive)
                {
                    targetLift = CameraLiftRules.TuneLift;
                    targetBack = CameraLiftRules.TuneBack;
                }

                // R1 ①：沿 +up 球投量头顶净空，预算「总上升量」（= lift + 后撤的向上分量，G3 低头场景）。
                // 不命中=露天不钳；命中则按净空−余量做预算。后撤无向上分量时与 G3 之前口径逐字相同。
                float clearance;
                float rise = CameraLiftRules.RiseMeters(targetLift, targetBack, -forward.y);
                if (rise > 0f && TryClearanceMeters(__instance, eye, Vector3.up, rise, out clearance))
                {
                    CameraLiftOffset clamped =
                        CameraLiftRules.ClampRiseByHeadroom(targetLift, targetBack, -forward.y, clearance);
                    targetLift = clamped.Lift;
                    targetBack = clamped.Back;
                }

                // R1 ②：沿实际后撤方向再球投一次，把后撤压进「自身方向」的净空内（G3 贴墙/贴岩）：
                // 否则后撤会把轴心推进岩体，原版 CollideRay2 随后把距离压到 0，相机塌缩回眼位=又埋龙头。
                if (targetBack > 0f && TryClearanceMeters(__instance, eye, -forward, targetBack, out clearance))
                {
                    targetBack = CameraLiftRules.ClampByHeadroom(targetBack, clearance);
                }
            }

            // R3：所有输入都过 SmoothDamp（0.35s）——真身开关、身高变化、陨石压制与否都不跳变。
            float dt = Time.deltaTime;
            s_lift = Mathf.SmoothDamp(s_lift, targetLift, ref s_liftVel,
                CameraLiftRules.SmoothTimeSeconds, Mathf.Infinity, dt);
            s_back = Mathf.SmoothDamp(s_back, targetBack, ref s_backVel,
                CameraLiftRules.SmoothTimeSeconds, Mathf.Infinity, dt);
            // 收敛到亚毫米级后钉 0：真身结束后不留任何「永远 1e-5 的偏移」破坏「回原机位」验收。
            if (Mathf.Abs(s_lift) < CameraLiftRules.SnapEpsilonMeters) s_lift = 0f;
            if (Mathf.Abs(s_back) < CameraLiftRules.SnapEpsilonMeters) s_back = 0f;
            if (s_lift == 0f && s_back == 0f) return;

            // 唯一写入点：只加返回值（up×lift + 视轴反方向×back），零原版相机字段写入。
            __result += Vector3.up * s_lift + (-forward) * s_back;
        }

        /// <summary>
        /// R2/R7：读原版 private m_distance。字段缺失/类型不符/非有限 ⇒ 一次 warning 后返回 false
        /// （调用方据此不抬升降级）。不抛异常、不写字段。
        /// </summary>
        private static bool TryReadDistance(GameCamera cam, out float distance)
        {
            distance = 0f;
            if (s_distanceField == null)
            {
                WarnDistanceUnavailable();
                return false;
            }
            object raw = s_distanceField.GetValue(cam);
            if (!(raw is float))
            {
                WarnDistanceUnavailable();
                return false;
            }
            float d = (float)raw;
            if (float.IsNaN(d) || float.IsInfinity(d))
            {
                WarnDistanceUnavailable();
                return false;
            }
            distance = d;
            return true;
        }

        private static void WarnDistanceUnavailable()
        {
            if (s_warnedDistanceField) return;
            s_warnedDistanceField = true;
            DouluoPlugin.Log.LogWarning("[Camera] GameCamera.m_distance 反射不可用——真身相机抬高降级为不抬升（不崩溃）");
        }

        /// <summary>
        /// R1：从眼位沿 <paramref name="direction"/> 球投量净空。返回 false = 没命中（该方向开阔）或无需探测
        /// （<paramref name="meters"/> ≤ 0），调用方保持原值不钳；命中则给沿该方向的命中距离
        /// （0 也可能 = 起点已在碰撞体内 ⇒ ClampByHeadroom 收敛到 0）。
        /// </summary>
        private static bool TryClearanceMeters(GameCamera cam, Vector3 origin, Vector3 direction,
            float meters, out float clearance)
        {
            clearance = 0f;
            if (!(meters > 0f)) return false;
            // 多探一个余量长度：命中点离相机球体越近，钳制越保守（绝不顶穿）。
            float probe = meters + CameraLiftRules.HeadroomPaddingMeters;
            RaycastHit hit;
            if (Physics.SphereCast(origin, CameraLiftRules.HeadroomProbeRadiusMeters, direction, out hit,
                    probe, cam.m_blockCameraMask, QueryTriggerInteraction.Ignore))
            {
                clearance = hit.distance;
                return true;
            }
            return false;
        }

        private static void ResetSmoothing()
        {
            s_lift = 0f;
            s_back = 0f;
            s_liftVel = 0f;
            s_backVel = 0f;
        }

        /// <summary>
        /// 退世界/回主菜单兜底（由 DouluoDalu.Update 里**不受 CfgEnabled 门控**的世界态跳变检测转调，m18-V5）：
        /// 静态平滑状态不随场景卸载，必须显式归零，否则新世界第一帧会带旧偏移。
        /// 压制计数与 dd_camtune 覆盖由 <see cref="CameraLiftRules.ResetOnExitWorld"/> 一并清。
        /// </summary>
        public static void ResetOnExitWorld()
        {
            ResetSmoothing();
            s_boundPlayerId = 0;
            s_lastCallUnscaledTime = NeverCalledUnscaledTime;
        }
    }
}
