using System;
using System.Collections.Generic;
using System.Text;
using DouluoDalu;

namespace DouluoDalu.ComboSweep
{
    /// <summary>L5 的「多值枚举维度」（= ForgeFieldMetaTable 里 Control=Select 且 EnumValues 非空的 37 个字段）。</summary>
    public sealed class EnumDim
    {
        public string Layer;
        public string Field;
        public List<string> Values;
        public bool IsBlockLayer;
        public string BlockKind;
        public string Id { get { return Layer + "/" + Field; } }
    }

    public sealed class L5Coverage
    {
        public List<EnumDim> Dims = new List<EnumDim>();
        public List<ComboCase> Cases = new List<ComboCase>();
        public int TotalValuePairs;
        public int ReachablePairs;
        public int UnreachablePairs;
        public int CoveredPairs;
        public int CoveredPairsNotReachable;
        public int ReachablePairsNotCovered;
        public readonly Dictionary<string, int> UnreachableReasons = new Dictionary<string, int>(StringComparer.Ordinal);
        public readonly List<string> UnreachableSamples = new List<string>();
    }

    /// <summary>
    /// L5 跨层两两覆盖（pairwise）：对 37 个多值枚举维度的「任意两维 × 任意取值配对」按 visible_when 可达性求解；
    /// 不可达的配对不伪造（如实计 unreachable+原因）；每条可达配对由其求解出的组合覆盖（自实现、确定性、无第三方包）。
    /// </summary>
    public static class L5
    {
        private static readonly string[] AndSep = { "&&" };

        public static List<EnumDim> Dims()
        {
            var dims = new List<EnumDim>();
            foreach (ForgeFieldMeta m in ForgeFieldMetaTable.All)
            {
                if (m.Control != ForgeControlKind.Select) continue;
                if (m.EnumValues == null || m.EnumValues.Length == 0) continue;
                List<string> vals = Enumerate.ValuesOf(m, m.Layer, null);
                if (vals.Count < 2) continue;
                var d = new EnumDim { Layer = m.Layer, Field = m.Field, Values = vals };
                if (m.Layer.StartsWith("effect.", StringComparison.Ordinal)
                    && !string.Equals(m.Layer, ForgeFieldMetaTable.LayerEffectCommon, StringComparison.Ordinal))
                {
                    string k = m.Layer.Substring("effect.".Length);
                    if (!string.Equals(k, "dash", StringComparison.Ordinal))
                    {
                        d.IsBlockLayer = true;
                        d.BlockKind = k;
                    }
                }
                dims.Add(d);
            }
            return dims;
        }

        // ============================================================================================
        // 求解器状态
        // ============================================================================================

        private sealed class Ctx
        {
            public string Type = "active";
            public bool TypeSet;
            public string Target = "enemy_front_single";
            public bool TargetSet;
            public string Trigger = "instant";
            public bool TriggerSet;
            public string Delivery = "instant";
            public bool DeliverySet;
            public readonly List<string> BlockKinds = new List<string>();
            public readonly Dictionary<string, string> LayerFields = new Dictionary<string, string>(StringComparer.Ordinal); // "layer/field" → 值
            public readonly Dictionary<string, string> BlockFields = new Dictionary<string, string>(StringComparer.Ordinal); // "kind/field" → 值
            public string Timing;
            public bool TimingSet;

            public Ctx Clone()
            {
                var c = new Ctx
                {
                    Type = Type, TypeSet = TypeSet, Target = Target, TargetSet = TargetSet,
                    Trigger = Trigger, TriggerSet = TriggerSet, Delivery = Delivery, DeliverySet = DeliverySet,
                    Timing = Timing, TimingSet = TimingSet
                };
                c.BlockKinds.AddRange(BlockKinds);
                foreach (KeyValuePair<string, string> kv in LayerFields) c.LayerFields[kv.Key] = kv.Value;
                foreach (KeyValuePair<string, string> kv in BlockFields) c.BlockFields[kv.Key] = kv.Value;
                return c;
            }
        }

        private static bool SetOnce(Dictionary<string, string> dict, string key, string value, out string conflict)
        {
            conflict = null;
            string cur;
            if (dict.TryGetValue(key, out cur))
            {
                if (!string.Equals(cur, value, StringComparison.Ordinal))
                {
                    conflict = "conflict:" + key + "(" + cur + " vs " + value + ")";
                    return false;
                }
                return true;
            }
            dict[key] = value;
            return true;
        }

        private static bool RequireDelivery(Ctx c, string value, out string conflict)
        {
            conflict = null;
            if (c.DeliverySet && !string.Equals(c.Delivery, value, StringComparison.Ordinal))
            {
                conflict = "conflict:delivery(" + c.Delivery + " vs " + value + ")";
                return false;
            }
            c.Delivery = value;
            c.DeliverySet = true;
            return true;
        }

