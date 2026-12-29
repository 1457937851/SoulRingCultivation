using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // 全面工坊化 · 波 0 · S2：内置基库 + 用户库的**合并层**（纯核心，可离线 xUnit 逐条断言）。
    //
    // 合并语义（规格 full-forge-wave0-spec.md §3.3 / §4.1 / 分叉 D2）：
    //   第 1 层 内置基库（只读，随包）      —— 文件声明顺序入表；
    //   第 2 层 用户库（可写，服务器快照已过滤） —— **同名 skill_id 用户胜**，在**原位替换**（保持第 1 层的位置）；
    //   其余用户条目按用户库顺序追加在尾部。
    //
    // 为什么必须在合并层做而不是交给 `SkillCatalog.Build` 的 seenIds：后者是 **first-wins**
    // （`src/Core/SkillCatalog.cs:1344-1348`，内置在前 ⇒ 内置胜），而且会把每一条「与内置同名的用户定义」
    // 当成重复 id 刷诊断（把「作者有意覆盖」误报成坏件）。规格 §3.3 把这条写成硬约束：用户胜是**合并层**的事，
    // Build 的重复门只负责「合并后仍重复」这种真脏数据（例如用户库自己写了两份同名）。
    //
    // 与相邻两层的分工（不许越界）：
    //   · 本类**不做来源判定、不做 lint、不做 enabled 过滤、不做快照过滤**——前者是 Build 的门（规格 §3.4
    //     「Enabled=false 仍进合并结果，跳过是 Build 的事」，用例 B6 锁这个语义分层）；
    //     快照过滤只作用于用户库，且必须在**调用本类之前**（规格 §4.1；挪到之后会在联机时把内置整批抹掉，
    //     因为服务器注册表快照只含用户投稿 id，恒不含内置 id）。
    //   · 本类**不做归一化匹配**：同名判定是 Ordinal 精确 id（与 Build 的 seenIds 同一口径）。归一化只属于
    //     回查面（`SkillDefinitionLookupRules.FindByNormalized` 委派 `ProbeFormatRules`），两处混用会让
    //     「W01_A01a 与 w01_a01A」这类大小写/后缀差异在入池阶段产生第二套等价关系。
    //   · 入参数组已由 `SkillBaselineLibrary.LoadAll()` / `SkillForgeLibraryStore.LoadAll()` 深拷贝发出，
    //     本类只重排引用、**不再克隆**（合并是每次加载必跑的热路径；多一层克隆就是多一遍 122 条 JSON 往返）。
    // ============================================================================================

    /// <summary>
    /// 内置基库（只读）+ 用户库（可写）的合并层：内置在前、用户同名**原位替换**（用户胜）、其余追加。
    /// 纯函数：不读盘、不写盘、不打日志、无静态状态；顺序与条数可被 xUnit 逐位断言
    /// （用例 B1–B6 合并本体 / B7 共享展开 / B8 顺序铁律）。
    /// </summary>
    public static class SkillBaselineMerge
    {
        /// <summary>
        /// 合并两层定义。
        /// <para>· <paramref name="builtin"/> 为 null ⇒ 视作空库（空占位 `{"skills":[],"version":1}` 的实际形态）；</para>
        /// <para>· <paramref name="user"/> 为 null ⇒ 原样返回内置层（防御性：正常路径恒传列表）；</para>
        /// <para>· 同名判定 = <c>skill_id</c> 的 <see cref="StringComparison.Ordinal"/> 精确相等（与 Build 的 seenIds 同口径）；</para>
        /// <para>· <paramref name="overridden"/> 统计**被用户覆盖掉的内置条数**（= 日志告警口径，规格 §3.4「留痕」）。</para>
        /// 返回**新列表**（不别名任一侧输入）；元素引用原样搬运（两侧入库前已是深拷贝）。
        /// </summary>
        public static List<SkillDefV3> Merge(
            IReadOnlyList<SkillDefV3> builtin,
            IReadOnlyList<SkillDefV3> user,
            out int overridden)
        {
            overridden = 0;

            int capacity = (builtin == null ? 0 : builtin.Count) + (user == null ? 0 : user.Count);
            var merged = new List<SkillDefV3>(capacity);

            // 第 1 层：内置基库原样入表（保持文件声明顺序 = 迁移单的书写顺序，玩家侧表现可预期）。
            // 同 id 只登记**首个**下标：内置库自带重复 id 属资产事故，交给 Build 的 seenIds 报重复（本类不吞）。
            Dictionary<string, int> builtinIndexById = null;
            if (builtin != null)
            {
                for (int i = 0; i < builtin.Count; i++)
                {
                    SkillDefV3 def = builtin[i];
                    merged.Add(def);
                    if (def == null) continue;
                    string id = def.SkillId ?? "";
                    if (id.Length == 0) continue;   // 空 id 不参与同名判定（Build 侧拒收，本层不判）
                    if (builtinIndexById == null)
                        builtinIndexById = new Dictionary<string, int>(StringComparer.Ordinal);
                    if (!builtinIndexById.ContainsKey(id)) builtinIndexById[id] = merged.Count - 1;
                }
            }

            if (user == null) return merged;

            // 第 2 层：用户库 —— 与内置同名 ⇒ **原位替换**（位置不变 ⇒ B3「保序」）；否则追加到尾部。
            for (int i = 0; i < user.Count; i++)
            {
                SkillDefV3 def = user[i];
                string id = def == null ? "" : (def.SkillId ?? "");
                int at;
                if (id.Length > 0 && builtinIndexById != null && builtinIndexById.TryGetValue(id, out at))
                {
                    merged[at] = def;
                    overridden++;
                    // 覆盖成功后摘掉登记：用户库自己写了两份同名时，第二份按「新增」追加，
                    // 由 Build 的 seenIds 判重复（保留首份 = 用户的有效覆盖）；本类不在这里静默吞掉第二份。
                    builtinIndexById.Remove(id);
                    continue;
                }
                merged.Add(def);
            }
            return merged;
        }
    }
}
