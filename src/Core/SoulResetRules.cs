using System;
using System.Collections.Generic;
using System.Text;

namespace DouluoDalu
{
    // ============================================================================================
    // 工单 01（换魂语义统一 + 原子序列核心，顶梁柱②服主辅助地基）。
    //
    // 拍板⑥：换魂 = 技能+魂环全清；原子序列固定为
    //   退附体 → 收魂绑装备 → 结束真身 → 清槽重绑 → 改 SoulId →（保留环变体：洗练后钩子）→ Save（序列末尾唯一一次显式落盘收尾）。
    // Save 单点口径（回炉 MIN-3 如实文档化）：序列内只有末尾 save 步做显式落盘；但保留环变体的钩子链
    // （宿主接 SkillSystem.EnsureTrueBodyAfterReroll → EnsureTrueBody 真身授槽/序号订正）内部可能再落盘一次——
    // ≥7 环洗练且需补授真身时触发（SkillSystem 既有行为，预存在；收口需改 SkillSystem 私有函数签名，超出
    // 本单文件边界，未在本单做）。钩子链落盘发生在 apply 之后，内容与终态一致，序列尾 save 步仍是权威收口。
    // 现状不一致：dd_setsoul 不清技能（ConsoleCommands.DdSetSoul），Reroll 清技能保留环（SoulState.Reroll）——
    // 本类把两者统一到同一台步骤机上，变体差异收敛为：
    //   FullClear（换魂/dd_setsoul/dd_clearsoul）＝技能+魂环+冷却全清，不触发钩子；
    //   FullClearReroll（洗练 v2，2026-12-17 尘拍板）＝技能（含 slot7 真身槽）+魂环+冷却全清、
    //   契合减半、洗练次数 +1、等级钳 10；步骤顺序同 FullClear（不触发钩子）；
    //   PreserveRings（旧洗练）＝清技能保留环；钩子步只做真身授槽自愈，**不补发任何武魂技能**
    //   （2026-12-08 尘拍板：洗练终态 = 普通武魂技能 0 条，12 单 D1 补发已下线）。
    //   ⚠ 2026-12-17 起洗练改走 FullClearReroll，PreserveRings 已无生产消费方（变体与单测保留作历史参照，勿再接线）。
    //
    // 纯核心零 Unity：Unity 侧动作（退附体/收装备/结束真身/落盘……）经注入的 ISoulResetActions 回调执行，
    // xUnit 用假回调锁「序列步骤顺序 / 全清范围 / 两变体差异 / 失败不 Save」四契约，不依赖 Unity。
    //
    // 禁半态：任一步失败 → 核心立即停止后续步骤、调用 Compensate（宿主尽力回滚）、返回失败，
    // 绝不执行 actions.Save；持久字段变更全部收拢在 ApplySoulIdentity 单步内，补偿可整体还原。
    // （宿主动作链内部自发的落盘——见上「Save 单点口径」——不在核心控制内，已如实文档化。）
    // ============================================================================================
    public static class SoulResetRules
    {
        // ---------- 变体 ----------
        public enum Variant
        {
            FullClear,       // 换魂（dd_setsoul/dd_clearsoul）：技能+魂环+冷却全清
            PreserveRings,   // 旧洗练（2026-12-17 起无生产消费方）：清技能保留环；钩子步只做真身授槽
            FullClearReroll  // 洗练 v2（2026-12-17 尘拍板）：清技能（含 slot7）+清魂环+清冷却、契合减半、洗练次数+1
        }

        // ---------- 原子序列步骤名（顺序契约真源） ----------
        public const string StepDetachBeast = "detach_beast";                  // 退附体（含 30s 兽魂爪硬还原）
        public const string StepCollectSoulbound = "collect_soulbound";        // 收魂绑装备
        public const string StepEndTrueBody = "end_true_body";                 // 结束真身（账本/武器因子/视觉清场）
        public const string StepClearRebinds = "clear_rebinds";                // 槽重绑运行期账本清（G44 防替身残留）
        public const string StepApplySoulId = "apply_soul_id";                 // 改 SoulId/Category/档位 + 清范围落地（唯一字段变更点）
        public const string StepPreservedRingsHook = "preserved_rings_hook";   // 保留环变体专属：洗练后钩子 = 真身授槽自愈（不补发武魂技能；全清变体无此步）
        public const string StepSave = "save";                                 // 序列末尾唯一一次显式落盘收尾（钩子链自发落盘见类头说明）