        /// <summary>把 (layer, field, value) 写入求解器状态（含层适用性/互斥判定）。</summary>
        private static bool SetField(Ctx c, string layer, string field, string value, out string conflict)
        {
            conflict = null;
            if (string.Equals(layer, ForgeFieldMetaTable.LayerCommon, StringComparison.Ordinal)
                && string.Equals(field, "type", StringComparison.Ordinal))
            {
                if (!string.Equals(value, "active", StringComparison.Ordinal) && !string.Equals(value, "passive", StringComparison.Ordinal))
                {
                    conflict = "bad type " + value;
                    return false;
                }
                if (c.TypeSet && !string.Equals(c.Type, value, StringComparison.Ordinal))
                {
                    conflict = "conflict:type(" + c.Type + " vs " + value + ")";
                    return false;
                }
                c.Type = value;
                c.TypeSet = true;
                return true;
            }
            if (string.Equals(layer, ForgeFieldMetaTable.LayerTarget, StringComparison.Ordinal)
                && string.Equals(field, "kind", StringComparison.Ordinal))
            {
                if (string.Equals(c.Type, "passive", StringComparison.Ordinal)) { conflict = "conflict:target-on-passive"; return false; }
                if (c.TargetSet && !string.Equals(c.Target, value, StringComparison.Ordinal))
                {
                    conflict = "conflict:target(" + c.Target + " vs " + value + ")";
                    return false;
                }
                c.Target = value;
                c.TargetSet = true;
                return true;
            }
            if (string.Equals(layer, ForgeFieldMetaTable.LayerTrigger, StringComparison.Ordinal)
                && string.Equals(field, "kind", StringComparison.Ordinal))
            {
                if (string.Equals(c.Type, "passive", StringComparison.Ordinal)) { conflict = "conflict:trigger-on-passive"; return false; }
                if (c.TriggerSet && !string.Equals(c.Trigger, value, StringComparison.Ordinal))
                {
                    conflict = "conflict:trigger(" + c.Trigger + " vs " + value + ")";
                    return false;
                }
                c.Trigger = value;
                c.TriggerSet = true;
                return true;
            }
            if (string.Equals(layer, ForgeFieldMetaTable.LayerDeliveryCommon, StringComparison.Ordinal)
                && string.Equals(field, "kind", StringComparison.Ordinal))
            {
                if (string.Equals(c.Type, "passive", StringComparison.Ordinal)) { conflict = "conflict:delivery-on-passive"; return false; }
                return RequireDelivery(c, value, out conflict);
            }
            if (string.Equals(layer, ForgeFieldMetaTable.LayerEffectCommon, StringComparison.Ordinal)
                && string.Equals(field, "kind", StringComparison.Ordinal))
            {
                if (string.Equals(c.Type, "passive", StringComparison.Ordinal)) { conflict = "conflict:effect-on-passive"; return false; }
                if (!c.BlockKinds.Contains(value)) c.BlockKinds.Add(value);
                return true;
            }
            if (string.Equals(layer, ForgeFieldMetaTable.LayerEffectCommon, StringComparison.Ordinal)
                && string.Equals(field, "timing", StringComparison.Ordinal))
            {
                if (string.Equals(c.Type, "passive", StringComparison.Ordinal)) { conflict = "conflict:timing-on-passive"; return false; }
                if (!RequireDelivery(c, "persistent_zone", out conflict)) return false;
                if (c.TimingSet && !string.Equals(c.Timing, value, StringComparison.Ordinal))
                {
                    conflict = "conflict:timing(" + c.Timing + " vs " + value + ")";
                    return false;
                }
                c.Timing = value;
                c.TimingSet = true;
                return true;
            }
            if (string.Equals(layer, ForgeFieldMetaTable.LayerPassive, StringComparison.Ordinal))
            {
                if (c.TypeSet && !string.Equals(c.Type, "passive", StringComparison.Ordinal))
                {
                    conflict = "conflict:passive-field-on-active";
                    return false;
                }
                c.Type = "passive";
                c.TypeSet = true;
                return SetOnce(c.LayerFields, layer + "/" + field, value, out conflict);
            }
            if (layer.StartsWith("effect.", StringComparison.Ordinal)
                && !string.Equals(layer, ForgeFieldMetaTable.LayerEffectCommon, StringComparison.Ordinal))
            {
                if (string.Equals(c.Type, "passive", StringComparison.Ordinal)) { conflict = "conflict:effect-layer-on-passive"; return false; }
                string k = layer.Substring("effect.".Length);
                if (string.Equals(k, "dash", StringComparison.Ordinal))
                {
                    // 面板把 effect.dash 当「自身位移」子层渲染（ForgePanelLayerNav.DeliverySublayerOf：dash_move ⇒ effect.dash）
                    if (!RequireDelivery(c, "dash_move", out conflict)) return false;
                    return SetOnce(c.LayerFields, layer + "/" + field, value, out conflict);
                }
                if (!c.BlockKinds.Contains(k)) c.BlockKinds.Add(k);
                return SetOnce(c.BlockFields, k + "/" + field, value, out conflict);
            }
            if (string.Equals(layer, ForgeFieldMetaTable.LayerDeliveryProjectile, StringComparison.Ordinal))
            {
                if (string.Equals(c.Type, "passive", StringComparison.Ordinal)) { conflict = "conflict:projectile-on-passive"; return false; }
                if (!RequireDelivery(c, "projectile", out conflict)) return false;
                return SetOnce(c.LayerFields, layer + "/" + field, value, out conflict);
            }
            if (string.Equals(layer, ForgeFieldMetaTable.LayerDeliveryZone, StringComparison.Ordinal))
            {
                if (string.Equals(c.Type, "passive", StringComparison.Ordinal)) { conflict = "conflict:zone-on-passive"; return false; }
                if (!RequireDelivery(c, "persistent_zone", out conflict)) return false;
                return SetOnce(c.LayerFields, layer + "/" + field, value, out conflict);
            }
            if (string.Equals(layer, ForgeFieldMetaTable.LayerDeliveryChain, StringComparison.Ordinal))
            {
                if (string.Equals(c.Type, "passive", StringComparison.Ordinal)) { conflict = "conflict:chain-on-passive"; return false; }
                if (!RequireDelivery(c, "chain_jump", out conflict)) return false;
                return SetOnce(c.LayerFields, layer + "/" + field, value, out conflict);
            }
            if (string.Equals(layer, ForgeFieldMetaTable.LayerTarget, StringComparison.Ordinal)
                || string.Equals(layer, ForgeFieldMetaTable.LayerTrigger, StringComparison.Ordinal)
                || string.Equals(layer, ForgeFieldMetaTable.LayerDeliveryCommon, StringComparison.Ordinal)
                || string.Equals(layer, ForgeFieldMetaTable.LayerCommon, StringComparison.Ordinal))
            {
                if (string.Equals(c.Type, "passive", StringComparison.Ordinal)) { conflict = "conflict:active-layer-on-passive"; return false; }
                return SetOnce(c.LayerFields, layer + "/" + field, value, out conflict);
            }
            conflict = "unknown-layer:" + layer;
            return false;
        }

