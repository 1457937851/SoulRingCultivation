using System;
using System.Collections.Generic;
using System.Text;

namespace DouluoDalu
{
    /// <summary>
    /// V3 被动效果容器（S1 三顶层键 <c>passive_effects</c> / <c>passive_condition</c> / <c>scope_tag</c>）的
    /// **值域与折叠唯一真源**（规格 passive-pool-spec §1.3）。
    ///
    /// 三条设计铁律：
    /// 1. **键白名单不写第二份**：效果键复用 <see cref="SkillParamRules.EffectKeys"/>（36 键，含对敌槽 `hit_slow_pct`），
    ///    条件键 = <see cref="SkillParamRules.ConditionKeys"/> 去掉已顶层化的 <c>chance</c>/<c>icd</c>（余 7 键），
    ///    流派标签复用 <see cref="PassiveScopeTags.AllTags"/>（18 词）。本类只做「折叠 → 喂既有谓词」，
    ///    判据（白名单 / 非数字 / 写 0 / 值域 / trigger 不接受 condition）全部落在既有
    ///    <see cref="SkillParamRules.TryParseEffects"/> / <see cref="SkillParamRules.TryParseCondition"/> 里。
    /// 2. **折叠口径与线语法同源**：<see cref="Fold"/> 直接调 <see cref="SkillDefV3ParamCodec.BuildRaw"/>（键 Ordinal 升序、
    ///    `;` 分项、首 `=` 切键值、值逐字节保真）——与 CSV `effects` / `condition` 列、`target_params` 完全同一套写法，
    ///    因此迁移（CSV→V3）与校验（V3 lint）看到的是同一串字符。
    /// 3. **空对象是合法缺省**：三键默认 `{}` / `""`，本类对空输入一律 return true。语义面的判断（「被动定义必然无感」
    ///    红码 <c>passive_effects_required</c>、主动写被动键黄码等）归 04 lint（S3 片），不在 schema 层拦——
    ///    否则 506 条既有定义（全部空）会被 schema 拒收。
    /// </summary>
    public static class PassiveDefParamRules
    {
        /// <summary>
        /// 含被动效果容器的最低 <c>def_version</c>（规格 §8 决策⑦「def_version 提到 2」的唯一常量出处）。
        /// 语义：**该定义写了三键之一** ⇒ 老端（不认识三键，见 <c>SkillDefV3Json</c> 的 `default: SkipValue()`）
        /// 会「收下定义但静默无效果」；此标记让日志/口碑排查能一眼分辨「旧定义」与「需要新端的定义」。
        /// 只约束写入侧（新落库的 9 条被动 = 2）；读取侧不洗值（<c>CheckRange</c> 下界仍是 1，既有 506 条 0 红）。
        /// </summary>
        public const int ContainerDefVersion = 2;

        /// <summary>
        /// `passive_condition` 的键域 = <see cref="SkillParamRules.ConditionKeys"/> 去掉 `chance` / `icd`
        /// （两键已顶层化，重复写在容器里会造第二份口径）。派生而非手写：词表增删自动跟随。
        /// </summary>
        public static readonly IReadOnlyList<string> ConditionKeyList = BuildConditionKeyList();

        private static IReadOnlyList<string> BuildConditionKeyList()
        {
            var list = new List<string>(SkillParamRules.ConditionKeys.Count);
            for (int i = 0; i < SkillParamRules.ConditionKeys.Count; i++)
            {
                string key = SkillParamRules.ConditionKeys[i];
                if (string.Equals(key, SkillParamRules.ChanceKey, StringComparison.Ordinal)) continue;
                if (string.Equals(key, SkillParamRules.IcdKey, StringComparison.Ordinal)) continue;
                list.Add(key);
            }
            return list;
        }

        /// <summary>
        /// 有序字典 → `k=v;k=v`（键 Ordinal 升序；空字典 → 空串）。与 CSV 列、`target_params` 同一线语法。
        /// </summary>
        public static string Fold(Dictionary<string, string> dict)
        {
            return SkillDefV3ParamCodec.BuildRaw(dict);
        }

