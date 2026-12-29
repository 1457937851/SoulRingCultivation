using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // M8-03a 资源选择器内核（纯核心，零 UnityEngine / 零 IO）。
    //
    // 独立纯函数资源内核：分类、白名单过滤、VFX 预设、位移标注等判断逻辑集中在此，
    // 供资源选择器 UI 与 xUnit 直接断言；动画「人形骨架兼容白名单」只认玩家 Animator
    // 基线里的 Trigger 参数（生物动画不可 retarget，天然不在名单内，也就不会出现）。
    // 注意：AnimBrowser / SoundBrowser 的分类逻辑尚未抽到这里共享（涉 M7，记债后期）。
    // ============================================================================================
    public static class PresentationResourceCatalog
    {
        // ---------------- 动画分类 ----------------

        public static readonly IReadOnlyList<string> AnimCategoryNames = new[]
        {
            "全部", "剑", "斧", "锤", "枪戟", "匕首", "弓弩", "法杖", "拳", "工具", "通用", "情绪", "死亡"
        };

        /// <summary>动作名 → 分类下标（与 AnimCategoryNames 顺序一致，0 = 全部）。</summary>
        public static int CategorizeAnim(string name)
        {
            if (string.IsNullOrEmpty(name)) return 10;
            string n = name;
            if (n.StartsWith("swing_longsword", StringComparison.OrdinalIgnoreCase) || n.Equals("sword_secondary", StringComparison.OrdinalIgnoreCase) || n.StartsWith("greatsword", StringComparison.OrdinalIgnoreCase)) return 1;
            if (n.StartsWith("swing_axe", StringComparison.OrdinalIgnoreCase) || n.Equals("axe_secondary", StringComparison.OrdinalIgnoreCase) || n.StartsWith("battleaxe", StringComparison.OrdinalIgnoreCase) || n.StartsWith("dualaxes", StringComparison.OrdinalIgnoreCase)) return 2;
            if (n.StartsWith("swing_hammer", StringComparison.OrdinalIgnoreCase) || n.Equals("swing_sledge", StringComparison.OrdinalIgnoreCase) || n.Equals("mace_secondary", StringComparison.OrdinalIgnoreCase)) return 3;
            if (n.StartsWith("spear_", StringComparison.OrdinalIgnoreCase) || n.StartsWith("atgeir_", StringComparison.OrdinalIgnoreCase)) return 4;
            if (n.StartsWith("knife_", StringComparison.OrdinalIgnoreCase) || n.StartsWith("dual_knives", StringComparison.OrdinalIgnoreCase)) return 5;
            if (n.StartsWith("bow_", StringComparison.OrdinalIgnoreCase) || n.StartsWith("crossbow", StringComparison.OrdinalIgnoreCase) || n.StartsWith("reload_crossbow", StringComparison.OrdinalIgnoreCase)) return 6;
            if (n.StartsWith("staff_", StringComparison.OrdinalIgnoreCase) || n.StartsWith("recharge_lightningstaff", StringComparison.OrdinalIgnoreCase)) return 7;
            if (n.StartsWith("unarmed_", StringComparison.OrdinalIgnoreCase)) return 8;
            if (n.StartsWith("swing_pickaxe", StringComparison.OrdinalIgnoreCase) || n.StartsWith("swing_hoe", StringComparison.OrdinalIgnoreCase) || n.Equals("scything", StringComparison.OrdinalIgnoreCase) || n.StartsWith("shovel", StringComparison.OrdinalIgnoreCase)
                || n.StartsWith("fishingrod", StringComparison.OrdinalIgnoreCase) || n.Equals("place_feast", StringComparison.OrdinalIgnoreCase) || n.Equals("throw_bomb", StringComparison.OrdinalIgnoreCase)) return 9;
            if (n.StartsWith("emote_", StringComparison.OrdinalIgnoreCase)) return 11;
            if (n.StartsWith("death", StringComparison.OrdinalIgnoreCase)) return 12;
            return 10;
        }

        // ---------------- 音效分类 ----------------

        public static readonly IReadOnlyList<string> SoundCategoryNames = new[]
        {
            "全部", "剑", "斧", "锤", "枪戟", "弓弩", "法杖", "徒手", "命中", "怪物", "建筑", "玩家", "其它"
        };

        /// <summary>音效 prefab 名 → 分类下标（与 SoundCategoryNames 顺序一致，0 = 全部）。</summary>
        public static int CategorizeSound(string name)
        {
            if (string.IsNullOrEmpty(name)) return 12;
            string s = name.ToLowerInvariant();
            if (s.Contains("sword") || s.Contains("krom")) return 1;
            if (s.Contains("axe")) return 2;
            if (s.Contains("sledge") || s.Contains("club") || s.Contains("mace") || s.Contains("hammer")) return 3;
            if (s.Contains("spear") || s.Contains("atgeir")) return 4;
            if (s.Contains("bow") || s.Contains("arbalest") || s.Contains("arrow") || s.Contains("crossbow") || s.Contains("bolt")) return 5;
            if (s.Contains("staff")) return 6;
            if (s.Contains("punch") || s.Contains("unarmed") || s.Contains("kick") || s.Contains("claw") || s.Contains("bite")) return 7;
            if (s.Contains("hit") || s.Contains("block") || s.Contains("parry") || s.Contains("impact") || s.Contains("damage")) return 8;
            if (s.Contains("boar") || s.Contains("greydwarf") || s.Contains("troll") || s.Contains("wolf") || s.Contains("drake")
                || s.Contains("serpent") || s.Contains("skeleton") || s.Contains("blob") || s.Contains("draugr") || s.Contains("bat")
                || s.Contains("deer") || s.Contains("neck") || s.Contains("seeker") || s.Contains("goblin") || s.Contains("tick")
                || s.Contains("growth") || s.Contains("abomination") || s.Contains("lox") || s.Contains("bear") || s.Contains("hare")) return 9;
            if (s.Contains("build") || s.Contains("destroy") || s.Contains("door") || s.Contains("chest") || s.Contains("portal")
                || s.Contains("wood") || s.Contains("stone") || s.Contains("rock") || s.Contains("tree") || s.Contains("bush")
                || s.Contains("sail") || s.Contains("ship") || s.Contains("cart")) return 10;
            if (s.Contains("walk") || s.Contains("run") || s.Contains("jump") || s.Contains("land") || s.Contains("swim")
                || s.Contains("foot") || s.Contains("death") || s.Contains("hurt") || s.Contains("voice") || s.Contains("emote")) return 11;
            return 12;
        }

        // ---------------- 动画人形骨架兼容白名单（110 Trigger 基线） ----------------

        /// <summary>独立维护的人形施法 Trigger 白名单（非运行时动态读取）；与 `dev/baselines/anim_triggers_baseline.json`
        /// 的 Trigger 集由 xUnit 漂移测试锁定（见 PresentationResourceCatalogTests.CastTriggerNames_MatchBaselineJson），漂移即红。</summary>
        public static readonly IReadOnlyList<string> CastTriggerNames = new[]
        {
            "atgeir_attack0", "atgeir_attack1", "atgeir_attack2", "atgeir_secondary", "attack_abort",
            "axe_secondary", "battleaxe_attack0", "battleaxe_attack1", "battleaxe_attack2", "battleaxe_secondary",
            "bow_fire", "crossbow_fire", "death0", "death1", "death2", "dodge", "dual_knives", "dual_knives0",
            "dual_knives1", "dual_knives2", "dual_knives_secondary", "dualaxes0", "dualaxes1", "dualaxes2",
            "dualaxes3", "dualaxes_secondary", "eat", "emote_blowkiss", "emote_bow", "emote_challenge",
            "emote_cheer", "emote_comehere", "emote_cower", "emote_cry", "emote_dance", "emote_despair",
            "emote_drink", "emote_flex", "emote_headbang", "emote_kneel", "emote_laugh", "emote_loveyou",
            "emote_nonono", "emote_point", "emote_relax", "emote_rest", "emote_roar", "emote_shrug", "emote_stop",
            "emote_thumbsup", "emote_toast", "emote_vibe", "emote_wave", "equip_head", "equip_hip",
            "fishingrod_throw", "gpower", "greatsword", "greatsword0", "greatsword1", "greatsword2",
            "greatsword_secondary", "interact", "jump", "knife_secondary", "knife_stab", "knife_stab0",
            "knife_stab1", "knife_stab2", "knockdown", "mace_secondary", "place_feast", "recharge_lightningstaff_done",
            "reload_crossbow_done", "scything", "shovel0", "shovel1", "shovel2", "shovel_secondary", "spear_poke",
            "spear_throw", "staff_charge_attack", "staff_fireball0", "staff_fireball1", "staff_frostorb",
            "staff_lightningshot", "staff_rapidfire", "staff_shield", "staff_summon", "staff_thrust", "staff_thunder",
            "staff_trollsummon", "stagger", "swing_axe", "swing_axe0", "swing_axe1", "swing_axe2", "swing_hammer",
            "swing_hoe", "swing_longsword0", "swing_longsword1", "swing_longsword2", "swing_pickaxe", "swing_sledge",
            "sword_secondary", "throw_bomb", "unarmed_attack0", "unarmed_attack1", "unarmed_kick", "unequip_hip"
        };

        private static readonly HashSet<string> s_castTriggers = BuildSet(CastTriggerNames);

        private static HashSet<string> BuildSet(IReadOnlyList<string> names)
        {
            var set = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < names.Count; i++) set.Add(names[i]);
            return set;
        }

        /// <summary>动作名是否为已知的人形施法 Trigger（白名单纯函数，供选择器过滤与 lint 提示共用）。</summary>
        public static bool IsKnownCastTrigger(string name)
        {
            return !string.IsNullOrEmpty(name) && s_castTriggers.Contains(name);
        }

        /// <summary>从一批 Animator 参数名里只保留人形施法 Trigger（生物/状态参数被滤掉）。</summary>
        public static List<string> FilterCastTriggers(IEnumerable<string> paramNames)
        {
            var list = new List<string>();
            if (paramNames == null) return list;
            foreach (string name in paramNames)
            {
                if (IsKnownCastTrigger(name)) list.Add(name);
            }
            return list;
        }

        // ---------------- VFX 预设（24 类） ----------------
        // 末 5 项：P2 波 · 片 2 · P2-7 的天降族 4 名（rain / meteor / bolt / arrow_rain）+ 批 B 尾插的 support。
        // 名字唯一真源在 SkyfallRules.PresetNames —— 此处只负责**拼接顺序**（禁在两处各写一份名字表）：
        // 既有 19 名的顺序是被编辑器选择器与源码锁钉住的；追加名只能尾插，不得重排前 19 项。
        //
        // 批 B · 件 4（S3 挂账销账）：`support` 原来是「运行时 default 兜底、不列入选择」的暗名，
        // 但全库 61 条表现行的 `vfx_preset` 就是它（内向增益技：治疗/光环/加速），且 SoulSkillFx 里有真实
        // `case "support":` 分支 ⇒ 编辑器下拉永远显示一个「候选外值」、作者改一次就被洗成别的预设。
        // 结论：它是**正式值域**，不是兜底暗名 —— 尾插进候选表，值域判据（IsKnownVfxPreset）随之认它。

        public static readonly IReadOnlyList<string> VfxPresetNames = BuildVfxPresetNames();

        private static string[] BuildVfxPresetNames()
        {
            var legacy = new[]
            {
                "seal", "beam", "wall", "cone", "nova", "burst", "zone", "trap", "slash", "orbit",
                "summon_phantom", "food", "shield", "line", "pierce", "blunt", "dash", "chain", "heal"
            };
            var all = new string[legacy.Length + SkyfallRules.PresetNames.Count + 1];
            for (int i = 0; i < legacy.Length; i++) all[i] = legacy[i];
            for (int i = 0; i < SkyfallRules.PresetNames.Count; i++) all[legacy.Length + i] = SkyfallRules.PresetNames[i];
            // 尾插而非前插：前 23 名的下标是编辑器选择器/源码锁的稳定性面（见上方注释），新名只能排在最后。
            all[all.Length - 1] = "support";
            return all;
        }

        private static readonly HashSet<string> s_vfxPresets = BuildSet(VfxPresetNames);

        /// <summary>是否为已知 VFX 预设名（大小写不敏感；空串 = 未选，合法）。</summary>
        public static bool IsKnownVfxPreset(string preset)
        {
            if (string.IsNullOrEmpty(preset)) return true;
            return s_vfxPresets.Contains(preset.Trim().ToLowerInvariant());
        }

        // ---------------- 位移标注 ----------------

        /// <summary>anim_spec 是否含真实位移玩家关键字（dash: / back:），UI 标「带位移」。</summary>
        public static bool HasDisplacement(string animSpec)
        {
            if (string.IsNullOrEmpty(animSpec)) return false;
            string low = animSpec.ToLowerInvariant();
            return low.Contains("dash:") || low.Contains("back:");
        }

        /// <summary>anim_spec 里动作名合法性检查：返回首个未知 Trigger 名（合法返回 null）。</summary>
        public static string FirstUnknownCastTrigger(string animSpec)
        {
            var tokens = SkillActionParser.ExtractTriggerTokens(animSpec);
            for (int i = 0; i < tokens.Count; i++)
            {
                if (!IsKnownCastTrigger(tokens[i])) return tokens[i];
            }
            return null;
        }
    }
}
