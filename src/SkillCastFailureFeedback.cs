using System;
using System.Collections.Generic;
using UnityEngine;

namespace DouluoDalu
{
    /// <summary>
    /// G14④ 统一施放失败反馈入口（运行时单源）：
    /// 文本映射与节流判定在 Core 的 <see cref="SkillCastFailureRules"/>（纯函数、xUnit 直测），
    /// 本类只做「一次 ShowMsg + 可选音效 + 同一原因节流」的落地，避免各处再各写一套
    /// `DouluoPlugin.ShowMsg("XX不足")`。
    ///
    /// 口径：
    /// ① 单源：任何失败都走 <see cref="Report"/>，禁止在业务点自己拼中文；
    /// ② 节流：同一原因 <see cref="SkillCastFailureRules.DefaultThrottleSeconds"/> 内只提示一次（防连点刷屏）；
    ///    **唯一例外** = 落点类拒绝（<c>bypassThrottle: true</c>）——那种提示同时伴随「落点被清掉」这个玩家看不见的
    ///    状态变更，被吞掉就等于「点没了却没人说为什么」（片 10 修复，口径见 <see cref="SkillCastFailureRules.ShouldReport"/>）；
    /// ③ 音效可选：<see cref="SoundHook"/> 由 HUD/音效单注入（本单不绑定具体音源，零资源依赖）；
    /// ④ 零资源、零指纹：纯代码，不改 CSV/版本号，朋友旧包无需换。
    /// </summary>
    public static class SkillCastFailureFeedback
    {
        /// <summary>可选音效钩子（注入方负责播「拒绝」音；null = 不播）。</summary>
        public static Action<SkillCastFailure> SoundHook;

        /// <summary>节流时间轴（Unity 侧默认取 <c>Time.time</c>，测试可替换）。</summary>
        public static Func<float> Clock = UnityClock;

        private static SkillCastFailure s_lastReason;
        private static float s_lastReportAt;
        private static bool s_hasLast;

        // 探针波 A：**前**节流口径的最近失败原因（只读记录，零行为变更）。
        // 与 s_lastReason 的区别：s_lastReason 只在「真的弹了提示」时刷新，本字段只要进过 Report 就刷新——
        // 端内连点被判据依赖时（reportSerial 涨了但提示被节流吞掉），只有它能证明「这次失败的原因是什么」。
        private static SkillCastFailure s_lastRawReason;
        private static bool s_hasRawReason;

        private static float UnityClock()
        {
            return Time.time;
        }

        /// <summary>重置节流状态（退出世界 / 试放开始等场景调用）。</summary>
        public static void Reset()
        {
            s_hasLast = false;
            s_lastReason = SkillCastFailure.OutOfRange;
            s_lastReportAt = 0f;
            s_hasRawReason = false;
            s_lastRawReason = SkillCastFailure.OutOfRange;
            s_markedRejectAt = 0f;
            s_hasMarkedReject = false;
            s_lastMarkedRejectReason = SkillCastFailure.NoMapPoint;
            MarkedPointClearCount = 0;
        }

        // ---------------- m8-s07-meteor 片 3.1（红队 A-3 / A-7）：落点类拒绝的重按守卫 + 只读记忆 ----------------

        private static float s_markedRejectAt;
        private static bool s_hasMarkedReject;
        private static SkillCastFailure s_lastMarkedRejectReason = SkillCastFailure.NoMapPoint;

        /// <summary>
        /// 记一次「落点类拒绝」（地图选点路径的整发作废）。
        /// 为什么要单独记：这类拒绝**退魂力且不进冷却**，玩家可以连按；而领域终结（<c>DdFieldRuntime</c>）
        /// 与施法表现（<c>PlayPresentation</c>）在 delivery 之前就已结算，退费救不回来 ⇒ 变成零成本刷终结/音效。
        /// 记时间戳后由 <see cref="IsInMarkedPointRejectGuard"/> 在施放入口挡掉窗口内的重按。
        /// </summary>
        public static void NoteMarkedPointReject(SkillCastFailure reason)
        {
            s_markedRejectAt = Clock != null ? Clock() : 0f;
            s_hasMarkedReject = true;
            s_lastMarkedRejectReason = reason;
        }

        /// <summary>是否处于「落点类拒绝」的 1s 重按守卫窗口内（窗口内施放入口静默丢弃）。</summary>
        public static bool IsInMarkedPointRejectGuard
        {
            get
            {
                // 判定单源在 Core（真值表可直测），这里只提供时间戳
                float now = Clock != null ? Clock() : 0f;
                return SkillCastFailureRules.IsInMarkedPointRejectGuard(
                    now, s_markedRejectAt, s_hasMarkedReject, SkillCastFailureRules.MarkedPointRejectReguardSeconds);
            }
        }

        /// <summary>最近一次落点类拒绝的原因（只读探针用；从未发生时返回 <see cref="SkillCastFailure.NoMapPoint"/>）。</summary>
        public static SkillCastFailure LastMarkedPointReject { get { return s_lastMarkedRejectReason; } }

        /// <summary>是否真的发生过落点类拒绝（探针据此区分「没拒过」与「拒过且原因是 NoMapPoint」）。</summary>
        public static bool HasMarkedPointReject { get { return s_hasMarkedReject; } }

        /// <summary>
        /// 因「落点永久不可用」被自动清除的次数（片 6.2，探针 `pointsCleared=`）。
        /// 为什么单独计数：端内复现「一直失败」时，这个数从 0 变 1 就是根因修复生效的直接证据
        /// （清点后下一次按技能键会回到「选点态」而不是拿同一个坏点重试）。
        /// </summary>
        public static int MarkedPointClearCount { get; private set; }

