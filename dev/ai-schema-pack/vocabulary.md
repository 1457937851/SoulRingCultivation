# 魂环修炼自定义技能定义（SkillDefV3）参数词汇表

> 本文件由 `src/Core/SkillSchemaExporter.cs` 从 04 单元数据真源现取生成，勿手改；
> 同步锁见 tests/SkillSchemaExporterTests.cs（产物与导出器逐字节一致）。
> 关联文件：schema.json（JSON Schema）、examples.json（模板示例）、README.md（使用说明）。

## 1. 字段词汇表（G13：每字段 type/default/range/control_kind）

JSON 路径用 `.` 分隔嵌套、`[]` 标注数组元素；类型列与 schema.json 的 type 同口径。

| JSON 路径 | 类型 | 缺省 | 值域 | 控件 | 说明 |
|---|---|---|---|---|---|
| `skill_id` | string | （空串） | 非基线形态（dd_custom_ 前缀）防撞 | text | 技能标识 |
| `wuhun_id` | string | （空串） | 武魂下拉 | select | 武魂 |
| `shared_for` | array |  | 共享：引用的武魂 id 列表（英文逗号分隔） | text | 共享给哪些武魂 |
| `type` | string | active | active, passive | select | 类型 |
| `school` | string | （空串） | 强攻, 敏攻, 控制, 防御, 辅助, 治疗 | select | 流派 |
| `name` | string | （空串） | HUD 截 4 字提示 | text | 名称 |
| `display_desc` | string | （空串） | 自动描述可覆盖 | text | 技能说明 |
| `desc_auto` | boolean | true |  | toggle | 自动描述 |
| `icon` | string | （空串） | 图标下拉 | select | 图标 |
| `acquire_mode` | string | random | random, fixed, manual | select | 怎么获得 |
| `min_ring` | integer | 1 | 1..9 | slider | 指定第几环进随机池 |
| `fixed_ring` | integer | 0 | 0..9（0=非必定哨兵，≠7） | slider | 指定第几环必得 |
| `min_year` | string | 十年 | 十年(不限)/百年/千年/万年/十万年/百万年 | select | 必得位魂环下限 |
| `weight` | number | 1 | >=0 | number | 抽中概率 |
| `variant_group` | string | （空串） | 同组变体只授一个（空=不分组） | text | 互斥组名 |
| `random_variant` | boolean | false | 每次施放从同组随机取元素 | toggle | 随机元素 |
| `boost_kind` | string | none | 额外强化项 6 选 1（缺省 none = 不写键、零耗分） | select | 额外强化项 |
| `boost_points` | number | 0 | 投入积分数（积分点；只能由超限额外积分支付，R2 乙） | number | 投入积分数 |
| `over_absorb_year` | integer | 0 | 超限年份（0 = 没填 = 按这一档上限；区别于 min_year 必得位魂环下限/year_scale 年份曲线/fixed_ring） | number | 超限年份 |
| `targeting` | string | self | self, allies_radius, enemy_front_single, enemy_cone, enemy_circle_self, enemy_circle_point, enemy_line, world_terrain, none | select | 目标 |
| `target_params` | object | {} | 参数面板 | group | 目标参数 |
| `delivery` | string | instant | instant, projectile, chain_jump, dash_move, persistent_zone, channel_hold, reactive_window, empower, none | select | 投送 |
| `delivery_params` | object | {} | 参数面板 | group | 投送参数 |
| `delivery_params.window_type` | string | either | time, count, either | select | 窗口约束 |
| `delivery_params.window_time` | number | 0 | 0..60 秒（0=不限） | number | 窗口时间 |
| `delivery_params.window_count` | integer | 0 | 0..999 次（0=不限） | number | 窗口次数 |
| `delivery_params.repeat` | string | refresh | refresh, extend, ignore | select | 重复施放 |
| `payloads` | array | [] | 效果块零件 | group | 效果块 |
| `special_handler` | string | （空串） | valheim_world_hook, spawn_obstacle, conjure_food, foot_platform, air_jump, craft_workshop | select | 特殊机制 |
| `phase_hooks` | array | [] | cast\|channel\|release\|flight\|impact\|zone | group | 相位挂载 |
| `cost_spirit` | number | 10 | >=0 | number | 魂力消耗 |
| `cost_stamina` | number | 0 | >=0 | number | 体力消耗 |
| `cost_hp` | number | 0 | >=0 | number | 每次扣血 |
| `cost_item` | object | {} | prefab+count | group | 消耗物品 |
| `cd` | number | 5 | >=0 | number | 冷却 |
| `cooldown_group` | string | （空串） | 冷却组 | text | 共冷却组名 |
| `charges` | integer | 1 | >=1 | number | 可连放几次 |
| `gcd` | boolean | false | 候选默认关 | toggle | 公共冷却 |
| `channel` | object | {} | 引导矩阵 | group | 引导矩阵 |
| `anim_spec` | string | （空串） | 动作编排 | text | 施放动作 |
| `sound_key` | string | （空串） | 音效下拉 | select | 音效 |
| `volume` | number | 1 | >=0 | slider | 音量 |
| `pitch` | number | 1 | >=0 | slider | 音调高低 |
| `vfx_preset` | string | （空串） | VFX 预设下拉 | select | 特效预设 |
| `vfx_color` | string | （空串） | #RRGGBB | color | 特效颜色 |
| `vfx_scale` | number | 1 | >=0 | slider | 特效大小 |
| `enabled` | boolean | true |  | toggle | 启用 |
| `author` | string | （空串） | 作者 | text | 作者 |
| `owner_id` | string | （空串） | 设计者角色 ID（空=老定义全服共享；新保存由服务器写入） | text | 设计者 |
| `def_version` | integer | 1 | >=1（2=含被动效果容器） | number | 定义版本 |
| `clamp_profile` | string | （空串） | 钳制档下拉 | select | 钳制档 |
| `mode` | string | permanent | permanent, conditional, event, aura, true_body_link | select | 被动模式 |
| `trigger` | string | none | none, hp_below, backstab, on_hit, on_hit_taken, on_kill, on_block, on_dodge, out_of_combat, ally_aura, true_body_active | select | 触发条件 |
| `chance` | number | 1 | 100%/75%/50%/25%/10%（老数据取最近档显示） | select | 触发几率 |
| `icd` | number | 0 | >=0 | number | 触发间隔 |
| `passive_effects` | object | {} | 效果槽位=数值（CSV effects 列；负值合法、0 非法） | group | 被动效果 |
| `passive_condition` | object | {} | 触发/光环条件（CSV condition 列；不收 chance/icd） | group | 被动条件 |
| `scope_tag` | string | （空串） | all, slash, pierce, blunt, fire, frost, lightning, poison, aoe, control, shield, heal, projectile, channel, dash, ranged, two_handed, undead | select | 用途分类 |
| `slot` | integer | 0 | 槽位(≥0) | number | 预设魂环年限 |
| `template_ref` | string | （空串） | 模板引用 | text | 模板引用 |
| `spirit_drain_per_sec` | number | 0 | >=0 | number | 每秒魂力消耗 |
| `dmg_scale` | number | 1 | >=0 | number | 伤害倍率 |
| `weapon_filter` | string | any | 攻击触发源武器过滤 | select | 限定武器 |
| `empower` | object | {} | 赋能状态机 | group | 赋能状态机 |
| `true_body_variant` | object | {} | 真身态变体 | group | 真身态变体 |
| `control_dr` | object | {} | 控制递减（C32；默认关，关=旧行为；已实装） | group | 控制递减 |
| `finisher_window` | object | {} | 削韧处决窗口（G21；默认关，关=旧行为） | group | 削韧处决窗口 |
| `toggle` | object | {} | 开关技（G45；默认关，关=旧行为） | group | 开关技 |
| `weapon_filter.filter` | string | any | any, bow_only, melee_only | select | any, bow_only, melee_only |
| `weapon_filter.hands` | string | any | 单双手过滤（one=单手含火把/two=双手） | select | 单双手过滤 |
| `weapon_filter.skill_types` | string | （空串） | 武器技能种类（10 词闭集逗号串（unarmed=徒手/爪击）：swords/knives/clubs/polearms/spears/axes/pickaxes/bows/crossbows/unarmed） | text | 武器种类 |
| `empower.window_type` | string | either | time, count, either | select | time, count, either |
| `empower.window_time` | number | 0 | >=0 | number | >=0 |
| `empower.window_count` | integer | 0 | >=0 | number | >=0 |
| `empower.repeat` | string | refresh | refresh, extend, ignore | select | refresh, extend, ignore |
| `empower.hit_radius` | number | 0 | 0..8 | number | 载荷命中半径 |
| `empower.bounce_count` | integer | 0 | 0..8 | number | 弹射目标数 |
| `empower.bounce_radius` | number | 0 | 0..20 | number | 弹射链跳范围 |
| `empower.terrain_mult` | number | 1 | 1..3 | number | 地形特攻倍率 |
| `empower.homing` | number | 0 | 0..720 | number | 弹道追踪速率 |
| `true_body_variant.enabled` | boolean | false |  | toggle |  |
| `true_body_variant.payloads` | array | [] | 真身态效果覆盖 | group | 真身态效果覆盖 |
| `true_body_variant.delivery_params` | object | {} | 参数面板 | group | 参数面板 |
| `true_body_variant.target_params` | object | {} | 参数面板 | group | 参数面板 |
| `true_body_variant.vfx_preset` | string | （空串） | VFX 预设下拉 | select | VFX 预设下拉 |
| `control_dr.enabled` | boolean | false | 默认关（开=真递减/真免控） | toggle | 启用 |
| `control_dr.ratio` | number | 0 | 半额档递减比 0..1（n=immune_at−1 那一档 ×1−ratio） | number | 递减比 |
| `control_dr.window` | number | 0 | 秒（0=不重置） | number | 重置窗口 |
| `control_dr.immune_at` | integer | 0 | 第N次免控（0=永不） | number | 免控次数 |
| `finisher_window.enabled` | boolean | false | 开关（false=旧行为） | toggle | 启用 |
| `finisher_window.trigger` | string | staggered | 硬直/残血/任一 | select | 触发条件 |
| `finisher_window.hp_threshold` | number | 0.3 | 残血阈值比例 0..1（严格小于） | number | 残血阈值 |
| `finisher_window.multiplier` | number | 1 | 处决倍率（1=中性） | number | 处决倍率 |
| `finisher_window.cost` | number | 0 | 预算代价（只计预算，不进魂力） | number | 预算代价 |
| `finisher_window.execute` | boolean | false | 低于阈值即死（Boss/精英/玩家免疫） | toggle | 低于阈值即死 |
| `toggle.enabled` | boolean | false | 开关（false=旧行为） | toggle | 启用 |
| `toggle.drain_per_sec` | number | 0 | 持续消耗（点/秒；0=无） | number | 持续消耗 |
| `toggle.drain_resource` | string | spirit | 持续消耗的资源维 | select | 消耗资源 |
| `toggle.max_duration` | number | 0 | 最长维持秒数（0=不限） | number | 最长维持 |
| `toggle.min_on` | number | 0 | 最短维持秒数（0=旧行为：0.4s 可关、1s 才退 CD） | number | 最短维持 |
| `toggle.off_cd_ratio` | number | 0 | 关闭退剩余 CD 的比例 0..1（0=不退）（已废弃：开关技冷却已改为结束时才进，此值运行期不再生效） | number | 关闭退CD比例（已废弃） |
| `toggle.off_payloads` | array | [] | 关闭时效果 | group | 关闭时效果 |
| `cost_item.prefab` | string | （空串） | prefab 下拉 | select | prefab 下拉 |
| `cost_item.count` | integer | 0 | >=0 | number | >=0 |
| `channel.duration` | number | 0 | >=0 | number | >=0 |
| `channel.min` | number | 0 | >=0 | number | >=0 |
| `channel.move_policy` | string | locked | locked, slow, free | select | locked, slow, free |
| `channel.move_slow_mult` | number | 0 | 0..1（0=未设置） | slider | 0..1（0=未设置） |
| `channel.turn_policy` | string | none | 转向策略 | select | 转向策略 |
| `channel.release_mode` | string | on_release | 松手结算/撑满才释放 | select | 松手结算/撑满才释放 |
| `channel.release_on_interrupt` | boolean | false |  | toggle |  |
| `channel.drain.kind` | string | linear | linear, exponential, step | select | linear, exponential, step |
| `channel.drain.rate` | number | 0 | >=0 | number | >=0 |
| `channel.drain.cap` | number | 0 | 封顶值（0=不限） | number | 封顶值（0=不限） |
| `phase_hooks[].phase` | string | cast | cast, channel, release, flight, impact, zone | select | cast, channel, release, flight, impact, zone |
| `phase_hooks[].delay` | number | 0 | >=0 | number | >=0 |
| `phase_hooks[].tick_interval` | number | 0 | >=0 | number | >=0 |
| `payloads[].kind` | string | damage | damage, dot, heal_resource, apply_buff, apply_debuff, cleanse, break_terrain, set_cooldown_or_flag, ally_damage_share, summon, teleport_targets, launch_projectile, damage_redirect, foot_platform, air_jump | select | damage, dot, heal_resource, apply_buff, apply_debuff, cleanse, break_terrain, set_cooldown_or_flag, ally_damage_share, summon, teleport_targets, launch_projectile, damage_redirect, foot_platform, air_jump |
| `payloads[].params` | object | {} | 参数面板 | group | 参数面板 |
| `payloads[].scale_by_channel.kind` | string | linear | linear, exponential, step | select | linear, exponential, step |
| `payloads[].scale_by_channel.rate` | number | 0 | >=0 | number | >=0 |
| `payloads[].scale_by_channel.cap` | number | 0 | 封顶值（0=不限） | number | 封顶值（0=不限） |
| `payloads[].nested.skill_id` | string | （空串） |  | text |  |
| `payloads[].nested.max_depth` | integer | 2 | ≤2 | slider | ≤2 |
| `payloads[].nested.disallow_cycles` | boolean | true |  | toggle |  |
| `payloads[].nested.perf_budget` | number | 0 | >=0 | number | >=0 |
| `payloads[].condition.kind` | string | status_effect | status_effect, hp_threshold, stance, environment, target_debuff | select | status_effect, hp_threshold, stance, environment, target_debuff |
| `payloads[].condition.negate` | boolean | false |  | toggle |  |
| `payloads[].condition.params` | object | {} | 条件参数 | group | 条件参数 |
| `empower.attack_payload.kind` | string | damage | damage, dot, heal_resource, apply_buff, apply_debuff, cleanse, break_terrain, set_cooldown_or_flag, ally_damage_share, summon, teleport_targets, launch_projectile, damage_redirect, foot_platform, air_jump | select | damage, dot, heal_resource, apply_buff, apply_debuff, cleanse, break_terrain, set_cooldown_or_flag, ally_damage_share, summon, teleport_targets, launch_projectile, damage_redirect, foot_platform, air_jump |
| `empower.attack_payload.params` | object | {} | 参数面板 | group | 参数面板 |
| `empower.attack_payload.scale_by_channel.kind` | string | linear | linear, exponential, step | select | linear, exponential, step |
| `empower.attack_payload.scale_by_channel.rate` | number | 0 | >=0 | number | >=0 |
| `empower.attack_payload.scale_by_channel.cap` | number | 0 | 封顶值（0=不限） | number | 封顶值（0=不限） |
| `empower.attack_payload.nested.skill_id` | string | （空串） |  | text |  |
| `empower.attack_payload.nested.max_depth` | integer | 2 | ≤2 | slider | ≤2 |
| `empower.attack_payload.nested.disallow_cycles` | boolean | true |  | toggle |  |
| `empower.attack_payload.nested.perf_budget` | number | 0 | >=0 | number | >=0 |
| `empower.attack_payload.condition.kind` | string | status_effect | status_effect, hp_threshold, stance, environment, target_debuff | select | status_effect, hp_threshold, stance, environment, target_debuff |
| `empower.attack_payload.condition.negate` | boolean | false |  | toggle |  |
| `empower.attack_payload.condition.params` | object | {} | 条件参数 | group | 条件参数 |
| `toggle.off_payloads.kind` | string | damage | damage, dot, heal_resource, apply_buff, apply_debuff, cleanse, break_terrain, set_cooldown_or_flag, ally_damage_share, summon, teleport_targets, launch_projectile, damage_redirect, foot_platform, air_jump | select | damage, dot, heal_resource, apply_buff, apply_debuff, cleanse, break_terrain, set_cooldown_or_flag, ally_damage_share, summon, teleport_targets, launch_projectile, damage_redirect, foot_platform, air_jump |
| `toggle.off_payloads.params` | object | {} | 参数面板 | group | 参数面板 |
| `toggle.off_payloads.scale_by_channel.kind` | string | linear | linear, exponential, step | select | linear, exponential, step |
| `toggle.off_payloads.scale_by_channel.rate` | number | 0 | >=0 | number | >=0 |
| `toggle.off_payloads.scale_by_channel.cap` | number | 0 | 封顶值（0=不限） | number | 封顶值（0=不限） |
| `toggle.off_payloads.nested.skill_id` | string | （空串） |  | text |  |
| `toggle.off_payloads.nested.max_depth` | integer | 2 | ≤2 | slider | ≤2 |
| `toggle.off_payloads.nested.disallow_cycles` | boolean | true |  | toggle |  |
| `toggle.off_payloads.nested.perf_budget` | number | 0 | >=0 | number | >=0 |
| `toggle.off_payloads.condition.kind` | string | status_effect | status_effect, hp_threshold, stance, environment, target_debuff | select | status_effect, hp_threshold, stance, environment, target_debuff |
| `toggle.off_payloads.condition.negate` | boolean | false |  | toggle |  |
| `toggle.off_payloads.condition.params` | object | {} | 条件参数 | group | 条件参数 |