        // ============================================================================================
        // visible_when 求解（原子语法与 ForgeVisibleWhenEvaluator 一致：&& 分隔；`=` / `!=` / ` in [...]`；
        // 字面量支持 set / unset）
        // ============================================================================================

        private static void ResolveRef(string ownerLayer, string refName, out string refLayer, out string refField)
        {
            refLayer = ownerLayer;
            refField = refName;
            string bestLayer = null;
            string bestField = null;
            int bestLen = -1;
            IReadOnlyList<string> layers = ForgeFieldMetaTable.LayerNames;
            for (int i = 0; i < layers.Count; i++)
            {
                string prefix = layers[i] + ".";
                if (refName.Length <= prefix.Length) continue;
                if (!refName.StartsWith(prefix, StringComparison.Ordinal)) continue;
                if (layers[i].Length <= bestLen) continue;
                string f = refName.Substring(prefix.Length);
                if (Enumerate.Meta(layers[i], f) == null) continue;
                bestLayer = layers[i];
                bestField = f;
                bestLen = layers[i].Length;
            }
            if (bestLayer != null)
            {
                refLayer = bestLayer;
                refField = bestField;
            }
        }

        private static string EffectiveValue(Ctx c, string layer, string field)
        {
            if (string.Equals(layer, ForgeFieldMetaTable.LayerCommon, StringComparison.Ordinal) && string.Equals(field, "type", StringComparison.Ordinal)) return c.Type;
            if (string.Equals(layer, ForgeFieldMetaTable.LayerTarget, StringComparison.Ordinal) && string.Equals(field, "kind", StringComparison.Ordinal)) return c.Target;
            if (string.Equals(layer, ForgeFieldMetaTable.LayerTrigger, StringComparison.Ordinal) && string.Equals(field, "kind", StringComparison.Ordinal)) return c.Trigger;
            if (string.Equals(layer, ForgeFieldMetaTable.LayerDeliveryCommon, StringComparison.Ordinal) && string.Equals(field, "kind", StringComparison.Ordinal)) return c.Delivery;
            string v;
            if (c.LayerFields.TryGetValue(layer + "/" + field, out v)) return v;
            ForgeFieldMeta m = Enumerate.Meta(layer, field);
            if (m != null && m.Default != null) return m.Default;
            return "";
        }

        private static bool SatisfyConditions(Ctx c, string layer, string field, HashSet<string> stack, out string reason)
        {
            reason = null;
            ForgeFieldMeta m = Enumerate.Meta(layer, field);
            if (m == null || string.IsNullOrEmpty(m.VisibleWhen)) return true;
            string[] atoms = m.VisibleWhen.Split(AndSep, StringSplitOptions.None);
            for (int i = 0; i < atoms.Length; i++)
            {
                if (!SatisfyAtom(c, layer, atoms[i].Trim(), stack, out reason)) return false;
            }
            return true;
        }