        /// <summary>
        /// `passive_effects` 值域校验：折叠后直接喂既有 <see cref="SkillParamRules.TryParseEffects"/>
        /// （键 ⊂ 35 效果键、值 = 有限数字、**负值合法、0 非法**）。空字典视为缺省，返回 true。
        /// </summary>
        public static bool TryValidateEffects(Dictionary<string, string> effects, out string error)
        {
            error = null;
            if (effects == null || effects.Count == 0) return true;
            SkillParamMap map;
            return SkillParamRules.TryParseEffects(Fold(effects), out map, out error);
        }

        /// <summary>
        /// `passive_condition` 值域校验：先按本容器的键域拒掉已顶层化的 `chance`/`icd`（专属文案，指回顶层字段），
        /// 再折叠喂既有 <see cref="SkillParamRules.TryParseCondition"/>（白名单、`trigger=none` 不收条件、
        /// `include_self` 只认 0/1、`icd` 值域、未知键五条判据都在那边）。空字典视为缺省，返回 true。
        /// </summary>
        public static bool TryValidateCondition(PassiveTrigger trigger, Dictionary<string, string> condition, out string error)
        {
            error = null;
            if (condition == null || condition.Count == 0) return true;
            if (condition.ContainsKey(SkillParamRules.ChanceKey))
            {
                error = "passive_condition 不接受 '" + SkillParamRules.ChanceKey
                        + "'（已顶层化为 chance 字段，重复书写会造第二份口径）";
                return false;
            }
            if (condition.ContainsKey(SkillParamRules.IcdKey))
            {
                error = "passive_condition 不接受 '" + SkillParamRules.IcdKey
                        + "'（已顶层化为 icd 字段，重复书写会造第二份口径）";
                return false;
            }
            SkillParamMap map;
            return SkillParamRules.TryParseCondition(trigger, Fold(condition), out map, out error);
        }

        /// <summary>
        /// `scope_tag` 值域校验：空串（缺省 = 通用）或 <see cref="PassiveScopeTags.AllTags"/> 18 词之一。
        /// 归一口径（去空白 + 小写）与运行时 <see cref="PassiveEngine.EvaluateScopeModifier"/> 同一谓词，
        /// 因此「V3 写得进」⇔「引擎匹配得上」，不再出现 `sword` 这类永不匹配的死标签。
        /// </summary>
        public static bool TryValidateScopeTag(string tag, out string error)
        {
            error = null;
            if (string.IsNullOrEmpty(PassiveScopeTags.Normalize(tag))) return true;
            if (PassiveScopeTags.IsKnown(tag)) return true;
            var sb = new StringBuilder();
            for (int i = 0; i < PassiveScopeTags.AllTags.Count; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append(PassiveScopeTags.AllTags[i]);
            }
            error = "scope_tag '" + tag + "' 不是流派标签（合法：留空 = 通用，或 " + sb + "）";
            return false;
        }

        /// <summary>该定义是否写了被动效果容器（三键任一非空；`{}` / `""` 不算）。</summary>
        public static bool HasContainer(SkillDefV3 def)
        {
            if (def == null) return false;
            if (def.PassiveEffects != null && def.PassiveEffects.Count > 0) return true;
            if (def.PassiveCondition != null && def.PassiveCondition.Count > 0) return true;
            return !string.IsNullOrEmpty(PassiveScopeTags.Normalize(def.ScopeTag));
        }

        /// <summary>
        /// `def_version` 与容器的匹配校验（写入侧口径）：写了三键之一 ⇒ `def_version` 必须 ≥
        /// <see cref="ContainerDefVersion"/>（否则老端排查时看不出「这条需要新端」）。
        /// 只有容器非空时才判，因此既有 506 条 `def_version=1` 的空容器定义零影响。
        /// </summary>
        public static bool TryValidateDefVersion(SkillDefV3 def, out string error)
        {
            error = null;
            if (!HasContainer(def)) return true;
            if (def.DefVersion >= ContainerDefVersion) return true;
            error = "定义写了被动效果容器（passive_effects/passive_condition/scope_tag），def_version 必须 ≥ "
                    + ContainerDefVersion.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "（当前 " + def.DefVersion.ToString(System.Globalization.CultureInfo.InvariantCulture) + "）";
            return false;
        }

