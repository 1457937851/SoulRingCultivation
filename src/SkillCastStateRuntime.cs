using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace DouluoDalu
{
    // ============================================================================================
    // M8-10 施法态运行时账本（充能层数 / 多段进度）：按 SoulState 挂在内存里，**不落存档**。
    //
    // 为什么不进 SoulState / dd_cd：
    //   · dd_cd 是存档键（SoulSaveCodec.KeyCooldowns），扩存储口径 = 换包边界 + 存档兼容风险；
    //   · 充能层数与多段进度都是「本次在线期间的战术态」，重进世界从头开始是合理口径（11/13 单如需
    //     跨端同步再单独评估），本单只做本地消费（联机不变量：不新增 ZDO 键 / 不新增 RPC）。
    // 失效点：出世界（SkillPrimitiveRunner.ResetOnExitWorld）、定义重编译（Clear），与既有 flags 同源。
    // ============================================================================================

    /// <summary>单个技能的充能层数快照。</summary>
    public struct SkillChargeState
    {
        /// <summary>剩余层数。</summary>
        public int Remaining;
        /// <summary>层数上限（记录当时的 extras 口径；定义改了按新值重算）。</summary>
        public int Max;
    }

    /// <summary>单个技能的多段进度快照。</summary>
    public struct SkillSegmentState
    {
        /// <summary>上一次施放处在第几段（1 起，0 = 从未施放）。</summary>
        public int LastIndex;
        /// <summary>上一次施放的时间戳（秒；用于段窗口判定）。</summary>
        public float LastAt;
    }

    /// <summary>施法态账本（充能 + 多段），按 SoulState 弱引用挂载，出世界清空。</summary>
    public static class SkillCastStateRuntime
    {
        private static readonly ConditionalWeakTable<SoulState, Dictionary<int, SkillChargeState>> s_charges =
            new ConditionalWeakTable<SoulState, Dictionary<int, SkillChargeState>>();

        /// <summary>当前剩余层数（未初始化 = 满层）。</summary>
        public static int PeekCharges(SoulState soul, int order, SkillRuntimeExtras extras)
        {
            int max = SkillCostRules.MaxChargesOf(extras);
            if (soul == null) return max;
            Dictionary<int, SkillChargeState> map = s_charges.GetOrCreateValue(soul);
            SkillChargeState st;
            if (!map.TryGetValue(order, out st) || st.Max != max) return max;
            return Mathf.Clamp(st.Remaining, 0, max);
        }

        /// <summary>
        /// 施放成功时消耗 1 层。返回 true = 层数已耗尽（本次应当进完整冷却），false = 还有余量（不进冷却）。
        /// extras 缺省（charges=1）⇒ 恒 true ⇒ 旧行为（每次施放都进冷却）。
        /// </summary>
        public static bool ConsumeCharge(SoulState soul, int order, SkillRuntimeExtras extras)
        {
            return SettleCharge(soul, order, extras, true);
        }

        /// <summary>
        /// 结算点扣层（P0-2 单源委托 <see cref="SkillCostRules.SettleCharge"/>）：
        /// <paramref name="consumed"/> = 本次是否「真正成功结算」（引导 Release / 普通施放成功）；
        /// 打断、取消、失败一律传 false ⇒ 不扣层（解「打断永久少层」）。返回 true = 层数耗尽，应进完整冷却。
        /// </summary>
        public static bool SettleCharge(SoulState soul, int order, SkillRuntimeExtras extras, bool consumed)
        {
            int max = SkillCostRules.MaxChargesOf(extras);
            int current = PeekCharges(soul, order, extras);
            int remaining;
            bool exhausted = SkillCostRules.SettleCharge(current, max, consumed, out remaining);
            if (soul != null && max > 1)
            {
                Dictionary<int, SkillChargeState> map = s_charges.GetOrCreateValue(soul);
                map[order] = new SkillChargeState { Remaining = remaining, Max = max };
            }
            return exhausted;
        }

        /// <summary>冷却结束时回满层数（由 SkillSystem 在写 CD 的同一处调用；未配置充能技无副作用）。</summary>
        public static void RefillCharges(SoulState soul, int order, SkillRuntimeExtras extras)
        {
            int max = SkillCostRules.MaxChargesOf(extras);
            if (max <= 1 || soul == null) return;
            Dictionary<int, SkillChargeState> map = s_charges.GetOrCreateValue(soul);
            map[order] = new SkillChargeState { Remaining = max, Max = max };
        }

        /// <summary>
        /// 充能与冷却的**唯一同步口径**（P0-1 修死锁）：CD 已到期（<paramref name="cooldownRemaining"/> ≤ 0）
        /// ⇒ 把层数回满再返回剩余层数；CD 未到期 ⇒ 原样返回。
        /// 施放前置判定必须走本函数（而不是裸 <see cref="PeekCharges"/>），否则「层数用尽 + 写 CD」之后
        /// 只剩「层数 ≤ 0 拒绝」，CD 到期了也不会回层 —— 技能永久不可用。
        /// 单参 extras 缺省（charges=1）⇒ 恒返回 1，且不写账本（旧行为零开销）。
        /// </summary>
        public static int ChargesAvailable(SoulState soul, int order, SkillRuntimeExtras extras, float cooldownRemaining)
        {
            int max = SkillCostRules.MaxChargesOf(extras);
            if (max <= 1) return max;
            int available = SkillCostRules.ChargesAvailable(PeekCharges(soul, order, extras), max, cooldownRemaining);
            if (cooldownRemaining <= 0f) RefillCharges(soul, order, extras);   // CD 到期 = 充能周期结束：写回满层
            return available;
        }





        /// <summary>清空某个魂师的施法态（换魂 / 出世界）。</summary>
        public static void Clear(SoulState soul)
        {
            if (soul == null) return;
            Dictionary<int, SkillChargeState> cm;
            if (s_charges.TryGetValue(soul, out cm)) cm.Clear();
        }
    }
}
