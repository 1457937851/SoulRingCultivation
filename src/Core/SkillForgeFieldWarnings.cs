using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // 片 4b（2026-12-08）：工坊参数面板的**六条诚实提示**文案单源（纯核心层，零 Unity）。
    //
    // 为什么放在 Core：
    //   ① 面板进不了 xUnit 进程 ⇒ 文案若只写在面板里，「删掉某条警告」这种回归没有任何测试能拦；
    //      放这里后文案是可断言的常量，面板只负责「在对应字段旁调 BuildHintRow」。
    //   ② 六条都是「不拦保存」的说明（不是错误），口径必须与运行时/表现层现状一致：
    //      宁可在作者面前坦白约束，也不让作者配出一个「看着生效、实际不生效」的字段。
    // 消费点见 SkillForgePanel：TextOf(field) 走共享控件循环 / channel 与 passive_effects 编辑器内部
    // 单独挂（这两个字段由专用编辑器渲染，不进共享循环）。
    // ============================================================================================

    /// <summary>六条字段级提示的文案与字段映射（单一真源；面板禁另写一份字面量）。</summary>
    public static class SkillForgeFieldWarnings
    {
        /// <summary>
        /// #1 引导时长：<c>channel.duration</c> **不是**真引导时长 —— 真时长来自投送参数
        /// （<c>delivery_params.duration</c>，SkillPrimitivePlan:241/289/1580）；本字段仍影响预算估算
        /// （SkillForgeBudget:484-489）、自动描述（SkillForgeDescription:565）与循环判定（AnimLoopEditorRules:31）。
        /// </summary>
        public const string ChannelDuration =
            "此处 duration 不影响实际引导时长（真时长 = 投送参数的 duration）；但仍影响预算估算与自动描述";

        /// <summary>
        /// #2 单双手过滤：<c>weapon_filter.hands</c> 面板无 UI 落点（只能手改 JSON）；且「挥砍释放」
        /// 原 swing_launch 形态硬传 itemType=0 的消费端已随 R3b-2b 删；本条只说明 hands 无 UI 落点。
        /// 挂两个入口：顶层 weapon_filter Select 行 + 赋能编辑器第二入口（同一字段两处编辑面）。
        /// <para>基础卡文案批（2026-12-21 · FINAL-copy-spec §2/§4）：改大白话——保留「默认任意 / 单双手只能改 JSON」
        /// 这两条事实告知，去掉 hands/one/two/挥砍释放 等工程词。按新口径同步测试（不是放宽）。</para>
        /// </summary>
        public const string WeaponFilterHands =
            "只在拿指定武器时这条技能才生效；默认「任意」= 什么武器都行。单双手限制目前只能在 JSON 里改。";

        /// <summary>
        /// #3 空目标：<c>targeting = none</c> 时 <see cref="SkillTargetQuery"/> 返回空目标集 ⇒
        /// 自增益类载荷（加增益 / 回血）静默无效。作者应改「自身」（self）。
        /// </summary>
        public const string TargetingNone =
            "配自增益类载荷（加增益/回血）会静默无效果——请改用「自身」";

        /// <summary>
        /// #4 音量：**内置技能**的本地音效以表现表为真源（SkillSystem:1451 注释）；
        /// **自定义技能**的 def 音量会直接覆盖本地播放（SkillSounds.RegisterSkillIdOverride:145-156）。
        /// <para>基础卡文案批（2026-12-21 · FINAL-copy-spec §4）：去 volume/pitch 英文；音调高低行另挂
        /// <see cref="SkillForgeFieldHints.Pitch"/>（§2 单列一行）。按新口径同步测试（不是放宽）。</para>
        /// </summary>
        public const string VolumePitch =
            "你自己听到的音量/音调；1 = 原样不用动。内置技能的本地音效以表现表为准，自定义技能才吃这里。";

        /// <summary>
        /// #5 攻击百分比别名：<c>attack_pct</c> 与 <c>damage_pct</c> 同槽（PassiveEngine:125）⇒
        /// 两个都写会累加，且第二项吃递减。建议只用 damage_pct。
        /// </summary>
        public const string AttackPct =
            "攻击加成（attack_pct）与伤害加成（damage_pct）同一条属性：两条都写会叠加，后计入的一条只按 70% 计（默认 70%，可由配置调整；固定顺序，与书写先后无关），建议只留一条";

        /// <summary>
        /// #6 必得位魂环下限（旧名「年份门槛」）：<c>min_year</c> 配高后，低年份魂环抽到这条会被跳过、改抽随机技
        /// （SkillCatalog:796-828）——不是 bug，是下限。
        /// <para>基础卡文案批（2026-12-21 · FINAL-copy-spec §2/§4/§8）：去「静默跳过/前期永远不出现」黑话，
        /// 说明「默认不设限（十年=不限）」；§8.1 起该字段与提示只在设了必得环时显示。按新口径同步测试（不是放宽）。</para>
        /// </summary>
        public const string MinYear =
            "指定这个环位的魂环年份下限：该环位吸到的魂环低于这一档时，跳过这条技能、改抽随机技。默认不设限（「十年」= 不限）。";

        /// <summary>六条全量（顺序 = 规格 §4.2 表序；测试按数锁）。</summary>
        public static readonly IReadOnlyList<string> All = new[]
        {
            ChannelDuration, WeaponFilterHands, TargetingNone, VolumePitch, AttackPct, MinYear
        };

        /// <summary>
        /// 字段 → 提示文案（null = 该字段无字段级提示）。由**共享控件循环**逐行查询：
        /// volume 与 pitch 共用一条（同一句话同时管两个字段），是设计不是遗漏。
        /// 注：targeting 的提示是**条件式**（仅 targeting=none 时出现），不在本表走通用路径，
        /// 面板用 <see cref="TargetingNone"/> 直接判；channel / passive_effects 由专用编辑器内部挂。
        /// </summary>
        public static string TextOf(string field)
        {
            switch (field)
            {
                case "channel": return ChannelDuration;
                case "weapon_filter": return WeaponFilterHands;
                case "volume": return VolumePitch;
                // 基础卡文案批（§2）：音调高低改挂 SkillForgeFieldHints.Pitch（独立一行，不再与音量共用）；
                // TextOf("pitch") 保持 null（与 TextOf("cd") 同款断言面），面板 BuildFieldWarningRow 第二来源兜住。
                case "min_year": return MinYear;
                case "passive_effects": return AttackPct;
                default: return null;
            }
        }
    }
}