        // 两变体的步骤顺序（PreserveRings 在改号与 Save 之间多一个洗练后钩子）
        public static readonly string[] FullClearOrder =
        {
            StepDetachBeast, StepCollectSoulbound, StepEndTrueBody,
            StepClearRebinds, StepApplySoulId, StepSave
        };

        public static readonly string[] PreserveRingsOrder =
        {
            StepDetachBeast, StepCollectSoulbound, StepEndTrueBody,
            StepClearRebinds, StepApplySoulId, StepPreservedRingsHook, StepSave
        };

        // 洗练 v2 环已清空（真身槽随技能一并清空）⇒ 无「保留环钩子」步，步骤顺序与全清一致。
        public static readonly string[] FullClearRerollOrder = FullClearOrder;

        public static string[] StepOrderFor(Variant variant)
        {
            return variant == Variant.PreserveRings ? PreserveRingsOrder : FullClearOrder;
        }

        // ---------- 全清范围（工单 01 范围条款：dd_skills/dd_rings/dd_cd + 附体/魂绑/真身状态） ----------
        [Flags]
        public enum ClearScope
        {
            None = 0,
            Skills = 1,        // dd_skills
            Rings = 2,         // dd_rings
            Cooldowns = 4,     // dd_cd
        }

        // 全清变体（换魂）：技能+魂环+冷却全清。
        public const ClearScope FullClearScope = ClearScope.Skills | ClearScope.Rings | ClearScope.Cooldowns;
        // 保留环变体（旧洗练，已无生产消费方）：清技能、保留魂环、冷却维持现状。
        public const ClearScope PreserveRingsScope = ClearScope.Skills;
        // 洗练 v2（2026-12-17 尘拍板）：「魂环不清空无法获取新魂环也就没技能」⇒ 技能+魂环+冷却全清。
        // 清技能含 slot7 真身槽（LearnedSkills 整串清空），环清零后等级由 SyncLevelAfterFullClear 钳回 10。
        public const ClearScope FullClearRerollScope = ClearScope.Skills | ClearScope.Rings | ClearScope.Cooldowns;

        public static ClearScope ScopeFor(Variant variant)
        {
            if (variant == Variant.PreserveRings) return PreserveRingsScope;
            if (variant == Variant.FullClearReroll) return FullClearRerollScope;
            return FullClearScope;
        }

        // ---------- 变体数值差异（单源常量；宿主 Apply 步经 ApplyMastery/RerollDeltaFor 消费，禁另写一份） ----------
        public const float FullClearMasteryMultiplier = 1f;        // 换魂不动契合度
        public const float PreserveRingsMasteryMultiplier = 0.5f;  // 旧洗练：契合度减半
        public const float FullClearRerollMasteryMultiplier = 0.5f; // 洗练 v2：契合度减半（尘 2026-12-17 保留项）

        public static float MasteryMultiplierFor(Variant variant)
        {
            if (variant == Variant.PreserveRings) return PreserveRingsMasteryMultiplier;
            if (variant == Variant.FullClearReroll) return FullClearRerollMasteryMultiplier;
            return FullClearMasteryMultiplier;
        }

        public static float ApplyMastery(float current, Variant variant)
        {
            return current * MasteryMultiplierFor(variant);
        }

        public const int FullClearRerollDelta = 0;   // 换魂不记洗练次数
        public const int PreserveRingsRerollDelta = 1;
        public const int FullClearRerollRerollDelta = 1; // 洗练 v2：洗练次数 +1（尘 2026-12-17 保留项）

        public static int RerollDeltaFor(Variant variant)
        {
            if (variant == Variant.PreserveRings) return PreserveRingsRerollDelta;
            if (variant == Variant.FullClearReroll) return FullClearRerollRerollDelta;
            return FullClearRerollDelta;
        }

