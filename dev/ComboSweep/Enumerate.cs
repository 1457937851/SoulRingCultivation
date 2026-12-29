using System;
using System.Collections.Generic;
using System.Text;
using DouluoDalu;

namespace DouluoDalu.ComboSweep
{
    /// <summary>三层组合用例枚举（全部取值真源来自 Core：ForgePanelLayerNav / ForgeFieldMetaTable / ForgeShapeCatalog / SkillV2Enums）。</summary>
    public static class Enumerate

    {
        // ---- 常用层名 ----
        public const string LCommon = ForgeFieldMetaTable.LayerCommon;
        public const string LTarget = ForgeFieldMetaTable.LayerTarget;
        public const string LTrigger = ForgeFieldMetaTable.LayerTrigger;
        public const string LDeliveryCommon = ForgeFieldMetaTable.LayerDeliveryCommon;
        public const string LProjectile = ForgeFieldMetaTable.LayerDeliveryProjectile;
        public const string LZone = ForgeFieldMetaTable.LayerDeliveryZone;
        public const string LChain = ForgeFieldMetaTable.LayerDeliveryChain;
        public const string LEffectCommon = ForgeFieldMetaTable.LayerEffectCommon;
        public const string LDash = ForgeFieldMetaTable.LayerEffectDash;
        public const string LPassive = ForgeFieldMetaTable.LayerPassive;

        public static readonly IReadOnlyList<string> Targets = ForgePanelLayerNav.AllowedTargetingKinds;
        public static readonly IReadOnlyList<string> Triggers = ForgePanelLayerNav.AllowedTriggerKinds;
        public static readonly IReadOnlyList<string> Deliveries = ForgePanelLayerNav.AllowedDeliveryKindSet;

        public static ForgeFieldMeta Meta(string layer, string field)
        {
            List<ForgeFieldMeta> list = ForgeFieldMetaTable.ForLayer(layer);
            for (int i = 0; i < list.Count; i++)
                if (string.Equals(list[i].Field, field, StringComparison.Ordinal)) return list[i];
            return null;
        }

        public static List<string> EffectKindWires()
        {
            ForgeFieldMeta m = Meta(LEffectCommon, "kind");
            var list = new List<string>();
            if (m != null) for (int i = 0; i < m.EnumValues.Length; i++) list.Add(m.EnumValues[i].Wire);
            return list;
        }

        public static List<string> TimingWires()
        {
            ForgeFieldMeta m = Meta(LEffectCommon, "timing");
            var list = new List<string>();
            if (m != null) for (int i = 0; i < m.EnumValues.Length; i++) list.Add(m.EnumValues[i].Wire);
            return list;
        }

        /// <summary>把 VisibleWhen 表达式切成标识符 token（用于识别「层内哪些字段被别人的条件引用」= 门控字段）。</summary>
        public static List<string> Tokens(string expr)
        {
            var toks = new List<string>();
            if (string.IsNullOrEmpty(expr)) return toks;
            var sb = new StringBuilder();
            for (int i = 0; i <= expr.Length; i++)
            {
                char ch = i < expr.Length ? expr[i] : ' ';
                bool ident = char.IsLetterOrDigit(ch) || ch == '_' || ch == '.';
                if (ident) { sb.Append(ch); continue; }
                if (sb.Length > 0)
                {
                    toks.Add(sb.ToString());
                    sb.Length = 0;
                }
            }
            return toks;
        }

        public static bool IsGateField(string layer, string field)
        {
            List<ForgeFieldMeta> list = ForgeFieldMetaTable.ForLayer(layer);
            for (int i = 0; i < list.Count; i++)
            {
                List<string> toks = Tokens(list[i].VisibleWhen);
                for (int j = 0; j < toks.Count; j++)
                {
                    string t = toks[j];
                    int dot = t.LastIndexOf('.');
                    string leaf = dot >= 0 ? t.Substring(dot + 1) : t;
                    if (string.Equals(leaf, field, StringComparison.Ordinal)) return true;
                }
            }
            return false;
        }