        /// <summary>
        /// 写完被动容器后抬 `def_version`（**只抬不降**）：容器非空且 `DefVersion &lt; ContainerDefVersion`
        /// ⇒ 抬到 2。防「面板没入口改 def_version（已收隐藏）」+「写容器 ⇒ lint 红 passive_def_version_too_low
        /// ⇒ 保存被拦」的死锁路径（Core 单源，面板/迁移只调用）。
        /// <para>挂点 = <c>SkillForgeEditing.SetValue</c> 的被动容器写路径（整字典 / 子键 / 前缀子键 / scope_tag 四条）；
        /// 清空容器 ⇒ 不抬不降（只抬语义）。</para>
        /// <para>历史：fieldlab-w1 分支（feat/forge-fieldlab-w1@8dca6b18，未合入）曾同名实现过同一函数；
        /// 批 C P1（2026-12-11）按决策 3 自实现、不依赖该分支合并，冲突面已登记到 P1 施工报告。</para>
        /// </summary>
        public static void EnsureContainerDefVersion(SkillDefV3 def)
        {
            if (def == null) return;
            if (!HasContainer(def)) return;
            if (def.DefVersion >= ContainerDefVersion) return;
            def.DefVersion = ContainerDefVersion;
        }

        // ---------------- 消费面判据（被动入池波 · S3 lint 单源；白名单/值域仍在既有谓词里） ----------------

        /// <summary>
        /// 今日引擎零消费的 condition 键（lint 黄 <c>passive_condition_key_not_consumed</c> 的单源）。
        /// 实读（passive-pool-spec §4.3 grep 实证）：`stack` 只在 <see cref="BuffSemanticsRules"/> 出现、
        /// `distance` 只在投送参数出现，被动 condition 里两个词都无人读取——写它们等于白写。
        /// **a2 纯报废（legacy 退役批·R1a）**：`radius` / `duration` 连机制一起退役——光环与真身领域恒缺省
        /// 12 米持续展开（<see cref="PassiveEngineRules.DefaultAuraRadius"/>），事件包时长恒走宿主缺省；
        /// 两个键已无引擎读点，写它们同样是白写，故归零消费黄。
        /// 四条仍保留在 <see cref="SkillParamRules.ConditionKeys"/> 词表里（CSV 历史行兼容），只在 lint 提醒。
        /// </summary>
        public static readonly IReadOnlyList<string> ZeroConsumedConditionKeys = new[] { "stack", "distance", "radius", "duration" };

        /// <summary>
        /// condition 键在当前 trigger 下是否会被引擎消费（lint 黄 <c>passive_condition_ignored</c> 的单源）。
        /// 消费面实读（PassiveEngine / PassiveRuntime，passive-pool-spec §4.2 L8）：
        ///   hp_pct       → 仅 hp_below（EvaluateHpBelow）；
        ///   tag          → 仅 on_hit（slow 减速语义）；
        ///   include_self → 仅 ally_aura（ResolveAuraIncludeSelf）。
        /// **a2 纯报废（legacy 退役批·R1a）**：`radius` / `duration` 的引擎读点已删（光环 12m 持续、事件时长宿主缺省），
        /// 两键归 <see cref="ZeroConsumedConditionKeys"/>，本谓词不再判它们。
        /// `stack` / `distance` 零消费不归本谓词（见 <see cref="ZeroConsumedConditionKeys"/>）；chance/icd 已顶层化不在此域。
        /// </summary>
        public static bool IsConditionKeyConsumed(PassiveTrigger trigger, string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            switch (key)
            {
                case "hp_pct": return trigger == PassiveTrigger.HpBelow;
                case "tag": return trigger == PassiveTrigger.OnHit;
                default:
                    return string.Equals(key, AuraPulseRules.IncludeSelfKey, StringComparison.Ordinal)
                        && trigger == PassiveTrigger.AllyAura;
            }
        }

        /// <summary>
        /// 清扫面键集（D-40）：引擎**按 trigger 消费**的三个 condition 键
        /// （= <see cref="ConditionKeyList"/> − <see cref="ZeroConsumedConditionKeys"/>，当前恰三键）。
        /// <para>
        /// 🔴 **禁在此追加** <see cref="ZeroConsumedConditionKeys"/>（stack/distance/radius/duration）——
        /// 尘拍板（decision-log「功能段收口五拍」拍板①）明令：这四键在任何 trigger 下都零消费，但属「历史行兼容词表」，
        /// 写 trigger 时**必须原样保留**（动它们会改变存量语义判定面）。
        /// </para>
        /// <para>
        /// 为何是**显式表**而不是「ConditionKeyList 全遍历 + 排除」的派生写法：派生会在词表扩容时**静默扩大删除面**
        /// （等于静默删玩家数据）。结构锁 <c>D40ConditionSweepLockTests.SweepableKeySet_IsExactlyConditionKeysMinusZeroConsumed</c>
        /// 双向比对差集 ⇒ 词表一变这条锁就红，强迫人工回审本表。
        /// </para>
        /// </summary>
        public static readonly IReadOnlyList<string> SweepableConditionKeys = new[]
        {
            "hp_pct",
            "tag",
            AuraPulseRules.IncludeSelfKey
        };

