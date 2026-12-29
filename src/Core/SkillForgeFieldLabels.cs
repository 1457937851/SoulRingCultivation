using System;
using System.Collections.Generic;
using System.Text;

namespace DouluoDalu
{
    // ============================================================================================
    // M8-19 中文标签单一真源（UX 铁律⑦「说人话」）：G13 字段名 / 枚举 wire / 参数键 → 中文。
    // 服务 SkillForgeFieldControls（字段标签）、SkillForgeCatalog（卡片流标题/摘要）、
    // SkillForgePanel（Select 显示值 / 参数键行标签 / 占位提示）。
    // 未知键一律原样回退（不吞信息），保证 schema 新键零静默回退英文。
    // ============================================================================================
    public static class SkillForgeFieldLabels
    {
        /// <summary>
        /// legacy 退役批·R4c（尘拍 2026-12-12 乙路线：永久留口 + 全标已废弃）：留口键标签统一后缀。
        /// <para>留口键的**机制已整删**（运行期零消费），保语法白名单只为 v3 冻结件历史字节 / 旧用户库仍能编译——
        /// 真删白名单会让冻结件整库解析/编译红（那是 oracle 资产），所以只能显式标废弃。标签必须当场说清
        /// 「写了不生效」，否则作者会以为还能配（与 lint 黄码 `legacy_key_deprecated` 同一份口径）。</para>
        /// </summary>
        public const string DeprecatedSuffix = "（已废弃）";

        // ============================================================================================
        // 顶层字段名 → 中文（覆盖 SkillDefFieldMetaTable.TopLevelFieldNames 全 66 键）
        // ============================================================================================
        public static string Field(string field)
        {
            if (field == null) return "";
            switch (field)
            {
                // 身份
                case "skill_id": return "技能标识";
                case "wuhun_id": return "武魂";
                case "type": return "类型";
                case "school": return "流派";
                case "name": return "名称";
                case "display_desc": return "技能说明";
                case "desc_auto": return "自动描述";
                case "icon": return "图标";
                // 获取
                case "acquire_mode": return "怎么获得";
                case "min_ring": return "指定第几环进随机池";
                case "fixed_ring": return "指定第几环必得";
                case "min_year": return "必得位魂环下限";   // v3.2 第 4 步：六档下拉（十年=不限）
                case "weight": return "抽中概率";
                // 机制补齐波批 2：变体组 / 共享引用（spec §1.3①/§2.3①）
                case "variant_group": return "互斥组名";
                // P2 波 · P2-9：随机元素开关（施放期重掷，与授予期抽签正交）
                case "random_variant": return "随机元素";
                case "shared_for": return "共享给哪些武魂";
                // 积分片 b（I2 甲/R7）：加成项 6 选 1 + 设计年份（命名与 min_year 年份门槛 / year_scale 年份曲线区分）
                case "boost_kind": return "额外强化项";
                case "boost_points": return "投入积分数";
                case "over_absorb_year": return "超限年份";
                // 组合
                case "targeting": return "目标";
                case "target_params": return "目标参数";
                case "delivery": return "投送";
                case "delivery_params": return "投送参数";
                // melee-qi：挥砍窗口四键的字段名（外放包 vocabulary §1 的人话列靠 Field 取）
                case "delivery_params.window_type": return "窗口约束";
                case "delivery_params.window_time": return "窗口时间";
                case "delivery_params.window_count": return "窗口次数";
                case "delivery_params.repeat": return "重复施放";
                case "payloads": return "效果块";
                case "special_handler": return SpecialHandlerConcept();
                // 时序
                case "phase_hooks": return "相位挂载";
                // 消耗冷却
                case "cost_spirit": return "魂力消耗";
                case "cost_stamina": return "体力消耗";
                case "cost_hp": return "每次扣血";
                case "cost_item": return "消耗物品";
                case "cd": return "冷却";
                case "cooldown_group": return "共冷却组名";
                case "charges": return "可连放几次";
                case "gcd": return "公共冷却";
                // 引导
                case "channel": return "引导矩阵";
                case "interrupt_matrix": return "打断源矩阵";
                // 演出
                case "anim_spec": return "施放动作";
                case "sound_key": return "音效";
                case "volume": return "音量";
                case "pitch": return "音调高低";
                case "vfx_preset": return "特效预设";
                case "vfx_color": return "特效颜色";
                case "vfx_scale": return "特效大小";
                // 治理
                case "enabled": return "启用";
                case "author": return "作者";
                case "owner_id": return "设计者";
                case "def_version": return "定义版本";
                case "clamp_profile": return "钳制档";
                // 被动扩展
                case "mode": return "被动模式";
                case "trigger": return "触发条件";
                case "chance": return "触发几率";
                case "icd": return "触发间隔";
                // V2 兼容
                case "slot": return "预设魂环年限";
                case "template_ref": return "模板引用";
                case "spirit_drain_per_sec": return "每秒魂力消耗";
                case "dmg_scale": return "伤害倍率";
                // M8-04c 语义扩展（顶层）
                case "weapon_filter": return "限定武器";
                case "weapon_filter.hands": return "单双手过滤";
                case "weapon_filter.skill_types": return "武器种类";
                case "empower": return "赋能状态机";
                // M4（P0-6）：empower 块的载荷命中半径（与投送/载荷域的投射物命中半径同名不同义）
                case "empower.hit_radius": return "载荷命中半径";
                // 弹射链：命中后弹射到周围最近 N 名敌人（empower 块内两键；0 = 不弹射）
                case "empower.bounce_count": return "弹射目标数";
                case "empower.bounce_radius": return "弹射链跳范围";
                // B 波 B1：矿/石特攻倍率（empower 块内键）
                case "empower.terrain_mult": return "地形特攻倍率";
                // P2 小机制片 B：瞄准型赋能的弹道追踪速率（empower 块内键；0 = 不追踪）
                case "empower.homing": return "弹道追踪速率";
                case "modifiers": return "改造槽";
                case "passive_link": return "被动联动";
                // 被动效果容器（被动入池波 S1）：与 CSV 列同名，前缀只避 payloads[].condition 的字面歧义
                case "passive_effects": return "被动效果";
                case "passive_condition": return "被动条件";
                case "scope_tag": return "用途分类";
                case "gate": return "施放前置门";
                case "empty_cast": return "空放分支";
                case "year_scale": return "年份曲线";
                case "true_body_variant": return "真身态变体";
                case "segments": return "多段连击";
                case "environment": return "环境条件";
                case "slot_replace": return "槽替换";
                case "control_dr": return "控制递减";
                case "control_dr.enabled": return "启用";
                case "control_dr.ratio": return "递减比";
                case "control_dr.window": return "重置窗口";
                case "control_dr.immune_at": return "免控次数";
                // G21 削韧处决窗口（区分 G20 field_finisher「领域终结」：此处是目标破防后的伤害倍率）
                case "finisher_window": return "削韧处决窗口";
                case "finisher_window.enabled": return "启用";
                case "finisher_window.trigger": return "触发条件";
                case "finisher_window.hp_threshold": return "残血阈值";
                case "finisher_window.multiplier": return "处决倍率";
                case "finisher_window.cost": return "预算代价";
                case "finisher_window.execute": return "低于阈值即死";
                // G24 连招窗口（区分 G42 segments「同技多段」：此处是**跳技** A 开窗放松 B 的 CD）
                case "combo_window": return "连招窗口";
                case "combo_window.enabled": return "启用";
                case "combo_window.window": return "窗口时长";
                case "combo_window.trigger": return "开窗时机";
                case "combo_window.scope": return "受益作用域";
                case "combo_window.scope_value": return "作用域取值";
                case "combo_window.cd_reduce": return "冷却减免比例";
                case "combo_window.refresh": return "重复触发";
                // G27 施法队列/预输入（区分 G24 连招窗口：此处只是**同一个按键**的时机容错）
                case "cast_queue": return "施法队列";
                case "cast_queue.enabled": return "启用";
                case "cast_queue.window": return "预输入窗口";
                case "toggle": return "开关技";
                case "toggle.enabled": return "启用";
                case "toggle.drain_per_sec": return "持续消耗";
                case "toggle.drain_resource": return "消耗资源";
                case "toggle.max_duration": return "最长维持";
                case "toggle.min_on": return "最短维持";
                case "toggle.off_cd_ratio": return "关闭退CD比例" + DeprecatedSuffix;
                case "toggle.off_payloads": return "关闭时效果";
                case "resource_convert": return "资源互换";
                case "resource_convert.enabled": return "启用";
                case "resource_convert.from": return "主消耗资源";
                case "resource_convert.to": return "代付资源";
                case "resource_convert.ratio": return "转换比";
                case "resource_convert.cap": return "单次转换上限";
                default: return field;
            }
        }