        /// <summary>某字段在给定 probe 定义下的可选值集合（meta 真源；Select/Toggle/CatalogRef）。</summary>
        public static List<string> ValuesOf(ForgeFieldMeta m, string layer, SkillDefV3 probeDef)
        {
            var vals = new List<string>();
            if (m == null) return vals;
            if (m.Control == ForgeControlKind.Toggle)
            {
                vals.Add("0");
                vals.Add("1");
                return vals;
            }
            if (m.Control == ForgeControlKind.Select && m.EnumValues != null && m.EnumValues.Length > 0)
            {
                for (int i = 0; i < m.EnumValues.Length; i++) vals.Add(m.EnumValues[i].Wire);
                if (m.Default != null)
                {
                    if (m.Default.Length == 0)
                    {
                        if (!vals.Contains("")) vals.Insert(0, "");
                    }
                    else if (!vals.Contains(m.Default))
                    {
                        vals.Insert(0, m.Default);
                    }
                }
                return vals;
            }
            if (!string.IsNullOrEmpty(m.CatalogRef))
            {
                // 目前唯一目录引用 = shape（造型）；按当前 shape_kind 取目录（真源 ForgeShapeCatalog）
                string kind = ForgeShapeCatalog.KindCrescent;
                if (probeDef != null && string.Equals(m.CatalogRef, "shape", StringComparison.Ordinal))
                {
                    string readKind;
                    if (ForgePanelLayerMap.TryRead(probeDef, layer, "shape_kind", out readKind) && !string.IsNullOrEmpty(readKind))
                    {
                        // 读口返回复合串「kind:wire」（TryWriteCompositeProjectileShape 结构规则 ⑨）
                        int colon = readKind.IndexOf(':');
                        kind = colon > 0 ? readKind.Substring(0, colon) : readKind;
                    }
                }
                IReadOnlyList<ForgeShapeEntry> entries = ForgeShapeCatalog.OfKind(kind);
                for (int i = 0; i < entries.Count; i++) vals.Add(entries[i].Wire);
                return vals;
            }
            return vals;
        }

        // ============================================================================================
        // L1 主动：target × trigger × delivery × effect kind × timing(仅持续区域)
        // ============================================================================================
        public static IEnumerable<ComboCase> L1Active()
        {
            List<string> effects = EffectKindWires();
            List<string> timings = TimingWires();
            foreach (string t in Targets)
            {
                foreach (string tr in Triggers)
                {
                    foreach (string dv in Deliveries)
                    {
                        bool zone = string.Equals(dv, "persistent_zone", StringComparison.Ordinal);
                        foreach (string eff in effects)
                        {
                            if (!zone)
                            {
                                yield return MakeActiveL1(t, tr, dv, eff, null);
                            }
                            else
                            {
                                for (int ti = 0; ti < timings.Count; ti++)
                                    yield return MakeActiveL1(t, tr, dv, eff, timings[ti]);
                            }
                        }
                    }
                }
            }
        }

        private static ComboCase MakeActiveL1(string t, string tr, string dv, string eff, string timing)
        {
            var c = new ComboCase
            {
                LayerTag = "L1A",
                BranchLabel = "L1A:target=" + t + ",trigger=" + tr + ",delivery=" + dv + ",effect=" + eff,
                Target = t,
                Trigger = tr,
                Delivery = dv,
                Effect = eff
            };
            var b = new BlockSpec(eff);
            if (timing != null) b.Timing = timing;
            c.Blocks.Add(b);
            c.Key = "L1A|" + t + "|" + tr + "|" + dv + "|" + eff + "|" + (timing ?? "-");
            return c;
        }

        // ============================================================================================
        // L1 被动：passive.trigger × passive.effects.stat
        // ============================================================================================
        public static IEnumerable<ComboCase> L1Passive()
        {
            ForgeFieldMeta trigMeta = Meta(LPassive, "trigger");
            ForgeFieldMeta statMeta = Meta(LPassive, "effects.stat");
            if (trigMeta == null || statMeta == null) yield break;
            for (int i = 0; i < trigMeta.EnumValues.Length; i++)
            {
                string trig = trigMeta.EnumValues[i].Wire;
                for (int j = 0; j < statMeta.EnumValues.Length; j++)
                {
                    string stat = statMeta.EnumValues[j].Wire;
                    yield return MakePassiveL1(trig, stat);
                }
            }
        }