        /// <summary>
        /// 写 trigger 成功后**反向清扫**「新 trigger 不再消费」的条件键（D-40 缺陷修）。
        /// <para>
        /// 缺陷背景：工坊被动层切「生效条件」只改枚举（+ 派生 mode），不动 <c>passive_condition</c>；
        /// 而 <c>hp_pct</c> 的编辑行有显示门 <c>trigger = hp_below</c>，切走后整行不渲染 ⇒
        /// 残留键让 lint 报红 <c>passive_condition_value_invalid</c>、保存永久置灰，且**面板无清理入口**
        /// （玩家只能「切回 hp_below → 清空阈值 → 再切回」自救）。
        /// </para>
        /// <para>
        /// 口径钉死：判据单源 = <see cref="IsConditionKeyConsumed"/>（禁另写 switch）；清扫面 = <see cref="SweepableConditionKeys"/>；
        /// **不动** <see cref="ZeroConsumedConditionKeys"/>、不动未知键（白名单层本来就拒）、不动其它容器
        /// （<c>passive_effects</c> / <c>scope_tag</c> / <c>def_version</c>——本函数只减不增，故不调
        /// <see cref="EnsureContainerDefVersion"/>）。
        /// </para>
        /// <para>
        /// 幂等：同一 trigger 连调第二次返回空表。返回被删键（<see cref="SweepableConditionKeys"/> 词表序，不重排），
        /// 空容器 / null 返回空表（调用方据此决定是否提示）。
        /// </para>
        /// </summary>
        public static IList<string> SweepUnconsumedConditionKeys(SkillDefV3 def, PassiveTrigger trigger)
        {
            var swept = new List<string>();
            if (def == null || def.PassiveCondition == null || def.PassiveCondition.Count == 0) return swept;
            for (int i = 0; i < SweepableConditionKeys.Count; i++)
            {
                string key = SweepableConditionKeys[i];
                if (IsConditionKeyConsumed(trigger, key)) continue;   // 新 trigger 仍消费 ⇒ 保留
                if (def.PassiveCondition.Remove(key)) swept.Add(key);
            }
            return swept;
        }

        /// <summary>
        /// 该 mode/trigger 的宿主路径是否会掷 chance（lint <c>passive_chance_unused</c> / <c>passive_chance_zero</c> 的单源）。
        /// 实读（PassiveRuntime 的 PassEventGate 各调用点）：事件门（含 RollChance）只出现在
        /// backstab / on_hit / on_hit_taken / on_kill / on_block / on_dodge 六条路径；
        /// permanent（Compute 常驻）/ true_body_link（真身通道硬编码 100%）/ ally_aura（TickAllyAura 直挂账）/
        /// hp_below / out_of_combat（Tick* 无事件门）都不掷点——chance 写成非 100%（即 <1）在这些路径上等于白给。
        /// </summary>
        public static bool IsChanceConsumed(PassiveMode mode, PassiveTrigger trigger)
        {
            if (mode == PassiveMode.Event) return true;
            return mode == PassiveMode.Conditional && trigger == PassiveTrigger.Backstab;
        }

        /// <summary>
        /// 效果容器是否写了「流派修饰槽」四键之一（damage_pct / attack_pct / stagger_pct / knockback_pct）。
        /// lint 黄 <c>scope_tag_without_modifier_slot</c> 的单源：<see cref="PassiveEngine.EvaluateScopeModifier"/>
        /// 的权重 = 三槽值之和，四键全缺 ⇒ 该行的 scope_tag 权重恒 0 ⇒ 标签白写。
        /// </summary>
        public static bool HasScopeModifierSlot(Dictionary<string, string> effects)
        {
            if (effects == null || effects.Count == 0) return false;
            foreach (string key in effects.Keys)
            {
                if (PassiveSlotKeys.IsScopeModifierWireKey(key)) return true;
            }
            return false;
        }
    }
}
