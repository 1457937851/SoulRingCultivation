using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // 基础卡文案批（2026-12-21 · FINAL-copy-spec §2）：工坊基础卡**逐字段大白话提示**单源（纯核心层，零 Unity）。
    //
    // 为什么单独建文件（不塞进 SkillForgeFieldWarnings）：
    //   ① SkillForgeFieldWarnings 的六条是「诚实警告」（配错了会静默失效），它们的条数/文案被
    //      tests/SkillForgeFieldWarningTests 按「拍板计数 6」锁死；本表是「这个字段是什么意思」的说明，
    //      两者生命周期不同，混在一起会让每次加一句说明都得动警告计数；
    //   ② 面板进不了 xUnit ⇒ 提示文案必须放 Core 才可直测（SkillForgeFieldWarningTests 同理）。
    //
    // 两条消费通路（都在 SkillForgePanel）：
    //   · ControlTextOf(field)：共享控件行（身份组 / 演出组 / 常驻「武魂」行）——BuildFieldWarningRow 在
    //     SkillForgeFieldWarnings.TextOf 返回 null 时的第二来源；字段 = 顶层字段键。
    //   · MetaTextOf(layer, field)：common / 根层 meta 行（BuildMetaFieldRow 挂点）——**按「层 + 字段」做键**
    //     （`charges` 在 common 与 trigger 重名、`type` 跨四层重名，只按字段名会张冠李戴）。
    //
    // 与 SkillForgeFieldWarnings 的分界（禁重复字面量，测试按「src 全树只出现一次」锁）：
    //   · min_year / weapon_filter 的提示仍在 SkillForgeFieldWarnings（MinYear / WeaponFilterHands，
    //     本批已按 FINAL-copy-spec §4 改写）——本表不再另写一份；
    //   · volume 的提示仍在 SkillForgeFieldWarnings（VolumePitch，§4 改写）；pitch 的提示在本表（§2 单独一行）。
    // ============================================================================================

    /// <summary>基础卡逐字段大白话提示（文案单源；面板只渲染，禁另写字面量）。</summary>
    public static class SkillForgeFieldHints
    {
        // ---------------- §2 根层区段（预设魂环年限 / 超限年份 / 额外强化项 / 投入积分数） ----------------

        /// <summary>预设魂环年限（slot，根层区段 slot 行下方，面板手挂）。</summary>
        public const string Slot =
            "只借这一档的魂环上限来算积分额度，不是玩家吸到的环。选第 1 档还会被当招牌技优先发。";

        /// <summary>超限年份（over_absorb_year，common meta 行）。</summary>
        public const string OverAbsorbYear =
            "留 0 = 按上面那一档的上限算。填得比它大才算超限，多出的分只能用来买「额外强化项」；超限只算超出当前这一档上限的部分。";

        /// <summary>额外强化项（boost_kind，common meta 行）。</summary>
        public const string BoostKind =
            "用超限积分换一项加强（伤害/范围/增益强度/层数等）；选「不选」就完全不用管。";

        /// <summary>投入积分数（boost_points，common meta 行）。</summary>
        public const string BoostPoints =
            "给上面选的强化项投多少分；只能花超限积分，填超了会出黄字提醒。";

        // ---------------- §2 common 层 meta 行 ----------------

        /// <summary>可连放几次（charges，common meta 行；trigger 层同名「最多触发次数」不挂）。</summary>
        public const string Charges =
            "能连着放几次才进冷却；1 层免费，每多 1 层扣 3 分，实际最多 99 层。";

        /// <summary>共冷却组名（cooldown_group，common meta 行）。</summary>
        public const string CooldownGroup =
            "几条技能填同一个名字，放其中一条它们就一起进冷却；留空 = 各算各的。";

        /// <summary>冷却 / 魂力消耗共用句（cd 与 cost_spirit 两行，同一事实只写一遍）。</summary>
        public const string CooldownCostPair =
            "两者不能同时填 0（否则保存不过）。";

        // ---------------- §2 身份组（共享控件行） ----------------

        /// <summary>互斥组名（variant_group）。</summary>
        public const string VariantGroup =
            "给同一套的几个版本起同一个名字，玩家只会学到其中一个（像火/冰/雷三选一）；单独做技能留空就对了。";

        /// <summary>共享给哪些武魂（shared_for）。</summary>
        public const string SharedFor =
            "只有「武魂」选「共享」时才填：写允许用它的人；普通技能填了存不了。";

        /// <summary>抽中概率（weight）。</summary>
        public const string Weight =
            "抽签时被抽中的机会；都留 1 就公平随机，填 0 = 永远抽不到。";

        /// <summary>怎么获得（acquire_mode）。</summary>
        public const string AcquireMode =
            "默认「随机」就行；选「必定」必须同时填下面的「指定第几环必得」。";

        /// <summary>指定第几环进随机池（min_ring）。</summary>
        public const string MinRing =
            "从第几个魂环开始才可能抽到；默认 1 = 第 1 个魂环起。";

        /// <summary>指定第几环必得（fixed_ring）。</summary>
        public const string FixedRing =
            "到第几个魂环一定送它；0 = 不指定。不能填 7（第 7 环留给武魂真身）。";

        /// <summary>技能说明（display_desc）。</summary>
        public const string DisplayDesc =
            "玩家在角色页看到的介绍；亲手改它会把「自动描述」关掉。";

        /// <summary>自动描述（desc_auto）。</summary>
        public const string DescAuto =
            "开着 = 每次改数值都会自动重写上面那句话。";

        /// <summary>启用（enabled）。</summary>
        public const string Enabled =
            "关掉 = 玩家抽不到这条技能（「复制为自定义」出来的副本默认是关的，记得打开）。";

        /// <summary>流派（school）。</summary>
        public const string School =
            "按用途选一个：打伤害选强攻/敏攻，其余按功能挑；不选不能保存。";

        /// <summary>用途分类（scope_tag，被动专属）。</summary>
        public const string ScopeTag =
            "给被动技能归个类方便找；选最接近的就行，不影响数值。";

        /// <summary>
        /// 随机元素开关（random_variant，身份组；基础卡文案批补漏）。
        /// 机制真源 = SkillVariantRules（注册桶键 = 武魂+互斥组名 ⇒ 必须同武魂同组；桶**含自己**，
        /// 候选 = 同桶全部 damage/dot 载荷的伤害类型去重 ⇒ 去重后 ≥2 种才掷（单条自身写满 2 种也能掷）；
        /// 施放期每发抽一次，ApplyRolledElement 把这一发所有 damage/dot 载荷换成抽中的那种；
        /// 组空/候选去重后不足 2 种 ⇒ 不掷，保持定义自带元素）。
        /// </summary>
        public const string RandomVariant =
            "每次施放从同组技能里随机抽一种伤害类型（火焰/冰霜/闪电/毒…），这一发所有伤害块都变成它；要同武魂、同一个「互斥组名」，同组技能凑出来的伤害类型去重后不足 2 种时，勾了没用。";

        // ---------------- §2 演出组（共享控件行） ----------------

        /// <summary>施放动作（anim_spec）。</summary>
        public const string AnimSpec =
            "放技能时播哪套动作；留空会自动配一个。";

        /// <summary>特效大小（vfx_scale）。</summary>
        public const string VfxScale =
            "特效放大几倍；1 = 原大小，不用动。";

        /// <summary>音调高低（pitch；音量行仍用 SkillForgeFieldWarnings.VolumePitch）。</summary>
        public const string Pitch =
            "声音更尖还是更沉；1 = 原音，不用动。";

        /// <summary>§2 全量（唯一性/非空锁；不含仍在 SkillForgeFieldWarnings 的 min_year/weapon_filter/volume）。</summary>
        public static readonly IReadOnlyList<string> All = new[]
        {
            Slot, OverAbsorbYear, BoostKind, BoostPoints,
            Charges, CooldownGroup, CooldownCostPair,
            VariantGroup, SharedFor, Weight, AcquireMode, MinRing, FixedRing,
            DisplayDesc, DescAuto, Enabled, School, ScopeTag,
            AnimSpec, VfxScale, Pitch,
            RandomVariant
        };

        /// <summary>
        /// 共享控件行（身份组 / 演出组 / 常驻行）的字段 → 提示文案；null = 该字段无提示或提示在
        /// <see cref="SkillForgeFieldWarnings"/>（min_year / weapon_filter / volume / wuhun_id 等）。
        /// </summary>
        public static string ControlTextOf(string field)
        {
            switch (field)
            {
                case "variant_group": return VariantGroup;
                case "shared_for": return SharedFor;
                case "weight": return Weight;
                case "acquire_mode": return AcquireMode;
                case "min_ring": return MinRing;
                case "fixed_ring": return FixedRing;
                case "display_desc": return DisplayDesc;
                case "desc_auto": return DescAuto;
                case "enabled": return Enabled;
                case "school": return School;
                case "scope_tag": return ScopeTag;
                case "random_variant": return RandomVariant;
                case "anim_spec": return AnimSpec;
                case "vfx_scale": return VfxScale;
                case "pitch": return Pitch;
                default: return null;
            }
        }

        /// <summary>
        /// meta 行（common / 根层）的「层 + 字段」→ 提示文案；只登记 common 层 7 个键。
        /// <para>为什么必须带层：`charges` 在 common（本表）与 trigger（最多触发次数，不挂）重名；
        /// `type` 跨 common/effect.damage/effect.dot/effect.cleanse 四层重名——只按字段名会张冠李戴。</para>
        /// </summary>
        public static string MetaTextOf(string layer, string field)
        {
            if (!string.Equals(layer, ForgeFieldMetaTable.LayerCommon, System.StringComparison.Ordinal)) return null;
            switch (field)
            {
                case "cd": return CooldownCostPair;
                case "cost_spirit": return CooldownCostPair;
                case "charges": return Charges;
                case "cooldown_group": return CooldownGroup;
                case "over_absorb_year": return OverAbsorbYear;
                case "boost_kind": return BoostKind;
                case "boost_points": return BoostPoints;
                default: return null;
            }
        }
    }
}
