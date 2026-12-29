using System;
using System.Collections.Generic;
using System.Globalization;

namespace DouluoDalu
{
    // ============================================================================================
    // M8-09 实体面（召唤 / 护盾 / 陷阱 / 领域）参数内核：**零 Unity / 零 BepInEx / 零 IO**。
    //
    // 分工（与 11 单 PayloadSemantics 同一范式，四链一次说清）：
    //   ① 白名单登记：SkillParamRules.PayloadParamKeys（全局键）+ AllowedPayloadKeys（per-kind 放行）；
    //   ② 解析：本文件的 SummonParams / ShieldParams 等 TryParse（从 SkillParamMap 一次解析，
    //      运行期不再碰字符串）；
    //   ③ 消费：SkillPayloadExecutor（summon/护盾/领域终结）+ DdPersistentZone（领域 tag 登记）
    //      + CombatPatches（破盾）+ BossMechanicRuntime（幻影排布/存续/缩放）；
    //   ④ 编辑器：SkillForgeEditing.ParamEnumOptions（枚举键真下拉）+ 落种（delivery 字典键）。
    //
    // 缺省契约：**所有键未声明 = 旧行为**（505 行基线 + 两引导技 W01_A02/W02_A09 零变化）。
    // ============================================================================================

    /// <summary>
    /// 09：召唤 / 创造物的排布形态（`formation`，payload 键）。缺省 <see cref="Single"/> = 旧行为（只出 1 个）。
    /// </summary>
    public enum SkillFormationMode
    {
        /// <summary>单体：只在中心出 1 个（旧行为）。</summary>
        Single,
        /// <summary>环绕：围绕中心均匀成环。</summary>
        Circle,
        /// <summary>横列：沿施法者侧向一字排开。</summary>
        Line,
        /// <summary>散布：以中心为原点确定性伪随机散布（同一次施放可复现）。</summary>
        Random
    }

    /// <summary>`formation` 的线序列名 / 中文标签 / 解析（值域单一真源）。</summary>
    public static class SkillFormationVocabulary
    {
        public static readonly IReadOnlyList<string> Names = new[] { "single", "circle", "line", "random" };

        public static readonly IReadOnlyList<string> Labels = new[] { "单体", "环绕", "横列", "散布" };

        public static string WireList { get { return string.Join(", ", Names); } }

        public static bool TryParse(string raw, out SkillFormationMode mode)
        {
            mode = SkillFormationMode.Single;
            if (string.IsNullOrEmpty(raw)) return false;
            switch (raw.Trim())
            {
                case "single": mode = SkillFormationMode.Single; return true;
                case "circle": mode = SkillFormationMode.Circle; return true;
                case "line": mode = SkillFormationMode.Line; return true;
                case "random": mode = SkillFormationMode.Random; return true;
                default: return false;
            }
        }

        public static string ToWire(SkillFormationMode mode)
        {
            switch (mode)
            {
                case SkillFormationMode.Circle: return "circle";
                case SkillFormationMode.Line: return "line";
                case SkillFormationMode.Random: return "random";
                default: return "single";
            }
        }

        /// <summary>中文标签（编辑器真下拉回显用；未知名回落线名）。</summary>
        public static string LabelOf(string wire)
        {
            if (string.IsNullOrEmpty(wire)) return Labels[0];
            for (int i = 0; i < Names.Count; i++)
            {
                if (string.Equals(Names[i], wire.Trim(), StringComparison.Ordinal)) return Labels[i];
            }
            return wire;
        }
    }

    /// <summary>
    /// 09：护盾刷新语义（`refresh`，payload 键，只在 `apply_buff:stat=shield_hp` 上有效）。
    /// 缺省 <see cref="Add"/> = 旧行为（同源叠加，护盾池累加）。
    /// </summary>
    public enum ShieldRefreshMode
    {
        /// <summary>叠加：同源再上一层就加进护盾池（旧行为）。</summary>
        Add,
        /// <summary>刷新：护盾池取「已有 / 本次」较大值，并刷新到期时间（不凭空膨胀）。</summary>
        Refresh,
        /// <summary>覆盖：直接把该源的护盾池改成本次数值（可增可减），并刷新到期时间。</summary>
        Overwrite
    }

    /// <summary>`refresh` 的线序列名 / 中文标签 / 解析（值域单一真源）。</summary>
    public static class SkillShieldRefreshVocabulary
    {
        public static readonly IReadOnlyList<string> Names = new[] { "add", "refresh", "overwrite" };

        public static readonly IReadOnlyList<string> Labels = new[] { "叠加", "刷新", "覆盖" };

        public static string WireList { get { return string.Join(", ", Names); } }

        public static bool TryParse(string raw, out ShieldRefreshMode mode)
        {
            mode = ShieldRefreshMode.Add;
            if (string.IsNullOrEmpty(raw)) return false;
            switch (raw.Trim())
            {
                case "add": mode = ShieldRefreshMode.Add; return true;
                case "refresh": mode = ShieldRefreshMode.Refresh; return true;
                case "overwrite": mode = ShieldRefreshMode.Overwrite; return true;
                default: return false;
            }
        }

        public static string ToWire(ShieldRefreshMode mode)
        {
            switch (mode)
            {
                case ShieldRefreshMode.Refresh: return "refresh";
                case ShieldRefreshMode.Overwrite: return "overwrite";
                default: return "add";
            }
        }
    }

    /// <summary>
    /// 09 实体面参数键的**单一真源**（四链共用）：lint（错值红 + 人话）、编辑器真下拉
    /// （<see cref="SkillForgeEditing.ParamEnumOptions"/>）、运行期解析（本文件三个 TryParse）、
    /// 白名单登记（<see cref="SkillParamRules.PayloadParamKeys"/>）全部从这里取口径。
    /// </summary>
    public static class SkillEntityParamKeys
    {
        /// <summary>召唤/创造物排布形态（symbolic 枚举；只在 `summon` 效果块上消费）。</summary>
        public const string Formation = "formation";
        /// <summary>护盾刷新语义（symbolic 枚举；只在 `apply_buff:stat=shield_hp` 上消费）。</summary>
        public const string Refresh = "refresh";