## 2. 枚举白名单（与 schema.json 的 x-enum-whitelists 同源同值）

### targeting（9 项）

`self` `allies_radius` `enemy_front_single` `enemy_cone` `enemy_circle_self` `enemy_circle_point` `enemy_line` `world_terrain` `none`

### delivery（9 项）

`instant` `projectile` `chain_jump` `dash_move` `persistent_zone` `channel_hold` `reactive_window` `empower` `none`

### payload_kind（15 项）

`damage` `dot` `heal_resource` `apply_buff` `apply_debuff` `cleanse` `break_terrain` `set_cooldown_or_flag` `ally_damage_share` `summon` `teleport_targets` `launch_projectile` `damage_redirect` `foot_platform` `air_jump`

### special_handler（6 项）

`valheim_world_hook` `spawn_obstacle` `conjure_food` `foot_platform` `air_jump` `craft_workshop`

### passive_mode（5 项）

`permanent` `conditional` `event` `aura` `true_body_link`

### passive_trigger（11 项）

`none` `hp_below` `backstab` `on_hit` `on_hit_taken` `on_kill` `on_block` `on_dodge` `out_of_combat` `ally_aura` `true_body_active`

### projectile_pattern（5 项）

`linear` `spread` `pierce` `splash` `crescent`

### damage_type（10 项）

