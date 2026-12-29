using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // 批 C P3a（2026-12-11 面板单档化）：**字段归属单源**（「每个参数键住在哪张卡/哪个组」唯一一张表）。
    //
    // 为什么需要它：撤三档 + 加基础卡 + 撤顶层（P3c）三者叠加后，75 个顶层键必须**每个都有且只有一个家**；
    // 少一个 = 参数面消失（尘拍「全参数可见」直接破功），多一个 = 同屏两个入口写同一个 wire（玩家分不清真源）。
    // 之前在规格里靠人肉核对表（A2），一改行号就漂 ⇒ 这里落成代码单源，面板渲染与 xUnit 都读它。
    // ============================================================================================

    /// <summary>字段的「家」：面板在哪张卡/哪个组渲染它，或它已撤编辑面。</summary>
    public enum SkillForgeFieldHome
    {
        /// <summary>无家（测试红灯信号；正常应为 0 条）。</summary>
        Unassigned = 0,

        /// <summary>基础卡的 common 参数行（含三态 <c>dmg_scale</c>）。</summary>
        CommonCard = 1,

        /// <summary>基础卡的根层区段（魂技位 / 设计年份 / 加成项；派生文案随迁）。</summary>
        RootSection = 2,

        /// <summary>基础卡的身份折叠组。</summary>
        IdentityGroup = 3,

        /// <summary>基础卡的演出折叠组。</summary>
        PresentationGroup = 4,

        CardTargeting = 5,
        CardTrigger = 6,
        CardDelivery = 7,
        CardPayload = 8,
        CardPassive = 9,
        CardHandler = 10,

        /// <summary>常驻行（不受卡片选中影响）——目前只有 <c>wuhun_id</c>。</summary>
        ConstantRow = 11,

        /// <summary>撤编辑面 / 隐藏（机制与数据的删除动作归「legacy 全退役批」，批 C 只撤面）。</summary>
        HiddenRetired = 12,

        /// <summary>仍有顶层专用编辑器行（19 编辑器；归位到各卡是 P3b，本片不动它们）。</summary>
        TopLevelEditor = 13,
    }

    /// <summary>
    /// 字段归属单源（批 C P3a）。面板渲染读这里，测试锁 <see cref="UnassignedOf"/> 必须为空。
    /// </summary>
    public static class SkillForgeFieldHomes
    {
        /// <summary>基础卡 common 参数面**注册**的 12 键（渲染行数少于 12：隐藏/派生态不渲染）。</summary>
        public static readonly IReadOnlyList<string> CommonCardRegistered = new[]
        {
            "type", "cd", "cost_spirit", "cost_stamina", "cost_hp", "cost_item", "charges", "cooldown_group",
            "boost_kind", "boost_points", "boost_total", "over_absorb_year"
        };

        /// <summary>基础卡 common 参数行实际渲染的键（去重/隐藏口径后的家 = 本表 + <see cref="RootSection"/>）。</summary>
        public static readonly IReadOnlyList<string> CommonCard = new[]
        {
            "type", "cd", "cost_spirit", "cost_stamina", "cost_hp", "charges", "cooldown_group", "dmg_scale"
        };

        /// <summary>根层区段（与 common 三键去重后由区段单独渲染；<c>slot</c> 是唯一新增行）。</summary>
        public static readonly IReadOnlyList<string> RootSection = new[]
        {
            "slot", "over_absorb_year", "boost_kind", "boost_points"
        };

        /// <summary>
        /// 身份折叠组：撤顶层后这些键的家（A2 阻塞的解法）。
        /// <c>author</c> 仍走常驻只读行（P1 已建），组内按只读口径跳过渲染。
        /// </summary>
        public static readonly IReadOnlyList<string> Identity = new[]
        {
            "name", "school", "display_desc", "desc_auto", "acquire_mode", "min_ring", "fixed_ring", "min_year",
            "weight", "variant_group", "random_variant", "shared_for", "weapon_filter", "scope_tag",
            "skill_id", "author", "owner_id", "enabled"
        };

        /// <summary>演出折叠组（<c>icon</c> 属隐藏名单，不在此组渲染）。</summary>
        public static readonly IReadOnlyList<string> Presentation = new[]
        {
            "anim_spec", "sound_key", "vfx_color", "vfx_preset", "vfx_scale", "volume", "pitch"
        };

        /// <summary>
        /// 19 编辑器（原「顶层 Group 占位行」名单）。**批 C P3c 撤顶层后该值类退役**：19 门的家用处已经分完——
        /// 5 个改判到卡（channel/empower → 触发卡语义行组；finisher_window → 效果块卡 execute/hp_threshold；
        /// toggle → 投送卡 zone 开关技行；control_dr → 效果块卡体内），13 个撤编辑面归 <see cref="HiddenOrRetired"/>。
        /// 名单本身留空而不是删除枚举值：`TopLevelEditor` 作为历史语义仍被测试与文档引用，空表 = 0 条。
        /// </summary>
        public static readonly IReadOnlyList<string> TopLevelEditors = new string[0];

        /// <summary>
        /// 撤编辑面/隐藏（与 <see cref="SkillForgeFieldLayering.HiddenFields"/> 同口径）。
        /// <para>批 C P3c 追加 13 个「废弃假功能」容器键：它们随 19 编辑器归位失去 UI 入口（机制代码 13/13 活，
        /// 删除动作归「legacy 字段全退役 + 新体系重建批」）⇒ 在归属表里如实标成「撤编辑面」，不假装还有家。</para>
        /// </summary>
        public static readonly IReadOnlyList<string> HiddenOrRetired = new[]
        {
            "clamp_profile", "gcd", "phase_hooks", "template_ref", "def_version", "icon", "cost_item",
            // 13 假功能（只撤 UI：gate 准入 / year_scale 年份牵制 / slot_replace 换位 / true_body_variant 真身变体 /
            // environment 环境 / interrupt_matrix 打断矩阵 / segments 段序 / modifiers 修饰 / combo_window 连招窗口 /
            // cast_queue 施法队列 / resource_convert 资源转换 / empty_cast 空放 / passive_link 被动联动）
            "gate", "year_scale", "slot_replace", "true_body_variant", "environment", "interrupt_matrix",
            "segments", "modifiers", "combo_window", "cast_queue", "resource_convert", "empty_cast", "passive_link"
        };

        /// <summary>由各层卡承接的键（targeting / trigger / delivery / payload / passive / handler）。</summary>
        private static readonly string[] s_targeting = { "targeting", "target_params" };
        // channel / empower：旧容器键，编辑面在触发卡的 channel_hold / empower 行组（P3b 退 3 重复）
        private static readonly string[] s_trigger = { "trigger", "spirit_drain_per_sec", "channel", "empower" };
        // toggle：编辑面在投送卡 zone 子层的「开关技」真开关行（写官方同一 toggle_origin）
        private static readonly string[] s_delivery = { "delivery", "delivery_params", "toggle" };
        // finisher_window（execute/hp_threshold 别名视图）+ control_dr（首块体内 7 行）都在效果块卡
        private static readonly string[] s_payload = { "payloads", "finisher_window", "control_dr" };
        private static readonly string[] s_passive = { "passive_effects", "passive_condition", "mode", "chance", "icd" };
        private static readonly string[] s_handler = { "special_handler" };

        /// <summary>字段的家（未登记 ⇒ <see cref="SkillForgeFieldHome.Unassigned"/>）。</summary>
        public static SkillForgeFieldHome HomeOf(string field)
        {
            if (string.IsNullOrEmpty(field)) return SkillForgeFieldHome.Unassigned;
            if (Contains(HiddenOrRetired, field)) return SkillForgeFieldHome.HiddenRetired;
            if (Contains(CommonCard, field)) return SkillForgeFieldHome.CommonCard;
            if (Contains(RootSection, field)) return SkillForgeFieldHome.RootSection;
            if (Contains(Identity, field)) return SkillForgeFieldHome.IdentityGroup;
            if (Contains(Presentation, field)) return SkillForgeFieldHome.PresentationGroup;
            if (Contains(TopLevelEditors, field)) return SkillForgeFieldHome.TopLevelEditor;
            if (Contains(s_targeting, field)) return SkillForgeFieldHome.CardTargeting;
            if (Contains(s_trigger, field)) return SkillForgeFieldHome.CardTrigger;
            if (Contains(s_delivery, field)) return SkillForgeFieldHome.CardDelivery;
            if (Contains(s_payload, field)) return SkillForgeFieldHome.CardPayload;
            if (Contains(s_passive, field)) return SkillForgeFieldHome.CardPassive;
            if (Contains(s_handler, field)) return SkillForgeFieldHome.CardHandler;
            if (string.Equals(field, "wuhun_id", StringComparison.Ordinal)) return SkillForgeFieldHome.ConstantRow;
            // boost_total 是派生行（Hidden 控件，不渲染输入框），归属基础卡；cost_item 已并入隐藏名单。
            if (string.Equals(field, "boost_total", StringComparison.Ordinal)) return SkillForgeFieldHome.CommonCard;
            return SkillForgeFieldHome.Unassigned;
        }

        /// <summary>无家字段清单（空 = 75 键全有归属；非空即施工事故）。</summary>
        public static List<string> UnassignedOf(IEnumerable<string> fields)
        {
            var list = new List<string>();
            if (fields == null) return list;
            foreach (string f in fields)
            {
                if (HomeOf(f) == SkillForgeFieldHome.Unassigned) list.Add(f);
            }
            return list;
        }

        /// <summary>
        /// 批 C P5（下拉统一）：**该字段被哪些名单认领**（去重后的家清单，声明序）。
        ///
        /// 为何需要它：<see cref="HomeOf"/> 只返回「第一个匹配的家」——若某字段被两个名单同时收录，
        /// 它不报错、只是悄悄归给先检查的那个，于是「第二个入口」就出现了（百科全书 §4 那七组的成因）。
        /// 本方法把所有认领都摊开，供测试断言「一个字段不许被两个**卡片**家同时认领」。
        ///
        /// <para>已知合法重叠：<see cref="CommonCardRegistered"/>（12 键注册面）与 <see cref="RootSection"/>
        /// 共享 over_absorb_year / boost_kind / boost_points 三键——注册在 common、渲染归根层区段（A1 去重，
        /// 面板靠 <c>IsHandledByRootSection</c> 跳过 meta 循环那句话生效）。同一家值重复（注册+渲染）不算冲突。</para>
        /// </summary>
        public static List<SkillForgeFieldHome> HomesOf(string field)
        {
            var homes = new List<SkillForgeFieldHome>();
            if (string.IsNullOrEmpty(field)) return homes;
            AddHome(homes, HiddenOrRetired, field, SkillForgeFieldHome.HiddenRetired);
            AddHome(homes, CommonCardRegistered, field, SkillForgeFieldHome.CommonCard);
            AddHome(homes, CommonCard, field, SkillForgeFieldHome.CommonCard);
            AddHome(homes, RootSection, field, SkillForgeFieldHome.RootSection);
            AddHome(homes, Identity, field, SkillForgeFieldHome.IdentityGroup);
            AddHome(homes, Presentation, field, SkillForgeFieldHome.PresentationGroup);
            AddHome(homes, TopLevelEditors, field, SkillForgeFieldHome.TopLevelEditor);
            AddHome(homes, s_targeting, field, SkillForgeFieldHome.CardTargeting);
            AddHome(homes, s_trigger, field, SkillForgeFieldHome.CardTrigger);
            AddHome(homes, s_delivery, field, SkillForgeFieldHome.CardDelivery);
            AddHome(homes, s_payload, field, SkillForgeFieldHome.CardPayload);
            AddHome(homes, s_passive, field, SkillForgeFieldHome.CardPassive);
            AddHome(homes, s_handler, field, SkillForgeFieldHome.CardHandler);
            if (string.Equals(field, "wuhun_id", StringComparison.Ordinal)) homes.Add(SkillForgeFieldHome.ConstantRow);
            if (string.Equals(field, "boost_total", StringComparison.Ordinal)) homes.Add(SkillForgeFieldHome.CommonCard);
            return homes;
        }

        private static void AddHome(List<SkillForgeFieldHome> homes, IReadOnlyList<string> list, string field, SkillForgeFieldHome home)
        {
            if (!Contains(list, field)) return;
            for (int i = 0; i < homes.Count; i++)
            {
                if (homes[i] == home) return; // 同一家重复登记（注册面 + 渲染面）不是第二个入口
            }
            homes.Add(home);
        }

        /// <summary>卡片家（六张参数卡）：同一个字段被两张卡同时认领 = 同一 wire 两个编辑面。</summary>
        public static bool IsCardHome(SkillForgeFieldHome home)
        {
            return home == SkillForgeFieldHome.CardTargeting || home == SkillForgeFieldHome.CardTrigger
                   || home == SkillForgeFieldHome.CardDelivery || home == SkillForgeFieldHome.CardPayload
                   || home == SkillForgeFieldHome.CardPassive || home == SkillForgeFieldHome.CardHandler;
        }

        /// <summary>基础卡顶部说明行（人话：这一卡是什么）。</summary>
        public static string CommonCardHeader()
        {
            return "基础参数：技能类型 / 冷却 / 消耗 / 预设魂环年限 / 超限年份 / 额外强化项 / 身份 / 演出（所有参数都在这里能改）";
        }

        private static bool Contains(IReadOnlyList<string> list, string field)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i], field, StringComparison.Ordinal)) return true;
            }
            return false;
        }
    }
}
