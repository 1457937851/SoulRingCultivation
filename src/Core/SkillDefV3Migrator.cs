using System;
using System.Collections.Generic;
using System.Text;

namespace DouluoDalu
{
    // ============================================================================================
    // SkillDefV3 迁移器（V2 行 → V3 定义）与降型编译（V3 → ActiveSkillRowV2 → SkillPrimitivePlan.TryCompile）
    // 纯核心层，零 Unity。迁移/降型都不新造执行器：V3 只是 ActiveSkillRowV2 17 列线语法的超集，
    // 降型后复用现有 SkillPrimitivePlan.TryCompile 骨干（spec §4.1：dd_primitive 全链路已证）。
    //
    // 注入点兼容：降型产出的 ActiveSkillRowV2 可直接并入 SkillCatalog.CreateFromV2Rows 的 activeRows
    // 流（12 单接线）；未知 skillId 的回落语义由 ResolvedSkill.IsFallback 保留，本文件不改 SkillCatalog。
    // ============================================================================================

    internal static class SkillDefV3ParamCodec
    {
        /// <summary>SkillParamMap → 有序字典（值保真）。</summary>
        public static Dictionary<string, string> ToDict(SkillParamMap map)
        {
            var d = new Dictionary<string, string>(StringComparer.Ordinal);
            if (map == null || map.IsEmpty) return d;
            foreach (string key in map.Keys)
            {
                d[key] = map.GetRaw(key) ?? "";
            }
            return d;
        }

        /// <summary>有序字典 → SkillParamMap，Raw 用排序后的 `k=v;k=v` 规范化描述（确定性、语义等价）。</summary>
        public static SkillParamMap ToParamMap(Dictionary<string, string> d)
        {
            if (d == null || d.Count == 0) return SkillParamMap.Empty;
            var copy = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var kv in d) copy[kv.Key] = kv.Value;
            return SkillParamMap.FromDictionary(copy, BuildRaw(copy));
        }

