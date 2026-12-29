using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using DouluoDalu;

namespace DouluoDalu.ComboSweep
{
    /// <summary>一条字段赋值（五层 UI 写盘语义：layer/field/value，payload 块带下标）。</summary>
    public sealed class Assign
    {
        public string Layer;
        public string Field;
        public string Value;
        public int Index = -1;

        public Assign(string layer, string field, string value, int index = -1)
        {
            Layer = layer;
            Field = field;
            Value = value;
            Index = index;
        }

        public override string ToString()
        {
            return Layer + "." + Field + "=" + Value;
        }
    }

    /// <summary>一个效果块规格（kind + 块内字段赋值 + timing）。</summary>
    public sealed class BlockSpec
    {
        public string Kind;
        public readonly List<Assign> Fields = new List<Assign>();
        public string Timing;

        public BlockSpec() { }
        public BlockSpec(string kind) { Kind = kind; }

        public string Describe()
        {
            var sb = new StringBuilder();
            sb.Append(Kind);
            if (Fields.Count > 0 || !string.IsNullOrEmpty(Timing))
            {
                sb.Append('{');
                bool first = true;
                for (int i = 0; i < Fields.Count; i++)
                {
                    if (!first) sb.Append(',');
                    first = false;
                    sb.Append(Fields[i].Layer.StartsWith("effect.", StringComparison.Ordinal)
                        ? Fields[i].Layer.Substring("effect.".Length) + "." + Fields[i].Field + "=" + Fields[i].Value
                        : Fields[i].Layer + "." + Fields[i].Field + "=" + Fields[i].Value);
                }
                if (!string.IsNullOrEmpty(Timing))
                {
                    if (!first) sb.Append(',');
                    sb.Append("timing=").Append(Timing);
                }
                sb.Append('}');
            }
            return sb.ToString();
        }
    }

    /// <summary>一条待评估组合。</summary>
    public sealed class ComboCase
    {
        public string Key;
        public string LayerTag;      // L1A / L1P / L2 / L3 / ADV
        public string BranchLabel;
        public bool Passive;
        public string Target;
        public string Trigger;
        public string Delivery;
        public string Effect;       // 主效果 kind（L1/L2 单块；L3 为块序列摘要）
        public string PassiveTrigger;
        public string PassiveStat;
        public readonly List<BlockSpec> Blocks = new List<BlockSpec>();
        public readonly List<Assign> Extras = new List<Assign>();
        public string Note = "";
    }

    /// <summary>构建结果：定义 + 写盘日志 + 读回。</summary>
    public sealed class BuildResult
    {
        public SkillDefV3 Def;
        public readonly List<string> Failures = new List<string>();
        public string TargetRead = "";
        public string TriggerRead = "";
        public string DeliveryRead = "";
        public string EffectsRead = "";
        public bool Reached;
    }

    /// <summary>评估结果（写进 details.jsonl 的一行）。</summary>
    public sealed class EvalRow
    {
        public string key;
        public string layer;
        public string branch;
        public string target;
        public string trigger;
        public string delivery;
        public string effect;
        public string state;        // reached / write_refused
        public string writeFail;
        public string matrix;       // ok / blocked / na
        public string readback;
        public string lintWorst;    // red / yellow / green
        public string redCodes;
        public string yellowCodes;
        public string govOk;        // 1/0
        public string govCode;
        public string compBlock;
        public string compileOk;
        public string compileErr;
        public string passiveOk;
        public string passiveErr;
        public string excType;
        public string excMsg;
        public string note;
    }

    public static class SweepOps
    {
        public const string ActiveId = "dd_custom_sweep_a";
        public const string PassiveId = "dd_custom_sweep_p";

        public static SkillDefV3 NewActive()
        {
            return new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = ActiveId,
                WuhunId = "W01",
                School = "强攻",
                Name = "摸底主动",
                Cd = 5f,
                CostSpirit = 10f,
                Enabled = true
            };
        }

        public static SkillDefV3 NewPassive()
        {
            return new SkillDefV3
            {
                Kind = SkillDefKind.Passive,
                SkillId = PassiveId,
                WuhunId = "W01",
                Name = "摸底被动",
                DefVersion = PassiveDefParamRules.ContainerDefVersion,
                PassiveMode = PassiveMode.Permanent,
                PassiveTrigger = PassiveTrigger.None,
                PassiveChance = 1f,
                Enabled = true
            };
        }

