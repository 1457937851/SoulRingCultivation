using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // P2 波 · 片 1b · P2-9「随机元素（每次施放随机）」—— 纯核心层（零 Unity / BepInEx / Harmony）。
    //
    // 问题：元素是**静态符号键**（payloads[].params.type → PayloadPlan.DamageType），
    // 一条定义只能一种类型；今天的随机性被搬到**授予期**（4 元变体组 + SkillCatalog.blockedGroups
    // 同组只授一个）⇒ 玩家一辈子只有一个元素（p2-wave-spec §7.1）。
    //
    // 本文件只做三件事（裁决：复用 variant_group + 新增顶层 bool random_variant）：
    //   ① 抽签数学（PickIndex / RollDamageType）—— 随机源在宿主（UnityEngine.Random.value），
    //      本层收 roll01 入参 ⇒ 可 xUnit 跑真值表、可复现；
    //   ② 可掷判据（CanRoll）—— 组空 / 未标 / 候选 <2 一律不掷（中性 = 原实例返回，位级等价旧行为）；
    //   ③ 计划重建（ApplyRolledElement）—— **复制**换 DamageType + TypeRaw，禁就地改（PayloadPlan 是
    //      readonly 且计划被注册表共享/被探针引用，就地改会污染 NotePlan 之外的历史引用）。
    //
    // 单发固定（规格 T6）：本次施放只掷一次并写进 plan.RolledElement，之后域 tick / 引导脉冲复用同一 plan
    // ⇒ 一发内元素恒定，不随脉冲重掷。
    //
    // 换包边界（规格 §7.4，软）：random_variant 是顶层未知键 ⇒ 旧端 default: SkipValue 读得到定义但**不重掷**；
    // 该键进重序列化哈希 ⇒ 混版时判「定义差异」（§0.3 后果 2，已登记，不属本文件职责）。
    // ============================================================================================

    /// <summary>
    /// P2-9 抽签的纯规则面（零状态、零时间源、零随机源）：宿主把 <c>UnityEngine.Random.value</c> 当
    /// <c>roll01</c> 传进来，本层据此出确定结果 ⇒ 全部判据可 xUnit 直测。
    /// </summary>
    public static class SkillVariantRules
    {
        /// <summary>
        /// 均匀下标：<paramref name="count"/> ≤ 0 ⇒ -1（无候选）；<paramref name="roll01"/> 硬钳到 [0, 1)
        /// 再映射（0 ⇒ 0；0.999 ⇒ count-1；越界 1.0 / 负数 / NaN 都不越界、不抛）。
        /// 为什么钳而不拒：随机源是浮点，宿主不该为了「roll 恰好等于 1.0」写第二份守卫。
        /// </summary>
        public static int PickIndex(int count, float roll01)
        {
            if (count <= 0) return -1;
            float r = roll01;
            if (float.IsNaN(r) || r < 0f) r = 0f;
            if (r >= 1f) r = 0.99999994f;   // 最大可表示的小于 1 的 float（禁 r=1f 会得到 count）
            int index = (int)(r * count);
            if (index < 0) index = 0;
            if (index >= count) index = count - 1;
            return index;
        }

        /// <summary>
        /// 是否允许本次施放重掷：组名为空 / 未标 <c>random_variant</c> / 候选不足 2 ⇒ false
        /// （= 恒用定义自带的 type，规格 T3/T4）。
        /// <paramref name="candidateCount"/> = **去重后**的候选元素类型数（同组兄弟都写同一元素 ⇒ 无意义抽签）。
        /// </summary>
        public static bool CanRoll(string variantGroup, bool randomVariant, int candidateCount)
        {
            if (!randomVariant) return false;
            if (string.IsNullOrEmpty(variantGroup)) return false;
            return candidateCount >= 2;
        }

        /// <summary>
        /// 从候选元素线名里抽一个（去重保序后按 <see cref="PickIndex"/> 取）。
        /// 「去重」在注册期已经做过一次，这里是第二道锁：即便将来有人手工塞进重复项，
        /// 也不会让某个元素因为被写了两遍而抽中概率翻倍。
        /// 空表 / null ⇒ ""（中性，调用方据此早退）。
        /// </summary>
        public static string RollDamageType(IReadOnlyList<string> types, float roll01)
        {
            if (types == null || types.Count == 0) return "";
            if (types.Count == 1) return types[0] ?? "";
            var distinct = new List<string>(types.Count);
            for (int i = 0; i < types.Count; i++)
            {
                string t = types[i];
                if (string.IsNullOrEmpty(t)) continue;
                bool dup = false;
                for (int j = 0; j < distinct.Count; j++)
                {
                    if (string.Equals(distinct[j], t, StringComparison.Ordinal)) { dup = true; break; }
                }
                if (!dup) distinct.Add(t);
            }
            int index = PickIndex(distinct.Count, roll01);
            return index < 0 ? "" : distinct[index];
        }

        /// <summary>参与重掷的载荷种类（规格 §7.3-3：`damage` / `dot`；其余载荷没有元素语义）。</summary>
        public static bool IsElementBearing(SkillPayloadKind kind)
        {
            return kind == SkillPayloadKind.Damage || kind == SkillPayloadKind.Dot;
        }

        /// <summary>
        /// 把「本次抽中的元素」落到计划上：每个 damage/dot 载荷复制重建（只换
        /// <see cref="PayloadPlan.DamageType"/> + <see cref="PayloadPlan.TypeRaw"/>，**禁改任何数值**），
        /// 并把线名写进 <see cref="SkillPrimitivePlan.RolledElement"/> 供施放期 ctx.Element 取用。
        ///
        /// 中性返回（**原实例引用**，位级等价旧行为）：
        ///   · <paramref name="plan"/> 为 null；· <paramref name="elementWire"/> 为空；· 词表外线名；
        ///   · 计划里**没有**带元素的 damage/dot 载荷（纯辅助技不会被染色）。
        ///
        /// 为什么「抽中同一元素」也要重建：RolledElement 必须写上，否则本次抽签对
        /// ctx.Element（元素色）不生效 —— 而色与元素异常都该跟随**这一次**的抽签（规格 T1/T2）。
        /// </summary>
        public static SkillPrimitivePlan ApplyRolledElement(SkillPrimitivePlan plan, string elementWire)
        {
            if (plan == null) return null;
            if (string.IsNullOrEmpty(elementWire)) return plan;

            SkillDamageType type;
            if (!SkillDamageTypeVocabulary.TryParse(elementWire, out type)) return plan;
            // 归一到小写线名（词表大小写不敏感，但 TypeRaw 进后续 `DamageTerrain` 等消费点，统一小写口径）。
            string wire = SkillDamageTypeVocabulary.ToWire(type);

            IReadOnlyList<PayloadPlan> payloads = plan.Payloads;
            if (payloads == null || payloads.Count == 0) return plan;

            bool hasElementPayload = false;
            bool needsRebuild = false;
            var next = new PayloadPlan[payloads.Count];
            for (int i = 0; i < payloads.Count; i++)
            {
                PayloadPlan p = payloads[i];
                next[i] = p;
                if (p == null || !p.HasDamageType || !IsElementBearing(p.Kind)) continue;
                hasElementPayload = true;
                if (p.DamageType == type && string.Equals(p.TypeRaw ?? "", wire, StringComparison.Ordinal)) continue;
                next[i] = p.WithDamageType(type, wire);
                needsRebuild = true;
            }
            // 无元素载荷 ⇒ 不掷（不改计划、不写 RolledElement）：纯增益/位移技被标 random_variant 也不该染上元素色。
            if (!hasElementPayload) return plan;

            return plan.WithRolledElement(needsRebuild ? (IReadOnlyList<PayloadPlan>)next : payloads, wire);
        }
    }

    /// <summary>
    /// P2-9 加载期旁表：随机元素技 → 候选元素线名（**去重保序**，顺序 = 定义注册表顺序）。
    ///
    /// 与真身变体/空放/段/赋能四张旁表**同批同口径**（加载期全量重建 + 施放期一次字典查询）：
    /// 同一 <c>acceptedSkillIds</c> 过滤（被拒定义不得劫持）、同批重复 id 保留第一份。
    ///
    /// 为什么按 **skill_id** 建键而不是按 (武魂, 组)：施放期手上只有 <c>plan.SkillId</c>
    /// （G44 可能已换身份，见 SkillSystem 计划链），组名要再查一次定义表就是第二份口径；
    /// 而候选集本来就只在加载期算一次 —— 按 id 直查把所有派生都锁在加载期。
    ///
    /// 组作用域 = **单武魂池**（与 SkillCatalog.InBlockedGroup 同口径：同名组跨武魂互不影响）
    /// ⇒ 桶键 = wuhunId + \u0001 + variantGroup。
    /// </summary>
    public static class SkillVariantElementRegistry
    {
        private static readonly Dictionary<string, string[]> s_candidates =
            new Dictionary<string, string[]>(StringComparer.Ordinal);

        /// <summary>已注册的随机元素技条数（审计/测试）。</summary>
        public static int Count { get { return s_candidates.Count; } }

        /// <summary>全清（定义库清空 / 重载失败回落路径用，与四张旁表同链）。</summary>
        public static void Clear()
        {
            s_candidates.Clear();
        }

        /// <summary>按 skillId 取候选元素线名（无该键 ⇒ false = 本发不重掷，原实例返回）。</summary>
        public static bool TryGetCandidates(string skillId, out IReadOnlyList<string> types)
        {
            types = null;
            if (string.IsNullOrEmpty(skillId)) return false;
            string[] found;
            if (!s_candidates.TryGetValue(skillId, out found)) return false;
            types = found;
            return true;
        }

        /// <summary>
        /// 加载期全量重建。返回注册条数。
        /// <paramref name="acceptedSkillIds"/> = 抽签池接受面的 id 集合（宿主由 built.Plans 的 SkillId 重建，
        /// 8 道门之后）；null = 不过滤（xUnit 直测旁表语义）。
        /// 诊断（不静默）：标了 random_variant 却组为空 / 组内候选不足 2 —— 两种都**不注册**（中性 = 不掷），
        /// 因为静默「标了却不生效」正是本仓反复吃过的亏。
        /// </summary>
        public static int Register(
            IEnumerable<SkillDefV3> defs,
            ICollection<string> diagnostics,
            ICollection<string> acceptedSkillIds = null)
        {
            s_candidates.Clear();
            if (defs == null) return 0;

            // ---- 第 1 道：接受面过滤 + 同批重复 id 保留第一份（与四张旁表同口径） ----
            var unique = new List<SkillDefV3>();
            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (SkillDefV3 def in defs)
            {
                if (def == null || string.IsNullOrEmpty(def.SkillId)) continue;
                if (acceptedSkillIds != null && !acceptedSkillIds.Contains(def.SkillId)) continue;
                if (!seenIds.Add(def.SkillId)) continue;
                unique.Add(def);
            }

            // ---- 第 2 道：按 (武魂, 变体组) 建桶（顺序 = 注册表顺序 ⇒ 候选顺序稳定可复现） ----
            var buckets = new Dictionary<string, List<SkillDefV3>>(StringComparer.Ordinal);
            for (int i = 0; i < unique.Count; i++)
            {
                SkillDefV3 def = unique[i];
                if (string.IsNullOrEmpty(def.VariantGroup)) continue;
                string key = BucketKey(def);
                List<SkillDefV3> bucket;
                if (!buckets.TryGetValue(key, out bucket))
                {
                    bucket = new List<SkillDefV3>();
                    buckets[key] = bucket;
                }
                bucket.Add(def);
            }

            // ---- 第 3 道：逐条随机元素技算候选集 ----
            int applied = 0;
            for (int i = 0; i < unique.Count; i++)
            {
                SkillDefV3 def = unique[i];
                if (!def.RandomVariant) continue;
                if (string.IsNullOrEmpty(def.VariantGroup))
                {
                    AddDiagnostic(diagnostics, def.SkillId, "random_variant=true 但 variant_group 为空 ⇒ 无法重掷（保持定义自带元素）");
                    continue;
                }

                List<SkillDefV3> siblings;
                if (!buckets.TryGetValue(BucketKey(def), out siblings)) siblings = null;

                var types = new List<string>(4);
                if (siblings != null)
                {
                    for (int j = 0; j < siblings.Count; j++) CollectElementTypes(siblings[j], types);
                }

                if (!SkillVariantRules.CanRoll(def.VariantGroup, true, types.Count))
                {
                    AddDiagnostic(diagnostics, def.SkillId,
                        "random_variant=true 但组内候选元素不足 2（" + types.Count + " 种）⇒ 不重掷（保持定义自带元素）");
                    continue;
                }

                s_candidates[def.SkillId] = types.ToArray();
                applied++;
            }
            return applied;
        }

        private static string BucketKey(SkillDefV3 def)
        {
            return (def.WuhunId ?? "") + "\u0001" + (def.VariantGroup ?? "");
        }

        /// <summary>抽取一条定义里所有 damage/dot 载荷的元素线名（去重保序：同一定义重复写同一元素只记一次）。</summary>
        private static void CollectElementTypes(SkillDefV3 def, List<string> into)
        {
            if (def == null || def.Payloads == null) return;
            for (int i = 0; i < def.Payloads.Count; i++)
            {
                SkillDefPayloadV3 p = def.Payloads[i];
                if (p == null || !SkillVariantRules.IsElementBearing(p.Kind)) continue;
                string raw;
                if (p.Params == null || !p.Params.TryGetValue("type", out raw)) continue;
                SkillDamageType parsed;
                if (!SkillDamageTypeVocabulary.TryParse(raw, out parsed)) continue;
                string wire = SkillDamageTypeVocabulary.ToWire(parsed);
                bool dup = false;
                for (int j = 0; j < into.Count; j++)
                {
                    if (string.Equals(into[j], wire, StringComparison.Ordinal)) { dup = true; break; }
                }
                if (!dup) into.Add(wire);
            }
        }

        private static void AddDiagnostic(ICollection<string> diagnostics, string skillId, string message)
        {
            if (diagnostics == null) return;
            diagnostics.Add("[RandomVariant] " + skillId + "：" + message);
        }
    }
}