        private static ComboCase MakePassiveL1(string trig, string stat)
        {
            var c = new ComboCase
            {
                LayerTag = "L1P",
                BranchLabel = "L1P:trigger=" + trig + ",stat=" + stat,
                Passive = true,
                PassiveTrigger = trig,
                PassiveStat = stat,
                Effect = stat
            };
            c.Key = "L1P|" + trig + "|" + stat;
            return c;
        }

        // ============================================================================================
        // L2 层内细节：按分支可达（VisibleWhen 由 Core 求值器现算）
        // ============================================================================================

        private sealed class LayerBranch
        {
            public string Tag;
            public string Target;
            public string Trigger;
            public string Delivery;
            public string BlockKind;     // null = 无块
            public string Layer;         // 待枚举层
            public bool BlockLayer;      // true = 赋值进 BlockSpec.Fields；false = 进 Extras
            public HashSet<string> FixedFields = new HashSet<string>(StringComparer.Ordinal);
            public int MaxLeaves = 20000;
        }

        public static IEnumerable<ComboCase> L2()
        {
            var branches = new List<LayerBranch>();

            // A) target 层：7 个 kind 分支
            foreach (string t in Targets)
            {
                var b = new LayerBranch { Tag = "L2:target[" + t + "]", Target = t, Trigger = "instant", Delivery = "instant", BlockKind = "damage", Layer = LTarget, BlockLayer = false };
                b.FixedFields.Add("kind");
                branches.Add(b);
            }
            // B) trigger 层：4 个 kind 分支
            foreach (string tr in Triggers)
            {
                var b = new LayerBranch { Tag = "L2:trigger[" + tr + "]", Target = "enemy_front_single", Trigger = tr, Delivery = "instant", BlockKind = "damage", Layer = LTrigger, BlockLayer = false };
                b.FixedFields.Add("kind");
                branches.Add(b);
            }
            // C) delivery.projectile 层：instant 与 channel_hold 两载体分支（empower 分支单列 flat）
            branches.Add(new LayerBranch { Tag = "L2:projectile[instant]", Target = "enemy_front_single", Trigger = "instant", Delivery = "projectile", BlockKind = "damage", Layer = LProjectile });
            branches.Add(new LayerBranch { Tag = "L2:projectile[channel_hold]", Target = "enemy_front_single", Trigger = "channel_hold", Delivery = "projectile", BlockKind = "damage", Layer = LProjectile });
            // D) delivery.zone
            branches.Add(new LayerBranch { Tag = "L2:zone[instant]", Target = "enemy_front_single", Trigger = "instant", Delivery = "persistent_zone", BlockKind = "damage", Layer = LZone });
            // E) effect.dash（自身位移载体）
            branches.Add(new LayerBranch { Tag = "L2:dash[instant]", Target = "enemy_front_single", Trigger = "instant", Delivery = "dash_move", BlockKind = "damage", Layer = LDash });
            // F) effect.<kind> 10 个效果层
            foreach (string eff in EffectKindWires())
            {
                branches.Add(new LayerBranch
                {
                    Tag = "L2:effect[" + eff + "]",
                    Target = "enemy_front_single",
                    Trigger = "instant",
                    Delivery = "instant",
                    BlockKind = eff,
                    Layer = "effect." + eff,
                    BlockLayer = true
                });
            }
            // G) effect.common.timing（区域分支）
            {
                var b = new LayerBranch { Tag = "L2:timing[zone]", Target = "enemy_front_single", Trigger = "instant", Delivery = "persistent_zone", BlockKind = "damage", Layer = LEffectCommon, BlockLayer = true };
                b.FixedFields.Add("kind");
                branches.Add(b);
            }
            // H) common 层（主动：boost_kind）
            {
                var b = new LayerBranch { Tag = "L2:common[active]", Target = "enemy_front_single", Trigger = "instant", Delivery = "instant", BlockKind = "damage", Layer = LCommon };
                b.FixedFields.Add("type");
                branches.Add(b);
            }

            foreach (LayerBranch b in branches)
            {
                foreach (ComboCase c in ExpandBranch(b)) yield return c;
            }
        }

        public sealed class BranchTruncation
        {
            public string Tag;
            public int Leaves;
        }

        public static readonly List<BranchTruncation> Truncations = new List<BranchTruncation>();