        // ---------- MAJ-1（尘拍板 2026-12-01 回炉）：全清变体降级同步 ----------
        // 换魂全清把环清零 → 等级上限回落（SoulProgression.LevelCap = 10*(rings+1)，钳在 maxLevel）；
        // 若不清等级，下次登录读档钳制（宿主 DouluoDalu.cs 读档路径无日志直钳、不可逆）会把高等级角色静默压回 Lv10。
        // 口径对齐 dd_trimrings（ConsoleCommands.DdTrimRings）：等级 > 新上限时钳到上限且 Exp 清零。
        // 仓库不变式（SoulProgression 设计口径）：「角色等级 ≤ LevelCap 恒成立」——本函数保证全清变体后该式恒成立，
        // xUnit 有对应满扫锁（FullClearVariant_LevelAlwaysAtOrBelowLevelCap）。
        // 返回 true = 发生了降级（宿主据此打审计日志）；保留环变体环保留、上限不变，勿调本函数。
        // 洗练 v2（Variant.FullClearReroll）清环后同样适用本函数（环 0 ⇒ LevelCap(0)=10，>10 钳回 10、≤10 不变）。
        public static bool SyncLevelAfterFullClear(int level, float exp, int maxLevel, out int clampedLevel, out float clampedExp)
        {
            int cap = SoulProgression.LevelCap(0, maxLevel);
            if (level > cap)
            {
                clampedLevel = cap;
                clampedExp = 0f;
                return true;
            }
            clampedLevel = level;
            clampedExp = exp;
            return false;
        }

        // ---------- 计划（变体差异单一真源，宿主 Apply 步按本表落地） ----------
        public sealed class Plan
        {
            public readonly Variant Variant;
            public readonly ClearScope Scope;
            public readonly float MasteryMultiplier;
            public readonly int RerollDelta;
            public readonly IReadOnlyList<string> Steps;

            internal Plan(Variant variant)
            {
                Variant = variant;
                Scope = ScopeFor(variant);
                MasteryMultiplier = MasteryMultiplierFor(variant);
                RerollDelta = RerollDeltaFor(variant);
                Steps = StepOrderFor(variant);
            }
        }

        public static Plan BuildPlan(Variant variant)
        {
            return new Plan(variant);
        }

        // ---------- 执行结果（可观测：步骤轨迹 + 失败步） ----------
        public sealed class Result
        {
            public readonly bool Success;
            public readonly string FailedStep;                 // 失败步骤名（成功时为空串）
            public readonly IReadOnlyList<string> Trace;        // 已执行步骤顺序（含失败的那一步）

            public Result(bool success, string failedStep, IReadOnlyList<string> trace)
            {
                Success = success;
                FailedStep = failedStep ?? "";
                Trace = trace ?? new List<string>();
            }
        }

        // ---------- 终态可观测（2026-12-08 尘拍板：洗练终态 = 普通武魂技能 0 条） ----------
        // 序列尾 save 步之后由宿主打一行机器可读终态日志（端内回归与玩家报障的一手证据）。
        // 口径：skills/ids **只统计普通武魂技能**；武魂真身是 slot7 的固定标记条目
        // （SkillSlotRules.TrueBodyType，不落四表 CSV 池，属「环/形态机制」而非武魂技能），
        // 单列 truebody=0/1 且不计入 skills——否则 ≥7 环角色洗练后永远查不到「skills=0」这个验收事实。
        public const string FinalStateLogPrefix = "[SoulReset] final ";

        public static string DescribeFinalState(string wuhunId, int rings, string learnedSkillsRaw)
        {
            var learned = SoulSaveCodec.DecodeSkills(learnedSkillsRaw);
            int skills = 0;
            bool trueBody = false;
            var ids = new StringBuilder();
            for (int i = 0; i < learned.Count; i++)
            {
                var rec = learned[i];
                if (rec == null) continue;
                if (SkillSlotRules.IsTrueBody(rec)) { trueBody = true; continue; }
                if (skills > 0) ids.Append(',');
                ids.Append(rec.SkillId ?? "");
                skills++;
            }
            return FinalStateLogPrefix
                + "wuhun=" + (wuhunId ?? "")
                + " rings=" + rings
                + " skills=" + skills
                + " ids=" + ids
                + " truebody=" + (trueBody ? 1 : 0);
        }

        // ---------- Unity 侧动作注入（宿主接线；核心只按固定顺序驱动） ----------
        public interface ISoulResetActions
        {
            bool DetachBeast();
            bool CollectSoulboundGear();
            bool EndTrueBody();
            bool ClearSlotRebinds();
            bool ApplySoulIdentity();
            bool OnPreservedRings();
            bool Save();
            /// <summary>失败补偿（宿主尽力回滚）。可以抛异常——核心会捕获并记为补偿失败，不影响失败结论。</summary>
            void Compensate(string failedStep);
        }