        /// <summary>排序键 → `k=v;k=v`（与 V2 delivery/target_params 线语法同分隔符；TraversalRules.FindParamValue 按此解析）。</summary>
        public static string BuildRaw(Dictionary<string, string> d)
        {
            if (d == null || d.Count == 0) return "";
            var keys = new List<string>(d.Keys);
            keys.Sort(StringComparer.Ordinal);
            var sb = new StringBuilder();
            for (int i = 0; i < keys.Count; i++)
            {
                if (i > 0) sb.Append(';');
                sb.Append(keys[i]).Append('=').Append(d[keys[i]]);
            }
            return sb.ToString();
        }
    }

    public static class SkillDefV3Migrator
    {
        /// <summary>当前运行时定义版本（V3）。新产出定义以此写入 def_version。</summary>
        public const int CurrentDefVersion = 3;

        /// <summary>V2 主动行 → V3 定义（17 列全字段 + payload 参数无损，降型可还原）。</summary>
        public static SkillDefV3 FromActiveRowV2(ActiveSkillRowV2 row)
        {
            if (row == null) return null;
            return new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = row.SkillId ?? "",
                WuhunId = row.WuhunId ?? "",
                Slot = row.Slot,
                School = row.School ?? "",
                Name = row.NameBase ?? "",
                DisplayDesc = row.DisplayDesc ?? "",
                TemplateRef = row.TemplateRef ?? "",
                Cd = row.Cd,
                CostSpirit = row.SpiritCost,
                SpiritDrainPerSec = row.SpiritDrainPerSec,
                DmgScale = row.DmgScale,
                Targeting = row.Targeting,
                TargetParams = SkillDefV3ParamCodec.ToDict(row.TargetParams),
                Delivery = row.Delivery,
                DeliveryParams = SkillDefV3ParamCodec.ToDict(row.DeliveryParams),
                Payloads = ToPayloads(row.Payloads),
                SpecialHandler = row.SpecialHandler
            };
        }

        /// <summary>
        /// V2 被动行 → V3 定义（骨架：身份 + mode/trigger/特殊钩子）。
        /// V2 的 condition/effects 参数 DSL 不迁入 V3——V3 被动模型按 spec §5.1 的
        /// mode/trigger/概率/icd 口径（消费端归 15 单），04a 只落身份与被动分类骨架。
        /// </summary>
        public static SkillDefV3 FromPassiveRowV2(PassiveSkillRowV2 row)
        {
            if (row == null) return null;
            return new SkillDefV3
            {
                Kind = SkillDefKind.Passive,
                SkillId = row.SkillId ?? "",
                WuhunId = row.WuhunId ?? "",
                Slot = row.Slot,
                Name = row.NameBase ?? "",
                DisplayDesc = row.DisplayDesc ?? "",
                PassiveMode = row.Mode,
                PassiveTrigger = row.Trigger,
                SpecialHandler = row.SpecialHandler
            };
        }

        private static List<SkillDefPayloadV3> ToPayloads(List<SkillPayloadSpec> specs)
        {
            var list = new List<SkillDefPayloadV3>();
            if (specs == null) return list;
            foreach (var s in specs)
            {
                if (s == null) continue;
                list.Add(new SkillDefPayloadV3
                {
                    Kind = s.Kind,
                    Params = SkillDefV3ParamCodec.ToDict(s.Params)
                });
            }
            return list;
        }

        // ============================================================================================
        // 按 DefVersion 分派的迁移入口（骨架）
        // ============================================================================================

        /// <summary>
        /// 主动定义迁移分派入口：按源 DefVersion 路由。源版本 2 = 基线 CSV 行（ActiveSkillRowV2）→ V3；
        /// 未知版本明确拒绝；未来 V3→V4 在此增补 `case 3:` 分派点（输入为 V3 定义，输出为 V4 定义）。
        /// </summary>
        public static bool TryMigrateActive(int sourceVersion, ActiveSkillRowV2 row, out SkillDefV3 def, out string error)
        {
            def = null;
            error = null;
            if (row == null)
            {
                error = "V2 主动行输入为空";
                return false;
            }
            switch (sourceVersion)
            {
                case 2:
                    def = FromActiveRowV2(row);
                    return true;
                default:
                    error = "不支持的源 DefVersion '" + sourceVersion.ToString(System.Globalization.CultureInfo.InvariantCulture) + "'（当前仅支持 2→3 迁移）";
                    return false;
            }
        }

        /// <summary>
        /// 被动定义迁移分派入口：按源 DefVersion 路由。源版本 2 = 基线 CSV 行（PassiveSkillRowV2）→ V3；
        /// 未知版本明确拒绝；未来 V3→V4 在此增补分派点。
        /// </summary>
        public static bool TryMigratePassive(int sourceVersion, PassiveSkillRowV2 row, out SkillDefV3 def, out string error)
        {
            def = null;
            error = null;
            if (row == null)
            {
                error = "V2 被动行输入为空";
                return false;
            }
            switch (sourceVersion)
            {
                case 2:
                    def = FromPassiveRowV2(row);
                    return true;
                default:
                    error = "不支持的源 DefVersion '" + sourceVersion.ToString(System.Globalization.CultureInfo.InvariantCulture) + "'（当前仅支持 2→3 迁移）";
                    return false;
            }
        }

        // ============================================================================================
        // G41 层 2（12 单 d 片）：编译与合成入口——schema §2.4/§7.2 冻结面挂在本类名下。
        // 实现沿用 SkillDefV3Downcast 的降型编译链（不新造执行器），零新增依赖。
        // ============================================================================================

        /// <summary>V3 定义 → 现有 TryCompile 骨干（转发 <see cref="SkillDefV3Downcast.TryCompile"/>，含 extras 4 参路径）。</summary>
        public static bool TryCompile(SkillDefV3 def, out SkillPrimitivePlan plan, out string error)
        {
            return SkillDefV3Downcast.TryCompile(def, out plan, out error);
        }

        /// <summary>
        /// 真身态变体合成纯函数（schema §2.3/§7.2 冻结面）；实现见
        /// <see cref="SkillDefV3Downcast.BuildTrueBodyVariant"/>。
        /// </summary>
        public static bool BuildTrueBodyVariant(SkillDefV3 def, out SkillDefV3 variant, out string error)
        {
            return SkillDefV3Downcast.BuildTrueBodyVariant(def, out variant, out error);
        }

    }

    public static class SkillDefV3Downcast
    {
        /// <summary>V3 定义 → ActiveSkillRowV2（降型；组合/消耗/冷却/演出字段映射到 17 列线语法）。</summary>
        public static bool ToActiveRowV2(SkillDefV3 def, out ActiveSkillRowV2 row, out string error)
        {
            row = null;
            error = null;
            if (def == null)
            {
                error = "SkillDefV3 定义对象为空";
                return false;
            }

            var payloads = new List<SkillPayloadSpec>();
            if (def.Payloads != null)
            {
                for (int i = 0; i < def.Payloads.Count; i++)
                {
                    var p = def.Payloads[i];
                    if (p == null)
                    {
                        error = "payloads 第 " + (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture) + " 项为空";
                        return false;
                    }
                    payloads.Add(new SkillPayloadSpec(p.Kind, SkillDefV3ParamCodec.ToParamMap(p.Params), "", p.Condition, p.Timing));
                }
            }

            row = new ActiveSkillRowV2
            {
                SkillId = def.SkillId ?? "",
                WuhunId = def.WuhunId ?? "",
                Slot = def.Slot,
                School = def.School ?? "",
                NameBase = def.Name ?? "",
                DisplayDesc = def.DisplayDesc ?? "",
                TemplateRef = def.TemplateRef ?? "",
                Cd = def.Cd,
                SpiritCost = def.CostSpirit,
                SpiritDrainPerSec = def.SpiritDrainPerSec,
                DmgScale = def.DmgScale,
                Targeting = def.Targeting,
                TargetParams = SkillDefV3ParamCodec.ToParamMap(def.TargetParams),
                Delivery = def.Delivery,
                DeliveryParams = SkillDefV3ParamCodec.ToParamMap(def.DeliveryParams),
                Payloads = payloads,
                SpecialHandler = def.SpecialHandler,
                Line = 0
            };
            return true;
        }

        /// <summary>
        /// V3 定义 → ActiveSkillRowV2 + SkillRuntimeExtras（旁路承接 17 列之外的顶层字段）。
        /// 不改 17 列结构：Extras 随 def 一起传递到运行时可达处，供 06-11 六单并行消费。
        /// 缺省契约：基线 V2 行迁移出的 def 捕获出的 Extras 必为缺省态（旧行为），由 xUnit 锁定。
        /// 调用契约：extras 进方法即由 <see cref="SkillRuntimeExtras.Capture"/> 填充（非 null），
        /// 而 row 在降型失败时为 null——调用方必须先判返回值 bool（true 时 row/error 才有效）再使用 extras，
        /// 失败时 extras 仍非 null 但其内容不再有意义。
        /// </summary>
        public static bool ToActiveRowV2(SkillDefV3 def, out ActiveSkillRowV2 row, out SkillRuntimeExtras extras, out string error)
        {
            extras = SkillRuntimeExtras.Capture(def);
            return ToActiveRowV2(def, out row, out error);
        }

        /// <summary>
        /// V3 定义 → 现有 TryCompile 骨干。证明 V3 能降型到现运行时而不新造执行器。
        /// 收口片：降型时捕获 <see cref="SkillRuntimeExtras"/> 并传给 4 参 TryCompile，让 G46 环境条件真生效
        /// （此前走 3 参重载把 extras 丢在门外，环境字段解析了却不消费）。
        /// </summary>
        public static bool TryCompile(SkillDefV3 def, out SkillPrimitivePlan plan, out string error)
        {
            plan = null;
            ActiveSkillRowV2 row;
            SkillRuntimeExtras extras;
            if (!ToActiveRowV2(def, out row, out extras, out error)) return false;
            return SkillPrimitivePlan.TryCompile(row, extras, out plan, out error);
        }

        // ============================================================================================
        // G41 层 2（12 单 d 片）：真身态变体合成（g44-g41-layer-schema.md §2.3/§6 S9/§7.2）。
        // 接口冻结面在 SkillDefV3Migrator.BuildTrueBodyVariant（转发本方法）；实现落在降型编译链这一侧。
        // ============================================================================================

        /// <summary>
        /// 合成真身态变体定义（纯函数，零 Unity）：浅拷贝主定义后按变体覆盖——
        /// ① <c>Payloads</c>：变体非空才整体覆盖（空 = 沿用主 payload，schema §6 S9）；
        /// ② <c>DeliveryParams</c> / <c>TargetParams</c>：逐键覆盖（未给的键沿用主定义）；
        /// ③ <c>VfxPreset</c>：变体非空才覆盖（空 = 沿用）；
        /// ④ 把 <c>TrueBodyVariant</c> 自身清空（防递归：变体定义不再带变体）。
        /// 变体缺省（<c>def.TrueBodyVariant == null</c>）⇒ <paramref name="variant"/> = null 且返回 true（调用方跳过 = 旧行为）。
        /// 变体 schema 不含费用/CD（<see cref="SkillDefTrueBodyVariantV3"/> 只有 Enabled/Payloads/两档 params/VfxPreset）⇒
        /// 合成不改 CostSpirit/Cd（R8）。浅拷贝除覆盖字段外逐字段承接主定义，防漂移由 xUnit 反射锁。
        /// </summary>
        public static bool BuildTrueBodyVariant(SkillDefV3 def, out SkillDefV3 variant, out string error)
        {
            variant = null;
            error = null;
            if (def == null)
            {
                error = "SkillDefV3 定义对象为空，无法合成真身态变体";
                return false;
            }
            SkillDefTrueBodyVariantV3 t = def.TrueBodyVariant;
            if (t == null) return true;   // 变体缺省 = 原样（旧行为），调用方跳过

            SkillDefV3 clone = ShallowCopy(def);

            // ① 效果负载：变体非空才整体覆盖（引用承接，执行侧只读）；空 = 沿用主 payload
            if (t.Payloads != null && t.Payloads.Count > 0)
            {
                clone.Payloads = t.Payloads;
            }
            // ② 投送/选敌参数：逐键覆盖（必须新字典容器——共享主字典会污染主定义）；未给的键沿用主定义
            if (t.DeliveryParams != null)
            {
                foreach (var kv in t.DeliveryParams)
                {
                    clone.DeliveryParams[kv.Key] = kv.Value;
                }
            }
            if (t.TargetParams != null)
            {
                foreach (var kv in t.TargetParams)
                {
                    clone.TargetParams[kv.Key] = kv.Value;
                }
            }
            // ③ vfx 预设：非空才覆盖（空 = 沿用主定义）
            if (!string.IsNullOrEmpty(t.VfxPreset))
            {
                clone.VfxPreset = t.VfxPreset;
            }
            // ④ 防递归：变体定义自身不带变体
            clone.TrueBodyVariant = null;

            variant = clone;
            return true;
        }

        // ============================================================================================
        // W2b-3 / B2（G39 空放分支换载荷）：fallback 视图定义合成（设计 forge-editor-w2b-design.md §1.2）。
        // 与 G41 真身变体同构：浅拷贝主定义 → 只换 Payloads → 走既有 TryCompile（禁第二份执行器）。
        // ============================================================================================

        /// <summary>浅拷贝主定义（全字段逐项承接；引用型字段引用承接，值型字段值拷贝。
        /// 例外：DeliveryParams/TargetParams 两个字典换新容器（键值引用承接）——逐键覆盖若共享主字典会污染主定义）。</summary>
        private static SkillDefV3 ShallowCopy(SkillDefV3 def)
        {
            return new SkillDefV3
            {
                // ---- 身份 ----
                Kind = def.Kind,
                SkillId = def.SkillId,
                WuhunId = def.WuhunId,
                School = def.School,
                Name = def.Name,
                DisplayDesc = def.DisplayDesc,
                DescAuto = def.DescAuto,
                Icon = def.Icon,
                // ---- 获取 ----
                AcquireMode = def.AcquireMode,
                MinRing = def.MinRing,
                FixedRing = def.FixedRing,
                MinYear = def.MinYear,   // v3.2 第 4 步：浅拷保真（真身变体不独立获取，但字段不丢）
                Weight = def.Weight,
                // 机制补齐波批 2 S1 两新键：真身变体不独立成获取面，但字段不丢（逐字段手抄必领新字段；
                // 漏拷的话真身变体反射锁（SkillDefV3TrueBodyVariantTests）会红 = 该锁正是在防这种漏拷）。
                VariantGroup = def.VariantGroup,
                SharedFor = def.SharedFor,
                // ---- 组合 ----
                Targeting = def.Targeting,
                TargetParams = new Dictionary<string, string>(def.TargetParams ?? new Dictionary<string, string>(), StringComparer.Ordinal),
                Delivery = def.Delivery,
                DeliveryParams = new Dictionary<string, string>(def.DeliveryParams ?? new Dictionary<string, string>(), StringComparer.Ordinal),
                Payloads = def.Payloads,
                SpecialHandler = def.SpecialHandler,
                // ---- 时序 ----
                PhaseHooks = def.PhaseHooks,
                // ---- 消耗冷却 ----
                CostSpirit = def.CostSpirit,
                CostStamina = def.CostStamina,
                CostHp = def.CostHp,
                CostItem = def.CostItem,
                Cd = def.Cd,
                CooldownGroup = def.CooldownGroup,
                Charges = def.Charges,
                GcdEnabled = def.GcdEnabled,
                // ---- 引导 ----
                Channel = def.Channel,
                // ---- 演出 ----
                AnimSpec = def.AnimSpec,
                SoundKey = def.SoundKey,
                Volume = def.Volume,
                Pitch = def.Pitch,
                VfxPreset = def.VfxPreset,
                VfxColor = def.VfxColor,
                VfxScale = def.VfxScale,
                // ---- 治理 ----
                Enabled = def.Enabled,
                Author = def.Author,
                OwnerId = def.OwnerId,
                DefVersion = def.DefVersion,
                ClampProfile = def.ClampProfile,
                // ---- 被动扩展 ----
                PassiveMode = def.PassiveMode,
                PassiveTrigger = def.PassiveTrigger,
                PassiveChance = def.PassiveChance,
                PassiveIcd = def.PassiveIcd,
                // ---- V2 17 列兼容 ----
                Slot = def.Slot,
                TemplateRef = def.TemplateRef,
                SpiritDrainPerSec = def.SpiritDrainPerSec,
                DmgScale = def.DmgScale,
                // ---- M8-04c 语义扩展 ----
                WeaponFilter = def.WeaponFilter,
                Empower = def.Empower,
                TrueBodyVariant = def.TrueBodyVariant,
                ControlDr = def.ControlDr
            };
        }
    }
}
