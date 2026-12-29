using System;
using System.Collections.Generic;
using System.Globalization;

namespace DouluoDalu
{
    // ============================================================================================
    // ForgeVisibleWhenEvaluator：五层参数面 VisibleWhen 条件的**运行期求值器**（Core 纯函数，片 5a）
    //
    // 依据：spec-forge-ui-w5-panel-2026-12-10.md §1.2 + §7 S3 + §8（70 行 / 29 distinct 全覆盖）
    //   语法（w1 §3.2 单源，本文件是唯一解析实现；测试私有解析器已于片 5a 升级为转调本类）：
    //     expr  := atom (" && " atom)*
    //     atom  := ref op value | ref " in [" v1 "," v2 ... "]"
    //     ref   := 同层字段名 | 全限定「最长层名前缀.字段名」（如 delivery.common.kind / trigger.kind）
    //     op    := "=" | "!="
    //     value := wire 值 | 数字 | set | unset
    //
    // 语义：
    //   · 未设（null / 空串）= unset；`= set` ⇔ 有值，`= unset` ⇔ 无值；`!=` 是 `=` 的逻辑非（含 set/unset）。
    //   · 两侧都能解析成数字 ⇒ 数值比较（1e-6 容差）；否则 ordinal 字符串比较。
    //   · 缺值（未设）在不涉及 set/unset 时按空串参与比较（"kind != self" 在 kind 未设时为真）。
    //
    // 层级显示约定（S3 原文：target/trigger/delivery.* 仅 active；effect.* active + kind 门控；passive 仅 passive）：
    //   见 IsLayerVisible。它是**层可见性**，与字段自身的 VisibleWhen 是两个叠加维度。
    //
    // 零行为变化：本文件无运行时消费点（片 5b 面板与测试读取）；零 catch（Gate b 棘轮）。
    // ============================================================================================

    /// <summary>层字段值快照（求值器入参；键 = (层名, 字段名)，值 = 文本）。</summary>
    public sealed class ForgeVisibleContext
    {
        private readonly Dictionary<string, string> _values;

        public ForgeVisibleContext()
        {
            _values = new Dictionary<string, string>(StringComparer.Ordinal);
        }

        /// <summary>设置字段值（null/空串 = unset）。</summary>
        public void Set(string layer, string field, string value)
        {
            _values[Key(layer, field)] = string.IsNullOrEmpty(value) ? null : value;
        }

        /// <summary>取字段值（未设 ⇒ null）。</summary>
        public string Get(string layer, string field)
        {
            string value;
            return _values.TryGetValue(Key(layer, field), out value) ? value : null;
        }

        /// <summary>是否已设（非空）。</summary>
        public bool Has(string layer, string field)
        {
            return !string.IsNullOrEmpty(Get(layer, field));
        }

        /// <summary>按 meta 表缺省值构造快照（无默认的必填项按 unset）。</summary>
        public static ForgeVisibleContext FromMetaDefaults()
        {
            var ctx = new ForgeVisibleContext();
            IReadOnlyList<ForgeFieldMeta> all = ForgeFieldMetaTable.All;
            for (int i = 0; i < all.Count; i++)
            {
                ctx.Set(all[i].Layer, all[i].Field, all[i].Default);
            }
            return ctx;
        }

        private static string Key(string layer, string field)
        {
            return (layer ?? "") + "\u0001" + (field ?? "");
        }
    }

    /// <summary>VisibleWhen 求值器（静态纯函数）。</summary>
    public static class ForgeVisibleWhenEvaluator
    {
        /// <summary>true 值字面量（wire 族开关）。</summary>
        public const string LiteralSet = "set";

        /// <summary>false 值字面量（未设）。</summary>
        public const string LiteralUnset = "unset";

        private const string AndSeparator = "&&";
        private const string InOperator = " in [";