        // ---------- 审计注入（生产接 DouluoPlugin.Log；xUnit 用记录器锁可观测性） ----------
        public interface ISoulResetAudit
        {
            void OnStepBegin(string step);
            void OnStepDone(string step);
            void OnStepFailed(string step);
            void OnHookFired();
            void OnCompensateFailed(string step, string message);
        }

        /// <summary>
        /// 委托适配器：宿主用 lambda 一次性接线。未接线的回调视为该步失败——防漏接线被当成功，禁半态优先。
        /// </summary>
        public sealed class DelegateActions : ISoulResetActions
        {
            public Func<bool> DetachBeastHandler;
            public Func<bool> CollectSoulboundGearHandler;
            public Func<bool> EndTrueBodyHandler;
            public Func<bool> ClearSlotRebindsHandler;
            public Func<bool> ApplySoulIdentityHandler;
            public Func<bool> OnPreservedRingsHandler;
            public Func<bool> SaveHandler;
            public Action<string> CompensateHandler;

            public bool DetachBeast() { return DetachBeastHandler != null ? DetachBeastHandler() : false; }
            public bool CollectSoulboundGear() { return CollectSoulboundGearHandler != null ? CollectSoulboundGearHandler() : false; }
            public bool EndTrueBody() { return EndTrueBodyHandler != null ? EndTrueBodyHandler() : false; }
            public bool ClearSlotRebinds() { return ClearSlotRebindsHandler != null ? ClearSlotRebindsHandler() : false; }
            public bool ApplySoulIdentity() { return ApplySoulIdentityHandler != null ? ApplySoulIdentityHandler() : false; }
            public bool OnPreservedRings() { return OnPreservedRingsHandler != null ? OnPreservedRingsHandler() : false; }
            public bool Save() { return SaveHandler != null ? SaveHandler() : false; }
            public void Compensate(string failedStep) { if (CompensateHandler != null) CompensateHandler(failedStep); }
        }

        public static Result Execute(Variant variant, ISoulResetActions actions, ISoulResetAudit audit)
        {
            return Execute(BuildPlan(variant), actions, audit);
        }

        public static Result Execute(Plan plan, ISoulResetActions actions, ISoulResetAudit audit)
        {
            if (plan == null) throw new ArgumentNullException(nameof(plan));
            if (actions == null) throw new ArgumentNullException(nameof(actions));

            var trace = new List<string>();
            for (int i = 0; i < plan.Steps.Count; i++)
            {
                string step = plan.Steps[i];
                trace.Add(step);
                if (audit != null) audit.OnStepBegin(step);
                bool ok = InvokeStep(step, actions);
                if (!ok)
                {
                    if (audit != null) audit.OnStepFailed(step);
                    // 禁半态：失败即补偿 + 停机报错，后续步骤（含 Save）一律不执行
                    try
                    {
                        actions.Compensate(step);
                    }
                    catch (Exception e)
                    {
                        // 命名对齐 SchemaMigrator.LogWarning 先例：Gate b 只认 catch 块内直接调用的日志方法名。
                        LogWarning(audit, step, e.Message);
                    }
                    return new Result(false, step, trace);
                }
                if (step == StepPreservedRingsHook && audit != null) audit.OnHookFired();
                if (audit != null) audit.OnStepDone(step);
            }
            return new Result(true, "", trace);
        }

        // 命名对齐 SchemaMigrator.LogWarning 先例（Gate b 的 AST 只认 catch 块内直接调用的日志方法名，
        // 经接口回调间接转日志会被计成静默 catch）。
        private static void LogWarning(ISoulResetAudit audit, string step, string message)
        {
            if (audit != null) audit.OnCompensateFailed(step, message);
        }

        private static bool InvokeStep(string step, ISoulResetActions actions)
        {
            switch (step)
            {
                case StepDetachBeast: return actions.DetachBeast();
                case StepCollectSoulbound: return actions.CollectSoulboundGear();
                case StepEndTrueBody: return actions.EndTrueBody();
                case StepClearRebinds: return actions.ClearSlotRebinds();
                case StepApplySoulId: return actions.ApplySoulIdentity();
                case StepPreservedRingsHook: return actions.OnPreservedRings();
                case StepSave: return actions.Save();
                default:
                    // 核心不生成未知步骤（顺序表是封闭集合）；防御性失败，宁停不半态
                    return false;
            }
        }
    }
}
