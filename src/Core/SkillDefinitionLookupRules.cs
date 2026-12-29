using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // 全面工坊化 · 波 0 · S2：**统一定义回查**的纯规则层（规格 full-forge-wave0-spec.md §4.3 / 用例 D1–D4）。
    //
    // 为什么需要回查面（B1 实锤）：内置定义入池后会进 `s_customSkillIds` 且带 `def_hash` ⇒ `LooksCustom` 为真，
    // 但下游有 6 个消费点**按 id 重新回查用户库**（施放额度闸 `SkillSystem.cs:2744`、远端演出
    // `CoopSyncManager.cs:1185`、队友标签 `TeammateStateLabelView.cs:277`、GM 探针 `ConsoleCommands.cs` 三处、
    // `SkillSlotRebindRuntime.cs:135`）。只查用户库 ⇒ 内置技在这些面上「定义不存在」：额度闸 fail-open 绕预算、
    // 朋友看不到特效、标签恒「未知魂技」。所以回查必须**单源**：用户库 → 内置库 → null。
    //
    // 本类只放**纯规则**（无 Unity / BepInEx / 无静态状态），宿主包装在 `src/SkillDefinitionLookup.cs`。
    // 三条硬边界：
    //   ① 用户胜单源 = <see cref="Prefer(SkillDefV3, SkillDefV3)"/>：**只有这一处**写优先级。
    //      宿主包装的 `Find` / `FindByNormalizedSkillId` / `FindWithSource` 全部转调它，禁各自写 `??` 链
    //      （两处判据一旦分叉，就会出现「按 id 查是内置、按归一化查是用户」这种鬼故事）。
    //   ② 归一化匹配单源 = `ProbeFormatRules.IndexOfSkillIdNormalized`（控制递减账本写入侧同一函数）。
    //      本类只做「查下标 → 取元素」，**禁第二份 Trim/ToLowerInvariant 实现**（用例 D4 同时行为断言与源码断言）。
    //   ③ 不拷贝：两库的 `Find` / `LoadAll` 已发深拷贝，本类返回入参列表里的引用（回查是热路径，多一层
    //      JSON 克隆就是每施放一次多一遍 122 条往返）。调用方不得改写返回值——这与两库 `Find` 的既有契约一致。
    // ============================================================================================

    /// <summary>
    /// 统一定义回查的纯规则：用户胜优先级（<see cref="Prefer(SkillDefV3, SkillDefV3)"/>）+ 列表级精确/归一化查表。
    /// 数据源与包装见 <c>SkillDefinitionLookup</c>（宿主）；本类不接触任何静态缓存或文件。
    /// </summary>
    public static class SkillDefinitionLookupRules
    {
        /// <summary>
        /// 用户胜单源（规格分叉 D2）：用户库命中即用户定义，否则回落内置库；两边都没有 ⇒ null。
        /// 参数名即语义（<paramref name="user"/> 在前不是笔误）：调用方必须按「用户, 内置」传，交换参数会让
        /// 内置静默压过用户作品——这正是 `SkillBaselineMerge` 要避免的「内置胜」陷阱，故不提供无标注的重载。
        /// </summary>
        public static SkillDefV3 Prefer(SkillDefV3 user, SkillDefV3 builtin)
        {
            bool ignoredFromBuiltin;
            return Prefer(user, builtin, out ignoredFromBuiltin);
        }

        /// <summary>
        /// 同上，并给出**来源**（GM 展示用：`dd_skilldef` 要标注这条定义是内置还是用户库的）。
        /// 两边都 null 时 <paramref name="fromBuiltin"/> = false（「无来源」不该被标成内置）。
        /// </summary>
        public static SkillDefV3 Prefer(SkillDefV3 user, SkillDefV3 builtin, out bool fromBuiltin)
        {
            if (user != null)
            {
                fromBuiltin = false;
                return user;
            }
            fromBuiltin = builtin != null;
            return builtin;
        }

        /// <summary>
        /// 在定义列表里按 `skill_id` **精确**（Ordinal）查第一条，未命中返回 null。
        /// 口径与 `SkillForgeLibraryStore.Find`（用户侧既有实现，本片不重写）逐字一致：区分大小写、不去空白。
        /// 内置侧没有自己的 Find（S1b 只发了 `LoadAll`），所以这里是**列表级**而不是库级——宿主把
        /// `SkillBaselineLibrary.LoadAll()` 的深拷贝结果传进来即可（规格 §4.3 的「Core 助手在内置列表上查」）。
        /// </summary>
        public static SkillDefV3 Find(IReadOnlyList<SkillDefV3> defs, string skillId)
        {
            if (defs == null) return null;
            for (int i = 0; i < defs.Count; i++)
            {
                SkillDefV3 def = defs[i];
                if (def == null) continue;
                if (string.Equals(def.SkillId, skillId, StringComparison.Ordinal)) return def;
            }
            return null;
        }

        /// <summary>
        /// 在定义列表里按**归一化技能 id** 查（大小写/首尾空白不敏感），未命中返回 null。
        /// 匹配判据 100% 委派 <see cref="ProbeFormatRules.IndexOfSkillIdNormalized"/>（与控制递减账本写入侧
        /// 同一函数）；本类只负责「取下标 → 取元素」，**绝不另写一份归一化**（否则两套等价关系必然漂移）。
        /// 形参类型是 `IList`（而非 `IReadOnlyList`）是刻意的：上游单源函数收 `IList`，为省一次适配层而放宽
        /// 形参比复制一份判据更安全；两库发出的都是 `List&lt;SkillDefV3&gt;`，调用点零成本。
        /// </summary>
        public static SkillDefV3 FindByNormalized(IList<SkillDefV3> defs, string skillId)
        {
            if (defs == null) return null;
            int at = ProbeFormatRules.IndexOfSkillIdNormalized(defs, skillId);
            if (at < 0 || at >= defs.Count) return null;
            return defs[at];
        }
    }
}