        /// <summary>
        /// 求值：返回 false = 表达式非法（<paramref name="error"/> 给人话）。合法表达式必出 true，
        /// 结果写在 <paramref name="visible"/>。
        /// </summary>
        public static bool TryEvaluate(string ownerLayer, string expression, ForgeVisibleContext context, out bool visible, out string error)
        {
            visible = true;
            error = null;
            if (string.IsNullOrEmpty(expression))
            {
                error = "空表达式";
                return false;
            }
            if (context == null)
            {
                error = "缺少取值快照";
                return false;
            }

            string[] atoms = expression.Split(new[] { AndSeparator }, StringSplitOptions.None);
            for (int i = 0; i < atoms.Length; i++)
            {
                string atom = atoms[i].Trim();
                if (atom.Length == 0)
                {
                    error = "表达式含空原子：" + expression;
                    return false;
                }
                bool ok;
                if (!TryEvaluateAtom(ownerLayer, atom, context, out ok, out error)) return false;
                if (!ok) { visible = false; return true; }
            }
            return true;
        }

        /// <summary>求值（非法表达式视为不可见；面板运行期不应出现非法条件，非法一律 fail-closed 显示）。</summary>
        public static bool Evaluate(string ownerLayer, string expression, ForgeVisibleContext context)
        {
            bool visible;
            string error;
            if (!TryEvaluate(ownerLayer, expression, context, out visible, out error)) return false;
            return visible;
        }

        private static bool TryEvaluateAtom(string ownerLayer, string atom, ForgeVisibleContext context,
            out bool value, out string error)
        {
            value = false;
            error = null;

            int inIndex = atom.IndexOf(InOperator, StringComparison.Ordinal);
            if (inIndex > 0)
            {
                string refName = atom.Substring(0, inIndex).Trim();
                string tail = atom.Substring(inIndex + InOperator.Length).Trim();
                if (!tail.EndsWith("]", StringComparison.Ordinal))
                {
                    error = "in 子句缺右括号：" + atom;
                    return false;
                }
                string inner = tail.Substring(0, tail.Length - 1);
                string[] values = inner.Length == 0
                    ? new string[0]
                    : inner.Split(',');
                if (values.Length == 0)
                {
                    error = "in [] 空集：" + atom;
                    return false;
                }

                ResolvedRef target;
                if (!ResolveRef(ownerLayer, refName, out target, out error)) return false;
                string actual = target.Field == null ? null : context.Get(target.Layer, target.Field);
                for (int i = 0; i < values.Length; i++)
                {
                    if (ValueEquals(actual, values[i].Trim())) { value = true; return true; }
                }
                return true;
            }

            int neIndex = atom.IndexOf("!=", StringComparison.Ordinal);
            if (neIndex > 0)
            {
                string refName = atom.Substring(0, neIndex).Trim();
                string literal = atom.Substring(neIndex + 2).Trim();
                bool equal;
                if (!TryCompare(ownerLayer, refName, literal, context, out equal, out error)) return false;
                value = !equal;
                return true;
            }

            int eqIndex = atom.IndexOf('=');
            if (eqIndex <= 0)
            {
                error = "不可解析原子：" + atom;
                return false;
            }
            string eqRef = atom.Substring(0, eqIndex).Trim();
            string eqLiteral = atom.Substring(eqIndex + 1).Trim();
            bool isEqual;
            if (!TryCompare(ownerLayer, eqRef, eqLiteral, context, out isEqual, out error)) return false;
            value = isEqual;
            return true;
        }

        private static bool TryCompare(string ownerLayer, string refName, string literal, ForgeVisibleContext context,
            out bool equal, out string error)
        {
            equal = false;
            error = null;
            ResolvedRef target;
            if (!ResolveRef(ownerLayer, refName, out target, out error)) return false;
            string actual = target.Field == null ? null : context.Get(target.Layer, target.Field);
            equal = ValueEquals(actual, literal);
            return true;
        }

        private static bool ValueEquals(string actual, string literal)
        {
            bool actualUnset = string.IsNullOrEmpty(actual);
            if (string.Equals(literal, LiteralSet, StringComparison.Ordinal)) return !actualUnset;
            if (string.Equals(literal, LiteralUnset, StringComparison.Ordinal)) return actualUnset;

            string left = actualUnset ? "" : actual;
            double leftNumber;
            double rightNumber;
            if (TryParseNumber(left, out leftNumber) && TryParseNumber(literal, out rightNumber))
            {
                return Math.Abs(leftNumber - rightNumber) < 1e-6;
            }
            return string.Equals(left, literal, StringComparison.Ordinal);
        }

        private struct ResolvedRef
        {
            public string Layer;
            public string Field;
        }