        /// <summary>面板五层写口的单点复刻（与 SkillForgePanel 的提交回调同序列）。</summary>
        public static bool WriteField(SkillDefV3 def, string layer, string field, int payloadIndex, string value, out string fail)
        {
            fail = null;
            ForgeLayerBinding b = ForgePanelLayerMap.Find(layer, field);
            if (b == null)
            {
                fail = "no-binding";
                return false;
            }
            if (b.Slot == ForgeV3Slot.CompositeProjectileShape)
            {
                // 面板造型两行固定走 TryWriteCompositeProjectileShape（SkillForgePanel.cs:6657/6702），不经 TryWrite
                bool okShape = ForgePanelLayerMap.TryWriteCompositeProjectileShape(def, field, value);
                if (!okShape) fail = "CompositeProjectileShape";
                return okShape;
            }
            if (b.Slot == ForgeV3Slot.PassiveEffectDynamic)
            {
                bool okPassive = ForgePanelLayerMap.TryWritePassiveEffect(def, field, value);
                if (!okPassive) fail = "PassiveEffectDynamic";
                return okPassive;
            }
            IList<string> swept;
            bool ok = ForgePanelLayerMap.TryWrite(def, layer, field, payloadIndex, value, out swept);
            if (!ok) fail = b.Slot.ToString();
            return ok;
        }

        public static BuildResult Build(ComboCase c)
        {
            var res = new BuildResult();
            if (c.Passive)
            {
                BuildPassive(c, res);
            }
            else
            {
                BuildActive(c, res);
            }
            return res;
        }

        private static void BuildPassive(ComboCase c, BuildResult res)
        {
            SkillDefV3 def = NewPassive();
            res.Def = def;
            if (!string.IsNullOrEmpty(c.PassiveTrigger))
            {
                string fail;
                if (!WriteField(def, "passive", "trigger", -1, c.PassiveTrigger, out fail))
                    res.Failures.Add("passive.trigger<-" + c.PassiveTrigger + " (" + fail + ")");
            }
            if (!string.IsNullOrEmpty(c.PassiveStat))
            {
                bool ok = ForgePanelLayerMap.TryWritePassiveEffect(def, c.PassiveStat, PassiveValueFor(c.PassiveStat));
                if (!ok) res.Failures.Add("passive_effects." + c.PassiveStat + " 写入失败");
            }
            // 其余额外赋值（如条件键，本批未用）
            for (int i = 0; i < c.Extras.Count; i++)
            {
                Assign a = c.Extras[i];
                string fail;
                if (!WriteField(def, a.Layer, a.Field, a.Index, a.Value, out fail))
                    res.Failures.Add(a + " (" + fail + ")");
            }
            res.TargetRead = "";
            res.TriggerRead = SkillV2Enums.ToWire(def.PassiveTrigger);
            res.DeliveryRead = "";
            res.EffectsRead = def.PassiveEffects == null ? "" : string.Join(",", SortedKeys(def.PassiveEffects));
            bool triggerOk = string.IsNullOrEmpty(c.PassiveTrigger) || res.TriggerRead == c.PassiveTrigger;
            bool statOk = string.IsNullOrEmpty(c.PassiveStat) || (def.PassiveEffects != null && def.PassiveEffects.ContainsKey(c.PassiveStat));
            res.Reached = res.Failures.Count == 0 && triggerOk && statOk;
        }

        /// <summary>被动 effects.value 的固定合法值：取逐属性写帽的较小者（min(2, 逐键帽)，帽真源 PassiveSlotKeys），
        /// 避免用统一的 2 撞 stamina_regen 这类帽小于 2 的属性导致假红。</summary>
        public static string PassiveValueFor(string statKey)
        {
            float cap;
            if (PassiveSlotKeys.TryGetDeclaredCap(statKey, 1, out cap) && cap > 0f)
            {
                float v = Math.Min(2f, cap);
                return v.ToString("0.###", CultureInfo.InvariantCulture);
            }
            return "2";
        }

