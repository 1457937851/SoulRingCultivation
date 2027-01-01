using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // 轻量本地化：zh 默认，en 备选；后续可扩展。
    public static class L
    {
        private static Dictionary<string, string[]> s_table = new Dictionary<string, string[]>
        {
            { "awaken_title",     new[] { "武魂觉醒仪式", "Martial Soul Awakening" } },
            { "awaken_random",    new[] { "随机觉醒", "Random Awakening" } },
            { "awaken_beast",     new[] { "兽武魂定向", "Beast Soul" } },
            { "awaken_weapon",    new[] { "器武魂定向", "Weapon Soul" } },
            { "awaken_not",       new[] { "未觉醒", "Not Awakened" } },
            { "awaken_success",   new[] { "觉醒成功！武魂：{0}（{1}）", "Awakened! Soul: {0} ({1})" } },
            { "awaken_hint",      new[] { "靠近【" + AwakenAltarNaming.DisplayNameZh + "】按 E 打开觉醒面板", "Stand by a " + AwakenAltarNaming.DisplayNameEn + " and press E" } },
            { "awaken_hint_altar",new[] { "尚未觉醒武魂，请前往出生石圈旁或自建【" + AwakenAltarNaming.DisplayNameZh + "】按 E 觉醒", "Not awakened yet: walk to the " + AwakenAltarNaming.DisplayNameEn + " at the spawn stone circle (or build one) and press E" } },
            { "awaken_close_hint",new[] { "按 Esc 关闭", "Esc to close" } },
            { "altar_hover",      new[] { "[E] 觉醒 / 洗练武魂（" + AwakenAltarNaming.DisplayNameZh + "）", "[E] Awaken / reroll (" + AwakenAltarNaming.DisplayNameEn + ")" } },
            { "altar_name",       new[] { AwakenAltarNaming.DisplayNameZh, AwakenAltarNaming.DisplayNameEn } },
            // ---- 武魂祭坛世界悬停与居中面板（工单 06；$KEY_Use 由 Localization.instance.Localize 动态替换为原版交互键） ----
            { "altar_hover_awaken", new[] { "[<color=yellow><b>$KEY_Use</b></color>] 觉醒武魂（" + AwakenAltarNaming.DisplayNameZh + "）", "[<color=yellow><b>$KEY_Use</b></color>] Awaken your martial soul (" + AwakenAltarNaming.DisplayNameEn + ")" } },
            { "altar_hover_reroll", new[] { "[<color=yellow><b>$KEY_Use</b></color>] 打开" + AwakenAltarNaming.DisplayNameZh + " · 洗练材料：木材 {0}/10、石头 {1}/10", "[<color=yellow><b>$KEY_Use</b></color>] Open the " + AwakenAltarNaming.DisplayNameEn + " · Reroll materials: Wood {0}/10, Stone {1}/10" } },
            { "awaken_pool_random_title", new[] { "随机全池觉醒（{0} 武魂）", "Random pool awakening ({0} souls)" } },
            { "awaken_pool_beast_title", new[] { "定向兽武魂（{0} 种）", "Beast souls ({0})" } },
            { "awaken_pool_weapon_title", new[] { "定向器武魂（{0} 种）", "Weapon souls ({0})" } },
            { "awaken_pool_random_body", new[] { "从全部 {0} 种武魂随机觉醒：器武魂 {1}% · 兽武魂 {2}% · Boss 武魂 {3}%\n器武魂外观档位在觉醒时一次性随机确定，此后不再随等级变化", "Random among all {0} souls: weapon {1}% · beast {2}% · boss {3}%\nWeapon visual tier is rolled once at awakening and never changes with level" } },
            { "awaken_pool_beast_body", new[] { "兽武魂 {0} 种定向觉醒\nBoss 武魂仅在随机觉醒/洗练中出现", "Aim for one of {0} beast souls\nBoss souls only appear via random awakening / reroll" } },
            { "awaken_pool_weapon_body", new[] { "器武魂 {0} 种定向觉醒\n器武魂外观档位在觉醒时一次性随机确定，此后不再随等级变化", "Aim for one of {0} weapon souls\nWeapon visual tier is rolled once at awakening and never changes with level" } },
            { "awaken_btn",        new[] { "觉醒", "Awaken" } },
            { "awaken_choose_hint", new[] { "点击卡片选择觉醒方式（也可按 1 / 2 / 3）· 按 Esc 关闭", "Click a card to choose (or press 1 / 2 / 3) · Esc to close" } },
            { "awaken_reroll_hint", new[] { "按 4 洗练 · 按 Esc 关闭", "Press 4 to reroll · Esc to close" } },
            { "awaken_soul_line",  new[] { "本命武魂：{0}（{1}）", "Martial soul: {0} ({1})" } },
            { "awaken_mastery_line", new[] { "契合度 {0:0.#}% · 魂环 {1}/{2}", "Mastery {0:0.#}% · Rings {1}/{2}" } },
            { "reroll_materials_line", new[] { "洗练材料：木材 {0}/10、石头 {1}/10", "Reroll materials: Wood {0}/10, Stone {1}/10" } },
            { "reroll_confirm_title", new[] { "确认洗练", "Confirm Reroll" } },
            { "reroll_confirm_body", new[] { "将消耗 木材×10 + 石头×10\n重置本命武魂并随机抽取新武魂（契合度减半）", "Costs Wood x10 + Stone x10\nResets your martial soul and draws a new one (mastery halved)" } },
            { "reroll_confirm_yes", new[] { "确认洗练", "Confirm" } },
            { "reroll_confirm_no",  new[] { "取消", "Cancel" } },
            { "reroll_confirm_hint", new[] { "按 5 确认 · 按 6 取消 · Esc 关闭", "Press 5 to confirm · 6 to cancel · Esc to close" } },
            // ---- 奖池卡可点化（2026-12-08）：整卡可点 ⇒ 先选中再弹二次确认（首次觉醒仍零材料成本） ----
            { "awaken_confirm_title", new[] { "确认觉醒", "Confirm Awakening" } },
            { "awaken_confirm_body",  new[] { "以【{0}】觉醒本命武魂？\n觉醒后立即随机落定，不可撤销、不可重选。", "Awaken your martial soul via [{0}]?\nThe soul is rolled at once and cannot be undone or re-picked." } },
            { "awaken_confirm_yes",   new[] { "确认觉醒", "Awaken" } },
            { "result_title",      new[] { "武魂降临", "Martial Soul Descends" } },
            { "result_soul_line",  new[] { "本命武魂：{0}", "Martial soul: {0}" } },
            { "result_category_line", new[] { "所属类别：{0}", "Category: {0}" } },
            { "result_tier_line",  new[] { "外观档位：{0}", "Visual tier: {0}" } },
            { "result_ok",         new[] { "确认收起", "OK" } },
            { "awaken_result_hint", new[] { "按 Enter 收起", "Press Enter to close" } },
            { "mastery",          new[] { "契合度", "Mastery" } },
            { "reroll",           new[] { "洗练", "Reroll" } },
            { "reroll_cost",      new[] { "消耗：木材×10 + 石头×10", "Cost: Wood x10 + Stone x10" } },
            { "reroll_done",      new[] { "洗练完成！新武魂：{0}（{1}）", "Rerolled! New soul: {0} ({1})" } },
            { "no_materials",     new[] { "材料不足：需要 木材×10 + 石头×10", "Not enough materials: Wood x10 + Stone x10" } },
            { "soul_weapon",      new[] { "器武魂", "Weapon Soul" } },
            { "soul_beast",       new[] { "兽武魂", "Beast Soul" } },
            { "soul_boss",        new[] { "Boss 兽武魂", "Boss Beast Soul" } },
            { "close",            new[] { "关闭", "Close" } },
            { "mastery_up",       new[] { "契合度提升 +{0:0.0}", "Mastery +{0:0.0}" } },
            // ---- 魂骨 ----
            { "bone_title",       new[] { "魂 骨 · 六 部 位", "Soul Bones · Six Slots" } },
            { "bone_sum",         new[] { "合计  生命+{0}%    伤害+{1}%    已装备 {2}/6", "Total  HP+{0}%  DMG+{1}%  Equipped {2}/6" } },
            { "bone_empty",       new[] { "空", "Empty" } },
            { "bone_fuse",        new[] { "融合（{0}）", "Fuse ({0})" } },
            { "bone_strip",       new[] { "剥离（{0}）", "Strip ({0})" } },
            { "bone_empty_btn",   new[] { "空", "Empty" } },
            { "bone_lock",        new[] { "剥离冷却 {0}s", "Strip CD {0}s" } },
            { "bone_hp_dmg",      new[] { "生命+{0}%   伤害+{1}%", "HP+{0}%  DMG+{1}%" } },
            { "bone_inv_have",    new[] { "背包有 {0} 颗（最好 {1} 年）", "In bag: {0} (best {1})" } },
            { "bone_inv_none",    new[] { "背包没有这块骨", "No such bone in bag" } },
            { "bone_year",        new[] { "{0} 年", "{0} yr" } },
            { "bone_fuse_all",    new[] { "一键融合（{0}）", "Fuse All ({0})" } },
            { "bone_fuse_all_0",  new[] { "一键融合（背包无魂骨）", "Fuse All (none)" } },
            { "bone_close",       new[] { "关闭 (Esc)", "Close (Esc)" } },
            { "bone_footer_has",  new[] { "背包魂骨：{0}", "Soul bones in bag: {0}" } },
            { "bone_tip_strip",   new[] { "左键剥离：魂骨退回背包（5 秒锁定 + 超重）；背包已满时禁止剥离", "Click: strip (back to bag, 5s lock + overweight); blocked when bag is full" } },
            { "bone_tip_fuse",    new[] { "左键融合（会替换更弱的）", "Click: fuse (replaces weaker)" } },
            { "bone_tip_src",     new[] { "来源：{0}", "Source: {0}" } },
            { "bone_tip_special", new[] { "特殊：{0}", "Special: {0}" } },
            { "bone_tip_click",   new[] { "双击 或 Shift/Alt+左键 快捷融合；单击可整理/存箱/丢弃", "Double-click or Shift/Alt+click to fuse fast; single click sorts / stores / drops" } },
            // ---- 魂骨派生被动 + 同源套装 UI 展示（2026-12-30 第二批拍板；字形用 ✓ U+2713，禁 ✗ U+2717） ----
            { "bone_tip_passive", new[] { "自带被动：{0}", "Innate passive: {0}" } },
            { "bone_tip_syn_progress", new[] { "同源 3 件套：{0}/3（还差 {1} 块）", "Same-source 3-piece: {0}/3 ({1} to go)" } },
            { "bone_tip_syn_active", new[] { "同源 3 件套 {0}/3 ✓ → {1}", "Same-source 3-piece {0}/3 ✓ → {1}" } },
            { "bone_tip_syn_over", new[] { "同源 {0}/3 ✓✓ 强化 ×1.5 → {1}", "Same-source {0}/3 ✓✓ boost ×1.5 → {1}" } },
            { "bone_syn_pair", new[] { "{0}（{1}）", "{0} ({1})" } },
            { "bone_syn_pair_sep", new[] { "、", ", " } },
            { "bone_syn_groups", new[] { "同源 {0} 组", "Same-source groups: {0}" } },
            { "bone_syn_over", new[] { "同源 {0}/3（超额）→ 2 条 · 强化 ×1.5", "Same-source {0}/3 (over cap) → 2 passives · boost ×1.5" } },
            { "bone_syn_over_badge", new[] { "强化 ×1.5", "Boost ×1.5" } },
            { "bone_syn_group_line", new[] { "{0} {1}/3 → {2}", "{0} {1}/3 → {2}" } },
            { "bone_syn_hint", new[] { "同源＝装备中来源怪物相同的魂骨 · 每 3 块触发该来源武魂 1 条被动", "Synergy = equipped bones from the same monster · every 3 trigger 1 passive of its soul" } },
            { "bone_card_src_badge", new[] { "同源·{0}", "Same·{0}" } },
            { "bone_card_passive", new[] { "被动：{0}", "Passive: {0}" } },
            { "slot_head",        new[] { "头骨", "Skull" } },
            { "slot_torso",       new[] { "躯干骨", "Torso" } },
            { "slot_armL",        new[] { "左臂骨", "Left Arm" } },
            { "slot_armR",        new[] { "右臂骨", "Right Arm" } },
            { "slot_legL",        new[] { "左腿骨", "Left Leg" } },
            { "slot_legR",        new[] { "右腿骨", "Right Leg" } },
            // ---- HUD / 通用 ----
            { "hud_level",        new[] { "Lv.", "Lv." } },
            { "hud_mastery",      new[] { "契合 {0}%", "Mastery {0}%" } },
            { "hud_notAwakened",  new[] { "未觉醒", "Not awakened" } },
            { "hud_rings",        new[] { "魂环 {0}/9 · 魂骨 {1}/6 · 魂技 {2}/9 · 可吸 ≤{3}年", "Rings {0}/9 · Bones {1}/6 · Skills {2}/9 · Cap ≤{3}yr" } },
            { "hud_truebody_wait",new[] { "真身未解锁", "True Body locked" } },
            { "hud_truebody_on",  new[] { "真身 {0}s", "True Body {0}s" } },
            { "hud_truebody_cd",  new[] { "真身冷却 {0}s", "True Body CD {0}s" } },
            { "hud_truebody_ok",  new[] { "真身就绪", "True Body ready" } },
            { "hud_exp",          new[] { "经验 {0}/{1} · 上限 Lv.{2}", "EXP {0}/{1} · Cap Lv.{2}" } },
            { "hud_exp_ring",     new[] { "经验 {0}/{1} · 吸收魂环解锁 Lv.{2}", "EXP {0}/{1} · absorb a ring to unlock Lv.{2}" } },
            // T2′ 左区简化身份块：吸收提示（J1；禁含「路」字，C6）
            { "charsheet_absorb_cap_both",   new[] { "可吸收魂环：上限 {0}（{1}）", "Ring absorbable: cap {0} ({1})" } },
            { "charsheet_absorb_cap_single", new[] { "可吸收魂环：上限 {0}", "Ring absorbable: cap {0}" } },
            { "charsheet_rings_full",        new[] { "九环已满", "All nine rings absorbed" } },
            // P3 ②（2026-12-18）：吸收提示行未达等级门由留空改显式说明（与地面悬停 GroundLootHoverFormatter.FormatLevelHint 同族句式；禁含「路」字，C6）
            { "charsheet_absorb_level_gate", new[] { "需先升到 Lv.{0} 才能吸收第 {1} 环", "Reach Lv.{0} first to absorb ring {1}" } },
            { "hud_affix",        new[] { "词缀 ", "Affixes " } },
            { "hud_passive",      new[] { "被动 ", "Passives " } },
            { "hud_spirit",       new[] { "魂力", "Spirit" } },
            { "hud_skill",        new[] { "魂技", "Skill" } },
            { "biome_year_hud_line", new[] { "当前地区年份 {0} - {1} 年（九成 ≤{2} 年）", "Region years {0} - {1} (90% ≤{2} yr)" } },
            { "num_wan",          new[] { "{0}万", "{0}0k" } },
            { "hp",               new[] { "生命", "HP" } },
            { "dmg",              new[] { "伤害", "DMG" } },
            { "physique",         new[] { "体质", "BODY" } },
            { "res",              new[] { "抗", "Resist" } },
            { "hud_compact_affix",new[] { "词缀 ", "Affix " } },
            { "hud_compact_pass", new[] { "被动 ", "Passive " } },
            // ---- 融合 / 剥离 ----
            { "fuse_done",        new[] { "融合魂骨 {0}（{1} 年，生命+{2}% 伤害+{3}%{4}）", "Fused {0} ({1} yr, HP+{2}% DMG+{3}%{4})" } },
            { "fuse_stronger",    new[] { "已有更强的{0}（{1} 年）", "A stronger {0} is already fused ({1} yr)" } },
            { "fuse_lock",        new[] { "{0}刚被剥离，{1} 秒后才能重新植入", "{0} was just stripped, wait {1}s" } },
            { "strip_done",       new[] { "已剥离{0}", "Stripped {0}" } },
            { "strip_done_bag",   new[] { "已剥离{0}（{1} 年），魂骨已退回背包", "Stripped {0} ({1} yr), bone returned to your bag" } },
            { "strip_no_space",   new[] { "背包已满，无法剥离魂骨（未销毁）", "Bag is full: cannot strip the soul bone (kept)" } },
            { "strip_no_slot",    new[] { "{0}槽位没有魂骨", "No soul bone in the {0} slot" } },
            { "strip_no_soul",    new[] { "武魂数据未就绪，无法剥离魂骨", "Soul data is not ready: cannot strip" } },
            { "strip_no_player",  new[] { "不在世界中或背包不可用，无法剥离魂骨", "Not in world or inventory unavailable: cannot strip" } },
            { "strip_readonly",   new[] { "只读保护模式：当前存档版本过高，无法剥离魂骨，请先升级 Mod", "Read-only save: cannot strip soul bones, please upgrade the Mod" } },
            { "strip_incomplete", new[] { "剥离中断：退回背包失败，魂骨仍保留在槽位（未销毁）", "Strip aborted: failed to return the bone to your bag, slot unchanged (not destroyed)" } },
            { "fuse_all_done",    new[] { "融合 {0} 件：{1}", "Fused {0}: {1}" } },
            { "fuse_all_none",    new[] { "没有可融合的魂骨", "No soul bones to fuse" } },
            { "soulbound_no_drop",new[] { "武魂装备无法丢弃", "Soul gear cannot be dropped" } },
            { "soulbound_no_move",new[] { "武魂装备无法转移（不能放进容器或交易）", "Soul gear cannot be moved to containers or traded" } },
            { "soulbound_no_stand",new[] { "武魂装备无法放到物品架上", "Soul gear cannot be placed on item stands" } },
            // ---- m8-souldeath 器武魂死亡彻底消失：禁取拦截文案（尘 2026-12-01 拍板口径） ----
            { "soulbound_death_gone", new[] { "武魂已随死亡消散，请重新召唤", "Soul gear dissolved on death: summon it again" } },
            // ---- M8-15a 玩家创造权限 + 分享码（人话提示唯一真源在此，Core 只存键名；按钮/标签走面板硬编码中文惯例） ----
            // 注（forge-audit §4.9）：forge_perm_no_create 已退役删除——新语义下「全禁」选项消失（普通玩家永远可投稿，
            // 只是走审核还是直入），禁留旧文案「仅服主/管理员可保存」误导玩家。
            { "forge_perm_denied", new[] { "魂技工坊当前不可用", "Skill Forge is currently unavailable" } },
            // 片 5c（H10/M2）：20 条独特技（Q13 不开放修改/复制/导出）拒绝文案唯一真源；
            // 键名单源 = ForgeUniqueSkillCatalog.LockReasonKey（Core 只存键，禁第二份文案）。
            { "forge_perm_unique_locked", new[] { "这是独特技（内置限定机制），工坊不开放修改、复制与导出；其他技能仍可正常编辑", "Unique skill (built-in restricted mechanic): the forge does not allow editing, copying or exporting it. Other skills are editable" } },
            { "forge_share_export_none", new[] { "未选择模板，无法导出分享码", "No template selected: nothing to export" } },
            { "forge_share_export_invalid", new[] { "导出失败：定义含非法数值（NaN/Infinity）", "Export failed: definition contains invalid numbers (NaN/Infinity)" } },
            { "forge_share_export_ok", new[] { "✓ 已生成分享码（{0} 字符），复制后发给朋友即可导入", "Share code generated ({0} chars): copy it and send to a friend" } },
            { "forge_share_copied", new[] { "已复制到剪贴板", "Copied to clipboard" } },
            { "forge_share_copy_failed", new[] { "复制失败，请手动选中后复制", "Copy failed: select the text and copy manually" } },
            { "forge_share_too_long", new[] { "分享码过长：上限 {0}", "Share code too long: limit is {0}" } },
            { "forge_share_empty", new[] { "请先粘贴分享码再导入", "Paste a share code first" } },
            { "forge_share_corrupt", new[] { "分享码无效：编码格式损坏", "Invalid share code: corrupted encoding" } },
            { "forge_share_checksum", new[] { "分享码校验失败：内容不完整或被改动", "Share code checksum failed: it is incomplete or was modified" } },
            { "forge_share_version_future", new[] { "分享码来自更新版本（格式版本 {0}），请升级 Mod 后再导入", "Share code is from a newer version (format {0}): update the Mod first" } },
            { "forge_share_version_unknown", new[] { "分享码版本不受支持", "Unsupported share code version" } },
            { "forge_share_json", new[] { "分享码内容不是有效的技能定义", "Share code does not contain a valid skill definition" } },
            { "forge_share_lint", new[] { "导入被拦截：{0}", "Import blocked: {0}" } },
            { "forge_share_lint_generic", new[] { "导入被拦截：存在校验错误", "Import blocked: validation errors" } },
            { "forge_share_import_ok", new[] { "✓ 已导入技能 {0}（可继续编辑，保存时按权限校验）", "Skill {0} imported (edit freely; saving checks permissions)" } },
            { "forge_share_bounds", new[] { "提示：当前选点可能越界（{0}），试放效果以实际结算为准", "Note: the selected point may be out of bounds ({0}); the trial result follows real settlement" } },
            // ---- M8 武魂装备纪律波（m8-equipdiscipline，2026-12-01 尘拍板；文案唯一真源在此，Core 不存副本）----
            // 裁决②：甲三件（W11/W12/W13）开启期间禁手动卸 / 禁同槽顶替（盾 W18 自由卸）
            { "soul_armor_locked", new[] { "武魂开启中，魂绑护甲不可卸下（先按 U 收起）", "Soul armor cannot be removed while the soul is active - press U to stow it first" } },
            // 裁决④：兽/Boss 武魂真身期禁持械（truebody-unequip，2026-12-07）
            { "truebody_no_equip", new[] { "武魂真身期无法装备手持件（本体形态只用爪）", "Cannot equip hand items during true body form" } },
            { "migrated",         new[] { "已迁移 {0} 件魂环/魂骨到新物品", "Migrated {0} soul ring/bone item(s)" } },
            // ---- 背包/制作界面属性面板 ----
            { "char_title",       new[] { "魂 师 · 属 性", "Cultivator · Stats" } },
            { "char_hint",        new[] { "左区常驻：悬停魂环预览看年份与所授魂技 · 点击装备槽卸下回背包 · 点击「魂骨 N/6」进入魂骨页 · 食物/箭矢快捷栏按 Alt+1~6 取用", "Left panel: hover a ring preview for year & granted skills · click an equipment slot to unequip · click the Soul Bones entry (N/6) to manage bones · press Alt+1~6 for the food/arrow quickbars" } },
            { "hud_rings_short",  new[] { "魂环", "Rings" } },
            { "bone_title_short", new[] { "魂骨", "Bones" } },
            { "skill_active",     new[] { "主", "act" } },
            { "skill_passive",    new[] { "被", "pas" } },
            { "skill_truebody",   new[] { "真身", "body" } },
            { "eff_aoe",          new[] { "范围", "AoE" } },
            { "eff_damage",       new[] { "单体伤害", "Damage" } },
            { "eff_control",      new[] { "控制", "Control" } },
            { "eff_heal",         new[] { "治疗", "Heal" } },
            { "eff_cleanse",      new[] { "净化", "Cleanse" } },
            { "eff_shield",       new[] { "护盾", "Shield" } },
            { "eff_taunt",        new[] { "嘲讽", "Taunt" } },
            { "eff_support",      new[] { "增益", "Buff" } },
            { "eff_mobility",     new[] { "位移", "Mobility" } },
            { "eff_summon",       new[] { "召唤", "Summon" } },
            { "eff_line",         new[] { "直线穿透", "Line" } },
            { "eff_nova",         new[] { "环形", "Nova" } },
            { "eff_dash",         new[] { "突进", "Dash" } },
            { "eff_chain",        new[] { "连锁", "Chain" } },
            { "eff_burst",        new[] { "爆发", "Burst" } },
            { "scope_all",        new[] { "全系", "All" } },
            { "scope_slash",      new[] { "斩击", "Slash" } },
            { "scope_blunt",      new[] { "钝击", "Blunt" } },
            { "scope_pierce",     new[] { "穿刺", "Pierce" } },
            { "scope_chop",       new[] { "砍伐", "Chop" } },
            { "scope_ranged",     new[] { "远程", "Ranged" } },
            { "scope_two_handed", new[] { "双手", "Two-Handed" } },
            { "scope_undead",     new[] { "亡灵", "Undead" } },
            { "scope_projectile", new[] { "投射", "Projectile" } },
            { "scope_channel",    new[] { "引导", "Channel" } },
            { "char_skill_detail",new[] { "魂技详情", "Skill Details" } },
            { "char_sig",         new[] { "招牌", "Signature" } },
            { "skill_index",      new[] { "第{0}魂技", "Skill {0}" } },
            { "skill_swap_hint",  new[] { "点击两个魂技可交换按键位置", "Click two skills to swap their keys" } },
            { "skill_swap_pick",  new[] { "已选：{0}，再点一个交换", "Selected: {0}, click another to swap" } },
            { "char_skill_swap",  new[] { "魂技排序（点击两个格子交换按键）", "Skill Order (click two cells to swap)" } },
            { "skill_swap_done",  new[] { "已交换魂技位置", "Skill slots swapped" } },
            // ---- 背包 m_crafting 五页签（工单 04） ----
            { "char_tab_rings",    new[] { "魂环与魂技", "Rings & Skills" } },
            { "char_tab_bones",    new[] { "魂骨", "Bones" } },
            // ---- 五页签「魂环与魂技 (N/MaxRings)」逐环档案与「魂骨 (N/6)」同框管理（工单 05） ----
            { "tab_rings_count",   new[] { "魂环与魂技 ({0}/{1})", "Rings & Skills ({0}/{1})" } },
            { "tab_bones_count",   new[] { "魂骨 ({0}/6)", "Bones ({0}/6)" } },
            { "ring_archive_ring",  new[] { "第{0}环", "Ring {0}" } },
            { "ring_archive_affixes", new[] { "继承词缀：{0}", "Inherited affixes: {0}" } },
            { "ring_archive_skills", new[] { "所授魂技：{0}", "Granted skills: {0}" } },
            { "ring_affix_inherit", new[] { "{0}（{1}）", "{0} ({1})" } },
            // ---- 技能页 9 详情卡环年份行（T4′b J10）：{0}=年份文本（如 18,000年） {1}=档位名（万年） ----
            { "skill_card_year", new[] { "{0}（{1}）", "{0} ({1})" } },
            // ---- P2-27 魂环吸收等级门槛（第 N 环需先练到 10N 级 = 当前等级上限；各吸收闸共用同一句） ----
            { "ring_level_locked", new[] { "需先升到 Lv.{0} 才能吸收第 {1} 环（当前 Lv.{2}）", "Requires Lv.{0} to absorb ring {1} (currently Lv.{2})" } },
            { "affix_life",        new[] { "生命+{0}%", "HP+{0}%" } },
            { "affix_dmg",         new[] { "伤害+{0}%", "DMG+{0}%" } },
            { "affix_res",         new[] { "{0}+{1}%", "{0}+{1}%" } },
            { "affix_physique",    new[] { "体质", "Physique" } },
            { "rings_section_archive", new[] { "魂环档案（已吸收 {0}/{1}）", "Ring Archive ({0}/{1})" } },
            { "rings_section_skills", new[] { "{0}槽魂技（真实数值）", "{0}-Slot Skills (real values)" } },
            { "rings_skill_active", new[] { "{0} {1}（主动）  冷却 {2}s  耗魂 {3}", "{0} {1} (active)  CD {2}s  Spirit {3}" } },
            { "rings_skill_active_cdr", new[] { "{0} {1}（主动）  冷却 {2}s（CDR{3}%）  耗魂 {4}", "{0} {1} (active)  CD {2}s (CDR{3}%)  Spirit {4}" } },
            { "rings_skill_passive", new[] { "{0} {1}（被动）  {2}", "{0} {1} (passive)  {2}" } },
            { "rings_skill_empty", new[] { "{0}  空", "{0}  empty" } },
            { "rings_truebody_on", new[] { "真身联动：真身期间 ×{0}", "True Body link: ×{0} while active" } },
            { "rings_truebody_idle", new[] { "真身联动：开启 70 级武魂真身后 ×{0}", "True Body link: ×{0} after activating Lv.70 True Body" } },
            // ---- 武魂真身专用行（Type=truebody；数值由 TrueBodyRules 现算，此处只存文案） ----
            { "rings_skill_truebody", new[] { "{0} {1}（真身）  {2}", "{0} {1} (true body)  {2}" } },
            { "tb_open_hint",     new[] { "Lv.{0} 开启", "unlocks at Lv.{0}" } },
            { "tb_tip_bonus",     new[] { "真身加成：{0}", "True Body bonus: {0}" } },
            { "tb_gain",          new[] { "{0}+{1}%", "{0} +{1}%" } },
            { "tb_loss",          new[] { "{0}-{1}%", "{0} -{1}%" } },
            { "tb_stat_dmg",      new[] { "伤害", "DMG" } },
            { "tb_stat_atk_speed",new[] { "攻速", "Atk spd" } },
            { "tb_stat_lifesteal",new[] { "吸血", "Lifesteal" } },
            { "tb_stat_crit",     new[] { "暴击", "Crit" } },
            { "tb_stat_spirit_cost", new[] { "魂耗", "Spirit cost" } },
            { "tb_stat_dmg_taken",new[] { "受伤", "Dmg taken" } },
            { "tb_stat_reflect",  new[] { "反伤", "Reflect" } },
            { "tb_stat_hp",       new[] { "生命", "HP" } },
            { "tb_stat_move",     new[] { "移速", "Move spd" } },
            { "tb_stat_knockback_immune", new[] { "免退", "Knockback immune" } },
            { "tb_aura",          new[] { "团队光环 {0}m", "Team aura {0}m" } },
            { "tb_aura_hp",       new[] { "回血+{0}/s", "HP +{0}/s" } },
            { "tb_aura_spirit",   new[] { "回魂+{0}/s", "Spirit +{0}/s" } },
            { "tb_aura_stamina",  new[] { "耐力回复+{0}%", "Stamina regen +{0}%" } },
            { "tb_aura_res",      new[] { "全抗+{0}%", "All res +{0}%" } },
            { "tb_weapon_reload", new[] { "装填-{0}%", "Reload -{0}%" } },
            { "tb_weapon_block",  new[] { "格挡+{0}%", "Block +{0}%" } },
            { "tb_weapon_shots",  new[] { "弹数+{0}", "Extra shot +{0}" } },
            { "tb_proj_speed",    new[] { "弹速+{0}%", "Proj speed +{0}%" } },
            { "tb_proj_range",    new[] { "射程+{0}%", "Range +{0}%" } },
            { "tb_proj_pierce",   new[] { "穿透至多{0}目标", "Pierce up to {0}" } },
            { "tb_parry",         new[] { "盾反窗口+{0}s 起手{1}层", "Parry window +{0}s, {1} charge" } },
            { "tb_food",          new[] { "食物数值+{0}%", "Food values +{0}%" } },
            { "bone_best_up",      new[] { "背包最佳：{0}年（{1}）", "Bag best: {0}y ({1})" } },
            { "bone_best_empty",   new[] { "背包最佳：{0}年（可装备 ↑）", "Bag best: {0}y (equippable ↑)" } },
            { "bone_best_plain",   new[] { "背包最佳：{0}年", "Bag best: {0}y" } },
            { "bone_best_none",    new[] { "背包无同部位魂骨", "No bone in bag" } },
            { "bone_strip_full",   new[] { "背包已满，无法剥离退回", "Bag is full: cannot strip" } },
            { "bone_strip_btn",    new[] { "剥离", "Strip" } },
            { "bone_fuse_best",    new[] { "融合最佳", "Fuse Best" } },
            { "bone_fuse_all_better", new[] { "一键融合最佳魂骨", "Fuse All Best Bones" } },
            { "bone_fuse_all_disabled", new[] { "无更优魂骨可融合", "No better bone to fuse" } },
            { "bone_strip_lock",   new[] { "剥离锁 {0}s", "Strip lock {0}s" } },
            { "char_sec_combat",   new[] { "攻防属性", "Combat Stats" } },
            { "char_sec_resist",   new[] { "抗性（当前总值 / 上限）", "Resists (current / cap)" } },
            { "char_res_cap_note", new[] { "※ 抗性上限 {0}%：超过的部分不生效。", "※ Resist cap {0}%: anything above the cap does not apply." } },
            { "char_sec_swap",     new[] { "魂技换位", "Skill Swap" } },
            { "char_swap_drag_hint", new[] { "拖拽或点击两个魂技格可交换按键位置", "Drag or click two skill slots to swap their keys" } },
            { "char_att_damage",   new[] { "伤害加成 +{0}%", "Damage bonus +{0}%" } },
            { "char_att_crit",     new[] { "暴击 {0}% · 暴伤 {1}%", "Crit {0}% · Crit dmg {1}%" } },
            { "char_att_weapon",   new[] { "武魂武器伤害 {0}", "Soul weapon damage {0}" } },
            { "char_att_spirit",   new[] { "魂力 {0} / {1}", "Spirit {0} / {1}" } },
            { "char_def_armor",    new[] { "护甲 {0}", "Armor {0}" } },
            { "char_def_physres",  new[] { "物理抗性 +{0}%", "Physical resist +{0}%" } },
            { "char_def_elemres",  new[] { "元素抗性 +{0}%", "Element resist +{0}%" } },
            { "char_def_resall",   new[] { "全抗 +{0}%", "All resist +{0}%" } },
            { "char_def_block",    new[] { "格挡 {0} · 减伤 {1}%", "Block {0} · reduction {1}%" } },
            { "char_def_hp",       new[] { "生命上限 {0}", "Max health {0}" } },
            { "char_def_move",     new[] { "移速 +{0}%", "Move speed +{0}%" } },
            { "char_regen",        new[] { "回复 +{0}/s", "Regen +{0}/s" } },
            { "char_appearance",   new[] { "外观档位：{0}", "Appearance tier: {0}" } },
            { "char_placeholder",  new[] { "该页签内容由后续工单填充", "This tab will be filled in a later ticket" } },
            { "char_tip_school",   new[] { "流派：{0}", "School: {0}" } },
            { "char_tip_effect",   new[] { "效果：{0}", "Effect: {0}" } },
            { "char_tip_cd",       new[] { "冷却：{0}s", "Cooldown: {0}s" } },
            { "char_tip_cdr",      new[] { "（含 CDR {0}%）", " (with CDR {0}%)" } },
            { "char_tip_spirit",   new[] { "耗魂：{0}", "Spirit cost: {0}" } },
            { "char_tip_element",  new[] { "{0}·额外 {1}% 元素伤害", "{0} · extra {1}% elemental damage" } },
            { "buff_applied",     new[] { "获得增幅：{0}（{1}秒）", "Buff: {0} ({1}s)" } },
            { "buff_next",        new[] { "下一次攻击伤害+{0}%", "Next attack +{0}% dmg" } },
            { "buff_crit",        new[] { "暴击+{0}%（按伤害折算）", "Crit +{0}% (as damage)" } },
            { "buff_atkspeed",    new[] { "攻速+{0}%", "Atk speed +{0}%" } },
            { "buff_armor",       new[] { "护甲+{0}%", "Armor +{0}%" } },
            { "buff_res",         new[] { "全抗+{0}%", "All res +{0}%" } },
            { "buff_dmg",         new[] { "伤害+{0}%", "Damage +{0}%" } },
            { "dd_slow_name",     new[] { "魂技减速", "Soul slow" } },
            { "skill_need_soul",  new[] { "请先开启武魂（按 U 召唤器武魂 / 附体兽武魂）", "Activate your martial soul first (U)" } },
            { "skill_need_beastform", new[] { "兽武魂需先开启武魂附体（按 U 附体）", "Shift into your beast form first (U)" } },
            { "skill_need_holdweapon", new[] { "释放伤害/赋能类魂技需手持武魂武器（位移与辅助不受限）", "Hold your soul weapon to cast damage/empower skills (movement and support are unrestricted)" } },
            { "skill_need_weararmor", new[] { "请先穿上该武魂护甲（只放背包无效）", "Wear your soul armor (bag alone does not count)" } },
            { "custom_breakarmor",new[] { "破甲刺：命中 {0} 个目标，伤害 {1}，必定踉跄", "Armor pierce: {0} hit(s), {1} dmg, stagger" } },
            { "custom_res_buff",  new[] { "剑意护体：物理抗性 +{0}%、元素抗性 +{1}%（{2} 秒）", "Sword ward: phys res +{0}%, elem res +{1}% ({2}s)" } },
            { "custom_crescent",    new[] { "剑气斩：放出月牙剑气", "Sword wave released" } },
            { "custom_channel_start", new[] { "{0}：开始引导（再按一次结算 / 右键取消）", "{0}: channeling (press again to fire / right-click to cancel)" } },
            { "custom_channel_end", new[] { "{0}：引导结束", "{0}: channel ended" } },
            { "custom_channel_cancel", new[] { "{0}：已取消引导", "{0}: channel cancelled" } },
            { "custom_channel_refund", new[] { "引导被打断，按比例退还 {0} 点魂力", "Channel interrupted: {0} spirit refunded" } },
            { "custom_channel_too_short", new[] { "引导太快松手，未达最短引导时长，本次无效", "Released too early: channel was shorter than its minimum duration" } },
            { "custom_channel_hold_complete", new[] { "继续按住直到引导结束", "Keep holding until the channel completes" } },
            { "w16_build_buff",   new[] { "天工造物", "Craft Mastery" } },
            { "w16_build_buff_on",new[] { "天工造物：{0} 秒内建造普通木石材料减耗", "Craft Mastery: cheap wood/stone building for {0}s" } },
            { "w16_repair_done",  new[] { "天工造物：修复 {0} 处己方建筑", "Craft Mastery: repaired {0} structures" } },
            { "w22_no_attack",    new[] { "灵肴鼎为辅助器武魂，不可平砍挥击（请留包并切回普通武器战斗）", "Food Vessel cannot swing (keep in bag and fight with a regular weapon)" } },
            { "w22_no_block",     new[] { "灵肴鼎不可格挡", "Food Vessel cannot block" } },
            { "food_expired_msg", new[] { "{0} 已过期变质，无法食用，请丢弃或清理", "{0} has expired and cannot be consumed; please discard it" } },
            { "food_no_sell_msg", new[] { "魂肴不可出售给商人", "Soul food cannot be sold" } },
            { "food_elixir_cd_msg", new[] { "{0} 冷却中（剩余 {1} 秒）", "{0} on cooldown ({1}s left)" } },
            { "food_mead_win_msg", new[] { "蜜酒互斥窗口中（剩余 {0} 秒）", "Mead exclusion active ({0}s left)" } },
            { "food_to_mead_win_msg", new[] { "魂肴特饮互斥期内，还需等待 {0} 秒才能饮用蜜酒", "Soul elixir exclusion active ({0}s before drinking mead)" } },
            { "custom_charge_fire", new[] { "{0} 把飞剑已射出", "{0} sword(s) fired" } },
            { "custom_charge_none", new[] { "没有飞剑可射（魂力不足或松开太快）", "No swords charged" } },
            { "custom_charge_nospirit", new[] { "魂力不足，无法继续蓄力", "Not enough spirit" } },
            // 持续域 / 陷阱类 drain 失败专用（该场景没有「蓄力」，沿用蓄力键会误导）
            { "custom_spirit_exhausted", new[] { "魂力耗尽，效果中断", "Spirit exhausted, effect interrupted" } },
            { "hud_channeling",     new[] { "引导", "Channel" } },
            { "dd_speed_name",      new[] { "魂技移速", "Soul speed" } },
            { "custom_step_buff",   new[] { "剑影步：移速 +{0}%，下一次攻击 +{1}%（{2} 秒）", "Shadow step: move +{0}%, next attack +{1}% ({2}s)" } },
            { "custom_landslam",   new[] { "裂地斩：命中 {0} 个目标，区域踉跄", "Ground slam: {0} hit(s), area stagger" } },
            { "custom_tendon",    new[] { "断筋：命中 {0} 个目标，移动减速 95%（5 秒）", "Tendon cut: {0} hit(s), 95% slow (5s)" } },
            { "custom_warcry",    new[] { "战吼：10 米内命中 {0} 个目标，全部踉跄", "War cry: {0} hit(s), all staggered" } },
            { "custom_block_buff",new[] { "铁壁：格挡值强化至 {0}（{1} 秒）", "Iron wall: block value {0} ({1}s)" } },
            { "elem_fire",        new[] { "烈焰", "Flame" } },
            { "elem_frost",       new[] { "冰霜", "Frost" } },
            { "elem_lightning",   new[] { "雷电", "Lightning" } },
            { "elem_poison",      new[] { "剧毒", "Poison" } },
            { "bonus_dmg",        new[] { "伤害", "Damage" } },
            { "bonus_hp",         new[] { "生命", "HP" } },
            { "res_suffix",       new[] { "抗性", " resistance" } },
            { "res_blunt",        new[] { "钝击抗性", "Blunt res" } },
            { "res_slash",        new[] { "斩击抗性", "Slash res" } },
            { "res_pierce",       new[] { "穿刺抗性", "Pierce res" } },
            { "res_chop",         new[] { "砍击抗性", "Chop res" } },
            { "res_fire",         new[] { "火焰抗性", "Fire res" } },
            { "res_frost",        new[] { "冰霜抗性", "Frost res" } },
            { "res_lightning",    new[] { "闪电抗性", "Lightning res" } },
            { "res_poison",       new[] { "毒素抗性", "Poison res" } },
            { "passive_bonus",    new[] { "被动加成", "Passive bonus" } },
            { "stat_hp",          new[] { "生命", "HP" } },
            { "stat_dmg",         new[] { "伤害", "Damage" } },
            { "stat_res_all",     new[] { "全抗", "All res" } },
            { "stat_atk_speed",   new[] { "攻速", "Atk spd" } },
            { "stat_crit",        new[] { "暴击", "Crit" } },
            { "stat_armor_pen",   new[] { "破甲", "Armor pen" } },
            { "stat_lifesteal",   new[] { "吸血", "Lifesteal" } },
            { "stat_spirit",      new[] { "魂力", "Spirit" } },
            { "stat_move",        new[] { "移速", "Move" } },
            { "stat_dodge",       new[] { "闪避", "Dodge" } },
            { "stat_mastery",     new[] { "契合", "Mastery" } },
            { "stat_gather",      new[] { "采集", "Gather" } },
            { "stat_true_body",   new[] { "真身", "True body" } },
            // ---- M6-04 食物快捷栏 ----
            { "quickbar_full",      new[] { "食物快捷栏已满", "Food quick bar is full" } },
            { "quickbar_inv_full",  new[] { "背包已满，无法取回", "Inventory full, cannot retrieve" } },
            { "quickbar_empty",     new[] { "快捷栏 {0} 无食物", "Quick slot {0} is empty" } },
            { "quickbar_empty_title", new[] { "空食物槽", "Empty food slot" } },
            { "quickbar_eat_hint",  new[] { "食用", "eat" } },
            { "quickbar_putin_hint", new[] { "Alt+左键从背包放入", "Alt+click an item in the backpack to add" } },
            { "quickbar_retrieve_hint", new[] { "点击取回背包", "Click to retrieve to backpack" } },
            { "quickbar_putin_tip", new[] { "Alt+左键放入食物快捷栏", "Alt+click to add to the food quick bar" } },
            // ---- M6-05 箭矢快捷栏 ----
            { "quickbar_arrow_full",       new[] { "箭矢快捷栏已满", "Arrow quick bar is full" } },
            { "quickbar_arrow_empty",      new[] { "箭矢快捷栏 {0} 无箭矢", "Arrow quick slot {0} is empty" } },
            { "quickbar_arrow_empty_title", new[] { "空箭矢槽", "Empty arrow slot" } },
            { "quickbar_arrow_switch",     new[] { "已切换箭矢：{0}", "Switched arrow: {0}" } },
            { "quickbar_arrow_no_weapon",  new[] { "未装备远程武器，箭矢已选中待用", "No ranged weapon equipped; arrow selected for later" } },
            { "quickbar_arrow_type_mismatch", new[] { "箭矢与当前武器弹药类型不符", "Arrow does not match current weapon ammo type" } },
            { "quickbar_arrow_switch_hint", new[] { "切换为当前箭矢", "switch to this arrow" } },
            { "quickbar_arrow_putin_hint", new[] { "Alt+左键从背包放入", "Alt+click an item in the backpack to add" } },
            { "quickbar_arrow_putin_tip",  new[] { "Alt+左键放入箭矢快捷栏", "Alt+click to add to the arrow quick bar" } },
            // ---- M6-13 快捷栏类别门禁 ----
            { "quickbar_wrong_category", new[] { "该类物品不能放入此格", "This item cannot go in this slot" } },
            // ---- M8-13e G43 队友技况头顶标签：远端查不到定义时的固定回落名（不猜别的技能） ----
            { "custom_teammate_unknown_skill", new[] { "未知魂技", "Unknown skill" } },
            // ---- v3.2 第 3 步：额度硬闸拒绝人话（SkillCastFailure.SoulBudget 的 detail，经 L.F 拼数字） ----
            { "soulbudget_deny_detail", new[] { "需要 {0} 分 · 当前额度 {1}（基础 {2} + 魂环档 {3}）", "Needs {0} pts · budget {1} (base {2} + ring tiers {3})" } },
            // ---- v3.2 第 5 步：编辑器「未实装」标记与创作预校验软提示（设计稿 §6.2/§3.2） ----
            { "forge_unimplemented", new[] { "未实装", "Not implemented" } },
            // 乙组（GroupPlaceholderEditorPending 表面）：运行时已消费、仅缺专用编辑器。
            // 字段名单单源 = SkillForgeEditing.SkillForgeUnimplemented.Entries（此处不列字段名，防注释随条目落地静默过期）。
            // 口径硬约束：只说「已生效、编辑器待建」，禁写「未实装」（否则把可用功能谎报成没做）。
            // 2026-12-04 尘拍板 a（去括号）：只说「已生效·编辑器待建」，不再提示手改 JSON
            // （双文件歧义：本地定义库 vs 世界注册表；客机本地库会被同步覆盖写回）——缺口总表 D3 结案。
            { "forge_editor_pending", new[] { "已生效·编辑器待建", "Works in-game · editor pending" } },
            // 打断源矩阵编辑器附注：语义优先级只描述运行时口径（单源 = SkillChannelMatrixRules.ResolveInterrupt）
            // ---- W1 A3/A4 专用编辑器（G41 真身态变体 / G44 槽临时替换）：标签与附注单源（禁 UI 层硬编码中文） ----
            { "forge_switch_on", new[] { "开", "On" } },
            { "forge_switch_off", new[] { "关", "Off" } },
            { "forge_tbv_enabled", new[] { "启用真身态变体", "Enable true-form variant" } },
            { "forge_tbv_vfx", new[] { "变体特效预设", "Variant VFX preset" } },
            { "forge_tbv_vfx_inherit", new[] { "沿用主定义", "Inherit from main skill" } },
            { "forge_tbv_payloads", new[] { "变体效果块覆盖（空＝沿用主效果块）", "Variant payload overrides (empty = inherit main payloads)" } },
            { "forge_tbv_payload_index", new[] { "变体效果块 #{0}", "Variant payload #{0}" } },
            { "forge_tbv_payload_add", new[] { "＋变体效果块", "+ variant payload" } },
            { "forge_tbv_target_params", new[] { "变体瞄准参数（逐键覆盖）", "Variant targeting params (per-key override)" } },
            { "forge_tbv_delivery_params", new[] { "变体投送参数（逐键覆盖）", "Variant delivery params (per-key override)" } },
            { "forge_tbv_note", new[] { "变体只在真身态施放时生效，不改费用/冷却；留空即沿用主定义。未启用时本组无效。", "Applies only while in true form; costs/cooldown unchanged; empty = inherit the main skill. These overrides do nothing while disabled." } },
            // UI 诚实度批（2026-12-08）：额度闸已退役（SkillSystem 只算分不拒绝）。
            // 2026-12-08 清账：额度软提示的文案键与产出它的函数已整体摸除——超额度既不影响保存也不影响施放，
            // 面板不该多说一个字（任何「额度/魂环」字样的提示都是把玩家引向死路）。
            // ---- M8-演出精校（动作循环单）：anim_spec 循环段可视化编辑器文案 ----
            { "forge_animloop_seg_summary", new[] { "循环 {0}%~{1}%", "Loop {0}%~{1}%" } },
            { "forge_animloop_toggle", new[] { "循环段", "Loop segment" } },
            { "forge_animloop_full_preview", new[] { "完整引导预览", "Full channel preview" } },
            { "forge_animloop_clear_seg", new[] { "清除循环段", "Clear loop segment" } },
            { "forge_animloop_progress", new[] { "进度 {0}%", "Scrub {0}%" } },
            { "forge_animloop_hint", new[] { "建议设置循环段，否则引导期将反复完整播放动作", "Set a loop segment, or the whole action (with wind-up) will replay during channeling" } },
            // ---- G21 削韧处决窗口（C3-4 lint）：告警与说明文案（中英成对；占位符两侧必须一致） ----
            // 口径：trigger 下拉显示仍走 SkillForgeFieldLabels（中文单源），本区块只收 lint 告警/说明。
            { "forge_finisher_trigger_invalid", new[] { "处决触发维度「{0}」非法（词表只有 硬直/残血/任一）", "Finisher trigger \"{0}\" is invalid (vocabulary: staggered/low_hp/either)" } },
            { "forge_finisher_trigger_invalid_hint", new[] { "trigger 改成 {0} 之一", "Set trigger to one of: {0}" } },
            { "forge_finisher_multiplier_dirty", new[] { "处决倍率 {0} 非法（NaN/∞/≤0），运行时已回落为中性 1.0（配了不生效）", "Finisher multiplier {0} is invalid (NaN/∞/≤0); runtime falls back to neutral 1.0 (no effect)" } },
            { "forge_finisher_multiplier_dirty_hint", new[] { "填 0.5–3 的有限数；1.0 = 中性", "Use a finite value in 0.5–3; 1.0 = neutral" } },
            { "forge_finisher_threshold_dirty", new[] { "残血阈值 {0} 非法（NaN/∞/负值），残血分支一律判不成立（永远不会触发）", "Low-HP threshold {0} is invalid (NaN/∞/negative); the low-HP branch never triggers" } },
            { "forge_finisher_threshold_dirty_hint", new[] { "填 0..1 的比例（0.3 = 30%）", "Use a ratio in 0..1 (0.3 = 30%)" } },
            { "forge_finisher_multiplier_clamped", new[] { "处决倍率 {0} 超出 {1}..{2} 值域，运行时将钳到端点", "Finisher multiplier {0} is outside {1}..{2}; runtime clamps it to the endpoint" } },
            { "forge_finisher_multiplier_clamped_hint", new[] { "乘区用 {0}..{1}；1.0 = 中性", "Use {0}..{1}; 1.0 = neutral" } },
            { "forge_finisher_cost_zero", new[] { "处决威力未计预算代价（cost=0）", "Finisher power has no budget cost (cost=0)" } },
            { "forge_finisher_cost_zero_hint", new[] { "声明 cost（预算抵扣分），或把 multiplier 调回 1", "Declare a cost (budget deduction), or set multiplier back to 1" } },
            { "forge_finisher_threshold_group_cap", new[] { "处决线 {0} 超{2}治理上限 {1}（帽值随当前世界 cfg，服主可调；群体帽不得高于单体帽）", "Finisher threshold {0} exceeds the {2} cap {1} (cap follows the current world cfg and is host-tunable; the AoE cap never exceeds the single-target cap)" } },
            { "forge_finisher_threshold_group_cap_hint", new[] { "改成不超过 {0}（{1}档）；运行期按当前世界帽生效（钳在 config 构造前）；内置历史定义只告不拦，调整归标准分统一批", "Set it to {0} or below ({1} cap); the runtime clamps to the current world cap (applied before config construction); built-in legacy definitions are flagged only, realignment is a later data batch" } },
            { "forge_finisher_execute_cost_low", new[] { "即死（execute）声明代价 {0} 低于地板 {1}", "Instant-kill (execute) cost {0} is below the floor {1}" } },
            { "forge_finisher_execute_cost_low_hint", new[] { "即死没有上界，只能按作者声明的 cost 计价：把 finisher_window.cost 提到 ≥{0}", "Instant kill has no upper bound, so it is priced by the declared cost: raise finisher_window.cost to >= {0}" } },
            // P2-4：behind_target 选中不到敌人时的回落提示（与 to_throw_mark 无落点提示同句式）。
            { "traverse_behind_no_target", new[] { "{0}：没选中敌人，已改为在瞄准点落地", "{0}: no enemy selected, landing at the aim point instead" } },
            { "forge_finisher_cost_dirty", new[] { "预算代价 {0} 非法（NaN/∞），预算将忽略该代价", "Budget cost {0} is invalid (NaN/∞); the budget ignores it" } },
            { "forge_finisher_cost_dirty_hint", new[] { "填 ≥0 的有限数", "Use a finite value ≥ 0" } },
            // ---- G21 削韧处决窗口（C3-5 行式编辑器）：口径附注（语义单源；面板不重写语义） ----
            // 两句必含：①处决=条件倍率不是即死；②与改造槽「硬直」标签功能重叠、合并受同一个总帽 3.0（设计 §4.3 advisory 口径）。
            { "forge_finisher_note", new[] { "处决＝目标破防（硬直/残血）时的条件倍率，不是即死 · 与改造槽「硬直」标签功能重叠，二者合并受同一个总帽 3.0 · cost 只计预算", "Execute = conditional damage multiplier vs broken targets (staggered / low HP), not an instant kill · overlaps the modifier \"staggered\" tag and both share the same 3.0 cap · cost is budget-only" } },
            // G27 施法队列/预输入（cast_queue）lint 三码（黄 high / 黄 zero / 红 invalid）；文案只描述用户可见后果。
            // G27 编辑器（BuildCastQueueEditor）行标签与口径附注
            { "forge_toggle_drain_invalid", new[] { "持续消耗「{0}」不是有效秒耗（NaN/无穷/负数），运行时按 0 处理 = 持续消耗不生效", "Upkeep '{0}' is not a valid per-second cost (NaN/Inf/negative); runtime treats it as 0, so upkeep never applies" } },
            { "forge_toggle_drain_invalid_hint", new[] { "把 drain_per_sec 改成 ≥0 的有限数，或清空该键改用无持续消耗的开关键", "Set drain_per_sec to a finite value ≥0, or clear it for a toggle without upkeep" } },
            { "forge_toggle_drain_resource_invalid", new[] { "持续消耗资源维「{0}」不在 hp/spirit/stamina 三词内", "Upkeep resource '{0}' is not one of hp/spirit/stamina" } },
            { "forge_toggle_drain_resource_invalid_hint", new[] { "drain_resource 改成 {0} 之一", "Set drain_resource to one of: {0}" } },
            { "forge_toggle_free_permanent", new[] { "零成本永久开关增益：无持续消耗、无最长维持、开启费为 0 且开启时给增益", "Zero-cost permanent toggle buff: no upkeep, no max duration, no opening cost, and it grants a buff" } },
            { "forge_toggle_free_permanent_hint", new[] { "给 max_duration 一个时限，或加 drain_per_sec 持续消耗，让强度有代价", "Set a max_duration, or add drain_per_sec so the power has an upkeep" } },
            { "forge_toggle_unlimited_drain", new[] { "无限持续开关：预算只按 1 秒的持续消耗计分，实际强度被系统性低估", "Unlimited-duration toggle: budget scores only 1 second of upkeep, so real power is underestimated" } },
            { "forge_toggle_unlimited_drain_hint", new[] { "若确实要无限持续，可忽略此提示；否则给 max_duration 一个时限让预算看得见", "If unlimited is intended, ignore this; otherwise set max_duration so the budget can see it" } },
            { "forge_toggle_full_refund", new[] { "已废弃：关闭退冷却（off_cd_ratio = 1）运行期不再生效——开关技冷却已改为结束时才进，此值仅为旧库留口兼容", "Deprecated: off-refund (off_cd_ratio = 1) no longer applies at runtime - toggle cooldowns now start on exit; kept only for old-library compatibility" } },
            { "forge_toggle_full_refund_hint", new[] { "把 off_cd_ratio 清回 0（缺省）即可消除此提示；该字段已废弃，写了不影响冷却", "Clear off_cd_ratio back to 0 (default) to silence this; the field is deprecated and no longer affects cooldowns" } },
            { "forge_toggle_off_refund_high", new[] { "关闭退冷却比「{0}」（实际按 {1} 计）已废弃：开关技冷却已改为结束时才进，此值运行期不再生效", "Off-refund ratio '{0}' (effective {1}) is deprecated: toggle cooldowns now start on exit, so this value has no runtime effect" } },
            { "forge_toggle_min_on_exceeds_max", new[] { "最短维持「{0}」秒比最长维持「{1}」秒还长：开启后永远关不掉，只能等自然到期", "Min-on '{0}'s exceeds max duration '{1}'s: the toggle can never be turned off, only natural expiry ends it" } },
            { "forge_toggle_min_on_exceeds_max_hint", new[] { "把 min_on 改到 max_duration 以下，或把 max_duration 改成 0（不限时）", "Set min_on below max_duration, or set max_duration to 0 (unlimited)" } },
            { "forge_toggle_off_refund_high_hint", new[] { "把 off_cd_ratio 清回 0（缺省）即可消除此提示；该字段已废弃（旧版退 CD 曾要求开启满 {0} 秒，现已不生效）", "Clear off_cd_ratio back to 0 (default) to silence this; the field is deprecated (old refunds required {0}s on time, now inert)" } },
            { "forge_toggle_segments_conflict", new[] { "开关态与多段互斥：同一键「再按」既是关闭又是下一段，多段不会生效", "Toggle conflicts with segments: the same press means both close and next segment, so segments never apply" } },
            { "forge_toggle_segments_conflict_hint", new[] { "二选一：要连段就把 segments.count 设回 1，要开关就把 segments 去掉", "Pick one: set segments.count back to 1 for combos, or drop segments for a toggle" } },
            { "forge_toggle_channel_conflict", new[] { "不允许保存：开关态不服务引导投送（channel_hold）——开关技在引导分支之前就返回，开启态永远不会建立 ⇒ 该定义必为死配置", "Not savable: a toggle does not serve channel delivery (channel_hold) - the channel branch returns before the toggle opens, so the ON state is never established; this definition is dead config" } },
            { "forge_toggle_channel_conflict_hint", new[] { "把 delivery 改成 instant（开关技的持续效果用 apply_buff + max_duration 表达）；开关态只服务瞬发施放", "Change delivery to instant (express the duration with apply_buff + max_duration); toggles only serve instant casts" } },

            // ---- 机制补齐波批 3 · S1（零新键片）：纯位移空载荷 / 体耗下限（两条黄，中英成对）----
            { "forge_pure_displacement", new[] { "这条技只有位移、没有任何效果块（零伤害零控制零增益）：施放后只会“闪一下”，不会对任何人产生影响", "This skill only moves the caster and has no effect block at all (no damage, control or buff): casting it just blinks" } },
            { "forge_pure_displacement_hint", new[] { "确认这就是想要的手感就用；否则给它加一个效果块（伤害/控制/增益），落地后的追击链靠它触发", "Keep it if that is the intended feel; otherwise add an effect block (damage / control / buff) so follow-up chains have something to fire" } },
            { "forge_stamina_cost_floor_clamped", new[] { "体力消耗减幅写了 {0}%，已到系统下限：实际乘率固定在 {1}%（最多只省 {2}%），再往下写（-100 / -180）也**不会**变成免费", "Stamina cost reduction is {0}%, which is already the system floor: the multiplier is pinned at {1}% (at most {2}% saved), and going lower (-100 / -180) will **not** make it free" } },
            { "forge_stamina_cost_floor_clamped_hint", new[] { "把 value 收回到 -{0} 以上（例如 -50）以贴合真实意图；放开下限是平衡决策（需拍板），当前不提供免费消耗", "Raise value above -{0} (e.g. -50) to match the real intent; lifting the floor is a balance decision (needs sign-off) and free cost is not available today" } },
            { "forge_debuff_type_without_mark", new[] { "减益块写了 type 却没写 mark：type 在减益上只表示「标记引爆的伤害类型」，没有 mark 就没有引爆，这个 type 不产生任何效果", "This debuff sets type but no mark: on a debuff, type only means the damage type of a mark detonation; without a mark nothing detonates, so type does nothing" } },
            { "forge_debuff_type_without_mark_hint", new[] { "要引爆就补 mark（例：mark=w06_poison）与 mark_blast_flat/mark_blast_scale；不打算引爆就删掉 type", "To detonate, add mark (e.g. mark=w06_poison) plus mark_blast_flat/mark_blast_scale; otherwise delete type" } },
            { "forge_toggle_note", new[] { "开关技：首按开启（执行效果 + 持续消耗），再按关闭（移除增益 + 结束时才进完整冷却）· 0.4 秒内再按无效 · off_cd_ratio 已废弃（写了不生效）", "Toggle: first press turns on (effects + upkeep), next turns off (strip buff + full cooldown starts on exit) · presses within 0.4s ignored · off_cd_ratio is deprecated (no runtime effect)" } },
            { "forge_toggle_off_payload_add", new[] { "关闭效果", "Off payload" } },
            { "forge_toggle_off_payload_empty", new[] { "（暂无关闭效果）", "(no off payloads yet)" } },
            // ---- G26 资源互换（C8 lint 六码 + C9 编辑器附注；中英成对，占位符数逐条相等）----
            // ---- G24 连招窗口（C4-5 行式编辑器）：口径附注（语义单源；面板不重写语义） ----
            // 四句必含：①窗口内 B 无视冷却门（直接放行）；②施放成功后按 剩余×(1−比例) 写回冷却；③只放松冷却门，充能/魂力照常；
            // ④存储只在施放成功时写一次 + 本地内存态重进世界重置（监工 2026-12-04 口径裁定；原「不改写冷却存储」是谎述，G24 闸门 FAIL-2）。
            // ---- C32 控制递减（W2b-2 lint 实装口径）：四条判据的红/黄（中英成对；禁写「未实装」字样）----
            { "forge_control_dr_ratio_not_finite", new[] { "控制递减比例 ratio 是 NaN/∞，运行时按「不递减」处理（不是你写的值）", "control_dr.ratio is NaN/Infinity; runtime falls back to no-decay (not your value)" } },
            { "forge_control_dr_ratio_not_finite_hint", new[] { "改成 0..1 的有限数：0 = 不递减（缺省），1 = 半额档时长 0（配 immune_at=0 即第 2 次起 0）；NaN 能绕过值域校验，所以单独红", "Use a finite 0..1 number: 0 = no decay (default), 1 = the half step lasts 0 (with immune_at=0 that is 0 from the 2nd hit); NaN bypasses the range check, hence this red" } },
            { "forge_control_dr_window_not_finite", new[] { "控制递减窗口 window 是 NaN/∞，运行时按「不重置计数」处理", "control_dr.window is NaN/Infinity; runtime treats the counter as never resetting" } },
            { "forge_control_dr_window_not_finite_hint", new[] { "改成 ≥0 的有限秒数（0 = 计数永不重置）", "Use a finite number of seconds ≥ 0 (0 = the counter never resets)" } },
            { "forge_control_dr_no_effect", new[] { "控制递减开了但没有递减配置（ratio=0 且 immune_at=0），等效于关", "control_dr is enabled but configures nothing (ratio=0 and immune_at=0): same as off" } },
            { "forge_control_dr_no_effect_hint", new[] { "填 ratio > 0（半额档减掉的比例）或 immune_at ≥ 1（第 N 次起完全免控），或关掉 enabled", "Set ratio > 0 (fraction shaved by the half step) or immune_at ≥ 1 (full immunity from hit N), or turn enabled off" } },
            { "forge_control_dr_ratio_full_block", new[] { "ratio = {0}：半额档时长直接变 0（immune_at=0 时即第 2 次起 0，软免控），与 immune_at 硬免控语义重叠", "ratio = {0}: the half step lasts 0 (with immune_at=0 that is 0 from the 2nd hit; soft immunity), overlapping immune_at hard immunity" } },
            { "forge_control_dr_ratio_full_block_hint", new[] { "想要「完全免控」请配 immune_at（不施加、不进账本）；想保留一点时长就把 ratio 降到 1 以下", "For full immunity use immune_at (no apply, no ledger); to keep some duration, lower ratio below 1" } },
            // ---- B2 空放分支（W2b-3 lint 实装口径）：两条黄（中英成对；禁写「未实装」字样）----
            // ---- B4 赋能命中钩子 / B3 武器过滤（W2b-5b lint 实装口径）：一红三黄（中英成对；禁写「未实装」字样）----
            { "forge_empower_no_payload", new[] { "赋能投送（delivery=empower）没有可携带的载荷：施放只会进入赋能态，窗口内每一击都无东西可发", "Empower delivery has no payload to carry: casting only opens the window, every qualifying hit carries nothing" } },
            { "forge_empower_no_payload_hint", new[] { "给 empower.attack_payload 填一个效果块（伤害/减益/增益等），否则这次赋能等于空放", "Set empower.attack_payload to an effect block (damage / debuff / buff ...), otherwise the cast is a no-op" } },
            { "forge_empower_unlimited_window", new[] { "赋能窗口既不限时（window_time=0）也不限次（window_count=0）：武装后永不自然到期，只能靠重施或出世界结束", "The empower window is unlimited in both time (window_time=0) and count (window_count=0): once armed it never expires naturally" } },
            { "forge_empower_unlimited_window_hint", new[] { "至少声明 window_time 或 window_count 之一（例如 10 秒 / 5 次）", "Declare at least one of window_time or window_count (e.g. 10 seconds / 5 hits)" } },
            { "forge_empower_count_high", new[] { "赋能窗口次数 {0} 超过建议上限 {1}：一次赋能能携带的发数过多", "Empower window count {0} exceeds the advisory cap of {1}: too many hits carried by one cast" } },
            { "forge_empower_count_high_hint", new[] { "建议 ≤{0} 次；发数越多，attack_payload 的等效强度越高", "Keep it ≤{0}; more hits mean a stronger effective attack_payload" } },
            { "forge_weapon_filter_not_consumed", new[] { "武器过滤（weapon_filter={0}）只被赋能投送（delivery=empower）的命中钩子消费，当前投送不读它（配了不生效）", "Weapon filter (weapon_filter={0}) is only consumed by the empower hit hook; the current delivery never reads it (configured but inactive)" } },
            { "forge_weapon_filter_not_consumed_hint", new[] { "把投送改成 empower，或删掉 weapon_filter", "Switch the delivery to empower, or remove weapon_filter" } },
            { "forge_weapon_filter_contradiction", new[] { "武器过滤的 filter 与 skill_types 交集恒空：这条赋能永远不触发", "Weapon filter's filter and skill_types have an empty intersection: this empower can never trigger" } },
            { "forge_weapon_filter_contradiction_hint", new[] { "melee_only 配近战词、bow_only 配弓弩词、unarmed 只能配 any，或删掉矛盾的一维", "Use melee words with melee_only, bow/crossbow words with bow_only, unarmed only with any, or remove one dimension" } },
            { "forge_weapon_filter_too_narrow", new[] { "单双手过滤 + 单一武器种类交集过窄：技能很容易「怎么打都不触发」", "Hands filter plus a single skill type is very narrow: the skill may almost never trigger" } },
            { "forge_weapon_filter_too_narrow_hint", new[] { "加几个种类词、把 hands 改成 any，或确认就是要这么窄", "Add more skill types, set hands to any, or confirm you want it this narrow" } },
            { "forge_attack_interval_without_charges", new[] { "弩射击间隔没写次数：常驻状态下弩会永久免间隔", "Crossbow interval buff has no attack_charges: while it lasts the crossbow ignores its interval" } },
            { "forge_attack_interval_without_charges_hint", new[] { "加 attack_charges 限定发数，或接受这是常驻强度", "Add attack_charges to limit shots, or accept this as a permanent buff" } },
            { "forge_root_value_not_full", new[] { "束缚幅度不是 100：不足 100 只减速不清零，超出 100 会被钳回", "Root value is not 100: below 100 it only slows, above 100 it is clamped" } },
            { "forge_root_value_not_full_hint", new[] { "要真定身写 value=100；只想要减速直接用 stat=slow", "Use value=100 for a real root; use stat=slow if you only want a slow" } },

            // ---- melee-empower-qi：第 12 种载荷 `launch_projectile` 的 lint 文案（红四条 + 黄一条）。
            // 口径：每条约 60~90 字讲清「哪里不对 + 会怎么坏」，建议值给可执行动作；不暴露解析器腔。
            // S2 撤黄：S1 的临时未接线黄两条文案已随执行端接线删除（键名不留尸体，防锁/检索误命中）。
            { "forge_launch_min_distance_ge_distance", new[] { "贴脸免判距离 min_distance={0} 大于等于最大射程 distance={1}：剑气一生成就落在免判圈里，**永远打不到任何目标**", "min_distance={0} is greater than or equal to distance={1}: the projectile spawns inside its own no-hit bubble and can never hit anything" } },
            { "forge_launch_min_distance_ge_distance_hint", new[] { "把 min_distance 降到 distance 之下（缺省 {0} 米；写成 0 = 关闭贴脸免判），或把 distance 调大", "Lower min_distance below distance (default {0} m; 0 disables the close-range gate), or raise distance" } },
            { "forge_launch_count_not_consumed", new[] { "写了 count={0}，但 direction={1} 不消费弹数：count 只在 direction=r（环形扩散）下生效，这里等于配了不生效（x 是一道交叉剑气，也恒只发 1 发）", "count={0} is set, but direction={1} never reads it: count only applies to direction=r (ring), so this does nothing (x is a single cross-blade projectile and also fires exactly once)" } },
            { "forge_launch_count_not_consumed_hint", new[] { "改 direction=r 后再用 count，或把 count 删掉（其它方向本来就只发 1 发）", "Switch to direction=r to use count, or delete count (every other direction always fires exactly one projectile)" } },
            { "forge_launch_bow_only_conflict", new[] { "empower 配了 weapon_filter=bow_only，而 attack_payload 是 launch_projectile：弓/弩命中恒被判为远程（m_ranged），发射闸门直接跳过 ⇒ **剑气永远不会发射**，攻击只剩附伤", "empower uses weapon_filter=bow_only with a launch_projectile attack_payload: bow/crossbow hits are always ranged (m_ranged), so the launch gate skips them — the projectile never fires and only the extra damage lands" } },
            { "forge_launch_bow_only_conflict_hint", new[] { "把 weapon_filter 改成 melee_only（剑气只随近战发出），或把 attack_payload 换成 damage（弓就只吃附伤）", "Switch weapon_filter to melee_only (melee swings launch the projectile), or change attack_payload to damage (bows then only get the extra damage)" } },
            { "forge_launch_any_filter_ranged_note", new[] { "weapon_filter 是 any（未声明也按 any 算）+ 携带 launch_projectile：远程武器命中时只吃附伤、不会发射剑气（近战照常发射）", "weapon_filter is any (also when undeclared) while the payload launches a projectile: ranged hits only get the extra damage and fire no projectile (melee still launches)" } },
            { "forge_launch_any_filter_ranged_note_hint", new[] { "确认这是想要的手感；只想近战发剑气就把 weapon_filter 改成 melee_only，避免作者预期「弓箭也能甩剑气」", "Keep it if intended; to make the projectile melee-only, set weapon_filter=melee_only so nobody expects bows to fire it" } },

            // 口径同 launch 一族：每条约 60~90 字讲清「哪里不对 + 会怎么坏」，建议给可执行动作，不暴露解析器腔。
            // C 片已接运行时（宿主 Attack.Stop 钩子 + runner Arm）⇒ A 片的临时黄两条（_not_wired / _not_wired_hint）
            // 已随常量/调用/实现/文案一并删（键名不留尸体，防锁/检索误命中；源码锁 SkillSwingLaunchWiringLockTests 兜假绿）。


            // ---- W2b-8a：lifetime「数值或枚举」混合键（W2b-7/B9）的两条诊断 ----
            { "forge_lifetime_value_invalid", new[] { "参数键「{0}」的取值「{1}」既不是数字也不是词表里的写法（只能是 {2}）", "Param \"{0}\" has value \"{1}\" which is neither a number nor a known token (only {2} is accepted)" } },
            { "forge_lifetime_value_invalid_hint", new[] { "改成秒数（例如 3），或改成 {0}（存续绑定引导窗口）", "Use a number of seconds (e.g. 3), or {0} (lifetime bound to the channel window)" } },
            // W2b-8b-1：`lifetime` 双控件左侧形态标签（两形态都中英成对；token 标签带上要落盘的原文，作者才知道会写进什么）
            { "forge_lifetime_numeric_ignored", new[] { "「{0}」投送不读数值 lifetime：这一形态只认 {1}（存续绑定引导窗口），写数字等于没写", "{0} delivery ignores a numeric lifetime: this shape only honors {1} (lifetime bound to the channel window), so the number does nothing" } },
            { "forge_lifetime_numeric_ignored_hint", new[] { "删掉 lifetime，或改成 whileChanneling；区域存续请改用 duration（传送门取 duration）", "Remove lifetime, or set it to whileChanneling; use duration for zone/portal lifetime" } },

            // ---- W2b-8a：passive_link 引用与媒介名（红线与宿主旁表 DanglingCode 同码同源）----
            // ---- W2b-9a：passive_link 余 6 码接 lint（中英成对；每条消息都带「为什么配了不生效」+「怎么改」）----

            // ---- W2b-8a：R-K8（F3）赋能投送 × 扩展机制钩子互斥 ----
            { "forge_empower_special_handler_conflict", new[] { "赋能投送（delivery=empower）同时配了扩展机制钩子「{0}」：钩子接管后赋能分支不执行，窗口永远不会武装（施放等于白发一发）", "Empower delivery also sets special_handler \"{0}\": the hook takes over before the empower branch runs, so the window is never armed (the cast does nothing)" } },
            { "forge_empower_special_handler_conflict_hint", new[] { "把 special_handler 改成 none，或把投送换成别的形态后再配钩子", "Set special_handler to none, or switch the delivery away from empower" } },

            // ---- W2b-8b-2：四个专用编辑器（empower / empty_cast / passive_link / control_dr）的行标签与附注 ----
            // 口径：① 语义单源（面板不重写战斗语义）；② control_dr 的 ratio 必须写成「半额档减掉的比例」，
            // **禁写 ratio^(n−1)**（W2b-2 §0.1 裁定伪码方向反了；2026-12-07 阶梯改造起：半额档乘数 = 1 − ratio）；
            // ③ 每个编辑器 ≤4 个新键、零死键（每个键在面板有唯一渲染点，tests/EditorControlsTests 有非死键断言）。
            { "forge_control_dr_ratio", new[] { "递减比（0=不递减，1=半额档 0）", "Decay ratio (0 = no decay, 1 = half step lasts 0)" } },
            { "forge_control_dr_immune_at", new[] { "第 N 次起完全免控（0=永不）", "Full immunity from the Nth hit (0 = never)" } },
            { "forge_control_dr_preview", new[] { "按当前阶梯：第 2 次 {0}× · 第 3 次 {1}×（SkillControlDrRules.Apply 预览）", "Current ladder: 2nd hit ×{0} · 3rd hit ×{1} (preview via SkillControlDrRules.Apply)" } },
            { "forge_control_dr_note", new[] { "同目标在重置窗口内重复同类控制（眩晕/嘲讽/减速/攻速降/定身）：免疫前几次全额、倒数第二次被减半（×1−递减比）、第 N 次起完全免控；换目标或超出窗口计数归零 · 只算本 mod 施加的控制，原版硬直不算 · 账本只在本地内存，重进世界重置", "Repeated same-kind controls on one target within the reset window: full duration until the hit right before immunity, that one halved (×(1−decay ratio)), full immunity from hit N; switching targets or leaving the window resets the count · applies only to controls this mod applies (vanilla stagger excluded) · ledger is local memory, resets on rejoin" } },
            { "forge_empower_window_type", new[] { "窗口约束", "Window bound" } },
            { "forge_empower_repeat", new[] { "重复施放", "Repeated casts" } },
            { "forge_empower_payload", new[] { "攻击携带载荷", "Payload carried by each attack" } },
            { "forge_empower_note", new[] { "施放进入赋能态：窗口内每次合格攻击携带下方载荷 · 重复施放按 repeat 刷新/延长/忽略 · 预算按最坏 {0} 次折入（单源 SkillEmpowerRules.BudgetTriggerCount）· 关闭开关＝移除整个赋能块（含载荷）", "Casting opens the empower state: every qualifying attack in the window carries the payload below · repeated casts follow repeat (refresh / extend / ignore) · budget folds in the worst case of {0} hits (single source SkillEmpowerRules.BudgetTriggerCount) · turning the switch off removes the whole empower block (including the payload)" } },

            // ---- C 平衡批 C3：零代价压力红门（RZeroCostNoPressure，2026-12-14）----
            { "forge_zero_cost_no_pressure", new[] { "无任何代价压力：必须同时有冷却和真实消耗（只有冷却没消耗、或只有消耗没冷却，都不能存）", "No cost pressure: a skill needs BOTH a cooldown and a real cost (cooldown without cost, or cost without cooldown, both fail)" } },
            { "forge_zero_cost_no_pressure_hint", new[] { "给冷却（建议 ≥5 秒）再给一份消耗（建议一次魂力 ≥10，或引导/领域每秒扣量，或物品消耗）", "Add a cooldown (5s or more) AND a cost (10+ spirit at cast, an ongoing per-second drain, or an item cost)" } },

            // ---- C 平衡批 紧跟小批③：面板设了持续扣 ⇒ 一次性缺省 10 自动清 0（可撤销，2026-12-14）----
            { "forge_drain_default_zero_notice", new[] { "已设持续扣；一次性魂力消耗的工坊缺省 10 已清为 0（可撤销）", "Ongoing drain set; the workshop-default one-shot spirit cost 10 was cleared to 0 (undoable)" } },
            { "forge_drain_default_keep_notice", new[] { "已设持续扣，一次性消耗可留可删", "Ongoing drain set; the one-shot cost can be kept or removed" } },
            { "forge_spirit_drain_non_channel", new[] { "每秒耗魂只能用在引导技上：当前技能不是引导载体，运行期不会扣魂，等于零代价白嫖", "Per-second spirit drain only works on channeled skills: this skill is not a channel carrier, so nothing drains at runtime — a free ride" } },
            { "forge_spirit_drain_non_channel_hint", new[] { "改用引导投送（引导 / 引导投射），或删掉每秒耗魂改填一次性魂力消耗", "Use a channel delivery (channel_hold, or channel_hold=1 on projectile), or remove the per-second drain and use a one-shot spirit cost" } },

            // ---- C 平衡批 C2：被动「下一击加成」暂锁（面板级只读 + 提示，2026-12-14）----
            { "forge_passive_stat_locked_hint", new[] { "暂锁定：被动 proc 机制完成后开放", "Temporarily locked: opens with the passive proc system" } },
            { "forge_passive_stat_locked_copy_notice", new[] { "<color=#FFD180>[黄] 其中「下一次攻击加成」暂锁定，只读保留（被动 proc 机制完成后开放）</color>", "<color=#FFD180>[Warn] The next-hit bonus row is temporarily locked and kept read-only (opens with the passive proc system)</color>" } },

            // ---- UX 批 D-37（2026-12-15 尘拍 P8=A）：被动「启用=关」零校验的诚实提示（面板 lint 区 incomplete 组合用；不是 lint 码，不触黄计数）----
            { "forge_passive_disabled_no_validation", new[] { "<color=#FFD180>[黄] 启用=关 时不校验被动效果（当前配置可保存；开启后才会校验）</color>", "<color=#FFD180>[Warn] Validation is skipped while Enabled is off for passives (the current config can still be saved; it is validated once you turn it on)</color>" } },

            // ---- MVP-0（2026-12-15 尘拍 AC-0.2，黄）：事件型被动写 next_attack_pct 的诚实提示（事件通道已不再写入该槽）----
            { "forge_passive_event_next_attack_inactive", new[] { "被动「{0}」是事件型（mode=event）且写了 {1}={2}：事件型被动的「下一击加成」暂不生效（被动 proc 机制完成后开放），该键目前不会产生加成", "Passive \"{0}\" is event-mode (mode=event) with {1}={2}: the event-passive next-hit bonus is inactive for now (it opens with the passive proc system), so this key currently grants no bonus" } },
            { "forge_passive_event_next_attack_inactive_hint", new[] { "事件通道不再写入下一击加成条目（旧版「4 秒内每击都吃」已关闭）；要常驻下一击加成请改用常驻/条件模式，事件型 proc 加成等被动 proc 机制完成后开放", "The event channel no longer writes a next-hit bonus entry (the old \"applies to every hit for 4 seconds\" behavior is off); use permanent/conditional mode for a steady next-hit bonus — event-driven proc bonuses arrive with the passive proc system" } },

            // ---- 被动入池波 S3：被动效果容器三键的 lint 文案（passive-pool-spec §4，17 码） ----
            { "forge_passive_effects_required", new[] { "被动「{0}」既没写 passive_effects 也没配 passive_link：两条通道都进不去，这条定义入池后玩家无感", "Passive \"{0}\" sets neither passive_effects nor passive_link: it fits neither channel, so nothing would ever happen in game" } },
            { "forge_passive_effects_required_hint", new[] { "写 passive_effects（至少一个真实生效的槽位），或配 passive_link 走联动通道，二选一", "Add at least one passive_effects slot, or configure a passive_link — pick one channel" } },
            { "forge_passive_effect_unknown_key", new[] { "被动「{0}」的 passive_effects 值域不过：{1}", "Passive \"{0}\" passive_effects failed validation: {1}" } },
            { "forge_passive_effect_unknown_key_hint", new[] { "只写 35 个效果键之一（如 hp_regen / damage_pct / res_all_pct），拼错会被整条拒收", "Use one of the 35 effect keys (e.g. hp_regen / damage_pct / res_all_pct); a typo rejects the whole skill" } },
            { "forge_passive_effect_value_invalid", new[] { "被动「{0}」的 passive_effects 值域不过：{1}", "Passive \"{0}\" passive_effects failed validation: {1}" } },
            { "forge_passive_effect_value_invalid_hint", new[] { "值必须是有限数字（负值合法、0 等于没写），把 0 改成实际数值或删掉该键", "Values must be finite numbers (negatives are legal, 0 counts as unwritten); replace 0 with a real value or delete the key" } },
            { "forge_passive_effect_count_exceeded", new[] { "被动「{0}」写了 {1} 个属性行，超过上限 {2}（内置被动的最大键数就是 {2}）：超出的行不会生效", "Passive \"{0}\" declares {1} effect rows, over the limit of {2} (built-in passives never exceed {2}): the extra rows do nothing" } },
            { "forge_passive_effect_count_exceeded_hint", new[] { "删到上限以内：想多加属性请拆成另一个被动（每个被动最多 3 行）", "Delete rows down to the limit: split extra attributes into another passive (3 rows max each)" } },
            // 【2026-12-25 尘拍板撤 L11b】forge_passive_effect_over_builtin_max / _hint 两键已随代码删除（超额靠累进计价，不再出黄）。
            { "forge_passive_mode_trigger_mismatch", new[] { "被动「{0}」的 mode={1} 配 trigger={2} 不合法：该 mode 只允许 trigger ∈ [{3}]，引擎按 mode 分派后等不到这个触发点", "Passive \"{0}\" pairs mode={1} with trigger={2}, which is invalid: this mode only allows trigger in [{3}], so the engine never reaches that trigger point" } },
            { "forge_passive_mode_trigger_mismatch_hint", new[] { "按 mode 选允许的 trigger（常驻=none；条件=hp_below/backstab/out_of_combat；事件=on_hit/on_hit_taken/on_kill/on_block/on_dodge；光环=ally_aura；真身=true_body_active）", "Match the trigger to the mode (permanent=none; conditional=hp_below/backstab/out_of_combat; event=on_hit/on_hit_taken/on_kill/on_block/on_dodge; aura=ally_aura; true body=true_body_active)" } },
            { "forge_passive_condition_duplicate_source", new[] { "被动「{0}」的 passive_condition 值域不过：{1}", "Passive \"{0}\" passive_condition failed validation: {1}" } },
            { "forge_passive_condition_duplicate_source_hint", new[] { "chance/icd 已顶层化，写在容器里会造第二份口径——删掉容器里的这两个键，用顶层 chance / icd 字段", "chance/icd are top-level fields; writing them in the container creates a second source of truth — remove them and use the top-level fields" } },
            { "forge_passive_condition_unknown_key", new[] { "被动「{0}」的 passive_condition 值域不过：{1}", "Passive \"{0}\" passive_condition failed validation: {1}" } },
            { "forge_passive_condition_unknown_key_hint", new[] { "条件键只有 hp_pct / stack / duration / radius / distance / tag / include_self（chance/icd 归顶层），拼错会被整条拒收", "Condition keys are hp_pct / stack / duration / radius / distance / tag / include_self (chance/icd live at top level); a typo rejects the whole skill" } },
            { "forge_passive_condition_value_invalid", new[] { "被动「{0}」的 passive_condition 值域不过：{1}", "Passive \"{0}\" passive_condition failed validation: {1}" } },
            { "forge_passive_condition_value_invalid_hint", new[] { "按报错改值域（hp_pct 0~100、duration/radius 等正数、tag 小写标识符、include_self 只认 0/1；trigger=none 不收条件）", "Fix per the error (hp_pct 0–100, positive duration/radius, lowercase-identifier tag, include_self 0/1; trigger=none takes no condition)" } },
            { "forge_scope_tag_unknown", new[] { "scope_tag 值域不过：{0}", "scope_tag failed validation: {0}" } },
            { "forge_scope_tag_unknown_hint", new[] { "只写 18 个流派标签之一（all/slash/pierce/blunt/fire/frost/lightning/poison/aoe/control/shield/heal/projectile/channel/dash/ranged/two_handed/undead），或留空 = 通用", "Use one of the 18 scope tags (all/slash/pierce/blunt/fire/frost/lightning/poison/aoe/control/shield/heal/projectile/channel/dash/ranged/two_handed/undead), or leave empty for universal" } },
            { "forge_passive_def_version_too_low", new[] { "被动「{0}」的 def_version 与容器不匹配：{1}", "Passive \"{0}\" def_version mismatches its container: {1}" } },
            { "forge_passive_def_version_too_low_hint", new[] { "把 def_version 提到 2（标记「本定义含被动效果容器」），老端才能一眼看出这条需要新版本", "Set def_version to 2 (marks that the definition carries a passive container) so older clients can tell it needs a newer build" } },
            { "forge_passive_effects_on_active", new[] { "主动「{0}」写了 {1}：这三个键只对被动定义生效，运行时忽略（配了不生效）", "Active \"{0}\" sets {1}: the passive-container fields only apply to passive definitions and are ignored at runtime" } },
            { "forge_passive_effects_on_active_hint", new[] { "把效果移到被动定义上；主动侧的增强幅度请配改造槽或载荷", "Move the effect onto a passive definition; use modifier slots or payloads for active-side boosts" } },
            { "forge_active_fields_on_passive", new[] { "被动「{0}」写了主动侧键 {1}：它只对主动技能生效，运行时忽略（配了不生效）", "Passive \"{0}\" sets the active-side field {1}: it only applies to active skills and is ignored at runtime" } },
            { "forge_active_fields_on_passive_hint", new[] { "目标/投送/触发/引导/效果块/特殊机制都归主动侧：被动要加数值请写 passive_effects", "Targeting/delivery/trigger/channel/payload/special-handler belong to active skills: use passive_effects for passive numbers" } },
            { "forge_scope_tag_without_modifier_slot", new[] { "被动「{0}」写了 scope_tag={1} 但效果里没有修饰槽（damage_pct/stagger_pct/knockback_pct）：scope 修饰器权重恒 0，标签白写", "Passive \"{0}\" sets scope_tag={1} but has no modifier-slot effect (damage_pct/stagger_pct/knockback_pct): the scope modifier weight is always 0, so the tag does nothing" } },
            { "forge_scope_tag_without_modifier_slot_hint", new[] { "给 passive_effects 补一个修饰槽数值，或删掉 scope_tag", "Add a modifier-slot value to passive_effects, or remove the scope_tag" } },
            { "forge_passive_condition_ignored", new[] { "被动「{0}」的条件键 {1} 对 trigger={2} 无意义：这条路径的引擎不读它，写了等于白写", "Passive \"{0}\" condition key {1} means nothing for trigger={2}: the engine never reads it on that path" } },
            { "forge_passive_condition_ignored_hint", new[] { "删掉这个键（radius 只对 ally_aura/true_body_active 有意义、hp_pct 只对 hp_below、tag 只对 on_hit、include_self 只对 ally_aura）", "Remove it (radius only matters for ally_aura/true_body_active, hp_pct for hp_below, tag for on_hit, include_self for ally_aura)" } },
            { "forge_passive_condition_key_not_consumed", new[] { "被动「{0}」的条件键 {1} 今日引擎零消费：写它不产生任何行为", "Passive \"{0}\" condition key {1} is consumed nowhere in today's engine: it has no effect" } },
            { "forge_passive_condition_key_not_consumed_hint", new[] { "删掉这个键（未来接入消费面后会再开放）", "Remove it (it will be re-enabled once a consumer lands)" } },
            { "forge_passive_resist_over_cap", new[] { "被动「{0}」的抗性键 {1}={2} 超过该武魂上限 {3}%：运行时会被削到上限，多写的部分浪费", "Passive \"{0}\" resist key {1}={2} exceeds this soul's cap of {3}%: the runtime clamps it, wasting the excess" } },
            { "forge_passive_resist_over_cap_hint", new[] { "把值降到上限以内，或换到加成更大的槽位", "Lower the value to the cap, or use a different slot" } },
            { "forge_passive_chance_unused", new[] { "被动「{0}」的 chance={1} 写在 mode={2} 路径上：这条路径不掷点，概率白给（写 1 或删掉）", "Passive \"{0}\" sets chance={1} on a mode={2} path that never rolls: the probability is wasted (use 1 or remove it)" } },
            { "forge_passive_chance_unused_hint", new[] { "permanent/true_body_link/aura/hp_below/out_of_combat 不掷 chance；要概率请用事件或背击触发", "permanent/true_body_link/aura/hp_below/out_of_combat never roll chance; use an event or backstab trigger for probabilities" } },
            { "forge_passive_chance_zero", new[] { "被动「{0}」的 chance={1} 归一后是 0%：这条会掷点的路径也永不触发，等于配了不生效", "Passive \"{0}\" chance={1} normalizes to 0%: even on a rolling path it never fires" } },
            { "forge_passive_chance_zero_hint", new[] { "写 0.1 到 1 之间的比例（0.25 = 25%），或写 1 表示必定触发", "Use a ratio between 0.1 and 1 (0.25 = 25%), or 1 for always" } },
            { "forge_passive_icd_trigger_unsupported", new[] { "被动「{0}」的顶层 icd 写在 trigger={1} 上：状态型触发是定频脉冲语义，没有「单次事件」概念，icd 被静默忽略", "Passive \"{0}\" sets a top-level icd with trigger={1}: state triggers pulse on a timer and have no single-event notion, so the icd is silently ignored" } },
            { "forge_passive_icd_trigger_unsupported_hint", new[] { "删掉 icd（0 = 缺省无冷却）；只有离散事件触发器（on_hit/on_hit_taken/on_kill/on_block/on_dodge/backstab）才吃 icd", "Remove it (0 = no cooldown); only discrete event triggers (on_hit/on_hit_taken/on_kill/on_block/on_dodge/backstab) consume icd" } },
            // ---- B6（mp-world-store spec §5.4 / P2-a）：物品世界出生证拒绝文案（硬拒，不降级不洗白） ----
            { "world_stamp_mismatch_ring", new[] { "这枚魂环来自别的世界（出生世界 UID 不匹配），无法在本世界吸收。", "This soul ring comes from another world (birth world UID mismatch) and cannot be absorbed here." } },
            { "world_stamp_mismatch_bone", new[] { "这块魂骨来自别的世界，无法在本世界装备。", "This soul bone comes from another world and cannot be equipped here." } },
            { "world_stamp_mismatch_food", new[] { "这份魂肴来自别的世界，无法在本世界食用。", "This soul food comes from another world and cannot be eaten here." } },
            { "world_stamp_unstamped", new[] { "这件物品没有本世界的出生标记（1.1.0 之前的旧物品或被修改过），无法使用。", "This item has no birth stamp for this world (an old pre-1.1.0 item or modified) and cannot be used." } },
            // ---- F-4（issue 28 / D35，mp-world-store spec §5.4）：世界档案玩家可见提示三键（中英双语） ----
            // 中文条与 Core 中文单源逐字一致（WorldProfileStoreRules.HintCloudReadOnlyZh / WorldMutationErrorZh 冲突句 /
            // WorldMutationClientRules.TimeoutPromptZh），由 tests/WorldStoreF34MiniLockTests 钉死防漂移；译缺/键缺回落 Core 单源。
            { "world_profile_readonly", new[] { "当前世界使用云端存档，Mod 无法在世界内保存武魂进度；本次会话的魂数据不会保存，也不会读取你在别的世界的进度。", "This world uses cloud saves, so the mod cannot store soul progress in the world; this session's soul data will not be saved and progress from your other worlds will not be read." } },
            { "world_profile_conflict", new[] { "你的角色身份与本世界绑定记录冲突，本次操作未生效（多为房主改了「跨平台游戏」设置，改回与首次开服一致即可恢复；或联系房主）", "Your character identity conflicts with this world's binding record; this action was not applied (please contact the host)" } },
            { "world_profile_timeout", new[] { "没收到房主回应，这次操作未生效（已回滚到上次同步的状态）", "No response from the host; this action did not take effect (rolled back to the last synced state)" } },
            // ---- forge-audit（技能审核队列）§4.6 审核页签 UI 文案（中英成对；管理面板第 4 页签）----
            { "admin_tab_audit", new[] { "审核", "Audit" } },
            { "admin_audit_search_ph", new[] { "搜索待审技能", "Search pending skills" } },
            { "admin_audit_tab_pending", new[] { "待审", "Pending" } },
            { "admin_audit_tab_reviewed", new[] { "已审", "Reviewed" } },
            { "admin_audit_count_pending", new[] { "待审 {0} 条", "Pending: {0}" } },
            { "admin_audit_count_reviewed", new[] { "已审 {0} 条", "Reviewed: {0}" } },
            { "admin_audit_detail_title", new[] { "技能详情", "Skill Details" } },
            { "admin_audit_detail_name", new[] { "技能名", "Name" } },
            { "admin_audit_detail_type", new[] { "类型", "Type" } },
            { "admin_audit_detail_wuhun", new[] { "武魂", "Martial Soul" } },
            { "admin_audit_detail_cd", new[] { "冷却", "Cooldown" } },
            { "admin_audit_detail_spirit", new[] { "魂力消耗", "Spirit cost" } },
            { "admin_audit_detail_dmg", new[] { "伤害倍率", "Damage scale" } },
            { "admin_audit_detail_desc", new[] { "描述", "Description" } },
            { "admin_audit_type_active", new[] { "主动", "Active" } },
            { "admin_audit_type_passive", new[] { "被动", "Passive" } },
            { "admin_audit_ownership_title", new[] { "归属设置", "Ownership" } },
            { "admin_audit_shared_label", new[] { "设置为全服共享", "Set as server-wide shared" } },
            { "admin_audit_shared_desc", new[] { "勾选 = 全服玩家都可在成长路线选择并吸收；不勾 = 仅提交者本人可用", "Checked = every player can pick and absorb it in the growth route; unchecked = only the submitter can use it" } },
            { "admin_audit_approve", new[] { "通过", "Approve" } },
            { "admin_audit_reject", new[] { "拒绝", "Reject" } },
            { "admin_audit_reason_ph", new[] { "拒绝原因（可选）", "Reject reason (optional)" } },
            { "admin_audit_hint", new[] { "通过后技能进入世界注册表，全服同步", "Approving writes the skill into the world registry and syncs server-wide" } },
            { "admin_audit_result_approved", new[] { "✓通过", "✓Approved" } },
            { "admin_audit_result_rejected", new[] { "×拒绝", "×Rejected" } },
            { "admin_audit_empty_pending", new[] { "暂无待审技能", "No pending skills" } },
            { "admin_audit_empty_reviewed", new[] { "暂无已审记录", "No reviewed skills" } },
            { "admin_audit_loading", new[] { "加载中…", "Loading…" } },
            { "admin_audit_old_server", new[] { "服务器版本过旧，不支持审核队列", "The server is too old and does not support the audit queue" } },
            { "admin_audit_no_selection", new[] { "请先选择要审核的技能", "Select a skill to review first" } },
            { "admin_audit_detail_empty", new[] { "请选择左侧列表中的技能查看详情", "Select a skill in the list to view details" } },
            // ---- forge-audit §4.7（玩家侧）保存按钮/完成文案分叉 + 「我的投稿」折叠区（中英成对）----
            { "forge_save_submit_review", new[] { "提交审核", "Submit for Review" } },
            { "forge_save_submit_queued", new[] { "✓ 已提交审核，等待服主审核（通过后全服同步）", "✓ Submitted for review; awaiting host approval (synced server-wide once approved)" } },
            { "forge_my_submit_title", new[] { "我的投稿", "My Submissions" } },
            { "forge_my_submit_refresh", new[] { "刷新", "Refresh" } },
            { "forge_my_submit_pending", new[] { "待审", "Pending" } },
            { "forge_my_submit_approved", new[] { "✓通过", "✓Approved" } },
            { "forge_my_submit_rejected", new[] { "×拒绝", "×Rejected" } },
            { "forge_my_submit_empty", new[] { "暂无投稿记录", "No submissions yet" } },
            { "forge_my_submit_offline", new[] { "未连接服务器，暂无可显示内容", "Not connected to a server" } },
            { "forge_my_submit_timeout", new[] { "服务器版本过旧，不支持审核队列", "The server is too old and does not support the audit queue" } },
        };

        public static bool UseEnglish;

        public static string T(string key)
        {
            string[] arr;
            if (!s_table.TryGetValue(key, out arr) || arr == null || arr.Length == 0) return key;
            return UseEnglish ? arr[arr.Length - 1] : arr[0];
        }

        /// <summary>
        /// 本地化取值，键缺失（<see cref="T"/> 回显键名本身）或表项为空时回落调用方给的 Core 中文单源
        /// （F-4：消费点走 L.T(key) 但禁双份文案漂移——中文单源留在 Core 常量，由源码锁钉死与表内中文条逐字一致）。
        /// </summary>
        public static string TOr(string key, string fallbackZh)
        {
            string t = T(key);
            if (string.IsNullOrEmpty(t) || string.Equals(t, key, StringComparison.Ordinal)) return fallbackZh ?? "";
            return t;
        }

        public static string F(string key, params object[] args)
        {
            try { return string.Format(T(key), args); }
            catch { return T(key); }
        }

        public static string SoulCategoryName(string category)
        {
            if (category == "weapon") return T("soul_weapon");
            if (category == "beast") return T("soul_beast");
            if (category == "boss") return T("soul_boss");
            return category;
        }
    }
}
