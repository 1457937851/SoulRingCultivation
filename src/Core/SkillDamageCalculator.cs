using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // 魂技伤害输入（ADR-0007 口径）
    //
    // 主公式：SkillPower(lv, rings) × dmg_scale × 年份倍率 × 契合度(1 + M/200) × 流派系数 × 武魂倍率 × 技能系数
    public sealed class SkillDamageInput
    {
        // 成长锚点：SkillPower(lv, rings) = 18 + 1.8×lv + 6×rings
        public int PlayerLevel = 1;
        public int RingsAbsorbed = 0;

        // 技能表 dmg_scale（不再叠加任何固定基数）
        public float DmgScale = 1f;
        public float YearMultiplier = 1f;
        public float MasteryPct;

        // 四大流派定位系数（ArchetypeRules.SkillDamageMultiplier 的结果）
        public float ArchetypeMultiplier = 1f;

        // 武魂自身倍率：切片 B 会停止喂入旧的 SoulSkillFx.DmgMul 魔法数字，
        // 统一由 ArchetypeMultiplier 承担流派差异，此字段保留为「额外倍率」通道（默认 1）
        public float WuhunDmgMultiplier = 1f;

        public float SkillCoeff = 1f;
        public string PrimaryDamageType = "damage";
        public string SecondaryDamageType = "";
        public float SecondaryRatio = 0f;
        public string Element = "";
        public float ElementBonusPct = 20f;
    }

    /// <summary>
    /// G10 伤害组成的一段（类型 wire + 已结算伤害）。
    /// </summary>
    public readonly struct SkillDamagePart
    {
        public readonly string Type;
        public readonly float Damage;

        public SkillDamagePart(string type, float damage)
        {
            Type = type ?? "damage";
            Damage = damage;
        }
    }

    /// <summary>
    /// G10 任意伤害组成：`composition=fire@0.5+lightning@0.3+slash@0.2`（占比自动归一化，同类合并）。
    /// 缺省（null）= 旧「primary + secondary」二分口径，行为零变化。
    /// 段数上限 <see cref="MaxParts"/>：原版 HitData 就是 6 物理 + 4 元素十个槽，再多的段也无处落。
    /// 值文法（收口片）：段间用 `+`、段内用 `@`，刻意避开 payload 参数分隔符 `,` `;` `:` 与 CSV 分隔符 `|`，
    /// 否则把 composition 写进 `payloads=damage:composition=...` 会被外层语法层拆坏。
    /// </summary>
    public sealed class SkillDamageComposition
    {
        /// <summary>组成段数上限（= 原版 HitData 的十个伤害槽）。</summary>
        public const int MaxParts = 10;

        private readonly List<SkillDamagePart> _ratios;
        private readonly bool _wasNormalized;

        private SkillDamageComposition(List<SkillDamagePart> ratios, bool wasNormalized)
        {
            _ratios = ratios;
            _wasNormalized = wasNormalized;
        }

        /// <summary>各段的「类型 + 占比」（占比已归一化，和 = 1）。</summary>
        public IReadOnlyList<SkillDamagePart> Ratios { get { return _ratios; } }

        /// <summary>原始占比之和是否 ≠ 1（发生过自动归一化）。供 lint 黄字提醒「写 2:6 会被归一成 1:3」。</summary>
        public bool WasNormalized { get { return _wasNormalized; } }

        /// <summary>
        /// 是否已知伤害类型（兼作词表校验）。**词表单一真源** = <see cref="SkillDamageTypeVocabulary.Names"/>
        /// （10 个有属性类型）+ 本类 <see cref="SkillDamageCalculator.UnspecifiedType"/>（无属性 `damage` 扩展）。
        /// 大小写口径：组成是自由文本，本层统一按**不敏感**处理（`Fire@1` ≡ `fire@1`），
        /// 归一化后仍以 Vocabulary 的小写 wire 为准（xUnit 锁 `Fire`/`POISON` 两种写法）。
        /// </summary>
        public static bool IsKnownType(string type)
        {
            if (string.IsNullOrEmpty(type)) return false;
            string t = type.Trim().ToLowerInvariant();
            if (string.Equals(t, SkillDamageCalculator.UnspecifiedType, StringComparison.Ordinal)) return true;
            SkillDamageType ignored;
            return SkillDamageTypeVocabulary.TryParse(t, out ignored);
        }

        /// <summary>合法类型线序列名（报错文案用）：Vocabulary 词表 + 无属性扩展，单源拼接。</summary>
        public static string TypeNames
        {
            get { return SkillDamageTypeVocabulary.WireList + ", " + SkillDamageCalculator.UnspecifiedType; }
        }

        /// <summary>
        /// 解析 `<c>type@ratio</c> 列表`：段间用 `+`，段内用 `@`（收口片值文法，避开 payload `,;:` 与 CSV `|`）。
        /// 占比必须 &gt; 0（允许不为 1，自动归一化）；同类型多段自动合并；未知类型直接报错。
        /// </summary>
        public static bool TryParse(string raw, out SkillDamageComposition composition, out string error)
        {
            composition = null;
            error = null;
            if (string.IsNullOrWhiteSpace(raw))
            {
                error = "composition 不能为空（写法如 fire@0.5+slash@0.5）";
                return false;
            }

            var merged = new List<SkillDamagePart>();
            string[] items = raw.Split('+');
            for (int i = 0; i < items.Length; i++)
            {
                string item = items[i].Trim();
                if (item.Length == 0) continue;
                int sep = item.IndexOf('@');
                if (sep <= 0 || sep >= item.Length - 1)
                {
                    error = "composition 第 " + (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture)
                            + " 段 '" + item + "' 不是 type@ratio 形式";
                    return false;
                }
                string type = item.Substring(0, sep).Trim().ToLowerInvariant();
                string ratioRaw = item.Substring(sep + 1).Trim();
                if (!IsKnownType(type))
                {
                    error = "composition 第 " + (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture)
                            + " 段的类型 '" + type + "' 不在伤害类型词表内（合法值：" + TypeNames + "）";
                    return false;
                }
                float ratio;
                if (!SkillParamSyntax.TryParseNumber(ratioRaw, out ratio) || ratio <= 0f)
                {
                    error = "composition 第 " + (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture)
                            + " 段的占比 '" + ratioRaw + "' 必须是正数";
                    return false;
                }
                MergePart(merged, type, ratio);
                if (merged.Count > MaxParts)
                {
                    error = "composition 段数超过上限 " + MaxParts.ToString(System.Globalization.CultureInfo.InvariantCulture)
                            + "（原版 HitData 只有十个伤害槽）";
                    return false;
                }
            }

            if (merged.Count == 0)
            {
                error = "composition 没有任何有效段";
                return false;
            }

            float sum = 0f;
            for (int i = 0; i < merged.Count; i++) sum += merged[i].Damage;
            if (sum <= 0f)
            {
                error = "composition 各段占比之和必须大于 0";
                return false;
            }
            bool wasNormalized = Math.Abs(sum - 1f) > 1e-4f;
            var normalized = new List<SkillDamagePart>(merged.Count);
            for (int i = 0; i < merged.Count; i++)
            {
                normalized.Add(new SkillDamagePart(merged[i].Type, merged[i].Damage / sum));
            }
            composition = new SkillDamageComposition(normalized, wasNormalized);
            return true;
        }

        /// <summary>把总基数按占比切开（保留顺序，便于日志/调试对齐）。</summary>
        public SkillDamagePart[] Split(float totalBase)
        {
            float baseDamage = Math.Max(0f, totalBase);
            var parts = new SkillDamagePart[_ratios.Count];
            for (int i = 0; i < _ratios.Count; i++)
            {
                parts[i] = new SkillDamagePart(_ratios[i].Type, baseDamage * _ratios[i].Damage);
            }
            return parts;
        }

        /// <summary>两块组成是否同一配方（类型序列 + 归一化占比完全一致）。多 damage 块共用判定用。</summary>
        public bool HasSameRecipe(SkillDamageComposition other)
        {
            if (other == null || other._ratios.Count != _ratios.Count) return false;
            for (int i = 0; i < _ratios.Count; i++)
            {
                if (!string.Equals(_ratios[i].Type, other._ratios[i].Type, StringComparison.Ordinal)) return false;
                if (Math.Abs(_ratios[i].Damage - other._ratios[i].Damage) > 1e-4f) return false;
            }
            return true;
        }

        /// <summary>是否只是单一类型（= 等价旧的单段伤害，可走快路径）。</summary>
        public bool IsSingleType
        {
            get { return _ratios.Count == 1; }
        }

        private static void MergePart(List<SkillDamagePart> into, string type, float ratio)
        {
            for (int i = 0; i < into.Count; i++)
            {
                if (!string.Equals(into[i].Type, type, StringComparison.Ordinal)) continue;
                into[i] = new SkillDamagePart(type, into[i].Damage + ratio);
                return;
            }
            into.Add(new SkillDamagePart(type, ratio));
        }
    }

    public readonly struct SkillDamageResult
    {
        public SkillDamageResult(
            float primaryDamage,
            string primaryDamageType,
            float elementBonusDamage,
            string elementType)
            : this(primaryDamage, primaryDamageType, 0f, "", elementBonusDamage, elementType)
        {
        }

        public SkillDamageResult(
            float primaryDamage,
            string primaryDamageType,
            float secondaryDamage,
            string secondaryDamageType,
            float elementBonusDamage,
            string elementType)
        {
            PrimaryDamage = primaryDamage;
            PrimaryDamageType = primaryDamageType;
            SecondaryDamage = secondaryDamage;
            SecondaryDamageType = secondaryDamageType ?? "";
            ElementBonusDamage = elementBonusDamage;
            ElementType = elementType;
            Parts = null;
        }

        /// <summary>
        /// G10 多段组成的结算结果：<paramref name="parts"/> 逐段写进 HitData；
        /// Primary/Secondary 仍按前两段镜像，让只读老字段的调用点（元素附加/日志）不用改。
        /// </summary>
        public SkillDamageResult(
            SkillDamagePart[] parts,
            float elementBonusDamage,
            string elementType)
        {
            Parts = parts != null && parts.Length > 0 ? parts : null;
            SkillDamagePart first = Parts != null ? Parts[0] : default(SkillDamagePart);
            PrimaryDamage = Parts != null ? first.Damage : 0f;
            PrimaryDamageType = Parts != null ? first.Type : "damage";
            if (Parts != null && Parts.Count > 1)
            {
                SecondaryDamage = Parts[1].Damage;
                SecondaryDamageType = Parts[1].Type;
            }
            else
            {
                SecondaryDamage = 0f;
                SecondaryDamageType = "";
            }
            ElementBonusDamage = elementBonusDamage;
            ElementType = elementType;
        }

        public float PrimaryDamage { get; }
        public string PrimaryDamageType { get; }
        public float SecondaryDamage { get; }
        public string SecondaryDamageType { get; }
        public float ElementBonusDamage { get; }
        public string ElementType { get; }

        /// <summary>G10：多段组成（null = 旧两段口径，走老路径）。</summary>
        public IReadOnlyList<SkillDamagePart> Parts { get; }

        public bool HasParts { get { return Parts != null && Parts.Count > 0; } }

        public float TotalDamage
        {
            get
            {
                float body = PrimaryDamage + SecondaryDamage;
                if (HasParts)
                {
                    body = 0f;
                    for (int i = 0; i < Parts.Count; i++) body += Parts[i].Damage;
                }
                return body + ElementBonusDamage;
            }
        }

        /// <summary>
        /// 按**伤害类型**逐个施加乘区（状态反应表 / 类型抗性等）：段数守恒——多段组成的每一段
        /// 各乘自己类型的倍率，元素添头按元素类型乘；旧两段口径与逐字段相乘等价。
        /// 反应表实现（CombatDamageApplier.ApplyReactionMultiplier）就调本方法，避免它自己拼结果把段丢了。
        /// </summary>
        public SkillDamageResult MapDamageTypes(Func<string, float> multiplierForType)
        {
            if (multiplierForType == null) return this;
            float elemMul = SafeMultiplier(multiplierForType, ElementType);
            if (HasParts)
            {
                var parts = new SkillDamagePart[Parts.Count];
                for (int i = 0; i < Parts.Count; i++)
                {
                    parts[i] = new SkillDamagePart(Parts[i].Type, Parts[i].Damage * SafeMultiplier(multiplierForType, Parts[i].Type));
                }
                return new SkillDamageResult(parts, ElementBonusDamage * elemMul, ElementType);
            }
            return new SkillDamageResult(
                PrimaryDamage * SafeMultiplier(multiplierForType, PrimaryDamageType),
                PrimaryDamageType,
                SecondaryDamage * SafeMultiplier(multiplierForType, SecondaryDamageType),
                SecondaryDamageType,
                ElementBonusDamage * elemMul,
                ElementType);
        }

        /// <summary>
        /// G10 组成逐段乘区（refine#6 P0-#1②）：每一段按**自己类型的倍率**缩放，元素添头单独给倍率
        /// （元素添头归属不变——它不吃段类型倍率，仍按技能级 scalar）。旧两段口径退化为逐字段乘。
        /// </summary>
        public SkillDamageResult MapPartsAndElement(Func<string, float> partMultiplierForType, float elementMultiplier)
        {
            if (partMultiplierForType == null) return this;
            float elemMul = elementMultiplier;
            if (float.IsNaN(elemMul) || elemMul < 0f) elemMul = 0f;
            if (HasParts)
            {
                var parts = new SkillDamagePart[Parts.Count];
                for (int i = 0; i < Parts.Count; i++)
                {
                    parts[i] = new SkillDamagePart(Parts[i].Type, Parts[i].Damage * SafeMultiplier(partMultiplierForType, Parts[i].Type));
                }
                return new SkillDamageResult(parts, ElementBonusDamage * elemMul, ElementType);
            }
            return new SkillDamageResult(
                PrimaryDamage * SafeMultiplier(partMultiplierForType, PrimaryDamageType),
                PrimaryDamageType,
                SecondaryDamage * SafeMultiplier(partMultiplierForType, SecondaryDamageType),
                SecondaryDamageType,
                ElementBonusDamage * elemMul,
                ElementType);
        }

        /// <summary>某类型是否吃不到非 1 倍率（给调用方做「全都中性 → 原样返回」的快路径）。</summary>
        public bool HasNonNeutralTypeMultiplier(Func<string, float> multiplierForType)
        {
            if (multiplierForType == null) return false;
            if (!IsNeutralMultiplier(SafeMultiplier(multiplierForType, ElementType))) return true;
            if (HasParts)
            {
                for (int i = 0; i < Parts.Count; i++)
                {
                    if (!IsNeutralMultiplier(SafeMultiplier(multiplierForType, Parts[i].Type))) return true;
                }
                return false;
            }
            return !IsNeutralMultiplier(SafeMultiplier(multiplierForType, PrimaryDamageType))
                || !IsNeutralMultiplier(SafeMultiplier(multiplierForType, SecondaryDamageType));
        }

        private static bool IsNeutralMultiplier(float v) { return v > 0.999f && v < 1.001f; }

        private static float SafeMultiplier(Func<string, float> f, string type)
        {
            float v = f(type ?? "");
            if (float.IsNaN(v) || v < 0f) return 0f;
            return v;
        }

        /// <summary>整体倍率（衰减/流派乘区等）：Parts 存在时逐段缩放，否则缩放三字段。</summary>
        public SkillDamageResult Scale(float multiplier)
        {
            float m = multiplier;
            if (float.IsNaN(m) || m < 0f) m = 0f;
            if (HasParts)
            {
                var scaled = new SkillDamagePart[Parts.Count];
                for (int i = 0; i < Parts.Count; i++)
                {
                    scaled[i] = new SkillDamagePart(Parts[i].Type, Parts[i].Damage * m);
                }
                return new SkillDamageResult(scaled, ElementBonusDamage * m, ElementType);
            }
            return new SkillDamageResult(
                PrimaryDamage * m,
                PrimaryDamageType,
                SecondaryDamage * m,
                SecondaryDamageType,
                ElementBonusDamage * m,
                ElementType);
        }
    }

    // 唯一魂技伤害公式计算器：100% 主体伤害 + 20% 元素变异添头
    public static class SkillDamageCalculator
    {
        // 成长锚点（ADR-0007）：18 + 1.8×等级 + 6×已吸环数，负值按 0 处理
        public static float SkillPower(int level, int ringsAbsorbed)
        {
            return 18f + 1.8f * Math.Max(0, level) + 6f * Math.Max(0, ringsAbsorbed);
        }

        /// <summary>
        /// 伤害类型归一（单源）：与 <see cref="SkillDamageComposition.IsKnownType"/> 共用同一份词表——
        /// <see cref="SkillDamageTypeVocabulary"/>（10 个有属性类型，小写 wire）+ <see cref="UnspecifiedType"/>。
        /// 词表外 / 空值一律归为无属性 <see cref="UnspecifiedType"/>（旧行为，未变）。
        /// </summary>
        public static string NormalizePrimaryType(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return UnspecifiedType;
            string s = raw.Trim().ToLowerInvariant();
            if (string.Equals(s, UnspecifiedType, StringComparison.Ordinal)) return UnspecifiedType;
            SkillDamageType type;
            return SkillDamageTypeVocabulary.TryParse(s, out type) ? SkillDamageTypeVocabulary.ToWire(type) : UnspecifiedType;
        }

        /// <summary>
        /// 无属性伤害 wire（`damage`）：Vocabulary 的 10 个类型之外的第 11 个合法值，
        /// 也是「词表外 → 无属性」的归一落点。**唯一定义点**，别处不要再写字面量。
        /// </summary>
        public const string UnspecifiedType = "damage";

        public static string NormalizeElementAffix(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "";
            string s = raw.Trim().ToLowerInvariant();
            switch (s)
            {
                case "fire":
                case "frost":
                case "lightning":
                case "poison":
                    return s;
                default:
                    return "";
            }
        }

        public static SkillDamageResult Calculate(SkillDamageInput input)
        {
            var x = input ?? new SkillDamageInput();
            float totalBase = TotalBase(x);
            string primaryType = NormalizePrimaryType(x.PrimaryDamageType);
            string secRaw = x.SecondaryDamageType;
            float secRatio = !string.IsNullOrWhiteSpace(secRaw) && x.SecondaryRatio > 0f
                ? Math.Clamp(x.SecondaryRatio, 0f, 1f)
                : 0f;
            float primary = secRatio > 0f ? totalBase * (1f - secRatio) : totalBase;
            float secondary = secRatio > 0f ? totalBase * secRatio : 0f;
            string secType = secRatio > 0f ? NormalizePrimaryType(secRaw) : "";
            float elemBonus;
            string elem;
            ResolveElementBonus(x, totalBase, out elemBonus, out elem);

            return new SkillDamageResult(primary, primaryType, secondary, secType, elemBonus, elem);
        }

        /// <summary>
        /// G10：任意伤害组成（N 段混合）。<paramref name="composition"/> 为 null/空 ⇒ 逐字节走旧
        /// <see cref="Calculate(SkillDamageInput)"/>（二分口径，基线零变化）；给了组成则总基数按占比切段，
        /// 元素添头与旧路径共用同一段代码算出（不新增第二套公式）。
        /// </summary>
        public static SkillDamageResult Calculate(SkillDamageInput input, SkillDamageComposition composition)
        {
            if (composition == null || composition.Ratios.Count == 0) return Calculate(input);
            var x = input ?? new SkillDamageInput();
            float totalBase = TotalBase(x);
            float elemBonus;
            string elem;
            ResolveElementBonus(x, totalBase, out elemBonus, out elem);
            return new SkillDamageResult(composition.Split(totalBase), elemBonus, elem);
        }

        /// <summary>
        /// G10：从执行计划里取「damage 效果块」的组成（没有 = null）。
        /// 执行端只需把返回值传给 <see cref="Calculate(SkillDamageInput, SkillDamageComposition)"/>。
        /// </summary>
        public static SkillDamageComposition DamageCompositionOf(SkillPrimitivePlan plan)
        {
            return plan == null ? null : DamageCompositionOf(plan.Payloads, -1);
        }

        /// <summary>
        /// G10：按**效果块下标**取组成（refine#4 P1-2 / refine#8）。
        /// * <paramref name="payloadIndex"/> ≥ 0：认**该下标的 damage 或 dot 块**。执行端逐块结算时传自己的下标；
        ///   dot 的组成语义 = **逐跳总伤按段类型切段**（与 damage 同一套切段/逐段乘区/多段写入口径，
        ///   逐跳写入同样走 <c>CombatDamageApplier.WriteDamage</c> 的多段分支）。
        /// * &lt; 0（技能级）：只在 **damage 块** 之间判定「全有且同配方」——技能级返回值只服务「不知道自己是
        ///   哪个块」的调用点（反击/爆裂/爆震等），把它们指向 dot 的配方属于猜测；dot 逐跳必须传下标。
        ///   任一 damage 块缺失组成或配方不同 ⇒ 返回 null（全有或全无，不把 A 块配方套到 B 块上）。
        /// </summary>
        public static SkillDamageComposition DamageCompositionOf(IReadOnlyList<PayloadPlan> payloads, int payloadIndex)
        {
            if (payloads == null) return null;
            if (payloadIndex >= 0)
            {
                if (payloadIndex >= payloads.Count) return null;
                PayloadPlan one = payloads[payloadIndex];
                // refine#8：damage 与 dot 都认（此前只认 damage ⇒ dot 块写了组成也静默无效）
                if (one == null) return null;
                if (one.Kind != SkillPayloadKind.Damage && one.Kind != SkillPayloadKind.Dot) return null;
                return one.Composition;
            }

            SkillDamageComposition found = null;
            for (int i = 0; i < payloads.Count; i++)
            {
                PayloadPlan p = payloads[i];
                if (p == null || p.Kind != SkillPayloadKind.Damage) continue;
                // refine#5 P0「全有或全无」：只要有一个 damage 块**没**声明组成，技能级就不可判定
                // （否则 A 块声明、B 块未声明时，会把 A 的配方静默套到 B 上——旧实现正是这个漏洞）。
                if (p.Composition == null) return null;
                if (found == null) found = p.Composition;
                else if (!found.HasSameRecipe(p.Composition)) return null;
            }
            return found;
        }

        /// <summary>总基数（主公式乘区链，单源）：组成切段与旧二分都从这一个数出发。</summary>
        private static float TotalBase(SkillDamageInput x)
        {
            float power = SkillPower(x.PlayerLevel, x.RingsAbsorbed);
            float dmgScale = Math.Max(0f, x.DmgScale);
            float yearMul = Floor(x.YearMultiplier);
            float masteryMul = 1f + Math.Clamp(x.MasteryPct, 0f, 1f) * 0.5f;
            float archetypeMul = Floor(x.ArchetypeMultiplier);
            float wuhunMul = Floor(x.WuhunDmgMultiplier);
            float coeff = Math.Max(0f, x.SkillCoeff);
            return power * dmgScale * yearMul * masteryMul * archetypeMul * wuhunMul * coeff;
        }

        /// <summary>元素变异添头（口径未改：总基数 × 20%，元素词表外为空）。</summary>
        private static void ResolveElementBonus(SkillDamageInput x, float totalBase, out float elemBonus, out string elem)
        {
            elem = NormalizeElementAffix(x.Element);
            float elemBonusPct = Math.Max(0f, x.ElementBonusPct);
            elemBonus = elem.Length > 0 && elemBonusPct > 0f
                ? totalBase * (elemBonusPct / 100f)
                : 0f;
        }

        // 倍率下限 0.1：脏配置（0 / NaN / 负数）不得把伤害抹成 0 或 NaN
        private static float Floor(float multiplier)
        {
            if (float.IsNaN(multiplier)) return 0.1f;
            return Math.Max(0.1f, multiplier);
        }
    }
}