`slash` `blunt` `pierce` `chop` `pickaxe` `spirit` `fire` `frost` `lightning` `poison`

### debuff_kind（8 项）

`slow` `attack_slow` `vuln` `stun` `taunt` `dot` `armor_break` `root`

### buff_stat（54 项）

`damage_pct` `crit_chance_pct` `crit_damage_pct` `attack_speed_pct` `move_speed_pct` `armor_pct` `armor_flat` `phys_res_pct` `elem_res_pct` `res_all_pct` `block_value` `lifesteal_pct` `spirit_max` `cooldown_pct` `next_attack_pct` `hp_max_pct` `build_cost_scale_pct` `parry` `counter_attack` `shield_hp` `hp_max_flat` `spirit_regen` `hp_regen` `fire_res_pct` `frost_res_pct` `lightning_res_pct` `poison_res_pct` `stamina_max` `stamina_regen` `stamina_cost_pct` `carry_weight` `swim_speed_pct` `stagger_pct` `knockback_pct` `affinity` `block_reduce_pct` `fall_dmg_reduce_pct` `death_ward` `hp_regen_pct` `spirit_regen_pct` `spirit_cost_pct` `damage_taken_pct` `reflect_pct` `knockback_immune` `damage_taken_flat` `life_shield_pct` `attack_interval_pct` `block_stun` `hit_immune` `ore_weight_pct` `damage_convert_pct` `damage_convert_type` `stamina_regen_flat` `attack_stamina_cost_pct`