        private static void BuildActive(ComboCase c, BuildResult res)
        {
            SkillDefV3 def = NewActive();
            res.Def = def;

            // 1) 瞄准主枚举（面板：TryWrite 后 RebuildParamDictFor(Targeting) —— SkillForgePanel.cs:6223）
            if (!string.IsNullOrEmpty(c.Target))
            {
                string fail;
                if (!WriteField(def, "target", "kind", -1, c.Target, out fail))
                    res.Failures.Add("target.kind<-" + c.Target + " (" + fail + ")");
                SkillForgeEditing.RebuildParamDictFor(def, SkillForgeCardKind.Targeting, SkillV2Enums.ToWire(def.Targeting));
            }

            // 2) 效果块（模板先有载荷； empower×projectile 逆合成要求"恰一个 damage 块"先在场）
            for (int i = 0; i < c.Blocks.Count; i++)
            {
                SkillPayloadKind kind;
                if (!SkillV2Enums.TryParsePayloadKind(c.Blocks[i].Kind, out kind))
                {
                    res.Failures.Add("payload kind 解析失败:" + c.Blocks[i].Kind);
                    continue;
                }
                if (!SkillForgeEditing.AddPayload(def, kind))
                    res.Failures.Add("AddPayload(" + c.Blocks[i].Kind + ") 失败（块数上限或定义空）");
                // 召唤块：工坊不再提供「不写 unit = 幻影」的路（lint 红 summon_unit_required）
                // ⇒ 代表值按该分支合法默认填第一个可选单位（L2 召唤层枚举本身会显式赋 unit，不重复填）。
                if (kind == SkillPayloadKind.Summon && !BlockHasField(c.Blocks[i], "unit"))
                {
                    ForgeFieldMeta unitMeta = Enumerate.Meta("effect.summon", "unit");
                    if (unitMeta != null && unitMeta.EnumValues.Length > 0)
                    {
                        string ufail;
                        if (!WriteField(def, "effect.summon", "unit", i, unitMeta.EnumValues[0].Wire, out ufail))
                            res.Failures.Add("payload[" + i + "] unit 默认值写入失败 (" + ufail + ")");
                    }
                }
            }

            // 3) 触发主枚举（TryWriteTriggerKind 内部 CommitTriggerWrite → RebuildParamDictFor(Delivery)）
            if (!string.IsNullOrEmpty(c.Trigger))
            {
                string fail;
                if (!WriteField(def, "trigger", "kind", -1, c.Trigger, out fail))
                    res.Failures.Add("trigger.kind<-" + c.Trigger + " (" + fail + ")");
            }

            // 4) 投送主枚举（面板：TryWrite 后 RebuildParamDictFor(Delivery, preserveReactive=触发==reactive_window)）
            if (!string.IsNullOrEmpty(c.Delivery))
            {
                string fail;
                if (!WriteField(def, "delivery.common", "kind", -1, c.Delivery, out fail))
                    res.Failures.Add("delivery.common.kind<-" + c.Delivery + " (" + fail + ")");
                SkillForgeEditing.RebuildParamDictFor(def, SkillForgeCardKind.Delivery, SkillV2Enums.ToWire(def.Delivery),
                    string.Equals(ForgePanelLayerMap.ResolveTriggerKind(def), "reactive_window", StringComparison.Ordinal));
            }

            // 5) 层内额外字段（按 DFS 记录的顺序）
            for (int i = 0; i < c.Extras.Count; i++)
            {
                Assign a = c.Extras[i];
                string fail;
                if (!WriteField(def, a.Layer, a.Field, a.Index, a.Value, out fail))
                    res.Failures.Add(a + " (" + fail + ")");
                // 面板在 meta 下拉提交 kind 后也会 Rebuild（SkillForgePanel.cs:6214-6226）
                if (string.Equals(a.Layer, ForgeFieldMetaTable.LayerTarget, StringComparison.Ordinal)
                    && string.Equals(a.Field, "kind", StringComparison.Ordinal))
                {
                    SkillForgeEditing.RebuildParamDictFor(def, SkillForgeCardKind.Targeting, SkillV2Enums.ToWire(def.Targeting));
                }
                else if (string.Equals(a.Layer, ForgeFieldMetaTable.LayerDeliveryCommon, StringComparison.Ordinal)
                         && string.Equals(a.Field, "kind", StringComparison.Ordinal))
                {
                    SkillForgeEditing.RebuildParamDictFor(def, SkillForgeCardKind.Delivery, SkillV2Enums.ToWire(def.Delivery),
                        string.Equals(ForgePanelLayerMap.ResolveTriggerKind(def), "reactive_window", StringComparison.Ordinal));
                }
            }

            // 6) 块内字段
            for (int i = 0; i < c.Blocks.Count; i++)
            {
                BlockSpec blk = c.Blocks[i];
                for (int j = 0; j < blk.Fields.Count; j++)
                {
                    Assign a = blk.Fields[j];
                    string fail;
                    if (!WriteField(def, a.Layer, a.Field, i, a.Value, out fail))
                        res.Failures.Add("payload[" + i + "] " + a + " (" + fail + ")");
                }
                if (!string.IsNullOrEmpty(blk.Timing))
                {
                    string fail;
                    if (!WriteField(def, ForgeFieldMetaTable.LayerEffectCommon, "timing", i, blk.Timing, out fail))
                        res.Failures.Add("payload[" + i + "] timing=" + blk.Timing + " (" + fail + ")");
                }
            }

            res.TargetRead = SkillV2Enums.ToWire(def.Targeting);
            res.TriggerRead = ForgePanelLayerMap.ResolveTriggerKind(def);
            res.DeliveryRead = ForgePanelLayerMap.ResolveDeliveryKind(def);
            res.EffectsRead = DescribeEffects(def);

            bool ok = res.Failures.Count == 0;
            if (!string.IsNullOrEmpty(c.Target) && res.TargetRead != c.Target) ok = false;
            if (!string.IsNullOrEmpty(c.Trigger) && res.TriggerRead != c.Trigger) ok = false;
            if (!string.IsNullOrEmpty(c.Delivery) && res.DeliveryRead != c.Delivery) ok = false;
            // 效果块回读： empower×projectile 逆合成后载荷进 attack_payload；其它情况须留在 payloads
            if (c.Blocks.Count > 0)
            {
                bool hasEffect = res.EffectsRead.Contains(c.Blocks[0].Kind);
                if (!hasEffect && !(string.Equals(c.Trigger, "empower", StringComparison.Ordinal)
                                    && string.Equals(c.Delivery, "projectile", StringComparison.Ordinal)
                                    && res.EffectsRead.Contains("launch_projectile")))
                    ok = false;
            }
            res.Reached = ok;
        }