        private static bool SatisfyAtom(Ctx c, string ownerLayer, string atom, HashSet<string> stack, out string reason)
        {
            reason = null;
            int inIdx = atom.IndexOf(" in [", StringComparison.Ordinal);
            if (inIdx > 0)
            {
                string refName0 = atom.Substring(0, inIdx).Trim();
                string tail = atom.Substring(inIdx + 5).Trim();
                if (!tail.EndsWith("]", StringComparison.Ordinal)) { reason = "bad in-atom " + atom; return false; }
                string inner = tail.Substring(0, tail.Length - 1);
                string[] vals = inner.Length == 0 ? new string[0] : inner.Split(',');
                string lastReason = "empty in-atom";
                for (int i = 0; i < vals.Length; i++)
                {
                    Ctx cc = c.Clone();
                    string r;
                    if (SatisfyCompare(cc, ownerLayer, refName0, "=", vals[i].Trim(), stack, out r))
                    {
                        CopyCtx(cc, c);
                        return true;
                    }
                    lastReason = r;
                }
                reason = "in-atom unsatisfiable(" + lastReason + ")";
                return false;
            }
            int neIdx = atom.IndexOf("!=", StringComparison.Ordinal);
            if (neIdx > 0)
            {
                return SatisfyCompare(c, ownerLayer, atom.Substring(0, neIdx).Trim(), "!=", atom.Substring(neIdx + 2).Trim(), stack, out reason);
            }
            int eqIdx = atom.IndexOf('=');
            if (eqIdx > 0)
            {
                return SatisfyCompare(c, ownerLayer, atom.Substring(0, eqIdx).Trim(), "=", atom.Substring(eqIdx + 1).Trim(), stack, out reason);
            }
            reason = "unparsable atom " + atom;
            return false;
        }

        private static void CopyCtx(Ctx from, Ctx to)
        {
            to.Type = from.Type; to.TypeSet = from.TypeSet;
            to.Target = from.Target; to.TargetSet = from.TargetSet;
            to.Trigger = from.Trigger; to.TriggerSet = from.TriggerSet;
            to.Delivery = from.Delivery; to.DeliverySet = from.DeliverySet;
            to.Timing = from.Timing; to.TimingSet = from.TimingSet;
            to.BlockKinds.Clear();
            to.BlockKinds.AddRange(from.BlockKinds);
            to.LayerFields.Clear();
            foreach (KeyValuePair<string, string> kv in from.LayerFields) to.LayerFields[kv.Key] = kv.Value;
            to.BlockFields.Clear();
            foreach (KeyValuePair<string, string> kv in from.BlockFields) to.BlockFields[kv.Key] = kv.Value;
        }

        private static bool SatisfyCompare(Ctx c, string ownerLayer, string refName, string op, string literal,
                                           HashSet<string> stack, out string reason)
        {
            reason = null;
            string refLayer;
            string refField;
            ResolveRef(ownerLayer, refName, out refLayer, out refField);
            if (Enumerate.Meta(refLayer, refField) == null)
            {
                reason = "unknown-ref:" + refName;
                return false;
            }
            if (op == "!=")
            {
                string cur = EffectiveValue(c, refLayer, refField);
                if (!string.Equals(cur, literal, StringComparison.Ordinal)) return true;
                // 需要一个 != literal 的值：枚举值里挑第一个
                ForgeFieldMeta m = Enumerate.Meta(refLayer, refField);
                List<string> vals = Enumerate.ValuesOf(m, refLayer, null);
                for (int i = 0; i < vals.Count; i++)
                {
                    if (string.Equals(vals[i], literal, StringComparison.Ordinal)) continue;
                    if (vals[i].Length == 0) continue;
                    string r2;
                    if (SetField(c, refLayer, refField, vals[i], out r2)) return true;
                }
                reason = "cannot-satisfy:!=" + refName + "=" + literal;
                return false;
            }
            // op == "="
            if (string.Equals(literal, "unset", StringComparison.Ordinal))
            {
                string cur = EffectiveValue(c, refLayer, refField);
                if (cur.Length == 0) return true;
                reason = "conflict:need-unset:" + refLayer + "/" + refField + "(=" + cur + ")";
                return false;
            }
            if (string.Equals(literal, "set", StringComparison.Ordinal))
            {
                string cur = EffectiveValue(c, refLayer, refField);
                if (cur.Length > 0) return true;
                ForgeFieldMeta m = Enumerate.Meta(refLayer, refField);
                List<string> vals = Enumerate.ValuesOf(m, refLayer, null);
                for (int i = 0; i < vals.Count; i++)
                {
                    if (vals[i].Length == 0) continue;
                    string r2;
                    if (SetField(c, refLayer, refField, vals[i], out r2)) return true;
                }
                reason = "cannot-satisfy:set:" + refName;
                return false;
            }
            string conflict;
            if (!SetField(c, refLayer, refField, literal, out conflict)) { reason = conflict; return false; }
            // 递归满足该门控字段自身的 VisibleWhen（例如 guide_orbit 的 channel_hold 前置）
            string key = refLayer + "/" + refField;
            if (!stack.Contains(key))
            {
                stack.Add(key);
                string r3;
                bool ok = SatisfyConditions(c, refLayer, refField, stack, out r3);
                stack.Remove(key);
                if (!ok) { reason = r3; return false; }
            }
            return true;
        }