        private static IEnumerable<ComboCase> ExpandBranch(LayerBranch b)
        {
            var results = new List<ComboCase>();
            var assigns = new List<Assign>();
            RecBranch(b, assigns, results);
            if (results.Count == 0)
            {
                // 没有任何可枚举维度：仍然记录 1 条（代表值本身）
                results.Add(Materialize(b, assigns));
            }
            for (int i = 0; i < results.Count; i++) yield return results[i];
        }

        private static void RecBranch(LayerBranch b, List<Assign> assigns, List<ComboCase> outList)
        {
            if (outList.Count >= b.MaxLeaves) return;
            ComboCase probe = Materialize(b, assigns);
            BuildResult br = SweepOps.Build(probe);
            List<ForgeFieldMeta> visible = ForgePanelLayerNav.FieldsOf(br.Def, b.Layer);
            // 候选维度：可见 + 可枚举（Select 有枚举 / Toggle / CatalogRef）+ 未固定 + 未赋值
            // 排序：门控字段优先（被别的字段 VisibleWhen 引用者），其余按声明序
            var gates = new List<ForgeFieldMeta>();
            var rest = new List<ForgeFieldMeta>();
            for (int i = 0; i < visible.Count; i++)
            {
                ForgeFieldMeta m = visible[i];
                if (b.FixedFields.Contains(m.Field)) continue;
                if (HasAssign(assigns, m.Field)) continue;
                List<string> vals = ValuesOf(m, b.Layer, br.Def);
                if (vals.Count == 0) continue;
                if (IsGateField(b.Layer, m.Field)) gates.Add(m); else rest.Add(m);
            }
            ForgeFieldMeta next = gates.Count > 0 ? gates[0] : (rest.Count > 0 ? rest[0] : null);
            if (next == null)
            {
                outList.Add(Materialize(b, assigns));
                return;
            }
            List<string> values = ValuesOf(next, b.Layer, br.Def);
            for (int i = 0; i < values.Count; i++)
            {
                if (outList.Count >= b.MaxLeaves)
                {
                    Truncations.Add(new BranchTruncation { Tag = b.Tag, Leaves = outList.Count });
                    break;
                }
                var nextAssigns = new List<Assign>(assigns);
                nextAssigns.Add(new Assign(b.Layer, next.Field, values[i]));
                RecBranch(b, nextAssigns, outList);
            }
        }

        private static bool HasAssign(List<Assign> assigns, string field)
        {
            for (int i = 0; i < assigns.Count; i++)
                if (string.Equals(assigns[i].Field, field, StringComparison.Ordinal)) return true;
            return false;
        }

        private static ComboCase Materialize(LayerBranch b, List<Assign> assigns)
        {
            var c = new ComboCase
            {
                LayerTag = "L2",
                BranchLabel = b.Tag,
                Target = b.Target,
                Trigger = b.Trigger,
                Delivery = b.Delivery,
                Effect = b.BlockKind
            };
            if (!string.IsNullOrEmpty(b.BlockKind))
            {
                var blk = new BlockSpec(b.BlockKind);
                if (b.BlockLayer) blk.Fields.AddRange(assigns);
                c.Blocks.Add(blk);
            }
            if (!b.BlockLayer) c.Extras.AddRange(assigns);
            var key = new StringBuilder();
            key.Append("L2|").Append(b.Tag).Append('|');
            for (int i = 0; i < assigns.Count; i++)
                key.Append(i == 0 ? "" : ",").Append(assigns[i].Layer).Append('.').Append(assigns[i].Field).Append('=').Append(assigns[i].Value);
            c.Key = key.ToString();
            return c;
        }

        // ============================================================================================
        // L4 大类全排列 × 效果块内部全枚举（效果块内部 = 该 kind 分支下「全部可见枚举字段取值组合」）
        //   变体数 = 把 L2 的 effect.<kind> 分支 DFS 叶子直接拿来（apply_buff 1260 / damage 22 / dot 11 /
        //   apply_debuff 6 / summon 20 / teleport_targets 4 / heal 3 / cleanse 3 / ally_damage_share 1 /
        //   damage_redirect 1 = 1331 条），不是上轮 L3 的「单字段 128 变体」。
        // ============================================================================================

        private static readonly Dictionary<string, List<BlockSpec>> s_blockFullCache = new Dictionary<string, List<BlockSpec>>(StringComparer.Ordinal);