        // ============================================================================================
        // 参数键 → 中文（payload / target_params / delivery_params 共用词表）
        // 语境区分（19单记债）：同键双义 Primitive Obsession——顶层字段 Field("type")="类型"（主动/被动），
        // 本处 ParamKey("type")="伤害类型"（payload 参数 slash/blunt/…）；同理 Field("mode")="被动模式" vs ParamKey("mode")="位移形态"。
        // ============================================================================================
        public static string ParamKey(string key)
        {
            if (key == null) return "";
            switch (key)
            {
                case "radius": return "半径";
                case "angle": return "角度";
                case "range": return "射程";
                case "length": return "长度";
                case "width": return "宽度";
                case "interval": return "间隔";
                case "tick_interval": return "每跳间隔";
                case "duration": return "持续";
                case "speed": return "速度";
                case "distance": return "距离";
                case "delay": return "延迟";
                case "window": return "窗口";
                // C 波 S1（C10）：reactive_window 的盾反眩晕秒数（参数面板左列）
                case SkillReactiveRules.BlockStunKey: return "盾反眩晕";
                // 片 B6-a（乙案）：受击触发两个修饰键（参数面板左列 / 外放词表同一份）
                case SkillReactiveRules.ReactiveWindowParamKey: return "受击触发";
                case SkillReactiveRules.HitTimingParamKey: return "触发时机";
                // 模块组装化批 B2：引导触发修饰键 + 引导专属环绕两键（参数面板左列；白名单全量中文锁）
                case SkillChannelCarrierRules.ChannelHoldParamKey: return "按住引导";
                case SkillChannelCarrierRules.GuideOrbitParamKey: return "引导环绕";
                case SkillChannelCarrierRules.OrbitFacingParamKey: return "环绕朝向";
                // D22/F10：引导蓄力齐放（参数面板左列 / 外放词表同一份）
                case SkillChannelCarrierRules.ChargeReleaseParamKey: return "蓄力齐放";
                // C 波 S3（C8）：闪身步的两个闪烁键（参数面板左列）
                case BlinkOnHitRules.BlinkDistanceKey: return "闪烁距离";
                case BlinkOnHitRules.BlinkPierceKey: return "闪烁穿怪";
                // C 波 S2（C1）：免死金牌的三个触发载荷键（参数面板左列；只归 apply_buff 的 death_ward 块）
                case DeathWardSaveRules.OnLethalHealPctKey: return "免死回血%";
                case DeathWardSaveRules.OnLethalCleanseKey: return "免死清负面";
                case DeathWardSaveRules.OnLethalCooldownKey: return "免死冷却秒";
                case "splash_radius": return "溅射半径";
                case "drain_per_sec": return "每秒消耗";
                // 片 4a-2（B-2/B16）：持续区域按百分比扣资源三键 + toggle 迁移隐藏标记键
                case "drain_spirit_pct": return "每秒扣魂力%";
                case "drain_hp_pct": return "每秒扣生命%";
                case "drain_stamina_pct": return "每秒扣体力%";
                case SkillParamRules.ToggleOriginParamKey: return "开关迁移标记（隐藏）";
                case "stat": return "属性";
                case "flag": return "标记";
                case "resource": return "资源";
                case "type": return "伤害类型";
                case "stat2": return "副属性";
                case "stagger": return "削韧";
                case "knockback": return "击退";
                case "scale": return "倍率";
                case "count": return "数量";
                // legacy 退役批·R4c：投送域 `pattern` 机制已删（R3a；散开角自动 (数量−1)×12°）⇒ 留口键标废弃。
                // 载荷域的同一个键（launch_projectile 的 crescent/lance 造型）走 PayloadParamKey，两域各说各的（禁一刀切）。
                case "pattern": return "弹道" + DeprecatedSuffix;
                case "amount": return "数值";
                case "value": return "数值";
                case "cooldown": return "冷却";
                case "window_time": return "窗口时间";
                case "window_count": return "窗口次数";
                // melee-qi：挥砍窗口的两个闭集键（delivery_params 域；与 empower 块同名但不同命名空间）
                case "window_type": return "窗口约束";
                case "repeat": return "重复施放";
                case "heal_pct": return "治疗比例";
                // legacy 退役批·R3c：「命中落点持续回复领域」机制已整删 ⇒ 本键只剩语法留口
                // （v3 冻结件 / 旧用户库解析容忍，写了静默无效）；R4c 起标签统一口径「（已废弃）」。
                case SkillEntityParamKeys.ZoneDuration: return "领域存续" + DeprecatedSuffix;
                case "ticks": return "跳数";
                case "radius_growth": return "半径成长";
                // 种子真实在用（SkillDefV3TemplateSeeds：lock_move/inverse_target_scale 属 channel_hold，mode 属 dash/traversal）
                case "lock_move": return "锁定移动";
                // legacy 退役批·R4c：反比缩放运行期恒 1.0（片 4c-1 已摘专属表）⇒ 留口键标废弃
                case "inverse_target_scale": return "目标反比缩放" + DeprecatedSuffix;
                case "mode": return "位移形态";
                // ---- N19 补漏：SkillParamRules 白名单（Target/Delivery/Payload/Condition）全量中文 ----
                // 06 瞄准/过滤/排序/超距
                case "center": return "中心点";
                case "sort_by": return "命中方式";
                case "map_point": return "地图选点";
                case "targeting_phase": return "选目标时机";
                case "over_range": return "超距行为";
                case "creature_filter": return "生物过滤";
                case "line_of_sight": return "视线遇阻";
                case "include_players": return "含玩家(PvP)";
                // 投送形态共用键 / 形态专属键
                case "charges": return "充能次数";
                case "trigger_on_enter": return "进入触发";
                // C39：pierce 是 0/1 开关（SkillV2Enums flag 集），不是「次数」——旧标签「穿透数」暗示错误语义
                case "pierce": return "穿透";
                // 区域跟随恢复批（zone-follow，2026-12-20）：持续域跟随施法者已恢复现役，标签去掉废弃后缀
                case ZoneFollowRules.ParamKey: return "跟随施法者";
                // 07 弹道参数包
                case "spawn_height": return "出生高度";
                case "fall": return "下落模式";
                case "gravity": return "重力";
                case "homing": return "追踪";
                case "bounce": return "弹射次数";
                case "lifetime": return "存续时间";
                case "hit_radius": return "命中半径";
                case "weapon_scale": return "武器尺寸";
                case "prefab": return "原版造型";
                case SkillVanillaWeaponCatalog.ParamKey: return "武器造型";
                // 08 位移家族
                case "destination_mode": return "目的地模式";
                case "distance_mode": return "距离语义";
                // 效果块（payload）内联参数
                case "ratio": return "占比";
                // v3.2 第 2 步：`base` 伤害基数属性源（词表单源 StatSourceVocabulary 七词；缺省 power = 武器伤害）
                case StatSourceVocabulary.ParamKey: return "属性源";
                case "max_stacks": return "最大层数";
                // 机制补齐波 M5-part0（P0-7）：载荷域核销次数（与投送域 charges「充能次数」同名不同义，
                // 标签必须区分开，否则作者会把两个域当成同一个东西）
                case SkillParamRules.AttackChargesKey: return "核销次数";
                case "value2": return "副数值";
                case "mult": return "地形伤害倍率";
                case "composition": return "伤害组成";
                case "mask": return "类别掩码";
                case "mark": return "标记";
                // M8-R4-d/C16：标记引爆的两个专用键（旧写法 value/scale 仍兼容，新键显式优先）
                case PayloadSemanticsKeys.MarkBlastFlat: return "引爆固伤";
                case PayloadSemanticsKeys.MarkBlastScale: return "引爆倍率";
                // 10 跨技冷却作用域（G37）
                case "cd_scope": return "冷却作用范围";
                case "cd_scope_value": return "冷却范围取值";
                case "cd_op": return "冷却动作";
                // 09 实体面（召唤/护盾/领域）
                case SkillEntityParamKeys.Formation: return "排布形态";
                case SkillEntityParamKeys.Unit: return "召唤单位";
                case SkillEntityParamKeys.Refresh: return "护盾刷新";
                // 机制补齐波批 3 · S2（载荷域新键片）：四个新载荷键的标签
                //   （`type` 是既有键、复用下面的「伤害类型」标签，不另写）
                case PayloadSemanticsKeys.StaggerFlat: return "削韧点数";
                case SkillEntityParamKeys.ShieldMaxCap: return "盾上限(生命%)";
                // legacy 退役批·R3b 留口键（机制已删；v3 冻结件/旧库仍写，标号保留以免报错串掉回 ASCII）
                // R4c：三键标签统一标「（已废弃）」（载荷域，运行期零消费）
                case PayloadSemanticsKeys.Flat: return "固定伤害" + DeprecatedSuffix;
                case PayloadSemanticsKeys.CrowdScalePct: return "每敌增幅(%)" + DeprecatedSuffix;
                case PayloadSemanticsKeys.CrowdMaxPct: return "增幅上限(%)" + DeprecatedSuffix;
                // melee-empower-qi S1：launch_projectile 的两个自有键
                // （speed/distance/radius/count/pierce/pattern/prefab 复用上面已有的同名标签，禁写第二份）
                case SkillLaunchParams.DirectionKey: return "方向";
                case SkillLaunchParams.MinDistanceKey: return "贴脸免判距离";
                // C 波 · S4 · C3：伤害重定向的两个自有键（ratio/radius/count 复用同名标签）
                case DamageRedirectRules.RedirectModeKey: return "重定向方向";
                case DamageRedirectRules.SelfTakePctKey: return "自身仍承受比例";
                // C 波 · S6（C6/C7）：平台/多段跳六个自有键
                case FootPlatformRules.ModeKey: return "平台模式";
                case FootPlatformRules.ThicknessKey: return "板厚";
                case FootPlatformRules.DescendKey: return "蹲降速度";
                case AirJumpRules.CountKey: return "空中跳次数";
                case AirJumpRules.SpiritKey: return "每次跳魂耗";
                case AirJumpRules.UpSpeedKey: return "空中跳高度";
                // 被动效果·对敌槽（`hit_slow_pct` 不是 StatusStat，回落 Stat 词表只会显 wire，故在此显式中文化；
                // 画布/回弹/提示均走本开关，编辑器与 lint 文案共用一套）
                case "hit_slow_pct": return "命中减速";
                // 被动条件
                case "hp_pct": return "生命比例";
                case "chance": return "触发几率";
                case "stack": return "层数";
                case "tag": return "标签";
                // 15b：内置冷却（秒，0 = 旧行为无冷却）；与顶层 Field("icd")="触发间隔"同词（同一概念单标签）
                case SkillParamRules.IcdKey: return "触发间隔";
                // M8-R4-d/C33：光环作用集合是否含施法者自身（0/1，缺省 1 = 旧行为）
                case AuraPulseRules.IncludeSelfKey: return "包含自身";
                // ---- D-38 文案批：补 6 个「文案里出现过、但 ParamKey 查不到」的键（只补映射，不改任何数据/口径） ----
                // 前 5 个在 Field() 里已有**层前缀点号**标签（toggle.* / control_dr.* / weapon_filter.*）；
                // 这里补裸键别名，字面量与 Field() 那几处**逐字相同**（xUnit 锁 ParamKey(k) == Field(dotted) 防漂移）。
                // 为何不删 Field 的点号 case：面板行标题仍走 Field（点号路径），两处各自服务不同调用面。
                case "max_duration": return "最长维持";          // Field("toggle.max_duration")
                case "min_on": return "最短维持";                // Field("toggle.min_on")
                case "off_cd_ratio": return "关闭退CD比例" + DeprecatedSuffix;      // Field("toggle.off_cd_ratio")
                case "immune_at": return "免控次数";             // Field("control_dr.immune_at")
                case "skill_types": return "武器种类";           // Field("weapon_filter.skill_types")
                // empower 的攻击载荷块（JSON: empower.attack_payload）；仓内既有中文口径「赋能攻击载荷」
                // （SkillCastCapabilityRules / SkillEmpowerRules 注释），此处取短名「攻击载荷」。
                case "attack_payload": return "攻击载荷";
                // 未显式列举的键（被动效果/属性 EffectKeys 等）统一回落到 Stat 词表：
                // 单源不双写（防 ParamKey/Stat 两套漂移）；Stat 也不认识 → 原样回退 key（不吞信息）。
                default: return Stat(key);
            }
        }

        /// <summary>
        /// 参数键标签 + 原 wire 键（有中文时拼成「半径（radius）」，无中文时只显原键）。
        /// N19：lint 红黄字 / 画布回弹 / 添加失败提示统一走这里——既能“说人话”又能对标排查拼写。
        /// </summary>
        public static string ParamKeyWithWire(string key)
        {
            if (string.IsNullOrEmpty(key)) return "";
            string label = ParamKey(key);
            return string.Equals(label, key, StringComparison.Ordinal) ? key : label + "（" + key + "）";
        }

