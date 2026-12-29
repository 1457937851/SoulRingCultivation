using System;

namespace DouluoDalu
{
    // ============================================================================================
    // G40 层 3（12 单 e 片）：魂环年份全参数曲线——伤害外扩到范围/时长/CD/层数上限。
    // 纯核心层，零 Unity / BepInEx 引用，xUnit 可直测。
    //
    // 口径：
    //   ① 曲线求值**单源**：一律转调 SkillChannelCurveRules.Evaluate（channel.drain / scaleByChannel
    //      同一套 kind/rate/cap 语义），本文件不含任何公式实现（禁第二份求值器）。
    //   ② 曲线键 = SkillDefYearScalingV3 字段元数据（year_scale 下四条）：
    //        range    → 范围：Targeting.Range/Radius/Length/Width + Delivery.Distance/Radius/SplashRadius
    //                    + Payload.Radius；
    //        duration → 时长：Delivery.Duration + Payload.Duration；
    //        cooldown → 技能 CD：plan.Cd（普通分支 SetCooldown 与通道 InitFromPlan 都读它）；
    //        stacks   → 层数上限：Payload.MaxStacks。
    //      伤害**不走** year_scale：继续走 SkillSystem.SkillYearMultiplier 单点（历史口径，本层不动）。
    //   ③ 作用层：G44 换身份 / G41 换变体之后的**最终选定 plan** 参数（最下游参数层，与两层正交）；
    //      重建计划只动上述 4 组参数，其余字段（身份/消耗/矩阵/曲线/演出…）原样引用承接。
    //   ④ 确定性：纯函数（同 Year + 同曲线 ⇒ 同结果；求值器 Math.Pow/Floor/Round 均确定性）。
    //   ⑤ 缺省零变化：plan==null / Extras==null / YearScale==null / 四条曲线全中性 ⇒ 返回原 plan 引用
    //      （零分配、与旧行为逐位等价）；基线 505 行（2 参 TryCompile，extras=null）恒同引用。
    //   ⑥ 零换包：只消费 04 单预留的 SkillDefYearScalingV3（year_scale），无新 def JSON 键/CSV/ZDO。
    // ============================================================================================

    /// <summary>G40 年份缩放入口（legacy 退役批·R2：年份曲线机制删除，仅保加成项兑现入口）。</summary>
    public static class SkillYearScalingRules
    {
        /// <summary>
        /// 施放期最终计划缩放（宿主插点：G41 Select 之后 / 冷却门之前，SkillSystem.CastSkill）。
        /// <para>
        /// legacy 退役批·R2（尘拍 A12「保函数名 ScaleForYear 最小改」）：G40 年份曲线机制已删
        /// （<c>year_scale</c> 字段/求值/RescaledForYear 全撤），本函数只保留积分片 b 的**加成项兑现**
        /// （6 选 1 逐 kind + 按实际环年份/设计年份牵制）——它是保留计价面
        /// <see cref="SkillBoostRules.ApplyToPlan"/> 的唯一运行期入口（四个调用点共用）。
        /// 中性（无加成项）⇒ 原实例引用返回，基线 1082 条零行为变化；
        /// 幂等位 <see cref="SkillPrimitivePlan.BoostApplied"/> 防空放 fallback 二次放大。
        /// </para>
        /// </summary>
        public static SkillPrimitivePlan ScaleForYear(SkillPrimitivePlan plan, float year)
        {
            if (plan == null) return null;
            return SkillBoostRules.ApplyToPlan(plan, year);
        }
    }
}