        public static List<BlockSpec> EffectInternalFull(string kind)
        {
            List<BlockSpec> cached;
            if (s_blockFullCache.TryGetValue(kind, out cached)) return cached;
            var b = new LayerBranch
            {
                Tag = "L4:effect[" + kind + "]",
                Target = "enemy_front_single",
                Trigger = "instant",
                Delivery = "instant",
                BlockKind = kind,
                Layer = "effect." + kind,
                BlockLayer = true,
                MaxLeaves = 200000
            };
            var results = new List<ComboCase>();
            var assigns = new List<Assign>();
            RecBranch(b, assigns, results);
            var list = new List<BlockSpec>(results.Count);
            for (int i = 0; i < results.Count; i++)
            {
                ComboCase rc = results[i];
                var blk = new BlockSpec(kind);
                if (rc.Blocks.Count > 0) blk.Fields.AddRange(rc.Blocks[0].Fields);
                list.Add(blk);
            }
            s_blockFullCache[kind] = list;
            return list;
        }

        public static IEnumerable<ComboCase> L4()
        {
            List<string> timings = TimingWires();
            List<string> kinds = EffectKindWires();
            foreach (string t in Targets)
            {
                foreach (string tr in Triggers)
                {
                    foreach (string dv in Deliveries)
                    {
                        bool zone = string.Equals(dv, "persistent_zone", StringComparison.Ordinal);
                        foreach (string eff in kinds)
                        {
                            List<BlockSpec> variants = EffectInternalFull(eff);
                            for (int vi = 0; vi < variants.Count; vi++)
                            {
                                if (!zone)
                                {
                                    yield return MakeL4Case(t, tr, dv, eff, variants[vi], null);
                                }
                                else
                                {
                                    for (int ti = 0; ti < timings.Count; ti++)
                                        yield return MakeL4Case(t, tr, dv, eff, variants[vi], timings[ti]);
                                }
                            }
                        }
                    }
                }
            }
        }

        private static ComboCase MakeL4Case(string t, string tr, string dv, string eff, BlockSpec variant, string timing)
        {
            var c = new ComboCase
            {
                LayerTag = "L4",
                BranchLabel = "L4:target=" + t + ",trigger=" + tr + ",delivery=" + dv + ",effect=" + eff,
                Target = t,
                Trigger = tr,
                Delivery = dv,
                Effect = eff
            };
            var blk = new BlockSpec(eff);
            blk.Fields.AddRange(variant.Fields);
            blk.Timing = timing;
            c.Blocks.Add(blk);
            c.Key = "L4|" + t + "|" + tr + "|" + dv + "|" + eff + "|" + (timing ?? "-") + "|" + blk.Describe();
            return c;
        }

        // ============================================================================================
        // L3 多效果块：固定 context = target=enemy_front_single + trigger=instant + delivery=instant
        // ============================================================================================

        private const string L3Target = "enemy_front_single";
        private const string L3Trigger = "instant";
        private const string L3Delivery = "instant";

