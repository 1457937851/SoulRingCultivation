using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DouluoDalu
{
    // ============================================================================================
    // M8-05b3 试跑纯核心层（零 Unity）：编辑器「试放」按钮的校验 + 降型编译路径。
    // 口径对齐 dd_primitive（ConsoleCommands.DdPrimitive）：SkillDefV3 降型 → ActiveSkillRowV2 →
    // SkillPrimitivePlan.TryCompile；lint 红拦截试跑；Execute 消费端由宿主（SkillPrimitiveRunner.Execute）
    // 端内协调（不耗资源不记 CD 的调试口径已由 DdPrimitive 骨干证实），本文件只出纯逻辑可 xUnit 断言。
    // ============================================================================================

    /// <summary>试跑结果（纯核心层；Execute 端内协调，不在本文件）。</summary>
    public sealed class SkillForgeTrialResult
    {
        public bool Ok = false;
        public string Error = "";
        /// <summary>lint 三色报告（红拦截试跑，黄/绿可试跑）。</summary>
        public SkillDefLintReport Lint = null;
        /// <summary>降型编译成功后的执行计划（不可变）。</summary>
        public SkillPrimitivePlan Plan = null;
        /// <summary>试跑回显摘要（瞄准/投送/效果块 + 数值关键项，讲结果口径）。</summary>
        public string Summary = "";
    }

    /// <summary>试放执行失败原因（无本地玩家/不支持投送/未就绪）；Panel 据此回显，文案单源在 Core。</summary>
    public enum SkillForgeTrialExecuteFail
    {
        None = 0,
        NoLocalPlayer = 1,
        UnsupportedDelivery = 2,
        NotReady = 3,
    }

    public static class SkillForgeTrial
    {
        /// <summary>
        /// 试放入口可见性单源（尘拍板 2026-11-29：暂时隐藏试放，玩家只允许做完技能获取后释放）。
        /// cfg [魂技工坊] 显示试放按钮 为 true 才显示；无 cfg（null，克隆体/未初始化）按不可见处理（fail-closed 绝不误放）。
        /// 纯函数（xUnit）；UI 侧按钮显隐与 OnTrial 入口闸同读此单源。
        /// </summary>
        public static bool IsEntryVisible(bool? cfgVisible)
        {
            return cfgVisible.HasValue && cfgVisible.Value;
        }

        /// <summary>
        /// 试放前准备：lint 三色 → 降型 → TryCompile。红拦截返回 Ok=false + 人话 error（取第一条红消息）；
        /// 编译失败返回 Ok=false + 编译错误；成功返回 Ok=true + Plan + Summary。
        /// </summary>
        public static SkillForgeTrialResult Prepare(SkillDefV3 def)
        {
            var result = new SkillForgeTrialResult();
            if (def == null)
            {
                result.Error = "定义对象为空，无法试放";
                return result;
            }

            result.Lint = SkillDefV3Lint.LintSingle(def);
            if (!result.Lint.CanSave)
            {
                var red = FirstRed(result.Lint);
                result.Error = red != null
                    ? "lint 红拦截试跑：" + red.Message + "（" + red.Suggestion + "）"
                    : "lint 红拦截试跑";
                return result;
            }

            SkillPrimitivePlan plan;
            string compileError;
            if (!SkillDefV3Downcast.TryCompile(def, out plan, out compileError))
            {
                result.Error = compileError;
                return result;
            }

            result.Plan = plan;
            result.Ok = true;
            result.Summary = Describe(plan);
            return result;
        }

        private static SkillDefLintIssue FirstRed(SkillDefLintReport report)
        {
            if (report == null) return null;
            for (int i = 0; i < report.Issues.Count; i++)
            {
                if (report.Issues[i].Severity == SkillDefLintSeverity.Red) return report.Issues[i];
            }
            return null;
        }

        /// <summary>试跑摘要（讲结果：瞄准/投送/效果块数 + 伤害倍率 + 冷却 + 魂力消耗）。</summary>
        public static string Describe(SkillPrimitivePlan plan)
        {
            if (plan == null) return "";
            var sb = new StringBuilder();
            sb.Append("瞄准=").Append(SkillV2Enums.ToWire(plan.Targeting.Kind));
            sb.Append(" 投送=").Append(SkillV2Enums.ToWire(plan.Delivery.Kind));
            sb.Append(" 效果块=").Append(plan.Payloads.Count);
            sb.Append(" 伤害×").Append(plan.DmgScale.ToString("0.##", CultureInfo.InvariantCulture));
            sb.Append(" 冷却").Append(plan.Cd.ToString("0.##", CultureInfo.InvariantCulture)).Append("s");
            sb.Append(" 魂力").Append(plan.SpiritCost.ToString("0.##", CultureInfo.InvariantCulture));
            return sb.ToString();
        }

        /// <summary>安全区提醒（施放前预告，真伤害不扣魂力/CD）；Panel 与 DescribeExecute 共用单源。</summary>
        public const string SafetyNote = "真伤害，请到安全区试放";

        /// <summary>试放前预告：摘要（讲结果）+ 安全区提醒；空摘要只出安全区提醒。</summary>
        public static string DescribePreview(string summary)
        {
            string s = string.IsNullOrEmpty(summary) ? "" : summary;
            return s + (s.Length > 0 ? " " : "") + "（" + SafetyNote + "）";
        }

        /// <summary>
        /// 试放真机执行结果回显（23 单：OnTrial 接 Execute 后讲结果；纯函数，UI 回填 s_trialResult）。
        /// ok=true 附命中目标数；「命中」口径 = 瞬间伤害 + DoT 施加（DoT 逐跳 tick 不重复计；治疗/召唤/护盾不计入）。
        /// 异步投送（投射物/飞剑/引导齐射/多段/领域）后续命中不计入即时数字（试放只回显同步打靶受体）。
        /// ok=false 按 fail 实际失败原因回显（无本地玩家/不支持投送/未就绪）。
        /// </summary>
        public static string DescribeExecute(bool ok, int targetCount, SkillForgeTrialExecuteFail fail = SkillForgeTrialExecuteFail.NotReady)
        {
            if (ok) return "✓ 已施放" + (targetCount > 0 ? "，命中 " + targetCount + " 目标（瞬间伤害+持续伤害；飞行/引导后续命中另计）" : "");
            switch (fail)
            {
                case SkillForgeTrialExecuteFail.NoLocalPlayer:
                    return "× 试放执行失败（无本地玩家）";
                case SkillForgeTrialExecuteFail.UnsupportedDelivery:
                    return "× 试放执行失败（该投送形态暂不支持真机试放）";
                default:
                    return "× 试放执行失败（玩家或魂状态未就绪）";
            }
        }

        // ============================================================================================
        // G42 多段连击结构摘要（本片 UI+字段，消费归 10 单）
        // ============================================================================================


    }
}