        /// <summary>
        /// 批 3 · P1-10：护盾上限**覆盖**（% 最大生命，值域单源 [<see cref="MinShieldMaxCapPct"/>,
        /// <see cref="MaxShieldMaxCapPct"/>]）。缺省/缺键 = 不覆盖（走上限原口 `CurrentCaps` = archetype 帽）。
        /// **只服务** <c>apply_buff:stat=shield_hp</c> 路径（`ExecuteApplyBuff` → `DdBuffs.ApplyShield` 的 capPct）；
        /// `life_shield_pct` 转换出的盾**不携带本上限**（B2 降级裁决 → docs/参数契约.md 挂账）。
        /// **故意不进 <see cref="All"/>**：八键清单是「种子/自检逐键遍历」清单（每个键都有一个非空旧行为种子），
        /// 本键的正确种子是「不落键」（与 field_tag/shatter/shatter_radius 同层），且进 All 会改既有 8 键硬契约。
        /// </summary>
        public const string ShieldMaxCap = "shield_max_cap";

        /// <summary>盾上限覆盖**下界**（% 最大生命）：0% 会把护盾直接扬成 0，属误填（不是「关」——关 = 不写本键）。</summary>
        public const float MinShieldMaxCapPct = 1f;

        /// <summary>盾上限覆盖**上界**（% 最大生命）：500% 已远超任何 archetype 帽（130%），再高就是误填。</summary>
        public const float MaxShieldMaxCapPct = 500f;

        /// <summary>
        /// `heal_resource:zone_duration`（秒）——**语法留口键**（legacy 退役批·R3c）：
        /// 原「命中落点持续回复领域」机制（<c>SkillHealZoneRules</c> + 命中医域钩子 + `HealZoneParams` 解析）
        /// 已整删；本键在语法三链（全局键表 / per-kind 只归 heal_resource / 数值键集）**仍保留登记**，
        /// 只为 v3 冻结件 W07_A08a 仍写该键（golden oracle 对照组）与旧用户库解析容忍——**写了静默无效**
        /// （运行期零消费，全库 v4/v3 源/四表 CSV 实测 0 行声明）。
        /// <para>真删（连语法链）随 R4 留口键清账批；本键从未进 <see cref="All"/> 八键清单（正确种子是「不落键」）。</para>
        /// </summary>
        public const string ZoneDuration = "zone_duration";
        /// <summary>
        /// 召唤真单位（symbolic；只在 `summon` 效果块上消费）。**空串 = 未设 = 原幻影召唤**（存量技能零回归）；
        /// 值域单源 <see cref="SkillSummonUnitCatalog"/>（4 只原版召唤物，wire 取值全小写，
        /// 运行时经 TryNormalize 还原成 Unity 精确 prefab 名）。
        /// </summary>
        public const string Unit = "unit";

        /// <summary>八键固定清单（lint/自检/编辑器逐键遍历）。</summary>
        public static readonly IReadOnlyList<string> All = new[]
        {
            Formation, Refresh, Unit
        };

        /// <summary>符号键（取值不是数字，走词表/标识符校验）。</summary>
        public static readonly IReadOnlyList<string> Symbolic = new[]
        {
            Formation, Refresh, Unit
        };

        /// <summary>
        /// 开关键（只认 0/1）。R3a2 起**为空**：原两枚（field_finisher / overflow）随 payload16 退役批删掉；
        /// 清单与谓词保留形状（四链共用签名不变，后续若新增实体开关键在此登记）。
        /// </summary>
        public static readonly IReadOnlyList<string> Flags = new string[0];

        /// <summary>召唤排布散布半径缺省（米）：`formation` 非 single 且没写 `radius` 时按此散布。</summary>
        public const float DefaultSummonSpread = 2f;

        /// <summary>
        /// 护盾类挂账的缺省存续（秒）：`apply_buff:stat=shield_hp` 与 `heal_resource:overflow=1`
        /// 共用这一个缺省（防两处 25、10 秒双源漂移）。
        /// </summary>
        public const float DefaultShieldDurationSeconds = 10f;

        /// <summary>召唤单价缩放上下限（`scale`，0.5~2.0；越界钳制，0/负数按未声明）。</summary>
        public const float MinSummonScale = 0.5f;
        public const float MaxSummonScale = 2f;