        /// <summary>某效果 kind 的「全枚举内部」块变体（单字段逐值 + 门控双字段）。</summary>
        public static List<BlockSpec> InternalVariants(string kind)
        {
            var list = new List<BlockSpec>();
            list.Add(new BlockSpec(kind));
            string layer = "effect." + kind;
            var probe = new ComboCase { Target = L3Target, Trigger = L3Trigger, Delivery = L3Delivery, Effect = kind };
            probe.Blocks.Add(new BlockSpec(kind));
            BuildResult br = SweepOps.Build(probe);
            List<ForgeFieldMeta> visible = ForgePanelLayerNav.FieldsOf(br.Def, layer);
            for (int i = 0; i < visible.Count; i++)
            {
                ForgeFieldMeta m = visible[i];
                if (string.Equals(m.Field, "kind", StringComparison.Ordinal)) continue;
                List<string> vals = ValuesOf(m, layer, br.Def);
                if (vals.Count == 0) continue;
                if (string.IsNullOrEmpty(m.VisibleWhen))
                {
                    for (int v = 0; v < vals.Count; v++)
                    {
                        var b = new BlockSpec(kind);
                        b.Fields.Add(new Assign(layer, m.Field, vals[v]));
                        list.Add(b);
                    }
                }
                else
                {
                    // 门控字段：找它的门控字段组合使其可见（1 级门就够了：stat=hit_immune / stat=death_ward）
                    List<string> gateRefs = GateRefsOfLayer(layer, m.VisibleWhen, visible);
                    for (int g = 0; g < gateRefs.Count; g++)
                    {
                        ForgeFieldMeta gm = Meta(layer, gateRefs[g]);
                        if (gm == null) continue;
                        List<string> gvals = ValuesOf(gm, layer, br.Def);
                        for (int gv = 0; gv < gvals.Count; gv++)
                        {
                            var gateCase = new ComboCase { Target = L3Target, Trigger = L3Trigger, Delivery = L3Delivery, Effect = kind };
                            var gb = new BlockSpec(kind);
                            gb.Fields.Add(new Assign(layer, gm.Field, gvals[gv]));
                            gateCase.Blocks.Add(gb);
                            List<ForgeFieldMeta> vis2 = ForgePanelLayerNav.FieldsOf(SweepOps.Build(gateCase).Def, layer);
                            if (!ContainsField(vis2, m.Field)) continue;
                            for (int v = 0; v < vals.Count; v++)
                            {
                                var b = new BlockSpec(kind);
                                b.Fields.Add(new Assign(layer, gm.Field, gvals[gv]));
                                b.Fields.Add(new Assign(layer, m.Field, vals[v]));
                                list.Add(b);
                            }
                        }
                    }
                }
            }
            return list;
        }

        private static List<string> GateRefsOfLayer(string layer, string visibleWhen, List<ForgeFieldMeta> visible)
        {
            var refs = new List<string>();
            if (string.IsNullOrEmpty(visibleWhen)) return refs;
            List<string> toks = Tokens(visibleWhen);
            for (int i = 0; i < toks.Count; i++)
            {
                int dot = toks[i].LastIndexOf('.');
                string leaf = dot >= 0 ? toks[i].Substring(dot + 1) : toks[i];
                if (dot >= 0 && !toks[i].StartsWith(layer + ".", StringComparison.Ordinal)) continue; // 跨层引用不在本层
                if (!ContainsField(visible, leaf)) continue;
                if (!refs.Contains(leaf)) refs.Add(leaf);
            }
            return refs;
        }

        private static bool ContainsField(List<ForgeFieldMeta> list, string field)
        {
            for (int i = 0; i < list.Count; i++)
                if (string.Equals(list[i].Field, field, StringComparison.Ordinal)) return true;
            return false;
        }

        private static ComboCase L3Case(string tag, string suffix, List<BlockSpec> blocks, string note = "")
        {
            var c = new ComboCase
            {
                LayerTag = tag,
                BranchLabel = tag,
                Target = L3Target,
                Trigger = L3Trigger,
                Delivery = L3Delivery,
                Effect = string.Join("+", blocks.ConvertAll(x => x.Kind)),
                Note = note
            };
            c.Blocks.AddRange(blocks);
            var key = new StringBuilder();
            key.Append(tag).Append('|');
            for (int i = 0; i < blocks.Count; i++)
                key.Append(i == 0 ? "" : "+").Append(blocks[i].Describe());
            c.Key = key.ToString();
            return c;
        }

