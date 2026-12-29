using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    /// <summary>
    /// 驱散条目的**效果分类**（设计 §16.2 / Q16 尘拍板「清所有控制 / 清所有持续伤害 / 清全部负面」）。
    /// <para><b>为什么与 `SkillCleanseScope` 的旧三维不是一回事</b>：旧三维 `all`/`custom`/`vanilla` 分的是
    /// **谁产生的**（本 Mod 自定义 / 原版），新分类分的是**效果性质**（控制 / 持续伤害 / 其余负面）。
    /// 两者交叉：冰（原版）与焦油（原版）是控制，眩晕/定身/嘲讽（自定义）也是控制 ⇒ 控制档必然**跨**
    /// custom/vanilla 两个维度，不能用旧的 `doCustom/doVanilla` 二分表达（C11）。</para>
    /// </summary>
    public enum SkillCleanseCategory
    {
        /// <summary>控制：减速 / 攻速减速 / 眩晕 / 嘲讽 / 定身（束缚）/ 霜冻 / 焦油 + 破防踉跄。</summary>
        Control,
        /// <summary>持续伤害：中毒 / 燃烧 / 魂技 DOT（`DdPrimitiveDot` 是多 entry 容器，整组件算 1 个）。</summary>
        Dot,
        /// <summary>其余负面（易伤 / 飞剑领域 / 通用 `SE_DdDebuff*`）：只被 `all` / `custom` 清。</summary>
        Vulnerability
    }

    /// <summary>
    /// 驱散条目归属的**旧维度**（本 Mod 自定义 vs 原版异常）——`custom` / `vanilla` 两档继续按它判，
    /// 保持既有线上语义零变化。
    /// </summary>
    public enum SkillCleanseLayer
    {
        /// <summary>本 Mod 自定义（SE 名单 + 六个组件）。</summary>
        Custom,
        /// <summary>原版异常（毒 / 燃烧 / 霜冻 / 焦油）。</summary>
        Vanilla
    }

    /// <summary>
    /// 一条可驱散条目（纯数据，零 Unity 依赖）。
    /// <para><b>宿主按 <see cref="Key"/> 分派移除动作</b>（`switch` 穷举 + default 记日志），
    /// 不按序数、不按中文文案：新增条目忘了写宿主动作时会被日志抓住，而不是静默少清一项。</para>
    /// </summary>
    public readonly struct SkillCleanseEntry
    {
        /// <summary>条目唯一键（宿主分派用；测试引用同一常量，禁写字面量）。</summary>
        public readonly string Key;
        /// <summary>效果分类（control / dot / 其余）。</summary>
        public readonly SkillCleanseCategory Category;
        /// <summary>旧维度（custom / vanilla）。</summary>
        public readonly SkillCleanseLayer Layer;
        /// <summary>人话名（日志 / 测试失败信息用，不参与判定）。</summary>
        public readonly string Label;

        public SkillCleanseEntry(string key, SkillCleanseCategory category, SkillCleanseLayer layer, string label)
        {
            Key = key;
            Category = category;
            Layer = layer;
            Label = label;
        }
    }

    /// <summary>
    /// `cleanse` 的**唯一分类表**（片 4c-2 / Q16 / C11）：一条目一分类，`control` / `dot` 两档由
    /// <see cref="SkillCleanseCategory"/> 判，`custom` / `vanilla` 两档由 <see cref="SkillCleanseLayer"/> 判，
    /// `all` 全取。
    ///
    /// <para><b>为什么表放 Core 而不是 `DdBuffs.SkillCleanse` 里写 if 链</b>：分类是**语义**（哪一项算控制），
    /// 不是 Unity 实现细节；放 Core 能让 xUnit（只引用 Core）直接锁住「冰/焦油属控制」「DOT 组件属持续伤害」
    /// 这些拍板结论，否则一改就没人发现（旧实现里 control 根本不存在）。宿主只保留「怎么移除」的机械动作。</para>
    ///
    /// <para><b>旧行为零变化</b>：`custom` = 本表 Layer=Custom 全部 9 项；`vanilla` = Layer=Vanilla 4 项；
    /// `all` = 全 13 项。与改前的 `doCustom/doVanilla` 二分逐项等价（名字与组件一一照抄，无新增/删减）。</para>
    /// </summary>
    public static class SkillCleanseTaxonomy
    {
        // ---------------- 条目键（宿主分派 + 测试引用，禁在宿主另写一份字面量） ----------------

        /// <summary>减速（SE 名 = <see cref="SlowStatusEffectName"/>）。</summary>
        public const string KeySlowSe = "slow_se";
        /// <summary>攻速减速组件 `DdAttackSlow`。</summary>
        public const string KeyAttackSlow = "attack_slow";
        /// <summary>眩晕组件 `DdEnemyStun`。</summary>
        public const string KeyStun = "stun";
        /// <summary>嘲讽组件 `DdEnemyTaunt`。</summary>
        public const string KeyTaunt = "taunt";
        /// <summary>定身/束缚组件 `DdEnemyRoot`。</summary>
        public const string KeyRoot = "root";
        /// <summary>魂技 DOT 容器组件 `DdPrimitiveDot`。</summary>
        public const string KeySkillDot = "skill_dot";
        /// <summary>易伤组件 `DdVulnerable`。</summary>
        public const string KeyVulnerable = "vulnerable";
        /// <summary>飞剑领域 SE `SE_DdSwordField`。</summary>
        public const string KeySwordField = "sword_field";
        /// <summary>通用自定义减益 SE 前缀 `SE_DdDebuff*`。</summary>
        public const string KeyDebuffSePrefix = "debuff_se_prefix";
        /// <summary>原版中毒。</summary>
        public const string KeyVanillaPoison = "vanilla_poison";
        /// <summary>原版燃烧。</summary>
        public const string KeyVanillaBurning = "vanilla_burning";
        /// <summary>原版霜冻。</summary>
        public const string KeyVanillaFrost = "vanilla_frost";
        /// <summary>原版焦油。</summary>
        public const string KeyVanillaTared = "vanilla_tared";

        // ---------------- SE 名（单源：宿主与 CoopSyncManager 共读，禁各写一份） ----------------

        /// <summary>减速状态效果名（原 `CoopSyncManager.SlowStatusEffectName`，本处升为 Core 单源）。</summary>
        public const string SlowStatusEffectName = "SE_DdSlow";

        /// <summary>飞剑领域状态效果名。</summary>
        public const string SwordFieldStatusEffectName = "SE_DdSwordField";

        /// <summary>通用自定义减益状态效果名前缀。</summary>
        public const string DebuffStatusEffectNamePrefix = "SE_DdDebuff";

        // ---------------- 清踉跄的反射字段（实读验证见类尾注释） ----------------

        /// <summary>
        /// 设计 §16.3 写的踉跄计时器字段名。**本版程序集不存在**（assembly_valheim.dll / Assembly-CSharp.dll
        /// 元数据实读 0 命中）——保留为第一候选，是为了将来游戏把计时器加回来时自动接上。
        /// </summary>
        public const string StaggerFieldPrimary = "m_staggerT";

        /// <summary>
        /// 实读验证存在的踉跄载体：<c>Character.m_staggerDamage</c>（private Single，破防积累值，
        /// 满了就 <c>Stagger()</c>）。设计当初以为的 `m_staggerT` 在本版已被「animator 触发 + 伤害积累」取代
        /// （`IsStaggering()` 读 animator tag；`AddStaggerDamage` 攒 `m_staggerDamage`，`UpdateStagger` 衰减）。
        /// ⇒ 能清的是**破防积累**；已经播起来的踉跄动画（animator state）从字段层清不掉，见限制登记。
        /// </summary>
        public const string StaggerFieldFallback = "m_staggerDamage";

        /// <summary>清踉跄的字段解析顺序（先设计名、后实读名；取不到 ⇒ 降级不生效 + 日志警告）。</summary>
        public static readonly IReadOnlyList<string> StaggerFieldCandidates = new[]
        {
            StaggerFieldPrimary, StaggerFieldFallback
        };

        /// <summary>本类实读验证时用的程序集名（报告/注释留证，不参与运行）。</summary>
        public const string StaggerFieldVerifiedAssembly = "assembly_valheim.dll";

        // ---------------- 分类表 ----------------

        private static readonly SkillCleanseEntry[] s_entries =
        {
            // 自定义层（本 Mod SE + 六组件）
            new SkillCleanseEntry(KeySlowSe, SkillCleanseCategory.Control, SkillCleanseLayer.Custom, "减速"),
            new SkillCleanseEntry(KeyAttackSlow, SkillCleanseCategory.Control, SkillCleanseLayer.Custom, "攻速减速"),
            new SkillCleanseEntry(KeyStun, SkillCleanseCategory.Control, SkillCleanseLayer.Custom, "眩晕"),
            new SkillCleanseEntry(KeyTaunt, SkillCleanseCategory.Control, SkillCleanseLayer.Custom, "嘲讽"),
            new SkillCleanseEntry(KeyRoot, SkillCleanseCategory.Control, SkillCleanseLayer.Custom, "定身"),
            new SkillCleanseEntry(KeySkillDot, SkillCleanseCategory.Dot, SkillCleanseLayer.Custom, "魂技持续伤害"),
            new SkillCleanseEntry(KeyVulnerable, SkillCleanseCategory.Vulnerability, SkillCleanseLayer.Custom, "易伤"),
            new SkillCleanseEntry(KeySwordField, SkillCleanseCategory.Vulnerability, SkillCleanseLayer.Custom, "飞剑领域"),
            new SkillCleanseEntry(KeyDebuffSePrefix, SkillCleanseCategory.Vulnerability, SkillCleanseLayer.Custom, "自定义减益"),

            // 原版层（毒/燃烧属持续伤害；霜冻/焦油属控制 —— C11：control 跨 custom/vanilla 两维）
            new SkillCleanseEntry(KeyVanillaPoison, SkillCleanseCategory.Dot, SkillCleanseLayer.Vanilla, "中毒"),
            new SkillCleanseEntry(KeyVanillaBurning, SkillCleanseCategory.Dot, SkillCleanseLayer.Vanilla, "燃烧"),
            new SkillCleanseEntry(KeyVanillaFrost, SkillCleanseCategory.Control, SkillCleanseLayer.Vanilla, "霜冻"),
            new SkillCleanseEntry(KeyVanillaTared, SkillCleanseCategory.Control, SkillCleanseLayer.Vanilla, "焦油")
        };

        /// <summary>分类表（只读；宿主遍历用它，禁另建第二份清单）。</summary>
        public static IReadOnlyList<SkillCleanseEntry> Entries { get { return s_entries; } }

        /// <summary>
        /// 该作用域是否包含这一条目。
        /// <list type="bullet">
        /// <item>`all` ⇒ 全部；`custom` / `vanilla` ⇒ 按旧维度（Layer）；</item>
        /// <item>`control` / `dot` ⇒ 按效果分类（**跨** custom/vanilla 两维）。</item>
        /// </list>
        /// </summary>
        public static bool Includes(SkillCleanseScope scope, SkillCleanseEntry entry)
        {
            switch (scope)
            {
                case SkillCleanseScope.All: return true;
                case SkillCleanseScope.Custom: return entry.Layer == SkillCleanseLayer.Custom;
                case SkillCleanseScope.Vanilla: return entry.Layer == SkillCleanseLayer.Vanilla;
                case SkillCleanseScope.Control: return entry.Category == SkillCleanseCategory.Control;
                case SkillCleanseScope.Dot: return entry.Category == SkillCleanseCategory.Dot;
                default: return false;
            }
        }

        /// <summary>
        /// 该作用域是否连带**清踉跄（破防）**：只有 `all` / `control` 生效（设计 §16.3 拍板；
        /// `dot` 只管伤害、`custom` / `vanilla` 是旧维度不管状态机）。
        /// </summary>
        public static bool IncludesStagger(SkillCleanseScope scope)
        {
            return scope == SkillCleanseScope.All || scope == SkillCleanseScope.Control;
        }
    }
}