### resource_kind（3 项）

`hp` `spirit` `stamina`

### cleanse_scope（5 项）

`all` `custom` `vanilla` `control` `dot`

### school（6 项）

`强攻` `敏攻` `控制` `防御` `辅助` `治疗`

### curve_kind（3 项）

`linear` `exponential` `step`

### window_type（3 项）

`time` `count` `either`

### repeat_mode（3 项）

`refresh` `extend` `ignore`

### weapon_filter（3 项）

`any` `bow_only` `melee_only`

### condition_kind（5 项）

`status_effect` `hp_threshold` `stance` `environment` `target_debuff`

### phase_hook_phase（6 项）

`cast` `channel` `release` `flight` `impact` `zone`

### projectile_prefab（45 项）

`` `staff_fireball_projectile` `staff_iceshard_projectile` `staff_frostorbs_projectile` `staff_lightning_projectile` `staff_greenroots_projectile` `staff_skeleton_projectile` `staff_clusterbombstaff_projectile` `staff_thunderblood_projectile` `staff_orbofahri_projectile` `bow_projectile` `bow_projectile_flint` `bow_projectile_bronze` `bow_projectile_iron` `bow_projectile_silver` `bow_projectile_obsidian` `bow_projectile_needle` `bow_projectile_frost` `bow_projectile_fire` `bow_projectile_poison` `bow_projectile_carapace` `bow_projectile_charred` `bow_projectile_bloodgold` `bombdynamite_projectile` `oozebomb_projectile` `bilebomb_projectile` `smokebomb_projectile` `lavabomb_projectile` `siegebomb_projectile` `flintspear_projectile` `bronzespear_projectile` `projectile_chitinharpoon` `projectile_wolffang` `arbalest_projectile_iron` `arbalest_projectile_carapace` `projectile_splitner` `imp_fireball_projectile` `greydwarf_throw_projectile` `troll_throw_projectile` `goblinspear_projectile` `hatchling_cold_projectile` `gjall_spit_projectile` `frysling_snowball_projectile` `dragon_ice_projectile` `projectile_meteor`

### weapon_prefab（79 项）

`` `sword_wood` `sword_bronze` `sword_iron` `sword_silver` `sword_blackmetal` `sword_mistwalker` `sword_niedhogg` `sword_gold` `axe_stone` `axe_wood` `axe_flint` `axe_bronze` `axe_iron` `axe_black_metal` `axe_jotun_bane` `axe_berzerkr` `axe_gold` `mace_wood` `mace_bronze` `mace_iron` `mace_silver` `mace_needle` `mace_eldner` `mace_gold` `spear_flint` `spear_wood` `spear_bronze` `spear_elderbark` `spear_wolf_fang` `spear_carapace` `spear_splitner` `spear_gold` `atgeir_wood` `atgeir_bronze` `atgeir_iron` `atgeir_blackmetal` `atgeir_himmin_afl` `atgeir_gold` `knife_wood` `knife_flint` `knife_copper` `knife_silver` `knife_black_metal` `knife_skoll_and_hati` `knife_chitin` `knife_gold` `bow` `bow_fine_wood` `bow_huntsman` `bow_draugr_fang` `bow_spine_snap` `bow_ashlands` `bow_gold` `crossbow_arbalest` `crossbow_ripper` `crossbow_gold` `staff_fireball` `staff_ice_shards` `staff_lightning` `staff_clusterbomb` `staff_frost_orbs` `staff_thunder_blood` `staff_spirit_caller` `th_sword_wood` `th_sword_krom` `th_sword_slayer` `th_sword_gold` `battleaxe_wood` `battleaxe` `battleaxe_crystal` `battleaxe_blackmetal` `battleaxe_skull_splittur` `battleaxe_gold` `sledge_wood` `sledge_stagbreaker` `sledge_iron` `sledge_demolisher` `sledge_gold`