        // ============================================================================================
        // 单对求解 → 组合
        // ============================================================================================

        private static bool TrySolve(EnumDim d1, string v1, EnumDim d2, string v2, out ComboCase result, out string reason)
        {
            result = null;
            reason = null;
            var c = new Ctx();
            string r;
            var stack = new HashSet<string>(StringComparer.Ordinal);
            if (!SatisfyConditions(c, d1.Layer, d1.Field, stack, out r)) { reason = r; return false; }
            if (!SatisfyConditions(c, d2.Layer, d2.Field, stack, out r)) { reason = r; return false; }
            if (!SetField(c, d1.Layer, d1.Field, v1, out r)) { reason = r; return false; }
            if (!SetField(c, d2.Layer, d2.Field, v2, out r)) { reason = r; return false; }
            // 再次核对两条 dim 自己的条件（SetField 后语义不变，双保险）
            return BuildCase(c, d1, v1, d2, v2, out result, out reason);
        }

        private static int KindOrder(string kind)
        {
            List<string> wires = Enumerate.EffectKindWires();
            for (int i = 0; i < wires.Count; i++) if (string.Equals(wires[i], kind, StringComparison.Ordinal)) return i;
            return 999;
        }

        private static bool BuildCase(Ctx c, EnumDim d1, string v1, EnumDim d2, string v2, out ComboCase cc, out string reason)
        {
            cc = null;
            reason = null;
            if (string.Equals(c.Type, "passive", StringComparison.Ordinal))
            {
                // 被动分支：没有 target/trigger/delivery/effect 块；只有 passive.trigger / passive.effects.stat（+ common.type=passive）
                string trigger = null;
                string stat = null;
                foreach (KeyValuePair<string, string> kv in c.LayerFields)
                {
                    if (string.Equals(kv.Key, ForgeFieldMetaTable.LayerPassive + "/trigger", StringComparison.Ordinal)) trigger = kv.Value;
                    else if (string.Equals(kv.Key, ForgeFieldMetaTable.LayerPassive + "/effects.stat", StringComparison.Ordinal)) stat = kv.Value;
                }
                if (trigger == null) trigger = "none";
                if (stat == null)
                {
                    ForgeFieldMeta sm = Enumerate.Meta(ForgeFieldMetaTable.LayerPassive, "effects.stat");
                    stat = sm != null && sm.Default != null && sm.Default.Length > 0 ? sm.Default : "damage_pct";
                }
                var pc = new ComboCase
                {
                    LayerTag = "L5",
                    BranchLabel = "L5:passive",
                    Passive = true,
                    PassiveTrigger = trigger,
                    PassiveStat = stat,
                    Effect = stat
                };
                pc.Key = "L5|passive|trigger=" + trigger + "|stat=" + stat + "|type=" + c.Type;
                BuildResult pbr = SweepOps.Build(pc);
                if (!pbr.Reached) { reason = "write_refused:" + (pbr.Failures.Count > 0 ? pbr.Failures[0] : "readback"); return false; }
                if (!DimCheck(pbr.Def, pc, d1, v1, out reason)) return false;
                if (!DimCheck(pbr.Def, pc, d2, v2, out reason)) return false;
                cc = pc;
                return true;
            }

            // 主动分支
            var blockKinds = new List<string>(c.BlockKinds);
            if (blockKinds.Count == 0) blockKinds.Add("damage");
            // 去重 + 按 EffectKindWires 声明序排序（确定性）
            var seenKinds = new HashSet<string>(StringComparer.Ordinal);
            var ordered = new List<string>();
            for (int i = 0; i < blockKinds.Count; i++)
            {
                if (seenKinds.Add(blockKinds[i])) ordered.Add(blockKinds[i]);
            }
            ordered.Sort(delegate (string a, string b)
            {
                int oa = KindOrder(a); int ob = KindOrder(b);
                if (oa != ob) return oa.CompareTo(ob);
                return string.CompareOrdinal(a, b);
            });

            var caseObj = new ComboCase
            {
                LayerTag = "L5",
                BranchLabel = "L5:active",
                Target = c.Target,
                Trigger = c.Trigger,
                Delivery = c.Delivery,
                Effect = ordered.Count > 0 ? ordered[0] : ""
            };
            for (int i = 0; i < ordered.Count; i++)
            {
                string kind = ordered[i];
                var blk = new BlockSpec(kind);
                // 块内字段：按字段名排序，确定性
                var fkeys = new List<string>();
                string prefix = kind + "/";
                foreach (KeyValuePair<string, string> kv in c.BlockFields)
                {
                    if (kv.Key.StartsWith(prefix, StringComparison.Ordinal)) fkeys.Add(kv.Key);
                }
                fkeys.Sort(StringComparer.Ordinal);
                for (int j = 0; j < fkeys.Count; j++)
                {
                    string f = fkeys[j].Substring(prefix.Length);
                    blk.Fields.Add(new Assign("effect." + kind, f, c.BlockFields[fkeys[j]]));
                }
                caseObj.Blocks.Add(blk);
            }
            if (c.TimingSet) caseObj.Blocks[0].Timing = c.Timing;

            // 层内额外字段（非块层）：按 layer 声明序 + field 排序
            var lkeys = new List<string>(c.LayerFields.Keys);
            lkeys.Sort(StringComparer.Ordinal);
            for (int i = 0; i < lkeys.Count; i++)
            {
                int slash = lkeys[i].IndexOf('/');
                string layer = lkeys[i].Substring(0, slash);
                string field = lkeys[i].Substring(slash + 1);
                caseObj.Extras.Add(new Assign(layer, field, c.LayerFields[lkeys[i]]));
            }

            var kb = new StringBuilder();
            kb.Append("L5|").Append(c.Target).Append('|').Append(c.Trigger).Append('|').Append(c.Delivery).Append('|');
            for (int i = 0; i < caseObj.Blocks.Count; i++) kb.Append(i == 0 ? "" : "+").Append(caseObj.Blocks[i].Describe());
            for (int i = 0; i < lkeys.Count; i++)
            {
                kb.Append('|').Append(lkeys[i]).Append('=').Append(c.LayerFields[lkeys[i]]);
            }
            caseObj.Key = kb.ToString();

            BuildResult br = SweepOps.Build(caseObj);
            if (!br.Reached) { reason = "write_refused:" + (br.Failures.Count > 0 ? br.Failures[0] : "readback"); return false; }
            if (!DimCheck(br.Def, caseObj, d1, v1, out reason)) return false;
            if (!DimCheck(br.Def, caseObj, d2, v2, out reason)) return false;
            cc = caseObj;
            return true;
        }

