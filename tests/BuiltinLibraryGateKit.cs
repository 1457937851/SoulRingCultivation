using System;
using System.Collections.Generic;
using System.Text;
using DouluoDalu;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 随包内置库的**打包期门共用工装**（2026-12-07 门禁增强片新增）。
    ///
    /// <para><b>它只做一件事</b>：按运行时同一条编译链 <see cref="SkillDefV3Migrator.TryCompile"/> 把库里
    /// **可施放**的定义逐条编译一遍，把失败收集成清单。判据本身不复写——值域、必需键、词表、形态拒收
    /// 全在 `TryCompile` 里，本工装只负责「遍历 + 归集」。</para>
    ///
    /// <para><b>为什么抽出来（而不是各处自己写循环）</b>：C 波数据批报告 §8.2 缺口 1 记录，「整库逐条编译」
    /// 此前是三处测试里的**隐式兜底**（`HookDurationRulesTests` 的整库编译 + BoneWall 快照 + 能力位快照），
    /// 名字与职责不符。本片把它升为 F5 正式门后，F5 与那条既有用例**必须调用同一段代码**：
    /// 两份循环一旦对「编译域」取值不同（例如一条把被动也算进去），门禁就会互相打脸。</para>
    ///
    /// <para><b>编译域口径 = `Kind == Active`</b>：被动定义**没有施放面**（`TryCompile` 走 `ToActiveRowV2`，
    /// 被动必然失败——实测 515 条里 9 条 W22 被动全部以「payloads 不能为空」失败）⇒ 被动不进编译域
    /// 不是漏测，是域的定义本身。被动的内容面由 F2/F3/F4 与 `PassiveDefSchemaTests` 负责。</para>
    /// </summary>
    internal static class BuiltinLibraryGateKit
    {
        /// <summary>整库编译结果（只读快照）。</summary>
        internal sealed class CompileAllResult
        {
            /// <summary>传入的定义总数（含被动与空项）。</summary>
            public int Total;
            /// <summary>编译域大小（`Kind != Passive` 且非空）。</summary>
            public int Castable;
            /// <summary>被动条数（编译域之外，仅用于对账）。</summary>
            public int Passive;
            /// <summary>编译成功条数。</summary>
            public int Compiled;
            /// <summary>失败清单（"skill_id :: 错误文本"），顺序与库内顺序一致。</summary>
            public readonly List<string> Failures = new List<string>();

            /// <summary>全绿 = 无失败且成功数等于编译域大小（两个条件缺一不可，防「少遍历几条」的假绿）。</summary>
            public bool Ok { get { return Failures.Count == 0 && Compiled == Castable; } }

            /// <summary>失败清单的可读文本（最多列 <paramref name="max"/> 条，尾部补总数）。</summary>
            public string FailureText(int max = 5)
            {
                if (Failures.Count == 0) return "（无失败）";
                var sb = new StringBuilder();
                int shown = Math.Min(max, Failures.Count);
                for (int i = 0; i < shown; i++)
                {
                    if (sb.Length > 0) sb.Append("；");
                    sb.Append(Failures[i]);
                }
                if (Failures.Count > shown) sb.Append("；…共 ").Append(Failures.Count).Append(" 条失败");
                return sb.ToString();
            }
        }

        /// <summary>
        /// 逐条编译全部可施放定义（判据 = <see cref="SkillDefV3Migrator.TryCompile"/>，单源，禁另写一份校验）。
        /// </summary>
        internal static CompileAllResult CompileAllCastable(IReadOnlyList<SkillDefV3> defs)
        {
            var result = new CompileAllResult();
            if (defs == null) return result;
            result.Total = defs.Count;
            for (int i = 0; i < defs.Count; i++)
            {
                SkillDefV3 def = defs[i];
                if (def == null) continue;
                if (def.Kind == SkillDefKind.Passive) { result.Passive++; continue; }
                result.Castable++;

                SkillPrimitivePlan plan;
                string error;
                if (SkillDefV3Migrator.TryCompile(def, out plan, out error))
                {
                    result.Compiled++;
                    continue;
                }
                result.Failures.Add((def.SkillId ?? "<空 id>") + " :: " + (error ?? "(无错误文本)"));
            }
            return result;
        }
    }
}
