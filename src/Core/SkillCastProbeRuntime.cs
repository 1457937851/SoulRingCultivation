namespace DouluoDalu
{
    // ============================================================================================
    // 探针波 A · dd_caststate 的**运行时只读记录**（零行为变更）。
    //
    // 为什么需要它：判定「这一发施放到底成没成」目前只有 HUD 提示（SkillCastFailureFeedback →
    // DouluoPlugin.ShowMsg，纯 HUD 无日志无出口），端内回归拿不到可断言的量。本类只做两件记录动作：
    //   ① <see cref="NotePlan"/>：CastSkill 在「本发真正要执行的计划」定稿处（G41 变体 → G42 段选择 →
    //      G40 年份缩放之后）留一份**引用**（SkillPrimitivePlan 全字段只读，引用持有零语义影响）；
    //   ② <see cref="CompleteCast"/>：宿主 Cast 拿到 CastSkill 的返回值后留一份成败 + 序号。
    // 两条记录都不参与任何判定分支、不读也不写玩家状态、不落存档、不同步 ⇒ 产品行为逐字节不变。
    //
    // 口径声明（供 Spec 审察）：
    //   · <see cref="LastCastOk"/> = **最近一次 CastSkill 的返回值**，包含「门/扣费/落点拒绝」导致的 false；
    //     真身技/怪物技（TrueBodyInput 分支）与「槽里没技」等**未进入 CastSkill 的**路径不刷新它（无施放发生）。
    //   · <see cref="LastPlan"/> 是引用而非快照：计划对象只读，且被注册表长期持有 ⇒ 无需拷贝。
    //   · 本类**不认识** Unity 类型，故 planDigest 的渲染仍在宿主探针（Core 只提供纯函数
    //     <see cref="ProbeFormatRules.PlanDigest"/>）。
    // ============================================================================================

    /// <summary>施放结果只读记录（dd_caststate 唯一数据源；零行为变更）。</summary>
    public static class SkillCastProbeRuntime
    {
        /// <summary>CastSkill 被调用并返回的累计次数（含失败）。</summary>
        public static int CastSerial { get; private set; }

        /// <summary>最近一次 CastSkill 的返回值（true = 施放已结算成功）。</summary>
        public static bool LastCastOk { get; private set; }

        /// <summary>最近一次施放**计划**的 skillId（权威身份；空 = 还没有任何计划被记录）。</summary>
        public static string LastSkillId { get; private set; }

        /// <summary>最近一次施放的魂技 order（dd_cd 的键；0 = 未记录）。</summary>
        public static int LastOrder { get; private set; }

        /// <summary>最近一次施放真正要执行的计划（只读引用；null = 未记录）。</summary>
        public static SkillPrimitivePlan LastPlan { get; private set; }

        /// <summary>是否已记录过至少一次施放（探针据此区分「没放过」与「放过但失败」）。</summary>
        public static bool HasCast { get { return CastSerial > 0; } }

        /// <summary>
        /// 记录「本发真正要执行的计划」（CastSkill 内、段选择与年份缩放之后调用一次）。
        /// 同时刷新 skillId/order 的口径：计划身份的 SkillId 是权威身份（G44 重绑后与槽位 order 不同）。
        /// </summary>
        public static void NotePlan(SkillPrimitivePlan plan, int order)
        {
            if (plan == null) return;
            LastPlan = plan;
            LastSkillId = plan.SkillId ?? "";
            LastOrder = order;
        }

        /// <summary>记录一次 CastSkill 的返回值（宿主 Cast 在拿到返回值后调用一次）。</summary>
        public static void CompleteCast(bool ok)
        {
            CastSerial++;
            LastCastOk = ok;
        }

        /// <summary>清空记录（出世界 / 重生：与其它会话级账本同链，防跨档残留）。</summary>
        public static void Reset()
        {
            CastSerial = 0;
            LastCastOk = false;
            LastSkillId = "";
            LastOrder = 0;
            LastPlan = null;
        }
    }
}