        public static bool IsEntityKey(string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            for (int i = 0; i < All.Count; i++)
            {
                if (string.Equals(All[i], key, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        public static bool IsSymbolicKey(string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            for (int i = 0; i < Symbolic.Count; i++)
            {
                if (string.Equals(Symbolic[i], key, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        public static bool IsFlagKey(string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            for (int i = 0; i < Flags.Count; i++)
            {
                if (string.Equals(Flags[i], key, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        /// <summary>枚举式实体键的真下拉选项（非枚举键返回 null）。</summary>
        public static IReadOnlyList<string> EnumOptionsFor(string key)
        {
            if (string.Equals(key, Formation, StringComparison.Ordinal)) return SkillFormationVocabulary.Names;
            if (string.Equals(key, Refresh, StringComparison.Ordinal)) return SkillShieldRefreshVocabulary.Names;
            // m13：召唤真单位怪池（首项空串 = 幻影；值域单源 SkillSummonUnitCatalog）
            if (string.Equals(key, Unit, StringComparison.Ordinal)) return SkillSummonUnitCatalog.ParamOptions;
            return null;
        }

        /// <summary>
        /// 符号键取值校验（lint 红 + 编辑器回弹共用）：<paramref name="error"/> 是人话错误，
        /// <paramref name="hint"/> 是修正建议。非符号键返回 true。
        /// </summary>
        public static bool TryValidateSymbolicValue(string key, string value, out string error, out string hint)
        {
            error = null;
            hint = null;
            if (!IsSymbolicKey(key)) return true;
            string v = value == null ? "" : value.Trim();
            if (v.Length == 0)
            {
                // 空串 = 未设（照 prefab= 空哨兵范式，refine#2 G4 扩到三个符号键）——
                // 词表红只针对「非空但坏值」；空值走缺省（formation=single / refresh=add）
                return true;
            }

            if (string.Equals(key, Formation, StringComparison.Ordinal))
            {
                SkillFormationMode ignored;
                if (SkillFormationVocabulary.TryParse(v, out ignored)) return true;
                error = "排布形态「" + value + "」不在词表内";
                hint = "合法值：" + SkillFormationVocabulary.WireList;
                return false;
            }

            if (string.Equals(key, Refresh, StringComparison.Ordinal))
            {
                ShieldRefreshMode ignored;
                if (SkillShieldRefreshVocabulary.TryParse(v, out ignored)) return true;
                error = "护盾刷新语义「" + value + "」不在词表内";
                hint = "合法值：" + SkillShieldRefreshVocabulary.WireList;
                return false;
            }

            // m13：`unit` 值域单源 SkillSummonUnitCatalog（4 只原版召唤物；空串已在上面当未设放过）
            if (string.Equals(key, Unit, StringComparison.Ordinal))
            {
                return SkillSummonUnitCatalog.TryValidate(v, out error, out hint);
            }

            return true;
        }

        /// <summary>
        /// 该键是否允许「空值 = 未设」（lint 空值红字豁免单源）。
        /// refine#2 G4：符号键全走这个哨兵（formation / refresh），
        /// 空串 = 未设 = 缺省（single / add），不是错。
        /// m13：新增第四枚符号键 `unit`，空串 = 未设 = 原幻影召唤（存量技能零回归）。
        /// </summary>
        public static bool AllowsEmptyValueAsUnset(string key)
        {
            return IsSymbolicKey(key);
        }
    }

    /// <summary>
    /// 09：一个 `summon` 效果块的参数集合（由 <see cref="TryParse"/> 一次性解析）。
    /// 未声明的键一律回落旧行为：1 个 / 7 秒 / 尺寸 1 / 单体排布。
    /// </summary>
    public sealed class SummonParams
    {
        public static readonly SummonParams Default = new SummonParams();

        /// <summary>`count`：召唤数量（0 = 未声明 → 走 <see cref="BossMechanicRules.DefaultSummonCap"/>，再按同屏上限钳制）。</summary>
        public int Count;
        public bool HasCount;

        /// <summary>`duration`：存续秒数（0 = 未声明 → 走 <see cref="BossMechanicRules.DefaultSummonTtlSeconds"/>，再钳 6~8s；此出口只服务幻影/回落域，Boss 真单位另域 6~30s 见 ClampBossRealSummonTtl（K-B14））。</summary>
        public float LifetimeSeconds;
        public bool HasLifetime;

        /// <summary>`scale`：剪影缩放倍率（1 = 原尺寸）。</summary>
        public float Scale = 1f;
        public bool HasScale;

        /// <summary>`formation`：排布形态（缺省单体）。</summary>
        public SkillFormationMode Formation = SkillFormationMode.Single;
        public bool HasFormation;

        /// <summary>`radius`：排布散布半径（米；0 = 未声明 → 走 <see cref="SkillEntityParamKeys.DefaultSummonSpread"/>）。</summary>
        public float SpreadRadius;
        public bool HasSpreadRadius;

        /// <summary>
        /// `unit`：召真单位时用的 prefab 名（**已归一化**的 Unity 精确名，如 `Charred_Melee_Fader`）。
        /// 空串 = 未设 → 原幻影路径（零回归）。绝不把裸 wire 写进本字段（归一化单源 TryNormalize）。
        /// </summary>
        public string Unit = "";
        public bool HasUnit;

        /// <summary>
        /// `unit` 的原始输入（trim 后）；仅用于「非法值打警告 + 回落幻影」的日志与判据，永不直接进 GetPrefab。
        /// 非法值下 <see cref="HasUnit"/> 为 false、而本字段非空 —— 调用方据此发现「玩家写了但写错了」。
        /// </summary>
        public string UnitRaw = "";

        public bool IsDefault
        {
            get
            {
                if (HasCount) return false;
                if (HasLifetime) return false;
                if (HasScale) return false;
                if (HasFormation) return false;
                if (HasSpreadRadius) return false;
                if (HasUnit) return false;
                if (!string.IsNullOrEmpty(UnitRaw)) return false;
                return true;
            }
        }

        /// <summary>
        /// 实际召唤数量：未声明 = 1（旧行为：一次只出一只幻影）；显式值钳 1~<see cref="BossMechanicRules.MaxSummonCap"/>。
        /// 注意与 <see cref="BossMechanicRules.ClampSummonCap"/> 的分工：那个是对「同屏上限（cap）」钳 3~5，
        /// 不是「本次出几只」，两者不能混用（混用会把「只召 1 只」误钳成 3 只）。
        /// </summary>
        public int EffectiveCount
        {
            get
            {
                int requested = HasCount && Count > 0 ? Count : 1;
                if (requested < 1) requested = 1;
                if (requested > BossMechanicRules.MaxSummonCap) requested = BossMechanicRules.MaxSummonCap;
                return requested;
            }
        }

        public float EffectiveLifetime
        {
            get { return BossMechanicRules.ClampSummonTtl(HasLifetime ? LifetimeSeconds : BossMechanicRules.DefaultSummonTtlSeconds); }
        }

        /// <summary>
        /// **工坊**真单位存续秒数（待办 #20 拆闸，2026-12-09）：钳 6~30（<see cref="BossMechanicRules.ClampSummonTtlWorkshop"/>）。
        /// <para>与 <see cref="EffectiveLifetime"/>（幻影/回落域 6~8；Boss 真单位另域 6~30s，K-B14）**分域不改尺度**：Boss 幻影路径仍读 EffectiveLifetime，
        /// 两者共用同一个 <c>duration</c> 参数、不同的钳制出口（一张尺会把一边改坏——这是本批拆闸的全部原因）。</para>
        /// </summary>
        public float EffectiveLifetimeWorkshop
        {
            get { return BossMechanicRules.ClampSummonTtlWorkshop(HasLifetime ? LifetimeSeconds : BossMechanicRules.DefaultSummonTtlSeconds); }
        }

        public float EffectiveScale
        {
            get { return ClampScale(HasScale ? Scale : 1f); }
        }

        public float EffectiveSpread
        {
            get
            {
                float v = HasSpreadRadius && SpreadRadius > 0f ? SpreadRadius : SkillEntityParamKeys.DefaultSummonSpread;
                if (float.IsNaN(v) || v <= 0f) return SkillEntityParamKeys.DefaultSummonSpread;
                return Math.Clamp(v, 0.5f, 8f);
            }
        }

        /// <summary>缩放钳到 0.5~2.0；NaN/非正回落 1（原尺寸）。</summary>
        public static float ClampScale(float requested)
        {
            if (float.IsNaN(requested) || requested <= 0f) return 1f;
            return Math.Clamp(requested, SkillEntityParamKeys.MinSummonScale, SkillEntityParamKeys.MaxSummonScale);
        }

        public static bool TryParse(SkillParamMap map, out SummonParams parsed, out string error)
        {
            parsed = Default;
            error = null;
            if (map == null || map.IsEmpty) return true;

            var p = new SummonParams();

            if (map.Has("count"))
            {
                float raw;
                if (!map.TryGetFloat("count", out raw) || raw <= 0f)
                {
                    error = "count 取值必须是正数（召唤数量）";
                    return false;
                }
                p.Count = (int)Math.Round(raw);
                p.HasCount = true;
            }

            if (map.Has("duration"))
            {
                float raw;
                if (!map.TryGetFloat("duration", out raw) || raw < 0f)
                {
                    error = "duration 取值必须是非负数字（秒）";
                    return false;
                }
                p.LifetimeSeconds = raw;
                p.HasLifetime = true;
            }

            if (map.Has("scale"))
            {
                float raw;
                if (!map.TryGetFloat("scale", out raw) || raw <= 0f)
                {
                    error = "scale 取值必须是正数（尺寸倍率）";
                    return false;
                }
                p.Scale = raw;
                p.HasScale = true;
            }

            string formationRaw = map.GetRaw(SkillEntityParamKeys.Formation);
            if (!string.IsNullOrEmpty(formationRaw))
            {
                SkillFormationMode mode;
                if (!SkillFormationVocabulary.TryParse(formationRaw, out mode))
                {
                    error = "formation '" + formationRaw + "' 不在词表内（合法值：" + SkillFormationVocabulary.WireList + "）";
                    return false;
                }
                p.Formation = mode;
                p.HasFormation = true;
            }

            if (map.Has("radius"))
            {
                float raw;
                if (!map.TryGetFloat("radius", out raw) || raw < 0f)
                {
                    error = "radius 取值必须是非负数字（米）";
                    return false;
                }
                p.SpreadRadius = raw;
                p.HasSpreadRadius = true;
            }

            // m13：`unit` = 召唤真单位（空串 = 未设 = 原幻影路径，零回归）。
            // 归一化单源 SkillSummonUnitCatalog.TryNormalize（wire 全小写/中文别名 → Unity 精确名）。
            // 非法值的两条纪律同时成立：
            //   ① 本函数**报错**（error 非空 + 返回 false）——与 formation 等符号键同款，叫调用方知道写错了；
            //   ② 但 **parsed 不退回 Default**（下面先把 p 赋给 parsed 再返回）：`count`/`duration`/`formation`
            //      这些结构参数照常生效，只有真单位这一维回落幻影 —— 「不整块放弃」是尘裁决 ⑦ 的原话。
            string unitRaw = map.GetRaw(SkillEntityParamKeys.Unit);
            if (!string.IsNullOrEmpty(unitRaw))
            {
                string v = unitRaw.Trim();
                p.UnitRaw = v;
                if (v.Length > 0)
                {
                    string prefabName;
                    if (!SkillSummonUnitCatalog.TryNormalize(v, out prefabName))
                    {
                        parsed = p;
                        // 拒因单源 SkillSummonUnitCatalog.RejectReason（禁手拼第二份措辞）；
                        // 修正建议取 ExamplesHint（与 lint 红字/运行时回落日志同一张表）。
                        // 前缀只用键名常量（不重述链路/原因）。
                        error = SkillEntityParamKeys.Unit + "=" + v + "："
                            + SkillSummonUnitCatalog.RejectReason(v)
                            + "（" + SkillSummonUnitCatalog.ExamplesHint + "）";
                        return false;
                    }
                    p.Unit = prefabName;
                    p.HasUnit = true;
                }
            }

            parsed = p;
            return true;
        }
    }

    /// <summary>
    /// 09：一个护盾效果块的参数集合（`apply_buff:stat=shield_hp`）。未声明 = 旧行为
    /// （叠加 + 无破碎伤害 + 默认半径）。
    /// </summary>
    public sealed class ShieldParams
    {
        public static readonly ShieldParams Default = new ShieldParams();

        /// <summary>`refresh`：同源再上盾的语义（缺省叠加 = 旧行为）。</summary>
        public ShieldRefreshMode RefreshMode = ShieldRefreshMode.Add;
        public bool HasRefreshMode;

        /// <summary>
        /// 批 3 · P1-10：`shield_max_cap`（% 最大生命）。0 = 未声明 = **不覆盖**（走 archetype 帽）。
        /// 只由 `ApplySingleBuffEntry` 的 `stat=shield_hp` 路径递给 `DdBuffs.ApplyShield` 的 capPct。
        /// </summary>
        public float ShieldMaxCapPct;
        public bool HasShieldMaxCap;

        /// <summary>
        /// 有效上限%（已钳制）：未声明 ⇒ **0**（哨兵，表示不要覆盖）；脏值（NaN/负数）同理归 0；
        /// 有效值钳在 [<see cref="SkillEntityParamKeys.MinShieldMaxCapPct"/>,
        /// <see cref="SkillEntityParamKeys.MaxShieldMaxCapPct"/>]（与语法层同一对常量）。
        /// </summary>
        public float EffectiveShieldMaxCapPct
        {
            get
            {
                if (!HasShieldMaxCap) return 0f;
                if (float.IsNaN(ShieldMaxCapPct) || ShieldMaxCapPct <= 0f) return 0f;
                return Math.Clamp(ShieldMaxCapPct, SkillEntityParamKeys.MinShieldMaxCapPct, SkillEntityParamKeys.MaxShieldMaxCapPct);
            }
        }

        public bool IsDefault
        {
            get
            {
                if (HasRefreshMode) return false;
                if (HasShieldMaxCap) return false;
                return true;
            }
        }

        public static bool TryParse(SkillParamMap map, out ShieldParams parsed, out string error)
        {
            parsed = Default;
            error = null;
            if (map == null || map.IsEmpty) return true;

            var p = new ShieldParams();

            string refreshRaw = map.GetRaw(SkillEntityParamKeys.Refresh);
            if (!string.IsNullOrEmpty(refreshRaw))
            {
                ShieldRefreshMode mode;
                if (!SkillShieldRefreshVocabulary.TryParse(refreshRaw, out mode))
                {
                    error = "refresh '" + refreshRaw + "' 不在词表内（合法值：" + SkillShieldRefreshVocabulary.WireList + "）";
                    return false;
                }
                p.RefreshMode = mode;
                p.HasRefreshMode = true;
            }

            // 批 3 · P1-10：盾上限覆盖%（与语法层 CheckPayloadExtensions 同区间常量，双道保险）
            if (map.Has(SkillEntityParamKeys.ShieldMaxCap))
            {
                float raw;
                if (!map.TryGetFloat(SkillEntityParamKeys.ShieldMaxCap, out raw)
                    || float.IsNaN(raw)
                    || raw < SkillEntityParamKeys.MinShieldMaxCapPct
                    || raw > SkillEntityParamKeys.MaxShieldMaxCapPct)
                {
                    error = "shield_max_cap 取值必须是 " + SkillParamSyntax.Fmt(SkillEntityParamKeys.MinShieldMaxCapPct)
                            + "~" + SkillParamSyntax.Fmt(SkillEntityParamKeys.MaxShieldMaxCapPct) + "（% 最大生命）";
                    return false;
                }
                p.ShieldMaxCapPct = raw;
                p.HasShieldMaxCap = true;
            }

            parsed = p;
            return true;
        }
    }

    /// <summary>
    /// C 波 · S3 · C8（闪身步）：受击闪烁的两个参数包（`blink_distance` / `blink_pierce`）。
    ///
    /// <para><b>为什么没有次数字段</b>（规格 M3 单源）：能否闪 = 账本 `HitImmune` 条目还有没有 `Charges`，
    /// 本包只描述「闪多远、能不能穿怪」。历史草案的第二个计数键已永久删除（第二套计数器会让
    /// 「持有层即免疫」（G1）与「闪烁层用尽即不免疫」（G3）两句互相矛盾）。</para>
    ///
    /// <para><b>缺省不等于关</b>：只要技能授了 `hit_immune` 就带闪烁（缺省 4 米 + 可穿怪，规格 G2）；
    /// 两键不写就吃缺省，不存在「只免疫不闪」的开关（想只免疫就不该授 `hit_immune`）。</para>
    /// </summary>
    public sealed class BlinkParams
    {
        public static readonly BlinkParams Default = new BlinkParams();

        /// <summary>`blink_distance`：闪烁距离（米）。未写 = <see cref="BlinkOnHitRules.DefaultBlinkDistanceMeters"/>。
        public float DistanceMeters = BlinkOnHitRules.DefaultBlinkDistanceMeters;
        public bool HasDistance;

        /// <summary>`blink_pierce`：0/1，1 = 可穿怪（缺省）。原值保留在 <see cref="PierceRaw"/> 供单源判定。
        public float PierceRaw;
        public bool HasPierce;

        /// <summary>生效距离（已钳制）：判据单源 <see cref="BlinkOnHitRules.EffectiveDistance"/>（与语法层同一对边界常量）。</summary>
        public float EffectiveDistance { get { return BlinkOnHitRules.EffectiveDistance(HasDistance, DistanceMeters); } }

        /// <summary>是否穿怪（缺省 true）：判据单源 <see cref="BlinkOnHitRules.EffectivePierce"/>。</summary>
        public bool EffectivePierce { get { return BlinkOnHitRules.EffectivePierce(HasPierce, PierceRaw); } }

        public bool IsDefault { get { return !HasDistance && !HasPierce; } }

        /// <summary>
        /// 从效果块参数里解析两个键（与 <see cref="ShieldParams.TryParse"/> 同一范式：解析失败给错，不静默改语义）。
        /// 语法层（<c>SkillParamRules.CheckPayloadExtensions</c>）已经先一道硬拒，本处是第二道（手改 json / 编辑器直构）。
        /// </summary>
        public static bool TryParse(SkillParamMap map, out BlinkParams parsed, out string error)
        {
            parsed = Default;
            error = null;
            if (map == null || map.IsEmpty) return true;

            var p = new BlinkParams();

            if (map.Has(BlinkOnHitRules.BlinkDistanceKey))
            {
                float raw;
                if (!map.TryGetFloat(BlinkOnHitRules.BlinkDistanceKey, out raw)
                    || float.IsNaN(raw)
                    || raw < BlinkOnHitRules.MinBlinkDistanceMeters
                    || raw > BlinkOnHitRules.MaxBlinkDistanceMeters)
                {
                    error = BlinkOnHitRules.BlinkDistanceKey + " 取值必须是 "
                            + SkillParamSyntax.Fmt(BlinkOnHitRules.MinBlinkDistanceMeters) + "~"
                            + SkillParamSyntax.Fmt(BlinkOnHitRules.MaxBlinkDistanceMeters) + "（米）";
                    return false;
                }
                p.DistanceMeters = raw;
                p.HasDistance = true;
            }

            if (map.Has(BlinkOnHitRules.BlinkPierceKey))
            {
                float raw;
                if (!map.TryGetFloat(BlinkOnHitRules.BlinkPierceKey, out raw) || (raw != 0f && raw != 1f))
                {
                    error = BlinkOnHitRules.BlinkPierceKey + " 只能是 0 或 1";
                    return false;
                }
                p.PierceRaw = raw;
                p.HasPierce = true;
            }

            parsed = p;
            return true;
        }
    }

    /// <summary>
    /// C 波 · S2 · C1（免死金牌）：触发载荷的三个参数包（`on_lethal_heal_pct` / `on_lethal_cleanse` /
    /// `on_lethal_cd_s`）。
    ///
    /// <para><b>只服务 `apply_buff:stat=death_ward`</b>：三个键在语法层只归 `apply_buff`（per-kind 白名单），
    /// 而真正消费它们的只有「护印落账」那一条分支（<c>SkillPayloadExecutor.ApplySingleBuffEntry</c>）；
    /// 写别的 stat 由 lint 红 `on_lethal_keys_without_death_ward` 说清。</para>
    ///
    /// <para><b>解析的产物是一份快照</b>（<see cref="DeathWardSavePlan"/>）：本包不持有触发时刻的量
    /// （当前血/上限血/该技还在不在），那些在 <c>DeathWardSaveRuntime.OnSaved</c> 现取。</para>
    /// </summary>
    public sealed class OnLethalParams
    {
        public static readonly OnLethalParams Default = new OnLethalParams();

        /// <summary>折好的计划（三键全缺省 ⇒ <see cref="DeathWardSavePlan.None"/>，运行时整段 inert）。</summary>
        public DeathWardSavePlan Plan = DeathWardSavePlan.None;

        public bool IsDefault { get { return !Plan.HasAny; } }

        /// <summary>
        /// 从效果块参数里解析三键（与 <see cref="ShieldParams.TryParse"/> / <see cref="BlinkParams.TryParse"/> 同范式：
        /// 解析失败给错，不静默改语义）。**钳制不在这里**——数值折算是 <see cref="DeathWardSaveRules.ResolveSavePlan"/>
        /// 的单一职责（NaN/负值回落 0、超上限钳到上限），本方法只管「值是不是数字 / 词是不是四选一」。
        /// </summary>
        public static bool TryParse(SkillParamMap map, out OnLethalParams parsed, out string error)
        {
            parsed = Default;
            error = null;
            if (map == null || map.IsEmpty) return true;

            float healPct = 0f;
            float cd = 0f;
            string cleanseRaw = null;

            if (map.Has(DeathWardSaveRules.OnLethalHealPctKey))
            {
                if (!map.TryGetFloat(DeathWardSaveRules.OnLethalHealPctKey, out healPct))
                {
                    error = DeathWardSaveRules.OnLethalHealPctKey + " 的取值 '"
                            + map.GetRaw(DeathWardSaveRules.OnLethalHealPctKey) + "' 不是数字";
                    return false;
                }
            }

            if (map.Has(DeathWardSaveRules.OnLethalCooldownKey))
            {
                if (!map.TryGetFloat(DeathWardSaveRules.OnLethalCooldownKey, out cd))
                {
                    error = DeathWardSaveRules.OnLethalCooldownKey + " 的取值 '"
                            + map.GetRaw(DeathWardSaveRules.OnLethalCooldownKey) + "' 不是数字";
                    return false;
                }
            }

            if (map.Has(DeathWardSaveRules.OnLethalCleanseKey))
            {
                cleanseRaw = map.GetRaw(DeathWardSaveRules.OnLethalCleanseKey);
                bool hasCleanse;
                SkillCleanseScope scope;
                if (!DeathWardSaveRules.TryParseCleanse(cleanseRaw, out hasCleanse, out scope))
                {
                    error = DeathWardSaveRules.OnLethalCleanseKey + " 的取值 '" + cleanseRaw + "' 非法（合法值："
                            + DeathWardSaveRules.CleanseWireList + "）";
                    return false;
                }
            }

            var p = new OnLethalParams { Plan = DeathWardSaveRules.ResolveSavePlan(healPct, cleanseRaw, cd) };
            parsed = p;
            return true;
        }
    }

    /// 09：排布与领域判定的**纯函数**内核（可单测、零 Unity）。
    /// 排布跟随 <see cref="BossMechanicRules.ComputeObstacleOffsets"/> 的既有范式：
    /// 返回**相对中心**的水平偏移（Y 恒 0，宿主自行贴地），数量恒等于 <see cref="SummonParams.EffectiveCount"/>。
    /// </summary>
    public static class SkillEntityLayout
    {
        /// <summary>
        /// 按排布形态算出各召唤物/创造物相对中心的水平偏移。
        /// `random` 用施法者+技能名做确定性种子（同一次施放可复现，xUnit 可断言）。
        /// </summary>
        public static IReadOnlyList<DdVec3> ComputeOffsets(SummonParams p, int casterSeed, int skillSeed)
        {
            int n = p != null ? p.EffectiveCount : 1;
            if (n <= 1) return new[] { DdVec3.Zero };

            float radius = p != null ? p.EffectiveSpread : SkillEntityParamKeys.DefaultSummonSpread;
            SkillFormationMode mode = p != null ? p.Formation : SkillFormationMode.Single;
            var list = new List<DdVec3>(n);

            switch (mode)
            {
                case SkillFormationMode.Line:
                {
                    // 横列：沿 +X 一字排开，间距按散布半径缩放（至少 0.8m，防叠在一起）
                    float spacing = Math.Max(0.8f, radius * 0.6f);
                    float half = (n - 1) * 0.5f;
                    for (int i = 0; i < n; i++)
                    {
                        list.Add(new DdVec3((i - half) * spacing, 0f, 0f));
                    }
                    return list;
                }
                case SkillFormationMode.Random:
                {
                    // 确定性伪随机（LCG）：同种子必出同一组偏移，避免 xUnit 不定
                    uint state = (uint)(casterSeed * 73856093 ^ skillSeed * 19349663 ^ n * 83492791);
                    if (state == 0) state = 0x9E3779B9u;
                    for (int i = 0; i < n; i++)
                    {
                        state = state * 1664525u + 1013904223u;
                        float a = (state >> 8) / 16777216f;                 // 0..1
                        state = state * 1664525u + 1013904223u;
                        float r = (state >> 8) / 16777216f;                 // 0..1
                        float angle = a * 2f * MathF.PI;
                        float dist = radius * (0.35f + 0.65f * r);
                        list.Add(new DdVec3(MathF.Cos(angle) * dist, 0f, MathF.Sin(angle) * dist));
                    }
                    return list;
                }
                case SkillFormationMode.Circle:
                default:
                {
                    for (int i = 0; i < n; i++)
                    {
                        float angle = (2f * MathF.PI * i) / n;
                        list.Add(new DdVec3(MathF.Cos(angle) * radius, 0f, MathF.Sin(angle) * radius));
                    }
                    return list;
                }
            }
        }
    }

    /// <summary>
    /// 09：一个效果块的实体面参数包（summon / 护盾 / 领域三个解析结果一次缓存，避免每次 tick 重解字符串）。
    /// </summary>
    public sealed class SkillEntityParamsBundle
    {
        /// <summary>
        /// ⚠ **生产无消费方**（仅 xUnit 读）。工坊召唤的真实入口是
        /// `SkillPayloadExecutor.ExecuteSummon` 直读 `PayloadPlan.RawParams`——只有这样才能同时拿到
        /// `UnitRaw`（玩家写了但写错的值）从而保留「打警告 + 回落幻影，不整块放弃」的语义。
        /// 改成读 `bundle.Summon` 会静默落 `SummonParams.Default`（解析失败时），丢掉 ⑦ 语义——禁。
        /// 锁：`tests/BossMechanicRulesTests.SourceLock_ExecuteSummonReadsRawParams_NotBundleSummon`。
        /// </summary>
        public SummonParams Summon = SummonParams.Default;
        public ShieldParams Shield = ShieldParams.Default;
        // C 波 · S3 · C8：受击闪烁参数（不持次数）；未写两键 = 全缺省，不影响任何既有效果块。
        public BlinkParams Blink = BlinkParams.Default;
        // C 波 · S2 · C1：免死触发的三键（只服务 apply_buff:stat=death_ward）；未写 = 全缺省 = 今天的行为。
        public OnLethalParams OnLethal = OnLethalParams.Default;

        public bool IsDefault
        {
            get
            {
                return Summon.IsDefault && Shield.IsDefault
                    && Blink.IsDefault && OnLethal.IsDefault;
            }
        }
    }

    /// <summary>
    /// 09：效果块实体参数的解析缓存（**按 <see cref="SkillParamMap"/> 实例引用**做键：编译期一次成型、不可变，
    /// 同一效果块重复执行不重解析）。与 11 的 PayloadSemanticsCache 同思路，但放在 Core 里以便 xUnit 直接验证。
    /// 解析失败时记入错误串并退回全缺省（= 旧行为），不静默改语义；调用端负责记日志。
    /// </summary>
    public static class SkillEntityParamsCache
    {
        private sealed class Entry
        {
            public SkillParamMap Source;
            public SkillEntityParamsBundle Bundle;
            public string Error;
        }

        private static readonly List<Entry> s_entries = new List<Entry>();
        // 容量：全仓 505+ 行技能 × 每行 1~4 个效果块 ≈ 上千条目；给足 4096 避免频繁清空导致重解析抖动（
        // 溢出不报错，清空重建即可——纯性能兑付，不影响语义）。
        private const int MaxEntries = 4096;

        /// <summary>按效果块原文取参数包（引用相等即命中缓存）。</summary>
        public static SkillEntityParamsBundle Get(SkillParamMap source)
        {
            string ignored;
            return Get(source, out ignored);
        }

        /// <summary>按效果块原文取参数包，并回传解析错误（无错返回 null）。</summary>
        public static SkillEntityParamsBundle Get(SkillParamMap source, out string error)
        {
            error = null;
            if (source == null || source.IsEmpty) return EmptyBundle;

            for (int i = 0; i < s_entries.Count; i++)
            {
                if (ReferenceEquals(s_entries[i].Source, source))
                {
                    error = s_entries[i].Error;
                    return s_entries[i].Bundle;
                }
            }

            var bundle = new SkillEntityParamsBundle();
            string err = null;
            SummonParams summon;
            string e1;
            // ⚠ 本行是 `bundle.Summon` 的**唯一写入点**；生产路径不读它（见字段注释：ExecuteSummon 直读 RawParams）。
            if (SummonParams.TryParse(source, out summon, out e1)) bundle.Summon = summon;
            else err = e1;
            ShieldParams shield;
            string e2;
            if (ShieldParams.TryParse(source, out shield, out e2)) bundle.Shield = shield;
            else if (err == null) err = e2;
            // C 波 · S3 · C8：闪烁两键（只服务 apply_buff:stat=hit_immune，与护盾/领域同一遍解析）。
            BlinkParams blink;
            string e4;
            if (BlinkParams.TryParse(source, out blink, out e4)) bundle.Blink = blink;
            else if (err == null) err = e4;
            // C 波 · S2 · C1：免死触发三键（只服务 apply_buff:stat=death_ward，同一遍解析）。
            OnLethalParams onLethal;
            string e5;
            if (OnLethalParams.TryParse(source, out onLethal, out e5)) bundle.OnLethal = onLethal;
            else if (err == null) err = e5;

            if (s_entries.Count >= MaxEntries) s_entries.Clear();
            s_entries.Add(new Entry { Source = source, Bundle = bundle, Error = err });
            error = err;
            return bundle;
        }

        /// <summary>空参数包（全缺省 = 旧行为）。</summary>
        public static readonly SkillEntityParamsBundle EmptyBundle = new SkillEntityParamsBundle();

        /// <summary>
        /// 清空缓存。src 实调用点（refine#3 据实核对）：
        ///   * `SkillSystem.ResetOnExitWorld()`——退出世界/重生清空（`SkillSystem.cs:1322`）；
        ///   * `SkillPayloadExecutor.ClearSemanticsCache()`——全仓唯一调用者是 `PassiveRuntime.ResetOnExitWorld`
        ///     （`PassiveRuntime.cs:1311`），同样属退出世界链。
        /// 即：**两个入口都在“退出世界”链上**，编辑器重编**没有**调用本方法（不存在“编辑器重编失效点”）。
        /// 无害原因：本缓存按 `SkillParamMap` **引用相等**命中，编辑器试放时每发都是新建参数对象，
        /// 天然恒 miss、直接重解析，旧条目只是驻留内存（MaxEntries=4096 满即清底），不产生语义错读。
        /// </summary>
        public static void Clear()
        {
            s_entries.Clear();
        }

        /// <summary>当前缓存条目数（自检 / 性能预算用）。</summary>
        public static int Count { get { return s_entries.Count; } }
    }

    /// <summary>
    /// 09：召唤登记表的**共享上限与淘汰口径**（纯函数，零 Unity）：
    ///   * 幻影/工坊上限单源 <see cref="BossMechanicRules.ClampSummonCap"/>（3~5）——与 M5 幻影上限同一张表；
    ///   * **召根真单位例外**：同源上限由 <see cref="BossMechanicRules.SummonUnitCapFor"/> 定档（成组闸特例 15），
    ///     腾位时必须走 <see cref="SelectEvictionsForCap"/>（已定档值直用），禁再过 <see cref="CapFor"/> 二次钳制；
    ///   * **淘汰只动同来源**：payload 召唤 / 机制召唤分属不同 key，互不残杀（旧实现对 list[0]
    ///     无差别淘汰，会把其它来源的幻影提前清掉）。
    /// </summary>
    public static class SkillSummonRoster
    {
        /// <summary>共享登记表上限（3~5，单源 BossMechanicRules）。</summary>
        public static int CapFor(int requestedCount)
        {
            return BossMechanicRules.ClampSummonCap(requestedCount);
        }

        /// <summary>
        /// 选出本次施法需要**腾位淘汰**的登记下标（升序，最老优先，且只取同来源）。
        /// 口径：本次要出 <paramref name="incoming"/> 只，则本来源最多只能留 cap - incoming 只；
        /// 超出部分从「本来源最老」开始淘汰，永不碰其它来源。
        ///
        /// <para>
        /// <b>本入口 = 幻影口径</b>：<paramref name="cap"/> 会被 <see cref="CapFor"/> 钳进 3~5（幻影治理闸）。
        /// 真单位召根（S02 成组闸特例 15）等**调用方已自行定档**的场景必须走
        /// <see cref="SelectEvictionsForCap"/>，否则 15 会被这里二次钳回 5 —— 一次施放 15 只当场被自己抢掉 10 只
        /// （m14 端内回归 FAIL1：日志 spawned=15 cap=15，实际同屏 plateau=5）。
        /// </para>
        /// </summary>
        public static IReadOnlyList<int> SelectEvictions(
            IReadOnlyList<string> sourceKeysInOrder,
            string sourceKey,
            int cap,
            int incoming)
        {
            return SelectEvictionsForCap(sourceKeysInOrder, sourceKey, CapFor(cap), incoming);
        }

        /// <summary>
        /// 同 <see cref="SelectEvictions"/>，但 <paramref name="effectiveCap"/> 是**调用方已定档的同源上限**，
        /// 本方法**不再**过 <see cref="CapFor"/> / <see cref="BossMechanicRules.ClampSummonCap"/>。
        /// <para>
        /// 分域纪律（禁互相借用）：幻影/工坊路径传 <see cref="CapFor"/> 的结果，召根真单位传
        /// <see cref="BossMechanicRules.SummonUnitCapFor"/> 的结果（成组闸特例 15）。两个域各自在自己的入口钳，
        /// 本方法只负责「按给定上限算腾位下标」——上限语义在上游，下游重钳就是把上游裁决作废。
        /// </para>
        /// </summary>
        public static IReadOnlyList<int> SelectEvictionsForCap(
            IReadOnlyList<string> sourceKeysInOrder,
            string sourceKey,
            int effectiveCap,
            int incoming)
        {
            var result = new List<int>();
            if (sourceKeysInOrder == null || sourceKeysInOrder.Count == 0) return result;
            if (string.IsNullOrEmpty(sourceKey)) return result;

            int room = Math.Max(0, Math.Max(0, effectiveCap) - Math.Max(1, incoming));
            int own = 0;
            for (int i = 0; i < sourceKeysInOrder.Count; i++)
            {
                if (IsSameSource(sourceKeysInOrder[i], sourceKey)) own++;
            }
            int need = own - room;
            if (need <= 0) return result;

            for (int i = 0; i < sourceKeysInOrder.Count && need > 0; i++)
            {
                if (!IsSameSource(sourceKeysInOrder[i], sourceKey)) continue;
                result.Add(i);
                need--;
            }
            return result;
        }

        public static bool IsSameSource(string a, string b)
        {
            if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return false;
            return string.Equals(a.Trim(), b.Trim(), StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// 09 refine#2：**句柄化**登记表容器（纯 C#、零 Unity，可单测）。
    /// 为什么不用「按 ctx 引用批量删」：同一次施法/同一条上下文可能先后造出多片域
    /// （引导复起、同一 ctx 二次 Spawn），按引用删会把无辜的那一片一起清掉；句柄做到
    /// 「谁登记谁注销」——一片域在手，销毁一片就只少一片。
    /// </summary>
    public sealed class FieldSlotRegistry<T> where T : class
    {
        private sealed class Slot
        {
            public int Handle;
            public T Value;
            public float ExpireAt;
        }

        private readonly List<Slot> _slots = new List<Slot>();
        private int _next = 1;

        /// <summary>当前登记数。</summary>
        public int Count { get { return _slots.Count; } }

        /// <summary>登记一项，返回句柄（&gt;0）；<paramref name="value"/> 为 null 返回 0（未登记）。</summary>
        public int Register(T value, float expireAt)
        {
            if (value == null) return 0;
            int handle = _next++;
            if (_next <= 0) _next = 2;   // 溢出保护（实际不可能，但不让句柄变成 0/负数）
            _slots.Add(new Slot { Handle = handle, Value = value, ExpireAt = expireAt });
            return handle;
        }

        /// <summary>按句柄精确注销；句柄不存在/已注销返回 false（幂等，不抛）。</summary>
        public bool Unregister(int handle)
        {
            if (handle <= 0) return false;
            for (int i = 0; i < _slots.Count; i++)
            {
                if (_slots[i].Handle != handle) continue;
                _slots.RemoveAt(i);
                return true;
            }
            return false;
        }

        /// <summary>按句柄取项；不存在返回 null。</summary>
        public T Get(int handle)
        {
            if (handle <= 0) return null;
            for (int i = 0; i < _slots.Count; i++)
            {
                if (_slots[i].Handle == handle) return _slots[i].Value;
            }
            return null;
        }

        /// <summary>现存项（按登记顺序；调用方只读）。</summary>
        public IReadOnlyList<T> Items
        {
            get
            {
                var list = new List<T>(_slots.Count);
                for (int i = 0; i < _slots.Count; i++) list.Add(_slots[i].Value);
                return list;
            }
        }

        /// <summary>清过期/已死项（<paramref name="stillAlive"/> 返回 false 也清）。</summary>
        public void Prune(float now, Func<T, bool> stillAlive)
        {
            for (int i = _slots.Count - 1; i >= 0; i--)
            {
                Slot slot = _slots[i];
                if (slot.Value == null || now > slot.ExpireAt || (stillAlive != null && !stillAlive(slot.Value)))
                {
                    _slots.RemoveAt(i);
                }
            }
        }

        /// <summary>清空（退出世界/重生）。</summary>
        public void Clear()
        {
            _slots.Clear();
        }
    }

    /// <summary>
    /// legacy 退役批·R4c（尘拍 2026-12-12 乙：永久留口 + 全标已废弃）：投送域**已删机制**的两个留口键。
    /// <para>区域跟随恢复批（zone-follow，2026-12-20）：`follow_caster` 已恢复现役（键名单源
    /// <see cref="ZoneFollowRules.ParamKey"/>），从本类摘除。</para>
    /// <para>单源常量。白名单（<see cref="SkillParamRules.DeliveryParamKeys"/>）仍按历史写法用字面量列出，
    /// 但 lint 黄码与标签展示只引用本类——源码锁
    /// <c>DeliveryExclusiveOwnershipTests.C35_LintUsesTheSingleSource_NoOwnWhitelist</c> 明令
    /// <c>SkillDefV3Lint.cs</c> 里不得出现这三个键的字面量（防 lint 又抄一份「键→形态」表）。</para>
    /// <para>键仍然合法可写（冻结件历史字节必须能编译），但运行期零消费 ⇒ 写了不生效。</para>
    /// </summary>
    public static class RetiredLegacyDeliveryKeys
    {
        /// <summary>`pattern`（投送域五值弹道预设）——机制已随 R3a 整删，散开角自动 (数量−1)×12°。</summary>
        public const string Pattern = "pattern";
        /// <summary>`inverse_target_scale`（目标反比缩放）——机制已随片 4c-1 整删，运行期恒 1.0。</summary>
        public const string InverseTargetScale = "inverse_target_scale";
    }
}