        /// <summary>L3 五组：a) 内部全枚举×代表 / b) 代表×内部全枚举（去重） / c) kind 10×10 代表 / d) 三块无序 220 / e) 对撞清单。</summary>
        public static IEnumerable<ComboCase> L3()
        {
            List<string> kinds = EffectKindWires();
            var internalAll = new List<BlockSpec>();
            var perKind = new Dictionary<string, List<BlockSpec>>(StringComparer.Ordinal);
            foreach (string k in kinds)
            {
                List<BlockSpec> v = InternalVariants(k);
                perKind[k] = v;
                internalAll.AddRange(v);
            }
            var seen = new HashSet<string>(StringComparer.Ordinal);

            // a) A 全枚举内部 × B 每 kind 代表值
            foreach (BlockSpec a in internalAll)
            {
                foreach (string bk in kinds)
                {
                    var c = L3Case("L3a", "", new List<BlockSpec> { a, new BlockSpec(bk) });
                    if (seen.Add(c.Key)) yield return c;
                }
            }
            // b) 对称：A 代表 × B 全枚举内部（去重）
            foreach (string ak in kinds)
            {
                foreach (BlockSpec b in internalAll)
                {
                    var c = L3Case("L3b", "", new List<BlockSpec> { new BlockSpec(ak), b });
                    if (seen.Add(c.Key)) yield return c;
                }
            }
            // c) kind 对全矩阵 10×10（代表值）
            foreach (string ak in kinds)
            {
                foreach (string bk in kinds)
                {
                    var c = L3Case("L3c", "", new List<BlockSpec> { new BlockSpec(ak), new BlockSpec(bk) });
                    yield return c; // 显式计数，不去重
                }
            }
            // d) 三块：kind 三元组（无序：i<=j<=k）
            for (int i = 0; i < kinds.Count; i++)
            {
                for (int j = i; j < kinds.Count; j++)
                {
                    for (int k = j; k < kinds.Count; k++)
                    {
                        var c = L3Case("L3d", "", new List<BlockSpec> { new BlockSpec(kinds[i]), new BlockSpec(kinds[j]), new BlockSpec(kinds[k]) });
                        yield return c;
                    }
                }
            }
            // e) 对撞清单（会互相打架的组合，固定 context）
            foreach (ComboCase c in AdversarialCases(kinds)) yield return c;
        }

        private static BlockSpec F(string kind, params string[] kv)
        {
            var b = new BlockSpec(kind);
            string layer = "effect." + kind;
            for (int i = 0; i + 1 < kv.Length; i += 2)
                b.Fields.Add(new Assign(layer, kv[i], kv[i + 1]));
            return b;
        }