        /// <summary>引用解析：先按最长层名前缀（层名含点），否则同层相对引用；都不存在 ⇒ 失败。</summary>
        private static bool ResolveRef(string ownerLayer, string refName, out ResolvedRef target, out string error)
        {
            target = default(ResolvedRef);
            error = null;
            if (string.IsNullOrEmpty(refName))
            {
                error = "空引用";
                return false;
            }

            string bestLayer = null;
            string bestField = null;
            int bestPrefixLen = -1;
            IReadOnlyList<string> layers = ForgeFieldMetaTable.LayerNames;
            for (int i = 0; i < layers.Count; i++)
            {
                string prefix = layers[i] + ".";
                if (refName.Length <= prefix.Length) continue;
                if (!refName.StartsWith(prefix, StringComparison.Ordinal)) continue;
                if (layers[i].Length <= bestPrefixLen) continue;
                string field = refName.Substring(prefix.Length);
                if (MetaField(layers[i], field) == null) continue;
                bestLayer = layers[i];
                bestField = field;
                bestPrefixLen = layers[i].Length;
            }
            if (bestLayer != null)
            {
                target.Layer = bestLayer;
                target.Field = bestField;
                return true;
            }

            ForgeFieldMeta same = MetaField(ownerLayer, refName);
            if (same == null)
            {
                error = "引用不存在：" + refName + "（来自层 " + (ownerLayer ?? "") + "）";
                return false;
            }
            target.Layer = ownerLayer;
            target.Field = refName;
            return true;
        }

        /// <summary>
        /// 条件语法体检（meta 表 L5 锁与面板前置校验共用）：可解析 + 引用字段存在 + 符号值在该字段枚举内。
        /// 数字 / set / unset 一律合法。
        /// </summary>
        public static bool CheckSyntax(string ownerLayer, string expression, out string error)
        {
            error = null;
            if (string.IsNullOrEmpty(expression))
            {
                error = "空表达式";
                return false;
            }
            string[] atoms = expression.Split(new[] { AndSeparator }, StringSplitOptions.None);
            for (int i = 0; i < atoms.Length; i++)
            {
                string atom = atoms[i].Trim();
                if (atom.Length == 0)
                {
                    error = "表达式含空原子：" + expression;
                    return false;
                }
                int inIndex = atom.IndexOf(InOperator, StringComparison.Ordinal);
                if (inIndex > 0)
                {
                    string refName = atom.Substring(0, inIndex).Trim();
                    string tail = atom.Substring(inIndex + InOperator.Length).Trim();
                    if (!tail.EndsWith("]", StringComparison.Ordinal))
                    {
                        error = "in 子句缺右括号：" + atom;
                        return false;
                    }
                    string inner = tail.Substring(0, tail.Length - 1);
                    string[] values = inner.Split(',');
                    ResolvedRef target;
                    if (!ResolveRef(ownerLayer, refName, out target, out error)) return false;
                    for (int v = 0; v < values.Length; v++)
                    {
                        if (!CheckValueMembership(target, values[v].Trim(), out error)) return false;
                    }
                    continue;
                }
                int neIndex = atom.IndexOf("!=", StringComparison.Ordinal);
                if (neIndex > 0)
                {
                    if (!CheckAtomSyntax(ownerLayer, atom.Substring(0, neIndex).Trim(), atom.Substring(neIndex + 2).Trim(), out error))
                        return false;
                    continue;
                }
                int eqIndex = atom.IndexOf('=');
                if (eqIndex <= 0)
                {
                    error = "不可解析原子：" + atom;
                    return false;
                }
                if (!CheckAtomSyntax(ownerLayer, atom.Substring(0, eqIndex).Trim(), atom.Substring(eqIndex + 1).Trim(), out error))
                    return false;
            }
            return true;
        }

        private static bool CheckAtomSyntax(string ownerLayer, string refName, string literal, out string error)
        {
            ResolvedRef target;
            if (!ResolveRef(ownerLayer, refName, out target, out error)) return false;
            return CheckValueMembership(target, literal, out error);
        }