        /// <summary>独立校验：该 dim 的取值真的落在构造出来的 def 上且该字段在其层里可见（层适用性也算）。</summary>
        private static bool DimCheck(SkillDefV3 def, ComboCase c, EnumDim d, string v, out string reason)
        {
            reason = null;
            if (string.Equals(d.Layer, ForgeFieldMetaTable.LayerCommon, StringComparison.Ordinal)
                && string.Equals(d.Field, "type", StringComparison.Ordinal))
            {
                bool passive = def.Kind == SkillDefKind.Passive;
                if (passive != string.Equals(v, "passive", StringComparison.Ordinal))
                {
                    reason = "dimcheck:type(" + v + ")";
                    return false;
                }
                return true;
            }
            if (string.Equals(d.Layer, ForgeFieldMetaTable.LayerEffectCommon, StringComparison.Ordinal)
                && string.Equals(d.Field, "kind", StringComparison.Ordinal))
            {
                if (!EffectKindPresent(def, v)) { reason = "dimcheck:effect-kind(" + v + ")"; return false; }
                return true;
            }
            if (string.Equals(d.Layer, ForgeFieldMetaTable.LayerEffectCommon, StringComparison.Ordinal)
                && string.Equals(d.Field, "timing", StringComparison.Ordinal))
            {
                if (def.Payloads == null || def.Payloads.Count == 0 || !string.Equals(def.Payloads[0].Timing, v, StringComparison.Ordinal))
                {
                    reason = "dimcheck:timing(" + v + ")";
                    return false;
                }
                return true;
            }
            if (string.Equals(d.Layer, ForgeFieldMetaTable.LayerPassive, StringComparison.Ordinal))
            {
                if (def.Kind != SkillDefKind.Passive) { reason = "dimcheck:passive-kind"; return false; }
                if (string.Equals(d.Field, "trigger", StringComparison.Ordinal))
                {
                    if (!string.Equals(SkillV2Enums.ToWire(def.PassiveTrigger), v, StringComparison.Ordinal)) { reason = "dimcheck:passive-trigger"; return false; }
                }
                else if (string.Equals(d.Field, "effects.stat", StringComparison.Ordinal))
                {
                    if (def.PassiveEffects == null || !def.PassiveEffects.ContainsKey(v)) { reason = "dimcheck:passive-stat(" + v + ")"; return false; }
                }
                return true;
            }
            // 有效层适用性
            if (d.Layer.StartsWith("effect.", StringComparison.Ordinal))
            {
                if (string.Equals(d.Layer, "effect.dash", StringComparison.Ordinal))
                {
                    if (!string.Equals(ForgePanelLayerMap.ResolveDeliveryKind(def), "dash_move", StringComparison.Ordinal))
                    {
                        reason = "dimcheck:dash-layer-delivery";
                        return false;
                    }
                }
                else if (d.IsBlockLayer)
                {
                    if (!EffectKindPresent(def, d.BlockKind)) { reason = "dimcheck:block-kind(" + d.BlockKind + ")"; return false; }
                }
            }
            if (def.Kind != SkillDefKind.Active) { reason = "dimcheck:active-required"; return false; }
            List<ForgeFieldMeta> vis = ForgePanelLayerNav.FieldsOf(def, d.Layer);
            for (int i = 0; i < vis.Count; i++)
            {
                if (string.Equals(vis[i].Field, d.Field, StringComparison.Ordinal)) return true;
            }
            reason = "dimcheck:not-visible(" + d.Id + "=" + v + ")";
            return false;
        }