### summon_unit（5 项）

`Blob` `Seeker` `Charred_Melee_Fader` `Charred_Archer_Fader` `Skeleton`

### finisher_trigger（3 项）

`staggered` `low_hp` `either`

> special_handler：空字符串或 `none` 均表示无钩子；白名单只列 6 个真实钩子。
> none 口径注记：targeting 白名单 9 项（比 04 spec 旧口径「瞄准 8」多一个 `none`）/ delivery 白名单 9 项（比旧口径「投送 9」多两项：`none` 哨兵 + 追加的 `swing_launch`）——`none` = 阶段缺失（targeting=none / delivery=none，卡片流不完整），04 lint 判红，AI 生成时勿选；`swing_launch`（挥砍释放）是正常形态，可正常使用。
> summon_unit 口径注记：本表列出 Unity 规范名；**写进 `summon:unit=` 必须用全小写**（blob/seeker/charred_melee_fader/charred_archer_fader/skeleton）——效果块参数值语法只收小写标识符，运行时由 `SkillSummonUnitCatalog.TryNormalize` 还原成规范名；留空/缺键 = 幻影。

## 3. 参数键词汇表（键名/中文/值域提示；真源 = SkillParamRules 各键白名单）

### target_params 键（目标形状/过滤/排序）

| 键 | 中文 | 值域提示 |
|---|---|---|
| `radius` | 半径 | 半径范围 |
| `angle` | 角度 | 角度(度) |
| `range` | 射程 | 射程(米) |
| `length` | 长度 | 长度(米) |
| `width` | 宽度 | 宽度(米) |
| `center` | 中心点 | 数值 |
| `sort_by` | 命中方式 | 数值 |
| `map_point` | 地图选点 | 数值 |
| `targeting_phase` | 选目标时机 | 数值 |
| `over_range` | 超距行为 | 数值 |
| `creature_filter` | 生物过滤 | 数值 |
| `line_of_sight` | 视线遇阻 | 数值 |
| `include_players` | 含玩家(PvP) | 数值 |

### delivery_params 键（投送形态参数）

| 键 | 中文 | 值域提示 |
|---|---|---|
| `count` | 数量 | 数值 |
| `interval` | 间隔 | 数值 |
| `duration` | 持续 | 持续(秒) |
| `speed` | 速度 | 数值 |
| `distance` | 距离 | 距离(米) |
| `radius` | 半径 | 半径范围 |
| `lock_move` | 锁定移动 | 数值 |
| `delay` | 延迟 | 数值 |
| `window` | 窗口 | 数值 |
| `charges` | 充能次数 | 数值 |
| `trigger_on_enter` | 进入触发 | 数值 |
| `tick_interval` | 每跳间隔 | 数值 |
| `pattern` | 弹道（已废弃） | 数值 |
| `splash_radius` | 溅射半径 | 数值 |
| `pierce` | 穿透 | 穿透目标(0/1) |
| `inverse_target_scale` | 目标反比缩放（已废弃） | 数值 |
| `follow_caster` | 跟随施法者 | 数值 |
| `drain_per_sec` | 每秒消耗 | 数值 |
| `mode` | 位移形态 | 数值 |
| `spawn_height` | 出生高度 | 数值 |
| `fall` | 下落模式 | 数值 |
| `gravity` | 重力 | 数值 |
| `homing` | 追踪 | 数值 |
| `bounce` | 弹射次数 | 数值 |
| `lifetime` | 存续时间 | 数值 |
| `hit_radius` | 命中半径 | 数值 |
| `weapon_scale` | 武器尺寸 | 数值 |
| `prefab` | 原版造型 | 数值 |
| `weapon_prefab` | 武器造型 | 数值 |
| `destination_mode` | 目的地模式 | 数值 |
| `distance_mode` | 距离语义 | 数值 |
| `block_stun` | 盾反眩晕 | 数值 |
| `reactive_window` | 受击触发 | 受击触发(0/1；1=受击时触发) |
| `hit_timing` | 触发时机 | 触发时机(on_damage, on_block) |
| `channel_hold` | 按住引导 | 按住引导(0/1；1=本投送是持续引导触发，载体可以是投射物) |
| `guide_orbit` | 引导环绕 | 引导环绕(0/1；1=引导期投射物绕身) |
| `orbit_facing` | 环绕朝向 | 环绕朝向(aim, up, down, outward) |
| `charge_release` | 蓄力齐放 | 蓄力齐放(0/1；1=引导期间只蓄不发，松手时一次齐放已蓄把数，上限 12 把) |
| `drain_spirit_pct` | 每秒扣魂力% | 数值 |
| `drain_hp_pct` | 每秒扣生命% | 数值 |
| `drain_stamina_pct` | 每秒扣体力% | 数值 |
| `toggle_origin` | 开关迁移标记（隐藏） | 数值 |

### payload 内联参数键（效果块 params）

