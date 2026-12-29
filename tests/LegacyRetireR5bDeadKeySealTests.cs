using System;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// legacy 退役批·R5b「封板死键收口」锁：R5a 余 125 死键逐族裁决后，清 95（已删机制族 67
    /// passive_link/swing_launch/resource_convert/cast_queue/empty_cast + 逐条核零活消费 28 custom/sr/char/bone/
    /// lifetime/altar/hud/rings/skill/interrupt），登记保留 31（25 禁清活面/留口面 tbv/launch/empower/root/attack
    /// + 6 test-live finisher/toggle）。本锁钉死：清键不得复活（死文案后台），保留键不得被误清（新锁不误报活键）。
    /// <para>判据：src+tests+data+动态拼接四重 grep 零活消费铁证（_build-legacy-r5b/clear 清单）；
    /// L.T(key) 未知键原样返回 = 表里没有该键。归 StaticRuntimeState 串行域（L.UseEnglish 切换）。</para>
    /// </summary>
    [Collection("StaticRuntimeState")]
    public sealed class LegacyRetireR5bDeadKeySealTests
    {
        /// <summary>裁决清掉的 95 死键（机制已删/零活消费）；复活 = 有人又给死机制写文案。</summary>
        private static readonly string[] ClearedDeadKeys =
        {
            "altar_piece_name", "bone_footer_none", "hud_bone_special", "char_bone_button",
            "bone_year_suffix", "char_tab_overview", "rings_skill_active_compact", "char_att_atkspeed",
            "skill_slot_empty", "custom_lifesteal_buff", "custom_sword_field", "custom_mountain_axe",
            "custom_charge_start", "custom_on_cooldown", "custom_counter_ready", "custom_counter_hit",
            "custom_focus_buff", "custom_charge_ram", "custom_thunder_hammer", "custom_whirl_axe",
            "forge_interrupt_matrix_note", "forge_sr_enabled", "forge_sr_replace_with", "forge_sr_duration",
            "forge_sr_missing_target", "forge_sr_note", "forge_cast_queue_window_invalid", "forge_cast_queue_window_invalid_hint",
            "forge_cast_queue_window_zero", "forge_cast_queue_window_zero_hint", "forge_cast_queue_window_high", "forge_cast_queue_window_high_hint",
            "forge_cast_queue_window", "forge_cast_queue_note", "forge_resource_convert_ratio_invalid", "forge_resource_convert_ratio_invalid_hint",
            "forge_resource_convert_ratio_range", "forge_resource_convert_ratio_range_hint", "forge_resource_convert_same", "forge_resource_convert_same_hint",
            "forge_resource_convert_noop", "forge_resource_convert_noop_hint", "forge_resource_convert_cheap", "forge_resource_convert_cheap_hint",
            "forge_resource_convert_resource_invalid", "forge_resource_convert_resource_invalid_hint", "forge_resource_convert_note", "forge_resource_convert_cap_invalid",
            "forge_resource_convert_cap_invalid_hint", "forge_empty_cast_no_fallback", "forge_empty_cast_no_fallback_hint", "forge_empty_cast_gate_empty",
            "forge_empty_cast_gate_empty_hint", "forge_swing_launch_empty_payloads", "forge_swing_launch_empty_payloads_hint", "forge_swing_launch_payload_kind",
            "forge_swing_launch_payload_kind_hint", "forge_swing_launch_both_unlimited", "forge_swing_launch_both_unlimited_hint", "forge_swing_launch_special_handler_conflict",
            "forge_swing_launch_special_handler_conflict_hint", "forge_swing_launch_segments_unpriced", "forge_swing_launch_segments_unpriced_hint", "forge_swing_launch_window_type_invalid",
            "forge_swing_launch_window_type_invalid_hint", "forge_swing_launch_repeat_invalid", "forge_swing_launch_repeat_invalid_hint", "forge_swing_launch_window_time_range",
            "forge_swing_launch_window_time_range_hint", "forge_swing_launch_window_count_range", "forge_swing_launch_window_count_range_hint", "forge_lifetime_mode_seconds",
            "forge_lifetime_mode_channel", "forge_passive_link_dangling", "forge_passive_link_dangling_hint", "forge_passive_link_buff_collision",
            "forge_passive_link_buff_collision_hint", "forge_passive_link_incomplete", "forge_passive_link_incomplete_hint", "forge_passive_link_trigger_unsupported",
            "forge_passive_link_trigger_unsupported_hint", "forge_passive_link_not_link_only", "forge_passive_link_not_link_only_hint", "forge_passive_link_chance_zero",
            "forge_passive_link_chance_zero_hint", "forge_passive_link_duplicate", "forge_passive_link_duplicate_hint", "forge_passive_link_on_active",
            "forge_passive_link_on_active_hint", "forge_empty_cast_fallback", "forge_empty_cast_gate_summary", "forge_empty_cast_note",
            "forge_passive_link_active_skill", "forge_passive_link_buff_name", "forge_passive_link_note"
        };

        /// <summary>裁决保留的 31 键（25 禁清活面/留口面 + 6 test-live）；被误清 = 新锁越界伤活键。</summary>
        private static readonly string[] RetainedLiveKeys =
        {
            "forge_tbv_enabled", "forge_tbv_vfx", "forge_tbv_vfx_inherit", "forge_tbv_payloads",
            "forge_tbv_payload_index", "forge_tbv_payload_add", "forge_tbv_target_params", "forge_tbv_delivery_params",
            "forge_tbv_note", "forge_finisher_note", "forge_toggle_segments_conflict", "forge_toggle_segments_conflict_hint",
            "forge_toggle_note", "forge_toggle_off_payload_add", "forge_toggle_off_payload_empty", "forge_attack_interval_without_charges",
            "forge_attack_interval_without_charges_hint", "forge_root_value_not_full", "forge_root_value_not_full_hint", "forge_launch_min_distance_ge_distance",
            "forge_launch_min_distance_ge_distance_hint", "forge_launch_count_not_consumed", "forge_launch_count_not_consumed_hint", "forge_launch_bow_only_conflict",
            "forge_launch_bow_only_conflict_hint", "forge_launch_any_filter_ranged_note", "forge_launch_any_filter_ranged_note_hint", "forge_empower_window_type",
            "forge_empower_repeat", "forge_empower_payload", "forge_empower_note"
        };

        [Fact]
        public void ClearedDeadKeys_AreGoneFromLocalization()
        {
            bool orig = L.UseEnglish;
            try
            {
                L.UseEnglish = false;
                Assert.Equal(95, ClearedDeadKeys.Length);   // 清账自检：数目漂移要先复核裁决
                foreach (string key in ClearedDeadKeys) Assert.Equal(key, L.T(key));
            }
            finally { L.UseEnglish = orig; }
        }

        [Fact]
        public void RetainedLiveKeys_StayInLocalization()
        {
            bool orig = L.UseEnglish;
            try
            {
                L.UseEnglish = false;
                Assert.Equal(31, RetainedLiveKeys.Length);  // 保留账自检
                foreach (string key in RetainedLiveKeys) Assert.NotEqual(key, L.T(key));
            }
            finally { L.UseEnglish = orig; }
        }
    }
}