        /// <summary>
        /// D-38 文案批：把提示/描述文案里的 **wire 键名** 换成「中文标签（wire）」——只服务**显示层**。
        /// <para>
        /// 口径（尘拍板③ + 审察十一裁）：
        /// <list type="bullet">
        /// <item>**只在中文下生效**：<see cref="L.UseEnglish"/> ⇒ 原样返回（英文面零改动）；</item>
        /// <item>**幂等**：已是「标签（wire）」形态（命中词紧前是 `（`、紧后是 `）`）⇒ 跳过，不二次括注
        ///   （D-40 通知「生命比例（hp_pct）」与 D-39 新文案都靠这条不被打包）；</item>
        /// <item>**两级匹配**：2a 先试**点号路径**（`finisher_window.cost` →「预算代价（finisher_window.cost）」，
        ///   查 <see cref="Field"/>）；2b 再试**多词 snake_case**（查 <see cref="ParamKey"/>）；
        ///   **单字键（type/name/ratio/enabled/empower/duration…）一律不替换**——同名跨域会串义（Q-2 裁）；</item>
        /// <item>**黑名单**：`m_*`（反射字段）、`dd_*`（命令名）、`skill_id`、技能/标记 id 形（`w06_poison`、`wNN_xxx`）永不替换；</item>
        /// <item>**查不到标签 ⇒ 原样**（不臆造）；**未知/无下划线词**原样；</item>
        /// <item>🔴 **纯显示**：绝不可回写 `def`（`SkillForgeDescription.RefreshIfAuto` 会把生成串写进 display_desc，见 L10 锁）。</item>
        /// </list>
        /// </para>
        /// <para>调用面：面板三出口（`SetLintText` / `BuildHintRow` / `BuildWarnHintRow`）+ 描述三个显示点（Resolve 之后）。</para>
        /// </summary>
        public static string LocalizeWireKeys(string text)
        {
            if (string.IsNullOrEmpty(text) || L.UseEnglish) return text;

            var sb = new StringBuilder(text.Length + 32);
            int i = 0;
            while (i < text.Length)
            {
                // 词首判定：前一个字符不能是标识符字符（下划线/字母/数字）
                if (!IsWireTokenStart(text, i))
                {
                    sb.Append(text[i]);
                    i++;
                    continue;
                }

                // 2a：整条点号路径（a.b[.c…]）
                int pathEnd = ScanWirePath(text, i);
                if (pathEnd > i)
                {
                    string path = text.Substring(i, pathEnd - i);
                    if (path.IndexOf('.') >= 0 && !IsBlacklistedWireKey(path)
                        && !string.Equals(WireLabel(path), path, StringComparison.Ordinal))
                    {
                        if (IsAlreadyAnnotated(text, i, pathEnd))
                        {
                            sb.Append(path);   // 已是「（a.b）」形态 ⇒ 整段原样（幂等）
                            i = pathEnd;
                            continue;
                        }
                        sb.Append(WireLabel(path)).Append('（').Append(path).Append('）');
                        i = pathEnd;
                        continue;
                    }
                    // 点号路径无标签（或已括注）：只按「首段」当普通 token 处理，尾段留给后续扫描
                    int headEnd = ScanWireIdent(text, i);
                    string head = text.Substring(i, headEnd - i);
                    AppendWireToken(sb, text, head, i, headEnd);
                    i = headEnd;
                    continue;
                }

                // 2b：多词 snake_case 单词
                sb.Append(text[i]);
                i++;
            }
            return sb.ToString();
        }

        /// <summary>token 起点：当前是 [a-z] 且前一字符不是标识符字符（下划线与数字都算标识符）。</summary>
        private static bool IsWireTokenStart(string text, int i)
        {
            char c = text[i];
            if (c < 'a' || c > 'z') return false;
            if (i == 0) return true;
            char prev = text[i - 1];
            // 允许 `.` 前导（点号路径尾段）由 ScanWirePath 统一消费，这里只排除标识符字符
            return !IsWireIdent(prev);
        }