| 键 | 中文 | 值域提示 |
|---|---|---|
| `scale` | 倍率 | 数值 |
| `ratio` | 占比 | 数值 |
| `amount` | 数值 | 数值 |
| `duration` | 持续 | 持续(秒) |
| `interval` | 间隔 | 数值 |
| `radius` | 半径 | 半径范围 |
| `stat` | 属性 | 数值 |
| `value` | 数值 | 数值 |
| `max_stacks` | 最大层数 | 数值 |
| `flag` | 标记 | 数值 |
| `cooldown` | 冷却 | 数值 |
| `resource` | 资源 | 数值 |
| `count` | 数量 | 数值 |
| `type` | 伤害类型 | 数值 |
| `stat2` | 副属性 | 数值 |
| `value2` | 副数值 | 数值 |
| `stagger` | 削韧 | 数值 |
| `knockback` | 击退 | 数值 |
| `mult` | 地形伤害倍率 | 数值 |
| `composition` | 伤害组成 | 数值 |
| `mask` | 类别掩码 | 数值 |
| `formation` | 排布形态 | 数值 |
| `refresh` | 护盾刷新 | 数值 |
| `zone_duration` | 领域存续（已废弃） | 数值 |
| `unit` | 召唤单位 | 召唤单位(软泥/追寻者/灰烬战士/灰烬弓手/骷髅；留空=幻影) |
| `mark` | 标记 | 数值 |
| `cd_scope` | 冷却作用范围 | 数值 |
| `cd_scope_value` | 冷却范围取值 | 数值 |
| `cd_op` | 冷却动作 | 数值 |
| `destination_mode` | 目的地模式 | 数值 |
| `mark_blast_flat` | 引爆固伤 | 数值 |
| `mark_blast_scale` | 引爆倍率 | 数值 |
| `base` | 属性源 | 属性源(power/armor/block_power/max_hp/cur_hp/spirit/speed) |
| `direction` | 方向 | 数值 |
| `min_distance` | 贴脸免判距离 | 数值 |
| `speed` | 速度 | 数值 |
| `distance` | 距离 | 距离(米) |
| `pierce` | 穿透 | 穿透目标(0/1) |
| `pattern` | 弹道（月牙/枪尖） | 数值 |
| `prefab` | 原版造型 | 数值 |
| `attack_charges` | 核销次数 | 数值 |
| `blink_distance` | 闪烁距离 | 闪烁距离(米，0.5~15) |
| `blink_pierce` | 闪烁穿怪 | 穿怪(0/1；缺省 1) |
| `flat` | 固定伤害（已废弃） | 数值 |
| `stagger_flat` | 削韧点数 | 数值 |
| `shield_max_cap` | 盾上限(生命%) | 数值 |
| `crowd_scale_pct` | 每敌增幅(%)（已废弃） | 数值 |
| `crowd_max_pct` | 增幅上限(%)（已废弃） | 数值 |
| `on_lethal_heal_pct` | 免死回血% | 回血%(0~100) |
| `on_lethal_cleanse` | 免死清负面 | 清负面(none, all, custom, vanilla) |
| `on_lethal_cd_s` | 免死冷却秒 | 冷却秒(0~600) |
| `redirect_mode` | 重定向方向 | 数值 |
| `self_take_pct` | 自身仍承受比例 | 数值 |
| `platform_mode` | 平台模式 | 数值 |
| `platform_thickness` | 板厚 | 数值 |
| `descend_speed` | 蹲降速度 | 数值 |
| `air_jump_count` | 空中跳次数 | 数值 |
| `air_jump_spirit` | 每次跳魂耗 | 数值 |
| `air_jump_up_speed` | 空中跳高度 | 数值 |

### condition 参数键（G39 条件 params）

| 键 | 中文 | 值域提示 |
|---|---|---|
| `hp_pct` | 生命比例 | 数值 |
| `chance` | 触发几率 | 数值 |
| `stack` | 层数 | 数值 |
| `duration` | 持续 | 持续(秒) |
| `radius` | 半径 | 半径范围 |
| `distance` | 距离 | 距离(米) |
| `tag` | 标签 | 数值 |
| `include_self` | 包含自身 | 数值 |
| `icd` | 触发间隔 | 数值 |

### 被动 effects 键（mode=permanent 等常驻效果槽位）

| 键 | 中文 | 值域提示 |
|---|---|---|
| `damage_pct` | 伤害加成 | 数值 |
| `attack_pct` | 攻击加成 | 数值 |
| `crit_chance_pct` | 暴击率 | 数值 |
| `crit_damage_pct` | 暴击伤害 | 数值 |
| `attack_speed_pct` | 攻击速度 | 数值 |
| `move_speed_pct` | 移动速度 | 数值 |
| `armor_pct` | 护甲加成 | 数值 |
| `armor_flat` | 护甲 | 数值 |
| `phys_res_pct` | 物理抗性 | 数值 |
| `elem_res_pct` | 元素抗性 | 数值 |
| `res_all_pct` | 全抗性 | 数值 |
| `block_value` | 格挡值 | 数值 |
| `block_reduce_pct` | 格挡减伤 | 数值 |
| `fire_res_pct` | 火焰抗性 | 数值 |
| `frost_res_pct` | 冰霜抗性 | 数值 |
| `lightning_res_pct` | 雷电抗性 | 数值 |
| `poison_res_pct` | 毒素抗性 | 数值 |
| `lifesteal_pct` | 吸血 | 数值 |
| `spirit_max` | 魂力上限 | 数值 |
| `spirit_regen` | 魂力回复 | 数值 |
| `hp_regen` | 生命回复 | 数值 |
| `hp_max_pct` | 生命上限 | 数值 |
| `hp_max_flat` | 生命上限 | 数值 |
| `cooldown_pct` | 冷却缩减 | 数值 |
| `next_attack_pct` | 下一次攻击 | 数值 |
| `shield_hp` | 护盾 | 数值 |
| `stamina_max` | 体力上限 | 数值 |
| `stamina_regen` | 体力回复 | 数值 |
| `stamina_cost_pct` | 体力消耗 | 数值 |
| `carry_weight` | 负重 | 数值 |
| `swim_speed_pct` | 游泳速度 | 数值 |
| `stagger_pct` | 削韧 | 数值 |
| `knockback_pct` | 击退 | 数值 |
| `affinity` | 亲和 | 数值 |
| `fall_dmg_reduce_pct` | 坠落减伤 | 数值 |
| `hit_slow_pct` | 命中减速 | 数值 |

### 被动 effects 逐键写侧帽与耗分费率（真源 = PassiveSlotKeys / PassiveEffectRates）

> 属性行数上限 3 行；实际帽 = 基础帽 × 键数系数（1 行 ×1 / 2 行 ×0.6 / 3 行 ×0.5）；越帽在解析层直接拒收（工坊新增行/改行同判据）。基础帽（2026-12-25 F2）：百分比类 100、定值类 = 内置最大值 × 10；耗分 = 三段累进计价（阈值 = 该属性内置最大）：≤内置最大按原价 R；超过到 2 倍内置最大按 2 倍单价；再往上按 4 倍单价（内置 504 条数值全在内置最大内 ⇒ 一律原价），再×触发折扣×触发几率×作用域折扣。耗分费率 α=1.00 校准，可在 cfg [治理-被动费率] 逐键覆盖。