        private static bool BlockHasField(BlockSpec b, string field)
        {
            for (int i = 0; i < b.Fields.Count; i++)
                if (string.Equals(b.Fields[i].Field, field, StringComparison.Ordinal)) return true;
            return false;
        }

        public static string DescribeEffects(SkillDefV3 def)
        {
            var parts = new List<string>();
            if (def.Payloads != null)
                for (int i = 0; i < def.Payloads.Count; i++)
                    parts.Add(SkillV2Enums.ToWire(def.Payloads[i].Kind));
            if (def.Empower != null && def.Empower.AttackPayload != null)
                parts.Add("attack_payload:" + SkillV2Enums.ToWire(def.Empower.AttackPayload.Kind));
            return string.Join(",", parts);
        }

        private static List<string> SortedKeys(Dictionary<string, string> d)
        {
            var keys = new List<string>(d.Keys);
            keys.Sort(StringComparer.Ordinal);
            return keys;
        }
    }

    public static class Evaluator
    {
        public static SkillDefLintOptions GovOptions()
        {
            return SkillGovernanceRules.LintOptions(SkillGovernanceRules.RuntimeLimits);
        }

        public static SkillGovernanceLimitValues Limits()
        {
            return SkillGovernanceRules.RuntimeLimits ?? SkillGovernanceLimitValues.Defaults;
        }

        public static EvalRow Evaluate(ComboCase c)
        {
            string sig;
            return Evaluate(c, false, out sig);
        }

        /// <summary>带去重签名（= SkillDefV3Json.Serialize 的 MD5）的评估；sig 仅在 wantSig=true 时计算。</summary>
        public static EvalRow Evaluate(ComboCase c, bool wantSig, out string sig)
        {
            sig = null;
            var row = new EvalRow
            {
                key = c.Key,
                layer = c.LayerTag,
                branch = c.BranchLabel,
                target = c.Passive ? "(passive)" : (c.Target ?? ""),
                trigger = c.Passive ? (c.PassiveTrigger ?? "") : (c.Trigger ?? ""),
                delivery = c.Passive ? "" : (c.Delivery ?? ""),
                effect = c.Passive ? (c.PassiveStat ?? "") : (c.Effect ?? ""),
                matrix = c.Passive ? "na" : MatrixNote(c),
                note = c.Note ?? ""
            };
            try
            {
                BuildResult br = SweepOps.Build(c);
                if (wantSig) sig = DefSignature(br.Def);
                row.state = br.Reached ? "reached" : "write_refused";
                row.writeFail = string.Join(" | ", br.Failures);
                row.readback = "target=" + br.TargetRead + ";trigger=" + br.TriggerRead
                    + ";delivery=" + br.DeliveryRead + ";effects=" + br.EffectsRead;
                SkillDefV3 def = br.Def;

                SkillDefLintReport gov = SkillDefV3Lint.LintSingle(def, GovOptions());
                row.lintWorst = gov.Worst == SkillDefLintSeverity.Red ? "red"
                    : gov.Worst == SkillDefLintSeverity.Yellow ? "yellow" : "green";
                row.redCodes = JoinCodes(gov, SkillDefLintSeverity.Red);
                row.yellowCodes = JoinCodes(gov, SkillDefLintSeverity.Yellow);

                SkillGovernanceVerdict verdict = SkillGovernanceRules.Evaluate(def, 1, Limits());
                row.govOk = verdict.Accepted ? "1" : "0";
                row.govCode = verdict.Accepted ? "" : verdict.Code.ToString();

                string comp = ForgePanelLayerNav.CompositionSaveBlockReason(def);
                row.compBlock = comp ?? "";

                if (def.Kind == SkillDefKind.Active)
                {
                    SkillPrimitivePlan plan;
                    string err;
                    bool ok = SkillDefV3Downcast.TryCompile(def, out plan, out err);
                    row.compileOk = ok ? "1" : "0";
                    row.compileErr = ok ? "" : OneLine(err);
                    row.passiveOk = "";
                    row.passiveErr = "";
                }
                else
                {
                    PassiveSkillRowV2 prow;
                    string perr;
                    bool pok = PassiveDefRows.TryBuild(def, out prow, out perr);
                    row.passiveOk = pok ? "1" : "0";
                    row.passiveErr = pok ? "" : OneLine(perr);
                    row.compileOk = "";
                    row.compileErr = "";
                }
            }
            catch (Exception ex)
            {
                row.state = "exception";
                row.excType = ex.GetType().FullName;
                row.excMsg = OneLine(ex.Message);
            }
            return row;
        }

        public static string DefSignature(SkillDefV3 def)
        {
            if (def == null) return "";
            string json = SkillDefV3Json.Serialize(def);
            byte[] hash = MD5.HashData(Encoding.UTF8.GetBytes(json));
            return Convert.ToHexString(hash).ToLowerInvariant();
        }

        private static string MatrixNote(ComboCase c)
        {
            bool tOk = true;
            string blockReason = null;
            if (!string.IsNullOrEmpty(c.Target) && !string.IsNullOrEmpty(c.Delivery))
            {
                if (ForgeTargetDeliveryMatrix.ReasonForBlock(c.Target, c.Delivery) != null)
                {
                    tOk = false;
                    blockReason = "target×delivery";
                }
            }
            if (!string.IsNullOrEmpty(c.Trigger) && !string.IsNullOrEmpty(c.Delivery))
            {
                bool allowed;
                string reason;
                if (ForgeTriggerDeliveryMatrix.TryAllowsWithTarget(c.Target ?? "self", c.Trigger, c.Delivery, out allowed, out reason))
                {
                    if (!allowed)
                    {
                        tOk = false;
                        blockReason = blockReason == null ? "trigger×delivery" : blockReason + "+trigger×delivery";
                    }
                }
            }
            return tOk ? "ok" : "blocked:" + blockReason;
        }

        private static string JoinCodes(SkillDefLintReport report, SkillDefLintSeverity sev)
        {
            var list = new List<string>();
            for (int i = 0; i < report.Issues.Count; i++)
            {
                if (report.Issues[i].Severity != sev) continue;
                string code = report.Issues[i].Code ?? "";
                if (!list.Contains(code)) list.Add(code);
            }
            list.Sort(StringComparer.Ordinal);
            return string.Join(";", list);
        }

        public static string OneLine(string s)
        {
            if (s == null) return "";
            s = s.Replace("\r", " ").Replace("\n", " ");
            return s.Length > 300 ? s.Substring(0, 300) + "…" : s;
        }
    }
}