        private static IEnumerable<ComboCase> AdversarialCases(List<string> kinds)
        {
            var adv = new List<(string note, BlockSpec[] blocks)>
            {
                ("death_ward + hit_immune（双保命叠加）", new[] { F("apply_buff", "stat", "death_ward"), F("apply_buff", "stat", "hit_immune") }),
                ("hit_immune + damage_redirect（无敌+转伤）", new[] { F("apply_buff", "stat", "hit_immune"), new BlockSpec("damage_redirect") }),
                ("death_ward + damage_redirect（免死+转伤）", new[] { F("apply_buff", "stat", "death_ward"), new BlockSpec("damage_redirect") }),
                ("death_ward + ally_damage_share（免死+队友分摊）", new[] { F("apply_buff", "stat", "death_ward"), new BlockSpec("ally_damage_share") }),
                ("hit_immune + ally_damage_share", new[] { F("apply_buff", "stat", "hit_immune"), new BlockSpec("ally_damage_share") }),
                ("damage_redirect + ally_damage_share（双向转移）", new[] { new BlockSpec("damage_redirect"), new BlockSpec("ally_damage_share") }),
                ("damage_redirect + ally_damage_share + death_ward", new[] { new BlockSpec("damage_redirect"), new BlockSpec("ally_damage_share"), F("apply_buff", "stat", "death_ward") }),
                ("apply_buff + dot 并存（增益与持续伤害同一块组）", new[] { new BlockSpec("apply_buff"), new BlockSpec("dot") }),
                ("apply_buff{next_attack_pct} + dot", new[] { F("apply_buff", "stat", "next_attack_pct"), new BlockSpec("dot") }),
                ("apply_buff{reflect_pct} + hit_immune", new[] { F("apply_buff", "stat", "reflect_pct"), F("apply_buff", "stat", "hit_immune") }),
                ("apply_buff{shield_hp} + heal_resource", new[] { F("apply_buff", "stat", "shield_hp"), new BlockSpec("heal_resource") }),
                ("apply_buff{lifesteal_pct} + dot", new[] { F("apply_buff", "stat", "lifesteal_pct"), new BlockSpec("dot") }),
                ("apply_buff{damage_convert_pct} 无 type 对（转换缺另一项）", new[] { F("apply_buff", "stat", "damage_convert_pct"), new BlockSpec("damage") }),
                ("apply_buff{damage_convert_type} 无 pct 对", new[] { F("apply_buff", "stat", "damage_convert_type"), new BlockSpec("damage") }),
                ("apply_buff{damage_pct} + apply_buff{damage_pct}（同属性双块）", new[] { F("apply_buff", "stat", "damage_pct"), F("apply_buff", "stat", "damage_pct") }),
                ("apply_buff{damage_pct} + apply_buff{stat2=damage_pct}", new[] { F("apply_buff", "stat", "damage_pct"), F("apply_buff", "stat", "hp_max_pct", "stat2", "damage_pct") }),
                ("dot + dot（双持续伤害）", new[] { new BlockSpec("dot"), new BlockSpec("dot") }),
                ("damage + damage（双伤害块）", new[] { new BlockSpec("damage"), new BlockSpec("damage") }),
                ("damage{execute=1} + dot", new[] { F("damage", "execute", "1"), new BlockSpec("dot") }),
                ("damage{execute=1} + damage（双处决块）", new[] { F("damage", "execute", "1"), F("damage", "execute", "1") }),
                ("cleanse + dot（净化与持续伤害并存）", new[] { new BlockSpec("cleanse"), new BlockSpec("dot") }),
                ("cleanse + apply_debuff{stat=stun}", new[] { new BlockSpec("cleanse"), F("apply_debuff", "stat", "stun") }),
                ("apply_debuff{stat=stun} + dot", new[] { F("apply_debuff", "stat", "stun"), new BlockSpec("dot") }),
                ("apply_debuff{stat=stun} + apply_debuff{stat=stun}（双眩晕）", new[] { F("apply_debuff", "stat", "stun"), F("apply_debuff", "stat", "stun") }),
                ("teleport_targets + damage", new[] { new BlockSpec("teleport_targets"), new BlockSpec("damage") }),
                ("teleport_targets + apply_debuff{stat=root}", new[] { new BlockSpec("teleport_targets"), F("apply_debuff", "stat", "root") }),
                ("summon + damage", new[] { new BlockSpec("summon"), new BlockSpec("damage") }),
                ("summon + heal_resource", new[] { new BlockSpec("summon"), new BlockSpec("heal_resource") }),
                ("summon + summon（双召唤）", new[] { new BlockSpec("summon"), new BlockSpec("summon") }),
                ("heal_resource + damage（自愈与伤害并发）", new[] { new BlockSpec("heal_resource"), new BlockSpec("damage") }),
                ("heal_resource + dot", new[] { new BlockSpec("heal_resource"), new BlockSpec("dot") }),
                ("apply_buff{hit_immune} + blink_pierce + damage", new[] { F("apply_buff", "stat", "hit_immune", "blink_pierce", "1"), new BlockSpec("damage") }),
                ("apply_buff{death_ward} + on_lethal_cleanse + damage", new[] { F("apply_buff", "stat", "death_ward", "on_lethal_cleanse", "1"), new BlockSpec("damage") }),
                ("apply_buff{death_ward,on_lethal_cd_s?} × 3 保护类", new[] { F("apply_buff", "stat", "death_ward"), F("apply_buff", "stat", "shield_hp"), F("apply_buff", "stat", "hit_immune") }),
                ("三块：damage + damage_redirect + ally_damage_share", new[] { new BlockSpec("damage"), new BlockSpec("damage_redirect"), new BlockSpec("ally_damage_share") }),
                ("三块：apply_buff + dot + heal_resource", new[] { new BlockSpec("apply_buff"), new BlockSpec("dot"), new BlockSpec("heal_resource") }),
                ("三块：summon + teleport_targets + damage", new[] { new BlockSpec("summon"), new BlockSpec("teleport_targets"), new BlockSpec("damage") }),
                ("三块：cleanse + apply_debuff + apply_buff", new[] { new BlockSpec("cleanse"), new BlockSpec("apply_debuff"), new BlockSpec("apply_buff") }),
                ("三块：buff + buff + buff（全增益堆叠）", new[] { F("apply_buff", "stat", "damage_pct"), F("apply_buff", "stat", "crit_chance_pct"), F("apply_buff", "stat", "attack_speed_pct") }),
                ("三块：damage{execute}+dot+apply_debuff{stat=vuln}", new[] { F("damage", "execute", "1"), new BlockSpec("dot"), F("apply_debuff", "stat", "vuln") })
            };
            int idx = 0;
            foreach (var item in adv)
            {
                var c = L3Case("L3e", "", new List<BlockSpec>(item.blocks), item.note);
                c.Key = "L3e|" + (idx++) + "|" + c.Key.Substring(4);
                yield return c;
            }
        }
    }
}
