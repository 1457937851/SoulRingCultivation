namespace DouluoDalu
{
    /// <summary>
    /// 自绘图标键有序清单的**唯一真源**（M4 工单 09 收口 + 食物图标 5 键扩展 + 魂环 1 键扩展
    /// + 2026-12-16 HUD buff 图标 57 键扩展）。
    /// 键值对应 `Data/Icons/&lt;key&gt;.png` 透明 PNG，共 71 键 = 物品图标 14 键 + HUD 状态格白剪影图标 57 键
    /// （46 属性 + 6 SE + 5 机制；8 对同义属性共用 1 张图，见 `.scratch/buff-icon-sample/spec-buff-icons-2026-12-16.md` §3）。
    /// 图标不进联机指纹（HandshakeValidator 丢弃非 `.csv` 键），朋友端缺图时运行时回退程序化图不影响握手。
    /// **顺序敏感**：`dev/build.ps1` / `dev/check.ps1` / GateTool `check-table-whitelist` 与端内回归断言均按此顺序核对，
    /// 严禁重排（重排会与 `IconKeyRules` 的 slot/瓶映射、测试用例与门禁互审漂移）。
    /// </summary>
    public static class IconCatalog
    {
        public static readonly string[] IconKeys =
        {
            // ---- 物品图标 14 键（顺序不变）----
            "bone_head", "bone_torso", "bone_left_hand", "bone_right_hand",
            "bone_left_foot", "bone_right_foot", "bottle_once", "bottle_reusable",
            "ring", "food_meal_blood_sausage", "food_meal_stamina_pastry", "food_meal_spirit_stew",
            "food_elixir_burst_elixir", "food_elixir_fury_drink",

            // ---- HUD 状态格白剪影 57 键（spec §3：46 属性 + 6 SE + 5 机制；只追加不重排）----
            "buff_damage", "buff_crit_chance", "buff_crit_damage",
            "buff_attack_speed", "buff_move_speed", "buff_armor",
            "buff_phys_res", "buff_elem_res", "buff_all_res",
            "buff_block_value", "buff_lifesteal", "buff_spirit_max",
            "buff_cooldown", "buff_next_attack", "buff_parry",
            "buff_counter", "buff_shield_hp", "buff_build_cost",
            "buff_max_hp", "buff_hp_regen", "buff_spirit_regen",
            "buff_fire_res", "buff_frost_res", "buff_lightning_res",
            "buff_poison_res", "buff_stamina_max", "buff_stamina_regen",
            "buff_stamina_cost", "buff_carry_weight", "buff_swim_speed",
            "buff_stagger", "buff_knockback", "buff_affinity_gain",
            "buff_block_reduce", "buff_fall_reduce", "buff_death_ward",
            "buff_spirit_cost", "buff_damage_taken", "buff_reflect",
            "buff_knockback_immune", "buff_life_shield", "buff_attack_interval",
            "buff_block_stun", "buff_hit_immune", "buff_ore_weight",
            "buff_damage_convert",

            // ---- SE 6 键 ----
            "se_self_speed", "se_slow", "se_sword_field",
            "se_debuff", "se_food", "se_food_elixir",

            // ---- 机制 5 键 ----
            "mech_stun", "mech_reveal", "mech_overheat",
            "mech_movelock", "mech_dehydrate",
        };
    }
}