        private static bool IsWireIdent(char c)
        {
            return (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '_';
        }

        /// <summary>扫描 a.b.c 形态路径（首个 ident 段 + 若干 `.`+ident 段）；无点号时返回首段末尾。</summary>
        private static int ScanWirePath(string text, int start)
        {
            int end = ScanWireIdent(text, start);
            if (end <= start || end >= text.Length) return end;
            while (end + 1 < text.Length && text[end] == '.')
            {
                char next = text[end + 1];
                if (next < 'a' || next > 'z') break;
                int segEnd = ScanWireIdent(text, end + 1);
                if (segEnd <= end + 1) break;
                end = segEnd;
            }
            return end;
        }

        private static int ScanWireIdent(string text, int start)
        {
            int i = start;
            while (i < text.Length && IsWireIdent(text[i])) i++;
            return i;
        }

        /// <summary>命中段是否已处于「（wire）」形态（幂等锚）。</summary>
        private static bool IsAlreadyAnnotated(string text, int start, int end)
        {
            return start > 0 && end < text.Length && text[start - 1] == '（' && text[end] == '）';
        }

        /// <summary>把一个 token（或多词 snake 段）按标签规则写入 sb；不替换时原样写入。</summary>
        private static void AppendWireToken(StringBuilder sb, string text, string token, int start, int end)
        {
            // 只收多词键（含下划线）；单字键一律原样（Q-2：同名跨域会串义）
            if (token.IndexOf('_') < 0 || IsBlacklistedWireKey(token) || IsAlreadyAnnotated(text, start, end))
            {
                sb.Append(token);
                return;
            }
            string label = WireLabel(token);
            if (string.Equals(label, token, StringComparison.Ordinal))
            {
                sb.Append(token);
                return;
            }
            sb.Append(label).Append('（').Append(token).Append('）');
        }

        /// <summary>
        /// 键 → 中文标签的**运行期复合解析**（D-38 单源）：
        /// 先 <see cref="ParamKey"/>（参数键域，含常量/dotted/Stat 回落），再 <see cref="Field"/>（字段/块域）。
        /// 两表都查不到 ⇒ 返回键本身（调用方据此原样保留，不臆造标签）。
        /// <para>为何要两级：54 条文案里的 47 键横跨两域——`duration` 这类是参数键（ParamKey），
        /// `passive_effects` / `weapon_filter` 这类是字段/块名（Field）；单查一表会漏掉另一域（实测 ParamKey 单表只覆盖 21/47）。</para>
        /// </summary>
        public static string WireLabel(string key)
        {
            if (string.IsNullOrEmpty(key)) return "";
            // ① 参数键域（含常量间接 / dotted / Stat 回落）
            string label = ParamKey(key);
            if (!string.Equals(label, key, StringComparison.Ordinal)) return label;
            // ② 字段/块名域（含 dotted 路径）
            label = Field(key);
            if (!string.Equals(label, key, StringComparison.Ordinal)) return label;
            // Q-5 显式豁免：two_handed 在文案里是**流派标签枚举值列举**的一项（:563），补标签会让 18 词列表
            // 只翻一项、句意更乱 ⇒ 有意不翻（L8 锁断言「有意无标签」）。
            if (string.Equals(key, "two_handed", StringComparison.Ordinal)) return key;
            // ③ 载荷种类值（apply_buff / launch_projectile …；单源 = PayloadKind）
            label = PayloadKind(key);
            if (!string.Equals(label, key, StringComparison.Ordinal)) return label;
            // ④ 固定域序查枚举值（触发条件 hp_below / 武器过滤 bow_only / 模式 true_body_link …）
            for (int i = 0; i < s_enumLabelDomains.Length; i++)
            {
                string domainLabel = EnumValue(s_enumLabelDomains[i], key);
                if (!string.Equals(domainLabel, key, StringComparison.Ordinal)) return domainLabel;
            }
            // ⑤ 面板 meta 表的枚举值标签（其余元表层值）
            string enumLabel;
            if (s_metaEnumLabels.TryGetValue(key, out enumLabel)) return enumLabel;
            // ⑥ 面板 meta 表的字段标签（如 drain_resource「引导扣什么」只在这张表里）
            string metaFieldLabel;
            if (s_metaFieldLabels.TryGetValue(key, out metaFieldLabel)) return metaFieldLabel;
            return key;
        }

        /// <summary>第五源的固定域序（确定性；只用于「文案里的裸值」翻译，不进任何写路径）。</summary>
        private static readonly string[] s_enumLabelDomains =
        {
            "trigger", "targeting", "delivery", "payload_kind", "weapon_filter",
            "mode", "type", "special_handler", "scope_tag", "acquire_mode"
        };

        /// <summary>wire → meta 表**字段**标签索引（首次使用时现建；同名字段多行时首行优先）。</summary>
        private static readonly Dictionary<string, string> s_metaFieldLabels = BuildMetaFieldLabels();

        private static Dictionary<string, string> BuildMetaFieldLabels()
        {
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            IReadOnlyList<ForgeFieldMeta> all = ForgeFieldMetaTable.All;
            for (int i = 0; i < all.Count; i++)
            {
                string field = all[i].Field;
                string label = all[i].Label;
                if (string.IsNullOrEmpty(field) || string.IsNullOrEmpty(label)) continue;
                if (map.ContainsKey(field)) continue;
                map[field] = label;
            }
            return map;
        }

        /// <summary>
        /// wire → 枚举标签的只读索引（首次使用时从 <see cref="ForgeFieldMetaTable.All"/> 现建，表内含运行时生成的
        /// 触发条件选项 ⇒ 与面板下拉逐字同源）。同名 wire 多行冲突时**首行优先**（表序确定）。
        /// </summary>
        private static readonly Dictionary<string, string> s_metaEnumLabels = BuildMetaEnumLabels();

        private static Dictionary<string, string> BuildMetaEnumLabels()
        {
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            IReadOnlyList<ForgeFieldMeta> all = ForgeFieldMetaTable.All;
            for (int i = 0; i < all.Count; i++)
            {
                ForgeEnumOption[] options = all[i].EnumValues;
                if (options == null) continue;
                for (int o = 0; o < options.Length; o++)
                {
                    string wire = options[o].Wire;
                    if (string.IsNullOrEmpty(wire) || string.IsNullOrEmpty(options[o].Label)) continue;
                    if (map.ContainsKey(wire)) continue;
                    if (string.Equals(wire, options[o].Label, StringComparison.Ordinal)) continue;
                    map[wire] = options[o].Label;
                }
            }
            return map;
        }

        /// <summary>黑名单：命令名 / 反射字段 / skill_id / 技能与标记 id 形（永不替换）。</summary>
        private static bool IsBlacklistedWireKey(string key)
        {
            if (string.IsNullOrEmpty(key)) return true;
            if (string.Equals(key, "skill_id", StringComparison.Ordinal)) return true;
            if (key.StartsWith("m_", StringComparison.Ordinal)) return true;
            if (key.StartsWith("dd_", StringComparison.Ordinal)) return true;
            // 技能/标记 id 形：w06_poison / W03_A05a / w15_ore_bonus
            if (key.Length >= 4 && (key[0] == 'w' || key[0] == 'W')
                && key[1] >= '0' && key[1] <= '9' && key[2] >= '0' && key[2] <= '9' && key[3] == '_')
            {
                return true;
            }
            return false;
        }

        /// <summary>
        /// 载荷域参数键标签（与 <see cref="ParamKey"/> 同一张词表，只对**两域共享键**给载荷域专属文案）。
        /// <para>为什么必须分域：`pattern` 在投送域是五值弹道预设（`linear/spread/pierce/splash/crescent`，
        /// 机制已随 R3a 整删 ⇒ 投送域标签仍标「已废弃」）；在载荷域只属于 `launch_projectile` 的造型覆写
        /// （`crescent/lance`；S5a 起 launch_projectile 运行期已恢复 ⇒ 载荷域是活键，不再标废弃）。
        /// 两域理由不同，标签各说各的——一刀切会把载荷域说成投送域的口径，读者会照错的那条改。</para>
        /// </summary>
        public static string PayloadParamKey(string key)
        {
            if (key == null) return "";
            switch (key)
            {
                case "pattern": return "弹道（月牙/枪尖）";
                default: return ParamKey(key);
            }
        }

        /// <summary>参数子键旋钮的占位提示（Fix 5：大小=radius 不再串"参数面板"）。</summary>
        public static string ParamRangeHint(string paramKey)
        {
            if (paramKey == null) return "数值";
            switch (paramKey)
            {
                case "radius": return "半径范围";
                case "angle": return "角度(度)";
                case "range": return "射程(米)";
                case "length": return "长度(米)";
                case "width": return "宽度(米)";
                case "distance": return "距离(米)";
                case "duration": return "持续(秒)";
                // C39：pierce 是 0/1 开关，占位提示报取值域，避免被当成「穿透次数」填数字
                case "pierce": return "穿透目标(0/1)";
                // v3.2 第 2 步：base 是属性源词表键（七词），不是数值——占位提示报取值域（编辑器数值回弹外）
                case StatSourceVocabulary.ParamKey:
                    // M1：占位提示从词表单源现取拼接（禁手写七词副本；词表加第 8 词时提示自动跟）
                    return "属性源(" + string.Join("/", StatSourceVocabulary.Wires) + ")";
                // m13：unit 的取值域提示从 catalog 现取拼接（禁手抄 4 只中文名副本）
                case SkillEntityParamKeys.Unit:
                    return "召唤单位(" + SummonUnitOptionsLabel() + "；留空=幻影)";
                // C 波 S3（C8）：两个闪烁键的取值域提示（AI 外放包按本列生成；上限从常量现取，禁手抄数字）
                case BlinkOnHitRules.BlinkDistanceKey:
                    return "闪烁距离(米，" + SkillParamSyntax.Fmt(BlinkOnHitRules.MinBlinkDistanceMeters)
                        + "~" + SkillParamSyntax.Fmt(BlinkOnHitRules.MaxBlinkDistanceMeters) + ")";
                case BlinkOnHitRules.BlinkPierceKey:
                    return "穿怪(0/1；缺省 1)";
                // C 波 S2（C1）：免死触发三键的取值域提示（AI 外放包按本列生成；边界与词表全从常量现取）
                case DeathWardSaveRules.OnLethalHealPctKey:
                    return "回血%(0~" + SkillParamSyntax.Fmt(DeathWardSaveRules.MaxHealPct) + ")";
                case DeathWardSaveRules.OnLethalCleanseKey:
                    return "清负面(" + DeathWardSaveRules.CleanseWireList + ")";
                case DeathWardSaveRules.OnLethalCooldownKey:
                    return "冷却秒(0~" + SkillParamSyntax.Fmt(DeathWardSaveRules.MaxCooldownSeconds) + ")";
                // 片 B6-a（乙案）：受击修饰键两枚的取值域提示（外放包按本列生成；词表从常量现取）
                case SkillReactiveRules.ReactiveWindowParamKey:
                    return "受击触发(0/1；1=受击时触发)";
                case SkillReactiveRules.HitTimingParamKey:
                    return "触发时机(" + SkillReactiveRules.HitTimingWireList + ")";
                // 模块组装化批 B2：引导三键的取值域提示（AI 外放包/工坊参数表按本列生成；词表从常量现取，禁手抄）
                case SkillChannelCarrierRules.ChannelHoldParamKey:
                    return "按住引导(0/1；1=本投送是持续引导触发，载体可以是投射物)";
                case SkillChannelCarrierRules.GuideOrbitParamKey:
                    return "引导环绕(0/1；1=引导期投射物绕身)";
                case SkillChannelCarrierRules.OrbitFacingParamKey:
                    return "环绕朝向(" + string.Join(", ", SkillChannelCarrierRules.OrbitFacingWireNames) + ")";
                case SkillChannelCarrierRules.ChargeReleaseParamKey:
                    return "蓄力齐放(0/1；1=引导期间只蓄不发，松手时一次齐放已蓄把数，上限 "
                           + SkillChargeReleaseRules.MaxChargeShots + " 把)";
                default: return "数值";
            }
        }

        /// <summary>
        /// 顶层字段数值占位人话提示（M8-20：对齐「半径范围」）；覆盖 Range 机读串「>=0」这类裸口径。
        /// 未覆盖字段返 null，调用方回退 meta.Range。
        /// </summary>
        public static string FieldRangeHint(string field)
        {
            switch (field)
            {
                case "dmg_scale": return "倍率(≥0)";
                case "cd": return "秒(≥0)";
                default: return null;
            }
        }

        // ============================================================================================
        // 参数值 → 中文（卡片流摘要 k=v 直露改讲结果；M8-20）
        // ============================================================================================

        /// <summary>伤害类型值 → 中文（与 SkillForgeDescription 自动描述同词表，slash=斩击/…）。大小写不敏感。</summary>
        public static string DamageType(string wire)
        {
            if (wire == null) return "";
            switch (wire.Trim().ToLowerInvariant())
            {
                case "slash": return "斩击";
                case "blunt": return "钝击";
                case "pierce": return "穿刺";
                case "chop": return "劈砍";
                case "pickaxe": return "镐击";
                case "spirit": return "灵魂";
                case "fire": return "火焰";
                case "frost": return "冰霜";
                case "lightning": return "雷电";
                case "poison": return "毒素";
                default: return wire;
            }
        }

        /// <summary>弹道预设值 → 中文（linear=直线/…/crescent=月牙）。大小写不敏感。</summary>
        public static string ProjectilePattern(string wire)
        {
            if (wire == null) return "";
            switch (wire.Trim().ToLowerInvariant())
            {
                case "linear": return "直线";
                case "spread": return "散射";
                case "pierce": return "穿透";
                case "splash": return "溅射";
                case "crescent": return "月牙";
                default: return wire;
            }
        }

        /// <summary>
        /// melee-empower-qi S1：`launch_projectile` 的方向码 → 中文（spec §3.1.10 定稿词表）。
        /// 值域单源 = <see cref="SkillLaunchProjectileRules.DirectionWireNames"/>（本函数只负责显示，
        /// 词表外/空串原样回退，不崩不吞信息——与 <see cref="ProjectilePattern"/> 同口径）。
        /// 大小写敏感：方向码本身就是小写闭集，`H` 不是合法码，显示层也不替它猜。
        /// </summary>
        public static string LaunchDirection(string wire)
        {
            if (wire == null) return "";
            switch (wire.Trim())
            {
                case SkillLaunchParams.DirectionAuto: return "跟随动作";
                case SkillLaunchParams.DirectionH: return "水平横斩";
                case SkillLaunchParams.DirectionV: return "垂直竖劈";
                case SkillLaunchParams.DirectionD: return "斜（\\）";
                case SkillLaunchParams.DirectionU: return "斜（/）";
                case SkillLaunchParams.DirectionT: return "直刺";
                case SkillLaunchParams.DirectionR: return "环形扩散";
                // 显示词表沿用 spec §3.1.10 定稿（"交叉双发"）；语义已按 12-05 修正为**一道剑气**（单弹体双网格），
                // 词表本身属 spec 定稿面，本文档不改值（要改走 spec 拍板）
                case SkillLaunchParams.DirectionX: return "交叉双发";
                default: return wire;
            }
        }

        /// <summary>
        /// melee-empower-qi S1：`launch_projectile` 的造型覆写 → 中文（crescent/lance）。
        /// 只在载荷域用：同一个 `pattern` 键在投送域是五值弹道预设（<see cref="ProjectilePattern"/>），
        /// 两域只有 `crescent` 重叠 ⇒ <see cref="ParamValue"/> 先认本表、未命中再回落投送表。
        /// </summary>
        public static string LaunchPattern(string wire)
        {
            if (wire == null) return "";
            switch (wire.Trim())
            {
                case SkillLaunchParams.PatternCrescent: return "月牙";
                case SkillLaunchParams.PatternLance: return "枪尖";
                default: return wire;
            }
        }

        /// <summary>属性/减益参数值 → 中文（apply_buff 的 stat 走增益词表、apply_debuff 的 stat 走减益词表；两词表不重叠故合并单源）。大小写不敏感。</summary>
        public static string Stat(string wire)
        {
            if (wire == null) return "";
            switch (wire.Trim().ToLowerInvariant())
            {
                // 增益属性（StatusStat，与 SkillForgeDescription.StatLabel 同词表）
                case "damage_pct": return "伤害加成";
                case "attack_pct": return "攻击加成";
                case "crit_chance_pct": return "暴击率";
                case "crit_damage_pct": return "暴击伤害";
                case "attack_speed_pct": return "攻击速度";
                case "move_speed_pct": return "移动速度";
                case "armor_pct": return "护甲加成";
                case "armor_flat": return "护甲";
                case "phys_res_pct": return "物理抗性";
                case "elem_res_pct": return "元素抗性";
                case "res_all_pct": return "全抗性";
                case "block_value": return "格挡值";
                case "block_reduce_pct": return "格挡减伤";
                case "fire_res_pct": return "火焰抗性";
                case "frost_res_pct": return "冰霜抗性";
                case "lightning_res_pct": return "雷电抗性";
                case "poison_res_pct": return "毒素抗性";
                case "lifesteal_pct": return "吸血";
                case "spirit_max": return "魂力上限";
                case "spirit_regen": return "魂力回复";
                case "hp_regen": return "生命回复";
                case "hp_max_pct": return "生命上限";
                case "hp_max_flat": return "生命上限";
                case "cooldown_pct": return "冷却缩减";
                case "next_attack_pct": return "下一次攻击";
                case "shield_hp": return "护盾";
                case "stamina_max": return "体力上限";
                case "stamina_regen": return "体力回复";
                case "stamina_cost_pct": return "体力消耗";
                case "carry_weight": return "负重";
                case "swim_speed_pct": return "游泳速度";
                case "stagger_pct": return "削韧";
                case "knockback_pct": return "击退";
                case "affinity": return "亲和";
                case "fall_dmg_reduce_pct": return "坠落减伤";
                // N19 补漏（SkillBuffVocabulary 44 名全覆盖）：此前 10 个在册属性无中文→下拉显 wire
                case "build_cost_scale_pct": return "建造消耗";
                case "parry": return "弹反";
                case "counter_attack": return "反击";
                case "death_ward": return "死亡守护";
                case "hp_regen_pct": return "生命回复(比例)";
                case "spirit_regen_pct": return "魂力回复(比例)";
                case "spirit_cost_pct": return "魂力消耗";
                // B24（2026-12-26 尘拍板）：运行期这个值是**减伤**（CombatPipeline 乘 `1 − min(pct,cap)/100`；
                // StatusGridFormatter / IconRegistry / TrueBodyRules 的显示名都叫「减伤」）——旧标签「受伤增幅」
                // 把语义说反了（自动描述会印「受伤增幅 +25%」）。本键只改文案，不改运行期数值逻辑。
                case "damage_taken_pct": return "减伤";
                case "reflect_pct": return "反伤";
                case "knockback_immune": return "击退免疫";
                // m8-flatmitigation：固定减伤点数（定值，受击先于抗性/护甲/格挡抵扣）
                case "damage_taken_flat": return "固定减伤";
                // 批 3 · S2 · P1-10：伤害转护盾（**与「吸血」区分**：吸血回血、本项挂盾）
                case "life_shield_pct": return "伤害转盾";
                // 批 3 · S3 · P1-3：弩射击间隔豁免（只对弩门生效；弓的射速仍走 attack_speed_pct）
                case "attack_interval_pct": return "弩射击间隔";
                // C 波 · S1 · C10：盾反眩晕秒数（弹反窗口里把攻击者定住多久；0/未写 = 不眩晕）
                case SkillReactiveRules.BlockStunKey: return "盾反眩晕";
                // C 波 · S3 · C8：一次性受击免伤层（一层 = 一次伤害整份归零 + 朝输入方向闪烁）
                case BlinkOnHitRules.HitImmuneWireName: return "受击免疫";
                // 小机制片 A（W15 负重如山）：矿石类物品的重量减免（50 = 矿重按一半计；**不是上限**）
                case "ore_weight_pct": return "矿物负重";
                // P0-3（元素转换，2026-12-08）：武器伤害转元素——**与「伤害加成」区分**（那是放大总伤）。
                // 两个续名列在词表里主要是为了「不把内部 wire 原样甩给玩家」（自动描述 / 工坊卡片流都会读它）：
                // `damage_convert_pct` 的完整句子由 `SkillForgeDescription.DescribeElementConvert` 补充。
                case "damage_convert_pct": return "武器伤害转换";
                case "damage_convert_type": return "转换元素";
                // 缺口清账波 3（2026-12-08）：体力定值直补（**与「体力回复」区分**：那是乘率，本项是点/秒）
                case "stamina_regen_flat": return "体力直补";
                // 缺口清账波 3（2026-12-08）：攻击体力消耗降低（**与「体力消耗」区分**：本项只作用于攻击且走次数通道）
                case "attack_stamina_cost_pct": return "攻击体力消耗";
                // N19 旧/缩短名别名（DdBuffs 缩短名 dd_buffadd crit、V2 旧键）→ 中文
                case "crit": return "暴击";
                case "crit_dmg": return "暴击伤害";
                case "dmg": return "伤害";
                case "backstab": return "背刺";
                // 减益（SkillDebuffKind，与 SkillForgeDescription.DebuffLabel 同词表）
                case "slow": return "减速";
                case "attack_slow": return "降低攻击速度";
                case "vuln": return "易伤";
                case "stun": return "眩晕";
                case "taunt": return "嘲讽";
                case "dot": return "持续伤害";
                // 批 3 · S3 · P1-4：束缚/定身（value≥100 移速归零；不足退化为减速）
                case "root": return "束缚";
                // B17 · 2026-12-23（尘端内反馈「注意字段用中文显示」）：破甲（SkillDebuffKind.ArmorBreak）。
                // 同词源：SkillForgeDescription.DebuffLabel(:2397)「破甲」/ ForgeFieldMetaTable(:739)「破甲」。
                // 此前 `Stat()` 未收录 ⇒ 成长路线选技层行内预览回落英文 `armor_break`。
                case "armor_break": return "破甲";
                // B17 · 2026-12-23：被动效果·对敌槽 `hit_slow_pct`（不是 StatusStat，只在 on_hit 消费）。
                // 同词源：SkillForgeFieldLabels.ParamKey(:334)「命中减速」（被动描述取词走的就是它）。
                // 此前 `Stat()` 未收录 ⇒ 选技层对被动行预览回落英文 `hit_slow_pct`。
                case "hit_slow_pct": return "命中减速";
                default: return wire;
            }
        }

        /// <summary>
        /// `on_lethal_cleanse` 的四词词表 → 中文（描述批）。
        ///
        /// <para><b>为什么新增而不是复用 Cleanse 载荷的词表</b>：`cleanse` 载荷的 `type` 走 `DamageType`，
        /// 而本键的四词（`none`/`all`/`custom`/`vanilla`）比它多一个 `none`（= 显式「不清」），
        /// 解析单源是 <see cref="DeathWardSaveRules.TryParseCleanse"/>，本函数只负责把结果翻成人话 ——
        /// 禁在描述层与编辑器各抽一份词表（那就是两套漂移源）。</para>
        /// </summary>
        /// <param name="value">线上词（`none`/`all`/`custom`/`vanilla`）。<b>严格小写</b>：四个词与运行时
        /// <see cref="DeathWardSaveRules.TryParseCleanse"/> 逐字比较（语法层也只收小写），本函数不得“偷偷宽容”
        /// 大写变体 —— 那会让作者以为 `ALL` 能生效。词表外/空串一律原样回显（不吞信息）。</param>
        public static string CleanseScope(string value)
        {
            if (value == null) return "";
            // `none` 不在枚举里（枚举只有三值，禁给枚举加 None 成员，那会改 `cleanse` 载荷的线上词表），
            // 所以它在这里单独认一次 —— 但比较口径与另外三词完全一致：Trim 后严格小写比对。
            if (string.Equals(value.Trim(), DeathWardSaveRules.CleanseNoneWire, StringComparison.Ordinal))
            {
                return "不清除";
            }
            bool hasCleanse;
            SkillCleanseScope scope;
            if (!DeathWardSaveRules.TryParseCleanse(value, out hasCleanse, out scope) || !hasCleanse)
            {
                return value;   // 词表外 / 空串：原样回显，不吞信息（与 ParamValue 其它分支同口径）
            }
            return CleanseScope(scope);
        }

        /// <summary>已解析的作用域 → 中文（描述层拼「清除{本句}」；判据单源 <see cref="SkillCleanseScope"/>）。</summary>
        public static string CleanseScope(SkillCleanseScope scope)
        {
            switch (scope)
            {
                // 自定义 SE 与原版异常全部清除
                case SkillCleanseScope.All: return "全部负面状态";
                // 只清本 Mod 自定义的 SE（如 SE_DdSlow）
                case SkillCleanseScope.Custom: return "魂技负面状态";
                // 只清原版异常（毒/燃烧/冰/焦油）
                case SkillCleanseScope.Vanilla: return "原版异常状态";
                // 片 4c-2（Q16/C11）：按效果性质分档（control 跨 custom/vanilla：冰/焦油 + 眩晕/定身同属控制）
                case SkillCleanseScope.Control: return "控制类负面";
                case SkillCleanseScope.Dot: return "持续伤害";
                default: return scope.ToString();
            }
        }

        /// <summary>
        /// 地形类目值 → 中文（`break_terrain.mask` 的类目名，真源 <see cref="SkillTerrainMaskRules.Names"/>）。
        /// <para>描述补全批 C（§8 #28）：全仓此前只有线名表，没中文标签 ⇒ 破坏地形句只能吐英文或裸数字。
        /// 词表本体（有哪些类目 / 顺序 / 位值）仍单源在 <see cref="SkillTerrainMaskRules"/>，本函数只负责显示。</para>
        /// </summary>
        public static string TerrainCategory(string wire)
        {
            if (wire == null) return "";
            switch (wire.Trim().ToLowerInvariant())
            {
                case "tree": return "树木";
                case "log": return "原木";
                case "rock": return "岩石";
                case "rock_big": return "矿石";
                case "destructible": return "可破坏物";
                default: return wire;
            }
        }

        /// <summary>资源参数值 → 中文（hp/spirit/stamina）。大小写不敏感。</summary>
        public static string Resource(string wire)
        {
            if (wire == null) return "";
            switch (wire.Trim().ToLowerInvariant())
            {
                case "hp": return "生命";
                case "spirit": return "魂力";
                case "stamina": return "体力";
                default: return wire;
            }
        }

        /// <summary>位移形态参数值 → 中文（special_traversal 的 mode=，真源 SpecialTraversalMode 十枚举）。大小写不敏感。</summary>
        public static string TraversalMode(string wire)
        {
            if (wire == null) return "";
            switch (wire.Trim().ToLowerInvariant())
            {
                case "sky_dive": return "凌空俯冲";
                case "shadow_dash": return "幽影闪袭";
                case "spider_sprint": return "蛛影疾行";
                case "burrow_ambush": return "地穴潜行";
                // M8-08 b 片新增五模式（否则下拉/摘要里只能看到英文线名）
                case "jump": return "抛物线跳跃";
                case "charge": return "冲撞";
                case "swap": return "换位";
                case "pull": return "拉拽击退";
                case "portal": return "传送门";
                // C 波 · S5 · C5：援护（瞬移到所指队友旁 + 两人各免疫一次）
                case "ally_guard": return "援护";
                default: return wire;
            }
        }

        /// <summary>
        /// 位移距离语义值 → 中文（delivery_params 的 distance_mode=，真源 SkillDistanceMode 四态）。
        /// <para>描述补全批 B（§6 #10）：补 `input_direction`（枚举第 4 成员，`SkillDisplacementRules` 里
        /// W06_A05a / SHARED_BLINK 两行在用）——旧词表只有三态，那两行会回落成英文 wire。</para>
        /// </summary>
        public static string DistanceMode(string wire)
        {
            if (wire == null) return "";
            switch (wire.Trim().ToLowerInvariant())
            {
                case "fixed": return "固定最远";
                case "aim_point": return "鼠标所指（受上限截断）";
                case "to_target": return "到目标身前停";
                case "input_direction": return "沿移动输入方向";
                default: return wire;
            }
        }

        /// <summary>
        /// `distance_mode` → 描述句里的方向状语（句子形）。
        /// <para><b>单源纪律</b>：语义表只在上方 <see cref="DistanceMode"/> 一张；本函数不按 wire 分支，
        /// 而是**根据那张表的输出**做句法改写（未知值/新增值原样回落，绝不自行维护第二份 wire↔含义映射）。
        /// 为什么需要：字段标签是名词短语（「鼠标所指（受上限截断）」/「到目标身前停」），
        /// 直接塞进「…冲刺 N 米」会不成句；`input_direction` 的标签「沿移动输入方向」本身可直用，
        /// 所以落 default（这也是变异靶的观测点：删掉该标签 → 描述层回退英文 wire）。</para>
        /// </summary>
        public static string DistanceModeAdverbial(string wire)
        {
            string label = DistanceMode(wire);
            switch (label)
            {
                case "固定最远": return "向前";
                case "鼠标所指（受上限截断）": return "向鼠标所指方向";
                case "到目标身前停": return "向目标身前";
                default: return label;
            }
        }

        /// <summary>
        /// C 波 · S4 · C3：`redirect_mode` 两值 → 中文（词表单源 <see cref="DamageRedirectRules.AimWireNames"/>，
        /// 本函数只负责显示：词表外/空串原样回退，不崩不吞信息）。大小写不敏感（与解析同一口径）。
        /// </summary>
        public static string RedirectAim(string wire)
        {
            if (wire == null) return "";
            switch (wire.Trim().ToLowerInvariant())
            {
                case DamageRedirectRules.ToEnemiesWire: return "分给周围的怪";
                case DamageRedirectRules.ToBuildingsWire: return "转给自己的建筑";
                default: return wire;
            }
        }

        /// <summary>传送目的地值 → 中文（delivery_params 的 destination_mode=，真源 SkillDestinationMode 八成员）。</summary>
        public static string DestinationMode(string wire)
        {
            if (wire == null) return "";
            switch (wire.Trim().ToLowerInvariant())
            {
                case "none": return "不传送";
                case "to_aim_point": return "传送到瞄准点";
                case "to_origin": return "传回施法起点";
                case "to_caster": return "传送到施法者";
                case "to_marked_point": return "传送到标记点";
                case "to_marked_point_plain": return "地图选点·纯传送";
                case "to_throw_mark": return "传送到投掷落点";
                case "behind_target": return "传送到目标身后";
                default: return wire;
            }
        }

        /// <summary>
        /// 参数键对应的值显示（卡片流摘要用）：
        ///   type → 伤害类型（DamageType）；pattern → 弹道（ProjectilePattern）；
        ///   stat → 属性/减益（Stat）；resource → 资源（Resource）；mode → 位移形态（TraversalMode）。
        /// 语境区分：本处 ParamValue("type") = payload 伤害类型（slash=斩击），而顶层 Field("type")="类型"（主动/被动），
        /// 以及 EnumValue("type") 按 wire 路由 active/passive 或伤害类型——同键双义，调用方按语境区分（19 单记债）。
        /// flag 为用户自定义标记符号（set_cooldown_or_flag），无固定词表，保持原样不翻译。
        /// </summary>
        private static string OrbitFacingLabel(string value)
        {
            switch (value)
            {
                case SkillChannelCarrierRules.OrbitFacingAim: return "瞄准方向";
                case SkillChannelCarrierRules.OrbitFacingUp: return "朝上";
                case SkillChannelCarrierRules.OrbitFacingDown: return "朝下";
                case SkillChannelCarrierRules.OrbitFacingOutward: return "朝外";
                default: return value;
            }
        }

        public static string ParamValue(string key, string value)
        {
            if (value == null) return "";
            switch (key)
            {
                case "type":
                    return DamageType(value);
                case SkillLaunchParams.PatternKey:
                    // 同一个 `pattern` 键活在两域：载荷域两值（crescent/lance，melee-empower-qi S1）
                    // 与投送域五值（弹道预设）。先认载荷域，未命中回落投送域——两表只重叠 crescent，不会串味。
                    string launchPattern = LaunchPattern(value);
                    if (!string.Equals(launchPattern, value, StringComparison.Ordinal)) return launchPattern;
                    return ProjectilePattern(value);
                case SkillLaunchParams.DirectionKey:
                    return LaunchDirection(value);
                case "stat":
                    return Stat(value);
                case "resource":
                    return Resource(value);
                case "mode":
                    return TraversalMode(value);
                case "distance_mode":
                    return DistanceMode(value);
                case "destination_mode":
                    return DestinationMode(value);
                // C 波 · S4 · C3：重定向方向两值 → 中文（词表单源 DamageRedirectRules.AimWireNames，
                // 词表外原样回退不崩不吞信息——与 DestinationMode 同口径）
                case DamageRedirectRules.RedirectModeKey:
                    return RedirectAim(value);
                // 窗口两个闭集键 → 中文（值域单源 = SkillDefV3Wire 窗口词表；原 swing_launch 专属值域随 R3b-2b 删，
                // 人话直接复用 empower 块同一套窗口词表标签函数 WindowType/RepeatMode，禁写第二份）
                case "window_type":
                    return WindowType(value);
                case "repeat":
                    return RepeatMode(value);
                // 模块组装化批 B2：环绕朝向四值 → 中文（词表单源 = SkillChannelCarrierRules.OrbitFacingWireNames，
                // 词表外原样回退不吞信息——与 destination_mode 同口径）
                case SkillChannelCarrierRules.OrbitFacingParamKey:
                    return OrbitFacingLabel(value);
                // 07 refine#3：prefab 取值显示中文别名（单源 SkillVanillaProjectileCatalog，与真下拉/校验同表）
                case "prefab":
                    return PrefabAlias(value);
                // R4-b/C28：`weapon_prefab` 取值同样显中文别名（单源 SkillVanillaWeaponCatalog）
                case "weapon_prefab":
                    return WeaponPrefabAlias(value);
                // 09 实体面：排布形态 / 护盾刷新语义（词表单源 SkillFormationVocabulary / SkillShieldRefreshVocabulary）
                case SkillEntityParamKeys.Formation:
                    return SkillFormationVocabulary.LabelOf(value);
                case SkillEntityParamKeys.Refresh:
                    return ShieldRefreshLabel(value);
                // m13：unit 取值显中文别名（单源 SkillSummonUnitCatalog，与真下拉/校验同表；空串 = 幻影）
                case SkillEntityParamKeys.Unit:
                    return SummonUnitAlias(value);
                // 10 G37：冷却作用范围/动作取值中文（词表单源 SkillCostRules 的线名）
                case "cd_scope":
                    return CdScopeLabel(value);
                case "cd_op":
                    return CdOpLabel(value);
                // R2-D1/C19：flag 的四个冷却线名给中文（解析单源 SkillCooldownFlagVocabulary，
                // 本处**不手抄第二份线名**：只按枚举给文案，词表外的自由标记名原样回显）
                case "flag":
                    return CooldownFlagLabel(value);
                // v3.2 第 5 步（第 2 步降级顺延）：`base` 属性源七词下拉人话（解析+人话名单源
                // StatSourceVocabulary.TryParse/LabelOf，词表外原样回显）
                case StatSourceVocabulary.ParamKey:
                    return StatBaseLabel(value);
                // 描述批（C 波 S2/C1）：`on_lethal_cleanse` 四词 → 中文（解析单源 DeathWardSaveRules.TryParseCleanse）
                case DeathWardSaveRules.OnLethalCleanseKey:
                    return CleanseScope(value);
                default:
                    return value;
            }
        }

        /// <summary>`base` 属性源线名 → 人话（护甲/格挡值/…；词表外原样回显，不吞信息）。</summary>
        public static string StatBaseLabel(string value)
        {
            StatSourceKind kind;
            return StatSourceVocabulary.TryParse(value, out kind) ? StatSourceVocabulary.LabelOf(kind) : value;
        }

        /// <summary>跨技冷却作用范围 → 中文（词表单源 <see cref="SkillCostRules.CdScope"/>）。</summary>
        public static string CdScopeLabel(string value)
        {
            switch ((value ?? "").Trim().ToLowerInvariant())
            {
                case "self": return "只改自己";
                case "slot": return "按槽位";
                case "school": return "按流派";
                case "tag":
                case "group": return "按冷却组";
                case "all": return "全部技能";
                default: return value;
            }
        }

        /// <summary>跨技冷却动作 → 中文（`set` 写死 / `reset` 清掉 / `add` 在剩余上增减）。</summary>
        public static string CdOpLabel(string value)
        {
            switch ((value ?? "").Trim().ToLowerInvariant())
            {
                case "set": return "直接设置";
                case "reset": return "清空冷却";
                case "add":
                case "shift": return "增减剩余";
                default: return value;
            }
        }

        /// <summary>
        /// 冷却 flag → 中文（R2-D1/C19）：线名解析单源 <see cref="SkillCooldownFlagVocabulary"/>，
        /// 本函数只负责文案；词表外的自由世界钩子标记名（w15_ore_bonus 等）原样返回。
        /// </summary>
        public static string CooldownFlagLabel(string value)
        {
            SkillCooldownFlag flag;
            if (!SkillCooldownFlagVocabulary.TryParse(value, out flag)) return value;
            switch (flag)
            {
                case SkillCooldownFlag.SetCd: return "冷却改为指定秒数";
                case SkillCooldownFlag.OverrideCd: return "冷却改为指定秒数（兼容别名）";
                case SkillCooldownFlag.Cooldown: return "冷却改为指定秒数（兼容别名）";
                case SkillCooldownFlag.ResetCd: return "立即清空冷却";
                default: return value;
            }
        }

        /// <summary>护盾刷新语义 → 中文（与 <see cref="SkillShieldRefreshVocabulary"/> 同源）。</summary>
        public static string ShieldRefreshLabel(string value)
        {
            if (string.IsNullOrEmpty(value)) return SkillShieldRefreshVocabulary.Labels[0];
            string v = value.Trim();
            for (int i = 0; i < SkillShieldRefreshVocabulary.Names.Count; i++)
            {
                if (string.Equals(SkillShieldRefreshVocabulary.Names[i], v, StringComparison.Ordinal))
                {
                    return SkillShieldRefreshVocabulary.Labels[i];
                }
            }
            return value;
        }

        /// <summary>召唤真单位 → 中文别名（值域单源 <see cref="SkillSummonUnitCatalog"/>；空串 = 幻影；词表外原样回显）。</summary>
        public static string SummonUnitAlias(string value)
        {
            string raw = value == null ? "" : value.Trim();
            if (raw.Length == 0) return "幻影";
            string prefabName;
            if (!SkillSummonUnitCatalog.TryNormalize(raw, out prefabName)) return raw;
            string alias = SkillSummonUnitCatalog.AliasOf(prefabName);
            return string.IsNullOrEmpty(alias) ? prefabName : alias;
        }

        /// <summary>召唤单位可选值的中文名单（从 catalog 现取拼接；禁手抄 4 只中文名副本）。</summary>
        public static string SummonUnitOptionsLabel()
        {
            var sb = new System.Text.StringBuilder(32);
            IReadOnlyList<SkillSummonUnitEntry> entries = SkillSummonUnitCatalog.Entries;
            for (int i = 0; i < entries.Count; i++)
            {
                if (i > 0) sb.Append('/');
                sb.Append(entries[i].Alias);
            }
            return sb.ToString();
        }

        /// <summary>
        /// 原版造型取值 → 中文别名（白名单单源 <see cref="SkillVanillaProjectileCatalog"/>）：
        /// 写入的是全小写 prefab 名，界面显示「火球术造型」这种人话；不在白名单则原样回显（不掩盖坏值）。
        /// </summary>
        public static string PrefabAlias(string value)
        {
            if (string.IsNullOrEmpty(value)) return "自制造型（未设）";
            string prefabName;
            if (!SkillVanillaProjectileCatalog.TryNormalize(value, out prefabName)) return value ?? "";
            string alias = SkillVanillaProjectileCatalog.AliasOf(prefabName);
            return string.IsNullOrEmpty(alias) ? prefabName : alias;
        }

        /// <summary>
        /// 原版**武器**造型取值 → 中文别名（白名单单源 <see cref="SkillVanillaWeaponCatalog"/>）：
        /// 写入的是蛇形小写（`sword_iron`），界面显示「铁剑」这种人话；不在白名单则原样回显（不掩盖坏值）。
        /// </summary>
        public static string WeaponPrefabAlias(string value)
        {
            if (string.IsNullOrEmpty(value)) return "未设（按当前武器）";
            string prefabName;
            if (!SkillVanillaWeaponCatalog.TryNormalize(value, out prefabName)) return value ?? "";
            string alias = SkillVanillaWeaponCatalog.AliasOf(prefabName);
            return string.IsNullOrEmpty(alias) ? prefabName : alias;
        }

        // ============================================================================================
        // 枚举 wire → 中文（瞄准 / 投送 / 效果块 / 钩子）
        // ============================================================================================

        public static string Targeting(string wire)
        {
            switch (wire)
            {
                case "self": return "自身";
                case "allies_radius": return "友军范围";
                case "enemy_front_single": return "敌方单体";
                case "enemy_cone": return "敌方锥形";
                case "enemy_circle_self": return "自身圆形";
                case "enemy_circle_point": return "指定点圆形";
                case "enemy_line": return "敌方直线";
                case "world_terrain": return "地形范围";
                case "none": return "无瞄准";
                default: return wire ?? "";
            }
        }

        public static string Delivery(string wire)
        {
            switch (wire)
            {
                case "instant": return "瞬发";
                case "projectile": return "投射物";
                case "chain_jump": return "连锁跳转";
                case "dash_move": return "冲刺位移";
                case "persistent_zone": return "持续区域";
                case "channel_hold": return "引导施放";
                case "reactive_window": return "反击窗口";
                case "empower": return "赋能";
                case "none": return "无投送";
                // melee-qi：第 11 种投送（spec §5.3 定稿中文标签，wire 值一字不改）
                case "swing_launch": return "挥砍释放";
                default: return wire ?? "";
            }
        }

        public static string PayloadKind(string wire)
        {
            switch (wire)
            {
                case "damage": return "伤害";
                case "dot": return "持续伤害";
                case "heal_resource": return "回复";
                case "apply_buff": return "增益";
                case "apply_debuff": return "减益";
                case "cleanse": return "驱散";
                case "break_terrain": return "破坏地形";
                case "set_cooldown_or_flag": return "冷却/标记";
                case "ally_damage_share": return "分摊伤害";
                // M8-09：本地剪影召唤（零 ZDO）
                case "summon": return "召唤";
                // M8-R3-c/D6：传送目标（schema 已定义；他人目标权威执行归 13/14）
                case "teleport_targets": return "传送目标";
                // melee-empower-qi S1：第 12 种载荷（近战赋能命中时从刀锋发射剑气）
                // S5a（尘 2026-12-17 08:1x「现在做」）：launch_projectile 运行期已恢复（SkillPayloadExecutor 有
                // LaunchProjectile 分支 + SkillLaunchProjectileRuntime 整簇）⇒ 标签去掉 R4c 的「（已废弃）」后缀，
                // 恢复为活功能（内置 4 条剑气 + 工坊 empower×projectile 写侧同批解禁）。
                case "launch_projectile": return "发射投射物";
                // C 波 · S4 · C3：第 13 种载荷（你受伤时把伤害分给周围的怪 / 转给建筑）
                case "damage_redirect": return "伤害重定向";
                // C 波 · S6（C6/C7）：第 14/15 种载荷
                case "foot_platform": return "脚下平台";
                case "air_jump": return "多段跳";
                default: return wire ?? "";
            }
        }

        /// <summary>
        /// 武魂 ID → 中文名（N19）：真源 = <see cref="WuhunData.NameOf"/>（`wuhun.csv` 的 `wuhun_name` 列，已加载表，不新增 CSV 依赖）。
        /// 只影响显示，**不改 wire 值与存档口径**；ID 不在册时原样回退（不崩不吞信息）。
        /// </summary>
        public static string Wuhun(string wire)
        {
            if (string.IsNullOrEmpty(wire)) return "";
            return WuhunData.NameOf(wire);
        }

        /// <summary>「特殊机制」概念名单源（卡片种类名/字段名/摘要统一口径；区别于 SpecialHandler(wire) 的具体机制值标签）。</summary>
        public static string SpecialHandlerConcept()
        {
            return "特殊机制";
        }

        /// <summary>
        /// 「特殊机制」具体机制值的中文标签（6 个真实钩子 + 无）。
        /// <para>模块组装化批 B6 文案收口：战斗 4 值（`ally_damage_share` / `special_traversal` /
        /// `death_ward_seal` / `orbit_weapon_volley`）随枚举硬退役，中文标签一并摘除。存量旧库/旧 CSV 里若仍读到
        /// 这些 wire（墓碑映射之前的字节、外部手写 JSON），走 <c>default</c> 原样回退 wire 名 —— **软回落保留**：
        /// 显示不崩、不吞信息，只是不再给中文名。</para>
        /// </summary>
        public static string SpecialHandler(string wire)
        {
            if (string.IsNullOrEmpty(wire) || wire == "none") return "无";
            switch (wire)
            {
                case "valheim_world_hook": return "世界钩子";
                case "spawn_obstacle": return "生成障碍";
                case "conjure_food": return "召唤食物";
                // C 波 · S6（C6/C7）：7 → 9
                case "foot_platform": return "脚下平台";
                case "air_jump": return "多段跳";
                // D 波 · S1：9 → 10（制作工坊：W16 天工锤的持续制作能力）
                case "craft_workshop": return "制作工坊";
                default: return wire;
            }
        }

        /// <summary>
        /// 「特殊机制」可选值中文清单（一行句：「世界钩子 / 生成障碍 / …」，供面板提示行与模板预览共用）。
        /// <para>真源 = <see cref="SkillV2Enums.SpecialHandlerNames"/>（6 个真实钩子）—— 增删钩子只改枚举一处，
        /// 本清单自动跟随，**禁在文案里另抄一份 wire 名单**（B5b 之后面板提示仍写「环绕齐射 / 位移跨越 /
        /// 死亡封印」就是抄名单抄出来的死文案）。`none`（= 无特殊机制）不在清单内，由调用方按语义措辞。</para>
        /// </summary>
        public static string SpecialHandlerChoices()
        {
            IReadOnlyList<string> names = SkillV2Enums.SpecialHandlerNames;
            var labels = new List<string>(names.Count);
            for (int i = 0; i < names.Count; i++) labels.Add(SpecialHandler(names[i]));
            return string.Join(" / ", labels);
        }

        // ============================================================================================
        // 嵌套/扩展字段的枚举 wire → 中文（04c 语义扩展 + 引导/环境/相位/payload 子字段；说人话全覆盖）
        // ============================================================================================

        public static string WeaponFilter(string wire)
        {
            switch (wire)
            {
                case "any": return "任意";
                case "bow_only": return "仅弓";
                case "melee_only": return "仅近战";
                default: return wire;
            }
        }

        /// <summary>
        /// `weapon_filter.skill_types` 单值 → 中文（描述补全批 A 新建的单源词表，**不是第二套 switch**：
        /// 词表本身仍是 <see cref="SkillWeaponFilterRules.SkillTypeNames"/> 的 10 词闭集，本函数只负责显示）。
        /// <para>为什么需要：全仓此前只有线名表（swords/knives/…）与 `unarmed=徒手/爪击` 这类注释，
        /// **没有任何中文标签函数**；描述层若直接吐线名，玩家会看到「只在 unarmed 命中时触发」。
        /// 内置库实用在两值：`unarmed`（72 行）、`pickaxes`（2 行，W15_A01a/b）。</para>
        /// <para>词表外/空串原样回退（不崩不吞信息；调用方负责空串不出句）。</para>
        /// </summary>
        public static string WeaponSkillType(string wire)
        {
            if (wire == null) return "";
            switch (wire.Trim().ToLowerInvariant())
            {
                case "swords": return "剑";
                case "knives": return "匕首";
                case "clubs": return "钝器";
                case "polearms": return "长杆";
                case "spears": return "长矛";
                case "axes": return "斧";
                case "pickaxes": return "镐类武器";
                case "bows": return "弓";
                case "crossbows": return "弩";
                case "unarmed": return "徒手或爪击";
                default: return wire.Trim();
            }
        }

        /// <summary>
        /// `weapon_filter.skill_types` 逗号串 → 中文（逐词走 <see cref="WeaponSkillType"/>，禁在本函数重写词表）；
        /// 空串/全空 ⇒ 返回空串（= 不按种类过滤，调用方不出句）。
        /// </summary>
        public static string WeaponSkillTypes(string wire)
        {
            if (string.IsNullOrEmpty(wire)) return "";
            string[] parts = wire.Split(',');
            var labels = new List<string>(parts.Length);
            for (int i = 0; i < parts.Length; i++)
            {
                string w = parts[i].Trim();
                if (w.Length == 0) continue;
                labels.Add(WeaponSkillType(w));
            }
            return labels.Count == 0 ? "" : string.Join("、", labels);
        }

        public static string CurveKind(string wire)
        {
            switch (wire)
            {
                case "linear": return "线性";
                case "exponential": return "指数";
                case "step": return "阶梯";
                default: return wire;
            }
        }



        public static string WindowType(string wire)
        {
            switch (wire)
            {
                case "time": return "时间";
                case "count": return "次数";
                case "either": return "先到期";
                default: return wire;
            }
        }

        /// <summary>
        /// G21 处决触发维度（词表 = SkillFinisherRules.TriggerNames）。
        /// 措辞有意区分同类概念：G18 改造槽的 <c>low_hp</c> 是**施法者侧**固定 30%，
        /// 本键的 <c>low_hp</c> 是**目标侧**可配阈值（设计 §1.3），故下拉显「残血」而非「低生命」；
        /// <c>staggered</c> 显「硬直」（上下文已由行标签「触发条件」说明是目标态）。
        /// </summary>
        public static string FinisherTrigger(string wire)
        {
            switch (wire)
            {
                case "staggered": return "硬直";
                case "low_hp": return "残血";
                case "either": return "任一";
                default: return wire;
            }
        }

        public static string RepeatMode(string wire)
        {
            switch (wire)
            {
                case "refresh": return "刷新";
                case "extend": return "延长";
                case "ignore": return "忽略";
                default: return wire;
            }
        }



        public static string ConditionKind(string wire)
        {
            switch (wire)
            {
                case "status_effect": return "状态效果";
                case "hp_threshold": return "生命阈值";
                case "stance": return "姿态";
                case "environment": return "环境";
                // P2 波 · P2-5：判「命中目标身上有没有指定减益」（只在效果块上生效）
                case "target_debuff": return "目标减益";
                default: return wire;
            }
        }






        /// <summary>打断源 → 中文（词表单源 SkillChannelMatrixRules.TryParseInterruptSource 的六格）。</summary>
        public static string InterruptSource(string wire)
        {
            switch (wire)
            {
                case "hit": return "受击";
                case "stagger": return "削韧";
                case "move": return "移动";
                case "cast_other": return "放其他技能";
                case "death": return "死亡";
                case "zone_change": return "切区";
                default: return wire;
            }
        }

        public static string ChannelMovePolicy(string wire)
        {
            switch (wire)
            {
                case "locked": return "锁定";
                case "slow": return "减速";
                case "free": return "自由";
                default: return wire;
            }
        }

        /// <summary>转向策略 → 中文（词表单源 SkillChannelMatrixRules.ParseTurnPolicy）。</summary>
        public static string ChannelTurnPolicy(string wire)
        {
            switch ((wire ?? "").Trim().ToLowerInvariant())
            {
                case "none": return "不干预";
                case "slow": return "转身变慢";
                case "free": return "自由转向";
                default: return wire;
            }
        }

        public static string ChannelReleaseMode(string wire)
        {
            switch (wire)
            {
                case "on_complete": return "撑满才释放";
                case "on_release": return "松手即释放（默认）";
                case "either": return "松手或到期";
                default: return wire;
            }
        }

        public static string PhaseHookPhase(string wire)
        {
            switch (wire)
            {
                case "cast": return "施放";
                case "channel": return "引导";
                case "release": return "释放";
                case "flight": return "飞行";
                case "impact": return "命中";
                case "zone": return "区域";
                default: return wire;
            }
        }

        /// <summary>Select 显示值中文化：按字段路由到对应枚举词表；未知字段原样回退
        /// （icon/sound 资源名不翻译；wuhun_id 已转中文名，见 <see cref="Wuhun"/>）。
        /// </summary>
        public static string EnumValue(string field, string wire)
        {
            if (wire == null) return "";
            switch (field)
            {
                case "wuhun_id": return Wuhun(wire); // N19：武魂下拉显中文名（剑/锤/…），wire 值不变
                case "targeting": return Targeting(wire);
                case "delivery": return Delivery(wire);
                // 积分片 b：加成项 6 选 1（标签单源 SkillBoostRules.Label）
                case "boost_kind":
                    {
                        SkillBoostKind kind;
                        return SkillBoostRules.TryParse(wire, out kind) ? SkillBoostRules.Label(kind) : wire;
                    }
                // 演出预设 24 名中文化（2026-12-21 基础卡文案批）：wire 本身不动，只翻显示名
                case "vfx_preset": return VfxPreset(wire);
                case "special_handler": return SpecialHandler(wire);
                case "type":
                    if (wire == "active") return "主动";
                    if (wire == "passive") return "被动";
                    return DamageType(wire); // 兜底：伤害类型值（payload type=slash 等）→ 中文
                case "acquire_mode":
                    switch (wire)
                    {
                        case "random": return "随机";
                        case "fixed": return "必定";
                        case "manual": return "手动";
                        default: return wire;
                    }
                case "mode":
                    switch (wire)
                    {
                        case "permanent": return "常驻";
                        case "conditional": return "条件";
                        case "event": return "事件";
                        case "aura": return "光环";
                        case "true_body_link": return "真身链接";
                        default: return wire;
                    }
                case "trigger":
                    switch (wire)
                    {
                        // P2（规格 §7 C3）：本表是 trigger 的**唯一中文词表**——工坊 meta 下拉
                        // （ForgeFieldMetaTable.PassiveTriggerOptions）与顶层/专家档 trigger Select（Panel
                        // 的 EnumValue 漏斗）都消费这里，禁再内联第三套词。
                        // 用词取工坊现役 UI 措辞（「常驻/血量低于阈值/脱战时/真身激活时」等）；事件型五值
                        // （on_hit/on_hit_taken/on_kill/on_block/on_dodge）是触发后 4/5 秒时效包，统一用「xx后」。
                        case "none": return "常驻";
                        case "hp_below": return "血量低于阈值";
                        case "backstab": return "背刺时";
                        case "on_hit": return "命中后";
                        case "on_hit_taken": return "受伤后";
                        case "on_kill": return "击杀后";
                        case "on_block": return "格挡后";
                        case "on_dodge": return "翻滚后";
                        case "out_of_combat": return "脱战时";
                        case "ally_aura": return "友军光环";
                        case "true_body_active": return "真身激活时";
                        default: return wire;
                    }
                case "weapon_filter":
                case "weapon_filter.filter": return WeaponFilter(wire);
                case "weapon_filter.hands":
                    switch (wire)
                    {
                        case "any": return "不限";
                        case "one": return "单手";
                        case "two": return "双手";
                        default: return wire;
                    }
                case "school": return wire; // school 取值已是中文（六系流派）
                // 流派标签（被动入池波 S1）：与骨包档案卡共用 RingArchiveAndBoneTabRules.ScopeLabel
                // （L.T 的 scope_*/elem_*/eff_* 一套词），禁在编辑器侧另写一份中文表
                case "scope_tag": return SkillTableRules.ScopeLabel(wire);
                // 被动触发几率（2026-12-23 尘拍板）：0~1 浮点串 → 五档显示（100%/75%/50%/25%/10%）。
                // 选项表单源 = PassiveChanceTiers（与控件 Options / 面板高亮同一份）；老数据非档位值（如 0.3）取最近档显示。
                case "chance": return PassiveChanceTiers.LabelOfText(wire);
                // —— 嵌套 Select（04c 语义扩展 + 引导/环境/相位子字段） ——
                case "empower.window_type": return WindowType(wire);
                case "empower.repeat": return RepeatMode(wire);
                // melee-qi：挥砍窗口的闭集键（delivery_params 域）——值与 empower 块**同一套词表**，
                // 只换字段路径不换人话（window_time / window_count 是数值键，不走本函数）
                case "delivery_params.window_type": return WindowType(wire);
                case "delivery_params.repeat": return RepeatMode(wire);
                case "gate.conditions[].kind": return ConditionKind(wire);
                case "finisher_window.trigger": return FinisherTrigger(wire);
                case "toggle.drain_resource": return Resource(wire);
                case "channel.move_policy": return ChannelMovePolicy(wire);
                case "channel.turn_policy": return ChannelTurnPolicy(wire);
                case "channel.release_mode": return ChannelReleaseMode(wire);
                case "phase_hooks[].phase": return PhaseHookPhase(wire);
                default: return NestedKind(field, wire);
            }
        }

        /// <summary>
        /// 特效预设 24 名 → 中文显示名（2026-12-21 基础卡文案批，尘拍板：下拉不再露英文 wire）。
        /// <para>wire 真源 = <see cref="PresentationResourceCatalog.VfxPresetNames"/>（本表只做显示翻译，
        /// 不改 wire、不改顺序）；未知 wire 原样回退（不吞信息）。</para>
        /// </summary>
        private static string VfxPreset(string wire)
        {
            switch (wire)
            {
                case "seal": return "法阵";
                case "beam": return "光束";
                case "wall": return "屏障";
                case "cone": return "扇形冲击";
                case "nova": return "新星";
                case "burst": return "爆裂";
                case "zone": return "区域";
                case "trap": return "陷阱";
                case "slash": return "斩击";
                case "orbit": return "环绕";
                case "summon_phantom": return "召唤幻影";
                case "food": return "料理";
                case "shield": return "护盾";
                case "line": return "直线";
                case "pierce": return "穿刺";
                case "blunt": return "钝击";
                case "dash": return "冲刺";
                case "chain": return "连锁";
                case "heal": return "治疗";
                case "rain": return "雨落";
                case "meteor": return "陨石";
                case "bolt": return "雷击";
                case "arrow_rain": return "箭雨";
                case "support": return "辅助";
                default: return wire;
            }
        }

        /// <summary>
        /// 嵌套 .kind 后缀路由（曲线 / 条件 / 效果块三族，多前缀复用，避免对 payloads[]/attack_payload/fallback 三处 Shotgun）。
        /// 未知后缀一律原样回退（不吞信息）。
        /// </summary>
        private static string NestedKind(string field, string wire)
        {
            if (field == null) return wire;
            // 曲线 kind：scale_by_channel / drain / range / duration / cooldown / stacks
            if (field.EndsWith(".scale_by_channel.kind", StringComparison.Ordinal)
                || field.EndsWith(".drain.kind", StringComparison.Ordinal)
                || field.EndsWith(".range.kind", StringComparison.Ordinal)
                || field.EndsWith(".duration.kind", StringComparison.Ordinal)
                || field.EndsWith(".cooldown.kind", StringComparison.Ordinal)
                || field.EndsWith(".stacks.kind", StringComparison.Ordinal))
                return CurveKind(wire);
            // 条件 kind：gate.conditions[].kind / *.condition.kind
            if (field.EndsWith(".condition.kind", StringComparison.Ordinal)
                || field.EndsWith("conditions[].kind", StringComparison.Ordinal))
                return ConditionKind(wire);
            // 效果块 kind：payloads[].kind / attack_payload.kind / fallback.kind / off_payloads.kind
            if (field.EndsWith("payloads[].kind", StringComparison.Ordinal)
                || field.EndsWith("attack_payload.kind", StringComparison.Ordinal)
                || field.EndsWith("fallback.kind", StringComparison.Ordinal)
                || field.EndsWith("off_payloads.kind", StringComparison.Ordinal))
                return PayloadKind(wire);
            return wire;
        }
    }
}
