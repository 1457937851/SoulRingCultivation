using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // 全面工坊化 · 波 0 · S2：**统一定义回查**的宿主包装（规格 full-forge-wave0-spec.md §4.3 / 锁 L7）。
    //
    // 单源叫法（S4 起所有按 id 取定义的消费点都改走这里）：
    //   `Find(id)`                  —— 精确查（Ordinal），用户库 → 内置库 → null；
    //   `FindByNormalizedSkillId(id)` —— 归一化查（委派 `ProbeFormatRules`），用户库 → 内置库 → null；
    //   `FindWithSource(id, out fromBuiltin)` —— 同上并给出「这条是谁的」（GM 探针展示用）。
    //
    // 分工不可合并：**优先级只在** `SkillDefinitionLookupRules.Prefer` 一处（纯规则，用例 D1–D3）；
    // 本类只负责「向哪个库要数据 + 用户侧沿用既有 Find 实现」这三行接线。若在这里写第二套
    // `user ?? builtin`，两处判据迟早分叉（例如本类写成 `builtin ?? user`，D 组用例全绿而运行期内置胜）。
    //
    // 三条硬边界：
    //   ① **不重写用户侧查找**：`SkillForgeLibraryStore.Find` / `FindByNormalizedSkillId` 逐字沿用（规格 §4.3）；
    //   ② **不给内置库开写入口**：只读 `SkillBaselineLibrary.LoadAll()`（深拷贝），本类零写盘、零 catch；
    //   ③ **禁含面不得引用本类型**（锁 L7 / 用例 G7）：注册表同步面（`SkillRegistrySyncRuntime` 六处 `LoadAll`）、
    //      模板 tab（`AdminPanel.cs:702`）、用户库写侧（`SkillForgeLibraryStore.Save/Delete`）必须只认用户库，
    //      否则内置定义会顺着投稿/回写链落进 config 或被当模板复制成影子副本（规格 §5.1 / §7.1）。
    //
    // 热路径开销（挂账 P7）：额度闸/远端演出每施放一次回查一次 ⇒ 内置侧走 `LoadAll()` 深拷贝（122 条 JSON 往返）。
    // 波 0 不做只读变体 `TryGetReadOnly`（避免「两套语义」），端内实测掉帧再加。
    // ============================================================================================

    /// <summary>
    /// 统一定义回查（用户库 → 内置库 → null）的**宿主**入口。纯规则见 <see cref="SkillDefinitionLookupRules"/>。
    /// 返回的 <see cref="SkillDefV3"/> 恒为深拷贝产物（两库 `Find` / `LoadAll` 各自克隆），调用方可安全读取。
    /// </summary>
    public static class SkillDefinitionLookup
    {
        /// <summary>
        /// 按 `skill_id` 精确查（Ordinal）。用户库命中即用户定义（作者覆盖内置时以用户为准，与合并层同一裁决），
        /// 否则回落内置基库，两边都没有返回 null。归 S4 接线的消费点：施放额度闸 / 远端演出 / 队友标签 / GM 探针。
        /// </summary>
        public static SkillDefV3 Find(string skillId)
        {
            return SkillDefinitionLookupRules.Prefer(
                SkillForgeLibraryStore.Find(skillId),
                FindBuiltin(skillId));
        }

        /// <summary>
        /// 按**归一化** `skill_id` 查（大小写/首尾空白不敏感）：用户侧沿用
        /// <see cref="SkillForgeLibraryStore.FindByNormalizedSkillId"/>（既有实现，本类不重写），
        /// 内置侧在 <see cref="SkillBaselineLibrary.LoadAll"/> 的深拷贝上走同一套归一化判据
        /// （<see cref="SkillDefinitionLookupRules.FindByNormalized"/>，内部委派 `ProbeFormatRules`）。
        /// 命中优先级仍由 <see cref="SkillDefinitionLookupRules.Prefer"/> 单点裁决。
        /// </summary>
        public static SkillDefV3 FindByNormalizedSkillId(string skillId)
        {
            return SkillDefinitionLookupRules.Prefer(
                SkillForgeLibraryStore.FindByNormalizedSkillId(skillId),
                SkillDefinitionLookupRules.FindByNormalized(SkillBaselineLibrary.LoadAll(), skillId));
        }

        /// <summary>
        /// 同 <see cref="Find"/>，并给出命中来源：<paramref name="fromBuiltin"/> = true 表示这条来自内置基库
        /// （GM 探针据此标注「内置/用户」，规格 §4.3 消费点表）。两边都没有时返回 null 且 false。
        /// 来源判定**不含第二套优先级**：仍走 <see cref="SkillDefinitionLookupRules.Prefer(SkillDefV3, SkillDefV3, out bool)"/>。
        /// </summary>
        public static SkillDefV3 FindWithSource(string skillId, out bool fromBuiltin)
        {
            return SkillDefinitionLookupRules.Prefer(
                SkillForgeLibraryStore.Find(skillId),
                FindBuiltin(skillId),
                out fromBuiltin);
        }

        /// <summary>
        /// 内置侧精确查：内置库没有自己的 `Find`（S1b 只发 `LoadAll` 深拷贝），故在列表上用 Core 规则查。
        /// 单独抽成私有方法是为了让上面三个入口的「用户 vs 内置」参数顺序在源码上**肉眼可查**（锁 L7 断言之）。
        /// </summary>
        private static SkillDefV3 FindBuiltin(string skillId)
        {
            return SkillDefinitionLookupRules.Find(SkillBaselineLibrary.LoadAll(), skillId);
        }

        /// <summary>
        /// **枚举面**（S4 新增，GM 探针 `dd_skilldef` 无参列表用）：逐条定义 + 来源标注。
        /// <para>顺序 = 用户库文件序在前、内置未被覆盖的追加在后。**不承诺入池顺序**（入池顺序的唯一实现是
        /// 合并层 `SkillBaselineMerge.Merge`，在 `LoadCustomDefinitions` 里）；本方法**刻意不调 `Merge`**：
        /// 为一份显示的先后再实现一遍「内置在前 + 用户原位替换」就是第二份合并实现，锁 L3 已明文禁止
        /// （`Merge(` 全 src 恰 1 处）。列表只需要「不漏不重 + 谁覆盖谁正确」，不需要池序。</para>
        /// <para>来源单源：同一 id 有用户定义时由 <see cref="SkillDefinitionLookupRules.Prefer"/> 判「用户胜」
        /// ⇒ 该条只出一次（用户那份）且 fromBuiltin=false；内置独有条才标 builtin。禁在这里自写
        /// `userIds.Contains(id) ? … : …`（那就是第二份优先级判据）。</para>
        /// <para>成本：两次 <c>LoadAll</c> 深拷贝（GM 手动命令，不在高频路径上）。</para>
        /// </summary>
        public static List<SkillDefinitionSource> ListWithSource()
        {
            List<SkillDefV3> user = SkillForgeLibraryStore.LoadAll();
            List<SkillDefV3> builtin = SkillBaselineLibrary.LoadAll();

            // 用户库按 id 建索引（同名只认首份：与 Build 的 seenIds first-wins 一致，第二份留给 Build 报重复）。
            var userById = new Dictionary<string, SkillDefV3>(StringComparer.Ordinal);
            var result = new List<SkillDefinitionSource>(
                (user == null ? 0 : user.Count) + (builtin == null ? 0 : builtin.Count));

            if (user != null)
            {
                for (int i = 0; i < user.Count; i++)
                {
                    SkillDefV3 def = user[i];
                    if (def != null && !string.IsNullOrEmpty(def.SkillId) && !userById.ContainsKey(def.SkillId))
                        userById[def.SkillId] = def;
                    result.Add(new SkillDefinitionSource(def, false));
                }
            }

            if (builtin != null)
            {
                for (int i = 0; i < builtin.Count; i++)
                {
                    SkillDefV3 def = builtin[i];
                    SkillDefV3 userDef = null;
                    if (def != null && !string.IsNullOrEmpty(def.SkillId)) userById.TryGetValue(def.SkillId, out userDef);
                    bool fromBuiltin;
                    SkillDefV3 picked = SkillDefinitionLookupRules.Prefer(userDef, def, out fromBuiltin);
                    // 被用户覆盖的内置条已在用户段出过（picked == userDef，fromBuiltin=false）⇒ 跳过，不重复列。
                    if (!fromBuiltin) continue;
                    result.Add(new SkillDefinitionSource(picked, fromBuiltin));
                }
            }

            return result;
        }
    }

    /// <summary>
    /// 一条带来源的定义（<see cref="SkillDefinitionLookup.ListWithSource"/> 的元素类型）。
    /// 只给 GM 探针展示用：`dd_skilldef` 无参列表逐行标 `src=user|builtin`，让 W4 验收时一眼能分辨
    /// 「这条是否随包内置」（规格 §4.3：GM 探针属含内置面，且要标注来源）。
    /// </summary>
    public sealed class SkillDefinitionSource
    {
        public readonly SkillDefV3 Def;
        public readonly bool FromBuiltin;

        public SkillDefinitionSource(SkillDefV3 def, bool fromBuiltin)
        {
            Def = def;
            FromBuiltin = fromBuiltin;
        }
    }
}