        private static bool EffectKindPresent(SkillDefV3 def, string kind)
        {
            if (def.Payloads != null)
            {
                for (int i = 0; i < def.Payloads.Count; i++)
                {
                    if (string.Equals(SkillV2Enums.ToWire(def.Payloads[i].Kind), kind, StringComparison.Ordinal)) return true;
                }
            }
            if (string.Equals(kind, "damage", StringComparison.Ordinal)
                && def.Empower != null && def.Empower.AttackPayload != null
                && def.Empower.AttackPayload.Kind == SkillPayloadKind.LaunchProjectile) return true; // empower×projectile 逆合成
            return false;
        }

        // ============================================================================================
        // 全量 pairwise 构建 + 自证
        // ============================================================================================

        public static L5Coverage BuildAll()
        {
            var cov = new L5Coverage();
            cov.Dims = Dims();
            var caseByKey = new Dictionary<string, ComboCase>(StringComparer.Ordinal);
            var reachable = new HashSet<string>(StringComparer.Ordinal);
            var reachableList = new List<string>();
            int n = cov.Dims.Count;
            for (int i = 0; i < n; i++)
            {
                for (int j = i + 1; j < n; j++)
                {
                    EnumDim d1 = cov.Dims[i];
                    EnumDim d2 = cov.Dims[j];
                    for (int a = 0; a < d1.Values.Count; a++)
                    {
                        for (int b = 0; b < d2.Values.Count; b++)
                        {
                            cov.TotalValuePairs++;
                            string pk = i + ":" + a + "|" + j + ":" + b;
                            ComboCase cc;
                            string reason;
                            if (TrySolve(d1, d1.Values[a], d2, d2.Values[b], out cc, out reason))
                            {
                                cov.ReachablePairs++;
                                reachable.Add(pk);
                                reachableList.Add(pk);
                                if (!caseByKey.ContainsKey(cc.Key)) caseByKey[cc.Key] = cc;
                            }
                            else
                            {
                                cov.UnreachablePairs++;
                                string cat = Categorize(reason);
                                int cnt;
                                cov.UnreachableReasons.TryGetValue(cat, out cnt);
                                cov.UnreachableReasons[cat] = cnt + 1;
                                if (cov.UnreachableSamples.Count < 40 || (cat.StartsWith("dimcheck", StringComparison.Ordinal) && cov.UnreachableSamples.Count < 70))
                                    cov.UnreachableSamples.Add(d1.Id + "=" + d1.Values[a] + " × " + d2.Id + "=" + d2.Values[b] + " :: " + cat + " :: " + reason);
                            }
                        }
                    }
                }
            }
            // 去重后的候选组合（顺序：按 key 排序，确定性）
            var keys = new List<string>(caseByKey.Keys);
            keys.Sort(StringComparer.Ordinal);
            for (int i = 0; i < keys.Count; i++) cov.Cases.Add(caseByKey[keys[i]]);

            // 独立自证：从每条组合的显式赋值里倒推它覆盖的配对
            var covered = new HashSet<string>(StringComparer.Ordinal);
            for (int ci = 0; ci < cov.Cases.Count; ci++)
            {
                List<int> dimIdxs;
                List<string> vals;
                AssignedDims(cov.Cases[ci], cov.Dims, out dimIdxs, out vals);
                for (int x = 0; x < dimIdxs.Count; x++)
                {
                    for (int y = x + 1; y < dimIdxs.Count; y++)
                    {
                        int i0 = dimIdxs[x], i1 = dimIdxs[y];
                        if (i0 == i1) continue;
                        string v0 = vals[x], v1 = vals[y];
                        string pk = PairKey(cov.Dims, i0, v0, i1, v1);
                        if (pk != null) covered.Add(pk);
                    }
                }
            }
            cov.CoveredPairs = covered.Count;
            int notReachable = 0;
            foreach (string pk in covered) if (!reachable.Contains(pk)) notReachable++;
            cov.CoveredPairsNotReachable = notReachable;
            int notCovered = 0;
            for (int i = 0; i < reachableList.Count; i++) if (!covered.Contains(reachableList[i])) notCovered++;
            cov.ReachablePairsNotCovered = notCovered;
            return cov;
        }

