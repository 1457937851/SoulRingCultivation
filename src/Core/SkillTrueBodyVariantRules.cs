using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // G41 层 2（12 单 d 片）：真身态技能变体——纯核心层（零 Unity / BepInEx），可 xUnit 直测。
    // 分层（g44-g41-layer-schema.md §2.1/§2.3）：本层 = 层 2，插在 G44 层 1（槽 → 定义身份重绑）之后；
    // 查询键 = 最终身份 plan 的 SkillId ⇒ 「G44 先换身份、G41 再按新身份查变体」是管线顺序的自然结果。
    //
    // 真身态口径（schema §1.4 双口径）：本层用「真身态口径」now < trueBodyUntil（唯一真源，
    // src/Core/PassiveEngine.cs:363-364，器/辅助武魂同样成立）；刻意**不用** TrueBodyInput.IsActive——
    // 那是第 0 层输入接管口径（= 真身窗口 ∧ 有怪物技映射，器/辅助恒 false，src/TrueBodyInput.cs:36-42）。
    // 两口径不得合并；13 单的 CoopSyncManager.cs:815 口径修正不归本单。
    //
    // 状态隔离（schema §4.1）：本层零状态——每次施放现查真身窗口（宿主用 Time.time），
    // 不缓存、不新增计时器、不读写真身字段以外的状态；与 G44 的 15s 账本零共享字段。
    // ============================================================================================

    /// <summary>
    /// 真身态窗口的纯判定（时间显式传参）。与宿主 <c>SkillTrueBodyState.IsActive</c> 同式
    /// （soul != null && Time.time &lt; soul.TrueBodyUntil），此处抽纯是为了组合矩阵真身格可直测。
    /// </summary>
    public static class SkillTrueBodyVariantRules
    {
        /// <summary>真身态口径：只看窗口（schema §1.4 第一行）。</summary>
        public static bool IsWindowActive(float now, float trueBodyUntil)
        {
            return now < trueBodyUntil;
        }
    }

    /// <summary>
    /// G41 真身态变体旁表（加载期全量重建 + 施放期一次字典查询，与 12b1 的
    /// SkillPrimitiveRunner.RegisterAdditionalPlans 同源同批，schema §2.4/§6 S6）。
    /// 表内容：主定义 skillId → 变体执行计划（由 <see cref="SkillDefV3Migrator.BuildTrueBodyVariant"/>
    /// 合成变体定义后走既有 <see cref="SkillDefV3Migrator.TryCompile"/> 编译，不新造执行器）。
    /// 变体 plan 的 VfxPreset 在编译后挂到计划上（def.VfxPreset 不进 17 列降型，schema §6 S8）。
    /// </summary>
    public static class SkillTrueBodyVariantRegistry
    {
        private static readonly Dictionary<string, SkillPrimitivePlan> s_variants =
            new Dictionary<string, SkillPrimitivePlan>(StringComparer.Ordinal);

        /// <summary>已注册变体条数（审计/测试）。</summary>
        public static int Count { get { return s_variants.Count; } }

        /// <summary>全清（定义库清空 / 重载失败回落路径用）。</summary>
        public static void Clear()
        {
            s_variants.Clear();
        }

        /// <summary>按主定义 skillId 查变体计划（无变体 → false = 照常执行主计划）。</summary>
        public static bool TryGet(string skillId, out SkillPrimitivePlan variantPlan)
        {
            variantPlan = null;
            if (string.IsNullOrEmpty(skillId)) return false;
            return s_variants.TryGetValue(skillId, out variantPlan);
        }

        /// <summary>
        /// 施放期最终计划选择（插点 B 的唯一决策，schema §2.3）：非真身态 → 恒主计划；
        /// 真身态且主计划有变体 → 变体计划；无变体 → 主计划照常执行（格 6/组合语义）。
        /// bool 版为唯一语义核（宿主插点传 <see cref="SkillTrueBodyState.IsActive"/>，13 单同函数）；
        /// 键 = mainPlan.SkillId ⇒ 替身身份（G44 已换）拿到的 plan 就是 B 的主计划，此处查的就是 B 的变体（格 8）。
        /// </summary>
        public static SkillPrimitivePlan Select(SkillPrimitivePlan mainPlan, bool trueBodyActive)
        {
            if (mainPlan == null) return null;
            if (!trueBodyActive) return mainPlan;
            SkillPrimitivePlan variant;
            if (!TryGet(mainPlan.SkillId, out variant) || variant == null) return mainPlan;
            return variant;
        }

        /// <summary>
        /// 时间显式传参重载（组合矩阵真身格 xUnit 直测用）：先算窗口再走 bool 语义核，
        /// 单一语义源——宿主绝不直接用本重载（防与 <see cref="SkillTrueBodyState.IsActive"/> 口径分叉）。
        /// </summary>
        public static SkillPrimitivePlan Select(SkillPrimitivePlan mainPlan, float now, float trueBodyUntil)
        {
            return Select(mainPlan, SkillTrueBodyVariantRules.IsWindowActive(now, trueBodyUntil));
        }

        /// <summary>
        /// 加载期全量重建（schema §2.4）：每次先清旁表再装（定义库删掉的技不能靠旧变体继续生效，R5）。
        /// 逐条：变体缺省（null）/ 未启用 → 跳过；合成失败或编译失败 → 中文诊断（含 skill_id，不静默，R6）。
        /// P2-3：<paramref name="acceptedSkillIds"/> = 抽签池接受面的 id 集合（宿主由 built.Plans 的 SkillId
        /// 重建，Build 8 道门之后）——旁表只装池接受的 id，enabled=false/manual/lint 红等被拒定义不得劫持旁表；
        /// 同批重复 id 与池同口径「保留第一份」（defs 顺序首见），后续份的变体忽略并诊断。
        /// 参数为 null 时不过滤（xUnit 直测旁表语义）。返回注册条数。
        /// </summary>
        public static int Register(IEnumerable<SkillDefV3> defs, ICollection<string> diagnostics, ICollection<string> acceptedSkillIds = null)
        {
            s_variants.Clear();
            if (defs == null) return 0;
            int applied = 0;
            var processed = new HashSet<string>(StringComparer.Ordinal);
            foreach (SkillDefV3 def in defs)
            {
                if (def == null || string.IsNullOrEmpty(def.SkillId)) continue;
                if (acceptedSkillIds != null && !acceptedSkillIds.Contains(def.SkillId)) continue;
                if (!processed.Add(def.SkillId))
                {
                    // 同批重复 id：抽签池 Build 只收第一份，旁表同口径——后续份的变体一律忽略（防主窗口放第一份、真身窗口放第二份）
                    if (def.TrueBodyVariant != null && def.TrueBodyVariant.Enabled)
                    {
                        AddDiagnostic(diagnostics, def.SkillId, "同批重复定义，其真身态变体被忽略（抽签池只收第一份，旁表同口径）");
                    }
                    continue;
                }
                SkillDefTrueBodyVariantV3 t = def.TrueBodyVariant;
                if (t == null || !t.Enabled) continue;

                string error;
                SkillDefV3 variantDef;
                if (!SkillDefV3Migrator.BuildTrueBodyVariant(def, out variantDef, out error))
                {
                    AddDiagnostic(diagnostics, def.SkillId, "真身态变体合成失败：" + error);
                    continue;
                }

                SkillPrimitivePlan plan;
                if (!SkillDefV3Migrator.TryCompile(variantDef, out plan, out error))
                {
                    AddDiagnostic(diagnostics, def.SkillId, "真身态变体计划编译失败：" + error);
                    continue;
                }

                // 本地 vfx 透传（schema §6 S8）：P2-1 取变体【自身】声明——变体未给 vfx ⇒ ""（不覆盖 = 旧行为，
                // 本地回落 row/infer）。不能用合成后的 variantDef.VfxPreset：合成时变体空会承接主定义（SkillDefV3Migrator
                // 浅拷贝口径），会把主定义 VfxPreset 漏进真身窗口本地演出（主定义 VfxPreset 本来不进本地链，schema §1.5）。
                plan.VfxPreset = t.VfxPreset ?? "";

                s_variants[def.SkillId] = plan;
                applied++;
            }
            return applied;
        }

        private static void AddDiagnostic(ICollection<string> diagnostics, string skillId, string message)
        {
            if (diagnostics == null) return;
            diagnostics.Add("[TrueBodyVariant] " + skillId + "：" + message);
        }
    }
}