| 键 | 中文 | 基础帽 | 耗分费率(分/单位) | 内置最大 | 备注 |
|---|---|---|---|---|---|
| `spirit_regen` | 魂力回复（每秒定值） | ±20 | 1.5 | 2 | 每秒定值魂力回复（§6 费率 1.5/点）；与主动侧 percent 分母口径不同源，数据缺陷另单 |
| `hp_regen` | 生命回复（每秒定值） | ±30 | 1.3333 | 3 | 每秒定值生命回复（费率 4/3 ≈ 1.3333） |
| `lifesteal_pct` | 吸血 +% | ±100 | 1.0833 | 6 | 吸血（费率 13/12 ≈ 1.0833；内置满值 6% ≈ 6.5 分） |
| `damage_pct` | 伤害 +% | ±100 | 1 | 10 | 伤害加成（费率 1.0；`attack_pct` 同槽继承本行，禁另立一行） |
| `hp_max_pct` | 生命上限 +% | ±100 | 1 | 6 | 生命上限 % |
| `res_all_pct` | 全抗 +% | ±100 | 1 | 5 | 全抗 |
| `crit_chance_pct` | 暴击几率 +% | ±100 | 0.9 | 10 | 暴击率 |
| `attack_speed_pct` | 攻击速度 +% | ±100 | 0.875 | 12 | 攻击速度（费率 7/8） |
| `stamina_regen` | 体力回复 | ±100 | 0.8333 | 0.6 | 体力回复**乘率百分比**（消费端 CombatPipeline.ComputeStaminaRegenMultiplier = max(0.1, base+pct/100)，手续费率 5/6；不动主动词表的 percent/80 口径） |
| `cooldown_pct` | 冷却缩减 | ±100 | 0.8333 | 6 | 冷却缩减（手续费率 5/6） |
| `stagger_pct` | 削韧 +% | ±100 | 0.75 | 6 | 削韧（scope 修饰槽之一） |
| `phys_res_pct` | 物理抗性 +% | ±100 | 0.7 | 10 | 物理抗性 |
| `move_speed_pct` | 移动速度 +% | ±100 | 0.5 | 7 | 移动速度 |
| `stamina_cost_pct` | 体力消耗 % | ±100 | 0.5 | 6 | 体力消耗 %（**负值才是收益**：计费值取 max(0,−value)，见 Cost 的符号语义） |
| `elem_res_pct` | 元素抗性 +% | ±100 | 0.5 | 6 | 元素抗性（泛） |
| `block_reduce_pct` | 格挡减伤 % | ±100 | 0.5 | 6 | 格挡减伤 % |
| `affinity` | 契合度获取 | ±100 | 0.375 | 8 | 契合度获取（费率 3/8） |
| `crit_damage_pct` | 暴击伤害 +% | ±100 | 0.35 | 10 | 暴击伤害 |
| `hit_slow_pct` | 命中减速（对敌槽） | ±100 | 0.35 | 10 | 对敌命中减速（唯一对敌槽；内置 2 行均 on_hit ⇒ 按事件权重计） |
| `fire_res_pct` | 火焰抗性 +% | ±100 | 0.32 | 10 | 火焰抗性 |
| `frost_res_pct` | 冰霜抗性 +% | ±100 | 0.32 | 10 | 冰霜抗性 |
| `poison_res_pct` | 毒素抗性 +% | ±100 | 0.3182 | 11 | 毒素抗性（费率 ≈0.3182） |
| `lightning_res_pct` | 闪电抗性 +% | ±100 | 0.3167 | 12 | 闪电抗性（费率 ≈0.3167） |
| `armor_pct` | 护甲 +% | ±100 | 0.3125 | 8 | 护甲 %（费率 5/16） |
| `next_attack_pct` | 下次攻击 +% | ±100 | 0.2778 | 18 | 下次攻击加成（费率 ≈0.2778） |
| `knockback_pct` | 击退 +% | ±100 | 0.25 | 8 | 击退（scope 修饰槽之一） |
| `swim_speed_pct` | 游泳速度 +% | ±100 | 0.0833 | 12 | 游泳速度 |
| `fall_dmg_reduce_pct` | 坠落减伤 +% | ±100 | 0.0667 | 15 | 坠落减伤 |
| `armor_flat` | 护甲 + | ±30 | 0.5 | 3 | 护甲定值 |
| `hp_max_flat` | 生命上限 + | ±150 | 0.2 | 15 | 生命上限定值 |
| `shield_hp` | 护盾值 | ±200 | 0.2 | 20 | 护盾值（盾独立上账，不入时效包） |
| `spirit_max` | 魂力上限 | ±150 | 0.1333 | 15 | 魂力上限（费率 ≈0.1333） |
| `stamina_max` | 体力上限 | ±200 | 0.1 | 20 | 体力上限 |
| `block_value` | 格挡值 | ±200 | 0.1 | 20 | 格挡值 |
| `carry_weight` | 负重 | ±300 | 0.0333 | 30 | 负重（费率 ≈0.0333） |

> 别名：`attack_pct` 不在上表（它与 `damage_pct` 同槽）——帽子/费率/键数系数全部继承 `damage_pct`，写它不等于免费。
| `attack_pct` | 攻击加成（伤害同义） | ±100 | 1 | 同 damage_pct | 同槽累加（与 damage_pct 共用一次递减） |


## 4. per-kind / per-shape 必需键（缺键 = lint 红；真源 = PayloadRequiredKeys / DeliveryRequiredKeys）

### payload kind = `dot`

| 键 | 落种值 | 说明 |
|---|---|---|
| `duration` | 5 | 填 duration=5（持续伤害的持续秒数，与 interval 配合定跳数；基线 45 处中 44 处为 4~5 秒） |

### payload kind = `heal_resource`

| 键 | 落种值 | 说明 |
|---|---|---|
| `resource` | hp | 填 resource=hp（可选：hp, spirit, stamina） |