        private static string PairKey(List<EnumDim> dims, int i0, string v0, int i1, string v1)
        {
            int ia = i0, ib = i1; string va = v0, vb = v1;
            if (ia > ib) { int ti = ia; ia = ib; ib = ti; string tv = va; va = vb; vb = tv; }
            int a0 = dims[ia].Values.IndexOf(va);
            int b0 = dims[ib].Values.IndexOf(vb);
            if (a0 < 0 || b0 < 0) return null;
            return ia + ":" + a0 + "|" + ib + ":" + b0;
        }

        /// <summary>从组合的显式赋值里取出它命中的 (dimIdx, value) 列表。</summary>
        private static void AssignedDims(ComboCase c, List<EnumDim> dims, out List<int> idxs, out List<string> vals)
        {
            idxs = new List<int>();
            vals = new List<string>();
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            var blockKinds = new List<string>();
            if (c.Passive)
            {
                map[ForgeFieldMetaTable.LayerCommon + "/type"] = "passive";
                if (!string.IsNullOrEmpty(c.PassiveTrigger)) map[ForgeFieldMetaTable.LayerPassive + "/trigger"] = c.PassiveTrigger;
                if (!string.IsNullOrEmpty(c.PassiveStat)) map[ForgeFieldMetaTable.LayerPassive + "/effects.stat"] = c.PassiveStat;
            }
            else
            {
                map[ForgeFieldMetaTable.LayerCommon + "/type"] = "active";
                if (!string.IsNullOrEmpty(c.Target)) map[ForgeFieldMetaTable.LayerTarget + "/kind"] = c.Target;
                if (!string.IsNullOrEmpty(c.Trigger)) map[ForgeFieldMetaTable.LayerTrigger + "/kind"] = c.Trigger;
                if (!string.IsNullOrEmpty(c.Delivery)) map[ForgeFieldMetaTable.LayerDeliveryCommon + "/kind"] = c.Delivery;
                for (int i = 0; i < c.Extras.Count; i++)
                    map[c.Extras[i].Layer + "/" + c.Extras[i].Field] = c.Extras[i].Value;
                for (int bi = 0; bi < c.Blocks.Count; bi++)
                {
                    BlockSpec blk = c.Blocks[bi];
                    blockKinds.Add(blk.Kind);
                    for (int k = 0; k < blk.Fields.Count; k++)
                        map[blk.Fields[k].Layer + "/" + blk.Fields[k].Field] = blk.Fields[k].Value;
                    if (!string.IsNullOrEmpty(blk.Timing))
                        map[ForgeFieldMetaTable.LayerEffectCommon + "/timing"] = blk.Timing;
                }
            }
            for (int i = 0; i < dims.Count; i++)
            {
                string v;
                if (map.TryGetValue(dims[i].Id, out v) && dims[i].Values.Contains(v))
                {
                    idxs.Add(i);
                    vals.Add(v);
                }
                if (string.Equals(dims[i].Id, ForgeFieldMetaTable.LayerEffectCommon + "/kind", StringComparison.Ordinal))
                {
                    for (int bk = 0; bk < blockKinds.Count; bk++)
                    {
                        if (!dims[i].Values.Contains(blockKinds[bk])) continue;
                        idxs.Add(i);
                        vals.Add(blockKinds[bk]);
                    }
                }
            }
        }

        private static string Categorize(string reason)
        {
            if (string.IsNullOrEmpty(reason)) return "unknown";
            if (reason.StartsWith("dimcheck:", StringComparison.Ordinal)) return reason;
            int cut = reason.IndexOf('(');
            int colon = reason.IndexOf(':');
            if (reason.StartsWith("conflict:", StringComparison.Ordinal))
            {
                // conflict:delivery(...) / conflict:target on passive? 等 → 取冒号后的类别头
                string rest = reason.Substring("conflict:".Length);
                int p = rest.IndexOf('(');
                int sp = rest.IndexOf('-');
                int e = rest.Length;
                if (p > 0) e = Math.Min(e, p);
                if (sp > 0) e = Math.Min(e, sp);
                return "conflict:" + rest.Substring(0, e);
            }
            if (reason.StartsWith("write_refused:", StringComparison.Ordinal))
            {
                string rest = reason.Substring("write_refused:".Length);
                int p = rest.IndexOf('(');
                return "write_refused:" + (p > 0 ? rest.Substring(0, p) : rest);
            }
            if (cut > 0) return reason.Substring(0, cut);
            if (colon > 0) return reason.Substring(0, colon);
            return reason;
        }
    }
}
