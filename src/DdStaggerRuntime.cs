using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace DouluoDalu
{
    /// <summary>
    /// 原版**削韧累积通路**的唯一反射宿主（批 3 · S2 · P1-9 上收）。
    ///
    /// <para>背景：`Character.AddStaggerDamage(float, Vector3, HitData)` 是 protected，反编译取证
    /// （character_ilspy.cs:2611-2655）确认它内部自带两道守卫——`m_staggerDamageFactor &lt;= 0` 直接早退（免疫）、
    /// `hit` 只用于伤害归属（可传 null）——因此可以用 `null` HitData 安全调用，**只累积削韧、不产生伤害**。
    /// 阈值 = `maxHp × m_staggerDamageFactor`，达阈值由**原版**触发硬直（不是宿主手调 `Stagger()`）。</para>
    ///
    /// <para>为什么单独成类（规格 §3.3 实现方案 ③/④）：P1-9 之前这份反射只活在 `TraversalRuntime`（冲撞/拉拽削韧），
    /// 技能载荷（`stagger_flat`）也要用同一条通路。若两处各留一份 `MethodInfo`，就会出现「加载期自检只查一处、
    /// 另一处静默失效」的分叉。本类收口后：
    /// ① `TraversalRuntime.ApplyKnockback` 转调 <see cref="AddPoints"/>（行为逐字节不变）；
    /// ② `SkillPayloadExecutor.ExecuteDamage`（`stagger_flat` 点数通道）走 `CoopSyncManager.RouteEnemyStagger`
    /// （联机同步修复批 G-1 方案 S-2：非 owner 一条 RPC 交 owner，owner/离线再转调 <see cref="AddPoints"/>）；
    /// ③ 加载期自检由 `TraversalRuntime.ReflectionSelfCheck` 转调 <see cref="ReflectionSelfCheck"/> 合并上报。
    /// `InvokeLocal` = 反射体本体（不路由，仅供 <see cref="AddPoints"/> 与 owner 端 RPC 处理器调用，防环）。
    /// **源码锁**（tests/SkillStaggerFlatTests.cs）：`AddStaggerDamageMethod` 只在本文件出现 1 次、
    /// 在 `TraversalRuntime.cs` 出现 0 次；`DouluoDalu.cs` 的 `ReflectionSelfCheck()` 引用仍为 1。</para>
    /// </summary>
    public static class DdStaggerRuntime
    {
        /// <summary>
        /// 原版削韧累积入口（protected）。解析失败 = null（调用方据此静默跳过 + 加载期自检喷日志）。
        /// `hit` 传 null 安全：原版只在 `hit != null` 分支里读它算伤害归属，本通路只要累积削韧。
        /// </summary>
        private static readonly MethodInfo AddStaggerDamageMethod = AccessTools.Method(
            typeof(Character), "AddStaggerDamage", new Type[] { typeof(float), typeof(Vector3), typeof(HitData) });

        /// <summary>反射是否已接通（供自检/探针读取；正常运行时恒 true）。</summary>
        public static bool IsWired { get { return AddStaggerDamageMethod != null; } }

        /// <summary>
        /// 给角色累积 <paramref name="points"/> 点削韧（点数 = **绝对量**，不是倍率；与载荷键
        /// `stagger`（倍率）是两条正交通道）。
        ///
        /// <para>中性早退：目标空/已死/点数 ≤ 0/反射未解析 ⇒ false（**不抛异常、不记日志**，
        /// 反射缺失由加载期自检统一喷一次）。</para>
        ///
        /// <para>目标 `m_staggerDamageFactor &lt;= 0`（免疫）时原版自带早退 ⇒ 本调用零效果但不报错
        /// （规格 T4）。</para>
        /// </summary>
        public static bool AddPoints(Character target, float points, Vector3 dir)
        {
            if (target == null || target.IsDead()) return false;
            if (float.IsNaN(points) || points <= 0f) return false;
            if (AddStaggerDamageMethod == null) return false;
            return InvokeLocal(target, points, dir);
        }

        /// <summary>
        /// 反射体本体（**不路由**）：把 <paramref name="points"/> 点削韧直接累积到**本端**的 <paramref name="target"/> 上。
        ///
        /// <para>联机同步修复批（G-1 stagger_flat，方案 S-2）：只有两处调用——<see cref="AddPoints"/>（本地路径）与
        /// <c>CoopSyncManager.RPC_StaggerEnemy</c>（owner 端收到跨端路由 RPC 后直接反射累积；**严禁再走路由**，防环）。</para>
        ///
        /// <para>守卫与 <see cref="AddPoints"/> 同口径（目标空/已死/点数 ≤0/反射未解析 ⇒ false，不抛异常不记日志）。</para>
        /// </summary>
        public static bool InvokeLocal(Character target, float points, Vector3 dir)
        {
            if (target == null || target.IsDead()) return false;
            if (float.IsNaN(points) || points <= 0f) return false;
            if (AddStaggerDamageMethod == null) return false;
            try
            {
                AddStaggerDamageMethod.Invoke(target, new object[] { points, dir, null });
                return true;
            }
            catch (Exception e)
            {
                // 单次失败不刷屏：同一 tick 大量目标时会重复命中本行，故只在 Debug 级详细化
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[Stagger] AddStaggerDamage failed: " + e.Message);
                return false;
            }
        }

        /// <summary>
        /// 加载期反射自检（由 `TraversalRuntime.ReflectionSelfCheck` 转调合并）：断链会让冲撞/拉拽削韧与
        /// 技能 `stagger_flat` 一起**静默失效**，必须在进世界时就喷进日志。返回问题清单（空 = 通过）。
        /// </summary>
        public static IReadOnlyList<string> ReflectionSelfCheck()
        {
            var problems = new List<string>();
            if (AddStaggerDamageMethod == null)
            {
                problems.Add("AddStaggerDamage 反射未解析（冲撞/拉拽削韧、技能 stagger_flat 点数累积将静默失效）");
            }
            return problems;
        }
    }
}