        private static bool CheckValueMembership(ResolvedRef target, string literal, out string error)
        {
            error = null;
            if (string.IsNullOrEmpty(literal))
            {
                error = "条件值为空";
                return false;
            }
            if (string.Equals(literal, LiteralSet, StringComparison.Ordinal)) return true;
            if (string.Equals(literal, LiteralUnset, StringComparison.Ordinal)) return true;
            double number;
            if (TryParseNumber(literal, out number)) return true;

            ForgeFieldMeta meta = MetaField(target.Layer, target.Field);
            if (meta == null)
            {
                error = "引用字段不存在：" + target.Layer + "/" + target.Field;
                return false;
            }
            if (meta.Control != ForgeControlKind.Select)
            {
                error = "非 Select 字段出现符号比较：" + target.Layer + "/" + target.Field + " = " + literal;
                return false;
            }
            for (int i = 0; i < meta.EnumValues.Length; i++)
            {
                if (string.Equals(meta.EnumValues[i].Wire, literal, StringComparison.Ordinal)) return true;
            }
            error = "引用的枚举值不存在：" + target.Layer + "/" + target.Field + " = " + literal;
            return false;
        }

        /// <summary>
        /// 层级显示约定（S3）：common 恒显示；passive 层仅被动；target / trigger / delivery.* 仅主动；
        /// effect.* 需主动 + 当前选中块 kind 门控（未选时按缺省 damage）。
        /// </summary>
        public static bool IsLayerVisible(string layer, ForgeVisibleContext context)
        {
            if (string.IsNullOrEmpty(layer)) return false;
            string type = context == null ? "active" : (context.Get(ForgeFieldMetaTable.LayerCommon, "type") ?? "active");
            bool active = string.Equals(type, "active", StringComparison.Ordinal);
            bool passive = string.Equals(type, "passive", StringComparison.Ordinal);

            if (string.Equals(layer, ForgeFieldMetaTable.LayerCommon, StringComparison.Ordinal)) return true;
            if (string.Equals(layer, ForgeFieldMetaTable.LayerPassive, StringComparison.Ordinal)) return passive;
            if (!active) return false;

            if (!layer.StartsWith("effect.", StringComparison.Ordinal)) return true;
            if (string.Equals(layer, ForgeFieldMetaTable.LayerEffectCommon, StringComparison.Ordinal)) return true;

            string kind = context == null ? null : context.Get(ForgeFieldMetaTable.LayerEffectCommon, "kind");
            if (string.IsNullOrEmpty(kind)) kind = "damage";   // meta 缺省 effect.common.kind = damage
            return string.Equals(layer, "effect." + kind, StringComparison.Ordinal);
        }

        /// <summary>meta 表内全部非空 VisibleWhen 表达式（声明序去重；供文档/计数锁用）。</summary>
        public static List<string> DistinctExpressions()
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var list = new List<string>();
            IReadOnlyList<ForgeFieldMeta> all = ForgeFieldMetaTable.All;
            for (int i = 0; i < all.Count; i++)
            {
                string when = all[i].VisibleWhen;
                if (when == null) continue;
                if (seen.Add(when)) list.Add(when);
            }
            return list;
        }

        /// <summary>
        /// 全表体检：每条非空条件按自身层解析成功（返回失败条数=0 才绿；失败明细写 <paramref name="failures"/>）。
        /// </summary>
        public static int ValidateTable(out List<string> failures)
        {
            failures = new List<string>();
            IReadOnlyList<ForgeFieldMeta> all = ForgeFieldMetaTable.All;
            for (int i = 0; i < all.Count; i++)
            {
                string when = all[i].VisibleWhen;
                if (when == null) continue;
                string error;
                if (!CheckSyntax(all[i].Layer, when, out error))
                {
                    failures.Add(all[i].Layer + "/" + all[i].Field + "：" + error);
                }
            }
            return failures.Count;
        }

        private static ForgeFieldMeta MetaField(string layer, string field)
        {
            IReadOnlyList<ForgeFieldMeta> all = ForgeFieldMetaTable.All;
            for (int i = 0; i < all.Count; i++)
            {
                if (string.Equals(all[i].Layer, layer, StringComparison.Ordinal)
                    && string.Equals(all[i].Field, field, StringComparison.Ordinal))
                {
                    return all[i];
                }
            }
            return null;
        }

        private static bool TryParseNumber(string text, out double value)
        {
            value = 0;
            if (string.IsNullOrEmpty(text)) return false;
            return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        }
    }
}