### payload kind = `apply_buff`

| 键 | 落种值 | 说明 |
|---|---|---|
| `stat` | damage_pct | 填 stat=damage_pct（增益槽位，如 move_speed_pct / crit_chance_pct） |

### payload kind = `apply_debuff`

| 键 | 落种值 | 说明 |
|---|---|---|
| `stat` | slow | 填 stat=slow（减益类型，可选：slow, attack_slow, vuln, stun, taunt, dot, armor_break, root） |

### payload kind = `break_terrain`

| 键 | 落种值 | 说明 |
|---|---|---|
| `radius` | 6 | 填 radius=6（碎地球半径，米；基线现有 2/4/6/7/8，按需调） |

### payload kind = `set_cooldown_or_flag`

| 键 | 落种值 | 说明 |
|---|---|---|
| `flag` | set_cd | 填 flag=set_cd（改冷却，配合 cooldown=秒数）；或填你的世界钩子旗标名（如 w15_ore_bonus） |

### payload kind = `ally_damage_share`

| 键 | 落种值 | 说明 |
|---|---|---|
| `ratio` | 0.3 | 填 ratio=0.3（队友分担伤害比例，0~1 之间） |

### payload kind = `teleport_targets`

| 键 | 落种值 | 说明 |
|---|---|---|
| `destination_mode` | to_caster | 填 destination_mode=to_caster（把目标拉到自己身边）；四态可选：to_aim_point, to_origin, to_caster, to_marked_point（none 不收：没有目的地就没有传送） |

### payload kind = `damage_redirect`

| 键 | 落种值 | 说明 |
|---|---|---|
| `redirect_mode` | to_enemies | 填 redirect_mode=to_enemies（你受伤时把伤害分给周围的怪）或 to_buildings（转给附近的己方建筑）；其余四键 ratio / radius / count / self_take_pct 有缺省，不写也能跑 |

### delivery shape = `projectile`

| 键 | 落种值 | 说明 |
|---|---|---|
| `speed` | 25 | 填 speed=25（弹速，米/秒；基线现有 18/20/22/24） |

### delivery shape = `chain_jump`

| 键 | 落种值 | 说明 |
|---|---|---|
| `count` | 3 | 填 count=3（弹跳次数；基线现有 3/4/5） |

### delivery shape = `dash_move`

| 键 | 落种值 | 说明 |
|---|---|---|
| `distance` | 12 | 填 distance=12（位移距离，米；基线现有 5/6/7/8/10） |

### delivery shape = `persistent_zone`

| 键 | 落种值 | 说明 |
|---|---|---|
| `duration` | 6 | 填 duration=6（领域存续秒数；基线现有 5/6/8/15/20/30） |

### delivery shape = `channel_hold`

| 键 | 落种值 | 说明 |
|---|---|---|
| `duration` | 4 | 填 duration=4（引导最长秒数；基线示例为 6/15） |

### delivery shape = `reactive_window`

| 键 | 落种值 | 说明 |
|---|---|---|
| `window` | 1.5 | 填 window=1.5（反制窗口秒数；基线示例为 5） |


## 5. 积分计价规则（真源 = SkillForgeIntegralRules / SkillIntegralRates）

- 警告线：0（剩余积分 < 0 ⇒ 红：保存 / 投稿 / 分享码导入拦截；施放不拦；阈值概念已退役）
- 剩余积分 = 额度（基础分 + 正常年份积分 + 超限额外积分） + 产分 − 耗分；**可负**（负 = 余额不足：lint 红 budget_over，保存 / 投稿 / 分享码导入一律拦截；施放不拦）
- 额度 = 基础分 8 + 正常年份基数 6.5 × T(年)（T(年) = 怪物生命倍率 × 伤害倍率，MonsterScalingRules 单源、默认曲线 0.35 / 0.15）；超限年份 > 该档上限时：正常年份积分 = 正常年份基数 × T(该档上限)、超限额外积分 = 超限基数 20 × 档位权重（四档 13/21/31/55÷55，R = 超限年份 ÷ 该档上限，R≤1 ⇒ 0）；超限额外积分**专款专用**：只能用来买额外强化项 boost_points，不能买结构参数（R2 乙）
- 产分 = cd÷15 + cost_hp÷10 + cost_spirit÷20 + cost_stamina÷15 + 引导时长÷3 + 引导扣魂÷5×秒 + 扣血÷2×秒 + 扣体力÷3×秒 + 区域扣费百分比制（魂 2%/秒、血 0.5%/秒、体 1%/秒 各 +1/秒）；风险放大器（锁定×1.5 / 撑满×1.5 / 慢速×1.2）乘引导产分，区域扣费不乘；物品/冷却共享组不计价（免费）
- 耗分 = Σ效果块（11 块全参数：伤害当量池 D（瞬发 scale + DoT 每跳倍率×跳数×0.9 + 赋能载荷×触发×弹射 + 投射物 scale×shots）合并只过一次免费档 1 当量，之后每 1.0 当量 −4 分；附削韧/击退/处决线、增益逐属性÷分母、减益 slow÷40 vuln÷20 控制按秒、治疗 hp30/魂5/体20、净化、冲刺、分担、反伤、召唤、传送） + 目标几何（radius/length/width/angle/range 免费档+步进；range 缺写或 0 按不限距折算） + 投送层（投射物 ×0.8 强度系数 + 逐键参数费；区域/连锁逐键） + 触发层（窗口时长/命中半径/弹射半径/地形倍率/受击窗口与次数） + 根层 charges 额外层数×3（C7 移出免费）
- 文案真源 = 逐字段积分费率（工坊参数表 ScoreRule 列）由费率单源表 SkillIntegralRates 生成；引擎计价只读同一组常量，文案与计价不得脱节
- 导入时编辑器双闸预检（红拦黄不拦），保存即投稿时 14 治理闸 lint 红拒收

## 6. def_version

- 当前值：3（真源 SkillDefV3Migrator.CurrentDefVersion）
- 字段缺省：1（G13 元数据 def_version.default；只读，≥1）。新生成的定义请写当前值 3。