        /// <summary>记一次「落点被自动清除」（由 <c>TraversalRuntime.ClearRejectedMarkedPoint</c> 调用）。</summary>
        public static void NoteMarkedPointCleared()
        {
            MarkedPointClearCount++;
        }

        /// <summary>
        /// 上报序号（片 6.2）：每调一次 <see cref="Report"/> 就 +1，**含被节流的那次**
        /// （节流只表示「刚说过同样的原因」，原因本身仍然向玩家传达过了）。
        /// 用途 = 让上层区分「这次失败已经有人报过具体原因」与「一路静默到最后」：
        /// 真身槽的机制位在分派失败后会补一句「XX 释放失败」，若已报过具体原因就**不该再重复**一条更模糊的
        /// （端内 bug 报告里玩家只看到「释放失败」就是这个模糊句盖在具体原因后面）。
        /// </summary>
        public static int ReportSerial { get; private set; }

        /// <summary>
        /// 最近一次**真正提示出来**的失败原因（**后**节流口径；见 <see cref="SkillCastFailureRules.ShouldReport"/>）。
        /// 探针 dd_caststate 的 `lastFailure=` 数据源；从未提示过 ⇒ <see cref="HasLastReport"/> 为 false（探针打 none）。
        /// 纯只读属性，零行为变更。
        /// </summary>
        public static SkillCastFailure LastReportedReason { get { return s_lastReason; } }

        /// <summary>是否真的提示过一次失败（区分「没失败过」与「失败原因恰为枚举 0」）。</summary>
        public static bool HasLastReport { get { return s_hasLast; } }

        /// <summary>
        /// 最近一次**进过 <see cref="Report"/> 的**失败原因（**前**节流口径：被节流吞掉提示的那次也刷新）。
        /// 用途 = 连点场景的稳定断言（`reportSerial` 会涨，`lastFailure` 可能因节流不变）。
        /// </summary>
        public static SkillCastFailure LastReportRawReason { get { return s_lastRawReason; } }

        /// <summary>是否进过至少一次 Report（前节流口径）。</summary>
        public static bool HasLastReportRaw { get { return s_hasRawReason; } }

        /// <summary>
        /// 标记「这次失败已经给过**玩家可见的具体原因**」（片 6.3）。
        /// 用途：某条路径自己用 <c>DouluoPlugin.ShowMsg</c> 说了更贴切的话（例如「先关掉大地图（M）再按 3」），
        /// 不想让 <see cref="Report"/> 再包一层通用前缀，但又必须让上层知道「已经说过了」——
        /// 否则上层会补一句模糊的「XX 释放失败」把具体原因盖住（片 6.2 端内复测的就是这个形态）。
        /// 只递增序号、不弹任何文本。
        /// </summary>
        public static void NoteReportedElsewhere()
        {
            ReportSerial++;
        }

        /// <summary>
        /// 上报一次施放失败。返回是否真的提示了（被节流时为 false，便于调用方判重）。
        /// 参数：<paramref name="displayName"/> = 技能显示名（可空）；<paramref name="detail"/> = 可选补充说明。
        /// <paramref name="overrideSentence"/> = 整句覆盖（片 8）：默认为 null ⇒ 走
        /// <see cref="SkillCastFailureRules.Compose(string, SkillCastFailure, string)"/> 的「技名：原因」；
        /// 非 null ⇒ 原样弹这句（用于把「原因 + 清点」并成**一条**，避免 MessageHud 后一条挤掉前一条）。
        /// 包办口径不变（仍是一次 <see cref="DouluoPlugin.ShowMsg"/>），只是文案由调用方给。
        /// <paramref name="bypassThrottle"/> = 跳过节流（片 10）：仅当这条提示**同时伴随一个玩家看不见的状态变更**时才可传 true
        /// （全仓唯一消费点 = 落点类拒绝；口径与理由见 <see cref="SkillCastFailureRules.ShouldReport"/>）。
        /// 跳过节流**不改**其它任何口径：<see cref="ReportSerial"/> 照旧 +1、节流时间轴照旧刷新（后续同原因的普通上报仍被压）、
        /// 音效分支与整句覆盖不变。
        /// </summary>
        public static bool Report(string displayName, SkillCastFailure reason, string detail = null,
            string overrideSentence = null, bool bypassThrottle = false)
        {
            ReportSerial++;
            s_lastRawReason = reason;
            s_hasRawReason = true;
            float now = Clock != null ? Clock() : 0f;
            if (!SkillCastFailureRules.ShouldReport(
                    reason, s_lastReason, s_hasLast, s_lastReportAt, now,
                    SkillCastFailureRules.DefaultThrottleSeconds, bypassThrottle))
            {
                return false;
            }

            s_hasLast = true;
            s_lastReason = reason;
            s_lastReportAt = now;

            DouluoPlugin.ShowMsg(overrideSentence ?? SkillCastFailureRules.Compose(displayName, reason, detail));

            if (SkillCastFailureRules.WantsSound(reason))
            {
                try
                {
                    var hook = SoundHook;
                    if (hook != null) hook(reason);
                }
                catch (Exception e)
                {
                    if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[CastFailure] sound hook failed: " + e.Message);
                }
            }
            return true;
        }

        /// <summary>便捷入口：把 `delivery_params` 解析错误直接转成参数非法提示（错误原文进日志，不甩给玩家）。</summary>
        public static bool ReportInvalidParam(string displayName, string error)
        {
            if (DouluoPlugin.Log != null && !string.IsNullOrEmpty(error))
            {
                DouluoPlugin.Log.LogWarning("[CastFailure] invalid param: " + error);
            }
            return Report(displayName, SkillCastFailure.InvalidParam, null);
        }
    }
}
